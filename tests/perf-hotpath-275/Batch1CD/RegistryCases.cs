using KingdomEnhancedMod;
using UnityEngine;

namespace PerfHotpath;

public static class RegistryCases
{
    public static void Run()
    {
        var kingdom = new Kingdom();
        Managers.Inst = new Managers { world = new World { Pointer = 100 }, kingdom = kingdom };
        WorldEntityRegistry.Install();
        VerifyKnights(kingdom);
        VerifyBankers();
        VerifyArchers(kingdom);
        VerifyWalls(kingdom);
        VerifyMarkersAndSerpents(kingdom);
        VerifyArrows();

        Managers.Inst.world = new World { Pointer = 101 };
        Managers.Inst.kingdom = new Kingdom();
        UnitScanCache.InvalidateAll();
        Queries<Knight>.Matches = Array.Empty<Knight>();
        Queries<Archer>.Matches = Array.Empty<Archer>();
        Queries<Wall>.Matches = Array.Empty<Wall>();
        Check.Equal(0, UnitScanCache.GetKnights().Length, "knights from previous world cleared");
        Check.Equal(0, UnitScanCache.GetArchers().Length, "archers from previous world cleared");
        Check.Equal(0, HeroArcherWallPierce.ActiveWallsProvider().Length, "walls from previous world cleared");
        Check.Equal(2, Queries<Knight>.Reads, "knight cold seed repeated only after world change");
        Check.Equal(3, Queries<Archer>.Reads, "archers re-seeded on world change after one exceptional fallback");
        Check.Equal(2, Queries<Wall>.Reads, "wall cold seed repeated after world change");
        PatchEconomy_Banker.ActiveBankersProvider();
        Check.Equal(2, Queries<Banker>.Reads, "bankers re-seeded after world change");
        VerifyWorldTeardownAndDormantKnight();
        Managers.Inst = null;
        VerifyFallbacks();
    }

    private static void VerifyWorldTeardownAndDormantKnight()
    {
        // World teardown clears stale entries (knights/serpents) and invalidates positive scope cache even without snapshot demand.
        int frame = 1;
        OptionalQoLScope.FrameTokenProvider = () => frame;
        BiomeHolder.Inst = new BiomeHolder { Index = 0 };
        var oldSerpent = Entity<WorldEatingSerpent>(90, 90);
        PatchWorld_SerpentLeash.OnSerpentEnabled(oldSerpent);
        Check.Equal(true, OptionalQoLScope.IsActive, "warm scope before teardown");
        BiomeHolder.Inst.Index = -1;
        WallEngineersPatches.OnKingdomDisabled();
        Check.Equal(false, OptionalQoLScope.IsActive, "world teardown invalidates positive scope cache immediately");
        OptionalQoLScope.FrameTokenProvider = null;

        var nextWorld = new World { Pointer = 200 };
        var nextKingdom = new Kingdom();
        var dormantNew = Entity<Knight>(91, -99);
        dormantNew.enabled = false;
        Knight_OnEnable_KnightStyleRederive_Patch.OnKnightEnabled(dormantNew);
        dormantNew.gameObject.activeInHierarchy = false;
        var activeNew = Entity<Knight>(92, 50);
        Queries<Knight>.Matches = new[] { activeNew };
        Managers.Inst.world = nextWorld;
        Managers.Inst.kingdom = nextKingdom;
        UnitScanCache.InvalidateAll();
        Check.Equal(0, UnitScanCache.GetSerpents().Length, "teardown cleared stale serpent without prior snapshot");
        Order(UnitScanCache.GetKnights(), 50);
        dormantNew.gameObject.activeInHierarchy = true;
        UnitScanCache.InvalidateKnights();
        Order(UnitScanCache.GetKnights(), -99, 50);
        Check.Equal(3, Queries<Knight>.Reads, "new-world dormant client knight survives cold seed and reactivates without rescan");
    }

    private static void VerifyFallbacks()
    {
        Queries<Knight>.Matches = new[] { Entity<Knight>(201, 1) };
        Queries<Banker>.Matches = new[] { Entity<Banker>(202, 2) };
        Queries<Wall>.Matches = new[] { Entity<Wall>(203, 3) };
        Queries<Archer>.Matches = new[] { Entity<Archer>(204, 4), Entity<Archer>(205, -5) };
        UnitScanCache.InvalidateAll();
        Order(UnitScanCache.GetKnights(), 1);
        Order(PatchEconomy_Banker.ActiveBankersProvider(), 2);
        Order(HeroArcherWallPierce.ActiveWallsProvider(), 3);
        Order(UnitScanCache.GetArchers(), -5, 4);
        UnitScanCache.ArchersProvider = null;
        UnitScanCache.InvalidateArchers();
        Order(UnitScanCache.GetArchers(), -5, 4);
    }

    private static T Entity<T>(int ptr, int id, bool active = true) where T : Component, new() => new()
    {
        Pointer = ptr, Id = id, gameObject = new GameObject { Pointer = ptr + 10000, Id = id + 10000, activeInHierarchy = active }
    };

    private static void Order<T>(T[] entities, params int[] expected) where T : Component
        => Check.Equal(string.Join(",", expected), string.Join(",", entities.Select(entity => entity.Id)), typeof(T).Name + " snapshot");

    private static void VerifyKnights(Kingdom kingdom)
    {
        var client = Entity<Knight>(1, -18);
        client.enabled = false;
        var outOfRoster = Entity<Knight>(2, 7);
        Queries<Knight>.Matches = new[] { outOfRoster, client };
        Knight_OnEnable_KnightStyleRederive_Patch.OnKnightEnabled(Entity<Knight>(3, 10));
        var observed = Entity<Knight>(4, -3);
        PatchRoles_SamuraiPowerDash.OnKnightObserved(observed);
        PatchRoles_SamuraiPowerDash.OnKnightObserved(observed);
        Check.Equal(0, observed.RootReads, "knight observation uses pointer only");
        kingdom.Knights.AddRange(new[] { client, Entity<Knight>(5, 4), Entity<Knight>(6, 41, false) });
        Order(UnitScanCache.GetKnights(), -18, -3, 4, 7, 10);
        kingdom.Knights.Add(Entity<Knight>(7, -1));
        Order(UnitScanCache.GetKnights(), -18, -3, 4, 7, 10);
        UnitScanCache.InvalidateAll();
        Order(UnitScanCache.GetKnights(), -18, -3, -1, 4, 7, 10);
        kingdom.Knights.Remove(client);
        var root = client.gameObject;
        root.activeInHierarchy = false;
        UnitScanCache.InvalidateKnights();
        Order(UnitScanCache.GetKnights(), -3, -1, 4, 7, 10);
        root.activeInHierarchy = true;
        UnitScanCache.InvalidateKnights();
        Order(UnitScanCache.GetKnights(), -18, -3, -1, 4, 7, 10);
        Check.Equal(1, Queries<Knight>.Reads, "client knight reactivation without hooks does not reseed");
    }

    private static void VerifyBankers()
    {
        var dormant = Entity<Banker>(10, 5, false);
        var seed = Entity<Banker>(11, -7);
        Queries<Banker>.Matches = new[] { seed };
        PatchEconomy_Banker.OnBankerObserved(dormant);
        Order(PatchEconomy_Banker.ActiveBankersProvider(), -7);
        dormant.gameObject.activeInHierarchy = true;
        Order(PatchEconomy_Banker.ActiveBankersProvider(), -7, 5);
        seed.gameObject.activeInHierarchy = false;
        Order(PatchEconomy_Banker.ActiveBankersProvider(), 5);
        seed.gameObject.activeInHierarchy = true;
        Order(PatchEconomy_Banker.ActiveBankersProvider(), -7, 5);
        PatchEconomy_Banker.OnBankerDestroyed(seed);
        var collected = Entity<Banker>(12, 6);
        PatchEconomy_Banker.OnBankerObserved(collected);
        collected.RootCollected = true;
        Order(PatchEconomy_Banker.ActiveBankersProvider(), 5);
        Check.Equal(1, Queries<Banker>.Reads, "no banker rescan for reactivation or destroy");
    }

    private static void VerifyArchers(Kingdom kingdom)
    {
        var observed = Entity<Archer>(20, -20);
        var seeded = Entity<Archer>(21, 9);
        var roster = Entity<Archer>(22, 2);
        var inactive = Entity<Archer>(23, 8, false);
        PatchArcher_Options.OnArcherObserved(observed);
        int reads = observed.RootReads;
        for (int i = 0; i < 80; i++) PatchArcher_Options.OnArcherObserved(observed);
        Check.Equal(reads, observed.RootReads, "tracked Archer.Update makes no root reads");
        Queries<Archer>.Matches = new[] { seeded };
        kingdom.Archers.AddRange(new[] { roster, observed, inactive });
        Order(UnitScanCache.GetArchers(), -20, 2, 9);
        var root = observed.gameObject;
        kingdom.Archers.Remove(observed);
        HeroRecruitment.DespawnPatch.OnImmediatePoolDespawn(root);
        HeroRecruitment.DespawnPatch.OnImmediatePoolDespawn(new GameObject
        {
            Pointer = root.Pointer, Id = root.Id + 1, activeInHierarchy = false
        });
        UnitScanCache.InvalidateArchers();
        Order(UnitScanCache.GetArchers(), -20, 2, 9);
        root.activeInHierarchy = false;
        HeroRecruitment.DespawnPatch.OnImmediatePoolDespawn(root);
        root.activeInHierarchy = true;
        UnitScanCache.InvalidateArchers();
        Order(UnitScanCache.GetArchers(), 2, 9);
        PatchArcher_Options.OnArcherObserved(observed);
        UnitScanCache.InvalidateArchers();
        Order(UnitScanCache.GetArchers(), -20, 2, 9);
        Check.Equal(1, Queries<Archer>.Reads, "warm archer snapshots avoid native scene queries");

        kingdom.Archers.FailCopy = true;
        Queries<Archer>.Matches = new[] { Entity<Archer>(25, 25), Entity<Archer>(26, -26) };
        UnitScanCache.InvalidateArchers();
        Order(UnitScanCache.GetArchers(), -26, 25);
        Check.Equal(2, Queries<Archer>.Reads, "exception uses the 2.4.3 unsorted native fallback");
        kingdom.Archers.FailCopy = false;
    }

    private static void VerifyWalls(Kingdom kingdom)
    {
        var seed = Entity<Wall>(30, 8);
        var native = Entity<Wall>(31, 3);
        Queries<Wall>.Matches = new[] { seed, Entity<Wall>(32, -3, false) };
        kingdom.Walls.AddRange(new[] { seed, native });
        Order(HeroArcherWallPierce.ActiveWallsProvider(), 3, 8);
        kingdom.Walls.Remove(seed);
        WallEngineersPatches.OnWallDisabled(seed);
        Order(HeroArcherWallPierce.ActiveWallsProvider(), 3);
        Check.Equal(1, Queries<Wall>.Reads, "no warm wall queries");
    }

    private static void VerifyMarkersAndSerpents(Kingdom kingdom)
    {
        CrossbowmanLifecycle.Active = new[] { Entity<CrossbowmanMarker>(40, -5) };
        var singleton = Entity<WorldEatingSerpent>(42, 10);
        kingdom.Serpent = singleton;
        PatchWorld_SerpentLeash.OnSerpentEnabled(singleton);
        PatchWorld_SerpentLeash.OnSerpentEnabled(Entity<WorldEatingSerpent>(43, -7));
        PatchWorld_SerpentLeash.OnSerpentEnabled(Entity<WorldEatingSerpent>(44, 0, false));
        Order(UnitScanCache.GetCrossbowmanMarkers(), -5);
        Order(UnitScanCache.GetSerpents(), -7, 10);
        Check.Equal(0, Queries<CrossbowmanMarker>.Reads + Queries<WorldEatingSerpent>.Reads, "registry paths never query markers or serpents");

        var stale = Entity<WorldEatingSerpent>(45, 20);
        PatchWorld_SerpentLeash.OnSerpentEnabled(stale);
        stale.RootCollected = true;
        UnitScanCache.InvalidateSerpents();
        Order(UnitScanCache.GetSerpents(), -7, 10);
        stale.RootCollected = false;
        UnitScanCache.InvalidateSerpents();
        Order(UnitScanCache.GetSerpents(), -7, 10);
        Check.Equal(0, Queries<WorldEatingSerpent>.Reads, "collected wrapper is pruned without a scene query");

        Queries<WorldEatingSerpent>.Matches = new[] { singleton };
        kingdom.SerpentReadFails = true;
        UnitScanCache.InvalidateSerpents();
        Order(UnitScanCache.GetSerpents(), 10);
        kingdom.SerpentReadFails = false;
        UnitScanCache.InvalidateSerpents();
        Order(UnitScanCache.GetSerpents(), -7, 10);
        Check.Equal(1, Queries<WorldEatingSerpent>.Reads, "only singleton read failure falls back to a scene query");
    }

    private static void VerifyArrows()
    {
        var arrow = Entity<Arrow>(50, 50);
        var root = arrow.gameObject;
        PatchArcher_Options.OnArrowEnabled(arrow);
        PatchArcher_Options.OnArrowEnabled(arrow);
        HeroRecruitment.DespawnPatch.OnImmediatePoolDespawn(root);
        HeroRecruitment.DespawnPatch.OnImmediatePoolDespawn(new GameObject
        {
            Pointer = root.Pointer, Id = root.Id + 1, activeInHierarchy = false
        });
        Check.Equal(1, PatchPerformance_NightVolley.ActiveArrowCountProvider(), "arrow survives active or foreign-root despawn");
        root.activeInHierarchy = false;
        HeroRecruitment.DespawnPatch.OnImmediatePoolDespawn(root);
        root.activeInHierarchy = true;
        Check.Equal(0, PatchPerformance_NightVolley.ActiveArrowCountProvider(), "confirmed despawn drops arrow");
        PatchArcher_Options.OnArrowEnabled(arrow);
        root.activeInHierarchy = false;
        Check.Equal(0, PatchPerformance_NightVolley.ActiveArrowCountProvider(), "missed despawn pruned on sample");
        for (int i = 0; i < 2050; i++) PatchArcher_Options.OnArrowEnabled(Entity<Arrow>(1000 + i, i));
        Check.Equal(2048, PatchPerformance_NightVolley.ActiveArrowCountProvider(), "arrow roster bounded");
        Check.Equal(0, Queries<Arrow>.Reads, "arrow sample never queries scene");
    }
}
