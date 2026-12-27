using System.Collections.Generic;

namespace Pulse.Game.Api;

[Scripting.WarmUpReads]
public sealed class GameplayApi
{
    private readonly GameState _state;

    internal GameplayApi(GameState state) => _state = state;

    public IDictionary<string, object?>? GetModifiers()
    {
        var m = _state.Session?.Modifiers;
        if (m == null) return null;
        return new Dictionary<string, object?>
        {
            ["noFail"] = m.noFailOn0Energy,
            ["instaFail"] = m.instaFail,
            ["failOnSaberClash"] = m.failOnSaberClash,
            ["energyType"] = m.energyType == GameplayModifiers.EnergyType.Battery ? "battery" : "bar",
            ["obstacles"] = m.enabledObstacleType switch
            {
                GameplayModifiers.EnabledObstacleType.FullHeightOnly => "fullHeightOnly",
                GameplayModifiers.EnabledObstacleType.NoObstacles => "none",
                _ => "all",
            },
            ["noBombs"] = m.noBombs,
            ["fastNotes"] = m.fastNotes,
            ["strictAngles"] = m.strictAngles,
            ["disappearingArrows"] = m.disappearingArrows,
            ["ghostNotes"] = m.ghostNotes,
            ["noArrows"] = m.noArrows,
            ["smallCubes"] = m.smallCubes,
            ["proMode"] = m.proMode,
            ["zenMode"] = m.zenMode,
            ["songSpeed"] = m.songSpeed switch
            {
                GameplayModifiers.SongSpeed.Faster => "faster",
                GameplayModifiers.SongSpeed.Slower => "slower",
                GameplayModifiers.SongSpeed.SuperFast => "superFast",
                _ => "normal",
            },
            ["songSpeedMultiplier"] = m.songSpeedMul,
        };
    }

    public bool? IsNoFailEnabled() => _state.Session?.Modifiers?.noFailOn0Energy;

    public float? GetSongSpeed() => _state.Session?.Modifiers?.songSpeedMul;

    public IDictionary<string, object?>? GetPlayerSettings()
    {
        var p = _state.Session?.PlayerSettings;
        if (p == null) return null;
        return new Dictionary<string, object?>
        {
            ["leftHanded"] = p.leftHanded,
            ["playerHeight"] = p.playerHeight,
            ["automaticPlayerHeight"] = p.automaticPlayerHeight,
            ["reduceDebris"] = p.reduceDebris,
            ["noTextsAndHuds"] = p.noTextsAndHuds,
            ["noFailEffects"] = p.noFailEffects,
            ["advancedHud"] = p.advancedHud,
            ["saberTrailIntensity"] = p.saberTrailIntensity,
        };
    }

    public bool Pause()
    {
        _state.RequireMainThread("pulse.gameplay.pause");
        return _state.Session?.Pause() ?? false;
    }

    public bool DisableScoreSubmission(object? reason)
    {
        if (reason is not string { Length: > 0 } name) throw new Scripting.ScriptArgumentException("pulse.gameplay.disableScoreSubmission: expected a reason, like pulse.mod.name");
        _state.RequireMainThread("pulse.gameplay.disableScoreSubmission");
        return _state.Session?.DisableScoreSubmission(name) ?? false;
    }
}
