using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Pulse.Scripting;
using Pulse.Services;
using Jint;
using Jint.Native;
using Jint.Native.Json;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;
using Zenject;

namespace Pulse.Net;

internal sealed class NetManager : IInitializable, IDisposable
{
    public const string NetworkPermission = "network";
    public const string SongsPermission = "songs";

    public const int DefaultMaxTextBytes = 10 * 1024 * 1024;
    public const int MaxTextBytesLimit = 512 * 1024 * 1024;
    public const long MaxZipBytes = 200L * 1024 * 1024;
    public const long MaxExtractedBytes = 600L * 1024 * 1024;
    public const int MaxZipEntries = 2000;
    public const int MaxConcurrentPerMod = 4;
    public const int DefaultTimeoutMs = 30_000;

    private readonly ApiRegistry _apis;
    private readonly ThreadDispatcher _dispatcher;
    private readonly HttpClient _client;

    public NetManager(ApiRegistry apis, ThreadDispatcher dispatcher)
    {
        _apis = apis;
        _dispatcher = dispatcher;
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        _client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public void Initialize()
    {
        _apis.RegisterPerMod("http", mod => new Api(this, mod).BuildHttp());
        _apis.RegisterPerMod("songs", mod => new Api(this, mod).BuildSongs());
    }

    public void Dispose() => _client.Dispose();

    public static string CustomLevelsDir => CustomLevelPathHelper.customLevelsDirectoryPath;

    private sealed class Api
    {
        private readonly NetManager _net;
        private readonly ScriptMod _mod;
        private readonly Engine _engine;
        private readonly AsyncBridge _async;

        public Api(NetManager net, ScriptMod mod)
        {
            _net = net;
            _mod = mod;
            _engine = mod.Engine;
            _async = Bridges.TryGetValue(mod, out var bridge) ? bridge : Bridges[mod] = new AsyncBridge(mod, net._dispatcher);
            mod.Unloading += m => Bridges.Remove(m);
        }

        private static readonly Dictionary<ScriptMod, AsyncBridge> Bridges = new();

        public JsValue BuildHttp()
        {
            var http = new JsObject(_engine);
            http.Set("allowed", _mod.Definition.HasPermission(NetworkPermission));
            http.Set("request", Fn("request", args =>
            {
                if (args.Length == 0 || args[0] is not ObjectInstance options || options.IsCallable())
                    throw new ScriptArgumentException("pulse.http.request: expected { url, method?, headers?, body?, json?, timeoutMs?, maxBytes? }");
                return Request("pulse.http.request", options.Get("url"), options, null, options.Get("body"));
            }, 1));
            http.Set("get", Fn("get", args => Request("pulse.http.get", Arg(args, 0), args.Length > 1 ? args[1] as ObjectInstance : null, "GET", JsValue.Undefined), 2));
            http.Set("post", Fn("post", args => Request("pulse.http.post", Arg(args, 0), args.Length > 2 ? args[2] as ObjectInstance : null, "POST", Arg(args, 1)), 3));
            return http;
        }

        private static JsValue Arg(JsValue[] args, int i) => args.Length > i ? args[i] : JsValue.Undefined;

        private static string? OptionalString(ObjectInstance? options, string key)
        {
            var value = options?.Get(key) ?? JsValue.Undefined;
            return value.IsUndefined() || value.IsNull() ? null : TypeConverter.ToString(value);
        }

        private JsValue Request(string method, JsValue urlValue, ObjectInstance? options, string? httpMethod, JsValue body)
        {
            Require(NetworkPermission, method);
            var url = Url(urlValue, method);
            httpMethod ??= options?.Get("method") is { } m && m.IsString() ? m.AsString().ToUpperInvariant() : "GET";
            if (!System.Text.RegularExpressions.Regex.IsMatch(httpMethod, "^[A-Z]{1,16}$"))
                throw new ScriptArgumentException($"{method}: \"{httpMethod}\" isn't an HTTP method");
            var headers = Headers(options, method);
            var timeout = TimeoutMs(options, method);
            var maxBytes = MaxBytes(options, method);
            var parseJson = options != null && TypeConverter.ToBoolean(options.Get("json"));
            var content = Body(body, headers, method);
            CheckConcurrency(method);
            return _async.Run(token => _net.Send(_mod, url, httpMethod, headers, content, timeout, maxBytes, token),
                (engine, r) => Response(engine, r, parseJson));
        }

        private (byte[] data, string type)? Body(JsValue body, Dictionary<string, string> headers, string method)
        {
            if (body.IsUndefined() || body.IsNull()) return null;
            string text, type;
            if (body.IsString())
            {
                text = body.AsString();
                type = "text/plain; charset=utf-8";
            }
            else
            {
                var json = new JsonSerializer(_engine).Serialize(body, JsValue.Undefined, JsValue.Undefined);
                if (json.IsUndefined()) throw new ScriptArgumentException($"{method}: the body can't be turned into JSON");
                text = json.AsString();
                type = "application/json; charset=utf-8";
            }
            if (headers.TryGetValue("Content-Type", out var given))
            {
                type = given;
                headers.Remove("Content-Type");
            }
            return (System.Text.Encoding.UTF8.GetBytes(text), type);
        }

        private static int MaxBytes(ObjectInstance? options, string method)
        {
            var value = options?.Get("maxBytes") ?? JsValue.Undefined;
            if (value.IsUndefined()) return DefaultMaxTextBytes;
            if (!value.IsNumber() || value.AsNumber() < 1 || value.AsNumber() > MaxTextBytesLimit)
                throw new ScriptArgumentException($"{method}: \"maxBytes\" must be between 1 and {MaxTextBytesLimit}");
            return (int) value.AsNumber();
        }

        public JsValue BuildSongs()
        {
            var songs = new JsObject(_engine);
            songs.Set("allowed", _mod.Definition.HasPermission(SongsPermission));
            songs.DefineOwnProperty("directory", new Jint.Runtime.Descriptors.GetSetPropertyDescriptor(
                Fn("directory", _ => CustomLevelsDir, 0), JsValue.Undefined, enumerable: true, configurable: false));
            songs.Set("isInstalled", Fn("isInstalled", args =>
                Directory.Exists(Path.Combine(CustomLevelsDir, Folder(args, 0, "pulse.songs.isInstalled"))), 1));
            songs.Set("install", Fn("install", args =>
            {
                Require(SongsPermission, "pulse.songs.install");
                Require(NetworkPermission, "pulse.songs.install");
                var url = Url(Arg(args, 0), "pulse.songs.install");
                var options = args.Length > 1 ? args[1] as ObjectInstance : null;
                if (options == null) throw new ScriptArgumentException("pulse.songs.install: expected options with a \"folder\" name");
                var folder = SanitizeFolder(TypeConverter.ToString(options.Get("folder")), "pulse.songs.install");
                var timeout = TimeoutMs(options, "pulse.songs.install", 120_000);
                CheckConcurrency("pulse.songs.install");
                return _async.Run(token => _net.InstallZip(_mod, url, folder, timeout, token), (engine, r) => ScriptHost.ToJs(engine, r));
            }, 2));
            songs.Set("uninstall", Fn("uninstall", args =>
            {
                Require(SongsPermission, "pulse.songs.uninstall");
                var folder = Folder(args, 0, "pulse.songs.uninstall");
                var path = Path.Combine(CustomLevelsDir, folder);
                if (!Directory.Exists(path)) return false;
                if (!File.Exists(Path.Combine(path, "info.dat")) && !File.Exists(Path.Combine(path, "Info.dat")))
                    throw new ScriptArgumentException($"pulse.songs.uninstall: \"{folder}\" doesn't look like a map folder (no info.dat)");
                Directory.Delete(path, recursive: true);
                return true;
            }, 1));
            songs.Set("select", Fn("select", args =>
            {
                var id = Arg(args, 0);
                if (!id.IsString() || id.AsString().Length == 0) throw new ScriptArgumentException("pulse.songs.select: expected a level id like \"custom_level_<HASH>\"");
                var options = args.Length > 1 ? args[1] as ObjectInstance : null;
                var back = options?.Get("returnHere");
                if (back != null && !back.IsUndefined() && !back.IsBoolean()) throw new ScriptArgumentException("pulse.songs.select: \"returnHere\" must be true or false");
                return Game.LevelSelector.Select(id.AsString(), OptionalString(options, "difficulty"), OptionalString(options, "characteristic"), back == null || !back.IsBoolean() || back.AsBoolean());
            }, 2));
            return songs;
        }

        private void CheckConcurrency(string method)
        {
            if (_async.Pending >= MaxConcurrentPerMod)
                throw new ScriptArgumentException($"{method}: {MaxConcurrentPerMod} requests are already running for this mod; wait for one to finish");
        }

        private void Require(string permission, string method)
        {
            if (!_mod.Definition.HasPermission(permission))
                throw new ScriptArgumentException(_mod.Definition.Kind == ModKind.Mod
                    ? $"{method}: this mod needs \"{permission}\" in the \"permissions\" of its mod.json"
                    : $"{method}: only mods (a folder with mod.json and \"permissions\": [\"{permission}\"]) can use this, not loose scripts");
        }

        private static Uri Url(JsValue value, string method)
        {
            if (!value.IsString()) throw new ScriptArgumentException($"{method}: expected a URL string");
            if (!Uri.TryCreate(value.AsString(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                throw new ScriptArgumentException($"{method}: expected an http:// or https:// URL, got \"{value.AsString()}\"");
            return uri;
        }

        private static Dictionary<string, string> Headers(ObjectInstance? options, string method)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (options?.Get("headers") is not ObjectInstance headers) return result;
            foreach (var key in headers.GetOwnPropertyKeys(Jint.Runtime.Types.String))
            {
                var name = key.AsString();
                result[name] = TypeConverter.ToString(headers.Get(name));
            }
            return result;
        }

        private static int TimeoutMs(ObjectInstance? options, string method, int fallback = DefaultTimeoutMs)
        {
            var value = options?.Get("timeoutMs") ?? JsValue.Undefined;
            if (value.IsUndefined()) return fallback;
            if (!value.IsNumber() || value.AsNumber() < 1000 || value.AsNumber() > 600_000)
                throw new ScriptArgumentException($"{method}: \"timeoutMs\" must be between 1000 and 600000");
            return (int) value.AsNumber();
        }

        private static string Folder(JsValue[] args, int index, string method)
        {
            if (args.Length <= index || !args[index].IsString()) throw new ScriptArgumentException($"{method}: expected a folder name");
            return SanitizeFolder(args[index].AsString(), method);
        }

        private JsValue Response(Engine engine, TextResponse r, bool parseJson)
        {
            var obj = new JsObject(engine);
            obj.Set("ok", r.Status is >= 200 and < 300);
            obj.Set("status", r.Status);
            obj.Set("url", r.Url);
            var headers = new JsObject(engine);
            foreach (var pair in r.Headers) headers.Set(pair.Key.ToLowerInvariant(), pair.Value);
            obj.Set("headers", headers);
            obj.Set("text", r.Text);
            if (parseJson)
            {
                try
                {
                    obj.Set("json", new JsonParser(engine).Parse(r.Text));
                }
                catch (JavaScriptException e)
                {
                    obj.Set("json", JsValue.Null);
                    obj.Set("jsonError", e.Message);
                }
            }
            return obj;
        }

        private ClrFunction Fn(string name, Func<JsValue[], JsValue> body, int length) => new(_engine, name, (_, args) =>
        {
            try
            {
                return body(args);
            }
            catch (ScriptArgumentException e)
            {
                throw new JavaScriptException(_engine.Intrinsics.Error, e.Message);
            }
        }, length);
    }

    private sealed class TextResponse
    {
        public int Status;
        public string Url = "";
        public string Text = "";
        public Dictionary<string, string> Headers = new();
    }

    private HttpRequestMessage Request(ScriptMod mod, Uri url, string method, IReadOnlyDictionary<string, string>? headers, (byte[] data, string type)? body)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (body is { } b)
        {
            request.Content = new ByteArrayContent(b.data);
            request.Content.Headers.TryAddWithoutValidation("Content-Type", b.type);
        }
        var userAgent = false;
        if (headers != null)
            foreach (var pair in headers)
            {
                if (pair.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) userAgent = true;
                if (request.Headers.TryAddWithoutValidation(pair.Key, pair.Value)) continue;
                if (request.Content != null && request.Content.Headers.TryAddWithoutValidation(pair.Key, pair.Value)) continue;
                throw new ArgumentException($"the header \"{pair.Key}\" can't be sent{(request.Content == null ? " without a body" : "")}");
            }
        if (!userAgent) request.Headers.TryAddWithoutValidation("User-Agent", $"Pulse/{Plugin.VersionString} ({mod.Id})");
        return request;
    }

    private async Task<TextResponse> Send(ScriptMod mod, Uri url, string method, IReadOnlyDictionary<string, string> headers,
        (byte[] data, string type)? body, int timeoutMs, int maxBytes, CancellationToken unload)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(unload);
        cts.CancelAfter(timeoutMs);
        using var request = Request(mod, url, method, headers, body);
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        var bytes = await ReadLimited(response, maxBytes, cts.Token).ConfigureAwait(false);
        var result = new TextResponse
        {
            Status = (int) response.StatusCode,
            Url = response.RequestMessage?.RequestUri?.ToString() ?? url.ToString(),
            Text = System.Text.Encoding.UTF8.GetString(bytes),
        };
        foreach (var h in response.Headers.Concat(response.Content.Headers)) result.Headers[h.Key] = string.Join(", ", h.Value);
        return result;
    }

    private async Task<Dictionary<string, object?>> InstallZip(ScriptMod mod, Uri url, string folder, int timeoutMs, CancellationToken unload)
    {
        var root = Path.GetFullPath(CustomLevelsDir);
        var target = Path.Combine(root, folder);
        var result = new Dictionary<string, object?> { ["folder"] = folder, ["path"] = target, ["alreadyInstalled"] = false, ["renamed"] = false };
        var fallback = AsciiFolder(folder);
        void UseFallback()
        {
            target = Path.Combine(root, fallback!);
            result["folder"] = fallback;
            result["path"] = target;
            result["renamed"] = true;
        }
        if (Directory.Exists(target))
        {
            result["alreadyInstalled"] = true;
            return result;
        }
        if (fallback != null && Directory.Exists(Path.Combine(root, fallback)))
        {
            UseFallback();
            result["alreadyInstalled"] = true;
            return result;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(unload);
        cts.CancelAfter(timeoutMs);
        using var request = Request(mod, url, "GET", null, null);
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new Exception($"download failed: HTTP {(int) response.StatusCode}");
        var bytes = await ReadLimited(response, MaxZipBytes, cts.Token).ConfigureAwait(false);

        Directory.CreateDirectory(root);
        var temp = Path.Combine(root, $".pulse-{Guid.NewGuid():N}");
        try
        {
            Extract(bytes, temp);
            cts.Token.ThrowIfCancellationRequested();
            if (Directory.Exists(target))
            {
                result["alreadyInstalled"] = true;
                return result;
            }
            try
            {
                MoveInto(temp, target);
            }
            catch (IOException e) when (fallback != null)
            {
                Plugin.Log.Info($"Can't create \"{folder}\" here ({e.Message}); using \"{fallback}\" instead.");
                UseFallback();
                if (Directory.Exists(target))
                {
                    result["alreadyInstalled"] = true;
                    return result;
                }
                MoveInto(temp, target);
            }
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
        result["bytes"] = bytes.LongLength;
        return result;
    }

    private static void MoveInto(string temp, string target)
    {
        try
        {
            Directory.Move(temp, target);
            return;
        }
        catch (IOException e) when (!Directory.Exists(target))
        {
            Plugin.Log.Debug($"Renaming the unpacked map to \"{target}\" failed ({e.Message}); moving its files instead.");
        }
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(temp, "*", SearchOption.AllDirectories))
        {
            var relative = file.Substring(temp.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(file, destination);
        }
    }

    private static void Extract(byte[] zipBytes, string dir)
    {
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        if (entries.Count == 0) throw new Exception("the zip is empty");
        if (entries.Count > MaxZipEntries) throw new Exception($"the zip has more than {MaxZipEntries} files");
        if (entries.Sum(e => e.Length) > MaxExtractedBytes) throw new Exception($"the zip unpacks to more than {MaxExtractedBytes / (1024 * 1024)} MB");

        var paths = entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
        var prefix = "";
        if (!paths.Any(p => p.Equals("info.dat", StringComparison.OrdinalIgnoreCase)))
        {
            var top = paths.Select(p => p.Split('/')[0]).Distinct().ToList();
            if (top.Count == 1 && paths.Any(p => p.Equals(top[0] + "/info.dat", StringComparison.OrdinalIgnoreCase))) prefix = top[0] + "/";
            else throw new Exception("the zip has no info.dat, so it isn't a Beat Saber map");
        }

        var rootFull = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(dir);
        long written = 0;
        foreach (var entry in entries)
        {
            var relative = entry.FullName.Replace('\\', '/');
            if (prefix.Length > 0)
            {
                if (!relative.StartsWith(prefix, StringComparison.Ordinal)) continue;
                relative = relative.Substring(prefix.Length);
            }
            var destination = Path.GetFullPath(Path.Combine(dir, relative));
            if (!destination.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(relative) || relative.Contains(".."))
                throw new Exception($"the zip contains an unsafe path: {entry.FullName}");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var input = entry.Open();
            using var output = File.Create(destination);
            var buffer = new byte[81920];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                written += read;
                if (written > MaxExtractedBytes) throw new Exception("the zip unpacks to more than its header says");
                output.Write(buffer, 0, read);
            }
        }
    }

    private static async Task<byte[]> ReadLimited(HttpResponseMessage response, long limit, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength is { } length && length > limit)
            throw new Exception($"the response is too large ({Size(length)}, limit {Size(limit)})");
        using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > limit) throw new Exception($"the response is larger than the limit ({Size(limit)})");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    public static string? AsciiFolder(string folder)
    {
        if (folder.All(c => c < 0x80)) return null;
        var ascii = new string(folder.Where(c => c < 0x80).ToArray());
        ascii = System.Text.RegularExpressions.Regex.Replace(ascii, @"\(\s*\)|\[\s*\]", "");
        ascii = System.Text.RegularExpressions.Regex.Replace(ascii, @"\s+", " ").Trim().TrimEnd('.');
        ascii = System.Text.RegularExpressions.Regex.Replace(ascii, @"\(\s+", "(");
        return ascii.Length == 0 || ascii.StartsWith(".", StringComparison.Ordinal) ? null : ascii;
    }

    private static string Size(long bytes) => bytes < 10 * 1024 ? $"{bytes} bytes" : bytes < 10L * 1024 * 1024 ? $"{bytes / 1024} KB" : $"{bytes / (1024 * 1024)} MB";

    public static string SanitizeFolder(string name, string method)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }).ToHashSet();
        var clean = new string((name ?? "").Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (clean.Length > 120) clean = clean.Substring(0, 120).Trim();
        if (clean.Length == 0 || clean == "." || clean == ".." || clean.StartsWith(".", StringComparison.Ordinal))
            throw new ScriptArgumentException($"{method}: \"{name}\" isn't a usable folder name");
        return clean;
    }
}
