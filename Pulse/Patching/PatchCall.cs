using System;
using System.Collections.Generic;
using System.Reflection;
using Pulse.Scripting;
using HarmonyLib;
using Jint;
using Jint.Native;

namespace Pulse.Patching;

public sealed class PatchCall
{
    private readonly JsPatch _patch;
    private readonly Engine _engine;
    private readonly object? _instance;
    private readonly object?[] _args;
    private readonly object? _result;
    private JsValue? _instanceJs;
    private JsValue? _argsJs;
    private bool _done;

    internal PatchCall(JsPatch patch, object? instance, object?[] args, object? result, bool originalSkipped)
    {
        _patch = patch;
        _engine = patch.Mod.Engine;
        _instance = instance;
        _args = args;
        _result = result;
        OriginalSkipped = originalSkipped;
    }

    internal Dictionary<int, object?>? NewArgs { get; private set; }
    internal bool SkipRequested { get; private set; }
    internal bool HasNewResult { get; private set; }
    internal object? NewResult { get; private set; }

    internal void Finish() => _done = true;

    public string Method => _patch.Target.Name;
    public string Kind => _patch.KindName;
    public JsValue Instance => _instanceJs ??= ClrConvert.ToJs(_engine, _instance);
    public JsValue Args
    {
        get
        {
            if (_argsJs != null) return _argsJs;
            var values = new JsValue[_args.Length];
            for (var i = 0; i < values.Length; i++) values[i] = ClrConvert.ToJs(_engine, Current(i));
            return _argsJs = new Jint.Native.JsArray(_engine, values);
        }
    }
    public JsValue ParamNames
    {
        get
        {
            var ps = _patch.Target.Parameters;
            var values = new JsValue[ps.Length];
            for (var i = 0; i < ps.Length; i++) values[i] = ps[i].Name;
            return new Jint.Native.JsArray(_engine, values);
        }
    }
    public JsValue Result => _patch.Kind == PatchKind.After ? ClrConvert.ToJs(_engine, _result) : JsValue.Undefined;
    public bool OriginalSkipped { get; }

    public JsValue Arg(JsValue indexOrName) => ClrConvert.ToJs(_engine, Current(Index(indexOrName, "call.arg")));

    private object? Current(int index) => NewArgs != null && NewArgs.TryGetValue(index, out var v) ? v : _args[index];

    public void SetArg(JsValue indexOrName, JsValue value)
    {
        Check("call.setArg");
        if (_patch.Kind == PatchKind.After) throw new ScriptArgumentException("call.setArg: only before/replace patches can change arguments (after: only ref/out results are written back)");
        var index = Index(indexOrName, "call.setArg");
        var parameter = _patch.Target.Parameters[index];
        (NewArgs ??= new Dictionary<int, object?>())[index] = ClrConvert.FromJs(value, parameter.ParameterType, $"call.setArg({parameter.Name})");
        _argsJs = null;
    }

    public void Skip() => Skip(JsValue.Undefined);

    public void Skip(JsValue result)
    {
        Check("call.skip");
        if (_patch.Kind != PatchKind.Before) throw new ScriptArgumentException("call.skip: only before patches can skip (a replace patch always does)");
        SkipRequested = true;
        SetResultValue(result, "call.skip");
    }

    public void SetResult(JsValue value)
    {
        Check("call.setResult");
        if (_patch.Kind != PatchKind.After) throw new ScriptArgumentException("call.setResult: only after patches can set the result (before: call.skip(value), replace: return it)");
        if (!_patch.Target.ReturnsValue) throw new ScriptArgumentException($"call.setResult: {Method} returns nothing");
        SetResultValue(value, "call.setResult");
    }

    public JsValue GetField(string name)
    {
        Check("call.getField");
        var field = Fields.Find(_instance?.GetType() ?? _patch.Target.Method.DeclaringType!, name, "call.getField");
        return ClrConvert.ToJs(_engine, field.GetValue(field.IsStatic ? null : _instance));
    }

    public void SetField(string name, JsValue value)
    {
        Check("call.setField");
        var field = Fields.Find(_instance?.GetType() ?? _patch.Target.Method.DeclaringType!, name, "call.setField");
        Fields.Set(field, field.IsStatic ? null : _instance, value, "call.setField");
    }

    internal void SetResultValue(JsValue value, string what)
    {
        if (!_patch.Target.ReturnsValue)
        {
            HasNewResult = false;
            return;
        }
        NewResult = value.IsUndefined() && _patch.Target.ReturnType.IsValueType
            ? Activator.CreateInstance(_patch.Target.ReturnType)
            : ClrConvert.FromJs(value, _patch.Target.ReturnType, what);
        HasNewResult = true;
    }

    private int Index(JsValue indexOrName, string what)
    {
        var ps = _patch.Target.Parameters;
        if (indexOrName.IsNumber())
        {
            var n = indexOrName.AsNumber();
            if (n >= 0 && n < ps.Length && Math.Floor(n) == n) return (int) n;
            throw new ScriptArgumentException($"{what}: index {n} is out of range ({Method} has {ps.Length} parameter(s))");
        }
        if (indexOrName.IsString())
        {
            for (var i = 0; i < ps.Length; i++)
                if (ps[i].Name == indexOrName.AsString()) return i;
            throw new ScriptArgumentException($"{what}: {Method} has no parameter \"{indexOrName.AsString()}\"");
        }
        throw new ScriptArgumentException($"{what}: expected a parameter index or name");
    }

    private void Check(string what)
    {
        if (_done) throw new ScriptArgumentException($"{what}: the call object is only valid while the patch handler runs");
    }
}

internal static class Fields
{
    private static readonly Dictionary<(Type, string), FieldInfo> Cache = new();

    public static FieldInfo Find(Type type, string name, string what)
    {
        if (string.IsNullOrEmpty(name)) throw new ScriptArgumentException($"{what}: expected a field name");
        if (Cache.TryGetValue((type, name), out var cached)) return cached;
        var field = AccessTools.Field(type, name)
            ?? throw new ScriptArgumentException($"{what}: {type.Name} has no field \"{name}\"");
        if (MethodLookup.IsBlocked(field.DeclaringType!.Assembly, out var assembly))
            throw new ScriptArgumentException($"{what}: fields of {assembly} types can't be accessed");
        return Cache[(type, name)] = field;
    }

    public static void Set(FieldInfo field, object? target, JsValue value, string what)
    {
        if (field.IsLiteral) throw new ScriptArgumentException($"{what}: {field.Name} is a constant");
        field.SetValue(target, ClrConvert.FromJs(value, field.FieldType, $"{what}({field.Name})"));
    }
}
