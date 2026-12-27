using System.Collections.Generic;

namespace Pulse.Game.Api;

[Scripting.WarmUpReads]
public sealed class NotesApi
{
    private readonly GameState _state;

    internal NotesApi(GameState state) => _state = state;

    public IDictionary<string, object?>? GetStats()
    {
        var notes = _state.Session?.Notes;
        if (notes == null || !notes.Available) return null;
        return new Dictionary<string, object?>
        {
            ["spawned"] = notes.Spawned,
            ["goodCuts"] = notes.GoodCuts,
            ["badCuts"] = notes.BadCuts,
            ["missed"] = notes.Missed,
            ["bombsHit"] = notes.BombsHit,
        };
    }
}
