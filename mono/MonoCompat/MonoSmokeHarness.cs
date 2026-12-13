#if MONO
using System;
using System.Collections;
using System.Globalization;
using System.Runtime.InteropServices;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class MonoSmokeHarness
{
    internal static void AttachIfConfigured(KingdomEnhancedPlugin plugin)
    {
        if (!TryReadQuitSeconds("OHMYMODS_MONO_SMOKE_QUIT_SECONDS", out float quitSeconds)
            && !TryReadQuitSeconds("OHMYMODS_M1_SMOKE_QUIT_SECONDS", out quitSeconds)) return;

        plugin.StartCoroutine(Run(plugin, quitSeconds));
    }

    private static bool TryReadQuitSeconds(string name, out float seconds)
        => float.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Float,
            CultureInfo.InvariantCulture, out seconds) && seconds > 0f && !float.IsInfinity(seconds);

    private static IEnumerator Run(KingdomEnhancedPlugin plugin, float quitSeconds)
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
        }

        while (Time.realtimeSinceStartupAsDouble - start < quitSeconds)
            yield return null;
        log.LogInfo("[Mono smoke] Quitting");
        Application.Quit();
    }
}
#endif
