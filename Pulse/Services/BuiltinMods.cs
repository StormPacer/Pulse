using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SiraUtil.Logging;

namespace Pulse.Services;

internal static class BuiltinMods
{
    private const string Prefix = "Pulse.Builtin.";

    public static void Write(SiraLog log)
    {
        try
        {
            var assembly = typeof(BuiltinMods).Assembly;
            var root = Path.GetFullPath(ModCatalog.BuiltinDir);
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)))
            {
                var relative = name.Substring(Prefix.Length).Replace('\\', '/');
                var path = Path.GetFullPath(Path.Combine(root, relative));
                if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                wanted.Add(path);
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                var bytes = memory.ToArray();
                if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(bytes)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }
            if (!Directory.Exists(root)) return;
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                if (!wanted.Contains(Path.GetFullPath(file))) File.Delete(file);
            foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        catch (Exception e)
        {
            log.Error($"Couldn't write Pulse's built-in mods: {e.Message}");
        }
    }
}
