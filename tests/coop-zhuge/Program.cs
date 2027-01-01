using System.Buffers.Binary;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.ZhugeSync;

WireLayouts();
StreamWireLayouts();
foreach (var kind in new[] { BuyKind.CottageVisit, BuyKind.Prayer, BuyKind.WorkshopUnlock, BuyKind.MuNiu })
{
    ConcurrentBuy(kind);
    LostApproval(kind);
}
BindingAndClock();
HostRebindAndFx();
HostRebindWithLostApproval();
StreamBindingAndScope();
LostStreamBaseline(supersedingRevision: false);
LostStreamBaseline(supersedingRevision: true);
WorkshopGates();
StatusChanges();
Console.WriteLine("PASS coop-zhuge (wire layouts, dual-currency arbitration, retries, binding, pose, FX, MuNiu and Liuma)");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static Snapshot State(BuyKind kind = BuyKind.CottageVisit)
{
    Flags flags = Flags.Active | Flags.CottageActive;
    byte visits = 2;
    if (kind == BuyKind.CottageVisit) flags |= Flags.CottageCanPay;
    else
    {
        visits = 3;
        flags |= Flags.Unlocked | Flags.PavilionActive;
        if (kind == BuyKind.Prayer) flags |= Flags.PrayerCanPay | Flags.WorkshopUnlocked;
        else flags |= Flags.WorkshopCanPay;
        if (kind == BuyKind.MuNiu) flags |= Flags.WorkshopUnlocked;
    }
    return new(flags, 2, visits, 6, 9, 1, 2, 3, 4, 5, 6, ZhugeEastWindPolicy.TotalDuration,
        new(PoseFlags.Present | PoseFlags.FacingRight, 31, 7, 8, 9));
}

static byte Price(BuyKind kind) => kind switch
{
    BuyKind.CottageVisit => 1,
    BuyKind.MuNiu => 8,
    _ => 10,
};

static void WireLayouts()
{
    var expected = State(BuyKind.MuNiu);
    var snapshot = new byte[SnapshotBytes];
    expected.Write(snapshot, 0x04030201, 0x08070605);
    Check(snapshot.Length == 57 && snapshot.Take(9).SequenceEqual(new byte[] { 1, 1, 2, 3, 4, 5, 6, 7, 8 })
        && snapshot[43] == (byte)expected.Pose.Flags && Snapshot.TryRead(snapshot, out var state) && state == expected,
        "snapshot layout/round-trip");
    var pose = new byte[PoseBytes];
    Header(pose);
    expected.Pose.Write(pose.AsSpan(9));
    Check(KongmingPose.TryRead(pose, out var actor) && actor == expected.Pose, "pose round-trip");
    var fx = new byte[FxBytes];
    Header(fx);
    var expectedFx = new FxEvent(1, -1f, 1f, 2f);
    expectedFx.Write(fx);
    Check(FxEvent.TryRead(fx, out var sweep) && sweep == expectedFx, "FX round-trip");
    var buy = new byte[11];
    foreach (var kind in new[] { BuyKind.CottageVisit, BuyKind.Prayer, BuyKind.WorkshopUnlock, BuyKind.MuNiu })
    {
        WriteBuyRequest(buy, 1, 1, kind, Price(kind));
        Check(TryReadBuyRequest(buy, out var decoded, out byte price) && decoded == kind && price == Price(kind),
            "buy request round-trip");
        byte wrongPrice = kind == BuyKind.WorkshopUnlock ? Price(BuyKind.MuNiu) : Price(BuyKind.WorkshopUnlock);
        if (wrongPrice == Price(kind)) wrongPrice = 1;
        InvalidByte(buy, 10, wrongPrice, ValidBuy);
    }
    var result = new byte[10];
    foreach (bool approved in new[] { false, true })
    {
        WriteBuyResult(result, 1, 1, approved);
        Check(TryReadBuyResult(result, out bool read) && approved == read, "buy result round-trip");
    }

    Packet[] packets = [
        new(snapshot, p => Snapshot.TryRead(p, out _)),
        new(pose, p => KongmingPose.TryRead(p, out _)),
        new(fx, p => FxEvent.TryRead(p, out _)),
        new(buy, ValidBuy),
        new(result, p => TryReadBuyResult(p, out _)),
    ];
    foreach (var packet in packets) CheckWireEnvelope(packet);

    foreach (var (offset, value) in new (int, byte)[] { (10, 16), (11, 65), (12, 4), (13, 8), (14, 7),
        (14, 12), (43, 8), (44, 32) })
        InvalidByte(snapshot, offset, value, packets[0].Valid);
    InvalidByte(pose, 9, 8, packets[1].Valid);
    InvalidByte(pose, 10, 32, packets[1].Valid);
    InvalidByte(fx, 9, 2, packets[2].Valid);
    InvalidByte(buy, 9, 0, ValidBuy);
    InvalidByte(buy, 9, 5, ValidBuy);
    InvalidByte(buy, 10, 255, ValidBuy);
    InvalidByte(result, 9, 2, packets[4].Valid);
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        foreach (int offset in new[] { 15, 19, 23, 27, 31, 35, 39, 45, 49, 53 })
            InvalidFloat(snapshot, offset, invalid, packets[0].Valid);
        foreach (int offset in new[] { 11, 15, 19 }) InvalidFloat(pose, offset, invalid, packets[1].Valid);
        foreach (int offset in new[] { 10, 14, 18 }) InvalidFloat(fx, offset, invalid, packets[2].Valid);
    }
    InvalidFloat(snapshot, 39, -0.1f, packets[0].Valid);
    InvalidFloat(snapshot, 39, ZhugeEastWindPolicy.TotalDuration + 0.1f, packets[0].Valid);
}

static void CheckWireEnvelope(Packet packet)
{
    for (int size = 0; size < packet.Bytes.Length; size++)
        Check(!packet.Valid(packet.Bytes[..size]), "accepted truncated packet");
    Check(!packet.Valid([.. packet.Bytes, 0]), "accepted trailing byte");
    InvalidByte(packet.Bytes, 0, 2, packet.Valid);
    foreach (int offset in new[] { 1, 5 })
    {
        var invalid = packet.Bytes.ToArray();
        Array.Clear(invalid, offset, 4);
        Check(!packet.Valid(invalid), "accepted zero nonce or id");
    }
}

static MuNiuSnapshot MuNiuState(int count)
    => new(Enumerable.Range(1, count).Select(i => new MuNiuOperatorState((short)i, 7, 47, i, 0.75f, -i)).ToArray(),
        Enumerable.Range(100, count).Select(i => (short)i).ToArray());

static LiumaSnapshot LoadedLiuma()
    => new(7, 7, 6, 34, 35, 36, 37, 38, 39, 5f, 0.75f, 6,
        0x102, 0x203, 0x304, 0x405, 0x506, 0x607, 0);

static void StreamWireLayouts()
{
    foreach (int count in new[] { 0, 2, 8 })
    {
        var state = MuNiuState(count);
        var packet = new byte[state.Bytes];
        state.Write(packet, 1, 1);
        Check(packet.Length == 11 + count * 18 && packet.Length <= 155
            && MuNiuSnapshot.TryRead(packet, out var read) && state.EqualsState(read), "MuNiu round-trip");
        CheckWireEnvelope(new(packet, p => MuNiuSnapshot.TryRead(p, out _)));
    }

    var maxMuNiu = MuNiuState(8);
    var muNiu = new byte[maxMuNiu.Bytes];
    maxMuNiu.Write(muNiu, 1, 1);
    Check(muNiu.Length == 155, "maximum MuNiu packet size");
    bool ValidMuNiu(byte[] packet) => MuNiuSnapshot.TryRead(packet, out _);
    foreach (var (offset, value) in new (int, byte)[] { (9, 9), (10, 9), (9, 7), (10, 7), (13, 8), (14, 48) })
        InvalidByte(muNiu, offset, value, ValidMuNiu);
    foreach (short invalid in new short[] { 0, -1 })
    {
        InvalidShort(muNiu, 11, invalid, ValidMuNiu);
        InvalidShort(muNiu, 11 + 8 * MuNiuOperatorBytes, invalid, ValidMuNiu);
    }
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        foreach (int offset in new[] { 15, 19, 23 }) InvalidFloat(muNiu, offset, invalid, ValidMuNiu);

    Check(MaxLiumaBarrels == ZhugeLiumaPolicy.MaxBarrels && MaxLiumaBarrels == 6, "Liuma capacity mismatch");
    Check(LiumaBytes == 41 && LiumaBytes <= 192 && ProtocolVersion == 1, "Liuma packet size or protocol version");
    var loaded = LoadedLiuma();
    var tool = new LiumaSnapshot(1, 4, 1, 8, 0, 0, 0, 0, 0, -3f, 1.25f, 0, 0, 0, 0, 0, 0, 0, 0x1234);
    var empty = tool with { WagonCount = 0, WagonFrame0 = 0, CarriedToolNetId = 0 };
    var three = loaded with { WagonCount = 3, WagonFrame3 = 0, WagonFrame4 = 0, WagonFrame5 = 0,
        BarrelCount = 3, BarrelNetId3 = 0, BarrelNetId4 = 0, BarrelNetId5 = 0 };
    var partial = loaded with { BarrelCount = 4, BarrelNetId4 = 0, BarrelNetId5 = 0 };
    foreach (var state in new[] { default, empty, tool, three, loaded, partial })
    {
        var packet = new byte[LiumaBytes];
        state.Write(packet, 0x04030201, 0x08070605);
        Check(state.Valid && LiumaSnapshot.TryRead(packet, out var read) && read == state, "Liuma round-trip");
        Check(packet.Take(9).SequenceEqual(new byte[] { 1, 1, 2, 3, 4, 5, 6, 7, 8 })
            && packet[9] == state.Flags && packet[10] == state.HeadFrame && packet[11] == state.WagonCount
            && BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(18)) == BitConverter.SingleToInt32Bits(state.X)
            && BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(22)) == BitConverter.SingleToInt32Bits(state.GroundY)
            && packet[26] == state.BarrelCount
            && BinaryPrimitives.ReadInt16LittleEndian(packet.AsSpan(39)) == state.CarriedToolNetId, "Liuma wire layout");
        for (int i = 0; i < MaxLiumaBarrels; i++)
            Check(packet[12 + i] == state.WagonFrame(i)
                && BinaryPrimitives.ReadInt16LittleEndian(packet.AsSpan(27 + i * 2)) == state.BarrelNetId(i),
                $"Liuma wire slot {i}");
        CheckWireEnvelope(new(packet, p => LiumaSnapshot.TryRead(p, out _)));
    }

    for (int i = 0; i < MaxLiumaBarrels; i++)
    {
        short id = (short)(0x101 * (i + 1) + 1);
        Check(loaded.WagonFrame(i) == 34 + i && loaded.BarrelNetId(i) == id && loaded.ContainsBarrel(id),
            $"Liuma accessor or membership slot {i}");
    }
    foreach (int index in new[] { -1, MaxLiumaBarrels, int.MaxValue })
        Check(loaded.WagonFrame(index) == 0 && loaded.BarrelNetId(index) == 0, "Liuma out-of-range access");
    Check(!loaded.ContainsBarrel(0) && !loaded.ContainsBarrel(-1) && !loaded.ContainsBarrel(777)
        && !tool.ContainsBarrel(tool.CarriedToolNetId) && !(loaded with { BarrelCount = 4 }).ContainsBarrel(0x506)
        && !(loaded with { BarrelCount = 4 }).ContainsBarrel(0x607)
        && !(loaded with { BarrelCount = 255 }).ContainsBarrel(777), "Liuma invalid or stale barrel membership");
    Check(loaded.SameEntities(loaded with { X = -1f, WagonFrame5 = 0 })
        && !loaded.SameEntities(loaded with { BarrelNetId3 = 11 })
        && !loaded.SameEntities(loaded with { BarrelNetId4 = 12 })
        && !loaded.SameEntities(loaded with { BarrelNetId5 = 13 }), "Liuma stream entity change detection");

    bool ValidLiuma(byte[] packet) => LiumaSnapshot.TryRead(packet, out _);
    var liuma = new byte[LiumaBytes];
    loaded.Write(liuma, 1, 1);
    foreach (var (offset, value) in new (int, byte)[] { (9, 8), (10, 8), (11, 7), (26, 7) })
        InvalidByte(liuma, offset, value, ValidLiuma);
    for (int i = 0; i < MaxLiumaBarrels; i++)
    {
        InvalidByte(liuma, 12 + i, 40, ValidLiuma);
        int offset = 27 + i * 2;
        InvalidShort(liuma, offset, 0, ValidLiuma);
        InvalidShort(liuma, offset, -1, ValidLiuma);
        InvalidShort(liuma, offset, short.MinValue, ValidLiuma);
        foreach (short validId in new short[] { 1, short.MaxValue })
        {
            var boundary = liuma.ToArray();
            boundary[12 + i] = 39;
            BinaryPrimitives.WriteInt16LittleEndian(boundary.AsSpan(offset), validId);
            Check(LiumaSnapshot.TryRead(boundary, out var read) && read.BarrelNetId(i) == validId
                && read.WagonFrame(i) == 39, $"Liuma rejected valid slot boundary {i}");
        }
    }
    InvalidByte(liuma, 26, 5, ValidLiuma);
    InvalidShort(liuma, 39, -1, ValidLiuma);
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        foreach (int offset in new[] { 18, 22 }) InvalidFloat(liuma, offset, invalid, ValidLiuma);
    tool.Write(liuma, 1, 1);
    for (int i = 0; i < MaxLiumaBarrels; i++)
    {
        InvalidShort(liuma, 27 + i * 2, 1, ValidLiuma);
        InvalidShort(liuma, 27 + i * 2, -1, ValidLiuma);
    }
}

static void InvalidShort(byte[] original, int offset, short value, Func<byte[], bool> valid)
{
    var packet = original.ToArray();
    BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(offset), value);
    Check(!valid(packet), $"accepted invalid short {value} at {offset}");
}

static bool ValidBuy(byte[] packet) => TryReadBuyRequest(packet, out _, out _);

static void Header(byte[] packet)
{
    packet[0] = ProtocolVersion;
    packet[1] = packet[5] = 1;
}

static void InvalidByte(byte[] original, int offset, byte value, Func<byte[], bool> valid)
{
    var packet = original.ToArray();
    packet[offset] = value;
    Check(!valid(packet), $"accepted invalid byte {value} at {offset}");
}

static void InvalidFloat(byte[] original, int offset, float value, Func<byte[], bool> valid)
{
    var packet = original.ToArray();
    BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(offset), BitConverter.SingleToInt32Bits(value));
    Check(!valid(packet), $"accepted invalid float {value} at {offset}");
}

static void ConcurrentBuy(BuyKind kind)
{
    var pair = new Pair(State(kind));
    pair.Connect();
    Check(!pair.Guest.TryBeginBuy(kind, 2, out _) && !pair.Guest.TryBeginBuy((BuyKind)5, Price(kind), out _),
        "guest accepted wrong price or kind");
    Check(pair.Guest.TryBeginBuy(kind, Price(kind), out uint id), "could not begin simultaneous purchase");
    var buy = pair.ClientStep(0.1f).Single(p => p.Kind == KindBuyRequest);
    pair.Status = Pair.Sold(pair.Status, kind);
    pair.DeliverToGuest(pair.HostStep(0.1f).Single());
    Check(!pair.Guest.TryConsumeBuyOutcome(out _, out _), "host's purchase snapshot settled the guest's escrow");

    var wrongResult = new byte[10];
    WriteBuyResult(wrongResult, 1, id + 1, true);
    pair.Guest.Receive(PlayerOne, pair.GuestGen, KindBuyResult, wrongResult);
    Check(!pair.Guest.TryConsumeBuyOutcome(out _, out _), "wrong request id approved");

    int captures = pair.Captures;
    pair.DeliverToHost(buy);
    var reply = pair.HostStep(0.2f);
    Check(pair.Captures == captures + 2 && pair.Executions == 0, "sold shop was executed or was not recaptured");
    Check(reply.Select(p => p.Kind).SequenceEqual(new[] { KindBuyResult, KindSnapshot }), "rejection sent after snapshot");
    pair.DeliverToGuest(reply[1]);
    Check(!pair.Guest.TryConsumeBuyOutcome(out _, out _), "second sold snapshot settled the guest's escrow");
    pair.DeliverToGuest(reply[0]);
    Check(pair.Guest.TryConsumeBuyOutcome(out var rejected, out uint req) && rejected == BuyStatus.Rejected && req == id,
        "explicit rejection did not release matching escrow");
    pair.DeliverToHost(buy);
    Check(TryReadBuyResult(pair.HostStep(0.3f).Single(p => p.Kind == KindBuyResult).Bytes, out bool replayed)
        && !replayed, "rejection was not replayed");
}

static void LostApproval(BuyKind kind)
{
    var pair = new Pair(State(kind));
    pair.Connect();
    Check(pair.Guest.TryBeginBuy(kind, Price(kind), out uint id), "could not begin paid purchase");
    var original = pair.ClientStep(1).Single(p => p.Kind == KindBuyRequest);
    var wrong = original.Bytes.ToArray();
    wrong[10] = 9;
    pair.Host.Receive(PlayerOne, pair.HostGen, KindBuyRequest, wrong);
    wrong[9] = 5;
    wrong[10] = Price(kind);
    pair.Host.Receive(PlayerOne, pair.HostGen, KindBuyRequest, wrong);
    pair.Host.Receive(0, pair.HostGen, original.Kind, original.Bytes);
    pair.Host.Receive(PlayerOne, pair.HostGen + 1, original.Kind, original.Bytes);
    Check(pair.HostStep(1).Count == 0 && pair.Executions == 0, "host accepted malformed or unauthorized buy");
    pair.DeliverToHost(original);
    pair.DeliverToHost(original);
    int captures = pair.Captures;
    var first = pair.HostStep(1.1f);
    Check(pair.Executions == 1 && pair.LastBuy == (kind, Price(kind)) && pair.Captures == captures + 2
        && first.Select(p => p.Kind).SequenceEqual(new[] { KindBuyResult, KindSnapshot }), "approval order or arbitration");
    pair.DeliverToGuest(first[1]);
    Check(pair.Guest.ClientSnapshot == pair.Status && !pair.Guest.TryConsumeBuyOutcome(out _, out _),
        "post-buy snapshot missing or inferred approval");
    Check(pair.ClientStep(2.9f).All(p => p.Kind != KindBuyRequest), "retried before two seconds");
    var retry = pair.ClientStep(3).Single(p => p.Kind == KindBuyRequest);
    Check(retry.Bytes.SequenceEqual(original.Bytes), "retry changed its wire identity");
    pair.DeliverToHost(retry);
    var replay = pair.HostStep(3).First();
    Check(replay.Kind == KindBuyResult && replay.Bytes.SequenceEqual(first[0].Bytes) && pair.Executions == 1,
        "lost approval was not replayed exactly once");
    pair.DeliverToGuest(replay);
    pair.DeliverToGuest(replay);
    Check(pair.Guest.TryConsumeBuyOutcome(out var approved, out uint req) && approved == BuyStatus.Approved
        && req == id && !pair.Guest.TryConsumeBuyOutcome(out _, out _), "approval settled zero or multiple times");
}

static void BindingAndClock()
{
    var pair = new Pair(State());
    pair.Connect(100);
    Check(pair.Guest.TryBeginBuy(BuyKind.CottageVisit, 1, out var first), "clock test buy refused");
    pair.ClientStep(100);
    pair.ClientStep(101);
    Check(pair.ClientStep(11).Count == 0 && pair.ClientStep(11.9f).Count == 0, "clock rewind shortened retry");
    Check(pair.ClientStep(12).Any(p => p.Kind == KindBuyRequest), "clock rewind extended retry");
    pair.ClientStep(17.9f);
    Check(!pair.Guest.TryConsumeBuyOutcome(out _, out _), "clock rewind shortened timeout");
    pair.ClientStep(18);
    Check(pair.Guest.TryConsumeBuyOutcome(out var timeout, out uint id) && timeout == BuyStatus.TimedOut && id == first,
        "clock rewind extended timeout");

    Check(pair.Guest.TryBeginBuy(BuyKind.CottageVisit, 1, out var second), "could not buy after timeout");
    pair.Guest.OnBindingInvalidated(0, pair.GuestGen);
    pair.Guest.OnBindingInvalidated(PlayerOne, pair.GuestGen + 1);
    Check(!pair.Guest.TryConsumeBuyOutcome(out _, out _), "foreign invalidation cancelled buy");
    pair.Guest.OnBindingInvalidated(PlayerOne, pair.GuestGen);
    pair.Guest.Reset();
    Check(pair.Guest.ClientSnapshot == null && pair.Guest.TryConsumeBuyOutcome(out var cancelled, out id)
        && cancelled == BuyStatus.Cancelled && id == second, "binding invalidation lost matching cancellation");
    pair.Guest.Reset();
    Check(!pair.Guest.TryConsumeBuyOutcome(out _, out _), "reset cancelled twice");

    var newer = pair.ClientStep(19).Single();
    var older = newer.Bytes.ToArray();
    older[1] = 1;
    pair.DeliverToHost(newer);
    pair.DeliverToHost(new Frame(KindRequest, older));
    var snapshot = pair.HostStep(19).Single();
    Check(snapshot.Bytes[1] == newer.Bytes[1], "A-B-A changed the host session nonce");
    pair.Host.OnBindingInvalidated(PlayerOne, pair.HostGen++);
    pair.HostStep(19.1f);
    pair.DeliverToHost(new Frame(KindRequest, older));
    Check(pair.HostStep(19.2f).Count == 0, "retired client nonce revived on a host rebind");
}

static void HostRebindAndFx()
{
    var pair = new Pair(State());
    pair.Connect();
    var pose = pair.Status.Pose;
    bool Loopback(byte kind, ReadOnlySpan<byte> bytes)
    {
        pair.Guest.Receive(PlayerOne, pair.GuestGen, kind, bytes);
        return true;
    }

    var originalRevision = pair.Guest.ClientRevision;
    pair.Host.SendPose(pose with { X = 31 }, Loopback);
    pair.Host.SendFx(new(1, 1, 0, 0), Loopback);
    Check(pair.Guest.ClientPose.X == 31 && pair.Guest.TryDequeueFx(out var oldFx) && oldFx.X == 1, "initial streams");

    pair.Host.OnBindingInvalidated(PlayerOne, pair.HostGen++);
    pair.HostStep(4);
    pair.Status = pair.Status with { Visits = 1 };
    var keepalive = pair.ClientStep(5).Single(p => p.Kind == KindRequest);
    pair.DeliverToHost(keepalive);
    pair.DeliverToGuest(pair.HostStep(5).Single());
    Check(pair.Guest.ClientRevision > originalRevision && pair.Guest.ClientSnapshot == pair.Status,
        "same-nonce keepalive failed to restore the baseline");
    pair.Host.SendPose(pose with { X = 32 }, Loopback);
    pair.Host.SendFx(new(0, 2, 0, 0), Loopback);
    Check(pair.Guest.ClientPose.X == 32 && pair.Guest.TryDequeueFx(out var resumed) && resumed.X == 2,
        "post-rebind pose or FX sequence was rejected");

    for (int i = 0; i < FxEventCapacity + 3; i++)
        pair.Host.SendFx(new((byte)(i % 2), i, 0, 0), (kind, bytes) =>
        {
            Loopback(kind, bytes);
            return Loopback(kind, bytes);
        });
    for (int i = 3; i < FxEventCapacity + 3; i++)
        Check(pair.Guest.TryDequeueFx(out var fx) && fx.X == i && fx.Direction == i % 2, "FX queue order, capacity or dedup");
    Check(!pair.Guest.TryDequeueFx(out _), "FX queue exceeded 32");
}

static void HostRebindWithLostApproval()
{
    var pair = new Pair(State());
    pair.Connect();
    Check(pair.Guest.TryBeginBuy(BuyKind.CottageVisit, 1, out uint id), "rebind purchase refused");
    foreach (var packet in pair.ClientStep(0)) pair.DeliverToHost(packet);
    var approved = pair.HostStep(0).First();
    Check(approved.Kind == KindBuyResult && pair.Executions == 1, "host did not commit before rebind");
    pair.Host.OnBindingInvalidated(PlayerOne, pair.HostGen++);
    pair.HostStep(1);
    var retry = pair.ClientStep(2);
    pair.DeliverToHost(retry.Single(packet => packet.Kind == KindBuyRequest));
    Check(pair.HostStep(2).Count == 0, "host accepted a buy before the nonce handshake");
    pair.DeliverToHost(retry.Single(packet => packet.Kind == KindRequest));
    foreach (var packet in pair.HostStep(2)) pair.DeliverToGuest(packet);
    foreach (var packet in pair.ClientStep(4)) pair.DeliverToHost(packet);
    var replay = pair.HostStep(4).First();
    Check(replay.Kind == KindBuyResult && replay.Bytes.SequenceEqual(approved.Bytes) && pair.Executions == 1,
        "host rebind did not retain the committed purchase receipt");
    pair.DeliverToGuest(replay);
    Check(pair.Guest.TryConsumeBuyOutcome(out var status, out uint req) && status == BuyStatus.Approved && req == id,
        "rebound host did not settle the original guest escrow");
}

static void WorkshopGates()
{
    foreach (var kind in new[] { BuyKind.WorkshopUnlock, BuyKind.MuNiu })
    {
        var state = State(kind);
        Check(state.CanPay(kind), "eligible workshop blocked");
        Check(!(state with { State = state.State | Flags.Paused }).CanPay(kind), "paused workshop accepted payment");
        foreach (var required in new[] { Flags.Active, Flags.Unlocked, Flags.PavilionActive, Flags.WorkshopCanPay })
            Check(!(state with { State = state.State & ~required }).CanPay(kind), $"workshop allowed payment without {required}");
    }

    var pair = new Pair(State(BuyKind.WorkshopUnlock));
    pair.Connect();
    Check(!pair.Guest.TryBeginBuy(BuyKind.MuNiu, 8, out _), "locked workshop sold a MuNiu");
    Check(pair.Guest.TryBeginBuy(BuyKind.WorkshopUnlock, 10, out uint unlock), "workshop unlock refused");
    foreach (var frame in pair.ClientStep(0.1f)) pair.DeliverToHost(frame);
    foreach (var frame in pair.HostStep(0.1f)) pair.DeliverToGuest(frame);
    Check(pair.Guest.TryConsumeBuyOutcome(out var status, out uint id) && status == BuyStatus.Approved && id == unlock
        && !pair.Guest.TryBeginBuy(BuyKind.WorkshopUnlock, 10, out _) && !pair.Guest.TryBeginBuy(BuyKind.MuNiu, 10, out _)
        && pair.Guest.TryBeginBuy(BuyKind.MuNiu, 8, out _), "workshop unlock did not switch from ten to eight coins");
}

static (Frame MuNiu, Frame Liuma) CaptureStreams(Engine host, MuNiuSnapshot muNiu, LiumaSnapshot liuma)
{
    Frame mu = default, liu = default;
    Check(host.SendMuNiu(muNiu, (kind, bytes) => { mu = new(kind, bytes.ToArray()); return true; })
        && mu.Kind == KindMuNiuState, "MuNiu stream could not be sent");
    Check(host.SendLiuma(liuma, (kind, bytes) => { liu = new(kind, bytes.ToArray()); return true; })
        && liu.Kind == KindLiumaState, "Liuma stream could not be sent");
    return (mu, liu);
}

static void StreamBindingAndScope()
{
    var pair = new Pair(State(BuyKind.MuNiu));
    pair.Connect();
    Check(pair.Host.StreamResyncDue, "initial connection did not schedule streams");
    pair.Host.MarkStreamsResynced();
    var muNiu = MuNiuState(2);
    var liuma = LoadedLiuma();
    var first = CaptureStreams(pair.Host, muNiu, liuma);
    pair.DeliverToGuest(first.MuNiu);
    pair.DeliverToGuest(first.Liuma);
    uint muVersion = pair.Guest.ClientMuNiuVersion, liuVersion = pair.Guest.ClientLiumaVersion;
    Check(muVersion > 0 && liuVersion > 0 && pair.Guest.ClientMuNiu.EqualsState(muNiu)
        && pair.Guest.ClientLiuma == liuma, "initial streams ignored");

    pair.Host.OnBindingInvalidated(PlayerOne, pair.HostGen++);
    pair.HostStep(4);
    Check(!pair.Host.CanSendStreams, "host streamed before keepalive recovery");
    pair.DeliverToHost(pair.ClientStep(5).Single(p => p.Kind == KindRequest));
    pair.DeliverToGuest(pair.HostStep(5).Single());
    Check(pair.Host.StreamResyncDue, "host-only rebind did not schedule immediate resync");
    pair.Host.MarkStreamsResynced();
    var updatedMuNiu = MuNiuState(1);
    var updatedLiuma = liuma with { X = 8f };
    var resumed = CaptureStreams(pair.Host, updatedMuNiu, updatedLiuma);
    pair.DeliverToGuest(resumed.MuNiu);
    pair.DeliverToGuest(resumed.Liuma);
    pair.DeliverToGuest(first.MuNiu);
    pair.DeliverToGuest(first.Liuma);
    Check(pair.Guest.ClientMuNiuVersion > muVersion && pair.Guest.ClientLiumaVersion > liuVersion
        && pair.Guest.ClientMuNiu.EqualsState(updatedMuNiu) && pair.Guest.ClientLiuma == updatedLiuma,
        "stream sequences reset on host rebind or allowed older state");

    pair.Status = pair.Status with { Land = 3 };
    pair.Host.SendFx(new(0, 1, 0, 0), (kind, bytes) => { pair.DeliverToGuest(new(kind, bytes.ToArray())); return true; });
    pair.DeliverToGuest(pair.HostStep(5.1f).Single());
    Check(pair.Guest.ClientMuNiu.EqualsState(MuNiuSnapshot.Empty) && !pair.Guest.ClientLiuma.Present
        && !pair.Guest.TryDequeueFx(out _), "island switch retained old stream state");
    pair.DeliverToGuest(resumed.MuNiu);
    pair.DeliverToGuest(resumed.Liuma);
    Check(pair.Guest.ClientMuNiu.EqualsState(MuNiuSnapshot.Empty) && !pair.Guest.ClientLiuma.Present,
        "old packets repopulated the new island");
    Check(pair.Host.StreamResyncDue, "new island did not schedule immediate streams");
    var island = CaptureStreams(pair.Host, muNiu, liuma);
    pair.DeliverToGuest(island.MuNiu);
    pair.DeliverToGuest(island.Liuma);
    Check(pair.Guest.ClientMuNiu.EqualsState(muNiu) && pair.Guest.ClientLiuma == liuma, "new island streams ignored");

    var whileActive = CaptureStreams(pair.Host, updatedMuNiu, updatedLiuma);
    pair.Status = pair.Status with { State = pair.Status.State & ~Flags.Active };
    pair.DeliverToGuest(pair.HostStep(5.2f).Single());
    pair.DeliverToGuest(whileActive.MuNiu);
    pair.DeliverToGuest(whileActive.Liuma);
    Check(!pair.Host.CanSendStreams && pair.Guest.ClientMuNiu.EqualsState(MuNiuSnapshot.Empty)
        && !pair.Guest.ClientLiuma.Present, "inactive scope retained or accepted streams");

    pair.Guest.Reset();
    Check(pair.Guest.ClientMuNiuVersion == 0 && pair.Guest.ClientLiumaVersion == 0, "reset retained client versions");
}

static void LostStreamBaseline(bool supersedingRevision)
{
    var pair = new Pair(State(BuyKind.MuNiu));
    pair.HostStep(0);
    pair.DeliverToHost(pair.ClientStep(0).Single());
    var initial = pair.HostStep(0).Single();
    Check(initial.Kind == KindSnapshot && pair.Host.StreamResyncDue, "missing initial snapshot");
    pair.Host.MarkStreamsResynced();
    var muNiu = MuNiuState(2);
    var liuma = LoadedLiuma();
    var early = CaptureStreams(pair.Host, muNiu, liuma);
    pair.DeliverToGuest(early.MuNiu);
    pair.DeliverToGuest(early.Liuma);
    Check(pair.Guest.ClientMuNiu.EqualsState(MuNiuSnapshot.Empty) && !pair.Guest.ClientLiuma.Present,
        "streams accepted before active snapshot");
    float recoveredAt = supersedingRevision ? 0.5f : RetrySeconds;
    if (supersedingRevision) pair.Status = pair.Status with { RightWorkshopCell = 10 };
    var recovery = pair.HostStep(recoveredAt).Single();
    Check(recovery.Kind == KindSnapshot && pair.Host.StreamResyncDue, "unacknowledged scope did not resend streams");
    if (supersedingRevision)
        Check(BinaryPrimitives.ReadUInt32LittleEndian(recovery.Bytes.AsSpan(5))
            != BinaryPrimitives.ReadUInt32LittleEndian(initial.Bytes.AsSpan(5)), "snapshot revision did not advance");
    pair.DeliverToGuest(recovery);
    Check(pair.Guest.ClientSnapshot?.RightWorkshopCell == pair.Status.RightWorkshopCell, "recovery snapshot was ignored");
    pair.Host.MarkStreamsResynced();
    var retried = CaptureStreams(pair.Host, muNiu, liuma);
    pair.DeliverToGuest(retried.MuNiu);
    pair.DeliverToGuest(retried.Liuma);
    Check(pair.Guest.ClientMuNiu.EqualsState(muNiu) && pair.Guest.ClientLiuma == liuma, "baseline recovery lost streams");

    pair.DeliverToHost(pair.ClientStep(recoveredAt).Single(frame => frame.Kind == KindAck));
    pair.Status = pair.Status with { RightWorkshopCell = 11 };
    Check(pair.HostStep(recoveredAt + 0.5f).Single().Kind == KindSnapshot && !pair.Host.StreamResyncDue,
        "status change resynced streams in an acknowledged scope");
}

static void StatusChanges()
{
    var start = Pair.Sold(State(BuyKind.Prayer), BuyKind.Prayer) with { EastWindElapsed = 12 };
    var pair = new Pair(start);
    pair.Connect();
    pair.Status = start with { EastWindElapsed = 13, Pose = start.Pose with { X = 8, Frame = 17 } };
    Check(pair.Status.SameStatus(start) && pair.HostStep(0.1f).Count == 0, "motion or elapsed advancement emitted snapshot");
    pair.Status = pair.Status with { EastWindElapsed = 0 };
    Check(pair.HostStep(0.2f).Single().Kind == KindSnapshot, "wind rewind was not published immediately");
    pair.Status = pair.Status with { State = pair.Status.State ^ Flags.DipperVisible };
    Check(pair.HostStep(0.3f).Single().Kind == KindSnapshot, "dipper toggle was not published immediately");
    pair.Status = pair.Status with { State = pair.Status.State ^ Flags.PrayerEngaged };
    Check(pair.HostStep(0.4f).Single().Kind == KindSnapshot, "prayer toggle was not published immediately");
    pair.Status = pair.Status with { Pose = default };
    Check(pair.HostStep(0.5f).Single().Kind == KindSnapshot, "pose presence change did not emit snapshot");
}

readonly record struct Packet(byte[] Bytes, Func<byte[], bool> Valid);
readonly record struct Frame(byte Kind, byte[] Bytes);

sealed class Pair(Snapshot initial)
{
    internal readonly Engine Host = new(), Guest = new();
    internal int HostGen = 7, GuestGen = 12, Captures, Executions;
    internal (BuyKind Kind, byte Price) LastBuy;
    internal Snapshot Status = initial;

    internal static Snapshot Sold(Snapshot state, BuyKind kind) => kind switch
    {
        BuyKind.CottageVisit => state with { State = (state.State & ~Flags.CottageCanPay) | Flags.Unlocked, Visits = 3 },
        BuyKind.WorkshopUnlock => state with { State = state.State | Flags.WorkshopUnlocked },
        BuyKind.MuNiu => state with { State = state.State & ~Flags.WorkshopCanPay, RightWorkshopCell = 11 },
        _ => state with
        {
            State = (state.State & ~Flags.PrayerCanPay) | Flags.PrayerEngaged | Flags.PrayerCoolingDown | Flags.DipperVisible,
            EastWindElapsed = 0f,
        },
    };

    internal List<Frame> HostStep(float now)
    {
        var frames = new List<Frame>();
        Host.HostTick(now, HostGen, _ => { Captures++; return Status; }, (kind, price) =>
        {
            Executions++;
            LastBuy = (kind, price);
            Status = Sold(Status, kind);
            return true;
        }, (kind, bytes) => { frames.Add(new(kind, bytes.ToArray())); return true; });
        return frames;
    }

    internal List<Frame> ClientStep(float now)
    {
        var frames = new List<Frame>();
        Guest.ClientTick(now, GuestGen, (kind, bytes) => { frames.Add(new(kind, bytes.ToArray())); return true; });
        return frames;
    }

    internal void Connect(float now = 0)
    {
        HostStep(now);
        foreach (var frame in ClientStep(now)) DeliverToHost(frame);
        foreach (var frame in HostStep(now)) DeliverToGuest(frame);
        foreach (var frame in ClientStep(now)) DeliverToHost(frame);
    }

    internal void DeliverToHost(Frame frame) => Host.Receive(PlayerOne, HostGen, frame.Kind, frame.Bytes);
    internal void DeliverToGuest(Frame frame) => Guest.Receive(PlayerOne, GuestGen, frame.Kind, frame.Bytes);
}
