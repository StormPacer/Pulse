using System;
using System.Collections.Generic;

namespace Pulse.Scripting;

internal enum ModKind
{
    Mod,
    Script,
}

internal sealed class ModDefinition
{
    public ModDefinition(ModKind kind, string id, string rootDir, string mainFile, string storageNamespace)
    {
        Kind = kind;
        Id = id;
        RootDir = rootDir;
        MainFile = mainFile;
        StorageNamespace = storageNamespace;
        Name = id;
    }

    public ModKind Kind { get; }
    public string Id { get; }
    public string RootDir { get; }
    public string MainFile { get; }
    public string StorageNamespace { get; }

    public string Name { get; set; }
    public string Version { get; set; } = "0.0.0";
    public string? Author { get; set; }
    public string? Description { get; set; }
    public bool Builtin { get; set; }
    public HashSet<string> AllowedImports { get; } = new();
    public HashSet<string> Permissions { get; } = new(StringComparer.Ordinal);
    public bool HasPermission(string permission) => Permissions.Contains(permission);
    public bool CanImportAnyMod => Kind == ModKind.Script;

    public string FileLabel(string relativePath) => Kind == ModKind.Mod ? $"{Id}/{relativePath}" : $"scripts/{Id}";

    public string LogName => Kind == ModKind.Mod ? Id : $"scripts/{Id}";
}
