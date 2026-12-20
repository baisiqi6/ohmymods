using System.Buffers.Binary;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.CoinCourierSync;

int checks = 0;
void Verify(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    checks++;
}

var actor = new Motion(MotionFlags.Visible | MotionFlags.FacingRight, 2, -10.25f, 3.5f, 0.12f);
var available = new Snapshot(Flags.Active | Flags.ShopActive | Flags.ShopCanPay | Flags.ActorPresent
    | Flags.ActorVisible | Flags.FacingRight | Flags.BankConnected, CoinCourierAvailability.Ready,
    CoinCourierReason.None, 8, 255, 40, -3.5f, 1.25f, 0.5f, actor);
var owned = available with { State = (available.State & ~(Flags.ShopActive | Flags.ShopCanPay)) | Flags.Owned };

byte[] Packet(int size, uint nonce, uint id = 0)
{
    var bytes = new byte[size];
    bytes[0] = ProtocolVersion;
    BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1), nonce);
    if (size >= 9) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(5), id);
    return bytes;
}
byte[] SnapshotPacket(Snapshot state, uint nonce, uint revision)
{
    var bytes = new byte[SnapshotBytes];
    state.Write(bytes, nonce, revision);
    return bytes;
}
byte[] BuyPacket(uint nonce, uint request, byte price)
{
    var bytes = Packet(10, nonce, request);
    bytes[9] = price;
    return bytes;
}

Console.WriteLine("[sync] snapshot, motion and FX wire layouts and validation");
var snapshot = SnapshotPacket(available, 100, 1);
Verify(snapshot.Length == 42 && Snapshot.TryRead(snapshot, out var decoded) && decoded == available,
    "42-byte snapshot round trip keeps prices, purse, signed positions, flags and actor phase");
foreach (var (offset, value) in new (int, byte)[] { (0, 2), (10, 8), (11, 255), (12, 255),
    (13, 0), (13, 21), (15, 0), (15, 41), (16, 8), (17, 1) })
{
    var malformed = (byte[])snapshot.Clone();
    malformed[offset] = value;
    Verify(!Snapshot.TryRead(malformed, out _), "reject invalid snapshot byte at " + offset);
}
foreach (int offset in new[] { 18, 22, 26, 30, 34, 38 })
{
    var malformed = (byte[])snapshot.Clone();
    BinaryPrimitives.WriteInt32LittleEndian(malformed.AsSpan(offset), BitConverter.SingleToInt32Bits(float.NaN));
    Verify(!Snapshot.TryRead(malformed, out _), "reject non-finite active coordinates/phase at " + offset);
}
Verify(!Snapshot.TryRead(snapshot.AsSpan(0, 41), out _), "reject snapshot truncation");
Verify(!Snapshot.TryRead(SnapshotPacket(available with { Actor = actor with { Phase = -1 } }, 100, 1), out _),
    "reject negative snapshot phase");

var pair = new Link(available);
pair.Step(10);
Verify(pair.Client.ClientSnapshot == available, "request receives host baseline");
pair.Step(10.1f);
int snapshots = pair.Sent.Count(packet => packet.Kind == KindSnapshot);
var moved = actor with { X = -9.75f, Phase = 0.25f };
Verify(pair.Host.SendMotion(moved, pair.ToClient), "host sends motion");
var movement = pair.Sent.Last();
Verify(movement.Data.Length == 23 && Motion.TryRead(movement.Data, out var parsedMotion) && parsedMotion == moved,
    "motion frame is 23 bytes and round trips");
uint motionVersion = pair.Client.ClientMotionVersion;
pair.Client.Receive(PlayerOne, 1, KindActorMotion, movement.Data);
var stale = Packet(23, 100, uint.MaxValue);
actor.Write(stale);
pair.Client.Receive(PlayerOne, 1, KindActorMotion, stale);
Verify(pair.Client.ClientMotion == moved && pair.Client.ClientMotionVersion == motionVersion,
    "duplicate and older sequence cannot rewind motion");
foreach (Motion invalid in new[] { actor with { Flags = (MotionFlags)8 }, actor with { Pose = 8 },
    actor with { X = float.PositiveInfinity }, actor with { Y = float.NaN }, actor with { Phase = -1f } })
{
    var bytes = Packet(23, 100, 2);
    invalid.Write(bytes);
    pair.Client.Receive(PlayerOne, 1, KindActorMotion, bytes);
    Verify(pair.Client.ClientMotionVersion == motionVersion, "reject malformed motion without advancing sequence");
}
pair.State = available with { Actor = moved };
int acks = pair.Sent.Count(packet => packet.Kind == KindAck);
pair.Step(12.2f);
Verify(pair.Sent.Count(packet => packet.Kind == KindSnapshot) == snapshots
    && pair.Sent.Count(packet => packet.Kind == KindAck) == acks, "motion alone triggers neither snapshots nor ACKs");

foreach (var (fx, length) in new[] { (new FxEvent(FxKind.CoinFlight, -1, 2, 3, 4), 26),
    (new FxEvent(FxKind.TeleportFx, 5, 6, IsArrival: true), 19),
    (new FxEvent(FxKind.TeleportFx, -5, 4), 19), (new FxEvent(FxKind.CancelTeleportFx), 10) })
{
    pair.Host.SendFx(fx, pair.ToClient);
    var frame = pair.Sent.Last();
    Verify(frame.Kind == KindFxEvent && frame.Data.Length == length && FxEvent.TryRead(frame.Data, out var decodedFx)
        && decodedFx == fx, "FX layout round trips " + fx.Kind);
    pair.Client.Receive(PlayerOne, 1, KindFxEvent, frame.Data);
    Verify(pair.Client.TryDequeueFx(out var queued) && queued == fx && !pair.Client.TryDequeueFx(out _),
        "FX is consumed exactly once " + fx.Kind);
}
var badDirection = Packet(19, 100, 5);
badDirection[9] = (byte)FxKind.TeleportFx;
badDirection[10] = 2;
pair.Client.Receive(PlayerOne, 1, KindFxEvent, badDirection);
pair.Host.SendFx(new(FxKind.CoinFlight, float.NaN), pair.ToClient);
Verify(!pair.Client.TryDequeueFx(out _), "invalid direction and non-finite FX are rejected");
for (int i = 0; i < 35; i++) pair.Host.SendFx(new(FxKind.CoinFlight, i), pair.ToClient);
for (int i = 3; i < 35; i++)
    Verify(pair.Client.TryDequeueFx(out var fx) && fx.X == i, "ring retains the latest 32 events in order");
Verify(!pair.Client.TryDequeueFx(out _), "ring drains without extra events");

Console.WriteLine("[sync] host arbitration and stale prices");
pair = new Link(available);
pair.Step(10);
Verify(!pair.Client.TryBeginBuy(7, out _), "client rejects a price outside its snapshot");
Verify(pair.Client.TryBeginBuy(8, out uint requestId), "client arms expected price");
pair.State = available with { RecruitPrice = 9 };
pair.Step(10.1f);
Verify(pair.Executions == 0 && pair.Client.TryConsumeBuyOutcome(out var status, out var resultId)
    && status == BuyStatus.Rejected && resultId == requestId, "price changed before host arbitration: no mutation");
Verify(pair.Client.TryBeginBuy(9, out requestId), "new snapshot exposes updated offer");

Console.WriteLine("[sync] host buys before the guest request arrives");
pair = new Link(available) { DropBuy = true };
pair.Step(10);
Verify(pair.Client.TryBeginBuy(8, out requestId), "guest starts before host ownership changes");
pair.Client.ClientTick(11, 1, pair.ToHost);
var delayedBuy = pair.Sent.Last(frame => frame.Kind == KindBuyRequest).Data;
pair.State = owned;
pair.Step(11);
Verify(pair.Client.ClientSnapshot == owned, "host ownership and shop closure arrive before the guest request");
Verify(!pair.Client.TryConsumeBuyOutcome(out _, out _), "host ownership leaves the guest buy pending");
pair.Host.Receive(PlayerOne, 1, KindBuyRequest, delayedBuy);
pair.Step(11.1f);
Verify(pair.Executions == 0 && pair.Client.TryConsumeBuyOutcome(out status, out resultId)
    && status == BuyStatus.Rejected && resultId == requestId, "already-owned campaign rejects the matching buy without executing it");

Console.WriteLine("[sync] lost approval is recovered by an idempotent retry");
pair = new Link(available) { OnApproved = () => owned, DropResult = true };
pair.Step(10);
Verify(pair.Client.TryBeginBuy(8, out requestId), "guest starts a buy whose first approval will be dropped");
pair.Step(11);
var droppedApproval = pair.Sent.Single(frame => frame.Kind == KindBuyResult).Data;
Verify(pair.Executions == 1 && droppedApproval[9] == 1 && pair.Client.ClientSnapshot == owned,
    "the host approves once and the updated snapshot reaches the guest");
Verify(!pair.Client.TryConsumeBuyOutcome(out _, out _), "the guest keeps waiting after the approval is lost");
pair.DropResult = false;
pair.Step(11 + RetrySeconds);
var buyRequests = pair.Sent.Where(frame => frame.Kind == KindBuyRequest).ToArray();
Verify(buyRequests.Length == 2 && buyRequests[1].Data.SequenceEqual(BuyPacket(100, requestId, 8)),
    "the guest automatically retries the same purchase request");
var buyResults = pair.Sent.Where(frame => frame.Kind == KindBuyResult).ToArray();
Verify(pair.Executions == 1 && buyResults.Length == 2 && buyResults[1].Data.SequenceEqual(droppedApproval),
    "the host replays the cached approval without executing a second purchase");
Verify(pair.Client.TryConsumeBuyOutcome(out status, out resultId) && status == BuyStatus.Approved && resultId == requestId,
    "the replayed approval settles the matching guest buy");

Console.WriteLine("[sync] rollback, timeout, nonce and binding invalidation");
pair = new Link(available);
pair.Step(100);
Verify(pair.Client.TryBeginBuy(8, out requestId), "arm timed request");
pair.DropBuy = true;
pair.Step(102);
int sends = pair.Sent.Count(frame => frame.Kind == KindBuyRequest);
pair.Step(5);
Verify(pair.Sent.Count(frame => frame.Kind == KindBuyRequest) == sends,
    "clock rollback preserves the remaining retry delay");
pair.Step(10.9f);
Verify(!pair.Client.TryConsumeBuyOutcome(out _, out _), "rollback preserves six seconds remaining");
pair.Step(11);
Verify(pair.Client.TryConsumeBuyOutcome(out status, out resultId) && status == BuyStatus.TimedOut && resultId == requestId,
    "time out once after eight seconds total");
Verify(pair.Executions == 0, "unsent request leaves host unchanged");

pair.DropBuy = false;
Verify(pair.Client.TryBeginBuy(8, out requestId), "arm buy before binding loss");
pair.Host.SendFx(new(FxKind.CancelTeleportFx), pair.ToClient);
pair.Client.OnBindingInvalidated(PlayerOne, 2);
Verify(pair.Client.ClientSnapshot != null, "another binding cannot invalidate this session");
pair.Client.OnBindingInvalidated(PlayerOne, 1);
Verify(pair.Client.ClientSnapshot == null && !pair.Client.TryDequeueFx(out _) && pair.Client.ClientMotionVersion == 0,
    "binding invalidation drops snapshot, motion and FX");
pair.Client.Reset();
Verify(pair.Client.TryConsumeBuyOutcome(out status, out resultId) && status == BuyStatus.Cancelled && resultId == requestId
    && !pair.Client.TryConsumeBuyOutcome(out _, out _), "reset preserves exactly one cancellation for the held coins");
pair.Step(12);
Verify(pair.Client.ClientSnapshot == available, "a new nonce rebinds and gets a baseline");
pair.Host.Receive(PlayerOne, 1, KindRequest, Packet(5, 100));
pair.Host.Receive(PlayerOne, 1, KindBuyRequest, BuyPacket(100, 77, 8));
pair.Host.Receive(0, 1, KindBuyRequest, BuyPacket(101, 77, 8));
pair.Host.Receive(PlayerOne, 2, KindBuyRequest, BuyPacket(101, 77, 8));
pair.Host.Receive(PlayerOne, 1, KindBuyRequest, BuyPacket(101, 77, 21));
pair.Step(12.2f);
Verify(pair.Executions == 0, "A→B→A, foreign payer/generation and invalid prices cannot reach arbitration");
Verify(pair.Client.TryBeginBuy(8, out requestId), "current nonce can still request purchase");
pair.Client.CancelBuy();
Verify(pair.Client.TryConsumeBuyOutcome(out status, out resultId) && status == BuyStatus.Cancelled && resultId == requestId,
    "explicit cancellation returns the matching request ID");

Console.WriteLine("[sync] same-nonce keepalive recovers when only the host binding generation changes");
pair = new Link(available);
pair.Step(10);
var initialRequest = pair.Sent.Single(frame => frame.Kind == KindRequest).Data;
var beforeRebind = available with { RecruitPrice = 9 };
pair.State = beforeRebind;
pair.Step(10.1f);
pair.Step(12);
Verify(pair.Client.ClientSnapshot == beforeRebind
    && pair.Sent.Any(frame => frame.Kind == KindAck && frame.Data.SequenceEqual(Packet(9, 100, 2))),
    "guest retains an acknowledged baseline at revision 2");
Verify(pair.Host.SendMotion(moved, pair.ToClient) && pair.Client.ClientMotion == moved,
    "guest has received motion on the old host binding");
var rebindFx = new FxEvent(FxKind.CancelTeleportFx);
pair.Host.SendFx(rebindFx, pair.ToClient);
Verify(pair.Client.TryDequeueFx(out var previousFx) && previousFx == rebindFx,
    "guest has received FX on the old host binding");

pair.HostGeneration = 2;
pair.State = owned;
int beforeKeepalive = pair.Sent.Count;
float keepaliveAt = 12 + KeepaliveSeconds;
pair.Step(keepaliveAt - 0.25f);
Verify(pair.Sent.Count == beforeKeepalive && pair.Client.ClientSnapshot == beforeRebind,
    "host rebind waits for a request while the guest retains its baseline");
pair.Step(keepaliveAt);
var recoveryFrames = pair.Sent.Skip(beforeKeepalive).ToArray();
Verify(recoveryFrames.Length == 2 && recoveryFrames[0].Kind == KindRequest
    && recoveryFrames[0].Data.SequenceEqual(initialRequest) && recoveryFrames[1].Kind == KindSnapshot,
    "the guest keepalive uses its original nonce and the new host binding sends a snapshot");
Verify(pair.Client.ClientSnapshot == owned, "the guest accepts the updated snapshot after host-only rebind");
pair.Step(keepaliveAt + 0.1f);
Verify(pair.Sent.Last().Kind == KindAck
    && recoveryFrames[1].Data.AsSpan(0, 9).SequenceEqual(pair.Sent.Last().Data),
    "the guest acknowledges the recovered revision");
Verify(pair.Host.SendMotion(moved, pair.ToClient) && pair.Client.ClientMotion == moved,
    "the guest accepts motion from the new host binding");
pair.Host.SendFx(rebindFx, pair.ToClient);
Verify(pair.Client.TryDequeueFx(out var recoveredFx) && recoveredFx == rebindFx,
    "the guest accepts FX from the new host binding");

Console.WriteLine($"ALL PASS — {checks} checks");

sealed class Link(Snapshot initial)
{
    internal readonly Engine Host = new();
    internal readonly Engine Client = new(100);
    internal readonly List<(byte Kind, byte[] Data)> Sent = new();
    internal Snapshot State = initial;
    internal Func<Snapshot> OnApproved;
    internal int Executions;
    internal int HostGeneration = 1;
    internal bool DropBuy, DropResult;

    internal void Step(float now)
    {
        Host.HostTick(now, HostGeneration, _ => State, Approve, ToClient);
        Client.ClientTick(now, 1, ToHost);
        Host.HostTick(now, HostGeneration, _ => State, Approve, ToClient);
    }

    private bool Approve(byte price)
    {
        Executions++;
        if (OnApproved == null) return false;
        State = OnApproved();
        return true;
    }

    internal bool ToClient(byte kind, ReadOnlySpan<byte> bytes)
    {
        Sent.Add((kind, bytes.ToArray()));
        if (!(DropResult && kind == KindBuyResult)) Client.Receive(PlayerOne, 1, kind, bytes);
        return true;
    }

    internal bool ToHost(byte kind, ReadOnlySpan<byte> bytes)
    {
        Sent.Add((kind, bytes.ToArray()));
        if (!(DropBuy && kind == KindBuyRequest)) Host.Receive(PlayerOne, HostGeneration, kind, bytes);
        return true;
    }
}
