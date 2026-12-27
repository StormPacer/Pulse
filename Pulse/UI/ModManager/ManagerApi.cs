using System;
using System.Collections.Generic;
using System.Linq;
using Jint;
using Jint.Native;
using Jint.Runtime.Interop;
using Pulse.Patching;
using Pulse.Scripting;
using Pulse.Services;
using Zenject;

namespace Pulse.UI.ModManager;

internal sealed class ManagerApi : IInitializable, IDisposable
{
    private const int MaxErrorsShown = 8;

    private readonly ApiRegistry _apis;
    private readonly ScriptManager _scripts;
    private readonly PatchManager _patches;
    private readonly ThreadDispatcher _dispatcher;
    private readonly Kit.KitRegistry _kit;
    private readonly PluginConfig _config;
    private readonly List<(ScriptMod mod, JsValue fn)> _listeners = new();
    private bool _notifyQueued;

    public ManagerApi(ApiRegistry apis, ScriptManager scripts, PatchManager patches, ThreadDispatcher dispatcher, Kit.KitRegistry kit, PluginConfig config)
    {
        _apis = apis;
        _scripts = scripts;
        _patches = patches;
        _dispatcher = dispatcher;
        _kit = kit;
        _config = config;
    }

    public void Initialize()
    {
        _apis.RegisterPerMod("manager", mod => mod.Definition.Builtin ? Build(mod) : JsValue.Undefined);
        _scripts.EntriesChanged += QueueNotify;
        _scripts.ErrorAdded += OnError;
        _kit.Added += OnScreensChanged;
        _kit.Removed += OnScreensChanged;
    }

    public void Dispose()
    {
        _scripts.EntriesChanged -= QueueNotify;
        _scripts.ErrorAdded -= OnError;
        _kit.Added -= OnScreensChanged;
        _kit.Removed -= OnScreensChanged;
    }

    private void OnScreensChanged(Kit.KitScreen screen) => QueueNotify();

    private void OnError(ScriptError error) => QueueNotify();

    private void QueueNotify()
    {
        if (_notifyQueued) return;
        _notifyQueued = true;
        _dispatcher.Enqueue(() =>
        {
            _notifyQueued = false;
            foreach (var (mod, fn) in _listeners.ToArray())
                if (mod.IsAlive) mod.TryCall(fn, JsValue.Undefined, Array.Empty<JsValue>(), "pulse.manager.onChange", out _, ScriptErrorPhase.Event);
        });
    }

    private JsValue Build(ScriptMod mod)
    {
        var engine = mod.Engine;
        mod.Unloading += m => _listeners.RemoveAll(l => l.mod == m);
        var api = new JsObject(engine);
        api.Set("entries", Fn(engine, "entries", _ => JsValue.FromObject(engine, Entries())));
        api.Set("setEnabled", Fn(engine, "setEnabled", args =>
        {
            var key = args.Length > 0 && args[0].IsString() ? args[0].AsString() : throw new ScriptArgumentException("pulse.manager.setEnabled: expected a key");
            var on = args.Length > 1 && args[1].IsBoolean() ? args[1].AsBoolean() : throw new ScriptArgumentException("pulse.manager.setEnabled: expected true or false");
            var entry = _scripts.Entries.FirstOrDefault(e => e.Key == key) ?? throw new ScriptArgumentException($"pulse.manager.setEnabled: no mod {key}");
            if (entry.Builtin) throw new ScriptArgumentException("Pulse's own mods can't be turned off.");
            if (on != _scripts.IsEnabled(entry)) _scripts.SetEnabled(entry, on);
            return JsValue.Undefined;
        }));
        api.Set("reloadAll", Fn(engine, "reloadAll", _ =>
        {
            _dispatcher.Enqueue(() => _scripts.Reload("mod manager"));
            return JsValue.Undefined;
        }));
        api.Set("settings", Fn(engine, "settings", _ => JsValue.FromObject(engine, new Dictionary<string, object?>
        {
            ["verboseLogging"] = _config.VerboseLogging,
            ["hotReload"] = _config.HotReload,
        })));
        api.Set("setSetting", Fn(engine, "setSetting", args =>
        {
            var name = args.Length > 0 && args[0].IsString() ? args[0].AsString() : throw new ScriptArgumentException("pulse.manager.setSetting: expected a setting name");
            var on = args.Length > 1 && args[1].IsBoolean() ? args[1].AsBoolean() : throw new ScriptArgumentException("pulse.manager.setSetting: expected true or false");
            switch (name)
            {
                case "verboseLogging": _config.VerboseLogging = on; break;
                case "hotReload": _config.HotReload = on; break;
                default: throw new ScriptArgumentException($"pulse.manager.setSetting: unknown setting {name}");
            }
            return JsValue.Undefined;
        }));
        api.Set("openScreen", Fn(engine, "openScreen", args =>
        {
            var index = args.Length > 0 && args[0].IsNumber() ? (int) args[0].AsNumber() : throw new ScriptArgumentException("pulse.manager.openScreen: expected a screen id");
            var screen = _kit.Screens.FirstOrDefault(s => s.Id == index && !s.Removed);
            if (screen == null || _kit.Presenter == null) return false;
            _kit.Presenter.Activate(screen);
            return true;
        }));
        api.Set("onChange", Fn(engine, "onChange", args =>
        {
            if (args.Length == 0 || !args[0].IsCallable()) throw new ScriptArgumentException("pulse.manager.onChange: expected a function");
            _listeners.Add((mod, args[0]));
            return JsValue.Undefined;
        }));
        api.PreventExtensions();
        return api;
    }

    private static ClrFunction Fn(Engine engine, string name, Func<JsValue[], JsValue> body) => new(engine, name, (_, args) => body(args));

    private object?[] Entries() => _scripts.Entries.Where(e => !e.Builtin).Select(Entry).ToArray();

    private Dictionary<string, object?> Entry(ModEntry entry)
    {
        var d = entry.Definition;
        var patches = entry.Kind == ModKind.Mod ? _patches.PatchesOf(entry.Id) : Array.Empty<JsPatch>();
        return new Dictionary<string, object?>
        {
            ["key"] = entry.Key,
            ["id"] = entry.Id,
            ["kind"] = entry.Kind == ModKind.Script ? "script" : "mod",
            ["name"] = d?.Name is { Length: > 0 } n ? n : entry.Id,
            ["version"] = d?.Version,
            ["author"] = d?.Author,
            ["description"] = d?.Description,
            ["status"] = entry.Status.ToString(),
            ["message"] = entry.Status == ModStatus.Disabled ? null : entry.Message,
            ["enabled"] = _scripts.IsEnabled(entry),
            ["canToggle"] = entry.Status is not (ModStatus.Invalid or ModStatus.DuplicateId),
            ["loadMs"] = Math.Round(entry.LoadTime.TotalMilliseconds),
            ["requires"] = entry.Requires.Select(r => (object?) (entry.Ranges.TryGetValue(r, out var range) ? $"{r} {range}" : r)).ToArray(),
            ["optional"] = entry.OptionalPresent.Select(o => (object?) o).ToArray(),
            ["permissions"] = d == null ? Array.Empty<object?>() : d.Permissions.Select(p => (object?) p).ToArray(),
            ["screens"] = entry.Kind == ModKind.Mod
                ? _kit.Screens.Where(s => !s.Removed && s.Mod.Id == entry.Id).Select(s => (object?) new Dictionary<string, object?>
                {
                    ["id"] = s.Id,
                    ["text"] = s.Text,
                    ["hint"] = s.Hint,
                }).ToArray()
                : Array.Empty<object?>(),
            ["errorCount"] = entry.Errors.Count,
            ["errors"] = entry.Errors.Take(MaxErrorsShown).Select(e => (object?) e.ToString()).ToArray(),
            ["patches"] = patches.Select(p => (object?) new Dictionary<string, object?>
            {
                ["target"] = p.Target.Name,
                ["kind"] = p.KindName,
                ["active"] = p.Active,
                ["disabledReason"] = p.DisabledReason,
                ["calls"] = p.Calls,
                ["avgMs"] = p.Calls > 0 ? JsPatch.Ms(p.TotalTicks) / p.Calls : 0,
                ["maxMs"] = JsPatch.Ms(p.MaxTicks),
                ["errors"] = p.Errors,
                ["offThread"] = p.SkippedOffThread,
            }).ToArray(),
        };
    }
}
