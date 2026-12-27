using System;
using System.Collections.Generic;
using UnityEngine;

namespace Pulse.Kit;

internal sealed partial class KitNode
{
    private void SetTransitions(object? value)
    {
        Transitions.Clear();
        DefaultTransition = null;
        switch (value)
        {
            case null: return;
            case double or float or int:
                DefaultTransition = Timing(value, "transition", 200);
                return;
            case IDictionary<string, object?> map:
                foreach (var pair in map)
                {
                    if (pair.Key is "all" or "default") DefaultTransition = Timing(pair.Value, "transition." + pair.Key, 200);
                    else Transitions[ChannelOf(pair.Key)] = Timing(pair.Value, "transition." + pair.Key, 200);
                }
                return;
            default:
                throw new ArgumentException("\"transition\" must be a duration in ms or { prop: ms | { duration, easing, delay } }");
        }
    }

    private static (Dictionary<KitChannel, Vector4>?, KitTiming) Spec(object? value, string key, float defaultMs)
    {
        if (value == null) return (null, KitTiming.Default(defaultMs));
        if (value is not IDictionary<string, object?> map) throw new ArgumentException($"\"{key}\" must be an object like {{ opacity: 0, translateY: 4, duration: 200 }}");
        var timing = Timing(map, key, defaultMs);
        var channels = new Dictionary<KitChannel, Vector4>();
        foreach (var pair in map)
        {
            if (pair.Key is "duration" or "easing" or "delay" or "repeat" or "yoyo") continue;
            var channel = ChannelOf(pair.Key);
            channels[channel] = ChannelValue(channel, pair.Value, $"{key}.{pair.Key}");
        }
        return (channels, timing);
    }

    public static Dictionary<KitChannel, Vector4> Channels(object? value, string key)
    {
        if (value is not IDictionary<string, object?> map) throw new ArgumentException($"\"{key}\" must be an object like {{ scale: 1.05, bgColor: \"#ffffff22\" }}");
        var channels = new Dictionary<KitChannel, Vector4>();
        foreach (var pair in map)
        {
            if (pair.Key is "duration" or "easing" or "delay" or "repeat" or "yoyo") continue;
            var channel = ChannelOf(pair.Key);
            channels[channel] = ChannelValue(channel, pair.Value, $"{key}.{pair.Key}");
        }
        return channels;
    }

    public static KitChannel ChannelOf(string name) => name switch
    {
        "opacity" => KitChannel.Opacity,
        "scale" => KitChannel.Scale,
        "translateX" or "x" => KitChannel.TranslateX,
        "translateY" or "y" => KitChannel.TranslateY,
        "rotate" => KitChannel.Rotate,
        "color" => KitChannel.Color,
        "bgColor" => KitChannel.BgColor,
        "width" => KitChannel.Width,
        "height" => KitChannel.Height,
        _ => throw new ArgumentException($"\"{name}\" can't be animated (opacity, scale, translateX, translateY, rotate, color, bgColor, width, height)"),
    };

    public static Vector4 ChannelValue(KitChannel channel, object? value, string key) =>
        channel is KitChannel.Color or KitChannel.BgColor ? KitColor.Parse(value, key) : F(Number(value, key));

    public static KitTiming Timing(object? value, string key, float defaultMs)
    {
        var timing = KitTiming.Default(defaultMs);
        switch (value)
        {
            case double or float or int:
                timing.Duration = Number(value, key, 0);
                return timing;
            case IDictionary<string, object?> map:
                if (map.TryGetValue("duration", out var d) && d != null) timing.Duration = Number(d, key + ".duration", 0);
                if (map.TryGetValue("delay", out var delay) && delay != null) timing.Delay = Number(delay, key + ".delay", 0);
                if (map.TryGetValue("easing", out var e) && e != null) timing.Ease = KitEasing.Parse(Str(e, key + ".easing"));
                if (map.TryGetValue("repeat", out var r) && r != null) timing.Repeat = r is true ? -1 : (int) Number(r, key + ".repeat", -1);
                if (map.TryGetValue("yoyo", out var y)) timing.Yoyo = Truthy(y);
                return timing;
            case true:
                return timing;
        }
        throw new ArgumentException($"\"{key}\" must be a duration in ms or {{ duration, easing, delay }}");
    }

    private static Vector4 F(float v) => new(v, 0, 0, 0);

    public static float Number(object? value, string key, float min = float.NegativeInfinity)
    {
        var v = value switch
        {
            double d => (float) d,
            float f => f,
            int i => i,
            _ => throw new ArgumentException($"\"{key}\" must be a number"),
        };
        if (float.IsNaN(v) || float.IsInfinity(v) || v < min) throw new ArgumentException($"\"{key}\" must be a number{(min > float.NegativeInfinity ? $" >= {min}" : "")}");
        return v;
    }

    private static float? Optional(object? value, string key) => value == null ? null : Number(value, key);
    private static string Str(object? value, string key) => value as string ?? throw new ArgumentException($"\"{key}\" must be a string");
    private static bool Truthy(object? value) => value is true || value is double d && d != 0 || value is string s && s.Length > 0;

    private static KitEdges Edges(object? value, string key)
    {
        switch (value)
        {
            case double or float or int:
                var v = Number(value, key, 0);
                return new KitEdges { Top = v, Right = v, Bottom = v, Left = v };
            case object[] { Length: 2 } a:
                var vy = Number(a[0], key, 0);
                var vx = Number(a[1], key, 0);
                return new KitEdges { Top = vy, Right = vx, Bottom = vy, Left = vx };
            case object[] { Length: 4 } a4:
                return new KitEdges { Top = Number(a4[0], key, 0), Right = Number(a4[1], key, 0), Bottom = Number(a4[2], key, 0), Left = Number(a4[3], key, 0) };
        }
        throw new ArgumentException($"\"{key}\" must be a number, [vertical, horizontal] or [top, right, bottom, left]");
    }
}
