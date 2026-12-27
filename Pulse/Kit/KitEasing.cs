using System;
using System.Collections.Generic;
using UnityEngine;

namespace Pulse.Kit;

internal static class KitEasing
{
    public static float Linear(float t) => t;
    public static float OutCubic(float t) => 1 - Mathf.Pow(1 - t, 3);

    private const float C1 = 1.70158f, C2 = C1 * 1.525f, C3 = C1 + 1, C4 = 2 * Mathf.PI / 3;

    private static readonly Dictionary<string, Func<float, float>> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["linear"] = Linear,
        ["inQuad"] = t => t * t,
        ["outQuad"] = t => 1 - (1 - t) * (1 - t),
        ["inOutQuad"] = t => t < 0.5f ? 2 * t * t : 1 - Mathf.Pow(-2 * t + 2, 2) / 2,
        ["inCubic"] = t => t * t * t,
        ["outCubic"] = OutCubic,
        ["inOutCubic"] = t => t < 0.5f ? 4 * t * t * t : 1 - Mathf.Pow(-2 * t + 2, 3) / 2,
        ["inQuart"] = t => t * t * t * t,
        ["outQuart"] = t => 1 - Mathf.Pow(1 - t, 4),
        ["inOutQuart"] = t => t < 0.5f ? 8 * t * t * t * t : 1 - Mathf.Pow(-2 * t + 2, 4) / 2,
        ["inExpo"] = t => t <= 0 ? 0 : Mathf.Pow(2, 10 * t - 10),
        ["outExpo"] = t => t >= 1 ? 1 : 1 - Mathf.Pow(2, -10 * t),
        ["inOutExpo"] = t => t <= 0 ? 0 : t >= 1 ? 1 : t < 0.5f ? Mathf.Pow(2, 20 * t - 10) / 2 : (2 - Mathf.Pow(2, -20 * t + 10)) / 2,
        ["inBack"] = t => C3 * t * t * t - C1 * t * t,
        ["outBack"] = t => 1 + C3 * Mathf.Pow(t - 1, 3) + C1 * Mathf.Pow(t - 1, 2),
        ["inOutBack"] = t => t < 0.5f
            ? Mathf.Pow(2 * t, 2) * ((C2 + 1) * 2 * t - C2) / 2
            : (Mathf.Pow(2 * t - 2, 2) * ((C2 + 1) * (t * 2 - 2) + C2) + 2) / 2,
        ["outElastic"] = t => t <= 0 ? 0 : t >= 1 ? 1 : Mathf.Pow(2, -10 * t) * Mathf.Sin((t * 10 - 0.75f) * C4) + 1,
        ["outBounce"] = OutBounce,
        ["spring"] = t => 1 - Mathf.Exp(-6 * t) * Mathf.Cos(9 * t),
    };

    private static float OutBounce(float t)
    {
        const float n = 7.5625f, d = 2.75f;
        if (t < 1 / d) return n * t * t;
        if (t < 2 / d) return n * (t -= 1.5f / d) * t + 0.75f;
        if (t < 2.5 / d) return n * (t -= 2.25f / d) * t + 0.9375f;
        return n * (t -= 2.625f / d) * t + 0.984375f;
    }

    public static Func<float, float> Parse(string name) =>
        Named.TryGetValue(name, out var f) ? f : throw new ArgumentException($"unknown easing \"{name}\" (try {string.Join(", ", Named.Keys)})");

    public static IEnumerable<string> Names => Named.Keys;
}
