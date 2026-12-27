using System.Collections.Generic;

namespace Pulse.Game.Api;

[Scripting.WarmUpReads]
public sealed class SabersApi
{
    private readonly GameState _state;

    internal SabersApi(GameState state) => _state = state;

    public IDictionary<string, object?>? GetPosition(object? hand) =>
        Read(hand, s => ScriptData.Vector(s.handlePos));

    public IDictionary<string, object?>? GetTipPosition(object? hand) =>
        Read(hand, s => ScriptData.Vector(s.saberBladeTopPos));

    public IDictionary<string, object?>? GetDirection(object? hand) =>
        Read(hand, s => ScriptData.Vector((s.saberBladeTopPos - s.saberBladeBottomPos).normalized));

    public bool? IsTouchingWall(object? hand)
    {
        var left = ScriptData.IsLeftHand(hand);
        _state.RequireMainThread("pulse.sabers.isTouchingWall");
        return _state.Session?.IsTouchingWall(left);
    }

    public float? GetSpeed(object? hand)
    {
        var saber = Saber(hand);
        return saber != null ? saber.bladeSpeed : null;
    }

    public IDictionary<string, object?>? GetColor(object? hand)
    {
        var left = ScriptData.IsLeftHand(hand);
        _state.RequireMainThread("pulse.sabers.getColor");
        var color = _state.Session?.Sabers.GetColor(left);
        return color.HasValue ? ScriptData.Color(color.Value) : null;
    }

    public bool SetColor(object? hand, object? color)
    {
        var left = ScriptData.IsLeftHand(hand);
        var value = ScriptData.ParseColor(color, "color");
        _state.RequireMainThread("pulse.sabers.setColor");
        return _state.Session?.Sabers.SetColor(left, value) ?? false;
    }

    public bool? IsVisible(object? hand)
    {
        var left = ScriptData.IsLeftHand(hand);
        _state.RequireMainThread("pulse.sabers.isVisible");
        return _state.Session?.Sabers.IsVisible(left);
    }

    public bool SetVisible(object? hand, bool visible)
    {
        var left = ScriptData.IsLeftHand(hand);
        _state.RequireMainThread("pulse.sabers.setVisible");
        return _state.Session?.Sabers.SetVisible(left, visible) ?? false;
    }

    private Saber? Saber(object? hand)
    {
        var left = ScriptData.IsLeftHand(hand);
        _state.RequireMainThread("pulse.sabers");
        return _state.Session?.Sabers.Get(left);
    }

    private IDictionary<string, object?>? Read(object? hand, System.Func<Saber, IDictionary<string, object?>> read)
    {
        var saber = Saber(hand);
        return saber != null ? read(saber) : null;
    }
}
