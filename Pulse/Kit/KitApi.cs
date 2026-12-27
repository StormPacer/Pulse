using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Acornima.Ast;
using Pulse.Scripting;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Pulse.Kit;

internal sealed class KitApi
{
    private readonly KitRegistry _registry;
    private readonly ScriptMod _mod;
    private readonly Engine _engine;
    private readonly KitNative _native;
    private readonly List<KitFloating> _panels = new();
    private readonly List<Action> _pendingPanels = new();

    public KitApi(KitRegistry registry, ScriptMod mod)
    {
        _registry = registry;
        _mod = mod;
        _engine = mod.Engine;
        _native = new KitNative(mod);
        KitAssets.Loaded += BuildPendingPanels;
        mod.Unloading += m =>
        {
            KitAssets.Loaded -= BuildPendingPanels;
            _pendingPanels.Clear();
            registry.RemoveAll(m);
            KitSlots.RemoveAll(m);
            foreach (var panel in _panels.ToArray())
                if (panel != null) panel.Close();
            _panels.Clear();
            _native.DestroyAll();
        };
    }

    private static readonly Lazy<Prepared<Script>> KitScript = new(() =>
    {
        using var stream = typeof(KitApi).Assembly.GetManifestResourceStream("Pulse.Kit.kit.js")
            ?? throw new InvalidOperationException("Pulse.Kit.kit.js resource missing");
        using var reader = new StreamReader(stream);
        return Engine.PrepareScript(reader.ReadToEnd(), "pulse:kit.js");
    });

    public JsValue Build()
    {
        var factory = _engine.Evaluate(KitScript.Value);
        var host = new JsObject(_engine);
        var module = (ObjectInstance) _engine.Invoke(factory, _native.Build(_engine), host);
        var mount = module.Get("__mount");
        host.Set("floating", Fn("floating", args => Floating(args, mount)));

        var kit = new JsObject(_engine);
        foreach (var key in module.GetOwnPropertyKeys(Types.String))
            if (key.AsString() != "__mount") kit.Set(key, module.Get(key));
        kit.Set("screen", Fn("screen", args => Screen(args, mount)));
        kit.Set("floating", Fn("floating", args => Floating(args, mount)));
        kit.Set("gameplayTab", Fn("gameplayTab", args => GameplayTab(args, mount)));
        kit.Set("isMenuActive", Fn("isMenuActive", _ => _registry.Presenter != null));
        kit.Set("scene", Fn("scene", _ => KitScene.Name(KitScene.Current)));
        if (_mod.Definition.Builtin) kit.Set("slot", Fn("slot", args => Slot(args, mount)));
        kit.PreventExtensions();
        return kit;
    }

    private JsValue Slot(JsValue[] args, JsValue mount)
    {
        const string method = "pulse.kit.slot";
        var name = args.Length > 0 && args[0].IsString() ? args[0].AsString() : throw Error(method, "expected a slot name");
        var render = args.Length > 1 && args[1].IsCallable() ? args[1] : throw Error(method, "expected a render function");
        var onOpen = args.Length > 2 && args[2] is ObjectInstance options ? Function(options, "onOpen", method) : JsValue.Undefined;
        KitNode? current = null;
        KitSlots.Provide(name, _mod, host =>
        {
            if (current != null && !current.Destroyed) UnityEngine.Object.Destroy(current.Go);
            JsValue dispose = JsValue.Undefined;
            var root = _native.CreateRoot(host, () =>
            {
                if (dispose.IsCallable()) _mod.TryCall(dispose, JsValue.Undefined, Array.Empty<JsValue>(), "unmount slot", out _);
            });
            current = root;
            if (!_mod.TryCall(mount, JsValue.Undefined, new JsValue[] { root.Id, render }, $"slot \"{name}\"", out dispose))
                dispose = JsValue.Undefined;
        }, onOpen.IsCallable() ? () => _mod.TryCall(onOpen, JsValue.Undefined, Array.Empty<JsValue>(), $"slot \"{name}\" onOpen", out _) : null);
        return JsValue.Undefined;
    }

    private JsValue Screen(JsValue[] args, JsValue mount)
    {
        const string method = "pulse.kit.screen";
        if (args.Length == 0 || args[0] is not ObjectInstance o || o.IsCallable()) throw Error(method, "expected an options object");
        var text = String(o, "text", method);
        if (string.IsNullOrWhiteSpace(text)) throw Error(method, "\"text\" (the menu button label) is required");
        var main = Function(o, "main", method);
        var onClick = Function(o, "onClick", method);
        if (main.IsUndefined() && onClick.IsUndefined())
            throw Error(method, "give \"main\" (a function returning the screen's content), or \"onClick\" for a button without a screen");
        if (!main.IsUndefined() && !onClick.IsUndefined())
            throw Error(method, "give either \"main\" (a screen) or \"onClick\" (just a button), not both");
        var screen = new KitScreen(_mod, _native, mount, text!.Trim())
        {
            Hint = String(o, "hint", method) ?? "",
            Title = String(o, "title", method) ?? text.Trim(),
            Main = main,
            Left = Function(o, "left", method),
            Right = Function(o, "right", method),
            OnOpen = Function(o, "onOpen", method),
            OnClose = Function(o, "onClose", method),
            OnClick = onClick,
        };
        _registry.Add(screen);

        var handle = new JsObject(_engine);
        handle.Set("open", Fn("open", _ => !screen.Removed && _registry.Presenter?.Open(screen) == true));
        handle.Set("close", Fn("close", _ =>
        {
            _registry.Presenter?.Close(screen);
            return JsValue.Undefined;
        }));
        handle.Set("isOpen", Fn("isOpen", _ => screen.IsOpen));
        handle.Set("remove", Fn("remove", _ =>
        {
            _registry.Remove(screen);
            return JsValue.Undefined;
        }));
        return handle;
    }

    private JsValue Floating(JsValue[] args, JsValue mount)
    {
        const string method = "pulse.kit.floating";
        if (args.Length == 0 || args[0] is not ObjectInstance o || o.IsCallable()) throw Error(method, "expected an options object");
        var key = String(o, "key", method);
        if (string.IsNullOrWhiteSpace(key)) throw Error(method, "\"key\" is required (it remembers where the panel was moved to)");
        var render = Function(o, "render", method);
        if (render.IsUndefined()) throw Error(method, "\"render\" (a function returning the panel's content) is required");
        var onClose = Function(o, "onClose", method);
        var fullKey = o.Get("shared").IsBoolean() && o.Get("shared").AsBoolean() ? "pulse/" + key : _mod.Id + "/" + key;
        var anchor = Anchor(o, method);
        var scenes = Scenes(o, anchor, method);
        var draggable = !(o.Get("draggable").IsBoolean() && !o.Get("draggable").AsBoolean());
        var width = Number(o, "width", method) ?? 80;
        var height = Number(o, "height", method) ?? 40;
        var defaults = KitAnchors.DefaultPose(anchor);
        var position = Vector(o, "position", method, 3) is { } p ? new UnityEngine.Vector3(p[0], p[1], p[2]) : defaults.Position;
        var rotation = UnityEngine.Quaternion.Euler(Vector(o, "rotation", method, 3) is { } r ? new UnityEngine.Vector3(r[0], r[1], r[2]) : defaults.Rotation);

        KitFloating? panel = null;
        var open = true;
        JsValue dispose = JsValue.Undefined;
        void Build()
        {
            if (!open) return;
            panel = KitFloating.Create(fullKey, new UnityEngine.Vector2(width, height), anchor, scenes, position, rotation, draggable);
            var built = panel;
            _panels.Add(built);
            var root = _native.CreateRoot(built.gameObject, () =>
            {
                open = false;
                _panels.Remove(built);
                if (dispose.IsCallable()) _mod.TryCall(dispose, JsValue.Undefined, Array.Empty<JsValue>(), "unmount floating panel", out _);
                if (onClose.IsCallable()) _mod.TryCall(onClose, JsValue.Undefined, Array.Empty<JsValue>(), "onClose", out _, ScriptErrorPhase.Event);
            });
            if (!_mod.TryCall(mount, JsValue.Undefined, new JsValue[] { root.Id, render }, $"floating panel \"{key}\"", out dispose))
                dispose = JsValue.Undefined;
        }
        if (KitAssets.Ready) Build();
        else _pendingPanels.Add(Build);

        var handle = new JsObject(_engine);
        handle.Set("close", Fn("close", _ =>
        {
            if (panel != null) panel.Close();
            else open = false;
            return JsValue.Undefined;
        }));
        handle.Set("isOpen", Fn("isOpen", _ => open));
        handle.Set("isVisible", Fn("isVisible", _ => open && panel != null && panel.isActiveAndEnabled && panel.GetComponent<UnityEngine.Canvas>().enabled));
        handle.Set("resetPosition", Fn("resetPosition", _ =>
        {
            if (open && panel != null) panel.ResetPose(position, rotation);
            else KitPoses.Forget(KitFloating.PoseKeyFor(fullKey, anchor));
            return JsValue.Undefined;
        }));
        return handle;
    }

    private void BuildPendingPanels()
    {
        var pending = _pendingPanels.ToArray();
        _pendingPanels.Clear();
        foreach (var build in pending)
        {
            try
            {
                build();
            }
            catch (Exception e)
            {
                _mod.Host.Log.Error($"Showing a floating panel for {_mod.Id} failed: {e}");
            }
        }
    }

    private KitAnchor Anchor(ObjectInstance o, string method)
    {
        var name = String(o, "anchor", method);
        if (name == null) return KitAnchor.World;
        return KitAnchors.Parse(name) ?? throw Error(method,
            $"unknown anchor \"{name}\" (use \"world\", \"head\", \"leftHand\", \"rightHand\", \"pause\" or \"track\")");
    }

    private IReadOnlyCollection<KitSceneKind> Scenes(ObjectInstance o, KitAnchor anchor, string method)
    {
        var v = o.Get("scenes");
        if (v.IsUndefined() || v.IsNull())
            return new[] { anchor == KitAnchor.Pause ? KitSceneKind.Pause : KitSceneKind.Menu };
        if (v is not JsArray a || a.Length == 0) throw Error(method, "\"scenes\" must be a non-empty array of \"menu\", \"game\" and \"pause\"");
        var scenes = new HashSet<KitSceneKind>();
        for (uint i = 0; i < a.Length; i++)
        {
            var scene = a[i].IsString() ? KitScene.Parse(a[i].AsString()) : null;
            scenes.Add(scene ?? throw Error(method, $"unknown scene {a[i]} (use \"menu\", \"game\" or \"pause\")"));
        }
        if (anchor == KitAnchor.Pause && scenes.Any(s => s != KitSceneKind.Pause))
            throw Error(method, "the \"pause\" anchor only exists while paused, so \"scenes\" can only be [\"pause\"]");
        return scenes;
    }

    private JsValue GameplayTab(JsValue[] args, JsValue mount)
    {
        const string method = "pulse.kit.gameplayTab";
        if (args.Length == 0 || args[0] is not ObjectInstance o || o.IsCallable()) throw Error(method, "expected an options object");
        var name = String(o, "name", method)?.Trim();
        if (string.IsNullOrEmpty(name)) throw Error(method, "\"name\" (the tab's title) is required");
        var render = Function(o, "render", method);
        if (render.IsUndefined()) throw Error(method, "\"render\" (a function returning the tab's content) is required");
        var taken = _registry.Tabs.FirstOrDefault(t => t.Name == name);
        if (taken != null) throw Error(method, $"a gameplay tab named \"{name}\" already exists (from {taken.Mod.Id})");
        var menus = Menus(o, method);

        var tab = new KitTab(_mod, name!, menus, container =>
        {
            JsValue dispose = JsValue.Undefined;
            var root = _native.CreateRoot(container, () =>
            {
                if (dispose.IsCallable()) _mod.TryCall(dispose, JsValue.Undefined, Array.Empty<JsValue>(), "unmount gameplay tab", out _);
            });
            if (!_mod.TryCall(mount, JsValue.Undefined, new JsValue[] { root.Id, render }, $"gameplay tab \"{name}\"", out dispose))
                dispose = JsValue.Undefined;
        });
        _registry.AddTab(tab);

        var handle = new JsObject(_engine);
        handle.Set("remove", Fn("remove", _ =>
        {
            _registry.RemoveTab(tab);
            return JsValue.Undefined;
        }));
        handle.Set("isRemoved", Fn("isRemoved", _ => tab.Removed));
        return handle;
    }

    private MenuType Menus(ObjectInstance o, string method)
    {
        var v = o.Get("menus");
        if (v.IsUndefined() || v.IsNull()) return MenuType.All;
        if (v is not JsArray a || a.Length == 0) throw Error(method, "\"menus\" must be a non-empty array of \"solo\", \"online\", \"campaign\" and \"custom\"");
        var menus = MenuType.None;
        for (uint i = 0; i < a.Length; i++)
        {
            menus |= (a[i].IsString() ? a[i].AsString() : null) switch
            {
                "solo" => MenuType.Solo,
                "online" => MenuType.Online,
                "campaign" => MenuType.Campaign,
                "custom" => MenuType.Custom,
                _ => throw Error(method, $"unknown menu {a[i]} (use \"solo\", \"online\", \"campaign\" or \"custom\")"),
            };
        }
        return menus;
    }

    private float? Number(ObjectInstance o, string key, string method)
    {
        var v = o.Get(key);
        if (v.IsUndefined() || v.IsNull()) return null;
        return v.IsNumber() && v.AsNumber() > 0 ? (float) v.AsNumber() : throw Error(method, $"\"{key}\" must be a positive number");
    }

    private float[]? Vector(ObjectInstance o, string key, string method, int length)
    {
        var v = o.Get(key);
        if (v.IsUndefined() || v.IsNull()) return null;
        if (v is not JsArray a || a.Length != length) throw Error(method, $"\"{key}\" must be an array of {length} numbers");
        var result = new float[length];
        for (uint i = 0; i < length; i++)
            result[i] = a[i].IsNumber() ? (float) a[i].AsNumber() : throw Error(method, $"\"{key}\" must be an array of {length} numbers");
        return result;
    }

    private string? String(ObjectInstance o, string key, string method)
    {
        var v = o.Get(key);
        if (v.IsUndefined() || v.IsNull()) return null;
        return v.IsString() ? v.AsString() : throw Error(method, $"\"{key}\" must be a string");
    }

    private JsValue Function(ObjectInstance o, string key, string method)
    {
        var v = o.Get(key);
        if (v.IsUndefined() || v.IsNull()) return JsValue.Undefined;
        return v.IsCallable() ? v : throw Error(method, $"\"{key}\" must be a function");
    }

    private JavaScriptException Error(string method, string message) => new(_engine.Intrinsics.TypeError, $"{method}: {message}");

    private ClrFunction Fn(string name, Func<JsValue[], JsValue> body) => new(_engine, name, (_, args) => body(args));
}
