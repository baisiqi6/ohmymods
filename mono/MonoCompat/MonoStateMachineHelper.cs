using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace KingdomEnhancedMod;

internal static class MonoStateMachineHelper
{
    private const BindingFlags Nested = BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly ConcurrentDictionary<(Type, string), FieldInfo> Fields = new();

    internal static Type ResolveNestedType(Type hostType, string nestedName)
        => AccessTools.Inner(hostType, nestedName)
            ?? hostType.GetNestedType(nestedName, BindingFlags.Public | BindingFlags.NonPublic);

    internal static MethodInfo ResolveMoveNext(Type hostType, string nestedName)
        => ResolveNestedType(hostType, nestedName)?.GetMethod("MoveNext",
            Instance, null, Type.EmptyTypes, null)
            ?? throw new MissingMethodException($"{hostType.FullName}+{nestedName}", "MoveNext");

    internal static MethodInfo ResolveMoveNextByMethod(Type declaringType, params string[] methodNames)
    {
        Type[] nestedTypes = declaringType.GetNestedTypes(Nested);
        foreach (string name in methodNames)
        {
            Type exact = nestedTypes.FirstOrDefault(type => type.Name == name);
            if (exact != null) return ResolveMoveNext(declaringType, exact.Name);
        }

        var matches = nestedTypes.Where(type => methodNames.Any(name =>
            type.Name.StartsWith($"<{name}>d__", StringComparison.Ordinal))).ToArray();
        if (matches.Length == 1) return ResolveMoveNext(declaringType, matches[0].Name);

        string target = $"{declaringType.FullName} ({string.Join(", ", methodNames)})";
        if (matches.Length == 0) throw new MissingMethodException(target, "MoveNext");
        throw new AmbiguousMatchException($"Multiple MoveNext state machines for {target}: " +
            string.Join(", ", matches.Select(type => type.Name)));
    }

    internal static MethodInfo ResolveExplicitInterfaceMethod(Type targetType, Type interfaceType, string interfaceMethodName)
    {
        InterfaceMapping map = targetType.GetInterfaceMap(interfaceType);
        int match = -1;
        for (int i = 0; i < map.InterfaceMethods.Length; i++)
        {
            if (map.InterfaceMethods[i].Name != interfaceMethodName) continue;
            if (match >= 0)
                throw new AmbiguousMatchException($"{interfaceType.FullName}.{interfaceMethodName}");
            match = i;
        }
        if (match < 0) throw new MissingMethodException(interfaceType.FullName, interfaceMethodName);
        return map.TargetMethods[match];
    }

    internal static T GetField<T>(object instance, string fieldName)
        => (T)FindField(instance, fieldName).GetValue(instance);

    internal static void SetField<T>(object instance, string fieldName, T value)
        => FindField(instance, fieldName).SetValue(instance, value);

    private static FieldInfo FindField(object instance, string fieldName)
        => Fields.GetOrAdd((instance.GetType(), fieldName), static key =>
            AccessTools.Field(key.Item1, key.Item2) ?? throw new MissingFieldException(key.Item1.FullName, key.Item2));
}
