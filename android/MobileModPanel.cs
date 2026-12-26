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
    private static readonly ModPanelIcon[] NavIcons = { ModPanelIcon.Crown, ModPanelIcon.Horse, ModPanelIcon.Island,
        ModPanelIcon.Hammer, ModPanelIcon.Coin, ModPanelIcon.Tree, ModPanelIcon.Spark, ModPanelIcon.Hat, ModPanelIcon.Ruler };
    private const string DefaultHelp = "点按标题查看说明，点按开关或右侧按钮生效";
    private static readonly Action CalendarToggle = MobileCalendar.Toggle;
    private static readonly Action PopulationHudToggle = MobilePopulation.ToggleShowPopulationHud;
    private static readonly Action TargetFrameRateCycle = ModConfig.CycleTargetFrameRate;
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
    private bool wasExpanded;
    private string selectedHelp = DefaultHelp;
    private ToggleTile? pendingToggle;
    private Rect ContentClip => new Rect(0f, 0f, viewport.width, viewport.height);
    private bool TwoColumns => layout.UseLeftRail && rowWidth >= 340f * rowScale;

    private readonly struct ToggleTile
    {
        internal readonly string Title, Help, Badge;
        internal readonly bool Value, Blocked;
        internal readonly Action Action;

        internal ToggleTile(string title, bool value, string help, Action action, bool blocked, string badge)
        {
            Title = title; Value = value; Help = help; Action = blocked ? null : action;
            Blocked = blocked; Badge = blocked ? LockBadge(badge) : null;
        }
    }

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
        internal string Help;
    }

    internal void Draw(FloatLayout current)
    {
        if (disposed) return;
        layout = current;
        if (current == null || !current.Expanded)
        {
            wasExpanded = false;
            KnightStylePanel.SetSectionVisible(false);
            return;
        }
        Event e = Event.current;
        if (e == null) return;
        if (!wasExpanded) selectedHelp = DefaultHelp;
        wasExpanded = true;
        if (styles == null) styles = ModPanelStyles.Create(GUI.skin);
        styles.SetTheme(ModConfig.PanelMoonlitTheme.Value ? ModPanelThemeMode.Moonlit : ModPanelThemeMode.Campfire);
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
        pendingToggle = null;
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
                    try { DrawPage(); FlushToggle(); }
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
        selectedHelp = DefaultHelp;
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

    internal void Toggle(string title, bool value, string help, Action action,
        bool blocked = false, string blockedBadge = GreeceOnlyBadge)
    {
        var tile = new ToggleTile(title, value, help, action, blocked, blockedBadge);
        if (!TwoColumns)
        {
            DrawToggleRow(tile, null);
            return;
        }
        if (pendingToggle.HasValue)
        {
            DrawToggleRow(pendingToggle.Value, tile);
            pendingToggle = null;
        }
        else pendingToggle = tile;
    }

    // A single remaining tile fills the row before the next full-width control or page end.
    private void FlushToggle()
    {
        if (!pendingToggle.HasValue) return;
        DrawToggleRow(pendingToggle.Value, null);
        pendingToggle = null;
    }

    private float ToggleHeight(ToggleTile tile, float width)
    {
        float titleWidth = Mathf.Max(1f, width - 46f * rowScale);
        float titleHeight = styles.NarrowLabel.CalcHeight(new GUIContent(tile.Title), titleWidth);
        float badgeHeight = tile.Blocked
            ? styles.SmallMuted.CalcHeight(new GUIContent(tile.Badge), titleWidth) : 0f;
        return Mathf.Max(54f * rowScale, titleHeight + badgeHeight + 8f * rowScale);
    }

    private void DrawToggleRow(ToggleTile first, ToggleTile? second)
    {
        float gap = 8f * rowScale;
        float width = second.HasValue ? (rowWidth - gap) / 2f : rowWidth;
        float height = ToggleHeight(first, width);
        if (second.HasValue) height = Mathf.Max(height, ToggleHeight(second.Value, width));
        float y = cursor - gesture.ScrollY;
        DrawToggleTile(new Rect(0f, y, width, height), first);
        if (second.HasValue) DrawToggleTile(new Rect(width + gap, y, width, height), second.Value);
        cursor += height + gap;
    }

    private void DrawToggleTile(Rect rect, ToggleTile tile)
    {
        var draw = new ModPanelPixelDraw(styles, viewport.position, ContentClip);
        bool locked = tile.Blocked || tile.Action == null;
        Color previousColor = GUI.color;
        try
        {
            if (locked)
            {
                Color muted = previousColor;
                muted.a *= 0.62f;
                GUI.color = muted;
            }
            draw.DrawTouchTile(rect, tile.Value && !locked);
            if (tile.Value && !locked)
                draw.Solid(new Rect(rect.x + 2f, rect.y + 2f, Math.Max(0f, rect.width - 4f), 2f), styles.Assets.Dash);
            float squareSize = Mathf.Min(28f * rowScale, rect.width / 3f);
            var square = new Rect(rect.xMax - squareSize - 6f * rowScale, rect.center.y - squareSize / 2f,
                squareSize, squareSize);
            float titleWidth = Mathf.Max(0f, square.x - rect.x - 8f * rowScale);
            float badgeHeight = tile.Blocked
                ? styles.SmallMuted.CalcHeight(new GUIContent(tile.Badge), Mathf.Max(1f, titleWidth)) : 0f;
            GUI.Label(new Rect(rect.x + 4f * rowScale, rect.y, titleWidth, rect.height - badgeHeight),
                tile.Title, styles.NarrowLabel);
            if (tile.Blocked)
                GUI.Label(new Rect(rect.x + 4f * rowScale, rect.yMax - badgeHeight, titleWidth, badgeHeight),
                    tile.Badge, styles.SmallMuted);
            draw.DrawToggleSquare(square, tile.Value, locked);
        }
        finally { GUI.color = previousColor; }
        string description = Description(tile.Title, tile.Help, tile.Badge);
        float switchHitWidth = Mathf.Min(rect.width, Mathf.Max(54f * rowScale, Mathf.Min(28f * rowScale, rect.width / 3f) + 18f * rowScale));
        float titleHitWidth = Mathf.Max(0f, rect.width - switchHitWidth);
        if (titleHitWidth > 0f)
            ContentHit(new Rect(rect.x, rect.y, titleHitWidth, rect.height), null, description);
        ContentHit(new Rect(rect.xMax - switchHitWidth, rect.y, switchHitWidth, rect.height), tile.Action, description);
    }

    internal void Step(string title, string value, string help, Action action,
        bool blocked = false, string blockedBadge = GreeceOnlyBadge)
        => DrawStepper(title, value, help, null, action, null, false, false, blocked, blockedBadge);

    internal void Quantity(string title, int value, string help, Action decrement, Action increment,
        bool blocked = false, string blockedBadge = GreeceOnlyBadge)
        => DrawStepper(title, value.ToString(System.Globalization.CultureInfo.InvariantCulture), help,
            decrement, increment, null, true, false, blocked, blockedBadge);

    internal void ScaleRow(string title, string valueText, string help, bool isCustom,
        Action decrement, Action increment, Action reset)
        => DrawStepper(title, valueText, help, decrement, increment, reset, true, isCustom, false, null);

    private void DrawStepper(string title, string value, string help, Action decrease, Action increase,
        Action reset, bool twoArrows, bool custom, bool blocked, string blockedBadge)
    {
        FlushToggle();
        string badge = blocked ? LockBadge(blockedBadge) : null;
        string description = Description(title, help, badge);
        if (blocked)
        {
            value = badge;
            decrease = increase = reset = null;
        }
        float scale = rowScale;
        float arrowWidth = Mathf.Min(48f * scale, rowWidth / 4f);
        int arrowCount = blocked ? 0 : twoArrows ? 2 : 1;
        float desiredValueWidth = ModPanelStyles.MeasureSize(styles.Value, new GUIContent(value)).x + 8f * scale;
        float controlWidth = Mathf.Min(rowWidth * 0.65f,
            Mathf.Max(80f * scale, desiredValueWidth) + arrowCount * arrowWidth);
        if (arrowCount > 0) arrowWidth = Mathf.Min(arrowWidth, controlWidth / (arrowCount + 1));
        float valueWidth = Mathf.Max(0f, controlWidth - arrowCount * arrowWidth);
        float titleWidth = Mathf.Max(0f, rowWidth - controlWidth - 6f * scale);
        float titleHeight = styles.NarrowLabel.CalcHeight(new GUIContent(title), Mathf.Max(1f, titleWidth));
        float valueHeight = styles.Value.CalcHeight(new GUIContent(value), Mathf.Max(1f, valueWidth));
        float height = Mathf.Max(48f * scale, Mathf.Max(titleHeight, valueHeight) + 4f * scale);
        float y = cursor - gesture.ScrollY;
        var row = new Rect(0f, y, rowWidth, height);
        var draw = new ModPanelPixelDraw(styles, viewport.position, ContentClip);
        Color previousColor = GUI.color;
        try
        {
            if (blocked || (!twoArrows && increase == null))
            {
                Color muted = previousColor;
                muted.a *= 0.62f;
                GUI.color = muted;
            }
            GUI.Label(new Rect(0f, y, titleWidth, height), title, styles.NarrowLabel);
            float x = rowWidth - controlWidth;
            if (twoArrows && !blocked)
            {
                var minus = new Rect(x, y, arrowWidth, height);
                DrawArrow(draw, minus, "◀", decrease != null);
                ContentHit(minus, decrease, description);
                x += arrowWidth;
            }
            var slot = new Rect(x, y, valueWidth, height);
            if (custom) draw.DrawPlank(slot, active: true);
            else draw.DrawStepperFrame(slot, blocked);
            GUI.Label(slot, value, custom ? styles.ValueOn : styles.Value);
            if (blocked)
            {
                draw.DrawIcon(ModPanelIcon.Lock, slot.x + 2f, slot.y + 2f);
                ContentHit(row, null, description);
            }
            else
            {
                var plus = new Rect(slot.xMax, y, arrowWidth, height);
                DrawArrow(draw, plus, "▶", increase != null);
                if (twoArrows)
                {
                    ContentHit(slot, reset, description);
                    ContentHit(plus, increase, description);
                    ContentHit(new Rect(0f, y, titleWidth, height), null, description);
                }
                else
                {
                    ContentHit(new Rect(0f, y, titleWidth, height), null, description);
                    ContentHit(new Rect(x, y, controlWidth, height), increase, description);
                }
            }
        }
        finally { GUI.color = previousColor; }
        draw.Solid(new Rect(0f, row.yMax + 2f * scale, rowWidth, 1f), styles.Assets.PanelHi);
        cursor += height + 8f * scale;
    }

    private void DrawArrow(ModPanelPixelDraw draw, Rect rect, string label, bool enabled)
    {
        draw.DrawPlank(rect, active: enabled);
        GUI.Label(rect, label, enabled ? styles.NavActiveTab : styles.NavTab);
    }

    internal void Info(string title, string value, string help)
    {
        FlushToggle();
        // The shared measurement retains the stacked layout for long read-only values.
        var metrics = ModPanelControls.MeasureRow(rowWidth, title, value, "", false, styles, rowScale);
        float height = ModPanelControls.RowHeight(metrics);
        float y = cursor - gesture.ScrollY;
        GUI.Label(new Rect(metrics.PadX, y + metrics.PadY, metrics.TitleWidth, metrics.TitleHeight),
            title, styles.NarrowLabel);
        GUI.Label(ModPanelControls.RowValueRect(0f, y, rowWidth, metrics), value, styles.Value);
        if (!string.IsNullOrEmpty(help))
            ContentHit(new Rect(0f, y, rowWidth, height), null, Description(title, help));
        cursor += height + 4f * rowScale;
    }

    private static string LockBadge(string badge) => string.IsNullOrEmpty(badge) ? GreeceOnlyBadge : badge;
    private static string Description(string title, string help, string badge = null)
        => title + "：" + (badge == null ? "" : badge + " · ") + help;

    private void ContentHit(Rect local, Action action, string help)
    {
        Rect tap = ImGuiCompat.IntersectRect(new Rect(viewport.x + local.x, viewport.y + local.y,
            local.width, local.height), viewport);
        if (tap.width > 0f && tap.height > 0f) hits.Add(new Hit { Rect = tap, Action = action, Help = help });
    }

    private bool CanShowContent => viewport.width > 0f && viewport.height > 0f && rowWidth > 0f;

    // ---- 面板 chrome（固定，不滚动；local 坐标绘制，hit 换 screen 后裁到外框）----

    private int ActivePage => layout.PlayerPage ? 1 : layout.WorldPage ? 2 : layout.ProfessionPage ? 3
        : layout.EconomyPage ? 4 : layout.VegetationPage ? 5 : layout.GenerationPage ? 6
        : layout.PopulationPage ? 7 : layout.RoleScalePage ? 8 : 0;

    private void DrawChrome(float width, float height)
    {
        float scale = rowScale;
        var bounds = new Rect(0f, 0f, width, height);
        var draw = new ModPanelPixelDraw(styles, panelRect.position, bounds);
        draw.DrawSteppedPanel(bounds, dashed: false);
        float pad = 4f * scale;
        float mainX = layout.UseLeftRail ? layout.RailWidth : pad;
        float mainY = layout.UseLeftRail ? pad : layout.HeaderHeight + layout.NavHeight;
        var main = new Rect(mainX, Mathf.Min(mainY, height), Mathf.Max(0f, width - mainX - pad),
            Mathf.Max(0f, height - mainY - pad));
        draw.DrawSteppedPanel(main, dashed: true);

        float contentX = viewport.x - panelRect.x;
        float contentY = viewport.y - panelRect.y;
        if (layout.UseLeftRail)
        {
            float headerY = Mathf.Max(8f * scale, pad + 8f);
            draw.DrawSectionHeader(new Rect(contentX, headerY, rowWidth, Mathf.Max(0f, contentY - headerY)),
                NavLabels[ActivePage]);
            float gap = 3f * scale;
            float tileWidth = (layout.RailWidth - 2f * pad - gap) / 2f;
            float tileHeight = Mathf.Max(0f, Mathf.Min(58f * scale, (height - 2f * pad - 42f * scale - 5f * gap) / 5f));
            for (int i = 0; i < NavLabels.Length + 1; i++)
            {
                var rect = new Rect(pad + (i % 2) * (tileWidth + gap), pad + (i / 2) * (tileHeight + gap),
                    tileWidth, tileHeight);
                bool back = i == NavLabels.Length;
                DrawNavTile(draw, rect, back ? ModPanelIcon.Back : NavIcons[i],
                    back ? "返回" : NavLabels[i], i == ActivePage, back, back ? closeAction : chips[i]);
            }
            DrawThemeButton(draw, new Rect(pad, pad + 5f * (tileHeight + gap),
                layout.RailWidth - 2f * pad, Mathf.Min(42f * scale, height - 2f * pad)));
        }
        else
        {
            float buttonWidth = Mathf.Min(64f * scale, width / 3f);
            float headerHeight = Mathf.Min(44f * scale, Mathf.Max(0f, height - 2f * pad));
            var back = new Rect(width - pad - buttonWidth, pad, buttonWidth, headerHeight);
            var theme = new Rect(back.x - buttonWidth - pad, pad, buttonWidth, headerHeight);
            float titleWidth = Mathf.Max(0f, theme.x - 2f * pad);
            GUI.Label(new Rect(pad, pad, titleWidth, headerHeight),
                Ellipsize(styles.CompactTitle, "营火账簿 · " + NavLabels[ActivePage], titleWidth), styles.CompactTitle);
            DrawThemeButton(draw, theme);
            DrawNavTile(draw, back, ModPanelIcon.Back, "返回", false, true, closeAction);
            float gap = 4f * scale;
            int cols = 5;
            float tileWidth = (width - 2f * pad - (cols - 1) * gap) / cols;
            if (tileWidth > 0f)
                for (int i = 0; i < NavLabels.Length; i++)
                    DrawNavTile(draw, new Rect(pad + (i % cols) * (tileWidth + gap),
                        layout.HeaderHeight + (i / cols) * 48f * scale, tileWidth, 44f * scale),
                        NavIcons[i], NavLabels[i], i == ActivePage, false, chips[i]);
        }
        if (layout.FooterHeight > 0f && CanShowContent)
            draw.DrawParchmentStrip(new Rect(contentX, contentY + viewport.height + 2f * scale,
                rowWidth, layout.FooterHeight), selectedHelp);
    }

    private void DrawNavTile(ModPanelPixelDraw draw, Rect rect, ModPanelIcon icon, string label,
        bool active, bool back, Action action)
    {
        if (rect.width <= 0f || rect.height <= 0f) return;
        if (active) draw.DrawPlank(rect, active: true);
        else draw.DrawTouchTile(rect, false, back);
        float labelHeight = Mathf.Min(24f * rowScale, rect.height);
        int maxScale = (int)MathF.Floor(Math.Min(rect.width - 8f, Math.Max(12f, rect.height - labelHeight - 4f)) / 12f);
        int iconScale = Math.Max(1, Math.Min(Math.Max(1, (int)MathF.Round(rowScale * 2f)), Math.Max(1, maxScale)));
        float iconSize = 12f * iconScale;
        draw.DrawIcon(icon, rect.center.x - iconSize / 2f,
            rect.y + Mathf.Max(0f, (rect.height - labelHeight - iconSize) / 2f), iconScale, active);
        GUI.Label(new Rect(rect.x, rect.yMax - labelHeight, rect.width, labelHeight),
            label, active ? styles.NavActiveTab : styles.NavTab);
        ChromeHit(rect, action);
    }

    private void DrawThemeButton(ModPanelPixelDraw draw, Rect rect)
    {
        if (rect.width <= 0f || rect.height <= 0f) return;
        bool moon = styles.ThemeMode == ModPanelThemeMode.Moonlit;
        draw.DrawPlank(rect, active: false);
        int iconScale = rect.height >= 30f && rect.width >= 60f ? Math.Max(1, Math.Min(2, (int)MathF.Round(rowScale * 2f))) : 1;
        float iconSize = 12f * iconScale;
        draw.DrawIcon(moon ? ModPanelIcon.Moon : ModPanelIcon.Sun,
            rect.x + 6f * rowScale, rect.center.y - iconSize / 2f, iconScale);
        float offset = Mathf.Min(rect.width, iconSize + 8f * rowScale);
        GUI.Label(new Rect(rect.x + offset, rect.y, rect.width - offset, rect.height),
            moon ? "月夜" : "营火", styles.NavTab);
        ChromeHit(rect, ToggleTheme);
    }

    private void ToggleTheme()
    {
        bool moon = ModConfig.TogglePanelMoonlitTheme();
        styles.SetTheme(moon ? ModPanelThemeMode.Moonlit : ModPanelThemeMode.Campfire);
    }

    private void ChromeHit(Rect local, Action action)
    {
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
        Step("帧率上限", ModConfig.FormatTargetFrameRate(ModConfig.TargetFrameRate.Value),
            "默认 60 省电稳定；90/120 需高刷屏且系统/游戏助手未锁 60 Hz，前期小岛更丝滑、中后期大岛受单核限制可能跑不满且更耗电。",
            TargetFrameRateCycle);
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
                if (invoke && action >= 0 && action < hits.Count)
                {
                    string help = hits[action].Help;
                    if (help != null) selectedHelp = help;
                    release?.Invoke();
                }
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
