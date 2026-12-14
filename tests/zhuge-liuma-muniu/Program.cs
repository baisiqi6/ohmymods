using System;
using System.Collections.Generic;
using KingdomEnhancedMod;

var cases = new (string Name, Action Run)[]
{
    ("Liuma job priority", JobPriority),
    ("Liuma same-side barrel batch and native delivery range", BarrelBatch),
    ("Liuma daylight, threats, and wall retreat", Retreat),
    ("Liuma frontier tool selection", FrontierTool),
    ("Liuma wagon chain and atlas rows", WagonChain),
    ("Liuma seven-frame, one-shot material unload", UnloadMaterials),
    ("MuNiu level 1/2 expansion and farmer statue", FarmExpansion),
    ("MuNiu blocked expansion, farthest leaf, and ordinary-farmer exclusion", FieldSelection),
    ("MuNiu dusk, winter, enemy, and disabled release", FieldRelease),
    ("MuNiu furrow bounds, turns, and farming cadence", Furrow),
    ("MuNiu native harvest bonus", Harvest),
};

foreach (var test in cases)
{
    test.Run();
    Console.WriteLine($"PASS {test.Name}");
}
Console.WriteLine($"{cases.Length} Zhuge Slice B policy tests passed.");

static void JobPriority()
{
    Require(ZhugeLiumaPolicy.ChooseJob(true, true, true) == ZhugeLiumaJob.Barrels);
    Require(ZhugeLiumaPolicy.ChooseJob(false, true, true) == ZhugeLiumaJob.Tool);
    Require(ZhugeLiumaPolicy.ChooseJob(false, false, true) == ZhugeLiumaJob.Materials);
    Require(ZhugeLiumaPolicy.ChooseJob(false, false, false) == ZhugeLiumaJob.None);
}

static void BarrelBatch()
{
    int count = 0;
    foreach (int side in new[] { 1, -1, 1, 1, -1, 1, 1, 1, 1 })
        if (ZhugeLiumaPolicy.CanJoinBarrelBatch(count, 1, side, true)) count++;
    Require(count == 6);
    Require(!ZhugeLiumaPolicy.CanJoinBarrelBatch(0, 1, -1, true));
    Require(!ZhugeLiumaPolicy.CanJoinBarrelBatch(0, -1, -1, false));
    Require(!ZhugeLiumaPolicy.CanJoinBarrelBatch(6, -1, -1, true));
    Require(ZhugeLiumaPolicy.CanTakeBarrel(5f, 20f, 3f, 0f, 1));
    Require(ZhugeLiumaPolicy.CanTakeBarrel(-5f, -20f, 3f, 0f, -1));
    Require(!ZhugeLiumaPolicy.CanTakeBarrel(-5f, 20f, 3f, 0f, 1));
    Require(!ZhugeLiumaPolicy.CanTakeBarrel(14f, 20f, 3f, 0f, 1));
    Require(!ZhugeLiumaPolicy.CanTakeBarrel(13f, 20f, 5f, 0f, 1));
    Require(!ZhugeLiumaPolicy.CanTakeBarrel(5f, 20f, 0f, 0f, 1));
    Near(ZhugeLiumaPolicy.BarrelDropX(20f, 1, 1f), 19.5f);
    Near(ZhugeLiumaPolicy.BarrelDropX(-20f, -1, 0.4f), -19.8f);
}

static void Retreat()
{
    Require(!ZhugeLiumaPolicy.MustRetreat(true, false, 16.75f, 18f, false));
    Require(ZhugeLiumaPolicy.MustRetreat(true, false, 16.751f, 18f, false));
    Require(ZhugeLiumaPolicy.MustRetreat(true, true, 12f, 18f, false));
    Require(ZhugeLiumaPolicy.MustRetreat(false, false, 22f, 18f, false));
    Require(ZhugeLiumaPolicy.MustRetreat(true, false, 12f, 18f, true));
    Require(ZhugeLiumaPolicy.ThreatOnRoute(3f, 10f, 26f));
    Require(!ZhugeLiumaPolicy.ThreatOnRoute(3f, 10f, 26.1f));
    Require(ZhugeLiumaPolicy.ThreatOnRoute(-3f, -10f, -26f));
    Require(!ZhugeLiumaPolicy.ThreatOnRoute(-3f, -10f, 1f));
    Require(ZhugeLiumaPolicy.ThreatOnRoute(3f, 3f, -13f));
    Near(ZhugeLiumaPolicy.RefugeX(50f, 0f, 1, 30f, 6), 21.9f);
    Near(ZhugeLiumaPolicy.RefugeX(-50f, 0f, -1, -30f, 2), -26.3f);
    Near(ZhugeLiumaPolicy.RefugeX(-50f, 0f, -1, null, 6), 0f);
    Near(ZhugeLiumaPolicy.RefugeX(2f, 0f, 1, 30f, 6), 2f);
}

static void FrontierTool()
{
    Require(ZhugeLiumaPolicy.IsFrontierTool(22f, 0f, null));
    Require(!ZhugeLiumaPolicy.IsFrontierTool(-21.9f, 0f, null));
    Require(ZhugeLiumaPolicy.IsFrontierTool(-19f, 0f, -18f));
    Require(!ZhugeLiumaPolicy.IsFrontierTool(19f, 0f, 20f));
}

static void WagonChain()
{
    for (int i = 0; i < ZhugeLiumaPolicy.MaxBarrels; i++)
    {
        Near(ZhugeLiumaPolicy.WagonX(10f, true, i), 10f - (i + 1) * 1.1f);
        Near(ZhugeLiumaPolicy.WagonX(10f, false, i), 10f + (i + 1) * 1.1f);
    }
    for (int frame = 0; frame < 8; frame++)
    {
        Require(ZhugeLiumaPolicy.WagonFrame(ZhugeLiumaJob.Barrels, frame, true, true) == 8 + (frame & 3));
        Require(ZhugeLiumaPolicy.WagonFrame(ZhugeLiumaJob.Barrels, frame, true, false) == 12 + (frame & 1));
        Require(ZhugeLiumaPolicy.WagonFrame(ZhugeLiumaJob.Materials, frame, true, true) == 16 + (frame & 3));
        Require(ZhugeLiumaPolicy.WagonFrame(ZhugeLiumaJob.Materials, frame, true, false) == 20 + (frame & 1));
        Require(ZhugeLiumaPolicy.WagonFrame(ZhugeLiumaJob.Tool, frame, true, true) == 24 + (frame & 3));
    }
    Require(ZhugeLiumaPolicy.WagonFrame(ZhugeLiumaJob.Materials, 0, false, false)
        == ZhugeAtlasContract.LiumaCols * ZhugeAtlasContract.LiumaRows - 1);
    Require(ZhugeLiumaPolicy.WagonFrame(ZhugeLiumaJob.Materials, 1, false, true) == 23);
    Require(MathF.Abs(ZhugeAtlasContract.MuNiuPivotY - 3f / 32f) < 1e-6f);
}

static void UnloadMaterials()
{
    ZhugeLiumaMaterialUnload unload = default;
    Require(!unload.Advance(0.07f, true));
    for (int frame = 32; frame <= 38; frame++)
    {
        Require(unload.Frame == frame);
        if (frame < 38) Require(!unload.Advance(0.14f, true));
    }
    Require(unload.Advance(0.08f, true));
    Require(unload.Finished && unload.Frame == 39);
    Require(!unload.Advance(1f, true));

    ZhugeLiumaMaterialUnload expiredOrder = default;
    Require(!expiredOrder.Advance(1f, false));
    Require(expiredOrder.Finished && !expiredOrder.Advance(1f, true));
}

static void FarmExpansion()
{
    Require(ZhugeMuNiuPolicy.MaxFarmlands(1, 4, 4, true) == 5);
    Require(ZhugeMuNiuPolicy.MaxFarmlands(2, 5, 7, true) == 8);
    Require(ZhugeMuNiuPolicy.MaxFarmlands(2, 5, 7, false) == 7);
    Require(ZhugeMuNiuPolicy.MaxFarmlands(0, 4, 4, true) == 4);
    Require(ZhugeMuNiuPolicy.MaxFarmlands(3, 5, 5, true) == 5);
    Require(ZhugeMuNiuPolicy.MaxFarmlands(2, 0, 2, true) == 2);
}

static void FieldSelection()
{
    static float? Select(int nativeMax, List<(float X, bool Farmable, bool HasChild)> fields)
    {
        if (!ZhugeMuNiuPolicy.IsExpanded(fields.Count, nativeMax)) return null;
        float? best = null;
        foreach (var field in fields)
            if (ZhugeMuNiuPolicy.IsCandidateLeaf(field.Farmable, field.HasChild)
                && (!best.HasValue || ZhugeMuNiuPolicy.BetterLeaf(0f, field.X, best.Value))) best = field.X;
        return best;
    }

    var fields = new List<(float, bool, bool)> { (-6f, true, false), (4f, true, true), (8f, true, false) };
    Require(!Select(3, fields).HasValue);
    Require(!Select(5, fields).HasValue);
    fields.Add((-11f, false, false));
    fields.Add((10f, true, false));
    fields.Add((-10f, true, false));
    Near(Select(5, fields).GetValueOrDefault(), 10f);
    Require(ZhugeMuNiuPolicy.BetterLeaf(0f, -11f, 10f));
    Require(!ZhugeMuNiuPolicy.CanUseOrdinaryField(true, true));
    Require(ZhugeMuNiuPolicy.CanUseOrdinaryField(true, false));
    Require(!ZhugeMuNiuPolicy.CanUseOrdinaryField(false, false));
}

static void FieldRelease()
{
    Require(ZhugeMuNiuPolicy.CanPlow(true, false, false, 12f, 18f, false));
    Require(!ZhugeMuNiuPolicy.CanPlow(true, true, false, 12f, 18f, false));
    Require(!ZhugeMuNiuPolicy.CanPlow(true, false, true, 12f, 18f, false));
    Require(!ZhugeMuNiuPolicy.CanPlow(true, false, false, 12f, 18f, true));
    Require(!ZhugeMuNiuPolicy.CanPlow(true, false, false, 17.9f, 18f, false));
    Require(!ZhugeMuNiuPolicy.CanPlow(false, false, false, 3f, 18f, false));
    Require(ZhugeMuNiuPolicy.Release(true, false, false, true) == ZhugeMuNiuRelease.Keep);
    Require(ZhugeMuNiuPolicy.Release(true, true, false, true) == ZhugeMuNiuRelease.Unlink);
    Require(ZhugeMuNiuPolicy.Release(true, true, false, false) == ZhugeMuNiuRelease.Reassign);
    Require(ZhugeMuNiuPolicy.Release(true, false, true, true) == ZhugeMuNiuRelease.Unlink);
    Require(ZhugeMuNiuPolicy.Release(false, false, true, true) == ZhugeMuNiuRelease.Unlink);
    Require(ZhugeMuNiuPolicy.Release(false, false, true, false) == ZhugeMuNiuRelease.Reassign);
    Require(ZhugeMuNiuPolicy.Release(false, false, false, true) == ZhugeMuNiuRelease.Reassign);
}

static void Furrow()
{
    Near(ZhugeMuNiuPolicy.FurrowWidth, 3.25f);
    const float center = 40f;
    var plow = new ZhugeMuNiuPlow(center - 1.45f, true);
    int work = 0;
    for (int i = 0; i < 30 && !plow.Turning; i++)
        if (plow.Advance(0.1f, center)) work++;
    Near(plow.X, center + 1.45f);
    Require(work == 1 && plow.Turning && plow.MovingRight);
    Require(!plow.Advance(0.2f, center));
    Near(plow.X, center + 1.45f);
    Require(plow.Turning && plow.MovingRight && plow.TurnProgress > 0f);
    Require(!plow.Advance(0.23f, center));
    Require(!plow.Turning && !plow.MovingRight);
    for (int i = 0; i < 30 && !plow.Turning; i++)
        if (plow.Advance(0.1f, center)) work++;
    Near(plow.X, center - 1.45f);
    Require(work == 3 && plow.Turning);
}

static void Harvest()
{
    Require(ZhugeMuNiuPolicy.BonusCoins(9, 0, 10, false) == 2);
    Require(ZhugeMuNiuPolicy.BonusCoins(9, 0, 10, true) == 3);
    Require(ZhugeMuNiuPolicy.BonusCoins(8, 0, 10, true) == 0);
    Require(ZhugeMuNiuPolicy.BonusCoins(9, 10, 10, true) == 0);
    Require(ZhugeMuNiuPolicy.BonusCoins(-1, 0, 1, true) == 0);
    Require(ZhugeMuNiuPolicy.BonusCoins(0, 0, 1, true) == 3);
}

static void Require(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string assertion = "")
{
    if (!condition) throw new InvalidOperationException(assertion);
}

static void Near(float actual, float expected)
    => Require(ZhugeTimeMath.NearZero(actual - expected), $"Expected {expected}, got {actual}.");
