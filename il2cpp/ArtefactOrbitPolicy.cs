using System;
using System.Collections.Generic;
using static System.Buffers.Binary.BinaryPrimitives;

namespace KingdomEnhancedMod;

internal readonly struct ArtefactMonumentSkinSpec
{
    internal readonly string ResourceName;
    internal readonly (float X, float Y)[] OrbAnchors;
    internal readonly float UnlockLocalX, SwitchLocalX;

    internal ArtefactMonumentSkinSpec(string resourceName, (float X, float Y)[] orbAnchors,
        float unlockLocalX, float switchLocalX)
        => (ResourceName, OrbAnchors, UnlockLocalX, SwitchLocalX) = (resourceName, orbAnchors, unlockLocalX, switchLocalX);
}

internal static class ArtefactOrbitArtContract
{
    internal const string OrbsResourceName = "KingdomEnhancedMod.ArtefactOrbitOrbs.png";
    internal const int MonumentWidth = 184, MonumentHeight = 112, OrbSize = 16, OrbFrames = 4;
    internal const float PixelsPerUnit = 32f, OrbitShrineHalfWidth = 2.85f;
    internal static readonly (float X, float Y) MonumentPivot = (0.5f, 0f), OrbPivot = (0.5f, 0.5f);

    internal static readonly ArtefactMonumentSkinSpec NorseSkin = new(
        "KingdomEnhancedMod.ArtefactOrbitMonumentNorse.png",
        new[] { (-55f / 32f, 64f / 32f), (-42f / 32f, 85f / 32f), (-19f / 32f, 95f / 32f), (2f / 32f, 85f / 32f), (15f / 32f, 65f / 32f) },
        -0.59375f, 1.40625f);

    internal static readonly ArtefactMonumentSkinSpec GreeceSkin = new(
        "KingdomEnhancedMod.ArtefactOrbitMonumentGreece.png",
        new[] { (-54f / 32f, 75f / 32f), (-42f / 32f, 90f / 32f), (-23f / 32f, 95f / 32f), (-4f / 32f, 90f / 32f), (8f / 32f, 75f / 32f) },
        -0.71875f, 1.25000f);

    internal static readonly ArtefactMonumentSkinSpec EgyptSkin = new(
        "KingdomEnhancedMod.ArtefactOrbitMonumentEgypt.png",
        new[] { (-54f / 32f, 89f / 32f), (-38f / 32f, 89f / 32f), (-22f / 32f, 89f / 32f), (-7f / 32f, 89f / 32f), (9f / 32f, 89f / 32f) },
        -0.68750f, 1.65625f);

    internal static ArtefactMonumentSkinSpec ForBiome(int biome) => biome switch
    {
        CrossWorldArtefactsPolicy.GreeceBiomeIndex => GreeceSkin,
        CrossWorldArtefactsPolicy.EgyptBiomeIndex => EgyptSkin,
        _ => NorseSkin
    };
}

internal static class ArtefactOrbitPolicy
{
    internal const int MaxExtensionSlots = 5, SwitchSlotPrice = 1;
    internal const float RotateAnimationDuration = 0.30f, ReadyFlashDuration = 0.28f;
    internal const float OrbitShrineHalfWidth = ArtefactOrbitArtContract.OrbitShrineHalfWidth;

    internal static int UnlockPrice(int unlockedSlots) => unlockedSlots switch
    {
        0 => 12,
        1 => 24,
        2 => 36,
        3 => 48,
        4 => 60,
        _ => 0
    };
    internal static float ClampNonNeg(float value) => float.IsFinite(value) && value > 0f ? value : 0f;
    internal static bool IsItem(int item) => item is >= 1 and <= CrossWorldArtefactsPolicy.MaximumItemType;
    internal static int RequiredForeignShrines(bool egyptAvailable) => egyptAvailable ? 2 : 1;

    internal static float ComputeIconScale(float visibleWidth, float visibleHeight)
    {
        float maxDim = MathF.Max(visibleWidth, visibleHeight);
        if (!(maxDim > 0.001f) || !float.IsFinite(maxDim)) return 1f;
        return Math.Clamp(0.78f / maxDim, 0.58f, 1.28f);
    }

    internal static (float R, float G, float B) ResolveRealmAccent(int itemType) => itemType switch
    {
        1 or 3 or 4 => (0.42f, 0.84f, 1.00f),
        2 => (0.46f, 0.96f, 0.88f),
        5 => (1.00f, 0.56f, 0.22f),
        6 or 7 or 8 => (1.00f, 0.84f, 0.38f),
        9 or 12 => (1.00f, 0.80f, 0.26f),
        10 or 11 => (0.34f, 0.92f, 0.82f),
        _ => (1f, 1f, 1f)
    };

    internal static bool CanShowMonument(bool enabled, bool authority, bool challenge, int biome,
        bool egyptAvailable, bool nativeShrineInTown, bool foreignShrinesInTown)
        => enabled && authority && !challenge && CrossWorldArtefactsPolicy.FirstItem(biome, egyptAvailable) != 0
            && nativeShrineInTown && foreignShrinesInTown;

    internal static (float X, float Y, float Z) ComputeOrbitOffset(int index, int count, float time, float facing)
    {
        float dir = facing < 0f ? 1f : -1f;
        float bob = MathF.Sin(time * 2.7f + index * 0.9f) * 0.08f;
        float backX, y;
        if (count <= 3)
        {
            float step = index - (count - 1) * 0.5f;
            backX = 0.86f + index * 0.54f;
            y = 2.25f + step * 0.28f - step * step * 0.11f;
        }
        else
        {
            int lowerCount = count == 4 ? 2 : 3;
            if (index < lowerCount)
            {
                backX = 0.84f + index * (count == 4 ? 0.60f : 0.58f);
                y = index == 1 ? 2.22f : 2.04f;
            }
            else
            {
                int upperIndex = index - lowerCount;
                backX = (count == 4 ? 1.12f : 1.13f) + upperIndex * 0.58f;
                y = count == 5 && upperIndex == 1 ? 2.84f : 2.74f;
            }
        }
        return (dir * backX, y + bob, -0.035f - index * 0.015f);
    }
}

internal sealed class ArtefactOrbitEntry
{
    internal readonly int ItemType;
    internal float RemainingCooldown, FlashRemaining;

    internal ArtefactOrbitEntry(int itemType, float remainingCooldown, float flashRemaining = 0f)
        => (ItemType, RemainingCooldown, FlashRemaining) = (itemType,
            ArtefactOrbitPolicy.ClampNonNeg(remainingCooldown), flashRemaining);
}

internal readonly struct ShrinePurchaseOutcome
{
    internal readonly int NewHandItem, OutgoingIndex;
    internal readonly float NewHandCd;
    internal readonly bool FromOrbit;
    internal ShrinePurchaseOutcome(int item, float cd, int outgoingIndex = -1, bool fromOrbit = false)
        => (NewHandItem, NewHandCd, OutgoingIndex, FromOrbit) = (item, cd, outgoingIndex, fromOrbit);
}

internal sealed class ArtefactOrbitPlayerState
{
    internal int UnlockedSlots { get; private set; }
    internal int EnabledSlots { get; private set; }
    internal readonly List<ArtefactOrbitEntry> Orbit = new();
    internal int HandItem;
    internal float HandRemainingCd;

    internal ArtefactOrbitPlayerState(int unlocked = 0, int enabled = 0)
    {
        UnlockedSlots = Math.Clamp(unlocked, 0, ArtefactOrbitPolicy.MaxExtensionSlots);
        EnabledSlots = Math.Clamp(enabled, 0, UnlockedSlots);
    }

    internal bool UnlockNextSlot()
    {
        if (UnlockedSlots >= ArtefactOrbitPolicy.MaxExtensionSlots) return false;
        EnabledSlots = ++UnlockedSlots;
        return true;
    }

    internal bool CycleEnabledSlots(out int dissipated)
    {
        dissipated = 0;
        if (UnlockedSlots == 0) return false;
        EnabledSlots = (EnabledSlots + 1) % (UnlockedSlots + 1);
        dissipated = Math.Max(0, Orbit.Count - EnabledSlots);
        if (dissipated > 0) Orbit.RemoveRange(EnabledSlots, dissipated);
        return true;
    }

    internal int IndexOf(int item)
    {
        for (int i = 0; i < Orbit.Count; i++)
            if (Orbit[i].ItemType == item) return i;
        return -1;
    }

    internal bool TryRotate(int currentHandItem, float currentHandCd, out int nextHandItem,
        out float nextHandCd, out int outgoingTailIndex)
    {
        nextHandItem = currentHandItem;
        nextHandCd = ArtefactOrbitPolicy.ClampNonNeg(currentHandCd);
        outgoingTailIndex = -1;
        if (EnabledSlots == 0 || Orbit.Count == 0) return false;
        var front = Orbit[0];
        Orbit.RemoveAt(0);
        nextHandItem = front.ItemType;
        nextHandCd = front.RemainingCooldown;
        if (currentHandItem > 0 && IndexOf(currentHandItem) < 0)
        {
            Orbit.Add(new ArtefactOrbitEntry(currentHandItem, currentHandCd));
            outgoingTailIndex = Orbit.Count - 1;
        }
        return true;
    }

    internal void ApplyShrinePurchase(int oldHandItem, float oldHandCd, int boughtItem, out ShrinePurchaseOutcome outcome)
    {
        if (boughtItem <= 0)
        {
            outcome = new ShrinePurchaseOutcome(0, 0f);
            return;
        }
        if (boughtItem == oldHandItem)
        {
            outcome = new ShrinePurchaseOutcome(boughtItem, ArtefactOrbitPolicy.ClampNonNeg(oldHandCd));
            return;
        }

        int index = IndexOf(boughtItem);
        if (index >= 0)
        {
            outcome = new ShrinePurchaseOutcome(boughtItem, Orbit[index].RemainingCooldown, index, true);
            if (oldHandItem > 0) Orbit[index] = new ArtefactOrbitEntry(oldHandItem, oldHandCd);
            else Orbit.RemoveAt(index);
            return;
        }

        if (oldHandItem > 0 && Orbit.Count < EnabledSlots)
        {
            outcome = new ShrinePurchaseOutcome(boughtItem, 0f, Orbit.Count);
            Orbit.Add(new ArtefactOrbitEntry(oldHandItem, oldHandCd));
        }
        else outcome = new ShrinePurchaseOutcome(boughtItem, 0f);
    }

    internal int TickCooldowns(float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0f) return 0;
        int ready = 0;
        for (int i = 0; i < Orbit.Count; i++)
        {
            var entry = Orbit[i];
            entry.FlashRemaining = Math.Max(0f, entry.FlashRemaining - dt);
            if (entry.RemainingCooldown <= 0f) continue;
            entry.RemainingCooldown = Math.Max(0f, entry.RemainingCooldown - dt);
            if (entry.RemainingCooldown > 0f) continue;
            entry.FlashRemaining = ArtefactOrbitPolicy.ReadyFlashDuration;
            ready |= 1 << i;
        }
        return ready;
    }
}

internal sealed class OrbitPlayerSyncSnapshot
{
    internal readonly int UnlockedSlots, EnabledSlots, HandItem;
    internal readonly float HandCd;
    internal readonly (int ItemType, float RemainingCd)[] Orbit;

    internal static readonly OrbitPlayerSyncSnapshot Empty = new(0, 0, 0, 0f,
        Array.Empty<(int, float)>());

    internal OrbitPlayerSyncSnapshot(int unlocked, int enabled, int handItem, float handCd,
        (int ItemType, float RemainingCd)[] orbit)
        => (UnlockedSlots, EnabledSlots, HandItem, HandCd, Orbit) = (unlocked, enabled, handItem, handCd, orbit);

    internal bool SameStructureAndCooldowns(OrbitPlayerSyncSnapshot other, float epsilon)
    {
        if (UnlockedSlots != other.UnlockedSlots || EnabledSlots != other.EnabledSlots
            || HandItem != other.HandItem || Math.Abs(HandCd - other.HandCd) > epsilon
            || Orbit.Length != other.Orbit.Length) return false;
        for (int i = 0; i < Orbit.Length; i++)
            if (Orbit[i].ItemType != other.Orbit[i].ItemType
                || Math.Abs(Orbit[i].RemainingCd - other.Orbit[i].RemainingCd) > epsilon) return false;
        return true;
    }
}

internal sealed class OrbitSyncState
{
    internal readonly uint Revision;
    internal readonly int Land, Biome;
    internal readonly bool Enabled, MonumentPresent;
    internal readonly int MonumentBiome;
    internal readonly float MonX, MonY, MonZ;
    internal readonly OrbitPlayerSyncSnapshot[] Players;

    internal OrbitSyncState(uint revision, int land, int biome, bool enabled, bool monumentPresent,
        int monumentBiome, float monX, float monY, float monZ, OrbitPlayerSyncSnapshot[] players)
    {
        (Revision, Land, Biome, Enabled, MonumentPresent) = (revision, land, biome, enabled, monumentPresent);
        (MonumentBiome, MonX, MonY, MonZ, Players) = (monumentBiome, monX, monY, monZ, players);
    }

    internal OrbitSyncState WithRevision(uint revision)
        => new(revision, Land, Biome, Enabled, MonumentPresent, MonumentBiome, MonX, MonY, MonZ, Players);

    internal bool SameStructureAndCooldowns(OrbitSyncState other, float cdEpsilon = 0.5f)
        => other != null && Land == other.Land && Biome == other.Biome && Enabled == other.Enabled
            && MonumentPresent == other.MonumentPresent && MonumentBiome == other.MonumentBiome
            && MonX == other.MonX && MonY == other.MonY && MonZ == other.MonZ
            && Players[0].SameStructureAndCooldowns(other.Players[0], cdEpsilon)
            && Players[1].SameStructureAndCooldowns(other.Players[1], cdEpsilon);
}

internal readonly struct OrbitActionRequest
{
    internal readonly uint ReqId;
    internal readonly int Land;
    internal readonly ArtefactOrbitSync.ActionKind Action;
    internal readonly byte PlayerId, ExpectedPrice;

    internal OrbitActionRequest(uint reqId, int land, ArtefactOrbitSync.ActionKind action, byte playerId, byte expectedPrice)
        => (ReqId, Land, Action, PlayerId, ExpectedPrice) = (reqId, land, action, playerId, expectedPrice);

    internal bool Matches(OrbitActionRequest other)
        => (ReqId, Land, Action, PlayerId, ExpectedPrice) == (other.ReqId, other.Land, other.Action, other.PlayerId, other.ExpectedPrice);
}

internal readonly struct OrbitActionResult
{
    internal readonly OrbitActionRequest Request;
    internal readonly bool Approved;
    internal readonly int NewHandItem;
    internal readonly float NewHandCd;

    internal OrbitActionResult(OrbitActionRequest request, bool approved, int newHandItem = 0, float newHandCd = 0f)
        => (Request, Approved, NewHandItem, NewHandCd) = (request, approved, newHandItem, newHandCd);
}

internal static class ArtefactOrbitSync
{
    internal const byte KindRequest = 1, KindOrbitState = 2, KindStateAck = 3, KindActionRequest = 4, KindActionResult = 5;
    internal const float RetrySeconds = 2f, KeepAliveSeconds = 5f, ActionTimeoutSeconds = 5f;
    internal const int PlayerOne = 0;

    private const int RequestBytes = 12, HeaderBytes = 34, PlayerBytes = 8, EntryBytes = 5;
    private const int ActionRequestBytes = 20, ActionResultBytes = 28;
    internal const int MaxStateBytes = HeaderBytes + 2 * (PlayerBytes + ArtefactOrbitPolicy.MaxExtensionSlots * EntryBytes);

    internal enum ActionKind : byte { UnlockSlot = 1, CycleSlots = 2, Rotate = 3 }
    internal enum ActionStatus { Approved, Rejected, TimedOut }
    internal delegate void QueuePacket(byte kind, ReadOnlySpan<byte> bytes);

    private static bool ValidCd(float value) => float.IsFinite(value) && value >= 0f;
    private static bool ValidHand(int item) => item is >= 0 and <= CrossWorldArtefactsPolicy.MaximumItemType;
    private static bool ValidMonument(bool present, int biome, float x, float y, float z)
        => biome is >= 0 and <= byte.MaxValue && (!present || biome is 3 or 5 or 6
            && float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z));

    private static void WriteFloat(Span<byte> bytes, float value)
        => WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(value));

    private static float ReadFloat(ReadOnlySpan<byte> bytes)
        => BitConverter.Int32BitsToSingle(ReadInt32LittleEndian(bytes));

    internal static int EncodeRequest(Span<byte> bytes, long nonce, int land)
        => EncodeStateAck(bytes, nonce, unchecked((uint)land));

    internal static int EncodeStateAck(Span<byte> bytes, long nonce, uint revision)
    {
        if (bytes.Length < RequestBytes || nonce == 0) return 0;
        WriteInt64LittleEndian(bytes, nonce);
        WriteUInt32LittleEndian(bytes.Slice(8), revision);
        return RequestBytes;
    }

    internal static bool TryDecodeRequest(ReadOnlySpan<byte> bytes, out long nonce, out int land)
    {
        bool valid = TryDecodeStateAck(bytes, out nonce, out uint value);
        land = unchecked((int)value);
        return valid;
    }

    internal static bool TryDecodeStateAck(ReadOnlySpan<byte> bytes, out long nonce, out uint revision)
    {
        nonce = 0;
        revision = 0;
        if (bytes.Length != RequestBytes || (nonce = ReadInt64LittleEndian(bytes)) == 0) return false;
        revision = ReadUInt32LittleEndian(bytes.Slice(8));
        return true;
    }

    internal static int EncodeOrbitState(Span<byte> bytes, long nonce, OrbitSyncState state)
    {
        if (nonce == 0 || state?.Players?.Length != 2
            || !ValidMonument(state.MonumentPresent, state.MonumentBiome, state.MonX, state.MonY, state.MonZ)
            || !ValidPlayer(state.Players[0]) || !ValidPlayer(state.Players[1])) return 0;
        int length = HeaderBytes + 2 * PlayerBytes + EntryBytes * (state.Players[0].Orbit.Length + state.Players[1].Orbit.Length);
        if (bytes.Length < length) return 0;
        WriteInt64LittleEndian(bytes, nonce);
        WriteUInt32LittleEndian(bytes.Slice(8), state.Revision);
        WriteInt32LittleEndian(bytes.Slice(12), state.Land);
        WriteInt32LittleEndian(bytes.Slice(16), state.Biome);
        bytes[20] = (byte)((state.Enabled ? 1 : 0) | (state.MonumentPresent ? 2 : 0));
        bytes[21] = (byte)state.MonumentBiome;
        WriteFloat(bytes.Slice(22), state.MonX);
        WriteFloat(bytes.Slice(26), state.MonY);
        WriteFloat(bytes.Slice(30), state.MonZ);
        int offset = HeaderBytes;
        foreach (var player in state.Players)
        {
            bytes[offset] = (byte)player.UnlockedSlots;
            bytes[offset + 1] = (byte)player.EnabledSlots;
            bytes[offset + 2] = (byte)player.HandItem;
            bytes[offset + 3] = (byte)player.Orbit.Length;
            WriteFloat(bytes.Slice(offset + 4), player.HandCd);
            offset += PlayerBytes;
            foreach (var entry in player.Orbit)
            {
                bytes[offset] = (byte)entry.ItemType;
                WriteFloat(bytes.Slice(offset + 1), entry.RemainingCd);
                offset += EntryBytes;
            }
        }
        return length;
    }

    internal static bool TryDecodeOrbitState(ReadOnlySpan<byte> bytes, out long nonce, out OrbitSyncState state)
    {
        nonce = 0;
        state = null;
        if (bytes.Length < HeaderBytes + 2 * PlayerBytes || bytes.Length > MaxStateBytes
            || (nonce = ReadInt64LittleEndian(bytes)) == 0 || bytes[20] > 3) return false;
        bool present = (bytes[20] & 2) != 0;
        float x = ReadFloat(bytes.Slice(22)), y = ReadFloat(bytes.Slice(26)), z = ReadFloat(bytes.Slice(30));
        if (!ValidMonument(present, bytes[21], x, y, z)) return false;
        var players = new OrbitPlayerSyncSnapshot[2];
        int offset = HeaderBytes;
        for (int i = 0; i < players.Length; i++)
        {
            if (bytes.Length - offset < PlayerBytes) return false;
            int count = bytes[offset + 3];
            if (count > ArtefactOrbitPolicy.MaxExtensionSlots || bytes.Length - offset - PlayerBytes < count * EntryBytes) return false;
            var orbit = new (int, float)[count];
            int unlocked = bytes[offset], enabled = bytes[offset + 1], hand = bytes[offset + 2];
            float cooldown = ReadFloat(bytes.Slice(offset + 4));
            offset += PlayerBytes;
            for (int j = 0; j < count; j++, offset += EntryBytes)
                orbit[j] = (bytes[offset], ReadFloat(bytes.Slice(offset + 1)));
            players[i] = new OrbitPlayerSyncSnapshot(unlocked, enabled, hand, cooldown, orbit);
            if (!ValidPlayer(players[i])) return false;
        }
        if (offset != bytes.Length) return false;
        state = new OrbitSyncState(ReadUInt32LittleEndian(bytes.Slice(8)), ReadInt32LittleEndian(bytes.Slice(12)),
            ReadInt32LittleEndian(bytes.Slice(16)), (bytes[20] & 1) != 0, present, bytes[21], x, y, z, players);
        return true;
    }

    private static bool ValidPlayer(OrbitPlayerSyncSnapshot player)
    {
        if (player?.Orbit == null || player.UnlockedSlots is < 0 or > ArtefactOrbitPolicy.MaxExtensionSlots
            || player.EnabledSlots < 0 || player.EnabledSlots > player.UnlockedSlots || player.Orbit.Length > player.EnabledSlots
            || !ValidHand(player.HandItem) || !ValidCd(player.HandCd)) return false;
        int seen = 1 << player.HandItem;
        foreach (var (item, cd) in player.Orbit)
        {
            if (!ArtefactOrbitPolicy.IsItem(item) || !ValidCd(cd) || (seen & (1 << item)) != 0) return false;
            seen |= 1 << item;
        }
        return true;
    }

    private static bool ValidAction(OrbitActionRequest request)
        => request.ReqId != 0 && request.Action is >= ActionKind.UnlockSlot and <= ActionKind.Rotate
            && request.PlayerId <= 1 && request.ExpectedPrice <= 60;

    private static void WriteAction(Span<byte> bytes, long nonce, OrbitActionRequest request)
    {
        WriteInt64LittleEndian(bytes, nonce);
        WriteUInt32LittleEndian(bytes.Slice(8), request.ReqId);
        WriteInt32LittleEndian(bytes.Slice(12), request.Land);
        bytes[16] = (byte)request.Action;
        bytes[17] = request.PlayerId;
        bytes[18] = request.ExpectedPrice;
    }

    private static OrbitActionRequest ReadAction(ReadOnlySpan<byte> bytes)
        => new(ReadUInt32LittleEndian(bytes.Slice(8)), ReadInt32LittleEndian(bytes.Slice(12)),
            (ActionKind)bytes[16], bytes[17], bytes[18]);

    internal static int EncodeActionRequest(Span<byte> bytes, long nonce, OrbitActionRequest request)
    {
        if (bytes.Length < ActionRequestBytes || nonce == 0 || !ValidAction(request)) return 0;
        WriteAction(bytes, nonce, request);
        bytes[19] = 0;
        return ActionRequestBytes;
    }

    internal static bool TryDecodeActionRequest(ReadOnlySpan<byte> bytes, out long nonce, out OrbitActionRequest request)
    {
        nonce = 0;
        request = default;
        if (bytes.Length != ActionRequestBytes || bytes[19] != 0 || (nonce = ReadInt64LittleEndian(bytes)) == 0) return false;
        request = ReadAction(bytes);
        return ValidAction(request);
    }

    internal static int EncodeActionResult(Span<byte> bytes, long nonce, OrbitActionResult result)
    {
        if (bytes.Length < ActionResultBytes || nonce == 0 || !ValidAction(result.Request)
            || !ValidHand(result.NewHandItem) || !ValidCd(result.NewHandCd)) return 0;
        WriteAction(bytes, nonce, result.Request);
        bytes[19] = (byte)(result.Approved ? 1 : 0);
        bytes[20] = (byte)result.NewHandItem;
        bytes.Slice(21, 3).Clear();
        WriteFloat(bytes.Slice(24), result.NewHandCd);
        return ActionResultBytes;
    }

    internal static bool TryDecodeActionResult(ReadOnlySpan<byte> bytes, out long nonce, out OrbitActionResult result)
    {
        nonce = 0;
        result = default;
        if (bytes.Length != ActionResultBytes || bytes[19] > 1 || !ValidHand(bytes[20])
            || bytes[21] != 0 || bytes[22] != 0 || bytes[23] != 0 || (nonce = ReadInt64LittleEndian(bytes)) == 0) return false;
        var request = ReadAction(bytes);
        float cd = ReadFloat(bytes.Slice(24));
        if (!ValidAction(request) || !ValidCd(cd)) return false;
        result = new OrbitActionResult(request, bytes[19] == 1, bytes[20], cd);
        return true;
    }

    internal sealed class Engine
    {
        private readonly Func<OrbitSyncState> _captureHostState;
        private readonly Func<OrbitActionRequest, OrbitActionResult> _executeHostAction;
        private readonly QueuePacket _queue;
        private readonly Action _onClientStateCleared;

        private int _generation;
        private bool _host, _hostDirty, _clientClearPending;
        private long _clientNonce, _activeClientNonce, _requestedNonce, _lastActionNonce;
        private uint _hostRevision, _acknowledgedRevision, _appliedRevision, _pendingAck, _nextReqId;
        private float _lastRequestAt, _actionDeadline, _nextActionSendAt;
        private OrbitSyncState _hostState, _pendingState;
        private OrbitActionRequest? _hostAction, _clientAction;
        private OrbitActionResult? _lastActionResult, _actionReply;
        private (ActionStatus Status, OrbitActionResult Result)? _outcome;

        internal Engine(Func<OrbitSyncState> captureHostState, Func<OrbitActionRequest, OrbitActionResult> executeHostAction,
            QueuePacket queue, Action onClientStateCleared)
            => (_captureHostState, _executeHostAction, _queue, _onClientStateCleared) =
                (captureHostState, executeHostAction, queue, onClientStateCleared);

        internal void NotifyHostDirty() => _hostDirty = true;

        internal void OnSessionReset()
        {
            ResetBinding();
            _lastActionNonce = 0;
            _lastActionResult = null;
        }

        private void ResetBinding()
        {
            _clientClearPending |= _clientNonce != 0;
            _generation = 0;
            _clientNonce = _activeClientNonce = _requestedNonce = 0;
            _hostState = _pendingState = null;
            // A host-only binding replacement must not roll back the peer's revision or replay its action.
            _acknowledgedRevision = _appliedRevision = _pendingAck = 0;
            _hostDirty = false;
            _hostAction = null;
            CancelPendingAction();
        }

        internal void OnBindingInvalidated(int playerId, int generation)
        {
            if (playerId == PlayerOne && generation == _generation) ResetBinding();
        }

        internal void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> bytes)
        {
            if (playerId != PlayerOne || _generation == 0 || generation != _generation) return;
            if (_host)
            {
                if (kind == KindRequest && TryDecodeRequest(bytes, out long nonce, out _))
                    _requestedNonce = nonce;
                else if (kind == KindStateAck && TryDecodeStateAck(bytes, out long ackNonce, out uint revision)
                    && ackNonce == _activeClientNonce && revision == _hostRevision)
                    _acknowledgedRevision = revision;
                else if (kind == KindActionRequest && TryDecodeActionRequest(bytes, out long actionNonce, out var action)
                    && actionNonce == _activeClientNonce && (_hostAction == null || action.ReqId > _hostAction.Value.ReqId))
                    _hostAction = action;
                return;
            }

            if (kind == KindOrbitState && TryDecodeOrbitState(bytes, out long targetNonce, out var state)
                && targetNonce == _clientNonce && state.Revision != 0
                && state.Revision >= _appliedRevision && state.Revision >= _pendingAck)
            {
                if (state.Revision > Math.Max(_appliedRevision, _pendingAck)) _pendingState = state;
                _pendingAck = state.Revision;
            }
            else if (kind == KindActionResult && _outcome == null && _actionReply == null
                && _clientAction is { } pending && TryDecodeActionResult(bytes, out long resultNonce, out var result)
                && resultNonce == _clientNonce && result.Request.Matches(pending))
                _actionReply = result;
        }

        internal void Tick(bool online, bool host, int generation, float now, int land)
        {
            if (!online) generation = 0;
            if (generation != _generation || generation != 0 && host != _host)
            {
                ResetBinding();
                _generation = generation;
                _host = host;
                if (generation != 0 && !host)
                {
                    long nonce = ReadInt64LittleEndian(Guid.NewGuid().ToByteArray());
                    _clientNonce = nonce == 0 ? 1 : nonce;
                    _lastRequestAt = float.NegativeInfinity;
                }
            }
            if (_clientClearPending)
            {
                _clientClearPending = false;
                _onClientStateCleared();
            }
            if (generation == 0) return;

            if (host) TickHost();
            else TickClient(now, land);
        }

        private void TickHost()
        {
            bool requested = _requestedNonce != 0;
            if (requested && _requestedNonce != _activeClientNonce)
            {
                _activeClientNonce = _requestedNonce;
                _acknowledgedRevision = 0;
                _hostAction = null;
                if (_lastActionNonce != _activeClientNonce) _lastActionResult = null;
            }
            _requestedNonce = 0;

            if (_hostAction is { } action)
            {
                _hostAction = null;
                ReplyToAction(action);
            }
            bool resend = requested && (_hostState == null || _acknowledgedRevision != _hostRevision);
            if (_activeClientNonce == 0 || !_hostDirty && !resend) return;

            _hostDirty = false;
            var current = _captureHostState();
            bool changed = !current.SameStructureAndCooldowns(_hostState);
            if (!changed && !resend) return;
            var snapshot = changed ? current.WithRevision(_hostRevision + 1) : _hostState;
            Span<byte> bytes = stackalloc byte[MaxStateBytes];
            int length = EncodeOrbitState(bytes, _activeClientNonce, snapshot);
            if (length == 0) return;
            if (changed)
            {
                _hostState = snapshot;
                _hostRevision = snapshot.Revision;
                _acknowledgedRevision = 0;
            }
            _queue(KindOrbitState, bytes.Slice(0, length));
        }

        private void ReplyToAction(OrbitActionRequest request)
        {
            OrbitActionResult result;
            if (_lastActionResult is { } cached && _lastActionNonce == _activeClientNonce
                && request.ReqId <= cached.Request.ReqId)
            {
                if (!cached.Request.Matches(request)) return;
                result = cached;
            }
            else
            {
                result = _executeHostAction(request);
                _lastActionNonce = _activeClientNonce;
                _lastActionResult = result;
                if (result.Approved) NotifyHostDirty();
            }

            Span<byte> bytes = stackalloc byte[ActionResultBytes];
            int length = EncodeActionResult(bytes, _activeClientNonce, result);
            if (length != 0) _queue(KindActionResult, bytes.Slice(0, length));
        }

        private void TickClient(float now, int land)
        {
            Span<byte> bytes = stackalloc byte[ActionRequestBytes];
            if (_pendingAck != 0)
            {
                _appliedRevision = _pendingAck;
                _pendingAck = 0;
                int length = EncodeStateAck(bytes, _clientNonce, _appliedRevision);
                _queue(KindStateAck, bytes.Slice(0, length));
            }
            if (now >= _lastRequestAt + (_appliedRevision == 0 ? RetrySeconds : KeepAliveSeconds))
            {
                _lastRequestAt = now;
                int length = EncodeRequest(bytes, _clientNonce, land);
                _queue(KindRequest, bytes.Slice(0, length));
            }

            if (_clientAction is not { } action || _outcome != null) return;
            if (_actionReply is { } reply)
                _outcome = (reply.Approved ? ActionStatus.Approved : ActionStatus.Rejected, reply);
            else if (now >= _actionDeadline)
                _outcome = (ActionStatus.TimedOut, new OrbitActionResult(action, false));
            else if (now >= _nextActionSendAt)
            {
                _nextActionSendAt = now + RetrySeconds;
                int length = EncodeActionRequest(bytes, _clientNonce, action);
                _queue(KindActionRequest, bytes.Slice(0, length));
            }
        }

        internal bool TryBeginAction(int land, ActionKind action, byte playerId, byte expectedPrice, float now, out uint reqId)
        {
            reqId = 0;
            if (_clientNonce == 0 || _clientAction != null) return false;
            uint id = _nextReqId + 1;
            if (id == 0) id = 1;
            var request = new OrbitActionRequest(id, land, action, playerId, expectedPrice);
            if (!ValidAction(request)) return false;
            _nextReqId = reqId = id;
            _clientAction = request;
            _actionDeadline = now + ActionTimeoutSeconds;
            _nextActionSendAt = float.NegativeInfinity;
            return true;
        }

        internal bool DequeueClientState(out OrbitSyncState state)
        {
            state = _pendingState;
            _pendingState = null;
            return state != null;
        }

        internal bool DequeueActionOutcome(out ActionStatus status, out OrbitActionResult result)
        {
            (status, result) = _outcome.GetValueOrDefault();
            if (_outcome == null) return false;
            CancelPendingAction();
            return true;
        }

        internal void CancelPendingAction()
        {
            _clientAction = null;
            _actionReply = null;
            _outcome = null;
        }
    }
}
