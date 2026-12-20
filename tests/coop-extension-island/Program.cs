using System.Buffers.Binary;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.ExtensionIslandSync;

WireLayouts();
HandshakeAndRetries();
BindingAndLandChanges();
ChestReconciliation();
Console.WriteLine("PASS coop-extension-island (channel 13, wire validation, handshake/retries, scope changes, chest reconciliation)");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static ExtensionIslandSnapshot Greece(params ExtensionIslandChestState[] chests)
    => new(FlagActive | FlagHostOnExtensionLand | FlagSlot1Available | FlagCrossWorldMountsEnabled, 5, 11, chests);

static byte[] SnapshotPacket(ExtensionIslandSnapshot snapshot, uint nonce = 1, uint revision = 2)
{
    byte[] packet = new byte[snapshot.Bytes];
    EncodeSnapshot(packet, snapshot, nonce, revision);
    return packet;
}

static void WireLayouts()
{
    var hello = new byte[HelloBytes];
    EncodeHello(hello, 0x04030201, 0x08070605, 14);
    Check(hello.SequenceEqual(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 14, 0, 0, 0 })
        && TryDecodeHello(hello, out uint nonce, out int generation, out int land)
        && nonce == 0x04030201 && generation == 0x08070605 && land == 14, "hello layout");
    RejectLengths(hello, p => TryDecodeHello(p, out _, out _, out _));
    EncodeHello(hello, 0, 1, -1);
    Check(!TryDecodeHello(hello, out _, out _, out _), "zero hello nonce");
    EncodeHello(hello, 1, 0, -1);
    Check(!TryDecodeHello(hello, out _, out _, out _), "zero generation");
    EncodeHello(hello, 1, 1, 32);
    Check(!TryDecodeHello(hello, out _, out _, out _), "out-of-range hello land");

    var ack = new byte[AckBytes];
    EncodeAck(ack, 0x04030201, 0x08070605);
    Check(ack.SequenceEqual(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })
        && TryDecodeAck(ack, out nonce, out uint revision)
        && nonce == 0x04030201 && revision == 0x08070605, "ack layout");
    RejectLengths(ack, p => TryDecodeAck(p, out _, out _));
    EncodeAck(ack, 1, 0);
    Check(!TryDecodeAck(ack, out _, out _), "zero ack revision");

    var chests = Enumerable.Range(0, MaxChests)
        .Select(i => new ExtensionIslandChestState((short)(257 + i), (byte)i, (byte)(7 - i), -1.5f + i, 2.25f, i == 0)).ToArray();
    for (int count = 0; count <= MaxChests; count++)
    {
        var expected = Greece(chests[..count]);
        var packet = SnapshotPacket(expected);
        Check(packet.Length == 16 + count * 14 && packet[8] == 43 && packet[9] == 5 && packet[10] == 11
            && packet[11] == count && BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(12)) == 0
            && TryDecodeSnapshot(packet, out nonce, out revision, out var actual) && nonce == 1 && revision == 2
            && expected.SameMap(actual) && actual.Chests.SequenceEqual(expected.Chests), $"snapshot with {count} chests");
        RejectLengths(packet, IsSnapshot);
    }

    var max = SnapshotPacket(Greece(chests));
    Check(max.Length == 72 && max.Length <= CoopRpcTransport.MaxPayloadBytes
        && BinaryPrimitives.ReadInt16LittleEndian(max.AsSpan(16)) == 257 && max[18] == 0 && max[19] == 7
        && BinaryPrimitives.ReadSingleLittleEndian(max.AsSpan(20)) == -1.5f
        && BinaryPrimitives.ReadSingleLittleEndian(max.AsSpan(24)) == 2.25f
        && BinaryPrimitives.ReadUInt16LittleEndian(max.AsSpan(28)) == 1, "max snapshot layout");

    const byte channelId = CoopRpcTransport.ChannelExtensionIsland;
    Span<byte> frame = stackalloc byte[CoopRpcTransport.MaxFrameBytes];
    int length = CoopRpcTransport.WriteFrame(frame, channelId, KindSnapshot, max);
    Check(channelId == 13 && length == CoopRpcTransport.HeaderBytes + max.Length
        && CoopRpcTransport.PeekFrame(frame[..length], id => id == channelId, out byte channel, out byte kind) == length
        && channel == channelId && kind == KindSnapshot
        && frame[CoopRpcTransport.HeaderBytes..length].SequenceEqual(max), "channel 13 frame roundtrip");

    Reject(max, p => p[8] = 64, "unknown snapshot flags");
    Reject(max, p => p[9] = 7, "invalid biome");
    Reject(max, p => p[10] = 254, "land below -1");
    Reject(max, p => p[10] = 32, "land above 31");
    Reject(max, p => p[11] = 5, "too many chests");
    Reject(max, p => p[11] = 3, "chest count mismatch");
    Reject(max, p => BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(16), 0), "zero net ID");
    Reject(max, p => BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(16), -1), "negative net ID");
    Reject(max, p => p[18] = 4, "slot out of range");
    Reject(max, p => p[28] = 2, "unknown chest flags");
    Reject(max, p => BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(30), 257), "duplicate net ID");
    Reject(max, p => p[32] = 0, "duplicate slot");
    foreach (int offset in new[] { 20, 24 })
        foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            Reject(max, p => BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(offset), value), $"nonfinite coordinate {offset}");
    Check(IsSnapshot(SnapshotPacket(ExtensionIslandSnapshot.Empty)), "inactive sentinel");
    var reserved = max.ToArray();
    BinaryPrimitives.WriteInt32LittleEndian(reserved.AsSpan(12), 12345);
    Check(IsSnapshot(reserved), "accept scene epoch in reserved field");

    static bool IsSnapshot(byte[] p) => TryDecodeSnapshot(p, out _, out _, out _);
    static void Reject(byte[] original, Action<byte[]> corrupt, string message)
    {
        byte[] packet = original.ToArray();
        corrupt(packet);
        Check(!IsSnapshot(packet), message);
    }

    static void RejectLengths(byte[] packet, Func<byte[], bool> decode)
    {
        for (int i = 0; i < packet.Length; i++)
            Check(!decode(packet[..i]), $"accepts truncated length {i}/{packet.Length}");
        Check(!decode([.. packet, 0]), "accepts oversized packet");
    }
}

static void HandshakeAndRetries()
{
    var pair = new Peers();
    var first = Greece();
    var latest = first with { Flags = (byte)(first.Flags | FlagSlot2Available) };

    pair.HostTick(0, first);
    Check(pair.HostOut.Count == 0, "host waits for hello");
    pair.ClientTick(0, 11);
    pair.ClientOut.Clear(); // Lose initial hello.
    pair.ClientTick(RetrySeconds, 11);
    uint nonce = pair.DeliverHello();
    pair.HostTick(2, first);
    var initial = pair.TakeSnapshot(); // Lose initial snapshot.

    pair.HostTick(2.1f, latest);
    var updated = pair.TakeSnapshot(); // Lose newer revision before initial retry.
    Check(TryDecodeSnapshot(initial, out _, out uint initialRevision, out _), "initial host revision");
    Check(TryDecodeSnapshot(updated, out _, out uint latestRevision, out _) && latestRevision > initialRevision,
        "monotonic host revision");
    pair.HostTick(3, latest);
    Check(pair.HostOut.Count == 0, "retry was not throttled");
    pair.Host.Receive(PlayerOne, pair.HostGeneration, KindAck, Ack(nonce, initialRevision));
    pair.Host.Receive(PlayerOne, pair.HostGeneration, KindAck, Ack(nonce + 1, latestRevision));

    pair.HostTick(4.2f, latest);
    var retried = pair.TakeSnapshot();
    Check(retried.SequenceEqual(updated), "resend latest unacked snapshot");
    pair.Client.Receive(PlayerOne, pair.ClientGeneration, KindSnapshot, SnapshotPacket(first, nonce + 1, latestRevision + 1));
    Check(!pair.Client.ClientIsActiveForBiome(5), "drop wrong nonce");
    pair.DeliverSnapshot(retried);
    Check(pair.Client.ConsumeMapDirty() && !pair.Client.ConsumeMapDirty()
        && pair.Client.ClientChestsNeedReconcile && pair.Client.ClientIsSlotAvailable(5, 14), "publish latest snapshot once");
    pair.Client.MarkChestsReconciled();
    pair.DeliverSnapshot(initial);
    Check(!pair.Client.ConsumeMapDirty() && !pair.Client.ClientChestsNeedReconcile
        && pair.Client.ClientIsSlotAvailable(5, 14), "drop stale revision");

    pair.ClientTick(4.25f, 11);
    Check(pair.TakeAck().SequenceEqual(Ack(nonce, latestRevision)), "ack latest accepted revision");
    pair.DeliverHello();
    pair.HostTick(6.3f, latest);
    pair.DeliverSnapshot(pair.TakeSnapshot()); // Lose first ACK.
    pair.ClientTick(6.4f, 11);
    pair.Host.Receive(PlayerOne, pair.HostGeneration, KindAck, pair.TakeAck());
    pair.HostTick(8.5f, latest);
    Check(pair.HostOut.Count == 0 && !pair.Client.ClientChestsNeedReconcile, "duplicate re-ACK stops retry without republishing");
    pair.ClientTick(9.5f, 11);
    Check(pair.DeliverHello() == nonce, "keepalive retains nonce");
    pair.HostTick(9.5f, latest);
    Check(pair.HostOut.Count == 0, "keepalive does not restart an acknowledged stream");

    static byte[] Ack(uint nonce, uint revision)
    {
        byte[] bytes = new byte[AckBytes];
        EncodeAck(bytes, nonce, revision);
        return bytes;
    }
}

static void BindingAndLandChanges()
{
    var pair = new Peers();
    var greece = Greece();
    uint nonce = pair.Connect(greece, 11);
    Check(pair.Client.ClientIsActiveForBiome(5) && pair.Client.ClientIsSlotAvailable(5, 11)
        && pair.Client.ClientIsSlotAvailable(5, 13) && !pair.Client.ClientIsSlotAvailable(5, 14)
        && !pair.Client.ClientIsSlotAvailable(5, 12) && !pair.Client.ClientIsSlotAvailable(6, 7), "Greece flags and current land fallback");

    var egypt = new ExtensionIslandSnapshot(FlagActive | FlagHostOnExtensionLand | FlagSlot0Available | FlagSlot2Available,
        6, 8, []);
    pair.HostTick(1, egypt);
    byte[] switched = pair.TakeSnapshot();
    pair.DeliverSnapshot(switched);
    Check(pair.Client.ClientIsActiveForBiome(6) && !pair.Client.ClientIsActiveForBiome(5)
        && pair.Client.ClientIsSlotAvailable(6, 7) && pair.Client.ClientIsSlotAvailable(6, 8)
        && pair.Client.ClientIsSlotAvailable(6, 9) && !pair.Client.ClientIsSlotAvailable(6, 11)
        && !pair.Client.HasValidClientSnapshot(6, 7), "host biome/land switch and Egypt slot mapping");

    pair.Client.OnClientLandChanged();
    pair.ClientTick(1.1f, 8);
    Check(pair.DeliverHello() != nonce && !pair.Client.ClientIsActiveForBiome(6), "client land change invalidates old snapshot");
    pair.DeliverSnapshot(switched);
    Check(!pair.Client.HasValidClientSnapshot(6, 8), "old nonce rejected after client land change");
    pair.HostTick(1.1f, egypt);
    pair.DeliverSnapshot(pair.TakeSnapshot());
    Check(pair.Client.HasValidClientSnapshot(6, 8), "client land handshake");

    int previousGeneration = pair.ClientGeneration;
    pair.Client.OnBindingInvalidated(PlayerOne, previousGeneration);
    pair.ClientGeneration++;
    pair.HostGeneration++;
    pair.HostTick(1.2f, egypt);
    pair.ClientTick(1.2f, 8);
    pair.DeliverHello();
    pair.HostTick(1.2f, egypt);
    byte[] rebound = pair.TakeSnapshot();
    pair.Client.Receive(PlayerOne, previousGeneration, KindSnapshot, rebound);
    Check(!pair.Client.HasValidClientSnapshot(6, 8), "drop packet from retired binding");
    pair.DeliverSnapshot(rebound);
    Check(pair.Client.HasValidClientSnapshot(6, 8), "rebind restores scope");

    pair.HostGeneration++;
    pair.HostTick(6.3f, ExtensionIslandSnapshot.Empty);
    pair.ClientTick(6.3f, 8);
    pair.DeliverHello();
    pair.HostTick(6.3f, ExtensionIslandSnapshot.Empty);
    pair.DeliverSnapshot(pair.TakeSnapshot());
    Check(!pair.Client.ClientIsActiveForBiome(6), "host-only rebind publishes a newer inactive snapshot");

    pair.Client.Reset();
    pair.Host.Reset();
    Check(pair.Client.ConsumeMapDirty() && pair.Client.ClientChestsNeedReconcile
        && !pair.Client.ClientIsSlotAvailable(6, 8), "disconnect revokes state");
    pair.DeliverSnapshot(rebound);
    Check(!pair.Client.HasValidClientSnapshot(6, 8), "drop packet while disconnected");
}

static void ChestReconciliation()
{
    var pair = new Peers();
    ExtensionIslandChestState live = new(21, 0, 7, 1f, 2f, false);
    ExtensionIslandChestState empty = new(22, 1, 0, 5f, 2f, false);
    ExtensionIslandChestState triggered = new(23, 2, 7, 9f, 2f, true);
    pair.Connect(Greece(live, empty, triggered), 11);
    var entries = pair.Client.ClientSceneChests(5, 11);
    Check(entries.ToArray().Where(chest => chest.CanSpawn).Select(chest => chest.NetId).SequenceEqual(new short[] { 21 }),
        "spawn only untriggered nonempty chests");
    Check(pair.Client.ClientSceneChests(5, 13).IsEmpty && pair.Client.ClientSceneChests(6, 11).IsEmpty,
        "no chest state in a different land or biome");

    pair.HostTick(0.1f, Greece(live with { Triggered = true, Amount = 0 }));
    pair.DeliverSnapshot(pair.TakeSnapshot());
    entries = pair.Client.ClientSceneChests(5, 11);
    Check(ExtensionIslandSnapshot.ContainsChest(entries, 21) && !entries[0].CanSpawn
        && !ExtensionIslandSnapshot.ContainsChest(entries, 22), "retain triggered mirror, retire absent IDs");
    pair.HostTick(0.2f, Greece());
    pair.DeliverSnapshot(pair.TakeSnapshot());
    Check(!ExtensionIslandSnapshot.ContainsChest(pair.Client.ClientSceneChests(5, 11), 21), "retire mirror after removal");
}

sealed class Peers
{
    internal readonly ExtensionIslandSync Host = new();
    internal readonly ExtensionIslandSync Client = new(() => 73);
    internal readonly List<(byte Kind, byte[] Packet)> HostOut = [];
    internal readonly List<(byte Kind, byte[] Packet)> ClientOut = [];
    internal int HostGeneration = 7, ClientGeneration = 12;

    internal void HostTick(float now, ExtensionIslandSnapshot snapshot) =>
        Host.HostTick(now, true, HostGeneration, snapshot, (kind, packet) =>
        {
            HostOut.Add((kind, packet.ToArray()));
            return true;
        });

    internal void ClientTick(float now, int land) =>
        Client.ClientTick(now, true, ClientGeneration, land, (kind, packet) =>
        {
            ClientOut.Add((kind, packet.ToArray()));
            return true;
        });

    internal uint Connect(ExtensionIslandSnapshot snapshot, int clientLand)
    {
        HostTick(0, snapshot);
        ClientTick(0, clientLand);
        uint nonce = DeliverHello();
        HostTick(0, snapshot);
        DeliverSnapshot(TakeSnapshot());
        return nonce;
    }

    internal byte[] TakeSnapshot() => Take(HostOut, KindSnapshot);
    internal byte[] TakeAck() => Take(ClientOut, KindAck);

    internal uint DeliverHello()
    {
        byte[] hello = Take(ClientOut, KindHello);
        if (!TryDecodeHello(hello, out uint nonce, out int generation, out _) || generation != ClientGeneration)
            throw new InvalidOperationException("invalid client hello");
        Host.Receive(PlayerOne, HostGeneration, KindHello, hello);
        return nonce;
    }

    internal void DeliverSnapshot(byte[] packet) => Client.Receive(PlayerOne, ClientGeneration, KindSnapshot, packet);

    private static byte[] Take(List<(byte Kind, byte[] Packet)> sent, byte kind)
    {
        int index = sent.FindIndex(message => message.Kind == kind);
        if (index < 0) throw new InvalidOperationException($"missing packet kind {kind}");
        byte[] packet = sent[index].Packet;
        sent.RemoveAt(index);
        return packet;
    }
}
