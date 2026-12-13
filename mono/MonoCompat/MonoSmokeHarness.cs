#if MONO
using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class MonoSmokeHarness
{
    internal static void AttachIfConfigured(KingdomEnhancedPlugin plugin)
    {
        if (!TryReadQuitSeconds("OHMYMODS_MONO_SMOKE_QUIT_SECONDS", out float quitSeconds)
            && !TryReadQuitSeconds("OHMYMODS_M1_SMOKE_QUIT_SECONDS", out quitSeconds)) return;

        bool testUi = string.Equals(Environment.GetEnvironmentVariable("OHMYMODS_MONO_SMOKE_TEST_UI"),
            "1", StringComparison.Ordinal);
        plugin.StartCoroutine(Run(plugin, quitSeconds, testUi));
    }

    private static bool TryReadQuitSeconds(string name, out float seconds)
        => float.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Float,
            CultureInfo.InvariantCulture, out seconds) && seconds > 0f && !float.IsInfinity(seconds);

    private static IEnumerator Run(KingdomEnhancedPlugin plugin, float quitSeconds, bool testUi)
    {
        var log = plugin.LogSource;
        IntPtr pluginPtr = plugin.Pointer;
        IntPtr gameObjectPtr = plugin.gameObject.Pointer;
        bool distinct = pluginPtr != IntPtr.Zero && gameObjectPtr != IntPtr.Zero && pluginPtr != gameObjectPtr;
        log.LogInfo($"[Mono smoke] arch={RuntimeInformation.ProcessArchitecture}, Unity={Application.unityVersion}, "
            + $"application={Application.version}, build={BuildInfo.version}, revision={BuildInfo.revision}, branch={BuildInfo.branch}");
        log.LogInfo($"[Mono smoke] C#14 Pointer: distinct={distinct}, m_CachedPtr live={plugin.m_CachedPtr != IntPtr.Zero}");

        double start = Time.realtimeSinceStartupAsDouble;
        while (!MonoHarmonyBootstrap.LoaderReady && Time.realtimeSinceStartupAsDouble - start < quitSeconds)
            yield return null;

        if (!MonoHarmonyBootstrap.LoaderReady)
        {
            log.LogError("[Mono smoke] Loader.Awake did not complete before the quit deadline");
        }
        else
        {
            int firstFrame = Time.frameCount;
            double readyAt = Time.realtimeSinceStartupAsDouble;
            do { yield return null; }
            while (Time.realtimeSinceStartupAsDouble - readyAt < 2d || Time.frameCount == firstFrame);

            bool patchesReady = PalaceInstallationManifest.VerifyInstalledPatches(out string reason);
            bool panelReady = Array.Exists(Resources.FindObjectsOfTypeAll<ModPanel>(),
                panel => panel != null && panel.isActiveAndEnabled);
            int expected = PalaceInstallationManifest.ExpectedEntries;
            string manifestStatus = patchesReady ? $"{expected}/{expected} ready" : reason;
            string status = $"[Mono smoke] frame advance={Time.frameCount - firstFrame}, ModPanel active={panelReady}, "
                + $"PalaceInstallationManifest={manifestStatus}";
            if (patchesReady && panelReady) log.LogInfo(status);
            else log.LogError(status);

            if (testUi && panelReady)
                yield return ExerciseAllPanelTabs(log);
        }

        while (Time.realtimeSinceStartupAsDouble - start < quitSeconds)
            yield return null;
        log.LogInfo("[Mono smoke] Quitting");
        Application.Quit();
    }

    private static IEnumerator ExerciseAllPanelTabs(BepInEx.Logging.ManualLogSource log)
    {
        const BindingFlags staticPrivate = BindingFlags.NonPublic | BindingFlags.Static;
        FieldInfo shownField = typeof(ModPanel).GetField("_shown", staticPrivate);
        FieldInfo categoryField = typeof(ModPanel).GetField("_category", staticPrivate);
        FieldInfo categoriesField = typeof(ModPanel).GetField("Categories", staticPrivate);
        FieldInfo stylesField = typeof(ModPanel).GetField("_styles", staticPrivate);
        FieldInfo faultField = typeof(ModPanel).GetField("_faultLogged", staticPrivate);
        FieldInfo measuredHeightField = typeof(ModPanel).GetField("_measuredContentHeight", staticPrivate);

        string[] categories = categoriesField?.GetValue(null) as string[];
        if (shownField == null || categoryField == null || categories == null || categories.Length == 0
            || measuredHeightField == null)
        {
            log.LogError("[Mono smoke UI] Could not resolve ModPanel fields");
            yield break;
        }

        int tabsRendered = 0;
        float minMeasuredHeight = float.MaxValue;
        try
        {
            shownField.SetValue(null, true);
            for (int i = 0; i < categories.Length; i++)
            {
                measuredHeightField.SetValue(null, 0f);
                categoryField.SetValue(null, i);
                float measured = 0f;
                for (int frame = 0; frame < 6; frame++)
                {
                    yield return null;
                    measured = (float)measuredHeightField.GetValue(null);
                    if (measured > 16f || !ModPanel.IsShown
                        || (faultField != null && (bool)faultField.GetValue(null)))
                        break;
                }

                bool stillShown = ModPanel.IsShown;
                bool categoryMatches = (int)categoryField.GetValue(null) == i;
                bool faulted = faultField != null && (bool)faultField.GetValue(null);
                if (stillShown && categoryMatches && !faulted && measured > 16f)
                {
                    tabsRendered++;
                    if (measured < minMeasuredHeight) minMeasuredHeight = measured;
                }
                else
                {
                    log.LogError($"[Mono smoke UI] Tab {i} ({categories[i]}) failed render check: "
                        + $"shown={stillShown}, cat={categoryField.GetValue(null)}, measured={measured:F1}, fault={faulted}");
                }
            }
        }
        finally
        {
            shownField.SetValue(null, false);
            categoryField.SetValue(null, 0);
            measuredHeightField.SetValue(null, 0f);
        }

        yield return null;
        bool stylesReady = stylesField?.GetValue(null) != null;
        bool faultLogged = faultField != null && (bool)faultField.GetValue(null);
        bool panelClosed = !ModPanel.IsShown && !PatchUI_PanelFocus.Engaged;
        float minHeightReport = tabsRendered > 0 ? minMeasuredHeight : 0f;
        string summary = $"[Mono smoke UI] rendered={tabsRendered}/{categories.Length}, minHeight={minHeightReport:F1}, "
            + $"stylesReady={stylesReady}, faultLogged={faultLogged}, closedClean={panelClosed}";
        if (tabsRendered == categories.Length && stylesReady && !faultLogged && panelClosed)
            log.LogInfo(summary);
        else
            log.LogError(summary);
    }
}
#endif
