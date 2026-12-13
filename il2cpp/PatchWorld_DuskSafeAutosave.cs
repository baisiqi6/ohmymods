#if IL2CPP && (BIE || ANDROID)
using System;
using System.Collections.Generic;
using HarmonyLib;
using static KingdomEnhancedMod.DuskSafeAutosavePolicy;

namespace KingdomEnhancedMod;

[HarmonyPatch]
internal static class PatchWorld_DuskSafeAutosave
{
    private static readonly HashSet<string> LoggedWarnings = new();
    private static State _policyState;
    private static bool _inLevelLoaded;
    private static Game.__Run_d__124 _activeRun;
    private static bool _activeRunForceRetry;

    private struct RunScopeState
    {
        internal Game.__Run_d__124 PreviousRun;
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

    [HarmonyPatch(typeof(Game.__Run_d__124), nameof(Game.__Run_d__124.MoveNext))]
    [HarmonyPrefix]
    private static void EnterGameRun(Game.__Run_d__124 __instance, out RunScopeState __state)
    {
        __state = new RunScopeState { PreviousRun = _activeRun, PreviousForceRetry = _activeRunForceRetry };
        try
        {
            _activeRun = __instance;
            var game = __instance?.__4__this;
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

    [HarmonyPatch(typeof(Game.__Run_d__124), nameof(Game.__Run_d__124.MoveNext))]
    [HarmonyFinalizer]
    private static void ExitGameRun(RunScopeState __state)
    {
        try
        {
            _activeRun = __state.PreviousRun;
            _activeRunForceRetry = __state.PreviousForceRetry;
        }
        catch (Exception error) { LogOnce(nameof(ExitGameRun), error); }
    }

    [HarmonyPatch(typeof(Game), nameof(Game.CanSave), MethodType.Getter)]
    [HarmonyPostfix]
    private static void CanSave(Game __instance, ref bool __result)
    {
        try
        {
            var run = _activeRun;
            if (!__result || run == null || !Il2CppFastRead.IsLive(__instance)) return;

            var game = run.__4__this;
            bool inActiveRun = Il2CppFastRead.IsLive(game) && game.Pointer == __instance.Pointer;
            if (!inActiveRun || ModConfig.Enabled?.Value != true || !Il2CppFastRead.HasWorldAuth()) return;
            if (Coatsink.Common.Wait.client == null) return;

            bool safeMet = run._waitForSave_5__11.met;
            bool saveNowMet = run._saveNow_5__12.met;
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
