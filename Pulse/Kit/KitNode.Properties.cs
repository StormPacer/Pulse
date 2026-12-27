using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Pulse.Kit;

internal sealed partial class KitNode
{
    public void Set(string key, object? value)
    {
        switch (key)
        {
            case "width": Style.Width = KitLength.Parse(value, key); AnimateSize(KitChannel.Width); break;
            case "height": Style.Height = KitLength.Parse(value, key); AnimateSize(KitChannel.Height); break;
            case "minWidth": Style.MinWidth = KitLength.Parse(value, key); break;
            case "maxWidth": Style.MaxWidth = KitLength.Parse(value, key); break;
            case "minHeight": Style.MinHeight = KitLength.Parse(value, key); break;
            case "maxHeight": Style.MaxHeight = KitLength.Parse(value, key); break;
            case "grow": case "flex": Style.Grow = Number(value, key, 0); break;
            case "shrink": Style.Shrink = Number(value, key, 0); break;
            case "direction":
                Style.Direction = Str(value, key) switch
                {
                    "row" => KitDirection.Row,
                    "column" => KitDirection.Column,
                    _ => throw new ArgumentException("\"direction\" must be \"row\" or \"column\""),
                };
                break;
            case "gap": Style.Gap = Number(value, key, 0); break;
            case "padding": Style.Padding = Edges(value, key); break;
            case "paddingX": Style.Padding.Left = Style.Padding.Right = Number(value, key, 0); break;
            case "paddingY": Style.Padding.Top = Style.Padding.Bottom = Number(value, key, 0); break;
            case "paddingTop": Style.Padding.Top = Number(value, key, 0); break;
            case "paddingRight": Style.Padding.Right = Number(value, key, 0); break;
            case "paddingBottom": Style.Padding.Bottom = Number(value, key, 0); break;
            case "paddingLeft": Style.Padding.Left = Number(value, key, 0); break;
            case "margin": Style.Margin = Edges(value, key); break;
            case "marginX": Style.Margin.Left = Style.Margin.Right = Number(value, key, 0); break;
            case "marginY": Style.Margin.Top = Style.Margin.Bottom = Number(value, key, 0); break;
            case "marginTop": Style.Margin.Top = Number(value, key, 0); break;
            case "marginRight": Style.Margin.Right = Number(value, key, 0); break;
            case "marginBottom": Style.Margin.Bottom = Number(value, key, 0); break;
            case "marginLeft": Style.Margin.Left = Number(value, key, 0); break;
            case "align": Style.AlignItems = KitStyle.ParseAlign(Str(value, key), key); break;
            case "alignSelf": Style.AlignSelf = value == null ? null : KitStyle.ParseAlign(Str(value, key), key); break;
            case "justify": Style.Justify = KitStyle.ParseJustify(Str(value, key)); break;
            case "position":
                Style.Absolute = Str(value, key) switch
                {
                    "absolute" => true,
                    "relative" or "static" => false,
                    _ => throw new ArgumentException("\"position\" must be \"absolute\" or \"relative\""),
                };
                break;
            case "left": Style.Left = Optional(value, key); break;
            case "top": Style.Top = Optional(value, key); break;
            case "right": Style.Right = Optional(value, key); break;
            case "bottom": Style.Bottom = Optional(value, key); break;
            case "hidden": Style.Hidden = Truthy(value); Go.SetActive(!Style.Hidden); break;
            case "visible": Style.Hidden = !Truthy(value); Go.SetActive(!Style.Hidden); break;

            case "opacity": SetChannel(KitChannel.Opacity, F(Number(value, key, 0))); return;
            case "scale": SetChannel(KitChannel.Scale, F(Number(value, key, 0))); return;
            case "translateX": case "x": SetChannel(KitChannel.TranslateX, F(Number(value, key))); return;
            case "translateY": case "y": SetChannel(KitChannel.TranslateY, F(Number(value, key))); return;
            case "rotate": SetChannel(KitChannel.Rotate, F(Number(value, key))); return;
            case "color": SetChannel(KitChannel.Color, KitColor.Parse(value, key)); return;
            case "bg":
                if (Kind == KitKind.Scroll && value == null) return;
                if (value == null)
                {
                    if (Background != null) Background.enabled = _interaction != null;
                    if (Background != null) Background.color = new Color(1, 1, 1, 0);
                }
                else
                {
                    EnsureBackground(Str(value, key)).enabled = true;
                }
                return;
            case "bgColor": _bgColorSet = true; EnsureBackground(null).enabled = true; SetChannel(KitChannel.BgColor, KitColor.Parse(value, key)); return;
            case "gradient":
                var bg = EnsureBackground(null);
                if (value == null) bg.gradient = false;
                else if (value is object[] { Length: 2 } stops)
                {
                    bg.gradient = true;
                    bg.color0 = KitColor.Parse(stops[0], key);
                    bg.color1 = KitColor.Parse(stops[1], key);
                    bg.enabled = true;
                }
                else throw new ArgumentException("\"gradient\" must be [fromColor, toColor] or null");
                return;
            case "skew":
                var target = Background ?? Image ?? EnsureBackground(null);
                Skew(target) = Number(value, key);
                target.SetVerticesDirty();
                return;
            case "clip":
                var mask = Go.GetComponent<RectMask2D>();
                if (Truthy(value)) { if (mask == null) Go.AddComponent<RectMask2D>(); }
                else if (mask != null) Object.Destroy(mask);
                return;
            case "interactable":
                _interactable = Truthy(value);
                SetInteractive(!Leaving);
                return;
            case "dragWindow":
                DragsWindow = Truthy(value);
                if (DragsWindow) EnsureInteractive();
                return;
            case "scrollTo":
                if (Scroller == null) throw new ArgumentException("\"scrollTo\" only applies to scroll views");
                if (value is IDictionary<string, object?> to)
                    Scroller.ScrollTo(to.TryGetValue("offset", out var o) && o != null ? Number(o, "scrollTo.offset") : 0,
                        !to.TryGetValue("animated", out var an) || an is not false);
                else Scroller.ScrollTo(Number(value, key), true);
                return;
            case "scrollSpeed":
                if (Scroller == null) throw new ArgumentException("\"scrollSpeed\" only applies to scroll views");
                Scroller.Speed = Number(value, key, 0);
                return;
            case "hover":
                _hover = value == null ? null : Channels(value, key);
                if (_hover != null) EnsureInteractive();
                return;

            case "text":
                RequireText(key).text = value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture);
                break;
            case "fontSize": RequireText(key).fontSize = Number(value, key, 0.1f); break;
            case "bold": SetFontStyle(FontStyles.Bold, Truthy(value)); break;
            case "italic": SetFontStyle(FontStyles.Italic, Truthy(value)); break;
            case "textAlign":
                RequireText(key).alignment = Str(value, key) switch
                {
                    "left" => TextAlignmentOptions.Left,
                    "center" => TextAlignmentOptions.Center,
                    "right" => TextAlignmentOptions.Right,
                    "justified" => TextAlignmentOptions.Justified,
                    _ => throw new ArgumentException("\"textAlign\" must be left, center, right or justified"),
                };
                return;
            case "wrap":
#pragma warning disable CS0618
                RequireText(key).enableWordWrapping = Truthy(value);
#pragma warning restore CS0618
                break;
            case "overflow":
                RequireText(key).overflowMode = Str(value, key) switch
                {
                    "visible" => TextOverflowModes.Overflow,
                    "ellipsis" => TextOverflowModes.Ellipsis,
                    "clip" => TextOverflowModes.Truncate,
                    _ => throw new ArgumentException("\"overflow\" must be visible, ellipsis or clip"),
                };
                return;
            case "lineSpacing": RequireText(key).lineSpacing = Number(value, key); break;
            case "richText": RequireText(key).richText = Truthy(value); break;

            case "src":
                if (Image == null) throw new ArgumentException("\"src\" only applies to images");
                Owner.SetImage(this, value == null ? null : Str(value, key));
                return;
            case "preserveAspect":
                if (Image == null) throw new ArgumentException("\"preserveAspect\" only applies to images");
                Image.preserveAspect = Truthy(value);
                return;

            case "transition": SetTransitions(value); return;
            case "layoutTransition": LayoutTransition = value == null || value is false ? null : Timing(value, key, 250); return;
            case "enter": (Enter, EnterTiming) = Spec(value, key, 220); return;
            case "exit": (Exit, ExitTiming) = Spec(value, key, 180); return;

            default:
                throw new ArgumentException($"unknown property \"{key}\"");
        }
        ContentChanged();
    }

    private void AnimateSize(KitChannel channel)
    {
        KitTiming timing;
        if (Transitions.TryGetValue(channel, out var t)) timing = t;
        else if (DefaultTransition is { } d) timing = d;
        else return;
        if (Root == null || !_hasLayout) return;
        var length = channel == KitChannel.Width ? Style.Width : Style.Height;
        var parent = Parent?.Layout ?? Layout;
        var to = length.Resolve(channel == KitChannel.Width ? parent.width : parent.height);
        if (to == null) return;
        var from = channel == KitChannel.Width ? Shown.width : Shown.height;
        if (Math.Abs(from - to.Value) < 0.01f) return;
        if (channel == KitChannel.Width) Style.Width = KitLength.Units(from);
        else Style.Height = KitLength.Units(from);
        Root.StartTween(this, channel, F(from), F(to.Value), timing, null);
    }

    private TMP_Text RequireText(string key) =>
        Text ?? throw new ArgumentException($"\"{key}\" only applies to text and buttons");

    private void SetFontStyle(FontStyles style, bool on)
    {
        var text = RequireText("font style");
        text.fontStyle = on ? text.fontStyle | style : text.fontStyle & ~style;
    }
}
