using System.Buffers.Binary;
using KingdomEnhancedMod;
using Sync = KingdomEnhancedMod.CrossWorldArtefactsSync;
using Policy = KingdomEnhancedMod.CrossWorldArtefactsPolicy;

int checks = 0;
void Check(bool condition, string scenario)
{
    if (!condition) throw new InvalidOperationException(scenario);
    checks++;
}

foreach (bool egypt in new[] { false, true })
foreach (int biome in Enumerable.Range(-1, 9))
{
    int first = biome switch { 3 => 1, 5 => 5, 6 when egypt => 9, _ => 0 };
    Check(Policy.FirstItem(biome, egypt) == first, $"first item for biome {biome}, Egypt {egypt}");
    for (int item = -1; item <= 13; item++)
        Check(Policy.IsNativeItem(item, biome, egypt) == (first > 0 && item >= first && item < first + 4),
            $"native membership of {item} in biome {biome}, Egypt {egypt}");

    // Exercise every combination of config, authority, challenge and the two unlock paths.
    for (int mask = 0; mask < 32; mask++)
    {
        bool enabled = (mask & 1) != 0, authority = (mask & 2) != 0, challenge = (mask & 4) != 0;
        bool stoneKeep = (mask & 8) != 0, unlockedNative = (mask & 16) != 0;
        bool expected = first != 0 && enabled && authority && !challenge && (stoneKeep || unlockedNative);
        Check(Policy.CanPlaceShrines(biome, egypt, enabled, authority, challenge, stoneKeep, unlockedNative) == expected,
            $"shrine gate for biome {biome}, Egypt {egypt}, flags {mask}");
    }
}

int index = 0;
foreach (int expected in new[] { 1, 2, 3, 4, 1, 2, 3, 4, 1 })
{
    index = Policy.NextShrineItem(index);
    Check(index == expected, "four-item cycle always skips item None");
}
Check(Policy.NextShrineItem(-1) == 1 && Policy.NextShrineItem(25) == 1, "invalid indices reset to first item");

var ids = new HashSet<short>();
for (int item = 1; item <= 12; item++)
for (int slot = 0; slot < 8; slot++)
{
    short id = Policy.DependencySyncId(item, slot);
    Check(id is >= 30300 and <= 30399 && ids.Add(id), $"reserved and unique ID for {item}/{slot}");
}
Check(Policy.DependencySyncId(1, 0) == 30300 && Policy.DependencySyncId(12, 7) == 30395, "ID endpoints are stable");
Check(Policy.DependencySyncId(12, 7) < 30396 && 30396 <= Policy.CrossWorldArtefactsSyncIdMax, "Cerberus Anubis slot fits cleanly inside reserved block without overlap");

Check(Policy.InsideTown(0f, 2f, -3f, 3f), "complete shrine footprint is between intact walls");
Check(!Policy.InsideTown(-1f, 2f, -3f, 3f), "left wall boundary is excluded");
Check(!Policy.InsideTown(1f, 2f, -3f, 3f), "right wall boundary is excluded");
Check(!Policy.InsideTown(0f, 2f, 3f, -3f), "inverted walls have no placement");
Check(!Policy.InsideTown(0f, 0f, -3f, 3f), "zero-width shrine is invalid");
Check(!Policy.InsideTown(float.NaN, 2f, -3f, 3f), "non-finite shrine center is invalid");
Check(Policy.Overlaps(0f, 2f, -4f, -2f), "touching castle, payable or sibling exclusion overlaps");
Check(Policy.Overlaps(0f, 2f, 1.9f, 3.9f), "partial overlap is rejected");
Check(!Policy.Overlaps(0f, 2f, 2.1f, 4.1f), "separate footprints fit");

const long wireNonce = -123456789L;
var buffer = new byte[64];
var greece = new ShrineSyncEntry(5, 1, -12.25f, 1.5f, -0.25f, Policy.ShrineClearance);
var egyptShrine = new ShrineSyncEntry(6, 4, 15f, 2f, 1f, 100f);
var purchase = new ShrinePurchaseRequest(0x10203040, 2, 5, 8, 1);

Check(Sync.EncodeRequest(buffer, wireNonce, -1) == 12
    && Sync.TryDecodeRequest(buffer.AsSpan(0, 12), out long nonce, out int land)
    && nonce == wireNonce && land == -1, "request wire round trip");
Check(Sync.EncodeStateAck(buffer, wireNonce, 0x10203040) == 12
    && Sync.TryDecodeStateAck(buffer.AsSpan(0, 12), out nonce, out uint revision)
    && nonce == wireNonce && revision == 0x10203040 && buffer[8] == 0x40, "ACK wire round trip");
Check(Sync.EncodePurchaseRequest(buffer, wireNonce, purchase) == 20 && buffer[19] == 0
    && Sync.TryDecodePurchaseRequest(buffer.AsSpan(0, 20), out nonce, out var decodedPurchase)
    && nonce == wireNonce && decodedPurchase.Equals(purchase), "purchase request wire round trip");
var requestBytes = buffer.AsSpan(0, 20).ToArray();
foreach (bool approved in new[] { false, true })
{
    var result = new ShrinePurchaseResult(purchase, approved);
    Check(Sync.EncodePurchaseResult(buffer, wireNonce, result) == 20
        && Sync.TryDecodePurchaseResult(buffer.AsSpan(0, 20), out nonce, out var decoded)
        && nonce == wireNonce && decoded.Approved == approved && decoded.Matches(purchase), "result wire round trip");
}

var entries = new[] { greece, egyptShrine };
for (int count = 0; count <= 2; count++)
{
    var state = new ShrineSyncState(7, count == 0 ? -1 : 2, count == 0 ? -1 : 3, count > 0, entries[..count]);
    int length = Sync.EncodeShrineState(buffer, wireNonce, state);
    Check(length == 22 + count * 20
        && Sync.TryDecodeShrineState(buffer.AsSpan(0, length), out nonce, out var decoded)
        && nonce == wireNonce && decoded.Revision == 7 && decoded.SameLayoutAndItems(state), $"state wire round trip with {count} entries");
}
var stateBytes = buffer.AsSpan(0, 62).ToArray();

void BadState(Action<byte[]> corrupt, string description)
{
    var bytes = (byte[])stateBytes.Clone();
    corrupt(bytes);
    Check(!Sync.TryDecodeShrineState(bytes, out _, out _), description);
}

void PutFloat(byte[] bytes, int offset, float value)
    => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(value));

Check(!Sync.TryDecodeRequest(new byte[11], out _, out _) && !Sync.TryDecodeRequest(new byte[12], out _, out _)
    && !Sync.TryDecodeStateAck(new byte[13], out _, out _) && !Sync.TryDecodeStateAck(new byte[12], out _, out _),
    "handshake rejects wrong length and zero nonce");
Check(!Sync.TryDecodeShrineState(stateBytes.AsSpan(0, 61), out _, out _)
    && !Sync.TryDecodeShrineState(buffer.AsSpan(0, 63), out _, out _), "state rejects shorter and longer frames");
BadState(b => Array.Clear(b, 0, 8), "zero target nonce");
BadState(b => b[20] = 2, "unknown flags");
BadState(b => b[21] = 3, "too many shrines");
BadState(b => b[24] = 1, "entry reserved byte");
BadState(b => b[25] = 2, "invalid active byte");
BadState(b => b[42] = 5, "duplicate source biome");
BadState(b => b[22] = 3, "source is current biome");
BadState(b => b[22] = 4, "unsupported source biome");
BadState(b => b[23] = 0, "item index below range");
BadState(b => b[23] = 5, "item index above range");
BadState(b => PutFloat(b, 26, float.NaN), "NaN position");
BadState(b => PutFloat(b, 30, float.PositiveInfinity), "infinite position");
BadState(b => PutFloat(b, 34, float.NegativeInfinity), "negative infinite position");
BadState(b => PutFloat(b, 38, float.NaN), "NaN width");
BadState(b => PutFloat(b, 38, float.PositiveInfinity), "infinite width");
BadState(b => PutFloat(b, 38, Policy.ShrineClearance - 0.01f), "width below range");
BadState(b => PutFloat(b, 38, 100.01f), "width above range");
BadState(b => b[20] = 0, "disabled state with entries");
BadState(b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), -1), "negative land with entries");
BadState(b => b[16] = 2, "unsupported current biome with entries");
var tooMany = new ShrineSyncState(7, 2, 3, true, new[] { greece, egyptShrine, greece });
Check(Sync.EncodeShrineState(buffer, wireNonce, tooMany) == 0
    && Sync.EncodeShrineState(buffer, 0, new ShrineSyncState(7, 2, 3, true, entries)) == 0,
    "state encoder fails closed");

Check(!Sync.TryDecodePurchaseRequest(requestBytes.AsSpan(0, 19), out _, out _)
    && !Sync.TryDecodePurchaseResult(new byte[21], out _, out _)
    && !Sync.TryDecodePurchaseRequest(new byte[20], out _, out _)
    && !Sync.TryDecodePurchaseResult(new byte[20], out _, out _), "purchase length and nonce validation");
foreach (var (offset, value) in new (int, byte)[] { (16, 2), (17, 0), (17, 13), (18, 2), (19, 2) })
{
    var bytes = (byte[])requestBytes.Clone();
    bytes[offset] = value;
    Check(!Sync.TryDecodePurchaseRequest(bytes, out _, out _)
        && !Sync.TryDecodePurchaseResult(bytes, out _, out _), $"invalid shared purchase field at byte {offset}");
}
var badReserved = (byte[])requestBytes.Clone();
badReserved[19] = 1;
Check(!Sync.TryDecodePurchaseRequest(badReserved, out _, out _), "nonzero purchase request reserved byte");

int hostGeneration = 11;
const int clientGeneration = 27;
var fromClient = new Queue<(byte Kind, byte[] Bytes)>();
var fromHost = new Queue<(byte Kind, byte[] Bytes)>();
var hostState = new ShrineSyncState(0, 2, 3, true, new[] { greece });
int captures = 0, validations = 0, clears = 0;
bool approve = true;
var hostEngine = new Sync.Engine(() => { captures++; return hostState; }, req =>
{
    validations++;
    return approve && req.Land == 2 && req.PayerPlayerId == 1;
}, (kind, bytes) => fromHost.Enqueue((kind, bytes.ToArray())), () => throw new InvalidOperationException("host clear"));
var clientEngine = new Sync.Engine(() => throw new InvalidOperationException("client capture"),
    _ => throw new InvalidOperationException("client validation"),
    (kind, bytes) => fromClient.Enqueue((kind, bytes.ToArray())), () => clears++);

void HostTick(float now) => hostEngine.Tick(true, true, hostGeneration, now);
void ClientTick(float now, int generation = clientGeneration) => clientEngine.Tick(true, false, generation, now, 2);
void DeliverToHost((byte Kind, byte[] Bytes) packet) => hostEngine.Receive(Sync.PlayerOne, hostGeneration, packet.Kind, packet.Bytes);
void DeliverToClient((byte Kind, byte[] Bytes) packet) => clientEngine.Receive(Sync.PlayerOne, clientGeneration, packet.Kind, packet.Bytes);
(byte Kind, byte[] Bytes) Take(Queue<(byte Kind, byte[] Bytes)> queue, byte kind)
{
    Check(queue.Count == 1 && queue.Peek().Kind == kind, $"exactly one outbound packet of kind {kind}");
    return queue.Dequeue();
}

HostTick(0);
hostEngine.NotifyHostDirty();
HostTick(0);
Check(captures == 0 && fromHost.Count == 0, "host stays idle before a client request");
ClientTick(0);
var firstRequest = Take(fromClient, Sync.KindRequest);
Check(Sync.TryDecodeRequest(firstRequest.Bytes, out long clientNonce, out land)
    && clientNonce != 0 && land == 2, "first handshake carries client binding nonce and land");
ClientTick(1.99f);
Check(fromClient.Count == 0, "no retry before two seconds");
ClientTick(2);
DeliverToHost(Take(fromClient, Sync.KindRequest));
Check(fromHost.Count == 0 && captures == 0, "receive defers host capture and sending");
HostTick(2);
var firstState = Take(fromHost, Sync.KindShrineState);
DeliverToClient(firstState);
Check(fromClient.Count == 0 && clientEngine.HasPendingState, "receive stages state and defers ACK");
ClientTick(2.1f);
Take(fromClient, Sync.KindStateAck); // Drop the first ACK.
Check(clientEngine.DequeueClientState(out var applied) && applied.Revision == 1
    && applied.SameLayoutAndItems(hostState), "client consumes first revision");

ClientTick(6.99f);
Check(fromClient.Count == 0, "no keepalive before five seconds");
ClientTick(7);
DeliverToHost(Take(fromClient, Sync.KindRequest));
HostTick(7);
DeliverToClient(Take(fromHost, Sync.KindShrineState));
ClientTick(7.1f);
DeliverToHost(Take(fromClient, Sync.KindStateAck));
Check(!clientEngine.DequeueClientState(out _), "same revision is re-ACKed without reapplying");
ClientTick(12);
DeliverToHost(Take(fromClient, Sync.KindRequest));
int capturesAfterAck = captures;
HostTick(12);
Check(fromHost.Count == 0 && captures == capturesAfterAck, "same-nonce keepalive after ACK causes no capture or state send");

hostEngine.NotifyHostDirty();
DeliverToHost(firstRequest);
HostTick(12);
Check(fromHost.Count == 0 && captures == capturesAfterAck + 1, "dirty but unchanged ACKed snapshot is not resent");

hostState = new ShrineSyncState(0, 2, 3, true, new[] { new ShrineSyncEntry(5, 2, greece.X, greece.Y, greece.Z, greece.HalfWidth) });
hostEngine.NotifyHostDirty();
HostTick(12.1f);
Take(fromHost, Sync.KindShrineState); // Drop the host's changed snapshot.
ClientTick(17);
DeliverToHost(Take(fromClient, Sync.KindRequest));
HostTick(17);
var secondState = Take(fromHost, Sync.KindShrineState);
DeliverToClient(secondState);
DeliverToClient(firstState); // Older state arriving before the pending revision is consumed.
ClientTick(17.1f);
DeliverToHost(Take(fromClient, Sync.KindStateAck));
Check(clientEngine.DequeueClientState(out applied) && applied.Revision == 2
    && applied.SameLayoutAndItems(hostState), "keepalive recovers lost push, newest pending revision wins");
DeliverToClient(firstState);
var wrongNonceState = (byte[])secondState.Bytes.Clone();
BinaryPrimitives.WriteInt64LittleEndian(wrongNonceState, clientNonce == 1 ? 2 : 1);
BinaryPrimitives.WriteUInt32LittleEndian(wrongNonceState.AsSpan(8), 3);
DeliverToClient((Sync.KindShrineState, wrongNonceState));
ClientTick(18);
Check(fromClient.Count == 0 && !clientEngine.DequeueClientState(out _), "stale revision and wrong nonce cannot apply or ACK");

Check(clientEngine.TryBeginPurchase(2, 5, 8, 1, 18, out uint reqId) && reqId != 0
    && !clientEngine.TryBeginPurchase(2, 5, 8, 1, 18, out _), "one purchase in flight");
Check(fromClient.Count == 0, "purchase request waits for tick");
ClientTick(18);
var purchasePacket = Take(fromClient, Sync.KindPurchaseRequest);
var invalidPurchase = (byte[])purchasePacket.Bytes.Clone();
BinaryPrimitives.WriteInt64LittleEndian(invalidPurchase, clientNonce == 1 ? 2 : 1);
DeliverToHost((Sync.KindPurchaseRequest, invalidPurchase));
HostTick(18);
Check(validations == 0 && fromHost.Count == 0, "host ignores stale purchase nonce");
DeliverToHost(purchasePacket);
Check(validations == 0 && fromHost.Count == 0, "purchase receive defers validation and reply");
HostTick(18);
var approval = Take(fromHost, Sync.KindPurchaseResult);
foreach (int offset in new[] { 0, 8, 12, 16, 17, 18 })
{
    var mismatch = (byte[])approval.Bytes.Clone();
    mismatch[offset] = offset == 16 ? (byte)6 : offset == 18 ? (byte)0 : (byte)(mismatch[offset] ^ 1);
    DeliverToClient((Sync.KindPurchaseResult, mismatch));
    ClientTick(18.1f);
    Check(!clientEngine.DequeuePurchaseOutcome(out _), $"mismatched approval at byte {offset} ignored");
}
DeliverToClient(approval);
Check(!clientEngine.DequeuePurchaseOutcome(out _), "receive defers approval outcome");
ClientTick(18.2f);
Check(clientEngine.DequeuePurchaseOutcome(out var outcome) && outcome.Request.ReqId == reqId
    && outcome.Status == Sync.PurchaseStatus.Approved, "matching approval consumed exactly once");
DeliverToClient(approval);
ClientTick(18.3f);
Check(!clientEngine.DequeuePurchaseOutcome(out _), "replayed approval ignored");

approve = false;
Check(clientEngine.TryBeginPurchase(2, 5, 8, 1, 18.4f, out uint deniedId) && deniedId != reqId, "next purchase gets a new ID");
ClientTick(18.4f);
DeliverToHost(Take(fromClient, Sync.KindPurchaseRequest));
HostTick(18.4f);
DeliverToClient(Take(fromHost, Sync.KindPurchaseResult));
ClientTick(18.5f);
Check(clientEngine.DequeuePurchaseOutcome(out outcome) && outcome.Request.ReqId == deniedId
    && outcome.Status == Sync.PurchaseStatus.Rejected, "matching denial");

Check(clientEngine.TryBeginPurchase(2, 5, 8, 1, 19, out uint timedOutId), "timeout scenario starts");
ClientTick(19);
Take(fromClient, Sync.KindPurchaseRequest);
ClientTick(23.99f);
Check(fromClient.Count == 2 && fromClient.Dequeue().Kind == Sync.KindRequest
    && fromClient.Dequeue().Kind == Sync.KindPurchaseRequest, "keepalive and purchase retry sent while reply is missing");
Check(!clientEngine.DequeuePurchaseOutcome(out _), "still pending before five seconds");
ClientTick(24);
Check(clientEngine.DequeuePurchaseOutcome(out outcome) && outcome.Request.ReqId == timedOutId
    && outcome.Status == Sync.PurchaseStatus.TimedOut, "purchase times out after five seconds");

approve = true;
validations = 0;
Check(clientEngine.TryBeginPurchase(2, 5, 7, 1, 24.1f, out uint retryId), "idempotent retry scenario starts");
ClientTick(24.1f);
var firstAttempt = Take(fromClient, Sync.KindPurchaseRequest);
DeliverToHost(firstAttempt);
HostTick(24.1f);
Take(fromHost, Sync.KindPurchaseResult); // simulate dropped reply
ClientTick(26.1f);
var secondAttempt = Take(fromClient, Sync.KindPurchaseRequest);
Check(secondAttempt.Bytes.SequenceEqual(firstAttempt.Bytes), "retry keeps identical reqId and payload");
DeliverToHost(secondAttempt);
HostTick(26.1f);
Check(validations == 1, "host replays cached purchase result without re-running validation");
DeliverToClient(Take(fromHost, Sync.KindPurchaseResult));
ClientTick(26.2f);
Check(clientEngine.DequeuePurchaseOutcome(out outcome) && outcome.Request.ReqId == retryId
    && outcome.Status == Sync.PurchaseStatus.Approved, "client settles after idempotent cached retry");

Check(clientEngine.TryBeginPurchase(2, 5, 8, 1, 24, out _), "purchase before binding invalidation starts");
DeliverToClient(secondState);
clientEngine.OnBindingInvalidated(1, clientGeneration);
Check(!clientEngine.TryBeginPurchase(2, 5, 8, 1, 24, out _), "other player's invalidation leaves purchase pending");
clientEngine.OnBindingInvalidated(Sync.PlayerOne, clientGeneration);
Check(!clientEngine.TryBeginPurchase(2, 5, 8, 1, 24, out _) && clears == 0, "binding callback only clears pure slots");
ClientTick(24, 0);
Check(clears == 1 && !clientEngine.HasPendingState && !clientEngine.DequeuePurchaseOutcome(out _), "binding loss clears client on tick");
fromClient.Clear();

ClientTick(25, clientGeneration + 1);
var reconnect = Take(fromClient, Sync.KindRequest);
Check(Sync.TryDecodeRequest(reconnect.Bytes, out long newNonce, out _) && newNonce != clientNonce, "binding change rotates nonce");
DeliverToHost(reconnect);
HostTick(25);
var reconnectState = Take(fromHost, Sync.KindShrineState);
clientEngine.Receive(Sync.PlayerOne, clientGeneration + 1, Sync.KindShrineState, secondState.Bytes);
Check(!clientEngine.HasPendingState, "old session state is ignored on the new binding");
clientEngine.Receive(Sync.PlayerOne, clientGeneration + 1, reconnectState.Kind, reconnectState.Bytes);
Check(clientEngine.HasPendingState && clientEngine.TryBeginPurchase(2, 5, 8, 1, 25, out _), "session reset has both state and purchase to clear");
clientEngine.OnSessionReset();
ClientTick(25, 0);
Check(clears == 2 && !clientEngine.DequeueClientState(out _) && !clientEngine.DequeuePurchaseOutcome(out _),
    "session reset clears both pending slots");

ClientTick(26);
Take(fromClient, Sync.KindRequest);
Check(clientEngine.TryBeginPurchase(2, 5, 8, 1, 26, out _), "purchase before explicit cancellation starts");
clientEngine.CancelPendingPurchase();
Check(clientEngine.TryBeginPurchase(2, 5, 8, 1, 26, out _), "explicit cancellation releases the single pending slot");
clientEngine.Tick(false, false, clientGeneration, 26.1f);
Check(clears == 3 && fromClient.Count == 0 && !clientEngine.DequeuePurchaseOutcome(out _), "disconnect cancels before sending");

ClientTick(27);
DeliverToHost(Take(fromClient, Sync.KindRequest));
HostTick(27);
DeliverToClient(Take(fromHost, Sync.KindShrineState));
ClientTick(27.1f);
DeliverToHost(Take(fromClient, Sync.KindStateAck));
Check(clientEngine.DequeueClientState(out applied) && applied.Revision == 2, "client ACKs snapshot before host-only rebind");

hostEngine.OnBindingInvalidated(Sync.PlayerOne, hostGeneration);
hostGeneration++;
hostState = new ShrineSyncState(0, 2, 3, false, Array.Empty<ShrineSyncEntry>());
HostTick(28);
ClientTick(32);
DeliverToHost(Take(fromClient, Sync.KindRequest));
HostTick(32);
DeliverToClient(Take(fromHost, Sync.KindShrineState));
ClientTick(32.1f);
DeliverToHost(Take(fromClient, Sync.KindStateAck));
Check(clientEngine.DequeueClientState(out applied) && applied.Revision == 3 && !applied.Enabled,
    "host-only rebind preserves the next revision for an already-bound client");

Console.WriteLine($"Cross-world artefacts: PASS ({checks} assertions)");
