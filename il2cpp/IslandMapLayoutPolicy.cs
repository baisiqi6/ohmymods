using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal static class IslandMapLayoutPolicy
{
    internal const int AxisWidth = 512, MapWidth = 560, MapHeight = 248, BasePinSpacing = 22, PinIconSize = 16;
    internal const int AxisY = 124, ScrollbarY = MapHeight - 28, ScrollbarHeight = 10;
    internal const int SideInset = (MapWidth - AxisWidth) / 2;
    internal const int PlayerMarkerWidth = 15, PlayerMarkerHeight = 21, PlayerMarkerTop = AxisY - PlayerMarkerHeight;
    internal const int DroppedCrownSize = 14, DroppedCrownCenterY = AxisY + 7;
    internal const int ControlY = 16, ControlSize = 20, ModeInset = 72, CloseInset = 48;

    private static readonly int[] UpperInnerLanes = { 103, 106, 109, 112, 115 };
    private static readonly int[] UpperOuterLanes = { 62, 64, 66, 68 };
    private static readonly int[] LowerInnerLanes = { 146, 144, 142, 140 };
    private static readonly int[] LowerOuterLanes = { 186, 184, 182, 180 };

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

    internal readonly struct LeaderRoute
    {
        internal readonly double AnchorX, PinX, PinY, InnerEdgeY, ElbowY;
        internal readonly int Tier, Lane;
        internal readonly bool HasOffset;

        internal LeaderRoute(double anchorX, double pinX, double pinY, double innerEdgeY, double elbowY,
            int tier, int lane, bool hasOffset)
        {
            AnchorX = anchorX;
            PinX = pinX;
            PinY = pinY;
            InnerEdgeY = innerEdgeY;
            ElbowY = elbowY;
            Tier = tier;
            Lane = lane;
            HasOffset = hasOffset;
        }
    }

    internal static int IntegerScale(int screenWidth, int screenHeight)
        => Math.Max(1, Math.Min((screenWidth - 48) / MapWidth, (screenHeight - 64) / MapHeight));

    internal static Density ForCount(int count)
    {
        double slots = Math.Ceiling(count / 2d);
        if (count <= 46) return new Density(AxisWidth, BasePinSpacing);
        if (count <= 68) return new Density(AxisWidth, Math.Max(15d, (AxisWidth - 2d) / slots));
        return new Density(slots * 18d, 18d);
    }

    internal static double DetailedWidth(double worldSpan)
        => Math.Clamp(worldSpan * 8, 3.5 * AxisWidth, 7.0 * AxisWidth);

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

    internal static int PinCenterY(int tier, bool upper) => AxisY + (upper ? -(32 + tier * 40) : 32 + tier * 40);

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
        double minU = spacing / 2;
        int fullPairs = sortedAxisPositions.Length / 2;
        var blocks = new (double Sum, int Count)[fullPairs + sortedAxisPositions.Length % 2];
        for (int tier = 0; tier < 2; tier++)
        {
            int slots = tier == 0 ? blocks.Length : fullPairs;
            double maxU = Math.Max(minU, contentWidth - minU - (slots - 1) * spacing);
            int blockCount = 0;
            // Subtract the slot spacing so monotonic block means enforce spacing in pin coordinates.
            for (int slot = 0; slot < slots; slot++)
            {
                int index = slot * 2 + tier;
                double axisX = Math.Clamp(sortedAxisPositions[index], 0, contentWidth);
                pins[index] = new Pin(axisX, axisX, tier);
                blocks[blockCount++] = (axisX - slot * spacing, 1);
                while (blockCount > 1)
                {
                    var previous = blocks[blockCount - 2];
                    var current = blocks[blockCount - 1];
                    if (previous.Sum / previous.Count <= current.Sum / current.Count) break;
                    blocks[blockCount - 2] = (previous.Sum + current.Sum, previous.Count + current.Count);
                    blockCount--;
                }
            }

            int placed = 0;
            for (int block = 0; block < blockCount; block++)
            {
                var (sum, count) = blocks[block];
                double u = Math.Clamp(sum / count, minU, maxU);
                int end = placed + count;
                for (; placed < end; placed++)
                {
                    int index = placed * 2 + tier;
                    pins[index] = new Pin(pins[index].AxisX, u + placed * spacing, tier);
                }
            }
        }
        return pins;
    }

    internal static LeaderRoute[] RouteLeaders(Pin[] pins, double pinSize, bool upper)
    {
        var routes = new LeaderRoute[pins.Length];
        var inner = new List<(int Index, double Start, double End)>();
        var outer = new List<(int Index, double Start, double End)>();
        for (int i = 0; i < pins.Length; i++)
        {
            var pin = pins[i];
            if (Math.Abs(pin.CenterX - pin.AxisX) <= 1.5)
            {
                WriteRoute(i, -1, 0);
                continue;
            }
            var intervals = pin.Tier == 0 ? inner : outer;
            intervals.Add((i, Math.Min(pin.AxisX, pin.CenterX), Math.Max(pin.AxisX, pin.CenterX)));
        }
        AssignLanes(inner, upper ? UpperInnerLanes : LowerInnerLanes);
        AssignLanes(outer, upper ? UpperOuterLanes : LowerOuterLanes);
        return routes;

        void AssignLanes(List<(int Index, double Start, double End)> intervals, int[] lanes)
        {
            intervals.Sort((a, b) =>
            {
                int order = a.Start.CompareTo(b.Start);
                return order != 0 ? order : a.End.CompareTo(b.End);
            });
            var laneEnd = new double[lanes.Length];
            Array.Fill(laneEnd, double.NegativeInfinity);
            foreach (var (index, start, end) in intervals)
            {
                int earliest = 0;
                int lane = 0;
                for (; lane < lanes.Length; lane++)
                {
                    if (laneEnd[lane] + 2 <= start) break;
                    if (laneEnd[lane] < laneEnd[earliest]) earliest = lane;
                }
                if (lane == lanes.Length) lane = earliest;
                laneEnd[lane] = Math.Max(laneEnd[lane], end);
                WriteRoute(index, lane, lanes[lane]);
            }
        }

        void WriteRoute(int index, int lane, double elbowY)
        {
            var pin = pins[index];
            double pinY = PinCenterY(pin.Tier, upper);
            double innerEdgeY = pinY + (upper ? pinSize / 2 : -pinSize / 2);
            routes[index] = new LeaderRoute(pin.AxisX, pin.CenterX, pinY, innerEdgeY,
                lane < 0 ? innerEdgeY : elbowY, pin.Tier, lane, lane >= 0);
        }
    }

    // Keep the 1px vertical stem and 3x3 axis node inside the clipped viewport at extreme map edges.
    internal static (double StemX, double DotLeft) ClampLeaderAnchor(double anchorX, double contentWidth)
    {
        double stemX = Math.Clamp(anchorX, 0, Math.Max(0, contentWidth - 1));
        double dotLeft = Math.Clamp(stemX - 1, 0, Math.Max(0, contentWidth - 3));
        return (stemX, dotLeft);
    }

    internal static (double X, double Y) Tooltip(double x, double y, double width, double height,
        double left, double top, double right, double bottom)
        => (Math.Clamp(x, left, Math.Max(left, right - width)),
            Math.Clamp(y, top, Math.Max(top, bottom - height)));

    // Place the hover plaque horizontally beside the pin, away from its leader leg whenever possible.
    internal static (double X, double Y) TooltipBesidePin(double pinLeft, double pinRight, double pinCenterY,
        double anchorScreenX, double width, double height, double minX, double minY, double maxX, double maxY)
    {
        const double gap = 4;
        double pinCenterX = (pinLeft + pinRight) / 2;
        double rightX = pinRight + gap;
        double leftX = pinLeft - width - gap;
        bool preferRight = anchorScreenX <= pinCenterX;
        double preferredX = preferRight
            ? (rightX + width <= maxX || leftX < minX ? rightX : leftX)
            : (leftX >= minX || rightX + width > maxX ? leftX : rightX);
        return Tooltip(preferredX, pinCenterY - height / 2, width, height, minX, minY, maxX, maxY);
    }
}
