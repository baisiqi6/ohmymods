using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.FarmPastureCritter;
using static KingdomEnhancedMod.FarmPastureDepthContract;
using static KingdomEnhancedMod.FarmSpecialistKind;

(string Name, Action Run)[] tests =
{
    ("two-plot placement and outer farmland avoidance", Placement),
    ("saved pasture blocks native and #603 farmland expansion", PlotOverlap),
    ("intact wall clearance and deterministic side selection", Walls),
    ("pasture signs require a non-winter Mu Niu farm with full fields and a clear site", SignOffering),
    ("winter retirement preserves refund ownership for an unfinished sign payment", WinterSignPayment),
    ("saved pasture placement and active cycle survive winter transitions", SavedPastureInWinter),
    ("12-coin settlement and native refund ownership", Payment),
    ("campaign, challenge and island save round trip", Persistence),
    ("farm and island indexes agree across edits and repeated decoding", PersistenceIndexes),
    ("care schedule and 70–80% idle time", Cadence),
    ("scatter, manure, flight and four-second fish feeding", Feeding),
    ("night pauses chores and lets a released throw land", Night),
    ("one to two completed cycles pay two to four coins", Yield),
    ("pasture land depths preserve native ordering, clamp animal slots and handle invalid layer Z", LandDepths),
    ("five curated pasture themes repeat with seed modulo five", ThemeRosters),
    ("white and warm-oat sheep select idle, walking, gathering and sleep frames", SheepFrames),
    ("groom Pow-Recolor matches the four native outfit and warm skin variants", GroomPowRecolorColors),
    ("hay choreography, cooldown, pile fade and night reset", HayChoreCycleAndNightReset),
    ("legacy pasture at a farm without Mu Niu issues initial tools only after rebind", InitialTools),
    ("4-coin replacement prioritizes keeper, hides covered jobs and rearms after purchase", Rebuy),
    ("winter daylight pays gold and each specialist retreats independently", SpecialistWork),
    ("shelter leisure uses distinct bounded positions and valid caretaker frames", Leisure),
    ("optional citizen and tool positions round trip and discard non-finite coordinates", CitizenSnapshot),
    ("caretaker, hay, pen, bucket and pitchfork PNG headers and dual hut variants", () => { PastureAtlasHeaders(); PenVariants(); })
};
int failed = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine("PASS " + test.Name);
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine("FAIL " + test.Name + " — " + e.Message);
    }
}
Console.WriteLine($"FarmPastureTests: {tests.Length - failed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

static void LandDepths()
{
    (string Name, float LocalZ, Func<float, float> Resolve)[] layers =
    {
        ("Player", 1.00f, z => SafeLayerZ(z) + 1.00f),
        ("ToolDrop", 1.19f, ResolveToolDropDepth),
        ("Sign", 1.198f, ResolveSignDepth),
        ("FrontFence", 1.20f, ResolveFrontFenceDepth),
        ("Throw", 1.22f, ResolveThrowDepth),
        ("HayCarry", 1.225f, ResolveHayCarryDepth),
        ("Keeper", 1.24f, ResolveKeeperDepth),
        ("Groom", 1.242f, ResolveGroomDepth),
        ("Animal[0]", 1.28f, z => ResolveAnimalDepth(z, 0)),
        ("Animal[1]", 1.29f, z => ResolveAnimalDepth(z, 1)),
        ("Animal[2]", 1.30f, z => ResolveAnimalDepth(z, 2)),
        ("Animal[3]", 1.31f, z => ResolveAnimalDepth(z, 3)),
        ("Animal[4]", 1.32f, z => ResolveAnimalDepth(z, 4)),
        ("Animal[5]", 1.33f, z => ResolveAnimalDepth(z, 5)),
        ("Animal[6]", 1.34f, z => ResolveAnimalDepth(z, 6)),
        ("Animal[7]", 1.35f, z => ResolveAnimalDepth(z, 7)),
        ("HayStack", 1.36f, ResolveHayStackDepth),
        ("Grain", 1.375f, ResolveGrainDepth),
        ("ManureA", 1.38f, ResolveManureADepth),
        ("ManureB", 1.385f, ResolveManureBDepth),
        ("HayPile", 1.39f, ResolveHayPileDepth),
        ("BackFence", 1.42f, ResolveBackFenceDepth),
        ("FarmhouseBack", 1.60f, z => SafeLayerZ(z) + 1.60f),
        ("Shop", 2.00f, z => SafeLayerZ(z) + 2.00f)
    };

    foreach (var (layerZ, expectedBase) in new[]
    {
        (0f, 0f), (0.5f, 0.5f), (float.NaN, 0f), (float.PositiveInfinity, 0f), (float.NegativeInfinity, 0f)
    })
    {
        Check(SafeLayerZ(layerZ) == expectedBase, $"wrong depth base for layer Z {layerZ}");
        float previous = float.NegativeInfinity;
        foreach (var (name, localZ, resolve) in layers)
        {
            float depth = resolve(layerZ);
            float expected = expectedBase + localZ;
            Check(Math.Abs(depth - expected) < 0.000001f, $"{name} depth at layer Z {layerZ}: expected {expected}, got {depth}");
            Check(previous < depth, $"{name} depth {depth} must be behind {previous} at layer Z {layerZ}");
            previous = depth;
        }

        float first = ResolveAnimalDepth(layerZ, int.MinValue);
        float last = ResolveAnimalDepth(layerZ, int.MaxValue);
        Check(first == ResolveAnimalDepth(layerZ, 0) && last == ResolveAnimalDepth(layerZ, 7),
            $"animal indices were not clamped at layer Z {layerZ}");
        Check(ResolveGroomDepth(layerZ) < first && first < last && last < ResolveHayStackDepth(layerZ),
            $"clamped animal depths must stay between groom and hay stack at layer Z {layerZ}");
    }
}

static void GroomPowRecolorColors()
{
    (float R, float G, float B)[] outfits =
    {
        (0.710f, 0.710f, 0.423f), (0.741f, 0.306f, 0f),
        (0.580f, 0.365f, 0.140f), (0.533f, 0f, 0.094f)
    };
    float[] skinValues = { 0.18f, 0.25f, 0.21f, 0.31f };
    Check(FarmPasturePolicy.GroomColorVariantCount == 4, "expected a four-slot dye palette");
    for (uint seed = 0; seed < 16; seed++)
    {
        uint variant = seed % 4u;
        var outfit = FarmPasturePolicy.GroomOutfitRgb(seed);
        var skin = FarmPasturePolicy.GroomSkinRgb(seed);
        Check(FarmPasturePolicy.GroomColorVariant(seed) == variant && outfit == outfits[variant],
            $"incorrect outfit for seed {seed}");
        Check(InRange(outfit) && InRange(skin) && skin.R >= skin.G && skin.G >= skin.B,
            $"invalid RGB channels for seed {seed}");
        Check(outfit == FarmPasturePolicy.GroomOutfitRgb(seed + 4u) && skin == FarmPasturePolicy.GroomSkinRgb(seed + 4u),
            "seeds sharing an Android material slot must have identical colors");
        float v = skinValues[variant];
        float brightness = 0.97f - v * 0.65f;
        float chroma = brightness * (0.19f + v / 5f);
        Near(brightness, skin.R);
        Near(brightness - chroma + v * 20f / 60f * chroma, skin.G);
        Near(brightness - chroma, skin.B);
    }
    Check(FarmPasturePolicy.HsbToRgb(-0.25f, 1f, 1f) == (0.5f, 0f, 1f)
        && FarmPasturePolicy.HsbToRgb(1.75f, 1f, 1f) == (0.5f, 0f, 1f), "hue does not wrap");
    Check(FarmPasturePolicy.HsbToRgb(1f, 0f, 1.5f) == (1f, 1f, 1f)
        && FarmPasturePolicy.HsbToRgb(0f, 0f, -0.5f) == (0f, 0f, 0f), "RGB channels do not clamp");

    static bool InRange((float R, float G, float B) rgb)
        => rgb.R is >= 0f and <= 1f && rgb.G is >= 0f and <= 1f && rgb.B is >= 0f and <= 1f;
}

static void HayChoreCycleAndNightReset()
{
    float? firstCooldown = null;
    foreach (uint seed in new[] { 0u, 1u, 627u, uint.MaxValue })
    {
        for (int side = -1; side <= 1; side += 2)
        {
            var chore = new FarmPastureHayChore(seed);
            float x = 1.15f * side;
            Check(chore.Cooldown is >= 12f and <= 18f, "initial cooldown outside 12–18 seconds");
            Check(chore.Cooldown == new FarmPastureHayChore(seed).Cooldown, "initial cooldown changes for the same seed");
            Check(!Tick(chore.Cooldown, phase: FarmPasturePhase.Scatter).Active, "started during grain scatter");
            Near(0f, chore.Cooldown);
            Check(!Tick(0.01f, idleRemaining: 6.49f).Active, "started too late in idle");
            Check(Tick(0.01f, idleRemaining: 6.5f).Active && chore.Stage == FarmPastureHayStage.ToStack, "did not start at the idle threshold");
            var walking = Tick(0.1f);
            Check(walking.Pace > 0f && walking.Facing == side && x * side > 1.15f, "groom did not walk toward the outer stack");
            Check(Tick(2f).ReadyAttack && chore.Stage == FarmPastureHayStage.ForkReady, "did not ready at the stack");
            Near(side * FarmPastureHayChore.GroomStackStandOffset, x);
            Check(!Tick(0.29f).TriggerAttack, "fork fired before the ready pose");
            var fork = Tick(0.02f);
            Check(chore.Stage == FarmPastureHayStage.ForkStrike && fork.TriggerAttack && fork.ReadyAttack
                && fork.StackShaken && !fork.Carrying, "fork strike did not shake the stack");
            Near(0.55f, chore.StackShakeTimer);
            Check(!Tick(0.34f).Carrying && chore.Stage == FarmPastureHayStage.ForkStrike, "picked up hay before the fork strike finished");
            var carry = Tick(0.02f);
            Check(chore.Stage == FarmPastureHayStage.ToPen && carry.Carrying && carry.Facing == -side
                && carry.ResetAttack && !carry.ReadyAttack && carry.StackShaken, "did not carry toward the pen after the strike");
            Check(!Tick(0.20f).StackShaken, "stack shake outlasted its timer");
            var dropReady = Tick(1f);
            Check(chore.Stage == FarmPastureHayStage.DropReady && dropReady.Carrying && dropReady.ReadyAttack, "did not ready to drop");
            Near(side * FarmPastureHayChore.GroomDepositStandOffset, x);
            Check(!Tick(0.29f).TriggerAttack, "drop fired before the ready pose");
            var drop = Tick(0.02f);
            Check(chore.Stage == FarmPastureHayStage.DropStrike && drop.TriggerAttack && drop.Carrying && !chore.HasPile, "drop strike entered with invalid hay state");
            Check(Tick(0.13f).Carrying && !chore.HasPile, "hay dropped before the drop strike finished");
            var recover = Tick(0.02f);
            Check(chore.Stage == FarmPastureHayStage.DropRecover && recover.ReadyAttack && !recover.Carrying
                && recover.PileAlpha == 1f && chore.HasPile, "drop recovery did not leave a full pile");
            Near(14f, chore.PileTimer);
            Check(Tick(0.15f).ReadyAttack && chore.Stage == FarmPastureHayStage.DropRecover, "drop recovery ended early");
            var complete = Tick(0.02f);
            Check(chore.Stage == FarmPastureHayStage.Waiting && complete.ResetAttack && !complete.ReadyAttack && !complete.Active,
                "completion left the attack armed");
            Check(chore.Cooldown is >= 28f and <= 40f, "post-chore cooldown outside 28–40 seconds");
            if (side < 0) firstCooldown = chore.Cooldown;
            else Check(chore.Cooldown == firstCooldown, "post-chore cooldown changed with pen side");

            Near(1f, Tick(chore.PileTimer - 2f).PileAlpha);
            Near(0.5f, Tick(1f, night: true).PileAlpha);
            Near(0f, Tick(1f, night: true).PileAlpha);
            Check(!chore.HasPile, "expired pile still attracts animals");

            // Abort at both the strike and carry stages. The second case still has stack shake left.
            foreach (bool abortWhileCarrying in new[] { false, true })
            {
                Tick(chore.Cooldown);
                Tick(2f);
                var strike = Tick(0.30f);
                Check(strike.ReadyAttack && strike.StackShaken, "restart did not reach the fork strike");
                if (abortWhileCarrying) Check(Tick(0.35f).Carrying, "restart did not reach carry");
                var reset = Tick(0.01f, night: true);
                Check(chore.Stage == FarmPastureHayStage.Waiting && reset.ResetAttack && !reset.TriggerAttack
                    && !reset.Active && !reset.ReadyAttack && !reset.Carrying && !reset.StackShaken && chore.Cooldown >= 4f,
                    "night left an active chore, attack, carried hay, or shake");
            }

            FarmPastureHayStep Tick(float dt, float idleRemaining = 27f, bool night = false,
                FarmPasturePhase phase = FarmPasturePhase.Idle)
                => chore.Tick(phase, idleRemaining, night, dt, side, ref x);
        }
    }
}

static void PastureAtlasHeaders([CallerFilePath] string sourcePath = "")
{
    var assets = Path.Combine(Path.GetDirectoryName(sourcePath)!, "../../il2cpp/Assets");
    ReadOnlySpan<byte> signature = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };
    foreach (var (file, width, height) in new[]
    {
        ("FarmPasturePenAtlas.png", 672, 352),
        ("FarmPastureCaretakerAtlas.png", 400, 300), ("FarmPastureHayAtlas.png", 128, 32),
        ("FarmPastureBucketTool.png", 24, 24), ("FarmPasturePitchforkTool.png", 24, 32)
    })
    {
        Span<byte> header = new byte[24];
        using var stream = File.OpenRead(Path.Combine(assets, file));
        stream.ReadExactly(header);
        Check(header[..8].SequenceEqual(signature) && header[12..16].SequenceEqual("IHDR"u8), $"{file} missing PNG header");
        int actualWidth = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
        int actualHeight = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
        Check(actualWidth == width && actualHeight == height, $"{file} expected {width}x{height}, got {actualWidth}x{actualHeight}");
    }
}

static void PenVariants()
{
    Check(FarmPasturePolicy.PenVariantCount == 2, "expected two pen hut variants (A2/C2)");
    var seenBases = new HashSet<int>();
    for (uint i = 0; i < 32; i++)
    {
        uint seed = i << 12;
        int variant = FarmPasturePolicy.PenVariant(seed);
        int rowBase = FarmPasturePolicy.PenBackRowBase(seed);
        Check(variant == (int)(i & 1u), $"seed 0x{seed:x} variant mismatch: {variant}");
        Check(rowBase == (variant == 0 ? 0 : 9), $"seed 0x{seed:x} unexpected row base: {rowBase}");
        seenBases.Add(rowBase);
    }
    Check(seenBases.SetEquals(new[] { 0, 9 }), "expected both A2 (0) and C2 (9) row bases");
}

static void ThemeRosters()
{
    FarmPastureCritter[][] expected =
    {
        new[] { WhiteSheep, BrownSheep, Chicken, GrouseMale, GrouseFemale },
        new[] { PigGreece, PigClassic, PigBamboo, GrouseFemale, Chicken },
        new[] { WhiteSheep, BrownSheep, RabbitNorse, RabbitClassic, RabbitBamboo },
        new[] { GrouseMale, GrouseMale, GrouseFemale, GrouseFemale, Chicken, Chicken },
        new[] { Squirrel, Squirrel, RabbitNorse, GrouseMale, RabbitGreece }
    };
    for (uint seed = 0; seed < 10; seed++)
    {
        var roster = FarmPasturePolicy.ThemeRoster(seed);
        var theme = expected[seed % 5u];
        Check(roster.Length == theme.Length, $"seed {seed} roster count: expected {theme.Length}, got {roster.Length}");
        Check(roster.SequenceEqual(theme), $"seed {seed} roster species or order differs");
    }
}

static void SheepFrames()
{
    (bool Night, bool Moving, bool Gathering, int[] White, int[] WarmOat)[] states =
    {
        (false, false, false, new[] { 1, 0, 1, 0 }, new[] { 9, 8, 9, 8 }),
        (false, true, true, new[] { 5, 2, 3, 4 }, new[] { 13, 10, 11, 12 }),
        (false, false, true, new[] { 6, 7, 6, 7 }, new[] { 12, 13, 10, 11 }),
        (true, true, true, new[] { 14, 14, 14, 14 }, new[] { 15, 15, 15, 15 })
    };
    foreach (var state in states)
    {
        for (int index = 0; index < state.White.Length; index++)
        {
            int white = FarmPasturePolicy.SheepFrame(false, state.Night, state.Moving, state.Gathering, 0.5f, index);
            int warmOat = FarmPasturePolicy.SheepFrame(true, state.Night, state.Moving, state.Gathering, 0.5f, index);
            Check(white == state.White[index] && warmOat == state.WarmOat[index],
                $"wrong sheep frames {white}/{warmOat} for night={state.Night}, moving={state.Moving}, gathering={state.Gathering}, index={index}");
        }
    }
    foreach (float time in new[] { -1f, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
        Check(FarmPasturePolicy.SheepFrame(false, false, false, false, time, -1) == 0,
            $"invalid time {time} or index was not clamped to zero");
}

static void Placement()
{
    var empty = FarmPasturePolicy.Outside(20f, 1, 0f, 0f);
    Near(22.55f, empty.NearEdge);
    Near(6.5f, empty.Max - empty.Min);
    Near(23.40f, empty.SignX);

    var native = FarmPasturePolicy.Outside(20f, -1, -4f, 8f);
    var cow = FarmPasturePolicy.Outside(20f, -1, -4f, 8f + FarmPasturePolicy.PlotWidth);
    Near(-FarmPasturePolicy.PlotWidth, cow.Center - native.Center);
    Near(6.5f, cow.Max - cow.Min);
    Near(cow.NearEdge - 0.85f, cow.SignX);
    Check(!FarmPasturePolicy.Overlaps(cow, cow.NearEdge + 0.35f, cow.NearEdge + 3.60f), "cow plot intersects the pen");
    Check(FarmPasturePolicy.Overlaps(cow, cow.Min - 1f, cow.Min + 0.2f), "adjacent farm conflict missed");
    Check(!FarmPasturePolicy.Overlaps(cow, cow.Max, cow.Max + 3f), "edge contact counted as overlap");
    Near(4f + 1.625f + 0.35f, FarmPasturePolicy.Outside(0f, 1, 4f, 0f).NearEdge);
    Check(FarmPasturePolicy.FarmKeyMilli(-12.341f) == -1234
        && FarmPasturePolicy.FarmKeyMilli(-12.344f) == -1234, "coordinate key changes inside the same centi-unit");
}

static void PlotOverlap()
{
    const float width = FarmPasturePolicy.PlotWidth;
    const float half = width * 0.5f;
    foreach (var site in new[] { new FarmPastureSite(10f, 1), new FarmPastureSite(-10f, -1) })
    {
        Check(!FarmPasturePolicy.OverlapsPlot(site, site.Min - half, width), "left edge contact blocked an adjacent plot");
        Check(!FarmPasturePolicy.OverlapsPlot(site, site.Max + half, width), "right edge contact blocked an adjacent plot");
        Check(FarmPasturePolicy.OverlapsPlot(site, site.Min - half + 0.125f, width), "partial left overlap was missed");
        Check(FarmPasturePolicy.OverlapsPlot(site, site.Max + half - 0.125f, width), "partial right overlap was missed");
        Check(FarmPasturePolicy.OverlapsPlot(site, site.Center, width), "plot inside a pasture was allowed");

        float outerNativePlot = site.NearEdge - site.Side * (half + 0.35f);
        Check(!FarmPasturePolicy.OverlapsPlot(site, outerNativePlot, width), "existing native plot was blocked");
        Check(FarmPasturePolicy.OverlapsPlot(site, outerNativePlot + site.Side * width, width), "next native or Mu Niu plot was allowed");
    }
}

static void Walls()
{
    var right = new FarmPastureSite(10f, 1);
    var left = new FarmPastureSite(-10f, -1);
    Check(!FarmPasturePolicy.FitsWall(right, false, 200f), "broken wall admitted");
    Check(!FarmPasturePolicy.FitsWall(right, true, 17.84f), "right wall margin");
    Check(!FarmPasturePolicy.FitsWall(left, true, -17.84f), "left wall margin");
    Check(FarmPasturePolicy.FitsWall(left, true, -17.86f), "left intact wall margin");
    Check(FarmPasturePolicy.FitsWall(right, true, 17.86f), "right intact wall margin");
    Check(FarmPasturePolicy.Prefer(left, 3f, right, 3f), "tie should pick left");
    Check(!FarmPasturePolicy.Prefer(right, 3f, left, 3f), "tie depends on scan order");
    Check(FarmPasturePolicy.Prefer(right, 3.1f, left, 3f), "larger outside margin should win");
}

static void SignOffering()
{
    Check(!FarmPasturePolicy.CanOfferSign(isWinter: true, canSpawnNewFarmland: false, hasMuNiu: true), "winter admitted a sign at a full farm");
    Check(!FarmPasturePolicy.CanOfferSign(isWinter: true, canSpawnNewFarmland: true, hasMuNiu: true), "winter admitted a sign at an expanding farm");
    Check(!FarmPasturePolicy.CanOfferSign(isWinter: false, canSpawnNewFarmland: true, hasMuNiu: true), "native fields still have room to grow");

    Check(!FarmPasturePolicy.CanOfferSign(isWinter: false, canSpawnNewFarmland: false, hasMuNiu: false),
        "a full farm without Mu Niu admitted a sign");

    const float farmX = 20f;
    const float outerPlotOffset = 8f;
    const float plotWidth = FarmPasturePolicy.PlotWidth;
    var site = FarmPasturePolicy.Outside(farmX, 1, 4f, outerPlotOffset + plotWidth / 2f);
    Near(2f * plotWidth, site.Max - site.Min);
    Check(FarmPasturePolicy.CanOfferSign(isWinter: false, canSpawnNewFarmland: false, hasMuNiu: true)
        && FarmPasturePolicy.FitsWall(site, intact: true, wallX: 40f)
        && !FarmPasturePolicy.OverlapsPlot(site, farmX + outerPlotOffset, plotWidth),
        "full farm with two clear plots outside its native fields should admit a sign");
}

static void WinterSignPayment()
{
    const long payer = 71;
    var payment = new FarmPasturePayment();
    Check(FarmPasturePolicy.CanOfferSign(isWinter: false, canSpawnNewFarmland: false, hasMuNiu: true) && payment.TryArm(payer),
        "valid sign could not start payment before winter");
    Check(!payment.CanSettle(payer, completed: false, floatingCoins: FarmPasturePolicy.Price - 1),
        "partial payment could settle");

    Check(!FarmPasturePolicy.CanOfferSign(isWinter: true, canSpawnNewFarmland: false, hasMuNiu: true), "unbuilt sign remained eligible at winter onset");
    Check(FarmPasturePolicy.OwnsUnsettledPayment(payment.Settled, selected: true, completing: false, hasCompleting: false),
        "retiring the selected sign lost ownership of its floating coins");
    Check(!FarmPasturePolicy.OwnsUnsettledPayment(payment.Settled, selected: true, completing: false, hasCompleting: true),
        "retiring the selected sign claimed another payable's floating coins");
    payment.Release();
    Check(payment.Payer == 0 && !payment.CanSettle(payer, completed: true, floatingCoins: FarmPasturePolicy.Price),
        "cancelled payment could still settle");
}

static void SavedPastureInWinter()
{
    const string campaign = "challenge:3";
    const int land = 0, farmKey = 2000;
    var document = FarmPastureDocument.Decode("");
    var built = new FarmPastureRecord { Campaign = campaign, Land = land, FarmKeyMilli = farmKey, Side = 1, NearEdge = 30f };
    Check(document.TryAdd(built), "could not save the built pasture");
    string saved = document.Encode();
    var cycle = new FarmPastureCycle(657u);
    float idleDuration = FarmPastureCycle.Duration(FarmPasturePhase.Idle);
    cycle.Tick(idleDuration * (1f - cycle.Progress) + 0.5f, day: true);
    Check(cycle.Phase == FarmPasturePhase.Bucket, "pasture cycle did not start before winter");

    Check(!FarmPasturePolicy.CanOfferSign(isWinter: true, canSpawnNewFarmland: true, hasMuNiu: true), "winter admitted a new sign");
    var loaded = FarmPastureDocument.Decode(saved).Find(campaign, land, farmKey);
    Check(loaded != null && loaded.Site.SamePlacement(built.Site), "saved pasture could not be loaded in winter");
    cycle.Tick(FarmPastureCycle.Duration(FarmPasturePhase.Bucket), day: true);
    Check(cycle.Phase == FarmPasturePhase.Scatter && !cycle.Resting, "built pasture cycle stopped in winter");

    Check(!FarmPasturePolicy.CanOfferSign(isWinter: false, canSpawnNewFarmland: true, hasMuNiu: true), "spring regrowth admitted a new sign");
    cycle.Tick(FarmPastureCycle.Duration(FarmPasturePhase.Scatter), day: true);
    Check(cycle.Phase == FarmPasturePhase.Scoop && !cycle.Resting, "built pasture cycle restarted during spring regrowth");
    Check(document.Encode() == saved, "saved pasture record changed across seasons");
}

static void InitialTools()
{
    const string oldJson = """
        {"Campaigns":[],"Farms":[{"Campaign":"challenge:3","Land":1,"FarmKeyMilli":0,"Side":-1,"NearEdge":-14}]}
        """;
    var document = FarmPastureDocument.Decode(oldJson);
    var farm = document.Find("challenge:3", 1, 0);
    Check(!FarmPasturePolicy.CanOfferSign(false, false, false) && farm.Site.Side == -1,
        "an existing pasture should load even with no Mu Niu");
    Check(!FarmPasturePolicy.NeedsInitialTool(farm.InitialToolsIssued, rebound: false, hasCitizen: false),
        "issued a legacy tool before actor restore");
    Check(FarmPasturePolicy.NeedsInitialTool(farm.InitialToolsIssued, rebound: true, hasCitizen: false)
        && !FarmPasturePolicy.NeedsInitialTool(farm.InitialToolsIssued, rebound: true, hasCitizen: true),
        "initial tools must fill each empty role once and skip a restored citizen");
    var tools = new[] { PastureKeeper, PastureGroom }
        .Where(_ => FarmPasturePolicy.NeedsInitialTool(farm.InitialToolsIssued, rebound: true, hasCitizen: false)).ToArray();
    Check(tools.SequenceEqual(new[] { PastureKeeper, PastureGroom }), "empty legacy pasture did not need one pair");
    farm.InitialToolsIssued = true;
    farm = FarmPastureDocument.Decode(document.Encode()).Find("challenge:3", 1, 0);
    Check(farm.InitialToolsIssued && !FarmPasturePolicy.NeedsInitialTool(farm.InitialToolsIssued, true, false),
        "a second load repeated the initial issue");
}

static void Rebuy()
{
    Check(FarmPasturePolicy.RebuyPrice == 4, "wrong replacement price");
    Check(Offer(false, true, true, true, 0, 0) == None
        && Offer(true, false, true, true, 0, 0) == None, "premature replacement");
    Check(Offer(true, true, true, true, 0, 0) == PastureKeeper, "keeper not served first");
    Check(Offer(true, true, true, true, 2, 0) == PastureGroom, "covered keeper blocked an uncovered groom");
    Check(Offer(true, true, true, true, 2, 1) == None, "ground tools already cover both jobs");
    Check(Offer(true, true, false, false, 0, 0) == None, "other pastures' missing jobs opened a staffed stake");
    Check(Offer(true, true, true, true, 1, 0) == PastureKeeper, "one tool incorrectly covered two missing keepers");

    var payment = new FarmPasturePayment();
    for (int i = 0; i < 2; i++)
    {
        Check(payment.TryArm(82) && !payment.CanSettle(82, true, 12, FarmPasturePolicy.RebuyPrice)
            && payment.CanSettle(82, true, 4, FarmPasturePolicy.RebuyPrice), "replacement price or rearm failed");
        payment.Settle();
        Check(!payment.CanSettle(82, true, 4, FarmPasturePolicy.RebuyPrice), "settled payment could replay");
        payment.Reset();
        Check(!payment.CanSettle(82, true, 4, FarmPasturePolicy.RebuyPrice), "reset preserved the previous payer");
    }

    static FarmSpecialistKind Offer(bool issued, bool rebound, bool keeperMissing, bool groomMissing, int buckets, int forks)
        => FarmPasturePolicy.RebuyKind(issued, rebound, keeperMissing, groomMissing, 2, buckets, 1, forks);
}

static void SpecialistWork()
{
    bool daylight = FarmPasturePolicy.CanWorkAtPasture(true, false, 12f, 19f, false);
    Check(daylight && !FarmPasturePolicy.CanOfferSign(true, false, true), "winter work incorrectly follows construction rules");
    Check(!FarmPasturePolicy.CanWorkAtPasture(false, false, 0f, 19f, false), "night should retreat");
    Check(!FarmPasturePolicy.CanWorkAtPasture(true, true, 12f, 19f, false), "red moon should retreat");
    Check(!FarmPasturePolicy.CanWorkAtPasture(true, false, 18f, 19f, false), "dusk should retreat");
    Check(!FarmPasturePolicy.CanWorkAtPasture(true, false, 12f, 19f, true), "nearby danger should retreat");
    var site = new FarmPastureSite(22f, 1);
    Check(FarmPasturePolicy.ThreatNearby(40f, site, new[] { 44f })
        && !FarmPasturePolicy.ThreatNearby(24f, site, new[] { 44f }), "actor threat range incorrectly tied both jobs");
    Check(FarmPasturePolicy.ThreatNearby(2f, site, new[] { site.Max + 6f })
        && !FarmPasturePolicy.ThreatNearby(2f, site, new[] { site.Max + 6.01f }), "pond edge threat range wrong");

    var cycle = new FarmPastureCycle(659u);
    float before = cycle.Progress;
    Check(cycle.Tick(45f, false) == 0 && cycle.Progress == before, "unstaffed keeper cycle produced work");
    var (phase, idle) = FarmPasturePolicy.GroomSchedule(cycle, keeperWorking: false);
    var hay = new FarmPastureHayChore(659u);
    float x = 1.15f;
    for (int i = 0; i < 400 && !hay.HasPile; i++) hay.Tick(phase, idle, false, 0.1f, 1f, ref x);
    Check(hay.HasPile && cycle.Progress == before, "groom cannot feed animals independently");
    Check(cycle.Tick(90f, daylight) > 0, "keeper cannot produce gold independently on a winter day");
}

static void Leisure()
{
    Near(20f, ZhugeMuNiuPolicy.HomeShelterCenter(2, 20f, 0f, insideWalls: true));
    Near(0f, ZhugeMuNiuPolicy.HomeShelterCenter(2, 20f, 0f, insideWalls: false));
    var keeper = new PastureKeeperLeisureState();
    var groom = new PastureGroomLeisureState();
    var frames = new HashSet<int>();
    var keeperDirections = new HashSet<bool>();
    var groomDirections = new HashSet<bool>();
    bool groomWalk = false, groomStop = false;
    for (int i = 0; i < 600; i++)
    {
        var k = keeper.Advance(0.1f, 20f);
        var g = groom.Advance(0.1f, 20f);
        Check(k.TargetX is >= 20f - FarmPasturePolicy.ShelterOffset and <= 20f - FarmPasturePolicy.InnerShelterOffset
            && g.TargetX is >= 20f + FarmPasturePolicy.InnerShelterOffset and <= 20f + FarmPasturePolicy.ShelterOffset,
            "leisure positions overlapped or escaped the shelter");
        Check(MathF.Abs(k.TargetX - (20f - ZhugeMuNiuLeisureState.WalkHalfWidth)) > FarmPasturePolicy.ActorMatchDistance
            && MathF.Abs(g.TargetX - (20f + ZhugeMuNiuLeisureState.WalkHalfWidth)) > FarmPasturePolicy.ActorMatchDistance,
            "pasture shelter spots overlapped Mu Niu operator corridor");
        Check(k.Frame is >= 0 and <= 15 or >= 40 and <= 43, "keeper left the valid leisure frames");
        frames.Add(k.Frame);
        keeperDirections.Add(k.FacingRight);
        groomDirections.Add(g.FacingRight);
        groomWalk |= g.Speed > 0f;
        groomStop |= g.Speed == 0f;
    }
    Check(frames.Any(frame => frame is >= 1 and <= 7) && frames.Any(frame => frame is >= 8 and <= 15)
        && frames.Any(frame => frame >= 40) && keeperDirections.Count == 2
        && groomDirections.Count == 2 && groomWalk && groomStop, "leisure choreography lacked variation");
    foreach (var phase in Enum.GetValues<FarmPasturePhase>())
        foreach (float p in new[] { float.NegativeInfinity, -2f, 0f, 0.5f, 1f, 2f, float.NaN, float.PositiveInfinity })
            Check(FarmPasturePolicy.KeeperWorkFrame(phase, p) is >= 0 and < 40, "invalid caretaker work frame");
    Check(keeper.Advance(float.NaN, 20f).Frame is >= 0 and <= 43
        && groom.Advance(float.PositiveInfinity, 20f).Speed is >= 0f and <= 0.6f,
        "non-finite time escaped the leisure state machine");
}

static void CitizenSnapshot()
{
    const string json = """
        {"Campaigns":[],"Farms":[
          {"Campaign":"challenge:3","Land":1,"FarmKeyMilli":0,"Side":-1,"NearEdge":-14},
          {"Campaign":"challenge:3","Land":2,"FarmKeyMilli":0,"Side":1,"NearEdge":14,"InitialToolsIssued":true,
           "KeeperActorX":22.25,"GroomActorX":24.5,
           "KeeperToolXs":[-2.125,0,8.5],"GroomToolXs":[1.75]}]}
        """;
    var document = FarmPastureDocument.Decode(json);
    var old = document.Find("challenge:3", 1, 0);
    Check(!old.InitialToolsIssued && old.KeeperActorX == null && old.GroomActorX == null
        && old.KeeperToolXs == null && old.GroomToolXs == null, "legacy defaults changed");
    var current = FarmPastureDocument.Decode(document.Encode()).Find("challenge:3", 2, 0);
    Check(current.InitialToolsIssued && current.KeeperActorX == 22.25f && current.GroomActorX == 24.5f
        && current.KeeperToolXs.SequenceEqual(new[] { -2.125f, 0f, 8.5f })
        && current.GroomToolXs.SequenceEqual(new[] { 1.75f }), "position snapshot lost data");

    // Pre-decay spawn X lets castle-relocated survivors rebind while missing/decayed roles reject nearby ordinary farmhouse sleepers.
    var decayMatches = new List<(int SavedIndex, int LiveIndex)>();
    var savedActorXs = new[] { current.KeeperActorX!.Value, current.GroomActorX!.Value };
    var preDecaySpawnXs = new[] { 2.4f, current.KeeperActorX.Value + 0.0002f, current.GroomActorX.Value - 1.0f };
    FarmSpecialistCitizen.MatchNearestIndices(savedActorXs, preDecaySpawnXs, FarmPasturePolicy.ActorMatchDistance, decayMatches);
    Check(decayMatches.Count == 1 && decayMatches[0] == (0, 1),
        "decay recovery must match via exact pre-decay spawn X and leave dead roles unmatched against nearby farmhouse farmers");

    var shelterMisses = new List<(int SavedIndex, int LiveIndex)>();
    var keeperHome = 20f - FarmPasturePolicy.ShelterOffset;
    var groomHome = 20f + FarmPasturePolicy.ShelterOffset;
    var muNiuRestLeft = 20f - ZhugeMuNiuLeisureState.WalkHalfWidth;
    var muNiuRestRight = 20f + ZhugeMuNiuLeisureState.WalkHalfWidth;
    FarmSpecialistCitizen.MatchNearestIndices(new[] { keeperHome, groomHome },
        new[] { 19.6f, 20f - FarmPasturePolicy.InnerShelterOffset + 0.1f, muNiuRestLeft, muNiuRestRight },
        FarmPasturePolicy.ActorMatchDistance, shelterMisses);
    Check(shelterMisses.Count == 0,
        "ordinary farmhouse sleeper or surviving Mu Niu operator must not be bound as a decayed pasture specialist");

    // Once pre-bound tools are excluded, re-running tool matching cannot bind a second stray scythe at the same site.
    var toolTracker = new FarmSpecialistTracking<string, string>();
    var savedTools = new[] { -2.125f };
    var liveToolXs = new[] { -2.12f, -2.05f };
    var toolMatches = new List<(int SavedIndex, int LiveIndex)>();
    for (int pass = 0; pass < 2; pass++)
    {
        var unbound = Enumerable.Range(0, liveToolXs.Length).Where(i => !toolTracker.TryGetTool(i, out _)).ToArray();
        if (pass == 0)
        {
            FarmSpecialistCitizen.MatchNearestIndices(savedTools, unbound.Select(i => liveToolXs[i]).ToArray(), 1f, toolMatches);
            foreach (var (_, live) in toolMatches)
                Check(toolTracker.TrackTool(unbound[live], PastureKeeper, "bucket"), "prebind failed");
        }
    }
    Check(toolTracker.TryGetTool(0, out var prebound) && prebound.Kind == PastureKeeper && !toolTracker.TryGetTool(1, out _),
        "single-pass tool prebind leaked or double-bound neighbor scythe");

    current.KeeperActorX = float.NaN;
    current.GroomActorX = float.NegativeInfinity;
    current.GroomToolXs.Add(float.PositiveInfinity);
    current.SanitizeActorAndToolPositions();
    Check(current.KeeperActorX == null && current.GroomActorX == null
        && current.GroomToolXs.SequenceEqual(new[] { 1.75f }), "invalid extension data was not removed");
}

static void Payment()
{
    var receipt = new FarmPasturePayment();
    Check(FarmPasturePolicy.Price == 12, "wrong construction price");
    Check(!receipt.TryArm(0) && !receipt.CanSettle(71, true, 12), "unarmed payment accepted");
    Check(receipt.TryArm(71) && !receipt.TryArm(82), "second player acquired the transaction");
    Check(!receipt.CanSettle(71, false, 12) && !receipt.CanSettle(71, true, 11)
        && !receipt.CanSettle(71, true, 13) && !receipt.CanSettle(82, true, 12), "wrong payment accepted");
    Check(FarmPasturePolicy.OwnsUnsettledPayment(false, true, false, false), "selected partial payment not refundable");
    Check(!FarmPasturePolicy.OwnsUnsettledPayment(false, true, false, true), "refund would drop another payable's coins");
    Check(FarmPasturePolicy.OwnsUnsettledPayment(false, false, true, true), "native completion animation lost its pending payment");
    receipt.Release();
    Check(!receipt.CanSettle(71, true, 12) && receipt.TryArm(82) && receipt.CanSettle(82, true, 12), "save-time cancellation did not disarm and rearm");
    receipt.Settle();
    receipt.Release();
    Check(!receipt.CanSettle(82, true, 12) && !receipt.TryArm(82), "replayed completed payment accepted");
    Check(!FarmPasturePolicy.OwnsUnsettledPayment(true, true, true, true), "completed payment refunded twice");
}

static void Persistence()
{
    var documentType = typeof(FarmPastureDocument);
    var contracts = new[] { documentType, typeof(FarmPastureRecord) }
        .Concat(documentType.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
    foreach (var contract in contracts)
    {
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Check(!contract.GetMembers(Members).Any(member => member is FieldInfo or PropertyInfo
            && member.IsDefined(typeof(JsonIncludeAttribute), inherit: false)),
            $"{contract.Name} uses JsonInclude in the .NET 6 persistence contract");
    }

    const string campaign = "34238b46bc004aea8794792479e05dd2";
    const string another = "a3e82540db774d5bacad67135b3e2099";
    var read = FarmPastureDocument.Decode($$"""
        {"Campaigns":["{{campaign}}","{{another}}"],"Farms":[
          {"Campaign":"{{campaign}}","Land":2,"FarmKeyMilli":-350,"Side":-1,"NearEdge":-17.125},
          {"Campaign":"{{another}}","Land":2,"FarmKeyMilli":-350,"Side":1,"NearEdge":12},
          {"Campaign":"challenge:3","Land":0,"FarmKeyMilli":-350,"Side":1,"NearEdge":2.5}]}
        """);
    Check(read.Campaigns.SequenceEqual(new[] { campaign, another }), "campaign GUID binding order lost");
    Near(-17.125f, read.Find(campaign, 2, -350).Site.NearEdge);
    Check(read.Find(campaign, 2, -350).Site.Side == -1, "saved side lost");
    Near(12f, read.Find(another, 2, -350).Site.NearEdge);
    Near(2.5f, read.Find("challenge:3", 0, -350).Site.NearEdge);
    Check(read.Find(campaign, 0, -350) == null && read.Find("challenge:4", 0, -350) == null, "save leaked across contexts");
    string duplicate = JsonSerializer.Serialize(new { read.Campaigns, Farms = new[] { read.Farms[0], read.Farms[0] } });
    Throws<FormatException>(() => FarmPastureDocument.Decode(duplicate));
    Throws<JsonException>(() => FarmPastureDocument.Decode("{"));
}

static void PersistenceIndexes()
{
    const string campaign = "34238b46bc004aea8794792479e05dd2";
    const string challenge = "challenge:3";
    var document = FarmPastureDocument.Decode("");
    document.Campaigns.Add(campaign);
    Check(document.TryAdd(Record(campaign, 2, -350)) && document.TryAdd(Record(campaign, 2, 900))
        && document.TryAdd(Record(campaign, 3, -350)) && document.TryAdd(Record(challenge, 2, -350)), "add failed");

    for (int pass = 0; pass < 3; pass++)
    {
        var grouped = document.Enumerate(campaign, 2);
        var first = document.Find(campaign, 2, -350);
        var second = document.Find(campaign, 2, 900);
        var otherLand = document.Find(campaign, 3, -350);
        var otherCampaign = document.Find(challenge, 2, -350);
        Check(grouped.Count == 2 && ReferenceEquals(grouped[0], first) && ReferenceEquals(grouped[1], second), "farm and group indexes disagree");
        Check(ReferenceEquals(grouped, document.Enumerate(campaign, 2)), "island lookup rebuilt the group");
        Check(ReferenceEquals(document.Enumerate(campaign, 3).Single(), otherLand)
            && ReferenceEquals(document.Enumerate(challenge, 2).Single(), otherCampaign), "overlapping keys leaked across contexts");
        Check(!document.TryAdd(Record(campaign, 2, -350)) && document.Farms.Count == 4 && grouped.Count == 2, "duplicate changed an index");

        document.Remove(first);
        Check(document.Find(campaign, 2, -350) == null && ReferenceEquals(document.Enumerate(campaign, 2).Single(), second), "removal left a stale index");
        document.Remove(second);
        Check(document.Find(campaign, 2, 900) == null && document.Enumerate(campaign, 2).Count == 0, "last removal left a stale group");
        document = FarmPastureDocument.Decode(document.Encode());
        Check(document.Farms.Count == 2 && document.Find(campaign, 2, -350) == null && document.Enumerate(campaign, 2).Count == 0,
            "removed records returned after decoding");
        Check(document.TryAdd(Record(campaign, 2, -350)) && document.TryAdd(Record(campaign, 2, 900)), "readding removed keys failed");
        document = FarmPastureDocument.Decode(document.Encode());
    }

    static FarmPastureRecord Record(string campaign, int land, int key)
        => new FarmPastureRecord { Campaign = campaign, Land = land, FarmKeyMilli = key, Side = 1, NearEdge = 15f };
}

static void Cadence()
{
    float idle = FarmPastureCycle.Duration(FarmPasturePhase.Idle);
    float work = Enum.GetValues<FarmPasturePhase>().Where(phase => phase != FarmPasturePhase.Idle).Sum(FarmPastureCycle.Duration);
    Check(idle / (idle + work) is >= 0.70f and <= 0.80f, "daytime idle share outside 70–80%");
    for (uint seed = 1; seed <= 120; seed++)
    {
        var start = new FarmPastureCycle(seed);
        float initialIdle = idle * (1f - start.Progress);
        Check(initialIdle / (initialIdle + work) is >= 0.70f and <= 0.80f, "first daytime cycle idle share outside 70–80%");
    }
    var cycle = new FarmPastureCycle(23);
    foreach (var phase in Enum.GetValues<FarmPasturePhase>())
    {
        Check(cycle.Phase == phase, "phase skipped: " + phase);
        Advance(cycle, phase == FarmPasturePhase.Flight ? FarmPasturePhase.Idle : phase + 1);
    }
    Check(cycle.FishFeedLeft > 3.9f, "cycle completed without feeding fish");
}

static void Feeding()
{
    var cycle = new FarmPastureCycle(404);
    Advance(cycle, FarmPasturePhase.Scatter);
    Check(cycle.Gathering && !cycle.HasManure, "animals did not gather for scattering");
    cycle.Tick(1.04f, true);
    Check(cycle.HasManure && cycle.Gathering, "manure did not appear after feeding");
    Advance(cycle, FarmPasturePhase.Scoop);
    Check(cycle.HasManure && cycle.Gathering, "manure missing at start of scooping");
    Advance(cycle, FarmPasturePhase.Carry);
    Check(!cycle.Gathering && !cycle.HasManure && cycle.FishFeedLeft == 0f, "pond or ground changed before the throw");
    Advance(cycle, FarmPasturePhase.Flight);
    Check(cycle.FishFeedLeft == 0f, "feeding started before water impact");
    Advance(cycle, FarmPasturePhase.Idle);
    Check(cycle.FishFeedLeft is > 3.9f and <= 4f, "feeding begins at impact");
    cycle.Tick(4f, true);
    Near(0f, cycle.FishFeedLeft);
}

static void Night()
{
    var cycle = new FarmPastureCycle(18);
    Advance(cycle, FarmPasturePhase.Scatter);
    float phaseProgress = cycle.Progress;
    Check(cycle.Tick(100f, false) == 0 && cycle.Resting && !cycle.Gathering, "night generated activity");
    Near(phaseProgress, cycle.Progress);
    Advance(cycle, FarmPasturePhase.Flight);
    cycle.Tick(0.1f, false);
    Check(!cycle.Resting && cycle.Phase == FarmPasturePhase.Flight, "sunset interrupted a released throw");
    cycle.Tick(0.75f, false);
    Check(cycle.Resting && cycle.Phase == FarmPasturePhase.Idle && cycle.FishFeedLeft > 3.9f, "night throw did not land before rest");
    Check(cycle.Tick(100f, false) == 0 && cycle.FishFeedLeft == 0f, "night continued work after landing");
    cycle.Tick(0.1f, true);
    Check(!cycle.Resting && cycle.Progress > 0f, "daybreak did not resume chores");
}

static void Yield()
{
    var payouts = new HashSet<int>();
    var intervals = new HashSet<int>();
    for (uint seed = 1; seed <= 32; seed++)
    {
        var cycle = new FarmPastureCycle(seed);
        int sincePayout = 0;
        for (int i = 0; i < 8; i++)
        {
            Check(Advance(cycle, FarmPasturePhase.Flight) == 0, "paid before finished throw");
            int coins = Advance(cycle, FarmPasturePhase.Idle);
            sincePayout++;
            if (coins == 0)
            {
                Check(sincePayout < 2, "more than two cycles between payouts");
                continue;
            }
            Check(coins is >= 2 and <= 4 && sincePayout is 1 or 2, "payout outside advertised range");
            payouts.Add(coins);
            intervals.Add(sincePayout);
            sincePayout = 0;
        }
    }
    Check(payouts.SetEquals(new[] { 2, 3, 4 }) && intervals.SetEquals(new[] { 1, 2 }), "payout and cadence variety missing");
}

static int Advance(FarmPastureCycle cycle, FarmPasturePhase target)
{
    int coins = 0;
    for (int i = 0; i < 1000 && cycle.Phase != target; i++) coins += cycle.Tick(0.051f, true);
    Check(cycle.Phase == target, "timed out reaching " + target);
    return coins;
}

static void Near(float expected, float actual)
    => Check(Math.Abs(expected - actual) < 0.001f, $"expected {expected}, got {actual}");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException("expected " + typeof(T).Name);
}
