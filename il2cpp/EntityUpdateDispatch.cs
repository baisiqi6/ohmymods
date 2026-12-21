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
    internal static Action<Knight> ExternalKnightUpdatePrefix = null;
    internal static Action<Knight> ExternalKnightUpdatePostfix = null;
#if IL2CPP && (BIE || ANDROID)
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void MoverUpdateNative(IntPtr instance, IntPtr methodInfo);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ArcherUpdateNative(IntPtr instance, IntPtr methodInfo);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void KnightUpdateNative(IntPtr instance, IntPtr methodInfo);

    internal static readonly NativeDetourHelper.Target MoverTarget = new(typeof(Mover), "Update", typeof(void));
    internal static readonly NativeDetourHelper.Target ArcherTarget = new(typeof(Archer), "Update", typeof(void));
    private static readonly NativeDetourHelper.Target KnightTarget = new(typeof(Knight), "Update", typeof(void));
    private static MoverUpdateNative _origMoverUpdate;
    private static ArcherUpdateNative _origArcherUpdate;
    private static KnightUpdateNative _origKnightUpdate;
    private static bool _nativeTargetsResolved, _moverInstallAttempted;
    private static readonly Dictionary<IntPtr, Archer> _archerCache = new();
    private static readonly Dictionary<IntPtr, Knight> _knightCache = new();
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
        NotifyMoverDemand();
    }

#if ANDROID
    internal static void ResetForDeinitialize()
    {
        if (_harmony != null)
            PatchRoles_KnightStyle.KnightScaleApplied -= PatchRoles_DeadlandsPowers.ObserveKnightStyle;
        _harmony = null;
        _archerCache.Clear();
        _knightCache.Clear();
        PatchArcher_Options.ClearUpdateCaches();
    }
#endif

    private static bool HasMoverDemand => PatchRoles_DeadlandsPowers.ByMover.Count != 0
        || SquadFollowGuard.HasActiveLeases || SamuraiChoreoMotion.HasActiveYields
        || GreekScaleScope.HasMoverScaleDemand;

    // Ownership tables signal demand when their first receipt becomes active.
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
            _knightCache.Clear();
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
        NativeDetourHelper.ResolveTargets(KnightTarget);
        _nativeTargetsResolved = true;
        NativeDetourHelper.TryInstall<ArcherUpdateNative>(ArcherTarget, ArcherUpdateCallback, out _origArcherUpdate);
        NativeDetourHelper.TryInstall<KnightUpdateNative>(KnightTarget, KnightUpdateCallback, out _origKnightUpdate);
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
        GreekScaleScope.TryGetActiveScaleRequest(instance, out var scaleRequest);
        bool hasBeforeHandler = SquadFollowGuard.TryGetTrackedMover(instance, out var mover)
            || PatchRoles_DeadlandsPowers.TryGetTrackedMover(instance, out mover)
            || SamuraiChoreoMotion.TryGetTrackedMover(instance, out mover);
        if (!hasBeforeHandler && scaleRequest == null)
        {
#if !ANDROID && BIE
            if (PatchDiag_FrameWatch.RecordingCounters) PatchDiag_FrameWatch.RecordMoverUntrackedCall();
            if (census) PatchDiag_FrameWatch.ObserveMoverCensus(new Mover(instance));
#endif
            _origMoverUpdate(instance, methodInfo);
            return;
        }

#if !ANDROID && BIE
        if (census) PatchDiag_FrameWatch.ObserveMoverCensus(mover ?? scaleRequest?.Mover);
#endif
        if (hasBeforeHandler)
        {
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
                if (!runOriginal) return;
                _origMoverUpdate(instance, methodInfo);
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
        else _origMoverUpdate(instance, methodInfo);

        if (scaleRequest == null) return;
#if !ANDROID && BIE
        using var scaleProbe = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.MoverUpd);
#endif
        GreekScaleScope.MaintainFromDispatch(scaleRequest, instance);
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
        var observe = PatchArcher_Options.OnArcherObserved;
        bool needObserve = observe != null && (!ReferenceEquals(observe, WorldEntityRegistry.ObserveArcherDelegate)
            || WorldEntityRegistry.NeedsArcherObservation(instance));
        if (!needObserve && !HeroArcherCombat.WantsUpdateObservation
            && !PatchArcher_Options.WantsRateUpdate && !PatchArcher_Options.HasPendingTimerProbes
            && !PatchRoles_DeadlandsPowers.HasArcherUpdateWork)
        {
            _origArcherUpdate(instance, methodInfo);
            return;
        }

        if (!_archerCache.TryGetValue(instance, out var archer))
            _archerCache.Add(instance, archer = new Archer(instance));

        try
        {
#if !ANDROID && BIE
            using (new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherUpd))
#endif
            {
                if (needObserve) observe.Invoke(archer);
                if (HeroArcherCombat.WantsUpdateObservation) HeroArcherCombat.Observe(archer);
                if (PatchArcher_Options.WantsRateUpdate || HeroArcherCombat.WantsUpdateObservation)
                    PatchArcher_Options.OnArcherUpdateEnter(archer);
                if (PatchRoles_DeadlandsPowers.HasArcherUpdateWork)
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

    private static void KnightUpdateCallback(IntPtr instance, IntPtr methodInfo)
    {
        try { RunKnightUpdate(instance, methodInfo); }
        catch (Exception ex)
        {
            try { KingdomEnhancedPlugin.Instance?.LogSource.LogError(ex); }
            catch { }
        }
    }

    private static void RunKnightUpdate(IntPtr instance, IntPtr methodInfo)
    {
#if ANDROID
        if (_origKnightUpdate == null) return;
        if (!NativeDetourHelper.AndroidCallbacksEnabled)
        {
            _origKnightUpdate(instance, methodInfo);
            return;
        }
#endif
        if (!_knightCache.TryGetValue(instance, out var knight))
            _knightCache.Add(instance, knight = new Knight(instance));

#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.Probe(FrameWatchBucket.KnightUpd))
#endif
        {
            ExternalKnightUpdatePrefix?.Invoke(knight);
            PatchRoles_SamuraiPowerDash.OnKnightUpdatePrefix(knight);
            PatchRoles_DeadlandsPowers.KnightUpdatePrefix(knight);
        }
        _origKnightUpdate(instance, methodInfo);
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.KnightUpd);
#endif
        ExternalKnightUpdatePostfix?.Invoke(knight);
        PatchRoles_GreekFire.OnKnightUpdate(knight);
        PatchRoles_MedievalNorsePowers.ReconcileOnUpdate(knight);
        PatchRoles_SamuraiPowerDash.Tick(knight);
    }

    [HarmonyPatch(typeof(Knight), nameof(Knight.OnDisable))]
#if ANDROID
    // Android's explicit owner registration resolves this name by reflection.
    private static class KnightUpdate
#else
    private static class KnightCacheBoundary
#endif
    {
        [HarmonyPrefix]
        private static void Prefix(Knight __instance)
        {
            if (_knightCache.Count != 0 && !ReferenceEquals(__instance, null))
                _knightCache.Remove(__instance.Pointer);
        }
    }
#else
    private struct MoverState
    {
        internal bool Entered;
        internal PatchRoles_DeadlandsPowers.MoverBoost Boost;
        internal GreekScaleScope.Request ScaleRequest;
#if !(MONO && BIE6)
        internal IntPtr ScaleMoverPointer;
#endif
    }

    private static bool MoverPrefix(Mover __instance, out MoverState __state)
    {
        __state = default;
#if !ANDROID && BIE
        if (PatchDiag_FrameWatch.MoverCensusFrameActive)
            PatchDiag_FrameWatch.ObserveMoverCensus(__instance);
#endif
#if MONO && BIE6
        bool hasBeforeHandler = false;
        if (HasMoverDemand)
        {
            GreekScaleScope.TryGetActiveScaleRequest(__instance, out __state.ScaleRequest);
            hasBeforeHandler = SquadFollowGuard.IsTrackedMover(__instance)
                || PatchRoles_DeadlandsPowers.IsTrackedMover(__instance)
                || SamuraiChoreoMotion.IsTrackedMover(__instance);
        }
#elif MONO
        // The scale host fixture supplies pointer-based service doubles.
        IntPtr ptr = HasMoverDemand && __instance is not null ? __instance.Pointer : IntPtr.Zero;
        if (ptr != IntPtr.Zero && GreekScaleScope.TryGetActiveScaleRequest(ptr, out __state.ScaleRequest))
            __state.ScaleMoverPointer = ptr;
        bool hasBeforeHandler = ptr != IntPtr.Zero
            && (SquadFollowGuard.TryGetTrackedMover(ptr, out var trackedMover)
                || PatchRoles_DeadlandsPowers.ByMover.ContainsKey(ptr)
                || SamuraiChoreoMotion.TryGetTrackedMover(ptr, out trackedMover));
#endif
#if MONO
        if (!hasBeforeHandler)
        {
#if !ANDROID && BIE
            if (__state.ScaleRequest == null && PatchDiag_FrameWatch.RecordingCounters)
                PatchDiag_FrameWatch.RecordMoverUntrackedCall();
#endif
            return true;
        }
#endif
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.MoverUpd);
#endif
        __state.Entered = true;
        _moverDepth++;
        // The follow guard compares the original tuple, before the temporary speed boost.
        SquadFollowGuard.BeforeMoverUpdate(__instance);
        PatchRoles_DeadlandsPowers.BeforeMoverUpdate(ref __state.Boost, __instance);
        bool runOriginal = SamuraiChoreoMotion.BeforeMoverUpdate(__instance);
        if (!runOriginal) __state.ScaleRequest = null;
        return runOriginal;
    }

    private static void MoverPostfix(Mover __instance, ref MoverState __state)
    {
        if (!__state.Boost.Applied && __state.ScaleRequest == null)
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
        var scaleRequest = __state.ScaleRequest;
#if MONO && BIE6
        RestoreMover(__instance, ref __state);
        if (scaleRequest != null) GreekScaleScope.MaintainFromDispatch(scaleRequest, __instance);
#else
        IntPtr scaleMoverPointer = __state.ScaleMoverPointer;
        RestoreMover(__instance, ref __state);
        if (scaleRequest != null) GreekScaleScope.MaintainFromDispatch(scaleRequest, scaleMoverPointer, __instance);
#endif
    }

    private static void MoverFinalizer(Mover __instance, ref MoverState __state)
        => RestoreMover(__instance, ref __state); // Postfix handles success (including a skipped original).

    private static void RestoreMover(Mover mover, ref MoverState state)
    {
        if (!state.Entered)
        {
            if (state.ScaleRequest != null)
            {
                state.ScaleRequest = null;
#if !(MONO && BIE6)
                state.ScaleMoverPointer = default;
#endif
            }
            return;
        }
        var boost = state.Boost;
        state = default;
        try
        {
            if (boost.Applied) PatchRoles_DeadlandsPowers.RestoreMoverBoost(boost, mover);
        }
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
            ExternalKnightUpdatePrefix?.Invoke(__instance);
            PatchRoles_SamuraiPowerDash.OnKnightUpdatePrefix(__instance);
            PatchRoles_DeadlandsPowers.KnightUpdatePrefix(__instance);
        }

        [HarmonyPostfix]
        private static void Postfix(Knight __instance)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.KnightUpd);
#endif
            ExternalKnightUpdatePostfix?.Invoke(__instance);
            PatchRoles_GreekFire.OnKnightUpdate(__instance);
            PatchRoles_MedievalNorsePowers.ReconcileOnUpdate(__instance);
            PatchRoles_SamuraiPowerDash.Tick(__instance);
        }
    }

    [HarmonyPatch(typeof(Archer), "Update")]
    private static class ArcherUpdate
    {
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Prefix(Archer __instance, out bool __state)
        {
#if MONO
            var observe = PatchArcher_Options.OnArcherObserved;
            bool needObserve = observe != null && (!ReferenceEquals(observe, WorldEntityRegistry.ObserveArcherDelegate)
#if BIE6
                || WorldEntityRegistry.NeedsArcherObservation(__instance));
#else
                || WorldEntityRegistry.NeedsArcherObservation(MonoObjectIdentity.Key(__instance)));
#endif
            bool hero = HeroArcherCombat.WantsUpdateObservation;
            bool rate = PatchArcher_Options.WantsRateUpdate;
            bool deadlands = PatchRoles_DeadlandsPowers.HasArcherUpdateWork;
            __state = needObserve || hero || rate || deadlands || PatchArcher_Options.HasPendingTimerProbes;
            if (!__state) return;
#else
            __state = true;
#endif
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherUpd);
#endif
#if MONO
            if (needObserve) observe.Invoke(__instance);
            if (hero) HeroArcherCombat.Observe(__instance);
            if (rate || hero) PatchArcher_Options.OnArcherUpdateEnter(__instance);
            if (deadlands) PatchRoles_DeadlandsPowers.ArcherUpdatePrefix(__instance);
#else
            PatchArcher_Options.OnArcherObserved?.Invoke(__instance);
            HeroArcherCombat.Observe(__instance);
            PatchArcher_Options.OnArcherUpdateEnter(__instance);
            PatchRoles_DeadlandsPowers.ArcherUpdatePrefix(__instance);
#endif
        }

        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix(Archer __instance, bool __state)
        {
            if (!__state) return;
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherUpd);
#endif
            PatchArcher_Options.OnArcherUpdateExit(__instance);
        }

        [HarmonyFinalizer]
        private static void Finalizer(Archer __instance, Exception __exception, bool __state)
        {
            if (!__state) return;
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherUpd);
#endif
            PatchArcher_Options.OnArcherUpdateFailed(__instance, __exception);
        }
    }
#endif
}
#endif
