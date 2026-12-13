using System;
using System.Reflection;
using HarmonyLib;

namespace KingdomEnhancedMod;

internal static class MonoStateMachineHelper
{
    internal static Type ResolveNestedType(Type hostType, string nestedName)
        => AccessTools.Inner(hostType, nestedName)
            ?? hostType.GetNestedType(nestedName, BindingFlags.Public | BindingFlags.NonPublic);

    internal static MethodInfo ResolveMoveNext(Type hostType, string nestedName)
        => ResolveNestedType(hostType, nestedName)?.GetMethod("MoveNext",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            null, Type.EmptyTypes, null)
            ?? throw new MissingMethodException($"{hostType.FullName}+{nestedName}", "MoveNext");
}
