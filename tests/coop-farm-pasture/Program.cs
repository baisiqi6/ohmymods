using System.Buffers.Binary;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.FarmPastureSync;

const int farmA = -1100, farmB = 2200;

WireLayouts();
StreamWireLayouts();
foreach (var kind in new[] { BuyKind.Build, BuyKind.Rebuy })
{
    ConcurrentBuy(kind);
    LostApproval(kind, rebind: false);
    HostRebindWithLostApproval(kind);
}
TimeoutAndCancellation();
StreamBindingAndScope();
LostStreamBaseline(supersedingRevision: false);
LostStreamBaseline(supersedingRevision: true);
StatusChanges();
Console.WriteLine("PASS coop-farm-pasture (wire layouts, Build/Rebuy arbitration, retries, binding, keeper and pen streams)");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static byte Price(BuyKind kind) => kind == BuyKind.Build ? (byte)12 : (byte)4;
static SlotInfo Slot(int key, BuyKind kind) =>
    new(key, SlotFlags.CanPay | (kind == BuyKind.Rebuy ? SlotFlags.Built : 0), key / 100f, -1.5f);

static Snapshot Ready(BuyKind kind = BuyKind.Build) => new(Flags.Active, 2, [Slot(farmA, kind), Slot(farmB, kind)]);

static Snapshot Sell(Snapshot snapshot, int farm)
    => snapshot with
    {
        Slots = snapshot.Slots.Select(slot => slot.FarmKey == farm
            ? slot with { Flags = (slot.Flags | SlotFlags.Built) & ~SlotFlags.CanPay } : slot).ToArray()
    };

static void WireLayouts()
{
    var expected = new Snapshot(Flags.Active | Flags.Paused | Flags.Night, 64,
        Enumerable.Range(-4, MaxSlots).Select(i => new SlotInfo(i, (SlotFlags)(i + 4), i + 0.25f, -2.5f)).ToArray());
    var bytes = new byte[expected.Bytes];
    expected.Write(bytes, 0x04030201, 0x08070605);
    Check(bytes.Length == 116 && bytes.Take(9).SequenceEqual(new byte[] { 1, 1, 2, 3, 4, 5, 6, 7, 8 })
        && bytes[9] == 7 && bytes[10] == 64 && bytes[11] == 8
        && BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12)) == -4 && bytes[16] == 0
        && BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(17)) == -3.75f
        && BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(21)) == -2.5f
        && Snapshot.TryRead(bytes, out var state) && expected.EqualsStatus(state), "slot layout/round trip");
    Check(Snapshot.TryRead(Encode(Snapshot.Empty), out var empty) && empty.EqualsStatus(Snapshot.Empty), "empty status");
    Check(expected.Slots[0].Side == -1 && expected.Slots[2].Side == 1 && expected.Slots[2].Site.NearEdge == -1.75f,
        "slot flags and site");

    static bool ValidStatus(byte[] p) => Snapshot.TryRead(p, out _);
    CheckEnvelope(bytes, ValidStatus);
    RejectByte(bytes, 9, 8, ValidStatus);
    RejectByte(bytes, 10, 65, ValidStatus);
    RejectByte(bytes, 11, 9, ValidStatus);
    RejectByte(bytes, 16, 8, ValidStatus);
    RejectInt(bytes, 12 + SlotBytes, -4, ValidStatus);
    RejectInt(bytes, 12 + SlotBytes, -5, ValidStatus);
    RejectNonFinite(bytes, ValidStatus, 17, 21);

    static bool ValidBuy(byte[] p) => TryReadBuyRequest(p, out _, out _, out _);
    foreach (var kind in new[] { BuyKind.Build, BuyKind.Rebuy })
    {
        var buy = new byte[BuyRequestBytes];
        WriteBuyRequest(buy, 1, 2, kind, Price(kind), farmA);
        Check(buy.Length == 15 && buy[9] == (byte)kind && buy[10] == Price(kind)
            && BinaryPrimitives.ReadInt32LittleEndian(buy.AsSpan(11)) == farmA
            && TryReadBuyRequest(buy, out var decoded, out byte price, out int farmKey)
            && decoded == kind && price == Price(kind) && farmKey == farmA, "purchase request layout/round trip");
        CheckEnvelope(buy, ValidBuy);
        RejectByte(buy, 9, 0, ValidBuy);
        RejectByte(buy, 9, 3, ValidBuy);
        RejectByte(buy, 10, kind == BuyKind.Build ? (byte)4 : (byte)12, ValidBuy);
    }

    foreach (bool approved in new[] { false, true })
    {
        var result = new byte[10];
        WriteBuyResult(result, 1, 2, approved);
        Check(TryReadBuyResult(result, out bool decoded) && decoded == approved, "purchase result round trip");
        CheckEnvelope(result, p => TryReadBuyResult(p, out _));
        RejectByte(result, 9, 2, p => TryReadBuyResult(p, out _));
    }
}

static void StreamWireLayouts()
{
    var keepers = new KeeperSnapshot(
        Enumerable.Range(1, MaxKeepers).Select(i => new KeeperPose((short)i, 3, 47, i + 0.5f, -1f)).ToArray(),
        Enumerable.Range(21, MaxTools).Select(i => (short)i).ToArray(),
        Enumerable.Range(31, MaxTools).Select(i => (short)i).ToArray());
    var keeperBytes = new byte[keepers.Bytes];
    keepers.Write(keeperBytes, 4, 9);
    Check(keeperBytes.Length == 140 && keeperBytes[9..12].SequenceEqual(new byte[] { 8, 8, 8 })
        && BinaryPrimitives.ReadInt16LittleEndian(keeperBytes.AsSpan(12)) == 1 && keeperBytes[14] == 3 && keeperBytes[15] == 47
        && BinaryPrimitives.ReadSingleLittleEndian(keeperBytes.AsSpan(16)) == 1.5f
        && BinaryPrimitives.ReadSingleLittleEndian(keeperBytes.AsSpan(20)) == -1f
        && BinaryPrimitives.ReadInt16LittleEndian(keeperBytes.AsSpan(108)) == 21
        && BinaryPrimitives.ReadInt16LittleEndian(keeperBytes.AsSpan(124)) == 31
        && KeeperSnapshot.TryRead(keeperBytes, out var actors) && actors.EqualsState(keepers), "keeper layout/round trip");
    static bool ValidKeepers(byte[] p) => KeeperSnapshot.TryRead(p, out _);
    CheckEnvelope(keeperBytes, ValidKeepers);
    foreach (int offset in new[] { 9, 10, 11 }) RejectByte(keeperBytes, offset, 9, ValidKeepers);
    foreach (int offset in new[] { 12, 108, 124 })
    {
        RejectShort(keeperBytes, offset, 0, ValidKeepers);
        RejectShort(keeperBytes, offset, -1, ValidKeepers);
    }
    RejectByte(keeperBytes, 14, 4, ValidKeepers);
    RejectByte(keeperBytes, 15, 48, ValidKeepers);
    RejectNonFinite(keeperBytes, ValidKeepers, 16, 20);

    var pens = new PenSnapshot(3, Enumerable.Range(-4, MaxSlots).Select(i =>
        new PenActivity(i, 254, 255, 254, 253, (short)(10 + i), 63, -9f, 1.25f)).ToArray());
    var penBytes = new byte[pens.Bytes];
    pens.Write(penBytes, 4, 9);
    Check(penBytes.Length == 163 && penBytes[9] == 3 && penBytes[10] == 8
        && BinaryPrimitives.ReadInt32LittleEndian(penBytes.AsSpan(11)) == -4
        && penBytes[15..19].SequenceEqual(new byte[] { 254, 255, 254, 253 })
        && BinaryPrimitives.ReadInt16LittleEndian(penBytes.AsSpan(19)) == 6 && penBytes[21] == 63
        && BinaryPrimitives.ReadSingleLittleEndian(penBytes.AsSpan(22)) == -9f
        && BinaryPrimitives.ReadSingleLittleEndian(penBytes.AsSpan(26)) == 1.25f
        && PenSnapshot.TryRead(penBytes, out var activity) && activity.EqualsState(pens)
        && activity.Pens[0].Phase == FarmPasturePhase.Flight && activity.Pens[0].Resting
        && activity.Pens[0].AttackCounter == 15, "pen layout/round trip");

    static bool ValidPens(byte[] p) => PenSnapshot.TryRead(p, out _);
    CheckEnvelope(penBytes, ValidPens);
    RejectByte(penBytes, 9, 4, ValidPens);
    RejectByte(penBytes, 10, 9, ValidPens);
    RejectByte(penBytes, 15, 255, ValidPens);
    RejectByte(penBytes, 21, 64, ValidPens);
    RejectInt(penBytes, 11 + PenBytes, -4, ValidPens);
    RejectInt(penBytes, 11 + PenBytes, -5, ValidPens);
    RejectShort(penBytes, 19, -1, ValidPens);
    RejectShort(penBytes, 19, 0, ValidPens);
    RejectNonFinite(penBytes, ValidPens, 22, 26);
    var absent = new PenSnapshot(0, [new(farmA, 0, 0, 0, 91, 0, PenActivity.HayStackShaken, 0f, 0f)]);
    var absentBytes = new byte[absent.Bytes];
    absent.Write(absentBytes, 4, 9);
    Check(PenSnapshot.TryRead(absentBytes, out var hay) && hay.EqualsState(absent), "hay outlives groom");
    RejectByte(absentBytes, 21, 33, ValidPens);
    RejectInt(absentBytes, 22, BitConverter.SingleToInt32Bits(0.5f), ValidPens);
    RejectInt(absentBytes, 26, BitConverter.SingleToInt32Bits(0.5f), ValidPens);

    var changedKeepers = keepers with { Keepers = [.. keepers.Keepers] };
    changedKeepers.Keepers[0] = changedKeepers.Keepers[0] with { Frame = 0, X = 14 };
    Check(keepers.SameEntities(changedKeepers) && !keepers.EqualsState(changedKeepers), "keeper pose may be throttled");
    changedKeepers.Keepers[0] = changedKeepers.Keepers[0] with { Flags = 1 };
    Check(!keepers.SameEntities(changedKeepers)
        && !keepers.SameEntities(keepers with { BucketTools = [99] })
        && !keepers.SameEntities(keepers with { PitchforkTools = [99] }), "keeper pause and tool changes bypass throttle");

    var moving = pens with { Pens = [.. pens.Pens] };
    moving.Pens[0] = moving.Pens[0] with { ProgressByte = 15, FishFeedByte = 10, HayPileByte = 5, GroomX = 2 };
    Check(pens.SameEntities(moving) && !pens.EqualsState(moving), "pen pose may be throttled");
    var pen = pens.Pens[0];
    foreach (var change in new[] { pen with { CyclePacked = 253 }, pen with { CyclePacked = 246 },
        pen with { CyclePacked = 238 }, pen with { GroomNetId = 0, GroomFlags = 32, GroomX = 0, GroomY = 0 },
        pen with { GroomFlags = 31 }, pen with { GroomFlags = 47 } })
    {
        moving.Pens[0] = change;
        Check(!pens.SameEntities(moving), "pen event bypasses throttle");
    }
    Check(!pens.SameEntities(pens with { Flags = 1 }) && !pens.SameEntities(pens with { Flags = 2 }), "pen night and pause changes");
}

static byte[] Encode(Snapshot status)
{
    var bytes = new byte[status.Bytes];
    status.Write(bytes, 1, 1);
    return bytes;
}

static void CheckEnvelope(byte[] bytes, Func<byte[], bool> valid)
{
    Check(bytes.Length <= 192 && valid(bytes), "valid packet envelope");
    for (int i = 0; i < bytes.Length; i++) Check(!valid(bytes[..i]), "accepted truncated packet");
    Check(!valid([.. bytes, 0]), "accepted trailing byte");
    RejectByte(bytes, 0, 2, valid);
    RejectInt(bytes, 1, 0, valid);
    RejectInt(bytes, 5, 0, valid);
}

static void RejectByte(byte[] bytes, int offset, byte value, Func<byte[], bool> valid)
{
    var bad = bytes.ToArray();
    bad[offset] = value;
    Check(!valid(bad), $"accepted invalid byte {value} at {offset}");
}

static void RejectShort(byte[] bytes, int offset, short value, Func<byte[], bool> valid)
{
    var bad = bytes.ToArray();
    BinaryPrimitives.WriteInt16LittleEndian(bad.AsSpan(offset), value);
    Check(!valid(bad), $"accepted invalid int16 {value} at {offset}");
}

static void RejectInt(byte[] bytes, int offset, int value, Func<byte[], bool> valid)
{
    var bad = bytes.ToArray();
    BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(offset), value);
    Check(!valid(bad), $"accepted invalid int32 {value} at {offset}");
}

static void RejectNonFinite(byte[] bytes, Func<byte[], bool> valid, params int[] offsets)
{
    foreach (int offset in offsets)
        foreach (float value in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity })
            RejectInt(bytes, offset, BitConverter.SingleToInt32Bits(value), valid);
}

static void ConcurrentBuy(BuyKind kind)
{
    var pair = new Peers(Ready(kind));
    Check(!pair.Client.TryBeginBuy(kind, Price(kind), 404, out _), "guest offered an unknown farm");
    Check(!pair.Client.TryBeginBuy(kind, 1, farmA, out _), "guest offered wrong price");
    Check(pair.Client.TryBeginBuy(kind, Price(kind), farmA, out uint first), "guest escrow on farm A");
    pair.ClientTick(0.1f);
    pair.DeliverToHost();
    pair.Status = Sell(pair.Status, farmA); // Local P1 wins before the host processes the request.
    pair.HostTick(0.1f);
    Check(pair.ToClient.Select(p => p.Kind).SequenceEqual(new[] { KindBuyResult, KindSnapshot }), "result precedes status");
    pair.DeliverToClient(KindSnapshot);
    Check(!pair.Client.TryConsumeBuyOutcome(out _, out _), "host purchase snapshot settled guest escrow");
    Check(pair.Client.ClientSnapshot?.CanPay(kind, farmB) == true, "farm A sale gated farm B");
    pair.DeliverToClient();
    Check(pair.Outcome(first) == BuyStatus.Rejected && pair.Executions.Count == 0, "duplicate same-farm purchase executed");

    Check(pair.Client.TryBeginBuy(kind, Price(kind), farmB, out uint second), "guest escrow on farm B");
    pair.ClientTick(0.2f);
    pair.DeliverToHost();
    pair.HostTick(0.2f);
    pair.DeliverToClient();
    Check(pair.Outcome(second) == BuyStatus.Approved && pair.Executions.SequenceEqual(new[] { (kind, farmB) }),
        "host did not execute the requested farm B purchase");

    var wrongFarm = new byte[BuyRequestBytes];
    WriteBuyRequest(wrongFarm, Peers.Nonce, second + 1, kind, Price(kind), 404);
    pair.Host.Receive(PlayerOne, pair.HostGeneration, KindBuyRequest, wrongFarm);
    pair.HostTick(0.3f);
    var rejected = pair.ToClient.Single(p => p.Kind == KindBuyResult);
    Check(TryReadBuyResult(rejected.Bytes, out bool approved) && !approved && pair.Executions.Count == 1,
        "host executed unknown farm");
}

static void LostApproval(BuyKind kind, bool rebind)
{
    var pair = new Peers(Ready(kind));
    Check(pair.Client.TryBeginBuy(kind, Price(kind), farmA, out uint id), "start guest buy");
    pair.ClientTick(0.1f);
    pair.DeliverToHost();
    pair.HostTick(0.1f);
    pair.ToClient.RemoveAll(p => p.Kind == KindBuyResult);
    pair.DeliverToClient();
    Check(!pair.Client.TryConsumeBuyOutcome(out _, out _), "status substituted for result");
    if (rebind)
    {
        uint priorRevision = pair.Client.ClientRevision;
        pair.RebindHost(0.2f);
        pair.ClientTick(5f); // Keepalive reopens the host scope with the same guest nonce.
        pair.DeliverToHost();
        pair.HostTick(5f);
        pair.DeliverToClient();
        Check(pair.Client.ClientRevision > priorRevision, "host revision restarted at rebind");
    }
    else
    {
        pair.ClientTick(2.2f);
        pair.DeliverToHost();
        pair.HostTick(2.2f);
        pair.DeliverToClient();
    }
    Check(pair.Outcome(id) == BuyStatus.Approved && pair.Executions.SequenceEqual(new[] { (kind, farmA) }),
        "lost approval repeated execution or failed to settle escrow");
}

static void HostRebindWithLostApproval(BuyKind kind) => LostApproval(kind, rebind: true);

static void TimeoutAndCancellation()
{
    var pair = new Peers(Ready());
    Check(pair.Client.TryBeginBuy(BuyKind.Build, 12, farmA, out uint timedOut), "start timeout test");
    pair.ClientTick(0.5f);
    pair.ToHost.Clear(); // No buy request reaches the host.
    pair.ClientTick(BuyTimeoutSeconds);
    Check(pair.Outcome(timedOut) == BuyStatus.TimedOut && !pair.ToHost.Any(p => p.Kind == KindBuyRequest),
        "expiry retried a purchase or failed to refund");
    Check(pair.Client.TryBeginBuy(BuyKind.Build, 12, farmA, out uint cancelled), "retry after refund");
    pair.Client.CancelBuy();
    Check(pair.Outcome(cancelled) == BuyStatus.Cancelled && !pair.Client.TryConsumeBuyOutcome(out _, out _),
        "cancel was not a one-shot refund");
}

static void StreamBindingAndScope()
{
    var pair = new Peers(Ready());
    var baseline = pair.Streams();
    pair.DeliverToClient();
    uint firstKeeper = pair.Client.ClientKeeperVersion, firstPen = pair.Client.ClientPenVersion;
    Check(firstKeeper != 0 && firstPen != 0, "first stream baseline");

    pair.RebindHost(1);
    Check(!pair.Host.CanSendStreams, "host streamed across binding before handshake");
    pair.ClientTick(5);
    pair.DeliverToHost();
    pair.HostTick(5);
    pair.DeliverToClient();
    pair.Streams();
    pair.DeliverToClient();
    Check(pair.Client.ClientKeeperVersion > firstKeeper && pair.Client.ClientPenVersion > firstPen, "host stream sequence restarted");

    var previousScope = pair.Streams();
    pair.DeliverToClient();
    var delayed = pair.Streams();
    pair.ToClient.Clear();
    Check(pair.Client.TryBeginBuy(BuyKind.Build, 12, farmA, out uint oldIslandBuy), "queue purchase on old land");
    pair.ClientTick(5.1f);
    pair.DeliverToHost();
    pair.Status = pair.Status with { Land = 3 };
    pair.HostTick(5.2f);
    pair.DeliverToClient();
    Check(pair.Outcome(oldIslandBuy) == BuyStatus.Rejected && pair.Executions.Count == 0, "purchase crossed islands");
    pair.AssertClientStreamsCleared();
    foreach (var stale in baseline.Concat(previousScope).Concat(delayed)) pair.ReceiveOnClient(stale);
    pair.AssertClientStreamsCleared();
    var switched = pair.Streams();
    pair.DeliverToClient();
    Check(pair.Client.ClientKeeperVersion > firstKeeper && pair.Client.ClientPenVersion > firstPen, "new island baseline missing");

    pair.Status = pair.Status with { State = 0 };
    pair.HostTick(5.5f);
    pair.DeliverToClient();
    pair.AssertClientStreamsCleared();
    Check(!pair.Host.SendKeepers(Peers.Keepers, pair.SendHost) && !pair.Host.SendPens(Peers.Pens, pair.SendHost), "inactive host streamed");
    foreach (var stale in switched) pair.ReceiveOnClient(stale);
    pair.AssertClientStreamsCleared();
    pair.Status = pair.Status with { State = Flags.Active };
    pair.HostTick(6f);
    pair.DeliverToClient();
    foreach (var stale in switched) pair.ReceiveOnClient(stale);
    pair.AssertClientStreamsCleared();
    pair.Streams();
    pair.DeliverToClient();
    Check(pair.Client.ClientKeeperVersion > firstKeeper && pair.Client.ClientPenVersion > firstPen, "reactivation baseline missing");
    pair.Client.Reset();
    pair.AssertClientStreamsCleared();
    Check(pair.Client.ClientRevision == 0 && pair.Client.ClientSnapshot == null, "reset left status behind");
    pair.ClientTick(6.5f);
    foreach (var stale in switched) pair.ReceiveOnClient(stale);
    pair.AssertClientStreamsCleared();
}

static void LostStreamBaseline(bool supersedingRevision)
{
    var pair = new Peers(Ready(), deliverInitial: false);
    Check(pair.Host.StreamResyncDue && pair.Host.CanSendStreams, "first status must advertise a stream baseline");
    pair.Streams();
    pair.ToClient.RemoveAll(p => p.Kind == KindSnapshot);
    pair.DeliverToClient();
    pair.AssertClientStreamsCleared();
    Check(pair.Client.ClientSnapshot == null, "first status was intended to be lost");

    if (supersedingRevision) pair.Status = pair.Status with { State = Flags.Active | Flags.Night };
    float nextAt = supersedingRevision ? 0.5f : 2f;
    pair.HostTick(nextAt);
    Check(pair.ToClient.Count == 1 && pair.ToClient[0].Kind == KindSnapshot
        && pair.Host.StreamResyncDue && pair.Host.CanSendStreams, "status retry/supersession failed to resync streams");
    pair.Streams();
    pair.DeliverToClient();
    Check(pair.Client.ClientKeeperVersion != 0 && pair.Client.ClientPenVersion != 0, "replayed baseline did not arrive");
    pair.ClientTick(nextAt + 0.05f);
    pair.DeliverToHost();

    pair.Status = pair.Status with { State = pair.Status.State ^ Flags.Night };
    pair.HostTick(nextAt + 0.1f);
    Check(pair.ToClient.Count == 1 && pair.ToClient[0].Kind == KindSnapshot && !pair.Host.StreamResyncDue,
        "post-ACK ordinary status change caused spurious stream resync");
}

static void StatusChanges()
{
    var pair = new Peers(Ready());
    uint revision = pair.Client.ClientRevision;
    var first = pair.Status.Slots[0];
    Snapshot start = pair.Status;
    Snapshot[] changes = [
        start with { Slots = [.. start.Slots, Slot(3300, BuyKind.Build)] },
        start,
        start with { Slots = [first with { Flags = first.Flags | SlotFlags.Built }, start.Slots[1]] },
        start with { Slots = [first with { Flags = 0 }, start.Slots[1]] },
        start with { State = Flags.Active | Flags.Paused },
        start with { State = Flags.Active | Flags.Paused | Flags.Night }
    ];
    for (int i = 0; i < changes.Length; i++)
    {
        pair.Status = changes[i];
        pair.HostTick(i + 1);
        pair.DeliverToClient();
        Check(pair.Client.ClientRevision > revision && pair.Client.ClientSnapshot?.EqualsStatus(changes[i]) == true,
            "status field change did not advance revision");
        revision = pair.Client.ClientRevision;
        pair.ClientTick(i + 1.1f);
        pair.DeliverToHost();
    }
    Check(!pair.Client.TryBeginBuy(BuyKind.Build, 12, farmA, out _), "paused status accepted a purchase");
    pair.HostTick(12);
    Check(pair.ToClient.Count == 0, "identical status spammed a new revision");
}

internal readonly record struct Packet(byte Kind, byte[] Bytes);

internal sealed class Peers
{
    internal const uint Nonce = 100;
    internal readonly Engine Host = new(), Client = new(Nonce);
    internal readonly List<Packet> ToClient = [], ToHost = [];
    internal readonly List<(BuyKind Kind, int Farm)> Executions = [];
    internal static readonly KeeperSnapshot Keepers = new([new(4, 1, 25, 2f, 1f)], [19], [20]);
    internal static readonly PenSnapshot Pens = new(0, [new(-1100, 0, 0, 0, 64, 7, 1, 2f, 1f)]);
    internal Snapshot Status;
    internal int HostGeneration { get; private set; } = 1;
    private const int ClientGeneration = 10;

    internal Peers(Snapshot status, bool deliverInitial = true)
    {
        Status = status;
        HostTick(0);
        ClientTick(0);
        DeliverToHost();
        HostTick(0);
        if (deliverInitial) DeliverToClient();
    }

    internal void HostTick(float now) => Host.HostTick(now, HostGeneration, _ => Status, Execute, SendHost);
    internal void ClientTick(float now) => Client.ClientTick(now, ClientGeneration,
        (kind, bytes) => { ToHost.Add(new(kind, bytes.ToArray())); return true; });
    internal void DeliverToHost()
    {
        foreach (var packet in ToHost) Host.Receive(PlayerOne, HostGeneration, packet.Kind, packet.Bytes);
        ToHost.Clear();
    }

    internal void ReceiveOnClient(Packet packet) => Client.Receive(PlayerOne, ClientGeneration, packet.Kind, packet.Bytes);
    internal void DeliverToClient(byte? kind = null)
    {
        foreach (var packet in ToClient)
            if (kind == null || packet.Kind == kind) ReceiveOnClient(packet);
        ToClient.RemoveAll(packet => kind == null || packet.Kind == kind);
    }

    internal bool SendHost(byte kind, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 192) throw new InvalidOperationException("oversized channel payload");
        ToClient.Add(new(kind, bytes.ToArray()));
        return true;
    }

    internal Packet[] Streams()
    {
        if (!Host.SendKeepers(Keepers, SendHost) || !Host.SendPens(Pens, SendHost))
            throw new InvalidOperationException("host did not send both streams");
        Host.MarkStreamsResynced();
        return ToClient.Where(p => p.Kind is KindKeeperState or KindPenState).ToArray();
    }

    internal void RebindHost(float now)
    {
        Host.OnBindingInvalidated(PlayerOne, HostGeneration);
        HostGeneration++;
        HostTick(now);
    }

    internal BuyStatus Outcome(uint id)
        => Client.TryConsumeBuyOutcome(out var status, out uint request) && id == request
            ? status : throw new InvalidOperationException("missing/mismatched buy receipt");

    internal void AssertClientStreamsCleared()
    {
        if (Client.ClientKeeperVersion != 0 || Client.ClientPenVersion != 0
            || !Client.ClientKeepers.EqualsState(KeeperSnapshot.Empty) || !Client.ClientPens.EqualsState(PenSnapshot.Empty))
            throw new InvalidOperationException("out-of-scope stream reached the client");
    }

    private bool Execute(BuyKind kind, byte price, int key)
    {
        if (price != (kind == BuyKind.Build ? 12 : 4) || !Status.CanPay(kind, key))
            throw new InvalidOperationException("host executed an ineligible purchase");
        Executions.Add((kind, key));
        Status = Status with { Slots = Status.Slots.Select(slot => slot.FarmKey != key
            ? slot : slot with { Flags = (slot.Flags | SlotFlags.Built) & ~SlotFlags.CanPay }).ToArray() };
        return true;
    }
}
