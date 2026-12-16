using KingdomEnhancedMod;

var tests = new (string Name, Action Run)[]
{
    ("Stable specialist kind values and independent bindings", SpecialistKinds),
    ("Nearest rebind is globally greedy, stable, and one-to-one", NearestRebind),
    ("Tool promotes, drops on demotion, and promotes again", PromotionCycle),
    ("Lost tools and released citizens reopen capacity", ReleaseCapacity),
    ("Pasture roles restore together without taking Mu Niu actors or tools", PastureRebind),
    ("Coin shield absorbs damage cleanly before dropping tools", CoinShield),
};

foreach (var (name, run) in tests)
{
    run();
    Console.WriteLine($"PASS {name}");
}

static void SpecialistKinds()
{
    Require((int)FarmSpecialistKind.None == 0 && (int)FarmSpecialistKind.MuNiu == 1
        && (int)FarmSpecialistKind.PastureKeeper == 2 && (int)FarmSpecialistKind.PastureGroom == 3);
    var tracking = new FarmSpecialistTracking<int, int>();
    Require(!tracking.TrackTool(10, FarmSpecialistKind.None, 0));
    Require(!tracking.BindCitizen(10, FarmSpecialistKind.None, 0));
    Require(tracking.TrackTool(10, FarmSpecialistKind.MuNiu, 100));
    Require(tracking.BindCitizen(10, FarmSpecialistKind.PastureKeeper, 200));
    Require(tracking.BindCitizen(11, FarmSpecialistKind.PastureGroom, 300));
    Require(!tracking.TrackTool(10, FarmSpecialistKind.PastureGroom, 300));
    Require(!tracking.BindCitizen(10, FarmSpecialistKind.MuNiu, 100));
    Require(tracking.TryGetCitizen(10, out var keeper) && keeper == (FarmSpecialistKind.PastureKeeper, 200));
    Require(tracking.TryGetCitizen(11, out var groom) && groom == (FarmSpecialistKind.PastureGroom, 300));
    Require(tracking.TryGetTool(10, out var tool) && tool.Kind == FarmSpecialistKind.MuNiu && tool.Data == 100);
}

static void NearestRebind()
{
    var matches = new List<(int SavedIndex, int LiveIndex)> { (9, 9) };
    FarmSpecialistCitizen.MatchNearestIndices(new[] { 1f, 2f, 10f }, new[] { 1.75f, 0f, 12f }, 2f, matches);
    Require(matches.SequenceEqual(new[] { (1, 0), (0, 1), (2, 2) }));

    FarmSpecialistCitizen.MatchNearestIndices(new[] { 0f, 0f, float.NaN }, new[] { 0f, 0f, float.PositiveInfinity }, 0f, matches);
    Require(matches.SequenceEqual(new[] { (0, 0), (1, 1) }));

    FarmSpecialistCitizen.MatchNearestIndices(new[] { 8f, 10f, 0f }, new[] { 9f }, 1f, matches);
    Require(matches.SequenceEqual(new[] { (0, 0) }));

    FarmSpecialistCitizen.MatchNearestIndices(new[] { 0f }, new[] { 1f }, 0.99f, matches);
    Require(matches.Count == 0);
    FarmSpecialistCitizen.MatchNearestIndices(Array.Empty<float>(), new[] { 1f }, 1f, matches);
    Require(matches.Count == 0);
}

static void PromotionCycle()
{
    var tracking = new FarmSpecialistTracking<string, string>();
    Require(tracking.TrackTool(1, FarmSpecialistKind.MuNiu, "purchased"));
    Require(tracking.TryGetTool(1, out var purchased) && purchased.TryTransfer());
    Require(tracking.BindCitizen(30, purchased.Kind, "first farmer"));
    Require(!purchased.TryTransfer() && purchased.Transferred);
    Require(tracking.Tools.Count(t => !t.Transferred) == 0);
    Require(tracking.EndTool(1, out var pickedUp) && pickedUp.Transferred);
    Require(!tracking.EndTool(1, out _));

    Require(tracking.TryGetCitizen(30, out var farmer));
    Require(tracking.TrackTool(2, farmer.Kind, "demotion drop"));
    Require(tracking.ReleaseCitizen(30, out var released) && released.Data == "first farmer");
    Require(!tracking.ReleaseCitizen(30, out _));
    Require(tracking.Citizens.Count == 0 && tracking.Tools.Count == 1);

    Require(tracking.TryGetTool(2, out var dropped) && dropped.TryTransfer());
    Require(tracking.BindCitizen(30, dropped.Kind, "reused farmer"));
    Require(tracking.EndTool(2, out _));
    Require(tracking.TryGetCitizen(30, out var rebound) && rebound == (FarmSpecialistKind.MuNiu, "reused farmer"));
    Require(tracking.TrackTool(1, FarmSpecialistKind.PastureKeeper, "reused tool"));
    Require(tracking.TryGetTool(1, out var reused) && !reused.Transferred && reused.Kind == FarmSpecialistKind.PastureKeeper);
}

static void ReleaseCapacity()
{
    var tracking = new FarmSpecialistTracking<int, int>();
    bool CanPurchase(bool unlocked, int capacity) => ZhugeMuNiuPolicy.CanPurchaseMuNiu(unlocked,
        tracking.Citizens.Count(c => c.Kind == FarmSpecialistKind.MuNiu),
        tracking.Tools.Count(t => t.Kind == FarmSpecialistKind.MuNiu && !t.Transferred), capacity);

    Require(!CanPurchase(false, 2) && !CanPurchase(true, 0) && CanPurchase(true, 2));
    Require(tracking.TrackTool(1, FarmSpecialistKind.MuNiu, 10));
    Require(tracking.BindCitizen(2, FarmSpecialistKind.MuNiu, 20));
    Require(tracking.TrackTool(3, FarmSpecialistKind.PastureGroom, 30));
    Require(!CanPurchase(true, 2) && CanPurchase(true, 3));
    Require(tracking.EndTool(1, out var lost) && !lost.Transferred);
    Require(CanPurchase(true, 2) && !CanPurchase(true, 1));
    Require(tracking.ReleaseCitizen(2, out _) && CanPurchase(true, 1));
    tracking.Clear();
    Require(tracking.Tools.Count == 0 && tracking.Citizens.Count == 0);
}

static void PastureRebind()
{
    var tracking = new FarmSpecialistTracking<float, float>();
    var kinds = new[] { FarmSpecialistKind.PastureKeeper, FarmSpecialistKind.PastureGroom, FarmSpecialistKind.PastureKeeper };
    float[] nativeXs = { 9.8f, 9.9f, 10.15f, 21f };
    Require(tracking.BindCitizen(0, FarmSpecialistKind.MuNiu, nativeXs[0]));
    Require(tracking.TrackTool(0, FarmSpecialistKind.MuNiu, nativeXs[0]));
    var matches = new List<(int SavedIndex, int LiveIndex)>();
    foreach (bool tools in new[] { false, true })
    {
        var available = Enumerable.Range(0, nativeXs.Length).Where(i => tools
            ? !tracking.TryGetTool(i, out _) : !tracking.TryGetCitizen(i, out _)).ToArray();
        FarmSpecialistCitizen.MatchNearestIndices(new[] { 10.0f, 10.2f, -25f },
            available.Select(i => nativeXs[i]).ToArray(), tools ? 1f : 1.25f, matches);
        Require(matches.Count == 2);
        foreach (var (saved, live) in matches)
        {
            int id = available[live];
            Require(tools ? tracking.TrackTool(id, kinds[saved], nativeXs[id]) : tracking.BindCitizen(id, kinds[saved], nativeXs[id]));
        }
    }
    Require(tracking.TryGetCitizen(1, out var keeper) && keeper.Kind == FarmSpecialistKind.PastureKeeper);
    Require(tracking.TryGetCitizen(2, out var groom) && groom.Kind == FarmSpecialistKind.PastureGroom);
    Require(tracking.TryGetCitizen(0, out var ox) && ox.Kind == FarmSpecialistKind.MuNiu);
    Require(tracking.TryGetTool(1, out var bucket) && bucket.Kind == FarmSpecialistKind.PastureKeeper);
    Require(tracking.TryGetTool(2, out var fork) && fork.Kind == FarmSpecialistKind.PastureGroom);
    Require(!tracking.TryGetTool(3, out _) && !tracking.TryGetCitizen(3, out _));
}

static void CoinShield()
{
    Require(FarmSpecialistCitizen.UsesCoinShield(FarmSpecialistKind.PastureKeeper));
    Require(FarmSpecialistCitizen.UsesCoinShield(FarmSpecialistKind.PastureGroom));
    Require(!FarmSpecialistCitizen.UsesCoinShield(FarmSpecialistKind.MuNiu));
    Require(!FarmSpecialistCitizen.UsesCoinShield(FarmSpecialistKind.None));

    Require(FarmSpecialistCitizen.EvaluateCoinShieldHit(0, 1) == FarmSpecialistCitizen.CoinShieldOutcome.Ignore);
    Require(FarmSpecialistCitizen.EvaluateCoinShieldHit(1, 0) == FarmSpecialistCitizen.CoinShieldOutcome.Ignore);
    Require(FarmSpecialistCitizen.EvaluateCoinShieldHit(1, -1) == FarmSpecialistCitizen.CoinShieldOutcome.Ignore);
    Require(FarmSpecialistCitizen.EvaluateCoinShieldHit(1, 1) == FarmSpecialistCitizen.CoinShieldOutcome.AbsorbWithCoins);
    Require(FarmSpecialistCitizen.EvaluateCoinShieldHit(3, 2) == FarmSpecialistCitizen.CoinShieldOutcome.AbsorbWithCoins);
    Require(FarmSpecialistCitizen.EvaluateCoinShieldHit(1, 2) == FarmSpecialistCitizen.CoinShieldOutcome.DropRemainingCoinsAndDemote);
}

static void Require(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string expression = "")
{
    if (!condition) throw new InvalidOperationException(expression);
}
