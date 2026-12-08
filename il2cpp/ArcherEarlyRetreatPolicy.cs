using System;

namespace KingdomEnhancedMod;

internal static class ArcherEarlyRetreatPolicy
{
    internal const float DefaultDuskReturnHour = 19.5f;
    internal const float DuskLeadHours = 1.5f;
    // The native time comparison stays true when the clock rolls over to zero.
    internal const float ImmediateRecallReturnTime = -100f;
    internal const float DefaultArcherRunSpeed = 1.6f;
    internal const float ThreatApproachSpeed = 2.8f;
    internal const float ReactionMarginSeconds = 7f;
    internal const float SafetyDistanceBuffer = 16f;
    internal const float InsideHoldDistance = 55f;

    internal readonly struct SideThreat
    {
        internal readonly bool HasThreat;
        internal readonly float NearestOutsideDistance;

        internal SideThreat(bool hasThreat, float nearestOutsideDistance)
        {
            HasThreat = hasThreat;
            NearestOutsideDistance = nearestOutsideDistance;
        }
    }

    internal struct ThreatSnapshot
    {
        internal SideThreat Left;
        internal SideThreat Right;
    }

    internal static float ComputeDuskReturnTime(float originalReturnToWallTime, bool hasTimesOfDay,
        float dawnStart, float eveningStart, float nightStart)
    {
        if (!float.IsFinite(originalReturnToWallTime) || originalReturnToWallTime <= 0f)
            return originalReturnToWallTime;

        if (!hasTimesOfDay || !float.IsFinite(dawnStart) || !float.IsFinite(eveningStart)
            || !float.IsFinite(nightStart)
            || !(0f <= dawnStart && dawnStart < eveningStart && eveningStart < nightStart && nightStart <= 24f))
            return Math.Min(DefaultDuskReturnHour, originalReturnToWallTime);

        float minAllowed = Math.Max(eveningStart, dawnStart + 1f);
        if (minAllowed > originalReturnToWallTime)
            return originalReturnToWallTime;

        return Math.Clamp(nightStart - DuskLeadHours, minAllowed, originalReturnToWallTime);
    }

    internal static void AccumulateEnemyThreat(ref ThreatSnapshot snapshot, float enemyX,
        float leftWall, float rightWall, float campfire)
    {
        if (!float.IsFinite(enemyX) || !float.IsFinite(leftWall) || !float.IsFinite(rightWall)
            || !float.IsFinite(campfire))
            return;

        if (leftWall > rightWall)
        {
            if (enemyX < campfire)
                KeepNearest(ref snapshot.Left, Math.Max(0f, leftWall - enemyX));
            else
                KeepNearest(ref snapshot.Right, Math.Max(0f, enemyX - rightWall));
        }
        else if (enemyX <= leftWall)
        {
            KeepNearest(ref snapshot.Left, leftWall - enemyX);
        }
        else if (enemyX >= rightWall)
        {
            KeepNearest(ref snapshot.Right, enemyX - rightWall);
        }
        else
        {
            KeepNearest(ref snapshot.Left, 0f);
            KeepNearest(ref snapshot.Right, 0f);
        }
    }

    private static void KeepNearest(ref SideThreat side, float distance)
    {
        if (!side.HasThreat || distance < side.NearestOutsideDistance)
            side = new SideThreat(true, distance);
    }

    internal static float ComputeThreatTriggerDistance(float archerOutsideDistance, float archerRunSpeed)
    {
        float outside = float.IsFinite(archerOutsideDistance) && archerOutsideDistance > 0f
            ? archerOutsideDistance : 0f;
        float speed = float.IsFinite(archerRunSpeed) && archerRunSpeed > 0.1f
            ? archerRunSpeed : DefaultArcherRunSpeed;
        float returnSeconds = outside / speed + ReactionMarginSeconds;
        float horizon = outside + returnSeconds * ThreatApproachSpeed + SafetyDistanceBuffer;
        return Math.Max(InsideHoldDistance, horizon);
    }

    internal static float EvaluateTargetReturnTime(float originalReturnToWallTime, float duskReturnTime,
        float archerOutsideDistance, float archerRunSpeed, in SideThreat sideThreat,
        bool wasLatchedForSameSide, out bool nextLatched)
    {
        nextLatched = false;
        if (!float.IsFinite(originalReturnToWallTime) || originalReturnToWallTime <= 0f)
            return originalReturnToWallTime;

        if (!sideThreat.HasThreat || !float.IsFinite(sideThreat.NearestOutsideDistance)
            || sideThreat.NearestOutsideDistance < 0f)
            return duskReturnTime;

        float trigger = ComputeThreatTriggerDistance(archerOutsideDistance, archerRunSpeed);
        nextLatched = wasLatchedForSameSide || sideThreat.NearestOutsideDistance <= trigger;
        return nextLatched ? ImmediateRecallReturnTime : duskReturnTime;
    }
}
