namespace KingdomEnhancedMod;

/// <summary>
/// 坐骑扩展岛的纯策略表，提供新授予目标与物理岛/UI 索引翻译。
/// 新授予按稳定 definitionId 精确匹配，已授予定义由调用方按存档证据原址恢复。
/// </summary>
internal static class MountIslandSplitPolicy
{
    internal const int GreeceBiomeIndex = 5;
    internal const int EgyptBiomeIndex = 6;
    internal const int EgyptNativeUiCount = 7;
    internal const int EgyptTotalUiCount = 10;
    internal const int EgyptRequiredFileCapacity = 10;
    internal const int EgyptPrimaryLand = 7;
    internal const int EgyptSecondaryLand = 8;
    internal const int EgyptTertiaryLand = 9;

    internal static bool IsSupportedExtensionBiome(int biomeIndex)
    {
#if KTC_GAME_248 || KTC_GAME_250
        return biomeIndex == GreeceBiomeIndex || biomeIndex == EgyptBiomeIndex;
#else
        return biomeIndex == GreeceBiomeIndex;
#endif
    }

    internal static int GetRequiredFileCapacity(int biomeIndex) => biomeIndex switch
    {
        GreeceBiomeIndex => RequiredFileCapacity,
        EgyptBiomeIndex => EgyptRequiredFileCapacity,
        _ => 0
    };

    internal static int GetTargetLand(int biomeIndex, string definitionId)
    {
        if (biomeIndex == GreeceBiomeIndex) return GetTargetLand(definitionId);
        if (biomeIndex != EgyptBiomeIndex) return -1;
        switch (definitionId)
        {
            case "classic.bear":
            case "classic.griffin":
            case "classic.stag":
                return EgyptSecondaryLand;
            case "greece.hippocampus":
            case "greece.cerberus":
            case "greece.spider":
            case "greece.chariot":
            case "greece.pegasus":
            case "greece.donkey":
            case "greece.molossianhound":
            case "greece.chimera":
                return EgyptTertiaryLand;
        }
        return GetTargetLand(definitionId) switch
        {
            PrimaryLand => EgyptPrimaryLand,
            SecondaryLand when definitionId != "deadlands.grave" => EgyptSecondaryLand,
            _ => -1
        };
    }

    internal static bool IsExtensionLand(int biomeIndex, int land)
        => GetLandSlot(biomeIndex, land) >= 0;

    internal static int GetLandSlot(int biomeIndex, int land)
    {
        if (biomeIndex == EgyptBiomeIndex)
            return land >= EgyptPrimaryLand && land <= EgyptTertiaryLand ? land - EgyptPrimaryLand : -1;
        return biomeIndex == GreeceBiomeIndex && TryGetMapIndex(land, out int ui) ? ui - PrimaryUi : -1;
    }

    // Both profiles share the three artwork assets during Wave 1.
    internal static int SharedArtworkLand(int biomeIndex, int physicalLand) => GetLandSlot(biomeIndex, physicalLand) switch
    {
        0 => PrimaryLand,
        1 => SecondaryLand,
        2 => TertiaryLand,
        _ => -1
    };

    internal static bool TryGetMapIndex(int biomeIndex, int physical, out int ui)
    {
        if (biomeIndex == GreeceBiomeIndex) return TryGetMapIndex(physical, out ui);
        ui = biomeIndex == EgyptBiomeIndex && IsExtensionLand(biomeIndex, physical) ? physical : -1;
        return ui >= 0;
    }

    internal static bool TryGetPhysicalIndex(int biomeIndex, int ui, out int physical)
    {
        if (biomeIndex == GreeceBiomeIndex) return TryGetPhysicalIndex(ui, out physical);
        return TryGetMapIndex(biomeIndex, ui, out physical);
    }

    /// <summary>坐骑主岛（原物理 land11）：A 组（北境与樱林 8 条）的 new-grant 目标。</summary>
    internal const int PrimaryLand = 11;

    /// <summary>次级坐骑岛（物理 land13）：B 组（幽林与奇境 8 条）的 new-grant 目标。</summary>
    internal const int SecondaryLand = 13;

    /// <summary>埃及坐骑岛（物理 land14）：C 组（7 条）的 new-grant 目标。</summary>
    internal const int TertiaryLand = 14;

    /// <summary>文件/landData 至少需可寻址 0..14，即容量 ≥ 15。</summary>
    internal const int RequiredFileCapacity = 15;

    /// <summary>主岛对应总览 UI 索引（物理 11 → UI 10）。</summary>
    internal const int PrimaryUi = 10;

    /// <summary>次级岛对应总览 UI 索引（物理 13 → UI 11）。</summary>
    internal const int SecondaryUi = 11;

    /// <summary>埃及岛对应总览 UI 索引（物理 14 → UI 12）。</summary>
    internal const int TertiaryUi = 12;

    /// <summary>
    /// new-grant 目标岛：按稳定 definitionId 精确查表（大小写敏感）。
    /// 未知或 null 返回 -1（调用方不得据 -1 生成或投放任何东西）。
    /// </summary>
    internal static int GetTargetLand(string definitionId)
    {
        switch (definitionId)
        {
            // A 组：北境与樱林（8 条）→ PrimaryLand。
            case "norselands.gullinbursti":
            case "norselands.sleipnir":
            case "norselands.reindeer":
            case "norselands.catcart":
            case "norselands.kelpie":
            case "norselands.hrimfaxe":
            case "norselands.wolf": // SteedType=13：与 SecondaryLand 同值，必须按 Id 归主岛
            case "bamboo.kirin":
                return PrimaryLand;

            // B 组：幽林与奇境（8 条）→ SecondaryLand。
            case "woodlands.beetle":
            case "woodlands.golem":
            case "woodlands.gamigin":
            case "woodlands.mansion":
            case "swamp.eggsteed":
            case "deadlands.grave":
            case "santahouse.reindeer":
            case "anniversary.rainbowpony":
                return SecondaryLand;

            case "egypt.camel":
            case "egypt.crocodile":
            case "egypt.largeblackcat":
            case "egypt.scarab":
            case "egypt.scorpion":
            case "egypt.chariot":
            case "egypt.skeletonhorse":
                return TertiaryLand;

            default:
                return -1;
        }
    }

    /// <summary>是否为扩展岛（仅 11/13/14）。原生 0..10 与宫廷 12 均不属于扩展岛。</summary>
    internal static bool IsExtensionLand(int land) =>
        land == PrimaryLand || land == SecondaryLand || land == TertiaryLand;

    /// <summary>
    /// 物理岛 → 总览 UI 索引：仅 11→10、13→11、14→12。
    /// 其余（含原生 10→9）返回 false 且 ui=-1，交原生逻辑处理。
    /// </summary>
    internal static bool TryGetMapIndex(int physical, out int ui)
    {
        switch (physical)
        {
            case PrimaryLand:
                ui = PrimaryUi;
                return true;
            case SecondaryLand:
                ui = SecondaryUi;
                return true;
            case TertiaryLand:
                ui = TertiaryUi;
                return true;
            default:
                ui = -1;
                return false;
        }
    }

    /// <summary>
    /// 总览 UI 索引 → 物理岛：仅 10→11、11→13、12→14。
    /// 其余（含原生 UI9）返回 false 且 physical=-1。
    /// </summary>
    internal static bool TryGetPhysicalIndex(int ui, out int physical)
    {
        switch (ui)
        {
            case PrimaryUi:
                physical = PrimaryLand;
                return true;
            case SecondaryUi:
                physical = SecondaryLand;
                return true;
            case TertiaryUi:
                physical = TertiaryLand;
                return true;
            default:
                physical = -1;
                return false;
        }
    }
}
