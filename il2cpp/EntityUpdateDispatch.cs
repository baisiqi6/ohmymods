#if BIE || ANDROID
using System;
#if IL2CPP && (BIE || ANDROID)
using System.Collections.Generic;
using System.Runtime.InteropServices;
#else
using System.Reflection;
#endif
using HarmonyLib;

namespace KingdomEnhancedMod;

#if ANDROID
using Harmony = HarmonyLib.Harmony;
#endif

/// <summary>Shared entity Update hooks. The Mover hook is installed on demand.</summary>
internal static class EntityUpdateDispatch
{
    private static Harmony _harmony;
#if IL2CPP && (BIE || ANDROID)
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MoverUpdateNative(IntPtr instance, IntPtr methodInfo);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ArcherUpdateNative(IntPtr instance, IntPtr methodInfo);

    internal static readonly NativeDetourHelper.Target MoverTarget = new(typeof(Mover), "Update", typeof(void));
    internal static readonly NativeDetourHelper.Target ArcherTarget = new(typeof(Archer), "Update", typeof(void));
    private static MoverUpdateNative _origMoverUpdate;
    private static ArcherUpdateNative _origArcherUpdate;
    private static bool _nativeTargetsResolved, _moverInstallAttempted;
    private static readonly Dictionary<IntPtr, Archer> _archerCache = new();
#else
    private static MethodInfo _moverUpdate;
    private static bool _moverInstalled;
    private static bool _loggedInstallFailure;
#if !ANDROID
    private static bool _loggedUnloadFailure;
#endif
    private static int _moverDepth;
#endif

    internal static void Initialize(Harmony harmony)
    {
        if (_harmony != null) return;
        _harmony = harmony;
#if !IL2CPP || (!BIE && !ANDROID)
        _moverUpdate = AccessTools.Method(typeof(Mover), "Update", Type.EmptyTypes);
#endif
        PatchRoles_KnightStyle.KnightScaleApplied += PatchRoles_DeadlandsPowers.ObserveKnightStyle;
#if ANDROID
        // An existing process-wide Mover hook stays installed across Melon re-registration.
        NotifyMoverDemand();
#endif
    }

#if ANDROID
    internal static void ResetForDeinitialize()
    {
        if (_harmony != null)
            PatchRoles_KnightStyle.KnightScaleApplied -= PatchRoles_DeadlandsPowers.ObserveKnightStyle;
        _harmony = null;
        _archerCache.Clear();
        PatchArcher_Options.ClearUpdateCaches();
    }
#endif

    private static bool HasMoverDemand => PatchRoles_DeadlandsPowers.ByMover.Count != 0
        || SquadFollowGuard.HasActiveLeases || SamuraiChoreoMotion.HasActiveYields;

    // Demand is raised by the three ownership tables, not by per-frame polling.
    internal static void NotifyMoverDemand()
    {
#if IL2CPP && (BIE || ANDROID)
        if (_moverInstallAttempted || !_nativeTargetsResolved || !HasMoverDemand) return;
        _moverInstallAttempted = true;
        NativeDetourHelper.TryInstall<MoverUpdateNative>(MoverTarget, MoverUpdateCallback, out _origMoverUpdate);
#else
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
#endif
    }

    [HarmonyPatch(typeof(Managers), nameof(Managers.OnLevelLoaded))]
    private static class MoverWorldBoundary
    {
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix()
        {
            PatchArcher_Options.ClearUpdateCaches();
#if IL2CPP && (BIE || ANDROID)
            _archerCache.Clear();
#elif !ANDROID
            // Current-world receipts may already have been established during loading.
            // Never tear down an in-flight native trampoline or unpatch mid-world.
            if (!_moverInstalled || _moverDepth != 0 || HasMoverDemand) return;
            try
            {
                _harmony.Unpatch(_moverUpdate, HarmonyPatchType.All, _harmony.Id);
                _moverInstalled = false;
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

#if IL2CPP && (BIE || ANDROID)
    internal static void InstallNativeDetours()
    {
        if (_nativeTargetsResolved) return;
        _nativeTargetsResolved = true;
        NativeDetourHelper.TryInstall<ArcherUpdateNative>(ArcherTarget, ArcherUpdateCallback, out _origArcherUpdate);
        NotifyMoverDemand();
    }

    private static void MoverUpdateCallback(IntPtr instance, IntPtr methodInfo)
    {
        try { RunMoverUpdate(instance, methodInfo); }
        catch (Exception ex)
        {
            // Managed exceptions cannot cross the native callback boundary.
            try { KingdomEnhancedPlugin.Instance?.LogSource.LogError(ex); }
            catch { }
        }
    }

    private static void RunMoverUpdate(IntPtr instance, IntPtr methodInfo)
    {
#if ANDROID
        if (_origMoverUpdate == null) return; // Attach may have exposed the callback without a trampoline.
        if (!NativeDetourHelper.AndroidCallbacksEnabled)
        {
            _origMoverUpdate(instance, methodInfo);
            return;
        }
#endif
#if !ANDROID && BIE
        bool census = PatchDiag_FrameWatch.MoverCensusFrameActive;
#endif
        if (!SquadFollowGuard.TryGetTrackedMover(instance, out var mover)
            && !PatchRoles_DeadlandsPowers.TryGetTrackedMover(instance, out mover)
            && !SamuraiChoreoMotion.TryGetTrackedMover(instance, out mover))
        {
#if !ANDROID && BIE
            if (PatchDiag_FrameWatch.RecordingCounters) PatchDiag_FrameWatch.RecordMoverUntrackedCall();
            if (census) PatchDiag_FrameWatch.ObserveMoverCensus(new Mover(instance));
#endif
            _origMoverUpdate(instance, methodInfo);
            return;
        }

#if !ANDROID && BIE
        if (census) PatchDiag_FrameWatch.ObserveMoverCensus(mover);
#endif
        PatchRoles_DeadlandsPowers.MoverBoost boost = default;
        try
        {
            bool runOriginal;
#if !ANDROID && BIE
            using (new PatchDiag_FrameWatch.Probe(FrameWatchBucket.MoverUpd))
#endif
            {
                SquadFollowGuard.BeforeMoverUpdate(mover);
                PatchRoles_DeadlandsPowers.BeforeMoverUpdate(ref boost, mover);
                runOriginal = SamuraiChoreoMotion.BeforeMoverUpdate(mover);
            }
            if (runOriginal) _origMoverUpdate(instance, methodInfo);
        }
        finally
        {
            if (boost.Applied)
            {
#if !ANDROID && BIE
                using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.MoverUpd);
#endif
                PatchRoles_DeadlandsPowers.RestoreMoverBoost(boost, mover);
            }
        }
    }

    private static void ArcherUpdateCallback(IntPtr instance, IntPtr methodInfo)
    {
        try { RunArcherUpdate(instance, methodInfo); }
        catch (Exception ex)
        {
            // Preserve Harmony's managed exception boundary before returning to Unity.
            try { KingdomEnhancedPlugin.Instance?.LogSource.LogError(ex); }
            catch { }
        }
    }

    private static void RunArcherUpdate(IntPtr instance, IntPtr methodInfo)
    {
#if ANDROID
        if (_origArcherUpdate == null) return;
        if (!NativeDetourHelper.AndroidCallbacksEnabled)
        {
            _origArcherUpdate(instance, methodInfo);
            return;
        }
#endif
        if (!_archerCache.TryGetValue(instance, out var archer))
            _archerCache.Add(instance, archer = new Archer(instance));

        try
        {
#if !ANDROID && BIE
            using (new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherUpd))
#endif
            {
                PatchArcher_Options.OnArcherObserved?.Invoke(archer);
                HeroArcherCombat.Observe(archer);
                PatchArcher_Options.OnArcherUpdateEnter(archer);
                PatchRoles_DeadlandsPowers.ArcherUpdatePrefix(archer);
            }
            _origArcherUpdate(instance, methodInfo);
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherUpd);
#endif
            PatchArcher_Options.OnArcherUpdateExit(archer);
        }
        catch (Exception ex)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherUpd);
#endif
            PatchArcher_Options.OnArcherUpdateFailed(archer, ex);
            throw;
        }
    }

    [HarmonyPatch(typeof(Archer), nameof(Archer.OnDisable))]
    private static class ArcherCacheBoundary
    {
        [HarmonyPrefix]
        private static void Prefix(Archer __instance)
        {
            if (_archerCache.Count != 0 && !ReferenceEquals(__instance, null))
                _archerCache.Remove(__instance.Pointer);
        }
    }
#else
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
#endif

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

#if !IL2CPP || (!BIE && !ANDROID)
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
#endif
}
#endif
