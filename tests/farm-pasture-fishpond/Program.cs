using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.FarmPastureCritter;

(string Name, Action Run)[] tests =
{
    ("two-plot placement and outer farmland avoidance", Placement),
    ("saved pasture blocks native and #603 farmland expansion", PlotOverlap),
    ("intact wall clearance and deterministic side selection", Walls),
    ("12-coin settlement and native refund ownership", Payment),
    ("campaign, challenge and island save round trip", Persistence),
    ("farm and island indexes agree across edits and repeated decoding", PersistenceIndexes),
    ("care schedule and 70–80% idle time", Cadence),
    ("scatter, manure, flight and four-second fish feeding", Feeding),
    ("night pauses chores and lets a released throw land", Night),
    ("one to two completed cycles pay two to four coins", Yield),
    ("five curated pasture themes repeat with seed modulo five", ThemeRosters),
    ("white and warm-oat sheep select idle, walking, gathering and sleep frames", SheepFrames)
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
