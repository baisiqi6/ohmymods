using System;

namespace KingdomEnhancedMod;

internal static class BarrenGrassReseedPolicy
{
    internal const float SampleStep = 1f;
    internal const float MinBarrenSpanWidth = 8f;
    internal const float SingleSeedMaxSpanWidth = 50f;
    internal const float WideSpanSeedInterval = 40f;
    internal const int MaxSeedsPerSpan = 4;
    internal const int MaxSeedsPerScan = 6;
    internal const int MaxScanSamples = 2048;
    internal const float ScanEdgeMargin = 2f;
    internal const float SeedEdgePadding = 1f;
    internal const float DefaultWorldBoundsMargin = 8f;
    internal const float DefaultGrassSpacing = 0.5f;

    internal static bool ShouldRunPass(bool modEnabled, bool hasWorldAuth, bool clientPendingCatchup,
        bool playing, bool layerActive, float timeScale, bool isWinter)
        => modEnabled && hasWorldAuth && !clientPendingCatchup && playing && layerActive
            && float.IsFinite(timeScale) && timeScale > 0f && !isWinter;

    internal static bool TryComputeScanBounds(float groundCenterX, float groundSizeX,
        float worldBoundsMargin, out float scanLeft, out float scanRight)
    {
        scanLeft = scanRight = 0f;
        if (!float.IsFinite(groundCenterX) || !float.IsFinite(groundSizeX) || groundSizeX <= 0f)
            return false;

        float margin = float.IsFinite(worldBoundsMargin) && worldBoundsMargin >= 0f
            ? worldBoundsMargin : DefaultWorldBoundsMargin;
        float halfWidth = groundSizeX * 0.5f;
        float left = groundCenterX - halfWidth + margin + ScanEdgeMargin;
        float right = groundCenterX + halfWidth - margin - ScanEdgeMargin;
        float width = right - left;
        if (!float.IsFinite(left) || !float.IsFinite(right) || !float.IsFinite(width)
            || width < MinBarrenSpanWidth)
            return false;

        scanLeft = left;
        scanRight = right;
        return true;
    }

    internal static bool TryComputeSampleGrid(float scanLeft, float scanRight, out float step, out int sampleCount)
    {
        step = SampleStep;
        sampleCount = 0;
        float width = scanRight - scanLeft;
        if (!float.IsFinite(width) || width < MinBarrenSpanWidth)
            return false;

        if (width > MaxScanSamples * SampleStep)
        {
            step = width / MaxScanSamples;
            sampleCount = MaxScanSamples;
        }
        else
        {
            // Only sample complete cells so a fractional edge cannot inflate a narrow span.
            sampleCount = (int)(width / step);
        }
        return true;
    }

    internal static bool OverlapsAnyInterval(float x0, float x1, ReadOnlySpan<(float Min, float Max)> intervals)
    {
        if (!float.IsFinite(x0) || !float.IsFinite(x1) || x1 <= x0)
            return false;

        foreach (var (min, max) in intervals)
        {
            if (float.IsFinite(min) && float.IsFinite(max) && max > min && x0 < max && x1 > min)
                return true;
        }
        return false;
    }

    internal static float NormalizeGrassSpacing(float spacing)
        => float.IsFinite(spacing) && spacing > 0f ? spacing : DefaultGrassSpacing;

    internal static int PlanSeeds(float originX, float step, ReadOnlySpan<bool> openSamples,
        ReadOnlySpan<float> liveGrassXs, float grassSpacing, int maxSeeds, Span<float> outSeedXs)
    {
        int budget = Math.Min(maxSeeds, outSeedXs.Length);
        if (!float.IsFinite(originX) || !float.IsFinite(step) || step <= 0f || budget <= 0
            || openSamples.IsEmpty || !float.IsFinite(originX + step * openSamples.Length))
            return 0;

        float spacing = NormalizeGrassSpacing(grassSpacing);
        int written = 0;
        int index = 0;
        while (index < openSamples.Length && written < budget)
        {
            if (!openSamples[index])
            {
                index++;
                continue;
            }

            int start = index++;
            while (index < openSamples.Length && openSamples[index]) index++;

            float spanStart = originX + start * step;
            float spanEnd = originX + index * step;
            float spanWidth = spanEnd - spanStart;
            if (!float.IsFinite(spanWidth) || spanWidth < MinBarrenSpanWidth
                || HasGrass(spanStart, spanEnd, spacing, liveGrassXs))
                continue;

            float minSeedX = spanStart + SeedEdgePadding;
            float maxSeedX = spanEnd - SeedEdgePadding - spacing;
            if (maxSeedX < minSeedX) continue;

            int seedsForSpan = spanWidth <= SingleSeedMaxSpanWidth ? 1
                : (int)Math.Clamp(MathF.Ceiling(spanWidth / WideSpanSeedInterval), 2f, MaxSeedsPerSpan);
            for (int k = 0; k < seedsForSpan && written < budget; k++)
            {
                float fraction = (k + 1f) / (seedsForSpan + 1f);
                float seedX = spanStart + spanWidth * fraction;
                outSeedXs[written++] = Math.Clamp(seedX, minSeedX, maxSeedX);
            }
        }
        return written;
    }

    private static bool HasGrass(float spanStart, float spanEnd, float spacing, ReadOnlySpan<float> liveGrassXs)
    {
        foreach (float x in liveGrassXs)
        {
            if (float.IsFinite(x) && x + spacing > spanStart && x < spanEnd)
                return true;
        }
        return false;
    }
}
