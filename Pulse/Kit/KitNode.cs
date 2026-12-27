using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using HMUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Pulse.Kit;

internal enum KitKind { View, Text, Image, Button, PrimaryButton, Fragment, Scroll }

internal sealed partial class KitNode
{
    private static readonly AccessTools.FieldRef<ImageView, float> Skew = AccessTools.FieldRefAccess<ImageView, float>("_skew");

    public KitNode(int id, KitKind kind, KitNative owner)
    {
        Id = id;
        Kind = kind;
        Owner = owner;
        if (kind is KitKind.Button or KitKind.PrimaryButton && (kind == KitKind.Button ? KitAssets.ButtonPrefab : KitAssets.PrimaryButtonPrefab) is { } prefab)
        {
            Button = Object.Instantiate(prefab);
            Go = Button.gameObject;
            Go.name = $"Kit{kind}{id}";
            Go.SetActive(true);
            Button.onClick = new Button.ButtonClickedEvent();
            Button.interactable = true;
            foreach (var c in Go.GetComponents<Component>())
                if (c is ContentSizeFitter or LayoutElement) Object.Destroy(c);
            var content = Go.transform.Find("Content");
            if (content != null && content.GetComponent<LayoutElement>() is { } contentLayout) Object.Destroy(contentLayout);
            Text = Go.transform.Find("Content/Text")?.GetComponent<TMP_Text>();
            if (Text != null)
            {
                foreach (var c in Text.GetComponents<MonoBehaviour>())
                    if (c.GetType().Name.StartsWith("Localized", StringComparison.Ordinal)) Object.Destroy(c);
                Text.richText = true;
                Text.text = "";
            }
            Button.onClick.AddListener(() => Owner.Dispatch(this, "click", null));
        }
        else
        {
            Go = new GameObject($"Kit{kind}{id}", typeof(RectTransform)) { layer = 5 };
            if (kind is KitKind.Button or KitKind.PrimaryButton) EnsureBackground("panel");
            if (kind == KitKind.Text)
            {
                Go.SetActive(false);
                var text = Go.AddComponent<CurvedTextMeshPro>();
                if (KitAssets.Font != null) text.font = KitAssets.Font;
                if (KitAssets.FontMaterial != null) text.fontSharedMaterial = KitAssets.FontMaterial;
                text.fontSize = 4;
                text.color = Color.white;
                text.richText = true;
                text.alignment = TextAlignmentOptions.Left;
                text.raycastTarget = false;
#pragma warning disable CS0618
                text.enableWordWrapping = true;
#pragma warning restore CS0618
                text.overflowMode = TextOverflowModes.Overflow;
                Text = text;
                Go.SetActive(true);
            }
            else if (kind == KitKind.Image)
            {
                Image = Go.AddComponent<ImageView>();
                if (KitAssets.NoGlow != null) Image.material = KitAssets.NoGlow;
                Image.preserveAspect = true;
                Image.raycastTarget = false;
                Image.enabled = false;
            }
        }
        Rect = (RectTransform) Go.transform;
        Rect.anchorMin = Rect.anchorMax = new Vector2(0, 1);
        Rect.pivot = kind == KitKind.Fragment ? new Vector2(0, 1) : new Vector2(0.5f, 0.5f);
        Rect.sizeDelta = Vector2.zero;
        ChildHost = Rect;
        if (kind == KitKind.Scroll)
        {
            Style.Direction = KitDirection.Column;
            Style.Shrink = 1;
            Go.AddComponent<RectMask2D>();
            EnsureBackground(null).raycastTarget = true;
            var content = new GameObject("Content", typeof(RectTransform)) { layer = 5 };
            ChildHost = (RectTransform) content.transform;
            ChildHost.SetParent(Rect, false);
            ChildHost.anchorMin = ChildHost.anchorMax = ChildHost.pivot = new Vector2(0, 1);
            ChildHost.anchoredPosition = Vector2.zero;
            Scroller = Go.AddComponent<KitScroller>();
            Scroller.Init(this);
        }
        for (var i = 0; i < ChannelCount; i++) Current[i] = Base[i] = DefaultValue((KitChannel) i);
    }

    public int Id { get; }
    public KitKind Kind { get; }
    public KitNative Owner { get; }
    public GameObject Go { get; }
    public RectTransform Rect { get; }
    public RectTransform ChildHost { get; }
    public KitScroller? Scroller { get; }
    public KitNode? Parent { get; private set; }
    public KitRoot? Root { get; private set; }
    public List<KitNode> Children { get; } = new();
    public KitStyle Style { get; } = new();
    public TMP_Text? Text { get; }
    public ImageView? Image { get; private set; }
    public Button? Button { get; }
    public bool IsFragment => Kind == KitKind.Fragment;
    public bool IsRoot { get; private set; }
    public bool Leaving { get; private set; }
    public bool Destroyed { get; private set; }
    public bool HasOwnContent => Kind is KitKind.Text or KitKind.Image or KitKind.Button or KitKind.PrimaryButton;
    public bool DragsWindow { get; private set; }

    public void Insert(KitNode child, KitNode? before)
    {
        if (child == this || IsAncestor(child)) throw new ArgumentException("a node can't contain itself");
        child.Parent?.Children.Remove(child);
        var index = before != null ? Children.IndexOf(before) : -1;
        if (index < 0) Children.Add(child);
        else Children.Insert(index, child);
        child.Parent = this;
        child.Rect.SetParent(ChildHost, false);
        if (before != null && before.Rect.parent == ChildHost) child.Rect.SetSiblingIndex(before.Rect.GetSiblingIndex());
        else child.Rect.SetAsLastSibling();
        var wasMounted = child.Root != null;
        child.SetRoot(Root);
        if (Root != null && !wasMounted) child.Entered();
        MarkDirty();
    }

    private bool IsAncestor(KitNode node)
    {
        for (var p = Parent; p != null; p = p.Parent)
            if (p == node) return true;
        return false;
    }

    internal KitRoot MakeRoot(GameObject host)
    {
        IsRoot = true;
        Rect.SetParent(host.transform, false);
        Rect.anchorMin = Vector2.zero;
        Rect.anchorMax = Vector2.one;
        Rect.pivot = new Vector2(0.5f, 0.5f);
        Rect.sizeDelta = Vector2.zero;
        Rect.anchoredPosition = Vector2.zero;
        var root = Go.AddComponent<KitRoot>();
        root.Node = this;
        SetRoot(root);
        return root;
    }

    internal void Gone()
    {
        Destroyed = true;
        foreach (var c in Children) c.Gone();
        Owner.Forget(this);
    }

    internal void SetRoot(KitRoot? root)
    {
        Root = root;
        foreach (var c in Children) c.SetRoot(root);
    }

    public void Remove(Action? done = null)
    {
        if (Destroyed)
        {
            done?.Invoke();
            return;
        }
        if (done != null) (_onDestroyed ??= new List<Action>()).Add(done);
        if (Leaving) return;
        var animate = Root != null && Go.activeInHierarchy;
        if (animate && Exit != null)
        {
            Leaving = true;
            Parent?.MarkDirty();
            SetInteractive(false);
            var pending = Exit.Count;
            foreach (var (channel, value) in Exit)
                Animate(channel, value, ExitTiming, () =>
                {
                    if (--pending == 0) Destroy();
                });
            if (pending == 0) Destroy();
            return;
        }
        if (animate && IsFragment && Children.Any(c => c.HasExit))
        {
            Leaving = true;
            Parent?.MarkDirty();
            var children = Children.ToList();
            var pending = children.Count;
            foreach (var child in children)
                child.Remove(() =>
                {
                    if (--pending == 0) Destroy();
                });
            return;
        }
        Destroy();
    }

    private List<Action>? _onDestroyed;
    private bool HasExit => !Destroyed && (Exit != null || IsFragment && Children.Any(c => c.HasExit));

    public void Destroy()
    {
        if (Destroyed) return;
        foreach (var c in Children.ToArray()) c.Destroy();
        Destroyed = true;
        Root?.CancelTweens(this);
        Parent?.Children.Remove(this);
        Parent?.MarkDirty();
        Parent = null;
        Owner.Forget(this);
        if (Go != null) Object.Destroy(Go);
        var callbacks = _onDestroyed;
        _onDestroyed = null;
        if (callbacks != null)
            foreach (var callback in callbacks) callback();
    }

    public void MarkDirty() => Root?.MarkDirty();
}
