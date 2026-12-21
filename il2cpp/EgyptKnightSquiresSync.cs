using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal static class EgyptKnightSquiresSync
{
    internal const byte SnapshotKind = 1;
    internal const int EntriesPerPart = 20;
    internal const int MaxParts = 64;
    internal const int MaxEntries = EntriesPerPart * MaxParts;
    internal const byte Female = 2;
    internal const byte Blocking = 4;
    internal const byte Retreating = 8;
    private const int HeaderBytes = 8;
    private const int EntryBytes = 9;
    private const byte Version = 1;

    internal readonly record struct Entry(uint MasterNetId, uint EscortNetId, byte Flags)
    {
        internal int Slot => Flags & 1;
        internal bool Has(byte flag) => (Flags & flag) != 0;
        internal bool Valid => MasterNetId != EscortNetId && Flags < 16;
    }

    internal static byte[][] Encode(uint sequence, IReadOnlyList<Entry> entries)
    {
        if (sequence == 0 || entries.Count > MaxEntries) throw new ArgumentOutOfRangeException();
        int count = Math.Max(1, (entries.Count + EntriesPerPart - 1) / EntriesPerPart);
        var parts = new byte[count][];
        for (int part = 0; part < count; part++)
        {
            int offset = part * EntriesPerPart;
            int size = Math.Min(EntriesPerPart, entries.Count - offset);
            var payload = new byte[HeaderBytes + size * EntryBytes];
            payload[0] = Version;
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(1), sequence);
            payload[5] = (byte)part;
            payload[6] = (byte)count;
            payload[7] = (byte)size;
            for (int i = 0; i < size; i++)
            {
                var entry = entries[offset + i];
                if (!entry.Valid) throw new ArgumentException("Invalid escort snapshot entry.", nameof(entries));
                WriteEntry(payload.AsSpan(HeaderBytes + i * EntryBytes), entry);
            }
            parts[part] = payload;
        }
        return parts;
    }

    private static void WriteEntry(Span<byte> destination, Entry entry)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination, entry.MasterNetId);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(4), entry.EscortNetId);
        destination[8] = entry.Flags;
    }

    internal sealed class Reassembler
    {
        private uint _sequence;
        private Entry[][] _parts;
        private int _remaining;

        internal void Reset()
        {
            _sequence = 0;
            _parts = null;
            _remaining = 0;
        }

        internal bool Receive(ReadOnlySpan<byte> payload, out Entry[] snapshot)
        {
            snapshot = null;
            if (payload.Length < HeaderBytes || payload[0] != Version) return false;

            uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(1));
            int index = payload[5], count = payload[6], size = payload[7];
            if (sequence == 0 || count is < 1 or > MaxParts || index >= count || size > EntriesPerPart
                || (index < count - 1 && size != EntriesPerPart) || (count > 1 && size == 0)
                || payload.Length != HeaderBytes + size * EntryBytes)
                return false;

            bool newest = _sequence == 0 || unchecked((int)(sequence - _sequence)) > 0;
            if (!newest && (sequence != _sequence || _remaining == 0 || _parts.Length != count || _parts[index] != null))
                return false;

            var part = new Entry[size];
            for (int i = 0; i < size; i++)
            {
                var bytes = payload.Slice(HeaderBytes + i * EntryBytes, EntryBytes);
                var entry = new Entry(BinaryPrimitives.ReadUInt32LittleEndian(bytes),
                    BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4)), bytes[8]);
                if (!entry.Valid) return false;
                part[i] = entry;
            }

            if (newest)
            {
                _sequence = sequence;
                _parts = new Entry[count][];
                _remaining = count;
            }
            _parts[index] = part;
            if (--_remaining != 0) return false;

            var escorts = new HashSet<uint>();
            var slots = new HashSet<(uint, int)>();
            foreach (var entries in _parts)
                foreach (var entry in entries)
                    if (!escorts.Add(entry.EscortNetId) || !slots.Add((entry.MasterNetId, entry.Slot)))
                        return false;

            snapshot = new Entry[(count - 1) * EntriesPerPart + _parts[count - 1].Length];
            for (int i = 0; i < count; i++)
                _parts[i].CopyTo(snapshot, i * EntriesPerPart);
            _parts = null;
            return true;
        }
    }
}
