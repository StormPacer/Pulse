using System;
using System.Collections.Generic;
using System.Linq;
using Pulse.Scripting;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Pulse.Patching;

internal sealed class PatchApi
{
    public const string Permission = "patch";

    private readonly PatchManager _manager;
    private readonly ScriptMod _mod;
    private readonly Engine _engine;

    public PatchApi(PatchManager manager, ScriptMod mod)
    {
        _manager = manager;
        _mod = mod;
        _engine = mod.Engine;
        mod.Unloading += m => manager.RemoveAll(m);
    }

    public JsValue Build()
    {
        var api = new JsObject(_engine);
        api.Set("allowed", _mod.Definition.HasPermission(Permission));
        api.Set("before", Fn("before", args => Add(PatchKind.Before, "pulse.patch.before", args), 4));
        api.Set("after", Fn("after", args => Add(PatchKind.After, "pulse.patch.after", args), 4));
        api.Set("replace", Fn("replace", args => Add(PatchKind.Replace, "pulse.patch.replace", args), 4));
        api.Set("methods", Fn("methods", args =>
        {
            var type = MethodLookup.FindType(Str(args, 0, "pulse.patch.methods", "a type name"), "pulse.patch.methods");
            return new JsArray(_engine, MethodLookup.DeclaredMethods(type).Select(m => (JsValue) MethodLookup.Signature(m)).ToArray());
        }, 1));
        api.Set("exists", Fn("exists", args =>
        {
            try
            {
                var type = MethodLookup.FindType(Str(args, 0, "pulse.patch.exists", "a type name"), "pulse.patch.exists");
                if (args.Length < 2 || args[1].IsUndefined()) return true;
                MethodLookup.FindMethod(type, Str(args, 1, "pulse.patch.exists", "a method name"), Params(args.Length > 2 ? args[2] : JsValue.Undefined, "pulse.patch.exists"), "pulse.patch.exists");
                return true;
            }
            catch (ScriptArgumentException)
            {
                return false;
            }
        }, 3));
        api.Set("list", Fn("list", _ => new JsArray(_engine, _manager.PatchesOf(_mod.Id).Select(p => Stats(p)).ToArray()), 0));
        api.Set("getField", Fn("getField", args =>
        {
            RequirePermission("pulse.patch.getField");
            var (target, type) = FieldOwner(args, "pulse.patch.getField");
            var field = Fields.Find(type, Str(args, 1, "pulse.patch.getField", "a field name"), "pulse.patch.getField");
            if (!field.IsStatic && target == null) throw new ScriptArgumentException($"pulse.patch.getField: {field.Name} is an instance field; pass an object");
            return ClrConvert.ToJs(_engine, field.GetValue(field.IsStatic ? null : target));
        }, 2));
        api.Set("setField", Fn("setField", args =>
        {
            RequirePermission("pulse.patch.setField");
            var (target, type) = FieldOwner(args, "pulse.patch.setField");
            var field = Fields.Find(type, Str(args, 1, "pulse.patch.setField", "a field name"), "pulse.patch.setField");
            if (!field.IsStatic && target == null) throw new ScriptArgumentException($"pulse.patch.setField: {field.Name} is an instance field; pass an object");
            Fields.Set(field, field.IsStatic ? null : target, args.Length > 2 ? args[2] : JsValue.Undefined, "pulse.patch.setField");
            return JsValue.Undefined;
        }, 3));
        return api;
    }

    private JsValue Add(PatchKind kind, string method, JsValue[] args)
    {
        RequirePermission(method);
        var typeName = Str(args, 0, method, "a type name");
        var methodName = Str(args, 1, method, "a method name");
        var handler = args.Length > 2 ? args[2] : JsValue.Undefined;
        if (!handler.IsCallable()) throw new ScriptArgumentException($"{method}: expected a handler function as the third argument");

        IReadOnlyList<string>? parameters = null;
        var priority = 0;
        if (args.Length > 3 && !args[3].IsUndefined() && !args[3].IsNull())
        {
            if (args[3] is not ObjectInstance options || options.IsCallable()) throw new ScriptArgumentException($"{method}: options must be an object");
            parameters = Params(options.Get("params"), method);
            var p = options.Get("priority");
            if (!p.IsUndefined())
            {
                if (!p.IsNumber() || double.IsNaN(p.AsNumber())) throw new ScriptArgumentException($"{method}: \"priority\" must be a number");
                priority = (int) Math.Max(-1000, Math.Min(1000, p.AsNumber()));
            }
        }

        var type = MethodLookup.FindType(typeName, method);
        var target = MethodLookup.FindMethod(type, methodName, parameters, method);
        var patch = _manager.Add(_mod, kind, target, handler, priority, _mod.CurrentFile);
        return Handle(patch);
    }

    private JsValue Handle(JsPatch patch)
    {
        var handle = new JsObject(_engine);
        handle.Set("id", patch.Id);
        handle.Set("target", $"{patch.Target.Method.DeclaringType?.FullName}: {MethodLookup.Signature(patch.Target.Method)}");
        handle.Set("kind", patch.KindName);
        handle.Set("isEnabled", Fn("isEnabled", _ => patch.Active, 0));
        handle.Set("enable", Fn("enable", _ =>
        {
            if (patch.Removed) throw new ScriptArgumentException("patch.enable: the patch was removed");
            patch.ResetGuard();
            patch.Enabled = true;
            return JsValue.Undefined;
        }, 0));
        handle.Set("disable", Fn("disable", _ =>
        {
            patch.Enabled = false;
            return JsValue.Undefined;
        }, 0));
        handle.Set("remove", Fn("remove", _ =>
        {
            _manager.Remove(patch);
            return JsValue.Undefined;
        }, 0));
        handle.Set("stats", Fn("stats", _ => Stats(patch), 0));
        return handle;
    }

    private JsValue Stats(JsPatch p) => ScriptHost.ToJs(_engine, new Dictionary<string, object?>
    {
        ["id"] = p.Id,
        ["target"] = p.Target.Name,
        ["kind"] = p.KindName,
        ["enabled"] = p.Active,
        ["disabledReason"] = p.DisabledReason,
        ["removed"] = p.Removed,
        ["calls"] = p.Calls,
        ["errors"] = p.Errors,
        ["slowCalls"] = p.SlowCalls,
        ["skippedOffThread"] = p.SkippedOffThread,
        ["skippedNested"] = p.SkippedNested,
        ["totalMs"] = JsPatch.Ms(p.TotalTicks),
        ["avgMs"] = p.Calls > 0 ? JsPatch.Ms(p.TotalTicks) / p.Calls : 0.0,
        ["maxMs"] = JsPatch.Ms(p.MaxTicks),
    });

    private (object? target, Type type) FieldOwner(JsValue[] args, string method)
    {
        var owner = args.Length > 0 ? args[0] : JsValue.Undefined;
        if (owner.IsString()) return (null, MethodLookup.FindType(owner.AsString(), method));
        if (owner is ObjectWrapper wrapper) return (wrapper.Target, wrapper.Target.GetType());
        throw new ScriptArgumentException($"{method}: expected a game object (from call.instance, call.args, ...) or a type name for static fields");
    }

    private void RequirePermission(string method)
    {
        if (!_mod.Definition.HasPermission(Permission))
            throw new ScriptArgumentException(_mod.Definition.Kind == ModKind.Mod
                ? $"{method}: this mod needs \"permissions\": [\"patch\"] in its mod.json"
                : $"{method}: only mods (a folder with mod.json and \"permissions\": [\"patch\"]) can patch methods, not loose scripts");
    }

    private static IReadOnlyList<string>? Params(JsValue value, string method)
    {
        if (value.IsUndefined() || value.IsNull()) return null;
        if (value is not JsArray array) throw new ScriptArgumentException($"{method}: \"params\" must be an array of type names, e.g. [\"float\", \"NoteData\"]");
        var list = new List<string>();
        for (uint i = 0; i < array.Length; i++)
        {
            var item = array.Get(i);
            if (!item.IsString()) throw new ScriptArgumentException($"{method}: \"params\" must contain type names (strings)");
            list.Add(item.AsString());
        }
        return list;
    }

    private static string Str(JsValue[] args, int index, string method, string what)
    {
        if (args.Length <= index || !args[index].IsString() || args[index].AsString().Trim().Length == 0)
            throw new ScriptArgumentException($"{method}: expected {what} as argument {index + 1}");
        return args[index].AsString();
    }

    private ClrFunction Fn(string name, Func<JsValue[], JsValue> body, int length) => new(_engine, name, (_, args) =>
    {
        try
        {
            return body(args);
        }
        catch (ScriptArgumentException e)
        {
            throw new JavaScriptException(_engine.Intrinsics.Error, e.Message);
        }
    }, length);
}
