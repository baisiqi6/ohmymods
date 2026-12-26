using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using KingdomEnhancedMod;

internal static class CfgMigrationTests
{
    internal static void Run()
    {
        // The fixture supplies what BepInEx already deserialized from an older
        // cfg. It intentionally leaves out-of-range values intact to exercise
        // ModConfig's fallback independently of BepInEx's AcceptableValueRange.
        var oldCfg = new Dictionary<(string, string), object>
        {
            [("AutoRestock", "NinjasTarget")] = 42,
            [("AutoRestock", "NinjasLeftTarget")] = 0,
            [("AutoRestock", "BerserkersTarget")] = 321,
            [("AutoRestock", "CatapultBarrelsTarget")] = -19,
            [("AutoRestock", "FireTowerAmmoTarget")] = 8,
            [("AutoRestock", "FireTowerAmmoRightTarget")] = 15,
            [("AutoRestock", "PapyrusScrollsTarget")] = 10,
            [("AutoRestock", "ForgeSwordsTarget")] = 10
        };
        var first = new ConfigFile(oldCfg);
        ModConfig.Init(first);
        Equal(0, ModConfig.AutoRestockNinjasLeftTarget.Value, "preexisting zero survives initial migration");
        Equal(42, ModConfig.AutoRestockNinjasRightTarget.Value, "untouched target inherits legacy");
        Equal(200, ModConfig.AutoRestockBerserkersLeftTarget.Value, "out-of-range legacy value capped");
        Equal(0, ModConfig.AutoRestockCatapultBarrelsRightTarget.Value, "negative legacy value floored");
        Equal(8, ModConfig.AutoRestockFireTowerAmmoLeftTarget.Value, "missing wing inherits legacy");
        Equal(8, ModConfig.AutoRestockFireTowerAmmoRightTarget.Value, "old default inherits legacy");
        Equal(4, ModConfig.AutoRestockPapyrusScrollsTarget.Value, "old scroll target capped");
        Equal(4, ModConfig.AutoRestockForgeSwordsTarget.Value, "old sword target capped");
        Equal(1, first.SaveCalls, "migration and clamp saved together");
        Equal(true, ModConfig.SidedTargetsMigrated.Value, "migration marked complete");
        Equal(true, oldCfg[("AutoRestock", "SidedTargetsMigrated")], "marker was saved");

        ModConfig.AutoRestockNinjasRightTarget.Value = 0;
        ModConfig.AutoRestockFireTowerAmmoLeftTarget.Value = 15;
        var rebound = new ConfigFile(oldCfg);
        ModConfig.Init(rebound);
        Equal(0, ModConfig.AutoRestockNinjasRightTarget.Value, "user zero survives a cold rebind");
        Equal(12, ModConfig.AutoRestockFireTowerAmmoLeftTarget.Value, "saved marker prevents inheriting legacy again");
        Equal(1, rebound.SaveCalls, "old explicit 15 clamped and saved once");
        ModConfig.MigrateSidedRestockTargets(rebound);
        Equal(1, rebound.SaveCalls, "no extra save for clean values");

        foreach (bool autosave in new[] { true, false })
        {
            var values = new Dictionary<(string, string), object>
            {
                [("AutoRestock", "SidedTargetsMigrated")] = false,
                [("AutoRestock", "FireTowerAmmoTarget")] = 200,
                [("AutoRestock", "FireTowerAmmoRightTarget")] = 0,
                [("AutoRestock", "PapyrusScrollsTarget")] = 0,
                [("AutoRestock", "ForgeSwordsTarget")] = 200
            };
            var config = new ConfigFile(values) { SaveOnConfigSet = autosave };
            ModConfig.Init(config);
            Equal(12, ModConfig.AutoRestockFireTowerAmmoTarget.Value, "legacy fire target capped");
            Equal(12, ModConfig.AutoRestockFireTowerAmmoLeftTarget.Value, "missing wing inherits capped legacy");
            Equal(0, ModConfig.AutoRestockFireTowerAmmoRightTarget.Value, "explicit zero survives");
            Equal(1, ModConfig.AutoRestockPapyrusScrollsTarget.Value, "scroll target floored");
            Equal(4, ModConfig.AutoRestockForgeSwordsTarget.Value, "sword target capped");
            Equal(autosave, config.SaveOnConfigSet, "autosave restored");
            Equal(autosave ? 1 : 0, config.SaveCalls, "one combined save when enabled");
        }
    }

    internal static void SpeedMultiplierMigration()
    {
        var key = ("Player", "SpeedMultiplier");
        // BepInEx supplies a Single for both the legacy token 4 and the fractional token 1.5.
        foreach (var (raw, expected, saves) in new[]
        {
            (4f, 4f, 0), (1.5f, 1.5f, 0), (2.3f, 2.5f, 1), (99f, 5f, 1), (0f, 1f, 1),
            (float.NaN, 2f, 1), (float.PositiveInfinity, 2f, 1), (float.NegativeInfinity, 2f, 1)
        })
        {
            foreach (bool autoSave in new[] { true, false })
            {
                var persisted = new Dictionary<(string, string), object>
                {
                    [key] = raw,
                    [("AutoRestock", "SidedTargetsMigrated")] = true
                };
                var config = new ConfigFile(persisted) { SaveOnConfigSet = autoSave };
                ModConfig.Init(config);
                Equal(expected, ModConfig.SpeedMultiplier.Value, $"bound multiplier for {raw}");
                Equal(autoSave, config.SaveOnConfigSet, $"autosave restored for {raw}");
                Equal(autoSave ? saves : 0, config.SaveCalls, $"save count for {raw}");
                Equal(autoSave ? expected : raw, (float)persisted[key], $"persisted multiplier for {raw}");
            }
        }
    }

    internal static void LegacyInfiniteMoneyMigration()
    {
        var config = new ConfigFile(new Dictionary<(string, string), object>
        {
            [("Economy", "InfiniteMoney")] = true
        });
        Wallet.InfiniteMoney = true;
        ModConfig.Init(config);
        Equal(false, Wallet.InfiniteMoney, "PC clears the legacy wallet flag");
        Equal(false, ModConfig.BottomlessPurseEnabled.Value, "bottomless purse defaults off");

        var directory = Directory.CreateTempSubdirectory("legacy-world-profiles-");
        try
        {
            string path = Path.Combine(directory.FullName, "world-profiles.v1.json");
            File.WriteAllText(path, """{"version":1,"profiles":{"greece":{"InfiniteMoney":true}}}""");
            var store = new WorldConfigProfileStore(path);
            var profile = store.GetOrCreate(5, out bool created);
            Equal(false, created, "legacy profile loads from disk");
            Equal(true, profile.InfiniteMoney, "legacy JSON flag is still deserialized");
            Equal(false, Wallet.InfiniteMoney, "reading the profile leaves the PC wallet flag off");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void Equal<T>(T expected, T actual, string detail)
    {
        if (!Equals(expected, actual)) throw new Exception($"{detail}: wanted {expected}, got {actual}");
    }
}

// Thin non-game fixture. Bind and Save preserve pre-parsed values without
// implementing a second INI parser or any production migration rules.
namespace BepInEx.Configuration
{
    public sealed class ConfigFile
    {
        private readonly Dictionary<(string, string), object> _persisted;
        private readonly Dictionary<(string, string), Func<object>> _entries = new();
        internal bool SaveOnConfigSet { get; set; } = true;
        internal int SaveCalls { get; private set; }
        internal ConfigFile(Dictionary<(string, string), object> persisted) => _persisted = persisted;
        internal ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string description)
            => Bind(section, key, defaultValue, new ConfigDescription(description));
        internal ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, ConfigDescription description)
        {
            var id = (section, key);
            var entry = new ConfigEntry<T>(_persisted.TryGetValue(id, out var saved) ? (T)saved : defaultValue);
            _entries.Add(id, () => entry.Value);
            entry.SettingChanged += (_, _) => { if (SaveOnConfigSet) Save(); };
            return entry;
        }
        internal void Save()
        {
            SaveCalls++;
            foreach (var entry in _entries) _persisted[entry.Key] = entry.Value();
        }
    }

    public sealed class ConfigEntry<T>
    {
        private T _value;
        internal ConfigEntry(T value) => _value = value;
        public T Value { get => _value; set { _value = value; SettingChanged?.Invoke(this, EventArgs.Empty); } }
        public event EventHandler SettingChanged;
    }

    internal sealed class ConfigDescription { internal ConfigDescription(string text, object range = null) { } }
    internal sealed class AcceptableValueRange<T> { internal AcceptableValueRange(T min, T max) { } }
    internal sealed class AcceptableValueList<T> { internal AcceptableValueList(params T[] values) { } }
}

namespace KingdomEnhancedMod
{
    internal static class Wallet { internal static bool InfiniteMoney; }
    internal static class AnubisFlailPolicy
    {
        internal const int OriginalWarriorCount = 4, MinWarriorCount = 0, MaxWarriorCount = 16;
        internal const int DefaultGreeceSquadCount = 2, DefaultNorseSquadCount = 2, MinSquadCount = 0, MaxSquadCount = 4;
    }
    internal static class PatchDivine_HermesHeadwear { internal static void OnSettingsChanged() { } }
    internal static class PatchDivine_HermesStaff { internal static void OnStaffCooldownMultiplierChanged(object s, EventArgs e) { } }
    internal static class PatchDivine_AnubisFlail { internal static void OnSettingsChanged(object s, EventArgs e) { } }
    internal static class PatchDivine_ArtefactBoost { internal static void OnSettingsChanged(object s, EventArgs e) { } }
    internal static class PatchDivine_OtherArtefactCooldown { internal static void OnCooldownSettingsChanged(object s, EventArgs e) { } }
    internal static class PatchRide_SteedCooldown { internal static void OnMultiplierChanged(object s, EventArgs e) { } }
}
