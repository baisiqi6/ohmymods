using System;
using KingdomEnhancedMod;

namespace OhMyMods.AndroidProbe;

/// <summary>
/// 世界页（presentation only，Issue #144）：设置行全部经 MobileModPanel.Step/Toggle
/// 这一条公共路径登记 tap rect 并绘制；不使用 GUI.Button、不自持固定坐标与样式。
/// 快速建造行只影响后续原生 InitializeBuild 调用（关闭不热还原已写入实例的 rate）；
/// 船只行只作用于以后新初始化的船（关闭不删除/不热改已登记的 slots）。
/// </summary>
internal static class MobileWorldMenu
{
    private static readonly Action CycleEnemyCount = ModConfig.CycleEnemyCount;
    private static readonly Action CycleEnemyTimeline = ModConfig.CycleEnemyTimeline;
    private static readonly Action ToggleEnemyDoubleHealth = ModConfig.ToggleEnemyDoubleHealth;
    private static readonly Action ToggleGreedGrowBoss = ModConfig.ToggleGreedGrowBoss;
    private static readonly Action CycleGreedGrowBossStartDay = ModConfig.CycleGreedGrowBossStartDay;
    private static readonly Action CycleGreedGrowBossMaxChance = ModConfig.CycleGreedGrowBossMaxChance;
    private static readonly Action ToggleGreedHurler = ModConfig.ToggleGreedHurler;
    private static readonly Action CycleGreedHurlerStartDay = ModConfig.CycleGreedHurlerStartDay;
    private static readonly Action ToggleUnifiedBiomeEnemies = ModConfig.ToggleUnifiedBiomeEnemies;
    private static readonly Action ToggleFastBuild = ModConfig.ToggleFastBuild;
    private static readonly Action ToggleForeignMercenaries = ModConfig.ToggleForeignMercenaries;
    private static readonly Action ToggleTradingPostCaravan = ModConfig.ToggleTradingPostCaravan;
    private static readonly Action ToggleMetroOutpost = ModConfig.ToggleMetroOutpost;
    private static readonly Action ToggleCitizenSettlement = ModConfig.ToggleCitizenSettlement;
    private static readonly Action ToggleFarmPasture = ModConfig.ToggleFarmPasture;
    private static readonly Action ToggleBoatCapacity = ModConfig.ToggleBoatCapacity;
    private static readonly Action ToggleNightDeparture = ModConfig.ToggleNightDeparture;
    private static readonly Action ToggleCrownSlowdown = ModConfig.ToggleCrownStealerSlowdown;
    private static readonly Action ToggleKnightRecruitRange = ModConfig.ToggleKnightRecruitRange;
    private static readonly Action ToggleRoleScale = ModConfig.ToggleRoleScale;
    private static readonly Action ToggleWallEngineer = ModConfig.ToggleWallEngineer;
    private static readonly Action ToggleCrossWorldMounts = ModConfig.ToggleCrossWorldMounts;
    private static readonly Action ToggleZhugeKongming = ModConfig.ToggleZhugeKongming;
    private static readonly Action ToggleTeleporterNetwork = ModConfig.ToggleTeleporterNetwork;
    private static readonly Action ToggleIslandMap = ModConfig.ToggleIslandMap;

    internal static void Draw(MobileModPanel panel, float width, float scale)
    {
        panel.Toggle("本岛详情舆图", ModConfig.IslandMapEnabled.Value,
            "按世界保存设置，当前舆图入口在桌面端。", ToggleIslandMap);
        panel.Step("每波怪物数量", ModConfig.EnemyCountMultiplier.Value + "x",
            "后续怪物波次生成时生效。", CycleEnemyCount);
        panel.Step("怪物时间线推进", ModConfig.EnemyTimelineSpeed.Value + "x",
            "后续进攻计算时生效；倍率越高，敌军成长越快。", CycleEnemyTimeline);
        panel.Toggle("怪物血量两倍", ModConfig.EnemyDoubleHealth.Value,
            "即时生效 · 敌方怪物等效两倍耐久，不影响普通小怪面具与巨人阶位。", ToggleEnemyDoubleHealth);
        panel.Toggle("普通贪婪狂化膨胀", ModConfig.GreedGrowBossEnabled.Value,
            "敌方普通贪婪破面具或受到致命伤时，有概率原地变身为巨人。", ToggleGreedGrowBoss);
        panel.Step("狂化起始日", ModConfig.GreedGrowBossStartDay.Value + "天",
            "从设定日开始判定，概率在接下来的 40 天线性增长。", CycleGreedGrowBossStartDay);
        panel.Step("狂化概率上限", ModConfig.GreedGrowBossMaxChancePercent.Value + "%",
            "血月概率乘以 1.5，最高 25%。", CycleGreedGrowBossMaxChance);
        panel.Toggle("巨臂抛掷怪", ModConfig.GreedHurlerEnabled.Value,
            "普通夜晚与血月混编，能把身边的小贪婪抛过外墙。", ToggleGreedHurler);
        panel.Step("抛掷怪起始日", ModConfig.GreedHurlerStartDay.Value + "天",
            "常规夜晚从设定日开始出现，血月提前 5 天。", CycleGreedHurlerStartDay);
        panel.Toggle("全生态统一怪物种类", ModConfig.UnifiedBiomeEnemiesEnabled.Value,
            "所有世界统一出现螃蟹、贪婪骑士与弓手、背偷冠与铁拳大胖子（埃及爬树虫保持专属）。", ToggleUnifiedBiomeEnemies);
        panel.Toggle("快速建造", ModConfig.FastBuild.Value,
            "后续建造初始化生效；已写入的速率保持。", ToggleFastBuild);
        panel.Toggle("外国雇佣兵", ModConfig.ForeignMercenariesEnabled.Value, "五种独立佣兵，每种最多两名随船。", ToggleForeignMercenaries);
        panel.Toggle("商站与商队", ModConfig.TradingPostCaravanEnabled.Value,
            "重建商站、派遣商队赚取金币，并在原址传送门开设集市。", ToggleTradingPostCaravan);
        panel.Toggle("地铁前哨（誓死坚守）", ModConfig.MetroOutpostEnabled.Value,
            "石城解锁地铁前哨与现代战术小队。", ToggleMetroOutpost);
        panel.Toggle("国民厅三阶段聚落进化", ModConfig.CitizenSettlementEnabled.Value,
            "国民厅可升级为村庄与城镇，增加招募容量并开放水井。", ToggleCitizenSettlement);
        panel.Toggle("农牧渔饲养场", ModConfig.FarmPastureEnabled.Value,
            "单机二级农舍可花费 12 金币建造饲养场和围网鱼塘。", ToggleFarmPasture);
        panel.Toggle("船只额外乘员", ModConfig.BoatCapacityEnabled.Value,
            "之后新初始化的船生效；已登记槽位不改变。", ToggleBoatCapacity);
        panel.Toggle("皇冠窃贼降速", ModConfig.CrownStealerSlowdownEnabled.Value,
            "下一次创建实例生效，重进游戏应用；竖直冲量保持。", ToggleCrownSlowdown);
        panel.Toggle("骑士小队补员距离", ModConfig.KnightRecruitRangeEnabled.Value,
            "下次补员扩大至120格，原生预留与筛选保持。", ToggleKnightRecruitRange);
        panel.Step("外墙耐久上限", WallEngineerStatusText.Format(WallEngineerRuntime.Status),
            "10名工匠×2，20名及以上×3；新增耐久需维修填满。仅单机，点击切换开关。", ToggleWallEngineer);
        panel.Step("希腊角色体型", ModConfig.RoleScaleEnabled.Value ? "下次开启" : "下次关闭",
            "下次启动游戏生效；只调整希腊世界现有角色体型。", ToggleRoleScale);
        panel.Toggle("远距夜袭出发补偿", ModConfig.NightDepartureEnabled.Value,
            "仅之后的普通夜袭排期，最多提前两游戏小时；实际远距效果待验。", ToggleNightDeparture);
#if KTC_GAME_248 || KTC_GAME_250
        panel.Toggle("跨世界坐骑", ModConfig.CrossWorldMountsEnabled.Value,
            "希腊与埃及单机普通战役：跨世界坐骑集中在下方新增探索岛；旧岛不追加。", ToggleCrossWorldMounts,
            blocked: WorldConfigProfiles.IsEgyptOrGreeceOnlyBlocked, blockedBadge: MobileModPanel.EgyptOrGreeceOnlyBadge);
#else
        panel.Toggle("跨世界坐骑", ModConfig.CrossWorldMountsEnabled.Value,
            "希腊单机普通战役：跨世界坐骑集中在下方新增探索岛；旧岛不追加。", ToggleCrossWorldMounts,
            blocked: WorldConfigProfiles.IsGreeceOnlyBlocked, blockedBadge: MobileModPanel.GreeceOnlyBadge);
#endif
#if KTC_GAME_248 || KTC_GAME_250
        panel.Toggle("埃及舰队小船", ModConfig.EgyptFleetBoatsEnabled.Value,
            "仅埃及单机/主机 · 解锁石/铁城墙科技自动配给 2/4 艘希腊战船，单侧通关自动集结威胁侧，举旗可随队协同推进。", ModConfig.ToggleEgyptFleetBoats,
            blocked: WorldConfigProfiles.IsEgyptOnlyBlocked, blockedBadge: MobileModPanel.EgyptOnlyBadge);
        panel.Toggle("埃及举旗强化", ModConfig.EgyptBannerBoostEnabled.Value,
            "仅埃及 · 5 档神器编队人数扩编（7~12 人），3 组平衡坐骑流派覆盖全部 46 种坐骑，关闭恢复原版。", ModConfig.ToggleEgyptBannerBoost,
            blocked: WorldConfigProfiles.IsEgyptOnlyBlocked, blockedBadge: MobileModPanel.EgyptOnlyBadge);
#endif
        panel.Toggle("诸葛亮 · 木牛流马", ModConfig.ZhugeKongmingEnabled.Value,
            "所有原版世界（单机 · 挑战除外）：非主岛草庐三顾茅庐解锁诸葛亮、木牛专田、流马辎重与借东风。关闭仅停用功能，已解锁保留。",
            ToggleZhugeKongming);
        panel.Toggle("传送门网络与灯标", ModConfig.TeleporterNetworkEnabled.Value,
            "已配对传送门可左右切选全岛任意活跃门落地，显示码头锚标与彩色灯笼；未配对门保持原版建门。", ToggleTeleporterNetwork);
    }
}
