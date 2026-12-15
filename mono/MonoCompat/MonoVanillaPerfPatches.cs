#if MONO
using HarmonyLib;

namespace KingdomEnhancedMod;

[HarmonyPatch(typeof(Ninja), nameof(Ninja.GetDojo))]
internal static class MonoNinjaDojoCache
{
    private static ShopPlanner _planner;
    private static int _shopCount;
    private static Slot _left;
    private static Slot _right;

    private struct Slot
    {
        internal PayableSidedShop Shop;
        internal int Index;
    }

    private static bool Prefix(Ninja __instance, ref PayableShop __result)
    {
        if (ModConfig.Enabled?.Value != true) return true;
        Side side = __instance.side;
        if (side != Side.Left && side != Side.Right) return true;

        var planner = Managers.Inst?.shopPlanner;
        if (!MonoFastRead.IsLive(planner)) return true;
        var shops = planner.shops;
        int count = shops.Count;
        if (!ReferenceEquals(planner, _planner) || count != _shopCount)
        {
            _planner = planner;
            _shopCount = count;
            _left = _right = default;
        }

        ref Slot slot = ref (side == Side.Left ? ref _left : ref _right);
        var cached = slot.Shop;
        if (MonoFastRead.IsLive(cached))
        {
            var shopObject = cached.gameObject;
            if (ReferenceEquals(shops[slot.Index], shopObject) && shopObject.activeInHierarchy
                && cached.shopType == PayableShop.UnsidedShopType.Ninja && cached.side == side)
            {
                __result = cached;
                return false;
            }
        }

        slot = default;
        for (int i = 0; i < count; i++)
        {
            var shop = shops[i].GetComponent<PayableSidedShop>();
            if (shop != null && shop.shopType == PayableShop.UnsidedShopType.Ninja && shop.side == side)
            {
                slot = new Slot { Shop = shop, Index = i };
                __result = shop;
                return false;
            }
        }

        __result = null;
        return false;
    }
}
#endif
