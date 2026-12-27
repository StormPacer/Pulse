using System;
using System.Reflection;

namespace Pulse.Patching;

internal sealed class PatchTarget
{
    public PatchTarget(MethodBase method)
    {
        Method = method;
        Name = $"{method.DeclaringType?.Name}.{(method.IsConstructor ? "ctor" : method.Name)}";
        Parameters = method.GetParameters();
        ReturnType = method is MethodInfo info ? info.ReturnType : typeof(void);
    }

    public MethodBase Method { get; }
    public string Name { get; }
    public ParameterInfo[] Parameters { get; }
    public Type ReturnType { get; }
    public bool ReturnsValue => ReturnType != typeof(void);

    public JsPatch[] Before = Array.Empty<JsPatch>();
    public JsPatch? Replace;
    public JsPatch[] After = Array.Empty<JsPatch>();

    public bool IsEmpty => Before.Length == 0 && Replace == null && After.Length == 0;
}
