using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KingdomEnhancedMod;

internal enum MercAnimState : byte { Idle, Walk, Attack, Special, Hit, Run, Leisure, Alert }
internal enum MercSide : byte { Left, Right }

internal readonly record struct MercCombatSpec(int HP, int Shield, float Range, int Damage, float Cooldown,
    float SplashRadius = 0, int SplashDamage = 0, int Pierce = 1, float Push = 0, float SplashPush = 0);
internal readonly record struct MercRecord(string Campaign, int Land, int Id, ForeignMercenaryKind Kind,
    MercSide Side, int HP, int Shield);
internal readonly record struct MercHit(MercRecord Record, bool Parried);

internal static class ForeignMercenaryPolicy
{
    internal const int AtlasWidth = 512, AtlasHeight = 216, AtlasCols = 8, AtlasRows = 6,
        FrameWidth = 64, FrameHeight = 36, FrameCount = 48;
    internal const float Ppu = 32f, WalkSpeed = 1.45f, RunSpeed = 3.45f, WalkCycleDistance = 1.15f,
        RunCycleDistance = 1.55f, ShieldDelay = 8f, ShieldInterval = 4f, WarcryCooldown = 12f,
        WarcryDuration = 6f, WarcryRadius = 6f, WarcryAttackMultiplier = 1.35f, WarcryDamageMultiplier = 0.65f,
        ParryCooldown = 3.5f;
    internal const float ParryKnockback = 3.5f;
    internal const float MeleeWallStandOff = 0.9f;

    internal const float KnockbackCooldown = 2.5f;
    private static readonly MercCombatSpec[] CombatTable = {
        new(5, 0, 8.5f, 5, 3.2f, 2.6f, 3, Push: 1.8f, SplashPush: 1.0f),
        new(4, 2, 11.5f, 3, 2.5f, Pierce: 3, Push: 0f),
        new(10, 1, 2.6f, 5, 1.7f, 3f, 5, Push: 1.5f),
        new(4, 0, 11f, 4, 2.1f, Push: 0f),
        new(7, 0, 2.4f, 6, 1.5f, Push: 0f)
    };

    internal static bool ValidKind(ForeignMercenaryKind kind) => (byte)kind < ForeignMercenaryCatalog.Count;
    internal static MercCombatSpec Combat(ForeignMercenaryKind kind) => CombatTable[(int)kind];
    internal static bool IsHeavyEnemyType(int enemyType) => enemyType is 5 or 6 or 8 or 9 or 10;
    internal static bool IsKnockbackImmune(bool hasBossComponent, bool hasCrusherComponent, int enemyType)
        => hasBossComponent || hasCrusherComponent || IsHeavyEnemyType(enemyType);
    internal static bool ValidHealth(ForeignMercenaryKind kind, int hp, int shield)
        => ValidKind(kind) && hp > 0 && hp <= Combat(kind).HP && shield >= 0 && shield <= Combat(kind).Shield;
    internal static (int X, int Y) FrameOrigin(int frame)
    {
        if (frame < 0 || frame >= FrameCount) throw new ArgumentOutOfRangeException(nameof(frame));
        return (frame % AtlasCols * FrameWidth, (AtlasRows - 1 - frame / AtlasCols) * FrameHeight);
    }
    internal static (int Start, int Count) Frames(MercAnimState state) => state switch
    {
        MercAnimState.Idle => (0, 8), MercAnimState.Walk => (8, 8), MercAnimState.Attack => (16, 8),
        MercAnimState.Special => (24, 6), MercAnimState.Hit => (30, 2), MercAnimState.Run => (32, 8),
        MercAnimState.Leisure => (40, 4), MercAnimState.Alert => (44, 4), _ => (0, 0)
    };
    internal static int Frame(MercAnimState state, float elapsed, float distance)
    {
        var (start, count) = Frames(state);
        if (count == 0) return 0;
        float phase = state switch
        {
            MercAnimState.Walk => distance / WalkCycleDistance * count,
            MercAnimState.Run => distance / RunCycleDistance * count,
            _ => elapsed * 10f
        };
        int index = Math.Max(0, (int)phase);
        return start + (state is MercAnimState.Attack or MercAnimState.Special or MercAnimState.Hit or MercAnimState.Leisure
            ? Math.Min(count - 1, index) : index % count);
    }
    internal static float LeisureInterval(float random01) => 6f + 6f * Math.Clamp(random01, 0f, 1f);
    internal static MercSide PickBalancedSide(int leftKind, int rightKind, int leftTotal, int rightTotal, MercSide next)
        => leftKind != rightKind ? (leftKind < rightKind ? MercSide.Left : MercSide.Right)
            : leftTotal != rightTotal ? (leftTotal < rightTotal ? MercSide.Left : MercSide.Right) : next;
    internal static bool IsMeleeKind(ForeignMercenaryKind kind)
        => kind is ForeignMercenaryKind.EasternGeneral or ForeignMercenaryKind.SengokuSamurai;
    internal static bool UsesReloadSpecial(ForeignMercenaryKind kind)
        => kind is ForeignMercenaryKind.SultanCannoneer or ForeignMercenaryKind.HeavyCrossbow or ForeignMercenaryKind.LineMusketeer;
    internal static MercAnimState PostAttackState(ForeignMercenaryKind kind)
        => UsesReloadSpecial(kind) ? MercAnimState.Special : MercAnimState.Idle;
    internal static float ComputeAnchorX(float center, float wall, MercSide side, int rank)
    {
        float distance = Math.Abs(wall - center);
        float offset = Math.Clamp(distance - 1.1f - rank * 0.7f, distance * 0.15f, distance);
        return center + (side == MercSide.Left ? -offset : offset);
    }
    internal static float ClampSpawnX(float worldX, float worldMin, float worldMax)
        => Math.Clamp(worldX, Math.Min(worldMin, worldMax), Math.Max(worldMin, worldMax));

    internal static bool IsBlockedByIntactWall(float attackerX, float unitX, bool hasLeftWall, float leftWallX,
        bool hasRightWall, float rightWallX)
    {
        if (!float.IsFinite(attackerX) || !float.IsFinite(unitX)) return false;
        return (hasLeftWall && float.IsFinite(leftWallX) && attackerX < leftWallX && unitX >= leftWallX)
            || (hasRightWall && float.IsFinite(rightWallX) && attackerX > rightWallX && unitX <= rightWallX);
    }

    internal static float ClampMeleeChaseX(float targetX, float currentX, bool hasLeftWall, float leftWallX,
        bool hasRightWall, float rightWallX)
    {
        if (!float.IsFinite(targetX) || !float.IsFinite(currentX)) return currentX;
        bool clampLeft = hasLeftWall && float.IsFinite(leftWallX) && currentX >= leftWallX;
        bool clampRight = hasRightWall && float.IsFinite(rightWallX) && currentX <= rightWallX;
        if (clampLeft && clampRight && leftWallX + MeleeWallStandOff > rightWallX - MeleeWallStandOff)
            return (leftWallX + rightWallX) * 0.5f;
        if (clampLeft) targetX = Math.Max(targetX, leftWallX + MeleeWallStandOff);
        if (clampRight) targetX = Math.Min(targetX, rightWallX - MeleeWallStandOff);
        return targetX;
    }

    internal static float ClampShoveX(float currentX, float shove, float leftWall, float rightWall, float worldMin, float worldMax)
        => currentX >= leftWall && currentX <= rightWall
            ? Math.Clamp(currentX + shove, leftWall, rightWall)
            : Math.Clamp(currentX + shove, Math.Min(worldMin, leftWall), Math.Max(worldMax, rightWall));

    internal static MercAnimState GuardState(bool daylight, bool threatened)
        => daylight && !threatened ? MercAnimState.Idle : MercAnimState.Alert;
    internal static bool CanRecoverShield(MercRecord row, bool threatened, float now, float next)
        => row.Kind == ForeignMercenaryKind.HeavyCrossbow && row.Shield < Combat(row.Kind).Shield && !threatened && now >= next;
    internal static float AttackInterval(ForeignMercenaryKind kind, bool warcry)
        => Combat(kind).Cooldown / (warcry ? WarcryAttackMultiplier : 1f);
    internal static MercHit ReceiveHit(MercRecord row, bool parryReady, bool warcry, float random01)
    {
        if (row.Kind == ForeignMercenaryKind.SengokuSamurai && parryReady) return new(row, true);
        if (row.Shield > 0) return new(row with { Shield = row.Shield - 1 }, false);
        int damage = warcry ? ReduceDamage(1, random01) : 1;
        return new(row with { HP = Math.Max(0, row.HP - damage) }, false);
    }
    internal static int ReduceDamage(int damage, float random01)
    {
        if (damage <= 0) return damage;
        float reduced = damage * WarcryDamageMultiplier;
        int whole = (int)reduced;
        return whole + (random01 < reduced - whole ? 1 : 0);
    }
    internal static bool InRadius(float dx, float dy, float radius) => dx * dx + dy * dy <= radius * radius;
    internal static (MercRecord[] Carried, MercRecord[] Remaining) SelectVoyageCarry(IEnumerable<MercRecord> roster, int fromLand)
    {
        var carried = new List<MercRecord>();
        var remaining = new List<MercRecord>();
        var counts = new int[ForeignMercenaryCatalog.Count];
        foreach (var row in roster)
        {
            if (row.Land == fromLand && ValidHealth(row.Kind, row.HP, row.Shield)
                && counts[(int)row.Kind] < ForeignMercenaryCatalog.Get(row.Kind).BoatCarryCap)
            {
                carried.Add(row);
                counts[(int)row.Kind]++;
            }
            else remaining.Add(row);
        }
        return (carried.ToArray(), remaining.ToArray());
    }
}

internal sealed class MercKnockbackTracker
{
    private readonly Dictionary<IntPtr, float> _immuneUntil = new();
    internal int Count => _immuneUntil.Count;

    internal bool TryConsume(IntPtr targetKey, bool heavyImmune, float push, float now)
    {
        if (targetKey == IntPtr.Zero || heavyImmune || !(push > 0f) || !float.IsFinite(push) || !float.IsFinite(now))
            return false;
        if (_immuneUntil.TryGetValue(targetKey, out float until) && now < until) return false;
        _immuneUntil[targetKey] = now + ForeignMercenaryPolicy.KnockbackCooldown;
        return true;
    }

    internal void PruneExpired(float now)
    {
        if (_immuneUntil.Count == 0 || !float.IsFinite(now)) return;
        List<IntPtr> expired = null;
        foreach (var pair in _immuneUntil)
            if (now >= pair.Value) (expired ??= new()).Add(pair.Key);
        if (expired == null) return;
        foreach (var key in expired) _immuneUntil.Remove(key);
    }

    internal void Clear() => _immuneUntil.Clear();
}

internal sealed class ForeignMercenarySaveDocument
{
    internal const string Key = "KEM_ForeignMercenaries_v1";
    internal List<string> Campaigns { get; } = new();
    internal SortedDictionary<int, string> Challenges { get; } = new();
    internal List<MercRecord> Mercenaries { get; } = new();
    internal List<MercRecord> Voyage { get; } = new();

    internal static bool ValidGuid(string value) => Guid.TryParseExact(value, "N", out var guid) && guid != Guid.Empty;
    private bool Known(string campaign) => ValidGuid(campaign) && (Campaigns.Contains(campaign) || Challenges.ContainsValue(campaign));
    internal bool Add(MercRecord row, bool voyage = false)
    {
        if (!Known(row.Campaign) || row.Land < 0 || row.Id <= 0 || (byte)row.Side > 1
            || !ForeignMercenaryPolicy.ValidHealth(row.Kind, row.HP, row.Shield)
            || Mercenaries.Any(r => r.Campaign == row.Campaign && r.Id == row.Id)
            || Voyage.Any(r => r.Campaign == row.Campaign && r.Id == row.Id)) return false;
        (voyage ? Voyage : Mercenaries).Add(row);
        return true;
    }
    internal int NextId(string campaign)
    {
        int id = 1;
        var used = new HashSet<int>(Mercenaries.Concat(Voyage).Where(r => r.Campaign == campaign).Select(r => r.Id));
        while (used.Contains(id)) id++;
        return id;
    }
    internal MercRecord[] DeductVoyage(string campaign, int fromLand)
    {
        if (Voyage.Any(r => r.Campaign == campaign)) return Array.Empty<MercRecord>();
        var (carried, _) = ForeignMercenaryPolicy.SelectVoyageCarry(
            Mercenaries.Where(r => r.Campaign == campaign), fromLand);
        var ids = new HashSet<int>(carried.Select(r => r.Id));
        Mercenaries.RemoveAll(r => r.Campaign == campaign && ids.Contains(r.Id));
        Voyage.AddRange(carried);
        return carried;
    }
    internal bool ApplyVoyageIfDifferentLand(string campaign, int land)
    {
        var rows = Voyage.Where(r => r.Campaign == campaign && r.Land != land).ToArray();
        if (rows.Length == 0 || land < 0) return false;
        var roster = Mercenaries.Where(r => r.Campaign == campaign && r.Land == land).ToList();
        var counts = roster.GroupBy(r => r.Kind).ToDictionary(g => g.Key, g => g.Count());
        bool changed = false;
        foreach (var row in rows)
        {
            int count = counts.GetValueOrDefault(row.Kind);
            int cap = ForeignMercenaryCatalog.Get(row.Kind).MaxCap;
            var placed = row;
            if (count < cap)
            {
                var left = roster.Count(r => r.Side == MercSide.Left);
                var lk = roster.Count(r => r.Side == MercSide.Left && r.Kind == row.Kind);
                placed = row with { Land = land, Side = ForeignMercenaryPolicy.PickBalancedSide(lk, count-lk, left, roster.Count-left, row.Side) };
            }
            // A pending passenger may be restored only if the receiving island has room.
            else if (Mercenaries.Count(r => r.Campaign == campaign && r.Land == row.Land && r.Kind == row.Kind) >= cap)
                continue;
            if (!Known(placed.Campaign) || placed.Id <= 0 || placed.Land < 0 || (byte)placed.Side > 1
                || !ForeignMercenaryPolicy.ValidHealth(placed.Kind,placed.HP,placed.Shield)
                || Mercenaries.Any(r => r.Campaign == placed.Campaign && r.Id == placed.Id)) continue;
            Mercenaries.Add(placed);
            Voyage.Remove(row);
            changed = true;
            if (placed.Land == land)
            {
                roster.Add(placed);
                counts[row.Kind] = count + 1;
            }
        }
        return changed;
    }
    internal void DeleteIsland(string campaign, int land)
    {
        Mercenaries.RemoveAll(r => r.Campaign == campaign && r.Land == land);
        // A pending voyage owns its passengers independently of the departed island.
    }
    internal void Prune()
    {
        Mercenaries.RemoveAll(r => !Known(r.Campaign));
        Voyage.RemoveAll(r => !Known(r.Campaign));
    }
    internal string Encode()
    {
        var lines = new List<string> { "v1" };
        foreach (string c in Campaigns) lines.Add("C|" + c);
        foreach (var h in Challenges) lines.Add(FormattableString.Invariant($"H|{h.Key}|{h.Value}"));
        foreach (var row in Mercenaries) lines.Add(Row("M", row));
        foreach (var row in Voyage) lines.Add(Row("V", row));
        return string.Join("\n", lines);
    }
    private static string Row(string tag, MercRecord r)
        => FormattableString.Invariant($"{tag}|{r.Campaign}|{r.Land}|{r.Id}|{(byte)r.Kind}|{(byte)r.Side}|{r.HP}|{r.Shield}");
    private static bool Int(string value, out int result) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    internal static ForeignMercenarySaveDocument Decode(string text)
    {
        var doc = new ForeignMercenarySaveDocument();
        if (string.IsNullOrEmpty(text)) return doc;
        var lines = text.Split('\n');
        if (lines[0].TrimEnd('\r') != "v1") return doc;
        foreach (var line in lines.Skip(1))
        {
            var p = line.TrimEnd('\r').Split('|');
            if (p[0] == "C") doc.Campaigns.Add(p.Length == 2 && ValidGuid(p[1]) && !doc.Campaigns.Contains(p[1]) ? p[1] : "");
            else if (p.Length == 3 && p[0] == "H" && Int(p[1], out int id) && id > 0 && ValidGuid(p[2])
                && !doc.Campaigns.Contains(p[2]) && !doc.Challenges.ContainsValue(p[2]))
                doc.Challenges.TryAdd(id, p[2]);
        }
        // Voyage rows take precedence if a malformed save contains the same passenger twice.
        foreach (string tag in new[] { "V", "M" })
        foreach (var line in lines.Skip(1))
        {
            var p = line.TrimEnd('\r').Split('|');
            if (p.Length != 8 || p[0] != tag || !Int(p[2], out int land) || !Int(p[3], out int id)
                || !Int(p[4], out int kind) || kind < 0 || kind >= ForeignMercenaryCatalog.Count
                || !Int(p[5], out int side) || side < 0 || side > 1 || !Int(p[6], out int hp) || !Int(p[7], out int shield)) continue;
            doc.Add(new(p[1], land, id, (ForeignMercenaryKind)kind, (MercSide)side, hp, shield), tag == "V");
        }
        return doc;
    }
}
