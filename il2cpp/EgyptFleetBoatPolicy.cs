using System;

namespace KingdomEnhancedMod;

internal static class EgyptFleetBoatPolicy
{
    internal const int MaxFleetBoats = 4, StoneTierBoats = 2, IronTierBoats = 4;
    internal const int StoneCastleLevel = 4, IronCastleLevel = 6;
    internal const int StoneWallEra = 2, IronWallEra = 3;
    internal const int StoneWallMinLevel = 3, IronWallMinLevel = 5;
    internal const short BallistaFleetBoltSyncId = 30152, FleetBoatSyncId = 30153;

    internal enum ReconciliationMode
    {
        Complete,
        MixedAnomalousDeferred,
        PromoteStandby,
        PromoteStandbyRiverless,
        ActiveRiverlessDeferred,
        SpawnActive
    }

    internal readonly struct ReconciliationPlan
    {
        internal ReconciliationMode Mode { get; }
        internal int Desired { get; }
        internal int TargetStandby { get; }
        internal int SpawnCount { get; }

        internal ReconciliationPlan(ReconciliationMode mode, int desired, int targetStandby = 0, int spawnCount = 0)
        {
            Mode = mode;
            Desired = desired;
            TargetStandby = targetStandby;
            SpawnCount = spawnCount;
        }
    }

    internal static int EvaluateTierTarget(bool stoneUnlocked, bool ironUnlocked, int furthestUnlockedTech,
        int castleLevel, int maxWallEra, int maxWallLevel)
    {
        if (ironUnlocked || furthestUnlockedTech >= IronWallEra || castleLevel >= IronCastleLevel
            || maxWallEra >= IronWallEra || maxWallLevel >= IronWallMinLevel)
            return IronTierBoats;
        if (stoneUnlocked || furthestUnlockedTech >= StoneWallEra || castleLevel >= StoneCastleLevel
            || maxWallEra >= StoneWallEra || maxWallLevel >= StoneWallMinLevel)
            return StoneTierBoats;
        return 0;
    }

    internal static ReconciliationPlan ComputeReconciliation(int carryForward, int tierTarget,
        int active, int standby, bool riverless)
    {
        int desired = Math.Clamp(Math.Max(carryForward, tierTarget), 0, MaxFleetBoats);
        active = Math.Clamp(active, 0, MaxFleetBoats);
        standby = Math.Clamp(standby, 0, MaxFleetBoats);
        int missing = Math.Max(0, desired - (active > 0 ? active : standby));

        if (missing == 0) return new(ReconciliationMode.Complete, desired);
        if (active > 0 && standby > 0) return new(ReconciliationMode.MixedAnomalousDeferred, desired);
        if (standby > 0) return new(ReconciliationMode.PromoteStandby, desired, desired);
        if (riverless)
            return active == 0 ? new(ReconciliationMode.PromoteStandbyRiverless, desired, desired)
                : new(ReconciliationMode.ActiveRiverlessDeferred, desired);
        return new(ReconciliationMode.SpawnActive, desired, spawnCount: missing);
    }

    internal static int ResolveFleetBoatSide(int boatNumber, bool leftSafe, bool rightSafe)
        => leftSafe != rightSafe ? (leftSafe ? 1 : -1) : ((boatNumber & 1) == 1 ? -1 : 1);

    internal static bool ShouldRebalanceFleetSides(bool leftSafe, bool rightSafe, int leftCount, int rightCount)
        => leftSafe != rightSafe || Math.Abs(leftCount - rightCount) > 1;
}
