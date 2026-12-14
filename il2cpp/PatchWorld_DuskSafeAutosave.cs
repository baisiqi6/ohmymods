#if (IL2CPP || MONO) && (BIE || ANDROID)
using System;
using System.Collections.Generic;
#if ANDROID
using System.Runtime.InteropServices;
#endif
using HarmonyLib;
using static KingdomEnhancedMod.DuskSafeAutosavePolicy;
#if MONO
using GameRunRoutine = System.Object;
#elif ANDROID
using GameRunRoutine = Il2Cpp.Game.__Run_d__124;
#else
using GameRunRoutine = Game.__Run_d__124;
#endif

namespace KingdomEnhancedMod;

[HarmonyPatch]
internal static class PatchWorld_DuskSafeAutosave
{
    private static readonly HashSet<string> LoggedWarnings = new();
    private static State _policyState;
    private static bool _inLevelLoaded;
    private static GameRunRoutine _activeRun;
    private static bool _activeRunForceRetry;

#if ANDROID
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte GameCanSaveNative(IntPtr instance, IntPtr methodInfo);

    internal static readonly NativeDetourHelper.Target CanSaveTarget = new(typeof(Game), "get_CanSave", typeof(bool));
    private static GameCanSaveNative _origCanSave;
    private static bool _canSaveInstallAttempted;
#endif

    private struct RunScopeState
    {
        internal GameRunRoutine PreviousRun;
        internal bool PreviousForceRetry;
    }

    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.OnLevelLoaded))]
    [HarmonyPrefix]
    private static void EnterLevelLoaded(out bool __state)
    {
        __state = _inLevelLoaded;
        try
        {
            _inLevelLoaded = true;
            ResetState();
        }
        catch (Exception error) { LogOnce(nameof(EnterLevelLoaded), error); }
    }

    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.OnLevelLoaded))]
    [HarmonyPostfix]
    private static void SeedLoadedLevel(Kingdom __instance)
    {
        try
        {
            if (!Il2CppFastRead.IsLive(__instance)) return;
            var director = LiveDirector();
            if (!Il2CppFastRead.IsLive(director)) return;

            SeedOnLevelLoaded(ref _policyState, director.TotalDaysInReign, director.CurrentIslandDays,
                __instance.isDaytime, __instance.isSafe);
        }
        catch (Exception error) { LogOnce(nameof(SeedLoadedLevel), error); }
    }

    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.OnLevelLoaded))]
    [HarmonyFinalizer]
    private static void ExitLevelLoaded(bool __state)
    {
        try { _inLevelLoaded = __state; }
        catch (Exception error) { LogOnce(nameof(ExitLevelLoaded), error); }
    }

    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.CheckBecomeSafe))]
    [HarmonyPrefix]
    private static bool CheckBecomeSafe(Kingdom __instance)
    {
        try
        {
            if (_inLevelLoaded || ModConfig.Enabled?.Value != true || !Il2CppFastRead.HasWorldAuth()
                || !Il2CppFastRead.IsLive(__instance)) return true;

            var director = LiveDirector();
            if (!Il2CppFastRead.IsLive(director)) return true;

            return !ShouldBlockDuskBecomeSafe(true, true, false, __instance.isDaytime, __instance.isSafe,
                director.currentTime);
        }
        catch (Exception error)
        {
            LogOnce(nameof(CheckBecomeSafe), error);
            return true;
        }
    }

    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.BecomeUnsafe))]
    [HarmonyPostfix]
    private static void BecomeUnsafe(Kingdom __instance)
    {
        try
        {
            if (Il2CppFastRead.IsLive(__instance))
                RecordBecomeUnsafe(ref _policyState, __instance.isDaytime);
        }
        catch (Exception error) { LogOnce(nameof(BecomeUnsafe), error); }
    }

#if MONO
    [HarmonyPatch]
    private static class MonoRunPatch
    {
        [HarmonyTargetMethod]
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Game), "_Run");

        [HarmonyPrefix]
        private static void Prefix(GameRunRoutine __instance, out RunScopeState __state)
            => EnterGameRun(__instance, out __state);

        [HarmonyFinalizer]
        private static void Finalizer(RunScopeState __state) => ExitGameRun(__state);
    }
#else
    [HarmonyPatch(typeof(GameRunRoutine), nameof(GameRunRoutine.MoveNext))]
    [HarmonyPrefix]
#endif
    private static void EnterGameRun(GameRunRoutine __instance, out RunScopeState __state)
    {
        __state = new RunScopeState { PreviousRun = _activeRun, PreviousForceRetry = _activeRunForceRetry };
        try
        {
            _activeRun = __instance;
            var game = RunOwner(__instance);
            // The native run clears this flag before it calls CanSave.
            _activeRunForceRetry = Il2CppFastRead.IsLive(game) && game._forceRetrySave;
        }
        catch (Exception error)
        {
            _activeRun = null;
            _activeRunForceRetry = false;
            LogOnce(nameof(EnterGameRun), error);
        }
    }

#if !MONO
    [HarmonyPatch(typeof(GameRunRoutine), nameof(GameRunRoutine.MoveNext))]
    [HarmonyFinalizer]
#endif
    private static void ExitGameRun(RunScopeState __state)
    {
        try
        {
            _activeRun = __state.PreviousRun;
            _activeRunForceRetry = __state.PreviousForceRetry;
        }
        catch (Exception error) { LogOnce(nameof(ExitGameRun), error); }
    }

#if !ANDROID
    [HarmonyPatch(typeof(Game), nameof(Game.CanSave), MethodType.Getter)]
    [HarmonyPostfix]
    private static void CanSave(Game __instance, ref bool __result)
    {
        try
        {
            var run = _activeRun;
            if (!__result || run == null || !Il2CppFastRead.IsLive(__instance)) return;

            var game = RunOwner(run);
            bool inActiveRun = Il2CppFastRead.IsLive(game) && game.Pointer == __instance.Pointer;
            if (!inActiveRun || ModConfig.Enabled?.Value != true || !Il2CppFastRead.HasWorldAuth()) return;
            if (Coatsink.Common.Wait.client == null) return;

#if MONO
            bool safeMet = MonoStateMachineHelper.GetField<Coatsink.Common.Wait>(run, "<waitForSave>5__11").met;
            bool saveNowMet = MonoStateMachineHelper.GetField<Coatsink.Common.Wait>(run, "<saveNow>5__12").met;
#else
            bool safeMet = run._waitForSave_5__11.met;
            bool saveNowMet = run._saveNow_5__12.met;
#endif
            bool forceRetry = _activeRunForceRetry;
            if (!IsPureSafeAutosaveTrigger(inActiveRun, __result, safeMet, saveNowMet, forceRetry)) return;

            var director = LiveDirector();
            if (!Il2CppFastRead.IsLive(director)) return;

            if (!EvaluatePureSafeAutosave(ref _policyState, true, true,
                    director.TotalDaysInReign, director.CurrentIslandDays))
                __result = false;
        }
        catch (Exception error) { LogOnce(nameof(CanSave), error); }
    }
#endif

#if ANDROID
    internal static void InstallNativeDetours()
    {
        if (_canSaveInstallAttempted) return;
        _canSaveInstallAttempted = true;
        NativeDetourHelper.TryInstall<GameCanSaveNative>(CanSaveTarget, CanSaveCallback, out _origCanSave);
    }

    private static byte CanSaveCallback(IntPtr instance, IntPtr methodInfo)
    {
        byte nativeResult = 0;
        try
        {
            if (_origCanSave == null) return 0;
            // ARM64 callers may leave x0 unset because the native getter never reads this.
            nativeResult = _origCanSave(instance, methodInfo);
            if (nativeResult == 0 || !NativeDetourHelper.AndroidCallbacksEnabled)
                return nativeResult;
            return ShouldAllowCanSave() ? nativeResult : (byte)0;
        }
        catch (Exception error)
        {
            LogOnce(nameof(CanSaveCallback), error);
            return nativeResult;
        }
    }

    private static bool ShouldAllowCanSave()
    {
        var run = _activeRun;
        var game = RunOwner(run);
        bool inActiveRun = Il2CppFastRead.IsLive(game);
        if (!inActiveRun || ModConfig.Enabled?.Value != true || !Il2CppFastRead.HasWorldAuth()) return true;
        if (Coatsink.Common.Wait.client == null) return true;

        bool safeMet = run._waitForSave_5__11.met;
        bool saveNowMet = run._saveNow_5__12.met;
        bool forceRetry = _activeRunForceRetry;
        if (!IsPureSafeAutosaveTrigger(inActiveRun, true, safeMet, saveNowMet, forceRetry)) return true;

        var director = LiveDirector();
        if (!Il2CppFastRead.IsLive(director)) return true;

        return EvaluatePureSafeAutosave(ref _policyState, true, true,
            director.TotalDaysInReign, director.CurrentIslandDays);
    }
#endif

    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.OnDisable))]
    [HarmonyPrefix]
    private static void KingdomDisabled()
    {
        try { ResetState(); }
        catch (Exception error) { LogOnce(nameof(KingdomDisabled), error); }
    }

    [HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
    [HarmonyPrefix]
    private static void PrepareUnload()
    {
        try { ResetState(); }
        catch (Exception error) { LogOnce(nameof(PrepareUnload), error); }
    }

    private static Game RunOwner(GameRunRoutine run)
#if MONO
        => run == null ? null : MonoStateMachineHelper.GetField<Game>(run, "<>4__this");
#else
        => run?.__4__this;
#endif

    private static void ResetState() => _policyState = default;

#if ANDROID
    internal static void ResetForDeinitialize()
    {
        _policyState = default;
        _inLevelLoaded = false;
        _activeRun = null;
        _activeRunForceRetry = false;
    }
#endif

    private static Director LiveDirector()
    {
        var managers = Il2CppFastRead.ManagersInst();
        return Il2CppFastRead.IsLive(managers) ? managers.director : null;
    }

    private static void LogOnce(string operation, Exception error)
    {
        try
        {
            if (LoggedWarnings.Add(operation))
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[DuskSafeAutosave] {operation}: {error.Message}");
        }
        catch (Exception) { }
    }
}
#endif
