using System.Buffers.Binary;
using System.IO.Compression;
using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.TradingPostCaravanPolicy;
using Codec = KingdomEnhancedMod.TradingPostCaravanSyncCodec;

int checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    checks++;
}

var expected = new ForeignMercenarySpec[]
{
    new(ForeignMercenaryKind.SultanCannoneer, "M1", "苏丹炮兵", 6, 4, 2, 212, 74, 58),
    new(ForeignMercenaryKind.HeavyCrossbow, "M3", "重装弩手", 5, 6, 2, 68, 130, 212),
    new(ForeignMercenaryKind.EasternGeneral, "M4", "东方将军", 8, 2, 2, 224, 180, 60),
    new(ForeignMercenaryKind.LineMusketeer, "M5", "欧陆火枪兵", 5, 6, 2, 62, 140, 86),
    new(ForeignMercenaryKind.SengokuSamurai, "M10", "战国武士", 7, 4, 2, 200, 50, 50)
};
Check(ForeignMercenaryCatalog.Count == 5 && ForeignMercenaryCatalog.All.SequenceEqual(expected), "catalog");
for (int i = 0; i < expected.Length; i++) Check(ForeignMercenaryCatalog.Get((ForeignMercenaryKind)i) == expected[i], "lookup");
Check(TradingPostCaravanSaveDocument.PrefsKey == "KEM_TradingPostCaravan_v1", "persistence key");
Check(Policy.CoinsPaid(20, 8, 12) && !Policy.CoinsPaid(20, 9, 12) && !Policy.CoinsPaid(9, 0, 10) && !Policy.CoinsPaid(20, -1, 12), "wallet payment witness");
Check(Policy.PostRebuildPrice == 10 && Policy.CaravanDispatchPrice == 5 && Policy.PortalMarketBuildPrice == 12, "prices");

var exclusions = new Policy.Exclusion[] { new(10, 6.5f), new(-12, 7), new(22, 4.5f), new(-25, 7) };
var post = Policy.SelectFallbackPostX(0, -50, 50, exclusions);
Check(post.HasValue && Math.Abs(post.Value) > 7 && exclusions.All(e => Math.Abs(post.Value - e.X) > e.Radius), "safe fallback");
Check(post == Policy.SelectFallbackPostX(0, -50, 50, exclusions.Reverse()), "deterministic");
Check(Policy.SelectFallbackPostX(0, -50, 50, exclusions, 35) == 35, "preferred ruin");
Check(Policy.SelectFallbackPostX(0, -10, 10, exclusions) == null, "no safe space");
Check(Policy.SelectFallbackPostX(0, -50, 50, exclusions, 10) == post, "unsafe preferred rejected");
Check(Policy.SelectFallbackPostX(0, -50, 50, exclusions, 35, new Policy.Exclusion[] { new(37, 4f) }) == 35, "chopped merchant site accepted past forest padding");
Check(Policy.SelectFallbackPostX(0, -50, 50, exclusions, null, new Policy.Exclusion[] { new(8.5f, 4f) }) != 8.5f, "fallback avoids forest exclusion");
Check(Policy.ComputeStallStopCoins(CaravanStopKind.Campfire, 2, false) == 0
    && Policy.ComputeStallStopCoins(CaravanStopKind.Transit, 2, false) == 0
    && Policy.ComputeStallStopCoins(CaravanStopKind.Home, 2, false) == 0
    && Policy.ComputeStallStopCoins(CaravanStopKind.Settlement, 0, false) == 2
    && Policy.ComputeStallStopCoins(CaravanStopKind.Settlement, 2, false) == 3
    && Policy.ComputeStallStopCoins(CaravanStopKind.Dock, 1, false) == 3
    && Policy.ComputeStallStopCoins(CaravanStopKind.PortalMarket, 0, false) == 2
    && Policy.ComputeStallStopCoins(CaravanStopKind.PortalMarket, 0, true) == 3, "stall coin production and per-stop cap");
foreach (var (chest, frame) in new[] { (0, 0), (1, 1), (29, 1), (30, 2), (500, 2) })
    Check(Policy.ChestFrame(chest) == frame, "chest frame");
Check(Policy.Deposit(490, 20) == 500 && Policy.Deposit(10, 20) == 30, "chest cap");
Check(Policy.ComputeMaxPayableToPlayer(500, 29, 1000, false) == 1, "normal limit");
Check(Policy.ComputeMaxPayableToPlayer(500, 30, 1000, false) == 0, "normal full");
Check(Policy.ComputeMaxPayableToPlayer(500, 999, 1500, true) == 1, "bottomless limit");
Check(Policy.ComputeMaxPayableToPlayer(500, 1000, 1500, true) == 0, "bottomless full");
Check(Policy.ComputeMaxPayableToPlayer(3, 20, 25, true) == 3 && Policy.ComputeMaxPayableToPlayer(500, 24, 25, false) == 1, "capacity and balance");
Check(Policy.ComputeMaxPayableToPlayer(0, 0, 1000, true) == 0, "empty");

var portals = new CaravanPortal[] { new(-30, true), new(30, false), new(50, true) };
var walk = Policy.BuildRoute(-10, 0, new[] { 10f, 20f }, 40, Array.Empty<float>(), portals[..1]);
Check(walk.Select(s => s.Kind).SequenceEqual(new[] { CaravanStopKind.Campfire, CaravanStopKind.Settlement, CaravanStopKind.Settlement, CaravanStopKind.Dock, CaravanStopKind.Home }) && walk.All(s => !s.Warp), "walk");
var mixed = Policy.BuildRoute(-10, 0, new[] { 10f, 20f }, 40, Array.Empty<float>(), portals);
Check(mixed.Where(s => s.Kind == CaravanStopKind.PortalMarket).Select(s => s.X).SequenceEqual(new[] { -30f, 50f }), "only originals");
Check(mixed.Any(s => s.Warp) && mixed[^2].X == -30 && mixed[^1].X == -10 && mixed[^1].Kind == CaravanStopKind.Home, "warp return");
Check(!Policy.BuildRoute(-10, 0, Array.Empty<float>(), 40, new[] { 25f }, portals).Any(s => s.Kind == CaravanStopKind.Dock), "blocked dock");
Check(!Policy.BuildRoute(-10, 0, Array.Empty<float>(), 40, new[] { 40f }, portals).Any(s => s.Kind == CaravanStopKind.Dock), "hostile dock entrance");
Check(Policy.BuildRoute(-10, 0, Array.Empty<float>(), null, Array.Empty<float>(), new[] { new CaravanPortal(5, false), new CaravanPortal(10, false) }).All(s => !s.Warp), "no original");
Check(Policy.Profit(4, 2) == 42 && Policy.RetreatProfit(4, 2) == 21 && Policy.RetreatProfit(0, 0) == 0 && Policy.RetreatProfit(1, 0) == 9, "profits");
Check(Policy.MarketSideSign(20, 25) == -1 && Policy.MarketSideSign(20, 30) == 1, "market side");
Check(Policy.MarketSignOffsetX == 7.45f, "market sign offset");
Check(Policy.MarketSignOffsetX - 0.625f > Policy.StallOffsetX + 1.906f, "sign clears tent opaque span");
Check(Policy.MarketSignOffsetX - 0.625f > Policy.BannerOffsetX + 0.438f, "sign clears banner opaque span");
Check(Policy.MarketSignX(20f, 1) == 20f + Policy.MarketSignOffsetX
    && Policy.MarketSignX(20f, -1) == 20f - Policy.MarketSignOffsetX, "market sign symmetry");
float rightEdge = 20f + Policy.MarketSignOffsetX + 1f;
Check(Policy.MarketSideSign(20f, rightEdge - 0.01f) == -1, "just inside market margin");
Check(Policy.MarketSideSign(20f, rightEdge) == 1, "exact market margin");
Check(Policy.MarketSideSign(20f, rightEdge + 0.01f) == 1, "beyond market margin");
// Ground [-100, 100] with the 8-unit playable inset gives [-92, 92].
int rightPortalSide = Policy.MarketSideSign(87f, 92f);
Check(rightPortalSide == -1 && Policy.MarketSignX(87f, rightPortalSide) <= 92f, "right-edge market stays inside playable bounds");
int leftPortalSide = Policy.MarketSideSign(-87f, 92f);
Check(leftPortalSide == 1 && Policy.MarketSignX(-87f, leftPortalSide) >= -92f, "left-edge market stays inside playable bounds");
Check(Policy.ShouldShowRecruitSign(true, true, 3, 4), "recruit sign below cap");
Check(!Policy.ShouldShowRecruitSign(false, true, 0, 4), "unbuilt market");
Check(!Policy.ShouldShowRecruitSign(true, false, 0, 4), "recruit unavailable");
Check(!Policy.ShouldShowRecruitSign(true, true, 4, 4), "recruit at cap");
Check(!Policy.ShouldShowRecruitSign(true, true, 5, 4), "recruit above cap");
Check(!Policy.ShouldShowRecruitSign(true, true, 0, 0), "zero cap");
Check(!Policy.ShouldShowRecruitSign(true, true, 0, -1), "negative cap");

var islandLeftFirst = new TradingPostCaravanSaveDocument.Island { Post = new(-1000, true, 35) };
var islandRightFirst = new TradingPostCaravanSaveDocument.Island { Post = new(-1000, true, 35) };
var unbuiltLeft = new CaravanPortal(-40, true);
var unbuiltRight = new CaravanPortal(40, true);
Policy.AssignMarkets(islandLeftFirst.Markets, new[] { unbuiltLeft, unbuiltRight });
Policy.AssignMarkets(islandRightFirst.Markets, new[] { unbuiltRight, unbuiltLeft });
Check(islandLeftFirst.Markets.SequenceEqual(islandRightFirst.Markets)
    && islandLeftFirst.Markets[0].Kind == ForeignMercenaryKind.SultanCannoneer
    && islandLeftFirst.Markets[1].Kind == ForeignMercenaryKind.HeavyCrossbow, "deterministic X-order binding independent of repair order");

var island = new TradingPostCaravanSaveDocument.Island { Post = new(-1000, true, 35) };
Policy.AssignMarkets(island.Markets, portals.Reverse());
Check(island.Markets.Count == 2 && island.Markets[0].Key == -3000 && island.Markets[0].Kind == ForeignMercenaryKind.SultanCannoneer
    && island.Markets[1].Key == 5000 && island.Markets[1].Kind == ForeignMercenaryKind.HeavyCrossbow, "stable order");
string routeSpec = Policy.EncodeRoute(mixed);
var parsedRoute = new List<CaravanStop>();
Check(Policy.TryDecodeRoute(routeSpec, parsedRoute) && parsedRoute.SequenceEqual(mixed), "route round trip");
var rebuilt = Policy.BuildRoute(-10, 0, new[] { 4f, 10f, 20f }, 40, Array.Empty<float>(), portals);
Check(!rebuilt.SequenceEqual(parsedRoute) && parsedRoute.Count == mixed.Count && parsedRoute[1].X == 10f, "saved route stays immune to newly built closer settlements");
Check(!Policy.TryDecodeRoute("", parsedRoute) && !Policy.TryDecodeRoute("99:0:0", parsedRoute) && !Policy.TryDecodeRoute("1:abc:0", parsedRoute) && !Policy.TryDecodeRoute("1:0:2", parsedRoute), "malformed route spec");

island.Markets[0] = island.Markets[0] with { Built = true };
island.Caravan = new CaravanRecord(CaravanState.Walking, 1250, 1, 2, 1, 1, routeSpec);
Policy.AssignMarkets(island.Markets, new[] { new CaravanPortal(-60, true), new CaravanPortal(-30.1f, true), new CaravanPortal(100, true), new CaravanPortal(200, true), new CaravanPortal(300, true) });
Check(island.Markets.Count == 5 && island.Markets[0].Built && island.Markets[0].Kind == ForeignMercenaryKind.SultanCannoneer
    && island.Markets[2].Key == -6000 && island.Markets.Select(m => m.Kind).Distinct().Count() == 5, "no reshuffle");
string campaign = Guid.NewGuid().ToString("N"), challenge = Guid.NewGuid().ToString("N");
var save = new TradingPostCaravanSaveDocument();
save.Campaigns.Add(campaign); save.Challenges.Add(7, challenge); save.Islands.Add((campaign, 1), island); save.Islands.Add((challenge, 1), island.Copy());
string encoded = save.Encode();
var decoded = TradingPostCaravanSaveDocument.Decode(encoded + $"\nP|{campaign}|2|1|1|501\nM|{campaign}|1|12|8|1\nM|unknown|1|1|0|0\nM|{campaign}|1|24|0|0\nP|{campaign}|1|0|0|9\nK|{campaign}|2|1|0|1|0|0|0\nK|{campaign}|1|9|0|1|0|0|0\nK|{campaign}|1|1|0|1|0|0|0|99:0:0\nK|{campaign}|1|1|0|1|99|0|0|{routeSpec}");
Check(decoded.Encode() == encoded && decoded.Islands[(campaign, 1)].Caravan == island.Caravan, "save round trip with active caravan and malformed rows");
var legacy = TradingPostCaravanSaveDocument.Decode($"v1\nC|{campaign}\nP|{campaign}|1|-1000|1|35\nK|{campaign}|1|1|1250|1|2|1|1");
Check(legacy.Islands[(campaign, 1)].Caravan == new CaravanRecord(CaravanState.Walking, 1250, 1, 2, 1, 1, ""), "legacy 9-field K row backward compatibility");
decoded.DeleteIsland(campaign, 1);
Check(decoded.Islands.Count == 1, "island deletion");
decoded.Challenges.Clear(); decoded.Prune();
Check(decoded.Islands.Count == 0, "prune challenge");
Check(TradingPostCaravanSaveDocument.Decode("v2\n" + encoded).Islands.Count == 0, "version");
var badSlots = TradingPostCaravanSaveDocument.Decode($"v1\nC|bad\nC|{campaign}\nC|{campaign}");
Check(badSlots.Campaigns.SequenceEqual(new[] { "", campaign, "" }), "slot alignment");

Check(CoopRpcTransport.ChannelTradingPostCaravan == 18, "channel");
byte[] snap = Codec.EncodeSnapshot(1, 2, island);
Check(snap.Length <= 192 && Codec.TrySnapshot(snap, out int land, out uint revision, out var read) && land == 1 && revision == 2
    && read.Post == island.Post && read.Markets.SequenceEqual(island.Markets), "snapshot");
foreach (int offset in new[] { 0, 9, 14, 17, 18, 23, 24 })
{
    byte[] bad = (byte[])snap.Clone(); bad[offset] = 255;
    Check(!Codec.TrySnapshot(bad, out _, out _, out _), "malformed snapshot " + offset);
}
Check(!Codec.TrySnapshot(snap[..^1], out _, out _, out _), "snapshot truncation");
foreach (var kind in Enum.GetValues<Codec.PurchaseKind>())
foreach (var mercenary in Enum.GetValues<ForeignMercenaryKind>())
{
    var purchase = new Codec.Purchase(1, 7, kind, -1000, mercenary, Codec.Price(kind, mercenary));
    byte[] bytes = Codec.EncodePurchase(purchase);
    Check(Codec.TryPurchase(bytes, out var received) && received == purchase, "arm/request");
    byte[] frame = new byte[CoopRpcTransport.MaxFrameBytes];
    int size = CoopRpcTransport.WriteFrame(frame, 18, Codec.Request, bytes);
    Check(CoopRpcTransport.PeekFrame(frame.AsSpan(0, size), c => c == 18, out byte channel, out byte packet) == size
        && channel == 18 && packet == Codec.Request, "transport frame");
    foreach (bool approved in new[] { true, false })
    {
        var result = new Codec.Result(purchase, approved);
        byte[] receipt = Codec.EncodeResult(result);
        Check(Codec.TryResult(receipt, out var receivedResult) && receivedResult == result, "arm result/receipt");
        receipt[^1] = 2;
        Check(!Codec.TryResult(receipt, out _), "invalid result");
    }
    bytes[^1] = 0;
    Check(!Codec.TryPurchase(bytes, out _) && !Codec.TryPurchase(bytes[..^1], out _), "bad price/truncation");
}
var pose = new Codec.Position(1, 9, CaravanState.Retreating, 2.5f, -1, 7);
byte[] poseBytes = Codec.EncodePose(pose);
Check(Codec.TryPose(poseBytes, out var poseRead) && poseRead == pose, "pose");
poseBytes[9] = 255; Check(!Codec.TryPose(poseBytes, out _) && !Codec.TryPose(poseBytes[..^1], out _), "bad state or length");
poseBytes = Codec.EncodePose(pose); poseBytes[14] = 2; Check(!Codec.TryPose(poseBytes, out _), "bad direction");
var warp = new Codec.Teleport(1, 10, -30, 50);
byte[] warpBytes = Codec.EncodeWarp(warp);
Check(Codec.TryWarp(warpBytes, out var warpRead) && warpRead == warp, "warp");
BinaryPrimitives.WriteInt32LittleEndian(warpBytes.AsSpan(9), BitConverter.SingleToInt32Bits(float.NaN));
Check(!Codec.TryWarp(warpBytes, out _) && !Codec.TryWarp(warpBytes[..^1], out _), "bad warp");
var payout = new Codec.PayoutGrant(1, 11, 1);
byte[] payoutBytes = Codec.EncodePayout(payout);
Check(Codec.TryPayout(payoutBytes, out var payoutRead) && payoutRead == payout, "payout");
payoutBytes[^1] = 0;
Check(!Codec.TryPayout(payoutBytes, out _) && !Codec.TryPayout(payoutBytes[..^1], out _), "bad payout");
foreach (int credited in new[] { 0, 1 })
{
    var ack = new Codec.PayoutReceipt(1, 11, credited);
    byte[] ackBytes = Codec.EncodePayoutAck(ack);
    Check(Codec.TryPayoutAck(ackBytes, out var ackRead) && ackRead == ack, "payout ack " + credited);
}
byte[] badAck = Codec.EncodePayoutAck(new(1, 11, 1));
badAck[^1] = 11;
Check(!Codec.TryPayoutAck(badAck, out _) && !Codec.TryPayoutAck(badAck[..^1], out _), "bad payout ack");

// Delayed ACK & toggle coin conservation (1-coin chest never double-pays within the same live session)
var hostPayout = new TradingPostCaravanHostPayout();
var clientPayout = new TradingPostCaravanClientPayout();
int chestCoins = 1, p2Wallet = 10;
chestCoins--;
Check(hostPayout.Start(1, 50, 1, 0f, out var grant50), "start host payout");
// Client applies 50 at t=0.2, but ACK is delayed > 5s (past 6 retries)
Check(clientPayout.TryBeginApply(grant50, 1, enabled: true, out int apply50, out _) && apply50 == 1, "client accepts grant 50");
p2Wallet += apply50;
var delayedAck = clientPayout.CompleteApply(1, grant50.Id, apply50);
for (float t = 0.5f; t <= 8.0f; t += 0.5f)
{
    Check(!hostPayout.TryAbandon(online: true, clientPresent: true, 1, sessionEnded: false, out _, out _), "live session keeps pending across delay at " + t);
    Check(hostPayout.Pending.HasValue, "concurrent send still blocked at " + t);
    if (hostPayout.TryGetRetry(t, online: true, clientPresent: true, 1, out var retry50))
    {
        hostPayout.MarkRetrySent(t);
        Check(clientPayout.TryBeginApply(retry50, 1, enabled: true, out int dupApply, out var dupAck)
            && dupApply == 0 && dupAck == delayedAck, "duplicate retry replays ACK without re-crediting");
    }
}
Check(hostPayout.TryAcknowledge(delayedAck, out _, out int credited50, out int refund50)
    && credited50 == 1 && refund50 == 0 && !hostPayout.Pending.HasValue && chestCoins == 0 && p2Wallet == 11,
    "late ACK settles cleanly with 1 coin conserved");

// Client disabled caches zero credit so subsequent enable + Host retry cannot pay
chestCoins = 2;
chestCoins--;
Check(hostPayout.Start(1, 51, 1, 10f, out var grant51), "start payout while client disabled");
Check(clientPayout.TryBeginApply(grant51, 1, enabled: false, out int disabledApply, out var zeroAck)
    && disabledApply == 0 && zeroAck == new Codec.PayoutReceipt(1, 51, 0), "disabled client rejects with 0 ACK");
Check(hostPayout.TryGetRetry(10.6f, online: true, clientPresent: true, 1, out var retry51), "retry fires while enabled=false tolerated");
Check(clientPayout.TryBeginApply(retry51, 1, enabled: true, out int afterEnableApply, out var cachedZeroAck)
    && afterEnableApply == 0 && cachedZeroAck == zeroAck, "re-enabling client cannot replay ID rejected while disabled");
Check(hostPayout.TryAcknowledge(cachedZeroAck, out _, out int credited51, out int refund51) && credited51 == 0 && refund51 == 1, "zero ACK refunds chest");
chestCoins += refund51;
Check(chestCoins == 2 && p2Wallet == 11, "chest coin conserved after disable/enable");

// Disconnect cancels pending and refunds chest
chestCoins--;
Check(hostPayout.Start(1, 52, 1, 20f, out _), "start payout before disconnect");
Check(hostPayout.TryAbandon(online: true, clientPresent: false, 1, sessionEnded: false, out int dcLand, out int dcRefund)
    && dcLand == 1 && dcRefund == 1 && !hostPayout.Pending.HasValue, "client leave refunds chest");
chestCoins += dcRefund;
Check(chestCoins == 2, "coin restored on disconnect");

Check(TradingPostCaravanAtlas.Post.FrameOrigin(0) == (0, 96) && TradingPostCaravanAtlas.Post.FrameOrigin(3) == (224, 0), "post frame rects");
var signs = TradingPostCaravanAtlas.Signs;
Check(signs.Width == 192 && signs.Height == 48 && signs.Columns == 4 && signs.Rows == 1
    && signs.FrameWidth == 48 && signs.FrameHeight == 48, "sign atlas layout");
Check(Policy.SignFrame(Codec.PurchaseKind.Rebuild) == 0, "rebuild sign");
Check(Policy.SignFrame(Codec.PurchaseKind.Dispatch) == 1, "dispatch sign");
Check(Policy.SignFrame(Codec.PurchaseKind.Market) == 2, "market sign");
Check(Policy.SignFrame(Codec.PurchaseKind.Recruit) == 3, "recruit sign");
try
{
    Policy.SignFrame((Codec.PurchaseKind)255);
    throw new Exception("invalid purchase kind accepted");
}
catch (ArgumentOutOfRangeException) { checks++; }
for (int frame = 0; frame < 4; frame++)
    Check(signs.FrameOrigin(frame) == (frame * 48, 0), "sign frame rect " + frame);
foreach (var layout in new[] { TradingPostCaravanAtlas.Post, TradingPostCaravanAtlas.Chest, TradingPostCaravanAtlas.Stall, TradingPostCaravanAtlas.Banners, signs })
{
    using var resource = typeof(Policy).Assembly.GetManifestResourceStream(layout.Name + ".png");
    using var png = new MemoryStream();
    resource.CopyTo(png);
    byte[] data = png.ToArray();
    Check(data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "PNG signature");
    int width = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16)), height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20));
    Check(width == layout.Width && height == layout.Height && data[24] == 8 && data[25] == 6 && data[28] == 0, "RGBA8 atlas dimensions");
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
    for (int frame = 0; frame < layout.Columns * layout.Rows; frame++)
    {
        int left = frame % layout.Columns * layout.FrameWidth, top = frame / layout.Columns * layout.FrameHeight;
        int opaque = 0, transparent = 0;
        for (int y = top; y < top + layout.FrameHeight; y++)
        for (int x = left; x < left + layout.FrameWidth; x++)
        {
            byte alpha = pixels[(y * width + x) * 4 + 3];
            if (alpha == 0) transparent++;
            if (alpha == 255) opaque++;
        }
        Check(opaque > 0 && transparent > 0, "frame " + frame + " contains art and transparent pixels");
        if (layout == signs)
            Check(Enumerable.Range(left, layout.FrameWidth).Any(x => pixels[(47 * width + x) * 4 + 3] == 255),
                "sign frame " + frame + " has opaque ground contact");
    }
}
Console.WriteLine($"TradingPostCaravan: {checks} checks passed");
