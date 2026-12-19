using System;
using System.Linq;
using System.Buffers.Binary;
using System.Collections.Generic;
using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.ArtefactOrbitPolicy;
using Sync = KingdomEnhancedMod.ArtefactOrbitSync;

int checks = 0;
int failures = 0;
void Check(bool condition, string name)
{
    checks++;
    if (condition) Console.WriteLine("PASS " + name);
    else
    {
        failures++;
        Console.Error.WriteLine("FAIL " + name);
    }
}

bool Order(ArtefactOrbitPlayerState player, params int[] ids)
    => player.Orbit.Select(entry => entry.ItemType).SequenceEqual(ids);

const float ppu = ArtefactOrbitArtContract.PixelsPerUnit;
foreach (var (width, height, expected, name) in new[]
{
    (15f, 15f, 1.28f, "15px book and shield"),
    (31f, 20f, 0.78f * ppu / 31f, "31px hammer"),
    (22f, 37f, 0.78f * ppu / 37f, "37px bow"),
    (18f, 46f, 0.58f, "46px Loki staff"),
    (132f, 146f, 0.58f, "132x146 oversized bounds"),
    (230f, 172f, 0.58f, "230x172 oversized bounds")
})
    Check(MathF.Abs(Policy.ComputeIconScale(width / ppu, height / ppu) - expected) < 0.00001f, "icon scale " + name);
Check(Policy.ComputeIconScale(0f, 0f) == 1f && Policy.ComputeIconScale(0.001f, 0f) == 1f
    && Policy.ComputeIconScale(float.NaN, 1f) == 1f && Policy.ComputeIconScale(1f, float.NaN) == 1f
    && Policy.ComputeIconScale(1f, float.PositiveInfinity) == 1f, "icon scale handles invalid dimensions");

var ice = (0.42f, 0.84f, 1.00f);
var gold = (1.00f, 0.84f, 0.38f);
var sun = (1.00f, 0.80f, 0.26f);
var teal = (0.34f, 0.92f, 0.82f);
var accents = new[] { ice, (0.46f, 0.96f, 0.88f), ice, ice, (1.00f, 0.56f, 0.22f), gold, gold, gold, sun, teal, teal, sun };
bool IsColorChannel(float value) => value is >= 0f and <= 1f;
for (int i = 0; i < accents.Length; i++)
{
    var (red, green, blue) = Policy.ResolveRealmAccent(i + 1);
    Check((red, green, blue) == accents[i] && IsColorChannel(red) && IsColorChannel(green) && IsColorChannel(blue),
        "realm accent for artefact " + (i + 1));
}

var state = new ArtefactOrbitPlayerState();
Check(Policy.MaxExtensionSlots == 5 && Policy.MaxExtensionSlots + 1 == 6
    && Enumerable.Range(0, 7).Select(Policy.UnlockPrice).SequenceEqual(new[] { 12, 24, 36, 48, 60, 0, 0 })
    && Policy.SwitchSlotPrice == 1
    && ArtefactOrbitArtContract.NorseSkin.OrbAnchors.Length == 5
    && ArtefactOrbitArtContract.GreeceSkin.OrbAnchors.Length == 5
    && ArtefactOrbitArtContract.EgyptSkin.OrbAnchors.Length == 5
    && ArtefactOrbitArtContract.ForBiome(CrossWorldArtefactsPolicy.NorseBiomeIndex).UnlockLocalX == -0.59375f
    && ArtefactOrbitArtContract.ForBiome(CrossWorldArtefactsPolicy.GreeceBiomeIndex).SwitchLocalX == 1.25000f
    && ArtefactOrbitArtContract.ForBiome(CrossWorldArtefactsPolicy.EgyptBiomeIndex).SwitchLocalX == 1.65625f
    && Policy.OrbitShrineHalfWidth >= 2.75f && Policy.OrbitShrineHalfWidth <= 3.0f,
    "five-slot cap, 3-biome skin contract and price ladder");
Check(!state.CycleEnabledSlots(out int dropped) && dropped == 0, "toggle hidden before first unlock");
Check(!state.TryRotate(1, 2f, out _, out _, out _), "rotation requires a populated enabled orbit");
for (int i = 1; i <= Policy.MaxExtensionSlots; i++)
    Check(state.UnlockNextSlot() && state.UnlockedSlots == i && state.EnabledSlots == i, "unlock enables new cap " + i);
Check(!state.UnlockNextSlot() && state.UnlockedSlots == 5, "max unlock remains five");
state.Orbit.Add(new ArtefactOrbitEntry(2, 7f));
state.Orbit.Add(new ArtefactOrbitEntry(5, 3f));
state.Orbit.Add(new ArtefactOrbitEntry(7, 0f));
state.Orbit.Add(new ArtefactOrbitEntry(9, 4f));
state.Orbit.Add(new ArtefactOrbitEntry(11, 2f));

Check(state.TryRotate(1, 4f, out int hand, out float cd, out int tail) && hand == 2 && cd == 7f && tail == 4
    && Order(state, 5, 7, 9, 11, 1) && state.Orbit[4].RemainingCooldown == 4f, "five-slot rotation preserves order and both cooldowns");
Check(state.TryRotate(0, 9f, out hand, out cd, out tail) && hand == 5 && cd == 3f && tail == -1
    && Order(state, 7, 9, 11, 1), "empty hand rotation shortens queue cleanly");

state.ApplyShrinePurchase(0, 0f, 8, out var result);
Check(result.NewHandItem == 8 && result.NewHandCd == 0f && Order(state, 7, 9, 11, 1), "buy with empty hand");
state.ApplyShrinePurchase(8, 9f, 6, out result);
Check(result.NewHandItem == 6 && result.NewHandCd == 0f && result.OutgoingIndex == 4
    && Order(state, 7, 9, 11, 1, 8) && state.Orbit[4].RemainingCooldown == 9f, "buy with fifth slot sends old hand to tail");
state.ApplyShrinePurchase(6, 5f, 3, out result);
Check(result.NewHandItem == 3 && result.NewHandCd == 0f && Order(state, 7, 9, 11, 1, 8), "buy with full five-slot orbit replaces hand");
state.ApplyShrinePurchase(3, 2f, 1, out result);
Check(result.NewHandItem == 1 && result.NewHandCd == 4f && result.FromOrbit && result.OutgoingIndex == 3
    && Order(state, 7, 9, 11, 3, 8) && state.Orbit[3].RemainingCooldown == 2f, "buy in-orbit item swaps in place");
state.ApplyShrinePurchase(1, 8f, 1, out result);
Check(result.NewHandCd == 8f && Order(state, 7, 9, 11, 3, 8), "same-item purchase is idempotent");
state.ApplyShrinePurchase(1, 8f, 0, out result);
Check(result.NewHandItem == 0 && result.NewHandCd == 0f && Order(state, 7, 9, 11, 3, 8), "buy None clears hand");
state.ApplyShrinePurchase(0, 0f, 8, out result);
Check(result.NewHandItem == 8 && result.NewHandCd == 9f && Order(state, 7, 9, 11, 3), "buy in-orbit from empty hand removes entry");

Check(state.TickCooldowns(0f) == 0 && state.TickCooldowns(float.NaN) == 0
    && state.TickCooldowns(float.PositiveInfinity) == 0 && state.TickCooldowns(-1f) == 0
    && state.Orbit[3].RemainingCooldown == 2f, "paused and invalid dt freeze cooldown");
Check(state.TickCooldowns(0.75f) == 0 && state.Orbit[3].RemainingCooldown == 1.25f, "decrements scaled game time");
Check(state.TickCooldowns(2f) == ((1 << 2) | (1 << 3)) && state.Orbit[2].RemainingCooldown == 0f
    && state.Orbit[3].RemainingCooldown == 0f && state.Orbit[3].FlashRemaining == Policy.ReadyFlashDuration,
    "cooldown crossing signals and flashes once");
Check(state.TickCooldowns(0.1f) == 0 && state.Orbit[3].FlashRemaining < Policy.ReadyFlashDuration
    && state.TickCooldowns(0.3f) == 0 && state.Orbit[3].FlashRemaining == 0f, "flash expires without repeat chime");

Check(state.CycleEnabledSlots(out dropped) && state.EnabledSlots == 0 && dropped == 4 && Order(state),
    "shrinking from five to zero drops all trailing entries");
for (int i = 1; i <= 5; i++)
    Check(state.CycleEnabledSlots(out dropped) && state.EnabledSlots == i && dropped == 0, "cycle enable " + i);
Check(new ArtefactOrbitPlayerState(1, 0).UnlockNextSlot(), "unlock while slots are disabled");
var disabled = new ArtefactOrbitPlayerState(5, 0);
disabled.ApplyShrinePurchase(3, 9f, 2, out result);
Check(result.NewHandItem == 2 && result.NewHandCd == 0f && Order(disabled), "disabled five slots preserve native purchase");

const int norse = CrossWorldArtefactsPolicy.NorseBiomeIndex;
const int egypt = CrossWorldArtefactsPolicy.EgyptBiomeIndex;
Check(Policy.RequiredForeignShrines(false) == 1 && Policy.RequiredForeignShrines(true) == 2,
    "available realm threshold");
Check(Policy.CanShowMonument(true, true, false, norse, false, true, true)
    && Policy.CanShowMonument(true, true, false, egypt, true, true, true)
    && !Policy.CanShowMonument(true, true, false, egypt, false, true, true), "shrine gate follows available realms");
Check(!Policy.CanShowMonument(false, true, false, norse, true, true, true)
    && !Policy.CanShowMonument(true, false, false, norse, true, true, true)
    && !Policy.CanShowMonument(true, true, true, norse, true, true, true)
    && !Policy.CanShowMonument(true, true, false, norse, true, false, true), "feature, authority, challenge and native shrine gate");
state.Orbit.Add(new ArtefactOrbitEntry(7, 13f));
Check(!Policy.CanShowMonument(true, true, false, norse, true, true, false)
    && Policy.CanShowMonument(true, true, false, norse, true, true, true)
    && state.UnlockedSlots == 5 && Order(state, 7), "wall shrink and gate restoration preserve five slots and queue");
var left = Policy.ComputeOrbitOffset(0, 3, 0f, 1f);
var right = Policy.ComputeOrbitOffset(0, 3, 0f, -1f);
var tailOffset = Policy.ComputeOrbitOffset(2, 3, 0f, 1f);
Check(left.X < 0f && right.X == -left.X && tailOffset.X < left.X && tailOffset.Y > left.Y && tailOffset.Z != left.Z,
    "three-slot single arc follows facing with staggered height and depth");
var five = Enumerable.Range(0, 5).Select(i => Policy.ComputeOrbitOffset(i, 5, 0f, 1f)).ToArray();
bool fiveCompact = five.All(p => p.X <= -0.8f && p.X >= -2.1f);
bool fiveSeparated = true;
for (int p = 0; p < five.Length; p++)
    for (int q = p + 1; q < five.Length; q++)
    {
        float dx = five[p].X - five[q].X, dy = five[p].Y - five[q].Y;
        if (dx * dx + dy * dy < 0.30f) fiveSeparated = false;
    }
Check(fiveCompact && fiveSeparated, "five-slot double-layer crown stays compact without overlap");

var doc = new ArtefactOrbitSaveDocument(false, null);
var a = doc.BindInitialCampaign(0, 0);
var b = doc.BindInitialCampaign(1, egypt);
for (int k = 0; k < 5; k++) a.Players[0].UnlockNextSlot();
a.Players[0].Orbit.Add(new ArtefactOrbitEntry(2, 3.5f, 0.2f));
a.Players[0].Orbit.Add(new ArtefactOrbitEntry(4, 1.5f));
a.Players[0].Orbit.Add(new ArtefactOrbitEntry(6, 0f));
a.Players[0].Orbit.Add(new ArtefactOrbitEntry(8, 2.25f));
a.Players[0].Orbit.Add(new ArtefactOrbitEntry(10, 5.5f));
a.Players[0].HandItem = 7;
a.Players[0].HandRemainingCd = 6.25f;
a.Players[1].UnlockNextSlot();
a.Players[1].CycleEnabledSlots(out _);
b.Players[1].UnlockNextSlot();
b.Players[1].UnlockNextSlot();
Check(!doc.TrySerializeStaged(new[] { a, b }, out _), "no write without a native capture");
a.Stage(norse);
b.Stage(egypt);
a.Players[0].Orbit[0].RemainingCooldown = 1f;
Check(doc.TrySerializeStaged(new[] { b, a }, out string json), "serialize captured records in current catalog order");
var reload = new ArtefactOrbitSaveDocument(true, json);
var loadedA = reload.BindInitialCampaign(1, norse);
var loadedB = reload.BindInitialCampaign(0, egypt);
Check(!reload.IsCorrupt && loadedA.Players[0].UnlockedSlots == 5 && loadedA.Players[0].EnabledSlots == 5
    && loadedA.Players[0].HandItem == 7 && loadedA.Players[0].HandRemainingCd == 6.25f
    && loadedA.Players[0].Orbit.Count == 5 && loadedA.Players[0].Orbit[0].RemainingCooldown == 3.5f
    && loadedA.Players[0].Orbit[4].RemainingCooldown == 5.5f && loadedA.Players[0].Orbit[0].FlashRemaining == 0f,
    "JSON roundtrip uses biome selected after campaign creation and snapshots hand and five-slot orbit");
Check(loadedA.Players[1].EnabledSlots == 0 && loadedA.Players[1].UnlockedSlots == 1
    && loadedB.Players[0].UnlockedSlots == 0 && loadedB.Players[1].EnabledSlots == 2, "campaign and player isolation");
Check(reload.TrySerializeStaged(new[] { loadedA }, out json), "serialize surviving campaign after deletion");
var deleted = new ArtefactOrbitSaveDocument(true, json);
Check(deleted.BindInitialCampaign(0, norse).Players[0].HandItem == 7
    && deleted.BindInitialCampaign(1, egypt).Players[1].UnlockedSlots == 0, "catalog compacts without inheriting deleted state");
var challengeDoc = new ArtefactOrbitSaveDocument(true, json);
var challengeA = challengeDoc.BindInitialCampaign(0, norse);
var challengeB = challengeDoc.BindInitialCampaign(1, egypt);
Check(challengeDoc.TrySerializeStaged(new[] { challengeB }, out string afterChallengeDelete)
    && new ArtefactOrbitSaveDocument(true, afterChallengeDelete).BindInitialCampaign(0, egypt).Players[1].UnlockedSlots == 0
    && new ArtefactOrbitSaveDocument(true, afterChallengeDelete).BindInitialCampaign(0, norse).Players[0].HandItem == 0,
    "compacting surviving campaign after deleting first slot clears deleted state");
Check(deleted.TrySerializeStaged(Array.Empty<ArtefactOrbitCampaign>(), out json)
    && new ArtefactOrbitSaveDocument(true, json).BindInitialCampaign(0, norse).Players[0].HandItem == 0,
    "deleting every campaign clears the document");
var malformed = new ArtefactOrbitSaveDocument(true, "{");
Check(malformed.IsCorrupt && !malformed.TrySerializeStaged(new[] { a }, out _), "malformed saves are preserved");

TestOrbitSync();

Console.WriteLine($"ArtefactOrbitTests: {checks - failures}/{checks} passed");
return failures == 0 ? 0 : 1;

void TestOrbitSync()
{
    const long nonce = -0x123456789L;
    var buffer = new byte[Sync.MaxStateBytes];
    var empty = OrbitPlayerSyncSnapshot.Empty;
    var full = new OrbitPlayerSyncSnapshot(5, 5, 12, 2.5f, new[] { (1, 0f), (3, 6f), (4, 0f), (8, 1f), (9, 0f) });
    var partial = new OrbitPlayerSyncSnapshot(3, 2, 2, 0f, new[] { (7, 3f) });
    OrbitSyncState Snapshot(OrbitPlayerSyncSnapshot p1, OrbitPlayerSyncSnapshot p2, bool present = true,
        int land = 4, int biome = 3, bool enabled = true, float x = -43.5f)
        => new(37, land, biome, enabled, present, present ? biome : 0, present ? x : 0f,
            present ? 0.2f : 0f, present ? 15f : 0f, new[] { p1, p2 });

    Check(Sync.EncodeRequest(buffer, nonce, -1) == 12
        && Sync.TryDecodeRequest(buffer.AsSpan(0, 12), out long target, out int land)
        && target == nonce && land == -1, "orbit request roundtrip");
    Check(Sync.EncodeStateAck(buffer, nonce, uint.MaxValue) == 12
        && Sync.TryDecodeStateAck(buffer.AsSpan(0, 12), out target, out uint revision)
        && target == nonce && revision == uint.MaxValue, "orbit ACK roundtrip");
    Check(!Sync.TryDecodeRequest(buffer.AsSpan(0, 11), out _, out _)
        && !Sync.TryDecodeStateAck(buffer.AsSpan(0, 13), out _, out _)
        && !Sync.TryDecodeRequest(new byte[12], out _, out _)
        && !Sync.TryDecodeStateAck(new byte[12], out _, out _), "orbit handshake rejects invalid length and zero nonce");

    foreach (var (snapshot, expected, label) in new[]
    {
        (Snapshot(empty, empty, false, enabled: false), 50, "disabled empty"),
        (Snapshot(full, partial), 80, "asymmetric players with monument"),
        (Snapshot(full, full, biome: 6), 100, "maximum slots")
    })
    {
        int size = Sync.EncodeOrbitState(buffer, nonce, snapshot);
        Check(size == expected && Sync.TryDecodeOrbitState(buffer.AsSpan(0, size), out target, out var decoded)
            && target == nonce && decoded.Revision == snapshot.Revision
            && decoded.SameStructureAndCooldowns(snapshot, 0f), "orbit state roundtrip " + label);
    }
    var sample = Snapshot(full, partial);
    var reordered = new OrbitPlayerSyncSnapshot(5, 5, 12, 2.5f, full.Orbit.Reverse().ToArray());
    Check(!sample.SameStructureAndCooldowns(Snapshot(full, partial, land: 5))
        && !sample.SameStructureAndCooldowns(Snapshot(full, partial, biome: 5))
        && !sample.SameStructureAndCooldowns(Snapshot(full, partial, enabled: false))
        && !sample.SameStructureAndCooldowns(Snapshot(full, partial, present: false))
        && !sample.SameStructureAndCooldowns(Snapshot(full, reordered)),
        "orbit equality tracks island, biome, enabled flag, monument and queue order");
    Check(sample.SameStructureAndCooldowns(sample.WithRevision(99))
        && !sample.SameStructureAndCooldowns(Snapshot(full, new OrbitPlayerSyncSnapshot(3, 2, 2, 0f, new[] { (7, 2.49f) }))),
        "orbit equality ignores revision and detects cooldown drift above epsilon");
    byte[] packet = buffer.AsSpan(0, Sync.EncodeOrbitState(buffer, nonce, sample)).ToArray();
    void BadState(string label, Action<byte[]> corrupt)
    {
        var bad = (byte[])packet.Clone();
        corrupt(bad);
        Check(!Sync.TryDecodeOrbitState(bad, out _, out _), "orbit state rejects " + label);
    }
    void PutFloat(byte[] bytes, int offset, float value)
        => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(value));

    Check(!Sync.TryDecodeOrbitState(packet.AsSpan(0, packet.Length - 1), out _, out _)
        && !Sync.TryDecodeOrbitState(packet.Concat(new byte[1]).ToArray(), out _, out _), "orbit state rejects inexact length");
    BadState("zero nonce", bytes => Array.Clear(bytes, 0, 8));
    BadState("unknown flags", bytes => bytes[20] = 4);
    BadState("invalid monument biome", bytes => bytes[21] = 1);
    BadState("nonfinite monument coordinate", bytes => PutFloat(bytes, 22, float.NaN));
    BadState("too many unlocked slots", bytes => bytes[34] = 6);
    BadState("enabled above unlocked", bytes => bytes[34] = 4);
    BadState("orbit count above enabled", bytes => bytes[35] = 4);
    BadState("out of range hand item", bytes => bytes[36] = 13);
    BadState("out of range orbit item", bytes => bytes[42] = 0);
    BadState("repeated orbit item", bytes => bytes[47] = bytes[42]);
    BadState("hand repeated in orbit", bytes => bytes[42] = bytes[36]);
    BadState("negative hand cooldown", bytes => PutFloat(bytes, 38, -0.01f));
    BadState("NaN orbit cooldown", bytes => PutFloat(bytes, 43, float.NaN));
    BadState("infinite orbit cooldown", bytes => PutFloat(bytes, 43, float.PositiveInfinity));
    Check(Sync.EncodeOrbitState(buffer, 0, sample) == 0
        && Sync.EncodeOrbitState(buffer.AsSpan(0, packet.Length - 1), nonce, sample) == 0
        && Sync.EncodeOrbitState(buffer, nonce, Snapshot(new OrbitPlayerSyncSnapshot(0, 1, 0, 0, empty.Orbit), partial)) == 0,
        "orbit state encoder refuses invalid snapshots and short buffers");

    var request = new OrbitActionRequest(5, 4, Sync.ActionKind.Rotate, 1, 0);
    var reply = new OrbitActionResult(request, true, 12, 1.25f);
    int actionSize = Sync.EncodeActionRequest(buffer, nonce, request);
    byte[] actionPacket = buffer.AsSpan(0, actionSize).ToArray();
    Check(actionSize == 20 && Sync.TryDecodeActionRequest(actionPacket, out target, out var readAction)
        && target == nonce && readAction.Matches(request), "orbit action request roundtrip");
    int resultSize = Sync.EncodeActionResult(buffer, nonce, reply);
    byte[] resultPacket = buffer.AsSpan(0, resultSize).ToArray();
    Check(resultSize == 28 && Sync.TryDecodeActionResult(resultPacket, out target, out var readResult)
        && target == nonce && readResult.Request.Matches(request) && readResult.Approved
        && readResult.NewHandItem == 12 && readResult.NewHandCd == 1.25f, "orbit action result roundtrip");

    void BadAction(int offset, byte value, string label, bool resultOnly = false)
    {
        var badRequest = (byte[])actionPacket.Clone();
        var badResult = (byte[])resultPacket.Clone();
        if (!resultOnly) badRequest[offset] = value;
        badResult[offset] = value;
        Check((resultOnly || !Sync.TryDecodeActionRequest(badRequest, out _, out _))
            && !Sync.TryDecodeActionResult(badResult, out _, out _), "orbit actions reject " + label);
    }
    BadAction(8, 0, "zero request ID");
    BadAction(16, 4, "unknown action");
    BadAction(17, 2, "invalid player");
    BadAction(18, 61, "invalid expected price");
    BadAction(19, 2, "nonzero request reserved and invalid approval");
    BadAction(20, 13, "invalid new hand", true);
    foreach (int offset in new[] { 21, 22, 23 }) BadAction(offset, 1, "nonzero result reserved byte " + offset, true);
    Check(!Sync.TryDecodeActionRequest(actionPacket.AsSpan(0, 19), out _, out _)
        && !Sync.TryDecodeActionResult(resultPacket.Concat(new byte[1]).ToArray(), out _, out _), "orbit actions reject inexact length");
    Array.Clear(actionPacket, 0, 8);
    Array.Clear(resultPacket, 0, 8);
    Check(!Sync.TryDecodeActionRequest(actionPacket, out _, out _) && !Sync.TryDecodeActionResult(resultPacket, out _, out _),
        "orbit actions reject zero nonce");
    Sync.EncodeActionResult(resultPacket, nonce, reply);
    PutFloat(resultPacket, 24, float.NaN);
    Check(!Sync.TryDecodeActionResult(resultPacket, out _, out _)
        && Sync.EncodeActionResult(buffer, nonce, new OrbitActionResult(request, true, 1, -2f)) == 0,
        "orbit actions reject invalid result cooldown");

    var fromHost = new List<(byte Kind, byte[] Payload)>();
    var fromClient = new List<(byte Kind, byte[] Payload)>();
    int executions = 0, captures = 0, cleared = 0;
    bool approve = true;
    var hostState = sample;
    var host = new Sync.Engine(() => { captures++; return hostState; }, action =>
    {
        executions++;
        if (approve) hostState = Snapshot(full, partial, x: -43.5f + executions);
        return new OrbitActionResult(action, approve, approve && action.Action == Sync.ActionKind.Rotate ? 7 : 0,
            approve && action.Action == Sync.ActionKind.Rotate ? 3f : 0f);
    }, (kind, bytes) => fromHost.Add((kind, bytes.ToArray())), () => { });
    var client = new Sync.Engine(null, null, (kind, bytes) => fromClient.Add((kind, bytes.ToArray())), () => cleared++);

    int hostGen = 11, clientGen = 21;
    void HostTick(float now) => host.Tick(true, true, hostGen, now, 4);
    void ClientTick(float now) => client.Tick(true, false, clientGen, now, 4);
    void Deliver(Sync.Engine to, int generation, List<(byte Kind, byte[] Payload)> packets)
    {
        foreach (var (kind, bytes) in packets) to.Receive(Sync.PlayerOne, generation, kind, bytes);
        packets.Clear();
    }
    void ToHost() => Deliver(host, hostGen, fromClient);
    void ToClient() => Deliver(client, clientGen, fromHost);

    HostTick(0f);
    ClientTick(0f);
    var hello = fromClient.Single().Payload;
    Check(Sync.TryDecodeRequest(hello, out long activeNonce, out _) && activeNonce != 0, "orbit binding starts handshake");
    ToHost();
    Check(captures == 0 && fromHost.Count == 0, "orbit Receive defers host capture and sends");
    HostTick(0f);
    Check(fromHost.Single().Kind == Sync.KindOrbitState && captures == 1, "orbit host sends first snapshot");
    fromHost.Clear();
    ClientTick(1.99f);
    Check(fromClient.Count == 0, "orbit client waits before initial retry");
    ClientTick(2f);
    Check(fromClient.Single().Payload.SequenceEqual(hello), "orbit client resends lost request at 2 seconds");
    ToHost();
    HostTick(2f);
    ToClient();
    Check(fromClient.Count == 0, "orbit Receive defers client ACK");
    ClientTick(2f);
    Check(client.DequeueClientState(out var applied) && applied.Revision == 1
        && fromClient.Single().Kind == Sync.KindStateAck, "orbit applies snapshot and ACKs same revision");
    ToHost();
    ClientTick(6.99f);
    Check(fromClient.Count == 0, "orbit keeps 5 second keepalive after apply");
    ClientTick(7f);
    Check(fromClient.Single().Kind == Sync.KindRequest, "orbit sends keepalive at 5 seconds");
    ToHost();
    HostTick(7f);
    Check(captures == 2 && fromHost.Count == 0, "orbit ACK suppresses capture and resend on keepalive");

    InjectState(activeNonce, applied.Revision);
    ClientTick(7f);
    Check(!client.DequeueClientState(out _) && fromClient.Single().Kind == Sync.KindStateAck,
        "orbit duplicate snapshot recovers a lost ACK without reapplying cooldowns");
    ToHost();

    hostState = Snapshot(new OrbitPlayerSyncSnapshot(5, 5, 12, 2f, full.Orbit), partial);
    host.NotifyHostDirty();
    HostTick(7f);
    Check(captures == 3 && fromHost.Count == 0, "orbit suppresses cooldown delta of exactly 0.5 seconds");
    hostState = Snapshot(full, partial, x: 3f);
    host.NotifyHostDirty();
    HostTick(7f);
    ToClient();
    ClientTick(7f);
    Check(client.DequeueClientState(out applied) && applied.Revision == 2 && applied.MonX == 3f,
        "orbit structural change immediately advances revision");
    ToHost();

    void InjectState(long destination, uint version, int generation = 21)
    {
        int size = Sync.EncodeOrbitState(buffer, destination, sample.WithRevision(version));
        client.Receive(Sync.PlayerOne, generation, Sync.KindOrbitState, buffer.AsSpan(0, size));
    }
    InjectState(activeNonce == 1 ? 2 : 1, 99);
    InjectState(activeNonce, 1);
    InjectState(activeNonce, 99, 99);
    ClientTick(7f);
    Check(!client.DequeueClientState(out _) && fromClient.Count == 0, "orbit ignores stale nonce, revision and generation");
    InjectState(activeNonce, 4);
    InjectState(activeNonce, 3);
    ClientTick(7f);
    Check(client.DequeueClientState(out applied) && applied.Revision == 4, "orbit rejects rollback behind pending ACK");
    fromClient.Clear();

    // Continue on a fresh client binding after injecting synthetic future revisions.
    clientGen++;
    ClientTick(8f);
    Check(cleared == 1 && Sync.TryDecodeRequest(fromClient.Single().Payload, out long newNonce, out _)
        && newNonce != activeNonce, "orbit client generation change clears mirror and rotates nonce");
    ToHost();
    HostTick(8f);
    ToClient();
    ClientTick(8f);
    Check(client.DequeueClientState(out _), "orbit re-handshakes after client binding replacement");
    ToHost();

    Check(client.TryBeginAction(4, Sync.ActionKind.Rotate, 1, 0, 8f, out uint rotateId)
        && !client.TryBeginAction(4, Sync.ActionKind.UnlockSlot, 1, 12, 8f, out _),
        "orbit permits a single in-flight action");
    ClientTick(8f);
    byte[] rotatePacket = fromClient.Single().Payload;
    ToHost();
    Check(executions == 0 && fromHost.Count == 0, "orbit Receive defers host action");
    HostTick(8f);
    Check(executions == 1 && fromHost.Select(frame => frame.Kind).SequenceEqual(new[] { Sync.KindActionResult, Sync.KindOrbitState }),
        "orbit approved action publishes result and dirty state in one tick");
    var approvedFrames = fromHost.ToArray();
    fromHost.Clear();
    ClientTick(9.99f);
    Check(fromClient.Count == 0, "orbit waits two seconds before retrying an action");
    ClientTick(10f);
    Check(fromClient.Single().Payload.SequenceEqual(rotatePacket), "orbit retries identical action request");
    ToHost();
    HostTick(10f);
    Check(executions == 1 && fromHost.Single().Payload.SequenceEqual(approvedFrames[0].Payload),
        "orbit replay returns cached approval without executing twice");
    fromHost.Add(approvedFrames[1]);
    ToClient();
    ClientTick(10f);
    Check(client.DequeueActionOutcome(out var status, out var outcome) && status == Sync.ActionStatus.Approved
        && outcome.Request.ReqId == rotateId && outcome.NewHandItem == 7 && outcome.NewHandCd == 3f,
        "orbit client receives rotate approval and hand cooldown");
    Check(client.DequeueClientState(out var beforeRebind), "orbit client receives revised orbit after action");
    ToHost();

    // Host-only binding replacement, while the client keeps its nonce and revision.
    host.OnBindingInvalidated(Sync.PlayerOne, hostGen++);
    HostTick(10f);
    ClientTick(13f);
    ToHost();
    HostTick(13f);
    ToClient();
    ClientTick(13f);
    Check(client.DequeueClientState(out applied) && applied.Revision > beforeRebind.Revision,
        "orbit host-only binding replacement keeps revision monotonic");
    ToHost();
    host.Receive(Sync.PlayerOne, hostGen, Sync.KindActionRequest, rotatePacket);
    HostTick(13f);
    Check(executions == 1 && fromHost.Single().Payload.SequenceEqual(approvedFrames[0].Payload),
        "orbit host binding replacement preserves idempotence for same client nonce");
    fromHost.Clear();

    foreach (var (action, price) in new[]
    {
        (Sync.ActionKind.Rotate, (byte)0), (Sync.ActionKind.UnlockSlot, (byte)12), (Sync.ActionKind.CycleSlots, (byte)1)
    })
    {
        foreach (bool willApprove in new[] { true, false })
        {
            approve = willApprove;
            bool began = client.TryBeginAction(4, action, 1, price, 13f, out uint reqId);
            ClientTick(13f);
            ToHost();
            HostTick(13f);
            ToClient();
            ClientTick(13f);
            Check(began && client.DequeueActionOutcome(out status, out outcome) && outcome.Request.ReqId == reqId
                && status == (willApprove ? Sync.ActionStatus.Approved : Sync.ActionStatus.Rejected),
                "orbit " + action + (willApprove ? " approves" : " rejects") + " through the action roundtrip");
            client.DequeueClientState(out _);
            ToHost();
        }
    }

    Check(client.TryBeginAction(4, Sync.ActionKind.CycleSlots, 1, 1, 13f, out uint pendingId), "orbit begins timeout case");
    foreach (var mismatch in new[]
    {
        new OrbitActionRequest(pendingId + 1, 4, Sync.ActionKind.CycleSlots, 1, 1),
        new OrbitActionRequest(pendingId, 5, Sync.ActionKind.CycleSlots, 1, 1),
        new OrbitActionRequest(pendingId, 4, Sync.ActionKind.UnlockSlot, 1, 1),
        new OrbitActionRequest(pendingId, 4, Sync.ActionKind.CycleSlots, 0, 1),
        new OrbitActionRequest(pendingId, 4, Sync.ActionKind.CycleSlots, 1, 2)
    })
    {
        int size = Sync.EncodeActionResult(buffer, BinaryPrimitives.ReadInt64LittleEndian(rotatePacket), new OrbitActionResult(mismatch, true));
        client.Receive(Sync.PlayerOne, clientGen, Sync.KindActionResult, buffer.AsSpan(0, size));
    }
    ClientTick(17.99f);
    Check(!client.DequeueActionOutcome(out _, out _), "orbit ignores mismatched action results and waits for deadline");
    ClientTick(18f);
    Check(client.DequeueActionOutcome(out status, out outcome) && status == Sync.ActionStatus.TimedOut
        && outcome.Request.ReqId == pendingId, "orbit times out action after 5 seconds");
    fromClient.Clear();
    Check(client.TryBeginAction(4, Sync.ActionKind.UnlockSlot, 1, 12, 18f, out _), "orbit timeout frees action slot");
    client.CancelPendingAction();
    Check(client.TryBeginAction(4, Sync.ActionKind.UnlockSlot, 1, 12, 18f, out _), "orbit cancellation frees action slot");
    client.OnBindingInvalidated(Sync.PlayerOne, clientGen);
    Check(cleared == 1 && !client.TryBeginAction(4, Sync.ActionKind.Rotate, 1, 0, 18f, out _),
        "orbit binding invalidation clears action synchronously and defers client cleanup");
    client.Tick(true, false, 0, 18f, 4);
    Check(cleared == 2 && !client.DequeueActionOutcome(out _, out _) && fromClient.Count == 0,
        "orbit invalid binding clears mirror in tick and sends nothing");
    ClientTick(19f);
    Sync.TryDecodeRequest(fromClient.Single().Payload, out long resetNonce, out _);
    InjectState(resetNonce, 99, clientGen);
    Check(client.TryBeginAction(4, Sync.ActionKind.Rotate, 1, 0, 19f, out _), "orbit reset case has queued snapshot and pending action");
    client.OnSessionReset();
    fromClient.Clear();
    client.Tick(false, false, 0, 19f, 4);
    Check(cleared == 3 && !client.DequeueClientState(out _) && fromClient.Count == 0,
        "orbit session reset clears pending snapshot and action");
}
