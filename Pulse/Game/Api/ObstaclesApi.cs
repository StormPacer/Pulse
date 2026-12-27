namespace Pulse.Game.Api;

[Scripting.WarmUpReads]
public sealed class ObstaclesApi
{
    private readonly GameState _state;

    internal ObstaclesApi(GameState state) => _state = state;

    public bool? IsPlayerInside() => _state.Session?.Obstacles.IsPlayerInside;

    public int? GetActiveCount() => _state.Session?.Obstacles.ActiveCount;
}
