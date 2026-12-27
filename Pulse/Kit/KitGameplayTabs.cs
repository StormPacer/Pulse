using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HMUI;
using Pulse.UI;
using SiraUtil.Affinity;
using SiraUtil.Logging;
using UnityEngine;
using Zenject;
using Object = UnityEngine.Object;

namespace Pulse.Kit;

internal sealed class KitGameplayTabs : IInitializable, IDisposable, IAffinity
{
    private const string Title = "Pulse";
    private const float BarHeight = 7f;

    private static readonly FieldInfo PanelsField = AccessTools.Field(typeof(GameplaySetupViewController), "_panels");
    private static readonly FieldInfo SelectionField = AccessTools.Field(typeof(GameplaySetupViewController), "_selectionSegmentedControl");
    private static readonly FieldInfo PlayerPanelField = AccessTools.Field(typeof(GameplaySetupViewController), "_playerSettingsPanelController");
    private static readonly Type PanelType = AccessTools.Inner(typeof(GameplaySetupViewController), "Panel");
    private static readonly FieldInfo PanelTitleField = AccessTools.Field(PanelType, "title");
    private static readonly MethodInfo SetActivePanelMethod = AccessTools.Method(typeof(GameplaySetupViewController), "SetActivePanel");
    private static readonly MethodInfo RefreshContentMethod = AccessTools.Method(typeof(GameplaySetupViewController), "RefreshContent");

    private sealed class Refresher : MonoBehaviour, IRefreshable
    {
        public Action? Refreshed;
        public void Refresh() => Refreshed?.Invoke();
    }

    private readonly GameplaySetupViewController _setup;
    private readonly KitRegistry _registry;
    private readonly DiContainer _container;
    private readonly SiraLog _log;
    private readonly Dictionary<KitTab, GameObject> _mounted = new();
    private readonly List<KitTab> _visible = new();
    private GameObject? _panel;
    private RectTransform? _content;
    private TextSegmentedControl? _bar;
    private int _selected;
    private bool _refreshQueued;

    public KitGameplayTabs(GameplaySetupViewController setup, KitRegistry registry, DiContainer container, SiraLog log)
    {
        _setup = setup;
        _registry = registry;
        _container = container;
        _log = log;
    }

    public void Initialize()
    {
        _registry.TabAdded += OnTabsChanged;
        _registry.TabRemoved += OnTabRemoved;
    }

    public void Dispose()
    {
        _registry.TabAdded -= OnTabsChanged;
        _registry.TabRemoved -= OnTabRemoved;
        foreach (var go in _mounted.Values)
            if (go != null) Object.Destroy(go);
        _mounted.Clear();
        if (_panel != null) Object.Destroy(_panel);
    }

    [AffinityPostfix]
    [AffinityPatch(typeof(GameplaySetupViewController), "RefreshContent")]
    private void AfterRefreshContent(GameplaySetupViewController __instance)
    {
        if (__instance != _setup) return;
        try
        {
            AddPanel();
        }
        catch (Exception e)
        {
            _log.Error($"Adding the Mods tab to gameplay setup failed: {e}");
        }
    }

    private void OnTabRemoved(KitTab tab)
    {
        if (_mounted.TryGetValue(tab, out var go))
        {
            _mounted.Remove(tab);
            if (go != null) Object.Destroy(go);
        }
        OnTabsChanged(tab);
    }

    private void OnTabsChanged(KitTab _)
    {
        if (_refreshQueued || _setup == null || !_setup.isActiveAndEnabled) return;
        _refreshQueued = true;
        _setup.StartCoroutine(RefreshNextFrame());
    }

    private IEnumerator RefreshNextFrame()
    {
        yield return null;
        _refreshQueued = false;
        if (_setup != null && _setup.isActiveAndEnabled) RefreshContentMethod.Invoke(_setup, null);
    }

    private void AddPanel()
    {
        var current = CurrentMenu();
        _visible.Clear();
        _visible.AddRange(_registry.Tabs.Where(t => !t.Removed && (t.Menus & current) != 0).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase));
        EnsurePanel();
        if (_visible.Count == 0)
        {
            _panel!.SetActive(false);
            return;
        }

        var panels = (IList) PanelsField.GetValue(_setup);
        panels.Add(Activator.CreateInstance(PanelType, Title, _panel!.GetComponent<Refresher>(), _panel));
        var titles = panels.Cast<object>().Select(p => (string) PanelTitleField.GetValue(p)).ToList();
        var selection = (TextSegmentedControl) SelectionField.GetValue(_setup);
        selection.SetTexts(titles);
        SetActivePanelMethod.Invoke(_setup, new object[] { selection.selectedCellNumber });
        _selected = Math.Min(_selected, _visible.Count - 1);
        ShowTabs();
    }

    private void EnsurePanel()
    {
        if (_panel != null) return;
        var template = (RectTransform) ((Component) PlayerPanelField.GetValue(_setup)).transform;
        _panel = new GameObject("PulseModsPanel", typeof(RectTransform)) { layer = template.gameObject.layer };
        var rect = (RectTransform) _panel.transform;
        rect.SetParent(template.parent, false);
        rect.anchorMin = template.anchorMin;
        rect.anchorMax = template.anchorMax;
        rect.pivot = template.pivot;
        rect.anchoredPosition = template.anchoredPosition;
        rect.sizeDelta = template.sizeDelta;
        rect.localScale = template.localScale;
        _panel.AddComponent<Refresher>().Refreshed = ShowTabs;

        var selection = (TextSegmentedControl) SelectionField.GetValue(_setup);
        var barGo = _container.InstantiatePrefab(selection.gameObject, rect);
        barGo.name = "PulseModsTabs";
        foreach (Transform child in barGo.transform) Object.Destroy(child.gameObject);
        _bar = barGo.GetComponent<TextSegmentedControl>();
        var barRect = (RectTransform) barGo.transform;
        barRect.anchorMin = new Vector2(0, 1);
        barRect.anchorMax = new Vector2(1, 1);
        barRect.pivot = new Vector2(0.5f, 1);
        barRect.anchoredPosition = Vector2.zero;
        barRect.sizeDelta = new Vector2(0, BarHeight);
        _bar.didSelectCellEvent += (_, index) =>
        {
            _selected = index;
            ShowTabs();
        };

        var content = new GameObject("PulseModsContent", typeof(RectTransform)) { layer = _panel.layer };
        _content = (RectTransform) content.transform;
        _content.SetParent(rect, false);
        _content.anchorMin = Vector2.zero;
        _content.anchorMax = Vector2.one;
        _content.pivot = new Vector2(0.5f, 0.5f);
        _content.anchoredPosition = Vector2.zero;
        _content.sizeDelta = Vector2.zero;
    }

    private void ShowTabs()
    {
        if (_panel == null || _content == null || _bar == null || _visible.Count == 0) return;
        var many = _visible.Count > 1;
        _bar.gameObject.SetActive(many);
        if (many)
        {
            _bar.SetTexts(_visible.Select(t => t.Name).ToList());
            _bar.SelectCellWithNumber(_selected);
        }
        _content.offsetMax = new Vector2(0, many ? -(BarHeight + 1f) : 0);
        _content.offsetMin = Vector2.zero;

        foreach (var pair in _mounted)
            if (pair.Value != null) pair.Value.SetActive(false);
        var tab = _visible[Math.Min(_selected, _visible.Count - 1)];
        if (!_mounted.TryGetValue(tab, out var host) || host == null)
        {
            host = new GameObject($"Pulse.{tab.Mod.Id}.Tab", typeof(RectTransform)) { layer = _panel.layer };
            var hostRect = (RectTransform) host.transform;
            hostRect.SetParent(_content, false);
            hostRect.anchorMin = Vector2.zero;
            hostRect.anchorMax = Vector2.one;
            hostRect.sizeDelta = Vector2.zero;
            hostRect.anchoredPosition = Vector2.zero;
            _mounted[tab] = host;
            try
            {
                tab.Mount(host);
            }
            catch (Exception e)
            {
                _log.Error($"Showing {tab.Mod.Id}'s gameplay tab \"{tab.Name}\" failed: {e}");
            }
        }
        host.SetActive(true);
    }

    private MenuType CurrentMenu()
    {
        var flow = MenuScreens.MainFlow(_container)?.YoungestChildFlowCoordinatorOrSelf();
        return flow switch
        {
            CampaignFlowCoordinator => MenuType.Campaign,
            SinglePlayerLevelSelectionFlowCoordinator => MenuType.Solo,
            GameServerLobbyFlowCoordinator => MenuType.Online,
            _ => MenuType.Custom,
        };
    }
}
