using System;
#if BIE
using System.Collections;
using System.Collections.Generic;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class AnubisFlailPolicy
{
    internal const int FlailOfAnubisItemType = 11;
    internal const float OriginalCooldownSeconds = 60f;
    internal const float MinCooldownMultiplier = 0.2f;
    internal const float MaxCooldownMultiplier = 1f;
    internal const string AnubisWarriorPrefix = "Anubis_Warrior_egypt";
    internal const int SupplementalSquadCount = 4;
    internal const int ArchersPerSquad = 4;
    internal const int NorseDurationSeconds = 30;

    internal static bool IsFlailOfAnubisDescriptor(int itemType, string vanguardPrefabName, int biomeIndex)
        => biomeIndex == WorldShopPlan.EgyptBiomeIndex && itemType == FlailOfAnubisItemType
            && !string.IsNullOrEmpty(vanguardPrefabName)
            && vanguardPrefabName.StartsWith(AnubisWarriorPrefix, StringComparison.Ordinal);

    internal static float NormalizeCooldownMultiplier(float raw)
        => float.IsFinite(raw) ? Math.Clamp(raw, MinCooldownMultiplier, MaxCooldownMultiplier) : 1f;

    internal static float ComputeEffectiveCooldown(bool modEnabled, float multiplier)
        => modEnabled ? OriginalCooldownSeconds * NormalizeCooldownMultiplier(multiplier) : OriginalCooldownSeconds;

    internal static bool IsGreeceSquad(int squadIndex) => squadIndex >= 0 && squadIndex < 2;

    internal static int GetSquadDurationSeconds(int squadIndex)
        => IsGreeceSquad(squadIndex) ? 0 : NorseDurationSeconds;

    internal static float ComputeSpawnOffsetX(int squadIndex, int memberIndex, float facing)
    {
        float squadOffset = 1.5f - squadIndex * 1.35f;
        float memberOffset = memberIndex <= 0 ? 0f : memberIndex * 0.28f;
        return (squadOffset - memberOffset) * (facing >= 0f ? 1f : -1f);
    }
}

#if BIE
internal static class PatchDivine_AnubisFlail
{
    private static readonly Dictionary<IntPtr, int> Generations = new();
    private static int _nextGeneration;
    private static bool _loggedPoolsNotReady;
    private static bool _loggedSpawnFailure;

    internal static bool IsEgyptFlail(HelsHead flail)
    {
        var biome = BiomeHolder.Inst;
        if (flail == null || biome == null || biome.BiomeIndex != WorldShopPlan.EgyptBiomeIndex) return false;
        var vanguard = flail._vanguardPrefab;
        return vanguard != null && vanguard.gameObject != null && AnubisFlailPolicy.IsFlailOfAnubisDescriptor(
            (int)flail.itemType, vanguard.gameObject.name, biome.BiomeIndex);
    }

    internal static void ApplyCooldownProfile(HelsHead flail)
    {
        flail._itemCooldown = AnubisFlailPolicy.ComputeEffectiveCooldown(
            ModConfig.Enabled.Value, ModConfig.FlailOfAnubisCooldownMultiplier.Value);
    }

    internal static void OnCooldownSettingsChanged(object sender, EventArgs e)
    {
        try
        {
            if (ReferenceEquals(sender, ModConfig.Enabled) && ModConfig.Enabled.Value)
                PatchDivine_GhostSquads.EnsurePools();

            foreach (HelsHead flail in UnityEngine.Object.FindObjectsOfType<HelsHead>())
            {
                if (IsEgyptFlail(flail)) ApplyCooldownProfile(flail);
            }
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                "[AnubisFlail] Could not refresh cooldown on equipped flails: " + error.Message);
        }
    }

    internal static void AfterTriggerItemAbility(HelsHead flail)
    {
        if (!ModConfig.Enabled.Value || flail == null || flail.gameObject == null
            || !flail.gameObject.activeInHierarchy || !IsEgyptFlail(flail))
            return;

        // Register deterministic Egypt pools on both host and client before the authority gate.
        PatchDivine_GhostSquads.EnsurePools();
        if (!CanSpawn(flail) || flail.TryCast<IGhostHolder>() == null) return;

        if (!PatchDivine_GhostSquads.EgyptPoolsReady())
        {
            if (!_loggedPoolsNotReady)
            {
                _loggedPoolsNotReady = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                    "[AnubisFlail] Supplemental ghost pools were not ready at activation");
            }
            return;
        }

        int generation = unchecked(++_nextGeneration);
        Generations[flail.Pointer] = generation;
        flail.StartCoroutine(SpawnSupplementalSquads(flail, generation).WrapToIl2Cpp());
    }

    internal static void InvalidateGeneration(HelsHead flail)
    {
        ClearGeneration(flail);
    }

    internal static void ClearGeneration(HelsHead flail)
    {
        if (flail != null) Generations.Remove(flail.Pointer);
    }

    private static bool CanSpawn(HelsHead flail)
        => ModConfig.Enabled.Value && NetworkBigBoss.HasWorldAuth
            && flail != null && flail.gameObject != null && flail.gameObject.activeInHierarchy
            && flail._player != null && flail._activeGhosts != null;

    private static bool CanContinue(HelsHead flail, int generation)
        => CanSpawn(flail) && BiomeHolder.Inst != null && BiomeHolder.Inst.BiomeIndex == WorldShopPlan.EgyptBiomeIndex
            && Generations.TryGetValue(flail.Pointer, out int current) && current == generation;

    private static IEnumerator SpawnSupplementalSquads(HelsHead flail, int generation)
    {
        // Give the native summon its first frame. Each supplement has its own formation.
        yield return null;
        if (!CanContinue(flail, generation)) yield break;
        IGhostHolder holder = flail.TryCast<IGhostHolder>();
        if (holder == null || !PatchDivine_GhostSquads.TryGetEgyptSquadPrefabs(
                out var greeceLeader, out var greeceArcher, out var norseLeader, out var norseArcher))
            yield break;

        for (int squadIndex = 0; squadIndex < AnubisFlailPolicy.SupplementalSquadCount; squadIndex++)
        {
            bool greece = AnubisFlailPolicy.IsGreeceSquad(squadIndex);
            GameObject leaderPrefab = greece ? greeceLeader.gameObject : norseLeader.gameObject;
            GameObject archerPrefab = greece ? greeceArcher.gameObject : norseArcher.gameObject;
            int duration = AnubisFlailPolicy.GetSquadDurationSeconds(squadIndex);
            WarriorGhostLeader leader = null;
            for (int member = 0; member <= AnubisFlailPolicy.ArchersPerSquad; member++)
            {
                if (!CanContinue(flail, generation)) yield break;
                GameObject prefab = member == 0 ? leaderPrefab : archerPrefab;
                if (!SpawnGhost(flail, holder, prefab, squadIndex, member, duration, ref leader))
                    yield break;
                yield return null;
            }
        }

        if (CanContinue(flail, generation))
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                "[AnubisFlail] Supplement completed: leaders=4 archers=16 (2 Greece 60s / 2 Norse 30s)"
                + " activeTotal=" + flail._activeGhosts.Count);
        }
    }

    private static bool SpawnGhost(
        HelsHead flail, IGhostHolder holder, GameObject prefab, int squadIndex,
        int memberIndex, int duration, ref WarriorGhostLeader leader)
    {
        try
        {
            Vector3 position = flail.transform.position;
            position.x += AnubisFlailPolicy.ComputeSpawnOffsetX(
                squadIndex, memberIndex, flail._player.transform.localScale.x);
            GameObject spawned = Pool.SpawnGO(
                prefab, position, Quaternion.identity, null, false, false, true);
            HelsGhost ghost = spawned != null ? spawned.GetComponent<HelsGhost>() : null;
            if (ghost == null)
                throw new InvalidOperationException("Pool.SpawnGO returned an invalid ghost");

            ghost.GhostHolder = holder;
            ghost.Summoner = flail._player;
            if (duration > 0) ghost.Duration = duration;
            ghost.StartDeathCountdown();
            flail._activeGhosts.Add(ghost);
            ghost.AddToFormation(ref leader);
            if (leader == null)
                throw new InvalidOperationException("Supplemental squad has no formation leader");
            return true;
        }
        catch (Exception error)
        {
            if (!_loggedSpawnFailure)
            {
                _loggedSpawnFailure = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                    "[AnubisFlail] Supplemental ghost spawn failed: " + error);
            }
            return false;
        }
    }
}

[HarmonyPatch(typeof(ItemOfPower), nameof(ItemOfPower.OnEnable))]
internal static class ItemOfPower_AnubisFlailCooldown_Patch
{
    [HarmonyPostfix]
    private static void Postfix(ItemOfPower __instance)
    {
        try
        {
            HelsHead flail = __instance != null ? __instance.TryCast<HelsHead>() : null;
            if (PatchDivine_AnubisFlail.IsEgyptFlail(flail))
                PatchDivine_AnubisFlail.ApplyCooldownProfile(flail);
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[AnubisFlail] OnEnable cooldown sync failed: " + error);
        }
    }
}

[HarmonyPatch(typeof(HelsHead), nameof(HelsHead.TriggerItemAbility))]
internal static class HelsHead_AnubisFlailTrigger_Patch
{
    [HarmonyPrefix]
    private static void Prefix(HelsHead __instance)
    {
        try
        {
            if (PatchDivine_AnubisFlail.IsEgyptFlail(__instance))
                PatchDivine_AnubisFlail.ApplyCooldownProfile(__instance);
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[AnubisFlail] Trigger cooldown sync failed: " + error);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(HelsHead __instance)
    {
        try
        {
            PatchDivine_AnubisFlail.AfterTriggerItemAbility(__instance);
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[AnubisFlail] Trigger supplement start failed: " + error);
        }
    }
}

[HarmonyPatch(typeof(HelsHead), nameof(HelsHead.DespawnUnits))]
internal static class HelsHead_AnubisFlailDespawn_Patch
{
    [HarmonyPrefix]
    private static void Prefix(HelsHead __instance)
    {
        try { PatchDivine_AnubisFlail.InvalidateGeneration(__instance); }
        catch { }
    }
}

[HarmonyPatch(typeof(HelsHead), nameof(HelsHead.OnDisable))]
internal static class HelsHead_AnubisFlailDisable_Patch
{
    [HarmonyPrefix]
    private static void Prefix(HelsHead __instance)
    {
        try { PatchDivine_AnubisFlail.ClearGeneration(__instance); }
        catch { }
    }
}
#endif
