using System;

namespace Pulse.Kit;

internal enum KitDirection { Column, Row }

internal enum KitAlign { Start, Center, End, Stretch }

internal enum KitJustify { Start, Center, End, Between, Around, Evenly }

internal sealed class KitStyle
{
    public KitLength Width = KitLength.Auto, Height = KitLength.Auto;
    public KitLength MinWidth = KitLength.Auto, MinHeight = KitLength.Auto, MaxWidth = KitLength.Auto, MaxHeight = KitLength.Auto;
    public float Grow;
    public float Shrink = 1;
    public KitDirection Direction = KitDirection.Column;
    public float Gap;
    public KitEdges Padding, Margin;
    public KitAlign AlignItems = KitAlign.Stretch;
    public KitAlign? AlignSelf;
    public KitJustify Justify = KitJustify.Start;
    public bool Absolute;
    public float? Left, Top, Right, Bottom;
    public bool Hidden;

    public float ClampWidth(float w, float parent) => Clamp(w, MinWidth.Resolve(parent), MaxWidth.Resolve(parent));
    public float ClampHeight(float h, float parent) => Clamp(h, MinHeight.Resolve(parent), MaxHeight.Resolve(parent));

    private static float Clamp(float v, float? min, float? max)
    {
        if (max != null && v > max.Value) v = max.Value;
        if (min != null && v < min.Value) v = min.Value;
        return Math.Max(0, v);
    }

    public static KitAlign ParseAlign(string s, string prop) => s switch
    {
        "start" or "left" or "top" => KitAlign.Start,
        "center" or "middle" => KitAlign.Center,
        "end" or "right" or "bottom" => KitAlign.End,
        "stretch" => KitAlign.Stretch,
        _ => throw new ArgumentException($"\"{prop}\" must be start, center, end or stretch"),
    };

    public static KitJustify ParseJustify(string s) => s switch
    {
        "start" => KitJustify.Start,
        "center" => KitJustify.Center,
        "end" => KitJustify.End,
        "between" or "space-between" => KitJustify.Between,
        "around" or "space-around" => KitJustify.Around,
        "evenly" or "space-evenly" => KitJustify.Evenly,
        _ => throw new ArgumentException("\"justify\" must be start, center, end, between, around or evenly"),
    };
}
