using System;
using System.Collections.Generic;
using System.Globalization;
using Pulse.Game;
using Pulse.Scripting;
using Jint;
using Jint.Native;
using Jint.Runtime;
using Jint.Runtime.Interop;
using UnityEngine;

namespace Pulse.Patching;

internal static class ClrConvert
{
    public static JsValue ToJs(Engine engine, object? value)
    {
        switch (value)
        {
            case null: return JsValue.Null;
            case JsValue js: return js;
            case string s: return s;
            case bool b: return b;
            case char c: return c.ToString();
            case int i: return i;
            case float f: return f;
            case double d: return d;
            case long l: return l;
            case byte or sbyte or short or ushort or uint or ulong or decimal:
                return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            case Enum e: return e.ToString();
            case Vector3 v: return ScriptHost.ToJs(engine, ScriptData.Vector(v));
            case Vector2 v: return ScriptHost.ToJs(engine, new Dictionary<string, object?> { ["x"] = v.x, ["y"] = v.y });
            case Quaternion q: return ScriptHost.ToJs(engine, new Dictionary<string, object?> { ["x"] = q.x, ["y"] = q.y, ["z"] = q.z, ["w"] = q.w });
            case Color c: return ScriptHost.ToJs(engine, ScriptData.Color(c));
            default: return JsValue.FromObject(engine, value);
        }
    }

    public static object? FromJs(JsValue value, Type type, string what)
    {
        if (type.IsByRef) type = type.GetElementType()!;
        var nullable = Nullable.GetUnderlyingType(type);

        if (value.IsUndefined() || value.IsNull())
        {
            if (!type.IsValueType || nullable != null) return null;
            throw new ScriptArgumentException($"{what}: null/undefined can't be a {Name(type)}");
        }
        if (nullable != null) type = nullable;

        if (value is ObjectWrapper wrapper && type.IsInstanceOfType(wrapper.Target)) return wrapper.Target;
        if (type == typeof(object)) return value.ToObject();
        if (type == typeof(string)) return TypeConverter.ToString(value);
        if (type == typeof(bool))
        {
            if (!value.IsBoolean()) throw new ScriptArgumentException($"{what}: expected a boolean for {Name(type)}");
            return value.AsBoolean();
        }
        if (type.IsEnum)
        {
            if (value.IsString())
            {
                try
                {
                    return Enum.Parse(type, value.AsString(), ignoreCase: true);
                }
                catch (ArgumentException)
                {
                    throw new ScriptArgumentException($"{what}: \"{value.AsString()}\" isn't a {Name(type)} ({string.Join(", ", Enum.GetNames(type))})");
                }
            }
            if (value.IsNumber()) return Enum.ToObject(type, (long) value.AsNumber());
            throw new ScriptArgumentException($"{what}: expected a {Name(type)} name or number");
        }
        if (type.IsPrimitive || type == typeof(decimal))
        {
            if (!value.IsNumber()) throw new ScriptArgumentException($"{what}: expected a number for {Name(type)}");
            var n = value.AsNumber();
            if (double.IsNaN(n) || double.IsInfinity(n))
            {
                if (type == typeof(float)) return (float) n;
                if (type == typeof(double)) return n;
                throw new ScriptArgumentException($"{what}: {n} can't be a {Name(type)}");
            }
            try
            {
                if (type == typeof(char)) return Convert.ToChar((int) n);
                if (type != typeof(float) && type != typeof(double) && type != typeof(decimal) && Math.Floor(n) != n)
                    throw new ScriptArgumentException($"{what}: {n} isn't a whole number ({Name(type)})");
                return Convert.ChangeType(n, type, CultureInfo.InvariantCulture);
            }
            catch (OverflowException)
            {
                throw new ScriptArgumentException($"{what}: {n} is out of range for {Name(type)}");
            }
        }
        if (type == typeof(Vector3)) return ScriptData.ParseVector(value.ToObject(), what);
        if (type == typeof(Color)) return ScriptData.ParseColor(value.ToObject(), what);
        if (type == typeof(Vector2))
        {
            var v = ScriptData.ParseVector(WithZ(value.ToObject()), what);
            return new Vector2(v.x, v.y);
        }
        if (value is ObjectWrapper other)
            throw new ScriptArgumentException($"{what}: a {Name(other.Target.GetType())} can't be used as {Name(type)}");
        throw new ScriptArgumentException($"{what}: can't convert a JS {value.Type.ToString().ToLowerInvariant()} to {Name(type)}");
    }

    private static object? WithZ(object? value)
    {
        if (value is not IDictionary<string, object> obj || obj.ContainsKey("z")) return value;
        var copy = new Dictionary<string, object>(obj) { ["z"] = 0.0 };
        return copy;
    }

    public static string Name(Type type)
    {
        if (type.IsByRef) return "ref " + Name(type.GetElementType()!);
        if (!type.IsGenericType) return type.Name;
        var name = type.Name;
        var tick = name.IndexOf('`');
        if (tick > 0) name = name.Substring(0, tick);
        return $"{name}<{string.Join(", ", Array.ConvertAll(type.GetGenericArguments(), Name))}>";
    }
}
