using System.Collections.Concurrent;
using System.Collections.Generic;
using Pulse.Scripting;

namespace Pulse.Integrations.SongCore;

public sealed class SongCoreApi
{
    internal SongCoreApi()
    {
    }

    public bool AreSongsLoaded() => global::SongCore.Loader.AreSongsLoaded;

    public bool IsLoading() => global::SongCore.Loader.AreSongsLoading;

    public float GetLoadingProgress() => global::SongCore.Loader.LoadingProgress;

    public int GetCustomLevelCount() => global::SongCore.Loader.CustomLevels.Count;

    public bool Refresh(bool full = false)
    {
        var loader = global::SongCore.Loader.Instance;
        if (loader == null || global::SongCore.Loader.AreSongsLoading) return false;
        loader.RefreshSongs(full);
        return true;
    }

    public bool IsCustomLevel(object? levelId) => global::SongCore.Loader.GetLevelById(Id(levelId)) != null;

    public IDictionary<string, object?>? GetLevel(object? levelId) => Describe(global::SongCore.Loader.GetLevelById(Id(levelId)));

    public IDictionary<string, object?>? GetLevelByHash(object? hash) => Describe(global::SongCore.Loader.GetLevelByHash(Id(hash)));

    internal void Start() => global::SongCore.Loader.SongsLoadedEvent += OnSongsLoaded;
    internal void Stop() => global::SongCore.Loader.SongsLoadedEvent -= OnSongsLoaded;

    private static void OnSongsLoaded(global::SongCore.Loader loader, ConcurrentDictionary<string, BeatmapLevel> levels) =>
        ModApis.QueueEvent("SongCore.songsLoaded", new Dictionary<string, object?> { ["count"] = levels.Count });

    private static string Id(object? value) =>
        value as string is { Length: > 0 } s ? s : throw new ScriptArgumentException("expected a level id / hash string");

    private static IDictionary<string, object?>? Describe(BeatmapLevel? level) => level == null
        ? null
        : new Dictionary<string, object?>
        {
            ["levelId"] = level.levelID,
            ["name"] = level.songName,
            ["subName"] = level.songSubName,
            ["author"] = level.songAuthorName,
            ["mappers"] = level.allMappers ?? new string[0],
            ["bpm"] = level.beatsPerMinute,
            ["duration"] = level.songDuration,
        };
}
