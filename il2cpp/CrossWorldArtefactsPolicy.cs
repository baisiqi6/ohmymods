using System;
using static System.Buffers.Binary.BinaryPrimitives;

namespace KingdomEnhancedMod;

internal static class CrossWorldArtefactsPolicy
{
    internal const int NorseBiomeIndex = 3;
    internal const int GreeceBiomeIndex = 5;
    internal const int EgyptBiomeIndex = 6;
    internal const int CrossWorldArtefactsSyncIdMin = 30300;
    internal const int CrossWorldArtefactsSyncIdMax = 30399;
    internal const int ArtefactsPerBiome = 4;
    internal const int MaximumItemType = 12;
    internal const float ShrineClearance = 2f;

    internal static int FirstItem(int biome, bool egyptAvailable) => biome switch
    {
        NorseBiomeIndex => 1,
        GreeceBiomeIndex => 5,
        EgyptBiomeIndex when egyptAvailable => 9,
        _ => 0
    };

    internal static bool IsNativeItem(int item, int biome, bool egyptAvailable)
    {
        int first = FirstItem(biome, egyptAvailable);
        return first != 0 && item >= first && item < first + ArtefactsPerBiome;
    }

    internal static bool CanPlaceShrines(int biome, bool egyptAvailable, bool enabled, bool authority,
        bool challenge, bool stoneKeep, bool unlockedNativeItem)
        => enabled && authority && !challenge && FirstItem(biome, egyptAvailable) != 0
            && (stoneKeep || unlockedNativeItem);

    internal static int NextShrineItem(int currentIndex)
        => currentIndex is >= 1 and < ArtefactsPerBiome ? currentIndex + 1 : 1;

    internal static short DependencySyncId(int item, int slot)
    {
        if (item < 1 || item > MaximumItemType) throw new ArgumentOutOfRangeException(nameof(item));
        if (slot < 0 || slot >= 8) throw new ArgumentOutOfRangeException(nameof(slot));
        return (short)(CrossWorldArtefactsSyncIdMin + (item - 1) * 8 + slot);
    }

    internal static bool InsideTown(float x, float halfWidth, float leftWall, float rightWall)
        => halfWidth > 0f && leftWall < x - halfWidth && x + halfWidth < rightWall;

    internal static bool Overlaps(float x, float halfWidth, float low, float high)
        => x + halfWidth >= low && x - halfWidth <= high;
}

internal readonly struct ShrineSyncEntry
{
    internal readonly byte SourceBiome, ItemIndex;
    internal readonly float X, Y, Z, HalfWidth;
    internal readonly bool Active;

    internal ShrineSyncEntry(byte sourceBiome, byte itemIndex, float x, float y, float z, float halfWidth,
        bool active = true)
        => (SourceBiome, ItemIndex, X, Y, Z, HalfWidth, Active) = (sourceBiome, itemIndex, x, y, z, halfWidth, active);
}

internal sealed class ShrineSyncState
{
    internal readonly uint Revision;
    internal readonly int Land, Biome;
    internal readonly bool Enabled;
    internal readonly ShrineSyncEntry[] Entries;

    internal ShrineSyncState(uint revision, int land, int biome, bool enabled, ShrineSyncEntry[] entries)
        => (Revision, Land, Biome, Enabled, Entries) = (revision, land, biome, enabled, entries);

    internal bool SameLayoutAndItems(ShrineSyncState other)
    {
        if (other == null || Land != other.Land || Biome != other.Biome
            || Enabled != other.Enabled || Entries.Length != other.Entries.Length) return false;
        for (int i = 0; i < Entries.Length; i++)
            if (!Entries[i].Equals(other.Entries[i])) return false;
        return true;
    }
}

internal readonly struct ShrinePurchaseRequest
{
    internal readonly uint ReqId;
    internal readonly int Land;
    internal readonly byte SourceBiome, ItemType, PayerPlayerId;

    internal ShrinePurchaseRequest(uint reqId, int land, byte sourceBiome, byte itemType, byte payerPlayerId)
        => (ReqId, Land, SourceBiome, ItemType, PayerPlayerId) = (reqId, land, sourceBiome, itemType, payerPlayerId);
}

internal readonly struct ShrinePurchaseResult
{
    internal readonly uint ReqId;
    internal readonly int Land;
    internal readonly byte SourceBiome, ItemType, PayerPlayerId;
    internal readonly bool Approved;

    internal ShrinePurchaseResult(ShrinePurchaseRequest request, bool approved)
        => (ReqId, Land, SourceBiome, ItemType, PayerPlayerId, Approved) =
            (request.ReqId, request.Land, request.SourceBiome, request.ItemType, request.PayerPlayerId, approved);

    internal bool Matches(ShrinePurchaseRequest request)
        => ReqId == request.ReqId && Land == request.Land && SourceBiome == request.SourceBiome
            && ItemType == request.ItemType && PayerPlayerId == request.PayerPlayerId;
}

internal static class CrossWorldArtefactsSync
{
    internal const byte KindRequest = 1, KindShrineState = 2, KindStateAck = 3, KindPurchaseRequest = 4, KindPurchaseResult = 5;
    internal const float RetrySeconds = 2f, KeepAliveSeconds = 5f, PurchaseTimeoutSeconds = 5f;
    internal const int PlayerOne = 0;

    private const int RequestBytes = 12, StateHeaderBytes = 22, EntryBytes = 20, PurchaseBytes = 20, MaxEntries = 2;

    internal delegate void QueuePacket(byte kind, ReadOnlySpan<byte> bytes);

    internal enum PurchaseStatus { Approved, Rejected, TimedOut }

    internal readonly struct PendingPurchaseOutcome
    {
        internal readonly ShrinePurchaseRequest Request;
        internal readonly PurchaseStatus Status;

        internal PendingPurchaseOutcome(ShrinePurchaseRequest request, PurchaseStatus status)
            => (Request, Status) = (request, status);
    }

    internal static int EncodeRequest(Span<byte> bytes, long nonce, int land)
        => EncodeHandshake(bytes, nonce, unchecked((uint)land));

    internal static int EncodeStateAck(Span<byte> bytes, long nonce, uint revision)
        => EncodeHandshake(bytes, nonce, revision);

    private static int EncodeHandshake(Span<byte> bytes, long nonce, uint value)
    {
        if (bytes.Length < RequestBytes || nonce == 0) return 0;
        WriteInt64LittleEndian(bytes, nonce);
        WriteUInt32LittleEndian(bytes.Slice(8), value);
        return RequestBytes;
    }

    internal static bool TryDecodeRequest(ReadOnlySpan<byte> bytes, out long nonce, out int land)
    {
        bool valid = TryDecodeStateAck(bytes, out nonce, out uint value);
        land = unchecked((int)value);
        return valid;
    }

    internal static bool TryDecodeStateAck(ReadOnlySpan<byte> bytes, out long nonce, out uint revision)
    {
        revision = 0;
        if (!TryReadNonce(bytes, RequestBytes, out nonce)) return false;
        revision = ReadUInt32LittleEndian(bytes.Slice(8));
        return true;
    }

    internal static int EncodeShrineState(Span<byte> bytes, long nonce, ShrineSyncState state)
    {
        int count = state.Entries.Length;
        int length = StateHeaderBytes + count * EntryBytes;
        if (bytes.Length < length || nonce == 0 || !ValidStateHeader(state.Land, state.Biome, state.Enabled, count))
            return 0;
        int sources = 0;
        foreach (var entry in state.Entries)
            if (!ValidEntry(entry, state.Biome, ref sources)) return 0;

        WriteInt64LittleEndian(bytes, nonce);
        WriteUInt32LittleEndian(bytes.Slice(8), state.Revision);
        WriteInt32LittleEndian(bytes.Slice(12), state.Land);
        WriteInt32LittleEndian(bytes.Slice(16), state.Biome);
        bytes[20] = state.Enabled ? (byte)1 : (byte)0;
        bytes[21] = (byte)count;
        for (int i = 0; i < count; i++)
        {
            var entry = state.Entries[i];
            var row = bytes.Slice(StateHeaderBytes + i * EntryBytes, EntryBytes);
            row[0] = entry.SourceBiome;
            row[1] = entry.ItemIndex;
            row[2] = 0;
            row[3] = entry.Active ? (byte)1 : (byte)0;
            WriteFloat(row.Slice(4), entry.X);
            WriteFloat(row.Slice(8), entry.Y);
            WriteFloat(row.Slice(12), entry.Z);
            WriteFloat(row.Slice(16), entry.HalfWidth);
        }
        return length;
    }

    internal static bool TryDecodeShrineState(ReadOnlySpan<byte> bytes, out long nonce, out ShrineSyncState state)
    {
        state = null;
        nonce = 0;
        if (bytes.Length < StateHeaderBytes) return false;
        int count = bytes[21];
        if (!TryReadNonce(bytes, StateHeaderBytes + count * EntryBytes, out nonce) || bytes[20] > 1)
            return false;
        int land = ReadInt32LittleEndian(bytes.Slice(12));
        int biome = ReadInt32LittleEndian(bytes.Slice(16));
        bool enabled = bytes[20] == 1;
        if (!ValidStateHeader(land, biome, enabled, count)) return false;

        var entries = count == 0 ? Array.Empty<ShrineSyncEntry>() : new ShrineSyncEntry[count];
        int sources = 0;
        for (int i = 0; i < count; i++)
        {
            var row = bytes.Slice(StateHeaderBytes + i * EntryBytes, EntryBytes);
            if (row[2] != 0 || row[3] > 1) return false;
            var entry = new ShrineSyncEntry(row[0], row[1], ReadFloat(row.Slice(4)), ReadFloat(row.Slice(8)),
                ReadFloat(row.Slice(12)), ReadFloat(row.Slice(16)), row[3] == 1);
            if (!ValidEntry(entry, biome, ref sources)) return false;
            entries[i] = entry;
        }
        state = new ShrineSyncState(ReadUInt32LittleEndian(bytes.Slice(8)), land, biome, enabled, entries);
        return true;
    }

    internal static int EncodePurchaseRequest(Span<byte> bytes, long nonce, ShrinePurchaseRequest request)
        => EncodePurchase(bytes, nonce, request, 0);

    internal static int EncodePurchaseResult(Span<byte> bytes, long nonce, ShrinePurchaseResult result)
        => EncodePurchase(bytes, nonce,
            new ShrinePurchaseRequest(result.ReqId, result.Land, result.SourceBiome, result.ItemType, result.PayerPlayerId),
            result.Approved ? (byte)1 : (byte)0);

    private static int EncodePurchase(Span<byte> bytes, long nonce, ShrinePurchaseRequest request, byte flag)
    {
        if (bytes.Length < PurchaseBytes || nonce == 0
            || !ValidPurchase(request.SourceBiome, request.ItemType, request.PayerPlayerId)) return 0;
        WriteInt64LittleEndian(bytes, nonce);
        WriteUInt32LittleEndian(bytes.Slice(8), request.ReqId);
        WriteInt32LittleEndian(bytes.Slice(12), request.Land);
        bytes[16] = request.SourceBiome;
        bytes[17] = request.ItemType;
        bytes[18] = request.PayerPlayerId;
        bytes[19] = flag;
        return PurchaseBytes;
    }

    internal static bool TryDecodePurchaseRequest(ReadOnlySpan<byte> bytes, out long nonce, out ShrinePurchaseRequest request)
        => TryDecodePurchase(bytes, 0, out nonce, out request);

    internal static bool TryDecodePurchaseResult(ReadOnlySpan<byte> bytes, out long nonce, out ShrinePurchaseResult result)
    {
        result = default;
        if (!TryDecodePurchase(bytes, 1, out nonce, out var request)) return false;
        result = new ShrinePurchaseResult(request, bytes[19] == 1);
        return true;
    }

    private static bool TryDecodePurchase(ReadOnlySpan<byte> bytes, byte maxFlag, out long nonce,
        out ShrinePurchaseRequest request)
    {
        request = default;
        if (!TryReadNonce(bytes, PurchaseBytes, out nonce) || bytes[19] > maxFlag
            || !ValidPurchase(bytes[16], bytes[17], bytes[18])) return false;
        request = new ShrinePurchaseRequest(ReadUInt32LittleEndian(bytes.Slice(8)), ReadInt32LittleEndian(bytes.Slice(12)),
            bytes[16], bytes[17], bytes[18]);
        return true;
    }

    private static bool TryReadNonce(ReadOnlySpan<byte> bytes, int length, out long nonce)
    {
        nonce = bytes.Length == length ? ReadInt64LittleEndian(bytes) : 0;
        return nonce != 0;
    }

    private static bool IsShrineBiome(int biome) => CrossWorldArtefactsPolicy.FirstItem(biome, true) != 0;
    private static bool ValidPurchase(byte source, byte item, byte player)
        => IsShrineBiome(source) && item is >= 1 and <= CrossWorldArtefactsPolicy.MaximumItemType && player <= 1;

    private static bool ValidStateHeader(int land, int biome, bool enabled, int count)
        => count <= MaxEntries && (count == 0 || land >= 0 && IsShrineBiome(biome) && enabled);

    private static bool ValidEntry(ShrineSyncEntry entry, int biome, ref int sources)
    {
        if (!IsShrineBiome(entry.SourceBiome) || entry.SourceBiome == biome
            || entry.ItemIndex is < 1 or > CrossWorldArtefactsPolicy.ArtefactsPerBiome
            || !float.IsFinite(entry.X) || !float.IsFinite(entry.Y) || !float.IsFinite(entry.Z)
            || !float.IsFinite(entry.HalfWidth) || entry.HalfWidth < CrossWorldArtefactsPolicy.ShrineClearance
            || entry.HalfWidth > 100f) return false;
        int source = 1 << entry.SourceBiome;
        if ((sources & source) != 0) return false;
        sources |= source;
        return true;
    }

    private static float ReadFloat(ReadOnlySpan<byte> bytes) => BitConverter.Int32BitsToSingle(ReadInt32LittleEndian(bytes));
    private static void WriteFloat(Span<byte> bytes, float value) => WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(value));

    internal sealed class Engine
    {
        private readonly Func<ShrineSyncState> _captureHostState;
        private readonly Func<ShrinePurchaseRequest, bool> _validatePurchase;
        private readonly QueuePacket _queue;
        private readonly Action _onClientStateCleared;
        private int _generation;
        private bool _host, _hostDirty, _clientClearPending;
        private long _clientNonce, _activeClientNonce, _requestedNonce;
        private float _lastRequestAt;
        private ShrineSyncState _hostState, _pendingState;
        private uint _hostRevision, _appliedRevision, _acknowledgedRevision, _pendingAck;
        private ShrinePurchaseRequest? _hostPurchase, _clientPurchase;
        private long _lastPurchaseNonce;
        private ShrinePurchaseResult? _lastPurchaseResult;
        private float _purchaseDeadline, _nextPurchaseSendAt;
        private uint _nextReqId;
        private ShrinePurchaseResult? _purchaseReply;
        private PendingPurchaseOutcome? _outcome;

        internal Engine(Func<ShrineSyncState> captureHostState, Func<ShrinePurchaseRequest, bool> validatePurchase,
            QueuePacket queue, Action onClientStateCleared)
            => (_captureHostState, _validatePurchase, _queue, _onClientStateCleared) =
                (captureHostState, validatePurchase, queue, onClientStateCleared);

        internal bool HasPendingState => _pendingState != null;

        internal void Tick(bool online, bool host, int generation, float now, int clientLand = -1)
        {
            if (!online) generation = 0;
            if (_generation != generation || generation != 0 && _host != host)
            {
                OnSessionReset();
                _generation = generation;
                _host = host;
                if (generation != 0 && !host)
                {
                    long nonce = ReadInt64LittleEndian(Guid.NewGuid().ToByteArray());
                    _clientNonce = nonce != 0 ? nonce : 1;
                    _lastRequestAt = float.NegativeInfinity;
                }
            }
            if (_clientClearPending)
            {
                _clientClearPending = false;
                _onClientStateCleared();
            }
            if (generation == 0) return;

            if (host) TickHost();
            else TickClient(now, clientLand);
        }

        internal void NotifyHostDirty()
        {
            if (_host && _activeClientNonce != 0) _hostDirty = true;
        }

        internal void OnSessionReset()
        {
            _clientClearPending |= _clientNonce != 0;
            _generation = 0;
            _clientNonce = _activeClientNonce = _requestedNonce = 0;
            _hostState = _pendingState = null;
            // The peer can retain its applied revision across a local binding replacement.
            _appliedRevision = _acknowledgedRevision = _pendingAck = 0;
            _hostDirty = false;
            _hostPurchase = null;
            _lastPurchaseNonce = 0;
            _lastPurchaseResult = null;
            CancelPendingPurchase();
        }

        internal void OnBindingInvalidated(int playerId, int generation)
        {
            if (playerId == PlayerOne && generation == _generation) OnSessionReset();
        }

        internal void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> bytes)
        {
            if (playerId != PlayerOne || _generation == 0 || generation != _generation) return;
            if (_host)
            {
                if (kind == KindRequest && TryDecodeRequest(bytes, out long requestedNonce, out _))
                    _requestedNonce = requestedNonce;
                else if (kind == KindStateAck && TryDecodeStateAck(bytes, out long ackNonce, out uint revision)
                    && ackNonce == _activeClientNonce && revision == _hostRevision)
                    _acknowledgedRevision = revision;
                else if (kind == KindPurchaseRequest && TryDecodePurchaseRequest(bytes, out long purchaseNonce, out var request)
                    && purchaseNonce == _activeClientNonce && request.ReqId != 0)
                    _hostPurchase = request;
                return;
            }

            if (kind == KindShrineState && TryDecodeShrineState(bytes, out long targetNonce, out var state)
                && targetNonce == _clientNonce && state.Revision != 0
                && state.Revision >= _appliedRevision && state.Revision >= _pendingAck)
            {
                if (state.Revision > Math.Max(_appliedRevision, _pendingAck)) _pendingState = state;
                _pendingAck = state.Revision;
            }
            else if (kind == KindPurchaseResult && _outcome == null && _purchaseReply == null
                && _clientPurchase is { } pending && TryDecodePurchaseResult(bytes, out long resultNonce, out var result)
                && resultNonce == _clientNonce && result.Matches(pending))
                _purchaseReply = result;
        }

        private void TickHost()
        {
            if (_requestedNonce != 0 && _requestedNonce != _activeClientNonce)
            {
                _activeClientNonce = _requestedNonce;
                _acknowledgedRevision = 0;
                _hostPurchase = null;
                _lastPurchaseNonce = 0;
                _lastPurchaseResult = null;
            }
            bool requested = _requestedNonce != 0;
            _requestedNonce = 0;
            bool unacked = _hostRevision == 0 || _acknowledgedRevision != _hostRevision;
            if (_activeClientNonce != 0 && (_hostDirty || requested && unacked))
            {
                _hostDirty = false;
                var current = _captureHostState();
                bool changed = !current.SameLayoutAndItems(_hostState);
                if (changed || requested && unacked)
                {
                    var snapshot = changed
                        ? new ShrineSyncState(_hostRevision + 1, current.Land, current.Biome, current.Enabled, current.Entries)
                        : _hostState;
                    Span<byte> bytes = stackalloc byte[StateHeaderBytes + MaxEntries * EntryBytes];
                    int length = EncodeShrineState(bytes, _activeClientNonce, snapshot);
                    if (length != 0)
                    {
                        if (changed)
                        {
                            _hostState = snapshot;
                            _hostRevision = snapshot.Revision;
                            _acknowledgedRevision = 0;
                        }
                        _queue(KindShrineState, bytes.Slice(0, length));
                    }
                }
            }

            if (_hostPurchase is { } request)
            {
                _hostPurchase = null;
                var result = _lastPurchaseResult is { } cached && _lastPurchaseNonce == _activeClientNonce
                    && cached.Matches(request)
                    ? cached
                    : new ShrinePurchaseResult(request, _validatePurchase(request));
                _lastPurchaseNonce = _activeClientNonce;
                _lastPurchaseResult = result;
                Span<byte> bytes = stackalloc byte[PurchaseBytes];
                int length = EncodePurchaseResult(bytes, _activeClientNonce, result);
                _queue(KindPurchaseResult, bytes.Slice(0, length));
            }
        }

        private void TickClient(float now, int land)
        {
            Span<byte> bytes = stackalloc byte[PurchaseBytes];
            if (_pendingAck != 0)
            {
                _appliedRevision = _pendingAck;
                _pendingAck = 0;
                int length = EncodeStateAck(bytes, _clientNonce, _appliedRevision);
                _queue(KindStateAck, bytes.Slice(0, length));
            }

            if (now >= _lastRequestAt + (_appliedRevision == 0 ? RetrySeconds : KeepAliveSeconds))
            {
                _lastRequestAt = now;
                int length = EncodeRequest(bytes, _clientNonce, land);
                _queue(KindRequest, bytes.Slice(0, length));
            }

            if (_clientPurchase is not { } purchase || _outcome != null) return;
            if (now >= _purchaseDeadline)
                _outcome = new PendingPurchaseOutcome(purchase, PurchaseStatus.TimedOut);
            else if (_purchaseReply is { } reply)
                _outcome = new PendingPurchaseOutcome(purchase, reply.Approved ? PurchaseStatus.Approved : PurchaseStatus.Rejected);
            else if (now >= _nextPurchaseSendAt)
            {
                _nextPurchaseSendAt = now + RetrySeconds;
                int length = EncodePurchaseRequest(bytes, _clientNonce, purchase);
                _queue(KindPurchaseRequest, bytes.Slice(0, length));
            }
        }

        internal bool TryBeginPurchase(int land, byte sourceBiome, byte itemType, byte payerPlayerId, float now, out uint reqId)
        {
            reqId = 0;
            if (_clientNonce == 0 || _clientPurchase != null || !ValidPurchase(sourceBiome, itemType, payerPlayerId))
                return false;

            if (++_nextReqId == 0) ++_nextReqId;
            reqId = _nextReqId;
            _clientPurchase = new ShrinePurchaseRequest(reqId, land, sourceBiome, itemType, payerPlayerId);
            _purchaseDeadline = now + PurchaseTimeoutSeconds;
            _nextPurchaseSendAt = float.NegativeInfinity;
            return true;
        }

        internal bool DequeueClientState(out ShrineSyncState state)
        {
            state = _pendingState;
            _pendingState = null;
            return state != null;
        }

        internal bool DequeuePurchaseOutcome(out PendingPurchaseOutcome outcome)
        {
            if (_outcome is not { } ready)
            {
                outcome = default;
                return false;
            }
            outcome = ready;
            CancelPendingPurchase();
            return true;
        }

        internal void CancelPendingPurchase()
        {
            _clientPurchase = null;
            _purchaseReply = null;
            _outcome = null;
            _nextPurchaseSendAt = float.PositiveInfinity;
        }
    }
}
