using System;
using System.Collections.Generic;
using Jint;
using Jint.Native;
using Jint.Native.Json;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Pulse.Scripting;

internal static class Globals
{
    public static void Install(ScriptMod mod)
    {
        var engine = mod.Engine;
        engine.SetValue("console", CreateConsole(mod));
        engine.SetValue("setTimeout", new ClrFunction(engine, "setTimeout", (_, args) => AddTimer(mod, args, repeat: false), 2));
        engine.SetValue("setInterval", new ClrFunction(engine, "setInterval", (_, args) => AddTimer(mod, args, repeat: true), 2));
        var clear = new ClrFunction(engine, "clearTimeout", (_, args) =>
        {
            if (args.Length > 0 && args[0].IsNumber()) mod.ClearTimer((int) args[0].AsNumber());
            return JsValue.Undefined;
        }, 1);
        engine.SetValue("clearTimeout", clear);
        engine.SetValue("clearInterval", clear);
        engine.SetValue("pulse", CreatePulse(mod));
    }

    private static JsValue AddTimer(ScriptMod mod, JsValue[] args, bool repeat)
    {
        var name = repeat ? "setInterval" : "setTimeout";
        if (args.Length == 0 || !args[0].IsCallable())
            throw new JavaScriptException(mod.Engine.Intrinsics.TypeError, $"{name}: first argument must be a function");
        var delay = args.Length > 1 && args[1].IsNumber() ? args[1].AsNumber() : 0;
        var extra = Array.Empty<JsValue>();
        if (args.Length > 2)
        {
            extra = new JsValue[args.Length - 2];
            Array.Copy(args, 2, extra, 0, extra.Length);
        }
        return mod.AddTimer(args[0], delay, repeat, extra);
    }

    private static JsValue CreateConsole(ScriptMod mod)
    {
        var engine = mod.Engine;
        var log = mod.Host.Log;
        var console = new JsObject(engine);
        console.Set("log", Fn(engine, "log", args => log.Info(ScriptHost.Format(engine, mod.Definition.LogName, args))));
        console.Set("info", Fn(engine, "info", args => log.Info(ScriptHost.Format(engine, mod.Definition.LogName, args))));
        console.Set("debug", Fn(engine, "debug", args => log.Debug(ScriptHost.Format(engine, mod.Definition.LogName, args))));
        console.Set("warn", Fn(engine, "warn", args => log.Warn(ScriptHost.Format(engine, mod.Definition.LogName, args))));
        console.Set("error", Fn(engine, "error", args => log.Error(ScriptHost.Format(engine, mod.Definition.LogName, args))));
        return console;
    }

    private static JsValue CreatePulse(ScriptMod mod)
    {
        var engine = mod.Engine;
        var pulse = new JsObject(engine);
        pulse.Set("events", CreateEvents(mod));
        pulse.Set("config", CreateConfig(mod));
        pulse.Set("mod", CreateModInfo(mod));
        var mods = mod.Host.CreateModsObject(mod);
        mod.ModsObject = mods;
        pulse.Set("mods", mods);
        foreach (var api in mod.Host.Apis.PerModApis)
        {
            try
            {
                var value = api.Value(mod);
                pulse.Set(api.Key, value as JsValue ?? JsValue.FromObject(engine, value));
            }
            catch (Exception e)
            {
                mod.Host.Log.Error($"Could not create pulse.{api.Key} for {mod.Id}: {e.Message}");
            }
        }
        foreach (var api in mod.Host.Apis.Apis)
        {
            try
            {
                pulse.Set(api.Key, JsValue.FromObject(engine, api.Value));
            }
            catch (Exception e)
            {
                mod.Host.Log.Error($"Could not expose pulse.{api.Key} to {mod.Id}: {e.Message}");
            }
        }
        return pulse;
    }

    private static JsValue CreateEvents(ScriptMod mod)
    {
        var engine = mod.Engine;
        var events = new JsObject(engine);
        events.Set("on", new ClrFunction(engine, "on", (_, args) => Subscribe(mod, args, once: false), 2));
        events.Set("once", new ClrFunction(engine, "once", (_, args) => Subscribe(mod, args, once: true), 2));
        events.Set("off", new ClrFunction(engine, "off", (_, args) =>
        {
            var (name, callback) = ReadSubscriptionArgs(engine, args, "off");
            return mod.Events.Remove(name, callback);
        }, 2));
        events.Set("emit", new ClrFunction(engine, "emit", (_, args) =>
        {
            if (args.Length == 0 || !args[0].IsString())
                throw new JavaScriptException(engine.Intrinsics.TypeError, "pulse.events.emit: event name must be a string");
            var name = args[0].AsString();
            if (mod.Definition.Kind != ModKind.Mod || !name.StartsWith(mod.Id + ".", StringComparison.Ordinal))
                throw new JavaScriptException(engine.Intrinsics.Error,
                    mod.Definition.Kind == ModKind.Mod
                        ? $"pulse.events.emit: custom event names must start with \"{mod.Id}.\""
                        : "pulse.events.emit: only mods (with a mod.json) can emit events");
            mod.Host.EmitFromScript(mod, name, args.Length > 1 ? args[1] : JsValue.Undefined);
            return JsValue.Undefined;
        }, 2));
        return events;
    }

    private static JsValue Subscribe(ScriptMod mod, JsValue[] args, bool once)
    {
        var (name, callback) = ReadSubscriptionArgs(mod.Engine, args, once ? "once" : "on");
        mod.Events.Add(name, callback, mod.CurrentFile, once);
        return new ClrFunction(mod.Engine, "unsubscribe", (_, _) => mod.Events.Remove(name, callback));
    }

    private static (string name, JsValue callback) ReadSubscriptionArgs(Engine engine, JsValue[] args, string method)
    {
        var name = args.Length > 0 ? args[0] : JsValue.Undefined;
        var callback = args.Length > 1 ? args[1] : JsValue.Undefined;
        if (!name.IsString())
            throw new JavaScriptException(engine.Intrinsics.TypeError, $"pulse.events.{method}: event name must be a string");
        if (!callback.IsCallable())
            throw new JavaScriptException(engine.Intrinsics.TypeError, $"pulse.events.{method}: listener must be a function");
        return (name.AsString(), callback);
    }

    private static JsValue CreateConfig(ScriptMod mod)
    {
        var engine = mod.Engine;
        var storage = mod.Storage;
        var config = new JsObject(engine);
        config.Set("get", new ClrFunction(engine, "get", (_, args) =>
        {
            var key = ReadKey(engine, args, "get");
            if (!storage.TryGet(key, out var json)) return args.Length > 1 ? args[1] : JsValue.Undefined;
            return new JsonParser(engine).Parse(json);
        }, 2));
        config.Set("set", new ClrFunction(engine, "set", (_, args) =>
        {
            var key = ReadKey(engine, args, "set");
            var value = args.Length > 1 ? args[1] : JsValue.Undefined;
            var json = value.IsUndefined() ? JsValue.Undefined : new JsonSerializer(engine).Serialize(value);
            if (!json.IsString())
                throw new JavaScriptException(engine.Intrinsics.TypeError, $"pulse.config.set: value for '{key}' can't be stored as JSON (use remove() to delete a key)");
            storage.Set(key, json.AsString());
            return JsValue.Undefined;
        }, 2));
        config.Set("has", new ClrFunction(engine, "has", (_, args) => storage.TryGet(ReadKey(engine, args, "has"), out var _unused), 1));
        config.Set("remove", new ClrFunction(engine, "remove", (_, args) => storage.Remove(ReadKey(engine, args, "remove")), 1));
        config.Set("keys", new ClrFunction(engine, "keys", (_, _) =>
        {
            var keys = new List<JsValue>();
            foreach (var key in storage.Keys) keys.Add(key);
            return new JsArray(engine, keys.ToArray());
        }));
        return config;
    }

    private static string ReadKey(Engine engine, JsValue[] args, string method)
    {
        if (args.Length == 0 || !args[0].IsString())
            throw new JavaScriptException(engine.Intrinsics.TypeError, $"pulse.config.{method}: key must be a string");
        return args[0].AsString();
    }

    private static JsValue CreateModInfo(ScriptMod mod)
    {
        var engine = mod.Engine;
        var d = mod.Definition;
        var info = new JsObject(engine);
        info.Set("id", d.Id);
        info.Set("name", d.Name);
        info.Set("version", d.Version);
        info.Set("author", d.Author is null ? JsValue.Null : d.Author);
        info.Set("description", d.Description is null ? JsValue.Null : d.Description);
        info.Set("kind", d.Kind == ModKind.Mod ? "mod" : "script");
        info.Set("onUnload", new ClrFunction(engine, "onUnload", (_, args) =>
        {
            if (args.Length == 0 || !args[0].IsCallable())
                throw new JavaScriptException(engine.Intrinsics.TypeError, "pulse.mod.onUnload: expected a function");
            mod.AddUnloadCallback(args[0]);
            return JsValue.Undefined;
        }, 1));
        return info;
    }

    internal static ClrFunction Fn(Engine engine, string name, Action<JsValue[]> body) =>
        new(engine, name, (_, args) =>
        {
            body(args);
            return JsValue.Undefined;
        });
}
