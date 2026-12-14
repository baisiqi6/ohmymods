using System;
using System.Collections.Generic;
using System.Linq;
using KingdomEnhancedMod;
using UnityEngine;
using static Harness;
using OriginKind = KingdomEnhancedMod.BankAssistantCoinOriginKind;
using FarmLease = KingdomEnhancedMod.BankAssistantFarmLeasePolicy;

static partial class Program
{
    private static Farmhouse NewFarmhouse(Fixture fixture)
        => Sim.NewActor("Farmhouse", fixture.Layer).AddComponent<Farmhouse>();

    private static Farmland NewFarmland(Fixture fixture, Farmhouse house = null)
    {
        var farmland = Sim.NewActor("Farmland", fixture.Layer).AddComponent<Farmland>();
        farmland.farmhouse = house;
        return farmland;
    }

    private static GameObject FarmDropper(Farmland farmland)
        => Sim.NewActor("Field coin dropper", farmland.transform);

    private static DroppableCurrency DropFarmCoin(Fixture fixture, Farmland farmland, float x)
        => DropFarmCoin(fixture, FarmDropper(farmland), x);

    private static DroppableCurrency DropFarmCoin(Fixture fixture, GameObject dropper, float x)
    {
        var coin = fixture.AddCoin(x, DropType.Wildlife);
        Droppable_CoinOrigin_Mark_Patch.Postfix(coin, dropper);
        return coin;
    }

    private static BankAssistantFarmKey FarmKeyOf(DroppableCurrency coin)
    {
        True(BankAssistantCoinOrigin.TryGetFarmKey(coin, out var farmKey) && farmKey.IsValid,
            "the farm coin has a valid source key");
        return farmKey;
    }

    private static BankAssistantFarmKey FarmRoundKeyOf(int slot)
        => GetField<BankAssistantFarmKey>(Assistant(slot), "FarmRoundKey");

    private static void AssertFarmRound(int slot, BankAssistantFarmKey expectedFarm, DroppableCurrency expectedTarget)
    {
        True(ActiveCollector(slot) && RoundKindOf(slot) == OriginKind.Farm, $"slot {slot} owns a farm round");
        True(FarmRoundKeyOf(slot) == expectedFarm, $"slot {slot} owns the expected farm");
        True(GetField<DroppableCurrency>(Assistant(slot), "Target") == expectedTarget,
            $"slot {slot} has the expected target");
        if (expectedTarget != null)
            True(expectedTarget.friendlyClaimer == GetField<GameObject>(Assistant(slot), "Actor"),
                $"slot {slot} owns the native claim");
    }

    private static void MatureFarmCoins(PoolEnv env)
    {
        ScanTick(env.C);
        ScanTick(env.C, 3.1f);
    }

    private static void TestFarmLeases()
    {
        Test("farm key resolves the farmhouse, orphan field and unknown identities", () =>
        {
            var house = new BankAssistantFarmKey(1, (IntPtr)11);
            var field = new BankAssistantFarmKey(2, (IntPtr)22);
            var unknown = BankAssistantFarmKey.UnknownFarm;
            var none = BankAssistantFarmKey.None;
            True(house == FarmLease.ResolveFarmKey(true, 1, (IntPtr)11, true, 2, (IntPtr)22),
                "the farmhouse wins over the field");
            True(field == FarmLease.ResolveFarmKey(false, 1, (IntPtr)11, true, 2, (IntPtr)22),
                "an absent farmhouse falls back to the field");
            True(field == FarmLease.ResolveFarmKey(true, 0, IntPtr.Zero, true, 2, (IntPtr)22),
                "an all-zero farmhouse falls back to the field");
            True(unknown == FarmLease.ResolveFarmKey(false, 0, IntPtr.Zero, true, 0, IntPtr.Zero),
                "an all-zero field falls back to unknown");
            True(unknown.IsValid && !none.IsValid, "the unknown key can be leased");
            True(house != new BankAssistantFarmKey(1, (IntPtr)22)
                && house != new BankAssistantFarmKey(2, (IntPtr)11), "both identity fields participate in equality");
            True(new BankAssistantFarmKey(1, IntPtr.Zero).IsValid
                && new BankAssistantFarmKey(0, (IntPtr)11).IsValid, "either identity field can provide a key");
        });
        Test("farm policy checks lease ownership and distinguishes continuation from switching", () =>
        {
            var a = new BankAssistantFarmKey(1, (IntPtr)11);
            var b = new BankAssistantFarmKey(2, (IntPtr)22);
            var none = BankAssistantFarmKey.None;
            var kinds = new[] { OriginKind.Farm, OriginKind.KnownPlayer, OriginKind.Farm };
            var keys = new[] { a, b, none };
            True(FarmLease.IsFarmOwnedByOther(a, kinds, keys, 2), "another slot owns A");
            False(FarmLease.IsFarmOwnedByOther(a, kinds, keys, 0), "the slot's own lease is excluded");
            False(FarmLease.IsFarmOwnedByOther(b, kinds, keys, -1), "player rounds do not own farms");
            False(FarmLease.IsFarmOwnedByOther(none, kinds, keys, -1), "an unset farm key leases nothing");

            False(FarmLease.CanClaimFarmCoin(OriginKind.None, none, none, false, false), "the coin needs a valid key");
            True(FarmLease.CanClaimFarmCoin(OriginKind.None, none, a, false, false), "free slot can open an unowned farm");
            False(FarmLease.CanClaimFarmCoin(OriginKind.None, none, a, true, false), "free slot respects another lease");
            True(FarmLease.CanClaimFarmCoin(OriginKind.Farm, none, a, false, false), "legacy unkeyed round can bind");
            False(FarmLease.CanClaimFarmCoin(OriginKind.Farm, none, a, true, false), "legacy round respects a lease");
            True(FarmLease.CanClaimFarmCoin(OriginKind.Farm, a, a, false, false), "normal continuation stays on A");
            False(FarmLease.CanClaimFarmCoin(OriginKind.Farm, a, b, false, false), "ordinary claims cannot cross farms");
            False(FarmLease.CanClaimFarmCoin(OriginKind.Farm, a, a, false, true), "a switch must change farms");
            False(FarmLease.CanClaimFarmCoin(OriginKind.Farm, a, b, true, true), "a switch respects another lease");
            True(FarmLease.CanClaimFarmCoin(OriginKind.Farm, a, b, false, true), "a switch can open an unowned farm");
            False(FarmLease.CanClaimFarmCoin(OriginKind.KnownPlayer, none, a, false, false), "known player stays separate");
            False(FarmLease.CanClaimFarmCoin(OriginKind.UnknownPlayer, none, a, false, true), "unknown player stays separate");
        });
        Test("farm dispatch policy preserves candidate order and deduplicates up to free slots", () =>
        {
            var a = new BankAssistantFarmKey(1, (IntPtr)11);
            var b = new BankAssistantFarmKey(2, (IntPtr)22);
            var c = new BankAssistantFarmKey(3, (IntPtr)33);
            var unknown = BankAssistantFarmKey.UnknownFarm;
            var kinds = new[] { OriginKind.Farm, OriginKind.UnknownPlayer };
            var farms = new[] { a, b };
            var coins = new[] { BankAssistantFarmKey.None, a, c, c, b, unknown, unknown };
            var selected = new List<BankAssistantFarmKey>();
            FarmLease.SelectDispatchFarms(coins, kinds, farms, 2, selected);
            True(selected.SequenceEqual(new[] { c, b }), "owned farms and duplicates are skipped in order");
            FarmLease.SelectDispatchFarms(coins, kinds, farms, 4, selected);
            True(selected.SequenceEqual(new[] { c, b, unknown }), "unknown farm coins share a single valid lease");
            FarmLease.SelectDispatchFarms(coins, kinds, farms, 0, selected);
            Eq(0, selected.Count, "zero slots clears the output");
            FarmLease.SelectDispatchFarms(coins, kinds, farms, -1, selected);
            Eq(0, selected.Count, "negative slots also produce an empty result");
        });
        Test("25 coins from two fields of one farmhouse use one slot and hand off after 20", () =>
        {
            var env = new PoolEnv();
            var house = NewFarmhouse(env.F);
            var fieldA = FarmDropper(NewFarmland(env.F, house));
            var fieldB = FarmDropper(NewFarmland(env.F, house));
            var farm = BankAssistantFarmKey.FromGameObject(house.gameObject);
            var coins = Enumerable.Range(0, 25)
                .Select(i => DropFarmCoin(env.F, i % 2 == 0 ? fieldA : fieldB, 8f)).ToArray();
            True(coins.All(coin => FarmKeyOf(coin) == farm), "both fields record the same farmhouse key");
            MatureFarmCoins(env);
            Eq(1, ActiveCount(), "25 mature coins dispatch one collector");
            AssertFarmRound(0, farm, coins[0]);

            ScanTick(env.C);
            Eq(20, Pool.DespawnCalls, "the first trip stops at 20");
            Eq(120, env.B._stashedCoins, "those 20 coins are credited");
            True(!ActiveCollector(0) && FarmRoundKeyOf(0) == BankAssistantFarmKey.None, "the full slot releases its lease");
            ScanTick(env.C);
            Eq(1, ActiveCount(), "the next scan dispatches only the replacement");
            var nextTarget = GetField<DroppableCurrency>(Assistant(1), "Target");
            True(nextTarget != null, "the replacement claims a remaining coin immediately");
            AssertFarmRound(1, farm, nextTarget);
            ScanTick(env.C);
            Eq(25, Pool.DespawnCalls, "the replacement collects all five remaining coins");
            Eq(125, env.B._stashedCoins, "all 25 coins are credited exactly once");
        });
        Test("a failed farm dispatch does not interrupt the next farm even with one free slot", () =>
        {
            var env = new PoolEnv();
            for (int i = 1; i < env.Slots; i++) SetField(Assistant(i), "TaxReserved", true);
            var failed = DropFarmCoin(env.F, NewFarmland(env.F, NewFarmhouse(env.F)), 6f);
            failed.ClaimResult = false;
            var ready = DropFarmCoin(env.F, NewFarmland(env.F, NewFarmhouse(env.F)), 8f);
            MatureFarmCoins(env);
            Eq(1, failed.ClaimCalls, "the earlier farm was attempted");
            Eq(1, ActiveCount(), "the sole free slot still dispatches the next farm");
            AssertFarmRound(0, FarmKeyOf(ready), ready);
        });
        Test("farm movement sweeps its own coins without diverting or sweeping into an unowned farm",
            () => AssertFarmSweep(peerOwnsNeighbor: false));
        Test("farm movement sweeps its own coins without diverting or sweeping into a peer's farm",
            () => AssertFarmSweep(peerOwnsNeighbor: true));
        Test("borrowing a farm collector for restock releases its farm for the next slot", () => AssertFarmBorrow(false));
        Test("borrowing a farm collector for tax releases its farm for the next slot", () => AssertFarmBorrow(true));

        Test("clearing a farm keeps its lease on failed claims and switches to an unowned farm on success", () =>
        {
            var env = new PoolEnv();
            var first = DropFarmCoin(env.F, NewFarmland(env.F, NewFarmhouse(env.F)), -10f);
            var farmA = FarmKeyOf(first);
            var fieldB = NewFarmland(env.F, NewFarmhouse(env.F));
            var blocked = DropFarmCoin(env.F, fieldB, -11f);
            var next = DropFarmCoin(env.F, fieldB, -11.2f);
            blocked.ClaimResult = next.ClaimResult = false;
            var fieldC = NewFarmland(env.F, NewFarmhouse(env.F));
            var peerTarget = DropFarmCoin(env.F, fieldC, -9f);
            var peerCoin = DropFarmCoin(env.F, fieldC, -9.6f);
            var peerSpare = DropFarmCoin(env.F, fieldC, -9.7f);
            MatureFarmCoins(env);
            AssertFarmRound(0, farmA, first);
            AssertFarmRound(1, FarmKeyOf(peerTarget), peerTarget);
            int failures = blocked.ClaimCalls;

            ScanTick(env.C, 0.57f);
            True(first.pickedUp, "the last coin from A was collected");
            AssertFarmRound(0, farmA, null);
            GapIsFresh(Assistant(0), "a failed switch starts the ordinary gap wait");
            Eq(failures + 1, blocked.ClaimCalls, "the unowned farm was tried before keeping the old lease");
            Eq(0, peerSpare.ClaimCalls, "the closer coin on the owned farm was skipped");

            next.ClaimResult = true;
            True((bool)Invoke("TryChainNextTarget", Assistant(0)), "the next unowned target can be claimed");
            AssertFarmRound(0, FarmKeyOf(next), next);
            Eq(failures + 2, blocked.ClaimCalls, "the nearer failed candidate was tried before the farther one");
            Eq(1, GetField<int>(Assistant(0), "CarriedCoins"), "the switch keeps the same trip");
            Eq(0f, WaitDeadline(Assistant(0)), "the new claim clears the wait");
            True(peerCoin.friendlyClaimer == env.Original[1], "the nearer peer farm remains with its own collector");
            Eq(0, peerSpare.ClaimCalls, "switching never attempts the unclaimed coin on the owned farm");
        });
        Test("an immature observed coin keeps its farm lease until it matures", () =>
        {
            var env = new PoolEnv();
            var field = NewFarmland(env.F, NewFarmhouse(env.F));
            var first = DropFarmCoin(env.F, field, -10f);
            var other = DropFarmCoin(env.F, NewFarmland(env.F, NewFarmhouse(env.F)), -11f);
            other.ClaimResult = false;
            ScanTick(env.C);
            var immature = DropFarmCoin(env.F, field, -10.4f);
            ScanTick(env.C, 3.1f);
            var farm = FarmKeyOf(first);
            AssertFarmRound(0, farm, first);
            True(ObservedContains(immature.gameObject.GetInstanceID()), "the newer coin is already observed");
            int attempts = other.ClaimCalls;

            other.ClaimResult = true;
            ScanTick(env.C, 0.57f);
            True(first.pickedUp, "the first coin is collected");
            False(immature.pickedUp, "the newer coin is still maturing");
            AssertFarmRound(0, farm, null);
            Eq(attempts, other.ClaimCalls, "the collector does not attempt to switch while waiting");
            GapIsFresh(Assistant(0), "the existing gap rules apply");

            ScanTick(env.C, 2.5f);
            True(immature.pickedUp, "the waiting collector picks up its newer coin once mature");
            Eq(2, GetField<int>(Assistant(0), "CarriedCoins"), "the same collector received both coins");
        });
        Test("a farm coin dropped between scans keeps its lease until the same collector picks it up", () =>
        {
            var (env, farm, fresh, other, freshId) = PickUpFirstFarmCoinBetweenScans();

            AssertFarmRound(0, farm, null);
            Eq(0, other.ClaimCalls, "the collector has not attempted to switch farms");
            GapIsFresh(Assistant(0), "the unobserved drop starts the 4.2-second gap wait");

            ScanTick(env.C);
            True(ObservedContains(freshId), "the next scan observes the fresh coin");
            False(fresh.pickedUp, "the fresh coin still has to mature");
            AssertFarmRound(0, farm, null);

            ScanTick(env.C, 3.1f);
            True(fresh.pickedUp, "the fresh coin is collected once mature");
            Eq(2, GetField<int>(Assistant(0), "CarriedCoins"), "slot zero collected both coins from the original farm");
            Eq(102, env.B._stashedCoins, "both farm coins were credited");
            AssertFarmRound(0, FarmKeyOf(other), other);
        });
        var unavailableDrops = new (string Reason, Action<DroppableCurrency> MakeUnavailable)[]
        {
            ("picked up by a player", coin => coin.pickedUp = true),
            ("deactivated", coin => coin.gameObject.SetActive(false)),
            ("cleared of its origin", BankAssistantCoinOrigin.Clear)
        };
        foreach (var (reason, makeUnavailable) in unavailableDrops)
        {
            Test($"an unobserved farm drop {reason} lets the collector switch farms", () =>
            {
                var (env, _, _, other, _) = PickUpFirstFarmCoinBetweenScans(makeUnavailable);
                AssertFarmRound(0, FarmKeyOf(other), other);
                Eq(0f, WaitDeadline(Assistant(0)), "the switch needs no gap wait");
                Eq(101, env.B._stashedCoins, "only the first coin was credited");
            });
        }
        Test("distinct orphan fields each get a lease and all their coins are collected", () =>
        {
            var env = new PoolEnv();
            var fieldA = NewFarmland(env.F);
            var fieldB = NewFarmland(env.F);
            var coinA = DropFarmCoin(env.F, fieldA, 2f);
            var secondA = DropFarmCoin(env.F, fieldA, 2.1f);
            var coinB = DropFarmCoin(env.F, fieldB, 3f);
            var a = BankAssistantFarmKey.FromGameObject(fieldA.gameObject);
            var b = BankAssistantFarmKey.FromGameObject(fieldB.gameObject);
            True(a != b && FarmKeyOf(coinA) == a && FarmKeyOf(secondA) == a && FarmKeyOf(coinB) == b,
                "each orphan field is identified by its own GameObject");
            MatureFarmCoins(env);
            Eq(2, ActiveCount(), "two orphan fields dispatch two collectors");
            AssertFarmRound(0, a, coinA);
            AssertFarmRound(1, b, coinB);
            ScanTick(env.C);
            True(coinA.pickedUp && secondA.pickedUp && coinB.pickedUp, "all orphan field coins are picked up");
            Eq(103, env.B._stashedCoins, "all orphan field coins are credited");
            ScanTick(env.C, 4.3f);
            Eq(0, ActiveCount(), "both gap waits end");
            True(FarmRoundKeyOf(0) == BankAssistantFarmKey.None && FarmRoundKeyOf(1) == BankAssistantFarmKey.None,
                "gap expiry releases both orphan field leases");
        });
        Test("farm origin is cleared and advances generation at each coin life boundary", () =>
        {
            var env = new Env();
            var field = NewFarmland(env.F);
            var dropper = FarmDropper(field);
            var coin = env.F.AddCoin(8f, DropType.Wildlife);
            var boundaries = new (string Name, Action<DroppableCurrency> Clear)[]
            {
                ("Clear", BankAssistantCoinOrigin.Clear),
                ("OnEnable", Droppable_OnEnable_CoinOrigin_Patch.Postfix),
                ("Drop2", Droppable_CoinOrigin_Clear_Patch.Postfix),
                ("ApplyData", Droppable_ApplyData_CoinOrigin_Patch.Postfix)
            };
            foreach (var boundary in boundaries)
            {
                Droppable_CoinOrigin_Mark_Patch.Postfix(coin, dropper);
                True(FarmKeyOf(coin) == BankAssistantFarmKey.FromGameObject(field.gameObject), "farm key before " + boundary.Name);
                long generation = BankAssistantCoinOrigin.GenerationOf(coin);
                boundary.Clear(coin);
                True(BankAssistantCoinOrigin.KindOf(coin, out _, out var key) == OriginKind.None
                    && key == BankAssistantFarmKey.None, boundary.Name + " clears the farm key");
                True(BankAssistantCoinOrigin.GenerationOf(coin) > generation, boundary.Name + " advances the generation");
            }

            var house = NewFarmhouse(env.F);
            field.farmhouse = house;
            Droppable_CoinOrigin_Mark_Patch.Postfix(coin, dropper);
            var original = FarmKeyOf(coin);
            long before = BankAssistantCoinOrigin.GenerationOf(coin);
            UnityEngine.Object.Destroy(house.gameObject);
            Droppable_CoinOrigin_Mark_Patch.Postfix(coin, dropper);
            True(FarmKeyOf(coin) != original && FarmKeyOf(coin) == BankAssistantFarmKey.FromGameObject(field.gameObject),
                "a new drop falls back to its field after the farmhouse is destroyed");
            True(BankAssistantCoinOrigin.GenerationOf(coin) > before, "a new farm life advances generation");

            BankAssistantCoinOrigin.MarkDropFarm(coin);
            True(FarmKeyOf(coin) == BankAssistantFarmKey.UnknownFarm, "legacy farm marking supplies the unknown key");
            BankAssistantCoinOrigin.MarkDropFarm(coin, BankAssistantFarmKey.None);
            True(FarmKeyOf(coin) == BankAssistantFarmKey.UnknownFarm, "invalid keys also use the unknown key");
            BankAssistantCoinOrigin.MarkDropFarm(coin, field.gameObject);
            var player = env.F.AddPlayer(-2f);
            BankAssistantCoinOrigin.MarkKnownPlayer(coin, player);
            BankAssistantCoinOrigin.DemoteKnownToUnknown(coin);
            True(BankAssistantCoinOrigin.KindOf(coin, out _, out var playerFarm) == OriginKind.UnknownPlayer
                && playerFarm == BankAssistantFarmKey.None, "player sources never carry a farm key");
        });
    }

    private static (PoolEnv Env, BankAssistantFarmKey Farm, DroppableCurrency Fresh, DroppableCurrency Other, int FreshId)
        PickUpFirstFarmCoinBetweenScans(Action<DroppableCurrency> makeUnavailable = null)
    {
        var env = new PoolEnv();
        for (int i = 1; i < env.Slots; i++) SetField(Assistant(i), "TaxReserved", true);
        var field = NewFarmland(env.F, NewFarmhouse(env.F));
        var first = DropFarmCoin(env.F, field, -10f);
        var other = DropFarmCoin(env.F, NewFarmland(env.F, NewFarmhouse(env.F)), -9f);
        MatureFarmCoins(env);
        var farm = FarmKeyOf(first);
        AssertFarmRound(0, farm, first);
        Eq(1, ActiveCount(), "only the original farm has a collector");
        True(other.friendlyClaimer == null, "the other mature farm is unclaimed");

        var fresh = DropFarmCoin(env.F, field, -10.4f);
        int freshId = fresh.gameObject.GetInstanceID();
        True(FarmKeyOf(fresh) == farm, "the drop hook already marked the fresh coin");
        False(ObservedContains(freshId), "the fresh coin is not in the previous scan");
        makeUnavailable?.Invoke(fresh);
        int scans = env.F.Registrar.QueryCalls;

        Advance(0.57f);
        CoordinatorUpdate(env.C);
        True(first.pickedUp, "slot zero picked up the first coin this frame");
        Eq(scans, env.F.Registrar.QueryCalls, "pickup and chaining happened before the next scan");
        False(ObservedContains(freshId), "the fresh coin has not been observed at pickup");

        return (env, farm, fresh, other, freshId);
    }

    private static void AssertFarmSweep(bool peerOwnsNeighbor)
    {
        var env = new PoolEnv();
        var field = NewFarmland(env.F, NewFarmhouse(env.F));
        var target = DropFarmCoin(env.F, field, -10f);
        var ownSweep = DropFarmCoin(env.F, field, -10.08f);
        var neighbor = NewFarmland(env.F, NewFarmhouse(env.F));
        var foreignCoin = DropFarmCoin(env.F, neighbor, -9.86f);
        var peerTarget = peerOwnsNeighbor ? DropFarmCoin(env.F, neighbor, -9f) : null;
        foreignCoin.ClaimResult = peerOwnsNeighbor;
        MatureFarmCoins(env);
        AssertFarmRound(0, FarmKeyOf(target), target);
        if (peerOwnsNeighbor) AssertFarmRound(1, FarmKeyOf(peerTarget), peerTarget);
        else Eq(1, ActiveCount(), "the neighboring farm has no owner");
        int priorClaims = foreignCoin.ClaimCalls;
        foreignCoin.ClaimResult = true;
        False((bool)Invoke("HasCloserUnclaimed", Assistant(0)), "the closer foreign coin cannot divert the helper");

        ScanTick(env.C, 0.55f);
        True(ownSweep.pickedUp, "the runner sweeps the nearby coin from its own field");
        False(foreignCoin.pickedUp, "the foreign coin stays on the ground inside sweep radius");
        Eq(priorClaims, foreignCoin.ClaimCalls, "the runner never attempts a foreign native claim");
        Eq(101, env.B._stashedCoins, "only the same-farm sweep is credited");
        AssertFarmRound(0, FarmKeyOf(target), target);
    }

    private static void AssertFarmBorrow(bool tax)
    {
        var env = new PoolEnv();
        var field = NewFarmland(env.F, NewFarmhouse(env.F));
        var target = DropFarmCoin(env.F, field, 8f);
        DropFarmCoin(env.F, field, 8.1f);
        MatureFarmCoins(env);
        var farm = FarmKeyOf(target);
        AssertFarmRound(0, farm, target);
        foreach (GameObject actor in env.Original.Skip(1)) actor.SetActive(false);
        bool borrowed = tax
            ? BankAssistantCoordinator.TryReserveForTax(1, out int slot, out GameObject borrowedActor)
            : BankAssistantCoordinator.TryReserveForRestock(out slot, out borrowedActor);
        True(borrowed, "the busy collector can be borrowed");
        try
        {
            Eq(0, slot, "the real farm owner was borrowed");
            True(FarmRoundKeyOf(0) == BankAssistantFarmKey.None && target.friendlyClaimer == null,
                "borrowing clears the lease and restores the target claim");
            foreach (GameObject actor in env.Original.Skip(1)) actor.SetActive(true);
            ScanTick(env.C);
            AssertFarmRound(1, farm, target);
            ScanTick(env.C);
            Eq(102, env.B._stashedCoins, "the next collector picks up and credits both coins");
        }
        finally
        {
            if (tax) BankAssistantCoordinator.ReleaseTaxAssistant(slot, borrowedActor, false);
            else BankAssistantCoordinator.ReleaseRestockAssistant(slot, borrowedActor, false);
        }
    }
}
