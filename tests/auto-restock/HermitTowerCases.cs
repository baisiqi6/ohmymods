using System;
using System.Collections.Generic;
using KingdomEnhancedMod;
using static AutoRestockTests.Program;
using static KingdomEnhancedMod.PatchEconomy_AutoRestock;
using Status = PayableShield.Status;

namespace AutoRestockTests;

internal static class HermitTowerCases
{
    private static PayableShield MakeTower(Env e, int role, Status status, int price = 3, bool castle = false)
    {
        var tower = Fake.Attach(new TowerKnight(), Fake.NewGO("tower", e.Layer));
        var shield = Fake.Attach(new PayableShield
        {
            Price = price,
            syncMediator = castle ? null : tower,
            syncSelf = castle,
            shieldPrefab = new Droppable
            {
                gameObject = Fake.NewGO(role == RoleBerserkerTower ? "ToolBerserkerLeader" : "ToolShield")
            },
            shieldPosition = Fake.NewGO("shield position", e.Layer).transform,
            status = status
        }, Fake.NewGO("shield shop", e.Layer));
        shield.CanPayF = _ => HermitTowerRestock.IsDeficitStatus(shield.status) && !shield.castleConstructing;
        shield.TransactionCompleteF = _ => shield.status = Status.Available;
        e.Kingdom.AddPayableShield(shield);
        return shield;
    }

    private static void Enable(int role)
    {
        if (role == RoleKnightTower) ModConfig.AutoRestockKnightTowersEnabled.Value = true;
        else ModConfig.AutoRestockBerserkerTowersEnabled.Value = true;
    }

    internal static void Run()
    {
        foreach (int role in new[] { RoleBerserkerTower, RoleKnightTower })
        {
            Program.Run("hermit_tower_fill_and_restock_after_death_" + role, () => FillAndReplenish(role));
            Program.Run("hermit_tower_unconfirmed_shipment_fault_" + role, () => UnconfirmedShipment(role));
            foreach (Status playerResult in new[] { Status.Available, Status.Taken })
                Program.Run($"hermit_tower_player_{playerResult}_cancels_{role}", () => ManualPurchase(role, playerResult));
        }

        Program.Run("hermit_tower_independent_universal_switches", IndependentSwitches);
        Program.Run("hermit_tower_ignores_castle_and_unbuilt", CastleAndUnbuilt);
        Program.Run("hermit_tower_preflight_and_live_gates", Blocked);
        foreach (int other in new[] { 6, 0, 10 })
            Program.Run("hermit_tower_yields_budget_to_role_" + other, () => Priority(other));
    }

    private static void FillAndReplenish(int role)
    {
        var e = NewEnv();
        Enable(role);
        var empty = MakeTower(e, role, Status.Empty, 3);
        var broken = MakeTower(e, role, Status.Broken, 4);
        var crowned = new Player();
        var seen = new List<Player>();
        e.Kingdom.CrownFinder = _ => crowned;
        foreach (var shield in new[] { empty, broken })
            shield.TransactionCompleteF = _ =>
            {
                seen.Add(shield.interactingPlayer);
                shield.status = shield == empty ? Status.Available : Status.Taken;
            };
        e.Banker._stashedCoins = 100;

        e.Tick();
        Has(GetSummary(role), "在岗 0 · 待拾 0 · 空位 2 · 采购 1 · 采购中", "natural capacity with one order per role");
        Ok(PumpUntil(e, () => Spend == 2 && Reserved == 0, 30), "fills the empty and broken slots");
        Eq(seen.Count, 2, "two native transactions");
        Ok(seen.All(player => player == crowned), "the native statistic receives a crowned player");
        Eq(PatchEconomy_Banker.SpendAmounts.ToArray(), new[] { 6, 8 }, "debit twice the native price for either state");
        Eq(AutoRestockCoinSlotVisual.TotalCoinsLaunched, 14, "double-price coins use the payment slots");
        Eq(empty.interactingPlayer, null, "release synthetic interaction");
        Has(GetSummary(role), "在岗 1 · 待拾 1 · 空位 0 · 采购 0 · 已满 2 座", "full summary");
        Eq(GetTowerBadge(role), "已满 2/2 座", "full badge");

        for (int i = 0; i < 30; i++) e.Frame(.2f);
        Eq(Spend, 2, "available and taken are both full");
        broken.status = Status.Broken;
        Ok(PumpUntil(e, () => Spend == 3 && Reserved == 0, 20), "death reopens the occupied slot");
        Eq(broken.TransactionCompleteCalls, 2, "only the broken slot replenished");
        Eq(e.Banker._stashedCoins, 78, "three double-price purchases");
    }

    private static void ManualPurchase(int role, Status playerResult)
    {
        var e = NewEnv();
        Enable(role);
        var shield = MakeTower(e, role, Status.Empty);
        var teammate = new Player();
        e.Kingdom.playerTwo = teammate;
        e.Banker._stashedCoins = 100;

        Ok(PumpUntil(e, () => AutoRestockCoinSlotVisual.TotalCoinsLaunched > 0), "automation starts filling slots");
        // The player's transaction finishes between tax ticks.
        shield.status = playerResult;
        for (int i = 0; i < 75; i++) e.Frame(.1f, tax: false);
        Eq(Reserved, 0, "live status cancels the unpaid order between tax ticks");
        Eq(Spend, 0, "no double charge");
        Eq(shield.TransactionCompleteCalls, 0, "no duplicate native purchase");
        e.Tick();
        Has(GetSummary(role), "已满 1 座", "manual shipment satisfies the order");
    }

    private static void UnconfirmedShipment(int role)
    {
        var e = NewEnv();
        Enable(role);
        var start = role == RoleKnightTower ? Status.Broken : Status.Empty;
        var shield = MakeTower(e, role, start);
        shield.TransactionCompleteF = _ => { };
        e.Banker._stashedCoins = 100;

        Ok(PumpUntil(e, () => Spend == 1 && Reserved == 0, 20), "paid attempt settles");
        for (int i = 0; i < 60; i++) e.Frame(.2f);
        Eq(shield.status, start, "native purchase silently left the spot open");
        Eq(shield.TransactionCompleteCalls, 1, "faulted slot is never purchased again in the same world");
        Eq(e.Banker._stashedCoins, 94, "only the first debit is retained");
        Has(GetSummary(role), "店铺故障", "fault reported");
    }

    private static void IndependentSwitches()
    {
        foreach (int biome in new[] { 0, 1, 2, 3, 4, 5, 6, 99 })
        {
            var e = NewEnv();
            GreekBankScope.BiomeIndex = biome;
            e.Banker._stashedCoins = 100;
            var berserker = MakeTower(e, RoleBerserkerTower, Status.Empty);
            var knight = MakeTower(e, RoleKnightTower, Status.Empty);
            Enable(RoleBerserkerTower);
            Ok(PumpUntil(e, () => berserker.TransactionCompleteCalls == 1, 15), "berserker tower in biome " + biome);
            Eq(knight.TransactionCompleteCalls, 0, "knight switch is independent");
            Eq(GetTowerBadge(RoleKnightTower), "已关闭", "disabled badge");
            ModConfig.AutoRestockBerserkerTowersEnabled.Value = false;
            Enable(RoleKnightTower);
            ModConfig.Enabled.Value = false;
            GreekBankScope.IsActive = false;
            Eq(GetSummary(RoleKnightTower), "已关闭", "master switch disables tower summary");
            Eq(GetTowerBadge(RoleKnightTower), "已关闭", "master switch disables tower badge");
            ModConfig.Enabled.Value = true;
            GreekBankScope.IsActive = true;
            Ok(PumpUntil(e, () => knight.TransactionCompleteCalls == 1, 15), "knight tower in biome " + biome);
        }
    }

    private static void CastleAndUnbuilt()
    {
        var e = NewEnv();
        Enable(RoleKnightTower);
        Enable(RoleBerserkerTower);
        e.Banker._stashedCoins = 100;
        for (int i = 0; i < 4; i++) MakeTower(e, RoleKnightTower, Status.Empty, castle: true);
        e.Tick();

        Eq(Reserved, 0, "castle shields never reserve");
        Eq(Spend, 0, "castle shields never debit");
        Eq(GetSummary(RoleKnightTower), "未建造", "castle is excluded from knight capacity");
        Eq(GetSummary(RoleBerserkerTower), "未建造", "no leader tower");
        Eq(GetTowerBadge(RoleKnightTower), "空位自动补满", "unbuilt badge");
    }

    private static void Blocked()
    {
        foreach (var (reason, block) in new (string, Action<Env, PayableShield>)[]
        {
            ("店铺建造中", (_, s) => s.castleConstructing = true),
            ("对象池未就绪", (_, _) => Pool.PoolAssetAvailable = false),
            ("无持冠玩家", (e, _) => e.Kingdom.CrownFinder = _ => null),
            ("原生付款暂不可用", (_, s) => s.CanPayF = _ => false),
            ("玩家支付占用", (e, s) => e.Kingdom.playerTwo = new Player { _completingPayable = s }),
            ("统计未就绪", (e, _) => e.M.stats = null),
            ("网络未就绪", (_, s) => { NetworkBigBoss.IsOnline = true; s._payRPCIndex = -1; }),
            ("非金币交易", (_, s) => s.Currency = CurrencyType.Jade)
        })
        {
            var e = NewEnv();
            Enable(RoleKnightTower);
            e.Banker._stashedCoins = 100;
            var shield = MakeTower(e, RoleKnightTower, Status.Empty);
            block(e, shield);
            e.Tick();
            Eq(Reserved, 0, reason);
            Eq(Spend, 0, reason);
            Has(GetSummary(RoleKnightTower), reason, "reports preflight block");
        }
    }

    private static void Priority(int role)
    {
        var e = NewEnv();
        Enable(RoleKnightTower);
        var shield = MakeTower(e, RoleKnightTower, Status.Empty);
        Payable other;
        if (role == 10)
        {
            ModConfig.AutoRestockForgeSwordsEnabled.Value = true;
            other = e.MakeShop(AutoRestockCounts.RoleForgeSword, 3);
        }
        else
        {
            Role(role, true, 1);
            other = role == 6 ? e.MakeAmmo(role, 3, 0) : e.MakeShop(role, 3);
        }
        e.Banker._stashedCoins = 6;

        e.Tick();
        Eq(Reserved, 1, "one order fits the budget");
        Has(GetSummary(RoleKnightTower), "金币不足", "higher priority reserves the budget");
        Ok(PumpUntil(e, () => other.TransactionCompleteCalls == 1, 15), "priority order completes");
        Eq(shield.TransactionCompleteCalls, 0, "tower yields to ammo, worker and initial Forge priority");
    }
}
