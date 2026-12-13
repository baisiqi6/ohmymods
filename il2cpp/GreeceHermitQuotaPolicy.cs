using System;
using System.Collections.Generic;
using System.Linq;

namespace KingdomEnhancedMod;

internal readonly record struct GreeceVanillaHermitSpec(int HermitTypeId, int BlockGroupId, string CabinPrefabName);

internal readonly record struct GreeceHermitIslandQuotaDecision(
    bool Apply, int RemainingHermitsCount, bool RequireHermitOnThisIsland, IReadOnlyList<int> EligibleHermitBlockGroups);

internal static class GreeceHermitQuotaPolicy
{
    internal const int HermitsGroupId = 36;
    internal const int MaxLand11FallbackCabins = 2;

    internal static readonly IReadOnlyList<GreeceVanillaHermitSpec> VanillaHermits = Array.AsReadOnly(new[]
    {
        new GreeceVanillaHermitSpec(0, 45, "Hermit House Horsekeeper_greece"),
        new GreeceVanillaHermitSpec(1, 46, "Hermit House Horn_greece"),
        new GreeceVanillaHermitSpec(2, 27, "Hermit House Ballista_greece"),
        new GreeceVanillaHermitSpec(3, 28, "Hermit House Baker_greece"),
        new GreeceVanillaHermitSpec(4, 29, "Hermit House Knight_greece"),
        new GreeceVanillaHermitSpec(6, 123, "Hermit House Fire_greece")
    });

    internal static bool IsGodHermitLand(int land) => land is >= 1 and <= 4;
    internal static bool IsQuestHermitLand(int land) => land is >= 5 and <= 8;
    internal static bool IsVanillaHermitLand(int land) => land is >= 1 and <= 8;

    internal static bool TryGetBlockGroupForHermitType(int hermitTypeId, out int blockGroupId)
    {
        bool found = TryGetSpecByHermitType(hermitTypeId, out var spec);
        blockGroupId = spec.BlockGroupId;
        return found;
    }

    internal static bool TryGetSpecByHermitType(int hermitTypeId, out GreeceVanillaHermitSpec spec)
    {
        foreach (var candidate in VanillaHermits)
        {
            if (candidate.HermitTypeId != hermitTypeId) continue;
            spec = candidate;
            return true;
        }
        spec = default;
        return false;
    }

    internal static bool IsEligibleCampaign(bool modEnabled, int biomeIndex, int greeceBiomeIndex,
        bool isOnline, bool hasWorldAuth, int currentChallenge)
        => modEnabled && biomeIndex == 5 && biomeIndex == greeceBiomeIndex
            && !isOnline && hasWorldAuth && currentChallenge == 0;

    internal static GreeceHermitIslandQuotaDecision EvaluateIslandQuota(bool isEligibleCampaign,
        bool configHasHermitsSharedBlock, int currentLand, IReadOnlyCollection<int> visitedLands,
        IReadOnlyCollection<int> usedHermitBlockGroups)
    {
        if (!isEligibleCampaign || !configHasHermitsSharedBlock || !IsVanillaHermitLand(currentLand))
            return new(false, 0, false, Array.Empty<int>());

        var unspawned = CollectUnspawned(usedHermitBlockGroups);
        if (unspawned.Count == 0) return new(true, 0, false, Array.Empty<int>());

        int otherUnvisitedHermitIslands = 0, otherUnvisitedQuestIslands = 0;
        for (int land = 1; land <= 8; land++)
        {
            if (land == currentLand || (visitedLands != null && visitedLands.Contains(land))) continue;
            otherUnvisitedHermitIslands++;
            if (IsQuestHermitLand(land)) otherUnvisitedQuestIslands++;
        }

        int unvisitedIncludingCurrent = 1 + otherUnvisitedHermitIslands;
        int reservedForLand11 = Math.Clamp(unspawned.Count - unvisitedIncludingCurrent, 0, MaxLand11FallbackCabins);
        int eligibleCount = unspawned.Count - reservedForLand11;
        bool requireHermit = IsQuestHermitLand(currentLand) || eligibleCount > otherUnvisitedQuestIslands;
        var eligibleGroups = new int[eligibleCount];
        for (int i = 0; i < eligibleCount; i++) eligibleGroups[i] = unspawned[i].BlockGroupId;
        return new(true, eligibleCount, requireHermit, eligibleGroups);
    }

    internal static IReadOnlyList<GreeceVanillaHermitSpec> ComputeLand11FallbackHermits(
        IReadOnlyCollection<int> visitedLands, IReadOnlyCollection<int> usedHermitBlockGroups)
    {
        var unspawned = CollectUnspawned(usedHermitBlockGroups);
        if (unspawned.Count == 0) return Array.Empty<GreeceVanillaHermitSpec>();

        int unvisitedVanillaHermitIslands = 0;
        for (int land = 1; land <= 8; land++)
        {
            if (visitedLands == null || !visitedLands.Contains(land)) unvisitedVanillaHermitIslands++;
        }
        int deficit = unspawned.Count - unvisitedVanillaHermitIslands;
        if (deficit <= 0) return Array.Empty<GreeceVanillaHermitSpec>();

        int count = Math.Min(deficit, MaxLand11FallbackCabins);
        return unspawned.GetRange(unspawned.Count - count, count);
    }

    private static List<GreeceVanillaHermitSpec> CollectUnspawned(IReadOnlyCollection<int> usedHermitBlockGroups)
    {
        var unspawned = new List<GreeceVanillaHermitSpec>(VanillaHermits.Count);
        foreach (var spec in VanillaHermits)
        {
            if (usedHermitBlockGroups == null || !usedHermitBlockGroups.Contains(spec.BlockGroupId)) unspawned.Add(spec);
        }
        return unspawned;
    }
}
