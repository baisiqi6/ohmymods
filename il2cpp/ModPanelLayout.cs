using System;
#if !ANDROID && !MOD_PANEL_LAYOUT_GEOMETRY_ONLY
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class ModPanelLayout
{
    internal const float PanelMargin = 24f;
    internal const float MinTabWidth = 148f;
    internal const float TabHeight = 40f;
    internal const float GapX = 8f;
    internal const float GapY = 8f;
    internal const float MinCardHeight = 122f;
    internal const float CardGap = 12f;

    internal const float ReferenceDownscaleWidth = 1120f;
    internal const float ReferenceDownscaleHeight = 720f;
    internal const float ReferenceUpscaleWidth = 1600f;
    internal const float ReferenceUpscaleHeight = 1080f;
    internal const float MinDesktopScale = 0.25f;
    internal const float MaxDesktopScale = 3f;
    internal const float MaxPanelWidth = 1240f;
    internal const float MaxPanelHeight = 940f;
    internal const float OuterMargin = 48f;

    internal readonly struct DesktopViewport
    {
        internal readonly float Scale, CanvasWidth, CanvasHeight, PanelWidth, PanelHeight, PanelX, PanelY;

        internal DesktopViewport(float screenWidth, float screenHeight)
        {
            float w = !float.IsFinite(screenWidth) || screenWidth < 1f ? 1f : screenWidth;
            float h = !float.IsFinite(screenHeight) || screenHeight < 1f ? 1f : screenHeight;
            float downScale = Math.Min(w / ReferenceDownscaleWidth, h / ReferenceDownscaleHeight);
            float upScale = Math.Min(w / ReferenceUpscaleWidth, h / ReferenceUpscaleHeight);
            Scale = downScale < 1f ? Math.Max(MinDesktopScale, downScale) : Math.Clamp(upScale, 1f, MaxDesktopScale);
            CanvasWidth = w / Scale;
            CanvasHeight = h / Scale;
            PanelWidth = Math.Max(0f, Math.Min(MaxPanelWidth, CanvasWidth - OuterMargin));
            PanelHeight = Math.Max(0f, Math.Min(MaxPanelHeight, CanvasHeight - OuterMargin));
            PanelX = (CanvasWidth - PanelWidth) * 0.5f;
            PanelY = (CanvasHeight - PanelHeight) * 0.5f;
        }
    }

    internal readonly struct TabGrid
    {
        private readonly int _tabCount, _maxRowSize, _largerRows;
        private readonly float _top, _tabWidth;

        internal float ViewportTop { get; }

        internal TabGrid(float panelWidth, float topY, int tabCount)
        {
            _tabCount = tabCount;
            _top = topY;
            _maxRowSize = _largerRows = 0;
            _tabWidth = 0f;
            ViewportTop = topY + 12f;
            if (tabCount <= 0) return;

            float availableWidth = Math.Max(0f, panelWidth - 2f * PanelMargin);
            int maxCols = Math.Clamp((int)MathF.Floor((availableWidth + GapX) / (MinTabWidth + GapX)), 1, tabCount);
            int rows = 1 + (tabCount - 1) / maxCols;
            _maxRowSize = 1 + (tabCount - 1) / rows;
            _largerRows = tabCount % rows;
            _tabWidth = (availableWidth - GapX * (_maxRowSize - 1)) / _maxRowSize;
            ViewportTop = topY + rows * TabHeight + (rows - 1) * GapY + 12f;
        }

        internal (float X, float Y, float Width, float Height) TabRect(int index)
        {
            if (index < 0 || index >= _tabCount) throw new ArgumentOutOfRangeException(nameof(index));

            int row = index / _maxRowSize;
            int col = index % _maxRowSize;
            int largerRowTabs = _largerRows * _maxRowSize;
            if (_largerRows > 0 && index >= largerRowTabs)
            {
                int offset = index - largerRowTabs;
                int rowSize = _maxRowSize - 1;
                row = _largerRows + offset / rowSize;
                col = offset % rowSize;
            }

            return (PanelMargin + col * (_tabWidth + GapX), _top + row * (TabHeight + GapY), _tabWidth, TabHeight);
        }
    }

    // Coordinates are in panel-local logical pixels, shared with the pure geometry tests.
    internal readonly struct CampfireFrame
    {
        internal const float NavWidth = 204f, ColumnGap = 8f, FooterHeight = 44f;
        internal readonly (float X, float Y, float Width, float Height) Navigation, Main, Header, Viewport, Footer;

        internal CampfireFrame(float width, float height)
        {
            width = Math.Max(0, width);
            height = Math.Max(0, height);
            float navWidth = Math.Min(NavWidth, width);
            float gap = Math.Min(ColumnGap, width - navWidth);
            float mainX = navWidth + gap;
            float mainWidth = width - mainX;
            float insetX = Math.Min(14f, mainWidth / 2f);
            float insetY = Math.Min(14f, height / 2f);
            float innerWidth = mainWidth - 2f * insetX;
            float innerHeight = height - 2f * insetY;
            float footerHeight = Math.Min(FooterHeight, innerHeight);
            float headerHeight = Math.Min(76f, innerHeight - footerHeight);
            float viewTop = insetY + headerHeight;
            float footerTop = height - insetY - footerHeight;
            Navigation = (0, 0, navWidth, height);
            Main = (mainX, 0, mainWidth, height);
            Header = (mainX + insetX, insetY, innerWidth, headerHeight);
            Viewport = (mainX + insetX, viewTop, innerWidth, Math.Max(0, footerTop - viewTop));
            Footer = (mainX + insetX, footerTop, innerWidth, footerHeight);
        }
    }

    internal const float ToggleSquareOffset = 34f;
    internal const float ToggleSquareSize = 24f;

    internal static float ToggleSquareX(float rowWidth) => Math.Max(0f, rowWidth - ToggleSquareOffset);

    internal static float CompositeSplitX(float rowWidth) => Math.Max(0f, rowWidth) * 0.46f;

    internal static float CompositeToggleWidth(float rowWidth) => Math.Max(0f, CompositeSplitX(rowWidth) - 8f);

    internal static float CompositeBadgeWidth(float rowWidth)
    {
        float badgeRight = Math.Max(0f, ToggleSquareX(rowWidth) - 10f);
        return Math.Min(Math.Min(150f, Math.Max(0f, rowWidth) * 0.23f),
            Math.Max(0f, badgeRight - CompositeSplitX(rowWidth)));
    }

    internal static (float X, float Width) CompositeBadgeRect(float rowWidth)
    {
        float right = Math.Max(0f, ToggleSquareX(rowWidth) - 10f);
        float width = CompositeBadgeWidth(rowWidth);
        return (right - width, width);
    }

    internal static (float Left, float Right) CompositeSliderRange(float rowWidth)
    {
        float left = CompositeSplitX(rowWidth);
        return (left, Math.Max(left, CompositeBadgeRect(rowWidth).X - 8f));
    }

    internal static (float X, float Width) CompositeRightToggleHit(float rowWidth)
    {
        float x = Math.Max(CompositeSliderRange(rowWidth).Right, rowWidth - 40f);
        return (x, Math.Max(0f, rowWidth - x));
    }

    internal static ((float X, float Width) Minus, (float X, float Width) Track, (float X, float Width) Plus)
        CompositeSliderRects(float rowWidth)
    {
        var (left, right) = CompositeSliderRange(rowWidth);
        float width = right - left;
        float buttonWidth = Math.Min(30f, width / 3f);
        float gap = Math.Min(5f, Math.Max(0f, (width - 2f * buttonWidth - 12f) / 2f));
        float trackX = left + buttonWidth + gap;
        float plusX = right - buttonWidth;
        return ((left, buttonWidth), (trackX, Math.Max(0f, plusX - gap - trackX)), (plusX, buttonWidth));
    }

    internal static float BadgeWidth(float cardWidth, float measuredWidth)
    {
        float maxWidth = cardWidth * 0.44f;
        return Math.Clamp(measuredWidth + 24f, Math.Min(162f, maxWidth), maxWidth);
    }

    internal readonly struct CardRows
    {
        internal readonly float ControlTop, HelpTop, Height;

        internal CardRows(float titleHeight, float badgeHeight, float statusHeight, float helpHeight)
        {
            ControlTop = Math.Max(51f, Math.Max(10f + titleHeight, 12f + badgeHeight) + 7f);
            HelpTop = ControlTop + Math.Max(37f, statusHeight + 8f);
            Height = Math.Max(MinCardHeight, HelpTop + helpHeight + 6f);
        }
    }

#if !ANDROID && !MOD_PANEL_LAYOUT_GEOMETRY_ONLY
    private static GUIContent _measureContent;
    private static GUIStyle _wrappedValueSource;
    private static GUIStyle _wrappedValue;

    private static GUIContent MeasureContent(string text)
    {
        if (_measureContent == null) _measureContent = new GUIContent(text);
        else _measureContent.text = text;
        return _measureContent;
    }

    internal static Vector2 MeasureTextSize(GUIStyle style, string text)
        => ModPanelStyles.MeasureSize(style, MeasureContent(text));

    internal static float MeasureTextHeight(GUIStyle style, string text, float width, float minHeight)
        => Math.Max(minHeight, MathF.Ceiling(style.CalcHeight(MeasureContent(text), width) + 4f));

    // Advances the card cursor and returns the position of the controls within this card.
    internal static float DrawWideCard(ref float y, float width, string title, string value, string help,
        ModPanelStyles styles, string inlineStatus = null)
    {
        const float statusX = 190f;
        float statusWidth = width - 208f;
        float helpWidth = width - 32f;
        float helpHeight = MeasureTextHeight(styles.MutedLabel, help, helpWidth, 28f);
        float statusHeight = string.IsNullOrEmpty(inlineStatus) ? 0f
            : MeasureTextHeight(styles.MutedLabel, inlineStatus, statusWidth, 31f);

        Vector2 valueSize = MeasureTextSize(styles.Value, value);
        float valueWidth = BadgeWidth(width, valueSize.x);
        float titleWidth = width - valueWidth - 46f;
        float titleHeight = MeasureTextHeight(styles.NarrowLabel, title, titleWidth, 34f);
        float valueHeight = Math.Max(32f, MathF.Ceiling(valueSize.y + 4f));
        GUIStyle valueStyle = styles.Value;
        if (valueSize.x > valueWidth)
        {
            // When the width cap is reached, grow vertically while keeping room for the title.
            if (_wrappedValue == null || !ReferenceEquals(_wrappedValueSource, styles.Value))
            {
                _wrappedValueSource = styles.Value;
                _wrappedValue = new GUIStyle(styles.Value) { wordWrap = true };
            }
            valueStyle = _wrappedValue;
            valueHeight = MeasureTextHeight(valueStyle, value, valueWidth, valueHeight);
        }

        var rows = new CardRows(titleHeight, valueHeight, statusHeight, helpHeight);
        float controlY = y + rows.ControlTop;
        GUI.Box(new Rect(0f, y, width, rows.Height), GUIContent.none, styles.Card);
        GUI.Label(new Rect(14f, y + 10f, titleWidth, titleHeight), title, styles.NarrowLabel);
        GUI.Box(new Rect(width - valueWidth - 18f, y + 12f, valueWidth, valueHeight), value, valueStyle);
        if (statusHeight > 0f)
            GUI.Label(new Rect(statusX, controlY, statusWidth, statusHeight), inlineStatus, styles.MutedLabel);
        GUI.Label(new Rect(16f, y + rows.HelpTop, helpWidth, helpHeight), help, styles.MutedLabel);
        y += rows.Height + CardGap;
        return controlY;
    }
#endif
}
