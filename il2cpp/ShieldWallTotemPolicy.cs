namespace KingdomEnhancedMod;

internal static class ShieldWallTotemPolicy
{
    internal const int EgyptBiomeIndex = 6; // 与 WorldShopPlan 一致，不依赖游戏 interop。

    internal static bool IsSupportedBiome(int biomeIndex, int greeceBiomeIndex)
    {
        if (biomeIndex < 0) return false;
        if (biomeIndex == greeceBiomeIndex) return true;
#if ANDROID
        return false;
#else
        return biomeIndex == EgyptBiomeIndex;
#endif
    }
}
