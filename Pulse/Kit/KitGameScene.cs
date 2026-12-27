using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Zenject;

namespace Pulse.Kit;

internal sealed class KitGameScene : IInitializable, IDisposable
{
    private static readonly AccessTools.FieldRef<PauseMenuManager, Transform> PauseContainerOf =
        AccessTools.FieldRefAccess<PauseMenuManager, Transform>("_pauseContainerTransform");

    private readonly DiContainer _container;
    private readonly IGamePause? _pause;
    private readonly PauseMenuManager? _pauseMenu;

    public KitGameScene(DiContainer container, [InjectOptional] IGamePause? pause, [InjectOptional] PauseMenuManager? pauseMenu)
    {
        _container = container;
        _pause = pause;
        _pauseMenu = pauseMenu;
    }

    public void Initialize()
    {
        KitScene.GameStarted(_container, FindPauseContainer());
        if (_pause == null) return;
        _pause.didPauseEvent += OnPaused;
        _pause.didResumeEvent += OnResumed;
    }

    public void Dispose()
    {
        if (_pause != null)
        {
            _pause.didPauseEvent -= OnPaused;
            _pause.didResumeEvent -= OnResumed;
        }
        KitScene.GameEnded(_container);
    }

    private static void OnPaused() => KitScene.Paused(true);

    private static void OnResumed() => KitScene.Paused(false);

    private Transform? FindPauseContainer()
    {
        var menu = _pauseMenu != null
            ? _pauseMenu
            : Resources.FindObjectsOfTypeAll<PauseMenuManager>().FirstOrDefault(m => m != null && m.gameObject.scene.isLoaded);
        return menu != null ? PauseContainerOf(menu) : null;
    }
}
