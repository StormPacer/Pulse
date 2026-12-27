using System;
using System.Collections.Generic;
using Pulse.Scripting;

namespace Pulse.Services;

internal enum ModStatus
{
    Ready,
    Loaded,
    Failed,
    Disabled,
    Invalid,
    DuplicateId,
    MissingDependency,
    DependencyCycle,
    DependencyFailed,
}

internal sealed class ModEntry
{
    public ModEntry(string key, ModKind kind, string id)
    {
        Key = key;
        Kind = kind;
        Id = id;
    }

    public string Key { get; }
    public ModKind Kind { get; }
    public string Id { get; }
    public ModDefinition? Definition { get; set; }
    public ModStatus Status { get; set; } = ModStatus.Ready;
    public string? Message { get; set; }
    public List<string> Requires { get; } = new();
    public List<string> OptionalPresent { get; } = new();
    public Dictionary<string, string> Ranges { get; set; } = new(StringComparer.Ordinal);
    public string Signature { get; set; } = "";
    public TimeSpan LoadTime { get; set; }
    public bool Builtin { get; set; }
    public LinkedList<ScriptError> Errors { get; } = new();

    public bool CanLoad => Status == ModStatus.Ready && Definition != null;
}
