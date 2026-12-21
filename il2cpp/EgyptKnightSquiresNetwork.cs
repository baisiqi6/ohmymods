#if (!ANDROID && BIE) || (ANDROID && (KTC_GAME_248 || KTC_GAME_250))
using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class EgyptKnightSquiresNetwork
{
    private const int PlayerOne = 0;
    private const float SnapshotInterval = 0.4f;
    private const float SnapshotTimeout = 3f;
    private const int PartsPerTick = 4;

    private static readonly EgyptKnightSquiresSync.Reassembler ReceiveBuffer = new();
    private static readonly List<EgyptKnightSquiresSync.Entry> HostEntries = new();
    private static readonly Dictionary<uint, Knight> ClientKnights = new();
    private static readonly Dictionary<uint, Mirror> Mirrors = new();
    private static readonly HashSet<uint> Matched = new();
    private static readonly List<uint> Removed = new();
    private static EgyptKnightSquiresSync.Entry[] _incoming, _snapshot;
    private static byte[][] _outgoing;
    private static int _outgoingPart, _generation;
    private static uint _sequence;
    private static float _nextSend, _nextApply, _receivedAt;
    private static bool _registered;
    private static IntPtr _layer;

    private sealed record Mirror(Knight Knight, PatchRoles_EgyptKnightSquires.Visual Visual);

    internal static void EnsureRegistered()
    {
        if (_registered) return;
        CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelEgyptKnightSquires, Receive, Invalidate, Reset);
        _registered = true;
    }

    internal static void Tick()
    {
        var layer = Managers.Inst?.world?.gameLayer;
        bool online = NetworkBigBoss.IsOnline && layer != null
            && CoopRpcTransport.TryGetBindingGeneration(PlayerOne, out _generation);
        if (!online)
        {
            if (_layer != IntPtr.Zero) Reset();
            return;
        }

        if (_layer != layer.Pointer)
        {
            Reset();
            _layer = layer.Pointer;
            CoopRpcTransport.TryGetBindingGeneration(PlayerOne, out _generation);
        }

        float now = Time.unscaledTime;
        if (NetworkBigBoss.HasWorldAuth)
        {
            if (Mirrors.Count != 0) ClearMirrors();
            if (NetworkBigBoss.IsClientPresent && NetworkBigBoss.HasClientCaughtUp) SendSnapshot(now);
            return;
        }

        if (_incoming != null)
        {
            _snapshot = _incoming;
            _incoming = null;
            _receivedAt = now;
            _nextApply = now;
        }
        if (!ModConfig.Enabled.Value || _snapshot == null || now - _receivedAt > SnapshotTimeout)
        {
            ClearMirrors();
            return;
        }
        if (now < _nextApply) return;
        _nextApply = now + 0.2f;
        ApplySnapshot(layer);
    }

    private static void SendSnapshot(float now)
    {
        if (_outgoing == null)
        {
            if (now < _nextSend) return;
            HostEntries.Clear();
            PatchRoles_EgyptKnightSquires.CopySnapshot(HostEntries);
            if (++_sequence == 0) ++_sequence;
            _outgoing = EgyptKnightSquiresSync.Encode(_sequence, HostEntries);
            _outgoingPart = 0;
            _nextSend = now + SnapshotInterval;
        }

        for (int i = 0; i < PartsPerTick && _outgoingPart < _outgoing.Length; i++)
        {
            if (!CoopRpcTransport.Enqueue(PlayerOne, CoopRpcTransport.ChannelEgyptKnightSquires,
                    EgyptKnightSquiresSync.SnapshotKind, _outgoing[_outgoingPart])) return;
            _outgoingPart++;
        }
        if (_outgoingPart == _outgoing.Length) _outgoing = null;
    }

    private static void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> payload)
    {
        if (playerId != PlayerOne || generation != _generation || _layer == IntPtr.Zero
            || !NetworkBigBoss.IsOnline || NetworkBigBoss.HasWorldAuth || kind != EgyptKnightSquiresSync.SnapshotKind) return;

        if (ReceiveBuffer.Receive(payload, out var snapshot)) _incoming = snapshot;
    }

    private static void ApplySnapshot(Transform layer)
    {
        if (_snapshot.Length == 0)
        {
            ClearMirrors();
            return;
        }
        var postbox = NetworkPostbox.Instance;
        if (postbox == null) return;

        PatchRoles_EgyptKnightSquires.PrepareVisuals();
        ClientKnights.Clear();
        Matched.Clear();
        foreach (var entry in _snapshot)
        {
            var master = FindClientKnight(postbox, layer, entry.MasterNetId);
            var knight = FindClientKnight(postbox, layer, entry.EscortNetId);
            if (master == null || !master.CompareTag("Knight")
                || knight == null || !knight.CompareTag("Squire")) continue;

            if (Mirrors.TryGetValue(entry.EscortNetId, out var mirror) && mirror.Knight != knight)
            {
                mirror.Visual.Restore();
                mirror = null;
            }
            if (mirror == null)
            {
                mirror = new Mirror(knight, new PatchRoles_EgyptKnightSquires.Visual(knight));
                Mirrors[entry.EscortNetId] = mirror;
            }
            mirror.Visual.Apply(master, entry.Has(EgyptKnightSquiresSync.Female));
            mirror.Visual.Animate(entry.Has(EgyptKnightSquiresSync.Blocking), entry.Has(EgyptKnightSquiresSync.Retreating));
            Matched.Add(entry.EscortNetId);
        }
        Removed.Clear();
        foreach (var mirror in Mirrors)
            if (!Matched.Contains(mirror.Key)) Removed.Add(mirror.Key);
        foreach (uint id in Removed)
        {
            Mirrors[id].Visual.Restore();
            Mirrors.Remove(id);
        }
        ClientKnights.Clear();
    }

    private static Knight FindClientKnight(NetworkPostbox postbox, Transform layer, uint id)
    {
        if (ClientKnights.TryGetValue(id, out var cached)) return cached;
        if (id > (uint)short.MaxValue) return null;
        var go = postbox.GetObjectFromID((short)id, CRPCType.Dynamic);
        var knight = go != null && go.activeInHierarchy && go.transform.IsChildOf(layer)
            ? go.GetComponent<Knight>()
            : null;
        ClientKnights[id] = knight;
        return knight;
    }

    internal static bool TryGetNetId(Knight knight, out uint id)
    {
        id = 0;
        var header = knight.parentHeaderRef;
        if (header == null || header.HeaderType != CRPCType.Dynamic || header.netID < 0
            || header.netID > short.MaxValue || header.referencedGO != knight.gameObject) return false;
        id = (uint)header.netID;
        return true;
    }

    internal static void Forget(Knight knight)
    {
        if (Mirrors.Count == 0) return;
        Removed.Clear();
        foreach (var pair in Mirrors)
            if (pair.Value.Knight == knight) Removed.Add(pair.Key);
        foreach (uint id in Removed)
        {
            Mirrors[id].Visual.Restore();
            Mirrors.Remove(id);
        }
    }

    private static void ClearMirrors()
    {
        foreach (var mirror in Mirrors.Values) mirror.Visual.Restore();
        Mirrors.Clear();
        ClientKnights.Clear();
    }

    private static void Invalidate(int playerId, int generation)
    {
        if (playerId == PlayerOne) Reset();
    }

    internal static void Reset()
    {
        ReceiveBuffer.Reset();
        _incoming = _snapshot = null;
        _outgoing = null;
        _generation = 0;
        _layer = IntPtr.Zero;
        _nextSend = _nextApply = 0f;
        ClearMirrors();
    }
}
#elif ANDROID
namespace KingdomEnhancedMod;

internal static class EgyptKnightSquiresNetwork
{
    internal static void EnsureRegistered() { }
    internal static void Tick() { }
}
#endif
