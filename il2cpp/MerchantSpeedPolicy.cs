using System;

namespace KingdomEnhancedMod;

internal struct SpeedClaim
{
    internal bool Active;
    internal float OriginalSpeed;
    internal float LastAppliedSpeed;
}

internal static class MerchantSpeedPolicy
{
    internal const float MinValidBaselineWidth = 100f;
    internal const float DeadzoneRatio = 1.15f;
    internal const float MaxSpeedMultiplier = 4.0f;
    internal const float DefaultWorldBoundsMargin = 8f;
    internal const float FieldEpsilon = 1e-4f;

    internal static float ResolveActualIslandWidth(float groundColliderSizeX, float worldBoundsLeft,
        float worldBoundsRight, float worldBoundsMargin)
    {
        if (IsPositiveFinite(groundColliderSizeX))
            return groundColliderSizeX;
        if (!float.IsFinite(worldBoundsLeft) || !float.IsFinite(worldBoundsRight)
            || worldBoundsRight <= worldBoundsLeft)
            return 0f;

        float margin = float.IsFinite(worldBoundsMargin) && worldBoundsMargin >= 0f
            ? worldBoundsMargin : DefaultWorldBoundsMargin;
        float width = (worldBoundsRight - worldBoundsLeft) + 2f * margin;
        return IsPositiveFinite(width) ? width : 0f;
    }

    internal static float ComputeWidthMultiplier(float actualIslandWidth, float baselineMinLevelWidth,
        int difficultyLevelSizeAddition)
        => ComputeWidthMultiplier(actualIslandWidth, baselineMinLevelWidth, difficultyLevelSizeAddition,
            MaxSpeedMultiplier);

    internal static float ComputeWidthMultiplier(float actualWidth, float baselineWidth,
        int difficultyAddition, float maxMultiplier)
    {
        if (!IsPositiveFinite(actualWidth) || !float.IsFinite(baselineWidth)
            || baselineWidth < MinValidBaselineWidth || !float.IsFinite(maxMultiplier) || maxMultiplier <= 1f)
            return 1f;

        float baseline = baselineWidth + Math.Max(0, difficultyAddition);
        if (!float.IsFinite(baseline) || baseline < MinValidBaselineWidth)
            return 1f;

        float ratio = actualWidth / baseline;
        return float.IsFinite(ratio) && ratio > DeadzoneRatio ? Math.Min(ratio, maxMultiplier) : 1f;
    }

    internal static float ResolveMerchantTargetMultiplier(bool modEnabled, bool hasWorldAuth,
        bool isClient, float islandMultiplier)
        => modEnabled && hasWorldAuth && !isClient ? NormalizeMultiplier(islandMultiplier) : 1f;

    internal static float ResolveMuleTargetMultiplier(bool modEnabled, float islandMultiplier)
        => modEnabled ? NormalizeMultiplier(islandMultiplier) : 1f;

    internal static void EvaluateSpeedUpdate(in SpeedClaim currentClaim, float currentWalkSpeed,
        float targetMultiplier, out SpeedClaim nextClaim, out float targetWalkSpeed,
        out bool shouldWriteWalkSpeed, out float previousSpeedForMover, out float originalSpeedForMover,
        out bool shouldReleaseClaimAfterSync)
    {
        nextClaim = currentClaim;
        targetWalkSpeed = currentWalkSpeed;
        shouldWriteWalkSpeed = false;
        previousSpeedForMover = 0f;
        originalSpeedForMover = 0f;
        shouldReleaseClaimAfterSync = false;

        if (!IsPositiveFinite(currentWalkSpeed) || !float.IsFinite(targetMultiplier))
            return;

        float multiplier = NormalizeMultiplier(targetMultiplier);
        if (!currentClaim.Active && multiplier == 1f)
            return;

        bool ownsWalkSpeed = currentClaim.Active && MatchesSpeed(currentWalkSpeed, currentClaim.LastAppliedSpeed);
        float original = ownsWalkSpeed ? currentClaim.OriginalSpeed : currentWalkSpeed;
        float desired = original * multiplier;
        if (!IsPositiveFinite(desired))
            return;

        targetWalkSpeed = desired;
        previousSpeedForMover = ownsWalkSpeed ? currentClaim.LastAppliedSpeed : currentWalkSpeed;
        originalSpeedForMover = original;
        shouldWriteWalkSpeed = !MatchesSpeed(desired, currentWalkSpeed);
        shouldReleaseClaimAfterSync = multiplier == 1f;
        nextClaim = shouldReleaseClaimAfterSync ? default : new SpeedClaim
        {
            Active = true,
            OriginalSpeed = original,
            LastAppliedSpeed = desired
        };
    }

    internal static bool ShouldSyncMoverGoalSpeed(bool isGoalActive, float currentGoalSpeed,
        float expectedPreviousSpeed, float originalSpeed, float targetSpeed)
        => isGoalActive && ShouldSyncSpeed(currentGoalSpeed, expectedPreviousSpeed, originalSpeed, targetSpeed);

    internal static bool ShouldSyncMoverFreeMoveSpeed(bool isGoalOff, float currentMoveSpeed,
        float expectedPreviousSpeed, float originalSpeed, float targetSpeed)
        => isGoalOff && ShouldSyncSpeed(currentMoveSpeed, expectedPreviousSpeed, originalSpeed, targetSpeed);

    internal static bool MatchesSpeed(float value, float expected) => Math.Abs(value - expected) <= FieldEpsilon;

    private static bool ShouldSyncSpeed(float current, float previous, float original, float target)
        => IsPositiveFinite(current) && IsPositiveFinite(target) && !MatchesSpeed(current, target)
            && (MatchesSpeed(current, previous) || MatchesSpeed(current, original));

    private static bool IsPositiveFinite(float value) => float.IsFinite(value) && value > 0f;

    private static float NormalizeMultiplier(float value)
        => float.IsFinite(value) ? Math.Clamp(value, 1f, MaxSpeedMultiplier) : 1f;
}
