using System;
#if BIE || (ANDROID && (KTC_GAME_248 || KTC_GAME_250))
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
    internal const int AnubisWarriorDurationSeconds = 25;
    internal const int OriginalWarriorCount = 4;
    internal const int MinWarriorCount = 0;
    internal const int MaxWarriorCount = 16;
    internal const int DefaultGreeceSquadCount = 2;
    internal const int DefaultNorseSquadCount = 2;
    internal const int MinSquadCount = 0;
    internal const int MaxSquadCount = 4;
    internal const int SupplementalSquadCount = DefaultGreeceSquadCount + DefaultNorseSquadCount;
    internal const int ArchersPerSquad = 4;
    internal const int NorseDurationSeconds = 30;

    internal static bool IsFlailOfAnubisDescriptor(int itemType, string vanguardPrefabName, int biomeIndex,
        bool allowForeign = false)
        => (biomeIndex == WorldShopPlan.EgyptBiomeIndex || allowForeign && biomeIndex is 3 or 5)
            && itemType == FlailOfAnubisItemType
            && !string.IsNullOrEmpty(vanguardPrefabName)
            && vanguardPrefabName.StartsWith(AnubisWarriorPrefix, StringComparison.Ordinal);

    internal static float NormalizeCooldownMultiplier(float raw)
        => float.IsFinite(raw) ? Math.Clamp(raw, MinCooldownMultiplier, MaxCooldownMultiplier) : 1f;

    internal static float ComputeEffectiveCooldown(bool modEnabled, float multiplier)
        => modEnabled ? OriginalCooldownSeconds * NormalizeCooldownMultiplier(multiplier) : OriginalCooldownSeconds;

    internal static int NormalizeWarriorCount(int raw) => Math.Clamp(raw, MinWarriorCount, MaxWarriorCount);

    internal static int ComputeEffectiveWarriorCount(bool modEnabled, int configured)
        => modEnabled ? NormalizeWarriorCount(configured) : OriginalWarriorCount;

    internal static int NormalizeSquadCount(int raw) => Math.Clamp(raw, MinSquadCount, MaxSquadCount);

    internal static bool IsGreeceSquad(int squadIndex, int greeceSquadCount)
        => squadIndex < greeceSquadCount;

    internal static int GetSquadDurationSeconds(int squadIndex, int greeceSquadCount)
        => IsGreeceSquad(squadIndex, greeceSquadCount) ? 0 : NorseDurationSeconds;

    internal static bool IsGreeceSquad(int squadIndex)
        => squadIndex >= 0 && IsGreeceSquad(squadIndex, DefaultGreeceSquadCount);

    internal static int GetSquadDurationSeconds(int squadIndex)
        => IsGreeceSquad(squadIndex) ? 0 : NorseDurationSeconds;

    internal static float ComputeSpawnOffsetX(int squadIndex, int memberIndex, float facing)
        => ComputeSpawnOffsetX(squadIndex, SupplementalSquadCount, memberIndex, facing);

    internal static float ComputeSpawnOffsetX(int squadIndex, int totalSquads, int memberIndex, float facing)
    {
        float spacing = totalSquads <= 4 ? 1.35f : 5.4f / (totalSquads - 1);
        float squadOffset = 1.5f - squadIndex * spacing;
        float memberOffset = memberIndex <= 0 ? 0f : memberIndex * 0.28f;
        return (squadOffset - memberOffset) * (facing >= 0f ? 1f : -1f);
    }
}

#if BIE || (ANDROID && (KTC_GAME_248 || KTC_GAME_250))
internal static class PatchDivine_AnubisFlail
{
    private static readonly Dictionary<IntPtr, int> Generations = new();
    private static int _nextGeneration;
    private static bool _loggedPoolsNotReady;
    private static bool _loggedSpawnFailure;

    internal static bool IsEgyptFlail(HelsHead flail)
    {
        var biome = BiomeHolder.Inst;
        if (flail == null || biome == null) return false;
        bool allowForeign = false;
#if KTC_GAME_248 || KTC_GAME_250
        allowForeign = CrossWorldArtefactsRuntime.Enabled && CrossWorldArtefactsRuntime.EgyptAvailable
            && ChallengeData.Current == null;
#endif
        var vanguard = flail._vanguardPrefab;
        return vanguard != null && vanguard.gameObject != null && AnubisFlailPolicy.IsFlailOfAnubisDescriptor(
            (int)flail.itemType, vanguard.gameObject.name, biome.BiomeIndex, allowForeign);
    }

    internal static void ApplyProfile(HelsHead flail)
    {
        if (flail == null || BiomeHolder.Inst == null || flail._vanguardPrefab == null
            || !AnubisFlailPolicy.IsFlailOfAnubisDescriptor((int)flail.itemType,
                flail._vanguardPrefab.gameObject.name, BiomeHolder.Inst.BiomeIndex, allowForeign: true)) return;

        bool enabled = ModConfig.Enabled.Value && IsEgyptFlail(flail);
        flail._itemCooldown = AnubisFlailPolicy.ComputeEffectiveCooldown(
            enabled, ModConfig.FlailOfAnubisCooldownMultiplier.Value);
        flail._vanguardsToSpawn = AnubisFlailPolicy.ComputeEffectiveWarriorCount(
            enabled, ModConfig.FlailOfAnubisWarriorCount.Value);
    }

    internal static void OnSettingsChanged(object sender, EventArgs e)
    {
        try
        {
            if (ReferenceEquals(sender, ModConfig.Enabled) && ModConfig.Enabled.Value)
                PatchDivine_GhostSquads.EnsurePools();

            foreach (HelsHead flail in UnityEngine.Object.FindObjectsOfType<HelsHead>())
            {
                ApplyProfile(flail);
            }
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                "[AnubisFlail] Could not refresh profile on equipped flails: " + error.Message);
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

        int greeceSquads = AnubisFlailPolicy.NormalizeSquadCount(ModConfig.FlailOfAnubisGreeceSquadCount.Value);
        int norseSquads = AnubisFlailPolicy.NormalizeSquadCount(ModConfig.FlailOfAnubisNorseSquadCount.Value);
        if (greeceSquads == 0 && norseSquads == 0) return;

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
        _loggedPoolsNotReady = false;

        int generation = unchecked(++_nextGeneration);
        Generations[flail.Pointer] = generation;
        flail.StartCoroutine(SpawnSupplementalSquads(flail, generation, greeceSquads, norseSquads).WrapToIl2Cpp());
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
        => CanSpawn(flail) && IsEgyptFlail(flail)
            && Generations.TryGetValue(flail.Pointer, out int current) && current == generation;

    private static IEnumerator SpawnSupplementalSquads(HelsHead flail, int generation, int greeceSquads, int norseSquads)
    {
        // Give the native summon its first frame. Each supplement has its own formation.
        yield return null;
        if (!CanContinue(flail, generation)) yield break;
        IGhostHolder holder = flail.TryCast<IGhostHolder>();
        if (holder == null || !PatchDivine_GhostSquads.TryGetEgyptSquadPrefabs(
                out var greeceLeader, out var greeceArcher, out var norseLeader, out var norseArcher))
            yield break;

        int totalSquads = greeceSquads + norseSquads;
        for (int squadIndex = 0; squadIndex < totalSquads; squadIndex++)
        {
            bool greece = AnubisFlailPolicy.IsGreeceSquad(squadIndex, greeceSquads);
            GameObject leaderPrefab = greece ? greeceLeader.gameObject : norseLeader.gameObject;
            GameObject archerPrefab = greece ? greeceArcher.gameObject : norseArcher.gameObject;
            int duration = AnubisFlailPolicy.GetSquadDurationSeconds(squadIndex, greeceSquads);
            WarriorGhostLeader leader = null;
            for (int member = 0; member <= AnubisFlailPolicy.ArchersPerSquad; member++)
            {
                if (!CanContinue(flail, generation)) yield break;
                GameObject prefab = member == 0 ? leaderPrefab : archerPrefab;
                if (!SpawnGhost(flail, holder, prefab, squadIndex, totalSquads, member, duration, ref leader))
                    yield break;
                yield return null;
            }
        }

        if (CanContinue(flail, generation))
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                $"[AnubisFlail] Supplement completed: leaders={totalSquads} archers={totalSquads * AnubisFlailPolicy.ArchersPerSquad}"
                + $" ({greeceSquads} Greece 60s / {norseSquads} Norse 30s) activeTotal={flail._activeGhosts.Count}");
        }
    }

    private static bool SpawnGhost(
        HelsHead flail, IGhostHolder holder, GameObject prefab, int squadIndex, int totalSquads,
        int memberIndex, int duration, ref WarriorGhostLeader leader)
    {
        try
        {
            Vector3 position = flail.transform.position;
            position.x += AnubisFlailPolicy.ComputeSpawnOffsetX(
                squadIndex, totalSquads, memberIndex, flail._player.transform.localScale.x);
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
            PatchDivine_AnubisFlail.ApplyProfile(flail);
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[AnubisFlail] OnEnable profile sync failed: " + error);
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
            PatchDivine_AnubisFlail.ApplyProfile(__instance);
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[AnubisFlail] Trigger profile sync failed: " + error);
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
