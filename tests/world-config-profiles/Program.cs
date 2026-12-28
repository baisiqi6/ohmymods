using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using KingdomEnhancedMod;

var cases = new Action[]
{
    GreecePreset, EgyptPreset, PapyrusProfiles, ForgeProfiles, HermitTowerProfiles, UniversalPresets, ProfileIsolation, PersistenceAndRecovery,
    LiveStorePreservesBackup, MissingMainAndUnsupportedVersion, PartialOverlay, SidedTargetMigration, RestockCapsOverlay, NumericSanitization, NonGreeceEnforcement, EgyptMountConfigOverlay,
    SpeedMultiplierJsonInput, SpeedMultiplierRoundTrip, SpeedMultiplierSanitization, PlayerSpeedScaling,
    PlayerSpeedNestedOverloadGuard,
    CfgMigrationTests.SpeedMultiplierMigration,
    CfgMigrationTests.LegacyInfiniteMoneyMigration,
    CrossWorldArtefactsOverlay, FlailCooldownSanitization, ArtefactSettingsSanitization, SharedSummonProfileIsolation,
    EnemyDoubleHealthProfiles, GreedGrowBossProfiles, GreedHurlerProfiles, UnifiedBiomeEnemiesProfiles, TeleporterNetworkProfiles, CitizenSettlementProfiles, ForeignMercenaryProfiles, TradingPostCaravanProfiles, MetroOutpostProfiles, PanelGatingAndSubtitle, FailedWriteCleansTemp
};
int failures = 0;
foreach (var test in cases)
{
    try
    {
        test();
        Console.WriteLine($"PASS {test.Method.Name}");
    }
    catch (Exception error)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {test.Method.Name}: {error.Message}");
    }
}
Console.WriteLine($"{cases.Length - failures}/{cases.Length} passed");
return failures == 0 ? 0 : 1;

static WorldConfigSnapshot Universal() => new()
{
    Enabled = true,
    NativeGemChestBonus = 4,
    SpeedMultiplier = 2f,
    ShowPopulationHud = true,
    ArcherVolleyCount = 3,
    ArcherRateMultiplier = 1.5f,
    CrossbowRecruitmentRatio = 0.25f,
    CoinCourierEnabled = true,
    FarmPastureEnabled = true,
    CitizenSettlementEnabled = true,
    ForeignMercenariesEnabled = true,
    TradingPostCaravanEnabled = true,
    CoinCourierRecruitPrice = 8,
    CoinCourierPurseCapacity = 12,
    CoinCourierMaxCoinsPerVisit = 4,
    CoinCourierKnightCooldown = 15f,
    HermesHeadwearChancePercent = 30,
    BeggarSpawnIntervalSeconds = 120,
    BeggarCampCapacity = 4,
    MapSizeMultiplier = 2f,
    TowerSpotMultiplier = 1f,
    WallSpotMultiplier = 1f,
    EnemyCountMultiplier = 1f,
    EnemyTimelineSpeed = 1f,
    GreedHurlerEnabled = true,
    GreedHurlerStartDay = 15,
    UnifiedBiomeEnemiesEnabled = true,
    GreedGrowBossStartDay = 10,
    GreedGrowBossMaxChancePercent = 5,
    StaffCooldownMultiplier = 1f,
    FlailOfAnubisCooldownMultiplier = 1f,
    CrossWorldArtefactsEnabled = true,
    OtherArtefactCooldownMultiplier = 1f,
    ThorLightningStrikeCount = 6,
    ArtemisBowArrowCount = 6,
    AutoRestockPikemenLeftTarget = 15,
    AutoRestockPikemenRightTarget = 15,
    AutoRestockJavelinThrowersTarget = 15,
    FlailOfAnubisWarriorCount = 4,
    FlailOfAnubisGreeceSquadCount = 2,
    FlailOfAnubisNorseSquadCount = 2,
    SteedCooldownMultiplier = 1f,
    AutoTaxCollectionEnabled = true,
    AutoRestockWorkersTarget = 15,
    AutoRestockArchersTarget = 15,
    AutoRestockNinjasTarget = 15,
    AutoRestockBerserkersTarget = 15,
    AutoRestockPeasantsTarget = 15,
    AutoRestockCitizenHallsTarget = 4,
    AutoRestockFarmersTarget = 15,
    AutoRestockCatapultBarrelsTarget = 15,
    AutoRestockFireTowerAmmoTarget = 12,
    AutoRestockMusketeersTarget = 15,
    AutoRestockPapyrusScrollsTarget = 4,
    AutoRestockForgeSwordsEnabled = true,
    AutoRestockForgeSwordsTarget = 4,
    AutoRestockNinjasLeftTarget = 15,
    AutoRestockNinjasRightTarget = 15,
    AutoRestockBerserkersLeftTarget = 15,
    AutoRestockBerserkersRightTarget = 15,
    AutoRestockCatapultBarrelsLeftTarget = 15,
    AutoRestockCatapultBarrelsRightTarget = 15,
    AutoRestockFireTowerAmmoLeftTarget = 12,
    AutoRestockFireTowerAmmoRightTarget = 12,
    IslandMapEnabled = true,
    ZhugeKongmingEnabled = true,
    TeleporterNetworkEnabled = true
};

static void GreecePreset()
{
    var expected = Universal();
    expected.SpeedMultiplier = 4f;
    expected.FastBuild = expected.ShowCalendarHud = expected.HoldPurchaseEnabled = true;
    expected.ArcherScatterEnabled = expected.ArcherImpactEnabled = expected.HeroArcherEnabled = true;
    expected.MusketeerEnabled = expected.HeavyShieldEnabled = expected.InfiniteSteedStamina = true;
    expected.BeggarSpawnIntervalSeconds = 60;
    expected.BeggarCampCapacity = 5;
    expected.CrossWorldMountsEnabled = expected.HermesHeadwearEnabled = true;
    expected.EnemyCountMultiplier = 2f;
    expected.StaffCooldownMultiplier = 0.375f;
    expected.AutoRestockWorkersEnabled = expected.AutoRestockArchersEnabled = expected.AutoRestockNinjasEnabled = true;
    expected.AutoRestockBerserkersEnabled = expected.AutoRestockPeasantsEnabled = expected.AutoRestockFarmersEnabled = true;
    expected.AutoRestockCatapultBarrelsEnabled = expected.AutoRestockFireTowerAmmoEnabled = expected.AutoRestockMusketeersEnabled = true;
    expected.AutoRestockWorkersTarget = 20;
    expected.AutoRestockArchersTarget = 145;
    expected.AutoRestockNinjasTarget = 30;
    expected.AutoRestockBerserkersTarget = 30;
    expected.AutoRestockCatapultBarrelsTarget = 40;
    Snapshot(expected, WorldConfigPresets.CreateDefaultForBiome(5));
}

static void EgyptPreset()
{
    var expected = Universal();
#if KTC_GAME_248 || KTC_GAME_250
    expected.CrossWorldMountsEnabled = true;
#endif
    expected.SpeedMultiplier = 3f;
    expected.FastBuild = expected.ShowCalendarHud = expected.HoldPurchaseEnabled = expected.PetGuardEnabled = true;
    expected.BeggarCampCapacity = 6;
    expected.AutoTaxCollectionEnabled = false;
    expected.AutoRestockPapyrusScrollsEnabled = true;
    expected.EgyptFleetBoatsEnabled = expected.EgyptBannerBoostEnabled = true;
    Snapshot(expected, WorldConfigPresets.CreateDefaultForBiome(6));
}

static void PapyrusProfiles() => WithPath(path =>
{
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """
        {"version":1,"profiles":{
            "egypt":{"FastBuild":false},
            "greece":{"AutoRestockPapyrusScrollsEnabled":true,"AutoRestockPapyrusScrollsTarget":11,"EgyptFleetBoatsEnabled":true,"EgyptBannerBoostEnabled":true}}}
        """);
    var store = new WorldConfigProfileStore(path);
    var egypt = store.GetOrCreate(6, out bool created);
    Equal(false, created);
    Equal(false, egypt.FastBuild);
    Equal(true, egypt.AutoRestockPapyrusScrollsEnabled);
    Equal(true, egypt.EgyptFleetBoatsEnabled);
    Equal(true, egypt.EgyptBannerBoostEnabled);
    Equal(4, egypt.AutoRestockPapyrusScrollsTarget);

    var greece = store.GetOrCreate(5, out _);
    Equal(false, greece.AutoRestockPapyrusScrollsEnabled);
    Equal(false, greece.EgyptFleetBoatsEnabled);
    Equal(false, greece.EgyptBannerBoostEnabled);
    Equal(4, greece.AutoRestockPapyrusScrollsTarget);

    egypt.AutoRestockPapyrusScrollsEnabled = false;
    egypt.EgyptFleetBoatsEnabled = egypt.EgyptBannerBoostEnabled = false;
    egypt.AutoRestockPapyrusScrollsTarget = 0;
    Equal(true, store.Update(6, egypt));
    Equal(true, store.Save());
    egypt = new WorldConfigProfileStore(path).GetOrCreate(6, out _);
    Equal(false, egypt.AutoRestockPapyrusScrollsEnabled);
    Equal(false, egypt.EgyptFleetBoatsEnabled);
    Equal(false, egypt.EgyptBannerBoostEnabled);
    Equal(1, egypt.AutoRestockPapyrusScrollsTarget);
});

static void ForgeProfiles() => WithPath(path =>
{
    var persisted = new System.Collections.Generic.Dictionary<(string, string), object>();
    var config = new BepInEx.Configuration.ConfigFile(persisted);
    ModConfig.Init(config);
    Equal(true, ModConfig.AutoRestockForgeSwordsEnabled.Value);
    Equal(4, ModConfig.AutoRestockForgeSwordsTarget.Value);
    config.Save();
    Equal(true, (bool)persisted[("AutoRestock", "ForgeSwordsEnabled")]);
    Equal(4, (int)persisted[("AutoRestock", "ForgeSwordsTarget")]);

    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """
        {"version":1,"profiles":{
            "egypt":{"FastBuild":false},
            "greece":{"AutoRestockForgeSwordsEnabled":false,"AutoRestockForgeSwordsTarget":12}}}
        """);
    var store = new WorldConfigProfileStore(path);
    var egypt = store.GetOrCreate(6, out bool created);
    Equal(false, created);
    Equal(true, egypt.AutoRestockForgeSwordsEnabled);
    Equal(4, egypt.AutoRestockForgeSwordsTarget);

    var greece = store.GetOrCreate(5, out _);
    Equal(false, greece.AutoRestockForgeSwordsEnabled);
    Equal(4, greece.AutoRestockForgeSwordsTarget);

    var classic = store.GetOrCreate(0, out _);
    classic.AutoRestockForgeSwordsEnabled = false;
    classic.AutoRestockForgeSwordsTarget = 0;
    Equal(true, store.Update(0, classic));
    Equal(true, store.Save());

    var reloaded = new WorldConfigProfileStore(path);
    classic = reloaded.GetOrCreate(0, out _);
    Equal(false, classic.AutoRestockForgeSwordsEnabled);
    Equal(1, classic.AutoRestockForgeSwordsTarget);
    egypt = reloaded.GetOrCreate(6, out _);
    Equal(true, egypt.AutoRestockForgeSwordsEnabled);
    Equal(4, egypt.AutoRestockForgeSwordsTarget);
});

static void HermitTowerProfiles() => WithPath(path =>
{
    var entries = new System.Collections.Generic.Dictionary<(string, string), object>();
    var config = new BepInEx.Configuration.ConfigFile(entries);
    ModConfig.Init(config);
    Equal(false, ModConfig.AutoRestockBerserkerTowersEnabled.Value);
    Equal(false, ModConfig.AutoRestockKnightTowersEnabled.Value);
    config.Save();
    Equal(false, (bool)entries[("AutoRestock", "BerserkerTowersEnabled")]);
    Equal(false, (bool)entries[("AutoRestock", "KnightTowersEnabled")]);

    foreach (int biome in new[] { 0, 1, 2, 3, 4, 5, 6, 99 })
    {
        var preset = WorldConfigPresets.CreateDefaultForBiome(biome);
        Equal((false, false), (preset.AutoRestockBerserkerTowersEnabled, preset.AutoRestockKnightTowersEnabled));
        preset.AutoRestockBerserkerTowersEnabled = preset.AutoRestockKnightTowersEnabled = true;
        var clean = WorldConfigPresets.SanitizeForBiome(preset, biome);
        Equal((true, true), (clean.AutoRestockBerserkerTowersEnabled, clean.AutoRestockKnightTowersEnabled));
    }

    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """
        {"version":1,"profiles":{
            "classic":{"AutoRestockKnightTowersEnabled":true},
            "greece":{"AutoRestockBerserkerTowersEnabled":true},
            "egypt":{"FastBuild":false}}}
        """);
    var store = new WorldConfigProfileStore(path);
    var classic = store.GetOrCreate(0, out _);
    var greece = store.GetOrCreate(5, out _);
    var egypt = store.GetOrCreate(6, out _);
    Equal((false, true), (classic.AutoRestockBerserkerTowersEnabled, classic.AutoRestockKnightTowersEnabled));
    Equal((true, false), (greece.AutoRestockBerserkerTowersEnabled, greece.AutoRestockKnightTowersEnabled));
    Equal((false, false), (egypt.AutoRestockBerserkerTowersEnabled, egypt.AutoRestockKnightTowersEnabled));

    classic.AutoRestockBerserkerTowersEnabled = true;
    greece.AutoRestockBerserkerTowersEnabled = false;
    egypt.AutoRestockKnightTowersEnabled = true;
    Equal(true, store.Update(0, classic));
    Equal(true, store.Update(5, greece));
    Equal(true, store.Update(6, egypt));
    Equal(true, store.Save());
    var reloaded = new WorldConfigProfileStore(path);
    Snapshot(classic, reloaded.GetOrCreate(0, out _));
    Snapshot(greece, reloaded.GetOrCreate(5, out _));
    Snapshot(egypt, reloaded.GetOrCreate(6, out _));
});

static void UniversalPresets()
{
    foreach (int biome in new[] { 0, 1, 2, 3, 4, 99 })
        Snapshot(Universal(), WorldConfigPresets.CreateDefaultForBiome(biome));
}

static void ProfileIsolation() => WithPath(path =>
{
    var store = new WorldConfigProfileStore(path);
    var greece = store.GetOrCreate(5, out bool created);
    Equal(true, created);
    greece.AutoRestockArchersTarget = 162;
    greece.OtherArtefactCooldownMultiplier = 0.75f;
    Equal(true, store.Update(5, greece));

    var egypt = store.GetOrCreate(6, out created);
    Equal(true, created);
    Equal(15, egypt.AutoRestockArchersTarget);
    Equal(1f, egypt.FlailOfAnubisCooldownMultiplier);
    Equal(1f, egypt.OtherArtefactCooldownMultiplier);
    egypt.SpeedMultiplier = 5f;
    egypt.FlailOfAnubisCooldownMultiplier = 0.5f;
    egypt.OtherArtefactCooldownMultiplier = 0.25f;
    egypt.FlailOfAnubisWarriorCount = 13;
    egypt.FlailOfAnubisGreeceSquadCount = 0;
    egypt.FlailOfAnubisNorseSquadCount = 4;
    Equal(true, store.Update(6, egypt));
    Equal(false, store.Update(6, egypt));

    Snapshot(greece, store.GetOrCreate(5, out created));
    Equal(false, created);
    Equal(4f, greece.SpeedMultiplier);
    Snapshot(egypt, store.GetOrCreate(6, out _));
    Equal(true, store.Save());
    var reloaded = new WorldConfigProfileStore(path);
    Snapshot(egypt, reloaded.GetOrCreate(6, out _));
    Snapshot(greece, reloaded.GetOrCreate(5, out _));
});

static void PersistenceAndRecovery() => WithPath(path =>
{
    var store = new WorldConfigProfileStore(path);
    var greece = store.GetOrCreate(5, out _);
    var egypt = store.GetOrCreate(6, out _);
    Equal(true, store.Save());
    var original = File.ReadAllText(path);
    using (var document = JsonDocument.Parse(original))
    {
        Equal(1, document.RootElement.GetProperty("version").GetInt32());
        var profiles = document.RootElement.GetProperty("profiles");
        int fields = 0;
        foreach (var _ in profiles.GetProperty("greece").EnumerateObject()) fields++;
        Equal(104, fields);
        Equal(3f, profiles.GetProperty("egypt").GetProperty("SpeedMultiplier").GetSingle());
    }
    Equal(false, File.Exists(path + ".bak"));

    greece.SpeedMultiplier = 5f;
    store.Update(5, greece);
    Equal(true, store.Save());
    Equal(original, File.ReadAllText(path + ".bak"));

    var reloaded = new WorldConfigProfileStore(path);
    Snapshot(greece, reloaded.GetOrCreate(5, out bool created));
    Equal(false, created);
    Snapshot(egypt, reloaded.GetOrCreate(6, out _));

    File.WriteAllText(path, "{ corrupt");
    var recovered = new WorldConfigProfileStore(path);
    Equal(4f, recovered.GetOrCreate(5, out created).SpeedMultiplier);
    Equal(false, created);
    recovered.Update(5, greece);
    Equal(true, recovered.Save());
    Equal(original, File.ReadAllText(path + ".bak"));
    Snapshot(greece, new WorldConfigProfileStore(path).GetOrCreate(5, out _));
});

static void MissingMainAndUnsupportedVersion() => WithPath(path =>
{
    const string backup = """{"version":1,"profiles":{"biome_99":{"SpeedMultiplier":5}}}""";
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path + ".bak", backup);
    Equal(5f, new WorldConfigProfileStore(path).GetOrCreate(99, out bool created).SpeedMultiplier);
    Equal(false, created);
    File.WriteAllText(path, """{"version":2,"profiles":{"biome_99":{"SpeedMultiplier":1}}}""");
    var recovered = new WorldConfigProfileStore(path);
    Equal(5f, recovered.GetOrCreate(99, out created).SpeedMultiplier);
    Equal(false, created);
    Equal(true, recovered.Save());
    Equal(backup, File.ReadAllText(path + ".bak"));
});

static void LiveStorePreservesBackup() => WithPath(path =>
{
    var store = new WorldConfigProfileStore(path);
    var profile = store.GetOrCreate(5, out _);
    Equal(true, store.Save());
    string original = File.ReadAllText(path);
    profile.SpeedMultiplier = 5f;
    store.Update(5, profile);
    Equal(true, store.Save());

    File.WriteAllText(path, "{ corrupt after initialization");
    profile.SpeedMultiplier = 1f;
    store.Update(5, profile);
    Equal(true, store.Save());
    Equal(original, File.ReadAllText(path + ".bak"));
    Snapshot(profile, new WorldConfigProfileStore(path).GetOrCreate(5, out _));
});

static void PartialOverlay() => WithPath(path =>
{
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """
        {"version":1,"profiles":{
            "greece":{"SpeedMultiplier":99,"ArcherScatterEnabled":false,"FastBuild":null,
                "NativeGemChestBonus":0,"EnemyCountMultiplier":"NaN","StaffCooldownMultiplier":1e99,
                "CrossbowRecruitmentRatio":0.68,"AutoRestockWorkersTarget":-9,"TowerSpotMultiplier":2,"future":{"value":true}},
            "egypt":{"PetGuardEnabled":"false","CoinCourierEnabled":false,"BeggarCampCapacity":7,"TowerSpotMultiplier":3},
            "classic":false}}
        """);
    var store = new WorldConfigProfileStore(path);
    var greece = store.GetOrCreate(5, out bool created);
    Equal(false, created);
    Equal(5f, greece.SpeedMultiplier);
    Equal(false, greece.ArcherScatterEnabled);
    Equal(true, greece.FastBuild);
    Equal(0, greece.NativeGemChestBonus);
    Equal(2f, greece.EnemyCountMultiplier);
    Equal(2f, greece.TowerSpotMultiplier);
    Equal(0.375f, greece.StaffCooldownMultiplier);
    Equal(0.75f, greece.CrossbowRecruitmentRatio);
    Equal(1, greece.AutoRestockWorkersTarget);
    Equal(145, greece.AutoRestockArchersTarget);
    Equal(1f, greece.OtherArtefactCooldownMultiplier);

    var egypt = store.GetOrCreate(6, out created);
    Equal(false, created);
    Equal(true, egypt.PetGuardEnabled);
    Equal(false, egypt.CoinCourierEnabled);
    Equal(7, egypt.BeggarCampCapacity);
    Equal(3f, egypt.SpeedMultiplier);
    Equal(3f, egypt.TowerSpotMultiplier);
    Equal(1f, egypt.FlailOfAnubisCooldownMultiplier);
    Equal(1f, egypt.OtherArtefactCooldownMultiplier);
    Equal(4, egypt.FlailOfAnubisWarriorCount);
    Equal(2, egypt.FlailOfAnubisGreeceSquadCount);
    Equal(2, egypt.FlailOfAnubisNorseSquadCount);
    Snapshot(Universal(), store.GetOrCreate(0, out created));
    Equal(true, created);
});

static void SidedTargetMigration() => WithPath(path =>
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, """
        {"version":1,"profiles":{"greece":{
            "AutoRestockNinjasTarget":32, "AutoRestockNinjasLeftTarget":0,
            "AutoRestockBerserkersTarget":24,
            "AutoRestockCatapultBarrelsTarget":42, "AutoRestockCatapultBarrelsRightTarget":500,
            "AutoRestockFireTowerAmmoTarget":9, "AutoRestockFireTowerAmmoLeftTarget":-5
        }}}
        """);
    var store = new WorldConfigProfileStore(path);
    var profile = store.GetOrCreate(5, out bool created);
    Equal(false, created);
    Equal(0, profile.AutoRestockNinjasLeftTarget);
    Equal(32, profile.AutoRestockNinjasRightTarget);
    Equal(24, profile.AutoRestockBerserkersLeftTarget);
    Equal(24, profile.AutoRestockBerserkersRightTarget);
    Equal(42, profile.AutoRestockCatapultBarrelsLeftTarget);
    Equal(200, profile.AutoRestockCatapultBarrelsRightTarget);
    Equal(0, profile.AutoRestockFireTowerAmmoLeftTarget);
    Equal(9, profile.AutoRestockFireTowerAmmoRightTarget);
    Equal(true, store.Save());
    Snapshot(profile, new WorldConfigProfileStore(path).GetOrCreate(5, out _));
    CfgMigrationTests.Run();
});

static void RestockCapsOverlay() => WithPath(path =>
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, """
        {"version":1,"profiles":{"greece":{
            "AutoRestockPapyrusScrollsTarget":10,"AutoRestockForgeSwordsTarget":10,
            "AutoRestockFireTowerAmmoTarget":15,"AutoRestockFireTowerAmmoRightTarget":200,
            "AutoRestockCatapultBarrelsTarget":200,"AutoRestockCatapultBarrelsLeftTarget":0,
            "AutoRestockCatapultBarrelsRightTarget":200
        }}}
        """);
    var store = new WorldConfigProfileStore(path);
    var profile = store.GetOrCreate(5, out bool created);
    Equal(false, created);
    Equal(4, profile.AutoRestockPapyrusScrollsTarget);
    Equal(4, profile.AutoRestockForgeSwordsTarget);
    Equal(12, profile.AutoRestockFireTowerAmmoTarget);
    Equal(12, profile.AutoRestockFireTowerAmmoLeftTarget);
    Equal(12, profile.AutoRestockFireTowerAmmoRightTarget);
    Equal(200, profile.AutoRestockCatapultBarrelsTarget);
    Equal(0, profile.AutoRestockCatapultBarrelsLeftTarget);
    Equal(200, profile.AutoRestockCatapultBarrelsRightTarget);
    Equal(true, store.Save());
    Snapshot(profile, new WorldConfigProfileStore(path).GetOrCreate(5, out _));
});

static void NumericSanitization()
{
    var raw = new WorldConfigSnapshot
    {
        NativeGemChestBonus = -1, SpeedMultiplier = 99f, ArcherVolleyCount = 0,
        ArcherRateMultiplier = float.NaN, CrossbowRecruitmentRatio = float.PositiveInfinity,
        CoinCourierRecruitPrice = 40, CoinCourierPurseCapacity = 0, CoinCourierMaxCoinsPerVisit = 30,
        CoinCourierKnightCooldown = -1f, HermesHeadwearChancePercent = 105,
        BeggarSpawnIntervalSeconds = 0, BeggarCampCapacity = 99,
        MapSizeMultiplier = float.NegativeInfinity, TowerSpotMultiplier = 99f, WallSpotMultiplier = 0f,
        EnemyCountMultiplier = 12f, EnemyTimelineSpeed = float.PositiveInfinity,
        StaffCooldownMultiplier = 0f, SteedCooldownMultiplier = 5f, OtherArtefactCooldownMultiplier = float.NaN,
        FlailOfAnubisWarriorCount = -1, FlailOfAnubisGreeceSquadCount = 99, FlailOfAnubisNorseSquadCount = 0,
        AutoRestockWorkersTarget = 500, AutoRestockArchersTarget = 0, AutoRestockNinjasTarget = 501,
        AutoRestockBerserkersTarget = -1, AutoRestockPeasantsTarget = -20, AutoRestockCitizenHallsTarget = 99, AutoRestockFarmersTarget = 999,
        AutoRestockCatapultBarrelsTarget = 0, AutoRestockFireTowerAmmoTarget = 500, AutoRestockMusketeersTarget = 800
    };
    var expected = new WorldConfigSnapshot
    {
        NativeGemChestBonus = 0, SpeedMultiplier = 5f, ArcherVolleyCount = 1,
        ArcherRateMultiplier = 1.5f, CrossbowRecruitmentRatio = 0.25f,
        CoinCourierRecruitPrice = 20, CoinCourierPurseCapacity = 1, CoinCourierMaxCoinsPerVisit = 12,
        CoinCourierKnightCooldown = 0f, HermesHeadwearChancePercent = 100,
        BeggarSpawnIntervalSeconds = 1, BeggarCampCapacity = 20,
        MapSizeMultiplier = 2f, TowerSpotMultiplier = 4f, WallSpotMultiplier = 1f,
        EnemyCountMultiplier = 5f, EnemyTimelineSpeed = 1f,
        GreedGrowBossStartDay = 1, GreedGrowBossMaxChancePercent = 1, GreedHurlerStartDay = 1,
        StaffCooldownMultiplier = 0.2f, SteedCooldownMultiplier = 1f,
        FlailOfAnubisCooldownMultiplier = 1f,
        OtherArtefactCooldownMultiplier = 1f,
        FlailOfAnubisWarriorCount = 0, FlailOfAnubisGreeceSquadCount = 4, FlailOfAnubisNorseSquadCount = 0,
        AutoRestockWorkersTarget = 200, AutoRestockArchersTarget = 1, AutoRestockNinjasTarget = 200,
        AutoRestockBerserkersTarget = 1, AutoRestockPeasantsTarget = 1, AutoRestockCitizenHallsTarget = 6, AutoRestockFarmersTarget = 200,
        AutoRestockCatapultBarrelsTarget = 1, AutoRestockFireTowerAmmoTarget = 12, AutoRestockMusketeersTarget = 200,
        AutoRestockPapyrusScrollsTarget = 1, AutoRestockForgeSwordsTarget = 1,
        ThorLightningStrikeCount = 6, ArtemisBowArrowCount = 6, AutoRestockJavelinThrowersTarget = 1
    };
    Snapshot(expected, WorldConfigPresets.SanitizeForBiome(raw, 5));
    foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        raw.TowerSpotMultiplier = value;
        Equal(1f, WorldConfigPresets.SanitizeForBiome(raw, 5).TowerSpotMultiplier);
    }
    raw.CrossbowRecruitmentRatio = 0.56f;
    Equal(0.5f, WorldConfigPresets.SanitizeForBiome(raw, 5).CrossbowRecruitmentRatio);
    raw.CrossbowRecruitmentRatio = 0.92f;
    Equal(1f, WorldConfigPresets.SanitizeForBiome(raw, 5).CrossbowRecruitmentRatio);
}

static void NonGreeceEnforcement()
{
    foreach (int biome in new[] { 0, 6, 99 })
    {
        var raw = WorldConfigPresets.CreateDefaultForBiome(biome);
        raw.CrossWorldMountsEnabled = raw.HermesHeadwearEnabled = raw.AutoRestockFireTowerAmmoEnabled = true;
        raw.StaffCooldownMultiplier = 0.375f;
        raw.AutoRestockFireTowerAmmoTarget = 33;
        var clean = WorldConfigPresets.SanitizeForBiome(raw, biome);
#if KTC_GAME_248 || KTC_GAME_250
        Equal(biome == 6, clean.CrossWorldMountsEnabled);
#else
        Equal(false, clean.CrossWorldMountsEnabled);
#endif
        Equal(false, clean.HermesHeadwearEnabled);
        Equal(false, clean.AutoRestockFireTowerAmmoEnabled);
        Equal(1f, clean.StaffCooldownMultiplier);
        Equal(12, clean.AutoRestockFireTowerAmmoTarget);
    }
}

static void CrossWorldArtefactsOverlay() => WithPath(path =>
{
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """{"version":1,"profiles":{"greece":{"CrossWorldArtefactsEnabled":false},"norselands":{},"egypt":{}}}""");
    var store = new WorldConfigProfileStore(path);
    Equal(false, store.GetOrCreate(5, out bool created).CrossWorldArtefactsEnabled);
    Equal(false, created);
    Equal(true, store.GetOrCreate(3, out created).CrossWorldArtefactsEnabled);
    Equal(false, created);
    Equal(true, store.GetOrCreate(6, out _).CrossWorldArtefactsEnabled);
    Equal(true, store.Save());
    Equal(false, new WorldConfigProfileStore(path).GetOrCreate(5, out _).CrossWorldArtefactsEnabled);
});

static void EnemyDoubleHealthProfiles() => WithPath(path =>
{
    ModConfig.Init(new BepInEx.Configuration.ConfigFile(new()));
    Equal(false, ModConfig.EnemyDoubleHealth.Value);
    Equal(false, WorldConfigPresets.CreateDefaultForBiome(5).EnemyDoubleHealth);

    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """{"version":1,"profiles":{"greece":{"EnemyDoubleHealth":true},"egypt":{}}}""");
    var store = new WorldConfigProfileStore(path);
    Equal(true, store.GetOrCreate(5, out _).EnemyDoubleHealth);
    Equal(false, store.GetOrCreate(6, out _).EnemyDoubleHealth);
    Equal(true, store.Save());

    var reloaded = new WorldConfigProfileStore(path);
    Equal(true, reloaded.GetOrCreate(5, out _).EnemyDoubleHealth);
    Equal(false, reloaded.GetOrCreate(6, out _).EnemyDoubleHealth);
});

static void GreedGrowBossProfiles() => WithPath(path =>
{
    ModConfig.Init(new BepInEx.Configuration.ConfigFile(new()));
    Equal(false, ModConfig.GreedGrowBossEnabled.Value);
    Equal(10, ModConfig.GreedGrowBossStartDay.Value);
    Equal(5, ModConfig.GreedGrowBossMaxChancePercent.Value);

    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """{"version":1,"profiles":{"greece":{"GreedGrowBossEnabled":true,"GreedGrowBossStartDay":99,"GreedGrowBossMaxChancePercent":-4},"egypt":{}}}""");
    var store = new WorldConfigProfileStore(path);
    var greece = store.GetOrCreate(5, out _);
    var egypt = store.GetOrCreate(6, out _);
    Equal(true, greece.GreedGrowBossEnabled);
    Equal(50, greece.GreedGrowBossStartDay);
    Equal(1, greece.GreedGrowBossMaxChancePercent);
    Equal(false, egypt.GreedGrowBossEnabled);
    Equal(10, egypt.GreedGrowBossStartDay);
    Equal(5, egypt.GreedGrowBossMaxChancePercent);

    greece.GreedGrowBossStartDay = 0;
    greece.GreedGrowBossMaxChancePercent = 21;
    store.Update(5, greece);
    Equal(true, store.Save());
    var reloaded = new WorldConfigProfileStore(path);
    var persisted = reloaded.GetOrCreate(5, out _);
    Equal(true, persisted.GreedGrowBossEnabled);
    Equal(1, persisted.GreedGrowBossStartDay);
    Equal(20, persisted.GreedGrowBossMaxChancePercent);
    Snapshot(egypt, reloaded.GetOrCreate(6, out _));
});

static void GreedHurlerProfiles() => WithPath(path =>
{
    ModConfig.Init(new BepInEx.Configuration.ConfigFile(new()));
    Equal(true, ModConfig.GreedHurlerEnabled.Value);
    Equal(15, ModConfig.GreedHurlerStartDay.Value);
    foreach (var (raw, expected) in new[] { (0, 1), (27, 27), (99, 50) })
    {
        ModConfig.Init(new BepInEx.Configuration.ConfigFile(new() { [("Enemy", "GreedHurlerStartDay")] = raw }));
        Equal(expected, ModConfig.GreedHurlerStartDay.Value);
    }

    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """{"version":1,"profiles":{"greece":{"GreedHurlerEnabled":false,"GreedHurlerStartDay":99},"egypt":{}}}""");
    var store = new WorldConfigProfileStore(path);
    var greece = store.GetOrCreate(5, out _);
    var egypt = store.GetOrCreate(6, out _);
    Equal(false, greece.GreedHurlerEnabled);
    Equal(50, greece.GreedHurlerStartDay);
    Equal(true, egypt.GreedHurlerEnabled);
    Equal(15, egypt.GreedHurlerStartDay);

    greece.GreedHurlerStartDay = 0;
    Equal(true, store.Update(5, greece));
    Equal(true, store.Save());
    var reloaded = new WorldConfigProfileStore(path);
    var persisted = reloaded.GetOrCreate(5, out _);
    Equal(false, persisted.GreedHurlerEnabled);
    Equal(1, persisted.GreedHurlerStartDay);
    Snapshot(egypt, reloaded.GetOrCreate(6, out _));
});

static void UnifiedBiomeEnemiesProfiles() => WithPath(path =>
{
    ModConfig.Init(new BepInEx.Configuration.ConfigFile(new()));
    Equal(true, ModConfig.UnifiedBiomeEnemiesEnabled.Value);
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """{"version":1,"profiles":{"classic":{},"greece":{"UnifiedBiomeEnemiesEnabled":false},"egypt":{"UnifiedBiomeEnemiesEnabled":true}}}""");
    var store = new WorldConfigProfileStore(path);
    var greece = store.GetOrCreate(5, out _);
    var egypt = store.GetOrCreate(6, out _);
    Equal(false, greece.UnifiedBiomeEnemiesEnabled);
    Equal(true, egypt.UnifiedBiomeEnemiesEnabled);
    Equal(true, store.GetOrCreate(0, out _).UnifiedBiomeEnemiesEnabled);
    Equal(false, store.Update(5, greece));
    Equal(true, store.Save());
    var reloaded = new WorldConfigProfileStore(path);
    Equal(false, reloaded.GetOrCreate(5, out _).UnifiedBiomeEnemiesEnabled);
    Snapshot(egypt, reloaded.GetOrCreate(6, out _));
    greece.UnifiedBiomeEnemiesEnabled = true;
    Equal(true, reloaded.Update(5, greece));
    Equal(true, reloaded.Save());
    Equal(true, new WorldConfigProfileStore(path).GetOrCreate(5, out _).UnifiedBiomeEnemiesEnabled);
});

static void MetroOutpostProfiles() => WithPath(path =>
{
    ModConfig.Init(new BepInEx.Configuration.ConfigFile(new()));
    Equal(false, ModConfig.MetroOutpostEnabled.Value);
    Equal(false, WorldConfigPresets.CreateDefaultForBiome(5).MetroOutpostEnabled);
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """{"version":1,"profiles":{"greece":{"MetroOutpostEnabled":true},"egypt":{}}}""");
    var store = new WorldConfigProfileStore(path);
    Equal(true, store.GetOrCreate(5, out _).MetroOutpostEnabled);
    Equal(false, store.GetOrCreate(6, out _).MetroOutpostEnabled);
});

static void TradingPostCaravanProfiles() => WithPath(path =>
{
    ModConfig.Init(new BepInEx.Configuration.ConfigFile(new()));
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    Equal(true, WorldConfigPresets.CreateDefaultForBiome(5).TradingPostCaravanEnabled);
    Equal(true, ModConfig.TradingPostCaravanEnabled.Value);
    File.WriteAllText(path, """{"version":1,"profiles":{"greece":{"TradingPostCaravanEnabled":false},"egypt":{}}}""");
    var store = new WorldConfigProfileStore(path);
    Equal(false, store.GetOrCreate(5, out _).TradingPostCaravanEnabled);
    Equal(true, store.GetOrCreate(6, out _).TradingPostCaravanEnabled);
});

static void CitizenSettlementProfiles() => WithPath(path =>
{
    ModConfig.Init(new BepInEx.Configuration.ConfigFile(new()));
    Equal(true, ModConfig.CitizenSettlementEnabled.Value);
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """{"version":1,"profiles":{"greece":{"CitizenSettlementEnabled":false},"egypt":{}}}""");
    var store = new WorldConfigProfileStore(path);
    Equal(false, store.GetOrCreate(5, out _).CitizenSettlementEnabled);
    Equal(true, store.GetOrCreate(6, out _).CitizenSettlementEnabled);
});

static void ForeignMercenaryProfiles() => WithPath(path =>
{
    ModConfig.Init(new BepInEx.Configuration.ConfigFile(new()));
    Equal(true, ModConfig.ForeignMercenariesEnabled.Value);
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """{"version":1,"profiles":{"greece":{"ForeignMercenariesEnabled":false},"egypt":{}}}""");
    var store = new WorldConfigProfileStore(path);
    Equal(false, store.GetOrCreate(5, out _).ForeignMercenariesEnabled);
    Equal(true, store.GetOrCreate(6, out _).ForeignMercenariesEnabled);
});

static void TeleporterNetworkProfiles() => WithPath(path =>
{
    ModConfig.Init(new BepInEx.Configuration.ConfigFile(new()));
    Equal(true, ModConfig.TeleporterNetworkEnabled.Value);
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    File.WriteAllText(path, """{"version":1,"profiles":{"classic":{},"greece":{"TeleporterNetworkEnabled":false},"egypt":{"TeleporterNetworkEnabled":true}}}""");
    var store = new WorldConfigProfileStore(path);
    var greece = store.GetOrCreate(5, out _);
    var egypt = store.GetOrCreate(6, out _);
    Equal(false, greece.TeleporterNetworkEnabled);
    Equal(true, egypt.TeleporterNetworkEnabled);
    Equal(true, store.GetOrCreate(0, out _).TeleporterNetworkEnabled);
    Equal(false, store.Update(5, greece));
    Equal(true, store.Save());
    var reloaded = new WorldConfigProfileStore(path);
    Equal(false, reloaded.GetOrCreate(5, out _).TeleporterNetworkEnabled);
    Snapshot(egypt, reloaded.GetOrCreate(6, out _));
    greece.TeleporterNetworkEnabled = true;
    Equal(true, reloaded.Update(5, greece));
    Equal(true, reloaded.Save());
    Equal(true, new WorldConfigProfileStore(path).GetOrCreate(5, out _).TeleporterNetworkEnabled);
});

static void EgyptMountConfigOverlay() => WithPath(path =>
{
    Directory.CreateDirectory(Path.GetDirectoryName(path));
#if KTC_GAME_248 || KTC_GAME_250
    const bool supported = true;
#else
    const bool supported = false;
#endif
    Equal(supported, WorldConfigPresets.CreateDefaultForBiome(6).CrossWorldMountsEnabled);
    foreach (var (properties, expected) in new[]
    {
        ("{}", supported),
        ("{\"CrossWorldMountsEnabled\":false}", false),
        ("{\"CrossWorldMountsEnabled\":true}", supported)
    })
    {
        File.WriteAllText(path, "{\"version\":1,\"profiles\":{\"egypt\":" + properties + "}}");
        var store = new WorldConfigProfileStore(path);
        Equal(expected, store.GetOrCreate(6, out bool created).CrossWorldMountsEnabled);
        Equal(false, created);
    }
});

static void SpeedMultiplierJsonInput() => WithPath(path =>
{
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    foreach (var (token, expected) in new[]
    {
        ("1", 1f), ("2", 2f), ("3", 3f), ("4", 4f), ("5", 5f),
        ("1.24", 1f), ("1.25", 1.5f), ("1.74", 1.5f), ("1.75", 2f), ("2.3", 2.5f), ("4.75", 5f),
        ("-5", 1f), ("0", 1f), ("0.5", 1f), ("5.1", 5f), ("99", 5f)
    })
    {
        File.WriteAllText(path, $$"""{"version":1,"profiles":{"greece":{"SpeedMultiplier":{{token}} } } }""");
        Equal(expected, new WorldConfigProfileStore(path).GetOrCreate(5, out _).SpeedMultiplier);
    }

    foreach (string token in new[] { "\"NaN\"", "null", "1e99", "-1e99" })
    {
        File.WriteAllText(path, $$"""
            {"version":1,"profiles":{
                "greece":{"SpeedMultiplier":{{token}} },
                "egypt":{"SpeedMultiplier":{{token}} },
                "classic":{"SpeedMultiplier":{{token}} }
            } }
            """);
        var store = new WorldConfigProfileStore(path);
        Equal(4f, store.GetOrCreate(5, out _).SpeedMultiplier);
        Equal(3f, store.GetOrCreate(6, out _).SpeedMultiplier);
        Equal(2f, store.GetOrCreate(0, out _).SpeedMultiplier);
    }
});

static void SpeedMultiplierRoundTrip() => WithPath(path =>
{
    var originalCulture = CultureInfo.CurrentCulture;
    try
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        var store = new WorldConfigProfileStore(path);
        var profile = store.GetOrCreate(0, out _);
        foreach (var (multiplier, label) in new[]
        {
            (1f, "1.0 倍"), (1.5f, "1.5 倍"), (2f, "2.0 倍"),
            (2.5f, "2.5 倍"), (3f, "3.0 倍"), (3.5f, "3.5 倍"),
            (4f, "4.0 倍"), (4.5f, "4.5 倍"), (5f, "5.0 倍")
        })
        {
            profile.SpeedMultiplier = multiplier;
            Equal(true, store.Update(0, profile));
            Equal(true, store.Save());
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            Equal(multiplier, document.RootElement.GetProperty("profiles").GetProperty("classic")
                .GetProperty("SpeedMultiplier").GetSingle());
            Equal(multiplier, new WorldConfigProfileStore(path).GetOrCreate(0, out _).SpeedMultiplier);
            Equal(label, PlayerSpeedPolicy.FormatDisplay(multiplier));
        }
    }
    finally { CultureInfo.CurrentCulture = originalCulture; }
});

static void SpeedMultiplierSanitization()
{
    foreach (var (raw, expected) in new[]
    {
        (1.24f, 1f), (1.25f, 1.5f), (1.74f, 1.5f), (1.75f, 2f), (2.3f, 2.5f), (4.75f, 5f),
        (-5f, 1f), (0f, 1f), (0.5f, 1f), (5.1f, 5f), (99f, 5f)
    })
    {
        Equal(expected, PlayerSpeedPolicy.Sanitize(raw));
        Equal(expected, PlayerSpeedPolicy.SnapSlider(raw));
        Equal(expected, PlayerSpeedPolicy.EffectiveMultiplier(raw));
    }

    foreach (float raw in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        var profile = new WorldConfigSnapshot { SpeedMultiplier = raw };
        Equal(4f, WorldConfigPresets.SanitizeForBiome(profile, 5).SpeedMultiplier);
        Equal(3f, WorldConfigPresets.SanitizeForBiome(profile, 6).SpeedMultiplier);
        Equal(2f, WorldConfigPresets.SanitizeForBiome(profile, 0).SpeedMultiplier);
        Equal(2f, PlayerSpeedPolicy.SnapSlider(raw));
        Equal(1f, PlayerSpeedPolicy.EffectiveMultiplier(raw));
        Equal(2f, PlayerSpeedPolicy.Sanitize(float.NaN, raw));
    }
    Equal(2.5f, PlayerSpeedPolicy.Sanitize(float.NaN, 2.3f));
    Equal(1f, PlayerSpeedPolicy.Sanitize(float.NaN, 0f));
    Equal(5f, PlayerSpeedPolicy.Sanitize(float.NaN, 99f));
}

static void PlayerSpeedScaling()
{
    Equal(25f, PlayerSpeedPolicy.MaxSpeedCap);
    foreach (var (multiplier, expected) in new[]
    {
        (1f, 4.4f), (1.5f, 6.6f), (2f, 8.8f), (2.5f, 11f), (3f, 13.2f),
        (3.5f, 15.4f), (4f, 17.6f), (4.5f, 19.8f), (5f, 22f)
    })
        NearSpeed(expected, PlayerSpeedPolicy.ScaleSpeed(4.4f, multiplier));

    NearSpeed(21.5f, PlayerSpeedPolicy.ScaleSpeed(4.3f, 5f));
    NearSpeed(3f, PlayerSpeedPolicy.ScaleSpeed(2f, 1.5f));
    NearSpeed(5.4f, PlayerSpeedPolicy.ScaleSpeed(3.6f, 1.5f));
    Equal(25f, PlayerSpeedPolicy.ScaleSpeed(6f, 5f));
    Equal(30f, PlayerSpeedPolicy.ScaleSpeed(30f, 1f));
    foreach (float speed in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        Equal(speed, PlayerSpeedPolicy.ScaleSpeed(speed, 5f));
    foreach (float multiplier in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        Equal(4.4f, PlayerSpeedPolicy.ScaleSpeed(4.4f, multiplier));
}

static void PlayerSpeedNestedOverloadGuard()
{
    const float egyptianChariotSpeed = 4.4f;
    var moverA = new IntPtr(1);
    var moverB = new IntPtr(2);
    foreach (var (multiplier, expected) in new[]
    {
        (1f, 4.4f), (1.5f, 6.6f), (2f, 8.8f), (2.5f, 11f), (3f, 13.2f),
        (3.5f, 15.4f), (4f, 17.6f), (4.5f, 19.8f), (5f, 22f)
    })
    {
        // Win 2.5.1：双参重载调用同一 Mover 的单参重载。
        float speed = PlayerSpeedPolicy.ScaleSpeedWithDirection(moverA, egyptianChariotSpeed, multiplier, out var nestedScope);
        try
        {
            NearSpeed(expected, PlayerSpeedPolicy.ScaleSpeedSingle(moverA, speed, multiplier));
        }
        finally
        {
            PlayerSpeedPolicy.ExitDirCall(nestedScope);
        }

        // Win 2.4.3/2.4.8：双参重载内联设速，退出后单参仍可独立缩放。
        speed = PlayerSpeedPolicy.ScaleSpeedWithDirection(moverA, egyptianChariotSpeed, multiplier, out var inlineScope);
        try
        {
            NearSpeed(expected, speed);
        }
        finally
        {
            PlayerSpeedPolicy.ExitDirCall(inlineScope);
        }
        NearSpeed(expected, PlayerSpeedPolicy.ScaleSpeedSingle(moverA, egyptianChariotSpeed, multiplier));
    }

    var nativeFailure = new InvalidOperationException("Simulated native SetSpeed failure");
    try
    {
        PlayerSpeedPolicy.ScaleSpeedWithDirection(moverA, egyptianChariotSpeed, 1.5f, out var failedScope);
        try
        {
            throw nativeFailure;
        }
        finally
        {
            PlayerSpeedPolicy.ExitDirCall(failedScope);
        }
    }
    catch (InvalidOperationException error) when (ReferenceEquals(error, nativeFailure))
    {
    }
    NearSpeed(6.6f, PlayerSpeedPolicy.ScaleSpeedSingle(moverA, egyptianChariotSpeed, 1.5f));

    float speedA = PlayerSpeedPolicy.ScaleSpeedWithDirection(moverA, egyptianChariotSpeed, 1.5f, out var scopeA);
    try
    {
        NearSpeed(8.8f, PlayerSpeedPolicy.ScaleSpeedSingle(moverB, egyptianChariotSpeed, 2f));
        float speedB = PlayerSpeedPolicy.ScaleSpeedWithDirection(moverB, egyptianChariotSpeed, 2f, out var scopeB);
        try
        {
            NearSpeed(8.8f, PlayerSpeedPolicy.ScaleSpeedSingle(moverB, speedB, 2f));
        }
        finally
        {
            PlayerSpeedPolicy.ExitDirCall(scopeB);
        }
        NearSpeed(6.6f, PlayerSpeedPolicy.ScaleSpeedSingle(moverA, speedA, 1.5f));
        NearSpeed(8.8f, PlayerSpeedPolicy.ScaleSpeedSingle(moverB, egyptianChariotSpeed, 2f));

        var zeroScope = PlayerSpeedPolicy.EnterDirCall(IntPtr.Zero);
        try
        {
            NearSpeed(6.6f, PlayerSpeedPolicy.ScaleSpeedSingle(IntPtr.Zero, egyptianChariotSpeed, 1.5f));
            NearSpeed(6.6f, PlayerSpeedPolicy.ScaleSpeedSingle(moverA, speedA, 1.5f));
        }
        finally
        {
            PlayerSpeedPolicy.ExitDirCall(zeroScope);
        }
        NearSpeed(6.6f, PlayerSpeedPolicy.ScaleSpeedSingle(moverA, speedA, 1.5f));
    }
    finally
    {
        PlayerSpeedPolicy.ExitDirCall(scopeA);
    }
    NearSpeed(6.6f, PlayerSpeedPolicy.ScaleSpeedSingle(moverA, egyptianChariotSpeed, 1.5f));
    Equal(false, PlayerSpeedPolicy.IsInDirCall(IntPtr.Zero));
}

static void NearSpeed(float expected, float actual)
{
    if (!(MathF.Abs(actual - expected) < 0.00001f))
        throw new Exception($"Expected speed {expected}, got {actual}");
}

static void FlailCooldownSanitization()
{
    var raw = WorldConfigPresets.CreateDefaultForBiome(6);
    foreach (var (value, expected) in new[]
    {
        (float.NaN, 1f), (float.PositiveInfinity, 1f), (float.NegativeInfinity, 1f),
        (0.1f, 0.2f), (1.2f, 1f), (0.5f, 0.5f)
    })
    {
        raw.FlailOfAnubisCooldownMultiplier = value;
        Equal(expected, WorldConfigPresets.SanitizeForBiome(raw, 6).FlailOfAnubisCooldownMultiplier);
    }

    raw.FlailOfAnubisCooldownMultiplier = 0.5f;
    foreach (int biome in new[] { 0, 1, 2, 3, 4, 5, 99 })
        Equal(1f, WorldConfigPresets.SanitizeForBiome(raw, biome).FlailOfAnubisCooldownMultiplier);
}

static void ArtefactSettingsSanitization()
{
    var raw = WorldConfigPresets.CreateDefaultForBiome(6);
    foreach (var (value, expected) in new[]
    {
        (float.NaN, 1f), (float.PositiveInfinity, 1f), (float.NegativeInfinity, 1f),
        (0.1f, 0.2f), (1.2f, 1f), (0.5f, 0.5f)
    })
    {
        raw.OtherArtefactCooldownMultiplier = value;
        foreach (int biome in new[] { 0, 1, 2, 3, 4, 5, 6, 99 })
            Equal(expected, WorldConfigPresets.SanitizeForBiome(raw, biome).OtherArtefactCooldownMultiplier);
    }

    raw.FlailOfAnubisCooldownMultiplier = 0.5f;
    foreach (var (value, warriors, squads) in new[] { (-1, 0, 0), (0, 0, 0), (3, 3, 3), (16, 16, 4), (99, 16, 4) })
    {
        raw.FlailOfAnubisWarriorCount = value;
        raw.FlailOfAnubisGreeceSquadCount = value;
        raw.FlailOfAnubisNorseSquadCount = value;
        foreach (int biome in new[] { 5, 6 })
        {
            var clean = WorldConfigPresets.SanitizeForBiome(raw, biome);
            Equal(warriors, clean.FlailOfAnubisWarriorCount);
            Equal(squads, clean.FlailOfAnubisGreeceSquadCount);
            Equal(squads, clean.FlailOfAnubisNorseSquadCount);
            Equal(biome == 6 ? 0.5f : 1f, clean.FlailOfAnubisCooldownMultiplier);
        }
    }

    foreach (int biome in new[] { 0, 1, 2, 3, 4, 99 })
    {
        var clean = WorldConfigPresets.SanitizeForBiome(raw, biome);
        Equal(4, clean.FlailOfAnubisWarriorCount);
        Equal(2, clean.FlailOfAnubisGreeceSquadCount);
        Equal(2, clean.FlailOfAnubisNorseSquadCount);
        Equal(0.5f, clean.OtherArtefactCooldownMultiplier);
    }
}

static void SharedSummonProfileIsolation() => WithPath(path =>
{
    var store = new WorldConfigProfileStore(path);
    var greece = store.GetOrCreate(5, out _);
    greece.FlailOfAnubisWarriorCount = 0;
    greece.FlailOfAnubisGreeceSquadCount = 3;
    greece.FlailOfAnubisNorseSquadCount = 1;
    var egypt = store.GetOrCreate(6, out _);
    egypt.FlailOfAnubisWarriorCount = 16;
    egypt.FlailOfAnubisGreeceSquadCount = 0;
    egypt.FlailOfAnubisNorseSquadCount = 4;
    Equal(true, store.Update(5, greece));
    Equal(true, store.Update(6, egypt));
    Equal(true, store.Save());

    var reloaded = new WorldConfigProfileStore(path);
    Snapshot(greece, reloaded.GetOrCreate(5, out _));
    Snapshot(egypt, reloaded.GetOrCreate(6, out _));
});

static void PanelGatingAndSubtitle()
{
    string[] names = { "经典", "幕府", "死地", "北欧", "八十年代", "希腊", "埃及" };
    string[] keys = { "classic", "shogun", "deadlands", "norselands", "k80s", "greece", "egypt" };
    Equal(false, WorldConfigProfiles.IsGreeceOnlyBlockedForBiome(-1));
    Equal(false, WorldConfigProfiles.IsEgyptOnlyBlockedForBiome(-1));
    Equal(false, WorldConfigProfiles.IsEgyptOrGreeceOnlyBlockedForBiome(-1));
    Equal("未进入世界", WorldConfigProfiles.BiomeDisplayName(-1));
    Equal("当前世界配置：未进入世界（全局默认）", WorldConfigProfiles.FormatPanelSubtitle(-1));
    for (int biome = 0; biome < names.Length; biome++)
    {
        Equal(biome != 5, WorldConfigProfiles.IsGreeceOnlyBlockedForBiome(biome));
        Equal(biome != 6, WorldConfigProfiles.IsEgyptOnlyBlockedForBiome(biome));
        Equal(biome != 5 && biome != 6, WorldConfigProfiles.IsEgyptOrGreeceOnlyBlockedForBiome(biome));
        Equal(keys[biome], WorldConfigProfiles.BiomeKey(biome));
        Equal("当前世界配置：" + names[biome] + "（独立记忆）", WorldConfigProfiles.FormatPanelSubtitle(biome));
    }
    Equal(true, WorldConfigProfiles.IsGreeceOnlyBlockedForBiome(99));
    Equal(true, WorldConfigProfiles.IsEgyptOnlyBlockedForBiome(99));
    Equal(true, WorldConfigProfiles.IsEgyptOrGreeceOnlyBlockedForBiome(99));
    Equal("biome_99", WorldConfigProfiles.BiomeKey(99));
    Equal("当前世界配置：世界 #99（独立记忆）", WorldConfigProfiles.FormatPanelSubtitle(99));

    // Title-screen BiomeHolder can report 0 or slot-0 biome while not in the main gameplay scene.
    Equal(WorldConfigProfiles.NoActiveBiome, WorldConfigProfiles.ResolveActiveBiome(inWorldContext: false, rawBiomeIndex: 0));
    Equal(WorldConfigProfiles.NoActiveBiome, WorldConfigProfiles.ResolveActiveBiome(inWorldContext: false, rawBiomeIndex: 5));
    Equal(WorldConfigProfiles.NoActiveBiome, WorldConfigProfiles.ResolveActiveBiome(inWorldContext: false, rawBiomeIndex: 6));
    Equal(WorldConfigProfiles.NoActiveBiome, WorldConfigProfiles.ResolveActiveBiome(inWorldContext: true, rawBiomeIndex: -1));
    Equal(5, WorldConfigProfiles.ResolveActiveBiome(inWorldContext: true, rawBiomeIndex: 5));
    Equal(6, WorldConfigProfiles.ResolveActiveBiome(inWorldContext: true, rawBiomeIndex: 6));
}

static void FailedWriteCleansTemp() => WithPath(path =>
{
    Directory.CreateDirectory(path); // An existing directory makes atomic promotion fail.
    var store = new WorldConfigProfileStore(path);
    store.GetOrCreate(5, out _);
    Equal(false, store.Save());
    Equal(0, Directory.GetFiles(Path.GetDirectoryName(path)).Length);
});

static void WithPath(Action<string> action)
{
    string directory = Path.Combine(Path.GetTempPath(), "ktc-profiles-" + Guid.NewGuid().ToString("N"));
    try { action(Path.Combine(directory, "KingdomEnhancedMod", "world-profiles.v1.json")); }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
}

static void Snapshot(WorldConfigSnapshot expected, WorldConfigSnapshot actual)
{
    var properties = typeof(WorldConfigSnapshot).GetProperties();
    Equal(104, properties.Length);
    foreach (var property in properties)
    {
        object want = property.GetValue(expected), got = property.GetValue(actual);
        if (!Equals(want, got))
            throw new Exception($"{property.Name}: expected {want}, got {got}");
    }
}

static void Equal<T>(T expected, T actual)
{
    if (!Equals(expected, actual))
        throw new Exception($"Expected {expected}, got {actual}");
}

// ModConfig initializes Giantification as a separate global feature in the game host.
namespace KingdomEnhancedMod
{
    internal static class GiantificationPolicy
    {
        internal const float DefaultScale = 1.75f;
        internal static float SanitizeScale(float value) => value;
    }

    internal static class GiantificationRuntime
    {
        internal static void OnSettingsChanged() { }
    }
}
