using System;
using KingdomEnhancedMod;

// Compiles the production solver itself. No Unity, game startup, resources, or native calls.
internal static class Program
{
    private static int _checks;
    private static int _failed;
    private static readonly MountIslandFrame Visible = new MountIslandFrame(0f, -5.8f, 312f, 180.8f);
    private static readonly MountIslandFrame Native = new MountIslandFrame(4f, 9.5f, 286.5f, 189.5f);
    private static readonly MountIslandFrame State = new MountIslandFrame(-27f, -25f, -11f, -9f);
    private const float BaseWidth = 98f;
    private const float BaseHeight = 98f * 84f / 228f;

    private static void Check(bool condition, string reason)
    {
        _checks++;
        if (condition) return;
        _failed++;
        Console.WriteLine("FAIL: " + reason);
    }

    private static bool Near(float a, double b, double eps = 0.0001) => Math.Abs(a - b) <= eps;
    private static bool PositiveFinite(in MountIslandFrame r)
        => float.IsFinite(r.X0) && float.IsFinite(r.Y0) && float.IsFinite(r.X1) && float.IsFinite(r.Y1)
        && r.IsValid && float.IsFinite(r.Width) && float.IsFinite(r.Height);

    private static bool Plan(in MountIslandFrame visible, float band, in MountIslandFrame native,
        float width, float height, bool hasState, in MountIslandFrame state,
        out MountIslandFrame upper, out MountIslandFrame row, out MountIslandFrame a,
        out MountIslandFrame b, out float scale)
        => MountIslandCompactLayout.TryPlan(visible, band, native, width, height, hasState, state,
            out upper, out row, out a, out b, out scale);

    private static MountIslandFrame Envelope(in MountIslandFrame shore, bool hasState, in MountIslandFrame state)
    {
        if (!hasState) return shore;
        float cx = (shore.X0 + shore.X1) * 0.5f;
        float cy = (shore.Y0 + shore.Y1) * 0.5f;
        return new MountIslandFrame(Math.Min(shore.X0, cx + state.X0), Math.Min(shore.Y0, cy + state.Y0),
            Math.Max(shore.X1, cx + state.X1), Math.Max(shore.Y1, cy + state.Y1));
    }

    private static void Invariants(in MountIslandFrame visible, float buttonBand, in MountIslandFrame native,
        bool hasState, in MountIslandFrame state, in MountIslandFrame upper, in MountIslandFrame row,
        in MountIslandFrame a, in MountIslandFrame b, float scale, string name)
    {
        var usable = new MountIslandFrame(visible.X0 + 2f, visible.Y0 + 2f,
            visible.X1 - 2f, visible.Y1 - buttonBand - 2f);
        var ea = Envelope(a, hasState, state);
        var eb = Envelope(b, hasState, state);
        Check(PositiveFinite(upper) && PositiveFinite(row) && PositiveFinite(a) && PositiveFinite(b), name + " finite positive outputs");
        Check(upper.IsInside(usable) && row.IsInside(usable), name + " respects mask and button band");
        Check(ea.IsInside(row) && eb.IsInside(row), name + " all state and shore inside row");
        Check(!ea.Intersects(eb) && Near(ea.HorizontalGap(eb), 4f), name + " envelope gap is exactly 4");
        Check(Near((ea.X0 + eb.X1) * 0.5f, (usable.X0 + usable.X1) * 0.5f), name + " envelope pair centered");
        Check(Near(ea.Y0 - row.Y0, 1.5f) && Near(row.Y1 - ea.Y1, 1.5f), name + " no old oversized row reservation");
        Check(Near(upper.Y0 - row.Y1, 2f), name + " native gap is 2");
        Check(Near((row.Y0 + upper.Y1) * 0.5f, (usable.Y0 + usable.Y1) * 0.5f),
            name + " combined block is vertically centered");
        Check(upper.Height <= native.Height * scale + 0.101f, name + " upper hugs the native graphics");
        Check(Near(a.Width, b.Width) && Near(a.Height, b.Height), name + " both shore frames use same scale");
        Check(scale > 0f && scale <= 1f, name + " uniform scale positive and capped at 1");
        Check(MountIslandCompactLayout.TryTransformFrame(native, upper, scale, native, out var transformed)
            && transformed.IsInside(upper), name + " complete native graphics fit upper");
    }

    private static void CurrentGraphicCounterexamples()
    {
        Check(Plan(Visible, 18f, Native, BaseWidth, BaseHeight, true, State,
            out var upper, out var row, out var a, out var b, out float scale), "actual current bounds fit");
        // Closed-form expected for this observed fixture: 180*s + 2 + 3 + 25 + BaseHeight*s/2 = 164.6.
        double usableHeight = (double)Visible.Y1 - Visible.Y0 - 4 - 18;
        double expected = (usableHeight - 2 - 3 - 25) / (180 + BaseHeight / 2.0);
        Check(Near(scale, expected), "actual complete graphics reach ~0.67962");
        Check(scale <= expected && expected - scale <= 1.0 / 16777216.0,
            "returns the feasible low, never the infeasible upper bisection endpoint");
        Check(row.Height < 41f && row.Height < 74.1f, "state envelope uses less than 41 units");
        Check(scale > 0.65f, "original group materially enlarged");
        Check(Near(a.Width / a.Height, 228.0 / 84.0), "shore aspect remains native");
        Check(Near((a.Y0 + a.Y1) * 0.5f, row.Y0 + 26.5f), "root positioned by real lower state edge");
        Check(Math.Abs((a.Y0 + a.Y1) * 0.5f - (row.Y0 + row.Y1) * 0.5f) > 6f,
            "state root is not incorrectly centered in band");
        Invariants(Visible, 18f, Native, true, State, upper, row, a, b, scale, "current");

        Check(Plan(Visible, 18f, Native, BaseWidth, BaseHeight, false, default,
            out var u0, out var r0, out var a0, out var b0, out float noStateScale), "state-free complete graphics fit");
        Check(Near(noStateScale, (164.6 - 2 - 3) / (180 + BaseHeight)), "complete graphics state-free is ~0.73851");
        Invariants(Visible, 18f, Native, false, default, u0, r0, a0, b0, noStateScale, "no-state");

        var terrainOnly = new MountIslandFrame(4f, 9.5f, 286.5f, 176f);
        Check(Plan(Visible, 18f, terrainOnly, BaseWidth, BaseHeight, false, default,
            out _, out _, out _, out _, out float terrainScale)
            && Near(terrainScale, (164.6 - 2 - 3) / (166.5 + BaseHeight)),
            "terrain-only expected scale");
    }

    private static void NarrowAsymmetricAndOrigins()
    {
        var shortVisible = new MountIslandFrame(0f, 0f, 140f, 104f);
        Check(Plan(shortVisible, 18f, Native, BaseWidth, BaseHeight, true, State,
            out var upper, out var row, out var a, out var b, out float scale), "low scale state-extending fixture fits");
        Check(scale < 54f / BaseWidth, "fixed ship extends left beyond scaled shore");
        Check(a.HorizontalGap(b) > 4.1f, "terrain-only gap would miss extending fixed state");
        Invariants(shortVisible, 18f, Native, true, State, upper, row, a, b, scale, "low-scale");

        var offVisible = new MountIslandFrame(1000f, -305.8f, 1312f, -119.2f);
        var offNative = new MountIslandFrame(-796f, 509.5f, -513.5f, 689.5f);
        Check(Plan(offVisible, 18f, offNative, BaseWidth, BaseHeight, true, State,
            out var offUpper, out var offRow, out var offA, out var offB, out float offScale), "nonzero origins fit");
        Check(Plan(Visible, 18f, Native, BaseWidth, BaseHeight, true, State,
            out var origUpper, out _, out var origA, out _, out float origScale), "origin reference fits");
        Check(Near(offScale, origScale) && Near(offA.X0 - origA.X0, 1000f)
            && Near(offA.Y0 - origA.Y0, -300f), "translation does not alter common scale");
        Invariants(offVisible, 18f, offNative, true, State, offUpper, offRow, offA, offB, offScale, "offset");

        var asymmetric = new MountIslandFrame(20f, -7f, 57f, 41f);
        Check(Plan(new MountIslandFrame(-60f, -10f, 240f, 220f), 3f, Native, 98f, BaseHeight,
            true, asymmetric, out var ua, out var ra, out var aa, out var ba, out float sa), "asymmetric right-top state fits");
        Invariants(new MountIslandFrame(-60f, -10f, 240f, 220f), 3f, Native, true, asymmetric,
            ua, ra, aa, ba, sa, "asymmetric");

        var tinyButFeasible = new MountIslandFrame(0f, 0f, 12f, 20f);
        Check(Plan(tinyButFeasible, 0f, new MountIslandFrame(0f, 0f, 30f, 20f), 30f, 20f,
            false, default, out var ut, out var rt, out var at, out var bt, out float st) && st > 0f && st < 0.1f,
            "small feasible window has no magic minimum scale");
        Invariants(tinyButFeasible, 0f, new MountIslandFrame(0f, 0f, 30f, 20f), false, default,
            ut, rt, at, bt, st, "tiny-feasible");

        Check(origUpper.Height >= Native.Height * origScale, "returned low is feasible without post-hoc size clamp");
    }

    private static void LiftAndCenterOverview()
    {
        var liveNative = new MountIslandFrame(4f, 9.5f, 286.5f, 182.5f);
        var live = new MountIslandFrame(2f, -9f, 314f, 184f);
        Check(Plan(live, 18f, liveNative, BaseWidth, BaseHeight, true, State,
            out var liveUpper, out var liveRow, out var liveA, out var liveB, out float liveScale),
            "Windows 2.5.1 16:9 geometry plans");
        Check(Near(liveScale, 0.738, 0.001) && liveUpper.Y0 - liveRow.Y1 == 2f,
            "Windows 16:9 reaches the expected scale and 2-unit gap");
        Check(liveRow.Y0 == -7f && liveUpper.Y1 == 164f && liveUpper.Height >= liveNative.Height * liveScale,
            "height-bound geometry uses both safe edges and preserves native height");
        Invariants(live, 18f, liveNative, true, State, liveUpper, liveRow, liveA, liveB, liveScale, "live 16:9");

        var tall = new MountIslandFrame(2f, -9f, 224f, 210f);
        Check(Plan(tall, 18f, liveNative, BaseWidth, BaseHeight, true, State,
            out var tallUpper, out var tallRow, out var tallA, out var tallB, out float tallScale),
            "width-bound 4:3 geometry plans");
        Check(Near(tallScale, 218.0 / 282.5, 0.0000001), "4:3 scale is bounded by native width");
        Check(tallRow.Y0 > -7f + 8f && tallUpper.Y1 < 190f - 8f, "4:3 lifts the row and leaves room above");
        Check(tallUpper.Y0 - tallRow.Y1 == 2f, "width-bound 4:3 preserves the exact 2-unit gap");
        Check(Near((tallRow.Y0 + tallUpper.Y1) * 0.5f, (-7f + 190f) * 0.5f, 0.001),
            "4:3 centers all 12 islands vertically");
        Invariants(tall, 18f, liveNative, true, State, tallUpper, tallRow, tallA, tallB, tallScale, "width-bound 4:3");

        var roomy = new MountIslandFrame(-500f, -500f, 500f, 500f);
        Check(Plan(roomy, 0f, Native, BaseWidth, BaseHeight, true, State,
            out var roomyUpper, out var roomyRow, out var roomyA, out var roomyB, out float one) && one == 1f,
            "roomy paper stops at exactly scale 1");
        Check(roomyUpper.Y1 < 498f && roomyUpper.Height >= Native.Height,
            "roomy upper holds the native height below the top edge");
        Invariants(roomy, 0f, Native, true, State, roomyUpper, roomyRow, roomyA, roomyB, one, "roomy");
    }

    private static void TransformKeepsNativeGeography()
    {
        Check(Plan(Visible, 18f, Native, BaseWidth, BaseHeight, true, State,
            out var upper, out _, out _, out _, out float scale), "transform fixture planned");
        Check(MountIslandCompactLayout.TryTransformPoint(Native, upper, scale, 4f, 9.5f, out float x0, out float y0)
            && MountIslandCompactLayout.TryTransformPoint(Native, upper, scale, 286.5f, 189.5f, out float x1, out float y1),
            "extreme graphic points transformed");
        // Call again so definite assignment remains explicit rather than conditional local outputs.
        MountIslandCompactLayout.TryTransformPoint(Native, upper, scale, 286.5f, 189.5f, out float xEnd, out float yEnd);
        Check(Near(xEnd - x0, Native.Width * scale) && Near(yEnd - y0, Native.Height * scale),
            "one transform preserves full graphic spacing");
        Check(Near((xEnd + x0) * 0.5f, (upper.X0 + upper.X1) * 0.5f)
            && Near((yEnd + y0) * 0.5f, (upper.Y0 + upper.Y1) * 0.5f), "native union centers in upper");
        var deco = new MountIslandFrame(150f, 110f, 165f, 122f);
        Check(MountIslandCompactLayout.TryTransformFrame(Native, upper, scale, deco, out var transformedDeco)
            && Near(transformedDeco.Width, deco.Width * scale) && Near(transformedDeco.Height, deco.Height * scale),
            "direct decoration shares root transform without individual rebasing");
        Check(!MountIslandCompactLayout.TryTransformPoint(Native, upper, 0f, 4f, 5f, out _, out _)
            && !MountIslandCompactLayout.TryTransformPoint(Native, upper, 1.001f, 4f, 5f, out _, out _),
            "invalid transform scale rejected");
        Check(!MountIslandCompactLayout.TryTransformPoint(Native, upper, scale, float.NaN, 5f, out _, out _)
            && !MountIslandCompactLayout.TryTransformFrame(Native, upper, scale, default, out _),
            "invalid transform input rejected");
    }

    private static void ButtonBandIsAtTop()
    {
        Check(Plan(Visible, 18f, Native, BaseWidth, BaseHeight, true, State,
            out var upper, out var row, out _, out _, out _), "top button contract fixture fits");
        Check(Near(row.Y0, -3.8f), "row starts at bottom safe margin, not above a bottom button band");
        Check(Near(upper.Y1, 160.8f), "upper stops below the native top button band");

        var translated = new MountIslandFrame(1000f, -305.8f, 1312f, -119.2f);
        Check(Plan(translated, 18f, Native, BaseWidth, BaseHeight, true, State,
            out var translatedUpper, out var translatedRow, out _, out _, out _), "translated top button fixture fits");
        Check(Near(translatedRow.Y0, -303.8f), "translated bottom still reserves only safe margin");
        Check(Near(translatedUpper.Y1, -139.2f), "translated top reserves button band plus safe margin");
    }

    private static void NativeWidthCanBeTheBindingLimit()
    {
        var wideNative = new MountIslandFrame(-40f, 20f, 960f, 60f);
        Check(Plan(Visible, 18f, wideNative, BaseWidth, BaseHeight, true, State,
            out var upper, out _, out _, out _, out float scale), "wide native graphics remain feasible");
        // This fixture has 308 usable width and 1000 native width. Height and the fixed-state
        // row have ample room, so native width is the binding limit independently of the solver.
        double expected = 308.0 / 1000.0;
        Check(scale <= expected && Near(scale, expected, 0.0000001), "native width limits scale to feasible ~0.308");
        Check(MountIslandCompactLayout.TryTransformFrame(wideNative, upper, scale, wideNative,
            out var transformed) && transformed.IsInside(upper), "complete wide native bbox maps inside upper");
        Check(Near(transformed.Width, 308.0), "complete mapped native width uses ~308 available units");
    }

    private static void RejectsUnknownContradictoryAndNonFinite()
    {
        void Reject(in MountIslandFrame visible, float button, in MountIslandFrame native,
            float w, float h, bool hasState, in MountIslandFrame state, string name)
        {
            bool ok = Plan(visible, button, native, w, h, hasState, state, out var u, out var r, out var a, out var b, out float s);
            Check(!ok && s == 0f && !u.IsValid && !r.IsValid && !a.IsValid && !b.IsValid, name + " fails with empty outputs");
        }
        Reject(default, 18f, Native, BaseWidth, BaseHeight, true, State, "empty visible");
        Reject(Visible, 18f, default, BaseWidth, BaseHeight, true, State, "empty native union");
        Reject(Visible, -1f, Native, BaseWidth, BaseHeight, true, State, "negative button band");
        Reject(Visible, 190f, Native, BaseWidth, BaseHeight, true, State, "button band consumes paper");
        Reject(Visible, 18f, Native, 0f, BaseHeight, true, State, "zero shore width");
        Reject(Visible, 18f, Native, BaseWidth, -1f, true, State, "negative shore height");
        Reject(Visible, 18f, Native, BaseWidth, BaseHeight, true, default, "unknown state is not empty");
        Reject(Visible, 18f, Native, BaseWidth, BaseHeight, false, State, "no-state flag contradicts provided bbox");
        Reject(Visible, 18f, Native, BaseWidth, BaseHeight, false, new MountIslandFrame(1f, 0f, 0f, 0f),
            "nonzero degenerate state is not explicit default");
        Reject(new MountIslandFrame(0f, 0f, 9f, 20f), 0f, Native, BaseWidth, BaseHeight, false, default,
            "too narrow even for fixed margins");
        Reject(new MountIslandFrame(0f, 0f, 64f, 104f), 18f, Native, BaseWidth, BaseHeight, true, State,
            "fixed state prevents pretending tiny scale fits");
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            Reject(new MountIslandFrame(bad, 0f, 312f, 200f), 0f, Native, BaseWidth, BaseHeight, false, default, "nonfinite visible");
            Reject(Visible, bad, Native, BaseWidth, BaseHeight, true, State, "nonfinite button band");
            Reject(Visible, 18f, new MountIslandFrame(4f, 9f, bad, 189f), BaseWidth, BaseHeight, false, default, "nonfinite native");
            Reject(Visible, 18f, Native, bad, BaseHeight, true, State, "nonfinite base width");
            Reject(Visible, 18f, Native, BaseWidth, BaseHeight, true, new MountIslandFrame(-27f, -25f, bad, -9f), "nonfinite fixed state");
        }
        Reject(new MountIslandFrame(-float.MaxValue, 0f, float.MaxValue, 200f), 0f, Native, BaseWidth, BaseHeight,
            false, default, "float width overflow");
        Reject(Visible, 18f, new MountIslandFrame(-float.MaxValue, 0f, float.MaxValue, 200f), BaseWidth, BaseHeight,
            false, default, "native extent overflow");
        Reject(Visible, 18f, Native, float.Epsilon, float.Epsilon, false, default, "collapsed float shore output");
    }

    private static void ThreeIslandRow()
    {
        const float buttons = 18f;
        var slots = new MountIslandFrame[3];
        var movedSlots = new MountIslandFrame[3];
        float wideScale = 0f;
        foreach (float aspect in new[] { 16f / 9f, 4f / 3f })
        {
            // Use the Win 2.5.1 native graphics/ship fixture with two viewport aspect ratios.
            float width = Visible.Height * aspect;
            var visible = new MountIslandFrame(0f, Visible.Y0, width, Visible.Y1);
            Check(MountIslandCompactLayout.TryPlanRow(visible, buttons, Native, BaseWidth, BaseHeight,
                true, State, 3, out var upper, out var row, slots, out float scale),
                aspect + " viewport fits three shores");
            Check(MountIslandCompactLayout.TryTransformFrame(Native, upper, scale, Native, out var native)
                && native.IsInside(upper) && upper.Y1 <= visible.Y1 - buttons - MountIslandCompactLayout.SafeMargin
                && Near(upper.Y0 - row.Y1, MountIslandCompactLayout.NativeGap), aspect + " native bounds clear row/buttons");

            var first = Envelope(slots[0], true, State);
            var last = Envelope(slots[2], true, State);
            Check(Near((first.X0 + last.X1) * 0.5f, width * 0.5f), aspect + " complete row is centered");
            Check(first.X0 >= row.X0 + MountIslandCompactLayout.RowMargin - 0.0001f &&
                last.X1 <= row.X1 - MountIslandCompactLayout.RowMargin + 0.0001f, aspect + " both outer margins");
            for (int i = 0; i < slots.Length; i++)
            {
                var frame = Envelope(slots[i], true, State);
                Check(frame.IsInside(row) && Near(slots[i].Width, BaseWidth * scale)
                    && Near(slots[i].Height, BaseHeight * scale), aspect + " scaled shore and state inside slot " + i);
                if (i > 0) Check(Near(frame.X0 - Envelope(slots[i - 1], true, State).X1,
                    MountIslandCompactLayout.PairGap), aspect + " state gap before slot " + i);
            }

            var moved = new MountIslandFrame(120f, visible.Y0 - 60f, width + 120f, visible.Y1 - 60f);
            Check(MountIslandCompactLayout.TryPlanRow(moved, buttons, Native, BaseWidth, BaseHeight,
                true, State, 3, out _, out _, movedSlots, out float movedScale)
                && Near(movedScale, scale), aspect + " translated viewport keeps scale");
            for (int i = 0; i < slots.Length; i++)
                Check(Near(movedSlots[i].X0 - slots[i].X0, 120f) &&
                    Near(movedSlots[i].Y0 - slots[i].Y0, -60f), aspect + " slot translates " + i);

            if (wideScale == 0f) wideScale = scale;
            else Check(scale <= wideScale, "4:3 viewport does not enlarge the native graphics");
        }

        // With enough vertical room, the same three-slot fixtures are limited by row width.
        var narrow = new MountIslandFrame(0f, 0f, 175f, 200f);
        Check(MountIslandCompactLayout.TryPlanRow(narrow, buttons, Native, BaseWidth, BaseHeight,
            true, State, 3, out _, out var narrowRow, slots, out _)
            && Near(Envelope(slots[0], true, State).X0 - narrowRow.X0, MountIslandCompactLayout.RowMargin)
            && Near(narrowRow.X1 - Envelope(slots[2], true, State).X1, MountIslandCompactLayout.RowMargin),
            "width-limited row fills the space between outer margins");
        var tooNarrow = new MountIslandFrame(0f, 0f, 61f, 160f);
        Check(!MountIslandCompactLayout.TryPlanRow(tooNarrow, buttons, Native, BaseWidth, BaseHeight,
            true, State, 3, out _, out _, slots, out float refused) && refused == 0f,
            "three fixed boat states cannot overrun the viewport at any scale");
        Check(!MountIslandCompactLayout.TryPlanRow(Visible, buttons, Native, BaseWidth, BaseHeight,
            true, State, 4, out _, out _, slots, out _), "short slot output rejected");
        Check(Plan(Visible, buttons, Native, BaseWidth, BaseHeight, true, State,
            out var legacyUpper, out var legacyRow, out var a, out var b, out float legacyScale)
            && MountIslandCompactLayout.TryPlanRow(Visible, buttons, Native, BaseWidth, BaseHeight, true,
                State, 2, out var twoUpper, out var twoRow, slots, out float twoScale)
            && twoScale == legacyScale && MountIslandOverviewLayout.SameFrame(legacyUpper, twoUpper)
            && MountIslandOverviewLayout.SameFrame(legacyRow, twoRow)
            && MountIslandOverviewLayout.SameFrame(a, slots[0]) && MountIslandOverviewLayout.SameFrame(b, slots[1]),
            "legacy two-slot API returns identical floats");
    }

    private static void EgyptPaper()
    {
        var paper = new MountIslandFrame(0f, 0f, 282f, 175f);
        var native = new MountIslandFrame(0f, 0f, 282f, 175f);
        var slots = new MountIslandFrame[3];
        Check(MountIslandCompactLayout.TryPlanRow(paper, 18f, native, BaseWidth, BaseHeight,
            true, State, 3, out var upper, out var row, slots, out float scale), "Egypt paper fits three shores");
        Check(scale > 0f && upper.Y0 >= row.Y1 + MountIslandCompactLayout.NativeGap - 0.0001f,
            "Egypt native archipelago clears the lower row");
        for (int i = 0; i < slots.Length; i++)
        {
            var frame = Envelope(slots[i], true, State);
            Check(frame.IsInside(row) && Near(slots[i].Width / slots[i].Height, 228f / 84f),
                "Egypt shore canvas and marker fit slot " + i);
            if (i > 0) Check(Near(Envelope(slots[i - 1], true, State).HorizontalGap(frame),
                MountIslandCompactLayout.PairGap), "Egypt shore gap " + i);
        }
    }

    private static void EgyptArc()
    {
        const float aspect = 228f / 84f;
        var boxes = EgyptMapFixture.Graphics;
        var native = EgyptMapFixture.Union;
        var slots = new MountIslandFrame[3];
        var wall = new MountIslandFrame(-150f, -60f, 150f, 65f);
        var wallBoxes = new[] { wall };
        // Real Mac 2.4.7 A_Ra fixed state graphics union (Boat_Egypt Icon + Merchant Egypt).
        var realState = new MountIslandFrame(-27f, -26.1f, -11f, 22.4f);
        foreach (var (w, h) in new[]
        {
            (312f, 194f), (282f, 175f), (380f, 194f), (250f, 180f), (312f, 160f),
            (240f, 180f), (320f, 240f), (256f, 144f), (312f, 150f)
        })
        {
            var visible = new MountIslandFrame(-11f, 7f, w - 11f, h + 7f);
            var usable = new MountIslandFrame(-9f, 9f, w - 13f, h - 13f);
            foreach (bool flatBottom in new[] { false, true })
            foreach (bool hasState in new[] { false, true })
            {
                var state = hasState ? realState : default;
                var obstacles = flatBottom ? wallBoxes : boxes;
                var nativeUnion = flatBottom ? wall : native;
                float maxWidth = flatBottom ? 100f : EgyptMapFixture.MaxTerrainWidth;
                string label = $"Egypt {w}x{h} wall={flatBottom} state={hasState}";
                bool planned = MountIslandCompactLayout.TryPlanEgyptArc(visible, 18f, obstacles, nativeUnion,
                    maxWidth, aspect, hasState, state, out var upper, out var band, slots, out float scale);
                Check(planned, label + " verifies Egypt arc");
                if (!planned) continue;

                float eh = slots[1].Height;
                float rise7 = (slots[0].Y1 - slots[1].Y1) / eh;
                float rise9 = (slots[2].Y1 - slots[1].Y1) / eh;
                float lowGap = (upper.Y0 - slots[1].Y1) / eh;
                const double requiredGap = 2.0001;
                double expectedGap = Math.Max(.16, 17.0 / 84.0 + requiredGap / eh);
                if (hasState)
                {
                    double stateObstacleOffset = flatBottom ? 0d : (boxes[0].Y0 - native.Y0) * scale;
                    expectedGap = Math.Max(expectedGap, (requiredGap + state.Y1 - stateObstacleOffset) / eh - 0.5);
                }
                Check(Near(lowGap, expectedGap), label + $" center gap {lowGap:F4} expected {expectedGap:F4}");

                float center7 = ((slots[0].X0 + slots[0].X1) / 2f - upper.X0) / upper.Width;
                float center8 = ((slots[1].X0 + slots[1].X1) / 2f - upper.X0) / upper.Width;
                float center9 = ((slots[2].X0 + slots[2].X1) / 2f - upper.X0) / upper.Width;
                Check(Near(center8, .5250), label + " center island at nominal position");
                if (flatBottom)
                {
                    Check(Near(center7, .1340) && Near(center9, .9041), label + " unobstructed horizontal centers");
                    for (int i = 0; i < slots.Length; i++)
                    {
                        double gap = requiredGap + (i == 0 ? 15.0 : i == 1 ? 17.0 : 16.0) / 84.0 * eh;
                        if (hasState) gap = Math.Max(gap, requiredGap + state.Y1 - eh / 2.0);
                        Check(Near(upper.Y0 - slots[i].Y1, gap, .001), label + " wall clamps slot " + i);
                    }
                }
                else
                {
                    bool stateExtendsLeft = hasState && slots[1].Width * 0.5f < -state.X0;
                    Check(center7 > .02f && center7 <= .1341f && center9 >= .9040f
                        && center9 < (stateExtendsLeft ? 1.12f : 1.07f),
                        label + " west/east centers clear the Ra/Bata barriers");
                    Check(rise7 > .80f && rise9 > .80f, label + $" raised bays {rise7:F4}/{rise9:F4}");
                    double westLimit = (boxes[2].Y0 - native.Y0) * scale - requiredGap - 15.0 / 84.0 * eh;
                    double eastLimit = (boxes[3].Y0 - native.Y0) * scale - requiredGap - 16.0 / 84.0 * eh;
                    if (hasState)
                        eastLimit = Math.Min(eastLimit, (boxes[3].Y0 - native.Y0) * scale - requiredGap + eh / 2.0 - state.Y1);
                    Check(Near(rise7, Math.Min(.95, lowGap + westLimit / eh))
                        && Near(rise9, Math.Min(.92, lowGap + eastLimit / eh)),
                        label + $" nominal or clamped lifts {rise7:F4}/{rise9:F4}");
                }
                Check(upper.IsInside(usable) && band.IsInside(usable)
                    && Near(upper.Width, nativeUnion.Width * scale) && Near(upper.Height, nativeUnion.Height * scale),
                    label + " exact native affine and safe band");
                if (hasState && !flatBottom && (w, h) is ((312f, 194f) or (282f, 175f) or (250f, 180f) or (312f, 160f)))
                {
                    // The full fixed-state height and its gap below Ra bound the original scale in these viewports.
                    double originalScale = (usable.Height - realState.Height - requiredGap)
                        / (native.Height - (boxes[0].Y0 - native.Y0));
                    Check(Near(scale, originalScale), label + " retains original native scale with fixed state");
                }
                Check(Near(Math.Min(upper.X0, band.X0) + Math.Max(upper.X1, band.X1), usable.X0 + usable.X1)
                    && Near(Math.Min(upper.Y0, band.Y0) + upper.Y1, usable.Y0 + usable.Y1),
                    label + " archipelago is centered on both axes");

                float previousRight = float.NegativeInfinity;
                float bandX0 = float.PositiveInfinity, bandY0 = float.PositiveInfinity;
                float bandX1 = float.NegativeInfinity, bandY1 = float.NegativeInfinity;
                for (int i = 0; i < slots.Length; i++)
                {
                    var shore = slots[i];
                    var envelope = Envelope(shore, hasState, state);
                    Check(Near(shore.Width / shore.Height, aspect) && Near(shore.Width, 1.06 * maxWidth * scale),
                        label + " exact aspect and scale at " + i);
                    Check(envelope.IsInside(band) && envelope.X0 - previousRight >= 4f,
                        label + " state/shore hull gap at " + i);
                    previousRight = envelope.X1;
                    bandX0 = Math.Min(bandX0, envelope.X0); bandY0 = Math.Min(bandY0, envelope.Y0);
                    bandX1 = Math.Max(bandX1, envelope.X1); bandY1 = Math.Max(bandY1, envelope.Y1);
                    EgyptClearance(usable, obstacles, nativeUnion, upper, scale, shore, hasState, state, i, label);
                }
                Check(Near(band.X0, bandX0) && Near(band.Y0, bandY0)
                    && Near(band.X1, bandX1) && Near(band.Y1, bandY1), label + " band equals envelope union");
                if (!flatBottom)
                {
                    float g78 = Envelope(slots[0], hasState, state).HorizontalGap(Envelope(slots[1], hasState, state));
                    float g89 = Envelope(slots[1], hasState, state).HorizontalGap(Envelope(slots[2], hasState, state));
                    bool stateExtendsLeft = hasState && slots[1].Width * 0.5f < -state.X0;
                    Check(stateExtendsLeft ? (g78 >= 4f && g89 >= 4f) : Math.Abs(g78 - g89) <= 0.02f * upper.Width,
                        label + " balanced west/east spacing");
                    Console.WriteLine($"{label} s={scale:F4} width={slots[1].Width:F2} "
                        + $"centers={center7:F4}/{center8:F4}/{center9:F4} rise={rise7:F3}/{rise9:F3} gap={lowGap:F3}");
                }
            }
        }

        var paper = new MountIslandFrame(-180f, -110f, 180f, 115f);
        bool Reject(MountIslandFrame view, MountIslandFrame[] natives, float width, float ratio)
            => !MountIslandCompactLayout.TryPlanEgyptArc(view, 18f, natives, native, width, ratio,
                false, default, out _, out _, slots, out _);
        Check(Reject(paper, null, 106f, aspect) && Reject(paper, Array.Empty<MountIslandFrame>(), 106f, aspect)
            && Reject(paper, new[] { default(MountIslandFrame) }, 106f, aspect)
            && Reject(paper, new[] { new MountIslandFrame(float.NaN, 0f, 1f, 1f) }, 106f, aspect)
            && Reject(paper, boxes, float.NaN, aspect) && Reject(paper, boxes, 106f, 0f)
            && Reject(new MountIslandFrame(0f, 0f, 20f, 25f), boxes, 106f, aspect),
            "Egypt rejects empty, invalid or unfit geometry");
    }

    private static void EgyptClearance(in MountIslandFrame usable, MountIslandFrame[] boxes,
        in MountIslandFrame native, in MountIslandFrame upper, float scale, in MountIslandFrame shore,
        bool hasState, in MountIslandFrame state, int slot, string label)
    {
        float center = (shore.X0 + shore.X1) / 2f;
        float centerY = (shore.Y0 + shore.Y1) / 2f;
        float factor = shore.Width / 228f;
        float cx = center + (slot == 2 ? -2f * factor : 0f);
        float top = shore.Y1 + new[] { 15f, 17f, 16f }[slot] * (shore.Height / 84f);
        var landmark = new MountIslandFrame(cx - 44f * factor, top - 56f * factor, cx + 44f * factor, top);
        var stateAbs = hasState ? new MountIslandFrame(center + state.X0, centerY + state.Y0,
            center + state.X1, centerY + state.Y1) : default;
        Check(landmark.IsInside(usable), label + " landmark lies on paper");
        if (hasState) Check(stateAbs.IsInside(usable), label + " fixed state lies on paper");
        foreach (var box in boxes)
        {
            Check(MountIslandCompactLayout.TryTransformFrame(native, upper, scale, box, out var transformed)
                && !landmark.Intersects(transformed) && !shore.Intersects(transformed)
                && (!hasState || !stateAbs.Intersects(transformed))
                && (landmark.X0 >= transformed.X1 || landmark.X1 <= transformed.X0
                    || landmark.Y1 <= transformed.Y0 - 2f + .0001f)
                && (shore.X0 >= transformed.X1 || shore.X1 <= transformed.X0
                    || shore.Y1 <= transformed.Y0 - 2f + .0001f)
                && (!hasState || stateAbs.X0 >= transformed.X1 || stateAbs.X1 <= transformed.X0
                    || stateAbs.Y1 <= transformed.Y0 - 2f + .0001f),
                label + " full click/landmark/state native clearance for slot " + slot);
        }
    }

    private static int Main()
    {
        CurrentGraphicCounterexamples();
        NarrowAsymmetricAndOrigins();
        LiftAndCenterOverview();
        TransformKeepsNativeGeography();
        ButtonBandIsAtTop();
        NativeWidthCanBeTheBindingLimit();
        RejectsUnknownContradictoryAndNonFinite();
        ThreeIslandRow();
        EgyptPaper();
        EgyptArc();
        Console.WriteLine($"checks={_checks} passed={_checks - _failed} failed={_failed}");
        Console.WriteLine(_failed == 0 ? "RESULT: PASS" : "RESULT: FAIL");
        return _failed == 0 ? 0 : 1;
    }
}
