using KingdomEnhancedMod;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        BackgroundWallExtendPolicyChecks();
        Console.WriteLine($"RESULT: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void BackgroundWallExtendPolicyChecks()
    {
        const float min = -334f;
        const float max = 334f;
        const int count = 200;
        const float space = BackgroundWallExtendPolicy.DefaultSegmentSpace;

        foreach (var (widthMultiplier, expectedAdd) in new[] { (1, 0), (2, 166), (3, 345), (5, 705) })
        {
            float halfWidth = 300f * widthMultiplier;
            var plan = BackgroundWallExtendPolicy.ComputeExtension(0f, -halfWidth, halfWidth, min, max, count, count);
            Check(plan.LeftAdd == expectedAdd && plan.RightAdd == expectedAdd
                && plan.HasWork == (expectedAdd > 0), $"{widthMultiplier}x island extension counts");
            Check(plan.BaseLeftIndex == -count && plan.BaseRightIndex == count,
                $"{widthMultiplier}x island naming base indices");

            float extendedMin = BackgroundWallExtendPolicy.ComputeLeftLocalX(min, plan.LeftAdd);
            float extendedMax = BackgroundWallExtendPolicy.ComputeRightLocalX(max, plan.RightAdd);
            Check(extendedMin <= -halfWidth - BackgroundWallExtendPolicy.DefaultSafetyMargin
                && extendedMax >= halfWidth + BackgroundWallExtendPolicy.DefaultSafetyMargin,
                $"{widthMultiplier}x island covers both margins");
            var repeated = BackgroundWallExtendPolicy.ComputeExtension(0f, -halfWidth, halfWidth,
                extendedMin, extendedMax, count + plan.LeftAdd, count + plan.RightAdd);
            Check(!repeated.HasWork, $"{widthMultiplier}x repeated extension is idempotent");
        }

        var shifted = BackgroundWallExtendPolicy.ComputeExtension(50f, -600f, 600f, min, max, count, count);
        Check(shifted.LeftAdd == 196 && shifted.RightAdd == 136,
            "campfire at +50 shifts local extension toward the left across world zero");
        float shiftedMin = BackgroundWallExtendPolicy.ComputeLeftLocalX(min, shifted.LeftAdd);
        float shiftedMax = BackgroundWallExtendPolicy.ComputeRightLocalX(max, shifted.RightAdd);
        Check(shiftedMin + 50f <= -610f && shiftedMax + 50f >= 610f,
            "offset island covers both world-space margins");
        Check(!BackgroundWallExtendPolicy.ComputeExtension(50f, -600f, 600f, shiftedMin, shiftedMax,
            count + shifted.LeftAdd, count + shifted.RightAdd).HasWork, "offset island reentry is idempotent");
        var shiftedLeft = BackgroundWallExtendPolicy.ComputeExtension(-50f, -600f, 600f, min, max, count, count);
        Check(shiftedLeft.LeftAdd == 136 && shiftedLeft.RightAdd == 196,
            "negative campfire offset mirrors extension counts");

        var capped = BackgroundWallExtendPolicy.ComputeExtension(0f, -5000f, 5000f, min, max, 1998, 1999);
        Check(capped.LeftAdd == 2 && capped.RightAdd == 1, "remaining per-side quotas are independent");
        var cappedAgain = BackgroundWallExtendPolicy.ComputeExtension(0f, -5000f, 5000f,
            BackgroundWallExtendPolicy.ComputeLeftLocalX(min, capped.LeftAdd),
            BackgroundWallExtendPolicy.ComputeRightLocalX(max, capped.RightAdd), 2000, 2000);
        Check(!cappedAgain.HasWork, "reentry cannot exceed the per-side caps");
        var oneSide = BackgroundWallExtendPolicy.ComputeExtension(0f, -5000f, 5000f, min, max, 2001, 1998);
        Check(oneSide.LeftAdd == 0 && oneSide.RightAdd == 2, "exhausted left quota does not block the right");
        var huge = BackgroundWallExtendPolicy.ComputeExtension(0f, -float.MaxValue, float.MaxValue,
            min, max, -1, 0, maxSegmentsPerSide: 7);
        Check(huge.LeftAdd == 7 && huge.RightAdd == 7,
            "huge finite demand is capped before conversion to int and negative counts are clamped");

        var halfIndices = BackgroundWallExtendPolicy.ComputeExtension(0f, -10f, 10f, -3f, 3f, 1, 1,
            segmentSpace: 2f, safetyMargin: -1f);
        Check(halfIndices.BaseLeftIndex == -2 && halfIndices.BaseRightIndex == 2
            && halfIndices.LeftAdd == 4 && halfIndices.RightAdd == 4, "half indices round away from zero and negative margin becomes zero");

        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            for (int field = 0; field < 7; field++)
            {
                float[] values = { 0f, -600f, 600f, min, max, space, 10f };
                values[field] = invalid;
                var plan = BackgroundWallExtendPolicy.ComputeExtension(values[0], values[1], values[2],
                    values[3], values[4], count, count, values[5], values[6]);
                Check(!plan.HasWork && plan.BaseLeftIndex == 0 && plan.BaseRightIndex == 0,
                    $"non-finite extension input {field} ({invalid}) returns default");
            }
        }

        foreach (var invalid in new[]
        {
            BackgroundWallExtendPolicy.ComputeExtension(0f, 600f, -600f, min, max, count, count),
            BackgroundWallExtendPolicy.ComputeExtension(0f, 600f, 600f, min, max, count, count),
            BackgroundWallExtendPolicy.ComputeExtension(0f, -600f, 600f, max, min, count, count),
            BackgroundWallExtendPolicy.ComputeExtension(0f, -600f, 600f, min, max, count, count, segmentSpace: 0f),
            BackgroundWallExtendPolicy.ComputeExtension(0f, -600f, 600f, min, max, count, count, segmentSpace: -1f),
            BackgroundWallExtendPolicy.ComputeExtension(0f, -600f, 600f, min, max, count, count, maxSegmentsPerSide: 0),
            BackgroundWallExtendPolicy.ComputeExtension(0f, -600f, 600f, min, max, count, count, maxSegmentsPerSide: -1)
        })
            Check(!invalid.HasWork && invalid.BaseLeftIndex == 0 && invalid.BaseRightIndex == 0,
                "invalid range, spacing or quota returns default");

        float previousLeft = min;
        float previousRight = max;
        for (int step = 1; step <= 10; step++)
        {
            float left = BackgroundWallExtendPolicy.ComputeLeftLocalX(min, step);
            float right = BackgroundWallExtendPolicy.ComputeRightLocalX(max, step);
            Check(left < previousLeft && right > previousRight
                && MathF.Abs(previousLeft - left - space) < 0.001f
                && MathF.Abs(right - previousRight - space) < 0.001f, $"clone step {step} is spaced monotonically");
            previousLeft = left;
            previousRight = right;
        }

        foreach (var (x, extent, isLeft, inside) in new[]
        {
            (20f, -20f, true, true), (-19f, -20f, true, true), (-20f, -20f, true, false),
            (-21f, -20f, true, false), (-20f, 20f, false, true), (19f, 20f, false, true),
            (20f, 20f, false, false), (21f, 20f, false, false),
            (float.NaN, 20f, true, false), (0f, float.PositiveInfinity, false, false)
        })
            Check(BackgroundWallExtendPolicy.IsSegmentInsideExtent(x, extent, isLeft) == inside,
                $"inside extent x={x}, extent={extent}, left={isLeft}");

        // Campfire at +50, left extent at -20: +20 is an interior mirrored position.
        foreach (var (x, extent, segmentSpace, edge) in new[]
        {
            (20f, -20f, space, false), (-19f, -20f, space, true),
            (-20f, 20f, space, false), (19f, 20f, space, true),
            (0f, 0f, space, true), (space, 0f, space, false), (-space, 0f, space, false),
            (2f, 0f, 3f, true), (0f, 0f, 0f, false), (0f, 0f, -1f, false),
            (float.NaN, 0f, space, false), (0f, float.NegativeInfinity, space, false),
            (0f, 0f, float.NaN, false), (0f, 0f, float.PositiveInfinity, false)
        })
            Check(BackgroundWallExtendPolicy.IsEdgeSegment(x, extent, segmentSpace) == edge,
                $"edge x={x}, extent={extent}, space={segmentSpace}");
    }

    private static void Check(bool passed, string label)
    {
        if (passed)
        {
            _passed++;
            return;
        }

        _failed++;
        Console.Error.WriteLine($"FAIL: {label}");
    }
}
