using System;
using KingdomEnhancedMod;
using UnityEngine;
using Hooks = KingdomEnhancedMod.AutoRestockCountsHooks;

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

        Test.Run("forge_construction_registers_empty_shop", () =>
        {
            var e = new Env();
            ModConfig.AutoRestockForgeSwordsEnabled = ConfigEntry<bool>.On(true);
            Test.Assert(e.R(), "registry initializes before construction");

            var forge = e.MakeShop("Untagged", 0, "ShopForge", Side.Left);
            e.Planner.AddShop(forge.gameObject);
            Hooks.ShopPlanner_AddShop.Postfix(e.Planner);
            forge.gameObject.activeInHierarchy = false;
            Time.frameCount++;
            Test.Assert(e.R(), "refresh during construction");
            Test.Eq(AutoRestockCounts.HasShop(Forge, 0), false, "hidden forge is skipped");
            Test.Eq((bool)Refl.SF("_shopRegistryDirty"), false, "refresh consumed the AddShop notification");
            long version = AutoRestockCounts.Version;

            forge.gameObject.activeInHierarchy = true;
            Hooks.PayableShop_HandleOnConstructionComplete.Postfix(forge);
            Time.frameCount++;
            Test.Assert(e.R(), "refresh after construction");
            Test.Eq(AutoRestockCounts.HasShop(Forge, 0), true, "completed forge is registered");
            Test.Assert(AutoRestockCounts.Version > version, "registration bumps version");
            Test.Eq(AutoRestockCounts.StockCount(Forge), 0, "completed forge has no shelf stock");
        });

        Test.Run("shop_construction_ignores_ineligible_shops", () =>
        {
            var e = new Env();
            var tracked = e.MakeShop("Hammer", 0);
            e.SetPlaced(tracked);
            Test.Assert(e.R(), "registry initializes with a tracked shop");

            void AssertIgnored(PayableShop shop, string reason)
            {
                Hooks.PayableShop_HandleOnConstructionComplete.Postfix(shop);
                Test.Eq((bool)Refl.SF("_shopRegistryDirty"), false, reason);
            }

            AssertIgnored(tracked, "tracked shop does not dirty the registry");

            var inactive = e.MakeShop("Hammer", 0);
            inactive.gameObject.activeInHierarchy = false;
            AssertIgnored(inactive, "inactive shop does not dirty the registry");

            var otherScene = e.MakeShop("Hammer", 0);
            otherScene.gameObject.scene.handle++;
            AssertIgnored(otherScene, "shop from another scene does not dirty the registry");

            var otherLayer = e.MakeShop("Hammer", 0);
            otherLayer.transform.parent = null;
            AssertIgnored(otherLayer, "shop outside the game layer does not dirty the registry");

            var disabled = e.MakeShop("Untagged", 0, "ShopForge");
            AssertIgnored(disabled, "shop for a disabled role does not dirty the registry");

            var nonVending = new ChangeItemOfPowerShop { Pointer = Env.Next(), itemPrefab = e.MakeItem("Hammer") };
            var nonVendingGo = Fabric.NewGo(Env.Next(), e.LayerGo.scene.handle, e.Layer);
            nonVendingGo.tag = "ShopHammer";
            nonVendingGo.Add(nonVending);
            AssertIgnored(nonVending, "non-vending shop does not dirty the registry");
        });

        Test.Run("forge_construction_wakes_latched_registry", () =>
        {
            var e = new Env();
            ModConfig.AutoRestockForgeSwordsEnabled = ConfigEntry<bool>.On(true);
            var broken = e.MakeShop("Hammer", 0);
            broken.throwOnGetItemCount = true;
            var forge = e.MakeShop("Untagged", 0, "ShopForge", Side.Left);
            forge.gameObject.activeInHierarchy = false;
            e.SetPlaced(forge, broken);
            for (int i = 0; i < 3; i++) Test.Eq(e.R(), false, "stock read failure prevents publishing");
            Test.Eq((bool)Refl.SF("_latched"), true, "persistent failure latched the cache");

            broken.throwOnGetItemCount = false;
            forge.gameObject.activeInHierarchy = true;
            Test.Eq(e.R(), false, "cache stays latched until the completion notification");
            Hooks.PayableShop_HandleOnConstructionComplete.Postfix(forge);
            Test.Eq((bool)Refl.SF("_latched"), false, "completion unlocks recovery");
            Time.frameCount++;
            Test.Assert(e.R(), "refresh recovers after completion");
            Test.Eq(AutoRestockCounts.HasShop(Forge, 0), true, "recovery registers the completed forge");
        });
    }
}
