using System;
using BepInEx.Configuration;
using UnityEngine;
using Il2CppInterop.Runtime.Injection;

namespace KingdomEnhancedMod;

/// <summary>F5 / Ctrl+F10 settings panel. Uses only a private copy of Unity's loaded font/skin.</summary>
public class ModPanel : MonoBehaviour
{
    private static bool _shown;
    internal static bool IsShown => _shown;
    private static ModPanelStyles _styles;
    private static GUISkin _skin;
    private static GUIStyle _title, _label, _muted, _value, _tab, _activeTab, _button, _card;
    private static Vector2 _scroll;
    private static float _measuredContentHeight; // DrawControls 上一帧实际累计高度（一帧收敛）
    private static int _category;
    private const int CategoryKingdom = 0;
    private const int CategoryPopulation = 1;
    private const int CategoryWorld = 2;
    private const int CategoryCombat = 3;
    private const int CategoryArtefacts = 4;
    private const int CategoryAutoRestock = 5;
    private const int CategoryConvenience = 6;
    private const int CategoryArchers = 7;
    private const int CategoryKnights = 8;
    private const int CategoryModRoles = 9;
#if !ANDROID
    private const int CategoryRoleScales = 10;
#endif
    private static readonly string[] Categories =
    {
        "王国", "人口", "世界", "战斗", "神器", "自动补货", "便捷", "弓箭", "骑士", "MOD角色",
#if !ANDROID
        "缩放"
#endif
    };

#if IL2CPP
    public ModPanel(IntPtr ptr) : base(ptr) { }
#endif

    public static void EnsureCreated()
    {
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(ModPanel)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(ModPanel));
        var go = new GameObject("KingdomEnhancedMod_Panel");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<ModPanel>();
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[Panel] ModPanel created (Ctrl+F10 / F5 to toggle)");
    }

    private void Update()
    {
#if !ANDROID
        PatchDiag_FrameWatch.Tick();
        using var timing = new PatchDiag_FrameWatch.Timing(FrameWatchSection.Update);
#endif
#if (IL2CPP || MONO) && !ANDROID && BIE && KTC_GAME_250
        PatchPerf_Physics2DTuner.Sync();
#endif
#if MONO && !ANDROID && BIE && !FRAME_WATCH_HOST
        MonoFramePacing.Sync();
#endif
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Upd);
#endif
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Misc))
#endif
        {
            // Shortcuts first so a HUD failure can never swallow F5/Ctrl+F10/Esc handling.
#if IL2CPP
            bool ctrl = Il2CppFastRead.GetKey(KeyCode.LeftControl) || Il2CppFastRead.GetKey(KeyCode.RightControl);
            if ((ctrl && Il2CppFastRead.GetKeyDown(KeyCode.F10)) || Il2CppFastRead.GetKeyDown(KeyCode.F5))
#else
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if ((ctrl && Input.GetKeyDown(KeyCode.F10)) || Input.GetKeyDown(KeyCode.F5))
#endif
            {
                _shown = !_shown;
                if (_shown)
                {
                    // 重新打开时清滚动与实测高度缓存，避免沿用上次分类的旧高度；关闭不清。
#if IL2CPP
                    _scroll = new Vector2(0f, 0f);
#else
                    _scroll = Vector2.zero;
#endif
                    _measuredContentHeight = 0f;
                }
            }
#if IL2CPP
            else if (_shown && Il2CppFastRead.GetKeyDown(KeyCode.Escape))
#else
            else if (_shown && Input.GetKeyDown(KeyCode.Escape))
#endif
                _shown = false;
#if BIE && !ANDROID
            PatchUI_IslandMap.CloseIfModPanelShown();
#endif
#if BIE && IL2CPP && !ANDROID
            // Focus can open the native menu or change the time scale synchronously.
            PatchUI_PanelFocus.Tick();
#endif
        }
#if BIE && IL2CPP && !ANDROID
        using var context = FrameWorldContext.Capture();
#endif
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Misc))
#endif
        {
            try { WorldConfigProfiles.Tick(); } catch { }
#if !(BIE && IL2CPP && !ANDROID)
            PatchUI_PanelFocus.Tick();
#endif
#if (IL2CPP || MONO) && !ANDROID
            FarmCatMovement.Tick();
#endif
            // 外墙工匠持久驱动（issue-86）：不按面板开关或游戏状态过滤；世界/权限/异常与限流日志由 runtime 自理。
#if BIE && IL2CPP && !ANDROID
            WallEngineerRuntime.Tick(FrameWorldContext.Managers, FrameWorldContext.TimeNow);
#elif IL2CPP
            WallEngineerRuntime.Tick(Managers.Inst, Il2CppFastRead.TimeNow());
#else
            WallEngineerRuntime.Tick(Managers.Inst, Time.time);
#endif
        }
#if BIE && MONO && !ANDROID
        // Mono panel focus can change the native menu and time scale in the group above.
        using var context = FrameWorldContext.Capture();
#endif
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Hud))
#endif
        {
            try { CalendarHud.Tick(); }
            catch { /* CalendarHud backs off internally; input toggles have already been handled. */ }
            try { PopulationHud.Tick(); }
            catch { /* Counts are an independent read-only overlay; settings shortcuts remain available. */ }
#if BIE && !ANDROID
            PatchUI_IslandMap.Tick();
            HudUguiOverlay.Sync();
#endif
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Misc))
#endif
        {
            PatchRoles_Hermit.Tick();
            PatchRoles_PetGuard.Tick();
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Scale))
#endif
        {
            GreekScaleScope.Tick();
#if !ANDROID
            RoleScaleRuntime.Tick();
            try { GiantificationRuntime.Tick(); GiantificationShrine.Tick(); }
            catch (Exception error) { GiantificationPersistence.Warn(error); }
#endif
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Bank))
#endif
        {
            PatchEconomy_Banker.TickOwnedProfiles();
            BankAssistantCoordinator.TickPendingCleanup();
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Misc))
#endif
        {
            PatchPlayer_HoldPurchase.Tick();
            PatchWorld_OptionalVegetation.Tick();
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Musk))
#endif
        {
            try { MusketeerIdentity.Tick(); MusketeerRuntime.Tick(); MusketeerShop.Tick(); }
            catch { /* One optional career cannot disable the settings panel or unrelated systems. */ }
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Hero))
#endif
        {
            HeroRecruitment.Tick();
            HeroArcherRuntime.Tick();
            HeroShop.Tick();
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Courier))
#endif
        {
            try { CoinCourierPersistence.Tick(); CoinCourierRuntime.Tick(); }
            catch { /* 可选角色：不得拖垮面板与其他系统 */ }
            // 共享传送 FX 的集中 Tick（哥布林关闭时税收助手等调用方仍能播放）；内部按帧去重。
#if BIE && IL2CPP && !ANDROID
            try { CoinCourierTeleportFx.Tick(FrameWorldContext.DeltaTime); }
#elif IL2CPP
            try { CoinCourierTeleportFx.Tick(Il2CppFastRead.DeltaTime()); }
#else
            try { CoinCourierTeleportFx.Tick(Time.deltaTime); }
#endif
            catch { }
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Archer))
#endif
        {
            HeroArcherArrowVisuals.Tick();
            PatchArcher_Options.Tick();
            PatchArcher_GreekImpact.Tick();
            PatchArcher_Impact.Tick();
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Hermes))
#endif
        {
            PatchDivine_HermesHeadwear.Tick();
            try { CrossWorldArtefactsRuntime.Tick(); }
            catch (System.Exception e) { KingdomEnhancedPlugin.Instance?.LogSource.LogError(e); }
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Shield))
#endif
        {
            HeavyShieldIntegration.Tick();
        }
#if !ANDROID && BIE
        using (new PatchDiag_FrameWatch.UpdGroup(FrameWatchUpdGroup.Misc))
#endif
        {
#if !ANDROID
            MountIslandGemRewards.Tick();
            FarmMailboxRuntime.Tick();
            ZhugeRuntime.Tick();
            FarmPastureRuntime.Tick();
#endif
            PatchRoles_Crossbowman.Tick();
            ShopCleanupQueue.TickPendingCleanup();
        }
    }

    private void OnDestroy()
    {
        GiantificationRuntime.Clear("driver-destroyed");
#if (IL2CPP || MONO) && !ANDROID && BIE
        PatchEconomy_BottomlessPurse.RestoreOnShutdown();
        PatchEconomy_PurseCounter.Destroy();
#endif
#if BIE && !ANDROID
        PatchUI_IslandMap.Destroy();
        HudUguiOverlay.Destroy();
#endif
        HeavyShieldNativeKeyReader.ReleaseNativeResources();
#if !ANDROID
        CrossWorldArtefactsRuntime.Clear();
        MountIslandGemRewards.Clear();
        FarmMailboxRuntime.Clear("driver-destroyed");
        ZhugeRuntime.Clear("driver-destroyed");
        FarmPastureRuntime.Clear("driver-destroyed");
#endif
        // 仅面板对象真正销毁（退出游戏）时收尾持久驱动；隐藏面板或暂停不重置。
        WallEngineerRuntime.Reset();
        try { MusketeerShop.Clear("driver-destroyed"); } catch { }
        try { HeavyShieldShopShell.Clear("driver-destroyed"); } catch { }
        try { HeroShop.Clear("driver-destroyed"); } catch { }
        try { CoinCourierShop.Clear("driver-destroyed"); } catch { }
        try { PixelFxPlayer.Shutdown(); } catch { }
    }

    private static bool _faultLogged;

#if !ANDROID && BIE
    private void FixedUpdate() => PatchDiag_FrameWatch.RecordFixedStep();
#endif

    private void LateUpdate()
    {
        GiantificationVisuals.SyncLate();
#if !ANDROID
        using var timing = new PatchDiag_FrameWatch.Timing(FrameWatchSection.LateUpdate);
#endif
#if (IL2CPP || MONO) && !ANDROID && BIE
        try { PatchRoles_WorkerSpeedCombat.TickLate(); } catch { }
#endif
        // Read the native Animator after its update; the optional hero driver shares the same frame guard.
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Hero);
#endif
            HeroArcherVisuals.Sync("panel-late");
        }
        try
        {
            {
#if !ANDROID && BIE
                using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Musk);
#endif
                MusketeerVisuals.Sync();
            }
            {
#if !ANDROID && BIE
                using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Gun);
#endif
                MusketeerGunVisuals.Sync();
            }
        }
        catch { }
        DeadlandsFollowerCapture.SampleLate(IsShown);   // issue-79 临时只读录制（非 Armed/Recording 时只布尔早退）
#if (IL2CPP || MONO) && !ANDROID && BIE
        PatchEconomy_PurseCounter.TickLate();
#endif
#if !ANDROID && BIE
        PatchDiag_FrameWatch.FlushMoverCensusIfReady();
#endif
    }

    private void Awake() => useGUILayout = false;

    private void OnGUI()
    {
#if !ANDROID
        using var timing = new PatchDiag_FrameWatch.Timing(FrameWatchSection.Gui);
#endif
        if (!_shown)
        {
            KnightStylePanel.SetSectionVisible(false);
            Event ev = Event.current;
#if IL2CPP
            if (!ReferenceEquals(ev, null) && Il2CppFastRead.EventTypeOf(ev) != EventType.Repaint) return;
#else
            if (!ReferenceEquals(ev, null) && ev.type != EventType.Repaint) return;
#endif
#if BIE && !ANDROID
            HudUguiOverlay.TryCaptureSkinFont();
            if (!HudUguiOverlay.IsActive)
#endif
            {
                {
#if !ANDROID && BIE
                    using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Cal);
#endif
                    CalendarHud.Draw();
                }
                {
#if !ANDROID && BIE
                    using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Pop);
#endif
                    PopulationHud.Draw();
                }
            }
#if !ANDROID
            FarmMailboxRuntime.DrawPopups();
#endif
            return;
        }
        GUISkin savedSkin = GUI.skin;
#if IL2CPP
        Color savedColor = Il2CppFastRead.GuiColor;
        Color savedBackground = Il2CppFastRead.GuiBackgroundColor;
        Color savedContent = Il2CppFastRead.GuiContentColor;
        Matrix4x4 savedMatrix = Il2CppFastRead.GuiMatrix;
        bool savedEnabled = Il2CppFastRead.GuiEnabled;
        bool savedChanged = Il2CppFastRead.GuiChanged;
#else
        Color savedColor = GUI.color;
        Color savedBackground = GUI.backgroundColor;
        Color savedContent = GUI.contentColor;
        Matrix4x4 savedMatrix = GUI.matrix;
        bool savedEnabled = GUI.enabled;
        bool savedChanged = GUI.changed;
#endif
        try
        {
            EnsureStyles();
            GUI.skin = _skin;
#if IL2CPP
            Il2CppFastRead.GuiColor = Il2CppFastRead.GuiBackgroundColor = Il2CppFastRead.GuiContentColor = Il2CppFastRead.ColorWhite;
            Il2CppFastRead.GuiEnabled = true;
#else
            GUI.color = GUI.backgroundColor = GUI.contentColor = Color.white;
            GUI.enabled = true;
#endif
            // At 1280x720 this keeps 22px text and a 1232x672 panel; smaller screens scale together, larger ones cap at 1240x940.
#if IL2CPP
            float scale = Il2CppFastRead.MinF(1f, Il2CppFastRead.MinF(Il2CppFastRead.ScreenWidth() / 1120f, Il2CppFastRead.ScreenHeight() / 720f));
            Il2CppFastRead.GuiMatrix = Il2CppFastRead.ScaleMatrix(scale);
            float canvasWidth = Il2CppFastRead.ScreenWidth() / scale;
            float canvasHeight = Il2CppFastRead.ScreenHeight() / scale;
            float width = Il2CppFastRead.MinF(1240f, canvasWidth - 48f);
            float height = Il2CppFastRead.MinF(940f, canvasHeight - 48f);
#else
            float scale = Mathf.Min(1f, Mathf.Min(Screen.width / 1120f, Screen.height / 720f));
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float canvasWidth = Screen.width / scale;
            float canvasHeight = Screen.height / scale;
            float width = Mathf.Min(1240f, canvasWidth - 48f);
            float height = Mathf.Min(940f, canvasHeight - 48f);
#endif
            Rect panel = new Rect((canvasWidth - width) / 2f, (canvasHeight - height) / 2f, width, height);
            GUI.BeginGroup(panel);
            try { DrawPanel(width, height); }
            finally { GUI.EndGroup(); }
        }
        catch (Exception ex)
        {
            // Close instead of erroring on every GUI event; F5 still reopens afterwards.
            // 崩溃取证（实机#4）：本机 HarmonyX 栈修正被系统拒绝（Permission
            // denied），异常 ToString/拼接会触发栈符号化 → SIGSEGV 直接带崩
            // 进程（崩溃报告 RuntimeMethodHandle::GetName/IsConstructor 族）。
            // 因此只记 类型+Message（无栈），保留可观测性且不再放大为闪退。
            _shown = false;
            if (!_faultLogged)
            {
                _faultLogged = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                    "[Panel] OnGUI failed, panel closed: " + ex.GetType().FullName
                    + ": " + ex.Message);
            }
        }
        finally
        {
            GUI.skin = savedSkin;
#if IL2CPP
            Il2CppFastRead.GuiColor = savedColor;
            Il2CppFastRead.GuiBackgroundColor = savedBackground;
            Il2CppFastRead.GuiContentColor = savedContent;
            Il2CppFastRead.GuiMatrix = savedMatrix;
            Il2CppFastRead.GuiEnabled = savedEnabled;
            Il2CppFastRead.GuiChanged = savedChanged;
#else
            GUI.color = savedColor;
            GUI.backgroundColor = savedBackground;
            GUI.contentColor = savedContent;
            GUI.matrix = savedMatrix;
            GUI.enabled = savedEnabled;
            GUI.changed = savedChanged;
#endif
        }
    }

    private static void EnsureStyles()
    {
        if (_styles != null) return;
        // 共享工厂只创建自有资源；GUI.skin 的设置与恢复仍由本类的 OnGUI finally 负责。
        // Create 成功后才一次性提交字段引用，部分失败不会留下半成品缓存。
        ModPanelStyles styles = ModPanelStyles.Create(GUI.skin);
        _styles = styles;
        _skin = styles.Skin;
        _label = styles.Label;
        _title = styles.Title;
        _muted = styles.MutedLabel;
        _value = styles.Value;
        _tab = styles.Tab;
        _activeTab = styles.ActiveTab;
        _button = styles.Button;
        _card = styles.Card;
    }

    private static bool ReadHasHostOverride()
    {
        try { return WorldConfigProfiles.HasHostOverride; }
        catch (Exception) { return false; }
    }

    private static bool IsOnlineClientReadOnly()
    {
        bool hasHostOverride = ReadHasHostOverride();
        bool isOnline = false, hasWorldAuth = true, isClient = false;
        try { (isOnline, hasWorldAuth) = (NetworkBigBoss.IsOnline, NetworkBigBoss.HasWorldAuth); }
        catch (Exception) { }
        try { isClient = ProgramDirector.IsClient; }
        catch (Exception) { }
        return ModPanelPermissionPolicy.IsOnlineClientReadOnly(hasHostOverride, isOnline, hasWorldAuth, isClient);
    }

    private static void DrawPanel(float width, float height)
    {
        const float subtitleTop = 62f;
        const string footer = "修改自动保存  ·  F5 / Ctrl+F10 开关面板  ·  Esc 关闭";
        bool bankVisible = GreekBankScope.IsActive;
        bool hasHostOverride = ReadHasHostOverride();
        bool onlineReadOnly = IsOnlineClientReadOnly();
        string subtitle = ModPanelPermissionPolicy.FormatSubtitle(WorldConfigProfiles.PanelSubtitleText, hasHostOverride, onlineReadOnly);
        float subtitleWidth = width - (bankVisible ? 370f : 120f);
        float subtitleHeight = ModPanelLayout.MeasureTextHeight(_muted, subtitle, subtitleWidth, 28f);
        float footerWidth = width - 52f;
        float footerHeight = ModPanelLayout.MeasureTextHeight(_muted, footer, footerWidth, 28f);
        float footerTop = height - 12f - footerHeight;
        var tabs = new ModPanelLayout.TabGrid(width, subtitleTop + subtitleHeight + 20f, Categories.Length);

        ModPanelControls.DrawPanelSurface(new Rect(0, 0, width, height), _styles);
        GUI.Label(new Rect(24, 18, 520, 42), ModPanelControls.PanelTitle, _title);
        GUI.Label(new Rect(26, subtitleTop, subtitleWidth, subtitleHeight), subtitle, _muted);
        if (bankVisible)
        {
            int stashed = BankAssistantCoordinator.GetStashedCoinsForPanel();
            GUI.Box(new Rect(width - 334, 27, 230, 44),
                stashed < 0 ? "银行 · 未就绪" : "银行 · " + stashed + " 币", _value);
        }
        if (GUI.Button(new Rect(width - 84, 27, 58, 44), ModPanelControls.CloseLabel, _button)) _shown = false;

        for (int i = 0; i < Categories.Length; i++)
        {
            var tab = tabs.TabRect(i);
            if (GUI.Button(new Rect(tab.X, tab.Y, tab.Width, tab.Height),
                    Categories[i], i == _category ? _activeTab : _tab) && _category != i)
            {
                _category = i;
#if IL2CPP
                _scroll = new Vector2(0f, 0f);
#else
                _scroll = Vector2.zero;
#endif
                _measuredContentHeight = 0f;
            }
        }

        float viewHeight = Math.Max(0f, footerTop - 8f - tabs.ViewportTop);
        // 内容高度以 DrawControls 的实测累计为准（估算只作首帧下限）：静态卡片数曾与实际控件
        // 数脱节（弓箭页 5 控件被估成 4），最后一张卡被裁掉且永远滚不到（2026-09-23 玩家反馈）。
        float contentHeight = _measuredContentHeight > 0f ? _measuredContentHeight
            : EstimateCards() * (ModPanelLayout.MinCardHeight + ModPanelLayout.CardGap);
        Rect viewport = new Rect(ModPanelLayout.PanelMargin, tabs.ViewportTop,
            width - 2f * ModPanelLayout.PanelMargin, viewHeight);
#if IL2CPP
        Rect content = new Rect(0, 0, width - 74, Il2CppFastRead.MaxF(viewHeight, contentHeight));
#else
        Rect content = new Rect(0, 0, width - 74, Mathf.Max(viewHeight, contentHeight));
#endif
        _scroll = GUI.BeginScrollView(viewport, _scroll, content, false, true);
        KnightStylePanel.SetSectionVisible(_category == CategoryKnights); // 打开分区时刷新一次（不做实时跟随）
        float drawn;
        try { drawn = DrawControls(content.width); }
        finally { GUI.EndScrollView(); }
        _measuredContentHeight = drawn + 16f;
        GUI.Label(new Rect(26, footerTop, footerWidth, footerHeight), footer, _muted);
    }

    private static float DrawControls(float width)
    {
        float y = 0;
        DrawControls(width, ref y);
        return y;
    }

    // 首帧下限估算（真实高度由实测接管后此项不再决定滚动范围）。
    private static int EstimateCards() => _category switch
    {
#if (IL2CPP || MONO) && !ANDROID && BIE && KTC_GAME_250
        CategoryKingdom => 7,
#else
        CategoryKingdom => 6,
#endif
#if (IL2CPP || MONO) && !ANDROID && BIE
        CategoryPopulation => 5,
#else
        CategoryPopulation => 3,
#endif
        CategoryWorld => 7,
        CategoryCombat => 3,
        CategoryArtefacts => 9,
        CategoryAutoRestock => 13,
        CategoryConvenience => 6,
        CategoryArchers => 3,
        CategoryKnights => 5, // 风格分配区按四张基础卡估算，另加诊断卡。
        CategoryModRoles => 11, // 含招募点与国库状态块。
#if !ANDROID
        CategoryRoleScales => RoleScalePanel.EstimateCards(),
#endif
        _ => 3
    };

    private static void DrawControls(float width, ref float y)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
#if !ANDROID
        bool isLocalVisualCategory = _category == CategoryRoleScales;
#else
        const bool isLocalVisualCategory = false;
#endif
        if (ModPanelPermissionPolicy.ShouldShowBanner(onlineReadOnly, isLocalVisualCategory))
            DrawCard(ref y, width, "联机权限提示", ModPanelPermissionPolicy.HostReadOnlyBadge, ModPanelPermissionPolicy.HostReadOnlyBanner);

        switch (_category)
        {
            case CategoryKingdom:
                Toggle(ref y, width, "启用增强 Mod", ModConfig.Enabled, "关闭玩法修改；面板本身与自动暂停不受此开关影响。");
#if (IL2CPP || MONO) && !ANDROID && BIE && KTC_GAME_250
                Toggle(ref y, width, "物理多线程加速", ModConfig.Physics2DMultithreadingEnabled,
#if MONO
                    "Mac 2.4.7 Mono · 开启 Box2D 多线程与物理迭代调优；关闭恢复原版物理设置。",
#else
                    "Windows 2.5.x · 开启 Box2D 多线程物理优化（大幅提升后期与夜战帧率）；关闭即时恢复原版物理。",
#endif
                    localOnly: true);
#endif
                Toggle(ref y, width, "钱袋无底洞", ModConfig.BottomlessPurseEnabled, "所有世界 · 取消袋内金币/宝石自碰撞，重叠沉底不顶满溢币并降低物理开销；关闭即时恢复原版堆叠。");
                IntegerSlider(ref y, width, "原生宝石箱加成", ModConfig.NativeGemChestBonus,
                    0, ModConfig.MaxNativeGemChestBonus, "颗",
                    "所有世界：开启未开原生宝石箱时额外掉落的钻石数（0关闭）；排除希腊坐骑岛自定义箱与金币箱。");
                SpeedMultiplierSlider(ref y, width);
                Toggle(ref y, width, "快速建造", ModConfig.FastBuild, "建造时生效 · 建筑约 2 秒建成。");
                // 只读状态（issue-86）：外墙耐久倍率由 WallEngineerRuntime 维护，无开关/滑条/人数重算。
                DrawCard(ref y, width, "外墙耐久上限", CalendarHud.FormatWallStatus(WallEngineerRuntime.Status),
                    "10名工匠×2，20名及以上×3；新增耐久需维修填满。");
                break;
            case CategoryPopulation:
                Toggle(ref y, width, "常驻职业与骑士人数", ModConfig.ShowPopulationHud,
                    "单机/主机左上角显示本岛存活人数、六世界骑士和两类弹药数量；客机暂无可靠统计。", localOnly: true);
                IntegerSlider(ref y, width, "乞丐刷新间隔", ModConfig.BeggarSpawnIntervalSeconds, 1, 120, "秒",
                    "约 0.5 秒内应用，重新计时；每次补 1 人。原生回退最短约 6 秒。");
                IntegerSlider(ref y, width, "每座乞丐帐篷上限", ModConfig.BeggarCampCapacity, 1, 20, "人",
                    "仅影响后续补员 · 调低或重新读档都不会删除已有乞丐。");
#if (IL2CPP || MONO) && !ANDROID && BIE
                Toggle(ref y, width, "非北欧工匠 1.5× 移速", ModConfig.NonNorseWorkerSpeedEnabled,
                    "所有世界 · 仅加速普通工匠与埃及莎草纸工匠（带盾带斧北欧工匠保持原速），关闭即时恢复原生移速。");
                Toggle(ref y, width, "北欧持矛平民 1.5× 移速", ModConfig.NorsePeasantSpeedEnabled,
                    "所有世界 · 仅加速北欧持矛平民（普通无矛平民保持原速），关闭即时恢复原生移速。");
#endif
                break;
            case CategoryWorld:
                Toggle(ref y, width, "商站与商队", ModConfig.TradingPostCaravanEnabled,
                    "重建商站、派遣商队赚取金币，并在原址传送门开设集市。");
                Toggle(ref y, width, "国民厅三阶段聚落进化", ModConfig.CitizenSettlementEnabled,
                    "国民厅可升级为村庄与城镇，增加招募容量并开放水井。");
                Toggle(ref y, width, "农牧渔饲养场", ModConfig.FarmPastureEnabled,
                    "单机二级农舍可花费 12 金币建造饲养场和围网鱼塘。");
                Toggle(ref y, width, "本岛详情舆图", ModConfig.IslandMapEnabled,
                    "局内按 Tab，或点击暂停菜单右上角的卷轴。", localOnly: true);
                Toggle(ref y, width, "常驻时间与银行", ModConfig.ShowCalendarHud,
                    "显示总天数、整点、季节进度和银行金币。", localOnly: true);
                FloatSlider(ref y, width, "地图大小", ModConfig.MapSizeMultiplier, 1, 5, false,
                    "新生成岛实际长度倍率，按原生地块取整；已生成岛不变。");
                FloatSlider(ref y, width, "箭塔基底密度", ModConfig.TowerSpotMultiplier, 1, 4, false,
                    "重新载入地图时生效 · 1 倍为原生密度。");
                FloatSlider(ref y, width, "墙基密度", ModConfig.WallSpotMultiplier, 1, 4, false,
                    "重载地图或边界扩张后生效 · 1 倍为原生密度 · 受墙位间距限制可能低于设定值。");
#if KTC_GAME_248 || KTC_GAME_250
                Toggle(ref y, width, "埃及舰队小船", ModConfig.EgyptFleetBoatsEnabled,
                    "仅埃及单机/主机 · 解锁石/铁城墙科技自动配给 2/4 艘希腊战船，单侧通关自动集结威胁侧，举旗可随队协同推进。",
                    blocked: WorldConfigProfiles.IsEgyptOnlyBlocked, blockedBadge: EgyptOnlyBadge);
                Toggle(ref y, width, "埃及举旗强化", ModConfig.EgyptBannerBoostEnabled,
                    "仅埃及 · 5 档神器编队人数扩编（7~12 人），3 组平衡坐骑流派覆盖全部 46 种坐骑，关闭恢复原版。",
                    blocked: WorldConfigProfiles.IsEgyptOnlyBlocked, blockedBadge: EgyptOnlyBadge);
                Toggle(ref y, width, "跨世界坐骑", ModConfig.CrossWorldMountsEnabled,
                    "希腊与埃及单机普通战役 · 在大地图下方的探索岛寻找跨世界坐骑。获取彩虹小马需活动资格。",
                    blocked: WorldConfigProfiles.IsEgyptOrGreeceOnlyBlocked, blockedBadge: EgyptOrGreeceOnlyBadge);
#else
                Toggle(ref y, width, "跨世界坐骑", ModConfig.CrossWorldMountsEnabled,
                    "实验 · 希腊单机普通战役：跨世界坐骑集中在下方新增探索岛；旧岛不追加，彩虹小马新获取需活动资格。",
                    blocked: WorldConfigProfiles.IsGreeceOnlyBlocked);
#endif
                Toggle(ref y, width, "诸葛亮 · 木牛流马", ModConfig.ZhugeKongmingEnabled,
                    "所有原版世界（单机 · 挑战除外）：非主岛草庐三顾茅庐解锁诸葛亮、木牛专田、流马辎重与借东风。关闭仅停用新行为，已解锁保留。");
                Toggle(ref y, width, "传送门网络与灯标", ModConfig.TeleporterNetworkEnabled,
                    "已配对传送门可左右切选全岛任意活跃传送门落地，并显示码头锚标与彩色像素灯笼；未配对门保持原版建门。");
                break;
            case CategoryCombat:
                FloatSlider(ref y, width, "每波怪物数量", ModConfig.EnemyCountMultiplier, 1, 5, false,
                    "后续怪物波次生成时生效。");
                FloatSlider(ref y, width, "怪物时间线推进", ModConfig.EnemyTimelineSpeed, 1, 5, false,
                    "后续进攻计算时生效 · 倍率越高，敌军成长越快。");
                Toggle(ref y, width, "怪物血量两倍", ModConfig.EnemyDoubleHealth,
                    "即时生效 · 敌方怪物等效两倍耐久，不影响普通小怪面具与巨人阶位。");
                Toggle(ref y, width, "普通贪婪狂化膨胀", ModConfig.GreedGrowBossEnabled,
                    "敌方普通贪婪破面具或受到致命伤时，有概率原地变身为巨人。");
                IntegerSlider(ref y, width, "狂化起始日", ModConfig.GreedGrowBossStartDay, 1, 50, "天",
                    "从设定日开始判定，概率在接下来的 40 天线性增长。");
                IntegerSlider(ref y, width, "狂化概率上限", ModConfig.GreedGrowBossMaxChancePercent, 1, 20, "%",
                    "血月概率乘以 1.5，最高 25%。");
                Toggle(ref y, width, "巨臂抛掷怪", ModConfig.GreedHurlerEnabled,
                    "普通夜晚与血月混编，能把身边的小贪婪抛过外墙。");
                IntegerSlider(ref y, width, "抛掷怪起始日", ModConfig.GreedHurlerStartDay, 1, 50, "天",
                    "常规夜晚从设定日开始出现，血月提前 5 天。");
                Toggle(ref y, width, "全生态统一怪物种类", ModConfig.UnifiedBiomeEnemiesEnabled,
                    "所有世界统一出现螃蟹、贪婪骑士与弓手、背偷冠与铁拳大胖子（埃及爬树虫保持专属）。");
                FloatSlider(ref y, width, "坐骑技能冷却", ModConfig.SteedCooldownMultiplier, 0.2f, 1, true,
                    "使用时生效 · 原生冷却因坐骑而异。");
                break;
            case CategoryArtefacts:
                Toggle(ref y, width, "跨世界神器", ModConfig.CrossWorldArtefactsEnabled, CrossWorldArtefactsRuntime.Status);
                FloatSlider(ref y, width, "其他神器冷却", ModConfig.OtherArtefactCooldownMultiplier, 0.2f, 1f, percent: true,
                    "所有世界 · 统一作用于拉神法杖、亡灵书、阿耳忒弥斯之弓、铁匠锤、美杜莎之盾、雷神之锤与海拉之首；使用时生效。");
                FloatSlider(ref y, width, "阿努比斯连枷冷却", ModConfig.FlailOfAnubisCooldownMultiplier,
                    0.2f, 1f, percent: true,
                    "当前 " + (60f * ModConfig.FlailOfAnubisCooldownMultiplier.Value).ToString("0.##") + " 秒 / 原生 60 秒 · 使用时生效。",
                    blocked: WorldConfigProfiles.IsEgyptOnlyBlocked, blockedBadge: EgyptOnlyBadge);
                string summonPrefix = WorldConfigProfiles.IsGreeceActive ? "三头犬 · " : "连枷 · ";
                IntegerSlider(ref y, width, summonPrefix + "阿努比斯战士", ModConfig.FlailOfAnubisWarriorCount, 0, 16, "名",
                    "埃及连枷与希腊三头犬共用，持续 25 秒。希腊召唤需要含埃及 DLC 的版本，设为 0 关闭。",
                    blocked: WorldConfigProfiles.IsEgyptOrGreeceOnlyBlocked, blockedBadge: EgyptOrGreeceOnlyBadge);
                IntegerSlider(ref y, width, summonPrefix + "希腊亡灵小队", ModConfig.FlailOfAnubisGreeceSquadCount, 0, 4, "队",
                    "每队 1 队长 + 4 弓手（当前 " + (ModConfig.FlailOfAnubisGreeceSquadCount.Value * 5)
                    + " 人），边界驻守 60 秒。设为 0 关闭，三头犬的原生首队也不会生成。",
                    blocked: WorldConfigProfiles.IsEgyptOrGreeceOnlyBlocked, blockedBadge: EgyptOrGreeceOnlyBadge);
                IntegerSlider(ref y, width, summonPrefix + "北欧亡灵小队", ModConfig.FlailOfAnubisNorseSquadCount, 0, 4, "队",
                    "每队 1 队长 + 4 弓手（当前 " + (ModConfig.FlailOfAnubisNorseSquadCount.Value * 5)
                    + " 人），跟随君主 30 秒。设为 0 关闭。",
                    blocked: WorldConfigProfiles.IsEgyptOrGreeceOnlyBlocked, blockedBadge: EgyptOrGreeceOnlyBadge);
                FloatSlider(ref y, width, "法杖神器冷却", ModConfig.StaffCooldownMultiplier, 0.2f, 1, true,
                    "当前 " + (30f * ModConfig.StaffCooldownMultiplier.Value).ToString("0.##") + " 秒 / 原生 30 秒 · 使用时生效。",
                    blocked: WorldConfigProfiles.IsGreeceOnlyBlocked);
                Toggle(ref y, width, "法杖轮换头饰", ModConfig.HermesHeadwearEnabled,
                    "新转化按累计 " + ModConfig.HermesHeadwearChancePercent.Value + "% 配额轮流戴44款头饰（30%即每10只3只）；戴头饰免主动选敌，仍可受范围伤害；已有外观保持。",
                    blocked: WorldConfigProfiles.IsGreeceOnlyBlocked);
                DrawHermesPurseRefill(ref y, width);
                break;
            case CategoryAutoRestock:
                RestockControl(ref y, width, "工匠", 0, ModConfig.AutoRestockWorkersEnabled, ModConfig.AutoRestockWorkersTarget);
                RestockControl(ref y, width, "弓箭手", 1, ModConfig.AutoRestockArchersEnabled, ModConfig.AutoRestockArchersTarget);
                RestockControl(ref y, width, "火枪手 · 火枪", 8, ModConfig.AutoRestockMusketeersEnabled, ModConfig.AutoRestockMusketeersTarget);
                SidedRestockControl(ref y, width, "忍者", 2, ModConfig.AutoRestockNinjasEnabled,
                    ModConfig.AutoRestockNinjasLeftTarget, ModConfig.AutoRestockNinjasRightTarget);
                SidedRestockControl(ref y, width, "狂战士", 3, ModConfig.AutoRestockBerserkersEnabled,
                    ModConfig.AutoRestockBerserkersLeftTarget, ModConfig.AutoRestockBerserkersRightTarget);
                RestockControl(ref y, width, "无业村民 · 面包", 4, ModConfig.AutoRestockPeasantsEnabled, ModConfig.AutoRestockPeasantsTarget);
                RestockControl(ref y, width, "农民 · 镰刀", 5, ModConfig.AutoRestockFarmersEnabled, ModConfig.AutoRestockFarmersTarget);
                RestockControl(ref y, width, "埃及卷轴 · 书铺", 9, ModConfig.AutoRestockPapyrusScrollsEnabled, ModConfig.AutoRestockPapyrusScrollsTarget,
                    blocked: WorldConfigProfiles.IsEgyptOnlyBlocked, blockedBadge: EgyptOnlyBadge, minTarget: 1, maxTarget: 10, unitOverride: " 本");
                RestockControl(ref y, width, "铁匠铺 · 大铁剑", 10, ModConfig.AutoRestockForgeSwordsEnabled, ModConfig.AutoRestockForgeSwordsTarget,
                    minTarget: 1, maxTarget: 10, unitOverride: " 把");
                SidedRestockControl(ref y, width, "投石车 · 火药桶", 6, ModConfig.AutoRestockCatapultBarrelsEnabled,
                    ModConfig.AutoRestockCatapultBarrelsLeftTarget, ModConfig.AutoRestockCatapultBarrelsRightTarget);
                SidedRestockControl(ref y, width, "希腊火焰塔 · 弹药", 7, ModConfig.AutoRestockFireTowerAmmoEnabled,
                    ModConfig.AutoRestockFireTowerAmmoLeftTarget, ModConfig.AutoRestockFireTowerAmmoRightTarget, blocked: WorldConfigProfiles.IsGreeceOnlyBlocked);
                TowerRestockToggle(ref y, width, "狂战士隐士塔自动补货", PatchEconomy_AutoRestock.RoleBerserkerTower,
                    ModConfig.AutoRestockBerserkerTowersEnabled);
                TowerRestockToggle(ref y, width, "骑士隐士塔自动补货", PatchEconomy_AutoRestock.RoleKnightTower,
                    ModConfig.AutoRestockKnightTowersEnabled);
                break;
            case CategoryConvenience:
                Toggle(ref y, width, "坐骑无限体力", ModConfig.InfiniteSteedStamina,
                    "所有世界 · 本机控制的坐骑奔跑与滑翔不耗体力；关闭恢复自然消耗，技能冷却不变。");
                Toggle(ref y, width, "长按连续购买", ModConfig.HoldPurchaseEnabled,
                    "所有世界 · 长按后加速；工具店（含标枪店）、火枪店、火药桶、火塔弹药与造船零件可续买，其余≥7金币仅加速当前一笔，松开即停。");
                DenseThicketControl(ref y, width);
                Toggle(ref y, width, "森林快速消退", ModConfig.FastForestRecedeEnabled,
                    "所有世界 · 砍树后的森林消退等待缩至三分之一；关闭后的新消退使用原版速度。");
                Toggle(ref y, width, "宠物与隐士防抓", ModConfig.PetGuardEnabled,
                    "所有世界·单机/主机：怪物不再抓走狗与隐士；开启当刻与每次读档把已被抓走的狗/隐士找回当前岛。关闭恢复原版抓走与赎回路径。");
                Toggle(ref y, width, "自动上门收税", ModConfig.AutoTaxCollectionEnabled,
                    "所有世界·单机：猎人、农夫持币达到容量的75%（向上取整）时，金币变动会触发收税。最多3位税收官上门逐枚收取并顺路连收；白天可去墙外安全区，不收长矛兵/渔夫与骑士护盾币。");
                break;
            case CategoryArchers:
                bool archerReadOnly = IsOnlineClientReadOnly();
                int volleyCount = (int)ArcherControl(ref y, width, "中世纪随从散射", ModConfig.ArcherScatterEnabled,
#if IL2CPP
                    Math.Clamp(ModConfig.ArcherVolleyCount.Value, 1, 3), 1, 3, 1, Math.Clamp(ModConfig.ArcherVolleyCount.Value, 1, 3) + " 支 / 发",
#else
                    Mathf.Clamp(ModConfig.ArcherVolleyCount.Value, 1, 3), 1, 3, 1, Mathf.Clamp(ModConfig.ArcherVolleyCount.Value, 1, 3) + " 支 / 发",
#endif
                    "所有世界 · 仅中世纪骑士的弓箭手随从对敌散射；打猎单发，额外箭淡金色，总数含主箭。");
                float rateMultiplier = ArcherControl(ref y, width, "弓箭手射速", ModConfig.ArcherRateEnabled,
                    ModConfig.ArcherRateMultiplier.Value, 1, 2, 0.25f, ModConfig.ArcherRateMultiplier.Value.ToString("0.##") + " 倍",
                    "所有世界 · 最高 2 倍，关闭恢复原版；不加快移动和游戏时间。");
                if (!archerReadOnly)
                {
                    ModConfig.ArcherVolleyCount.Value = volleyCount;
                    ModConfig.ArcherRateMultiplier.Value = rateMultiplier;
                }
                Toggle(ref y, width, "希腊随从火矢爆发", ModConfig.ArcherImpactEnabled,
                    "随从火矢以半径 0.25、一次 1 点范围伤害替代灼烧；直击不叠加，同轮散射去重。关闭恢复原版。");
                break;
            case CategoryKnights:
                KnightStylePanel.DrawSection(ref y, width, _card, _label, _muted, _value, _button, _activeTab);
                // 临时诊断（issue-79 第一切片）：只 Arm 一次 8 秒只读记录，不修改配置、不改玩法。
                float captureY = DrawCard(ref y, width, "记录附近死地随从（临时）",
                    DeadlandsFollowerCapture.StatusText, DeadlandsFollowerCapture.HelpText);
                if (GUI.Button(new Rect(22, captureY, 220, 31), "开始记录（8秒）", _button))
                    DeadlandsFollowerCapture.ArmFromPanel();
                break;
#if !ANDROID
            case CategoryRoleScales:
                RoleScalePanel.Draw(ref y, width, _styles);
                break;
#endif
            case CategoryModRoles:
                Toggle(ref y, width, "外国雇佣兵", ModConfig.ForeignMercenariesEnabled, "招募五种独立作战佣兵，每种最多两名随船。");
                CrossbowRatioSlider(ref y, width);
                Toggle(ref y, width, "火铳铺", ModConfig.MusketeerEnabled,
                    "所有世界·单机：4金币买枪转职，不上塔；举旗另带最多4名火枪手，白天猎鹿、不伤小动物。关闭保留职业记录。",
                    inlineStatus: MusketeerShop.StatusText);
                Toggle(ref y, width, "英雄驿站", ModConfig.HeroArcherEnabled,
                    "所有世界·单机：投8金币训练地面英雄，不上箭塔；每侧1名，死亡才空位。商店红旗表示占位，关闭保留已购名额。",
                    inlineStatus: HeroShop.StatusText);
                Toggle(ref y, width, "宝石盾卫", ModConfig.HeavyShieldEnabled,
                    "所有世界·单机：4宝石解锁盾模，6金币购买盾具；每岛左右各1席，可各花2宝石扩至2席。驻守本岛，不随船，不自动补货。",
                    inlineStatus: HeavyShieldIdentity.StatusText);
                Toggle(ref y, width, "金币哥布林", ModConfig.CoinCourierEnabled,
                    "所有世界·单机：城堡左投币招募；从国库逐枚取币，传送补给骑士金币槽，遇敌带余币撤回。未接存档时不可招募、不收费；关闭保留身份与钱袋。",
                    inlineStatus: CoinCourierRuntime.StatusText);
                string courierStatus = "招募点：" + CoinCourierShop.StatusText + "\n国库：" + CoinCourierRuntime.TreasuryStatusText;
                float courierStatusWidth = width - 48f;
                float courierStatusHeight = ModPanelLayout.MeasureTextHeight(_muted, courierStatus, courierStatusWidth, 44f);
                GUI.Label(new Rect(24, y, courierStatusWidth, courierStatusHeight), courierStatus, _muted);
                y += courierStatusHeight + 6f;
                IntegerSlider(ref y, width, "哥布林招募价", ModConfig.CoinCourierRecruitPrice, 1, 20, "币",
                    "付款开始即冻结当次价格；改配置不影响进行中的交易。");
                IntegerSlider(ref y, width, "哥布林钱袋容量", ModConfig.CoinCourierPurseCapacity, 1, 40, "币",
                    "调低不裁剪已有余额；回银行只补到目标容量。");
                IntegerSlider(ref y, width, "哥布林每访上限", ModConfig.CoinCourierMaxCoinsPerVisit, 1, 12, "币",
                    "同一骑士每次访问最多补给的枚数，不是钱袋容量。");
                SecondsSlider(ref y, width, "哥布林同骑士间隔", ModConfig.CoinCourierKnightCooldown, 0f, 120f,
                    "同一骑士两次访问的最小间隔（游戏秒）。");
                break;
        }
    }

    private static float ArcherControl(ref float y, float width, string title, ConfigEntry<bool> enabled,
        float value, float min, float max, float step, string display, string help)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
        using var disabled = new BlockedControlScope(onlineReadOnly);
        float controlY = DrawCard(ref y, width, title, onlineReadOnly ? ModPanelPermissionPolicy.HostReadOnlyBadge : display, help);
        if (GUI.Button(new Rect(22, controlY, 104, 31), enabled.Value ? "已开启" : "已关闭",
                enabled.Value ? _activeTab : _button) && !onlineReadOnly) enabled.Value = !enabled.Value;
#if IL2CPP
        if (GUI.Button(new Rect(138, controlY, 34, 31), "−", _button) && !onlineReadOnly) value = Il2CppFastRead.MaxF(min, value - step);
        if (GUI.Button(new Rect(width - 52, controlY, 34, 31), "+", _button) && !onlineReadOnly) value = Il2CppFastRead.MinF(max, value + step);
        EventType type = Il2CppFastRead.EventTypeOf(Event.current);
#else
        if (GUI.Button(new Rect(138, controlY, 34, 31), "−", _button) && !onlineReadOnly) value = Mathf.Max(min, value - step);
        if (GUI.Button(new Rect(width - 52, controlY, 34, 31), "+", _button) && !onlineReadOnly) value = Mathf.Min(max, value + step);
        EventType type = Event.current.type;
#endif
        bool input = type == EventType.MouseDown || type == EventType.MouseDrag || type == EventType.KeyDown;
#if IL2CPP
        bool changed = Il2CppFastRead.GuiChanged;
        Il2CppFastRead.GuiChanged = false;
#else
        bool changed = GUI.changed;
        GUI.changed = false;
#endif
        float raw = GUI.HorizontalSlider(new Rect(188, controlY + 8, width - 258, 28), value, min, max);
#if IL2CPP
        if (!onlineReadOnly && input && Il2CppFastRead.GuiChanged) value = Il2CppFastRead.ClampF((int)MathF.Round(raw / step) * step, min, max);
        Il2CppFastRead.GuiChanged |= changed;
#else
        if (!onlineReadOnly && input && GUI.changed) value = Mathf.Clamp(Mathf.RoundToInt(raw / step) * step, min, max);
        GUI.changed |= changed;
#endif
        return value;
    }

    private static void DenseThicketControl(ref float y, float width)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
        bool cleaning = PatchWorld_OptionalVegetation.IsCleaning;
        bool enabled = ModConfig.DenseThicketsEnabled.Value;
        string status = cleaning ? "额外灌木枯萎中" : (enabled ? "已开启" : "已关闭");
        float controlY = DrawCard(ref y, width, "灌木双倍密度", onlineReadOnly ? ModPanelPermissionPolicy.HostReadOnlyBadge : status,
            "所有世界 · 关闭只清理额外生长的灌木，全部枯萎后才能再次开启。");
#if IL2CPP
        bool wasEnabled = Il2CppFastRead.GuiEnabled;
#else
        bool wasEnabled = GUI.enabled;
#endif
        try
        {
#if IL2CPP
            Il2CppFastRead.GuiEnabled = wasEnabled && !cleaning && !onlineReadOnly;
#else
            GUI.enabled = wasEnabled && !cleaning && !onlineReadOnly;
#endif
            if (GUI.Button(new Rect(22, controlY, 145, 31), cleaning ? "等待枯萎完成" : (enabled ? "关闭" : "开启"),
                    enabled ? _activeTab : _button) && !cleaning && !onlineReadOnly)
                PatchWorld_OptionalVegetation.TrySetDenseThickets(!enabled);
        }
#if IL2CPP
        finally { Il2CppFastRead.GuiEnabled = wasEnabled; }
#else
        finally { GUI.enabled = wasEnabled; }
#endif
    }

    private static void TowerRestockToggle(ref float y, float width, string title, int role, ConfigEntry<bool> config)
    {
        Toggle(ref y, width, title, config, "双倍金库付款 · " + PatchEconomy_AutoRestock.GetSummary(role),
            badge: PatchEconomy_AutoRestock.GetTowerBadge(role));
    }

    private static void RestockControl(ref float y, float width, string title, int role,
        ConfigEntry<bool> enabled, ConfigEntry<int> target, bool blocked = false,
        string blockedBadge = GreeceOnlyBadge, int minTarget = 1, int maxTarget = 200, string unitOverride = null)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
        bool effectiveBlocked = ModPanelPermissionPolicy.IsControlBlocked(blocked, onlineReadOnly, localOnly: false);
        string effectiveBadge = ModPanelPermissionPolicy.ResolveBlockedBadge(blocked, blockedBadge, onlineReadOnly, localOnly: false);
        using var disabled = new BlockedControlScope(effectiveBlocked);
        float controlY = DrawCard(ref y, width, title + "自动补货", effectiveBadge ?? ("目标 " + target.Value + (unitOverride ?? (role == 6 || role == 7 ? " 份" : " 人"))),
            "双倍金库付款 · " + PatchEconomy_AutoRestock.GetSummary(role));
        if (GUI.Button(new Rect(22, controlY, 104, 31), enabled.Value ? "已开启" : "已关闭",
                enabled.Value ? _activeTab : _button) && !effectiveBlocked) enabled.Value = !enabled.Value;
        if (GUI.Button(new Rect(138, controlY, 34, 31), "−", _button) && !effectiveBlocked) target.Value = Math.Max(minTarget, target.Value - 1);
        if (GUI.Button(new Rect(width - 52, controlY, 34, 31), "+", _button) && !effectiveBlocked) target.Value = Math.Min(maxTarget, target.Value + 1);
#if IL2CPP
        EventType eventType = Il2CppFastRead.EventTypeOf(Event.current);
#else
        EventType eventType = Event.current.type;
#endif
        bool input = eventType == EventType.MouseDown || eventType == EventType.MouseDrag || eventType == EventType.KeyDown;
#if IL2CPP
        bool previousChanged = Il2CppFastRead.GuiChanged;
        Il2CppFastRead.GuiChanged = false;
#else
        bool previousChanged = GUI.changed;
        GUI.changed = false;
#endif
        float raw = GUI.HorizontalSlider(new Rect(188, controlY + 8, width - 258, 28), target.Value, minTarget, maxTarget);
#if IL2CPP
        bool interacted = input && Il2CppFastRead.GuiChanged;
        Il2CppFastRead.GuiChanged |= previousChanged;
#else
        bool interacted = input && GUI.changed;
        GUI.changed |= previousChanged;
#endif
        if (interacted && !effectiveBlocked)
        {
#if IL2CPP
            int value = Math.Clamp((int)MathF.Round(raw), minTarget, maxTarget);
#else
            int value = Mathf.Clamp(Mathf.RoundToInt(raw), minTarget, maxTarget);
#endif
            if (value != target.Value) target.Value = value;
        }
    }

    private static GUIStyle _wrappedSidedBadge;

    private static void SidedRestockControl(ref float y, float width, string title, int role,
        ConfigEntry<bool> enabled, ConfigEntry<int> leftTarget, ConfigEntry<int> rightTarget, bool blocked = false)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
        bool effectiveBlocked = ModPanelPermissionPolicy.IsControlBlocked(blocked, onlineReadOnly, localOnly: false);
        using var disabled = new BlockedControlScope(effectiveBlocked);
        const float pad = 16f, gap = 12f;
        float inner = width - 2f * pad;

        title += "自动补货";
        string badge = ModPanelPermissionPolicy.ResolveBlockedBadge(blocked, GreeceOnlyBadge, onlineReadOnly,
            localOnly: false, defaultBadge: "双倍金库付款");
        Vector2 badgeSize = ModPanelLayout.MeasureTextSize(_styles.Value, badge);
        float badgeWidth = ModPanelLayout.BadgeWidth(width, badgeSize.x);
        float titleNaturalWidth = ModPanelLayout.MeasureTextSize(_styles.NarrowLabel, title).x;
        bool inlineBadge = titleNaturalWidth + badgeWidth + gap <= inner && badgeSize.x <= badgeWidth;
        if (!inlineBadge) badgeWidth = Math.Min(inner, Math.Max(badgeWidth, badgeSize.x + gap));
        float titleWidth = inlineBadge ? inner - badgeWidth - gap : inner;
        float titleHeight = ModPanelLayout.MeasureTextHeight(_styles.NarrowLabel, title, titleWidth, 34f);
        GUIStyle badgeStyle = _styles.Value;
        if (badgeSize.x > badgeWidth)
            badgeStyle = _wrappedSidedBadge ??= new GUIStyle(badgeStyle) { wordWrap = true };
        float badgeHeight = ModPanelLayout.MeasureTextHeight(badgeStyle, badge, badgeWidth, 32f);
        float badgeY = y + 10f + (inlineBadge ? 0f : titleHeight + 4f);
        float headerBottom = Math.Max(y + 10f + titleHeight, badgeY + badgeHeight);

        string toggle = enabled.Value ? "已开启" : "已关闭";
        GUIStyle toggleStyle = enabled.Value ? _activeTab : _button;
        float toggleWidth = Math.Min(inner, Math.Max(104f, ModPanelLayout.MeasureTextSize(toggleStyle, toggle).x + gap));
        float toggleHeight = ModPanelLayout.MeasureTextHeight(toggleStyle, toggle, toggleWidth, 31f);
        float toggleY = headerBottom + 7f;
        float wingY = toggleY + toggleHeight + 8f;

        float buttonWidth = Math.Max(34f, Math.Max(ModPanelLayout.MeasureTextSize(_button, "−").x,
            ModPanelLayout.MeasureTextSize(_button, "+").x) + 8f);
        float buttonHeight = Math.Max(ModPanelLayout.MeasureTextHeight(_button, "−", buttonWidth, 31f),
            ModPanelLayout.MeasureTextHeight(_button, "+", buttonWidth, 31f));
        bool columns = inner >= 2f * (2f * buttonWidth + 120f) + gap;
        float wingWidth = columns ? (inner - gap) / 2f : inner;
        string unit = role == 6 || role == 7 ? " 份" : " 人";
        var left = new RestockWing("左翼目标 " + leftTarget.Value + unit,
            PatchEconomy_AutoRestock.GetSummary(role, 0), wingWidth, buttonHeight);
        var right = new RestockWing("右翼目标 " + rightTarget.Value + unit,
            PatchEconomy_AutoRestock.GetSummary(role, 1), wingWidth, buttonHeight);
        float rightY = columns ? wingY : wingY + left.Height + gap;
        float height = Math.Max(wingY + left.Height, rightY + right.Height) - y + 10f;

        GUI.Box(new Rect(0f, y, width, height), GUIContent.none, _card);
        GUI.Label(new Rect(pad, y + 10f, titleWidth, titleHeight), title, _styles.NarrowLabel);
        GUI.Box(new Rect(inlineBadge ? width - pad - badgeWidth : pad, badgeY, badgeWidth, badgeHeight),
            badge, badgeStyle);
        if (GUI.Button(new Rect(pad, toggleY, toggleWidth, toggleHeight), toggle, toggleStyle) && !effectiveBlocked)
            enabled.Value = !enabled.Value;
        DrawRestockWing(pad, wingY, wingWidth, left, leftTarget, buttonWidth, buttonHeight, effectiveBlocked);
        DrawRestockWing(columns ? pad + wingWidth + gap : pad, rightY,
            wingWidth, right, rightTarget, buttonWidth, buttonHeight, effectiveBlocked);
        y += height + ModPanelLayout.CardGap;
    }

    private readonly struct RestockWing
    {
        internal readonly string Title, Summary;
        internal readonly float TitleHeight, SummaryTop, SummaryHeight;
        internal float Height => SummaryTop + SummaryHeight;

        internal RestockWing(string title, string summary, float width, float buttonHeight)
        {
            Title = title;
            Summary = summary;
            TitleHeight = ModPanelLayout.MeasureTextHeight(_styles.NarrowLabel, title, width, 26f);
            SummaryTop = TitleHeight + Math.Max(buttonHeight + 8f, 40f);
            SummaryHeight = ModPanelLayout.MeasureTextHeight(_muted, summary, width, 28f);
        }
    }

    private static void DrawRestockWing(float x, float y, float width, RestockWing wing,
        ConfigEntry<int> target, float buttonWidth, float buttonHeight, bool blocked)
    {
        const float gap = 8f;
        GUI.Label(new Rect(x, y, width, wing.TitleHeight), wing.Title, _styles.NarrowLabel);
        float rowY = y + wing.TitleHeight + 2f;
        buttonWidth = Math.Min(buttonWidth, (width - 2f * gap) / 3f);
        if (GUI.Button(new Rect(x, rowY, buttonWidth, buttonHeight), "−", _button) && !blocked)
            target.Value = Math.Max(0, target.Value - 1);
        if (GUI.Button(new Rect(x + width - buttonWidth, rowY, buttonWidth, buttonHeight), "+", _button) && !blocked)
            target.Value = Math.Min(200, target.Value + 1);

#if IL2CPP
        EventType eventType = Il2CppFastRead.EventTypeOf(Event.current);
        bool previous = Il2CppFastRead.GuiChanged;
        Il2CppFastRead.GuiChanged = false;
#else
        EventType eventType = Event.current.type;
        bool previous = GUI.changed;
        GUI.changed = false;
#endif
        float sliderWidth = width - 2f * (buttonWidth + gap);
        float value = GUI.HorizontalSlider(new Rect(x + buttonWidth + gap, rowY + 8f, sliderWidth, 28f),
            target.Value, 0f, 200f);
#if IL2CPP
        bool changed = Il2CppFastRead.GuiChanged;
        Il2CppFastRead.GuiChanged |= previous;
#else
        bool changed = GUI.changed;
        GUI.changed |= previous;
#endif
        if (changed && !blocked && (eventType == EventType.MouseDown || eventType == EventType.MouseDrag
            || eventType == EventType.KeyDown))
        {
            int next = Math.Clamp((int)MathF.Round(value), 0, 200);
            if (next != target.Value) target.Value = next;
        }
        GUI.Label(new Rect(x, y + wing.SummaryTop, width, wing.SummaryHeight), wing.Summary, _muted);
    }

    private static float DrawCard(ref float y, float width, string title, string value, string help, string inlineStatus = null)
        => ModPanelLayout.DrawWideCard(ref y, width, title, value, help, _styles, inlineStatus);

    private const string GreeceOnlyBadge = "仅希腊可用";
    private const string EgyptOnlyBadge = "仅埃及可用";
    private const string EgyptOrGreeceOnlyBadge = "仅埃及/希腊可用";

    private readonly struct BlockedControlScope : IDisposable
    {
        private readonly bool _blocked, _previousEnabled;

        internal BlockedControlScope(bool blocked)
        {
            _blocked = blocked;
            _previousEnabled = false;
            if (!blocked) return;
#if IL2CPP
            _previousEnabled = Il2CppFastRead.GuiEnabled;
            Il2CppFastRead.GuiEnabled = false;
#else
            _previousEnabled = GUI.enabled;
            GUI.enabled = false;
#endif
        }

        public void Dispose()
        {
            if (!_blocked) return;
#if IL2CPP
            Il2CppFastRead.GuiEnabled = _previousEnabled;
#else
            GUI.enabled = _previousEnabled;
#endif
        }
    }

    private static void DrawHermesPurseRefill(ref float y, float width)
    {
        bool blocked = WorldConfigProfiles.IsGreeceOnlyBlocked;
        bool onlineReadOnly = IsOnlineClientReadOnly();
        bool effectiveBlocked = ModPanelPermissionPolicy.IsControlBlocked(blocked, onlineReadOnly, localOnly: false);
        string effectiveBadge = ModPanelPermissionPolicy.ResolveBlockedBadge(blocked, GreeceOnlyBadge, onlineReadOnly, localOnly: false);
        using var disabled = new BlockedControlScope(effectiveBlocked);
        float controlY = DrawCard(ref y, width, "补齐赫尔墨斯灵魂",
            effectiveBadge ?? PatchWorld_HermesShadeFallback.GetPurseRefillLabel(),
            "仅希腊单机/主机 · 交付前一键将钱袋内灵魂补齐至所需数量（最多7颗），防丢失卡关。");
        if (GUI.Button(new Rect(22, controlY, 156, 31), "点击补齐灵魂", _button) && !effectiveBlocked)
            PatchWorld_HermesShadeFallback.RefillPurseShades();
    }

    private static void Toggle(ref float y, float width, string title, ConfigEntry<bool> config, string help,
        bool blocked = false, string blockedBadge = GreeceOnlyBadge, string inlineStatus = null, string badge = null,
        bool localOnly = false)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
        bool effectiveBlocked = ModPanelPermissionPolicy.IsControlBlocked(blocked, onlineReadOnly, localOnly);
        string effectiveBadge = ModPanelPermissionPolicy.ResolveBlockedBadge(blocked, blockedBadge, onlineReadOnly, localOnly, badge);
        using var disabled = new BlockedControlScope(effectiveBlocked);
        float controlY = DrawCard(ref y, width, title, effectiveBadge ?? (config.Value ? "已开启" : "已关闭"), help, inlineStatus);
        if (GUI.Button(new Rect(22, controlY, 156, 31), config.Value ? "点击关闭" : "点击开启",
                config.Value ? _activeTab : _button) && !effectiveBlocked)
            config.Value = !config.Value;
    }

    private static void IntegerSlider(ref float y, float width, string title, ConfigEntry<int> config,
        int min, int max, string unit, string help, bool blocked = false, string blockedBadge = GreeceOnlyBadge,
        bool localOnly = false)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
        bool effectiveBlocked = ModPanelPermissionPolicy.IsControlBlocked(blocked, onlineReadOnly, localOnly);
        string effectiveBadge = ModPanelPermissionPolicy.ResolveBlockedBadge(blocked, blockedBadge, onlineReadOnly, localOnly);
        using var disabled = new BlockedControlScope(effectiveBlocked);
        float controlY = DrawCard(ref y, width, title, effectiveBadge ?? (config.Value + " " + unit), help);
        float raw = Slider(controlY, width, config.Value, min, max, min + unit, max + unit, out bool interacted);
#if IL2CPP
        if (!effectiveBlocked && interacted && !Il2CppFastRead.ApproximatelyF(raw, config.Value))
#else
        if (!effectiveBlocked && interacted && !Mathf.Approximately(raw, config.Value))
#endif
        {
#if IL2CPP
            int next = Math.Clamp((int)MathF.Round(raw), min, max);
#else
            int next = Mathf.Clamp(Mathf.RoundToInt(raw), min, max);
#endif
            if (next != config.Value) config.Value = next;
        }
    }

    private static void CrossbowRatioSlider(ref float y, float width)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
        using var disabled = new BlockedControlScope(onlineReadOnly);
        ConfigEntry<float> config = ModConfig.CrossbowRecruitmentRatio;
        float current = CrossbowRatioPolicy.Normalize(config.Value);
        float controlY = DrawCard(ref y, width, "普通弩手招募比例",
            onlineReadOnly ? ModPanelPermissionPolicy.HostReadOnlyBadge : CrossbowRatioPolicy.Percent(current) + "%",
            "新捡弓立即生效；已有单位下次读档重算。弩手不参与骑士/举旗补员，已有队员不改；联机双方请使用相同比例。");
        float raw = Slider(controlY, width, current, .25f, 1f, "25%", "100%", out bool interacted);
        if (!onlineReadOnly && interacted)
        {
            float next = CrossbowRatioPolicy.SnapSlider(raw);
            if (next != config.Value) config.Value = next;
        }
    }

    private static void FloatSlider(ref float y, float width, string title, ConfigEntry<float> config,
        float min, float max, bool percent, string help, bool blocked = false, string blockedBadge = GreeceOnlyBadge,
        bool localOnly = false)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
        bool effectiveBlocked = ModPanelPermissionPolicy.IsControlBlocked(blocked, onlineReadOnly, localOnly);
        string effectiveBadge = ModPanelPermissionPolicy.ResolveBlockedBadge(blocked, blockedBadge, onlineReadOnly, localOnly);
        using var disabled = new BlockedControlScope(effectiveBlocked);
        string value = percent ? PercentText(config.Value) : config.Value.ToString("0.##") + " 倍";
        float controlY = DrawCard(ref y, width, title, effectiveBadge ?? value, help);
        float raw = Slider(controlY, width, config.Value, min, max,
            percent ? PercentText(min) : min + "倍", percent ? PercentText(max) : max + "倍", out bool interacted);
        // In particular, the existing 0.375 CD remains untouched on open/Layout/Repaint.
#if IL2CPP
        if (!effectiveBlocked && interacted && !Il2CppFastRead.ApproximatelyF(raw, config.Value))
#else
        if (!effectiveBlocked && interacted && !Mathf.Approximately(raw, config.Value))
#endif
        {
#if IL2CPP
            float next = Il2CppFastRead.ClampF(MathF.Round(raw * 20f) / 20f, min, max);
#else
            float next = Mathf.Clamp(Mathf.Round(raw * 20f) / 20f, min, max);
#endif
#if IL2CPP
            if (!Il2CppFastRead.ApproximatelyF(next, config.Value)) config.Value = next;
#else
            if (!Mathf.Approximately(next, config.Value)) config.Value = next;
#endif
        }
    }

    private static void SecondsSlider(ref float y, float width, string title, ConfigEntry<float> config,
        float min, float max, string help)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
        using var disabled = new BlockedControlScope(onlineReadOnly);
        float controlY = DrawCard(ref y, width, title,
            onlineReadOnly ? ModPanelPermissionPolicy.HostReadOnlyBadge : config.Value.ToString("0.#") + " 秒", help);
        float raw = Slider(controlY, width, config.Value, min, max,
            min.ToString("0.#") + "秒", max.ToString("0.#") + "秒", out bool interacted);
#if IL2CPP
        if (!onlineReadOnly && interacted && !Il2CppFastRead.ApproximatelyF(raw, config.Value))
#else
        if (!onlineReadOnly && interacted && !Mathf.Approximately(raw, config.Value))
#endif
        {
#if IL2CPP
            float next = Il2CppFastRead.ClampF(MathF.Round(raw * 2f) / 2f, min, max);   // 0.5 秒步进
#else
            float next = Mathf.Clamp(Mathf.Round(raw * 2f) / 2f, min, max);   // 0.5 秒步进
#endif
#if IL2CPP
            if (!Il2CppFastRead.ApproximatelyF(next, config.Value)) config.Value = next;
#else
            if (!Mathf.Approximately(next, config.Value)) config.Value = next;
#endif
        }
    }

    private static void SpeedMultiplierSlider(ref float y, float width)
    {
        bool onlineReadOnly = IsOnlineClientReadOnly();
        using var disabled = new BlockedControlScope(onlineReadOnly);
        ConfigEntry<float> config = ModConfig.SpeedMultiplier;
        float current = PlayerSpeedPolicy.Sanitize(config.Value);
        float controlY = DrawCard(ref y, width, "君主移动速度",
            onlineReadOnly ? ModPanelPermissionPolicy.HostReadOnlyBadge : PlayerSpeedPolicy.FormatDisplay(current),
            "移动时生效（0.5 倍步进）。");
        float raw = Slider(controlY, width, current,
            PlayerSpeedPolicy.MinMultiplier, PlayerSpeedPolicy.MaxMultiplier,
            "1.0倍", "5.0倍", out bool interacted);
        if (!onlineReadOnly && interacted)
        {
            float next = PlayerSpeedPolicy.SnapSlider(raw);
            if (!next.Equals(config.Value)) config.Value = next;
        }
    }

    private static float Slider(float controlY, float width, float value, float min, float max,
        string minText, string maxText, out bool interacted)
    {
        float minWidth = Math.Max(76f, MathF.Ceiling(ModPanelLayout.MeasureTextSize(_muted, minText).x + 4f));
        float maxWidth = Math.Max(76f, MathF.Ceiling(ModPanelLayout.MeasureTextSize(_muted, maxText).x + 4f));
        GUI.Label(new Rect(18, controlY - 1, minWidth, 30), minText, _muted);
        GUI.Label(new Rect(width - 9 - maxWidth, controlY - 1, maxWidth, 30), maxText, _muted);
#if IL2CPP
        EventType eventType = Il2CppFastRead.EventTypeOf(Event.current);
#else
        EventType eventType = Event.current.type;
#endif
        bool input = eventType == EventType.MouseDown || eventType == EventType.MouseDrag
            || eventType == EventType.KeyDown;
#if IL2CPP
        bool previousChanged = Il2CppFastRead.GuiChanged;
        Il2CppFastRead.GuiChanged = false;
#else
        bool previousChanged = GUI.changed;
        GUI.changed = false;
#endif
        float sliderX = 20f + minWidth;
        float result = GUI.HorizontalSlider(new Rect(sliderX, controlY + 8, width - 24f - maxWidth - sliderX, 28), value, min, max);
#if IL2CPP
        interacted = input && Il2CppFastRead.GuiChanged;
        Il2CppFastRead.GuiChanged |= previousChanged;
#else
        interacted = input && GUI.changed;
        GUI.changed |= previousChanged;
#endif
        return result;
    }

    private static string PercentText(float multiplier) => (multiplier * 100f).ToString("0.#") + "%";
}
