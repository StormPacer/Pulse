using System;
using System.Collections.Concurrent;
using System.Threading;
using SiraUtil.Logging;
using Zenject;

namespace Pulse.Services;

internal sealed class ThreadDispatcher : IInitializable, ITickable
{
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly SiraLog _log;
    private int _mainThreadId = -1;

    public ThreadDispatcher(SiraLog log) => _log = log;

    public bool IsMainThread => Thread.CurrentThread.ManagedThreadId == _mainThreadId;

    public void Initialize() => _mainThreadId = Thread.CurrentThread.ManagedThreadId;

    public void Enqueue(Action action) => _queue.Enqueue(action);

    public void RunOnMainThread(Action action)
    {
        if (IsMainThread) action();
        else _queue.Enqueue(action);
    }

    public void Tick()
    {
        var count = _queue.Count;
        while (count-- > 0 && _queue.TryDequeue(out var action))
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                _log.Error($"Main-thread action failed: {e}");
            }
        }
    }
}
