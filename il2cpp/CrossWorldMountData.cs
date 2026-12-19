using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

/// <summary>
/// 跨世界坐骑：共用主干的数据与判定（纯逻辑，不引用 UnityEngine/interop，可离线单测）。
///
/// 结构（用户 2026-10-02 确认"一套共用接入 + 小型定义表"）：
/// - <see cref="CrossWorldMountCatalog"/>：按"获取场景"登记的原生定义数据（稳定 ID、原生
///   block/prefab 路径与对象名、LevelBlock 分组、祭坛回执关键字）。新增坐骑只加数据行；
///   价格/能力/持久化/联网全部继续由原组件执行，这里不复制魔法数字、不重写技能。
/// - <see cref="CrossWorldMountPolicy"/>：岛级判定（每定义独立），老岛不追插。
/// - <see cref="CrossWorldMountGrantState"/>：一次生成的授予事务（owner/Level 由 Runtime 绑定）。
/// - <see cref="MountMapPlan"/> + <see cref="MountMapLayoutPlan"/>：同源地图条目与"全部可达"布局。
/// </summary>
internal enum CrossWorldMountDecision
{
    /// <summary>不动关卡：未知状态、该定义已在他岛授予、或该岛并非新生成岛。</summary>
    Skip = 0,
    /// <summary>该岛已记录本定义（reign.landData 标记或岛内存档回执）：每次生成都补回地块。</summary>
    InjectOnly = 1,
    /// <summary>新生成岛且本战役该定义尚未授予：注入地块并在放置证实后写 native 标记。</summary>
    GrantAndInject = 2,
}

/// <summary>
/// 同一获取链的进阶/伴随 SteedType（原生保存可记录为这些类型）。定义行的 P1 形态与
/// 这些别名共享一条获取链，查询/恢复必须一并注册，否则升级后的存档读档会解析失败。
/// 路径来自 <c>SteedX.GetPrefabPath</c> 原生字面量（worker/out/steed-prefab-literals.txt）。
/// </summary>
internal readonly struct CrossWorldMountSteedAlias
{
    internal readonly int SteedTypeId;
    internal readonly string PrefabPath;

    internal CrossWorldMountSteedAlias(int steedTypeId, string prefabPath)
    {
        SteedTypeId = steedTypeId;
        PrefabPath = prefabPath;
    }
}

/// <summary>
/// 一条"跨世界坐骑获取场景"定义（数据行）。所有字段都是原生资源/元数据的直接引用，
/// 不做推断：路径与对象名来自离线解码，groupOne/Two 来自真实 LevelBlock 组件。
/// </summary>
internal sealed class CrossWorldMountDefinition
{
    /// <summary>稳定定义 ID（日志/回执/测试用；不落存档）。</summary>
    internal readonly string Id;
    /// <summary>原生 <c>SteedType</c> 值（landData.steedSpawns 写入用的唯一数值）。</summary>
    internal readonly int SteedTypeId;
    /// <summary>原生获取地块资源路径（Resources.Load，小写形状）。</summary>
    internal readonly string BlockResourcePath;
    /// <summary>原生地块 GameObject 名（LevelBlock 所在对象，身份校验用）。</summary>
    internal readonly string BlockObjectName;
    /// <summary>原生 LevelBlock 分组（身份校验用）。</summary>
    internal readonly int GroupOne;
    internal readonly int GroupTwo;
    /// <summary>原生祭坛/clone 对象名（岛内存档回执与生成后核实用）。</summary>
    internal readonly string ReceiptObjectName;
    /// <summary>存在同名资源时，存档记录有 prefabPath 就必须命中此完整路径。</summary>
    internal readonly string ReceiptPrefabPath;
    /// <summary>原生 SteedSpawn 设施名（operator-spawn-catalog 实测；证明地块内获取点身份）。</summary>
    internal readonly string FacilityName;
    /// <summary>原生坐骑 prefab 资源路径（SteedX.GetPrefabPath 字面量；跨 biome 依赖注册用）。</summary>
    internal readonly string SteedPrefabPath;
    /// <summary>同一获取链的进阶类型（P2 等）：读档恢复需要一并注册；无则为空数组。</summary>
    internal readonly CrossWorldMountSteedAlias[] Aliases;
    /// <summary>
    /// 原生 <c>BiomeObjectPools</c> 集合名（技能同步池的来源世界，如 "norselands"）：
    /// 该定义的坐骑技能引用的 Spit 预制体只在这些集合里有原生同步池定义。空 = 无需补池。
    /// </summary>
    internal readonly string PoolCollection;
    /// <summary>
    /// 历史固定分布表的岛槽位，仅用于对照旧定义。新授予由 <see cref="MountIslandSplitPolicy"/> 分组。
    /// </summary>
    internal readonly int IslandSlot;
    /// <summary>
    /// 变体覆盖（Kirin/Wolf 两例）：该 SteedType 在希腊原生查询表 <c>objectSteedTypePairs</c>
    /// 中**已存在指向别的世界变体的精确映射**（type6=Unicorn、type13=GreekWolf P1），
    /// 本定义不得写入共享表，也不能把原生"不同实例"当冲突拒绝；就绪判定只看本 prefab 资源
    /// 自身（只读解析），查询/生成适配统一在"已授予 scope"内经控制点做结果替换。
    /// </summary>
    internal readonly bool VariantOverride;
    /// <summary>Egypt's native prefab swaps redirect this classic type to the Greek variant.</summary>
    internal readonly bool KeepClassicPrefab;
    /// <summary>
    /// 新授予的活动资格（0 = 普通，无活动门）：非 0 时只在"当前原生活动挑战 id 等于本值
    /// 且活动处于激活态"时允许**新授予**（GrantAndInject）。已经授予的岛（marker/设施回执）
    /// 走 InjectOnly 重建、已付款/已拥有恢复、依赖注册与查询均不经过本门。
    /// </summary>
    internal readonly int SeasonalChallengeId;
    /// <summary>坐骑资源仅在部分游戏版本提供，缺失时停用本定义。</summary>
    internal readonly bool OptionalAssets;
    /// <summary>同一获取设施的另一种原生存档回执名。</summary>
    internal readonly string AltReceiptObjectName;

    internal CrossWorldMountDefinition(
        string id, int steedTypeId, string blockResourcePath, string blockObjectName,
        int groupOne, int groupTwo, string receiptObjectName, string facilityName,
        string steedPrefabPath, int islandSlot,
        CrossWorldMountSteedAlias[] aliases = null, string poolCollection = null,
        bool variantOverride = false, int seasonalChallengeId = 0, string receiptPrefabPath = null,
        bool optionalAssets = false, string altReceiptObjectName = null, bool keepClassicPrefab = false)
    {
        FacilityName = facilityName;
        SteedPrefabPath = steedPrefabPath;
        Aliases = aliases ?? Array.Empty<CrossWorldMountSteedAlias>();
        PoolCollection = poolCollection;
        IslandSlot = islandSlot;
        VariantOverride = variantOverride || keepClassicPrefab;
        KeepClassicPrefab = keepClassicPrefab;
        SeasonalChallengeId = seasonalChallengeId;
        Id = id;
        SteedTypeId = steedTypeId;
        BlockResourcePath = blockResourcePath;
        BlockObjectName = blockObjectName;
        GroupOne = groupOne;
        GroupTwo = groupTwo;
        ReceiptObjectName = receiptObjectName;
        ReceiptPrefabPath = receiptPrefabPath;
        OptionalAssets = optionalAssets;
        AltReceiptObjectName = altReceiptObjectName;
    }

    /// <summary>
    /// 存档文本（prefabPath/name/hierarchyPath）是否精确指向本定义的获取设施：
    /// 取最后一段路径、去掉 Unity "(Clone)" 后缀后按序数大小写不敏感全等比较——
    /// 不用 substring（避免 trade_routes 变体/同名后缀误判成归属证据）。
    /// </summary>
    internal bool ReceiptMatches(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        int slash = value.LastIndexOf('/');
        string leaf = (slash >= 0 ? value.Substring(slash + 1) : value).Trim();
        const string cloneSuffix = "(Clone)";
        if (leaf.EndsWith(cloneSuffix, StringComparison.Ordinal))
            leaf = leaf.Substring(0, leaf.Length - cloneSuffix.Length).TrimEnd();
        return string.Equals(leaf, ReceiptObjectName, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(AltReceiptObjectName)
                && string.Equals(leaf, AltReceiptObjectName, StringComparison.OrdinalIgnoreCase));
    }

    internal bool ReceiptRecordMatches(string prefabPath, string name, string hierarchyPath)
    {
        if (!string.IsNullOrEmpty(ReceiptPrefabPath) && !string.IsNullOrWhiteSpace(prefabPath))
            return string.Equals(prefabPath.Trim().Replace('\\', '/'), ReceiptPrefabPath,
                StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(AltReceiptObjectName) && ReceiptMatches(prefabPath));

        return ReceiptMatches(prefabPath) || ReceiptMatches(name) || ReceiptMatches(hierarchyPath);
    }
}

/// <summary>
/// 定义表。只登记"有完整原生获取场景证据"的定义：地块路径/对象名/分组来自 operator 只读实测
/// （operator-block-catalog.json），SteedSpawn 设施与 SteedType 来自真实引用解出
/// （runtime-r4/evidence-block-facilities.json），prefab 路径来自 <c>SteedX.GetPrefabPath</c> 字面量。
/// 新增坐骑只加数据行；技能/池依赖由 <c>CrossWorldMountDependencies</c> 沿定义闭包自动解析。
/// </summary>
internal static class CrossWorldMountCatalog
{
    /// <summary>
    /// 已登记定义（全部来自 operator 只读实测：block 路径/GO/分组来自 operator-block-catalog.json，
    /// SteedSpawn 设施与 SteedType 来自 operator-spawn-catalog.json，prefab 路径来自
    /// SteedX.GetPrefabPath 字面量与 steed-resource-paths.json 的实测资源名）。
    /// 希腊扩展岛沿用原有 23 条定义，埃及扩展岛另用末尾 11 条经典和希腊定义。2 条为变体覆盖
    /// （norselands.wolf type13/17、bamboo.kirin type6 —— 希腊原生表已有同类型别的世界变体，
    /// 只做已授予 scope 内的查询/生成结果适配，不写共享表、不覆盖原生值）。
    /// 新授予活动门：仅 anniversary.rainbowpony 携带 SeasonalChallengeId=10（原生 Anniversary 活动
    /// 激活才允许新授予，见 <c>CrossWorldMountRuntime.SeasonalGrantAllowed</c>）；其余 22 条为普通
    /// 新授予。santahouse.reindeer 是用户 2026-10-02 授权的新增 Greek 普通获取点，不代表当前 native
    /// 已证无条件活动入口。
    /// </summary>
    internal static readonly CrossWorldMountDefinition[] Definitions =
    {
        // 北欧（Norselands）：设施→类型由 runtime-r4/evidence-block-facilities.json 真实引用解出。
        Def("norselands.gullinbursti", 21, "prefabs/blockprefabs/norselands/steed gullingursti_norselands_blocks",
            "Steed Gullingursti_Norselands_Blocks", 76, 35, "BoarAltar_norselands", "Prefabs/Steeds/Gullinbursti", 2),
        Def("norselands.sleipnir", 22, "prefabs/blockprefabs/norselands/steed sleipnir_norselands_blocks",
            "Steed Sleipnir_Norselands_Blocks", 77, 35, "SleipnirTree_norselands", "Prefabs/Steeds/Sleipnir", 3,
            poolCollection: "norselands"),
        Def("norselands.reindeer", 23, "prefabs/blockprefabs/norselands/steed reindeer_norselands_blocks",
            "Steed Reindeer_Norselands_Blocks", 83, 35, "Reindeer_area_norselands", "Prefabs/Steeds/Reindeer_Norselands", 4,
            aliases: new[] { Alias(28, "Prefabs/Steeds/Reindeer_norselands P2") }),
        // 地块名为 Freya，引用解出的设施是 CatCartArch_norselands（即猫车 type24），不是 Freya 坐骑。
        Def("norselands.catcart", 24, "prefabs/blockprefabs/norselands/steed freya_norselands_blocks",
            "Steed Freya_Norselands_Blocks", 79, 35, "CatCartArch_norselands", "Prefabs/Steeds/Catcart_norselands", 5),
        Def("norselands.kelpie", 25, "prefabs/blockprefabs/norselands/steed kelpie_norselands_blocks",
            "Steed Kelpie_Norselands_Blocks", 80, 35, "KelpiePool_norselands", "Prefabs/Steeds/Kelpie", 6,
            aliases: new[] { Alias(27, "Prefabs/Steeds/Kelpie P2") }, poolCollection: "norselands"),
        Def("norselands.hrimfaxe", 26, "prefabs/blockprefabs/norselands/steed hrimfaxe_norselands_blocks",
            "Steed Hrimfaxe_Norselands_Blocks", 78, 35, "Horse_DayNight_area_norselands", "Prefabs/Steeds/Horse DayNight_norselands", 2),
        // 普通北欧第六岛狼（Norselands_Land_SIX group81 min1/max1 → WolfRock_norselands → Steed112476/
        // type13，3宝石+8币由原组件执行；证据 wolf-factcheck/evidence-summary.json）。
        // 与 Dire/Greek 的 type13 变体（112477，仅 WolfAttack）不同：本 prefab 带 BuffUnits97747
        // （10秒 DamageInvulnerability、冷却30、手动攻击触发、局部 x±5/y0..3 Citizens/Tools），
        // 全部原样保留。希腊表 type13/type17 已有原生映射 → 变体覆盖，不写共享表。
        // 旧资源 "Wolf Norselands P1"(95552) 不是当前普通北欧第六岛所用，不登记。
        Def("norselands.wolf", 13, "prefabs/blockprefabs/norselands/steed wolf_norselands_blocks",
            "Steed Wolf_Norselands_Blocks", 81, 35, "WolfRock_norselands", "Prefabs/Steeds/Wolf_norselands", 6,
            aliases: new[] { Alias(17, "Prefabs/Steeds/Wolf Norselands P2") }, variantOverride: true),
        // 其他世界（希腊 BiomeSpecificAssets 无这些类型）。
        Def("woodlands.beetle", 14, "prefabs/blockprefabs/steed beetle_blocks",
            "Steed Beetle_Blocks", 64, 35, "BeetleHouse", "Prefabs/Steeds/Beetle", 3,
            poolCollection: "deadlands"),
        Def("woodlands.golem", 15, "prefabs/blockprefabs/steed golem_blocks",
            "Steed Golem_Blocks", 65, 35, "GolemHouse", "Prefabs/Steeds/Golem", 4,
            poolCollection: "deadlands"),
        Def("woodlands.gamigin", 16, "prefabs/blockprefabs/steed gamigin_blocks",
            "Steed Gamigin_Blocks", 66, 35, "GamiginHouse", "Prefabs/Steeds/Gamigin", 5),
        // 三条路径修正为原生 GetPrefabPath 字面量（原 Swamp Egg/Mansion/Warhorse 资源不存在，
        // 见 astra-review/runtime-r4/report.md §2 与 operator-verification/steed-resource-paths.json）。
        Def("swamp.eggsteed", 2, "prefabs/blockprefabs/steed swamp_blocks",
            "Steed Swamp_Blocks", 48, 35, "Egg", "Prefabs/Steeds/Lizard", 6,
            receiptPrefabPath: "Prefabs/Environment/MountAreas/Egg"),
        Def("woodlands.mansion", 4, "prefabs/blockprefabs/steed mansion_blocks",
            "Steed Mansion_Blocks", 39, 0, "Mansion", "Prefabs/Steeds/Spookyhorse", 2),
        Def("deadlands.grave", 7, "prefabs/blockprefabs/steed grave_blocks",
            "Steed Grave_Blocks", 25, 35, "King Grave", "Prefabs/Steeds/Warhorse P1", 3,
            aliases: new[] { Alias(19, "Prefabs/Steeds/Warhorse P2") }),
        // Santa/type3：SantaHouse_Blocks 的活动 SteedSpawn 指向 89244/Reindeer（block-hierarchy.json
        // 实测 steeds=[89244]）。用户 2026-10-02 明确授权：这是**本 Mod 新增的 Greek 普通特色获取点
        // 规则**（不是当前 native 已证的无条件活动入口），保留整块原生场景内部解锁/价格；不猜测
        // 12 月或其他外层日期资格。因此数据行为普通新授予（SeasonalChallengeId=0），不设活动门。
        Def("santahouse.reindeer", 3, "prefabs/blockprefabs/santahouse_blocks",
            "SantaHouse_Blocks", 40, 35, "Santa House", "Prefabs/Steeds/Reindeer", 5),
        // Birthday/type38：多阶段原生链（PayableUpgrade + CerberusPuzzle → nextPrefab →
        // Steed_BirthdayParty_Activated 的 SteedSpawn117609 → 112486/Rainbow Pony）。整块注入，
        // 不直接生成最终坐骑；谜题/升级条件保留原生组件执行。
        // 新授予复用原生活动资格（Anniversary id10）：ChallengeHolder.Inst.ChallengeDataForID(10)
        // 有效 + id==10 + isSeasonalEvent + SeasonalEventManager.IsEventActive(data)（见
        // CrossWorldMountRuntime.SeasonalGrantAllowed）。已授予/已付款恢复不受活动到期影响；
        // 固定岛生成后活动晚激活不补发、不重生成、不改旧存档。
        Def("anniversary.rainbowpony", 38, "prefabs/blockprefabs/seasonal/anniversary/steed birthday_blocks",
            "Steed Birthday_Blocks", 153, 35, "Steed_BirthdayParty_Abandoned", "Prefabs/Steeds/Rainbow Pony", 6,
            seasonalChallengeId: 10),
        // 樱花树（Bamboo 世界的 type6 物种，用户 canonical：共享物种只投一个获取点，选 Kirin 保留
        // 外世界特色）。普通非季节块 prefabs/blockprefabs/steed sakura_blocks / GO Steed Sakura_Blocks /
        // LevelBlock95765 group24，子层 BlossomTree(GO25083) 直接挂 SteedSpawn95695：steeds=[Unicorn87019]、
        // 4宝石。原生 Bamboo 靠 Unicorn→Kirin 的 biome swap 兑现该物种；Greek 无此 swap，
        // 且设施恢复不保存 steeds 数组 → 由依赖层的已授予 scope 在 SpawnSteed 生成点统一选择 Kirin。
        // 希腊表 type6 已有 Unicorn 精确键 → 变体覆盖，不写共享表。技能（DropCoinsSteedAbility
        // 45秒/3币）与外观资源全部原样保留。
        Def("bamboo.kirin", 6, "prefabs/blockprefabs/steed sakura_blocks",
            "Steed Sakura_Blocks", 24, 35, "BlossomTree", "Prefabs/Steeds/Kirin", 4,
            variantOverride: true),
        Def("egypt.camel", 39, "prefabs/blockprefabs/egypt/steeds/steed_camel_egypt_blocks",
            "Steed_Camel_Egypt_Blocks", 163, 0, "Steed_Camel_Egypt", "Prefabs/Steeds/Egypt/camel egypt", 2,
            optionalAssets: true),
        Def("egypt.crocodile", 40, "prefabs/blockprefabs/egypt/steeds/steed_crocodile_egypt_blocks",
            "Steed_Crocodile_Egypt_Blocks", 164, 0, "Steed_Crocodile_Egypt", "Prefabs/Steeds/Egypt/crocodile", 3,
            optionalAssets: true),
        Def("egypt.largeblackcat", 41, "prefabs/blockprefabs/egypt/steeds/steed_largeblackcat_egypt_blocks",
            "Steed_LargeBlackCat_Egypt_Blocks", 165, 0, "Steed_LargeBlackCat_Tree2_Egypt", "Prefabs/Steeds/Egypt/largeblackcat egypt", 4,
            optionalAssets: true),
        Def("egypt.scarab", 42, "prefabs/blockprefabs/egypt/steeds/steed_scarab_egypt_blocks",
            "Steed_Scarab_Egypt_Blocks", 166, 0, "Steed_Scarab_Egypt", "Prefabs/Steeds/Egypt/scarab_egypt", 5,
            optionalAssets: true),
        Def("egypt.scorpion", 43, "prefabs/blockprefabs/egypt/steeds/steed_scorpion_egypt_blocks",
            "Steed_Scorpion_Egypt_Blocks", 167, 0, "Steed_Scorpion_BlockedCaveEntranceComplete_Egypt", "Prefabs/Steeds/Egypt/scorpion_egypt", 6,
            optionalAssets: true, altReceiptObjectName: "Steed_Scorpion_BlockedCaveEntranceComplete_Egypt_Completed"),
        Def("egypt.chariot", 44, "prefabs/blockprefabs/egypt/steeds/steed_chariot_egypt_blocks",
            "Steed_Chariot_Egypt_Blocks", 168, 0, "Steed_Chariot_Egypt", "Prefabs/Steeds/Egypt/chariot egypt", 2,
            optionalAssets: true),
        Def("egypt.skeletonhorse", 45, "prefabs/blockprefabs/egypt/steeds/steed_skeletonhorse_egypt_blocks",
            "Steed_SkeletonHorse_Egypt_Blocks", 169, 0, "Steed_SkeletonHorse_Egypt", "Prefabs/Steeds/Egypt/skeleton horse stamina egypt", 3,
            optionalAssets: true),

        // Mac 2.4.7 resources.assets: LevelBlock groups and SteedSpawn references checked on the actual blocks.
        Def("classic.bear", 0, "prefabs/blockprefabs/steed cave_blocks",
            "Steed Cave_Blocks", 23, 35, "Bearcave", "Prefabs/Steeds/Bear", 0, keepClassicPrefab: true),
        Def("classic.griffin", 1, "prefabs/blockprefabs/steed griffin_blocks",
            "Steed Griffin_Blocks", 52, 35, "MountAreaGriffin", "Prefabs/Steeds/Griffin P1", 0,
            aliases: new[] { Alias(18, "Prefabs/Steeds/Griffin P2") }, keepClassicPrefab: true),
        Def("classic.stag", 5, "prefabs/blockprefabs/steed waterfall_blocks",
            "Steed Waterfall_Blocks", 26, 35, "Waterfall", "Prefabs/Steeds/Stag", 0,
            aliases: new[] { Alias(20, "Prefabs/Steeds/Stag P2") }, keepClassicPrefab: true),

        Def("greece.hippocampus", 29, "prefabs/blockprefabs/greece/steed_hippocampus_greece_blocks",
            "Steed_Hippocampus_Greece_Blocks", 94, 35, "FishingSpot_Greece", "Prefabs/Steeds/Greece/Hippocampus Greece", 0,
            optionalAssets: true, receiptPrefabPath: "Prefabs/Environment/MountAreas/Greece/Steed_Hippocampus_FishingSpot_Greece"),
        Def("greece.cerberus", 30, "prefabs/blockprefabs/greece/steed_cerberus_greece_blocks",
            "Steed_Cerberus_Greece_Blocks", 93, 35, "Steed_Cerberus_Underworld_Greece", "Prefabs/Steeds/Greece/Cerberus Greece", 0,
            optionalAssets: true, poolCollection: "greece"),
        Def("greece.spider", 31, "prefabs/blockprefabs/greece/steed_spider_greece_blocks",
            "Steed_Spider_Greece_Blocks", 97, 35, "WebbedTrees_Greece", "Prefabs/Steeds/Greece/Spider Greece", 0,
            optionalAssets: true, poolCollection: "greece", receiptPrefabPath: "Prefabs/Environment/MountAreas/Greece/Steed_Spider_WebbedTrees_Greece"),
        Def("greece.chariot", 32, "prefabs/blockprefabs/greece/steed_chariot_greece_blocks",
            "Steed_Chariot_Greece_Blocks", 96, 35, "ChariotStatue_Greece", "Prefabs/Steeds/Greece/Chariot Day Greece", 0,
            aliases: new[] { Alias(33, "Prefabs/Steeds/Greece/Chariot Night Greece") },
            optionalAssets: true, receiptPrefabPath: "Prefabs/Environment/MountAreas/Greece/Steed_Chariot_Statue_Greece"),
        Def("greece.pegasus", 34, "prefabs/blockprefabs/greece/steed_pegasus_greece_blocks",
            "Steed_Pegasus_Greece_Blocks", 98, 35, "PegasusStatue_Greece", "Prefabs/Steeds/Greece/Pegasus Greece", 0,
            optionalAssets: true, receiptPrefabPath: "Prefabs/Environment/MountAreas/Greece/Steed_Pegasus_Statue_Greece"),
        // The standalone Trade Routes block uses group 85 (Market), and contains no Greed marketplace.
        Def("greece.donkey", 35, "prefabs/blockprefabs/greece/steed_donkey_greece_blocks trade routes",
            "Steed_Donkey_Greece_Blocks Trade Routes", 85, 35, "Steed_Donkey_Marketplace_Greece Trade Routes",
            "Prefabs/Steeds/Greece/Donkey Greece", 0, optionalAssets: true, poolCollection: "greece"),
        Def("greece.molossianhound", 36, "prefabs/blockprefabs/greece/steed_molossianhound_greece_blocks",
            "Steed_MolossianHound_Greece_Blocks", 92, 35, "HouseRuin_Greece", "Prefabs/Steeds/Greece/Molossian Hound Greece", 0,
            optionalAssets: true, receiptPrefabPath: "Prefabs/Environment/MountAreas/Greece/Steed_Molossian_Hound_HouseRuin_Greece"),
        Def("greece.chimera", 37, "prefabs/blockprefabs/greece/steed_chimera_greece_blocks",
            "Steed_Chimera_Greece_Blocks", 95, 35, "BlockedCaveEntrance_Greece", "Prefabs/Steeds/Greece/Chimera Greece", 0,
            optionalAssets: true, variantOverride: true,
            receiptPrefabPath: "Prefabs/Environment/MountAreas/Greece/Steed_Chimera_BlockedCaveEntrance_Greece",
            altReceiptObjectName: "Steed_Chimera_BlockedCaveEntranceComplete_Greece"),
    };

    private static CrossWorldMountDefinition Def(string id, int steedTypeId, string blockPath, string blockObject,
        int groupOne, int groupTwo, string facility, string steedPrefabPath, int islandSlot,
        CrossWorldMountSteedAlias[] aliases = null, string poolCollection = null, bool variantOverride = false,
        int seasonalChallengeId = 0, string receiptPrefabPath = null,
        bool optionalAssets = false, string altReceiptObjectName = null, bool keepClassicPrefab = false)
        => new CrossWorldMountDefinition(id, steedTypeId, blockPath, blockObject, groupOne, groupTwo,
            facility, facility, steedPrefabPath, islandSlot, aliases, poolCollection, variantOverride,
            seasonalChallengeId, receiptPrefabPath, optionalAssets, altReceiptObjectName, keepClassicPrefab);

    private static CrossWorldMountSteedAlias Alias(int steedTypeId, string prefabPath)
        => new CrossWorldMountSteedAlias(steedTypeId, prefabPath);

    internal static CrossWorldMountDefinition BySteedType(int steedTypeId)
    {
        for (int i = 0; i < Definitions.Length; i++)
            if (Definitions[i].SteedTypeId == steedTypeId) return Definitions[i];
        return null;
    }

    /// <summary>该 landData.steedSpawns 数组是否已含任一定义（用于按岛计数与分配）。</summary>
    internal static bool ArrayContainsAny(int[] steedSpawns)
    {
        if (steedSpawns == null) return false;
        for (int i = 0; i < steedSpawns.Length; i++)
            if (BySteedType(steedSpawns[i]) != null) return true;
        return false;
    }
}

internal static class CrossWorldMountSync
{
    internal const byte ProtocolVersion = 1;
    internal const int PlayerOne = 1;
    internal const byte KindRequest = 1;
    internal const byte KindSnapshot = 2;
    internal const byte KindAck = 3;
    internal const byte FlagActive = 1;
    internal const float RetrySeconds = 2.0f;
    internal const float KeepaliveSeconds = 5.0f;
    internal const float SendBackoffSeconds = 0.5f;

    private const int RequestBytes = 5;
    private const int SnapshotBytes = 15;
    private const int AckBytes = 9;
    private static readonly Dictionary<string, int> VariantBits = BuildVariantBits();

    private static Dictionary<string, int> BuildVariantBits()
    {
        var bits = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (CrossWorldMountDefinition definition in CrossWorldMountCatalog.Definitions)
        {
            if (!definition.VariantOverride) continue;
            if (bits.Count == 32) throw new InvalidOperationException("Cross-world mount variant mask exceeds 32 bits.");
            bits.Add(definition.Id, bits.Count);
        }
        return bits;
    }

    internal static int GetVariantBitIndex(string definitionId)
        => definitionId != null && VariantBits.TryGetValue(definitionId, out int bit) ? bit : -1;

    internal static void SetVariantGranted(ref uint mask, string definitionId)
    {
        int bit = GetVariantBitIndex(definitionId);
        if (bit >= 0) mask |= 1u << bit;
    }

    internal static bool IsVariantGranted(uint mask, string definitionId)
    {
        int bit = GetVariantBitIndex(definitionId);
        return bit >= 0 && (mask & (1u << bit)) != 0;
    }

    internal static bool TryResolveReconcileTypeId(int currentTypeId, short netId, int biomeIndex,
        bool scopeActive, uint grantedMask, Func<int, short> typeToCode, out int targetTypeId)
    {
        targetTypeId = -1;
        if (!scopeActive) return false;

        const int p1DefaultTypeId = 8;
        bool canRecoverFromNetId = currentTypeId == p1DefaultTypeId && netId != -1 && typeToCode != null;
        bool Matches(int candidateType) => candidateType == currentTypeId
            || (canRecoverFromNetId && typeToCode(candidateType) == netId);

        foreach (CrossWorldMountDefinition definition in CrossWorldMountCatalog.Definitions)
        {
            if (!definition.VariantOverride || !CrossWorldMountPolicy.IsDefinitionAvailableInBiome(biomeIndex, definition)
                || !IsVariantGranted(grantedMask, definition.Id)) continue;

            if (Matches(definition.SteedTypeId))
            {
                targetTypeId = definition.SteedTypeId;
                return true;
            }
            foreach (CrossWorldMountSteedAlias alias in definition.Aliases)
            {
                if (!Matches(alias.SteedTypeId)) continue;
                targetTypeId = alias.SteedTypeId;
                return true;
            }
        }
        return false;
    }

    internal static bool ShouldReconcileClientVariant(bool scopeActive, bool variantGranted, bool matchesTarget)
        => scopeActive && variantGranted && !matchesTarget;

    internal sealed class Engine
    {
        internal delegate bool SendDelegate(byte kind, ReadOnlySpan<byte> payload);

        private enum Role { None, Host, Client }

        private Role _role;
        private int _peerGeneration;
        private uint _nextNonce, _clientNonce;
        private bool _hasClientNonce;

        private uint _nextHostRevision = 1;
        private uint _hostRevision, _ackedRevision, _hostGrantedMask;
        private int _hostBiomeIndex = -1;
        private bool _hostActive, _sendDue;
        private float _nextSendTime;

        private uint _receivedRevision, _clientGrantedMask;
        private int _clientBiomeIndex = -1;
        private bool _hasSnapshot, _clientActive, _pendingAck;
        private bool _clientNeedsReconcile;
        private float _nextRequestTime;

        internal Engine(uint initialNonce = 1) => _nextNonce = initialNonce == 0 ? 1u : initialNonce;

        internal void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> payload)
        {
            if (playerId != PlayerOne || generation != _peerGeneration || _role == Role.None
                || payload.Length < RequestBytes || payload[0] != ProtocolVersion) return;

            uint nonce = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(1));
            if (nonce == 0) return;

            if (kind == KindRequest && _role == Role.Host && payload.Length == RequestBytes)
            {
                _hasClientNonce = true;
                _clientNonce = nonce;
                _ackedRevision = 0;
                _sendDue = true;
                _nextSendTime = 0f;
                return;
            }

            if (!_hasClientNonce || nonce != _clientNonce || payload.Length < AckBytes) return;
            uint revision = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(5));
            if (revision == 0) return;

            if (kind == KindAck && _role == Role.Host && payload.Length == AckBytes)
            {
                if (revision > _ackedRevision && revision <= _hostRevision) _ackedRevision = revision;
                return;
            }

            if (kind != KindSnapshot || _role != Role.Client || payload.Length != SnapshotBytes
                || revision < _receivedRevision) return;

            byte biomeIndex = payload[9];
            byte flags = payload[10];
            bool active = (flags & FlagActive) != 0;
            if ((flags & ~FlagActive) != 0 || (active && biomeIndex == byte.MaxValue)) return;

            _pendingAck = true;
            if (revision == _receivedRevision) return;
            uint grantedMask = active ? BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(11)) : 0u;
            if (active && (!_hasSnapshot || biomeIndex != _clientBiomeIndex || grantedMask != _clientGrantedMask))
                _clientNeedsReconcile = true;
            _hasSnapshot = true;
            _receivedRevision = revision;
            _clientActive = active;
            _clientBiomeIndex = active ? biomeIndex : -1;
            _clientGrantedMask = grantedMask;
        }

        internal void HostTick(float now, bool onlineHost, int peerGeneration, bool active, int biomeIndex,
            uint grantedMask, SendDelegate send)
        {
            if (!onlineHost || peerGeneration <= 0)
            {
                Reset();
                return;
            }
            if (_role != Role.Host || peerGeneration != _peerGeneration)
            {
                ResetPeerState();
                _role = Role.Host;
                _peerGeneration = peerGeneration;
            }

            // 255 is the wire sentinel for an inactive snapshot.
            if (biomeIndex is < 0 or >= byte.MaxValue) active = false;
            if (!active)
            {
                biomeIndex = -1;
                grantedMask = 0u;
            }
            if (_hostRevision == 0 || active != _hostActive || biomeIndex != _hostBiomeIndex
                || grantedMask != _hostGrantedMask)
            {
                _hostActive = active;
                _hostBiomeIndex = biomeIndex;
                _hostGrantedMask = grantedMask;
                _hostRevision = _nextHostRevision;
                _nextHostRevision = NextNonZero(_nextHostRevision);
                _ackedRevision = 0;
                _sendDue = true;
                _nextSendTime = 0f;
            }

            if (now + RetrySeconds < _nextSendTime) _nextSendTime = now;
            if (!_hasClientNonce || (!_sendDue && _ackedRevision == _hostRevision) || now < _nextSendTime) return;

            Span<byte> packet = stackalloc byte[SnapshotBytes];
            WriteNonce(packet);
            BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(5), _hostRevision);
            packet[9] = active ? (byte)biomeIndex : byte.MaxValue;
            packet[10] = active ? FlagActive : (byte)0;
            BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(11), grantedMask);
            bool sent = send(KindSnapshot, packet);
            _sendDue = !sent;
            _nextSendTime = now + (sent ? RetrySeconds : SendBackoffSeconds);
        }

        internal void ClientTick(float now, bool onlineClient, int peerGeneration, SendDelegate send)
        {
            if (!onlineClient || peerGeneration <= 0)
            {
                Reset();
                return;
            }
            if (_role != Role.Client || peerGeneration != _peerGeneration)
            {
                ResetPeerState();
                _role = Role.Client;
                _peerGeneration = peerGeneration;
                _clientNonce = _nextNonce;
                _nextNonce = NextNonZero(_nextNonce);
                _hasClientNonce = true;
            }

            if (_pendingAck)
            {
                Span<byte> ack = stackalloc byte[AckBytes];
                WriteNonce(ack);
                BinaryPrimitives.WriteUInt32LittleEndian(ack.Slice(5), _receivedRevision);
                if (send(KindAck, ack)) _pendingAck = false;
            }

            float interval = _hasSnapshot ? KeepaliveSeconds : RetrySeconds;
            if (now + interval < _nextRequestTime) _nextRequestTime = now;
            if (now < _nextRequestTime) return;

            Span<byte> request = stackalloc byte[RequestBytes];
            WriteNonce(request);
            bool sent = send(KindRequest, request);
            _nextRequestTime = now + (sent ? interval : SendBackoffSeconds);
        }

        private void WriteNonce(Span<byte> packet)
        {
            packet[0] = ProtocolVersion;
            BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(1), _clientNonce);
        }

        private static uint NextNonZero(uint value) => value == uint.MaxValue ? 1u : value + 1u;

        internal void OnBindingInvalidated(int playerId, int generation)
        {
            if (playerId == PlayerOne && generation == _peerGeneration) ResetPeerState();
        }

        internal void Reset() => ResetPeerState();

        private void ResetPeerState()
        {
            _role = Role.None;
            _peerGeneration = 0;
            _hasClientNonce = false;
            _clientNonce = 0;
            _hostRevision = _ackedRevision = _hostGrantedMask = 0;
            _hostBiomeIndex = -1;
            _hostActive = _sendDue = false;
            _nextSendTime = 0f;
            _receivedRevision = _clientGrantedMask = 0;
            _clientBiomeIndex = -1;
            _hasSnapshot = _clientActive = _pendingAck = false;
            _clientNeedsReconcile = false;
            _nextRequestTime = 0f;
        }

        internal bool ClientNeedsReconcile => _clientNeedsReconcile;
        internal uint ClientGrantedMask => _hasSnapshot && _clientActive ? _clientGrantedMask : 0u;

        internal void ClearClientReconcile() => _clientNeedsReconcile = false;

        internal bool ClientIsActiveForBiome(int biomeIndex)
            => _hasSnapshot && _clientActive && _clientBiomeIndex == biomeIndex;

        internal bool ClientHasGrantedVariant(int biomeIndex, string definitionId)
            => ClientIsActiveForBiome(biomeIndex) && IsVariantGranted(_clientGrantedMask, definitionId);
    }
}

/// <summary>当前岛的原生信号快照（由 Runtime 从 CampaignSaveData/IslandSaveData 读取）。</summary>
internal readonly struct CrossWorldMountIslandState
{
    internal readonly bool LandValid;
    /// <summary>landData[land].steedSpawns 已含"本定义"的坐骑值。</summary>
    internal readonly bool MarkerOnIsland;
    /// <summary>本 reign 任一 land 的 steedSpawns 已含"本定义"的坐骑值。</summary>
    internal readonly bool MarkerInCampaign;
    internal readonly bool IslandVisited;
    /// <summary>本岛存档 objects 中存在本定义的获取设施回执（原生持久化，标记被覆盖时的兜底）。</summary>
    internal readonly bool ReceiptOnIsland;
    internal readonly double LastPlayedDays;
    /// <summary>本岛已登记的定义数（用于多定义的稳定分布）。</summary>
    internal readonly int GrantedDefinitionCount;
    /// <summary>本战役（_islands 全槽 + 当前 reign markers）已有本定义回执/标记：禁止新授予。</summary>
    internal readonly bool ReceiptInCampaign;
    /// <summary>campaign 级证据（_islands 槽 + 本岛 receipt）本轮完整可读；false = unknown，拒新授予。</summary>
    internal readonly bool CampaignEvidenceReadable;

    internal CrossWorldMountIslandState(
        bool landValid, bool markerOnIsland, bool markerInCampaign, bool islandVisited,
        bool receiptOnIsland, double lastPlayedDays, int grantedDefinitionCount,
        bool receiptInCampaign = false, bool campaignEvidenceReadable = false)
    {
        LandValid = landValid;
        MarkerOnIsland = markerOnIsland;
        MarkerInCampaign = markerInCampaign;
        IslandVisited = islandVisited;
        ReceiptOnIsland = receiptOnIsland;
        LastPlayedDays = lastPlayedDays;
        GrantedDefinitionCount = grantedDefinitionCount;
        ReceiptInCampaign = receiptInCampaign;
        CampaignEvidenceReadable = campaignEvidenceReadable;
    }
}

internal static class CrossWorldMountPolicy
{
    /// <summary>
    /// 授予/注入判定（每定义一次，顺序即优先级）：
    /// 1. land 无效 → Skip（fail-closed）；
    /// 2. 本岛已有本定义标记或原生回执 → InjectOnly（读档重建时补回地块）；
    /// 3. 本战役（当前 reign markers 或 _islands 全槽 receipt）已授予本定义 → Skip（一战役一次，原生记录驱动）；
    /// 4. campaign 级证据本轮不可读（unknown）→ Skip（**不得新授予**；本岛恢复已在 2. 处置）；
    /// 5. 该岛已访问过 / lastPlayedTimeDays &gt; 0 → Skip（老岛不追插/不重排）；
    /// 6. 其余（新生成岛且该定义从未授予）→ GrantAndInject。
    /// </summary>
    internal static CrossWorldMountDecision Decide(in CrossWorldMountIslandState state)
    {
        if (!state.LandValid) return CrossWorldMountDecision.Skip;
        if (state.MarkerOnIsland || state.ReceiptOnIsland) return CrossWorldMountDecision.InjectOnly;
        if (state.MarkerInCampaign || state.ReceiptInCampaign) return CrossWorldMountDecision.Skip;
        if (!state.CampaignEvidenceReadable) return CrossWorldMountDecision.Skip;
        if (state.IslandVisited) return CrossWorldMountDecision.Skip;
        if (state.LastPlayedDays > 0d) return CrossWorldMountDecision.Skip;
        return CrossWorldMountDecision.GrantAndInject;
    }

    /// <summary>Only a live, rechecked generation-frame operand can identify this transition's map time.</summary>
    internal static CrossWorldMountDecision DecideWithCurrentTransitionTime(
        in CrossWorldMountIslandState state, in MountIslandCurrentTransitionTime time)
    {
        if (!state.LandValid) return CrossWorldMountDecision.Skip;
        if (state.MarkerOnIsland || state.ReceiptOnIsland) return CrossWorldMountDecision.InjectOnly;
        if (state.MarkerInCampaign || state.ReceiptInCampaign || !state.CampaignEvidenceReadable
            || state.IslandVisited) return CrossWorldMountDecision.Skip;
        if (!time.IsCurrent || double.IsNaN(state.LastPlayedDays) || double.IsInfinity(state.LastPlayedDays)
            || state.LastPlayedDays < 0d) return CrossWorldMountDecision.Skip;
        return CrossWorldMountDecision.GrantAndInject;
    }

    /// <summary>
    /// new-grant 目标岛按稳定 definitionId 由 <see cref="MountIslandSplitPolicy"/> 精确分组。
    /// A 组(8)→land11、B 组(8)→land13、C 组(7)→land14。未知/未登记 Id 一律 false（fail-closed，
    /// 绝不按数值/顺序/数组位置猜岛，norselands.wolf 的 SteedType=13 与 land13 同值也由 Id 决定）。
    /// land12 不属于本集合（宫廷责任不变）；legacy <c>IslandSlot</c> 只保留为历史元数据，
    /// InjectOnly 恢复不经过本门。
    /// </summary>
    internal static bool ShouldGrantDefinition(in CrossWorldMountDefinition definition, int land)
        => MountIslandSplitPolicy.IsExtensionLand(land)
            && MountIslandSplitPolicy.GetTargetLand(definition.Id) == land;

    internal static bool ShouldGrantDefinition(int biomeIndex, in CrossWorldMountDefinition definition, int land)
        => MountIslandSplitPolicy.IsExtensionLand(biomeIndex, land)
            && MountIslandSplitPolicy.GetTargetLand(biomeIndex, definition.Id) == land;

    internal static bool IsDefinitionAvailableInBiome(int biomeIndex, CrossWorldMountDefinition definition)
        => MountIslandSplitPolicy.GetTargetLand(biomeIndex, definition.Id) >= 0;

    internal static bool Contains(int[] values, int wanted)
    {
        if (values == null) return false;
        for (int i = 0; i < values.Length; i++)
            if (values[i] == wanted) return true;
        return false;
    }

    /// <summary>在数组尾部追加（已存在则原样返回；null 视为空）。</summary>
    internal static int[] AppendMarker(int[] steedSpawns, int steedTypeId)
    {
        if (Contains(steedSpawns, steedTypeId)) return steedSpawns;
        int length = steedSpawns != null ? steedSpawns.Length : 0;
        var result = new int[length + 1];
        for (int i = 0; i < length; i++) result[i] = steedSpawns[i];
        result[length] = steedTypeId;
        return result;
    }
}

/// <summary>授予提交结果：只有"生成成功且地块确认进入本次目标 Level"才允许写 native 标记。</summary>
internal enum CrossWorldMountGrantOutcome
{
    None = 0,
    /// <summary>放置已验证：写 landData.steedSpawns 标记。</summary>
    CommitMarker = 1,
    /// <summary>生成失败/未证实放置：绝不写标记。</summary>
    AbortNoMarker = 2,
}

internal readonly struct MountIslandPreviewCandidate
{
    internal readonly CrossWorldMountDefinition Definition;
    internal readonly bool MarkerInCampaign;
    internal readonly bool ReceiptInCampaign;
    internal readonly bool SeasonalEligible;
    internal readonly bool AssetsReady;

    internal MountIslandPreviewCandidate(CrossWorldMountDefinition definition, bool markerInCampaign,
        bool receiptInCampaign, bool seasonalEligible, bool assetsReady)
    {
        Definition = definition;
        MarkerInCampaign = markerInCampaign;
        ReceiptInCampaign = receiptInCampaign;
        SeasonalEligible = seasonalEligible;
        AssetsReady = assetsReady;
    }
}

internal static class MountIslandUnvisitedPreviewPolicy
{
    internal static bool ShouldPreviewUnvisitedDetail(bool isOverview, bool isCurrentReign, bool grantEnabled,
        bool isExtensionLand, bool visited, bool isCurrentLand, double lastPlayedTimeDays, int existingSteedCount,
        bool landReadSucceeded, bool allowMissingLandSlot)
        => !isOverview && isCurrentReign && grantEnabled && isExtensionLand && !visited && !isCurrentLand
            && double.IsFinite(lastPlayedTimeDays) && lastPlayedTimeDays == 0d && existingSteedCount == 0
            && (landReadSucceeded || allowMissingLandSlot);

    internal static int CollectPreviewSteedTypes(int biomeIndex, int targetLand,
        IReadOnlyList<MountIslandPreviewCandidate> candidates, Span<int> output)
    {
        int count = 0;
        for (int i = 0; i < candidates.Count && count < output.Length; i++)
        {
            MountIslandPreviewCandidate candidate = candidates[i];
            CrossWorldMountDefinition definition = candidate.Definition;
            if (definition == null || !CrossWorldMountPolicy.IsDefinitionAvailableInBiome(biomeIndex, definition)
                || MountIslandSplitPolicy.GetTargetLand(biomeIndex, definition.Id) != targetLand
                || candidate.MarkerInCampaign || candidate.ReceiptInCampaign
                || !candidate.SeasonalEligible || !candidate.AssetsReady
                || output.Slice(0, count).IndexOf(definition.SteedTypeId) >= 0) continue;

            output[count++] = definition.SteedTypeId;
        }
        return count;
    }
}

/// <summary>
/// 一次生成的授予事务（纯逻辑）：Runtime 在 GetBlocks 发布列表时 Begin，CloneInto 观察到
/// 目标实例进入某个 Level 时 NotePlaced(levelPointer)，生成正常结束 Complete(targetLevelPointer)
/// ——只有"观察到的 Level == 本次目标 Level"才提交。生成异常 Abort（自己只终止自己）。
/// </summary>
internal struct CrossWorldMountGrantState
{
    private bool _active;
    private int _land;
    private bool _placed;
    private ulong _placedLevelPointer;
    private bool _hasPlacedLevel;

    internal bool Pending => _active;
    internal int Land => _land;

    internal void Begin(int land)
    {
        _active = true;
        _land = land;
        _placed = false;
        _hasPlacedLevel = false;
        _placedLevelPointer = 0UL;
    }

    /// <summary>CloneInto 观察到本次注入实例被克隆进 <paramref name="levelPointer"/>。</summary>
    internal void NotePlaced(ulong levelPointer)
    {
        if (!_active) return;
        _placed = true;
        _placedLevelPointer = levelPointer;
        _hasPlacedLevel = true;
    }

    /// <summary>
    /// 生成正常结束：只有观察到"本实例进入本次目标 Level"才提交标记。
    /// <paramref name="targetLevelPointer"/> 为本次 GenerateInternal 的 Level 实例指针。
    /// </summary>
    internal CrossWorldMountGrantOutcome Complete(ulong targetLevelPointer, out int land)
    {
        if (!_active)
        {
            land = -1;
            return CrossWorldMountGrantOutcome.None;
        }
        land = _land;
        bool placedInTarget = _placed && _hasPlacedLevel && _placedLevelPointer == targetLevelPointer;
        _active = false;
        _placed = false;
        _hasPlacedLevel = false;
        return placedInTarget ? CrossWorldMountGrantOutcome.CommitMarker : CrossWorldMountGrantOutcome.AbortNoMarker;
    }

    /// <summary>生成异常/会话归还：只清自己，绝不写标记。</summary>
    internal void Abort()
    {
        _active = false;
        _placed = false;
        _hasPlacedLevel = false;
    }
}

/// <summary>地图详情条目类型（与 DynamicIcon 的原生子集对应：Steed=0 / Hermit=1）。</summary>
internal enum MountMapEntryKind
{
    Steed = 0,
    Hermit = 1,
}

/// <summary>一条真实的地图详情条目（来自 LandMapData，不含任何理论/规划数据）。</summary>
internal readonly struct MountMapEntry
{
    internal readonly MountMapEntryKind Kind;
    internal readonly int TypeId;
    internal readonly int SourceIndex;

    internal MountMapEntry(MountMapEntryKind kind, int typeId, int sourceIndex)
    {
        Kind = kind;
        TypeId = typeId;
        SourceIndex = sourceIndex;
    }
}

/// <summary>地图详情行规划（纯函数）：真实数组 → 行列表 + 原生槽位溢出数。</summary>
internal static class MountMapPlan
{
    /// <summary>原生希腊岛详情面板最多显示 2 个坐骑槽（Steed1/Steed2，Quest 面板实测；God 面板 1 个）。</summary>
    internal const int NativeSteedSlots = 2;
    /// <summary>原生希腊岛详情面板 1 个隐士槽（Hermit）。</summary>
    internal const int NativeHermitSlots = 1;

    internal static bool TryBuild(int[] steedTypes, int[] hermitTypes,
        List<MountMapEntry> into, out int extraBeyondNative)
    {
        extraBeyondNative = 0;
        if (into == null) return false;
        into.Clear();
        int steeds = 0;
        if (steedTypes != null)
        {
            for (int i = 0; i < steedTypes.Length; i++)
            {
                into.Add(new MountMapEntry(MountMapEntryKind.Steed, steedTypes[i], i));
                steeds++;
            }
        }
        int hermits = 0;
        if (hermitTypes != null)
        {
            for (int i = 0; i < hermitTypes.Length; i++)
            {
                into.Add(new MountMapEntry(MountMapEntryKind.Hermit, hermitTypes[i], i));
                hermits++;
            }
        }
        if (steeds > NativeSteedSlots) extraBeyondNative += steeds - NativeSteedSlots;
        if (hermits > NativeHermitSlots) extraBeyondNative += hermits - NativeHermitSlots;
        return into.Count > 0;
    }

    internal static bool NeedsExtendedList(List<MountMapEntry> entries, Func<MountMapEntryKind, int, bool> hasNativeIcon)
    {
        if (entries == null || entries.Count == 0) return false;
        int steeds = 0, hermits = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e.Kind == MountMapEntryKind.Steed) steeds++;
            else hermits++;
            if (hasNativeIcon != null && !hasNativeIcon(e.Kind, e.TypeId)) return true;
        }
        return steeds > NativeSteedSlots || hermits > NativeHermitSlots;
    }
}

/// <summary>矩形（纯数据；面板局部坐标，原点=左下角，单位=UI 单位）。</summary>
internal readonly struct MountMapRect
{
    internal readonly float XMin;
    internal readonly float YMin;
    internal readonly float XMax;
    internal readonly float YMax;

    internal MountMapRect(float xMin, float yMin, float xMax, float yMax)
    {
        XMin = xMin;
        YMin = yMin;
        XMax = xMax;
        YMax = yMax;
    }

    internal bool Intersects(in MountMapRect other)
        => XMin < other.XMax && other.XMin < XMax && YMin < other.YMax && other.YMin < YMax;
}

/// <summary>
/// 详情列表布局（纯函数，含几何证明可离线复算）：
/// 1) <see cref="PickFreeRows"/>：在面板高度内、给定横跨范围 [xMin,xMax] 上找"自上而下连续的
///    无遮挡行带"——被岛图/原生图标矩形挡住的 16px 行一律不用（因此列表不覆盖原生图标区）；
/// 2) <see cref="PageCount"/> / <see cref="Plan"/>：全部条目按页可达（无"其余N项"截断行），
///    每页列数按可用宽度取 1 或 2。
/// </summary>
internal static class MountMapLayoutPlan
{
    internal const float RowHeight = 16f;
    /// <summary>每页最多行数（详情区域内；超出走分页，不提高硬上限替代可达性）。</summary>
    internal const int MaxRowsPerPage = 4;
    internal const int MaxColumns = 2;
    /// <summary>无可用行带时的兜底：面板顶部 1 行（仅用于岛图占满整板的少数面板，仍避开图标区）。</summary>
    internal const int FallbackRows = 1;

    /// <summary>
    /// 自上而下连续的可用行数：行 i 占 y ∈ [top - (i+1)*rowHeight, top - i*rowHeight]，
    /// 只统计与任一遮挡矩形（岛图/原生图标/按钮）不相交的行，遇到第一行被挡即停止。
    /// </summary>
    internal static int PickFreeRows(float panelTop, float panelBottom, float xMin, float xMax,
        IReadOnlyList<MountMapRect> occupied, int maxRows)
    {
        if (panelTop <= panelBottom || xMax <= xMin || maxRows <= 0) return 0;
        int free = 0;
        float top = panelTop;
        while (free < maxRows && top - RowHeight >= panelBottom)
        {
            var band = new MountMapRect(xMin, top - RowHeight, xMax, top);
            bool blocked = false;
            if (occupied != null)
            {
                for (int i = 0; i < occupied.Count; i++)
                {
                    if (band.Intersects(occupied[i])) { blocked = true; break; }
                }
            }
            if (blocked) break;
            free++;
            top -= RowHeight;
        }
        return free;
    }

    internal static int PageCount(int entryCount, int rowsPerPage, int columns)
    {
        int perPage = rowsPerPage * columns;
        if (entryCount <= 0 || perPage <= 0) return 0;
        return (entryCount + perPage - 1) / perPage;
    }

    /// <summary>行主序：第 i 条 = row i/columns、column i%columns（每页内）。</summary>
    internal static int ColumnOf(int index, int columns) => columns <= 0 ? 0 : index % columns;
    internal static int RowOf(int index, int columns) => columns <= 0 ? 0 : index / columns;

    /// <summary>给定可用行数与列数的每页容量（列数按页宽是否 ≥ 2 个最小单元格决定）。</summary>
    internal static int ColumnsFor(float pageWidth, float minCellWidth)
    {
        if (pageWidth >= minCellWidth * 2f) return MaxColumns;
        return 1;
    }
}
