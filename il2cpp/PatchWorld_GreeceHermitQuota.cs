using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#if ANDROID
using Level = Il2Cpp.Level;
#endif

namespace KingdomEnhancedMod;

internal static class PatchWorld_GreeceHermitQuota
{
    internal static HashSet<int> CollectVisitedVanillaHermitLands(CampaignSaveData save)
    {
        var lands = new HashSet<int>();
        if (save == null) return lands;
        var visited = save.visitedIslands;
        var islands = save._islands;
        for (int land = 1; land <= 8; land++)
        {
            if (visited != null && visited.Contains(land)) lands.Add(land);
            if (islands != null && land < islands.Count)
            {
                var island = islands[land];
                if (island != null && !island.isNew) lands.Add(land);
            }
        }
        return lands;
    }

    internal static HashSet<int> CollectSpawnedVanillaHermitGroups(CampaignSaveData save)
    {
        var groups = new HashSet<int>();
        if (save == null) return groups;
        var usedList = save.sharedBlockUsedCountList;
        if (usedList != null)
        {
            for (int i = 0; i < usedList.Count; i++)
            {
                var used = usedList[i];
                if (used != null && used.NumUses > 0)
                {
                    foreach (var spec in GreeceHermitQuotaPolicy.VanillaHermits)
                    {
                        if ((int)used.Group == spec.BlockGroupId) groups.Add(spec.BlockGroupId);
                    }
                }
            }
        }

        var usedDict = save._sharedBlockUsedCountDict;
        if (usedDict != null)
        {
            foreach (var spec in GreeceHermitQuotaPolicy.VanillaHermits)
            {
                if (usedDict.TryGetValue((LevelBlockGroup)spec.BlockGroupId, out int count) && count > 0)
                    groups.Add(spec.BlockGroupId);
            }
        }

        var reign = save.currentReign;
#if MONO
        var landData = reign.landData;
#else
        var landData = reign != null ? reign.landData : null;
#endif
        if (landData != null)
        {
            for (int land = 1; land <= 8 && land < landData.Count; land++)
            {
                var data = landData[land];
#if MONO
                if (data.hermit != null)
#else
                if (data != null && data.hermit != null)
#endif
                {
                    var hermits = data.hermit;
                    for (int i = 0; i < hermits.Length; i++)
                    {
                        if (GreeceHermitQuotaPolicy.TryGetBlockGroupForHermitType((int)hermits[i], out int group))
                            groups.Add(group);
                    }
                }
            }
        }
        return groups;
    }

    private static bool HasHermitsSharedBlocksConfig(LevelConfig levelConfig)
    {
        var configs = levelConfig != null ? levelConfig.sharedBlocksConfigs : null;
        if (configs == null || configs.Length == 0) return false;
        for (int i = 0; i < configs.Length; i++)
        {
            var config = configs[i];
            if (config == null) continue;
            var campaignCounts = config.CampaignWideGroupCounts;
            if (campaignCounts != null)
            {
                for (int j = 0; j < campaignCounts.Count; j++)
                {
                    var count = campaignCounts[j];
                    if (count != null && count.Group == LevelBlockGroup.Hermits) return true;
                }
            }
            var islandCounts = config.IslandWideGroupCounts;
            if (islandCounts != null)
            {
                for (int j = 0; j < islandCounts.Count; j++)
                {
                    var count = islandCounts[j];
                    if (count != null && count.group == LevelBlockGroup.Hermits) return true;
                }
            }
        }
        return false;
    }

    private static GreeceHermitIslandQuotaDecision EvaluateQuota(LevelConfig levelConfig)
    {
        var save = CampaignSaveData.current;
        var loaded = GlobalSaveData._loaded;
        if (save == null || loaded == null || !GreeceHermitQuotaPolicy.IsEligibleCampaign(
            ModConfig.Enabled != null && ModConfig.Enabled.Value, save.biomeIndex, BiomeHolder.GreeceBiomeIndex,
            NetworkBigBoss.IsOnline, NetworkBigBoss.HasWorldAuth, loaded.currentChallenge)) return default;

        int land = save.CurrentLand;
        if (!GreeceHermitQuotaPolicy.IsVanillaHermitLand(land) || !HasHermitsSharedBlocksConfig(levelConfig))
            return default;
        return GreeceHermitQuotaPolicy.EvaluateIslandQuota(true, true, land,
            CollectVisitedVanillaHermitLands(save), CollectSpawnedVanillaHermitGroups(save));
    }

    [HarmonyPatch(typeof(Level), nameof(Level.GetPerCampaignSharedBlocks))]
    private static class GetPerCampaignSharedBlocksPatch
    {
        private static void Postfix(LevelConfig __0,
            Il2CppSystem.Collections.Generic.Dictionary<LevelBlockGroup, SharedBlockCampaignData> __result)
        {
            if (__result == null) return;
            var decision = EvaluateQuota(__0);
            if (!decision.Apply) return;

            if (decision.RemainingHermitsCount == 0)
            {
                foreach (var spec in GreeceHermitQuotaPolicy.VanillaHermits)
                    __result.Remove((LevelBlockGroup)spec.BlockGroupId);
                __result.Remove(LevelBlockGroup.Hermits);
                return;
            }

            var emptyRules = new Il2CppStructArray<SharedBlockSelectionRule>(0);
            foreach (var spec in GreeceHermitQuotaPolicy.VanillaHermits)
            {
                var group = (LevelBlockGroup)spec.BlockGroupId;
                if (decision.EligibleHermitBlockGroups.Contains(spec.BlockGroupId))
                    __result[group] = new SharedBlockCampaignData { Group = group, Count = 1, SelectionRules = emptyRules };
                else
                    __result.Remove(group);
            }
            __result[LevelBlockGroup.Hermits] = new SharedBlockCampaignData
            {
                Group = LevelBlockGroup.Hermits,
                Count = decision.RequireHermitOnThisIsland ? decision.RemainingHermitsCount : 0,
                SelectionRules = emptyRules
            };
        }
    }

    [HarmonyPatch(typeof(Level), nameof(Level.GetPerIslandSharedBlocks))]
    private static class GetPerIslandSharedBlocksPatch
    {
        private static void Postfix(LevelConfig __0, Il2CppSystem.Collections.Generic.Dictionary<LevelBlockGroup, IntRange> __result)
        {
            if (__result == null) return;
            var decision = EvaluateQuota(__0);
            if (!decision.Apply) return;

            __result[LevelBlockGroup.Hermits] = decision.RequireHermitOnThisIsland ? new IntRange(1, 1) : new IntRange(0, 0);
            foreach (var spec in GreeceHermitQuotaPolicy.VanillaHermits)
                __result[(LevelBlockGroup)spec.BlockGroupId] = decision.RequireHermitOnThisIsland ? new IntRange(0, 1) : new IntRange(0, 0);
        }
    }
}
