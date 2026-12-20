using System;
using System.Buffers.Binary;
#if BIE || ANDROID
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class HeroArcherSync
{
    internal const byte ProtocolVersion = 1;
    internal const int PlayerOne = 1;
    internal const float RetrySeconds = 2f, KeepaliveSeconds = 5f, SendBackoffSeconds = 0.5f, BuyTimeoutSeconds = 8f;

    internal const byte KindRequest = 1, KindSnapshot = 2, KindBuyRequest = 3, KindBuyResult = 4, KindAck = 5;
    internal const byte FlagActive = 1, FlagShopActive = 2, FlagShopCanPay = 4, FlagLeftFallen = 8, FlagRightFallen = 16;
    private const byte SnapshotFlags = FlagActive | FlagShopActive | FlagShopCanPay | FlagLeftFallen | FlagRightFallen;
    private const int RequestBytes = 5, SnapshotBytes = 28, BuyBytes = 10, AckBytes = 9;

    internal enum BuyStatus { None, Approved, Rejected, TimedOut, Cancelled }

    internal readonly struct Snapshot
    {
        internal readonly bool Active, ShopActive, ShopCanPay, LeftFallen, RightFallen;
        internal readonly short LeftNetId, RightNetId;
        internal readonly byte LeftSeat, RightSeat;
        internal readonly float ShopX, ShopY, ShopZ;

        internal Snapshot(bool active, bool shopActive, bool shopCanPay, bool leftFallen, bool rightFallen,
            short leftNetId, short rightNetId, byte leftSeat, byte rightSeat, float shopX, float shopY, float shopZ)
        {
            (Active, ShopActive, ShopCanPay, LeftFallen, RightFallen) = (active, shopActive, shopCanPay, leftFallen, rightFallen);
            (LeftNetId, RightNetId, LeftSeat, RightSeat) = (leftNetId, rightNetId, leftSeat, rightSeat);
            (ShopX, ShopY, ShopZ) = shopActive ? (shopX, shopY, shopZ) : (0f, 0f, 0f);
        }

        internal byte Flags => (byte)((Active ? FlagActive : 0) | (ShopActive ? FlagShopActive : 0)
            | (ShopCanPay ? FlagShopCanPay : 0) | (LeftFallen ? FlagLeftFallen : 0) | (RightFallen ? FlagRightFallen : 0));

        internal bool Matches(in Snapshot other)
            => Flags == other.Flags && LeftNetId == other.LeftNetId && RightNetId == other.RightNetId
                && LeftSeat == other.LeftSeat && RightSeat == other.RightSeat
                && ShopX == other.ShopX && ShopY == other.ShopY && ShopZ == other.ShopZ;

        internal void Write(Span<byte> packet)
        {
            packet[9] = Flags;
            BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(10), LeftNetId);
            BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(12), RightNetId);
            packet[14] = LeftSeat;
            packet[15] = RightSeat;
            WriteFloat(packet.Slice(16), ShopX);
            WriteFloat(packet.Slice(20), ShopY);
            WriteFloat(packet.Slice(24), ShopZ);
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out Snapshot snapshot)
        {
            snapshot = default;
            byte flags = packet[9], leftSeat = packet[14], rightSeat = packet[15];
            if ((flags & ~SnapshotFlags) != 0 || leftSeat > 3 || rightSeat > 3) return false;
            bool shopActive = (flags & FlagShopActive) != 0;
            float x = ReadFloat(packet.Slice(16)), y = ReadFloat(packet.Slice(20)), z = ReadFloat(packet.Slice(24));
            if (shopActive && (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))) return false;
            snapshot = new Snapshot((flags & FlagActive) != 0, shopActive, (flags & FlagShopCanPay) != 0,
                (flags & FlagLeftFallen) != 0, (flags & FlagRightFallen) != 0,
                BinaryPrimitives.ReadInt16LittleEndian(packet.Slice(10)), BinaryPrimitives.ReadInt16LittleEndian(packet.Slice(12)),
                leftSeat, rightSeat, x, y, z);
            return true;
        }

        private static float ReadFloat(ReadOnlySpan<byte> packet)
            => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(packet));

        private static void WriteFloat(Span<byte> packet, float value)
            => BinaryPrimitives.WriteInt32LittleEndian(packet, BitConverter.SingleToInt32Bits(value));
    }

    internal sealed class Engine
    {
        internal delegate bool SendDelegate(byte kind, ReadOnlySpan<byte> payload);
        private enum Role { None, Host, Client }

        private Role _role;
        private int _peerGeneration;
        private uint _nextNonce, _nonce;
        private uint _nextHostRevision = 1, _hostRevision, _ackedRevision;
        private Snapshot _hostSnapshot;
        private float _snapshotSendAt, _snapshotBackoffUntil;

        private uint _receivedRevision;
        private bool _pendingAck;
        private float _ackSendAt, _lastRequestAt, _requestBackoffUntil;
        internal bool HasSnapshot { get; private set; }
        internal Snapshot ClientSnapshot { get; private set; }

        private (uint Id, byte Price) _pendingHostBuy;
        private uint _lastBuyNonce, _lastBuyReqId;
        private bool _lastBuyApproved, _buyReplyDue;
        private float _buyReplyAt;

        private uint _nextBuyReqId = 1, _pendingBuyId;
        private byte _expectedPrice;
        private float _buyStartedAt, _buySendAt;
        private (BuyStatus Status, uint Id) _outcome;

        internal Engine(uint initialNonce = 1) => _nextNonce = initialNonce == 0 ? 1u : initialNonce;

        internal void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> payload)
        {
            if (playerId != PlayerOne || generation != _peerGeneration || _role == Role.None
                || payload.Length < RequestBytes || payload[0] != ProtocolVersion) return;

            uint nonce = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(1));
            if (nonce == 0) return;

            if (kind == KindRequest && _role == Role.Host && payload.Length == RequestBytes)
            {
                if (nonce != _nonce)
                {
                    _nonce = nonce;
                    _pendingHostBuy = default;
                    _buyReplyDue = false;
                    _buyReplyAt = 0f;
                    if (nonce != _lastBuyNonce) _lastBuyReqId = 0;
                }
                _ackedRevision = 0;
                _snapshotSendAt = 0f;
                return;
            }

            if (nonce != _nonce || payload.Length < AckBytes) return;
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(5));
            if (id == 0) return;
            if (_role == Role.Host)
            {
                if (kind == KindAck && payload.Length == AckBytes && id <= _hostRevision)
                    _ackedRevision = Math.Max(_ackedRevision, id);
                else if (kind == KindBuyRequest && payload.Length == BuyBytes)
                {
                    if (id == _lastBuyReqId) _buyReplyDue = true;
                    else if (_pendingHostBuy.Id == 0
                        && (_lastBuyReqId == 0 || unchecked((int)(id - _lastBuyReqId)) > 0))
                        _pendingHostBuy = (id, payload[9]);
                }
                return;
            }

            if (kind == KindSnapshot && payload.Length == SnapshotBytes && id >= _receivedRevision
                && Snapshot.TryRead(payload, out var snapshot))
            {
                _pendingAck = true;
                if (id == _receivedRevision) return;
                _receivedRevision = id;
                ClientSnapshot = snapshot;
                HasSnapshot = true;
            }
            else if (kind == KindBuyResult && payload.Length == BuyBytes && payload[9] <= 1 && id == _pendingBuyId)
                FinishBuy(payload[9] == 1 ? BuyStatus.Approved : BuyStatus.Rejected);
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
            if (_hostRevision == 0 || purchased || !_hostSnapshot.Matches(snapshot))
            {
                _hostSnapshot = snapshot;
                _hostRevision = _nextHostRevision;
                _nextHostRevision = NextNonZero(_nextHostRevision);
                _snapshotSendAt = 0f;
            }

            if (_nonce == 0) return;
            if (_ackedRevision != _hostRevision && now >= _snapshotSendAt && now >= _snapshotBackoffUntil)
            {
                Span<byte> packet = stackalloc byte[SnapshotBytes];
                WriteHeader(packet, _hostRevision);
                _hostSnapshot.Write(packet);
                if (send(KindSnapshot, packet)) _snapshotSendAt = now + RetrySeconds;
                else _snapshotBackoffUntil = now + SendBackoffSeconds;
            }
            if (_buyReplyDue && now >= _buyReplyAt)
            {
                Span<byte> result = stackalloc byte[BuyBytes];
                WriteHeader(result, _lastBuyReqId);
                result[9] = _lastBuyApproved ? (byte)1 : (byte)0;
                _buyReplyDue = !send(KindBuyResult, result);
                _buyReplyAt = _buyReplyDue ? now + SendBackoffSeconds : 0f;
            }
        }

        internal void ClientTick(float now, int generation, SendDelegate send)
        {
            if (!Bind(Role.Client, generation)) return;
            if (now + SendBackoffSeconds < _ackSendAt) _ackSendAt = now;
            if (now + SendBackoffSeconds < _requestBackoffUntil) _requestBackoffUntil = now;
            if (now < _lastRequestAt) _lastRequestAt = float.NegativeInfinity;

            if (_pendingAck && now >= _ackSendAt)
            {
                Span<byte> ack = stackalloc byte[AckBytes];
                WriteHeader(ack, _receivedRevision);
                _pendingAck = !send(KindAck, ack);
                _ackSendAt = _pendingAck ? now + SendBackoffSeconds : 0f;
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
            // The first Tick owns both the send schedule and the timeout clock.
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
            if (!HasSnapshot || !ClientSnapshot.Active || !ClientSnapshot.ShopActive || !ClientSnapshot.ShopCanPay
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
                ResetPeerState();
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

        private void ResetPeerState()
        {
            CancelBuy();
            _role = Role.None;
            _peerGeneration = 0;
            _nonce = _hostRevision = _ackedRevision = _receivedRevision = 0;
            _hostSnapshot = ClientSnapshot = default;
            _snapshotSendAt = _snapshotBackoffUntil = 0f;
            HasSnapshot = _pendingAck = false;
            _ackSendAt = _requestBackoffUntil = 0f;
            _lastRequestAt = float.NegativeInfinity;
            _pendingHostBuy = default;
            _buyReplyDue = false;
            _buyReplyAt = 0f;
            // A local binding replacement can leave the remote client and its purchase alive.
            // Keep the last receipt for the same nonce until the session or peer nonce changes.
        }

        private void WriteHeader(Span<byte> packet, uint id = 0)
        {
            packet[0] = ProtocolVersion;
            BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(1), _nonce);
            if (packet.Length >= AckBytes) BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(5), id);
        }

        private static uint NextNonZero(uint value) => value == uint.MaxValue ? 1u : value + 1u;
    }
}

#if !HERO_ARCHER_SYNC_ONLY
internal static class HeroArcherNetwork
{
    internal const int ProtocolVersion = 1;
    internal const bool OnlineProtocolImplemented = true;
    internal const string Status = "主机权威英雄身份、商店与招募同步（协议 1）";

    internal static bool AllowsLocalHero
    {
        get
        {
            try { return NetworkBigBoss.HasWorldAuth; }
            catch { return false; }
        }
    }

#if BIE || ANDROID
    private const float HostScanSeconds = 0.15f;
    private static readonly HeroArcherSync.Engine Sync = new(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0));
    private static bool _channelRegistered, _wasOnline, _hostDirty = true;
    private static float _nextHostScanAt;
    private static IntPtr _clientLayer;
    private static HeroArcherSync.Snapshot _hostSnapshot;

    internal static bool IsOnlineClient
    {
        get
        {
            try { return NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth; }
            catch { return false; }
        }
    }

    internal static bool AllowsHeroPresentation
    {
        get
        {
            try { return NetworkBigBoss.HasWorldAuth || (NetworkBigBoss.IsOnline && ClientActive); }
            catch { return false; }
        }
    }

    internal static bool ClientActive => Sync.HasSnapshot && Sync.ClientSnapshot.Active;
    internal static short ClientLeftNetId => ClientActive ? Sync.ClientSnapshot.LeftNetId : (short)-1;
    internal static short ClientRightNetId => ClientActive ? Sync.ClientSnapshot.RightNetId : (short)-1;
    internal static bool ClientShopActive => ClientActive && Sync.ClientSnapshot.ShopActive;
    internal static bool ClientShopCanPay => ClientShopActive && Sync.ClientSnapshot.ShopCanPay;
    internal static bool ClientCanPayShop => ClientShopCanPay;
    internal static Vector3 ClientShopPosition => new(Sync.ClientSnapshot.ShopX, Sync.ClientSnapshot.ShopY, Sync.ClientSnapshot.ShopZ);
    internal static HeroShopSeatState ClientLeftSeatState => ClientSeatStateForSide(-1);
    internal static HeroShopSeatState ClientRightSeatState => ClientSeatStateForSide(1);
    internal static bool ClientLeftFallen => ClientActive && Sync.ClientSnapshot.LeftFallen;
    internal static bool ClientRightFallen => ClientActive && Sync.ClientSnapshot.RightFallen;
    internal static bool ClientFallenForSide(int side) => side == -1 ? ClientLeftFallen : side == 1 && ClientRightFallen;
    internal static HeroShopSeatState ClientSeatStateForSide(int side) => !ClientActive ? HeroShopSeatState.Unavailable
        : side == -1 ? (HeroShopSeatState)Sync.ClientSnapshot.LeftSeat
        : side == 1 ? (HeroShopSeatState)Sync.ClientSnapshot.RightSeat : HeroShopSeatState.Unavailable;

    internal static string ClientStatusText => !Sync.HasSnapshot ? "等待主机同步英雄"
        : !ClientActive ? "主机英雄功能未启用" : !ClientShopActive ? "等待主机英雄商店"
        : ClientCanPayShop ? "8 金币训练英雄弓手" : "主机暂不可招募";

    internal static bool IsClientHero(Archer archer) => ClientHeroSide(archer) != 0;
    internal static bool IsClientHeroCharacter(Character character) => ClientHeroSideOf(character) != 0;
    internal static int ClientHeroSide(Archer archer) => ClientHeroSideOf(archer);

    private static int ClientHeroSideOf(Component actor)
    {
        try
        {
            if (!ClientActive || actor == null || !OptionalQoLScope.IsCurrent(actor)) return 0;
            var id = NetworkPostbox.Instance?.GetHeaderFromDynamicObject(actor.gameObject, tolerateFaults: true)?.NetID ?? -1;
            if (id == -1) return 0;
            return id == ClientLeftNetId ? -1 : id == ClientRightNetId ? 1 : 0;
        }
        catch { return 0; }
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

    internal static void Tick()
    {
        try
        {
            if (!_channelRegistered)
            {
                CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelHeroArcher, Receive,
                    OnBindingInvalidated, OnSessionReset);
                _channelRegistered = true;
            }
            if (!NetworkBigBoss.IsOnline)
            {
                if (_wasOnline) OnSessionReset();
                return;
            }
            _wasOnline = true;
            float now;
            try { now = Time.unscaledTime; }
            catch { now = 0f; }
            CoopRpcTransport.TryGetBindingGeneration(HeroArcherSync.PlayerOne, out int generation);
            if (NetworkBigBoss.HasWorldAuth)
            {
                Sync.HostTick(now, generation, CaptureHostSnapshot, TryExecuteHostBuy, Send);
            }
            else
            {
                IntPtr layer = Managers.Inst?.world?.gameLayer?.Pointer ?? IntPtr.Zero;
                if (_clientLayer != IntPtr.Zero && layer != _clientLayer)
                {
                    HeroShop.CancelClientPurchase();
                    Sync.Reset();
                }
                _clientLayer = layer;
                Sync.ClientTick(now, generation, Send);
            }
            ConsumeBuyOutcome();
        }
        catch { }
    }

    private static HeroArcherSync.Snapshot CaptureHostSnapshot(float now)
    {
        if (now + HostScanSeconds < _nextHostScanAt) _nextHostScanAt = now;
        if (!_hostDirty && now < _nextHostScanAt) return _hostSnapshot;

        bool active = HeroArcherRuntime.Enabled;
        short left = -1, right = -1;
        bool shopActive = false, canPay = false;
        float x = 0f, y = 0f, z = 0f;
        if (active)
        {
            HeroArcherRuntime.TryGetHostHeroNetIds(out left, out right);
            HeroShop.TryGetHostShopSnapshot(out shopActive, out canPay, out x, out y, out z);
        }
        _hostSnapshot = new HeroArcherSync.Snapshot(active, shopActive, canPay,
            active && HeroRecruitment.HasFallenSeat(-1), active && HeroRecruitment.HasFallenSeat(1), left, right,
            active ? (byte)HeroRecruitment.GetShopSeatState(-1) : (byte)0,
            active ? (byte)HeroRecruitment.GetShopSeatState(1) : (byte)0, x, y, z);
        _hostDirty = false;
        _nextHostScanAt = now + HostScanSeconds;
        return _hostSnapshot;
    }

    private static bool TryExecuteHostBuy(byte expectedPrice)
    {
        if (expectedPrice != HeroShop.Price || !HeroShop.CanServeRemotePurchase() || !HeroRecruitment.TryPurchase(out _)) return false;
        NotifyHostDirty();
        return true;
    }

    private static bool Send(byte kind, ReadOnlySpan<byte> payload)
        => CoopRpcTransport.Enqueue(HeroArcherSync.PlayerOne, CoopRpcTransport.ChannelHeroArcher, kind, payload);

    private static void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> payload)
    {
        try { Sync.Receive(playerId, generation, kind, payload); }
        catch { }
    }

    private static void OnBindingInvalidated(int playerId, int generation)
    {
        try
        {
            Sync.OnBindingInvalidated(playerId, generation);
            if (playerId == HeroArcherSync.PlayerOne) NotifyHostDirty();
        }
        catch { }
    }

    private static void ConsumeBuyOutcome()
    {
        if (Sync.TryConsumeBuyOutcome(out var status, out uint reqId))
            HeroShop.ApplyClientBuyOutcome(status, reqId);
    }

    private static void OnSessionReset()
    {
        try { HeroShop.CancelClientPurchase(); }
        catch { }
        finally
        {
            Sync.Reset();
            _wasOnline = false;
            _clientLayer = IntPtr.Zero;
            NotifyHostDirty();
        }
    }
#endif
}
#endif
