#if !ANDROID
using System;
using System.Globalization;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class RoleScalePanel
{
    private const float RowHeight = 76f;
    private const float GiantificationCardHeight = 102f;
    private static readonly string[] Filters = { "全部", "基础", "弓防", "特兵", "骑士", "召唤与NPC", "MOD自绘" };
    private static bool _currentWorldOnly = true;
    private static int _filter;

    internal static int EstimateCards()
    {
        int biome = RoleScaleRuntime.CurrentBiome();
        int rows = 0;
        foreach (var entry in RoleScaleCatalog.Entries)
            if (Visible(entry, biome)) rows++;
        float estimatedHeight = GiantificationCardHeight + ModPanelLayout.CardGap + 112f + rows * (RowHeight + ModPanelLayout.CardGap);
        return (int)MathF.Ceiling(estimatedHeight / (ModPanelLayout.MinCardHeight + ModPanelLayout.CardGap));
    }

    internal static void Draw(ref float y, float width, ModPanelStyles styles)
    {
        RoleScaleRuntime.RefreshCounts();
        DrawGiantification(ref y, width, styles);
        DrawToolbar(ref y, width, styles);
        int biome = RoleScaleRuntime.CurrentBiome();
        bool repaint = Il2CppFastRead.EventTypeOf(Event.current) == EventType.Repaint;
        if (repaint) RolePortraitCache.BeginFrame(Il2CppFastRead.FrameCount());
        foreach (var entry in RoleScaleCatalog.Entries)
        {
            if (!Visible(entry, biome)) continue;
            DrawRow(y, width, entry, biome, styles, repaint);
            y += RowHeight + ModPanelLayout.CardGap;
        }
    }

    private static void DrawGiantification(ref float y, float width, ModPanelStyles styles)
    {
        const float pad = 12f;
        GUI.Box(new Rect(0, y, width, GiantificationCardHeight), GUIContent.none, styles.Card);
        GUI.Label(new Rect(pad, y + 9f, width - 106f, 28f), "巨化圣殿 · 兵种巨大化", styles.Label);
        bool client = GiantificationRuntime.IsClient;
        bool enabled = client ? GiantificationRuntime.ActiveEnabled : ModConfig.GiantificationEnabled.Value;
        if (Button(new Rect(width - 89f, y + 9f, 77f, 28f),
                client ? "主机设置" : enabled ? "开启" : "关闭", enabled ? styles.ActiveTab : styles.Button, !client))
            ModConfig.GiantificationEnabled.Value = !enabled;
        float scale = GiantificationRuntime.ActiveScale;
        GUI.Label(new Rect(pad, y + 40f, 58f, 25f), scale.ToString("0.00", CultureInfo.InvariantCulture) + "x", styles.Label);
        EventType type = Il2CppFastRead.EventTypeOf(Event.current);
        bool previousChanged = Il2CppFastRead.GuiChanged;
        bool guiEnabled = Il2CppFastRead.GuiEnabled;
        Il2CppFastRead.GuiChanged = false;
        Il2CppFastRead.GuiEnabled = guiEnabled && !client;
        float raw;
        bool dragged;
        try
        {
            raw = GUI.HorizontalSlider(new Rect(75f, y + 47f, width - 87f, 18f), scale,
                GiantificationPolicy.MinScale, GiantificationPolicy.MaxScale);
            dragged = Il2CppFastRead.GuiChanged
                && type is EventType.MouseDown or EventType.MouseDrag or EventType.KeyDown;
        }
        finally
        {
            Il2CppFastRead.GuiEnabled = guiEnabled;
            Il2CppFastRead.GuiChanged |= previousChanged;
        }
        float next = GiantificationPolicy.SanitizeScale(raw);
        if (!client && dragged && next != scale) ModConfig.GiantificationScale.Value = next;
        GUI.Label(new Rect(pad, y + 72f, width - 2f * pad, 22f), GiantificationShrine.Status, styles.MutedLabel);
        y += GiantificationCardHeight + ModPanelLayout.CardGap;
    }

    private static bool Visible(RoleScaleEntry entry, int biome) =>
        (_filter == 0 || (int)entry.Group == _filter - 1)
        && (!_currentWorldOnly || entry.IsVisible(biome) || RoleScaleRuntime.Count(entry.Key) > 0);

    private static float Width(GUIStyle style, string text, float padding = 16f) =>
        MathF.Ceiling(ModPanelLayout.MeasureTextSize(style, text).x + padding);

    private static void DrawToolbar(ref float y, float width, ModPanelStyles styles)
    {
        const float padding = 12f, buttonHeight = 32f;
        float x = padding, filterY = y + 51f;
        float toolbarBottom = filterY + buttonHeight + padding;
        for (int i = 0; i < Filters.Length; i++)
        {
            float buttonWidth = Width(styles.Button, Filters[i]);
            if (x + buttonWidth > width - padding)
            {
                filterY += buttonHeight + ModPanelLayout.GapY;
                x = padding;
                toolbarBottom = filterY + buttonHeight + padding;
            }
            x += buttonWidth + ModPanelLayout.GapX;
        }

        GUI.Box(new Rect(0, y, width, toolbarBottom - y), GUIContent.none, styles.Card);
        string world = _currentWorldOnly ? "仅看当前世界" : "显示全部";
        float worldWidth = Math.Max(Width(styles.ActiveTab, "仅看当前世界"), Width(styles.Button, "显示全部"));
        float resetWidth = Width(styles.Button, "重置全部");
        if (GUI.Button(new Rect(padding, y + padding, worldWidth, buttonHeight),
                world, _currentWorldOnly ? styles.ActiveTab : styles.Button))
            _currentWorldOnly = !_currentWorldOnly;
        if (Button(new Rect(width - resetWidth - padding, y + padding, resetWidth, buttonHeight),
                "重置全部", styles.Button, RoleScaleRuntime.HasOverrides))
            RoleScaleRuntime.ResetAll();
        if (RoleScaleRuntime.SavePending)
            GUI.Label(new Rect(2f * padding + worldWidth, y + padding, width - worldWidth - resetWidth - 4f * padding, buttonHeight),
                "缩放配置等待保存", styles.MutedLabel);

        x = padding;
        filterY = y + 51f;
        for (int i = 0; i < Filters.Length; i++)
        {
            float buttonWidth = Width(styles.Button, Filters[i]);
            if (x + buttonWidth > width - padding)
            {
                filterY += buttonHeight + ModPanelLayout.GapY;
                x = padding;
            }
            if (GUI.Button(new Rect(x, filterY, buttonWidth, buttonHeight), Filters[i],
                    i == _filter ? styles.NavActiveTab : styles.Button)) _filter = i;
            x += buttonWidth + ModPanelLayout.GapX;
        }
        y = toolbarBottom + ModPanelLayout.CardGap;
    }

    private static void DrawRow(float y, float width, RoleScaleEntry entry, int biome, ModPanelStyles styles, bool repaint)
    {
        const float padding = 12f, gap = ModPanelLayout.GapX, headerHeight = 32f, portraitWidth = 58f;
        float contentX = padding + portraitWidth + gap;
        bool custom = RoleScaleRuntime.TryGet(entry.Key, out float value);
        if (!custom) value = RoleScaleRuntime.DefaultY(entry, biome);
        int count = RoleScaleRuntime.Count(entry.Key);
        string valueText = (custom ? "自定义 " : "默认 ") + value.ToString("0.000", CultureInfo.InvariantCulture);
        string countText = "场上 " + count;
        GUIStyle valueStyle = custom ? styles.ValueOn : styles.Value;
        float resetWidth = Width(styles.Button, "重置");
        float valueWidth = Width(valueStyle, valueText);
        float countWidth = Width(styles.MutedLabel, countText);
        float resetX = width - padding - resetWidth;
        float valueX = resetX - gap - valueWidth;
        float titleWidth = Math.Max(40f, Math.Min(Width(styles.NarrowLabel, entry.Name), valueX - contentX - countWidth - 2f * gap));

        GUI.Box(new Rect(0, y, width, RowHeight), GUIContent.none, styles.Card);
        const float portraitHeight = 52f;
        float portraitY = y + (RowHeight - portraitHeight) / 2f;
        GUI.Box(new Rect(padding, portraitY, portraitWidth, portraitHeight), GUIContent.none, styles.Card);
        RolePortraitCache.Draw(entry.Key, biome, count > 0, repaint, new Rect(padding + 2f, portraitY + 2f, portraitWidth - 4f, portraitHeight - 4f));

        GUI.Label(new Rect(contentX, y + 5f, titleWidth, headerHeight), entry.Name, styles.NarrowLabel);
        GUI.Label(new Rect(contentX + titleWidth + gap, y + 5f, countWidth, headerHeight), countText, styles.MutedLabel);
        GUI.Box(new Rect(valueX, y + 5f, valueWidth, headerHeight), valueText, valueStyle);
        bool reset = Button(new Rect(resetX, y + 5f, resetWidth, headerHeight), "重置", styles.Button, custom);

        const float adjustWidth = 36f, controlHeight = 28f;
        float controlY = y + 42f;
        float minWidth = Width(styles.MutedLabel, "0.50x", 6f);
        float maxWidth = Width(styles.MutedLabel, "1.60x", 6f);
        float minusX = contentX + minWidth + gap;
        float plusX = width - padding - maxWidth - gap - adjustWidth;
        float sliderX = minusX + adjustWidth + gap;
        GUI.Label(new Rect(contentX, controlY, minWidth, controlHeight), "0.50x", styles.MutedLabel);
        bool minus = GUI.Button(new Rect(minusX, controlY, adjustWidth, controlHeight), "−", styles.Button);
        float slider = Slider(new Rect(sliderX, controlY + 4f, plusX - gap - sliderX, 24f), value, out bool dragged);
        bool plus = GUI.Button(new Rect(plusX, controlY, adjustWidth, controlHeight), "+", styles.Button);
        GUI.Label(new Rect(width - padding - maxWidth, controlY, maxWidth, controlHeight), "1.60x", styles.MutedLabel);

        if (reset) RoleScaleRuntime.Reset(entry.Key);
        else if (minus && value > RoleScaleCatalog.Min)
            RoleScaleRuntime.Set(entry.Key, value - RoleScaleCatalog.Step);
        else if (plus && value < RoleScaleCatalog.Max)
            RoleScaleRuntime.Set(entry.Key, value + RoleScaleCatalog.Step);
        else if (dragged)
        {
            float next = RoleScaleCatalog.Normalize(slider);
            if (next != value) RoleScaleRuntime.Set(entry.Key, next);
        }
    }

    private static float Slider(Rect rect, float value, out bool interacted)
    {
        EventType type = Il2CppFastRead.EventTypeOf(Event.current);
        bool previous = Il2CppFastRead.GuiChanged;
        Il2CppFastRead.GuiChanged = false;
        float result = GUI.HorizontalSlider(rect, value, RoleScaleCatalog.Min, RoleScaleCatalog.Max);
        interacted = Il2CppFastRead.GuiChanged
            && type is EventType.MouseDown or EventType.MouseDrag or EventType.KeyDown;
        Il2CppFastRead.GuiChanged |= previous;
        return result;
    }

    private static bool Button(Rect rect, string text, GUIStyle style, bool enabled)
    {
        bool previous = Il2CppFastRead.GuiEnabled;
        Il2CppFastRead.GuiEnabled = previous && enabled;
        try { return GUI.Button(rect, text, style); }
        finally { Il2CppFastRead.GuiEnabled = previous; }
    }
}
#endif
