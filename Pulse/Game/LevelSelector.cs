using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HMUI;
using Pulse.Kit;
using Pulse.Scripting;
using UnityEngine;

namespace Pulse.Game;

internal static class LevelSelector
{
    private static readonly FieldInfo? SoloField = typeof(MainFlowCoordinator).GetField("_soloFreePlayFlowCoordinator", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly MethodInfo? DismissChildren = typeof(FlowCoordinator).GetMethod("DismissChildFlowCoordinatorsRecursively", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(bool) }, null);

    public static bool Select(string levelId, string? difficulty, string? characteristic, bool returnHere)
    {
        var wanted = difficulty != null ? ParseDifficulty(difficulty) : (BeatmapDifficulty?) null;
        if (KitScene.Current != KitSceneKind.Menu) return false;
        var container = KitScene.MenuContainer;
        if (container == null) return false;

        var levels = container.TryResolve<BeatmapLevelsModel>();
        var players = container.TryResolve<PlayerDataModel>();
        var flow = container.TryResolve<MainFlowCoordinator>() ?? Resources.FindObjectsOfTypeAll<MainFlowCoordinator>().FirstOrDefault();
        var solo = (flow != null ? SoloField?.GetValue(flow) as SoloFreePlayFlowCoordinator : null)
                   ?? Resources.FindObjectsOfTypeAll<SoloFreePlayFlowCoordinator>().FirstOrDefault();
        if (levels == null || players == null || flow == null || solo == null || DismissChildren == null) return false;

        var level = levels.GetBeatmapLevel(levelId);
        var pack = levels.GetLevelPackForLevelId(levelId);
        if (level == null || pack == null) return false;

        var characteristics = GameCompat.Characteristics(level);
        if (characteristics.Length == 0) return false;
        var index = characteristic == null
            ? Math.Max(0, Array.FindIndex(characteristics, c => GameCompat.Name(c) == "Standard"))
            : Array.FindIndex(characteristics, c => string.Equals(GameCompat.Name(c), characteristic, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            throw new ScriptArgumentException($"pulse.songs.select: this map has no \"{characteristic}\" characteristic ({string.Join(", ", characteristics.Select(GameCompat.Name))})");
        var chosen = characteristics[index];

        var difficulties = GameCompat.Difficulties(level, chosen);
        if (difficulties.Length == 0) return false;
        var target = wanted.HasValue && difficulties.Contains(wanted.Value) ? wanted.Value : difficulties.Max();

        var category = levelId.StartsWith("custom_level_", StringComparison.Ordinal)
            ? SelectLevelCategoryViewController.LevelCategory.CustomSongs
            : SelectLevelCategoryViewController.LevelCategory.MusicPacks;
        if (returnHere) container.TryResolve<UI.MenuReturn>()?.Capture(flow, solo);
        Open(flow, solo, players, pack, level, target, chosen, category);
        return true;
    }

    private static async void Open(MainFlowCoordinator flow, SoloFreePlayFlowCoordinator solo, PlayerDataModel players,
        BeatmapLevelPack pack, BeatmapLevel level, BeatmapDifficulty difficulty, Characteristic characteristic,
        SelectLevelCategoryViewController.LevelCategory category)
    {
        try
        {
            if (DismissChildren!.Invoke(flow, new object[] { true }) is Task dismissing) await dismissing;
            players.playerData.SetLastSelectedBeatmapDifficulty(difficulty);
            players.playerData.SetLastSelectedBeatmapCharacteristic(characteristic);
            var key = default(BeatmapKey);
            solo.Setup(new LevelSelectionFlowCoordinator.State(category, pack, in key, level));
            flow.PresentFlowCoordinator(solo, null, ViewController.AnimationDirection.Horizontal, immediately: true);
        }
        catch (Exception e)
        {
            Plugin.Log.Warn($"pulse.songs.select: couldn't open song select: {e.Message}");
        }
    }

    private static BeatmapDifficulty ParseDifficulty(string name)
    {
        if (Enum.TryParse<BeatmapDifficulty>(name.Replace("+", "Plus").Replace(" ", ""), true, out var value)) return value;
        throw new ScriptArgumentException($"pulse.songs.select: unknown difficulty \"{name}\" (use {string.Join(", ", Enum.GetNames(typeof(BeatmapDifficulty)))})");
    }
}
