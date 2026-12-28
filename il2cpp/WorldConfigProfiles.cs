using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
#if BIE
using BepInEx.Configuration;
#endif
#if BIE || ANDROID
using HarmonyLib;
#endif

namespace KingdomEnhancedMod;

internal struct WorldConfigSnapshot
{
    public bool Enabled { get; set; }
    public bool InfiniteMoney { get; set; }
    public int NativeGemChestBonus { get; set; }
    public bool InfiniteSteedStamina { get; set; }
    public float SpeedMultiplier { get; set; }
    public bool FastBuild { get; set; }
    public bool ShowCalendarHud { get; set; }
    public bool IslandMapEnabled { get; set; }
    public bool ShowPopulationHud { get; set; }
    public bool HoldPurchaseEnabled { get; set; }
    public bool DenseThicketsEnabled { get; set; }
    public bool FastForestRecedeEnabled { get; set; }
    public bool PetGuardEnabled { get; set; }
    public bool ArcherScatterEnabled { get; set; }
    public bool ArcherRateEnabled { get; set; }
    public bool ArcherImpactEnabled { get; set; }
    public bool HeroArcherEnabled { get; set; }
    public float CrossbowRecruitmentRatio { get; set; }
    public bool MusketeerEnabled { get; set; }
    public bool CoinCourierEnabled { get; set; }
    public bool HeavyShieldEnabled { get; set; }
    public int CoinCourierRecruitPrice { get; set; }
    public int CoinCourierPurseCapacity { get; set; }
    public int CoinCourierMaxCoinsPerVisit { get; set; }
    public float CoinCourierKnightCooldown { get; set; }
    public int ArcherVolleyCount { get; set; }
    public float ArcherRateMultiplier { get; set; }
    public bool HermesHeadwearEnabled { get; set; }
    public int HermesHeadwearChancePercent { get; set; }
    public int BeggarSpawnIntervalSeconds { get; set; }
    public int BeggarCampCapacity { get; set; }
    public float MapSizeMultiplier { get; set; }
    public float TowerSpotMultiplier { get; set; }
    public float WallSpotMultiplier { get; set; }
    public bool CrossWorldMountsEnabled { get; set; }
    public bool FarmPastureEnabled { get; set; }
    public bool ForeignMercenariesEnabled { get; set; }
    public bool CitizenSettlementEnabled { get; set; }
    public bool TradingPostCaravanEnabled { get; set; }
    public bool MetroOutpostEnabled { get; set; }
    public float EnemyCountMultiplier { get; set; }
    public float EnemyTimelineSpeed { get; set; }
    public bool EnemyDoubleHealth { get; set; }
    public bool GreedGrowBossEnabled { get; set; }
    public int GreedGrowBossStartDay { get; set; }
    public int GreedGrowBossMaxChancePercent { get; set; }
    public bool GreedHurlerEnabled { get; set; }
    public int GreedHurlerStartDay { get; set; }
    public bool UnifiedBiomeEnemiesEnabled { get; set; }
    public float StaffCooldownMultiplier { get; set; }
    public float FlailOfAnubisCooldownMultiplier { get; set; }
    public bool CrossWorldArtefactsEnabled { get; set; }
    public float OtherArtefactCooldownMultiplier { get; set; }
    public bool ArtefactBoostEnabled { get; set; }
    public int ThorLightningStrikeCount { get; set; }
    public int ArtemisBowArrowCount { get; set; }
    public bool AutoRestockPikemenEnabled { get; set; }
    public int AutoRestockPikemenLeftTarget { get; set; }
    public int AutoRestockPikemenRightTarget { get; set; }
    public bool AutoRestockJavelinThrowersEnabled { get; set; }
    public int AutoRestockJavelinThrowersTarget { get; set; }
    public int FlailOfAnubisWarriorCount { get; set; }
    public int FlailOfAnubisGreeceSquadCount { get; set; }
    public int FlailOfAnubisNorseSquadCount { get; set; }
    public float SteedCooldownMultiplier { get; set; }
    public bool AutoTaxCollectionEnabled { get; set; }
    public bool AutoRestockWorkersEnabled { get; set; }
    public bool AutoRestockArchersEnabled { get; set; }
    public bool AutoRestockNinjasEnabled { get; set; }
    public bool AutoRestockBerserkersEnabled { get; set; }
    public bool AutoRestockPeasantsEnabled { get; set; }
    public bool AutoRestockCitizenHallsEnabled { get; set; }
    public bool AutoRestockFarmersEnabled { get; set; }
    public bool AutoRestockCatapultBarrelsEnabled { get; set; }
    public bool AutoRestockFireTowerAmmoEnabled { get; set; }
    public bool AutoRestockMusketeersEnabled { get; set; }
    public bool AutoRestockPapyrusScrollsEnabled { get; set; }
    public bool EgyptFleetBoatsEnabled { get; set; }
    public bool EgyptBannerBoostEnabled { get; set; }
    public bool AutoRestockForgeSwordsEnabled { get; set; }
    public bool AutoRestockBerserkerTowersEnabled { get; set; }
    public bool AutoRestockKnightTowersEnabled { get; set; }
    public int AutoRestockWorkersTarget { get; set; }
    public int AutoRestockArchersTarget { get; set; }
    public int AutoRestockNinjasTarget { get; set; }
    public int AutoRestockBerserkersTarget { get; set; }
    public int AutoRestockPeasantsTarget { get; set; }
    public int AutoRestockCitizenHallsTarget { get; set; }
    public int AutoRestockFarmersTarget { get; set; }
    public int AutoRestockCatapultBarrelsTarget { get; set; }
    public int AutoRestockFireTowerAmmoTarget { get; set; }
    public int AutoRestockMusketeersTarget { get; set; }
    public int AutoRestockPapyrusScrollsTarget { get; set; }
    public int AutoRestockForgeSwordsTarget { get; set; }
    public int AutoRestockNinjasLeftTarget { get; set; }
    public int AutoRestockNinjasRightTarget { get; set; }
    public int AutoRestockBerserkersLeftTarget { get; set; }
    public int AutoRestockBerserkersRightTarget { get; set; }
    public int AutoRestockCatapultBarrelsLeftTarget { get; set; }
    public int AutoRestockCatapultBarrelsRightTarget { get; set; }
    public int AutoRestockFireTowerAmmoLeftTarget { get; set; }
    public int AutoRestockFireTowerAmmoRightTarget { get; set; }
    public bool ZhugeKongmingEnabled { get; set; }
    public bool TeleporterNetworkEnabled { get; set; }
}

internal static class WorldConfigPresets
{
    internal static WorldConfigSnapshot CreateDefaultForBiome(int biomeIndex)
    {
        var profile = new WorldConfigSnapshot
        {
            Enabled = true,
            NativeGemChestBonus = 4,
            SpeedMultiplier = PlayerSpeedPolicy.DefaultMultiplier,
            ShowPopulationHud = true,
            ArcherVolleyCount = 3,
            ArcherRateMultiplier = 1.5f,
            CrossbowRecruitmentRatio = 0.25f,
            CoinCourierEnabled = true,
            FarmPastureEnabled = true,
            ForeignMercenariesEnabled = true,
            CitizenSettlementEnabled = true,
            TradingPostCaravanEnabled = true,
            MetroOutpostEnabled = false,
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
            GreedGrowBossEnabled = false,
            GreedGrowBossStartDay = 10,
            GreedGrowBossMaxChancePercent = 5,
            GreedHurlerEnabled = true,
            GreedHurlerStartDay = 15,
            UnifiedBiomeEnemiesEnabled = true,
            StaffCooldownMultiplier = 1f,
            FlailOfAnubisCooldownMultiplier = 1f,
            CrossWorldArtefactsEnabled = true,
            OtherArtefactCooldownMultiplier = 1f,
            ArtefactBoostEnabled = false,
            ThorLightningStrikeCount = 6,
            ArtemisBowArrowCount = 6,
            AutoRestockPikemenEnabled = false,
            AutoRestockPikemenLeftTarget = 15,
            AutoRestockPikemenRightTarget = 15,
            AutoRestockJavelinThrowersEnabled = false,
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
            AutoRestockPapyrusScrollsEnabled = false,
            EgyptFleetBoatsEnabled = false,
            EgyptBannerBoostEnabled = false,
            AutoRestockPapyrusScrollsTarget = 4,
            AutoRestockForgeSwordsEnabled = true,
            AutoRestockBerserkerTowersEnabled = false,
            AutoRestockKnightTowersEnabled = false,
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

        switch (biomeIndex)
        {
            case WorldConfigProfiles.GreeceBiomeIndex:
                profile.SpeedMultiplier = 4f;
                profile.FastBuild = true;
                profile.ShowCalendarHud = true;
                profile.HoldPurchaseEnabled = true;
                profile.ArcherScatterEnabled = true;
                profile.ArcherImpactEnabled = true;
                profile.HeroArcherEnabled = true;
                profile.MusketeerEnabled = true;
                profile.HeavyShieldEnabled = true;
                profile.InfiniteSteedStamina = true;
                profile.BeggarSpawnIntervalSeconds = 60;
                profile.BeggarCampCapacity = 5;
                profile.CrossWorldMountsEnabled = true;
                profile.EnemyCountMultiplier = 2f;
                profile.StaffCooldownMultiplier = 0.375f;
                profile.HermesHeadwearEnabled = true;
                profile.AutoRestockWorkersEnabled = true;
                profile.AutoRestockArchersEnabled = true;
                profile.AutoRestockNinjasEnabled = true;
                profile.AutoRestockBerserkersEnabled = true;
                profile.AutoRestockPeasantsEnabled = true;
                profile.AutoRestockFarmersEnabled = true;
                profile.AutoRestockCatapultBarrelsEnabled = true;
                profile.AutoRestockFireTowerAmmoEnabled = true;
                profile.AutoRestockMusketeersEnabled = true;
                profile.AutoRestockWorkersTarget = 20;
                profile.AutoRestockArchersTarget = 145;
                profile.AutoRestockNinjasTarget = 30;
                profile.AutoRestockBerserkersTarget = 30;
                profile.AutoRestockCatapultBarrelsTarget = 40;
                break;
            case WorldConfigProfiles.EgyptBiomeIndex:
#if KTC_GAME_248 || KTC_GAME_250
                profile.CrossWorldMountsEnabled = true;
#endif
                profile.SpeedMultiplier = 3f;
                profile.FastBuild = true;
                profile.ShowCalendarHud = true;
                profile.HoldPurchaseEnabled = true;
                profile.PetGuardEnabled = true;
                profile.BeggarCampCapacity = 6;
                profile.AutoTaxCollectionEnabled = false;
                profile.AutoRestockPapyrusScrollsEnabled = true;
                profile.EgyptFleetBoatsEnabled = true;
                profile.EgyptBannerBoostEnabled = true;
                profile.AutoRestockPapyrusScrollsTarget = 4;
                break;
        }
        return profile;
    }

    internal static WorldConfigSnapshot SanitizeForBiome(WorldConfigSnapshot raw, int biomeIndex)
    {
        var preset = CreateDefaultForBiome(biomeIndex);
        raw.NativeGemChestBonus = Math.Clamp(raw.NativeGemChestBonus, 0, 10);
        raw.SpeedMultiplier = PlayerSpeedPolicy.Sanitize(raw.SpeedMultiplier, preset.SpeedMultiplier);
        raw.ArcherVolleyCount = Math.Clamp(raw.ArcherVolleyCount, 1, 3);
        raw.ArcherRateMultiplier = FiniteClamp(raw.ArcherRateMultiplier, 1f, 2f, preset.ArcherRateMultiplier);
        float ratio = FiniteClamp(raw.CrossbowRecruitmentRatio, 0.25f, 1f, preset.CrossbowRecruitmentRatio);
        raw.CrossbowRecruitmentRatio = MathF.Round(ratio * 4f, MidpointRounding.AwayFromZero) * 0.25f;
        raw.CoinCourierRecruitPrice = Math.Clamp(raw.CoinCourierRecruitPrice, 1, 20);
        raw.CoinCourierPurseCapacity = Math.Clamp(raw.CoinCourierPurseCapacity, 1, 40);
        raw.CoinCourierMaxCoinsPerVisit = Math.Clamp(raw.CoinCourierMaxCoinsPerVisit, 1, 12);
        raw.CoinCourierKnightCooldown = FiniteClamp(raw.CoinCourierKnightCooldown, 0f, 120f, preset.CoinCourierKnightCooldown);
        raw.HermesHeadwearChancePercent = Math.Clamp(raw.HermesHeadwearChancePercent, 0, 100);
        raw.BeggarSpawnIntervalSeconds = Math.Clamp(raw.BeggarSpawnIntervalSeconds, 1, 120);
        raw.BeggarCampCapacity = Math.Clamp(raw.BeggarCampCapacity, 1, 20);
        raw.MapSizeMultiplier = FiniteClamp(raw.MapSizeMultiplier, 1f, 5f, preset.MapSizeMultiplier);
        raw.TowerSpotMultiplier = FiniteClamp(raw.TowerSpotMultiplier, 1f, 4f, preset.TowerSpotMultiplier);
        raw.WallSpotMultiplier = FiniteClamp(raw.WallSpotMultiplier, 1f, 4f, preset.WallSpotMultiplier);
        raw.EnemyCountMultiplier = FiniteClamp(raw.EnemyCountMultiplier, 1f, 5f, preset.EnemyCountMultiplier);
        raw.EnemyTimelineSpeed = FiniteClamp(raw.EnemyTimelineSpeed, 1f, 5f, preset.EnemyTimelineSpeed);
        raw.GreedGrowBossStartDay = Math.Clamp(raw.GreedGrowBossStartDay, 1, 50);
        raw.GreedGrowBossMaxChancePercent = Math.Clamp(raw.GreedGrowBossMaxChancePercent, 1, 20);
        raw.GreedHurlerStartDay = Math.Clamp(raw.GreedHurlerStartDay, 1, 50);
        raw.StaffCooldownMultiplier = FiniteClamp(raw.StaffCooldownMultiplier, 0.2f, 1f, preset.StaffCooldownMultiplier);
        raw.FlailOfAnubisCooldownMultiplier = FiniteClamp(
            raw.FlailOfAnubisCooldownMultiplier, 0.2f, 1f, preset.FlailOfAnubisCooldownMultiplier);
        raw.OtherArtefactCooldownMultiplier = FiniteClamp(
            raw.OtherArtefactCooldownMultiplier, 0.2f, 1f, preset.OtherArtefactCooldownMultiplier);
        raw.ThorLightningStrikeCount = ArtefactBoostPolicy.SanitizeThorStrikes(raw.ThorLightningStrikeCount);
        raw.ArtemisBowArrowCount = ArtefactBoostPolicy.SanitizeArtemisArrows(raw.ArtemisBowArrowCount);
        raw.AutoRestockPikemenLeftTarget = Math.Clamp(raw.AutoRestockPikemenLeftTarget, 0, 200);
        raw.AutoRestockPikemenRightTarget = Math.Clamp(raw.AutoRestockPikemenRightTarget, 0, 200);
        raw.AutoRestockJavelinThrowersTarget = Math.Clamp(raw.AutoRestockJavelinThrowersTarget, 1, 200);
        raw.FlailOfAnubisWarriorCount = Math.Clamp(raw.FlailOfAnubisWarriorCount, 0, 16);
        raw.FlailOfAnubisGreeceSquadCount = Math.Clamp(raw.FlailOfAnubisGreeceSquadCount, 0, 4);
        raw.FlailOfAnubisNorseSquadCount = Math.Clamp(raw.FlailOfAnubisNorseSquadCount, 0, 4);
        raw.SteedCooldownMultiplier = FiniteClamp(raw.SteedCooldownMultiplier, 0.2f, 1f, preset.SteedCooldownMultiplier);
        raw.AutoRestockWorkersTarget = Math.Clamp(raw.AutoRestockWorkersTarget, 1, 200);
        raw.AutoRestockArchersTarget = Math.Clamp(raw.AutoRestockArchersTarget, 1, 200);
        raw.AutoRestockNinjasTarget = Math.Clamp(raw.AutoRestockNinjasTarget, 1, 200);
        raw.AutoRestockBerserkersTarget = Math.Clamp(raw.AutoRestockBerserkersTarget, 1, 200);
        raw.AutoRestockPeasantsTarget = Math.Clamp(raw.AutoRestockPeasantsTarget, 1, 200);
        raw.AutoRestockCitizenHallsTarget = Math.Clamp(raw.AutoRestockCitizenHallsTarget, 1, 6);
        raw.AutoRestockFarmersTarget = Math.Clamp(raw.AutoRestockFarmersTarget, 1, 200);
        raw.AutoRestockCatapultBarrelsTarget = Math.Clamp(raw.AutoRestockCatapultBarrelsTarget, 1, 200);
        raw.AutoRestockFireTowerAmmoTarget = Math.Clamp(raw.AutoRestockFireTowerAmmoTarget, 0, 12);
        raw.AutoRestockMusketeersTarget = Math.Clamp(raw.AutoRestockMusketeersTarget, 1, 200);
        raw.AutoRestockPapyrusScrollsTarget = Math.Clamp(raw.AutoRestockPapyrusScrollsTarget, 1, 4);
        raw.AutoRestockForgeSwordsTarget = Math.Clamp(raw.AutoRestockForgeSwordsTarget, 1, 4);
        raw.AutoRestockNinjasLeftTarget = Math.Clamp(raw.AutoRestockNinjasLeftTarget, 0, 200);
        raw.AutoRestockNinjasRightTarget = Math.Clamp(raw.AutoRestockNinjasRightTarget, 0, 200);
        raw.AutoRestockBerserkersLeftTarget = Math.Clamp(raw.AutoRestockBerserkersLeftTarget, 0, 200);
        raw.AutoRestockBerserkersRightTarget = Math.Clamp(raw.AutoRestockBerserkersRightTarget, 0, 200);
        raw.AutoRestockCatapultBarrelsLeftTarget = Math.Clamp(raw.AutoRestockCatapultBarrelsLeftTarget, 0, 200);
        raw.AutoRestockCatapultBarrelsRightTarget = Math.Clamp(raw.AutoRestockCatapultBarrelsRightTarget, 0, 200);
        raw.AutoRestockFireTowerAmmoLeftTarget = Math.Clamp(raw.AutoRestockFireTowerAmmoLeftTarget, 0, 12);
        raw.AutoRestockFireTowerAmmoRightTarget = Math.Clamp(raw.AutoRestockFireTowerAmmoRightTarget, 0, 12);

        if (biomeIndex != WorldConfigProfiles.GreeceBiomeIndex)
        {
#if KTC_GAME_248 || KTC_GAME_250
            if (biomeIndex != WorldConfigProfiles.EgyptBiomeIndex)
#endif
                raw.CrossWorldMountsEnabled = false;
            raw.StaffCooldownMultiplier = 1f;
            raw.HermesHeadwearEnabled = false;
            raw.AutoRestockFireTowerAmmoEnabled = false;
        }
        if (biomeIndex != WorldConfigProfiles.EgyptBiomeIndex)
        {
            raw.FlailOfAnubisCooldownMultiplier = 1f;
            raw.AutoRestockPapyrusScrollsEnabled = false;
            raw.AutoRestockJavelinThrowersEnabled = false;
            raw.EgyptFleetBoatsEnabled = false;
            raw.EgyptBannerBoostEnabled = false;
        }
        if (biomeIndex != WorldConfigProfiles.EgyptBiomeIndex && biomeIndex != WorldConfigProfiles.GreeceBiomeIndex)
        {
            raw.FlailOfAnubisWarriorCount = preset.FlailOfAnubisWarriorCount;
            raw.FlailOfAnubisGreeceSquadCount = preset.FlailOfAnubisGreeceSquadCount;
            raw.FlailOfAnubisNorseSquadCount = preset.FlailOfAnubisNorseSquadCount;
        }
        return raw;
    }

    private static float FiniteClamp(float value, float min, float max, float fallback)
        => float.IsNaN(value) || float.IsInfinity(value) ? fallback : Math.Clamp(value, min, max);
}

internal sealed class WorldConfigProfileStore
{
    private const int Version = 1;
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    private static readonly PropertyInfo[] SnapshotProperties = typeof(WorldConfigSnapshot).GetProperties();
    private readonly string _path;
    private readonly Dictionary<string, WorldConfigSnapshot> _profiles;
    private bool _mainIsValid;

    internal WorldConfigProfileStore(string path)
    {
        _path = Path.GetFullPath(path);
        _mainIsValid = TryRead(_path, out var profiles);
        if (!_mainIsValid && !TryRead(_path + ".bak", out profiles))
            profiles = new Dictionary<string, WorldConfigSnapshot>(StringComparer.Ordinal);
        _profiles = profiles;
    }

    internal bool TryGet(int biomeIndex, out WorldConfigSnapshot snapshot)
        => _profiles.TryGetValue(WorldConfigProfiles.BiomeKey(biomeIndex), out snapshot);

    internal WorldConfigSnapshot GetOrCreate(int biomeIndex, out bool created)
    {
        string key = WorldConfigProfiles.BiomeKey(biomeIndex);
        created = !_profiles.TryGetValue(key, out var snapshot);
        if (created)
            _profiles.Add(key, snapshot = WorldConfigPresets.CreateDefaultForBiome(biomeIndex));
        return snapshot;
    }

    internal bool Update(int biomeIndex, WorldConfigSnapshot snapshot)
    {
        string key = WorldConfigProfiles.BiomeKey(biomeIndex);
        var clean = WorldConfigPresets.SanitizeForBiome(snapshot, biomeIndex);
        if (_profiles.TryGetValue(key, out var previous) && previous.Equals(clean))
            return false;
        _profiles[key] = clean;
        return true;
    }

    internal bool Save()
    {
        string tempPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new { version = Version, profiles = _profiles }, WriteOptions);
                stream.Flush(flushToDisk: true);
            }

            // A known-bad main file must never displace the last good backup.
            if (_mainIsValid && HasValidHeader(_path))
                File.Replace(tempPath, _path, _path + ".bak", ignoreMetadataErrors: true);
            else
            {
#if NETSTANDARD2_1
                // .NET Standard has no overwrite overload of File.Move.
                if (File.Exists(_path)) File.Replace(tempPath, _path, null, ignoreMetadataErrors: true);
                else File.Move(tempPath, _path);
#else
                File.Move(tempPath, _path, overwrite: true);
#endif
            }

            _mainIsValid = true;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            try { File.Delete(tempPath); }
            catch (Exception) { /* Cleanup failure must not escape into the game. */ }
        }
    }

    private static bool TryRead(string path, out Dictionary<string, WorldConfigSnapshot> profiles)
    {
        profiles = null;
        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            if (!TryGetProfiles(document.RootElement, out var values))
                return false;

            var loaded = new Dictionary<string, WorldConfigSnapshot>(StringComparer.Ordinal);
            foreach (var profile in values.EnumerateObject())
            {
                if (profile.Value.ValueKind != JsonValueKind.Object ||
                    !WorldConfigProfiles.TryGetBiomeIndex(profile.Name, out int biomeIndex))
                    continue;
                loaded[profile.Name] = ReadSnapshot(profile.Value, biomeIndex);
            }
            profiles = loaded;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool HasValidHeader(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            return TryGetProfiles(document.RootElement, out _);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryGetProfiles(JsonElement root, out JsonElement profiles)
    {
        profiles = default;
        return root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("version", out var version) &&
            version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int number) && number == Version &&
            root.TryGetProperty("profiles", out profiles) && profiles.ValueKind == JsonValueKind.Object;
    }

    private static WorldConfigSnapshot ReadSnapshot(JsonElement json, int biomeIndex)
    {
        // Overlay onto a boxed value copy only during load. Unknown or invalid members leave the preset intact.
        object snapshot = WorldConfigPresets.CreateDefaultForBiome(biomeIndex);
        foreach (var property in SnapshotProperties)
        {
            if (!json.TryGetProperty(property.Name, out var value))
            {
                // Only absent keys inherit the old value. A side explicitly set to 0 is off.
                string name = property.Name;
                string sideSuffix = name.EndsWith("LeftTarget", StringComparison.Ordinal) ? "LeftTarget"
                    : name.EndsWith("RightTarget", StringComparison.Ordinal) ? "RightTarget" : null;
                if (sideSuffix == null || !json.TryGetProperty(name[..^sideSuffix.Length] + "Target", out value))
                    continue;
            }
            if (property.PropertyType == typeof(bool) && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                property.SetValue(snapshot, value.GetBoolean());
            else if (property.PropertyType == typeof(int) && value.ValueKind == JsonValueKind.Number &&
                     value.TryGetInt32(out int integer))
                property.SetValue(snapshot, integer);
            else if (property.PropertyType == typeof(float) && value.ValueKind == JsonValueKind.Number &&
                     value.TryGetSingle(out float real))
                property.SetValue(snapshot, real);
        }
        return WorldConfigPresets.SanitizeForBiome((WorldConfigSnapshot)snapshot, biomeIndex);
    }
}

internal static partial class WorldConfigProfiles
{
    internal const int NoActiveBiome = -1;
    internal const int ClassicBiomeIndex = 0;
    internal const int ShogunBiomeIndex = 1;
    internal const int DeadlandsBiomeIndex = 2;
    internal const int NorselandsBiomeIndex = 3;
    internal const int K80sBiomeIndex = 4;
    internal const int GreeceBiomeIndex = 5;
    internal const int EgyptBiomeIndex = 6;

    private static readonly string[] Keys = { "classic", "shogun", "deadlands", "norselands", "k80s", "greece", "egypt" };
    private static readonly string[] Names = { "经典", "幕府", "死地", "北欧", "八十年代", "希腊", "埃及" };

    internal static string BiomeKey(int biomeIndex)
        => biomeIndex < 0 ? string.Empty
            : biomeIndex < Keys.Length ? Keys[biomeIndex] : "biome_" + biomeIndex.ToString(CultureInfo.InvariantCulture);

    internal static bool TryGetBiomeIndex(string key, out int biomeIndex)
    {
        biomeIndex = Array.IndexOf(Keys, key);
        if (biomeIndex >= 0) return true;
        return key.StartsWith("biome_", StringComparison.Ordinal) &&
            int.TryParse(key.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out biomeIndex) &&
            biomeIndex >= Keys.Length && key == BiomeKey(biomeIndex);
    }

    internal static string BiomeDisplayName(int biomeIndex)
        => biomeIndex < 0 ? "未进入世界"
            : biomeIndex < Names.Length ? Names[biomeIndex] : "世界 #" + biomeIndex.ToString(CultureInfo.InvariantCulture);

    internal static string FormatPanelSubtitle(int activeBiome)
        => activeBiome < 0 ? "当前世界配置：未进入世界（全局默认）"
            : "当前世界配置：" + BiomeDisplayName(activeBiome) + "（独立记忆）";

    internal static bool IsGreeceOnlyBlockedForBiome(int activeBiome)
        => activeBiome >= 0 && activeBiome != GreeceBiomeIndex;

    internal static bool IsEgyptOnlyBlockedForBiome(int activeBiome)
        => activeBiome >= 0 && activeBiome != EgyptBiomeIndex;

    internal static bool IsEgyptOrGreeceOnlyBlockedForBiome(int activeBiome)
        => activeBiome >= 0 && activeBiome != EgyptBiomeIndex && activeBiome != GreeceBiomeIndex;

    internal static int ResolveActiveBiome(bool inWorldContext, int rawBiomeIndex)
        => inWorldContext && rawBiomeIndex >= 0 ? rawBiomeIndex : NoActiveBiome;
}

#if BIE || ANDROID
internal static partial class WorldConfigProfiles
{
#if BIE
    private static ConfigFile _config;
#endif
    private static WorldConfigProfileStore _store;
    private static int _activeBiome = NoActiveBiome;
#if BIE
    private static bool _applyingProfile, _globalAutoSave, _saveFailureLogged, _syncFailureLogged;
#else
    private static bool _applyingProfile, _saveFailureLogged, _syncFailureLogged, _androidSaveFailureLogged;
    private static bool _initialized;
    private static WorldConfigSnapshot _lastWorldSnapshot;
#endif
    private static bool _inGameplayLoad, _mainSceneCached, _mainSceneActive;
    private static int _mainSceneCheckedFrame;
    private static (IntPtr Managers, IntPtr World, IntPtr Game, int SceneHandle) _mainSceneSource;
    private static WorldConfigSnapshot _globalDefaults;
    private static bool _hostOverrideActive, _onlineClientProfileActive;
    private static CoopSyncPayload _preOverrideLocal;
    private static CoopSyncPayload _activeHostOverride;

    internal static bool HasHostOverride => _hostOverrideActive;
    internal static int HostOverrideBiome { get; private set; } = NoActiveBiome;
    private static int EffectiveBiome => _hostOverrideActive ? HostOverrideBiome : _activeBiome;

    internal static string PanelSubtitleText { get; private set; } = FormatPanelSubtitle(NoActiveBiome);
    internal static bool IsGreeceOnlyBlocked => IsGreeceOnlyBlockedForBiome(EffectiveBiome);
    internal static bool IsEgyptOnlyBlocked => IsEgyptOnlyBlockedForBiome(EffectiveBiome);
    internal static bool IsEgyptOrGreeceOnlyBlocked => IsEgyptOrGreeceOnlyBlockedForBiome(EffectiveBiome);
    internal static bool IsGreeceActive => EffectiveBiome == GreeceBiomeIndex;

    internal static bool TryCaptureHostSyncState(out CoopSyncPayload payload)
    {
        payload = default;
        if (_activeBiome < 0 || _onlineClientProfileActive || _hostOverrideActive || _applyingProfile) return false;
        payload = CaptureSyncState();
        return true;
    }

    private static CoopSyncPayload CaptureSyncState() => new()
    {
        BiomeIndex = _activeBiome,
        Snapshot = Capture(),
        NonNorseWorkerSpeedEnabled = ModConfig.NonNorseWorkerSpeedEnabled.Value,
        NorsePeasantSpeedEnabled = ModConfig.NorsePeasantSpeedEnabled.Value,
#if BIE
        BottomlessPurseEnabled = ModConfig.BottomlessPurseEnabled.Value,
#endif
    };

    private static bool IsOnlineClient()
    {
        try { return (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) || ProgramDirector.IsClient; }
        catch (Exception) { return false; }
    }

    private static void CaptureLocalProfile()
    {
        _preOverrideLocal = CaptureSyncState();
#if BIE
        if (_activeBiome == NoActiveBiome) _globalAutoSave = _config.SaveOnConfigSet;
        _config.SaveOnConfigSet = false;
#endif
    }

    internal static void ApplyHostOverride(CoopSyncPayload payload)
    {
        if (!_hostOverrideActive && !_onlineClientProfileActive)
        {
            CaptureLocalProfile();
            _onlineClientProfileActive = IsOnlineClient();
        }
        _hostOverrideActive = true;
        PreserveLocalHud(ref payload.Snapshot);
        _activeHostOverride = payload;
        HostOverrideBiome = payload.BiomeIndex;
        Apply(payload.Snapshot, syncedGlobals: payload);
        PanelSubtitleText = "当前世界配置：" + BiomeDisplayName(payload.BiomeIndex) + "（主机同步 · 只读）";
    }

    internal static void ClearHostOverride()
    {
        if (_hostOverrideActive)
            RestoreLocalProfile(keepOnlineProfile: _onlineClientProfileActive && (IsOnlineClient() || IsInWorldContext(fromGameplayLoad: false)));
    }

    private static void RestoreLocalProfile(bool keepOnlineProfile = false)
    {
        PreserveLocalHud(ref _preOverrideLocal.Snapshot);
        Apply(_preOverrideLocal.Snapshot, syncedGlobals: _preOverrideLocal);
        _activeBiome = _preOverrideLocal.BiomeIndex;
#if BIE
        _config.SaveOnConfigSet = !keepOnlineProfile && _activeBiome == NoActiveBiome && _globalAutoSave;
#else
        _lastWorldSnapshot = _preOverrideLocal.Snapshot;
#endif
        PanelSubtitleText = FormatPanelSubtitle(_activeBiome);
        _hostOverrideActive = false;
        _onlineClientProfileActive = keepOnlineProfile;
        HostOverrideBiome = NoActiveBiome;
        if (!keepOnlineProfile) _preOverrideLocal = default;
        _activeHostOverride = default;
    }

    private static void PreserveLocalHud(ref WorldConfigSnapshot snapshot)
    {
        snapshot.ShowCalendarHud = ModConfig.ShowCalendarHud.Value;
        snapshot.ShowPopulationHud = ModConfig.ShowPopulationHud.Value;
        snapshot.IslandMapEnabled = ModConfig.IslandMapEnabled.Value;
    }

#if BIE
    internal static void Initialize(ConfigFile config)
    {
        try
        {
            _store = new WorldConfigProfileStore(Path.Combine(BepInEx.Paths.ConfigPath,
                "KingdomEnhancedMod", "world-profiles.v1.json"));
            _config = config;
            config.SettingChanged += OnConfigSettingChanged;
            config.SettingChanged += OnGlobalSettingChanged;
        }
        catch (Exception ex)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[WorldProfiles] Initialization failed: " + ex.Message);
        }
    }
#endif
#if ANDROID
    internal static void Initialize()
    {
        try
        {
            _store = new WorldConfigProfileStore(Path.Combine(ModDataPaths.ConfigPath,
                "KingdomEnhancedMod", "world-profiles.v1.json"));
            _initialized = true;
            ModConfig.SaveInterceptor = TryHandleAndroidSave;
            ModConfig.DeviceSaveInterceptor = SaveAndroidDeviceSettings;
        }
        catch (Exception ex)
        {
            _initialized = false;
            ModConfig.SaveInterceptor = null;
            ModConfig.DeviceSaveInterceptor = null;
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[WorldProfiles] Initialization failed: " + ex.Message);
        }
    }

    internal static void OnDeinitialize()
    {
        CoopRpcTransport.ResetSession();
        PatchWorld_GreedGrowBoss.ClearAll();
#if BIE || ANDROID
        PatchWorld_GreedHurler.ClearAll();
        PatchWorld_TradingPostCaravan.ClearAll();
        PatchWorld_MetroOutpost.ClearAll();
        PatchWorld_CitizenSettlement.ClearAll();
        PatchRoles_ForeignMercenaries.ClearAll();
        PatchWorld_TeleporterNetwork.ClearAll();
#endif
        ClearHostOverride();
        if (_onlineClientProfileActive) RestoreLocalProfile();
        ModConfig.SaveInterceptor = null;
        ModConfig.DeviceSaveInterceptor = null;
        try
        {
            if (_activeBiome >= 0) Apply(_globalDefaults, notifySideEffects: true);
        }
        finally
        {
            _activeBiome = NoActiveBiome;
            _inGameplayLoad = false;
            _mainSceneCached = false;
            _initialized = false;
            PanelSubtitleText = FormatPanelSubtitle(NoActiveBiome);
        }
    }
#endif

    internal static void OnPrepareUnload()
    {
        CoopRpcTransport.ResetSession();
        PatchWorld_GreedGrowBoss.ClearAll();
#if BIE || ANDROID
        PatchWorld_GreedHurler.ClearAll();
        PatchWorld_TradingPostCaravan.ClearAll();
        PatchWorld_MetroOutpost.ClearAll();
        PatchWorld_CitizenSettlement.ClearAll();
        PatchRoles_ForeignMercenaries.ClearAll();
        PatchWorld_TeleporterNetwork.ClearAll();
        try { CrossWorldMountDependencies.OnPrepareUnload(); } catch { }
        try { CrossWorldArtefactsRuntime.OnPrepareUnload(); } catch { }
        try { PatchEconomy_BankAssistants.OnPrepareUnload(); } catch { }
        try { PatchRoles_Castle.OnPrepareUnload(); } catch { }
#if KTC_GAME_248 || KTC_GAME_250
        try { PatchRoles_EgyptDemolisherHermit.OnPrepareUnload(); } catch { }
        try { PatchWorld_EgyptFleetBoats.OnPrepareUnload(); } catch { }
#endif
#endif
        bool keepOnline = _onlineClientProfileActive && IsOnlineClient();
        if (_hostOverrideActive || (_onlineClientProfileActive && !keepOnline))
            RestoreLocalProfile(keepOnline);
        _inGameplayLoad = false;
        _mainSceneCached = false;
    }

    internal static void SyncNow(bool fromGameplayLoad = false)
    {
#if ANDROID
        if (!_initialized) return;
#endif
        // A profile failure must never abort the native loading operation.
        try
        {
            if (fromGameplayLoad) _inGameplayLoad = true;
            _mainSceneCached = false;
            Tick(fromGameplayLoad);
        }
        catch (Exception ex)
        {
            if (_syncFailureLogged) return;
            _syncFailureLogged = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[WorldProfiles] Sync failed: " + ex.Message);
        }
    }

    private static bool IsInWorldContext(bool fromGameplayLoad)
    {
        bool mainScene = IsMainSceneActiveCached(fromGameplayLoad);
        if (mainScene)
        {
            _inGameplayLoad = false;
            return true;
        }
        return fromGameplayLoad || _inGameplayLoad;
    }

    private static bool IsMainSceneActiveCached(bool fromGameplayLoad)
    {
#if IL2CPP
#if BIE && IL2CPP && !ANDROID
        bool captured = !fromGameplayLoad && FrameWorldContext.Frame >= 0;
        var managers = captured ? FrameWorldContext.Managers : Il2CppFastRead.ManagersInst();
        bool managersLive = Il2CppFastRead.IsLive(managers);
        if (!managersLive && !fromGameplayLoad) _inGameplayLoad = false;
        var world = captured ? FrameWorldContext.World : (managersLive ? managers.world : null);
        var game = captured ? FrameWorldContext.Game : (managersLive ? managers.game : null);
        int frame = captured ? FrameWorldContext.FrameCount : Il2CppFastRead.FrameCount();
#else
        var managers = Il2CppFastRead.ManagersInst();
        bool managersLive = Il2CppFastRead.IsLive(managers);
        if (!managersLive && !fromGameplayLoad) _inGameplayLoad = false;
        var world = managersLive ? managers.world : null;
        var game = managersLive ? managers.game : null;
        int frame = Il2CppFastRead.FrameCount();
#endif
        IntPtr managersPtr = managersLive ? managers.Pointer : IntPtr.Zero;
        IntPtr worldPtr = Il2CppFastRead.IsLive(world) ? world.Pointer : IntPtr.Zero;
        IntPtr gamePtr = Il2CppFastRead.IsLive(game) ? game.Pointer : IntPtr.Zero;
        int sceneHandle = managersLive ? Il2CppFastRead.ComponentSceneHandle(managers) : 0;
        var source = (managersPtr, worldPtr, gamePtr, sceneHandle);
        if (_mainSceneCached && _mainSceneSource == source
            && (_mainSceneActive || (frame > 0 && unchecked((uint)(frame - _mainSceneCheckedFrame)) < 10u)))
            return _mainSceneActive;
#if BIE && !ANDROID
        _mainSceneActive = captured ? FrameWorldContext.IsMainSceneActive : Il2CppFastRead.IsMainSceneActive();
#else
        _mainSceneActive = ProgramDirector.IsMainSceneActive();
#endif
        _mainSceneSource = source;
        _mainSceneCheckedFrame = frame;
        _mainSceneCached = true;
        return _mainSceneActive;
#else
        if (Managers.Inst == null && !fromGameplayLoad) _inGameplayLoad = false;
        return ProgramDirector.IsMainSceneActive();
#endif
    }

    internal static Action EgyptKnightSquiresTick = null;

    internal static void Tick()
    {
        Tick(fromGameplayLoad: false);
        CoopConfigSync.Tick();
        CrossWorldMountDependencies.Tick();
#if BIE || ANDROID
        ExtensionIslandNetwork.Tick();
#endif
        PatchWorld_GreedGrowBoss.Tick();
#if BIE || ANDROID
        PatchWorld_GreedHurler.Tick();
        PatchWorld_CitizenSettlement.Tick();
        PatchRoles_ForeignMercenaries.Tick();
        PatchWorld_TeleporterNetwork.Tick();
        PatchWorld_TradingPostCaravan.Tick();
        PatchWorld_MetroOutpost.Tick();
#endif
        EgyptKnightSquiresTick?.Invoke();
        CoopRpcTransport.Tick();
    }

    private static void Tick(bool fromGameplayLoad)
    {
#if ANDROID
        if (!_initialized || _applyingProfile) return;
#else
        if (_config == null || _applyingProfile) return;
#endif
        bool onlineClient = IsOnlineClient();
        if (_onlineClientProfileActive && !onlineClient)
        {
            if (IsInWorldContext(fromGameplayLoad))
            {
                if (_hostOverrideActive || _activeBiome != _preOverrideLocal.BiomeIndex)
                    RestoreLocalProfile(keepOnlineProfile: true);
                return;
            }
            RestoreLocalProfile();
        }
        if (_hostOverrideActive) return;
        if (onlineClient && !_onlineClientProfileActive)
        {
            CaptureLocalProfile();
            _onlineClientProfileActive = true;
        }

        bool inWorld = IsInWorldContext(fromGameplayLoad);
        int rawBiome = NoActiveBiome;
        if (inWorld)
        {
#if BIE && IL2CPP && !ANDROID
            rawBiome = fromGameplayLoad ? Il2CppFastRead.BiomeIndex() : FrameWorldContext.Biome;
#elif IL2CPP
            rawBiome = Il2CppFastRead.BiomeIndex();
#else
            var holder = BiomeHolder.Inst;
            rawBiome = holder != null ? holder.BiomeIndex : NoActiveBiome;
#endif
        }
        int biome = ResolveActiveBiome(inWorld, rawBiome);
        if (biome == _activeBiome) return;
        if (biome < 0)
        {
            if (_activeBiome == NoActiveBiome) return;
#if ANDROID
            Apply(_globalDefaults, notifySideEffects: true);
#else
            Apply(_globalDefaults);
            _config.SaveOnConfigSet = !onlineClient && _globalAutoSave;
#endif
            _activeBiome = NoActiveBiome;
            PanelSubtitleText = FormatPanelSubtitle(NoActiveBiome);
            CoopConfigSync.NotifyHostConfigChanged();
            return;
        }

        bool enteringWorld = _activeBiome == NoActiveBiome;
        if (enteringWorld)
        {
            _globalDefaults = onlineClient ? _preOverrideLocal.Snapshot : Capture();
#if BIE
            if (!onlineClient) _globalAutoSave = _config.SaveOnConfigSet;
#endif
        }

        WorldConfigSnapshot snapshot;
        if (onlineClient)
        {
            if (!_store.TryGet(biome, out snapshot)) snapshot = WorldConfigPresets.CreateDefaultForBiome(biome);
        }
        else
        {
            snapshot = _store.GetOrCreate(biome, out bool created);
            if (created) SaveStore();
        }
#if ANDROID
        // The Android session switch and removed legacy InfiniteMoney flag are never controlled by JSON.
        snapshot.Enabled = true;
        snapshot.InfiniteMoney = false;
        Apply(snapshot, notifySideEffects: true);
        _lastWorldSnapshot = snapshot;
#else
        Apply(snapshot);
        // BepInEx saves all live entries before it raises SettingChanged. While a
        // profile owns those entries, writes go to JSON instead of the global cfg.
        if (enteringWorld) _config.SaveOnConfigSet = false;
#endif
        _activeBiome = biome;
        PanelSubtitleText = FormatPanelSubtitle(biome);
        CoopConfigSync.NotifyHostConfigChanged();
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo($"[WorldProfiles] Active: {BiomeKey(biome)}");
    }

#if BIE
    private static void OnConfigSettingChanged(object sender, SettingChangedEventArgs e)
    {
        if (_applyingProfile || IsGlobalSetting(e.ChangedSetting)) return;
        if (_hostOverrideActive)
        {
            if (IsLocalHudSetting(e.ChangedSetting))
            {
                PreserveLocalHud(ref _preOverrideLocal.Snapshot);
                PreserveLocalHud(ref _activeHostOverride.Snapshot);
            }
            else if (!IsLocalOnlySetting(e.ChangedSetting))
                ApplyHostOverride(_activeHostOverride);
            return;
        }
        if (_onlineClientProfileActive || IsOnlineClient()) return;
        if (!IsLocalOnlySetting(e.ChangedSetting)) CoopConfigSync.NotifyHostConfigChanged();
        if (_activeBiome < 0) return;

        var raw = Capture();
        var clean = WorldConfigPresets.SanitizeForBiome(raw, _activeBiome);
        if (!raw.Equals(clean)) Apply(clean);
        if (_store.Update(_activeBiome, clean)) SaveStore();
    }

    private static bool IsLocalHudSetting(ConfigEntryBase entry)
        => entry == ModConfig.ShowCalendarHud || entry == ModConfig.ShowPopulationHud || entry == ModConfig.IslandMapEnabled;

    private static bool IsLocalOnlySetting(ConfigEntryBase entry)
        => IsLocalHudSetting(entry) || entry == ModConfig.HeroArcherVisualDiagEnabled || IsLocalGlobalSetting(entry);

    private static bool IsSyncedGlobalSetting(ConfigEntryBase entry)
        => entry == ModConfig.NonNorseWorkerSpeedEnabled || entry == ModConfig.NorsePeasantSpeedEnabled
            || entry == ModConfig.BottomlessPurseEnabled;

    private static bool IsLocalGlobalSetting(ConfigEntryBase entry)
        => entry == ModConfig.WallSpotDiagnostics || entry == ModConfig.TowerLadderCleanup
            || entry == ModConfig.Physics2DMultithreadingEnabled || entry == ModConfig.FrameWatchDetailedProbe
            || entry == ModConfig.IslandMapDetailedView || entry == ModConfig.PanelMoonlitTheme;

    private static bool IsGlobalSetting(ConfigEntryBase entry)
        => IsLocalGlobalSetting(entry) || IsSyncedGlobalSetting(entry);

    private static void OnGlobalSettingChanged(object sender, SettingChangedEventArgs e)
    {
        if (_applyingProfile || !IsGlobalSetting(e.ChangedSetting)) return;
        bool synced = IsSyncedGlobalSetting(e.ChangedSetting);
        if (_hostOverrideActive)
        {
            if (synced) ApplyHostOverride(_activeHostOverride);
            return;
        }
        if (_onlineClientProfileActive || IsOnlineClient()) return;
        if (synced) CoopConfigSync.NotifyHostConfigChanged();
        if (_activeBiome < 0 || !_globalAutoSave) return;
        try
        {
            // Save global controls while the active world's settings belong to its profile.
            var global = new ConfigFile(_config.ConfigFilePath, false,
                BepInEx.MetadataHelper.GetMetadata(typeof(KingdomEnhancedPlugin)))
            {
                SaveOnConfigSet = false,
                GenerateSettingDescriptions = _config.GenerateSettingDescriptions
            };
            foreach (var entry in _config.Values)
            {
                switch (entry)
                {
                    case ConfigEntry<bool> toggle: BindGlobalEntry(global, toggle); break;
                    case ConfigEntry<int> integer: BindGlobalEntry(global, integer); break;
                    case ConfigEntry<float> real: BindGlobalEntry(global, real); break;
                }
            }
            global.Save();
        }
        catch (Exception ex)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[WorldProfiles] Could not save global settings: " + ex.Message);
        }
    }

    private static void BindGlobalEntry<T>(ConfigFile global, ConfigEntry<T> live)
    {
        var entry = global.Bind(live.Definition, (T)live.DefaultValue, live.Description);
        if (IsGlobalSetting(live)) entry.Value = live.Value;
    }
#endif
#if ANDROID
    private static void SaveAndroidDeviceSettings(MelonLoader.MelonPreferences_Category category)
    {
        try
        {
            if (_activeBiome < 0 && !_hostOverrideActive && !_onlineClientProfileActive)
            {
                category?.SaveToFile(false);
                return;
            }

            var current = CaptureSyncState();
            bool remoteProfile = _hostOverrideActive || _onlineClientProfileActive;
            var local = remoteProfile ? _preOverrideLocal : current;
            var global = local.BiomeIndex < 0 ? local.Snapshot : _globalDefaults;
            try
            {
                Apply(global, notifySideEffects: false, syncedGlobals: remoteProfile ? local : null);
                category?.SaveToFile(false);
            }
            finally
            {
                Apply(current.Snapshot, notifySideEffects: false, syncedGlobals: remoteProfile ? current : null);
            }
        }
        catch (Exception ex)
        {
            if (!_androidSaveFailureLogged)
            {
                _androidSaveFailureLogged = true;
                MelonLoader.MelonLogger.Warning("[WorldProfiles] Could not save Android device settings: " + ex.Message);
            }
        }
    }

    private static bool TryHandleAndroidSave(MelonLoader.MelonPreferences_Category category)
    {
        if (_hostOverrideActive)
        {
            if (!_applyingProfile)
            {
                PreserveLocalHud(ref _preOverrideLocal.Snapshot);
                ApplyHostOverride(_activeHostOverride);
            }
            return true;
        }
        if (_onlineClientProfileActive || IsOnlineClient()) return true;
        if (_applyingProfile || _activeBiome < 0) return false;
        CoopConfigSync.NotifyHostConfigChanged();

        try
        {
            var raw = Capture();
            var clean = WorldConfigPresets.SanitizeForBiome(raw, _activeBiome);
            if (!raw.Equals(clean)) Apply(clean, notifySideEffects: true);

            if (!raw.Equals(_lastWorldSnapshot))
            {
                _lastWorldSnapshot = clean;
                if (_store.Update(_activeBiome, clean)) SaveStore();
                return true;
            }

            // MelonPreferences writes the entire category. Swap in the global values for that write.
            try
            {
                Apply(_globalDefaults, notifySideEffects: false);
                category?.SaveToFile(false);
            }
            finally
            {
                Apply(clean, notifySideEffects: false);
            }
        }
        catch (Exception ex)
        {
            if (!_androidSaveFailureLogged)
            {
                _androidSaveFailureLogged = true;
                MelonLoader.MelonLogger.Warning("[WorldProfiles] Could not save Android settings: " + ex.Message);
            }
        }
        return true;
    }
#endif

    private static void SaveStore()
    {
        if (_store.Save())
            _saveFailureLogged = false;
        else if (!_saveFailureLogged)
        {
            _saveFailureLogged = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[WorldProfiles] Could not save world-profiles.v1.json.");
        }
    }

    private static WorldConfigSnapshot Capture() => new()
    {
#if ANDROID
        Enabled = true,
#else
        Enabled = ModConfig.Enabled.Value,
#endif
        InfiniteMoney = false,
        NativeGemChestBonus = ModConfig.NativeGemChestBonus.Value,
        InfiniteSteedStamina = ModConfig.InfiniteSteedStamina.Value,
        SpeedMultiplier = ModConfig.SpeedMultiplier.Value,
        FastBuild = ModConfig.FastBuild.Value,
        ShowCalendarHud = ModConfig.ShowCalendarHud.Value,
        IslandMapEnabled = ModConfig.IslandMapEnabled.Value,
        ShowPopulationHud = ModConfig.ShowPopulationHud.Value,
        HoldPurchaseEnabled = ModConfig.HoldPurchaseEnabled.Value,
        DenseThicketsEnabled = ModConfig.DenseThicketsEnabled.Value,
        FastForestRecedeEnabled = ModConfig.FastForestRecedeEnabled.Value,
        PetGuardEnabled = ModConfig.PetGuardEnabled.Value,
        ArcherScatterEnabled = ModConfig.ArcherScatterEnabled.Value,
        ArcherRateEnabled = ModConfig.ArcherRateEnabled.Value,
        ArcherImpactEnabled = ModConfig.ArcherImpactEnabled.Value,
        HeroArcherEnabled = ModConfig.HeroArcherEnabled.Value,
        CrossbowRecruitmentRatio = ModConfig.CrossbowRecruitmentRatio.Value,
        MusketeerEnabled = ModConfig.MusketeerEnabled.Value,
        CoinCourierEnabled = ModConfig.CoinCourierEnabled.Value,
        HeavyShieldEnabled = ModConfig.HeavyShieldEnabled.Value,
        CoinCourierRecruitPrice = ModConfig.CoinCourierRecruitPrice.Value,
        CoinCourierPurseCapacity = ModConfig.CoinCourierPurseCapacity.Value,
        CoinCourierMaxCoinsPerVisit = ModConfig.CoinCourierMaxCoinsPerVisit.Value,
        CoinCourierKnightCooldown = ModConfig.CoinCourierKnightCooldown.Value,
        ArcherVolleyCount = ModConfig.ArcherVolleyCount.Value,
        ArcherRateMultiplier = ModConfig.ArcherRateMultiplier.Value,
        HermesHeadwearEnabled = ModConfig.HermesHeadwearEnabled.Value,
        HermesHeadwearChancePercent = ModConfig.HermesHeadwearChancePercent.Value,
        BeggarSpawnIntervalSeconds = ModConfig.BeggarSpawnIntervalSeconds.Value,
        BeggarCampCapacity = ModConfig.BeggarCampCapacity.Value,
        MapSizeMultiplier = ModConfig.MapSizeMultiplier.Value,
        TowerSpotMultiplier = ModConfig.TowerSpotMultiplier.Value,
        WallSpotMultiplier = ModConfig.WallSpotMultiplier.Value,
        CrossWorldMountsEnabled = ModConfig.CrossWorldMountsEnabled.Value,
        FarmPastureEnabled = ModConfig.FarmPastureEnabled.Value,
        ForeignMercenariesEnabled = ModConfig.ForeignMercenariesEnabled.Value,
        CitizenSettlementEnabled = ModConfig.CitizenSettlementEnabled.Value,
        TradingPostCaravanEnabled = ModConfig.TradingPostCaravanEnabled.Value,
        MetroOutpostEnabled = ModConfig.MetroOutpostEnabled.Value,
        EnemyCountMultiplier = ModConfig.EnemyCountMultiplier.Value,
        EnemyTimelineSpeed = ModConfig.EnemyTimelineSpeed.Value,
        EnemyDoubleHealth = ModConfig.EnemyDoubleHealth.Value,
        GreedGrowBossEnabled = ModConfig.GreedGrowBossEnabled.Value,
        GreedGrowBossStartDay = ModConfig.GreedGrowBossStartDay.Value,
        GreedGrowBossMaxChancePercent = ModConfig.GreedGrowBossMaxChancePercent.Value,
        GreedHurlerEnabled = ModConfig.GreedHurlerEnabled.Value,
        GreedHurlerStartDay = ModConfig.GreedHurlerStartDay.Value,
        UnifiedBiomeEnemiesEnabled = ModConfig.UnifiedBiomeEnemiesEnabled.Value,
        StaffCooldownMultiplier = ModConfig.StaffCooldownMultiplier.Value,
        FlailOfAnubisCooldownMultiplier = ModConfig.FlailOfAnubisCooldownMultiplier.Value,
        CrossWorldArtefactsEnabled = ModConfig.CrossWorldArtefactsEnabled.Value,
        OtherArtefactCooldownMultiplier = ModConfig.OtherArtefactCooldownMultiplier.Value,
        ArtefactBoostEnabled = ModConfig.ArtefactBoostEnabled.Value,
        ThorLightningStrikeCount = ModConfig.ThorLightningStrikeCount.Value,
        ArtemisBowArrowCount = ModConfig.ArtemisBowArrowCount.Value,
        AutoRestockPikemenEnabled = ModConfig.AutoRestockPikemenEnabled.Value,
        AutoRestockPikemenLeftTarget = ModConfig.AutoRestockPikemenLeftTarget.Value,
        AutoRestockPikemenRightTarget = ModConfig.AutoRestockPikemenRightTarget.Value,
        AutoRestockJavelinThrowersEnabled = ModConfig.AutoRestockJavelinThrowersEnabled.Value,
        AutoRestockJavelinThrowersTarget = ModConfig.AutoRestockJavelinThrowersTarget.Value,
        FlailOfAnubisWarriorCount = ModConfig.FlailOfAnubisWarriorCount.Value,
        FlailOfAnubisGreeceSquadCount = ModConfig.FlailOfAnubisGreeceSquadCount.Value,
        FlailOfAnubisNorseSquadCount = ModConfig.FlailOfAnubisNorseSquadCount.Value,
        SteedCooldownMultiplier = ModConfig.SteedCooldownMultiplier.Value,
        AutoTaxCollectionEnabled = ModConfig.AutoTaxCollectionEnabled.Value,
        AutoRestockWorkersEnabled = ModConfig.AutoRestockWorkersEnabled.Value,
        AutoRestockArchersEnabled = ModConfig.AutoRestockArchersEnabled.Value,
        AutoRestockNinjasEnabled = ModConfig.AutoRestockNinjasEnabled.Value,
        AutoRestockBerserkersEnabled = ModConfig.AutoRestockBerserkersEnabled.Value,
        AutoRestockPeasantsEnabled = ModConfig.AutoRestockPeasantsEnabled.Value,
        AutoRestockCitizenHallsEnabled = ModConfig.AutoRestockCitizenHallsEnabled.Value,
        AutoRestockFarmersEnabled = ModConfig.AutoRestockFarmersEnabled.Value,
        AutoRestockCatapultBarrelsEnabled = ModConfig.AutoRestockCatapultBarrelsEnabled.Value,
        AutoRestockFireTowerAmmoEnabled = ModConfig.AutoRestockFireTowerAmmoEnabled.Value,
        AutoRestockMusketeersEnabled = ModConfig.AutoRestockMusketeersEnabled.Value,
        AutoRestockPapyrusScrollsEnabled = ModConfig.AutoRestockPapyrusScrollsEnabled.Value,
        EgyptFleetBoatsEnabled = ModConfig.EgyptFleetBoatsEnabled.Value,
        EgyptBannerBoostEnabled = ModConfig.EgyptBannerBoostEnabled.Value,
        AutoRestockForgeSwordsEnabled = ModConfig.AutoRestockForgeSwordsEnabled.Value,
        AutoRestockBerserkerTowersEnabled = ModConfig.AutoRestockBerserkerTowersEnabled.Value,
        AutoRestockKnightTowersEnabled = ModConfig.AutoRestockKnightTowersEnabled.Value,
        AutoRestockWorkersTarget = ModConfig.AutoRestockWorkersTarget.Value,
        AutoRestockArchersTarget = ModConfig.AutoRestockArchersTarget.Value,
        AutoRestockNinjasTarget = ModConfig.AutoRestockNinjasTarget.Value,
        AutoRestockBerserkersTarget = ModConfig.AutoRestockBerserkersTarget.Value,
        AutoRestockPeasantsTarget = ModConfig.AutoRestockPeasantsTarget.Value,
        AutoRestockCitizenHallsTarget = ModConfig.AutoRestockCitizenHallsTarget.Value,
        AutoRestockFarmersTarget = ModConfig.AutoRestockFarmersTarget.Value,
        AutoRestockCatapultBarrelsTarget = ModConfig.AutoRestockCatapultBarrelsTarget.Value,
        AutoRestockFireTowerAmmoTarget = ModConfig.AutoRestockFireTowerAmmoTarget.Value,
        AutoRestockMusketeersTarget = ModConfig.AutoRestockMusketeersTarget.Value,
        AutoRestockPapyrusScrollsTarget = ModConfig.AutoRestockPapyrusScrollsTarget.Value,
        AutoRestockForgeSwordsTarget = ModConfig.AutoRestockForgeSwordsTarget.Value,
        AutoRestockNinjasLeftTarget = ModConfig.AutoRestockNinjasLeftTarget.Value,
        AutoRestockNinjasRightTarget = ModConfig.AutoRestockNinjasRightTarget.Value,
        AutoRestockBerserkersLeftTarget = ModConfig.AutoRestockBerserkersLeftTarget.Value,
        AutoRestockBerserkersRightTarget = ModConfig.AutoRestockBerserkersRightTarget.Value,
        AutoRestockCatapultBarrelsLeftTarget = ModConfig.AutoRestockCatapultBarrelsLeftTarget.Value,
        AutoRestockCatapultBarrelsRightTarget = ModConfig.AutoRestockCatapultBarrelsRightTarget.Value,
        AutoRestockFireTowerAmmoLeftTarget = ModConfig.AutoRestockFireTowerAmmoLeftTarget.Value,
        AutoRestockFireTowerAmmoRightTarget = ModConfig.AutoRestockFireTowerAmmoRightTarget.Value,
        ZhugeKongmingEnabled = ModConfig.ZhugeKongmingEnabled.Value,
        TeleporterNetworkEnabled = ModConfig.TeleporterNetworkEnabled.Value,
    };

#if BIE
    private static void Apply(WorldConfigSnapshot profile, CoopSyncPayload? syncedGlobals = null)
    {
        bool saveOnConfigSet = _config.SaveOnConfigSet;
        _applyingProfile = true;
        try
        {
            _config.SaveOnConfigSet = false;
            ModConfig.Enabled.Value = profile.Enabled;
#else
    private static void Apply(WorldConfigSnapshot profile, bool notifySideEffects = true, CoopSyncPayload? syncedGlobals = null)
    {
        _applyingProfile = true;
        try
        {
#endif
            ModConfig.NativeGemChestBonus.Value = profile.NativeGemChestBonus;
            ModConfig.InfiniteSteedStamina.Value = profile.InfiniteSteedStamina;
            ModConfig.SpeedMultiplier.Value = profile.SpeedMultiplier;
            ModConfig.FastBuild.Value = profile.FastBuild;
            ModConfig.ShowCalendarHud.Value = profile.ShowCalendarHud;
            ModConfig.IslandMapEnabled.Value = profile.IslandMapEnabled;
            ModConfig.ShowPopulationHud.Value = profile.ShowPopulationHud;
            ModConfig.HoldPurchaseEnabled.Value = profile.HoldPurchaseEnabled;
            ModConfig.DenseThicketsEnabled.Value = profile.DenseThicketsEnabled;
            ModConfig.FastForestRecedeEnabled.Value = profile.FastForestRecedeEnabled;
            ModConfig.PetGuardEnabled.Value = profile.PetGuardEnabled;
            ModConfig.ArcherScatterEnabled.Value = profile.ArcherScatterEnabled;
            ModConfig.ArcherRateEnabled.Value = profile.ArcherRateEnabled;
            ModConfig.ArcherImpactEnabled.Value = profile.ArcherImpactEnabled;
            ModConfig.HeroArcherEnabled.Value = profile.HeroArcherEnabled;
            ModConfig.CrossbowRecruitmentRatio.Value = profile.CrossbowRecruitmentRatio;
            ModConfig.MusketeerEnabled.Value = profile.MusketeerEnabled;
            ModConfig.CoinCourierEnabled.Value = profile.CoinCourierEnabled;
            ModConfig.HeavyShieldEnabled.Value = profile.HeavyShieldEnabled;
            ModConfig.CoinCourierRecruitPrice.Value = profile.CoinCourierRecruitPrice;
            ModConfig.CoinCourierPurseCapacity.Value = profile.CoinCourierPurseCapacity;
            ModConfig.CoinCourierMaxCoinsPerVisit.Value = profile.CoinCourierMaxCoinsPerVisit;
            ModConfig.CoinCourierKnightCooldown.Value = profile.CoinCourierKnightCooldown;
            ModConfig.ArcherVolleyCount.Value = profile.ArcherVolleyCount;
            ModConfig.ArcherRateMultiplier.Value = profile.ArcherRateMultiplier;
            ModConfig.HermesHeadwearEnabled.Value = profile.HermesHeadwearEnabled;
            ModConfig.HermesHeadwearChancePercent.Value = profile.HermesHeadwearChancePercent;
            ModConfig.BeggarSpawnIntervalSeconds.Value = profile.BeggarSpawnIntervalSeconds;
            ModConfig.BeggarCampCapacity.Value = profile.BeggarCampCapacity;
            ModConfig.MapSizeMultiplier.Value = profile.MapSizeMultiplier;
            ModConfig.TowerSpotMultiplier.Value = profile.TowerSpotMultiplier;
            ModConfig.WallSpotMultiplier.Value = profile.WallSpotMultiplier;
            ModConfig.CrossWorldMountsEnabled.Value = profile.CrossWorldMountsEnabled;
            ModConfig.FarmPastureEnabled.Value = profile.FarmPastureEnabled;
            ModConfig.CitizenSettlementEnabled.Value = profile.CitizenSettlementEnabled;
            ModConfig.ForeignMercenariesEnabled.Value = profile.ForeignMercenariesEnabled;
            ModConfig.TradingPostCaravanEnabled.Value = profile.TradingPostCaravanEnabled;
            ModConfig.MetroOutpostEnabled.Value = profile.MetroOutpostEnabled;
            ModConfig.EnemyCountMultiplier.Value = profile.EnemyCountMultiplier;
            ModConfig.EnemyTimelineSpeed.Value = profile.EnemyTimelineSpeed;
            ModConfig.EnemyDoubleHealth.Value = profile.EnemyDoubleHealth;
            ModConfig.GreedGrowBossEnabled.Value = profile.GreedGrowBossEnabled;
            ModConfig.GreedGrowBossStartDay.Value = profile.GreedGrowBossStartDay;
            ModConfig.GreedGrowBossMaxChancePercent.Value = profile.GreedGrowBossMaxChancePercent;
            ModConfig.GreedHurlerEnabled.Value = profile.GreedHurlerEnabled;
            ModConfig.GreedHurlerStartDay.Value = profile.GreedHurlerStartDay;
            ModConfig.UnifiedBiomeEnemiesEnabled.Value = profile.UnifiedBiomeEnemiesEnabled;
            ModConfig.StaffCooldownMultiplier.Value = profile.StaffCooldownMultiplier;
            ModConfig.FlailOfAnubisCooldownMultiplier.Value = profile.FlailOfAnubisCooldownMultiplier;
            ModConfig.CrossWorldArtefactsEnabled.Value = profile.CrossWorldArtefactsEnabled;
            ModConfig.OtherArtefactCooldownMultiplier.Value = profile.OtherArtefactCooldownMultiplier;
            ModConfig.ArtefactBoostEnabled.Value = profile.ArtefactBoostEnabled;
            ModConfig.ThorLightningStrikeCount.Value = profile.ThorLightningStrikeCount;
            ModConfig.ArtemisBowArrowCount.Value = profile.ArtemisBowArrowCount;
            ModConfig.AutoRestockPikemenEnabled.Value = profile.AutoRestockPikemenEnabled;
            ModConfig.AutoRestockPikemenLeftTarget.Value = profile.AutoRestockPikemenLeftTarget;
            ModConfig.AutoRestockPikemenRightTarget.Value = profile.AutoRestockPikemenRightTarget;
            ModConfig.AutoRestockJavelinThrowersEnabled.Value = profile.AutoRestockJavelinThrowersEnabled;
            ModConfig.AutoRestockJavelinThrowersTarget.Value = profile.AutoRestockJavelinThrowersTarget;
            ModConfig.FlailOfAnubisWarriorCount.Value = profile.FlailOfAnubisWarriorCount;
            ModConfig.FlailOfAnubisGreeceSquadCount.Value = profile.FlailOfAnubisGreeceSquadCount;
            ModConfig.FlailOfAnubisNorseSquadCount.Value = profile.FlailOfAnubisNorseSquadCount;
            ModConfig.SteedCooldownMultiplier.Value = profile.SteedCooldownMultiplier;
            ModConfig.AutoTaxCollectionEnabled.Value = profile.AutoTaxCollectionEnabled;
            ModConfig.AutoRestockWorkersEnabled.Value = profile.AutoRestockWorkersEnabled;
            ModConfig.AutoRestockArchersEnabled.Value = profile.AutoRestockArchersEnabled;
            ModConfig.AutoRestockNinjasEnabled.Value = profile.AutoRestockNinjasEnabled;
            ModConfig.AutoRestockBerserkersEnabled.Value = profile.AutoRestockBerserkersEnabled;
            ModConfig.AutoRestockPeasantsEnabled.Value = profile.AutoRestockPeasantsEnabled;
            ModConfig.AutoRestockCitizenHallsEnabled.Value = profile.AutoRestockCitizenHallsEnabled;
            ModConfig.AutoRestockFarmersEnabled.Value = profile.AutoRestockFarmersEnabled;
            ModConfig.AutoRestockCatapultBarrelsEnabled.Value = profile.AutoRestockCatapultBarrelsEnabled;
            ModConfig.AutoRestockFireTowerAmmoEnabled.Value = profile.AutoRestockFireTowerAmmoEnabled;
            ModConfig.AutoRestockMusketeersEnabled.Value = profile.AutoRestockMusketeersEnabled;
            ModConfig.AutoRestockPapyrusScrollsEnabled.Value = profile.AutoRestockPapyrusScrollsEnabled;
            ModConfig.EgyptFleetBoatsEnabled.Value = profile.EgyptFleetBoatsEnabled;
            ModConfig.EgyptBannerBoostEnabled.Value = profile.EgyptBannerBoostEnabled;
            ModConfig.AutoRestockForgeSwordsEnabled.Value = profile.AutoRestockForgeSwordsEnabled;
            ModConfig.AutoRestockBerserkerTowersEnabled.Value = profile.AutoRestockBerserkerTowersEnabled;
            ModConfig.AutoRestockKnightTowersEnabled.Value = profile.AutoRestockKnightTowersEnabled;
            ModConfig.AutoRestockWorkersTarget.Value = profile.AutoRestockWorkersTarget;
            ModConfig.AutoRestockArchersTarget.Value = profile.AutoRestockArchersTarget;
            ModConfig.AutoRestockNinjasTarget.Value = profile.AutoRestockNinjasTarget;
            ModConfig.AutoRestockBerserkersTarget.Value = profile.AutoRestockBerserkersTarget;
            ModConfig.AutoRestockPeasantsTarget.Value = profile.AutoRestockPeasantsTarget;
            ModConfig.AutoRestockCitizenHallsTarget.Value = profile.AutoRestockCitizenHallsTarget;
            ModConfig.AutoRestockFarmersTarget.Value = profile.AutoRestockFarmersTarget;
            ModConfig.AutoRestockCatapultBarrelsTarget.Value = profile.AutoRestockCatapultBarrelsTarget;
            ModConfig.AutoRestockFireTowerAmmoTarget.Value = profile.AutoRestockFireTowerAmmoTarget;
            ModConfig.AutoRestockMusketeersTarget.Value = profile.AutoRestockMusketeersTarget;
            ModConfig.AutoRestockPapyrusScrollsTarget.Value = profile.AutoRestockPapyrusScrollsTarget;
            ModConfig.AutoRestockForgeSwordsTarget.Value = profile.AutoRestockForgeSwordsTarget;
            ModConfig.AutoRestockNinjasLeftTarget.Value = profile.AutoRestockNinjasLeftTarget;
            ModConfig.AutoRestockNinjasRightTarget.Value = profile.AutoRestockNinjasRightTarget;
            ModConfig.AutoRestockBerserkersLeftTarget.Value = profile.AutoRestockBerserkersLeftTarget;
            ModConfig.AutoRestockBerserkersRightTarget.Value = profile.AutoRestockBerserkersRightTarget;
            ModConfig.AutoRestockCatapultBarrelsLeftTarget.Value = profile.AutoRestockCatapultBarrelsLeftTarget;
            ModConfig.AutoRestockCatapultBarrelsRightTarget.Value = profile.AutoRestockCatapultBarrelsRightTarget;
            ModConfig.AutoRestockFireTowerAmmoLeftTarget.Value = profile.AutoRestockFireTowerAmmoLeftTarget;
            ModConfig.AutoRestockFireTowerAmmoRightTarget.Value = profile.AutoRestockFireTowerAmmoRightTarget;
            ModConfig.ZhugeKongmingEnabled.Value = profile.ZhugeKongmingEnabled;
            ModConfig.TeleporterNetworkEnabled.Value = profile.TeleporterNetworkEnabled;
            if (syncedGlobals is CoopSyncPayload globals)
            {
                ModConfig.NonNorseWorkerSpeedEnabled.Value = globals.NonNorseWorkerSpeedEnabled;
                ModConfig.NorsePeasantSpeedEnabled.Value = globals.NorsePeasantSpeedEnabled;
#if BIE
                ModConfig.BottomlessPurseEnabled.Value = globals.BottomlessPurseEnabled;
#else
                if (notifySideEffects)
                {
                    PatchRoles_WorkerSpeedCombat.RefreshAllWorkerSpeeds();
                    PatchRoles_WorkerSpeedCombat.RefreshAllPeasantSpeeds();
                }
#endif
            }
            try { Wallet.InfiniteMoney = false; }
            catch (Exception) { /* Wallet may not be ready during early world loading. */ }
#if ANDROID
            if (notifySideEffects) ModConfig.NotifyProfileApplied();
#endif
        }
        finally
        {
#if BIE
            _config.SaveOnConfigSet = saveOnConfigSet;
#endif
            _applyingProfile = false;
        }
    }
}

[HarmonyPatch(typeof(PoolManager), nameof(PoolManager.Init))]
internal static class WorldConfigProfiles_PoolManager_Init_Patch
{
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void Prefix() => WorldConfigProfiles.SyncNow(fromGameplayLoad: false);
}

[HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.ApplyToScene))]
internal static class WorldConfigProfiles_CampaignSaveData_ApplyToScene_Patch
{
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void Prefix() => WorldConfigProfiles.SyncNow(fromGameplayLoad: true);
}

[HarmonyPatch(typeof(Level), "GenerateInternal")]
internal static class WorldConfigProfiles_Level_GenerateInternal_Patch
{
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void Prefix() => WorldConfigProfiles.SyncNow(fromGameplayLoad: true);
}

[HarmonyPatch(typeof(Managers), nameof(Managers.OnLevelLoaded))]
internal static class WorldConfigProfiles_Managers_OnLevelLoaded_Patch
{
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void Prefix() => WorldConfigProfiles.SyncNow(fromGameplayLoad: true);
}

[HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
internal static class WorldConfigProfiles_Managers_PrepareUnload_Patch
{
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void Prefix() => WorldConfigProfiles.OnPrepareUnload();
}
#endif
