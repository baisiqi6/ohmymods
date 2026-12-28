using System;
using System.Globalization;
using MelonLoader;

namespace KingdomEnhancedMod;

internal static class ModConfig
{
    private const string CategoryIdentifier = "OhMyMods.Android";

    // 与 PC ModConfig 同源的补员默认值（Constants同PC 120/4）。
    internal const int DefaultBeggarSpawnIntervalSeconds = 120;
    internal const int DefaultBeggarCampCapacity = 4;

    internal const int DefaultNativeGemChestBonus = 4;
    internal const int MaxNativeGemChestBonus = 10;

    // 会话总开关：无 UI、不持久化（不建 MelonPreferences entry），保留给现有消费者
    // （OptionalQoLScope.IsActive / PatchWorld_Mover / PatchWorld_EnemyManager 闸门）读取 .Value。
    internal sealed class Setting<T> { internal T Value; internal Setting(T value) { Value = value; } }
    internal static readonly Setting<bool> Enabled = new(true);

    // 全局设置使用 loader 标准 MelonPreferences（UserData/MelonPreferences.cfg 的
    // [OhMyMods.Android] 分节，不 SetFilePath 自写路径）。Initialize() 由 Operator 在
    // OnInitializeMelon 的所有 patch 注册与任何 UI 读取之前调用一次。
    private static bool initialized;
    private static MelonPreferences_Category category;
    internal static Func<MelonPreferences_Category, bool> SaveInterceptor = null;
    internal const int DefaultTargetFrameRate = 60;
    internal static readonly int[] TargetFrameRateOptions = { 60, 90, 120 };
    internal static MelonPreferences_Entry<int> TargetFrameRate;
    internal static Action<MelonPreferences_Category> DeviceSaveInterceptor = null;
    private static Action<int> targetFrameRateChanged;

    internal static MelonPreferences_Entry<float> SpeedMultiplier;
    internal static MelonPreferences_Entry<bool> InfiniteSteedStamina;
    internal static MelonPreferences_Entry<bool> HoldPurchaseEnabled;
    internal static MelonPreferences_Entry<bool> PetGuardEnabled;
    internal static MelonPreferences_Entry<bool> CrownStealerSlowdownEnabled;
    internal static MelonPreferences_Entry<bool> KnightRecruitRangeEnabled;
    // Controls explicit role hook registration on the next load, not the shared scope or farm cats.
    internal static MelonPreferences_Entry<bool> RoleScaleEnabled;
    internal static MelonPreferences_Entry<bool> GiantificationEnabled;
    internal static MelonPreferences_Entry<float> GiantificationScale;
    private static Action giantificationChanged;
    internal static MelonPreferences_Entry<bool> WallEngineerEnabled;
    // Explicit hook choice is consumed once at startup; saved points remain native Persistent objects.
    internal static MelonPreferences_Entry<bool> WorldLayoutEnabled;
    internal static MelonPreferences_Entry<bool> CrossWorldMountsEnabled;
    internal static MelonPreferences_Entry<bool> ZhugeKongmingEnabled;
    internal static MelonPreferences_Entry<bool> TeleporterNetworkEnabled;
#if ANDROID
    internal static MelonPreferences_Entry<bool> EgyptFleetBoatsEnabled;
    internal static MelonPreferences_Entry<bool> EgyptBannerBoostEnabled;
#endif
    internal static MelonPreferences_Entry<bool> IslandMapEnabled;
    internal static MelonPreferences_Entry<float> TowerSpotMultiplier;
    internal static MelonPreferences_Entry<float> WallSpotMultiplier;
    internal static MelonPreferences_Entry<bool> TowerLadderCleanup;
    internal static MelonPreferences_Entry<bool> WallSpotDiagnostics;
    internal static MelonPreferences_Entry<bool> DivineParametersEnabled;
    internal static MelonPreferences_Entry<bool> PanelMoonlitTheme;
    internal static MelonPreferences_Entry<bool> CalendarEnabled;
    internal static MelonPreferences_Entry<bool> LanDirectConnectEnabled;
    internal static MelonPreferences_Entry<bool> ShowCalendarHud => CalendarEnabled;
    internal static MelonPreferences_Entry<bool> ShowPopulationHud;
    internal static MelonPreferences_Entry<float> EnemyCountMultiplier;
    internal static MelonPreferences_Entry<float> EnemyTimelineSpeed;
    internal static MelonPreferences_Entry<bool> EnemyDoubleHealth;
    internal static MelonPreferences_Entry<bool> GreedGrowBossEnabled;
    internal static MelonPreferences_Entry<int> GreedGrowBossStartDay;
    internal static MelonPreferences_Entry<int> GreedGrowBossMaxChancePercent;
    internal static MelonPreferences_Entry<bool> GreedHurlerEnabled;
    internal static MelonPreferences_Entry<int> GreedHurlerStartDay;
    internal static MelonPreferences_Entry<bool> UnifiedBiomeEnemiesEnabled;
    internal static MelonPreferences_Entry<float> SteedCooldownMultiplier;
    internal static MelonPreferences_Entry<float> StaffCooldownMultiplier;
    internal static MelonPreferences_Entry<float> FlailOfAnubisCooldownMultiplier;
    public static MelonPreferences_Entry<bool> CrossWorldArtefactsEnabled;
    internal static MelonPreferences_Entry<float> OtherArtefactCooldownMultiplier;
    internal static MelonPreferences_Entry<bool> ArtefactBoostEnabled;
    internal static MelonPreferences_Entry<int> ThorLightningStrikeCount;
    internal static MelonPreferences_Entry<int> ArtemisBowArrowCount;
    internal static MelonPreferences_Entry<bool> AutoRestockPikemenEnabled;
    internal static MelonPreferences_Entry<int> AutoRestockPikemenLeftTarget;
    internal static MelonPreferences_Entry<int> AutoRestockPikemenRightTarget;
    internal static MelonPreferences_Entry<bool> AutoRestockJavelinThrowersEnabled;
    internal static MelonPreferences_Entry<int> AutoRestockJavelinThrowersTarget;
    internal static MelonPreferences_Entry<int> FlailOfAnubisWarriorCount;
    internal static MelonPreferences_Entry<int> FlailOfAnubisGreeceSquadCount;
    internal static MelonPreferences_Entry<int> FlailOfAnubisNorseSquadCount;
    internal static MelonPreferences_Entry<bool> HermesHeadwearEnabled;
    internal static MelonPreferences_Entry<int> HermesHeadwearChancePercent;
    internal static MelonPreferences_Entry<bool> FarmCatsEnabled;
    internal static MelonPreferences_Entry<bool> FarmPastureEnabled;
    internal static MelonPreferences_Entry<bool> ForeignMercenariesEnabled;
    internal static MelonPreferences_Entry<bool> CitizenSettlementEnabled;
    internal static MelonPreferences_Entry<bool> TradingPostCaravanEnabled;
    internal static MelonPreferences_Entry<bool> MetroOutpostEnabled;
    internal static MelonPreferences_Entry<bool> FastBuild;
    internal static MelonPreferences_Entry<bool> BoatCapacityEnabled;
    internal static MelonPreferences_Entry<float> MapSizeMultiplier;
    internal static MelonPreferences_Entry<bool> FastForestRecedeEnabled;
    internal static MelonPreferences_Entry<bool> DeerPopulationEnabled;
    internal static MelonPreferences_Entry<bool> DenseThicketsEnabled;
    internal static MelonPreferences_Entry<bool> NightDepartureEnabled;
    // 营地补员批（Issue #184）：换一批门 + 容量/间隔两个档位；加载只做边界 clamp，运行期请求走真实事件。
    internal static MelonPreferences_Entry<bool> PopulationEnabled;
    internal static MelonPreferences_Entry<int> BeggarCampCapacity;
    internal static MelonPreferences_Entry<int> BeggarSpawnIntervalSeconds;
    internal static MelonPreferences_Entry<bool> NonNorseWorkerSpeedEnabled;
    internal static MelonPreferences_Entry<bool> NorsePeasantSpeedEnabled;

    internal static MelonPreferences_Entry<bool> MusketeerEnabled;
    internal static MelonPreferences_Entry<bool> HeavyShieldEnabled;
    internal static MelonPreferences_Entry<bool> CoinCourierEnabled;
    internal static MelonPreferences_Entry<int> CoinCourierRecruitPrice;
    internal static MelonPreferences_Entry<int> CoinCourierPurseCapacity;
    internal static MelonPreferences_Entry<int> CoinCourierMaxCoinsPerVisit;
    internal static MelonPreferences_Entry<float> CoinCourierKnightCooldown;
    internal static MelonPreferences_Entry<bool> HeroArcherEnabled;
    internal static MelonPreferences_Entry<float> CrossbowRecruitmentRatio;
    internal static MelonPreferences_Entry<bool> ArcherScatterEnabled;
    internal static MelonPreferences_Entry<bool> ArcherRateEnabled;
    internal static MelonPreferences_Entry<int> ArcherVolleyCount;
    internal static MelonPreferences_Entry<float> ArcherRateMultiplier;
    internal static MelonPreferences_Entry<bool> ArcherImpactEnabled;

    // Shared AutoRestock settings: real entries with the PC defaults and load-time target bounds.
    internal static MelonPreferences_Entry<bool> AutoRestockWorkersEnabled;
    internal static MelonPreferences_Entry<bool> AutoRestockArchersEnabled;
    internal static MelonPreferences_Entry<bool> AutoRestockNinjasEnabled;
    internal static MelonPreferences_Entry<bool> AutoRestockBerserkersEnabled;
    internal static MelonPreferences_Entry<bool> AutoRestockPeasantsEnabled;
    internal static MelonPreferences_Entry<bool> AutoRestockCitizenHallsEnabled;
    internal static MelonPreferences_Entry<bool> AutoRestockFarmersEnabled;
    internal static MelonPreferences_Entry<bool> AutoRestockCatapultBarrelsEnabled;
    internal static MelonPreferences_Entry<bool> AutoRestockFireTowerAmmoEnabled;
    internal static MelonPreferences_Entry<bool> AutoRestockMusketeersEnabled, AutoRestockPapyrusScrollsEnabled, AutoRestockForgeSwordsEnabled;
    internal static MelonPreferences_Entry<bool> AutoRestockBerserkerTowersEnabled, AutoRestockKnightTowersEnabled;
    internal static MelonPreferences_Entry<int> AutoRestockWorkersTarget;
    internal static MelonPreferences_Entry<int> AutoRestockArchersTarget;
    internal static MelonPreferences_Entry<int> AutoRestockNinjasTarget;
    internal static MelonPreferences_Entry<int> AutoRestockBerserkersTarget;
    internal static MelonPreferences_Entry<int> AutoRestockPeasantsTarget;
    internal static MelonPreferences_Entry<int> AutoRestockCitizenHallsTarget;
    internal static MelonPreferences_Entry<int> AutoRestockFarmersTarget;
    internal static MelonPreferences_Entry<int> AutoRestockCatapultBarrelsTarget;
    internal static MelonPreferences_Entry<int> AutoRestockFireTowerAmmoTarget;
    internal static MelonPreferences_Entry<int> AutoRestockMusketeersTarget, AutoRestockPapyrusScrollsTarget, AutoRestockForgeSwordsTarget;
    internal static MelonPreferences_Entry<int> AutoRestockNinjasLeftTarget;
    internal static MelonPreferences_Entry<int> AutoRestockNinjasRightTarget;
    internal static MelonPreferences_Entry<int> AutoRestockBerserkersLeftTarget;
    internal static MelonPreferences_Entry<int> AutoRestockBerserkersRightTarget;
    internal static MelonPreferences_Entry<int> AutoRestockCatapultBarrelsLeftTarget;
    internal static MelonPreferences_Entry<int> AutoRestockCatapultBarrelsRightTarget;
    internal static MelonPreferences_Entry<int> AutoRestockFireTowerAmmoLeftTarget;
    internal static MelonPreferences_Entry<int> AutoRestockFireTowerAmmoRightTarget;
    internal static MelonPreferences_Entry<bool> SidedTargetsMigrated;
    internal static MelonPreferences_Entry<int> NativeGemChestBonus;
    internal static MelonPreferences_Entry<bool> AutoTaxCollectionEnabled;

    private static Action anubisFlailChanged;
    private static Action otherArtefactChanged;
    private static Action artefactBoostChanged;

    internal static void SetArtefactBoostCallback(Action refresh) => artefactBoostChanged = refresh;
    private static Action hermesHeadwearChanged;
    private static Action workerSpeedChanged;
    private static Action peasantSpeedChanged;
    private static Action<bool> lanDirectConnectChanged;

    internal static void SetArtefactCallbacks(Action onAnubisFlailChanged, Action onOtherArtefactChanged)
    {
        anubisFlailChanged = onAnubisFlailChanged;
        otherArtefactChanged = onOtherArtefactChanged;
    }

    internal static void SetHermesHeadwearCallback(Action onHermesHeadwearChanged)
        => hermesHeadwearChanged = onHermesHeadwearChanged;

    internal static void SetLanDirectConnectCallback(Action<bool> onChanged)
        => lanDirectConnectChanged = onChanged;

    internal static void SetWorkerSpeedCallbacks(Action onWorkerSpeedChanged, Action onPeasantSpeedChanged)
    {
        workerSpeedChanged = onWorkerSpeedChanged;
        peasantSpeedChanged = onPeasantSpeedChanged;
    }

    internal static void NotifyProfileApplied()
    {
        try { if (FlailOfAnubisCooldownMultiplier != null) anubisFlailChanged?.Invoke(); } catch { }
        try { if (OtherArtefactCooldownMultiplier != null) otherArtefactChanged?.Invoke(); } catch { }
        try { if (ArtefactBoostEnabled != null) artefactBoostChanged?.Invoke(); } catch { }
        try { if (HermesHeadwearEnabled != null) hermesHeadwearChanged?.Invoke(); } catch { }
    }

    internal static void Initialize()
    {
        if (initialized) return;
        initialized = true;
        category = MelonPreferences.CreateCategory(CategoryIdentifier);
        // CreateEntry 内部经 File.SetupEntryFromRawValue 把 cfg 已存值吸入 entry（实际 IL
        // 已核），键缺失时保留默认值；不需要额外的 Load/每帧读回。
        TargetFrameRate = category.CreateEntry<int>("TargetFrameRate", DefaultTargetFrameRate);
        TargetFrameRate.Value = SanitizeTargetFrameRate(TargetFrameRate.Value);
        SpeedMultiplier = category.CreateEntry<float>("SpeedMultiplier", 1f);
        InfiniteSteedStamina = category.CreateEntry<bool>("InfiniteSteedStamina", false);
        HoldPurchaseEnabled = category.CreateEntry<bool>("HoldPurchaseEnabled", false);
        PetGuardEnabled = category.CreateEntry<bool>("PetGuardEnabled", false);
        CrownStealerSlowdownEnabled = category.CreateEntry<bool>("CrownStealerSlowdownEnabled", false);
        KnightRecruitRangeEnabled = category.CreateEntry<bool>("KnightRecruitRangeEnabled", false);
        RoleScaleEnabled = category.CreateEntry<bool>("RoleScaleEnabled", false);
        GiantificationEnabled = category.CreateEntry<bool>("GiantificationEnabled", true);
        GiantificationScale = category.CreateEntry<float>("GiantificationScale", 1.75f);
        GiantificationScale.Value = SanitizeScale(GiantificationScale.Value);
        WallEngineerEnabled = category.CreateEntry<bool>("WallEngineerEnabled", false);
        WorldLayoutEnabled = category.CreateEntry<bool>("WorldLayoutEnabled", false);
        TowerSpotMultiplier = category.CreateEntry<float>("TowerSpotMultiplier", 1f);
        WallSpotMultiplier = category.CreateEntry<float>("WallSpotMultiplier", 1f);
        TowerLadderCleanup = category.CreateEntry<bool>("TowerLadderCleanup", false);
        WallSpotDiagnostics = category.CreateEntry<bool>("WallSpotDiagnostics", false);
        DivineParametersEnabled = category.CreateEntry<bool>("DivineParametersEnabled", false);
        PanelMoonlitTheme = category.CreateEntry<bool>("PanelMoonlitTheme", false);
        CalendarEnabled = category.CreateEntry<bool>("CalendarEnabled", false);
        ShowPopulationHud = category.CreateEntry<bool>("ShowPopulationHud", true);
        EnemyCountMultiplier = category.CreateEntry<float>("EnemyCountMultiplier", 1f);
        EnemyTimelineSpeed = category.CreateEntry<float>("EnemyTimelineSpeed", 1f);
        EnemyDoubleHealth = category.CreateEntry<bool>("EnemyDoubleHealth", false);
        GreedGrowBossEnabled = category.CreateEntry<bool>("GreedGrowBossEnabled", false);
        GreedGrowBossStartDay = category.CreateEntry<int>("GreedGrowBossStartDay", 10);
        GreedGrowBossMaxChancePercent = category.CreateEntry<int>("GreedGrowBossMaxChancePercent", 5);
        GreedGrowBossStartDay.Value = Math.Clamp(GreedGrowBossStartDay.Value, 1, 50);
        GreedGrowBossMaxChancePercent.Value = Math.Clamp(GreedGrowBossMaxChancePercent.Value, 1, 20);
        GreedHurlerEnabled = category.CreateEntry<bool>("GreedHurlerEnabled", true);
        GreedHurlerStartDay = category.CreateEntry<int>("GreedHurlerStartDay", 15);
        GreedHurlerStartDay.Value = Math.Clamp(GreedHurlerStartDay.Value, 1, 50);
        UnifiedBiomeEnemiesEnabled = category.CreateEntry<bool>("UnifiedBiomeEnemiesEnabled", true);
        SteedCooldownMultiplier = category.CreateEntry<float>("SteedCooldownMultiplier", 1f);
        StaffCooldownMultiplier = category.CreateEntry<float>("StaffCooldownMultiplier", 1f);
        FlailOfAnubisCooldownMultiplier = category.CreateEntry<float>("FlailOfAnubisCooldownMultiplier", 1f);
        CrossWorldArtefactsEnabled = category.CreateEntry<bool>("CrossWorldArtefactsEnabled", true);
        OtherArtefactCooldownMultiplier = category.CreateEntry<float>("OtherArtefactCooldownMultiplier", 1f);
        ArtefactBoostEnabled = category.CreateEntry<bool>("ArtefactBoostEnabled", false);
        ThorLightningStrikeCount = category.CreateEntry<int>("ThorLightningStrikeCount", 6);
        ArtemisBowArrowCount = category.CreateEntry<int>("ArtemisBowArrowCount", 6);
        AutoRestockPikemenEnabled = category.CreateEntry<bool>("PikemenEnabled", false);
        AutoRestockPikemenLeftTarget = category.CreateEntry<int>("PikemenLeftTarget", 15);
        AutoRestockPikemenRightTarget = category.CreateEntry<int>("PikemenRightTarget", 15);
        AutoRestockJavelinThrowersEnabled = category.CreateEntry<bool>("JavelinThrowersEnabled", false);
        AutoRestockJavelinThrowersTarget = category.CreateEntry<int>("JavelinThrowersTarget", 15);
        FlailOfAnubisWarriorCount = category.CreateEntry<int>("FlailOfAnubisWarriorCount", 4);
        FlailOfAnubisGreeceSquadCount = category.CreateEntry<int>("FlailOfAnubisGreeceSquadCount", 2);
        FlailOfAnubisNorseSquadCount = category.CreateEntry<int>("FlailOfAnubisNorseSquadCount", 2);
        HermesHeadwearEnabled = category.CreateEntry<bool>("HermesHeadwearEnabled", true);
        HermesHeadwearChancePercent = category.CreateEntry<int>("HermesHeadwearChancePercent", 30);
        HermesHeadwearChancePercent.Value = Math.Clamp(HermesHeadwearChancePercent.Value, 0, 100);
        FarmCatsEnabled = category.CreateEntry<bool>("FarmCatsEnabled", false);
        FarmPastureEnabled = category.CreateEntry<bool>("FarmPastureEnabled", true);
        ForeignMercenariesEnabled = category.CreateEntry<bool>("ForeignMercenariesEnabled", true);
        TradingPostCaravanEnabled = category.CreateEntry<bool>("TradingPostCaravanEnabled", true);
        MetroOutpostEnabled = category.CreateEntry<bool>("MetroOutpostEnabled", false);
        CitizenSettlementEnabled = category.CreateEntry<bool>("CitizenSettlementEnabled", true);
        FastBuild = category.CreateEntry<bool>("FastBuild", false);
        BoatCapacityEnabled = category.CreateEntry<bool>("BoatCapacityEnabled", false);
        MapSizeMultiplier = category.CreateEntry<float>("MapSizeMultiplier", 1f);
        FastForestRecedeEnabled = category.CreateEntry<bool>("FastForestRecedeEnabled", false);
        DeerPopulationEnabled = category.CreateEntry<bool>("DeerPopulationEnabled", false);
        DenseThicketsEnabled = category.CreateEntry<bool>("DenseThicketsEnabled", false);
        NightDepartureEnabled = category.CreateEntry<bool>("NightDepartureEnabled", false);
        PopulationEnabled = category.CreateEntry<bool>("PopulationEnabled", false);
        BeggarCampCapacity = category.CreateEntry<int>("BeggarCampCapacity", DefaultBeggarCampCapacity);
        BeggarSpawnIntervalSeconds = category.CreateEntry<int>("BeggarSpawnIntervalSeconds", DefaultBeggarSpawnIntervalSeconds);
        NonNorseWorkerSpeedEnabled = category.CreateEntry<bool>("NonNorseWorkerSpeedEnabled", true);
        NorsePeasantSpeedEnabled = category.CreateEntry<bool>("NorsePeasantSpeedEnabled", true);
        MusketeerEnabled = category.CreateEntry<bool>("MusketeerEnabled", false);
        HeavyShieldEnabled = category.CreateEntry<bool>("HeavyShieldEnabled", false);
        CoinCourierEnabled = category.CreateEntry<bool>("CoinCourierEnabled", true);
        CoinCourierRecruitPrice = category.CreateEntry<int>("CoinCourierRecruitPrice", 8);
        CoinCourierPurseCapacity = category.CreateEntry<int>("CoinCourierPurseCapacity", 12);
        CoinCourierMaxCoinsPerVisit = category.CreateEntry<int>("CoinCourierMaxCoinsPerVisit", 4);
        CoinCourierKnightCooldown = category.CreateEntry<float>("CoinCourierKnightCooldown", 15f);
        HeroArcherEnabled = category.CreateEntry<bool>("HeroArcherEnabled", false);
        CrossbowRecruitmentRatio = category.CreateEntry<float>("CrossbowRecruitmentRatio", CrossbowRatioPolicy.Default);
        ArcherScatterEnabled = category.CreateEntry<bool>("ArcherScatterEnabled", false);
        ArcherRateEnabled = category.CreateEntry<bool>("ArcherRateEnabled", false);
        ArcherVolleyCount = category.CreateEntry<int>("ArcherVolleyCount", 3);
        ArcherRateMultiplier = category.CreateEntry<float>("ArcherRateMultiplier", 1.5f);
        ArcherImpactEnabled = category.CreateEntry<bool>("ArcherImpactEnabled", false);
        // 手工编辑 cfg 可能写入越界值，在加载边界做唯一一次 clamp（不使用 validator：未证实
        // 可构造 ValueValidator 子类）；运行期不读回、不重试、不静默替换默认值。
        SpeedMultiplier.Value = PlayerSpeedPolicy.Sanitize(SpeedMultiplier.Value, PlayerSpeedPolicy.MinMultiplier);
        EnemyCountMultiplier.Value = SanitizeMultiplier("EnemyCountMultiplier", EnemyCountMultiplier.Value, 1f, 5f);
        EnemyTimelineSpeed.Value = SanitizeMultiplier("EnemyTimelineSpeed", EnemyTimelineSpeed.Value, 1f, 5f);
        SteedCooldownMultiplier.Value = SanitizeMultiplier("SteedCooldownMultiplier", SteedCooldownMultiplier.Value, 0.2f, 1f);
        StaffCooldownMultiplier.Value = SanitizeMultiplier("StaffCooldownMultiplier", StaffCooldownMultiplier.Value, 0.2f, 1f);
        MapSizeMultiplier.Value = SanitizeMultiplier("MapSizeMultiplier", MapSizeMultiplier.Value, 1f, 5f);
        TowerSpotMultiplier.Value = SanitizeMultiplier("TowerSpotMultiplier", TowerSpotMultiplier.Value, 1f, 4f);
        WallSpotMultiplier.Value = SanitizeMultiplier("WallSpotMultiplier", WallSpotMultiplier.Value, 1f, 4f);
        // 合法载入值（1..20 / 1..120）保留；越界只在加载边界收敛一次，不落盘、不扫描、不写 native。
        BeggarCampCapacity.Value = Math.Clamp(BeggarCampCapacity.Value, 1, 20);
        BeggarSpawnIntervalSeconds.Value = Math.Clamp(BeggarSpawnIntervalSeconds.Value, 1, 120);
        CrossbowRecruitmentRatio.Value = CrossbowRatioPolicy.Normalize(CrossbowRecruitmentRatio.Value);
        ArcherVolleyCount.Value = Math.Clamp(ArcherVolleyCount.Value, 1, 3);
        ArcherRateMultiplier.Value = SanitizeMultiplier("ArcherRateMultiplier", ArcherRateMultiplier.Value, 1f, 2f);
        CoinCourierRecruitPrice.Value = Math.Clamp(CoinCourierRecruitPrice.Value, 1, 20);
        CoinCourierPurseCapacity.Value = Math.Clamp(CoinCourierPurseCapacity.Value, 1, 40);
        CoinCourierMaxCoinsPerVisit.Value = Math.Clamp(CoinCourierMaxCoinsPerVisit.Value, 1, 12);
        float courierCooldown = CoinCourierKnightCooldown.Value;
        if (!float.IsFinite(courierCooldown))
        {
            MelonLogger.Warning("ANDROID_SETTINGS_WARNING entry=CoinCourierKnightCooldown non-finite value fallback=15");
            courierCooldown = 15f;
        }
        CoinCourierKnightCooldown.Value = Math.Clamp(courierCooldown, 0f, 120f);

        AutoRestockWorkersEnabled = category.CreateEntry<bool>("WorkersEnabled", false);
        AutoRestockArchersEnabled = category.CreateEntry<bool>("ArchersEnabled", false);
        AutoRestockNinjasEnabled = category.CreateEntry<bool>("NinjasEnabled", false);
        AutoRestockBerserkersEnabled = category.CreateEntry<bool>("BerserkersEnabled", false);
        AutoRestockPeasantsEnabled = category.CreateEntry<bool>("PeasantsEnabled", false);
        AutoRestockCitizenHallsEnabled = category.CreateEntry<bool>("CitizenHallsEnabled", false);
        AutoRestockFarmersEnabled = category.CreateEntry<bool>("FarmersEnabled", false);
        AutoRestockCatapultBarrelsEnabled = category.CreateEntry<bool>("CatapultBarrelsEnabled", false);
        AutoRestockFireTowerAmmoEnabled = category.CreateEntry<bool>("FireTowerAmmoEnabled", false);
        AutoRestockMusketeersEnabled = category.CreateEntry<bool>("MusketeersEnabled", false);
        AutoRestockPapyrusScrollsEnabled = category.CreateEntry<bool>("PapyrusScrollsEnabled", false);
        AutoRestockForgeSwordsEnabled = category.CreateEntry<bool>("ForgeSwordsEnabled", true);
        AutoRestockBerserkerTowersEnabled = category.CreateEntry<bool>("BerserkerTowersEnabled", false);
        AutoRestockKnightTowersEnabled = category.CreateEntry<bool>("KnightTowersEnabled", false);
        AutoRestockWorkersTarget = category.CreateEntry<int>("WorkersTarget", 15);
        AutoRestockArchersTarget = category.CreateEntry<int>("ArchersTarget", 15);
        AutoRestockNinjasTarget = category.CreateEntry<int>("NinjasTarget", 15);
        AutoRestockBerserkersTarget = category.CreateEntry<int>("BerserkersTarget", 15);
        AutoRestockPeasantsTarget = category.CreateEntry<int>("PeasantsTarget", 15);
        AutoRestockCitizenHallsTarget = category.CreateEntry<int>("CitizenHallsTarget", 4);
        AutoRestockFarmersTarget = category.CreateEntry<int>("FarmersTarget", 15);
        AutoRestockCatapultBarrelsTarget = category.CreateEntry<int>("CatapultBarrelsTarget", 15);
        AutoRestockFireTowerAmmoTarget = category.CreateEntry<int>("FireTowerAmmoTarget", 12);
        AutoRestockMusketeersTarget = category.CreateEntry<int>("MusketeersTarget", 15);
        AutoRestockPapyrusScrollsTarget = category.CreateEntry<int>("PapyrusScrollsTarget", 4);
        AutoRestockForgeSwordsTarget = category.CreateEntry<int>("ForgeSwordsTarget", 4);
        AutoRestockNinjasLeftTarget = category.CreateEntry<int>("NinjasLeftTarget", 15);
        AutoRestockNinjasRightTarget = category.CreateEntry<int>("NinjasRightTarget", 15);
        AutoRestockBerserkersLeftTarget = category.CreateEntry<int>("BerserkersLeftTarget", 15);
        AutoRestockBerserkersRightTarget = category.CreateEntry<int>("BerserkersRightTarget", 15);
        AutoRestockCatapultBarrelsLeftTarget = category.CreateEntry<int>("CatapultBarrelsLeftTarget", 15);
        AutoRestockCatapultBarrelsRightTarget = category.CreateEntry<int>("CatapultBarrelsRightTarget", 15);
        AutoRestockFireTowerAmmoLeftTarget = category.CreateEntry<int>("FireTowerAmmoLeftTarget", 12);
        AutoRestockFireTowerAmmoRightTarget = category.CreateEntry<int>("FireTowerAmmoRightTarget", 12);
        SidedTargetsMigrated = category.CreateEntry<bool>("SidedTargetsMigrated", false);

        AutoRestockWorkersTarget.Value = Math.Clamp(AutoRestockWorkersTarget.Value, 1, 200);
        AutoRestockArchersTarget.Value = Math.Clamp(AutoRestockArchersTarget.Value, 1, 200);
        AutoRestockPeasantsTarget.Value = Math.Clamp(AutoRestockPeasantsTarget.Value, 1, 200);
        AutoRestockCitizenHallsTarget.Value = Math.Clamp(AutoRestockCitizenHallsTarget.Value, 1, 6);
        AutoRestockFarmersTarget.Value = Math.Clamp(AutoRestockFarmersTarget.Value, 1, 200);
        AutoRestockMusketeersTarget.Value = Math.Clamp(AutoRestockMusketeersTarget.Value, 1, 200);
        AutoRestockNinjasLeftTarget.Value = Math.Clamp(AutoRestockNinjasLeftTarget.Value, 0, 200);
        AutoRestockNinjasRightTarget.Value = Math.Clamp(AutoRestockNinjasRightTarget.Value, 0, 200);
        AutoRestockBerserkersLeftTarget.Value = Math.Clamp(AutoRestockBerserkersLeftTarget.Value, 0, 200);
        AutoRestockBerserkersRightTarget.Value = Math.Clamp(AutoRestockBerserkersRightTarget.Value, 0, 200);
        AutoRestockCatapultBarrelsLeftTarget.Value = Math.Clamp(AutoRestockCatapultBarrelsLeftTarget.Value, 0, 200);
        AutoRestockCatapultBarrelsRightTarget.Value = Math.Clamp(AutoRestockCatapultBarrelsRightTarget.Value, 0, 200);

        FlailOfAnubisCooldownMultiplier.Value = SanitizeMultiplier(nameof(FlailOfAnubisCooldownMultiplier), FlailOfAnubisCooldownMultiplier.Value, 0.2f, 1f);
        OtherArtefactCooldownMultiplier.Value = SanitizeMultiplier(nameof(OtherArtefactCooldownMultiplier), OtherArtefactCooldownMultiplier.Value, 0.2f, 1f);
        ThorLightningStrikeCount.Value = ArtefactBoostPolicy.SanitizeThorStrikes(ThorLightningStrikeCount.Value);
        ArtemisBowArrowCount.Value = ArtefactBoostPolicy.SanitizeArtemisArrows(ArtemisBowArrowCount.Value);
        AutoRestockPikemenLeftTarget.Value = Math.Clamp(AutoRestockPikemenLeftTarget.Value, 0, 200);
        AutoRestockPikemenRightTarget.Value = Math.Clamp(AutoRestockPikemenRightTarget.Value, 0, 200);
        AutoRestockJavelinThrowersTarget.Value = Math.Clamp(AutoRestockJavelinThrowersTarget.Value, 1, 200);
        FlailOfAnubisWarriorCount.Value = Math.Clamp(FlailOfAnubisWarriorCount.Value, 0, 16);
        FlailOfAnubisGreeceSquadCount.Value = Math.Clamp(FlailOfAnubisGreeceSquadCount.Value, 0, 4);
        FlailOfAnubisNorseSquadCount.Value = Math.Clamp(FlailOfAnubisNorseSquadCount.Value, 0, 4);

        NativeGemChestBonus = category.CreateEntry<int>("NativeGemChestBonus", DefaultNativeGemChestBonus);
        NativeGemChestBonus.Value = Math.Clamp(NativeGemChestBonus.Value, 0, MaxNativeGemChestBonus);
        AutoTaxCollectionEnabled = category.CreateEntry<bool>("AutoTaxCollectionEnabled", true);
        CrossWorldMountsEnabled = category.CreateEntry<bool>("CrossWorldMountsEnabled", false);
        LanDirectConnectEnabled = category.CreateEntry<bool>("LanDirectConnectEnabled", false);
#if ANDROID
        EgyptFleetBoatsEnabled = category.CreateEntry<bool>("EgyptFleetBoatsEnabled", true);
        EgyptBannerBoostEnabled = category.CreateEntry<bool>("EgyptBannerBoostEnabled", true);
#endif
        ZhugeKongmingEnabled = category.CreateEntry<bool>("ZhugeKongmingEnabled", true);
        TeleporterNetworkEnabled = category.CreateEntry<bool>("TeleporterNetworkEnabled", true);
        IslandMapEnabled = category.CreateEntry<bool>("IslandMapEnabled", true);

        MigrateSidedRestockTargets();
        MelonLogger.Msg("ANDROID_SETTINGS_READY category=" + CategoryIdentifier
            + " speed=" + SpeedMultiplier.Value.ToString("0.0", CultureInfo.InvariantCulture)
            + " stamina=" + InfiniteSteedStamina.Value
            + " hold=" + HoldPurchaseEnabled.Value
            + " petGuard=" + PetGuardEnabled.Value
            + " crownSlowdown=" + CrownStealerSlowdownEnabled.Value
            + " knightRecruitRange=" + KnightRecruitRangeEnabled.Value
            + " roleScaleNextLaunch=" + RoleScaleEnabled.Value
            + " wallEngineers=" + WallEngineerEnabled.Value
            + " worldLayoutNextLaunch=" + WorldLayoutEnabled.Value
            + " towerSpots=" + TowerSpotMultiplier.Value
            + " wallSpots=" + WallSpotMultiplier.Value
            + " calendar=" + CalendarEnabled.Value
            + " enemyCount=" + EnemyCountMultiplier.Value
            + " growth=" + EnemyTimelineSpeed.Value
            + " cats=" + FarmCatsEnabled.Value
            + " fastBuild=" + FastBuild.Value
            + " cooldown=" + SteedCooldownMultiplier.Value
            + " boat=" + BoatCapacityEnabled.Value
            + " map=" + MapSizeMultiplier.Value
            + " staff=" + StaffCooldownMultiplier.Value
            + " forestRecede=" + FastForestRecedeEnabled.Value
            + " deerPopulation=" + DeerPopulationEnabled.Value
            + " denseThickets=" + DenseThicketsEnabled.Value
            + " nightDeparture=" + NightDepartureEnabled.Value
            + " population=" + PopulationEnabled.Value
            + " capacity=" + BeggarCampCapacity.Value
            + " interval=" + BeggarSpawnIntervalSeconds.Value
            + " gemChestBonus=" + NativeGemChestBonus.Value
            + " autoTax=" + AutoTaxCollectionEnabled.Value
            + " zhuge=" + ZhugeKongmingEnabled.Value
            + " coinCourier=" + CoinCourierEnabled.Value
            + " hermesHeadwear=" + HermesHeadwearEnabled.Value
            + " hermesHeadwearChance=" + HermesHeadwearChancePercent.Value
            + " crossWorldMounts=" + CrossWorldMountsEnabled.Value
            + " populationHud=" + ShowPopulationHud.Value
            + " farmPasture=" + FarmPastureEnabled.Value
            + " targetFps=" + TargetFrameRate.Value);
    }

    private static void MigrateSidedRestockTargets()
    {
        bool changed = false;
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
        if (changed) Save();

        static void CopyDefault(MelonPreferences_Entry<int> legacy, MelonPreferences_Entry<int> left,
            MelonPreferences_Entry<int> right, int max = 200)
        {
            int value = Math.Clamp(legacy.Value, 0, max);
            if (left.Value == 15 || (max == 12 && left.Value == 12)) left.Value = value;
            if (right.Value == 15 || (max == 12 && right.Value == 12)) right.Value = value;
        }

        void ClampTarget(MelonPreferences_Entry<int> entry, int min, int max)
        {
            int value = Math.Clamp(entry.Value, min, max);
            if (value == entry.Value) return;
            entry.Value = value;
            changed = true;
        }
    }

    // 倍率的加载边界：有限值 clamp 到 [min,max]；NaN/Infinity 是非法外部输入，回 1 并
    // Warning 一次（Math.Clamp(NaN,…) 返回 NaN，不能直接用）。只改内存，不回写 cfg。
    private static float SanitizeMultiplier(string entryName, float value, float min, float max)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
        {
            MelonLogger.Warning("ANDROID_SETTINGS_WARNING entry=" + entryName + " non-finite value fallback=1");
            return 1f;
        }
        return Math.Clamp(value, min, max);
    }

    internal static void CycleSpeed()
    {
        float next = PlayerSpeedPolicy.Sanitize(SpeedMultiplier.Value, PlayerSpeedPolicy.MinMultiplier)
            + PlayerSpeedPolicy.Step;
        SpeedMultiplier.Value = next > PlayerSpeedPolicy.MaxMultiplier ? PlayerSpeedPolicy.MinMultiplier : next;
        MelonLogger.Msg("ANDROID_PLAYER_SPEED multiplier=" + SpeedMultiplier.Value.ToString("0.0", CultureInfo.InvariantCulture));
        Save();
    }

    internal static void ToggleStamina()
    {
        InfiniteSteedStamina.Value = !InfiniteSteedStamina.Value;
        MelonLogger.Msg("ANDROID_PLAYER_STAMINA enabled=" + InfiniteSteedStamina.Value);
        Save();
    }

    internal static void ToggleHold()
    {
        HoldPurchaseEnabled.Value = !HoldPurchaseEnabled.Value;
        MelonLogger.Msg("ANDROID_PLAYER_HOLD_PURCHASE enabled=" + HoldPurchaseEnabled.Value);
        Save();
    }

    // Protection uses the shared lifecycle receipts. Recovery is a separate, pending port group.
    internal static void TogglePetGuard()
    {
        PetGuardEnabled.Value = !PetGuardEnabled.Value;
        MelonLogger.Msg("ANDROID_PET_PROTECTION enabled=" + PetGuardEnabled.Value + " recovery=true");
        Save();
    }

    internal static void ToggleCrownStealerSlowdown()
    {
        CrownStealerSlowdownEnabled.Value = !CrownStealerSlowdownEnabled.Value;
        MelonLogger.Msg("ANDROID_COMBAT_PARAMETER feature=crownSlowdown enabled=" + CrownStealerSlowdownEnabled.Value);
        Save();
    }

    internal static void ToggleKnightRecruitRange()
    {
        KnightRecruitRangeEnabled.Value = !KnightRecruitRangeEnabled.Value;
        MelonLogger.Msg("ANDROID_COMBAT_PARAMETER feature=knightRecruitRange enabled=" + KnightRecruitRangeEnabled.Value);
        Save();
    }

    internal static void ToggleWallEngineer()
    {
        WallEngineerEnabled.Value = !WallEngineerEnabled.Value;
        MelonLogger.Msg("ANDROID_WALL_ENGINEERS enabled=" + WallEngineerEnabled.Value);
        Save();
    }

    internal static void SetGiantificationCallback(Action callback) => giantificationChanged = callback;

    private static float SanitizeScale(float value)
        => float.IsFinite(value) ? MathF.Round(Math.Clamp(value, 1.25f, 3f) * 20f) / 20f : 1.75f;

    internal static void ToggleGiantification()
    {
        GiantificationEnabled.Value = !GiantificationEnabled.Value;
        Save();
        giantificationChanged?.Invoke();
    }

    internal static void StepGiantificationScale(float step) => SetGiantificationScale(GiantificationScale.Value + step);
    internal static void ResetGiantificationScale() => SetGiantificationScale(1.75f);

    private static void SetGiantificationScale(float value)
    {
        float next = SanitizeScale(value);
        if (GiantificationScale.Value == next) return;
        GiantificationScale.Value = next;
        Save();
        giantificationChanged?.Invoke();
    }

    internal static void ToggleRoleScale()
    {
        RoleScaleEnabled.Value = !RoleScaleEnabled.Value;
        MelonLogger.Msg("ANDROID_ROLE_SCALE_NEXT_LAUNCH enabled=" + RoleScaleEnabled.Value);
        Save();
    }

    internal static void ToggleDivineParameters()
    {
        DivineParametersEnabled.Value = !DivineParametersEnabled.Value;
        MelonLogger.Msg("ANDROID_DIVINE_PARAMETERS enabled=" + DivineParametersEnabled.Value);
        Save();
    }

    // 冷却档位步进：1→0.8→0.6→0.4→0.2→1；载入的中间值
    // 转到下一较低 20% 档（0.5→0.4）。只用 float32 Ceiling/除法（index / 5f），无 clamp、
    // 无原生重写、无事件扫描；helper 不落盘，切换方各自一次落盘。
    private static float NextCooldownStep(float current)
    {
        int index = (int)MathF.Ceiling(current * 5f) - 1;
        return index <= 0 ? 1f : index / 5f;
    }

    internal static void CycleSteedCooldown()
    {
        SteedCooldownMultiplier.Value = NextCooldownStep(SteedCooldownMultiplier.Value);
        MelonLogger.Msg("ANDROID_PLAYER_STEED_COOLDOWN multiplier=" + SteedCooldownMultiplier.Value);
        Save();
    }

    internal static void CycleStaffCooldown()
    {
        StaffCooldownMultiplier.Value = NextCooldownStep(StaffCooldownMultiplier.Value);
        MelonLogger.Msg("ANDROID_PLAYER_STAFF_COOLDOWN multiplier=" + StaffCooldownMultiplier.Value);
        Save();
    }

    internal static void ToggleCrossWorldArtefacts()
    {
        CrossWorldArtefactsEnabled.Value = !CrossWorldArtefactsEnabled.Value;
        Save();
    }

    internal static void CycleFlailOfAnubisCooldown()
        => CycleArtefactCooldown(FlailOfAnubisCooldownMultiplier, "ANDROID_PLAYER_FLAIL_COOLDOWN", anubisFlailChanged);

    internal static void CycleOtherArtefactCooldown()
        => CycleArtefactCooldown(OtherArtefactCooldownMultiplier, "ANDROID_PLAYER_OTHER_ARTEFACT_COOLDOWN", otherArtefactChanged);

    internal static void ToggleArtefactBoost()
    {
        ArtefactBoostEnabled.Value = !ArtefactBoostEnabled.Value;
        Save();
        RefreshArtefact(artefactBoostChanged, "ANDROID_PLAYER_ARTEFACT_BOOST");
    }

    internal static void CycleThorLightningStrikes()
        => CycleArtefactCount(ThorLightningStrikeCount, ArtefactBoostPolicy.ThorStrikes,
            ArtefactBoostPolicy.SanitizeThorStrikes(ThorLightningStrikeCount.Value));

    internal static void CycleArtemisBowArrows()
        => CycleArtefactCount(ArtemisBowArrowCount, ArtefactBoostPolicy.ArtemisArrows,
            ArtefactBoostPolicy.SanitizeArtemisArrows(ArtemisBowArrowCount.Value));

    private static void CycleArtefactCount(MelonPreferences_Entry<int> entry, int[] options, int current)
    {
        entry.Value = options[(Array.IndexOf(options, current) + 1) % options.Length];
        Save();
        RefreshArtefact(artefactBoostChanged, "ANDROID_PLAYER_ARTEFACT_BOOST");
    }


    private static void CycleArtefactCooldown(MelonPreferences_Entry<float> entry, string log, Action refresh)
    {
        entry.Value = NextCooldownStep(entry.Value);
        MelonLogger.Msg(FormattableString.Invariant($"{log} multiplier={entry.Value}"));
        Save();
        RefreshArtefact(refresh, log);
    }

    internal static void DecrementFlailWarriorCount() => StepFlailWarriorCount(-1);
    internal static void IncrementFlailWarriorCount() => StepFlailWarriorCount(1);
    private static void StepFlailWarriorCount(int delta)
        => StepFlailCount(FlailOfAnubisWarriorCount, delta, 16, "ANDROID_PLAYER_FLAIL_WARRIORS", anubisFlailChanged);

    internal static void DecrementFlailGreeceSquadCount() => StepFlailGreeceSquadCount(-1);
    internal static void IncrementFlailGreeceSquadCount() => StepFlailGreeceSquadCount(1);
    private static void StepFlailGreeceSquadCount(int delta)
        => StepFlailCount(FlailOfAnubisGreeceSquadCount, delta, 4, "ANDROID_PLAYER_FLAIL_GREECE_SQUADS");

    internal static void DecrementFlailNorseSquadCount() => StepFlailNorseSquadCount(-1);
    internal static void IncrementFlailNorseSquadCount() => StepFlailNorseSquadCount(1);
    private static void StepFlailNorseSquadCount(int delta)
        => StepFlailCount(FlailOfAnubisNorseSquadCount, delta, 4, "ANDROID_PLAYER_FLAIL_NORSE_SQUADS");

    private static void StepFlailCount(MelonPreferences_Entry<int> entry, int delta, int max, string log, Action refresh = null)
    {
        int next = Math.Clamp(entry.Value + delta, 0, max);
        if (next == entry.Value) return;
        entry.Value = next;
        MelonLogger.Msg(log + " count=" + next);
        Save();
        RefreshArtefact(refresh, log);
    }

    internal static void ToggleHermesHeadwear()
    {
        const string log = "ANDROID_PLAYER_HERMES_HEADWEAR";
        HermesHeadwearEnabled.Value = !HermesHeadwearEnabled.Value;
        MelonLogger.Msg(log + " enabled=" + HermesHeadwearEnabled.Value);
        Save();
        RefreshArtefact(hermesHeadwearChanged, log);
    }

    internal static void DecrementHermesHeadwearChance() => StepHermesHeadwearChance(-5);
    internal static void IncrementHermesHeadwearChance() => StepHermesHeadwearChance(5);

    private static void StepHermesHeadwearChance(int delta)
    {
        const string log = "ANDROID_PLAYER_HERMES_HEADWEAR_CHANCE";
        int next = Math.Clamp(HermesHeadwearChancePercent.Value + delta, 0, 100);
        if (next == HermesHeadwearChancePercent.Value) return;
        HermesHeadwearChancePercent.Value = next;
        MelonLogger.Msg(log + " percent=" + next);
        Save();
        RefreshArtefact(hermesHeadwearChanged, log);
    }

    internal static void ToggleCoinCourier()
    {
        CoinCourierEnabled.Value = !CoinCourierEnabled.Value;
        MelonLogger.Msg("ANDROID_PROFESSION_COIN_COURIER enabled=" + CoinCourierEnabled.Value);
        Save();
    }

    internal static void DecrementCoinCourierRecruitPrice() => StepCoinCourierRecruitPrice(-1);
    internal static void IncrementCoinCourierRecruitPrice() => StepCoinCourierRecruitPrice(1);
    private static void StepCoinCourierRecruitPrice(int delta)
        => StepCoinCourierQuantity(CoinCourierRecruitPrice, delta, 20, "ANDROID_PROFESSION_COIN_COURIER_PRICE price=");

    internal static void DecrementCoinCourierPurseCapacity() => StepCoinCourierPurseCapacity(-1);
    internal static void IncrementCoinCourierPurseCapacity() => StepCoinCourierPurseCapacity(1);
    private static void StepCoinCourierPurseCapacity(int delta)
        => StepCoinCourierQuantity(CoinCourierPurseCapacity, delta, 40, "ANDROID_PROFESSION_COIN_COURIER_PURSE capacity=");

    internal static void DecrementCoinCourierMaxCoinsPerVisit() => StepCoinCourierMaxCoinsPerVisit(-1);
    internal static void IncrementCoinCourierMaxCoinsPerVisit() => StepCoinCourierMaxCoinsPerVisit(1);
    private static void StepCoinCourierMaxCoinsPerVisit(int delta)
        => StepCoinCourierQuantity(CoinCourierMaxCoinsPerVisit, delta, 12, "ANDROID_PROFESSION_COIN_COURIER_VISIT_MAX count=");

    private static void StepCoinCourierQuantity(MelonPreferences_Entry<int> entry, int delta, int max, string log)
    {
        int next = Math.Clamp(entry.Value + delta, 1, max);
        if (next == entry.Value) return;
        entry.Value = next;
        MelonLogger.Msg(log + next);
        Save();
    }

    internal static void CycleCoinCourierKnightCooldown()
    {
        float current = CoinCourierKnightCooldown.Value;
        CoinCourierKnightCooldown.Value = current < 5f ? 5f
            : current < 10f ? 10f
            : current < 15f ? 15f
            : current < 30f ? 30f
            : current < 60f ? 60f
            : current < 120f ? 120f : 0f;
        MelonLogger.Msg(FormattableString.Invariant($"ANDROID_PROFESSION_COIN_COURIER_COOLDOWN seconds={CoinCourierKnightCooldown.Value}"));
        Save();
    }

    private static void RefreshArtefact(Action refresh, string setting)
    {
        try { refresh?.Invoke(); }
        catch (Exception error)
        {
            MelonLogger.Warning("ANDROID_ARTEFACT_REFRESH_FAILED setting=" + setting + " error=" + error.Message);
        }
    }

    // UI 档位步进：先落到下一整数档再进一（1.5→2、4.5→5、5→1），避免把合法载入的
    // 小数（如 4.5）推成 5.5 越出 1..5 契约；只用 MathF.Floor，不加逐帧 clamp/守卫。
    internal static void CycleEnemyCount()
    {
        EnemyCountMultiplier.Value = MathF.Floor(EnemyCountMultiplier.Value) % 5f + 1f;
        MelonLogger.Msg("ANDROID_WORLD_ENEMY_COUNT multiplier=" + EnemyCountMultiplier.Value);
        Save();
    }

    internal static void CycleEnemyTimeline()
    {
        EnemyTimelineSpeed.Value = MathF.Floor(EnemyTimelineSpeed.Value) % 5f + 1f;
        MelonLogger.Msg("ANDROID_WORLD_THREAT_GROWTH multiplier=" + EnemyTimelineSpeed.Value);
        Save();
    }

    internal static void ToggleEnemyDoubleHealth()
    {
        EnemyDoubleHealth.Value = !EnemyDoubleHealth.Value;
        MelonLogger.Msg("ANDROID_WORLD_ENEMY_DOUBLE_HEALTH enabled=" + EnemyDoubleHealth.Value);
        Save();
    }

    internal static void ToggleGreedHurler()
    {
        GreedHurlerEnabled.Value = !GreedHurlerEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_GREED_HURLER enabled=" + GreedHurlerEnabled.Value);
        Save();
    }

    internal static void CycleGreedHurlerStartDay()
    {
        int current = Math.Clamp(GreedHurlerStartDay.Value, 1, 50);
        GreedHurlerStartDay.Value = current == 50 ? 1 : Math.Min(50, (current / 5 + 1) * 5);
        MelonLogger.Msg("ANDROID_WORLD_GREED_HURLER_START_DAY day=" + GreedHurlerStartDay.Value);
        Save();
    }

    internal static void ToggleUnifiedBiomeEnemies()
    {
        UnifiedBiomeEnemiesEnabled.Value = !UnifiedBiomeEnemiesEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_UNIFIED_BIOME_ENEMIES enabled=" + UnifiedBiomeEnemiesEnabled.Value);
        Save();
    }

    internal static void ToggleGreedGrowBoss()
    {
        GreedGrowBossEnabled.Value = !GreedGrowBossEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_GREED_GROW_BOSS enabled=" + GreedGrowBossEnabled.Value);
        Save();
    }

    internal static void CycleGreedGrowBossStartDay()
    {
        int current = GreedGrowBossStartDay.Value;
        GreedGrowBossStartDay.Value = current < 5 ? 5
            : current < 10 ? 10
            : current < 15 ? 15
            : current < 20 ? 20
            : current < 25 ? 25
            : current < 30 ? 30
            : current < 40 ? 40
            : current < 50 ? 50 : 1;
        MelonLogger.Msg("ANDROID_WORLD_GREED_GROW_BOSS_START_DAY day=" + GreedGrowBossStartDay.Value);
        Save();
    }

    internal static void CycleGreedGrowBossMaxChance()
    {
        int current = GreedGrowBossMaxChancePercent.Value;
        GreedGrowBossMaxChancePercent.Value = current < 2 ? 2
            : current < 3 ? 3
            : current < 5 ? 5
            : current < 8 ? 8
            : current < 10 ? 10
            : current < 15 ? 15
            : current < 20 ? 20 : 1;
        MelonLogger.Msg("ANDROID_WORLD_GREED_GROW_BOSS_MAX_CHANCE percent=" + GreedGrowBossMaxChancePercent.Value);
        Save();
    }

    // 猫只补未来：开关只决定后续 OnLevelLoaded 是否补齐，不删除/不回收已有猫；切换一次落盘一次。
    internal static void ToggleForeignMercenaries()
    {
        ForeignMercenariesEnabled.Value = !ForeignMercenariesEnabled.Value;
        Save();
    }

    internal static void ToggleMetroOutpost()
    {
        MetroOutpostEnabled.Value = !MetroOutpostEnabled.Value;
        Save();
    }

    internal static void ToggleTradingPostCaravan()
    {
        TradingPostCaravanEnabled.Value = !TradingPostCaravanEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_TRADING_POST_CARAVAN enabled=" + TradingPostCaravanEnabled.Value);
        Save();
    }

    internal static void ToggleCitizenSettlement()
    {
        CitizenSettlementEnabled.Value = !CitizenSettlementEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_CITIZEN_SETTLEMENT enabled=" + CitizenSettlementEnabled.Value);
        Save();
    }

    internal static void ToggleFarmPasture()
    {
        FarmPastureEnabled.Value = !FarmPastureEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_FARM_PASTURE enabled=" + FarmPastureEnabled.Value);
        Save();
    }

    internal static void ToggleFarmCats()
    {
        FarmCatsEnabled.Value = !FarmCatsEnabled.Value;
        MelonLogger.Msg("ANDROID_FARM_CATS enabled=" + FarmCatsEnabled.Value);
        Save();
    }

    // 快速森林退缩只缩放之后进入原生 FadeAndRemove 的等待参数（共享 prefix；关闭不回收进行中的淡出、
    // 不扫描世界、不改已写数值）；切换一次落盘一次。
    internal static void ToggleFastForestRecede()
    {
        FastForestRecedeEnabled.Value = !FastForestRecedeEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_FAST_FOREST_RECEDE enabled=" + FastForestRecedeEnabled.Value);
        Save();
    }

    // 普通鹿数量与补充频率只作用于之后自然进入原生 PopulationController.Update 的调用（共享 prefix；
    // 关闭不删除/不回收已有动物、不改原生存档、不热还原本次已归还之外的实例）；切换一次落盘一次。
    internal static void ToggleDeerPopulation()
    {
        DeerPopulationEnabled.Value = !DeerPopulationEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_DEER_POPULATION enabled=" + DeerPopulationEnabled.Value);
        Save();
    }

    // 快速建造只作用于后续 InitializeBuild 调用（共享前缀在原生 _hasStarted 早退前写 rate）；
    // 关闭不热还原已写入实例的 rate，不建镜像、不重试；切换一次落盘一次。
    internal static void ToggleFastBuild()
    {
        FastBuild.Value = !FastBuild.Value;
        MelonLogger.Msg("ANDROID_WORLD_FAST_BUILD enabled=" + FastBuild.Value);
        Save();
    }

    // 额外船容量只作用于以后新初始化的船（Boat.OnEnable 借用窗口，原生 RegisterUnitSlots 前）；
    // 关闭不删除/不热改已登记的 slots，不做全船扫描、不重试；切换一次落盘一次。
    internal static void ToggleBoatCapacity()
    {
        BoatCapacityEnabled.Value = !BoatCapacityEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_BOAT_CAPACITY enabled=" + BoatCapacityEnabled.Value);
        Save();
    }

    // 新开关只在原夜袭调用 scope 的 Arm/提交处读取；无定时轮询或原生重排期。
    internal static void SetNightDeparture(bool enabled)
    {
        if (NightDepartureEnabled.Value == enabled) return;
        NightDepartureEnabled.Value = enabled;
        MelonLogger.Msg("ANDROID_WORLD_NIGHT_DEPARTURE enabled=" + enabled);
        Save();
    }

    internal static void ToggleCrossWorldMounts()
    {
        CrossWorldMountsEnabled.Value = !CrossWorldMountsEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_CROSS_WORLD_MOUNTS enabled=" + CrossWorldMountsEnabled.Value);
        Save();
    }

    internal static void ToggleIslandMap()
    {
        IslandMapEnabled.Value = !IslandMapEnabled.Value;
        Save();
    }

    internal static void ToggleZhugeKongming()
    {
        ZhugeKongmingEnabled.Value = !ZhugeKongmingEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_ZHUGE_KONGMING enabled=" + ZhugeKongmingEnabled.Value);
        Save();
    }

    internal static void ToggleTeleporterNetwork()
    {
        TeleporterNetworkEnabled.Value = !TeleporterNetworkEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_TELEPORTER_NETWORK enabled=" + TeleporterNetworkEnabled.Value);
        Save();
    }

    internal static void ToggleNightDeparture() => SetNightDeparture(!NightDepartureEnabled.Value);

#if ANDROID
    internal static void ToggleEgyptFleetBoats()
    {
        EgyptFleetBoatsEnabled.Value = !EgyptFleetBoatsEnabled.Value;
        Save();
    }

    internal static void ToggleEgyptBannerBoost()
    {
        EgyptBannerBoostEnabled.Value = !EgyptBannerBoostEnabled.Value;
        Save();
    }
#endif

    // 人口页三个真实写入点。开关只翻转一次并落盘一次；真正的运行时接管/交还由具体 toggle
    // 事件（MobilePopulation 的点击处理）调用 Coordinator 的对应方法，本文件不复制协调器逻辑，
    // 也不镜像状态：切换失败只记日志，不假装已生效。
    internal static bool ToggleShowPopulationHud()
    {
        bool value = !ShowPopulationHud.Value;
        ShowPopulationHud.Value = value;
        MelonLogger.Msg("ANDROID_POPULATION_HUD_TOGGLE enabled=" + value);
        Save();
        return value;
    }

    internal static bool TogglePopulation()
    {
        PopulationEnabled.Value = !PopulationEnabled.Value;
        MelonLogger.Msg("ANDROID_POPULATION_ENABLED enabled=" + PopulationEnabled.Value);
        Save();
        return PopulationEnabled.Value;
    }

    internal static int SanitizeTargetFrameRate(int fps)
    {
        if (Array.IndexOf(TargetFrameRateOptions, fps) >= 0) return fps;
        MelonLogger.Warning("ANDROID_SETTINGS_WARNING entry=TargetFrameRate invalid=" + fps + " fallback=60");
        return DefaultTargetFrameRate;
    }

    internal static string FormatTargetFrameRate(int fps)
        => fps == DefaultTargetFrameRate ? "60 FPS（默认）" : fps + " FPS";

    internal static void SetTargetFrameRateCallback(Action<int> onChanged)
        => targetFrameRateChanged = onChanged;

    internal static void CycleTargetFrameRate()
    {
        int index = Array.IndexOf(TargetFrameRateOptions, TargetFrameRate.Value);
        int fps = TargetFrameRate.Value = TargetFrameRateOptions[(index + 1) % TargetFrameRateOptions.Length];
        MelonLogger.Msg("ANDROID_TARGET_FRAME_RATE fps=" + fps);
        if (DeviceSaveInterceptor != null) DeviceSaveInterceptor(category);
        else Save();
        targetFrameRateChanged?.Invoke(fps);
    }

    internal static bool TogglePanelMoonlitTheme()
    {
        PanelMoonlitTheme.Value = !PanelMoonlitTheme.Value;
        Save();
        return PanelMoonlitTheme.Value;
    }

    internal static void ToggleLanDirectConnect()
    {
        bool enabled = LanDirectConnectEnabled.Value = !LanDirectConnectEnabled.Value;
        MelonLogger.Msg("ANDROID_LAN_DIRECT_CONNECT enabled=" + enabled);
        Save();
        try { lanDirectConnectChanged?.Invoke(enabled); }
        catch (Exception error) { MelonLogger.Warning("ANDROID_LAN_DIRECT_CONNECT refresh failed: " + error.Message); }
    }

    internal static void ToggleNonNorseWorkerSpeed()
    {
        NonNorseWorkerSpeedEnabled.Value = !NonNorseWorkerSpeedEnabled.Value;
        MelonLogger.Msg("ANDROID_POPULATION_NON_NORSE_WORKER_SPEED enabled=" + NonNorseWorkerSpeedEnabled.Value);
        Save();
        try { workerSpeedChanged?.Invoke(); }
        catch (Exception error) { MelonLogger.Warning("ANDROID_POPULATION_NON_NORSE_WORKER_SPEED refresh failed: " + error.Message); }
    }

    internal static void ToggleNorsePeasantSpeed()
    {
        NorsePeasantSpeedEnabled.Value = !NorsePeasantSpeedEnabled.Value;
        MelonLogger.Msg("ANDROID_POPULATION_NORSE_PEASANT_SPEED enabled=" + NorsePeasantSpeedEnabled.Value);
        Save();
        try { peasantSpeedChanged?.Invoke(); }
        catch (Exception error) { MelonLogger.Warning("ANDROID_POPULATION_NORSE_PEASANT_SPEED refresh failed: " + error.Message); }
    }

    // 容量档位 1→2→…→20→1。只影响后续补员，不删除已有乞丐，不做运行期 clamp/重写。
    internal static void CycleBeggarCampCapacity()
    {
        BeggarCampCapacity.Value = BeggarCampCapacity.Value % 20 + 1;
        MelonLogger.Msg("ANDROID_POPULATION_CAMP_CAPACITY capacity=" + BeggarCampCapacity.Value);
        Save();
    }

    // 间隔档位 120→60→30→10→5→1→120；合法载入的 1..120 值保留，非预设中间值进入下一较小档（45→30）。
    private static readonly int[] BeggarIntervalSteps = { 120, 60, 30, 10, 5, 1 };

    private static int NextBeggarIntervalStep(int current)
    {
        foreach (int step in BeggarIntervalSteps)
            if (step < current) return step;
        return BeggarIntervalSteps[0];
    }

    internal static void CycleBeggarSpawnInterval()
    {
        BeggarSpawnIntervalSeconds.Value = NextBeggarIntervalStep(BeggarSpawnIntervalSeconds.Value);
        MelonLogger.Msg("ANDROID_POPULATION_SPAWN_INTERVAL seconds=" + BeggarSpawnIntervalSeconds.Value);
        Save();
    }

    // 地图长度档位 1→2→3→4→5→1；与敌人倍率同一 MathF.Floor 步进：先落到下一整数档再进一
    // （4.5→5、5→1），合法载入的小数（如 4.5）不会被推成 5.5 越出 1..5 契约。倍率只被
    // 新岛的原生生成 scope 读取；不改变已生成岛、不追溯/不重生成、不做运行期 clamp；切换一次落盘一次。
    internal static void CycleMapSize()
    {
        MapSizeMultiplier.Value = MathF.Floor(MapSizeMultiplier.Value) % 5f + 1f;
        MelonLogger.Msg("ANDROID_ISLAND_MAP_SIZE multiplier=" + MapSizeMultiplier.Value);
        Save();
    }

    internal static void ToggleWorldLayout()
    {
        WorldLayoutEnabled.Value = !WorldLayoutEnabled.Value;
        MelonLogger.Msg("ANDROID_WORLD_LAYOUT_NEXT_LAUNCH enabled=" + WorldLayoutEnabled.Value);
        Save();
    }

    // Reuse the map-size integer step rule, preserving loaded fractional values until the user changes them.
    internal static void CycleTowerSpotMultiplier()
    {
        TowerSpotMultiplier.Value = MathF.Floor(TowerSpotMultiplier.Value) % 4f + 1f;
        MelonLogger.Msg("ANDROID_TOWER_SPOT_MULTIPLIER multiplier=" + TowerSpotMultiplier.Value);
        Save();
    }

    internal static void CycleWallSpotMultiplier()
    {
        WallSpotMultiplier.Value = MathF.Floor(WallSpotMultiplier.Value) % 4f + 1f;
        MelonLogger.Msg("ANDROID_WALL_SPOT_MULTIPLIER multiplier=" + WallSpotMultiplier.Value);
        Save();
    }

    // UI 保存入口。活跃世界交由拦截器分流，默认由 loader 写 MelonPreferences.cfg。
    // loader 自行记录文件写入错误，printmsg:false 关闭成功提示。
    internal static void Save()
    {
        if (SaveInterceptor != null && SaveInterceptor(category)) return;
        category.SaveToFile(false);
    }
}
