using System;
using System.Collections.Generic;
using Pulse.Services;
using UnityEngine;
using Zenject;

namespace Pulse.Game;

internal sealed class NoteTracker : IInitializable, IDisposable
{
    private sealed class NoteState
    {
        public int Id;
        public bool Cut;
        public bool Missed;
        public bool Despawned;
        public bool Scored;
    }

    private readonly ScriptEventQueue _events;
    private readonly BeatmapObjectManager? _objects;
    private readonly IScoreController? _score;
    private readonly Dictionary<NoteData, NoteState> _notes = new();
    private int _nextId = 1;

    public NoteTracker(ScriptEventQueue events, [InjectOptional] BeatmapObjectManager? objects, [InjectOptional] IScoreController? score)
    {
        _events = events;
        _objects = objects;
        _score = score;
    }

    public bool Available => _objects != null;

    public int Spawned { get; private set; }
    public int GoodCuts { get; private set; }
    public int BadCuts { get; private set; }
    public int Missed { get; private set; }
    public int BombsHit { get; private set; }

    public void Initialize()
    {
        if (_objects != null)
        {
            _objects.noteWasSpawnedEvent += OnSpawned;
            _objects.noteWasCutEvent += OnCut;
            _objects.noteWasMissedEvent += OnMissed;
            _objects.noteWasDespawnedEvent += OnDespawned;
        }
        if (_score != null) _score.scoringForNoteFinishedEvent += OnScored;
    }

    public void Dispose()
    {
        if (_objects != null)
        {
            _objects.noteWasSpawnedEvent -= OnSpawned;
            _objects.noteWasCutEvent -= OnCut;
            _objects.noteWasMissedEvent -= OnMissed;
            _objects.noteWasDespawnedEvent -= OnDespawned;
        }
        if (_score != null) _score.scoringForNoteFinishedEvent -= OnScored;
        _notes.Clear();
    }

    private void OnSpawned(NoteController controller)
    {
        var data = controller.noteData;
        if (data == null) return;
        var state = new NoteState { Id = _nextId++ };
        _notes[data] = state;
        if (data.gameplayType != NoteData.GameplayType.Bomb) Spawned++;

        if (!_events.Wants("note.spawned")) return;
        _events.Enqueue("note.spawned", new Dictionary<string, object?>
        {
            ["note"] = NotePayload(data, state.Id, controller.noteTransform.position),
        });
    }

    private void OnCut(NoteController controller, in NoteCutInfo cut)
    {
        var data = cut.noteData;
        var state = State(data);
        state.Cut = true;
        var good = cut.allIsOK;
        if (data.gameplayType == NoteData.GameplayType.Bomb) BombsHit++;
        else if (good) GoodCuts++;
        else BadCuts++;

        if (!_events.Wants("note.cut")) return;
        _events.Enqueue("note.cut", new Dictionary<string, object?>
        {
            ["note"] = NotePayload(data, state.Id, cut.notePosition),
            ["saber"] = ScriptData.Hand(cut.saberType),
            ["good"] = good,
            ["speedOK"] = cut.speedOK,
            ["directionOK"] = cut.directionOK,
            ["saberTypeOK"] = cut.saberTypeOK,
            ["wasCutTooSoon"] = cut.wasCutTooSoon,
            ["saberSpeed"] = cut.saberSpeed,
            ["timeDeviation"] = cut.timeDeviation,
            ["directionDeviation"] = cut.cutDirDeviation,
            ["distanceToCenter"] = cut.cutDistanceToCenter,
            ["cutPoint"] = ScriptData.Vector(cut.cutPoint),
        });
    }

    private void OnMissed(NoteController controller)
    {
        var data = controller.noteData;
        if (data == null) return;
        var state = State(data);
        state.Missed = true;
        if (data.gameplayType != NoteData.GameplayType.Bomb) Missed++;

        if (!_events.Wants("note.missed")) return;
        _events.Enqueue("note.missed", new Dictionary<string, object?>
        {
            ["note"] = NotePayload(data, state.Id, controller.noteTransform.position),
        });
    }

    private void OnDespawned(NoteController controller)
    {
        var data = controller.noteData;
        if (data == null) return;
        var state = State(data);
        state.Despawned = true;
        if (state.Scored) _notes.Remove(data);

        if (!_events.Wants("note.destroyed")) return;
        _events.Enqueue("note.destroyed", new Dictionary<string, object?>
        {
            ["note"] = NotePayload(data, state.Id, controller.noteTransform.position),
            ["reason"] = state.Cut ? "cut" : state.Missed ? "missed" : "dissolved",
        });
    }

    private void OnScored(ScoringElement element)
    {
        var data = element.noteData;
        if (data == null) return;
        var state = State(data);
        state.Scored = true;
        if (state.Despawned) _notes.Remove(data);
        var id = state.Id;

        if (!_events.Wants("note.scored")) return;
        var payload = new Dictionary<string, object?>
        {
            ["note"] = NotePayload(data, id, null),
            ["kind"] = element switch
            {
                GoodCutScoringElement => "good",
                BadCutScoringElement => "bad",
                MissScoringElement => "miss",
                _ => "other",
            },
            ["score"] = element.cutScore,
            ["maxScore"] = element.maxPossibleCutScore,
            ["multiplier"] = element.multiplier,
        };
        if (element is GoodCutScoringElement good && good.cutScoreBuffer != null)
        {
            var buffer = good.cutScoreBuffer;
            payload["beforeCutScore"] = buffer.beforeCutScore;
            payload["afterCutScore"] = buffer.afterCutScore;
            payload["accuracyScore"] = buffer.centerDistanceCutScore;
        }
        _events.Enqueue("note.scored", payload);
    }

    private NoteState State(NoteData data)
    {
        if (_notes.TryGetValue(data, out var state)) return state;
        state = new NoteState { Id = _nextId++ };
        _notes[data] = state;
        return state;
    }

    private static Dictionary<string, object?> NotePayload(NoteData data, int id, Vector3? position) => new()
    {
        ["id"] = id,
        ["type"] = ScriptData.NoteType(data.gameplayType),
        ["color"] = ScriptData.NoteColor(data.colorType),
        ["direction"] = ScriptData.CutDirection(data.cutDirection),
        ["line"] = data.lineIndex,
        ["layer"] = (int) data.noteLineLayer,
        ["time"] = data.time,
        ["position"] = position.HasValue ? ScriptData.Vector(position.Value) : null,
    };
}
