using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal static class TaxCollectionRules
{
    internal const int MaxConcurrentCollectors = 3, TripTargetCoins = 30;
    internal const float RetryIntervalSeconds = 1.0f, CoinTransferIntervalSeconds = 0.20f;
    internal const float ChainRadius = 8.0f, DispatchMinSpacing = 8.0f, TeleportThreshold = 8.0f;
    internal const float EntryDistance = 3.5f, StandoffDistance = 0.9f, FollowTriggerDistance = 1.25f;
    internal const float MaxFollowDistance = 3.2f, DepartureDistance = 2.0f;
    internal const float ApproachSpeed = 2.4f, DepartureSpeed = 1.6f, MovementTimeoutSeconds = 8.0f;
    internal const float PortalSafetyBuffer = 14.0f, WallEnemyRadius = 8.0f, OutsideEnemyRadius = 14.0f;
    internal const float DaytimeStartHour = 5.5f, DaytimeCutoffHour = 17.5f;

    internal readonly record struct CitizenCandidate(long TargetId, float X, int Coins, int Capacity,
        int PayTaxesAbove, bool PayingTaxes, bool InsideWalls, bool SafeOutside, float FirstReadyAt);

    internal static int TriggerCoins(int capacity, int payTaxesAbove)
    {
        if (capacity <= 0 || payTaxesAbove < 0 || capacity <= payTaxesAbove) return -1;
        int target = (capacity * 3 + 3) / 4;
        if (target <= payTaxesAbove) target = payTaxesAbove + 1;
        if (target > capacity) target = capacity;
        return target;
    }

    internal static bool IsWalletTaxableReady(int coins, int capacity, int payTaxesAbove, bool payingTaxes)
    {
        int trigger = TriggerCoins(capacity, payTaxesAbove);
        return trigger > 0 && !payingTaxes && coins >= trigger && coins <= capacity;
    }

    internal static int CoinsDue(int coins, int payTaxesAbove)
        => Math.Max(0, Math.Max(0, coins) - Math.Max(0, payTaxesAbove));

    internal static bool CanContinueCollection(int coins, int capacity, int payTaxesAbove,
        bool payingTaxes, int collectedFromTarget, int tripCoins)
        => tripCoins >= 0 && tripCoins < TripTargetCoins && !payingTaxes
            && payTaxesAbove >= 0 && coins > payTaxesAbove && coins > 0 && coins <= capacity
            && (collectedFromTarget > 0 || (collectedFromTarget == 0
                && IsWalletTaxableReady(coins, capacity, payTaxesAbove, payingTaxes)));

    internal static bool IsDaytimeSafeForOutside(bool isDaytime, bool isNight, float currentTime,
        bool isRedMoon, bool isDarkness)
        => isDaytime && !isNight && !isRedMoon && !isDarkness && float.IsFinite(currentTime)
            && currentTime > DaytimeStartHour && currentTime < DaytimeCutoffHour;

    internal static bool IsPositionSafeOutside(float x, float wallLeft, float wallRight,
        bool hasLeftPortal, float leftPortalX, bool hasRightPortal, float rightPortalX)
    {
        if (!float.IsFinite(x) || !float.IsFinite(wallLeft) || !float.IsFinite(wallRight)
            || wallLeft > wallRight) return false;
        if (x < wallLeft)
            return !hasLeftPortal || (float.IsFinite(leftPortalX) && leftPortalX < wallLeft
                && x >= leftPortalX + PortalSafetyBuffer);
        if (x > wallRight)
            return !hasRightPortal || (float.IsFinite(rightPortalX) && rightPortalX > wallRight
                && x <= rightPortalX - PortalSafetyBuffer);
        return true;
    }

    internal static float ComputeEntryX(float targetX, float campfireX, float wallLeft, float wallRight,
        bool hasLeftPortal, float leftPortalX, bool hasRightPortal, float rightPortalX)
    {
        float towardCampfire = targetX >= campfireX ? -1f : 1f;
        float entryX = targetX + towardCampfire * EntryDistance;
        // A narrow inner domain or a displaced campfire must not turn a safe entry
        // into a step towards either portal across the wall boundary.
        if (targetX < wallLeft) entryX = Math.Max(targetX, entryX);
        if (targetX > wallRight) entryX = Math.Min(targetX, entryX);
        return IsPositionSafeOutside(entryX, wallLeft, wallRight, hasLeftPortal, leftPortalX,
            hasRightPortal, rightPortalX) ? entryX : targetX;
    }

    private static bool Eligible(CitizenCandidate c, IReadOnlyList<long> claimed)
    {
        if (!float.IsFinite(c.X) || !(c.InsideWalls || c.SafeOutside)
            || !IsWalletTaxableReady(c.Coins, c.Capacity, c.PayTaxesAbove, c.PayingTaxes)) return false;
        for (int i = 0; i < claimed.Count; i++)
            if (claimed[i] == c.TargetId) return false;
        return true;
    }

    private static bool Earlier(CitizenCandidate a, CitizenCandidate b)
        => a.FirstReadyAt < b.FirstReadyAt || (a.FirstReadyAt == b.FirstReadyAt && a.TargetId < b.TargetId);

    internal static bool TrySelectNewTarget(IReadOnlyList<CitizenCandidate> candidates,
        IReadOnlyList<long> claimedTargetIds, IReadOnlyList<float> activeCollectorXs, out CitizenCandidate selected)
    {
        selected = default;
        bool found = false, selectedSpaced = false;
        for (int i = 0; i < candidates.Count; i++)
        {
            CitizenCandidate candidate = candidates[i];
            if (!Eligible(candidate, claimedTargetIds)) continue;
            bool spaced = true;
            for (int j = 0; j < activeCollectorXs.Count; j++)
            {
                if (MathF.Abs(candidate.X - activeCollectorXs[j]) >= DispatchMinSpacing) continue;
                spaced = false;
                break;
            }
            if (found && (spaced == selectedSpaced ? !Earlier(candidate, selected) : !spaced)) continue;
            selected = candidate;
            found = true;
            selectedSpaced = spaced;
        }
        return found;
    }

    internal static bool TrySelectChainTarget(IReadOnlyList<CitizenCandidate> candidates,
        IReadOnlyList<long> claimedTargetIds, float assistantX, int tripCoins, out CitizenCandidate selected)
    {
        selected = default;
        if (tripCoins < 0 || tripCoins >= TripTargetCoins || !float.IsFinite(assistantX)) return false;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < candidates.Count; i++)
        {
            CitizenCandidate candidate = candidates[i];
            float distance = MathF.Abs(candidate.X - assistantX);
            if (distance > ChainRadius || !Eligible(candidate, claimedTargetIds)
                || distance > nearest || (distance == nearest && !Earlier(candidate, selected))) continue;
            nearest = distance;
            selected = candidate;
        }
        return float.IsFinite(nearest);
    }
}
