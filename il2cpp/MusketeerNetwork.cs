using System;
using System.Buffers.Binary;
using System.Collections.Generic;
#if !MUSKETEER_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class MusketeerSync
{
    internal const byte ProtocolVersion = 1;
    internal const int PlayerOne = 1;
    internal const float RetrySeconds = 2f, KeepaliveSeconds = 5f, SendBackoffSeconds = 0.5f,
        BuyTimeoutSeconds = 8f, HostScanSeconds = 0.25f;
    internal const byte KindRequest = 1, KindSnapshot = 2, KindBuyRequest = 3, KindBuyResult = 4,
        KindAck = 5, KindShotEvent = 6, KindSamuraiSnapshot = 7, KindBirdshotEvent = 8;
    internal const int MaxSamuraiEntries = 90;
    internal const byte FlagActive = 1, FlagShopActive = 2, FlagShopCanPay = 4;
    internal const int SnapshotBytes = 36, MaxEntriesPerPage = (192 - SnapshotBytes) / 2,
        MaxPages = 64, MaxEntries = MaxPages * MaxEntriesPerPage, ShotCapacity = 32;
    private const int RequestBytes = 5, BuyBytes = 10, AckBytes = 10, ShotBytes = 39;
    private const int PagesPerTick = 4;

    internal enum BuyStatus { None, Approved, Rejected, TimedOut, Cancelled }

    internal readonly struct ShopState
    {
        internal readonly byte Flags;
        internal readonly float X, Y, Z;
        internal readonly short Rack0, Rack1, Rack2;

        internal ShopState(byte flags, float x, float y, float z, short rack0, short rack1, short rack2)
            => (Flags, X, Y, Z, Rack0, Rack1, Rack2) = (flags, x, y, z, rack0, rack1, rack2);

        internal bool Active => (Flags & FlagActive) != 0;
        internal bool ShopActive => (Flags & FlagShopActive) != 0;
        internal bool CanPay => (Flags & FlagShopCanPay) != 0;

        internal bool Matches(in ShopState other)
            => Flags == other.Flags && X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z)
                && Rack0 == other.Rack0 && Rack1 == other.Rack1 && Rack2 == other.Rack2;

        internal void Write(Span<byte> packet)
        {
            packet[9] = Flags;
            WriteFloat(packet.Slice(10), X);
            WriteFloat(packet.Slice(14), Y);
            WriteFloat(packet.Slice(18), Z);
            BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(22), Rack0);
            BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(24), Rack1);
            BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(26), Rack2);
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out ShopState shop)
        {
            byte flags = packet[9];
            float x = ReadFloat(packet.Slice(10)), y = ReadFloat(packet.Slice(14)), z = ReadFloat(packet.Slice(18));
            shop = new ShopState(flags, x, y, z, ReadId(packet, 22), ReadId(packet, 24), ReadId(packet, 26));
            return (flags & ~(FlagActive | FlagShopActive | FlagShopCanPay)) == 0
                && (!shop.ShopActive || (float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z)));
        }
    }

    internal sealed class Snapshot
    {
        internal readonly ShopState Shop;
        internal readonly short[] Units, Guns, SamuraiUnits;
        internal Snapshot(ShopState shop, short[] units, short[] guns)
            : this(shop, units, guns, null) { }

        internal Snapshot(ShopState shop, short[] units, short[] guns, short[] samuraiUnits)
            => (Shop, Units, Guns, SamuraiUnits) = (shop, units, guns, samuraiUnits);

        internal int PageCount => Math.Max(1, (Units.Length + Guns.Length + MaxEntriesPerPage - 1) / MaxEntriesPerPage);

        internal bool Matches(Snapshot other)
            => Shop.Matches(other.Shop) && Units.AsSpan().SequenceEqual(other.Units) && Guns.AsSpan().SequenceEqual(other.Guns)
                && (SamuraiUnits == null) == (other.SamuraiUnits == null)
                && SamuraiUnits.AsSpan().SequenceEqual(other.SamuraiUnits);

        internal int WritePage(Span<byte> packet, int index)
        {
            Shop.Write(packet);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.Slice(28), (ushort)Units.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.Slice(30), (ushort)Guns.Length);
            int start = index * MaxEntriesPerPage;
            int unitStart = Math.Min(start, Units.Length);
            int unitCount = Math.Min(Units.Length - unitStart, MaxEntriesPerPage);
            int gunStart = Math.Max(0, start - Units.Length);
            int gunCount = Math.Min(Guns.Length - gunStart, MaxEntriesPerPage - unitCount);
            packet[32] = (byte)index;
            packet[33] = (byte)PageCount;
            packet[34] = (byte)unitCount;
            packet[35] = (byte)gunCount;
            int offset = SnapshotBytes;
            for (int i = 0; i < unitCount; i++, offset += 2)
                BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(offset), Units[unitStart + i]);
            for (int i = 0; i < gunCount; i++, offset += 2)
                BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(offset), Guns[gunStart + i]);
            return offset;
        }
    }

    private readonly struct Page
    {
        internal readonly ShopState Shop;
        internal readonly int Index, Count, UnitTotal, GunTotal, Units, Guns;

        private Page(ShopState shop, ReadOnlySpan<byte> packet)
        {
            Shop = shop;
            UnitTotal = BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(28));
            GunTotal = BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(30));
            (Index, Count, Units, Guns) = (packet[32], packet[33], packet[34], packet[35]);
        }

        internal bool Matches(in Page other)
            => Count == other.Count && UnitTotal == other.UnitTotal && GunTotal == other.GunTotal
                && Shop.Matches(other.Shop);

        internal static bool TryRead(ReadOnlySpan<byte> packet, out Page page)
        {
            page = default;
            if (packet.Length < SnapshotBytes || !ShopState.TryRead(packet, out var shop)) return false;
            page = new Page(shop, packet);
            int total = page.UnitTotal + page.GunTotal;
            int entries = page.Units + page.Guns;
            if (page.Count is < 1 or > MaxPages || page.Index >= page.Count || total > MaxEntries
                || total > page.Count * MaxEntriesPerPage || (total == 0 && page.Count != 1)
                || entries > MaxEntriesPerPage || page.Units > page.UnitTotal || page.Guns > page.GunTotal
                || packet.Length != SnapshotBytes + entries * 2) return false;
            for (int offset = SnapshotBytes; offset < packet.Length; offset += 2)
                if (ReadId(packet, offset) < 0) return false;
            return true;
        }
    }

    internal readonly struct ShotEvent
    {
        internal readonly short ShooterNetId;
        internal readonly float X, Y, Facing, DirX, DirY, Range, Delay;
        internal readonly bool IsBirdshot;

        internal ShotEvent(short shooterNetId, float x, float y, float facing, float dirX, float dirY, float range, float delay)
            : this(shooterNetId, x, y, facing, dirX, dirY, range, delay, false) { }

        internal ShotEvent(short shooterNetId, float x, float y, float facing, float dirX, float dirY,
            float range, float delay, bool isBirdshot)
            => (ShooterNetId, X, Y, Facing, DirX, DirY, Range, Delay, IsBirdshot)
                = (shooterNetId, x, y, facing, dirX, dirY, range, delay, isBirdshot);

        internal bool Valid => ShooterNetId >= 0 && float.IsFinite(X) && float.IsFinite(Y)
            && float.IsFinite(Facing) && float.IsFinite(DirX) && float.IsFinite(DirY)
            && float.IsFinite(Range) && Range > 0f && Range <= 100f
            && float.IsFinite(Delay) && Delay >= 0f && Delay <= 60f;

        internal void Write(Span<byte> packet)
        {
            BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(9), ShooterNetId);
            WriteFloat(packet.Slice(11), X);
            WriteFloat(packet.Slice(15), Y);
            WriteFloat(packet.Slice(19), Facing);
            WriteFloat(packet.Slice(23), DirX);
            WriteFloat(packet.Slice(27), DirY);
            WriteFloat(packet.Slice(31), Range);
            WriteFloat(packet.Slice(35), Delay);
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out ShotEvent shot)
            => TryRead(packet, false, out shot);

        internal static bool TryRead(ReadOnlySpan<byte> packet, bool isBirdshot, out ShotEvent shot)
        {
            shot = default;
            if (packet.Length != ShotBytes) return false;
            shot = new ShotEvent(ReadId(packet, 9), ReadFloat(packet.Slice(11)), ReadFloat(packet.Slice(15)),
                ReadFloat(packet.Slice(19)), ReadFloat(packet.Slice(23)), ReadFloat(packet.Slice(27)),
                ReadFloat(packet.Slice(31)), ReadFloat(packet.Slice(35)), isBirdshot);
            return shot.Valid;
        }
    }

    internal sealed class Engine
    {
        internal delegate bool SendDelegate(byte kind, ReadOnlySpan<byte> payload);
        private enum Role { None, Host, Client }

        private Role _role;
        private int _peerGeneration;
        private uint _nextNonce, _nonce;
        private uint _nextHostRevision = 1, _hostRevision;
        private Snapshot _hostSnapshot;
        private ulong _ackedMask, _unsentMask;
        private float _snapshotSendAt, _snapshotBackoffUntil, _samuraiSendAt;
        private uint _samuraiRevision, _committedRevision;
        private HashSet<short> _clientSamuraiUnits = new();

        private uint _receivedRevision;
        private ulong _receivedPageMask, _pendingAckMask;
        private Page _pendingHeader;
        private readonly (short[] Units, short[] Guns)[] _pages = new (short[], short[])[MaxPages];
        private int _receivedUnits, _receivedGuns;
        private float _ackSendAt, _lastRequestAt, _requestBackoffUntil;
        internal Snapshot ClientSnapshot { get; private set; }
        internal bool HasSnapshot => ClientSnapshot != null;
        private HashSet<short> _clientUnits = new(), _clientGuns = new(), _clientRack = new();
        internal bool IsClientUnit(short id) => _clientUnits.Contains(id);
        internal bool IsClientSamuraiUnit(short id)
            => _committedRevision != 0 && _samuraiRevision == _committedRevision
                && _clientUnits.Contains(id) && _clientSamuraiUnits.Contains(id);
        internal bool IsClientGun(short id) => _clientGuns.Contains(id);
        internal bool IsClientRackGun(short id) => _clientRack.Contains(id);

        private (uint Id, byte Price) _pendingHostBuy;
        private uint _lastBuyNonce, _lastBuyReqId;
        private bool _lastBuyApproved, _buyReplyDue;
        private float _buyReplyAt;
        private uint _nextBuyReqId = 1, _pendingBuyId;
        private byte _expectedPrice;
        private float _buyStartedAt, _buySendAt;
        private (BuyStatus Status, uint Id) _outcome;

        private uint _nextShotSeq = 1, _receivedShotSeq;
        private readonly Queue<ShotEvent> _shots = new(ShotCapacity);

        internal Engine(uint initialNonce = 1) => _nextNonce = initialNonce == 0 ? 1u : initialNonce;

        internal void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> payload)
        {
            if (playerId != PlayerOne || generation != _peerGeneration || _role == Role.None
                || payload.Length < RequestBytes || payload[0] != ProtocolVersion) return;

            uint nonce = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(1));
            if (nonce == 0) return;
            if (kind == KindRequest && _role == Role.Host && payload.Length == RequestBytes)
            {
                if (_nonce != 0 && !IsNewer(nonce, _nonce)) return;
                _nonce = nonce;
                _pendingHostBuy = default;
                _buyReplyDue = false;
                _buyReplyAt = 0f;
                if (nonce != _lastBuyNonce) _lastBuyReqId = 0;
                RestartSnapshotSend();
                return;
            }

            if (nonce != _nonce || payload.Length < 9) return;
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(5));
            if (id == 0) return;
            if (_role == Role.Host)
            {
                if (kind == KindAck && payload.Length == AckBytes && id == _hostRevision && payload[9] < _hostSnapshot.PageCount)
                    _ackedMask |= 1UL << payload[9];
                else if (kind == KindBuyRequest && payload.Length == BuyBytes)
                {
                    if (id == _lastBuyReqId) _buyReplyDue = true;
                    else if (_pendingHostBuy.Id == 0 && IsNewer(id, _lastBuyReqId))
                        _pendingHostBuy = (id, payload[9]);
                }
                return;
            }

            if (kind == KindSnapshot && (id == _receivedRevision || IsNewer(id, _receivedRevision))
                && Page.TryRead(payload, out var page))
                ReceivePage(id, in page, payload);
            else if (kind == KindBuyResult && payload.Length == BuyBytes && payload[9] <= 1 && id == _pendingBuyId)
                FinishBuy(payload[9] == 1 ? BuyStatus.Approved : BuyStatus.Rejected);
            else if (kind == KindSamuraiSnapshot)
                ReceiveSamuraiSnapshot(id, payload);
            else if ((kind == KindShotEvent || kind == KindBirdshotEvent) && IsNewer(id, _receivedShotSeq)
                && ShotEvent.TryRead(payload, kind == KindBirdshotEvent, out var shot))
            {
                _receivedShotSeq = id;
                if (_shots.Count == ShotCapacity) _shots.Dequeue();
                _shots.Enqueue(shot);
            }
        }

        private void ReceiveSamuraiSnapshot(uint revision, ReadOnlySpan<byte> packet)
        {
            if (!IsNewer(revision, _samuraiRevision) || packet.Length < 10) return;
            int count = packet[9];
            if (count > MaxSamuraiEntries || packet.Length != 10 + count * 2) return;
            var units = new HashSet<short>();
            for (int i = 0; i < count; i++)
            {
                short id = ReadId(packet, 10 + i * 2);
                if (id < 0 || !units.Add(id)) return;
            }
            _clientSamuraiUnits = units;
            _samuraiRevision = revision;
        }

        private void ReceivePage(uint revision, in Page page, ReadOnlySpan<byte> payload)
        {
            if (revision != _receivedRevision)
            {
                ClearPages();
                _pendingHeader = page;
                _receivedRevision = revision;
            }
            else if (!_pendingHeader.Matches(page)) return;

            ulong bit = 1UL << page.Index;
            if ((_receivedPageMask & bit) == 0)
            {
                int units = _receivedUnits + page.Units, guns = _receivedGuns + page.Guns;
                ulong newMask = _receivedPageMask | bit;
                bool complete = newMask == FullMask(page.Count);
                if (units > page.UnitTotal || guns > page.GunTotal
                    || (complete && (units != page.UnitTotal || guns != page.GunTotal))) return;

                var pageUnits = new short[page.Units];
                var pageGuns = new short[page.Guns];
                int offset = SnapshotBytes;
                for (int i = 0; i < pageUnits.Length; i++, offset += 2) pageUnits[i] = ReadId(payload, offset);
                for (int i = 0; i < pageGuns.Length; i++, offset += 2) pageGuns[i] = ReadId(payload, offset);
                _pages[page.Index] = (pageUnits, pageGuns);
                (_receivedUnits, _receivedGuns, _receivedPageMask) = (units, guns, newMask);
                if (complete) CommitSnapshot(in page);
            }
            _pendingAckMask |= bit;
        }

        private void CommitSnapshot(in Page page)
        {
            var units = new short[page.UnitTotal];
            var guns = new short[page.GunTotal];
            int unitOffset = 0, gunOffset = 0;
            for (int i = 0; i < page.Count; i++)
            {
                var part = _pages[i];
                part.Units.CopyTo(units, unitOffset);
                part.Guns.CopyTo(guns, gunOffset);
                unitOffset += part.Units.Length;
                gunOffset += part.Guns.Length;
            }
            var rack = new HashSet<short>();
            if (page.Shop.Rack0 >= 0) rack.Add(page.Shop.Rack0);
            if (page.Shop.Rack1 >= 0) rack.Add(page.Shop.Rack1);
            if (page.Shop.Rack2 >= 0) rack.Add(page.Shop.Rack2);
            (_clientUnits, _clientGuns, _clientRack) = (new HashSet<short>(units), new HashSet<short>(guns), rack);
            ClientSnapshot = new Snapshot(page.Shop, units, guns);
            _committedRevision = _receivedRevision;
        }

        internal void HostTick(float now, int generation, Func<float, Snapshot> capture,
            Func<byte, bool> tryExecuteBuy, SendDelegate send)
        {
            if (!Bind(Role.Host, generation)) return;
            if (now + RetrySeconds < _snapshotSendAt) _snapshotSendAt = now;
            if (now + SendBackoffSeconds < _snapshotBackoffUntil) _snapshotBackoffUntil = now;
            if (now + SendBackoffSeconds < _buyReplyAt) _buyReplyAt = now;

            bool purchased = false;
            if (_pendingHostBuy.Id != 0)
            {
                var buy = _pendingHostBuy;
                _pendingHostBuy = default;
                purchased = tryExecuteBuy(buy.Price);
                _lastBuyNonce = _nonce;
                _lastBuyReqId = buy.Id;
                _lastBuyApproved = purchased;
                _buyReplyDue = true;
            }

            Snapshot snapshot = capture(now);
            if (_hostSnapshot == null || purchased || !_hostSnapshot.Matches(snapshot))
            {
                _hostSnapshot = snapshot;
                _hostRevision = _nextHostRevision;
                _nextHostRevision = NextNonZero(_nextHostRevision);
                RestartSnapshotSend();
            }

            if (_nonce == 0) return;
            if (_buyReplyDue && now >= _buyReplyAt)
            {
                Span<byte> result = stackalloc byte[BuyBytes];
                WriteHeader(result, _lastBuyReqId);
                result[9] = _lastBuyApproved ? (byte)1 : (byte)0;
                _buyReplyDue = !send(KindBuyResult, result);
                _buyReplyAt = _buyReplyDue ? now + SendBackoffSeconds : 0f;
            }
            bool sendingPages = (FullMask(_hostSnapshot.PageCount) & ~_ackedMask) != 0
                && now >= _snapshotSendAt && now >= _snapshotBackoffUntil;
            SendSnapshotPages(now, send);
            if (sendingPages || now >= _samuraiSendAt || now + KeepaliveSeconds < _samuraiSendAt)
                SendSamuraiSnapshot(now, send);
        }

        private void SendSamuraiSnapshot(float now, SendDelegate send)
        {
            short[] units = _hostSnapshot.SamuraiUnits;
            if (units == null) return;
            int count = Math.Min(units.Length, MaxSamuraiEntries);
            Span<byte> packet = stackalloc byte[10 + count * 2];
            WriteHeader(packet, _hostRevision);
            packet[9] = (byte)count;
            for (int i = 0; i < count; i++)
                BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(10 + i * 2), units[i]);
            _samuraiSendAt = now + (send(KindSamuraiSnapshot, packet) ? KeepaliveSeconds : SendBackoffSeconds);
        }

        private void RestartSnapshotSend()
        {
            _ackedMask = 0;
            _unsentMask = _hostSnapshot == null ? 0 : FullMask(_hostSnapshot.PageCount);
            _snapshotSendAt = _samuraiSendAt = 0f;
        }

        private void SendSnapshotPages(float now, SendDelegate send)
        {
            ulong unacked = FullMask(_hostSnapshot.PageCount) & ~_ackedMask;
            if (unacked == 0 || now < _snapshotSendAt || now < _snapshotBackoffUntil) return;
            _unsentMask &= unacked;
            if (_unsentMask == 0) _unsentMask = unacked;
            Span<byte> packet = stackalloc byte[SnapshotBytes + MaxEntriesPerPage * 2];
            WriteHeader(packet, _hostRevision);
            for (int index = 0, sent = 0; _unsentMask != 0 && sent < PagesPerTick; index++)
            {
                ulong bit = 1UL << index;
                if ((_unsentMask & bit) == 0) continue;
                int length = _hostSnapshot.WritePage(packet, index);
                if (!send(KindSnapshot, packet.Slice(0, length)))
                {
                    _snapshotBackoffUntil = now + SendBackoffSeconds;
                    return;
                }
                _unsentMask &= ~bit;
                sent++;
            }
            if (_unsentMask == 0) _snapshotSendAt = now + RetrySeconds;
        }

        internal void ClientTick(float now, int generation, SendDelegate send)
        {
            if (!Bind(Role.Client, generation)) return;
            if (now + SendBackoffSeconds < _ackSendAt) _ackSendAt = now;
            if (now + SendBackoffSeconds < _requestBackoffUntil) _requestBackoffUntil = now;
            if (now < _lastRequestAt) _lastRequestAt = float.NegativeInfinity;

            if (_pendingAckMask != 0 && now >= _ackSendAt)
            {
                Span<byte> ack = stackalloc byte[AckBytes];
                WriteHeader(ack, _receivedRevision);
                for (int index = 0, sent = 0; _pendingAckMask != 0 && sent < PagesPerTick; index++)
                {
                    ulong bit = 1UL << index;
                    if ((_pendingAckMask & bit) == 0) continue;
                    ack[9] = (byte)index;
                    if (!send(KindAck, ack))
                    {
                        _ackSendAt = now + SendBackoffSeconds;
                        break;
                    }
                    _pendingAckMask &= ~bit;
                    sent++;
                }
            }

            float interval = HasSnapshot ? KeepaliveSeconds : RetrySeconds;
            if (now >= _lastRequestAt + interval && now >= _requestBackoffUntil)
            {
                Span<byte> request = stackalloc byte[RequestBytes];
                WriteHeader(request);
                if (send(KindRequest, request)) _lastRequestAt = now;
                else _requestBackoffUntil = now + SendBackoffSeconds;
            }

            if (_pendingBuyId == 0) return;
            if (float.IsNegativeInfinity(_buyStartedAt) || now < _buyStartedAt) _buyStartedAt = now;
            if (now + RetrySeconds < _buySendAt) _buySendAt = now;
            if (now >= _buyStartedAt + BuyTimeoutSeconds)
            {
                FinishBuy(BuyStatus.TimedOut);
                return;
            }
            if (now < _buySendAt) return;

            Span<byte> buy = stackalloc byte[BuyBytes];
            WriteHeader(buy, _pendingBuyId);
            buy[9] = _expectedPrice;
            _buySendAt = now + (send(KindBuyRequest, buy) ? RetrySeconds : SendBackoffSeconds);
        }

        internal bool TryBeginBuy(byte expectedPrice, out uint reqId)
        {
            reqId = 0;
            if (!HasSnapshot || !ClientSnapshot.Shop.Active || !ClientSnapshot.Shop.ShopActive || !ClientSnapshot.Shop.CanPay
                || _pendingBuyId != 0 || _outcome.Status != BuyStatus.None) return false;
            reqId = _pendingBuyId = _nextBuyReqId;
            _nextBuyReqId = NextNonZero(_nextBuyReqId);
            _expectedPrice = expectedPrice;
            _buyStartedAt = _buySendAt = float.NegativeInfinity;
            return true;
        }

        internal bool TryConsumeBuyOutcome(out BuyStatus status, out uint reqId)
        {
            (status, reqId) = _outcome;
            _outcome = default;
            return status != BuyStatus.None;
        }

        private void FinishBuy(BuyStatus status)
        {
            if (_pendingBuyId == 0) return;
            _outcome = (status, _pendingBuyId);
            _pendingBuyId = 0;
        }

        internal void CancelBuy() => FinishBuy(BuyStatus.Cancelled);

        internal void SendShot(in ShotEvent shot, SendDelegate send)
        {
            if (_role != Role.Host || _nonce == 0 || !shot.Valid) return;
            Span<byte> packet = stackalloc byte[ShotBytes];
            WriteHeader(packet, _nextShotSeq);
            _nextShotSeq = NextNonZero(_nextShotSeq);
            shot.Write(packet);
            send(shot.IsBirdshot ? KindBirdshotEvent : KindShotEvent, packet);
        }

        internal bool TryDequeueShotEvent(out ShotEvent shot) => _shots.TryDequeue(out shot);

        internal void OnBindingInvalidated(int playerId, int generation)
        {
            if (playerId == PlayerOne && generation == _peerGeneration) ResetPeerState();
        }

        internal void Reset()
        {
            ResetPeerState();
            _lastBuyNonce = _lastBuyReqId = 0;
        }

        private bool Bind(Role role, int generation)
        {
            if (generation <= 0)
            {
                if (_role != Role.None) ResetPeerState();
                return false;
            }
            if (_role == role && _peerGeneration == generation) return true;
            ResetPeerState();
            _role = role;
            _peerGeneration = generation;
            if (role == Role.Client)
            {
                _nonce = _nextNonce;
                _nextNonce = NextNonZero(_nextNonce);
            }
            return true;
        }

        private void ClearPages()
        {
            _receivedPageMask = _pendingAckMask = 0;
            _receivedUnits = _receivedGuns = 0;
            Array.Clear(_pages, 0, _pages.Length);
        }

        private void ResetPeerState()
        {
            CancelBuy();
            _role = Role.None;
            _peerGeneration = 0;
            _nonce = _hostRevision = _receivedRevision = _receivedShotSeq = 0;
            _ackedMask = _unsentMask = 0;
            _hostSnapshot = ClientSnapshot = null;
            _clientUnits.Clear();
            _clientGuns.Clear();
            _clientRack.Clear();
            _clientSamuraiUnits.Clear();
            _samuraiRevision = _committedRevision = 0;
            ClearPages();
            _shots.Clear();
            _snapshotSendAt = _snapshotBackoffUntil = _ackSendAt = _requestBackoffUntil = 0f;
            _lastRequestAt = float.NegativeInfinity;
            _pendingHostBuy = default;
            _buyReplyDue = false;
            _buyReplyAt = 0f;
            // Retain the last host receipt across a local binding replacement for the same nonce.
        }

        private void WriteHeader(Span<byte> packet, uint id = 0)
        {
            packet[0] = ProtocolVersion;
            BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(1), _nonce);
            if (packet.Length >= 9) BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(5), id);
        }
    }

    private static ulong FullMask(int count) => count == MaxPages ? ulong.MaxValue : (1UL << count) - 1UL;
    private static bool IsNewer(uint value, uint previous) => previous == 0 || unchecked((int)(value - previous)) > 0;
    private static uint NextNonZero(uint value) => value == uint.MaxValue ? 1u : value + 1u;
    private static short ReadId(ReadOnlySpan<byte> packet, int offset) => BinaryPrimitives.ReadInt16LittleEndian(packet.Slice(offset));
    private static float ReadFloat(ReadOnlySpan<byte> packet) => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(packet));
    private static void WriteFloat(Span<byte> packet, float value)
        => BinaryPrimitives.WriteInt32LittleEndian(packet, BitConverter.SingleToInt32Bits(value));
}

#if !MUSKETEER_SYNC_ONLY
#if BIE || (ANDROID && IL2CPP)
internal static class MusketeerNetwork
{
    private static readonly MusketeerSync.Engine Sync = new(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0));
    private static readonly List<Archer> HostUnits = new();
    private static readonly List<DroppableTool> HostGuns = new();
    private static readonly List<short> UnitIds = new(), GunIds = new(), SamuraiIds = new();
    internal static Action<List<Archer>> CopyHostSamuraiUnitsHook;
    private static readonly short[] RackIds = new short[3];
    private static bool _channelRegistered, _wasOnline, _hostDirty = true;
    private static float _nextHostScanAt;
    private static IntPtr _clientLayer, _hostLayer;
    private static MusketeerSync.Snapshot _hostSnapshot;
    private static bool _clearClientVisuals;

    internal static bool IsOnlineClient
    {
        get
        {
            try { return NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth; }
            catch { return false; }
        }
    }

    internal static bool AllowsHostAuthority
    {
        get
        {
            try { return NetworkBigBoss.HasWorldAuth; }
            catch { return false; }
        }
    }

    internal static bool ClientActive => Sync.HasSnapshot && Sync.ClientSnapshot.Shop.Active;
    internal static bool ClientShopActive => ClientActive && Sync.ClientSnapshot.Shop.ShopActive;
    internal static bool ClientShopCanPay => ClientShopActive && Sync.ClientSnapshot.Shop.CanPay;
    internal static Vector3 ClientShopPosition
        => new(Sync.ClientSnapshot.Shop.X, Sync.ClientSnapshot.Shop.Y, Sync.ClientSnapshot.Shop.Z);
    internal static string ClientStatusText => !Sync.HasSnapshot ? "等待主机同步火铳手"
        : !ClientActive ? "主机火铳手功能未启用" : !ClientShopActive ? "等待主机火铳铺"
        : ClientShopCanPay ? "火铳铺：4 金币" : "主机火铳铺暂不可购买";

    private static short DynamicId(Component actor)
    {
        try
        {
            return actor == null ? (short)-1
                : NetworkPostbox.Instance?.GetHeaderFromDynamicObject(actor.gameObject, tolerateFaults: true)?.NetID ?? -1;
        }
        catch { return -1; }
    }

    internal static bool IsClientMusketeer(Archer archer)
        => ClientActive && Sync.IsClientUnit(DynamicId(archer)) && MusketeerAccess.InWorld(archer);
    internal static bool IsClientSamuraiMusketeer(Archer archer)
        => ClientActive && Sync.IsClientSamuraiUnit(DynamicId(archer)) && MusketeerAccess.InWorld(archer);
    internal static bool IsClientGun(DroppableTool gun)
        => ClientActive && Sync.IsClientGun(DynamicId(gun)) && MusketeerAccess.InWorld(gun);
    internal static bool IsClientRackGun(DroppableTool gun)
        => ClientShopActive && Sync.IsClientRackGun(DynamicId(gun)) && !gun.pickedUp && MusketeerAccess.InWorld(gun);

    private static T Resolve<T>(short id) where T : Component
    {
        if (id < 0) return null;
        var root = NetworkPostbox.Instance?.GetHeaderFromID(id, CRPCType.Dynamic)?.referencedGO;
        return root != null ? root.GetComponent<T>() : null;
    }

    internal static void SyncClientUnitVisuals()
    {
        if (!ClientActive) return;
        foreach (short id in Sync.ClientSnapshot.Units)
        {
            var archer = Resolve<Archer>(id);
            if (MusketeerAccess.InWorld(archer) && !MusketeerVisuals.HasVisual(archer))
                MusketeerVisuals.Apply(archer);
        }
    }

    internal static void CopyClientGuns(List<DroppableTool> destination)
    {
        destination.Clear();
        if (!ClientActive) return;
        foreach (short id in Sync.ClientSnapshot.Guns)
        {
            var gun = Resolve<DroppableTool>(id);
            if (MusketeerAccess.InWorld(gun)) destination.Add(gun);
        }
    }

    internal static bool TryBeginClientBuy(byte expectedPrice, out uint reqId)
    {
        reqId = 0;
        return IsOnlineClient && Sync.TryBeginBuy(expectedPrice, out reqId);
    }

    internal static void CancelClientBuy()
    {
        Sync.CancelBuy();
        ConsumeBuyOutcome();
    }

    internal static void NotifyHostDirty() => _hostDirty = true;

    internal static void BroadcastHostShot(Archer archer, Vector2 origin, float facing, Vector2 direction,
        float range, float nextEligible, bool isBirdshot = false)
    {
        try
        {
            if (!NetworkBigBoss.IsOnline || !NetworkBigBoss.HasWorldAuth || !NetworkBigBoss.IsClientPresent) return;
            var shot = new MusketeerSync.ShotEvent(DynamicId(archer), origin.x, origin.y, facing, direction.x,
                direction.y, range, Math.Clamp(nextEligible - Time.time, 0f, 60f), isBirdshot);
            Sync.SendShot(in shot, Send);
        }
        catch { }
    }

    internal static void Tick()
    {
        try
        {
            if (!_channelRegistered)
            {
                CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelMusketeer, Receive,
                    OnBindingInvalidated, OnSessionReset);
                _channelRegistered = true;
            }
            if (!NetworkBigBoss.IsOnline)
            {
                if (_wasOnline) OnSessionReset();
                ClearClientVisuals();
                ConsumeBuyOutcome();
                return;
            }

            _wasOnline = true;
            float now = Time.unscaledTime;
            var world = MusketeerAccess.World;
            IntPtr layer = world != null ? world.Pointer : IntPtr.Zero;
            CoopRpcTransport.TryGetBindingGeneration(MusketeerSync.PlayerOne, out int generation);
            if (AllowsHostAuthority)
            {
                if (layer != _hostLayer) NotifyHostDirty();
                _hostLayer = layer;
                if (_clientLayer != IntPtr.Zero) _clearClientVisuals = true;
                _clientLayer = IntPtr.Zero;
                Sync.HostTick(now, generation, CaptureHostSnapshot, TryExecuteHostBuy, Send);
                ClearClientVisuals();
                ConsumeBuyOutcome();
                return;
            }

            if (_clientLayer != layer)
            {
                if (_clientLayer != IntPtr.Zero)
                {
                    MusketeerShop.CancelClientPurchase();
                    Sync.Reset();
                    _clearClientVisuals = true;
                }
                _clientLayer = layer;
            }
            Sync.ClientTick(now, layer == IntPtr.Zero ? 0 : generation, Send);
            ClearClientVisuals();
            ConsumeBuyOutcome();

            bool clientPlaying = ClientActive
                && Managers.Inst?.game?.state is Game.State.Playing or Game.State.NetworkClientPlaying;
            while (Sync.TryDequeueShotEvent(out var shot))
            {
                if (!clientPlaying) continue;
                var archer = Resolve<Archer>(shot.ShooterNetId);
                if (IsClientMusketeer(archer))
                {
                    if (!MusketeerVisuals.HasVisual(archer)) MusketeerVisuals.Apply(archer);
                    MusketeerVisuals.NotifyShot(archer, Time.time + shot.Delay);
                }
                MusketeerCombat.SpawnClientShotVisual(world, new Vector2(shot.X, shot.Y), shot.Facing,
                    new Vector2(shot.DirX, shot.DirY), shot.Range, shot.IsBirdshot);
            }
            MusketeerCombat.Tick(Time.deltaTime, clientPlaying);
        }
        catch { }
    }

    private static MusketeerSync.Snapshot CaptureHostSnapshot(float now)
    {
        if (now + MusketeerSync.HostScanSeconds < _nextHostScanAt) _nextHostScanAt = now;
        if (!_hostDirty && now < _nextHostScanAt) return _hostSnapshot;

        bool active = MusketeerAccess.Enabled;
        bool shopActive = false, canPay = false;
        float x = 0f, y = 0f, z = 0f;
        Array.Fill(RackIds, (short)-1);
        UnitIds.Clear();
        GunIds.Clear();
        SamuraiIds.Clear();
        if (active)
        {
            MusketeerShop.TryGetHostShopSnapshot(out shopActive, out canPay, out x, out y, out z);
            MusketeerIdentity.CopyUnits(HostUnits);
            MusketeerIdentity.CopyGuns(HostGuns);
            foreach (var unit in HostUnits)
            {
                short id = DynamicId(unit);
                if (id >= 0) UnitIds.Add(id);
            }
            foreach (var gun in HostGuns)
            {
                short id = DynamicId(gun);
                if (id < 0) continue;
                GunIds.Add(id);
                int slot = MusketeerIdentity.StockSlot(gun);
                if (shopActive && slot >= 0 && slot < RackIds.Length) RackIds[slot] = id;
            }
            HostUnits.Clear();
            CopyHostSamuraiUnitsHook?.Invoke(HostUnits);
            foreach (var unit in HostUnits)
            {
                short id = DynamicId(unit);
                if (id < 0) continue;
                if (!UnitIds.Contains(id)) UnitIds.Add(id);
                if (!SamuraiIds.Contains(id)) SamuraiIds.Add(id);
            }
            SamuraiIds.Sort();
            HostUnits.Clear();
            HostGuns.Clear();
            UnitIds.Sort();
            GunIds.Sort();
        }

        byte flags = (byte)((active ? MusketeerSync.FlagActive : 0) | (shopActive ? MusketeerSync.FlagShopActive : 0)
            | (canPay ? MusketeerSync.FlagShopCanPay : 0));
        var shop = new MusketeerSync.ShopState(flags, x, y, z, RackIds[0], RackIds[1], RackIds[2]);
        _hostSnapshot = new MusketeerSync.Snapshot(shop, UnitIds.ToArray(), GunIds.ToArray(),
            CopyHostSamuraiUnitsHook == null ? null : SamuraiIds.ToArray());
        _hostDirty = false;
        _nextHostScanAt = now + MusketeerSync.HostScanSeconds;
        return _hostSnapshot;
    }

    private static bool TryExecuteHostBuy(byte expectedPrice)
    {
        if (!MusketeerShop.TryServeRemotePurchase(expectedPrice)) return false;
        NotifyHostDirty();
        return true;
    }

    private static bool Send(byte kind, ReadOnlySpan<byte> payload)
        => CoopRpcTransport.Enqueue(MusketeerSync.PlayerOne, CoopRpcTransport.ChannelMusketeer, kind, payload);

    private static void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> payload)
        => Sync.Receive(playerId, generation, kind, payload);

    private static void OnBindingInvalidated(int playerId, int generation)
    {
        Sync.OnBindingInvalidated(playerId, generation);
        if (playerId != MusketeerSync.PlayerOne) return;
        if (_clientLayer != IntPtr.Zero) _clearClientVisuals = true;
        NotifyHostDirty();
    }

    private static void ConsumeBuyOutcome()
    {
        if (Sync.TryConsumeBuyOutcome(out var status, out uint reqId))
            MusketeerShop.ApplyClientBuyOutcome(status, reqId);
    }

    private static void OnSessionReset()
    {
        Sync.Reset();
        _wasOnline = false;
        if (_clientLayer != IntPtr.Zero) _clearClientVisuals = true;
        _clientLayer = _hostLayer = IntPtr.Zero;
        NotifyHostDirty();
    }

    private static void ClearClientVisuals()
    {
        if (!_clearClientVisuals) return;
        _clearClientVisuals = false;
        MusketeerCombat.ResetPool();
        MusketeerVisuals.Clear();
        MusketeerGunVisuals.ClearClientVisuals();
    }
}
#endif
#endif
