using System.Buffers.Binary;
using System.IO.Compression;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.IslandMapAtlasContract;
using static KingdomEnhancedMod.IslandMapLayoutPolicy;

string root = AppContext.BaseDirectory;
while (!Directory.Exists(Path.Combine(root, "il2cpp", "Assets")))
    root = Directory.GetParent(root)?.FullName ?? throw new DirectoryNotFoundException("Repository root");

bool generate = args.SequenceEqual(new[] { "--generate" });
string previewPath = args.Length == 2 && args[0] == "--preview" ? args[1] : null;
string placeholderDir = generate ? Directory.CreateTempSubdirectory("island-map-v3-").FullName : string.Empty;
foreach (var atlas in Enum.GetValues<Atlas>())
{
    string file = Path.Combine(root, "il2cpp", "Assets", FileName(atlas));
    var (width, height) = atlas switch
    {
        Atlas.Parchment => (512, 352), Atlas.Icons => (512, 288), _ => (128, 64)
    };
    Check(Size(atlas) == (width, height), "atlas contract dimensions");
    ValidateAtlas(atlas, File.ReadAllBytes(file), width, height, approved: true);
    byte[] placeholder = GeneratePlaceholder(atlas);
    ValidateAtlas(atlas, placeholder, width, height, approved: false);
    if (generate) File.WriteAllBytes(Path.Combine(placeholderDir, FileName(atlas)), placeholder);
    Console.WriteLine($"PASS {FileName(atlas)} {width}×{height} RGBA8 (approved and placeholder)");
}
if (generate) Console.WriteLine($"Generated placeholders in {placeholderDir}");

Check((int)IslandMapIcon.OilFireTower == 82 && (int)IslandMapIcon.WallBronze == 83
    && (int)IslandMapIcon.WallSilver == 84 && (int)IslandMapIcon.Farmland == 85, "stable icon IDs");
Check(UsedCells(Atlas.Parchment).Count() == 27 && UsedCells(Atlas.Icons).Count() == 110
    && UsedCells(Atlas.Tooltip).Count() == 22, "complete V3 cell inventories");
Check(DetailedWidth(200) == 1792 && DetailedWidth(320) == 2560 && DetailedWidth(512) == 3584,
    "detailed width spans 3.5 to 7 viewport widths");
Check(CenterScrollX(1200, 512, 1536) == 944 && CenterScrollX(0, 512, 1536) == 0
    && CenterScrollX(1536, 512, 1536) == 1024 && CenterScrollX(64, 512, 256) == 0, "centering and scroll bounds");
double thumb = ScrollThumbWidth(512, 2048);
Check(thumb == 128 && ScrollFromThumb(192, 512, 2048) == 768
    && ScrollFromThumb(-10, 512, 2048) == 0 && ScrollFromThumb(500, 512, 2048) == 1536, "thumb travel and clamping");
Check(MapHeight == 248 && AxisY == 124 && SideInset == 24
    && PlayerMarkerTop == 103 && DroppedCrownCenterY == 131, "map and axis marker geometry");
Check(PinCenterY(0, true) == 92 && PinCenterY(1, true) == 52
    && PinCenterY(0, false) == 156 && PinCenterY(1, false) == 196, "two tracks and two tiers");
double topRoman = RomanTop(52, PinIconSize, true);
Check(topRoman == 30 && topRoman >= 28 && 52 - PinIconSize / 2 >= ControlY + ControlSize + 8
    && RomanTop(92, PinIconSize, true) == 70
    && RomanTop(156, PinIconSize, false) == 166 && RomanTop(196, PinIconSize, false) == 206
    && RomanTop(196, PinIconSize, false) + 12 + 2 <= ScrollbarY
    && ScrollbarY == 220 && ScrollbarY + ScrollbarHeight == 230, "Roman offsets and top/bottom clearance");
var forests = BuildForestSegments(-100, 0, 300, 1920, new (double, double)[]
{
    (50, 100), (-30, 50), (-200, -50), (100, 150), (200, 500),
    (480, 500), (double.NaN, 30), (160, 160), (180, 170)
});
var expectedForests = new[] { (0d, 480d), (672d, 1440d), (1600d, 1920d) };
Check(forests.Count == expectedForests.Length && forests.Zip(expectedForests).All(pair =>
    Math.Abs(pair.First.Start - pair.Second.Item1) < 1e-8 && Math.Abs(pair.First.End - pair.Second.Item2) < 1e-8),
    "forest intervals clip, project, sort, and merge across the campfire");
Check(BuildForestSegments(-100, 0, 300, 1920, Array.Empty<(double, double)>()).Count == 0, "cleared island");
Console.WriteLine("PASS V3 cell inventory, forest projection, Detailed width, centering, and scrollbar geometry");

Check(Enumerable.Range(0, 7).Select(StripIndexForBiome).SequenceEqual(new[] { 0, 1, 2, 3, 0, 4, 5 }), "biome mapping");
Check(StripIndexForBiome(-1) == 0 && StripIndexForBiome(7) == 0, "unknown biome fallback");
Check(IntegerScale(1280, 720) == 2 && IntegerScale(1920, 1080) == 3
    && IntegerScale(2560, 1440) == 4 && IntegerScale(3840, 2160) == 6
    && IntegerScale(320, 180) == 1, "integer display scale");
Check(Project(-250, -250, 10, 50, 512) == 0 && Project(10, -250, 10, 50, 512) == 256
    && Project(50, -250, 10, 50, 512) == 512 && Project(30, -250, 10, 50, 512) == 384, "asymmetric island projection");
Check(Tooltip(-12, -4, 68, 46, 0, 0, MapWidth, MapHeight) == (0, 0)
    && Tooltip(559, 247, 68, 46, 0, 0, MapWidth, MapHeight) == (492, 202), "tooltip clamps full footprint");
Check(ForCount(46).PinSpacing == 22 && ForCount(46).PinDisplayScale == 1
    && ForCount(47).PinSpacing == (AxisWidth - 2d) / 24
    && ForCount(68).PinSpacing == 15 && !ForCount(68).NeedsHorizontalScroll
    && ForCount(69).ContentWidth == 630 && ForCount(69).PinDisplayScale == 18d / 22
    && ForCount(int.MaxValue).ContentWidth == 19327352832d, "density thresholds and width arithmetic");

var random = new Random(625);
foreach (int count in Enumerable.Range(0, 121).Append(4097).Append(100001))
{
    var density = ForCount(count);
    var ordered = new double[count];
    foreach (double bound in new[] { 0d, density.ContentWidth / 2, density.ContentWidth })
    {
        Array.Fill(ordered, bound);
        CheckPins(ordered, density, density.ContentWidth);
    }
    for (int i = 0; i < count; i++) ordered[i] = random.NextDouble() * density.ContentWidth;
    Array.Sort(ordered);
    CheckPins(ordered, density, density.ContentWidth);
    CheckPins(ordered, density, ForCount(count + 35).ContentWidth);
    var detailed = ForDetailedCount(count, DetailedWidth(512));
    for (int i = 0; i < ordered.Length; i++) ordered[i] *= detailed.ContentWidth / density.ContentWidth;
    CheckPins(ordered, detailed, detailed.ContentWidth);
}
Console.WriteLine("PASS layout projection, density, bounds, coincident landmarks, tooltip and scale");

foreach (double[] cluster in new[] { new[] { 100d, 102, 104, 106, 108 }, new[] { 100d, 100, 100, 100 } })
{
    var positions = cluster.SelectMany(x => new[] { x, x }).Append(220d).Append(220d).ToArray();
    var placed = Place(positions, ForCount(positions.Length), AxisWidth);
    for (int tier = 0; tier < 2; tier++)
    {
        var centers = placed.Where(pin => pin.Tier == tier).Select(pin => pin.CenterX).ToArray();
        Check(Math.Abs(centers.Take(cluster.Length).Average() - cluster.Average()) < 1e-6, "PAVA preserves cluster centroid");
        Check(centers[0] < cluster[0] && centers[^2] > cluster[^1], "PAVA spreads the dense cluster in both directions");
        Check(centers[^1] == 220, "PAVA leaves the isolated landmark fixed");
    }
}
Console.WriteLine("PASS PAVA preserves cluster centroids and isolated landmarks");

double cityWidth = DetailedWidth(640);
var cityUpper = Place(Enumerable.Range(0, 16).Select(i => 1650d + i * 4)
    .Concat(Enumerable.Range(0, 8).Select(i => 1880d + i * 6)).ToArray(), ForDetailedCount(24, cityWidth), cityWidth);
var cityLower = Place(Enumerable.Range(0, 8).Select(i => 1760d + i * 4).ToArray(), ForDetailedCount(8, cityWidth), cityWidth);
var upperRoutes = RouteLeaders(cityUpper, PinIconSize, upper: true);
var lowerRoutes = RouteLeaders(cityLower, PinIconSize, upper: false);
CheckCityRoutes(cityUpper, upperRoutes, upper: true);
CheckCityRoutes(cityLower, lowerRoutes, upper: false);

var fourOverlaps = RouteLeaders(Enumerable.Range(0, 4).Select(i => new Pin(100 + i * 2, 200 + i * 22, 1)).ToArray(),
    PinIconSize, upper: true);
Check(fourOverlaps.Select(route => route.ElbowY).SequenceEqual(new[] { 62d, 64, 66, 68 }),
    "four simultaneous intervals have four distinct lanes");
var straight = RouteLeaders(new[] { new Pin(100, 101.5, 0) }, PinIconSize, upper: true)[0];
Check(!straight.HasOffset && straight.Lane == -1 && straight.ElbowY == straight.InnerEdgeY, "straight leader ends at the icon edge");
Console.WriteLine("PASS leader lanes separate overlapping city intervals and clear icon and Roman bands");

if (previewPath != null)
{
    RenderPreview(root, previewPath, cityWidth, upperRoutes, lowerRoutes);
    Console.WriteLine($"Wrote 1:1 preview {MapWidth}×{MapHeight} to {previewPath}");
}

static void CheckCityRoutes(Pin[] pins, LeaderRoute[] routes, bool upper)
{
    var lanes = upper ? new[] { new[] { 103, 106, 109, 112, 115 }, new[] { 62, 64, 66, 68 } }
        : new[] { new[] { 146, 144, 142, 140 }, new[] { 186, 184, 182, 180 } };
    int overlapPairs = 0;
    for (int i = 0; i < routes.Length; i++)
    {
        var route = routes[i];
        var pin = pins[i];
        Check(route.AnchorX == pin.AxisX && route.PinX == pin.CenterX && route.Tier == pin.Tier
            && route.PinY == PinCenterY(pin.Tier, upper)
            && route.InnerEdgeY == route.PinY + (upper ? PinIconSize / 2 : -PinIconSize / 2), "route follows its pin");
        if (!route.HasOffset) continue;
        Check(route.ElbowY == lanes[route.Tier][route.Lane], "elbow uses dedicated lane");
        foreach (int tier in new[] { 0, 1 })
        {
            double centerY = PinCenterY(tier, upper);
            double iconTop = centerY - PinIconSize / 2d, romanTop = RomanTop(centerY, PinIconSize, upper);
            Check(route.ElbowY + 1 <= iconTop || route.ElbowY >= iconTop + PinIconSize, "horizontal stroke clears every icon band");
            Check(route.ElbowY + 1 <= romanTop || route.ElbowY >= romanTop + 12, "horizontal stroke clears every Roman band");
        }
        for (int j = 0; j < i; j++)
        {
            var other = routes[j];
            if (!other.HasOffset || other.Tier != route.Tier) continue;
            double left = Math.Min(route.AnchorX, route.PinX), right = Math.Max(route.AnchorX, route.PinX);
            double otherLeft = Math.Min(other.AnchorX, other.PinX), otherRight = Math.Max(other.AnchorX, other.PinX);
            if (right + 2 <= otherLeft || otherRight + 2 <= left) continue;
            Check(route.ElbowY != other.ElbowY, "overlapping intervals and their 2px gaps never share a lane");
            overlapPairs++;
        }
    }
    Check(overlapPairs > 0, "city fixture exercises lane separation");

    foreach (double testWidth in new[] { (double)AxisWidth, DetailedWidth(600) })
    {
        var edgePins = Place(new[] { 0d, testWidth }, ForCount(2), testWidth);
        foreach (bool upperTrack in new[] { true, false })
        {
            foreach (var edgeRoute in RouteLeaders(edgePins, PinIconSize, upperTrack))
            {
                var (stemX, dotLeft) = ClampLeaderAnchor(edgeRoute.AnchorX, testWidth);
                int stem = (int)Math.Round(stemX, MidpointRounding.AwayFromZero);
                int dot = (int)Math.Round(dotLeft, MidpointRounding.AwayFromZero);
                int pinX = (int)Math.Round(edgeRoute.PinX, MidpointRounding.AwayFromZero);
                Check(stem >= 0 && stem + 1 <= testWidth, "endpoint leader stem fits inside clipped viewport");
                Check(dot >= 0 && dot + 3 <= testWidth, "endpoint axis node fits inside clipped viewport");
                Check(stem >= dot && stem <= dot + 2, "endpoint stem connects directly to its axis node");
                if (edgeRoute.HasOffset)
                {
                    int barLeft = Math.Min(pinX, stem), barWidth = Math.Abs(pinX - stem) + 1;
                    Check(barLeft >= 0 && barLeft + barWidth <= testWidth, "endpoint elbow stays inside viewport");
                    Check(barLeft <= stem && stem < barLeft + barWidth && barLeft <= pinX && pinX < barLeft + barWidth,
                        "endpoint elbow connects pin leg and clamped stem");
                }
            }
        }
    }

    var (txRight, tyRight) = TooltipBesidePin(292, 308, PinCenterY(0, true), 250, 124, 32, 0, 0, MapWidth, MapHeight);
    Check(txRight >= 312 && txRight + 124 <= MapWidth && tyRight == PinCenterY(0, true) - 16,
        "left-offset leader places tooltip to the right of pin without covering leader");
    var (txLeft, _) = TooltipBesidePin(192, 208, PinCenterY(0, true), 240, 124, 32, 0, 0, MapWidth, MapHeight);
    Check(txLeft + 124 <= 188 && txLeft >= 0,
        "right-offset leader places tooltip to the left of pin without covering leader");
    var (_, tyLowerProgress) = TooltipBesidePin(292, 308, PinCenterY(1, false), 292, 124, 44, 0, 0, MapWidth, MapHeight);
    Check(tyLowerProgress + 44 <= ScrollbarY,
        "lower outer progress tooltip stays clear of the scrollbar");
    var (txRightClamp, _) = TooltipBesidePin(500, 516, PinCenterY(1, true), 470, 124, 32, 0, 0, MapWidth, MapHeight);
    Check(txRightClamp >= 0 && txRightClamp + 124 <= 496,
        "right-edge pin falls back to left-side tooltip inside viewport");
}

static void CheckPins(double[] ordered, Density density, double width)
{
    var pins = Place(ordered, density, width);
    double iconSize = PinIconSize * density.PinDisplayScale;
    double scale = density.PinDisplayScale;
    double markerTop = PlayerMarkerTop, markerBottom = PlayerMarkerTop + PlayerMarkerHeight;
    double crownTop = DroppedCrownCenterY - DroppedCrownSize / 2d, crownBottom = DroppedCrownCenterY + DroppedCrownSize / 2d;
    Check(markerBottom <= crownTop + 1e-8, "player marker clears dropped crown vertically");
    for (int i = 0; i < pins.Length; i++)
    {
        var pin = pins[i];
        Check(pin.Tier == i % 2 && pin.AxisX == ordered[i], "stable tiers and true anchor");
        Check(pin.CenterX >= density.PinSpacing / 2 - 1e-8
            && pin.CenterX + density.PinSpacing / 2 <= width + 1e-8, "pin stays in bounds");
        if (i >= 2)
            Check(pin.CenterX - pins[i - 2].CenterX >= density.PinSpacing - 1e-8, "same-tier pins never overlap");
    }

    if (pins.Length > 200) return;
    foreach (bool upper in new[] { false, true })
    {
        var boxes = new List<(double Left, double Top, double Right, double Bottom)>(pins.Length * 2);
        foreach (var pin in pins)
        {
            double cy = PinCenterY(pin.Tier, upper);
            double iconTop = cy - iconSize / 2, iconBottom = cy + iconSize / 2;
            boxes.Add((pin.CenterX - iconSize / 2, iconTop, pin.CenterX + iconSize / 2, iconBottom));
            Check(iconBottom <= markerTop + 1e-8 || iconTop >= markerBottom - 1e-8,
                "landmark never overlaps player marker at shared X");
            Check(iconBottom <= crownTop + 1e-8 || iconTop >= crownBottom - 1e-8,
                "landmark never overlaps dropped crown at shared X");
            if (upper && pin.Tier == 1)
                Check(iconTop >= ControlY + ControlSize - 1e-8, "upper tier 1 icon clears top-right controls");
            double romanTop = RomanTop(cy, iconSize, upper);
            boxes.Add((pin.CenterX - 8 * scale, romanTop, pin.CenterX + 8 * scale, romanTop + 12 * scale));
            Check(romanTop >= 28 - 1e-8 && romanTop + 12 * scale <= ScrollbarY - 2 + 1e-8, "Roman badges keep viewport clearance");
        }
        for (int i = 0; i < boxes.Count; i++)
            for (int j = i + 1; j < boxes.Count; j++)
            {
                var a = boxes[i];
                var b = boxes[j];
                bool separate = a.Right <= b.Left + 1e-8 || b.Right <= a.Left + 1e-8
                    || a.Bottom <= b.Top + 1e-8 || b.Bottom <= a.Top + 1e-8;
                Check(separate, $"pin or Roman box overlap on {(upper ? "upper" : "lower")} track");
            }
    }
}

static void RenderPreview(string root, string path, double contentWidth, LeaderRoute[] upper, LeaderRoute[] lower)
{
    var atlases = new[] { Atlas.Parchment, Atlas.Icons }.ToDictionary(atlas => atlas, atlas =>
    {
        var (width, height) = Size(atlas);
        return Decode(File.ReadAllBytes(Path.Combine(root, "il2cpp", "Assets", FileName(atlas))), width, height);
    });
    var pixels = new byte[MapWidth * MapHeight * 4];
    int scroll = (int)CenterScrollX(contentWidth / 2, AxisWidth, contentWidth);
    int origin = SideInset - scroll;
    bool clipToViewport = false;
    Blit(Atlas.Parchment, Scroll, 0, 0, MapWidth, MapHeight, sliced: true);
    clipToViewport = true;
    Blit(Atlas.Parchment, ClearedGround, origin, AxisY - 12, (int)contentWidth, 16, tiled: true);
    Blit(Atlas.Parchment, Territory, 46, AxisY - 6, 457, 12, tiled: true, tint: (1, 1, 1, 0.55));
    var canopy = ForestCanopy(StripIndexForBiome(6));
    Blit(Atlas.Parchment, canopy, SideInset, AxisY - canopy.Height, 28, canopy.Height, tiled: true);
    Blit(Atlas.Parchment, SparseEdgeTree, SideInset + 28, AxisY - SparseEdgeTree.Height, 12, SparseEdgeTree.Height);
    Blit(Atlas.Parchment, SparseEdgeTree, 496, AxisY - SparseEdgeTree.Height, 12, SparseEdgeTree.Height);
    Blit(Atlas.Parchment, canopy, 508, AxisY - canopy.Height, 28, canopy.Height, tiled: true);

    var highlighted = upper[7];
    for (int i = 0; i < upper.Length; i++)
        if (i != 7) DrawLeader(upper[i], false);
    foreach (var route in lower) DrawLeader(route, false);
    DrawLeader(highlighted, true);

    var upperIcons = new[] { IslandMapIcon.WallStone, IslandMapIcon.TowerNormal, IslandMapIcon.ShopBow,
        IslandMapIcon.ShopHammer, IslandMapIcon.ShopScythe, IslandMapIcon.OilFireTower, IslandMapIcon.Construction,
        IslandMapIcon.Castle, IslandMapIcon.TowerBallista, IslandMapIcon.FarmMailbox, IslandMapIcon.ShopForge,
        IslandMapIcon.WallIron };
    var lowerIcons = new[] { IslandMapIcon.Farmhouse, IslandMapIcon.CitizenHouse, IslandMapIcon.Farmhouse,
        IslandMapIcon.ChestGem, IslandMapIcon.Farmhouse, IslandMapIcon.BeggarCamp, IslandMapIcon.HermitDemolisher,
        IslandMapIcon.Merchant };
    for (int i = 0; i < upper.Length; i++)
    {
        var icon = upperIcons[i % upperIcons.Length];
        DrawPin(upper[i], icon, true, icon switch
        {
            IslandMapIcon.Castle => 6, IslandMapIcon.WallIron => 5, IslandMapIcon.WallStone => 3,
            IslandMapIcon.TowerNormal or IslandMapIcon.TowerBallista or IslandMapIcon.OilFireTower => 4, _ => 0
        });
    }
    for (int i = 0; i < lower.Length; i++)
        DrawPin(lower[i], lowerIcons[i], false, lowerIcons[i] == IslandMapIcon.Farmhouse ? 2 : 0);
    Blit(Atlas.Parchment, PlayerMarkerP1, MapWidth / 2 - PlayerMarkerWidth / 2, PlayerMarkerTop,
        PlayerMarkerWidth, PlayerMarkerHeight);
    Blit(Atlas.Icons, Icon(IslandMapIcon.CrownP2), 395, DroppedCrownCenterY - DroppedCrownSize / 2,
        DroppedCrownSize, DroppedCrownSize);
    Blit(Atlas.Icons, HoverBracket, origin + Round(highlighted.PinX) - PinIconSize / 2,
        Round(highlighted.PinY) - PinIconSize / 2, PinIconSize, PinIconSize);
    clipToViewport = false;
    Blit(Atlas.Parchment, ModeButtonOverview(false), MapWidth - ModeInset, ControlY, ControlSize, ControlSize);
    Blit(Atlas.Parchment, CloseButton(false), MapWidth - CloseInset, ControlY, ControlSize, ControlSize);
    Blit(Atlas.Parchment, ScrollTrack, SideInset, ScrollbarY, AxisWidth, ScrollbarHeight, sliced: true);
    double thumb = ScrollThumbWidth(AxisWidth, contentWidth);
    int thumbX = Round((AxisWidth - thumb) * scroll / (contentWidth - AxisWidth));
    Blit(Atlas.Parchment, ScrollThumb(false), SideInset + thumbX, ScrollbarY, Round(thumb), ScrollbarHeight, sliced: true);
    WritePreviewPng(path, pixels);

    void DrawLeader(LeaderRoute route, bool hover)
    {
        var (stemX, dotLeft) = ClampLeaderAnchor(route.AnchorX, contentWidth);
        int x = origin + Round(route.PinX), anchor = origin + Round(stemX), dot = origin + Round(dotLeft);
        int edge = Round(route.InnerEdgeY), elbow = Round(route.ElbowY);
        bool upper = elbow < AxisY || (!route.HasOffset && edge < AxisY);
        var color = hover ? (0.84, 0.56, 0.14, 1.0) : (0.46, 0.34, 0.22, route.Tier == 0 ? 0.52 : 0.36);
        int stemTop = upper ? (route.HasOffset ? elbow + 1 : edge) : AxisY + 2;
        int stemBottom = upper ? AxisY - 1 : (route.HasOffset ? elbow : edge);
        Blit(Atlas.Parchment, White, anchor, stemTop, 1, Math.Max(0, stemBottom - stemTop), tint: color);
        if (route.HasOffset)
        {
            Blit(Atlas.Parchment, White, Math.Min(x, anchor), elbow, Math.Abs(x - anchor) + 1, 1, tint: color);
            int legTop = upper ? edge : elbow + 1, legBottom = upper ? elbow : edge;
            Blit(Atlas.Parchment, White, x, legTop, 1, Math.Max(0, legBottom - legTop), tint: color);
        }
        Blit(Atlas.Parchment, White, dot, AxisY - 1, 3, 3,
            tint: (color.Item1, color.Item2, color.Item3, hover ? 1 : 0.72));
    }

    void DrawPin(LeaderRoute route, IslandMapIcon icon, bool upperTrack, int level)
    {
        int left = origin + Round(route.PinX) - PinIconSize / 2;
        int top = Round(route.PinY) - PinIconSize / 2;
        Blit(Atlas.Icons, Icon(icon), left, top, PinIconSize, PinIconSize);
        if (level > 0)
            Blit(Atlas.Icons, Roman(level), left, Round(RomanTop(route.PinY, PinIconSize, upperTrack)), PinIconSize, 12);
        if (icon == IslandMapIcon.Farmhouse)
            Blit(Atlas.Icons, Corner(route.Tier == 0 ? 2 : 3), left, top, 8, 8);
    }

    void Blit(Atlas atlas, Cell cell, int left, int top, int width, int height, bool tiled = false,
        bool sliced = false, (double R, double G, double B, double A)? tint = null)
    {
        var (red, green, blue, opacity) = tint ?? (1d, 1d, 1d, 1d);
        int minX = clipToViewport ? SideInset : 0;
        int maxX = clipToViewport ? SideInset + AxisWidth : MapWidth;
        byte[] source = atlases[atlas];
        for (int y = Math.Max(0, top); y < Math.Min(MapHeight, top + height); y++)
        {
            int srcY = cell.Y + Sample(y - top, height, cell.Height, cell.Top, cell.Bottom);
            for (int x = Math.Max(minX, left); x < Math.Min(maxX, left + width); x++)
            {
                int srcX = cell.X + Sample(x - left, width, cell.Width, cell.Left, cell.Right);
                int src = (srcY * Size(atlas).Width + srcX) * 4;
                int dst = (y * MapWidth + x) * 4;
                double alpha = source[src + 3] * opacity / 255;
                double background = pixels[dst + 3] * (1 - alpha) / 255;
                double combined = alpha + background;
                if (alpha == 0) continue;
                pixels[dst] = (byte)Round((source[src] * red * alpha + pixels[dst] * background) / combined);
                pixels[dst + 1] = (byte)Round((source[src + 1] * green * alpha + pixels[dst + 1] * background) / combined);
                pixels[dst + 2] = (byte)Round((source[src + 2] * blue * alpha + pixels[dst + 2] * background) / combined);
                pixels[dst + 3] = (byte)Round(combined * 255);
            }
        }

        int Sample(int offset, int length, int sourceLength, int start, int end)
        {
            if (tiled) return offset % sourceLength;
            if (!sliced) return (2 * offset + 1) * sourceLength / (2 * length);
            if (offset < start) return offset;
            if (offset >= length - end) return sourceLength - (length - offset);
            return start + (offset - start) * (sourceLength - start - end) / (length - start - end);
        }
    }

    static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}

static void WritePreviewPng(string path, byte[] rgba)
{
    using var compressed = new MemoryStream();
    using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
    {
        for (int y = 0; y < MapHeight; y++)
        {
            zlib.WriteByte(0);
            zlib.Write(rgba, y * MapWidth * 4, MapWidth * 4);
        }
    }

    using var file = File.Create(path);
    file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    Span<byte> header = stackalloc byte[13];
    header.Clear();
    BinaryPrimitives.WriteUInt32BigEndian(header, MapWidth);
    BinaryPrimitives.WriteUInt32BigEndian(header[4..], MapHeight);
    header[8] = 8;
    header[9] = 6;
    Chunk("IHDR"u8, header);
    Chunk("IDAT"u8, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
    Chunk("IEND"u8, ReadOnlySpan<byte>.Empty);

    void Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> bytes)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(word, (uint)bytes.Length);
        file.Write(word);
        file.Write(type);
        file.Write(bytes);
        uint crc = uint.MaxValue;
        foreach (byte value in type) crc = UpdateCrc(crc, value);
        foreach (byte value in bytes) crc = UpdateCrc(crc, value);
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
        file.Write(word);
    }

    // The PNG chunk format requires a CRC over the chunk type and payload.
    static uint UpdateCrc(uint crc, byte value)
    {
        crc ^= value;
        for (int bit = 0; bit < 8; bit++)
            crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0u);
        return crc;
    }
}

static void ValidateAtlas(Atlas atlas, byte[] png, int width, int height, bool approved)
{
    byte[] actual = Decode(png, width, height);
    var owned = new bool[width * height];
    foreach (var cell in UsedCells(atlas))
    {
        Check(cell.X >= 0 && cell.Y >= 0 && cell.X + cell.Width <= width && cell.Y + cell.Height <= height,
            "atlas cell bounds");
        bool opaque = false;
        for (int y = cell.Y; y < cell.Y + cell.Height; y++)
            for (int x = cell.X; x < cell.X + cell.Width; x++)
            {
                int index = y * width + x;
                Check(!owned[index], "atlas cells never overlap");
                owned[index] = true;
                opaque |= Alpha(x, y) == 255;
            }
        Check(opaque, $"active cell {atlas}:{cell.X},{cell.Y} contains opaque pixels");
    }
    for (int i = 0; i < owned.Length; i++)
        if (!owned[i])
            Check(actual[i * 4 + 3] == 0, "gutters and reserved cells are transparent");
    if (atlas == Atlas.Icons)
        Check(Alpha(16, 16) == 0, "hover bracket has transparent center");
    if (atlas == Atlas.Parchment)
    {
        foreach (var silhouette in Enumerable.Range(0, 6).Select(Strip).Append(SparseTrees))
            for (int x = silhouette.X; x < silhouette.X + silhouette.Width; x++)
                Check(Alpha(x, silhouette.Y) == 0, "silhouette top remains clear");
        for (int b = 0; b < 6; b++)
        {
            var canopy = ForestCanopy(b);
            for (int dx = 0; dx < canopy.Width; dx++)
            {
                int opaque = 0;
                for (int dy = 0; dy < canopy.Height; dy++)
                    if (Alpha(canopy.X + dx, canopy.Y + dy) == 255) opaque++;
                Check(opaque >= (approved ? 9 : 3), $"biome {b} ForestCanopy column {dx} has continuous forest silhouette");
            }
        }
        int sparseCols = 0;
        for (int dx = 0; dx < SparseEdgeTree.Width; dx++)
            for (int dy = 0; dy < SparseEdgeTree.Height; dy++)
                if (Alpha(SparseEdgeTree.X + dx, SparseEdgeTree.Y + dy) == 255) { sparseCols++; break; }
        Check(sparseCols >= (approved ? 10 : 8), "SparseEdgeTree contains dense transition tree");
    }

    byte Alpha(int x, int y) => actual[(y * width + x) * 4 + 3];
}

static byte[] Decode(byte[] png, int width, int height)
{
    Check(png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "PNG signature");
    Check(ReadUInt(png, 8) == 13 && png.AsSpan(12, 4).SequenceEqual("IHDR"u8), "IHDR chunk");
    Check(ReadUInt(png, 16) == width && ReadUInt(png, 20) == height, "exact IHDR dimensions");
    Check(png.AsSpan(24, 5).SequenceEqual(new byte[] { 8, 6, 0, 0, 0 }), "8-bit RGBA non-interlaced");
    using var compressed = new MemoryStream();
    for (int offset = 8; offset < png.Length;)
    {
        int size = (int)ReadUInt(png, offset);
        if (png.AsSpan(offset + 4, 4).SequenceEqual("IDAT"u8))
            compressed.Write(png, offset + 8, size);
        offset += size + 12;
    }
    compressed.Position = 0;
    using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
    byte[] data = new byte[width * height * 4];
    for (int y = 0; y < height; y++)
    {
        int filter = zlib.ReadByte();
        Check(filter is >= 0 and <= 4, "PNG scanline filter");
        int stride = width * 4;
        int offset = y * stride;
        var row = data.AsSpan(offset, stride);
        zlib.ReadExactly(row);
        for (int i = 0; filter != 0 && i < stride; i++)
        {
            int left = i >= 4 ? row[i - 4] : 0;
            int above = y > 0 ? data[offset + i - stride] : 0;
            int diagonal = y > 0 && i >= 4 ? data[offset + i - stride - 4] : 0;
            int prediction = filter switch
            {
                1 => left, 2 => above, 3 => (left + above) / 2, _ => Paeth(left, above, diagonal)
            };
            row[i] = unchecked((byte)(row[i] + prediction));
        }
    }
    Check(zlib.ReadByte() == -1, "zlib image length and Adler-32");
    return data;
}

static int Paeth(int left, int above, int diagonal)
{
    int prediction = left + above - diagonal;
    int dl = Math.Abs(prediction - left), da = Math.Abs(prediction - above), dd = Math.Abs(prediction - diagonal);
    return dl <= da && dl <= dd ? left : da <= dd ? above : diagonal;
}

static uint ReadUInt(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}
