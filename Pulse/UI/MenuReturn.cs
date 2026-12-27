using System;
using System.Collections;
using System.Collections.Generic;
using SiraUtil.Logging;
using UnityEngine;

namespace Pulse.UI;

internal sealed class MenuReturn : IDisposable
{
    private const float GiveUpAfter = 5f;

    private readonly SiraLog _log;
    private List<ScreenFlowCoordinator>? _chain;
    private MainFlowCoordinator? _main;
    private SinglePlayerLevelSelectionFlowCoordinator? _levels;

    public MenuReturn(SiraLog log) => _log = log;

    public void Dispose() => Release();

    public void Capture(MainFlowCoordinator main, SinglePlayerLevelSelectionFlowCoordinator levels)
    {
        Release();
        var chain = new List<ScreenFlowCoordinator>();
        for (var flow = main.childFlowCoordinator; flow is ScreenFlowCoordinator screen; flow = flow.childFlowCoordinator)
            chain.Add(screen);
        if (chain.Count == 0) return;
        foreach (var screen in chain) screen.Suspended = true;
        _chain = chain;
        _main = main;
        _levels = levels;
        levels.didFinishEvent += OnLevelsFinished;
    }

    private void OnLevelsFinished(SinglePlayerLevelSelectionFlowCoordinator _)
    {
        if (_levels != null) _levels.didFinishEvent -= OnLevelsFinished;
        _levels = null;
        if (_main != null && _chain != null) _main.StartCoroutine(Restore(_main, _chain));
    }

    private IEnumerator Restore(MainFlowCoordinator main, List<ScreenFlowCoordinator> chain)
    {
        var waited = 0f;
        while (main != null && (main.childFlowCoordinator != null || main.isInTransition) && waited < GiveUpAfter)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }
        if (_chain != chain) yield break;
        if (main == null || main.childFlowCoordinator != null)
        {
            Release();
            yield break;
        }
        _chain = null;
        try
        {
            HMUI.FlowCoordinator parent = main;
            foreach (var screen in chain)
            {
                if (screen == null) break;
                parent.PresentFlowCoordinator(screen, null, HMUI.ViewController.AnimationDirection.Horizontal, immediately: true);
                parent = screen;
            }
        }
        catch (Exception e)
        {
            _log.Warn($"Couldn't reopen the menu you came from: {e.Message}");
        }
        foreach (var screen in chain)
            if (screen != null) screen.Suspended = false;
    }

    private void Release()
    {
        if (_levels != null) _levels.didFinishEvent -= OnLevelsFinished;
        _levels = null;
        var chain = _chain;
        _chain = null;
        if (chain == null) return;
        foreach (var screen in chain)
        {
            if (screen == null) continue;
            screen.Suspended = false;
            if (!screen.isActivated) screen.Closed?.Invoke();
        }
    }
}
