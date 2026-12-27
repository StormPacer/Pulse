using System;
using System.Collections.Generic;
using System.Linq;
using Pulse.UI;
using HMUI;
using Jint;
using Jint.Native;
using SiraUtil.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zenject;
using Object = UnityEngine.Object;

namespace Pulse.Kit;

internal sealed class KitPresenter : IInitializable, IDisposable
{
    private sealed class Shown
    {
        public ScreenFlowCoordinator? Flow;
        public ViewController? Main, Left, Right;
        public FlowCoordinator? PresentedFrom;
        public readonly List<KitNode> Roots = new();
    }

    private readonly KitRegistry _registry;
    private readonly DiContainer _container;
    private readonly SiraLog _log;
    private readonly Dictionary<KitScreen, Shown> _shown = new();

    public KitPresenter(KitRegistry registry, DiContainer container, SiraLog log)
    {
        _registry = registry;
        _container = container;
        _log = log;
    }

    public void Initialize()
    {
        KitAssets.Load(_container);
        KitScene.MenuLoaded(_container);
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
        _registry.Presenter = this;
        _registry.Added += Show;
        _registry.Removed += Hide;
        foreach (var s in _registry.Screens) Show(s);
    }

    public void Dispose()
    {
        _registry.Added -= Show;
        _registry.Removed -= Hide;
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        KitScene.MenuUnloaded(_container);
        if (_registry.Presenter == this) _registry.Presenter = null;
        foreach (var s in _shown.Keys.ToList()) Hide(s);
    }

    private void Show(KitScreen screen)
    {
        if (_shown.ContainsKey(screen)) return;
        _shown[screen] = new Shown();
    }

    public void Activate(KitScreen screen)
    {
        if (screen.OnClick.IsCallable()) screen.Call(screen.OnClick, "onClick");
        else Open(screen);
    }

    private static void OnActiveSceneChanged(Scene previous, Scene next)
    {
        if (next.name == "MainMenu") KitScene.MenuActive();
    }

    private void Hide(KitScreen screen)
    {
        if (!_shown.TryGetValue(screen, out var shown)) return;
        _shown.Remove(screen);
        try
        {
            if (screen.IsOpen && shown.PresentedFrom != null && shown.Flow != null)
                shown.PresentedFrom.DismissFlowCoordinator(shown.Flow, ViewController.AnimationDirection.Horizontal, null, true);
            Unmount(shown);
            foreach (var go in new Component?[] { shown.Flow, shown.Main, shown.Left, shown.Right })
                if (go != null) Object.Destroy(go.gameObject);
        }
        catch (Exception e)
        {
            _log.Warn($"Removing {screen.Mod.Id}'s screen \"{screen.Text}\" failed: {e.Message}");
        }
        screen.IsOpen = false;
    }

    public bool Open(KitScreen screen)
    {
        if (screen.Removed || screen.Main.IsUndefined() || !_shown.TryGetValue(screen, out var shown)) return false;
        if (screen.IsOpen) return true;
        var main = MenuScreens.MainFlow(_container);
        if (main == null)
        {
            _log.Warn("The main menu isn't ready; can't open a screen yet.");
            return false;
        }

        if (shown.Flow == null)
        {
            shown.Main = MenuScreens.CreateView(_container, $"Pulse.{screen.Mod.Id}.Screen");
            if (screen.Left.IsCallable()) shown.Left = MenuScreens.CreateView(_container, $"Pulse.{screen.Mod.Id}.ScreenLeft");
            if (screen.Right.IsCallable()) shown.Right = MenuScreens.CreateView(_container, $"Pulse.{screen.Mod.Id}.ScreenRight");
            shown.Flow = MenuScreens.CreateFlow(_container, $"Pulse.{screen.Mod.Id}.ScreenFlow");
            shown.Flow.Setup(screen.Title, shown.Main, shown.Left, shown.Right);
            shown.Flow.BackPressed = () => Close(screen);
            shown.Flow.Closed = () =>
            {
                if (!screen.IsOpen) return;
                screen.IsOpen = false;
                Unmount(shown);
                screen.Call(screen.OnClose, "onClose");
            };
        }

        Mount(screen, shown, shown.Main!, screen.Main, "main");
        if (shown.Left != null) Mount(screen, shown, shown.Left, screen.Left, "left");
        if (shown.Right != null) Mount(screen, shown, shown.Right, screen.Right, "right");

        var from = main.YoungestChildFlowCoordinatorOrSelf();
        shown.PresentedFrom = from;
        screen.IsOpen = true;
        from.PresentFlowCoordinator(shown.Flow);
        screen.Call(screen.OnOpen, "onOpen");
        return true;
    }

    public void Close(KitScreen screen)
    {
        if (!_shown.TryGetValue(screen, out var shown) || !screen.IsOpen || shown.Flow == null || shown.PresentedFrom == null) return;
        shown.PresentedFrom.DismissFlowCoordinator(shown.Flow, ViewController.AnimationDirection.Horizontal, null, false);
    }

    private void Mount(KitScreen screen, Shown shown, ViewController view, JsValue render, string where)
    {
        JsValue dispose = JsValue.Undefined;
        var root = screen.Native.CreateRoot(view.gameObject, () =>
        {
            if (dispose.IsCallable()) screen.Mod.TryCall(dispose, JsValue.Undefined, Array.Empty<JsValue>(), $"unmount {where}", out _);
        });
        shown.Roots.Add(root);
        if (!screen.Mod.TryCall(screen.MountFn, JsValue.Undefined, new JsValue[] { root.Id, render }, $"screen \"{screen.Text}\" {where}", out dispose))
            dispose = JsValue.Undefined;
    }

    private static void Unmount(Shown shown)
    {
        foreach (var root in shown.Roots)
            if (!root.Destroyed && root.Go != null) Object.Destroy(root.Go);
        shown.Roots.Clear();
    }
}
