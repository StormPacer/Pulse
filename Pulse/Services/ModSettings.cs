using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using SiraUtil.Logging;

namespace Pulse.Services;

internal sealed class ModSettings
{
    private readonly SiraLog _log;
    private readonly HashSet<string> _disabled = new(StringComparer.Ordinal);

    public ModSettings(SiraLog log)
    {
        _log = log;
        Load();
    }

    public static string FilePath => Path.Combine(Plugin.DataDir, "mods.json");

    public ISet<string> Disabled => _disabled;

    public bool IsEnabled(string id) => !_disabled.Contains(id);

    public bool SetEnabled(string id, bool enabled)
    {
        var changed = enabled ? _disabled.Remove(id) : _disabled.Add(id);
        if (changed) Save();
        return changed;
    }

    private void Load()
    {
        if (!File.Exists(FilePath)) return;
        try
        {
            var root = JObject.Parse(File.ReadAllText(FilePath));
            if (root["disabled"] is JArray list)
                foreach (var item in list)
                    if (item.Type == JTokenType.String) _disabled.Add((string) item!);
        }
        catch (Exception e)
        {
            _log.Error($"Could not read {FilePath}: {e.Message}. All mods are enabled until it's fixed.");
        }
    }

    private void Save()
    {
        try
        {
            var list = new JArray();
            foreach (var id in _disabled) list.Add(id);
            File.WriteAllText(FilePath, new JObject { ["disabled"] = list }.ToString());
        }
        catch (Exception e)
        {
            _log.Error($"Could not save {FilePath}: {e.Message}");
        }
    }
}
