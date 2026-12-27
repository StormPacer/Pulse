using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Pulse.Net;
using Pulse.Scripting;
using Pulse.Services;
using SiraUtil.Logging;
using Zenject;

namespace Pulse.Store;

internal sealed class StoreService : IInitializable, IDisposable
{
    private const long MaxDownloadBytes = 4L * 1024 * 1024;
    private const long MaxExtractedBytes = 12L * 1024 * 1024;
    private const int MaxFiles = 400;
    private static readonly Regex IdPattern = new("^[A-Za-z][A-Za-z0-9._-]{0,63}$");
    private static readonly Regex Blocked = new(@"\.(dll|exe|bat|cmd|ps1|sh|com|scr|msi|vbs|jar|so|dylib)$", RegexOptions.IgnoreCase);

    private sealed class Installed
    {
        public string Version = "";
        public string Kind = "mod";
        public string Sha256 = "";
        public long InstalledAt;
    }

    private sealed class State
    {
        public string InstallId = "";
        public Dictionary<string, Installed> Installed = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly ApiRegistry _apis;
    private readonly ThreadDispatcher _dispatcher;
    private readonly ScriptManager _scripts;
    private readonly PluginConfig _config;
    private readonly SiraLog _log;
    private readonly HttpClient _client;
    private readonly SemaphoreSlim _busy = new(1, 1);
    private readonly List<(ScriptMod mod, JsValue fn)> _listeners = new();
    private State _state = new();

    public StoreService(ApiRegistry apis, ThreadDispatcher dispatcher, ScriptManager scripts, PluginConfig config, SiraLog log)
    {
        _apis = apis;
        _dispatcher = dispatcher;
        _scripts = scripts;
        _config = config;
        _log = log;
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        _client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd($"Pulse/{Plugin.VersionString}");
    }

    private static string StatePath => Path.Combine(Plugin.DataDir, "store.json");
    private static string TempDir => Path.Combine(Plugin.DataDir, ".store-tmp");

    public static string GameVersion => IPA.Utilities.UnityGame.GameVersion.ToString().Split('_')[0];

    public string BaseUrl => (string.IsNullOrWhiteSpace(_config.StoreUrl) ? "https://pulsebs.pages.dev" : _config.StoreUrl.Trim()).TrimEnd('/');

    public void Initialize()
    {
        LoadState();
        try
        {
            if (Directory.Exists(TempDir)) Directory.Delete(TempDir, true);
        }
        catch (Exception e)
        {
            _log.Warn($"Couldn't clean up {TempDir}: {e.Message}");
        }
        _apis.RegisterPerMod("store", mod => mod.Definition.Builtin ? Build(mod) : JsValue.Undefined);
        _scripts.EntriesChanged += Notify;
    }

    public void Dispose()
    {
        _scripts.EntriesChanged -= Notify;
        _client.Dispose();
    }

    private void LoadState()
    {
        try
        {
            if (File.Exists(StatePath)) _state = JsonConvert.DeserializeObject<State>(File.ReadAllText(StatePath)) ?? new State();
        }
        catch (Exception e)
        {
            _log.Warn($"Couldn't read {StatePath}: {e.Message}");
            _state = new State();
        }
        _state.Installed = new Dictionary<string, Installed>(_state.Installed ?? new(), StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(_state.InstallId))
        {
            _state.InstallId = Guid.NewGuid().ToString("N");
            SaveState();
        }
    }

    private void SaveState()
    {
        try
        {
            File.WriteAllText(StatePath, JsonConvert.SerializeObject(_state, Formatting.Indented));
        }
        catch (Exception e)
        {
            _log.Warn($"Couldn't save {StatePath}: {e.Message}");
        }
    }

    private static string TargetOf(string id, string kind) =>
        kind == "script" ? Path.Combine(ModCatalog.ScriptsDir, id + ".js") : Path.Combine(ModCatalog.ModsDir, id);

    private void Notify()
    {
        foreach (var (mod, fn) in _listeners.ToArray())
        {
            if (!mod.IsAlive) continue;
            mod.TryCall(fn, JsValue.Undefined, Array.Empty<JsValue>(), "pulse.store.onChange", out _, ScriptErrorPhase.Event);
        }
    }

    private JsValue Build(ScriptMod mod)
    {
        var engine = mod.Engine;
        var bridge = new AsyncBridge(mod, _dispatcher);
        mod.Unloading += m => _listeners.RemoveAll(l => l.mod == m);
        var store = new JsObject(engine);
        store.Set("url", BaseUrl);
        store.Set("installId", _state.InstallId);
        store.Set("pulseVersion", Plugin.VersionString);
        store.Set("gameVersion", GameVersion);
        store.Set("installed", Fn(engine, "installed", _ => InstalledList(engine)));
        store.Set("onChange", Fn(engine, "onChange", args =>
        {
            if (args.Length == 0 || !args[0].IsCallable()) throw new ScriptArgumentException("pulse.store.onChange: expected a function");
            _listeners.Add((mod, args[0]));
            return JsValue.Undefined;
        }));
        store.Set("install", Fn(engine, "install", args =>
        {
            if (args.Length == 0 || args[0] is not ObjectInstance o) throw new ScriptArgumentException("pulse.store.install: expected { id, version, kind, sha256 }");
            var id = Text(o, "id");
            var version = Text(o, "version");
            var kind = Text(o, "kind");
            var sha = Text(o, "sha256").ToLowerInvariant();
            if (!IdPattern.IsMatch(id)) throw new ScriptArgumentException($"pulse.store.install: \"{id}\" isn't a mod id");
            if (kind != "mod" && kind != "script") throw new ScriptArgumentException("pulse.store.install: kind must be \"mod\" or \"script\"");
            if (!Regex.IsMatch(sha, "^[0-9a-f]{64}$")) throw new ScriptArgumentException("pulse.store.install: sha256 is missing");
            var conflict = Conflict(id, kind);
            if (conflict != null) throw new ScriptArgumentException(conflict);
            return bridge.Run(token => InstallAsync(id, version, kind, sha, token), (e, _) =>
            {
                _state.Installed[id] = new Installed { Version = version, Kind = kind, Sha256 = sha, InstalledAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
                SaveState();
                _scripts.Rescan($"installed {id} {version} from the store");
                return JsValue.FromObject(e, new Dictionary<string, object?> { ["id"] = id, ["version"] = version });
            });
        }));
        store.Set("uninstall", Fn(engine, "uninstall", args =>
        {
            var id = args.Length > 0 && args[0].IsString() ? args[0].AsString() : throw new ScriptArgumentException("pulse.store.uninstall: expected a mod id");
            if (!_state.Installed.TryGetValue(id, out var record)) throw new ScriptArgumentException($"{id} wasn't installed from the store, so it can't be removed here");
            var target = TargetOf(id, record.Kind);
            if (record.Kind == "script") { if (File.Exists(target)) File.Delete(target); }
            else if (Directory.Exists(target)) Directory.Delete(target, true);
            _state.Installed.Remove(id);
            SaveState();
            _scripts.Rescan($"uninstalled {id}");
            return true;
        }));
        store.PreventExtensions();
        return store;
    }

    private static string Text(ObjectInstance o, string key)
    {
        var v = o.Get(key);
        return v.IsString() ? v.AsString() : throw new ScriptArgumentException($"pulse.store.install: \"{key}\" must be a string");
    }

    private static ClrFunction Fn(Engine engine, string name, Func<JsValue[], JsValue> body) => new(engine, name, (_, args) => body(args));

    private JsValue InstalledList(Engine engine)
    {
        var stale = _state.Installed.Where(p => !File.Exists(TargetOf(p.Key, p.Value.Kind)) && !Directory.Exists(TargetOf(p.Key, p.Value.Kind))).Select(p => p.Key).ToList();
        foreach (var id in stale) _state.Installed.Remove(id);
        if (stale.Count > 0) SaveState();

        var list = new List<object?>();
        foreach (var entry in _scripts.Entries.Where(e => !e.Builtin))
        {
            var storeId = entry.Kind == ModKind.Script
                ? _state.Installed.FirstOrDefault(p => p.Value.Kind == "script" && string.Equals(Path.GetFullPath(TargetOf(p.Key, "script")), Path.GetFullPath(entry.Key), StringComparison.OrdinalIgnoreCase)).Key
                : _state.Installed.TryGetValue(entry.Id, out var r) && r.Kind == "mod" && string.Equals(Path.GetFullPath(TargetOf(entry.Id, "mod")), Path.GetFullPath(entry.Key), StringComparison.OrdinalIgnoreCase) ? entry.Id : null;
            list.Add(new Dictionary<string, object?>
            {
                ["id"] = storeId ?? entry.Id,
                ["kind"] = entry.Kind == ModKind.Script ? "script" : "mod",
                ["version"] = storeId != null ? _state.Installed[storeId].Version : entry.Definition?.Version,
                ["name"] = entry.Definition?.Name ?? entry.Id,
                ["status"] = entry.Status.ToString(),
                ["fromStore"] = storeId != null,
                ["requires"] = entry.Requires.ToDictionary(id => id, id => (object?) (entry.Ranges.TryGetValue(id, out var range) ? range : "*")),
            });
        }
        return JsValue.FromObject(engine, list.ToArray());
    }

    private string? Conflict(string id, string kind)
    {
        var target = Path.GetFullPath(TargetOf(id, kind));
        var ours = _state.Installed.TryGetValue(id, out var record) && record.Kind == kind;
        if (kind == "mod")
        {
            var other = _scripts.Entries.FirstOrDefault(e => !e.Builtin && e.Kind == ModKind.Mod && string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(Path.GetFullPath(e.Key), target, StringComparison.OrdinalIgnoreCase));
            if (other != null) return $"A mod with the id {id} is already installed in mods/{Path.GetFileName(other.Key)}. Remove it first.";
            if (Directory.Exists(target) && !ours) return $"The folder mods/{id} already holds a mod that wasn't installed from the store. Remove it first.";
        }
        else if (File.Exists(target) && !ours) return $"scripts/{id}.js already exists and wasn't installed from the store. Remove it first.";
        return null;
    }

    private async Task<bool> InstallAsync(string id, string version, string kind, string sha, CancellationToken token)
    {
        await _busy.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var url = $"{BaseUrl}/api/mods/{Uri.EscapeDataString(id)}/download?version={Uri.EscapeDataString(version)}&installId={_state.InstallId}";
            using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                string? message = null;
                try { message = (string?) JObject.Parse(body)["error"]; } catch (JsonException) { }
                throw new Exception(message ?? $"the store answered {(int) response.StatusCode}");
            }
            var bytes = await ReadLimited(response, token).ConfigureAwait(false);
            using (var sha256 = SHA256.Create())
            {
                var actual = string.Concat(sha256.ComputeHash(bytes).Select(b => b.ToString("x2")));
                if (actual != sha) throw new Exception("the download doesn't match the release you confirmed, so it wasn't installed");
            }
            Directory.CreateDirectory(TempDir);
            if (kind == "script") InstallScript(id, bytes);
            else InstallMod(id, version, bytes);
            _log.Info($"Installed {id} {version} from {BaseUrl}.");
            return true;
        }
        finally
        {
            _busy.Release();
        }
    }

    private static async Task<byte[]> ReadLimited(HttpResponseMessage response, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength > MaxDownloadBytes) throw new Exception("the download is too large");
        using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
        {
            memory.Write(buffer, 0, read);
            if (memory.Length > MaxDownloadBytes) throw new Exception("the download is too large");
        }
        return memory.ToArray();
    }

    private static void InstallScript(string id, byte[] bytes)
    {
        try
        {
            new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new Exception("the script isn't UTF-8 text");
        }
        var target = TargetOf(id, "script");
        var temp = Path.Combine(TempDir, Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllBytes(temp, bytes);
        if (File.Exists(target)) File.Delete(target);
        File.Move(temp, target);
    }

    private static void InstallMod(string id, string version, byte[] bytes)
    {
        var staging = Path.Combine(TempDir, Guid.NewGuid().ToString("N"));
        var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        try
        {
            using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
            {
                var files = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
                if (files.Count == 0) throw new Exception("the mod's zip is empty");
                if (files.Count > MaxFiles) throw new Exception($"the mod has more than {MaxFiles} files");
                if (files.Sum(e => e.Length) > MaxExtractedBytes) throw new Exception("the mod unpacks to too much data");
                long written = 0;
                foreach (var entry in files)
                {
                    var name = entry.FullName.Replace('\\', '/');
                    if (name.StartsWith("/", StringComparison.Ordinal) || name.Contains(':') || name.Split('/').Any(s => s == ".." || s == "." || s.Length == 0))
                        throw new Exception($"the mod has an unsafe path: {name}");
                    if (Blocked.IsMatch(name)) throw new Exception($"the mod contains a program or native library: {name}");
                    var path = Path.GetFullPath(Path.Combine(staging, name));
                    if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception($"the mod has an unsafe path: {name}");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var input = entry.Open();
                    using var output = File.Create(path);
                    var buffer = new byte[81920];
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        written += read;
                        if (written > MaxExtractedBytes) throw new Exception("the mod unpacks to too much data");
                        output.Write(buffer, 0, read);
                    }
                }
            }

            var manifestPath = Path.Combine(staging, "mod.json");
            if (!File.Exists(manifestPath)) throw new Exception("the download has no mod.json");
            var manifest = JObject.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
            if ((string?) manifest["id"] != id) throw new Exception($"the download is a different mod ({(string?) manifest["id"]})");
            if ((string?) manifest["version"] != version) throw new Exception($"the download is version {(string?) manifest["version"]}, not {version}");

            var target = TargetOf(id, "mod");
            var old = Path.Combine(TempDir, Guid.NewGuid().ToString("N") + "-old");
            var hadOld = Directory.Exists(target);
            if (hadOld) Directory.Move(target, old);
            try
            {
                Directory.Move(staging, target);
            }
            catch
            {
                if (hadOld && !Directory.Exists(target)) Directory.Move(old, target);
                throw;
            }
            if (hadOld)
            {
                try { Directory.Delete(old, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                try { Directory.Delete(staging, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
