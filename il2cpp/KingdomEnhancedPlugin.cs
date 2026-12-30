using BepInEx;
using BepInEx.Logging;

#if IL2CPP
using System.Reflection;
using BepInEx.Unity.IL2CPP;
#endif

#if MONO
using BepInEx.Unity.Mono;
#endif

namespace KingdomEnhancedMod;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
[BepInProcess("KingdomTwoCrowns.exe")]
public class KingdomEnhancedPlugin :
#if IL2CPP
    BasePlugin
#else
    BaseUnityPlugin
#endif
{
    public static KingdomEnhancedPlugin Instance;
    public ManualLogSource LogSource
#if IL2CPP
        => Log;
#else
        => Logger;
#endif

#if IL2CPP
    public override void Load()
    {
        // 注意：本工程未引 KingdomMod.SharedLib。若某组迁移需要自定义
        // MonoBehaviour（如 Holder 的缩放注册表 GameObject），该组负责补
        // SharedLib 引用或 Il2CppInterop.Runtime 原生 ClassInjector 注册。
        Init();
    }
#else
    internal void Awake()
    {
        Init();
    }
#endif

    private void Init()
    {
        try
        {
            Instance = this;
            HeavyShieldNativeKeyReader.BindMainThread();
            // 手动构建戳：日志里区分不同部署（改完记得更新）
            LogSource.LogInfo($"Plugin {MyPluginInfo.PLUGIN_GUID} v{MyPluginInfo.PLUGIN_VERSION} build={MyPluginInfo.PLUGIN_VERSION} loading...");

            // 配置（BepInConfig，替代 UMM Settings）
            ModConfig.Init(Config);
            WorldConfigProfiles.Initialize(Config);
#if !ANDROID
            RoleScaleRuntime.Initialize(Config);
            GiantificationRuntime.Initialize();
#endif
            OptionalQoLScope.FrameTokenProvider = static () => UnityEngine.Time.frameCount;
            Managers_OnLevelLoaded_MainBankerFixedDomain_Patch.OnLevelLoaded = OptionalQoLScope.InvalidateFrameCache;
            WorldEntityRegistry.Install();
            PatchEconomy_TaxCollection.Install();
            ZhugeRuntime.Install();
            CombatTargetLife.Initialize();

            // Either driver can retry registration on demand if startup registration failed.
            try { SamuraiChoreoMotion.TryWarmDriverRegistration(); }
            catch (System.Exception) { }
            try { SamuraiDashVisuals.TryWarmDriverRegistration(); }
            catch (System.Exception) { }
            PatchArcher_Options.PrepareWindowObserver = HeroArcherVisuals.RecordPrepareWindow;

            // 全程序集 [HarmonyPatch] 自动注册
            var harmony = new HarmonyLib.Harmony(MyPluginInfo.PLUGIN_GUID);
#if BIE && !ANDROID
            EntityUpdateDispatch.Initialize(harmony);
#endif
#if MONO
            int immediatePatched = MonoHarmonyBootstrap.PatchAll(harmony, typeof(KingdomEnhancedPlugin).Assembly);
            LogSource.LogInfo($"[Mono] Harmony patched {immediatePatched} immediate methods");
            MonoHarmonyBootstrap.RunWhenIslandSaveDataReady(harmony, () => PalacePlayable.InstallOnce(harmony));
#if BIE6 && !ANDROID
            MonoHarmonyBootstrap.RunWhenIslandSaveDataReady(harmony, () =>
            {
                UndergroundLandRuntime.InstallOnce(harmony);
                UndergroundTravelRuntime.InstallOnce(harmony);
            });
#endif
#else
            PalacePlayable.InstallOnce(harmony);
#if BIE6 && !ANDROID
            UndergroundLandRuntime.InstallOnce(harmony);
            UndergroundTravelRuntime.InstallOnce(harmony);
#endif
            harmony.PatchAll(typeof(KingdomEnhancedPlugin).Assembly);
#endif
#if IL2CPP && !ANDROID && BIE
            NativeDetourHelper.ResolveTargets(EntityUpdateDispatch.MoverTarget, EntityUpdateDispatch.ArcherTarget,
                PatchCombatChaseGuard.ScannerTarget, PatchDivine_FriendlyTroll.ChargeTarget);
            EntityUpdateDispatch.InstallNativeDetours();
            PatchCombatChaseGuard.InstallNativeDetours();
            PatchDivine_FriendlyTroll.InstallNativeDetours();
#endif

            // F5 面板输入门：手动解析安装（PatchAll 对解析失败的 attribute 会抛异常拖垮整个
            // 插件；候选集解析 + fail-closed 见 PatchUI_PanelFocus）
            PatchUI_PanelFocus.InstallInputGate(harmony);

            // 游戏内设置面板（Ctrl+F10 / F5 呼出）
            ModPanel.EnsureCreated();
#if MONO
            MonoSmokeHarness.AttachIfConfigured(this);
#endif
            LogSource.LogInfo("[SamuraiDiag] event=armed passive=true burst=8 refill=1/game-second maxLinesPerDash=12; renderer-state logs do not prove screen visibility");

            LogSource.LogInfo($"Plugin {MyPluginInfo.PLUGIN_GUID} loaded. Enabled={ModConfig.Enabled.Value}");
        }
        catch (System.Exception e)
        {
            LogSource.LogError(e);
            throw;
        }
    }
}
