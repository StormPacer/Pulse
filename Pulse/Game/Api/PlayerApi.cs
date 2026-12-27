using System.Collections.Generic;

namespace Pulse.Game.Api;

[Scripting.WarmUpReads]
public sealed class PlayerApi
{
    private readonly GameState _state;

    internal PlayerApi(GameState state) => _state = state;

    public float? GetHealth() => _state.Session?.Health;

    public bool ChangeHealth(double delta)
    {
        if (double.IsNaN(delta) || double.IsInfinity(delta)) throw new Scripting.ScriptArgumentException("pulse.player.changeHealth: expected a number like -0.1");
        _state.RequireMainThread("pulse.player.changeHealth");
        return _state.Session?.ChangeHealth((float) delta) ?? false;
    }

    public int? GetCombo() => _state.Session?.Combo;

    public int? GetMaxCombo() => _state.Session?.MaxCombo;

    public int? GetScore() => _state.Session?.Score;

    public int? GetRawScore() => _state.Session?.RawScore;

    public int? GetMaxScore() => _state.Session?.MaxScore;

    public float? GetAccuracy() => _state.Session?.Accuracy;

    public IDictionary<string, object?>? GetHeadPosition()
    {
        _state.RequireMainThread("pulse.player.getHeadPosition");
        var head = _state.Session?.HeadPosition;
        return head.HasValue ? ScriptData.Vector(head.Value) : null;
    }
}
