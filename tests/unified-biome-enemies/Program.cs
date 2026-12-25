using System;
using System.Linq;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.UnifiedBiomeEnemiesPolicy;

var tests = new Action[]
{
    RegularBoundaries, BloodMoonBoundaries, RetaliationBoundaries, UnsupportedWaves,
    ExistingEnemies, KnightArcherRatio, CountMultipliers, EffectiveDays, PoolNames
};
int failed = 0;
foreach (var test in tests)
{
    try
    {
        test();
        Console.WriteLine("PASS " + test.Method.Name.Replace("<<Main>$>g__", "").Split('|')[0]);
    }
    catch (Exception e)
    {
        Console.Error.WriteLine("FAIL " + test.Method.Name + ": " + e.Message);
        failed++;
    }
}
Console.WriteLine($"total: passed={tests.Length - failed} failed={failed}");
return failed == 0 ? 0 : 1;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Expect(UnifiedEnemySupplement actual, int crushers, int knights, int archers, int stealers, int gauntlets, string label)
{
    Check((actual.Crushers, actual.Knights, actual.Archers, actual.BossWithStealers, actual.GauntletBosses)
        == (crushers, knights, archers, stealers, gauntlets),
        $"{label}: got ({actual.Crushers}, {actual.Knights}, {actual.Archers}, {actual.BossWithStealers}, {actual.GauntletBosses}), "
        + $"expected ({crushers}, {knights}, {archers}, {stealers}, {gauntlets})");
}

static UnifiedEnemySupplement Supplement(UnifiedWaveKind kind, int day, float scale = 1f,
    int crushers = 0, int knights = 0, int archers = 0, int stealers = 0, int gauntlets = 0)
    => ComputeSupplement(kind, day, scale, crushers, knights, archers, stealers, gauntlets);

static void Boundaries(UnifiedWaveKind kind, (int crusher, int knight, int stealer, int gauntlet)[] expected)
{
    int[] days = { 7, 8, 11, 12, 14, 15, 17, 18, 19, 20, 21, 22, 24, 25, 29, 30, 34, 35, 39, 40, 44, 45, 49, 50 };
    Check(days.Length == expected.Length, "boundary fixture length");
    for (int i = 0; i < days.Length; i++)
    {
        var (crusher, knight, stealer, gauntlet) = expected[i];
        Expect(Supplement(kind, days[i]), crusher, knight, knight * 5, stealer, gauntlet, $"{kind} day {days[i]}");
    }
}

static void RegularBoundaries() => Boundaries(UnifiedWaveKind.Regular, new[]
{
    (0,0,0,0), (0,0,0,0), (0,0,0,0), (0,0,0,0), (0,0,0,0), (0,0,0,0),
    (0,0,0,0), (1,0,0,0), (1,0,0,0), (1,0,0,0), (1,0,0,0), (1,1,0,0),
    (1,1,0,0), (1,1,0,0), (1,1,0,0), (1,1,0,0), (1,1,0,0), (2,1,1,0),
    (2,1,1,0), (2,1,1,1), (2,1,1,1), (2,2,1,1), (2,2,1,1), (2,2,1,1)
});

static void BloodMoonBoundaries() => Boundaries(UnifiedWaveKind.BloodMoon, new[]
{
    (0,0,0,0), (0,0,0,0), (0,0,0,0), (1,0,0,0), (1,0,0,0), (1,1,0,0),
    (1,1,0,0), (1,1,0,0), (1,1,0,0), (1,1,0,0), (1,1,0,0), (1,1,0,0),
    (1,1,0,0), (2,1,1,0), (2,1,1,0), (2,1,1,1), (2,1,1,1), (2,2,1,1),
    (2,2,1,1), (3,2,1,1), (3,2,1,1), (3,2,2,1), (3,2,2,1), (3,2,2,2)
});

static void RetaliationBoundaries() => Boundaries(UnifiedWaveKind.Retaliation, new[]
{
    (0,0,0,0), (1,0,0,0), (1,0,0,0), (1,0,0,0), (1,0,0,0), (1,1,0,0),
    (1,1,0,0), (1,1,0,0), (1,1,0,0), (2,1,0,0), (2,1,0,0), (2,1,0,0),
    (2,1,0,0), (2,1,0,0), (2,1,0,0), (2,1,0,0), (2,1,0,0), (3,2,0,0),
    (3,2,0,0), (3,2,0,0), (3,2,0,0), (3,2,0,0), (3,2,0,0), (3,2,0,0)
});

static void UnsupportedWaves()
{
    Boundaries(UnifiedWaveKind.Unsupported, Enumerable.Repeat((0,0,0,0), 24).ToArray());
    foreach (var kind in Enum.GetValues<UnifiedWaveKind>())
        Expect(Supplement(kind, -1, 5f), 0, 0, 0, 0, 0, "negative day");
    Expect(Supplement((UnifiedWaveKind)99, 100, 5f), 0, 0, 0, 0, 0, "unknown wave");
}

static void ExistingEnemies()
{
    const UnifiedWaveKind kind = UnifiedWaveKind.BloodMoon;
    Expect(Supplement(kind, 50, crushers: 1), 0, 2, 10, 2, 2, "existing crusher");
    Expect(Supplement(kind, 50, knights: 1), 3, 0, 0, 2, 2, "existing knight");
    Expect(Supplement(kind, 50, archers: 1), 3, 2, 0, 2, 2, "existing archer");
    Expect(Supplement(kind, 50, stealers: 1), 3, 2, 10, 0, 2, "existing stealer");
    Expect(Supplement(kind, 50, gauntlets: 1), 3, 2, 10, 2, 0, "existing gauntlet");
    Expect(Supplement(kind, 50, 5f, 1, 1, 1, 1, 1), 0, 0, 0, 0, 0, "all present");
    Expect(Supplement(kind, 50, 1f, -1, -1, -1, -1, -1), 3, 2, 10, 2, 2, "negative existing counts");
}

static void KnightArcherRatio()
{
    Check(ArchersPerKnight == 5 && MaxCrushers == 6 && MaxKnights == 4
        && MaxBossWithStealers == 3 && MaxGauntletBosses == 3, "ratio and caps");
    foreach (var kind in Enum.GetValues<UnifiedWaveKind>())
    foreach (int day in new[] { 15, 22, 35, 45, 50 })
    foreach (float scale in new[] { 1f, 1.5f, 2f, 5f })
    {
        var actual = Supplement(kind, day, scale);
        Check(actual.Archers == actual.Knights * 5 && actual.Knights <= 4, "knight/archer pairing");
    }
    Expect(Supplement(UnifiedWaveKind.Regular, 22), 1, 1, 5, 0, 0, "one squad");
    Expect(Supplement(UnifiedWaveKind.Regular, 22, 5), 5, 4, 20, 0, 0, "capped squads");
}

static void CountMultipliers()
{
    const UnifiedWaveKind kind = UnifiedWaveKind.BloodMoon;
    foreach (float scale in new[] { 1f, 0.5f, 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        Expect(Supplement(kind, 50, scale), 3, 2, 10, 2, 2, "neutral scale " + scale);
    Expect(Supplement(kind, 50, 1.5f), 4, 3, 15, 3, 3, "ties round to even");
    Expect(Supplement(kind, 50, 2f), 6, 4, 20, 3, 3, "double");
    Expect(Supplement(kind, 50, 5f), 6, 4, 20, 3, 3, "fivefold");
    Expect(Supplement(kind, 50, float.MaxValue), 6, 4, 20, 3, 3, "finite overflow");
    Expect(Supplement(kind, 7, 5f), 0, 0, 0, 0, 0, "scale cannot unlock early");
}

static void EffectiveDays()
{
    foreach (float scale in new[] { 1f, 0.5f, 0f, -2f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        Check(ComputeEffectiveDay(15, scale) == 15, "neutral timeline " + scale);
    Check(ComputeEffectiveDay(3, 1.5f) == 4 && ComputeEffectiveDay(5, 1.5f) == 8, "ties to even");
    Check(ComputeEffectiveDay(15, 2f) == 30 && ComputeEffectiveDay(15, 5f) == 75, "timeline growth");
    Check(ComputeEffectiveDay(-10, 5f) == 0 && ComputeEffectiveDay(0, 5f) == 0, "nonpositive day");
    Check(ComputeEffectiveDay(int.MaxValue, float.MaxValue) == int.MaxValue, "overflow saturation");
    Expect(Supplement(UnifiedWaveKind.Retaliation, ComputeEffectiveDay(10, 2f)), 2, 1, 5, 0, 0, "effective retaliation day");
}

static void PoolNames()
{
    string[] expected = { "GreedProjectile", "CrownStealer", "DroppableBossGauntlet", "DroppableBossMask",
        "Crusher", "GreedKnight", "GreedArcher", "BossWithCrownstealer" };
    Check(TargetPoolPrefabNames.SequenceEqual(expected), "deterministic dependency order");
    Check(TargetPoolPrefabNames.All(name => !IsExcludedEnemyName(name)), "excluded enemy registered");
    Check(IsExcludedEnemyName("Lurker") && IsExcludedEnemyName("lUrKeR") && !IsExcludedEnemyName(null), "exclusion");
}
