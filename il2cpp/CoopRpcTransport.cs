using System;
using System.Buffers.Binary;
#if BIE || ANDROID
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class CoopRpcTransport
{
    internal const uint Magic = 0x314D454B;
    internal const byte ProtocolVersion = 1;
    internal const byte ChannelConfigSync = 1;
    internal const byte ChannelArtefactOrbit = 2;
    internal const byte ChannelCrossWorldArtefacts = 3;
    internal const byte ChannelHeroArcher = 4;
    internal const byte ChannelMusketeer = 5;
    internal const byte ChannelHeavyShield = 6;
    internal const byte ChannelCrossWorldMounts = 7;
    internal const byte ChannelEnemyEvents = 8;
    internal const byte ChannelWallEngineer = 9;
    internal const byte ChannelCoinCourier = 10;
    internal const byte ChannelZhuge = 11;
    internal const byte ChannelFarmPasture = 12;
    internal const byte ChannelExtensionIsland = 13;
    internal const byte ChannelEgyptKnightSquires = 14;
    internal const byte ChannelGiantification = 15;
    internal const byte ChannelGreedHurler = 16;
    internal const byte ChannelCitizenSettlement = 17;
    internal const byte ChannelTradingPostCaravan = 18;
    internal const byte ChannelForeignMercenaries = 19;
    internal const byte ChannelMetroOutpost = 20;

    internal const int HeaderBytes = 9;
    internal const int MaxPayloadBytes = 192;
    internal const int MaxFrameBytes = HeaderBytes + MaxPayloadBytes;

    internal static int WriteFrame(Span<byte> frame, byte channel, byte kind, ReadOnlySpan<byte> payload)
    {
        int length = HeaderBytes + payload.Length;
        if (payload.Length > MaxPayloadBytes || frame.Length < length) return 0;
        BinaryPrimitives.WriteUInt32LittleEndian(frame, Magic);
        frame[4] = ProtocolVersion;
        frame[5] = channel;
        frame[6] = kind;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.Slice(7), (ushort)payload.Length);
        payload.CopyTo(frame.Slice(HeaderBytes));
        return length;
    }

    // The return value is the only length a caller may consume from the native cursor.
    internal static int PeekFrame(ReadOnlySpan<byte> bytes, Predicate<byte> isRegistered, out byte channel, out byte kind)
    {
        channel = kind = 0;
        if (bytes.Length < HeaderBytes || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != Magic
            || bytes[4] != ProtocolVersion)
            return 0;

        int length = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(7));
        if (length > MaxPayloadBytes || bytes.Length < HeaderBytes + length || !isRegistered(bytes[5]))
            return 0;
        channel = bytes[5];
        kind = bytes[6];
        return HeaderBytes + length;
    }

#if BIE || ANDROID
    internal delegate void ChannelPacketHandler(int playerId, int generation, byte kind, ReadOnlySpan<byte> payload);

    private const int MaxQueuedPackets = 128;
    internal const int MaxSendsPerTick = 8;

    private sealed class Binding
    {
        internal CRPCHeader Header;
        internal GameObject Owner;
        internal int OwnerId, PlayerId, Generation, Slot;
        internal Action Managed;
        internal NetworkPostbox.DynAction Native;
        internal bool Retired;
    }

    private static readonly Dictionary<IntPtr, Binding> BindingsByHeader = new();
    private static readonly Dictionary<int, Binding> BindingsByOwner = new();
    private static readonly Dictionary<byte, (ChannelPacketHandler Packet, Action<int, int> Invalidated, Action Reset)> Channels = new();
    private static readonly Predicate<byte> IsRegistered = Channels.ContainsKey;
    private static readonly Queue<(Binding Binding, byte[] Frame)> Pending = new();
    private static readonly HashSet<string> Logged = new();
    private static int _generation, _receiveDepth;
    private static bool _wasOnline;

    internal static void RegisterChannel(byte channelId, ChannelPacketHandler handler,
        Action<int, int> onBindingInvalidated = null, Action onSessionReset = null)
        => Channels.Add(channelId, (handler ?? throw new ArgumentNullException(nameof(handler)), onBindingInvalidated, onSessionReset));

    internal static bool TryGetBindingGeneration(int playerId, out int generation)
    {
        Binding binding = FindBinding(playerId);
        generation = binding?.Generation ?? 0;
        return binding != null;
    }

    internal static bool Enqueue(int targetPlayerId, byte channelId, byte kind, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MaxPayloadBytes || !IsRegistered(channelId) || targetPlayerId is < 0 or > 1)
            return false;
        Binding binding = FindBinding(targetPlayerId);
        if (binding == null) return false;
        var frame = new byte[HeaderBytes + payload.Length];
        WriteFrame(frame, channelId, kind, payload);
        if (Pending.Count == MaxQueuedPackets)
        {
            Pending.Dequeue();
            LogOnce("send queue full, dropped oldest frame");
        }
        Pending.Enqueue((binding, frame));
        return true;
    }

    internal static void Tick()
    {
        if (_receiveDepth != 0) return;
        try
        {
            bool online = NetworkBigBoss.IsOnline;
            if (!online)
            {
                if (_wasOnline || Pending.Count != 0) ResetSession();
                return;
            }
            _wasOnline = true;
            if (Pending.Count == 0 || !OnlineGateOpen()) return;

            for (int i = 0; i < MaxSendsPerTick && Pending.Count != 0 && OnlineGateOpen(); i++)
            {
                var packet = Pending.Dequeue();
                Binding binding = packet.Binding;
                if (!ReferenceEquals(FindBinding(binding.PlayerId), binding)) continue;
                ByteBuffer.PrepWriteBuffer();
                foreach (byte value in packet.Frame) ByteBuffer.Write(value);
                binding.Header.CallMethodRemotely(binding.Slot);
            }
        }
        catch (Exception e) { LogOnce("send", e); }
    }

    private static bool OnlineGateOpen()
        => NetworkBigBoss.IsOnline && NetworkBigBoss.HasClientCaughtUp
            && (!NetworkBigBoss.HasWorldAuth || NetworkBigBoss.IsClientPresent);

    private static Binding FindBinding(int playerId)
    {
        var managers = Managers.Inst;
        var kingdom = managers != null ? managers.kingdom : null;
        if (kingdom == null || playerId is < 0 or > 1) return null;
        Player player = playerId == 0 ? kingdom.playerOne : kingdom.playerTwo;
        if (player == null || player.playerId != playerId
            || !BindingsByOwner.TryGetValue(player.gameObject.GetInstanceID(), out var binding)
            || binding.PlayerId != playerId || !VerifyBindingSlot(binding))
            return null;
        var parent = player.parentHeaderRef;
        return parent != null && parent.Pointer == binding.Header.Pointer ? binding : null;
    }

    private static bool VerifyBindingSlot(Binding binding)
    {
        if (binding.Retired || binding.Header == null) return false;
        var methods = binding.Header.RemoteMethodList;
        if (methods == null || binding.Slot >= methods.Count) return false;
        var entry = methods[binding.Slot];
#if MONO
        return ReferenceEquals(entry, binding.Native);
#else
        return entry != null && entry.Pointer == binding.Native.Pointer;
#endif
    }

    private static void Bind(CRPCHeader header, GameObject owner)
    {
        if (header == null || owner == null || BindingsByHeader.ContainsKey(header.Pointer)) return;
        Player player = owner.GetComponent<Player>();
        if (player == null || player.playerId is < 0 or > 1) return;
        var methods = header.RemoteMethodList;
        if (methods == null || methods.Count >= 256) return;

        var binding = new Binding
        {
            Header = header,
            Owner = owner,
            OwnerId = owner.GetInstanceID(),
            PlayerId = player.playerId,
            Generation = ++_generation,
            Slot = methods.Count,
        };
        binding.Managed = () => Receive(binding);
        binding.Native = DelegateSupport.ConvertDelegate<NetworkPostbox.DynAction>(binding.Managed);
        if (binding.Native == null) return;

        // Keep both delegates rooted even if the native Add succeeds and then throws.
        BindingsByHeader.Add(header.Pointer, binding);
        methods.Add(binding.Native);
        if (!VerifyBindingSlot(binding))
        {
            binding.Retired = true;
            return;
        }
        BindingsByOwner.TryGetValue(binding.OwnerId, out var previous);
        BindingsByOwner[binding.OwnerId] = binding;
        if (previous != null) Invalidate(previous);
    }

    private static void Receive(Binding binding)
    {
        _receiveDepth++;
        try
        {
            if (!OnlineGateOpen() || !ReferenceEquals(FindBinding(binding.PlayerId), binding)) return;
            int available = ByteBuffer.PollDataAvailableLength();
            int index = ByteBuffer.PollIndex();
            if (available < HeaderBytes || index < 0) return;
            int peekLength = Math.Min(available, MaxFrameBytes);
            Span<byte> scratch = stackalloc byte[MaxFrameBytes];
            for (int i = 0; i < peekLength; i++) scratch[i] = ByteBuffer.bufferAccess(index + i);

            int length = PeekFrame(scratch.Slice(0, peekLength), IsRegistered, out byte channel, out byte kind);
            if (length == 0) return;
            for (int i = 0; i < length; i++) ByteBuffer.ReadByte();
            Channels[channel].Packet(binding.PlayerId, binding.Generation, kind, scratch.Slice(HeaderBytes, length - HeaderBytes));
        }
        catch (Exception e) { LogOnce("receive", e); }
        finally { _receiveDepth--; }
    }

    private static void Retire(Binding binding)
    {
        binding.Header = null;
        binding.Owner = null;
        binding.Managed = null;
        binding.Native = null;
        Invalidate(binding);
    }

    private static void Invalidate(Binding binding)
    {
        if (binding.Retired) return;
        binding.Retired = true;
        if (BindingsByOwner.TryGetValue(binding.OwnerId, out var current) && ReferenceEquals(current, binding))
            BindingsByOwner.Remove(binding.OwnerId);
        foreach (var channel in Channels.Values)
        {
            try { channel.Invalidated?.Invoke(binding.PlayerId, binding.Generation); }
            catch (Exception e) { LogOnce("binding invalidation", e); }
        }
    }

    internal static void ResetSession()
    {
        Pending.Clear();
        _wasOnline = false;
        // Keep delegates rooted until native Flush or RefreshStorage confirms detachment.
        foreach (var channel in Channels.Values)
        {
            try { channel.Reset?.Invoke(); }
            catch (Exception e) { LogOnce("session reset", e); }
        }
    }

    private static void LogOnce(string reason, Exception error = null)
    {
        if (Logged.Add(reason))
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[CoopRpc] " + reason + (error == null ? "" : ": " + error.Message));
    }

    [HarmonyPatch(typeof(CRPCHeader), nameof(CRPCHeader.RegisterComponents))]
    private static class RegisterComponentsPatch
    {
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix(CRPCHeader __instance, GameObject __0, bool __result)
        {
            if (!__result) return;
            try { Bind(__instance, __0); }
            catch (Exception e) { LogOnce("register", e); }
        }
    }

    [HarmonyPatch(typeof(CRPCHeader), nameof(CRPCHeader.Flush))]
    private static class HeaderFlushPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CRPCHeader __instance)
        {
            if (__instance == null) return;
            if (BindingsByHeader.TryGetValue(__instance.Pointer, out var binding))
            {
                BindingsByHeader.Remove(__instance.Pointer);
                Retire(binding);
            }
        }
    }

    [HarmonyPatch(typeof(NetworkPostbox), nameof(NetworkPostbox.RefreshStorage))]
    private static class RefreshStoragePatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            if (BindingsByHeader.Count == 0) return;
            try
            {
                var postbox = NetworkPostbox.Instance;
                if (postbox == null) return;
                foreach (var pair in new List<KeyValuePair<IntPtr, Binding>>(BindingsByHeader))
                {
                    Binding binding = pair.Value;
                    var owner = binding.Owner;
                    var current = owner != null ? postbox.GetHeaderFromObject(owner, true) : null;
                    if (current != null && current.Pointer == pair.Key) continue;
                    BindingsByHeader.Remove(pair.Key);
                    Retire(binding);
                }
            }
            catch (Exception e) { LogOnce("refresh storage", e); }
        }
    }

    [HarmonyPatch(typeof(NetworkBigBoss), "Server_OnClientDisconnected")]
    private static class ServerDisconnectPatch
    {
        [HarmonyPostfix]
        private static void Postfix() => ResetSession();
    }

    [HarmonyPatch(typeof(NetworkBigBoss), "Client_OnDisconnected")]
    private static class ClientDisconnectPatch
    {
        [HarmonyPostfix]
        private static void Postfix() => ResetSession();
    }
#endif
}
