using System;
using System.Buffers.Binary;
using System.Collections.Generic;
#if !HEAVY_SHIELD_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class HeavyShieldSync
{
    internal const byte ProtocolVersion = 1;
    internal const int PlayerOne = 1, MaxSoldiers = 4, ActionEventCapacity = 32, SnapshotBytes = 44;
    internal const float RetrySeconds = 2f, KeepaliveSeconds = 5f, SendBackoffSeconds = .5f,
        BuyTimeoutSeconds = 8f, HostScanSeconds = .15f;
    internal const byte KindRequest = 1, KindSnapshot = 2, KindBuyRequest = 3, KindBuyResult = 4,
        KindAck = 5, KindActionEvent = 6;
    private const int RequestBytes = 5, AckBytes = 9, BuyRequestBytes = 11, BuyResultBytes = 10, ActionBytes = 12;

    [Flags]
    internal enum Flags : byte
    {
        Active = 1, ShopActive = 2, MoldUnlocked = 4, LeftExtra = 8, RightExtra = 16,
        QuotaReady = 32, QuotaUnknown = 64, ShopOccupied = 128
    }

    internal enum BuyStatus { None, Approved, Rejected, TimedOut, Cancelled }
    internal enum ActionKind : byte { Equip = 1, Stow, Block, Bash, Break, BashWave }
    internal readonly record struct ActionEvent(short NetId, ActionKind Kind)
    {
        internal bool Valid => NetId >= 0 && Kind is >= ActionKind.Equip and <= ActionKind.BashWave;
    }

    internal readonly record struct Soldier(short NetId, byte StanceWear, byte FacingFlags)
    {
        internal byte Stance => (byte)(StanceWear & 15);
        internal byte Wear => (byte)(StanceWear >> 4);
        internal int Facing => (FacingFlags & 1) != 0 ? 1 : -1;
        internal bool Threatened => (FacingFlags & 2) != 0;
        internal bool MotionKnown => (FacingFlags & 4) != 0;
        internal bool Right => (FacingFlags & 8) != 0;
        internal bool Valid => Stance <= 4 && Wear <= 3 && (FacingFlags & ~15) == 0;
    }

    // PaidBowSide packs Right in bit 0 and Parked in bit 1.
    internal readonly record struct Shop(Flags Flags, byte PointMask, byte Counts, float X, float Y, float Z,
        short PaidBowNetId, byte PaidBowSide)
    {
        internal bool Has(Flags flag) => (Flags & flag) != 0;
        internal int LeftOccupied => Counts & 15;
        internal int RightOccupied => Counts >> 4;
        internal bool CanPay(byte kind) => Has(Flags.Active) && Has(Flags.ShopActive)
            && kind < 5 && (PointMask & (1 << kind)) != 0;
    }

    internal sealed class Snapshot
    {
        internal readonly Shop Shop;
        internal readonly Soldier[] Soldiers;

        internal Snapshot(Shop shop, Soldier[] soldiers) => (Shop, Soldiers) = (shop, soldiers);
        internal bool Matches(Snapshot other)
            => other != null && Shop == other.Shop && Soldiers.AsSpan().SequenceEqual(other.Soldiers);

        internal void Write(Span<byte> packet)
        {
            packet[9] = (byte)Shop.Flags;
            packet[10] = Shop.PointMask;
            packet[11] = Shop.Counts;
            WriteFloat(packet.Slice(12), Shop.X);
            WriteFloat(packet.Slice(16), Shop.Y);
            WriteFloat(packet.Slice(20), Shop.Z);
            BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(24), Shop.PaidBowNetId);
            packet[26] = Shop.PaidBowSide;
            packet[27] = (byte)Soldiers.Length;
            for (int i = 0; i < MaxSoldiers; i++)
            {
                var slot = i < Soldiers.Length ? Soldiers[i] : new Soldier(-1, 0, 0);
                int offset = 28 + i * 4;
                BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(offset), slot.NetId);
                packet[offset + 2] = slot.StanceWear;
                packet[offset + 3] = slot.FacingFlags;
            }
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out Snapshot snapshot)
        {
            snapshot = null;
            if (packet.Length != SnapshotBytes || packet[0] != ProtocolVersion) return false;
            var shop = new Shop((Flags)packet[9], packet[10], packet[11],
                ReadFloat(packet.Slice(12)), ReadFloat(packet.Slice(16)), ReadFloat(packet.Slice(20)),
                ReadId(packet.Slice(24)), packet[26]);
            int count = packet[27];
            if ((shop.PointMask & ~31) != 0 || shop.LeftOccupied > 2 || shop.RightOccupied > 2
                || shop.PaidBowNetId < -1 || shop.PaidBowSide > 3 || count > MaxSoldiers
                || (shop.PaidBowNetId < 0 && (shop.PaidBowSide & 2) != 0)
                || (shop.Has(Flags.ShopActive) && (!float.IsFinite(shop.X) || !float.IsFinite(shop.Y) || !float.IsFinite(shop.Z))))
                return false;

            var soldiers = count == 0 ? Array.Empty<Soldier>() : new Soldier[count];
            for (int i = 0; i < MaxSoldiers; i++)
            {
                int offset = 28 + i * 4;
                var slot = new Soldier(ReadId(packet.Slice(offset)), packet[offset + 2], packet[offset + 3]);
                if (!slot.Valid || (i < count ? slot.NetId < 0 : slot.NetId != -1)) return false;
                if (i >= count) continue;
                for (int previous = 0; previous < i; previous++)
                    if (soldiers[previous].NetId == slot.NetId) return false;
                soldiers[i] = slot;
            }
            snapshot = new Snapshot(shop, soldiers);
            return true;
        }
    }

    internal sealed class Engine
    {
        internal delegate bool SendDelegate(byte kind, ReadOnlySpan<byte> payload);
        private enum Role { None, Host, Client }

        private Role _role;
        private int _generation;
        private uint _nextNonce, _nonce;
        private uint _nextHostRevision = 1, _hostRevision, _clientRevision;
        private uint _nextActionSeq = 1, _clientActionSeq;
        private bool _snapshotAcked, _snapshotSendFailed, _ackDue;
        private Snapshot _hostSnapshot;
        internal Snapshot ClientSnapshot { get; private set; }
        private readonly Queue<ActionEvent> _actions = new(ActionEventCapacity);

        private float _lastTickAt = float.NegativeInfinity;
        private float _snapshotAt, _requestBackoffAt, _ackAt, _replyAt, _buyAt, _buyExpiresAt;
        private float _lastRequestAt = float.NegativeInfinity;
        private (uint Id, byte Kind, byte Price) _hostBuy;
        private uint _lastBuyNonce, _lastBuyReqId;
        private bool _lastBuyApproved, _replyDue;
        private uint _nextBuyId = 1, _buyId;
        private byte _buyKind, _buyPrice;
        private (BuyStatus Status, uint Id) _outcome;

        internal Engine(uint initialNonce = 1) => _nextNonce = initialNonce == 0 ? 1u : initialNonce;

        internal void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> packet)
        {
            if (playerId != PlayerOne || generation != _generation || _role == Role.None
                || packet.Length < RequestBytes || packet[0] != ProtocolVersion) return;
            uint nonce = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(1));
            if (nonce == 0) return;
            if (_role == Role.Host && kind == KindRequest && packet.Length == RequestBytes)
            {
                if (_nonce != 0 && !IsNewer(nonce, _nonce)) return;
                _nonce = nonce;
                _snapshotAcked = _replyDue = false;
                _snapshotAt = _replyAt = float.NegativeInfinity;
                _hostBuy = default;
                return;
            }

            if (nonce != _nonce || packet.Length < AckBytes) return;
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(5));
            if (id == 0) return;
            if (_role == Role.Host)
            {
                if (kind == KindAck && packet.Length == AckBytes && id == _hostRevision)
                    _snapshotAcked = true;
                else if (kind == KindBuyRequest && packet.Length == BuyRequestBytes && packet[9] < 5)
                {
                    uint previous = _lastBuyNonce == nonce ? _lastBuyReqId : 0;
                    if (id == previous) _replyDue = true;
                    else if (_hostBuy.Id == 0 && IsNewer(id, previous)) _hostBuy = (id, packet[9], packet[10]);
                }
                return;
            }

            if (kind == KindSnapshot && (id == _clientRevision || IsNewer(id, _clientRevision))
                && Snapshot.TryRead(packet, out var snapshot))
            {
                if (id != _clientRevision) ClientSnapshot = snapshot;
                _clientRevision = id;
                _ackDue = true;
            }
            else if (kind == KindBuyResult && packet.Length == BuyResultBytes && packet[9] <= 1 && id == _buyId)
                FinishBuy(packet[9] == 1 ? BuyStatus.Approved : BuyStatus.Rejected);
            else if (kind == KindActionEvent && packet.Length == ActionBytes && IsNewer(id, _clientActionSeq))
            {
                var action = new ActionEvent(ReadId(packet.Slice(9)), (ActionKind)packet[11]);
                if (!action.Valid) return;
                _clientActionSeq = id;
                if (_actions.Count == ActionEventCapacity) _actions.Dequeue();
                _actions.Enqueue(action);
            }
        }

        internal void HostTick(float now, int generation, Func<float, Snapshot> capture,
            Func<byte, byte, bool> executeBuy, SendDelegate send)
        {
            if (!Bind(Role.Host, generation)) return;
            ObserveClock(now);
            bool purchased = false;
            if (_hostBuy.Id != 0)
            {
                var buy = _hostBuy;
                _hostBuy = default;
                purchased = executeBuy(buy.Kind, buy.Price);
                (_lastBuyNonce, _lastBuyReqId, _lastBuyApproved) = (_nonce, buy.Id, purchased);
                _replyDue = true;
            }

            if (_nonce == 0) return;
            var snapshot = capture(now);
            if (purchased || _hostSnapshot == null || !_hostSnapshot.Matches(snapshot))
            {
                _hostSnapshot = snapshot;
                _hostRevision = _nextHostRevision;
                _nextHostRevision = NextNonZero(_nextHostRevision);
                _snapshotAcked = false;
                if (!_snapshotSendFailed) _snapshotAt = float.NegativeInfinity;
            }

            if (_replyDue && now >= _replyAt)
            {
                Span<byte> reply = stackalloc byte[BuyResultBytes];
                WriteHeader(reply, _lastBuyReqId);
                reply[9] = _lastBuyApproved ? (byte)1 : (byte)0;
                _replyDue = !send(KindBuyResult, reply);
                _replyAt = _replyDue ? now + SendBackoffSeconds : float.NegativeInfinity;
            }

            if (!_snapshotAcked && (purchased || now >= _snapshotAt))
            {
                Span<byte> packet = stackalloc byte[SnapshotBytes];
                WriteHeader(packet, _hostRevision);
                snapshot.Write(packet);
                _snapshotSendFailed = !send(KindSnapshot, packet);
                _snapshotAt = now + (_snapshotSendFailed ? SendBackoffSeconds : RetrySeconds);
            }
        }

        internal void ClientTick(float now, int generation, SendDelegate send)
        {
            if (!Bind(Role.Client, generation)) return;
            ObserveClock(now);
            if (_ackDue && now >= _ackAt)
            {
                Span<byte> ack = stackalloc byte[AckBytes];
                WriteHeader(ack, _clientRevision);
                _ackDue = !send(KindAck, ack);
                _ackAt = _ackDue ? now + SendBackoffSeconds : float.NegativeInfinity;
            }

            float requestInterval = ClientSnapshot != null ? KeepaliveSeconds : RetrySeconds;
            if (now >= _lastRequestAt + requestInterval && now >= _requestBackoffAt)
            {
                Span<byte> request = stackalloc byte[RequestBytes];
                WriteHeader(request);
                if (send(KindRequest, request)) _lastRequestAt = now;
                else _requestBackoffAt = now + SendBackoffSeconds;
            }

            if (_buyId == 0) return;
            if (float.IsPositiveInfinity(_buyExpiresAt)) _buyExpiresAt = now + BuyTimeoutSeconds;
            if (now >= _buyExpiresAt) { FinishBuy(BuyStatus.TimedOut); return; }
            if (now < _buyAt) return;
            Span<byte> buy = stackalloc byte[BuyRequestBytes];
            WriteHeader(buy, _buyId);
            buy[9] = _buyKind;
            buy[10] = _buyPrice;
            _buyAt = now + (send(KindBuyRequest, buy) ? RetrySeconds : SendBackoffSeconds);
        }

        internal bool TryBeginBuy(byte kind, byte price, out uint requestId)
        {
            requestId = 0;
            if (ClientSnapshot?.Shop.CanPay(kind) != true || _buyId != 0 || _outcome.Status != BuyStatus.None)
                return false;
            requestId = _buyId = _nextBuyId;
            _nextBuyId = NextNonZero(_nextBuyId);
            (_buyKind, _buyPrice) = (kind, price);
            _buyAt = float.NegativeInfinity;
            _buyExpiresAt = float.IsNegativeInfinity(_lastTickAt) ? float.PositiveInfinity : _lastTickAt + BuyTimeoutSeconds;
            return true;
        }

        internal void CancelBuy() => FinishBuy(BuyStatus.Cancelled);

        private void FinishBuy(BuyStatus status)
        {
            if (_buyId == 0) return;
            _outcome = (status, _buyId);
            _buyId = 0;
        }

        internal bool TryConsumeBuyOutcome(out BuyStatus status, out uint requestId)
        {
            (status, requestId) = _outcome;
            _outcome = default;
            return status != BuyStatus.None;
        }

        internal void SendAction(ActionEvent action, SendDelegate send)
        {
            if (_role != Role.Host || _nonce == 0 || !action.Valid) return;
            Span<byte> packet = stackalloc byte[ActionBytes];
            WriteHeader(packet, _nextActionSeq);
            _nextActionSeq = NextNonZero(_nextActionSeq);
            BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(9), action.NetId);
            packet[11] = (byte)action.Kind;
            send(KindActionEvent, packet);
        }

        internal bool TryDequeueActionEvent(out ActionEvent action) => _actions.TryDequeue(out action);

        internal void OnBindingInvalidated(int playerId, int generation)
        {
            if (playerId == PlayerOne && generation == _generation) Reset();
        }

        internal void Reset()
        {
            CancelBuy();
            _role = Role.None;
            _generation = 0;
            _nonce = _hostRevision = _clientRevision = _clientActionSeq = _lastBuyNonce = _lastBuyReqId = 0;
            _hostSnapshot = ClientSnapshot = null;
            _actions.Clear();
            _hostBuy = default;
            _snapshotAcked = _snapshotSendFailed = _ackDue = _replyDue = false;
            _lastTickAt = _snapshotAt = _lastRequestAt = _requestBackoffAt = _ackAt = _replyAt = float.NegativeInfinity;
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

        private void ObserveClock(float now)
        {
            if (now < _lastTickAt)
            {
                _lastRequestAt = float.NegativeInfinity;
                _snapshotAt = _requestBackoffAt = _ackAt = _replyAt = _buyAt = now;
                _buyExpiresAt = now + Math.Max(0f, _buyExpiresAt - _lastTickAt);
            }
            _lastTickAt = now;
        }

        private void WriteHeader(Span<byte> packet, uint id = 0)
        {
            packet[0] = ProtocolVersion;
            BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(1), _nonce);
            if (packet.Length >= AckBytes) BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(5), id);
        }
    }

    private static bool IsNewer(uint value, uint previous) => previous == 0 || unchecked((int)(value - previous)) > 0;
    private static uint NextNonZero(uint value) => value == uint.MaxValue ? 1u : value + 1u;
    private static short ReadId(ReadOnlySpan<byte> packet) => BinaryPrimitives.ReadInt16LittleEndian(packet);
    private static float ReadFloat(ReadOnlySpan<byte> packet) => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(packet));
    private static void WriteFloat(Span<byte> packet, float value)
        => BinaryPrimitives.WriteInt32LittleEndian(packet, BitConverter.SingleToInt32Bits(value));
}

#if !HEAVY_SHIELD_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
internal static class HeavyShieldNetwork
{
    private static readonly HeavyShieldSync.Engine Sync = new(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0));
    private static readonly List<(Archer Archer, HeavyShieldCareerHandle Handle)> HostSoldiers = new(HeavyShieldSync.MaxSoldiers);
    private static readonly List<HeavyShieldSync.Soldier> Soldiers = new(HeavyShieldSync.MaxSoldiers);
    private static bool _registered, _wasOnline, _hostDirty = true, _clearClient;
    private static IntPtr _hostLayer, _clientLayer;
    private static float _lastHostScan = float.NegativeInfinity;
    private static HeavyShieldSync.Snapshot _hostSnapshot;
    private static (DroppableTool Tool, int GoId, GameObject Child, SpriteRenderer Native, SpriteRenderer View,
        bool HidNative, HeavyShieldQuota.Side Side) _paidBow;

    internal static bool IsOnlineClient => NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth;
    internal static bool AllowsHostAuthority => NetworkBigBoss.HasWorldAuth;
    internal static bool ClientActive => IsOnlineClient && Sync.ClientSnapshot?.Shop.Has(HeavyShieldSync.Flags.Active) == true;
    internal static bool ClientShopActive => ClientActive && Sync.ClientSnapshot.Shop.Has(HeavyShieldSync.Flags.ShopActive);
    internal static bool ClientCanPayPoint(HeavyShieldPurchaseKind kind)
        => ClientShopActive && Sync.ClientSnapshot.Shop.CanPay((byte)kind);
    internal static Vector3 ClientShopPosition
        => Sync.ClientSnapshot is { } snapshot ? new Vector3(snapshot.Shop.X, snapshot.Shop.Y, snapshot.Shop.Z) : default;
    internal static bool ClientPlaying => ClientActive && Time.timeScale > 0f
        && Managers.Inst?.game?.state is Game.State.Playing or Game.State.NetworkClientPlaying;

    internal static HeavyShieldQuotaView ClientQuotaView
    {
        get
        {
            if (!ClientActive) return default;
            var shop = Sync.ClientSnapshot.Shop;
            bool left = shop.Has(HeavyShieldSync.Flags.LeftExtra), right = shop.Has(HeavyShieldSync.Flags.RightExtra);
            return new HeavyShieldQuotaView(shop.Has(HeavyShieldSync.Flags.QuotaReady), shop.Has(HeavyShieldSync.Flags.QuotaUnknown),
                shop.Has(HeavyShieldSync.Flags.MoldUnlocked), left, right,
                HeavyShieldQuota.BaseSeatsPerSide + (left ? 1 : 0), HeavyShieldQuota.BaseSeatsPerSide + (right ? 1 : 0),
                shop.LeftOccupied, shop.RightOccupied, shop.Has(HeavyShieldSync.Flags.ShopOccupied));
        }
    }

    internal static string ClientStatusText
    {
        get
        {
            if (Sync.ClientSnapshot == null) return "等待主机同步宝石盾卫";
            if (!ClientActive) return "主机宝石盾卫未启用";
            if (!ClientShopActive) return "等待主机盾具店";
            var view = ClientQuotaView;
            if (view.Unknown) return "宝石盾卫：主机存档身份待核验";
            if (!view.MoldUnlocked) return "宝石盾卫：本岛盾模未解锁（4宝石）";
            return $"宝石盾卫：左 {view.LeftOccupied}/{view.LeftLimit}，右 {view.RightOccupied}/{view.RightLimit}";
        }
    }

    private static short DynamicId(Component actor)
    {
        try
        {
            return actor == null ? (short)-1
                : NetworkPostbox.Instance?.GetHeaderFromDynamicObject(actor.gameObject, tolerateFaults: true)?.NetID ?? -1;
        }
        catch { return -1; }
    }

    internal static bool IsClientSoldier(Archer archer)
    {
        if (!ClientActive || archer == null) return false;
        short id = DynamicId(archer);
        foreach (var soldier in Sync.ClientSnapshot.Soldiers)
            if (soldier.NetId == id) return true;
        return false;
    }

    private static T Resolve<T>(short id) where T : Component
    {
        if (id < 0) return null;
        var root = NetworkPostbox.Instance?.GetHeaderFromID(id, CRPCType.Dynamic)?.referencedGO;
        return root != null ? root.GetComponent<T>() : null;
    }

    internal static bool TryBeginClientBuy(HeavyShieldPurchaseKind kind, byte price, out uint requestId)
    {
        requestId = 0;
        return ClientCanPayPoint(kind) && Sync.TryBeginBuy((byte)kind, price, out requestId);
    }

    internal static void CancelClientBuy()
    {
        Sync.CancelBuy();
        ConsumeBuyOutcome();
    }

    internal static void NotifyHostDirty() => _hostDirty = true;

    internal static void BroadcastHostAction(Archer archer, HeavyShieldSync.ActionKind kind)
    {
        if (NetworkBigBoss.IsOnline && AllowsHostAuthority && NetworkBigBoss.IsClientPresent)
            Sync.SendAction(new HeavyShieldSync.ActionEvent(DynamicId(archer), kind), Send);
    }

    internal static void Tick()
    {
        try
        {
            if (!_registered)
            {
                CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelHeavyShield, Receive, OnBindingInvalidated, OnSessionReset);
                _registered = true;
            }
            if (!NetworkBigBoss.IsOnline)
            {
                if (_wasOnline) OnSessionReset();
                ClearClientIfNeeded();
                ConsumeBuyOutcome();
                return;
            }

            _wasOnline = true;
            var layer = Managers.Inst?.world?.gameLayer;
            var layerId = layer != null ? layer.Pointer : IntPtr.Zero;
            float now = Time.unscaledTime;
            CoopRpcTransport.TryGetBindingGeneration(HeavyShieldSync.PlayerOne, out int generation);
            if (AllowsHostAuthority)
            {
                if (_clientLayer != IntPtr.Zero) _clearClient = true;
                _clientLayer = IntPtr.Zero;
                if (layerId != _hostLayer) NotifyHostDirty();
                _hostLayer = layerId;
                Sync.HostTick(now, generation, CaptureHostSnapshot,
                    (kind, price) => HeavyShieldShopShell.TryServeRemotePurchase((HeavyShieldPurchaseKind)kind, price), Send);
                ClearClientIfNeeded();
                ConsumeBuyOutcome();
                return;
            }

            _hostLayer = IntPtr.Zero;
            if (_clientLayer != layerId)
            {
                if (_clientLayer != IntPtr.Zero)
                {
                    Sync.Reset();
                    _clearClient = true;
                }
                _clientLayer = layerId;
            }
            Sync.ClientTick(now, layerId == IntPtr.Zero ? 0 : generation, Send);
            ClearClientIfNeeded();
            ConsumeBuyOutcome();
            SyncClientMirrors(layer);
        }
        catch (Exception e) { HeavyShieldIntegration.Fault("network-tick", e); }
    }

    private static HeavyShieldSync.Snapshot CaptureHostSnapshot(float now)
    {
        if (!_hostDirty && _hostSnapshot != null && now >= _lastHostScan
            && now < _lastHostScan + HeavyShieldSync.HostScanSeconds) return _hostSnapshot;
        _lastHostScan = now;
        _hostDirty = false;

        bool active = HeavyShieldRuntime.Enabled;
        byte points = 0;
        bool shop = false;
        float x = 0f, y = 0f, z = 0f;
        if (active) HeavyShieldShopShell.TryGetHostShopSnapshot(out shop, out points, out x, out y, out z);
        var quota = active ? HeavyShieldIdentity.GetQuotaView() : default;
        var flags = (HeavyShieldSync.Flags)((active ? 1 : 0) | (shop ? 2 : 0) | (quota.MoldUnlocked ? 4 : 0)
            | (quota.LeftExtra ? 8 : 0) | (quota.RightExtra ? 16 : 0) | (quota.Ready ? 32 : 0)
            | (quota.Unknown ? 64 : 0) | (quota.ShopOccupied ? 128 : 0));

        Soldiers.Clear();
        short bowId = -1;
        byte bowSide = 0;
        if (active)
        {
            HeavyShieldIdentity.CopyHostSyncState(out var bow, out var side, HostSoldiers);
            bowId = DynamicId(bow);
            bowSide = (byte)((side == HeavyShieldQuota.Side.Right ? 1 : 0)
                | (bowId >= 0 && bow != null && HeavyShieldShopShell.IsStockParked(bow) ? 2 : 0));
            foreach (var (archer, handle) in HostSoldiers)
            {
                short id = DynamicId(archer);
                if (id < 0 || !HeavyShieldRuntime.TryReadHostSoldierPresentation(archer, handle.Life,
                    out var stance, out var wear, out int facing, out bool threatened, out bool motionKnown)) continue;
                byte facingFlags = (byte)((facing > 0 ? 1 : 0) | (threatened ? 2 : 0) | (motionKnown ? 4 : 0)
                    | (handle.Side == HeavyShieldQuota.Side.Right ? 8 : 0));
                Soldiers.Add(new HeavyShieldSync.Soldier(id, (byte)((int)stance | ((int)wear << 4)), facingFlags));
            }
            Soldiers.Sort(static (left, right) => left.NetId.CompareTo(right.NetId));
        }
        byte counts = (byte)(quota.LeftOccupied | (quota.RightOccupied << 4));
        var snapshot = new HeavyShieldSync.Snapshot(new HeavyShieldSync.Shop(flags, points, counts,
            x, y, z, bowId, bowSide), Soldiers.ToArray());
        return _hostSnapshot = snapshot;
    }

    private static void SyncClientMirrors(Transform layer)
    {
        if (!ClientActive)
        {
            while (Sync.TryDequeueActionEvent(out _)) { }
            ClearClientPresentation();
            return;
        }

        HeavyShieldActorVisuals.PruneClientMirrors(IsClientSoldier);
        foreach (var soldier in Sync.ClientSnapshot.Soldiers)
        {
            var archer = Resolve<Archer>(soldier.NetId);
            if (!InLayer(archer, layer)) continue;
            HeavyShieldActorVisuals.SyncClientSoldier(archer, soldier.Facing, (HeavyShieldStance)soldier.Stance,
                (HeavyShieldWear)soldier.Wear, soldier.Threatened, soldier.MotionKnown);
        }

        bool playing = ClientPlaying;
        while (Sync.TryDequeueActionEvent(out var action))
        {
            if (!playing) continue;
            var archer = Resolve<Archer>(action.NetId);
            if (!IsClientSoldier(archer)) continue;
            if (action.Kind == HeavyShieldSync.ActionKind.BashWave) HeavyShieldActorVisuals.PlayClientBashWave(archer);
            else HeavyShieldActorVisuals.TriggerClientAction(archer, (HeavyShieldAction)action.Kind);
        }
        SyncPaidBow(layer);
        if (playing) PixelFxPlayer.TickChannel(PixelFxChannel.Shield, Time.deltaTime);
    }

    private static bool InLayer(Component actor, Transform layer)
        => actor != null && layer != null && actor.gameObject.activeInHierarchy && actor.transform.IsChildOf(layer);

    private static void SyncPaidBow(Transform layer)
    {
        var shop = Sync.ClientSnapshot.Shop;
        var tool = Resolve<DroppableTool>(shop.PaidBowNetId);
        if (!InLayer(tool, layer) || DynamicId(tool) != shop.PaidBowNetId
            || tool.pickedUp || tool.IsFake() || tool.gameObject.tag != "Bow")
        {
            ClearPaidBow();
            return;
        }

        int id = tool.gameObject.GetInstanceID();
        var side = (shop.PaidBowSide & 1) != 0 ? HeavyShieldQuota.Side.Right : HeavyShieldQuota.Side.Left;
        bool parked = (shop.PaidBowSide & 2) != 0;
        var native = tool.GetComponent<SpriteRenderer>();
        if (_paidBow.Tool != null && _paidBow.Tool.Pointer == tool.Pointer && _paidBow.GoId == id
            && _paidBow.Child != null && _paidBow.View != null && native != null && _paidBow.Native == native)
        {
            if (_paidBow.Side != side)
            {
                _paidBow.View.flipX = side == HeavyShieldQuota.Side.Right;
                _paidBow.Side = side;
            }
            bool visible = !parked && AndroidUnityCompat.NativeVisible(native, _paidBow.HidNative);
            if (_paidBow.View.enabled != visible) _paidBow.View.enabled = visible;
            return;
        }

        ClearPaidBow();
        if (!AndroidUnityCompat.WouldRender(native) || !HeavyShieldArt.TryGetPaidShieldSprite(out var sprite)) return;
        var child = new GameObject("KEM_ClientPaidShield");
        _paidBow = (tool, id, child, native, null, false, side);
        try
        {
            child.transform.SetParent(tool.transform, false);
            child.transform.localPosition = new Vector3(0, 0, -.001f);
            var view = child.AddComponent<SpriteRenderer>();
            _paidBow.View = view;
            view.sprite = sprite;
            view.flipX = side == HeavyShieldQuota.Side.Right;
            view.sortingLayerID = native.sortingLayerID;
            view.sortingOrder = native.sortingOrder;
            view.color = native.color;
            if (native.sharedMaterial != null) view.sharedMaterial = native.sharedMaterial;
            view.enabled = !parked;
            _paidBow.HidNative = true;
            AndroidUnityCompat.Hide(native);
        }
        catch
        {
            ClearPaidBow();
            throw;
        }
    }

    private static void ClearPaidBow()
    {
        if (_paidBow.Child != null) _paidBow.Child.SetActive(false);
        if (_paidBow.HidNative && _paidBow.Native != null && AndroidUnityCompat.IsHidden(_paidBow.Native))
            AndroidUnityCompat.Show(_paidBow.Native);
        if (_paidBow.Child != null) UnityEngine.Object.Destroy(_paidBow.Child);
        _paidBow = default;
    }

    private static bool Send(byte kind, ReadOnlySpan<byte> payload)
        => NetworkBigBoss.IsOnline && NetworkBigBoss.HasClientCaughtUp
            && (!AllowsHostAuthority || NetworkBigBoss.IsClientPresent)
            && CoopRpcTransport.Enqueue(HeavyShieldSync.PlayerOne, CoopRpcTransport.ChannelHeavyShield, kind, payload);

    private static void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> payload)
        => Sync.Receive(playerId, generation, kind, payload);

    private static void OnBindingInvalidated(int playerId, int generation)
    {
        Sync.OnBindingInvalidated(playerId, generation);
        if (playerId != HeavyShieldSync.PlayerOne) return;
        if (_clientLayer != IntPtr.Zero) _clearClient = true;
        NotifyHostDirty();
    }

    private static void OnSessionReset()
    {
        Sync.Reset();
        _wasOnline = false;
        if (_clientLayer != IntPtr.Zero) _clearClient = true;
        _clientLayer = _hostLayer = IntPtr.Zero;
        NotifyHostDirty();
    }

    private static void ConsumeBuyOutcome()
    {
        if (Sync.TryConsumeBuyOutcome(out var status, out uint requestId))
            HeavyShieldShopShell.ApplyClientBuyOutcome(status, requestId);
    }

    private static void ClearClientIfNeeded()
    {
        if (!_clearClient) return;
        ClearClientPresentation();
        _clearClient = false;
    }

    private static void ClearClientPresentation()
    {
        HeavyShieldActorVisuals.ClearClientMirrors();
        ClearPaidBow();
        PixelFxPlayer.ClearChannel(PixelFxChannel.Shield);
    }
}
#endif
