using System;
using System.IO;
using System.Text.RegularExpressions;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.NorseBerserkerHermitLogic;
using static KingdomEnhancedMod.NorseBerserkerHermitPosition;

internal static class Program
{
    private static int _assertions;

    private static void Main()
    {
        VerifyBiomes();
        VerifyTransitions();
        VerifyReigns();
        VerifyNestedRedirect();
        VerifyCodec();
        VerifyPlacement();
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
        Check(NorseBerserkerSaveCodec.TryParse(raw, out var loaded) && loaded.Version == 1 && loaded.Campaigns.Count == 2,
            "two campaign slots round-trip");
        Check(NorseBerserkerSaveCodec.Serialize(loaded) == raw, "all stored fields round-trip");
        Check(loaded.Campaigns[1].Slot == 2 && loaded.Campaigns[1].BiomeIndex == 6, "sparse slots preserve their biome and index");
        string empty = NorseBerserkerSaveCodec.Serialize(new NorseBerserkerSaveDocument());
        Check(NorseBerserkerSaveCodec.TryParse(empty, out var blank) && blank.Campaigns.Count == 0, "explicit empty versioned document");

        foreach (string bad in new[]
        {
            null, "", "null", "[]", "{", "{}", "{\"Version\":1}", "{\"Campaigns\":[]}",
            "{\"Version\":2,\"Campaigns\":[]}", "{\"Version\":1,\"Campaigns\":null}",
            "{\"Version\":1,\"Campaigns\":[null]}", "{\"Version\":1,\"Campaigns\":[{\"Position\":5}]}",
            "{\"Version\":1,\"Version\":1,\"Campaigns\":[]}", raw.Replace("\"Position\":2", "\"Position\":9"),
            raw.Replace("\"Position\":2", "\"Position\":-1"), raw.Replace("\"Position\":2", "\"Position\":\"Roaming\""),
            raw.Replace("\"Slot\":2", "\"Slot\":0"), raw.Replace("\"Slot\":2", "\"Slot\":-1"),
            raw.Replace("19abf8ddd50c42c38148fff9346ecbba", staged.Guid),
            raw.Replace("\"HasCabinX\":true", "\"HasCabinX\":false"),
            raw.Replace("\"CabinX\":81.25", "\"CabinX\":1000000"),
            raw.Replace("\"HermitX\":-25.75", "\"HermitX\":-1000000")
        })
            Check(!NorseBerserkerSaveCodec.TryParse(bad, out var rejected) && rejected == null, $"invalid stored data: {bad}");
    }

    private static float Clearance(float x, PlacementObstacle obstacle) => Math.Max(obstacle.MinX - x, x - obstacle.MaxX);

    private static void VerifyPlacement()
    {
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
        Check(!Regex.IsMatch(runtime, @"\.SetHermitStatus\s*\(") && !runtime.Contains(".hermitStatuses"),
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
        Check(!Regex.IsMatch(runtime, @"\?\.(?!LogSource\b)"), "Unity object accesses use explicit null checks");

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
