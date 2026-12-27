using UnityEngine;

namespace Pulse.Game.Api;

[Scripting.WarmUpReads]
public sealed class EffectsApi
{
    private static readonly Vector3 DefaultPosition = new(0f, 1.5f, 3f);
    private static readonly Vector3 DefaultRise = new(0f, 0.6f, 0f);

    private readonly GameState _state;

    internal EffectsApi(GameState state) => _state = state;

    public bool FlyingText(object? text, object? options = null)
    {
        if (text == null) throw new Scripting.ScriptArgumentException("flyingText needs a text");
        var str = text as string ?? System.Convert.ToString(text, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        if (str.Length > 200) str = str.Substring(0, 200);

        var opts = ScriptData.Options(options);
        var from = opts != null && opts.TryGetValue("position", out var p) && p != null ? ScriptData.ParseVector(p, "position") : DefaultPosition;
        var to = opts != null && opts.TryGetValue("target", out var t) && t != null ? ScriptData.ParseVector(t, "target") : from + DefaultRise;
        var color = opts != null && opts.TryGetValue("color", out var c) && c != null ? ScriptData.ParseColor(c, "color") : Color.white;
        var duration = ScriptData.Option(opts, "duration", 1f, 0.05f, 10f);
        var size = ScriptData.Option(opts, "size", 5f, 0.5f, 50f);
        var shake = ScriptData.Option(opts, "shake", false);

        _state.RequireMainThread("pulse.effects.flyingText");
        var effects = _state.Session?.Effects;
        return effects != null && effects.SpawnText(str, from, to, color, duration, size, shake);
    }

    public int GetActiveCount() => _state.Session?.Effects.ActiveCount ?? 0;
}
