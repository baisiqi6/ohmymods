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
        if (!float.IsFinite(rect.X) || !float.IsFinite(rect.Y) || !float.IsFinite(rect.Width) || !float.IsFinite(rect.Height)
            || rect.X < 0 || rect.Y < 0 || rect.Width < 0 || rect.Height < 0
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

static void CheckDesktopViewport(ModPanelLayout.DesktopViewport viewport, float screenWidth, float screenHeight,
    float expectedScale, float expectedPanelWidth, float expectedPanelHeight)
{
    foreach (float value in new[] { viewport.Scale, viewport.CanvasWidth, viewport.CanvasHeight,
        viewport.PanelWidth, viewport.PanelHeight, viewport.PanelX, viewport.PanelY })
    {
        if (!float.IsFinite(value) || value < 0f)
            throw new InvalidOperationException($"Invalid desktop viewport value {value} at {screenWidth}x{screenHeight}.");
    }

    if (viewport.Scale != expectedScale || viewport.Scale < 0.25f || viewport.Scale > 3f)
        throw new InvalidOperationException($"Expected desktop scale {expectedScale}, got {viewport.Scale} at {screenWidth}x{screenHeight}.");
    Equal(screenWidth / expectedScale, viewport.CanvasWidth);
    Equal(screenHeight / expectedScale, viewport.CanvasHeight);
    Equal(expectedPanelWidth, viewport.PanelWidth);
    Equal(expectedPanelHeight, viewport.PanelHeight);
    Equal(viewport.PanelX, viewport.CanvasWidth - viewport.PanelX - viewport.PanelWidth);
    Equal(viewport.PanelY, viewport.CanvasHeight - viewport.PanelY - viewport.PanelHeight);

    float left = viewport.PanelX * viewport.Scale;
    float top = viewport.PanelY * viewport.Scale;
    float right = (viewport.PanelX + viewport.PanelWidth) * viewport.Scale;
    float bottom = (viewport.PanelY + viewport.PanelHeight) * viewport.Scale;
    if (left < 0f || top < 0f || right > screenWidth + 0.01f || bottom > screenHeight + 0.01f
        || Math.Abs(left - (screenWidth - right)) > 0.01f || Math.Abs(top - (screenHeight - bottom)) > 0.01f)
        throw new InvalidOperationException($"Desktop panel outside or off-center at {screenWidth}x{screenHeight}.");

    CheckFrame(viewport.PanelWidth, viewport.PanelHeight);
}

var desktopCases = new (float Width, float Height, float Scale, float PanelWidth, float PanelHeight)[]
{
    (800, 600, 800f / 1120f, 1072, 792),
    (1024, 768, 1024f / 1120f, 1072, 792),
    (1280, 720, 1, 1232, 672),
    (1366, 768, 1, 1240, 720),
    (1920, 1080, 1, 1240, 940),
    (1920, 1200, 1200f / 1080f, 1240, 940),
    (2560, 1440, 1440f / 1080f, 1240, 940),
    (2560, 1600, 1600f / 1080f, 1240, 940),
    (3024, 1654, 1654f / 1080f, 1240, 940),
    (3440, 1440, 1440f / 1080f, 1240, 940),
    (3840, 2160, 2, 1240, 940),
    (5120, 2880, 2880f / 1080f, 1240, 940),
    (7680, 4320, 3, 1240, 940),
    (1100, 1400, 1100f / 1120f, 1072, 940),
    (1200, 1600, 1, 1152, 940),
};
foreach (var test in desktopCases)
{
    var viewport = new ModPanelLayout.DesktopViewport(test.Width, test.Height);
    CheckDesktopViewport(viewport, test.Width, test.Height, test.Scale, test.PanelWidth, test.PanelHeight);
}

var retina = new ModPanelLayout.DesktopViewport(3024f, 1654f);
Equal(0.87f, retina.PanelHeight * retina.Scale / 1654f);
Console.WriteLine($"PASS {desktopCases.Length} desktop viewport resolution cases");

var degenerateCases = new (float Width, float Height, float NormalizedWidth, float NormalizedHeight,
    float PanelWidth, float PanelHeight)[]
{
    (0, 0, 1, 1, 0, 0),
    (-100, -200, 1, 1, 0, 0),
    (float.NaN, float.NaN, 1, 1, 0, 0),
    (float.PositiveInfinity, float.PositiveInfinity, 1, 1, 0, 0),
    (float.NaN, 600, 1, 600, 0, 940),
    (800, float.NaN, 800, 1, 1240, 0),
    (float.PositiveInfinity, 600, 1, 600, 0, 940),
    (800, float.PositiveInfinity, 800, 1, 1240, 0),
    (float.NegativeInfinity, 0.5f, 1, 1, 0, 0),
    (1, 1, 1, 1, 0, 0),
};
foreach (var test in degenerateCases)
{
    var viewport = new ModPanelLayout.DesktopViewport(test.Width, test.Height);
    CheckDesktopViewport(viewport, test.NormalizedWidth, test.NormalizedHeight, 0.25f, test.PanelWidth, test.PanelHeight);
}
Console.WriteLine($"PASS {degenerateCases.Length} desktop viewport degenerate cases");

foreach (float rowWidth in new[] { 972f, 600f, 300f, 20f, 8f, 0f })
{
    float split = ModPanelLayout.CompositeSplitX(rowWidth);
    float toggleWidth = ModPanelLayout.CompositeToggleWidth(rowWidth);
    if (toggleWidth > 0f && 4f + toggleWidth > split - 3.999f)
        throw new InvalidOperationException($"Composite toggle overlaps minus button at width {rowWidth}: {4f + toggleWidth} vs {split}");
}
Console.WriteLine("PASS 6 composite hit-rect disjoint cases");
