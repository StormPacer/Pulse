using System;
using System.Collections.Generic;
using System.IO;
using Pulse.Scripting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SiraUtil.Logging;
using Zenject;

namespace Pulse.Services;

internal sealed class StorageManager : ITickable, IDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);

    private readonly SiraLog _log;
    private readonly Dictionary<string, Store> _stores = new(StringComparer.OrdinalIgnoreCase);

    public StorageManager(SiraLog log)
    {
        _log = log;
        Directory.CreateDirectory(StorageDir);
    }

    public static string StorageDir => Path.Combine(Plugin.DataDir, "storage");

    public IScriptStorage Get(string ns)
    {
        if (!_stores.TryGetValue(ns, out var store))
        {
            store = new Store(this, Path.Combine(StorageDir, ns + ".json"));
            _stores[ns] = store;
        }
        return store;
    }

    public void Tick()
    {
        var now = DateTime.UtcNow;
        foreach (var store in _stores.Values)
            if (store.Dirty && now - store.DirtySince >= SaveDelay) store.Save();
    }

    public void Dispose()
    {
        foreach (var store in _stores.Values)
            if (store.Dirty) store.Save();
    }

    private sealed class Store : IScriptStorage
    {
        private readonly StorageManager _owner;
        private readonly string _path;
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public Store(StorageManager owner, string path)
        {
            _owner = owner;
            _path = path;
            Load();
        }

        public bool Dirty { get; private set; }
        public DateTime DirtySince { get; private set; }

        public IEnumerable<string> Keys => _values.Keys;

        public bool TryGet(string key, out string json) => _values.TryGetValue(key, out json!);

        public void Set(string key, string json)
        {
            _values[key] = json;
            MarkDirty();
        }

        public bool Remove(string key)
        {
            if (!_values.Remove(key)) return false;
            MarkDirty();
            return true;
        }

        private void MarkDirty()
        {
            if (Dirty) return;
            Dirty = true;
            DirtySince = DateTime.UtcNow;
        }

        private void Load()
        {
            if (!File.Exists(_path)) return;
            try
            {
                var root = JObject.Parse(File.ReadAllText(_path));
                foreach (var property in root.Properties())
                    _values[property.Name] = property.Value.ToString(Formatting.None);
            }
            catch (Exception e)
            {
                var backup = _path + ".broken";
                _owner._log.Error($"Could not read {_path} ({e.Message}); copied it to {backup} and starting empty.");
                try { File.Copy(_path, backup, overwrite: true); } catch (Exception) {  }
            }
        }

        public void Save()
        {
            Dirty = false;
            try
            {
                var root = new JObject();
                foreach (var pair in _values) root[pair.Key] = JToken.Parse(pair.Value);
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, root.ToString(Formatting.Indented));
                if (File.Exists(_path)) File.Delete(_path);
                File.Move(tmp, _path);
            }
            catch (Exception e)
            {
                _owner._log.Error($"Could not save {_path}: {e.Message}");
            }
        }
    }
}
