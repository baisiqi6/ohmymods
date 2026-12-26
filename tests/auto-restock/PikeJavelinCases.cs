using KingdomEnhancedMod;
using static AutoRestockTests.Program;

namespace AutoRestockTests;

internal static class PikeJavelinCases
{
    internal static void Run()
    {
        Program.Run("pikeman safe wing skips only that wing", () =>
        {
            var e = NewEnv();
            ModConfig.AutoRestockPikemenEnabled.Value = true;
            ModConfig.AutoRestockPikemenLeftTarget.Value = 1;
            ModConfig.AutoRestockPikemenRightTarget.Value = 1;
            var left = e.MakeShop(AutoRestockCounts.RolePikeman, 1);
            left.gameObject.Tag = "ShopPikeLeft";
            var right = e.MakeShop(AutoRestockCounts.RolePikeman, 1);
            e.Enemies.LeftSafe = true;
            e.Banker._stashedCoins = 10;
            e.Tick();
            Eq(Reserved, 1, "only unsafe wing reserves");
            Ok(PumpUntil(e, () => Spend == 1), "right purchase completes");
            Eq(left.TransactionCompleteCalls, 0, "safe left skipped");
            Eq(right.TransactionCompleteCalls, 1, "right purchased");
        });
        Program.Run("pikeman two wings have independent targets", () =>
        {
            var e = NewEnv();
            ModConfig.AutoRestockPikemenEnabled.Value = true;
            ModConfig.AutoRestockPikemenLeftTarget.Value = 1;
            ModConfig.AutoRestockPikemenRightTarget.Value = 1;
            var left = e.MakeShop(AutoRestockCounts.RolePikeman, 1);
            left.gameObject.Tag = "ShopPikeLeft";
            var right = e.MakeShop(AutoRestockCounts.RolePikeman, 1);
            e.Banker._stashedCoins = 10;
            e.Tick();
            Eq(Reserved, 2, "both wings can reserve");
            Ok(PumpUntil(e, () => Spend == 2), "both wings purchase");
            Eq(left.TransactionCompleteCalls, 1, "left purchased");
            Eq(right.TransactionCompleteCalls, 1, "right purchased");
        });
        Program.Run("javelin restock is Egypt only", () =>
        {
            var e = NewEnv();
            ModConfig.AutoRestockJavelinThrowersEnabled.Value = true;
            ModConfig.AutoRestockJavelinThrowersTarget.Value = 1;
            var shop = e.MakeShop(AutoRestockCounts.RoleJavelinThrower, 1);
            e.Banker._stashedCoins = 10;
            e.Tick();
            Eq(Reserved, 0, "outside Egypt");
            GreekBankScope.BiomeIndex = 6;
            e.Tick();
            Ok(PumpUntil(e, () => Spend == 1), "Egypt purchase");
            Eq(shop.TransactionCompleteCalls, 1, "javelin purchased");
        });
    }
}
