using System;
using BepInEx.Configuration;

namespace KingdomEnhancedMod;

/// <summary>
/// 全局设置（BepInConfig 承载，替代 UMM Settings）。
/// 对应 Mono 版 Main.cs 的设置项。开箱即用：默认值即目标值，用户改
/// BepInEx/config/KingdomEnhancedMod.cfg 即可，无需游戏内 UI。
/// </summary>
public static class ModConfig
{
    internal const int DefaultNativeGemChestBonus = 4;
    internal const int MaxNativeGemChestBonus = 10;
    internal const int DefaultBeggarSpawnIntervalSeconds = 120;
    internal const int DefaultBeggarCampCapacity = 4;

    private static void OnHermesHeadwearSettingsChanged(object sender, System.EventArgs args)
        => PatchDivine_HermesHeadwear.OnSettingsChanged();

    public static ConfigEntry<bool> Enabled;
    public static ConfigEntry<bool> GiantificationEnabled;
    public static ConfigEntry<float> GiantificationScale;

    private static void OnGiantificationSettingsChanged(object sender, System.EventArgs args)
    {
        float normalized = GiantificationPolicy.SanitizeScale(GiantificationScale.Value);
        if (GiantificationScale.Value != normalized)
        {
            GiantificationScale.Value = normalized;
            return;
        }
        GiantificationRuntime.OnSettingsChanged();
    }
    public static ConfigEntry<bool> Physics2DMultithreadingEnabled;
    public static ConfigEntry<bool> FrameWatchDetailedProbe;
    public static ConfigEntry<bool> HeroArcherVisualDiagEnabled;
    public static ConfigEntry<bool> BottomlessPurseEnabled { get; private set; }
    public static ConfigEntry<int> NativeGemChestBonus;
    public static ConfigEntry<bool> InfiniteSteedStamina;
    public static ConfigEntry<float> SpeedMultiplier;
    public static ConfigEntry<bool> FastBuild;
    public static ConfigEntry<bool> ShowCalendarHud;
    public static ConfigEntry<bool> PanelMoonlitTheme;
    public static ConfigEntry<bool> IslandMapEnabled;
    public static ConfigEntry<bool> IslandMapDetailedView;
    public static ConfigEntry<bool> ShowPopulationHud;
    public static ConfigEntry<bool> NonNorseWorkerSpeedEnabled { get; private set; }
    public static ConfigEntry<bool> NorsePeasantSpeedEnabled { get; private set; }
    public static ConfigEntry<bool> HoldPurchaseEnabled, DenseThicketsEnabled, FastForestRecedeEnabled;
    public static ConfigEntry<bool> PetGuardEnabled;
    public static ConfigEntry<bool> ArcherScatterEnabled, ArcherRateEnabled, ArcherImpactEnabled;
    public static ConfigEntry<bool> HeroArcherEnabled;
    public static ConfigEntry<float> CrossbowRecruitmentRatio;
    public static ConfigEntry<bool> MusketeerEnabled;
    public static ConfigEntry<bool> CoinCourierEnabled;
    public static ConfigEntry<bool> HeavyShieldEnabled;
    public static ConfigEntry<int> CoinCourierRecruitPrice;
    public static ConfigEntry<int> CoinCourierPurseCapacity;
    public static ConfigEntry<int> CoinCourierMaxCoinsPerVisit;
    public static ConfigEntry<float> CoinCourierKnightCooldown;
    public static ConfigEntry<int> ArcherVolleyCount;
    public static ConfigEntry<float> ArcherRateMultiplier;
    public static ConfigEntry<bool> HermesHeadwearEnabled;
    public static ConfigEntry<int> HermesHeadwearChancePercent;
    public static ConfigEntry<int> BeggarSpawnIntervalSeconds;
    public static ConfigEntry<int> BeggarCampCapacity;
    public static ConfigEntry<float> MapSizeMultiplier;
    public static ConfigEntry<float> TowerSpotMultiplier;
    public static ConfigEntry<float> WallSpotMultiplier;
    public static ConfigEntry<bool> WallSpotDiagnostics;
    public static ConfigEntry<bool> TowerLadderCleanup;
    public static ConfigEntry<bool> CrossWorldMountsEnabled;
    public static ConfigEntry<bool> ZhugeKongmingEnabled;
    public static ConfigEntry<bool> TeleporterNetworkEnabled;
    public static ConfigEntry<bool> EgyptFleetBoatsEnabled;
    public static ConfigEntry<bool> EgyptBannerBoostEnabled;
    public static ConfigEntry<bool> FarmPastureEnabled;
    public static ConfigEntry<bool> ForeignMercenariesEnabled;
    public static ConfigEntry<bool> CitizenSettlementEnabled;
    public static ConfigEntry<bool> TradingPostCaravanEnabled;
    public static ConfigEntry<bool> MetroOutpostEnabled;
    public static ConfigEntry<bool> PalaceCloudExpansionEnabled;
    public static ConfigEntry<float> EnemyCountMultiplier;
    public static ConfigEntry<float> EnemyTimelineSpeed;
    public static ConfigEntry<bool> EnemyDoubleHealth;
    public static ConfigEntry<bool> GreedGrowBossEnabled;
    public static ConfigEntry<int> GreedGrowBossStartDay;
    public static ConfigEntry<int> GreedGrowBossMaxChancePercent;
    public static ConfigEntry<bool> GreedHurlerEnabled;
    public static ConfigEntry<int> GreedHurlerStartDay;
    public static ConfigEntry<bool> UnifiedBiomeEnemiesEnabled;
    public static ConfigEntry<float> StaffCooldownMultiplier;
    public static ConfigEntry<float> FlailOfAnubisCooldownMultiplier;
    public static ConfigEntry<bool> CrossWorldArtefactsEnabled;
    public static ConfigEntry<float> OtherArtefactCooldownMultiplier;
    public static ConfigEntry<bool> ArtefactBoostEnabled;
    public static ConfigEntry<int> ThorLightningStrikeCount;
    public static ConfigEntry<int> ArtemisBowArrowCount;
    public static ConfigEntry<bool> AutoRestockPikemenEnabled;
    public static ConfigEntry<int> AutoRestockPikemenLeftTarget;
    public static ConfigEntry<int> AutoRestockPikemenRightTarget;
    public static ConfigEntry<bool> AutoRestockJavelinThrowersEnabled;
    public static ConfigEntry<int> AutoRestockJavelinThrowersTarget;
    public static ConfigEntry<int> FlailOfAnubisWarriorCount;
    public static ConfigEntry<int> FlailOfAnubisGreeceSquadCount;
    public static ConfigEntry<int> FlailOfAnubisNorseSquadCount;
    public static ConfigEntry<float> SteedCooldownMultiplier;
    public static ConfigEntry<bool> AutoTaxCollectionEnabled;
    public static ConfigEntry<bool> AutoRestockWorkersEnabled, AutoRestockArchersEnabled,
        AutoRestockNinjasEnabled, AutoRestockBerserkersEnabled, AutoRestockPeasantsEnabled;
    public static ConfigEntry<bool> AutoRestockCitizenHallsEnabled;
    public static ConfigEntry<int> AutoRestockCitizenHallsTarget;
    public static ConfigEntry<bool> AutoRestockFarmersEnabled, AutoRestockCatapultBarrelsEnabled, AutoRestockFireTowerAmmoEnabled;
    public static ConfigEntry<bool> AutoRestockMusketeersEnabled, AutoRestockPapyrusScrollsEnabled, AutoRestockForgeSwordsEnabled;
    public static ConfigEntry<bool> AutoRestockBerserkerTowersEnabled, AutoRestockKnightTowersEnabled;
    public static ConfigEntry<int> AutoRestockWorkersTarget, AutoRestockArchersTarget,
        AutoRestockNinjasTarget, AutoRestockBerserkersTarget, AutoRestockPeasantsTarget;
    public static ConfigEntry<int> AutoRestockFarmersTarget, AutoRestockCatapultBarrelsTarget, AutoRestockFireTowerAmmoTarget;
    public static ConfigEntry<int> AutoRestockMusketeersTarget, AutoRestockPapyrusScrollsTarget, AutoRestockForgeSwordsTarget;

    public static ConfigEntry<int> AutoRestockNinjasLeftTarget, AutoRestockNinjasRightTarget;
    public static ConfigEntry<int> AutoRestockBerserkersLeftTarget, AutoRestockBerserkersRightTarget;
    public static ConfigEntry<int> AutoRestockCatapultBarrelsLeftTarget, AutoRestockCatapultBarrelsRightTarget;
    public static ConfigEntry<int> AutoRestockFireTowerAmmoLeftTarget, AutoRestockFireTowerAmmoRightTarget;
    public static ConfigEntry<bool> SidedTargetsMigrated;

    public static void Init(ConfigFile config)
    {
        Enabled = config.Bind("General", "Enabled", true,
            "总开关：关闭后所有 patch 走原版逻辑");
        GiantificationEnabled = config.Bind("Giantification", "GiantificationEnabled", true, "启用巨化圣殿与兵种巨大化");
        GiantificationScale = config.Bind("Giantification", "GiantificationScale", GiantificationPolicy.DefaultScale,
            "巨化外观倍率，范围 1.25 到 3.0，步进 0.05");
        float giantificationScale = GiantificationPolicy.SanitizeScale(GiantificationScale.Value);
        if (GiantificationScale.Value != giantificationScale) GiantificationScale.Value = giantificationScale;
        GiantificationEnabled.SettingChanged += OnGiantificationSettingsChanged;
        GiantificationScale.SettingChanged += OnGiantificationSettingsChanged;
        Enabled.SettingChanged += OnGiantificationSettingsChanged;
        Physics2DMultithreadingEnabled = config.Bind("Performance", "Physics2DMultithreading", true,
            "Windows 2.5.x：启用 Box2D 多线程物理优化（大幅提升后期与夜战帧率）；关闭后即时恢复原版物理设置");
        FrameWatchDetailedProbe = config.Bind("Diagnostics", "FrameWatchDetailedProbe", false,
            "高级诊断：开启逐方法 FrameWatch 详细耗时/分配探针（默认关闭以节省约 0.5–1.0 ms/帧）");
        HeroArcherVisualDiagEnabled = config.Bind("Diagnostics", "HeroArcherVisualDiagEnabled", false,
            "高级诊断：开启英雄弓箭手视觉转场/动作访问/生命周期诊断日志（默认关闭以减少日志写盘）");

        BottomlessPurseEnabled = config.Bind("Economy", "BottomlessPurseEnabled", false,
            "所有世界：取消袋内金币与宝石自碰撞；关闭时恢复原版堆叠");
        NativeGemChestBonus = config.Bind("Economy", "NativeGemChestBonus", DefaultNativeGemChestBonus,
            new ConfigDescription(
                "所有世界：开启未开的原生宝石箱时额外掉落的钻石数量（0关闭）；排除希腊坐骑岛自定义箱与金币箱",
                new AcceptableValueRange<int>(0, MaxNativeGemChestBonus)));

        HoldPurchaseEnabled = config.Bind("Convenience", "HoldPurchaseEnabled", false,
            "所有世界：起初正常投币，长按后加速；工具店（含标枪店）、火枪店、火药桶、火塔弹药和造船零件支持续买，其余单次价格≥7金币仅加速当前一笔；关闭保留原版操作");
        DenseThicketsEnabled = config.Bind("Convenience", "DenseThicketsEnabled", false,
            "所有世界：灌木生长间距减半；关闭后额外灌木快速枯萎，清理完成前不能重新开启");
        FastForestRecedeEnabled = config.Bind("Convenience", "FastForestRecedeEnabled", false,
            "所有世界：砍树后的原生森林消退等待缩至三分之一；关闭后的新消退按原版等待");
        PetGuardEnabled = config.Bind("Convenience", "PetGuardEnabled", false,
            "所有世界·单机/主机：怪物不再抓走狗与隐士；开启当刻与每次读档把已被抓走的狗/隐士找回当前岛。关闭恢复原版抓走与赎回商人路径");
        ArcherScatterEnabled = config.Bind("Archer", "ScatterEnabled", false, "所有世界：仅中世纪骑士的弓箭手随从攻击敌人时散射；打猎单发，额外箭呈淡金色，密集射击时自动限流");
        MusketeerEnabled = config.Bind("Musketeer", "Enabled", false,
            "火铳铺：所有世界可选。4金币购买火枪，居民拾取成为地面火铳手；基础伤害2、射程为原生普通弓手1.5倍、较慢装填，直线命中前排，不上箭塔。举旗另带最多4名现有火铳手；白天猎普通鹿，不伤兔子等小动物。第一版仅单机；关闭恢复原生外观与行为，职业记录保留。");
        HeroArcherEnabled = config.Bind("Archer", "HeroArcherEnabled", false,
            "英雄驿站：领地中段花8金币升级现有弓箭手，每侧最多1名，购买占位直到英雄死亡。关闭暂停商店与英雄效果，已购名额保留。英雄移速1.5倍、射速1.5倍、射程2倍、对敌3箭，火焰半径0.25/额外1点；仅单机。");
        CrossbowRecruitmentRatio = config.Bind("Crossbowman", "RecruitmentRatio", CrossbowRatioPolicy.Default,
            new ConfigDescription("普通弓箭手成为弩手的比例：25%/50%/75%/100%。新捡弓当次生效；已有单位下次读档按比例重算。弩手不参与骑士/举旗补员，已有队员不改；联机双方请使用相同比例。",
                new AcceptableValueList<float>(.25f, .5f, .75f, 1f)));
        HeavyShieldEnabled = config.Bind("HeavyShield", "Enabled", false,
            "宝石盾卫：仅单机；4宝石解锁盾模，6金币购买盾具，每岛左右各1席，左右各2宝石扩至2席。身份、保存和战斗就绪后才可付费；关闭保留购买记录。");
        CoinCourierEnabled = config.Bind("CoinCourier", "Enabled", true,
            "金币哥布林：城堡/营火左侧投币招募一名全战役唯一友方哥布林。它从国库左侧逐枚取币入袋，传送到骑士后方补进金币槽；被敌逼近带余币撤回，不参与战斗。仅单机、且需要真实存档接线就绪；未接线时不生成角色、不收费。关闭保留招募身份与钱袋记录。");
        CoinCourierRecruitPrice = config.Bind("CoinCourier", "RecruitPrice", 8,
            new ConfigDescription("招募价格（金币，1-20）；付款交易开始后冻结当次价格，改配置不影响进行中的交易",
                new AcceptableValueRange<int>(1, 20)));
        CoinCourierPurseCapacity = config.Bind("CoinCourier", "PurseCapacity", 12,
            new ConfigDescription("钱袋容量（1-40）；调低不裁剪已有余额，之后回银行只补到目标容量",
                new AcceptableValueRange<int>(1, 40)));
        CoinCourierMaxCoinsPerVisit = config.Bind("CoinCourier", "MaxCoinsPerVisit", 4,
            new ConfigDescription("同一骑士每次访问最多补给枚数（1-12）；不是钱袋容量",
                new AcceptableValueRange<int>(1, 12)));
        CoinCourierKnightCooldown = config.Bind("CoinCourier", "KnightCooldown", 15f,
            new ConfigDescription("同一骑士两次访问的最小间隔（游戏秒，0-120）",
                new AcceptableValueRange<float>(0f, 120f)));
        ArcherVolleyCount = config.Bind("Archer", "VolleyCount", 3,
            new ConfigDescription("中世纪随从每发箭的总数量（含原生主箭），上限3支；高负载时额外箭受全场限额约束", new AcceptableValueRange<int>(1, 3)));
        ArcherRateEnabled = config.Bind("Archer", "RateEnabled", false, "所有世界：加快弓箭手准备、连射和冷却节奏，关闭恢复原版节奏");
        ArcherRateMultiplier = config.Bind("Archer", "RateMultiplier", 1.5f,
            new ConfigDescription("弓箭手射速倍率，上限2倍；不改变移动和全局时间", new AcceptableValueRange<float>(1f, 2f)));
        ArcherImpactEnabled = config.Bind("Archer", "ImpactEnabled", false, "希腊骑士火焰状态下的随从火矢：以半径0.25、一次1点范围伤害替代持续灼烧；直接命中者不重复受伤，同轮散射去重。单机/主机显示作者像素火焰；关闭恢复原版");
        HermesHeadwearEnabled = config.Bind("HermesHeadwear", "Enabled", true,
            "法杖新转化小怪按累计配额获得44款轮换头饰；佩戴面具或派对帽时不被主动选敌，范围伤害保留；关闭隐藏新增头饰，重开保持选择");
        HermesHeadwearChancePercent = config.Bind("HermesHeadwear", "ChancePercent", 30,
            new ConfigDescription("累计头饰配额百分比，30表示每新转化10只发放3顶，跨技能与重启接续；已有小怪和读档不重新分配", new AcceptableValueRange<int>(0, 100)));
        HermesHeadwearEnabled.SettingChanged += OnHermesHeadwearSettingsChanged;
        Enabled.SettingChanged += OnHermesHeadwearSettingsChanged;

        AutoTaxCollectionEnabled = config.Bind("QualityOfLife", "AutoTaxCollectionEnabled", true,
            "所有世界·单机：居民持币达到钱包容量的75%（向上取整）时，由金币变动事件触发上门收税");
        AutoRestockWorkersEnabled = config.Bind("AutoRestock", "WorkersEnabled", false, "税收官从金库自动购买工匠锤子");
        AutoRestockArchersEnabled = config.Bind("AutoRestock", "ArchersEnabled", false, "税收官从金库自动购买弓箭手道具");
        AutoRestockNinjasEnabled = config.Bind("AutoRestock", "NinjasEnabled", false, "税收官从金库自动购买忍者道具");
        AutoRestockBerserkersEnabled = config.Bind("AutoRestock", "BerserkersEnabled", false, "税收官从金库自动购买狂战士药水");
        AutoRestockPeasantsEnabled = config.Bind("AutoRestock", "PeasantsEnabled", false,
            "无业村民不足时，税收官全天从金库到面包房购买面包，按原生流程吸引流浪者吃面包入籍");
        AutoRestockCitizenHallsEnabled = config.Bind("AutoRestock", "CitizenHallsEnabled", false, "所有世界：税收官从金库购买城墙内国民厅的可用人口");
        AutoRestockCitizenHallsTarget = config.Bind("AutoRestock", "CitizenHallsTarget", 4,
            new ConfigDescription("单座国民厅可购买人口达到该值时收购，受无业村民目标上限限制", new AcceptableValueRange<int>(1, 6)));
        AutoRestockFarmersEnabled = config.Bind("AutoRestock", "FarmersEnabled", false, "所有世界：农民不足时，税收官从金库购买镰刀");
        AutoRestockCatapultBarrelsEnabled = config.Bind("AutoRestock", "CatapultBarrelsEnabled", false, "所有世界：税收官从金库为已有投石车采购火药桶");
        AutoRestockFireTowerAmmoEnabled = config.Bind("AutoRestock", "FireTowerAmmoEnabled", false, "所有世界：税收官从金库为已有希腊火焰塔补充弹药");
        AutoRestockMusketeersEnabled = config.Bind("AutoRestock", "MusketeersEnabled", false,
            "所有世界·单机：启用火铳铺后，税收官按目标人数从金库自动采购火枪；每把8金币，手动价仍为4金币");
        AutoRestockPapyrusScrollsEnabled = config.Bind("AutoRestock", "PapyrusScrollsEnabled", false,
            "仅埃及：卷轴书铺货架库存不足时，税收官从金库自动采购");
        AutoRestockPapyrusScrollsTarget = config.Bind("AutoRestock", "PapyrusScrollsTarget", 4,
            new ConfigDescription("卷轴书货架目标库存，按店价2倍扣款，满架等待",
                new AcceptableValueRange<int>(1, 4)));
        AutoRestockForgeSwordsEnabled = config.Bind("AutoRestock", "ForgeSwordsEnabled", true,
            "所有世界：铁匠铺大铁剑库存不足时，税收官从金库自动采购");
        AutoRestockForgeSwordsTarget = config.Bind("AutoRestock", "ForgeSwordsTarget", 4,
            new ConfigDescription("大铁剑货架目标库存，按店价2倍扣款，满架等待",
                new AcceptableValueRange<int>(1, 4)));
        AutoRestockBerserkerTowersEnabled = config.Bind("AutoRestock", "BerserkerTowersEnabled", false,
            "所有世界：从金库按双倍店价补满狂战士隐士塔空位");
        AutoRestockKnightTowersEnabled = config.Bind("AutoRestock", "KnightTowersEnabled", false,
            "所有世界：从金库按双倍店价补满骑士隐士塔空位");
        var targetDescription = new ConfigDescription("职业目标：现有人数、店内待领道具与在途采购合计，店满等待；全天从金库按店价的2倍采购",
            new AcceptableValueRange<int>(1, 200));
        AutoRestockWorkersTarget = config.Bind("AutoRestock", "WorkersTarget", 15, targetDescription);
        AutoRestockArchersTarget = config.Bind("AutoRestock", "ArchersTarget", 15, targetDescription);
        AutoRestockNinjasTarget = config.Bind("AutoRestock", "NinjasTarget", 15, targetDescription);
        AutoRestockBerserkersTarget = config.Bind("AutoRestock", "BerserkersTarget", 15, targetDescription);
        AutoRestockFarmersTarget = config.Bind("AutoRestock", "FarmersTarget", 15, targetDescription);
        AutoRestockMusketeersTarget = config.Bind("AutoRestock", "MusketeersTarget", 15,
            new ConfigDescription("火枪手目标：存活火枪手、已购可用待拾火枪及在途订单合计；满架等待，不计入普通弓箭手目标",
                new AcceptableValueRange<int>(1, 200)));
        var ammoDescription = new ConfigDescription("全岛弹药目标：现有未消耗弹药（含运输和已装填）与在途采购合计；原生容量不足时等待。自动采购按原价2倍扣款",
            new AcceptableValueRange<int>(1, 200));
        AutoRestockCatapultBarrelsTarget = config.Bind("AutoRestock", "CatapultBarrelsTarget", 15, ammoDescription);
        AutoRestockFireTowerAmmoTarget = config.Bind("AutoRestock", "FireTowerAmmoTarget", 12,
            new ConfigDescription("全岛火焰塔弹药目标（0–12，0 为关闭）；自动采购按原价2倍扣款",
                new AcceptableValueRange<int>(0, 12)));
        AutoRestockPeasantsTarget = config.Bind("AutoRestock", "PeasantsTarget", 15,
            new ConfigDescription("无业村民目标：现有Peasant、面包库存、吃面包后招募中的村民及在途采购合计；满架等待，不包含工匠或其他职业",
                new AcceptableValueRange<int>(1, 200)));

        var sidedTargetDescription = new ConfigDescription("该侧自动补货目标（0–200，0 为关闭该侧）",
            new AcceptableValueRange<int>(0, 200));
        AutoRestockNinjasLeftTarget = config.Bind("AutoRestock", "NinjasLeftTarget", 15, sidedTargetDescription);
        AutoRestockNinjasRightTarget = config.Bind("AutoRestock", "NinjasRightTarget", 15, sidedTargetDescription);
        AutoRestockBerserkersLeftTarget = config.Bind("AutoRestock", "BerserkersLeftTarget", 15, sidedTargetDescription);
        AutoRestockBerserkersRightTarget = config.Bind("AutoRestock", "BerserkersRightTarget", 15, sidedTargetDescription);
        AutoRestockCatapultBarrelsLeftTarget = config.Bind("AutoRestock", "CatapultBarrelsLeftTarget", 15, sidedTargetDescription);
        AutoRestockCatapultBarrelsRightTarget = config.Bind("AutoRestock", "CatapultBarrelsRightTarget", 15, sidedTargetDescription);
        var fireTowerSidedDescription = new ConfigDescription("该侧火焰塔弹药目标（0–12，0 为关闭该侧）",
            new AcceptableValueRange<int>(0, 12));
        AutoRestockFireTowerAmmoLeftTarget = config.Bind("AutoRestock", "FireTowerAmmoLeftTarget", 12, fireTowerSidedDescription);
        AutoRestockFireTowerAmmoRightTarget = config.Bind("AutoRestock", "FireTowerAmmoRightTarget", 12, fireTowerSidedDescription);
        SidedTargetsMigrated = config.Bind("AutoRestock", "SidedTargetsMigrated", false,
            "旧全岛目标已迁移到左右侧目标");
        MigrateSidedRestockTargets(config);

        InfiniteSteedStamina = config.Bind("Player", "InfiniteSteedStamina", false,
            "所有世界：本机控制的坐骑奔跑与滑翔不消耗体力；关闭恢复自然消耗，不改变坐骑技能冷却");

        SpeedMultiplier = config.Bind("Player", "SpeedMultiplier", PlayerSpeedPolicy.DefaultMultiplier,
            "君主移动速度倍率（1.0-5.0x，0.5步进）");
        NormalizeSpeedMultiplier(config);

        IslandMapEnabled = config.Bind("World", "IslandMapEnabled", true, "本岛详情舆图");
        IslandMapDetailedView = config.Bind("Display", "IslandMapDetailedView", true, "");
        PanelMoonlitTheme = config.Bind("Display", "PanelMoonlitTheme", false, "面板配色：关闭为营火酒红，开启为月夜石青。");
        ShowCalendarHud = config.Bind("Display", "ShowCalendarHud", false,
            "常驻时间与银行：总天数、整点、季节图标、季内天数、下一季开始日、银行存款和本机君主随身钻石；只读显示");

        ShowPopulationHud = config.Bind("Display", "ShowPopulationHud", true,
            "常驻人数：单机或联机主机显示本岛存活职业和五世界骑士人数，不含待领装备；客机名册不可用时显示提示");

        FastBuild = config.Bind("Build", "FastBuild", false,
            "快速建造：建筑约 2 秒建成");

        ForeignMercenariesEnabled = config.Bind("Roles", "ForeignMercenariesEnabled", true, "外国雇佣兵");
        TradingPostCaravanEnabled = config.Bind("World", "TradingPostCaravanEnabled", true,
            "商站、陆运商队和原址传送门集市。");
        MetroOutpostEnabled = config.Bind("World", "MetroOutpostEnabled", false, "地铁前哨（誓死坚守）");
        PalaceCloudExpansionEnabled = config.Bind("World", "PalaceCloudExpansionEnabled", true, "天朝云雾付费拓疆");
        CitizenSettlementEnabled = config.Bind("World", "CitizenSettlementEnabled", true,
            "国民厅三阶段聚落进化：石器村庄、铁器城镇与水井。");
        FarmPastureEnabled = config.Bind("World", "FarmPastureEnabled", true,
            "农牧渔饲养场：单机二级农舍可扩建饲养场和围网鱼塘。");
        MapSizeMultiplier = config.Bind("World", "MapSizeMultiplier", 2f,
            "新生成岛实际长度倍率（1-5x，按原生地块取整）；已生成岛不变");

        // 跨世界坐骑：新获取点集中到新增探索岛（物理 land11 / 地图 UI10）。
        // 各获取点每战役最多一处；已生成岛不追插，旧岛已有标记/回执继续恢复。
        // 普通希腊单机限定；彩虹小马的新获取点另受原生活动资格限制。
        CrossWorldMountsEnabled = config.Bind("World", "CrossWorldMountsEnabled", false,
            "跨世界坐骑（实验）：希腊单机普通战役在地图下方新增探索岛集中提供坐骑获取点；各获取点每战役最多一处，已生成岛不追加；彩虹小马的新获取点需原生活动资格，联机暂不支持");
        EgyptFleetBoatsEnabled = config.Bind("World", "EgyptFleetBoatsEnabled", true, "埃及 · 自动配给希腊舰队小船。");
        EgyptBannerBoostEnabled = config.Bind("World", "EgyptBannerBoostEnabled", true, "埃及 · 举旗神器编队扩容与坐骑光环。");

        ZhugeKongmingEnabled = config.Bind("World", "ZhugeKongmingEnabled", true,
            "诸葛亮 · 木牛流马（单机 · 挑战除外）：非主岛生成卧龙草庐，3×1宝石三顾茅庐解锁诸葛亮、木牛农田、流马辎重与借东风；关闭仅停用功能，保留已解锁记录");

        TeleporterNetworkEnabled = config.Bind("World", "TeleporterNetworkEnabled", true,
            "已配对传送门接入全岛传送网络，进门后可左右切选落地门并附差异化像素灯标；未配对门保持原版自由落点。");

        // 箭塔基底（可购买塔位）密度倍数：1=原生密度（不补点），2=目标间距减半
        // （约两倍点位），上限 4。对原生参考集幂等补放（间距估计/铺点范围只取
        // 原生基底，反复读档密度不爬升），现有存档读档即生效。
        TowerSpotMultiplier = config.Bind("World", "TowerSpotMultiplier", 1f,
            new ConfigDescription("箭塔基底密度倍数（1=原生密度，最大4）",
                new AcceptableValueRange<float>(1f, 4f)));

        // 墙基（可购买城墙地基）密度倍数：1=原生密度（不补点），最大 4。仅细分
        // 墙线间隙内部（原生档∪已购墙虚拟端点，不越最内/最外原生档），放不下
        // 的间隙整段跳过；边界扩张出新墙基后自动补齐；反复读档幂等
        // （KEM_WallSpot 名字标记 + 存档 netID 保留）。联机整体跳过。
        WallSpotMultiplier = config.Bind("World", "WallSpotMultiplier", 1f,
            new ConfigDescription("墙基密度倍数（1=原生密度，最大4；受墙位间距限制可能低于设定值）",
                new AcceptableValueRange<float>(1f, 4f)));

        // 墙基机制诊断开关（Issue #125 取证轮，复审#2 P2-9）：开启后
        // MoveBorders/MoveBorderOnSide postfix 快照与边界事件时间线生效；
        // 模板元数据与加载基线快照为有界常驻观测，不受此开关控制。默认关。
        WallSpotDiagnostics = config.Bind("World", "WallSpotDiagnostics", false,
            "墙基机制诊断日志（边界事件时间线/生成点同步性取证用；平时保持关闭）");

        // 一次性维护（issue #131/#132，用户授权）：清除伪装成原生的等差梯子
        // 遗留塔基（每侧 ≥4 连续等距段的内部点，两端保留；未购、全套安全
        // 检查；真原生间距不规则不受影响）。运行一轮后自动关闭。
        TowerLadderCleanup = config.Bind("World", "TowerLadderCleanup", false,
            "一次性维护：清除等差梯子遗留塔基（自动关闭）");

        EnemyCountMultiplier = config.Bind("Enemy", "EnemyCountMultiplier", 1f,
            "每波怪物数量倍率（1-5x）");

        EnemyTimelineSpeed = config.Bind("Enemy", "EnemyTimelineSpeed", 1f,
            "怪物时间线推进速度倍率（1-5x）");
        EnemyDoubleHealth = config.Bind("Enemy", "EnemyDoubleHealth", false,
            "开启后敌方怪物承受伤害折半（带奇偶余数累加，等效两倍血量），不影响普通小怪面具与巨人阶位");
        GreedGrowBossEnabled = config.Bind("Enemy", "GreedGrowBossEnabled", false,
            "普通敌方贪婪首次破面具或受到致命伤时，有概率变身为巨人。");
        GreedGrowBossStartDay = config.Bind("Enemy", "GreedGrowBossStartDay", 10,
            new ConfigDescription("贪婪狂化开始判定的天数", new AcceptableValueRange<int>(1, 50)));
        GreedGrowBossMaxChancePercent = config.Bind("Enemy", "GreedGrowBossMaxChancePercent", 5,
            new ConfigDescription("贪婪狂化常规概率上限（百分比）", new AcceptableValueRange<int>(1, 20)));
        GreedHurlerEnabled = config.Bind("Enemy", "GreedHurlerEnabled", true,
            "在常规夜晚与血月波次混编可跨墙抛掷小贪婪的精英。");
        GreedHurlerStartDay = config.Bind("Enemy", "GreedHurlerStartDay", 15,
            new ConfigDescription("巨臂抛掷怪在常规夜晚开始出现的天数", new AcceptableValueRange<int>(1, 50)));
        int greedHurlerStartDay = Math.Clamp(GreedHurlerStartDay.Value, 1, 50);
        if (GreedHurlerStartDay.Value != greedHurlerStartDay) GreedHurlerStartDay.Value = greedHurlerStartDay;
        UnifiedBiomeEnemiesEnabled = config.Bind("Enemy", "UnifiedBiomeEnemiesEnabled", true,
            "全生态统一出现螃蟹、贪婪骑士与弓手、背偷冠与铁拳大胖子，埃及爬树虫保持专属。");

        // ---- Cooldown（2026-08-24 需求：神器/坐骑 CD 各一个面板滑块，最多缩到原版 1/5）----
        // 神器默认 0.375 = 现行强化值 11.25/30：装上即维持既有手感；1.0 = 原版 30 秒。
        StaffCooldownMultiplier = config.Bind("Cooldown", "StaffCooldownMultiplier", 0.375f,
            "神器权杖CD倍率（0.2=最短，为原版1/5；1.0=原版30秒）");

        FlailOfAnubisCooldownMultiplier = config.Bind("Cooldown", "FlailOfAnubisCooldownMultiplier", 1.0f,
            "埃及阿努比斯连枷CD倍率（0.2=最短，为原版1/5；1.0=原版60秒）");

        ArtefactBoostEnabled = config.Bind("Artefacts", "ArtefactBoostEnabled", false, "启用神器增强");
        ThorLightningStrikeCount = config.Bind("Artefacts", "ThorLightningStrikeCount", 6, "雷神之锤落雷数（6/10/15/20/25）");
        ArtemisBowArrowCount = config.Bind("Artefacts", "ArtemisBowArrowCount", 6, "阿耳忒弥斯之弓箭数（6/12/18/24/30/36）");
        int thorStrikes = ArtefactBoostPolicy.SanitizeThorStrikes(ThorLightningStrikeCount.Value);
        if (thorStrikes != ThorLightningStrikeCount.Value) ThorLightningStrikeCount.Value = thorStrikes;
        int artemisArrows = ArtefactBoostPolicy.SanitizeArtemisArrows(ArtemisBowArrowCount.Value);
        if (artemisArrows != ArtemisBowArrowCount.Value) ArtemisBowArrowCount.Value = artemisArrows;
        AutoRestockPikemenEnabled = config.Bind("AutoRestock", "PikemenEnabled", false, "自动补货长矛");
        AutoRestockPikemenLeftTarget = config.Bind("AutoRestock", "PikemenLeftTarget", 15, new ConfigDescription("长枪兵左翼目标", new AcceptableValueRange<int>(0, 200)));
        AutoRestockPikemenRightTarget = config.Bind("AutoRestock", "PikemenRightTarget", 15, new ConfigDescription("长枪兵右翼目标", new AcceptableValueRange<int>(0, 200)));
        AutoRestockJavelinThrowersEnabled = config.Bind("AutoRestock", "JavelinThrowersEnabled", false, "自动补货标枪（仅埃及）");
        AutoRestockJavelinThrowersTarget = config.Bind("AutoRestock", "JavelinThrowersTarget", 15, new ConfigDescription("标枪兵目标", new AcceptableValueRange<int>(1, 200)));

        CrossWorldArtefactsEnabled = config.Bind("Artefacts", "CrossWorldArtefactsEnabled", true,
            "北欧、希腊、埃及的城镇可交换外来神器。");
        OtherArtefactCooldownMultiplier = config.Bind("Cooldown", "OtherArtefactCooldownMultiplier", 1.0f,
            "其他神器CD倍率（0.2=最短，为原版1/5；1.0=原版；统一作用于拉神法杖/亡灵书/弓/铁匠锤/美杜莎盾/雷神锤/海拉之首）");

        FlailOfAnubisWarriorCount = config.Bind("Artefact", "FlailOfAnubisWarriorCount", AnubisFlailPolicy.OriginalWarriorCount,
            new ConfigDescription("埃及连枷与希腊三头犬召唤的阿努比斯战士数量（0-16，默认4名）",
                new AcceptableValueRange<int>(AnubisFlailPolicy.MinWarriorCount, AnubisFlailPolicy.MaxWarriorCount)));
        FlailOfAnubisGreeceSquadCount = config.Bind("Artefact", "FlailOfAnubisGreeceSquadCount", AnubisFlailPolicy.DefaultGreeceSquadCount,
            new ConfigDescription("埃及连枷与希腊三头犬召唤的希腊亡灵小队数（0-4队，含三头犬原生首队）",
                new AcceptableValueRange<int>(AnubisFlailPolicy.MinSquadCount, AnubisFlailPolicy.MaxSquadCount)));
        FlailOfAnubisNorseSquadCount = config.Bind("Artefact", "FlailOfAnubisNorseSquadCount", AnubisFlailPolicy.DefaultNorseSquadCount,
            new ConfigDescription("埃及连枷与希腊三头犬召唤的北欧亡灵小队数（0-4队，每队1队长+4弓手）",
                new AcceptableValueRange<int>(AnubisFlailPolicy.MinSquadCount, AnubisFlailPolicy.MaxSquadCount)));

        // 坐骑默认 1.0（原版）：各坐骑原生 CD 不同（prefab 序列化值），倍率统一乘在原生值上。
        SteedCooldownMultiplier = config.Bind("Cooldown", "SteedCooldownMultiplier", 1.0f,
            "坐骑技能CD倍率（0.2=最短，为原生1/5；1.0=原生）");

        BeggarSpawnIntervalSeconds = config.Bind("Population", "BeggarSpawnIntervalSeconds", DefaultBeggarSpawnIntervalSeconds,
            new ConfigDescription("乞丐刷新间隔（游戏秒，1-120）；正常协调器按此间隔补员，原生回退最短约6秒",
                new AcceptableValueRange<int>(1, 120)));
        BeggarCampCapacity = config.Bind("Population", "BeggarCampCapacity", DefaultBeggarCampCapacity,
            new ConfigDescription("每个帐篷的补员上限（1-20）；仅影响后续刷新，降低上限或读档不删除已有乞丐",
                new AcceptableValueRange<int>(1, 20)));
        NonNorseWorkerSpeedEnabled = config.Bind("Population", "NonNorseWorkerSpeedEnabled", true,
            "非北欧工匠（含埃及纸莎草工匠）的走路和跑步速度提升至 1.5 倍");
        NorsePeasantSpeedEnabled = config.Bind("Population", "NorsePeasantSpeedEnabled", true,
            "北欧持矛平民的走路和跑步速度提升至 1.5 倍");
#if (IL2CPP || MONO) && !ANDROID && BIE
        NonNorseWorkerSpeedEnabled.SettingChanged += PatchRoles_WorkerSpeedCombat.OnWorkerSpeedSettingChanged;
        NorsePeasantSpeedEnabled.SettingChanged += PatchRoles_WorkerSpeedCombat.OnPeasantSpeedSettingChanged;
        Enabled.SettingChanged += PatchRoles_WorkerSpeedCombat.OnModEnabledChanged;
        BottomlessPurseEnabled.SettingChanged += PatchEconomy_BottomlessPurse.OnSettingChanged;
        Enabled.SettingChanged += PatchEconomy_BottomlessPurse.OnSettingChanged;
#endif

        // 人口设置由中央协调器在主线程的现有0.5秒核对周期读取，不订阅Unity事件。
        Wallet.InfiniteMoney = false;

        // CD 倍率改动 → 对在场实例重跑 profile。
        // 面板滑块在主线程（OnGUI）触发；事件低频，patch 侧 FindObjectsOfType 全量扫可接受。
        // 这些 patch 本身都有读取点前缀（每次使用时重算），此处仅让字段即时一致并留日志，
        // 正确性不依赖本回调。
        StaffCooldownMultiplier.SettingChanged += PatchDivine_HermesStaff.OnStaffCooldownMultiplierChanged;
        FlailOfAnubisCooldownMultiplier.SettingChanged += PatchDivine_AnubisFlail.OnSettingsChanged;
        FlailOfAnubisWarriorCount.SettingChanged += PatchDivine_AnubisFlail.OnSettingsChanged;
        Enabled.SettingChanged += PatchDivine_AnubisFlail.OnSettingsChanged;
        OtherArtefactCooldownMultiplier.SettingChanged += PatchDivine_OtherArtefactCooldown.OnCooldownSettingsChanged;
        Enabled.SettingChanged += PatchDivine_OtherArtefactCooldown.OnCooldownSettingsChanged;
        Enabled.SettingChanged += PatchDivine_ArtefactBoost.OnSettingsChanged;
        ArtefactBoostEnabled.SettingChanged += PatchDivine_ArtefactBoost.OnSettingsChanged;
        ThorLightningStrikeCount.SettingChanged += PatchDivine_ArtefactBoost.OnSettingsChanged;
        ArtemisBowArrowCount.SettingChanged += PatchDivine_ArtefactBoost.OnSettingsChanged;
        SteedCooldownMultiplier.SettingChanged += PatchRide_SteedCooldown.OnMultiplierChanged;
    }

    internal static void NormalizeSpeedMultiplier(ConfigFile config)
    {
        float raw = SpeedMultiplier.Value;
        float clean = PlayerSpeedPolicy.Sanitize(raw, PlayerSpeedPolicy.DefaultMultiplier);
        if (raw.Equals(clean)) return;
        bool save = config.SaveOnConfigSet;
        config.SaveOnConfigSet = false;
        try { SpeedMultiplier.Value = clean; }
        finally { config.SaveOnConfigSet = save; }
        if (save) config.Save();
    }

    internal static void MigrateSidedRestockTargets(ConfigFile config)
    {
        bool save = config.SaveOnConfigSet;
        bool changed = false;
        config.SaveOnConfigSet = false;
        try
        {
            if (!SidedTargetsMigrated.Value)
            {
                CopyDefault(AutoRestockNinjasTarget, AutoRestockNinjasLeftTarget, AutoRestockNinjasRightTarget);
                CopyDefault(AutoRestockBerserkersTarget, AutoRestockBerserkersLeftTarget, AutoRestockBerserkersRightTarget);
                CopyDefault(AutoRestockCatapultBarrelsTarget, AutoRestockCatapultBarrelsLeftTarget, AutoRestockCatapultBarrelsRightTarget);
                CopyDefault(AutoRestockFireTowerAmmoTarget, AutoRestockFireTowerAmmoLeftTarget, AutoRestockFireTowerAmmoRightTarget, 12);
                SidedTargetsMigrated.Value = true;
                changed = true;
            }
            ClampTarget(AutoRestockPapyrusScrollsTarget, 1, 4);
            ClampTarget(AutoRestockForgeSwordsTarget, 1, 4);
            ClampTarget(AutoRestockFireTowerAmmoTarget, 0, 12);
            ClampTarget(AutoRestockFireTowerAmmoLeftTarget, 0, 12);
            ClampTarget(AutoRestockFireTowerAmmoRightTarget, 0, 12);
        }
        finally { config.SaveOnConfigSet = save; }
        if (save && changed) config.Save();

        static void CopyDefault(ConfigEntry<int> legacy, ConfigEntry<int> left, ConfigEntry<int> right, int max = 200)
        {
            int value = Math.Clamp(legacy.Value, 0, max);
            if (left.Value == 15 || (max == 12 && left.Value == 12)) left.Value = value;
            if (right.Value == 15 || (max == 12 && right.Value == 12)) right.Value = value;
        }

        void ClampTarget(ConfigEntry<int> entry, int min, int max)
        {
            int value = Math.Clamp(entry.Value, min, max);
            if (value == entry.Value) return;
            entry.Value = value;
            changed = true;
        }
    }

}
