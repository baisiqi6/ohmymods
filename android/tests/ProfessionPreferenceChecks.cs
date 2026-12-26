using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using MelonLoader;
using Config = KingdomEnhancedMod.ModConfig;

namespace OhMyMods.AndroidProbe.Tests;

// Loader-host contract tests: seeds enter the existing stub before the actual
// MobilePlayerConfig.Initialize runs once. No production initialization is copied.
internal static class ProfessionPreferenceChecks
{
    private const string Category = "OhMyMods.Android";
    private const string CourierSeedFlag = "--seed-coin-courier=";
    private const string SidedRestockSeedFlag = "--seed-sided-restock=";
    private static readonly string[] SidedRoles = { "Ninjas", "Berserkers", "CatapultBarrels", "FireTowerAmmo" };
    private const string HeadwearSeedFlag = "--seed-hermes-headwear=";
    private const string SpeedSeedFlag = "--check-speed-load=";
    private static bool switchesSeeded;
    private static bool legacy31Seeded;
    private static float? ratioSeed;
    private static int? volleySeed;
    private static float? rateSeed;
    private static (bool Enabled, int Price, int Capacity, int VisitMax, float Cooldown)? courierExpected;
    private static bool courierNonFinite;
    private static (bool Enabled, int Chance)? headwearExpected;
    internal static int NonFiniteSeeds => (rateSeed.HasValue && !float.IsFinite(rateSeed.Value) ? 1 : 0)
        + (courierNonFinite ? 1 : 0);
    internal static bool ExpectedCoinCourierEnabled => courierExpected?.Enabled ?? true;
    internal static string ExpectedHermesHeadwearReadySuffix => " hermesHeadwear=" + (headwearExpected?.Enabled ?? true)
        + " hermesHeadwearChance=" + (headwearExpected?.Chance ?? 30);

    private static readonly (string Name, int Chance, int ExpectedChance)[] HeadwearSeeds =
    {
        ("custom", 37, 37),
        ("low", -1, 0),
        ("high", 101, 100)
    };

    private static readonly (string Name, object Value, float Expected)[] SpeedSeeds =
    {
        ("legacy-int", 3, 3f),
        ("toml-long", 4L, 4f),
        ("toml-double", 2.5d, 2.5f),
        ("snap", 2.25f, 2.5f),
        ("below-minimum", -1f, 1f),
        ("above-maximum", 6f, 5f),
        ("nan", float.NaN, 1f),
        ("positive-infinity", float.PositiveInfinity, 1f),
        ("negative-infinity", float.NegativeInfinity, 1f)
    };

    // Each fixture gives both the on-disk seed and its independently specified load result.
    private static readonly (string Name, int Price, int Capacity, int VisitMax, float Cooldown,
        int ExpectedPrice, int ExpectedCapacity, int ExpectedVisitMax, float ExpectedCooldown)[] CourierSeeds =
    {
        ("custom", 9, 13, 7, 6.5f, 9, 13, 7, 6.5f),
        ("low", -10, -12, -4, -0.5f, 1, 1, 1, 0f),
        ("high", 21, 41, 13, 121f, 20, 40, 12, 120f),
        ("nan", 8, 12, 4, float.NaN, 8, 12, 4, 15f),
        ("positive-infinity", 8, 12, 4, float.PositiveInfinity, 8, 12, 4, 15f),
        ("negative-infinity", 8, 12, 4, float.NegativeInfinity, 8, 12, 4, 15f)
    };

    private static readonly string[] Switches =
    {
        "MusketeerEnabled", "HeavyShieldEnabled", "HeroArcherEnabled",
        "ArcherScatterEnabled", "ArcherRateEnabled", "ArcherImpactEnabled"
    };

    // Fixed compatibility contract of the old public cfg, not an Initialize clone.
    // Types/defaults are checked against the actual entries and generic field types.
    private static readonly (string Name, object Default)[] Legacy =
    {
        ("SpeedMultiplier", 1f), ("InfiniteSteedStamina", false), ("HoldPurchaseEnabled", false),
        ("PetGuardEnabled", false), ("CrownStealerSlowdownEnabled", false), ("KnightRecruitRangeEnabled", false),
        ("RoleScaleEnabled", false), ("WallEngineerEnabled", false), ("WorldLayoutEnabled", false),
        ("TowerSpotMultiplier", 1f), ("WallSpotMultiplier", 1f), ("TowerLadderCleanup", false),
        ("WallSpotDiagnostics", false), ("DivineParametersEnabled", false), ("CalendarEnabled", false),
        ("EnemyCountMultiplier", 1f), ("EnemyTimelineSpeed", 1f), ("SteedCooldownMultiplier", 1f),
        ("StaffCooldownMultiplier", 1f), ("FarmCatsEnabled", false),
        ("FastBuild", false), ("BoatCapacityEnabled", false), ("MapSizeMultiplier", 1f),
        ("FastForestRecedeEnabled", false), ("DeerPopulationEnabled", false), ("DenseThicketsEnabled", false),
        ("NightDepartureEnabled", false), ("PopulationEnabled", false),
        ("BeggarCampCapacity", 4), ("BeggarSpawnIntervalSeconds", 120)
    };

    private static float? giantificationSeed;

    internal static bool Seed(string argument)
    {
        const string giantificationFlag = "--seed-giantification=";
        if (argument.StartsWith(giantificationFlag, StringComparison.Ordinal))
        {
            giantificationSeed = float.Parse(argument.Substring(giantificationFlag.Length), CultureInfo.InvariantCulture);
            MelonPreferencesStub.Seed(Category, "GiantificationEnabled", false);
            MelonPreferencesStub.Seed(Category, "GiantificationScale", giantificationSeed.Value);
            return true;
        }
        if (argument.StartsWith(HeadwearSeedFlag, StringComparison.Ordinal))
        {
            var seed = HeadwearSeeds.Single(item => item.Name == argument.Substring(HeadwearSeedFlag.Length));
            MelonPreferencesStub.Seed(Category, "HermesHeadwearEnabled", false);
            MelonPreferencesStub.Seed(Category, "HermesHeadwearChancePercent", seed.Chance);
            headwearExpected = (false, seed.ExpectedChance);
            return true;
        }
        if (argument.StartsWith(CourierSeedFlag, StringComparison.Ordinal))
        {
            var seed = CourierSeeds.Single(item => item.Name == argument.Substring(CourierSeedFlag.Length));
            MelonPreferencesStub.Seed(Category, "CoinCourierEnabled", false);
            MelonPreferencesStub.Seed(Category, "CoinCourierRecruitPrice", seed.Price);
            MelonPreferencesStub.Seed(Category, "CoinCourierPurseCapacity", seed.Capacity);
            MelonPreferencesStub.Seed(Category, "CoinCourierMaxCoinsPerVisit", seed.VisitMax);
            MelonPreferencesStub.Seed(Category, "CoinCourierKnightCooldown", seed.Cooldown);
            courierExpected = (false, seed.ExpectedPrice, seed.ExpectedCapacity, seed.ExpectedVisitMax, seed.ExpectedCooldown);
            courierNonFinite = !float.IsFinite(seed.Cooldown);
            return true;
        }
        if (argument == "--seed-profession-switches")
        {
            switchesSeeded = true;
            foreach (string key in Switches) MelonPreferencesStub.Seed(Category, key, true);
            return true;
        }
        if (argument == "--seed-legacy31")
        {
            legacy31Seeded = true;
            foreach (var entry in Legacy) MelonPreferencesStub.Seed(Category, entry.Name, entry.Default);
            MelonPreferencesStub.Seed(Category, "InfiniteMoney", true);
            return true;
        }
        if (argument.StartsWith("--seed-crossbow-ratio=", StringComparison.Ordinal))
        {
            ratioSeed = float.Parse(argument.Substring("--seed-crossbow-ratio=".Length), CultureInfo.InvariantCulture);
            MelonPreferencesStub.Seed(Category, "CrossbowRecruitmentRatio", ratioSeed.Value);
            return true;
        }
        if (argument.StartsWith("--seed-archer-volley=", StringComparison.Ordinal))
        {
            volleySeed = int.Parse(argument.Substring("--seed-archer-volley=".Length), CultureInfo.InvariantCulture);
            MelonPreferencesStub.Seed(Category, "ArcherVolleyCount", volleySeed.Value);
            return true;
        }
        if (argument.StartsWith("--seed-archer-rate=", StringComparison.Ordinal))
        {
            rateSeed = float.Parse(argument.Substring("--seed-archer-rate=".Length), CultureInfo.InvariantCulture);
            MelonPreferencesStub.Seed(Category, "ArcherRateMultiplier", rateSeed.Value);
            return true;
        }
        return false;
    }

    internal static void AfterInitialize(bool oldCfg)
    {
        var fields = typeof(Config).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(field => field.FieldType.IsGenericType
                && field.FieldType.GetGenericTypeDefinition() == typeof(MelonPreferences_Entry<>))
            .ToDictionary(field => field.Name);
        Checks.Check(fields.Count == 118, "118 real loader entries, no persisted session Enabled");
        Checks.Check(MelonPreferencesStub.CreatedEntries.Count == 118
            && MelonPreferencesStub.CreatedEntries.Select(entry => entry.Split(' ')[0]).Distinct().Count() == 118,
            "Initialize creates each real entry exactly once in the existing category");
        Checks.Check(!fields.ContainsKey("InfiniteMoney")
            && !MelonPreferencesStub.CreatedEntries.Any(entry => entry.StartsWith(Category + "/InfiniteMoney ", StringComparison.Ordinal)),
            "ModConfig ignores the retired InfiniteMoney preference");
        Checks.Check(!MelonPreferencesStub.CreatedEntries.Any(entry => entry.StartsWith(Category + "/Enabled ", StringComparison.Ordinal)),
            "session master has no persisted preference");
        Checks.Check(fields.TryGetValue("CrossWorldArtefactsEnabled", out var crossWorldArtefacts)
            && crossWorldArtefacts.FieldType == typeof(MelonPreferences_Entry<bool>)
            && MelonPreferencesStub.CreatedEntries.Contains(Category + "/CrossWorldArtefactsEnabled default=True")
            && Config.CrossWorldArtefactsEnabled.Value, "cross-world artefacts default on for new and existing configs");
        Checks.Check(fields.TryGetValue("IslandMapEnabled", out var islandMap)
            && islandMap.FieldType == typeof(MelonPreferences_Entry<bool>)
            && MelonPreferencesStub.CreatedEntries.Contains(Category + "/IslandMapEnabled default=True")
            && Config.IslandMapEnabled.Value, "island map preference defaults on for new and existing configs");
        Checks.Check(Legacy.Length == 30 && Legacy.Select(entry => entry.Name).Distinct().Count() == 30,
            "compatibility fixture identifies the thirty retained keys from the original config");
        foreach (var entry in Legacy)
        {
            Checks.Check(fields.TryGetValue(entry.Name, out var field)
                && field.FieldType.GetGenericArguments()[0] == entry.Default.GetType(),
                "legacy key uses the expected loader entry type: " + entry.Name);
            Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/" + entry.Name + " default=" + entry.Default),
                "legacy key retains its declared default: " + entry.Name);
            if (legacy31Seeded)
            {
                object expected = entry.Default;
                if (oldCfg && entry.Name == "SpeedMultiplier") expected = 3f;
                if (oldCfg && (entry.Name == "InfiniteSteedStamina" || entry.Name == "HoldPurchaseEnabled"
                    || entry.Name == "CalendarEnabled")) expected = true;
                Checks.Check(Equals(Value(fields[entry.Name]), expected),
                    "full old31 cfg migrates without changing loaded value: " + entry.Name);
            }
        }
        foreach (string key in Switches)
        {
            Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/" + key + " default=False")
                && fields[key].FieldType.GetGenericArguments()[0] == typeof(bool),
                "profession/archer switch is a real default-OFF bool entry: " + key);
            Checks.Check(Equals(Value(fields[key]), switchesSeeded),
                "profession/archer choice loads the stored value or missing-key OFF: " + key);
        }
        Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/CrossbowRecruitmentRatio default=0.25")
            && fields["CrossbowRecruitmentRatio"].FieldType.GetGenericArguments()[0] == typeof(float),
            "crossbow ratio is a real float entry with PC default one quarter");
        float ratioExpected = .25f;
        if (ratioSeed == .5f) ratioExpected = .5f;
        if (ratioSeed == .75f) ratioExpected = .75f;
        if (ratioSeed == 1f) ratioExpected = 1f;
        float giantificationExpected = giantificationSeed is float seed && float.IsFinite(seed)
            ? MathF.Round(Math.Clamp(seed, 1.25f, 3.0f) * 20f) / 20f : 1.75f;
        Checks.Check(Config.GiantificationEnabled.Value == !giantificationSeed.HasValue
            && Config.GiantificationScale.Value == giantificationExpected,
            "giantification loads saved values and normalizes the scale, with enabled and 1.75x as defaults");
        Checks.Check(Config.CrossbowRecruitmentRatio.Value == ratioExpected,
            "actual config load accepts the four ratio choices and normalizes unsupported/nonfinite input to .25");
        Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/ArcherVolleyCount default=3")
            && fields["ArcherVolleyCount"].FieldType.GetGenericArguments()[0] == typeof(int),
            "volley is a real int entry default three");
        Checks.Check(Config.ArcherVolleyCount.Value == Math.Clamp(volleySeed ?? 3, 1, 3),
            "actual config load bounds volley count to one through three");
        float rateExpected = rateSeed ?? 1.5f;
        if (!float.IsFinite(rateExpected)) rateExpected = 1f;
        else rateExpected = Math.Clamp(rateExpected, 1f, 2f);
        Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/ArcherRateMultiplier default=1.5")
            && fields["ArcherRateMultiplier"].FieldType.GetGenericArguments()[0] == typeof(float),
            "rate multiplier is a real float entry default one and a half");
        Checks.Check(Config.ArcherRateMultiplier.Value == rateExpected,
            "actual config load bounds finite rate 1..2 and uses existing fallback one for NaN/Infinity");
        if (rateSeed.HasValue && !float.IsFinite(rateSeed.Value) && !courierNonFinite)
            Checks.Check(MelonLogger.LastWarning == "ANDROID_SETTINGS_WARNING entry=ArcherRateMultiplier non-finite value fallback=1",
                "nonfinite rate uses the existing named warning, not a new sanitizer");
        foreach (var (name, defaultValue) in new (string, object)[]
        {
            ("CoinCourierEnabled", true), ("CoinCourierRecruitPrice", 8), ("CoinCourierPurseCapacity", 12),
            ("CoinCourierMaxCoinsPerVisit", 4), ("CoinCourierKnightCooldown", 15f)
        })
            Checks.Check(fields.TryGetValue(name, out var entry)
                && entry.FieldType.GetGenericArguments()[0] == defaultValue.GetType()
                && MelonPreferencesStub.CreatedEntries.Contains(Category + "/" + name + " default=" + defaultValue),
                "coin courier declares the PC entry name, type and default: " + name);
        var courier = courierExpected ?? (Enabled: true, Price: 8, Capacity: 12, VisitMax: 4, Cooldown: 15f);
        Checks.Check(Config.CoinCourierEnabled.Value == courier.Enabled, "coin courier loads the saved switch or default ON");
        Checks.Check(Config.CoinCourierRecruitPrice.Value == courier.Price, "coin courier loads and bounds recruitment price");
        Checks.Check(Config.CoinCourierPurseCapacity.Value == courier.Capacity, "coin courier loads and bounds purse capacity");
        Checks.Check(Config.CoinCourierMaxCoinsPerVisit.Value == courier.VisitMax, "coin courier loads and bounds per-visit coins");
        Checks.Check(Config.CoinCourierKnightCooldown.Value == courier.Cooldown,
            "coin courier loads and bounds cooldown, preserving finite in-range fractions");
        if (courierNonFinite)
            Checks.Check(MelonLogger.LastWarning == "ANDROID_SETTINGS_WARNING entry=CoinCourierKnightCooldown non-finite value fallback=15",
                "nonfinite courier cooldown logs its own 15-second fallback");
        foreach (var (name, defaultValue) in new (string, object)[]
        {
            ("HermesHeadwearEnabled", true), ("HermesHeadwearChancePercent", 30)
        })
            Checks.Check(fields.TryGetValue(name, out var entry)
                && entry.FieldType.GetGenericArguments()[0] == defaultValue.GetType()
                && MelonPreferencesStub.CreatedEntries.Contains(Category + "/" + name + " default=" + defaultValue),
                "Hermes headwear declares the PC entry name, type and default: " + name);
        Checks.Check(Config.HermesHeadwearEnabled.Value == (headwearExpected?.Enabled ?? true),
            "Hermes headwear loads the saved switch or default ON");
        Checks.Check(Config.HermesHeadwearChancePercent.Value == (headwearExpected?.Chance ?? 30),
            "Hermes headwear loads the saved percentage within 0..100, or defaults to 30");
        Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/CrossWorldMountsEnabled default=False")
            && !Config.CrossWorldMountsEnabled.Value, "cross-world mounts declares a loader entry that defaults OFF");
        Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/ZhugeKongmingEnabled default=True")
            && Config.ZhugeKongmingEnabled.Value, "Zhuge Kongming declares a loader entry that defaults ON");
        Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/FarmPastureEnabled default=True")
            && Config.FarmPastureEnabled.Value, "Farm pasture declares a loader entry that defaults ON");

        int saves = MelonPreferencesStub.SaveCalls;
        var before = fields.ToDictionary(pair => pair.Key, pair => Value(pair.Value));
        int extraCallbacks = 0;
        int messages = MelonLogger.MessageCalls;
        Config.SetHermesHeadwearCallback(() => extraCallbacks++);
        Config.Initialize();
        Config.SetHermesHeadwearCallback(null);
        Checks.Check(extraCallbacks == 0 && MelonPreferencesStub.CreatedEntries.Count == 118
            && MelonPreferencesStub.SaveCalls == saves && MelonLogger.MessageCalls == messages,
            "repeat Initialize neither recreates entries, saves, logs, nor invokes callbacks");
        foreach (var entry in fields)
            Checks.Check(Equals(before[entry.Key], Value(entry.Value)), "repeat Initialize preserves loaded entry " + entry.Key);
    }

    internal static void RunCrossWorldArtefactActions()
    {
        int savesBeforeArtefactToggle = MelonPreferencesStub.SaveCalls;
        Config.ToggleCrossWorldArtefacts();
        Checks.Check(!Config.CrossWorldArtefactsEnabled.Value && MelonPreferencesStub.SaveCalls == savesBeforeArtefactToggle + 1,
            "cross-world artefacts can be disabled and saved once");
        Config.ToggleCrossWorldArtefacts();
        Checks.Check(Config.CrossWorldArtefactsEnabled.Value && MelonPreferencesStub.SaveCalls == savesBeforeArtefactToggle + 2,
            "cross-world artefacts can be re-enabled and saved once");
    }

    internal static void RunCrossWorldMountActions()
    {
        const string log = "ANDROID_WORLD_CROSS_WORLD_MOUNTS enabled=";
        CheckWrite(Config.ToggleCrossWorldMounts, Config.CrossWorldMountsEnabled, true, log + "True");
        CheckWrite(Config.ToggleCrossWorldMounts, Config.CrossWorldMountsEnabled, false, log + "False");
    }

    internal static void RunZhugeKongmingActions()
    {
        const string log = "ANDROID_WORLD_ZHUGE_KONGMING enabled=";
        CheckWrite(Config.ToggleZhugeKongming, Config.ZhugeKongmingEnabled, false, log + "False");
        CheckWrite(Config.ToggleZhugeKongming, Config.ZhugeKongmingEnabled, true, log + "True");
    }

    internal static void RunFarmPastureActions()
    {
        const string log = "ANDROID_WORLD_FARM_PASTURE enabled=";
        CheckWrite(Config.ToggleFarmPasture, Config.FarmPastureEnabled, false, log + "False");
        CheckWrite(Config.ToggleFarmPasture, Config.FarmPastureEnabled, true, log + "True");
    }

    internal static void RunHermesHeadwearActions()
    {
        const string toggleLog = "ANDROID_PLAYER_HERMES_HEADWEAR";
        const string chanceLog = "ANDROID_PLAYER_HERMES_HEADWEAR_CHANCE";
        var enabled = Config.HermesHeadwearEnabled;
        var chance = Config.HermesHeadwearChancePercent;
        bool originalEnabled = enabled.Value;
        int originalChance = chance.Value;
        int refreshes = 0;
        int savedAtRefresh = -1;
        bool enabledAtRefresh = originalEnabled;
        int chanceAtRefresh = originalChance;
        Config.SetHermesHeadwearCallback(() =>
        {
            refreshes++;
            savedAtRefresh = MelonPreferencesStub.SaveCalls;
            enabledAtRefresh = enabled.Value;
            chanceAtRefresh = chance.Value;
        });

        void CheckRefresh<T>(Action action, MelonPreferences_Entry<T> entry, T expected, string receipt)
        {
            int previousRefreshes = refreshes;
            CheckWrite(action, entry, expected, receipt);
            Checks.Check(receipt == null ? refreshes == previousRefreshes
                : refreshes == previousRefreshes + 1 && savedAtRefresh == MelonPreferencesStub.SaveCalls
                    && enabledAtRefresh == enabled.Value && chanceAtRefresh == chance.Value,
                action.Method.Name + " refreshes exactly once with persisted values only on change");
        }

        CheckRefresh(Config.ToggleHermesHeadwear, enabled, !originalEnabled, toggleLog + " enabled=" + !originalEnabled);
        CheckRefresh(Config.ToggleHermesHeadwear, enabled, originalEnabled, toggleLog + " enabled=" + originalEnabled);
        var decrement = (Action)Config.DecrementHermesHeadwearChance;
        var increment = (Action)Config.IncrementHermesHeadwearChance;
        foreach (var (initial, action, expected) in new[]
        {
            (37, decrement, 32), (37, increment, 42),
            (3, decrement, 0), (98, increment, 100),
            (0, decrement, 0), (100, increment, 100),
            (0, increment, 5), (100, decrement, 95)
        })
        {
            chance.Value = initial;
            CheckRefresh(action, chance, expected, initial == expected ? null : chanceLog + " percent=" + expected);
        }

        int warnings = MelonLogger.WarningCalls;
        Config.SetHermesHeadwearCallback(() => throw new InvalidOperationException("headwear refresh failure"));
        CheckWrite(Config.ToggleHermesHeadwear, enabled, !originalEnabled, toggleLog + " enabled=" + !originalEnabled);
        Checks.Check(MelonLogger.WarningCalls == warnings + 1
            && MelonLogger.LastWarning == "ANDROID_ARTEFACT_REFRESH_FAILED setting=" + toggleLog + " error=headwear refresh failure",
            "Hermes headwear toggle isolates and logs a failing refresh");
        chance.Value = 30;
        CheckWrite(increment, chance, 35, chanceLog + " percent=35");
        Checks.Check(MelonLogger.WarningCalls == warnings + 2
            && MelonLogger.LastWarning == "ANDROID_ARTEFACT_REFRESH_FAILED setting=" + chanceLog + " error=headwear refresh failure",
            "Hermes headwear quota isolates and logs a failing refresh");

        Config.SetHermesHeadwearCallback(null);
        CheckWrite(Config.ToggleHermesHeadwear, enabled, originalEnabled, toggleLog + " enabled=" + originalEnabled);
        Checks.Check(MelonLogger.WarningCalls == warnings + 2, "cleared Hermes callback is no longer invoked");
        chance.Value = originalChance;
    }

    internal static void RunCoinCourierActions()
    {
        bool enabled = Config.CoinCourierEnabled.Value;
        CheckWrite(Config.ToggleCoinCourier, Config.CoinCourierEnabled, !enabled, "ANDROID_PROFESSION_COIN_COURIER enabled=" + !enabled);
        CheckWrite(Config.ToggleCoinCourier, Config.CoinCourierEnabled, enabled, "ANDROID_PROFESSION_COIN_COURIER enabled=" + enabled);
        CheckQuantity(Config.CoinCourierRecruitPrice, Config.DecrementCoinCourierRecruitPrice, Config.IncrementCoinCourierRecruitPrice,
            20, "ANDROID_PROFESSION_COIN_COURIER_PRICE price=");
        CheckQuantity(Config.CoinCourierPurseCapacity, Config.DecrementCoinCourierPurseCapacity, Config.IncrementCoinCourierPurseCapacity,
            40, "ANDROID_PROFESSION_COIN_COURIER_PURSE capacity=");
        CheckQuantity(Config.CoinCourierMaxCoinsPerVisit, Config.DecrementCoinCourierMaxCoinsPerVisit, Config.IncrementCoinCourierMaxCoinsPerVisit,
            12, "ANDROID_PROFESSION_COIN_COURIER_VISIT_MAX count=");

        var cooldown = Config.CoinCourierKnightCooldown;
        if (courierExpected?.Cooldown == 6.5f)
            CheckWrite(Config.CycleCoinCourierKnightCooldown, cooldown, 10f, "ANDROID_PROFESSION_COIN_COURIER_COOLDOWN seconds=10");
        float original = courierExpected?.Cooldown ?? 15f;
        cooldown.Value = 0f;
        foreach (float seconds in new[] { 5f, 10f, 15f, 30f, 60f, 120f, 0f })
            CheckWrite(Config.CycleCoinCourierKnightCooldown, cooldown, seconds,
                FormattableString.Invariant($"ANDROID_PROFESSION_COIN_COURIER_COOLDOWN seconds={seconds}"));
        cooldown.Value = original;
    }

    private static void CheckQuantity(MelonPreferences_Entry<int> entry, Action decrement, Action increment, int max, string receipt)
    {
        int original = entry.Value;
        entry.Value = 1;
        CheckWrite(decrement, entry, 1, null);
        CheckWrite(increment, entry, 2, receipt + "2");
        CheckWrite(decrement, entry, 1, receipt + "1");
        entry.Value = max;
        CheckWrite(increment, entry, max, null);
        CheckWrite(decrement, entry, max - 1, receipt + (max - 1));
        CheckWrite(increment, entry, max, receipt + max);
        entry.Value = original;
    }

    private static void CheckWrite<T>(Action action, MelonPreferences_Entry<T> entry, T expected, string receipt)
    {
        int saves = MelonPreferencesStub.SaveCalls;
        int messages = MelonLogger.MessageCalls;
        action();
        int writes = receipt == null ? 0 : 1;
        Checks.Check(Equals(entry.Value, expected) && MelonPreferencesStub.SaveCalls == saves + writes
            && MelonLogger.MessageCalls == messages + writes && (receipt == null || MelonLogger.LastMessage == receipt),
            receipt ?? action.Method.Name + " is a no-op at " + expected);
    }

    internal static bool RunCoinCourierSeedCase(string argument)
    {
        if (!argument.StartsWith(CourierSeedFlag, StringComparison.Ordinal)) return false;
        Seed(argument);
        Config.Initialize();
        Checks.Check(MelonLogger.WarningCalls == NonFiniteSeeds, "coin courier seed emits only its expected fallback warning");
        Checks.Check(MelonLogger.LastMessage.EndsWith(" coinCourier=False" + ExpectedHermesHeadwearReadySuffix + " crossWorldMounts=False populationHud=True farmPasture=True targetFps=60", StringComparison.Ordinal),
            "coin courier ready line reports the seeded OFF choice");
        AfterInitialize(oldCfg: false);
        RunCoinCourierActions();
        return true;
    }

    internal static bool RunHermesHeadwearSeedCase(string argument)
    {
        if (!argument.StartsWith(HeadwearSeedFlag, StringComparison.Ordinal)) return false;
        Seed(argument);
        Config.Initialize();
        Checks.Check(MelonLogger.LastMessage.EndsWith(ExpectedHermesHeadwearReadySuffix + " crossWorldMounts=False populationHud=True farmPasture=True targetFps=60", StringComparison.Ordinal),
            "Hermes headwear ready line reports the clamped seed");
        AfterInitialize(oldCfg: false);
        return true;
    }

    internal static void RunPopulationHudActions()
    {
        foreach (bool expected in new[] { false, true })
        {
            int saves = MelonPreferencesStub.SaveCalls;
            int messages = MelonLogger.MessageCalls;
            Checks.Check(Config.ToggleShowPopulationHud() == expected && Config.ShowPopulationHud.Value == expected,
                "population HUD toggle writes and returns " + expected);
            Checks.Check(MelonLogger.LastMessage == "ANDROID_POPULATION_HUD_TOGGLE enabled=" + expected
                && MelonLogger.MessageCalls == messages + 1 && MelonPreferencesStub.SaveCalls == saves + 1,
                "population HUD toggle logs and saves once");
        }
    }

    internal static bool RunSidedRestockSeedCase(string argument)
    {
        if (!argument.StartsWith(SidedRestockSeedFlag, StringComparison.Ordinal)) return false;
        bool clean = argument == SidedRestockSeedFlag + "clean";
        bool migrated = clean || argument == SidedRestockSeedFlag + "already-migrated";
        int[] legacy = { 37, -1, 201, clean ? 12 : 42 };
        for (int i = 0; i < SidedRoles.Length; i++)
            MelonPreferencesStub.Seed(Category, SidedRoles[i] + "Target", legacy[i]);
        MelonPreferencesStub.Seed(Category, "NinjasLeftTarget", 23);
        MelonPreferencesStub.Seed(Category, "FireTowerAmmoLeftTarget", clean ? 12 : 15);
        MelonPreferencesStub.Seed(Category, "FireTowerAmmoRightTarget", 0);
        MelonPreferencesStub.Seed(Category, "PapyrusScrollsTarget", clean ? 4 : 10);
        MelonPreferencesStub.Seed(Category, "ForgeSwordsTarget", clean ? 4 : 0);
        MelonPreferencesStub.Seed(Category, "SidedTargetsMigrated", migrated);
        MelonPreferencesStub.Seed(Category, "ShowPopulationHud", false);
        Config.Initialize();
        Checks.Check(!Config.ShowPopulationHud.Value && MelonLogger.LastMessage.EndsWith(" populationHud=False farmPasture=True targetFps=60", StringComparison.Ordinal),
            "saved HUD preference is honored and reported");
        int[] expected = migrated ? new[] { 23, 15, 15, 15, 15, 15, 12, 0 }
            : new[] { 23, 37, 0, 0, 200, 200, 12, 0 };
        Checks.Check(Config.AutoRestockFireTowerAmmoTarget.Value == 12, "legacy fire tower target capped");
        Checks.Check(Config.AutoRestockPapyrusScrollsTarget.Value == 4, "legacy scroll target capped");
        Checks.Check(Config.AutoRestockForgeSwordsTarget.Value == (clean ? 4 : 1), "legacy sword target floored");
        CheckSidedTargets(expected, clean ? 0 : 1);
        return true;
    }

    internal static void CheckSidedTargets(int[] expected, int expectedSaves)
    {
        Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/ShowPopulationHud default=True"),
            "population HUD declares a default-ON preference");
        Checks.Check(Config.SidedTargetsMigrated.Value
            && MelonPreferencesStub.CreatedEntries.Contains(Category + "/SidedTargetsMigrated default=False"),
            "sided target migration uses a persisted one-time marker");
        int i = 0;
        foreach (string role in SidedRoles)
        foreach (string side in new[] { "Left", "Right" })
        {
            string key = role + side + "Target";
            var field = typeof(Config).GetField("AutoRestock" + key, BindingFlags.NonPublic | BindingFlags.Static);
            Checks.Check(field != null && field.FieldType == typeof(MelonPreferences_Entry<int>)
                && MelonPreferencesStub.CreatedEntries.Contains(Category + "/" + key + " default=" + (role == "FireTowerAmmo" ? 12 : 15)),
                "sided target is a real integer preference with the expected default: " + key);
            Checks.Check(field != null && Equals(Value(field), expected[i++]), "sided target loaded value: " + key);
        }
        Checks.Check(MelonPreferencesStub.SaveCalls == expectedSaves, "sided migration save count is " + expectedSaves);
    }

    internal static bool RunSpeedSeedCase(string argument)
    {
        if (!argument.StartsWith(SpeedSeedFlag, StringComparison.Ordinal)) return false;
        var seed = SpeedSeeds.Single(item => item.Name == argument.Substring(SpeedSeedFlag.Length));
        MelonPreferencesStub.Seed(Category, "SpeedMultiplier", seed.Value);
        Config.Initialize();
        Checks.Check(Config.SpeedMultiplier.Value == seed.Expected, "loaded speed fixture: " + seed.Name);
        string expected = seed.Expected.ToString("0.0", CultureInfo.InvariantCulture);
        Checks.Check(MelonLogger.LastMessage.StartsWith("ANDROID_SETTINGS_READY category=" + Category
            + " speed=" + expected + " ", StringComparison.Ordinal), "ready line reports the loaded speed: " + seed.Name);
        return true;
    }

    internal static void RunColdStartSeedCases()
    {
        // Initialize is deliberately one-shot. Each seed gets a fresh AdapterTests host.
        var arguments = CourierSeeds.Select(seed => CourierSeedFlag + seed.Name)
            .Concat(HeadwearSeeds.Select(seed => HeadwearSeedFlag + seed.Name))
            .Concat(SpeedSeeds.Select(seed => SpeedSeedFlag + seed.Name))
            .Concat(new[] { SidedRestockSeedFlag + "legacy", SidedRestockSeedFlag + "already-migrated", SidedRestockSeedFlag + "clean" });
        foreach (string argument in arguments)
        {
            string executable = Environment.ProcessPath;
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true };
            if (Path.GetFileNameWithoutExtension(executable) == "dotnet")
                start.ArgumentList.Add(typeof(ProfessionPreferenceChecks).Assembly.Location);
            start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            var output = process.StandardOutput.ReadToEndAsync();
            bool exited = process.WaitForExit(10000);
            if (!exited) process.Kill(entireProcessTree: true);
            string report = output.GetAwaiter().GetResult();
            if (!exited || process.ExitCode != 0) Console.WriteLine(report);
            Checks.Check(exited && process.ExitCode == 0, "cold-start fixture passes: " + argument);
        }
    }

    private static object Value(FieldInfo field)
    {
        object entry = field.GetValue(null);
        return field.FieldType.GetField("Value", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).GetValue(entry);
    }
}
