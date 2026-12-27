using System;
using System.Collections.Generic;
using System.Globalization;
using Pulse.Scripting;
using UnityEngine;

namespace Pulse.Game;

internal static class ScriptData
{
    private static readonly string[] NoteTypes = { "note", "bomb", "chainHead", "chainLink" };
    private static readonly string[] CutDirections = { "up", "down", "left", "right", "upLeft", "upRight", "downLeft", "downRight", "any", "none" };

    public static string NoteType(NoteData.GameplayType type) => Name(NoteTypes, (int) type);
    public static string CutDirection(NoteCutDirection direction) => Name(CutDirections, (int) direction);

    public static string? NoteColor(ColorType color) => color switch
    {
        ColorType.ColorA => "red",
        ColorType.ColorB => "blue",
        _ => null,
    };

    public static string Hand(SaberType saber) => saber == SaberType.SaberA ? "left" : "right";

    private static string Name(string[] names, int index) =>
        index >= 0 && index < names.Length ? names[index] : index.ToString(CultureInfo.InvariantCulture);

    public static Dictionary<string, object?> Vector(Vector3 v) => new() { ["x"] = v.x, ["y"] = v.y, ["z"] = v.z };

    public static Dictionary<string, object?> Color(Color c) => new() { ["r"] = c.r, ["g"] = c.g, ["b"] = c.b, ["a"] = c.a };

    public static bool IsLeftHand(object? hand)
    {
        if (hand is string s)
        {
            if (s.Equals("left", StringComparison.OrdinalIgnoreCase)) return true;
            if (s.Equals("right", StringComparison.OrdinalIgnoreCase)) return false;
        }
        throw new ScriptArgumentException($"hand must be \"left\" or \"right\", got {Describe(hand)}");
    }

    public static Color ParseColor(object? value, string what)
    {
        switch (value)
        {
            case string s when ColorUtility.TryParseHtmlString(s, out var parsed) && s.StartsWith("#", StringComparison.Ordinal):
                return parsed;
            case IDictionary<string, object> obj:
                return new Color(
                    Number(obj, "r", what), Number(obj, "g", what), Number(obj, "b", what),
                    obj.ContainsKey("a") ? Number(obj, "a", what) : 1f);
            default:
                throw new ScriptArgumentException($"{what} must be \"#rrggbb\" or {{ r, g, b, a }} (0-1), got {Describe(value)}");
        }
    }

    public static Vector3 ParseVector(object? value, string what)
    {
        if (value is IDictionary<string, object> obj)
            return new Vector3(Number(obj, "x", what), Number(obj, "y", what), Number(obj, "z", what));
        throw new ScriptArgumentException($"{what} must be {{ x, y, z }}, got {Describe(value)}");
    }

    public static float Option(IDictionary<string, object>? options, string key, float fallback, float min, float max)
    {
        if (options == null || !options.TryGetValue(key, out var raw) || raw == null) return fallback;
        if (!TryNumber(raw, out var d)) throw new ScriptArgumentException($"option '{key}' must be a number, got {Describe(raw)}");
        return Mathf.Clamp((float) d, min, max);
    }

    public static bool Option(IDictionary<string, object>? options, string key, bool fallback)
    {
        if (options == null || !options.TryGetValue(key, out var raw) || raw == null) return fallback;
        return raw is bool b ? b : throw new ScriptArgumentException($"option '{key}' must be true or false, got {Describe(raw)}");
    }

    public static IDictionary<string, object>? Options(object? options) => options switch
    {
        null => null,
        IDictionary<string, object> obj => obj,
        _ => throw new ScriptArgumentException($"options must be an object, got {Describe(options)}"),
    };

    private static float Number(IDictionary<string, object> obj, string key, string what)
    {
        if (obj.TryGetValue(key, out var raw) && TryNumber(raw, out var d)) return (float) d;
        throw new ScriptArgumentException($"{what}.{key} must be a number");
    }

    private static bool TryNumber(object? raw, out double value)
    {
        value = raw switch
        {
            double d => d,
            int i => i,
            long l => l,
            float f => f,
            _ => double.NaN,
        };
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    private static string Describe(object? value) => value switch
    {
        null => "nothing",
        string s => $"\"{s}\"",
        double d => d.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        IDictionary<string, object> => "an object",
        _ => value.GetType().Name,
    };
}
