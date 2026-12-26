using KingdomEnhancedMod;

internal static class PikeJavelinCountsTests
{
    internal static void Run()
    {
        Test.Run("pikeman and javelin counts, native sides and optional shop tags", () =>
        {
            var e = new Env();
            ModConfig.AutoRestockPikemenEnabled.Value = true;
            ModConfig.AutoRestockJavelinThrowersEnabled.Value = true;
            var left = e.MakeCharacter("Pikeman").GetComponent<Pikeman>();
            left.side = Side.Left;
            var right = e.MakeCharacter("Pikeman").GetComponent<Pikeman>();
            right.assignedGP.side = Side.Right;
            e.MakeCharacter("JavelinThrower");
            var archer = e.MakeCharacter("Archer");
            archer.gameObject.tag = "JavelinThrower";
            var leftShop = e.MakeShop("Pike", 2, "ShopPikeLeft", Side.Right);
            var rightShop = e.MakeShop("Pike", 1, "ShopPikeRight", Side.Left);
            var javelinShop = e.MakeShop("Javelin", 3, "ShopJavelin");
            e.SetPlaced(leftShop, rightShop, javelinShop);
            Test.Assert(e.R(), "seed");
            int pike = AutoRestockCounts.RolePikeman, javelin = AutoRestockCounts.RoleJavelinThrower;
            Test.Eq(AutoRestockCounts.LiveCount(pike, 0), 1, "native left");
            Test.Eq(AutoRestockCounts.LiveCount(pike, 1), 1, "assigned fallback right");
            Test.Eq(AutoRestockCounts.StockCount(pike, 0), 2, "shop tag overrides side");
            Test.Eq(AutoRestockCounts.StockCount(pike, 1), 1, "right shop tag");
            Test.Eq(AutoRestockCounts.LiveCount(javelin), 1, "javelin excludes archer");
            Test.Eq(AutoRestockCounts.LiveCount(1), 1, "archer variant still archer");
            Test.Eq(AutoRestockCounts.StockCount(javelin), 3, "javelin stock");
            left.side = Side.Right;
            Test.Assert(e.R(), "side change");
            Test.Eq(AutoRestockCounts.LiveCount(pike, 0), 0, "old side removed");
            Test.Eq(AutoRestockCounts.LiveCount(pike, 1), 2, "new side published");
        });
    }
}
