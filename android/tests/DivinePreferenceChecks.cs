using System;
using System.Collections.Generic;
using System.Reflection;
using MelonLoader;
using Config = KingdomEnhancedMod.ModConfig;

namespace OhMyMods.AndroidProbe.Tests;

internal static class DivinePreferenceChecks
{
    private static bool seeded;
    internal static bool Seed(string argument)
    {
        if (argument != "--seed-divine-parameters") return false;
        seeded = true;
        MelonPreferencesStub.Seed("OhMyMods.Android", "DivineParametersEnabled", true);
        return true;
    }

    internal static void Run()
    {
        Checks.Check(MelonPreferencesStub.CreatedEntries.Contains("OhMyMods.Android/DivineParametersEnabled default=False"),
            "divine parameters use a real default-OFF loader preference");
        Checks.Check(Config.DivineParametersEnabled.Value == seeded, "divine choice loads the stored value");
        var old = new Dictionary<FieldInfo, object>();
        foreach (var field in typeof(Config).GetFields(BindingFlags.Static | BindingFlags.NonPublic))
        {
            if (!field.FieldType.Name.StartsWith("MelonPreferences_Entry`", StringComparison.Ordinal)
                || field.Name == "DivineParametersEnabled") continue;
            old.Add(field, field.FieldType.GetField("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .GetValue(field.GetValue(null)));
        }
        Checks.Check(old.Count == 116, "divine toggle retains the other 116 real preferences");
        int saves = MelonPreferencesStub.SaveCalls;
        Config.ToggleDivineParameters();
        Checks.Check(Config.DivineParametersEnabled.Value == !seeded && MelonPreferencesStub.SaveCalls == saves + 1,
            "divine first toggle saves exactly once");
        Config.ToggleDivineParameters();
        Checks.Check(Config.DivineParametersEnabled.Value == seeded && MelonPreferencesStub.SaveCalls == saves + 2,
            "divine second toggle restores the stored choice and saves once");
        foreach (var entry in old)
            Checks.Check(object.Equals(entry.Value, entry.Key.FieldType.GetField("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .GetValue(entry.Key.GetValue(null))), "divine toggles preserve " + entry.Key.Name);
        CheckBoostPreferences();
    }

    private static void CheckBoostPreferences()
    {
        Checks.Check(!Config.ArtefactBoostEnabled.Value
            && Config.ThorLightningStrikeCount.Value == 6 && Config.ArtemisBowArrowCount.Value == 6,
            "artefact boost defaults to off and native tiers");
        int callbacks = 0;
        int saves = MelonPreferencesStub.SaveCalls;
        Config.SetArtefactBoostCallback(() => callbacks++);
        Config.ToggleArtefactBoost();
        Checks.Check(Config.ArtefactBoostEnabled.Value && callbacks == 1, "boost toggle refreshes");
        foreach (int count in new[] { 10, 15, 20, 25, 6 })
        {
            Config.CycleThorLightningStrikes();
            Checks.Check(Config.ThorLightningStrikeCount.Value == count, "Thor cycles permitted tiers");
        }
        foreach (int count in new[] { 12, 18, 24, 30, 36, 6 })
        {
            Config.CycleArtemisBowArrows();
            Checks.Check(Config.ArtemisBowArrowCount.Value == count, "Artemis cycles permitted tiers");
        }
        Config.ToggleArtefactBoost();
        Checks.Check(!Config.ArtefactBoostEnabled.Value && callbacks == 13
            && MelonPreferencesStub.SaveCalls == saves + 13, "each boost action saves and refreshes once");
        Config.NotifyProfileApplied();
        Checks.Check(callbacks == 14, "profile application refreshes boost");
        Config.SetArtefactBoostCallback(null);
    }
}
