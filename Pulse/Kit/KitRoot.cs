using System;
using System.Collections.Generic;
using UnityEngine;

namespace Pulse.Kit;

internal sealed class KitRoot : MonoBehaviour
{
    private readonly List<KitTween> _tweens = new();
    private readonly Dictionary<(KitNode, KitChannel), KitTween> _byKey = new();
    private readonly List<Action> _finished = new();
    private bool _dirty = true;
    private Vector2 _size;

    public KitNode Node = null!;
    public Action? Disposed;

    public void MarkDirty() => _dirty = true;

    public void StartTween(KitNode node, KitChannel channel, Vector4 from, Vector4 to, KitTiming timing, Action? done)
    {
        var key = (node, channel);
        if (_byKey.TryGetValue(key, out var running))
        {
            running.Finished = true;
            _tweens.Remove(running);
            running.Done?.Invoke();
        }
        var tween = new KitTween { Node = node, Channel = channel, From = from, To = to, Timing = timing, Done = done };
        _byKey[key] = tween;
        _tweens.Add(tween);
        if (timing.Duration <= 0 && timing.Delay <= 0) Step(0);
    }

    public void CancelTween(KitNode node, KitChannel channel)
    {
        if (!_byKey.TryGetValue((node, channel), out var tween)) return;
        _byKey.Remove((node, channel));
        tween.Finished = true;
        _tweens.Remove(tween);
    }

    public void CancelTweens(KitNode node)
    {
        for (var i = _tweens.Count - 1; i >= 0; i--)
        {
            var t = _tweens[i];
            if (t.Node != node) continue;
            t.Finished = true;
            _tweens.RemoveAt(i);
            _byKey.Remove((t.Node, t.Channel));
        }
    }

    private void Update() => Step(Time.unscaledDeltaTime);

    private void Step(float dt)
    {
        if (_tweens.Count == 0) return;
        for (var i = 0; i < _tweens.Count; i++)
        {
            var t = _tweens[i];
            if (t.Finished || t.Node.Destroyed) { t.Finished = true; continue; }
            if (!t.Step(dt)) continue;
            t.Finished = true;
            if (t.Done != null) _finished.Add(t.Done);
        }
        for (var i = _tweens.Count - 1; i >= 0; i--)
        {
            var t = _tweens[i];
            if (!t.Finished) continue;
            _tweens.RemoveAt(i);
            if (_byKey.TryGetValue((t.Node, t.Channel), out var current) && current == t) _byKey.Remove((t.Node, t.Channel));
        }
        if (_finished.Count == 0) return;
        var callbacks = _finished.ToArray();
        _finished.Clear();
        foreach (var callback in callbacks)
        {
            try
            {
                callback();
            }
            catch (Exception e)
            {
                Plugin.Log.Error($"Pulse UI animation callback failed: {e}");
            }
        }
    }

    private void LateUpdate()
    {
        var size = ((RectTransform) transform).rect.size;
        if (size != _size)
        {
            _size = size;
            _dirty = true;
        }
        if (!_dirty || Node == null || Node.Destroyed) return;
        _dirty = false;
        try
        {
            KitLayout.Arrange(Node, 0, 0, size.x, size.y);
        }
        catch (Exception e)
        {
            Plugin.Log.Error($"Pulse UI layout failed ({Node.Owner.Mod.Id}): {e}");
        }
    }

    private void OnDestroy()
    {
        _tweens.Clear();
        _byKey.Clear();
        var disposed = Disposed;
        Disposed = null;
        disposed?.Invoke();
    }
}
