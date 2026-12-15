using System;

namespace KingdomEnhancedMod;

internal static class IslandMapLayoutPolicy
{
    internal const int AxisWidth = 512, MapWidth = 560, MapHeight = 216, BasePinSpacing = 24;
    internal const int SideInset = (MapWidth - AxisWidth) / 2;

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
