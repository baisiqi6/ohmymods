using System;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// Adds a configurable flat gem bonus when opening unopened native gem chests across all worlds.
/// Native Chest._SpillCurrency_d__26.MoveNext() computes _numToDrop_5__2 = RoundToInt(currencyAmount * incomeMultiplier)
/// on state 1, zeroes currencyAmount, and drops gems in a loop; when the rounded native total is 1, native exits
/// directly to state 3 (empty fade) without yielding state 2. For nativeTotal == 1 we temporarily seed currencyAmount
/// just high enough to enter state 2 (restored on skip/exception), then apply the exact remaining delta in Postfix.
/// </summary>
#if MONO
[HarmonyPatch]
#else
[HarmonyPatch(typeof(Chest._SpillCurrency_d__26), nameof(Chest._SpillCurrency_d__26.MoveNext))]
#endif
internal static class PatchEconomy_GemChestBonus
{
    private const string MountIslandGemChestPrefix = "KEM.MountIslandGems.v1/";
    private static bool _faultLogged;

    internal struct SpillBonusState
    {
        internal Chest Chest;
        internal int OriginalAmount;
        internal int SeedAmount;
        internal int PostfixDelta;
        internal bool ModifiedAmount;
    }

#if MONO
    [HarmonyTargetMethod]
    private static System.Reflection.MethodBase TargetMethod()
        => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Chest), nameof(Chest.SpillCurrency));

    [HarmonyPrefix]
    internal static void Prefix(object __instance, out SpillBonusState __state)
#else
    [HarmonyPrefix]
    internal static void Prefix(Chest._SpillCurrency_d__26 __instance, out SpillBonusState __state)
#endif
    {
        __state = default;
        try
        {
            if (ModConfig.Enabled == null || !ModConfig.Enabled.Value) return;
            if (ModConfig.NativeGemChestBonus == null) return;
            int bonus = Math.Clamp(ModConfig.NativeGemChestBonus.Value, 0, ModConfig.MaxNativeGemChestBonus);
            if (bonus <= 0 || !NetworkBigBoss.HasWorldAuth) return;
#if MONO
            if (__instance == null || MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") != 1) return;
            var chest = MonoStateMachineHelper.GetField<Chest>(__instance, "<>4__this");
#else
            if (__instance == null || __instance.__1__state != 1) return;
            Chest chest = __instance.__4__this;
#endif
            if (chest == null || chest.currencyType != CurrencyType.Gems || chest.currencyAmount <= 0) return;
            GameObject go = chest.gameObject;
            if (go == null) return;
            string name = go.name;
            if (name != null && name.StartsWith(MountIslandGemChestPrefix, StringComparison.Ordinal)) return;
            if (name != null && name.StartsWith("KEM.PerIslandModGems.v1/", StringComparison.Ordinal)) return;

            if (!TryReadIncomeMultiplier(out float mult)) return;
            if (float.IsNaN(mult) || float.IsInfinity(mult) || mult <= 0f) return;

            int originalAmount = chest.currencyAmount;
            double scaled = (double)originalAmount * mult;
            if (scaled > int.MaxValue - bonus) return;
            int nativeTotal = Mathf.RoundToInt(originalAmount * mult);
            if (nativeTotal < 0) return;

            if (nativeTotal >= 2)
            {
                __state = new SpillBonusState { PostfixDelta = bonus };
                return;
            }

            // nativeTotal is 0 or 1: seed currencyAmount minimally so native state 1 drops the target count (or yields state 2).
            int targetTotal = nativeTotal + bonus;
            int minSeedTotal = targetTotal == 1 ? 1 : 2;
            double minSeed = (minSeedTotal - 0.5) / mult;
            if (minSeed >= int.MaxValue) return;
            int seed = Math.Max(originalAmount + 1, (int)Math.Ceiling(minSeed));
            while (seed < int.MaxValue && Mathf.RoundToInt(seed * mult) < minSeedTotal) seed++;
            int seededTotal = Mathf.RoundToInt(seed * mult);
            if (seededTotal < minSeedTotal) return;

            chest.currencyAmount = seed;
            __state = new SpillBonusState
            {
                Chest = chest,
                OriginalAmount = originalAmount,
                SeedAmount = seed,
                PostfixDelta = targetTotal - seededTotal,
                ModifiedAmount = true
            };
        }
        catch (Exception e)
        {
            LogFaultOnce(e);
        }
    }

    [HarmonyPostfix]
#if MONO
    internal static void Postfix(object __instance, bool __runOriginal, SpillBonusState __state)
#else
    internal static void Postfix(Chest._SpillCurrency_d__26 __instance, bool __runOriginal, SpillBonusState __state)
#endif
    {
        try
        {
            if (!__runOriginal)
            {
                RestoreSeededAmount(__state);
                return;
            }
#if MONO
            if (__state.PostfixDelta == 0 || __instance == null
                || MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") != 2) return;
            int remaining = MonoStateMachineHelper.GetField<int>(__instance, "<numToDrop>5__2");
            MonoStateMachineHelper.SetField(__instance, "<numToDrop>5__2", remaining + __state.PostfixDelta);
#else
            if (__instance == null || __instance.__1__state != 2 || __state.PostfixDelta == 0) return;
            __instance._numToDrop_5__2 += __state.PostfixDelta;
#endif
        }
        catch (Exception e)
        {
            LogFaultOnce(e);
        }
    }

    [HarmonyFinalizer]
    internal static Exception Finalizer(Exception __exception, SpillBonusState __state)
    {
        if (__exception != null)
        {
            try { RestoreSeededAmount(__state); }
            catch (Exception e) { LogFaultOnce(e); }
        }
        return __exception;
    }

    private static void RestoreSeededAmount(SpillBonusState state)
    {
        if (state.ModifiedAmount && state.Chest != null && state.Chest.currencyAmount == state.SeedAmount)
            state.Chest.currencyAmount = state.OriginalAmount;
    }

    private static bool TryReadIncomeMultiplier(out float multiplier)
    {
        multiplier = 1f;
        Managers managers = Managers.Inst;
        if (managers == null || managers.game == null || managers.game.currentLevelConfig == null) return false;
        multiplier = managers.game.currentLevelConfig.incomeMultiplier;
        return true;
    }

    private static void LogFaultOnce(Exception e)
    {
        if (_faultLogged) return;
        _faultLogged = true;
        KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning($"[GemChestBonus] {e}");
    }
}
