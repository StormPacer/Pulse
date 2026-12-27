using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Acornima.Ast;
using Jint;
using Jint.Native;
using Jint.Native.Json;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Pulse.Scripting;

internal sealed class ScriptMod
{
    internal static readonly TimeSpan ExecutionTimeout = TimeSpan.FromSeconds(2);
    internal const int MaxRecursionDepth = 256;
    private const int MaxTimers = 1000;

    internal const string WrapperPrefix = "(function (exports, require, module, __filename, __dirname) {";
    private const string WrapperSuffix = "\n})";

    private sealed class ScriptTimer
    {
        public int Id;
        public double Due;
        public double Interval;
        public JsValue Callback = JsValue.Undefined;
        public JsValue[] Args = Array.Empty<JsValue>();
        public string File = "";
    }

    private readonly ScriptHost _host;
    private readonly Dictionary<string, ObjectInstance> _modules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsValue> _imports = new(StringComparer.Ordinal);
    private readonly List<JsValue> _unloadCallbacks = new();
    private readonly List<ScriptTimer> _timers = new();
    private readonly List<ScriptTimer> _dueTimers = new();
    private double _nextDue = double.PositiveInfinity;
    private int _nextTimerId = 1;
    private ObjectInstance? _modsObject;
    private string _currentFile;

    public ScriptMod(ScriptHost host, ModDefinition definition)
    {
        _host = host;
        Definition = definition;
        _currentFile = definition.FileLabel(definition.MainFile);
        Storage = host.StorageFor(definition.StorageNamespace);

        Engine = new Engine(options =>
        {
            options.TimeoutInterval(ExecutionTimeout);
            options.LimitRecursion(MaxRecursionDepth);
            options.CatchClrExceptions(e => e is ScriptArgumentException);
            options.SetWrapObjectHandler((e, target, type) =>
                target is IDictionary<string, object?> data ? (ObjectInstance) ScriptHost.ToJs(e, data) : ObjectWrapper.Create(e, target, type));
        });
        Globals.Install(this);
    }

    public ModDefinition Definition { get; }
    public string Id => Definition.Id;
    internal Engine Engine { get; }
    internal EventManager Events { get; } = new();
    internal IScriptStorage Storage { get; }
    internal ScriptHost Host => _host;
    internal string CurrentFile => _currentFile;
    public JsValue Exports { get; private set; } = JsValue.Undefined;
    public bool IsAlive { get; private set; } = true;
    public int TimerCount => _timers.Count;
    public IEnumerable<string> ImportedIds => _imports.Keys;
    public TimeSpan LoadTime { get; private set; }

    internal ObjectInstance ModsObject
    {
        get => _modsObject ?? throw new InvalidOperationException("pulse.mods not installed");
        set => _modsObject = value;
    }

    public ScriptError? Load()
    {
        var started = DateTime.UtcNow;
        try
        {
            Exports = RequireFile(Definition.MainFile);
            return null;
        }
        catch (Exception e)
        {
            var error = ToError(e, ScriptErrorPhase.Load, null);
            return error;
        }
        finally
        {
            LoadTime = DateTime.UtcNow - started;
        }
    }

    public void Unload()
    {
        if (!IsAlive) return;
        for (var i = _unloadCallbacks.Count - 1; i >= 0; i--)
        {
            try
            {
                Run(_unloadCallbacks[i], JsValue.Undefined, Array.Empty<JsValue>(), Definition.FileLabel(Definition.MainFile));
            }
            catch (Exception e)
            {
                _host.Report(ToError(e, ScriptErrorPhase.Unload, null));
            }
        }
        try
        {
            Unloading?.Invoke(this);
        }
        catch (Exception e)
        {
            _host.Log.Error($"{Definition.LogName}: unload cleanup failed: {e}");
        }
        IsAlive = false;
        Unloading = null;
        _unloadCallbacks.Clear();
        _timers.Clear();
        _nextDue = double.PositiveInfinity;
        Events.Clear();
        _modules.Clear();
        _imports.Clear();
        Exports = JsValue.Undefined;
        Engine.Dispose();
    }

    internal void AddUnloadCallback(JsValue callback) => _unloadCallbacks.Add(callback);

    internal event Action<ScriptMod>? Unloading;

    internal bool TryCall(JsValue function, JsValue thisValue, JsValue[] args, string label, out JsValue result,
        ScriptErrorPhase phase = ScriptErrorPhase.Ui)
    {
        result = JsValue.Undefined;
        if (!IsAlive) return false;
        try
        {
            result = Run(function, thisValue, args, CurrentFileOrMain);
            return true;
        }
        catch (Exception e)
        {
            _host.Report(ToError(e, phase, label));
            return false;
        }
    }

    private string CurrentFileOrMain => string.IsNullOrEmpty(_currentFile) ? Definition.FileLabel(Definition.MainFile) : _currentFile;

    internal string ReadFile(string spec, string what) => File.ReadAllText(ResolveFile(spec, what), Encoding.UTF8);

    internal string ResolveFile(string spec, string what)
    {
        var root = Path.GetFullPath(Definition.RootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, spec));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new JavaScriptException(Engine.Intrinsics.Error, $"{what}: \"{spec}\" leaves the mod folder");
        if (!File.Exists(full))
            throw new JavaScriptException(Engine.Intrinsics.Error, $"{what}: file \"{spec}\" not found in {Id}");
        return full;
    }

    internal JsValue Run(JsValue function, JsValue thisValue, JsValue[] args, string file)
    {
        if (!IsAlive) throw new InvalidOperationException($"mod {Id} is unloaded");
        var previous = _currentFile;
        _currentFile = file;
        var uiCulture = Thread.CurrentThread.CurrentUICulture;
        Thread.CurrentThread.CurrentUICulture = CultureInfo.InvariantCulture;
        _runDepth++;
        try
        {
            var result = Engine.Invoke(function, thisValue, args);
            if (_runDepth == 1) Engine.Evaluate(DrainJobs);
            return result;
        }
        finally
        {
            _runDepth--;
            Thread.CurrentThread.CurrentUICulture = uiCulture;
            _currentFile = previous;
        }
    }

    private int _runDepth;
    private static readonly Prepared<Script> DrainJobs = Engine.PrepareScript("void 0", "pulse:jobs");

    public bool HasListeners(string eventName) => IsAlive && Events.HasListeners(eventName);

    public void Emit(string eventName, IDictionary<string, object?>? payload)
    {
        if (!HasListeners(eventName)) return;
        EmitValue(eventName, payload == null ? JsValue.Undefined : ScriptHost.ToJs(Engine, payload));
    }

    public void EmitValue(string eventName, JsValue arg)
    {
        if (!IsAlive) return;
        var listeners = Events.TakeSnapshot(eventName);
        if (listeners.Length == 0) return;
        var args = new[] { arg };
        foreach (var listener in listeners)
        {
            if (!IsAlive) return;
            try
            {
                Run(listener.Callback, JsValue.Undefined, args, listener.Script);
            }
            catch (Exception e)
            {
                _host.Report(ToError(e, ScriptErrorPhase.Event, eventName, listener.Script));
            }
        }
    }

    internal int AddTimer(JsValue callback, double delayMs, bool repeat, JsValue[] args)
    {
        if (_timers.Count >= MaxTimers)
            throw new JavaScriptException(Engine.Intrinsics.Error, $"too many timers (max {MaxTimers} per mod)");
        if (double.IsNaN(delayMs) || delayMs < 0) delayMs = 0;
        var timer = new ScriptTimer
        {
            Id = _nextTimerId++,
            Due = ScriptHost.Now + delayMs / 1000.0,
            Interval = repeat ? delayMs / 1000.0 : -1,
            Callback = callback,
            Args = args,
            File = _currentFile,
        };
        _timers.Add(timer);
        if (timer.Due < _nextDue) _nextDue = timer.Due;
        return timer.Id;
    }

    internal void ClearTimer(int id)
    {
        for (var i = 0; i < _timers.Count; i++)
        {
            if (_timers[i].Id != id) continue;
            _timers.RemoveAt(i);
            return;
        }
    }

    public bool RunTimers(double now)
    {
        if (!IsAlive || now < _nextDue) return false;
        _dueTimers.Clear();
        foreach (var t in _timers) if (t.Due <= now) _dueTimers.Add(t);
        RunDue(now);
        _dueTimers.Clear();
        _nextDue = double.PositiveInfinity;
        foreach (var t in _timers) if (t.Due < _nextDue) _nextDue = t.Due;
        return true;
    }

    private void RunDue(double now)
    {
        foreach (var timer in _dueTimers)
        {
            if (!IsAlive) return;
            if (!_timers.Contains(timer)) continue;
            if (timer.Interval < 0) _timers.Remove(timer);
            else timer.Due = Math.Max(timer.Due + timer.Interval, now);
            try
            {
                Run(timer.Callback, JsValue.Undefined, timer.Args, timer.File);
            }
            catch (Exception e)
            {
                _host.Report(ToError(e, ScriptErrorPhase.Timer, null, timer.File));
            }
        }
    }

    internal JsValue Require(string spec, string fromFile)
    {
        if (spec.StartsWith("./", StringComparison.Ordinal) || spec.StartsWith("../", StringComparison.Ordinal))
        {
            if (Definition.Kind == ModKind.Script)
                throw new JavaScriptException(Engine.Intrinsics.Error, "require(\"./...\") only works inside mods (a folder with mod.json), not loose scripts");
            return RequireFile(Resolve(spec, fromFile));
        }

        if (_imports.TryGetValue(spec, out var cached)) return cached;
        var exports = _host.Import(this, spec);
        _imports[spec] = exports;
        return exports;
    }

    private string Resolve(string spec, string fromFile)
    {
        var fromDir = Path.GetDirectoryName(Path.Combine(Definition.RootDir, fromFile)) ?? Definition.RootDir;
        var full = Path.GetFullPath(Path.Combine(fromDir, spec));
        var root = Path.GetFullPath(Definition.RootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new JavaScriptException(Engine.Intrinsics.Error, $"require(\"{spec}\"): path leaves the mod folder");
        if (!File.Exists(full) && File.Exists(full + ".js")) full += ".js";
        if (!File.Exists(full))
            throw new JavaScriptException(Engine.Intrinsics.Error, $"require(\"{spec}\"): file not found in {Id}");
        return full.Substring(root.Length).Replace('\\', '/');
    }

    private JsValue RequireFile(string relative)
    {
        if (_modules.TryGetValue(relative, out var existing)) return existing.Get("exports");

        var label = Definition.FileLabel(relative);
        var path = Path.Combine(Definition.RootDir, relative);
        string code;
        try
        {
            code = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception e)
        {
            throw new JavaScriptException(Engine.Intrinsics.Error, $"could not read {label}: {e.Message}");
        }

        var module = new JsObject(Engine);
        var exports = new JsObject(Engine);
        module.Set("exports", exports);
        module.Set("id", relative);
        _modules[relative] = module;

        try
        {
            if (relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                module.Set("exports", new JsonParser(Engine).Parse(code));
                return module.Get("exports");
            }

            var dir = relative.Contains("/") ? relative.Substring(0, relative.LastIndexOf('/')) : "";
            var require = new ClrFunction(Engine, "require", (_, args) =>
            {
                if (args.Length == 0 || !args[0].IsString())
                    throw new JavaScriptException(Engine.Intrinsics.TypeError, "require: expected a string");
                return Require(args[0].AsString(), relative);
            }, 1);

            var previous = _currentFile;
            _currentFile = label;
            JsValue wrapper;
            var uiCulture = Thread.CurrentThread.CurrentUICulture;
            Thread.CurrentThread.CurrentUICulture = CultureInfo.InvariantCulture;
            try
            {
                wrapper = Engine.Evaluate(WrapperPrefix + code + WrapperSuffix, label);
            }
            finally
            {
                Thread.CurrentThread.CurrentUICulture = uiCulture;
                _currentFile = previous;
            }
            Run(wrapper, JsValue.Undefined, new JsValue[] { exports, require, module, relative, dir }, label);
            return module.Get("exports");
        }
        catch
        {
            _modules.Remove(relative);
            throw;
        }
    }

    internal ScriptError ToError(Exception e, ScriptErrorPhase phase, string? eventName, string? file = null)
    {
        file ??= _currentFile;
        switch (e)
        {
            case JavaScriptException js:
            {
                var location = js.Location;
                var line = location.Start.Line;
                var column = location.Start.Column + 1;
                if (line == 1) column = Math.Max(1, column - WrapperPrefix.Length);
                var source = location.SourceFile;
                if (source is { Length: > 0 } && IsOwnFile(source)) file = source;
                else line = column = 0;
                var message = js.Error is Jint.Native.Error.ErrorInstance errorObject
                    ? ScriptHost.SafeToString(errorObject)
                    : $"Uncaught {ScriptHost.SafeToString(js.Error)}";
                var isSyntax = js.Error is Jint.Native.Error.ErrorInstance e2 && e2.Get("name").IsString() && e2.Get("name").AsString() == "SyntaxError";
                return new ScriptError(Id, file, phase, message, line, column, isSyntax ? null : js.JavaScriptStackTrace?.TrimEnd(), eventName);
            }
            case TimeoutException:
                return new ScriptError(Id, file, phase, $"Script took longer than {ExecutionTimeout.TotalSeconds:0.#}s and was stopped (infinite loop?)", eventName: eventName);
            case RecursionDepthOverflowException:
                return new ScriptError(Id, file, phase, $"Maximum recursion depth ({MaxRecursionDepth}) exceeded", eventName: eventName);
            default:
                return new ScriptError(Id, file, phase, $"{e.GetType().Name}: {e.Message}", stack: e.StackTrace, eventName: eventName);
        }
    }

    private bool IsOwnFile(string label) =>
        Definition.Kind == ModKind.Mod ? label.StartsWith(Id + "/", StringComparison.Ordinal) : label == Definition.FileLabel(Definition.MainFile);
}
