using System;

namespace KingdomEnhancedMod;

internal readonly struct BackgroundWallExtensionPlan
{
    internal readonly int LeftAdd;
    internal readonly int RightAdd;
    internal readonly int BaseLeftIndex;
    internal readonly int BaseRightIndex;

    internal bool HasWork => LeftAdd > 0 || RightAdd > 0;

    internal BackgroundWallExtensionPlan(int leftAdd, int rightAdd, int baseLeftIndex, int baseRightIndex)
    {
        LeftAdd = leftAdd;
        RightAdd = rightAdd;
        BaseLeftIndex = baseLeftIndex;
        BaseRightIndex = baseRightIndex;
    }
}

internal static class BackgroundWallExtendPolicy
{
    internal const float DefaultSegmentSpace = 1.67f;
    internal const float DefaultSafetyMargin = 10f;
    internal const int DefaultMaxSegmentsPerSide = 2000;

    internal static BackgroundWallExtensionPlan ComputeExtension(
        float parentWorldX, float worldLeftX, float worldRightX,
        float existingMinLocalX, float existingMaxLocalX, int existingLeftCount, int existingRightCount,
        float segmentSpace = DefaultSegmentSpace, float safetyMargin = DefaultSafetyMargin,
        int maxSegmentsPerSide = DefaultMaxSegmentsPerSide)
    {
        if (!float.IsFinite(parentWorldX) || !float.IsFinite(worldLeftX) || !float.IsFinite(worldRightX)
            || !float.IsFinite(existingMinLocalX) || !float.IsFinite(existingMaxLocalX)
            || !float.IsFinite(segmentSpace) || !float.IsFinite(safetyMargin)
            || worldRightX <= worldLeftX || existingMaxLocalX < existingMinLocalX
            || segmentSpace <= 0f || maxSegmentsPerSide <= 0)
            return default;

        float margin = safetyMargin > 0f ? safetyMargin : 0f;
        float desiredMinLocalX = (worldLeftX - parentWorldX) - margin;
        float desiredMaxLocalX = (worldRightX - parentWorldX) + margin;
        int leftCap = Math.Max(0, maxSegmentsPerSide - Math.Max(0, existingLeftCount));
        int rightCap = Math.Max(0, maxSegmentsPerSide - Math.Max(0, existingRightCount));

        int leftAdd = 0;
        if (desiredMinLocalX < existingMinLocalX)
        {
            double need = Math.Ceiling(((double)existingMinLocalX - desiredMinLocalX) / segmentSpace);
            leftAdd = need >= leftCap ? leftCap : Math.Max(0, (int)need);
        }

        int rightAdd = 0;
        if (desiredMaxLocalX > existingMaxLocalX)
        {
            double need = Math.Ceiling(((double)desiredMaxLocalX - existingMaxLocalX) / segmentSpace);
            rightAdd = need >= rightCap ? rightCap : Math.Max(0, (int)need);
        }

        int baseLeftIndex = (int)Math.Round(existingMinLocalX / segmentSpace, MidpointRounding.AwayFromZero);
        int baseRightIndex = (int)Math.Round(existingMaxLocalX / segmentSpace, MidpointRounding.AwayFromZero);
        return new BackgroundWallExtensionPlan(leftAdd, rightAdd, baseLeftIndex, baseRightIndex);
    }

    internal static float ComputeLeftLocalX(float existingMinLocalX, int step, float segmentSpace = DefaultSegmentSpace)
        => existingMinLocalX - step * segmentSpace;

    internal static float ComputeRightLocalX(float existingMaxLocalX, int step, float segmentSpace = DefaultSegmentSpace)
        => existingMaxLocalX + step * segmentSpace;

    internal static bool IsSegmentInsideExtent(float segmentWorldX, float extentWorldX, bool isLeft)
        => float.IsFinite(segmentWorldX) && float.IsFinite(extentWorldX)
            && (isLeft ? segmentWorldX > extentWorldX : segmentWorldX < extentWorldX);

    internal static bool IsEdgeSegment(float segmentWorldX, float extentWorldX, float segmentSpace = DefaultSegmentSpace)
        => float.IsFinite(segmentWorldX) && float.IsFinite(extentWorldX) && float.IsFinite(segmentSpace)
            && segmentSpace > 0f && MathF.Abs(segmentWorldX - extentWorldX) < segmentSpace;
}
