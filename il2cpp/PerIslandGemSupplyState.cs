using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace KingdomEnhancedMod;

internal enum PerIslandGemSupplyKind : byte
{
    HeavyShield = 1,
    BerserkerHermit = 2,
    DemolisherHermit = 3
}

internal static class PerIslandGemSupplyPolicy
{
    internal const string PrefsKey = "KEM.PerIslandModGems.v1";
    internal const string NamePrefix = PrefsKey + "/";
    internal const int MaxBorderWaitRetries = 20;
    internal const int AllMask = 7;

    internal static int Bit(PerIslandGemSupplyKind kind) => kind switch
    {
        PerIslandGemSupplyKind.HeavyShield => 1,
        PerIslandGemSupplyKind.BerserkerHermit => 2,
        PerIslandGemSupplyKind.DemolisherHermit => 4,
        _ => 0
    };

    // A fresh native island can report land 0. The caller must independently prove its slot.
    internal static bool MatchesIslandLand(int nativeLand, int verifiedSlot)
        => nativeLand == verifiedSlot || nativeLand == 0;

    internal static bool IsBuildableVanillaLand(int biomeIndex, int greeceBiomeIndex, int land)
        => land >= 0 && (biomeIndex != greeceBiomeIndex || land <= 9);

    internal static bool CanTrackExistingSupply(bool isChallenge, bool hasWorldAuth)
        => !isChallenge && hasWorldAuth;

    internal static bool IsHeavyShieldEligible(bool modEnabled, bool heavyShieldEnabled, bool isChallenge,
        bool isOnline, bool hasWorldAuth, int biomeIndex, int greeceBiomeIndex, int land, bool hasBuildableKingdom)
        => modEnabled && heavyShieldEnabled && !isChallenge && !isOnline && hasWorldAuth && hasBuildableKingdom
            && IsBuildableVanillaLand(biomeIndex, greeceBiomeIndex, land);

    internal static bool IsNonGreeceBerserkerBiome(int biomeIndex, int greeceBiomeIndex)
        => biomeIndex is 0 or 1 or 2 or 6 && biomeIndex != greeceBiomeIndex;

    internal static bool IsBerserkerSupplyLand(int biomeIndex, int greeceBiomeIndex, int land)
    {
#if KTC_GAME_248 || KTC_GAME_250
        if (biomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex && land >= MountIslandSplitPolicy.EgyptPrimaryLand)
            return false;
#endif
        return land >= 0 && IsNonGreeceBerserkerBiome(biomeIndex, greeceBiomeIndex);
    }

    internal static bool IsBerserkerHermitEligible(bool modEnabled, bool isChallenge, bool isOnline,
        bool hasWorldAuth, int biomeIndex, int greeceBiomeIndex, int land, bool hasBerserkerCabinOnLand)
        => modEnabled && !isChallenge && !isOnline && hasWorldAuth && hasBerserkerCabinOnLand
            && IsBerserkerSupplyLand(biomeIndex, greeceBiomeIndex, land);

    internal static bool IsDemolisherForestLand(int biomeIndex, int land)
        => biomeIndex is 0 or 1 or 2 or 3 && land >= 1;

    internal static bool IsDemolisherHermitEligible(bool modEnabled, bool isChallenge, bool isOnline,
        bool hasWorldAuth, int biomeIndex, int land, bool hasDemolisherCabinOnLand)
        => modEnabled && !isChallenge && !isOnline && hasWorldAuth && hasDemolisherCabinOnLand
            && IsDemolisherForestLand(biomeIndex, land);

    internal static int Count(PerIslandGemSupplyKind kind) => kind switch
    {
        PerIslandGemSupplyKind.HeavyShield => 2,
        PerIslandGemSupplyKind.BerserkerHermit or PerIslandGemSupplyKind.DemolisherHermit => 1,
        _ => 0
    };

    internal static int Amount(PerIslandGemSupplyKind kind) => kind switch
    {
        PerIslandGemSupplyKind.HeavyShield => 4,
        PerIslandGemSupplyKind.BerserkerHermit or PerIslandGemSupplyKind.DemolisherHermit => 3,
        _ => 0
    };

    internal static bool ValidGuid(string value)
        => Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty && id.ToString("N") == value
            || Guid.TryParseExact(value, "D", out id) && id != Guid.Empty && id.ToString("D") == value;

    internal static string ChestName(string guid, int land, PerIslandGemSupplyKind kind, int index)
    {
        string token = kind switch
        {
            PerIslandGemSupplyKind.HeavyShield => "shield",
            PerIslandGemSupplyKind.BerserkerHermit => "berserker",
            PerIslandGemSupplyKind.DemolisherHermit => "demolisher",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return FormattableString.Invariant($"{NamePrefix}{guid}/{land}/{token}/1/{index}");
    }

    internal static bool TryParseChestName(string name, out string guid, out int land,
        out PerIslandGemSupplyKind kind, out int index)
    {
        guid = null;
        land = index = -1;
        kind = default;
        if (!IsSupplyChestName(name)) return false;
        var fields = name.Substring(NamePrefix.Length).Split('/');
        if (fields.Length != 5 || !ValidGuid(fields[0]) || fields[3] != "1"
            || !TryCanonicalNonnegativeInt(fields[1], out int parsedLand)
            || !TryCanonicalNonnegativeInt(fields[4], out int parsedIndex)) return false;
        var parsedKind = fields[2] switch
        {
            "shield" => PerIslandGemSupplyKind.HeavyShield,
            "berserker" => PerIslandGemSupplyKind.BerserkerHermit,
            "demolisher" => PerIslandGemSupplyKind.DemolisherHermit,
            _ => default
        };
        if (parsedIndex >= Count(parsedKind)) return false;
        guid = fields[0];
        land = parsedLand;
        kind = parsedKind;
        index = parsedIndex;
        return true;
    }

    internal static bool IsSupplyChestName(string name)
        => name != null && name.StartsWith(NamePrefix, StringComparison.Ordinal);

    private static bool TryCanonicalNonnegativeInt(string field, out int value)
        => int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0
            && value.ToString(CultureInfo.InvariantCulture) == field;
}

internal sealed class PerIslandGemSupplyDocument
{
    internal const int Version = 1;

    internal sealed class Campaign
    {
        internal int Slot, Biome;
        internal string Guid;
        internal readonly SortedDictionary<int, int> Islands = new();
    }

    internal readonly SortedDictionary<int, Campaign> Campaigns = new();
}

internal static class PerIslandGemSupplyCodec
{
    internal const int MaxBytes = 64 * 1024;

    internal static bool TryParse(string raw, out PerIslandGemSupplyDocument document)
    {
        document = null;
        if (string.IsNullOrEmpty(raw) || raw.Length > MaxBytes || Encoding.UTF8.GetByteCount(raw) > MaxBytes)
            return false;
        try
        {
            using var json = JsonDocument.Parse(raw, new JsonDocumentOptions { MaxDepth = 8 });
            if (!ExactFields(json.RootElement, "version", "campaigns")
                || !ReadInt(json.RootElement, "version", out int version) || version != PerIslandGemSupplyDocument.Version)
                return false;
            var campaigns = json.RootElement.GetProperty("campaigns");
            if (campaigns.ValueKind != JsonValueKind.Array) return false;
            var result = new PerIslandGemSupplyDocument();
            var guids = new HashSet<Guid>();
            foreach (var row in campaigns.EnumerateArray())
            {
                if (!ExactFields(row, "slot", "guid", "biome", "islands")
                    || !ReadInt(row, "slot", out int slot) || slot < 0
                    || !ReadInt(row, "biome", out int biome) || biome < 0) return false;
                var guidValue = row.GetProperty("guid");
                var islands = row.GetProperty("islands");
                if (guidValue.ValueKind != JsonValueKind.String || islands.ValueKind != JsonValueKind.Array)
                    return false;
                string guid = guidValue.GetString();
                if (!PerIslandGemSupplyPolicy.ValidGuid(guid) || !guids.Add(Guid.Parse(guid))) return false;
                var campaign = new PerIslandGemSupplyDocument.Campaign { Slot = slot, Guid = guid, Biome = biome };
                if (!result.Campaigns.TryAdd(slot, campaign)) return false;
                foreach (var island in islands.EnumerateArray())
                {
                    if (!ExactFields(island, "land", "mask")
                        || !ReadInt(island, "land", out int land) || land < 0
                        || !ReadInt(island, "mask", out int mask) || mask is < 1 or > PerIslandGemSupplyPolicy.AllMask
                        || !campaign.Islands.TryAdd(land, mask)) return false;
                }
            }
            document = result;
            return true;
        }
        catch (JsonException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    internal static string Serialize(PerIslandGemSupplyDocument document)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", PerIslandGemSupplyDocument.Version);
            writer.WriteStartArray("campaigns");
            foreach (var campaign in document.Campaigns.Values)
            {
                writer.WriteStartObject();
                writer.WriteNumber("slot", campaign.Slot);
                writer.WriteString("guid", campaign.Guid);
                writer.WriteNumber("biome", campaign.Biome);
                writer.WriteStartArray("islands");
                foreach (var island in campaign.Islands)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("land", island.Key);
                    writer.WriteNumber("mask", island.Value);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        // This schema writes only ASCII. Refuse a commit instead of creating an unreadable save.
        return stream.Length <= MaxBytes ? Encoding.UTF8.GetString(stream.ToArray()) : null;
    }

    internal static bool ReadInt(JsonElement row, string key, out int value)
    {
        value = 0;
        return row.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out value);
    }

    private static bool ExactFields(JsonElement row, params string[] fields)
    {
        if (row.ValueKind != JsonValueKind.Object) return false;
        int seen = 0;
        foreach (var property in row.EnumerateObject())
        {
            int index = Array.IndexOf(fields, property.Name);
            if (index < 0 || (seen & (1 << index)) != 0) return false;
            seen |= 1 << index;
        }
        return seen == (1 << fields.Length) - 1;
    }
}

internal readonly record struct PerIslandGemOwner(IntPtr Campaign, int Slot, string Guid, int BiomeIndex, int Land, long Scene);
internal readonly record struct PerIslandGemBatchKey(string Guid, int Land, PerIslandGemSupplyKind Kind);

internal sealed class PerIslandGemSupplyState
{
    private readonly string _original;
    private readonly PerIslandGemSupplyDocument _document;
    private readonly Dictionary<string, PerIslandGemSupplyDocument.Campaign> _byGuid = new(StringComparer.Ordinal);
    private readonly Dictionary<PerIslandGemBatchKey, PerIslandGemOwner> _live = new();

    internal bool Ready => _document != null;
    internal string StagedJson => Ready ? PerIslandGemSupplyCodec.Serialize(_document) : _original;
    internal bool HasStaged => Ready && _document.Campaigns.Values.Any(campaign => campaign.Islands.Count != 0);

    internal PerIslandGemSupplyState(string raw)
    {
        _original = raw;
        if (raw == null) _document = new PerIslandGemSupplyDocument();
        else PerIslandGemSupplyCodec.TryParse(raw, out _document);
        if (Ready)
            foreach (var campaign in _document.Campaigns.Values) _byGuid.Add(campaign.Guid, campaign);
    }

    internal string SavedGuid(int slot, int biome)
        => Ready && _document.Campaigns.TryGetValue(slot, out var row) && row.Biome == biome ? row.Guid : null;

    internal bool SavedBiomeChanged(string guid, int biome)
        => biome >= 0 && _byGuid.TryGetValue(guid, out var row) && row.Biome != biome;

    internal bool HasPotentialSupply(PerIslandGemOwner owner, bool enabled, bool shield, int greeceBiomeIndex,
        bool isOnline, bool isChallenge, bool hasWorldAuth, bool hasDemolisherCabinOnLand = false)
        => enabled && !isOnline && PerIslandGemSupplyPolicy.CanTrackExistingSupply(isChallenge, hasWorldAuth)
            && ((shield && PerIslandGemSupplyPolicy.IsBuildableVanillaLand(owner.BiomeIndex, greeceBiomeIndex, owner.Land)
                && CanIssue(owner, PerIslandGemSupplyKind.HeavyShield))
            || (PerIslandGemSupplyPolicy.IsBerserkerSupplyLand(owner.BiomeIndex, greeceBiomeIndex, owner.Land)
                && CanIssue(owner, PerIslandGemSupplyKind.BerserkerHermit))
            || (PerIslandGemSupplyPolicy.IsDemolisherHermitEligible(enabled, isChallenge, isOnline,
                    hasWorldAuth, owner.BiomeIndex, owner.Land, hasDemolisherCabinOnLand)
                && CanIssue(owner, PerIslandGemSupplyKind.DemolisherHermit)));

    internal string NewGuid(string preferred, IEnumerable<string> reserved)
    {
        var used = new HashSet<Guid>(_byGuid.Keys.Concat(reserved).Select(Guid.Parse));
        if (PerIslandGemSupplyPolicy.ValidGuid(preferred) && !used.Contains(Guid.Parse(preferred))) return preferred;
        return Guid.NewGuid().ToString("N");
    }

    // Reconcile the raw slot order by pointer-bound GUID, including slot compaction after deletion.
    internal bool SyncCampaigns(IReadOnlyDictionary<string, (int Slot, int Biome)> current)
    {
        if (!Ready) return false;
        var remapped = new SortedDictionary<int, PerIslandGemSupplyDocument.Campaign>();
        foreach (var pair in current)
        {
            if (!_byGuid.TryGetValue(pair.Key, out var row)) continue;
            if (pair.Value.Slot < 0 || pair.Value.Biome != row.Biome || !remapped.TryAdd(pair.Value.Slot, row)) return false;
        }
        _document.Campaigns.Clear();
        _byGuid.Clear();
        foreach (var pair in remapped)
        {
            var row = pair.Value;
            row.Slot = pair.Key;
            _document.Campaigns.Add(row.Slot, row);
            _byGuid.Add(row.Guid, row);
        }
        foreach (var key in _live.Keys.ToArray())
        {
            if (!current.TryGetValue(key.Guid, out var info)) _live.Remove(key);
            else if (_live[key].Slot != info.Slot) _live[key] = _live[key] with { Slot = info.Slot };
        }
        return true;
    }

    internal int StagedMask(string guid, int land)
        => guid != null && _byGuid.TryGetValue(guid, out var row) && row.Islands.TryGetValue(land, out int mask) ? mask : 0;

    internal bool IsStaged(PerIslandGemBatchKey key)
        => (StagedMask(key.Guid, key.Land) & PerIslandGemSupplyPolicy.Bit(key.Kind)) != 0;

    internal bool LiveMatches(PerIslandGemOwner owner, PerIslandGemSupplyKind kind)
        => _live.TryGetValue(new(owner.Guid, owner.Land, kind), out var live) && live == owner;

    internal bool CanIssue(PerIslandGemOwner owner, PerIslandGemSupplyKind kind)
        => ValidOwner(owner) && PerIslandGemSupplyPolicy.Count(kind) != 0
            && (StagedMask(owner.Guid, owner.Land) & PerIslandGemSupplyPolicy.Bit(kind)) == 0
            && !_live.ContainsKey(new(owner.Guid, owner.Land, kind));

    internal bool RecordLive(PerIslandGemOwner owner, PerIslandGemSupplyKind kind)
        => CanIssue(owner, kind) && _live.TryAdd(new(owner.Guid, owner.Land, kind), owner);

    internal void ForgetLive(PerIslandGemOwner owner, PerIslandGemSupplyKind kind)
    {
        if (LiveMatches(owner, kind)) _live.Remove(new(owner.Guid, owner.Land, kind));
    }

    internal void ClearLive() => _live.Clear();

    internal sealed class Capture
    {
        internal readonly PerIslandGemOwner Owner;
        internal readonly IntPtr Island;
        internal readonly int LiveMask;
        internal bool MarkerSeen, Closed;
        internal Capture(PerIslandGemOwner owner, IntPtr island, int liveMask)
        { Owner = owner; Island = island; LiveMask = liveMask; }
    }

    internal Capture BeginCapture(PerIslandGemOwner owner, IntPtr island)
    {
        if (!ValidOwner(owner) || island == IntPtr.Zero) return null;
        int live = LiveMask(owner);
        return (live | StagedMask(owner.Guid, owner.Land)) != 0 ? new Capture(owner, island, live) : null;
    }

    internal void Marker(Capture capture, IntPtr island)
    {
        if (capture != null && !capture.Closed && capture.Island == island) capture.MarkerSeen = true;
    }

    internal bool EndCapture(Capture capture, PerIslandGemOwner current, bool normal, bool complete)
    {
        if (capture == null || capture.Closed) return false;
        capture.Closed = true;
        if (!normal || !complete || !capture.MarkerSeen || capture.Owner != current || !ValidOwner(current)
            || capture.LiveMask != LiveMask(current)) return false;
        if (capture.LiveMask == 0) return StagedMask(current.Guid, current.Land) != 0;

        bool added = !_byGuid.TryGetValue(current.Guid, out var row);
        if (added)
        {
            row = new PerIslandGemSupplyDocument.Campaign { Slot = current.Slot, Biome = current.BiomeIndex, Guid = current.Guid };
            if (!_document.Campaigns.TryAdd(row.Slot, row)) return false;
            _byGuid.Add(row.Guid, row);
        }
        int prior = StagedMask(current.Guid, current.Land);
        row.Islands[current.Land] = prior | capture.LiveMask;
        if (StagedJson == null)
        {
            if (prior == 0) row.Islands.Remove(current.Land);
            else row.Islands[current.Land] = prior;
            if (added) { _document.Campaigns.Remove(row.Slot); _byGuid.Remove(row.Guid); }
            return false;
        }
        ForgetLive(current, PerIslandGemSupplyKind.HeavyShield);
        ForgetLive(current, PerIslandGemSupplyKind.BerserkerHermit);
        ForgetLive(current, PerIslandGemSupplyKind.DemolisherHermit);
        return true;
    }

    private bool ValidOwner(PerIslandGemOwner owner)
        => Ready && owner.Campaign != IntPtr.Zero && owner.Slot >= 0 && owner.Land >= 0 && owner.BiomeIndex >= 0
            && PerIslandGemSupplyPolicy.ValidGuid(owner.Guid)
            && (!_document.Campaigns.TryGetValue(owner.Slot, out var row) || row.Guid == owner.Guid)
            && (!_byGuid.TryGetValue(owner.Guid, out row) || (row.Slot == owner.Slot && row.Biome == owner.BiomeIndex));

    private int LiveMask(PerIslandGemOwner owner)
        => LiveBit(owner, PerIslandGemSupplyKind.HeavyShield)
            | LiveBit(owner, PerIslandGemSupplyKind.BerserkerHermit)
            | LiveBit(owner, PerIslandGemSupplyKind.DemolisherHermit);

    private int LiveBit(PerIslandGemOwner owner, PerIslandGemSupplyKind kind)
        => LiveMatches(owner, kind) ? PerIslandGemSupplyPolicy.Bit(kind) : 0;
}

internal readonly record struct PerIslandGemObstacle(float MinX, float MaxX);

internal sealed class PerIslandGemPlacementInput
{
    internal float GroundMinX, GroundMaxX, CampfireX, KingdomLeftX, KingdomRightX;
    internal IReadOnlyList<PerIslandGemObstacle> Obstacles = Array.Empty<PerIslandGemObstacle>();
    internal IReadOnlyList<float> Portals = Array.Empty<float>(), Players = Array.Empty<float>(),
        Trees = Array.Empty<float>(), ExistingXs = Array.Empty<float>();
    internal int Count, Seed;
}

internal static class PerIslandGemPlacementPlanner
{
    private readonly record struct Candidate(float X, int Side, bool NearTrees);

    internal static bool TrySelect(PerIslandGemPlacementInput input, Func<float, bool> isStandable, out float[] positions)
    {
        positions = Array.Empty<float>();
        float min = input.GroundMinX + 14f, max = input.GroundMaxX - 14f;
        if (!float.IsFinite(min) || !float.IsFinite(max) || !float.IsFinite(input.CampfireX)
            || !float.IsFinite(input.KingdomLeftX) || !float.IsFinite(input.KingdomRightX)
            || min > max || max - min > 32768f || min + 1f == min || max - 1f == max
            || input.Count is < 1 or > 2 || isStandable == null) return false;

        float leftEnd = Math.Min(input.KingdomLeftX, input.CampfireX) - 8f;
        float rightStart = Math.Max(input.KingdomRightX, input.CampfireX) + 8f;
        var candidates = new List<Candidate>();
        var seen = new HashSet<float>();
        // Sample each band from its own edge, including the exact endpoints of narrow gaps at the band boundary.
        AddBand(min, Math.Min(max, leftEnd), -1);
        AddBand(Math.Max(min, rightStart), max, 1);
        var standable = new Dictionary<float, bool>();
        bool Standable(Candidate c)
        {
            if (!standable.TryGetValue(c.X, out bool safe)) standable.Add(c.X, safe = isStandable(c.X));
            return safe;
        }

        var outer = candidates.OrderByDescending(c => c.NearTrees)
            .ThenByDescending(c => Math.Abs(c.X - input.CampfireX))
            .ThenBy(c => (input.Seed & 1) == 0 ? c.X : -c.X).ToArray();
        Candidate? first = First(outer);
        if (first.HasValue && input.Count == 1) { positions = new[] { first.Value.X }; return true; }
        if (first.HasValue)
        {
            Candidate? second = Partner(outer.Where(c => c.Side != first.Value.Side), first.Value);
            if (second.HasValue) { positions = new[] { first.Value.X, second.Value.X }; return true; }
            if (TryPair(outer, first.Value, out positions)) return true;
        }

        AddBand(min, max, 0);
        var all = candidates.OrderByDescending(c => Math.Abs(c.X - input.CampfireX))
            .ThenBy(c => (input.Seed & 1) == 0 ? c.X : -c.X).ToArray();
        first ??= First(all);
        if (!first.HasValue) return false;
        if (input.Count == 1) { positions = new[] { first.Value.X }; return true; }
        return TryPair(all, first.Value, out positions);

        Candidate? First(IEnumerable<Candidate> list)
        {
            foreach (var candidate in list) if (Standable(candidate)) return candidate;
            return null;
        }

        Candidate? Partner(IEnumerable<Candidate> list, Candidate anchor)
            => First(list.Where(c => Math.Abs(c.X - anchor.X) >= 8f));

        bool TryPair(Candidate[] list, Candidate anchor, out float[] pair)
        {
            pair = Array.Empty<float>();
            var partner = Partner(list, anchor);
            if (partner.HasValue) { pair = new[] { anchor.X, partner.Value.X }; return true; }
            // A preferred middle point may block both ends. The extrema decide if any pair fits.
            var left = First(list.OrderBy(c => c.X));
            var right = First(list.OrderByDescending(c => c.X));
            if (!left.HasValue || !right.HasValue || right.Value.X - left.Value.X < 8f) return false;
            pair = new[] { left.Value.X, right.Value.X };
            return true;
        }

        void AddBand(float from, float to, int side)
        {
            if (from > to) return;
            for (float x = from; x < to; x += 1f) Add(x, side);
            Add(to, side);
        }

        void Add(float x, int side)
        {
            if (!seen.Add(x) || !Clear(input.Portals, x, 12f) || !Clear(input.Players, x, 5f)
                || !Clear(input.ExistingXs, x, 8f)) return;
            foreach (var obstacle in input.Obstacles)
                if (!float.IsFinite(obstacle.MinX) || !float.IsFinite(obstacle.MaxX) || obstacle.MinX > obstacle.MaxX
                    || Math.Max(obstacle.MinX - x, x - obstacle.MaxX) < 4.5f) return;
            candidates.Add(new Candidate(x, side, side != 0 && !Clear(input.Trees, x, 16f)));
        }
    }

    private static bool Clear(IReadOnlyList<float> points, float x, float distance)
    {
        foreach (float point in points)
            if (!float.IsFinite(point) || Math.Abs(point - x) < distance) return false;
        return true;
    }
}

internal sealed class PerIslandGemDrain
{
    private bool _started, _draining;
    internal bool Complete { get; private set; }
    internal bool Unknown { get; private set; }
    internal void Fail() => Unknown = true;

    internal bool AfterMove(int initialState, Func<int> readState, Func<bool> move, bool nativeResult = true)
    {
        if (_draining || Complete || Unknown) return nativeResult;
        if (_started || initialState != 0) { Fail(); return nativeResult; }
        _started = _draining = true;
        try
        {
            for (int steps = 0; !Unknown; steps++)
            {
                int state = readState();
                if (nativeResult && state == 3) { Complete = true; break; }
                if (!nativeResult || state is not (1 or 2) || steps >= 16) { Fail(); break; }
                nativeResult = move();
            }
        }
        catch (Exception) { Fail(); }
        finally { _draining = false; }
        return nativeResult;
    }

    // Force native state 1 to drop once and enter its yielding loop. The caller then owns the remaining count.
    internal static bool TrySpillSeed(int amount, float multiplier, out int seed)
    {
        seed = amount;
        if (amount <= 0 || !float.IsFinite(multiplier) || multiplier <= 0f) return false;
        float scaled = amount * multiplier;
        if (scaled >= (float)int.MaxValue) return false;
        if (MathF.Round(scaled) >= 2f) return true;
        double required = Math.Ceiling(1.5d / multiplier);
        if (required >= int.MaxValue) return false;
        seed = Math.Max(amount, (int)required);
        // At large integers float conversion may round back below the threshold.
        while (seed < int.MaxValue && MathF.Round(seed * multiplier) < 2f) seed++;
        return MathF.Round(seed * multiplier) >= 2f;
    }
}

internal static class PerIslandGemNativePayload
{
    private const int MaxCompressed = 32 * 1024 * 1024, MaxJson = 128 * 1024 * 1024;
    private static readonly uint[] CrcTable = MakeCrcTable();

    internal readonly record struct IslandProof(int Slot, int Land, IReadOnlyList<string> Rows, bool AllowMissingIsland = false);

    internal static bool Verify(byte[] data, int expectedSlot, string expectedPrefs,
        IReadOnlyList<IslandProof> proofs, out string reason)
    {
        reason = "per-island-gems-native-payload";
        if (data == null || data.Length < 18 || data.Length > MaxCompressed
            || data[0] != 31 || data[1] != 139 || data[2] != 8 || (data[3] & 224) != 0) return false;
        try
        {
            using var input = new MemoryStream(data, false);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] buffer = new byte[32768];
            uint crc = uint.MaxValue;
            for (int count; (count = gzip.Read(buffer, 0, buffer.Length)) > 0;)
            {
                if (output.Length + count > MaxJson) return false;
                output.Write(buffer, 0, count);
                for (int i = 0; i < count; i++) crc = CrcTable[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
            }
            if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(data.Length - 8)) != (crc ^ uint.MaxValue)
                || BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(data.Length - 4)) != output.Length) return false;
            using var document = JsonDocument.Parse(output.GetBuffer().AsMemory(0, (int)output.Length),
                new JsonDocumentOptions { MaxDepth = 64 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !UniqueProperties(root)
                || !PerIslandGemSupplyCodec.ReadInt(root, "_currentCampaign", out int slot) || slot != expectedSlot
                || !root.TryGetProperty("campaigns", out var campaigns) || campaigns.ValueKind != JsonValueKind.Array
                || slot < -1 || slot >= campaigns.GetArrayLength()) return false;

            reason = "per-island-gems-prefs-copy";
            if (!root.TryGetProperty("prefs", out var prefs) || prefs.ValueKind != JsonValueKind.Object
                || !prefs.TryGetProperty("srzEntries", out var entries) || entries.ValueKind != JsonValueKind.Array) return false;
            var prefsKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries.EnumerateArray())
            {
                if (!ReadString(entry, "key", out string key) || !ReadString(entry, "val", out string val)
                    || !prefsKeys.Add(key) || (key == PerIslandGemSupplyPolicy.PrefsKey && val != expectedPrefs)) return false;
            }
            if (prefsKeys.Contains(PerIslandGemSupplyPolicy.PrefsKey) != (expectedPrefs != null)) return false;

            reason = "per-island-gems-object-rows";
            foreach (var proof in proofs)
            {
                if (proof.Slot < 0 || proof.Slot >= campaigns.GetArrayLength() || proof.Land < 0
                    || (proof.AllowMissingIsland && proof.Rows.Count != 0)) return false;
                var campaign = campaigns[proof.Slot];
                if (campaign.ValueKind != JsonValueKind.Object) return false;
                if (!campaign.TryGetProperty("_islands", out var islands) || islands.ValueKind == JsonValueKind.Null)
                {
                    if (proof.AllowMissingIsland) continue;
                    return false;
                }
                if (islands.ValueKind != JsonValueKind.Array) return false;
                if (proof.Land >= islands.GetArrayLength() || islands[proof.Land].ValueKind == JsonValueKind.Null)
                {
                    if (proof.AllowMissingIsland) continue;
                    return false;
                }
                var island = islands[proof.Land];
                if (island.ValueKind != JsonValueKind.Object) return false;
                if (!island.TryGetProperty("objects", out var rows) || rows.ValueKind == JsonValueKind.Null)
                {
                    if (proof.AllowMissingIsland) continue;
                    return false;
                }
                if (rows.ValueKind != JsonValueKind.Array) return false;
                var owned = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                foreach (var row in rows.EnumerateArray())
                    if (ReadString(row, "name", out string name) && name.StartsWith(PerIslandGemSupplyPolicy.NamePrefix, StringComparison.Ordinal)
                        && !owned.TryAdd(name, row)) return false;
                if (owned.Count != proof.Rows.Count) return false;
                foreach (string json in proof.Rows)
                {
                    using var frozen = JsonDocument.Parse(json);
                    var row = frozen.RootElement;
                    if (!UniqueProperties(row) || !ReadString(row, "name", out string name)
                        || !owned.Remove(name, out var actual) || !SameJson(row, actual)) return false;
                }
            }

            reason = null;
            return true;
        }
        catch (Exception) { return false; }
    }

    private static bool ReadString(JsonElement row, string key, out string value)
    {
        value = null;
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(key, out var field) || field.ValueKind != JsonValueKind.String)
            return false;
        value = field.GetString();
        return true;
    }

    private static bool UniqueProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
                if (!names.Add(property.Name) || !UniqueProperties(property.Value)) return false;
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray()) if (!UniqueProperties(item)) return false;
        }
        return true;
    }

    private static bool SameJson(JsonElement expected, JsonElement actual)
    {
        if (expected.ValueKind != actual.ValueKind) return false;
        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
                int count = 0;
                foreach (var property in expected.EnumerateObject())
                {
                    count++;
                    if (!actual.TryGetProperty(property.Name, out var field) || !SameJson(property.Value, field)) return false;
                }
                return count == actual.EnumerateObject().Count();
            case JsonValueKind.Array:
                if (expected.GetArrayLength() != actual.GetArrayLength()) return false;
                for (int i = 0; i < expected.GetArrayLength(); i++) if (!SameJson(expected[i], actual[i])) return false;
                return true;
            case JsonValueKind.Number:
                return expected.GetRawText() == actual.GetRawText();
            case JsonValueKind.String:
                return expected.GetString() == actual.GetString();
            default:
                return true;
        }
    }

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint crc = i;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) == 0 ? crc >> 1 : 0xedb88320u ^ (crc >> 1);
            table[i] = crc;
        }
        return table;
    }
}
