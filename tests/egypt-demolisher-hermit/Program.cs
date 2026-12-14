using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.EgyptDemolisherHermitPolicy;

const int tertiaryLand = 14;
const string campaignGuid = "ab123456-7890-4abc-8def-012345678901";
int passed = 0;
Run("native Demolisher identity and campaign scope", () =>
{
    Check(Policy.HermitTypeId == 7 && Policy.HermitSyncId == 933);
    Check(Policy.CanUseCabin(true, false, true, 0));
    Check(!Policy.CanUseCabin(false, false, true, 0));
    Check(!Policy.CanUseCabin(true, true, true, 0));
    Check(!Policy.CanUseCabin(true, false, false, 0));
    Check(!Policy.CanUseCabin(true, false, true, 1));
});

Run("Greece uses only island 14 and the native Egyptian biome is excluded", () =>
{
    for (int land = 0; land <= 20; land++)
    {
        Check(Policy.ShouldPlaceCabin(Policy.GreeceBiome, land, tertiaryLand, null) == (land == tertiaryLand));
        Check(!Policy.ShouldPlaceCabin(Policy.EgyptBiome, land, tertiaryLand, null));
        Check(!Policy.ShouldPlaceCabin(4, land, tertiaryLand, null));
    }
});

Run("forest cabin placement is pinned to the first selected non-home island", () =>
{
    for (int biome = 0; biome <= 3; biome++)
    {
        Check(!Policy.ShouldPlaceCabin(biome, 0, tertiaryLand, null));
        Check(Policy.ShouldPlaceCabin(biome, 1, tertiaryLand, null));
        Check(Policy.ShouldPlaceCabin(biome, 3, tertiaryLand, null));
        var saved = new Policy.Placement(0, campaignGuid, biome, 3, true, -112.375f);
        Check(Policy.ShouldPlaceCabin(biome, 3, tertiaryLand, saved));
        Check(!Policy.ShouldPlaceCabin(biome, 1, tertiaryLand, saved));
        Check(!Policy.ShouldPlaceCabin(biome, 4, tertiaryLand, saved));
        Check(!Policy.ShouldPlaceCabin((biome + 1) % 4, 3, tertiaryLand, saved));
    }
});

Run("placement retains island, exact coordinate and campaign GUID after slot compaction", () =>
{
    var saved = new Policy.Placement(2, campaignGuid, 3, 5, true, -112.375f);
    Check(Policy.TryReadPlacements(null, out var empty) && empty.Count == 0);
    Check(Policy.TryReadPlacements(Policy.WritePlacements(new[] { saved }), out var placements));
    Check(placements[2] == saved);
    var compacted = placements[2] with { Slot = 1 };
    Check(Policy.TryReadPlacements(Policy.WritePlacements(new[] { compacted }), out placements));
    Check(!placements.ContainsKey(2) && placements[1] == compacted);
});

Run("invalid or duplicate placement records fail closed", () =>
{
    var saved = new Policy.Placement(0, campaignGuid, 0, 1, true, 32f);
    Check(!Policy.TryReadPlacements("{", out _));
    Check(!Policy.TryReadPlacements(Policy.WritePlacements(new[] { saved, saved with { Slot = 1 } }), out _));
    Check(!Policy.TryReadPlacements(Policy.WritePlacements(new[] { saved with { CabinLand = 0 } }), out _));
    Check(!Policy.TryReadPlacements(Policy.WritePlacements(new[] { saved with { BiomeIndex = 5 } }), out _));
    Check(!Policy.TryReadPlacements(Policy.WritePlacements(new[] { saved with { Guid = "invalid" } }), out _));
});

Run("the three-gem chest can be placed alongside existing island supplies", () =>
{
    var input = new PerIslandGemPlacementInput
    {
        GroundMinX = -130f, GroundMaxX = 130f, CampfireX = 0f,
        KingdomLeftX = -30f, KingdomRightX = 30f,
        Count = PerIslandGemSupplyPolicy.Count(PerIslandGemSupplyKind.DemolisherHermit),
        Seed = 5,
        ExistingXs = new[] { -110f, -95f, 110f },
        Obstacles = new[] { new PerIslandGemObstacle(85f, 95f) }
    };
    Check(PerIslandGemPlacementPlanner.TrySelect(input, x => x == 70f, out var chestXs));
    Check(chestXs.SequenceEqual(new[] { 70f }));
});

Console.WriteLine($"{passed} passed");

void Run(string name, Action test)
{
    test();
    passed++;
    Console.WriteLine($"PASS {name}");
}

static void Check(bool condition)
{
    if (!condition) throw new InvalidOperationException("Assertion failed");
}
