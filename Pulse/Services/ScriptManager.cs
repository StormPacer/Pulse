using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Pulse.Scripting;
using SiraUtil.Logging;
using Zenject;

namespace Pulse.Services;

internal sealed class ScriptManager : IInitializable, IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private const int MaxRecentErrors = 50;
    private const int MaxErrorsPerMod = 20;

    private readonly ScriptHost _host;
    private readonly ThreadDispatcher _dispatcher;
    private readonly PluginConfig _config;
    private readonly ModSettings _settings;
    private readonly IModEnvironment _environment;
    private readonly IScriptLogger _scriptLog;
    private readonly SiraLog _log;

    private List<ModEntry> _entries = new();
    private readonly Dictionary<string, ScriptMod> _loaded = new(StringComparer.Ordinal);
    private readonly LinkedList<ScriptError> _recentErrors = new();

    private Timer? _pollTimer;
    private Dictionary<string, string> _loadedSignatures = new();
    private string _pendingSignature = "";
    private int _reloadQueued;
    private int _polling;
    private bool _disposed;

    public ScriptManager(ScriptHost host, ThreadDispatcher dispatcher, PluginConfig config, ModSettings settings,
        IModEnvironment environment, IScriptLogger scriptLog, SiraLog log)
    {
        _host = host;
        _dispatcher = dispatcher;
        _config = config;
        _settings = settings;
        _environment = environment;
        _scriptLog = scriptLog;
        _log = log;
    }

    public IReadOnlyList<ModEntry> Entries => _entries;
    public IEnumerable<ScriptError> RecentErrors => _recentErrors;

    public void Initialize()
    {
        _host.ErrorReported += OnScriptError;
        EnsureDirectories();
        LoadAll(isReload: false, reason: "startup");
        _pollTimer = new Timer(_ => PollForChanges(), null, PollInterval, PollInterval);
    }

    public void Dispose()
    {
        _disposed = true;
        _pollTimer?.Dispose();
        _pollTimer = null;
        _host.UnloadAll();
        _host.ErrorReported -= OnScriptError;
        _loaded.Clear();
    }

    public void Reload(string reason)
    {
        if (_disposed) return;
        _log.Info($"Reloading all mods and scripts ({reason})...");
        LoadAll(isReload: true, reason);
    }

    public void Rescan(string reason)
    {
        if (_disposed) return;
        var current = ModCatalog.Signatures();
        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in current)
            if (!_loadedSignatures.TryGetValue(pair.Key, out var sig) || sig != pair.Value) changed.Add(pair.Key);
        foreach (var key in _loadedSignatures.Keys)
            if (!current.ContainsKey(key)) changed.Add(key);
        if (changed.Count > 0) ReloadChanged(changed, reason);
    }

    public void SetEnabled(ModEntry entry, bool enabled)
    {
        if (_disposed || !_settings.SetEnabled(ModCatalog.DisableKey(entry), enabled)) return;
        ReloadChanged(new HashSet<string>(StringComparer.Ordinal) { entry.Key }, enabled ? $"enabled {entry.Id}" : $"disabled {entry.Id}");
    }

    public bool IsEnabled(ModEntry entry) => _settings.IsEnabled(ModCatalog.DisableKey(entry));

    public event Action? EntriesChanged;
    public event Action<ScriptError>? ErrorAdded;

    private void LoadAll(bool isReload, string reason)
    {
        var stopwatch = Stopwatch.StartNew();
        _host.UnloadAll();
        _loaded.Clear();

        var previous = _entries.ToDictionary(e => e.Key, StringComparer.Ordinal);
        _entries = ModCatalog.Discover(_settings.Disabled, _environment);
        KeepErrorHistory(previous);
        _loadedSignatures = SignaturesOf(_entries);
        _pendingSignature = "";

        var attempted = LoadEntries(_entries);
        Finish(attempted, stopwatch, isReload, reason);
    }

    private void ReloadChanged(HashSet<string> changedKeys, string reason)
    {
        var stopwatch = Stopwatch.StartNew();
        var oldEntries = _entries.ToDictionary(e => e.Key, StringComparer.Ordinal);
        var newEntries = ModCatalog.Discover(_settings.Disabled, _environment);
        var newByKey = newEntries.ToDictionary(e => e.Key, StringComparer.Ordinal);

        var affected = new HashSet<string>(changedKeys, StringComparer.Ordinal);
        foreach (var entry in newEntries)
        {
            if (!oldEntries.TryGetValue(entry.Key, out var old)) affected.Add(entry.Key);
            else if (old.Id != entry.Id || StaticStatus(old) != entry.Status || (old.Message != entry.Message && entry.Status != ModStatus.Ready))
                affected.Add(entry.Key);
        }
        foreach (var key in oldEntries.Keys)
            if (!newByKey.ContainsKey(key)) affected.Add(key);

        ExpandDependents(affected, oldEntries.Values.Concat(newEntries));

        var keyOf = _loaded.ToDictionary(p => p.Value, p => p.Key);
        foreach (var mod in _host.Mods.Reverse().ToList())
        {
            if (!keyOf.TryGetValue(mod, out var key) || !affected.Contains(key)) continue;
            _host.Unload(mod);
            _loaded.Remove(key);
        }

        foreach (var entry in newEntries)
        {
            if (affected.Contains(entry.Key) || !oldEntries.TryGetValue(entry.Key, out var old)) continue;
            entry.Status = old.Status;
            entry.Message = old.Message;
            entry.LoadTime = old.LoadTime;
        }
        _entries = newEntries;
        KeepErrorHistory(oldEntries);
        _loadedSignatures = SignaturesOf(_entries);
        _pendingSignature = "";

        _log.Info($"Reloading {affected.Count} mod(s)/script(s) ({reason})...");
        var attempted = LoadEntries(_entries.Where(e => affected.Contains(e.Key)));

        var order = new Dictionary<ScriptMod, int>();
        for (var i = 0; i < _entries.Count; i++)
            if (_loaded.TryGetValue(_entries[i].Key, out var m)) order[m] = i;
        _host.SortMods((a, b) => Index(order, a).CompareTo(Index(order, b)));

        Finish(attempted, stopwatch, isReload: true, reason, affected);
    }

    private static int Index(Dictionary<ScriptMod, int> order, ScriptMod mod) => order.TryGetValue(mod, out var i) ? i : int.MaxValue;

    private void ExpandDependents(HashSet<string> affected, IEnumerable<ModEntry> allEntries)
    {
        var entries = allEntries.ToList();
        bool grew;
        do
        {
            grew = false;
            var affectedIds = new HashSet<string>(entries.Where(e => affected.Contains(e.Key) && e.Kind == ModKind.Mod).Select(e => e.Id), StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (affected.Contains(entry.Key)) continue;
                IEnumerable<string> uses = entry.Requires.Concat(entry.OptionalPresent);
                if (entry.Definition != null) uses = uses.Concat(entry.Definition.AllowedImports);
                if (_loaded.TryGetValue(entry.Key, out var mod)) uses = uses.Concat(mod.ImportedIds);
                if (!uses.Any(affectedIds.Contains)) continue;
                affected.Add(entry.Key);
                grew = true;
            }
        } while (grew);
    }

    private List<ModEntry> LoadEntries(IEnumerable<ModEntry> entries)
    {
        var attempted = new List<ModEntry>();
        foreach (var entry in entries)
        {
            if (!entry.CanLoad) continue;
            attempted.Add(entry);

            var missing = entry.Requires.FirstOrDefault(dep => _host.Find(dep) == null);
            if (missing != null)
            {
                entry.Status = ModStatus.DependencyFailed;
                entry.Message = $"dependency {missing} failed to load";
                _log.Warn($"{entry.Definition!.LogName}: not loaded, {entry.Message}.");
                continue;
            }

            var (mod, error) = _host.Load(entry.Definition!);
            if (mod != null)
            {
                _loaded[entry.Key] = mod;
                entry.Status = ModStatus.Loaded;
                entry.Message = null;
                entry.LoadTime = mod.LoadTime;
                if (_config.VerboseLogging) _log.Info($"Loaded {entry.Definition!.LogName} in {mod.LoadTime.TotalMilliseconds:0.0} ms");
            }
            else
            {
                entry.Status = ModStatus.Failed;
                entry.Message = error?.Message;
            }
        }
        return attempted;
    }

    private void Finish(List<ModEntry> attempted, Stopwatch stopwatch, bool isReload, string reason, ISet<string>? affected = null)
    {
        stopwatch.Stop();
        var loaded = attempted.Where(e => e.Status == ModStatus.Loaded).Select(e => (object?) e.Id).ToList();
        var failed = attempted.Where(e => e.Status != ModStatus.Loaded).Select(e => (object?) e.Id).ToList();
        var skipped = _entries.Where(e => e.Status is ModStatus.Disabled or ModStatus.Invalid or ModStatus.DuplicateId
            or ModStatus.MissingDependency or ModStatus.DependencyCycle).ToList();

        _log.Info($"{loaded.Count}/{attempted.Count} mod(s)/script(s) loaded in {stopwatch.Elapsed.TotalMilliseconds:0} ms" +
                  (failed.Count > 0 ? $", failed: {string.Join(", ", failed)}" : "") +
                  $". {_host.Mods.Count} running, {_host.ListenerCount} listener(s).");
        foreach (var entry in skipped.Where(e => e.Status != ModStatus.Disabled && (affected == null || affected.Contains(e.Key))))
            _log.Warn($"Mod {entry.Id} ({Path.GetFileName(entry.Key)}) not loaded: {entry.Message}");

        try
        {
            EntriesChanged?.Invoke();
        }
        catch (Exception e)
        {
            _log.Error($"EntriesChanged handler failed: {e}");
        }

        _host.Emit("scripts.loaded", new Dictionary<string, object?>
        {
            ["loaded"] = loaded,
            ["failed"] = failed,
            ["skipped"] = skipped.Select(e => (object?) new Dictionary<string, object?> { ["id"] = e.Id, ["reason"] = e.Message }).ToList(),
            ["durationMs"] = stopwatch.Elapsed.TotalMilliseconds,
            ["reload"] = isReload,
            ["reason"] = reason,
        });
    }

    private static ModStatus StaticStatus(ModEntry entry) =>
        entry.Status is ModStatus.Loaded or ModStatus.Failed or ModStatus.DependencyFailed ? ModStatus.Ready : entry.Status;

    private void KeepErrorHistory(Dictionary<string, ModEntry> previous)
    {
        foreach (var entry in _entries)
            if (previous.TryGetValue(entry.Key, out var old) && !ReferenceEquals(old, entry))
                foreach (var error in old.Errors.Reverse()) entry.Errors.AddFirst(error);
    }

    private void OnScriptError(ScriptError error)
    {
        _scriptLog.Error(error.ToString());
        if (!string.IsNullOrEmpty(error.Stack) && _config.VerboseLogging) _scriptLog.Info("  stack:\n" + error.Stack);

        _recentErrors.AddFirst(error);
        while (_recentErrors.Count > MaxRecentErrors) _recentErrors.RemoveLast();
        var entry = _entries.FirstOrDefault(e => e.Id == error.Mod && e.Definition != null);
        if (entry != null)
        {
            entry.Errors.AddFirst(error);
            while (entry.Errors.Count > MaxErrorsPerMod) entry.Errors.RemoveLast();
        }
        ErrorAdded?.Invoke(error);

        _host.Emit("scripts.error", new Dictionary<string, object?>
        {
            ["mod"] = error.Mod,
            ["script"] = error.Script,
            ["message"] = error.Message,
            ["line"] = error.Line > 0 ? error.Line : null,
            ["column"] = error.Column > 0 ? error.Column : null,
            ["phase"] = error.PhaseName,
            ["event"] = error.EventName,
            ["stack"] = error.Stack,
        });
    }

    private void EnsureDirectories()
    {
        BuiltinMods.Write(_log);
        Directory.CreateDirectory(ModCatalog.ScriptsDir);
        Directory.CreateDirectory(ModCatalog.ModsDir);
        Directory.CreateDirectory(Plugin.LogsDir);
        EditorSupport.Write(Plugin.DataDir);
    }

    private static Dictionary<string, string> SignaturesOf(IEnumerable<ModEntry> entries)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in entries) result[e.Key] = e.Signature;
        return result;
    }

    private void PollForChanges()
    {
        if (_disposed || !_config.HotReload || Volatile.Read(ref _reloadQueued) == 1) return;
        if (Interlocked.Exchange(ref _polling, 1) == 1) return;
        try
        {
            var current = ModCatalog.Signatures();
            var loaded = _loadedSignatures;
            var changed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in current)
                if (!loaded.TryGetValue(pair.Key, out var sig) || sig != pair.Value) changed.Add(pair.Key);
            foreach (var key in loaded.Keys)
                if (!current.ContainsKey(key)) changed.Add(key);
            if (changed.Count == 0)
            {
                _pendingSignature = "";
                return;
            }

            var combined = string.Join("\n", current.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value));
            if (combined != _pendingSignature)
            {
                _pendingSignature = combined;
                return;
            }

            if (Interlocked.Exchange(ref _reloadQueued, 1) == 1) return;
            _dispatcher.Enqueue(() =>
            {
                try
                {
                    if (!_disposed) ReloadChanged(changed, "file change");
                }
                catch (Exception e)
                {
                    _log.Error($"Reload failed: {e}");
                }
                finally
                {
                    Volatile.Write(ref _reloadQueued, 0);
                }
            });
        }
        catch (Exception e)
        {
            _log.Warn($"Script change check failed: {e.Message}");
        }
        finally
        {
            Volatile.Write(ref _polling, 0);
        }
    }
}
