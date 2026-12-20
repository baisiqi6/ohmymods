using System;
using System.Buffers.Binary;
#if !ZHUGE_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
using UnityEngine;
#if ANDROID
using Il2Cpp;
#endif
#endif

namespace KingdomEnhancedMod;

internal static class ZhugeSync
{
    internal const byte ProtocolVersion = 1;
    internal const int PlayerOne = 1, FxEventCapacity = 32, SnapshotBytes = 57, PoseBytes = 23, FxBytes = 22;
    internal const float RetrySeconds = 2f, KeepaliveSeconds = 5f, SendBackoffSeconds = 0.5f,
        BuyTimeoutSeconds = 8f, HostScanSeconds = 0.25f, PoseSendIntervalSeconds = 0.10f;
    internal const byte KindRequest = 1, KindSnapshot = 2, KindAck = 3, KindBuyRequest = 4,
        KindBuyResult = 5, KindKongmingPose = 6, KindEastWindFx = 7;

    [Flags]
    internal enum Flags : ushort
    {
        Active = 1, Unlocked = 2, CottageActive = 4, CottageCanPay = 8, PavilionActive = 16,
        PrayerCanPay = 32, PrayerCoolingDown = 64, PrayerEngaged = 128, WorkshopUnlocked = 256,
        Paused = 512, DipperVisible = 1024,
    }

    [Flags]
    internal enum PoseFlags : byte { Present = 1, FacingRight = 2, Paused = 4 }
    internal enum BuyKind : byte { CottageVisit = 1, Prayer = 2 }
    internal enum BuyStatus { None, Approved, Rejected, TimedOut, Cancelled }

    internal readonly record struct KongmingPose(PoseFlags Flags, byte Frame, float X, float Y, float Z)
    {
        internal bool Has(PoseFlags flag) => (Flags & flag) == flag;
        internal bool Valid => (byte)Flags <= 7 && Frame <= 31 && Finite(X, Y, Z);

        internal void Write(Span<byte> fields)
        {
            fields[0] = (byte)Flags;
            fields[1] = Frame;
            WriteFloat(fields, 2, X);
            WriteFloat(fields, 6, Y);
            WriteFloat(fields, 10, Z);
        }

        internal static KongmingPose ReadFields(ReadOnlySpan<byte> fields)
            => new((PoseFlags)fields[0], fields[1], ReadFloat(fields, 2), ReadFloat(fields, 6), ReadFloat(fields, 10));

        internal static bool TryRead(ReadOnlySpan<byte> packet, out KongmingPose pose)
        {
            pose = default;
            if (!ValidHeader(packet, PoseBytes)) return false;
            pose = ReadFields(packet.Slice(9));
            return pose.Valid;
        }
    }

    internal readonly record struct Snapshot(Flags State, byte Land, byte Visits, byte CottageFrame,
        byte RightWorkshopCell, float CottageX, float CottageY, float CottageZ,
        float PavilionX, float PavilionY, float PavilionZ, float EastWindElapsed, KongmingPose Pose)
    {
        internal bool Has(Flags flag) => (State & flag) == flag;

        internal bool CanPay(BuyKind kind) => Has(Flags.Active) && !Has(Flags.Paused) && kind switch
        {
            BuyKind.CottageVisit => Has(Flags.CottageActive | Flags.CottageCanPay) && !Has(Flags.Unlocked),
            BuyKind.Prayer => Has(Flags.Unlocked | Flags.PavilionActive | Flags.PrayerCanPay)
                && !Has(Flags.PrayerEngaged) && !Has(Flags.PrayerCoolingDown),
            _ => false,
        };

        // Direction matters: only a rewind of the wind clock is a new event.
        internal bool SameStatus(Snapshot? previous) => previous is { } other
            && State == other.State && Land == other.Land && Visits == other.Visits
            && CottageFrame == other.CottageFrame && RightWorkshopCell == other.RightWorkshopCell
            && CottageX == other.CottageX && CottageY == other.CottageY && CottageZ == other.CottageZ
            && PavilionX == other.PavilionX && PavilionY == other.PavilionY && PavilionZ == other.PavilionZ
            && Pose.Has(PoseFlags.Present) == other.Pose.Has(PoseFlags.Present)
            && EastWindElapsed >= other.EastWindElapsed;

        internal void Write(Span<byte> packet, uint nonce, uint revision)
        {
            WriteHeader(packet, nonce, revision);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.Slice(9), (ushort)State);
            packet[11] = Land;
            packet[12] = Visits;
            packet[13] = CottageFrame;
            packet[14] = RightWorkshopCell;
            WriteFloat(packet, 15, CottageX);
            WriteFloat(packet, 19, CottageY);
            WriteFloat(packet, 23, CottageZ);
            WriteFloat(packet, 27, PavilionX);
            WriteFloat(packet, 31, PavilionY);
            WriteFloat(packet, 35, PavilionZ);
            WriteFloat(packet, 39, EastWindElapsed);
            Pose.Write(packet.Slice(43));
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out Snapshot snapshot)
        {
            snapshot = default;
            if (!ValidHeader(packet, SnapshotBytes)) return false;
            ushort state = BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(9));
            var pose = KongmingPose.ReadFields(packet.Slice(43));
            float cx = ReadFloat(packet, 15), cy = ReadFloat(packet, 19), cz = ReadFloat(packet, 23);
            float px = ReadFloat(packet, 27), py = ReadFloat(packet, 31), pz = ReadFloat(packet, 35);
            float elapsed = ReadFloat(packet, 39);
            if (state > 2047 || packet[11] > 64 || packet[12] > 3 || packet[13] > 7 || packet[14] is < 8 or > 11
                || !Finite(cx, cy, cz) || !Finite(px, py, pz) || !pose.Valid
                || !float.IsFinite(elapsed) || elapsed < 0f || elapsed > ZhugeEastWindPolicy.TotalDuration) return false;
            snapshot = new((Flags)state, packet[11], packet[12], packet[13], packet[14], cx, cy, cz, px, py, pz, elapsed, pose);
            return true;
        }
    }

    internal readonly record struct FxEvent(byte Direction, float X, float Y, float Z)
    {
        internal bool Valid => Direction <= 1 && Finite(X, Y, Z);

        internal void Write(Span<byte> packet)
        {
            packet[9] = Direction;
            WriteFloat(packet, 10, X);
            WriteFloat(packet, 14, Y);
            WriteFloat(packet, 18, Z);
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out FxEvent fx)
        {
            fx = default;
            if (!ValidHeader(packet, FxBytes)) return false;
            fx = new(packet[9], ReadFloat(packet, 10), ReadFloat(packet, 14), ReadFloat(packet, 18));
            return fx.Valid;
        }
    }

    internal sealed class Engine
    {
        internal delegate bool SendDelegate(byte kind, ReadOnlySpan<byte> payload);
        private enum Role { None, Host, Client }
        private Role _role;
        private int _generation;
        private uint _nextNonce, _nonce, _lastHostNonce;
        // A host-only rebind can keep the guest's nonce and receive high-water marks.
        private uint _hostRevision, _hostPoseSeq, _hostFxSeq;
        private uint _clientRevision, _clientPoseSeq, _clientFxSeq;
        private Snapshot? _hostSnapshot;
        internal KongmingPose HostPose => _hostSnapshot?.Pose ?? default;
        internal Snapshot? ClientSnapshot { get; private set; }
        internal KongmingPose ClientPose { get; private set; }
        internal uint ClientRevision => _clientRevision;
        private readonly FxEvent[] _fxEvents = new FxEvent[FxEventCapacity];
        private int _fxHead, _fxCount;

        private bool _snapshotAcked, _ackDue, _snapshotSendFailed;
        private float _lastTickAt = float.NegativeInfinity;
        private float _snapshotAt, _requestAt, _ackAt, _replyAt, _buyAt, _buyExpiresAt;
        private (uint Id, BuyKind Kind, byte Price) _hostBuy;
        private uint _lastBuyNonce, _lastBuyReqId;
        private bool _lastBuyApproved, _replyDue;
        private uint _nextBuyId = 1, _buyId;
        private BuyKind _buyKind;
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
                if (!IsNewer(nonce, _nonce)
                    || (nonce != _lastHostNonce && !IsNewer(nonce, _lastHostNonce))) return;
                if (_lastBuyNonce != nonce) _lastBuyNonce = _lastBuyReqId = 0;
                _nonce = _lastHostNonce = nonce;
                _hostSnapshot = null;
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
            else if (kind == KindBuyRequest && TryReadBuyRequest(packet, out var buyKind, out byte price))
            {
                uint previous = _lastBuyNonce == _nonce ? _lastBuyReqId : 0;
                if (id == previous) _replyDue = true;
                else if (_hostBuy.Id == 0 && IsNewer(id, previous)) _hostBuy = (id, buyKind, price);
            }
        }

        private void ReceiveClient(byte kind, ReadOnlySpan<byte> packet, uint id)
        {
            if (kind == KindSnapshot && (id == _clientRevision || IsNewer(id, _clientRevision))
                && Snapshot.TryRead(packet, out var snapshot))
            {
                if (id != _clientRevision)
                {
                    if (!snapshot.Has(Flags.Active) || ClientSnapshot?.Land != snapshot.Land)
                        _fxHead = _fxCount = 0;
                    ClientSnapshot = snapshot;
                    ClientPose = snapshot.Pose;
                }
                _clientRevision = id;
                _ackDue = true;
            }
            else if (kind == KindBuyResult && id == _buyId && TryReadBuyResult(packet, out bool approved))
                FinishBuy(approved ? BuyStatus.Approved : BuyStatus.Rejected);
            else if (kind == KindKongmingPose && ClientSnapshot?.Has(Flags.Active) == true
                && ClientSnapshot.Value.Pose.Has(PoseFlags.Present)
                && IsNewer(id, _clientPoseSeq) && KongmingPose.TryRead(packet, out var pose))
            {
                _clientPoseSeq = id;
                ClientPose = pose;
            }
            else if (kind == KindEastWindFx && ClientSnapshot?.Has(Flags.Active) == true
                && IsNewer(id, _clientFxSeq) && FxEvent.TryRead(packet, out var fx))
            {
                _clientFxSeq = id;
                if (_fxCount == FxEventCapacity) TryDequeueFx(out _);
                _fxEvents[(_fxHead + _fxCount) % FxEventCapacity] = fx;
                _fxCount++;
            }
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
            Func<BuyKind, byte, bool> executeBuy, SendDelegate send)
        {
            if (!Bind(Role.Host, generation)) return;
            ObserveClock(now);
            if (_nonce == 0) return;

            Snapshot snapshot = capture(now);
            bool processedBuy = _hostBuy.Id != 0;
            if (processedBuy)
            {
                var buy = _hostBuy;
                _hostBuy = default;
                bool approved = snapshot.CanPay(buy.Kind) && executeBuy(buy.Kind, buy.Price);
                (_lastBuyNonce, _lastBuyReqId, _lastBuyApproved) = (_nonce, buy.Id, approved);
                _replyDue = true;
                _replyAt = float.NegativeInfinity;
                snapshot = capture(now);
            }

            if (processedBuy || !snapshot.SameStatus(_hostSnapshot))
            {
                _hostRevision = NextNonZero(_hostRevision);
                _snapshotAcked = false;
                if (processedBuy || !_snapshotSendFailed) _snapshotAt = float.NegativeInfinity;
            }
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
            Span<byte> buy = stackalloc byte[11];
            WriteBuyRequest(buy, _nonce, _buyId, _buyKind, _buyPrice);
            _buyAt = now + (send(KindBuyRequest, buy) ? RetrySeconds : SendBackoffSeconds);
        }

        internal bool TryBeginBuy(BuyKind kind, byte expectedPrice, out uint reqId)
        {
            reqId = 0;
            if (_role != Role.Client || ClientSnapshot?.CanPay(kind) != true || !ValidPrice(kind, expectedPrice)
                || _buyId != 0 || _outcome.Status != BuyStatus.None) return false;
            reqId = _buyId = _nextBuyId;
            _nextBuyId = NextNonZero(_nextBuyId);
            (_buyKind, _buyPrice) = (kind, expectedPrice);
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

        internal bool SendPose(KongmingPose pose, SendDelegate send)
        {
            if (_role != Role.Host || _nonce == 0 || !pose.Valid) return false;
            Span<byte> packet = stackalloc byte[PoseBytes];
            WriteHeader(packet, _nonce, _hostPoseSeq = NextNonZero(_hostPoseSeq));
            pose.Write(packet.Slice(9));
            return send(KindKongmingPose, packet);
        }

        internal void SendFx(FxEvent fx, SendDelegate send)
        {
            if (_role != Role.Host || _nonce == 0 || !fx.Valid) return;
            Span<byte> packet = stackalloc byte[FxBytes];
            WriteHeader(packet, _nonce, _hostFxSeq = NextNonZero(_hostFxSeq));
            fx.Write(packet);
            send(KindEastWindFx, packet);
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
            _nonce = _clientRevision = _clientPoseSeq = _clientFxSeq = 0;
            _hostSnapshot = ClientSnapshot = null;
            ClientPose = default;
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

    private static bool ValidPrice(BuyKind kind, byte price)
        => kind switch { BuyKind.CottageVisit => price == 1, BuyKind.Prayer => price == 10, _ => false };

    internal static void WriteBuyRequest(Span<byte> packet, uint nonce, uint id, BuyKind kind, byte price)
    {
        WriteHeader(packet, nonce, id);
        packet[9] = (byte)kind;
        packet[10] = price;
    }

    internal static bool TryReadBuyRequest(ReadOnlySpan<byte> packet, out BuyKind kind, out byte price)
    {
        kind = default;
        price = 0;
        if (!ValidHeader(packet, 11)) return false;
        kind = (BuyKind)packet[9];
        price = packet[10];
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
        => packet.Length == bytes && packet[0] == ProtocolVersion
            && BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(1)) != 0
            && BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(5)) != 0;

    private static bool Finite(float x, float y, float z)
        => float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z);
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


#if !ZHUGE_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
internal static class ZhugeNetwork
{
    internal static readonly ZhugeSync.Engine Sync = new(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0));
    private static bool _registered, _wasOnline, _hostDirty = true;
    private static IntPtr _hostLayer, _clientLayer, _clientGame;
    private static int _hostGeneration, _clientLand = -1;
    private static ZhugeSync.Snapshot _hostSnapshot;
    private static float _lastHostScan = float.NegativeInfinity;
    private static ZhugeSync.KongmingPose? _lastPose;
    private static float _lastPoseAt = float.NegativeInfinity;

    internal static bool IsOnlineClient => ZhugePersistence.IsOnlineClient();
    internal static bool AllowsHostAuthority => ZhugePersistence.HasWorldAuthSafe();
    internal static bool RemoteMenuOpen(Game game)
        => game != null && game.state == Game.State.Menu && NetworkBigBoss.IsOnline && game.playingOrInMenuWithClient;

    internal static ZhugeSync.Snapshot? ClientSnapshot => Sync.ClientSnapshot;
    internal static bool ClientActive => IsOnlineClient && ClientSnapshot?.Has(ZhugeSync.Flags.Active) == true
        && Managers.Inst?.game is { } game && game.currentLand == ClientSnapshot.Value.Land;
    internal static int ClientVisits => ClientActive ? ClientSnapshot.Value.Visits : 0;
    internal static bool ClientPlaying => IsOnlineClient && Time.timeScale > 0f
        && Managers.Inst?.game?.state is Game.State.Playing or Game.State.NetworkClientPlaying;

    internal static bool TryBeginClientBuy(ZhugeSync.BuyKind kind, byte price, out uint reqId)
        => Sync.TryBeginBuy(kind, price, out reqId);

    internal static void CancelClientBuy()
    {
        Sync.CancelBuy();
        ApplyBuyOutcome();
    }

    internal static void NotifyHostDirty() => _hostDirty = true;

    internal static void BroadcastKongmingPose(ZhugeSync.KongmingPose pose, float now)
    {
        if (!AllowsHostAuthority) return;
        if (_lastPose is { } last)
        {
            if (pose == last) return;
            if (now >= _lastPoseAt && now < _lastPoseAt + ZhugeSync.PoseSendIntervalSeconds) return;
        }
        if (Sync.SendPose(pose, Send))
        {
            _lastPose = pose;
            _lastPoseAt = now;
        }
    }

    internal static void BroadcastEastWindFx(float x, float y, float z, int direction)
    {
        if (!AllowsHostAuthority) return;
        Sync.SendFx(new(direction < 0 ? (byte)0 : (byte)1, x, y, z), Send);
    }

    internal static void Tick()
    {
        if (!_registered)
        {
            CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelZhuge, Sync.Receive, Sync.OnBindingInvalidated, Reset);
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
        CoopRpcTransport.TryGetBindingGeneration(ZhugeSync.PlayerOne, out int generation);
        if (AllowsHostAuthority)
        {
            if (_hostLayer != layerId || _hostGeneration != generation)
            {
                NotifyHostDirty();
                _lastPose = null;
            }
            _clientLayer = _clientGame = IntPtr.Zero;
            _clientLand = -1;
            _hostLayer = layerId;
            _hostGeneration = generation;
            Sync.HostTick(now, generation, CaptureHostSnapshot, ServeRemotePurchase, Send);
            ApplyBuyOutcome();
            var pose = Sync.HostPose;
            if (pose.Has(ZhugeSync.PoseFlags.Present)) BroadcastKongmingPose(pose, now);
            else _lastPose = null;
            return;
        }

        var game = managers?.game;
        var gameId = game != null ? game.Pointer : IntPtr.Zero;
        int land = game != null ? game.currentLand : -1;
        if (_clientLayer != layerId || _clientGame != gameId || _clientLand != land)
        {
            Sync.Reset();
            ZhugeRuntime.ClearClient("world-changed");
            _clientLayer = layerId;
            _clientGame = gameId;
            _clientLand = land;
        }
        Sync.ClientTick(now, layerId == IntPtr.Zero ? 0 : generation, Send);
        ApplyBuyOutcome();
    }

    private static bool ServeRemotePurchase(ZhugeSync.BuyKind kind, byte price)
    {
        bool approved = ZhugeRuntime.TryServeRemotePurchase(kind, price);
        NotifyHostDirty();
        return approved;
    }

    private static ZhugeSync.Snapshot CaptureHostSnapshot(float now)
    {
        if (_hostDirty || now < _lastHostScan || now >= _lastHostScan + ZhugeSync.HostScanSeconds)
        {
            _hostSnapshot = ZhugeRuntime.CaptureHostStatus();
            _hostDirty = false;
            _lastHostScan = now;
        }

        if (!_hostSnapshot.Has(ZhugeSync.Flags.Active)) return _hostSnapshot;
        var state = _hostSnapshot.State;
        if (ZhugeRuntime.HostPaymentsPaused) state |= ZhugeSync.Flags.Paused;
        if (ZhugeEastWindRuntime.Engaged) state |= ZhugeSync.Flags.PrayerEngaged;
        if (ZhugeEastWindRuntime.ShowDipper) state |= ZhugeSync.Flags.DipperVisible;
        return _hostSnapshot with
        {
            State = state, Pose = ZhugeRuntime.CaptureHostPose(), EastWindElapsed = ZhugeEastWindRuntime.Elapsed,
        };
    }

    private static void ApplyBuyOutcome()
    {
        if (Sync.TryConsumeBuyOutcome(out var status, out uint id)) ZhugeRuntime.ApplyClientBuyOutcome(status, id);
    }

    private static bool Send(byte kind, ReadOnlySpan<byte> payload)
        => NetworkBigBoss.IsOnline && NetworkBigBoss.HasClientCaughtUp
            && (!AllowsHostAuthority || NetworkBigBoss.IsClientPresent)
            && CoopRpcTransport.Enqueue(ZhugeSync.PlayerOne, CoopRpcTransport.ChannelZhuge, kind, payload);

    private static void Reset()
    {
        Sync.ResetSession();
        _wasOnline = false;
        _hostLayer = _clientLayer = _clientGame = IntPtr.Zero;
        _hostGeneration = 0;
        _clientLand = -1;
        _lastPose = null;
        NotifyHostDirty();
    }
}
#endif
