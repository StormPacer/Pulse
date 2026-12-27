using System;
using System.Diagnostics;
using System.Reflection;
using Pulse.Scripting;
using Jint.Native;

namespace Pulse.Patching;

public static class PatchDispatcher
{
    private const int MaxDepth = 4;
    [ThreadStatic] private static int _depth;

    public static bool PrefixVoid(object __instance, object[] __args, MethodBase __originalMethod)
    {
        object? unused = null;
        return Prefix(__instance, __args, __originalMethod, ref unused);
    }

    public static bool PrefixValue(object __instance, object[] __args, MethodBase __originalMethod, ref object __result) =>
        Prefix(__instance, __args, __originalMethod, ref __result!);

    public static void PostfixVoid(object __instance, object[] __args, MethodBase __originalMethod, bool __runOriginal)
    {
        object? unused = null;
        Postfix(__instance, __args, __originalMethod, ref unused, __runOriginal);
    }

    public static void PostfixValue(object __instance, object[] __args, MethodBase __originalMethod, ref object __result, bool __runOriginal) =>
        Postfix(__instance, __args, __originalMethod, ref __result!, __runOriginal);

    private static bool Prefix(object? instance, object?[] args, MethodBase original, ref object? result)
    {
        if (!PatchManager.Live.TryGetValue(original, out var target)) return true;
        var before = target.Before;
        var replace = target.Replace;
        if (before.Length == 0 && replace == null) return true;
        if (!Enter(target, before, replace)) return true;
        try
        {
            foreach (var patch in before)
            {
                var call = Invoke(patch, instance, args, result, false, out _);
                if (call == null) continue;
                if (call.HasNewResult) result = call.NewResult;
                if (call.SkipRequested)
                {
                    if (target.ReturnsValue && !call.HasNewResult) result = Default(target.ReturnType);
                    return false;
                }
            }
            if (replace != null)
            {
                var call = Invoke(replace, instance, args, result, false, out var returned);
                if (call != null)
                {
                    if (target.ReturnsValue)
                    {
                        try
                        {
                            call.SetResultValue(returned, "replace patch return value");
                            result = call.NewResult;
                        }
                        catch (Exception e)
                        {
                            Failed(replace, e);
                            return true;
                        }
                    }
                    return false;
                }
            }
            return true;
        }
        finally
        {
            _depth--;
        }
    }

    private static void Postfix(object? instance, object?[] args, MethodBase original, ref object? result, bool ranOriginal)
    {
        if (!PatchManager.Live.TryGetValue(original, out var target)) return;
        var after = target.After;
        if (after.Length == 0) return;
        if (!Enter(target, after, null)) return;
        try
        {
            foreach (var patch in after)
            {
                var call = Invoke(patch, instance, args, result, !ranOriginal, out _);
                if (call is { HasNewResult: true }) result = call.NewResult;
            }
        }
        finally
        {
            _depth--;
        }
    }

    private static bool Enter(PatchTarget target, JsPatch[] patches, JsPatch? replace)
    {
        if (!PatchManager.IsMainThread)
        {
            foreach (var p in patches) OffThread(p);
            if (replace != null) OffThread(replace);
            return false;
        }
        if (_depth >= MaxDepth)
        {
            foreach (var p in patches) p.SkippedNested++;
            if (replace != null) replace.SkippedNested++;
            return false;
        }
        _depth++;
        return true;
    }

    private static void OffThread(JsPatch patch)
    {
        patch.SkippedOffThread++;
        if (patch.WarnedOffThread) return;
        patch.WarnedOffThread = true;
        PatchManager.Instance?.Post(() => PatchManager.Report(patch,
            "the method ran on a background thread; JS handlers only run on the main thread, so those calls were not intercepted"));
    }

    private static PatchCall? Invoke(JsPatch patch, object? instance, object?[] args, object? result, bool originalSkipped, out JsValue returned)
    {
        returned = JsValue.Undefined;
        if (!patch.Active) return null;
        if (patch.Running)
        {
            patch.SkippedNested++;
            return null;
        }

        var call = new PatchCall(patch, instance, args, result, originalSkipped);
        var mod = patch.Mod;
        patch.Running = true;
        var start = Stopwatch.GetTimestamp();
        var ok = false;
        try
        {
            returned = mod.Run(patch.Handler, JsValue.Undefined, new JsValue[] { Jint.Native.JsValue.FromObject(mod.Engine, call) }, patch.File);
            ok = true;
        }
        catch (Exception e)
        {
            Failed(patch, e);
        }
        finally
        {
            call.Finish();
            patch.Running = false;
            Account(patch, Stopwatch.GetTimestamp() - start);
        }
        if (!ok) return null;

        if (call.NewArgs != null)
            foreach (var pair in call.NewArgs) args[pair.Key] = pair.Value;
        return call;
    }

    private static void Failed(JsPatch patch, Exception e)
    {
        patch.Errors++;
        if (patch.Errors <= PatchManager.ReportedErrors)
            patch.Mod.Host.Report(patch.Mod.ToError(e, ScriptErrorPhase.Patch, patch.Label, patch.File));
        if (patch.Errors == PatchManager.ReportedErrors && PatchManager.MaxErrors > PatchManager.ReportedErrors)
            PatchManager.Report(patch, $"further errors are counted but not logged; the patch turns off after {PatchManager.MaxErrors}");
        if (patch.Errors >= PatchManager.MaxErrors)
            PatchManager.Instance?.Disable(patch, $"{patch.Errors} errors");
    }

    private static void Account(JsPatch patch, long ticks)
    {
        patch.Calls++;
        patch.TotalTicks += ticks;
        if (ticks > patch.MaxTicks) patch.MaxTicks = ticks;

        var ms = JsPatch.Ms(ticks);
        if (ms > PatchManager.SlowCallMs && ++patch.SlowCalls >= PatchManager.MaxSlowCalls)
        {
            PatchManager.Instance?.Disable(patch, $"{patch.SlowCalls} calls took over {PatchManager.SlowCallMs} ms (last {ms:0.0} ms)");
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (now - patch.WindowStart > Stopwatch.Frequency)
        {
            patch.WindowStart = now;
            patch.WindowTicks = 0;
        }
        patch.WindowTicks += ticks;
        if (JsPatch.Ms(patch.WindowTicks) > PatchManager.BudgetMsPerSecond)
            PatchManager.Instance?.Disable(patch, $"used {JsPatch.Ms(patch.WindowTicks):0.0} ms within one second (budget {PatchManager.BudgetMsPerSecond} ms)");
    }

    private static object? Default(Type type) => type.IsValueType ? Activator.CreateInstance(type) : null;
}
