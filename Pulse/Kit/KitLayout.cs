using System;
using System.Collections.Generic;
using UnityEngine;

namespace Pulse.Kit;

internal static class KitLayout
{
    private const float Huge = 100000f;

    public static void FlowChildren(KitNode node, List<KitNode> into, bool absolute)
    {
        foreach (var child in node.Children)
        {
            if (child.Leaving || child.Style.Hidden) continue;
            if (child.IsFragment)
            {
                FlowChildren(child, into, absolute);
                continue;
            }
            if (child.Style.Absolute == absolute) into.Add(child);
        }
    }

    public static Vector2 Measure(KitNode node, float parentW, float parentH, float maxW)
    {
        var s = node.Style;
        var fixedW = s.Width.Resolve(parentW);
        var fixedH = s.Height.Resolve(parentH);
        float w, h;
        if (fixedW != null && fixedH != null)
        {
            w = fixedW.Value;
            h = fixedH.Value;
        }
        else
        {
            var widthLimit = fixedW ?? Math.Min(maxW, s.MaxWidth.Resolve(parentW) ?? Huge);
            var content = node.HasOwnContent
                ? node.MeasureContent(Math.Max(0, widthLimit - s.Padding.Horizontal), fixedW != null, fixedH)
                : MeasureChildren(node, fixedW, fixedH, parentW, parentH, Math.Max(0, widthLimit - s.Padding.Horizontal));
            w = fixedW ?? content.x + s.Padding.Horizontal;
            h = fixedH ?? content.y + s.Padding.Vertical;
        }
        return new Vector2(s.ClampWidth(w, parentW), s.ClampHeight(h, parentH));
    }

    private static Vector2 MeasureChildren(KitNode node, float? fixedW, float? fixedH, float parentW, float parentH, float innerMaxW)
    {
        var s = node.Style;
        var children = Pool.Get();
        FlowChildren(node, children, absolute: false);
        var innerW = (fixedW ?? parentW) - s.Padding.Horizontal;
        var innerH = (fixedH ?? parentH) - s.Padding.Vertical;
        float main = 0, cross = 0;
        var row = s.Direction == KitDirection.Row;
        foreach (var child in children)
        {
            var m = child.Style.Margin;
            var size = Measure(child, innerW, innerH, Math.Max(0, innerMaxW - m.Horizontal));
            if (row)
            {
                main += size.x + m.Horizontal;
                cross = Math.Max(cross, size.y + m.Vertical);
            }
            else
            {
                main += size.y + m.Vertical;
                cross = Math.Max(cross, size.x + m.Horizontal);
            }
        }
        if (children.Count > 1) main += s.Gap * (children.Count - 1);
        Pool.Return(children);
        return row ? new Vector2(main, cross) : new Vector2(cross, main);
    }

    public static void Arrange(KitNode node, float x, float y, float w, float h)
    {
        node.SetLayout(new Rect(x, y, w, h));
        if (node.HasOwnContent) return;
        if (node.Scroller != null)
        {
            ArrangeScroll(node, w, h);
            return;
        }
        var s = node.Style;
        var innerX = s.Padding.Left;
        var innerY = s.Padding.Top;
        var innerW = Math.Max(0, w - s.Padding.Horizontal);
        var innerH = Math.Max(0, h - s.Padding.Vertical);
        var row = s.Direction == KitDirection.Row;
        var innerMain = row ? innerW : innerH;
        var innerCross = row ? innerH : innerW;

        var children = Pool.Get();
        FlowChildren(node, children, absolute: false);
        var count = children.Count;
        var mainSizes = new float[count];
        var crossSizes = new float[count];
        float used = 0, growTotal = 0, shrinkTotal = 0;
        for (var i = 0; i < count; i++)
        {
            var c = children[i];
            var cs = c.Style;
            var m = cs.Margin;
            var align = cs.AlignSelf ?? s.AlignItems;
            if (row)
            {
                var size = Measure(c, innerW, innerH, Math.Max(0, innerW - m.Horizontal));
                mainSizes[i] = size.x;
                crossSizes[i] = align == KitAlign.Stretch && cs.Height.IsAuto ? cs.ClampHeight(innerH - m.Vertical, innerH) : size.y;
                used += size.x + m.Horizontal;
            }
            else
            {
                var natural = Measure(c, innerW, innerH, Math.Max(0, innerW - m.Horizontal));
                var width = align == KitAlign.Stretch && cs.Width.IsAuto ? cs.ClampWidth(innerW - m.Horizontal, innerW) : Math.Min(natural.x, Math.Max(0, innerW - m.Horizontal));
                crossSizes[i] = width;
                mainSizes[i] = Math.Abs(width - natural.x) < 0.01f || !cs.Height.IsAuto ? natural.y : MeasureAtWidth(c, width, innerW, innerH).y;
                used += mainSizes[i] + m.Vertical;
            }
            growTotal += cs.Grow;
            shrinkTotal += cs.Shrink * mainSizes[i];
        }
        if (count > 1) used += s.Gap * (count - 1);

        var free = innerMain - used;
        if (free > 0.001f && growTotal > 0)
        {
            for (var i = 0; i < count; i++)
            {
                var cs = children[i].Style;
                if (cs.Grow <= 0) continue;
                var grown = mainSizes[i] + free * cs.Grow / growTotal;
                mainSizes[i] = row ? cs.ClampWidth(grown, innerW) : cs.ClampHeight(grown, innerH);
            }
            free = 0;
        }
        else if (free < -0.001f && shrinkTotal > 0)
        {
            for (var i = 0; i < count; i++)
            {
                var cs = children[i].Style;
                if (cs.Shrink <= 0) continue;
                var shrunk = mainSizes[i] + free * cs.Shrink * mainSizes[i] / shrinkTotal;
                mainSizes[i] = row ? cs.ClampWidth(shrunk, innerW) : cs.ClampHeight(shrunk, innerH);
            }
            free = 0;
        }

        if (row)
            for (var i = 0; i < count; i++)
            {
                var c = children[i];
                var align = c.Style.AlignSelf ?? s.AlignItems;
                if (align == KitAlign.Stretch && c.Style.Height.IsAuto) continue;
                if (c.Style.Height.IsAuto) crossSizes[i] = MeasureAtWidth(c, mainSizes[i], innerW, innerH).y;
            }

        float offset = 0, between = s.Gap;
        if (free > 0.001f)
            switch (s.Justify)
            {
                case KitJustify.Center: offset = free / 2; break;
                case KitJustify.End: offset = free; break;
                case KitJustify.Between: if (count > 1) between += free / (count - 1); break;
                case KitJustify.Around: offset = free / count / 2; between += free / count; break;
                case KitJustify.Evenly: offset = free / (count + 1); between += free / (count + 1); break;
            }

        var pos = offset;
        for (var i = 0; i < count; i++)
        {
            var c = children[i];
            var m = c.Style.Margin;
            var align = c.Style.AlignSelf ?? s.AlignItems;
            var crossMarginStart = row ? m.Top : m.Left;
            var crossMarginTotal = row ? m.Vertical : m.Horizontal;
            var crossFree = innerCross - crossSizes[i] - crossMarginTotal;
            var crossPos = crossMarginStart + align switch
            {
                KitAlign.Center => crossFree / 2,
                KitAlign.End => crossFree,
                _ => 0,
            };
            if (row)
            {
                pos += m.Left;
                Arrange(c, innerX + pos, innerY + crossPos, mainSizes[i], crossSizes[i]);
                pos += mainSizes[i] + m.Right + between;
            }
            else
            {
                pos += m.Top;
                Arrange(c, innerX + crossPos, innerY + pos, crossSizes[i], mainSizes[i]);
                pos += mainSizes[i] + m.Bottom + between;
            }
        }
        Pool.Return(children);

        var absolutes = Pool.Get();
        FlowChildren(node, absolutes, absolute: true);
        foreach (var c in absolutes)
        {
            var cs = c.Style;
            float? cw = cs.Width.Resolve(w), ch = cs.Height.Resolve(h);
            if (cw == null && cs.Left != null && cs.Right != null) cw = Math.Max(0, w - cs.Left.Value - cs.Right.Value);
            if (ch == null && cs.Top != null && cs.Bottom != null) ch = Math.Max(0, h - cs.Top.Value - cs.Bottom.Value);
            var size = Measure(c, w, h, cw ?? w);
            var fw = cw ?? size.x;
            var fh = ch ?? (cw != null ? MeasureAtWidth(c, fw, w, h).y : size.y);
            var ax = cs.Left ?? (cs.Right != null ? w - cs.Right.Value - fw : 0);
            var ay = cs.Top ?? (cs.Bottom != null ? h - cs.Bottom.Value - fh : 0);
            Arrange(c, ax, ay, fw, fh);
        }
        Pool.Return(absolutes);
    }

    private static void ArrangeScroll(KitNode node, float w, float h)
    {
        var s = node.Style;
        const float gutter = 1.6f;
        var innerW = Math.Max(0, w - s.Padding.Horizontal - gutter);
        var children = Pool.Get();
        FlowChildren(node, children, absolute: false);
        var y = s.Padding.Top;
        for (var i = 0; i < children.Count; i++)
        {
            var c = children[i];
            var cs = c.Style;
            var m = cs.Margin;
            var align = cs.AlignSelf ?? s.AlignItems;
            var natural = Measure(c, innerW, h, Math.Max(0, innerW - m.Horizontal));
            var width = align == KitAlign.Stretch && cs.Width.IsAuto ? cs.ClampWidth(innerW - m.Horizontal, innerW) : Math.Min(natural.x, Math.Max(0, innerW - m.Horizontal));
            var height = Math.Abs(width - natural.x) < 0.01f || !cs.Height.IsAuto ? natural.y : MeasureAtWidth(c, width, innerW, h).y;
            var free = innerW - width - m.Horizontal;
            var cx = s.Padding.Left + m.Left + align switch { KitAlign.Center => free / 2, KitAlign.End => free, _ => 0 };
            if (i > 0) y += s.Gap;
            y += m.Top;
            Arrange(c, cx, y, width, height);
            y += height + m.Bottom;
        }
        Pool.Return(children);
        node.ChildHost.sizeDelta = new Vector2(w, 0);
        node.Scroller!.SetSizes(y + s.Padding.Bottom, h);
    }

    private static Vector2 MeasureAtWidth(KitNode c, float width, float parentW, float parentH)
    {
        var saved = c.Style.Width;
        c.Style.Width = KitLength.Units(width);
        try
        {
            return Measure(c, parentW, parentH, width);
        }
        finally
        {
            c.Style.Width = saved;
        }
    }

    private static class Pool
    {
        private static readonly Stack<List<KitNode>> Free = new();
        public static List<KitNode> Get() => Free.Count > 0 ? Free.Pop() : new List<KitNode>();

        public static void Return(List<KitNode> list)
        {
            list.Clear();
            Free.Push(list);
        }
    }
}
