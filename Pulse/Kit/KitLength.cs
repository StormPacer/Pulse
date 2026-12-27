using System;
using System.Globalization;

namespace Pulse.Kit;

internal readonly struct KitLength
{
    public readonly float Value;
    public readonly bool Percent;
    public readonly bool IsAuto;

    private KitLength(float value, bool percent, bool auto)
    {
        Value = value;
        Percent = percent;
        IsAuto = auto;
    }

    public static readonly KitLength Auto = new(0, false, true);
    public static KitLength Units(float v) => new(v, false, false);

    public float? Resolve(float parent) => IsAuto ? null : Percent ? parent * Value / 100f : Value;

    public static KitLength Parse(object? value, string prop)
    {
        switch (value)
        {
            case null: return Auto;
            case double d: return Units(Check((float) d, prop));
            case float f: return Units(Check(f, prop));
            case int i: return Units(Check(i, prop));
            case string s:
                s = s.Trim();
                if (s.Length == 0 || s == "auto") return Auto;
                if (s.EndsWith("%", StringComparison.Ordinal) && float.TryParse(s.Substring(0, s.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
                    return new KitLength(Check(pct, prop), true, false);
                if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var units)) return Units(Check(units, prop));
                break;
        }
        throw new ArgumentException($"\"{prop}\" must be a number, a percentage like \"50%\" or \"auto\"");
    }

    private static float Check(float v, string prop) =>
        float.IsNaN(v) || float.IsInfinity(v) || v < 0 ? throw new ArgumentException($"\"{prop}\" must be >= 0") : v;
}
