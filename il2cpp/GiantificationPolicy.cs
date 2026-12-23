using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text.Json;

namespace KingdomEnhancedMod;

internal enum GiantKind : byte { Berserker, Knight, Javelin, Projectile }

internal static class GiantificationPolicy
{
    internal const float MinScale = 1.25f, MaxScale = 3f, DefaultScale = 1.75f, ScaleStep = 0.05f;
    internal const int UnlockPrice = 12;
    internal const byte AllSlots = 7;

    internal static float SanitizeScale(float value)
        => float.IsFinite(value) ? MathF.Round(Math.Clamp(value, MinScale, MaxScale) * 20f) / 20f : DefaultScale;

    internal static (float X, float Y) ComputeProxyScale(float scale, float rootY)
        => (scale, scale / (float.IsFinite(rootY) && Math.Abs(rootY) >= 0.0001f ? rootY : 1f));

    internal static byte SlotBit(GiantKind kind) => kind < GiantKind.Projectile ? (byte)(1 << (int)kind) : (byte)0;

    internal static int Price(GiantKind kind, byte unlocked, byte available)
    {
        byte bit = SlotBit(kind);
        if (bit == 0) return 0;
        if ((unlocked & bit) == 0) return UnlockPrice;
        return (available & bit) == 0 ? 0 : kind == GiantKind.Knight ? 8 : 6;
    }

    internal static bool CoinsPaid(int before, int after, int price)
        => price > 0 && before >= price && after >= 0 && after <= before - price;

    internal static float ResistHorizontalImpulse(float before, float after) => before + (after - before) * 0.32f;
    internal static int ReduceDamage(int damage) => damage <= 1 ? damage : damage / 2 + damage % 2;
    internal static int KnightCapacity(int baseline, int activeStatueCapacity) => Math.Max(9, Math.Max(baseline, activeStatueCapacity));

    internal const float JavelinSpeedScale = 1.25f;

    internal static (int Capacity, int Taxes) KnightWallet(int baseline, int currentBaseline, int baselineTaxes,
        int coins, bool active, bool onRecycle = false)
    {
        int target = active ? KnightCapacity(baseline, currentBaseline) : currentBaseline;
        return (onRecycle ? target : Math.Max(target, coins), active ? Math.Max(target, baselineTaxes) : baselineTaxes);
    }
}

internal static class ColossusShrineArtContract
{
    internal const int Width = 224, Height = 128, PixelsPerUnit = 32, SlotCount = 3;
    internal const float HalfWidth = 3.5f, PulseDuration = 0.35f;

    internal static string ForBiome(int biome) => biome == 5 ? "Greece" : biome is 0 or 3 ? "Nordic" : "Ancient";
    internal static float SlotX(int slot) => (slot - 1) * 2f;
}

internal sealed class GiantJavelinArrowTracker
{
    internal enum Impact { Duplicate, Pierce, Native }
    private readonly HashSet<int> _victims = new();
    internal int RemainingExtraPierces { get; private set; } = 3;

    internal Impact Hit(int id)
    {
        if (!_victims.Add(id)) return Impact.Duplicate;
        if (RemainingExtraPierces == 0) return Impact.Native;
        RemainingExtraPierces--;
        return Impact.Pierce;
    }
}

internal sealed class GiantificationSaveDocument
{
    internal const string PrefsKey = "KEM_Giantification_v1";

    public sealed class Campaign
    {
        public byte UnlockedMask { get; set; }
        public Dictionary<int, Dictionary<string, GiantKind>> Islands { get; set; } = new();
        public Voyage Carry { get; set; }
    }

    public sealed class Voyage
    {
        public int Land { get; set; }
        public int Group { get; set; }
        public int[] KnightCoins { get; set; }
        public int[] KnightOrdinals { get; set; }
        public string[] KnightIdentities { get; set; }
        public int Javelins { get; set; }
        public int TotalJavelins { get; set; }

        internal bool ValidRoster()
        {
            if (KnightCoins == null || KnightOrdinals == null || Javelins < 0 || Javelins > TotalJavelins) return false;
            foreach (int ordinal in KnightOrdinals)
                if ((uint)ordinal >= (uint)KnightCoins.Length) return false;
            if (KnightIdentities == null || KnightIdentities.Length == 0) return true;
            if (KnightIdentities.Length != KnightOrdinals.Length) return false;
            foreach (string id in KnightIdentities)
                if (!string.IsNullOrEmpty(id) && (!Guid.TryParseExact(id, "N", out var guid) || guid == Guid.Empty))
                    return false;
            return true;
        }

        internal bool Matches(int land, int group, IReadOnlyList<int> coins, int javelins)
        {
            if (land == Land || group != Group || !ValidRoster()
                || coins.Count != KnightCoins.Length || javelins != TotalJavelins) return false;
            for (int i = 0; i < coins.Count; i++)
                if (coins[i] != KnightCoins[i]) return false;
            return true;
        }

        internal Guid IdentityAt(int index)
            => KnightIdentities != null && (uint)index < (uint)KnightIdentities.Length
                && Guid.TryParseExact(KnightIdentities[index], "N", out var guid) ? guid : Guid.Empty;

        internal Guid ResolveIdentityAt(int index)
        {
            var identity = IdentityAt(index);
            return identity != Guid.Empty ? identity : Guid.NewGuid();
        }
    }

    internal static bool TryRead(string json, out List<Campaign> slots)
    {
        slots = new List<Campaign>();
        if (string.IsNullOrEmpty(json)) return true;
        try
        {
            var loaded = JsonSerializer.Deserialize<List<Campaign>>(json);
            if (loaded == null) return false;
            foreach (var campaign in loaded)
            {
                if (campaign == null) continue;
                if (campaign.Islands == null || (campaign.UnlockedMask & ~GiantificationPolicy.AllSlots) != 0
                    || campaign.Carry is { } voyage && !voyage.ValidRoster()) return false;
                foreach (var island in campaign.Islands.Values)
                {
                    if (island == null) return false;
                    foreach (var pair in island)
                        if (pair.Key.Length == 0 || GiantificationPolicy.SlotBit(pair.Value) == 0) return false;
                }
            }
            slots = loaded;
            return true;
        }
        catch (JsonException) { return false; }
    }

    internal static string Write(List<Campaign> slots) => JsonSerializer.Serialize(slots);
}

internal sealed class GiantificationPaymentReceipts
{
    private readonly (uint Request, bool Approved)[] _recent = new (uint, bool)[16];
    private int _next;
    private uint _latest;

    internal bool IsNew(uint request)
        => request != 0 && (_latest == 0 || unchecked((int)(request - _latest)) > 0);

    internal bool TryGet(uint request, out bool approved)
    {
        foreach (var receipt in _recent)
        {
            if (request == 0 || receipt.Request != request) continue;
            approved = receipt.Approved;
            return true;
        }
        approved = false;
        return false;
    }

    internal void Record(uint request, bool approved)
    {
        if (!IsNew(request)) return;
        _recent[_next] = (request, approved);
        _next = (_next + 1) % _recent.Length;
        _latest = request;
    }

    internal void Clear()
    {
        Array.Clear(_recent, 0, _recent.Length);
        _next = 0;
        _latest = 0;
    }

    internal static bool ConfirmsUnlock(uint request, bool wasUnlock, byte bit, uint approvedUnlockRequest, byte unlocked)
        => wasUnlock && request != 0 && request == approvedUnlockRequest && bit != 0 && (unlocked & bit) == bit;
}

internal static class GiantificationSnapshot
{
    internal const int PayloadLimit = 183; // 192 including the CoopRpcTransport header.
    private const int HeaderSize = 40, EntrySize = 3;
    internal const int EntriesPerPage = (PayloadLimit - HeaderSize) / EntrySize;

    internal readonly record struct Entry(short NetId, GiantKind Kind);
    internal readonly record struct State(int Land, bool Enabled, float Scale, byte Unlocked, byte Available,
        bool Shrine, byte Biome, float X, float Y, float Z, uint Pulse, uint UnlockRequest = 0);
    internal sealed record Snapshot(State State, Entry[] Entries);

    internal static byte[][] Encode(uint sequence, State state, IReadOnlyList<Entry> entries)
    {
        int pages = Math.Max(1, (entries.Count + EntriesPerPage - 1) / EntriesPerPage);
        var frames = new byte[pages][];
        for (int page = 0; page < pages; page++)
        {
            int start = page * EntriesPerPage;
            int count = Math.Min(EntriesPerPage, entries.Count - start);
            var frame = frames[page] = new byte[HeaderSize + count * EntrySize];
            var bytes = frame.AsSpan();
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, sequence);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(4), (ushort)page);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(6), (ushort)pages);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(8), state.Land);
            bytes[12] = (byte)((state.Enabled ? 1 : 0) | (state.Shrine ? 2 : 0));
            bytes[13] = state.Unlocked;
            bytes[14] = state.Available;
            bytes[15] = state.Biome;
            WriteFloat(bytes.Slice(16), state.Scale);
            WriteFloat(bytes.Slice(20), state.X);
            WriteFloat(bytes.Slice(24), state.Y);
            WriteFloat(bytes.Slice(28), state.Z);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.Slice(32), state.Pulse);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.Slice(36), state.UnlockRequest);
            for (int i = 0; i < count; i++)
            {
                var entry = entries[start + i];
                int offset = HeaderSize + i * EntrySize;
                BinaryPrimitives.WriteInt16LittleEndian(bytes.Slice(offset), entry.NetId);
                bytes[offset + 2] = (byte)entry.Kind;
            }
        }
        return frames;
    }

    private static void WriteFloat(Span<byte> bytes, float value)
        => BinaryPrimitives.WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(value));

    private static float ReadFloat(ReadOnlySpan<byte> bytes)
        => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes));

    internal sealed class Receiver
    {
        private uint _sequence;
        private State _state;
        private Entry[][] _pages;
        private int _remaining;

        internal void Reset() { _sequence = 0; _pages = null; }

        internal bool Receive(ReadOnlySpan<byte> bytes, out Snapshot snapshot)
        {
            snapshot = null;
            if (bytes.Length < HeaderSize || bytes.Length > PayloadLimit || (bytes.Length - HeaderSize) % EntrySize != 0)
                return false;
            uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            int page = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(4));
            int pages = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(6));
            int count = (bytes.Length - HeaderSize) / EntrySize;
            if (sequence == 0 || page >= pages || pages > 1 + short.MaxValue / EntriesPerPage
                || page < pages - 1 && count != EntriesPerPage || pages > 1 && count == 0
                || (bytes[12] & ~3) != 0 || ((bytes[13] | bytes[14]) & ~GiantificationPolicy.AllSlots) != 0)
                return false;
            if (_sequence != 0 && sequence != _sequence && unchecked((int)(sequence - _sequence)) <= 0) return false;

            var state = new State(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(8)),
                (bytes[12] & 1) != 0, ReadFloat(bytes.Slice(16)), bytes[13], bytes[14], (bytes[12] & 2) != 0,
                bytes[15], ReadFloat(bytes.Slice(20)), ReadFloat(bytes.Slice(24)), ReadFloat(bytes.Slice(28)),
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(32)), BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(36)));
            if (state.Scale != GiantificationPolicy.SanitizeScale(state.Scale)
                || !float.IsFinite(state.X) || !float.IsFinite(state.Y) || !float.IsFinite(state.Z)) return false;
            if (sequence != _sequence)
            {
                _sequence = sequence;
                _pages = new Entry[pages][];
                _remaining = pages;
                _state = state;
            }
            if (_pages == null || _pages.Length != pages || _pages[page] != null || _state != state) return false;
            var entries = new Entry[count];
            for (int i = 0; i < count; i++)
            {
                int offset = HeaderSize + i * EntrySize;
                short id = BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(offset));
                byte kind = bytes[offset + 2];
                if (id <= 0 || kind > (byte)GiantKind.Projectile) return false;
                entries[i] = new Entry(id, (GiantKind)kind);
            }
            _pages[page] = entries;
            if (--_remaining != 0) return false;

            var all = new List<Entry>((pages - 1) * EntriesPerPage + _pages[pages - 1].Length);
            var unique = new HashSet<short>();
            foreach (var part in _pages)
            foreach (var entry in part)
                if (unique.Add(entry.NetId)) all.Add(entry);
            _pages = null;
            snapshot = new Snapshot(_state, all.ToArray());
            return true;
        }
    }
}
