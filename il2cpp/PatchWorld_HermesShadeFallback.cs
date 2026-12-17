using System;
using HarmonyLib;
#if ANDROID
using Il2CppCoatsink.Common;
using BiomeHolder = Il2Cpp.BiomeHolder;
using ChallengeData = Il2Cpp.ChallengeData;
using CurrencyConfig = Il2Cpp.CurrencyConfig;
using GameObject = UnityEngine.GameObject;
using HermesDock = Il2Cpp.HermesDock;
using HermesShade = Il2Cpp.HermesShade;
using Kingdom = Il2Cpp.Kingdom;
using QuestManager = Il2Cpp.QuestManager;
using QuestType = Il2Cpp.QuestType;
using Wallet = Il2Cpp.Wallet;
#else
using Coatsink.Common;
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class PatchWorld_HermesShadeFallback
{
    private static HermesDock _activeDock;

    [HarmonyPatch(typeof(HermesDock), "Init")]
    internal static class InitDockPatch
    {
        [HarmonyPostfix]
        internal static void Postfix(HermesDock __instance)
        {
            if (__instance != null) _activeDock = __instance;
        }
    }

    [HarmonyPatch(typeof(HermesDock), "OnDisable")]
    internal static class DisableDockPatch
    {
        [HarmonyPostfix]
        internal static void Postfix(HermesDock __instance)
        {
            if (_activeDock == __instance) _activeDock = null;
        }
    }

    private static bool TryReadLiveDock(out int totalCost, out int collectedSouls, bool clearInactiveDock)
    {
        try
        {
            var dock = _activeDock;
            if (dock != null && dock.gameObject != null && dock.gameObject.activeInHierarchy)
            {
                totalCost = dock._totalCharonArrivalCost;
                collectedSouls = dock._collectedSouls;
                return true;
            }
        }
        catch (Exception)
        {
        }

        if (clearInactiveDock) _activeDock = null;
        totalCost = default;
        collectedSouls = default;
        return false;
    }

    private static int GetPurseRefillTarget(Kingdom kingdom, out int collectedSouls, bool clearInactiveDock)
    {
        if (!TryReadLiveDock(out int totalCost, out collectedSouls, clearInactiveDock))
            totalCost = HermesShadeProtectionPolicy.DefaultHermesSoulCount;
        int p2Shades = (Managers.COOP_ENABLED || NetworkBigBoss.IsOnline)
            ? kingdom.GetPlayer(1)?.wallet?.GetCurrency(CurrencyType.Shades) ?? 0 : 0;
        return HermesShadeProtectionPolicy.ComputePurseRefillTarget(totalCost, collectedSouls, p2Shades);
    }

    internal static string GetPurseRefillLabel()
    {
        try
        {
            var managers = Managers.Inst;
            if (managers?.game?.InPlayableState != true)
                return "一键补齐";
            if (ChallengeData.Current != null)
                return "挑战不可用";
            var biome = BiomeHolder.Inst;
            if (biome == null || biome.BiomeIndex != BiomeHolder.GreeceBiomeIndex || !NetworkBigBoss.HasWorldAuth)
                return "一键补齐";

            Kingdom kingdom = managers.kingdom;
            Wallet p1Wallet = kingdom?.GetPlayer(0)?.wallet;
            if (p1Wallet == null) return "一键补齐";

            bool questCompleted = QuestManager.GetQuestCompleted(QuestType.Hermes);
            int questStep = QuestManager.GetQuestStep(QuestType.Hermes);
            if (!HermesShadeProtectionPolicy.ShouldAllowPurseRefill(true, true, questCompleted, questStep))
                return "已交付";

            int target = GetPurseRefillTarget(kingdom, out _, clearInactiveDock: false);
            int current = p1Wallet.GetCurrency(CurrencyType.Shades);
            return (current >= target ? "已满 " : "补齐 ") + current + "/" + target;
        }
        catch (Exception)
        {
            return "一键补齐";
        }
    }

    internal static void RefillPurseShades()
    {
        try
        {
            if (ModConfig.Enabled?.Value != true) return;
            var managers = Managers.Inst;
            if (managers?.game?.InPlayableState != true || ChallengeData.Current != null) return;
            var biome = BiomeHolder.Inst;
            if (biome == null || biome.BiomeIndex != BiomeHolder.GreeceBiomeIndex || !NetworkBigBoss.HasWorldAuth)
                return;

            Kingdom kingdom = managers.kingdom;
            if (kingdom == null) return;
            Wallet p1Wallet = kingdom.GetPlayer(0)?.wallet;
            if (p1Wallet == null) return;

            bool questCompleted = QuestManager.GetQuestCompleted(QuestType.Hermes);
            int questStep = QuestManager.GetQuestStep(QuestType.Hermes);
            if (!HermesShadeProtectionPolicy.ShouldAllowPurseRefill(true, true, questCompleted, questStep))
                return;

            int target = GetPurseRefillTarget(kingdom, out int collectedSouls, clearInactiveDock: true);
            int before = p1Wallet.GetCurrency(CurrencyType.Shades);
            if (before < target) p1Wallet.SetCurrency(CurrencyType.Shades, target);

            int targetStep = HermesShadeProtectionPolicy.ResolveRefillQuestStep(
                QuestManager.GetQuestStarted(QuestType.Hermes), questStep);
            if (targetStep != questStep)
            {
                QuestManager.SetQuestStep(QuestType.Hermes, targetStep);
                HermesShade.OnAllShadesCollected?.Invoke();
            }

            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                $"[HermesShadeRefill] P1 shades {before}->{Math.Max(before, target)} (dockCollected={collectedSouls}, questStep={questStep}->{targetStep})");
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }

    internal struct SpawnState
    {
        internal bool Active;
        internal int BeforeCount;
        internal GameObject OriginalPrefab;
        internal bool Swapped;
    }

    [HarmonyPatch(typeof(HermesDock), "SpawnHermesShade")]
    internal static class SpawnHermesShadePatch
    {
        [HarmonyPrefix]
        internal static void Prefix(HermesDock __instance, out SpawnState __state)
        {
            __state = default;
            if (ModConfig.Enabled?.Value != true || __instance == null) return;

            var managers = Managers.Inst;
            __state.Active = true;
            __state.BeforeCount = managers?.kingdom?.HermesShades?.Count ?? 0;
            if (managers?.currency?.TryGetData(CurrencyType.Shades, out CurrencyConfig config) != true) return;

            GameObject forcedPrefab = config?.GameLossPrefab;
            GameObject originalPrefab = __instance._hermesShadePrefab;
            if (forcedPrefab == null || forcedPrefab == originalPrefab) return;

            __state.OriginalPrefab = originalPrefab;
            __state.Swapped = true;
            __instance._hermesShadePrefab = forcedPrefab;
        }

        [HarmonyPostfix]
        internal static void Postfix(HermesDock __instance, SpawnState __state)
        {
            if (!__state.Active) return;
            var shades = Managers.Inst?.kingdom?.HermesShades;
            if (shades == null) return;

            for (int i = Math.Max(0, __state.BeforeCount); i < shades.Count; i++)
            {
                HermesShade shade = shades[i];
                if (shade != null) shade._remainWhenAllCollected = true;
            }
        }

        [HarmonyFinalizer]
        internal static Exception Finalizer(Exception __exception, HermesDock __instance, SpawnState __state)
        {
            if (__state.Swapped && __instance != null)
            {
                try
                {
                    __instance._hermesShadePrefab = __state.OriginalPrefab;
                }
                catch (Exception e)
                {
                    KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
                }
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(HermesDock), "TrySpawnMissingShades")]
    internal static class TrySpawnMissingShadesPatch
    {
        [HarmonyPostfix]
        internal static void Postfix(HermesDock __instance)
        {
            if (ModConfig.Enabled?.Value != true || __instance == null) return;
            if (!HermesShadeProtectionPolicy.ShouldRunEmergencyDockFallback(NetworkBigBoss.HasWorldAuth,
                QuestManager.GetQuestCompleted(QuestType.Hermes), QuestManager.GetQuestStep(QuestType.Hermes))) return;

            Kingdom kingdom = Managers.Inst?.kingdom;
            if (kingdom == null) return;

            int p1 = kingdom.GetPlayer(0)?.wallet?.GetCurrency(CurrencyType.Shades) ?? 0;
            int p2 = (Managers.COOP_ENABLED || NetworkBigBoss.IsOnline)
                ? (kingdom.GetPlayer(1)?.wallet?.GetCurrency(CurrencyType.Shades) ?? 0) : 0;
            int missing = HermesShadeProtectionPolicy.ComputeMissingDockShades(
                __instance._totalCharonArrivalCost, __instance._collectedSouls, p1, p2,
                kingdom.UncollectedHermesShadesCount);
            for (int i = 0; i < missing; i++)
            {
                float positionX = __instance.transform.position.x
                    + __instance._shadeSpawnArea.Random() * __instance.transform.lossyScale.x;
                __instance.SpawnHermesShade(positionX, -1);
            }
        }
    }
}
