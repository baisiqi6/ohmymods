using System.Buffers.Binary;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.MusketeerSync;

int checks = 0;
void Check(bool condition, string description)
{
    if (!condition) throw new Exception(description);
    checks++;
}

var empty = Snap();
var small = Snap(2, 3);
var large = Snap(200, 50);
var link = new Link(empty);
var page = link.InitialPages().Single();
Check(page.Bytes.Length == SnapshotBytes && page.Bytes[33] == 1, "empty snapshot has one header-only page");
link.ToClient(page);
Check(link.Client.HasSnapshot && link.Client.ClientSnapshot.Matches(empty), "empty snapshot commits");
link.Snapshot = small;
page = link.HostTick(1).Single();
Check(page.Bytes.Length == 46, "single-page wire size");
link.ToClient(page);
Check(link.Client.ClientSnapshot.Matches(small), "single-page snapshot round trip");
Check(link.Client.IsClientUnit(0) && link.Client.IsClientGun(600) && link.Client.IsClientRackGun(600)
    && !link.Client.IsClientRackGun(-1), "committed indexes include zero and omit missing rack IDs");

link.Snapshot = large;
var pages = link.HostTick(2);
Check(pages.Length == 4 && pages.Take(3).All(p => p.Bytes.Length == 192), "250 entries split across four bounded pages");
link.ToClient(pages[3]);
link.ToClient(pages[1]);
Check(link.Client.ClientSnapshot.Matches(small), "partial and out-of-order pages preserve the committed snapshot");
link.ToClient(pages[0]);
link.ToClient(pages[2]);
Check(link.Client.ClientSnapshot.Matches(large), "out-of-order pages commit atomically");

link = new Link(large);
pages = link.InitialPages();
Check(link.HostTick(0.1f).Length == 0, "sent pages wait for retry");
link.ToClient(pages[0]);
link.ToClient(pages[2]);
foreach (var ack in link.ClientTick(0.1f)) link.ToHost(ack);
Check(link.HostTick(1.99f).Length == 0, "no early snapshot resend");
var resent = link.HostTick(2f);
Check(resent.Select(p => p.Bytes[32]).SequenceEqual(new byte[] { 1, 3 }), "retry sends only unacknowledged pages");
foreach (var packet in resent) link.ToClient(packet);
foreach (var ack in link.ClientTick(2f)) link.ToHost(ack);
Check(link.HostTick(4f).Length == 0, "all four page ACKs stop retries");

link = new Link(large);
pages = link.InitialPages();
link.ToClient(pages[0]);
link.Snapshot = Snap(80, 8);
var newer = link.HostTick(1);
link.ToClient(newer[1]);
foreach (var packet in pages.Skip(1)) link.ToClient(packet);
Check(!link.Client.HasSnapshot, "older revision cannot complete after newer partial assembly");
var bad = Change(newer[0], bytes => bytes[10] ^= 1);
link.ToClient(bad);
Check(!link.Client.HasSnapshot && link.ClientTick(1).All(p => p.Kind != KindAck || p.Bytes[9] != 0),
    "inconsistent same-revision header is dropped without ACK");
var wrongTotals = Change(newer[0], bytes => { bytes[34]--; bytes[35]++; });
link.ToClient(wrongTotals);
Check(!link.Client.HasSnapshot, "mismatched accumulated totals cannot commit");
link.ToClient(newer[0]);
Check(link.Client.ClientSnapshot.Matches(link.Snapshot), "valid replacement page commits newer revision");

link = new Link(Snap(4096, 896));
var boundary = new List<Packet>(link.InitialPages());
for (int tick = 1; tick < 16; tick++)
{
    var batch = link.HostTick(tick / 30f);
    Check(batch.Length == 4, "four-page budget on the 64-page boundary");
    boundary.AddRange(batch);
}
Check(boundary.Count == 64 && boundary.Last().Bytes[32] == 63, "all 64 page indexes emitted");
foreach (var packet in boundary.AsEnumerable().Reverse()) link.ToClient(packet);
Check(link.Client.ClientSnapshot.Matches(link.Snapshot), "bit 63 participates in the atomic commit");
for (int tick = 1; tick <= 16; tick++)
    foreach (var ack in link.ClientTick(tick / 20f)) link.ToHost(ack);
Check(link.HostTick(4).Length == 0, "all 64 ACK bits stop retry");

link = new Link(small);
page = link.InitialPages().Single();
var malformed = new[]
{
    Change(page, b => b[0]++),
    Change(page, b => b[9] |= 128),
    Change(page, b => Float(b, 10, float.NaN)),
    Change(page, b => Float(b, 14, float.PositiveInfinity)),
    Change(page, b => Float(b, 18, float.NegativeInfinity)),
    Change(page, b => b[33] = 0),
    Change(page, b => b[33] = 65),
    Change(page, b => b[32] = b[33]),
    Change(page, b => b[34] = 79),
    Change(page, b => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(SnapshotBytes), -1)),
    Change(page, b => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(28), 4990)),
    page with { Bytes = page.Bytes[..^1] },
    page with { Bytes = page.Bytes.Append((byte)0).ToArray() },
};
foreach (var packet in malformed)
{
    link.ToClient(packet);
    Check(!link.Client.HasSnapshot, "malformed snapshot rejected");
}
Check(link.ClientTick(0.1f).Length == 0, "malformed pages never acknowledged");
link.ToClient(page);
Check(link.Client.ClientSnapshot.Matches(small), "valid page accepted after malformed traffic");

link = new Link(small);
page = link.InitialPages().Single();
link.ToClient(page);
Check(link.Client.TryBeginBuy(4, out uint approved), "sale enters escrow once");
Check(!link.Client.TryBeginBuy(4, out _), "parallel client orders blocked");
var order = link.ClientTick(1).Single(p => p.Kind == KindBuyRequest);
Check(order.Bytes.Length == 10 && order.Bytes[9] == 4, "buy request carries four-coin price");
link.ToHost(order);
link.ToHost(order);
var result = link.HostTick(1, KindBuyResult);
Check(link.Buys == 1 && result.All(p => p.Kind != KindBuyResult), "host executes once even if result send fails");
Check(link.HostTick(1.49f).All(p => p.Kind != KindBuyResult), "buy reply backoff");
var reply = link.HostTick(1.5f).Single(p => p.Kind == KindBuyResult);
Check(reply.Bytes[9] == 1, "approved buy result");
link.ToClient(Change(reply, b => b[9] = 2));
Check(!link.Client.TryConsumeBuyOutcome(out _, out _), "invalid approval byte rejected");
link.ToClient(reply);
Check(link.Client.TryConsumeBuyOutcome(out var status, out var id) && status == BuyStatus.Approved && id == approved,
    "approved receipt settles the matching escrow");
link.ToClient(reply);
Check(!link.Client.TryConsumeBuyOutcome(out _, out _), "duplicate result cannot settle twice");
link.ToHost(order);
Check(link.HostTick(2).Single(p => p.Kind == KindBuyResult).Bytes.SequenceEqual(reply.Bytes) && link.Buys == 1,
    "duplicate order gets the cached reply");
link.Host.OnBindingInvalidated(PlayerOne, 1);
link.HostTick(2, generation: 2);
link.ToHost(link.Request, generation: 2);
link.ToHost(order, generation: 2);
Check(link.HostTick(2, generation: 2).Any(p => p.Kind == KindBuyResult) && link.Buys == 1,
    "host-side rebinding preserves the same nonce receipt");

var requestA = link.Request;
var orderA = order;
Check(approved == 1 && link.Buys == 1, "nonce A completes buy request 1 once");
var requestB = link.ClientTick(3, generation: 2).Single(p => p.Kind == KindRequest);
link.ToHost(requestB, generation: 2);
var pageB = link.HostTick(3, generation: 2).Single(p => p.Kind == KindSnapshot);
link.ToClient(pageB, generation: 2);
Check(link.Client.HasSnapshot, "newer nonce B is accepted by the same host binding");
link.ToHost(requestA, generation: 2);
link.ToHost(orderA, generation: 2);
Check(link.HostTick(3, generation: 2).All(p => p.Kind != KindBuyResult) && link.Buys == 1,
    "replaying nonce A and buy request 1 cannot execute the purchase again");

Check(link.Client.TryBeginBuy(4, out _), "nonce B can start a purchase after the replay");
var orderB = link.ClientTick(4, generation: 2).Single(p => p.Kind == KindBuyRequest);
link.ToHost(orderB, generation: 2);
var replyB = link.HostTick(4, generation: 2).Single(p => p.Kind == KindBuyResult);
Check(replyB.Bytes[9] == 1 && link.Buys == 2, "nonce B completes its purchase once");
link.ToHost(requestA, generation: 2);
link.ToHost(orderA, generation: 2);
link.ToHost(orderB, generation: 2);
Check(link.HostTick(5, generation: 2).Single(p => p.Kind == KindBuyResult).Bytes.SequenceEqual(replyB.Bytes)
    && link.Buys == 2, "retired nonce replay preserves the current nonce B receipt");

link.Host.Reset();
link.HostTick(6, generation: 3);
link.ToHost(requestA, generation: 3);
link.ToHost(orderA, generation: 3);
Check(link.HostTick(6, generation: 3).Single(p => p.Kind == KindBuyResult).Bytes[9] == 1
    && link.Buys == 3, "disconnect reset allows a fresh session with a lower non-zero nonce");

link = new Link(small);
link.ToClient(link.InitialPages().Single());
Check(link.Client.TryBeginBuy(8, out uint rejected), "price is carried through for host arbitration");
var wrongPrice = link.ClientTick(1).Single(p => p.Kind == KindBuyRequest);
link.ToHost(wrongPrice);
reply = link.HostTick(1).Single(p => p.Kind == KindBuyResult);
Check(link.Buys == 0 && reply.Bytes[9] == 0, "host rejects mismatched price without shipment");
link.ToClient(reply);
Check(link.Client.TryConsumeBuyOutcome(out status, out id) && status == BuyStatus.Rejected && id == rejected, "guest rejection");
Check(link.Client.TryBeginBuy(4, out uint timeout), "new order after rejection");
link.ClientTick(10);
Check(link.ClientTick(17.99f).Any(p => p.Kind == KindBuyRequest), "retry before timeout");
Check(!link.Client.TryConsumeBuyOutcome(out _, out _), "no early timeout");
Check(link.ClientTick(18).All(p => p.Kind != KindBuyRequest), "timeout stops further buy requests");
Check(link.Client.TryConsumeBuyOutcome(out status, out id) && status == BuyStatus.TimedOut && id == timeout, "eight-second buy timeout");
Check(link.Client.TryBeginBuy(4, out uint cancelled), "order may start after timeout");
link.Client.CancelBuy();
Check(link.Client.TryConsumeBuyOutcome(out status, out id) && status == BuyStatus.Cancelled && id == cancelled, "explicit cancel");
Check(link.Client.TryBeginBuy(4, out cancelled), "order may start after cancel");
link.Client.OnBindingInvalidated(PlayerOne, 2);
Check(!link.Client.TryConsumeBuyOutcome(out _, out _), "unrelated generation does not cancel");
link.Client.OnBindingInvalidated(PlayerOne, 1);
Check(!link.Client.HasSnapshot && link.Client.TryConsumeBuyOutcome(out status, out id)
    && status == BuyStatus.Cancelled && id == cancelled, "disconnect invalidates snapshot and refunds");
link.ClientTick(19, generation: 2);
link.ToClient(reply, generation: 2);
Check(!link.Client.TryConsumeBuyOutcome(out _, out _), "old nonce cannot settle a new binding");

link = new Link(small);
link.InitialPages(now: 100, fail: KindSnapshot);
Check(link.HostTick(100.49f).Length == 0, "failed snapshot send backs off by half a second");
page = link.HostTick(100.5f).Single();
Check(link.HostTick(100.6f).Length == 0, "snapshot send advances retry clock");
Check(link.HostTick(0).Length == 1, "rewind releases snapshot retry");
link.Snapshot = large;
link.HostTick(100, KindSnapshot);
Check(link.HostTick(0).Length == 4, "rewind releases snapshot backoff");
link.ToClient(page);
Check(link.ClientTick(100, KindAck).All(p => p.Kind != KindAck), "ACK failure");
Check(link.ClientTick(100.49f).All(p => p.Kind != KindAck), "ACK backoff");
Check(link.ClientTick(0).Any(p => p.Kind == KindAck), "rewind releases ACK backoff");
Check(link.ClientTick(4.99f).All(p => p.Kind != KindRequest), "five-second keepalive interval");
Check(link.ClientTick(5).Any(p => p.Kind == KindRequest), "keepalive at deadline");
Check(link.ClientTick(1).Any(p => p.Kind == KindRequest), "rewind releases keepalive clock");

link = new Link(small);
Check(link.ClientTick(100, KindRequest).Length == 0, "request failure");
Check(link.ClientTick(100.49f).Length == 0, "request backoff");
Check(link.ClientTick(0).Single().Kind == KindRequest, "rewind releases request backoff");
Check(link.ClientTick(1.99f).Length == 0 && link.ClientTick(2).Single().Kind == KindRequest, "initial request retry");

link = new Link(small);
link.ToClient(link.InitialPages().Single());
Check(link.Client.TryBeginBuy(4, out _), "start buy for rewind");
Check(link.ClientTick(100, KindBuyRequest).All(p => p.Kind != KindBuyRequest), "buy send failure");
Check(link.ClientTick(100.49f).All(p => p.Kind != KindBuyRequest), "buy send failure backoff");
order = link.ClientTick(0).Single(p => p.Kind == KindBuyRequest);
link.ToHost(order);
link.HostTick(100, KindBuyResult);
Check(link.HostTick(0).Any(p => p.Kind == KindBuyResult), "rewind releases buy result backoff");
link.ClientTick(7.99f);
Check(!link.Client.TryConsumeBuyOutcome(out _, out _), "buy timeout restarts from rewound clock");
link.ClientTick(8);
Check(link.Client.TryConsumeBuyOutcome(out status, out _) && status == BuyStatus.TimedOut, "rewound buy expires at eight seconds");

link = new Link(small);
link.ToClient(link.InitialPages().Single());
var shot = new ShotEvent(0, 1.5f, 2.5f, -1f, -0.8f, 0.6f, 10f, 0.9f);
var shotPacket = link.SendShot(shot);
Check(shotPacket.Bytes.Length == 39 && shotPacket.Kind == KindShotEvent, "shot event wire size");
foreach (var packet in new[]
{
    Change(shotPacket, b => Float(b, 11, float.NaN)),
    Change(shotPacket, b => Float(b, 19, float.PositiveInfinity)),
    Change(shotPacket, b => Float(b, 27, float.NegativeInfinity)),
    Change(shotPacket, b => Float(b, 31, -1f)),
    Change(shotPacket, b => Float(b, 31, 0f)),
    Change(shotPacket, b => Float(b, 31, 100.01f)),
    Change(shotPacket, b => Float(b, 35, -0.01f)),
    Change(shotPacket, b => Float(b, 35, 60.01f)),
    Change(shotPacket, b => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(9), -1)),
    Change(shotPacket, b => b[1]++),
})
{
    link.ToClient(packet);
    Check(!link.Client.TryDequeueShotEvent(out _), "invalid shot event discarded");
}
link.ToClient(shotPacket, generation: 2);
Check(!link.Client.TryDequeueShotEvent(out _), "foreign generation shot discarded");
link.ToClient(shotPacket);
Check(link.Client.TryDequeueShotEvent(out var actual)
    && (actual.ShooterNetId, actual.X, actual.Y, actual.Facing, actual.DirX, actual.DirY, actual.Range, actual.Delay)
        == (shot.ShooterNetId, shot.X, shot.Y, shot.Facing, shot.DirX, shot.DirY, shot.Range, shot.Delay),
    "shot round trip including NetID zero");
link.ToClient(shotPacket);
Check(!link.Client.TryDequeueShotEvent(out _), "duplicate sequence discarded");
for (short i = 0; i < 40; i++) link.ToClient(link.SendShot(new ShotEvent(i, 0, 1, 1, 1, 0, 100, 60)));
for (short i = 40 - ShotCapacity; i < 40; i++)
    Check(link.Client.TryDequeueShotEvent(out actual) && actual.ShooterNetId == i, "shot buffer drops oldest in FIFO order");
Check(!link.Client.TryDequeueShotEvent(out _), "shot queue capacity is 32");
link.ToClient(link.SendShot(shot));
link.Client.Reset();
Check(!link.Client.TryDequeueShotEvent(out _) && !link.Client.HasSnapshot, "session reset clears buffered visuals and snapshot");
link.ClientTick(2);
link.ToClient(shotPacket);
Check(!link.Client.TryDequeueShotEvent(out _), "old nonce shot discarded after reset");

var samurai = new Snapshot(small.Shop, small.Units, small.Guns, new short[] { 0 });
link = new Link(samurai);
var initial = link.InitialPages();
var extension = initial.Single(packet => packet.Kind == KindSamuraiSnapshot);
Check(extension.Kind == 7 && extension.Bytes.Length == 12 && extension.Bytes[9] == 1,
    "samurai extension uses kind 7 and bounded one-page encoding");
link.ToClient(extension);
Check(!link.Client.IsClientSamuraiUnit(0), "extension waits for its regular snapshot");
link.ToClient(initial.Single(packet => packet.Kind == KindSnapshot));
Check(link.Client.IsClientSamuraiUnit(0) && !link.Client.IsClientSamuraiUnit(1), "samurai index follows base revision");
foreach (var ack in link.ClientTick(0.1f)) link.ToHost(ack);
Check(link.HostTick(5f).Any(packet => packet.Kind == KindSamuraiSnapshot),
    "independent keepalive recovers a lost extension after base ACK");

link.Snapshot = new Snapshot(small.Shop, small.Units, small.Guns, new short[] { 0, 1 });
var update = link.HostTick(6f);
var newExtension = update.Single(packet => packet.Kind == KindSamuraiSnapshot);
link.ToClient(update.Single(packet => packet.Kind == KindSnapshot));
foreach (var malformedExtension in new[]
{
    Change(newExtension, bytes => bytes[0]++),
    Change(newExtension, bytes => bytes[1]++),
    Change(newExtension, bytes => bytes[9] = 91),
    Change(newExtension, bytes => bytes[9] = 1),
    Change(newExtension, bytes => { bytes[10] = 255; bytes[11] = 255; }),
    Change(newExtension, bytes => bytes[12] = bytes[10])
})
    link.ToClient(malformedExtension);
Check(!link.Client.IsClientSamuraiUnit(0) && !link.Client.IsClientSamuraiUnit(1),
    "wrong version, nonce, packet length, negative or duplicate IDs leave extension uncommitted");
link.ToClient(newExtension, generation: 2);
Check(!link.Client.IsClientSamuraiUnit(1), "wrong generation cannot commit extension");
link.ToClient(newExtension);
link.ToClient(extension);
Check(link.Client.IsClientSamuraiUnit(0) && link.Client.IsClientSamuraiUnit(1),
    "new revision replaces the index and rejects stale replays");

var birdshot = link.SendShot(new ShotEvent(1, 1f, 2f, 1f, 1f, 0f, 6f, 2.8f, true));
Check(birdshot.Kind == 8 && birdshot.Bytes.Length == 39, "birdshot uses kind 8 and existing shot wire size");
link.ToClient(birdshot);
link.ToClient(link.SendShot(shot));
Check(link.Client.TryDequeueShotEvent(out actual) && actual.IsBirdshot && actual.ShooterNetId == 1,
    "birdshot flag survives decode and queuing");
Check(link.Client.TryDequeueShotEvent(out actual) && !actual.IsBirdshot, "ordinary kind 6 remains ordinary");

link.Snapshot = new Snapshot(small.Shop, small.Units, small.Guns, Array.Empty<short>());
foreach (var packet in link.HostTick(7f)) link.ToClient(packet);
Check(!link.Client.IsClientSamuraiUnit(0) && !link.Client.IsClientSamuraiUnit(1), "empty extension clears released units");
link.Client.OnBindingInvalidated(PlayerOne, 1);
Check(!link.Client.HasSnapshot && !link.Client.IsClientSamuraiUnit(0), "session reset clears samurai state");

Console.WriteLine($"PASS {checks} musketeer co-op protocol assertions");

static Snapshot Snap(int unitCount = 0, int gunCount = 0)
    => new(new ShopState(FlagActive | FlagShopActive | FlagShopCanPay, 1.5f, -2f, 3f,
        gunCount > 0 ? (short)600 : (short)-1, -1, -1),
        Enumerable.Range(0, unitCount).Select(id => (short)id).ToArray(),
        Enumerable.Range(600, gunCount).Select(id => (short)id).ToArray());

static void Float(byte[] bytes, int offset, float value)
    => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(value));

static Packet Change(Packet packet, Action<byte[]> change)
{
    var bytes = (byte[])packet.Bytes.Clone();
    change(bytes);
    return packet with { Bytes = bytes };
}

readonly record struct Packet(byte Kind, byte[] Bytes);

sealed class Link(Snapshot snapshot)
{
    internal readonly Engine Host = new(), Client = new(13);
    internal Snapshot Snapshot = snapshot;
    internal Packet Request;
    internal int Buys;

    internal Packet[] InitialPages(float now = 0f, byte fail = 0)
    {
        HostTick(now);
        Request = ClientTick(now).Single();
        ToHost(Request);
        return HostTick(now, fail);
    }

    internal Packet[] HostTick(float now, byte fail = 0, int generation = 1)
    {
        var packets = new List<Packet>();
        Host.HostTick(now, generation, _ => Snapshot, price =>
        {
            if (price != 4) return false;
            Buys++;
            return true;
        }, (kind, payload) => Capture(packets, kind, payload, fail));
        return packets.ToArray();
    }

    internal Packet[] ClientTick(float now, byte fail = 0, int generation = 1)
    {
        var packets = new List<Packet>();
        Client.ClientTick(now, generation, (kind, payload) => Capture(packets, kind, payload, fail));
        return packets.ToArray();
    }

    internal Packet SendShot(ShotEvent shot)
    {
        var packets = new List<Packet>();
        Host.SendShot(in shot, (kind, payload) => Capture(packets, kind, payload, 0));
        return packets.Single();
    }

    internal void ToHost(Packet packet, int generation = 1) => Host.Receive(PlayerOne, generation, packet.Kind, packet.Bytes);
    internal void ToClient(Packet packet, int generation = 1) => Client.Receive(PlayerOne, generation, packet.Kind, packet.Bytes);

    private static bool Capture(List<Packet> packets, byte kind, ReadOnlySpan<byte> payload, byte fail)
    {
        if (kind == fail) return false;
        packets.Add(new Packet(kind, payload.ToArray()));
        return true;
    }
}
