using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Jint;
using Jint.Native;
using Jint.Native.Error;
using Jint.Native.Json;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Pulse.Scripting;

internal sealed class ScriptHost : IDisposable
{
    private const int MaxEmitDepth = 8;
    private static bool _warmedUp;

    private readonly Func<string, IScriptStorage> _storage;
    private readonly IModEnvironment _environment;
    private readonly List<ScriptMod> _mods = new();
    private ScriptMod[]? _modsSnapshot;
    private bool _dispatchingError;
    private int _emitDepth;
    private bool _modApisDirty;

    public ScriptHost(IScriptLogger log, ApiRegistry apis, Func<string, IScriptStorage> storage, IModEnvironment environment)
    {
        Log = log;
        Apis = apis;
        _storage = storage;
        _environment = environment;
        ModApis.Changed += OnModApisChanged;
    }

    internal IScriptLogger Log { get; }
    internal ApiRegistry Apis { get; }
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    internal static double Now => Clock.Elapsed.TotalSeconds;

    public event Action<ScriptError>? ErrorReported;

    public IReadOnlyList<ScriptMod> Mods => _mods;
    public int ListenerCount
    {
        get
        {
            var n = 0;
            foreach (var mod in _mods) n += mod.Events.Count;
            return n;
        }
    }

    internal IScriptStorage StorageFor(string ns) => _storage(ns);

    public ScriptMod? Find(string id)
    {
        foreach (var mod in _mods)
            if (mod.Definition.Kind == ModKind.Mod && string.Equals(mod.Id, id, StringComparison.Ordinal)) return mod;
        return null;
    }

    public (ScriptMod? mod, ScriptError? error) Load(ModDefinition definition)
    {
        ScriptMod mod;
        try
        {
            mod = new ScriptMod(this, definition);
        }
        catch (Exception e)
        {
            var error = new ScriptError(definition.Id, definition.FileLabel(definition.MainFile), ScriptErrorPhase.Load, $"Could not create the script engine: {e.Message}", stack: e.StackTrace);
            Report(error);
            return (null, error);
        }

        WarmUpOnce(mod);
        _mods.Add(mod);
        _modsSnapshot = null;
        var loadError = mod.Load();
        if (loadError == null) return (mod, null);

        _mods.Remove(mod);
        _modsSnapshot = null;
        mod.Unload();
        Report(loadError);
        return (null, loadError);
    }

    public void SortMods(Comparison<ScriptMod> comparison)
    {
        _mods.Sort(comparison);
        _modsSnapshot = null;
    }

    public void Unload(ScriptMod mod)
    {
        if (!_mods.Remove(mod)) return;
        _modsSnapshot = null;
        mod.Unload();
    }

    public void UnloadAll()
    {
        for (var i = _mods.Count - 1; i >= 0; i--)
        {
            var mod = _mods[i];
            _mods.RemoveAt(i);
            _modsSnapshot = null;
            mod.Unload();
        }
    }

    public void Dispose()
    {
        ModApis.Changed -= OnModApisChanged;
        UnloadAll();
    }

    internal JsValue Import(ScriptMod requester, string id)
    {
        var engine = requester.Engine;
        if (!requester.Definition.CanImportAnyMod && !requester.Definition.AllowedImports.Contains(id))
            throw new JavaScriptException(engine.Intrinsics.Error,
                $"require(\"{id}\"): add \"{id}\" to \"dependencies\" or \"optionalDependencies\" in {requester.Id}'s mod.json");
        if (id == requester.Id)
            throw new JavaScriptException(engine.Intrinsics.Error, $"require(\"{id}\"): a mod can't require itself (use \"./file\")");
        var target = Find(id);
        if (target == null || !target.IsAlive)
            throw new JavaScriptException(engine.Intrinsics.Error, $"require(\"{id}\"): mod {id} is not loaded");
        return ModBridge.Move(target.Exports, target, requester);
    }

    public bool HasListeners(string eventName)
    {
        foreach (var mod in _mods)
            if (mod.HasListeners(eventName)) return true;
        return false;
    }

    public void Emit(string eventName, IDictionary<string, object?>? payload = null)
    {
        foreach (var mod in _mods.ToArray())
            if (mod.HasListeners(eventName)) mod.Emit(eventName, payload);
    }

    internal void EmitFromScript(ScriptMod from, string eventName, JsValue value)
    {
        if (_emitDepth >= MaxEmitDepth)
            throw new JavaScriptException(from.Engine.Intrinsics.Error, $"pulse.events.emit: events nested more than {MaxEmitDepth} deep (an emit loop?)");
        _emitDepth++;
        try
        {
            foreach (var mod in _mods.ToArray())
            {
                if (!mod.HasListeners(eventName)) continue;
                var arg = ReferenceEquals(mod, from) ? value : ModBridge.Move(value, from, mod);
                mod.EmitValue(eventName, arg);
            }
        }
        finally
        {
            _emitDepth--;
        }
    }

    public bool Tick()
    {
        var now = Now;
        if (_modApisDirty) RefreshModApis();
        var ran = false;
        foreach (var mod in _modsSnapshot ??= _mods.ToArray()) ran |= mod.RunTimers(now);
        return ran;
    }

    internal void Report(ScriptError error)
    {
        if (_dispatchingError)
        {
            Log.Error($"{error} (while handling scripts.error; not re-dispatched)");
            return;
        }

        _dispatchingError = true;
        try
        {
            ErrorReported?.Invoke(error);
        }
        finally
        {
            _dispatchingError = false;
        }
    }

    internal ObjectInstance CreateModsObject(ScriptMod mod)
    {
        var engine = mod.Engine;
        var mods = new JsObject(engine);
        mods.Set("isLoaded", new ClrFunction(engine, "isLoaded", (_, args) => GetVersion(ReadId(engine, args, "isLoaded")) != null, 1));
        mods.Set("getVersion", new ClrFunction(engine, "getVersion", (_, args) =>
            GetVersion(ReadId(engine, args, "getVersion")) is { } v ? v : JsValue.Null, 1));
        mods.Set("list", new ClrFunction(engine, "list", (_, _) =>
        {
            var items = new List<JsValue>();
            foreach (var (id, name, version) in _environment.Plugins)
                items.Add(ToJs(engine, new Dictionary<string, object?> { ["id"] = id, ["name"] = name, ["version"] = version, ["kind"] = "plugin" }));
            foreach (var m in _mods)
            {
                if (m.Definition.Kind != ModKind.Mod) continue;
                items.Add(ToJs(engine, new Dictionary<string, object?>
                    { ["id"] = m.Id, ["name"] = m.Definition.Name, ["version"] = m.Definition.Version, ["kind"] = "script" }));
            }
            return new JsArray(engine, items.ToArray());
        }));
        mods.Set("hasApi", new ClrFunction(engine, "hasApi", (_, args) => ModApis.IsRegistered(ReadId(engine, args, "hasApi")), 1));
        mods.Set("apis", new ClrFunction(engine, "apis", (_, _) =>
        {
            var names = new List<JsValue>();
            foreach (var pair in ModApis.Snapshot()) names.Add(pair.Key);
            return new JsArray(engine, names.ToArray());
        }));
        mods.Set("integrations", new ClrFunction(engine, "integrations", (_, _) =>
        {
            var items = new List<JsValue>();
            foreach (var (api, plugin, available, reason) in _environment.Integrations)
                items.Add(ToJs(engine, new Dictionary<string, object?> { ["api"] = api, ["plugin"] = plugin, ["available"] = available, ["reason"] = reason }));
            return new JsArray(engine, items.ToArray());
        }));
        foreach (var pair in ModApis.Snapshot()) ExposeModApi(mod, mods, pair.Key, pair.Value);
        return mods;
    }

    private string? GetVersion(string id)
    {
        var mod = Find(id);
        return mod != null ? mod.Definition.Version : _environment.GetPluginVersion(id);
    }

    private static string ReadId(Engine engine, JsValue[] args, string method)
    {
        if (args.Length == 0 || !args[0].IsString())
            throw new JavaScriptException(engine.Intrinsics.TypeError, $"pulse.mods.{method}: expected a string");
        return args[0].AsString();
    }

    private void ExposeModApi(ScriptMod mod, ObjectInstance mods, string name, object api)
    {
        try
        {
            mods.Set(name, JsValue.FromObject(mod.Engine, api));
        }
        catch (Exception e)
        {
            Log.Error($"Could not expose pulse.mods.{name} to {mod.Id}: {e.Message}");
        }
    }

    private void OnModApisChanged() => _modApisDirty = true;

    private void RefreshModApis()
    {
        _modApisDirty = false;
        var current = ModApis.Snapshot();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in current) names.Add(pair.Key);
        foreach (var mod in _mods)
        {
            if (!mod.IsAlive) continue;
            var mods = mod.ModsObject;
            foreach (var key in mods.GetOwnPropertyKeys(Types.String))
            {
                var k = key.AsString();
                if (!ModApis.Reserved.Contains(k) && !names.Contains(k)) mods.Delete(key);
            }
            foreach (var pair in current) ExposeModApi(mod, mods, pair.Key, pair.Value);
        }
    }

    private void WarmUpOnce(ScriptMod mod)
    {
        if (_warmedUp) return;
        _warmedUp = true;
        var engine = mod.Engine;
        try
        {
            var code = new StringBuilder("(function (w) { var d = w.data(); JSON.stringify(d); w.take({ a: 1, b: 'x', c: { d: [1, 2.5] } });");
            code.Append(" try { w.fail(); } catch (e) { String(e); }");
            foreach (var api in Apis.Apis)
            {
                var readsAreSafe = api.Value.GetType().IsDefined(typeof(WarmUpReadsAttribute), false);
                foreach (var method in api.Value.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (method.IsSpecialName) continue;
                    var jsName = char.ToLowerInvariant(method.Name[0]) + method.Name.Substring(1);
                    var member = $"pulse[{JsonQuote(api.Key)}][{JsonQuote(jsName)}]";
                    code.Append(' ').Append(member).Append(';');
                    if (readsAreSafe && (method.Name.StartsWith("Get", StringComparison.Ordinal) || method.Name.StartsWith("Is", StringComparison.Ordinal)))
                        code.Append(" try { ").Append(member).Append("(); } catch (e) { }");
                }
            }
            code.Append(" })");
            var fn = engine.Evaluate(code.ToString());
            engine.Invoke(fn, JsValue.Undefined, new object[] { new InteropWarmUp() });
        }
        catch (Exception)
        {
        }
    }

    private static string JsonQuote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private sealed class InteropWarmUp
    {
        public IDictionary<string, object?> Data() => new Dictionary<string, object?>
        {
            ["i"] = 1, ["f"] = 1.5f, ["b"] = true, ["s"] = "s", ["n"] = null,
            ["o"] = new Dictionary<string, object?> { ["x"] = 0f }, ["a"] = new[] { 1, 2 },
        };

        public bool Take(object? value) => value is IDictionary<string, object>;

        public void Fail() => throw new ScriptArgumentException("warm-up");
    }

    internal static string Format(Engine engine, string name, JsValue[] args)
    {
        var sb = new StringBuilder();
        sb.Append('[').Append(name).Append("] ");
        for (var i = 0; i < args.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(FormatValue(engine, args[i]));
        }
        return sb.ToString();
    }

    private static string FormatValue(Engine engine, JsValue value)
    {
        if (value.IsString()) return value.AsString();
        if (value is ErrorInstance error)
        {
            var stack = error.Get("stack");
            var header = SafeToString(error);
            return stack.IsString() && stack.AsString().Length > 0 ? header + "\n" + stack.AsString().TrimEnd() : header;
        }
        if (value.IsCallable()) return "[Function]";
        if (value.IsObject())
        {
            try
            {
                var json = new JsonSerializer(engine).Serialize(value);
                if (json.IsString()) return json.AsString();
            }
            catch (JavaScriptException)
            {
            }
        }
        return SafeToString(value);
    }

    internal static string SafeToString(JsValue value)
    {
        try
        {
            return TypeConverter.ToString(value);
        }
        catch (JavaScriptException)
        {
            return "[object]";
        }
    }

    internal static JsValue ToJs(Engine engine, object? value)
    {
        switch (value)
        {
            case null:
                return JsValue.Null;
            case JsValue js:
                return js;
            case string s:
                return s;
            case bool b:
                return b;
            case int i:
                return i;
            case long l:
                return l;
            case float f:
                return f;
            case double d:
                return d;
            case IDictionary<string, object?> dict:
            {
                var obj = new JsObject(engine);
                foreach (var pair in dict) obj.Set(pair.Key, ToJs(engine, pair.Value));
                return obj;
            }
            case IEnumerable list:
            {
                var items = new List<JsValue>();
                foreach (var item in list) items.Add(ToJs(engine, item));
                return new JsArray(engine, items.ToArray());
            }
            default:
                return JsValue.FromObject(engine, value);
        }
    }
}
