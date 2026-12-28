using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;

namespace BepInEx
{
    internal static class Paths { internal static string ConfigPath { get; set; } }
    internal static class MetadataHelper { internal static object GetMetadata(Type plugin) => null; }
}

namespace BepInEx.Configuration
{
    internal class ConfigEntryBase
    {
        internal string Definition { get; init; }
        internal object DefaultValue { get; init; }
        internal object Description => null;
        internal object BoxedValue { get; set; }
    }

    internal sealed class ConfigEntry<T> : ConfigEntryBase
    {
        internal ConfigFile File { get; init; }
        internal T Value
        {
            get => (T)BoxedValue;
            set
            {
                if (EqualityComparer<T>.Default.Equals(Value, value)) return;
                BoxedValue = value;
                File.Changed(this);
            }
        }
    }

    internal sealed class SettingChangedEventArgs : EventArgs
    {
        internal SettingChangedEventArgs(ConfigEntryBase entry) => ChangedSetting = entry;
        internal ConfigEntryBase ChangedSetting { get; }
    }

    internal sealed class ConfigFile
    {
        private readonly List<ConfigEntryBase> _entries = new();
        internal static int Saves { get; private set; }
        internal string ConfigFilePath { get; }
        internal bool SaveOnConfigSet { get; set; } = true;
        internal bool GenerateSettingDescriptions { get; set; }
        internal IEnumerable<ConfigEntryBase> Values => _entries;
        internal event EventHandler<SettingChangedEventArgs> SettingChanged;

        internal ConfigFile(string path, bool saveOnInit = false, object metadata = null)
        {
            ConfigFilePath = path;
            if (saveOnInit) Save();
        }

        internal ConfigEntry<T> Bind<T>(string definition, T value, object description = null)
        {
            var entry = new ConfigEntry<T> { Definition = definition, DefaultValue = value, BoxedValue = value, File = this };
            _entries.Add(entry);
            return entry;
        }

        internal void Changed(ConfigEntryBase entry)
        {
            // BepInEx auto-save precedes SettingChanged.
            if (SaveOnConfigSet) Save();
            SettingChanged?.Invoke(this, new SettingChangedEventArgs(entry));
        }

        internal void Save()
        {
            Saves++;
            File.WriteAllLines(ConfigFilePath, _entries.Select(entry => entry.Definition + "=" + entry.BoxedValue));
        }
    }
}

namespace KingdomEnhancedMod
{
    internal static class PatchWorld_GreedGrowBoss
    {
        internal static void Tick() { }
        internal static void ClearAll() { }
    }

    internal static class PatchWorld_GreedHurler
    {
        internal static void Tick() { }
        internal static void ClearAll() { }
    }

    internal static class PatchRoles_ForeignMercenaries
    {
        internal static void Tick() { }
        internal static void ClearAll() { }
    }

    internal static class PatchWorld_MetroOutpost
    {
        internal static void Tick() { }
        internal static void ClearAll() { }
    }

    internal static class PatchWorld_TradingPostCaravan
    {
        internal static void ClearAll() { }
        internal static void Tick() { }
    }

    internal static class PatchWorld_CitizenSettlement
    {
        internal static void Tick() { }
        internal static void ClearAll() { }
    }

    internal static class PatchWorld_TeleporterNetwork
    {
        internal static void Tick() { }
        internal static void ClearAll() { }
    }

    internal static class CrossWorldArtefactsRuntime { internal static void OnPrepareUnload() { } }
    internal static class PatchEconomy_BankAssistants { internal static void OnPrepareUnload() { } }
    internal static class PatchRoles_Castle { internal static void OnPrepareUnload() { } }
    internal static class PatchRoles_EgyptDemolisherHermit { internal static void OnPrepareUnload() { } }
    internal static class PatchWorld_EgyptFleetBoats { internal static void OnPrepareUnload() { } }

    internal static class CrossWorldMountDependencies
    {
        internal static void OnPrepareUnload() { }
        internal static void Tick() { }
    }

    internal static class ExtensionIslandNetwork
    {
        internal static void Tick() { }
    }

    internal sealed class KingdomEnhancedPlugin
    {
        internal static KingdomEnhancedPlugin Instance { get; } = new();
        internal MockLog LogSource { get; } = new();
    }

    internal sealed class MockLog
    {
        internal void LogWarning(string message) { }
        internal void LogInfo(string message) { }
    }

    internal static class ModConfig
    {
        internal const int DefaultNativeGemChestBonus = 4;
        internal const int MaxNativeGemChestBonus = 10;
        internal const int DefaultBeggarSpawnIntervalSeconds = 120;
        internal const int DefaultBeggarCampCapacity = 4;

        internal static void Bind(ConfigFile config)
        {
            var defaults = WorldConfigPresets.CreateDefaultForBiome(WorldConfigProfiles.ClassicBiomeIndex);
            foreach (var field in typeof(ModConfig).GetFields(BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (field.IsLiteral) continue;
                var value = typeof(WorldConfigSnapshot).GetProperty(field.Name)?.GetValue(defaults);
                var type = field.FieldType.GenericTypeArguments[0];
                if (type == typeof(bool)) field.SetValue(null, config.Bind(field.Name, value is true));
                else if (type == typeof(int)) field.SetValue(null, config.Bind(field.Name, (int)value));
                else field.SetValue(null, config.Bind(field.Name, (float)value));
            }
        }
        internal static ConfigEntry<bool> Enabled = null;
        internal static ConfigEntry<int> NativeGemChestBonus = null;
        internal static ConfigEntry<bool> InfiniteSteedStamina = null;
        internal static ConfigEntry<float> SpeedMultiplier = null;
        internal static ConfigEntry<bool> FastBuild = null;
        internal static ConfigEntry<bool> ShowCalendarHud = null;
        internal static ConfigEntry<bool> IslandMapEnabled = null;
        internal static ConfigEntry<bool> ShowPopulationHud = null;
        internal static ConfigEntry<bool> HoldPurchaseEnabled = null;
        internal static ConfigEntry<bool> DenseThicketsEnabled = null;
        internal static ConfigEntry<bool> FastForestRecedeEnabled = null;
        internal static ConfigEntry<bool> PetGuardEnabled = null;
        internal static ConfigEntry<bool> ArcherScatterEnabled = null;
        internal static ConfigEntry<bool> ArcherRateEnabled = null;
        internal static ConfigEntry<bool> ArcherImpactEnabled = null;
        internal static ConfigEntry<bool> HeroArcherEnabled = null;
        internal static ConfigEntry<float> CrossbowRecruitmentRatio = null;
        internal static ConfigEntry<bool> MusketeerEnabled = null;
        internal static ConfigEntry<bool> CoinCourierEnabled = null;
        internal static ConfigEntry<bool> HeavyShieldEnabled = null;
        internal static ConfigEntry<int> CoinCourierRecruitPrice = null;
        internal static ConfigEntry<int> CoinCourierPurseCapacity = null;
        internal static ConfigEntry<int> CoinCourierMaxCoinsPerVisit = null;
        internal static ConfigEntry<float> CoinCourierKnightCooldown = null;
        internal static ConfigEntry<int> ArcherVolleyCount = null;
        internal static ConfigEntry<float> ArcherRateMultiplier = null;
        internal static ConfigEntry<bool> HermesHeadwearEnabled = null;
        internal static ConfigEntry<int> HermesHeadwearChancePercent = null;
        internal static ConfigEntry<int> BeggarSpawnIntervalSeconds = null;
        internal static ConfigEntry<int> BeggarCampCapacity = null;
        internal static ConfigEntry<float> MapSizeMultiplier = null;
        internal static ConfigEntry<float> TowerSpotMultiplier = null;
        internal static ConfigEntry<float> WallSpotMultiplier = null;
        internal static ConfigEntry<bool> CrossWorldMountsEnabled = null;
        internal static ConfigEntry<bool> FarmPastureEnabled = null;
        internal static ConfigEntry<bool> CitizenSettlementEnabled = null;
        internal static ConfigEntry<bool> ForeignMercenariesEnabled = null;
        internal static ConfigEntry<bool> TradingPostCaravanEnabled = null;
        internal static ConfigEntry<bool> MetroOutpostEnabled = null;
        internal static ConfigEntry<float> EnemyCountMultiplier = null;
        internal static ConfigEntry<float> EnemyTimelineSpeed = null;
        internal static ConfigEntry<bool> EnemyDoubleHealth = null;
        internal static ConfigEntry<bool> GreedGrowBossEnabled = null;
        internal static ConfigEntry<int> GreedGrowBossStartDay = null;
        internal static ConfigEntry<int> GreedGrowBossMaxChancePercent = null;
        internal static ConfigEntry<bool> GreedHurlerEnabled = null;
        internal static ConfigEntry<int> GreedHurlerStartDay = null;
        internal static ConfigEntry<bool> UnifiedBiomeEnemiesEnabled = null;
        internal static ConfigEntry<float> StaffCooldownMultiplier = null;
        internal static ConfigEntry<float> FlailOfAnubisCooldownMultiplier = null;
        internal static ConfigEntry<bool> CrossWorldArtefactsEnabled = null;
        internal static ConfigEntry<float> OtherArtefactCooldownMultiplier = null;
        internal static ConfigEntry<bool> ArtefactBoostEnabled = null;
        internal static ConfigEntry<int> ThorLightningStrikeCount = null;
        internal static ConfigEntry<int> ArtemisBowArrowCount = null;
        internal static ConfigEntry<bool> AutoRestockPikemenEnabled = null;
        internal static ConfigEntry<int> AutoRestockPikemenLeftTarget = null;
        internal static ConfigEntry<int> AutoRestockPikemenRightTarget = null;
        internal static ConfigEntry<bool> AutoRestockJavelinThrowersEnabled = null;
        internal static ConfigEntry<int> AutoRestockJavelinThrowersTarget = null;
        internal static ConfigEntry<int> FlailOfAnubisWarriorCount = null;
        internal static ConfigEntry<int> FlailOfAnubisGreeceSquadCount = null;
        internal static ConfigEntry<int> FlailOfAnubisNorseSquadCount = null;
        internal static ConfigEntry<float> SteedCooldownMultiplier = null;
        internal static ConfigEntry<bool> AutoTaxCollectionEnabled = null;
        internal static ConfigEntry<bool> AutoRestockWorkersEnabled = null;
        internal static ConfigEntry<bool> AutoRestockArchersEnabled = null;
        internal static ConfigEntry<bool> AutoRestockNinjasEnabled = null;
        internal static ConfigEntry<bool> AutoRestockBerserkersEnabled = null;
        internal static ConfigEntry<bool> AutoRestockPeasantsEnabled = null;
        internal static ConfigEntry<bool> AutoRestockCitizenHallsEnabled = null;
        internal static ConfigEntry<bool> AutoRestockFarmersEnabled = null;
        internal static ConfigEntry<bool> AutoRestockCatapultBarrelsEnabled = null;
        internal static ConfigEntry<bool> AutoRestockFireTowerAmmoEnabled = null;
        internal static ConfigEntry<bool> AutoRestockMusketeersEnabled = null;
        internal static ConfigEntry<bool> AutoRestockPapyrusScrollsEnabled = null;
        internal static ConfigEntry<bool> EgyptFleetBoatsEnabled = null;
        internal static ConfigEntry<bool> EgyptBannerBoostEnabled = null;
        internal static ConfigEntry<bool> AutoRestockForgeSwordsEnabled = null;
        internal static ConfigEntry<bool> AutoRestockBerserkerTowersEnabled = null;
        internal static ConfigEntry<bool> AutoRestockKnightTowersEnabled = null;
        internal static ConfigEntry<int> AutoRestockWorkersTarget = null;
        internal static ConfigEntry<int> AutoRestockArchersTarget = null;
        internal static ConfigEntry<int> AutoRestockNinjasTarget = null;
        internal static ConfigEntry<int> AutoRestockBerserkersTarget = null;
        internal static ConfigEntry<int> AutoRestockPeasantsTarget = null;
        internal static ConfigEntry<int> AutoRestockCitizenHallsTarget = null;
        internal static ConfigEntry<int> AutoRestockFarmersTarget = null;
        internal static ConfigEntry<int> AutoRestockCatapultBarrelsTarget = null;
        internal static ConfigEntry<int> AutoRestockFireTowerAmmoTarget = null;
        internal static ConfigEntry<int> AutoRestockMusketeersTarget = null;
        internal static ConfigEntry<int> AutoRestockPapyrusScrollsTarget = null;
        internal static ConfigEntry<int> AutoRestockForgeSwordsTarget = null;
        internal static ConfigEntry<int> AutoRestockNinjasLeftTarget = null;
        internal static ConfigEntry<int> AutoRestockNinjasRightTarget = null;
        internal static ConfigEntry<int> AutoRestockBerserkersLeftTarget = null;
        internal static ConfigEntry<int> AutoRestockBerserkersRightTarget = null;
        internal static ConfigEntry<int> AutoRestockCatapultBarrelsLeftTarget = null;
        internal static ConfigEntry<int> AutoRestockCatapultBarrelsRightTarget = null;
        internal static ConfigEntry<int> AutoRestockFireTowerAmmoLeftTarget = null;
        internal static ConfigEntry<int> AutoRestockFireTowerAmmoRightTarget = null;
        internal static ConfigEntry<bool> ZhugeKongmingEnabled = null;
        internal static ConfigEntry<bool> TeleporterNetworkEnabled = null;
        internal static ConfigEntry<bool> NonNorseWorkerSpeedEnabled = null;
        internal static ConfigEntry<bool> NorsePeasantSpeedEnabled = null;
        internal static ConfigEntry<bool> BottomlessPurseEnabled = null;
        internal static ConfigEntry<bool> WallSpotDiagnostics = null;
        internal static ConfigEntry<bool> TowerLadderCleanup = null;
        internal static ConfigEntry<bool> Physics2DMultithreadingEnabled = null;
        internal static ConfigEntry<bool> FrameWatchDetailedProbe = null;
        internal static ConfigEntry<bool> HeroArcherVisualDiagEnabled = null;
        internal static ConfigEntry<bool> IslandMapDetailedView = null;
        internal static ConfigEntry<bool> PanelMoonlitTheme = null;
    }
}
