namespace Pulse.Game.Api;

[Scripting.WarmUpReads]
public sealed class GameApi
{
    private readonly GameState _state;

    internal GameApi(GameState state) => _state = state;

    public bool IsPlaying() => _state.Session?.IsPlaying ?? false;

    public bool IsPaused() => _state.Session?.IsPaused ?? false;

    public bool IsInGameplay() => _state.Session != null;

    public string GetSceneName() => _state.SceneName;
}
