using System;
using System.Collections.Generic;
using HMUI;
using SiraUtil.Logging;
using Zenject;
using Object = UnityEngine.Object;

namespace Pulse.UI.ModManager;

internal sealed class ModManagerScreen : IDisposable
{
    private static readonly string[] Slots = { Kit.KitSlots.ManagerLeft, Kit.KitSlots.ManagerMain, Kit.KitSlots.ManagerRight };

    private readonly DiContainer _container;
    private readonly SiraLog _log;
    private readonly List<ViewController> _views = new();
    private ScreenFlowCoordinator? _flow;
    private FlowCoordinator? _presentedFrom;

    public ModManagerScreen(DiContainer container, SiraLog log)
    {
        _container = container;
        _log = log;
    }

    public void Dispose()
    {
        foreach (var slot in Slots) Kit.KitSlots.SetHost(slot, null);
        if (_flow != null) Object.Destroy(_flow.gameObject);
        foreach (var view in _views)
            if (view != null) Object.Destroy(view.gameObject);
        _views.Clear();
    }

    public void Open()
    {
        try
        {
            if (_flow == null) Create();
            var main = MenuScreens.MainFlow(_container) ?? throw new InvalidOperationException("the main menu isn't ready");
            _presentedFrom = main.YoungestChildFlowCoordinatorOrSelf();
            _presentedFrom.PresentFlowCoordinator(_flow!);
            foreach (var slot in Slots) Kit.KitSlots.Opened(slot);
        }
        catch (Exception e)
        {
            _log.Error($"Could not open the mod manager: {e}");
        }
    }

    private void Close()
    {
        if (_flow != null && _presentedFrom != null) _presentedFrom.DismissFlowCoordinator(_flow);
    }

    private ViewController View(string name, string slot)
    {
        var view = MenuScreens.CreateView(_container, name);
        _views.Add(view);
        Kit.KitSlots.SetHost(slot, view.gameObject);
        return view;
    }

    private void Create()
    {
        var left = View("Pulse.ModManager.Store", Kit.KitSlots.ManagerLeft);
        var main = View("Pulse.ModManager.List", Kit.KitSlots.ManagerMain);
        var right = View("Pulse.ModManager.Details", Kit.KitSlots.ManagerRight);
        _flow = MenuScreens.CreateFlow(_container, "Pulse.ModManager");
        _flow.Setup("Pulse", main, left, right);
        _flow.BackPressed = Close;
    }
}
