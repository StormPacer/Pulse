using System;
using System.Collections.Generic;
using UnityEngine;

namespace Pulse.Kit;

internal sealed partial class KitNode
{
    public UnityEngine.Rect Layout { get; private set; }
    public UnityEngine.Rect Shown { get; private set; }
    private bool _hasLayout;

    public void SetLayout(UnityEngine.Rect rect)
    {
        if (rect.width < 0) rect.width = 0;
        if (rect.height < 0) rect.height = 0;
        var changed = !_hasLayout || rect != Layout;
        Layout = rect;
        if (!changed) return;
        var transition = Parent?.LayoutTransition;
        if (_hasLayout && transition != null && Root != null && Shown != rect)
            Root.StartTween(this, KitChannel.Layout, RectVector(Shown), RectVector(rect), transition.Value, null);
        else
        {
            Root?.CancelTween(this, KitChannel.Layout);
            Shown = rect;
            ApplyRect();
        }
        _hasLayout = true;
        foreach (var c in Children)
            if (c.IsFragment) c.FitFragment(rect.width, rect.height);
    }

    private void FitFragment(float w, float h)
    {
        Rect.anchoredPosition = Vector2.zero;
        Rect.sizeDelta = new Vector2(w, h);
        foreach (var c in Children)
            if (c.IsFragment) c.FitFragment(w, h);
    }

    private static Vector4 RectVector(UnityEngine.Rect r) => new(r.x, r.y, r.width, r.height);

    private void ApplyRect()
    {
        if (IsFragment || IsRoot || Destroyed) return;
        var r = Shown;
        Rect.sizeDelta = new Vector2(r.width, r.height);
        Rect.anchoredPosition = new Vector2(r.x + r.width / 2 + Current[(int) KitChannel.TranslateX].x,
            -(r.y + r.height / 2) - Current[(int) KitChannel.TranslateY].x);
    }

    public Vector2 MeasureContent(float maxWidth, bool widthFixed, float? fixedHeight)
    {
        var key = (Mathf.Round(maxWidth * 100), widthFixed, fixedHeight);
        if (_measureVersion == _cachedVersion && _measureCache.TryGetValue(key, out var cached)) return cached;
        if (_measureVersion != _cachedVersion)
        {
            _measureCache.Clear();
            _cachedVersion = _measureVersion;
        }
        var size = MeasureContentUncached(maxWidth, widthFixed, fixedHeight);
        if (_measureCache.Count > 16) _measureCache.Clear();
        _measureCache[key] = size;
        return size;
    }

    private int _measureVersion, _cachedVersion = -1;
    private readonly Dictionary<(float, bool, float?), Vector2> _measureCache = new();
    internal void ContentChanged()
    {
        _measureVersion++;
        MarkDirty();
    }

    private Vector2 MeasureContentUncached(float maxWidth, bool widthFixed, float? fixedHeight)
    {
        switch (Kind)
        {
            case KitKind.Text:
                if (Text == null || string.IsNullOrEmpty(Text.text)) return new Vector2(0, Text != null ? Text.fontSize * 1.2f : 0);
                var unbounded = Text.GetPreferredValues(Text.text, 100000f, 0);
#pragma warning disable CS0618
                var wraps = Text.enableWordWrapping;
#pragma warning restore CS0618
                if (!widthFixed && unbounded.x <= maxWidth) return unbounded;
                if (!wraps) return new Vector2(Math.Min(unbounded.x, maxWidth), unbounded.y);
                var wrapped = Text.GetPreferredValues(Text.text, maxWidth, 0);
                return new Vector2(widthFixed ? maxWidth : Math.Min(wrapped.x, maxWidth), wrapped.y);
            case KitKind.Button:
            case KitKind.PrimaryButton:
                var label = Text != null && !string.IsNullOrEmpty(Text.text) ? Text.GetPreferredValues(Text.text, 100000f, 0) : Vector2.zero;
                return new Vector2(Math.Min(label.x + 8, Math.Max(maxWidth, 12)), Math.Max(8, label.y + 3));
            case KitKind.Image:
                var sprite = Image != null ? Image.sprite : null;
                if (sprite == null || fixedHeight == null && !widthFixed) return Vector2.zero;
                var aspect = sprite.rect.width / Math.Max(1, sprite.rect.height);
                return widthFixed ? new Vector2(maxWidth, maxWidth / aspect) : new Vector2(fixedHeight!.Value * aspect, fixedHeight.Value);
        }
        return Vector2.zero;
    }
}
