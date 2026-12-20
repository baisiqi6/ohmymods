using System;
using System.Buffers.Binary;
using System.Collections.Generic;
#if !FARM_PASTURE_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
using UnityEngine;
#if ANDROID
using Il2Cpp;
#endif
#endif

namespace KingdomEnhancedMod;

internal static class FarmPastureSync
{
    internal const byte ProtocolVersion = 1;
    internal const int PlayerOne = 1, MaxSlots = 8, MaxKeepers = 8, MaxTools = 8;
    internal const int SlotBytes = 13, KeeperBytes = 12, PenBytes = 19;
    private const int MaxPayloadBytes = 192;
    internal const int BuyRequestBytes = 15;
    internal const float RetrySeconds = 2f, KeepaliveSeconds = 5f, SendBackoffSeconds = 0.25f,
        BuyTimeoutSeconds = 8f, HostScanSeconds = 0.25f, StreamSendIntervalSeconds = 0.1f;
    internal const byte KindRequest = 1, KindSnapshot = 2, KindAck = 3, KindBuyRequest = 4,
        KindBuyResult = 5, KindKeeperState = 6, KindPenState = 7;

    [Flags]
    internal enum Flags : byte { Active = 1, Paused = 2, Night = 4 }
    [Flags]
    internal enum SlotFlags : byte { Built = 1, SidePositive = 2, CanPay = 4 }
    internal enum BuyKind : byte { Build = 1, Rebuy = 2 }
    internal enum BuyStatus : byte { None, Approved, Rejected, TimedOut, Cancelled }

    internal readonly record struct SlotInfo(int FarmKey, SlotFlags Flags, float NearEdge, float GroundY)
    {
        internal bool Has(SlotFlags flag) => (Flags & flag) == flag;
        internal bool Built => Has(SlotFlags.Built);
        internal bool CanPay => Has(SlotFlags.CanPay);
        internal int Side => Has(SlotFlags.SidePositive) ? 1 : -1;
        internal FarmPastureSite Site => new(NearEdge, Side);
        internal bool Valid => (byte)Flags <= 7 && Finite(NearEdge, GroundY);

        internal void Write(Span<byte> fields)
        {
            BinaryPrimitives.WriteInt32LittleEndian(fields, FarmKey);
            fields[4] = (byte)Flags;
            WriteFloat(fields, 5, NearEdge);
            WriteFloat(fields, 9, GroundY);
        }

        internal static SlotInfo Read(ReadOnlySpan<byte> fields)
            => new(BinaryPrimitives.ReadInt32LittleEndian(fields), (SlotFlags)fields[4],
                ReadFloat(fields, 5), ReadFloat(fields, 9));
    }

    internal readonly record struct Snapshot(Flags State, byte Land, SlotInfo[] Slots)
    {
        internal static readonly Snapshot Empty = new(0, 0, Array.Empty<SlotInfo>());
        internal int Bytes => 12 + Slots.Length * SlotBytes;
        internal bool Has(Flags flag) => (State & flag) == flag;
        internal bool Valid
        {
            get
            {
                if ((byte)State > 7 || Land > 64 || Slots == null || Slots.Length > MaxSlots) return false;
                for (int i = 0; i < Slots.Length; i++)
                    if (!Slots[i].Valid || (i > 0 && Slots[i - 1].FarmKey >= Slots[i].FarmKey)) return false;
                return true;
            }
        }

        internal bool CanPay(BuyKind kind, int farmKey)
        {
            if (!Has(Flags.Active) || Has(Flags.Paused) || kind is not (BuyKind.Build or BuyKind.Rebuy)) return false;
            foreach (var slot in Slots)
                if (slot.FarmKey == farmKey) return slot.CanPay && slot.Built == (kind == BuyKind.Rebuy);
            return false;
        }

        internal bool EqualsStatus(Snapshot? previous) => previous is { } other
            && State == other.State && Land == other.Land && Slots.AsSpan().SequenceEqual(other.Slots);

        internal void Write(Span<byte> packet, uint nonce, uint revision)
        {
            WriteHeader(packet, nonce, revision);
            packet[9] = (byte)State;
            packet[10] = Land;
            packet[11] = (byte)Slots.Length;
            int offset = 12;
            foreach (var slot in Slots)
            {
                slot.Write(packet.Slice(offset));
                offset += SlotBytes;
            }
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out Snapshot snapshot)
        {
            snapshot = Empty;
            if (packet.Length < 12 || packet[11] > MaxSlots || !ValidHeader(packet, 12 + packet[11] * SlotBytes))
                return false;
            var slots = packet[11] == 0 ? Empty.Slots : new SlotInfo[packet[11]];
            for (int i = 0; i < slots.Length; i++) slots[i] = SlotInfo.Read(packet.Slice(12 + i * SlotBytes));
            var state = new Snapshot((Flags)packet[9], packet[10], slots);
            if (!state.Valid) return false;
            snapshot = state;
            return true;
        }
    }

    internal readonly record struct KeeperPose(short NetId, byte Flags, byte Frame, float X, float Y)
    {
        internal bool FacingRight => (Flags & 1) != 0;
        internal bool Paused => (Flags & 2) != 0;
        internal bool Valid => NetId > 0 && Flags <= 3 && Frame <= 47 && Finite(X, Y);

        internal void Write(Span<byte> fields)
        {
            BinaryPrimitives.WriteInt16LittleEndian(fields, NetId);
            fields[2] = Flags;
            fields[3] = Frame;
            WriteFloat(fields, 4, X);
            WriteFloat(fields, 8, Y);
        }

        internal static KeeperPose Read(ReadOnlySpan<byte> fields)
            => new(BinaryPrimitives.ReadInt16LittleEndian(fields), fields[2], fields[3],
                ReadFloat(fields, 4), ReadFloat(fields, 8));
    }

    internal readonly record struct KeeperSnapshot(KeeperPose[] Keepers, short[] BucketTools, short[] PitchforkTools)
    {
        internal static readonly KeeperSnapshot Empty = new(Array.Empty<KeeperPose>(), Array.Empty<short>(), Array.Empty<short>());
        private static int PacketBytes(int keepers, int buckets, int pitchforks) => 12 + keepers * KeeperBytes + (buckets + pitchforks) * 2;
        internal int Bytes => PacketBytes(Keepers.Length, BucketTools.Length, PitchforkTools.Length);
        internal bool Valid => Keepers != null && BucketTools != null && PitchforkTools != null
            && Keepers.Length <= MaxKeepers && BucketTools.Length <= MaxTools && PitchforkTools.Length <= MaxTools
            && Array.TrueForAll(Keepers, static pose => pose.Valid)
            && Array.TrueForAll(BucketTools, static id => id > 0) && Array.TrueForAll(PitchforkTools, static id => id > 0);

        internal bool EqualsState(KeeperSnapshot other) => EqualsState(other.Keepers, other.BucketTools, other.PitchforkTools);

        internal bool EqualsState(IReadOnlyList<KeeperPose> keepers, IReadOnlyList<short> buckets, IReadOnlyList<short> pitchforks)
        {
            if (!SameTools(keepers.Count, buckets, pitchforks)) return false;
            for (int i = 0; i < keepers.Count; i++)
                if (Keepers[i] != keepers[i]) return false;
            return true;
        }

        internal bool SameEntities(KeeperSnapshot other) => SameEntities(other.Keepers, other.BucketTools, other.PitchforkTools);

        internal bool SameEntities(IReadOnlyList<KeeperPose> keepers, IReadOnlyList<short> buckets, IReadOnlyList<short> pitchforks)
        {
            if (!SameTools(keepers.Count, buckets, pitchforks)) return false;
            for (int i = 0; i < keepers.Count; i++)
                if (Keepers[i].NetId != keepers[i].NetId || Keepers[i].Paused != keepers[i].Paused) return false;
            return true;
        }

        private bool SameTools(int keeperCount, IReadOnlyList<short> buckets, IReadOnlyList<short> pitchforks)
        {
            if (keeperCount != Keepers.Length || buckets.Count != BucketTools.Length || pitchforks.Count != PitchforkTools.Length)
                return false;
            for (int i = 0; i < buckets.Count; i++) if (buckets[i] != BucketTools[i]) return false;
            for (int i = 0; i < pitchforks.Count; i++) if (pitchforks[i] != PitchforkTools[i]) return false;
            return true;
        }

        internal void Write(Span<byte> packet, uint nonce, uint sequence)
        {
            WriteHeader(packet, nonce, sequence);
            packet[9] = (byte)Keepers.Length;
            packet[10] = (byte)BucketTools.Length;
            packet[11] = (byte)PitchforkTools.Length;
            int offset = 12;
            foreach (var keeper in Keepers)
            {
                keeper.Write(packet.Slice(offset));
                offset += KeeperBytes;
            }
            foreach (short id in BucketTools)
            {
                BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(offset), id);
                offset += 2;
            }
            foreach (short id in PitchforkTools)
            {
                BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(offset), id);
                offset += 2;
            }
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out KeeperSnapshot snapshot)
        {
            snapshot = Empty;
            if (packet.Length < 12) return false;
            int keeperCount = packet[9], bucketCount = packet[10], pitchforkCount = packet[11];
            if (keeperCount > MaxKeepers || bucketCount > MaxTools || pitchforkCount > MaxTools
                || !ValidHeader(packet, PacketBytes(keeperCount, bucketCount, pitchforkCount))) return false;
            var keepers = keeperCount == 0 ? Empty.Keepers : new KeeperPose[keeperCount];
            var buckets = bucketCount == 0 ? Empty.BucketTools : new short[bucketCount];
            var pitchforks = pitchforkCount == 0 ? Empty.PitchforkTools : new short[pitchforkCount];
            int offset = 12;
            for (int i = 0; i < keepers.Length; i++, offset += KeeperBytes) keepers[i] = KeeperPose.Read(packet.Slice(offset));
            for (int i = 0; i < buckets.Length; i++, offset += 2) buckets[i] = BinaryPrimitives.ReadInt16LittleEndian(packet.Slice(offset));
            for (int i = 0; i < pitchforks.Length; i++, offset += 2) pitchforks[i] = BinaryPrimitives.ReadInt16LittleEndian(packet.Slice(offset));
            var state = new KeeperSnapshot(keepers, buckets, pitchforks);
            if (!state.Valid) return false;
            snapshot = state;
            return true;
        }
    }

    internal readonly record struct PenActivity(int FarmKey, byte CyclePacked, byte ProgressByte, byte FishFeedByte,
        byte HayPileByte, short GroomNetId, byte GroomFlags, float GroomX, float GroomY)
    {
        internal const byte GroomFacingRight = 1, GroomAtWork = 2, GroomMoving = 4,
            GroomReadyAttack = 8, GroomCarrying = 16, HayStackShaken = 32;
        internal FarmPasturePhase Phase => (FarmPasturePhase)(CyclePacked & 7);
        internal bool Resting => (CyclePacked & 8) != 0;
        internal byte AttackCounter => (byte)(CyclePacked >> 4);
        internal bool Has(byte flag) => (GroomFlags & flag) == flag;
        internal bool Valid => (int)Phase <= 6 && GroomNetId >= 0 && GroomFlags <= 63 && Finite(GroomX, GroomY)
            && (GroomNetId != 0 || ((GroomFlags & ~HayStackShaken) == 0 && GroomX == 0f && GroomY == 0f));

        internal void Write(Span<byte> fields)
        {
            BinaryPrimitives.WriteInt32LittleEndian(fields, FarmKey);
            fields[4] = CyclePacked;
            fields[5] = ProgressByte;
            fields[6] = FishFeedByte;
            fields[7] = HayPileByte;
            BinaryPrimitives.WriteInt16LittleEndian(fields.Slice(8), GroomNetId);
            fields[10] = GroomFlags;
            WriteFloat(fields, 11, GroomX);
            WriteFloat(fields, 15, GroomY);
        }

        internal static PenActivity Read(ReadOnlySpan<byte> fields)
            => new(BinaryPrimitives.ReadInt32LittleEndian(fields), fields[4], fields[5], fields[6], fields[7],
                BinaryPrimitives.ReadInt16LittleEndian(fields.Slice(8)), fields[10], ReadFloat(fields, 11), ReadFloat(fields, 15));
    }

    internal readonly record struct PenSnapshot(byte Flags, PenActivity[] Pens)
    {
        internal static readonly PenSnapshot Empty = new(0, Array.Empty<PenActivity>());
        internal int Bytes => 11 + Pens.Length * PenBytes;
        internal bool Paused => (Flags & 1) != 0;
        internal bool Night => (Flags & 2) != 0;
        internal bool Valid
        {
            get
            {
                if (Flags > 3 || Pens == null || Pens.Length > MaxSlots) return false;
                for (int i = 0; i < Pens.Length; i++)
                    if (!Pens[i].Valid || (i > 0 && Pens[i - 1].FarmKey >= Pens[i].FarmKey)) return false;
                return true;
            }
        }

        internal bool EqualsState(PenSnapshot other) => EqualsState(other.Flags, other.Pens);

        internal bool EqualsState(byte flags, IReadOnlyList<PenActivity> pens)
        {
            if (Flags != flags || Pens.Length != pens.Count) return false;
            for (int i = 0; i < pens.Count; i++) if (Pens[i] != pens[i]) return false;
            return true;
        }

        internal bool SameEntities(PenSnapshot other) => SameEntities(other.Flags, other.Pens);

        internal bool SameEntities(byte flags, IReadOnlyList<PenActivity> pens)
        {
            if (Flags != flags || Pens.Length != pens.Count) return false;
            for (int i = 0; i < pens.Count; i++)
            {
                var old = Pens[i];
                var pen = pens[i];
                if (old.FarmKey != pen.FarmKey || old.CyclePacked != pen.CyclePacked
                    || old.GroomNetId != pen.GroomNetId || old.GroomFlags != pen.GroomFlags) return false;
            }
            return true;
        }

        internal void Write(Span<byte> packet, uint nonce, uint sequence)
        {
            WriteHeader(packet, nonce, sequence);
            packet[9] = Flags;
            packet[10] = (byte)Pens.Length;
            int offset = 11;
            foreach (var pen in Pens)
            {
                pen.Write(packet.Slice(offset));
                offset += PenBytes;
            }
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out PenSnapshot snapshot)
        {
            snapshot = Empty;
            if (packet.Length < 11 || packet[10] > MaxSlots || !ValidHeader(packet, 11 + packet[10] * PenBytes)) return false;
            var pens = packet[10] == 0 ? Empty.Pens : new PenActivity[packet[10]];
            for (int i = 0; i < pens.Length; i++) pens[i] = PenActivity.Read(packet.Slice(11 + i * PenBytes));
            var state = new PenSnapshot(packet[9], pens);
            if (!state.Valid) return false;
            snapshot = state;
            return true;
        }
    }

    internal sealed class Engine
    {
        internal delegate bool SendDelegate(byte kind, ReadOnlySpan<byte> payload);
        private enum Role { None, Host, Client }
        private Role _role;
        private int _generation;
        private uint _nextNonce, _nonce, _lastHostNonce;
        // A shared serial lets the scope snapshot fence off earlier streams, including unseen packets.
        // A host-only rebind preserves these serials while the guest may keep the same nonce.
        private uint _hostSerial, _hostRevision, _hostKeeperSeq, _hostPenSeq;
        private uint _clientRevision, _clientScopeRevision, _clientKeeperSeq, _clientPenSeq;
        private Snapshot? _hostSnapshot;
        internal Snapshot? ClientSnapshot { get; private set; }
        internal KeeperSnapshot ClientKeepers { get; private set; } = KeeperSnapshot.Empty;
        internal PenSnapshot ClientPens { get; private set; } = PenSnapshot.Empty;
        internal uint ClientKeeperVersion { get; private set; }
        internal uint ClientPenVersion { get; private set; }
        internal bool StreamResyncDue { get; private set; }
        internal bool CanSendStreams => _role == Role.Host && _streamScopeSent && _hostSnapshot?.Has(Flags.Active) == true;
        private bool _streamScopeSent;
        private bool _streamScopeAcked;
        internal uint ClientRevision => _clientRevision;
        private bool _snapshotAcked, _ackDue, _snapshotSendFailed;
        private float _lastTickAt = float.NegativeInfinity;
        private float _snapshotAt, _requestAt, _ackAt, _replyAt, _buyAt, _buyExpiresAt;
        private (uint Id, BuyKind Kind, byte Price, int FarmKey) _hostBuy;
        private uint _lastBuyNonce, _lastBuyReqId;
        private bool _lastBuyApproved, _replyDue;
        private uint _nextBuyId = 1, _buyId;
        private BuyKind _buyKind;
        private byte _buyPrice;
        private int _buyFarmKey;
        private (BuyStatus Status, uint Id) _outcome;

        internal Engine(uint initialNonce = 1) => _nextNonce = initialNonce == 0 ? 1u : initialNonce;

        internal void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> packet)
        {
            if (playerId != PlayerOne || generation != _generation || _role == Role.None
                || packet.Length is < 5 or > MaxPayloadBytes || packet[0] != ProtocolVersion) return;
            uint nonce = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(1));
            if (nonce == 0) return;
            if (_role == Role.Host && kind == KindRequest && packet.Length == 5)
            {
                if (!IsNewer(nonce, _nonce)
                    || (nonce != _lastHostNonce && !IsNewer(nonce, _lastHostNonce))) return;
                if (_lastBuyNonce != nonce) _lastBuyNonce = _lastBuyReqId = 0;
                _nonce = _lastHostNonce = nonce;
                _hostSnapshot = null;
                _streamScopeSent = _streamScopeAcked = false;
                _snapshotAcked = _replyDue = false;
                if (!_snapshotSendFailed) _snapshotAt = float.NegativeInfinity;
                _hostBuy = default;
                return;
            }

            if (nonce != _nonce || packet.Length < 9) return;
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(5));
            if (id == 0) return;
            if (_role == Role.Host) ReceiveHost(kind, packet, id);
            else ReceiveClient(kind, packet, id);
        }

        private void ReceiveHost(byte kind, ReadOnlySpan<byte> packet, uint id)
        {
            if (kind == KindAck && packet.Length == 9 && id == _hostRevision)
            {
                _snapshotAcked = true;
                if (_streamScopeSent) _streamScopeAcked = true;
            }
            else if (kind == KindBuyRequest && TryReadBuyRequest(packet, out var buyKind, out byte price, out int farmKey))
            {
                uint previous = _lastBuyNonce == _nonce ? _lastBuyReqId : 0;
                if (id == previous) _replyDue = true;
                else if (_hostBuy.Id == 0 && IsNewer(id, previous)) _hostBuy = (id, buyKind, price, farmKey);
            }
        }

        private void ReceiveClient(byte kind, ReadOnlySpan<byte> packet, uint id)
        {
            if (kind == KindSnapshot && (id == _clientRevision || IsNewer(id, _clientRevision))
                && Snapshot.TryRead(packet, out var snapshot))
            {
                if (id != _clientRevision)
                {
                    if (!snapshot.Has(Flags.Active) || ClientSnapshot?.Land != snapshot.Land
                        || ClientSnapshot?.Has(Flags.Active) != true)
                    {
                        ClearClientStreams();
                        _clientScopeRevision = id;
                    }
                    ClientSnapshot = snapshot;
                }
                _clientRevision = id;
                _ackDue = true;
            }
            else if (kind == KindBuyResult && id == _buyId && TryReadBuyResult(packet, out bool approved))
                FinishBuy(approved ? BuyStatus.Approved : BuyStatus.Rejected);
            else if (kind == KindKeeperState && ClientSnapshot?.Has(Flags.Active) == true
                && IsNewer(id, _clientScopeRevision) && IsNewer(id, _clientKeeperSeq) && KeeperSnapshot.TryRead(packet, out var keepers))
            {
                ClientKeeperVersion = _clientKeeperSeq = id;
                ClientKeepers = keepers;
            }
            else if (kind == KindPenState && ClientSnapshot?.Has(Flags.Active) == true
                && IsNewer(id, _clientScopeRevision) && IsNewer(id, _clientPenSeq) && PenSnapshot.TryRead(packet, out var pens))
            {
                ClientPenVersion = _clientPenSeq = id;
                ClientPens = pens;
            }
        }

        private void ClearClientStreams()
        {
            ClientKeepers = KeeperSnapshot.Empty;
            ClientPens = PenSnapshot.Empty;
            ClientKeeperVersion = ClientPenVersion = 0;
        }

        internal void HostTick(float now, int generation, Func<float, Snapshot> capture,
            Func<BuyKind, byte, int, bool> executeBuy, SendDelegate send)
        {
            if (!Bind(Role.Host, generation)) return;
            ObserveClock(now);
            if (_nonce == 0) return;

            Snapshot snapshot = capture(now);
            if (!snapshot.Valid) return;
            bool processedBuy = _hostBuy.Id != 0;
            if (processedBuy)
            {
                var buy = _hostBuy;
                _hostBuy = default;
                // A queued request belongs to the island in the last published snapshot.
                bool approved = _hostSnapshot is { } previous && previous.Land == snapshot.Land
                    && previous.Has(Flags.Active) && snapshot.CanPay(buy.Kind, buy.FarmKey)
                    && executeBuy(buy.Kind, buy.Price, buy.FarmKey);
                (_lastBuyNonce, _lastBuyReqId, _lastBuyApproved) = (_nonce, buy.Id, approved);
                _replyDue = true;
                _replyAt = float.NegativeInfinity;
                snapshot = capture(now);
                if (!snapshot.Valid) snapshot = Snapshot.Empty;
            }

            if (processedBuy || !snapshot.EqualsStatus(_hostSnapshot))
            {
                _hostRevision = NextHostSerial();
                _snapshotAcked = false;
                if (processedBuy || !_snapshotSendFailed) _snapshotAt = float.NegativeInfinity;
            }
            if (_hostSnapshot?.Land != snapshot.Land || _hostSnapshot?.Has(Flags.Active) != snapshot.Has(Flags.Active))
                _streamScopeSent = _streamScopeAcked = false;
            _hostSnapshot = snapshot;

            // Send the purchase decision before publishing the updated shop state.
            if (_replyDue && now >= _replyAt)
            {
                Span<byte> reply = stackalloc byte[10];
                WriteBuyResult(reply, _nonce, _lastBuyReqId, _lastBuyApproved);
                _replyDue = !send(KindBuyResult, reply);
                _replyAt = _replyDue ? now + SendBackoffSeconds : float.NegativeInfinity;
            }
            if (!_replyDue && !_snapshotAcked && now >= _snapshotAt)
            {
                Span<byte> packet = stackalloc byte[snapshot.Bytes];
                snapshot.Write(packet, _nonce, _hostRevision);
                // The guest discards streams until it receives a snapshot for the current scope.
                _snapshotSendFailed = !send(KindSnapshot, packet);
                if (!_snapshotSendFailed && !_streamScopeAcked)
                {
                    _streamScopeSent = true;
                    StreamResyncDue = true;
                }
                _snapshotAt = now + (_snapshotSendFailed ? SendBackoffSeconds : RetrySeconds);
            }
        }

        internal void ClientTick(float now, int generation, SendDelegate send)
        {
            if (!Bind(Role.Client, generation)) return;
            ObserveClock(now);
            if (_ackDue && now >= _ackAt)
            {
                Span<byte> ack = stackalloc byte[9];
                WriteHeader(ack, _nonce, _clientRevision);
                _ackDue = !send(KindAck, ack);
                _ackAt = _ackDue ? now + SendBackoffSeconds : float.NegativeInfinity;
            }
            if (now >= _requestAt)
            {
                Span<byte> request = stackalloc byte[5];
                WriteHeader(request, _nonce);
                bool sent = send(KindRequest, request);
                _requestAt = now + (sent ? (ClientSnapshot == null ? RetrySeconds : KeepaliveSeconds) : SendBackoffSeconds);
            }
            if (_buyId == 0) return;
            if (now >= _buyExpiresAt)
            {
                FinishBuy(BuyStatus.TimedOut);
                return;
            }
            if (now < _buyAt) return;
            Span<byte> buy = stackalloc byte[BuyRequestBytes];
            WriteBuyRequest(buy, _nonce, _buyId, _buyKind, _buyPrice, _buyFarmKey);
            _buyAt = now + (send(KindBuyRequest, buy) ? RetrySeconds : SendBackoffSeconds);
        }

        internal bool TryBeginBuy(BuyKind kind, byte expectedPrice, int farmKey, out uint reqId)
        {
            reqId = 0;
            if (_role != Role.Client || ClientSnapshot?.CanPay(kind, farmKey) != true || !ValidPrice(kind, expectedPrice)
                || _buyId != 0 || _outcome.Status != BuyStatus.None) return false;
            reqId = _buyId = _nextBuyId;
            _nextBuyId = NextNonZero(_nextBuyId);
            (_buyKind, _buyPrice, _buyFarmKey) = (kind, expectedPrice, farmKey);
            _buyAt = float.NegativeInfinity;
            _buyExpiresAt = _lastTickAt + BuyTimeoutSeconds;
            return true;
        }

        internal void CancelBuy() => FinishBuy(BuyStatus.Cancelled);

        private void FinishBuy(BuyStatus status)
        {
            if (_buyId == 0) return;
            _outcome = (status, _buyId);
            _buyId = 0;
        }

        internal bool TryConsumeBuyOutcome(out BuyStatus status, out uint reqId)
        {
            (status, reqId) = _outcome;
            _outcome = default;
            return status != BuyStatus.None;
        }

        internal void MarkStreamsResynced() => StreamResyncDue = false;

        internal bool SendKeepers(KeeperSnapshot state, SendDelegate send)
        {
            if (!CanSendStreams || !state.Valid) return false;
            Span<byte> packet = stackalloc byte[state.Bytes];
            state.Write(packet, _nonce, _hostKeeperSeq = NextHostSerial());
            return send(KindKeeperState, packet);
        }

        internal bool SendPens(PenSnapshot state, SendDelegate send)
        {
            if (!CanSendStreams || !state.Valid) return false;
            Span<byte> packet = stackalloc byte[state.Bytes];
            state.Write(packet, _nonce, _hostPenSeq = NextHostSerial());
            return send(KindPenState, packet);
        }

        internal void OnBindingInvalidated(int playerId, int generation)
        {
            if (playerId == PlayerOne && generation == _generation) Reset();
        }

        internal void ResetSession()
        {
            Reset();
            _lastHostNonce = _lastBuyNonce = _lastBuyReqId = 0;
        }

        internal void Reset()
        {
            CancelBuy();
            _role = Role.None;
            _generation = 0;
            _nonce = _clientRevision = _clientScopeRevision = _clientKeeperSeq = _clientPenSeq = 0;
            _hostSnapshot = ClientSnapshot = null;
            ClearClientStreams();
            StreamResyncDue = _streamScopeSent = _streamScopeAcked = false;
            _hostBuy = default;
            _snapshotAcked = _snapshotSendFailed = _ackDue = _replyDue = false;
            _lastTickAt = _snapshotAt = _requestAt = _ackAt = _replyAt = _buyAt = _buyExpiresAt = float.NegativeInfinity;
        }

        private bool Bind(Role role, int generation)
        {
            if (_role == role && _generation == generation) return true;
            Reset();
            if (generation <= 0) return false;
            (_role, _generation) = (role, generation);
            if (role == Role.Client)
            {
                _nonce = _nextNonce;
                _nextNonce = NextNonZero(_nextNonce);
            }
            return true;
        }

        private uint NextHostSerial() => _hostSerial = NextNonZero(_hostSerial);

        private void ObserveClock(float now)
        {
            if (now < _lastTickAt)
            {
                float shift = now - _lastTickAt;
                _snapshotAt += shift;
                _requestAt += shift;
                _ackAt += shift;
                _replyAt += shift;
                _buyAt += shift;
                _buyExpiresAt += shift;
            }
            _lastTickAt = now;
        }
    }

    private static bool ValidPrice(BuyKind kind, byte price)
        => kind switch
        {
            BuyKind.Build => price == FarmPasturePolicy.Price,
            BuyKind.Rebuy => price == FarmPasturePolicy.RebuyPrice,
            _ => false,
        };

    internal static void WriteBuyRequest(Span<byte> packet, uint nonce, uint id, BuyKind kind, byte price, int farmKey)
    {
        WriteHeader(packet, nonce, id);
        packet[9] = (byte)kind;
        packet[10] = price;
        BinaryPrimitives.WriteInt32LittleEndian(packet.Slice(11), farmKey);
    }

    internal static bool TryReadBuyRequest(ReadOnlySpan<byte> packet, out BuyKind kind, out byte price, out int farmKey)
    {
        kind = default;
        price = 0;
        farmKey = 0;
        if (!ValidHeader(packet, BuyRequestBytes)) return false;
        kind = (BuyKind)packet[9];
        price = packet[10];
        farmKey = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(11));
        return ValidPrice(kind, price);
    }

    internal static void WriteBuyResult(Span<byte> packet, uint nonce, uint id, bool approved)
    {
        WriteHeader(packet, nonce, id);
        packet[9] = approved ? (byte)1 : (byte)0;
    }

    internal static bool TryReadBuyResult(ReadOnlySpan<byte> packet, out bool approved)
    {
        approved = false;
        if (!ValidHeader(packet, 10) || packet[9] > 1) return false;
        approved = packet[9] == 1;
        return true;
    }

    private static bool ValidHeader(ReadOnlySpan<byte> packet, int bytes)
        => packet.Length == bytes && bytes <= MaxPayloadBytes && packet[0] == ProtocolVersion
            && BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(1)) != 0
            && BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(5)) != 0;

    private static bool Finite(float x, float y)
        => float.IsFinite(x) && float.IsFinite(y);
    private static float ReadFloat(ReadOnlySpan<byte> packet, int offset)
        => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(offset)));
    private static void WriteFloat(Span<byte> packet, int offset, float value)
        => BinaryPrimitives.WriteInt32LittleEndian(packet.Slice(offset), BitConverter.SingleToInt32Bits(value));

    private static void WriteHeader(Span<byte> packet, uint nonce, uint id = 0)
    {
        packet[0] = ProtocolVersion;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(1), nonce);
        if (packet.Length >= 9) BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(5), id);
    }

    private static bool IsNewer(uint value, uint previous) => previous == 0 || unchecked((int)(value - previous)) > 0;
    private static uint NextNonZero(uint value) => value == uint.MaxValue ? 1u : value + 1u;
}


#if !FARM_PASTURE_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
internal static class FarmPastureNetwork
{
    internal static readonly FarmPastureSync.Engine Sync = new(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0));
    private static bool _registered, _wasOnline, _hostDirty = true;
    private static IntPtr _hostLayer, _clientLayer, _clientGame;
    private static int _hostGeneration, _clientLand = -1;
    private static FarmPastureSync.Snapshot _hostSnapshot;
    private static float _lastHostScan = float.NegativeInfinity;

    private static readonly List<FarmPastureSync.KeeperPose> Keepers = new(FarmPastureSync.MaxKeepers);
    private static readonly List<short> BucketTools = new(FarmPastureSync.MaxTools);
    private static readonly List<short> PitchforkTools = new(FarmPastureSync.MaxTools);
    private static readonly List<FarmPastureSync.PenActivity> Pens = new(FarmPastureSync.MaxSlots);
    private static FarmPastureSync.KeeperSnapshot? _lastKeepersSent;
    private static FarmPastureSync.PenSnapshot? _lastPensSent;
    private static float _lastKeepersAt, _lastPensAt;

    internal static bool IsOnlineClient => FarmPasturePersistence.IsOnlineClient();

    internal static bool RemoteMenuOpen(Game game)
        => game != null && game.state == Game.State.Menu && NetworkBigBoss.IsOnline && game.playingOrInMenuWithClient;

    internal static FarmPastureSync.Snapshot? ClientSnapshot => Sync.ClientSnapshot;
    internal static bool ClientActive => IsOnlineClient && ClientSnapshot?.Has(FarmPastureSync.Flags.Active) == true
        && Managers.Inst?.game is { } game && game.currentLand == ClientSnapshot.Value.Land;
    internal static bool ClientPlaying => IsOnlineClient && Time.timeScale > 0f
        && Managers.Inst?.game?.state is Game.State.Playing or Game.State.NetworkClientPlaying;

    internal static bool TryBeginClientBuy(FarmPastureSync.BuyKind kind, byte price, int farmKey, out uint reqId)
        => Sync.TryBeginBuy(kind, price, farmKey, out reqId);

    internal static void CancelClientBuy()
    {
        Sync.CancelBuy();
        ApplyBuyOutcome();
    }

    internal static void NotifyHostDirty() => _hostDirty = true;

    internal static void BroadcastKeepers(float now)
    {
        if (!Sync.CanSendStreams) return;
        FarmPastureRuntime.CaptureHostKeepers(Keepers, BucketTools, PitchforkTools);
        if (_lastKeepersSent is { } last && (last.EqualsState(Keepers, BucketTools, PitchforkTools)
            || (IsThrottled(now, _lastKeepersAt) && last.SameEntities(Keepers, BucketTools, PitchforkTools)))) return;
        var state = new FarmPastureSync.KeeperSnapshot(Keepers.ToArray(), BucketTools.ToArray(), PitchforkTools.ToArray());
        if (Sync.SendKeepers(state, Send)) (_lastKeepersSent, _lastKeepersAt) = (state, now);
    }

    internal static void BroadcastPens(float now)
    {
        if (!Sync.CanSendStreams) return;
        byte flags = FarmPastureRuntime.CaptureHostPens(Pens);
        if (_lastPensSent is { } last && (last.EqualsState(flags, Pens)
            || (IsThrottled(now, _lastPensAt) && last.SameEntities(flags, Pens)))) return;
        var state = new FarmPastureSync.PenSnapshot(flags, Pens.ToArray());
        if (Sync.SendPens(state, Send)) (_lastPensSent, _lastPensAt) = (state, now);
    }

    private static bool IsThrottled(float now, float lastAt)
        => now >= lastAt && now < lastAt + FarmPastureSync.StreamSendIntervalSeconds;

    internal static void Tick()
    {
        if (!_registered)
        {
            CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelFarmPasture, Sync.Receive, Sync.OnBindingInvalidated, Reset);
            _registered = true;
        }
        if (!NetworkBigBoss.IsOnline)
        {
            if (_wasOnline) Reset();
            ApplyBuyOutcome();
            return;
        }

        _wasOnline = true;
        var managers = Managers.Inst;
        var layer = managers?.world?.gameLayer;
        var layerId = layer != null ? layer.Pointer : IntPtr.Zero;
        float now = Time.unscaledTime;
        CoopRpcTransport.TryGetBindingGeneration(FarmPastureSync.PlayerOne, out int generation);
        if (FarmPasturePersistence.HasWorldAuthSafe())
        {
            if (_hostLayer != layerId || _hostGeneration != generation) NotifyHostDirty();
            _hostLayer = layerId;
            _hostGeneration = generation;
            _clientLayer = _clientGame = IntPtr.Zero;
            _clientLand = -1;
            Sync.HostTick(now, generation, CaptureHostSnapshot, ServeRemotePurchase, Send);
            ApplyBuyOutcome();
            if (Sync.StreamResyncDue)
            {
                _lastKeepersSent = null;
                _lastPensSent = null;
                Sync.MarkStreamsResynced();
            }
            BroadcastKeepers(now);
            BroadcastPens(now);
            return;
        }

        var game = managers?.game;
        var gameId = game != null ? game.Pointer : IntPtr.Zero;
        int land = game != null ? game.currentLand : -1;
        if (_clientLayer != layerId || _clientGame != gameId || _clientLand != land)
        {
            Sync.Reset();
            FarmPastureRuntime.ClearClient("world-changed");
            (_clientLayer, _clientGame, _clientLand) = (layerId, gameId, land);
        }
        Sync.ClientTick(now, layerId == IntPtr.Zero ? 0 : generation, Send);
        ApplyBuyOutcome();
    }

    private static bool ServeRemotePurchase(FarmPastureSync.BuyKind kind, byte price, int farmKey)
    {
        bool approved = FarmPastureRuntime.TryServeRemotePurchase(kind, price, farmKey);
        NotifyHostDirty();
        return approved;
    }

    private static FarmPastureSync.Snapshot CaptureHostSnapshot(float now)
    {
        if (_hostDirty || now < _lastHostScan || now >= _lastHostScan + FarmPastureSync.HostScanSeconds)
        {
            _hostSnapshot = FarmPastureRuntime.CaptureHostStatus();
            _hostDirty = false;
            _lastHostScan = now;
        }

        if (!_hostSnapshot.Has(FarmPastureSync.Flags.Active)) return _hostSnapshot;
        return _hostSnapshot with { State = FarmPastureRuntime.HostStatusFlags };
    }

    private static void ApplyBuyOutcome()
    {
        if (Sync.TryConsumeBuyOutcome(out var status, out uint id)) FarmPastureRuntime.ApplyClientBuyOutcome(status, id);
    }

    private static bool Send(byte kind, ReadOnlySpan<byte> payload)
        => NetworkBigBoss.IsOnline && NetworkBigBoss.HasClientCaughtUp
            && (IsOnlineClient || NetworkBigBoss.IsClientPresent)
            && CoopRpcTransport.Enqueue(FarmPastureSync.PlayerOne, CoopRpcTransport.ChannelFarmPasture, kind, payload);

    private static void Reset()
    {
        Sync.ResetSession();
        _wasOnline = false;
        _hostLayer = _clientLayer = _clientGame = IntPtr.Zero;
        _hostGeneration = 0;
        _clientLand = -1;
        _lastKeepersSent = null;
        _lastPensSent = null;
        NotifyHostDirty();
    }
}
#endif
