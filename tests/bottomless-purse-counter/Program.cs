using System;
using System.Globalization;
using KingdomEnhancedMod;

Action[] tests =
[
    DisabledDoesNotCapture, CaptureApplyAndRestore, RestoreOnModDisable, PreserveIgnoredStock,
    RetryUnresolvedLayers, RepairDriftWithoutRecapture, FadeStatesAndAlpha, InactiveContextHides,
    DigitGlyphsAndShadows, DesktopResolutions, CenteredBelowBag, RecenterOnDigitCountChange,
    BottomEdgeFallsBackAbove, SplitScreen, SharedInterfaceCamera, ClampWhenNeitherSideFits,
    ExtremeViewport, InvalidLayout, ExtractExactDigitsWithoutAllocating, QuantizeAlpha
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

static Transition Evaluate(BottomlessPurseState state = default, bool mod = true, bool feature = true,
    int d1 = 15, bool live1 = false, int d2 = 19, bool live2 = false)
{
    BottomlessPursePolicy.Evaluate(state, mod, feature, d1, live1, d2, live2,
        out var next, out bool write1, out bool target1, out bool write2, out bool target2);
    return new(next, write1, target1, write2, target2);
}

static void DisabledDoesNotCapture()
{
    Assert(Evaluate(feature: false) == default, "feature off");
    Assert(Evaluate(mod: false) == default, "mod off");
}

static void CaptureApplyAndRestore()
{
    var enabled = Evaluate();
    Assert(enabled == new Transition(new(true, 15, false, 19, false, true), true, true, true, true),
        "first enable captures both stock values and requests both writes");
    var repeated = Evaluate(enabled.State, live1: true, live2: true);
    Assert(repeated.State == enabled.State && !repeated.Write1 && !repeated.Write2, "steady state is idempotent");
    var disabled = Evaluate(enabled.State, feature: false, live1: true, live2: true);
    Assert(disabled == new Transition(enabled.State with { Applied = false }, true, false, true, false),
        "disable restores both original values");
    var repeatedDisable = Evaluate(disabled.State, feature: false);
    Assert(repeatedDisable.State == disabled.State && !repeatedDisable.Write1 && !repeatedDisable.Write2,
        "repeated disable keeps captured stock without writing");
}

static void RestoreOnModDisable()
{
    var enabled = Evaluate(live1: true);
    var disabled = Evaluate(enabled.State, mod: false, live1: true, live2: true);
    Assert(disabled == new Transition(enabled.State with { Applied = false }, false, true, true, false),
        "master switch restores the changed layer and preserves ignored stock");
}

static void PreserveIgnoredStock()
{
    var enabled = Evaluate(live1: true, live2: true);
    Assert(enabled.State.StockDebris1Ignore && enabled.State.StockDebris2Ignore, "both ignore flags captured");
    var disabled = Evaluate(enabled.State, feature: false, live1: true, live2: true);
    Assert(!disabled.Write1 && !disabled.Write2 && !disabled.State.Applied, "stock already matches");
    var reenabled = Evaluate(disabled.State, live1: false, live2: false);
    Assert(reenabled.State == enabled.State, "re-enable preserves the captured originals");
}

static void RetryUnresolvedLayers()
{
    Assert(Evaluate(d1: -1, d2: -1) == default, "both unresolved");
    var first = Evaluate(d2: -1);
    Assert(first.State == new BottomlessPurseState(true, 15, false, -1, false, true)
        && first.Write1 && !first.Write2, "apply the first resolved layer");
    var restoredSingle = Evaluate(first.State, feature: false, live1: true, d2: -1);
    Assert(restoredSingle.Write1 && !restoredSingle.Write2, "restore only the captured layer");
    var both = Evaluate(first.State, live1: true, live2: true);
    Assert(both.State == new BottomlessPurseState(true, 15, false, 19, true, true)
        && !both.Write1 && !both.Write2, "capture newly resolved ignored stock without replacing earlier stock");
    var secondOnly = Evaluate(d1: -1);
    var secondThenFirst = Evaluate(secondOnly.State, live1: false, live2: true);
    Assert(secondThenFirst.State.Debris1Layer == 15 && secondThenFirst.Write1 && !secondThenFirst.Write2,
        "retry also works with the first layer missing");
}

static void RepairDriftWithoutRecapture()
{
    var enabled = Evaluate(live1: true);
    var drifted = Evaluate(enabled.State, live1: false, live2: true);
    Assert(drifted.State == enabled.State && drifted.Write1 && drifted.Target1 && !drifted.Write2,
        "repair only the drifted layer and keep stock");
}

static bool Visible(out float effective, float alpha = 1f, int fade = 2, bool mod = true, bool panel = false,
    bool playing = true, bool debug = false, bool bag = true, bool player = true, bool wallet = true)
    => PurseCounterPolicy.ShouldShowBag(mod, panel, playing, debug, bag, player, wallet, fade, 5, alpha, out effective);

static void FadeStatesAndAlpha()
{
    // CurrencyBag.FadeState order is shared by both PC interops.
    string[] fadeStates = ["FadingIn", "Opening", "Open", "Closing", "FadingOut", "Hidden"];
    for (int state = 0; state < fadeStates.Length; state++)
    {
        bool shown = Visible(out float effective, fade: state, alpha: 0.4f);
        Assert(shown == (state != 5) && effective == (shown ? 0.4f : 0f), fadeStates[state]);
    }
    foreach (float alpha in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity, -1f, 0f, 0.02f })
        Assert(!Visible(out float effective, alpha) && effective == 0f, $"reject alpha {alpha}");
    Assert(Visible(out float above, alpha: 0.0201f) && above == 0.0201f, "just above cutoff");
    Assert(Visible(out float clamped, alpha: 2f) && clamped == 1f, "clamp above one");
}

static void InactiveContextHides()
{
    Assert(!Visible(out float mod, mod: false) && mod == 0f, "mod disabled");
    Assert(!Visible(out float panel, panel: true) && panel == 0f, "F5 panel");
    foreach (string state in new[] { "Playing", "NetworkClientPlaying", "Paused", "Menu", "Title", "Loading" })
    {
        bool playing = state is "Playing" or "NetworkClientPlaying";
        Assert(Visible(out float opacity, playing: playing) == playing && opacity == (playing ? 1f : 0f), state);
    }
    Assert(!Visible(out float debug, debug: true) && debug == 0f, "debug hide");
    Assert(!Visible(out float bag, bag: false) && bag == 0f, "inactive or disabled bag");
    Assert(!Visible(out float player, player: false) && player == 0f, "inactive player");
    Assert(!Visible(out float wallet, wallet: false) && wallet == 0f, "missing wallet");
}

static void DigitGlyphsAndShadows()
{
    var glyphs = new System.Collections.Generic.HashSet<ulong>();
    for (int digit = 0; digit < 10; digit++)
    {
        ulong glyph = 0;
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 6; col++)
            {
                bool foreground = PurseCounterPolicy.IsGlyphPixel(digit, col, row);
                var pixel = PurseCounterPolicy.SampleDigitTexture(digit, col, row);
                if (row == 7 || col == 5) Assert(!foreground, "only the shadow extends beyond 5x7");
                if (row == 0 || col == 0) Assert(pixel != PixelKind.Shadow, "shadow starts inside the texture");
                if (foreground)
                {
                    Assert(pixel == PixelKind.Foreground, "foreground wins over shadow");
                    glyph |= 1UL << (row * 5 + col);
                    var lowerRight = PurseCounterPolicy.SampleDigitTexture(digit, col + 1, row + 1);
                    Assert(lowerRight is PixelKind.Foreground or PixelKind.Shadow, "each pixel casts a diagonal shadow");
                }
                else
                {
                    bool shadow = PurseCounterPolicy.IsGlyphPixel(digit, col - 1, row - 1);
                    Assert(pixel == (shadow ? PixelKind.Shadow : PixelKind.Transparent), "shadow is offset by one pixel");
                }
            }
        }
        Assert(glyph != 0 && glyphs.Add(glyph), $"digit {digit} has a unique, nonempty glyph");
    }
    Assert(!PurseCounterPolicy.IsGlyphPixel(0, 0, 0) && PurseCounterPolicy.IsGlyphPixel(0, 0, 1)
        && !PurseCounterPolicy.IsGlyphPixel(0, 2, 3), "zero has cut corners and an open center");
    Assert(PurseCounterPolicy.IsGlyphPixel(2, 4, 2) && !PurseCounterPolicy.IsGlyphPixel(2, 0, 2),
        "glyph row bits run left to right");
}

static void DesktopResolutions()
{
    foreach (var (width, height, scale) in new[]
    {
        (1280, 720, 2), (1920, 1080, 3), (2560, 1440, 3), (3840, 2160, 5),
        (3440, 1440, 3), (1024, 768, 2), (960, 1080, 2), (1920, 540, 2)
    })
    {
        Assert(PurseCounterPolicy.ComputePixelScale(width, height) == scale, $"integer scale at {width}x{height}");
    }
}

static void CenteredBelowBag()
{
    var layout = Compute(1620.25f, 1900.25f, 550.75f, 980.5f, 0, 0, 1920, 1080, 1920, 1080, 250);
    Assert(!layout.PlacedAbove && layout.PixelScale == 3 && layout.DigitCount == 3, "three digits below the bag");
    Assert(layout.TopLeftX + layout.Width / 2f == 1760f, "bag center rounded to an integer pixel");
    Assert(551f - (1080f - layout.TopLeftY) == layout.PixelScale * 2, "gap from the rounded visible bottom");
    Assert(layout.Width == 54f && layout.Height == 24f, "complete glyph textures at 3x");
    Inside(layout, 0, 0, 1920, 1080, 1920, 1080);
}

static void RecenterOnDigitCountChange()
{
    foreach (var (coins, digits) in new[]
    {
        (0, 1), (9, 1), (10, 2), (99, 2), (100, 3), (999, 3), (1000, 4), (int.MaxValue, 10)
    })
    {
        var layout = Compute(600, 680, 500, 580, 0, 0, 1280, 720, 1280, 720, coins);
        Assert(layout.DigitCount == digits && layout.Width == digits * 6 * layout.PixelScale, $"width for {coins}");
        Assert(layout.TopLeftX + layout.Width / 2f == 640f, $"recenter for {coins}");
    }
}

static void BottomEdgeFallsBackAbove()
{
    var layout = Compute(460, 500, -5, 35.25f, 0, 0, 1920, 1080, 1920, 1080, 99);
    Assert(layout.PlacedAbove && layout.TopLeftX + layout.Width / 2f == 480f, "center directly above a clipped bag");
    Assert(1080f - layout.TopLeftY - layout.Height == 35f + layout.PixelScale * 2, "gap from the rounded visible top");
    Inside(layout, 0, 0, 1920, 1080, 1920, 1080);
}

static void SplitScreen()
{
    foreach (var (x, y, w, h, bagMin, bagMax) in new[]
    {
        (0, 0, 960, 1080, 720, 955), (960, 0, 960, 1080, 965, 1200),
        (0, 0, 1920, 540, 1700, 1915), (0, 540, 1920, 540, 5, 220)
    })
    {
        var layout = Compute(bagMin, bagMax, y + h - 160, y + h - 3, x, y, w, h, 1920, 1080, 2000);
        Assert(!layout.PlacedAbove && layout.PixelScale == 2, "use the owning camera for placement and scaling");
        Inside(layout, x, y, w, h, 1920, 1080);
    }
}

static void SharedInterfaceCamera()
{
    var shared = new PurseCounterViewport(0, 0, 1920, 1080);
    foreach (var (split, viewport, minX, maxX, minY, maxY) in new[]
    {
        (PurseCounterSplit.TopBottom, new PurseCounterViewport(0, 540, 1920, 540), 1610, 1890, 500, 610),
        (PurseCounterSplit.TopBottom, new PurseCounterViewport(0, 0, 1920, 540), 1610, 1890, 465, 575),
        (PurseCounterSplit.LeftRight, new PurseCounterViewport(0, 0, 960, 1080), 855, 995, 920, 1060),
        (PurseCounterSplit.LeftRight, new PurseCounterViewport(960, 0, 960, 1080), 930, 1070, 920, 1060)
    })
    {
        Assert(shared.TryClipForBag(split, (minX + maxX) * 0.5f, (minY + maxY) * 0.5f, 1920, 1080, out var owning)
            && owning == viewport, "a shared interface camera clips to the bag's half");
        var layout = Compute(minX, maxX, minY, maxY, owning.X, owning.Y, owning.Width, owning.Height, 1920, 1080, 900);
        Assert(layout.PixelScale == 2 && layout.PlacedAbove == (minY < viewport.Y),
            "the split boundary controls scale and vertical fallback");
        Inside(layout, viewport.X, viewport.Y, viewport.Width, viewport.Height, 1920, 1080);
    }
    var left = new PurseCounterViewport(0, 0, 960, 1080);
    Assert(left.TryClipForBag(PurseCounterSplit.LeftRight, 990, 1000, 1920, 1080, out var own) && own == left,
        "an already isolated camera keeps its viewport");
    var target = new PurseCounterViewport(0, 0, 960, 540);
    Assert(target.MapPoint(450, 275, shared) == (900f, 550f), "scaled render target maps to uGUI display pixels");
}

static void ClampWhenNeitherSideFits()
{
    foreach (var (bagMinY, bagMaxY, above, expectedY) in new[]
    {
        (3, 47, true, 34f), (13, 55, false, 4f), (8, 46, true, 34f)
    })
    {
        var layout = Compute(10, 25, bagMinY, bagMaxY, 0, 0, 100, 54, 1920, 1080, 9);
        Assert(layout.PlacedAbove == above, "pick the side with more space, preferring above on ties");
        Assert(1080f - layout.TopLeftY - layout.Height == expectedY, "clamp against the chosen edge");
        Inside(layout, 0, 0, 100, 54, 1920, 1080);
    }
}

static void ExtremeViewport()
{
    Assert(!PurseCounterPolicy.TryComputeLayout(501, 502, 61, 71, 500, 60, 7, 13, 1920, 1080, 0, out _),
        "reject a viewport narrower and shorter than one digit");
    Assert(!PurseCounterPolicy.TryComputeLayout(501, 502, 61, 71, 500, 60, 119, 32, 1920, 1080, int.MaxValue, out _),
        "reject a viewport one pixel too narrow for ten digits");
    Assert(!PurseCounterPolicy.TryComputeLayout(501, 502, 61, 71, 500.25f, 60, 12, 32, 1920, 1080, 0, out _),
        "fractional edges leave fewer usable integer pixels");
    var tight = Compute(501, 502, 61, 71, 500.25f, 60.25f, 12.75f, 16.75f, 1920, 1080, 0);
    Assert(tight.TopLeftX == 501f && tight.TopLeftY == 1003f && tight.Width == 12f && tight.Height == 16f,
        "shrink margins to fit a complete 2x glyph");
    Inside(tight, 500.25f, 60.25f, 12.75f, 16.75f, 1920, 1080);
    var clipped = Compute(2, 20, 1010, 1070, -80.25f, 1000.25f, 110f, 120f, 1920, 1080, 42);
    Inside(clipped, -80.25f, 1000.25f, 110f, 120f, 1920, 1080);
}

static void InvalidLayout()
{
    Assert(!Try(width: 0f) && !Try(height: -1f) && !Try(width: float.PositiveInfinity)
        && !Try(height: float.NaN) && !Try(x: float.NegativeInfinity) && !Try(y: float.NaN), "invalid camera");
    Assert(!Try(sw: 0) && !Try(sh: -1), "invalid screen");
    Assert(!Try(minX: float.NaN) && !Try(maxX: float.PositiveInfinity) && !Try(minY: float.NaN)
        && !Try(maxY: float.NegativeInfinity) && !Try(maxX: 100f) && !Try(maxY: 90f), "invalid bag bounds");
    Assert(!Try(x: 1400f) && !Try(y: -800f) && !Try(width: 0.5f), "no usable screen intersection");
    Assert(!Try(x: float.MaxValue, width: float.MaxValue) && !Try(y: float.MaxValue, height: float.MaxValue),
        "reject overflow in camera bounds");

    static bool Try(float minX = 100f, float maxX = 140f, float minY = 100f, float maxY = 140f,
        float x = 0f, float y = 0f, float width = 1280f, float height = 720f, int sw = 1280, int sh = 720)
        => PurseCounterPolicy.TryComputeLayout(minX, maxX, minY, maxY, x, y, width, height, sw, sh, 0, out _);
}

static void ExtractExactDigitsWithoutAllocating()
{
    Span<byte> digits = stackalloc byte[10];
    int[] edges = [int.MaxValue, -1, int.MinValue];
    for (int coins = 0; coins <= 2048; coins++) CheckDigits(coins, digits);
    foreach (int coins in edges) CheckDigits(coins, digits);

    bool shortDestinationRejected = false;
    try
    {
        PurseCounterPolicy.ExtractDigits(int.MaxValue, digits[..9]);
    }
    catch (ArgumentException error) when (error.ParamName == "destination")
    {
        shortDestinationRejected = true;
    }
    Assert(shortDestinationRejected, "reject a destination one digit too short");

    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int pass = 0; pass < 4; pass++)
    {
        for (int coins = 0; coins <= 2048; coins++) CountAndExtract(coins, digits);
        foreach (int coins in edges) CountAndExtract(coins, digits);
    }
    long after = GC.GetAllocatedBytesForCurrentThread();
    Assert(after - before == 0, "digit counting and extraction allocate zero bytes");

    static void CheckDigits(int coins, Span<byte> digits)
    {
        digits.Fill(byte.MaxValue);
        string expected = Math.Max(0, coins).ToString(CultureInfo.InvariantCulture);
        int count = PurseCounterPolicy.ExtractDigits(coins, digits);
        Assert(count == expected.Length && count == PurseCounterPolicy.DigitCount(coins), "exact digit count");
        for (int i = 0; i < count; i++) Assert(digits[i] == expected[i] - '0', "exact digits, most significant first");
        if (count < digits.Length) Assert(digits[count] == byte.MaxValue, "leave the unused buffer intact");
    }

    static void CountAndExtract(int coins, Span<byte> digits) =>
        Assert(PurseCounterPolicy.DigitCount(coins) == PurseCounterPolicy.ExtractDigits(coins, digits),
            "count matches extracted length");
}

static void QuantizeAlpha()
{
    Assert(PurseCounterPolicy.QuantizeAlpha(-1f) == 0, "clamp low");
    Assert(PurseCounterPolicy.QuantizeAlpha(0.0201f) == 2, "round above the cutoff");
    Assert(PurseCounterPolicy.QuantizeAlpha(0.624f) == 62, "round down");
    Assert(PurseCounterPolicy.QuantizeAlpha(0.626f) == 63, "round up");
    Assert(PurseCounterPolicy.QuantizeAlpha(1.02f) == 100, "clamp high");
}

static PurseCounterLayout Compute(float minX, float maxX, float minY, float maxY,
    float x, float y, float w, float h, int sw, int sh, int coins)
{
    Assert(PurseCounterPolicy.TryComputeLayout(minX, maxX, minY, maxY, x, y, w, h, sw, sh, coins, out var layout),
        "valid layout");
    return layout;
}

static void Inside(PurseCounterLayout layout, float x, float y, float w, float h, int sw, int sh)
{
    float top = sh - layout.TopLeftY, bottom = top - layout.Height;
    Assert(layout.TopLeftX >= MathF.Ceiling(MathF.Max(0, x))
        && layout.TopLeftX + layout.Width <= MathF.Floor(MathF.Min(sw, x + w))
        && bottom >= MathF.Ceiling(MathF.Max(0, y))
        && top <= MathF.Floor(MathF.Min(sh, y + h)), "inside the integer viewport and screen");
    Assert(IsInteger(layout.TopLeftX) && IsInteger(layout.TopLeftY) && IsInteger(layout.Width) && IsInteger(layout.Height),
        "whole pixel coordinates and dimensions");
}

static bool IsInteger(float value) => value == MathF.Round(value);

static void Assert(bool condition, string detail)
{
    if (!condition) throw new Exception(detail);
}

readonly record struct Transition(BottomlessPurseState State, bool Write1, bool Target1, bool Write2, bool Target2);
