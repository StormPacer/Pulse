using System;
using System.Threading;
using System.Threading.Tasks;
using Pulse.Scripting;
using Pulse.Services;
using Jint;
using Jint.Native;
using Jint.Native.Object;

namespace Pulse.Net;

internal sealed class AsyncBridge
{
    private readonly ScriptMod _mod;
    private readonly ThreadDispatcher _dispatcher;
    private readonly CancellationTokenSource _unload = new();
    private ObjectInstance? _deferredFactory;
    private int _pending;

    public AsyncBridge(ScriptMod mod, ThreadDispatcher dispatcher)
    {
        _mod = mod;
        _dispatcher = dispatcher;
        mod.Unloading += _ =>
        {
            _unload.Cancel();
        };
    }

    public CancellationToken Unloading => _unload.Token;
    public int Pending => _pending;

    public JsValue Run<T>(Func<CancellationToken, Task<T>> work, Func<Engine, T, JsValue> toJs)
    {
        var (promise, resolve, reject) = Deferred();
        Interlocked.Increment(ref _pending);
        var token = _unload.Token;
        Task.Run(async () =>
        {
            T result;
            try
            {
                result = await work(token).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Interlocked.Decrement(ref _pending);
                Plugin.Log.Debug($"{_mod.Id}: background request failed: {e}");
                if (token.IsCancellationRequested) return;
                var message = e is OperationCanceledException ? "the request timed out or was cancelled" : (e.InnerException ?? e).Message;
                _dispatcher.Enqueue(() => Settle(reject, engine => engine.Intrinsics.Error.Construct(message)));
                return;
            }
            Interlocked.Decrement(ref _pending);
            if (token.IsCancellationRequested) return;
            _dispatcher.Enqueue(() => Settle(resolve, engine => toJs(engine, result)));
        });
        return promise;
    }

    private void Settle(JsValue settle, Func<Engine, JsValue> value)
    {
        if (!_mod.IsAlive) return;
        JsValue arg;
        try
        {
            arg = value(_mod.Engine);
        }
        catch (Exception e)
        {
            arg = _mod.Engine.Intrinsics.Error.Construct($"could not convert the result: {e.Message}");
        }
        _mod.TryCall(settle, JsValue.Undefined, new[] { arg }, "promise", out _, ScriptErrorPhase.Event);
    }

    private (JsValue promise, JsValue resolve, JsValue reject) Deferred()
    {
        _deferredFactory ??= (ObjectInstance) _mod.Engine.Evaluate(
            "(function () { let resolve, reject; const promise = new Promise((a, b) => { resolve = a; reject = b; }); return [promise, resolve, reject]; })",
            "pulse:deferred.js");
        var parts = (ObjectInstance) _mod.Engine.Invoke(_deferredFactory);
        return (parts.Get("0"), parts.Get("1"), parts.Get("2"));
    }
}
