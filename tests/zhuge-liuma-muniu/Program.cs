using System;
using System.Collections.Generic;
using KingdomEnhancedMod;

var cases = new (string Name, Action Run)[]
{
    ("MuNiu actor, clod, and tool drop depths", MuNiuDepthOrder),
    ("Liuma carried tool, head, and wagon depths", LiumaDepthOrder),
    ("Zhuge ground depth fallbacks and native farmer depth", DepthFallbacks),
    ("Liuma job priority", JobPriority),
    ("Liuma same-side barrel batch and native delivery range", BarrelBatch),
    ("Liuma daylight, threats, and wall retreat", Retreat),
    ("Liuma frontier tool selection", FrontierTool),
    ("Liuma wagon chain and atlas rows", WagonChain),
    ("Liuma seven-frame, one-shot material unload", UnloadMaterials),
    ("MuNiu level 1/2 expansion and farmer statue", FarmExpansion),
    ("MuNiu blocked expansion, farthest leaf, and ordinary-farmer exclusion", FieldSelection),
    ("MuNiu dusk, winter, enemy, and disabled release", FieldRelease),
    ("MuNiu contiguous same-side patrol bounds", PatrolBounds),
    ("MuNiu furrow travel, all eight turn frames, and farming cadence", Furrow),
    ("MuNiu alternating mechanic breaks and resumption", MechanicBreak),
    ("MuNiu harvest ceremony, carry home, and return to field", HarvestCeremony),
    ("MuNiu pending harvest takes priority at break turn", HarvestAtTurn),
    ("MuNiu multi-tile harvest preserves progress toward mechanic breaks", JointMultiTileHarvestAndBreak),
    ("MuNiu retreat preempts every phase and cancels its timers", Preemption),
    ("MuNiu resumes movement from the native knockback position", KnockbackRecovery),
    ("MuNiu native harvest bonus", Harvest),
    ("MuNiu purchase capacity counts operators and ground tools", PurchaseCapacity),
    ("MuNiu shelter center uses farm level and walls", ShelterCenter),
    ("MuNiu walks to shelter smoothly when newly bound without work", RetreatToShelterWalk),
    ("MuNiu shelter leisure cycles through all poses without allocations", ShelterLeisure),
};

foreach (var test in cases)
{
    test.Run();
    Console.WriteLine($"PASS {test.Name}");
}
Console.WriteLine($"{cases.Length} Zhuge Slice B policy tests passed.");

static void MuNiuDepthOrder()
{
    const float wallZ = 0.10f, farmlandZ = 0.60f, playerZ = 1.00f, farmhouseBackZ = 1.60f, shopZ = 2.00f;
    float pavilionRootZ = ZhugeDepthContract.ResolvePavilionRootZ(shopZ);
    float pavilionFrontZ = pavilionRootZ + ZhugeAtlasContract.PavilionFrontLocalZ;
    float muNiuZ = ZhugeDepthContract.ResolveMuNiuDepth(null, 0f);
    float clodZ = ZhugeDepthContract.ResolveMuNiuClodDepth(muNiuZ);
    float dropZ = ZhugeDepthContract.ResolveMuNiuToolDropDepth(0f);

    Near(clodZ, 0.795f);
    Near(muNiuZ, 0.80f);
    Near(dropZ, 1.25f);
    Near(pavilionFrontZ, 2.016f);
    Near(pavilionRootZ, 2.020f);
    Require(wallZ < farmlandZ && farmlandZ < clodZ && clodZ < muNiuZ && muNiuZ < playerZ
        && playerZ < dropZ && dropZ < farmhouseBackZ && farmhouseBackZ < shopZ && shopZ < pavilionFrontZ && pavilionFrontZ < pavilionRootZ);
}

static void LiumaDepthOrder()
{
    const float wallZ = 0.10f, farmlandZ = 0.60f, playerZ = 1.00f;
    float headZ = ZhugeDepthContract.ResolveLiumaHeadDepth(0f);
    float firstWagonZ = ZhugeDepthContract.ResolveLiumaWagonDepth(0f, 0);
    float toolZ = ZhugeDepthContract.ResolveLiumaCarriedToolDepth(firstWagonZ);

    Near(headZ, 0.80f);
    Near(toolZ, 0.798f);
    Require(wallZ < farmlandZ && farmlandZ < toolZ && toolZ < headZ);
    float previousZ = headZ;
    for (int i = 0; i < ZhugeLiumaPolicy.MaxBarrels; i++)
    {
        float wagonZ = ZhugeDepthContract.ResolveLiumaWagonDepth(0f, i);
        Near(wagonZ, 0.802f + i * 0.002f);
        Require(previousZ < wagonZ && wagonZ < playerZ, $"Unexpected depth for wagon {i}: {wagonZ}.");
        previousZ = wagonZ;
    }
}

static void DepthFallbacks()
{
    float[] invalidDepths = { float.NaN, float.PositiveInfinity, float.NegativeInfinity };
    foreach (float layerZ in invalidDepths)
    {
        Require(ZhugeDepthContract.SafeLayerZ(layerZ) == 0f);
        Require(ZhugeDepthContract.ResolveMuNiuDepth(null, layerZ) == 0.80f);
        foreach (float citizenZ in invalidDepths)
            Require(ZhugeDepthContract.ResolveMuNiuDepth(citizenZ, layerZ) == 0.80f);
        Require(ZhugeDepthContract.ResolveMuNiuDepth(0.804f, layerZ) == 0.804f);
        Require(ZhugeDepthContract.ResolveLiumaHeadDepth(layerZ) == 0.80f);
        Require(ZhugeDepthContract.ResolveMuNiuToolDropDepth(layerZ) == 1.25f);
    }

    Near(ZhugeDepthContract.ResolveMuNiuDepth(null, 0.5f), 1.30f);
    Require(ZhugeDepthContract.ResolveMuNiuDepth(0.804f, 0.5f) == 0.804f);
    Near(ZhugeDepthContract.ResolveLiumaWagonDepth(0.5f, -1), 1.302f);
    Near(ZhugeDepthContract.ResolveMuNiuToolDropDepth(0.5f), 1.75f);
}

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
    Require(ZhugeAtlasContract.MuNiuPixelsPerUnit == 32f && ZhugeAtlasContract.LiumaPixelsPerUnit == 32f);
    Require(ZhugeAtlasContract.MuNiuCols == 8 && ZhugeAtlasContract.MuNiuRows == 6);
    Require(ZhugeAtlasContract.MuNiuCellWidth == 48 && ZhugeAtlasContract.MuNiuCellHeight == 32);
    Require(ZhugeAtlasContract.MuNiuPivotX == 0.5f && ZhugeAtlasContract.MuNiuPivotY == 0f);
    Require(ZhugeAtlasContract.LiumaCols == 8 && ZhugeAtlasContract.LiumaRows == 5);
    Require(ZhugeAtlasContract.LiumaCellWidth == 40 && ZhugeAtlasContract.LiumaCellHeight == 32);
    Require(ZhugeAtlasContract.LiumaPivotX == 0.5f && ZhugeAtlasContract.LiumaPivotY == 0f);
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

static void PatrolBounds()
{
    Near(ZhugeMuNiuPolicy.FurrowWidth, 3.25f);
    Check(0f, 13f, 3.55f, 14.45f, 13f, 5f, 9f, 0.9f, 17.01f);
    Check(0f, 9f, 3.55f, 10.45f, 9f, 5f, 13.01f);
    Check(0f, 17f, 3.55f, 18.45f, 17f, 13f, 5f, 9f);
    Check(5f, 40f, 38.55f, 41.45f, 40f, 36f - 0.01f);
    Check(5f, 40f, 38.55f, 41.45f);
    Check(5f, 5.5f, 5.25f, 10.95f, 4f, 5f, 9.5f, 5.5f, float.NaN);
    Check(5f, 5.1f, 5.1f, 6.55f, 5.1f);
    Check(5f, 4.5f, -0.95f, 4.75f, 0.5f, 4.5f, 5.5f);
    Check(5f, 4.9f, 3.45f, 4.9f, 4.9f);

    static void Check(float farm, float field, float min, float max, params float[] centers)
    {
        var bounds = ZhugeMuNiuPolicy.ComputePatrolBounds(farm, field, new List<float>(centers));
        Near(bounds.MinEdge, min);
        Near(bounds.MaxEdge, max);
    }
}

static void Furrow()
{
    var state = new ZhugeMuNiuBehavior(1.2f, false);
    Require(!Step(ref state, 0.1f));
    Near(state.X, 1.2f + 0.165f);
    Require(state.FacingRight);
    WatchPhase(ref state, ZhugeMuNiuPhase.WalkToFurrow, 16, 4);
    Near(state.X, 3f);
    Require(state.MovingRight && state.FacingRight);
    int work = 0;
    for (int i = 0; i < 40 && !state.Turning; i++)
    {
        Require(ZhugeMuNiuBehavior.EmitsDust(in state));
        if (Step(ref state, 0.1f)) work++;
    }
    Near(state.X, 6f);
    Require(work == 1 && state.Turning && state.MovingRight);
    WatchTurn(ref state, true);
    for (int i = 0; i < 40 && !state.Turning; i++)
        if (Step(ref state, 0.1f)) work++;
    Near(state.X, 3f);
    Require(work == 3 && state.Turning && !state.MovingRight);
    WatchTurn(ref state, false);

    Step(ref state, 0.1f, min: 4f, max: 5f);
    Near(state.X, 4f + 0.115f);
    Step(ref state, 0.1f, min: 3f, max: 4f);
    Near(state.X, 4f);
    Require(state.Turning);
}

static void WatchTurn(ref ZhugeMuNiuBehavior state, bool right)
{
    for (int frame = 8; frame <= 15; frame++)
    {
        Require(state.Turning && state.MovingRight == right && state.FacingRight == right);
        Require(!ZhugeMuNiuBehavior.EmitsDust(in state));
        Require(ZhugeMuNiuBehavior.FrameFor(in state, 0f) == frame);
        // Sample the center of each subsequent frame, finishing exactly at 0.75s.
        float dt = frame == 8 ? 0.140625f : frame == 15 ? 0.046875f : 0.09375f;
        Require(!Step(ref state, dt));
        Near(state.X, right ? 6f : 3f);
    }
    Require(!state.Turning && state.MovingRight != right && state.FacingRight != right);
}

static void MechanicBreak()
{
    var state = new ZhugeMuNiuBehavior(1.2f, true);
    AdvanceTo(ref state, ZhugeMuNiuPhase.Plowing);
    foreach (int expectedPasses in new[] { 4, 6 })
    {
        Require(PassesUntilBreak(ref state) == expectedPasses);
        NearDuration(WatchPhase(ref state, ZhugeMuNiuPhase.MechStop, 24, 4), 0.6f);
        float restDuration = WatchPhase(ref state, ZhugeMuNiuPhase.BreakRest, 20, 4);
        Require(restDuration is >= 3.5f and <= 5f);
        NearDuration(restDuration, 4.2f);
        NearDuration(WatchPhase(ref state, ZhugeMuNiuPhase.MechStart, 28, 4), 0.6f);
        Require(state.Phase == ZhugeMuNiuPhase.Plowing && ZhugeMuNiuBehavior.EmitsDust(in state));
    }
}

static void HarvestCeremony()
{
    foreach (float side in new[] { -1f, 1f })
    {
        float rest = side * 1.2f;
        float min = side < 0f ? -6f : 3f;
        float max = side < 0f ? -3f : 6f;
        var state = new ZhugeMuNiuBehavior(rest, side > 0f);
        AdvanceTo(ref state, ZhugeMuNiuPhase.Plowing, rest, min, max);
        state.MarkHarvest();
        Require(state.PendingHarvest);
        NearDuration(WatchPhase(ref state, ZhugeMuNiuPhase.Plowing, 0, 8, rest, min, max, allFrames: false), 0.45f);
        Require(!state.PendingHarvest);
        NearDuration(WatchPhase(ref state, ZhugeMuNiuPhase.WipeSweat, 32, 4, rest, min, max), 0.75f);
        NearDuration(WatchPhase(ref state, ZhugeMuNiuPhase.SowSeeds, 36, 4, rest, min, max), 0.75f);
        float startX = state.X;
        Require(state.FacingRight == (side < 0f));
        NearDuration(WatchPhase(ref state, ZhugeMuNiuPhase.CarryHome, 40, 4, rest, min, max),
            MathF.Abs(startX - rest) / ZhugeMuNiuBehavior.CarrySpeed);
        Near(state.X, rest);
        Require(state.FacingRight == (side < 0f));
        NearDuration(WatchPhase(ref state, ZhugeMuNiuPhase.UnloadGrain, 44, 4, rest, min, max), 0.9f);
        WatchPhase(ref state, ZhugeMuNiuPhase.WalkToFurrow, 16, 4, rest, min, max);
        Require(state.Phase == ZhugeMuNiuPhase.Plowing && state.FacingRight == (side > 0f));
        Near(state.X, side * 3f);
        Require(ZhugeMuNiuBehavior.FrameFor(in state, 0.875f) == 7);
    }
}

static void HarvestAtTurn()
{
    var state = new ZhugeMuNiuBehavior(1.2f, true);
    AdvanceTo(ref state, ZhugeMuNiuPhase.Plowing);
    for (int pass = 1; pass <= 4; pass++)
    {
        for (int i = 0; i < 40 && !state.Turning; i++) Step(ref state, 0.1f);
        Require(state.Turning);
        if (pass == 4) state.MarkHarvest();
        WatchTurn(ref state, pass % 2 == 1);
        Require(state.Phase == (pass == 4 ? ZhugeMuNiuPhase.WipeSweat : ZhugeMuNiuPhase.Plowing));
    }
    Require(!state.PendingHarvest);
    AdvanceTo(ref state, ZhugeMuNiuPhase.Plowing);
    Require(PassesUntilBreak(ref state) == 4);
}

static void JointMultiTileHarvestAndBreak()
{
    // Real 4-tile same-side prefab span (spacing 2.1, farmPoints 20 => ~31.05u per harvest < 4 passes = 36.8u).
    var xs = new List<float> { 3.2f, 5.3f, 7.4f, 9.5f };
    var (minEdge, maxEdge) = ZhugeMuNiuPolicy.ComputePatrolBounds(0f, 9.5f, xs);
    const float rest = 1.2f;
    var state = new ZhugeMuNiuBehavior(rest, true);
    int farmTicks = 0;
    int harvests = 0;
    int mechBreaks = 0;
    bool prevBreak = false;
    for (int i = 0; i < 6000 && (harvests < 2 || mechBreaks < 2); i++)
    {
        if (state.Advance(0.05f, true, 0f, rest, minEdge, maxEdge))
        {
            farmTicks++;
            if (farmTicks % 20 == 0)
            {
                state.MarkHarvest();
                harvests++;
            }
        }
        bool inBreak = state.Phase == ZhugeMuNiuPhase.MechStop;
        if (inBreak && !prevBreak) mechBreaks++;
        prevBreak = inBreak;
    }
    Require(harvests >= 2 && mechBreaks >= 2, $"Expected joint harvest ({harvests}) and breaks ({mechBreaks}) to fire.");
}

static void Preemption()
{
    var samples = new List<ZhugeMuNiuBehavior>();
    var state = new ZhugeMuNiuBehavior(1.2f, true);
    foreach (var phase in new[] { ZhugeMuNiuPhase.RestAtHome, ZhugeMuNiuPhase.WalkToFurrow,
        ZhugeMuNiuPhase.Plowing, ZhugeMuNiuPhase.MechStop, ZhugeMuNiuPhase.BreakRest, ZhugeMuNiuPhase.MechStart })
    {
        AdvanceTo(ref state, phase);
        samples.Add(state);
    }
    AdvanceTo(ref state, ZhugeMuNiuPhase.Plowing);
    var inStroke = state;
    inStroke.MarkHarvest();
    samples.Add(inStroke);
    for (int i = 0; i < 40 && !state.Turning; i++) Step(ref state, 0.1f);
    Require(state.Turning);
    samples.Add(state);
    state.MarkHarvest();
    samples.Add(state);
    foreach (var phase in new[] { ZhugeMuNiuPhase.WipeSweat, ZhugeMuNiuPhase.SowSeeds,
        ZhugeMuNiuPhase.CarryHome, ZhugeMuNiuPhase.UnloadGrain, ZhugeMuNiuPhase.WalkToFurrow })
    {
        AdvanceTo(ref state, phase);
        samples.Add(state);
    }
    Step(ref state, 0.5f);
    Step(ref state, 0.05f, canWork: false);
    Require(state.Phase == ZhugeMuNiuPhase.RetreatToHome);
    samples.Add(state);

    var stops = new (bool Day, bool Winter, bool RedMoon, float Hour, bool Threat, bool FieldValid)[]
    {
        (true, false, false, 12f, true, true),
        (true, false, false, 17.9f, false, true),
        (true, true, false, 12f, false, true),
        (true, false, true, 12f, false, true),
        (false, false, false, 22f, false, true),
        (true, false, false, 12f, false, false),
    };
    foreach (var stop in stops)
    foreach (var sample in samples)
    {
        state = sample;
        bool canWork = stop.FieldValid && ZhugeMuNiuPolicy.CanPlow(stop.Day, stop.Winter, stop.RedMoon, stop.Hour, 18f, stop.Threat);
        Require(!canWork);
        Require(!Step(ref state, 0.05f, canWork: canWork));
        Require(!state.PendingHarvest && !state.Turning && !ZhugeMuNiuBehavior.EmitsDust(in state));
        if (state.Phase == ZhugeMuNiuPhase.RetreatToHome)
        {
            Require(!state.FacingRight);
            WatchPhase(ref state, ZhugeMuNiuPhase.RetreatToHome, 16, 4, canWork: false, allFrames: false);
        }
        Require(state.Phase == ZhugeMuNiuPhase.RestAtHome);
        Near(state.X, 1.2f);
        Require(ZhugeMuNiuBehavior.FrameFor(in state, 0.5f) == 21);
        AdvanceTo(ref state, ZhugeMuNiuPhase.Plowing);
        Require(ZhugeMuNiuBehavior.EmitsDust(in state));
        Require(!Step(ref state, 1.3f));
        Require(Step(ref state, 0.051f));
    }

    // A canceled break must require four fresh passes when work resumes.
    state = samples.Find(s => s.Phase == ZhugeMuNiuPhase.MechStop);
    Step(ref state, 0.05f, canWork: false);
    AdvanceTo(ref state, ZhugeMuNiuPhase.Plowing);
    Require(PassesUntilBreak(ref state) == 4);
}

static bool Step(ref ZhugeMuNiuBehavior state, float dt, float rest = 1.2f, float min = 3f, float max = 6f, bool canWork = true)
    => state.Advance(dt, canWork, 0f, rest, min, max);

static void AdvanceTo(ref ZhugeMuNiuBehavior state, ZhugeMuNiuPhase phase, float rest = 1.2f, float min = 3f, float max = 6f)
{
    for (int i = 0; i < 800 && state.Phase != phase; i++) Step(ref state, 0.05f, rest, min, max);
    Require(state.Phase == phase, $"Expected {phase}, got {state.Phase}.");
}

static int PassesUntilBreak(ref ZhugeMuNiuBehavior state)
{
    int passes = 0;
    for (int i = 0; i < 800 && state.Phase == ZhugeMuNiuPhase.Plowing; i++)
    {
        bool turning = state.Turning;
        Step(ref state, 0.05f);
        if (turning && !state.Turning) passes++;
    }
    Require(state.Phase == ZhugeMuNiuPhase.MechStop);
    return passes;
}

static float WatchPhase(ref ZhugeMuNiuBehavior state, ZhugeMuNiuPhase phase, int first, int count,
    float rest = 1.2f, float min = 3f, float max = 6f, bool canWork = true, bool allFrames = true)
{
    Require(state.Phase == phase);
    int frames = 0;
    int ticks = 0;
    while (state.Phase == phase && ticks < 200)
    {
        int frame = ZhugeMuNiuBehavior.FrameFor(in state, ticks * 0.05f);
        Require(frame >= first && frame < first + count, $"{phase} used frame {frame}.");
        frames |= 1 << (frame - first);
        Require(ZhugeMuNiuBehavior.EmitsDust(in state) == (phase == ZhugeMuNiuPhase.Plowing));
        bool cultivate = Step(ref state, 0.05f, rest, min, max, canWork);
        Require(phase == ZhugeMuNiuPhase.Plowing || !cultivate);
        ticks++;
    }
    Require(state.Phase != phase);
    if (allFrames) Require(frames == (1 << count) - 1, $"{phase} missed animation frames, mask {frames}.");
    return ticks * 0.05f;
}

static void NearDuration(float actual, float expected)
    => Require(MathF.Abs(actual - expected) <= 0.0501f, $"Expected about {expected}s, got {actual}s.");

static void KnockbackRecovery()
{
    var behavior = new ZhugeMuNiuBehavior(10f, true);
    behavior.CancelWork();
    behavior.SyncX(15f);
    behavior.Advance(0.1f, true, 10f, 10f, 12f, 18f);
    Near(behavior.X, 15f - ZhugeMuNiuBehavior.WalkSpeed * 0.1f);
    Require(!behavior.FacingRight);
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

static void PurchaseCapacity()
{
    Require(!ZhugeMuNiuPolicy.CanPurchaseMuNiu(false, 0, 0, 2));
    Require(!ZhugeMuNiuPolicy.CanPurchaseMuNiu(true, 0, 0, 0));
    Require(ZhugeMuNiuPolicy.CanPurchaseMuNiu(true, 1, 1, 3));
    Require(!ZhugeMuNiuPolicy.CanPurchaseMuNiu(true, 1, 1, 2));
    Require(!ZhugeMuNiuPolicy.CanPurchaseMuNiu(true, 0, 2, 1));
    Require(!ZhugeMuNiuPolicy.CanPurchaseMuNiu(true, -1, 1, 2));
    Require(!ZhugeMuNiuPolicy.CanPurchaseMuNiu(true, int.MaxValue, int.MaxValue, 2));
}

static void ShelterCenter()
{
    Near(ZhugeMuNiuPolicy.HomeShelterCenter(1, 25f, 5f, true), 5f);
    Near(ZhugeMuNiuPolicy.HomeShelterCenter(1, 25f, 5f, false), 5f);
    Near(ZhugeMuNiuPolicy.HomeShelterCenter(2, 25f, 5f, true), 25f);
    Near(ZhugeMuNiuPolicy.HomeShelterCenter(2, 25f, 5f, false), 5f);
}

static void RetreatToShelterWalk()
{
    var behavior = new ZhugeMuNiuBehavior(10f, true);
    behavior.CancelWork();
    Require(behavior.Phase == ZhugeMuNiuPhase.RetreatToHome);
    behavior.Advance(0.5f, canWork: false, 25f, 25f, 25f, 25f);
    Require(behavior.Phase == ZhugeMuNiuPhase.RetreatToHome);
    Near(behavior.X, 10f + ZhugeMuNiuBehavior.WalkSpeed * 0.5f);
    Require(behavior.FacingRight);
}

static void ShelterLeisure()
{
    const float center = 5f;
    var leisure = new ZhugeMuNiuLeisureState(center, true);
    int frames = 0;
    bool lookedLeft = false, lookedRight = false;
    float left = center, right = center;
    for (int i = 0; i < 320; i++)
    {
        leisure.Advance(0.125f, center);
        Require(leisure.Frame is >= 16 and <= 39);
        frames |= 1 << (leisure.Frame - 16);
        left = MathF.Min(left, leisure.X);
        right = MathF.Max(right, leisure.X);
        if (leisure.Frame is >= 24 and <= 27)
        {
            lookedLeft |= !leisure.FacingRight;
            lookedRight |= leisure.FacingRight;
        }
    }
    Require(frames == (1 << 24) - 1 && lookedLeft && lookedRight);
    Near(left, center - 1.4f);
    Near(right, center + 1.4f);
    leisure.Advance(0.125f, -20f);
    Require(MathF.Abs(leisure.X - -20f) <= 1.4f);

    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 1000; i++) leisure.Advance(0.02f, center);
    Require(GC.GetAllocatedBytesForCurrentThread() == before);
}

static void Require(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string assertion = "")
{
    if (!condition) throw new InvalidOperationException(assertion);
}

static void Near(float actual, float expected)
    => Require(ZhugeTimeMath.NearZero(actual - expected), $"Expected {expected}, got {actual}.");
