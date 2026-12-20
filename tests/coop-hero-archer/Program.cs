using System.Buffers.Binary;
using static KingdomEnhancedMod.HeroArcherSync;
using Wire = (byte Kind, byte[] Bytes);

internal static class Program
{
    private const int HostGeneration = 11, ClientGeneration = 22;
    private static readonly Snapshot Initial = new(true, true, true, true, false, 125, -206, 1, 3, 12.5f, -1.5f, 0.25f);

    private static void Main()
    {
        Run(Handshake, "2s handshake retry, 5s keepalive, snapshot ACK");
        Run(ValidateFrames, "wire layout and malformed frame rejection");
        Run(RebuildHost, "host-only binding rebuild and monotonic revision");
        Run(ApproveOnce, "approval, immediate snapshot, cached duplicate reply");
        Run(Reject, "rejection and refundable outcome");
        Run(LostResult, "lost reply, busy slot, retransmission and rebuild deduplication");
        Run(Backoff, "0.5s send failure backoff");
        Run(Timeout, "8s timeout and ignored late result");
        Run(ClockRollback, "clock rollback resumes snapshot retry, keepalive, buy retry and timeout");
        Run(Cancel, "reset, binding invalidation and disconnect cancellation");
        Console.WriteLine("PASS 10/10 coop hero archer checks");
    }

    private static void Run(Action test, string label)
    {
        test();
        Console.WriteLine("PASS " + label);
    }

    private sealed class Link
    {
        internal readonly Engine Host = new(), Client;
        internal readonly List<Wire> FromHost = new(), FromClient = new();
        internal Snapshot State = Initial;
        internal int Executions, HostBinding = HostGeneration, ClientBinding = ClientGeneration;
        internal bool Approve = true;
        internal byte FailHostKind, FailClientKind;

        internal Link(uint initialNonce = 12) => Client = new Engine(initialNonce);

        internal void HostTick(float now) => Host.HostTick(now, HostBinding, _ => State, price =>
        {
            Executions++;
            if (!Approve || price != 8) return false;
            State = new Snapshot(true, true, false, false, false, 125, -206, 2, 2, 12.5f, -1.5f, 0.25f);
            return true;
        }, (kind, bytes) => Send(FromHost, kind, bytes, FailHostKind));

        internal void ClientTick(float now) => Client.ClientTick(now, ClientBinding,
            (kind, bytes) => Send(FromClient, kind, bytes, FailClientKind));

        private static bool Send(List<Wire> list, byte kind, ReadOnlySpan<byte> bytes, byte failKind)
        {
            list.Add((kind, bytes.ToArray()));
            return kind != failKind;
        }

        internal void ToHost(Wire frame, int player = PlayerOne, int? generation = null)
        {
            int sends = FromHost.Count, purchases = Executions;
            Host.Receive(player, generation ?? HostBinding, frame.Kind, frame.Bytes);
            Check(sends == FromHost.Count && purchases == Executions, "host Receive emitted a send or executed a purchase");
        }

        internal void ToClient(Wire frame, int player = PlayerOne, int? generation = null)
        {
            int sends = FromClient.Count;
            Client.Receive(player, generation ?? ClientBinding, frame.Kind, frame.Bytes);
            Check(sends == FromClient.Count, "client Receive emitted a send");
        }

        internal Wire Ready()
        {
            HostTick(0);
            ClientTick(0);
            ToHost(Take(FromClient, KindRequest));
            HostTick(0);
            var snapshot = Take(FromHost, KindSnapshot);
            ToClient(snapshot);
            ClientTick(0);
            ToHost(Take(FromClient, KindAck));
            return snapshot;
        }

        internal (uint Id, Wire Request) Buy(float now = 1, byte price = 8)
        {
            Check(Client.TryBeginBuy(price, out uint id) && id != 0, "begin buy");
            Check(!Client.TryBeginBuy(price, out _), "concurrent client purchase admitted");
            ClientTick(now);
            return (id, Take(FromClient, KindBuyRequest));
        }

        internal void Outcome(BuyStatus expected, uint id)
        {
            Check(Client.TryConsumeBuyOutcome(out var status, out var received) && status == expected && received == id,
                $"expected {expected} for purchase {id}, got {status} for {received}");
            Check(!Client.TryConsumeBuyOutcome(out _, out _), "outcome consumed twice");
        }
    }

    private static void Handshake()
    {
        var link = new Link(0);
        link.HostTick(0);
        Check(link.FromHost.Count == 0, "unsolicited snapshot");
        link.ClientTick(0);
        var first = Take(link.FromClient, KindRequest);
        Check(first.Bytes.Length == 5 && Nonce(first) == 1, "zero seed did not normalize");
        link.ClientTick(1.99f);
        Check(link.FromClient.Count == 0, "early handshake retry");
        link.ClientTick(2);
        var retry = Take(link.FromClient, KindRequest);
        Check(Nonce(retry) == Nonce(first), "retry changed nonce");
        link.ToHost(retry);
        link.HostTick(2);
        Take(link.FromHost, KindSnapshot); // drop once to exercise host retry before ACK
        link.HostTick(3.99f);
        Check(link.FromHost.Count == 0, "early snapshot retry");
        link.HostTick(4);
        var snapshot = Take(link.FromHost, KindSnapshot);
        link.ToClient(snapshot);
        link.ClientTick(4);
        var ack = Take(link.FromClient, KindAck);
        Check(ack.Bytes.Length == 9 && Id(ack) == Id(snapshot) && Nonce(ack) == Nonce(snapshot), "incorrect ACK");
        link.ToHost(ack);
        link.HostTick(6);
        Check(link.FromHost.Count == 0, "ACK did not stop repeats");
        link.ClientTick(6.99f);
        Check(link.FromClient.Count == 0, "early keepalive");
        link.ClientTick(7);
        link.ToHost(Take(link.FromClient, KindRequest));
        link.HostTick(7);
        Check(Id(Take(link.FromHost, KindSnapshot)) == Id(snapshot), "keepalive changed revision");
    }

    private static void ValidateFrames()
    {
        var link = new Link();
        link.HostTick(0);
        link.ClientTick(0);
        var request = Take(link.FromClient, KindRequest);
        link.ToHost(request, player: 0);
        link.ToHost(request, generation: HostGeneration + 1);
        link.ToHost(Mutate(request, 0, 99));
        link.ToHost(Mutate(request, 1, 0));
        link.ToHost((KindRequest, request.Bytes[..4]));
        link.ToHost((KindRequest, [.. request.Bytes, 0]));
        link.HostTick(0);
        Check(link.FromHost.Count == 0, "invalid handshake accepted");

        link.ToHost(request);
        link.HostTick(0);
        var snapshot = Take(link.FromHost, KindSnapshot);
        Check(snapshot.Bytes.Length == 28 && snapshot.Bytes[0] == ProtocolVersion
            && snapshot.Bytes[9] == (FlagActive | FlagShopActive | FlagShopCanPay | FlagLeftFallen), "snapshot layout");
        link.ToHost(snapshot); // wrong role
        link.ToClient(request);
        link.ToClient(snapshot, player: 0);
        link.ToClient(snapshot, generation: ClientGeneration + 1);
        link.ToClient(Mutate(snapshot, 0, 2));
        link.ToClient(Mutate(snapshot, 1, 0)); // zero nonce
        link.ToClient(Mutate(snapshot, 1, 13)); // wrong nonzero nonce
        link.ToClient(Mutate(snapshot, 5, 0)); // zero revision
        link.ToClient((KindSnapshot, snapshot.Bytes[..27]));
        link.ToClient((KindSnapshot, [.. snapshot.Bytes, 0]));
        link.ToClient(Mutate(snapshot, 9, 128));
        link.ToClient(Mutate(snapshot, 14, 4));
        link.ToClient(Mutate(snapshot, 15, 4));
        foreach (int coord in new[] { 16, 20, 24 })
        {
            var nonFinite = Mutate(snapshot, coord, 0);
            BinaryPrimitives.WriteInt32LittleEndian(nonFinite.Bytes.AsSpan(coord), BitConverter.SingleToInt32Bits(float.NaN));
            link.ToClient(nonFinite);
        }
        Check(!link.Client.HasSnapshot && !link.Client.TryBeginBuy(8, out _), "invalid snapshot enabled buy");

        link.ToClient(snapshot);
        Check(link.Client.HasSnapshot && link.Client.ClientSnapshot.Matches(Initial), "snapshot round trip");
        var sameRevision = Mutate(snapshot, 9, FlagActive | FlagRightFallen);
        link.ToClient(sameRevision);
        Check(link.Client.ClientSnapshot.Matches(Initial), "duplicate revision mutated state");
        var noShop = Mutate(sameRevision, 5, 2);
        BinaryPrimitives.WriteInt32LittleEndian(noShop.Bytes.AsSpan(16), BitConverter.SingleToInt32Bits(float.PositiveInfinity));
        link.ToClient(noShop);
        link.ToClient(snapshot);
        var state = link.Client.ClientSnapshot;
        Check(state.Active && state.RightFallen && !state.ShopActive && state.ShopX == 0f && state.ShopY == 0f && state.ShopZ == 0f,
            "inactive shop coordinates or stale revision");
        Check(!link.Client.TryBeginBuy(8, out _), "buy admitted with no shop");
    }

    private static void RebuildHost()
    {
        var link = new Link();
        var first = link.Ready();
        link.Host.OnBindingInvalidated(PlayerOne, HostGeneration);
        link.HostBinding++;
        link.HostTick(1);
        link.ClientTick(5);
        var keepalive = Take(link.FromClient, KindRequest);
        link.ToHost(keepalive, generation: HostGeneration);
        link.HostTick(5);
        Check(link.FromHost.Count == 0, "old host generation accepted");
        link.ToHost(keepalive);
        link.HostTick(5);
        var rebuilt = Take(link.FromHost, KindSnapshot);
        Check(Id(rebuilt) > Id(first) && Nonce(rebuilt) == Nonce(first), "host-only rebuild lost revision or nonce");
        link.ToClient(rebuilt);
        link.ClientTick(5);
        Check(Id(Take(link.FromClient, KindAck)) == Id(rebuilt), "client did not acknowledge rebuilt host");
        link.Host.Reset();
        link.HostTick(6);
        link.ToHost(keepalive);
        link.HostTick(6);
        Check(Id(Take(link.FromHost, KindSnapshot)) > Id(rebuilt), "Reset restarted host revisions");
    }

    private static void ApproveOnce()
    {
        var link = new Link();
        var first = link.Ready();
        var (id, request) = link.Buy();
        Check(request.Bytes.Length == 10 && request.Bytes[9] == 8 && Id(request) == id, "buy layout");
        link.ToHost(request);
        link.HostTick(1);
        var changed = Take(link.FromHost, KindSnapshot);
        Check(Id(changed) > Id(first), "successful buy did not dirty snapshot");
        link.ToClient(changed);
        Check(link.Client.ClientSnapshot.LeftSeat == 2 && !link.Client.ClientSnapshot.ShopCanPay, "changed seat not mirrored");
        var result = Take(link.FromHost, KindBuyResult);
        Check(result.Bytes.Length == 10 && result.Bytes[9] == 1, "approval flags");
        link.ToClient(result);
        link.Client.Reset();
        link.Outcome(BuyStatus.Approved, id);
        link.ToHost(request);
        link.HostTick(1.1f);
        Check(link.Executions == 1 && Take(link.FromHost, KindBuyResult).Bytes.SequenceEqual(result.Bytes), "duplicate approval executed");
    }

    private static void Reject()
    {
        var link = new Link();
        link.Ready();
        var (id, request) = link.Buy(price: 7);
        link.ToHost(Mutate(request, 1, 42));
        link.ToHost(Mutate(request, 5, 0));
        link.ToHost((KindBuyRequest, request.Bytes[..9]));
        link.HostTick(1);
        Check(link.Executions == 0 && link.FromHost.Count == 0, "invalid purchase reached executor");

        link.ToHost(request);
        link.HostTick(1);
        var result = Take(link.FromHost, KindBuyResult);
        Check(result.Bytes[9] == 0 && link.Executions == 1, "wrong-price buy was not rejected");
        link.ToClient(Mutate(result, 9, 2));
        link.ToClient(Mutate(result, 5, 44));
        link.ToClient(Mutate(result, 0, 2));
        link.ToClient(result, generation: ClientGeneration + 1);
        Check(!link.Client.TryConsumeBuyOutcome(out _, out _), "invalid result settled escrow");
        link.ToClient(result);
        link.Outcome(BuyStatus.Rejected, id);
        Check(link.Client.TryBeginBuy(8, out uint next) && next != id, "rejection blocked future purchases");
    }

    private static void LostResult()
    {
        var link = new Link();
        link.Ready();
        var (id, first) = link.Buy();
        link.ToHost(first);
        link.ToHost(Mutate(first, 5, 2)); // busy with id 1
        link.HostTick(1);
        Take(link.FromHost, KindSnapshot);
        Take(link.FromHost, KindBuyResult); // drop
        link.ClientTick(2.99f);
        Check(link.FromClient.Count == 0, "early purchase retry");
        link.ClientTick(3);
        var retry = Take(link.FromClient, KindBuyRequest);
        Check(retry.Bytes.SequenceEqual(first.Bytes), "retry changed purchase identity");
        link.ToHost(retry);
        link.HostTick(3);
        Take(link.FromHost, KindSnapshot);
        Take(link.FromHost, KindBuyResult); // drop again, then rebuild the host's binding only
        link.Host.OnBindingInvalidated(PlayerOne, HostGeneration);
        link.HostBinding++;
        link.HostTick(4);
        link.ClientTick(5);
        link.ToHost(Take(link.FromClient, KindRequest));
        link.ToHost(Take(link.FromClient, KindBuyRequest));
        link.HostTick(5);
        link.ToClient(Take(link.FromHost, KindSnapshot));
        link.ToClient(Take(link.FromHost, KindBuyResult));
        link.Outcome(BuyStatus.Approved, id);
        Check(link.Executions == 1, "host rebuilt or retransmission executed a paid request again");
    }

    private static void Backoff()
    {
        var link = new Link { FailClientKind = KindRequest };
        link.HostTick(0);
        link.ClientTick(0);
        Take(link.FromClient, KindRequest);
        link.ClientTick(0.49f);
        Check(link.FromClient.Count == 0, "request send backoff skipped");
        link.FailClientKind = 0;
        link.ClientTick(0.5f);
        link.ToHost(Take(link.FromClient, KindRequest));

        link.FailHostKind = KindSnapshot;
        link.HostTick(0.5f);
        Take(link.FromHost, KindSnapshot);
        link.HostTick(0.99f);
        Check(link.FromHost.Count == 0, "snapshot send backoff skipped");
        link.FailHostKind = 0;
        link.HostTick(1);
        link.ToClient(Take(link.FromHost, KindSnapshot));
        link.ClientTick(1);
        link.ToHost(Take(link.FromClient, KindAck));

        link.FailClientKind = KindBuyRequest;
        link.Buy(1);
        link.ClientTick(1.49f);
        Check(link.FromClient.Count == 0, "buy send backoff skipped");
        link.FailClientKind = 0;
        link.ClientTick(1.5f);
        link.ToHost(Take(link.FromClient, KindBuyRequest));

        link.FailHostKind = KindBuyResult;
        link.HostTick(1.5f);
        Take(link.FromHost, KindSnapshot);
        var result = Take(link.FromHost, KindBuyResult);
        link.HostTick(1.99f);
        Check(link.FromHost.Count == 0, "result send backoff skipped");
        link.FailHostKind = 0;
        link.HostTick(2);
        Check(Take(link.FromHost, KindBuyResult).Bytes.SequenceEqual(result.Bytes) && link.Executions == 1,
            "failed result send reran purchase");
    }

    private static void Timeout()
    {
        var link = new Link();
        link.Ready();
        var (id, request) = link.Buy();
        link.ToHost(request);
        link.HostTick(1);
        var late = Take(link.FromHost, KindBuyResult);
        link.ClientTick(8.99f);
        Check(!link.Client.TryConsumeBuyOutcome(out _, out _), "early timeout");
        link.ClientTick(9);
        link.Outcome(BuyStatus.TimedOut, id);
        link.ToClient(late);
        Check(!link.Client.TryConsumeBuyOutcome(out _, out _), "late approval replaced timeout");
    }

    private static void ClockRollback()
    {
        const float beforeRollback = 60f;
        var link = new Link();
        link.HostTick(beforeRollback);
        link.ClientTick(beforeRollback);
        var keepalive = Take(link.FromClient, KindRequest);
        link.ToHost(keepalive);
        link.HostTick(beforeRollback);
        var unacked = Take(link.FromHost, KindSnapshot);
        link.ToClient(unacked);
        var (id, buy) = link.Buy(beforeRollback);
        Take(link.FromClient, KindAck); // leave the host snapshot unacknowledged

        link.HostTick(0f);
        Check(Take(link.FromHost, KindSnapshot).Bytes.SequenceEqual(unacked.Bytes), "rollback changed snapshot retry");
        link.ClientTick(0f);
        Check(Take(link.FromClient, KindRequest).Bytes.SequenceEqual(keepalive.Bytes), "rollback changed keepalive identity");
        Check(Take(link.FromClient, KindBuyRequest).Bytes.SequenceEqual(buy.Bytes), "rollback changed buy retry identity");

        link.ClientTick(7.99f);
        Check(!link.Client.TryConsumeBuyOutcome(out _, out _), "early timeout after rollback");
        link.ClientTick(8f);
        link.Outcome(BuyStatus.TimedOut, id);
    }

    private static void Cancel()
    {
        var link = new Link(uint.MaxValue);
        var initial = link.Ready();
        var (id, _) = link.Buy();
        link.Client.OnBindingInvalidated(0, ClientGeneration);
        link.Client.OnBindingInvalidated(PlayerOne, ClientGeneration + 1);
        Check(link.Client.HasSnapshot && !link.Client.TryConsumeBuyOutcome(out _, out _), "unrelated invalidation cancelled purchase");
        link.Client.OnBindingInvalidated(PlayerOne, ClientGeneration);
        link.Client.Reset();
        link.Client.Reset();
        Check(!link.Client.HasSnapshot, "reset kept snapshot");
        link.Outcome(BuyStatus.Cancelled, id);
        link.ClientBinding++;
        link.ClientTick(2);
        var fresh = Take(link.FromClient, KindRequest);
        Check(Nonce(fresh) == 1 && Nonce(initial) == uint.MaxValue, "nonce wrap reused zero");
        link.ToClient(initial);
        Check(!link.Client.HasSnapshot, "old nonce survived rebind");
        link.ToHost(fresh);
        link.HostTick(2);
        link.ToClient(Take(link.FromHost, KindSnapshot));
        link.ClientTick(2);
        link.ToHost(Take(link.FromClient, KindAck));
        var (next, _) = link.Buy(3);
        link.Client.Reset();
        link.Outcome(BuyStatus.Cancelled, next);

        link.Ready();
        var (last, _) = link.Buy();
        link.ClientBinding = 0;
        link.ClientTick(2);
        link.Outcome(BuyStatus.Cancelled, last);
    }

    private static Wire Take(List<Wire> queue, byte kind)
    {
        int index = queue.FindIndex(packet => packet.Kind == kind);
        Check(index >= 0, $"missing frame kind {kind}");
        var frame = queue[index];
        queue.RemoveAt(index);
        return frame;
    }

    private static Wire Mutate(Wire frame, int index, byte value)
    {
        byte[] bytes = (byte[])frame.Bytes.Clone();
        bytes[index] = value;
        return (frame.Kind, bytes);
    }

    private static uint Nonce(Wire frame) => BinaryPrimitives.ReadUInt32LittleEndian(frame.Bytes.AsSpan(1));
    private static uint Id(Wire frame) => BinaryPrimitives.ReadUInt32LittleEndian(frame.Bytes.AsSpan(5));

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
