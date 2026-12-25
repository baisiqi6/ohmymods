using System;
using KingdomEnhancedMod;

static void Equal(float expected, float actual)
{
    if (!(Math.Abs(expected - actual) < 0.001f))
        throw new InvalidOperationException($"Expected {expected}, got {actual}.");
}

static void CheckGrid(float panelWidth, int tabCount, float tabWidth, params int[] tabsPerRow)
{
    const float top = 115f;
    var grid = new ModPanelLayout.TabGrid(panelWidth, top, tabCount);
    int index = 0;
    for (int row = 0; row < tabsPerRow.Length; row++)
    {
        for (int column = 0; column < tabsPerRow[row]; column++)
        {
            var rect = grid.TabRect(index++);
            Equal(24f + column * (tabWidth + 8f), rect.X);
            Equal(top + row * 48f, rect.Y);
            Equal(tabWidth, rect.Width);
            Equal(40f, rect.Height);
            if (rect.X + rect.Width > panelWidth - 24f + 0.001f)
                throw new InvalidOperationException("Tab extends into the panel margin.");
        }
    }
    Equal(tabCount, index);
    Equal(top + (tabsPerRow.Length == 0 ? 0f : tabsPerRow.Length * 48f - 8f) + 12f, grid.ViewportTop);
}

CheckGrid(1240f, 10, 232f, 5, 5);
CheckGrid(1240f, 11, 192f, 6, 5);
CheckGrid(1240f, 12, 192f, 6, 6);
CheckGrid(508f, 10, 148f, 3, 3, 2, 2);
CheckGrid(507f, 10, 225.5f, 2, 2, 2, 2, 2);
CheckGrid(200f, 3, 152f, 1, 1, 1);
CheckGrid(180f, 2, 132f, 1, 1);
CheckGrid(1240f, 0, 0f);
Console.WriteLine("PASS 8 tab grid cases");

Equal(162f, ModPanelLayout.BadgeWidth(1000f, 60f));
Equal(202f, ModPanelLayout.BadgeWidth(1000f, 178f));
Equal(440f, ModPanelLayout.BadgeWidth(1000f, 500f));
Console.WriteLine("PASS 3 badge width cases");

var shortCard = new ModPanelLayout.CardRows(34f, 32f, 0f, 28f);
Equal(51f, shortCard.ControlTop);
Equal(88f, shortCard.HelpTop);
Equal(122f, shortCard.Height);

var longHelp = new ModPanelLayout.CardRows(34f, 32f, 0f, 68f);
Equal(88f, longHelp.HelpTop);
Equal(162f, longHelp.Height);

var longStatus = new ModPanelLayout.CardRows(34f, 32f, 65f, 48f);
Equal(51f, longStatus.ControlTop);
Equal(124f, longStatus.HelpTop);
Equal(178f, longStatus.Height);

var wrappedBadge = new ModPanelLayout.CardRows(34f, 62f, 31f, 28f);
Equal(81f, wrappedBadge.ControlTop);
Equal(120f, wrappedBadge.HelpTop);
Equal(154f, wrappedBadge.Height);
Console.WriteLine("PASS 4 card row cases");

static void CheckFrame(float width, float height)
{
    var frame = new ModPanelLayout.CampfireFrame(width, height);
    foreach (var rect in new[] { frame.Navigation, frame.Main, frame.Header, frame.Viewport, frame.Footer })
    {
        if (rect.X < 0 || rect.Y < 0 || rect.Width < 0 || rect.Height < 0
            || rect.X + rect.Width > Math.Max(0, width) + .001f
            || rect.Y + rect.Height > Math.Max(0, height) + .001f)
            throw new InvalidOperationException($"Campfire frame outside {width}x{height}: {rect}");
    }
    Equal(Math.Min(204f, Math.Max(0, width)), frame.Navigation.Width);
    Equal(Math.Min(8f, Math.Max(0, width - 204f)), frame.Main.X - frame.Navigation.Width);
    Equal(frame.Header.Y + frame.Header.Height, frame.Viewport.Y);
    Equal(frame.Viewport.Y + frame.Viewport.Height, frame.Footer.Y);
    if (width >= 212 && height >= 148)
    {
        Equal(width - 212, frame.Main.Width);
        Equal(44, frame.Footer.Height);
        Equal(90, frame.Viewport.Y);
        Equal(height - 148, frame.Viewport.Height);
    }
}

CheckFrame(1240, 940);
CheckFrame(1072, 672);
CheckFrame(220, 100);
CheckFrame(100, 20);
CheckFrame(0, 0);
CheckFrame(-10, -20);
Console.WriteLine("PASS 6 campfire frame cases");

foreach (float rowWidth in new[] { 972f, 600f, 300f, 20f, 8f, 0f })
{
    float split = ModPanelLayout.CompositeSplitX(rowWidth);
    float toggleWidth = ModPanelLayout.CompositeToggleWidth(rowWidth);
    if (toggleWidth > 0f && 4f + toggleWidth > split - 3.999f)
        throw new InvalidOperationException($"Composite toggle overlaps minus button at width {rowWidth}: {4f + toggleWidth} vs {split}");
}
Console.WriteLine("PASS 6 composite hit-rect disjoint cases");
