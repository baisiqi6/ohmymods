using System.Buffers.Binary;
using System.IO.Compression;
using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.CitizenSettlementPolicy;
using Codec = KingdomEnhancedMod.CitizenSettlementSyncCodec;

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

Check(Policy.MaxCitizens(1) == 1 && Policy.MaxCitizens(2) == 4 && Policy.MaxCitizens(3) == 6, "capacities");
foreach (float native in new[] { 240f, 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
{
    Near(Policy.ComputeCooldown(native, 1), 240f);
    Near(Policy.ComputeCooldown(native, 2), 180f);
    Near(Policy.ComputeCooldown(native, 3), 120f);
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
float[] village = { -2.8f, -1.1f, 1.1f, 2.8f }, town = { -3.3f, -2f, -0.8f, 0.8f, 2f, 3.3f };
for (int i = 0; i < village.Length; i++) Near(Policy.CitizenOffset(2, i), village[i]);
for (int i = 0; i < town.Length; i++) Near(Policy.CitizenOffset(3, i), town[i]);
Near(Policy.SignOffsetX - Policy.SignRadius, 1.5f);
Near(Policy.SignOffsetX + Policy.SignRadius, 3.2f);
Near(Policy.WellOffsetX, 0f);
Near(Policy.WellRadius, 2.2f);
Near(Policy.WellTiredClearThreshold, 0.4f);
Near(Policy.WellFeedbackIntervalSeconds, 1.4f);
Near(Policy.RecoverStamina(0.2f, 0.5f), 0.4f);
Near(Policy.RecoverStamina(0.9f, 1f), 1f);
Near(Policy.LeftStallOffsetX, -1.55f);
Near(Policy.RightStallOffsetX, 1.55f);
Check(Policy.QuantizeX(-2.34f) == -234 && Policy.QuantizeX(1.25f) == 125, "centi units");
Check(Policy.MatchKey(100, 125) && !Policy.MatchKey(100, 126) && !Policy.MatchKey(int.MinValue, int.MaxValue), "key tolerance");
for (int i = 0; i < 8; i++)
    Check(Policy.FrameOrigin(i) == (i % 2 * 288, (3 - i / 2) * 96), "bottom-up frame origin");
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
