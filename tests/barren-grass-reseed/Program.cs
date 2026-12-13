using System;
using static KingdomEnhancedMod.BarrenGrassReseedPolicy;

Action[] tests =
[
    PassGates, Island13DisconnectedMeadows, ReseedIsIdempotent, ForestRetreatExposesMeadow,
    MinimumSpanWidth, GrassAcrossBlocker, WideSpansAndSeedBudgets, ScanBoundsAndGrid,
    IntervalOverlap, InvalidSeedInputsAndPadding, PlanSeedsAllocatesNothing
];

int failures = 0;
foreach (var test in tests)
{
    try
    {
        test();
        Console.WriteLine($"PASS {test.Method.Name}");
    }
    catch (Exception error)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {test.Method.Name}: {error.Message}");
    }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
return failures == 0 ? 0 : 1;

static void PassGates()
{
    Assert(CanRun(), "active authoritative world outside winter");
    Assert(!CanRun(mod: false), "master switch off");
    Assert(!CanRun(authority: false), "client lacks world authority");
    Assert(!CanRun(pending: true), "host waits for client catchup");
    Assert(!CanRun(playing: false), "game is not playing");
    Assert(!CanRun(layer: false), "game layer is inactive");
    Assert(!CanRun(winter: true), "winter");
    foreach (float invalidScale in new[] { 0f, -1f, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
        Assert(!CanRun(scale: invalidScale), $"invalid time scale {invalidScale}");

    static bool CanRun(bool mod = true, bool authority = true, bool pending = false,
        bool playing = true, bool layer = true, float scale = 1f, bool winter = false)
        => ShouldRunPass(mod, authority, pending, playing, layer, scale, winter);
}

static void Island13DisconnectedMeadows()
{
    // Include the transition cells to delimit the reported meadow and campfire area.
    ReadOnlySpan<(float Min, float Max)> blocked =
        [(-160f, -112f), (-67f, -61f), (-61f, -49f), (-33f, -21f), (-21f, -20f)];
    var open = SamplesOutsideIntervals(-160, 210, blocked);
    Span<float> seeds = stackalloc float[MaxSeedsPerScan];
    int count = PlanSeeds(-160f, SampleStep, open, [-120f, 0f], DefaultGrassSpacing, MaxSeedsPerScan, seeds);

    Assert(count == 2, "seed only the left meadow and the gap between the farms");
    AssertNear(-89.5f, seeds[0], "left meadow midpoint");
    AssertNear(-41f, seeds[1], "gap between the farms midpoint");
    foreach (float seed in seeds[..count])
        Assert(!OverlapsAnyInterval(seed, seed + DefaultGrassSpacing, blocked), "whole seed footprint stays clear");
}

static void ReseedIsIdempotent()
{
    var open = OpenSamples(45);
    Span<float> seeds = stackalloc float[MaxSeedsPerScan];
    Assert(PlanSeeds(0f, SampleStep, open, [], DefaultGrassSpacing, MaxSeedsPerScan, seeds) == 1,
        "initially empty meadow");
    ReadOnlySpan<float> liveGrass = [seeds[0]];
    Assert(PlanSeeds(0f, SampleStep, open, liveGrass, DefaultGrassSpacing, MaxSeedsPerScan, seeds) == 0,
        "the newly planted grass now covers the connected meadow");
}

static void ForestRetreatExposesMeadow()
{
    Span<float> seeds = stackalloc float[MaxSeedsPerScan];
    var covered = SamplesOutsideIntervals(10, 20, [(10f, 30f)]);
    Assert(PlanSeeds(10f, SampleStep, covered, [], DefaultGrassSpacing, MaxSeedsPerScan, seeds) == 0,
        "a forest region prevents planting even with no grass");

    var exposed = SamplesOutsideIntervals(10, 20, [(10f, 22f)]);
    Assert(PlanSeeds(10f, SampleStep, exposed, [], DefaultGrassSpacing, MaxSeedsPerScan, seeds) == 1,
        "the receded forest exposes eight units of bare ground");
    AssertNear(26f, seeds[0], "newly exposed meadow midpoint");
}

static void MinimumSpanWidth()
{
    Span<float> seeds = stackalloc float[MaxSeedsPerScan];
    Assert(PlanSeeds(0f, SampleStep, OpenSamples(7), [], DefaultGrassSpacing, MaxSeedsPerScan, seeds) == 0,
        "seven-unit gap between buildings");
    Assert(PlanSeeds(0f, SampleStep, OpenSamples(8), [], DefaultGrassSpacing, MaxSeedsPerScan, seeds) == 1,
        "eight units is the inclusive minimum");
    AssertNear(4f, seeds[0], "minimum-width midpoint");
}

static void GrassAcrossBlocker()
{
    var open = OpenSamples(19);
    open[2] = false;
    Span<float> seeds = stackalloc float[MaxSeedsPerScan];
    Assert(PlanSeeds(0f, 0.5f, open, [1f], 0.5f, MaxSeedsPerScan, seeds) == 1,
        "grass ending at the bare span boundary cannot seed across a blocked column");
    AssertNear(5.5f, seeds[0], "bare side midpoint");
    Assert(PlanSeeds(0f, 0.5f, open, [1.5f], 0.5f, MaxSeedsPerScan, seeds) == 0,
        "grass on the left edge inside the span already covers it");
    Assert(PlanSeeds(0f, 0.5f, open, [9.49f], 0.5f, MaxSeedsPerScan, seeds) == 0,
        "grass just inside the right edge covers it");
    Assert(PlanSeeds(0f, 0.5f, open, [9.5f], 0.5f, MaxSeedsPerScan, seeds) == 1,
        "grass at the exclusive right edge does not cover it");
}

static void WideSpansAndSeedBudgets()
{
    Span<float> seeds = stackalloc float[MaxSeedsPerScan];
    foreach (var (width, expected) in new[] { (45, 1), (50, 1), (60, 2), (100, 3), (200, 4) })
    {
        int count = PlanSeeds(0f, SampleStep, OpenSamples(width), [], DefaultGrassSpacing, MaxSeedsPerScan, seeds);
        Assert(count == expected, $"span of {width} units should receive {expected} seeds");
        for (int i = 0; i < count; i++)
            AssertNear(width * ((i + 1f) / (count + 1f)), seeds[i], $"uniform spacing for width {width}");
    }

    var twoSpans = OpenSamples(401);
    twoSpans[200] = false;
    Span<float> budgeted = stackalloc float[8];
    budgeted.Fill(float.NaN);
    int bounded = PlanSeeds(0f, SampleStep, twoSpans, [], DefaultGrassSpacing, MaxSeedsPerScan, budgeted);
    Assert(bounded == 6, "two wide spans respect the scan budget");
    Assert(budgeted[3] < 200f && budgeted[4] > 201f && float.IsNaN(budgeted[6]), "both spans receive seeds without overruns");
    Assert(PlanSeeds(0f, SampleStep, twoSpans, [], DefaultGrassSpacing, MaxSeedsPerScan, budgeted[..2]) == 2,
        "output span can impose a smaller cap");
}

static void ScanBoundsAndGrid()
{
    Assert(TryComputeScanBounds(10f, 220f, 8f, out float left, out float right), "normal ground bounds");
    Assert(left == -90f && right == 110f, "center and both margins applied");
    Assert(TryComputeSampleGrid(left, right, out float step, out int count) && step == 1f && count == 200,
        "normal sampling uses one-unit cells");
    Assert(TryComputeScanBounds(0f, 28f, 8f, out left, out right) && right - left == 8f, "minimum scan width");
    Assert(TryComputeScanBounds(10f, 220f, 0f, out left, out right) && left == -98f && right == 118f,
        "zero world margin remains valid");
    foreach (float invalidMargin in new[] { -1f, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
        Assert(TryComputeScanBounds(10f, 220f, invalidMargin, out left, out right) && left == -90f && right == 110f,
            $"use default margin for {invalidMargin}");

    Assert(TryComputeScanBounds(100f, 3020f, 8f, out left, out right) && right - left == 3000f,
        "3000-unit scan after applying both margins");
    Assert(TryComputeSampleGrid(left, right, out step, out count) && step > SampleStep && count == MaxScanSamples,
        "wide map adapts its sampling resolution");
    AssertNear(right, left + step * count, "wide map grid reaches the right edge");
    var farRight = new bool[count];
    farRight.AsSpan(count - 8).Fill(true);
    Span<float> seeds = stackalloc float[1];
    Assert(PlanSeeds(left, step, farRight, [], DefaultGrassSpacing, 1, seeds) == 1 && seeds[0] > right - 8f,
        "wide maps can seed the rightmost exposed cells");

    foreach (var (center, size) in new[]
    {
        (float.NaN, 100f), (float.PositiveInfinity, 100f), (0f, float.NaN), (0f, float.PositiveInfinity),
        (0f, 0f), (0f, -100f), (0f, 27f), (float.MaxValue, float.MaxValue)
    })
        Assert(!TryComputeScanBounds(center, size, 8f, out _, out _), $"reject ground center {center} size {size}");

    foreach (var (min, max) in new[]
    {
        (0f, 7f), (10f, 0f), (0f, float.NaN), (float.NegativeInfinity, 0f), (0f, float.PositiveInfinity),
        (-float.MaxValue, float.MaxValue)
    })
        Assert(!TryComputeSampleGrid(min, max, out _, out _), $"reject scan range [{min}, {max}]");
}

static void IntervalOverlap()
{
    ReadOnlySpan<(float Min, float Max)> intervals =
        [(float.NaN, 5f), (0f, float.PositiveInfinity), (3f, 2f), (2f, 2f), (6f, 9f)];
    Assert(OverlapsAnyInterval(5f, 7f, intervals), "partially overlaps valid forest");
    Assert(OverlapsAnyInterval(6f, 9f, intervals), "coincides with valid forest");
    Assert(!OverlapsAnyInterval(0f, 5f, intervals), "invalid forest ranges are ignored");
    Assert(!OverlapsAnyInterval(5f, 6f, intervals), "touching forest from the left is allowed");
    Assert(!OverlapsAnyInterval(9f, 10f, intervals), "touching forest from the right is allowed");
    Assert(!OverlapsAnyInterval(8f, 7f, intervals), "reversed sample is invalid");
    Assert(!OverlapsAnyInterval(float.NaN, 9f, intervals), "NaN sample is invalid");
    Assert(!OverlapsAnyInterval(7f, float.PositiveInfinity, intervals), "infinite sample is invalid");
}

static void InvalidSeedInputsAndPadding()
{
    var open = OpenSamples(8);
    Span<float> seeds = stackalloc float[1];
    foreach (float invalidStep in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.MaxValue })
        Assert(PlanSeeds(0f, invalidStep, open, [], DefaultGrassSpacing, 1, seeds) == 0, $"invalid step {invalidStep}");
    Assert(PlanSeeds(float.NaN, 1f, open, [], DefaultGrassSpacing, 1, seeds) == 0, "invalid origin");
    Assert(PlanSeeds(0f, 1f, [], [], DefaultGrassSpacing, 1, seeds) == 0, "no samples");
    Assert(PlanSeeds(0f, 1f, open, [], DefaultGrassSpacing, 0, seeds) == 0, "no budget");
    Assert(PlanSeeds(0f, 1f, open, [], DefaultGrassSpacing, 1, []) == 0, "no output space");

    foreach (float invalidSpacing in new[] { -1f, 0f, float.NaN, float.PositiveInfinity })
    {
        Assert(PlanSeeds(0f, 1f, open, [-0.25f], invalidSpacing, 1, seeds) == 0,
            $"default spacing for {invalidSpacing} keeps edge grass in the span");
    }
    Assert(PlanSeeds(0f, 1f, open, [float.NaN, float.NegativeInfinity, float.PositiveInfinity], 5.5f, 1, seeds) == 1,
        "non-finite grass positions do not make a span occupied");
    AssertNear(1.5f, seeds[0], "seed is clamped back to fit its footprint");
    Assert(PlanSeeds(0f, 1f, open, [], 6.5f, 1, seeds) == 0, "skip a span with no room inside both paddings");
}

static void PlanSeedsAllocatesNothing()
{
    var open = OpenSamples(110);
    open[60] = false;
    ReadOnlySpan<float> grass = [75f];
    Span<float> seeds = stackalloc float[MaxSeedsPerScan];
    for (int i = 0; i < 1024; i++)
        PlanSeeds(0f, 1f, open, grass, DefaultGrassSpacing, MaxSeedsPerScan, seeds);

    int planned = 0;
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 1024; i++)
        planned += PlanSeeds(0f, 1f, open, grass, DefaultGrassSpacing, MaxSeedsPerScan, seeds);
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    Assert(planned == 2048, "measurement includes successful seed planning");
    Assert(allocated == 0, $"PlanSeeds allocated {allocated} bytes");
}

static bool[] SamplesOutsideIntervals(int origin, int count, ReadOnlySpan<(float Min, float Max)> blocked)
{
    var samples = new bool[count];
    for (int i = 0; i < samples.Length; i++)
        samples[i] = !OverlapsAnyInterval(origin + i, origin + i + 1, blocked);
    return samples;
}

static bool[] OpenSamples(int count)
{
    var samples = new bool[count];
    Array.Fill(samples, true);
    return samples;
}

static void AssertNear(float expected, float actual, string label)
    => Assert(MathF.Abs(actual - expected) < 0.001f, $"{label}: expected {expected}, got {actual}");

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
