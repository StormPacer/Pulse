using System;
using System.Collections.Generic;
using Jint.Native;

namespace Pulse.Scripting;

internal sealed class EventManager
{
    internal sealed class Listener
    {
        public Listener(JsValue callback, string script, bool once)
        {
            Callback = callback;
            Script = script;
            Once = once;
        }

        public JsValue Callback { get; }
        public string Script { get; }
        public bool Once { get; }
    }

    private readonly Dictionary<string, List<Listener>> _listeners = new(StringComparer.Ordinal);

    public int Count
    {
        get
        {
            var n = 0;
            foreach (var list in _listeners.Values) n += list.Count;
            return n;
        }
    }

    public bool HasListeners(string eventName) => _listeners.TryGetValue(eventName, out var list) && list.Count > 0;

    public void Add(string eventName, JsValue callback, string script, bool once)
    {
        if (!_listeners.TryGetValue(eventName, out var list))
        {
            list = new List<Listener>();
            _listeners[eventName] = list;
        }
        list.Add(new Listener(callback, script, once));
    }

    public bool Remove(string eventName, JsValue callback)
    {
        if (!_listeners.TryGetValue(eventName, out var list)) return false;
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i].Callback, callback))
            {
                list.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    public Listener[] TakeSnapshot(string eventName)
    {
        if (!_listeners.TryGetValue(eventName, out var list) || list.Count == 0) return Array.Empty<Listener>();
        var snapshot = list.ToArray();
        list.RemoveAll(l => l.Once);
        return snapshot;
    }

    public void Clear() => _listeners.Clear();
}
