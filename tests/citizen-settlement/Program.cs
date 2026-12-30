using System.Buffers.Binary;
using System.IO.Compression;
using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.CitizenSettlementPolicy;
using Codec = KingdomEnhancedMod.CitizenSettlementSyncCodec;
using Obstacle = KingdomEnhancedMod.CitizenSettlementPolicy.SettlementObstacle;
using LayoutInput = KingdomEnhancedMod.CitizenSettlementPolicy.SettlementLayoutInput;

int checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    checks++;
}
void Near(float actual, float expected) => Check(Math.Abs(actual - expected) < 0.0001f, $"expected {expected}, actual {actual}");

Near(Policy.ResolveGroundY(true, 1.25f), 1.25f);
Near(Policy.ResolveGroundY(false, 1.25f), Policy.DefaultGroundY);
foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    Near(Policy.ResolveGroundY(true, invalid), 0.875f);

Near(Policy.SettlementHalfWidth, Policy.FrameWidth / Policy.PixelsPerUnit * 0.5f);
Near(Policy.SettlementHalfWidth, 2.5f);
Near(Policy.MaxVisualOffsetX, 1.25f);
Check(Policy.BuildingZOffset > 0f && Policy.BuildingZOffset + Policy.SignZOffset > 0f
    && Policy.SignZOffset < 0f && Policy.DropZOffset < Policy.SignZOffset, "recessed building and foreground detail depths");

float Offset(Obstacle[] obstacles, float? left = null, float? right = null, float? width = null)
{
    float halfWidth = width ?? 4.5f;
    return Policy.ComputeVisualOffsetX(0f, halfWidth, MathF.Max(0f, halfWidth - Policy.NativeHouseDoorHalfSpan),
        left, right, obstacles);
}
int highPriority = Policy.ObstaclePriorityHigh;
Near(Offset(Array.Empty<Obstacle>()), 0f);
foreach (float radius in new[] { Policy.FarmhouseHalfWidth, Policy.FarmlandHalfWidth })
{
    // The obstacle begins at x=2.5, requiring exactly two units of clearance for a 4.5u frontage.
    float farmX = 2.5f + radius;
    Obstacle neighbor = new(farmX - radius, farmX + radius, highPriority);
    Near(Offset(new[] { neighbor }), -2f);
    Near(Offset(new[] { neighbor }, -5f, 20f), -0.5f);
    Near(Offset(new[] { neighbor }, -2f, 20f), 2.5f);
    Near(Offset(new[] { neighbor }, -20f, 20f, Policy.SettlementHalfWidth), 0f);
}
Near(Offset(new[] { new Obstacle(0.5f, 4.9f, highPriority) }), -3.25f);
Near(Policy.ComputeVisualOffsetX(0f, Policy.SettlementHalfWidth, Policy.MaxVisualOffsetX, null, null,
    new[] { new Obstacle(0.5f, 4.9f, highPriority) }), -Policy.MaxVisualOffsetX);
Check(Policy.SettlementHalfWidth - Policy.MaxVisualOffsetX >= Policy.NativeHouseDoorHalfSpan,
    "shifted frontage must still cover the native door");
var tightNeighbors = new[] { new Obstacle(-6f, -2f), new Obstacle(2f, 6f, highPriority) };
Near(Offset(tightNeighbors), -2.5f);
Near(Offset(tightNeighbors.Reverse().ToArray()), -2.5f);
Near(Offset(new[] { new Obstacle(-6f, -2f, highPriority), new Obstacle(2f, 6f) }), 2.5f);
Near(Offset(new[] { new Obstacle(-1f, 1f) }), 0f); // equal cost, minimal movement
Near(Offset(new[] { new Obstacle(-2f, 2f) }, width: 2.5f), 1.25f); // equal left/right scores prefer right
Near(Offset(new[] { new Obstacle(2.53f, 6.93f, highPriority) }), -1.97f); // exact boundary off the step grid
Near(Offset(new[] { new Obstacle(-5f, -2.5f), new Obstacle(2.5f, 5f) }, -2f, 2f), 2f);
Near(Offset(new[] { new Obstacle(-6f, -2f, highPriority) }, -20f, 5f), 0.5f);
Near(Offset(new[] { new Obstacle(-6f, -2f, highPriority) }, -20f, 2f), -2.5f);
Near(Offset(new[] { new Obstacle(0.5f, 5f, highPriority) }, width: 2.5f), -1.25f);
Near(Offset(new[] { new Obstacle(float.NaN, 2f), new Obstacle(-3f, float.PositiveInfinity),
    new Obstacle(2f, 1f), new Obstacle(30f, 35f) }), 0f);
Near(Policy.ComputeVisualOffsetX(float.NaN, 4.5f, 3.25f, null, null, Array.Empty<Obstacle>()), 0f);
Near(Policy.ComputeVisualOffsetX(0f, 0f, 3.25f, null, null, Array.Empty<Obstacle>()), 0f);
var noObstacles = Array.Empty<Obstacle>();
Near(Offset(noObstacles, right: 2f), -2.5f);
Near(Offset(noObstacles, left: -2f), 2.5f);
Near(Offset(noObstacles, -20f, 2f), -2.5f);
Near(Offset(noObstacles, -2f, 20f), 2.5f);
Near(Offset(noObstacles, right: 0.5f), -3.25f);
Near(Offset(noObstacles, left: -0.5f), 3.25f);
Near(Policy.ComputeVisualOffsetX(0f, Policy.SettlementHalfWidth, Policy.MaxVisualOffsetX, null, 0.5f, noObstacles),
    -Policy.MaxVisualOffsetX);
Near(Policy.ComputeVisualOffsetX(0f, Policy.SettlementHalfWidth, Policy.MaxVisualOffsetX, -0.5f, null, noObstacles),
    Policy.MaxVisualOffsetX);
Near(Offset(noObstacles), 0f); // Wall removed.
Near(Offset(noObstacles, -2f, 2f), 0f); // No fully contained footprint fits.
Near(Offset(new[] { new Obstacle(0f, 6f) }, -2f, 3f), -1.5f);

var a = new LayoutInput(0, 0f, 1, null, null);
var b = new LayoutInput(700, 7f, 1, null, null);
float[] Canonical(params LayoutInput[] inputs) => Policy.ComputeCanonicalVisualOffsets(inputs, noObstacles, halfWidth: 4.5f);
void CheckSevenUnitLayout(float[] offsets, bool reversed)
{
    Near(offsets[reversed ? 1 : 0], 0f);
    Near(offsets[reversed ? 0 : 1], 2f);
}

// Upgrade B first, then A, using the opposite registration order.
var bUpgraded = b with { Level = 2 };
var aUpgraded = a with { Level = 2 };
var reverseFirst = Canonical(bUpgraded, a);
Near(reverseFirst[0], 0f);
Near(reverseFirst[1], 0f);
CheckSevenUnitLayout(Canonical(bUpgraded, aUpgraded), reversed: true);

// Upgrade A first, then B.
var forwardFirst = Canonical(aUpgraded, b);
Near(forwardFirst[0], 0f);
Near(forwardFirst[1], 0f);
CheckSevenUnitLayout(Canonical(aUpgraded, bUpgraded), reversed: false);

// A fresh client sees both upgraded levels in a single snapshot.
CheckSevenUnitLayout(Canonical(aUpgraded, bUpgraded), reversed: false);
CheckSevenUnitLayout(Canonical(bUpgraded, aUpgraded), reversed: true);

var closerB = bUpgraded with { Key = 500, HouseX = 5f, Level = 3 };
var closeOffsets = Canonical(aUpgraded, closerB);
Near(closeOffsets[0], -1f);
Near(closeOffsets[1], 3f);
Near(aUpgraded.HouseX + closeOffsets[0] + 4.5f,
    closerB.HouseX + closeOffsets[1] - 4.5f);
var closeReversed = Canonical(closerB, aUpgraded);
Near(closeReversed[0], closeOffsets[1]);
Near(closeReversed[1], closeOffsets[0]);

var wallA = aUpgraded with { MinBoundX = -20f, MaxBoundX = 2f };
var farms = new[] { new Obstacle(8f, 8f + 2f * Policy.FarmhouseHalfWidth, highPriority),
    new Obstacle(-14f, -14f + 2f * Policy.FarmlandHalfWidth, highPriority) };
var mixed = Policy.ComputeCanonicalVisualOffsets(new[] { wallA, closerB }, farms, halfWidth: 4.5f);
Near(mixed[0], -2.5f);
Near(mixed[1], -1.5f);
var mixedReversed = Policy.ComputeCanonicalVisualOffsets(new[] { closerB, wallA }, farms.Reverse().ToArray(), halfWidth: 4.5f);
Near(mixedReversed[0], mixed[1]);
Near(mixedReversed[1], mixed[0]);
Near(Canonical(wallA)[0], -2.5f);
Near(Canonical(aUpgraded)[0], 0f);
var slimDefaults = Policy.ComputeCanonicalVisualOffsets(new[] { aUpgraded, closerB }, noObstacles);
Near(slimDefaults[0], 0f);
Near(slimDefaults[1], 0f);

Near(Policy.ResolveSignWorldX(0f, 1, -2.5f, null, null), 2.25f);
Near(Policy.ResolveSignWorldX(0f, 2, 0f, null, null), 2.25f);
Near(Policy.ResolveSignWorldX(0f, 2, -1.25f, null, null), 1f);
Near(Policy.ResolveSignWorldX(0f, 2, 1.25f, -20f, 2f), 1.5f);
Near(Policy.ResolveSignWorldX(0f, 1, 1.25f, -20f, 2f), 2.25f);
float shiftedSign = Policy.ResolveSignWorldX(0f, 2, -1.25f, null, null);
Check(Policy.IsWithinSignRange(shiftedSign, shiftedSign, 0.55f), "shifted sign payment");
Check(!Policy.IsWithinSignRange(shiftedSign + 1.41f, shiftedSign, 0.55f), "old sign position rejected");
foreach (float distance in new[] { 0f, 1.39f, 1.40f })
    Check(Policy.IsWithinSignRange(distance, 0f, 0.55f) && Policy.IsWithinSignRange(-distance, 0f, 0.55f),
        "remote sign range includes " + distance);
foreach (float distance in new[] { 1.41f, 3.25f, 4.65f })
    Check(!Policy.IsWithinSignRange(distance, 0f, 0.55f) && !Policy.IsWithinSignRange(-distance, 0f, 0.55f),
        "remote sign range rejects " + distance);
foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    Check(!Policy.IsWithinSignRange(invalid, 0f, 0.55f) && !Policy.IsWithinSignRange(0f, invalid, 0.55f),
        "non-finite sign range rejected");

Near(Policy.ClampInsideWalls(-8f, 0f, -5f, 5f), -4.5f);
Near(Policy.ClampInsideWalls(8f, 0f, -5f, 5f), 4.5f);
Near(Policy.ClampInsideWalls(1f, 0f, -5f, 5f), 1f);
Near(Policy.ClampInsideWalls(8f, 6f, -5f, 5f), 8f);
Near(Policy.ClampInsideWalls(-8f, -6f, -5f, 5f), -8f);
Near(Policy.ClampInsideWalls(8f, 0f, null, 5f), 8f);
Near(Policy.ClampInsideWalls(8f, 0f, -0.4f, 0.4f), 8f);

Check(Policy.MaxCitizens(1) == 1 && Policy.MaxCitizens(2) == 4 && Policy.MaxCitizens(3) == 6, "capacities");
foreach (float native in new[] { 240f, 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
{
    Near(Policy.ComputeCooldown(native, 1), 240f);
    Near(Policy.ComputeCooldown(native, 2), 150f);
    Near(Policy.ComputeCooldown(native, 3), 90f);
}
Near(Policy.ComputeCooldown(80f, 2), 80f);
Near(Policy.ComputeCooldown(80f, 3), 80f);
Check(Policy.UpgradePrice(1) == 12 && Policy.UpgradePrice(2) == 16 && Policy.UpgradePrice(3) == 0, "prices");
foreach (bool stone in new[] { false, true })
foreach (bool iron in new[] { false, true })
{
    Check(Policy.IsUpgradeUnlocked(1, stone, iron) == stone, "stone gate");
    Check(Policy.IsUpgradeUnlocked(2, stone, iron) == iron, "iron gate");
    Check(!Policy.IsUpgradeUnlocked(3, stone, iron), "max level gate");
}
float[] village = { -1.50f, -0.8125f, 0.8125f, 1.50f }, town = { -1.875f, -1.3125f, -0.75f, 0.75f, 1.3125f, 1.875f };
for (int i = 0; i < village.Length; i++) Near(Policy.CitizenOffset(2, i), village[i]);
for (int i = 0; i < town.Length; i++) Near(Policy.CitizenOffset(3, i), town[i]);
Near(Policy.SignOffsetX - Policy.SignRadius, 1.40f);
Near(Policy.SignOffsetX + Policy.SignRadius, 3.10f);
Near(Policy.WellOffsetX, 0f);
Near(Policy.WellRadius, 2.2f);
Near(Policy.WellTiredClearThreshold, 0.4f);
Near(Policy.WellFeedbackIntervalSeconds, 1.4f);
Near(Policy.RecoverStamina(0.2f, 0.5f), 0.4f);
Near(Policy.RecoverStamina(0.9f, 1f), 1f);
Near(Policy.LeftStallOffsetX, -1.40625f);
Near(Policy.RightStallOffsetX, 1.40625f);
Check(Policy.QuantizeX(-2.34f) == -234 && Policy.QuantizeX(1.25f) == 125, "centi units");
Check(Policy.MatchKey(100, 125) && !Policy.MatchKey(100, 126) && !Policy.MatchKey(int.MinValue, int.MaxValue), "key tolerance");
for (int i = 0; i < 8; i++)
    Check(Policy.FrameOrigin(i) == (i % 2 * 160, (3 - i / 2) * 104), "bottom-up frame origin");
Check(Policy.SignAtlasWidth == 96 && Policy.SignAtlasHeight == 48 && Policy.SignAtlasColumns == 2 && Policy.SignAtlasRows == 1
    && Policy.SignFrameWidth == 48 && Policy.SignFrameHeight == 48 && Policy.SignFrameCount == 2, "sign atlas layout");
Check(Policy.SignFrameOrigin(0) == (0, 0) && Policy.SignFrameOrigin(1) == (48, 0), "sign frame origins");
foreach (int frame in new[] { -1, 2 })
{
    try
    {
        Policy.SignFrameOrigin(frame);
        throw new Exception("invalid sign frame accepted: " + frame);
    }
    catch (ArgumentOutOfRangeException) { checks++; }
}

string campaign = Guid.NewGuid().ToString("N"), other = Guid.NewGuid().ToString("N"), challenge = Guid.NewGuid().ToString("N"),
    third = Guid.NewGuid().ToString("N");
Check(Policy.CoinsPaid(12, 0, 12) && Policy.CoinsPaid(20, 6, 12) && !Policy.CoinsPaid(12, 1, 12)
    && !Policy.CoinsPaid(11, 0, 12) && !Policy.CoinsPaid(12, -1, 12) && !Policy.CoinsPaid(12, 12, 0), "coins paid verification");

var shiftedDoc = CitizenSettlementSaveDocument.Decode(
    $"v1\nC|corrupt\nC|{campaign}\nC|{campaign}\nC|corrupt|extra\nC\nC|{third}\nS||1|1|3\nS|{campaign}|1|100|2\nS|{third}|2|200|3");
Check(shiftedDoc.Campaigns.Count == 6 && shiftedDoc.Campaigns[0] == "" && shiftedDoc.Campaigns[1] == campaign
    && shiftedDoc.Campaigns[2] == "" && shiftedDoc.Campaigns[3] == "" && shiftedDoc.Campaigns[4] == ""
    && shiftedDoc.Campaigns[5] == third, "corrupt and duplicate C rows preserve slot indices");
Check(shiftedDoc.GetLevel(campaign, 1, 100) == 2 && shiftedDoc.GetLevel(third, 2, 200) == 3
    && shiftedDoc.GetLevel("", 1, 1) == 1 && !shiftedDoc.SetLevel("", 1, 1, 2), "invalid campaign slot rejected without shifting");
var document = new CitizenSettlementSaveDocument();
document.Campaigns.AddRange(new[] { campaign, other });
document.Challenges.Add(7, challenge);
Check(document.SetLevel(campaign, 1, -123, 2) && document.SetLevel(campaign, 2, 777, 3)
    && document.SetLevel(other, 1, -123, 3) && document.SetLevel(challenge, 1, -123, 2), "records");
string encoded = document.Encode();
var decoded = CitizenSettlementSaveDocument.Decode(encoded + "\nS|bad|1|1|3\nS|" + campaign + "|oops|1|9\nH|0|bad\nother");
Check(encoded == decoded.Encode(), "deterministic round trip and malformed rows");
Check(decoded.GetLevel(campaign, 1, -100) == 2 && decoded.GetLevel(other, 1, -123) == 3
    && decoded.GetLevel(campaign, 1, 900) == 1, "scope and tolerant lookup");
decoded.DeleteIsland(campaign, 1);
Check(decoded.GetLevel(campaign, 1, -123) == 1 && decoded.GetLevel(campaign, 2, 777) == 3, "island delete");
decoded.Campaigns.Remove(other);
decoded.Challenges.Remove(7);
decoded.Prune();
Check(decoded.Settlements.Count == 1, "deleted save pruning");
Check(CitizenSettlementSaveDocument.Decode("v2\n" + encoded).Settlements.Count == 0, "unknown document version");

var rows = Enumerable.Range(0, 14).Select(i => new Codec.Settlement(i * 100, i, i % 2 + 2, i % 2 == 0, i % 4)).ToArray();
byte[] snapshot = Codec.EncodeSnapshot(3, 8, 0, 1, rows);
Check(snapshot.Length <= Codec.MaxPayloadBytes && Codec.ChannelCitizenSettlement == 17, "transport limit");
Check(Codec.TryDecodeSnapshot(snapshot, out int land, out uint revision, out int page, out int pages, out var received)
    && land == 3 && revision == 8 && page == 0 && pages == 1 && rows.SequenceEqual(received), "snapshot round trip");
Check(!Codec.TryDecodeSnapshot(snapshot[..^1], out _, out _, out _, out _, out _), "truncated snapshot");
foreach (int offset in new[] { 0, 9, 11, 12, 21, 22, 23 })
{
    byte[] invalid = (byte[])snapshot.Clone();
    invalid[offset] = 255;
    Check(!Codec.TryDecodeSnapshot(invalid, out _, out _, out _, out _, out _), "bad snapshot field " + offset);
}
var request = new Codec.PurchaseRequest(3, 123, -100, 1, 12);
byte[] purchase = Codec.EncodePurchaseRequest(request);
Check(Codec.TryDecodePurchaseRequest(purchase, out var requestRead) && requestRead == request
    && Codec.KindPurchaseArm == 4 && Codec.KindPurchaseArmResult == 5, "purchase request and arm kind constants");
purchase[14] = 16;
Check(!Codec.TryDecodePurchaseRequest(purchase, out _), "mismatched price");
Check(!Codec.TryDecodePurchaseRequest(purchase[..^1], out _), "truncated purchase");
var result = new Codec.PurchaseResult(3, 123, -100, true);
byte[] receipt = Codec.EncodePurchaseResult(result);
Check(Codec.TryDecodePurchaseResult(receipt, out var resultRead) && resultRead == result, "purchase result round trip");
receipt[13] = 2;
Check(!Codec.TryDecodePurchaseResult(receipt, out _), "bad result flag");

CheckAtlas("CitizenSettlementAtlas.png", Policy.AtlasWidth, Policy.AtlasHeight, Policy.FrameWidth, Policy.FrameHeight, Policy.FrameCount);
CheckAtlas("CitizenSettlementSignAtlas.png", Policy.SignAtlasWidth, Policy.SignAtlasHeight, Policy.SignFrameWidth, Policy.SignFrameHeight, Policy.SignFrameCount, checkGround: true);

void CheckAtlas(string name, int expectedWidth, int expectedHeight, int frameWidth, int frameHeight, int frameCount, bool checkGround = false)
{
    using var resource = typeof(Policy).Assembly.GetManifestResourceStream(name);
    using var png = new MemoryStream();
    resource.CopyTo(png);
    byte[] data = png.ToArray();
    Check(data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "PNG signature");
    int width = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16)), height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20));
    Check(width == expectedWidth && height == expectedHeight && data[24] == 8 && data[25] == 6 && data[28] == 0, name + " RGBA8 atlas dimensions");
    using var compressed = new MemoryStream();
    for (int offset = 8; offset < data.Length;)
    {
        int length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset));
        if (data.AsSpan(offset + 4, 4).SequenceEqual("IDAT"u8)) compressed.Write(data, offset + 8, length);
        offset += 12 + length;
    }
    compressed.Position = 0;
    using var inflater = new ZLibStream(compressed, CompressionMode.Decompress);
    int stride = width * 4;
    byte[] pixels = new byte[stride * height];
    byte[] scanline = new byte[stride];
    int Paeth(int a, int b, int c)
    {
        int p = a + b - c, da = Math.Abs(p - a), db = Math.Abs(p - b), dc = Math.Abs(p - c);
        return da <= db && da <= dc ? a : db <= dc ? b : c;
    }
    for (int y = 0; y < height; y++)
    {
        int filter = inflater.ReadByte();
        inflater.ReadExactly(scanline);
        for (int x = 0; x < stride; x++)
        {
            int a = x >= 4 ? pixels[y * stride + x - 4] : 0;
            int b = y > 0 ? pixels[(y - 1) * stride + x] : 0;
            int c = y > 0 && x >= 4 ? pixels[(y - 1) * stride + x - 4] : 0;
            int predictor = filter switch { 0 => 0, 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c), _ => throw new Exception("PNG filter") };
            pixels[y * stride + x] = unchecked((byte)(scanline[x] + predictor));
        }
    }
    Check(inflater.ReadByte() == -1, "RGBA scanline length");
    for (int frame = 0; frame < frameCount; frame++)
    {
        int left = frame % (width / frameWidth) * frameWidth, top = frame / (width / frameWidth) * frameHeight;
        int opaque = 0, transparent = 0;
        for (int y = top; y < top + frameHeight; y++)
        for (int x = left; x < left + frameWidth; x++)
        {
            byte alpha = pixels[(y * width + x) * 4 + 3];
            if (alpha == 0) transparent++;
            if (alpha == 255) opaque++;
        }
        Check(opaque > 0 && transparent > 0, name + " frame " + frame + " contains art and transparent pixels");
        if (checkGround)
            Check(Enumerable.Range(left, frameWidth).Any(x => pixels[((top + frameHeight - 1) * width + x) * 4 + 3] == 255),
                name + " frame " + frame + " has opaque ground contact");
    }
}
Console.WriteLine($"CitizenSettlement: {checks} checks passed");
