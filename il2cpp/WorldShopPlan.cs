namespace KingdomEnhancedMod;

/// <summary>
/// 跨世界扩展商店的静态计划（槽位依据见
/// docs/project-harness/game-logic-map/shop-system.md 与 castle-upgrade.md）。
///
/// 原生商店入队白名单（Mono 2.1.0 已验证；2.4.0 仅枚举值重排，全部按名引用）：
///   NinjaLeft/Right 仅 biome 1；ShieldShopLeft/Right 仅 biome 3；
///   Pike 0/2/3/5；ChangeRuler 2；ChangeItem 3/5；Workshop 0/1/2/5。
/// 因此本计划的槽位分配：
///   Europe(0)    : Ninja 7/8 + Berserker 12/13（ShieldShop 槽空闲）
///   Shogun(1)    : Berserker 12/13（原生 Ninja 7/8 保持）
///   DeadLands(2) : Ninja 7/8 + Berserker 12/13
///   Norse(3)     : Ninja 7/8（原生 Berserker 与 ShieldShop 保持，不覆盖）
///   Greece(5)    : Ninja 7/8 + Berserker 12/13（既有 mod 行为）
///   Egypt(6)     : Ninja 7/8 + Berserker 12/13（槽位空闲，不覆盖 Pike 9/10、
///                  ShopArtisan 15、JavelinShop 16）
/// 其它 biome 不扩张。狂战士 prefab 的 shopType=Pike，必须经 PayableSidedShop.Awake
/// 临时改写为 ShieldShop 才会自注册到 12/13；北欧因此不参与改写。
/// JavelinShop（槽位 16，无方向）在 2.5.0+ 的五个非埃及 PC 世界于 Castle.Level.Castle3 解锁。
///
/// Egypt 需要桌面版或支持 Pharaoh Lands 的 Android interop。
/// </summary>
internal static class WorldShopPlan
{
    internal const int EuropeBiomeIndex = 0;
    internal const int ShogunBiomeIndex = 1;
    internal const int DeadLandsBiomeIndex = 2;
    internal const int NorseBiomeIndex = 3;
    internal const int EgyptBiomeIndex = 6; // 2.4.0/2.4.3 interop 无此 BiomeHolder 成员。

    internal readonly struct Plan
    {
        internal readonly bool Ninja;
        internal readonly bool Berserker; // 通过 ShieldShop 12/13 槽位复用
        internal readonly bool Greece;    // 沿用既有希腊清理/额外池语义
        internal readonly bool Javelin;

        internal Plan(bool ninja, bool berserker, bool greece, bool javelin = false)
        {
            Ninja = ninja;
            Berserker = berserker;
            Greece = greece;
            Javelin = javelin;
        }

        internal bool Any => Ninja || Berserker || Javelin;
    }

    internal static Plan Get(int biomeIndex, int greeceBiomeIndex)
    {
#if KTC_GAME_250 || (ANDROID && KTC_GAME_248)
        const bool javelin = true;
#else
        const bool javelin = false;
#endif
        if (biomeIndex == greeceBiomeIndex) return new Plan(true, true, true, javelin: javelin);
        switch (biomeIndex)
        {
        case EuropeBiomeIndex:
        case DeadLandsBiomeIndex:
            return new Plan(true, true, false, javelin: javelin);
#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
        case EgyptBiomeIndex:
            return new Plan(true, true, false);
#endif
        case ShogunBiomeIndex:
            return new Plan(false, true, false, javelin: javelin);
        case NorseBiomeIndex:
            return new Plan(true, false, false, javelin: javelin);
        default:
            return default;
        }
    }
}
