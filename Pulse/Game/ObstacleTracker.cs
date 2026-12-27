using System;
using System.Collections.Generic;
using Pulse.Services;
using Zenject;

namespace Pulse.Game;

internal sealed class ObstacleTracker : IInitializable, ITickable, IDisposable
{
    private readonly ScriptEventQueue _events;
    private readonly BeatmapObjectManager? _objects;
    private readonly PlayerHeadAndObstacleInteraction? _head;
    private readonly Dictionary<ObstacleData, int> _ids = new();
    private int _nextId = 1;
    private bool _wasInside;

    public ObstacleTracker(ScriptEventQueue events, [InjectOptional] BeatmapObjectManager? objects,
        [InjectOptional] PlayerHeadAndObstacleInteraction? head)
    {
        _events = events;
        _objects = objects;
        _head = head;
    }

    public bool? IsPlayerInside => _head != null ? _head.playerHeadIsInObstacle : null;
    public int? ActiveCount => _objects?.activeObstacleControllers?.Count;
    public List<ObstacleController>? Active => _objects?.activeObstacleControllers;

    public void Initialize()
    {
        if (_objects != null)
        {
            _objects.obstacleWasSpawnedEvent += OnSpawned;
            _objects.obstacleWasDespawnedEvent += OnDespawned;
        }
        if (_head != null) _head.headDidEnterObstacleEvent += OnEntered;
    }

    public void Dispose()
    {
        if (_objects != null)
        {
            _objects.obstacleWasSpawnedEvent -= OnSpawned;
            _objects.obstacleWasDespawnedEvent -= OnDespawned;
        }
        if (_head != null) _head.headDidEnterObstacleEvent -= OnEntered;
        _ids.Clear();
    }

    public void Tick()
    {
        if (_head == null) return;
        var inside = _head.playerHeadIsInObstacle;
        if (inside == _wasInside) return;
        _wasInside = inside;
        if (!inside && _events.Wants("obstacle.exited")) _events.Enqueue("obstacle.exited", new Dictionary<string, object?>());
    }

    private void OnSpawned(ObstacleController controller)
    {
        var data = controller.obstacleData;
        if (data == null) return;
        var id = _nextId++;
        _ids[data] = id;
        Emit("obstacle.spawned", data, id);
    }

    private void OnDespawned(ObstacleController controller)
    {
        var data = controller.obstacleData;
        if (data == null) return;
        var id = Id(data);
        _ids.Remove(data);
        Emit("obstacle.destroyed", data, id);
    }

    private void OnEntered(ObstacleController controller)
    {
        var data = controller.obstacleData;
        if (data != null) Emit("obstacle.entered", data, Id(data));
    }

    private int Id(ObstacleData data)
    {
        if (_ids.TryGetValue(data, out var id)) return id;
        id = _nextId++;
        _ids[data] = id;
        return id;
    }

    private void Emit(string name, ObstacleData data, int id)
    {
        if (!_events.Wants(name)) return;
        _events.Enqueue(name, new Dictionary<string, object?>
        {
            ["obstacle"] = new Dictionary<string, object?>
            {
                ["id"] = id,
                ["time"] = data.time,
                ["duration"] = data.duration,
                ["line"] = data.lineIndex,
                ["layer"] = (int) data.lineLayer,
                ["width"] = data.width,
                ["height"] = data.height,
            },
        });
    }
}
