using System.Collections.Generic;
using UnityEngine;
using Zenject;

namespace Pulse.Game;

internal sealed class EffectSpawner : IFlyingObjectEffectDidFinishEvent, System.IDisposable
{
    public const int MaxActive = 16;

    private readonly FlyingTextEffect.Pool? _textPool;
    private readonly HashSet<FlyingTextEffect> _active = new();
    private bool _disposed;

    public EffectSpawner([InjectOptional] FlyingTextEffect.Pool? textPool) => _textPool = textPool;

    public bool CanSpawnText => _textPool != null && !_disposed;
    public int ActiveCount => _active.Count;

    public bool SpawnText(string text, Vector3 from, Vector3 to, Color color, float duration, float fontSize, bool shake)
    {
        if (!CanSpawnText || _active.Count >= MaxActive) return false;
        var effect = _textPool!.Spawn();
        effect.transform.localPosition = from;
        effect.InitAndPresent(text, duration, to, Quaternion.identity, color, fontSize, shake);
        effect.didFinishEvent.Add(this);
        _active.Add(effect);
        return true;
    }

    public void HandleFlyingObjectEffectDidFinish(FlyingObjectEffect effect)
    {
        effect.didFinishEvent.Remove(this);
        if (effect is not FlyingTextEffect text || !_active.Remove(text) || _disposed) return;
        _textPool!.Despawn(text);
    }

    public void Dispose()
    {
        _disposed = true;
        _active.Clear();
    }
}
