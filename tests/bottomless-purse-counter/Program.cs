using System;
using System.Globalization;
using KingdomEnhancedMod;

Action[] tests =
[
    DisabledDoesNotCapture, CaptureApplyAndRestore, RestoreOnModDisable, PreserveIgnoredStock,
    RetryUnresolvedLayers, RepairDriftWithoutRecapture, FadeStatesAndAlpha, InactiveContextHides,
    DesktopResolutions, ClampedEnlargedBagAndLeftBag, SplitScreen, SharedInterfaceCamera,
    ExtremeViewport, InvalidLayout,
    FormatExactCoinsWithoutAllocating, QuantizeAlpha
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

static void DesktopResolutions()
{
    foreach (var (width, height, font) in new[]
    {
        (1280, 720, 26), (1920, 1080, 39), (2560, 1440, 52), (3840, 2160, 58),
        (3440, 1440, 52), (1024, 768, 21)
    })
    {
        var layout = Compute(width * 0.84f, width * 0.98f, height * 0.69f, height * 0.92f,
            0, 0, width, height, width, height, 1000);
        Assert(layout.AlignRight && layout.FontSize == font, $"right-side label and font at {width}x{height}");
        Assert(layout.TopLeftX + layout.Width < width * 0.84f, "left of the bag");
        Assert(layout.TopLeftY > height * 0.08f, "label top below the bag mouth");
        Near(height * 0.69f + (height * 0.92f - height * 0.69f) * 0.36f,
            height - layout.TopLeftY - layout.Height * 0.5f, "lower-middle vertical anchor");
        Inside(layout, 0, 0, width, height, width, height);
    }
}

static void ClampedEnlargedBagAndLeftBag()
{
    var right = Compute(1620, 1910, 550, 1090, 0, 0, 1920, 1080, 1920, 1080, int.MaxValue);
    Assert(right.AlignRight && right.TopLeftX + right.Width < 1620f, "2x bag at right edge");
    var left = Compute(0, 235, 900, 1080, 0, 0, 1920, 1080, 1920, 1080, 7);
    Assert(!left.AlignRight && left.TopLeftX > 235f, "left edge bag hugs label to its right");
    Inside(right, 0, 0, 1920, 1080, 1920, 1080);
    Inside(left, 0, 0, 1920, 1080, 1920, 1080);
    var sameDigits = Compute(0, 235, 900, 1080, 0, 0, 1920, 1080, 1920, 1080, 999);
    Assert(sameDigits == left, "width is stable across one to three digits");
    var fourDigits = Compute(0, 235, 900, 1080, 0, 0, 1920, 1080, 1920, 1080, 1000);
    Assert(fourDigits.Width > left.Width, "width grows for four digits");
}

static void SplitScreen()
{
    foreach (var (x, y, w, h, bagMin, bagMax, alignRight) in new[]
    {
        (0, 0, 960, 1080, 720, 955, true),
        (960, 0, 960, 1080, 965, 1200, false),
        (0, 0, 1920, 540, 1700, 1915, true),
        (0, 540, 1920, 540, 5, 220, false)
    })
    {
        var layout = Compute(bagMin, bagMax, y + h - 160, y + h - 3, x, y, w, h, 1920, 1080, 2000);
        Assert(layout.AlignRight == alignRight, "anchor follows the owning camera");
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
        Inside(layout, viewport.X, viewport.Y, viewport.Width, viewport.Height, 1920, 1080);
    }
    var left = new PurseCounterViewport(0, 0, 960, 1080);
    Assert(left.TryClipForBag(PurseCounterSplit.LeftRight, 990, 1000, 1920, 1080, out var own) && own == left,
        "an already isolated camera keeps its viewport");
    var target = new PurseCounterViewport(0, 0, 960, 540);
    Assert(target.MapPoint(450, 275, shared) == (900f, 550f), "scaled render target maps to uGUI display pixels");
}

static void ExtremeViewport()
{
    var narrow = Compute(501, 502, 61, 71, 500, 60, 7, 13, 1920, 1080, int.MaxValue);
    Inside(narrow, 500, 60, 7, 13, 1920, 1080);
    Assert(narrow.Width == 1f && narrow.Height == 1f, "keep a positive rect in a sub-margin viewport");
    var clipped = Compute(2, 10, 1010, 1070, -80, 1000, 110, 120, 1920, 1080, int.MaxValue);
    Inside(clipped, -80, 1000, 110, 120, 1920, 1080);
}

static void InvalidLayout()
{
    Assert(!Try(width: 0f) && !Try(height: -1f) && !Try(width: float.PositiveInfinity)
        && !Try(height: float.NaN) && !Try(x: float.NegativeInfinity) && !Try(y: float.NaN), "invalid camera");
    Assert(!Try(sw: 0) && !Try(sh: -1), "invalid screen");
    Assert(!Try(minX: float.NaN) && !Try(maxX: float.PositiveInfinity) && !Try(minY: float.NaN)
        && !Try(maxY: float.NegativeInfinity) && !Try(maxX: 100f) && !Try(maxY: 90f), "invalid bag bounds");
    Assert(!Try(x: 1400f) && !Try(y: -800f) && !Try(width: 0.5f), "no usable screen intersection");

    static bool Try(float minX = 100f, float maxX = 140f, float minY = 100f, float maxY = 140f,
        float x = 0f, float y = 0f, float width = 1280f, float height = 720f, int sw = 1280, int sh = 720)
        => PurseCounterPolicy.TryComputeLayout(minX, maxX, minY, maxY, x, y, width, height, sw, sh, 0, out _);
}

static void FormatExactCoinsWithoutAllocating()
{
    var held = new string[2049];
    for (int i = 0; i < held.Length; i++)
    {
        held[i] = PurseCounterPolicy.FormatCoins(i);
        Assert(held[i] == i.ToString(CultureInfo.InvariantCulture), "exact cached digits");
    }
    Assert(ReferenceEquals(held[0], PurseCounterPolicy.FormatCoins(int.MinValue)), "negative counts use cached zero");
    Assert(PurseCounterPolicy.FormatCoins(2049) == "2049", "uncached count");
    Assert(PurseCounterPolicy.FormatCoins(int.MaxValue) == "2147483647", "largest integer");
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int pass = 0; pass < 4; pass++)
        for (int i = 0; i < held.Length; i++)
            Assert(ReferenceEquals(held[i], PurseCounterPolicy.FormatCoins(i)), "cache returns the same reference");
    long after = GC.GetAllocatedBytesForCurrentThread();
    Assert(after == before, "cached formatter allocates zero bytes");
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
    const float epsilon = 0.001f;
    float top = sh - layout.TopLeftY, bottom = top - layout.Height;
    Assert(layout.TopLeftX >= Math.Max(0, x) - epsilon && layout.TopLeftX + layout.Width <= Math.Min(sw, x + w) + epsilon
        && bottom >= Math.Max(0, y) - epsilon && top <= Math.Min(sh, y + h) + epsilon, "inside viewport and screen");
}

static void Near(float expected, float actual, string detail) => Assert(Math.Abs(expected - actual) < 0.001f, detail);

static void Assert(bool condition, string detail)
{
    if (!condition) throw new Exception(detail);
}

readonly record struct Transition(BottomlessPurseState State, bool Write1, bool Target1, bool Write2, bool Target2);
