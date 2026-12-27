using System.Diagnostics;
using Pulse.Scripting;
using Jint.Native;

namespace Pulse.Patching;

internal enum PatchKind { Before, Replace, After }

internal sealed class JsPatch
{
    private static long _nextId;

    public JsPatch(ScriptMod mod, PatchKind kind, PatchTarget target, JsValue handler, int priority, string file)
    {
        Id = ++_nextId;
        Mod = mod;
        Kind = kind;
        Target = target;
        Handler = handler;
        Priority = priority;
        File = file;
    }

    public long Id { get; }
    public ScriptMod Mod { get; }
    public PatchKind Kind { get; }
    public PatchTarget Target { get; }
    public JsValue Handler { get; }
    public int Priority { get; }
    public string File { get; }

    public bool Removed { get; set; }
    public bool Enabled { get; set; } = true;
    public string? DisabledReason { get; set; }
    public bool Active => Enabled && !Removed && Mod.IsAlive;

    public long Calls;
    public long Errors;
    public long SlowCalls;
    public long SkippedOffThread;
    public long SkippedNested;
    public long TotalTicks;
    public long MaxTicks;

    public bool Running;
    public bool WarnedOffThread;
    public long WindowStart;
    public long WindowTicks;

    public string KindName => Kind switch { PatchKind.Before => "before", PatchKind.Replace => "replace", _ => "after" };
    public string Label => $"{Target.Name} ({KindName})";

    public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public void ResetGuard()
    {
        Errors = 0;
        SlowCalls = 0;
        WindowTicks = 0;
        WindowStart = 0;
        DisabledReason = null;
    }
}
