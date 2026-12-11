using System;
using System.IO;
using System.Text.Json;
using KingdomEnhancedMod;

var cases = new Action[]
{
    GreecePreset, EgyptPreset, UniversalPresets, ProfileIsolation, PersistenceAndRecovery,
    LiveStorePreservesBackup, MissingMainAndUnsupportedVersion, PartialOverlay, SidedTargetMigration, NumericSanitization, NonGreeceEnforcement,
    FlailCooldownSanitization, ArtefactSettingsSanitization, PanelGatingAndSubtitle, FailedWriteCleansTemp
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
    SpeedMultiplier = 2,
    ShowPopulationHud = true,
    ArcherVolleyCount = 3,
    ArcherRateMultiplier = 1.5f,
    CrossbowRecruitmentRatio = 0.25f,
    CoinCourierEnabled = true,
    CoinCourierRecruitPrice = 8,
    CoinCourierPurseCapacity = 12,
    CoinCourierMaxCoinsPerVisit = 4,
    CoinCourierKnightCooldown = 15f,
    HermesHeadwearChancePercent = 30,
    BeggarSpawnIntervalSeconds = 120,
    BeggarCampCapacity = 4,
    MapSizeMultiplier = 2f,
    TowerSpotMultiplier = 2f,
    WallSpotMultiplier = 1f,
    EnemyCountMultiplier = 1f,
    EnemyTimelineSpeed = 1f,
    StaffCooldownMultiplier = 1f,
    FlailOfAnubisCooldownMultiplier = 1f,
    OtherArtefactCooldownMultiplier = 1f,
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
    AutoRestockFarmersTarget = 15,
    AutoRestockCatapultBarrelsTarget = 15,
    AutoRestockFireTowerAmmoTarget = 15,
    AutoRestockMusketeersTarget = 15,
    AutoRestockNinjasLeftTarget = 15,
    AutoRestockNinjasRightTarget = 15,
    AutoRestockBerserkersLeftTarget = 15,
    AutoRestockBerserkersRightTarget = 15,
    AutoRestockCatapultBarrelsLeftTarget = 15,
    AutoRestockCatapultBarrelsRightTarget = 15,
    AutoRestockFireTowerAmmoLeftTarget = 15,
    AutoRestockFireTowerAmmoRightTarget = 15
};

static void GreecePreset()
{
    var expected = Universal();
    expected.SpeedMultiplier = 4;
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
    expected.SpeedMultiplier = 3;
    expected.FastBuild = expected.ShowCalendarHud = expected.HoldPurchaseEnabled = expected.PetGuardEnabled = true;
    expected.BeggarCampCapacity = 6;
    expected.AutoTaxCollectionEnabled = false;
    Snapshot(expected, WorldConfigPresets.CreateDefaultForBiome(6));
}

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
    egypt.SpeedMultiplier = 5;
    egypt.FlailOfAnubisCooldownMultiplier = 0.5f;
    egypt.OtherArtefactCooldownMultiplier = 0.25f;
    egypt.FlailOfAnubisWarriorCount = 13;
    egypt.FlailOfAnubisGreeceSquadCount = 0;
    egypt.FlailOfAnubisNorseSquadCount = 4;
    Equal(true, store.Update(6, egypt));
    Equal(false, store.Update(6, egypt));

    Snapshot(greece, store.GetOrCreate(5, out created));
    Equal(false, created);
    Equal(4, greece.SpeedMultiplier);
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
        Equal(70, fields);
        Equal(3, profiles.GetProperty("egypt").GetProperty("SpeedMultiplier").GetInt32());
    }
    Equal(false, File.Exists(path + ".bak"));

    greece.SpeedMultiplier = 5;
    store.Update(5, greece);
    Equal(true, store.Save());
    Equal(original, File.ReadAllText(path + ".bak"));

    var reloaded = new WorldConfigProfileStore(path);
    Snapshot(greece, reloaded.GetOrCreate(5, out bool created));
    Equal(false, created);
    Snapshot(egypt, reloaded.GetOrCreate(6, out _));

    File.WriteAllText(path, "{ corrupt");
    var recovered = new WorldConfigProfileStore(path);
    Equal(4, recovered.GetOrCreate(5, out created).SpeedMultiplier);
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
    Equal(5, new WorldConfigProfileStore(path).GetOrCreate(99, out bool created).SpeedMultiplier);
    Equal(false, created);
    File.WriteAllText(path, """{"version":2,"profiles":{"biome_99":{"SpeedMultiplier":1}}}""");
    var recovered = new WorldConfigProfileStore(path);
    Equal(5, recovered.GetOrCreate(99, out created).SpeedMultiplier);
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
    profile.SpeedMultiplier = 5;
    store.Update(5, profile);
    Equal(true, store.Save());

    File.WriteAllText(path, "{ corrupt after initialization");
    profile.SpeedMultiplier = 1;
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
                "CrossbowRecruitmentRatio":0.68,"AutoRestockWorkersTarget":-9,"future":{"value":true}},
            "egypt":{"PetGuardEnabled":"false","CoinCourierEnabled":false,"BeggarCampCapacity":7},
            "classic":false}}
        """);
    var store = new WorldConfigProfileStore(path);
    var greece = store.GetOrCreate(5, out bool created);
    Equal(false, created);
    Equal(5, greece.SpeedMultiplier);
    Equal(false, greece.ArcherScatterEnabled);
    Equal(true, greece.FastBuild);
    Equal(0, greece.NativeGemChestBonus);
    Equal(2f, greece.EnemyCountMultiplier);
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
    Equal(3, egypt.SpeedMultiplier);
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

static void NumericSanitization()
{
    var raw = new WorldConfigSnapshot
    {
        NativeGemChestBonus = -1, SpeedMultiplier = 99, ArcherVolleyCount = 0,
        ArcherRateMultiplier = float.NaN, CrossbowRecruitmentRatio = float.PositiveInfinity,
        CoinCourierRecruitPrice = 40, CoinCourierPurseCapacity = 0, CoinCourierMaxCoinsPerVisit = 30,
        CoinCourierKnightCooldown = -1f, HermesHeadwearChancePercent = 105,
        BeggarSpawnIntervalSeconds = 0, BeggarCampCapacity = 99,
        MapSizeMultiplier = float.NegativeInfinity, TowerSpotMultiplier = 99f, WallSpotMultiplier = 0f,
        EnemyCountMultiplier = 12f, EnemyTimelineSpeed = float.PositiveInfinity,
        StaffCooldownMultiplier = 0f, SteedCooldownMultiplier = 5f, OtherArtefactCooldownMultiplier = float.NaN,
        AutoRestockWorkersTarget = 500, AutoRestockArchersTarget = 0, AutoRestockNinjasTarget = 501,
        AutoRestockBerserkersTarget = -1, AutoRestockPeasantsTarget = -20, AutoRestockFarmersTarget = 999,
        AutoRestockCatapultBarrelsTarget = 0, AutoRestockFireTowerAmmoTarget = 500, AutoRestockMusketeersTarget = 800
    };
    var expected = new WorldConfigSnapshot
    {
        NativeGemChestBonus = 0, SpeedMultiplier = 5, ArcherVolleyCount = 1,
        ArcherRateMultiplier = 1.5f, CrossbowRecruitmentRatio = 0.25f,
        CoinCourierRecruitPrice = 20, CoinCourierPurseCapacity = 1, CoinCourierMaxCoinsPerVisit = 12,
        CoinCourierKnightCooldown = 0f, HermesHeadwearChancePercent = 100,
        BeggarSpawnIntervalSeconds = 1, BeggarCampCapacity = 20,
        MapSizeMultiplier = 2f, TowerSpotMultiplier = 4f, WallSpotMultiplier = 1f,
        EnemyCountMultiplier = 5f, EnemyTimelineSpeed = 1f,
        StaffCooldownMultiplier = 0.2f, SteedCooldownMultiplier = 1f,
        FlailOfAnubisCooldownMultiplier = 1f,
        OtherArtefactCooldownMultiplier = 1f,
        FlailOfAnubisWarriorCount = 4, FlailOfAnubisGreeceSquadCount = 2, FlailOfAnubisNorseSquadCount = 2,
        AutoRestockWorkersTarget = 200, AutoRestockArchersTarget = 1, AutoRestockNinjasTarget = 200,
        AutoRestockBerserkersTarget = 1, AutoRestockPeasantsTarget = 1, AutoRestockFarmersTarget = 200,
        AutoRestockCatapultBarrelsTarget = 1, AutoRestockFireTowerAmmoTarget = 200, AutoRestockMusketeersTarget = 200
    };
    Snapshot(expected, WorldConfigPresets.SanitizeForBiome(raw, 5));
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
        Equal(false, clean.CrossWorldMountsEnabled);
        Equal(false, clean.HermesHeadwearEnabled);
        Equal(false, clean.AutoRestockFireTowerAmmoEnabled);
        Equal(1f, clean.StaffCooldownMultiplier);
        Equal(33, clean.AutoRestockFireTowerAmmoTarget);
    }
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

    foreach (var (value, warriors, squads) in new[] { (-1, 0, 0), (0, 0, 0), (3, 3, 3), (16, 16, 4), (99, 16, 4) })
    {
        raw.FlailOfAnubisWarriorCount = value;
        raw.FlailOfAnubisGreeceSquadCount = value;
        raw.FlailOfAnubisNorseSquadCount = value;
        var egypt = WorldConfigPresets.SanitizeForBiome(raw, 6);
        Equal(warriors, egypt.FlailOfAnubisWarriorCount);
        Equal(squads, egypt.FlailOfAnubisGreeceSquadCount);
        Equal(squads, egypt.FlailOfAnubisNorseSquadCount);
    }

    foreach (int biome in new[] { 0, 1, 2, 3, 4, 5, 99 })
    {
        var clean = WorldConfigPresets.SanitizeForBiome(raw, biome);
        Equal(4, clean.FlailOfAnubisWarriorCount);
        Equal(2, clean.FlailOfAnubisGreeceSquadCount);
        Equal(2, clean.FlailOfAnubisNorseSquadCount);
        Equal(0.5f, clean.OtherArtefactCooldownMultiplier);
    }
}

static void PanelGatingAndSubtitle()
{
    string[] names = { "经典", "幕府", "死地", "北欧", "八十年代", "希腊", "埃及" };
    string[] keys = { "classic", "shogun", "deadlands", "norselands", "k80s", "greece", "egypt" };
    Equal(false, WorldConfigProfiles.IsGreeceOnlyBlockedForBiome(-1));
    Equal(false, WorldConfigProfiles.IsEgyptOnlyBlockedForBiome(-1));
    Equal("未进入世界", WorldConfigProfiles.BiomeDisplayName(-1));
    Equal("当前世界配置：未进入世界（全局默认）", WorldConfigProfiles.FormatPanelSubtitle(-1));
    for (int biome = 0; biome < names.Length; biome++)
    {
        Equal(biome != 5, WorldConfigProfiles.IsGreeceOnlyBlockedForBiome(biome));
        Equal(biome != 6, WorldConfigProfiles.IsEgyptOnlyBlockedForBiome(biome));
        Equal(keys[biome], WorldConfigProfiles.BiomeKey(biome));
        Equal("当前世界配置：" + names[biome] + "（独立记忆）", WorldConfigProfiles.FormatPanelSubtitle(biome));
    }
    Equal(true, WorldConfigProfiles.IsGreeceOnlyBlockedForBiome(99));
    Equal(true, WorldConfigProfiles.IsEgyptOnlyBlockedForBiome(99));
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
    Equal(70, properties.Length);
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
