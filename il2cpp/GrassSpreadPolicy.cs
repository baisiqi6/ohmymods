using System;

namespace KingdomEnhancedMod;

internal static class GrassSpreadPolicy
{
    internal const float MaxSpreadMultiplier = 5f;
    internal const float MinUpdateIntervalSeconds = 0.5f;

    internal static float ComputeWidthMultiplier(float actualWidth, float baselineWidth, int difficultyAddition)
        => MerchantSpeedPolicy.ComputeWidthMultiplier(actualWidth, baselineWidth, difficultyAddition, MaxSpreadMultiplier);

    internal static bool ShouldAccelerateTick(bool modEnabled, bool hasWorldAuth, bool isWinter, float widthMultiplier,
        int iteratorState, int stage, int stageMax, bool hasLeftPatch, bool hasRightPatch)
        => modEnabled && hasWorldAuth && !isWinter && float.IsFinite(widthMultiplier) && widthMultiplier > 1f
            && IsSpreadTick(iteratorState, stage, stageMax, hasLeftPatch, hasRightPatch);

    internal static bool IsSpreadTick(int iteratorState, int stage, int stageMax, bool hasLeftPatch, bool hasRightPatch)
        => iteratorState == 0
            || ((iteratorState == 1 || iteratorState == 2)
                && (stage < stageMax || !hasLeftPatch || !hasRightPatch));

    internal static float ComputeScaledInterval(float originalInterval, float widthMultiplier)
    {
        if (!float.IsFinite(originalInterval) || originalInterval <= 0f
            || !float.IsFinite(widthMultiplier) || widthMultiplier <= 1f)
            return originalInterval;

        float scaled = originalInterval / Math.Clamp(widthMultiplier, 1f, MaxSpreadMultiplier);
        return Math.Max(scaled, Math.Min(originalInterval, MinUpdateIntervalSeconds));
    }
}
