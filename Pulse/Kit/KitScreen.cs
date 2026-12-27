using System;
using Pulse.Scripting;
using Jint;
using Jint.Native;

namespace Pulse.Kit;

internal sealed class KitScreen
{
    public KitScreen(ScriptMod mod, KitNative native, JsValue mount, string text)
    {
        Mod = mod;
        Native = native;
        MountFn = mount;
        Text = text;
    }

    private static int _nextId;

    public int Id { get; } = ++_nextId;
    public ScriptMod Mod { get; }
    public KitNative Native { get; }
    public JsValue MountFn { get; }
    public string Text { get; }
    public string Hint { get; set; } = "";
    public string Title { get; set; } = "";
    public JsValue Main { get; set; } = JsValue.Undefined;
    public JsValue Left { get; set; } = JsValue.Undefined;
    public JsValue Right { get; set; } = JsValue.Undefined;
    public JsValue OnOpen { get; set; } = JsValue.Undefined;
    public JsValue OnClose { get; set; } = JsValue.Undefined;
    public JsValue OnClick { get; set; } = JsValue.Undefined;
    public bool IsOpen { get; set; }
    public bool Removed { get; set; }

    public void Call(JsValue fn, string label)
    {
        if (fn.IsCallable()) Mod.TryCall(fn, JsValue.Undefined, Array.Empty<JsValue>(), label, out _, ScriptErrorPhase.Event);
    }
}
