using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal static class IslandMapLayoutPolicy
{
    internal const int AxisWidth = 512, MapWidth = 560, MapHeight = 216, BasePinSpacing = 24, PinIconSize = 16;
    internal const int AxisY = 108, ScrollbarY = MapHeight - 28, ScrollbarHeight = 10;
    internal const int SideInset = (MapWidth - AxisWidth) / 2;
    internal const int PlayerMarkerWidth = 15, PlayerMarkerHeight = 21, PlayerMarkerTop = AxisY - PlayerMarkerHeight;
    internal const int DroppedCrownSize = 14, DroppedCrownCenterY = AxisY + 7;
    internal const int ControlY = 18, ControlSize = 20, ModeInset = 72, CloseInset = 48;

    internal readonly struct Pin
    {
        internal readonly double AxisX, CenterX;
        internal readonly int Tier;

        internal Pin(double axisX, double centerX, int tier)
        {
            AxisX = axisX;
            CenterX = centerX;
            Tier = tier;
        }
    }

    internal readonly struct Density
    {
        internal readonly double ContentWidth, PinSpacing;
        internal double PinDisplayScale => PinSpacing / BasePinSpacing;
        internal bool NeedsHorizontalScroll => ContentWidth > AxisWidth;

        internal Density(double width, double spacing)
        {
            ContentWidth = width;
            PinSpacing = spacing;
        }
    }

    internal static int IntegerScale(int screenWidth, int screenHeight)
        => Math.Max(1, Math.Min((screenWidth - 48) / MapWidth, (screenHeight - 64) / MapHeight));

    internal static Density ForCount(int count)
    {
        double slots = Math.Ceiling(count / 2d);
        if (count <= 42) return new Density(AxisWidth, BasePinSpacing);
        if (count <= 68) return new Density(AxisWidth, Math.Max(15d, (AxisWidth - 2d) / slots));
        return new Density(slots * 18d, 18d);
    }

    internal static double DetailedWidth(double worldSpan)
        => Math.Clamp(worldSpan * 3, 2.5 * AxisWidth, 4 * AxisWidth);

    internal static double CenterScrollX(double playerAxisX, double viewportWidth, double contentWidth)
        => Math.Clamp(playerAxisX - viewportWidth / 2, 0, Math.Max(0, contentWidth - viewportWidth));

    internal static Density ForDetailedCount(int count, double width)
        => new(width, Math.Min(BasePinSpacing, width / Math.Max(1, Math.Ceiling(count / 2d))));

    internal static List<(double Start, double End)> BuildForestSegments(double minimum, double campfire,
        double maximum, double contentWidth, IEnumerable<(double Start, double End)> forests)
    {
        var segments = new List<(double Start, double End)>();
        foreach (var (start, end) in forests)
        {
            if (!double.IsFinite(start) || !double.IsFinite(end) || start >= end) continue;
            double left = Project(start, minimum, campfire, maximum, contentWidth);
            double right = Project(end, minimum, campfire, maximum, contentWidth);
            if (left < right) segments.Add((left, right));
        }
        segments.Sort((a, b) => a.Start.CompareTo(b.Start));

        int merged = 0;
        for (int i = 0; i < segments.Count; i++)
        {
            var (start, end) = segments[i];
            if (merged > 0 && start <= segments[merged - 1].End)
                segments[merged - 1] = (segments[merged - 1].Start, Math.Max(end, segments[merged - 1].End));
            else
                segments[merged++] = (start, end);
        }
        segments.RemoveRange(merged, segments.Count - merged);
        return segments;
    }

    internal static int PinCenterY(int tier, bool upper) => AxisY + (upper ? -(30 + tier * 32) : 24 + tier * 32);

    internal static double RomanTop(double centerY, double pinSize, bool upper)
    {
        double scale = pinSize / PinIconSize;
        return upper ? centerY - pinSize / 2 - 14 * scale : centerY + pinSize / 2 + 2 * scale;
    }

    internal static double ScrollThumbWidth(double viewportWidth, double contentWidth)
        => Math.Min(viewportWidth, Math.Max(24, viewportWidth * viewportWidth / contentWidth));

    internal static double ScrollFromThumb(double thumbLeft, double viewportWidth, double contentWidth)
    {
        double travel = viewportWidth - ScrollThumbWidth(viewportWidth, contentWidth);
        return travel <= 0 ? 0 : Math.Clamp(thumbLeft / travel, 0, 1) * Math.Max(0, contentWidth - viewportWidth);
    }

    // Anchor the campfire at the middle while preserving proportional distances on each side.
    internal static double Project(double x, double minimum, double campfire, double maximum, double width)
    {
        x = Math.Clamp(x, minimum, maximum);
        if (campfire <= minimum || campfire >= maximum)
            return maximum > minimum ? width * ((x - minimum) / (maximum - minimum)) : width / 2;
        return x <= campfire
            ? width / 2 * ((x - minimum) / (campfire - minimum))
            : width / 2 * (1 + (x - campfire) / (maximum - campfire));
    }

    internal static Pin[] Place(double[] sortedAxisPositions, Density density, double contentWidth)
    {
        var pins = new Pin[sortedAxisPositions.Length];
        double spacing = density.PinSpacing;
        double radius = spacing / 2;
        for (int tier = 0; tier < 2; tier++)
        {
            int slots = sortedAxisPositions.Length / 2 + (tier == 0 ? sortedAxisPositions.Length % 2 : 0);
            double nextCenter = radius;
            for (int slot = 0; slot < slots; slot++)
            {
                int index = slot * 2 + tier;
                // Leave a full slot for each subsequent pin. The per-tier bounds guarantee
                // that even identical coordinates can be placed without overlap.
                double lastCenter = contentWidth - radius - (slots - 1 - slot) * spacing;
                double axisX = Math.Clamp(sortedAxisPositions[index], 0, contentWidth);
                double center = Math.Min(Math.Max(axisX, nextCenter), lastCenter);
                pins[index] = new Pin(axisX, center, tier);
                nextCenter = center + spacing;
            }
        }
        return pins;
    }

    internal static (double X, double Y) Tooltip(double x, double y, double width, double height,
        double left, double top, double right, double bottom)
        => (Math.Clamp(x, left, Math.Max(left, right - width)),
            Math.Clamp(y, top, Math.Max(top, bottom - height)));
}
