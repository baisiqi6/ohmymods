using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KingdomEnhancedMod;

internal enum MetroRole : byte { Trooper, Engineer }
internal enum MetroAction : byte { Idle, Walk, Run, Guard, Burst, Reload, Throw, Retreat, LeisureA, LeisureB, Weld, Pickaxe, Dig, LayWire, Resupply }
internal enum MetroWireState : byte { Absent, Construction, Intact, Broken }
internal readonly record struct MetroUnit(int Id, MetroRole Role, bool Left, int HP = 4);
internal readonly record struct MetroWire(float X, float HP, int BrokenDay)
{
    internal MetroWireState State => HP > 0 ? MetroWireState.Intact : BrokenDay >= 0 ? MetroWireState.Broken : MetroWireState.Absent;
}

internal static class MetroOutpostPolicy
{
    internal const int TrooperCap = 4, EngineerCap = 2, TrooperShipCarry = 2, EngineerShipCarry = 2, UnitHP = 4, MagazineCapacity = 10;
    internal const float Walk = .625f, Run = 1.5625f, Retreat = 1.125f, Ppu = 32f;
    internal const float BreachDuration = 3.1f, BuffDuration = 12f, WireHP = 100f;
    internal const float WireSpeed = .625f, WireSpeedDuration = .35f;
    internal static int Cap(MetroRole role) => role == MetroRole.Trooper ? TrooperCap : EngineerCap;
    internal static int Price(MetroRole role) => role == MetroRole.Trooper ? 9 : 8;
    internal static float Reload(bool buff) => buff ? 1.76f : 2.2f;
    internal static float MolotovCooldown(bool buff) => buff ? 16f : 20f;
    internal static float Leisure(float random) => 6f + 6f * Math.Clamp(random, 0f, 1f);
    internal static float WireDamage(bool heavy) => heavy ? 25f : 5f;
    internal static bool IsHeavyEnemyType(int enemyType) => enemyType is 3 or 5 or 6 or 8 or 9 or 10;
    internal static float WireTargetX(float wallX, bool left) => wallX + (left ? -1.6f : 1.6f);
    internal static bool IsWireDisplaced(MetroWire wire, float wallX, bool left)
        => wire.State != MetroWireState.Absent && (left ? wire.X > wallX + .05f : wire.X < wallX - .05f);
    internal static bool IsWireResetByDay(MetroWire wire, int day)
        => wire.State == MetroWireState.Broken && day < wire.BrokenDay;
    internal static bool CanLay(MetroWire wire, int day)
        => wire.State == MetroWireState.Absent || wire.State == MetroWireState.Broken && day != wire.BrokenDay;
    internal static bool ShouldThrow(int enemies, bool heavy) => enemies >= 4 || heavy;
    internal static int Variant(string campaign, int land)
    {
        uint hash = unchecked((uint)land);
        foreach (char c in campaign) hash = unchecked(hash * 31 + c);
        return (int)(hash % 3);
    }
    internal static (float X, float Y) SignAnchor(int variant, MetroRole role)
    {
        int[,] x = { { 10, 171 }, { 8, 172 }, { 25, 155 } };
        int y = variant == 1 ? 55 : 51;
        return ((x[variant, (int)role] - 90f) / Ppu, (72f - y) / Ppu);
    }
    internal static int RevealRows(float elapsed)
    {
        float t = Math.Clamp((elapsed - .7f) / 1.6f, 0f, 1f);
        // Two brief pauses during the mechanical rise.
        float progress = t < .35f ? t / .35f * .38f : t < .43f ? .38f :
            t < .77f ? .38f + (t - .43f) / .34f * .42f : t < .83f ? .8f : .8f + (t - .83f) / .17f * .2f;
        return Math.Clamp((int)Math.Round(progress * 72f), 1, 72);
    }
    internal static bool Recruit(List<MetroUnit> roster, MetroRole role, out MetroUnit unit, int hp = UnitHP)
    {
        unit = default;
        int count = roster.Count(u => u.Role == role);
        if ((byte)role > 1 || count >= Cap(role) || hp <= 0 || hp > UnitHP) return false;
        int left = roster.Count(u => u.Role == role && u.Left);
        int id = 1;
        while (roster.Exists(u => u.Id == id)) id++;
        unit = new(id, role, left <= count - left, hp);
        roster.Add(unit);
        return true;
    }

    internal readonly record struct Pose(int Frame, float Duration);
    internal sealed class Timeline
    {
        internal readonly Pose[] Frames;
        internal readonly int LoopFrom;
        internal readonly float Duration;
        internal Timeline(int loopFrom, params Pose[] frames)
        {
            Frames = frames; LoopFrom = loopFrom; Duration = frames.Sum(p => p.Duration);
        }
        internal int Frame(float time)
        {
            time = Math.Max(0, time);
            if (time >= Duration)
            {
                if (LoopFrom < 0) return Frames[^1].Frame;
                float start = 0;
                for (int i = 0; i < LoopFrom; i++) start += Frames[i].Duration;
                time = start + (time - start) % (Duration - start);
            }
            foreach (var frame in Frames)
            {
                if (time < frame.Duration) return frame.Frame;
                time -= frame.Duration;
            }
            return Frames[^1].Frame;
        }
    }
    private static Timeline Uniform(int start, int count, float duration, int loop = 0)
        => new(loop, Enumerable.Range(start, count).Select(f => new Pose(f, duration)).ToArray());
    private static Timeline Sequence(int start, int loop, params float[] durations)
        => new(loop, durations.Select((d, i) => new Pose(start + i, d)).ToArray());
    private static readonly Dictionary<MetroAction, Timeline> Trooper = new()
    {
        [MetroAction.Idle] = Sequence(0, 0, .8f, .32f, .48f, .22f),
        [MetroAction.Walk] = Uniform(4, 6, .15f),
        [MetroAction.Run] = Uniform(10, 6, .08f),
        [MetroAction.Guard] = Sequence(16, 0, .55f, .35f),
        [MetroAction.Burst] = new(-1, new[] { 18, 19, 20, 21, 22, 21, 23, 21, 22, 21, 20, 21, 24 }.Select(f => new Pose(f, .1f)).ToArray()),
        [MetroAction.Reload] = Sequence(25, -1, .33f, .36f, .6f, .48f, .43f),
        [MetroAction.Throw] = Sequence(30, -1, .26f, .3f, .13f, .26f),
        [MetroAction.Retreat] = Sequence(34, 1, .16f, .1f, .1f, .1f),
        [MetroAction.LeisureA] = Sequence(40, -1, .28f, .36f, .38f, .3f),
        [MetroAction.LeisureB] = Sequence(44, -1, .42f, .48f, .32f, .28f)
    };
    private static readonly Dictionary<MetroAction, Timeline> Engineer = new()
    {
        [MetroAction.Idle] = Sequence(0, 0, .52f, .34f, .43f, .28f),
        [MetroAction.Walk] = Uniform(4, 6, .14f),
        [MetroAction.Run] = Uniform(10, 6, .1f),
        [MetroAction.Guard] = Sequence(0, 0, .52f, .34f, .43f, .28f),
        [MetroAction.Weld] = Sequence(16, 2, .18f, .08f, .09f, .08f, .06f),
        [MetroAction.Pickaxe] = Sequence(21, 0, .16f, .2f, .07f, .1f, .15f),
        [MetroAction.Dig] = Sequence(26, 0, .18f, .1f, .15f, .17f),
        [MetroAction.LayWire] = Sequence(30, -1, .18f, .14f, .16f, .2f),
        [MetroAction.Resupply] = Sequence(34, -1, .2f, .3f, .19f),
        [MetroAction.Retreat] = Sequence(37, 1, .14f, .11f, .11f),
        [MetroAction.LeisureA] = Sequence(40, -1, .32f, .42f, .46f, .3f),
        [MetroAction.LeisureB] = Sequence(44, -1, .3f, .45f, .34f, .3f)
    };
    internal static Timeline Animation(MetroRole role, MetroAction action)
        => (role == MetroRole.Trooper ? Trooper : Engineer).GetValueOrDefault(action);
    // Five individual gun flashes in the authored burst sequence.
    internal static int BurstShots(float elapsed)
        => (elapsed >= .2f ? 1 : 0) + (elapsed >= .4f ? 1 : 0) + (elapsed >= .6f ? 1 : 0)
            + (elapsed >= .8f ? 1 : 0) + (elapsed >= 1f ? 1 : 0);
}

internal sealed class MetroOutpostSaveDocument
{
    internal const string Key = "KEM_MetroOutpost_v1";
    internal const int SchemaVersion = 1;
    internal sealed class Island
    {
        internal float? X;
        internal int Variant;
        internal bool Breached;
        internal List<MetroUnit> Units = new();
        internal MetroWire[] Wire = { new(0, 0, -1), new(0, 0, -1) };
        internal Island Copy() => new() { X = X, Variant = Variant, Breached = Breached, Units = new(Units), Wire = (MetroWire[])Wire.Clone() };
    }
    internal readonly record struct Passenger(string Campaign, int Land, MetroRole Role, int HP);
    internal List<string> Campaigns { get; } = new();
    internal SortedDictionary<int, string> Challenges { get; } = new();
    internal Dictionary<(string Campaign, int Land), Island> Islands { get; } = new();
    internal List<Passenger> Voyage { get; } = new();
    internal static bool ValidGuid(string value) => Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty;
    private bool Known(string c) => ValidGuid(c) && (Campaigns.Contains(c) || Challenges.ContainsValue(c));
    internal void DeleteIsland(string c, int land) => Islands.Remove((c, land));
    internal void Prune()
    {
        foreach (var key in Islands.Keys.Where(k => !Known(k.Campaign)).ToArray()) Islands.Remove(key);
        Voyage.RemoveAll(p => !Known(p.Campaign));
    }
    internal bool Depart(string c, int land)
    {
        if (Voyage.Any(p => p.Campaign == c) || !Islands.TryGetValue((c, land), out var island)) return false;
        var carried = island.Units.Where(u => u.Role == MetroRole.Trooper).Take(MetroOutpostPolicy.TrooperShipCarry)
            .Concat(island.Units.Where(u => u.Role == MetroRole.Engineer).Take(MetroOutpostPolicy.EngineerShipCarry)).ToArray();
        foreach (var unit in carried)
        {
            island.Units.Remove(unit);
            Voyage.Add(new(c, land, unit.Role, unit.HP));
        }
        return carried.Length > 0;
    }
    internal bool Arrive(string c, int land)
    {
        var passengers = Voyage.Where(p => p.Campaign == c && p.Land != land).ToArray();
        if (passengers.Length == 0) return false;
        if (!Islands.TryGetValue((c, land), out var island)) Islands[(c, land)] = island = new() { Variant = MetroOutpostPolicy.Variant(c, land) };
        foreach (var p in passengers)
        {
            if (!MetroOutpostPolicy.Recruit(island.Units, p.Role, out _, p.HP))
            {
                if (!Islands.TryGetValue((c, p.Land), out var origin) || !MetroOutpostPolicy.Recruit(origin.Units, p.Role, out _, p.HP)) continue;
            }
            Voyage.Remove(p);
        }
        return passengers.Length != Voyage.Count(p => p.Campaign == c && p.Land != land);
    }
    internal string Encode()
    {
        var lines = new List<string> { "schemaVersion=1" };
        foreach (var c in Campaigns) lines.Add("C|" + c);
        foreach (var h in Challenges) lines.Add(FormattableString.Invariant($"H|{h.Key}|{h.Value}"));
        foreach (var pair in Islands)
        {
            var (c, l) = pair.Key; var i = pair.Value;
            lines.Add(FormattableString.Invariant($"I|{c}|{l}|{i.X?.ToString("R", CultureInfo.InvariantCulture) ?? ""}|{i.Variant}|{(i.Breached ? 1 : 0)}"));
            foreach (var u in i.Units) lines.Add(FormattableString.Invariant($"U|{c}|{l}|{u.Id}|{(byte)u.Role}|{(u.Left ? 1 : 0)}|{u.HP}"));
            for (int side = 0; side < 2; side++) { var w = i.Wire[side]; lines.Add(FormattableString.Invariant($"W|{c}|{l}|{side}|{w.X:R}|{w.HP:R}|{w.BrokenDay}")); }
        }
        foreach (var p in Voyage) lines.Add(FormattableString.Invariant($"V|{p.Campaign}|{p.Land}|{(byte)p.Role}|{p.HP}"));
        return string.Join("\n", lines);
    }
    private static bool Int(string s, out int x) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out x);
    private static bool Float(string s, out float x) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out x) && float.IsFinite(x);
    internal static MetroOutpostSaveDocument Decode(string text)
    {
        var d = new MetroOutpostSaveDocument();
        var lines = (text ?? "").Split('\n');
        if (lines[0].TrimEnd('\r') != "schemaVersion=1") return d;
        foreach (var line in lines.Skip(1))
        {
            var p = line.TrimEnd('\r').Split('|');
            if (p.Length == 2 && p[0] == "C") d.Campaigns.Add(ValidGuid(p[1]) && !d.Campaigns.Contains(p[1]) ? p[1] : "");
            else if (p.Length == 3 && p[0] == "H" && Int(p[1], out int challenge) && challenge > 0 && ValidGuid(p[2]) && !d.Challenges.ContainsValue(p[2]) && !d.Campaigns.Contains(p[2])) d.Challenges.TryAdd(challenge, p[2]);
            else if (p.Length >= 4 && d.Known(p[1]) && Int(p[2], out int land) && land >= 0)
            {
                var key = (p[1], land);
                if (p[0] == "I" && p.Length == 6 && Int(p[4], out int v) && v >= 0 && v < 3 && Int(p[5], out int b) && b >= 0 && b <= 1)
                {
                    float? x = Float(p[3], out float position) ? position : null;
                    if (x.HasValue || b == 0) d.Islands.TryAdd(key, new() { X = x, Variant = v, Breached = b == 1 });
                }
                else if (p[0] == "V" && p.Length == 5 && Int(p[3], out int r) && r >= 0 && r <= 1 && Int(p[4], out int voyageHP) && voyageHP > 0 && voyageHP <= MetroOutpostPolicy.UnitHP && d.Voyage.Count(q => q.Campaign == p[1] && q.Role == (MetroRole)r) < 2)
                    d.Voyage.Add(new(p[1], land, (MetroRole)r, voyageHP));
                else if (d.Islands.TryGetValue(key, out var island))
                {
                    if (p[0] == "U" && p.Length == 7 && Int(p[6], out int unitHP) && unitHP > 0 && unitHP <= MetroOutpostPolicy.UnitHP && Int(p[3], out int id) && id > 0 && Int(p[4], out int role) && role >= 0 && role <= 1 && Int(p[5], out int side) && side >= 0 && side <= 1
                        && !island.Units.Exists(u => u.Id == id) && island.Units.Count(u => u.Role == (MetroRole)role && u.Left == (side == 1)) < MetroOutpostPolicy.Cap((MetroRole)role) / 2)
                        island.Units.Add(new(id, (MetroRole)role, side == 1, unitHP));
                    else if (p[0] == "W" && p.Length == 7 && Int(p[3], out int s) && s >= 0 && s <= 1 && Float(p[4], out float wx) && Float(p[5], out float hp) && hp >= 0 && hp <= 100 && Int(p[6], out int day) && day >= -1)
                        island.Wire[s] = new(wx, hp, day);
                }
            }
        }
        return d;
    }
}
