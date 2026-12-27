using System;
using System.Collections.Generic;
using System.Linq;
using Pulse.Scripting;
using UnityEngine;

namespace Pulse.Kit;

internal static class KitSlots
{
    public const string ManagerLeft = "pulse.manager.left";
    public const string ManagerMain = "pulse.manager.main";
    public const string ManagerRight = "pulse.manager.right";

    private sealed class Provider
    {
        public Provider(ScriptMod mod, Action<GameObject> build, Action? opened)
        {
            Mod = mod;
            Build = build;
            Open = opened;
        }

        public ScriptMod Mod { get; }
        public Action<GameObject> Build { get; }
        public Action? Open { get; }
    }

    private static readonly Dictionary<string, GameObject> Hosts = new();
    private static readonly Dictionary<string, Provider> Providers = new();

    public static void SetHost(string name, GameObject? host)
    {
        if (host == null)
        {
            Hosts.Remove(name);
            return;
        }
        Hosts[name] = host;
        if (Providers.TryGetValue(name, out var provider)) Run(name, provider, host);
    }

    public static void Opened(string name)
    {
        if (Providers.TryGetValue(name, out var provider)) provider.Open?.Invoke();
    }

    public static void Provide(string name, ScriptMod mod, Action<GameObject> build, Action? opened = null)
    {
        var provider = new Provider(mod, build, opened);
        Providers[name] = provider;
        if (Hosts.TryGetValue(name, out var host) && host != null) Run(name, provider, host);
    }

    public static void RemoveAll(ScriptMod mod)
    {
        foreach (var name in Providers.Where(p => p.Value.Mod == mod).Select(p => p.Key).ToList()) Providers.Remove(name);
    }

    private static void Run(string name, Provider provider, GameObject host)
    {
        try
        {
            provider.Build(host);
        }
        catch (Exception e)
        {
            Plugin.Log.Error($"Filling the UI slot {name} failed: {e}");
        }
    }
}
