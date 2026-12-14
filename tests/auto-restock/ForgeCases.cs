using KingdomEnhancedMod;
using static AutoRestockTests.Program;

namespace AutoRestockTests;

internal static class ForgeCases
{
    private const int Forge = 10;

    private static PayableShop MakeForge(Env e, int stock)
    {
        var shop = e.MakeShop(AutoRestockCounts.RoleForgeSword, 12);
        shop.maxItems = 4;
        shop.Items = stock;
        AutoRestockCounts.SetStock(AutoRestockCounts.RoleForgeSword, stock);
        ModConfig.AutoRestockForgeSwordsEnabled.Value = true;
        return shop;
    }

    internal static void Run()
    {
        foreach (var (world, biome) in new[] { ("classic", 0), ("greece", 5), ("egypt", 6) })
        {
            Program.Run("forge_reaches_shelf_target_in_" + world, () =>
            {
                var e = NewEnv();
                GreekBankScope.BiomeIndex = biome;
                var shop = MakeForge(e, 3);
                if (biome == 5) shop.transform.position = new Vector3(-1, 0, 0);
                e.Banker._stashedCoins = 100;

                e.Tick();
                Eq(Reserved, 1, "one forge reservation");
                Has(PatchEconomy_AutoRestock.GetSummary(Forge), "货架 3 · 采购 1", "shelf and reservation summary");
                Ok(PumpUntil(e, () => shop.Items == 4 && Reserved == 0, 25), "fills shelf to the default target");
                for (int i = 0; i < 40; i++) e.Frame(.2f);
                Eq(shop.TransactionCompleteCalls, 1, "stops at four");
                Eq(PatchEconomy_Banker.SpendAmounts.Single(), 24, "native price 12 debits 24");
                Eq(AutoRestockCoinSlotVisual.TotalCoinsLaunched, 24, "24 coins use the slot visual");
                Has(PatchEconomy_AutoRestock.GetSummary(Forge), "货架 4 · 采购 0 · 已达标", "shelf target met");
            });
        }

        Program.Run("forge_respects_native_capacity_above_default_target", () =>
        {
            var e = NewEnv();
            var shop = MakeForge(e, 3);
            ModConfig.AutoRestockForgeSwordsTarget.Value = 10;
            e.Banker._stashedCoins = 100;

            Ok(PumpUntil(e, () => shop.Items == 4 && Reserved == 0, 25), "fills the last native slot");
            for (int i = 0; i < 40; i++) e.Frame(.2f);
            Eq(shop.TransactionCompleteCalls, 1, "native capacity stops later purchases");
            Eq(Spend, 1, "no debit while full");
            Has(PatchEconomy_AutoRestock.GetSummary(Forge), "货架 4 · 采购 0 · 店铺已满", "native capacity status");
        });

        Program.Run("forge_unbuilt_skips_reservation_and_payment", () =>
        {
            var e = NewEnv();
            ModConfig.AutoRestockForgeSwordsEnabled.Value = true;
            e.MakeShop(0, 12);
            e.Banker._stashedCoins = 100;

            e.Tick();
            Eq(Reserved, 0, "no forge reservation without a registered forge");
            Eq(Spend, 0, "no debit");
            Eq(AutoRestockCoinSlotVisual.TotalCoinsLaunched, 0, "no coin visuals");
            Eq(PatchEconomy_AutoRestock.GetSummary(Forge), "未建", "unsided unbuilt status");
        });

        Program.Run("forge_attaches_crowned_player_and_blacklists_paid_no_item", () =>
        {
            var e = NewEnv();
            var shop = MakeForge(e, 3);
            var crowned = new Player();
            e.Kingdom.CrownFinder = _ => crowned;
            Player duringPayment = null;
            shop.TransactionCompleteF = _ => duringPayment = shop.interactingPlayer;
            shop.SuppressItemSpawn = true;
            e.Banker._stashedCoins = 100;

            Eq(shop.interactingPlayer, null, "shop starts free of a player");
            Ok(PumpUntil(e, () => shop.TransactionCompleteCalls == 1 && Reserved == 0, 25), "one native payment attempt");
            Eq(duringPayment, crowned, "native payment receives the crowned player");
            Eq(shop.interactingPlayer, null, "synthetic interaction cleared after failure");
            for (int i = 0; i < 60; i++) e.Frame(.2f);
            Eq(shop.Items, 3, "failed payment produced no sword");
            Eq(shop.TransactionCompleteCalls, 1, "faulted forge is not retried");
            Eq(PatchEconomy_Banker.SpendAmounts.Single(), 24, "only the first debit is retained");
            Has(PatchEconomy_AutoRestock.GetSummary(Forge), "店铺故障", "fault reported in summary");
        });

        foreach (var (role, name, beforeForge) in new[]
        {
            (6, "barrel", true), (7, "fire_tower", true),
            (0, "worker", true), (5, "farmer", true), (9, "papyrus", true),
            (8, "musketeer", false), (1, "archer", false), (2, "ninja", false),
            (3, "berserker", false), (4, "peasant", false)
        })
        {
            Program.Run("forge_priority_vs_" + name, () =>
            {
                var e = NewEnv();
                GreekBankScope.BiomeIndex = 6;
                var forge = MakeForge(e, 3);
                var other = MakeCompetitor(e, role);
                e.Banker._stashedCoins = 24;

                e.Tick();
                Eq(Reserved, 1, "budget covers just one reservation");
                int losingRole = beforeForge ? Forge : role;
                Has(PatchEconomy_AutoRestock.GetSummary(losingRole), "金币不足", "eligible lower priority role loses budget");
                Ok(PumpUntil(e, () => Spend == 1 && Reserved == 0, 25), "winning purchase completes");
                Eq(forge.TransactionCompleteCalls, beforeForge ? 0 : 1, "forge wins only within Tier 3");
                int otherPurchases = role == 8 ? MusketeerShop.SpawnCalls : other.TransactionCompleteCalls;
                Eq(otherPurchases, beforeForge ? 1 : 0, "competitor purchase follows tier priority");
            });
        }
    }

    private static Payable MakeCompetitor(Env e, int role)
    {
        if (role == 9)
        {
            ModConfig.AutoRestockPapyrusScrollsEnabled.Value = true;
            ModConfig.AutoRestockPapyrusScrollsTarget.Value = 1;
            return e.MakeShop(AutoRestockCounts.RolePapyrusScroll, 6);
        }
        Role(role, true, 1);
        if (role == 8)
        {
            ModConfig.MusketeerEnabled.Value = true;
            var shop = Fake.Attach(new Payable { Price = 4, CanPayF = _ => false }, Fake.NewGO("gunshop", e.Layer));
            MusketeerShop.Setup(shop, e.Kingdom);
            return shop;
        }
        if (role is 6 or 7) return e.MakeAmmo(role, 2, 0);
        return e.MakeShop(role, 2);
    }
}
