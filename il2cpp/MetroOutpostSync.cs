using System;
using System.Collections.Generic;
using System.IO;

namespace KingdomEnhancedMod;

internal enum MetroFx : byte { Recruit, Shot, Molotov, Weld, Resupply, Dust }
internal static class MetroOutpostSync
{
    internal const byte Snapshot = 1, Effect = 2, Arm = 3, ArmResult = 4, Request = 5, Receipt = 6;
    internal readonly record struct Actor(MetroUnit Unit, MetroAction Action, byte Frame, bool FacingLeft, bool Buff, float X);
    internal readonly record struct Wire(MetroWireState State, float X, float HP);
    internal readonly record struct State(int Land, uint Revision, bool HasSite, float X, byte Variant, float Breach, Wire Left, Wire Right, Actor[] Actors);
    internal readonly record struct Fx(int Land, MetroFx Kind, float X, float TargetX);
    internal readonly record struct Purchase(int Land, uint Id, MetroRole Role);
    internal readonly record struct Result(Purchase Purchase, bool Approved);
    private static bool Position(float x) => float.IsFinite(x) && Math.Abs(x) < 100000f;
    private static bool Land(int x) => x >= 0 && x <= 64;
    private static bool Valid(Wire w) => (byte)w.State <= 3 && Position(w.X) && float.IsFinite(w.HP) && w.HP >= 0 && w.HP <= 100;
    private static bool Valid(Actor a)
    {
        var anim = MetroOutpostPolicy.Animation(a.Unit.Role, a.Action);
        return a.Unit.Id > 0 && a.Unit.HP > 0 && a.Unit.HP <= MetroOutpostPolicy.UnitHP && (byte)a.Unit.Role <= 1 && anim != null && Array.Exists(anim.Frames, p => p.Frame == a.Frame) && Position(a.X);
    }
    private static bool Valid(State s)
    {
        if (!Land(s.Land) || s.Revision == 0 || !Position(s.X) || s.Variant > 2 || !float.IsFinite(s.Breach) || s.Breach < 0
            || !s.HasSite && s.Breach != 0 || s.Breach > MetroOutpostPolicy.BreachDuration || !Valid(s.Left) || !Valid(s.Right) || s.Actors == null || s.Actors.Length > 6) return false;
        var ids = new HashSet<int>(); var counts = new int[2, 2];
        foreach (var a in s.Actors)
            if (!Valid(a) || !ids.Add(a.Unit.Id) || ++counts[(int)a.Unit.Role, a.Unit.Left ? 0 : 1] > MetroOutpostPolicy.Cap(a.Unit.Role) / 2) return false;
        return true;
    }
    private static byte[] Write(Action<BinaryWriter> action)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write((byte)1); action(w); return stream.ToArray();
    }
    private static void WriteWire(BinaryWriter w, Wire v) { w.Write((byte)v.State); w.Write(v.X); w.Write(v.HP); }
    private static Wire ReadWire(BinaryReader r) => new((MetroWireState)r.ReadByte(), r.ReadSingle(), r.ReadSingle());
    internal static byte[] Encode(State s) => !Valid(s) ? null : Write(w =>
    {
        w.Write(s.Land); w.Write(s.Revision); w.Write(s.HasSite); w.Write(s.X); w.Write(s.Variant); w.Write(s.Breach);
        WriteWire(w, s.Left); WriteWire(w, s.Right); w.Write((byte)s.Actors.Length);
        foreach (var a in s.Actors)
        {
            w.Write(a.Unit.Id); w.Write((byte)a.Unit.Role); w.Write(a.Unit.Left); w.Write((byte)a.Unit.HP); w.Write((byte)a.Action);
            w.Write(a.Frame); w.Write(a.FacingLeft); w.Write(a.Buff); w.Write(a.X);
        }
    });
    internal static bool TryDecode(ReadOnlySpan<byte> p, out State s)
    {
        s = default;
        if (p.Length < 38 || p.Length > 192 || p[0] != 1) return false;
        using var stream = new MemoryStream(p.ToArray()); using var r = new BinaryReader(stream);
        try
        {
            r.ReadByte(); int land = r.ReadInt32(); uint revision = r.ReadUInt32(); byte hasSite = r.ReadByte(); float x = r.ReadSingle(); byte variant = r.ReadByte();
            float breach = r.ReadSingle(); var left = ReadWire(r); var right = ReadWire(r); int count = r.ReadByte();
            if (hasSite > 1 || count > 6 || p.Length != 38 + 15 * count) return false;
            var actors = new Actor[count];
            for (int i = 0; i < count; i++)
            {
                int id = r.ReadInt32(); var role = (MetroRole)r.ReadByte(); byte side = r.ReadByte(), hp = r.ReadByte(); var action = (MetroAction)r.ReadByte();
                byte frame = r.ReadByte(), facing = r.ReadByte(), buff = r.ReadByte(); float ax = r.ReadSingle();
                if (side > 1 || facing > 1 || buff > 1) return false;
                actors[i] = new(new(id, role, side == 1, hp), action, frame, facing == 1, buff == 1, ax);
            }
            s = new(land, revision, hasSite == 1, x, variant, breach, left, right, actors);
            return Valid(s);
        }
        catch (EndOfStreamException) { return false; }
    }
    internal static byte[] Encode(Fx f) => !Land(f.Land) || (byte)f.Kind > 5 || !Position(f.X) || !Position(f.TargetX) ? null :
        Write(w => { w.Write(f.Land); w.Write((byte)f.Kind); w.Write(f.X); w.Write(f.TargetX); });
    internal static bool TryFx(ReadOnlySpan<byte> p, out Fx f)
    {
        f = default; if (p.Length != 14 || p[0] != 1) return false;
        using var r = new BinaryReader(new MemoryStream(p.ToArray()));
        r.ReadByte(); f = new(r.ReadInt32(), (MetroFx)r.ReadByte(), r.ReadSingle(), r.ReadSingle());
        return Land(f.Land) && (byte)f.Kind <= 5 && Position(f.X) && Position(f.TargetX);
    }
    private static bool Valid(Purchase p) => Land(p.Land) && p.Id != 0 && (byte)p.Role <= 1;
    internal static byte[] Encode(Purchase p) => !Valid(p) ? null : Write(w => { w.Write(p.Land); w.Write(p.Id); w.Write((byte)p.Role); });
    internal static bool TryPurchase(ReadOnlySpan<byte> p, out Purchase purchase)
    {
        purchase = default; if (p.Length != 10 || p[0] != 1) return false;
        using var r = new BinaryReader(new MemoryStream(p.ToArray())); r.ReadByte();
        purchase = new(r.ReadInt32(), r.ReadUInt32(), (MetroRole)r.ReadByte()); return Valid(purchase);
    }
    internal static byte[] Encode(Result result)
    {
        var p = Encode(result.Purchase); if (p == null) return null;
        Array.Resize(ref p, 11); p[10] = (byte)(result.Approved ? 1 : 0); return p;
    }
    internal static bool TryResult(ReadOnlySpan<byte> p, out Result result)
    {
        result = default; if (p.Length != 11 || p[10] > 1 || !TryPurchase(p.Slice(0, 10), out var purchase)) return false;
        result = new(purchase, p[10] == 1); return true;
    }
}
