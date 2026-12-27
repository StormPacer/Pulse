#if GAME_1_47
global using Characteristic = global::BeatmapCharacteristic;
#else
global using Characteristic = global::BeatmapCharacteristicSO;
#endif
using System.Linq;

namespace Pulse.Game;

internal static class GameCompat
{
#if GAME_1_47
    public static Characteristic[] Characteristics(BeatmapLevel level) => level.GetCharacteristics(GameplayType.BeatSaber).ToArray();

    public static BeatmapDifficulty[] Difficulties(BeatmapLevel level, Characteristic characteristic) =>
        level.GetDifficulties(GameplayType.BeatSaber, characteristic).ToArray();

    public static string Name(Characteristic characteristic) => characteristic.SerializedName();

    public static string? CharacteristicName(BeatmapKey key) => key.levelId != null ? key.characteristic.SerializedName() : null;

    public static int ModifiedScore(LevelCompletionResults results) => results.score.modified;

    public static int MultipliedScore(LevelCompletionResults results) => results.score.multiplied;

    public static int Missed(LevelCompletionResults results) => results.missedCutsCount;
#else
    public static Characteristic[] Characteristics(BeatmapLevel level) => level.GetCharacteristics().ToArray();

    public static BeatmapDifficulty[] Difficulties(BeatmapLevel level, Characteristic characteristic) =>
        level.GetDifficulties(characteristic).ToArray();

    public static string Name(Characteristic characteristic) => characteristic.serializedName;

    public static string? CharacteristicName(BeatmapKey key) => key.beatmapCharacteristic != null ? key.beatmapCharacteristic.serializedName : null;

    public static int ModifiedScore(LevelCompletionResults results) => results.modifiedScore;

    public static int MultipliedScore(LevelCompletionResults results) => results.multipliedScore;

    public static int Missed(LevelCompletionResults results) => results.missedCount;
#endif
}
