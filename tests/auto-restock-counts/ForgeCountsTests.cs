using System;
using KingdomEnhancedMod;
using UnityEngine;

internal static class ForgeCountsTests
{
    private const int Forge = AutoRestockCounts.RoleForgeSword;

    internal static void Run()
    {
        Test.Run("forge_shop_tag_and_shelf_stock_only", () =>
        {
            var e = new Env();
            ModConfig.AutoRestockForgeSwordsEnabled = ConfigEntry<bool>.On(true);
            e.MakeCharacter("ShopForge").gameObject.tag = "ShopForge";
            var otherShop = e.MakeShop("Untagged", 3);
            e.SetPlaced(otherShop);
            Test.Assert(e.R(), "registry initializes before the forge is built");
            Test.Assert(!AutoRestockCounts.HasShop(Forge, 0) && !AutoRestockCounts.HasShop(Forge, 1),
                "no forge on either side");

            var forge = e.MakeShop("Untagged", 2, "ShopForge", Side.Left);
            e.SetPlaced(otherShop, forge);
            AutoRestockCounts.HookSetPlacedShop(e.Planner);
            Time.frameCount++;
            Test.Assert(e.R(), "registers the forge when placed");
            Test.Eq(AutoRestockCounts.ClassifyShop(forge), Forge, "classifies the shop tag");
            Test.Eq(AutoRestockCounts.ClassifyShop(otherShop), -1, "same untagged goods in another shop do not count");
            Test.Assert(AutoRestockCounts.HasShop(Forge, 0) && !AutoRestockCounts.HasShop(Forge, 1),
                "forge registered on the built side only");
            Test.Eq(AutoRestockCounts.LiveCount(Forge), 0, "no live population");
            Test.Eq(AutoRestockCounts.IncomingCount(Forge), 0, "no incoming population");
            Test.Eq(AutoRestockCounts.StockCount(Forge), 2, "only forge shelf stock counts");

            var items = forge._items;
            forge.itemCountOverride = 1;
            forge.SetItems(new[] { items[1] });
            items[0].FirePickedUp();
            Time.frameCount++;
            Test.Assert(e.R(), "refresh after pickup");
            Test.Eq(AutoRestockCounts.StockCount(Forge), 1, "pickup decrements shelf stock");

            forge.itemCountOverride = 0;
            forge.SetItems(Array.Empty<Droppable>());
            items[1].FireDisabled();
            Time.frameCount++;
            Test.Assert(e.R(), "refresh after disable");
            Test.Eq(AutoRestockCounts.StockCount(Forge), 0, "disable decrements shelf stock");
            Test.Assert(AutoRestockCounts.HasShop(Forge, 0), "empty forge remains registered");
        });
    }
}
