using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace KingdomEnhancedMod;

// Mono runs static constructors when HarmonyX calls RuntimeMethodHandle.GetFunctionPointer
// during patching. IslandSaveData..cctor reads SingletonMonoBehaviour<Loader>.Inst.isDemo,
// which is still null during BepInEx's Application..cctor plugin Awake() entrypoint.
// Defer IslandSaveData patch classes until Loader.Awake() finishes (still before Filer/Save load).
internal static class MonoHarmonyBootstrap
{
#if MONO
    private static readonly object Gate = new();
    private static readonly List<Action> DeferredActions = new();
    private static bool _loaderHookInstalled;
    private static bool _loaderReady;

    internal static bool LoaderReady => _loaderReady;

    internal static int PatchAll(Harmony harmony, Assembly assembly)
    {
        var immediate = new List<Type>();
        var deferred = new List<Type>();

        foreach (Type type in AccessTools.GetTypesFromAssembly(assembly))
        {
            if (!HasHarmonyPatchAttribute(type)) continue;
            if (TargetsTypeOrNested(type, typeof(IslandSaveData)))
                deferred.Add(type);
            else
                immediate.Add(type);
        }

        foreach (Type type in immediate)
            harmony.CreateClassProcessor(type).Patch();

        int immediateCount = harmony.GetPatchedMethods().Count();
        if (deferred.Count > 0)
        {
            RunWhenIslandSaveDataReady(harmony, () =>
            {
                int before = harmony.GetPatchedMethods().Count();
                foreach (Type type in deferred)
                    harmony.CreateClassProcessor(type).Patch();
                // Mono may run IslandSaveData's static constructor while resolving a
                // patch, before the capacity prefix can intercept the first table build.
                ExtensionIslandRuntime.EnsureFileCapacity();
                int added = harmony.GetPatchedMethods().Count() - before;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                    $"[Mono] Deferred IslandSaveData patches installed: {deferred.Count} class(es), {added} method(s)");
            });
        }

        return immediateCount;
    }

    internal static void RunWhenIslandSaveDataReady(Harmony harmony, Action action)
    {
        bool runNow;
        lock (Gate)
        {
            if (_loaderReady || Coatsink.Common.SingletonMonoBehaviour<Loader>._Inst != null)
            {
                _loaderReady = true;
                runNow = true;
            }
            else
            {
                DeferredActions.Add(action);
                if (!_loaderHookInstalled)
                {
                    _loaderHookInstalled = true;
                    MethodInfo loaderAwake = AccessTools.Method(typeof(Loader), "Awake", Type.EmptyTypes)
                        ?? throw new MissingMethodException(typeof(Loader).FullName, "Awake");
                    MethodInfo postfix = AccessTools.Method(typeof(MonoHarmonyBootstrap), nameof(OnLoaderAwakePostfix));
                    harmony.Patch(loaderAwake, postfix: new HarmonyMethod(postfix));
                }
                runNow = false;
            }
        }

        if (runNow) action();
    }

    private static void OnLoaderAwakePostfix()
    {
        Action[] pending;
        lock (Gate)
        {
            _loaderReady = true;
            if (DeferredActions.Count == 0) return;
            pending = DeferredActions.ToArray();
            DeferredActions.Clear();
        }

        foreach (Action action in pending)
        {
            try { action(); }
            catch (Exception ex)
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Mono] Deferred IslandSaveData patch failed: " + ex);
            }
        }
    }
#endif

    internal static bool HasHarmonyPatchAttribute(Type type)
    {
        if (type.GetCustomAttributes(typeof(HarmonyPatch), inherit: false).Length > 0)
            return true;

        const BindingFlags allDeclared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (MethodInfo method in type.GetMethods(allDeclared))
        {
            if (method.GetCustomAttributes(typeof(HarmonyPatch), inherit: false).Length > 0)
                return true;
        }
        return false;
    }

    internal static bool TargetsTypeOrNested(Type patchType, Type targetHost)
    {
        foreach (HarmonyPatch attr in patchType.GetCustomAttributes(typeof(HarmonyPatch), inherit: false))
        {
            if (IsSameOrNested(attr.info.declaringType, targetHost)) return true;
        }

        const BindingFlags allDeclared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (MethodInfo method in patchType.GetMethods(allDeclared))
        {
            foreach (HarmonyPatch attr in method.GetCustomAttributes(typeof(HarmonyPatch), inherit: false))
            {
                if (IsSameOrNested(attr.info.declaringType, targetHost)) return true;
            }

            if (method.Name == "TargetMethod" || method.GetCustomAttributes(typeof(HarmonyTargetMethod), inherit: false).Length > 0)
            {
                if (method.IsStatic && method.GetParameters().Length == 0 && typeof(MethodBase).IsAssignableFrom(method.ReturnType))
                {
                    var resolved = method.Invoke(null, null) as MethodBase;
                    if (IsSameOrNested(resolved?.DeclaringType, targetHost)) return true;
                }
            }
            else if (method.Name == "TargetMethods" || method.GetCustomAttributes(typeof(HarmonyTargetMethods), inherit: false).Length > 0)
            {
                if (method.IsStatic && method.GetParameters().Length == 0 && typeof(IEnumerable<MethodBase>).IsAssignableFrom(method.ReturnType))
                {
                    if (method.Invoke(null, null) is IEnumerable<MethodBase> resolvedMany)
                    {
                        foreach (MethodBase resolved in resolvedMany)
                        {
                            if (IsSameOrNested(resolved?.DeclaringType, targetHost)) return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private static bool IsSameOrNested(Type candidate, Type host)
    {
        for (Type current = candidate; current != null; current = current.DeclaringType)
        {
            if (current == host) return true;
        }
        return false;
    }
}
