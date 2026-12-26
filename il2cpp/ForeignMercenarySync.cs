using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal enum MercFx : byte { Cannon, Bolt, Musket, Warcry, Parry, Hit, Death, Recruit }

internal static class ForeignMercenarySync
{
    internal const byte ChannelForeignMercenaries = 19, KindSnapshot = 1, KindFx = 2;
    internal const int MaxPayloadBytes = 192;
    private const int Header = 12, Entry = 20, FxBytes = 22;
    internal const int MaxRows = (MaxPayloadBytes - Header) / Entry, MaxPages = 32, MaxLand = 64;
    internal readonly record struct Entity(int Id, ForeignMercenaryKind Kind, MercSide Side, MercAnimState State,
        byte Frame, bool FacingLeft, byte HP, byte Shield, bool Warcry, float X, float Y);
    internal readonly record struct Fx(int Land, MercFx Kind, float X, float Y, float TargetX, float TargetY);

    private static bool Position(float n) => float.IsFinite(n) && Math.Abs(n) < 100000f;
    private static bool Valid(Entity r)
    {
        var (start, count) = ForeignMercenaryPolicy.Frames(r.State);
        return r.Id > 0 && (byte)r.Side <= 1 && count > 0 && r.Frame >= start && r.Frame < start + count
            && ForeignMercenaryPolicy.ValidHealth(r.Kind, r.HP, r.Shield) && Position(r.X) && Position(r.Y);
    }
    private static void Int(Span<byte> p, int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(p.Slice(offset), value);
    private static int Int(ReadOnlySpan<byte> p, int offset) => BinaryPrimitives.ReadInt32LittleEndian(p.Slice(offset));
    private static void Float(Span<byte> p, int offset, float value) => Int(p, offset, BitConverter.SingleToInt32Bits(value));
    private static float Float(ReadOnlySpan<byte> p, int offset) => BitConverter.Int32BitsToSingle(Int(p, offset));
    internal static byte[] EncodeSnapshot(int land, uint revision, int page, int pages, IReadOnlyList<Entity> rows)
    {
        if (land < 0 || land > MaxLand || revision == 0 || pages < 1 || pages > MaxPages || page < 0 || page >= pages
            || rows == null || rows.Count > MaxRows || (pages > 1 && rows.Count == 0)) return null;
        var bytes = new byte[Header + rows.Count * Entry];
        bytes[0] = 1;
        Int(bytes, 1, land); Int(bytes, 5, unchecked((int)revision));
        bytes[9] = (byte)page; bytes[10] = (byte)pages; bytes[11] = (byte)rows.Count;
        var ids = new HashSet<int>();
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (!Valid(r) || !ids.Add(r.Id)) return null;
            int o = Header + i * Entry;
            Int(bytes, o, r.Id);
            bytes[o+4] = (byte)r.Kind; bytes[o+5] = (byte)r.Side; bytes[o+6] = (byte)r.State;
            bytes[o+7] = r.Frame; bytes[o+8] = (byte)((r.FacingLeft ? 1 : 0) | (r.Warcry ? 2 : 0));
            bytes[o+9] = r.HP; bytes[o+10] = r.Shield;
            Float(bytes, o+12, r.X); Float(bytes, o+16, r.Y);
        }
        return bytes;
    }
    internal static bool TryDecodeSnapshot(ReadOnlySpan<byte> p, out int land, out uint revision, out int page, out int pages, out Entity[] rows)
    {
        land = page = pages = 0; revision = 0; rows = null;
        if (p.Length < Header || p.Length > MaxPayloadBytes || p[0] != 1) return false;
        land = Int(p, 1); revision = unchecked((uint)Int(p, 5)); page = p[9]; pages = p[10]; int count = p[11];
        if (land < 0 || land > MaxLand || revision == 0 || pages < 1 || pages > MaxPages || page >= pages || count > MaxRows
            || (pages > 1 && count == 0) || p.Length != Header + count * Entry) return false;
        var decoded = new Entity[count];
        var ids = new HashSet<int>();
        for (int i = 0; i < count; i++)
        {
            int o = Header + i * Entry;
            var r = new Entity(Int(p,o), (ForeignMercenaryKind)p[o+4], (MercSide)p[o+5], (MercAnimState)p[o+6],
                p[o+7], (p[o+8]&1)!=0, p[o+9], p[o+10], (p[o+8]&2)!=0, Float(p,o+12), Float(p,o+16));
            if (p[o+8] > 3 || p[o+11] != 0 || !Valid(r) || !ids.Add(r.Id)) return false;
            decoded[i] = r;
        }
        rows = decoded;
        return true;
    }
    private static bool Valid(Fx f) => f.Land >= 0 && f.Land <= MaxLand && (byte)f.Kind <= (byte)MercFx.Recruit
        && Position(f.X) && Position(f.Y) && Position(f.TargetX) && Position(f.TargetY);
    internal static byte[] EncodeFx(Fx f)
    {
        if (!Valid(f)) return null;
        var p = new byte[FxBytes]; p[0] = 1; p[1] = (byte)f.Kind;
        Int(p, 2, f.Land); Float(p, 6, f.X); Float(p, 10, f.Y); Float(p, 14, f.TargetX); Float(p, 18, f.TargetY);
        return p;
    }
    internal static bool TryDecodeFx(ReadOnlySpan<byte> p, out Fx f)
    {
        f = default;
        if (p.Length != FxBytes || p[0] != 1) return false;
        f = new(Int(p,2), (MercFx)p[1], Float(p,6), Float(p,10), Float(p,14), Float(p,18));
        return Valid(f);
    }
}
