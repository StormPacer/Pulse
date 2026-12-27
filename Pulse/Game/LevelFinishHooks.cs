using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SiraUtil.Logging;
using Zenject;

namespace Pulse.Game;

internal sealed class LevelFinishHooks : IInitializable, IDisposable
{
    private const string HarmonyId = "Pulse.LevelFinish";

    private static LevelFinishHooks? _current;

    private readonly GameState _state;
    private readonly SiraLog _log;
    private readonly Harmony _harmony = new(HarmonyId);
    private readonly List<MethodBase> _patched = new();

    public LevelFinishHooks(GameState state, SiraLog log)
    {
        _state = state;
        _log = log;
    }

    public void Initialize()
    {
        _current = this;
        Patch("StandardLevelScenesTransitionSetupData", nameof(StandardFinished));
        Patch("MissionLevelScenesTransitionSetupData", nameof(MissionFinished));
        Patch("MultiplayerLevelScenesTransitionSetupData", nameof(MultiplayerFinished));
        Patch("TutorialScenesTransitionSetupData", nameof(TutorialFinished));
    }

    public void Dispose()
    {
        foreach (var method in _patched) _harmony.Unpatch(method, HarmonyPatchType.All, HarmonyId);
        _patched.Clear();
        if (_current == this) _current = null;
    }

    private void Patch(string typeName, string prefix)
    {
        var type = Type.GetType($"{typeName}, Main") ?? Type.GetType($"{typeName}SO, Main");
        var finish = type == null ? null : AccessTools.DeclaredMethod(type, "Finish");
        if (finish == null)
        {
            _log.Warn($"Couldn't find {typeName}.Finish, so song.ended won't fire for that kind of level");
            return;
        }
        _harmony.Patch(finish, prefix: new HarmonyMethod(typeof(LevelFinishHooks).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)));
        _patched.Add(finish);
    }

    private static void StandardFinished(object[] __args) =>
        _current?._state.LevelFinished("solo", __args[0] as LevelCompletionResults);

    private static void MissionFinished(object[] __args) =>
        _current?._state.LevelFinished("campaign", (__args[0] as MissionCompletionResults)?.levelCompletionResults);

    private static void MultiplayerFinished(object[] __args) =>
        _current?._state.LevelFinished("multiplayer",
            (__args[0] as MultiplayerResultsData)?.localPlayerResultData?.multiplayerLevelCompletionResults?.levelCompletionResults);

    private static void TutorialFinished(object[] __args) =>
        _current?._state.LevelFinished("tutorial", null, __args[0]?.ToString().ToLowerInvariant());
}
