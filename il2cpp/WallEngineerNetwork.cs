using System;
using System.Buffers.Binary;
#if !WALL_ENGINEER_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class WallEngineerSync
{
    internal const byte ProtocolVersion = 1;
    internal const int PlayerOne = 1, MaxWalls = 2, SnapshotBytes = 28, RequestBytes = 5, AckBytes = 9;
    internal const float RetrySeconds = 2f, KeepaliveSeconds = 5f, SendBackoffSeconds = 0.5f, HostScanSeconds = 0.25f;
    internal const byte KindRequest = 1, KindSnapshot = 2, KindAck = 3;

    internal enum HeaderType : byte { None, SemiStatic, Dynamic }

    internal readonly record struct WallSlot(HeaderType Type, short NetId, int TargetInitialHp)
    {
        internal static readonly WallSlot Empty = new(HeaderType.None, -1, 0);
        internal bool HasWall => Type != HeaderType.None;
        internal bool SameWall(WallSlot other) => HasWall && Type == other.Type && NetId == other.NetId;
        internal bool Valid => Type <= HeaderType.Dynamic
            && (HasWall ? NetId >= 0 && TargetInitialHp > 0 : NetId == -1 && TargetInitialHp == 0);

        internal void Write(Span<byte> slot)
        {
            slot[0] = (byte)Type;
            BinaryPrimitives.WriteInt16LittleEndian(slot.Slice(1), NetId);
            BinaryPrimitives.WriteInt32LittleEndian(slot.Slice(3), TargetInitialHp);
        }

        internal static WallSlot Read(ReadOnlySpan<byte> slot)
            => new((HeaderType)slot[0], BinaryPrimitives.ReadInt16LittleEndian(slot.Slice(1)),
                BinaryPrimitives.ReadInt32LittleEndian(slot.Slice(3)));
    }

    internal sealed record Snapshot(bool Enabled, bool Ready, bool AuthorityAvailable, byte Multiplier,
        byte EligibleWallCount, WallEngineerUnavailableReason Reason, WallSlot Left, WallSlot Right)
    {
        internal void Write(Span<byte> packet, uint nonce, uint revision)
        {
            WriteHeader(packet, nonce, revision);
            packet[9] = (byte)((Enabled ? 1 : 0) | (Ready ? 2 : 0) | (AuthorityAvailable ? 4 : 0));
            packet[10] = Multiplier;
            packet[11] = EligibleWallCount;
            packet[12] = (byte)Reason;
            packet[13] = 0;
            Left.Write(packet.Slice(14, 7));
            Right.Write(packet.Slice(21, 7));
        }

        internal static bool TryRead(ReadOnlySpan<byte> packet, out Snapshot snapshot)
        {
            snapshot = null;
            if (packet.Length != SnapshotBytes || packet[0] != ProtocolVersion || packet[9] > 7
                || packet[11] > MaxWalls || packet[12] > 7 || packet[13] != 0) return false;

            byte flags = packet[9], multiplier = packet[10];
            bool enabled = (flags & 1) != 0, ready = (flags & 2) != 0;
            if (ready ? !enabled || multiplier is < 1 or > 3 : multiplier != 0) return false;

            var left = WallSlot.Read(packet.Slice(14, 7));
            var right = WallSlot.Read(packet.Slice(21, 7));
            if (!left.Valid || !right.Valid || left.SameWall(right)) return false;
            snapshot = new Snapshot(enabled, ready, (flags & 4) != 0, multiplier, packet[11],
                (WallEngineerUnavailableReason)packet[12], left, right);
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
        private Snapshot _hostSnapshot;
        internal Snapshot ClientSnapshot { get; private set; }
        private bool _snapshotAcked, _snapshotSendFailed, _ackDue;
        private float _lastTickAt, _snapshotAt, _lastRequestAt, _requestBackoffAt, _ackAt;

        internal Engine(uint initialNonce = 1)
        {
            _nextNonce = initialNonce == 0 ? 1u : initialNonce;
            Reset();
        }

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
                _snapshotAcked = false;
                if (!_snapshotSendFailed) _snapshotAt = float.NegativeInfinity;
                return;
            }

            if (nonce != _nonce || packet.Length < AckBytes) return;
            uint revision = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(5));
            if (revision == 0) return;
            if (_role == Role.Host && kind == KindAck && packet.Length == AckBytes && revision == _hostRevision)
                _snapshotAcked = true;
            else if (_role == Role.Client && kind == KindSnapshot
                && (revision == _clientRevision || IsNewer(revision, _clientRevision))
                && Snapshot.TryRead(packet, out var snapshot))
            {
                if (revision != _clientRevision) ClientSnapshot = snapshot;
                _clientRevision = revision;
                _ackDue = true;
            }
        }

        internal void HostTick(float now, int generation, Func<float, Snapshot> capture, SendDelegate send)
        {
            if (!Bind(Role.Host, generation)) return;
            ObserveClock(now);
            if (_nonce == 0) return;

            var snapshot = capture(now);
            if (snapshot != _hostSnapshot)
            {
                _hostSnapshot = snapshot;
                _hostRevision = _nextHostRevision;
                _nextHostRevision = NextNonZero(_nextHostRevision);
                _snapshotAcked = false;
                if (!_snapshotSendFailed) _snapshotAt = float.NegativeInfinity;
            }

            if (_snapshotAcked || now < _snapshotAt) return;
            Span<byte> packet = stackalloc byte[SnapshotBytes];
            _hostSnapshot.Write(packet, _nonce, _hostRevision);
            _snapshotSendFailed = !send(KindSnapshot, packet);
            _snapshotAt = now + (_snapshotSendFailed ? SendBackoffSeconds : RetrySeconds);
        }

        internal void ClientTick(float now, int generation, SendDelegate send)
        {
            if (!Bind(Role.Client, generation)) return;
            ObserveClock(now);
            if (_ackDue && now >= _ackAt)
            {
                Span<byte> ack = stackalloc byte[AckBytes];
                WriteHeader(ack, _nonce, _clientRevision);
                _ackDue = !send(KindAck, ack);
                _ackAt = _ackDue ? now + SendBackoffSeconds : float.NegativeInfinity;
            }

            float interval = ClientSnapshot == null ? RetrySeconds : KeepaliveSeconds;
            if (now < _lastRequestAt + interval || now < _requestBackoffAt) return;
            Span<byte> request = stackalloc byte[RequestBytes];
            WriteHeader(request, _nonce);
            if (send(KindRequest, request)) _lastRequestAt = now;
            else _requestBackoffAt = now + SendBackoffSeconds;
        }

        internal bool OnBindingInvalidated(int playerId, int generation)
        {
            if (_role == Role.None || playerId != PlayerOne || generation != _generation) return false;
            Reset();
            return true;
        }

        internal void Reset()
        {
            _role = Role.None;
            _generation = 0;
            _nonce = _hostRevision = _clientRevision = 0;
            _hostSnapshot = ClientSnapshot = null;
            _snapshotAcked = _snapshotSendFailed = _ackDue = false;
            _lastTickAt = _snapshotAt = _lastRequestAt = _requestBackoffAt = _ackAt = float.NegativeInfinity;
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
                _snapshotAt = _requestBackoffAt = _ackAt = now;
            }
            _lastTickAt = now;
        }
    }

    private static void WriteHeader(Span<byte> packet, uint nonce, uint revision = 0)
    {
        packet[0] = ProtocolVersion;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(1), nonce);
        if (packet.Length >= AckBytes) BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(5), revision);
    }

    private static bool IsNewer(uint value, uint previous) => previous == 0 || unchecked((int)(value - previous)) > 0;
    private static uint NextNonZero(uint value) => value == uint.MaxValue ? 1u : value + 1u;
}

#if !WALL_ENGINEER_SYNC_ONLY && (BIE || (ANDROID && IL2CPP))
internal static class WallEngineerNetwork
{
    private sealed class Mirror
    {
        internal Wall Wall;
        internal IntPtr WallPtr;
        internal int InstanceId;
        internal WallEngineerSync.HeaderType HeaderType;
        internal short NetId;
        internal int BaseInitial, AppliedInitial;
        internal Kingdom Kingdom;
        internal IntPtr KingdomPtr;
        internal bool ReleaseBlocked, Leaving;
    }

    private static readonly WallEngineerSync.Engine Sync = new(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0));
    private static readonly Mirror[] _mirrors = new Mirror[WallEngineerSync.MaxWalls];
    private static bool _registered, _wasOnline, _hostDirty = true;
    private static IntPtr _hostLayer, _clientLayer;
    private static float _lastHostScan = float.NegativeInfinity;
    private static WallEngineerSync.Snapshot _hostSnapshot;
    private static long _clientStatusVersion;
    private static WallEngineerStatus _clientStatus = new(true, false, false, 0, 0, 0, WallEngineerUnavailableReason.Loading);
    private static float _nextFaultLog;

    internal static bool IsOnlineClient
    {
        get
        {
            try { return NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth; }
            catch { return false; }
        }
    }

    internal static bool AllowsHostAuthority => NetworkBigBoss.HasWorldAuth;

    internal static WallEngineerStatus ClientStatus => _clientStatus;

    private static void UpdateClientStatus()
    {
        var snapshot = Sync.ClientSnapshot;
        bool enabled = snapshot?.Enabled ?? true, ready = snapshot?.Ready ?? false;
        int multiplier = snapshot?.Multiplier ?? 0, count = snapshot?.EligibleWallCount ?? 0;
        var reason = snapshot?.Reason ?? WallEngineerUnavailableReason.Loading;
        if (_clientStatus.Enabled != enabled || _clientStatus.Ready != ready
            || _clientStatus.AppliedMultiplier != multiplier || _clientStatus.EligibleWallCount != count
            || _clientStatus.Reason != reason)
        {
            _clientStatus = new WallEngineerStatus(enabled, false, ready, multiplier, count, ++_clientStatusVersion, reason);
        }
    }

    internal static void NotifyHostDirty() => _hostDirty = true;

    internal static void Tick(Managers managers)
    {
        try
        {
            if (!_registered)
            {
                CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelWallEngineer, Receive, OnBindingInvalidated, OnSessionReset);
                _registered = true;
            }
            if (!NetworkBigBoss.IsOnline)
            {
                if (_wasOnline) OnSessionReset();
                else ClearMirrors();
                return;
            }

            _wasOnline = true;
            var layer = managers?.world?.gameLayer;
            var layerId = layer != null ? layer.Pointer : IntPtr.Zero;
            float now = Time.unscaledTime;
            CoopRpcTransport.TryGetBindingGeneration(WallEngineerSync.PlayerOne, out int generation);

            if (AllowsHostAuthority)
            {
                if (!ClearMirrors()) return;
                _clientLayer = IntPtr.Zero;
                if (layerId != _hostLayer) NotifyHostDirty();
                _hostLayer = layerId;
                Sync.HostTick(now, generation, CaptureHostSnapshot, Send);
                return;
            }

            _hostLayer = IntPtr.Zero;
            if (_clientLayer != layerId)
            {
                Sync.Reset();
                ClearMirrors();
                _clientLayer = layerId;
            }
            Sync.ClientTick(now, layerId == IntPtr.Zero ? 0 : generation, Send);
            UpdateClientStatus();
            SyncClientMirrors(managers, layer);
        }
        catch (Exception ex) { LogFault("tick", ex); }
    }

    private static WallEngineerSync.Snapshot CaptureHostSnapshot(float now)
    {
        if (!_hostDirty && _hostSnapshot != null && now >= _lastHostScan
            && now < _lastHostScan + WallEngineerSync.HostScanSeconds) return _hostSnapshot;

        WallEngineerRuntime.CopyHostSyncSnapshot(out var status, out var leftWall, out int leftTarget,
            out var rightWall, out int rightTarget);
        var left = CaptureWall(leftWall, leftTarget);
        var right = CaptureWall(rightWall, rightTarget);
        if (left.SameWall(right)) right = WallEngineerSync.WallSlot.Empty;
        _hostSnapshot = new WallEngineerSync.Snapshot(status.Enabled, status.Ready, status.AuthorityAvailable,
            (byte)status.AppliedMultiplier, (byte)status.EligibleWallCount, status.Reason, left, right);
        _hostDirty = false;
        _lastHostScan = now;
        return _hostSnapshot;
    }

    private static WallEngineerSync.WallSlot CaptureWall(Wall wall, int target)
    {
        if (wall == null) return WallEngineerSync.WallSlot.Empty;
        var root = wall.gameObject;
        var slot = FromHeader(wall.parentHeaderRef, root, target);
        if (slot.HasWall) return slot;

        var postbox = NetworkPostbox.Instance;
        var semi = postbox?.MasterSemiCRPCHLookup;
        if (semi != null && semi.TryGetValue(root, out var header))
        {
            slot = FromHeader(header, root, target);
            if (slot.HasWall) return slot;
        }
        var dynamicHeaders = postbox?.MasterDynCRPCHLookup;
        return dynamicHeaders != null && dynamicHeaders.TryGetValue(root, out header)
            ? FromHeader(header, root, target) : WallEngineerSync.WallSlot.Empty;
    }

    private static WallEngineerSync.WallSlot FromHeader(CRPCHeader header, GameObject root, int target)
    {
        var referenced = header?.referencedGO;
        if (referenced == null || referenced.Pointer != root.Pointer) return WallEngineerSync.WallSlot.Empty;

        var type = header.HeaderType switch
        {
            CRPCType.SemiStatic => WallEngineerSync.HeaderType.SemiStatic,
            CRPCType.Dynamic => WallEngineerSync.HeaderType.Dynamic,
            _ => WallEngineerSync.HeaderType.None,
        };
        short netId = header.NetID;
        return type != WallEngineerSync.HeaderType.None && netId >= 0
            ? new WallEngineerSync.WallSlot(type, netId, target) : WallEngineerSync.WallSlot.Empty;
    }

    private static void SyncClientMirrors(Managers managers, Transform layer)
    {
        var snapshot = Sync.ClientSnapshot;
        var kingdom = managers?.kingdom;
        if (!IsOnlineClient || snapshot == null || !snapshot.Enabled || !snapshot.Ready
            || layer == null || kingdom == null || !kingdom.gameObject.activeInHierarchy)
        {
            ClearMirrors();
            return;
        }

        var left = ResolveWall(snapshot.Left, layer);
        var right = ResolveWall(snapshot.Right, layer);
        if (left != null && right != null && left.Pointer == right.Pointer) right = null;

        // Return both outgoing leases before either slot can capture a new native baseline.
        bool released = ReleaseMismatch(0, snapshot.Left, left, kingdom);
        released &= ReleaseMismatch(1, snapshot.Right, right, kingdom);
        if (!released) return;

        ApplyMirror(0, snapshot.Left, left, kingdom);
        ApplyMirror(1, snapshot.Right, right, kingdom);
    }

    private static Wall ResolveWall(WallEngineerSync.WallSlot slot, Transform layer)
    {
        if (!slot.HasWall) return null;
        var type = slot.Type == WallEngineerSync.HeaderType.SemiStatic ? CRPCType.SemiStatic : CRPCType.Dynamic;
        var wall = NetworkPostbox.Instance?.GetHeaderFromID(slot.NetId, type)?.referencedGO?.GetComponent<Wall>();
        return wall != null && wall.gameObject.activeInHierarchy && wall.transform.IsChildOf(layer)
            && wall._damageable != null && (wall._workableBuilding == null || !wall._workableBuilding.UnderConstruction)
            ? wall : null;
    }

    private static bool ReleaseMismatch(int index, WallEngineerSync.WallSlot slot, Wall wall, Kingdom kingdom)
    {
        var mirror = _mirrors[index];
        if (mirror == null) return true;
        if (mirror.HeaderType == slot.Type && mirror.NetId == slot.NetId && mirror.KingdomPtr == kingdom.Pointer)
        {
            if (mirror.Leaving && (wall == null || Matches(mirror, wall)))
                return ReleaseMirror(index, keepIdentity: true);
            if (Matches(mirror, wall)) return true;
        }
        return ReleaseMirror(index);
    }

    private static void ApplyMirror(int index, WallEngineerSync.WallSlot slot, Wall wall, Kingdom kingdom)
    {
        if (wall == null) return;
        try
        {
            var mirror = _mirrors[index];
            if (mirror != null && (mirror.Leaving || mirror.ReleaseBlocked)) return;

            var damageable = wall._damageable;
            int current = damageable.initialHitPoints;
            if (mirror == null)
            {
                if (current <= 0) return;
                mirror = new Mirror
                {
                    Wall = wall, WallPtr = wall.Pointer, InstanceId = wall.gameObject.GetInstanceID(),
                    HeaderType = slot.Type, NetId = slot.NetId, BaseInitial = current, AppliedInitial = current,
                    Kingdom = kingdom, KingdomPtr = kingdom.Pointer,
                };
                _mirrors[index] = mirror;
            }

            if (current != mirror.AppliedInitial)
            {
                mirror.ReleaseBlocked = true;
                return;
            }
            if (current != slot.TargetInitialHp) WriteInitial(mirror, damageable, slot.TargetInitialHp);
        }
        catch (Exception ex) { LogFault("mirror-apply", ex); }
    }

    private static bool Matches(Mirror mirror, Wall wall)
        => wall != null && wall.Pointer == mirror.WallPtr && wall.gameObject.GetInstanceID() == mirror.InstanceId;

    private static bool ReleaseMirror(int index, bool keepIdentity = false)
    {
        var mirror = _mirrors[index];
        if (mirror == null) return true;
        try
        {
            if (!mirror.ReleaseBlocked && mirror.AppliedInitial != mirror.BaseInitial && Matches(mirror, mirror.Wall))
            {
                var damageable = mirror.Wall._damageable;
                if (damageable != null)
                {
                    if (damageable.initialHitPoints == mirror.AppliedInitial)
                        WriteInitial(mirror, damageable, mirror.BaseInitial);
                    else
                        mirror.ReleaseBlocked = true;
                }
            }
            if (!keepIdentity) _mirrors[index] = null;
            return true;
        }
        catch (Exception ex)
        {
            LogFault("mirror-release", ex);
            return false;
        }
    }

    private static void WriteInitial(Mirror mirror, Damageable damageable, int target)
    {
        bool? intactBefore = ReadIntact(mirror.Wall);
        damageable.initialHitPoints = target;
        mirror.AppliedInitial = target;
        try { mirror.Wall.UpdateGraphics(); }
        catch (Exception ex) { LogFault("mirror-graphics", ex); }

        bool? intactAfter = ReadIntact(mirror.Wall);
        if (intactBefore.HasValue && intactAfter.HasValue && intactBefore != intactAfter
            && mirror.Kingdom != null && mirror.Kingdom.Pointer == mirror.KingdomPtr)
        {
            try { mirror.Kingdom.CalculateBordersNow(); }
            catch (Exception ex) { LogFault("mirror-borders", ex); }
        }
    }

    private static bool? ReadIntact(Wall wall)
    {
        try { return wall.isIntact; }
        catch (Exception ex) { LogFault("mirror-intact", ex); return null; }
    }

    private static bool ClearMirrors()
    {
        bool released = true;
        for (int i = 0; i < _mirrors.Length; i++) released &= ReleaseMirror(i);
        return released;
    }

    internal static void OnWallLeaving(Wall wall)
    {
        for (int i = 0; i < _mirrors.Length; i++)
        {
            var mirror = _mirrors[i];
            if (mirror == null || !Matches(mirror, wall)) continue;
            // The old header can remain visible until native wall removal completes.
            mirror.Leaving = true;
            ReleaseMirror(i, keepIdentity: true);
        }
    }

    internal static bool OnWorldCleared()
    {
        if (_clientLayer != IntPtr.Zero) Sync.Reset();
        _clientLayer = _hostLayer = IntPtr.Zero;
        UpdateClientStatus();
        NotifyHostDirty();
        return ClearMirrors();
    }

    private static void OnBindingInvalidated(int playerId, int generation)
    {
        if (!Sync.OnBindingInvalidated(playerId, generation)) return;
        UpdateClientStatus();
        ClearMirrors();
        NotifyHostDirty();
    }

    private static void OnSessionReset()
    {
        Sync.Reset();
        _wasOnline = false;
        OnWorldCleared();
    }

    private static bool Send(byte kind, ReadOnlySpan<byte> payload)
        => NetworkBigBoss.IsOnline && NetworkBigBoss.HasClientCaughtUp
            && (!AllowsHostAuthority || NetworkBigBoss.IsClientPresent)
            && CoopRpcTransport.Enqueue(WallEngineerSync.PlayerOne, CoopRpcTransport.ChannelWallEngineer, kind, payload);

    private static void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> payload)
        => Sync.Receive(playerId, generation, kind, payload);

    private static void LogFault(string where, Exception ex)
    {
        if (Time.unscaledTime < _nextFaultLog) return;
        _nextFaultLog = Time.unscaledTime + WallEngineerRules.FaultLogIntervalSeconds;
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[WallEngineerNetwork] " + where + ": " + ex.GetType().Name); }
        catch { }
    }
}
#endif
