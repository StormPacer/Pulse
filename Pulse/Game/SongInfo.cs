using System.Collections.Generic;

namespace Pulse.Game;

internal sealed class SongInfo
{
    public SongInfo(BeatmapLevel level, BeatmapKey key)
    {
        LevelId = level.levelID;
        Name = level.songName;
        SubName = level.songSubName;
        Author = level.songAuthorName;
        Mappers = level.allMappers ?? new string[0];
        Bpm = level.beatsPerMinute;
        Duration = level.songDuration;
        Difficulty = key.difficulty.ToString();
        Characteristic = GameCompat.CharacteristicName(key);
    }

    public string LevelId { get; }
    public string Name { get; }
    public string SubName { get; }
    public string Author { get; }
    public string[] Mappers { get; }
    public float Bpm { get; }
    public float Duration { get; }
    public string Difficulty { get; }
    public string? Characteristic { get; }

    public Dictionary<string, object?> ToPayload() => new()
    {
        ["levelId"] = LevelId,
        ["name"] = Name,
        ["subName"] = SubName,
        ["author"] = Author,
        ["mappers"] = Mappers,
        ["bpm"] = Bpm,
        ["duration"] = Duration,
        ["difficulty"] = Difficulty,
        ["characteristic"] = Characteristic,
    };
}
