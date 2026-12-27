using System;
using System.Collections.Generic;
using System.Linq;
using Pulse.Scripting;
using SiraUtil.Logging;
using Zenject;

namespace Pulse.Kit;

internal sealed class KitRegistry : IInitializable
{
    private readonly ApiRegistry _apis;
    private readonly SiraLog _log;
    private readonly List<KitScreen> _screens = new();
    private readonly List<KitTab> _tabs = new();

    public KitRegistry(ApiRegistry apis, SiraLog log)
    {
        _apis = apis;
        _log = log;
    }

    public IReadOnlyList<KitScreen> Screens => _screens;
    public event Action<KitScreen>? Added;
    public event Action<KitScreen>? Removed;
    public KitPresenter? Presenter { get; set; }
    public IReadOnlyList<KitTab> Tabs => _tabs;
    public event Action<KitTab>? TabAdded;
    public event Action<KitTab>? TabRemoved;

    public void Initialize() => _apis.RegisterPerMod("kit", mod => new KitApi(this, mod).Build());

    public void Add(KitScreen screen)
    {
        _screens.Add(screen);
        Notify(Added, screen);
    }

    public void Remove(KitScreen screen)
    {
        if (screen.Removed) return;
        screen.Removed = true;
        _screens.Remove(screen);
        Notify(Removed, screen);
    }

    public void AddTab(KitTab tab)
    {
        _tabs.Add(tab);
        Notify(TabAdded, tab, tab.Mod.Id, tab.Name);
    }

    public void RemoveTab(KitTab tab)
    {
        if (tab.Removed) return;
        tab.Removed = true;
        _tabs.Remove(tab);
        Notify(TabRemoved, tab, tab.Mod.Id, tab.Name);
    }

    public void RemoveAll(ScriptMod mod)
    {
        foreach (var s in _screens.Where(s => s.Mod == mod).ToList()) Remove(s);
        foreach (var t in _tabs.Where(t => t.Mod == mod).ToList()) RemoveTab(t);
    }

    private void Notify(Action<KitScreen>? handlers, KitScreen screen) => Notify(handlers, screen, screen.Mod.Id, screen.Text);

    private void Notify<T>(Action<T>? handlers, T item, string modId, string name)
    {
        try
        {
            handlers?.Invoke(item);
        }
        catch (Exception e)
        {
            _log.Error($"UI update for {modId}'s \"{name}\" failed: {e}");
        }
    }
}
