using System.Buffers.Binary;
using System.IO.Compression;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.IslandMapAtlasContract;
using static KingdomEnhancedMod.IslandMapLayoutPolicy;

string root = AppContext.BaseDirectory;
while (!Directory.Exists(Path.Combine(root, "il2cpp", "Assets")))
    root = Directory.GetParent(root)?.FullName ?? throw new DirectoryNotFoundException("Repository root");

bool generate = args.SequenceEqual(new[] { "--generate" });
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
Check(DetailedWidth(200) == 1280 && DetailedWidth(512) == 1536 && DetailedWidth(1000) == 2048,
    "detailed width spans 2.5 to 4 viewport widths");
Check(CenterScrollX(1200, 512, 1536) == 944 && CenterScrollX(0, 512, 1536) == 0
    && CenterScrollX(1536, 512, 1536) == 1024 && CenterScrollX(64, 512, 256) == 0, "centering and scroll bounds");
double thumb = ScrollThumbWidth(512, 2048);
Check(thumb == 128 && ScrollFromThumb(192, 512, 2048) == 768
    && ScrollFromThumb(-10, 512, 2048) == 0 && ScrollFromThumb(500, 512, 2048) == 1536, "thumb travel and clamping");
Check(PinCenterY(0, true) == 78 && PinCenterY(1, true) == 46
    && PinCenterY(0, false) == 132 && PinCenterY(1, false) == 164, "two tracks and two tiers");
Check(RomanTop(46, PinIconSize, true) == 24 && RomanTop(78, PinIconSize, true) == 56
    && RomanTop(132, PinIconSize, false) == 142 && RomanTop(164, PinIconSize, false) == 174
    && RomanTop(164, PinIconSize, false) + 12 <= ScrollbarY && ScrollbarY + ScrollbarHeight == 198,
    "Roman offsets and scrollbar clearance");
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
Check(Tooltip(-12, -4, 68, 46, 0, 0, 560, 216) == (0, 0)
    && Tooltip(559, 215, 68, 46, 0, 0, 560, 216) == (492, 170), "tooltip clamps full footprint");
Check(ForCount(42).PinDisplayScale == 1 && ForCount(43).PinDisplayScale < 1
    && ForCount(68).PinSpacing == 15 && !ForCount(68).NeedsHorizontalScroll
    && ForCount(69).NeedsHorizontalScroll && ForCount(69).PinDisplayScale == 0.75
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
            Check(romanTop >= 14 - 1e-8 && romanTop + 12 * scale <= ScrollbarY + 1e-8, "Roman badges stay inside viewport");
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
