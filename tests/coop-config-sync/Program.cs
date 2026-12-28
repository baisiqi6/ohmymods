using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using KingdomEnhancedMod;
using UnityEngine;
using static KingdomEnhancedMod.CoopConfigSync;

Action[] tests =
{
    FrameRoundTrip, RejectInvalidFrames, NativeTransport, SchemaAndPayload, RejectInvalidPayload,
    Reassembly, SchemaMismatch, RetriesAndReset, LiveUpdateRecovery,
    MemoryOnlyActiveProfile, MemoryOnlyGlobal, UnprofiledOnlineClient, RefreshStorageRetiresDetachedBindings,
};
int failed = 0;
foreach (var test in tests)
{
    try
    {
        test();
        Console.WriteLine("PASS " + test.Method.Name.Replace("<<Main>$>g__", "").Split('|')[0]);
    }
    catch (Exception e)
    {
        Console.Error.WriteLine($"FAIL {test.Method.Name} {e}");
        failed++;
    }
}
Console.WriteLine($"total: passed={tests.Length - failed} failed={failed}");
return failed == 0 ? 0 : 1;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static byte[] Frame(byte channel, byte kind, byte[] payload)
{
    var frame = new byte[CoopRpcTransport.HeaderBytes + payload.Length];
    Check(CoopRpcTransport.WriteFrame(frame, channel, kind, payload) == frame.Length, "frame encode");
    return frame;
}

static void FrameRoundTrip()
{
    foreach (int size in new[] { 0, 1, 192 })
    {
        var payload = Enumerable.Range(0, size).Select(i => (byte)i).ToArray();
        byte[] bytes = Frame(1, 9, payload);
        Check(bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 75, 69, 77, 49 }), "KEM1");
        int consumed = CoopRpcTransport.PeekFrame(bytes.Concat(new byte[] { 7 }).ToArray(),
            channel => channel == 1, out byte channel, out byte kind);
        Check(channel == 1 && kind == 9 && consumed == 9 + size, "round trip header and exact cursor");
        Check(payload.AsSpan().SequenceEqual(bytes.AsSpan(9)), "round trip payload");
    }
}

static IEnumerable<byte[]> InvalidFrames(byte channel)
{
    byte[] valid = Frame(channel, 9, new byte[] { 12, 34 });
    yield return valid[..8];
    yield return valid[..^1];
    foreach ((int offset, byte value) in new (int, byte)[] { (0, 0), (4, 2), (7, 193), (5, 255) })
    {
        var invalid = (byte[])valid.Clone();
        invalid[offset] = value;
        yield return invalid;
    }
}

static void RejectInvalidFrames()
{
    foreach (byte[] invalid in InvalidFrames(1))
        Check(CoopRpcTransport.PeekFrame(invalid, channel => channel == 1, out _, out _) == 0, "invalid frame consumed");
    Check(CoopRpcTransport.WriteFrame(new byte[202], 1, 1, new byte[193]) == 0, "oversize write");
}

static void Hook(string name, params object[] args)
{
    var patch = typeof(CoopRpcTransport).GetNestedType(name, BindingFlags.NonPublic);
    patch.GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
}

static void NativeTransport()
{
    const byte channel = CoopRpcTransport.ChannelCrossWorldMounts;
    var owner = new GameObject("player");
    owner.AssignInstanceId(12);
    Player player = owner.AddComponent<Player>();
    player.parentHeaderRef = new CRPCHeader { Pointer = (IntPtr)12 };
    CRPCHeader header = player.parentHeaderRef;
    header.RemoteMethodList.Add(new NetworkPostbox.DynAction(() => { }));
    Managers.Inst = new Managers { kingdom = new Kingdom { playerOne = player } };
    int received = 0, retired = 0, resets = 0;
    CoopRpcTransport.RegisterChannel(channel, (id, generation, kind, payload) =>
    {
        Check(id == 0 && generation > 0 && kind == 9 && payload.SequenceEqual(new byte[] { 12, 34 }), "dispatch");
        received++;
        CoopRpcTransport.Enqueue(id, channel, kind, payload);
        CoopRpcTransport.Tick();
        Check(header.Sent.Count == 0, "callback must defer sends");
    }, (id, generation) => retired = generation, () => resets++);

    Hook("RegisterComponentsPatch", header, new GameObject("other"), true);
    Hook("RegisterComponentsPatch", header, owner, false);
    Check(header.RemoteMethodList.Count == 1, "only successful player registration appends");
    Hook("RegisterComponentsPatch", header, owner, true);
    Hook("RegisterComponentsPatch", header, owner, true);
    Check(header.RemoteMethodList.Count == 2 && CoopRpcTransport.TryGetBindingGeneration(0, out _), "one tail slot");
    CoopRpcTransport.TryGetBindingGeneration(0, out int generation);

    NetworkBigBoss.IsOnline = NetworkBigBoss.HasWorldAuth = NetworkBigBoss.IsClientPresent = true;
    NetworkBigBoss.HasClientCaughtUp = true;
    foreach (byte[] invalid in InvalidFrames(channel))
    {
        ByteBuffer.Feed(new byte[] { 255 }.Concat(invalid).ToArray(), 1);
        header.RemoteMethodList[1].Invoke();
        Check(ByteBuffer.PollIndex() == 1 && received == 0, "invalid native cursor");
    }
    ByteBuffer.Feed(new byte[] { 255 }.Concat(Frame(channel, 9, new byte[] { 12, 34 })).ToArray(), 1);
    header.RemoteMethodList[1].Invoke();
    Check(received == 1 && ByteBuffer.PollIndex() == 12 && header.Sent.Count == 0, "native peek and deferred send");

    NetworkBigBoss.HasClientCaughtUp = false;
    CoopRpcTransport.Tick();
    Check(header.Sent.Count == 0, "catch-up gate");
    NetworkBigBoss.HasClientCaughtUp = true;
    for (int i = 0; i < 130; i++)
        Check(CoopRpcTransport.Enqueue(0, channel, 9, new byte[] { (byte)i }), "enqueue");
    CoopRpcTransport.Tick();
    Check(header.Sent.Count == 8, "per-frame send budget");
    for (int i = 0; i < 16; i++) CoopRpcTransport.Tick();
    Check(header.Sent.Count == 128 && header.Sent.Select(p => p.Bytes[9]).SequenceEqual(
        Enumerable.Range(2, 128).Select(i => (byte)i)) && header.Sent.All(p => p.Slot == 1), "128-frame drop-oldest FIFO");

    CoopRpcTransport.Enqueue(0, channel, 9, new byte[] { 0 });
    player.parentHeaderRef = new CRPCHeader();
    CoopRpcTransport.Tick();
    Check(header.Sent.Count == 128, "parent mismatch must suppress send");
    player.parentHeaderRef = header;
    CoopRpcTransport.Enqueue(0, channel, 9, new byte[] { 0 });
    Hook("ClientDisconnectPatch");
    CoopRpcTransport.Tick();
    Check(resets == 1 && retired == 0 && header.Sent.Count == 128, "disconnect drops queued packets, keeps native slot");
    Hook("RegisterComponentsPatch", header, owner, true);
    Check(header.RemoteMethodList.Count == 2, "disconnect must not append duplicate slot");

    CoopRpcTransport.Enqueue(0, channel, 9, new byte[] { 0 });
    header.RemoteMethodList[1] = new NetworkPostbox.DynAction(() => { });
    CoopRpcTransport.Tick();
    Check(header.Sent.Count == 128, "replaced delegate must suppress send");
    header.Flush();
    Hook("HeaderFlushPatch", header);
    Check(retired == generation && !CoopRpcTransport.TryGetBindingGeneration(0, out _), "flush retires generation");
    Hook("RegisterComponentsPatch", header, owner, true);
    Check(header.RemoteMethodList.Count == 1 && CoopRpcTransport.TryGetBindingGeneration(0, out var next)
        && next != generation, "registration after native flush");
    header.Flush();
    Hook("HeaderFlushPatch", header);
    NetworkBigBoss.IsOnline = false;
    CoopRpcTransport.Tick();
    Managers.Inst = null;
}

static void RefreshStorageRetiresDetachedBindings()
{
    var postbox = new NetworkPostbox();
    var first = new GameObject("first");
    var second = new GameObject("second");
    first.AssignInstanceId(31);
    second.AssignInstanceId(32);
    var playerOne = first.AddComponent<Player>();
    var playerTwo = second.AddComponent<Player>();
    playerTwo.playerId = 1;
    var detached = playerOne.parentHeaderRef = new CRPCHeader { Pointer = (IntPtr)31 };
    var live = playerTwo.parentHeaderRef = new CRPCHeader { Pointer = (IntPtr)32 };
    NetworkPostbox.Instance = postbox;
    Managers.Inst = new Managers { kingdom = new Kingdom { playerOne = playerOne, playerTwo = playerTwo } };
    postbox.Headers.Add(first, detached);
    postbox.Headers.Add(second, new CRPCHeader { Pointer = live.Pointer });
    Hook("RegisterComponentsPatch", detached, first, true);
    Hook("RegisterComponentsPatch", live, second, true);
    try
    {
        var bindings = (System.Collections.IDictionary)typeof(CoopRpcTransport)
            .GetField("BindingsByHeader", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        object binding = bindings[detached.Pointer];
        object Root(string field) => binding.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(binding);
        Hook("ClientDisconnectPatch");
        Check(detached.RemoteMethodList.Count == 1 && live.RemoteMethodList.Count == 1
            && ReferenceEquals(bindings[detached.Pointer], binding), "disconnect leaves native slots rooted");
        Check(ReferenceEquals(Root("Owner"), first) && Root("Managed") != null && Root("Native") != null,
            "binding roots before detachment");

        postbox.Headers[first] = new CRPCHeader { Pointer = (IntPtr)33 };
        postbox.RefreshStorage();
        Hook("RefreshStoragePatch");
        Check(!bindings.Contains(detached.Pointer) && !CoopRpcTransport.TryGetBindingGeneration(0, out _)
            && Root("Owner") == null && Root("Managed") == null && Root("Native") == null, "detached binding releases roots");
        Check(bindings.Contains(live.Pointer) && live.RemoteMethodList.Count == 1
            && CoopRpcTransport.TryGetBindingGeneration(1, out _), "same native header stays usable");
        postbox.Headers.Remove(second);
        postbox.RefreshStorage();
        Hook("RefreshStoragePatch");
        Check(!bindings.Contains(live.Pointer) && !CoopRpcTransport.TryGetBindingGeneration(1, out _),
            "missing registration detaches the remaining binding");
        Hook("HeaderFlushPatch", new object[] { null });
    }
    finally
    {
        detached.Flush();
        live.Flush();
        Hook("HeaderFlushPatch", detached);
        Hook("HeaderFlushPatch", live);
        Managers.Inst = null;
        NetworkPostbox.Instance = null;
    }
}

static CoopSyncPayload Sample(int biome = WorldConfigProfiles.GreeceBiomeIndex)
{
    object snapshot = new WorldConfigSnapshot();
    foreach (var property in typeof(WorldConfigSnapshot).GetProperties())
    {
        object value = property.PropertyType == typeof(bool) ? true :
            property.PropertyType == typeof(int) ? (object)2 : 1.25f;
        property.SetValue(snapshot, value);
    }
    var profile = (WorldConfigSnapshot)snapshot;
    profile.ThorLightningStrikeCount = 20;
    profile.ArtemisBowArrowCount = 30;
    profile.MetroOutpostEnabled = true;
    profile.AutoRestockPikemenLeftTarget = 12;
    profile.AutoRestockPikemenRightTarget = 19;
    profile.AutoRestockJavelinThrowersTarget = 24;
    return new CoopSyncPayload
    {
        BiomeIndex = biome,
        Snapshot = WorldConfigPresets.SanitizeForBiome(profile, biome),
        NonNorseWorkerSpeedEnabled = true,
        NorsePeasantSpeedEnabled = true,
        BottomlessPurseEnabled = true,
    };
}

static byte[] Encode(CoopSyncPayload payload)
{
    byte[] bytes = new byte[SnapshotBytes];
    Check(TryEncode(payload, bytes), "snapshot encode");
    return bytes;
}

static void SchemaAndPayload()
{
    Check(LocalSchemaHash == 0xC1B0D23Fu && SnapshotBytes == 267, "schema hash/size changed");
    foreach (int biome in new[] { WorldConfigProfiles.GreeceBiomeIndex, WorldConfigProfiles.EgyptBiomeIndex })
    {
        var sample = Sample(biome);
        byte[] bytes = Encode(sample);
        Check(bytes[228] == 1 && BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(229)) == 2,
            "Greed Hurler settings are appended to the snapshot");
        Check(bytes[261] == 1, "metro outpost appended and enabled");
        Check(bytes[262] == 1 && BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(263)) == 2, "citizen hall restock settings appended");
        Check(bytes[233] == 1 && bytes[234] == 1 && bytes[235] == 1 && bytes[236] == 1 && bytes[237] == 1, "unified enemy and teleporter network tail fields");
        Check(TryDecode(bytes, out var boostDecoded) && boostDecoded.Snapshot.ArtefactBoostEnabled
            && boostDecoded.Snapshot.ThorLightningStrikeCount == 20 && boostDecoded.Snapshot.ArtemisBowArrowCount == 30
            && boostDecoded.Snapshot.AutoRestockPikemenEnabled && boostDecoded.Snapshot.AutoRestockPikemenLeftTarget == 12
            && boostDecoded.Snapshot.AutoRestockPikemenRightTarget == 19
            && boostDecoded.Snapshot.AutoRestockJavelinThrowersEnabled == (biome == WorldConfigProfiles.EgyptBiomeIndex)
            && boostDecoded.Snapshot.AutoRestockJavelinThrowersTarget == 24, "boost and restock field round trip");
        var disabled = sample;
        disabled.Snapshot.UnifiedBiomeEnemiesEnabled = false;
        disabled.Snapshot.TeleporterNetworkEnabled = false;
        disabled.Snapshot.CitizenSettlementEnabled = false;
        disabled.Snapshot.ForeignMercenariesEnabled = false;
        disabled.Snapshot.TradingPostCaravanEnabled = false;
        disabled.Snapshot.MetroOutpostEnabled = false;
        Check(TryDecode(Encode(disabled), out var disabledDecoded)
            && !disabledDecoded.Snapshot.UnifiedBiomeEnemiesEnabled && !disabledDecoded.Snapshot.TeleporterNetworkEnabled && !disabledDecoded.Snapshot.CitizenSettlementEnabled && !disabledDecoded.Snapshot.ForeignMercenariesEnabled && !disabledDecoded.Snapshot.TradingPostCaravanEnabled && !disabledDecoded.Snapshot.MetroOutpostEnabled, "unified enemy and teleporter network disable round trip");
        var expected = sample;
        expected.Snapshot.ShowCalendarHud = expected.Snapshot.ShowPopulationHud = expected.Snapshot.IslandMapEnabled = false;
        Check(bytes.SequenceEqual(Encode(expected)), "HUD flags leaked to wire");
        Check(TryDecode(bytes, out var actual) && actual.Equals(expected), "snapshot gameplay fields or global toggles differ");
    }
}

static void RejectInvalidPayload()
{
    var sample = Sample();
    var valid = Encode(sample);
    Check(!TryDecode(valid[..^1], out _) && !TryDecode(valid.Concat(new byte[] { 0 }).ToArray(), out _), "strict payload length");
    foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        byte[] invalid = (byte[])valid.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(11), BitConverter.SingleToInt32Bits(value));
        Check(!TryDecode(invalid, out _), "non-finite speed decoded");
        var bad = sample;
        bad.Snapshot.SpeedMultiplier = value;
        Check(!TryEncode(bad, new byte[SnapshotBytes]), "non-finite speed encoded");
    }
    var invalidBiome = (byte[])valid.Clone();
    BinaryPrimitives.WriteInt32LittleEndian(invalidBiome, 500);
    Check(!TryDecode(invalidBiome, out _), "invalid biome");
    sample.Snapshot.MapSizeMultiplier = 90;
    sample.Snapshot.NativeGemChestBonus = -1;
    Check(TryDecode(Encode(sample), out var clean) && clean.Snapshot.MapSizeMultiplier == 5f
          && clean.Snapshot.NativeGemChestBonus == 0, "sanitize numeric ranges");
    sample.Snapshot.AutoRestockCitizenHallsTarget = 9;
    sample.Snapshot.AutoRestockPapyrusScrollsTarget = 10;
    sample.Snapshot.AutoRestockForgeSwordsTarget = 10;
    sample.Snapshot.AutoRestockFireTowerAmmoTarget = 200;
    sample.Snapshot.AutoRestockFireTowerAmmoLeftTarget = 15;
    sample.Snapshot.AutoRestockFireTowerAmmoRightTarget = 15;
    Check(TryDecode(Encode(sample), out clean)
          && clean.Snapshot.AutoRestockCitizenHallsTarget == 6
          && clean.Snapshot.AutoRestockPapyrusScrollsTarget == 4
          && clean.Snapshot.AutoRestockForgeSwordsTarget == 4
          && clean.Snapshot.AutoRestockFireTowerAmmoTarget == 12
          && clean.Snapshot.AutoRestockFireTowerAmmoLeftTarget == 12
          && clean.Snapshot.AutoRestockFireTowerAmmoRightTarget == 12, "sanitize legacy restock caps");
}

static void Deliver(Endpoint peer, Packet packet)
    => peer.Core.Receive(0, peer.Generation, packet.Kind, packet.Bytes);

static uint Revision(Packet packet) => BinaryPrimitives.ReadUInt32LittleEndian(packet.Bytes.AsSpan(8));
static long Nonce(Packet packet) => BinaryPrimitives.ReadInt64LittleEndian(packet.Bytes);
static Packet Change(Packet packet, Action<byte[]> change)
{
    byte[] bytes = (byte[])packet.Bytes.Clone();
    change(bytes);
    return new Packet(packet.Kind, bytes);
}

static void Reassembly()
{
    var host = new Endpoint(host: true, Sample());
    var client = new Endpoint(host: false, default);
    host.Tick(0);
    client.Tick(0);
    var request = client.Take(KindRequest).Single();
    Deliver(host, request);
    var chunks = host.Take(KindSnapshotChunk);
    Check(chunks.Length == 2 && chunks[0].Bytes.Length == 192 && chunks[1].Bytes.Length == 115, "chunk split");
    Deliver(client, Change(chunks[1], b => b[0] ^= 1));
    Deliver(client, Change(chunks[1], b => b[12] ^= 1));
    Deliver(client, Change(chunks[1], b => b[16] ^= 1));
    Deliver(client, Change(chunks[1], b => b[19] = 25));
    Deliver(client, chunks[0]);
    Check(client.Applies == 0, "foreign nonce, schema or metadata did not complete");
    Deliver(client, Change(chunks[0], b => b[CoopConfigSync.ChunkHeaderBytes] = 255));
    Deliver(client, chunks[0]);
    Deliver(client, chunks[1]);
    Check(client.Applies == 1 && client.Applied.Snapshot.Equals(SnapshotOnWire(host.State)), "conflicting duplicate ignored");
    var ack = client.Take(KindAck).Single();
    Check(Nonce(ack) == Nonce(request) && Revision(ack) == Revision(chunks[0])
        && BinaryPrimitives.ReadUInt32LittleEndian(ack.Bytes.AsSpan(12)) == LocalSchemaHash, "ACK contents");
    Deliver(host, ack);
    Deliver(host, request);
    Check(host.Outbound.Count == 0, "acknowledged snapshot");

    host.State.Snapshot.ShowCalendarHud = !host.State.Snapshot.ShowCalendarHud;
    host.Core.NotifyHostConfigChanged();
    host.Tick(1);
    Check(host.Outbound.Count == 0, "HUD-only edit sent a snapshot");
    host.State.Snapshot.NativeGemChestBonus = 9;
    host.State.Snapshot.UnifiedBiomeEnemiesEnabled = false;
    host.State.Snapshot.TeleporterNetworkEnabled = false;
    host.State.Snapshot.TradingPostCaravanEnabled = false;
    host.Core.NotifyHostConfigChanged();
    host.Tick(2);
    var newer = host.Take(KindSnapshotChunk);
    Check(Revision(newer[0]) > Revision(chunks[0]) && Nonce(newer[0]) == Nonce(request), "live revision and nonce");
    Deliver(client, newer[1]);
    Deliver(client, newer[1]);
    Deliver(client, chunks[0]);
    Check(client.Applies == 1, "old chunk mixed with new assembly");
    Deliver(client, newer[0]);
    foreach (var chunk in chunks) Deliver(client, chunk);
    Check(client.Applies == 2 && client.Applied.Snapshot.NativeGemChestBonus == 9
        && !client.Applied.Snapshot.UnifiedBiomeEnemiesEnabled && !client.Applied.Snapshot.TeleporterNetworkEnabled && !client.Applied.Snapshot.TradingPostCaravanEnabled
        && Revision(client.Take(KindAck).Single()) == Revision(newer[0]), "out-of-order live update or stale revision");
}

static WorldConfigSnapshot SnapshotOnWire(CoopSyncPayload payload)
{
    Check(TryDecode(Encode(payload), out var decoded), "fixture wire snapshot");
    return decoded.Snapshot;
}

static void SchemaMismatch()
{
    var host = new Endpoint(host: true, Sample());
    var client = new Endpoint(host: false, default);
    host.Tick(0);
    client.Tick(0);
    var request = Change(client.Take(KindRequest).Single(), b => b[8] ^= 1);
    Deliver(host, request);
    var mismatch = host.Take(KindMismatch).Single();
    Check(mismatch.Bytes.Length == 16 && Nonce(mismatch) == Nonce(request)
        && BinaryPrimitives.ReadUInt32LittleEndian(mismatch.Bytes.AsSpan(8)) == LocalSchemaHash
        && BinaryPrimitives.ReadUInt16LittleEndian(mismatch.Bytes.AsSpan(12)) == CoopRpcTransport.ProtocolVersion
        && BinaryPrimitives.ReadUInt16LittleEndian(mismatch.Bytes.AsSpan(14)) == 0, "mismatch payload");
    Deliver(client, mismatch);
    Check(client.Applies == 0 && client.Outbound.Count == 0, "mismatch applied/ACKed");
    host.Core.NotifyHostConfigChanged();
    host.Tick(2);
    Check(host.Outbound.Count == 0, "mismatch activated host push");
}

static void RetriesAndReset()
{
    var client = new Endpoint(host: false, default);
    client.Tick(0);
    var first = client.Take(KindRequest).Single();
    client.Tick(1.99f);
    Check(client.Outbound.Count == 0 && Nonce(first) != 0, "request throttle and nonce");
    client.Tick(2);
    Check(first.Bytes.SequenceEqual(client.Take(KindRequest).Single().Bytes), "retry keeps nonce");
    client.Core.OnBindingInvalidated(1, client.Generation);
    client.Tick(2.1f);
    Check(client.Outbound.Count == 0, "player two must not reset player one");
    client.Core.OnBindingInvalidated(0, client.Generation);
    client.Generation++;
    client.Tick(2.2f);
    var next = client.Take(KindRequest).Single();
    Check(Nonce(next) != Nonce(first), "new binding needs new nonce");
    client.Core.OnSessionReset();
    client.Tick(2.3f);
    Check(Nonce(client.Take(KindRequest).Single()) != Nonce(next), "same binding in new session needs new nonce");
}

static void LiveUpdateRecovery()
{
    var host = new Endpoint(host: true, Sample());
    var client = new Endpoint(host: false, default);
    var previousClient = new Endpoint(host: false, default);
    host.Tick(0);
    client.Tick(0);
    previousClient.Tick(0);
    Deliver(host, client.Take(KindRequest).Single());
    foreach (var chunk in host.Take(KindSnapshotChunk)) Deliver(client, chunk);
    var firstAck = client.Take(KindAck).Single();
    Check(Revision(firstAck) == 1, "initial revision");
    Deliver(host, firstAck);

    host.State.Snapshot.NativeGemChestBonus = 9;
    host.Core.NotifyHostConfigChanged();
    host.Tick(1);
    var update = host.Take(KindSnapshotChunk);
    Check(update.Length == 2 && update.All(chunk => Revision(chunk) == 2), "second revision");
    Deliver(client, update[0]);
    Check(client.Applies == 1 && client.Outbound.Count == 0, "incomplete update left revision one active");
    client.Tick(4.99f);
    Check(client.Outbound.Count == 0, "five-second keepalive throttle");
    client.Tick(5);
    Deliver(host, client.Take(KindRequest).Single());
    var retry = host.Take(KindSnapshotChunk);
    Check(retry.Length == 2 && retry.All(chunk => Revision(chunk) == 2), "re-send the same revision");
    foreach (var chunk in retry) Deliver(client, chunk);
    var secondAck = client.Take(KindAck).Single();
    Check(client.Applies == 2 && client.Applied.Snapshot.NativeGemChestBonus == 9 && Revision(secondAck) == 2,
        "client completes and ACKs the dropped live update");
    Deliver(host, secondAck);

    var staleRequest = previousClient.Take(KindRequest).Single();
    Deliver(host, staleRequest);
    var staleChunks = host.Take(KindSnapshotChunk);
    Check(staleChunks.Length == 2 && staleChunks.All(chunk => Nonce(chunk) == Nonce(staleRequest)),
        "delayed request temporarily replaces the active nonce");
    foreach (var chunk in staleChunks) Deliver(client, chunk);
    Check(client.Outbound.Count == 0, "client ignores packets for the old nonce");
    client.Tick(10);
    Deliver(host, client.Take(KindRequest).Single());
    var restored = host.Take(KindSnapshotChunk);
    Check(restored.Length == 2 && restored.All(chunk => Nonce(chunk) == Nonce(secondAck) && Revision(chunk) == 2),
        "live keepalive restores the active nonce");
    foreach (var chunk in restored) Deliver(client, chunk);
    Deliver(host, client.Take(KindAck).Single());
    client.Tick(15);
    Deliver(host, client.Take(KindRequest).Single());
    Check(client.Applies == 2 && host.Outbound.Count == 0, "re-ACK restores suppression without reapplying");
}

static void MemoryOnlyActiveProfile() => MemoryOnly(activeWorld: true);
static void MemoryOnlyGlobal() => MemoryOnly(activeWorld: false);

static void MemoryOnly(bool activeWorld)
{
    string root = Directory.CreateTempSubdirectory("coop-sync-").FullName;
    try
    {
        BepInEx.Paths.ConfigPath = root;
        BiomeHolder.Inst = new BiomeHolder { BiomeIndex = WorldConfigProfiles.ClassicBiomeIndex };
        string cfgPath = Path.Combine(root, "settings.cfg");
        string profilesPath = Path.Combine(root, "KingdomEnhancedMod", "world-profiles.v1.json");
        var config = new ConfigFile(cfgPath);
        ModConfig.Bind(config);
        config.Save();
        WorldConfigProfiles.Initialize(config);
        ProgramDirector.MainScene = activeWorld;
        WorldConfigProfiles.Tick();
        ModConfig.NativeGemChestBonus.Value = 5;
        ModConfig.UnifiedBiomeEnemiesEnabled.Value = true;
        ModConfig.TeleporterNetworkEnabled.Value = false;
        ModConfig.TradingPostCaravanEnabled.Value = false;
        ModConfig.MetroOutpostEnabled.Value = false;
        ModConfig.Enabled.Value = false;
        ModConfig.ShowCalendarHud.Value = true;
        ModConfig.ShowPopulationHud.Value = false;
        ModConfig.IslandMapEnabled.Value = true;
        ModConfig.NorsePeasantSpeedEnabled.Value = false;
        ModConfig.NonNorseWorkerSpeedEnabled.Value = false;
        ModConfig.BottomlessPurseEnabled.Value = false;
        int saves = ConfigFile.Saves;
        byte[] cfg = File.ReadAllBytes(cfgPath);
        byte[] json = File.Exists(profilesPath) ? File.ReadAllBytes(profilesPath) : null;
        var original = default(CoopSyncPayload);
        var jsonWriteTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        if (activeWorld)
        {
            Check(WorldConfigProfiles.TryCaptureHostSyncState(out original), "capture local profile");
            File.SetLastWriteTimeUtc(profilesPath, jsonWriteTime);
        }

        var host = new Endpoint(host: true, Sample());
        var client = new Endpoint(host: false, default, realisticConfig: true);
        host.Tick(0);
        client.Tick(0);
        Deliver(host, client.Take(KindRequest).Single());
        foreach (var chunk in host.Take(KindSnapshotChunk)) Deliver(client, chunk);
        Deliver(host, client.Take(KindAck).Single());
        Check(ModConfig.ArtefactBoostEnabled.Value && ModConfig.ThorLightningStrikeCount.Value == 20
            && ModConfig.ArtemisBowArrowCount.Value == 30 && ModConfig.AutoRestockPikemenEnabled.Value
            && ModConfig.AutoRestockPikemenLeftTarget.Value == 12 && ModConfig.AutoRestockPikemenRightTarget.Value == 19
            && !ModConfig.AutoRestockJavelinThrowersEnabled.Value && ModConfig.AutoRestockJavelinThrowersTarget.Value == 24,
            "host boost and restock values applied on client");
        Check(WorldConfigProfiles.HasHostOverride && WorldConfigProfiles.IsGreeceActive
            && WorldConfigProfiles.HostOverrideBiome == WorldConfigProfiles.GreeceBiomeIndex
            && WorldConfigProfiles.PanelSubtitleText == "当前世界配置：希腊（主机同步 · 只读）"
            && ModConfig.Enabled.Value && ModConfig.NativeGemChestBonus.Value == 2
            && ModConfig.BottomlessPurseEnabled.Value && ModConfig.NonNorseWorkerSpeedEnabled.Value
            && ModConfig.NorsePeasantSpeedEnabled.Value && ModConfig.UnifiedBiomeEnemiesEnabled.Value
            && ModConfig.TeleporterNetworkEnabled.Value && ModConfig.TradingPostCaravanEnabled.Value && ModConfig.MetroOutpostEnabled.Value, "real override values");
        Check(ModConfig.ShowCalendarHud.Value && !ModConfig.ShowPopulationHud.Value && ModConfig.IslandMapEnabled.Value
            && !config.SaveOnConfigSet, "preserve local HUD and suppress autosave");

        ModConfig.TeleporterNetworkEnabled.Value = false;
        Check(ModConfig.TeleporterNetworkEnabled.Value, "teleporter network edit immediately reverted");
        ModConfig.TradingPostCaravanEnabled.Value = false;
        Check(ModConfig.TradingPostCaravanEnabled.Value, "trading post edit immediately reverted");
        ModConfig.MetroOutpostEnabled.Value = false;
        Check(ModConfig.MetroOutpostEnabled.Value, "metro outpost edit immediately reverted");
        ModConfig.NativeGemChestBonus.Value = 10;
        Check(ModConfig.NativeGemChestBonus.Value == 2, "profile edit immediately reverted");
        ModConfig.BottomlessPurseEnabled.Value = false;
        Check(ModConfig.BottomlessPurseEnabled.Value, "synced global edit immediately reverted");
        bool diagnostics = !ModConfig.WallSpotDiagnostics.Value;
        ModConfig.WallSpotDiagnostics.Value = diagnostics;
        ModConfig.ShowCalendarHud.Value = false;
        ModConfig.ShowPopulationHud.Value = true;
        ModConfig.IslandMapEnabled.Value = false;
        Check(ModConfig.WallSpotDiagnostics.Value == diagnostics && !ModConfig.ShowCalendarHud.Value
            && ModConfig.ShowPopulationHud.Value && !ModConfig.IslandMapEnabled.Value, "local controls stay editable");
        BiomeHolder.Inst.BiomeIndex = WorldConfigProfiles.EgyptBiomeIndex;
        WorldConfigProfiles.SyncNow(fromGameplayLoad: true);
        Check(WorldConfigProfiles.HostOverrideBiome == WorldConfigProfiles.GreeceBiomeIndex, "profile switch skipped");

        host.State.Snapshot.NativeGemChestBonus = 8;
        host.State.Snapshot.UnifiedBiomeEnemiesEnabled = false;
        host.State.Snapshot.TeleporterNetworkEnabled = false;
        host.State.Snapshot.TradingPostCaravanEnabled = false;
        host.State.Snapshot.MetroOutpostEnabled = false;
        host.Core.NotifyHostConfigChanged();
        host.Tick(1);
        foreach (var chunk in host.Take(KindSnapshotChunk)) Deliver(client, chunk);
        Deliver(host, client.Take(KindAck).Single());
        Check(ModConfig.NativeGemChestBonus.Value == 8 && !ModConfig.UnifiedBiomeEnemiesEnabled.Value
            && !ModConfig.TeleporterNetworkEnabled.Value && !ModConfig.TradingPostCaravanEnabled.Value && !ModConfig.MetroOutpostEnabled.Value, "real live override");
        host.State.BiomeIndex = WorldConfigProfiles.EgyptBiomeIndex;
        host.State.Snapshot.AutoRestockJavelinThrowersEnabled = true;
        host.State.Snapshot.ArtefactBoostEnabled = false;
        host.State.Snapshot.ThorLightningStrikeCount = 25;
        host.State.Snapshot.ArtemisBowArrowCount = 36;
        host.State.Snapshot.AutoRestockPikemenEnabled = false;
        host.State.Snapshot.AutoRestockPikemenLeftTarget = 0;
        host.State.Snapshot.AutoRestockPikemenRightTarget = 200;
        host.State.Snapshot.AutoRestockJavelinThrowersTarget = 200;
        host.State.Snapshot.TeleporterNetworkEnabled = true;
        host.State.Snapshot.TradingPostCaravanEnabled = true;
        host.State.Snapshot.MetroOutpostEnabled = true;
        host.Core.NotifyHostConfigChanged();
        host.Tick(1.5f);
        foreach (var chunk in host.Take(KindSnapshotChunk)) Deliver(client, chunk);
        Deliver(host, client.Take(KindAck).Single());
        Check(ModConfig.TeleporterNetworkEnabled.Value && ModConfig.TradingPostCaravanEnabled.Value && ModConfig.MetroOutpostEnabled.Value, "teleporter network, trading post and metro outpost live re-enable");
        Check(WorldConfigProfiles.HostOverrideBiome == WorldConfigProfiles.EgyptBiomeIndex
            && !ModConfig.ArtefactBoostEnabled.Value && ModConfig.ThorLightningStrikeCount.Value == 25
            && ModConfig.ArtemisBowArrowCount.Value == 36 && !ModConfig.AutoRestockPikemenEnabled.Value
            && ModConfig.AutoRestockPikemenLeftTarget.Value == 0 && ModConfig.AutoRestockPikemenRightTarget.Value == 200
            && ModConfig.AutoRestockJavelinThrowersEnabled.Value && ModConfig.AutoRestockJavelinThrowersTarget.Value == 200,
            "live Egypt update applies every new field");

        if (activeWorld) client.Core.OnSessionReset();
        else client.Core.Tick(online: false, host: false, client.Generation, now: 2);

        Check(!WorldConfigProfiles.HasHostOverride && !ModConfig.Enabled.Value && ModConfig.NativeGemChestBonus.Value == 5
            && !ModConfig.BottomlessPurseEnabled.Value && !ModConfig.NonNorseWorkerSpeedEnabled.Value
            && !ModConfig.NorsePeasantSpeedEnabled.Value && !ModConfig.ShowCalendarHud.Value
            && ModConfig.ShowPopulationHud.Value && !ModConfig.IslandMapEnabled.Value
            && ModConfig.UnifiedBiomeEnemiesEnabled.Value && !ModConfig.TeleporterNetworkEnabled.Value && !ModConfig.TradingPostCaravanEnabled.Value && !ModConfig.MetroOutpostEnabled.Value, "restore original gameplay, keep edited HUD");
        Check(config.SaveOnConfigSet == !activeWorld && WorldConfigProfiles.PanelSubtitleText ==
            WorldConfigProfiles.FormatPanelSubtitle(activeWorld ? WorldConfigProfiles.ClassicBiomeIndex : -1), "restore config ownership");
        Check(ConfigFile.Saves == saves && cfg.SequenceEqual(File.ReadAllBytes(cfgPath)), "zero cfg writes");
        Check(json == null ? !File.Exists(profilesPath) :
            json.SequenceEqual(File.ReadAllBytes(profilesPath)) && File.GetLastWriteTimeUtc(profilesPath) == jsonWriteTime,
            "zero JSON writes");
        if (activeWorld)
        {
            original.Snapshot.ShowCalendarHud = false;
            original.Snapshot.ShowPopulationHud = true;
            original.Snapshot.IslandMapEnabled = false;
            Check(WorldConfigProfiles.TryCaptureHostSyncState(out var restored) && restored.Equals(original),
                "complete pre-override profile and global values restored");
        }
    }
    finally
    {
        WorldConfigProfiles.ClearHostOverride();
        ProgramDirector.MainScene = false;
        WorldConfigProfiles.OnPrepareUnload();
        WorldConfigProfiles.Tick();
        Directory.Delete(root, recursive: true);
    }
}

static void UnprofiledOnlineClient()
{
    string root = Directory.CreateTempSubdirectory("coop-unprofiled-").FullName;
    try
    {
        BepInEx.Paths.ConfigPath = root;
        string cfgPath = Path.Combine(root, "settings.cfg");
        string profilesPath = Path.Combine(root, "KingdomEnhancedMod", "world-profiles.v1.json");
        var config = new ConfigFile(cfgPath);
        ModConfig.Bind(config);
        var local = WorldConfigPresets.CreateDefaultForBiome(WorldConfigProfiles.EgyptBiomeIndex);
        int originalBonus = local.NativeGemChestBonus + 1;
        ModConfig.NativeGemChestBonus.Value = originalBonus;
        ModConfig.BottomlessPurseEnabled.Value = false;
        config.Save();
        int saves = ConfigFile.Saves;
        byte[] cfg = File.ReadAllBytes(cfgPath);
        WorldConfigProfiles.Initialize(config);

        NetworkBigBoss.IsOnline = true;
        NetworkBigBoss.HasWorldAuth = false;
        ProgramDirector.MainScene = true;
        BiomeHolder.Inst = new BiomeHolder { BiomeIndex = WorldConfigProfiles.EgyptBiomeIndex };
        WorldConfigProfiles.SyncNow(fromGameplayLoad: true);
        Check(!WorldConfigProfiles.HasHostOverride && !config.SaveOnConfigSet
            && ModConfig.NativeGemChestBonus.Value == local.NativeGemChestBonus, "applies in-memory preset before snapshot");
        ModConfig.NativeGemChestBonus.Value = originalBonus + 1;
        ModConfig.BottomlessPurseEnabled.Value = true;
        Check(ConfigFile.Saves == saves && cfg.SequenceEqual(File.ReadAllBytes(cfgPath))
            && !Directory.Exists(Path.GetDirectoryName(profilesPath)), "online client made zero cfg or JSON writes");

        NetworkBigBoss.IsOnline = false;
        // Catch-up timeout drops the connection before the client main scene finishes unloading.
        for (int frame = 0; frame < 3; frame++) WorldConfigProfiles.Tick();
        Check(!WorldConfigProfiles.HasHostOverride && !config.SaveOnConfigSet
            && ModConfig.NativeGemChestBonus.Value == originalBonus
            && !ModConfig.BottomlessPurseEnabled.Value
            && !Directory.Exists(Path.GetDirectoryName(profilesPath)),
            "disconnect during fade-out restores local values with zero JSON writes");
        ProgramDirector.MainScene = false;
        WorldConfigProfiles.OnPrepareUnload();
        WorldConfigProfiles.Tick();
        Check(config.SaveOnConfigSet && ModConfig.NativeGemChestBonus.Value == originalBonus
            && !ModConfig.BottomlessPurseEnabled.Value && WorldConfigProfiles.PanelSubtitleText ==
                WorldConfigProfiles.FormatPanelSubtitle(WorldConfigProfiles.NoActiveBiome), "disconnect restores local ownership and settings");
        Check(ConfigFile.Saves == saves && cfg.SequenceEqual(File.ReadAllBytes(cfgPath))
            && !Directory.Exists(Path.GetDirectoryName(profilesPath)), "disconnect made zero cfg or JSON writes");

        NetworkBigBoss.IsOnline = true;
        ProgramDirector.MainScene = true;
        WorldConfigProfiles.SyncNow(fromGameplayLoad: true);
        WorldConfigProfiles.ApplyHostOverride(Sample());
        WorldConfigProfiles.OnPrepareUnload();
        Check(!WorldConfigProfiles.HasHostOverride && !config.SaveOnConfigSet, "online unload keeps cfg autosave disabled");
        ModConfig.NativeGemChestBonus.Value = originalBonus + 2;
        Check(ConfigFile.Saves == saves && cfg.SequenceEqual(File.ReadAllBytes(cfgPath))
            && !Directory.Exists(Path.GetDirectoryName(profilesPath)), "online unload made zero cfg or JSON writes");
    }
    finally
    {
        NetworkBigBoss.IsOnline = false;
        ProgramDirector.MainScene = false;
        WorldConfigProfiles.OnPrepareUnload();
        WorldConfigProfiles.Tick();
        Directory.Delete(root, recursive: true);
    }
}

internal readonly record struct Packet(byte Kind, byte[] Bytes);

internal sealed class Endpoint
{
    private readonly bool _host;
    internal readonly Engine Core;
    internal int Generation = 1;
    internal CoopSyncPayload State, Applied;
    internal int Applies;
    internal readonly List<Packet> Outbound = new();

    internal Endpoint(bool host, CoopSyncPayload state, bool realisticConfig = false)
    {
        _host = host;
        State = state;
        Core = new Engine(Capture, payload =>
        {
            if (realisticConfig) WorldConfigProfiles.ApplyHostOverride(payload);
            Applied = payload;
            Applies++;
        }, () =>
        {
            if (realisticConfig) WorldConfigProfiles.ClearHostOverride();
            Applied = default;
        }, (kind, data) => Outbound.Add(new Packet(kind, data.ToArray())));
    }

    private bool Capture(out CoopSyncPayload payload)
    {
        payload = State;
        return _host;
    }

    internal void Tick(float now) => Core.Tick(true, _host, Generation, now);

    internal Packet[] Take(byte kind)
    {
        if (Outbound.Any(packet => packet.Kind != kind))
            throw new InvalidOperationException("unexpected outbound packet kind");
        var result = Outbound.ToArray();
        Outbound.Clear();
        return result;
    }
}
