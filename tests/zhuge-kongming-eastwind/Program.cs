using KingdomEnhancedMod;

var tests = new (string Name, Action Body)[]
{
    ("Live/Staged isolation and campaign reindexing", LiveAndStaged),
    ("Cross-island and mismatched capture rejection", SaveScope),
    ("Corrupt prefs preservation", CorruptPrefs),
    ("Workshop snapshot v1 compatibility and deep isolation", WorkshopPersistence),
    ("Online host save preserves the last offline workshop snapshot", OnlineWorkshopPersistence),
    ("Cottage and altar placement exclusions", Placement),
    ("Cottage dense forest falls back after strict placement fails (#769)", CottageDenseForest),
    ("Cottage forest fallback preserves hard exclusions (#769)", CottageForestHardExclusions),
    ("Cottage forest fallback prefers tree interaction clearance (#769)", CottageForestTreeClearance),
    ("Cottage strict placement and eligibility remain compatible (#769)", CottageStrictPriority),
    ("Pavilion strict town placement and clearance", PavilionPlacement),
    ("Pavilion clearance tiers and solid wall bounds", PavilionClearanceTiers),
    ("Pavilion finds an off-grid gap between closed exclusions", PavilionClosedExclusionGap),
    ("Pavilion native shop overlap and recessed depth", PavilionShopOverlapAndDepth),
    ("Pavilion retention during wall replacement and collapse", PavilionRetention),
    ("Three visits, gem payment and refund rules", ThreeVisits),
    ("Cottage, exit-door and altar frames", VisitAndAltarFrames),
    ("Pavilion 12-cell layer and animation selection", PavilionFrames),
    ("Kongming rest cadence, dispatch wave and chant", ActorCadence),
    ("Blood moon midnight and reload deduplication", BloodMoon),
    ("Prayer payment, authority and 12-hour cooldown", Prayer),
    ("Dipper sequence, 60-second wind and 2-second fade", Dipper),
    ("Fire extension direction and collider width", FireGeometry),
    ("Generated fire pointer, spatial key and FIFO", FireMarks),
    ("Zhuge exception diagnostics format and stack truncation", ExceptionDiagnostics),
    ("Zhuge fault gate deduplication and bounded capacity", FaultGate),
    ("Approved PNG atlases match ZhugeAtlasContract dimensions", AtlasDimensions),
};
foreach (var test in tests)
{
    test.Body();
    Console.WriteLine("PASS " + test.Name);
}
Console.WriteLine($"All {tests.Length} Zhuge tests passed.");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Near(double expected, double actual, string message)
    => Check(Math.Abs(actual - expected) < 0.0001d, message + $" (expected {expected}, got {actual})");

static void ExceptionDiagnostics()
{
    Check(ZhugeDiagnostics.MaxStackLines == 4, "stack line limit changed");
    foreach (string separator in new[] { "\n", "\r\n" })
    {
        string stack = string.Join(separator, "  at One() ", "\tat Two()", "  at Three()",
            " at Four()  ", "  at Five()");
        var error = new DiagnosticException("render failed", stack);
        Check(ZhugeDiagnostics.FormatException("Liuma.Tick", error)
            == "stage=Liuma.Tick DiagnosticException: render failed | stack=at One() <- at Two() <- at Three() <- at Four()",
            "exception stage, type, message or stack truncation");
        Check(error.StackReads == 1, "stack trace was read more than once");
    }
    foreach (string stack in new[] { null, "", " \r\n\t " })
        Check(ZhugeDiagnostics.FormatException("", new DiagnosticException("failure", stack))
            == "DiagnosticException: failure", "empty stack should omit the stack field");
    Check(ZhugeDiagnostics.FormatException("CanPay", new InvalidOperationException("  "))
        == "stage=CanPay InvalidOperationException: (no message)", "blank message fallback");
    Check(ZhugeDiagnostics.FormatException(null, null) == "UnknownException: (no message)"
        && ZhugeDiagnostics.FormatException("Cleanup", null) == "stage=Cleanup UnknownException: (no message)",
        "null exception or stage fallback");
}

static void FaultGate()
{
    Check(ZhugeDiagnostics.MaxDistinctFaults == 16, "fault limit changed");
    var gate = new ZhugeFaultGate();
    var error = new DiagnosticException("first", "at Render()");
    Check(gate.TryBeginLog("Liuma.Tick", error) && error.StackReads == 0, "gate extracted stack");
    ZhugeDiagnostics.FormatException("Liuma.Tick", error);
    var duplicate = new DiagnosticException("different message", "at Tick()");
    if (gate.TryBeginLog("Liuma.Tick", duplicate))
        ZhugeDiagnostics.FormatException("Liuma.Tick", duplicate);
    Check(error.StackReads == 1 && duplicate.StackReads == 0 && !gate.TryBeginLog("Liuma.Tick", duplicate),
        "repeated stage and type was not suppressed before stack extraction");
    Check(gate.TryBeginLog("MuNiu.Tick", error) && gate.TryBeginLog("Liuma.Tick", new InvalidOperationException()),
        "different stages or types were suppressed");
    Check(gate.TryBeginLog(null, null) && !gate.TryBeginLog("", new Exception()),
        "null stage or exception was not normalized");
    for (int i = 4; i < ZhugeDiagnostics.MaxDistinctFaults; i++)
        Check(gate.TryBeginLog("stage" + i, error), $"fault capacity exhausted at {i}");
    Check(!gate.TryBeginLog("new stage", error) && !gate.TryBeginLog("new stage", new ArgumentException())
        && !gate.TryBeginLog("Liuma.Tick", error), "gate accepted a fault beyond capacity");
}

static ZhugeSaveScene Scene(int land, int game = 11, int world = 12, int layer = 13)
    => new(new IntPtr(game), new IntPtr(world), new IntPtr(layer), land);

static void LiveAndStaged()
{
    var prefs = new ZhugePersistenceState(false, null);
    var a = prefs.BindInitialCampaign(0, 2);
    var b = prefs.BindInitialCampaign(1, 2);
    var island = new IntPtr(14);
    a.Live.CottageLand = 2;
    a.Live.CottageX = 51.25f;
    a.Live.Visits = 1;
    b.Live.Visits = 3;

    Check(!prefs.TrySerializeStaged(new[] { a, b }, out _), "Live data created the prefs key");
    Check(a.TryStage(Scene(2), Scene(2), 2, island, island), "matching island did not stage");
    a.Live.Visits = 2;
    a.Live.CottageX = 65f;
    Check(prefs.TrySerializeStaged(new[] { a, b }, out var json), "staged data did not serialize");
    var loaded = new ZhugePersistenceState(true, json);
    var record = loaded.BindInitialCampaign(0, 2).Live;
    Check(record.Visits == 1 && record.CottageLand == 2, "staged progress changed with Live");
    Near(51.25f, record.CottageX.Value, "staged cottage position");
    Check(loaded.BindInitialCampaign(1, 2).Live.Visits == 0, "another campaign's Live leaked into prefs");
    Check(loaded.BindInitialCampaign(0, 5).Live.Visits == 0, "a different biome inherited progress");

    Check(loaded.TrySerializeStaged(new[] { b, a }, out var reindexed), "campaign reindex did not serialize");
    var reordered = new ZhugePersistenceState(true, reindexed);
    Check(reordered.BindInitialCampaign(0, 2).Live.Visits == 0
        && reordered.BindInitialCampaign(1, 2).Live.Visits == 1, "staged record did not follow native slot order");
    Check(loaded.TrySerializeStaged(new[] { b }, out var deleted), "last deletion should clear an existing key");
    Check(new ZhugePersistenceState(true, deleted).BindInitialCampaign(0, 2).Live.Visits == 0, "deleted data survived");
}

static void SaveScope()
{
    var state = new ZhugeCampaignState(0, 2);
    state.Live.Visits = 1;
    var island = new IntPtr(14);
    Check(!state.TryStage(Scene(1), Scene(1), 2, island, island), "departure scene staged under destination land");
    Check(!state.TryStage(Scene(1), Scene(2), 1, island, island), "land changed during capture");
    Check(!state.TryStage(Scene(1), Scene(1, game: 99), 1, island, island), "game changed during capture");
    Check(!state.TryStage(Scene(1), Scene(1, world: 99), 1, island, island), "world changed during capture");
    Check(!state.TryStage(Scene(1), Scene(1, layer: 99), 1, island, island), "layer changed during capture");
    Check(!state.TryStage(Scene(1), Scene(1), 1, island, new IntPtr(15)), "foreign island marker accepted");
    Check(state.CopyStaged(0) == null, "an invalid marker staged Live");
    Check(state.TryStage(Scene(1), Scene(1), 1, island, island), "explicit departure land did not stage");
}

static void CorruptPrefs()
{
    foreach (string json in new[]
    {
        null, "", "{broken", "null", "{}", """{"Version":2,"Campaigns":[]}""",
        """{"Version":1,"Campaigns":[{"Slot":0,"BiomeIndex":2,"Visits":4}]}""",
        """{"Version":1,"Campaigns":[{"Slot":0,"BiomeIndex":2},{"Slot":0,"BiomeIndex":2}]}""",
        """{"Version":1,"Campaigns":[{"Slot":0,"BiomeIndex":2,"LastPrayerReign":1,"LastPrayerAbsHours":12}]}""",
    })
    {
        var prefs = new ZhugePersistenceState(true, json);
        Check(prefs.IsCorrupt && prefs.BindInitialCampaign(0, 2) == null, "invalid prefs yielded playable state");
        Check(!prefs.TrySerializeStaged(Array.Empty<ZhugeCampaignState>(), out var replacement) && replacement == null,
            "invalid prefs would be overwritten");
    }
}

static void Placement()
{
    var landmarks = new[]
    {
        new ZhugePlacementRange(12, 16), new ZhugePlacementRange(-16, -11),
        new ZhugePlacementRange(18, 20), new ZhugePlacementRange(-28, -20),
    };
    static bool NativeExclusion(float x, float halfWidth) => MathF.Abs(x - 22f) < 2f + halfWidth;
    Check(!ZhugeCottagePlacementPlanner.TryPlaceCottage(0, false, 0, -60, 60, landmarks, NativeExclusion, out _),
        "placed an initial cottage on the main island");
    Check(ZhugeCottagePlacementPlanner.TryPlaceCottage(1, false, 0, -60, 60, landmarks, NativeExclusion, out var x),
        "could not find a cottage site");
    const float halfCottage = ZhugeAtlasContract.CottageCellWidth / ZhugeAtlasContract.PixelsPerUnit / 2;
    Check(landmarks.All(o => x + halfCottage <= o.MinX || x - halfCottage >= o.MaxX)
        && !NativeExclusion(x, halfCottage), "cottage overlapped a landmark or native exclusion");
    Check(!ZhugeCottagePlacementPlanner.TryPlaceAltar(0, false, 0, -15, 15, 3, -6, 6, null, NativeExclusion, out _),
        "placed an altar while locked");
    foreach (int land in new[] { 0, 2 })
    {
        Check(ZhugeCottagePlacementPlanner.TryPlaceAltar(land, true, 0, -15, 15, 3, -6, 6, null, NativeExclusion, out x),
            "could not deploy the unlocked altar");
        Check(new[] { -3f, 3f, -6f, 6f }.All(shop => MathF.Abs(shop - x) >= 2.5f), "altar crowded a shop");
    }
}

static void CottageDenseForest()
{
    var trees = Enumerable.Range(-20, 41).Select(i => i * 2f).ToArray();
    var forest = trees.Select(x => new ZhugePlacementRange(x - 0.5f, x + 0.5f)).ToArray();
    bool TreeExclusion(float x, float halfWidth) => trees.Any(tree => MathF.Abs(x - tree) < halfWidth + 0.5f);
    Check(!ZhugeCottagePlacementPlanner.TryPlaceCottage(1, false, 0, -40, 40, forest, TreeExclusion, out _),
        "dense forest unexpectedly permitted strict placement");
    foreach (int land in new[] { 1, 2 })
    {
        Check(ZhugeCottagePlacementPlanner.TryPlaceCottage(land, false, 0, -40, 40, forest, TreeExclusion,
            null, (_, _) => false, trees, out var x, out var mode, out var nearest)
            && mode == ZhugeCottagePlacementMode.ForestFallback, "dense forest prevented cottage fallback");
        Near(land == 1 ? 15f : -15f, x, "dense forest did not choose the nearest widest gap on the preferred side");
        Near(1f, nearest, "dense forest tree clearance");
    }
}

static void CottageForestHardExclusions()
{
    const float halfCottage = ZhugeAtlasContract.CottageCellWidth / ZhugeAtlasContract.PixelsPerUnit / 2f;
    var hard = new[]
    {
        new ZhugePlacementRange(12, 16), // Portal
        new ZhugePlacementRange(-16, -12), // Wall
        new ZhugePlacementRange(17, 19), // Tower foundation
        new ZhugePlacementRange(-19, -17), // Refugee camp
        new ZhugePlacementRange(20, 22), // Blocker
    };
    static bool NativeHardExclusion(float x, float half) => x + half > -24f && x - half < -20f;
    var trees = Enumerable.Range(-20, 41).Select(i => i * 2f).ToArray();
    var strict = hard.Concat(trees.Select(x => new ZhugePlacementRange(x - 0.5f, x + 0.5f))).ToArray();
    Check(ZhugeCottagePlacementPlanner.TryPlaceCottage(1, false, 0, -40, 40, strict, NativeHardExclusion,
        hard, NativeHardExclusion, trees, out var x, out var mode, out var nearest)
        && mode == ZhugeCottagePlacementMode.ForestFallback, "hard landmarks prevented valid forest placement");
    Check(hard.All(o => x + halfCottage <= o.MinX || x - halfCottage >= o.MaxX)
        && !NativeHardExclusion(x, halfCottage) && x - halfCottage > -40f && x + halfCottage < 40f,
        "forest cottage overlapped a hard exclusion or island boundary");
    Near(25f, x, "forest cottage did not skip all competing hard exclusions");
    Near(1f, nearest, "hard exclusion cottage tree clearance");

    var fullIsland = new[] { new ZhugePlacementRange(-40f, 40f) };
    Check(!ZhugeCottagePlacementPlanner.TryPlaceCottage(1, false, 0, -40, 40, strict, NativeHardExclusion,
        fullIsland, (_, _) => false, trees, out x, out mode, out nearest)
        && mode == ZhugeCottagePlacementMode.None && x == 0f && float.IsPositiveInfinity(nearest),
        "forest fallback ignored a fully blocked island");
    Check(!ZhugeCottagePlacementPlanner.TryPlaceCottage(1, false, 0, -40, 40, strict, NativeHardExclusion,
        null, (_, _) => true, trees, out x, out mode, out nearest)
        && mode == ZhugeCottagePlacementMode.None && x == 0f && float.IsPositiveInfinity(nearest),
        "forest fallback ignored native hard exclusions covering the island");
}

static void CottageForestTreeClearance()
{
    var trees = new[] { 14.25f, -14.25f, float.NaN, float.PositiveInfinity };
    int forestChecks = 0;
    bool ForestClear(float x, float half) { forestChecks++; return false; }
    Check(ZhugeCottagePlacementPlanner.TryPlaceCottage(1, false, 0, -40, 40, null, (_, _) => true,
        null, ForestClear, trees, out var x, out var mode, out var nearest)
        && mode == ZhugeCottagePlacementMode.ForestFallback, "no forest point with preferred tree clearance");
    Near(15.5f, x, "forest did not select the first point meeting preferred tree clearance");
    Near(ZhugeCottagePlacementPlanner.ForestTreePreferredClearance, nearest, "preferred tree clearance");
    Check(forestChecks == 7, "forest scan continued after finding preferred clearance");

    trees = Enumerable.Range(-40, 81).Where(i => Math.Abs(i) != 17).Select(i => (float)i).ToArray();
    Check(ZhugeCottagePlacementPlanner.TryPlaceCottage(1, false, 0, -40, 40, null, (_, _) => true,
        null, (_, _) => false, trees, out x, out mode, out nearest)
        && mode == ZhugeCottagePlacementMode.ForestFallback, "no forest point below preferred clearance");
    Near(17f, x, "forest did not select the widest tree gap when no preferred clearance existed");
    Near(1f, nearest, "widest tree gap clearance");

    Check(ZhugeCottagePlacementPlanner.TryPlaceCottage(1, false, 0, -40, 40, null, (_, _) => true,
        null, (_, _) => false, new[] { float.NaN, float.NegativeInfinity }, out x, out mode, out nearest)
        && mode == ZhugeCottagePlacementMode.ForestFallback && x == 14f && float.IsPositiveInfinity(nearest),
        "non-finite tree points affected forest clearance");
}

static void CottageStrictPriority()
{
    var trees = new[] { -14f, 14f };
    var strict = trees.Select(x => new ZhugePlacementRange(x - 2f, x + 2f)).ToArray();
    static bool Clear(float x, float half) => false;
    static bool UnexpectedFallback(float x, float half) => throw new InvalidOperationException("strict placement entered forest fallback");
    foreach (int land in new[] { 1, 2 })
    {
        Check(ZhugeCottagePlacementPlanner.TryPlaceCottage(land, false, 0, -40, 40, strict, Clear, out var legacyX),
            "legacy cottage placement failed");
        Check(ZhugeCottagePlacementPlanner.TryPlaceCottage(land, false, 0, -40, 40, strict, Clear,
            null, UnexpectedFallback, trees, out var x, out var mode, out var nearest)
            && mode == ZhugeCottagePlacementMode.Strict, "strict cottage site did not take priority");
        Near(legacyX, x, "two-stage strict placement changed the legacy position");
        Near(trees.Min(tree => MathF.Abs(x - tree)), nearest, "strict tree clearance");
    }
    foreach (var (land, unlocked) in new[] { (0, false), (1, true) })
        Check(!ZhugeCottagePlacementPlanner.TryPlaceCottage(land, unlocked, 0, -40, 40, strict, UnexpectedFallback,
            null, UnexpectedFallback, trees, out var x, out var mode, out var nearest)
            && mode == ZhugeCottagePlacementMode.None && x == 0f && float.IsPositiveInfinity(nearest),
            "ineligible island or unlocked cottage entered placement");
}

static void WorkshopPersistence()
{
    const string old = """{"Version":1,"Campaigns":[{"Slot":0,"BiomeIndex":2,"Visits":3}]}""";
    var persistence = new ZhugePersistenceState(true, old);
    Check(!persistence.IsCorrupt, "v1 record without workshop fields rejected");
    var state = persistence.BindInitialCampaign(0, 2);
    var live = state.Live;
    Check(live.UnlockedWorkshopLands.Count == 0 && live.MuNiuOperators.Count == 0 && live.MuNiuTools.Count == 0,
        "missing v1 collections must default to empty");
    var fresh = new ZhugeCampaignRecord { Slot = 1, BiomeIndex = 2 };
    fresh.SetMuNiuIslandSnapshot(0, Array.Empty<(float, float)>(), Array.Empty<float>());
    Check(!fresh.UnlockWorkshop(0) && !fresh.HasState, "locked empty snapshot created campaign state");

    Check(live.UnlockWorkshop(0) && live.UnlockWorkshop(2) && !live.UnlockWorkshop(0) && !live.UnlockWorkshop(-1),
        "island unlocks must be distinct and nonnegative");
    live.SetMuNiuIslandSnapshot(0, new[] { (10f, 11f) }, new[] { 12f });
    live.SetMuNiuIslandSnapshot(2, new[] { (20f, 21f) }, new[] { 22f });
    live.SetMuNiuIslandSnapshot(0, new[] { (13f, 14f) }, new[] { 15f });
    Check(live.MuNiuOperators.Count == 2 && live.MuNiuTools.Count == 2, "replacing one island affected the other island");
    var scene = Scene(0);
    Check(state.TryStage(scene, scene, 0, (IntPtr)41, (IntPtr)41), "workshop state did not stage");
    live.UnlockedWorkshopLands.Clear();
    live.MuNiuOperators.Single(a => a.Land == 0).ActorX = -99;
    live.MuNiuTools.Single(t => t.Land == 0).ToolX = -99;
    var detached = state.CopyStaged(0);
    detached.MuNiuOperators.Clear();
    detached.MuNiuTools.Single(t => t.Land == 2).ToolX = -99;
    Check(persistence.TrySerializeStaged(new[] { state }, out var json), "workshop state did not serialize");
    using var doc = System.Text.Json.JsonDocument.Parse(json);
    Check(doc.RootElement.GetProperty("Version").GetInt32() == 1
        && doc.RootElement.GetProperty("Campaigns")[0].GetProperty("Visits").GetInt32() == 3,
        "the v1 fields changed");
    var restored = new ZhugePersistenceState(true, json).BindInitialCampaign(0, 2).Live;
    Check(restored.IsWorkshopUnlocked(0) && restored.IsWorkshopUnlocked(2), "staged unlock list aliased live state");
    Near(14, restored.MuNiuOperators.Single(a => a.Land == 0).ActorX, "staged operator aliased live state");
    Near(15, restored.MuNiuTools.Single(t => t.Land == 0).ToolX, "staged tool aliased live state");
    Near(22, restored.MuNiuTools.Single(t => t.Land == 2).ToolX, "staged tool aliased returned copy");
    restored.SetMuNiuIslandSnapshot(0, null, Array.Empty<float>());
    Check(restored.MuNiuTools.Single().Land == 2 && restored.MuNiuOperators.Single().Land == 2
        && restored.IsWorkshopUnlocked(0), "clearing an island removed unrelated state");

    string WithFields(string fields, int visits = 3)
        => "{\"Version\":1,\"Campaigns\":[{\"Slot\":0,\"BiomeIndex\":2,\"Visits\":" + visits + "," + fields + "}]}";
    var nulls = new ZhugePersistenceState(true,
        WithFields("\"UnlockedWorkshopLands\":null,\"MuNiuOperators\":null,\"MuNiuTools\":null"));
    var normalized = nulls.BindInitialCampaign(0, 2).Live;
    Check(normalized.UnlockedWorkshopLands.Count == 0 && normalized.MuNiuOperators.Count == 0
        && normalized.MuNiuTools.Count == 0, "null lists were not normalized");
    foreach (var fields in new[]
    {
        "\"UnlockedWorkshopLands\":[0,0]", "\"UnlockedWorkshopLands\":[-1]",
        "\"UnlockedWorkshopLands\":[0],\"MuNiuTools\":[{\"Land\":1,\"ToolX\":2}]",
        "\"UnlockedWorkshopLands\":[0],\"MuNiuOperators\":[{\"Land\":0,\"FarmX\":1e100,\"ActorX\":2}]",
        "\"UnlockedWorkshopLands\":[0],\"MuNiuOperators\":[null]",
        "\"MuNiuTools\":{\"Land\":0}",
    })
        Check(new ZhugePersistenceState(true, WithFields(fields)).IsCorrupt, "invalid field accepted " + fields);
    Check(new ZhugePersistenceState(true, WithFields("\"UnlockedWorkshopLands\":[0]", 2)).IsCorrupt,
        "workshop precedes campaign unlock");
}

static void OnlineWorkshopPersistence()
{
    const int land = 2, biome = 2, reign = 1;
    var persistence = new ZhugePersistenceState(false, null);
    var state = persistence.BindInitialCampaign(0, biome);
    var live = state.Live;
    live.Visits = ZhugeThreeVisitsReceipt.RequiredVisits;
    Check(live.UnlockWorkshop(land), "offline workshop did not unlock");
    var scene = Scene(land);
    var island = (IntPtr)41;
    live.SetMuNiuIslandSnapshot(land, new[] { (10f, 11f) }, new[] { 12f });
    Check(state.TryStage(scene, scene, land, island, island), "earlier offline snapshot did not stage");

    // The handoff captures the newly promoted operator and purchased tools before clearing offline state.
    var operators = new[] { (FarmX: 10f, ActorX: 11.5f), (FarmX: 20f, ActorX: 21.25f) };
    var tools = new[] { 25.5f, 27.25f };
    live.SetMuNiuIslandSnapshot(land, operators, tools);

    var host = World(9, 20f, online: true, authority: true, biome: biome);
    var wind = new ZhugeEastWindPolicy();
    Check(wind.TryPray(live, reign, host, ZhugeStargazeAltar.Price), "online host prayer did not invoke");
    Check(state.TryStage(scene, scene, land, island, island), "online host save did not stage");
    Check(persistence.TrySerializeStaged(new[] { state }, out var json), "online host save did not serialize");

    var loaded = new ZhugePersistenceState(true, json);
    Check(!loaded.IsCorrupt, "online host save could not be read");
    var restored = loaded.BindInitialCampaign(0, biome).Live;
    Check(restored.Unlocked && restored.LastPrayerReign == reign && restored.LastPrayerAbsHours == host.AbsGameHours,
        "online host save lost three-visit unlock or prayer progress");
    Check(restored.IsWorkshopUnlocked(land), "online host save lost the offline workshop unlock");
    Check(restored.MuNiuOperators.Select(actor => (actor.Land, actor.FarmX, actor.ActorX))
        .SequenceEqual(operators.Select(actor => (land, actor.FarmX, actor.ActorX))),
        "online host save changed the offline operator count or positions");
    Check(restored.MuNiuTools.Select(tool => (tool.Land, tool.ToolX))
        .SequenceEqual(tools.Select(x => (land, x))), "online host save changed the offline tool count or positions");
}

static void PavilionPlacement()
{
    static bool Clear(float x, float half) => false;
    var landmarks = new[] { new ZhugePlacementRange(-2, 2) };
    var shops = new[] { -8f, 5f };
    Check(ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -16f, 16f,
        shops, landmarks, (x, half) => x > 0f && x - half < 7f, out var x), "town placement missing");
    Check(Math.Abs(x) + 3.25f <= 16f && Math.Abs(x) - 3.25f >= 2f
        && shops.All(shop => Math.Abs(shop - x) >= 3.25f + ZhugeAtlasContract.NativeShopMinHalfWidth), "town placement violated exclusion");

    Check(!ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -5f, 5f,
        new[] { 0f }, landmarks, Clear, out _), "full town fell back to the surrounding wild ground");
    Check(ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -3.1f, 3.1f,
        new[] { 5.3f, -5.3f }, null, (_, half) => half > 2.84375f, out x)
        && Math.Abs(x) <= 5.3f - ZhugeAtlasContract.NativeShopMinHalfWidth - ZhugeAtlasContract.PavilionBuildingHalfWidth && ZhugeCottagePlacementPlanner.PavilionInsideTown(-3.1f, 3.1f, x),
        "narrow town gap did not use building footprint");
    Check(!ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -3.1f, 3.1f,
        new[] { -1.9f, 1.9f }, null, Clear, out _), "building fallback overlapped a shop");
    Check(!ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -3.1f, 3.1f,
        null, new[] { new ZhugePlacementRange(1.5f, 3f) }, Clear, out _), "building fallback overlapped a landmark");
    Check(!ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -10f, 10f, -5f, 5f,
        null, null, (_, _) => true, out _), "building fallback ignored a payable");
    var invalidTowns = new (float? Left, float? Right)[]
    {
        (null, 10f), (-10f, null), (float.NaN, 10f), (-10f, float.PositiveInfinity),
        (5f, 5f), (10f, -10f), (40f, 60f)
    };
    foreach (var (left, right) in invalidTowns)
        Check(!ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, left, right,
            null, null, Clear, out _), $"placed with missing, invalid, or disjoint town ({left}, {right})");
    Check(!ZhugeCottagePlacementPlanner.TryPlacePavilion(0, false, 0f, -40f, 40f, -16f, 16f,
        shops, landmarks, Clear, out _), "locked pavilion got a site");
}

static void PavilionClearanceTiers()
{
    const float full = ZhugeAtlasContract.PavilionExclusionHalfWidth;
    const float building = ZhugeAtlasContract.PavilionBuildingHalfWidth;
    foreach (var (gapWidth, expectedHalfWidth) in new[] { (8f, full), (6f, building) })
    {
        var obstacles = new[]
        {
            new ZhugePlacementRange(-16f, -gapWidth * 0.5f),
            new ZhugePlacementRange(gapWidth * 0.5f, 16f),
        };
        Check(ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -16f, 16f,
            null, obstacles, (_, _) => false, out float x, out float halfWidth), $"no site in a {gapWidth}u gap");
        Check(halfWidth == expectedHalfWidth, $"wrong clearance tier for a {gapWidth}u gap: {halfWidth}");
        Check(ZhugeCottagePlacementPlanner.PavilionInsideTown(-16f, 16f, x), "pavilion roof crossed the town walls");
    }

    foreach (float gapWidth in new[] { 4.1f, 5f, 2f * building - 0.01f })
        Check(!ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -16f, 16f, null,
            new[] { new ZhugePlacementRange(-16f, -gapWidth / 2f), new ZhugePlacementRange(gapWidth / 2f, 16f) },
            (_, _) => false, out _, out _), $"accepted a gap narrower than the solid building: {gapWidth}");

    foreach (float width in new[] { full, building })
    {
        float clearance = width + ZhugeAtlasContract.NativeShopMinHalfWidth;
        bool RejectOtherTier(float _, float half) => half != width;
        Check(!ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -building, building,
            new[] { clearance - 0.01f }, null, RejectOtherTier, out _, out _), "shop overlap accepted");
        Check(ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -building, building,
            new[] { -clearance, clearance }, null, RejectOtherTier, out _, out _), "exact shop clearance rejected");
        Check(ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -building, building,
            new[] { clearance + 0.01f }, null, RejectOtherTier, out _, out _), "clear shop rejected");
    }
    float exactCenter = 0.125f, exactClearance = building + ZhugeAtlasContract.NativeShopMinHalfWidth;
    Check(ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -16f, 16f,
        new[] { exactCenter - exactClearance, exactCenter + exactClearance },
        new[] { new ZhugePlacementRange(-16f, -8f), new ZhugePlacementRange(8f, 16f) },
        (_, half) => half > building, out float exactX, out _) && exactX == exactCenter,
        "off-grid exact shop boundary gap was missed");

    foreach (float shop in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        Check(!ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -building, building,
            new[] { shop }, null, (_, _) => false, out _, out _), "non-finite shop accepted");

    Check(!ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -2.75f, 2.75f,
        null, null, (_, _) => false, out _, out _), "building clearance let the roof cross a wall in a narrow town");

    foreach (float campfire in new[] { -20f, 20f })
    {
        Check(ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, campfire, -40f, 40f, -3f, 3f,
            null, null, (_, half) => half > building, out float x, out float halfWidth) && halfWidth == building,
            "building-width pavilion could not use the town edge");
        Near(Math.Sign(campfire) * (3f - building), x, "building-width pavilion used the wrong wall inset");
        Check(ZhugeCottagePlacementPlanner.PavilionInsideTown(-3f, 3f, x), "building-width pavilion roof crossed the town walls");
    }

    Check(ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 10f, -40f, 40f, -building, building,
        null, null, (_, _) => false, out float singleX, out float singleHalfWidth)
        && singleX == 0f && singleHalfWidth == full, "exact roof-width town did not use its single free center");
}

static void PavilionClosedExclusionGap()
{
    var obstacles = new[]
    {
        new ZhugePlacementRange(3.21875f, 12f),
        new ZhugePlacementRange(-9f, -5f),
        new ZhugePlacementRange(-12f, -2.71875f),
    };
    bool NativeExclusion(float x, float half) => obstacles.Any(o => x - half <= o.MaxX && x + half >= o.MinX);

    Check(ZhugeCottagePlacementPlanner.TryPlacePavilion(0, true, 0f, -40f, 40f, -12f, 12f,
        null, obstacles, NativeExclusion, out float x, out float halfWidth), "closed exclusions hid an off-grid gap");
    Check(halfWidth == ZhugeAtlasContract.PavilionBuildingHalfWidth && x > 0.125f && x < 0.375f
        && !NativeExclusion(x, halfWidth), "building-width pavilion used a closed endpoint rather than the interior gap");
    Check(ZhugeCottagePlacementPlanner.PavilionInsideTown(-12f, 12f, x), "off-grid gap placed the roof outside town");
}

static void PavilionShopOverlapAndDepth()
{
    const float building = ZhugeAtlasContract.PavilionBuildingHalfWidth;
    const float shopHalfWidth = ZhugeAtlasContract.NativeShopOverlapMinHalfWidth;
    bool Overlaps(float center, float shopX) => ZhugeCottagePlacementPlanner.PavilionOverlapsAnyRange(center, building,
        new[] { new ZhugePlacementRange(shopX - shopHalfWidth, shopX + shopHalfWidth) });
    Check(Overlaps(0f, 4f) && Overlaps(0f, -4f), "native shop visual overlap missed");
    Check(!Overlaps(0f, building + shopHalfWidth) && !Overlaps(0f, -building - shopHalfWidth),
        "exact shop boundaries are not overlapping");
    Check(!Overlaps(0f, building + shopHalfWidth - 0.0005f), "epsilon contact caused withdrawal");
    Check(Overlaps(0f, building + shopHalfWidth - 0.002f), "overlap outside epsilon was missed");
    Check(!Overlaps(0f, ZhugeAtlasContract.PavilionExclusionHalfWidth + 1.5f),
        "legal native shop placement would trigger withdrawal");
    Check(!ZhugeCottagePlacementPlanner.PavilionOverlapsAnyRange(0f, building,
        new[] { new ZhugePlacementRange(0f, 0f), new ZhugePlacementRange(2f, -2f) }), "invalid ranges overlapped");
    Check(!Overlaps(float.NaN, 0f), "non-finite pavilion overlapped");
    Check(!ZhugeCottagePlacementPlanner.PavilionOverlapsAnyRange(0f, 0f,
        new[] { new ZhugePlacementRange(-2f, 2f) }), "zero-width pavilion overlapped");

    const float shopZ = 2f, playerZ = 1f;
    float rootZ = ZhugeDepthContract.ResolvePavilionRootZ(shopZ);
    Near(2.020f, rootZ, "recessed pavilion root");
    Near(2.017f, rootZ + ZhugeAtlasContract.PavilionKongmingLocalZ, "Kongming recessed depth");
    Near(2.016f, rootZ + ZhugeAtlasContract.PavilionFrontLocalZ, "pavilion front recessed depth");
    float[] depths = { rootZ + ZhugeAtlasContract.PavilionRearLocalZ, rootZ + ZhugeAtlasContract.PavilionDecorLocalZ,
        rootZ + ZhugeAtlasContract.PavilionLeftLocalZ, rootZ + ZhugeAtlasContract.PavilionRightLocalZ,
        rootZ + ZhugeAtlasContract.PavilionKongmingLocalZ, rootZ + ZhugeAtlasContract.PavilionFrontLocalZ, shopZ, playerZ };
    for (int i = 1; i < depths.Length; i++)
        Check(depths[i - 1] > depths[i], "pavilion depth order changed");
    Near(ZhugeAtlasContract.PavilionBaseZOffset, ZhugeDepthContract.ResolvePavilionRootZ(float.NaN), "invalid shop depth fallback");
}

static void PavilionRetention()
{
    foreach (int side in new[] { -1, 1 })
    {
        float outer = side * 30f, inner = side * 10f, unwalled = side * 5f;
        bool Retained(float? found, float border, bool hasOuterWall)
        {
            float? wall = ZhugeCottagePlacementPlanner.PavilionRetentionWallX(side, found, border, unwalled,
                hasOuterWall);
            return side < 0
                ? ZhugeCottagePlacementPlanner.PavilionInsideTown(wall, 30f, -20f)
                : ZhugeCottagePlacementPlanner.PavilionInsideTown(-30f, wall, 20f);
        }
        Check(Retained(outer, outer, true), "registered wall under construction should retain the pavilion");
        Check(ZhugeCottagePlacementPlanner.PavilionWallEligible(true, false, false, true, true),
            "inactive scaffolding wall should remain eligible during retention checks");
        Check(!ZhugeCottagePlacementPlanner.PavilionWallEligible(true, false, false, false, true),
            "inactive scaffolding wall must not trigger initial placement");
        Check(!ZhugeCottagePlacementPlanner.PavilionWallEligible(true, false, true, true, false),
            "inactive non-construction wall must not retain the pavilion");
        Check(!ZhugeCottagePlacementPlanner.PavilionWallEligible(false, true, true, true, true),
            "other-layer walls must never count");
        Check(Retained(inner, outer, false), "ReplaceWall gap should retain the old outer border");
        Check(Retained(null, outer, false), "ReplaceWall gap can occur with no inner wall");
        Check(!Retained(inner, inner, true), "collapse to inner wall should withdraw the pavilion");
        Check(ZhugeCottagePlacementPlanner.PavilionRetentionWallX(side, null, unwalled, unwalled, false) == null,
            "campfire extent must not act as a retention wall");
        Check(!Retained(null, unwalled, false), "WallWreck and unwalled border do not retain the pavilion");
        Check(!Retained(inner, outer, true), "damaged outer wall should leave the inner bound in effect");
    }
    float half = ZhugeAtlasContract.PavilionBuildingHalfWidth;
    float left = -123.45f, atLeft = left + half;
    Check(ZhugeCottagePlacementPlanner.PavilionInsideTown(left, 0f, MathF.BitDecrement(atLeft)),
        "boundary tolerance should accept a one-ULP difference");
    Check(!ZhugeCottagePlacementPlanner.PavilionInsideTown(left, 0f, atLeft - 0.001f),
        "building footprint outside the boundary should fail");
}

static void PavilionFrames()
{
    Check(ZhugeAtlasContract.PavilionRearLocalZ == 0f
        && ZhugeAtlasContract.PavilionRearLocalZ > ZhugeAtlasContract.PavilionDecorLocalZ
        && ZhugeAtlasContract.PavilionDecorLocalZ > ZhugeAtlasContract.PavilionLeftLocalZ
        && ZhugeAtlasContract.PavilionLeftLocalZ > ZhugeAtlasContract.PavilionRightLocalZ
        && ZhugeAtlasContract.PavilionRightLocalZ > ZhugeAtlasContract.PavilionKongmingLocalZ
        && ZhugeAtlasContract.PavilionKongmingLocalZ > ZhugeAtlasContract.PavilionFrontLocalZ
        && ZhugeAtlasContract.PavilionFrontLocalZ > -0.02f, "Pavilion local Z layers are out of order or range");
    Check(ZhugePavilionFrames.RearCell == 0 && ZhugePavilionFrames.FrontCell == 1, "rear/front layers swapped");
    Check(ZhugePavilionFrames.DecorCell(0) == 2 && ZhugePavilionFrames.DecorCell(1.4f) == 3
        && ZhugePavilionFrames.DecorCell(2.8f) == 2, "decor cadence is wrong");
    Check(ZhugePavilionFrames.LeftAltarCell(false, false, false, 0) == 4
        && ZhugePavilionFrames.LeftAltarCell(true, false, true, 0) == 4
        && ZhugePavilionFrames.LeftAltarCell(true, false, false, 0) == 5
        && ZhugePavilionFrames.LeftAltarCell(false, true, true, 0) == 6
        && ZhugePavilionFrames.LeftAltarCell(false, true, false, 0.45f) == 7
        && ZhugePavilionFrames.LeftAltarCell(false, true, false, 0.9f) == 6, "altar frame precedence is wrong");
    Check(ZhugePavilionFrames.RightWorkshopCell(false, true, true) == 8
        && ZhugePavilionFrames.RightWorkshopCell(true, false, false) == 9
        && ZhugePavilionFrames.RightWorkshopCell(true, false, true) == 10
        && ZhugePavilionFrames.RightWorkshopCell(true, true, true) == 11, "workshop frame precedence is wrong");
}

static void ThreeVisits()
{
    var record = new ZhugeCampaignRecord();
    var receipt = new ZhugeThreeVisitsReceipt();
    const long payer = 10;
    Check(receipt.TryArm(record, payer, true), "first gem could not arm");
    Check(receipt.Consume(record, payer + 1, true, 1, true) == ZhugeVisitPayment.CancelAndRefund,
        "a completion from another payer was not refunded");
    Check(receipt.Consume(record, payer, false, 1, true) == ZhugeVisitPayment.Ignored, "partial payment advanced visits");
    Check(receipt.Cancel(payer) == ZhugeVisitPayment.CancelAndRefund && record.Visits == 0, "cancel did not refund");
    Check(receipt.Cancel(payer) == ZhugeVisitPayment.Ignored, "cancel refunded twice");
    receipt.Reset();

    Check(receipt.TryArm(record, payer, true), "could not rearm after cancellation");
    Check(receipt.Consume(record, payer, true, 2, true) == ZhugeVisitPayment.CancelAndRefund, "wrong gem amount accepted");
    receipt.Reset();
    Check(receipt.TryArm(record, payer, true), "could not arm before world changed");
    Check(receipt.Consume(new ZhugeCampaignRecord(), payer, true, 1, true) == ZhugeVisitPayment.CancelAndRefund,
        "stale campaign receipt consumed payment");
    receipt.Reset();

    for (int i = 1; i <= 3; i++)
    {
        Check(receipt.TryArm(record, payer, true) && !receipt.TryArm(record, payer + 1, true), "receipt armed twice");
        var result = receipt.Consume(record, payer, true, ZhugeThreeVisitsReceipt.Price, true);
        Check(result == (i == 3 ? ZhugeVisitPayment.Unlocked : ZhugeVisitPayment.VisitAccepted)
            && record.Visits == i, "one gem did not advance exactly one visit");
        Check(receipt.Consume(record, payer, true, 1, true) == ZhugeVisitPayment.Ignored
            && receipt.Cancel(payer) == ZhugeVisitPayment.Ignored, "accepted gem counted or refunded twice");
        receipt.Reset();
    }
    Check(record.Unlocked && !receipt.TryArm(record, payer, true), "unlocked cottage still charged gems");
}

static void VisitAndAltarFrames()
{
    Check(ZhugeCottageAnimation.CottageFrame(0) == 0 && ZhugeCottageAnimation.CottageFrame(1) == 1
        && ZhugeCottageAnimation.CottageFrame(2) == 2, "single visits used the wrong door frame");
    Check(ZhugeCottageAnimation.CottageFrame(3, 0.11f) == 3 && ZhugeCottageAnimation.CottageFrame(3, 0.13f) == 4
        && ZhugeCottageAnimation.CottageFrame(3, 0.22f) == 5 && ZhugeCottageAnimation.CottageFrame(3, 0.31f) == 6
        && ZhugeCottageAnimation.CottageFrame(3, 0.45f) == 6 && ZhugeCottageAnimation.CottageFrame(3, 0.47f) == 7
        && ZhugeCottageAnimation.CottageFrame(3) == 7, "door transition or loaded open state incorrect");
    float start = ZhugeCottageAnimation.ExitStartSeconds;
    for (int i = 0; i < 4; i++)
        Check(ZhugeCottageAnimation.ExitDoorFrame(start + (i + 0.5f) * ZhugeCottageAnimation.ExitStepSeconds) == 28 + i,
            "exit door frame " + i);
    Check(ZhugeCottageAnimation.ExitDoorFrame(0.29f) == -1
        && ZhugeCottageAnimation.ExitDoorFrame(ZhugeCottageAnimation.ExitEndSeconds) == -1, "exit timing");
    Check(MathF.Abs(ZhugeAtlasContract.CottageDoorOffsetX - 0.4375f) < 1e-6f, "cottage exit x offset");
    Check(ZhugeStargazeAltar.Frame(false, false, false, 0) == 0
        && ZhugeStargazeAltar.Frame(true, false, false, 0) == 1
        && ZhugeStargazeAltar.Frame(true, false, false, 0.5f) == 2
        && ZhugeStargazeAltar.Frame(true, false, false, 0.95f) == 3
        && ZhugeStargazeAltar.Frame(false, true, true, 0) == 4
        && ZhugeStargazeAltar.Frame(false, false, true, 0) == 5, "altar frame table mismatch");
    for (int i = 0; i < 8; i++)
        Check(ZhugeEastWindFx.Frame((i + 0.5f) * ZhugeEastWindFx.FrameSeconds) == i, "wind FX frame " + i);
}

static void ActorCadence()
{
    var actor = new ZhugeKongmingActorState(5, 17);
    int idleFrames = 0, restFrames = 0;
    float minX = actor.X, maxX = actor.X;
    var activities = new HashSet<ZhugeKongmingAction>();
    for (int i = 0; i < 36_000; i++)
    {
        var before = actor.Action;
        if (before == ZhugeKongmingAction.Idle)
        {
            idleFrames++;
            restFrames++;
        }
        actor.Tick(1f / 60f, false);
        minX = Math.Min(minX, actor.X);
        maxX = Math.Max(maxX, actor.X);
        if (before == ZhugeKongmingAction.Idle && actor.Action != before)
        {
            Check(restFrames >= 299 && restFrames <= 721, "idle interval fell outside 5–12 seconds");
            restFrames = 0;
        }
        activities.Add(actor.Action);
    }
    double idleFraction = idleFrames / 36000d;
    Near(4.50, minX, "left pavilion walk limit");
    Near(5.40, maxX, "right pavilion walk limit");
    Check(idleFraction >= 0.70 && idleFraction <= 0.80, "idle fraction outside art direction");
    Check(activities.SetEquals(new[] { ZhugeKongmingAction.Idle, ZhugeKongmingAction.Fan,
        ZhugeKongmingAction.Stroll, ZhugeKongmingAction.Stargaze }), "ambient action missing");

    actor.Tick(0.01f, false, actor.X + 2.51f);
    Check(actor.Action != ZhugeKongmingAction.DispatchWave, "waved outside the dispatch range");
    actor.Tick(0.01f, false, actor.X - 2.5f);
    Check(actor.Action == ZhugeKongmingAction.DispatchWave && !actor.FacingRight, "nearby Liuma did not get a wave");
    actor.Tick(2f, false);
    actor.Tick(0.01f, false, actor.X + 1f);
    Check(actor.Action != ZhugeKongmingAction.DispatchWave, "waved again before dispatch cooldown");
    actor.Tick(12f, false);
    actor.Tick(0.01f, false, actor.X + 1f);
    Check(actor.Action == ZhugeKongmingAction.DispatchWave && actor.FacingRight, "second passage did not get a wave");
    actor.Tick(0.01f, true, actor.X);
    Check(actor.Action == ZhugeKongmingAction.EastWindChant && actor.Frame >= 20 && actor.Frame <= 23,
        "active East Wind did not take precedence");
}

static ZhugeWorldTimeSnapshot World(int day, float hour, float dt = 0f, bool red = false, bool night = false,
    bool online = false, bool authority = true, bool saving = false, bool challenge = false, int biome = 2,
    float dayStart = 6f)
    => new(true, true, saving, online, authority, challenge, 2, biome, !night, night, red, false,
        hour, dayStart, 18f, day, 0, -100, 100, 0, 0, dt);

static void BloodMoon()
{
    var record = new ZhugeCampaignRecord { Visits = 3 };
    var wind = new ZhugeEastWindPolicy();
    Check(!wind.Tick(record, 3, World(8, 17f, red: true)), "blood moon started before night");
    Check(wind.Tick(record, 3, World(8, 23.99f, red: true, night: true)), "blood moon did not trigger");
    Check(record.LastBloodMoonAutoReign == 3 && record.LastBloodMoonAutoDay == 8, "blood moon was not recorded");
    Check(!wind.Tick(record, 3, World(9, 0f, 66f, red: true, night: true)), "same episode retriggered after midnight");
    Check(!wind.Tick(record, 3, World(9, 18f, red: true, night: true)), "continuous red moon cleared its latch");
    var reloaded = new ZhugeEastWindPolicy();
    Check(!reloaded.Tick(record.Copy(), 3, World(9, 0f, red: true, night: true)), "reload retriggered the same night");
    Check(!reloaded.Tick(record, 3, World(9, 8f)), "daylight triggered wind");
    Check(reloaded.Tick(record, 3, World(9, 22f, red: true, night: true)), "the next episode was not allowed");
}

static void Prayer()
{
    foreach (int biome in new[] { 0, 6 })
    {
        var record = new ZhugeCampaignRecord { Visits = 3 };
        var wind = new ZhugeEastWindPolicy();
        Check(!wind.TryPray(record, 1, World(9, 20f, online: true, authority: false, biome: biome), 10)
            && record.LastPrayerAbsHours == null && !wind.Engaged, "guest prayer changed the wind or cooldown");
        Check(!wind.Tick(record, 1, World(9, 22f, online: true, authority: false, red: true, night: true, biome: biome))
            && record.LastBloodMoonAutoDay == -1 && record.LastBloodMoonAutoReign == -1 && !wind.Engaged, "guest blood moon changed the wind or record");
        var host = new ZhugeEastWindPolicy();
        var hostRecord = record.Copy();
        Check(host.TryPray(hostRecord, 1, World(9, 20f, online: true, authority: true, biome: biome), 10)
            && hostRecord.LastPrayerAbsHours != null && host.Engaged, "online host prayer did not invoke");
        Check(host.Tick(hostRecord, 1, World(9, 22f, 66f, online: true, authority: true, red: true, night: true, biome: biome))
            && hostRecord.LastBloodMoonAutoDay == 9 && host.Elapsed == 0f, "online host blood moon did not invoke");
        Check(!wind.TryPray(record, 1, World(9, 20f, authority: false, biome: biome), 10), "non-authority prayer accepted");
        Check(!wind.TryPray(record, 1, World(9, 20f, challenge: true, biome: biome), 10), "challenge prayer accepted");
        Check(!wind.TryPray(record, 1, World(9, 20f, saving: true, biome: biome), 10), "save-time prayer accepted");
        Check(!wind.TryPray(record, 1, World(9, 20f, biome: biome), 9) && record.LastPrayerAbsHours == null,
            "partial payment started a cooldown");
        Check(wind.TryPray(record, 1, World(9, 20f, biome: biome), 10), "valid prayer did not invoke");
        Check(!wind.CanPray(record, 1, World(10, 8f, biome: biome)), "second prayer accepted during invocation");
        wind.Tick(record, 1, World(10, 8f, ZhugeEastWindPolicy.InvocationSeconds, biome: biome));
        Check(wind.EastWindActive && !wind.CanPray(record, 1, World(10, 8f, biome: biome)),
            "second prayer accepted during active wind");
        wind.Tick(record, 1, World(10, 8f, 66f, biome: biome));
        Check(!new ZhugeEastWindPolicy().CanPray(record.Copy(), 1, World(10, 7.999f, biome: biome)),
            "reloading bypassed cross-midnight cooldown");
        Check(wind.CanPray(record, 1, World(10, 8f, biome: biome, dayStart: biome == 6 ? 5f : 6f)),
            "12-hour boundary remained blocked");
        Check(wind.CanPray(record, 2, World(0, 8f, biome: biome)), "prior reign locked the new reign");
    }
}

static void Dipper()
{
    var record = new ZhugeCampaignRecord { Visits = 3 };
    var wind = new ZhugeEastWindPolicy();
    Check(wind.TryPray(record, 0, World(2, 12f), 10), "failed to start star reveal");
    for (int i = 0; i < 7; i++)
    {
        Check(wind.Invoking && !wind.EastWindActive && wind.DipperFrame == i, "wrong star reveal order at " + i);
        if (i < 6) wind.Tick(record, 0, World(2, 12f, 0.48f));
    }
    Near(0.65, wind.DipperAlpha(0f), "daylight alpha floor");
    Near(0.92, wind.DipperAlpha(1f), "night alpha");
    wind.Tick(record, 0, World(2, 12f, 0.321f));
    Check(wind.EastWindActive && wind.DipperFrame == 7, "connected stars did not start the wind");
    wind.Tick(record, 0, World(2, 12f, 59.98f));
    Check(wind.EastWindActive, "wind ended before 60 seconds");
    wind.Tick(record, 0, World(2, 12f, 1.019f));
    Check(!wind.EastWindActive && wind.ShowDipper, "stars did not enter fade");
    Near(0.46, wind.DipperAlpha(1f), "half-fade alpha");
    wind.Tick(record, 0, World(2, 12f, 1.01f));
    Check(!wind.ShowDipper, "stars did not finish fading");
}

static void FireGeometry()
{
    Check(ZhugeFireExtension.TryPlan(-7f, 5.5f, 0f, out var dir, out var x) && dir == -1, "left fire went inward");
    Near(-12.5, x, "wide collider was clipped or misplaced");
    Check(ZhugeFireExtension.TryPlan(10f, 0.25f, 10f, out dir, out x) && dir == 1, "campfire tie goes right");
    Near(10.25, x, "narrow collider was widened");
    Check(!ZhugeFireExtension.TryPlan(2f, float.NaN, 0f, out _, out _)
        && !ZhugeFireExtension.TryPlan(2f, 0f, 0f, out _, out _), "invalid collider generated fire");
    Near(0.30, ZhugeFireExtension.DelaySeconds, "delay");
    Check(ZhugeFireExtension.QueueCapacity == 32, "fire queue cap");
}

static void FireMarks()
{
    var marks = new ZhugeGeneratedFireMarks();
    var pointer = new IntPtr(11);
    Check(!marks.Contains(pointer, 2.001f, 1, 30), "fresh fire was already marked");
    marks.Add(pointer, 2.001f, 1, 30);
    Check(marks.Contains(pointer, 2.2f, 1, 30), "same-frame pointer not recognized");
    Check(marks.Contains(IntPtr.Zero, 2.006f, 1, 30), "micro-cell fallback missed");
    Check(!marks.Contains(pointer, 2.001f, 1, 31), "stale mark suppressed a recycled pool object");
    for (int i = 0; i < ZhugeGeneratedFireMarks.Capacity; i++) marks.Add(new IntPtr(1000 + i), i + 25, 1, 30);
    Check(!marks.Contains(pointer, 2.001f, 1, 30), "old mark was not evicted at capacity");
    Check(marks.Contains(new IntPtr(1255), 0, 1, 30), "newest mark was discarded");
}

static void AtlasDimensions()
{
    CheckAtlases();
    Check(ZhugeAtlasContract.KongmingPixelsPerUnit == 40f, "Kongming must use 40 pixels per unit");
    Check(ZhugeAtlasContract.KongmingCellWidth == 40, "Kongming cells must be 40 pixels wide");
    Check(ZhugeAtlasContract.KongmingCellHeight == 45, "Kongming cells must be 45 pixels tall");
    Check(ZhugeAtlasContract.KongmingCellWidth / ZhugeAtlasContract.KongmingPixelsPerUnit == 1.0d,
        "Kongming cells must be 1.0 world units wide");
    Check(ZhugeAtlasContract.KongmingCellHeight / ZhugeAtlasContract.KongmingPixelsPerUnit == 1.125d,
        "Kongming cells must be 1.125 world units tall");
}

static void CheckAtlases([System.Runtime.CompilerServices.CallerFilePath] string sourcePath = "")
{
    var assetsDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourcePath)!, "../../il2cpp/Assets"));
    var expected = new (string File, int Width, int Height)[]
    {
        (ZhugeAtlasContract.CottageFile, ZhugeAtlasContract.CottageCols * ZhugeAtlasContract.CottageCellWidth, ZhugeAtlasContract.CottageRows * ZhugeAtlasContract.CottageCellHeight),
        (ZhugeAtlasContract.AltarFile, ZhugeAtlasContract.AltarCols * ZhugeAtlasContract.AltarCellWidth, ZhugeAtlasContract.AltarRows * ZhugeAtlasContract.AltarCellHeight),
        (ZhugeAtlasContract.PavilionFile, ZhugeAtlasContract.PavilionCols * ZhugeAtlasContract.PavilionCellWidth, ZhugeAtlasContract.PavilionRows * ZhugeAtlasContract.PavilionCellHeight),
        (ZhugeAtlasContract.KongmingFile, ZhugeAtlasContract.KongmingCols * ZhugeAtlasContract.KongmingCellWidth, ZhugeAtlasContract.KongmingRows * ZhugeAtlasContract.KongmingCellHeight),
        (ZhugeAtlasContract.LiumaFile, ZhugeAtlasContract.LiumaCols * ZhugeAtlasContract.LiumaCellWidth, ZhugeAtlasContract.LiumaRows * ZhugeAtlasContract.LiumaCellHeight),
        (ZhugeAtlasContract.MuNiuFile, ZhugeAtlasContract.MuNiuCols * ZhugeAtlasContract.MuNiuCellWidth, ZhugeAtlasContract.MuNiuRows * ZhugeAtlasContract.MuNiuCellHeight),
        (ZhugeAtlasContract.MuNiuToolFile, ZhugeAtlasContract.MuNiuToolCols * ZhugeAtlasContract.MuNiuToolCellWidth, ZhugeAtlasContract.MuNiuToolRows * ZhugeAtlasContract.MuNiuToolCellHeight),
        (ZhugeAtlasContract.BigDipperFile, ZhugeAtlasContract.BigDipperCols * ZhugeAtlasContract.BigDipperCellWidth, ZhugeAtlasContract.BigDipperRows * ZhugeAtlasContract.BigDipperCellHeight),
        (ZhugeAtlasContract.EastWindFxFile, ZhugeAtlasContract.EastWindFxCols * ZhugeAtlasContract.EastWindFxCellWidth, ZhugeAtlasContract.EastWindFxRows * ZhugeAtlasContract.EastWindFxCellHeight),
    };
    ReadOnlySpan<byte> signature = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };
    foreach (var (file, width, height) in expected)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(assetsDir, file));
        Check(bytes.Length >= 24 && bytes.AsSpan(0, 8).SequenceEqual(signature)
            && bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8), file + " missing PNG IHDR");
        int actualWidth = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4));
        int actualHeight = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4));
        Check(actualWidth == width && actualHeight == height,
            $"{file} size mismatch: expected {width}x{height}, got {actualWidth}x{actualHeight}");
    }
}

sealed class DiagnosticException(string message, string stack) : Exception(message)
{
    internal int StackReads { get; private set; }

    public override string StackTrace
    {
        get
        {
            StackReads++;
            return stack;
        }
    }
}
