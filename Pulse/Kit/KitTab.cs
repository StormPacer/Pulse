using System;
using Pulse.Scripting;
using UnityEngine;

namespace Pulse.Kit;

[Flags]
internal enum MenuType
{
    None = 0,
    Solo = 1,
    Online = 2,
    Campaign = 4,
    Custom = 8,
    All = Solo | Online | Campaign | Custom,
}

internal sealed class KitTab
{
    public KitTab(ScriptMod mod, string name, MenuType menus, Action<GameObject> mount)
    {
        Mod = mod;
        Name = name;
        Menus = menus;
        Mount = mount;
    }

    public ScriptMod Mod { get; }
    public string Name { get; }
    public MenuType Menus { get; }
    public Action<GameObject> Mount { get; }
    public bool Removed { get; set; }
}
