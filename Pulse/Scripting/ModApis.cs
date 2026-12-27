using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Pulse.Scripting;

internal static class ModApis
{
    private static readonly Regex NamePattern = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);
    public static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
        { "isLoaded", "getVersion", "list", "hasApi", "apis", "integrations" };

    private static readonly object Lock = new();
    private static readonly Dictionary<string, (object api, string owner)> Registered = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<(string name, IDictionary<string, object?>? payload)> PendingEvents = new();

    public static event Action? Changed;

    public static void Register(string name, object api, string owner)
    {
        if (name == null || !NamePattern.IsMatch(name))
            throw new ArgumentException($"API name '{name}' must be a JS identifier (letters, digits, _; max 64 characters).", nameof(name));
        if (Reserved.Contains(name)) throw new ArgumentException($"API name '{name}' is reserved.", nameof(name));
        if (api == null) throw new ArgumentNullException(nameof(api));
        lock (Lock)
        {
            if (Registered.TryGetValue(name, out var existing) && !ReferenceEquals(existing.api, api))
                throw new InvalidOperationException($"An API named '{name}' is already registered by {existing.owner}.");
            Registered[name] = (api, owner);
        }
        Changed?.Invoke();
    }

    public static bool Unregister(string name)
    {
        bool removed;
        lock (Lock) removed = Registered.Remove(name);
        if (removed) Changed?.Invoke();
        return removed;
    }

    public static bool IsRegistered(string name)
    {
        lock (Lock) return Registered.ContainsKey(name);
    }

    public static List<KeyValuePair<string, object>> Snapshot()
    {
        lock (Lock)
        {
            var list = new List<KeyValuePair<string, object>>(Registered.Count);
            foreach (var pair in Registered) list.Add(new KeyValuePair<string, object>(pair.Key, pair.Value.api));
            return list;
        }
    }

    public static void QueueEvent(string name, IDictionary<string, object?>? payload) => PendingEvents.Enqueue((name, payload));

    public static bool TryDequeueEvent(out (string name, IDictionary<string, object?>? payload) item) => PendingEvents.TryDequeue(out item);
}
