using System;
using System.Collections.Generic;
using Pulse.Game.Api;
using Pulse.Scripting;
using Pulse.Services;
using SiraUtil.Logging;
using UnityEngine.SceneManagement;
using Zenject;

namespace Pulse.Game;

internal sealed class GameState : IInitializable, IDisposable
{
    private readonly ScriptEventQueue _events;
    private readonly ApiRegistry _apis;
    private readonly SiraLog _log;
    private readonly ThreadDispatcher _dispatcher;

    private static readonly string[] ApiNames = { "game", "player", "song", "notes", "sabers", "obstacles", "gameplay", "effects" };

    public GameState(ScriptEventQueue events, ApiRegistry apis, SiraLog log, ThreadDispatcher dispatcher)
    {
        _events = events;
        _apis = apis;
        _log = log;
        _dispatcher = dispatcher;
    }

    public string SceneName { get; private set; } = "";
    public GameplaySession? Session { get; private set; }
    public SongInfo? LastSong { get; private set; }

    public void Initialize()
    {
        SceneName = SceneManager.GetActiveScene().name;
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
        _apis.Register("game", new GameApi(this));
        _apis.Register("player", new PlayerApi(this));
        _apis.Register("song", new SongApi(this));
        _apis.Register("notes", new NotesApi(this));
        _apis.Register("sabers", new SabersApi(this));
        _apis.Register("obstacles", new ObstaclesApi(this));
        _apis.Register("gameplay", new GameplayApi(this));
        _apis.Register("effects", new EffectsApi(this));
    }

    internal void RequireMainThread(string what)
    {
        if (!_dispatcher.IsMainThread)
            throw new InvalidOperationException($"{what} must be called on the main thread (use ThreadDispatcher.RunOnMainThread).");
    }

    public void Dispose()
    {
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        foreach (var name in ApiNames) _apis.Unregister(name);
        Session = null;
    }

    internal void Attach(GameplaySession session)
    {
        Session = session;
        if (session.Song != null) LastSong = session.Song;
    }

    internal void Detach(GameplaySession session)
    {
        if (Session == session) Session = null;
    }

    private void OnActiveSceneChanged(Scene previous, Scene next)
    {
        var previousName = SceneName;
        SceneName = next.name;
        if (!_events.Wants("game.sceneChanged")) return;
        _events.Enqueue("game.sceneChanged", new Dictionary<string, object?>
        {
            ["scene"] = next.name,
            ["previousScene"] = previousName,
        });
    }

    internal void LevelFinished(string levelType, LevelCompletionResults? results, string? tutorialResult = null)
    {
        try
        {
            if (!_events.Wants("song.ended")) return;

            var payload = new Dictionary<string, object?>
            {
                ["levelType"] = levelType,
                ["song"] = levelType == "tutorial" ? null : LastSong?.ToPayload(),
            };

            if (results != null)
            {
                payload["result"] = ResultName(results);
                payload["score"] = GameCompat.ModifiedScore(results);
                payload["rawScore"] = GameCompat.MultipliedScore(results);
                payload["maxCombo"] = results.maxCombo;
                payload["fullCombo"] = results.fullCombo;
                payload["health"] = results.energy;
                payload["endTime"] = results.endSongTime;
                payload["goodCuts"] = results.goodCutsCount;
                payload["badCuts"] = results.badCutsCount;
                payload["missed"] = GameCompat.Missed(results);
            }
            else if (tutorialResult != null)
            {
                payload["result"] = tutorialResult;
            }

            _events.Enqueue("song.ended", payload);
        }
        catch (Exception e)
        {
            _log.Error($"song.ended: {e}");
        }
    }

    private static string ResultName(LevelCompletionResults results) => results.levelEndStateType switch
    {
        LevelCompletionResults.LevelEndStateType.Cleared => "cleared",
        LevelCompletionResults.LevelEndStateType.Failed => "failed",
        _ => results.levelEndAction switch
        {
            LevelCompletionResults.LevelEndAction.Quit => "quit",
            LevelCompletionResults.LevelEndAction.Restart => "restart",
            _ => "incomplete",
        },
    };
}
