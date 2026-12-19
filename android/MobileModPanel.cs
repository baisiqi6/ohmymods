using System;
using System.Collections.Generic;
using UnityEngine;
using KingdomEnhancedMod;

namespace OhMyMods.AndroidProbe;

/// <summary>
/// 公共面板容器（Issue #144）：固定外框 + 唯一 hotControl 手势 + 内容视口滚动 + 中文导航。
///
/// Root ProbeTicker 只调用 Draw(FloatLayout) / CancelGesture() / Dispose()；浮球事件先于面板
/// 捕获（本类只处理 hotControl==0 且未落在浮球触控方内的 MouseDown）。各菜单与
/// MobilePopulation 只做 presentation，经 Toggle/Step/Info 这一条公共路径登记 tap rect 并绘制。
///
/// 交互契约：
/// - 卡片不使用 GUI.Button，也不抢 hotControl；固定导航/关闭同手势但不滚动。
/// - 手势与滚动状态由 PanelGesture 单点持有：任意方向位移达到 14*Scale 后 sticky Moved，
///   拖回原点/水平移动也零动作；End 先按实际抬手位置归账；release 与按下同一 tap rect 且
///   未 Moved 才恰好触发一次动作。滚轮/拖拽/帧末收束共用同一 ScrollY。
/// - 外框、chrome、内容都在 BeginGroup(panelRect) 内绘制（chrome 用 local 0,0,w,h；内容再嵌
///   viewport 减 panelOrigin 的 localRect），字形/命中外框不伸出；行 tap rect 由 physical
///   viewport 算成 absolute 并与外框/视口求交，Draw 与 Hit 一份几何；ProcessEvent 在所有
///   GroupEnd 之后只读 physical 鼠标坐标。
/// - viewport 几何变化时（内容尺寸/安全区变化）先释放旧的自有 hotControl 再重取 control id。
/// - 折叠/换页只取消本面板手势（CancelGesture 是清自有 scroll/capture 的唯一责任），不调用
///   Root 的整体 Cancel/FloatInput.Reset；held TouchClaims 由 FloatInput 按 Ended 自然释放。
///   Draw 异常不在此吞掉，由 Root 唯一的 renderFailed/cancel/Hide 处理；本类只保证自有皮肤
///   与 Group 在 finally 恢复。不触碰 GUI.matrix/enabled/depth。
/// </summary>
internal sealed class MobileModPanel
{
    internal const string GreeceOnlyBadge = "仅希腊可用";
    internal const string EgyptOnlyBadge = "仅埃及可用";
    internal const string EgyptOrGreeceOnlyBadge = "仅埃及/希腊可用";

    private const int PanelControlHint = 0x4F4D5041;
    private const float WheelStep = 24f; // 每格滚动量（乘以当前 Scale）

    private static readonly string[] NavLabels = { "主页", "玩家", "世界", "职业", "经济", "植被", "生成", "人口", "体型" };
    private static readonly Action CalendarToggle = MobileCalendar.Toggle;
    private static readonly Action PopulationHudToggle = MobilePopulation.ToggleShowPopulationHud;
    private static readonly Action LanDirectConnectToggle = ModConfig.ToggleLanDirectConnect;

    private readonly List<Hit> hits = new();
    private readonly PanelGesture gesture = new();
    private readonly Action[] chips;
    private readonly Action closeAction;

    private ModPanelStyles styles;
    private FloatLayout layout;
    private Rect panelRect;
    private Rect viewport;
    private int ownControlId;
    private Action pressedScalePageAction;
    private float cursor;
    private float scrollMax;
    private float rowWidth;
    private float rowScale = 1f;
    private float appliedScale = -1f;
    private bool disposed;

    internal MobileModPanel()
    {
        chips = new Action[] { ShowRoot, ShowPlayer, ShowWorld, ShowProfession, ShowEconomy,
            ShowVegetation, ShowGeneration, ShowPopulation, ShowRoleScale };
        closeAction = Close;
    }

    private struct Hit
    {
        internal Rect Rect;
        internal Action Action;
    }

    internal void Draw(FloatLayout current)
    {
        if (disposed) return;
        layout = current;
        if (current == null || !current.Expanded)
        {
            KnightStylePanel.SetSectionVisible(false);
            return;
        }
        Event e = Event.current;
        if (e == null) return;
        if (styles == null) styles = ModPanelStyles.Create(GUI.skin);
        if (appliedScale != current.Scale)
        {
            styles.SetScale(current.Scale);
            appliedScale = current.Scale;
        }
        var nextViewport = new Rect(current.ContentX, current.ContentY, current.ContentWidth, current.ContentHeight);
        if (nextViewport != viewport && gesture.Captured) CancelGesture();
        viewport = nextViewport;
        panelRect = new Rect(current.PanelX, current.PanelY, current.PanelWidth, current.PanelHeight);
        ownControlId = GUIUtility.GetControlID(PanelControlHint, FocusType.Passive, panelRect);
        hits.Clear();
        cursor = 0f;
        rowWidth = current.ContentWidth;
        rowScale = current.Scale;
        GUISkin entrySkin = GUI.skin;
        GUI.skin = styles.Skin;
        try
        {
            GUI.BeginGroup(panelRect);
            try
            {
                DrawChrome(panelRect.width, panelRect.height);
                KnightStylePanel.SetSectionVisible(current.ProfessionPage);
                if (CanShowContent)
                {
                    var contentGroup = new Rect(viewport.x - panelRect.x, viewport.y - panelRect.y, viewport.width, viewport.height);
                    GUI.BeginGroup(contentGroup);
                    try { DrawPage(); }
                    finally { GUI.EndGroup(); }
                }
            }
            finally { GUI.EndGroup(); }
        }
        finally
        {
            GUI.skin = entrySkin;
        }
        scrollMax = current.ScrollMax(cursor);
        gesture.ClampToMax(scrollMax);
        ProcessEvent(current, e);
    }

    /// <summary>Root 整体 Cancel/浮球折叠路径：取消自有手势并清滚动（不清别人 hotControl）。</summary>
    internal void CancelGesture()
    {
        pressedScalePageAction = null;
        gesture.Cancel();
        gesture.ResetScroll();
        if (ownControlId != 0 && GUIUtility.hotControl == ownControlId) GUIUtility.hotControl = 0;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        KnightStylePanel.SetSectionVisible(false);
        gesture.Cancel();
        pressedScalePageAction = null;
        hits.Clear();
        ModPanelStyles owned = styles;
        styles = null;
        if (owned != null) owned.Dispose();
    }

    // ---- 菜单呈现 API：一条公共路径登记 tap rect 并绘制 ----

    /// <summary>开关行：值文案 已开启/已关闭。</summary>
    internal void Toggle(string title, bool value, string help, Action action,
        bool blocked = false, string blockedBadge = GreeceOnlyBadge)
        => Row(title, value ? "已开启" : "已关闭", help, true, value, action,
            blocked: blocked, blockedBadge: blockedBadge);

    /// <summary>档位行：右侧显示当前档位文案，点按调用一次现有 Cycle*/Toggle*。</summary>
    internal void Step(string title, string value, string help, Action action,
        bool blocked = false, string blockedBadge = GreeceOnlyBadge)
        => Row(title, value, help, true, false, action, blocked: blocked, blockedBadge: blockedBadge);

    /// <summary>整数数量：复用一行卡片和触屏手势，两个 48*scale 控件分别减少/增加。</summary>
    internal void Quantity(string title, int value, string help, Action decrement, Action increment,
        bool blocked = false, string blockedBadge = GreeceOnlyBadge)
        => Row(title, value.ToString(System.Globalization.CultureInfo.InvariantCulture), help,
            true, false, increment, decrement, blocked, blockedBadge);

    internal void ScaleRow(string title, string valueText, string help, bool isCustom,
        Action decrement, Action increment, Action reset)
    {
        var metrics = ModPanelControls.MeasureRow(rowWidth, title, valueText, help, true, styles, rowScale, 184f, 48f);
        float height = ModPanelControls.RowHeight(metrics);
        float localY = cursor - gesture.ScrollY;
        var clip = new Rect(0f, 0f, viewport.width, viewport.height);
        ModPanelControls.DrawRow(0f, localY, rowWidth, height, title, "", help, true, false, metrics, styles,
            viewport.position, clip);

        Rect valueRect = ModPanelControls.RowValueRect(0f, localY, rowWidth, metrics);
        float buttonWidth = Mathf.Min(48f * rowScale, valueRect.width / 3f);
        var minus = new Rect(valueRect.x, valueRect.y, buttonWidth, valueRect.height);
        var value = new Rect(minus.xMax, valueRect.y, valueRect.width - 2f * buttonWidth, valueRect.height);
        var plus = new Rect(value.xMax, valueRect.y, buttonWidth, valueRect.height);
        ModPanelControls.DrawControl(minus, "−", styles.Button, styles.CardTexture, viewport.position, clip);
        ModPanelControls.DrawControl(value, valueText, isCustom ? styles.ValueOn : styles.Value,
            isCustom ? styles.GoldTexture : styles.BackTexture, viewport.position, clip);
        ModPanelControls.DrawControl(plus, "+", styles.Button, styles.CardTexture, viewport.position, clip);
        ContentHit(minus, decrement);
        ContentHit(value, reset);
        ContentHit(plus, increment);
        cursor += height + ModPanelControls.RowGap * rowScale;
    }

    /// <summary>只读行（人口等）：无 tap rect。</summary>
    internal void Info(string title, string value, string help)
        => Row(title, value, help, false, false, null);

    private void Row(string title, string value, string help, bool interactive, bool valueOn, Action action,
        Action decrease = null, bool blocked = false, string blockedBadge = GreeceOnlyBadge)
    {
        if (blocked)
        {
            value = string.IsNullOrEmpty(blockedBadge) ? GreeceOnlyBadge : blockedBadge;
            interactive = false;
            valueOn = false;
            action = null;
            decrease = null;
        }
        bool quantity = decrease != null;
        var metrics = ModPanelControls.MeasureRow(rowWidth, title, value, help, interactive, styles, rowScale,
            quantity ? 144f : 0f, quantity ? 48f : 0f);
        float height = ModPanelControls.RowHeight(metrics);
        float localY = cursor - gesture.ScrollY;
        if (interactive && !quantity) ContentHit(new Rect(0f, localY, rowWidth, height), action);
        Rect clip = new Rect(0f, 0f, viewport.width, viewport.height);
        Color previousColor = blocked ? GUI.color : default;
        try
        {
            if (blocked)
            {
                var muted = previousColor;
                muted.a *= 0.62f;
                GUI.color = muted;
            }
            ModPanelControls.DrawRow(0f, localY, rowWidth, height, title, value, help, interactive, valueOn, metrics, styles,
                viewport.position, clip);
        }
        finally
        {
            if (blocked) GUI.color = previousColor;
        }
        if (quantity)
        {
            Rect valueRect = ModPanelControls.RowValueRect(0f, localY, rowWidth, metrics);
            float buttonWidth = Mathf.Min(48f * rowScale, valueRect.width / 3f);
            Rect minus = new Rect(valueRect.x, valueRect.y, buttonWidth, valueRect.height);
            Rect plus = new Rect(valueRect.xMax - buttonWidth, valueRect.y, buttonWidth, valueRect.height);
            ModPanelControls.DrawControl(minus, "−", styles.Button, styles.CardTexture, viewport.position, clip);
            ModPanelControls.DrawControl(plus, "+", styles.Button, styles.CardTexture, viewport.position, clip);
            ContentHit(minus, decrease);
            ContentHit(plus, action);
        }
        cursor += height + ModPanelControls.RowGap * rowScale;
    }

    private void ContentHit(Rect local, Action action)
    {
        if (action == null) return;
        Rect tap = ImGuiCompat.IntersectRect(new Rect(viewport.x + local.x, viewport.y + local.y,
            local.width, local.height), viewport);
        if (tap.width > 0f && tap.height > 0f) hits.Add(new Hit { Rect = tap, Action = action });
    }

    private bool CanShowContent => viewport.width > 0f && viewport.height > 0f && rowWidth > 0f;

    // ---- 面板 chrome（固定，不滚动；local 坐标绘制，hit 换 screen 后裁到外框）----

    private void DrawChrome(float width, float height)
    {
        float scale = rowScale;
        float pad = 12f * scale;
        ModPanelControls.DrawPanelSurface(new Rect(0f, 0f, width, height), styles,
            panelRect.position, new Rect(0f, 0f, width, height));
        var closeSize = ModPanelStyles.MeasureSize(styles.Button, new GUIContent(ModPanelControls.CloseLabel));
        float closeWidth = Mathf.Max(56f * scale, closeSize.x);
        float closeHeight = Mathf.Max(34f * scale, closeSize.y);
        var closeRect = new Rect(width - pad - closeWidth, 8f * scale, closeWidth, closeHeight);
        float titleWidth = Mathf.Max(0f, closeRect.x - 6f * scale - pad);
        if (titleWidth > 8f * scale)
            GUI.Label(new Rect(pad, 6f * scale, titleWidth, 40f * scale),
                Ellipsize(styles.CompactTitle, ModPanelControls.PanelTitle, titleWidth), styles.CompactTitle);
        ChromeButton(closeRect, ModPanelControls.CloseLabel, styles.Button, closeAction);
        if (!CanShowContent) return;
        bool root = !(layout.PlayerPage || layout.WorldPage || layout.ProfessionPage || layout.EconomyPage
            || layout.VegetationPage || layout.GenerationPage || layout.PopulationPage || layout.RoleScalePage);
        int rows = layout.NavRows;
        int cols = rows == 2 ? (NavLabels.Length + 1) / 2 : NavLabels.Length;
        float gap = 6f * scale;
        float rowHeight = 42f * scale;
        float rowGap = 6f * scale;
        float navY = 52f * scale;
        float chipWidth = (width - pad * 2f - gap * (cols - 1)) / cols;
        if (chipWidth <= 1f) return;
        for (int i = 0; i < NavLabels.Length; i++)
        {
            int row = i / cols;
            int col = i % cols;
            bool active = i switch
            {
                0 => root,
                1 => layout.PlayerPage,
                2 => layout.WorldPage,
                3 => layout.ProfessionPage,
                4 => layout.EconomyPage,
                5 => layout.VegetationPage,
                6 => layout.GenerationPage,
                7 => layout.PopulationPage,
                8 => layout.RoleScalePage,
                _ => false
            };
            GUIStyle style = active ? styles.NavActiveTab : styles.NavTab;
            ChromeButton(new Rect(pad + col * (chipWidth + gap), navY + row * (rowHeight + rowGap), chipWidth, rowHeight),
                Ellipsize(style, NavLabels[i], chipWidth), style, chips[i]);
        }
    }

    private void ChromeButton(Rect local, string label, GUIStyle style, Action action)
    {
        // 公共控件：纯色底（active 导航金、其余卡片底）+ native 文字；hit 与视觉同用 ImGuiCompat.IntersectRect。
        ModPanelControls.DrawControl(local, label, style,
            style == styles.NavActiveTab ? styles.GoldTexture : styles.CardTexture,
            panelRect.position, new Rect(0f, 0f, panelRect.width, panelRect.height));
        var screen = new Rect(panelRect.x + local.x, panelRect.y + local.y, local.width, local.height);
        Rect clipped = ImGuiCompat.IntersectRect(screen, panelRect);
        if (clipped.width > 0f && clipped.height > 0f) hits.Add(new Hit { Rect = clipped, Action = action });
    }

    // ---- 内容页 ----

    private void DrawPage()
    {
        if (layout.RoleScalePage) { MobileRoleScaleMenu.Draw(this); return; }
        if (layout.PopulationPage) { MobilePopulation.Draw(this, rowWidth, rowScale); return; }
        if (layout.PlayerPage) { MobilePlayerMenu.Draw(this, rowWidth, rowScale); return; }
        if (layout.VegetationPage) { MobileVegetationMenu.Draw(this, rowWidth, rowScale); return; }
        if (layout.ProfessionPage) { MobileProfessionMenu.Draw(this, rowWidth, rowScale); return; }
        if (layout.EconomyPage) { MobileEconomyMenu.Draw(this, rowWidth, rowScale); return; }
        if (layout.WorldPage) { MobileWorldMenu.Draw(this, rowWidth, rowScale); return; }
        if (layout.GenerationPage) { MobileGenerationMenu.Draw(this, rowWidth, rowScale); return; }
        DrawRoot();
    }

    private static void ExportDiagnosticsAction() => MobileDiagnostics.RequestExport();

    private void DrawRoot()
    {
        Info("分世界配置档案", WorldConfigProfiles.PanelSubtitleText, "进入中世纪/幕府/死地/北境/希腊/埃及会自动切换并独立保存该世界配置；退回主菜单后恢复全局默认。");
        Toggle("常驻时间与季节", ModConfig.CalendarEnabled.Value, "顶部显示总天数、整点与季节进度。", CalendarToggle);
        Info("日历状态", MobileCalendar.PanelText, "");
        Step("一键导出诊断包", MobileDiagnostics.ButtonLabel, MobileDiagnostics.ExportHelp, ExportDiagnosticsAction);
        Info("诊断状态", MobileDiagnostics.StatusSummary, "");
        Toggle("常驻职业与骑士人数", ModConfig.ShowPopulationHud.Value, MobilePopulation.HudHelp, PopulationHudToggle);
        Toggle("局域网 IP 直连联机（实验性）", ModConfig.LanDirectConnectEnabled.Value,
            "默认关闭。开启后在暂停→多人模式显示原生 IP 直连（UDP 37200，限同版本 Android 互连）；不启用邻近搜索。",
            LanDirectConnectToggle);
        if (ModConfig.LanDirectConnectEnabled.Value)
            Info("局域网联机状态", AndroidLanDirectConnect.StatusSummary, AndroidLanDirectConnect.StatusHelp);
    }

    // ---- 事件（唯一 hotControl 手势；GroupEnd 之后只读 physical 鼠标坐标）----

    private void ProcessEvent(FloatLayout current, Event e)
    {
        Vector2 point = e.mousePosition;
        switch (e.type)
        {
            case EventType.MouseDown:
                if (e.button != 0 || GUIUtility.hotControl != 0 || !current.HitPanelBody(point.x, point.y)) break;
                int pressed = TryHit(point);
                if (gesture.Begin(point.x, point.y, pressed, viewport.Contains(point), 14f * current.Scale))
                {
                    pressedScalePageAction = current.RoleScalePage && pressed >= 0 ? hits[pressed].Action : null;
                    GUIUtility.hotControl = ownControlId;
                    e.Use();
                }
                break;
            case EventType.MouseDrag:
                if (GUIUtility.hotControl != ownControlId || !gesture.Captured) break;
                gesture.Move(point.x, point.y, scrollMax);
                e.Use();
                break;
            case EventType.MouseUp:
                if (GUIUtility.hotControl != ownControlId || !gesture.Captured) break;
                int action = gesture.End(point.x, point.y, TryHit(point), scrollMax);
                GUIUtility.hotControl = 0;
                e.Use();
                Action release = action >= 0 && action < hits.Count ? hits[action].Action : null;
                // Counts can change which rows are visible between press and release.
                bool invoke = !current.RoleScalePage || release == pressedScalePageAction;
                pressedScalePageAction = null;
                if (invoke) release?.Invoke();
                break;
            case EventType.ScrollWheel:
                if (e.delta.y == 0f || !viewport.Contains(point)) break;
                gesture.Wheel(-e.delta.y * WheelStep * current.Scale, scrollMax);
                e.Use();
                break;
        }
    }

    private int TryHit(Vector2 point)
    {
        for (int i = hits.Count - 1; i >= 0; i--)
            if (hits[i].Rect.Contains(point)) return i;
        return -1;
    }

    // ---- 导航/折叠动作（只作用于本面板状态；CancelGesture 清自有 scroll/capture）----

    private void ShowRoot() => SetPage(0);
    private void ShowPlayer() => SetPage(1);
    private void ShowWorld() => SetPage(2);
    private void ShowProfession() => SetPage(3);
    private void ShowEconomy() => SetPage(4);
    private void ShowVegetation() => SetPage(5);
    private void ShowGeneration() => SetPage(6);
    private void ShowPopulation() => SetPage(7);
    private void ShowRoleScale() => SetPage(8);

    private void SetPage(int page)
    {
        FloatLayout current = layout;
        if (current == null) return;
        current.PlayerPage = page == 1;
        current.WorldPage = page == 2;
        current.ProfessionPage = page == 3;
        current.EconomyPage = page == 4;
        current.VegetationPage = page == 5;
        current.GenerationPage = page == 6;
        current.PopulationPage = page == 7;
        current.RoleScalePage = page == 8;
        CancelGesture();
    }

    private void Close()
    {
        FloatLayout current = layout;
        if (current != null) current.Expanded = false;
        CancelGesture();
    }


    private static string Ellipsize(GUIStyle style, string text, float maxWidth)
    {
        if (ModPanelStyles.MeasureSize(style, new GUIContent(text)).x <= maxWidth) return text;
        for (int length = text.Length - 1; length > 0; length--)
        {
            string candidate = text.Substring(0, length) + "…";
            if (ModPanelStyles.MeasureSize(style, new GUIContent(candidate)).x <= maxWidth) return candidate;
        }
        return "…";
    }
}
