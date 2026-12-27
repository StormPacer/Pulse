using System;
using System.Collections.Generic;
using Pulse.Scripting;
using Pulse.UI;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;
using UnityEngine;

namespace Pulse.Kit;

internal sealed class KitNative
{
    private readonly Dictionary<int, KitNode> _nodes = new();
    private readonly Dictionary<int, Dictionary<string, JsValue>> _handlers = new();
    private readonly List<KitRoot> _roots = new();
    private int _nextId = 1;

    public KitNative(ScriptMod mod)
    {
        Mod = mod;
    }

    public ScriptMod Mod { get; }
    public int NodeCount => _nodes.Count;

    public JsValue Build(Engine engine)
    {
        var o = new JsObject(engine);
        o.Set("create", Fn(engine, "create", args =>
        {
            var kind = args.Length > 0 && args[0].IsString() ? args[0].AsString() : "";
            var k = kind switch
            {
                "view" => KitKind.View,
                "text" => KitKind.Text,
                "image" => KitKind.Image,
                "button" => KitKind.Button,
                "primaryButton" => KitKind.PrimaryButton,
                "fragment" => KitKind.Fragment,
                "scroll" => KitKind.Scroll,
                _ => throw new ArgumentException($"unknown element kind \"{kind}\""),
            };
            var node = new KitNode(_nextId++, k, this);
            _nodes[node.Id] = node;
            return node.Id;
        }));
        o.Set("set", Fn(engine, "set", args =>
        {
            if (Node(args, 0) is { } node) node.Set(Key(args, 1), Arg(args, 2));
            return JsValue.Undefined;
        }));
        o.Set("setMany", Fn(engine, "setMany", args =>
        {
            if (Node(args, 0) is not { } node || args.Length < 2 || args[1] is not ObjectInstance props) return JsValue.Undefined;
            foreach (var key in props.GetOwnPropertyKeys(Jint.Runtime.Types.String))
                node.Set(key.AsString(), ToClr(props.Get(key)));
            return JsValue.Undefined;
        }));
        o.Set("insert", Fn(engine, "insert", args =>
        {
            var parent = Node(args, 0);
            var child = Node(args, 1);
            if (parent == null || child == null) return JsValue.Undefined;
            if (child.IsRoot) throw new ArgumentException("a mounted root can't be moved");
            parent.Insert(child, Node(args, 2));
            return JsValue.Undefined;
        }));
        o.Set("remove", Fn(engine, "remove", args =>
        {
            if (Node(args, 0) is { } node && !HasLeavingAncestor(node)) node.Remove();
            return JsValue.Undefined;
        }));
        o.Set("destroy", Fn(engine, "destroy", args =>
        {
            Node(args, 0)?.Destroy();
            return JsValue.Undefined;
        }));
        o.Set("on", Fn(engine, "on", args =>
        {
            if (Node(args, 0) is not { } node) return JsValue.Undefined;
            var name = Key(args, 1);
            if (name is not ("click" or "hover" or "press" or "drag" or "scroll"))
                throw new ArgumentException($"unknown event \"{name}\" (click, hover, press, drag, scroll)");
            var fn = args.Length > 2 ? args[2] : JsValue.Undefined;
            if (!fn.IsCallable()) throw new ArgumentException($"\"on{char.ToUpperInvariant(name[0])}{name.Substring(1)}\" must be a function");
            if (!_handlers.TryGetValue(node.Id, out var map)) _handlers[node.Id] = map = new Dictionary<string, JsValue>();
            map[name] = fn;
            if (name != "scroll" && (node.Button == null || name != "click")) node.EnsureInteractive();
            return JsValue.Undefined;
        }));
        o.Set("animate", Fn(engine, "animate", args =>
        {
            var node = Node(args, 0);
            var done = args.Length > 3 && args[3].IsCallable() ? args[3] : JsValue.Undefined;
            if (node == null || args.Length < 2 || args[1] is not ObjectInstance)
            {
                if (done.IsCallable()) Mod.TryCall(done, JsValue.Undefined, Array.Empty<JsValue>(), "animation", out _);
                return JsValue.Undefined;
            }
            var targets = KitNode.Channels(ToClr(args[1]), "animate");
            var timing = KitNode.Timing(args.Length > 2 ? ToClr(args[2]) ?? 250.0 : 250.0, "animate options", 250);
            if (targets.Count == 0) throw new ArgumentException("animate: nothing to animate");
            var pending = targets.Count;
            foreach (var (channel, to) in targets)
                node.Animate(channel, to, timing, () =>
                {
                    if (--pending == 0 && done.IsCallable()) Mod.TryCall(done, JsValue.Undefined, Array.Empty<JsValue>(), "animation", out _);
                });
            return JsValue.Undefined;
        }));
        o.Set("exists", Fn(engine, "exists", args => Node(args, 0) != null));
        o.Set("rect", Fn(engine, "rect", args =>
        {
            if (Node(args, 0) is not { } node || node.Root == null) return JsValue.Null;
            float x = 0, y = 0;
            for (var n = node; n != null && !n.IsRoot; n = n.Parent)
            {
                if (!n.IsFragment)
                {
                    x += n.Shown.x;
                    y += n.Shown.y;
                }
                if (n.Parent?.Scroller is { } scroller) y -= scroller.Offset;
            }
            var root = node.Root.Node.Shown;
            var r = new JsObject(engine);
            r.Set("x", x);
            r.Set("y", y);
            r.Set("width", node.Shown.width);
            r.Set("height", node.Shown.height);
            r.Set("rootWidth", root.width);
            r.Set("rootHeight", root.height);
            return r;
        }));
        o.Set("easings", Fn(engine, "easings", _ => JsValue.FromObject(engine, new List<string>(KitEasing.Names).ToArray())));
        return o;
    }

    public KitNode CreateRoot(GameObject host, Action disposed)
    {
        var node = new KitNode(_nextId++, KitKind.View, this);
        _nodes[node.Id] = node;
        var root = node.MakeRoot(host);
        _roots.Add(root);
        root.Disposed = () =>
        {
            _roots.Remove(root);
            if (!node.Destroyed) node.Gone();
            disposed();
        };
        return node;
    }

    public void DestroyAll()
    {
        foreach (var root in _roots.ToArray())
            if (root != null) UnityEngine.Object.Destroy(root.Node.Go);
        _roots.Clear();
    }

    internal void Forget(KitNode node)
    {
        _nodes.Remove(node.Id);
        _handlers.Remove(node.Id);
    }

    internal void Dispatch(KitNode node, string name, object? arg)
    {
        if (!_handlers.TryGetValue(node.Id, out var map) || !map.TryGetValue(name, out var fn)) return;
        var engine = Mod.Engine;
        JsValue value;
        switch (arg)
        {
            case null:
                value = JsValue.Undefined;
                break;
            case bool b:
                value = b ? JsBoolean.True : JsBoolean.False;
                break;
            case KitPointer p:
                var point = new JsObject(engine);
                point.Set("x", p.X);
                point.Set("y", p.Y);
                if (p.Down != null) point.Set("down", p.Down.Value);
                if (p.Phase != null) point.Set("phase", p.Phase);
                value = point;
                break;
            case KitScrollState st:
                var scroll = new JsObject(engine);
                scroll.Set("offset", st.Offset);
                scroll.Set("max", st.Max);
                scroll.Set("viewport", st.Viewport);
                scroll.Set("content", st.Content);
                scroll.Set("remaining", st.Max - st.Offset);
                value = scroll;
                break;
            default:
                value = JsValue.FromObject(engine, arg);
                break;
        }
        Mod.TryCall(fn, JsValue.Undefined, new[] { value }, $"UI {name} handler", out _);
    }

    internal void SetImage(KitNode node, string? source)
    {
        if (node.Image == null) return;
        ImageLoader.Set(node.Image, source, Mod, node.ContentChanged);
    }

    private static bool HasLeavingAncestor(KitNode node)
    {
        for (var p = node.Parent; p != null; p = p.Parent)
            if (p.Leaving) return true;
        return false;
    }

    private KitNode? Node(JsValue[] args, int index)
    {
        if (args.Length <= index || !args[index].IsNumber()) return null;
        return _nodes.TryGetValue((int) args[index].AsNumber(), out var node) && !node.Destroyed ? node : null;
    }

    private static string Key(JsValue[] args, int index) =>
        args.Length > index && args[index].IsString() ? args[index].AsString() : throw new ArgumentException("expected a property name");

    private static object? Arg(JsValue[] args, int index) => args.Length > index ? ToClr(args[index]) : null;

    private static object? ToClr(JsValue value, int depth = 0)
    {
        if (value.IsNull() || value.IsUndefined()) return null;
        if (value.IsString()) return value.AsString();
        if (value.IsNumber()) return value.AsNumber();
        if (value.IsBoolean()) return value.AsBoolean();
        if (depth > 8) throw new ArgumentException("value nested too deeply");
        if (value is Jint.Native.JsArray array)
        {
            var list = new object?[(int) array.Length];
            for (uint i = 0; i < array.Length; i++) list[i] = ToClr(array[i], depth + 1);
            return list;
        }
        if (value is ObjectInstance obj && !obj.IsCallable())
        {
            var map = new Dictionary<string, object?>();
            foreach (var key in obj.GetOwnPropertyKeys(Jint.Runtime.Types.String)) map[key.AsString()] = ToClr(obj.Get(key), depth + 1);
            return map;
        }
        throw new ArgumentException("functions can't be used here");
    }

    private ClrFunction Fn(Engine engine, string name, Func<JsValue[], JsValue> body) => new(engine, name, (_, args) =>
    {
        try
        {
            return body(args);
        }
        catch (ArgumentException e)
        {
            throw new JavaScriptException(engine.Intrinsics.TypeError, e.Message);
        }
    });
}
