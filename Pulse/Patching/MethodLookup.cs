using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Pulse.Scripting;

namespace Pulse.Patching;

internal static class MethodLookup
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly string[] BlockedExact = { "mscorlib", "netstandard", "System", "Pulse", "Jint", "Acornima", "0Harmony", "IPA.Loader", "IPA.Injector", "Hive.Versioning", "Newtonsoft.Json" };
    private static readonly string[] BlockedPrefixes = { "System.", "Mono.", "MonoMod.", "Microsoft.", "Pulse." };

    private static readonly Dictionary<string, Type> TypeCache = new(StringComparer.Ordinal);

    public static bool IsBlocked(Assembly assembly, out string name)
    {
        name = assembly.GetName().Name;
        var n = name;
        return BlockedExact.Contains(n, StringComparer.OrdinalIgnoreCase) ||
               BlockedPrefixes.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    public static Type FindType(string name, string what)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ScriptArgumentException($"{what}: expected a type name");
        name = name.Trim();
        if (TypeCache.TryGetValue(name, out var cached)) return cached;

        var matches = new List<Type>();
        var comma = name.IndexOf(',');
        if (comma > 0)
        {
            var typeName = name.Substring(0, comma).Trim();
            var assemblyName = name.Substring(comma + 1).Trim();
            foreach (var assembly in Assemblies().Where(a => string.Equals(a.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase)))
                if (assembly.GetType(typeName, false) is { } t) matches.Add(t);
        }
        else
        {
            foreach (var assembly in Assemblies())
                if (assembly.GetType(name, false) is { } t) matches.Add(t);
            if (matches.Count == 0 && ShortNames().TryGetValue(LastSegment(name), out var candidates))
                foreach (var t in candidates)
                    if (t.Name == name || t.FullName?.Replace('+', '.').EndsWith("." + name, StringComparison.Ordinal) == true)
                        matches.Add(t);
        }

        matches = matches.Distinct().ToList();
        if (matches.Count == 0) throw new ScriptArgumentException($"{what}: no type named \"{name}\" is loaded");
        if (matches.Count > 1)
        {
            var list = string.Join(", ", matches.Take(6).Select(t => $"\"{t.FullName}, {t.Assembly.GetName().Name}\""));
            throw new ScriptArgumentException($"{what}: \"{name}\" is ambiguous; use one of {list}");
        }

        var type = matches[0];
        if (IsBlocked(type.Assembly, out var assemblyNameBlocked))
            throw new ScriptArgumentException($"{what}: types in {assemblyNameBlocked} can't be patched");
        if (type.ContainsGenericParameters)
            throw new ScriptArgumentException($"{what}: {type.FullName} is an open generic type");
        return TypeCache[name] = type;
    }

    public static MethodBase FindMethod(Type type, string methodName, IReadOnlyList<string>? parameterTypes, string what)
    {
        if (string.IsNullOrWhiteSpace(methodName)) throw new ScriptArgumentException($"{what}: expected a method name");
        IEnumerable<MethodBase> candidates = methodName is ".ctor" or "constructor"
            ? type.GetConstructors(All & ~BindingFlags.Static)
            : type.GetMethods(All).Where(m => m.Name == methodName);
        var list = candidates.ToList();

        if (list.Count == 0)
        {
            var inherited = type.BaseType;
            while (inherited != null && !inherited.GetMethods(All).Any(m => m.Name == methodName)) inherited = inherited.BaseType;
            throw new ScriptArgumentException(inherited != null
                ? $"{what}: {methodName} is declared on {inherited.FullName}, not {type.FullName}; patch that type (it affects all subclasses)"
                : $"{what}: {type.FullName} has no method \"{methodName}\" (see pulse.patch.methods(\"{type.Name}\"))");
        }

        if (parameterTypes != null)
        {
            list = list.Where(m => ParametersMatch(m, parameterTypes)).ToList();
            if (list.Count == 0)
                throw new ScriptArgumentException($"{what}: no overload of {type.Name}.{methodName}({string.Join(", ", parameterTypes)}); overloads: {Overloads(type, methodName)}");
        }
        if (list.Count > 1)
            throw new ScriptArgumentException($"{what}: {type.Name}.{methodName} has {list.Count} overloads; pick one with {{ params: [...] }}: {Overloads(type, methodName)}");

        var method = list[0];
        CheckPatchable(method, what);
        return method;
    }

    public static void CheckPatchable(MethodBase method, string what)
    {
        var name = $"{method.DeclaringType?.Name}.{method.Name}";
        if (method.IsAbstract) throw new ScriptArgumentException($"{what}: {name} is abstract (patch the overriding method instead)");
        if (method.ContainsGenericParameters) throw new ScriptArgumentException($"{what}: {name} is a generic method; generic methods can't be patched from JS");
        if ((method.MethodImplementationFlags & (MethodImplAttributes.InternalCall | MethodImplAttributes.Native)) != 0 ||
            (method.Attributes & MethodAttributes.PinvokeImpl) != 0 || method.GetMethodBody() == null)
            throw new ScriptArgumentException($"{what}: {name} has no managed body (native/extern), so it can't be patched");
        if (method is MethodInfo info && info.ReturnType.IsByRef)
            throw new ScriptArgumentException($"{what}: {name} returns by reference, which isn't supported");
        if (method is MethodInfo r && IsByRefLike(r.ReturnType))
            throw new ScriptArgumentException($"{what}: {name} returns a {r.ReturnType.Name}, which can't be boxed");
        foreach (var p in method.GetParameters())
        {
            var t = p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType;
            if (t.IsPointer || IsByRefLike(t))
                throw new ScriptArgumentException($"{what}: {name} has a {t.Name} parameter, which can't be boxed");
        }
    }

    public static string Signature(MethodBase method)
    {
        var returns = method is MethodInfo info ? ClrConvert.Name(info.ReturnType) + " " : "";
        var flags = method.IsStatic ? "static " : "";
        var access = method.IsPublic ? "" : method.IsPrivate ? "private " : method.IsFamily ? "protected " : "internal ";
        var parameters = string.Join(", ", method.GetParameters().Select(p =>
            (p.IsOut ? "out " : "") + ClrConvert.Name(p.ParameterType.IsByRef && p.IsOut ? p.ParameterType.GetElementType()! : p.ParameterType) + " " + p.Name));
        return $"{access}{flags}{returns}{method.Name}({parameters})";
    }

    public static IEnumerable<MethodBase> DeclaredMethods(Type type) =>
        type.GetConstructors(All & ~BindingFlags.Static).Cast<MethodBase>().Concat(type.GetMethods(All));

    private static string Overloads(Type type, string methodName) =>
        string.Join("; ", DeclaredMethods(type).Where(m => m.Name == methodName || (methodName is "constructor" && m.IsConstructor)).Select(Signature));

    private static bool ParametersMatch(MethodBase method, IReadOnlyList<string> names)
    {
        var parameters = method.GetParameters();
        if (parameters.Length != names.Count) return false;
        for (var i = 0; i < parameters.Length; i++)
        {
            var t = parameters[i].ParameterType;
            var wanted = names[i].Trim();
            var plain = t.IsByRef ? t.GetElementType()! : t;
            if (wanted == t.FullName || wanted == t.Name || wanted == plain.FullName || wanted == plain.Name ||
                wanted == ClrConvert.Name(plain) || wanted == ClrConvert.Name(t) || Alias(wanted) == plain) continue;
            return false;
        }
        return true;
    }

    private static Type? Alias(string name) => name switch
    {
        "int" => typeof(int), "float" => typeof(float), "double" => typeof(double), "bool" => typeof(bool),
        "string" => typeof(string), "long" => typeof(long), "object" => typeof(object), "byte" => typeof(byte),
        "short" => typeof(short), "uint" => typeof(uint), "ulong" => typeof(ulong), "char" => typeof(char),
        _ => null,
    };

    private static bool IsByRefLike(Type type) =>
        type.GetCustomAttributes(false).Any(a => a.GetType().FullName == "System.Runtime.CompilerServices.IsByRefLikeAttribute");

    private static Dictionary<string, List<Type>>? _shortNames;
    private static int _indexedAssemblies;

    private static Dictionary<string, List<Type>> ShortNames()
    {
        var assemblies = Assemblies().ToList();
        if (_shortNames != null && assemblies.Count == _indexedAssemblies) return _shortNames;
        var index = new Dictionary<string, List<Type>>(StringComparer.Ordinal);
        foreach (var assembly in assemblies)
        {
            if (IsBlocked(assembly, out _)) continue;
            foreach (var t in SafeTypes(assembly))
            {
                if (!index.TryGetValue(t.Name, out var list)) index[t.Name] = list = new List<Type>(1);
                list.Add(t);
            }
        }
        _indexedAssemblies = assemblies.Count;
        return _shortNames = index;
    }

    private static string LastSegment(string name)
    {
        var dot = Math.Max(name.LastIndexOf('.'), name.LastIndexOf('+'));
        return dot >= 0 ? name.Substring(dot + 1) : name;
    }

    private static IEnumerable<Assembly> Assemblies() =>
        AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic);

    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t != null)!;
        }
        catch
        {
            return Array.Empty<Type>();
        }
    }
}
