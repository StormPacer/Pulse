using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Pulse.Scripting;
using Newtonsoft.Json.Linq;
using HiveVersion = Hive.Versioning.Version;
using HiveRange = Hive.Versioning.VersionRange;

namespace Pulse.Services;

internal static class ModCatalog
{
    private static readonly Regex IdPattern = new("^[A-Za-z][A-Za-z0-9._-]{0,63}$", RegexOptions.Compiled);
    private static readonly HashSet<string> ReservedIds = new(StringComparer.OrdinalIgnoreCase) { "scripts", "pulse", "pulse-store", "pulse-manager" };

    public static readonly IReadOnlyCollection<string> KnownPermissions = new[] { "patch", "network", "songs" };

    public static string ModsDir => Path.Combine(Plugin.DataDir, "mods");
    public static string BuiltinDir => Path.Combine(Plugin.DataDir, "builtin");
    public static string ScriptsDir => Path.Combine(Plugin.DataDir, "scripts");

    public static string DisableKey(ModEntry entry) => entry.Kind == ModKind.Script ? "scripts/" + entry.Id : entry.Id;

    public static List<ModEntry> Discover(ISet<string> disabled, IModEnvironment environment)
    {
        var mods = DiscoverMods(environment);
        foreach (var mod in mods)
            if (mod.Status == ModStatus.Ready && !mod.Builtin && disabled.Contains(mod.Id))
            {
                mod.Status = ModStatus.Disabled;
                mod.Message = "disabled";
            }
        ResolveDependencies(mods);
        var ordered = Order(mods);
        foreach (var script in DiscoverScripts())
        {
            if (disabled.Contains(DisableKey(script)))
            {
                script.Status = ModStatus.Disabled;
                script.Message = "disabled";
            }
            ordered.Add(script);
        }
        return ordered;
    }

    private static List<ModEntry> DiscoverMods(IModEnvironment environment)
    {
        var result = new List<ModEntry>();
        var byId = new Dictionary<string, ModEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var (folder, builtin) in ModFolders())
        {
            var manifestPath = Path.Combine(folder, "mod.json");
            if (!File.Exists(manifestPath)) continue;
            var entry = ParseManifest(folder, manifestPath, environment, builtin);
            entry.Signature = FolderSignature(folder);

            if (entry.Status != ModStatus.Invalid)
            {
                if (byId.TryGetValue(entry.Id, out var other))
                {
                    entry.Status = ModStatus.DuplicateId;
                    entry.Message = $"id '{entry.Id}' is already used by {Path.GetFileName(other.Key)}";
                }
                else byId[entry.Id] = entry;
            }
            result.Add(entry);
        }
        return result;
    }

    private static IEnumerable<(string folder, bool builtin)> ModFolders()
    {
        if (Directory.Exists(BuiltinDir))
            foreach (var folder in Directory.GetDirectories(BuiltinDir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                yield return (folder, true);
        if (Directory.Exists(ModsDir))
            foreach (var folder in Directory.GetDirectories(ModsDir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                yield return (folder, false);
    }

    private static ModEntry ParseManifest(string folder, string manifestPath, IModEnvironment environment, bool builtin)
    {
        var folderName = Path.GetFileName(folder);
        JObject json;
        try
        {
            json = JObject.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
        }
        catch (Exception e)
        {
            return Invalid(folder, folderName, $"mod.json is not valid JSON: {e.Message}");
        }

        var id = (string?) json["id"];
        if (id == null || !IdPattern.IsMatch(id))
            return Invalid(folder, folderName, "mod.json needs an \"id\": letters, digits, '.', '_' or '-', starting with a letter (max 64)");
        if (!builtin && ReservedIds.Contains(id)) return Invalid(folder, id, $"the id '{id}' is reserved");

        var version = (string?) json["version"];
        if (version == null || !HiveVersion.TryParse(version, out _))
            return Invalid(folder, id, "mod.json needs a \"version\" like \"1.0.0\"");

        var main = ((string?) json["main"] ?? "main.js").Replace('\\', '/').TrimStart('/');
        var mainPath = Path.GetFullPath(Path.Combine(folder, main));
        if (!mainPath.StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase) || !File.Exists(mainPath))
            return Invalid(folder, id, $"main file \"{main}\" not found");

        var definition = new ModDefinition(ModKind.Mod, id, folder, main, id)
        {
            Name = (string?) json["name"] ?? id,
            Version = version,
            Author = (string?) json["author"],
            Description = (string?) json["description"],
            Builtin = builtin,
        };
        var entry = new ModEntry(folder, ModKind.Mod, id) { Definition = definition, Builtin = builtin };

        if (json["permissions"] is { } permissions)
        {
            if (permissions is not JArray list || list.Any(p => p.Type != JTokenType.String))
                return Invalid(folder, id, "\"permissions\" must be a list of strings, e.g. [\"patch\"]");
            foreach (var p in list.Select(p => (string) p!))
            {
                if (!KnownPermissions.Contains(p))
                    return Invalid(folder, id, $"unknown permission \"{p}\" (known: {string.Join(", ", KnownPermissions)})");
                definition.Permissions.Add(p);
            }
        }

        if (json["pulse"] is JValue { Type: JTokenType.String } pulseRange &&
            !CheckRange("Pulse", Plugin.VersionString, (string) pulseRange!, entry)) return entry;

        if (json["plugins"] is JObject plugins)
        {
            foreach (var property in plugins.Properties())
            {
                var installed = environment.GetPluginVersion(property.Name);
                if (installed == null)
                {
                    entry.Status = ModStatus.MissingDependency;
                    entry.Message = $"needs the plugin {property.Name}, which isn't installed or enabled";
                    return entry;
                }
                if (!CheckRange($"plugin {property.Name}", installed, (string?) property.Value ?? "*", entry)) return entry;
            }
        }

        if (!ReadDependencies(json["dependencies"], entry, entry.Requires, "dependencies")) return entry;
        var optional = new List<string>();
        if (!ReadDependencies(json["optionalDependencies"], entry, optional, "optionalDependencies")) return entry;
        foreach (var dep in entry.Requires) definition.AllowedImports.Add(dep);
        foreach (var dep in optional) definition.AllowedImports.Add(dep);
        entry.Ranges = Ranges(json);
        return entry;
    }

    private static Dictionary<string, string> Ranges(JObject json)
    {
        var ranges = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in new[] { "dependencies", "optionalDependencies" })
            if (json[key] is JObject deps)
                foreach (var p in deps.Properties())
                    ranges[p.Name] = (string?) p.Value ?? "*";
        return ranges;
    }

    private static bool ReadDependencies(JToken? token, ModEntry entry, List<string> into, string field)
    {
        if (token == null) return true;
        if (token is not JObject deps)
        {
            entry.Status = ModStatus.Invalid;
            entry.Message = $"\"{field}\" must be an object like {{ \"OtherMod\": \"^1.0.0\" }}";
            return false;
        }
        foreach (var property in deps.Properties())
        {
            var range = (string?) property.Value ?? "*";
            if (!HiveRange.TryParse(range, out _))
            {
                entry.Status = ModStatus.Invalid;
                entry.Message = $"\"{field}\": \"{range}\" for {property.Name} is not a version range";
                return false;
            }
            into.Add(property.Name);
        }
        return true;
    }

    private static bool CheckRange(string what, string installed, string range, ModEntry entry)
    {
        if (!HiveRange.TryParse(range, out var parsed))
        {
            entry.Status = ModStatus.Invalid;
            entry.Message = $"\"{range}\" (for {what}) is not a version range";
            return false;
        }
        if (HiveVersion.TryParse(installed, out var version) && parsed.Matches(version)) return true;
        entry.Status = ModStatus.MissingDependency;
        entry.Message = $"needs {what} {range}, but {installed} is installed";
        return false;
    }

    private static void ResolveDependencies(List<ModEntry> mods)
    {
        var byId = mods.Where(m => m.Status != ModStatus.Invalid && m.Status != ModStatus.DuplicateId)
            .ToDictionary(m => m.Id, StringComparer.Ordinal);
        bool changed;
        do
        {
            changed = false;
            foreach (var mod in mods)
            {
                if (mod.Status != ModStatus.Ready) continue;
                foreach (var dep in mod.Requires)
                {
                    string? problem = null;
                    if (!byId.TryGetValue(dep, out var target)) problem = $"needs the mod {dep}, which isn't installed";
                    else if (target.Status != ModStatus.Ready) problem = $"needs the mod {dep}, which can't load ({target.Message ?? target.Status.ToString()})";
                    else if (!VersionMatches(target, mod.Ranges[dep])) problem = $"needs {dep} {mod.Ranges[dep]}, but {target.Definition!.Version} is installed";
                    if (problem == null) continue;
                    mod.Status = ModStatus.MissingDependency;
                    mod.Message = problem;
                    changed = true;
                    break;
                }
            }
        } while (changed);

        foreach (var mod in mods)
        {
            mod.OptionalPresent.Clear();
            if (mod.Definition == null) continue;
            foreach (var dep in mod.Definition.AllowedImports)
                if (!mod.Requires.Contains(dep) && byId.TryGetValue(dep, out var target) && target.Status == ModStatus.Ready &&
                    VersionMatches(target, mod.Ranges[dep]))
                    mod.OptionalPresent.Add(dep);
        }
    }

    private static bool VersionMatches(ModEntry target, string range) =>
        HiveRange.TryParse(range, out var parsed) && HiveVersion.TryParse(target.Definition!.Version, out var version) && parsed.Matches(version);

    private static List<ModEntry> Order(List<ModEntry> mods)
    {
        var loadable = mods.Where(m => m.Status == ModStatus.Ready).ToList();
        var byId = loadable.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var pending = loadable.ToDictionary(m => m.Id, m => m.Requires.Concat(m.OptionalPresent).Where(byId.ContainsKey).Distinct().Count(), StringComparer.Ordinal);
        var ordered = new List<ModEntry>();
        var ready = new SortedSet<string>(pending.Where(p => p.Value == 0).Select(p => p.Key), StringComparer.OrdinalIgnoreCase);
        while (ready.Count > 0)
        {
            var id = ready.Min!;
            ready.Remove(id);
            ordered.Add(byId[id]);
            foreach (var other in loadable)
            {
                if (!pending.ContainsKey(other.Id) || pending[other.Id] == 0) continue;
                if (!other.Requires.Contains(id) && !other.OptionalPresent.Contains(id)) continue;
                if (--pending[other.Id] == 0) ready.Add(other.Id);
            }
        }
        foreach (var mod in loadable.Where(m => !ordered.Contains(m)).OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase))
        {
            mod.Status = ModStatus.DependencyCycle;
            mod.Message = "its dependencies form a cycle";
            ordered.Add(mod);
        }
        ordered.AddRange(mods.Where(m => !ordered.Contains(m)).OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase));
        return ordered;
    }

    private static IEnumerable<ModEntry> DiscoverScripts()
    {
        if (!Directory.Exists(ScriptsDir)) yield break;
        foreach (var file in Directory.GetFiles(ScriptsDir, "*.js", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var relative = file.Substring(ScriptsDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
            var definition = new ModDefinition(ModKind.Script, relative, Path.GetDirectoryName(file)!, Path.GetFileName(file), "scripts")
            {
                Name = relative,
            };
            yield return new ModEntry(file, ModKind.Script, relative) { Definition = definition, Signature = FileSignature(file) };
        }
    }

    public static string FolderSignature(string folder)
    {
        var sb = new StringBuilder();
        try
        {
            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                sb.Append(FileSignature(file));
        }
        catch (Exception)
        {
            sb.Append("?");
        }
        return sb.ToString();
    }

    public static string FileSignature(string file)
    {
        try
        {
            var info = new FileInfo(file);
            return $"{file}|{info.Length}|{info.LastWriteTimeUtc.Ticks}\n";
        }
        catch (Exception)
        {
            return $"{file}|?\n";
        }
    }

    public static Dictionary<string, string> Signatures()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (folder, _) in ModFolders())
            if (File.Exists(Path.Combine(folder, "mod.json"))) result[folder] = FolderSignature(folder);
        if (Directory.Exists(ScriptsDir))
            foreach (var file in Directory.GetFiles(ScriptsDir, "*.js", SearchOption.AllDirectories))
                result[file] = FileSignature(file);
        return result;
    }

    private static ModEntry Invalid(string folder, string id, string message) =>
        new(folder, ModKind.Mod, id) { Status = ModStatus.Invalid, Message = message, Signature = FolderSignature(folder) };
}
