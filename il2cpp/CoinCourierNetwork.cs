using System;
using System.Buffers.Binary;
#if !COIN_COURIER_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class CoinCourierSync
{
    internal const byte ProtocolVersion = 1;
    internal const int PlayerOne = 1, FxEventCapacity = 32, SnapshotBytes = 42, MotionBytes = 23;
    internal const float RetrySeconds = 2f, KeepaliveSeconds = 5f, SendBackoffSeconds = 0.5f,
        BuyTimeoutSeconds = 8f, HostScanSeconds = 0.25f, MotionSendIntervalSeconds = 0.10f;
    internal const byte KindRequest = 1, KindSnapshot = 2, KindAck = 3, KindBuyRequest = 4,
        KindBuyResult = 5, KindActorMotion = 6, KindFxEvent = 7;

    [Flags]
    internal enum Flags : ushort
    {
        Active = 1, ShopActive = 2, ShopCanPay = 4, Owned = 8, ActorPresent = 16,
        ActorVisible = 32, FacingRight = 64, PurseFaulted = 128, RecruitmentLocked = 256,
        BankConnected = 512, ActorPaused = 1024,
    }

    [Flags]
    internal enum MotionFlags : byte { Visible = 1, FacingRight = 2, Paused = 4 }
    internal enum FxKind : byte { CoinFlight = 1, TeleportFx = 2, CancelTeleportFx = 3 }
    internal enum BuyStatus { None, Approved, Rejected, TimedOut, Cancelled }

    internal readonly record struct Motion(MotionFlags Flags, byte Pose, float X, float Y, float Phase)
    {
        internal bool Has(MotionFlags flag) => (Flags & flag) != 0;
        internal bool Valid => (byte)Flags <= 7 && Pose <= 7 && float.IsFinite(X) && float.IsFinite(Y)
            && float.IsFinite(Phase) && Phase >= 0f;

        internal void Write(Span<byte> packet)
        {
            packet[9] = (byte)Flags;
            packet[10] = Pose;
            WriteFloat(packet, 11, X);
            WriteFloat(packet, 15, Y);
            WriteFloat(packet, 19, Phase);
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out Motion motion)
        {
            motion = default;
            if (packet.Length != MotionBytes || packet[0] != ProtocolVersion) return false;
            motion = new((MotionFlags)packet[9], packet[10], ReadFloat(packet, 11),
                ReadFloat(packet, 15), ReadFloat(packet, 19));
            return motion.Valid;
        }
    }

    internal sealed record Snapshot(Flags State, CoinCourierAvailability Availability, CoinCourierReason BankReason,
        byte RecruitPrice, byte PurseCoins, byte PurseCapacity, float ShopX, float ShopY, float ShopZ, Motion Actor)
    {
        private const Flags MotionBits = Flags.ActorVisible | Flags.FacingRight | Flags.ActorPaused;
        internal bool Has(Flags flag) => (State & flag) == flag;
        internal bool CanPay => Has(Flags.Active | Flags.ShopActive | Flags.ShopCanPay) && !Has(Flags.Owned);

        internal bool SameStatus(Snapshot other) => other != null
            && (State & ~MotionBits) == (other.State & ~MotionBits)
            && Availability == other.Availability && BankReason == other.BankReason
            && RecruitPrice == other.RecruitPrice && PurseCoins == other.PurseCoins && PurseCapacity == other.PurseCapacity
            && ShopX == other.ShopX && ShopY == other.ShopY && ShopZ == other.ShopZ;

        internal void Write(Span<byte> packet, uint nonce, uint revision)
        {
            WriteHeader(packet, nonce, revision);
            Flags state = State & ~MotionBits;
            if (Actor.Has(MotionFlags.Visible)) state |= Flags.ActorVisible;
            if (Actor.Has(MotionFlags.FacingRight)) state |= Flags.FacingRight;
            if (Actor.Has(MotionFlags.Paused)) state |= Flags.ActorPaused;
            BinaryPrimitives.WriteUInt16LittleEndian(packet.Slice(9), (ushort)state);
            packet[11] = (byte)Availability;
            packet[12] = (byte)BankReason;
            packet[13] = RecruitPrice;
            packet[14] = PurseCoins;
            packet[15] = PurseCapacity;
            packet[16] = Actor.Pose;
            packet[17] = 0;
            WriteFloat(packet, 18, ShopX);
            WriteFloat(packet, 22, ShopY);
            WriteFloat(packet, 26, ShopZ);
            WriteFloat(packet, 30, Actor.X);
            WriteFloat(packet, 34, Actor.Y);
            WriteFloat(packet, 38, Actor.Phase);
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out Snapshot snapshot)
        {
            snapshot = null;
            if (packet.Length != SnapshotBytes || packet[0] != ProtocolVersion
                || packet[11] > (byte)CoinCourierAvailability.Ready || packet[12] > (byte)CoinCourierReason.PurseCreditRefused
                || !ValidPrice(packet[13]) || packet[15] is < 1 or > 40 || packet[16] > 7 || packet[17] != 0)
                return false;
            var state = (Flags)BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(9));
            if ((ushort)state >= 2048) return false;
            float x = ReadFloat(packet, 18), y = ReadFloat(packet, 22), z = ReadFloat(packet, 26);
            if ((state & Flags.ShopActive) != 0 && !(float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z)))
                return false;
            MotionFlags motionFlags = 0;
            if ((state & Flags.ActorVisible) != 0) motionFlags |= MotionFlags.Visible;
            if ((state & Flags.FacingRight) != 0) motionFlags |= MotionFlags.FacingRight;
            if ((state & Flags.ActorPaused) != 0) motionFlags |= MotionFlags.Paused;
            var actor = new Motion(motionFlags, packet[16], ReadFloat(packet, 30), ReadFloat(packet, 34), ReadFloat(packet, 38));
            if ((state & Flags.ActorPresent) != 0 && !actor.Valid) return false;
            snapshot = new Snapshot(state, (CoinCourierAvailability)packet[11], (CoinCourierReason)packet[12],
                packet[13], packet[14], packet[15], x, y, z, actor);
            return true;
        }
    }

    internal readonly record struct FxEvent(FxKind Kind, float X = 0, float Y = 0,
        float ToX = 0, float ToY = 0, bool IsArrival = false)
    {
        internal int Bytes => Kind switch
        {
            FxKind.CoinFlight => 26,
            FxKind.TeleportFx => 19,
            FxKind.CancelTeleportFx => 10,
            _ => 0,
        };

        internal void Write(Span<byte> packet)
        {
            packet[9] = (byte)Kind;
            if (Kind == FxKind.CoinFlight)
            {
                WriteFloat(packet, 10, X);
                WriteFloat(packet, 14, Y);
                WriteFloat(packet, 18, ToX);
                WriteFloat(packet, 22, ToY);
            }
            else if (Kind == FxKind.TeleportFx)
            {
                packet[10] = IsArrival ? (byte)1 : (byte)0;
                WriteFloat(packet, 11, X);
                WriteFloat(packet, 15, Y);
            }
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out FxEvent fx)
        {
            fx = default;
            if (packet.Length < 10 || packet[0] != ProtocolVersion) return false;
            switch ((FxKind)packet[9])
            {
                case FxKind.CoinFlight when packet.Length == 26:
                    fx = new(FxKind.CoinFlight, ReadFloat(packet, 10), ReadFloat(packet, 14),
                        ReadFloat(packet, 18), ReadFloat(packet, 22));
                    return float.IsFinite(fx.X) && float.IsFinite(fx.Y)
                        && float.IsFinite(fx.ToX) && float.IsFinite(fx.ToY);
                case FxKind.TeleportFx when packet.Length == 19 && packet[10] <= 1:
                    fx = new(FxKind.TeleportFx, ReadFloat(packet, 11), ReadFloat(packet, 15), IsArrival: packet[10] == 1);
                    return float.IsFinite(fx.X) && float.IsFinite(fx.Y);
                case FxKind.CancelTeleportFx when packet.Length == 10:
                    fx = new(FxKind.CancelTeleportFx);
                    return true;
                default:
                    return false;
            }
        }
    }

    internal sealed class Engine
    {
        internal delegate bool SendDelegate(byte kind, ReadOnlySpan<byte> payload);
        private enum Role { None, Host, Client }
        private Role _role;
        private int _generation;
        private uint _nextNonce, _nonce;
        // A host-only rebind can keep the guest's nonce and receive high-water marks.
        private uint _hostRevision, _hostMotionSeq, _hostFxSeq;
        private uint _clientRevision, _clientMotionSeq, _clientFxSeq;
        private Snapshot _hostSnapshot;
        internal Snapshot ClientSnapshot { get; private set; }
        internal Motion ClientMotion { get; private set; }
        internal uint ClientMotionVersion { get; private set; }
        private readonly FxEvent[] _fxEvents = new FxEvent[FxEventCapacity];
        private int _fxHead, _fxCount;

        private bool _snapshotAcked, _ackDue, _snapshotSendFailed;
        private float _lastTickAt = float.NegativeInfinity;
        private float _snapshotAt, _requestAt, _ackAt, _replyAt, _buyAt, _buyExpiresAt;
        private (uint Id, byte Price) _hostBuy;
        private uint _lastBuyNonce, _lastBuyReqId;
        private bool _lastBuyApproved, _replyDue;
        private uint _nextBuyId = 1, _buyId;
        private byte _buyPrice;
        private (BuyStatus Status, uint Id) _outcome;

        internal Engine(uint initialNonce = 1) => _nextNonce = initialNonce == 0 ? 1u : initialNonce;

        internal void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> packet)
        {
            if (playerId != PlayerOne || generation != _generation || _role == Role.None
                || packet.Length < 5 || packet[0] != ProtocolVersion) return;
            uint nonce = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(1));
            if (nonce == 0) return;
            if (_role == Role.Host && kind == KindRequest && packet.Length == 5)
            {
                if (_nonce != 0 && !IsNewer(nonce, _nonce)) return;
                _nonce = nonce;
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
                _snapshotAcked = true;
            else if (kind == KindBuyRequest && packet.Length == 10 && ValidPrice(packet[9]))
            {
                uint previous = _lastBuyNonce == _nonce ? _lastBuyReqId : 0;
                if (id == previous) _replyDue = true;
                else if (_hostBuy.Id == 0 && IsNewer(id, previous)) _hostBuy = (id, packet[9]);
            }
        }

        private void ReceiveClient(byte kind, ReadOnlySpan<byte> packet, uint id)
        {
            if (kind == KindSnapshot && (id == _clientRevision || IsNewer(id, _clientRevision))
                && Snapshot.TryRead(packet, out var snapshot))
            {
                if (id != _clientRevision)
                {
                    ClientSnapshot = snapshot;
                    SetClientMotion(snapshot.Actor);
                }
                _clientRevision = id;
                _ackDue = true;
            }
            else if (kind == KindBuyResult && id == _buyId && packet.Length == 10 && packet[9] <= 1)
                FinishBuy(packet[9] == 1 ? BuyStatus.Approved : BuyStatus.Rejected);
            else if (kind == KindActorMotion && ClientSnapshot?.Has(Flags.ActorPresent) == true
                && IsNewer(id, _clientMotionSeq) && Motion.TryRead(packet, out var motion))
            {
                _clientMotionSeq = id;
                SetClientMotion(motion);
            }
            else if (kind == KindFxEvent && IsNewer(id, _clientFxSeq) && FxEvent.TryRead(packet, out var fx))
            {
                _clientFxSeq = id;
                if (_fxCount == FxEventCapacity) TryDequeueFx(out _);
                _fxEvents[(_fxHead + _fxCount) % FxEventCapacity] = fx;
                _fxCount++;
            }
        }

        private void SetClientMotion(Motion motion)
        {
            ClientMotion = motion;
            ClientMotionVersion = NextNonZero(ClientMotionVersion);
        }

        internal bool TryDequeueFx(out FxEvent fx)
        {
            fx = default;
            if (_fxCount == 0) return false;
            fx = _fxEvents[_fxHead];
            _fxHead = (_fxHead + 1) % FxEventCapacity;
            _fxCount--;
            return true;
        }

        internal void HostTick(float now, int generation, Func<float, Snapshot> capture,
            Func<byte, bool> executeBuy, SendDelegate send)
        {
            if (!Bind(Role.Host, generation)) return;
            ObserveClock(now);
            if (_nonce == 0) return;

            Snapshot snapshot = capture(now);
            bool approved = false;
            if (_hostBuy.Id != 0)
            {
                var buy = _hostBuy;
                _hostBuy = default;
                approved = snapshot.CanPay && buy.Price == snapshot.RecruitPrice && executeBuy(buy.Price);
                (_lastBuyNonce, _lastBuyReqId, _lastBuyApproved) = (_nonce, buy.Id, approved);
                _replyDue = true;
                _replyAt = float.NegativeInfinity;
                snapshot = capture(now);
            }

            if (approved || !snapshot.SameStatus(_hostSnapshot))
            {
                _hostRevision = NextNonZero(_hostRevision);
                _snapshotAcked = false;
                if (approved || !_snapshotSendFailed) _snapshotAt = float.NegativeInfinity;
            }
            _hostSnapshot = snapshot;

            // Send the purchase decision before publishing the updated shop state.
            if (_replyDue && now >= _replyAt)
            {
                Span<byte> reply = stackalloc byte[10];
                WriteHeader(reply, _nonce, _lastBuyReqId);
                reply[9] = _lastBuyApproved ? (byte)1 : (byte)0;
                _replyDue = !send(KindBuyResult, reply);
                _replyAt = _replyDue ? now + SendBackoffSeconds : float.NegativeInfinity;
            }
            if (!_snapshotAcked && now >= _snapshotAt)
            {
                Span<byte> packet = stackalloc byte[SnapshotBytes];
                snapshot.Write(packet, _nonce, _hostRevision);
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
            Span<byte> buy = stackalloc byte[10];
            WriteHeader(buy, _nonce, _buyId);
            buy[9] = _buyPrice;
            _buyAt = now + (send(KindBuyRequest, buy) ? RetrySeconds : SendBackoffSeconds);
        }

        internal bool TryBeginBuy(int expectedPrice, out uint reqId)
        {
            reqId = 0;
            if (_role != Role.Client || ClientSnapshot?.CanPay != true || expectedPrice != ClientSnapshot.RecruitPrice
                || _buyId != 0 || _outcome.Status != BuyStatus.None) return false;
            reqId = _buyId = _nextBuyId;
            _nextBuyId = NextNonZero(_nextBuyId);
            _buyPrice = (byte)expectedPrice;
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

        internal bool SendMotion(Motion motion, SendDelegate send)
        {
            if (_role != Role.Host || _nonce == 0 || !motion.Valid) return false;
            Span<byte> packet = stackalloc byte[MotionBytes];
            WriteHeader(packet, _nonce, _hostMotionSeq = NextNonZero(_hostMotionSeq));
            motion.Write(packet);
            return send(KindActorMotion, packet);
        }

        internal void SendFx(FxEvent fx, SendDelegate send)
        {
            if (_role != Role.Host || _nonce == 0 || fx.Bytes == 0) return;
            Span<byte> packet = stackalloc byte[fx.Bytes];
            WriteHeader(packet, _nonce, _hostFxSeq = NextNonZero(_hostFxSeq));
            fx.Write(packet);
            send(KindFxEvent, packet);
        }

        internal void OnBindingInvalidated(int playerId, int generation)
        {
            if (playerId == PlayerOne && generation == _generation) Reset();
        }

        internal void Reset()
        {
            CancelBuy();
            _role = Role.None;
            _generation = 0;
            _nonce = _clientRevision = _clientMotionSeq = _clientFxSeq = _lastBuyNonce = _lastBuyReqId = 0;
            _hostSnapshot = ClientSnapshot = null;
            ClientMotion = default;
            ClientMotionVersion = 0;
            _fxHead = _fxCount = 0;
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

    private static bool ValidPrice(byte price) => price is >= 1 and <= 20;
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

#if !COIN_COURIER_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
internal static class CoinCourierNetwork
{
    private static readonly CoinCourierSync.Engine Sync = new(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0));
    private static bool _registered, _wasOnline, _hostDirty = true;
    private static IntPtr _hostLayer, _clientLayer;
    private static int _hostGeneration;
    private static CoinCourierSync.Snapshot _hostSnapshot;
    private static float _lastHostScan = float.NegativeInfinity;
    private static CoinCourierSync.Motion? _lastMotion;
    private static float _lastMotionAt = float.NegativeInfinity;

    internal static bool IsOnlineClient
    {
        get
        {
            try { return NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth; }
            catch { return false; }
        }
    }

    internal static bool AllowsHostAuthority => NetworkBigBoss.HasWorldAuth;
    internal static bool RemoteMenuOpen(Game game)
        => game != null && game.state == Game.State.Menu && NetworkBigBoss.IsOnline && game.playingOrInMenuWithClient;

    private static CoinCourierSync.Snapshot Client => Sync.ClientSnapshot;
    internal static bool ClientActive => IsOnlineClient && Client?.Has(CoinCourierSync.Flags.Active) == true;
    internal static bool ClientShopActive => ClientActive && Client.Has(CoinCourierSync.Flags.ShopActive);
    internal static bool ClientShopCanPay => ClientShopActive && Client.CanPay;
    internal static bool ClientOwned => ClientActive && Client.Has(CoinCourierSync.Flags.Owned);
    internal static Vector3 ClientShopPosition => Client is { } snapshot ? new(snapshot.ShopX, snapshot.ShopY, snapshot.ShopZ) : default;
    internal static int ClientRecruitPrice => Client?.RecruitPrice ?? 8;
    internal static bool ClientPlaying => IsOnlineClient && Time.timeScale > 0f
        && Managers.Inst?.game?.state is Game.State.Playing or Game.State.NetworkClientPlaying;

    internal static string ClientStatusText
    {
        get
        {
            if (Client == null) return "等待主机同步金币邮差";
            if (!ClientActive) return "主机已关闭";
            string status = ClientOwned ? $"已招募 · 钱袋 {Client.PurseCoins}/{Client.PurseCapacity}"
                : $"未招募 · 招募价 {ClientRecruitPrice} 币";
            if (Client.Has(CoinCourierSync.Flags.PurseFaulted)) status += " · 钱袋已冻结";
            if (Client.Has(CoinCourierSync.Flags.RecruitmentLocked)) status += " · 招募结果待确认";
            return Client.Availability == CoinCourierAvailability.Ready
                ? status : status + " · " + CoinCourierRuntime.AvailabilityText(Client.Availability);
        }
    }

    internal static string ClientShopStatusText => Client == null ? "等待主机同步"
        : !ClientActive ? "主机已关闭"
        : Client.Has(CoinCourierSync.Flags.RecruitmentLocked) ? "招募结果待确认 · 已锁定"
        : ClientOwned ? "已招募"
        : ClientShopCanPay ? $"{ClientRecruitPrice} 金币"
        : "暂不可招募";

    internal static string ClientTreasuryStatusText => Client == null ? "等待主机同步"
        : !ClientActive ? "主机已关闭"
        : Client.Has(CoinCourierSync.Flags.PurseFaulted) ? "钱袋已冻结"
        : Client.Availability != CoinCourierAvailability.Ready ? CoinCourierRuntime.AvailabilityText(Client.Availability)
        : Client.Has(CoinCourierSync.Flags.BankConnected) ? "国库已连接"
        : Client.BankReason == CoinCourierReason.BankUnreadable ? "银行状态不可读"
        : "银行当前不可用";

    internal static bool TryBeginClientBuy(int price, out uint reqId) => Sync.TryBeginBuy(price, out reqId);
    internal static void CancelClientBuy()
    {
        Sync.CancelBuy();
        ApplyBuyOutcome();
    }

    internal static void NotifyHostDirty() => _hostDirty = true;

    internal static void BroadcastHostMotion(CoinCourierSync.Motion motion, float now)
    {
        if (!AllowsHostAuthority) return;
        if (_lastMotion is { } last && motion.Pose == last.Pose && motion.Flags == last.Flags)
        {
            if (motion.X == last.X && motion.Y == last.Y) return;
            if (now >= _lastMotionAt && now < _lastMotionAt + CoinCourierSync.MotionSendIntervalSeconds) return;
        }
        if (Sync.SendMotion(motion, Send))
        {
            _lastMotion = motion;
            _lastMotionAt = now;
        }
    }

    internal static void BroadcastCoinFlight(float fromX, float fromY, float toX, float toY)
    {
        if (!AllowsHostAuthority) return;
        Sync.SendFx(new(CoinCourierSync.FxKind.CoinFlight, fromX, fromY, toX, toY), Send);
    }

    internal static void BroadcastTeleportFx(bool isArrival, float x, float y)
    {
        if (!AllowsHostAuthority) return;
        Sync.SendFx(new(CoinCourierSync.FxKind.TeleportFx, x, y, IsArrival: isArrival), Send);
    }

    internal static void BroadcastCancelTeleportFx()
    {
        if (!AllowsHostAuthority) return;
        Sync.SendFx(new(CoinCourierSync.FxKind.CancelTeleportFx), Send);
    }

    internal static void Tick()
    {
        if (!_registered)
        {
            CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelCoinCourier, Sync.Receive, Sync.OnBindingInvalidated, Reset);
            _registered = true;
        }
        if (!NetworkBigBoss.IsOnline)
        {
            if (_wasOnline) Reset();
            ApplyBuyOutcome();
            return;
        }
        _wasOnline = true;
        var layer = Managers.Inst?.world?.gameLayer;
        var layerId = layer != null ? layer.Pointer : IntPtr.Zero;
        float now = Time.unscaledTime;
        CoopRpcTransport.TryGetBindingGeneration(CoinCourierSync.PlayerOne, out int generation);
        if (AllowsHostAuthority)
        {
            if (_hostLayer != layerId || _hostGeneration != generation)
            {
                NotifyHostDirty();
                _lastMotion = null;
            }
            _clientLayer = IntPtr.Zero;
            _hostLayer = layerId;
            _hostGeneration = generation;
            Sync.HostTick(now, generation, CaptureHostSnapshot, ServeRemotePurchase, Send);
            ApplyBuyOutcome();
            if (CoinCourierRuntime.TryCaptureHostMotion(out var motion)) BroadcastHostMotion(motion, now);
            else _lastMotion = null;
            return;
        }

        if (_clientLayer != layerId)
        {
            Sync.Reset();
            CoinCourierRuntime.ClearClientPresentation();
            _clientLayer = layerId;
        }
        Sync.ClientTick(now, layerId == IntPtr.Zero ? 0 : generation, Send);
        ApplyBuyOutcome();
        CoinCourierRuntime.SyncClientPresentation(layer, Sync);
    }

    private static bool ServeRemotePurchase(byte price)
    {
        bool approved = CoinCourierShop.TryServeRemotePurchase(price);
        NotifyHostDirty();
        return approved;
    }

    private static CoinCourierSync.Snapshot CaptureHostSnapshot(float now)
    {
        bool present = CoinCourierRuntime.TryCaptureHostMotion(out var motion);
        if (_hostDirty || _hostSnapshot == null || now < _lastHostScan
            || now >= _lastHostScan + CoinCourierSync.HostScanSeconds)
        {
            _hostSnapshot = CoinCourierRuntime.CaptureHostStatus();
            _hostDirty = false;
            _lastHostScan = now;
        }

        var state = _hostSnapshot.State;
        if (present && _hostSnapshot.Has(CoinCourierSync.Flags.Active)) state |= CoinCourierSync.Flags.ActorPresent;
        return _hostSnapshot with { State = state, Actor = motion };
    }

    private static void ApplyBuyOutcome()
    {
        if (Sync.TryConsumeBuyOutcome(out var status, out uint id)) CoinCourierShop.ApplyClientBuyOutcome(status, id);
    }

    private static bool Send(byte kind, ReadOnlySpan<byte> payload)
        => NetworkBigBoss.IsOnline && NetworkBigBoss.HasClientCaughtUp
            && (!AllowsHostAuthority || NetworkBigBoss.IsClientPresent)
            && CoopRpcTransport.Enqueue(CoinCourierSync.PlayerOne, CoopRpcTransport.ChannelCoinCourier, kind, payload);

    private static void Reset()
    {
        Sync.Reset();
        _wasOnline = false;
        _hostLayer = _clientLayer = IntPtr.Zero;
        _hostGeneration = 0;
        _hostSnapshot = null;
        _lastMotion = null;
        NotifyHostDirty();
    }
}
#endif
