using System;
using System.Collections.Generic;
using System.Reflection;
using Pulse.Services;
using SiraUtil.Logging;
using UnityEngine;
using Zenject;

namespace Pulse.Game;

internal sealed class GameplaySession : IInitializable, IDisposable
{
    private static readonly PropertyInfo? AudioStateProperty = typeof(AudioTimeSyncController).GetProperty("state");
    private const int AudioStatePlaying = 0;
    private static readonly Action<GameEnergyCounter, float>? ProcessEnergyChange = Bind<Action<GameEnergyCounter, float>>(
        typeof(GameEnergyCounter).GetMethod("ProcessEnergyChange", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(float) }, null));
    private static readonly IntersectWithObstacles? Intersect = Bind<IntersectWithObstacles>(
        typeof(ObstacleSaberSparkleEffectManager).GetMethod("IntersectSaberWithObstacles", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));

    private delegate bool IntersectWithObstacles(Saber saber, List<ObstacleController> obstacles, ref bool intersectsSurface, ref Pose hit);

    private static T? Bind<T>(MethodInfo? method) where T : Delegate
    {
        if (method == null) return null;
        try
        {
            return (T) Delegate.CreateDelegate(typeof(T), method);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private readonly GameState _state;
    private readonly ScriptEventQueue _events;
    private readonly SiraLog _log;
    private readonly AudioTimeSyncController? _audio;
    private readonly IGamePause? _pause;
    private readonly IScoreController? _score;
    private readonly ComboController? _combo;
    private readonly IGameEnergyCounter? _energy;
    private readonly PauseController? _pauseController;
    private readonly PlayerTransforms? _playerTransforms;

    private bool _started;
    private bool _disposed;

    public GameplaySession(
        GameState state,
        ScriptEventQueue events,
        SiraLog log,
        [InjectOptional] AudioTimeSyncController? audio,
        [InjectOptional] IGamePause? pause,
        [InjectOptional] IScoreController? score,
        [InjectOptional] ComboController? combo,
        [InjectOptional] IGameEnergyCounter? energy,
        [InjectOptional] GameplayCoreSceneSetupData? setupData,
        [InjectOptional] SiraUtil.Submissions.Submission? submission,
        [InjectOptional] PauseController? pauseController,
        [InjectOptional] PlayerTransforms? playerTransforms,
        NoteTracker notes,
        ObstacleTracker obstacles,
        SaberAccess sabers,
        EffectSpawner effects)
    {
        _state = state;
        _submission = submission;
        _events = events;
        _log = log;
        _audio = audio;
        _pause = pause;
        _score = score;
        _combo = combo;
        _energy = energy;
        _pauseController = pauseController;
        _playerTransforms = playerTransforms;
        Notes = notes;
        Obstacles = obstacles;
        Sabers = sabers;
        Effects = effects;

        if (setupData?.beatmapLevel != null) Song = new SongInfo(setupData.beatmapLevel, setupData.beatmapKey);
        NoFail = setupData?.gameplayModifiers?.noFailOn0Energy ?? false;
        Modifiers = setupData?.gameplayModifiers;
        PlayerSettings = setupData?.playerSpecificSettings;
    }

    private readonly SiraUtil.Submissions.Submission? _submission;

    public bool DisableScoreSubmission(string source)
    {
        if (_submission == null || _disposed) return false;
        _submission.DisableScoreSubmission(source);
        return true;
    }

    public NoteTracker Notes { get; }
    public ObstacleTracker Obstacles { get; }
    public SaberAccess Sabers { get; }
    public EffectSpawner Effects { get; }
    public GameplayModifiers? Modifiers { get; }
    public PlayerSpecificSettings? PlayerSettings { get; }

    public Vector3? HeadPosition => _playerTransforms != null ? _playerTransforms.headWorldPos : null;

    public bool Pause()
    {
        if (_pauseController == null || _disposed || IsPaused) return false;
        _pauseController.Pause();
        return IsPaused;
    }

    public bool NoFail { get; }

    public bool ChangeHealth(float delta)
    {
        if (_disposed || ProcessEnergyChange == null || _energy is not GameEnergyCounter counter || !counter.isInitialized) return false;
        ProcessEnergyChange(counter, delta);
        return true;
    }

    public bool? IsTouchingWall(bool left)
    {
        if (_disposed || Intersect == null) return null;
        var obstacles = Obstacles.Active;
        if (obstacles == null) return null;
        var saber = Sabers.Get(left);
        if (saber == null) return false;
        var surface = false;
        var hit = Pose.identity;
        return Intersect(saber, obstacles, ref surface, ref hit);
    }

    public SongInfo? Song { get; }
    public int Combo { get; private set; }
    public int? MaxCombo => _combo != null ? _combo.maxCombo : null;
    public float? Health => _energy?.energy;
    public int? Score => _score?.modifiedScore;
    public int? RawScore => _score?.multipliedScore;
    public int? MaxScore => _score?.immediateMaxPossibleModifiedScore;
    public float? Accuracy => _score != null && _score.immediateMaxPossibleMultipliedScore > 0
        ? (float) _score.multipliedScore / _score.immediateMaxPossibleMultipliedScore
        : null;
    public float? Time => _audio != null ? _audio.songTime : null;
    public float? Duration => _audio != null && _audio.songLength > 0 ? _audio.songLength : Song?.Duration;
    public bool IsPaused => _pause?.isPaused ?? false;
    public bool IsPlaying => !_disposed && !IsPaused && AudioState == AudioStatePlaying;

    private int? AudioState
    {
        get
        {
            if (_audio == null || AudioStateProperty == null) return null;
            try
            {
                return Convert.ToInt32(AudioStateProperty.GetValue(_audio));
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public void Initialize()
    {
        _state.Attach(this);
        _events.ResetSlowWarnings();

        if (_audio != null) _audio.stateChangedEvent += OnAudioStateChanged;
        if (_pause != null)
        {
            _pause.didPauseEvent += OnPaused;
            _pause.didResumeEvent += OnResumed;
        }
        if (_combo != null) _combo.comboDidChangeEvent += OnComboChanged;
        if (_energy != null)
        {
            _energy.gameEnergyDidChangeEvent += OnEnergyChanged;
            _energy.gameEnergyDidReach0Event += OnEnergyReachedZero;
        }

        if (AudioStateProperty == null) _log.Warn("AudioTimeSyncController.state not found; song.started and pulse.game.isPlaying() won't work.");
        if (Song == null) _log.Warn("No level data for this gameplay scene; pulse.song values will be null.");

        Emit("song.loaded", SongPayload());
        if (AudioState == AudioStatePlaying) OnAudioStateChanged();
    }

    public void Dispose()
    {
        _disposed = true;
        if (_audio != null) _audio.stateChangedEvent -= OnAudioStateChanged;
        if (_pause != null)
        {
            _pause.didPauseEvent -= OnPaused;
            _pause.didResumeEvent -= OnResumed;
        }
        if (_combo != null) _combo.comboDidChangeEvent -= OnComboChanged;
        if (_energy != null)
        {
            _energy.gameEnergyDidChangeEvent -= OnEnergyChanged;
            _energy.gameEnergyDidReach0Event -= OnEnergyReachedZero;
        }
        _state.Detach(this);
    }

    private void OnAudioStateChanged()
    {
        if (_started || AudioState != AudioStatePlaying) return;
        _started = true;
        Emit("song.started", SongPayload());
    }

    private void OnPaused() => Emit("song.paused", TimePayload());
    private void OnResumed() => Emit("song.resumed", TimePayload());

    private void OnComboChanged(int combo)
    {
        var previous = Combo;
        Combo = combo;
        if (!_events.Wants("player.comboChanged")) return;
        _events.Enqueue("player.comboChanged", new Dictionary<string, object?>
        {
            ["combo"] = combo,
            ["previous"] = previous,
            ["maxCombo"] = MaxCombo,
        });
    }

    private void OnEnergyChanged(float energy)
    {
        if (!_events.Wants("player.healthChanged")) return;
        _events.Enqueue("player.healthChanged", new Dictionary<string, object?>
        {
            ["health"] = energy,
            ["time"] = Time,
        });
    }

    private void OnEnergyReachedZero()
    {
        if (!_events.Wants("player.failed")) return;
        _events.Enqueue("player.failed", new Dictionary<string, object?>
        {
            ["noFail"] = NoFail,
            ["time"] = Time,
            ["song"] = Song?.ToPayload(),
        });
    }

    private void Emit(string name, Dictionary<string, object?> payload)
    {
        if (_events.Wants(name)) _events.Enqueue(name, payload);
    }

    private Dictionary<string, object?> SongPayload()
    {
        var payload = Song?.ToPayload() ?? new Dictionary<string, object?>();
        payload["duration"] = Duration;
        return new Dictionary<string, object?> { ["song"] = payload, ["time"] = Time };
    }

    private Dictionary<string, object?> TimePayload() => new() { ["time"] = Time };
}
