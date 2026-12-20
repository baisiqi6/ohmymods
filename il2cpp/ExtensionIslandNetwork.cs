using System;
using System.Buffers.Binary;
#if !EXTENSION_ISLAND_SYNC_ONLY && (BIE || ANDROID)
using System.Collections.Generic;
using UnityEngine;
#if ANDROID && IL2CPP
using Il2Cpp;
#endif
#endif

namespace KingdomEnhancedMod;

internal readonly record struct ExtensionIslandChestState(short NetId, byte SlotIndex, byte Amount, float X, float Y, bool Triggered)
{
    internal bool CanSpawn => NetId > 0 && Amount != 0 && !Triggered;
}

internal readonly record struct ExtensionIslandSnapshot(byte Flags, int BiomeIndex, int CurrentLand, ExtensionIslandChestState[] Chests)
{
    internal static readonly ExtensionIslandSnapshot Empty = new(0, -1, -1, Array.Empty<ExtensionIslandChestState>());
    internal bool Active => (Flags & ExtensionIslandSync.FlagActive) != 0;
    internal bool HostOnExtensionLand => (Flags & ExtensionIslandSync.FlagHostOnExtensionLand) != 0;
    internal int Bytes => ExtensionIslandSync.SnapshotHeaderBytes + Chests.Length * ExtensionIslandSync.ChestBytes;
    internal bool SameMap(ExtensionIslandSnapshot other)
        => Flags == other.Flags && BiomeIndex == other.BiomeIndex && CurrentLand == other.CurrentLand;

    internal static bool ContainsChest(ReadOnlySpan<ExtensionIslandChestState> chests, short netId)
    {
        foreach (var chest in chests)
            if (chest.NetId == netId) return true;
        return false;
    }
}

internal sealed class ExtensionIslandSync
{
    internal const int PlayerOne = 1, MaxChests = 4;
    internal const int HelloBytes = 12, SnapshotHeaderBytes = 16, ChestBytes = 14, AckBytes = 8;
    internal const byte KindHello = 1, KindSnapshot = 2, KindAck = 3;
    internal const byte FlagActive = 1 << 0, FlagHostOnExtensionLand = 1 << 1,
        FlagSlot0Available = 1 << 2, FlagSlot1Available = 1 << 3, FlagSlot2Available = 1 << 4,
        FlagCrossWorldMountsEnabled = 1 << 5;
    private const byte AllFlags = FlagActive | FlagHostOnExtensionLand | FlagSlot0Available
        | FlagSlot1Available | FlagSlot2Available | FlagCrossWorldMountsEnabled;
    internal const float RetrySeconds = 2f, KeepaliveSeconds = 5f;

    internal delegate bool SendDelegate(byte kind, ReadOnlySpan<byte> payload);

    private readonly Func<uint> _newNonce;
    private int _generation, _clientLand = -1;
    private bool _isHost;
    private float _nextHostSend, _nextHello;
    private uint _hostNonce, _hostRevision, _clientNonce, _lastClientNonce, _clientRevision;
    private bool _streamScopeAcked, _ackPending, _clientMapDirty, _clientChestsDirty;
    private ExtensionIslandSnapshot _hostSnapshot;
    internal ExtensionIslandSnapshot ClientSnapshot { get; private set; } = ExtensionIslandSnapshot.Empty;
    internal bool ClientChestsNeedReconcile => _clientChestsDirty;

    internal ExtensionIslandSync(Func<uint> newNonce = null)
        => _newNonce = newNonce ?? (() => BinaryPrimitives.ReadUInt32LittleEndian(Guid.NewGuid().ToByteArray()));

    internal static void EncodeHello(Span<byte> packet, uint nonce, int generation, int land)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(packet, nonce);
        BinaryPrimitives.WriteInt32LittleEndian(packet.Slice(4), generation);
        BinaryPrimitives.WriteInt32LittleEndian(packet.Slice(8), land);
    }

    internal static bool TryDecodeHello(ReadOnlySpan<byte> packet, out uint nonce, out int generation, out int land)
    {
        nonce = 0;
        generation = 0;
        land = -1;
        if (packet.Length != HelloBytes) return false;
        nonce = BinaryPrimitives.ReadUInt32LittleEndian(packet);
        generation = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(4));
        land = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(8));
        return nonce != 0 && generation > 0 && IsWireLand(land);
    }

    internal static void EncodeAck(Span<byte> packet, uint nonce, uint revision)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(packet, nonce);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(4), revision);
    }

    internal static bool TryDecodeAck(ReadOnlySpan<byte> packet, out uint nonce, out uint revision)
    {
        nonce = revision = 0;
        if (packet.Length != AckBytes) return false;
        nonce = BinaryPrimitives.ReadUInt32LittleEndian(packet);
        revision = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(4));
        return nonce != 0 && revision != 0;
    }

    internal static void EncodeSnapshot(Span<byte> packet, ExtensionIslandSnapshot snapshot, uint nonce, uint revision)
    {
        EncodeAck(packet, nonce, revision);
        packet[8] = snapshot.Flags;
        packet[9] = unchecked((byte)snapshot.BiomeIndex);
        packet[10] = unchecked((byte)snapshot.CurrentLand);
        packet[11] = (byte)snapshot.Chests.Length;
        packet.Slice(12, 4).Clear();

        int offset = SnapshotHeaderBytes;
        foreach (var chest in snapshot.Chests)
        {
            var fields = packet.Slice(offset, ChestBytes);
            BinaryPrimitives.WriteInt16LittleEndian(fields, chest.NetId);
            fields[2] = chest.SlotIndex;
            fields[3] = chest.Amount;
            BinaryPrimitives.WriteInt32LittleEndian(fields.Slice(4), BitConverter.SingleToInt32Bits(chest.X));
            BinaryPrimitives.WriteInt32LittleEndian(fields.Slice(8), BitConverter.SingleToInt32Bits(chest.Y));
            BinaryPrimitives.WriteUInt16LittleEndian(fields.Slice(12), chest.Triggered ? (ushort)1 : (ushort)0);
            offset += ChestBytes;
        }
    }

    internal static bool TryDecodeSnapshot(ReadOnlySpan<byte> packet, out uint nonce, out uint revision,
        out ExtensionIslandSnapshot snapshot)
    {
        snapshot = ExtensionIslandSnapshot.Empty;
        nonce = revision = 0;
        if (packet.Length < SnapshotHeaderBytes || !TryDecodeAck(packet.Slice(0, AckBytes), out nonce, out revision))
            return false;
        byte flags = packet[8];
        int biome = unchecked((sbyte)packet[9]);
        int land = unchecked((sbyte)packet[10]);
        int count = packet[11];
        if ((flags & ~AllFlags) != 0 || biome is not (-1 or MountIslandSplitPolicy.GreeceBiomeIndex or MountIslandSplitPolicy.EgyptBiomeIndex)
            || !IsWireLand(land) || count > MaxChests || packet.Length != SnapshotHeaderBytes + count * ChestBytes)
            return false;

        Span<ExtensionIslandChestState> chests = stackalloc ExtensionIslandChestState[count];
        int slots = 0;
        for (int i = 0; i < count; i++)
        {
            var fields = packet.Slice(SnapshotHeaderBytes + i * ChestBytes, ChestBytes);
            short netId = BinaryPrimitives.ReadInt16LittleEndian(fields);
            int slot = fields[2];
            float x = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(fields.Slice(4)));
            float y = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(fields.Slice(8)));
            ushort chestFlags = BinaryPrimitives.ReadUInt16LittleEndian(fields.Slice(12));
            if (netId <= 0 || slot >= MaxChests || (slots & (1 << slot)) != 0 || chestFlags > 1
                || !float.IsFinite(x) || !float.IsFinite(y) || ExtensionIslandSnapshot.ContainsChest(chests.Slice(0, i), netId))
                return false;
            chests[i] = new ExtensionIslandChestState(netId, (byte)slot, fields[3], x, y, chestFlags == 1);
            slots |= 1 << slot;
        }
        snapshot = new ExtensionIslandSnapshot(flags, biome, land, count == 0 ? ExtensionIslandSnapshot.Empty.Chests : chests.ToArray());
        return true;
    }

    private static bool IsWireLand(int land) => land is >= -1 and <= 31;

    internal void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> packet)
    {
        if (playerId != PlayerOne || generation <= 0 || generation != _generation) return;
        if (_isHost)
        {
            if (kind == KindHello && TryDecodeHello(packet, out uint nonce, out _, out _) && nonce != _hostNonce)
            {
                _hostNonce = nonce;
                _streamScopeAcked = false;
                _nextHostSend = 0;
            }
            if (kind == KindAck && TryDecodeAck(packet, out nonce, out uint revision)
                && nonce == _hostNonce && revision == _hostRevision)
                _streamScopeAcked = true;
            return;
        }

        if (kind != KindSnapshot || !TryDecodeSnapshot(packet, out uint echo, out uint incoming, out var snapshot)
            || echo != _clientNonce || (_clientRevision != 0 && unchecked((int)(incoming - _clientRevision)) < 0))
            return;

        // A duplicate means the previous ACK may have been lost.
        _ackPending = true;
        if (incoming == _clientRevision) return;
        _clientMapDirty |= !ClientSnapshot.SameMap(snapshot);
        _clientChestsDirty = true;
        ClientSnapshot = snapshot;
        _clientRevision = incoming;
    }

    internal void HostTick(float now, bool online, int generation, ExtensionIslandSnapshot snapshot, SendDelegate send)
    {
        if (!online) { Reset(); return; }
        Bind(generation, true);
        if (generation <= 0) return;

        if (_hostSnapshot.Chests == null || !_hostSnapshot.SameMap(snapshot) || !_hostSnapshot.Chests.AsSpan().SequenceEqual(snapshot.Chests))
        {
            _hostSnapshot = snapshot;
            if (++_hostRevision == 0) _hostRevision = 1;
            _streamScopeAcked = false;
            _nextHostSend = 0;
        }
        if (_hostNonce == 0 || _streamScopeAcked || now < _nextHostSend) return;
        Span<byte> packet = stackalloc byte[_hostSnapshot.Bytes];
        EncodeSnapshot(packet, _hostSnapshot, _hostNonce, _hostRevision);
        if (send(KindSnapshot, packet)) _nextHostSend = now + RetrySeconds;
    }

    internal void ClientTick(float now, bool online, int generation, int land, SendDelegate send)
    {
        if (!online) { Reset(); return; }
        Bind(generation, false);
        if (generation <= 0) return;
        if (!IsWireLand(land)) land = -1;
        if (_clientLand != land) OnClientLandChanged();
        _clientLand = land;
        if (_clientNonce == 0)
        {
            uint nonce = _newNonce();
            if (nonce == 0 || nonce == _lastClientNonce) nonce = _lastClientNonce == uint.MaxValue ? 1 : _lastClientNonce + 1;
            _clientNonce = _lastClientNonce = nonce;
        }

        if (_ackPending)
        {
            Span<byte> ack = stackalloc byte[AckBytes];
            EncodeAck(ack, _clientNonce, _clientRevision);
            if (send(KindAck, ack)) _ackPending = false;
        }
        if (now < _nextHello) return;
        Span<byte> hello = stackalloc byte[HelloBytes];
        EncodeHello(hello, _clientNonce, generation, land);
        if (send(KindHello, hello))
            _nextHello = now + (_clientRevision == 0 ? RetrySeconds : KeepaliveSeconds);
    }

    internal bool ClientIsActiveForBiome(int biomeIndex)
        => _clientRevision != 0 && ClientSnapshot.Active && ClientSnapshot.BiomeIndex == biomeIndex;

    internal bool ClientIsSlotAvailable(int biomeIndex, int physicalLand)
    {
        int slot = MountIslandSplitPolicy.GetLandSlot(biomeIndex, physicalLand);
        return slot >= 0 && ClientIsActiveForBiome(biomeIndex)
            && ((ClientSnapshot.Flags & (FlagSlot0Available << slot)) != 0
                || (ClientSnapshot.HostOnExtensionLand && ClientSnapshot.CurrentLand == physicalLand));
    }

    internal bool HasValidClientSnapshot(int biomeIndex, int land)
        => ClientIsActiveForBiome(biomeIndex) && ClientSnapshot.HostOnExtensionLand
            && ClientSnapshot.CurrentLand == land && MountIslandSplitPolicy.IsExtensionLand(biomeIndex, land);

    internal ReadOnlySpan<ExtensionIslandChestState> ClientSceneChests(int biomeIndex, int land)
        => HasValidClientSnapshot(biomeIndex, land) ? ClientSnapshot.Chests.AsSpan() : ReadOnlySpan<ExtensionIslandChestState>.Empty;

    internal bool ConsumeMapDirty()
    {
        bool dirty = _clientMapDirty;
        _clientMapDirty = false;
        return dirty;
    }

    internal void MarkChestsReconciled() => _clientChestsDirty = false;

    internal void OnClientLandChanged()
    {
        _clientNonce = _clientRevision = 0;
        _nextHello = 0;
        _ackPending = false;
        ClientSnapshot = ExtensionIslandSnapshot.Empty;
        _clientMapDirty = _clientChestsDirty = true;
    }

    internal void OnBindingInvalidated(int playerId, int generation)
    {
        if (playerId == PlayerOne && generation == _generation) Reset();
    }

    internal void Reset()
    {
        _generation = 0;
        _hostNonce = 0;
        _hostSnapshot = default;
        _streamScopeAcked = false;
        _nextHostSend = 0;
        _clientLand = -1;
        OnClientLandChanged();
    }

    private void Bind(int generation, bool isHost)
    {
        if (generation == _generation && isHost == _isHost) return;
        Reset();
        (_generation, _isHost) = (generation, isHost);
    }
}

#if !EXTENSION_ISLAND_SYNC_ONLY && (BIE || ANDROID)
internal static class ExtensionIslandNetwork
{
    private const float ChestScanSeconds = 0.25f, SlotScanSeconds = 5f;
    private const byte SlotFlags = ExtensionIslandSync.FlagSlot0Available | ExtensionIslandSync.FlagSlot1Available
        | ExtensionIslandSync.FlagSlot2Available;
    private const string ChestPrefab = "Prefabs/Objects/GemChestFixedAmount";
    private const string ChestNamePrefix = "KEM.MountIslandGems.v1/";
    private static readonly ExtensionIslandSync Sync = new();
    private sealed record Mirror(short NetId, GameObject Root, CRPCHeader Header, NetworkPostbox Postbox);
    private static readonly List<Mirror> ClientMirrors = new(ExtensionIslandSync.MaxChests);
    private static bool _registered, _wasOnline, _sessionResetPending, _tickFaultLogged;
    private static bool _hadClientCaughtUp;
    private static int _hostGeneration, _hostLand = -1;
    private static float _nextHostScan, _nextSlotScan, _nextClientScan;
    private static ExtensionIslandSnapshot _hostSnapshot = ExtensionIslandSnapshot.Empty;

    internal static bool IsClientSlotAvailable(int biomeIndex, int physicalLand)
        => Sync.ClientIsSlotAvailable(biomeIndex, physicalLand);

    internal static void Tick()
    {
        try { TickCore(); }
        catch (Exception e)
        {
            if (_tickFaultLogged) return;
            _tickFaultLogged = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[ExtensionIsland] sync tick failed: " + e.Message);
        }
    }

    private static void TickCore()
    {
        if (!_registered)
        {
            CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelExtensionIsland, Sync.Receive,
                Sync.OnBindingInvalidated, RequestSessionReset);
            _registered = true;
        }
        if (_sessionResetPending) OnSessionReset();
        if (!NetworkBigBoss.IsOnline)
        {
            if (_wasOnline) OnSessionReset();
            return;
        }

        _wasOnline = true;
        float now;
        try { now = Time.unscaledTime; }
        catch { now = 0f; }
        CoopRpcTransport.TryGetBindingGeneration(ExtensionIslandSync.PlayerOne, out int generation);
        int land = Managers.Inst?.game?.currentLand ?? CampaignSaveData.current?.CurrentLand ?? -1;
        if (ExtensionIslandRuntime.HasWorldAuthSafe())
        {
            if (ClientMirrors.Count != 0) ClearClientGemChestMirrors();
            bool clientReady = generation > 0 && NetworkBigBoss.IsClientPresent && NetworkBigBoss.HasClientCaughtUp;
            bool sceneChanged = generation != _hostGeneration || land != _hostLand || (clientReady && !_hadClientCaughtUp);
            _hadClientCaughtUp = clientReady;
            if (clientReady && (sceneChanged || now >= _nextHostScan || now + ChestScanSeconds < _nextHostScan))
            {
                _hostSnapshot = CaptureHostSnapshot(now, land, sceneChanged);
                _hostGeneration = generation;
                _hostLand = land;
                _nextHostScan = now + ChestScanSeconds;
            }
            Sync.HostTick(now, true, generation, _hostSnapshot, Send);
        }
        else
        {
            _hadClientCaughtUp = false;
            if (!ExtensionIslandRuntime.IsOnlineClient()) return;
            Sync.ClientTick(now, true, generation, land, Send);
            if (Sync.ConsumeMapDirty()) ExtensionIslandMap.EnsureForActiveMap();
            if (Sync.ClientChestsNeedReconcile
                || (now >= _nextClientScan && (ClientMirrors.Count != 0 || Sync.ClientSnapshot.Chests.Length != 0)))
            {
                ReconcileClientGemChests();
                Sync.MarkChestsReconciled();
                _nextClientScan = now + ChestScanSeconds;
            }
        }
    }

    private static ExtensionIslandSnapshot CaptureHostSnapshot(float now, int land, bool sceneChanged)
    {
        if (!ExtensionIslandRuntime.TryHostScope(out var campaign)) return ExtensionIslandSnapshot.Empty;
        int biome = campaign.BiomeIndex;
        if (land is < -1 or > 31) land = -1;
        bool onExtension = ExtensionIslandRuntime.IsExtensionLand(biome, land);
        byte flags = ExtensionIslandSync.FlagActive;
        if (onExtension) flags |= ExtensionIslandSync.FlagHostOnExtensionLand;
        if (ModConfig.CrossWorldMountsEnabled?.Value == true) flags |= ExtensionIslandSync.FlagCrossWorldMountsEnabled;
        // Slot eligibility can inspect the entire campaign. Keep its cadence separate from chest updates.
        if (sceneChanged || biome != _hostSnapshot.BiomeIndex || now >= _nextSlotScan
            || (flags & ~SlotFlags) != (_hostSnapshot.Flags & ~SlotFlags))
        {
            int firstSlot = ExtensionIslandMapPlan.GetNativeUiCount(biome);
            for (int slot = 0; slot < ExtensionIslandMapPlan.SlotCount; slot++)
                if (ExtensionIslandMapPlan.TryGetSlotPhysical(biome, firstSlot + slot, out int physical)
                    && ExtensionIslandRuntime.IsAvailableForCurrentCampaign(physical))
                    flags |= (byte)(ExtensionIslandSync.FlagSlot0Available << slot);
            _nextSlotScan = now + SlotScanSeconds;
        }
        else flags |= (byte)(_hostSnapshot.Flags & SlotFlags);

        Span<ExtensionIslandChestState> chests = stackalloc ExtensionIslandChestState[ExtensionIslandSync.MaxChests];
        int count = onExtension ? MountIslandGemRewards.CopyActiveOnlineChests(biome, land, chests) : 0;
        return new ExtensionIslandSnapshot(flags, biome, land,
            count == 0 ? ExtensionIslandSnapshot.Empty.Chests : chests.Slice(0, count).ToArray());
    }

    private static bool Send(byte kind, ReadOnlySpan<byte> packet)
        => NetworkBigBoss.IsOnline && NetworkBigBoss.HasClientCaughtUp
            && (!NetworkBigBoss.HasWorldAuth || NetworkBigBoss.IsClientPresent)
            && CoopRpcTransport.Enqueue(ExtensionIslandSync.PlayerOne, CoopRpcTransport.ChannelExtensionIsland, kind, packet);

    private static void ReconcileClientGemChests()
    {
        var postbox = NetworkPostbox.Instance;
        var layer = Managers.Inst?.world?.gameLayer;
        if (!ExtensionIslandRuntime.TryClientExtensionScene(out int biome, out int land)
            || !Sync.HasValidClientSnapshot(biome, land) || postbox == null || layer == null)
        {
            ClearClientGemChestMirrors();
            return;
        }

        var chests = Sync.ClientSceneChests(biome, land);
        for (int i = ClientMirrors.Count - 1; i >= 0; i--)
        {
            Mirror mirror = ClientMirrors[i];
#if MONO
            bool samePostbox = ReferenceEquals(mirror.Postbox, postbox);
#else
            bool samePostbox = mirror.Postbox != null && mirror.Postbox.Pointer == postbox.Pointer;
#endif
            if (samePostbox && mirror.Root != null && ExtensionIslandSnapshot.ContainsChest(chests, mirror.NetId)) continue;
            ClientMirrors.RemoveAt(i);
            RetireMirror(mirror);
        }

        foreach (var entry in chests)
        {
            Mirror trackedMirror = ClientMirrors.Find(mirror => mirror.NetId == entry.NetId);
            if (trackedMirror != null)
            {
                SyncChestState(trackedMirror.Root, layer, entry, syncPosition: false);
                continue;
            }
            if (postbox.SemiStaticObjects != null
                && postbox.SemiStaticObjects.TryGetValue(entry.NetId, out CRPCHeader existingHeader)
                && existingHeader != null)
            {
                GameObject existingGo = existingHeader.referencedGO;
                if (existingGo != null && existingGo.transform.IsChildOf(layer)
                    && existingGo.name != null && existingGo.name.StartsWith(ChestNamePrefix, StringComparison.Ordinal))
                    SyncChestState(existingGo, layer, entry, syncPosition: true);
                continue;
            }
            if (!entry.CanSpawn || HasChestNear(layer, entry)) continue;
            SpawnMirror(postbox, layer, entry);
        }
    }

    private static void SyncChestState(GameObject root, Transform layer, ExtensionIslandChestState entry, bool syncPosition)
    {
        if (root == null) return;
        Chest chest = root.GetComponent<Chest>();
        if (chest == null) return;
        chest.currencyType = CurrencyType.Gems;
        chest.isFixedAmount = true;
        chest.currencyAmount = entry.Triggered ? 0 : entry.Amount;
        if (!syncPosition) return;
        Transform parent = root.transform.parent ?? layer;
        var pos = new Vector3(entry.X, entry.Y, root.transform.position.z);
        float localY = parent.InverseTransformPoint(pos).y;
        FixedTransform fixedTransform = root.GetComponent<FixedTransform>();
        if (Math.Abs(root.transform.position.x - entry.X) > 0.02f
            || Math.Abs(root.transform.position.y - entry.Y) > 0.02f)
        {
            root.transform.position = pos;
            fixedTransform?.SetFixY(localY);
        }
        else if (fixedTransform != null && (!fixedTransform.fixY || Math.Abs(fixedTransform.y - localY) > 0.02f))
        {
            fixedTransform.SetFixY(localY);
        }
    }

    private static bool HasChestNear(Transform layer, ExtensionIslandChestState entry)
    {
        var position = new Vector2(entry.X, entry.Y);
        foreach (Chest chest in layer.GetComponentsInChildren<Chest>(true))
        {
            if (chest == null) continue;
            Vector3 other = chest.transform.position;
            if ((new Vector2(other.x, other.y) - position).sqrMagnitude <= 0.25f) return true;
        }
        return false;
    }

    private static void SpawnMirror(NetworkPostbox postbox, Transform layer, ExtensionIslandChestState entry)
    {
        GameObject prefab = Resources.Load<GameObject>(ChestPrefab);
        if (prefab == null) return;
        var pos = new Vector3(entry.X, entry.Y, 0f);
        GameObject root = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity, layer);
        CRPCHeader header = null;
        bool tracked = false;
        try
        {
            var persistent = root.GetComponent<Persistent>();
            var chest = root.GetComponent<Chest>();
            if (persistent == null || chest == null) return;
            // Persistent.OnEnable registers again. Keep the mirror detached from the save registry.
            persistent.enabled = false;
            persistent.DontPersistInstance(false);
            root.SetActive(true);
            root.GetComponent<FixedTransform>()?.SetFixY(layer.InverseTransformPoint(pos).y);
            chest.currencyAmount = entry.Amount;
            chest.currencyType = CurrencyType.Gems;
            chest.isFixedAmount = true;
            chest.HandleAuthorityChange(false);
            header = postbox.RegisterObject(root, entry.NetId, CRPCType.SemiStatic);
            if (header == null) return;
            ClientMirrors.Add(new Mirror(entry.NetId, root, header, postbox));
            tracked = true;
        }
        finally
        {
            if (!tracked) RetireMirror(new Mirror(entry.NetId, root, header, postbox));
        }
    }

    private static void RetireMirror(Mirror mirror)
    {
        try
        {
            if (mirror.Header != null && mirror.Postbox != null
                && mirror.Postbox.SemiStaticObjects != null
                && mirror.Postbox.SemiStaticObjects.TryGetValue(mirror.NetId, out var indexed)
                && indexed != null && indexed.Pointer == mirror.Header.Pointer)
                mirror.Postbox.DeregisterObject(mirror.Header);
        }
        catch { }
        try
        {
            if (mirror.Root != null)
            {
                mirror.Root.SetActive(false);
                UnityEngine.Object.Destroy(mirror.Root);
            }
        }
        catch { }
    }

    private static void ClearClientGemChestMirrors()
    {
        foreach (var mirror in ClientMirrors) RetireMirror(mirror);
        ClientMirrors.Clear();
    }

    internal static void OnLandChanged()
    {
        ClearClientGemChestMirrors();
        Sync.OnClientLandChanged();
        _nextHostScan = _nextSlotScan = 0f;
    }

    private static void RequestSessionReset()
    {
        Sync.Reset();
        if (_wasOnline) _sessionResetPending = true;
    }

    private static void OnSessionReset()
    {
        _wasOnline = _sessionResetPending = _tickFaultLogged = false;
        _hadClientCaughtUp = false;
        ClearClientGemChestMirrors();
        Sync.Reset();
        _hostSnapshot = ExtensionIslandSnapshot.Empty;
        _hostGeneration = 0;
        _hostLand = -1;
        _nextHostScan = _nextSlotScan = _nextClientScan = 0f;
        ExtensionIslandMap.EnsureForActiveMap();
    }
}
#endif
