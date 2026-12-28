using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal static class EgyptKnightSquiresPolicy
{
    internal const int MasterArchers = 6;
    internal const int EscortLimit = 2;
    internal const int InitialCoins = 2;
    internal const int CoinCapacity = 6;
    internal const int StowawaySlot = -1;
    internal const int ExcludedEmbarkeeScore = 100000;
    internal const float RecruitmentInterval = 0.8f;
    internal const float WallDefenseZone = 4f;

    internal static bool EligibleMaster(bool enabled, bool promoted, int style, int egyptStyle)
        => enabled && promoted && style == egyptStyle;

    internal static int ArcherCapacity(int baseline, bool eligible) => eligible ? MasterArchers : baseline;

    internal static int FreeSlot(bool firstOccupied, bool secondOccupied)
        => !firstOccupied ? 0 : !secondOccupied ? 1 : -1;

    internal static bool IsSlot(int slot) => (uint)slot < EscortLimit;

    internal static int ClampCoins(int coins) => Math.Clamp(coins, 0, CoinCapacity);

    internal static bool IsSafeTerritory(bool withinWalls, float campfireDistance)
        => withinWalls || Math.Abs(campfireDistance) <= 12f;

    internal static float ComputeEscortTargetX(float masterX, float masterScaleX, int slot)
        => masterX - (masterScaleX >= 0f ? 1f : -1f) * (slot == 0 ? 0.45f : 0.85f);

    internal static float ComputeEscortTargetX(float masterX, float masterScaleX, int slot, bool hasIntactWall,
        float wallSideSign, float intactWallX, bool charging, bool retreating)
    {
        if (!charging && !retreating && hasIntactWall && (wallSideSign == -1f || wallSideSign == 1f)
            && float.IsFinite(intactWallX) && float.IsFinite(masterX))
        {
            float depth = (intactWallX - masterX) * wallSideSign;
            if (depth >= 0f && depth <= WallDefenseZone)
                return ComputeEscortTargetX(masterX, wallSideSign, slot);
        }
        return ComputeEscortTargetX(masterX, masterScaleX, slot);
    }

    internal static float ComputeFollowSpeed(float escortRunSpeed, float masterGoalSpeed, float distance)
    {
        float speed = Math.Max(escortRunSpeed, masterGoalSpeed);
        return distance > 2f ? speed * 1.25f : speed;
    }

    internal static bool CanUseStowawayTarget(bool allowStowaways, bool isBoatGroup)
        => allowStowaways || isBoatGroup;

    internal static bool CanForwardDamage(bool forwarding, bool eligible, int damage, bool invulnerable, bool inspired,
        bool acceptsSource)
        => !forwarding && eligible && damage > 0 && !invulnerable && !inspired && acceptsSource;

    internal static bool CanIntercept(bool active, bool embarked, bool inert, bool dead, bool invulnerable,
        bool acceptsSource, float distance)
        => active && !embarked && !inert && !dead && !invulnerable && acceptsSource && distance <= 4.5f;

    internal static bool CanIntercept(bool active, bool embarked, bool inert, bool dead, bool invulnerable,
        bool acceptsSource, float distance, bool occludedByWall)
        => !occludedByWall && CanIntercept(active, embarked, inert, dead, invulnerable, acceptsSource, distance);

    internal static bool IsIsolated(bool tracked, bool spawningSquire)
        => tracked || spawningSquire;

    internal static bool AllowEmbarkTarget(bool escort, bool authorized, int slot)
        => !escort || (authorized && slot == StowawaySlot);

    internal static bool CanSeekCoin(bool safe, bool charging, bool retreating, bool boarding, float distance)
        => safe && !charging && !retreating && !boarding && distance <= 3f;

    internal readonly record struct SavedEscort(string EscortId, string MasterId, int Slot);
    internal readonly record struct CarriedEscort(int Slot, int Coins, bool Female);
    internal readonly record struct CarriedMaster(int Ordinal, Guid Identity, CarriedEscort[] Escorts);

    internal static bool TryIndexSave(IEnumerable<SavedEscort> entries, Dictionary<string, SavedEscort> index)
    {
        index.Clear();
        var slots = new HashSet<(string, int)>();
        foreach (var entry in entries)
        {
            if (string.IsNullOrEmpty(entry.EscortId) || string.IsNullOrEmpty(entry.MasterId)
                || entry.EscortId == entry.MasterId || !IsSlot(entry.Slot)
                || !slots.Add((entry.MasterId, entry.Slot)) || !index.TryAdd(entry.EscortId, entry))
            {
                index.Clear();
                return false;
            }
        }

        foreach (var entry in index.Values)
        {
            if (!index.ContainsKey(entry.MasterId)) continue;
            index.Clear();
            return false;
        }
        return true;
    }

    internal static bool MatchesCarryForward(IReadOnlyList<int> expected, IReadOnlyList<int> actual)
    {
        if (expected.Count != actual.Count) return false;
        for (int i = 0; i < expected.Count; i++)
            if (expected[i] != actual[i]) return false;
        return true;
    }
}
