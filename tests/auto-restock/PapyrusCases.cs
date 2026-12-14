using System.Linq;
using KingdomEnhancedMod;
using static AutoRestockTests.Program;

namespace AutoRestockTests;

internal static class PapyrusCases
{
    private const int Role = 9;
    private const int CountsRole = AutoRestockCounts.RolePapyrusScroll;

    private static PayableShop MakeBookshop(Env e, int stock)
    {
        var shop = e.MakeShop(CountsRole, 6);
        shop.Items = stock;
        AutoRestockCounts.SetStock(CountsRole, stock);
        ModConfig.AutoRestockPapyrusScrollsEnabled.Value = true;
        return shop;
    }

    internal static void Run()
    {
        Program.Run("papyrus_egypt_buys_to_four_with_doubled_debit_and_coin_slots", () =>
        {
            var e = NewEnv();
            GreekBankScope.BiomeIndex = 6;
            Program.Role(0, true, 4);
            Program.Role(5, true, 4);
            AutoRestockCounts.SetLive(0, 30);
            AutoRestockCounts.SetLive(5, 30);
            var shop = MakeBookshop(e, 2);
            e.Banker._stashedCoins = 100;

            e.Tick();
            Eq(Reserved, 1, "books ordered despite many workers and farmers");
            Ok(PumpUntil(e, () => shop.Items == 4 && Reserved == 0, 40), "two purchases finish");
            for (int i = 0; i < 40; i++) e.Frame(.2f);
            Eq(shop.Items, 4, "target is shelf stock");
            Eq(shop.TransactionCompleteCalls, 2, "no purchase beyond target");
            Ok(PatchEconomy_Banker.SpendAmounts.SequenceEqual(new[] { 12, 12 }), "two doubled debits of twelve");
            Eq(AutoRestockCoinSlotVisual.TotalCoinsLaunched, 24, "doubled payment uses slot visuals");
            Has(PatchEconomy_AutoRestock.GetSummary(Role), "货架 4 · 采购 0 · 已达标", "shelf-only status");
        });

        Program.Run("papyrus_native_capacity_stops_before_target", () =>
        {
            var e = NewEnv();
            GreekBankScope.BiomeIndex = 6;
            var shop = MakeBookshop(e, 2);
            shop.maxItems = 3;
            e.Banker._stashedCoins = 100;

            Ok(PumpUntil(e, () => shop.Items == 3 && Reserved == 0, 25), "fills the last native slot");
            for (int i = 0; i < 40; i++) e.Frame(.2f);
            Eq(shop.TransactionCompleteCalls, 1, "native capacity wins over configured target");
            Eq(Spend, 1, "no extra charges while full");
            Has(PatchEconomy_AutoRestock.GetSummary(Role), "货架 3 · 采购 0 · 店铺已满", "native capacity status");
        });

        Program.Run("papyrus_tier_two_precedes_tier_three", () =>
        {
            var e = NewEnv();
            GreekBankScope.BiomeIndex = 6;
            var papyrus = MakeBookshop(e, 3);
            Program.Role(1, true, 1);
            var archer = e.MakeShop(1, 2);
            e.Banker._stashedCoins = 12;

            Ok(PumpUntil(e, () => papyrus.TransactionCompleteCalls == 1, 20), "books get the budget first");
            Eq(archer.TransactionCompleteCalls, 0, "third-tier bow was not purchased");
            Eq(e.Banker._stashedCoins, 0, "budget used for one book");
        });

        Program.Run("papyrus_check_at_plan_and_before_payment", () =>
        {
            var e = NewEnv();
            var shop = MakeBookshop(e, 3);
            e.Banker._stashedCoins = 100;
            e.Tick();
            Eq(Reserved, 0, "other biome cannot start a book order");
            Eq(Spend, 0, "other biome cannot spend");

            GreekBankScope.BiomeIndex = 6;
            Ok(PumpUntil(e, () => Reserved == 1), "Egypt starts a book order");
            GreekBankScope.BiomeIndex = 5;
            Ok(PumpUntil(e, () => Reserved == 0), "leaving Egypt cancels the unpaid order");
            Eq(Spend, 0, "other biome still cannot spend");
            Eq(shop.TransactionCompleteCalls, 0, "native purchase was never called");
        });
    }
}
