using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using KingdomEnhancedMod;
using PixelFxTests;
using static KingdomEnhancedMod.SamuraiMusketeerPolicy;

int checks = 0;
void Check(bool condition, string description)
{
    if (!condition) throw new Exception(description);
    checks++;
}

const float range = 12f, epsilon = 0.001f;
foreach (var (distance, expected) in new (float, int)[]
{
    (0f, 5), (range / 3f - epsilon, 5), (range / 3f, 5), (range / 3f + epsilon, 3),
    (range * 2f / 3f, 3), (range * 2f / 3f + epsilon, 1), (range, 1), (range + epsilon, 0),
    (-1f, 0), (float.NaN, 0), (float.PositiveInfinity, 0), (float.NegativeInfinity, 0)
})
    Check(ComputeBandDamage(distance, range) == expected, $"band at {distance}");
foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
    Check(ComputeBandDamage(0f, invalid) == 0, $"invalid range {invalid}");
Check(PelletAngles.Length == PelletCount && PelletRangeFactors.Length == PelletCount
    && PelletAngles[2] == 0f && PelletRangeFactors[2] == 1f, "five pellets with full-range centre");
Check(Math.Abs(PrepSeconds + IntervalSeconds + CooldownBaseSeconds - ShotCycleSeconds) < epsilon, "shot cycle");

float last = 0f;
float[] distances = { 0.75f, 1.35f, 2.10f, 2.65f, 3.20f, 3.75f };
for (int i = 0; i < distances.Length; i++)
{
    float distance = ComputeDesiredFollowDistance(i < 2, i < 2 ? i : i - 2, true, 9f);
    Check(distance > last && Math.Abs(distance - distances[i]) < epsilon, $"squad slot {i}");
    last = distance;
}
Check(ComputeDesiredFollowDistance(false, 2, false, 9f) == 9f, "ordinary squad keeps native distance");
float[] spacing = { 0f, 0.60f, 1.35f, 1.90f, 2.45f, 3f };
foreach (var (wall, knight, facing, sign, front) in new (float, float, float, float, float)[]
{
    (100f, 99.4f, 1f, 1f, 2.7f), (-100f, -99.4f, -1f, -1f, 2.7f),
    (100f, 99.4f, -1f, 1f, 2.7f), (-100f, -99.4f, 1f, -1f, 2.7f),
    (100f, 92f, 1f, 1f, 3.5f), (-100f, -92f, -1f, -1f, 3.5f),
    (100f, 97.7f, 1f, 1f, 3.05f)
})
{
    for (int i = 0; i < distances.Length; i++)
    {
        Check(TryComputeNightWallOffset(knight, facing, sign, wall, 4.2f, 5f, -distances[i], out float offset),
            $"night wall {wall}: slot {i} offset is valid");
        float depth = (wall - (knight + facing * offset)) * sign;
        Check(Math.Abs(depth - front - spacing[i]) < epsilon,
            $"night wall {wall}, knight {knight}, facing {facing}: slot {i} depth {depth}");
    }
}
Check(!TryComputeNightWallOffset(99.4f, 0f, 1f, 100f, 4.2f, 5f, -0.75f, out _)
    && !TryComputeNightWallOffset(99.4f, 1f, 0f, 100f, 4.2f, 5f, -0.75f, out _)
    && !TryComputeNightWallOffset(99.4f, 1f, 1f, 100f, 4.2f, 4f, -0.75f, out _)
    && !TryComputeNightWallOffset(99.4f, 1f, 1f, 100f, 4.2f, 5f, float.NaN, out _),
    "night wall rejects invalid inputs");
foreach (int count in new[] { -1, 0, 1, 2, 3 })
    Check(ComputeEffectiveMaxArchers(4, count) == 4 + Math.Clamp(count, 0, 2), $"capacity {count}");

// Individually invert each requirement while leaving every other input legal.
for (int invalid = -1; invalid < 10; invalid++)
    Check(ShouldRetainBinding(invalid != 0, invalid != 1, invalid != 2, invalid != 3, invalid == 4,
        invalid == 5, invalid == 6 ? 1 : SamuraiStyleIndex, invalid != 7, invalid != 8, invalid == 9)
        == (invalid == -1), $"binding matrix {invalid}");

Recruit<string>[] candidates =
{
    new("busy", 10f, 1, false), new("far", 4f, 2, true),
    new("tie loser", 9f, 20, true), new("tie winner", 11f, 3, true), new("invalid", float.NaN, 0, true)
};
Check(SelectNearestFreeMusketeers(candidates, 10f, 9).SequenceEqual(new[] { "tie winner", "tie loser" }),
    "horizontal distance, stable tie break, occupancy and two seat cap");
Check(!SelectNearestFreeMusketeers(candidates, 10f, 0).Any(), "full squad requests no recruits");

var layout = SamuraiMusketeerAtlas.DefaultLayout;
Check((layout.CellWidth, layout.CellHeight, layout.Columns, layout.Rows, layout.FrameCount) == (50, 40, 7, 7, 44),
    "Gate-2 v3 atlas layout");
Check(layout.PixelsPerUnit == 32f && layout.DefaultFacingRight && layout.AppearanceScale == 0.9f
    && layout.AppearanceScale == MusketeerAtlas.AppearanceScale, "atlas scale, PPU and facing");
Check(layout.NormalizedPivot == (0.22f, 0f), "normalized Unity pivot");
Check(layout.AnchorToLocal(layout.MuzzlePixelX, layout.MuzzlePixelY) == (0.625f, 0.46875f), "muzzle_fire local anchor");
Check(layout.AnchorToLocal(SamuraiMusketeerAtlas.MuzzleAimPixelX, SamuraiMusketeerAtlas.MuzzleAimPixelY)
    == (0.6875f, 0.46875f), "muzzle_aim local anchor");
Check(layout.AnchorToLocal(SamuraiMusketeerAtlas.BlastFxAttachPixelX, SamuraiMusketeerAtlas.BlastFxAttachPixelY)
    == (0.65625f, 0.46875f), "blast_fx_attach local anchor");

// SHA-256 receipts from the Gate-2 v3 manifest and the approved MusketeerAtlas_run_v3.png.
byte[] atlas = ReadPng("SamuraiMusketeerAtlas.png", 350, 280,
    "e1f880f23b62c327cfd9f7f14e941de328c726e7f557b44a57ebe325725f64a6");
byte[] blast = ReadPng("SamuraiMusketeerBlastFx.png", 288, 32,
    "3c256a67ec1a28bf385d5a4ba17297e32c93be5c72057b868469bd937268595d");
ReadPng("MusketeerAtlas.png", 672, 192, "5bfee746533b1fd1539debe7f6790a4c6ce17cd77435b3983517fab255bf265f");

byte[] atlasRgba = DecodeRgba(atlas, 350, 280);
int[] framesPerRow = { 4, 6, 6, 7, 7, 7, 7 };
int logicalFrame = 0;
for (int row = 0; row < framesPerRow.Length; row++)
for (int col = 0; col < 7; col++)
{
    int x = col * 50, y = row * 40;
    if (col < framesPerRow[row])
    {
        Check(layout.TryMapFrameToCell(logicalFrame, out int actualCol, out int actualRow)
            && (actualCol, actualRow) == (col, row), $"logical frame {logicalFrame} maps to ({col}, {row})");
        Check(HasAlpha(atlasRgba, 350, x, y, 50, 40, 255), $"frame {logicalFrame++} contains opaque pixels");
    }
    else
        Check(!HasAlpha(atlasRgba, 350, x, y, 50, 40, 1), $"unused cell ({col}, {row}) is fully transparent");
}
Check(logicalFrame == layout.FrameCount && !layout.TryMapFrameToCell(-1, out _, out _)
    && !layout.TryMapFrameToCell(logicalFrame, out _, out _), "all 44 logical frames and bounds");
byte[] blastRgba = DecodeRgba(blast, 288, 32);
for (int frame = 0; frame < 6; frame++)
    Check(HasAlpha(blastRgba, 288, frame * 48, 0, 48, 32, 255), $"blast frame {frame} contains opaque pixels");

var animation = new SamuraiMusketeerAnimationState();
foreach (var (time, frame) in new (double, int)[]
{
    (0d, 0), (0.16d, 0), (0.319d, 0), (0.32d, 1), (0.519d, 1), (0.52d, 2),
    (0.66d, 2), (0.799d, 2), (0.80d, 3), (0.999d, 3), (1d, 0)
})
{
    animation.SetMotion(MusketeerMotion.Idle, time, time, 1d, 0.25f);
    Check(animation.FrameAt(time) == frame, $"Idle holds at {time}s");
}
animation.SetMotion(MusketeerMotion.Idle, 1.4d, 1d, 1d, 0.4f);
Check(animation.FrameAt(1.4d) == 0, "Idle freezes when native animation is paused");

foreach (var (motion, first, fps) in new[] { (MusketeerMotion.Walk, 4, 7), (MusketeerMotion.Run, 10, 10) })
{
    for (int frame = 0; frame < 6; frame++)
    {
        double start = (double)frame / fps, end = (frame + 1d) / fps;
        foreach (double phase in new[] { start, end - 0.0001d })
        {
            animation.SetMotion(motion, 2d, phase / 2d, 2d, 0f);
            Check(animation.FrameAt(2d) == first + frame, $"{motion} frame {frame} at {phase}s");
        }
    }
    animation.SetMotion(motion, 2d, 6d / fps, 1d, 0f);
    Check(animation.FrameAt(2d) == first, $"{motion} loops after six frames");
}

animation = new SamuraiMusketeerAnimationState();
animation.SetMotion(MusketeerMotion.Idle, 0d, 0d, 1d, 0f);
animation.SetAiming(true, 0d);
for (int cycle = 0; cycle < 3; cycle++)
{
    double cycleStart = cycle * 2.8d;
    for (int frame = 16; frame <= 43; frame++)
    {
        double start = cycleStart + (frame - 16) / 10d;
        if (frame == 18) animation.NotifyShot(start, start + 2.8d);
        Check(animation.FrameAt(start) == frame, $"cycle {cycle}, enters frame {frame} at {start:F2}s");
        Check(animation.FrameAt(start) == frame, $"paused on frame {frame}");
        Check(animation.FrameAt(start + 0.0999d) == frame, $"cycle {cycle}, holds frame {frame} for 0.1s");
    }
}
// The first render tick after Recover may be late. Aim still uses the authored boundary.
Check(animation.FrameAt(8.55d) == 17, "late sample enters the second Aim frame before next shot");
animation.SetAiming(false, 8.55d);
Check(animation.FrameAt(8.55d) == 0, "idle after aim release");
animation.NotifyShot(9d, 11.8d);
animation.SetMotion(MusketeerMotion.Walk, 9.1d, 0.5d, 1d, 0.1f);
Check(animation.FrameAt(9.1d) == 19, "movement preserves confirmed Fire");
animation.SetMotion(MusketeerMotion.Run, 9.3d, 0.5d, 1d, 0.1f);
Check(animation.FrameAt(9.3d) == 15, "movement wins after Fire");
animation.SetMotion(MusketeerMotion.Idle, 9.4d, 0d, 1d, 0.1f);
Check(animation.FrameAt(9.4d) == 0, "stopping does not resurrect interrupted reload");
animation.NotifyShot(10d, 11.6d);
Check(animation.FrameAt(10.8d) == 33 && animation.FrameAt(11.0999d) == 40, "short shot gate compresses Reload");
Check(animation.FrameAt(11.1d) == 41 && animation.FrameAt(11.3999d) == 43, "Recover keeps its three authored holds");
Check(animation.FrameAt(11.4d) == 0, "Recover without a target returns to Idle");
animation.SetAiming(true, 12d);
animation.NotifyShot(12d, 12.4d);
Check(animation.FrameAt(12.2999d) == 20 && animation.FrameAt(12.3d) == 41, "zero Reload goes directly from Fire to Recover");
Check(animation.FrameAt(12.5999d) == 43 && animation.FrameAt(12.6d) == 16, "zero Reload still preserves Recover and re-arms Aim");

var squad = new SamuraiMusketeerCarriedSquad(1, Guid.NewGuid(), new[] { 4, 7 });
var voyage = new SamuraiMusketeerVoyageRecord("slot.dat", 1, 0, 2, new[] { 2, 1 }, 10, new[] { squad });
string encoded = SamuraiMusketeerVoyageCodec.Encode(voyage);
Check(SamuraiMusketeerVoyageCodec.TryDecode(encoded, out var decoded) && decoded.File == voyage.File
    && decoded.Campaign == voyage.Campaign && decoded.Challenge == voyage.Challenge
    && decoded.OriginLand == voyage.OriginLand && decoded.ArcherCount == voyage.ArcherCount
    && decoded.KnightCoins.SequenceEqual(voyage.KnightCoins) && decoded.Squads.Length == 1
    && decoded.Squads[0].KnightOrdinal == squad.KnightOrdinal && decoded.Squads[0].KnightIdentity == squad.KnightIdentity
    && decoded.Squads[0].ArcherOrdinals.SequenceEqual(squad.ArcherOrdinals), "voyage ordinal round trip");
Check(SamuraiMusketeerVoyageCodec.TryMatchCarryForward(decoded, 3, new[] { 2, 1 }, 10)
    && new[] { "Egyptian", "Samurai" }[decoded.Squads[0].KnightOrdinal] == "Samurai", "mixed carry targets Samurai ordinal only");
Check(!SamuraiMusketeerVoyageCodec.TryMatchCarryForward(voyage, 3, new[] { 1, 2 }, 10)
    && !SamuraiMusketeerVoyageCodec.TryMatchCarryForward(voyage, 3, new[] { 2, 1 }, 9)
    && !SamuraiMusketeerVoyageCodec.TryMatchCarryForward(voyage, 3, new[] { 2 }, 10)
    && !SamuraiMusketeerVoyageCodec.TryMatchCarryForward(voyage, 2, new[] { 2, 1 }, 10)
    && !SamuraiMusketeerVoyageCodec.TryMatchCarryForward(voyage, -1, new[] { 2, 1 }, 10),
    "reject mismatched carry or origin/invalid land");
foreach (var invalid in new[]
{
    voyage with { File = "" }, voyage with { File = "../slot.dat" }, voyage with { Campaign = -1 },
    voyage with { Challenge = -1 }, voyage with { OriginLand = -1 },
    voyage with { KnightCoins = new[] { 2, -1 } }, voyage with { KnightCoins = new int[17] },
    voyage with { KnightCoins = null }, voyage with { ArcherCount = 0 }, voyage with { ArcherCount = 257 },
    voyage with { Squads = Array.Empty<SamuraiMusketeerCarriedSquad>() },
    voyage with { Squads = new[] { squad, squad with { ArcherOrdinals = new[] { 2 } } } },
    voyage with { Squads = new[] { squad, squad with { KnightOrdinal = 0, ArcherOrdinals = new[] { 7 } } } },
    voyage with { Squads = new[] { squad with { KnightOrdinal = 2 } } },
    voyage with { Squads = new[] { squad with { KnightOrdinal = -1 } } },
    voyage with { Squads = new[] { squad with { KnightIdentity = Guid.Empty } } },
    voyage with { Squads = new[] { squad with { ArcherOrdinals = new[] { 10 } } } },
    voyage with { Squads = new[] { squad with { ArcherOrdinals = new[] { -1 } } } },
    voyage with { Squads = new[] { squad with { ArcherOrdinals = new[] { 4, 4 } } } }
})
    Check(SamuraiMusketeerVoyageCodec.Encode(invalid) == null
        && !SamuraiMusketeerVoyageCodec.TryDecode(JsonSerializer.Serialize(invalid), out _), "reject invalid voyage");
Check(!SamuraiMusketeerVoyageCodec.TryDecode("{", out _) && !SamuraiMusketeerVoyageCodec.TryDecode("{}", out _),
    "reject malformed and incomplete voyage");
Check(!SamuraiMusketeerVoyageCodec.TryDecode("{\"File\":\"slot.dat\",\"Campaign\":1,\"Challenge\":0,\"MusketeersPerKnight\":[1]}", out _),
    "reject legacy voyage without ordinals");
Check(!SamuraiMusketeerVoyageCodec.TryDecode(encoded.Replace("\"OriginLand\":2,", ""), out _)
    && !SamuraiMusketeerVoyageCodec.TryDecode(encoded.Replace("\"KnightOrdinal\":1,", ""), out _),
    "voyage requires explicit origin and knight ordinal");
Console.WriteLine($"PASS {checks} samurai musketeer policy, atlas and voyage assertions");

byte[] ReadPng(string name, int width, int height, string sha256)
{
    byte[] png = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name));
    Check(PngHeader.TryReadDimensions(png, out int actualWidth, out int actualHeight)
        && (actualWidth, actualHeight) == (width, height), $"{name} is {width}×{height}");
    Check(Convert.ToHexString(SHA256.HashData(png)).Equals(sha256, StringComparison.OrdinalIgnoreCase),
        $"{name} matches the approved SHA-256");
    return png;
}

byte[] DecodeRgba(byte[] png, int width, int height)
{
    Check(png.AsSpan(24, 5).SequenceEqual(new byte[] { 8, 6, 0, 0, 0 }), "8-bit noninterlaced RGBA PNG");
    using var compressed = new MemoryStream();
    for (int offset = 8; offset < png.Length;)
    {
        int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
        var type = png.AsSpan(offset + 4, 4);
        if (type.SequenceEqual("IEND"u8)) break;
        if (type.SequenceEqual("IDAT"u8)) compressed.Write(png.AsSpan(offset + 8, length));
        offset += length + 12;
    }
    compressed.Position = 0;
    using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
    const int channels = 4;
    int stride = width * channels;
    byte[] pixels = new byte[stride * height];
    for (int row = 0; row < height; row++)
    {
        int filter = zlib.ReadByte();
        int start = row * stride;
        zlib.ReadExactly(pixels.AsSpan(start, stride));
        for (int i = 0; i < stride; i++)
        {
            int offset = start + i;
            int left = i >= channels ? pixels[offset - channels] : 0;
            int above = row > 0 ? pixels[offset - stride] : 0;
            int diagonal = row > 0 && i >= channels ? pixels[offset - stride - channels] : 0;
            int predictor = filter switch
            {
                0 => 0,
                1 => left,
                2 => above,
                3 => (left + above) / 2,
                4 => Paeth(left, above, diagonal),
                _ => throw new InvalidDataException($"Invalid PNG filter {filter}")
            };
            pixels[offset] = unchecked((byte)(pixels[offset] + predictor));
        }
    }
    Check(zlib.ReadByte() == -1, "PNG scanline length matches IHDR");
    return pixels;
}

static int Paeth(int left, int above, int diagonal)
{
    int estimate = left + above - diagonal;
    int leftError = Math.Abs(estimate - left);
    int aboveError = Math.Abs(estimate - above);
    int diagonalError = Math.Abs(estimate - diagonal);
    if (leftError <= aboveError && leftError <= diagonalError) return left;
    return aboveError <= diagonalError ? above : diagonal;
}

static bool HasAlpha(byte[] rgba, int sheetWidth, int x, int y, int width, int height, byte minimum)
{
    for (int row = y; row < y + height; row++)
    for (int col = x; col < x + width; col++)
        if (rgba[(row * sheetWidth + col) * 4 + 3] >= minimum) return true;
    return false;
}
