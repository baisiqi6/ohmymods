using System.Buffers.Binary;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.WallEngineerSync;

internal static class Program
{
    private const int Generation = 21;
    private static readonly WallSlot Left = new(HeaderType.SemiStatic, 0x1234, 0x12345678);
    private static readonly WallSlot Right = new(HeaderType.Dynamic, 0x1234, 300);
    private static readonly Snapshot Ready = new(true, true, true, 3, 2, WallEngineerUnavailableReason.None, Left, Right);
    private static readonly Snapshot Disabled = new(false, false, true, 0, 0, WallEngineerUnavailableReason.Disabled,
        WallSlot.Empty, WallSlot.Empty);
    private static int _passed;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        _passed++;
    }

    private static void Main()
    {
        SnapshotFrames();
        Handshake();
        SendFailuresAndClockRollback();
        BindingAndReset();
        NonceReplay();
        Console.WriteLine($"ALL PASS {_passed} passed, 0 failed");
    }

    private static byte[] Encode(Snapshot snapshot, uint nonce = 1, uint revision = 1)
    {
        var frame = new byte[SnapshotBytes];
        snapshot.Write(frame, nonce, revision);
        return frame;
    }

    private static void SnapshotFrames()
    {
        var shapes = new (WallSlot Left, WallSlot Right, byte Count)[]
        {
            (WallSlot.Empty, WallSlot.Empty, 0), (Left, WallSlot.Empty, 1),
            (WallSlot.Empty, Right, 1), (Left, Right, 2),
        };
        for (byte reason = 0; reason <= 7; reason++)
        for (byte multiplier = 0; multiplier <= 3; multiplier++)
        foreach (bool authority in new[] { false, true })
        foreach (var shape in shapes)
        {
            bool ready = multiplier != 0;
            var snapshot = new Snapshot(true, ready, authority, multiplier, shape.Count,
                (WallEngineerUnavailableReason)reason, shape.Left, shape.Right);
            Check(Snapshot.TryRead(Encode(snapshot), out var decoded) && decoded == snapshot,
                $"round trip reason={reason} multiplier={multiplier} authority={authority} walls={shape.Count}");
        }
        Check(Snapshot.TryRead(Encode(Disabled), out var disabled) && disabled == Disabled, "round trip disabled");

        var frame = Encode(Ready, 0x04030201, 0x08070605);
        var expected = new byte[]
        {
            1, 1, 2, 3, 4, 5, 6, 7, 8, 7, 3, 2, 0, 0,
            1, 0x34, 0x12, 0x78, 0x56, 0x34, 0x12,
            2, 0x34, 0x12, 0x2c, 0x01, 0, 0,
        };
        Check(frame.AsSpan().SequenceEqual(expected), "28-byte little-endian wire layout");
        Check(!Snapshot.TryRead(frame.AsSpan(0, SnapshotBytes - 1), out _), "reject short snapshot");
        Check(!Snapshot.TryRead(frame.Concat(new byte[] { 0 }).ToArray(), out _), "reject long snapshot");
        Check(!Snapshot.TryRead(ReadOnlySpan<byte>.Empty, out _), "reject empty snapshot");

        RejectByte(Ready, 0, 2, "wrong protocol version");
        RejectByte(Ready, 9, 8, "unknown flags");
        RejectByte(Ready, 9, 6, "ready while disabled");
        RejectByte(Ready, 10, 0, "ready without a multiplier");
        RejectByte(Ready, 10, 4, "ready multiplier above 3");
        RejectByte(Disabled, 10, 1, "nonready with a multiplier");
        RejectByte(Ready, 11, 3, "too many eligible walls");
        RejectByte(Ready, 12, 8, "unknown reason");
        RejectByte(Ready, 13, 1, "nonzero reserved byte");
        foreach (bool left in new[] { true, false })
        {
            RejectSlot(new WallSlot((HeaderType)3, 1, 100), "unknown header type");
            RejectSlot(new WallSlot(HeaderType.None, 0, 0), "empty slot with net id");
            RejectSlot(new WallSlot(HeaderType.None, -1, 1), "empty slot with HP");
            RejectSlot(new WallSlot(HeaderType.Dynamic, -1, 100), "negative net id");
            RejectSlot(new WallSlot(HeaderType.Dynamic, 0, 0), "zero target HP");
            RejectSlot(new WallSlot(HeaderType.Dynamic, 1, -1), "negative target HP");

            void RejectSlot(WallSlot slot, string name)
            {
                var invalid = left ? Ready with { Left = slot } : Ready with { Right = slot };
                Check(!Snapshot.TryRead(Encode(invalid), out _), (left ? "left " : "right ") + name);
            }
        }
        Check(!Snapshot.TryRead(Encode(Ready with { Right = Left with { TargetInitialHp = 321 } }), out _),
            "reject duplicate header type and ID even with a different target");
    }

    private static void RejectByte(Snapshot snapshot, int offset, byte value, string name)
    {
        var frame = Encode(snapshot);
        frame[offset] = value;
        Check(!Snapshot.TryRead(frame, out var decoded) && decoded == null, "reject " + name);
    }

    private sealed class Wire
    {
        internal bool Accept = true;
        internal readonly List<(byte Kind, byte[] Packet)> Attempts = new();

        internal bool Send(byte kind, ReadOnlySpan<byte> payload)
        {
            Attempts.Add((kind, payload.ToArray()));
            return Accept;
        }

        internal byte[] Last(byte kind, int length)
        {
            var frame = Attempts[^1];
            Check(frame.Kind == kind && frame.Packet.Length == length, "expected kind and wire length");
            return frame.Packet;
        }

        internal void Deliver(Engine receiver)
        {
            var frame = Attempts[^1];
            receiver.Receive(PlayerOne, Generation, frame.Kind, frame.Packet);
        }
    }

    private static uint Nonce(byte[] packet) => BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(1));
    private static uint Revision(byte[] packet) => BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(5));

    private static void Handshake()
    {
        var host = new Engine();
        var client = new Engine(100);
        var outgoingHost = new Wire();
        var outgoingClient = new Wire();
        Snapshot state = Ready;
        void Host(float now) => host.HostTick(now, Generation, _ => state, outgoingHost.Send);
        void Client(float now) => client.ClientTick(now, Generation, outgoingClient.Send);

        Host(0);
        Check(outgoingHost.Attempts.Count == 0, "host waits for request");
        Client(0);
        var request = outgoingClient.Last(KindRequest, RequestBytes);
        Client(1.99f);
        Check(outgoingClient.Attempts.Count == 1, "request waits 2 seconds");
        Client(2);
        Check(outgoingClient.Last(KindRequest, RequestBytes).AsSpan().SequenceEqual(request), "retry uses the same nonce");

        outgoingClient.Deliver(host);
        Host(2);
        var snapshot = outgoingHost.Last(KindSnapshot, SnapshotBytes);
        Host(3.99f);
        Check(outgoingHost.Attempts.Count == 1, "unacked snapshot waits 2 seconds");
        Host(4);
        Check(outgoingHost.Last(KindSnapshot, SnapshotBytes).AsSpan().SequenceEqual(snapshot), "unacked snapshot retransmits");
        outgoingHost.Deliver(client);
        Check(client.ClientSnapshot == Ready, "client receives ready state");

        Client(4);
        var ack = outgoingClient.Last(KindAck, AckBytes);
        Check(Nonce(ack) == Nonce(snapshot) && Revision(ack) == Revision(snapshot), "ack identifies snapshot");
        outgoingClient.Deliver(host);
        Host(6);
        Check(outgoingHost.Attempts.Count == 2, "ack stops snapshot retransmission");
        Client(6.99f);
        Check(outgoingClient.Attempts.Count == 3, "no keepalive before 5 seconds");
        Client(7);
        Check(outgoingClient.Last(KindRequest, RequestBytes).AsSpan().SequenceEqual(request), "keepalive uses the same nonce");
        outgoingClient.Deliver(host);
        Host(7);
        Check(outgoingHost.Attempts.Count == 2, "duplicate request cannot reopen an acked snapshot");

        state = Disabled;
        Host(7.25f);
        var changed = outgoingHost.Last(KindSnapshot, SnapshotBytes);
        Check(Revision(changed) != Revision(snapshot), "changed state pushes a new revision immediately");
        outgoingHost.Deliver(client);
        Check(client.ClientSnapshot == Disabled, "client receives disabled state");
        client.Receive(PlayerOne, Generation, KindSnapshot, snapshot);
        Check(client.ClientSnapshot == Disabled, "old revision cannot overwrite disabled state");

        host.Receive(PlayerOne, Generation, KindAck, ack);
        Host(9.25f);
        Check(outgoingHost.Attempts.Count == 4, "old revision ACK cannot stop retries");
        var forged = Encode(Ready, Nonce(changed), Revision(changed));
        client.Receive(PlayerOne, Generation, KindSnapshot, forged);
        Check(client.ClientSnapshot == Disabled, "duplicate revision never replaces state");
        Client(9.25f);
        Check(Revision(outgoingClient.Last(KindAck, AckBytes)) == Revision(changed), "duplicate revision is re-acknowledged");

        host.Reset();
        Host(12);
        Client(12);
        outgoingClient.Deliver(host);
        Host(12);
        outgoingHost.Deliver(client);
        Check(Revision(outgoingHost.Last(KindSnapshot, SnapshotBytes)) > Revision(changed),
            "keepalive reopens a reset host without reusing a revision");
    }

    private static void SendFailuresAndClockRollback()
    {
        var host = new Engine();
        var client = new Engine();
        var outgoingHost = new Wire { Accept = false };
        var outgoingClient = new Wire { Accept = false };
        Snapshot state = Ready;
        void Host(float now) => host.HostTick(now, Generation, _ => state, outgoingHost.Send);
        void Client(float now) => client.ClientTick(now, Generation, outgoingClient.Send);

        Client(50);
        Client(50.49f);
        Check(outgoingClient.Attempts.Count == 1, "failed request backs off for half a second");
        outgoingClient.Accept = true;
        Client(50.5f);
        Check(outgoingClient.Attempts.Count == 2, "request retries at half a second");
        Host(50.5f);
        outgoingClient.Deliver(host);
        Host(50.5f);
        state = Disabled;
        Host(50.99f);
        Check(outgoingHost.Attempts.Count == 1, "failed snapshot backs off even if the state changes");
        outgoingHost.Accept = true;
        Host(51);
        Check(outgoingHost.Attempts.Count == 2, "snapshot retries at half a second");
        outgoingHost.Deliver(client);
        Check(client.ClientSnapshot == Disabled, "snapshot retry sends newest state");

        outgoingClient.Accept = false;
        Client(51);
        outgoingClient.Last(KindAck, AckBytes);
        Client(51.49f);
        Check(outgoingClient.Attempts.Count == 3, "failed ack backs off for half a second");
        Client(51.5f);
        Check(outgoingClient.Attempts.Count == 4, "ack retries at half a second");
        outgoingClient.Accept = true;
        Client(1);
        Check(outgoingClient.Attempts.Count == 6 && outgoingClient.Attempts[^2].Kind == KindAck
            && outgoingClient.Attempts[^1].Kind == KindRequest, "client rollback resets ACK and request deadlines");
        Host(1);
        Check(outgoingHost.Attempts.Count == 3, "host rollback resets snapshot deadline");
    }

    private static void BindingAndReset()
    {
        var host = new Engine();
        var client = new Engine(5);
        var hostWire = new Wire();
        var clientWire = new Wire();
        host.HostTick(0, Generation, _ => Ready, hostWire.Send);
        client.ClientTick(0, Generation, clientWire.Send);
        var request = clientWire.Last(KindRequest, RequestBytes);
        host.Receive(0, Generation, KindRequest, request);
        host.Receive(PlayerOne, Generation + 1, KindRequest, request);
        host.Receive(PlayerOne, Generation, KindRequest, request.Concat(new byte[] { 0 }).ToArray());
        host.Receive(PlayerOne, Generation, KindRequest, new byte[] { ProtocolVersion, 0, 0, 0, 0 });
        host.HostTick(1, Generation, _ => Ready, hostWire.Send);
        Check(hostWire.Attempts.Count == 0, "host rejects unbound or malformed requests");
        client.Receive(PlayerOne, Generation, KindSnapshot, Encode(Ready, Nonce(request) + 1));
        client.Receive(PlayerOne, Generation, KindSnapshot, Encode(Ready, Nonce(request), 0));
        Check(client.ClientSnapshot == null, "client rejects wrong nonce and zero revision");

        clientWire.Deliver(host);
        host.HostTick(1, Generation, _ => Ready, hostWire.Send);
        hostWire.Deliver(client);
        Check(client.ClientSnapshot == Ready, "valid binding delivers snapshot");
        Check(!client.OnBindingInvalidated(0, Generation) && !client.OnBindingInvalidated(PlayerOne, Generation + 1)
            && client.ClientSnapshot == Ready, "unrelated invalidation leaves snapshot");
        Check(client.OnBindingInvalidated(PlayerOne, Generation) && client.ClientSnapshot == null,
            "current binding invalidation clears snapshot");

        client.ClientTick(2, 0, clientWire.Send);
        Check(clientWire.Attempts.Count == 1, "missing binding sends nothing");
        client.ClientTick(2, Generation, clientWire.Send);
        Check(Nonce(clientWire.Last(KindRequest, RequestBytes)) == Nonce(request) + 1, "new bind increments nonce");
        hostWire.Deliver(client);
        Check(client.ClientSnapshot == null, "prior session snapshot is rejected on new bind");

        Check(host.OnBindingInvalidated(PlayerOne, Generation), "host clears old binding");
        clientWire.Deliver(host);
        host.HostTick(2, Generation, _ => Ready, hostWire.Send);
        Check(hostWire.Attempts.Count == 1, "requests during host reset are ignored");
        clientWire.Deliver(host);
        host.HostTick(2, Generation, _ => Ready, hostWire.Send);
        hostWire.Deliver(client);
        Check(client.ClientSnapshot == Ready, "next session delivers");
        client.Reset();
        Check(client.ClientSnapshot == null, "explicit reset clears client state");
        client.ClientTick(3, Generation + 1, clientWire.Send);
        Check(Nonce(clientWire.Last(KindRequest, RequestBytes)) == Nonce(request) + 2, "explicit reset preserves nonce counter");
    }

    private static void NonceReplay()
    {
        var host = new Engine();
        var client = new Engine(uint.MaxValue);
        var hostWire = new Wire();
        var clientWire = new Wire();
        void Host(float now) => host.HostTick(now, Generation, _ => Ready, hostWire.Send);
        Host(0);
        client.ClientTick(0, Generation, clientWire.Send);
        var a = clientWire.Last(KindRequest, RequestBytes);
        clientWire.Deliver(host);
        Host(0);
        Check(Nonce(hostWire.Last(KindSnapshot, SnapshotBytes)) == uint.MaxValue, "host accepts initial nonce A");

        client.Reset();
        client.ClientTick(1, Generation, clientWire.Send);
        clientWire.Deliver(host);
        Host(1);
        Check(Nonce(hostWire.Last(KindSnapshot, SnapshotBytes)) == 1, "host accepts wrapped nonce B");
        hostWire.Deliver(client);
        client.ClientTick(1, Generation, clientWire.Send);
        clientWire.Deliver(host);

        host.Receive(PlayerOne, Generation, KindRequest, a);
        Host(4);
        Check(hostWire.Attempts.Count == 2, "A to B to A replay does not reopen snapshot");
    }
}
