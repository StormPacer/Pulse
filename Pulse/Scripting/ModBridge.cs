using System;
using System.Collections.Generic;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Pulse.Scripting;

internal static class ModBridge
{
    private const int MaxDepth = 32;

    public static JsValue Move(JsValue value, ScriptMod from, ScriptMod to) =>
        Move(value, from, to, 0, new Dictionary<ObjectInstance, JsValue>());

    public static JsValue[] MoveAll(JsValue[] values, ScriptMod from, ScriptMod to)
    {
        var result = new JsValue[values.Length];
        var seen = new Dictionary<ObjectInstance, JsValue>();
        for (var i = 0; i < values.Length; i++) result[i] = Move(values[i], from, to, 0, seen);
        return result;
    }

    private static JsValue Move(JsValue value, ScriptMod from, ScriptMod to, int depth, Dictionary<ObjectInstance, JsValue> seen)
    {
        if (value is not ObjectInstance obj) return value;
        if (seen.TryGetValue(obj, out var done)) return done;
        if (depth > MaxDepth)
            throw new JavaScriptException(to.Engine.Intrinsics.Error, $"value from {from.Id} is nested too deeply to pass between mods (max {MaxDepth})");

        if (obj.IsCallable()) return seen[obj] = Proxy(obj, JsValue.Undefined, from, to);
        switch (obj)
        {
            case ObjectWrapper wrapper:
                return JsValue.FromObject(to.Engine, wrapper.Target);
            case JsArray array:
            {
                var length = array.Length;
                var copy = new JsArray(to.Engine, length);
                seen[obj] = copy;
                for (uint i = 0; i < length; i++) copy.Push(Move(array[i], from, to, depth + 1, seen));
                return copy;
            }
            default:
            {
                var copy = new JsObject(to.Engine);
                seen[obj] = copy;
                foreach (var key in obj.GetOwnPropertyKeys(Types.String))
                {
                    var descriptor = obj.GetOwnProperty(key);
                    if (!descriptor.Enumerable) continue;
                    var item = obj.Get(key);
                    copy.Set(key, item.IsCallable() && item is ObjectInstance fn
                        ? Proxy(fn, obj, from, to)
                        : Move(item, from, to, depth + 1, seen));
                }
                CopyPrototypeMethods(obj, copy, from, to);
                return copy;
            }
        }
    }

    private static void CopyPrototypeMethods(ObjectInstance source, ObjectInstance target, ScriptMod from, ScriptMod to)
    {
        var objectPrototype = from.Engine.Intrinsics.Object.PrototypeObject;
        for (var proto = source.Prototype; proto != null && !ReferenceEquals(proto, objectPrototype); proto = proto.Prototype)
        {
            foreach (var key in proto.GetOwnPropertyKeys(Types.String))
            {
                if (key.AsString() == "constructor" || target.HasOwnProperty(key)) continue;
                var descriptor = proto.GetOwnProperty(key);
                if (descriptor.Get != null) continue;
                if (descriptor.Value is ObjectInstance fn && fn.IsCallable()) target.Set(key, Proxy(fn, source, from, to));
            }
        }
    }

    private static JsValue Proxy(ObjectInstance function, JsValue thisValue, ScriptMod from, ScriptMod to)
    {
        var name = function.Get("name");
        var label = name.IsString() && name.AsString().Length > 0 ? name.AsString() : "function";
        return new ClrFunction(to.Engine, label, (_, args) =>
        {
            if (!from.IsAlive)
                throw new JavaScriptException(to.Engine.Intrinsics.Error, $"{label}: mod {from.Id} was unloaded");
            JsValue result;
            try
            {
                result = from.Run(function, thisValue, MoveAll(args, to, from), from.CurrentFile);
            }
            catch (JavaScriptException e)
            {
                throw new JavaScriptException(to.Engine.Intrinsics.Error, $"{ScriptHost.SafeToString(e.Error)} (in {from.Id}.{label})");
            }
            catch (Exception e) when (e is TimeoutException or RecursionDepthOverflowException)
            {
                throw new JavaScriptException(to.Engine.Intrinsics.Error, $"{from.Id}.{label} took too long or recursed too deeply");
            }
            return Move(result, from, to);
        });
    }
}
