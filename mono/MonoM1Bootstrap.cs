#if MONO_M1_CORE
using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.Mono;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KingdomEnhancedMod;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
[BepInProcess("KingdomTwoCrowns.exe")]
public class KingdomEnhancedPlugin : BaseUnityPlugin
{
    public static KingdomEnhancedPlugin Instance;
    public ManualLogSource LogSource => Logger;

    private void Awake()
    {
        Instance = this;
        Logger.LogInfo($"[Mono M1] Mod {MyPluginInfo.PLUGIN_VERSION}, arch={RuntimeInformation.ProcessArchitecture}, "
            + $"Unity={Application.unityVersion}, application={Application.version}");
        Logger.LogInfo($"[Mono M1] Game build {BuildInfo.version}, revision={BuildInfo.revision}, branch={BuildInfo.branch}");
        Logger.LogInfo($"[Mono M1] persistentDataPath={Application.persistentDataPath}, Filer.folder={Filer.folder}");
        IntPtr pluginPtr = this.Pointer;
        IntPtr goPtr = this.gameObject.Pointer;
        bool distinct = pluginPtr != IntPtr.Zero && goPtr != IntPtr.Zero && pluginPtr != goPtr;
        Logger.LogInfo($"[Mono M2a] C#14 ext check: pluginPtr=0x{pluginPtr:X}, goPtr=0x{goPtr:X}, "
            + $"distinct={distinct}, cachedPtrLive={this.m_CachedPtr != IntPtr.Zero}");

        ModConfig.Init(Config);
        ModConfig.Enabled.SettingChanged += PatchEconomy_BottomlessPurse.OnSettingChanged;
        ModConfig.BottomlessPurseEnabled.SettingChanged += PatchEconomy_BottomlessPurse.OnSettingChanged;
        ModConfig.SteedCooldownMultiplier.SettingChanged += PatchRide_SteedCooldown.OnMultiplierChanged;
        WorldConfigProfiles.Initialize(Config);
        OptionalQoLScope.FrameTokenProvider = static () => Time.frameCount;

        var harmony = new HarmonyLib.Harmony(MyPluginInfo.PLUGIN_GUID);
        int immediatePatched = MonoHarmonyBootstrap.PatchAll(harmony, typeof(KingdomEnhancedPlugin).Assembly);
        Logger.LogInfo($"[Mono M1] Harmony patched {immediatePatched} immediate methods");

        PatchUI_PanelFocus.InstallInputGate(harmony);
        ModPanel.EnsureCreated();
        StartCoroutine(CheckStartup());
    }

    private void LateUpdate()
    {
        using var timing = new PatchDiag_FrameWatch.Timing(FrameWatchSection.LateUpdate);
        GreekScaleScope.MaintainRegisteredY();
        PatchEconomy_PurseCounter.TickLate();
        PatchDiag_FrameWatch.FlushMoverCensusIfReady();
    }

    private void OnDestroy()
    {
        if (ModConfig.Enabled != null)
            ModConfig.Enabled.SettingChanged -= PatchEconomy_BottomlessPurse.OnSettingChanged;
        if (ModConfig.BottomlessPurseEnabled != null)
            ModConfig.BottomlessPurseEnabled.SettingChanged -= PatchEconomy_BottomlessPurse.OnSettingChanged;
        if (ModConfig.SteedCooldownMultiplier != null)
            ModConfig.SteedCooldownMultiplier.SettingChanged -= PatchRide_SteedCooldown.OnMultiplierChanged;
        PatchEconomy_PurseCounter.Destroy();
        PatchEconomy_BottomlessPurse.RestoreOnShutdown();
    }

    private IEnumerator CheckStartup()
    {
        string setting = Environment.GetEnvironmentVariable("OHMYMODS_M1_SMOKE_QUIT_SECONDS");
        bool smokeQuit = float.TryParse(setting, NumberStyles.Float, CultureInfo.InvariantCulture, out float quitSeconds)
            && quitSeconds > 0f && !float.IsInfinity(quitSeconds);

        int firstFrame = Time.frameCount;
        double start = Time.realtimeSinceStartupAsDouble;
        float checkDelay = smokeQuit ? Mathf.Min(2f, quitSeconds) : 2f;
        do { yield return null; }
        while (Time.realtimeSinceStartupAsDouble - start < checkDelay);

        Logger.LogInfo($"[Mono M1] Self-check frame advance={Time.frameCount - firstFrame}, "
            + $"scene={SceneManager.GetActiveScene().name}, Steam initialized={SteamManager.Initialized}");
        if (!smokeQuit) yield break;

        while (Time.realtimeSinceStartupAsDouble - start < quitSeconds)
            yield return null;
        Logger.LogInfo("[Mono M1] Smoke check complete, quitting.");
        Application.Quit();
    }
}
#endif
