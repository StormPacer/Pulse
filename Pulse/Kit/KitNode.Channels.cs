using System;
using System.Collections.Generic;
using HMUI;
using UnityEngine;

namespace Pulse.Kit;

internal sealed partial class KitNode
{
    private const int ChannelCount = 9;
    public readonly Vector4[] Base = new Vector4[ChannelCount];
    public readonly Vector4[] Current = new Vector4[ChannelCount];
    private Dictionary<KitChannel, Vector4>? _hover;
    private bool _hovered;
    public Dictionary<KitChannel, KitTiming> Transitions { get; } = new();
    public KitTiming? DefaultTransition { get; set; }
    public KitTiming? LayoutTransition { get; set; }
    public Dictionary<KitChannel, Vector4>? Enter { get; set; }
    public KitTiming EnterTiming { get; set; } = KitTiming.Default(220);
    public Dictionary<KitChannel, Vector4>? Exit { get; set; }
    public KitTiming ExitTiming { get; set; } = KitTiming.Default(180);

    private Vector4 DefaultValue(KitChannel c) => c switch
    {
        KitChannel.Opacity => new Vector4(1, 0, 0, 0),
        KitChannel.Scale => new Vector4(1, 0, 0, 0),
        KitChannel.Color => Text != null ? (Vector4) Text.color : Image != null ? (Vector4) Image.color : (Vector4) Color.white,
        KitChannel.BgColor => Background != null ? (Vector4) Background.color : new Vector4(1, 1, 1, 1),
        _ => Vector4.zero,
    };

    private Vector4 Effective(KitChannel c) => _hovered && _hover != null && _hover.TryGetValue(c, out var h) ? h : Base[(int) c];

    public void SetChannel(KitChannel c, Vector4 value)
    {
        Base[(int) c] = value;
        MoveTo(c);
    }

    private void MoveTo(KitChannel c)
    {
        var target = Effective(c);
        var timing = Transitions.TryGetValue(c, out var t) ? t : DefaultTransition;
        if (timing != null && Root != null && Go.activeInHierarchy && Current[(int) c] != target)
            Root.StartTween(this, c, Current[(int) c], target, timing.Value, null);
        else
        {
            Root?.CancelTween(this, c);
            WriteChannel(c, target);
        }
    }

    public void Animate(KitChannel c, Vector4 to, KitTiming timing, Action? done)
    {
        if (Root == null)
        {
            WriteChannel(c, to);
            done?.Invoke();
            return;
        }
        var from = c == KitChannel.Width ? new Vector4(Shown.width, 0, 0, 0) : c == KitChannel.Height ? new Vector4(Shown.height, 0, 0, 0) : Current[(int) c];
        Root.StartTween(this, c, from, to, timing, done);
    }

    public void WriteChannel(KitChannel c, Vector4 v)
    {
        if (Destroyed) return;
        if (c == KitChannel.Layout)
        {
            Shown = new UnityEngine.Rect(v.x, v.y, v.z, v.w);
            ApplyRect();
            return;
        }
        if (c is KitChannel.Width or KitChannel.Height)
        {
            if (c == KitChannel.Width) Style.Width = KitLength.Units(Math.Max(0, v.x));
            else Style.Height = KitLength.Units(Math.Max(0, v.x));
            MarkDirty();
            return;
        }
        Current[(int) c] = v;
        switch (c)
        {
            case KitChannel.Opacity:
                var group = Go.GetComponent<CanvasGroup>() ?? (v.x < 0.999f ? Go.AddComponent<CanvasGroup>() : null);
                if (group != null)
                {
                    group.alpha = Mathf.Clamp01(v.x);
                    group.blocksRaycasts = v.x > 0.01f && !Leaving;
                }
                break;
            case KitChannel.Scale:
                Rect.localScale = new Vector3(v.x, v.x, 1);
                break;
            case KitChannel.TranslateX:
            case KitChannel.TranslateY:
                ApplyRect();
                break;
            case KitChannel.Rotate:
                Rect.localRotation = Quaternion.Euler(0, 0, -v.x);
                break;
            case KitChannel.Color:
                if (Text != null && Button == null) Text.color = v;
                else if (Image != null) Image.color = v;
                else if (Text != null) Text.color = v;
                break;
            case KitChannel.BgColor:
                if (Background != null) Background.color = v;
                break;
        }
    }

    internal void Entered()
    {
        if (Enter != null && Root != null)
        {
            foreach (var (channel, from) in Enter)
            {
                if (channel is KitChannel.Width or KitChannel.Height or KitChannel.Layout) continue;
                WriteChannel(channel, from);
                Root.StartTween(this, channel, from, Effective(channel), EnterTiming, null);
            }
        }
        foreach (var c in Children) c.Entered();
    }

    public ImageView? Background { get; private set; }

    private bool _bgColorSet;
    private string? _bgSprite;

    private ImageView EnsureBackground(string? sprite)
    {
        if (Background == null)
        {
            if (Kind == KitKind.Image && Image != null) return Image;
            Background = Go.GetComponent<ImageView>() ?? Go.AddComponent<ImageView>();
            if (KitAssets.NoGlow != null) Background.material = KitAssets.NoGlow;
            Background.color = new Color(1, 1, 1, 0);
            Background.raycastTarget = false;
        }
        if (sprite != null)
        {
            _bgSprite = sprite;
            var template = KitAssets.Template(sprite);
            if (template != null)
            {
                Background.sprite = template.sprite;
                Background.type = template.type;
                Background.material = template.material;
                Background.pixelsPerUnitMultiplier = template.pixelsPerUnitMultiplier;
                Background.color = template.color;
            }
            else
            {
                var s = KitAssets.Background(sprite);
                if (s == null) throw new ArgumentException($"the game has no background/sprite named \"{sprite}\"");
                Background.sprite = s;
                Background.type = s.border != Vector4.zero ? UnityEngine.UI.Image.Type.Sliced : UnityEngine.UI.Image.Type.Simple;
                Background.material = sprite == "fog" && KitAssets.Fog != null ? KitAssets.Fog : KitAssets.NoGlow;
                if (!_bgColorSet && Background.color.a <= 0) Background.color = new Color(1, 1, 1, 1);
            }
            if (_bgColorSet) Background.color = Current[(int) KitChannel.BgColor];
            else Base[(int) KitChannel.BgColor] = Current[(int) KitChannel.BgColor] = Background.color;
        }
        UsePlainMaterialForColor();
        return Background;
    }

    private void UsePlainMaterialForColor()
    {
        if (!_bgColorSet || Background == null || _bgSprite == "fog" || KitAssets.NoGlow == null) return;
        if (Background.material != KitAssets.NoGlow) Background.material = KitAssets.NoGlow;
    }
}
