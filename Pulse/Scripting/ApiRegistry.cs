using System;
using System.Collections.Generic;

namespace Pulse.Scripting;

internal sealed class ApiRegistry
{
    public static readonly IReadOnlyCollection<string> ReservedNames = new[] { "events", "config", "mods" };

    private readonly Dictionary<string, object> _apis = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<ScriptMod, object>> _perMod = new(StringComparer.Ordinal);

    public IEnumerable<KeyValuePair<string, object>> Apis => _apis;
    public IEnumerable<KeyValuePair<string, Func<ScriptMod, object>>> PerModApis => _perMod;

    public void RegisterPerMod(string name, Func<ScriptMod, object> factory)
    {
        if (factory == null) throw new ArgumentNullException(nameof(factory));
        CheckName(name);
        _perMod[name] = factory;
    }

    public void Register(string name, object api)
    {
        if (api == null) throw new ArgumentNullException(nameof(api));
        CheckName(name);
        _apis[name] = api;
    }

    public bool Unregister(string name) => _apis.Remove(name) | _perMod.Remove(name);

    private void CheckName(string name)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("API name must not be empty.", nameof(name));
        foreach (var reserved in ReservedNames)
            if (reserved == name) throw new ArgumentException($"'pulse.{name}' is reserved.", nameof(name));
        if (_apis.ContainsKey(name) || _perMod.ContainsKey(name))
            throw new InvalidOperationException($"An API named '{name}' is already registered.");
    }
}
