using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Threading;
using OhMyMods.AndroidProbe;
using BackgroundWallExtendPolicy = KingdomEnhancedMod.BackgroundWallExtendPolicy;
using Config = KingdomEnhancedMod.ModConfig;
using EnemyPatch = KingdomEnhancedMod.PatchWorld_EnemyManager;
using HermesShadeProtectionPolicy = KingdomEnhancedMod.HermesShadeProtectionPolicy;
using MapLandUnlock245Policy = KingdomEnhancedMod.MapLandUnlock245Policy;
using PlayerSpeedPolicy = KingdomEnhancedMod.PlayerSpeedPolicy;
using RoleScaleCatalog = KingdomEnhancedMod.RoleScaleCatalog;
using RoleScaleStore = KingdomEnhancedMod.RoleScaleStore;

namespace OhMyMods.AndroidProbe.Tests;

internal static class Checks
{
    internal static int Passed;
    internal static int Failed;

    // Locates the repository checkout the tests were built from, independent of the
    // working directory, by walking up from this source file's compiled-in path.
    internal static string RepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string path = null)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(path)));
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) return directory.FullName;
            directory = directory.Parent;
        }
        return Path.GetDirectoryName(Path.GetFullPath(path));
    }

    internal static void Check(bool condition, string what)
    {
        if (condition) { Passed++; return; }
        Failed++;
        Console.WriteLine("FAIL " + what);
    }

    internal static string ComputeSha256(string absolutePath)
    {
        using var stream = File.OpenRead(absolutePath);
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(stream);
        var text = new System.Text.StringBuilder(hash.Length * 2);
        foreach (byte value in hash) text.Append(value.ToString("x2", CultureInfo.InvariantCulture));
        return text.ToString();
    }


}

internal static class Program
{
    private static bool TargetFrameRateSeedCase(string argument)
    {
        const string prefix = "--seed-target-fps=";
        if (!argument.StartsWith(prefix, StringComparison.Ordinal)) return false;
        int seeded = int.Parse(argument.Substring(prefix.Length), CultureInfo.InvariantCulture);
        MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "TargetFrameRate", seeded);
        bool valid = seeded is 60 or 90 or 120;
        Config.Initialize();
        Checks.Check(Config.TargetFrameRate.Value == (valid ? seeded : 60), "loaded frame rate is validated");
        Checks.Check(MelonLoader.MelonLogger.WarningCalls == (valid ? 0 : 1)
            && (valid || MelonLoader.MelonLogger.LastWarning.Contains("entry=TargetFrameRate")), "invalid saved frame rate logs once");
        Console.WriteLine("target frame rate seed " + seeded + ": " + Checks.Passed + " passed / " + Checks.Failed + " failed");
        return true;
    }

    private static bool GreedHurlerSeedCase(string argument)
    {
        const string flag = "--seed-greed-hurler";
        if (argument != flag && !argument.StartsWith(flag + "=", StringComparison.Ordinal)) return false;
        int seeded = argument == flag ? 0 : int.Parse(argument[(flag.Length + 1)..], CultureInfo.InvariantCulture);
        MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "GreedHurlerEnabled", false);
        MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "GreedHurlerStartDay", seeded);
        Config.Initialize();
        Checks.Check(!Config.GreedHurlerEnabled.Value, "Greed Hurler honors persisted OFF");
        Checks.Check(Config.GreedHurlerStartDay.Value == Math.Clamp(seeded, 1, 50), "Greed Hurler clamps persisted day " + seeded);
        Console.WriteLine($"Greed Hurler seed {seeded}: {Checks.Passed} passed, {Checks.Failed} failed");
        return true;
    }

    private static int Main(string[] args)
    {
        if (args.Length == 1 && (TargetFrameRateSeedCase(args[0])
            || ProfessionPreferenceChecks.RunCoinCourierSeedCase(args[0])
            || ProfessionPreferenceChecks.RunHermesHeadwearSeedCase(args[0])
            || ProfessionPreferenceChecks.RunSpeedSeedCase(args[0])
            || ProfessionPreferenceChecks.RunSidedRestockSeedCase(args[0])
            || GreedHurlerSeedCase(args[0])))
            return Checks.Failed == 0 ? 0 : 1;
        Console.WriteLine("AdapterTests: FloatLayout / ModConfig-MelonPreferences / enemy prefix math / artifact metadata");
        int? seededSpeed = null;
        float? seededEnemyCount = null;
        float? seededEnemyTimeline = null;
        float? seededCooldown = null;
        float? seededStaffCooldown = null;
        float? seededMap = null;
        bool configOnly = false;
        bool strict = false;
        bool oldCfg = false;
        bool seedFastBuild = false;
        bool seedBoat = false;
        bool seedForest = false;
        bool seedRoleScale = false;
        bool seedWallEngineer = false;
        var artifactArgs = new List<string>();
        string artifactVersion = null;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--assembly" || arg == "--version")
            {
                if (i + 1 == args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    Console.WriteLine("Missing value for " + arg);
                    return 1;
                }
                if (arg == "--assembly") artifactArgs.Add(args[++i]);
                else artifactVersion = args[++i];
                continue;
            }
            if (arg == "--config-only") { configOnly = true; continue; }
            if (arg == "--strict") { strict = true; continue; }
            if (ProfessionPreferenceChecks.Seed(arg)) continue;
            if (EconomyMenuChecks.Seed(arg)) continue;
            if (WorldLayoutPreferenceChecks.Seed(arg)) continue;
            if (DivinePreferenceChecks.Seed(arg)) continue;
            if (TryFlag(arg, "--seed-speed=", out string speedText))
                seededSpeed = int.Parse(speedText, CultureInfo.InvariantCulture);
            else if (TryFlag(arg, "--seed-enemy-count=", out string countText))
                seededEnemyCount = ParseSeedFloat(countText);
            else if (TryFlag(arg, "--seed-enemy-timeline=", out string timelineText))
                seededEnemyTimeline = ParseSeedFloat(timelineText);
            else if (TryFlag(arg, "--seed-cooldown=", out string cooldownText))
                seededCooldown = ParseSeedFloat(cooldownText);
            else if (TryFlag(arg, "--seed-staff-cooldown=", out string staffCooldownText))
                seededStaffCooldown = ParseSeedFloat(staffCooldownText);
            else if (TryFlag(arg, "--seed-map=", out string mapText))
                seededMap = ParseSeedFloat(mapText);
            else if (arg == "--oldcfg")
                oldCfg = true;
            else if (arg == "--seed-fast-build")
                seedFastBuild = true;
            else if (arg == "--seed-boat")
                seedBoat = true;
            else if (arg == "--seed-forest")
                seedForest = true;
            else if (arg == "--seed-wall-engineers")
                seedWallEngineer = true;
            else if (arg == "--seed-role-scale")
                seedRoleScale = true;
            else
                artifactArgs.Add(arg);
        }
        if (strict && configOnly)
        {
            Console.WriteLine("--strict requires the full suite, including artifact metadata");
            return 1;
        }
        if (seededSpeed.HasValue)
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "SpeedMultiplier", seededSpeed.Value);
            Console.WriteLine("mode: pre-seeded cfg speed multiplier " + seededSpeed.Value);
        }
        if (seededEnemyCount.HasValue)
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "EnemyCountMultiplier", seededEnemyCount.Value);
            Console.WriteLine("mode: pre-seeded cfg EnemyCountMultiplier " + Describe(seededEnemyCount.Value));
        }
        if (seededEnemyTimeline.HasValue)
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "EnemyTimelineSpeed", seededEnemyTimeline.Value);
            Console.WriteLine("mode: pre-seeded cfg EnemyTimelineSpeed " + Describe(seededEnemyTimeline.Value));
        }
        if (seededCooldown.HasValue)
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "SteedCooldownMultiplier", seededCooldown.Value);
            Console.WriteLine("mode: pre-seeded cfg SteedCooldownMultiplier " + Describe(seededCooldown.Value));
        }
        if (seededStaffCooldown.HasValue)
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "StaffCooldownMultiplier", seededStaffCooldown.Value);
            Console.WriteLine("mode: pre-seeded cfg StaffCooldownMultiplier " + Describe(seededStaffCooldown.Value));
        }
        if (seededMap.HasValue)
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "MapSizeMultiplier", seededMap.Value);
            Console.WriteLine("mode: pre-seeded cfg MapSizeMultiplier " + Describe(seededMap.Value));
        }
        if (oldCfg)
        {
            if (!seededSpeed.HasValue) MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "SpeedMultiplier", 3);
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "InfiniteSteedStamina", true);
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "HoldPurchaseEnabled", true);
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "CalendarEnabled", true);
            Console.WriteLine("mode: pre-seeded cfg with only the four original keys");
        }
        if (seedFastBuild)
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "FastBuild", true);
            Console.WriteLine("mode: pre-seeded cfg FastBuild true");
        }
        if (seedBoat)
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "BoatCapacityEnabled", true);
            Console.WriteLine("mode: pre-seeded cfg BoatCapacityEnabled true");
        }
        if (seedForest)
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "FastForestRecedeEnabled", true);
            Console.WriteLine("mode: pre-seeded cfg FastForestRecedeEnabled true");
        }
        if (seedRoleScale)
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "RoleScaleEnabled", true);
        IlInstructionReaderCases.Run(Checks.Check);
        LayoutChecks();
        RoleScaleStoreChecks();
        GestureChecks.Run();
        MobileDiagnosticsChecks.Run();
        if (seedWallEngineer) MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "WallEngineerEnabled", true);
        ConfigChecks(seededSpeed, seededEnemyCount, seededEnemyTimeline, oldCfg, seedFastBuild, seededCooldown, seedBoat, seededMap, seededStaffCooldown, seedForest, seedRoleScale);
        TargetFrameRateChecks();
        LanDirectConnectPreferenceChecks(oldCfg);
        PanelThemePreferenceChecks();
        LanDirectConnectPolicyChecks();
        PlayerSpeedPolicyChecks();
        PetProtectionPreferenceChecks();
        CombatParameterPreferenceChecks();
        RoleScalePreferenceChecks(seedRoleScale);
        bool islandMap = Config.IslandMapEnabled.Value, crossWorldArtefacts = Config.CrossWorldArtefactsEnabled.Value;
        WallEngineerPreferenceChecks(seedWallEngineer);
        WorldLayoutPreferenceChecks.Run();
        DivinePreferenceChecks.Run();
        Checks.Check(Config.IslandMapEnabled.Value == islandMap, "wall, layout and divine actions preserve the island map preference");
        Checks.Check(Config.CrossWorldArtefactsEnabled.Value == crossWorldArtefacts,
            "wall, layout and divine actions preserve the cross-world artefact preference");
        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        Config.ToggleIslandMap();
        Checks.Check(Config.IslandMapEnabled.Value != islandMap && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 1,
            "island map toggle flips and saves once");
        Config.ToggleIslandMap();
        Checks.Check(Config.IslandMapEnabled.Value == islandMap && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 2,
            "island map second toggle restores the prior choice and saves once");
        Checks.Check(Config.TeleporterNetworkEnabled.Value
            && MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/TeleporterNetworkEnabled default=True"),
            "teleporter network preference defaults ON");
        saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        Config.ToggleTeleporterNetwork();
        Checks.Check(!Config.TeleporterNetworkEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 1
            && MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_TELEPORTER_NETWORK enabled=False",
            "teleporter network OFF logs and saves once");
        Config.ToggleTeleporterNetwork();
        Checks.Check(Config.TeleporterNetworkEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 2
            && MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_TELEPORTER_NETWORK enabled=True",
            "teleporter network ON logs and saves once");
        EnemyMathChecks.Run();
        MapLandUnlock245PolicyChecks();
        HermesShadePolicyChecks();
        BackgroundWallExtendPolicyChecks();
        EconomyMenuChecks.RunMenu();
        ArtefactPreferenceChecks();
        ProfessionPreferenceChecks.RunCoinCourierActions();
        ProfessionPreferenceChecks.RunHermesHeadwearActions();
        ProfessionPreferenceChecks.RunCrossWorldMountActions();
        ProfessionPreferenceChecks.RunCrossWorldArtefactActions();
        ProfessionPreferenceChecks.RunZhugeKongmingActions();
        ProfessionPreferenceChecks.RunFarmPastureActions();
        ProfessionPreferenceChecks.RunPopulationHudActions();
        if (configOnly)
        {
            Console.WriteLine("config/adapter host only: " + Checks.Passed + " passed / " + Checks.Failed + " failed; product metadata not evaluated");
            return Checks.Failed == 0 ? 0 : 1;
        }
        ProfessionPreferenceChecks.RunColdStartSeedCases();
        if (!oldCfg) CheckLanDirectConnectOldConfig();
        if (!EconomyMenuChecks.TargetsSeeded) EconomyMenuChecks.RunColdStartSeedCase();
        ProbeChecks.Run();
        MenuChecks.Run();
        if (artifactArgs.Count < 1)
            Checks.Check(false, "artifact path argument missing (pass the built OhMyMods.AndroidProbe.dll path)");
        else if (!File.Exists(artifactArgs[0]))
            Checks.Check(false, "artifact not found: " + artifactArgs[0]);
        else
            ArtifactChecks.Run(Path.GetFullPath(artifactArgs[0]), artifactVersion);
        Console.WriteLine("adapter tests: " + Checks.Passed + " passed / " + Checks.Failed + " failed");
        return Checks.Failed == 0 ? 0 : 1;
    }

    private static void BackgroundWallExtendPolicyChecks()
    {
        const float min = -334f;
        const float max = 334f;
        const int count = 200;
        const float space = BackgroundWallExtendPolicy.DefaultSegmentSpace;

        foreach (var (widthMultiplier, expectedAdd) in new[] { (1, 0), (2, 166), (3, 345), (5, 705) })
        {
            float halfWidth = 300f * widthMultiplier;
            var plan = BackgroundWallExtendPolicy.ComputeExtension(0f, -halfWidth, halfWidth, min, max, count, count);
            Checks.Check(plan.LeftAdd == expectedAdd && plan.RightAdd == expectedAdd
                && plan.HasWork == (expectedAdd > 0), $"{widthMultiplier}x island extension counts");
            Checks.Check(plan.BaseLeftIndex == -count && plan.BaseRightIndex == count,
                $"{widthMultiplier}x island naming base indices");

            float extendedMin = BackgroundWallExtendPolicy.ComputeLeftLocalX(min, plan.LeftAdd);
            float extendedMax = BackgroundWallExtendPolicy.ComputeRightLocalX(max, plan.RightAdd);
            Checks.Check(extendedMin <= -halfWidth - BackgroundWallExtendPolicy.DefaultSafetyMargin
                && extendedMax >= halfWidth + BackgroundWallExtendPolicy.DefaultSafetyMargin,
                $"{widthMultiplier}x island covers both margins");
            var repeated = BackgroundWallExtendPolicy.ComputeExtension(0f, -halfWidth, halfWidth,
                extendedMin, extendedMax, count + plan.LeftAdd, count + plan.RightAdd);
            Checks.Check(!repeated.HasWork, $"{widthMultiplier}x repeated extension is idempotent");
        }

        var shifted = BackgroundWallExtendPolicy.ComputeExtension(50f, -600f, 600f, min, max, count, count);
        Checks.Check(shifted.LeftAdd == 196 && shifted.RightAdd == 136,
            "campfire at +50 shifts local extension toward the left across world zero");
        float shiftedMin = BackgroundWallExtendPolicy.ComputeLeftLocalX(min, shifted.LeftAdd);
        float shiftedMax = BackgroundWallExtendPolicy.ComputeRightLocalX(max, shifted.RightAdd);
        Checks.Check(shiftedMin + 50f <= -610f && shiftedMax + 50f >= 610f,
            "offset island covers both world-space margins");
        Checks.Check(!BackgroundWallExtendPolicy.ComputeExtension(50f, -600f, 600f, shiftedMin, shiftedMax,
            count + shifted.LeftAdd, count + shifted.RightAdd).HasWork, "offset island reentry is idempotent");
        var shiftedLeft = BackgroundWallExtendPolicy.ComputeExtension(-50f, -600f, 600f, min, max, count, count);
        Checks.Check(shiftedLeft.LeftAdd == 136 && shiftedLeft.RightAdd == 196,
            "negative campfire offset mirrors extension counts");

        var capped = BackgroundWallExtendPolicy.ComputeExtension(0f, -5000f, 5000f, min, max, 1998, 1999);
        Checks.Check(capped.LeftAdd == 2 && capped.RightAdd == 1, "remaining per-side quotas are independent");
        var cappedAgain = BackgroundWallExtendPolicy.ComputeExtension(0f, -5000f, 5000f,
            BackgroundWallExtendPolicy.ComputeLeftLocalX(min, capped.LeftAdd),
            BackgroundWallExtendPolicy.ComputeRightLocalX(max, capped.RightAdd), 2000, 2000);
        Checks.Check(!cappedAgain.HasWork, "reentry cannot exceed the per-side caps");
        var oneSide = BackgroundWallExtendPolicy.ComputeExtension(0f, -5000f, 5000f, min, max, 2001, 1998);
        Checks.Check(oneSide.LeftAdd == 0 && oneSide.RightAdd == 2, "exhausted left quota does not block the right");
        var huge = BackgroundWallExtendPolicy.ComputeExtension(0f, -float.MaxValue, float.MaxValue,
            min, max, -1, 0, maxSegmentsPerSide: 7);
        Checks.Check(huge.LeftAdd == 7 && huge.RightAdd == 7,
            "huge finite demand is capped before conversion to int and negative counts are clamped");

        var halfIndices = BackgroundWallExtendPolicy.ComputeExtension(0f, -10f, 10f, -3f, 3f, 1, 1,
            segmentSpace: 2f, safetyMargin: -1f);
        Checks.Check(halfIndices.BaseLeftIndex == -2 && halfIndices.BaseRightIndex == 2
            && halfIndices.LeftAdd == 4 && halfIndices.RightAdd == 4, "half indices round away from zero and negative margin becomes zero");

        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            for (int field = 0; field < 7; field++)
            {
                float[] values = { 0f, -600f, 600f, min, max, space, 10f };
                values[field] = invalid;
                var plan = BackgroundWallExtendPolicy.ComputeExtension(values[0], values[1], values[2],
                    values[3], values[4], count, count, values[5], values[6]);
                Checks.Check(!plan.HasWork && plan.BaseLeftIndex == 0 && plan.BaseRightIndex == 0,
                    $"non-finite extension input {field} ({invalid}) returns default");
            }
        }

        foreach (var invalid in new[]
        {
            BackgroundWallExtendPolicy.ComputeExtension(0f, 600f, -600f, min, max, count, count),
            BackgroundWallExtendPolicy.ComputeExtension(0f, 600f, 600f, min, max, count, count),
            BackgroundWallExtendPolicy.ComputeExtension(0f, -600f, 600f, max, min, count, count),
            BackgroundWallExtendPolicy.ComputeExtension(0f, -600f, 600f, min, max, count, count, segmentSpace: 0f),
            BackgroundWallExtendPolicy.ComputeExtension(0f, -600f, 600f, min, max, count, count, segmentSpace: -1f),
            BackgroundWallExtendPolicy.ComputeExtension(0f, -600f, 600f, min, max, count, count, maxSegmentsPerSide: 0),
            BackgroundWallExtendPolicy.ComputeExtension(0f, -600f, 600f, min, max, count, count, maxSegmentsPerSide: -1)
        })
            Checks.Check(!invalid.HasWork && invalid.BaseLeftIndex == 0 && invalid.BaseRightIndex == 0,
                "invalid range, spacing or quota returns default");

        float previousLeft = min;
        float previousRight = max;
        for (int step = 1; step <= 10; step++)
        {
            float left = BackgroundWallExtendPolicy.ComputeLeftLocalX(min, step);
            float right = BackgroundWallExtendPolicy.ComputeRightLocalX(max, step);
            Checks.Check(left < previousLeft && right > previousRight
                && MathF.Abs(previousLeft - left - space) < 0.001f
                && MathF.Abs(right - previousRight - space) < 0.001f, $"clone step {step} is spaced monotonically");
            previousLeft = left;
            previousRight = right;
        }

        foreach (var (x, extent, isLeft, inside) in new[]
        {
            (20f, -20f, true, true), (-19f, -20f, true, true), (-20f, -20f, true, false),
            (-21f, -20f, true, false), (-20f, 20f, false, true), (19f, 20f, false, true),
            (20f, 20f, false, false), (21f, 20f, false, false),
            (float.NaN, 20f, true, false), (0f, float.PositiveInfinity, false, false)
        })
            Checks.Check(BackgroundWallExtendPolicy.IsSegmentInsideExtent(x, extent, isLeft) == inside,
                $"inside extent x={x}, extent={extent}, left={isLeft}");

        // Campfire at +50, left extent at -20: +20 is an interior mirrored position.
        foreach (var (x, extent, segmentSpace, edge) in new[]
        {
            (20f, -20f, space, false), (-19f, -20f, space, true),
            (-20f, 20f, space, false), (19f, 20f, space, true),
            (0f, 0f, space, true), (space, 0f, space, false), (-space, 0f, space, false),
            (2f, 0f, 3f, true), (0f, 0f, 0f, false), (0f, 0f, -1f, false),
            (float.NaN, 0f, space, false), (0f, float.NegativeInfinity, space, false),
            (0f, 0f, float.NaN, false), (0f, 0f, float.PositiveInfinity, false)
        })
            Checks.Check(BackgroundWallExtendPolicy.IsEdgeSegment(x, extent, segmentSpace) == edge,
                $"edge x={x}, extent={extent}, space={segmentSpace}");
    }

    private static void LanDirectConnectPreferenceChecks(bool oldCfg)
    {
        var preference = Config.LanDirectConnectEnabled;
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/LanDirectConnectEnabled default=False")
            && !preference.Value, oldCfg ? "legacy config defaults LAN direct connect OFF" : "LAN direct connect defaults OFF");
        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        int callbacks = 0;
        Config.SetLanDirectConnectCallback(enabled =>
        {
            callbacks++;
            Checks.Check(enabled == preference.Value && MelonLoader.MelonPreferencesStub.SaveCalls == saves + callbacks,
                "LAN callback receives the new preference after it is saved");
        });
        Config.ToggleLanDirectConnect();
        Checks.Check(preference.Value && callbacks == 1 && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 1,
            "LAN toggle ON saves once and invokes its callback once");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_LAN_DIRECT_CONNECT enabled=True",
            "LAN toggle emits its own log");
        Config.ToggleLanDirectConnect();
        Checks.Check(!preference.Value && callbacks == 2 && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 2,
            "LAN toggle OFF saves once and invokes its callback once");
        Config.SetLanDirectConnectCallback(null);
    }

    private static void PanelThemePreferenceChecks()
    {
        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        bool campfireDefault = MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/PanelMoonlitTheme default=False")
            && !Config.PanelMoonlitTheme.Value;
        bool moonlit = Config.TogglePanelMoonlitTheme() && Config.PanelMoonlitTheme.Value
            && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 1;
        bool campfire = !Config.TogglePanelMoonlitTheme() && !Config.PanelMoonlitTheme.Value
            && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 2;
        Checks.Check(campfireDefault && moonlit && campfire,
            "panel theme defaults to campfire and both switches persist exactly once and return the new value");
    }

    private static void CheckLanDirectConnectOldConfig()
    {
        string executable = Environment.ProcessPath;
        var start = new System.Diagnostics.ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true };
        if (Path.GetFileNameWithoutExtension(executable) == "dotnet")
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("--oldcfg");
        start.ArgumentList.Add("--config-only");
        using var process = System.Diagnostics.Process.Start(start);
        var output = process.StandardOutput.ReadToEndAsync();
        bool exited = process.WaitForExit(10000);
        if (!exited) process.Kill(entireProcessTree: true);
        string report = output.GetAwaiter().GetResult();
        if (!exited || process.ExitCode != 0) Console.WriteLine(report);
        Checks.Check(exited && process.ExitCode == 0, "legacy config cold start passes LAN default and toggle checks");
    }

    private static void LanDirectConnectPolicyChecks()
    {
        foreach (var (raw, expected) in new[] { ("192.168.1.10", "192.168.1.10"), (" 10.0.0.1\r\n", "10.0.0.1"),
            ("192.168.001.010", "192.168.1.10"), ("127.0.0.1", "127.0.0.1"), ("192.168.1.255", "192.168.1.255") })
        {
            Checks.Check(AndroidLanDirectConnectPolicy.TryNormalizeIpv4(raw, out string actual) && actual == expected,
                "LAN direct connect normalizes IPv4 to " + expected);
        }
        foreach (string raw in new[] { null, "", " ", "0.0.0.0", "255.255.255.255", "12345", "192.168.1.999",
            "192.168.1", "192.168.1.1.1", "192.168..1", "::1", "::ffff:192.168.1.1", "192.168.1.+1",
            "192.168.1.-1", "192.168.1.0x1", "192.168.1.１０", "192.168. 1.1", "192.168.1.1\0" })
        {
            Checks.Check(!AndroidLanDirectConnectPolicy.TryNormalizeIpv4(raw, out string actual) && actual == null,
                "LAN direct connect rejects invalid IPv4: " + (raw ?? "<null>"));
        }

        var cellular = new AndroidLanDirectConnectPolicy.LanInterfaceCandidate("rmnet_data0", "10.0.0.2", true, false, false);
        var ethernet = new AndroidLanDirectConnectPolicy.LanInterfaceCandidate("eth0", "172.31.1.2", true, false, false);
        var wifi = new AndroidLanDirectConnectPolicy.LanInterfaceCandidate("wlan0", "192.168.1.2", true, false, true);
        var excluded = new[]
        {
            wifi with { IsUp = false },
            wifi with { IsLoopback = true },
            wifi with { Address = "127.0.0.1" },
            wifi with { Address = "169.254.1.2" }
        };
        Checks.Check(AndroidLanDirectConnectPolicy.SelectBestLanIpv4(excluded.Append(cellular).Append(ethernet).Append(wifi)) == wifi.Address,
            "active WLAN RFC1918 IPv4 ranks above wired and cellular IPv4");
        Checks.Check(AndroidLanDirectConnectPolicy.SelectBestLanIpv4(excluded.Append(cellular).Append(ethernet)) == ethernet.Address,
            "wired interface name identifies RFC1918 IPv4 even without the LAN type hint");
        var publicCellular = cellular with { Address = "203.0.113.1" };
        var routedEthernet = ethernet with { Address = "172.32.1.2" };
        Checks.Check(AndroidLanDirectConnectPolicy.SelectBestLanIpv4(new[] { publicCellular, routedEthernet }) == routedEthernet.Address,
            "non-cellular IPv4 is preferred when only other addresses are available");
        Checks.Check(AndroidLanDirectConnectPolicy.SelectBestLanIpv4(excluded.Append(publicCellular)) == publicCellular.Address,
            "a cellular IPv4 can be the final fallback");
        Checks.Check(AndroidLanDirectConnectPolicy.SelectBestLanIpv4(excluded) == null,
            "down, loopback and link-local candidates alone yield no IPv4");

        for (int modes = 0; modes < 16; modes++)
            Checks.Check(AndroidLanDirectConnectPolicy.ComputeDirectConnectModes(modes) == (4 | (modes & 8)),
                "LAN mode always selects direct and clears invite and proximity: " + modes);

        Checks.Check(AndroidLanDirectConnectPolicy.FormatStatusSummary(false, null, false, false, false, null)
            == "已关闭（默认）", "LAN status shows the default OFF state");
        foreach (var (online, host, client, expected) in new[]
        {
            (false, true, false, "本机 192.168.1.2:37200 · 待命（在暂停→多人模式开启）"),
            (true, true, false, "本机 192.168.1.2:37200 · 主机监听中（等待加入）"),
            (true, true, true, "本机 192.168.1.2:37200 · 主机已连接 P2"),
            (true, false, true, "本机 192.168.1.2 · 客户端已连接")
        })
        {
            Checks.Check(AndroidLanDirectConnectPolicy.FormatStatusSummary(true, wifi.Address, online, host, client, null) == expected,
                "LAN status distinguishes idle, hosting, and client states");
        }
        Checks.Check(AndroidLanDirectConnectPolicy.FormatStatusSummary(true, null, false, false, false, "IP 格式无效")
            .EndsWith(" · IP 格式无效", StringComparison.Ordinal), "LAN status appends the latest notice");
    }

    private static void HermesShadePolicyChecks()
    {
        foreach (var (nthCoin, expectOtherCurrency) in new[] { (0, true), (599, true), (600, false), (2000, false) })
        {
            Checks.Check(HermesShadeProtectionPolicy.ResolveBagStackFlag(true, nthCoin, 600),
                "shades always stack at bag index " + nthCoin);
            Checks.Check(HermesShadeProtectionPolicy.ResolveBagStackFlag(false, nthCoin, 600) == expectOtherCurrency,
                "other currencies honor the stack limit at bag index " + nthCoin);
        }
        Checks.Check(HermesShadeProtectionPolicy.ShouldInterceptBagTrigger(true), "shade trigger is intercepted");
        Checks.Check(!HermesShadeProtectionPolicy.ShouldInterceptBagTrigger(false), "other currencies use the native trigger");

        foreach (var (step, allCollected) in new[]
        {
            (0, false), (7, false), (-7, false), (8, true), (-8, true), (9, false), (int.MinValue, false)
        })
        {
            foreach (var (authority, completed, allow) in new[]
            {
                (false, false, false), (false, true, false), (true, false, true), (true, true, false)
            })
                Checks.Check(HermesShadeProtectionPolicy.ShouldRunEmergencyDockFallback(authority, completed, step)
                    == (allCollected && allow), $"dock fallback authority={authority} completed={completed} step={step}");
        }

        foreach (var (cost, collected, p1, p2, uncollected, missing, label) in new[]
        {
            (0, 0, 0, 0, 0, 7, "default requirement"),
            (7, 2, 1, 1, 2, 1, "both wallets, dock and island count toward the requirement"),
            (9, 2, 1, 1, 2, 3, "custom arrival cost"),
            (7, 2, 1, 1, 3, 0, "native spawn filled the gap"),
            (7, 3, 3, 2, 1, 0, "surplus shades"),
            (-1, -2, -3, -4, -5, 7, "negative inputs"),
            (7, -3, 2, -1, 3, 2, "negative counts do not cancel existing shades")
        })
            Checks.Check(HermesShadeProtectionPolicy.ComputeMissingDockShades(cost, collected, p1, p2, uncollected)
                == missing, "missing dock shades: " + label);

        foreach (var (authority, greece, completed, step, allowed) in new[]
        {
            (true, true, false, -9, false), (true, true, false, -8, true),
            (true, true, false, 0, true), (true, true, false, 8, true),
            (true, true, false, 9, false), (true, true, false, int.MinValue, false),
            (true, true, false, int.MaxValue, false), (false, true, false, 0, false),
            (true, false, false, 0, false), (true, true, true, 0, false)
        })
            Checks.Check(HermesShadeProtectionPolicy.ShouldAllowPurseRefill(authority, greece, completed, step) == allowed,
                $"purse refill authority={authority} greece={greece} completed={completed} step={step}");

        foreach (var (cost, collected, p2, target) in new[]
        {
            (0, 0, 0, 7), (-1, 2, 1, 4), (7, 2, 1, 4), (9, 2, 1, 6),
            (7, 6, 3, 0), (7, 0, 7, 0), (7, -3, -1, 7)
        })
            Checks.Check(HermesShadeProtectionPolicy.ComputePurseRefillTarget(cost, collected, p2) == target,
                $"purse refill target cost={cost} collected={collected} p2={p2}");

        foreach (var (started, step, target) in new[]
        {
            (false, 0, -8), (true, 0, 8), (false, -8, -8), (true, 8, 8),
            (false, 8, -8), (true, -8, 8), (true, -9, -9), (false, 9, 9),
            (true, int.MinValue, int.MinValue), (false, int.MaxValue, int.MaxValue)
        })
            Checks.Check(HermesShadeProtectionPolicy.ResolveRefillQuestStep(started, step) == target,
                $"purse refill quest step started={started} step={step}");
    }

    private static void MapLandUnlock245PolicyChecks()
    {
        var notStarted = (Started: false, Completed: false);
        var started = (Started: true, Completed: false);
        var completed = (Started: true, Completed: true);

        foreach (var (scenario, requireCompletion, primary, hasAdditional, additional, expected) in new[]
        {
            ("Greek outer island or Olympus before its quest starts", false, notStarted, false, notStarted, false),
            ("Greek outer island or Olympus after its quest starts", false, started, false, notStarted, true),
            ("Greek outer island or Olympus after its quest completes", false, completed, false, notStarted, true),
            ("Egypt E/F/G before either quest starts", true, notStarted, true, notStarted, false),
            ("Egypt E/F/G after both quests start", true, started, true, started, false),
            ("Egypt E/F/G with only the primary quest completed", true, completed, true, started, false),
            ("Egypt E/F/G with only the additional quest completed", true, started, true, completed, false),
            ("Egypt E/F/G after both quests complete", true, completed, true, completed, true),
            ("single completion gate with a started quest", true, started, false, completed, false),
            ("single completion gate with a completed quest", true, completed, false, notStarted, true),
            ("dual start gate with only the additional quest started", false, notStarted, true, started, false),
            ("dual start gate with only the primary quest started", false, started, true, notStarted, false),
            ("dual start gate after both quests start", false, started, true, started, true),
        })
            Checks.Check(MapLandUnlock245Policy.Evaluate(requireCompletion, primary.Started, primary.Completed,
                hasAdditional, additional.Started, additional.Completed) == expected, "map land unlock 2.4.5: " + scenario);
    }

    private static void PlayerSpeedPolicyChecks()
    {
        Checks.Check(PlayerSpeedPolicy.ScaleSpeed(4.5f, 5f) == 22.5f, "fast mounts retain speeds below 25");
        Checks.Check(PlayerSpeedPolicy.ScaleSpeed(6f, 5f) == 25f, "scaled speed is capped at 25");
        Checks.Check(PlayerSpeedPolicy.ScaleSpeed(30f, 1f) == 30f, "1.0x leaves native speed untouched");

        var mover = new IntPtr(1);
        var otherMover = new IntPtr(2);
        float directional = PlayerSpeedPolicy.ScaleSpeedWithDirection(mover, 4f, 1.5f, out var outer);
        Checks.Check(directional == 6f && PlayerSpeedPolicy.ScaleSpeedSingle(mover, directional, 1.5f) == 6f,
            "the inner single-argument call does not scale the same Mover twice");
        Checks.Check(PlayerSpeedPolicy.ScaleSpeedSingle(otherMover, 4f, 1.5f) == 6f,
            "a different Mover still scales during the directional call");
        var inner = PlayerSpeedPolicy.EnterDirCall(otherMover);
        PlayerSpeedPolicy.ExitDirCall(inner);
        Checks.Check(PlayerSpeedPolicy.IsInDirCall(mover) && !PlayerSpeedPolicy.IsInDirCall(otherMover),
            "exiting a nested scope restores the previous Mover");
        PlayerSpeedPolicy.ExitDirCall(outer);
        Checks.Check(PlayerSpeedPolicy.ScaleSpeedSingle(mover, 4f, 1.5f) == 6f,
            "the next independent call scales after the directional scope is closed");
    }

    private static bool TryFlag(string arg, string flag, out string value)
    {
        if (arg.StartsWith(flag, StringComparison.Ordinal)) { value = arg.Substring(flag.Length); return true; }
        value = null;
        return false;
    }

    private static float ParseSeedFloat(string text)
    {
        if (string.Equals(text, "NaN", StringComparison.OrdinalIgnoreCase)) return float.NaN;
        if (string.Equals(text, "Infinity", StringComparison.OrdinalIgnoreCase) || string.Equals(text, "Inf", StringComparison.OrdinalIgnoreCase))
            return float.PositiveInfinity;
        if (string.Equals(text, "-Infinity", StringComparison.OrdinalIgnoreCase) || string.Equals(text, "-Inf", StringComparison.OrdinalIgnoreCase))
            return float.NegativeInfinity;
        return float.Parse(text, CultureInfo.InvariantCulture);
    }

    private static string Describe(float value)
        => float.IsNaN(value) ? "NaN" : float.IsPositiveInfinity(value) ? "Infinity" : float.IsNegativeInfinity(value) ? "-Infinity" : value.ToString(CultureInfo.InvariantCulture);

    private static void ArtefactPreferenceChecks()
    {
        Checks.Check(Config.FlailOfAnubisCooldownMultiplier.Value == 1f && Config.OtherArtefactCooldownMultiplier.Value == 1f
            && Config.FlailOfAnubisWarriorCount.Value == 4 && Config.FlailOfAnubisGreeceSquadCount.Value == 2
            && Config.FlailOfAnubisNorseSquadCount.Value == 2,
            "artefacts default to native cooldowns, four Anubis warriors and two squads of each biome");

        int anubisRefreshes = 0, otherRefreshes = 0;
        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        int savedAtRefresh = -1;
        Config.SetArtefactCallbacks(
            () => { anubisRefreshes++; savedAtRefresh = MelonLoader.MelonPreferencesStub.SaveCalls; },
            () => { otherRefreshes++; savedAtRefresh = MelonLoader.MelonPreferencesStub.SaveCalls; });

        foreach (var (entry, cycle, log, isAnubis) in new[]
        {
            (Config.FlailOfAnubisCooldownMultiplier, (Action)Config.CycleFlailOfAnubisCooldown, "ANDROID_PLAYER_FLAIL_COOLDOWN", true),
            (Config.OtherArtefactCooldownMultiplier, (Action)Config.CycleOtherArtefactCooldown, "ANDROID_PLAYER_OTHER_ARTEFACT_COOLDOWN", false)
        })
        {
            foreach (float expected in new[] { 0.8f, 0.6f, 0.4f, 0.2f, 1f })
            {
                int anubisBefore = anubisRefreshes, otherBefore = otherRefreshes;
                cycle();
                saves++;
                Checks.Check(entry.Value == expected && MelonLoader.MelonPreferencesStub.SaveCalls == saves
                    && MelonLoader.MelonLogger.LastMessage == FormattableString.Invariant($"{log} multiplier={expected}"),
                    log + " cycles, saves once and logs its new multiplier");
                Checks.Check(savedAtRefresh == saves && anubisRefreshes == anubisBefore + (isAnubis ? 1 : 0)
                    && otherRefreshes == otherBefore + (isAnubis ? 0 : 1), log + " refreshes only its own artefact after saving");
            }
        }

        foreach (var (entry, decrement, increment, max, log, refreshes) in new[]
        {
            (Config.FlailOfAnubisWarriorCount, (Action)Config.DecrementFlailWarriorCount, (Action)Config.IncrementFlailWarriorCount,
                16, "ANDROID_PLAYER_FLAIL_WARRIORS", 1),
            (Config.FlailOfAnubisGreeceSquadCount, (Action)Config.DecrementFlailGreeceSquadCount, (Action)Config.IncrementFlailGreeceSquadCount,
                4, "ANDROID_PLAYER_FLAIL_GREECE_SQUADS", 0),
            (Config.FlailOfAnubisNorseSquadCount, (Action)Config.DecrementFlailNorseSquadCount, (Action)Config.IncrementFlailNorseSquadCount,
                4, "ANDROID_PLAYER_FLAIL_NORSE_SQUADS", 0)
        })
        {
            foreach (var (initial, step, expected) in new[] { (0, decrement, 0), (max, increment, max), (0, increment, 1), (max, decrement, max - 1) })
            {
                entry.Value = initial;
                int anubisBefore = anubisRefreshes, otherBefore = otherRefreshes;
                int logsBefore = MelonLoader.MelonLogger.MessageCalls;
                int changes = initial == expected ? 0 : 1;
                step();
                saves += changes;
                Checks.Check(entry.Value == expected && MelonLoader.MelonPreferencesStub.SaveCalls == saves
                    && MelonLoader.MelonLogger.MessageCalls == logsBefore + changes
                    && (changes == 0 || MelonLoader.MelonLogger.LastMessage == log + " count=" + expected),
                    log + " steps by one and saves/logs only when the count changes");
                Checks.Check(anubisRefreshes == anubisBefore + changes * refreshes && otherRefreshes == otherBefore
                    && (changes * refreshes == 0 || savedAtRefresh == saves),
                    log + " refreshes only the affected live profile when needed");
            }
        }

        Config.SetArtefactCallbacks(null, () => throw new InvalidOperationException("refresh failure"));
        Config.CycleFlailOfAnubisCooldown();
        Config.CycleOtherArtefactCooldown();
        saves += 2;
        Checks.Check(Config.FlailOfAnubisCooldownMultiplier.Value == 0.8f && Config.OtherArtefactCooldownMultiplier.Value == 0.8f
            && MelonLoader.MelonPreferencesStub.SaveCalls == saves
            && MelonLoader.MelonLogger.LastWarning.StartsWith("ANDROID_ARTEFACT_REFRESH_FAILED setting=ANDROID_PLAYER_OTHER_ARTEFACT_COOLDOWN", StringComparison.Ordinal),
            "absent and throwing refresh callbacks do not prevent the changes being saved");
        Config.SetArtefactCallbacks(null, null);

        // Reinitialize only the host fixture after the other preference checks have finished, to
        // exercise both ends of each load bound without needing separate test invocations.
        MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "SidedTargetsMigrated", true);
        // The stub counts saves without updating its raw seeds. Carry the already
        // saved restock caps forward so this fixture isolates artefact loads.
        if (EconomyMenuChecks.TargetsSeeded)
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "PapyrusScrollsTarget", 4);
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "ForgeSwordsTarget", 4);
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", "FireTowerAmmoTarget", 12);
        }
        var initialized = typeof(Config).GetField("initialized", BindingFlags.Static | BindingFlags.NonPublic);
        foreach (var (flail, other, warriors, greece, norse, expectedFlail, expectedOther, expectedWarriors, expectedGreece, expectedNorse, warningEntry) in new[]
        {
            (-3f, 7f, -1, 20, -5, 0.2f, 1f, 0, 4, 0, ""),
            (7f, -3f, 20, -1, 20, 1f, 0.2f, 16, 0, 4, ""),
            (float.NaN, 0.5f, 3, 1, 3, 1f, 0.5f, 3, 1, 3, nameof(Config.FlailOfAnubisCooldownMultiplier)),
            (0.5f, float.PositiveInfinity, 3, 1, 3, 0.5f, 1f, 3, 1, 3, nameof(Config.OtherArtefactCooldownMultiplier))
        })
        {
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", nameof(Config.FlailOfAnubisCooldownMultiplier), flail);
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", nameof(Config.OtherArtefactCooldownMultiplier), other);
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", nameof(Config.FlailOfAnubisWarriorCount), warriors);
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", nameof(Config.FlailOfAnubisGreeceSquadCount), greece);
            MelonLoader.MelonPreferencesStub.Seed("OhMyMods.Android", nameof(Config.FlailOfAnubisNorseSquadCount), norse);
            int warnings = MelonLoader.MelonLogger.WarningCalls;
            initialized.SetValue(null, false);
            Config.Initialize();
            Checks.Check(Config.FlailOfAnubisCooldownMultiplier.Value == expectedFlail && Config.OtherArtefactCooldownMultiplier.Value == expectedOther
                && Config.FlailOfAnubisWarriorCount.Value == expectedWarriors && Config.FlailOfAnubisGreeceSquadCount.Value == expectedGreece
                && Config.FlailOfAnubisNorseSquadCount.Value == expectedNorse && MelonLoader.MelonPreferencesStub.SaveCalls == saves,
                "artefact preferences clamp loaded values in memory and retain legal values without saving");
            if (warningEntry.Length != 0)
                Checks.Check(MelonLoader.MelonLogger.WarningCalls > warnings
                    && MelonLoader.MelonLogger.LastWarning == "ANDROID_SETTINGS_WARNING entry=" + warningEntry + " non-finite value fallback=1",
                    warningEntry + " logs the non-finite fallback to 1x");
        }
    }

    private static void LayoutChecks()
    {
        var layout = new FloatLayout();
        layout.Resize(1280f, 720f);
        Checks.Check(layout.X == layout.SafeLeft + layout.TouchSize / 2 && layout.Y > 720f * 0.7f,
            "orb is initially docked on the lower left");
        Checks.Check(Math.Abs(layout.Scale - 1f) < 1e-4f, "scale is 1.0 at 1280x720");
        Checks.Check(Math.Abs(layout.Diameter - 48f) < 1e-4f, "orb visual diameter stays 48");
        Checks.Check(Math.Abs(layout.TouchSize - 72f) < 1e-4f, "orb square touch target stays 72");
        Checks.Check(!layout.Expanded, "panel starts collapsed");
        Checks.Check(!layout.RoleScalePage, "layout starts on the root page, with role scaling closed");
        layout.Expanded = true;
        Checks.Check(layout.PanelWidth == 640f, "panel outer width is the fixed 640*scale");
        Checks.Check(layout.PanelHeight == 620f, "panel outer height is the fixed 620*scale");
        Checks.Check(layout.UseLeftRail && layout.RailWidth == 140f && layout.NavRows == 5 && layout.NavHeight == 0f,
            "wide panel reserves a 140px left rail with five rows and no top navigation");
        Checks.Check(layout.HeaderHeight == 42f && layout.FooterHeight == 42f
            && layout.ContentX == layout.PanelX + layout.RailWidth + 16f
            && layout.ContentWidth >= 340f && layout.ContentY == layout.PanelY + layout.HeaderHeight
            && layout.ContentY + layout.ContentHeight + layout.FooterHeight <= layout.PanelY + layout.PanelHeight,
            "wide panel reserves the category header and footer, with two-column content to the right of the rail");
        // 旧固定页高表已删除：页面 bool 只路由内容，不再改变外框。
        layout.PlayerPage = true; layout.WorldPage = true; layout.GenerationPage = true;
        layout.PopulationPage = true; layout.VegetationPage = true; layout.ProfessionPage = true; layout.EconomyPage = true;
        layout.RoleScalePage = true;
        Checks.Check(layout.RoleScalePage, "role scale page flag can be selected");
        Checks.Check(layout.PanelWidth == 640f && layout.PanelHeight == 620f,
            "page flags never resize the fixed outer panel");
        Checks.Check(layout.HitPanel(layout.PanelX + 1f, layout.PanelY + layout.PanelHeight - 1f),
            "touch filter covers the fixed panel bottom edge");
        Checks.Check(!layout.HitPanel(layout.PanelX + 1f, layout.PanelY + layout.PanelHeight + 1f),
            "touch filter ends at the fixed panel rect");
        Checks.Check(layout.ContentY > layout.PanelY && layout.ContentY + layout.ContentHeight <= layout.PanelY + layout.PanelHeight + 1e-3f,
            "content viewport stays inside the fixed panel");
        float content = 900f;
        Checks.Check(layout.ScrollMax(10f) == 0f, "short content needs no scroll");
        Checks.Check(Math.Abs(layout.ScrollMax(content) - (content - layout.ContentHeight)) < 1e-3f,
            "scroll max is the measured content height minus the viewport");
        Checks.Check(content - layout.ScrollMax(content) <= layout.ContentHeight + 1e-3f,
            "the last card bottom is reachable at max scroll");
        layout.PlayerPage = false; layout.WorldPage = false; layout.GenerationPage = false;
        layout.PopulationPage = false; layout.VegetationPage = false; layout.ProfessionPage = false; layout.EconomyPage = false;
        layout.RoleScalePage = false;
        Checks.Check(!layout.RoleScalePage, "role scale page flag can be cleared");
        layout.Resize(1280f, 720f, 0f, 0f, 420f, 720f);
        Checks.Check(layout.PanelWidth <= 420f, "narrow safe area caps the panel width");
        Checks.Check(!layout.UseLeftRail && layout.RailWidth == 0f && layout.HeaderHeight == 52f
            && layout.NavRows == 2 && layout.NavHeight == 96f, "narrow panel reserves two 48px navigation rows");
        Checks.Check(layout.ContentY == layout.PanelY + 160f
            && layout.ContentX > layout.PanelX && layout.ContentWidth > 0f && layout.ContentHeight > 0f
            && layout.ContentX + layout.ContentWidth < layout.PanelX + layout.PanelWidth
            && layout.ContentY + layout.ContentHeight < layout.PanelY + layout.PanelHeight,
            "narrow viewport starts below both navigation rows and stays strictly inside the panel");
        layout.Resize(1280f, 720f, 0f, 0f, 468f, 720f);
        Checks.Check(layout.UseLeftRail && layout.RailWidth == 115f && layout.ContentWidth < 340f,
            "the rail starts at 460*scale and the content remains a single column until it reaches 340*scale");
        layout.Resize(640f, 360f, 12f, 6f, 628f, 354f);
        Checks.Check(layout.UseLeftRail && layout.PanelWidth == 320f && layout.RailWidth == 70f
            && layout.ContentX >= layout.PanelX + layout.RailWidth
            && layout.ContentX + layout.ContentWidth <= layout.PanelX + layout.PanelWidth
            && layout.ContentY + layout.ContentHeight + layout.FooterHeight <= layout.PanelY + layout.PanelHeight,
            "fractional-scale rail and reserved footer remain inside the panel");
        // 安全区（top-left 绝对边界，与 RootFloatInput 的 nativeScreen.safeArea 转换一致）：
        // 面板被夹进安全区，浮球拖动也夹进安全区。
        layout.Resize(1280f, 720f, 60f, 20f, 1200f, 680f);
        Checks.Check(layout.PanelX >= 60f - 1e-3f && layout.PanelX + layout.PanelWidth <= 1200f + 1e-3f,
            "panel is clipped into the safe-area x bounds");
        Checks.Check(layout.PanelY >= 20f - 1e-3f && layout.PanelY + layout.PanelHeight <= 680f + 1e-3f,
            "panel is clipped into the safe-area y bounds");
        Checks.Check(layout.Begin(layout.X, layout.Y), "ball press starts inside the ball");
        layout.Move(-1000f, -1000f);
        layout.End(-1000f, -1000f);
        Checks.Check(layout.X >= 60f + layout.TouchSize / 2f - 1e-3f, "ball snap keeps the left safe inset");
        Checks.Check(layout.Y >= 20f + layout.TouchSize / 2f - 1e-3f, "ball snap keeps the top safe inset");
        // 球优先：球与面板重叠时球仍独占重叠点（PanelX 随拖动后的 X 重新计算，探测点在真实重叠区）。
        layout.Resize(1280f, 720f);
        layout.Expanded = true;
        Checks.Check(layout.Begin(layout.X, layout.Y), "ball press for the overlap probe");
        layout.Move(layout.X + 100f, layout.Y);
        float overlapX = layout.X + layout.Diameter / 2f + 5f * layout.Scale + 1f;
        Checks.Check(layout.HitBall(overlapX, layout.Y), "a ball beside its panel still owns the overlap point");
        Checks.Check(layout.HitPanel(overlapX, layout.Y), "the touch filter still covers the panel under the orb");
        Checks.Check(!layout.HitPanelBody(overlapX, layout.Y), "the panel gesture refuses orb-owned points (orb priority)");
        layout.Cancel();
        // 极小屏/小安全区：外框与视口都留在边界内，内容几何不为负（Draw 与 Hit 同界）。
        var tiny = new FloatLayout();
        tiny.Resize(100f, 40f);
        Checks.Check(tiny.PanelX >= -1e-3f && tiny.PanelX + tiny.PanelWidth <= 100f + 1e-3f
            && tiny.PanelY >= -1e-3f && tiny.PanelY + tiny.PanelHeight <= 40f + 1e-3f,
            "a tiny screen keeps the outer panel inside the screen bounds");
        Checks.Check(tiny.ContentWidth >= 0f && tiny.ContentHeight >= 0f, "degenerate screens yield non-negative content metrics");
        Checks.Check(tiny.ContentHeight == 0f && tiny.FooterHeight == 0f, "a screen too short for the chrome reports no content viewport");
        tiny.Resize(100f, 40f, 2f, 2f, 98f, 38f);
        Checks.Check(tiny.PanelX >= 2f - 1e-3f && tiny.PanelX + tiny.PanelWidth <= 98f + 1e-3f
            && tiny.PanelY >= 2f - 1e-3f && tiny.PanelY + tiny.PanelHeight <= 38f + 1e-3f,
            "small safe-area bounds keep the outer panel inside the safe rect");
        Checks.Check(tiny.ContentX >= tiny.PanelX - 1e-3f && tiny.ContentX <= tiny.PanelX + tiny.PanelWidth + 1e-3f
            && tiny.ContentY >= tiny.PanelY - 1e-3f && tiny.ContentY <= tiny.PanelY + tiny.PanelHeight + 1e-3f
            && tiny.ContentX + tiny.ContentWidth <= tiny.PanelX + tiny.PanelWidth + 1e-3f
            && tiny.ContentY + tiny.ContentHeight <= tiny.PanelY + tiny.PanelHeight + 1e-3f,
            "degenerate screens keep the content viewport a subset of the outer panel");
        var cramped = new FloatLayout();
        cramped.Resize(100f, 40f);
        Checks.Check(cramped.ContentX >= cramped.PanelX - 1e-3f && cramped.ContentX <= cramped.PanelX + cramped.PanelWidth + 1e-3f
            && cramped.ContentY <= cramped.PanelY + cramped.PanelHeight + 1e-3f,
            "a tiny screen keeps the viewport origin inside the outer panel");
    }

    private static void RoleScaleStoreChecks()
    {
        const string worker = "worker.greece", knight = "knight.medieval", deer = "animal.deer", dog = "pet.dog";
        Checks.Check(RoleScaleCatalog.Entries.Select(entry => entry.Key).Distinct(StringComparer.Ordinal).Count()
            == RoleScaleCatalog.Entries.Count, "role scale catalog keys are unique");
        Checks.Check(RoleScaleCatalog.Find(worker) is { } entry && entry.IsVisible(5) && !entry.IsVisible(0)
            && entry.DefaultForWorld(5) == 1.075f && entry.DefaultForWorld(0) == 1f,
            "role scale catalog supplies world visibility and calibrated defaults");
        Checks.Check(RoleScaleCatalog.Entries.Select(entry => entry.Group).Distinct().Count() == 6
            && RoleScaleCatalog.Step == .025f, "role scale catalog covers all six groups with a 0.025 step");

        var directory = Directory.CreateTempSubdirectory("ohmymods-role-scales-");
        try
        {
            string path = Path.Combine(directory.FullName, "KingdomEnhancedMod", "role-scales.v1.json");
            var store = new RoleScaleStore(path);
            Checks.Check(store.LoadError == null && !store.Dirty && !store.HasOverrides && !store.TryGet(worker, out _),
                "a missing role scale file loads with all defaults");
            Checks.Check(!store.Set("unknown", 1f) && !store.Set(worker, float.NaN) && !store.Dirty,
                "invalid role scale writes leave the store clean");
            Checks.Check(store.Set(worker, 1.013f) && store.TryGet(worker, out float y) && y == 1.025f
                && !store.Set(worker, 1.024f) && store.HasOverrides && store.Dirty,
                "role scale Set aligns to the nearest step and rejects a no-op");
            Checks.Check(store.Set(knight, 2f) && store.TryGet(knight, out y) && y == RoleScaleCatalog.Max
                && store.Set(deer, .1f) && store.TryGet(deer, out y) && y == RoleScaleCatalog.Min,
                "role scale Set clamps values to both bounds");

            store.Save();
            var loaded = new RoleScaleStore(path);
            Checks.Check(!store.Dirty && !loaded.Dirty && loaded.LoadError == null
                && loaded.TryGet(worker, out y) && y == 1.025f
                && loaded.TryGet(knight, out y) && y == RoleScaleCatalog.Max
                && loaded.TryGet(deer, out y) && y == RoleScaleCatalog.Min,
                "role scale overrides persist and reload on the same grid");
            Checks.Check(loaded.Reset(worker) && !loaded.TryGet(worker, out _) && !loaded.Reset(worker)
                && loaded.Dirty && loaded.HasOverrides, "reset removes only the specified role scale");
            loaded.Save();
            loaded = new RoleScaleStore(path);
            Checks.Check(!loaded.TryGet(worker, out _) && loaded.TryGet(knight, out _)
                && loaded.TryGet(deer, out _), "saving a reset preserves the other persisted overrides");
            Checks.Check(loaded.ResetAll() && !loaded.HasOverrides && loaded.Dirty && !loaded.ResetAll(),
                "reset all clears the remaining role scales");
            loaded.Save();
            Checks.Check(!loaded.Dirty && !new RoleScaleStore(path).HasOverrides,
                "reset all persists as an empty store");

            File.WriteAllText(path, "{\"summon.ghost_greece\":1.225,\"summon.ghost_archer_greece\":1.325,\"animal.deer\":0.1,\"pet.dog\":1.601}");
            loaded = new RoleScaleStore(path);
            Checks.Check(loaded.TryGet("summon.ghost_knight_greece", out y) && y == 1.225f
                && loaded.TryGet("summon.ghost_archer_greece", out y) && y == 1.325f
                && loaded.TryGet(deer, out y) && y == RoleScaleCatalog.Min
                && loaded.TryGet(dog, out y) && y == RoleScaleCatalog.Max,
                "role scale reload normalizes old values and preserves explicit split ghost roles");
        }
        finally { directory.Delete(recursive: true); }
    }

    private static void PetProtectionPreferenceChecks()
    {
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/PetGuardEnabled default=False"),
            "the real protection entry defaults OFF even with the old four-key cfg");
        Checks.Check(!Config.PetGuardEnabled.Value, "loading does not enable protection implicitly");
        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        Config.TogglePetGuard();
        Checks.Check(Config.PetGuardEnabled.Value, "protection toggles ON");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == saves + 1, "protection ON saves once");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_PET_PROTECTION enabled=True recovery=true",
            "the log reflects both protection and automatic recovery");
        Config.TogglePetGuard();
        Checks.Check(!Config.PetGuardEnabled.Value, "protection toggles OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == saves + 2, "protection OFF saves once");
    }

    private static void CombatParameterPreferenceChecks()
    {
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/CrownStealerSlowdownEnabled default=False")
            && MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/KnightRecruitRangeEnabled default=False"),
            "both parameter entries are real default-OFF preferences with old configs");
        Checks.Check(!Config.CrownStealerSlowdownEnabled.Value && !Config.KnightRecruitRangeEnabled.Value,
            "loading keeps both parameter features OFF");
        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        Config.ToggleCrownStealerSlowdown();
        Checks.Check(Config.CrownStealerSlowdownEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 1,
            "crown ON flips its entry and saves once");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_COMBAT_PARAMETER feature=crownSlowdown enabled=True",
            "crown ON log identifies the actual setting");
        Config.ToggleCrownStealerSlowdown();
        Checks.Check(!Config.CrownStealerSlowdownEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 2,
            "crown OFF flips its entry and saves once");
        Config.ToggleKnightRecruitRange();
        Checks.Check(Config.KnightRecruitRangeEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 3,
            "knight ON flips its entry and saves once");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_COMBAT_PARAMETER feature=knightRecruitRange enabled=True",
            "knight ON log identifies the actual setting");
        Config.ToggleKnightRecruitRange();
        Checks.Check(!Config.KnightRecruitRangeEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 4,
            "knight OFF flips its entry and saves once");
    }

    private static void RoleScalePreferenceChecks(bool seeded)
    {
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/RoleScaleEnabled default=False"),
            "role registration preference is a real default-OFF entry");
        Checks.Check(Config.RoleScaleEnabled.Value == seeded, "role choice loads once, missing old key stays OFF");
        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        bool cats = Config.FarmCatsEnabled.Value, master = Config.Enabled.Value;
        Config.ToggleRoleScale();
        Checks.Check(Config.RoleScaleEnabled.Value == !seeded && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 1,
            "role next-launch choice flips and saves once");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_ROLE_SCALE_NEXT_LAUNCH enabled=" + !seeded,
            "role toggle log explicitly states next-launch scope");
        Config.ToggleRoleScale();
        Checks.Check(Config.RoleScaleEnabled.Value == seeded && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 2,
            "second role choice restores its entry and saves once");
        Checks.Check(Config.FarmCatsEnabled.Value == cats && Config.Enabled.Value == master
            && !Config.CrownStealerSlowdownEnabled.Value && !Config.KnightRecruitRangeEnabled.Value && !Config.PetGuardEnabled.Value,
            "role choice leaves shared scope gate, cats, pets and combat flags untouched");
    }

    private static void WallEngineerPreferenceChecks(bool seeded)
    {
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/WallEngineerEnabled default=False")
            && Config.WallEngineerEnabled.Value == seeded, "wall feature is a real missing-key default-OFF preference");
        var previous = new System.Collections.Generic.Dictionary<System.Reflection.FieldInfo, object>();
        foreach (var field in typeof(Config).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic))
        {
            if (field.Name == "WallEngineerEnabled" || !field.FieldType.Name.StartsWith("MelonPreferences_Entry`")) continue;
            previous[field] = field.FieldType.GetField("Value", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).GetValue(field.GetValue(null));
        }
        Checks.Check(previous.Count == 119, "all other 119 preference values are captured before the wall toggle");
        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        bool master = Config.Enabled.Value;
        Config.ToggleWallEngineer();
        Checks.Check(Config.WallEngineerEnabled.Value == !seeded && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 1,
            "wall ON saves once and flips the real entry");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WALL_ENGINEERS enabled=" + !seeded, "wall toggle identifies the real feature");
        Config.ToggleWallEngineer();
        Checks.Check(Config.WallEngineerEnabled.Value == seeded && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 2,
            "wall OFF saves once and restores the choice");
        foreach (var pair in previous)
            Checks.Check(object.Equals(pair.Value, pair.Key.FieldType.GetField("Value", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).GetValue(pair.Key.GetValue(null))),
                "wall toggle preserves old preference " + pair.Key.Name);
        Checks.Check(Config.Enabled.Value == master, "wall toggle preserves the session master flag");
    }

    private static void TargetFrameRateChecks()
    {
        Checks.Check(Config.TargetFrameRate.Value == 60 && Config.DefaultTargetFrameRate == 60
            && Config.TargetFrameRateOptions.SequenceEqual(new[] { 60, 90, 120 })
            && MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/TargetFrameRate default=60"),
            "frame rate declares a local 60 FPS default and three options");
        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        var callbacks = new List<int>();
        Config.SetTargetFrameRateCallback(fps =>
        {
            callbacks.Add(fps);
            Checks.Check(Config.TargetFrameRate.Value == fps && MelonLoader.MelonPreferencesStub.SaveCalls == saves + callbacks.Count,
                "frame rate callback fires after saving the selected setting");
        });
        foreach (int fps in new[] { 90, 120, 60 })
        {
            Config.CycleTargetFrameRate();
            Checks.Check(Config.TargetFrameRate.Value == fps, "frame rate cycles to " + fps);
        }
        Config.SetTargetFrameRateCallback(null);
        Checks.Check(callbacks.SequenceEqual(new[] { 90, 120, 60 }), "frame rate callback sequence");
        foreach (int invalid in new[] { 0, -1, 144, 30 })
        {
            int warnings = MelonLoader.MelonLogger.WarningCalls;
            Checks.Check(Config.SanitizeTargetFrameRate(invalid) == 60
                && MelonLoader.MelonLogger.WarningCalls == warnings + 1
                && MelonLoader.MelonLogger.LastWarning.Contains("entry=TargetFrameRate"),
                "invalid frame rate " + invalid + " warns and falls back to 60");
        }
        Checks.Check(Config.FormatTargetFrameRate(60) == "60 FPS（默认）"
            && Config.FormatTargetFrameRate(90) == "90 FPS" && Config.FormatTargetFrameRate(120) == "120 FPS",
            "frame rate labels");
        int deviceSaves = 0;
        Config.SaveInterceptor = _ => throw new InvalidOperationException("device rate must bypass the world save");
        Config.DeviceSaveInterceptor = category => { category.SaveToFile(false); deviceSaves++; };
        Config.CycleTargetFrameRate();
        Checks.Check(deviceSaves == 1 && Config.TargetFrameRate.Value == 90
            && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 4, "device save is routed independently of world interception");
        Config.SaveInterceptor = null;
        Config.DeviceSaveInterceptor = null;
        Config.CycleTargetFrameRate();
        Config.CycleTargetFrameRate();

        string android = Path.Combine(Checks.RepositoryRoot(), "android");
        string panel = File.ReadAllText(Path.Combine(android, "MobileModPanel.cs"));
        string probe = File.ReadAllText(Path.Combine(android, "Probe.cs"));
        Checks.Check(panel.Contains("帧率上限") && panel.Contains("ModConfig.CycleTargetFrameRate")
            && panel.Contains("ModConfig.FormatTargetFrameRate"), "root panel exposes the frame rate cycle");
        foreach (string hud in new[] { "PatchUI_MobileCalendarHud.cs", "PatchUI_MobilePopulationHud.cs" })
            Checks.Check(File.ReadAllText(Path.Combine(android, hud)).Contains("if (Event.current == null || Event.current.type != EventType.Repaint) return;"),
                hud + " only draws on Repaint");
        Checks.Check(probe.Contains("Application.targetFrameRate = safeFps") && !probe.Contains("QualitySettings.vSyncCount")
            && probe.Contains("SetTargetFrameRateCallback(ApplyTargetFrameRate)")
            && probe.Contains("SetTargetFrameRateCallback(null)"), "probe applies the configured frame rate and cleans up callback");
        Checks.Check(!probe.Contains("0.0.30") && probe.Split("ProbeBuildInfo.Version").Length - 1 == 2,
            "probe uses generated build version for both markers");
    }

    private static void ConfigChecks(int? seededSpeed, float? seededEnemyCount, float? seededEnemyTimeline, bool oldCfg, bool seededFastBuild, float? seededCooldown, bool seededBoat, float? seededMap, float? seededStaffCooldown, bool seedForest, bool seedRoleScale)
    {
        int expectedWarnings = (seededEnemyCount.HasValue && !IsFinite(seededEnemyCount.Value) ? 1 : 0)
            + (seededEnemyTimeline.HasValue && !IsFinite(seededEnemyTimeline.Value) ? 1 : 0)
            + (seededCooldown.HasValue && !IsFinite(seededCooldown.Value) ? 1 : 0)
            + (seededStaffCooldown.HasValue && !IsFinite(seededStaffCooldown.Value) ? 1 : 0)
            + (seededMap.HasValue && !IsFinite(seededMap.Value) ? 1 : 0)
            + WorldLayoutPreferenceChecks.NonFiniteSeeds
            + ProfessionPreferenceChecks.NonFiniteSeeds;
        Config.Initialize();

        ProfessionPreferenceChecks.AfterInitialize(oldCfg);
        EconomyMenuChecks.AfterInitialize();
        Checks.Check(Config.ShowPopulationHud.Value, "fresh population HUD defaults on");
        ProfessionPreferenceChecks.CheckSidedTargets(EconomyMenuChecks.TargetsSeeded
            ? new[] { 0, 0, 199, 199, 42, 42, 12, 12 }
            : new[] { 15, 15, 15, 15, 15, 15, 12, 12 }, 1);
        Checks.Check(Config.Enabled.Value, "session master switch defaults ON and is not persisted");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Count == 121, "Initialize creates 121 real entries, with no persisted master switch");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/SpeedMultiplier default=1"), "SpeedMultiplier is declared with default 1 in the OhMyMods.Android category");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/InfiniteSteedStamina default=False"), "InfiniteSteedStamina is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/HoldPurchaseEnabled default=False"), "HoldPurchaseEnabled is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/CalendarEnabled default=False"), "CalendarEnabled is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/EnemyCountMultiplier default=1"), "EnemyCountMultiplier is declared with default 1");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/EnemyTimelineSpeed default=1"), "EnemyTimelineSpeed is declared with default 1");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/EnemyDoubleHealth default=False"), "EnemyDoubleHealth is declared with default OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/GreedGrowBossEnabled default=False"), "GreedGrowBossEnabled defaults OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/GreedGrowBossStartDay default=10"), "GreedGrowBossStartDay defaults to 10");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/GreedGrowBossMaxChancePercent default=5"), "GreedGrowBossMaxChancePercent defaults to five");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/GreedHurlerEnabled default=True")
            && Config.GreedHurlerEnabled.Value, "Greed Hurler defaults ON");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/GreedHurlerStartDay default=15")
            && Config.GreedHurlerStartDay.Value == 15, "Greed Hurler defaults to day 15");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/FarmCatsEnabled default=False"), "FarmCatsEnabled is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/FastBuild default=False"), "FastBuild is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/SteedCooldownMultiplier default=1"), "SteedCooldownMultiplier is declared with default 1");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/StaffCooldownMultiplier default=1"), "StaffCooldownMultiplier is declared with default 1");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/BoatCapacityEnabled default=False"), "BoatCapacityEnabled is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/MapSizeMultiplier default=1"), "MapSizeMultiplier is declared with default 1");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/FastForestRecedeEnabled default=False"), "FastForestRecedeEnabled is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/DeerPopulationEnabled default=False"), "DeerPopulationEnabled is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/DenseThicketsEnabled default=False"), "DenseThicketsEnabled is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/NightDepartureEnabled default=False"), "NightDepartureEnabled is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/PopulationEnabled default=False"), "PopulationEnabled is declared OFF");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/BeggarCampCapacity default=4"), "BeggarCampCapacity is declared with the PC default 4");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/BeggarSpawnIntervalSeconds default=120"), "BeggarSpawnIntervalSeconds is declared with the PC default 120");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/NonNorseWorkerSpeedEnabled default=True")
            && Config.NonNorseWorkerSpeedEnabled.Value, "missing NonNorseWorkerSpeedEnabled defaults ON");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/NorsePeasantSpeedEnabled default=True")
            && Config.NorsePeasantSpeedEnabled.Value, "missing NorsePeasantSpeedEnabled defaults ON");
        Checks.Check(!Config.NightDepartureEnabled.Value, "NightDepartureEnabled missing key defaults OFF without save");
        Checks.Check(!Config.PopulationEnabled.Value && Config.BeggarCampCapacity.Value == 4
            && Config.BeggarSpawnIntervalSeconds.Value == 120,
            "missing population keys default to the PC gate OFF with capacity 4 and interval 120 without save");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == 1, "Initialize saves the new sided migration marker once");
        Checks.Check(MelonLoader.MelonLogger.WarningCalls == expectedWarnings, "the load boundary warns exactly once per non-finite seeded multiplier");

        float expectedEnemyCount = seededEnemyCount.HasValue ? ExpectedMultiplier(seededEnemyCount.Value) : 1f;
        float expectedEnemyTimeline = seededEnemyTimeline.HasValue ? ExpectedMultiplier(seededEnemyTimeline.Value) : 1f;
        float expectedCooldown = seededCooldown.HasValue ? ExpectedCooldown(seededCooldown.Value) : 1f;
        float expectedStaffCooldown = seededStaffCooldown.HasValue ? ExpectedCooldown(seededStaffCooldown.Value) : 1f;
        float expectedMap = seededMap.HasValue ? ExpectedMultiplier(seededMap.Value) : 1f;
        string expectedFastBuild = seededFastBuild ? "True" : "False";
        string expectedBoat = seededBoat ? "True" : "False";
        string expectedForest = seedForest ? "True" : "False";

        bool seeded = seededSpeed.HasValue || seededEnemyCount.HasValue || seededEnemyTimeline.HasValue || oldCfg || seededFastBuild || seededCooldown.HasValue || seededBoat || seededMap.HasValue || seededStaffCooldown.HasValue || seedForest || seedRoleScale;
        if (seeded)
        {
            float expectedSpeed = seededSpeed.HasValue ? Math.Clamp(seededSpeed.Value, 1f, 5f) : (oldCfg ? 3f : 1f);
            Checks.Check(Config.SpeedMultiplier.Value == expectedSpeed, "load boundary yields speed " + expectedSpeed + "x");
            Checks.Check(Config.EnemyCountMultiplier.Value == expectedEnemyCount,
                "EnemyCountMultiplier is " + Describe(expectedEnemyCount) + "x after the load boundary");
            Checks.Check(Config.EnemyTimelineSpeed.Value == expectedEnemyTimeline,
                "EnemyTimelineSpeed is " + Describe(expectedEnemyTimeline) + "x after the load boundary");
            Checks.Check(Config.InfiniteSteedStamina.Value == oldCfg && Config.HoldPurchaseEnabled.Value == oldCfg && Config.CalendarEnabled.Value == oldCfg,
                "the four original entries keep absorbing a pre-existing cfg");
            Checks.Check(!Config.FarmCatsEnabled.Value, "a cfg without the new keys keeps FarmCats OFF");
            Checks.Check(Config.FastBuild.Value == seededFastBuild,
                seededFastBuild ? "a seeded FastBuild key loads ON at the load boundary" : "a cfg without the FastBuild key keeps FastBuild OFF");
            Checks.Check(Config.SteedCooldownMultiplier.Value == expectedCooldown,
                "SteedCooldownMultiplier is " + Describe(expectedCooldown) + "x after the load boundary (0.2..1 clamp, non-finite fallback 1)");
            Checks.Check(Config.StaffCooldownMultiplier.Value == expectedStaffCooldown,
                "StaffCooldownMultiplier is " + Describe(expectedStaffCooldown) + "x after the load boundary (0.2..1 clamp, non-finite fallback 1)");
            Checks.Check(Config.BoatCapacityEnabled.Value == seededBoat,
                seededBoat ? "a seeded BoatCapacityEnabled key loads ON at the load boundary" : "a cfg without the BoatCapacityEnabled key keeps it OFF");
            Checks.Check(Config.FastForestRecedeEnabled.Value == seedForest,
                seedForest ? "a seeded FastForestRecede key loads ON at the load boundary" : "a cfg without the FastForestRecede key keeps it OFF");
            Checks.Check(!Config.DeerPopulationEnabled.Value,
                "a cfg without the DeerPopulation key keeps it OFF at the load boundary (no apply callback, load does not save)");
            Checks.Check(!Config.DenseThicketsEnabled.Value,
                "a cfg without the DenseThickets key keeps it OFF at the load boundary (no apply callback, load does not save)");
            Checks.Check(Config.MapSizeMultiplier.Value == expectedMap,
                "MapSizeMultiplier is " + Describe(expectedMap) + "x after the load boundary (1..5 clamp, non-finite fallback 1)");
            Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == 1, "load-boundary clamps add no saves beyond sided migration");
            Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_SETTINGS_READY category=OhMyMods.Android speed=" + expectedSpeed.ToString("0.0", CultureInfo.InvariantCulture)
                + " stamina=" + oldCfg + " hold=" + oldCfg + " petGuard=False crownSlowdown=False knightRecruitRange=False roleScaleNextLaunch=" + seedRoleScale + " wallEngineers=" + Config.WallEngineerEnabled.Value + " worldLayoutNextLaunch=" + Config.WorldLayoutEnabled.Value + " towerSpots=" + Config.TowerSpotMultiplier.Value + " wallSpots=" + Config.WallSpotMultiplier.Value + " calendar=" + oldCfg
                + " enemyCount=" + expectedEnemyCount + " growth=" + expectedEnemyTimeline + " cats=False fastBuild=" + expectedFastBuild
                + " cooldown=" + expectedCooldown + " boat=" + expectedBoat + " map=" + expectedMap
                + " staff=" + expectedStaffCooldown + " forestRecede=" + expectedForest
                + " deerPopulation=False denseThickets=False nightDeparture=False"
                + " population=False capacity=4 interval=120 gemChestBonus=" + EconomyMenuChecks.ExpectedGemChestBonus
                + " autoTax=" + EconomyMenuChecks.ExpectedAutoTax + " zhuge=True coinCourier=" + ProfessionPreferenceChecks.ExpectedCoinCourierEnabled
                + ProfessionPreferenceChecks.ExpectedHermesHeadwearReadySuffix + " crossWorldMounts=False populationHud=True farmPasture=True targetFps=60",
                "cold-start ready line reports the effective values");
            if (seededEnemyCount == 4.5f && seededEnemyTimeline == 4.5f)
            {
                int fractionalSaves = MelonLoader.MelonPreferencesStub.SaveCalls;
                Config.CycleEnemyCount();
                Checks.Check(Config.EnemyCountMultiplier.Value == 5f, "cycling 4.5 steps to 5x instead of 5.5x");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++fractionalSaves, "4.5->5 saves exactly once");
                Config.CycleEnemyCount();
                Checks.Check(Config.EnemyCountMultiplier.Value == 1f, "cycling 5 wraps to 1x");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++fractionalSaves, "5->1 saves exactly once");
                Config.CycleEnemyTimeline();
                Checks.Check(Config.EnemyTimelineSpeed.Value == 5f, "cycling a 4.5 timeline steps to 5x instead of 5.5x");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++fractionalSaves, "4.5->5 timeline saves exactly once");
                Config.CycleEnemyTimeline();
                Checks.Check(Config.EnemyTimelineSpeed.Value == 1f, "cycling the timeline 5 wraps to 1x");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++fractionalSaves, "timeline 5->1 saves exactly once");
            }
            if (seededCooldown.HasValue && seededCooldown.Value == 0.5f)
            {
                int cooldownSaves = MelonLoader.MelonPreferencesStub.SaveCalls;
                Config.CycleSteedCooldown();
                Checks.Check(Config.SteedCooldownMultiplier.Value == 0.4f, "cycling a loaded 0.5 cooldown multiplier selects the next lower 20% step (0.4x)");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == cooldownSaves + 1, "0.5->0.4 saves exactly once");
            }
            if (seededStaffCooldown.HasValue && seededStaffCooldown.Value == 0.5f)
            {
                int staffCooldownSaves = MelonLoader.MelonPreferencesStub.SaveCalls;
                Config.CycleStaffCooldown();
                Checks.Check(Config.StaffCooldownMultiplier.Value == 0.4f, "cycling a loaded 0.5 staff multiplier selects the next lower 20% step (0.4x)");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == staffCooldownSaves + 1, "staff 0.5->0.4 saves exactly once");
            }
            if (seededBoat)
            {
                int boatSaves = MelonLoader.MelonPreferencesStub.SaveCalls;
                Config.ToggleBoatCapacity();
                Checks.Check(!Config.BoatCapacityEnabled.Value, "toggling the loaded ON boat-capacity switch turns it OFF");
                Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_BOAT_CAPACITY enabled=False", "the boat-capacity toggle logs the switch state");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == boatSaves + 1, "one boat-capacity toggle saves exactly once");
            }
            if (seededMap == 4.5f)
            {
                int mapSaves = MelonLoader.MelonPreferencesStub.SaveCalls;
                Config.CycleMapSize();
                Checks.Check(Config.MapSizeMultiplier.Value == 5f, "cycling a 4.5 map length steps to 5x instead of 5.5x");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == mapSaves + 1, "map length 4.5->5 saves exactly once");
                Config.CycleMapSize();
                Checks.Check(Config.MapSizeMultiplier.Value == 1f, "cycling the map length 5 wraps to 1x");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == mapSaves + 2, "map length 5->1 saves exactly once");
            }
            if (seedForest)
            {
                int forestSaves = MelonLoader.MelonPreferencesStub.SaveCalls;
                Config.ToggleFastForestRecede();
                Checks.Check(!Config.FastForestRecedeEnabled.Value, "toggling the loaded ON fast-forest switch turns it OFF");
                Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_FAST_FOREST_RECEDE enabled=False", "the fast-forest toggle logs the switch state");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == forestSaves + 1, "one fast-forest toggle saves exactly once");
            }
            return;
        }

        Checks.Check(Config.SpeedMultiplier.Value == 1f, "speed multiplier defaults to 1.0x");
        Checks.Check(Config.EnemyCountMultiplier.Value == 1f && Config.EnemyTimelineSpeed.Value == 1f, "enemy multipliers default to 1x");
        Checks.Check(Config.SteedCooldownMultiplier.Value == 1f, "steed cooldown multiplier defaults to 1x");
        Checks.Check(Config.StaffCooldownMultiplier.Value == 1f, "staff base cooldown multiplier defaults to 1x");
        Checks.Check(Config.MapSizeMultiplier.Value == 1f, "map length multiplier defaults to 1x (native layout)");
        Checks.Check(!Config.InfiniteSteedStamina.Value
            && !Config.HoldPurchaseEnabled.Value
            && !Config.CalendarEnabled.Value
            && !Config.FarmCatsEnabled.Value
            && !Config.FastBuild.Value
            && !Config.BoatCapacityEnabled.Value
            && !Config.FastForestRecedeEnabled.Value
            && !Config.DeerPopulationEnabled.Value
            && !Config.DenseThicketsEnabled.Value && !Config.NightDepartureEnabled.Value, "qol switches, FarmCats, FastBuild, BoatCapacity, FastForestRecede, DeerPopulation and DenseThickets default OFF");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_SETTINGS_READY category=OhMyMods.Android speed=1.0 stamina=False hold=False petGuard=False crownSlowdown=False knightRecruitRange=False roleScaleNextLaunch=False wallEngineers=" + Config.WallEngineerEnabled.Value + " worldLayoutNextLaunch=" + Config.WorldLayoutEnabled.Value + " towerSpots=" + Config.TowerSpotMultiplier.Value + " wallSpots=" + Config.WallSpotMultiplier.Value + " calendar=False enemyCount=1 growth=1 cats=False fastBuild=False cooldown=1 boat=False map=1 staff=1 forestRecede=False deerPopulation=False denseThickets=False nightDeparture=False"
            + " population=False capacity=4 interval=120 gemChestBonus=" + EconomyMenuChecks.ExpectedGemChestBonus
            + " autoTax=" + EconomyMenuChecks.ExpectedAutoTax + " zhuge=True coinCourier=" + ProfessionPreferenceChecks.ExpectedCoinCourierEnabled
            + ProfessionPreferenceChecks.ExpectedHermesHeadwearReadySuffix + " crossWorldMounts=False populationHud=True farmPasture=True targetFps=60",
            "cold-start ready line reports the effective values");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == 1, "reading defaults adds no saves beyond sided migration");

        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        int initialSaves = saves;
        Config.ToggleHold();
        Checks.Check(Config.HoldPurchaseEnabled.Value, "ToggleHold turns it ON");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_PLAYER_HOLD_PURCHASE enabled=True", "ToggleHold logs the switch state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleHold saves exactly once");
        Config.ToggleHold();
        Checks.Check(Config.HoldPurchaseEnabled.Value == false, "ToggleHold turns it OFF again");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "every toggle saves exactly once");

        Config.ToggleStamina();
        Checks.Check(Config.InfiniteSteedStamina.Value, "ToggleStamina turns it ON");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleStamina saves exactly once");

        foreach (float next in new[] { 1.5f, 2f, 2.5f, 3f, 3.5f, 4f, 4.5f, 5f, 1f })
        {
            Config.CycleSpeed();
            string display = next.ToString("0.0", CultureInfo.InvariantCulture);
            Checks.Check(Config.SpeedMultiplier.Value == next, "CycleSpeed advances to " + display + "x");
            Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleSpeed to " + display + "x saves exactly once");
            Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_PLAYER_SPEED multiplier=" + display,
                "CycleSpeed logs the new one-decimal multiplier");
        }

        Config.ToggleFarmCats();
        Checks.Check(Config.FarmCatsEnabled.Value, "ToggleFarmCats turns it ON");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_FARM_CATS enabled=True", "ToggleFarmCats logs the switch state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleFarmCats ON saves exactly once");
        Config.ToggleFarmCats();
        Checks.Check(Config.FarmCatsEnabled.Value == false, "ToggleFarmCats turns it OFF again");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_FARM_CATS enabled=False", "ToggleFarmCats logs the OFF state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleFarmCats OFF saves exactly once");

        Config.ToggleFastBuild();
        Checks.Check(Config.FastBuild.Value, "ToggleFastBuild turns it ON");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_FAST_BUILD enabled=True", "ToggleFastBuild logs the switch state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleFastBuild ON saves exactly once");
        Config.ToggleFastBuild();
        Checks.Check(Config.FastBuild.Value == false, "ToggleFastBuild turns it OFF again");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_FAST_BUILD enabled=False", "ToggleFastBuild logs the OFF state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleFastBuild OFF saves exactly once");

        Config.ToggleBoatCapacity();
        Checks.Check(Config.BoatCapacityEnabled.Value, "ToggleBoatCapacity turns it ON");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_BOAT_CAPACITY enabled=True", "ToggleBoatCapacity logs the switch state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleBoatCapacity ON saves exactly once");
        Config.ToggleBoatCapacity();
        Checks.Check(Config.BoatCapacityEnabled.Value == false, "ToggleBoatCapacity turns it OFF again");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_BOAT_CAPACITY enabled=False", "ToggleBoatCapacity logs the OFF state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleBoatCapacity OFF saves exactly once");

        Config.ToggleFastForestRecede();
        Checks.Check(Config.FastForestRecedeEnabled.Value, "ToggleFastForestRecede turns it ON");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_FAST_FOREST_RECEDE enabled=True", "ToggleFastForestRecede logs the switch state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleFastForestRecede ON saves exactly once");
        Config.ToggleFastForestRecede();
        Checks.Check(Config.FastForestRecedeEnabled.Value == false, "ToggleFastForestRecede turns it OFF again");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_FAST_FOREST_RECEDE enabled=False", "ToggleFastForestRecede logs the OFF state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleFastForestRecede OFF saves exactly once");

        Config.ToggleDeerPopulation();
        Checks.Check(Config.DeerPopulationEnabled.Value, "ToggleDeerPopulation turns it ON");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_DEER_POPULATION enabled=True", "ToggleDeerPopulation logs the switch state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleDeerPopulation ON saves exactly once");
        Config.ToggleDeerPopulation();
        Checks.Check(Config.DeerPopulationEnabled.Value == false, "ToggleDeerPopulation turns it OFF again");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_DEER_POPULATION enabled=False", "ToggleDeerPopulation logs the OFF state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleDeerPopulation OFF saves exactly once");

        for (int next = 2; next <= 5; next++)
        {
            Config.CycleEnemyCount();
            Checks.Check(Config.EnemyCountMultiplier.Value == next, "CycleEnemyCount advances to " + next + "x");
            Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleEnemyCount to " + next + "x saves exactly once");
        }
        Config.CycleEnemyCount();
        Checks.Check(Config.EnemyCountMultiplier.Value == 1, "CycleEnemyCount wraps back to 1x");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleEnemyCount wrap saves exactly once");

        for (int next = 2; next <= 5; next++)
        {
            Config.CycleEnemyTimeline();
            Checks.Check(Config.EnemyTimelineSpeed.Value == next, "CycleEnemyTimeline advances to " + next + "x");
            Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleEnemyTimeline to " + next + "x saves exactly once");
        }
        Config.CycleEnemyTimeline();
        Checks.Check(Config.EnemyTimelineSpeed.Value == 1, "CycleEnemyTimeline wraps back to 1x");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleEnemyTimeline wrap saves exactly once");

        Config.EnemyDoubleHealth.Value = false;
        Config.ToggleEnemyDoubleHealth();
        Checks.Check(Config.EnemyDoubleHealth.Value
            && MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_ENEMY_DOUBLE_HEALTH enabled=True"
            && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleEnemyDoubleHealth ON logs and saves once");
        Config.ToggleEnemyDoubleHealth();
        Checks.Check(!Config.EnemyDoubleHealth.Value
            && MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_ENEMY_DOUBLE_HEALTH enabled=False"
            && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleEnemyDoubleHealth OFF logs and saves once");

        Config.GreedGrowBossEnabled.Value = false;
        Config.ToggleGreedGrowBoss();
        Checks.Check(Config.GreedGrowBossEnabled.Value
            && MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_GREED_GROW_BOSS enabled=True"
            && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleGreedGrowBoss ON logs and saves once");
        Config.ToggleGreedGrowBoss();
        Checks.Check(!Config.GreedGrowBossEnabled.Value
            && MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_GREED_GROW_BOSS enabled=False"
            && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "ToggleGreedGrowBoss OFF logs and saves once");

        Config.GreedGrowBossStartDay.Value = 10;
        foreach (int next in new[] { 15, 20, 25, 30, 40, 50, 1, 5, 10 })
        {
            Config.CycleGreedGrowBossStartDay();
            Checks.Check(Config.GreedGrowBossStartDay.Value == next
                && MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_GREED_GROW_BOSS_START_DAY day=" + next
                && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleGreedGrowBossStartDay advances to " + next);
        }
        Config.GreedGrowBossStartDay.Value = 7;
        Config.CycleGreedGrowBossStartDay();
        Checks.Check(Config.GreedGrowBossStartDay.Value == 10
            && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleGreedGrowBossStartDay snaps intermediate 7 to 10");

        Config.GreedGrowBossMaxChancePercent.Value = 5;
        foreach (int next in new[] { 8, 10, 15, 20, 1, 2, 3, 5 })
        {
            Config.CycleGreedGrowBossMaxChance();
            Checks.Check(Config.GreedGrowBossMaxChancePercent.Value == next
                && MelonLoader.MelonLogger.LastMessage == "ANDROID_WORLD_GREED_GROW_BOSS_MAX_CHANCE percent=" + next
                && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleGreedGrowBossMaxChance advances to " + next);
        }
        Config.GreedGrowBossMaxChancePercent.Value = 4;
        Config.CycleGreedGrowBossMaxChance();
        Checks.Check(Config.GreedGrowBossMaxChancePercent.Value == 5
            && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleGreedGrowBossMaxChance snaps intermediate 4 to 5");

        foreach (float next in new[] { 0.8f, 0.6f, 0.4f, 0.2f, 1f })
        {
            Config.CycleSteedCooldown();
            Checks.Check(Config.SteedCooldownMultiplier.Value == next, "CycleSteedCooldown advances to " + next + "x");
            Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_PLAYER_STEED_COOLDOWN multiplier=" + next,
                "CycleSteedCooldown to " + next + "x logs the multiplier");
            Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleSteedCooldown to " + next + "x saves exactly once");
        }

        foreach (float next in new[] { 0.8f, 0.6f, 0.4f, 0.2f, 1f })
        {
            Config.CycleStaffCooldown();
            Checks.Check(Config.StaffCooldownMultiplier.Value == next, "CycleStaffCooldown advances to " + next + "x");
            Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_PLAYER_STAFF_COOLDOWN multiplier=" + next,
                "CycleStaffCooldown to " + next + "x logs the multiplier");
            Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleStaffCooldown to " + next + "x saves exactly once");
        }

        for (int next = 2; next <= 5; next++)
        {
            Config.CycleMapSize();
            Checks.Check(Config.MapSizeMultiplier.Value == next, "CycleMapSize advances to " + next + "x");
            Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleMapSize to " + next + "x saves exactly once");
        }
        Config.CycleMapSize();
        Checks.Check(Config.MapSizeMultiplier.Value == 1f, "CycleMapSize wraps back to 1x");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "CycleMapSize wrap saves exactly once");

        Config.TogglePopulation();
        Checks.Check(Config.PopulationEnabled.Value, "TogglePopulation turns the batch gate ON");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_POPULATION_ENABLED enabled=True", "TogglePopulation logs the switch state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "TogglePopulation ON saves exactly once");
        Config.TogglePopulation();
        Checks.Check(!Config.PopulationEnabled.Value, "TogglePopulation turns the batch gate OFF again");
        Checks.Check(MelonLoader.MelonLogger.LastMessage == "ANDROID_POPULATION_ENABLED enabled=False", "TogglePopulation logs the OFF state");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "TogglePopulation OFF saves exactly once");

        for (int next = 5; next <= 20; next++)
        {
            Config.CycleBeggarCampCapacity();
            Checks.Check(Config.BeggarCampCapacity.Value == next, "CycleBeggarCampCapacity advances to " + next);
            Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "camp capacity " + next + " saves exactly once");
        }
        Config.CycleBeggarCampCapacity();
        Checks.Check(Config.BeggarCampCapacity.Value == 1, "camp capacity wraps 20 -> 1");
        Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "camp capacity wrap 20->1 saves exactly once");

        foreach (int next in new[] { 60, 30, 10, 5, 1, 120 })
        {
            Config.CycleBeggarSpawnInterval();
            Checks.Check(Config.BeggarSpawnIntervalSeconds.Value == next, "CycleBeggarSpawnInterval steps to " + next + "s");
            Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "spawn interval " + next + "s saves exactly once");
        }

        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/ForeignMercenariesEnabled default=True")
            && Config.ForeignMercenariesEnabled.Value, "Foreign mercenaries defaults ON");
        Config.ToggleForeignMercenaries();
        Checks.Check(!Config.ForeignMercenariesEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves,
            "Foreign mercenaries toggles OFF and saves");
        Config.ToggleForeignMercenaries();
        Checks.Check(Config.ForeignMercenariesEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves,
            "Foreign mercenaries toggles ON and saves");
        Checks.Check(MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/CitizenSettlementEnabled default=True")
            && Config.CitizenSettlementEnabled.Value, "Citizen settlement defaults ON");
        Config.ToggleCitizenSettlement();
        Checks.Check(!Config.CitizenSettlementEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves,
            "Citizen settlement toggles OFF and saves");
        Config.ToggleCitizenSettlement();
        Checks.Check(Config.CitizenSettlementEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves,
            "Citizen settlement toggles ON and saves");
        Checks.Check(!Config.MetroOutpostEnabled.Value && MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/MetroOutpostEnabled default=False"), "Metro outpost defaults OFF");
        Config.ToggleMetroOutpost();
        Checks.Check(Config.MetroOutpostEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "Metro outpost toggles ON and saves");
        Config.ToggleMetroOutpost();
        Checks.Check(!Config.MetroOutpostEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "Metro outpost toggles OFF and saves");
        Checks.Check(Config.TradingPostCaravanEnabled.Value && MelonLoader.MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/TradingPostCaravanEnabled default=True"), "Trading post defaults ON");
        Config.ToggleTradingPostCaravan();
        Checks.Check(!Config.TradingPostCaravanEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "Trading post toggles OFF and saves");
        Config.ToggleTradingPostCaravan();
        Checks.Check(Config.TradingPostCaravanEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves, "Trading post toggles ON and saves");
        Config.ToggleGreedHurler();
        Checks.Check(!Config.GreedHurlerEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves,
            "Greed Hurler toggle OFF saves once");
        Config.ToggleGreedHurler();
        Checks.Check(Config.GreedHurlerEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves,
            "Greed Hurler toggle ON saves once");
        foreach (var (current, next) in new[] { (15, 20), (47, 50), (50, 1), (1, 5) })
        {
            Config.GreedHurlerStartDay.Value = current;
            Config.CycleGreedHurlerStartDay();
            Checks.Check(Config.GreedHurlerStartDay.Value == next && MelonLoader.MelonPreferencesStub.SaveCalls == ++saves,
                $"Greed Hurler day {current} advances to {next} and saves once");
        }

        Checks.Check(saves - initialSaves == 109, "109 setting actions produced 109 saves");
        WorkerSpeedToggleChecks();
    }

    private static void WorkerSpeedToggleChecks()
    {
        var refreshes = new List<(string Role, bool Enabled, int Saves)>();
        Config.SetWorkerSpeedCallbacks(
            () => refreshes.Add(("worker", Config.NonNorseWorkerSpeedEnabled.Value, MelonLoader.MelonPreferencesStub.SaveCalls)),
            () => refreshes.Add(("peasant", Config.NorsePeasantSpeedEnabled.Value, MelonLoader.MelonPreferencesStub.SaveCalls)));
        int saves = MelonLoader.MelonPreferencesStub.SaveCalls;
        foreach (bool enabled in new[] { false, true })
        {
            foreach (var (role, entry, toggle, log) in new (string, MelonLoader.MelonPreferences_Entry<bool>, Action, string)[]
            {
                ("worker", Config.NonNorseWorkerSpeedEnabled, Config.ToggleNonNorseWorkerSpeed, "ANDROID_POPULATION_NON_NORSE_WORKER_SPEED"),
                ("peasant", Config.NorsePeasantSpeedEnabled, Config.ToggleNorsePeasantSpeed, "ANDROID_POPULATION_NORSE_PEASANT_SPEED")
            })
            {
                int previousRefreshes = refreshes.Count;
                toggle();
                Checks.Check(entry.Value == enabled && MelonLoader.MelonLogger.LastMessage == log + " enabled=" + enabled,
                    role + " speed toggle flips and logs its own setting");
                Checks.Check(MelonLoader.MelonPreferencesStub.SaveCalls == ++saves
                    && refreshes.Count == previousRefreshes + 1 && refreshes[^1] == (role, enabled, saves),
                    role + " speed toggle saves once before calling only its own refresh");
            }
        }

        Config.SetWorkerSpeedCallbacks(() => throw new InvalidOperationException("worker refresh failed"), null);
        int warnings = MelonLoader.MelonLogger.WarningCalls;
        Config.ToggleNonNorseWorkerSpeed();
        Checks.Check(!Config.NonNorseWorkerSpeedEnabled.Value && MelonLoader.MelonPreferencesStub.SaveCalls == saves + 1
            && MelonLoader.MelonLogger.WarningCalls == warnings + 1, "a refresh failure is logged after the setting is saved");
        Config.SetWorkerSpeedCallbacks(null, null);
        Config.ToggleNonNorseWorkerSpeed();
    }

    private static float ExpectedMultiplier(float seeded)
        => IsFinite(seeded) ? Math.Clamp(seeded, 1f, 5f) : 1f;

    private static float ExpectedCooldown(float seeded)
        => IsFinite(seeded) ? Math.Clamp(seeded, 0.2f, 1f) : 1f;

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}

// 公共面板手势（纯逻辑）：点按恰好一个动作、任意方向位移 sticky 取消点击、cancel/release-outside
// 零动作、滚轮与拖拽共用同一 ScrollY、范围夹取、固定 chrome 按压取消点击但不滚动。
internal static class GestureChecks
{
    internal static void Run()
    {
        var g = new PanelGesture();
        int fired = 0;
        g.Begin(100f, 100f, 7, true, 10f);
        if (g.End(100f, 100f, 7, 1000f) == 7) fired++;
        Checks.Check(fired == 1, "a tap on the same tap rect fires exactly one action");
        Checks.Check(!g.Captured && !g.Moved, "the gesture is fully released after a tap");

        g.Begin(100f, 100f, 7, true, 10f);
        g.Move(100f, 70f, 1000f);
        Checks.Check(g.Moved && g.Scrolled, "a vertical drag past 10*scale becomes a scroll gesture");
        Checks.Check(Math.Abs(g.ScrollY - 30f) < 1e-3f, "the scroll follows the drag delta");
        g.Move(100f, 100f, 1000f);
        Checks.Check(g.End(100f, 100f, 7, 1000f) == -1, "dragging back to the origin still fires zero actions");
        Checks.Check(Math.Abs(g.ScrollY) < 1e-3f, "returning to the origin restores the clamped scroll position");

        g.Begin(100f, 100f, 7, true, 10f);
        g.Move(130f, 100f, 1000f);
        Checks.Check(g.Moved, "horizontal displacement past the threshold also cancels the tap");
        Checks.Check(Math.Abs(g.ScrollY) < 1e-3f, "horizontal movement never scrolls the content");
        Checks.Check(g.End(130f, 100f, 7, 1000f) == -1, "a horizontal drag fires nothing");

        g.Begin(100f, 100f, 7, true, 10f);
        Checks.Check(g.End(130f, 100f, 7, 1000f) == -1,
            "a release displaced past the threshold without any drag event fires nothing");
        g.Begin(100f, 100f, 7, true, 10f);
        Checks.Check(g.End(105f, 100f, 7, 1000f) == 7, "a release under the threshold stays a tap");

        g.Begin(100f, 100f, 7, true, 10f);
        Checks.Check(g.End(300f, 300f, -1, 1000f) == -1, "release outside every tap rect fires nothing");

        g.Begin(100f, 100f, 7, true, 10f);
        g.Cancel();
        Checks.Check(g.End(100f, 100f, 7, 1000f) == -1, "a cancelled press fires nothing");

        var w = new PanelGesture();
        w.Wheel(40f, 1000f);
        w.Begin(10f, 10f, -1, true, 10f);
        w.Move(10f, -10f, 1000f);
        Checks.Check(Math.Abs(w.ScrollY - 60f) < 1e-3f, "wheel and drag share one monotonic ScrollY");
        w.Move(10f, 0f, 1000f);
        w.Move(10f, -190f, 40f);
        Checks.Check(Math.Abs(w.ScrollY - 40f) < 1e-3f, "the shared scroll clamps at the measured content max");
        w.Wheel(-1000f, 40f);
        Checks.Check(Math.Abs(w.ScrollY) < 1e-3f, "the shared scroll clamps at the top");
        Checks.Check(w.End(10f, -190f, -1, 40f) == -1, "a scrolled content press fires nothing");

        g.Begin(100f, 100f, 9, false, 10f);
        g.Move(100f, 300f, 1000f);
        Checks.Check(g.Moved && !g.Scrolled && Math.Abs(g.ScrollY) < 1e-3f,
            "fixed chrome presses move-cancel but never scroll");
        Checks.Check(g.End(100f, 300f, 9, 1000f) == -1, "a moved chrome press fires nothing");
        g.Begin(100f, 100f, 9, false, 10f);
        Checks.Check(g.End(100f, 100f, 9, 1000f) == 9, "an unmoved chrome press releases as one action");

        // 帧末收束：内容收缩（无输入）也把唯一 ScrollY 收进新范围。
        var c = new PanelGesture();
        c.Wheel(40f, 1000f);
        c.ClampToMax(10f);
        Checks.Check(Math.Abs(c.ScrollY - 10f) < 1e-3f, "ClampToMax shrinks the shared ScrollY to the new content max");
        c.ClampToMax(0f);
        Checks.Check(Math.Abs(c.ScrollY) < 1e-3f, "ClampToMax(0) collapses the shared ScrollY with no input");
        c.Wheel(25f, 40f);
        c.ClampToMax(40f);
        Checks.Check(Math.Abs(c.ScrollY - 25f) < 1e-3f, "ClampToMax keeps a scroll already inside the range");

        // 按住卡片时滚轮：有效改变 ScrollY 必须先失效旧 pressedAction（sticky Moved）。
        var w2 = new PanelGesture();
        w2.Begin(50f, 50f, 6, true, 10f);
        w2.Wheel(30f, 1000f);
        Checks.Check(Math.Abs(w2.ScrollY - 30f) < 1e-3f, "an effective wheel updates the shared ScrollY while a press is held");
        Checks.Check(w2.Moved, "an effective wheel moves-cancels the held press");
        Checks.Check(w2.End(50f, 50f, 6, 1000f) == -1, "a held press cancelled by an effective wheel fires nothing on release");

        // 夹取后无有效改变：原点击保持。
        var w3 = new PanelGesture();
        w3.Begin(50f, 50f, 6, true, 10f);
        w3.Wheel(-30f, 1000f);
        Checks.Check(Math.Abs(w3.ScrollY) < 1e-3f && !w3.Moved, "a zero-effective wheel neither scrolls nor cancels");
        Checks.Check(w3.End(50f, 50f, 6, 1000f) == 6, "a zero-effective wheel keeps the held tap");

        // 无按住手势的滚轮：原滚动数学不变。
        var w4 = new PanelGesture();
        w4.Wheel(40f, 100f);
        Checks.Check(Math.Abs(w4.ScrollY - 40f) < 1e-3f && !w4.Moved, "an uncaptured wheel keeps the original scroll math");
    }
}

internal static class EnemyMathChecks
{
    internal static void Run()
    {
        // Session switch OFF: both prefixes must pass through untouched even with 2x configured.
        Config.EnemyCountMultiplier.Value = 2f;
        Config.EnemyTimelineSpeed.Value = 2f;
        Config.Enabled.Value = false;
        float disabledMultiplier = 1.5f;
        bool pass = EnemyPatch.AddEnemies_Prefix(ref disabledMultiplier);
        Checks.Check(pass && disabledMultiplier == 1.5f, "AddEnemies_Prefix passes the multiplier through while the session switch is OFF");
        int day = 3, multiplierDay = 4, daysOnIsland = 5;
        pass = EnemyPatch.GetEnemies_Prefix(ref day, ref multiplierDay, ref daysOnIsland);
        Checks.Check(pass && day == 3 && multiplierDay == 4 && daysOnIsland == 5, "GetEnemies_Prefix leaves the three day counts untouched while the session switch is OFF");
        Config.Enabled.Value = true;

        // 1x is the non-multiplier path.
        Config.EnemyCountMultiplier.Value = 1f;
        Config.EnemyTimelineSpeed.Value = 1f;
        float oneX = 1.5f;
        pass = EnemyPatch.AddEnemies_Prefix(ref oneX);
        Checks.Check(pass && oneX == 1.5f, "AddEnemies_Prefix leaves the multiplier untouched at 1x");
        day = 3; multiplierDay = 4; daysOnIsland = 5;
        pass = EnemyPatch.GetEnemies_Prefix(ref day, ref multiplierDay, ref daysOnIsland);
        Checks.Check(pass && day == 3 && multiplierDay == 4 && daysOnIsland == 5, "GetEnemies_Prefix leaves the day counts untouched at 1x");

        // 2x.
        Config.EnemyCountMultiplier.Value = 2f;
        float twoX = 1.5f;
        pass = EnemyPatch.AddEnemies_Prefix(ref twoX);
        Checks.Check(pass && twoX == 3f, "AddEnemies_Prefix doubles the multiplier at 2x and still runs the original");
        Config.EnemyTimelineSpeed.Value = 2f;
        day = 3; multiplierDay = 4; daysOnIsland = 5;
        pass = EnemyPatch.GetEnemies_Prefix(ref day, ref multiplierDay, ref daysOnIsland);
        Checks.Check(pass && day == 6 && multiplierDay == 8 && daysOnIsland == 10, "GetEnemies_Prefix scales all three day counts at 2x");

        // 5x is the load-boundary maximum.
        Config.EnemyCountMultiplier.Value = 5f;
        float fiveX = 1f;
        pass = EnemyPatch.AddEnemies_Prefix(ref fiveX);
        Checks.Check(pass && fiveX == 5f, "AddEnemies_Prefix scales by the 5x load-boundary maximum");
        Config.EnemyTimelineSpeed.Value = 5f;
        day = 1; multiplierDay = 2; daysOnIsland = 3;
        pass = EnemyPatch.GetEnemies_Prefix(ref day, ref multiplierDay, ref daysOnIsland);
        Checks.Check(pass && day == 5 && multiplierDay == 10 && daysOnIsland == 15, "GetEnemies_Prefix scales by the 5x load-boundary maximum");

        // Fractional 2.5x: Mathf.RoundToInt uses ties-to-even.
        Config.EnemyTimelineSpeed.Value = 2.5f;
        day = 1; multiplierDay = 2; daysOnIsland = 3;
        pass = EnemyPatch.GetEnemies_Prefix(ref day, ref multiplierDay, ref daysOnIsland);
        Checks.Check(pass && day == 2 && multiplierDay == 5 && daysOnIsland == 8, "GetEnemies_Prefix rounds 2.5 to 2 and 7.5 to 8 with ties-to-even");
        day = 5; multiplierDay = 5; daysOnIsland = 5;
        pass = EnemyPatch.GetEnemies_Prefix(ref day, ref multiplierDay, ref daysOnIsland);
        Checks.Check(pass && day == 12 && multiplierDay == 12 && daysOnIsland == 12, "12.5 rounds down to the even 12");

        Config.EnemyCountMultiplier.Value = 1f;
        Config.EnemyTimelineSpeed.Value = 1f;
    }
}

// Source-level registration contract for the Operator-owned Probe entry: the artifact metadata
// cannot show which native targets Probe patches, so the explicit staff registration is checked
// against the actual Probe.cs bytes (the 21 existing reported hook-count lines stay in place;
// the two new staff targets make 23 unique lines, with the nested type reported by its
// declared parent). This pins the Root entry, not worker source; the entry is frozen by hash in
// VerifyFrozenSources.
internal static class ProbeChecks
{
    internal static void Run()
    {
        string probePath = Path.Combine(Checks.RepositoryRoot(), "android", "Probe.cs");
        Checks.Check(File.Exists(probePath), "probe source present");
        if (!File.Exists(probePath)) return;
        string source = File.ReadAllText(probePath);
        Checks.Check(source.Contains("ANDROID_WALL_ENGINEER_HOOKS_INSTALLED sharedSource=true targets=13 addedUniqueTargets=12 hotToggle=true"), "wall registration reports the shared Apply target once");
        Checks.Check(source.Split("WallEngineerRuntime.Tick(Il2Cpp.Managers.Inst,Time.time)").Length - 1 == 1,
            "wall Tick uses the existing unfiltered driver and PC time source exactly once");
        Checks.Check(source.Contains("public void OnDestroy() { KingdomEnhancedMod.WallEngineerRuntime.Reset();"), "wall Reset uses the actual injected component exit");
        Checks.Check(!source.Contains("LogHookCounts(populationApply)"), "combined Apply handlers are logged once after complete wall registration");
        Checks.Check(source.Contains("version=\" + ProbeBuildInfo.Version + \" gameplay_features=")
            && source.Contains(",static_bestfit_font,heavy_shield_banner,worker_shield_pickup,population_hud,sided_restock,entity_update_dispatch,heavy_shield_native_key,raw_native_detours,knight_style_panel,world_config_profiles,norse_berserker_hermit\""),
            "probe appends norse_berserker_hermit to the current feature list");
        Checks.Check(source.Contains("\",role_scale_panel,worker_speed_combat,catapult_barrel_relocate,purse_counter,")
            && !source.Contains(",native_money,"),
            "probe feature list reports the purse counter and omits native money");
        string[] wallHandlers = { "LoadScopePatch", "ApplyToScenePatch", "AddWorkerPatch", "RemoveWorkerPatch", "AddWallPatch", "DestroyWallPatch", "ReplaceWallPatch", "WallDisablePatch", "WallUnsafePatch", "WallDamagePatch", "KingdomDisablePatch", "ShouldFleePatch", "WorkerDisablePatch" };
        foreach (string handler in wallHandlers)
            Checks.Check(source.Split("typeof(KingdomEnhancedMod.WallEngineersPatches." + handler + ")").Length - 1 == 1, "wall handler bound once: " + handler);
        Checks.Check(source.Contains("LoadScopePatch),\"Before\",(string)null,\"Finally\",HarmonyLib.Priority.First"), "wall pop preserves actual First prefix and exception/bool finalizer");
        Checks.Check(source.Contains("if(KingdomEnhancedMod.ModConfig.RoleScaleEnabled.Value)")
            && source.Contains("ANDROID_ROLE_SCALE_HOOKS_INSTALLED sharedSource=true targets=7 nextLaunchOnly=true")
            && source.Contains("ANDROID_ROLE_SCALE_HOOKS_DISABLED targets=0 nextLaunchOnly=true"),
            "role hooks use one load-time choice with explicit ON/OFF registration markers");
        string[] roleBindings = {
            "(typeof(Il2Cpp.Ninja),\"OnStyleSwap\",new[]{typeof(int)},typeof(KingdomEnhancedMod.NinjaStyleScale_Patch),\"OnStyleSwap_Postfix\")",
            "(typeof(Il2Cpp.Ninja),\"SetAnimation\",new[]{typeof(int)},typeof(KingdomEnhancedMod.NinjaStyleScale_Patch),\"SetAnimation_Postfix\")",
            "(typeof(Il2Cpp.Ninja),\"Persistent_IBehaviour_ApplyData\",new[]{typeof(Il2CppSystem.Object)},typeof(KingdomEnhancedMod.NinjaStyleScale_Patch),\"ApplyData_Postfix\")",
            "(typeof(Il2Cpp.Ninja),\"DeserializeFromData\",Type.EmptyTypes,typeof(KingdomEnhancedMod.NinjaStyleScale_Patch),\"DeserializeFromData_Postfix\")",
            "(typeof(Il2Cpp.Banker),\"OnEnable\",Type.EmptyTypes,typeof(KingdomEnhancedMod.GreeceBankerScale_Patch),\"OnEnable_Postfix\")",
            "(typeof(Il2Cpp.Hermit),\"OnEnable\",Type.EmptyTypes,typeof(KingdomEnhancedMod.HermitScale_Patch),\"OnEnable_Postfix\")",
            "(typeof(Il2Cpp.Dog),\"OnEnable\",Type.EmptyTypes,typeof(KingdomEnhancedMod.DogScale_Patch),\"OnEnable_Postfix\")"};
        foreach (string binding in roleBindings)
            Checks.Check(source.Split(binding).Length - 1 == 1, "exact role binding once: " + binding);
        Checks.Check(!source.Contains("typeof(Il2Cpp.Hermit),\"OnDestroy\""), "private pooled Hermit.OnDestroy is never registered");
        Checks.Check(source.Contains("if(KingdomEnhancedMod.ModConfig.DivineParametersEnabled.Value)")
            && source.Contains("ANDROID_DIVINE_PARAMETERS_HOOKS_INSTALLED targets=3 addedUniqueTargets=2")
            && source.Contains("ANDROID_DIVINE_PARAMETERS_HOOKS_DISABLED targets=0"),
            "divine boot registration uses the real default-OFF choice");
        Checks.Check(source.Split("LogHookCounts(staffRoutine)").Length - 1 == 1,
            "shared staff target reports the final handler count once");
        Checks.Check(source.Contains("typeof(Il2Cpp.FriendlyTroll),\"ShouldRevertToTroll\",Type.EmptyTypes")
            && source.Contains("typeof(Il2Cpp.ArtemisArrow),\"DamageAffectedEnemies\",new[]{typeof(GameObject)}"),
            "divine registration binds the exact native instance method overloads");
        Checks.Check(!source.Contains("0.0.30") && source.Split("ProbeBuildInfo.Version").Length - 1 == 2,
            "Probe uses the build version in MelonInfo and the load banner");
        Checks.Check(source.Contains("combat_parameters") && source.Contains("ANDROID_COMBAT_PARAMETER_HOOKS_INSTALLED"),
            "Probe advertises and reports both parameter targets");
        Checks.Check(source.Contains("typeof(Il2Cpp.CrownStealer),\"Awake\",Type.EmptyTypes")
            && source.Contains("crownAwake,prefix:new HarmonyMethod(typeof(KingdomEnhancedMod.PatchRoles_CrownStealer),\"Awake_Prefix\")")
            && source.Contains("LogHookCounts(crownAwake)"), "Crown registers only the original Awake prefix");
        Checks.Check(!source.Contains("typeof(Il2Cpp.CrownStealer),\"OnEnable\""), "Crown has no pooled OnEnable multiplier hook");
        Checks.Check(source.Contains("typeof(Il2Cpp.Kingdom),\"FetchArchersForJob\",new[]{typeof(GameObject),typeof(int),typeof(float),typeof(Il2CppSystem.Func<float,bool>)}")
            && source.Contains("PatchRoles_KnightRecruitRange.Kingdom_FetchArchersForJob_RecruitRange_Patch),\"Prefix\"){priority=HarmonyLib.Priority.High}")
            && source.Contains("knightRecruit,prefix:knightRecruitPrefix") && source.Contains("LogHookCounts(knightRecruit)"),
            "Knight resolves all four native parameters and explicitly preserves High prefix priority");
        Checks.Check(source.Contains("camp_population") && source.Contains("ANDROID_CAMP_POPULATION_HOOKS_INSTALLED"), "Probe advertises and announces camp population");
        Checks.Check(source.Contains("campAwake,prefix:new HarmonyMethod(campPatch,\"Awake_Prefix\"),postfix:new HarmonyMethod(campPatch,\"Awake_Postfix\")"), "Camp Awake registers its whole prefix/postfix method set");
        Checks.Check(source.Contains("campDestroy,prefix:new HarmonyMethod(campPatch,\"OnDestroy_Prefix\")") && source.Contains("populationApply,postfix:new HarmonyMethod(typeof(KingdomEnhancedMod.PopulationPerformanceApplyPatch),\"Postfix\")"), "Camp destruction and campaign application register exact methods");
        Checks.Check(source.Contains("beggarEnable,prefix:new HarmonyMethod(beggarLifecycle,\"OnEnable_Prefix\")") && source.Contains("beggarDisable,prefix:new HarmonyMethod(beggarLifecycle,\"OnDisable_Prefix\")"), "Beggar enable/disable register exact life prefixes");
        Checks.Check(source.Contains("staff_base_cooldown"), "Probe feature marker advertises staff_base_cooldown");
        Checks.Check(source.Contains("fast_forest_recede"), "Probe feature marker advertises fast_forest_recede");
        Checks.Check(source.Contains("deer_population"), "Probe feature marker advertises deer_population");
        Checks.Check(source.Contains("dense_thickets"), "Probe feature marker advertises dense_thickets");
        Checks.Check(source.Contains("typeof(KingdomEnhancedMod.PatchDivine_StaffCooldown)"), "Probe wires the staff patch type");
        Checks.Check(source.Contains("typeof(Il2Cpp.HermesStaff._StartAbilityRoutine_d__17)"), "Probe resolves the nested HermesStaff state machine target");
        Checks.Check(source.Contains("typeof(Il2Cpp.ItemOfPower)"), "Probe resolves the ItemOfPower.CanCancel target");
        Checks.Check(source.Contains("\"RoutinePrefix\"") && source.Contains("\"CanCancelPrefix\"") && source.Contains("\"Finalizer\""),
            "Probe registers both staff prefixes and the shared Finalizer by the prepared handler names");
        Checks.Check(source.Contains("LogHookCounts(staffRoutine)") && source.Contains("LogHookCounts(staffCanCancel)"),
            "Probe reports hook counts for both staff targets");
        Checks.Check(source.Contains("owner.IsNested?owner.DeclaringType.Name+\".\"+owner.Name"),
            "the nested target is reported under its declared parent name");
        Checks.Check(source.Contains("ANDROID_STAFF_BASE_COOLDOWN_HOOKS_INSTALLED consumers=2"), "Probe announces the staff hook installation");
        Checks.Check(source.Contains("typeof(Il2Cpp.ForestItem)") && source.Contains("\"FadeAndRemove\"") && source.Contains("typeof(float)"),
            "Probe resolves the exact ForestItem.FadeAndRemove(float) target");
        Checks.Check(source.Contains("typeof(KingdomEnhancedMod.ForestItem_FadeAndRemove_OptionalVegetation_Patch)") && source.Contains("\"Prefix\""),
            "Probe registers the kept wrapper Prefix by name");
        Checks.Check(source.Contains("LogHookCounts(forestFadeAndRemove)"),
            "Probe reports the forest hook count (21 existing + 2 staff + 1 forest = 24 unique lines)");
        Checks.Check(source.Contains("ANDROID_FAST_FOREST_RECEDE_HOOK_INSTALLED sharedSource=true nativeEffects=true"),
            "Probe announces the fast-forest hook installation");
        Checks.Check(source.Contains("typeof(Il2Cpp.PopulationController),\"Update\"") && source.Contains("Type.EmptyTypes"),
            "Probe resolves the exact PopulationController.Update() target");
        Checks.Check(source.Contains("typeof(KingdomEnhancedMod.PopulationController_Update_DeerPopulation_Patch)")
            && source.Contains("deerPatchType,\"Prefix\"") && source.Contains("deerPatchType,\"Postfix\"") && source.Contains("deerPatchType,\"Finalizer\""),
            "Probe registers the shared deer prefix/postfix/finalizer by the prepared handler names");
        Checks.Check(source.Contains("LogHookCounts(deerUpdate)"),
            "Probe reports the deer hook count (deer makes 25 unique lines; the three dense targets make 28; 25 existing shapes stay)");
        Checks.Check(source.Contains("ANDROID_DEER_POPULATION_HOOK_INSTALLED sharedSource=true nativeSpawn=true"),
            "Probe announces the deer hook installation");
        Checks.Check(source.Contains("typeof(Il2Cpp.World),\"CanSpawnThicket\"") && source.Contains("typeof(Il2Cpp.Grass)")
            && source.Contains("typeof(Il2Cpp.Grass),\"RemoveThicket\""),
            "Probe resolves the exact CanSpawnThicket(Grass) and Grass.RemoveThicket() targets");
        Checks.Check(source.Contains("typeof(KingdomEnhancedMod.World_CanSpawnThicket_OptionalVegetation_Patch)")
            && source.Contains("typeof(KingdomEnhancedMod.World_AddThicket_OptionalVegetation_Patch)")
            && source.Contains("typeof(KingdomEnhancedMod.Grass_RemoveThicket_OptionalVegetation_Patch)"),
            "Probe wires the three dense patch types");
        Checks.Check(source.Contains("thicketCanSpawnPatch,\"Prefix\"") && source.Contains("thicketCanSpawnPatch,\"Postfix\"") && source.Contains("thicketCanSpawnPatch,\"Finalizer\""),
            "Probe registers the dense CanSpawn prefix/postfix/finalizer by the prepared handler names");
        Checks.Check(source.Contains("typeof(KingdomEnhancedMod.World_AddThicket_OptionalVegetation_Patch),\"Postfix\""),
            "Probe registers the dense AddThicket postfix");
        Checks.Check(source.Contains("thicketRemovePatch,\"Prefix\"") && source.Contains("thicketRemovePatch,\"Postfix\""),
            "Probe registers the dense RemoveThicket prefix/postfix");
        Checks.Check(source.Contains("LogHookCounts(thicketCanSpawn)") && source.Contains("LogHookCounts(thicketAdded)") && source.Contains("LogHookCounts(thicketRemove)"),
            "Probe reports all three dense hook counts (28 unique lines total; 25 existing shapes stay)");
        Checks.Check(source.Contains("ANDROID_DENSE_THICKETS_HOOKS_INSTALLED sharedSource=true nativeSpawn=true nativeRemove=true"),
            "Probe announces the dense-thickets hook installation");
        Checks.Check(source.Contains("KingdomEnhancedMod.PatchWorld_OptionalVegetation.Tick();"),
            "Probe drives the shared dense Tick once from the existing OnUpdate");
        Checks.Check(source.Contains("typeof(Il2Cpp.Director),\"ScheduleWaveToday\"") && source.Contains("typeof(Il2Cpp.EnemyManager),\"GetWaveTravelTime\""), "Probe resolves both real night long entries");
        Checks.Check(source.Contains("nightSchedulePatch,\"ScheduleWaveToday_Prefix\"") && source.Contains("nightSchedulePatch,\"ScheduleWaveToday_Finalizer\"") && source.Contains("PatchWorld_NightDepartureTravel),\"GetWaveTravelTime_Postfix\""), "Probe registers complete night prefix/finalizer and travel postfix method sets");
        Checks.Check(source.Contains("LogHookCounts(nightSchedule)") && source.Contains("LogHookCounts(nightTravel)"), "Probe reports two night entries (old 28 plus 2 = 30)");
        Checks.Check(source.Contains("private readonly MobileModPanel panel = new()") && source.Contains("panel.Draw(Layout)"),
            "Probe creates the common panel and hands it the shared layout");
        Checks.Check(source.Contains("panel.CancelGesture()"), "Probe cancels the common panel with the ticker lifecycle");
        Checks.Check(source.Contains("panel.Dispose()"), "Probe disposes the common panel on destroy");
        Checks.Check(source.Contains("Screen.safeArea") && source.Contains("Layout.Resize(Screen.width,Screen.height,safe.xMin,Screen.height-safe.yMax,safe.xMax,Screen.height-safe.yMin)"),
            "Probe converts the native safe area to the top-left layout bounds");
    }
}

// 公共 UI 契约（Issue #144/#146）：菜单与 MobilePopulation 只做 presentation，
// 全部经 MobileModPanel.Toggle/Step/Info 公共路径（无 GUI.Button、无自持坐标与样式）；
// 16 个设置各只在一条页面上出现一次；导航/页面路由在 MobileModPanel；日历/人口只中文化
// 展示（Tick/时钟驱动不动）；csproj 的 Compile 列表是实际 source 列表。
internal static class MenuChecks
{
    internal static void Run()
    {
        string androidRoot = Path.Combine(Checks.RepositoryRoot(), "android");
        string panelPath = Path.Combine(androidRoot, "MobileModPanel.cs");
        Checks.Check(File.Exists(panelPath), "common panel source present");
        if (!File.Exists(panelPath)) return;
        string panel = File.ReadAllText(panelPath);
        string[] menuFiles = { "MobilePlayerMenu.cs", "MobileWorldMenu.cs", "MobileGenerationMenu.cs",
            "MobileVegetationMenu.cs", "PatchUI_MobileProfessionMenu.cs", "Patch_EconomyAutoRestockMenu.cs" };
        var menus = new Dictionary<string, string>();
        foreach (string file in menuFiles)
        {
            string path = Path.Combine(androidRoot, file);
            Checks.Check(File.Exists(path), "menu source present: " + file);
            if (File.Exists(path)) menus[file] = File.ReadAllText(path);
        }
        if (menus.Count != menuFiles.Length) return;
        CheckWorldLocks(panel, menus);

        foreach (var pair in menus)
        {
            string source = pair.Value;
            Checks.Check(source.Contains("internal static void Draw(MobileModPanel panel, float width, float scale)"),
                pair.Key + " draws through the common panel");
            Checks.Check(!source.Contains("GUI.Button(") && !source.Contains("GUI.Label(") && !source.Contains("GUIStyle"),
                pair.Key + " never uses GUI controls or styles of its own");
            Checks.Check(!source.Contains("py + ") && !source.Contains("px + "),
                pair.Key + " drops the old fixed row coordinates");
        }
        Checks.Check(menus["MobilePlayerMenu.cs"].Contains("panel.Step(\"君主移动速度\"")
            && menus["MobilePlayerMenu.cs"].Contains("ModConfig.CycleSpeed")
            && menus["MobilePlayerMenu.cs"].Contains("panel.Toggle(\"坐骑无限体力\"")
            && menus["MobilePlayerMenu.cs"].Contains("panel.Toggle(\"长按连续购买\"")
            && menus["MobilePlayerMenu.cs"].Contains("panel.Step(\"坐骑技能冷却\"")
            && menus["MobilePlayerMenu.cs"].Contains("panel.Step(\"法杖神器冷却\""),
            "the original five PC-named settings remain on the player page through Step/Toggle");
        Checks.Check(menus["MobilePlayerMenu.cs"].Contains("panel.Toggle(\"宠物与隐士防抓\"")
            && menus["MobilePlayerMenu.cs"].Contains("ModConfig.TogglePetGuard")
            && menus["MobilePlayerMenu.cs"].Contains("自动找回被抓狗与隐士"),
            "protection reuses the common Toggle and describes automatic recall");
        string playerMenu = menus["MobilePlayerMenu.cs"];
        int previousRow = playerMenu.IndexOf("panel.Step(\"神器参数增强\"", StringComparison.Ordinal);
        foreach (var (control, title, setting, actions) in new[]
        {
            ("Step", "阿努比斯连枷冷却", "FlailOfAnubisCooldownMultiplier", new[] { "CycleFlailOfAnubisCooldown" }),
            ("Step", "其他神器冷却", "OtherArtefactCooldownMultiplier", new[] { "CycleOtherArtefactCooldown" }),
            ("Toggle", "启用神器增强", "ArtefactBoostEnabled", new[] { "ToggleArtefactBoost" }),
            ("Step", "雷神之锤落雷数", "ThorLightningStrikeCount", new[] { "CycleThorLightningStrikes" }),
            ("Step", "阿耳忒弥斯之弓箭数", "ArtemisBowArrowCount", new[] { "CycleArtemisBowArrows" }),
            ("Quantity", "阿努比斯战士", "FlailOfAnubisWarriorCount", new[] { "DecrementFlailWarriorCount", "IncrementFlailWarriorCount" }),
            ("Quantity", "希腊亡灵小队", "FlailOfAnubisGreeceSquadCount", new[] { "DecrementFlailGreeceSquadCount", "IncrementFlailGreeceSquadCount" }),
            ("Quantity", "北欧亡灵小队", "FlailOfAnubisNorseSquadCount", new[] { "DecrementFlailNorseSquadCount", "IncrementFlailNorseSquadCount" }),
            ("Toggle", "法杖轮换头饰", "HermesHeadwearEnabled", new[] { "ToggleHermesHeadwear" }),
            ("Quantity", "头饰发放配额（%）", "HermesHeadwearChancePercent", new[] { "DecrementHermesHeadwearChance", "IncrementHermesHeadwearChance" })
        })
        {
            string prefix = setting.StartsWith("FlailOfAnubis", StringComparison.Ordinal) && control == "Quantity"
                ? "summonPrefix + " : "";
            int start = playerMenu.IndexOf("panel." + control + "(" + prefix + "\"" + title + "\"", StringComparison.Ordinal);
            int end = start < 0 ? -1 : playerMenu.IndexOf(");", start, StringComparison.Ordinal);
            string row = end < 0 ? "" : playerMenu.Substring(start, end - start);
            Checks.Check(start >= 0 && start > previousRow && row.Contains("ModConfig." + setting + ".Value")
                && actions.All(action => row.Contains(action)
                    && playerMenu.Contains("private static readonly Action " + action + " = ModConfig." + action + ";")),
                title + " follows the existing player rows and binds its setting and actions through " + control);
            previousRow = start;
        }
        Checks.Check(menus["MobileWorldMenu.cs"].Contains("panel.Step(\"每波怪物数量\"")
            && menus["MobileWorldMenu.cs"].Contains("panel.Step(\"怪物时间线推进\"")
            && menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"怪物血量两倍\", ModConfig.EnemyDoubleHealth.Value")
            && menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"普通贪婪狂化膨胀\", ModConfig.GreedGrowBossEnabled.Value")
            && menus["MobileWorldMenu.cs"].Contains("panel.Step(\"狂化起始日\", ModConfig.GreedGrowBossStartDay.Value + \"天\"")
            && menus["MobileWorldMenu.cs"].Contains("panel.Step(\"狂化概率上限\", ModConfig.GreedGrowBossMaxChancePercent.Value + \"%\"")
            && menus["MobileWorldMenu.cs"].Contains("ToggleEnemyDoubleHealth")
            && menus["MobileWorldMenu.cs"].Contains("ToggleGreedGrowBoss")
            && menus["MobileWorldMenu.cs"].Contains("CycleGreedGrowBossStartDay")
            && menus["MobileWorldMenu.cs"].Contains("CycleGreedGrowBossMaxChance")
            && menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"巨臂抛掷怪\", ModConfig.GreedHurlerEnabled.Value")
            && menus["MobileWorldMenu.cs"].Contains("panel.Step(\"抛掷怪起始日\", ModConfig.GreedHurlerStartDay.Value + \"天\"")
            && menus["MobileWorldMenu.cs"].Contains("ToggleGreedHurler")
            && menus["MobileWorldMenu.cs"].Contains("CycleGreedHurlerStartDay")
            && menus["MobileWorldMenu.cs"].IndexOf("panel.Toggle(\"怪物血量两倍\"", StringComparison.Ordinal)
                > menus["MobileWorldMenu.cs"].IndexOf("panel.Step(\"怪物时间线推进\"", StringComparison.Ordinal)
            && menus["MobileWorldMenu.cs"].IndexOf("panel.Toggle(\"普通贪婪狂化膨胀\"", StringComparison.Ordinal)
                > menus["MobileWorldMenu.cs"].IndexOf("panel.Toggle(\"怪物血量两倍\"", StringComparison.Ordinal)
            && menus["MobileWorldMenu.cs"].IndexOf("panel.Step(\"狂化起始日\"", StringComparison.Ordinal)
                > menus["MobileWorldMenu.cs"].IndexOf("panel.Toggle(\"普通贪婪狂化膨胀\"", StringComparison.Ordinal)
            && menus["MobileWorldMenu.cs"].IndexOf("panel.Step(\"狂化概率上限\"", StringComparison.Ordinal)
                > menus["MobileWorldMenu.cs"].IndexOf("panel.Step(\"狂化起始日\"", StringComparison.Ordinal)
            && menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"快速建造\"")
            && menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"船只额外乘员\""),
            "the world page retains enemy count, enemy timeline, enemy health, greed grow boss, fast build and boat capacity settings");
        Checks.Check(menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"本岛详情舆图\", ModConfig.IslandMapEnabled.Value")
            && menus["MobileWorldMenu.cs"].Contains("ModConfig.ToggleIslandMap"),
            "Android world settings expose the island map preference");
        Checks.Check(menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"外国雇佣兵\", ModConfig.ForeignMercenariesEnabled.Value")
            && menus["MobileWorldMenu.cs"].Contains("ToggleForeignMercenaries"), "world menu exposes foreign mercenaries toggle");
        Checks.Check(menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"国民厅三阶段聚落进化\", ModConfig.CitizenSettlementEnabled.Value")
            && menus["MobileWorldMenu.cs"].Contains("ToggleCitizenSettlement"), "world menu exposes the citizen settlement toggle");
        Checks.Check(menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"地铁前哨（誓死坚守）\", ModConfig.MetroOutpostEnabled.Value")
            && menus["MobileWorldMenu.cs"].Contains("ToggleMetroOutpost"), "world menu exposes metro outpost");
        Checks.Check(menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"商站与商队\", ModConfig.TradingPostCaravanEnabled.Value")
            && menus["MobileWorldMenu.cs"].Contains("ToggleTradingPostCaravan"), "world menu exposes trading post caravans");
        var egyptMenu = menus["MobileWorldMenu.cs"];
        foreach (string label in new[] { "埃及舰队小船", "埃及举旗强化" })
        {
            int start = egyptMenu.IndexOf("panel.Toggle(\"" + label + "\"", StringComparison.Ordinal);
            int end = start < 0 ? -1 : egyptMenu.IndexOf(");", start, StringComparison.Ordinal);
            Checks.Check(end > start && egyptMenu.Substring(start, end - start).Contains(
                "blocked: WorldConfigProfiles.IsEgyptOnlyBlocked, blockedBadge: MobileModPanel.EgyptOnlyBadge"),
                label + " uses the Egypt profile restriction and badge");
        }
        Checks.Check(!menus["MobileWorldMenu.cs"].Contains("无限金币"), "the world page omits the retired money option");
        Checks.Check(!menus["MobileWorldMenu.cs"].Contains("\"植被与野生动物\"")
            && !menus["MobileWorldMenu.cs"].Contains("\"职业与弓弩\"")
            && !menus["MobileWorldMenu.cs"].Contains("\"经济与自动补货\""),
            "the world page has no links to the three promoted tabs");
        Checks.Check(menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"皇冠窃贼降速\"")
            && menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"骑士小队补员距离\"")
            && menus["MobileWorldMenu.cs"].Contains("ModConfig.ToggleCrownStealerSlowdown")
            && menus["MobileWorldMenu.cs"].Contains("ModConfig.ToggleKnightRecruitRange"),
            "both parameter settings use the existing common world-page Toggle");
        const string crossWorldMountsToggle = """
            #if KTC_GAME_248 || KTC_GAME_250
                    panel.Toggle("跨世界坐骑", ModConfig.CrossWorldMountsEnabled.Value,
                        "希腊与埃及单机普通战役：跨世界坐骑集中在下方新增探索岛；旧岛不追加。", ToggleCrossWorldMounts,
                        blocked: WorldConfigProfiles.IsEgyptOrGreeceOnlyBlocked, blockedBadge: MobileModPanel.EgyptOrGreeceOnlyBadge);
            #else
                    panel.Toggle("跨世界坐骑", ModConfig.CrossWorldMountsEnabled.Value,
                        "希腊单机普通战役：跨世界坐骑集中在下方新增探索岛；旧岛不追加。", ToggleCrossWorldMounts,
                        blocked: WorldConfigProfiles.IsGreeceOnlyBlocked, blockedBadge: MobileModPanel.GreeceOnlyBadge);
            #endif
            """;
        Checks.Check(menus["MobileWorldMenu.cs"].Contains("private static readonly Action ToggleCrossWorldMounts = ModConfig.ToggleCrossWorldMounts;")
            && menus["MobileWorldMenu.cs"].ReplaceLineEndings("\n").Contains(crossWorldMountsToggle.ReplaceLineEndings("\n")),
            "cross-world mounts use the matching profile restriction, badge and help for both Android versions");
        Checks.Check(menus["MobileWorldMenu.cs"].Contains("private static readonly Action ToggleZhugeKongming = ModConfig.ToggleZhugeKongming;")
            && menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"诸葛亮 · 木牛流马\", ModConfig.ZhugeKongmingEnabled.Value")
            && menus["MobileWorldMenu.cs"].Contains("ToggleZhugeKongming"),
            "Zhuge Kongming toggle uses the shared world-page Toggle and config single-save action");
        Checks.Check(menus["MobileWorldMenu.cs"].Contains("panel.Step(\"希腊角色体型\"")
            && menus["MobileWorldMenu.cs"].Contains("\"下次开启\"") && menus["MobileWorldMenu.cs"].Contains("\"下次关闭\"")
            && menus["MobileWorldMenu.cs"].Contains("下次启动游戏生效") && menus["MobileWorldMenu.cs"].Contains("ModConfig.ToggleRoleScale"),
            "role row reuses shared controls and states next-launch semantics");
        Checks.Check(menus["MobileGenerationMenu.cs"].Contains("panel.Step(\"地图大小\"")
            && menus["MobileGenerationMenu.cs"].Contains("ModConfig.CycleMapSize"),
            "the generation page presents the map size step");
        Checks.Check(menus["MobileVegetationMenu.cs"].Contains("panel.Toggle(\"农舍猫补给\"")
            && menus["MobileVegetationMenu.cs"].Contains("panel.Toggle(\"森林快速消退\"")
            && menus["MobileVegetationMenu.cs"].Contains("panel.Toggle(\"普通鹿数量\"")
            && menus["MobileVegetationMenu.cs"].Contains("所有世界普通鹿：目标与补充 ×2；关闭不回收已有动物。"),
            "the vegetation page presents the three switches with the all-world 2x deer scope");
        Checks.Check(menus["MobileVegetationMenu.cs"].Contains("panel.Toggle(\"密灌木\"")
            && menus["MobileVegetationMenu.cs"].Contains("间距减半")
            && menus["MobileVegetationMenu.cs"].Contains("关闭只回收额外实例")
            && menus["MobileVegetationMenu.cs"].Contains("回收中暂不能重开"),
            "the vegetation page presents the dense-thickets switch with the accurate cleanup help");
        Checks.Check(menus["MobileVegetationMenu.cs"].Contains("ModConfig.DenseThicketsEnabled.Value || PatchWorld_OptionalVegetation.IsCleaning")
            && menus["MobileVegetationMenu.cs"].Contains("panel.Info(\"密灌木状态\", PatchWorld_OptionalVegetation.DenseStatus"),
            "the dense status row is shown only when ON or cleaning (the OFF empty display short-circuits without CurrentWorld)");
        Checks.Check(CountOf(menus["MobileVegetationMenu.cs"], "PatchWorld_OptionalVegetation.TrySetDenseThickets(") == 1
            && !menus["MobileVegetationMenu.cs"].Contains("Save("),
            "the dense row requests the shared TrySet exactly once and never saves a second time");
        foreach (string file in new[] { "MobileVegetationMenu.cs", "PatchUI_MobileProfessionMenu.cs", "Patch_EconomyAutoRestockMenu.cs" })
            Checks.Check(!menus[file].Contains("\"返回世界\""), file + " has no return-to-world row");

        string profession = menus["PatchUI_MobileProfessionMenu.cs"];
        Checks.Check(profession.Contains("举旗另带最多3名火枪手") && !profession.Contains("最多4名火枪手"),
            "the mobile musketeer shop describes its three formation seats");
        Checks.Check(panel.Contains("Step(\"一键导出诊断包\", MobileDiagnostics.ButtonLabel, MobileDiagnostics.ExportHelp, ExportDiagnosticsAction)")
            && panel.Contains("Info(\"诊断状态\", MobileDiagnostics.StatusSummary, \"\")"),
            "the floating panel uses its shared Step and Info rows for diagnostics");
        int courierPrevious = profession.IndexOf("panel.Info(\"宝石盾卫状态\"", StringComparison.Ordinal);
        int scatter = profession.IndexOf("panel.Toggle(\"中世纪随从散射\"", StringComparison.Ordinal);
        foreach (var (control, title, value, actions) in new[]
        {
            ("Toggle", "金币哥布林", "ModConfig.CoinCourierEnabled.Value", new[] { "ToggleCoinCourier" }),
            ("Info", "金币哥布林状态", "CoinCourierRuntime.StatusText", Array.Empty<string>()),
            ("Quantity", "哥布林招募价（币）", "ModConfig.CoinCourierRecruitPrice.Value", new[] { "DecrementCoinCourierRecruitPrice", "IncrementCoinCourierRecruitPrice" }),
            ("Quantity", "哥布林钱袋容量（币）", "ModConfig.CoinCourierPurseCapacity.Value", new[] { "DecrementCoinCourierPurseCapacity", "IncrementCoinCourierPurseCapacity" }),
            ("Quantity", "哥布林每访上限（币）", "ModConfig.CoinCourierMaxCoinsPerVisit.Value", new[] { "DecrementCoinCourierMaxCoinsPerVisit", "IncrementCoinCourierMaxCoinsPerVisit" }),
            ("Step", "哥布林同骑士间隔", "ModConfig.CoinCourierKnightCooldown.Value.ToString(\"0.#\", CultureInfo.InvariantCulture)", new[] { "CycleCoinCourierKnightCooldown" })
        })
        {
            string call = "panel." + control + "(\"" + title + "\", " + value;
            int start = profession.IndexOf(call, StringComparison.Ordinal);
            int end = start < 0 ? -1 : profession.IndexOf(");", start, StringComparison.Ordinal);
            string row = end < 0 ? "" : profession.Substring(start, end - start);
            string actionList = string.Join(", ", actions);
            bool bindings = actions.Length == 0
                ? row.Contains("CoinCourierShop.StatusText") && row.Contains("CoinCourierRuntime.TreasuryStatusText")
                : row.EndsWith(actionList, StringComparison.Ordinal)
                    && row[..^actionList.Length].TrimEnd().EndsWith(",", StringComparison.Ordinal)
                    && actions.All(action => profession.Contains("static readonly Action " + action + " = ModConfig." + action + ";"));
            Checks.Check(courierPrevious >= 0 && start > courierPrevious && start < scatter && bindings,
                title + " follows the previous profession row and binds the shared panel value and actions");
            if (end >= 0) courierPrevious = end;
        }

        Checks.Check(menus["MobileWorldMenu.cs"].Contains("panel.Toggle(\"远距夜袭出发补偿\"") && menus["MobileWorldMenu.cs"].Contains("ModConfig.ToggleNightDeparture") && !menus["MobileWorldMenu.cs"].Contains("Save("), "night uses the shared Toggle and config's single-save callback");
        // 核对原有 16 个设置各只在一条页面出现一次。
        string pages = string.Join("\n", menus.Values);
        string[] settings = { "君主移动速度", "坐骑无限体力", "长按连续购买", "坐骑技能冷却", "法杖神器冷却",
            "每波怪物数量", "怪物时间线推进", "快速建造", "船只额外乘员",
            "地图大小", "农舍猫补给", "森林快速消退", "普通鹿数量", "密灌木", "远距夜袭出发补偿" };
        foreach (string title in settings)
            Checks.Check(CountOf(pages, "\"" + title + "\"") == 1,
                "the setting lives on exactly one page: " + title);
        Checks.Check(CountOf(panel, "\"常驻时间与季节\"") == 1 && CountOf(pages, "\"常驻时间与季节\"") == 0,
            "the calendar setting lives on exactly one page (the root)");

        // 导航与页面路由在面板；卡片无 GUI.Button；手势/滚动走 PanelGesture 单点生产者。
        Checks.Check(panel.Contains("NavLabels = { \"主页\", \"玩家\", \"世界\", \"职业\", \"经济\", \"植被\", \"生成\", \"人口\", \"体型\" }")
            && panel.Contains("layout.UseLeftRail") && panel.Contains("(i % 2)") && panel.Contains("(i / 2)")
            && panel.Contains("NavLabels.Length + 1") && panel.Contains("ModPanelIcon.Back")
            && panel.Contains("int cols = 5;") && panel.Contains("DrawThemeButton(")
            && panel.Contains("ModConfig.TogglePanelMoonlitTheme()"),
            "the panel carries nine Chinese tabs, a 2x5 icon rail with back, theme toggle and narrow five-column navigation");
        Checks.Check(panel.Contains("layout.UseLeftRail && rowWidth >= 340f * rowScale") && panel.Contains("FlushToggle();")
            && panel.Contains("DrawTouchTile(") && panel.Contains("DrawStepperFrame(")
            && panel.Contains("DrawParchmentStrip(") && panel.Contains("styles.SetTheme("),
            "the panel lays out toggle tiles, full-width steppers and the selected help in the shared theme");
        Checks.Check(!new[] { "OpenVegetation", "OpenProfession", "OpenEconomy", "CloseVegetation", "CloseProfession", "CloseEconomy" }
            .Any(action => panel.Contains(action)), "the panel has no old nested page actions");
        Checks.Check(panel.Contains("int pressed = TryHit(point);")
            && panel.Contains("gesture.Begin(point.x, point.y, pressed, viewport.Contains(point), 14f * current.Scale)"),
            "panel taps tolerate movement below 14*scale");
        string stylesSource = File.ReadAllText(Path.Combine(androidRoot, "..", "il2cpp", "ModPanelStyles.cs"));
        Checks.Check(stylesSource.Contains("const int LabelSize = 22, TitleSize = 30, MutedSize = 17, ValueSize = 21, "
            + "TabSize = 22, ButtonSize = 19, NavSize = 18, CompactTitleSize = 22;")
            && panel.Contains("styles.SetScale(current.Scale)"), "the panel keeps the baseline font sizes and scaling");
        Checks.Check(panel.Contains("HitPanelBody") && panel.Contains("viewport.Contains(point)")
            && panel.Contains("gesture.Wheel(") && panel.Contains("gesture.Move(") && panel.Contains("gesture.End("),
            "the panel owns one hit-tested gesture with a shared wheel/drag scroll producer");
        Checks.Check(panel.Contains("GUI.BeginGroup(panelRect)") && panel.Contains("GUI.BeginGroup(contentGroup)")
            && panel.Contains("ImGuiCompat.IntersectRect("),
            "the whole panel is clipped and the content viewport nests the physical geometry");
        Checks.Check(!panel.Contains("GUI.Button(") && !panel.Contains("catch ("),
            "the panel never grabs capture with GUI.Button and never swallows draw exceptions");
        Checks.Check(panel.Contains("VegetationPage") && panel.Contains("SetPage("),
            "the panel routes the pages itself (vegetation included)");

        string populationPath = Path.Combine(androidRoot, "MobilePopulation.cs");
        string calendarPath = Path.Combine(androidRoot, "MobileCalendar.cs");
        Checks.Check(File.Exists(populationPath) && File.Exists(calendarPath), "population/calendar sources present");
        if (!File.Exists(populationPath) || !File.Exists(calendarPath)) return;
        string population = File.ReadAllText(populationPath);
        string calendar = File.ReadAllText(calendarPath);
        Checks.Check(population.Contains("\"Workers\"") && population.Contains("\"Archers\"") && population.Contains("\"Farmers\"")
            && population.Contains("\"Pikemen\"") && population.Contains("\"Ninjas\"") && population.Contains("\"Berserkers\"")
            && population.Contains("\"Villagers\"") && population.Contains("\"Beggars\"")
            && population.Contains("\"BerserkerLeaders\"") && population.Contains("Knights: "),
            "the population log payload includes the English BerserkerLeaders and Knights lines");
        Checks.Check(population.Contains("\"工匠\"") && population.Contains("\"弓箭手\"") && population.Contains("\"农民\"")
            && population.Contains("\"长枪兵\"") && population.Contains("\"忍者\"") && population.Contains("\"狂战士\"")
            && population.Contains("\"无业村民\"") && population.Contains("\"乞丐\"") && population.Contains("\"火枪手\"") && population.Contains("\"骑士随从\"")
            && population.Contains("\"侍从\"") && population.Contains("\"弩手\"") && population.Contains("\"宝石盾卫\"")
            && population.Contains("\"标枪兵\"") && population.Contains("\"狂战士队长\"")
            && population.Contains("\"骑士\"") && population.Contains("当前岛屿"),
            "the population panel shows all fifteen PC role names and knights");
        Checks.Check(population.Contains("ProbeTicker.Layout.Expanded && ProbeTicker.Layout.PopulationPage && ProbeTicker.UiReady"),
            "the expanded population page can demand a refresh independently of the HUD");
        int previousPopulationRow = population.IndexOf("panel.Step(\"乞丐刷新间隔\"", StringComparison.Ordinal);
        foreach (var (title, setting, action) in new[]
        {
            ("非北欧工匠 1.5× 移速", "NonNorseWorkerSpeedEnabled", "ToggleNonNorseWorkerSpeed"),
            ("北欧持矛平民 1.5× 移速", "NorsePeasantSpeedEnabled", "ToggleNorsePeasantSpeed")
        })
        {
            int start = population.IndexOf("panel.Toggle(\"" + title + "\", ModConfig." + setting + ".Value,", StringComparison.Ordinal);
            int end = start < 0 ? -1 : population.IndexOf(");", start, StringComparison.Ordinal);
            Checks.Check(previousPopulationRow >= 0 && start > previousPopulationRow && end > start
                && population[start..end].EndsWith(", " + action, StringComparison.Ordinal)
                && population.Contains("private static readonly Action " + action + " = ModConfig." + action + ";"),
                title + " follows the population controls and binds the matching setting and cached action");
            previousPopulationRow = start;
        }
        Checks.Check(calendar.Contains("第 {data.TotalDay} 天") && calendar.Contains("{data.Hour} 点")
            && calendar.Contains("春") && calendar.Contains("夏") && calendar.Contains("秋") && calendar.Contains("冬"),
            "the calendar display uses the Chinese date/season strings");

        string csproj = File.ReadAllText(Path.Combine(androidRoot, "OhMyMods.AndroidProbe.csproj"));
        Checks.Check(csproj.Contains("Compile Include=\"MobileModPanel.cs\"") && csproj.Contains("Compile Include=\"PanelGesture.cs\"")
            && csproj.Contains("Compile Include=\"../il2cpp/ModPanelTheme.cs\"")
            && csproj.Contains("Compile Include=\"../il2cpp/ModPanelStyles.cs\"") && csproj.Contains("Compile Include=\"../il2cpp/ModPanelControls.cs\"")
            && csproj.Contains("Compile Include=\"../il2cpp/ImGuiCompat.cs\""),
            "the Android csproj compiles the common panel, gesture and shared UI sources");
        string testCsproj = File.ReadAllText(Path.Combine(androidRoot, "tests", "AdapterTests.csproj"));
        Checks.Check(testCsproj.Contains("Compile Include=\"../PanelGesture.cs\""),
            "the adapter tests compile the pure gesture helper");
    }

    private static void CheckWorldLocks(string panel, Dictionary<string, string> menus)
    {
        string player = menus["MobilePlayerMenu.cs"];
        string economy = menus["Patch_EconomyAutoRestockMenu.cs"];
        foreach (var (source, control, restriction) in new[]
        {
            (player, "panel.Step(\"法杖神器冷却\"", "Greece"),
            (player, "panel.Step(\"阿努比斯连枷冷却\"", "Egypt"),
            (player, "panel.Quantity(summonPrefix + \"阿努比斯战士\"", "EgyptOrGreece"),
            (player, "panel.Quantity(summonPrefix + \"希腊亡灵小队\"", "EgyptOrGreece"),
            (player, "panel.Quantity(summonPrefix + \"北欧亡灵小队\"", "EgyptOrGreece"),
            (player, "panel.Toggle(\"法杖轮换头饰\"", "Greece"),
            (player, "panel.Step(\"补齐赫尔墨斯灵魂\"", "Greece"),
            (economy, "panel.Toggle(row.Title,", null),
            (economy, "panel.Quantity(target.Title,", null)
        })
        {
            int start = source.IndexOf(control, StringComparison.Ordinal);
            int end = start < 0 ? -1 : source.IndexOf(");", start, StringComparison.Ordinal);
            string worldLockArguments = restriction == null
                ? "blocked: blocked, blockedBadge: blockedBadge"
                : $"blocked: WorldConfigProfiles.Is{restriction}OnlyBlocked, blockedBadge: MobileModPanel.{restriction}OnlyBadge";
            Checks.Check(end >= 0 && source[start..end].Contains(worldLockArguments),
                control + " passes its world restriction and matching badge to the panel");
        }

        foreach (var (name, label) in new[]
        {
            ("GreeceOnlyBadge", "仅希腊可用"),
            ("EgyptOnlyBadge", "仅埃及可用"),
            ("EgyptOrGreeceOnlyBadge", "仅埃及/希腊可用")
        })
            Checks.Check(panel.Contains($"const string {name} = \"{label}\";"), "panel badge text: " + label);

        int rowStart = panel.IndexOf("private void DrawStepper(", StringComparison.Ordinal);
        int rowEnd = rowStart < 0 ? -1 : panel.IndexOf("private void DrawArrow(", rowStart, StringComparison.Ordinal);
        string row = rowEnd < 0 ? "" : panel[rowStart..rowEnd];
        Checks.Check(panel.Contains("Action = blocked ? null : action;")
            && panel.Contains("Badge = blocked ? LockBadge(badge) : null;")
            && row.Contains("decrease = increase = reset = null;")
            && row.Contains("ContentHit(row, null, description);")
            && panel.Contains("draw.DrawToggleSquare(square, tile.Value, locked);")
            && row.Contains("draw.DrawIcon(ModPanelIcon.Lock,"),
            "blocked tiles and steppers display the lock and badge, and only register help without a mutation");
        Checks.Check(panel.Contains("muted.a *= 0.62f;") && row.Contains("muted.a *= 0.62f;")
            && panel.Contains("finally { GUI.color = previousColor; }") && row.Contains("finally { GUI.color = previousColor; }"),
            "blocked controls dim and restore the GUI color");
    }

    private static int CountOf(string text, string needle)
    {
        int count = 0;
        for (int index = 0; (index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0; index += needle.Length) count++;
        return count;
    }
}

internal static class MobileDiagnosticsChecks
{
    internal static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "ohmymods-diag-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string crash = Directory.CreateDirectory(Path.Combine(root, "CrashReports")).FullName;
            string latest = Path.Combine(root, "Latest.log");
            File.WriteAllText(latest, "excluded-prefix:" + new string('x', 16 * 1024) + "latest-tail");
            var core = new MobileDiagnosticsCore();
            for (int i = 0; i < 70; i++)
            {
                core.RecordBreadcrumb("test", "crumb-" + i.ToString("D2"));
                core.RecordSaveEvent("SaveAsyncResult", "result-" + i.ToString("D2"));
            }
            CheckWatchdog(core, crash, latest);
            CheckSaveText(core, root);
            CheckExitRetention(root);
            CheckZip(root, crash);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void CheckWatchdog(MobileDiagnosticsCore core, string crash, string latest)
    {
        string startupCrash = Directory.CreateDirectory(Path.Combine(crash, "Startup")).FullName;
        string[] StartupFreezes() => Directory.GetFiles(startupCrash, "freeze_*.txt");
        using (var watchdog = new MobileWatchdog(core, startupCrash, latest, thresholdMs: 300, intervalMs: 10))
        {
            Checks.Check(!SpinWait.SpinUntil(() => StartupFreezes().Length != 0, 600),
                "watchdog waits for the first beat even after the freeze threshold");
            watchdog.Beat("scene=FirstUpdate");
            Checks.Check(SpinWait.SpinUntil(() => StartupFreezes() is [string report]
                && File.ReadAllText(report).Contains("scene=FirstUpdate"), 3000),
                "first beat enables foreground timeout reporting");
        }

        string[] Freezes() => Directory.GetFiles(crash, "freeze_*.txt");
        using (var watchdog = new MobileWatchdog(core, crash, latest, thresholdMs: 300, intervalMs: 10))
        {
            for (int i = 0; i < 12; i++)
            {
                watchdog.Beat("scene=TestIsland");
                Thread.Sleep(30);
            }
            Checks.Check(Freezes().Length == 0, "regular foreground beats suppress freezes");
            watchdog.SetBackgrounded(true);
            Thread.Sleep(360);
            Checks.Check(Freezes().Length == 0, "background suspends freeze detection");
            watchdog.SetBackgrounded(false);
            Thread.Sleep(45);
            Checks.Check(Freezes().Length == 0, "foregrounding refreshes the timeout");
            Checks.Check(SpinWait.SpinUntil(() => Freezes().Length == 1, 3000), "foreground timeout publishes a report");
            string freeze = Freezes().SingleOrDefault();
            string report = freeze == null ? "" : File.ReadAllText(freeze);
            Checks.Check(report.Contains("scene=TestIsland") && report.Contains("crumb-69")
                && !report.Contains("crumb-05") && report.Contains("crumb-06")
                && report.Contains("result-69") && report.Contains("latest-tail")
                && !report.Contains("excluded-prefix:") && report.Contains("freeze_ms=")
                && report.Contains("uptime_ms=") && report.Contains("managed_heap_bytes="),
                "freeze report includes the last state, bounded events, timing, heap and log tail");
            Thread.Sleep(350);
            Checks.Check(Freezes().Length == 1, "a continuous freeze publishes once");
            watchdog.Beat("scene=Recovered");
            Checks.Check(SpinWait.SpinUntil(() => Freezes().Length == 2, 3000)
                && Freezes().Any(path => File.ReadAllText(path).Contains("scene=Recovered")),
                "heartbeat re-arms the watchdog for a new freeze");
            watchdog.SetBackgrounded(true);
            for (int i = 0; i < 11; i++)
                watchdog.RecordUnhandledException("host-test", new InvalidOperationException("exception-marker"));
            string[] exceptions = Directory.GetFiles(crash, "unhandled_*.txt");
            Checks.Check(exceptions.Length == 10 && exceptions.All(path => File.ReadAllText(path).Contains("exception-marker")),
                "same-second unhandled reports are atomic and retain only the latest ten");
            Checks.Check(Directory.GetFiles(crash, "*.tmp").Length == 0, "reports leave no temporary files");
            for (int i = 0; i < 11; i++)
            {
                string old = Path.Combine(crash, "freeze_old-" + i + ".txt");
                File.WriteAllText(old, "old");
                File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(i - 12));
            }
            watchdog.SetBackgrounded(false);
            Checks.Check(SpinWait.SpinUntil(() => Freezes().Length == 10, 3000)
                && !File.Exists(Path.Combine(crash, "freeze_old-0.txt")), "freeze retention drops oldest reports");
        }
        int count = Freezes().Length;
        Thread.Sleep(360);
        Checks.Check(Freezes().Length == count, "disposing joins the watchdog without an extra report");
    }

    private static void CheckSaveText(MobileDiagnosticsCore core, string root)
    {
        string native = Directory.CreateDirectory(Path.Combine(root, "Release")).FullName;
        string sidecar = Directory.CreateDirectory(Path.Combine(root, "ModSave")).FullName;
        File.WriteAllText(Path.Combine(native, "global-v35"), "private-save-body");
        File.WriteAllText(Path.Combine(sidecar, "sidecar.json"), "private-sidecar-body");
        string text = core.BuildSaveDiagnosticsText(native, sidecar, 12345, new[] { "ShopV2Art: Ready" });
        Checks.Check(text.Contains("global-v35") && text.Contains("bytes=17") && text.Contains("sidecar.json")
            && text.Contains("modified_utc=") && text.Contains("12345") && text.Contains("ShopV2Art: Ready"),
            "save diagnostics include file metadata, free space and health");
        Checks.Check(!text.Contains("private-save-body") && !text.Contains("private-sidecar-body")
            && !text.Contains("result-05") && text.Contains("result-06") && text.Contains("result-69"),
            "save diagnostics exclude save contents and retain only the latest save events");

        for (int i = 0; i < 256; i++)
            File.WriteAllText(Path.Combine(native, $"backup-{i}"), "");
        string capped = core.BuildSaveDiagnosticsText(native, sidecar, 12345, Array.Empty<string>());
        Checks.Check(capped.Contains("file_list_truncated limit=256")
            && capped.Split('\n').Count(line => line.Contains("\tbytes=")) == 257,
            "save file metadata caps each directory and marks truncation");
    }

    private static void CheckExitRetention(string root)
    {
        string directory = Path.Combine(root, "exit-retention");
        string Report(int index) => Path.Combine(directory, $"exit_{index}_pid10_r6.txt");
        DateTime start = DateTime.UtcNow.AddDays(-1);
        for (int i = 10; i >= 1; i--)
            MobileDiagnosticsCore.WriteReport(Report(i), "original", start.AddMinutes(i));
        bool duplicate = MobileDiagnosticsCore.WriteReport(Report(10), "replacement", start);
        MobileDiagnosticsCore.WriteReport(Report(11), "newest", start.AddMinutes(11));
        MobileDiagnosticsCore.TrimReports(directory, "exit");
        Checks.Check(!duplicate && File.ReadAllText(Report(10)) == "original"
            && !File.Exists(Report(1)) && File.Exists(Report(11)) && Directory.GetFiles(directory).Length == 10,
            "exit import deduplicates and retains the ten newest actual exits, even when imported newest first");
    }

    private static void CheckZip(string root, string crash)
    {
        string logs = Directory.CreateDirectory(Path.Combine(root, "Logs")).FullName;
        string latest = Path.Combine(logs, "Latest.log");
        string prefs = Path.Combine(root, "MelonPreferences.cfg");
        const int mib = 1024 * 1024;
        File.WriteAllText(latest, "skip" + new string('l', 4 * mib - 4) + "TAIL");
        File.Copy(latest, Path.Combine(logs, "latest-copy.log"));
        using var liveLog = File.Open(latest, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        File.WriteAllText(prefs, new string('p', 512 * 1024 + 7));
        File.WriteAllText(Path.Combine(crash, "exit_1000_pid2_r6.txt"), "exit-report");
        File.WriteAllText(Path.Combine(crash, "ignore.txt"), "not-a-report");
        File.WriteAllText(Path.Combine(crash, "exit_999_pid2_r6.txt"), new string('x', 4 * mib));
        File.SetLastWriteTimeUtc(Path.Combine(crash, "exit_999_pid2_r6.txt"), DateTime.UtcNow.AddDays(-30));
        for (int i = 1; i <= 3; i++)
        {
            string path = Path.Combine(logs, "prev" + i + ".log");
            File.WriteAllText(path, i == 3 ? "skip" + new string('h', 2 * mib) : "prev" + i);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(i - 4));
        }
        using var output = new MemoryStream();
        MobileDiagnosticsCore.WriteDiagnosticZip(output, new DiagnosticZipInputs
        {
            DeviceInfo = "device-marker",
            SaveDiagnostics = "save-meta-marker",
            LatestLog = latest,
            LogsDirectory = logs,
            Preferences = prefs,
            CrashDirectory = crash
        });
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        string Read(string name)
        {
            using var reader = new StreamReader(zip.GetEntry(name).Open());
            return reader.ReadToEnd();
        }
        Checks.Check(Read("device_info.txt") == "device-marker" && Read("save_diagnostics.txt") == "save-meta-marker"
            && Read("Latest.log").Length == 4 * mib && Read("Latest.log").EndsWith("TAIL")
            && zip.GetEntry("MelonPreferences.cfg")?.Length == 512 * 1024,
            "diagnostic ZIP includes both summaries and capped logs and preferences");
        Checks.Check(zip.GetEntry("Logs/prev3.log")?.Length == 2 * mib && Read("Logs/prev2.log") == "prev2"
            && zip.GetEntry("Logs/Latest.log") == null && zip.GetEntry("Logs/latest-copy.log") == null
            && zip.Entries.Count(entry => entry.FullName.StartsWith("Logs/")) == 2,
            "diagnostic ZIP skips the identical Latest.log copy and selects two previous logs");
        var reports = zip.Entries.Where(entry => entry.FullName.StartsWith("CrashReports/")).ToArray();
        Checks.Check(reports.Any(entry => entry.Name.StartsWith("freeze_"))
            && reports.Any(entry => entry.Name.StartsWith("unhandled_"))
            && Read("CrashReports/exit_1000_pid2_r6.txt") == "exit-report"
            && reports.Sum(entry => entry.Length) <= 4 * mib
            && zip.GetEntry("CrashReports/ignore.txt") == null
            && zip.GetEntry("CrashReports/exit_999_pid2_r6.txt") == null,
            "diagnostic ZIP includes the three kinds of report within the total crash budget");
    }
}

internal static class ArtifactChecks
{
    // Forge (ShopForge tag), Ammo (PayableWorkshopBarrel / PayableComponent._owner / FireTower),
    // Mead (Baker), the world bindings (EnemyManager / Wave / Wallet.InfiniteMoney) and the
    // farm-cat block (Cat / Farmhouse / Pool / Holder / Mover / coroutine bridge) must
    // actually land in the built artifact; mere compilation of dead code would not prove the
    // linked sources kept them.
    private static readonly string[] RequiredTypes =
    {
        "Il2Cpp.Player", "Il2Cpp.Payable", "Il2Cpp.PayableComponent", "Il2Cpp.PayableWorkshopBarrel",
        "Il2Cpp.FireTower", "Il2Cpp.Baker", "Il2Cpp.CurrencyType", "Il2Cpp.Managers",
        "Il2Cpp.World", "Il2Cpp.NetworkBigBoss",
        "Il2Cpp.EnemyManager", "Il2Cpp.Wave", "Il2Cpp.Wallet",
        "Il2Cpp.Cat", "Il2Cpp.Farmhouse", "Il2Cpp.Pool", "Il2Cpp.Holder",
        "Il2Cpp.ConstructionBuildingComponent", "Il2Cpp.Boat",
        "Il2Cpp.SteedAbility", "Il2Cpp.BuffUnitsSteedAbility", "Il2Cpp.GlideMovementSteedAbility",
        "Il2Cpp.SpeedBoostSteedAbility", "Il2Cpp.SummonGhostSteedAbility",
        "Il2Cpp.HermesStaff", "Il2Cpp.ItemOfPower", "_StartAbilityRoutine_d__17",
        "Il2Cpp.ForestItem", "Il2Cpp.Forest", "Il2Cpp.Grass",
        "Il2Cpp.PopulationController", "Il2Cpp.Deer", "Il2Cpp.Steed", "Il2Cpp.Hind", "Il2Cpp.Game",
        "Il2Cpp.BiomeHolder", "Il2Cpp.BiomeData", "Il2Cpp.Character", "Il2Cpp.Mover",
        "Il2Cpp.Droppable", "Il2Cpp.Kingdom", "Il2Cpp.StateMachine", "Il2Cpp.Side",
        "Il2Cpp.Embarkee", "Il2Cpp.IslandSaveData", "Il2Cpp.Game", "Il2Cpp.Farmland", "Il2Cpp.GAPS",
        "Il2Cpp.Level", "Il2Cpp.LevelConfig", "Il2Cpp.LevelLayout", "Il2Cpp.LevelBlock",
        "Il2Cpp.LevelBlockGroup", "Il2Cpp.IntRange", "Il2Cpp.ContentLayers", "Il2Cpp.Persistent",
        "Il2Cpp.PoolStamper", "Il2Cpp.Tile",
        "MelonLoader.Support.MonoEnumeratorWrapper", "Il2CppSystem.Collections.IEnumerator"
    };

    private static readonly string[] RequiredMembers =
    {
        "get__payState", "get_actionState", "get_TunnelInput", "get_hasLocalAuthority",
        "get_timeBetweenCoins", "set_timeBetweenCoins", "get_selectedPayable", "get_coins",
        "get_Price", "get_priceIncrease", "get_Currency", "get_interactingPlayer",
        "get_playerPayDistance", "get_forceBlockPayment", "get_HasWorldAuth", "get_world",
        "get_gameLayer", "get__owner", "CanPay", "CanSelect", "PlayerPayPoint", "CompareTag",
        "TryCast", "get_Pointer",
        "set_InfiniteMoney", "RoundToInt",
        "get__cooldown", "set__cooldown",
        "get__itemCooldown", "set__itemCooldown", "get___1__state", "get___4__this",
        "get_maxWorkers", "set_maxWorkers", "get_maxKnights", "set_maxKnights",
        "get_maxPikemen", "set_maxPikemen", "get_maxFarmers", "set_maxFarmers",
        "get_blocks", "get__levelEdges", "get_groupOne", "get_groupTwo", "get_groupThree",
        "get_absoluteCenter", "get_cameraBlockMarker", "get_isDangerSource", "get_persistObject",
        "get_path", "get_targetPool", "get_noGround", "get_childCount", "GetChild", "GetComponents",
        "il2cpp_class_get_name_", "TotalWidth",
        "FastSpawn", "DespawnOrDestroy", "get_catPrefab", "GetBorderSideIntact",
        "get_controlsForestSize", "get_removedByForest", "get_removeDelay", "get__forest",
        "get_density", "set_density", "get_winterDensityDefault", "set_winterDensityDefault",
        "get_winterDensitySpecial", "set_winterDensitySpecial", "get__actualUpdateInterval", "set__actualUpdateInterval",
        "get_prefab", "get_useBiomeCritters", "get_enabled", "get_gameObject", "get_scene", "get_handle",
        "get_transform", "get_activeInHierarchy", "IsChildOf", "GetComponent", "GetInstanceID",
        "get_Inst", "get_GreeceBiomeIndex", "get_BiomeIndex", "get_playingOrInMenuWithClient", "get_game",
        "get_thicketSpacing", "set_thicketSpacing", "get__grassWithThicket",
        "get__thicket", "RemoveThicket", "GetComponentsInChildren", "get_color", "set_color"
    };

    private static readonly string[] RequiredAssemblies =
    {
        "Assembly-CSharp", "MelonLoader", "0Harmony", "Il2CppInterop.Runtime"
    };

    // Explicit registration contract: name -> declared parameter count. The Hold handlers are
    // private static; the enemy prefixes are public static (Probe passes them to HarmonyMethod
    // by name), so the access requirement is checked per type and not copied across.
    private static readonly Dictionary<string, int> RequiredHoldHandlers = new Dictionary<string, int>
    {
        { "UpdatePayState_Prefix", 4 },
        { "UpdatePayState_Postfix", 3 },
        { "UpdatePayState_Finalizer", 3 },
        { "PerformPay_Postfix", 1 }
    };

    private static readonly Dictionary<string, int> RequiredWorldHandlers = new Dictionary<string, int>
    {
        { "AddEnemies_Prefix", 1 },
        { "GetEnemies_Prefix", 3 }
    };

    internal static void Run(string dllPath, string expectedVersion)
    {
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        CheckMobileDiagnosticsArtifact(pe, reader);
        CheckPlayerSpeedArtifact(pe, reader);
        CheckLanDirectConnectArtifact(pe, reader);
        CheckHermesShadeArtifact(reader);
        CheckBackgroundWallExtendArtifact(pe, reader);
        CheckNoBrokenSidedFloatAccessors(pe, reader);

        bool dontPatchAll = false;
        string targetFramework = null;
        string melonVersion = null;
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (AttributeTypeName(reader, attribute.Constructor) == "MelonLoader.MelonInfoAttribute")
            {
                var value = reader.GetBlobReader(attribute.Value);
                if (value.ReadUInt16() == 1)
                {
                    value.ReadSerializedString();
                    value.ReadSerializedString();
                    melonVersion = value.ReadSerializedString();
                }
            }
            if (AttributeTypeName(reader, attribute.Constructor) == "MelonLoader.HarmonyDontPatchAllAttribute")
                dontPatchAll = true;
            if (AttributeTypeName(reader, attribute.Constructor) == "System.Runtime.Versioning.TargetFrameworkAttribute")
            {
                var value = reader.GetBlobReader(attribute.Value);
                if (value.ReadUInt16() == 1) targetFramework = value.ReadSerializedString();
            }
        }
        string projectVersion = System.Xml.Linq.XDocument.Load(Path.Combine(Checks.RepositoryRoot(), "android", "OhMyMods.AndroidProbe.csproj"))
            .Descendants("Version").Single().Value;
        Checks.Check(melonVersion == projectVersion, "MelonInfo version matches csproj Version");
        Checks.Check(dontPatchAll, "artifact carries MelonLoader.HarmonyDontPatchAll");
        Checks.Check(targetFramework == ".NETCoreApp,Version=v6.0",
            "device artifact targets the actual net6 loader runtime");

        // The shared bank joins the existing firearm save/load owners; compiling the
        // bank types alone must not leave these producer calls behind a platform cut.
        var persistence = FindType(reader, "KingdomEnhancedMod", "MusketeerPersistence");
        foreach (var bridge in new[]
        {
            (Owner: "GetIdPatch", Handler: "After", Callee: "ObserveId"),
            (Owner: "PopPatch", Handler: "Before", Callee: "BeginPop"),
            (Owner: "PopPatch", Handler: "Finally", Callee: "EndPop"),
            (Owner: "CreatePatch", Handler: "After", Callee: "Created"),
            (Owner: "VirginPatch", Handler: "After", Callee: "SceneApplied")
        })
        {
            TypeDefinitionHandle owner = persistence.IsNil ? default
                : reader.GetTypeDefinition(persistence).GetNestedTypes()
                    .FirstOrDefault(handle => reader.GetString(reader.GetTypeDefinition(handle).Name) == bridge.Owner);
            Checks.Check(!owner.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(owner),
                bridge.Handler, bridge.Callee, "KingdomEnhancedMod.SharedBankNative"),
                "shared bank producer bridge retained: " + bridge.Owner + "." + bridge.Callee);
        }

        var crown = FindType(reader, "KingdomEnhancedMod", "PatchRoles_CrownStealer");
        Checks.Check(!crown.IsNil, "artifact links the shared Crown source");
        CheckHandlers(reader, crown, new Dictionary<string, int> { { "Awake_Prefix", 1 } }, MethodAttributes.Public, "public static");
        foreach (string field in new[] { "walkSpeed", "runSpeed", "jumpSpeed", "chargeSpeed", "wallJumpForce", "chargeJumpForce" })
            Checks.Check(HasMemberReference(reader, "Il2Cpp.CrownStealer", "get_" + field)
                && HasMemberReference(reader, "Il2Cpp.CrownStealer", "set_" + field), "Crown calls the real interop accessors for " + field);
        var recruit = FindType(reader, "KingdomEnhancedMod", "PatchRoles_KnightRecruitRange");
        Checks.Check(!recruit.IsNil, "artifact links the shared Knight parameter source");
        if (!recruit.IsNil)
        {
            var nested = reader.GetTypeDefinition(recruit).GetNestedTypes().Where(h => reader.GetString(reader.GetTypeDefinition(h).Name)
                == "Kingdom_FetchArchersForJob_RecruitRange_Patch").ToArray();
            Checks.Check(nested.Length == 1, "the exact shared private recruit wrapper is present once");
            if (nested.Length == 1)
                CheckHandlers(reader, nested[0], new Dictionary<string, int> { { "Prefix", 2 } }, MethodAttributes.Private, "private static");
        }

        var roleNinja = FindType(reader, "KingdomEnhancedMod", "NinjaStyleScale_Patch");
        Checks.Check(!roleNinja.IsNil, "artifact links shared Ninja scale handlers");
        if (!roleNinja.IsNil)
        {
            CheckHandlers(reader, roleNinja, new Dictionary<string, int> { { "OnStyleSwap_Postfix", 2 }, { "SetAnimation_Postfix", 2 },
                { "ApplyData_Postfix", 1 }, { "DeserializeFromData_Postfix", 1 }, { "Apply", 2 } }, MethodAttributes.Private, "private static");
            Checks.Check(BodyCallsMethod(pe, reader, reader.GetTypeDefinition(roleNinja), "Apply", "Register", "KingdomEnhancedMod.GreekScaleScope"),
                "Ninja uses direct shared registration without a holder adapter");
            Console.WriteLine("METADATA_BINDING NinjaStyleScale_Patch.Apply->ScaleRegistryHolder.Register="
                + BodyCallsMethod(pe, reader, reader.GetTypeDefinition(roleNinja), "Apply", "Register", "KingdomEnhancedMod.ScaleRegistryHolder"));
        }
        foreach (string roleType in new[] { "GreeceBankerScale_Patch", "HermitScale_Patch", "DogScale_Patch" })
        {
            var role = FindType(reader, "KingdomEnhancedMod", roleType);
            Checks.Check(!role.IsNil, "artifact links shared " + roleType);
            if (!role.IsNil)
            {
                Checks.Check(BodyCallsMethod(pe, reader, reader.GetTypeDefinition(role), "OnEnable_Postfix", "Register", "KingdomEnhancedMod.GreekScaleScope"),
                    roleType + " registers directly with the shared scope");
                Console.WriteLine("METADATA_BINDING " + roleType + ".OnEnable_Postfix->ScaleRegistryHolder.Register="
                    + BodyCallsMethod(pe, reader, reader.GetTypeDefinition(role), "OnEnable_Postfix", "Register", "KingdomEnhancedMod.ScaleRegistryHolder"));
            }
        }
        var hermitScale = FindType(reader, "KingdomEnhancedMod", "HermitScale_Patch");
        Checks.Check(!hermitScale.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(hermitScale),
            "OnDestroy_Postfix", "Unregister", "KingdomEnhancedMod.GreekScaleScope"),
            "Hermit OnDestroy unregisters directly with GreekScaleScope, preserving the Android ownership boundary");
        Checks.Check(HasMemberReference(reader, "Il2Cpp.Ninja", "get_APIsFisher")
            && HasMemberReference(reader, "UnityEngine.Animator", "GetBool"), "Ninja reads real dynamic API key and final Animator bool");

        var pet = FindType(reader, "KingdomEnhancedMod", "PatchRoles_PetGuard");
        var hermit = FindType(reader, "KingdomEnhancedMod", "PatchRoles_Hermit");
        var aggregate = FindType(reader, "KingdomEnhancedMod", "AndroidPetProtectionHooks");
        Checks.Check(!pet.IsNil && !hermit.IsNil && !aggregate.IsNil, "artifact links both shared receipts and the thin aggregate");
        if (!pet.IsNil)
        {
            var definition = reader.GetTypeDefinition(pet);
            var methods = definition.GetMethods().Select(h => reader.GetString(reader.GetMethodDefinition(h).Name)).ToHashSet();
            foreach (string helper in new[] { "RecallStolenPets", "RecallDogs", "RecallHermits" })
                Checks.Check(methods.Contains(helper), "Android PetGuard links " + helper);
            Checks.Check(BodyCallsMethod(pe, reader, definition, "Tick", "TickRecall", "KingdomEnhancedMod.PatchRoles_PetGuard"),
                "protection Tick drives automatic recall");
        }
        if (!aggregate.IsNil)
        {
            var definition = reader.GetTypeDefinition(aggregate);
            Checks.Check(BodyCallsMethod(pe, reader, definition, "OnEnablePostfix", "Postfix", "KingdomEnhancedMod.Droppable_OnEnable_HermitPickupPolicy_Patch")
                && BodyCallsMethod(pe, reader, definition, "OnEnablePostfix", "Postfix", "KingdomEnhancedMod.Droppable_OnEnable_PetGuard_Patch"),
                "enable aggregate calls the two original shared lifecycle handlers");
            Checks.Check(BodyCallsMethod(pe, reader, definition, "OnDisablePrefix", "Prefix", "KingdomEnhancedMod.Droppable_OnDisable_HermitPickupPolicy_Patch")
                && BodyCallsMethod(pe, reader, definition, "OnDisablePrefix", "Prefix", "KingdomEnhancedMod.Droppable_OnDisable_PetGuard_Patch"),
                "disable aggregate calls the two original shared lifecycle handlers");
        }

        CheckProfessionCombatRegistrations(pe, reader, expectedVersion);

        var hold = FindType(reader, "KingdomEnhancedMod", "PatchPlayer_HoldPurchase");
        Checks.Check(!hold.IsNil, "artifact contains linked PatchPlayer_HoldPurchase");
        CheckHandlers(reader, hold, RequiredHoldHandlers, MethodAttributes.Private, "private static");

        var world = FindType(reader, "KingdomEnhancedMod", "PatchWorld_EnemyManager");
        Checks.Check(!world.IsNil, "artifact contains linked PatchWorld_EnemyManager");
        CheckHandlers(reader, world, RequiredWorldHandlers, MethodAttributes.Public, "public static");

        // Farm-cat block (linked PatchWorld_FarmCats / FarmCatMovement / GreekScaleScope) and the
        // Operator's explicit registration targets. The Android build must contain no
        // empty ScaleRegistryHolder stand-in. G1 links the real shared registry/driver;
        // FarmCats still binds directly to GreekScaleScope at its Android boundary.
        Checks.Check(!FindType(reader, "KingdomEnhancedMod", "PatchWorld_FarmCats").IsNil, "artifact contains linked PatchWorld_FarmCats");
        Checks.Check(!FindType(reader, "KingdomEnhancedMod", "FarmCatMovement").IsNil, "artifact contains linked FarmCatMovement");
        Checks.Check(!FindType(reader, "KingdomEnhancedMod", "GreekScaleScope").IsNil, "artifact contains linked GreekScaleScope");
        var registry = FindType(reader, "KingdomEnhancedMod", "ScaleRegistryHolder");
        Checks.Check(!registry.IsNil, "artifact contains the real shared ScaleRegistryHolder");
        if (!registry.IsNil)
        {
            var definition = reader.GetTypeDefinition(registry);
            Checks.Check(TypeName(reader, definition.BaseType) == "UnityEngine.MonoBehaviour",
                "shared registry is the real injectable MonoBehaviour, not an empty stand-in");
            Checks.Check(BodyCallsMethod(pe, reader, definition, "Register", "Register", "KingdomEnhancedMod.GreekScaleScope")
                && BodyCallsMethod(pe, reader, definition, "Unregister", "Unregister", "KingdomEnhancedMod.GreekScaleScope")
                && BodyCallsMethod(pe, reader, definition, "LateUpdate", "MaintainRegisteredY", "KingdomEnhancedMod.GreekScaleScope"),
                "shared Register/Unregister/LateUpdate bind the one real GreekScaleScope owner");
            Checks.Check(BodyCallsTarget(pe, reader, definition, "EnsureCreated", "Il2CppInterop.Runtime.Injection.ClassInjector", "IsTypeRegisteredInIl2Cpp")
                && BodyCallsTarget(pe, reader, definition, "EnsureCreated", "Il2CppInterop.Runtime.Injection.ClassInjector", "RegisterTypeInIl2Cpp")
                && BodyCallsTarget(pe, reader, definition, "EnsureCreated", "UnityEngine.GameObject", ".ctor")
                && BodyCallsTarget(pe, reader, definition, "EnsureCreated", "UnityEngine.GameObject", "AddComponent", "KingdomEnhancedMod.ScaleRegistryHolder"),
                "EnsureCreated really registers/injects and creates AddComponent<ScaleRegistryHolder>");
            Checks.Check(BodyCallsMethod(pe, reader, definition, "QueueShieldEquip", "EnsureCreated", "KingdomEnhancedMod.ScaleRegistryHolder")
                && BodyCallsMethod(pe, reader, definition, "Update", "TryEquipShieldAfterRegistration", "KingdomEnhancedMod.Worker_OnEnable_Patch"),
                "real registry retains its post-registration shield queue path");
        }
        var farm = reader.GetTypeDefinition(FindType(reader, "KingdomEnhancedMod", "PatchWorld_FarmCats"));
        Checks.Check(BodyCallsMethod(pe, reader, farm, "EnsureCatScale", "Register", "KingdomEnhancedMod.GreekScaleScope")
            && !BodyCallsMethod(pe, reader, farm, "EnsureCatScale", "Register", "KingdomEnhancedMod.ScaleRegistryHolder"),
            "Android FarmCats still uses GreekScaleScope directly when the real registry is present");
        CheckHandlers(reader, FindType(reader, "KingdomEnhancedMod", "PatchWorld_FarmCats"),
            new Dictionary<string, int> { { "Schedule", 1 } }, MethodAttributes.Public, "public static");
        CheckHandlers(reader, FindType(reader, "KingdomEnhancedMod", "Cat_OnEnable_FarmMovement_Patch"),
            new Dictionary<string, int> { { "Postfix", 2 } }, MethodAttributes.Assembly, "internal static");
        CheckHandlers(reader, FindType(reader, "KingdomEnhancedMod", "Cat_OnDisable_FarmMovement_Patch"),
            new Dictionary<string, int> { { "Prefix", 1 } }, MethodAttributes.Assembly, "internal static");
        CheckHandlers(reader, FindType(reader, "KingdomEnhancedMod", "Cat_Update_FarmMovement_Patch"),
            new Dictionary<string, int> { { "Postfix", 2 } }, MethodAttributes.Assembly, "internal static");
        CheckHandlers(reader, FindType(reader, "OhMyMods.AndroidProbe", "Probe"),
            new Dictionary<string, int> { { "FarmCatsWorldLoaded", 1 } }, MethodAttributes.Private, "private static");
        CheckHandlers(reader, FindType(reader, "BepInEx.Unity.IL2CPP.Utils.Collections", "AndroidCoroutine"),
            new Dictionary<string, int> { { "WrapToIl2Cpp", 1 } }, MethodAttributes.Assembly, "internal static");
        Checks.Check(HasConstructorReference(reader, "MelonLoader.Support.MonoEnumeratorWrapper"),
            "MonoEnumeratorWrapper(IEnumerator) ctor is referenced by the coroutine bridge");
        Checks.Check(HasConstructorReference(reader, "Il2CppSystem.Collections.IEnumerator"),
            "Il2CppSystem.Collections.IEnumerator(IntPtr) ctor is referenced by the coroutine bridge");

        // Fast-build block (linked PatchWorld_Construction): the shared prefix must land in the
        // artifact, take ConstructionBuildingComponent as its target and really call the interop
        // rate setter. Which native method the Operator registers it on is Probe's registration
        // evidence, not something this metadata snapshot can re-derive.
        var construction = FindType(reader, "KingdomEnhancedMod", "PatchWorld_Construction");
        Checks.Check(!construction.IsNil, "artifact contains linked PatchWorld_Construction");
        CheckHandlers(reader, construction, new Dictionary<string, int> { { "Prefix", 1 } }, MethodAttributes.Public, "public static");
        if (!construction.IsNil)
            Checks.Check(SignatureTypes(reader, reader.GetTypeDefinition(construction), "Prefix") == "Il2Cpp.ConstructionBuildingComponent",
                "the fast-build Prefix patches ConstructionBuildingComponent (its single parameter)");
        Checks.Check(HasMemberReference(reader, "Il2Cpp.ConstructionBuildingComponent", "set__autoBuildRate"),
            "the fast-build prefix really calls the Il2Cpp _autoBuildRate setter");

        // Steed-cooldown block (android/PatchRide_SteedCooldown.cs, adapted source): the four
        // prefixes plus the shared Finalizer must land in the artifact and carry no Harmony
        // attributes — the Operator registers them explicitly, like the Hold handlers.
        var cooldown = FindType(reader, "KingdomEnhancedMod", "PatchRide_SteedCooldown");
        Checks.Check(!cooldown.IsNil, "artifact contains PatchRide_SteedCooldown");
        CheckHandlers(reader, cooldown, new Dictionary<string, int>
        {
            { "BasePrefix", 2 }, { "BuffPrefix", 2 }, { "GlidePrefix", 2 }, { "SpeedPrefix", 2 }, { "Finalizer", 2 }
        }, MethodAttributes.Assembly, "internal static");
        if (!cooldown.IsNil)
        {
            bool cooldownHarmonyAttribute = false;
            foreach (var handle in reader.GetTypeDefinition(cooldown).GetMethods())
            {
                var method = reader.GetMethodDefinition(handle);
                foreach (var attributeHandle in method.GetCustomAttributes())
                    if (AttributeTypeName(reader, reader.GetCustomAttribute(attributeHandle).Constructor).StartsWith("HarmonyLib."))
                        cooldownHarmonyAttribute = true;
            }
            Checks.Check(!cooldownHarmonyAttribute, "PatchRide_SteedCooldown carries no Harmony attributes (explicit registration only)");
            var cooldownDefinition = reader.GetTypeDefinition(cooldown);
            foreach (string prefix in new[] { "BasePrefix", "BuffPrefix", "GlidePrefix", "SpeedPrefix" })
                Checks.Check(SignatureTypes(reader, cooldownDefinition, prefix) == "Il2Cpp.SteedAbility,Borrow&",
                    prefix + "(SteedAbility, out Borrow) signature (Harmony __instance/__state shape)");
            Checks.Check(SignatureTypes(reader, cooldownDefinition, "Finalizer") == "System.Exception,Borrow",
                "Finalizer(Exception, Borrow) signature returns the original exception");
        }

        // Staff base-cooldown block (android/PatchDivine_StaffCooldown.cs, adapted source): the
        // two prefixes plus the shared Finalizer must land in the artifact with the nested
        // state-machine and ItemOfPower interop shapes and carry no Harmony attributes — the
        // Operator registers them explicitly on the Probe handler names, like the Hold handlers.
        var staffPatch = FindType(reader, "KingdomEnhancedMod", "PatchDivine_StaffCooldown");
        Checks.Check(!staffPatch.IsNil, "artifact contains PatchDivine_StaffCooldown");
        CheckHandlers(reader, staffPatch, new Dictionary<string, int>
        {
            { "RoutinePrefix", 2 }, { "CanCancelPrefix", 2 }, { "Finalizer", 2 }
        }, MethodAttributes.Assembly, "internal static");
        if (!staffPatch.IsNil)
        {
            bool staffHarmonyAttribute = false;
            foreach (var handle in reader.GetTypeDefinition(staffPatch).GetMethods())
            {
                var method = reader.GetMethodDefinition(handle);
                foreach (var attributeHandle in method.GetCustomAttributes())
                    if (AttributeTypeName(reader, reader.GetCustomAttribute(attributeHandle).Constructor).StartsWith("HarmonyLib."))
                        staffHarmonyAttribute = true;
            }
            Checks.Check(!staffHarmonyAttribute, "PatchDivine_StaffCooldown carries no Harmony attributes (explicit registration only)");
            var staffDefinition = reader.GetTypeDefinition(staffPatch);
            Checks.Check(SignatureTypes(reader, staffDefinition, "RoutinePrefix") == "_StartAbilityRoutine_d__17,Borrow&",
                "RoutinePrefix(_StartAbilityRoutine_d__17, out Borrow) binds the nested state machine (Harmony __instance/__state shape)");
            Checks.Check(SignatureTypes(reader, staffDefinition, "CanCancelPrefix") == "Il2Cpp.ItemOfPower,Borrow&",
                "CanCancelPrefix(ItemOfPower, out Borrow) binds the shared item base (Harmony __instance/__state shape)");
            Checks.Check(SignatureTypes(reader, staffDefinition, "Finalizer") == "System.Exception,Borrow",
                "Finalizer(Exception, Borrow) signature returns the original exception");
        }

        // Fast-forest-recede block (shared il2cpp/PatchWorld_FastForestRecede.cs linked with an
        // #if ANDROID alias header, plus the kept wrapper name so the PC auto-patch surface
        // survives): the shared class, the typed ForestItem/ref-float Prefix shape, the class
        // attribute target and the interop members the shared source consumes must land in the
        // artifact. Dead compiled-away code would not prove any of this.
        var fastForest = FindType(reader, "KingdomEnhancedMod", "PatchWorld_FastForestRecede");
        Checks.Check(!fastForest.IsNil, "artifact contains the shared PatchWorld_FastForestRecede");
        CheckHandlers(reader, fastForest, new Dictionary<string, int> { { "ScaleForestRecedeDelay", 2 } },
            MethodAttributes.Assembly, "internal static");
        if (!fastForest.IsNil)
            Checks.Check(SignatureTypes(reader, reader.GetTypeDefinition(fastForest), "ScaleForestRecedeDelay")
                == "Il2Cpp.ForestItem,System.Single&",
                "ScaleForestRecedeDelay(Il2Cpp.ForestItem, ref float) binds the typed ANDROID alias");
        var forestPatch = FindType(reader, "KingdomEnhancedMod", "ForestItem_FadeAndRemove_OptionalVegetation_Patch");
        Checks.Check(!forestPatch.IsNil, "artifact contains the kept forest wrapper");
        CheckHandlers(reader, forestPatch, new Dictionary<string, int> { { "Prefix", 2 } }, MethodAttributes.Assembly, "internal static");
        if (!forestPatch.IsNil)
        {
            var forestPatchDefinition = reader.GetTypeDefinition(forestPatch);
            var wrapperMethods = new HashSet<string>();
            foreach (var handle in forestPatchDefinition.GetMethods())
                wrapperMethods.Add(reader.GetString(reader.GetMethodDefinition(handle).Name));
            Checks.Check(wrapperMethods.SetEquals(new[] { "Prefix" }),
                "the kept wrapper is prefix-only (no postfix/finalizer state debt)");
            Checks.Check(SignatureTypes(reader, forestPatchDefinition, "Prefix") == "Il2Cpp.ForestItem,System.Single&",
                "Prefix(Il2Cpp.ForestItem, ref float delay) binds the typed ANDROID alias and the by-ref delay");
            Checks.Check(HasClassHarmonyPatchTarget(reader, forestPatchDefinition, "ForestItem", "FadeAndRemove"),
                "the wrapper keeps the [HarmonyPatch(typeof(ForestItem), FadeAndRemove)] class attribute for PC auto-patch");
            Checks.Check(BodyCallsMethod(pe, reader, forestPatchDefinition, "Prefix",
                    "ScaleForestRecedeDelay", "KingdomEnhancedMod.PatchWorld_FastForestRecede"),
                "the wrapper Prefix really calls the shared PatchWorld_FastForestRecede helper");
        }

        // Deer-population block (shared il2cpp/PatchWorld_DeerPopulation.cs linked with the
        // #if ANDROID alias header, the Android opt-in gate and the captured scope evidence):
        // the shared class, the typed class-attribute target, the internal
        // prefix/postfix/finalizer handler shapes and the real calls into the shared helper
        // must land in the artifact. Android registration is explicit through Probe, which the
        // source-level ProbeChecks pin separately.
        var deer = FindType(reader, "KingdomEnhancedMod", "PatchWorld_DeerPopulation");
        Checks.Check(!deer.IsNil, "artifact contains the shared PatchWorld_DeerPopulation");
        var deerPatch = FindType(reader, "KingdomEnhancedMod", "PopulationController_Update_DeerPopulation_Patch");
        Checks.Check(!deerPatch.IsNil, "artifact contains the deer patch wrapper");
        CheckHandlers(reader, deerPatch, new Dictionary<string, int>
        {
            { "Prefix", 2 }, { "Postfix", 1 }, { "Finalizer", 2 }
        }, MethodAttributes.Assembly, "internal static");
        if (!deerPatch.IsNil)
        {
            var deerPatchDefinition = reader.GetTypeDefinition(deerPatch);
            Checks.Check(SignatureTypes(reader, deerPatchDefinition, "Prefix") == "Il2Cpp.PopulationController,Lease&",
                "Prefix(Il2Cpp.PopulationController, out Lease) binds the typed ANDROID alias and the Harmony __state");
            Checks.Check(SignatureTypes(reader, deerPatchDefinition, "Postfix") == "Lease",
                "Postfix(Lease) binds the shared lease state");
            Checks.Check(SignatureTypes(reader, deerPatchDefinition, "Finalizer") == "System.Exception,Lease",
                "Finalizer(Exception, Lease) returns the original exception");
            Checks.Check(HasClassHarmonyPatchTarget(reader, deerPatchDefinition, "PopulationController", "Update"),
                "the wrapper keeps the [HarmonyPatch(typeof(PopulationController), Update)] class attribute for PC auto-patch");
            Checks.Check(BodyCallsMethod(pe, reader, deerPatchDefinition, "Prefix",
                    "Begin", "KingdomEnhancedMod.PatchWorld_DeerPopulation"),
                "the wrapper Prefix really calls the shared Begin helper");
            Checks.Check(BodyCallsMethod(pe, reader, deerPatchDefinition, "Postfix",
                    "Restore", "KingdomEnhancedMod.PatchWorld_DeerPopulation"),
                "the wrapper Postfix really calls the shared Restore helper");
        }
        var modConfig = FindType(reader, "KingdomEnhancedMod", "ModConfig");
        bool deerEntry = false;
        bool denseEntry = false;
        if (!modConfig.IsNil)
            foreach (var handle in reader.GetTypeDefinition(modConfig).GetFields())
            {
                string fieldName = reader.GetString(reader.GetFieldDefinition(handle).Name);
                if (fieldName == "DeerPopulationEnabled") deerEntry = true;
                if (fieldName == "DenseThicketsEnabled") denseEntry = true;
            }
        Checks.Check(deerEntry, "the fifteenth ModConfig entry field DeerPopulationEnabled lands in the artifact");
        Checks.Check(denseEntry, "the sixteenth ModConfig entry field DenseThicketsEnabled lands in the artifact");

        // Dense-thickets block (shared il2cpp/PatchWorld_OptionalVegetation.cs linked with the
        // #if ANDROID alias header, the FX-seam cut, the default-off debt-free gate and the
        // three single-save config writers): the shared class surface, the three wrapper types,
        // the typed handler shapes and the real calls into the shared helpers must land in the
        // artifact, without carrying the dense-thicket FX fade path.
        var dense = FindType(reader, "KingdomEnhancedMod", "PatchWorld_OptionalVegetation");
        Checks.Check(!dense.IsNil, "artifact contains the shared PatchWorld_OptionalVegetation");
        if (!dense.IsNil)
        {
            var denseMethods = new HashSet<string>();
            foreach (var handle in reader.GetTypeDefinition(dense).GetMethods())
                denseMethods.Add(reader.GetString(reader.GetMethodDefinition(handle).Name));
            Checks.Check(denseMethods.Contains("BeginCanSpawn") && denseMethods.Contains("FinishCanSpawn")
                && denseMethods.Contains("AbortCanSpawn") && denseMethods.Contains("OnThicketAdded")
                && denseMethods.Contains("OnNativeRemoveThicket") && denseMethods.Contains("OnThicketRemoved")
                && denseMethods.Contains("Tick") && denseMethods.Contains("TrySetDenseThickets")
                && denseMethods.Contains("get_DenseStatus") && denseMethods.Contains("get_IsCleaning"),
                "the shared dense surface (hooks, Tick, TrySet and the panel status accessors) lands in the artifact");
            Checks.Check(!denseMethods.Contains("TryStartFxFade"),
                "Android dense thickets omit the native FX fade path");
            // Issue #146 color-responsibility fix: the Android receipt carries the per-layer
            // attempted/pending-intent arrays next to BaseColors/Applied and clears them in the
            // same paths (the typed ANDROID host checks the lifecycle; this pins the shipped shape).
            TypeDefinitionHandle denseRecord = default;
            foreach (var nestedHandle in reader.GetTypeDefinition(dense).GetNestedTypes())
            {
                if (reader.GetString(reader.GetTypeDefinition(nestedHandle).Name) == "ExtraThicket")
                {
                    denseRecord = nestedHandle;
                    break;
                }
            }
            Checks.Check(!denseRecord.IsNil, "the dense receipt nested type ExtraThicket lands in the artifact");
            if (!denseRecord.IsNil)
            {
                bool attemptedField = false, intentField = false;
                foreach (var fieldHandle in reader.GetTypeDefinition(denseRecord).GetFields())
                {
                    string fieldName = reader.GetString(reader.GetFieldDefinition(fieldHandle).Name);
                    if (fieldName == "Attempted") attemptedField = true;
                    if (fieldName == "PendingIntent") intentField = true;
                }
                Checks.Check(attemptedField && intentField,
                    "the Android receipt carries the attempted/pending-intent fields next to Applied");
            }
        }
        var denseCanSpawn = FindType(reader, "KingdomEnhancedMod", "World_CanSpawnThicket_OptionalVegetation_Patch");
        Checks.Check(!denseCanSpawn.IsNil, "artifact contains the dense CanSpawn wrapper");
        CheckHandlers(reader, denseCanSpawn, new Dictionary<string, int>
        {
            { "Prefix", 2 }, { "Postfix", 4 }, { "Finalizer", 2 }
        }, MethodAttributes.Assembly, "internal static");
        if (!denseCanSpawn.IsNil)
        {
            var denseCanSpawnDefinition = reader.GetTypeDefinition(denseCanSpawn);
            Checks.Check(SignatureTypes(reader, denseCanSpawnDefinition, "Prefix") == "Il2Cpp.World,CanSpawnLease&",
                "dense Prefix(World, out CanSpawnLease) binds the Harmony __state");
            Checks.Check(SignatureTypes(reader, denseCanSpawnDefinition, "Postfix") == "Il2Cpp.World,Il2Cpp.Grass,System.Boolean&,CanSpawnLease",
                "dense Postfix(World, Grass, ref bool, CanSpawnLease) binds the native window");
            Checks.Check(SignatureTypes(reader, denseCanSpawnDefinition, "Finalizer") == "System.Exception,CanSpawnLease",
                "dense Finalizer(Exception, CanSpawnLease) returns the original exception");
            Checks.Check(HasClassHarmonyPatchTarget(reader, denseCanSpawnDefinition, "World", "CanSpawnThicket"),
                "the dense CanSpawn wrapper keeps the [HarmonyPatch(typeof(World), CanSpawnThicket)] class attribute for PC auto-patch");
            Checks.Check(BodyCallsMethod(pe, reader, denseCanSpawnDefinition, "Prefix",
                    "BeginCanSpawn", "KingdomEnhancedMod.PatchWorld_OptionalVegetation"),
                "the dense CanSpawn Prefix really calls the shared BeginCanSpawn helper");
            Checks.Check(BodyCallsMethod(pe, reader, denseCanSpawnDefinition, "Postfix",
                    "FinishCanSpawn", "KingdomEnhancedMod.PatchWorld_OptionalVegetation"),
                "the dense CanSpawn Postfix really calls the shared FinishCanSpawn helper");
            Checks.Check(BodyCallsMethod(pe, reader, denseCanSpawnDefinition, "Finalizer",
                    "AbortCanSpawn", "KingdomEnhancedMod.PatchWorld_OptionalVegetation"),
                "the dense CanSpawn Finalizer really calls the shared AbortCanSpawn helper");
        }
        var denseAdded = FindType(reader, "KingdomEnhancedMod", "World_AddThicket_OptionalVegetation_Patch");
        Checks.Check(!denseAdded.IsNil, "artifact contains the dense AddThicket wrapper");
        CheckHandlers(reader, denseAdded, new Dictionary<string, int> { { "Postfix", 2 } }, MethodAttributes.Assembly, "internal static");
        if (!denseAdded.IsNil)
            Checks.Check(BodyCallsMethod(pe, reader, reader.GetTypeDefinition(denseAdded), "Postfix",
                    "OnThicketAdded", "KingdomEnhancedMod.PatchWorld_OptionalVegetation"),
                "the dense AddThicket Postfix really calls the shared OnThicketAdded helper");
        var denseRemove = FindType(reader, "KingdomEnhancedMod", "Grass_RemoveThicket_OptionalVegetation_Patch");
        Checks.Check(!denseRemove.IsNil, "artifact contains the dense RemoveThicket wrapper");
        CheckHandlers(reader, denseRemove, new Dictionary<string, int> { { "Prefix", 1 }, { "Postfix", 1 } },
            MethodAttributes.Assembly, "internal static");
        if (!denseRemove.IsNil)
        {
            var denseRemoveDefinition = reader.GetTypeDefinition(denseRemove);
            Checks.Check(HasClassHarmonyPatchTarget(reader, denseRemoveDefinition, "Grass", "RemoveThicket"),
                "the dense RemoveThicket wrapper keeps the [HarmonyPatch(typeof(Grass), RemoveThicket)] class attribute for PC auto-patch");
            Checks.Check(BodyCallsMethod(pe, reader, denseRemoveDefinition, "Prefix",
                    "OnNativeRemoveThicket", "KingdomEnhancedMod.PatchWorld_OptionalVegetation"),
                "the dense RemoveThicket Prefix really calls the shared OnNativeRemoveThicket helper");
            Checks.Check(BodyCallsMethod(pe, reader, denseRemoveDefinition, "Postfix",
                    "OnThicketRemoved", "KingdomEnhancedMod.PatchWorld_OptionalVegetation"),
                "the dense RemoveThicket Postfix really calls the shared OnThicketRemoved helper");
        }

        bool nightEntry = false;
        if (!modConfig.IsNil) foreach (var h in reader.GetTypeDefinition(modConfig).GetFields())
            if (reader.GetString(reader.GetFieldDefinition(h).Name) == "NightDepartureEnabled") nightEntry = true;
        Checks.Check(nightEntry, "the seventeenth real ModConfig entry NightDepartureEnabled lands in the artifact");

        // Issue #184 营地补员批：三个新 entry 字段 + 三份共享源的补丁/协调器/诊断类型
        // 与原生 static-storage 静态类（无 managed 泛型实例字段）都必须在产物里。
        bool populationEntry = false, capacityEntry = false, intervalEntry = false;
        if (!modConfig.IsNil) foreach (var h in reader.GetTypeDefinition(modConfig).GetFields())
        {
            string fieldName = reader.GetString(reader.GetFieldDefinition(h).Name);
            if (fieldName == "PopulationEnabled") populationEntry = true;
            if (fieldName == "BeggarCampCapacity") capacityEntry = true;
            if (fieldName == "BeggarSpawnIntervalSeconds") intervalEntry = true;
        }
        Checks.Check(populationEntry, "the eighteenth real ModConfig entry PopulationEnabled lands in the artifact");
        Checks.Check(capacityEntry, "the nineteenth real ModConfig entry BeggarCampCapacity lands in the artifact");
        Checks.Check(intervalEntry, "the twentieth real ModConfig entry BeggarSpawnIntervalSeconds lands in the artifact");
        var populationApply = FindType(reader, "KingdomEnhancedMod", "PopulationPerformanceApplyPatch");
        var populationCoordinator = FindType(reader, "KingdomEnhancedMod", "PopulationPerformanceCoordinator");
        var campAwakeEntry = FindType(reader, "KingdomEnhancedMod", "BeggarCamp_Awake_Patch");
        var beggarLifecycleEntry = FindType(reader, "KingdomEnhancedMod", "Beggar_PopulationLifecycle_Patch");
        var populationGrounding = FindType(reader, "KingdomEnhancedMod", "PopulationGrounding");
        Checks.Check(!populationApply.IsNil && !populationCoordinator.IsNil && !campAwakeEntry.IsNil
            && !beggarLifecycleEntry.IsNil && !populationGrounding.IsNil,
            "artifact contains the shared population entry shells, coordinator and grounding diagnostic");
        CheckHandlers(reader, populationApply, new Dictionary<string, int> { { "Postfix", 1 } },
            MethodAttributes.Public, "public static");
        CheckHandlers(reader, campAwakeEntry, new Dictionary<string, int>
        {
            { "Awake_Prefix", 1 }, { "Awake_Postfix", 1 }, { "OnDestroy_Prefix", 1 }
        }, MethodAttributes.Public, "public static");
        CheckHandlers(reader, beggarLifecycleEntry, new Dictionary<string, int>
        {
            { "OnEnable_Prefix", 1 }, { "OnDisable_Prefix", 1 }
        }, MethodAttributes.Public, "public static");
        foreach (var entry in new[]
        {
            (populationApply, "Postfix", "Il2Cpp.CampaignSaveData", "BeginScene"),
            (campAwakeEntry, "Awake_Prefix", "Il2Cpp.BeggarCamp", "CaptureProfile"),
            (campAwakeEntry, "Awake_Postfix", "Il2Cpp.BeggarCamp", "ConfigureCamp"),
            (campAwakeEntry, "OnDestroy_Prefix", "Il2Cpp.BeggarCamp", "ForgetCamp"),
            (beggarLifecycleEntry, "OnEnable_Prefix", "Il2Cpp.Beggar", "BeginBeggarIncarnation"),
            (beggarLifecycleEntry, "OnDisable_Prefix", "Il2Cpp.Beggar", "ForgetBeggar")
        })
        {
            if (entry.Item1.IsNil) continue;
            var definition = reader.GetTypeDefinition(entry.Item1);
            Checks.Check(SignatureTypes(reader, definition, entry.Item2) == entry.Item3,
                "population handler " + entry.Item2 + " binds the actual Android native instance type");
            Checks.Check(BodyCallsMethod(pe, reader, definition, entry.Item2, entry.Item4,
                    "KingdomEnhancedMod.PopulationPerformanceCoordinator"),
                "population handler " + entry.Item2 + " calls the single shared coordinator entry " + entry.Item4);
        }
        if (!populationCoordinator.IsNil)
        {
            var coordinatorDefinition = reader.GetTypeDefinition(populationCoordinator);
            Checks.Check(BodyCallsMethod(pe, reader, coordinatorDefinition, "EnableCurrentScene", "BeginScene",
                    "KingdomEnhancedMod.PopulationPerformanceCoordinator"),
                "the Android enable entry really reuses BeginScene instead of a second scene scan");
            Checks.Check(BodyCallsMethod(pe, reader, coordinatorDefinition, "StopAndRelease", "ReleaseToNative",
                    "KingdomEnhancedMod.PopulationPerformanceCoordinator"),
                "the single stop path really releases the owned fields exactly once before clearing state");
        }
        if (!populationGrounding.IsNil)
        {
            var members = BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(populationGrounding));
            Checks.Check(!members.Contains("UnityEngine.Rigidbody2D::get_simulated")
                && !members.Contains("UnityEngine.Rigidbody2D::get_constraints")
                && !members.Contains("UnityEngine.Rigidbody2D::get_collisionDetectionMode")
                && !members.Contains("UnityEngine.Physics2D::GetIgnoreLayerCollision"),
                "the actual Android Grounding artifact does not call the four unsupported physics reads");
            Checks.Check(members.Contains("UnityEngine.Rigidbody2D::get_bodyType")
                && members.Contains("UnityEngine.Rigidbody2D::get_gravityScale")
                && members.Contains("UnityEngine.Rigidbody2D::get_velocity")
                && members.Contains("UnityEngine.Collider2D::get_bounds"),
                "the Android Grounding artifact retains the supported native body and collider reads");
        }
        var nightSchedule = FindType(reader, "KingdomEnhancedMod", "PatchWorld_NightDeparture");
        var nightTravel = FindType(reader, "KingdomEnhancedMod", "PatchWorld_NightDepartureTravel");
        Checks.Check(!nightSchedule.IsNil && !nightTravel.IsNil, "artifact contains both shared night patch classes");
        CheckHandlers(reader, nightSchedule, new Dictionary<string,int>{{"ScheduleWaveToday_Prefix",5},{"ScheduleWaveToday_Finalizer",2}}, MethodAttributes.Assembly,"internal static");
        CheckHandlers(reader, nightTravel, new Dictionary<string,int>{{"GetWaveTravelTime_Postfix",5}}, MethodAttributes.Assembly,"internal static");
        if (!nightSchedule.IsNil) {
            var n = reader.GetTypeDefinition(nightSchedule);
            Checks.Check(SignatureTypes(reader,n,"ScheduleWaveToday_Prefix")=="Il2Cpp.Director,Il2Cpp.Wave,Il2Cpp.Side,System.Single,State&", "night Schedule Prefix binds actual Android native types and state");
            Checks.Check(SignatureTypes(reader,n,"ScheduleWaveToday_Finalizer")=="System.Exception,State&", "night Finalizer preserves exception/ref state shape");
            Checks.Check(BodyCallsMethod(pe,reader,n,"ScheduleWaveToday_Prefix","Arm","KingdomEnhancedMod.NightDepartureScope"),"night Prefix really calls shared Arm");
        }
        if (!nightTravel.IsNil) {
            var n=reader.GetTypeDefinition(nightTravel);
            Checks.Check(SignatureTypes(reader,n,"GetWaveTravelTime_Postfix")=="Il2Cpp.EnemyManager,Il2Cpp.Wave,System.Single,System.Int32,System.Single&","night Travel Postfix actual typed native signature");
            Checks.Check(BodyCallsMethod(pe,reader,n,"GetWaveTravelTime_Postfix","TryAdjustTravel","KingdomEnhancedMod.NightDepartureScope"),"night Postfix really calls shared TryAdjustTravel");
        }
        Checks.Check(!FindType(reader,"KingdomEnhancedMod","NightDepartureTiming").IsNil && !FindType(reader,"KingdomEnhancedMod","NightDepartureScope").IsNil, "shared night scope and pure planner land in actual artifact");
        Checks.Check(HasMemberReference(reader,"Il2Cpp.Director","GetTimesOfDayForDay") && HasMemberReference(reader,"Il2Cpp.TimesOfDay","get_eveningStart") && HasMemberReference(reader,"Il2Cpp.TimesOfDay","get_dawnStart"),"night uses actual opaque native profile API and scalar getters");

        // Boat-capacity block (android/PatchWorld_BoatCapacity.cs + the shared policy
        // il2cpp/BoatCapacityProfile.cs): the one Prefix + one Finalizer must land in the
        // artifact with the Harmony __instance/__state shape and no auto-scan attributes, and
        // the shared profile must be compiled in with the four contract constants (the consts
        // are inlined at the use sites, so their literal values are checked directly).
        var boat = FindType(reader, "KingdomEnhancedMod", "PatchWorld_BoatCapacity");
        Checks.Check(!boat.IsNil, "artifact contains PatchWorld_BoatCapacity");
        CheckHandlers(reader, boat, new Dictionary<string, int> { { "Prefix", 2 }, { "Finalizer", 2 } },
            MethodAttributes.Assembly, "internal static");
        if (!boat.IsNil)
        {
            bool boatHarmonyAttribute = false;
            foreach (var handle in reader.GetTypeDefinition(boat).GetMethods())
            {
                var method = reader.GetMethodDefinition(handle);
                foreach (var attributeHandle in method.GetCustomAttributes())
                    if (AttributeTypeName(reader, reader.GetCustomAttribute(attributeHandle).Constructor).StartsWith("HarmonyLib."))
                        boatHarmonyAttribute = true;
            }
            Checks.Check(!boatHarmonyAttribute, "PatchWorld_BoatCapacity carries no Harmony attributes (explicit registration only)");
            var boatDefinition = reader.GetTypeDefinition(boat);
            Checks.Check(SignatureTypes(reader, boatDefinition, "Prefix") == "Il2Cpp.Boat,Borrow&",
                "Prefix(Boat, out Borrow) signature (Harmony __instance/__state shape)");
            Checks.Check(SignatureTypes(reader, boatDefinition, "Finalizer") == "System.Exception,Borrow",
                "Finalizer(Exception, Borrow) signature returns the original exception");
        }

        var profile = FindType(reader, "KingdomEnhancedMod", "BoatCapacityProfile");
        Checks.Check(!profile.IsNil, "artifact contains the shared BoatCapacityProfile");
        if (!profile.IsNil)
        {
            Checks.Check(ConstantValue(reader, profile, "Workers") == 8, "BoatCapacityProfile.Workers is the literal 8");
            Checks.Check(ConstantValue(reader, profile, "Knights") == 6, "BoatCapacityProfile.Knights is the literal 6");
            Checks.Check(ConstantValue(reader, profile, "Pikemen") == 8, "BoatCapacityProfile.Pikemen is the literal 8");
            Checks.Check(ConstantValue(reader, profile, "Farmers") == 3, "BoatCapacityProfile.Farmers is the literal 3");
        }

        // Map-width block (shared il2cpp/MapWidthPlanner.cs + il2cpp/MapWidthTerrain.cs +
        // il2cpp/PatchWorld_Level.cs, linked read-only; the two adapter files only carry the
        // #if ANDROID alias header). The planner/scope must land in the artifact, both hook
        // types must carry the exact explicit-registration handler shapes, the GetBlocks
        // postfix must bind the real Il2Cpp type shapes, and the native members the scope
        // consumes must really be referenced (dead compiled-away code would not prove it).
        var levelPatch = FindType(reader, "KingdomEnhancedMod", "PatchWorld_Level");
        Checks.Check(!levelPatch.IsNil, "artifact contains PatchWorld_Level");
        CheckHandlers(reader, levelPatch, new Dictionary<string, int>
        {
            { "Prefix", 1 }, { "Postfix", 2 }, { "Finalizer", 2 }
        }, MethodAttributes.Private, "private static");
        if (!levelPatch.IsNil)
        {
            var levelPatchDefinition = reader.GetTypeDefinition(levelPatch);
            Checks.Check(SignatureTypes(reader, levelPatchDefinition, "Prefix") == "Frame&",
                "PatchWorld_Level.Prefix(out MapWidthScope.Frame) signature (Harmony __state shape)");
            Checks.Check(SignatureTypes(reader, levelPatchDefinition, "Postfix") == "Il2Cpp.Level,Frame",
                "PatchWorld_Level.Postfix(Level, Frame) binds the actual Il2Cpp.Level alias");
            Checks.Check(SignatureTypes(reader, levelPatchDefinition, "Finalizer") == "System.Exception,Frame",
                "PatchWorld_Level.Finalizer(Exception, Frame) returns the original exception");
        }

        var blocksPatch = FindType(reader, "KingdomEnhancedMod", "PatchWorld_Level_GetBlocks");
        Checks.Check(!blocksPatch.IsNil, "artifact contains PatchWorld_Level_GetBlocks");
        CheckHandlers(reader, blocksPatch, new Dictionary<string, int> { { "Postfix", 2 } },
            MethodAttributes.Private, "private static");
        if (!blocksPatch.IsNil)
            Checks.Check(SignatureTypes(reader, reader.GetTypeDefinition(blocksPatch), "Postfix")
                == "Il2Cpp.LevelLayout,Il2CppSystem.Collections.Generic.List`1<Il2Cpp.LevelBlock>&",
                "PatchWorld_Level_GetBlocks.Postfix(LevelLayout, ref List<LevelBlock>) binds the actual Il2Cpp shapes");

        Checks.Check(!FindType(reader, "KingdomEnhancedMod", "MapWidthPlanner").IsNil,
            "artifact contains the shared MapWidthPlanner");
        var mapScope = FindType(reader, "KingdomEnhancedMod", "MapWidthScope");
        Checks.Check(!mapScope.IsNil, "artifact contains the shared MapWidthScope");
        CheckHandlers(reader, mapScope, new Dictionary<string, int>
        {
            { "Open", 3 }, { "Close", 2 }, { "Abort", 1 }, { "TryApply", 2 }
        }, MethodAttributes.Assembly, "internal static");

        var typeRefs = new HashSet<string>();
        foreach (var handle in reader.TypeReferences)
        {
            var reference = reader.GetTypeReference(handle);
            string ns = reader.GetString(reference.Namespace);
            string name = reader.GetString(reference.Name);
            typeRefs.Add(ns.Length == 0 ? name : ns + "." + name);
        }
        foreach (string required in RequiredTypes) Checks.Check(typeRefs.Contains(required), "references type " + required);

        var memberNames = new HashSet<string>();
        foreach (var handle in reader.MemberReferences) memberNames.Add(reader.GetString(reader.GetMemberReference(handle).Name));
        foreach (string required in RequiredMembers) Checks.Check(memberNames.Contains(required), "references member " + required);
        // SpecialTowerRebuild uses SpriteRendererFX only to clear the inherited highlight array.
        Checks.Check(!typeRefs.Contains("Il2Cpp.BaseSpriteFX"),
            "the Android artifact references no BaseSpriteFX type");
        Checks.Check(!memberNames.Contains("FadeOut"),
            "the Android artifact references no FX FadeOut member");

        var assemblyRefs = new HashSet<string>();
        foreach (var handle in reader.AssemblyReferences) assemblyRefs.Add(reader.GetString(reader.GetAssemblyReference(handle).Name));
        foreach (string required in RequiredAssemblies) Checks.Check(assemblyRefs.Contains(required), "references assembly " + required);

        // Issue #119 hit surface: the two native UI DLLs and the four UGUI construction
        // types must be real references of the artifact, not just compiled-away code.
        Checks.Check(assemblyRefs.Contains("UnityEngine.UI"), "references assembly UnityEngine.UI");
        Checks.Check(assemblyRefs.Contains("UnityEngine.UIModule"), "references assembly UnityEngine.UIModule");
        Checks.Check(typeRefs.Contains("UnityEngine.UI.Image"), "references type UnityEngine.UI.Image");
        Checks.Check(typeRefs.Contains("UnityEngine.UI.GraphicRaycaster"), "references type UnityEngine.UI.GraphicRaycaster");
        Checks.Check(typeRefs.Contains("UnityEngine.Canvas"), "references type UnityEngine.Canvas");
        Checks.Check(typeRefs.Contains("UnityEngine.RectTransform"), "references type UnityEngine.RectTransform");
        Checks.Check(memberNames.Contains("set_raycastTarget") && memberNames.Contains("set_renderMode") && memberNames.Contains("set_sortingOrder"),
            "references the Image/Canvas setters used to build the surface");

        var surface = FindType(reader, "OhMyMods.AndroidProbe", "MobileUiInputSurface");
        Checks.Check(!surface.IsNil, "artifact contains MobileUiInputSurface");
        if (!surface.IsNil)
        {
            var definition = reader.GetTypeDefinition(surface);
            Checks.Check((definition.Attributes & TypeAttributes.Sealed) != 0, "MobileUiInputSurface is sealed");
            Checks.Check(TypeName(reader, definition.BaseType) == "System.Object",
                "MobileUiInputSurface is a plain CLR class, not a MonoBehaviour");
            var methods = new HashSet<string>();
            foreach (var handle in definition.GetMethods()) methods.Add(reader.GetString(reader.GetMethodDefinition(handle).Name));
            Checks.Check(SignatureTypes(reader, definition, "Sync") == "UnityEngine.GameObject,OhMyMods.AndroidProbe.FloatLayout,System.Boolean",
                "MobileUiInputSurface.Sync(GameObject, FloatLayout, bool)");
            Checks.Check(methods.Contains("Hide"), "MobileUiInputSurface.Hide()");
            Checks.Check(methods.Contains("Dispose"), "MobileUiInputSurface.Dispose()");
            Checks.Check(methods.Contains(".ctor"), "MobileUiInputSurface has a parameterless constructor");
            // No new Harmony surface: the ticker drives this class directly.
            bool harmonyAttribute = false;
            foreach (var handle in definition.GetMethods())
            {
                var method = reader.GetMethodDefinition(handle);
                foreach (var attributeHandle in method.GetCustomAttributes())
                    if (AttributeTypeName(reader, reader.GetCustomAttribute(attributeHandle).Constructor).StartsWith("HarmonyLib."))
                        harmonyAttribute = true;
            }
            Checks.Check(!harmonyAttribute, "MobileUiInputSurface carries no Harmony attributes");
        }

        var panel = FindType(reader, "OhMyMods.AndroidProbe", "MobileModPanel");
        Checks.Check(!panel.IsNil, "artifact contains MobileModPanel");
        if (!panel.IsNil)
        {
            var definition = reader.GetTypeDefinition(panel);
            Checks.Check((definition.Attributes & TypeAttributes.Sealed) != 0, "MobileModPanel is sealed");
            Checks.Check(TypeName(reader, definition.BaseType) == "System.Object",
                "MobileModPanel is a plain CLR class, not a MonoBehaviour");
            var methods = new HashSet<string>();
            foreach (var handle in definition.GetMethods()) methods.Add(reader.GetString(reader.GetMethodDefinition(handle).Name));
            Checks.Check(methods.Contains("Draw") && methods.Contains("CancelGesture") && methods.Contains("Dispose")
                && methods.Contains("Toggle") && methods.Contains("Step") && methods.Contains("Info"),
                "MobileModPanel exposes the fixed Root/menu surface");
            Checks.Check(SignatureTypes(reader, definition, "Draw") == "OhMyMods.AndroidProbe.FloatLayout",
                "MobileModPanel.Draw(FloatLayout)");
        }
        var gesture = FindType(reader, "OhMyMods.AndroidProbe", "PanelGesture");
        Checks.Check(!gesture.IsNil, "artifact contains the pure PanelGesture state machine");

        // Issue #144 native-offset regression: the device loader build is missing the
        // GUIStyle::AssignRectOffset_Injected icall, so every whole-RectOffset assignment
        // (set_padding / set_margin / set_overflow) crashed the first panel open at the
        // ModPanelStyles factory. The shared style provider must instead read each style's
        // own RectOffset back through the verified getters and write the four Int32 fields.
        // These checks pin that contract on the built artifact's IL, not on a source mirror;
        // getter/field-setter runtime behavior stays a device-gate question.
        var styles = FindType(reader, "KingdomEnhancedMod", "ModPanelStyles");
        Checks.Check(!styles.IsNil, "artifact contains the shared ModPanelStyles");
        if (!styles.IsNil)
        {
            var styleMembers = BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(styles));
            Checks.Check(!styleMembers.Contains("UnityEngine.GUIStyle::set_padding")
                && !styleMembers.Contains("UnityEngine.GUIStyle::set_margin")
                && !styleMembers.Contains("UnityEngine.GUIStyle::set_overflow")
                && !styleMembers.Contains("UnityEngine.GUIStyle::AssignRectOffset"),
                "ModPanelStyles assigns no whole RectOffset (set_padding/set_margin/set_overflow/AssignRectOffset all absent)");
            Checks.Check(styleMembers.Contains("UnityEngine.GUIStyle::get_padding"),
                "ModPanelStyles reads each style's own padding back through the getter");
            Checks.Check(styleMembers.Contains("UnityEngine.RectOffset::set_left")
                && styleMembers.Contains("UnityEngine.RectOffset::set_right")
                && styleMembers.Contains("UnityEngine.RectOffset::set_top")
                && styleMembers.Contains("UnityEngine.RectOffset::set_bottom"),
                "ModPanelStyles writes each style's own RectOffset through the four field setters");
            Checks.Check(!styleMembers.Contains("UnityEngine.RectOffset::.ctor"),
                "ModPanelStyles constructs no replacement RectOffset (writes the style's own one)");
        }

        // Amendment: every whole-RectOffset assignment anywhere in the artifact funnels into the
        // same missing icall (ImGuiCompat.BuildStyle hit set_border next), so the ban and the
        // getter/field-setter evidence are asserted assembly-wide through the artifact's
        // MemberReference table; no Android-linked source may regress to whole assigns.
        foreach (string banned in new[] { "set_padding", "set_margin", "set_overflow", "set_border", "AssignRectOffset" })
            Checks.Check(!HasMemberReference(reader, "UnityEngine.GUIStyle", banned),
                "artifact references no GUIStyle::" + banned + " (whole-RectOffset assignment path)");
        Checks.Check(HasMemberReference(reader, "UnityEngine.GUIStyle", "get_padding")
            && HasMemberReference(reader, "UnityEngine.GUIStyle", "get_margin")
            && HasMemberReference(reader, "UnityEngine.GUIStyle", "get_overflow")
            && HasMemberReference(reader, "UnityEngine.GUIStyle", "get_border"),
            "artifact reads GUIStyle offsets through the getters (padding/margin/overflow/border)");
        Checks.Check(HasMemberReference(reader, "UnityEngine.RectOffset", "set_left")
            && HasMemberReference(reader, "UnityEngine.RectOffset", "set_right")
            && HasMemberReference(reader, "UnityEngine.RectOffset", "set_top")
            && HasMemberReference(reader, "UnityEngine.RectOffset", "set_bottom"),
            "artifact writes RectOffset fields through the four Int32 setters");

        // Issue #144 native-drawing adaptation: the Android artifact must not touch the stripped
        // GUIStyleState background members or the old CalcSize icall, and must not use the stub
        // drawing / clip-escape paths (GUI|Graphics::DrawTexture, ScaleAroundPivot, Unclip).
        // Solid fills go through GUI.Label + GUI.matrix; measurement goes through the genuine
        // CalcSizeWithConstraints (shared MeasureSize). PC keeps its paths behind #if guards in
        // the shared sources, so these bans apply to the Android-linked artifact only.
        foreach (string bannedState in new[] { "set_background", "get_background" })
            Checks.Check(!HasMemberReference(reader, "UnityEngine.GUIStyleState", bannedState),
                "artifact references no GUIStyleState::" + bannedState + " (stripped background path)");
        Checks.Check(!HasMemberReference(reader, "UnityEngine.GUIStyle", "CalcSize"),
            "artifact references no GUIStyle::CalcSize (stripped old measurement icall)");
        Checks.Check(!HasMemberReference(reader, "UnityEngine.GUI", "DrawTexture")
            && !HasMemberReference(reader, "UnityEngine.Graphics", "DrawTexture"),
            "artifact references no GUI/Graphics::DrawTexture stub");
        Checks.Check(!HasMemberReference(reader, "UnityEngine.GUI", "ScaleAroundPivot")
            && !HasMemberReference(reader, "UnityEngine.GUIUtility", "Unclip"),
            "artifact references no pivot/Unclip clip-escape helpers");
        Checks.Check(HasMemberReference(reader, "UnityEngine.GUIStyle", "CalcSizeWithConstraints"),
            "the shared MeasureSize really calls CalcSizeWithConstraints");
        Checks.Check(HasMemberReference(reader, "UnityEngine.GUI", "Label")
            && HasMemberReference(reader, "UnityEngine.GUI", "set_matrix") && HasMemberReference(reader, "UnityEngine.GUI", "get_matrix"),
            "primitive solid fills go through GUI.Label + GUI.matrix");

        var imgui = FindType(reader, "KingdomEnhancedMod", "ImGuiCompat");
        Checks.Check(!imgui.IsNil, "artifact contains the shared ImGuiCompat");
        if (!imgui.IsNil)
        {
            var imguiMethods = new HashSet<string>();
            foreach (var handle in reader.GetTypeDefinition(imgui).GetMethods())
                imguiMethods.Add(reader.GetString(reader.GetMethodDefinition(handle).Name));
            Checks.Check(imguiMethods.Contains("DrawSolidTexture") && imguiMethods.Contains("IntersectRect"),
                "ImGuiCompat carries the single solid-fill backend and the shared rect intersect");
        }
        var drawingControls = FindType(reader, "KingdomEnhancedMod", "ModPanelControls");
        if (!drawingControls.IsNil)
            Checks.Check(SignatureTypes(reader, reader.GetTypeDefinition(drawingControls), "DrawRow")
                .EndsWith(",UnityEngine.Vector2,UnityEngine.Rect", StringComparison.Ordinal),
                "DrawRow receives the caller's group origin and local clip (producer-side clipping)");
        var mobilePanel = FindType(reader, "OhMyMods.AndroidProbe", "MobileModPanel");
        if (!mobilePanel.IsNil)
        {
            bool staleIntersect = false;
            foreach (var handle in reader.GetTypeDefinition(mobilePanel).GetMethods())
                if (reader.GetString(reader.GetMethodDefinition(handle).Name) == "Intersect") staleIntersect = true;
            Checks.Check(!staleIntersect,
                "MobileModPanel no longer carries a private Intersect copy (hit and visual share ImGuiCompat.IntersectRect)");
        }

        // Android text styles must derive from skin.label. The shared pixel assets own the
        // theme's textures, while desktop-only slider and transparent textures are excluded.
        Checks.Check(!HasMemberReference(reader, "UnityEngine.GUISkin", "get_button"),
            "Android value/tab no longer clone skin.button (native black decoration base is gone)");
        var pixelAssets = FindType(reader, "KingdomEnhancedMod", "ModPanelPixelAssets");
        Checks.Check(!pixelAssets.IsNil, "artifact contains the shared theme pixel assets");
        if (!pixelAssets.IsNil)
        {
            var assetsDef = reader.GetTypeDefinition(pixelAssets);
            var fields = assetsDef.GetFields().Select(h => reader.GetString(reader.GetFieldDefinition(h).Name)).ToHashSet();
            Checks.Check(fields.Contains("Panel") && fields.Contains("DashHorizontal") && fields.Contains("icons")
                && !fields.Contains("FlagThumb") && !fields.Contains("Transparent"),
                "Android allocates shared panel and icon assets without PC-only flag and transparent textures");
            var members = BodyReferencedMembers(pe, reader, assetsDef);
            members.UnionWith(BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(styles)));
            Checks.Check(members.Contains("UnityEngine.Texture2D::SetPixel") && members.Contains("UnityEngine.Texture2D::Apply")
                && !members.Contains("UnityEngine.Texture2D::GetPixels32") && !members.Contains("UnityEngine.Texture2D::ReadPixels"),
                "shared styles and pixel assets build textures from supplied pixels without stripped readback");
        }
        Checks.Check(!HasMemberReference(reader, "UnityEngine.Texture2D", "GetPixels32")
            && !HasMemberReference(reader, "UnityEngine.Texture2D", "ReadPixels"),
            "artifact references no stripped Texture2D readback API");
        string stylesSource = File.ReadAllText(Path.Combine(SourceRoot,
            "il2cpp", "ModPanelStyles.cs"));
        Checks.Check(stylesSource.Contains("Style(skin.label, ValueSize, Text)") && stylesSource.Contains("Style(skin.box, ValueSize, Text)")
            && stylesSource.Contains("Style(skin.label, TabSize, Text)") && stylesSource.Contains("Style(skin.button, TabSize, Text)"),
            "the value/tab base selection keeps ANDROID label and PC box/button branches side by side");

        CheckWorldLayoutArtifact(reader);
        CheckDivineArtifact(reader);
        VerifyFrozenSources();
        Console.WriteLine("artifact sha256 " + Checks.ComputeSha256(dllPath));
    }

    private static readonly string SourceRoot = Checks.RepositoryRoot();

    private static void CheckLanDirectConnectArtifact(PEReader pe, MetadataReader reader)
    {
        const string adapter = "OhMyMods.AndroidProbe";
        var lan = FindType(reader, adapter, "AndroidLanDirectConnect");
        var probe = FindType(reader, adapter, "Probe");
        var panel = FindType(reader, adapter, "MobileModPanel");
        Checks.Check(!lan.IsNil, "Android LAN patch is linked into the artifact");
        Checks.Check(!probe.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(probe),
            "OnInitializeMelon", adapter + ".AndroidLanDirectConnect", "Install"), "Probe explicitly installs the Android LAN hooks");
        Checks.Check(!probe.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(probe),
            "OnInitializeMelon", "KingdomEnhancedMod.ModConfig", "SetLanDirectConnectCallback"), "Probe wires the LAN preference callback");
        if (!panel.IsNil)
        {
            var panelType = reader.GetTypeDefinition(panel);
            var toggleField = panelType.GetFields().FirstOrDefault(handle =>
                reader.GetString(reader.GetFieldDefinition(handle).Name) == "LanDirectConnectToggle");
            var draw = panelType.GetMethods().FirstOrDefault(handle =>
                reader.GetString(reader.GetMethodDefinition(handle).Name) == "DrawRoot");
            var initializer = panelType.GetMethods().FirstOrDefault(handle =>
                reader.GetString(reader.GetMethodDefinition(handle).Name) == ".cctor");
            bool readsToggle = !toggleField.IsNil && !draw.IsNil && ReadsInstruction(draw, OpCodes.Ldsfld, MetadataTokens.GetToken(toggleField));
            var config = FindType(reader, "KingdomEnhancedMod", "ModConfig");
            var toggleMethod = config.IsNil ? default : reader.GetTypeDefinition(config).GetMethods().FirstOrDefault(handle =>
                reader.GetString(reader.GetMethodDefinition(handle).Name) == nameof(Config.ToggleLanDirectConnect));
            Checks.Check(readsToggle && !initializer.IsNil && !toggleMethod.IsNil
                && ReadsInstruction(initializer, OpCodes.Ldftn, MetadataTokens.GetToken(toggleMethod))
                && BodyCallsTarget(pe, reader, panelType, "DrawRoot", adapter + ".MobileModPanel", "Toggle"),
                "MobileModPanel.DrawRoot uses the cached LAN preference toggle");
            Checks.Check(BodyCallsTarget(pe, reader, panelType, "DrawRoot", adapter + ".AndroidLanDirectConnect", "get_StatusSummary"),
                "MobileModPanel.DrawRoot reads LAN status");
        }
        else
            Checks.Check(false, "Android artifact includes the LAN settings panel");

        if (!lan.IsNil)
        {
            var patch = reader.GetTypeDefinition(lan);
            Checks.Check(!BodyReferencedMembers(pe, reader, patch).Any(member =>
                member.EndsWith("::CallChangeToPia", StringComparison.Ordinal) || member.EndsWith("::ChangeToPia", StringComparison.Ordinal)),
                "Android LAN patch has no calls into PIA");
        }

        bool ReadsInstruction(MethodDefinitionHandle handle, OpCode opCode, int token)
        {
            var method = reader.GetMethodDefinition(handle);
            return IlInstructionReader.Read(pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes(), reader.GetString(method.Name))
                .Any(instruction => instruction.OpCode == opCode && instruction.OperandToken == token);
        }
    }

    private static void CheckNoBrokenSidedFloatAccessors(PEReader pe, MetadataReader reader)
    {
        const string mod = "KingdomEnhancedMod";
        foreach (string name in new[] { "WorldBoundsCompat", "ZhugeRuntime", "PatchWorld_TradingPostCaravan",
            "FarmPastureRuntime", "World_OnLevelLoaded_Patch", "PatchEconomy_MerchantSpeed" })
            Checks.Check(!FindType(reader, mod, name).IsNil, "Sided<float> gate covers " + name);

        // IslandMapSnapshot is desktop-only (BIE && !ANDROID). The assembly-wide scan
        // also covers it if it is ever linked into an Android artifact.
        var forbidden = new Dictionary<EntityHandle, string>();
        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            if (member.GetKind() != MemberReferenceKind.Method) continue;
            string name = reader.GetString(member.Name);
            string type = TypeName(reader, member.Parent);
            if (type == "Il2Cpp.World" && (name == "get_worldBounds" || name == "get_worldBoundsStrict"))
                forbidden.Add(handle, type + "::" + name);
            else if (member.Parent.Kind == HandleKind.TypeSpecification)
            {
                // ECMA-335 GENERICINST, VALUETYPE/CLASS, TypeDefOrRef, arity, ELEMENT_TYPE_R4.
                var signature = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)member.Parent).Signature);
                if (signature.ReadByte() != 0x15) continue;
                byte kind = signature.ReadByte();
                if (kind != 0x11 && kind != 0x12) continue;
                string genericType = TypeName(reader, signature.ReadTypeHandle());
                if ((genericType == "Sided`1" || genericType.EndsWith(".Sided`1", StringComparison.Ordinal))
                    && signature.ReadCompressedInteger() == 1 && signature.ReadByte() == 0x0c)
                    forbidden.Add(handle, genericType + "<System.Single>::" + name);
            }
        }

        var violations = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var definition = reader.GetTypeDefinition(typeHandle);
            string type = FullTypeName(typeHandle);
            foreach (var methodHandle in definition.GetMethods())
            {
                var method = reader.GetMethodDefinition(methodHandle);
                if (method.RelativeVirtualAddress == 0) continue;
                string caller = type + "::" + reader.GetString(method.Name);
                foreach (var instruction in IlInstructionReader.Read(pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes(), caller))
                {
                    if (instruction.OpCode.OperandType != OperandType.InlineMethod) continue;
                    EntityHandle target = MetadataTokens.EntityHandle(instruction.OperandToken);
                    if (target.Kind == HandleKind.MethodSpecification)
                        target = reader.GetMethodSpecification((MethodSpecificationHandle)target).Method;
                    if (forbidden.TryGetValue(target, out string member))
                        violations.Add(caller + " -> " + member);
                }
            }
        }

        Checks.Check(violations.Count == 0, "artifact contains no broken Sided<float> accessors"
            + (violations.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, violations)));

        string FullTypeName(TypeDefinitionHandle handle)
        {
            var definition = reader.GetTypeDefinition(handle);
            var declaring = definition.GetDeclaringType();
            return declaring.IsNil ? TypeName(reader, handle) : FullTypeName(declaring) + "+" + reader.GetString(definition.Name);
        }
    }

    private static void CheckBackgroundWallExtendArtifact(PEReader pe, MetadataReader reader)
    {
        var owner = FindType(reader, "KingdomEnhancedMod", "PatchWorld_BackgroundWallExtend");
        var policy = FindType(reader, "KingdomEnhancedMod", "BackgroundWallExtendPolicy");
        Checks.Check(!owner.IsNil && !policy.IsNil, "Android links background wall extension runtime and policy");
        if (owner.IsNil) return;

        var forbiddenTokens = reader.MemberReferences.Where(handle =>
        {
            var member = reader.GetMemberReference(handle);
            string name = reader.GetString(member.Name);
            string type = TypeName(reader, member.Parent);
            if (type == "Il2Cpp.World" && name == "get_worldBounds"
                || type == "Il2Cpp.Kingdom" && name == "get_border") return true;
            if (member.Parent.Kind != HandleKind.TypeSpecification || (name != "get_Item" && name != "set_Item"))
                return false;

            // ECMA-335 generic instance: class/value type, Sided`1, one argument, Single.
            var signature = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)member.Parent).Signature);
            if (signature.ReadByte() != 0x15) return false;
            byte kind = signature.ReadByte();
            if (kind != 0x11 && kind != 0x12) return false;
            string genericType = TypeName(reader, signature.ReadTypeHandle());
            return (genericType == "Sided`1" || genericType.EndsWith(".Sided`1", StringComparison.Ordinal))
                && signature.ReadCompressedInteger() == 1 && signature.ReadByte() == 0x0c;
        }).Select(handle => MetadataTokens.GetToken(handle)).ToHashSet();

        Checks.Check(!UsesBrokenAccessor(owner), "Android background wall extension avoids worldBounds and Sided<float> accessors");

        bool UsesBrokenAccessor(TypeDefinitionHandle handle)
        {
            var definition = reader.GetTypeDefinition(handle);
            foreach (var methodHandle in definition.GetMethods())
            {
                var method = reader.GetMethodDefinition(methodHandle);
                if (method.RelativeVirtualAddress == 0) continue;
                var instructions = IlInstructionReader.Read(pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes(),
                    reader.GetString(definition.Name) + "::" + reader.GetString(method.Name));
                if (instructions.Any(instruction => IlInstructionReader.IsCallOrCallvirtOrNewobj(instruction)
                    && forbiddenTokens.Contains(instruction.OperandToken))) return true;
            }
            return definition.GetNestedTypes().Any(UsesBrokenAccessor);
        }
    }

    private static void CheckHermesShadeArtifact(MetadataReader reader)
    {
        const string mod = "KingdomEnhancedMod";
        var bag = FindType(reader, mod, "PatchEconomy_CurrencyBag");
        var dock = FindType(reader, mod, "PatchWorld_HermesShadeFallback");
        var spawn = FindNestedType(reader, dock, "SpawnHermesShadePatch");
        var fallback = FindNestedType(reader, dock, "TrySpawnMissingShadesPatch");
        var init = FindNestedType(reader, dock, "InitDockPatch");
        var disable = FindNestedType(reader, dock, "DisableDockPatch");
        Checks.Check(!bag.IsNil && !spawn.IsNil && !fallback.IsNil && !init.IsNil && !disable.IsNil,
            "artifact contains all five shade patch owners");
        if (bag.IsNil || spawn.IsNil || fallback.IsNil || init.IsNil || disable.IsNil) return;

        foreach (var (owner, handler, kind, signature, targetType, targetMethod, methodPatch) in new[]
        {
            (bag, "OnTriggerEnter2D_Prefix", "Prefix", "System.Boolean,Il2Cpp.BagCurrency",
                "Il2Cpp.BagCurrency", "OnTriggerEnter2D", true),
            (spawn, "Prefix", "Prefix", "System.Void,Il2Cpp.HermesDock,SpawnState&",
                "Il2Cpp.HermesDock", "SpawnHermesShade", false),
            (spawn, "Postfix", "Postfix", "System.Void,Il2Cpp.HermesDock,SpawnState",
                "Il2Cpp.HermesDock", "SpawnHermesShade", false),
            (spawn, "Finalizer", "Finalizer", "System.Exception,System.Exception,Il2Cpp.HermesDock,SpawnState",
                "Il2Cpp.HermesDock", "SpawnHermesShade", false),
            (fallback, "Postfix", "Postfix", "System.Void,Il2Cpp.HermesDock",
                "Il2Cpp.HermesDock", "TrySpawnMissingShades", false),
            (init, "Postfix", "Postfix", "System.Void,Il2Cpp.HermesDock",
                "Il2Cpp.HermesDock", "Init", false),
            (disable, "Postfix", "Postfix", "System.Void,Il2Cpp.HermesDock",
                "Il2Cpp.HermesDock", "OnDisable", false)
        })
        {
            var definition = reader.GetTypeDefinition(owner);
            var method = definition.GetMethods().FirstOrDefault(handle =>
                reader.GetString(reader.GetMethodDefinition(handle).Name) == handler);
            string label = targetType + "." + targetMethod + " " + handler;
            Checks.Check(!method.IsNil, "shade patch handler exists: " + label);
            if (method.IsNil) continue;

            var handlerDefinition = reader.GetMethodDefinition(method);
            var attributes = handlerDefinition.GetCustomAttributes();
            Checks.Check((handlerDefinition.Attributes & MethodAttributes.Static) != 0
                && SignatureTypes(reader, definition, handler, includeReturnType: true) == signature
                && attributes.Any(handle => AttributeTypeName(reader, reader.GetCustomAttribute(handle).Constructor)
                    == "HarmonyLib.Harmony" + kind), "shade patch handler signature and attribute: " + label);
            var patchAttributes = methodPatch ? attributes : definition.GetCustomAttributes();
            Checks.Check(ReadPatchTargets(reader, patchAttributes).Contains((targetType, targetMethod)),
                "shade patch targets the native method: " + label);
        }
    }

    private static void CheckMobileDiagnosticsArtifact(PEReader pe, MetadataReader reader)
    {
        const string android = "OhMyMods.AndroidProbe";
        var probe = FindType(reader, android, "Probe");
        foreach (var (entryPoint, diagnosticsMethod) in new[]
        {
            ("OnInitializeMelon", "Initialize"),
            ("OnUpdate", "OnUpdate"),
            ("OnDeinitializeMelon", "Shutdown")
        })
            Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                    entryPoint, diagnosticsMethod, android + ".MobileDiagnostics"),
                $"Probe.{entryPoint} calls MobileDiagnostics.{diagnosticsMethod}");

        var shop = FindType(reader, "KingdomEnhancedMod", "ShopV2Art");
        int matchingSetters = 0;
        if (!shop.IsNil)
        {
            foreach (var handle in reader.GetTypeDefinition(shop).GetMethods())
            {
                var method = reader.GetMethodDefinition(handle);
                if (reader.GetString(method.Name) != "Load" || method.RelativeVirtualAddress == 0) continue;
                byte[] il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
                var instructions = IlInstructionReader.Read(il, "ShopV2Art.Load");
                for (int i = 1; i < instructions.Count; i++)
                {
                    var call = instructions[i];
                    if (!IlInstructionReader.IsCallOrCallvirtOrNewobj(call) ||
                        MetadataTokens.EntityHandle(call.OperandToken).Kind != HandleKind.MemberReference) continue;
                    var member = reader.GetMemberReference((MemberReferenceHandle)MetadataTokens.EntityHandle(call.OperandToken));
                    if (reader.GetString(member.Name) != "set_hideFlags" || TypeName(reader, member.Parent) != "UnityEngine.Object")
                        continue;
                    // The enum literal is inlined by C#, so check the setter's actual IL argument.
                    const int dontUnloadUnusedAsset = 32;
                    var value = instructions[i - 1];
                    if ((value.OpCode == OpCodes.Ldc_I4_S && il[value.OperandOffset] == dontUnloadUnusedAsset)
                        || (value.OpCode == OpCodes.Ldc_I4 && value.OperandToken == dontUnloadUnusedAsset))
                        matchingSetters++;
                }
            }
        }
        Checks.Check(matchingSetters == 2, "ShopV2Art applies DontUnloadUnusedAsset to its texture and each sprite");

        var jni = FindType(reader, "OhMyMods.AndroidProbe", "MobileDiagnosticsJni");
        Checks.Check(!jni.IsNil, "artifact contains the mobile diagnostics JNI bridge");
        if (jni.IsNil) return;
        var types = new Stack<TypeDefinitionHandle>();
        types.Push(jni);
        var calls = new HashSet<string>(StringComparer.Ordinal);
        while (types.Count > 0)
        {
            var type = reader.GetTypeDefinition(types.Pop());
            foreach (var nested in type.GetNestedTypes()) types.Push(nested);
            foreach (var handle in type.GetMethods())
            {
                var method = reader.GetMethodDefinition(handle);
                if (method.RelativeVirtualAddress == 0) continue;
                var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
                foreach (var instruction in IlInstructionReader.Read(il, reader.GetString(method.Name)))
                {
                    if (!IlInstructionReader.IsCallOrCallvirtOrNewobj(instruction)) continue;
                    EntityHandle target = MetadataTokens.EntityHandle(instruction.OperandToken);
                    if (target.Kind == HandleKind.MethodSpecification)
                        target = reader.GetMethodSpecification((MethodSpecificationHandle)target).Method;
                    if (target.Kind != HandleKind.MemberReference) continue;
                    var member = reader.GetMemberReference((MemberReferenceHandle)target);
                    calls.Add(TypeName(reader, member.Parent) + "::" + reader.GetString(member.Name));
                }
            }
        }
        Checks.Check(!calls.Any(call => call.StartsWith("UnityEngine.AndroidJavaObject::", StringComparison.Ordinal)),
            "diagnostics does not call AndroidJavaObject APIs, including generic Call or GetStatic");
        string[] requiredJni = { "FindClass", "CallObjectMethodUnsafe", "CallVoidMethodUnsafe",
            "PushLocalFrame", "PopLocalFrame", "ExceptionOccurred", "ExceptionClear" };
        Checks.Check(requiredJni.All(member => calls.Contains("UnityEngine.AndroidJNI::" + member)),
            "diagnostics uses non-generic JNI calls with local frames and exception handling");
    }

    // SHA-256 pins cover the listed Android-owned sources. Shared behavior is checked above.
    private static void CheckPlayerSpeedArtifact(PEReader pe, MetadataReader reader)
    {
        const string mod = "KingdomEnhancedMod";
        const string policy = mod + ".PlayerSpeedPolicy";
        const string android = "OhMyMods.AndroidProbe";
        var moverPatch = FindType(reader, mod, "PatchWorld_Mover");
        Checks.Check(!moverPatch.IsNil && !FindType(reader, mod, "PlayerSpeedPolicy").IsNil,
            "Android artifact links PatchWorld_Mover and PlayerSpeedPolicy");
        foreach (var (patch, policyMethod) in new[]
        {
            ("SetSpeed_Prefix", "IsInDirCall"),
            ("SetSpeedDir_Prefix", "EnterDirCall"),
            ("SetSpeedDir_Finalizer", "ExitDirCall"),
            ("ScalePlayerSpeed", "EffectiveMultiplier"),
            ("ScalePlayerSpeed", "ClampScaledSpeed")
        })
            Checks.Check(!moverPatch.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(moverPatch),
                patch, policyMethod, policy), $"PatchWorld_Mover.{patch} calls PlayerSpeedPolicy.{policyMethod}");
        foreach (string prefix in new[] { "SetSpeed_Prefix", "SetSpeedDir_Prefix" })
            Checks.Check(!moverPatch.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(moverPatch),
                prefix, "ScalePlayerSpeed", mod + ".PatchWorld_Mover"), $"PatchWorld_Mover.{prefix} calls the shared Android scaler");

        var probe = FindType(reader, android, "Probe");
        var initialize = probe.IsNil ? default : reader.GetTypeDefinition(probe).GetMethods().FirstOrDefault(handle =>
            reader.GetString(reader.GetMethodDefinition(handle).Name) == "OnInitializeMelon");
        Checks.Check(!initialize.IsNil, "Probe contains the speed hook installer");
        if (initialize.IsNil) return;

        var body = pe.GetMethodBody(reader.GetMethodDefinition(initialize).RelativeVirtualAddress);
        var instructions = IlInstructionReader.Read(body.GetILBytes(), "Probe.OnInitializeMelon");
        var overloads = Enumerable.Range(0, instructions.Count).Where(i => StringOperand(instructions[i]) == "SetSpeed").ToArray();
        Checks.Check(overloads.Length == 2, "Probe resolves exactly two SetSpeed overloads");
        Checks.Check(!instructions.Any(i => StringOperand(i) == "SetSpeedToGoal")
            && !BodyCallsTarget(pe, reader, reader.GetTypeDefinition(probe), "OnInitializeMelon", "Il2Cpp.Mover", "SetSpeedToGoal"),
            "Probe does not hook SetSpeedToGoal");
        if (overloads.Length != 2) return;

        CheckRegistration(overloads[0], new[] { "System.Single" }, "SetSpeed_Prefix", null);
        CheckRegistration(overloads[1], new[] { "System.Single", "System.Int32" }, "SetSpeedDir_Prefix", "SetSpeedDir_Finalizer");

        void CheckRegistration(int start, string[] parameterTypes, string prefix, string finalizer)
        {
            string name = "Mover.SetSpeed(" + string.Join(", ", parameterTypes) + ")";
            int resolve = instructions.FindIndex(start, i => Calls(i, "HarmonyLib.AccessTools", "Method"));
            int patch = resolve < 0 ? -1 : instructions.FindIndex(resolve + 1, i => Calls(i, "HarmonyLib.Harmony", "Patch"));
            string[] types = resolve < 0 ? Array.Empty<string>() : instructions.GetRange(start, resolve - start)
                .Where(i => i.OpCode == OpCodes.Ldtoken).Select(i => TypeName(reader, MetadataTokens.EntityHandle(i.OperandToken))).ToArray();
            Checks.Check(start >= 2 && instructions[start - 2].OpCode == OpCodes.Ldtoken
                && TypeName(reader, MetadataTokens.EntityHandle(instructions[start - 2].OperandToken)) == "Il2Cpp.Mover"
                && types.SequenceEqual(parameterTypes), "Probe resolves " + name);

            bool registered = false;
            if (patch >= 0)
            {
                var arguments = instructions.GetRange(resolve + 1, patch - resolve - 1);
                var constructors = Enumerable.Range(0, arguments.Count)
                    .Where(i => arguments[i].OpCode == OpCodes.Newobj && Calls(arguments[i], "HarmonyLib.HarmonyMethod", ".ctor"))
                    .ToArray();
                var handlerNames = arguments.Select(StringOperand).Where(value => value != null && value.StartsWith("SetSpeed", StringComparison.Ordinal));
                // Harmony.Patch takes prefix, postfix, transpiler, then finalizer after the original method.
                registered = finalizer == null
                    ? constructors.Length == 1 && handlerNames.SequenceEqual(new[] { prefix })
                        && arguments.Skip(constructors[0] + 1).Count(i => i.OpCode == OpCodes.Ldnull) >= 3
                    : constructors.Length == 2 && handlerNames.SequenceEqual(new[] { prefix, finalizer })
                        && constructors[1] > constructors[0] + 2
                        && arguments[constructors[0] + 1].OpCode == OpCodes.Ldnull
                        && arguments[constructors[0] + 2].OpCode == OpCodes.Ldnull;
            }
            Checks.Check(registered, "Probe registers the expected prefix and finalizer for " + name);
        }

        string StringOperand(IlInstruction instruction) => instruction.OpCode == OpCodes.Ldstr
            ? reader.GetUserString(MetadataTokens.UserStringHandle(instruction.OperandToken & 0x00FFFFFF)) : null;

        bool Calls(IlInstruction instruction, string owner, string name)
        {
            if (!IlInstructionReader.IsCallOrCallvirtOrNewobj(instruction)) return false;
            var target = MetadataTokens.EntityHandle(instruction.OperandToken);
            if (target.Kind != HandleKind.MemberReference) return false;
            var reference = reader.GetMemberReference((MemberReferenceHandle)target);
            return reader.GetString(reference.Name) == name && TypeName(reader, reference.Parent) == owner;
        }
    }

    private static readonly string[] FrozenSources =
    {
        "android/AndroidCoroutine.cs",
        "android/AssemblyInfo.cs",
        "android/CalendarSnapshot.cs",
        "android/FloatInput.cs",
        "android/FloatLayout.cs",
        "android/GlobalAliases.cs",
        "android/HoldBridges.cs",
        "android/MobileCalendar.cs",
        "android/MobileGenerationMenu.cs",
        "android/MobileModPanel.cs",
        "android/MobileUiInputSurface.cs",
        "android/MobileVegetationMenu.cs",
        "android/MobileWorldMenu.cs",
        "android/PatchUI_MobileProfessionMenu.cs",
        "android/OptionalQoLScope.cs",
        "android/PanelGesture.cs",
        "android/PatchDivine_StaffCooldown.cs",
        "android/PatchRide_InfiniteStamina.cs",
        "android/PatchRide_SteedCooldown.cs",
        "android/PatchWorld_BoatCapacity.cs",
        "android/PatchWorld_Mover.cs",
        "android/TouchClaims.cs",
        "android/tests/MelonLoggerStub.cs",
        "android/tests/MelonPreferencesStub.cs",
        "android/tests/population-android/Stubs.cs",
        "android/tests/population-android/Program.cs",
        "android/PatchUI_MobileCalendarHud.cs",
        "android/tests/pet-protection/PetProtectionTests.csproj",
        "android/tests/pet-protection/Stubs.cs",
        "android/tests/pet-protection/Program.cs",
        "android/tests/combat-parameters/CombatParameterTests.csproj",
        "android/tests/combat-parameters/Stubs.cs",
        "android/tests/combat-parameters/Program.cs",
        "android/tests/IlInstructionReader.cs",
    };

    private static void VerifyFrozenSources()
    {
        var known = new Dictionary<string, string>
        {
            { "android/AndroidCoroutine.cs", "c3f16218e82cc26f9f8e5b9ed9e74aa1f81b666da821f0acccf35133fd9ae265" },
            { "android/AssemblyInfo.cs", "b5a7ade914d9e157d175ae9f7d42f40bb92cb608722875de4cd025ad50e86a14" },
            { "android/CalendarSnapshot.cs", "0ece4765f9a5311707f1a9bf0d61c491846cd8e17327ac4d09773c37eb0fdb8e" },
            { "android/FloatInput.cs", "de1dfaf27d5d32334d9dc4a69b2f28523789f963698b23e3396a328e9d08d8e0" },
            { "android/FloatLayout.cs", "b5b16687aedca34bb751a4603e72db813847c4a709a4c4aeeed948a7d941e1bc" },
            { "android/GlobalAliases.cs", "1285e209a5e659ba5a2358dba32113670e92a7eef11d7cf7aa9b69a323a7fee3" },
            { "android/HoldBridges.cs", "982ad14e89afc8337a9b30b51dd0ccdddbeee9b7e3a1c21acf326fdec457c916" },
            { "android/MobileCalendar.cs", "c6ea8e398df239c4caec62bcdb1ae1e0d6ba11bfbe0c202b7dcb258dd4b22901" },
            { "android/MobileGenerationMenu.cs", "c75c115333c7e161e5036dc6dd5b996c6d5c758940bc3f518c7fc2272d559a9e" },
            { "android/MobileModPanel.cs", "f73b66faab955a4278835171e5bcf34bd3bed6c1646984996de837b14182e95e" },
            { "android/MobileUiInputSurface.cs", "62d8e15aaab385853bfab63e36d382906c9ebdc17179520e52191526bb25fad7" },
            { "android/MobileVegetationMenu.cs", "5b60315579ddfbcbb7630a64f31010bb0824c284173a9b3019cab9dc5d73f647" },
            { "android/MobileWorldMenu.cs", "9e8281f1b41d8ae91ca7e79ef15d691d06281cb7d709d723e7a964fd10781d5e" },
            { "android/PatchUI_MobileProfessionMenu.cs", "7e4d1f37ce6342df09e513e6c8d5e7b0289f9fbedd6f6092c67bc7028a241f03" },
            { "android/OptionalQoLScope.cs", "6c1d02d0f92ba9a202ea26a5a0d05c0ea07c5d3cb7a64c05af8fa2f19b4e27ac" },
            { "android/PanelGesture.cs", "51071fefbc1a1ab4b8f23ee84bf10925c325d8414400b9ed186af238c136e97b" },
            { "android/PatchDivine_StaffCooldown.cs", "fed3aa92423d4cada13071dde8e04f8a4a2b49c6379220a0bf216b908aa74cda" },
            { "android/PatchRide_InfiniteStamina.cs", "02a27e7c21d865596e23db3cdfe405dafb8c9e95f303e45481b24a5f72b280fc" },
            { "android/PatchRide_SteedCooldown.cs", "b29cfe6d93af38e0d49e33dc4254c501a7b5ee8c664ecf473ec499cadc01eb52" },
            { "android/PatchWorld_BoatCapacity.cs", "3addaeaf8a4e1672bf1727e56e5b38efd242894c2bb1310937e0d923a435cc57" },
            { "android/PatchWorld_Mover.cs", "61e1f50f231342a9788af2282b04292e150ea6cf8ab9045adcc5c21af1fbfbb7" },
            { "android/TouchClaims.cs", "ff41eb50d02792ff8da8d62ed4f4a7c18a3d7ce3eb07d4ce79859c93f5fb140a" },
            { "android/tests/MelonLoggerStub.cs", "1fdb85df4e39b15f2910ecb636be3512bf3d5359f7baee52a6df54c835f4e4c7" },
            { "android/tests/MelonPreferencesStub.cs", "edc8807a38e79673fb251e90f9a8c7c92ffae3b8f6c50f761c552b4abe27ae50" },
            { "android/tests/population-android/Stubs.cs", "4acd6fd0dd282c1c2bb51bad36dbda1d53e343cfedd203941efce39923c75cf7" },
            { "android/tests/population-android/Program.cs", "1c6041f8fe66cfeaca8c985df81018d9de989a0fe0edc792e414449061d97463" },
            { "android/PatchUI_MobileCalendarHud.cs", "f6ec682bf32c8fbea3f1d1de3a2d457b46916776af7e1bd0e426f98309f5e13b" },
            { "android/tests/pet-protection/PetProtectionTests.csproj", "493391e9c4c3f71c00e4cc58bcfa6d20cb48f577bfd91183f7a70ab9f730b3b4" },
            { "android/tests/pet-protection/Stubs.cs", "270e3ef8f09628f9b919fd030b08949cc174fec80eb066d7367ea24d4d6bcce7" },
            { "android/tests/pet-protection/Program.cs", "a201fa3ea6d6687a1739de3dddf9495e736fa9880213347ae014ea45f6a083fc" },
            { "android/tests/combat-parameters/CombatParameterTests.csproj", "358fc51817d916686b13badfcdb75524662543e4fe0dd79a332edbcfe97a7b0c" },
            { "android/tests/combat-parameters/Stubs.cs", "adee57d465df5c4fcf792f20e912929c6a9deec74a8616e6c19e5754d1f0445c" },
            { "android/tests/combat-parameters/Program.cs", "97d87e1733d7a333d2c6120ab3d0caf3fe7f03a862df071869fce69ec1b714d1" },
            { "android/tests/IlInstructionReader.cs", "9a8734268731a6d17f973eeb80ed09b860e39528b92e1dcbead1e3ff8f92d1eb" },
        };
        foreach (string relative in FrozenSources)
        {
            string path = Path.Combine(SourceRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) { Checks.Check(false, "frozen source present: " + relative); continue; }
            string hash = Checks.ComputeSha256(path);
            if (!known.TryGetValue(relative, out string expected))
            {
                Checks.Check(false, "frozen source " + relative + " has no recorded hash");
                continue;
            }
            Checks.Check(hash == expected, "frozen source unchanged: " + relative);
        }
    }

    // Walks the raw method-signature blob by ECMA-335 element codes. BlobReader's
    // ReadSignatureTypeCode maps TypeHandle tokens inconsistently with the raw element
    // byte (observed 0x01 reported as Void on this runtime), so the element walk is done
    // explicitly; only the well-formed shapes this artifact uses are decoded.
    private static string SignatureTypes(MetadataReader reader, TypeDefinition definition, string methodName,
        bool includeReturnType = false)
    {
        foreach (var handle in definition.GetMethods())
        {
            var method = reader.GetMethodDefinition(handle);
            if (reader.GetString(method.Name) != methodName) continue;
            var blob = reader.GetBlobReader(method.Signature);
            blob.ReadByte(); // calling convention
            int count = blob.ReadCompressedInteger();
            string returnType = WalkElementType(reader, ref blob);
            var names = new List<string>();
            if (includeReturnType) names.Add(returnType);
            for (int index = 0; index < count; index++) names.Add(WalkElementType(reader, ref blob));
            return string.Join(",", names);
        }
        return "";
    }

    private static string WalkElementType(MetadataReader reader, ref BlobReader blob)
    {
        byte element = blob.ReadByte();
        if (element == 0x01) return "System.Void";
        if (element == 0x02) return "System.Boolean";
        if (element == 0x08) return "System.Int32";
        if (element == 0x0C) return "System.Single";
        if (element == 0x10) return WalkElementType(reader, ref blob) + "&";
        if (element == 0x11 || element == 0x12) return BlobTypeName(reader, blob.ReadTypeHandle());
        if (element == 0x15)
        {
            byte genericKind = blob.ReadByte(); // 0x11 VALUETYPE | 0x12 CLASS of the generic type definition
            if (genericKind != 0x11 && genericKind != 0x12) return "genericinst-invalid";
            string genericType = BlobTypeName(reader, blob.ReadTypeHandle());
            int argumentCount = blob.ReadCompressedInteger();
            var arguments = new List<string>();
            for (int index = 0; index < argumentCount; index++) arguments.Add(WalkElementType(reader, ref blob));
            return genericType + "<" + string.Join(",", arguments) + ">";
        }
        if (element == 0x18) return "System.IntPtr";
        return "element-0x" + element.ToString("x2", CultureInfo.InvariantCulture);
    }

    private static string BlobTypeName(MetadataReader reader, EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeReference:
            {
                var reference = reader.GetTypeReference((TypeReferenceHandle)handle);
                string ns = reader.GetString(reference.Namespace);
                string name = reader.GetString(reference.Name);
                return ns.Length == 0 ? name : ns + "." + name;
            }
            case HandleKind.TypeDefinition:
            {
                var definition = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
                string ns = reader.GetString(definition.Namespace);
                string name = reader.GetString(definition.Name);
                return ns.Length == 0 ? name : ns + "." + name;
            }
            default:
                return "";
        }
    }

    // Reads a literal int field's constant from the artifact metadata (the shared profile's
    // four policy constants), returning null when the field is missing or not an Int32 literal.
    private static int? ConstantValue(MetadataReader reader, TypeDefinitionHandle type, string fieldName)
    {
        foreach (var handle in reader.GetTypeDefinition(type).GetFields())
        {
            var field = reader.GetFieldDefinition(handle);
            if (reader.GetString(field.Name) != fieldName) continue;
            if ((field.Attributes & FieldAttributes.Literal) == 0 || (field.Attributes & FieldAttributes.HasDefault) == 0) return null;
            var constant = reader.GetConstant(field.GetDefaultValue());
            if (constant.TypeCode != ConstantTypeCode.Int32) return null;
            return reader.GetBlobReader(constant.Value).ReadInt32();
        }
        return null;
    }

    private static bool HasConstructorReference(MetadataReader reader, string typeName)
        => HasMemberReference(reader, typeName, ".ctor");

    private static bool HasMemberReference(MetadataReader reader, string typeName, string memberName)
    {
        foreach (var handle in reader.MemberReferences)
        {
            var reference = reader.GetMemberReference(handle);
            if (reader.GetString(reference.Name) == memberName && TypeName(reader, reference.Parent) == typeName) return true;
        }
        return false;
    }

    // Matches a class-level [HarmonyPatch(typeof(T), nameof(T.M))] by scanning the decoded
    // custom-attribute blob for the type and method names (the Type argument is serialized as
    // an assembly-qualified name, so both short names appear verbatim).
    private static bool HasClassHarmonyPatchTarget(MetadataReader reader, TypeDefinition definition, string typeName, string methodName)
    {
        foreach (var handle in definition.GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (!AttributeTypeName(reader, attribute.Constructor).StartsWith("HarmonyLib.HarmonyPatch", StringComparison.Ordinal)) continue;
            var blob = reader.GetBlobReader(attribute.Value);
            string text = System.Text.Encoding.UTF8.GetString(blob.ReadBytes(blob.RemainingBytes));
            if (text.Contains(typeName, StringComparison.Ordinal) && text.Contains(methodName, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    // Same-assembly calls compile to MethodDefinition tokens (not MemberReferences), so this
    // scans the method body for a call/callvirt whose 4-byte operand is the callee's metadata
    // token. The body is walked on real instruction boundaries (IlInstructionReader); the old raw
    // byte walk treated any operand byte equal to 0x28/0x6F as a call site and fabricated tokens
    // out of the bytes that followed it. Positive-only evidence for one known-shaped call.
    private static bool BodyCallsMethod(PEReader pe, MetadataReader reader, TypeDefinition definition,
        string methodName, string calleeName, string calleeType, TypeDefinitionHandle calleeDefinition = default)
    {
        int token = 0;
        foreach (var handle in reader.MethodDefinitions)
        {
            var candidate = reader.GetMethodDefinition(handle);
            if (reader.GetString(candidate.Name) != calleeName) continue;
            var declaringType = candidate.GetDeclaringType();
            if (!calleeDefinition.IsNil ? declaringType != calleeDefinition : TypeName(reader, declaringType) != calleeType) continue;
            token = MetadataTokens.GetToken(handle);
            break;
        }
        if (token == 0) return false;
        foreach (var handle in definition.GetMethods())
        {
            var method = reader.GetMethodDefinition(handle);
            if (reader.GetString(method.Name) != methodName) continue;
            if (method.RelativeVirtualAddress == 0) continue;
            byte[] il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
            string context = reader.GetString(definition.Name) + "::" + methodName;
            foreach (IlInstruction instruction in IlInstructionReader.Read(il, context))
            {
                if (!IlInstructionReader.IsCallOrCallvirt(instruction)) continue;
                if (instruction.OperandToken == token) return true;
            }
        }
        return false;
    }

    // Positive external/generic-call evidence on the existing instruction reader. Resolve
    // MethodSpecification to its real method token, and optionally its actual generic args.
    // This never scans raw operand bytes or source text for call names.
    private static bool BodyCallsTarget(PEReader pe, MetadataReader reader, TypeDefinition definition,
        string methodName, string calleeType, string calleeName, string genericArguments = null)
    {
        foreach (var handle in definition.GetMethods())
        {
            var method = reader.GetMethodDefinition(handle);
            if (reader.GetString(method.Name) != methodName || method.RelativeVirtualAddress == 0) continue;
            string context = reader.GetString(definition.Name) + "::" + methodName;
            foreach (var instruction in IlInstructionReader.Read(pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes(), context))
            {
                if (!IlInstructionReader.IsCallOrCallvirtOrNewobj(instruction)) continue;
                EntityHandle target = MetadataTokens.EntityHandle(instruction.OperandToken);
                string arguments = null;
                if (target.Kind == HandleKind.MethodSpecification)
                {
                    var specification = reader.GetMethodSpecification((MethodSpecificationHandle)target);
                    var blob = reader.GetBlobReader(specification.Signature);
                    if (blob.ReadByte() != 0x0A) throw new BadImageFormatException(context + " invalid method instantiation");
                    int count = blob.ReadCompressedInteger();
                    var decoded = new List<string>();
                    for (int index = 0; index < count; index++) decoded.Add(WalkElementType(reader, ref blob));
                    arguments = string.Join(",", decoded);
                    target = specification.Method;
                }
                if (genericArguments != null && arguments != genericArguments) continue;
                if (target.Kind == HandleKind.MemberReference)
                {
                    var reference = reader.GetMemberReference((MemberReferenceHandle)target);
                    if (TypeName(reader, reference.Parent) == calleeType && reader.GetString(reference.Name) == calleeName)
                        return true;
                }
                else if (target.Kind == HandleKind.MethodDefinition)
                {
                    var called = reader.GetMethodDefinition((MethodDefinitionHandle)target);
                    if (TypeName(reader, called.GetDeclaringType()) == calleeType && reader.GetString(called.Name) == calleeName)
                        return true;
                }
            }
        }
        return false;
    }

    // Collects every call/callvirt/newobj MemberReference target in one type's method bodies as
    // "DeclaringType::member", decoded on real instruction boundaries. Exact positive evidence,
    // and any hit on a banned token is decisive for the negative checks; a call-class operand that
    // names a MemberRef row outside the table is reported with its type/method/IL offset instead
    // of surfacing as a bare out-of-bounds read.
    private static HashSet<string> BodyReferencedMembers(PEReader pe, MetadataReader reader, TypeDefinition definition)
    {
        var members = new HashSet<string>();
        foreach (var handle in definition.GetMethods())
        {
            var method = reader.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0) continue;
            byte[] il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
            string context = reader.GetString(definition.Name) + "::" + reader.GetString(method.Name);
            foreach (IlInstruction instruction in IlInstructionReader.Read(il, context))
            {
                if (!IlInstructionReader.IsCallOrCallvirtOrNewobj(instruction)) continue;
                int operand = instruction.OperandToken;
                if ((operand & 0xFF000000) != 0x0A000000) continue; // MemberReference tokens only
                var memberHandle = (MemberReferenceHandle)MetadataTokens.EntityHandle(operand);
                int row = MetadataTokens.GetRowNumber(memberHandle);
                if (row < 1 || row > reader.MemberReferences.Count)
                    throw new BadImageFormatException(context + " call-class token at IL_"
                        + instruction.Offset.ToString("X4") + " names MemberRef row " + row
                        + " outside the " + reader.MemberReferences.Count + "-row table");
                var reference = reader.GetMemberReference(memberHandle);
                members.Add(TypeName(reader, reference.Parent) + "::" + reader.GetString(reference.Name));
            }
        }
        return members;
    }

    private static void CheckDivineArtifact(MetadataReader reader)
    {
        foreach (var shape in new[]
        {
            ("PatchDivine_HermesStaff", "RoutinePrefix", "_StartAbilityRoutine_d__17,Borrow&", "System.Void", 2),
            ("PatchDivine_HermesStaff", "Finalizer", "System.Exception,Borrow", "System.Exception", 2),
            ("PatchDivine_HermesStaff", "FriendlyTroll_ShouldRevertToTroll_Prefix", "Il2Cpp.FriendlyTroll,System.Boolean&", "System.Boolean", 2),
            ("PatchDivine_Artemis", "DamageAffectedEnemies_Prefix", "Il2Cpp.ArtemisArrow,Borrow&", "System.Void", 2),
            ("PatchDivine_Artemis", "Finalizer", "System.Exception,Borrow", "System.Exception", 2)
        })
        {
            var type = FindType(reader, "KingdomEnhancedMod", shape.Item1);
            Checks.Check(!type.IsNil, "divine artifact contains shared type " + shape.Item1);
            if (type.IsNil) continue;
            var definition = reader.GetTypeDefinition(type);
            CheckHandlers(reader, type, new Dictionary<string, int> { { shape.Item2, shape.Item5 } },
                MethodAttributes.Assembly, "internal static");
            Checks.Check(SignatureTypes(reader, definition, shape.Item2) == shape.Item3,
                "divine handler binds the actual native instance and managed receipt " + shape.Item1 + "." + shape.Item2);
            foreach (var methodHandle in definition.GetMethods())
            {
                var method = reader.GetMethodDefinition(methodHandle);
                if (reader.GetString(method.Name) != shape.Item2) continue;
                var signature = reader.GetBlobReader(method.Signature);
                signature.ReadSignatureHeader();
                signature.ReadCompressedInteger();
                Checks.Check(WalkElementType(reader, ref signature) == shape.Item4,
                    "divine handler preserves native exception/return binding " + shape.Item2);
            }
            foreach (var fieldHandle in definition.GetFields())
                Checks.Check(reader.GetString(reader.GetFieldDefinition(fieldHandle).Name) != "OriginalAbilityRanges",
                    "Android does not import the strong-key range registry");
            foreach (var methodHandle in definition.GetMethods())
            {
                string name = reader.GetString(reader.GetMethodDefinition(methodHandle).Name);
                Checks.Check(name != "ApplyCooldownProfile" && name != "OnStaffCooldownMultiplierChanged",
                    "Android leaves the existing staff cooldown writer as sole owner");
            }
        }
    }

    private static void CheckWorldLayoutArtifact(MetadataReader reader)
    {
        foreach (var shape in new[]
        {
            ("World_TowerSpots_Expand_Host_Patch", "Postfix", "Il2Cpp.World", "System.Void", "World", "OnLevelLoaded"),
            ("World_WallSpots_Expand_Host_Patch", "Postfix", "Il2Cpp.World", "System.Void", "World", "OnLevelLoaded"),
            ("Kingdom_DistributeTowerArchers_CleanupScopePatch", "Prefix", "Il2Cpp.Kingdom", "System.Boolean", "Kingdom", "DistributeTowerArchers")
        })
        {
            var type = FindType(reader, "KingdomEnhancedMod", shape.Item1);
            Checks.Check(!type.IsNil, "layout artifact contains shared handler type " + shape.Item1);
            if (type.IsNil) continue;
            CheckHandlers(reader, type, new Dictionary<string, int> { { shape.Item2, 1 } }, MethodAttributes.Private, "private static");
            var definition = reader.GetTypeDefinition(type);
            Checks.Check(SignatureTypes(reader, definition, shape.Item2) == shape.Item3,
                "layout handler binds the real Android instance type " + shape.Item3);
            Checks.Check(HasClassHarmonyPatchTarget(reader, definition, shape.Item5, shape.Item6),
                "layout handler declares its exact native target " + shape.Item5 + "." + shape.Item6);
            foreach (var handle in definition.GetMethods())
            {
                var method = reader.GetMethodDefinition(handle);
                if (reader.GetString(method.Name) != shape.Item2) continue;
                var signature = reader.GetBlobReader(method.Signature);
                signature.ReadSignatureHeader();
                signature.ReadCompressedInteger();
                Checks.Check(WalkElementType(reader, ref signature) == shape.Item4,
                    "layout handler has the expected return type " + shape.Item4);
                bool instanceNamed = false;
                foreach (var parameterHandle in method.GetParameters())
                {
                    var parameter = reader.GetParameter(parameterHandle);
                    if (parameter.SequenceNumber == 1 && reader.GetString(parameter.Name) == "__instance") instanceNamed = true;
                }
                Checks.Check(instanceNamed, "layout handler names the Harmony instance argument");
            }
        }
        var marker = FindType(reader, "KingdomEnhancedMod", "SpecialTowerRebuildMarker");
        Checks.Check(!marker.IsNil, "layout links the original shared marker type");
        if (!marker.IsNil)
        {
            var definition = reader.GetTypeDefinition(marker);
            Checks.Check(TypeName(reader, definition.BaseType) == "UnityEngine.MonoBehaviour"
                && (definition.Attributes & TypeAttributes.Sealed) != 0, "shared marker remains a sealed native MonoBehaviour wrapper");
            Checks.Check(definition.GetFields().Count == 0 && definition.GetInterfaceImplementations().Count == 0,
                "marker carries no state or new persistence/network interface");
            Checks.Check(SignatureTypes(reader, definition, ".ctor") == "System.IntPtr", "marker retains its native pointer constructor");
        }
        Checks.Check(!FindType(reader, "KingdomEnhancedMod", "SpecialTowerRebuild").IsNil,
            "artifact links special-tower rebuild/payment logic");
    }

    private static readonly string[] AndroidManualOrExcludedPatchOwners =
    {
        // Probe.OnInitializeMelon binds these combat, purchase, construction and map handlers directly.
        "KingdomEnhancedMod.PatchRoles_CrownStealer",
        "KingdomEnhancedMod.PatchRoles_KnightRecruitRange+Kingdom_FetchArchersForJob_RecruitRange_Patch",
        "KingdomEnhancedMod.PatchPlayer_HoldPurchase",
        "KingdomEnhancedMod.PatchWorld_EnemyManager",
        "KingdomEnhancedMod.PatchWorld_Construction",
        "KingdomEnhancedMod.PatchWorld_Level",
        "KingdomEnhancedMod.PatchWorld_Level_GetBlocks",

        // Probe binds these role-scale and world-layout handlers according to startup preferences.
        "KingdomEnhancedMod.NinjaStyleScale_Patch",
        "KingdomEnhancedMod.GreeceBankerScale_Patch",
        "KingdomEnhancedMod.HermitScale_Patch",
        "KingdomEnhancedMod.DogScale_Patch",
        "KingdomEnhancedMod.World_TowerSpots_Expand_Host_Patch",
        "KingdomEnhancedMod.World_WallSpots_Expand_Host_Patch",
        "KingdomEnhancedMod.Kingdom_DistributeTowerArchers_CleanupScopePatch",

        // Probe binds the vegetation, population, night-departure and wall engineer handlers directly.
        "KingdomEnhancedMod.ForestItem_FadeAndRemove_OptionalVegetation_Patch",
        "KingdomEnhancedMod.Grass_RemoveThicket_OptionalVegetation_Patch",
        "KingdomEnhancedMod.World_AddThicket_OptionalVegetation_Patch",
        "KingdomEnhancedMod.World_CanSpawnThicket_OptionalVegetation_Patch",
        "KingdomEnhancedMod.PopulationController_Update_DeerPopulation_Patch",
        "KingdomEnhancedMod.PopulationPerformanceApplyPatch",
        "KingdomEnhancedMod.BeggarCamp_Awake_Patch",
        "KingdomEnhancedMod.Beggar_PopulationLifecycle_Patch",
        "KingdomEnhancedMod.PatchWorld_NightDeparture",
        "KingdomEnhancedMod.PatchWorld_NightDepartureTravel",
        "KingdomEnhancedMod.WallEngineersPatches+AddWallPatch",
        "KingdomEnhancedMod.WallEngineersPatches+AddWorkerPatch",
        "KingdomEnhancedMod.WallEngineersPatches+ApplyToScenePatch",
        "KingdomEnhancedMod.WallEngineersPatches+DestroyWallPatch",
        "KingdomEnhancedMod.WallEngineersPatches+KingdomDisablePatch",
        "KingdomEnhancedMod.WallEngineersPatches+LoadScopePatch",
        "KingdomEnhancedMod.WallEngineersPatches+RemoveWorkerPatch",
        "KingdomEnhancedMod.WallEngineersPatches+ReplaceWallPatch",
        "KingdomEnhancedMod.WallEngineersPatches+ShouldFleePatch",
        "KingdomEnhancedMod.WallEngineersPatches+WallDamagePatch",
        "KingdomEnhancedMod.WallEngineersPatches+WallDisablePatch",
        "KingdomEnhancedMod.WallEngineersPatches+WallUnsafePatch",
        "KingdomEnhancedMod.WallEngineersPatches+WorkerDisablePatch",

        // Probe binds AndroidPetProtectionHooks, which forwards to the shared Droppable handlers.
        "KingdomEnhancedMod.Droppable_OnDisable_HermitPickupPolicy_Patch",
        "KingdomEnhancedMod.Droppable_OnDisable_PetGuard_Patch",
        "KingdomEnhancedMod.Droppable_OnEnable_HermitPickupPolicy_Patch",
        "KingdomEnhancedMod.Droppable_OnEnable_PetGuard_Patch",

        // Probe binds the Cat lifecycle hooks and substitutes FarmCatsWorldLoaded for the stock host.
        "KingdomEnhancedMod.Cat_OnDisable_FarmMovement_Patch",
        "KingdomEnhancedMod.Cat_OnEnable_FarmMovement_Patch",
        "KingdomEnhancedMod.Cat_Update_FarmMovement_Patch",
        "KingdomEnhancedMod.World_FarmCats_Stock_Host_Patch",

        // PatchWorld_FarmCats.InstallAndroidHooks binds these when farm cats are scheduled.
        "KingdomEnhancedMod.Cat_ApplyData_FarmMovement_Patch",
        "KingdomEnhancedMod.Cat_SavedState_FarmCats_Patch",
        "KingdomEnhancedMod.Cat_ShouldFlee_FarmCat_Patch",
        "KingdomEnhancedMod.PoolManager_InitPools_FarmCats_Patch",
        "KingdomEnhancedMod.Pool_FastDespawn_FarmCats_Patch",

        // RoleScaleHooks and native EntityUpdateDispatch replace these desktop scale hooks.
        "KingdomEnhancedMod.Deer_OnEnable_Patch",
        "KingdomEnhancedMod.Mover_Update_Patch",
        "KingdomEnhancedMod.Peasant_OnEnable_Patch",
        "KingdomEnhancedMod.WarriorPeasant_OnEnable_Patch",

        // AndroidProfessionPoolLifecycle re-registers crossbow bolts after native pool initialization.
        "KingdomEnhancedMod.PoolManager_Init_CrossbowBoltPool_Patch",
        // Android retries from ShopPlanner.Initialize because ARM64 ShopPlanner.Start is a four-byte tail call.
        "KingdomEnhancedMod.ShopPlanner_Start_WorldShopRetry_Patch",
    };

    private static void CheckHarmonyPatchOwnerCoverage(MetadataReader reader, HashSet<string> ownerNames,
        bool hasLurkerHooks)
    {
        bool HasHarmonyPatch(CustomAttributeHandleCollection attributes) => attributes.Any(handle =>
            AttributeTypeName(reader, reader.GetCustomAttribute(handle).Constructor) == "HarmonyLib.HarmonyPatch");

        string FullOwnerName(TypeDefinitionHandle handle)
        {
            var definition = reader.GetTypeDefinition(handle);
            var parent = definition.GetDeclaringType();
            return parent.IsNil ? TypeName(reader, handle) : FullOwnerName(parent) + "+" + reader.GetString(definition.Name);
        }

        var patchOwners = reader.TypeDefinitions.Where(handle =>
        {
            var definition = reader.GetTypeDefinition(handle);
            return HasHarmonyPatch(definition.GetCustomAttributes()) || definition.GetMethods().Any(method =>
                HasHarmonyPatch(reader.GetMethodDefinition(method).GetCustomAttributes()));
        }).Select(FullOwnerName).ToHashSet(StringComparer.Ordinal);

        var exceptions = AndroidManualOrExcludedPatchOwners.ToHashSet(StringComparer.Ordinal);
        // The shared Egypt scale type is linked on 2.4.0, where the Egypt summon hook is excluded.
        if (!hasLurkerHooks) exceptions.Add("KingdomEnhancedMod.PatchRoles_EgyptSummonScale");

        var unregistered = patchOwners.Except(ownerNames).Except(exceptions)
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Checks.Check(unregistered.Length == 0,
            "unregistered Android Harmony patch owners: " + string.Join(", ", unregistered));
        var stale = exceptions.Except(patchOwners)
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Checks.Check(stale.Length == 0,
            "stale Android Harmony patch owner exceptions: " + string.Join(", ", stale));
    }

    private static string[] ReadAssemblyMetadataValues(MetadataReader reader, string key)
    {
        var values = new List<string>();
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (AttributeTypeName(reader, attribute.Constructor) != "System.Reflection.AssemblyMetadataAttribute")
                continue;
            var blob = reader.GetBlobReader(attribute.Value);
            if (blob.ReadUInt16() != 1) continue;
            string entryKey = blob.ReadSerializedString();
            string entryValue = blob.ReadSerializedString();
            if (entryKey == key) values.Add(entryValue);
        }
        return values.ToArray();
    }

    private static void CheckProfessionCombatRegistrations(PEReader pe, MetadataReader reader, string expectedVersion)
    {
        var installer = FindType(reader, "KingdomEnhancedMod", "AndroidProfessionCombatHooks");
        Checks.Check(!installer.IsNil, "artifact contains the profession hook installer");
        if (installer.IsNil) return;

        var resolve = reader.GetTypeDefinition(installer).GetMethods().FirstOrDefault(handle =>
            reader.GetString(reader.GetMethodDefinition(handle).Name) == "ResolveOwners");
        Checks.Check(!resolve.IsNil, "profession hook installer resolves its owners");
        if (resolve.IsNil) return;

        int address = reader.GetMethodDefinition(resolve).RelativeVirtualAddress;
        byte[] il = pe.GetMethodBody(address).GetILBytes();
        var instructions = IlInstructionReader.Read(il,
            "AndroidProfessionCombatHooks::ResolveOwners");
        var ownerNames = instructions.Where(i => i.OpCode == System.Reflection.Emit.OpCodes.Ldstr)
            .Select(i => reader.GetUserString(MetadataTokens.UserStringHandle(i.OperandToken & 0x00FFFFFF)))
            .ToHashSet(StringComparer.Ordinal);
        // The Deadlands Knight slash binding separates 2.4.0 from the newer Android interop versions.
        bool hasLurkerHooks = reader.TypeReferences.Any(handle =>
        {
            var type = reader.GetTypeReference(handle);
            return reader.GetString(type.Name) == "_Slash_d__169"
                && TypeName(reader, type.ResolutionScope) == "Il2Cpp.Knight";
        });
        var fastRead = FindType(reader, "KingdomEnhancedMod", "Il2CppFastRead");
        // 2.4.5 also calls the property getter when the cached native pointer is zero.
        bool isAndroid245 = hasLurkerHooks && !fastRead.IsNil
            && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(fastRead),
                "LocalPosition", "UnityEngine.Transform", "get_localPosition_Injected");
        bool isAndroid25x = hasLurkerHooks && !isAndroid245 && !fastRead.IsNil
            && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(fastRead),
                "LocalPosition", "UnityEngine.Transform", "get_localPosition");
        string[] declaredVersions = ReadAssemblyMetadataValues(reader, "GameInteropVersion");
        Checks.Check(declaredVersions.Length == 1,
            "artifact declares a single GameInteropVersion assembly metadata entry");
        string declaredVersion = declaredVersions.Length == 1 ? declaredVersions[0] : null;
        string structuralVersion = !hasLurkerHooks ? "2.4.0" : isAndroid245 ? "2.4.5" : isAndroid25x ? "2.5.x" : null;
        string actualVersion = structuralVersion switch
        {
            "2.4.0" when declaredVersion == "2.4.0" => "2.4.0",
            "2.4.5" when declaredVersion == "2.4.5" => "2.4.5",
            "2.5.x" when declaredVersion is "2.5.3" or "2.5.4" => declaredVersion,
            _ => null
        };
        Checks.Check(actualVersion != null, "artifact matches a supported Android interop version");
        CheckHarmonyPatchOwnerCoverage(reader, ownerNames, hasLurkerHooks);
        if (expectedVersion != null)
            Checks.Check(expectedVersion == actualVersion,
                "artifact matches Android interop version " + expectedVersion);
        foreach (string hook in new[] { "HeavyShieldLurkerIntent", "HeavyShieldLurkerImpact" })
        {
            bool linked = !FindType(reader, "KingdomEnhancedMod", hook).IsNil;
            bool registered = ownerNames.Contains("KingdomEnhancedMod." + hook);
            Checks.Check(linked == hasLurkerHooks && registered == hasLurkerHooks,
                hook + " link and explicit registration match the Android interop version");
        }
        var registration = FindNestedType(reader, installer, "Registration");
        var registrationConstructor = registration.IsNil ? default : reader.GetTypeDefinition(registration)
            .GetMethods().FirstOrDefault(handle => reader.GetString(reader.GetMethodDefinition(handle).Name) == ".ctor");
        int ownerCount = registrationConstructor.IsNil ? 0 : instructions.Count(i => i.OpCode == OpCodes.Newobj
            && i.OperandToken == MetadataTokens.GetToken(registrationConstructor));
        int expectedOwnerCount = !hasLurkerHooks ? 573 : isAndroid245 ? 613 : 612;
        Checks.Check(ownerCount == expectedOwnerCount,
            "profession hook installer retains exactly " + expectedOwnerCount + " registered owners");
        const string oldBerserkerHook = "BerserkerPromotionSequence_Patch";
        Checks.Check(FindType(reader, "KingdomEnhancedMod", oldBerserkerHook).IsNil
                && !ownerNames.Contains("KingdomEnhancedMod." + oldBerserkerHook),
            "Android artifact excludes the old Berserker promotion sequence");
        const string mapLandUnlockHook = "UIMainMapLand_IsUnlockedCheck_245_Patch";
        foreach (var (hook, expectedTargets, newInteropOnly) in new[]
        {
            (mapLandUnlockHook, 1, true),
            ("EntityUpdateDispatch+MoverWorldBoundary", 1, false),
            ("EntityUpdateDispatch+KnightUpdate", 1, false),
            ("EntityUpdateDispatch+ArcherCacheBoundary", 1, false),
            ("WorldConfigProfiles_PoolManager_Init_Patch", 1, false),
            ("WorldConfigProfiles_CampaignSaveData_ApplyToScene_Patch", 1, false),
            ("WorldConfigProfiles_Level_GenerateInternal_Patch", 1, false),
            ("WorldConfigProfiles_Managers_OnLevelLoaded_Patch", 1, false),
            ("WorldConfigProfiles_Managers_PrepareUnload_Patch", 1, false),
            ("GhostHintTrigger_ApplyData_SubdirRestore_Patch", 1, false),
            ("PatchWorld_DuskSafeAutosave", 6, false),
            ("PatchWorld_TeleporterNetwork+CanPayPatch", 1, false),
            ("PatchWorld_TeleporterNetwork+PayPatch", 1, false),
            ("PatchWorld_TeleporterNetwork+NetworkHooks", 7, false),
            ("PatchWorld_BackgroundWallExtend+Hooks", 3, false),
            ("PatchWorld_EnemyHealth", 3, false),
            ("PatchWorld_EnemyHealth+AddEnemyResetPatch", 1, false),
            ("PatchWorld_GreedGrowBoss", 1, false),
            ("ForeignMercenaryPersistence+IslandSavePatch", 1, false),
            ("ForeignMercenaryPersistence+IslandDeletePatch", 1, false),
            ("ForeignMercenaryPersistence+WorldUnloadPatch", 1, false),
            ("ForeignMercenaryPersistence+PrefsPreparePatch", 1, false),
            ("ForeignMercenaryPersistence+CampaignCreatePatch", 1, false),
            ("ForeignMercenaryPersistence+CampaignSlotPatch", 1, false),
            ("ForeignMercenaryPersistence+CampaignDeleteAsyncPatch", 1, false),
            ("ForeignMercenaryPersistence+CampaignDeleteRoutinePatch", 1, false),
            ("ForeignMercenaryPersistence+ChallengeDeletePatch", 1, false),
            ("ForeignMercenaryPersistence+ChallengeDeleteRoutinePatch", 1, false),
            ("ForeignMercenaryPersistence+VoyageDepartPatch", 1, false),
            ("ForeignMercenaryPersistence+VoyageArrivePatch", 1, false),
            ("MetroOutpostPersistence+IslandSavePatch", 1, false),
            ("MetroOutpostPersistence+IslandDeletePatch", 1, false),
            ("MetroOutpostPersistence+WorldUnloadPatch", 1, false),
            ("MetroOutpostPersistence+PrefsPreparePatch", 1, false),
            ("MetroOutpostPersistence+CampaignCreatePatch", 1, false),
            ("MetroOutpostPersistence+CampaignSlotPatch", 1, false),
            ("MetroOutpostPersistence+CampaignDeleteAsyncPatch", 1, false),
            ("MetroOutpostPersistence+CampaignDeleteRoutinePatch", 1, false),
            ("MetroOutpostPersistence+ChallengeDeletePatch", 1, false),
            ("MetroOutpostPersistence+ChallengeDeleteRoutinePatch", 1, false),
            ("MetroOutpostPersistence+VoyageDepartPatch", 1, false),
            ("MetroOutpostPersistence+VoyageArrivePatch", 1, false),
            ("PatchWorld_MetroOutpost+WalletSendSuckPatch", 1, false),
            ("PatchWorld_MetroOutpost+PaymentHooks", 4, false),
            ("PatchWorld_MetroOutpost+EnemyAttackPatch", 1, false),
            ("PatchRoles_ForeignMercenaries+WarcryDamagePatch", 1, false),
            ("PatchRoles_ForeignMercenaries+BossBashPatch", 1, false),
            ("CitizenSettlementPersistence+IslandSavePatch", 1, false),
            ("CitizenSettlementPersistence+IslandDeletePatch", 1, false),
            ("CitizenSettlementPersistence+WorldUnloadPatch", 1, false),
            ("CitizenSettlementPersistence+PrefsPreparePatch", 1, false),
            ("CitizenSettlementPersistence+CampaignCreatePatch", 1, false),
            ("CitizenSettlementPersistence+CampaignSlotPatch", 1, false),
            ("CitizenSettlementPersistence+CampaignDeleteAsyncPatch", 1, false),
            ("CitizenSettlementPersistence+CampaignDeleteRoutinePatch", 1, false),
            ("CitizenSettlementPersistence+ChallengeDeletePatch", 1, false),
            ("CitizenSettlementPersistence+ChallengeDeleteRoutinePatch", 1, false),
            ("PatchWorld_CitizenSettlement+AwakePatch", 1, false),
            ("PatchWorld_CitizenSettlement+EnablePatch", 1, false),
            ("PatchWorld_CitizenSettlement+DisablePatch", 1, false),
            ("PatchWorld_CitizenSettlement+ApplyDataPatch", 1, false),
            ("PatchWorld_CitizenSettlement+SpawnPatch", 1, false),
            ("PatchWorld_CitizenSettlement+UpdatePatch", 1, false),
            ("PatchWorld_CitizenSettlement+PayPatch", 1, false),
            ("PatchWorld_CitizenSettlement+DespawnPatch", 1, false),
            ("PatchWorld_CitizenSettlement+DespawnSendPatch", 1, false),
            ("PatchWorld_CitizenSettlement+CanPayPatch", 1, false),
            ("PatchWorld_CitizenSettlement+PaymentHooks", 4, false),
            ("TradingPostCaravanPersistence+IslandSavePatch", 1, false),
            ("TradingPostCaravanPersistence+IslandDeletePatch", 1, false),
            ("TradingPostCaravanPersistence+WorldUnloadPatch", 1, false),
            ("TradingPostCaravanPersistence+PrefsPreparePatch", 1, false),
            ("TradingPostCaravanPersistence+CampaignCreatePatch", 1, false),
            ("TradingPostCaravanPersistence+CampaignSlotPatch", 1, false),
            ("TradingPostCaravanPersistence+CampaignDeleteAsyncPatch", 1, false),
            ("TradingPostCaravanPersistence+CampaignDeleteRoutinePatch", 1, false),
            ("TradingPostCaravanPersistence+ChallengeDeletePatch", 1, false),
            ("TradingPostCaravanPersistence+ChallengeDeleteRoutinePatch", 1, false),
            ("PatchWorld_TradingPostCaravan+SpawnerStartPatch", 1, false),
            ("PatchWorld_TradingPostCaravan+ForestRemovePatch", 1, false),
            ("PatchWorld_TradingPostCaravan+SpawnerDestroyPatch", 1, false),
            ("PatchWorld_TradingPostCaravan+WalletSendSuckPatch", 1, false),
            ("PatchWorld_TradingPostCaravan+PaymentHooks", 4, false),
            ("PatchWorld_BossWallOcclusion+BashScopePatch", 1, false),
            ("PatchWorld_BossWallOcclusion+DamageGuardPatch", 1, false),
            ("PatchWorld_GreedHurler+WavePatch", 1, false),
            ("PatchWorld_GreedHurler+BlueprintPatch", 1, false),
            ("PatchWorld_GreedHurler+PortalSavePatch", 1, false),
            ("PatchWorld_GreedHurler+BossHooks", 4, false),
            ("PatchWorld_GreedHurler+DamageHooks", 3, false),
            ("PatchWorld_GreedHurler+TrollHooks", 4, false),
            ("SamuraiMusketeerRuntime+AddArcherPatch", 1, false),
            ("SamuraiMusketeerRuntime+RemoveArcherPatch", 1, false),
            ("SamuraiMusketeerRuntime+KnightReusePatch", 1, false),
            ("SamuraiMusketeerRuntime+ArcherReusePatch", 1, false),
            ("SamuraiMusketeerRuntime+EgyptianRecruitPatch", 1, false),
            ("SamuraiMusketeerRuntime+DisbandPatch", 1, false),
            ("SamuraiMusketeerRuntime+DepartPatch", 1, false),
            ("SamuraiMusketeerRuntime+ArrivePatch", 1, false),
            ("HeavyShieldStealerIntent", 1, false),
            ("HeavyShieldStealerTrigger", 1, false),
            ("HeavyShieldBanner+ActivateObserver", 1, false),
            ("HeavyShieldBanner+DisableObserver", 1, false),
            ("FriendlyTrollDisguisePresence+AwakePatch", 1, false),
            ("NpcShieldUser_Awake_Patch", 1, false),
            ("NpcShieldUser_SetShieldEnabled_Patch", 1, false),
            ("Worker_HammerPromotion_Toggle_Patch", 1, false),
            ("WorkerPrefabPoolWarmup_Patch", 1, false),
            ("Worker_OnEnable_Patch", 1, false),
            ("NpcShieldUser_RPCRegistration_Patch", 1, false),
            ("PatchDivine_OtherArtefactCooldown", 2, false),
            ("PatchDivine_ArtefactBoost", 2, false),
            ("GiantificationPersistence+IslandHooks", 5, false),
            ("GiantificationPersistence+PrefsHooks", 3, false),
            ("GiantificationPersistence+CampaignDeleteRoutineHook", 1, false),
            ("GiantificationPersistence+VoyageHooks", hasLurkerHooks ? 4 : 3, false),
            ("GiantificationRuntime+LifecycleHooks", hasLurkerHooks ? 6 : 5, false),
            ("GiantificationRuntime+CombatHooks", 4, false),
            ("GiantificationRuntime+PaymentHooks", 4, false),
            ("ArtefactOrbitPersistence+IslandSaveScopePatch", 1, false),
            ("ArtefactOrbitPersistence+IslandCaptureMarkerPatch", 1, false),
            ("ArtefactOrbitPersistence+PrefsPreparePatch", 1, false),
            ("ArtefactOrbitPersistence+CampaignCreatePatch", 1, false),
            ("ArtefactOrbitPersistence+CampaignDeleteAsyncPatch", 1, false),
            ("ArtefactOrbitPersistence+CampaignDeleteRoutinePatch", 1, false),
            ("ArtefactOrbitPersistence+ChallengeDeletePatch", 1, false),
            ("ArtefactOrbitRuntime+EquipPatch", 1, false),
            ("ArtefactOrbitRuntime+RidePatch", 1, false),
            ("ArtefactOrbitRuntime+ShrineCanPayPatch", 1, false),
            ("ArtefactOrbitRuntime+ShrinePayPatch", 1, false),
            ("ArtefactOrbitRuntime+ShrineVisualCachePatch", 2, false),
            ("ArtefactOrbitRuntime+CastRoutinePatch", hasLurkerHooks ? 9 : 7, false),
            ("ArtefactOrbitRuntime+CastCancelPatch", 2, false),
            ("WarriorGhostLeaderGreece_StartDeathCountdown_LeashHold_Patch", 1, false),
            ("WarriorGhostGreece_StartDeathCountdown_LeashHold_Patch", 1, false),
            ("WarriorGhostLeaderGreece_ChargeMoveNext_Follow_Patch", 1, false),
            ("WarriorGhostGreece_ShouldCharge_Follow_Patch", 1, false),
            ("PatchRoles_ArcherEarlyRetreat", 1, false),
            ("ArcherEarlyRetreatOnDisable", 1, false),
            ("ArcherEarlyRetreatOnEnable", 1, false),
            ("AutoRestockCountsHooks+Archer_AssignJob", 1, false),
            ("AutoRestockCountsHooks+Archer_SetGuardSlot", 1, false),
            ("AutoRestockCountsHooks+Archer_EnterGuardSlot", 1, false),
            ("AutoRestockCountsHooks+Archer_ExitGuardSlot", 1, false),
            ("AutoRestockCountsHooks+PayableShop_HandleOnConstructionComplete", 1, false),
            ("HermitTowerRestockHooks+Kingdom_AddPayableShield", 1, false),
            ("HermitTowerRestockHooks+Kingdom_RemovePayableShield", 1, false),
            ("ItemOfPower_AnubisFlailCooldown_Patch", 1, true),
            ("HelsHead_AnubisFlailTrigger_Patch", 1, true),
            ("HelsHead_AnubisFlailDespawn_Patch", 1, true),
            ("HelsHead_AnubisFlailDisable_Patch", 1, true),
            ("PatchRoles_EgyptSummonScale", 1, true),
            ("PatchPerformance_SpatialTargeting+UpdatePass", 1, false),
            ("PatchPerformance_SpatialTargeting+PriorityQueryPreInject", 1, false),
            ("PatchPerformance_SpatialTargeting+PriorityQuery", 1, false),
            ("PatchPerformance_SpatialTargeting+LowPriorityQuery", 1, false),
            ("PatchPerformance_SpatialTargeting+RegisterPriority", 1, false),
            ("PatchPerformance_SpatialTargeting+DeregisterPriority", 1, false),
            ("PatchPerformance_SpatialTargeting+RegisterLowPriority", 1, false),
            ("PatchPerformance_SpatialTargeting+DeregisterLowPriority", 1, false),
            ("PatchPerformance_SpatialTargeting+LootQuery", 1, false),
            ("PatchPerformance_ToolAssignment", 1, false),
            ("PatchCombatChaseGuard+BerserkerUpdatePatch", 1, false),
            ("PatchCombatChaseGuard+NinjaUpdatePatch", 1, false),
            ("PatchCombatChaseGuard+BerserkerEnablePatch", 1, false),
            ("PatchCombatChaseGuard+NinjaEnablePatch", 1, false),
            ("PatchCombatChaseGuard+BerserkerDisablePatch", 1, false),
            ("PatchCombatChaseGuard+NinjaDisablePatch", 1, false),
            ("Managers_PrepareUnload_ShieldAudio_Patch", 1, false),
            ("Managers_OnLevelLoaded_ShieldAudio_Patch", 1, false),
            ("NpcShieldUser_SetShieldEnabled_UnloadAudio_Patch", 1, false),
            ("FleetGreekSquads+ScorePatch", 1, false),
            ("FleetGreekSquads+BoatRecruitPatch", 1, false),
            ("FleetGreekSquads+KnightRecruitPatch", 1, false),
            ("PatchMusketeerFormation+ArcherTryRecruitGuard", 1, false),
            ("PatchWorld_FleetBoatFormation+PlayerActivateFormationPatch", 1, false),
            ("PatchWorld_FleetBoatFormation+FormationReloadFormationPatch", 1, true),
            ("PatchWorld_FleetBoatFormation+FormationStartRecruitingPatch", 1, true),
            ("PatchWorld_FleetBoatFormation+FormationUnregisterUnitPatch", 1, false),
            ("PatchWorld_FleetBoatFormation+FormationOnDisablePatch", 1, false),
            ("PatchWorld_FleetBoatRecovery", 1, false),
            ("PatchEconomy_CurrencyBag", 8, false),
            ("PatchWorld_HermesShadeFallback+SpawnHermesShadePatch", 1, false),
            ("PatchWorld_HermesShadeFallback+TrySpawnMissingShadesPatch", 1, false),
            ("PatchWorld_HermesShadeFallback+InitDockPatch", 1, false),
            ("PatchWorld_HermesShadeFallback+DisableDockPatch", 1, false),
            ("PatchEconomy_MerchantSpeed+MerchantEnable", 1, false),
            ("PatchEconomy_MerchantSpeed+MerchantUpdate", 1, false),
            ("PatchEconomy_MerchantSpeed+MerchantDisable", 1, false),
            ("PatchEconomy_MerchantSpeed+MerchantDestroy", 1, false),
            ("PatchEconomy_MerchantSpeed+MuleFollow", 1, false),
            ("PatchEconomy_MerchantSpeed+MuleDisable", 1, false),
            ("PatchEconomy_GemChestBonus", 1, false),
            ("FarmMailboxRuntime+SavePatch", 1, false),
            ("WalletSetCurrencyTaxHook", 1, false),
            ("CoinCourierPersistence+IslandSaveScopePatch", 1, false),
            ("CoinCourierPersistence+IslandCaptureMarkerPatch", 1, false),
            ("CoinCourierPersistence+PrefsPreparePatch", 1, false),
            ("CoinCourierPersistence+CampaignCreatePatch", 1, false),
            ("CoinCourierPersistence+CampaignDeleteAsyncPatch", 1, false),
            ("CoinCourierPersistence+CampaignDeleteRoutinePatch", 1, false),
            ("CoinCourierPersistence+ChallengeDeletePatch", 1, false),
            ("CoinCourierPersistence+ChallengeDeleteRoutinePatch", 1, false),
            ("PatchDivine_FriendlyTroll+SquidOnEnablePatch", 1, false),
            ("PatchDivine_FriendlyTroll+SquidOnDisablePatch", 1, false),
            ("PatchDivine_FriendlyTroll+FriendlyTrollUpdatePatch", 1, false),
            ("PatchDivine_FriendlyTroll+FriendlyInitPatch", 1, false),
            ("PatchDivine_FriendlyTroll+FriendlyApplyDataPatch", 1, false),
            ("PatchDivine_FriendlyTroll+FriendlyDeserializePatch", 1, false),
            ("PatchDivine_FriendlyTroll+FriendlyResetPatch", 1, false),
            ("PatchDivine_FriendlyTroll+TrollOnEnablePatch", 1, false),
            ("PatchDivine_FriendlyTroll+TrollOnDisablePatch", 1, false),
            ("PatchDivine_FriendlyTroll+EnemyBlueprintInstantiatePatch", 1, false),
            ("PatchDivine_FriendlyTroll+TrollApplyDataPatch", 1, false),
            ("PatchDivine_FriendlyTroll+TrollAuthorityPatch", 1, false),
            ("PatchDivine_FriendlyTroll+PriorityTargetPatch", 1, false),
            ("FriendlyTrollDisguise+PriorityReselectPatch", 1, false),
            ("FriendlyTrollDisguise+LowPriorityReselectPatch", 1, false),
            ("PatchDivine_HermesHeadwear+HermesConversionContextPatch", 1, false),
            ("PatchDivine_HermesHeadwear+FriendlyTrollNativeMaskPatch", 1, false),
            ("PatchDivine_HermesHeadwear+FriendlyTrollInitPatch", 1, false),
            ("PatchDivine_HermesHeadwear+FriendlyTrollApplyDataPatch", 1, false),
            ("PatchDivine_HermesHeadwear+FriendlyTrollDeserializePatch", 1, false),
            ("PatchDivine_HermesHeadwear+FriendlyTrollSerializationPatch", 1, false),
            ("PatchDivine_HermesHeadwear+FriendlyTrollResetPatch", 1, false),
            ("PatchDivine_HermesHeadwear+PoolFastSpawnPatch", 1, false),
            ("PatchDivine_HermesHeadwear+PersistentOnDisablePatch", 1, false),
            ("PatchDivine_HermesHeadwear+IslandSaveDataSavePatch", 1, false),
            ("PatchDivine_HermesHeadwear+IslandSaveDataGetIdPatch", 1, false),
            ("PatchDivine_HermesHeadwear+TryCreateOrFindPatch", 1, false),
            ("PatchDivine_HermesHeadwear+RegisterComponentsPatch", 1, false),
            ("PatchDivine_HermesHeadwear+HeaderFlushPatch", 1, false),
            ("WorldEatingSerpent_OnEnable_SerpentLeash_Patch", 1, false),
            ("World_OnLevelLoaded_SerpentLeashHost_Patch", 1, false),
            ("PatchWorld_GrassSpread", 1, false),
            ("PatchWorld_BarrenGrassReseed", 4, false),
            ("World_DefenseSpacing_Supervisor_Host_Patch", 1, false),
            ("Mover_DefenseSpacing_DayAssemble_Spread_Patch", 1, false),
            ("Mover_DefenseSpacing_NightFollowerAnchor_Patch", 1, false),
            ("PayableBorder_Setup_ShieldWallTotem_Patch", 1, false),
            ("Kingdom_TrySpawnShieldWall_ShieldWallTotem_Patch", 1, false),
            ("Knight_CanJoinFormation_ShieldWallTotem_Patch", 1, false),
            ("Worker_CanJoinFormation_ShieldWallTotem_Patch", 1, false),
            ("Archer_CanJoinFormation_ShieldWallTotem_Patch", 1, false),
            ("Formation_UnitsInFormation_ShieldWallTotem_Patch", 1, false),
            ("Formation_StartRecruiting_ShieldWallTotem_Patch", 1, false),
            ("ShieldWallTotemPolling+IsPayablePatch", 1, false),
            ("ShieldWallTotemPolling+CanPayPatch", 1, false),
            ("ShieldWallTotemPolling+PayPatch", 1, false),
            ("ShieldWallTotemPolling+OnDisablePatch", 1, false),
            ("PatchWorld_BallistaBolt+ShootForceGetterPatch", 1, false),
            ("PatchWorld_BallistaBolt+LaunchPatch", 1, false),
            ("PoolManager_SpecialTowerRebuild_Init_Patch", 1, false),
            ("World_SpecialTowerRebuild_Diagnostics_Patch", 1, false),
            ("PayableUpgrade_SpecialTowerRebuild_Gate_Patch", 3, false),
            ("PatchWorld_WallScatterResume", 1, false),
            ("MusketeerBoardingPolicy+CanEmbarkPatch", 1, false),
            ("MusketeerBoardingPolicy+TargetPatch", 1, false),
            ("MusketeerBoardingPolicy+EmbarkPatch", 1, false),
            ("MusketeerBoardingPolicy+DemoteBeforeSavePatch", 1, false),
            ("Holder_InitializeTagCharacterPairs_Patch", 1, false),
            ("PatchEconomy_Shops", 2, false),
            ("Castle_Queue_Patch", 2, false),
            ("NorseBerserkerHermitPersistence+IslandSavePatch", 1, false),
            ("NorseBerserkerHermitPersistence+IslandMarkerPatch", 1, false),
            ("NorseBerserkerHermitPersistence+PrefsPreparePatch", 1, false),
            ("NorseBerserkerHermitPersistence+CampaignCreatePatch", 1, false),
            ("NorseBerserkerHermitPersistence+CampaignSetBiomePatch", 1, false),
            ("NorseBerserkerHermitPersistence+CampaignDeleteAsyncPatch", 1, false),
            ("NorseBerserkerHermitPersistence+CampaignDeleteRoutinePatch", 1, false),
            ("NorseBerserkerHermitRuntime+PoolInitPatch", 1, false),
            ("NorseBerserkerHermitRuntime+HolderInitPatch", 1, false),
            ("NorseBerserkerHermitRuntime+ApplyToScenePatch", 1, false),
            ("NorseBerserkerHermitRuntime+NetworkIdPatch", 1, false),
            ("NorseBerserkerHermitRuntime+HermitDestroyPatch", 1, false),
            ("NorseBerserkerHermitRuntime+AnimationPatch", 1, false),
            ("NorseBerserkerHermitRuntime+CabinLifecyclePatch", 2, false),
            ("NorseBerserkerHermitRuntime+CabinCanPayPatch", 1, false),
            ("NorseBerserkerHermitRuntime+CabinPayPatch", 1, false),
            ("NorseBerserkerHermitRuntime+PickUpPassengerPatch", 1, false),
            ("NorseBerserkerHermitRuntime+DumpPassengerPatch", 1, false),
            ("NorseBerserkerHermitRuntime+PickedUpPatch", 1, false),
            ("NorseBerserkerHermitRuntime+DroppedPatch", 1, false),
            ("NorseBerserkerHermitRuntime+HermitBoatPatch", 2, false),
            ("NorseBerserkerHermitRuntime+GreedDespawnPatch", hasLurkerHooks ? 3 : 1, false),
            ("NorseBerserkerHermitRuntime+GetHermitStatusPatch", 1, false),
            ("NorseBerserkerHermitRuntime+SetHermitStatusPatch", 1, false),
            ("NorseBerserkerHermitRuntime+PortalPatch", 1, false),
            ("NorseBerserkerHermitRuntime+BoatDeparturePatch", 1, false),
            ("NorseBerserkerHermitRuntime+UpgradeCanPayPatch", 1, false),
            ("NorseBerserkerHermitRuntime+UpgradePrefabPatch", 1, false),
            ("PatchRoles_GreeceFireHermitCabin+ApplyToScenePatch", 1, false),
            ("PatchRoles_GreeceFireHermitCabin+CabinLifecyclePatch", 2, false),
            ("PatchRoles_GreeceFireHermitCabin+CabinCanPayPatch", 1, false),
            ("PatchRoles_GreeceFireHermitCabin+CabinPayPatch", 1, false),
            ("PatchWorld_GreeceHermitQuota+LevelLayoutGeneratePatch", 1, false),
            ("Character_Promote_Patch", 1, false),
            ("Knight_TryRecruitAdditionalFollowers_Patch", 1, false),
            ("World_OnLevelLoaded_Patch", 1, false),
            ("NinjaRuntimePoolWarmup_Patch", 1, false),
            ("World_AddThicket_NinjaHidingSpot_Patch", 1, false),
            ("PayableTree_OnEnable_NinjaHidingSpot_Patch", 1, false),
            ("Archer_SetKnight_DeadlandsBinding_Patch", 1, false),
            ("Archer_AssignJob_DeadlandsBinding_Patch", 1, false),
            ("Archer_ShootCoroutine_DeadlandsInterval_Patch", 1, false),
            ("Knight_SlashCoroutine_Deadlands_Patch", 1, false),
            ("AnimationSync_Trigger_DeadlandsAnim_Patch", 1, false),
            ("Knight_SetAnimation_DeadlandsAnim_Patch", 1, false),
            ("Archer_SetAnimation_DeadlandsAnim_Patch", 1, false),
            ("Knight_OnDisable_DeadlandsCleanup_Patch", 1, false),
            ("Archer_OnDisable_DeadlandsCleanup_Patch", 1, false),
            ("Knight_Awake_MedievalNorsePowers_Patch", 1, false),
            ("Knight_OnEnable_MedievalNorsePowers_Patch", 1, false),
            ("Knight_OnDisable_MedievalNorsePowers_Patch", 1, false),
            ("Knight_ShouldSlash_MedievalNorsePowers_Patch", 1, false),
            ("Knight_ActivateStatueBuff_MedievalNorsePowers_Patch", 1, false),
            ("Knight_OnAnimSlash_MedievalNorsePowers_Patch", 1, false),
            ("Knight_ReleaseControl_MedievalNorsePowers_Patch", 1, false),
            ("Wallet_ApplyData_MedievalNorsePowers_Patch", 1, false),
            ("World_OnLevelLoaded_MedievalNorsePowers_Patch", 1, false),
            ("Knight_ShouldGoToWall_SamuraiNightFormation_Patch", 1, false),
            ("Knight_OnDisable_SamuraiPowerDash_Patch", 1, false),
            ("Knight_ShouldSlash_SamuraiReturn_Patch", 1, false),
            ("SummonGhostSteedAbility_ExpandedSquads_Patch", 1, false),
            ("SummonGhostSteedAbility_RemoveActiveGhost_Cooldown_Patch", 1, false),
            ("SummonGhostSteedAbility_UpdateSummonStatus_Teardown_Guard_Patch", 1, false),
            ("SummonGhostSteedAbility_DespawnUnits_Cooldown_Patch", 1, false),
            ("CrossWorldArtefactsRuntime+PoolPatch", 1, false),
            ("CrossWorldArtefactsRuntime+PoolActivationPatch", 1, false),
            ("CrossWorldArtefactsRuntime+AssetsPatch", 1, false),
            ("CrossWorldArtefactsRuntime+CastAnimationPatch", 1, false),
            ("CrossWorldArtefactsRuntime+CitizenBuffPatch", 1, false),
            ("CrossWorldArtefactsRuntime+ShopPlannerPatch", 2, false),
            ("CrossWorldArtefactsRuntime+ShrineVisualPatch", 1, false),
            ("CrossWorldArtefactsRuntime+ShrinePaymentPatch", 1, false),
            ("CrossWorldArtefactsRuntime+ShrinePaymentRpcPatch", 2, false),
            ("PatchRide_CrossWorldMount_Scope", 1, false),
            ("PatchRide_CrossWorldMount_BlockPlaced", 1, false),
            ("PatchRide_CrossWorldMount_GetBlocks", 1, false),
            ("PatchRide_CrossWorldMount_AssetsInit", 1, false),
            ("PatchRide_CrossWorldMount_SteedQuery", 1, false),
            ("PatchRide_CrossWorldMount_SpawnSteed", 1, false),
            ("PatchRide_CrossWorldMount_Pay", 1, false),
            ("PatchRide_CrossWorldMount_PoolInit", 1, false),
            ("PatchRide_CrossWorldMount_SaveLoadScope", 1, false),
            ("PatchRide_CrossWorldMount_PoolNameGuard", 1, false),
            ("PatchRide_CrossWorldMount_SwampEggRecovery", 1, false),
            ("PatchRide_SteedSpawnTrigger_Guard", 1, true),
            ("PatchExtensionIsland_ConfigGet", 1, false),
            ("PatchExtensionIsland_FilePropsRefresh", 1, false),
            ("PatchExtensionIsland_DefeatGreed", 1, false),
            ("PatchExtensionIsland_CavePortalStart", 1, false),
            ("PatchExtensionIsland_CavePortalAwake", 1, false),
            ("PatchExtensionIsland_CaveStateEnabled", 1, false),
            ("PatchExtensionIsland_CavePortalActivate", 1, false),
            ("PatchExtensionIsland_CaveCanBuildBomb", 1, false),
            ("PatchExtensionIsland_CaveStateChange", 1, false),
            ("PatchExtensionIsland_BombPurchaseSpawn", 1, false),
            ("PatchExtensionIsland_ForgeSpawn", 1, false),
            ("PatchExtensionIsland_LandChanged", 1, false),
            ("PatchExtensionIsland_BlockCandidates", 1, false),
            ("PatchExtensionIsland_ProgressionBootstrap", 1, false),
            ("ExtensionIslandMap_LoadLands_Patch", 1, false),
            ("ExtensionIslandMap_ClearLands_Patch", 1, false),
            ("ExtensionIslandMap_UpdateLands_Patch", 1, false),
            ("ExtensionIslandMap_UpdateLand_Patch", 1, false),
            ("ExtensionIslandMap_Confirm_Patch", 1, false),
            ("ExtensionIslandMapResult_BaseShowMoveNext_Patch", 1, false),
            ("Patch_MountIslandFreshObserver", 1, false),
            ("MountIslandGemRewards+LevelLoadedPatch", 1, false),
            ("MountIslandGemRewards+PopObjectsPatch", 1, false),
            ("MountIslandGemRewards+PrepareUnloadPatch", 1, false),
            ("MountIslandGemRewards+IslandCapturePatch", 1, false),
            ("MountIslandGemRewards+IslandDeletePatch", 1, false),
            ("MountIslandGemRewards+IslandMarkerPatch", 1, false),
            ("MountIslandGemRewards+PreparePatch", 1, false),
            ("MountIslandGemRewards+SpillPatch", 1, false),
            ("PerIslandGemSupply+GameUpdatePatch", 1, false),
            ("PerIslandGemSupply+PopObjectsPatch", 1, false),
            ("PerIslandGemSupply+LevelLoadedPatch", 1, false),
            ("PerIslandGemSupply+ApplyToScenePatch", 1, false),
            ("PerIslandGemSupply+PrepareUnloadPatch", 1, false),
            ("PerIslandGemSupply+IslandSavePatch", 1, false),
            ("PerIslandGemSupply+IslandDeletePatch", 1, false),
            ("PerIslandGemSupply+IslandMarkerPatch", 1, false),
            ("PerIslandGemSupply+PrefsPreparePatch", 1, false),
            ("PerIslandGemSupply+SpillPatch", 1, false),
            ("PerIslandGemSupply+CampaignCreatePatch", 1, false),
            ("PerIslandGemSupply+CampaignSetBiomePatch", 1, false),
            ("PerIslandGemSupply+CampaignDeleteAsyncPatch", 1, false),
            ("PerIslandGemSupply+CampaignDeleteRoutinePatch", 1, false),
            ("MapMountIcons_UpdateLand_Patch", 1, false),
            ("MapMountIcons_LandAwake_Patch", 1, false),
            ("MapMountIcons_ClusterEnable_Patch", 1, false),
            ("MapMountIcons_MenuDisable_Patch", 1, false),
            ("MapMountIcons_MenuTick_Patch", 1, false),
            ("PatchRoles_DogRecall", 1, false),
            ("Text_set_font_StaticBestFit", 1, false),
            ("Text_set_resizeTextForBestFit_StaticBestFit", 1, false),
            ("Text_OnEnable_StaticBestFit", 1, false),
            ("Boat_JavelinCapacity_Patch", 1, true),
            ("GiantificationRuntime+ProjectileHooks", 7, true),
            ("PatchRoles_JavelinFissionFix+Hooks", 14, true),
            ("PatchRoles_EgyptKnightSquad+Hooks", 16, true),
            ("PatchRoles_EgyptKnightSquires+Hooks", 39, true),
            ("PatchRoles_EgyptDemolisherHermit+ValidateDemolitionPatch", 1, true),
            ("PatchWorld_EgyptFleetBoats+ApplyToScenePatch", 1, true),
            ("PatchWorld_EgyptFleetBoats+ApplyFleetCarryPatch", 1, true),
            ("PatchWorld_EgyptFleetBoats+SetMinimumTechAgePatch", 1, true),
            ("PatchWorld_EgyptFleetBoats+CastleUpgradedPatch", 1, true),
            ("PatchWorld_EgyptFleetBoats+WallUpgradedPatch", 1, true),
            ("PatchWorld_EgyptFleetBoats+PoolInitPatch", 1, true),
            ("PatchWorld_EgyptBannerBoost+BuffDataStorageInitPatch", 1, true),
            ("PatchWorld_EgyptBannerBoost+FormationItemTypePatch", 1, true),
            ("PatchWorld_EgyptBannerBoost+StartRecruitingPatch", 1, true),
            ("PatchWorld_EgyptBannerBoost+RenderFormationIconsPatch", 1, true),
            ("PatchWorld_EgyptBannerBoost+HasSteedUnitIncreasePatch", 1, true),
            ("PatchWorld_EgyptBannerBoost+UnregisterUnitPatch", 1, true),
            ("PatchWorld_EgyptBannerBoost+WorkerApplicableBuffsPatch", 1, true),
            ("PatchRoles_EgyptDemolisherHermit+ResetWallPatch", 1, true),
            ("PatchRoles_EgyptDemolisherHermit+HolderInitPatch", 1, true),
            ("PatchRoles_EgyptDemolisherHermit+PoolInitPatch", 1, true),
            ("PatchRoles_EgyptDemolisherHermit+ApplyToScenePatch", 1, true),
            ("PatchRoles_EgyptDemolisherHermit+PrefsPreparePatch", 1, true),
            ("PatchRoles_EgyptDemolisherHermit+CabinLifecyclePatch", 2, true),
            ("PatchRoles_EgyptDemolisherHermit+CabinCanPayPatch", 1, true),
            ("PatchRoles_EgyptDemolisherHermit+CabinPayPatch", 1, true),
            ("RoleScaleHooks", hasLurkerHooks ? 25 : 23, false),
            ("PatchRoles_WorkerSpeedCombat", 14, false),
            ("PatchWorld_CatapultBarrelRelocate+Awake", 1, false),
            ("PatchWorld_CatapultBarrelRelocate+Start", 1, false),
            ("PatchWorld_CatapultBarrelRelocate+DeserializeFromData", 1, false),
            ("PatchWorld_CatapultBarrelRelocate+TryRecruit", 1, false),
            ("PatchWorld_CatapultBarrelRelocate+OnEnable", 1, false),
            ("PatchWorld_CatapultBarrelRelocate+OnDisable", 1, false),
            ("PatchWorld_CatapultBarrelRelocate+SetState", 1, false),
            ("PatchWorld_CatapultBarrelRelocate+RecvStateUpdate", 1, false),
            ("PatchWorld_CatapultBarrelRelocate+RecvOilNum", 1, false),
            ("PatchEconomy_PurseCounter", 17, false),
        })
        {
            bool shouldRegister = hook == mapLandUnlockHook ? isAndroid245 : !newInteropOnly || hasLurkerHooks;
            var names = hook.Split('+', 2);
            var owner = FindType(reader, "KingdomEnhancedMod", names[0]);
            bool linked = !(names.Length == 1 ? owner : FindNestedType(reader, owner, names[1])).IsNil;
            var positions = Enumerable.Range(0, instructions.Count).Where(i =>
                instructions[i].OpCode == System.Reflection.Emit.OpCodes.Ldstr &&
                reader.GetUserString(MetadataTokens.UserStringHandle(instructions[i].OperandToken & 0x00FFFFFF))
                    == "KingdomEnhancedMod." + hook).ToArray();
            Checks.Check(linked == (shouldRegister || hook == "PatchRoles_EgyptSummonScale")
                && positions.Length == (shouldRegister ? 1 : 0),
                hook + " link and exact registration match the Android interop version");
            if (!shouldRegister || positions.Length != 1) continue;
            // ResolveOwners emits GetType, the target-count literal, and a Registration array element.
            int constructor = positions[0] + 4;
            var targetCountOpcode = expectedTargets switch
            {
                1 => OpCodes.Ldc_I4_1,
                2 => OpCodes.Ldc_I4_2,
                3 => OpCodes.Ldc_I4_3,
                4 => OpCodes.Ldc_I4_4,
                5 => OpCodes.Ldc_I4_5,
                6 => OpCodes.Ldc_I4_6,
                7 => OpCodes.Ldc_I4_7,
                8 => OpCodes.Ldc_I4_8,
                9 or 10 or 14 or 16 or 17 or 23 or 25 or 39 => OpCodes.Ldc_I4_S,
                _ => throw new ArgumentOutOfRangeException(nameof(expectedTargets))
            };
            Checks.Check(!registrationConstructor.IsNil && constructor + 1 < instructions.Count
                && instructions[constructor].OpCode == OpCodes.Newobj
                && instructions[constructor].OperandToken == MetadataTokens.GetToken(registrationConstructor)
                && instructions[constructor + 1].OpCode == OpCodes.Stelem
                && instructions[constructor - 1].OpCode == targetCountOpcode
                && (targetCountOpcode != OpCodes.Ldc_I4_S
                    || (sbyte)il[instructions[constructor - 1].OperandOffset] == expectedTargets),
                hook + " declares exactly " + expectedTargets + " expected Harmony targets");
        }
        var mapLandUnlockOwner = FindType(reader, "KingdomEnhancedMod", mapLandUnlockHook);
        if (!mapLandUnlockOwner.IsNil)
            CheckMapLandUnlock245Artifact(pe, reader, reader.GetTypeDefinition(mapLandUnlockOwner));
        CheckHeroicBiomeICalls(pe, reader);
        Checks.Check(!ownerNames.Contains("KingdomEnhancedMod.ShopPlanner_Start_WorldShopRetry_Patch"),
            "Android never detours the four-byte ARM64 ShopPlanner.Start tail call");
        Checks.Check(!ownerNames.Contains("KingdomEnhancedMod.ArrowAttack_BestShotInternal_CrossbowmanLowTrajectory_Patch"),
            "Android does not resolve the desktop-only crossbow trajectory owner at startup");
        var shops = FindType(reader, "KingdomEnhancedMod", "PatchEconomy_Shops");
        Checks.Check(!shops.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(shops),
                "ShopPlanner_Initialize_AndroidRetry_Postfix", "KingdomEnhancedMod.PatchRoles_Castle", "RetryWorldShopsAfterPlannerStart"),
            "Android retries world shops from the planner initialization postfix");
        var defense = FindType(reader, "KingdomEnhancedMod", "PatchWorld_DefenseSpacing");
        Checks.Check(!defense.IsNil && !BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(defense))
                .Contains("UnityEngine.Physics2D::IgnoreLayerCollision"),
            "Android defense spacing never calls the stripped IgnoreLayerCollision ICall");
        var worldRoles = FindType(reader, "KingdomEnhancedMod", "World_OnLevelLoaded_Patch");
        Checks.Check(!worldRoles.IsNil && !BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(worldRoles))
                .Contains("Il2Cpp.World::get_worldBounds"),
            "Android Greek grass placement never reads the broken worldBounds marshaling accessor");
        var poolLifecycle = FindType(reader, "KingdomEnhancedMod", "AndroidProfessionPoolLifecycle");
        Checks.Check(!poolLifecycle.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(poolLifecycle),
                "RegisterPreparedPools", "KingdomEnhancedMod.PatchRoles_Castle", "ReRegisterModPools"),
            "Android registers cross-biome mod pools after native pool initialization");
        Checks.Check(!poolLifecycle.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(poolLifecycle),
                "RegisterPreparedPools", "KingdomEnhancedMod.WorkerPrefabPoolWarmup_Patch", "EnsureAlternateWorkerPools"),
            "Android warms alternate worker pools after native pool initialization");
        var workerEnable = FindType(reader, "KingdomEnhancedMod", "Worker_OnEnable_Patch");
        var config = FindType(reader, "KingdomEnhancedMod", "ModConfig");
        var roleScale = config.IsNil ? default : reader.GetTypeDefinition(config).GetFields().FirstOrDefault(handle =>
            reader.GetString(reader.GetFieldDefinition(handle).Name) == "RoleScaleEnabled");
        var workerPostfix = workerEnable.IsNil ? default : reader.GetTypeDefinition(workerEnable).GetMethods().FirstOrDefault(handle =>
            reader.GetString(reader.GetMethodDefinition(handle).Name) == "OnEnable_Postfix");
        Checks.Check(!roleScale.IsNil && !workerPostfix.IsNil && IlInstructionReader.Read(
                pe.GetMethodBody(reader.GetMethodDefinition(workerPostfix).RelativeVirtualAddress).GetILBytes(),
                "Worker_OnEnable_Patch::OnEnable_Postfix").Any(i => i.OpCode == OpCodes.Ldsfld
                    && i.OperandToken == MetadataTokens.GetToken(roleScale)),
            "Android worker OnEnable checks the optional RoleScaleEnabled preference");
        foreach (string optionalOwner in new[] { "WarriorPeasant_OnEnable_Patch", "Deer_OnEnable_Patch",
            "Peasant_OnEnable_Patch", "Mover_Update_Patch" })
            Checks.Check(!ownerNames.Contains("KingdomEnhancedMod." + optionalOwner),
                optionalOwner + " is not a universal Android owner");
        var banner = FindType(reader, "KingdomEnhancedMod", "HeavyShieldBanner");
        Checks.Check(!FindNestedType(reader, banner, "ActivateObserver").IsNil
                && !FindNestedType(reader, banner, "DisableObserver").IsNil,
            "Android heavy-shield banner includes both formation observers");
        Checks.Check(!banner.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(banner),
                "TryGetOrder", "KingdomEnhancedMod.PatchMusketeerFormation", "HasActiveDirectedTransaction")
            && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(banner),
                "TryGetOrder", "KingdomEnhancedMod.PatchWorld_FleetBoatFormation", "HasDirtyRowTypes"),
            "Android banner orders check both shared formation layout guards");
        var ninja = FindType(reader, "KingdomEnhancedMod", "PatchRoles_Ninja");
        Checks.Check(!ninja.IsNil
                && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(ninja),
                    "EnsureRuntimePools", "KingdomEnhancedMod.AndroidProfessionPoolLifecycle", "CanRegisterCustomPools")
                && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(ninja),
                    "EnsurePool", "KingdomEnhancedMod.AndroidProfessionPoolLifecycle", "CanRegisterCustomPools"),
            "Android gates Ninja runtime pool writes behind native InitPools readiness");
        foreach (string policy in new[] { "HeavyShieldCareerExclusion", "HeroBoardingPolicy" })
        {
            var owner = FindType(reader, "KingdomEnhancedMod", policy);
            Checks.Check(!owner.IsNil && reader.GetTypeDefinition(owner).GetNestedTypes()
                    .Any(nested => reader.GetString(reader.GetTypeDefinition(nested).Name) == "CanEmbarkPatch")
                && ownerNames.Contains("KingdomEnhancedMod." + policy + "+CanEmbarkPatch"),
                policy + " CanEmbarkPatch is linked and registered on Android");
        }

        var registry = FindType(reader, "KingdomEnhancedMod", "WorldEntityRegistry");
        var probe = FindType(reader, "OhMyMods.AndroidProbe", "Probe");
        foreach (string linkedType in new[] { "FriendlyTrollDisguise", "PatchDivine_FriendlyTroll", "HermesHeadwearCodec",
            "HermesHeadwearCycle", "HermesHeadwearDiagnostics", "HermesHeadwearVisuals", "PatchDivine_HermesHeadwear",
            "PatchWorld_SerpentLeash", "GrassSpreadPolicy", "PatchWorld_GrassSpread" })
            Checks.Check(!FindType(reader, "KingdomEnhancedMod", linkedType).IsNil, "artifact contains linked " + linkedType);
        var presence = FindType(reader, "KingdomEnhancedMod", "FriendlyTrollDisguisePresence");
        var presenceAwake = FindNestedType(reader, presence, "AwakePatch");
        Checks.Check(!presenceAwake.IsNil
            && ownerNames.Contains("KingdomEnhancedMod.FriendlyTrollDisguisePresence+AwakePatch"),
            "Android links and registers the disguise presence Awake patch");
        Checks.Check(!presenceAwake.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(presenceAwake),
                "Prepare", "Il2CppInterop.Runtime.Injection.ClassInjector", "IsTypeRegisteredInIl2Cpp"),
            "Android disguise presence checks for existing type registration");
        var disguise = FindType(reader, "KingdomEnhancedMod", "FriendlyTrollDisguise");
        Checks.Check(!disguise.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(disguise),
                "ReselectClosestTarget", "KingdomEnhancedMod.FriendlyTrollDisguisePresence", "CanRuleOutFriendlies"),
            "Android disguise target reselection uses the presence fast-path");
        var headwearVisuals = FindType(reader, "KingdomEnhancedMod", "HermesHeadwearVisuals");
        if (!headwearVisuals.IsNil)
        {
            var members = BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(headwearVisuals));
            Checks.Check(!members.Contains("UnityEngine.SpriteRenderer::get_flipY")
                && !members.Contains("UnityEngine.SpriteRenderer::set_flipY"),
                "Android Hermes headwear visuals avoid the stripped SpriteRenderer flipY ICalls");
        }
        CheckWorldEntityRegistryWiring(pe, reader, registry);
        foreach (string helper in new[] { "PatchHeroBannerFormation", "PatchCrossbowFormation", "CurrencyBagViewport", "MerchantSpeedPolicy",
            "FarmMailboxPolicy", "FarmMailboxVisuals", "NativeCoinFlightVisual", "TaxCollectionRules",
            "CoinCourierCampaignAccess", "CoinCourierCoinFlight", "CoinCourierEconomy", "CoinCourierLeisureCoin",
            "CoinCourierPersistence", "CoinCourierPurse", "CoinCourierRules", "CoinCourierRuntime", "CoinCourierSaveCodec",
            "CoinCourierShop", "CoinCourierShopOwner", "CoinCourierTargeting", "CoinCourierVisuals" })
            Checks.Check(!FindType(reader, "KingdomEnhancedMod", helper).IsNil, "artifact contains linked " + helper);
        foreach (string atlas in new[] { "KingdomEnhancedMod.FarmMailboxAtlas.png", "KingdomEnhancedMod.FarmPigeonAtlas.png",
            "KingdomEnhancedMod.CoinCourierBAtlas.png" })
            Checks.Check(reader.ManifestResources.Any(handle =>
            {
                var resource = reader.GetManifestResource(handle);
                return resource.Implementation.IsNil && reader.GetString(resource.Name) == atlas;
            }), "artifact embeds " + atlas);
        foreach (var (handler, callee, owner) in new[]
        {
            ("OnInitializeMelon", "Install", "PatchEconomy_TaxCollection"),
            ("OnDeinitializeMelon", "Uninstall", "PatchEconomy_TaxCollection"),
            ("OnUpdate", "Tick", "FarmMailboxRuntime"),
            ("OnDeinitializeMelon", "Clear", "FarmMailboxRuntime"),
            ("OnUpdate", "Tick", "CoinCourierPersistence"),
            ("OnUpdate", "Tick", "CoinCourierRuntime"),
            ("OnDeinitializeMelon", "Clear", "CoinCourierShop"),
            ("OnInitializeMelon", "SetHermesHeadwearCallback", "ModConfig"),
            ("OnDeinitializeMelon", "SetHermesHeadwearCallback", "ModConfig"),
            ("OnUpdate", "Tick", "PatchDivine_HermesHeadwear"),
            ("OnDeinitializeMelon", "ClearAll", "HermesHeadwearVisuals"),
            ("OnInitializeMelon", "TryWarmDriverRegistration", "SamuraiChoreoMotion"),
            ("OnInitializeMelon", "TryWarmDriverRegistration", "SamuraiDashVisuals"),
            ("OnDeinitializeMelon", "ClearAll", "SamuraiDashVisuals")
        })
            Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                    handler, callee, "KingdomEnhancedMod." + owner),
                "Probe." + handler + " calls " + owner + "::" + callee);
        var probeTicker = FindType(reader, "OhMyMods.AndroidProbe", "ProbeTicker");
        foreach (string callback in new[] { "OnApplicationFocus", "OnApplicationPause" })
            Checks.Check(!probeTicker.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probeTicker),
                    callback, "InvalidateSurfaceFrameRate", "OhMyMods.AndroidProbe.Probe"),
                "ProbeTicker." + callback + " invalidates the Surface frame-rate vote");
        Checks.Check(!probeTicker.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probeTicker),
                "OnGUI", "DrawPopups", "KingdomEnhancedMod.FarmMailboxRuntime"),
            "ProbeTicker.OnGUI draws farm mailbox popups");
        Checks.Check(!probeTicker.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probeTicker),
                "OnDestroy", "Clear", "KingdomEnhancedMod.FarmMailboxRuntime"),
            "ProbeTicker.OnDestroy clears farm mailbox state");
        CheckCoinCourierArtifact(pe, reader, probe, probeTicker);
        var hurler = FindType(reader, "KingdomEnhancedMod", "PatchWorld_GreedHurler");
        Checks.Check(!hurler.IsNil && !FindType(reader, "KingdomEnhancedMod", "GreedHurlerPolicy").IsNil,
            "Android links Greed Hurler runtime and policy");
        if (!hurler.IsNil)
        {
            var definition = reader.GetTypeDefinition(hurler);
            var members = BodyReferencedMembers(pe, reader, definition);
            foreach (var nested in definition.GetNestedTypes())
                members.UnionWith(BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(nested)));
            Checks.Check(!members.Any(member => member.Contains("forceRenderingOff", StringComparison.Ordinal)
                    || member.Contains("::get_flipY", StringComparison.Ordinal) || member.Contains("::set_flipY", StringComparison.Ordinal)
                    || member.Contains("maskInteraction", StringComparison.Ordinal)
                    || member.Contains("unscaledTimeAsDouble", StringComparison.Ordinal)
                    || member == "UnityEngine.Collider2D::ClosestPoint"
                    || member == "UnityEngine.Rigidbody2D::set_mass"
                    || member == "UnityEngine.Animator::get_speed"),
                "Android Greed Hurler avoids stripped Unity ICalls");
            Checks.Check(BodyCallsMethod(pe, reader, definition, "HideRenderers", "Hide", "KingdomEnhancedMod.AndroidUnityCompat")
                && BodyCallsMethod(pe, reader, definition, "RestoreRenderers", "Show", "KingdomEnhancedMod.AndroidUnityCompat")
                && BodyCallsMethod(pe, reader, definition, "Receive", "UnscaledSeconds", "KingdomEnhancedMod.AndroidUnityCompat"),
                "Android Greed Hurler uses the shared visibility and time compatibility boundary");
        }
        foreach (string atlas in new[] { "KingdomEnhancedMod.GreedHurlerAtlas.png", "KingdomEnhancedMod.GreedHurlerVictimAtlas.png" })
            Checks.Check(reader.ManifestResources.Any(handle =>
            {
                var resource = reader.GetManifestResource(handle);
                return resource.Implementation.IsNil && reader.GetString(resource.Name) == atlas;
            }), "artifact embeds " + atlas);
        var settlement = FindType(reader, "KingdomEnhancedMod", "PatchWorld_CitizenSettlement");
        Checks.Check(!settlement.IsNil, "Android links citizen settlement");
        if (!settlement.IsNil)
        {
            var members = BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(settlement));
            foreach (string banned in new[] { "forceRenderingOff", "flipY", "maskInteraction", "unscaledTimeAsDouble",
                "Rigidbody2D::set_mass", "Animator::get_speed", "Collider2D::ClosestPoint", "BaseSpriteFX" })
                Checks.Check(!members.Any(member => member.Contains(banned, StringComparison.Ordinal)),
                    "Citizen settlement avoids stripped " + banned);
        }
        foreach (string owner in new[] { "PatchWorld_TradingPostCaravan", "TradingPostCaravanVisuals", "TradingPostCaravanPersistence", "GiantificationRuntime" })
        {
            var type = FindType(reader, "KingdomEnhancedMod", owner);
            Checks.Check(!type.IsNil, "Android links " + owner);
            if (type.IsNil) continue;
            var members = new HashSet<string>(StringComparer.Ordinal);
            CollectMembers(type);
            foreach (string banned in new[] { "forceRenderingOff", "flipY", "maskInteraction", "unscaledTimeAsDouble",
                "Rigidbody2D::set_mass", "Animator::get_speed", "Collider2D::ClosestPoint", "BaseSpriteFX", "Shader::Find" })
                Checks.Check(!members.Any(member => member.Contains(banned, StringComparison.Ordinal)), owner + " avoids stripped " + banned);

            void CollectMembers(TypeDefinitionHandle handle)
            {
                var definition = reader.GetTypeDefinition(handle);
                members.UnionWith(BodyReferencedMembers(pe, reader, definition));
                foreach (var nested in definition.GetNestedTypes()) CollectMembers(nested);
            }
        }
        var giantVisuals = FindType(reader, "KingdomEnhancedMod", "GiantificationVisuals");
        Checks.Check(!giantVisuals.IsNil, "Android links giantification visuals");
        if (!giantVisuals.IsNil)
        {
            var definition = reader.GetTypeDefinition(giantVisuals);
            var members = BodyReferencedMembers(pe, reader, definition);
            foreach (var nested in definition.GetNestedTypes())
                members.UnionWith(BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(nested)));
            Checks.Check(!members.Any(member => member.Contains("forceRenderingOff", StringComparison.Ordinal)
                    || member.EndsWith("::get_flipY", StringComparison.Ordinal) || member.EndsWith("::set_flipY", StringComparison.Ordinal)
                    || member.EndsWith("::get_maskInteraction", StringComparison.Ordinal) || member.EndsWith("::set_maskInteraction", StringComparison.Ordinal)),
                "Android giantification visuals avoid stripped renderer ICalls");
            Checks.Check(BodyCallsMethod(pe, reader, definition, "Sync", "Hide", "KingdomEnhancedMod.AndroidUnityCompat")
                && BodyCallsMethod(pe, reader, definition, "Retire", "Show", "KingdomEnhancedMod.AndroidUnityCompat"),
                "Android giantification uses the visibility compatibility boundary");
        }
        CheckM2F1Artifact(pe, reader);
        CheckM2F2Artifact(pe, reader, hasLurkerHooks);
        CheckM2H1Artifact(pe, reader, probeTicker);
        CheckMobileCalendarHudArtifact(pe, reader, probe, probeTicker);
        CheckM2H2Artifact(pe, reader, probe, probeTicker, hasLurkerHooks, ownerNames);
        CheckM2PArtifact(pe, reader, probe, ownerNames);
        CheckM2U1Artifact(pe, reader, probe, probeTicker);
        CheckM2U2Artifact(pe, reader, probe, hasLurkerHooks);
        CheckRoleScaleArtifact(pe, reader, probe, hasLurkerHooks);
        CheckWorkerSpeedAndCatapultArtifact(pe, reader, probe);
        CheckPurseCounterArtifact(pe, reader, probe);
        CheckReseedAndHermitCabinArtifact(pe, reader, probe, hasLurkerHooks, isAndroid245);
        CheckEgyptPortArtifact(pe, reader, probe, hasLurkerHooks);
        CheckCrossWorldArtefactsArtifact(pe, reader, probe, probeTicker, hasLurkerHooks);
        CheckDuskSafeAutosaveArtifact(pe, reader, probe);
        var taxCollection = FindType(reader, "KingdomEnhancedMod", "PatchEconomy_TaxCollection");
        var taxCoinFlight = FindNestedType(reader, taxCollection, "TaxCoinFlight");
        Checks.Check(!taxCoinFlight.IsNil && !BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(taxCoinFlight))
                .Contains("UnityEngine.Shader::Find"),
            "Android TaxCoinFlight is linked and avoids the stripped Shader.Find ICall");
        var nativeCoinFlight = FindType(reader, "KingdomEnhancedMod", "NativeCoinFlightVisual");
        if (!nativeCoinFlight.IsNil)
        {
            var members = BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(nativeCoinFlight));
            Checks.Check(!members.Contains("UnityEngine.Shader::Find")
                && !members.Contains("UnityEngine.SpriteRenderer::set_flipY")
                && !members.Contains("UnityEngine.SpriteRenderer::get_flipY")
                && !members.Contains("UnityEngine.Animator::get_speed"),
                "Android native coin flights avoid stripped shader, flipY and Animator speed ICalls");
        }
        var bagViewport = FindType(reader, "KingdomEnhancedMod", "CurrencyBagViewport");
        if (!bagViewport.IsNil)
        {
            var members = BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(bagViewport));
            Checks.Check(!members.Contains("UnityEngine.Camera::WorldToViewportPoint")
                && !members.Contains("UnityEngine.Camera::ViewportToWorldPoint"),
                "Android CurrencyBagViewport avoids stripped WorldToViewportPoint/ViewportToWorldPoint ICalls");
            Checks.Check(members.Contains("UnityEngine.Camera::WorldToScreenPoint")
                && members.Contains("UnityEngine.Camera::ScreenToWorldPoint")
                && members.Contains("UnityEngine.Camera::get_pixelRect"),
                "Android CurrencyBagViewport projects through pixelRect and present ScreenPoint ICalls");
        }
        foreach (string handler in new[] { "FarmCatsWorldLoaded", "OnDeinitializeMelon" })
            Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                    handler, "Clear", "KingdomEnhancedMod.FleetGreekSquads"),
                "Probe." + handler + " clears Greek fleet reservations");
        Checks.Check(!registry.IsNil, "artifact contains linked WorldEntityRegistry");
        Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                "OnInitializeMelon", "Install", "KingdomEnhancedMod.WorldEntityRegistry"),
            "Probe installs WorldEntityRegistry during initialization");
        Checks.Check(FindType(reader, "KingdomEnhancedMod", "PatchDiag_FrameWatch").IsNil,
            "artifact excludes PatchDiag_FrameWatch");

        var objectLinks = FindNestedType(reader, fastRead, "ObjectLinks");
        foreach (var (owner, methodName) in new[] { (objectLinks, "Ready"), (fastRead, "ComponentLookupReady") })
        {
            bool hasExpectedProbe = false;
            if (!owner.IsNil)
            {
                var definition = reader.GetTypeDefinition(owner);
                if (hasLurkerHooks)
                {
                    hasExpectedProbe = BodyCallsTarget(pe, reader, definition, methodName, "ObjectLinks", "Matches");
                }
                else
                {
                    var method = definition.GetMethods().FirstOrDefault(handle =>
                        reader.GetString(reader.GetMethodDefinition(handle).Name) == methodName);
                    if (!method.IsNil)
                    {
                        var body = pe.GetMethodBody(reader.GetMethodDefinition(method).RelativeVirtualAddress);
                        var opCodes = IlInstructionReader.Read(body.GetILBytes(), methodName).Select(i => i.OpCode).ToArray();
                        // A direct false return may also be preceded by the cached-state check.
                        hasExpectedProbe = opCodes.SequenceEqual(new[] { OpCodes.Ldc_I4_0, OpCodes.Ret })
                            || (opCodes.SequenceEqual(new[]
                        {
                            OpCodes.Ldsflda, OpCodes.Call, OpCodes.Stloc_0, OpCodes.Ldloc_0, OpCodes.Brfalse_S,
                            OpCodes.Ldloc_0, OpCodes.Ldc_I4_0, OpCodes.Cgt, OpCodes.Ret, OpCodes.Ldc_I4_0, OpCodes.Ret
                        }) && BodyCallsTarget(pe, reader, definition, methodName, "System.Threading.Volatile", "Read"));
                    }
                }
            }
            Checks.Check(hasExpectedProbe, methodName + (hasLurkerHooks
                ? " calls the object-identity probe on Android 2.4.5+"
                : " returns false on the unchecked Android 2.4.0 path"));
        }
    }

    private static void CheckHeroicBiomeICalls(PEReader pe, MetadataReader reader)
    {
        foreach (var (owner, stripped) in new[]
        {
            ("PatchWorld_TeleporterNetwork", new[] { "UnityEngine.Shader::Find", "AudioEmitter::FadeOut",
                "UnityEngine.Renderer::get_forceRenderingOff", "UnityEngine.Renderer::set_forceRenderingOff",
                "UnityEngine.SpriteRenderer::get_flipY", "UnityEngine.SpriteRenderer::set_flipY",
                "UnityEngine.SpriteRenderer::get_maskInteraction", "UnityEngine.SpriteRenderer::set_maskInteraction",
                "UnityEngine.Texture2D::GetPixels32", "UnityEngine.Texture2D::ReadPixels",
                "UnityEngine.Graphics::Blit", "UnityEngine.Time::get_unscaledTimeAsDouble" }),
            ("PatchRoles_DeadlandsPowers", new[] { "UnityEngine.Animator::get_speed" }),
            ("PatchRoles_MedievalNorsePowers", new[] { "UnityEngine.Shader::Find",
                "UnityEngine.LineRenderer::set_useWorldSpace", "UnityEngine.LineRenderer::set_loop",
                "UnityEngine.LineRenderer::set_widthMultiplier", "UnityEngine.LineRenderer::set_numCapVertices",
                "UnityEngine.LineRenderer::set_numCornerVertices", "UnityEngine.LineRenderer::set_positionCount" }),
            ("SamuraiChoreoMotion", new[] { "UnityEngine.Physics2D::OverlapCapsuleNonAlloc", "UnityEngine.Animator::HasState",
                "UnityEngine.Animator::GetNextAnimatorStateInfo",
                "UnityEngine.Rigidbody2D::get_simulated", "UnityEngine.TrailRenderer::get_emitting",
                "UnityEngine.TrailRenderer::get_positionCount", "UnityEngine.TrailRenderer::get_widthMultiplier" }),
            ("SamuraiDashVisuals", new[] { "UnityEngine.Texture2D::GetPixels32", "UnityEngine.Graphics::Blit",
                "UnityEngine.Shader::Find", "UnityEngine.SpriteRenderer::get_flipY", "UnityEngine.SpriteRenderer::set_flipY",
                "UnityEngine.Texture2D::ReadPixels", "UnityEngine.TrailRenderer::get_emitting",
                "UnityEngine.TrailRenderer::get_positionCount" }),
            ("ZhugeLiumaRuntime", new[] { "UnityEngine.Rigidbody2D::get_simulated" })
        })
        {
            var handle = FindType(reader, "KingdomEnhancedMod", owner);
            Checks.Check(!handle.IsNil, "artifact contains linked " + owner);
            if (handle.IsNil) continue;
            var members = new HashSet<string>(StringComparer.Ordinal);
            CollectMembers(handle, members);
            foreach (string member in stripped)
                Checks.Check(!members.Contains(member), owner + " avoids " + member);
            if (owner == "SamuraiChoreoMotion")
            {
                var definition = reader.GetTypeDefinition(handle);
                Checks.Check(BodyCallsMethod(pe, reader, definition, "LandSlashPose", "SamePoseTarget",
                        "KingdomEnhancedMod.SamuraiChoreoMotion")
                    && BodyCallsTarget(pe, reader, definition, "LandSlashPose", "UnityEngine.Animator", "GetCurrentAnimatorStateInfo")
                    && BodyCallsTarget(pe, reader, definition, "LandSlashPose", "UnityEngine.Animator", "SetTrigger"),
                    "Android Samurai can exit an observed slash on the same live animator without HasState");
            }
            if (owner == "SamuraiDashVisuals")
            {
                var definition = reader.GetTypeDefinition(handle);
                Checks.Check(!members.Any(member => member.StartsWith("UnityEngine.RenderTexture::", StringComparison.Ordinal)),
                    "SamuraiDashVisuals avoids the GPU readback path");
                Checks.Check(BodyCallsMethod(pe, reader, definition, "Build", "CreateAndroidFlashMaterial", "KingdomEnhancedMod.SamuraiDashVisuals")
                    && BodyCallsMethod(pe, reader, definition, "Build", "DestroyAndroidFlashMaterial", "KingdomEnhancedMod.SamuraiDashVisuals")
                    && BodyCallsMethod(pe, reader, definition, "Remove", "DestroyAndroidFlashMaterial", "KingdomEnhancedMod.SamuraiDashVisuals")
                    && BodyCallsMethod(pe, reader, definition, "ClearAll", "DestroyAndroidFlashMaterial", "KingdomEnhancedMod.SamuraiDashVisuals"),
                    "Android Samurai dash visuals share one flash material per owner and destroy it on cleanup and build failure");
            }
        }

        void CollectMembers(TypeDefinitionHandle handle, HashSet<string> members)
        {
            var definition = reader.GetTypeDefinition(handle);
            members.UnionWith(BodyReferencedMembers(pe, reader, definition));
            foreach (var nested in definition.GetNestedTypes()) CollectMembers(nested, members);
        }
    }

    private static void CheckMobileCalendarHudArtifact(PEReader pe, MetadataReader reader,
        TypeDefinitionHandle probe, TypeDefinitionHandle probeTicker)
    {
        const string ns = "OhMyMods.AndroidProbe";
        var renderer = FindType(reader, ns, "PatchUI_MobileCalendarHud");
        Checks.Check(!renderer.IsNil, "the mobile calendar HUD renderer is linked");
        if (!renderer.IsNil)
        {
            var definition = reader.GetTypeDefinition(renderer);
            Checks.Check(definition.GetMethods().Select(reader.GetMethodDefinition).Any(method =>
                BodyCallsTarget(pe, reader, definition, reader.GetString(method.Name), "KingdomEnhancedMod.ImGuiCompat", "DrawTexture")),
                "the mobile calendar HUD draws icons and bars through ImGuiCompat.DrawTexture");

            var members = BodyReferencedMembers(pe, reader, definition);
            var cachedLabel = FindNestedType(reader, renderer, "CachedLabel");
            Checks.Check(!cachedLabel.IsNil && BodyCallsMethod(pe, reader, definition, "DrawLabel", "Resolve", "CachedLabel", cachedLabel)
                && !members.Contains("UnityEngine.GUIContent::.ctor")
                && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(cachedLabel), "Resolve", "UnityEngine.GUIContent", ".ctor")
                && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(cachedLabel), "Resolve", "UnityEngine.GUIContent", "set_text"),
                "the mobile calendar HUD creates and updates label content through CachedLabel.Resolve");
            foreach (var nested in definition.GetNestedTypes())
                members.UnionWith(BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(nested)));
            foreach (string banned in new[]
            {
                "UnityEngine.GUI::get_depth", "UnityEngine.GUI::set_depth", "UnityEngine.GUI::DrawTexture",
                "UnityEngine.GUIStyle::set_padding", "UnityEngine.GUIStyle::set_margin", "UnityEngine.GUIStyle::set_clipping",
                "UnityEngine.GUIStyle::set_richText", "UnityEngine.RectOffset::.ctor", "UnityEngine.GUI::set_matrix"
            })
                Checks.Check(!members.Contains(banned), "the mobile calendar HUD avoids " + banned);
        }

        Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
            "OnDeinitializeMelon", "Release", ns + ".MobileCalendar"), "Probe.OnDeinitializeMelon releases the mobile calendar");
        Checks.Check(!probeTicker.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probeTicker),
            "OnDestroy", "Release", ns + ".MobileCalendar"), "ProbeTicker.OnDestroy releases the mobile calendar");
        var calendar = FindType(reader, ns, "MobileCalendar");
        Checks.Check(!calendar.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(calendar),
            "Release", "Release", ns + ".PatchUI_MobileCalendarHud"), "MobileCalendar.Release releases the HUD texture cache");
    }

    private static void CheckM2H1Artifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probeTicker)
    {
        var renderer = FindType(reader, "OhMyMods.AndroidProbe", "PatchUI_MobilePopulationHud");
        Checks.Check(!renderer.IsNil, "the mobile population HUD renderer is linked");
        if (!renderer.IsNil)
        {
            var members = BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(renderer));
            Checks.Check(members.Contains("UnityEngine.GUI::Label"), "the population renderer draws native labels");
            var cachedLabel = FindNestedType(reader, renderer, "CachedLabel");
            Checks.Check(!cachedLabel.IsNil
                && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(renderer), "DrawLabel", "Resolve", "CachedLabel", cachedLabel)
                && BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(cachedLabel)).Contains("UnityEngine.GUIContent::set_text"),
                "the population renderer caches one GUIContent per label to avoid per-repaint IL2CPP string allocations");
            foreach (string stripped in new[]
            {
                "UnityEngine.GUI::get_depth", "UnityEngine.GUI::set_depth", "UnityEngine.GUIStyle::set_padding",
                "UnityEngine.GUIStyle::set_margin", "UnityEngine.GUIStyle::set_clipping",
                "UnityEngine.GUIStyle::set_richText", "UnityEngine.RectOffset::.ctor"
            })
                Checks.Check(!members.Contains(stripped), "the mobile population HUD avoids stripped " + stripped);
        }
        Checks.Check(!probeTicker.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probeTicker),
            "OnGUI", "DrawHud", "OhMyMods.AndroidProbe.MobilePopulation"), "ProbeTicker.OnGUI calls MobilePopulation.DrawHud");

        var restock = FindType(reader, "KingdomEnhancedMod", "PatchEconomy_AutoRestock");
        Checks.Check(!restock.IsNil && ConstantValue(reader, restock, "LaneCount") == 21,
            "the Android restock artifact has twenty-one lanes, including citizen halls, pike wings and javelin throwers");
        if (restock.IsNil) return;
        var target = reader.GetTypeDefinition(restock).GetMethods().Select(reader.GetMethodDefinition)
            .Single(method => reader.GetString(method.Name) == "RoleTarget");
        var fields = IlInstructionReader.Read(pe.GetMethodBody(target.RelativeVirtualAddress).GetILBytes(), "AutoRestock::RoleTarget")
            .Where(instruction => instruction.OpCode == OpCodes.Ldsfld
                && (instruction.OperandToken & 0xFF000000) == 0x04000000)
            .Select(instruction => reader.GetFieldDefinition(MetadataTokens.FieldDefinitionHandle(instruction.OperandToken & 0x00FFFFFF)))
            .Where(field => TypeName(reader, field.GetDeclaringType()) == "KingdomEnhancedMod.ModConfig")
            .Select(field => reader.GetString(field.Name)).ToHashSet();
        Checks.Check(fields.Contains("AutoRestockPapyrusScrollsTarget"),
            "Android RoleTarget reads the papyrus shop preference");
        Checks.Check(fields.Contains("AutoRestockForgeSwordsTarget"),
            "Android RoleTarget reads the forge shelf preference");
        Checks.Check(fields.Contains("AutoRestockCitizenHallsTarget"), "Android RoleTarget reads the citizen hall preference");
        Checks.Check(fields.Contains("AutoRestockJavelinThrowersTarget"),
            "Android RoleTarget reads the javelin throwers preference");
        foreach (string role in new[] { "Ninjas", "Berserkers", "CatapultBarrels", "FireTowerAmmo", "Pikemen" })
        {
            foreach (string side in new[] { "Left", "Right" })
                Checks.Check(fields.Contains("AutoRestock" + role + side + "Target"),
                    "Android RoleTarget reads the " + role + " " + side + " preference");
            Checks.Check(!fields.Contains("AutoRestock" + role + "Target"),
                "Android RoleTarget does not read the legacy " + role + " preference");
        }
    }

    private static void CheckM2H2Artifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probe,
        TypeDefinitionHandle probeTicker, bool hasLurkerHooks, HashSet<string> ownerNames)
    {
        const string mod = "KingdomEnhancedMod";
        var dispatch = FindType(reader, mod, "EntityUpdateDispatch");
        var nativeKeyReader = FindType(reader, mod, "HeavyShieldNativeKeyReader");
        var persistence = FindType(reader, mod, "HeavyShieldPersistence");
        Checks.Check(!dispatch.IsNil, "artifact links EntityUpdateDispatch");
        Checks.Check(!nativeKeyReader.IsNil, "artifact links HeavyShieldNativeKeyReader");
        foreach (var (source, method, target, callee) in new[]
        {
            (probe, "OnInitializeMelon", "HeavyShieldNativeKeyReader", "BindMainThread"),
            (probe, "OnInitializeMelon", "EntityUpdateDispatch", "Initialize"),
            (probe, "OnDeinitializeMelon", "EntityUpdateDispatch", "ResetForDeinitialize"),
            (probe, "OnDeinitializeMelon", "HeavyShieldNativeKeyReader", "ReleaseNativeResources"),
            (probeTicker, "OnDestroy", "HeavyShieldNativeKeyReader", "ReleaseNativeResources"),
            (dispatch, "Initialize", "EntityUpdateDispatch", "NotifyMoverDemand"),
            (dispatch, "ResetForDeinitialize", "PatchArcher_Options", "ClearUpdateCaches"),
            (persistence, "IsNativeKeyCurrent", "HeavyShieldNativeKeyReader", "EqualsCurrent")
        })
            Checks.Check(!source.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(source),
                    method, callee, mod + "." + target),
                method + " calls " + target + "::" + callee);

        // Level loads clear caches without cycling any hook on the hot-path targets.
        var moverBoundary = FindNestedType(reader, dispatch, "MoverWorldBoundary");
        Checks.Check(!moverBoundary.IsNil
                && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(moverBoundary),
                    "Postfix", "ClearUpdateCaches", mod + ".PatchArcher_Options"),
            "MoverWorldBoundary.Postfix clears PatchArcher_Options update caches");
        Checks.Check(!moverBoundary.IsNil
                && !BodyCallsTarget(pe, reader, reader.GetTypeDefinition(moverBoundary),
                    "Postfix", "HarmonyLib.Harmony", "Unpatch"),
            "Android MoverWorldBoundary.Postfix avoids Harmony.Unpatch detour-cache accumulation");
        Checks.Check(!dispatch.IsNil && reader.GetTypeDefinition(dispatch).GetMethods()
                .All(handle => reader.GetString(reader.GetMethodDefinition(handle).Name) != "ReleaseEmptyIl2CppDetour"),
            "Android EntityUpdateDispatch omits ReleaseEmptyIl2CppDetour");

        int expectedToken = hasLurkerHooks ? 100675994 : 100675946;
        Checks.Check(!nativeKeyReader.IsNil && ConstantValue(reader, nativeKeyReader, "GetItemMethodInfoToken") == expectedToken,
            "HeavyShieldNativeKeyReader.GetItemMethodInfoToken is " + expectedToken);
        foreach (string retired in new[]
        {
            "Archer_Update_RateCadence_Patch", "Knight_Update_GreekFire_Patch",
            "Knight_Update_DeadlandsCadence_Patch", "Archer_Update_DeadlandsCadence_Patch",
            "Mover_Update_DeadlandsSpeed_Patch", "Knight_Update_MedievalNorsePowers_Patch",
            "Mover_Update_SamuraiChoreo_Patch", "Knight_Update_SamuraiPowerDash_Patch"
        })
            Checks.Check(FindType(reader, mod, retired).IsNil && !ownerNames.Contains(mod + "." + retired),
                "artifact excludes retired Update owner " + retired);

        foreach (var (name, target, method) in new[]
        {
            ("MoverWorldBoundary", "Managers", "OnLevelLoaded"),
            ("KnightUpdate", "Knight", "OnDisable")
        })
        {
            var owner = FindNestedType(reader, dispatch, name);
            Checks.Check(!owner.IsNil && HasClassHarmonyPatchTarget(reader, reader.GetTypeDefinition(owner), target, method),
                name + " targets " + target + "." + method);
        }
    }

    private static void CheckM2PArtifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probe,
        HashSet<string> ownerNames)
    {
        const string mod = "KingdomEnhancedMod";
        const string nativeHook = "MelonLoader.NativeUtils.NativeHook`1";
        var helper = FindType(reader, mod, "NativeDetourHelper");
        Checks.Check(!helper.IsNil, "artifact links NativeDetourHelper");
        var tryInstall = helper.IsNil ? default : reader.GetTypeDefinition(helper).GetMethods().FirstOrDefault(handle =>
            reader.GetString(reader.GetMethodDefinition(handle).Name) == "TryInstall");
        Checks.Check(!tryInstall.IsNil && IlInstructionReader.Read(
                pe.GetMethodBody(reader.GetMethodDefinition(tryInstall).RelativeVirtualAddress).GetILBytes(),
                "NativeDetourHelper::TryInstall").Any(instruction =>
        {
            if (instruction.OpCode != OpCodes.Newobj) return false;
            var token = MetadataTokens.EntityHandle(instruction.OperandToken);
            if (token.Kind != HandleKind.MemberReference) return false;
            var constructor = reader.GetMemberReference((MemberReferenceHandle)token);
            if (constructor.Parent.Kind != HandleKind.TypeSpecification) return false;
            var signature = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)constructor.Parent).Signature);
            return signature.ReadByte() == 0x15 && signature.ReadByte() == 0x12
                && TypeName(reader, signature.ReadTypeHandle()) == nativeHook;
        }), "NativeDetourHelper.TryInstall constructs MelonLoader NativeHook<T>");
        Checks.Check(!reader.TypeReferences.Any(handle =>
                TypeName(reader, handle) == "BepInEx.Unity.IL2CPP.Hook.INativeDetour"),
            "Android artifact omits the BepInEx INativeDetour reference");

        foreach (var (owner, callee) in new[]
        {
            ("NativeDetourHelper", "ResolveTargets"),
            ("EntityUpdateDispatch", "InstallNativeDetours"),
            ("PatchCombatChaseGuard", "InstallNativeDetours"),
            ("PatchDivine_FriendlyTroll", "InstallNativeDetours"),
            ("PatchWorld_DuskSafeAutosave", "InstallNativeDetours")
        })
            Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                    "OnInitializeMelon", callee, mod + "." + owner),
                "Probe.OnInitializeMelon calls " + owner + "::" + callee);

        foreach (string lifecycle in new[] { "OnInitializeMelon", "OnDeinitializeMelon" })
            Checks.Check(!probe.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(probe),
                    lifecycle, mod + ".NativeDetourHelper", "set_AndroidCallbacksEnabled"),
                "Probe." + lifecycle + " controls the process-wide hooks' Android callback gate");
        foreach (var (ownerName, callback) in new[]
        {
            ("EntityUpdateDispatch", "RunMoverUpdate"), ("EntityUpdateDispatch", "RunArcherUpdate"),
            ("EntityUpdateDispatch", "RunKnightUpdate"),
            ("PatchCombatChaseGuard", "ScannerRefreshCallback"), ("PatchDivine_FriendlyTroll", "FindPriorityCallback"),
            ("PatchWorld_DuskSafeAutosave", "CanSaveCallback")
        })
        {
            var owner = FindType(reader, mod, ownerName);
            Checks.Check(!owner.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(owner),
                    callback, mod + ".NativeDetourHelper", "get_AndroidCallbacksEnabled"),
                ownerName + "::" + callback + " respects the Android callback gate");
        }
        // Every native entry must keep an outer catch handler so managed exceptions cannot cross ARM64 native frames.
        foreach (var (ownerName, callback) in new[]
        {
            ("EntityUpdateDispatch", "MoverUpdateCallback"), ("EntityUpdateDispatch", "ArcherUpdateCallback"),
            ("EntityUpdateDispatch", "KnightUpdateCallback"),
            ("PatchCombatChaseGuard", "ScannerRefreshCallback"), ("PatchDivine_FriendlyTroll", "FindPriorityCallback"),
            ("PatchWorld_DuskSafeAutosave", "CanSaveCallback")
        })
        {
            var owner = FindType(reader, mod, ownerName);
            var methodHandle = owner.IsNil ? default : reader.GetTypeDefinition(owner).GetMethods()
                .FirstOrDefault(handle => reader.GetString(reader.GetMethodDefinition(handle).Name) == callback);
            Checks.Check(!methodHandle.IsNil && pe.GetMethodBody(reader.GetMethodDefinition(methodHandle).RelativeVirtualAddress)
                    .ExceptionRegions.Any(region => region.Kind == ExceptionRegionKind.Catch),
                ownerName + "::" + callback + " has an outer catch boundary for ARM64 native callbacks");
        }
        var friendlyTroll = FindType(reader, mod, "PatchDivine_FriendlyTroll");
        Checks.Check(!friendlyTroll.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(friendlyTroll),
                "FindPriorityCallback", "System.Runtime.InteropServices.Marshal", "WriteIntPtr"),
            "PatchDivine_FriendlyTroll::FindPriorityCallback clears out target pointer on fail-closed/exception exit");

        foreach (var (outer, retired) in new[]
        {
            ("EntityUpdateDispatch", "ArcherUpdate"),
            ("PatchCombatChaseGuard", "ScannerRefreshPatch"),
            ("PatchDivine_FriendlyTroll", "ChargeCallerPatch")
        })
            Checks.Check(FindNestedType(reader, FindType(reader, mod, outer), retired).IsNil
                    && !ownerNames.Contains(mod + "." + outer + "+" + retired),
                "artifact and ResolveOwners omit retired Harmony owner " + outer + "+" + retired);

        var dispatch = FindType(reader, mod, "EntityUpdateDispatch");
        var boundary = FindNestedType(reader, dispatch, "ArcherCacheBoundary");
        Checks.Check(!boundary.IsNil && HasClassHarmonyPatchTarget(reader, reader.GetTypeDefinition(boundary),
                "Il2Cpp.Archer,", "OnDisable"), "ArcherCacheBoundary targets Archer.OnDisable");

        var registeredOwners = ownerNames.Where(name => name.StartsWith(mod + ".", StringComparison.Ordinal)).Select(name =>
        {
            string[] parts = name[(mod.Length + 1)..].Split('+');
            var owner = FindType(reader, mod, parts[0]);
            for (int i = 1; i < parts.Length; i++) owner = FindNestedType(reader, owner, parts[i]);
            return owner;
        }).Where(owner => !owner.IsNil).ToArray();
        foreach (var (type, method) in new[]
        {
            ("Mover", "Update"), ("Archer", "Update"), ("Knight", "Update"),
            ("Scanner", "Refresh"), ("Troll", "FindPriorityChargeTarget")
        })
            Checks.Check(!registeredOwners.Any(owner => HasClassHarmonyPatchTarget(reader,
                    reader.GetTypeDefinition(owner), "Il2Cpp." + type + ",", method)),
                "ResolveOwners leaves " + type + "." + method + " to the raw native detour");
    }

    private static void CheckM2U1Artifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probe,
        TypeDefinitionHandle probeTicker)
    {
        const string mod = "KingdomEnhancedMod";
        const string android = "OhMyMods.AndroidProbe";
        const string panelType = mod + ".KnightStylePanel";
        var panel = FindType(reader, mod, "KnightStylePanel");
        var section = FindType(reader, android, "MobileKnightStyleSection");
        Checks.Check(!FindType(reader, mod, "KnightStylePanelCore").IsNil, "Android artifact links KnightStylePanelCore");
        Checks.Check(!panel.IsNil, "Android artifact links KnightStylePanel");
        Checks.Check(!section.IsNil, "Android artifact links MobileKnightStyleSection");
        Checks.Check(!panel.IsNil && !reader.GetTypeDefinition(panel).GetMethods().Any(handle =>
                reader.GetString(reader.GetMethodDefinition(handle).Name) == "DrawSection"),
            "Android KnightStylePanel omits desktop DrawSection");

        var profession = FindType(reader, android, "MobileProfessionMenu");
        Checks.Check(!profession.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(profession),
                "Draw", "Draw", android + ".MobileKnightStyleSection"),
            "MobileProfessionMenu.Draw renders MobileKnightStyleSection");
        var mobilePanel = FindType(reader, android, "MobileModPanel");
        foreach (string method in new[] { "Draw", "Dispose" })
            Checks.Check(!mobilePanel.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(mobilePanel),
                    method, "SetSectionVisible", panelType),
                "MobileModPanel." + method + " synchronizes KnightStylePanel visibility");
        foreach (string method in new[] { "OnDeinitializeMelon", "FarmCatsWorldLoaded" })
            Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                    method, "SetSectionVisible", panelType),
                "Probe." + method + " clears KnightStylePanel visibility");
        Checks.Check(!probeTicker.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probeTicker),
                "OnGUI", "SetSectionVisible", panelType),
            "ProbeTicker.OnGUI clears KnightStylePanel visibility outside active gameplay");
        Checks.Check(!panel.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(panel),
                "MobileApply", "ReadContext", panelType),
            "KnightStylePanel.MobileApply re-checks contextKey before applying");

        if (!section.IsNil)
        {
            var definition = reader.GetTypeDefinition(section);
            var members = BodyReferencedMembers(pe, reader, definition);
            foreach (var nested in definition.GetNestedTypes())
                members.UnionWith(BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(nested)));
            foreach (string member in new[] { "Button", "Box", "set_enabled", "set_color" })
                Checks.Check(!members.Contains("UnityEngine.GUI::" + member),
                    "MobileKnightStyleSection avoids direct GUI." + member + " calls");
        }
    }

    private static void CheckM2U2Artifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probe,
        bool hasLurkerHooks)
    {
        const string mod = "KingdomEnhancedMod";
        const string profilesType = mod + ".WorldConfigProfiles";

        var hold = FindType(reader, mod, "PatchPlayer_HoldPurchase");
        Checks.Check(!hold.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(hold),
                "ClassifyGoods", "IsCurrentPavilionMuNiuShop", mod + ".ZhugeRuntime"),
            "Android hold purchase classifies the current Zhuge Pavilion workshop");
        foreach (string asset in new[] { "ZhugeStargazePavilion.png", "ZhugeMuNiuTool.png",
            "FarmPastureBucketTool.png", "FarmPasturePitchforkTool.png", "CitizenSettlementAtlas.png", "CitizenSettlementSignAtlas.png", "MercM10_SengokuSamuraiAtlas.png", "MercM1_SultanCannoneerAtlas.png", "MercM3_HeavyCrossbowAtlas.png", "MercM4_EasternGeneralAtlas.png", "MercM5_LineMusketeerAtlas.png", "TradingPostAtlas.png", "TradingPostSignAtlas.png", "TradingChestAtlas.png", "PortalMarketStallAtlas.png", "PortalMarketBannersAtlas.png" })
        {
            string name = mod + "." + asset;
            Checks.Check(reader.ManifestResources.Any(handle =>
            {
                var resource = reader.GetManifestResource(handle);
                return resource.Implementation.IsNil && reader.GetString(resource.Name) == name;
            }), "Android embeds " + name);
        }

        var config = reader.GetTypeDefinition(FindType(reader, mod, "ModConfig"));
        foreach (string feature in new[] { "EgyptFleetBoats", "EgyptBannerBoost" })
        {
            Checks.Check(config.GetFields().Any(handle => reader.GetString(reader.GetFieldDefinition(handle).Name)
                    == feature + "Enabled"),
                "Android config includes " + feature);
            Checks.Check(BodyCallsMethod(pe, reader, config, "Toggle" + feature, "Save", mod + ".ModConfig"),
                "Android " + feature + " toggle saves through ModConfig");
        }
        Checks.Check(BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe), "OnDeinitializeMelon",
                "ClearForDeinitialize", mod + ".PatchWorld_EgyptFleetBoats") == hasLurkerHooks
            && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe), "OnDeinitializeMelon",
                "ClearForDeinitialize", mod + ".PatchWorld_EgyptBannerBoost") == hasLurkerHooks,
            "Android deinitialization clears Egypt caches on supported interop");

        var profiles = FindType(reader, mod, "WorldConfigProfiles");
        Checks.Check(!profiles.IsNil, "Android artifact links WorldConfigProfiles");
        Checks.Check(!FindType(reader, mod, "IslandMapAtlasContract").IsNil,
            "Android artifact links the shared island map atlas contract");
        foreach (string atlas in new[] { "Parchment", "Icons", "Tooltip" })
        {
            string name = mod + ".IslandMap" + atlas + "Atlas.png";
            Checks.Check(reader.ManifestResources.Any(handle =>
            {
                var resource = reader.GetManifestResource(handle);
                return resource.Implementation.IsNil && reader.GetString(resource.Name) == name;
            }), "Android embeds " + name);
        }
        Checks.Check(!FindType(reader, mod, "WorldConfigProfileStore").IsNil, "Android artifact links WorldConfigProfileStore");

        foreach (var (type, method) in new[]
        {
            ("PoolManager", "Init"),
            ("CampaignSaveData", "ApplyToScene"),
            ("Level", "GenerateInternal"),
            ("Managers", "OnLevelLoaded"),
            ("Managers", "PrepareUnload")
        })
        {
            var owner = FindType(reader, mod, $"WorldConfigProfiles_{type}_{method}_Patch");
            bool exactTarget = !owner.IsNil && reader.GetTypeDefinition(owner).GetCustomAttributes().Any(handle =>
            {
                var attribute = reader.GetCustomAttribute(handle);
                if (AttributeTypeName(reader, attribute.Constructor) != "HarmonyLib.HarmonyPatch") return false;
                var blob = reader.GetBlobReader(attribute.Value);
                return blob.ReadUInt16() == 1
                    && blob.ReadSerializedString()?.StartsWith("Il2Cpp." + type + ",", StringComparison.Ordinal) == true
                    && blob.ReadSerializedString() == method;
            });
            Checks.Check(exactTarget, $"Android WorldConfigProfiles owner targets {type}.{method}");
        }

        foreach (var (entryPoint, profileMethod) in new[]
        {
            ("OnInitializeMelon", "Initialize"),
            ("OnUpdate", "Tick"),
            ("OnDeinitializeMelon", "OnDeinitialize")
        })
            Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                    entryPoint, profileMethod, profilesType),
                $"Probe.{entryPoint} calls WorldConfigProfiles.{profileMethod}");

        var panel = FindType(reader, "OhMyMods.AndroidProbe", "MobileModPanel");
        Checks.Check(!panel.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(panel),
                "DrawRoot", "get_PanelSubtitleText", profilesType),
            "MobileModPanel.DrawRoot reads WorldConfigProfiles.PanelSubtitleText");
        foreach (var (menu, restriction) in new[]
        {
            ("MobileEconomyMenu", "Greece"),
            ("MobileEconomyMenu", "Egypt"),
            ("MobileWorldMenu", hasLurkerHooks ? "EgyptOrGreece" : "Greece"),
            ("MobilePlayerMenu", "Greece"),
            ("MobilePlayerMenu", "Egypt"),
            ("MobilePlayerMenu", "EgyptOrGreece")
        })
        {
            var menuType = FindType(reader, "OhMyMods.AndroidProbe", menu);
            string getter = "get_Is" + restriction + "OnlyBlocked";
            Checks.Check(!menuType.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(menuType),
                "Draw", getter, profilesType), menu + ".Draw reads " + getter);
        }
        Checks.Check(!profiles.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(profiles),
                "Initialize", "get_ConfigPath", mod + ".ModDataPaths"),
            "WorldConfigProfiles.Initialize uses ModDataPaths.ConfigPath");
        Checks.Check(!profiles.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(profiles),
                "Apply", "NotifyProfileApplied", mod + ".ModConfig"),
            "WorldConfigProfiles.Apply notifies Android settings callbacks");
        Checks.Check(ClearsLegacyMoney(pe, reader, profiles, "Apply"),
            "WorldConfigProfiles.Apply writes false to the native Wallet.InfiniteMoney flag");
        Checks.Check(!profiles.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(profiles),
                "Tick", "set_InfiniteMoney", mod + ".WorldConfigSnapshot"),
            "WorldConfigProfiles.Tick normalizes legacy InfiniteMoney before caching _lastWorldSnapshot");
    }

    private static bool ClearsLegacyMoney(PEReader pe, MetadataReader reader, TypeDefinitionHandle owner, string methodName)
    {
        if (owner.IsNil) return false;
        foreach (var handle in reader.GetTypeDefinition(owner).GetMethods())
        {
            var method = reader.GetMethodDefinition(handle);
            if (reader.GetString(method.Name) != methodName || method.RelativeVirtualAddress == 0) continue;
            var il = IlInstructionReader.Read(pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes(), methodName);
            int writes = 0;
            for (int i = 1; i < il.Count; i++)
            {
                if (il[i].OpCode != OpCodes.Call) continue;
                var target = MetadataTokens.EntityHandle(il[i].OperandToken);
                if (target.Kind != HandleKind.MemberReference) continue;
                var setter = reader.GetMemberReference((MemberReferenceHandle)target);
                if (reader.GetString(setter.Name) != "set_InfiniteMoney" || TypeName(reader, setter.Parent) != "Il2Cpp.Wallet") continue;
                if (il[i - 1].OpCode != OpCodes.Ldc_I4_0) return false;
                writes++;
            }
            return writes == 1;
        }
        return false;
    }

    private static IEnumerable<(string Type, string Method)> ReadPatchTargets(MetadataReader reader, CustomAttributeHandleCollection attributes)
    {
        foreach (var handle in attributes)
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (AttributeTypeName(reader, attribute.Constructor) != "HarmonyLib.HarmonyPatch") continue;
            var blob = reader.GetBlobReader(attribute.Value);
            if (blob.ReadUInt16() != 1) throw new BadImageFormatException("Invalid HarmonyPatch attribute prolog");
            yield return (blob.ReadSerializedString().Split(',')[0], blob.ReadSerializedString());
        }
    }

    private static void CheckMapLandUnlock245Artifact(PEReader pe, MetadataReader reader, TypeDefinition owner)
    {
        Checks.Check(ReadPatchTargets(reader, owner.GetCustomAttributes())
                .SequenceEqual(new[] { ("Il2Cpp.UIMainMapLand", "IsUnlockedCheck") }),
            "2.4.5 map land unlock patch targets Il2Cpp.UIMainMapLand.IsUnlockedCheck");
        var prefix = owner.GetMethods().FirstOrDefault(handle =>
        {
            var method = reader.GetMethodDefinition(handle);
            return reader.GetString(method.Name) == "Prefix" && method.RelativeVirtualAddress != 0
                && method.GetCustomAttributes().Any(attribute =>
                    AttributeTypeName(reader, reader.GetCustomAttribute(attribute).Constructor) == "HarmonyLib.HarmonyPrefix");
        });
        Checks.Check(!prefix.IsNil, "2.4.5 map land unlock patch has a Harmony prefix");
        if (prefix.IsNil) return;

        var config = FindType(reader, "KingdomEnhancedMod", "ModConfig");
        var enabled = config.IsNil ? default : reader.GetTypeDefinition(config).GetFields().FirstOrDefault(handle =>
            reader.GetString(reader.GetFieldDefinition(handle).Name) == nameof(Config.Enabled));
        var instructions = IlInstructionReader.Read(pe.GetMethodBody(reader.GetMethodDefinition(prefix).RelativeVirtualAddress).GetILBytes(),
            "UIMainMapLand_IsUnlockedCheck_245_Patch::Prefix");
        Checks.Check(!enabled.IsNil && !instructions.Any(i =>
                (i.OpCode.OperandType == OperandType.InlineField || i.OpCode.OperandType == OperandType.InlineTok)
                && i.OperandToken == MetadataTokens.GetToken(enabled)),
            "2.4.5 map land unlock prefix does not reference ModConfig.Enabled");
    }

    private static void CheckPurseCounterArtifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probe)
    {
        const string mod = "KingdomEnhancedMod";
        const string pursePatch = "PatchEconomy_PurseCounter";
        var owner = FindType(reader, mod, pursePatch);
        var expected = new[]
        {
            ("Il2Cpp.CurrencyBag", "Awake"), ("Il2Cpp.CurrencyBag", "SetPlayer"), ("Il2Cpp.CurrencyBag", "RecalcPosition"),
            ("Il2Cpp.CurrencyBag", "StartShow"), ("Il2Cpp.CurrencyBag", "ShowCurrency"), ("Il2Cpp.CurrencyBag", "AddCurrency"),
            ("Il2Cpp.CurrencyBag", "RemoveCurrency"), ("Il2Cpp.CurrencyBag", "OnDestroy"),
            ("Il2Cpp.CurrencyBagHandler", "SetCurrencyBag"), ("Il2Cpp.Wallet", "SetCurrencyBag"),
            ("Il2Cpp.Wallet", "SetCurrency"), ("Il2Cpp.Wallet", "FastSetCurrency"), ("Il2Cpp.Wallet", "Reset"),
            ("Il2Cpp.Wallet", "DeserializeFromData"), ("Il2Cpp.Wallet", "OnLevelLoadedHandler"),
            ("Il2Cpp.Kingdom", "OnDisable"), ("Il2Cpp.Managers", "PrepareUnload")
        };
        var targets = owner.IsNil ? Array.Empty<(string Type, string Method)>()
            : reader.GetTypeDefinition(owner).GetMethods().SelectMany(handle =>
                ReadPatchTargets(reader, reader.GetMethodDefinition(handle).GetCustomAttributes())).ToArray();
        Checks.Check(targets.Length == expected.Length && targets.ToHashSet().SetEquals(expected),
            "purse counter declares exactly the 17 Android Harmony targets");
        Checks.Check(!FindType(reader, mod, "PurseCounterPolicy").IsNil
            && FindType(reader, mod, "PatchEconomy_BottomlessPurse").IsNil
            && FindType(reader, mod, "BottomlessPursePolicy").IsNil,
            "Android artifact includes the purse counter policy and excludes the bottomless purse patch and policy");
        Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                "OnLateUpdate", "TickLate", mod + "." + pursePatch),
            "Probe.OnLateUpdate drives the purse counter");
        Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                "OnDeinitializeMelon", "Destroy", mod + "." + pursePatch),
            "Probe.OnDeinitializeMelon destroys the purse counter");
        Checks.Check(ClearsLegacyMoney(pe, reader, probe, "OnInitializeMelon"),
            "Probe.OnInitializeMelon writes false to the native Wallet.InfiniteMoney flag");
        Checks.Check(!owner.IsNil && !BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(owner))
                .Contains("UnityEngine.Canvas::set_pixelPerfect"),
            "purse counter avoids the stripped Canvas.set_pixelPerfect ICall on Android");
    }

    private static void CheckReseedAndHermitCabinArtifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probe,
        bool hasLurkerHooks, bool isAndroid245)
    {
        const string mod = "KingdomEnhancedMod";
        var reseed = FindType(reader, mod, "PatchWorld_BarrenGrassReseed");
        var greece = FindType(reader, mod, "PatchRoles_GreeceFireHermitCabin");
        var quota = FindType(reader, mod, "PatchWorld_GreeceHermitQuota");
        var quotaPolicy = FindType(reader, mod, "GreeceHermitQuotaPolicy");
        var norse = FindType(reader, mod, "NorseBerserkerHermitRuntime");
        Checks.Check(!reseed.IsNil && !FindType(reader, mod, "BarrenGrassReseedPolicy").IsNil,
            "Android artifact links the barren grass patch and policy");
        Checks.Check(!greece.IsNil && !FindType(reader, mod, "GreeceFireHermitCabinPolicy").IsNil,
            "Android artifact links the Greek fire hermit cabin patch and policy");
        Checks.Check(!quota.IsNil && !quotaPolicy.IsNil, "Android artifact links the Greek hermit quota patch and policy");
        var layoutGenerate = FindNestedType(reader, quota, "LevelLayoutGeneratePatch");
        Checks.Check(!layoutGenerate.IsNil
            && HasClassHarmonyPatchTarget(reader, reader.GetTypeDefinition(layoutGenerate), "Il2Cpp.LevelLayout,", "Generate"),
            "Greek quota patch targets Il2Cpp.LevelLayout.Generate");
        Checks.Check(FindNestedType(reader, quota, "GetPerCampaignSharedBlocksPatch").IsNil
            && FindNestedType(reader, quota, "GetPerIslandSharedBlocksPatch").IsNil
            && FindNestedType(reader, quota, "LevelLayoutCtorPatch").IsNil,
            "Android artifact excludes the former Greek quota getter and constructor patch owners");

        var targets = reseed.IsNil ? Array.Empty<(string Type, string Method)>()
            : reader.GetTypeDefinition(reseed).GetMethods().SelectMany(handle =>
                ReadPatchTargets(reader, reader.GetMethodDefinition(handle).GetCustomAttributes())).ToArray();
        Checks.Check(targets.Length == 4 && targets.ToHashSet().SetEquals(new[]
            {
                ("Il2Cpp.World", "OnLevelLoaded"), ("Il2Cpp.Forest", "UpdateRegion"),
                ("Il2Cpp.Kingdom", "OnDisable"), ("Il2Cpp.Managers", "PrepareUnload")
            }) && !HasClassHarmonyPatchTarget(reader, reader.GetTypeDefinition(reseed), "Il2Cpp.World,", "Update"),
            "barren grass declares four Android Harmony targets and leaves World.Update unpatched");

        CheckCall(probe, "OnUpdate", reseed, "Tick");
        CheckCall(probe, "OnDeinitializeMelon", reseed, "ResetForDeinitialize");
        CheckCall(reseed, "Tick", reseed, "WorldUpdated");
        CheckCall(reseed, "ResetForDeinitialize", reseed, "ResetState");
        CheckCall(probe, "OnDeinitializeMelon", greece, "ClearForDeinitialize");
        CheckCall(probe, "OnDeinitializeMelon", norse, "ClearMapIcons");

        var apply = FindNestedType(reader, greece, "ApplyToScenePatch");
        Checks.Check(!apply.IsNil && reader.GetTypeDefinition(apply).GetMethods().Any(handle =>
        {
            var method = reader.GetMethodDefinition(handle);
            return reader.GetString(method.Name) == "Prepare" && method.GetCustomAttributes().Any(attribute =>
                AttributeTypeName(reader, reader.GetCustomAttribute(attribute).Constructor) == "HarmonyLib.HarmonyPrepare");
        }), "Greek fire hermit ApplyToScene patch wires map icons during Harmony registration");
        CheckCall(apply, "Prepare", greece, "WireMapIcons");
        CheckCall(greece, "WireMapIcons", norse, "WireMapIcons");
        CheckCall(greece, "ClearForDeinitialize", greece, "RetireCabins");
        CheckCall(greece, "CollectLand11HermitTypeIds", greece, "ComputeFallback");
        CheckCall(greece, "ComputeFallback", quotaPolicy, "ComputeLand11FallbackHermits");

        var map = FindType(reader, mod, "MapMountIcons");
        var mapAwake = FindType(reader, mod, "MapMountIcons_LandAwake_Patch");
        Checks.Check(!mapAwake.IsNil && HasClassHarmonyPatchTarget(reader, reader.GetTypeDefinition(mapAwake), "UILand", "Awake"),
            "map cache filter targets native UILand.Awake");
        CheckCall(mapAwake, "Postfix", map, "OnLandAwake");
        Checks.Check(!norse.IsNil && !BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(norse))
            .Contains("UnityEngine.Transform::InverseTransformVector"),
            "Norse cabin bounds avoid the stripped Transform.InverseTransformVector ICall");
        foreach (var (owner, cleanup, property, handler) in new[]
        {
            (greece, "ClearForDeinitialize", "CollectLand11HermitTypeIds", "CollectLand11HermitTypeIds"),
            (norse, "ClearMapIcons", "CanShowLand13BerserkerHermitIcon", "IsGreeceMapIconAllowed"),
            (norse, "ClearMapIcons", "ResolveLand13BerserkerHermitIcon", "ResolveNorseBerserkerMapIcon"),
            (norse, "ClearMapIcons", "RepaintLand13BerserkerHermitIcon", "RepaintNorseBerserkerMapIcon")
        })
        {
            string setter = "set_" + property;
            var handlerHandle = FindMethod(owner, handler);
            Checks.Check(!handlerHandle.IsNil && !map.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(owner),
                    "WireMapIcons", setter, mod + ".MapMountIcons") && ReadBody(owner, "WireMapIcons").Any(i =>
                    i.OpCode == OpCodes.Ldftn && i.OperandToken == MetadataTokens.GetToken(handlerHandle)),
                "WireMapIcons binds MapMountIcons." + property + " to " + handler);
            var instructions = ReadBody(owner, cleanup);
            var setterHandle = FindMethod(map, setter);
            Checks.Check(!setterHandle.IsNil && instructions.Zip(instructions.Skip(1)).Any(pair =>
                pair.First.OpCode == OpCodes.Ldnull && IlInstructionReader.IsCallOrCallvirt(pair.Second)
                && pair.Second.OperandToken == MetadataTokens.GetToken(setterHandle)),
                cleanup + " clears MapMountIcons." + property);
        }

        string loadedMessage = ReadBody(probe, "OnInitializeMelon").Where(i => i.OpCode == OpCodes.Ldstr)
            .Select(i => reader.GetUserString(MetadataTokens.UserStringHandle(i.OperandToken & 0x00FFFFFF)))
            .FirstOrDefault(value => value.StartsWith("OHMYMODS_ANDROID_PROBE_LOADED ", StringComparison.Ordinal));
        var features = loadedMessage?.Split(" gameplay_features=", 2).ElementAtOrDefault(1)?.Split(',');
        foreach (string feature in new[] { "barren_grass_reseed", "greece_fire_hermit_cabin", "greece_hermit_quota", "dusk_safe_autosave" })
            Checks.Check(features?.Contains(feature, StringComparer.Ordinal) == true, "OHMYMODS_ANDROID_PROBE_LOADED includes " + feature);
        foreach (string feature in new[] { "egypt_demolisher_hermit", "egypt_mount_islands" })
            Checks.Check(features != null && features.Contains(feature, StringComparer.Ordinal) == hasLurkerHooks,
                "OHMYMODS_ANDROID_PROBE_LOADED reports " + feature + " on Android 2.4.5+");
        Checks.Check(features != null && features.Contains("map_land_unlock_245", StringComparer.Ordinal) == isAndroid245,
            "OHMYMODS_ANDROID_PROBE_LOADED reports map_land_unlock_245 only on Android 2.4.5");

        void CheckCall(TypeDefinitionHandle owner, string method, TypeDefinitionHandle target, string callee)
        {
            string targetType = target.IsNil ? "<missing>" : TypeName(reader, target);
            Checks.Check(!owner.IsNil && !target.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(owner),
                method, callee, targetType), method + " calls " + targetType + "." + callee);
        }

        MethodDefinitionHandle FindMethod(TypeDefinitionHandle owner, string name)
            => owner.IsNil ? default : reader.GetTypeDefinition(owner).GetMethods().FirstOrDefault(handle =>
                reader.GetString(reader.GetMethodDefinition(handle).Name) == name);

        IReadOnlyList<IlInstruction> ReadBody(TypeDefinitionHandle owner, string name)
        {
            var method = FindMethod(owner, name);
            if (method.IsNil) return Array.Empty<IlInstruction>();
            return IlInstructionReader.Read(pe.GetMethodBody(reader.GetMethodDefinition(method).RelativeVirtualAddress)
                .GetILBytes(), name);
        }
    }

    private static void CheckCrossWorldArtefactsArtifact(PEReader pe, MetadataReader reader,
        TypeDefinitionHandle probe, TypeDefinitionHandle probeTicker, bool egypt)
    {
        const string mod = "KingdomEnhancedMod";
        const string runtimeName = "CrossWorldArtefactsRuntime";
        var runtime = FindType(reader, mod, runtimeName);
        Checks.Check(!runtime.IsNil, "both Android versions link the cross-world artefact runtime");
        if (runtime.IsNil) return;

        foreach (var (owner, type, method) in new[]
        {
            ("PoolPatch", "PoolManager", "InitPools"),
            ("PoolActivationPatch", "World", "OnLevelLoaded"),
            ("AssetsPatch", "BiomeSpecificAssets", "InitializeAssets"),
            ("CastAnimationPatch", "ItemOfPower", "OnEnable"),
            ("CitizenBuffPatch", "Buffable", "ActivateBuff"),
            ("ShrineVisualPatch", "ChangeItemOfPowerShop", "UpdateShrineVisuals"),
            ("ShrinePaymentPatch", "Payable", "TransactionComplete")
        })
        {
            var nested = FindNestedType(reader, runtime, owner);
            Checks.Check(!nested.IsNil && ReadPatchTargets(reader, reader.GetTypeDefinition(nested).GetCustomAttributes())
                    .SequenceEqual(new[] { ("Il2Cpp." + type, method) }), owner + " targets native " + type + "." + method);
        }
        foreach (var (owner, type, methods) in new[]
        {
            ("ShopPlannerPatch", "ShopPlanner", new[] { "AddShop", "RemoveShop" }),
            ("ShrinePaymentRpcPatch", "Payable", new[] { "SendInteractingPlayer", "SendTransactionStarted" })
        })
        {
            var nested = FindNestedType(reader, runtime, owner);
            var iterator = nested.IsNil ? default : reader.GetTypeDefinition(nested).GetNestedTypes()
                .FirstOrDefault(handle => reader.GetString(reader.GetTypeDefinition(handle).Name).StartsWith("<TargetMethods>", StringComparison.Ordinal));
            var moveNext = iterator.IsNil ? default : reader.GetTypeDefinition(iterator).GetMethods()
                .FirstOrDefault(handle => reader.GetString(reader.GetMethodDefinition(handle).Name) == "MoveNext");
            IReadOnlyList<IlInstruction> instructions = moveNext.IsNil ? Array.Empty<IlInstruction>()
                : IlInstructionReader.Read(pe.GetMethodBody(reader.GetMethodDefinition(moveNext).RelativeVirtualAddress)
                    .GetILBytes(), "MoveNext");
            Checks.Check(instructions.Where(i => i.OpCode == OpCodes.Ldstr)
                    .Select(i => reader.GetUserString(MetadataTokens.UserStringHandle(i.OperandToken & 0x00FFFFFF)))
                    .SequenceEqual(methods)
                && instructions.Any(i => i.OpCode == OpCodes.Ldtoken
                    && TypeName(reader, MetadataTokens.EntityHandle(i.OperandToken)) == "Il2Cpp." + type),
                owner + " declares the expected native targets");
        }
        foreach (var (type, method, callee) in new[]
        {
            (probe, "OnUpdate", "Tick"),
            (probe, "OnDeinitializeMelon", "Clear"),
            (probeTicker, "OnDestroy", "Clear")
        })
            Checks.Check(!type.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(type),
                method, callee, mod + "." + runtimeName), method + " calls cross-world artefact " + callee);

        foreach (var (type, method, callee) in new[]
        {
            (probe, "InputHelper_GetTouches_Postfix", "FilterTouches"),
            (probe, "TouchPlayerHandler_InputUpdate_Prefix", "FilterTouches"),
            (probeTicker, "OnGUI", "Draw"),
            (probe, "OnDeinitializeMelon", "Reset"),
            (probeTicker, "OnDestroy", "Reset")
        })
            Checks.Check(!type.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(type),
                method, callee, "OhMyMods.AndroidProbe.MobileArtefactOrbitHud"),
                method + " calls artefact orbit HUD " + callee);

        var orbitHud = FindType(reader, "OhMyMods.AndroidProbe", "MobileArtefactOrbitHud");
        Checks.Check(!orbitHud.IsNil
            && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(orbitHud), "Draw", "DrawTexture", mod + ".ImGuiCompat")
            && !BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(orbitHud)).Contains("UnityEngine.GUIContent::set_image"),
            "artefact orbit HUD scales its button background through ImGuiCompat.DrawTexture");

        var banner = FindType(reader, mod, "PatchWorld_EgyptBannerBoost");
        var formationItem = banner.IsNil ? default : FindNestedType(reader, banner, "FormationItemTypePatch");
        var formationIcons = banner.IsNil ? default : FindNestedType(reader, banner, "RenderFormationIconsPatch");
        Checks.Check(egypt ? !formationItem.IsNil && ReadPatchTargets(reader, reader.GetTypeDefinition(formationItem).GetCustomAttributes())
                .SequenceEqual(new[] { ("Il2Cpp.Formation", "GetItemType") })
                && !formationIcons.IsNil && ReadPatchTargets(reader, reader.GetTypeDefinition(formationIcons).GetCustomAttributes())
                    .SequenceEqual(new[] { ("Il2Cpp.FlagUnitFormationShower", "RenderFormationIcons") })
            : formationItem.IsNil && formationIcons.IsNil, "Egypt banner mapping uses only safe scalar and void targets");
    }

    private static void CheckEgyptPortArtifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probe,
        bool hasLurkerHooks)
    {
        const string mod = "KingdomEnhancedMod";
        const string patch = "PatchRoles_EgyptDemolisherHermit";
        var demolisher = FindType(reader, mod, patch);
        Checks.Check(!demolisher.IsNil == hasLurkerHooks, "Egypt demolisher patch is linked on Android 2.4.5+");
        Checks.Check(!FindType(reader, mod, "EgyptDemolisherHermitPolicy").IsNil,
            "Android links the Egypt demolisher policy");
        Checks.Check((!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                "OnDeinitializeMelon", "ClearForDeinitialize", mod + "." + patch)) == hasLurkerHooks,
            "deinitialize calls for Egypt demolisher cleanup on Android 2.4.5+");

        if (!demolisher.IsNil)
        {
            Checks.Check(reader.GetTypeDefinition(demolisher).GetNestedTypes().Count(handle =>
                reader.GetTypeDefinition(handle).GetCustomAttributes().Any(attribute =>
                    AttributeTypeName(reader, reader.GetCustomAttribute(attribute).Constructor) == "HarmonyLib.HarmonyPatch")) == 9,
                "Egypt demolisher declares exactly nine patch owners");
            foreach (var (owner, type, method) in new[]
            {
                ("ValidateDemolitionPatch", "Payable", "IsDemolishionValid"),
                ("ResetWallPatch", "Wall", "DestroyWall"),
                ("HolderInitPatch", "Holder", "Init"),
                ("PoolInitPatch", "PoolManager", "InitPools"),
                ("ApplyToScenePatch", "CampaignSaveData", "ApplyToScene"),
                ("PrefsPreparePatch", "PrefsSaveData", "PrepareBeforeSave"),
                ("CabinCanPayPatch", "Cabin", "get_canPay"),
                ("CabinPayPatch", "Cabin", "Pay")
            })
            {
                var nested = FindNestedType(reader, demolisher, owner);
                Checks.Check(!nested.IsNil && ReadPatchTargets(reader, reader.GetTypeDefinition(nested).GetCustomAttributes())
                        .SequenceEqual(new[] { ("Il2Cpp." + type, method) }),
                    owner + " targets Il2Cpp." + type + "." + method);
            }

            var cabinLifecycle = FindNestedType(reader, demolisher, "CabinLifecyclePatch");
            var targetIterator = cabinLifecycle.IsNil ? default : reader.GetTypeDefinition(cabinLifecycle)
                .GetNestedTypes().FirstOrDefault(handle => reader.GetString(reader.GetTypeDefinition(handle).Name)
                    .StartsWith("<TargetMethods>", StringComparison.Ordinal));
            var targets = ReadBody(targetIterator, "MoveNext");
            Checks.Check(!targetIterator.IsNil && BodyCallsTarget(pe, reader, reader.GetTypeDefinition(targetIterator),
                    "MoveNext", "HarmonyLib.AccessTools", "DeclaredMethod")
                && targets.Where(i => i.OpCode == OpCodes.Ldstr)
                    .Select(i => reader.GetUserString(MetadataTokens.UserStringHandle(i.OperandToken & 0x00FFFFFF)))
                    .SequenceEqual(new[] { "OnEnable", "OnDisable" })
                && targets.Count(i => i.OpCode == OpCodes.Ldtoken
                    && TypeName(reader, MetadataTokens.EntityHandle(i.OperandToken)) == "Il2Cpp.Cabin") == 2,
                "CabinLifecyclePatch targets Il2Cpp.Cabin.OnEnable and OnDisable");
            var pool = FindNestedType(reader, demolisher, "PoolInitPatch");
            Checks.Check(!pool.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(pool), "Postfix",
                    "CanRegisterCustomPools", mod + ".AndroidProfessionPoolLifecycle"),
                "Egypt demolisher registers pools through the Android pool lifecycle gate");
        }

        var splitPolicy = FindType(reader, mod, "MountIslandSplitPolicy");
        var splitBody = ReadBody(splitPolicy, "IsSupportedExtensionBiome");
        Checks.Check(splitBody.Any(i => i.OpCode == OpCodes.Ldc_I4_5)
            && splitBody.Any(i => i.OpCode == OpCodes.Ldc_I4_6) == hasLurkerHooks,
            "MountIslandSplitPolicy enables Egypt on Android 2.4.5+");

        var presets = FindType(reader, mod, "WorldConfigPresets");
        var snapshot = FindType(reader, mod, "WorldConfigSnapshot");
        var mountSetter = snapshot.IsNil ? default : reader.GetTypeDefinition(snapshot).GetMethods()
            .FirstOrDefault(handle => reader.GetString(reader.GetMethodDefinition(handle).Name) == "set_CrossWorldMountsEnabled");
        int mountSetterToken = MetadataTokens.GetToken(mountSetter);
        bool WritesMountSetting(IlInstruction instruction) => IlInstructionReader.IsCallOrCallvirt(instruction)
            && instruction.OperandToken == mountSetterToken;
        var defaults = ReadBody(presets, "CreateDefaultForBiome");
        Checks.Check(!mountSetter.IsNil && defaults.Zip(defaults.Skip(1))
                .Count(pair => pair.First.OpCode == OpCodes.Ldc_I4_1 && WritesMountSetting(pair.Second))
                == (hasLurkerHooks ? 2 : 1),
            "WorldConfigPresets enables cross-world mounts by default for Egypt on Android 2.4.5+");
        var sanitize = ReadBody(presets, "SanitizeForBiome");
        Checks.Check(sanitize.Any(WritesMountSetting)
            && sanitize.TakeWhile(i => !WritesMountSetting(i)).Any(i => i.OpCode == OpCodes.Ldc_I4_6) == hasLurkerHooks,
            "WorldConfigPresets preserves the Egypt cross-world mounts setting on Android 2.4.5+");

        IReadOnlyList<IlInstruction> ReadBody(TypeDefinitionHandle owner, string methodName)
        {
            if (owner.IsNil) return Array.Empty<IlInstruction>();
            var method = reader.GetTypeDefinition(owner).GetMethods().FirstOrDefault(handle =>
                reader.GetString(reader.GetMethodDefinition(handle).Name) == methodName);
            return method.IsNil ? Array.Empty<IlInstruction>() : IlInstructionReader.Read(
                pe.GetMethodBody(reader.GetMethodDefinition(method).RelativeVirtualAddress).GetILBytes(), methodName);
        }
    }

    private static void CheckDuskSafeAutosaveArtifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probe)
    {
        const string mod = "KingdomEnhancedMod";
        const string patch = "PatchWorld_DuskSafeAutosave";
        var owner = FindType(reader, mod, patch);
        Checks.Check(!owner.IsNil && !FindType(reader, mod, "DuskSafeAutosavePolicy").IsNil,
            "Android artifact links the dusk-safe autosave patch and policy");
        Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
            "OnDeinitializeMelon", "ResetForDeinitialize", mod + "." + patch),
            "Probe.OnDeinitializeMelon resets dusk-safe autosave state");
        if (owner.IsNil) return;

        var definition = reader.GetTypeDefinition(owner);
        var targets = definition.GetMethods().SelectMany(handle =>
            ReadPatchTargets(reader, reader.GetMethodDefinition(handle).GetCustomAttributes())).ToArray();
        Checks.Check(targets.Length == 9 && targets.ToHashSet().SetEquals(new[]
        {
            ("Il2Cpp.Kingdom", "OnLevelLoaded"), ("Il2Cpp.Kingdom", "CheckBecomeSafe"),
            ("Il2Cpp.Kingdom", "BecomeUnsafe"), ("Il2Cpp.Game+__Run_d__124", "MoveNext"),
            ("Il2Cpp.Kingdom", "OnDisable"), ("Il2Cpp.Managers", "PrepareUnload")
        }), "dusk-safe autosave binds nine Harmony handlers across six unique Android targets, excluding Game.CanSave");
        const string wait = "Il2CppCoatsink.Common.Wait";
        Checks.Check(BodyCallsTarget(pe, reader, definition, "ShouldAllowCanSave", wait, "get_client")
            && BodyCallsTarget(pe, reader, definition, "ShouldAllowCanSave", wait, "get_met"),
            "dusk-safe autosave ShouldAllowCanSave reads the Android Wait client and trigger state");
    }

    private static void CheckWorkerSpeedAndCatapultArtifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probe)
    {
        const string mod = "KingdomEnhancedMod";
        const string workerPatch = "PatchRoles_WorkerSpeedCombat";
        var worker = FindType(reader, mod, workerPatch);
        var expectedWorkerTargets = new[]
        {
            ("Il2Cpp.Worker", "OnEnable"), ("Il2Cpp.Worker", "TryRecruit"), ("Il2Cpp.Worker", "OnLeaveFormation"),
            ("Il2Cpp.Worker", "OnDisable"), ("Il2Cpp.Worker", "OnDestroy"), ("Il2Cpp.Worker", "HandleAuthorityChange"),
            ("Il2Cpp.Worker", "ShouldFlee"), ("Il2Cpp.Peasant", "OnEnable"), ("Il2Cpp.Peasant", "OnDisable"),
            ("Il2Cpp.Peasant", "OnDestroy"), ("Il2Cpp.Peasant", "HandleAuthorityChange"),
            ("Il2Cpp.WarriorPeasant", "OnEnable"), ("Il2Cpp.WarriorPeasant", "OnDisable"), ("Il2Cpp.Kingdom", "OnDisable")
        };
        var workerTargets = worker.IsNil ? Array.Empty<(string Type, string Method)>()
            : reader.GetTypeDefinition(worker).GetMethods()
                .SelectMany(handle => ReadPatchTargets(reader, reader.GetMethodDefinition(handle).GetCustomAttributes())).ToArray();
        Checks.Check(workerTargets.Length == 14 && workerTargets.ToHashSet().SetEquals(expectedWorkerTargets),
            "worker speed and combat declares exactly the 14 Android Harmony targets");
        Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                "OnLateUpdate", "TickLate", mod + "." + workerPatch),
            "Probe.OnLateUpdate drives worker combat TickLate");

        var catapult = FindType(reader, mod, "PatchWorld_CatapultBarrelRelocate");
        foreach (string method in new[] { "Awake", "Start", "DeserializeFromData", "TryRecruit",
            "OnEnable", "OnDisable", "SetState", "RecvStateUpdate", "RecvOilNum" })
        {
            var owner = FindNestedType(reader, catapult, method);
            Checks.Check(!owner.IsNil && ReadPatchTargets(reader, reader.GetTypeDefinition(owner).GetCustomAttributes())
                    .SequenceEqual(new[] { ("Il2Cpp.Catapult", method) }),
                "catapult relocation owner " + method + " targets the exact Android Catapult method");
        }
    }

    private static void CheckRoleScaleArtifact(PEReader pe, MetadataReader reader, TypeDefinitionHandle probe,
        bool hasEgyptRoles)
    {
        const string mod = "KingdomEnhancedMod";
        const string android = "OhMyMods.AndroidProbe";
        var runtime = FindType(reader, mod, "RoleScaleRuntime");
        var hooks = FindType(reader, mod, "RoleScaleHooks");
        var menu = FindType(reader, android, "MobileRoleScaleMenu");
        var panel = FindType(reader, android, "MobileModPanel");
        Checks.Check(!runtime.IsNil && !hooks.IsNil && !menu.IsNil, "Android artifact links the role scale runtime, hooks and menu");
        Checks.Check(FindType(reader, mod, "RolePortraitCache").IsNil && FindType(reader, mod, "RoleScalePanel").IsNil
            && reader.TypeReferences.All(handle => TypeName(reader, handle) != mod + ".RolePortraitCache"),
            "Android artifact excludes role portraits and the desktop role scale panel");

        foreach (var (lifecycleMethod, runtimeMethod) in new[]
        {
            ("OnInitializeMelon", "Initialize"), ("OnUpdate", "Tick"), ("OnDeinitializeMelon", "OnDeinitialize")
        })
            Checks.Check(!probe.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                    lifecycleMethod, runtimeMethod, mod + ".RoleScaleRuntime"),
                "Probe." + lifecycleMethod + " calls RoleScaleRuntime." + runtimeMethod);

        var mailbox = FindType(reader, mod, "FarmMailboxRuntime");
        if (!runtime.IsNil && !mailbox.IsNil)
        {
            var provider = reader.GetTypeDefinition(mailbox).GetFields().SingleOrDefault(handle =>
                reader.GetString(reader.GetFieldDefinition(handle).Name) == "ScaleMultiplierProvider");
            var initialize = reader.GetTypeDefinition(runtime).GetMethods().Single(handle =>
                reader.GetString(reader.GetMethodDefinition(handle).Name) == "InitializeStore");
            int address = reader.GetMethodDefinition(initialize).RelativeVirtualAddress;
            var instructions = IlInstructionReader.Read(pe.GetMethodBody(address).GetILBytes(), "RoleScaleRuntime::InitializeStore");
            Checks.Check(!provider.IsNil && instructions.Any(i => i.OpCode == OpCodes.Stsfld
                    && i.OperandToken == MetadataTokens.GetToken(provider)),
                "RoleScaleRuntime.InitializeStore assigns FarmMailboxRuntime.ScaleMultiplierProvider");
        }
        else Checks.Check(false, "artifact contains the runtime and mailbox to verify provider wiring");

        if (!menu.IsNil)
        {
            var definition = reader.GetTypeDefinition(menu);
            var members = BodyReferencedMembers(pe, reader, definition);
            foreach (var nested in definition.GetNestedTypes())
                members.UnionWith(BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(nested)));
            Checks.Check(!members.Contains("UnityEngine.GUI::Button"), "MobileRoleScaleMenu uses no GUI.Button");
            Checks.Check(!members.Any(member => member.StartsWith(mod + ".RolePortraitCache::", StringComparison.Ordinal)),
                "MobileRoleScaleMenu uses no role portrait cache");
            Checks.Check(!panel.IsNil && BodyCallsMethod(pe, reader, definition, "Draw", "ScaleRow", android + ".MobileModPanel")
                && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(panel), "DrawPage", "Draw", android + ".MobileRoleScaleMenu"),
                "MobileModPanel routes to MobileRoleScaleMenu and supplies the shared touch row");
        }

        var assistants = FindType(reader, mod, "PatchEconomy_BankAssistants");
        if (!runtime.IsNil && !assistants.IsNil)
        {
            var callback = reader.GetTypeDefinition(assistants).GetFields().SingleOrDefault(handle =>
                reader.GetString(reader.GetFieldDefinition(handle).Name) == "AssistantScaleApplied");
            var initialize = reader.GetTypeDefinition(runtime).GetMethods().Single(handle =>
                reader.GetString(reader.GetMethodDefinition(handle).Name) == "InitializeStore");
            int address = reader.GetMethodDefinition(initialize).RelativeVirtualAddress;
            var instructions = IlInstructionReader.Read(pe.GetMethodBody(address).GetILBytes(), "RoleScaleRuntime::InitializeStore");
            Checks.Check(!callback.IsNil && instructions.Any(i => i.OpCode == OpCodes.Stsfld
                    && i.OperandToken == MetadataTokens.GetToken(callback)),
                "RoleScaleRuntime.InitializeStore assigns PatchEconomy_BankAssistants.AssistantScaleApplied");
        }
        else Checks.Check(false, "artifact contains PatchEconomy_BankAssistants to verify assistant callback wiring");

        var farmCats = FindType(reader, mod, "PatchWorld_FarmCats");
        Checks.Check(!farmCats.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(farmCats),
                "FinishBirth", "Track", mod + ".RoleScaleRuntime"),
            "farm cats are tracked after their final breed markers and baseline are written");

        if (hooks.IsNil) return;
        var onEnableTypes = new List<string>
        {
            "Worker", "Peasant", "WarriorPeasant", "Farmer", "Archer", "Pikeman", "Ninja", "Berserker",
            "Knight", "WarriorGhostLeader", "WarriorGhost", "Banker", "Hermit", "Dog", "Cat", "Deer"
        };
        if (hasEgyptRoles) onEnableTypes.AddRange(new[] { "ShadufWorker", "JavelinThrower" });
        var expectedTargets = onEnableTypes.Select(type => (type, "OnEnable")).ToHashSet();
        expectedTargets.UnionWith(new[]
        {
            ("Ninja", "OnStyleSwap"), ("Ninja", "SetAnimation"), ("Ninja", "Persistent_IBehaviour_ApplyData"),
            ("Ninja", "DeserializeFromData"), ("Archer", "ConvertToSoldier"), ("Archer", "ConvertToHunter"),
            ("Managers", "OnLevelLoaded")
        });
        var targets = new Dictionary<(string Type, string Method), int>();
        foreach (var handle in reader.GetTypeDefinition(hooks).GetMethods())
        {
            foreach (var attributeHandle in reader.GetMethodDefinition(handle).GetCustomAttributes())
            {
                var attribute = reader.GetCustomAttribute(attributeHandle);
                if (AttributeTypeName(reader, attribute.Constructor) != "HarmonyLib.HarmonyPatch") continue;
                var blob = reader.GetBlobReader(attribute.Value);
                if (blob.ReadUInt16() != 1) throw new BadImageFormatException("RoleScaleHooks: invalid attribute prolog");
                string type = blob.ReadSerializedString().Split(',')[0];
                string method = blob.ReadSerializedString();
                var target = (type.StartsWith("Il2Cpp.", StringComparison.Ordinal) ? type[7..] : type, method);
                targets[target] = targets.GetValueOrDefault(target) + 1;
            }
        }
        Checks.Check(expectedTargets.SetEquals(targets.Keys)
            && targets.All(pair => pair.Value == (pair.Key.Method == "OnEnable" ? 2 : 1)),
            "RoleScaleHooks declares exactly " + expectedTargets.Count + " unique targets with two handlers per OnEnable");
    }

    private static void CheckM2F2Artifact(PEReader pe, MetadataReader reader, bool hasLurkerHooks)
    {
        const string mod = "KingdomEnhancedMod";
        foreach (string name in new[] { "PatchRoles_DogRecall", "StaticBestFitPolicy", "StaticBestFitPatch" })
            Checks.Check(!FindType(reader, mod, name).IsNil, "Android artifact links " + name);

        var squad = FindType(reader, mod, "PatchRoles_EgyptKnightSquad");
        if (!hasLurkerHooks)
        {
            Checks.Check(FindType(reader, mod, "Boat_JavelinCapacity_Patch").IsNil,
                "Android 2.4.0 excludes the Javelin boat hook");
            Checks.Check(FindNestedType(reader, squad, "Hooks").IsNil,
                "Android 2.4.0 excludes the Egypt knight squad hooks");
            return;
        }

        foreach (var (owner, method, target, callee) in new[]
        {
            ("PatchRoles_Javelin", "EnsureSyncedPool", "AndroidProfessionPoolLifecycle", "CanRegisterCustomPools"),
            ("PatchRoles_Castle", "EnsureEgyptKnightSquadPool", "AndroidProfessionPoolLifecycle", "CanRegisterCustomPools"),
            ("PatchRoles_Castle", "ReRegisterModPools", "PatchRoles_EgyptKnightSquad", "EnsurePools"),
            ("PatchRoles_Castle", "ReRegisterModPools", "PatchRoles_Javelin", "EnsureRuntimePools"),
            ("PatchRoles_KnightStyle", "ApplyKnightStyle", "PatchRoles_EgyptKnightSquad", "OnKnightStyleApplied"),
            ("PatchRoles_KnightStyle", "StripKnight", "PatchRoles_EgyptKnightSquad", "OnKnightStripped"),
            ("PatchRoles_KnightStyle", "FinishIntegrityPass", "PatchRoles_EgyptKnightSquad", "PatrolPass"),
        })
        {
            var type = FindType(reader, mod, owner);
            Checks.Check(!type.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(type),
                method, callee, mod + "." + target), owner + "." + method + " calls " + target + "." + callee);
        }

        Checks.Check(!squad.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(squad),
                "InitializeEscort", "Track", mod + ".RoleScaleRuntime"),
            "Android Egypt knight squad initialization tracks the escort scale");
    }

    private static void CheckM2F1Artifact(PEReader pe, MetadataReader reader)
    {
        const string mod = "KingdomEnhancedMod";
        const string probe = "OhMyMods.AndroidProbe";
        foreach (string asset in new[]
        {
            "KEM_MapExtensionIsland.png",
            "KEM_MapExtensionIslandCrescent.png",
            "KEM_MapExtensionIslandEgypt.png",
            "KEM_MapLandmarkSteedMonument.png",
            "KEM_MapLandmarkCrescentShrine.png",
            "KEM_MapLandmarkEgyptShrine.png",
            "KEM_MapEgyptIsland7.png",
            "KEM_MapEgyptIsland8.png",
            "KEM_MapEgyptIsland9.png",
            "KEM_MapEgyptLandmark7.png",
            "KEM_MapEgyptLandmark8.png",
            "KEM_MapEgyptLandmark9.png",
            "KEM_MapSeaDecorWest.png",
            "KEM_MapSeaDecorStrait.png",
            "KEM_MapSeaDecorBay.png",
            "KEM_MapSeaDecorEast.png",
            "KEM_MapSeaDecorEgypt.png",
            "KEM_MapRainbowPony.png",
            "KEM_MapSantaReindeer.png",
            "KEM_MapSpookyhorse.png",
        })
        {
            string name = mod + "." + asset;
            Checks.Check(reader.ManifestResources.Any(handle =>
            {
                var resource = reader.GetManifestResource(handle);
                return resource.Implementation.IsNil && reader.GetString(resource.Name) == name;
            }), "Android embeds " + name);
        }

        CheckCall(mod, "CrossWorldMountDependencies", "EnsureRegisteredPool", "AndroidProfessionPoolLifecycle", "CanRegisterCustomPools");
        CheckCall(mod, "PatchRoles_Castle", "EnsureBerserkerLeaderToolPool", "AndroidProfessionPoolLifecycle", "CanRegisterCustomPools");
        CheckCall(mod, "AndroidProfessionPoolLifecycle", "RegisterPreparedPools", "CrossWorldMountDependencies", "OnPoolsRebuilt");
        foreach (var (owner, method) in new[] { ("MapCustomIconAssets", "TryDecodeSheet"), ("MapExtensionIslandArt", "TryEnsure") })
        {
            CheckCall(mod, owner, method, "AndroidTexturePixels", "ReadOwnedPng");
            var type = FindType(reader, mod, owner);
            Checks.Check(!type.IsNil && !BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(type))
                .Contains("UnityEngine.Texture2D::GetPixels32"), owner + " avoids the stripped GetPixels32 ICall");
        }
        foreach (string owner in new[] { "MapOverviewLandmarkAssets", "MapOverviewSeaDecorAssets" })
        {
            var type = FindType(reader, mod, owner);
            Checks.Check(!type.IsNil && !BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(type))
                .Contains("UnityEngine.Texture2D::GetPixels32"), owner + " avoids the stripped GetPixels32 ICall");
        }

        var mapIcons = FindType(reader, mod, "MapMountIcons");
        if (!mapIcons.IsNil)
        {
            var iconMembers = BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(mapIcons));
            Checks.Check(!iconMembers.Contains("UnityEngine.Transform::InverseTransformVector")
                && !iconMembers.Contains("UnityEngine.Canvas::get_pixelRect"),
                "MapMountIcons avoids stripped Transform.InverseTransformVector and Canvas.pixelRect ICalls");
        }
        else Checks.Check(false, "artifact contains linked MapMountIcons");

        var guard = FindType(reader, mod, "ExtensionIslandProgressionGuard");
        Checks.Check(!guard.IsNil && reader.GetTypeDefinition(guard).GetFields().Any(handle =>
        {
            var field = reader.GetFieldDefinition(handle);
            if (reader.GetString(field.Name) != "_detour") return false;
            var signature = reader.GetBlobReader(field.Signature);
            return signature.ReadByte() == 0x06 && WalkElementType(reader, ref signature)
                == "MelonLoader.NativeUtils.NativeHook`1<UnlockNextLandNative>";
        }), "ExtensionIslandProgressionGuard owns a MelonLoader NativeHook<UnlockNextLandNative>");
        Checks.Check(!reader.AssemblyReferences.Any(handle => reader.GetString(reader.GetAssemblyReference(handle).Name)
                .StartsWith("BepInEx", StringComparison.Ordinal))
            && !reader.TypeReferences.Any(handle => reader.GetString(reader.GetTypeReference(handle).Namespace)
                .StartsWith("BepInEx", StringComparison.Ordinal)),
            "Android artifact has no BepInEx assembly or type references");

        CheckCall(probe, "Probe", "OnUpdate", "MountIslandGemRewards", "Tick");
        CheckCall(probe, "Probe", "OnDeinitializeMelon", "MountIslandGemRewards", "Clear");
        CheckCall(probe, "ProbeTicker", "OnDestroy", "MountIslandGemRewards", "Clear");
        CheckCall(mod, "MusketeerNativeSave", "GatePayload", "MountIslandGemRewards", "CanWriteNativePayload");
        CheckCall(probe, "Probe", "OnDeinitializeMelon", "PerIslandGemSupply", "Clear");
        CheckCall(probe, "ProbeTicker", "OnDestroy", "PerIslandGemSupply", "Clear");
        CheckCall(mod, "MusketeerNativeSave", "GatePayload", "PerIslandGemSupply", "CanWriteNativePayload");

        void CheckCall(string ns, string owner, string method, string target, string callee)
        {
            var type = FindType(reader, ns, owner);
            Checks.Check(!type.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(type), method, callee, mod + "." + target),
                owner + "." + method + " calls " + target + "." + callee);
        }
    }

    private static void CheckWorldEntityRegistryWiring(PEReader pe, MetadataReader reader, TypeDefinitionHandle registry)
    {
        if (registry.IsNil) return;
        var registryType = reader.GetTypeDefinition(registry);
        var install = registryType.GetMethods().FirstOrDefault(handle =>
            reader.GetString(reader.GetMethodDefinition(handle).Name) == "Install");
        Checks.Check(!install.IsNil, "WorldEntityRegistry has an Install method");
        if (install.IsNil) return;

        var instructions = IlInstructionReader.Read(pe.GetMethodBody(reader.GetMethodDefinition(install).RelativeVirtualAddress)
            .GetILBytes(), "WorldEntityRegistry::Install");
        foreach (var (method, owner, field) in new[]
        {
            ("ObserveSerpent", "PatchWorld_SerpentLeash", "OnSerpentEnabled"),
            ("SnapshotActiveSerpents", "UnitScanCache", "SerpentsProvider"),
            ("ObserveKnight", "PatchRoles_SamuraiPowerDash", "OnKnightObserved")
        })
        {
            var methodHandle = registryType.GetMethods().FirstOrDefault(handle =>
                reader.GetString(reader.GetMethodDefinition(handle).Name) == method);
            var fieldOwner = FindType(reader, "KingdomEnhancedMod", owner);
            var fieldHandle = fieldOwner.IsNil ? default : reader.GetTypeDefinition(fieldOwner).GetFields().FirstOrDefault(handle =>
                reader.GetString(reader.GetFieldDefinition(handle).Name) == field);
            int methodToken = MetadataTokens.GetToken(methodHandle);
            int fieldToken = MetadataTokens.GetToken(fieldHandle);
            bool wired = false;
            for (int i = 0; i + 2 < instructions.Count; i++)
            {
                if (instructions[i].OpCode != OpCodes.Ldftn || instructions[i].OperandToken != methodToken
                    || instructions[i + 1].OpCode != OpCodes.Newobj) continue;

                int store = i + 2;
                // A cached method group emits dup/stsfld before storing into the destination.
                if (store + 2 < instructions.Count && instructions[store].OpCode == OpCodes.Dup
                    && instructions[store + 1].OpCode == OpCodes.Stsfld)
                    store += 2;
                if (instructions[store].OpCode == OpCodes.Stsfld && instructions[store].OperandToken == fieldToken)
                {
                    wired = true;
                    break;
                }
            }
            Checks.Check(!methodHandle.IsNil && !fieldHandle.IsNil && wired,
                "WorldEntityRegistry.Install wires " + owner + "::" + field + " to " + method);
        }
    }

    private static void CheckCoinCourierArtifact(PEReader pe, MetadataReader reader,
        TypeDefinitionHandle probe, TypeDefinitionHandle probeTicker)
    {
        const string mod = "KingdomEnhancedMod.";
        Checks.Check(!probeTicker.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probeTicker),
                "OnDestroy", "Clear", mod + "CoinCourierShop"),
            "ProbeTicker.OnDestroy clears the coin courier shop");
        Checks.Check(!probe.IsNil && !BodyCallsMethod(pe, reader, reader.GetTypeDefinition(probe),
                "OnUpdate", "Tick", mod + "CoinCourierShop"),
            "Probe.OnUpdate leaves the shop tick to CoinCourierRuntime");

        var visuals = FindType(reader, "KingdomEnhancedMod", "CoinCourierVisuals");
        var flight = FindType(reader, "KingdomEnhancedMod", "CoinCourierCoinFlight");
        if (!visuals.IsNil)
        {
            var visualMembers = BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(visuals));
            Checks.Check(!visualMembers.Contains("UnityEngine.Texture2D::GetPixels32")
                && !visualMembers.Contains("UnityEngine.Shader::Find"),
                "Android coin courier visuals avoid stripped texture and shader ICalls");
            Checks.Check(BodyCallsMethod(pe, reader, reader.GetTypeDefinition(visuals),
                    "DecodeAtlas", "ReadOwnedPng", mod + "AndroidTexturePixels"),
                "Android coin courier atlas uses owned PNG pixel readback");
        }
        Checks.Check(!flight.IsNil && !BodyReferencedMembers(pe, reader, reader.GetTypeDefinition(flight))
                .Contains("UnityEngine.Shader::Find"),
            "Android coin courier coin flight avoids the stripped Shader.Find ICall");

        var courier = FindType(reader, "KingdomEnhancedMod", "CoinCourierPersistence");
        foreach (var (hook, handler, callee) in new[]
        {
            ("IslandSaveScopePatch", "Prefix", "BeginIslandSave"),
            ("IslandSaveScopePatch", "Postfix", "EndIslandSave"),
            ("IslandSaveScopePatch", "Finalizer", "EndIslandSave"),
            ("IslandCaptureMarkerPatch", "Postfix", "ObserveMarker"),
            ("PrefsPreparePatch", "Prefix", "ObservePrepare"),
            ("CampaignCreatePatch", "Prefix", "ObserveCampaignMutation"),
            ("CampaignCreatePatch", "Postfix", "ObserveCampaignCreated"),
            ("CampaignDeleteAsyncPatch", "Prefix", "ObserveCampaignMutation"),
            ("CampaignDeleteRoutinePatch", "Prefix", "ObserveDeleteRoutineState"),
            ("VirginPatch", "After", "EnsureBoundFromApplyToScene")
        })
        {
            var outer = hook == "VirginPatch" ? FindType(reader, "KingdomEnhancedMod", "MusketeerPersistence") : courier;
            var owner = FindNestedType(reader, outer, hook);
            Checks.Check(!owner.IsNil && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(owner),
                    handler, callee, mod + "CoinCourierPersistence"),
                hook + "." + handler + " calls CoinCourierPersistence::" + callee);
        }
        var islandScope = FindNestedType(reader, courier, "IslandSaveScopePatch");
        Checks.Check(!islandScope.IsNil
            && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(islandScope), "Prefix",
                "CancelPendingShopTransactions", "IslandSaveScopePatch")
            && BodyCallsMethod(pe, reader, reader.GetTypeDefinition(islandScope), "CancelPendingShopTransactions",
                "CancelPendingTransactions", mod + "CoinCourierShop"),
            "island save cancels pending coin courier shop transactions");
    }

    private static TypeDefinitionHandle FindNestedType(MetadataReader reader, TypeDefinitionHandle owner, string name)
    {
        if (owner.IsNil) return default;
        return reader.GetTypeDefinition(owner).GetNestedTypes().FirstOrDefault(handle =>
            reader.GetString(reader.GetTypeDefinition(handle).Name) == name);
    }

    private static void CheckHandlers(MetadataReader reader, TypeDefinitionHandle type, Dictionary<string, int> required, MethodAttributes expectedAccess, string accessLabel)
    {
        if (type.IsNil) return;
        var found = new HashSet<string>();
        foreach (var handle in reader.GetTypeDefinition(type).GetMethods())
        {
            var method = reader.GetMethodDefinition(handle);
            string name = reader.GetString(method.Name);
            if (!required.TryGetValue(name, out int expectedParameters)) continue;
            found.Add(name);
            bool isStatic = (method.Attributes & MethodAttributes.Static) != 0;
            bool accessOk = (method.Attributes & MethodAttributes.MemberAccessMask) == expectedAccess;
            int parameters = ParameterCount(reader, method);
            Checks.Check(isStatic && accessOk && parameters == expectedParameters,
                "handler " + name + " is " + accessLabel + " with " + parameters + " parameters");
        }
        foreach (string name in required.Keys)
            if (!found.Contains(name)) Checks.Check(false, "handler " + name + " is present");
    }

    private static int ParameterCount(MetadataReader reader, MethodDefinition method)
    {
        var blob = reader.GetBlobReader(method.Signature);
        var header = blob.ReadSignatureHeader();
        if (header.IsGeneric) blob.ReadCompressedInteger();
        return blob.ReadCompressedInteger();
    }

    private static TypeDefinitionHandle FindType(MetadataReader reader, string ns, string name)
    {
        foreach (var handle in reader.TypeDefinitions)
        {
            var definition = reader.GetTypeDefinition(handle);
            if (reader.GetString(definition.Namespace) == ns && reader.GetString(definition.Name) == name) return handle;
        }
        return default;
    }

    private static string AttributeTypeName(MetadataReader reader, EntityHandle constructor)
    {
        switch (constructor.Kind)
        {
            case HandleKind.MemberReference:
                return TypeName(reader, reader.GetMemberReference((MemberReferenceHandle)constructor).Parent);
            case HandleKind.MethodDefinition:
                return TypeName(reader, reader.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType());
            default:
                return "";
        }
    }

    private static string TypeName(MetadataReader reader, EntityHandle type)
    {
        switch (type.Kind)
        {
            case HandleKind.TypeReference:
            {
                var reference = reader.GetTypeReference((TypeReferenceHandle)type);
                string ns = reader.GetString(reference.Namespace);
                string name = reader.GetString(reference.Name);
                return ns.Length == 0 ? name : ns + "." + name;
            }
            case HandleKind.TypeDefinition:
            {
                var definition = reader.GetTypeDefinition((TypeDefinitionHandle)type);
                string ns = reader.GetString(definition.Namespace);
                string name = reader.GetString(definition.Name);
                return ns.Length == 0 ? name : ns + "." + name;
            }
            case HandleKind.TypeSpecification:
                return "TypeSpecification";
            default:
                return "";
        }
    }
}
