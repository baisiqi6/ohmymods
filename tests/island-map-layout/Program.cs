using System.Buffers.Binary;
using System.IO.Compression;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.IslandMapAtlasContract;
using static KingdomEnhancedMod.IslandMapLayoutPolicy;

string root = AppContext.BaseDirectory;
while (!Directory.Exists(Path.Combine(root, "il2cpp", "Assets")))
    root = Directory.GetParent(root)?.FullName ?? throw new DirectoryNotFoundException("Repository root");

bool generate = args.SequenceEqual(new[] { "--generate" });
foreach (var atlas in Enum.GetValues<Atlas>())
{
    string file = Path.Combine(root, "il2cpp", "Assets", FileName(atlas));
    if (generate) File.WriteAllBytes(file, GeneratePlaceholder(atlas));
    var (width, height) = atlas switch
    {
        Atlas.Parchment => (512, 352), Atlas.Icons => (256, 160), _ => (128, 64)
    };
    byte[] actual = Decode(File.ReadAllBytes(file), width, height);
    var owned = new bool[width * height];
    foreach (var cell in UsedCells(atlas))
    {
        bool opaque = false;
        for (int y = cell.Y; y < cell.Y + cell.Height; y++)
            for (int x = cell.X; x < cell.X + cell.Width; x++)
            {
                int index = y * width + x;
                Check(!owned[index], "atlas cells never overlap");
                owned[index] = true;
                opaque |= actual[index * 4 + 3] == 255;
            }
        Check(opaque, $"active cell {atlas}:{cell.X},{cell.Y} contains opaque pixels");
    }
    for (int i = 0; i < owned.Length; i++)
        if (!owned[i])
            Check(actual[i * 4 + 3] == 0, "gutters and reserved cells are transparent");
    if (atlas == Atlas.Icons)
        Check(actual[(12 * width + 8 * 24 + 12) * 4 + 3] == 0, "hover ring has transparent center");
    if (atlas == Atlas.Parchment)
        for (int i = 0; i < 6; i++)
            for (int x = 0; x < 480; x++)
                Check(actual[((104 + i * 40) * width + x) * 4 + 3] == 0, "silhouette top remains clear");
    Console.WriteLine($"PASS {FileName(atlas)} {width}×{height} RGBA8");
}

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
}
Console.WriteLine("PASS layout projection, density, bounds, coincident landmarks, tooltip and scale");

static void CheckPins(double[] ordered, Density density, double width)
{
    var pins = Place(ordered, density, width);
    for (int i = 0; i < pins.Length; i++)
    {
        var pin = pins[i];
        Check(pin.Tier == i % 2 && pin.AxisX == ordered[i], "stable tiers and true anchor");
        Check(pin.CenterX >= density.PinSpacing / 2
            && pin.CenterX + density.PinSpacing / 2 <= width + 1e-8, "pin stays in bounds");
        if (i >= 2)
            Check(pin.CenterX - pins[i - 2].CenterX >= density.PinSpacing - 1e-8, "same-tier pins never overlap");
    }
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
