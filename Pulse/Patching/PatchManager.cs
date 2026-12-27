using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Pulse.Scripting;
using Pulse.Services;
using HarmonyLib;
using IPA.Logging;
using Jint.Native;
using Zenject;

namespace Pulse.Patching;

internal sealed class PatchManager : IInitializable, IDisposable
{
    public const string HarmonyId = "Pulse.JsPatches";

    public const double SlowCallMs = 10;
    public const int MaxSlowCalls = 10;
    public const double BudgetMsPerSecond = 100;
    public const int MaxErrors = 10;
    public const int ReportedErrors = 3;

    private readonly ApiRegistry _apis;
    private readonly ThreadDispatcher _dispatcher;
    private readonly Logger _log;
    private readonly Harmony _harmony = new(HarmonyId);
    private readonly Dictionary<MethodBase, PatchTarget> _targets = new();
    private readonly List<JsPatch> _patches = new();

    internal static volatile Dictionary<MethodBase, PatchTarget> Live = new();
    private static int _mainThreadId = -1;
    internal static bool IsMainThread => Thread.CurrentThread.ManagedThreadId == _mainThreadId;

    public PatchManager(ApiRegistry apis, ThreadDispatcher dispatcher)
    {
        _apis = apis;
        _dispatcher = dispatcher;
        _log = Plugin.Log.GetChildLogger("Patch");
    }

    public event Action? Changed;

    public void Initialize()
    {
        _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        Instance = this;
        _apis.RegisterPerMod("patch", mod => new PatchApi(this, mod).Build());
    }

    public void Dispose()
    {
        try
        {
            _harmony.UnpatchSelf();
        }
        catch (Exception e)
        {
            _log.Warn($"Unpatching on shutdown failed: {e.Message}");
        }
        Live = new Dictionary<MethodBase, PatchTarget>();
        if (Instance == this) Instance = null;
    }

    public IReadOnlyList<JsPatch> PatchesOf(string modId) =>
        _patches.Where(p => p.Mod.Id == modId).ToList();

    public IReadOnlyList<JsPatch> All => _patches.ToList();

    public JsPatch Add(ScriptMod mod, PatchKind kind, MethodBase method, JsValue handler, int priority, string file)
    {
        var isNew = !_targets.TryGetValue(method, out var target);
        target ??= new PatchTarget(method);

        if (kind == PatchKind.Replace && target.Replace is { } existing)
            throw new ScriptArgumentException($"{target.Name} is already replaced by {existing.Mod.Id}; only one replace patch per method (use before/after)");

        var patch = new JsPatch(mod, kind, target, handler, priority, file);
        switch (kind)
        {
            case PatchKind.Before: target.Before = Sorted(target.Before.Append(patch)); break;
            case PatchKind.After: target.After = Sorted(target.After.Append(patch)); break;
            default: target.Replace = patch; break;
        }

        if (isNew)
        {
            try
            {
                var returns = target.ReturnsValue;
                _harmony.Patch(method,
                    prefix: new HarmonyMethod(typeof(PatchDispatcher).GetMethod(returns ? nameof(PatchDispatcher.PrefixValue) : nameof(PatchDispatcher.PrefixVoid))),
                    postfix: new HarmonyMethod(typeof(PatchDispatcher).GetMethod(returns ? nameof(PatchDispatcher.PostfixValue) : nameof(PatchDispatcher.PostfixVoid))));
            }
            catch (Exception e)
            {
                try
                {
                    _harmony.Unpatch(method, HarmonyPatchType.All, HarmonyId);
                }
                catch
                {
                }
                throw new ScriptArgumentException($"Harmony couldn't patch {target.Name}: {(e.InnerException ?? e).Message}");
            }
            _targets[method] = target;
            Publish();
            _log.Info($"Patched {MethodLookup.Signature(method)} in {method.DeclaringType?.FullName} for {mod.Id}");
        }

        _patches.Add(patch);
        Changed?.Invoke();
        return patch;
    }

    public void Remove(JsPatch patch)
    {
        if (patch.Removed) return;
        patch.Removed = true;
        _patches.Remove(patch);
        var target = patch.Target;
        target.Before = target.Before.Where(p => p != patch).ToArray();
        target.After = target.After.Where(p => p != patch).ToArray();
        if (target.Replace == patch) target.Replace = null;

        if (target.IsEmpty && _targets.Remove(target.Method))
        {
            Publish();
            try
            {
                _harmony.Unpatch(target.Method, HarmonyPatchType.All, HarmonyId);
            }
            catch (Exception e)
            {
                _log.Warn($"Unpatching {target.Name} failed: {e.Message}");
            }
        }
        Changed?.Invoke();
    }

    public void RemoveAll(ScriptMod mod)
    {
        foreach (var patch in _patches.Where(p => p.Mod == mod).ToList()) Remove(patch);
    }

    private void Publish() => Live = new Dictionary<MethodBase, PatchTarget>(_targets);

    private static JsPatch[] Sorted(IEnumerable<JsPatch> patches) =>
        patches.OrderByDescending(p => p.Priority).ThenBy(p => p.Id).ToArray();

    internal void Disable(JsPatch patch, string reason)
    {
        if (!patch.Enabled) return;
        patch.Enabled = false;
        patch.DisabledReason = reason;
        Report(patch, $"turned off: {reason}. Re-enable it with handle.enable() after fixing the handler.");
        Changed?.Invoke();
    }

    internal static void Report(JsPatch patch, string message) =>
        patch.Mod.Host.Report(new ScriptError(patch.Mod.Id, patch.File, ScriptErrorPhase.Patch, message, 0, 0, null, patch.Label));

    internal static PatchManager? Instance { get; private set; }

    internal void Post(Action action) => _dispatcher.Enqueue(action);
}
