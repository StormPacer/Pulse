using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Pulse.Scripting;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Pulse.UI;

internal static class ImageLoader
{
    private const long CacheLimitBytes = 48L * 1024 * 1024;
    private const int MaxImageBytes = 20 * 1024 * 1024;

    private static readonly HttpClient Client = CreateClient();
    private static readonly Dictionary<string, LinkedListNode<(string url, byte[] data)>> Cache = new();
    private static readonly LinkedList<(string url, byte[] data)> Lru = new();
    private static readonly Dictionary<string, Task<byte[]>> InFlight = new();
    private static readonly Dictionary<string, Sprite> GameSprites = new();
    private static long _cacheBytes;

    private static HttpClient CreateClient()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"Pulse/{Plugin.VersionString}");
        return client;
    }

    public static void Set(Image image, string? source, ScriptMod mod, Action? loaded = null)
    {
        var owner = image.GetComponent<OwnedSprite>() ?? image.gameObject.AddComponent<OwnedSprite>();
        owner.Loaded = loaded;
        var generation = ++owner.Generation;

        if (string.IsNullOrEmpty(source))
        {
            owner.Assign(image, null, null);
            return;
        }
        try
        {
            if (source![0] == '#')
            {
                var sprite = FindGameSprite(source.Substring(1));
                if (sprite == null) throw new Exception($"the game has no sprite named \"{source.Substring(1)}\"");
                owner.Assign(image, sprite, null);
            }
            else if (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (TryCached(source, out var cached)) Apply(image, owner, generation, cached, source, mod);
                else LoadUrl(image, owner, generation, source, mod);
            }
            else
            {
                var path = mod.ResolveFile(source, "setImage");
                Apply(image, owner, generation, File.ReadAllBytes(path), source, mod);
            }
        }
        catch (Exception e)
        {
            Warn(mod, source!, e);
        }
    }

    private static async void LoadUrl(Image image, OwnedSprite owner, int generation, string url, ScriptMod mod)
    {
        byte[] data;
        try
        {
            data = await Fetch(url);
        }
        catch (Exception e)
        {
            if (image != null && owner != null && owner.Generation == generation) Warn(mod, url, e);
            return;
        }
        Apply(image, owner, generation, data, url, mod);
    }

    private static Task<byte[]> Fetch(string url)
    {
        if (InFlight.TryGetValue(url, out var running)) return running;
        var task = Download(url);
        if (!task.IsCompleted) InFlight[url] = task;
        return task;
    }

    private static async Task<byte[]> Download(string url)
    {
        byte[] data;
        try
        {
            data = await Task.Run(async () =>
        {
            using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new Exception($"HTTP {(int) response.StatusCode}");
            if (response.Content.Headers.ContentLength > MaxImageBytes) throw new Exception("the image is larger than 20 MB");
            var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (bytes.Length > MaxImageBytes) throw new Exception("the image is larger than 20 MB");
            return bytes;
        });
        }
        finally
        {
            InFlight.Remove(url);
        }
        Remember(url, data);
        return data;
    }

    private static void Apply(Image image, OwnedSprite owner, int generation, byte[] data, string source, ScriptMod mod)
    {
        if (image == null || owner == null || owner.Generation != generation) return;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        if (!texture.LoadImage(data, markNonReadable: true))
        {
            Object.Destroy(texture);
            Warn(mod, source, new Exception("not a PNG or JPG image"));
            return;
        }
        var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
        owner.Assign(image, sprite, texture);
    }

    private static Sprite? FindGameSprite(string name)
    {
        if (GameSprites.TryGetValue(name, out var cached) && cached != null) return cached;
        var sprite = Resources.FindObjectsOfTypeAll<Sprite>().FirstOrDefault(s => s != null && s.name == name);
        if (sprite != null) GameSprites[name] = sprite;
        return sprite;
    }

    private static bool TryCached(string url, out byte[] data)
    {
        if (Cache.TryGetValue(url, out var node))
        {
            Lru.Remove(node);
            Lru.AddFirst(node);
            data = node.Value.data;
            return true;
        }
        data = Array.Empty<byte>();
        return false;
    }

    private static void Remember(string url, byte[] data)
    {
        if (Cache.ContainsKey(url) || data.Length > CacheLimitBytes / 4) return;
        Cache[url] = Lru.AddFirst((url, data));
        _cacheBytes += data.Length;
        while (_cacheBytes > CacheLimitBytes && Lru.Last != null)
        {
            var last = Lru.Last.Value;
            Lru.RemoveLast();
            Cache.Remove(last.url);
            _cacheBytes -= last.data.Length;
        }
    }

    private static void Warn(ScriptMod mod, string source, Exception e) =>
        Plugin.Log.Warn($"[{mod.Id}] setImage(\"{(source.Length > 120 ? source.Substring(0, 120) + "…" : source)}\") failed: {(e.InnerException ?? e).Message}");
}
