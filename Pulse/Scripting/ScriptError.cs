using System;

namespace Pulse.Scripting;

internal enum ScriptErrorPhase
{
    Load,
    Ui,
    Event,
    Timer,
    Unload,
    Patch,
}

internal sealed class ScriptError
{
    public ScriptError(string mod, string script, ScriptErrorPhase phase, string message, int line = 0, int column = 0, string? stack = null, string? eventName = null)
    {
        Mod = mod;
        Script = script;
        Phase = phase;
        Message = message;
        Line = line;
        Column = column;
        Stack = stack;
        EventName = eventName;
        Time = DateTime.Now;
    }

    public string Mod { get; }
    public string Script { get; }
    public ScriptErrorPhase Phase { get; }
    public string Message { get; }
    public int Line { get; }
    public int Column { get; }
    public string? Stack { get; }
    public string? EventName { get; }
    public DateTime Time { get; }

    public string Location => Line > 0 ? $"{Script}:{Line}:{Column}" : Script;

    public override string ToString() => Phase switch
    {
        ScriptErrorPhase.Event => $"[{Location}] in '{EventName}' listener: {Message}",
        ScriptErrorPhase.Timer => $"[{Location}] in timer: {Message}",
        ScriptErrorPhase.Ui => $"[{Location}] in UI {EventName}: {Message}",
        ScriptErrorPhase.Patch => $"[{Location}] in patch {EventName}: {Message}",
        ScriptErrorPhase.Unload => $"[{Location}] in onUnload: {Message}",
        _ => $"[{Location}] {Message}",
    };

    public string PhaseName => Phase switch
    {
        ScriptErrorPhase.Load => "load",
        ScriptErrorPhase.Event => "event",
        ScriptErrorPhase.Timer => "timer",
        ScriptErrorPhase.Ui => "ui",
        ScriptErrorPhase.Patch => "patch",
        _ => "unload",
    };
}
