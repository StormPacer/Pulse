using System;
using UnityEngine;
using Zenject;

namespace Pulse.Kit;

internal enum KitSceneKind { None, Menu, Game, Pause }

internal static class KitScene
{
    private static DiContainer? _menuContainer;

    public static DiContainer? MenuContainer => _menuContainer;
    public static KitSceneKind Current { get; private set; }
    public static DiContainer? Container { get; private set; }
    public static Transform? PauseContainer { get; private set; }
    public static event Action? Changed;

    public static string Name(KitSceneKind scene) => scene switch
    {
        KitSceneKind.Menu => "menu",
        KitSceneKind.Game => "game",
        KitSceneKind.Pause => "pause",
        _ => "none",
    };

    public static KitSceneKind? Parse(string name) => name switch
    {
        "menu" => KitSceneKind.Menu,
        "game" => KitSceneKind.Game,
        "pause" => KitSceneKind.Pause,
        _ => null,
    };

    public static void MenuLoaded(DiContainer container)
    {
        _menuContainer = container;
        Set(KitSceneKind.Menu, container, null);
    }

    public static void MenuUnloaded(DiContainer container)
    {
        if (_menuContainer != container) return;
        _menuContainer = null;
        if (Current == KitSceneKind.Menu) Set(KitSceneKind.None, null, null);
    }

    public static void MenuActive()
    {
        if (_menuContainer != null) Set(KitSceneKind.Menu, _menuContainer, null);
    }

    public static void GameStarted(DiContainer container, Transform? pauseContainer) =>
        Set(KitSceneKind.Game, container, pauseContainer);

    public static void GameEnded(DiContainer container)
    {
        if (Container == container) Set(KitSceneKind.None, null, null);
    }

    public static void Paused(bool paused)
    {
        if (Current is KitSceneKind.Game or KitSceneKind.Pause)
            Set(paused ? KitSceneKind.Pause : KitSceneKind.Game, Container, PauseContainer);
    }

    private static void Set(KitSceneKind scene, DiContainer? container, Transform? pauseContainer)
    {
        if (Current == scene && Container == container && PauseContainer == pauseContainer) return;
        Current = scene;
        Container = container;
        PauseContainer = pauseContainer;
        KitAnchors.SceneChanged();
        foreach (var handler in Changed?.GetInvocationList() ?? Array.Empty<Delegate>())
        {
            try
            {
                ((Action) handler)();
            }
            catch (Exception e)
            {
                Plugin.Log.Error($"Updating a panel for the \"{Name(scene)}\" scene failed: {e}");
            }
        }
    }
}
