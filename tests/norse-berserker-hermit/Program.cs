using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.NorseBerserkerCabinPlacementPlanner;
using static KingdomEnhancedMod.NorseBerserkerHermitLogic;
using static KingdomEnhancedMod.NorseBerserkerHermitPosition;

internal static class Program
{
    private static int _assertions;

    private static void Main()
    {
        VerifyBiomes();
        VerifyHermitSpawnHeight();
        VerifyCabinMigration();
        VerifyFireCabinPolicy();
        VerifyGreeceQuotaEligibility();
        VerifyGreeceVisitOrders();
        VerifyGreeceLegacyFallbacks();
        VerifyTransitions();
        VerifyReigns();
        VerifyNestedRedirect();
        VerifyCodec();
        VerifyPlacement();
        VerifyMountAreaPlacement();
        VerifyTwoGreeceCabins();
        VerifyProductionContracts();
        Console.WriteLine($"PASS: Norse Berserker Hermit ({_assertions} assertions)");
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        _assertions++;
    }

    private static void VerifyBiomes()
    {
        foreach (int biome in new[] { 0, 1, 2, 5, 6 })
            Check(IsEligibleBiome(biome, 5), $"eligible biome {biome}");
        foreach (int biome in new[] { -1, 3, 4, 99 })
            Check(!IsEligibleBiome(biome, 5), $"ineligible biome {biome}");
        Check(!IsEligibleBiome(3, 3) && !IsEligibleBiome(99, 99), "Norselands and unknown indexes remain excluded");

        for (int land = -1; land <= 14; land++)
            Check(ShouldPlaceCabinOnLand(5, 5, land) == (land == 13), $"Greece cabin placement on land {land}");
        foreach (int biome in new[] { 0, 1, 2, 6 })
        {
            foreach (int land in new[] { 0, 1, 4, 13 })
                Check(ShouldPlaceCabinOnLand(biome, 5, land), $"biome {biome} can place its first cabin on land {land}");
            Check(!ShouldPlaceCabinOnLand(biome, 5, -1), $"biome {biome} rejects invalid land");
        }
        Check(!ShouldPlaceCabinOnLand(3, 5, 13) && !ShouldPlaceCabinOnLand(5, 4, 13),
            "Norselands and an unconfirmed Greece biome cannot place a cabin");
    }

    private static void VerifyHermitSpawnHeight()
    {
        foreach (float groundTop in new[] { 0.875f, 2.25f, -1.25f })
        {
            ComputeHermitSpawnHeightAndDepth(true, groundTop, 1f, 0.6f, out float y, out float z);
            Check(y == groundTop + 0.05f && y > groundTop && y != 0f && z == 0.6f,
                $"Hermit clears the ground at {groundTop}");
        }

        ComputeHermitSpawnHeightAndDepth(false, 10f, 1.25f, 0.8f, out float prefabY, out float prefabZ);
        Check(prefabY == 1.25f + 0.05f && prefabZ == 0.8f, "missing ground uses the prefab height and depth");
        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            ComputeHermitSpawnHeightAndDepth(true, invalid, 1.25f, invalid, out float fallbackY, out float fallbackZ);
            Check(fallbackY == prefabY && fallbackZ == 0.6f, $"non-finite ground and depth fall back ({invalid})");
        }
        foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            ComputeHermitSpawnHeightAndDepth(false, 0f, invalid, invalid, out float y, out float z);
            Check(y == 0.875f + 0.05f && y > 0f && z == 0.6f, $"invalid prefab pose uses native defaults ({invalid})");
        }
    }

    private static void VerifyCabinMigration()
    {
        const int v1 = NorseBerserkerSaveDocument.LegacyVersion;
        const int v2 = NorseBerserkerSaveDocument.CurrentVersion;
        foreach (var (version, biome, land, expectedReset, expectedLand) in new[]
        {
            (v1, 5, 1, true, -1), (v1, 5, 13, true, -1), (v1, 0, 1, true, 1), (v1, 6, 0, false, 0),
            (v1, 5, -1, false, -1), (v2, 5, 13, false, 13), (v2, 5, 1, true, -1), (v2, 0, 1, false, 1)
        })
        {
            var record = new NorseBerserkerCampaignRecord
            {
                BiomeIndex = biome, CabinLand = land, HasCabinX = land >= 0, CabinX = land >= 0 ? -621f : 0f,
                LastReign = 2
            };
            Check(ApplyLegacyV1Migration(record, version, 5) == expectedReset, $"v{version} biome {biome} land {land} relocation");
            Check(record.CabinLand == expectedLand && record.HasCabinX == (!expectedReset && land >= 0)
                && record.CabinX == (!expectedReset && land >= 0 ? -621f : 0f) && record.LastReign == 2
                && record.Position == GemLocked, $"v{version} biome {biome} land {land} relocation fields");
            Check(!ApplyLegacyV1Migration(record, version, 5), "migration is idempotent before and after save");
        }
        Check(!ApplyLegacyV1Migration(null, v1, 5), "missing campaign has no placement to migrate");
        var egypt = new NorseBerserkerCampaignRecord { BiomeIndex = 6, CabinLand = 5, HasCabinX = true, CabinX = -621f };
        Check(!ApplyLegacyV1Migration(egypt, v1, 5) && egypt.CabinX == -621f
            && IsCabinOnLand(egypt, 6, 5, 5) && !IsCabinOnLand(egypt, 6, 5, 7), "Egypt save restores its old cabin and exact X");
        Check(!CanShowEgyptCabinIcon(egypt, true) && !CanShowEgyptCabinIcon(egypt, false), "old Egypt cabin has no duplicate icon");
        egypt.CabinLand = -1;
        Check(CanShowEgyptCabinIcon(egypt, true) && CanShowEgyptCabinIcon(null, true)
            && !CanShowEgyptCabinIcon(egypt, false), "new Egypt cabin icon follows the extension gate");
        egypt.CabinLand = 7;
        Check(CanShowEgyptCabinIcon(egypt, false), "placed land 7 cabin remains available after disabling grants");
        for (int land = 0; land <= 9; land++)
        {
            Check(ShouldPlaceFirstEgyptCabin(land, true) == (land == 7), $"Egypt enabled first placement land {land}");
            Check(ShouldPlaceFirstEgyptCabin(land, false) == (land < 7), $"Egypt disabled first placement land {land}");
        }

        // Legacy unlocked Greece save on Land 11 (e.g. CoinLocked): Land 11 never spawns a second cabin,
        // Land 13 hosts the cabin and accepts 3-coin resummon without mutating the unlocked record.
        var greeceUnlockedOnLand11 = new NorseBerserkerCampaignRecord
        {
            BiomeIndex = 5, CabinLand = 11, HasCabinX = true, CabinX = 80f, Position = CoinLocked, HermitLand = 11
        };
        Check(!IsCabinOnLand(greeceUnlockedOnLand11, 5, 5, 11) && !CanPayCabin(greeceUnlockedOnLand11, 5, 5, 11, false),
            "unlocked Greece save from Land 11 never spawns or pays a duplicate Berserker cabin on Land 11");
        Check(IsCabinOnLand(greeceUnlockedOnLand11, 5, 5, 13) && CanPayCabin(greeceUnlockedOnLand11, 5, 5, 13, false),
            "unlocked Greece save from Land 11 routes cabin and coin payment to Land 13");
        Check(IsCabinOnLand(greeceUnlockedOnLand11, 0, 5, 11) && !IsCabinOnLand(greeceUnlockedOnLand11, 0, 5, 13),
            "non-Greece worlds continue using their recorded CabinLand");
        var unplacedGreece = new NorseBerserkerCampaignRecord { BiomeIndex = 5, CabinLand = -1, Position = GemLocked };
        Check(!IsCabinOnLand(unplacedGreece, 5, 5, 13) && !CanPayCabin(unplacedGreece, 5, 5, 13, false),
            "unplaced Greece GemLocked record is not payable before placement succeeds");

        foreach (var position in Enum.GetValues<NorseBerserkerHermitPosition>())
        {
            Check(IsUnlockedForMapIcon(position) == (position != GemLocked && position != CoinLocked),
                $"map silhouette for {position}");
            if (position == GemLocked) continue;
            foreach (int version in new[] { v1, v2 })
            {
                var document = new NorseBerserkerSaveDocument
                {
                    Version = version,
                    Campaigns =
                    {
                        new()
                        {
                            Guid = "378a8fa0de9949da830d67238abe1642", Slot = 3, BiomeIndex = 5,
                            CabinLand = 1, HasCabinX = true, CabinX = -621f, Position = position,
                            HermitLand = 8, HasHermitX = true, HermitX = 9f, PreferredPlayer = 1, LastReign = 4
                        }
                    }
                };
                string before = NorseBerserkerSaveCodec.Serialize(document);
                Check(!ApplyLegacyV1Migration(document.Campaigns[0], version, 5)
                    && NorseBerserkerSaveCodec.Serialize(document) == before,
                    $"v{version} {position} record remains entirely unchanged");
            }
        }
    }

    private static void VerifyFireCabinPolicy()
    {
        Check(GreeceFireHermitCabinPolicy.TargetLand == 11 && GreeceFireHermitCabinPolicy.FireHermitTypeId == 6,
            "Fire cabin uses the primary mount island and the real native type");
        foreach (var (enabled, biome, greece, online, auth, challenge, eligible) in new[]
        {
            (true, 5, 5, false, true, 0, true), (false, 5, 5, false, true, 0, false),
            (true, 0, 5, false, true, 0, false), (true, 5, 4, false, true, 0, false),
            (true, 5, 5, true, true, 0, false), (true, 5, 5, false, false, 0, false),
            (true, 5, 5, false, true, 1, false)
        })
        {
            Check(GreeceFireHermitCabinPolicy.IsEligibleMapIcon(enabled, biome, greece, online, auth, challenge) == eligible,
                $"Fire icon eligibility {enabled}/{biome}/{greece}/{online}/{auth}/{challenge}");
            Check(GreeceFireHermitCabinPolicy.IsEligibleScene(enabled, biome, greece, 11, online, auth, challenge) == eligible,
                $"Fire cabin eligibility {enabled}/{biome}/{greece}/{online}/{auth}/{challenge}");
        }
        foreach (int land in new[] { -1, 0, 10, 12, 13 })
            Check(!GreeceFireHermitCabinPolicy.IsEligibleScene(true, 5, 5, land, false, true, 0),
                $"Fire cabin stays off land {land}");

        foreach (int position in new[] { -1, 0, 1, 2, 3, 4, 5, 6 })
        {
            Check(GreeceFireHermitCabinPolicy.ShouldUsePostLossCoinCost(position) == (position != 0),
                $"Fire coin cost for native status {position}");
            Check(GreeceFireHermitCabinPolicy.CanPayCabin(position, false) == (position is 0 or 1 or 4),
                $"Fire cabin payment for native status {position} without a live Fire hermit");
            Check(!GreeceFireHermitCabinPolicy.CanPayCabin(position, true),
                $"live Fire hermit blocks payment for native status {position}");
        }

        // Norse Berserker Hermit reuses the Knight prefab (HermitType.Knight == 4) and must never
        // block or prematurely re-price a vanilla Knight fallback cabin on Land 11.
        Check(!GreeceFireHermitCabinPolicy.IsMatchingNativeLiveHermit(4, 4, true),
            "Norse Berserker Hermit does not count as a live vanilla Knight hermit");
        Check(GreeceFireHermitCabinPolicy.IsMatchingNativeLiveHermit(4, 4, false),
            "live vanilla Knight hermit matches the vanilla Knight fallback cabin");
        Check(!GreeceFireHermitCabinPolicy.IsMatchingNativeLiveHermit(6, 4, false),
            "unrelated native hermit type does not match another cabin");
        Check(GreeceFireHermitCabinPolicy.CanPayCabin(0, GreeceFireHermitCabinPolicy.IsMatchingNativeLiveHermit(4, 4, true)),
            "GemLocked vanilla Knight cabin stays payable while Norse Berserker Hermit is in scene");
    }

    private static void VerifyGreeceQuotaEligibility()
    {
        foreach (var (enabled, biome, greece, online, auth, challenge) in new[]
        {
            (false, 5, 5, false, true, 0), (true, 0, 5, false, true, 0),
            (true, 5, 4, false, true, 0), (true, 4, 4, false, true, 0),
            (true, 5, 5, true, true, 0), (true, 5, 5, false, false, 0), (true, 5, 5, false, true, 1)
        })
        {
            bool eligible = GreeceHermitQuotaPolicy.IsEligibleCampaign(enabled, biome, greece, online, auth, challenge);
            Check(!eligible && !GreeceHermitQuotaPolicy.EvaluateIslandQuota(
                eligible, true, 1, Array.Empty<int>(), Array.Empty<int>()).Apply, "ineligible campaign leaves quotas alone");
        }

        Check(GreeceHermitQuotaPolicy.IsEligibleCampaign(true, 5, 5, false, true, 0), "single-player Greece campaign eligible");
        foreach (int land in new[] { -1, 0, 9, 10, 11, 12, 13 })
            Check(!GreeceHermitQuotaPolicy.EvaluateIslandQuota(true, true, land, Array.Empty<int>(), Array.Empty<int>()).Apply,
                $"physical island {land} leaves native quotas alone");
        Check(!GreeceHermitQuotaPolicy.EvaluateIslandQuota(true, false, 1, Array.Empty<int>(), Array.Empty<int>()).Apply,
            "a config missing the shared Hermits group leaves quotas alone");
    }

    private static void VerifyGreeceVisitOrders()
    {
        var order = new int[8];
        int tested = 0;
        Permute(0, 0);
        Check(tested == 40320, "all 8! distinct Greek island visit orders");
        Console.WriteLine($"PASS: Greece quota makes all {tested:N0} visit orders reach 6/6 with no early Land 11 cabins");

        void Permute(int index, int mask)
        {
            if (index == order.Length)
            {
                VerifyOrder();
                tested++;
                return;
            }
            for (int bit = 0; bit < order.Length; bit++)
            {
                int flag = 1 << bit;
                if ((mask & flag) != 0) continue;
                order[index] = bit + 1;
                Permute(index + 1, mask | flag);
            }
        }

        void VerifyOrder()
        {
            var visited = new HashSet<int>();
            var used = new HashSet<int>();
            int godCabins = 0, questCabins = 0;
            foreach (int land in order)
            {
                var quota = GreeceHermitQuotaPolicy.EvaluateIslandQuota(true, true, land, visited, used);
                Check(quota.Apply && quota.RemainingHermitsCount == 6 - used.Count, "new save keeps every remaining hermit eligible");
                Check(quota.EligibleHermitBlockGroups.Count == quota.RemainingHermitsCount
                    && !quota.EligibleHermitBlockGroups.Any(used.Contains), "already placed hermits stay out of the candidate pool");
                if (quota.RequireHermitOnThisIsland)
                {
                    // Vary the native candidate chosen across islands while placing a single cabin.
                    int candidate = quota.EligibleHermitBlockGroups[land % quota.RemainingHermitsCount];
                    Check(used.Add(candidate), "a required island places exactly one unique hermit");
                    if (GreeceHermitQuotaPolicy.IsGodHermitLand(land)) godCabins++;
                    if (GreeceHermitQuotaPolicy.IsQuestHermitLand(land)) questCabins++;
                }
                visited.Add(land);
                Check(GreeceHermitQuotaPolicy.ComputeLand11FallbackHermits(visited, used).Count == 0,
                    "Land 11 never gets ahead of the original islands");
            }
            Check(used.Count == 6 && godCabins == 2 && questCabins == 4, "six unique hermits on four quest and two god islands");
        }
    }

    private static void VerifyGreeceLegacyFallbacks()
    {
        var expected = new[]
        {
            new GreeceVanillaHermitSpec(0, 45, "Hermit House Horsekeeper_greece"),
            new GreeceVanillaHermitSpec(1, 46, "Hermit House Horn_greece"),
            new GreeceVanillaHermitSpec(2, 27, "Hermit House Ballista_greece"),
            new GreeceVanillaHermitSpec(3, 28, "Hermit House Baker_greece"),
            new GreeceVanillaHermitSpec(4, 29, "Hermit House Knight_greece"),
            new GreeceVanillaHermitSpec(6, 123, "Hermit House Fire_greece")
        };
        Check(GreeceHermitQuotaPolicy.VanillaHermits.SequenceEqual(expected)
            && GreeceHermitQuotaPolicy.HermitsGroupId == 36 && GreeceHermitQuotaPolicy.MaxLand11FallbackCabins == 2,
            "Greek vanilla catalog uses the canonical IDs and asset names");
        Check(!GreeceHermitQuotaPolicy.TryGetBlockGroupForHermitType(5, out _)
            && !GreeceHermitQuotaPolicy.TryGetSpecByHermitType(1004, out _), "other hermit types stay out of the vanilla quota");
        int[] allLands = Enumerable.Range(1, 8).ToArray();
        int[] allGroups = expected.Select(spec => spec.BlockGroupId).ToArray();

        for (int i = 0; i < expected.Length; i++)
        {
            var first = expected[i];
            Check(GreeceHermitQuotaPolicy.TryGetSpecByHermitType(first.HermitTypeId, out var spec) && spec == first
                && GreeceHermitQuotaPolicy.TryGetBlockGroupForHermitType(first.HermitTypeId, out int group)
                && group == first.BlockGroupId, "native hermit map identity resolves to its exact shared group and prefab");
            CheckFallback(new[] { first });
            for (int j = i + 1; j < expected.Length; j++) CheckFallback(new[] { first, expected[j] });
        }

        // Slot 1 has a roaming Fire from the existing fallback cabin and no Fire on the original islands.
        int roamingPosition = 2;
        var slotOneFallback = GreeceHermitQuotaPolicy.ComputeLand11FallbackHermits(allLands, allGroups[..^1]);
        Check(slotOneFallback.SequenceEqual(new[] { expected[^1] })
            && GreeceFireHermitCabinPolicy.ShouldUsePostLossCoinCost(roamingPosition)
            && !GreeceFireHermitCabinPolicy.CanPayCabin(roamingPosition, true)
            && !GreeceFireHermitCabinPolicy.CanPayCabin(roamingPosition, false),
            "slot 1 keeps the Fire cabin at post-loss cost and blocks a second roaming Fire");
        foreach (int position in new[] { 4, 1 })
            Check(GreeceFireHermitCabinPolicy.ShouldUsePostLossCoinCost(position)
                && GreeceFireHermitCabinPolicy.CanPayCabin(position, false)
                && !GreeceFireHermitCabinPolicy.CanPayCabin(position, true), "lost or inherited Fire can use native post-loss payment");

        // G3 and G4 are the only unvisited islands, after the four quest islands under-produced.
        VerifyResume(new[] { 1, 2, 5, 6, 7, 8 }, 5, Array.Empty<int>());
        VerifyResume(new[] { 1, 2, 5, 6, 7, 8 }, 4, Array.Empty<int>());
        VerifyResume(new[] { 1, 2, 3, 5, 6, 7, 8 }, 4, new[] { 6 });
        VerifyResume(new[] { 1, 2, 5, 6, 7, 8 }, 2, new[] { 4, 6 });
        Check(GreeceHermitQuotaPolicy.ComputeLand11FallbackHermits(allLands, allGroups[..2])
            .Select(spec => spec.HermitTypeId).SequenceEqual(new[] { 4, 6 }), "a larger legacy deficit still caps Land 11 at two cabins");

        void CheckFallback(GreeceVanillaHermitSpec[] missing)
        {
            var groups = allGroups.Except(missing.Select(spec => spec.BlockGroupId)).ToArray();
            Check(GreeceHermitQuotaPolicy.ComputeLand11FallbackHermits(allLands, groups).SequenceEqual(missing),
                "each legacy deficit recovers exactly the missing types and prefab names in canonical order");
        }

        void VerifyResume(int[] previouslyVisited, int usedCount, int[] reservedIds)
        {
            var visited = new HashSet<int>(previouslyVisited);
            var used = new HashSet<int>(allGroups[..usedCount]);
            var reserved = GreeceHermitQuotaPolicy.ComputeLand11FallbackHermits(visited, used);
            Check(reserved.Select(spec => spec.HermitTypeId).SequenceEqual(reservedIds), "legacy fallback reserves only the deficit");
            foreach (int land in allLands.Except(previouslyVisited))
            {
                var quota = GreeceHermitQuotaPolicy.EvaluateIslandQuota(true, true, land, visited, used);
                Check(quota.Apply && quota.RemainingHermitsCount == 6 - used.Count - reserved.Count
                    && !quota.EligibleHermitBlockGroups.Intersect(reserved.Select(spec => spec.BlockGroupId)).Any(),
                    "the next original island and Land 11 have disjoint candidate pools");
                if (quota.RequireHermitOnThisIsland) Check(used.Add(quota.EligibleHermitBlockGroups[^1]), "legacy island adds one new hermit");
                visited.Add(land);
                Check(GreeceHermitQuotaPolicy.ComputeLand11FallbackHermits(visited, used).SequenceEqual(reserved),
                    "the same Land 11 types stay reserved before and after an original island is generated");
            }
            Check(used.Count + reserved.Count == 6, "old save fills the remaining types without duplicates");
        }
    }

    private static void VerifyTwoGreeceCabins()
    {
        var obstacles = new List<PlacementObstacle> { new(-48f, -38f), new(38f, 49f) };
        var trees = new[] { -78f, -65f, 65f, 78f };
        CabinPlacementInput Input(int seed) => new(0, -120, 120, -25, 25, false, 0, obstacles, trees, seed);

        Check(NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(Input(11), out float first), "Land 11 fits its first cabin");
        var exclusion = new PlacementObstacle(first - 8f, first + 8f);
        obstacles.Add(exclusion);
        Check(NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(Input(12), out float second), "Land 11 fits its staggered second cabin");
        Check(Clearance(second, exclusion) > 6.5f && Math.Abs(first) > 29f && Math.Abs(second) > 29f
            && trees.Any(tree => Math.Abs(tree - first) <= 16f) && trees.Any(tree => Math.Abs(tree - second) <= 16f),
            "both cabins are in outer forest and clear the first cabin's exclusion interval");
    }

    private static void VerifyTransitions()
    {
        var record = new NorseBerserkerCampaignRecord { CabinLand = 1 };
        Check(record.Position == GemLocked && CanPayCabin(record, 1, false), "initial gem payment");
        Check(!ShouldUsePostLossCoinCost(record) && !ShouldUsePostLossCoinCost(null), "initial gem cost");
        Check(!CanPayCabin(null, 1, false) && !CanPayCabin(record, 2, false), "missing record or wrong island");
        Check(!CanPayCabin(record, 1, true), "a live hermit always suppresses payment");

        ApplyCabinPaid(record, 1, 42.5f);
        Check(record.Position == Roaming && record.HermitLand == 1 && record.HasHermitX && record.HermitX == 42.5f,
            "payment spawns roaming hermit with exact position");
        Check(ShouldUsePostLossCoinCost(record) && !CanPayCabin(record, 1, true), "post-loss cost and active guard");
        Check(!CanPayCabin(record, 1, false), "same-island roaming record prevents duplicate payment after scene teardown");
        Check(ShouldSpawnHermitOnLoad(record, 1, out bool mount) && !mount, "load roaming hermit on its own island");
        Check(!ShouldSpawnHermitOnLoad(null, 1, out mount) && !mount, "missing record cannot spawn");

        ApplyNativeStatusTransition(record, (int)Roaming, 1, 2, 1);
        Check(record.HermitLand == 2 && record.PreferredPlayer == 1 && CanPayCabin(record, 1, false),
            "left-behind hermit makes cabin payable on its island");
        ApplyCabinPaid(record, 1, 44f);
        Check(record.HermitLand == 1 && !ShouldSpawnHermitOnLoad(record, 2, out mount) && !mount,
            "resummoning clears previous island's roaming claim");

        ApplyNativeStatusTransition(record, (int)PickedUp, 9, -1, 1);
        Check(record.Position == PickedUp && record.PreferredPlayer == 1 && record.HermitLand == 1,
            "invalid picker and native land fallback");
        Check(!CanPayCabin(record, 1, false) && !ShouldSpawnHermitOnLoad(record, 1, out mount) && !mount,
            "Greed carrying hermit blocks resummon and automatic spawn");
        ApplyNativeStatusTransition(record, 6, 0, 2, 1);
        Check(record.Position == PickedUp && record.PreferredPlayer == 1 && record.HermitLand == 1,
            "out-of-range native status leaves record intact");

        ApplyBoatDeparture(record, false, 0);
        Check(record.Position == PickedUp && record.PreferredPlayer == 1, "uncarried hermit does not leave on boat");
        ApplyBoatDeparture(record, true, 1);
        Check(record.Position == Passenger && record.PreferredPlayer == 1 && !record.HasHermitX, "boat passenger owns no ground X");
        foreach (int land in new[] { 0, 1, 2, 4 })
            Check(ShouldSpawnHermitOnLoad(record, land, out mount) && mount, $"mount passenger on arrival at {land}");
        Check(!CanPayCabin(record, 1, false), "passenger blocks resummon even when not active");

        ApplyNativeStatusTransition(record, (int)Stolen, 0, 1, 2);
        Check(record.Position == Stolen && record.HermitLand == 1 && !record.HasHermitX, "stolen records source island");
        Check(ShouldUsePostLossCoinCost(record) && CanPayCabin(record, 1, false), "stolen permits coin payment at cabin");
        Check(!CanPayCabin(record, 2, false) && !ShouldSpawnHermitOnLoad(record, 1, out mount) && !mount,
            "stolen requires explicit recovery and only pays at the cabin");
        ApplyStolenRecovery(record, 2, -25.75f);
        Check(record.Position == Roaming && record.HermitLand == 2 && record.HasHermitX && record.HermitX == -25.75f,
            "portal or PetGuard recovery records new exact position");

        ApplyNativeStatusTransition(record, (int)GemLocked, 0, -1, 2);
        Check(record.Position == CoinLocked && !record.HasHermitX && ShouldUsePostLossCoinCost(record),
            "an unlocked hermit never goes back to gem cost");
        Check(CanPayCabin(record, 1, false), "heir can make coin payment at cabin");
        ApplyNativeStatusTransition(record, (int)Passenger, 1, 3, 2);
        Check(record.Position == Passenger && record.PreferredPlayer == 1 && record.HermitLand == 3 && !record.HasHermitX,
            "native passenger transition uses supplied player and land");
    }

    private static void VerifyReigns()
    {
        Check(!ApplyReignAdvance(null, 4), "missing record has no reign");
        foreach (var position in Enum.GetValues<NorseBerserkerHermitPosition>())
        {
            var record = new NorseBerserkerCampaignRecord { Position = position, HasHermitX = true, HermitX = 25f };
            Check(!ApplyReignAdvance(record, -1) && record.LastReign == -1, "negative reign is ignored");
            Check(!ApplyReignAdvance(record, 3) && record.LastReign == 3 && record.Position == position,
                $"initial reign does not reset {position}");
            Check(!ApplyReignAdvance(record, 2) && !ApplyReignAdvance(record, 3) && record.LastReign == 3,
                $"older and repeated reigns do not reset {position}");
            Check(ApplyReignAdvance(record, 4) && record.LastReign == 4, $"record advancing reign for {position}");
            if (position == GemLocked)
                Check(record.Position == GemLocked && record.HasHermitX && record.HermitX == 25f, "heir preserves GemLocked");
            else
                Check(record.Position == CoinLocked && !record.HasHermitX && record.HermitX == 0f,
                    $"heir resets {position} and clears the stored position");
        }
    }

    private static void VerifyNestedRedirect()
    {
        var native = new NorseBerserkerCampaignRecord { Position = Passenger };
        var extra = new NorseBerserkerCampaignRecord { Position = Passenger };
        StatusRedirectScope.Pop();
        Check(!StatusRedirectScope.IsScoped && !StatusRedirectScope.IsRedirecting, "underflow leaves native routing active");
        StatusRedirectScope.Push(true);
        StatusRedirectScope.Push(false);
        Check(StatusRedirectScope.IsScoped && !StatusRedirectScope.IsRedirecting, "native dump nested in extra pickup targets native status");
        ApplyNativeStatusTransition(StatusRedirectScope.IsRedirecting ? extra : native, (int)Roaming, 0, 1, 1);
        StatusRedirectScope.Pop();
        Check(StatusRedirectScope.IsRedirecting && native.Position == Roaming && extra.Position == Passenger,
            "native dump leaves extra status untouched and restores outer redirect");
        StatusRedirectScope.Pop();
        StatusRedirectScope.Push(false);
        StatusRedirectScope.Push(true);
        Check(StatusRedirectScope.IsRedirecting, "extra dump nested in native pickup targets extra status");
        ApplyNativeStatusTransition(StatusRedirectScope.IsRedirecting ? extra : native, (int)CoinLocked, 1, 1, 1);
        StatusRedirectScope.Pop();
        Check(!StatusRedirectScope.IsRedirecting && native.Position == Roaming && extra.Position == CoinLocked,
            "extra dump leaves native status untouched and restores native routing");
        StatusRedirectScope.Pop();
        Check(!StatusRedirectScope.IsScoped && !StatusRedirectScope.IsRedirecting, "scope fully unwound");

        for (int i = 0; i < 16; i++) StatusRedirectScope.Push(i % 2 == 0);
        StatusRedirectScope.Push(false);
        StatusRedirectScope.Pop();
        for (int i = 15; i >= 0; i--)
        {
            Check(StatusRedirectScope.IsRedirecting == (i % 2 == 0), $"scope bit {i} survives nested unwind");
            StatusRedirectScope.Pop();
        }
        Check(!StatusRedirectScope.IsRedirecting, "bounded stack returns to native routing");
    }

    private static void VerifyCodec()
    {
        var staged = new NorseBerserkerCampaignRecord
        {
            Guid = "378a8fa0de9949da830d67238abe1642", Slot = 0, BiomeIndex = 0, CabinLand = 1, HasCabinX = true, CabinX = 81.25f,
            Position = Roaming, HermitLand = 2, HasHermitX = true, HermitX = -25.75f, PreferredPlayer = 1, LastReign = 4
        };
        var live = staged.Clone();
        ApplyBoatDeparture(live, true, 0);
        live.Slot = 1;
        Check(staged.Position == Roaming && staged.HasHermitX && staged.Slot == 0, "staged snapshot isolated from live changes");

        var doc = new NorseBerserkerSaveDocument
        {
            Campaigns =
            {
                staged,
                new()
                {
                    Guid = "19abf8ddd50c42c38148fff9346ecbba", Slot = 2, BiomeIndex = 6,
                    CabinLand = 3, HasCabinX = true, CabinX = 32f, Position = Stolen, HermitLand = 4
                }
            }
        };
        string raw = NorseBerserkerSaveCodec.Serialize(doc);
        Check(NorseBerserkerSaveCodec.TryParse(raw, out var loaded) && loaded.Version == 2 && loaded.Campaigns.Count == 2,
            "two campaign slots round-trip in v2 by default");
        Check(NorseBerserkerSaveCodec.Serialize(loaded) == raw, "all stored fields round-trip");
        Check(loaded.Campaigns[1].Slot == 2 && loaded.Campaigns[1].BiomeIndex == 6, "sparse slots preserve their biome and index");
        doc.Version = 1;
        string legacy = NorseBerserkerSaveCodec.Serialize(doc);
        Check(NorseBerserkerSaveCodec.TryParse(legacy, out var prior) && prior.Version == 1 && prior.Campaigns.Count == 2
            && NorseBerserkerSaveCodec.Serialize(prior) == legacy, "v1 documents are still readable");
        string empty = NorseBerserkerSaveCodec.Serialize(new NorseBerserkerSaveDocument());
        Check(NorseBerserkerSaveCodec.TryParse(empty, out var blank) && blank.Campaigns.Count == 0, "explicit empty versioned document");

        string pendingRelocation = raw.Replace("\"HasCabinX\":true", "\"HasCabinX\":false");
        Check(NorseBerserkerSaveCodec.TryParse(pendingRelocation, out var pendingDoc)
            && pendingDoc.Campaigns[0].CabinLand == 1 && !pendingDoc.Campaigns[0].HasCabinX,
            "v2 preserves non-Greece CabinLand while cabin X is pending relocation");

        foreach (string bad in new[]
        {
            null, "", "null", "[]", "{", "{}", "{\"Version\":1}", "{\"Campaigns\":[]}",
            "{\"Version\":0,\"Campaigns\":[]}", "{\"Version\":3,\"Campaigns\":[]}", "{\"Version\":1,\"Campaigns\":null}",
            "{\"Version\":1,\"Campaigns\":[null]}", "{\"Version\":1,\"Campaigns\":[{\"Position\":5}]}",
            "{\"Version\":1,\"Version\":1,\"Campaigns\":[]}", raw.Replace("\"Position\":2", "\"Position\":9"),
            raw.Replace("\"Position\":2", "\"Position\":-1"), raw.Replace("\"Position\":2", "\"Position\":\"Roaming\""),
            raw.Replace("\"Slot\":2", "\"Slot\":0"), raw.Replace("\"Slot\":2", "\"Slot\":-1"),
            raw.Replace("19abf8ddd50c42c38148fff9346ecbba", staged.Guid),
            raw.Replace("\"CabinLand\":1", "\"CabinLand\":-1"),
            raw.Replace("\"CabinX\":81.25", "\"CabinX\":1000000"),
            raw.Replace("\"HermitX\":-25.75", "\"HermitX\":-1000000")
        })
            Check(!NorseBerserkerSaveCodec.TryParse(bad, out var rejected) && rejected == null, $"invalid stored data: {bad}");
    }

    private static float Clearance(float x, PlacementObstacle obstacle) => Math.Max(obstacle.MinX - x, x - obstacle.MaxX);

    private static void VerifyPlacement()
    {
        Check(!NorseBerserkerCabinPlacementPlanner.IsBuiltWallForExtent(1, true, false, "wAlL0_greece"),
            "Wall0 mound cannot contribute even when its fields look built");
        Check(!NorseBerserkerCabinPlacementPlanner.IsBuiltWallForExtent(0, true, false, "Wall1"), "level zero is unbuilt");
        Check(!NorseBerserkerCabinPlacementPlanner.IsBuiltWallForExtent(3, false, false, "Wall3"), "broken wall is excluded");
        Check(!NorseBerserkerCabinPlacementPlanner.IsBuiltWallForExtent(3, true, true, "Wall3"), "destruction handled wall is excluded");
        for (int level = 1; level <= 5; level++)
            Check(NorseBerserkerCabinPlacementPlanner.IsBuiltWallForExtent(level, true, false, $"Wall{level}"), $"intact Wall{level} counts");
        Check(NorseBerserkerCabinPlacementPlanner.IsBuiltWallForExtent(2, true, false, null), "wall with missing name uses state");
        Check(IsValidCabinX(0f, -10f, 10f), "valid cabin position on the island");
        Check(IsValidCabinX(-9f, -10f, 10f) && IsValidCabinX(9f, -10f, 10f), "both one-unit ground margins are inclusive");
        Check(!IsValidCabinX(-9.5f, -10f, 10f) && !IsValidCabinX(9.5f, -10f, 10f), "cabin cannot cross either ground margin");
        Check(!IsValidCabinX(11f, -10f, 10f), "cabin outside the island is invalid");
        Check(!IsValidCabinX(float.NaN, -10f, 10f) && !IsValidCabinX(0f, float.NaN, 10f)
            && !IsValidCabinX(0f, -10f, float.PositiveInfinity), "cabin position and both bounds must be finite");
        Check(!IsValidCabinX(0f, -1f, 1f) && !IsValidCabinX(0f, -0.5f, 0.5f), "ground must be wider than two units");

        var forestObstacles = new[]
        {
            new PlacementObstacle(-147, -139), new PlacementObstacle(-62, -58),
            new PlacementObstacle(-37, -32), new PlacementObstacle(-4, 4), new PlacementObstacle(34, 38),
            new PlacementObstacle(76, 87), new PlacementObstacle(138, 145)
        };
        var forest = new CabinPlacementInput(0, -155, 155, -41, 42, true, -60, forestObstacles,
            new[] { -100f, -82f, 56f, 104f, 120f }, 16);
        Check(NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(forest, out float first), "find a clear forest cabin");
        Check(first > 46f && first <= 147f, "outside right wall, opposite native cabin, within inland margin");
        Check(Array.Exists(new[] { 56f, 104f, 120f }, tree => Math.Abs(tree - first) <= 16f), "near a real outer tree");
        foreach (var obstacle in forestObstacles)
            Check(Clearance(first, obstacle) > 6.5f, "forest cabin clears complete obstacle interval");
        for (int i = 0; i < 5; i++)
            Check(NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(forest, out float repeated) && repeated == first, "no placement drift");

        var clearedObstacles = new[]
        {
            new PlacementObstacle(-44, -39), new PlacementObstacle(-31, -23), new PlacementObstacle(-4, 4),
            new PlacementObstacle(7, 10), new PlacementObstacle(40, 44)
        };
        var cleared = new CabinPlacementInput(0, -45, 45, -38, 38, true, -28, clearedObstacles, Array.Empty<float>(), 7);
        Check(NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(cleared, out float fallback), "late-game fallback finds an inner stretch");
        Check(fallback == 25f, "fallback uses widest clearance in safe inner stretch");
        foreach (var obstacle in clearedObstacles)
            Check(Clearance(fallback, obstacle) > 5.5f, "fallback clears complete obstacle interval");

        var packed = new CabinPlacementInput(0, -50, 50, -34, 34, false, 0,
            new[] { new PlacementObstacle(-50, -5), new PlacementObstacle(5, 50) }, Array.Empty<float>(), 9);
        Check(!NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(packed, out _), "packed island refuses any cabin");
        var invalid = new CabinPlacementInput(0, float.NaN, 30, 0, 0, false, 0, Array.Empty<PlacementObstacle>(), null, 0);
        Check(!NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(invalid, out _), "invalid island geometry fails closed");
        VerifyPortalPlacement();
    }

    private static void VerifyPortalPlacement()
    {
        var obstacles = new List<PlacementObstacle>
        {
            new(-640f, -638f), new(-604f, -600f), new(-23f, -17f), new(17f, 23f), new(630f, 640f)
        };
        var trees = new List<float>();
        for (int x = -600; x <= 625; x += 25)
        {
            obstacles.Add(new PlacementObstacle(x - 2.5f, x + 2.5f));
            trees.Add(x - 12f);
        }
        trees.Add(-621f);
        var portals = new[] { -200f, -400f, -631.5f, 200f, 400f, 620f, float.NaN, float.PositiveInfinity };
        var large = new CabinPlacementInput(0f, -640f, 640f, -20f, 20f, true, 80f, obstacles, trees, 0, portals);
        Check(obstacles.TrueForAll(obstacle => Clearance(-621f, obstacle) >= 17f), "cliff candidate has 17 units of mound clearance");
        Check(NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(large, out float chosen), "large island has room for a cabin");
        float wallDistance = Math.Abs(chosen) - 20f;
        Check(wallDistance >= 25f && wallDistance <= 90f && chosen != -621f, "the near-wall band beats far-edge clearance");
        Check(chosen >= -631.5f && chosen <= 620f, "the cabin stays inland of the outermost portal on either side");
        Check(obstacles.TrueForAll(obstacle => Clearance(chosen, obstacle) > 6.5f)
            && trees.Exists(tree => Math.Abs(tree - chosen) <= 16f), "near-wall cabin clears obstacles and sits near trees");

        var portalFirst = new CabinPlacementInput(0, -110, 110, -20, 20, true, -50,
            null, new[] { 65f }, 0, new[] { 40f });
        Check(NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(portalFirst, out float inland) && inland < 0f,
            "staying inside the outermost portal outranks a preferred forest on the other side");

        var beforePortal = new CabinPlacementInput(0, -110, 110, -20, 20, true, -50,
            null, new[] { -60f, 70f }, 0, new[] { 40f, 100f });
        Check(NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(beforePortal, out float before) && before < 0f,
            "at equal forest and band scores, avoiding the nearest portal outranks the opposite side");
    }

    private static void VerifyMountAreaPlacement()
    {
        foreach (string path in new[] { "Prefabs/Environment/MountAreas/Temple",
            "Prefabs/Environment/MountAreas/Greece/Steed_Pegasus_Statue_Greece", "mountareas/Mansion",
            @"Prefabs\Environment\MOUNTAREAS\Santa House" })
            Check(IsMountAreaLandmarkPath(path), $"mount landmark path {path}");
        foreach (string path in new[] { null, "", "Prefabs/Environment/Grass", "Prefabs/Trees/Tree",
            "Prefabs/Environment/Bush", "Prefabs/Buildings/Wall", "Prefabs/Environment/MountAreas" })
            Check(!IsMountAreaLandmarkPath(path), $"non-landmark path {path}");

        var temple = BuildMountAreaObstacle(-125.5f, true, -133.5f, -117.5f);
        Check(temple.MinX == -133.5f && temple.MaxX == -117.5f, "Temple retains its measured 16-unit width");
        var wide = BuildMountAreaObstacle(10f, true, -90f, 110f);
        Check(wide.MinX == -2f && wide.MaxX == 22f, "landmark measurements are capped at 12 units per side");
        var narrow = BuildMountAreaObstacle(10f, true, 15f, 16f);
        Check(narrow.MinX <= 6f && narrow.MaxX >= 16f, "narrow measurement retains its extent and the default buffer");
        var zero = BuildMountAreaObstacle(10f, true, 10f, 10f);
        var missing = BuildMountAreaObstacle(10f, false, float.NaN, float.NaN);
        Check(zero.MinX == 6f && zero.MaxX == 14f && missing.MinX == zero.MinX && missing.MaxX == zero.MaxX,
            "zero-width and missing landmarks use the default buffer");
        var invalid = BuildMountAreaObstacle(float.NaN, true, -1f, 1f);
        Check(float.IsNaN(invalid.MinX) && float.IsNaN(invalid.MaxX), "invalid landmark center produces an invalid obstacle");

        CabinPlacementInput MakeInput(PlacementObstacle[] obstacles)
            => new(0f, -160f, 160f, -45f, 45f, false, 0f, obstacles, new[] { -111f }, 12);
        Check(TrySelectCabinX(MakeInput(Array.Empty<PlacementObstacle>()), out float oldChoice) && oldChoice == -127f,
            "without the Temple envelope the forest planner reproduces the old overlapping position");
        var input = MakeInput(new[] { temple });
        Check(TrySelectCabinX(input, out float chosen) && chosen != -127f && HasSavedCabinClearance(input, chosen),
            "forest selection avoids the Temple and its cabin clearance");
        Check(!HasSavedCabinClearance(input, -127f) && !HasSavedCabinClearance(input, -115f)
            && HasSavedCabinClearance(input, -114.5f), "saved cabin checks the full three-unit half footprint");
        Check(!HasSavedCabinClearance(input, float.PositiveInfinity) && !HasSavedCabinClearance(input, 160f),
            "saved cabin rejects non-finite and out-of-bounds positions");

        foreach (var position in new[] { Roaming, Passenger })
        {
            var record = new NorseBerserkerCampaignRecord
            {
                CabinLand = 13, CabinX = -127f, HasCabinX = true, Position = position,
                HermitLand = 13, HasHermitX = true, HermitX = 0f, PreferredPlayer = 1, LastReign = 7
            };
            var before = record.Clone();
            Check(!HasSavedCabinClearance(input, record.CabinX)
                && TryRelocateCabin(input, record, 13, out float relocated) && relocated == chosen,
                $"Temple overlap relocates an unlocked {position} cabin");
            Check(record.CabinLand == before.CabinLand && record.Position == before.Position
                && record.HermitLand == before.HermitLand && record.HasHermitX == before.HasHermitX
                && record.HermitX == before.HermitX && record.PreferredPlayer == before.PreferredPlayer
                && record.LastReign == before.LastReign, $"relocation preserves the {position} save state");
            Check(record.HasCabinX && record.CabinX == chosen && HasSavedCabinClearance(input, record.CabinX),
                "the next load accepts the relocated coordinate unchanged");
            Check(TryRelocateCabin(input, record, 11, out _) && record.CabinX == chosen && record.HasCabinX,
                "selecting a site on a different land leaves the saved coordinate unchanged");
        }

        var packed = new CabinPlacementInput(0f, -160f, 160f, -45f, 45f, false, 0f,
            new[] { new PlacementObstacle(-160f, 160f) }, Array.Empty<float>(), 13);
        var blocked = new NorseBerserkerCampaignRecord { CabinLand = 13, HasCabinX = true, CabinX = -127f };
        Check(!TryRelocateCabin(packed, blocked, 13, out _) && blocked.HasCabinX && blocked.CabinX == -127f,
            "failed relocation preserves the existing cabin position for fallback");
    }

    private static void VerifyProductionContracts()
    {
        string root = FindSourceDirectory();
        string Read(string file) => File.ReadAllText(Path.Combine(root, file));

        string legacy = Read("PatchRoles_Berserker.cs").Trim();
        Check(legacy.StartsWith("#if ANDROID\n", StringComparison.Ordinal) && legacy.EndsWith("#endif", StringComparison.Ordinal)
            && legacy.Contains("class BerserkerPromotionSequence_Patch", StringComparison.Ordinal),
            "legacy promotion is compiled only on Android");

        string castle = Read("PatchRoles_Castle.cs");
        Check(castle.Contains("BerserkerLeaderToolSyncId = 30150") && castle.Contains("or BerserkerLeaderToolSyncId")
            && castle.Contains("internal static Pool EnsureBerserkerLeaderToolPool")
            && castle.Contains("RegisterSyncedPool(pm, prefab, prefab.name, BerserkerLeaderToolSyncId, pool)"),
            "leader tool owns reserved sync ID through normal pool registration");

        string runtime = Read("PatchRoles_NorseBerserkerHermit.cs");
        Check(!Regex.IsMatch(runtime, @"\.SetHermitStatus\s*\(|\.hermitStatuses(?:\[[^\]]*\])?\s*=(?!=)"),
            "runtime never writes a native Knight status directly");
        Check(runtime.Contains("typeof(BiomeAnimationSwapper), \"OnEnable\"")
            && runtime.Contains("swapper.enabled = false"), "guards the Norse animator across enable");
        Check(runtime.Contains("typeof(Cabin), \"OnEnable\"") && runtime.Contains("typeof(Cabin), \"OnDisable\"")
            && runtime.Contains("NativeCabin = kingdom.cabin") && runtime.Contains("Kingdom.cabin = __state.NativeCabin"),
            "both cabin lifecycle paths preserve the native cabin");
        Check(runtime.Contains("typeof(Hermit), \"GetNetworkIDFromTag\"") && runtime.Contains("__result = entry.NetId"),
            "tracked Hermit uses its own network ID");
        Check(runtime.Contains("typeof(PoolManager), \"InitPools\"") && runtime.Contains("\"ToolBerserkerLeader\"")
            && runtime.Contains("typeof(Holder), nameof(Holder.InitializeTagCharacterPairs)")
            && runtime.Contains("EnsureBerserkerLeaderToolPool(LeaderToolPrefab)"), "pool rebuild restores native leader tool");
        Check(runtime.Contains("TryCast<PayableTree>()") && runtime.Contains("TryCast<PayableBush>()"),
            "forest trees and bushes do not block forest cabin placement");
        Check(runtime.Contains("var loot = enemy != null ? enemy.loot : null;")
            && runtime.Contains("StatusRedirectScope.IsScoped || __1 != Hermit.HermitPosition.Stolen"),
            "Greed scoped to its exact captive bypasses fallback attribution even for the native Knight");
        Check(Regex.IsMatch(runtime, @"class BoatDeparturePatch\s*\{\s*private static void Postfix\(Boat __instance\)"),
            "boat departure reads passengers after SailAway registers them");
        Check(runtime.Contains("!NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth")
            && runtime.Contains("loaded != null && loaded.currentChallenge == 0"),
            "the world gate requires an authoritative offline campaign");
        Check(runtime.Contains("NorseBerserkerHermitLogic.IsValidCabinX(record.CabinX, groundMin, groundMax)"),
            "saved cabin positions are validated against the current island");
        Check(!runtime.Contains("new Vector3(x, 0f, 0f)") && runtime.Contains("new Vector3(x, spawnY, spawnZ)")
            && runtime.Contains("ComputeHermitSpawnHeightAndDepth(hasGroundTop, groundTop")
            && runtime.Contains("CabinDoorExitOffsetX * sign"), "Hermit spawn uses ground height and the native door offset");
        Check(runtime.IndexOf("CollectMountAreaLandmarks(layer, seen, obstacles);", StringComparison.Ordinal) >= 0
            && runtime.IndexOf("CollectMountAreaLandmarks(layer, seen, obstacles);", StringComparison.Ordinal)
                < runtime.IndexOf("Collect<SteedSpawn>(layer, seen, obstacles);", StringComparison.Ordinal)
            && runtime.Contains("HasSavedCabinClearance(input, cabinSpawnX)")
            && runtime.Contains("TryRelocateCabin(input, record, land"), "landmark envelopes reach the spawn and load checks");
        Check(!Regex.IsMatch(runtime, @"\?\.(?!LogSource\b)"), "Unity object accesses use explicit null checks");
        Check(runtime.Contains("IsBuiltWallForExtent(") && runtime.Contains("wall.level, wall.isIntact, wall.destructionHandled, wall.gameObject.name")
            && runtime.Contains("Collect<Wall>(layer, seen, obstacles)"), "only built walls set extents, all wall footprints still block placement");
        Check(runtime.Contains("GetComponentsInChildren<Portal>()")
            && runtime.Contains("obstacles, trees, land + seedOffset, portals)")
            && runtime.Contains("out chosenX, null, 0);") && runtime.Contains("obstacles.AddRange(extraObstacles)"),
            "the shared scene placer supplies portal positions");
        Check(runtime.Contains("reign.landData.Pointer == currentReign.landData.Pointer")
            && runtime.Contains("reign.hermitStatuses.Pointer == currentReign.hermitStatuses.Pointer")
            && !runtime.Contains("reign.Pointer") && !runtime.Contains("currentReign.Pointer"),
            "current reign uses stable reference fields rather than the IL2CPP value-type wrapper");
        Check(runtime.Contains("data/campaigndata_norselands") && runtime.Contains("host._mapIcons"),
            "Berserker source uses the Norse catalog, including dynamic hosts");
        string repaint = Regex.Match(runtime, @"private static void RepaintNorseBerserkerMapIcon\b[\s\S]*?\n    }").Value;
        Check(repaint.Contains("TryReadCurrentCampaignPosition") && repaint.Contains("icon.icon.sprite = target")
            && !repaint.Contains("HermitType.Knight") && !repaint.Contains(".UpdateIcon("),
            "Berserker repaint only reads the mod record and paints its own sprite");

        string persistence = Read("NorseBerserkerHermitPersistence.cs");
        Check(persistence.Contains("\"KEM_NorseBerserkerHermit_v1\"")
            && !persistence.Contains(".hermitStatuses"), "persistence uses only the mod prefs key");
        Check(persistence.Contains("!scope.MarkerSeen || !scope.Returned")
            && persistence.Contains("binding.Staged = binding.Live.Clone()")
            && persistence.Contains("var record = binding.Staged;"), "only confirmed island captures advance staged state");
        Check(persistence.Contains("nameof(CampaignSaveData.SetCurrentBiome)")
            && persistence.Contains("binding.Live.BiomeIndex = binding.Staged.BiomeIndex = __instance.biomeIndex;")
            && persistence.Contains("binding.Live.BiomeIndex = biomeIndex;")
            && persistence.Contains("binding.Live.BiomeIndex = biome;")
            && persistence.Contains("binding.Staged.BiomeIndex = biome;"),
            "campaign biome changes update the live and staged save bindings");
        Check(persistence.Contains("loadedVersion = document.Version;")
            && persistence.Contains("CreateBinding(campaign, slot, record, loadedVersion)")
            && persistence.Contains("ApplyLegacyV1Migration(record, loadedVersion, BiomeHolder.GreeceBiomeIndex)")
            && persistence.Contains("Staged = record.Clone()"), "all loaded slots migrate before the staged snapshot");
        string readPosition = Regex.Match(persistence, @"internal static bool TryReadCurrentCampaignPosition\b[\s\S]*?\n    }").Value;
        Check(readPosition.Contains("position = binding.Live.Position;") && readPosition.Contains("refreshRecordMetadata: false")
            && !readPosition.Contains(".BiomeIndex") && readPosition.Contains("NetworkBigBoss.IsOnline")
            && readPosition.Contains("!NetworkBigBoss.HasWorldAuth"), "map read cannot refresh campaign record metadata");

        string quota = Read("PatchWorld_GreeceHermitQuota.cs");
        Check(quota.Contains("[HarmonyPatch(typeof(LevelLayout), nameof(LevelLayout.Generate))]")
            && quota.Contains("var campaign = __instance.perCampaignSharedBlocks;")
            && quota.Contains("var island = __instance.perIslandSharedBlocks;")
            && quota.Contains("campaign[LevelBlockGroup.Hermits] =") && quota.Contains("island[LevelBlockGroup.Hermits] =")
            && !quota.Contains("GetPerCampaignSharedBlocks") && !quota.Contains("GetPerIslandSharedBlocks")
            && !quota.Contains("MethodType.Constructor")
            && quota.Contains("new SharedBlockCampaignData") && quota.Contains("Count = 1")
            && quota.Contains("new Il2CppStructArray<SharedBlockSelectionRule>(0)")
            && quota.Contains("new IntRange(1, 1)") && quota.Contains("new IntRange(0, 0)"),
            "quota rewrites the layout dictionaries in place before Generate with fresh entries and empty rules");
        Check(!quota.Contains("ScriptableObject") && !Regex.IsMatch(quota, @"\.SelectionRules\s*=(?!=)")
            && !Regex.IsMatch(quota, @"\.sharedBlocksConfigs\s*=(?!=)") && !Regex.IsMatch(quota, @"\?\."),
            "quota leaves shared assets untouched and uses explicit IL2CPP null checks");
        Check(quota.Contains("save.visitedIslands") && quota.Contains("save._islands") && quota.Contains("!island.isNew")
            && quota.Contains("save.sharedBlockUsedCountList") && quota.Contains("save._sharedBlockUsedCountDict")
            && quota.Contains("data.hermit") && !quota.Contains("save.CurrentIsland") && !quota.Contains("hermitStatuses"),
            "original-island generation evidence excludes live or previously rescued hermits");

        string cabins = Read("PatchRoles_GreeceFireHermitCabin.cs").Trim();
        Check(!cabins.Contains("#if !ANDROID", StringComparison.Ordinal) && !cabins.Contains("Hermit.HermitType.Fire")
            && !cabins.Contains("Hermit House Fire_greece"), "all Greek fallback cabin types use the shared PC/Android runtime");
        Check(cabins.Contains("spec.CabinPrefabName") && cabins.Contains("Resources.LoadAll<Cabin>(Buildings)")
            && cabins.Contains("NorseBerserkerHermitRuntime.TrySelectForestCabinX")
            && cabins.Contains("new PlacementObstacle(x - 8f, x + 8f)") && cabins.Contains("seedOffset: i"),
            "Greek cabins use each exact prefab and stagger the shared placer");
        Check(cabins.Contains("[HarmonyPrepare]") && cabins.Contains("private static bool Prepare()")
            && cabins.Contains("MapMountIcons.CollectLand11HermitTypeIds = CollectLand11HermitTypeIds;")
            && cabins.Contains("NorseBerserkerHermitRuntime.WireMapIcons()"), "both silhouettes are wired when Harmony starts");
        Check(cabins.Contains("GetHermitStatus(managed.HermitType)") && !cabins.Contains("SetHermitStatus")
            && !cabins.Contains("Instantiate<Hermit>") && !cabins.Contains("SpawnNearP1")
            && cabins.Contains("SetCostToPostLoss()"), "cabins use native save, spawning and post-loss pricing");
        Check(cabins.Contains("persistent.persistObject = false") && cabins.Contains("persistent.persistInactive = false")
            && cabins.Contains("persistent._persistInstance = false"), "only the cabin hierarchy suppresses native persistence");
        Check(cabins.Contains("if (!GreeceFireHermitCabinPolicy.CanPayCabin(position, false))")
            && cabins.Contains("var hermits = scene.Kingdom.hermits;")
            && cabins.Contains("HasPassenger(scene.Kingdom.playerOne, hermitType)")
            && cabins.Contains("HasPassenger(scene.Kingdom.playerTwo, hermitType)")
            && cabins.Contains("NorseBerserkerHermitRegistry.IsBerserkerHermit(hermit)")
            && cabins.Contains("NorseBerserkerHermitRegistry.IsBerserkerHermit(passenger)")
            && cabins.Contains("GreeceFireHermitCabinPolicy.IsMatchingNativeLiveHermit")
            && !cabins.Contains("GetComponentsInChildren<Hermit>"), "payment checks each cabin's type without hierarchy scans and excludes Norse Berserker Hermit");
        Check(!Regex.IsMatch(cabins, @"\?\.(?!LogSource\b)"), "cabins use explicit Unity null checks");

        string map = Read("MapMountIcons.cs");
        Check(!map.Contains("FireHermitTypeId") && map.Contains("CollectLand11HermitTypeIds(Land11HermitScratch)")
            && map.Contains("MapIconSources.Resolve(land, TypeHermit, typeId)")
            && map.Contains("NorseBerserkerHermitIconTypeId = 1004"), "map resolves dynamic native hermits and keeps the custom icon separate");
        Check(map.Contains("AppendExtensionHermitRequests(land, landIndex, requests, sources);")
            && map.Contains("AppendExtensionHermitRequests(pager.Land, pager.PhysicalLand, requests, sources);")
            && map.Contains("view.IconCustomTypes = oldCustomTypes;"), "initial and paged builds preserve custom repaint identity");
    }

    private static string FindSourceDirectory()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory != null; directory = directory.Parent)
            {
                string source = Path.Combine(directory.FullName, "il2cpp");
                if (File.Exists(Path.Combine(source, "PatchRoles_NorseBerserkerHermit.cs"))) return source;
            }
        }
        throw new DirectoryNotFoundException("Run the source contract tests from the ohmymods repository.");
    }
}
