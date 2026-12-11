#if BIE || ANDROID
using System;
using System.Reflection;
using HarmonyLib;
#if IL2CPP && !ANDROID
using HarmonyLib.Public.Patching;
using Il2CppInterop.Runtime.Runtime.VersionSpecific.MethodInfo;
#endif

namespace KingdomEnhancedMod;

#if ANDROID
using Harmony = HarmonyLib.Harmony;

#endif
/// <summary>One desktop entry per native entity Update. Mover starts unmodified.</summary>
internal static class EntityUpdateDispatch
{
    private static Harmony _harmony;
    private static MethodInfo _moverUpdate;
    private static bool _moverInstalled;
    private static bool _loggedInstallFailure;
#if !ANDROID
    private static bool _loggedUnloadFailure;
#endif
    private static int _moverDepth;

    internal static void Initialize(Harmony harmony)
    {
        if (_harmony != null) return;
        _harmony = harmony;
        _moverUpdate = AccessTools.Method(typeof(Mover), "Update", Type.EmptyTypes);
        PatchRoles_KnightStyle.KnightScaleApplied += PatchRoles_DeadlandsPowers.ObserveKnightStyle;
#if ANDROID
        // Re-arm immediately if Melon was re-registered mid-world with active demand.
        NotifyMoverDemand();
#endif
    }

#if ANDROID
    internal static void ResetForDeinitialize()
    {
        if (_harmony != null)
            PatchRoles_KnightStyle.KnightScaleApplied -= PatchRoles_DeadlandsPowers.ObserveKnightStyle;
        _harmony = null;
        _moverUpdate = null;
        _moverInstalled = false;
        _loggedInstallFailure = false;
        _moverDepth = 0;
        PatchArcher_Options.ClearUpdateCaches();
    }
#endif

    private static bool HasMoverDemand => PatchRoles_DeadlandsPowers.ByMover.Count != 0
        || SquadFollowGuard.HasActiveLeases || SamuraiChoreoMotion.HasActiveYields;

    // Demand is raised by the three ownership tables, not by per-frame polling.
    internal static void NotifyMoverDemand()
    {
        if (_moverInstalled || _loggedInstallFailure || _harmony == null || !HasMoverDemand) return;
        try
        {
            if (_moverUpdate == null) throw new MissingMethodException(nameof(Mover), "Update");
            _harmony.Patch(_moverUpdate,
                prefix: new HarmonyMethod(typeof(EntityUpdateDispatch), nameof(MoverPrefix)) { priority = Priority.Last },
                postfix: new HarmonyMethod(typeof(EntityUpdateDispatch), nameof(MoverPostfix)) { priority = Priority.Last },
                finalizer: new HarmonyMethod(typeof(EntityUpdateDispatch), nameof(MoverFinalizer)));
            _moverInstalled = true;
        }
        catch (Exception e)
        {
            _loggedInstallFailure = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[EntityUpdateDispatch] Mover installation failed: " + e);
        }
    }

    [HarmonyPatch(typeof(Managers), nameof(Managers.OnLevelLoaded))]
    private static class MoverWorldBoundary
    {
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix()
        {
            PatchArcher_Options.ClearUpdateCaches();
#if !ANDROID
            // Current-world receipts may already have been established during loading.
            // Never tear down an in-flight native trampoline or unpatch mid-world.
            if (!_moverInstalled || _moverDepth != 0 || HasMoverDemand) return;
            try
            {
#if IL2CPP
                // Keep the "no other owners" test and the release in Harmony's patch critical
                // section, so another mod cannot install a patch between them.
                object gate = AccessTools.Field(typeof(PatchProcessor), "locker")?.GetValue(null);
                if (gate == null) throw new MissingFieldException(nameof(PatchProcessor), "locker");
                lock (gate)
                {
                    _harmony.Unpatch(_moverUpdate, HarmonyPatchType.All, _harmony.Id);
                    _moverInstalled = false;
                    if (Harmony.GetPatchInfo(_moverUpdate)?.Owners.Count == 0)
                        ReleaseEmptyIl2CppDetour();
                }
#else
                _harmony.Unpatch(_moverUpdate, HarmonyPatchType.All, _harmony.Id);
                _moverInstalled = false;
#endif
            }
            catch (Exception e)
            {
                if (_loggedUnloadFailure) return;
                _loggedUnloadFailure = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogError("[EntityUpdateDispatch] Mover unload failed: " + e);
            }
#endif
        }
    }

#if IL2CPP && !ANDROID
    private static void ReleaseEmptyIl2CppDetour()
    {
        // The bundled Il2CppInterop DetourTo rebuilds a native->managed trampoline even
        // for an empty Harmony patch list. Mirror its teardown for this one unowned target.
        var patcher = _moverUpdate.GetMethodPatcher();
        var type = patcher.GetType();
        if (type.FullName != "Il2CppInterop.HarmonySupport.Il2CppDetourMethodPatcher") return;
        var detourField = AccessTools.Field(type, "nativeDetour");
        if (detourField == null) throw new MissingFieldException(type.FullName, "nativeDetour");
        object current = detourField.GetValue(patcher);
        if (current == null) return;
        if (current is not IDisposable detour
            || AccessTools.Field(type, "originalNativeMethodInfo")?.GetValue(patcher) is not INativeMethodInfoStruct original
            || AccessTools.Field(type, "modifiedNativeMethodInfo")?.GetValue(patcher) is not INativeMethodInfoStruct copy)
            throw new InvalidOperationException("Unexpected Il2CppInterop Mover patcher layout.");
        copy.MethodPointer = original.MethodPointer;
        detour.Dispose();
        detourField.SetValue(patcher, null);
    }
#endif

    private struct MoverState
    {
        internal bool Entered;
        internal PatchRoles_DeadlandsPowers.MoverBoost Boost;
    }

    private static bool MoverPrefix(Mover __instance, out MoverState __state)
    {
#if !ANDROID && BIE
        if (PatchDiag_FrameWatch.MoverCensusFrameActive)
            PatchDiag_FrameWatch.ObserveMoverCensus(__instance);
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.MoverUpd);
#endif
        __state = default;
        __state.Entered = true;
        _moverDepth++;
        // The follow guard compares the original tuple, before the temporary speed boost.
        SquadFollowGuard.BeforeMoverUpdate(__instance);
        PatchRoles_DeadlandsPowers.BeforeMoverUpdate(ref __state.Boost, __instance);
        return SamuraiChoreoMotion.BeforeMoverUpdate(__instance);
    }

    private static void MoverPostfix(Mover __instance, ref MoverState __state)
    {
        if (!__state.Boost.Applied)
        {
            if (__state.Entered)
            {
                __state = default;
                _moverDepth--;
            }
            return;
        }
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.MoverUpd);
#endif
        RestoreMover(__instance, ref __state);
    }

    private static void MoverFinalizer(Mover __instance, ref MoverState __state)
        => RestoreMover(__instance, ref __state); // Postfix handles success (including a skipped original).

    private static void RestoreMover(Mover mover, ref MoverState state)
    {
        if (!state.Entered) return;
        var boost = state.Boost;
        state = default;
        try { PatchRoles_DeadlandsPowers.RestoreMoverBoost(boost, mover); }
        finally { _moverDepth--; }
    }

    [HarmonyPatch(typeof(Knight), "Update")]
    private static class KnightUpdate
    {
        [HarmonyPrefix]
        private static void Prefix(Knight __instance)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.KnightUpd);
#endif
            PatchRoles_SamuraiPowerDash.OnKnightUpdatePrefix(__instance);
            PatchRoles_DeadlandsPowers.KnightUpdatePrefix(__instance);
        }

        [HarmonyPostfix]
        private static void Postfix(Knight __instance)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.KnightUpd);
#endif
            PatchRoles_GreekFire.OnKnightUpdate(__instance);
            PatchRoles_MedievalNorsePowers.ReconcileOnUpdate(__instance);
            PatchRoles_SamuraiPowerDash.Tick(__instance);
        }
    }

    [HarmonyPatch(typeof(Archer), "Update")]
    private static class ArcherUpdate
    {
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Prefix(Archer __instance)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherUpd);
#endif
            PatchArcher_Options.OnArcherObserved?.Invoke(__instance);
            HeroArcherCombat.Observe(__instance);
            PatchArcher_Options.OnArcherUpdateEnter(__instance);
            PatchRoles_DeadlandsPowers.ArcherUpdatePrefix(__instance);
        }

        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix(Archer __instance)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherUpd);
#endif
            PatchArcher_Options.OnArcherUpdateExit(__instance);
        }

        [HarmonyFinalizer]
        private static void Finalizer(Archer __instance, Exception __exception)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherUpd);
#endif
            PatchArcher_Options.OnArcherUpdateFailed(__instance, __exception);
        }
    }
}
#endif
