using System.Buffers.Binary;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.HeavyShieldSync;

internal static class Program
{
    private const int Generation = 19;
    private static readonly byte[] Prices = { 4, 2, 2, 6, 6 };
    private static readonly Snapshot Open = new(new Shop(Flags.Active | Flags.ShopActive | Flags.QuotaReady,
        31, 0, 1f, 2f, 3f, -1, 0), Array.Empty<Soldier>());
    private static int _checks;

    private static void Main()
    {
        SnapshotWire();
        HandshakeAndClocks();
        NonceReplay();
        Purchases();
        Actions();
        Console.WriteLine($"PASS HeavyShield co-op protocol: {_checks} assertions");
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
        _checks++;
    }

    private readonly record struct Packet(byte Kind, byte[] Bytes)
    {
        internal uint Nonce => BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(1));
        internal uint Id => BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(5));
        internal void Deliver(Engine target, int generation = Generation, int player = PlayerOne)
            => target.Receive(player, generation, Kind, Bytes);
    }

    private sealed class Wire
    {
        internal readonly List<Packet> Sent = new();
        internal readonly List<Packet> Attempts = new();
        internal readonly HashSet<byte> Blocked = new();
        internal bool Send(byte kind, ReadOnlySpan<byte> bytes)
        {
            var packet = new Packet(kind, bytes.ToArray());
            Attempts.Add(packet);
            if (Blocked.Contains(kind)) return false;
            Sent.Add(packet);
            return true;
        }
        internal void Clear() { Sent.Clear(); Attempts.Clear(); }
        internal Packet Last(byte kind) => Sent.Last(packet => packet.Kind == kind);
        internal int Count(byte kind) => Attempts.Count(packet => packet.Kind == kind);
    }

    private sealed class Pair
    {
        internal readonly Engine Host = new(), Client = new(101);
        internal readonly Wire HostWire = new(), ClientWire = new();
        internal Snapshot Snapshot = Open;
        internal int Executions;
        internal bool Execute(byte kind, byte price) { Executions++; return price == Prices[kind]; }
        internal void TickHost(float now) => Host.HostTick(now, Generation, _ => Snapshot, Execute, HostWire.Send);
        internal void TickClient(float now) => Client.ClientTick(now, Generation, ClientWire.Send);
        internal void Connect(float now)
        {
            TickHost(now);
            TickClient(now);
            ClientWire.Last(KindRequest).Deliver(Host);
            TickHost(now);
            HostWire.Last(KindSnapshot).Deliver(Client);
            TickClient(now);
            ClientWire.Last(KindAck).Deliver(Host);
            HostWire.Clear();
            ClientWire.Clear();
        }
    }

    private static Packet Header(byte kind, uint nonce, uint id, int length)
    {
        var bytes = new byte[length];
        bytes[0] = ProtocolVersion;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1), nonce);
        if (length >= 9) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(5), id);
        return new Packet(kind, bytes);
    }

    private static void SnapshotWire()
    {
        for (int count = 0; count <= MaxSoldiers; count++)
        for (byte wear = 0; wear <= 3; wear++)
        for (byte stance = 0; stance <= 4; stance++)
        for (byte facingFlags = 0; facingFlags <= 15; facingFlags++)
        {
            var soldiers = new Soldier[count];
            for (int i = 0; i < count; i++) soldiers[i] = new Soldier((short)(42 + i), (byte)(stance | (wear << 4)), facingFlags);
            byte mask = (byte)((stance + 5 * wear + facingFlags) & 31);
            byte occupied = (byte)((stance % 3) | ((wear % 3) << 4));
            short bow = (short)(count == 0 ? -1 : 123);
            byte bowSide = (byte)(facingFlags & (bow < 0 ? 1 : 3));
            var source = new Snapshot(new Shop((Flags)(255 - facingFlags), mask, occupied,
                1.25f, -2.5f, .03125f, bow, bowSide), soldiers);
            var packet = Header(KindSnapshot, 1, 1, SnapshotBytes);
            source.Write(packet.Bytes);
            Check(packet.Bytes.Length == 44 && packet.Bytes[26] == bowSide && packet.Bytes[27] == count,
                "fixed snapshot shape with packed bow side and parked flag");
            Check(Snapshot.TryRead(packet.Bytes, out var read) && read.Matches(source), "snapshot roundtrip");
            foreach (var soldier in read.Soldiers)
                Check(soldier.Stance == stance && soldier.Wear == wear && soldier.Facing == ((facingFlags & 1) == 0 ? -1 : 1)
                    && soldier.Threatened == ((facingFlags & 2) != 0) && soldier.MotionKnown == ((facingFlags & 4) != 0)
                    && soldier.Right == ((facingFlags & 8) != 0), "decoded soldier presentation");
        }
        var valid = Header(KindSnapshot, 1, 2, SnapshotBytes).Bytes;
        new Snapshot(Open.Shop, new[] { new Soldier(7, 0, 0) }).Write(valid);
        foreach (var (offset, value) in new (int, byte)[]
        {
            (0, 2), (10, 32), (11, 3), (11, 0x30), (24, 0xfe), (26, 2), (26, 3),
            (27, 5), (29, 0xff), (30, 5), (30, 0x40), (31, 16), (32, 0),
        })
        {
            var invalid = (byte[])valid.Clone();
            invalid[offset] = value;
            if (offset == 24) invalid[25] = 0xff;
            Check(!Snapshot.TryRead(invalid, out _), $"reject malformed slot {offset}/{value}");
        }
        var invalidBowSide = (byte[])valid.Clone();
        BinaryPrimitives.WriteInt16LittleEndian(invalidBowSide.AsSpan(24), 123);
        invalidBowSide[26] = 4;
        Check(!Snapshot.TryRead(invalidBowSide, out _), "reject unassigned paid bow bit with valid bow ID");
        Check(!Snapshot.TryRead(valid.AsSpan(0, 43), out _) && !Snapshot.TryRead(new byte[45], out _),
            "reject incorrect snapshot lengths");
        foreach (int offset in new[] { 12, 16, 20 })
        foreach (float invalid in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity })
        {
            var bytes = (byte[])valid.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(invalid));
            Check(!Snapshot.TryRead(bytes, out _), "reject nonfinite shop coordinate");
        }
        var fullFlags = Header(KindSnapshot, 1, 1, SnapshotBytes).Bytes;
        new Snapshot(Open.Shop with { Flags = (Flags)255 }, Open.Soldiers).Write(fullFlags);
        Check(Snapshot.TryRead(fullFlags, out var all) && (byte)all.Shop.Flags == 255, "all eight flag bits are assigned");
    }

    private static void HandshakeAndClocks()
    {
        var pair = new Pair();
        pair.TickHost(100);
        Check(pair.HostWire.Sent.Count == 0, "host waits for request");
        pair.ClientWire.Blocked.Add(KindRequest);
        pair.TickClient(100);
        pair.TickClient(100.25f);
        Check(pair.ClientWire.Count(KindRequest) == 1, "request backoff");
        pair.ClientWire.Blocked.Clear();
        pair.TickClient(100.5f);
        pair.TickClient(102.25f);
        Check(pair.ClientWire.Count(KindRequest) == 2, "request retry interval");
        pair.TickClient(102.5f);
        Check(pair.ClientWire.Count(KindRequest) == 3, "request retry at two seconds");
        var request = pair.ClientWire.Last(KindRequest);
        request.Deliver(pair.Host, Generation + 1);
        request.Deliver(pair.Host, player: 0);
        pair.TickHost(102.5f);
        Check(pair.HostWire.Sent.Count == 0, "reject other generation and player");
        request.Deliver(pair.Host);
        pair.HostWire.Blocked.Add(KindSnapshot);
        pair.TickHost(102.5f);
        pair.TickHost(102.75f);
        Check(pair.HostWire.Count(KindSnapshot) == 1, "snapshot backoff");
        pair.HostWire.Blocked.Clear();
        pair.TickHost(103);
        var snapshot = pair.HostWire.Last(KindSnapshot);
        Check(snapshot.Id != 0 && snapshot.Nonce == request.Nonce, "host snapshot header");
        pair.TickHost(104.75f);
        Check(pair.HostWire.Count(KindSnapshot) == 2, "snapshot retry is not early");
        pair.TickHost(105);
        Check(pair.HostWire.Count(KindSnapshot) == 3 && pair.HostWire.Last(KindSnapshot).Id == snapshot.Id,
            "unacked snapshot retries same revision");
        snapshot.Deliver(pair.Client);
        pair.ClientWire.Blocked.Add(KindAck);
        pair.TickClient(105);
        pair.TickClient(105.25f);
        Check(pair.ClientWire.Count(KindAck) == 1, "ACK backoff");
        pair.ClientWire.Blocked.Clear();
        pair.TickClient(1);
        Check(pair.ClientWire.Count(KindAck) == 2 && pair.ClientWire.Last(KindAck).Id == snapshot.Id, "rewind unlocks ACK");
        Check(pair.ClientWire.Count(KindRequest) == 4, "rewind unlocks request");
        pair.ClientWire.Last(KindAck).Deliver(pair.Host);
        pair.TickHost(1);
        Check(pair.HostWire.Count(KindSnapshot) == 3, "ACK stops retransmission even after rewind");
        pair.TickClient(5.75f);
        Check(pair.ClientWire.Count(KindRequest) == 4, "keepalive waits five seconds");
        pair.TickClient(6);
        Check(pair.ClientWire.Count(KindRequest) == 5, "keepalive at five seconds");
        pair.ClientWire.Last(KindRequest).Deliver(pair.Host);
        pair.TickHost(6);
        Check(pair.HostWire.Count(KindSnapshot) == 3, "duplicate keepalive does not reset ACK");
        pair.Snapshot = new Snapshot(Open.Shop with { PointMask = 0 }, Open.Soldiers);
        pair.HostWire.Blocked.Add(KindSnapshot);
        pair.TickHost(7);
        pair.TickHost(7.25f);
        Check(pair.HostWire.Count(KindSnapshot) == 4, "changed revision is followed by backoff on failure");
        pair.HostWire.Blocked.Clear();
        pair.TickHost(.25f);
        var newer = pair.HostWire.Last(KindSnapshot);
        Check(newer.Id > snapshot.Id, "rewind unlocks snapshot send with monotonic revision");
        newer.Deliver(pair.Client);
        snapshot.Deliver(pair.Client);
        Check(pair.Client.ClientSnapshot.Shop.PointMask == 0, "old revision cannot overwrite newer snapshot");
    }

    private static void NonceReplay()
    {
        var pair = new Pair();
        pair.TickHost(0);
        var a = Header(KindRequest, 400, 0, 5);
        var b = Header(KindRequest, 401, 0, 5);
        a.Deliver(pair.Host);
        pair.TickHost(0);
        Check(pair.HostWire.Last(KindSnapshot).Nonce == 400, "first nonce");
        b.Deliver(pair.Host);
        a.Deliver(pair.Host);
        pair.TickHost(1);
        Check(pair.HostWire.Last(KindSnapshot).Nonce == 401, "retired nonce cannot replace current nonce");
        var buy = Header(KindBuyRequest, 400, 1, 11);
        buy.Bytes[10] = 4;
        buy.Deliver(pair.Host);
        pair.TickHost(2);
        Check(pair.Executions == 0, "no buy on retired nonce");
        var fresh = Header(KindRequest, 0x90000001, 0, 5);
        fresh.Deliver(pair.Host);
        pair.TickHost(2.5f);
        Check(pair.HostWire.Last(KindSnapshot).Nonce == 401, "older serial is rejected within a binding");
        pair.Host.Reset();
        pair.TickHost(3);
        fresh.Deliver(pair.Host);
        pair.TickHost(3);
        Check(pair.HostWire.Last(KindSnapshot).Nonce == fresh.Nonce, "new binding accepts fresh nonce");
    }

    private static void Purchases()
    {
        var pair = new Pair();
        pair.Connect(10);
        var invalid = Header(KindBuyRequest, 101, 1, 11);
        invalid.Bytes[9] = 5;
        invalid.Deliver(pair.Host);
        pair.TickHost(10);
        Check(pair.Executions == 0 && pair.HostWire.Count(KindBuyResult) == 0 && !pair.Client.TryBeginBuy(5, 4, out _),
            "unknown point cannot reach host arbitration");
        for (byte kind = 0; kind < Prices.Length; kind++)
        {
            float t = 11 + kind * 2;
            Check(pair.Client.TryBeginBuy(kind, Prices[kind], out uint id), "open point begins buy");
            Check(!pair.Client.TryBeginBuy(kind, Prices[kind], out _), "escrow only one buy");
            pair.TickClient(t);
            var buy = pair.ClientWire.Last(KindBuyRequest);
            Check(buy.Bytes.Length == 11 && buy.Id == id && buy.Bytes[9] == kind && buy.Bytes[10] == Prices[kind], "buy wire layout");
            buy.Deliver(pair.Host);
            buy.Deliver(pair.Host);
            pair.TickHost(t);
            var reply = pair.HostWire.Last(KindBuyResult);
            Check(reply.Bytes.Length == 10 && reply.Bytes[9] == 1 && reply.Id == id, "approval matching receipt");
            var approvedSnapshot = pair.HostWire.Last(KindSnapshot);
            Check(approvedSnapshot.Nonce == reply.Nonce, "approval emits snapshot immediately");
            buy.Deliver(pair.Host);
            pair.TickHost(t + .25f);
            Check(pair.Executions == kind + 1 && pair.HostWire.Last(KindBuyResult).Id == id, "duplicate approved buy uses cached reply");
            reply.Deliver(pair.Client);
            Check(pair.Client.TryConsumeBuyOutcome(out var outcome, out uint settled) && outcome == BuyStatus.Approved && settled == id,
                "settle approved receipt");
            reply.Deliver(pair.Client);
            Check(!pair.Client.TryConsumeBuyOutcome(out _, out _), "settlement is single-use");
        }

        Check(pair.Client.TryBeginBuy(4, 2, out uint rejected), "price mismatch reaches host");
        pair.ClientWire.Blocked.Add(KindBuyRequest);
        pair.TickClient(25);
        int attempts = pair.ClientWire.Count(KindBuyRequest);
        pair.TickClient(25.25f);
        Check(pair.ClientWire.Count(KindBuyRequest) == attempts, "buy send failure backs off");
        pair.ClientWire.Blocked.Clear();
        pair.TickClient(1);
        Check(pair.ClientWire.Count(KindBuyRequest) == attempts + 1, "rewind unlocks buy send");
        var badBuy = pair.ClientWire.Last(KindBuyRequest);
        badBuy.Deliver(pair.Host);
        pair.HostWire.Blocked.Add(KindBuyResult);
        pair.TickHost(25);
        int replies = pair.HostWire.Count(KindBuyResult);
        pair.TickHost(25.25f);
        Check(pair.HostWire.Count(KindBuyResult) == replies, "host reply failure backs off");
        pair.HostWire.Blocked.Clear();
        pair.TickHost(2);
        Check(pair.HostWire.Count(KindBuyResult) == replies + 1, "rewind unlocks host reply");
        pair.HostWire.Last(KindBuyResult).Deliver(pair.Client);
        Check(pair.Client.TryConsumeBuyOutcome(out var denied, out uint deniedId)
            && denied == BuyStatus.Rejected && deniedId == rejected, "price mismatch rejected");
        badBuy.Deliver(pair.Host);
        pair.TickHost(3);
        Check(pair.Executions == 6 && pair.HostWire.Last(KindBuyResult).Bytes[9] == 0, "rejected receipt is idempotent");

        pair.TickClient(30);
        Check(pair.Client.TryBeginBuy(0, 4, out uint timed), "begin timeout case");
        pair.TickClient(30);
        attempts = pair.ClientWire.Count(KindBuyRequest);
        pair.TickClient(31.75f);
        Check(pair.ClientWire.Count(KindBuyRequest) == attempts, "buy retry is not early");
        pair.TickClient(32);
        Check(pair.ClientWire.Count(KindBuyRequest) == attempts + 1 && pair.ClientWire.Last(KindBuyRequest).Id == timed,
            "buy retries same receipt");
        pair.TickClient(1);
        pair.TickClient(6.75f);
        Check(!pair.Client.TryConsumeBuyOutcome(out _, out _), "clock rewind preserves elapsed escrow time");
        pair.TickClient(7);
        Check(pair.Client.TryConsumeBuyOutcome(out var timedOut, out uint timeoutId)
            && timedOut == BuyStatus.TimedOut && timeoutId == timed, "timeout at eight elapsed seconds");

        Check(pair.Client.TryBeginBuy(1, 2, out uint cancelled), "begin cancellation case");
        pair.Client.CancelBuy();
        Check(pair.Client.TryConsumeBuyOutcome(out var cancel, out uint cancelId)
            && cancel == BuyStatus.Cancelled && cancelId == cancelled, "explicit cancellation returns escrow id");
        Check(pair.Client.TryBeginBuy(2, 2, out uint disconnected), "begin disconnect case");
        pair.Client.OnBindingInvalidated(PlayerOne, Generation + 1);
        Check(pair.Client.ClientSnapshot != null, "wrong binding cannot invalidate");
        pair.Client.OnBindingInvalidated(PlayerOne, Generation);
        Check(pair.Client.TryConsumeBuyOutcome(out cancel, out cancelId) && cancel == BuyStatus.Cancelled
            && cancelId == disconnected && pair.Client.ClientSnapshot == null, "binding invalidation clears mirror and releases escrow");
    }

    private static void Actions()
    {
        var pair = new Pair();
        pair.Connect(1);
        for (byte kind = 1; kind <= 6; kind++)
        {
            var action = new ActionEvent(321, (ActionKind)kind);
            pair.Host.SendAction(action, pair.HostWire.Send);
            var packet = pair.HostWire.Last(KindActionEvent);
            Check(packet.Bytes.Length == 12 && packet.Bytes[11] == kind && packet.Id == kind, "action wire shape");
            packet.Deliver(pair.Client);
            packet.Deliver(pair.Client);
            Check(pair.Client.TryDequeueActionEvent(out var decoded) && decoded == action
                && !pair.Client.TryDequeueActionEvent(out _), "action decodes and dedupes");
        }

        foreach (var invalid in new[] { new ActionEvent(-1, ActionKind.Block),
            new ActionEvent(1, 0), new ActionEvent(1, (ActionKind)7) })
        {
            var packet = Header(KindActionEvent, 101, 100, 12);
            BinaryPrimitives.WriteInt16LittleEndian(packet.Bytes.AsSpan(9), invalid.NetId);
            packet.Bytes[11] = (byte)invalid.Kind;
            packet.Deliver(pair.Client);
            Check(!pair.Client.TryDequeueActionEvent(out _), "reject invalid action without consuming sequence");
        }

        for (short i = 0; i < ActionEventCapacity + 3; i++)
        {
            pair.Host.SendAction(new ActionEvent(i, ActionKind.BashWave), pair.HostWire.Send);
            pair.HostWire.Last(KindActionEvent).Deliver(pair.Client);
        }
        for (short i = 3; i < ActionEventCapacity + 3; i++)
            Check(pair.Client.TryDequeueActionEvent(out var action) && action.NetId == i, "ring retains newest actions in order");
        Check(!pair.Client.TryDequeueActionEvent(out _), "ring is bounded");
    }
}
