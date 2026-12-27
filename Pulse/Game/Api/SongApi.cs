namespace Pulse.Game.Api;

[Scripting.WarmUpReads]
public sealed class SongApi
{
    private readonly GameState _state;

    internal SongApi(GameState state) => _state = state;

    private SongInfo? Song => _state.Session?.Song;

    public string? GetName() => Song?.Name;
    public string? GetSubName() => Song?.SubName;
    public string? GetAuthor() => Song?.Author;
    public string? GetMapper() => Song != null ? string.Join(", ", Song.Mappers) : null;
    public string[]? GetMappers() => Song?.Mappers;
    public float? GetBpm() => Song?.Bpm;
    public string? GetLevelId() => Song?.LevelId;
    public string? GetDifficulty() => Song?.Difficulty;
    public string? GetCharacteristic() => Song?.Characteristic;
    public float? GetDuration() => _state.Session?.Duration;
    public float? GetTime() => _state.Session?.Time;
}
