using System.Collections.Generic;
using System.Diagnostics;
using Pulse.Scripting;
using SiraUtil.Logging;
using UnityEngine;
using Zenject;

namespace Pulse.Services;

internal sealed class ScriptEventQueue : ITickable
{
    private const double SlowEventMs = 4.0;

    private readonly ScriptHost _host;
    private readonly SiraLog _log;
    private readonly HashSet<string> _warnedSlow = new();
    private readonly Queue<(string name, IDictionary<string, object?>? payload)> _queue = new();
    private readonly Dictionary<string, object?> _updatePayload = new();

    public ScriptEventQueue(ScriptHost host, SiraLog log)
    {
        _host = host;
        _log = log;
    }

    public void ResetSlowWarnings() => _warnedSlow.Clear();

    public bool Wants(string eventName) => _host.HasListeners(eventName);

    public void Enqueue(string eventName, Dictionary<string, object?> payload) => _queue.Enqueue((eventName, payload));

    public void Tick()
    {
        var timersStart = Stopwatch.GetTimestamp();
        if (_host.Tick()) Measure("timers", timersStart);

        while (ModApis.TryDequeueEvent(out var modEvent))
            if (_host.HasListeners(modEvent.name)) _queue.Enqueue(modEvent);
        var count = _queue.Count;
        while (count-- > 0)
        {
            var (name, payload) = _queue.Dequeue();
            var start = Stopwatch.GetTimestamp();
            _host.Emit(name, payload);
            Measure(name, start);
        }

        if (_host.HasListeners("game.update"))
        {
            var start = Stopwatch.GetTimestamp();
            _updatePayload["deltaTime"] = Time.unscaledDeltaTime;
            _updatePayload["time"] = Time.realtimeSinceStartup;
            _host.Emit("game.update", _updatePayload);
            Measure("game.update", start);
        }
    }

    private void Measure(string name, long start)
    {
        var ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        if (ms > SlowEventMs && _warnedSlow.Add(name))
            _log.Warn($"Slow scripts: '{name}' took {ms:0.0} ms in one frame (may cause stutter).");
    }
}
