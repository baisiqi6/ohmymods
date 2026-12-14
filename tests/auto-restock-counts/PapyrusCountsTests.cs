using KingdomEnhancedMod;

internal static class PapyrusCountsTests
{
    private const int Papyrus = AutoRestockCounts.RolePapyrusScroll;

    internal static void Run()
    {
        Test.Run("papyrus_shop_tags_and_shelf_stock_only", () =>
        {
            var e = new Env();
            e.Mask(true, false, false, false, f: true);
            ModConfig.AutoRestockPapyrusScrollsEnabled = ConfigEntry<bool>.On(true);
            for (int i = 0; i < 20; i++)
            {
                e.MakeCharacter("Worker");
                e.MakeCharacter("Farmer");
            }

            var artisan = e.MakeShop("Untagged", 2, "ShopArtisan");
            var prefabMatch = e.MakeShop("PapyrusScroll", 1);
            e.SetPlaced(artisan, prefabMatch);
            Test.Eq(AutoRestockCounts.ClassifyShop(artisan), Papyrus, "classifies ShopArtisan");
            Test.Eq(AutoRestockCounts.ClassifyShop(prefabMatch), Papyrus, "classifies the prefab tag alone");
            Test.Assert(e.R(), "registry is ready");
            Test.Eq(AutoRestockCounts.LiveCount(0), 20, "workers counted as workers");
            Test.Eq(AutoRestockCounts.LiveCount(5), 20, "farmers counted as farmers");
            Test.Eq(AutoRestockCounts.LiveCount(Papyrus), 0, "scrolls have no live population");
            Test.Eq(AutoRestockCounts.IncomingCount(Papyrus), 0, "scrolls have no incoming population");
            Test.Eq(AutoRestockCounts.StockCount(Papyrus), 3, "native stock across both matching shops");

            var items = artisan._items;
            int queries = Native.GetItemCountCalls;
            Time.frameCount++;
            Test.Assert(e.R(), "steady refresh");
            Test.Eq(Native.GetItemCountCalls, queries, "steady refresh does not poll");

            artisan.itemCountOverride = 1;
            artisan.SetItems(new[] { items[1] });
            items[0].FirePickedUp();
            Time.frameCount++;
            Test.Assert(e.R(), "refresh after pickup");
            Test.Eq(AutoRestockCounts.StockCount(Papyrus), 2, "pickup decrements the shelf stock");

            artisan.itemCountOverride = 0;
            artisan.SetItems(System.Array.Empty<Droppable>());
            items[1].FireDisabled();
            Time.frameCount++;
            Test.Assert(e.R(), "refresh after item disabled");
            Test.Eq(AutoRestockCounts.StockCount(Papyrus), 1, "disable decrements the shelf stock");
            Test.Eq(prefabMatch.GetItemCountCalls, 1, "unchanged shop never re-read");
        });

        Test.Run("papyrus_missing_tags_latch_without_recovery", () =>
        {
            var e = new Env();
            ModConfig.AutoRestockPapyrusScrollsEnabled = ConfigEntry<bool>.On(true);
            var unknown = e.MakeShop("Untagged", 2);
            unknown.gameObject.undefinedTag = "ShopArtisan";
            unknown.itemPrefab.gameObject.undefinedTag = "PapyrusScroll";
            e.SetPlaced(unknown, e.MakeShop("Hammer", 1));
            Test.Assert(e.R(), "undefined tags do not invalidate the cache");
            Test.Eq(AutoRestockCounts.ClassifyShop(unknown), -1, "unknown shop remains unclassified");
            Test.Eq(AutoRestockCounts.StockCount(Papyrus), 0, "unknown goods excluded");
            Test.Eq(AutoRestockCounts.StockCount(0), 1, "other valid shop still counted");

            Time.frameCount++;
            Test.Assert(e.R(), "next frame remains ready");
            Test.Eq(e.Enums, 1, "missing tags never schedule a recovery scan");

            AutoRestockCounts.Reset();
            Test.Assert(e.R(), "registry can be rebuilt");
            Test.Eq(unknown.gameObject.UndefinedTagReads, 1, "shop tag latch survives reset");
            Test.Eq(unknown.itemPrefab.gameObject.UndefinedTagReads, 1, "prefab tag latch survives reset");
        });
    }
}
