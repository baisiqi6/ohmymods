using System;
using System.Collections.Generic;
using System.Text.Json;

namespace KingdomEnhancedMod;

internal enum NorseBerserkerHermitPosition
{
    GemLocked = 0,
    CoinLocked = 1,
    Roaming = 2,
    PickedUp = 3,
    Stolen = 4,
    Passenger = 5
}

internal sealed class NorseBerserkerCampaignRecord
{
    public string Guid;
    public int Slot;
    public int BiomeIndex = -1;
    public int CabinLand = -1;
    public bool HasCabinX;
    public float CabinX;
    public NorseBerserkerHermitPosition Position = NorseBerserkerHermitPosition.GemLocked;
    public int HermitLand = -1;
    public int PreferredPlayer;
    public bool HasHermitX;
    public float HermitX;
    public int LastReign = -1;

    internal NorseBerserkerCampaignRecord Clone() => (NorseBerserkerCampaignRecord)MemberwiseClone();
}

internal sealed class NorseBerserkerSaveDocument
{
    internal const int LegacyVersion = 1;
    internal const int CurrentVersion = 2;

    public int Version = CurrentVersion;
    public List<NorseBerserkerCampaignRecord> Campaigns = new();
}

internal static class NorseBerserkerSaveCodec
{
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true };
    private static readonly string[] DocumentFields =
    {
        nameof(NorseBerserkerSaveDocument.Version), nameof(NorseBerserkerSaveDocument.Campaigns)
    };
    private static readonly string[] RecordFields =
    {
        nameof(NorseBerserkerCampaignRecord.Guid), nameof(NorseBerserkerCampaignRecord.Slot),
        nameof(NorseBerserkerCampaignRecord.BiomeIndex), nameof(NorseBerserkerCampaignRecord.CabinLand),
        nameof(NorseBerserkerCampaignRecord.HasCabinX), nameof(NorseBerserkerCampaignRecord.CabinX),
        nameof(NorseBerserkerCampaignRecord.Position), nameof(NorseBerserkerCampaignRecord.HermitLand),
        nameof(NorseBerserkerCampaignRecord.PreferredPlayer), nameof(NorseBerserkerCampaignRecord.HasHermitX),
        nameof(NorseBerserkerCampaignRecord.HermitX), nameof(NorseBerserkerCampaignRecord.LastReign)
    };

    internal static bool TryParse(string raw, out NorseBerserkerSaveDocument doc)
    {
        doc = null;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        try
        {
            using var json = JsonDocument.Parse(raw);
            JsonElement root = json.RootElement;
            if (!HasFields(root, DocumentFields)) return false;
            JsonElement campaigns = root.GetProperty(nameof(NorseBerserkerSaveDocument.Campaigns));
            if (campaigns.ValueKind != JsonValueKind.Array) return false;
            foreach (JsonElement entry in campaigns.EnumerateArray())
            {
                if (!HasFields(entry, RecordFields)) return false;
            }
            var candidate = root.Deserialize<NorseBerserkerSaveDocument>(Options);
            if (candidate == null
                || candidate.Version is not (NorseBerserkerSaveDocument.LegacyVersion or NorseBerserkerSaveDocument.CurrentVersion)
                || candidate.Campaigns == null) return false;

            var slots = new HashSet<int>();
            var guids = new HashSet<Guid>();
            foreach (var record in candidate.Campaigns)
            {
                if (record == null || record.Slot < 0 || !slots.Add(record.Slot)
                    || !Guid.TryParse(record.Guid, out Guid guid) || guid == Guid.Empty || !guids.Add(guid)
                    || record.CabinLand < -1 || (record.HasCabinX && record.CabinLand < 0)
                    || record.HermitLand < -1 || record.LastReign < -1 || record.PreferredPlayer is < 0 or > 1
                    || !NorseBerserkerHermitLogic.IsValidPosition((int)record.Position)
                    || !float.IsFinite(record.CabinX) || Math.Abs(record.CabinX) > 50000f
                    || !float.IsFinite(record.HermitX) || Math.Abs(record.HermitX) > 50000f)
                    return false;
            }

            doc = candidate;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasFields(JsonElement obj, string[] fields)
    {
        if (obj.ValueKind != JsonValueKind.Object) return false;
        uint seen = 0;
        foreach (JsonProperty property in obj.EnumerateObject())
        {
            int index = Array.IndexOf(fields, property.Name);
            if (index < 0 || (seen & (1u << index)) != 0) return false;
            seen |= 1u << index;
        }
        return seen == (1u << fields.Length) - 1u;
    }

    internal static string Serialize(NorseBerserkerSaveDocument doc) => JsonSerializer.Serialize(doc, Options);
}

internal static class NorseBerserkerHermitLogic
{
    internal const int GreeceBerserkerCabinLand = 13;
    internal const float DefaultHermitGroundY = 0.875f;
    internal const float HermitGroundClearanceY = 0.05f;
    internal const float DefaultHermitLocalZ = 0.6f;
    internal const float CabinDoorExitOffsetX = 0.875f;

    internal static void ComputeHermitSpawnHeightAndDepth(bool hasGroundTopY, float groundTopY,
        float prefabLocalY, float prefabLocalZ, out float spawnY, out float spawnZ)
    {
        float baseY = hasGroundTopY && float.IsFinite(groundTopY) ? groundTopY
            : float.IsFinite(prefabLocalY) && prefabLocalY > 0f ? prefabLocalY : DefaultHermitGroundY;
        spawnY = baseY + HermitGroundClearanceY;
        spawnZ = float.IsFinite(prefabLocalZ) && prefabLocalZ > 0f ? prefabLocalZ : DefaultHermitLocalZ;
    }

    internal static bool IsEligibleBiome(int biomeIndex, int greeceBiomeIndex)
        => biomeIndex is 0 or 1 or 2 or 6 || (biomeIndex == 5 && biomeIndex == greeceBiomeIndex);

    internal static bool ShouldPlaceCabinOnLand(int biomeIndex, int greeceBiomeIndex, int land)
        => IsEligibleBiome(biomeIndex, greeceBiomeIndex) && land >= 0
            && (biomeIndex != 5 || land == GreeceBerserkerCabinLand);

#if KTC_GAME_248 || KTC_GAME_250
    internal static bool ShouldPlaceFirstEgyptCabin(int land, bool mountIslandsEnabled)
        => mountIslandsEnabled ? land == MountIslandSplitPolicy.EgyptPrimaryLand
            : land >= 0 && land < MountIslandSplitPolicy.EgyptPrimaryLand;

    internal static bool CanShowEgyptCabinIcon(NorseBerserkerCampaignRecord rec, bool mountIslandsEnabled)
        => rec?.CabinLand == MountIslandSplitPolicy.EgyptPrimaryLand
            || (mountIslandsEnabled && (rec == null || rec.CabinLand < 0));
#endif

    internal static bool IsCabinOnLand(NorseBerserkerCampaignRecord rec, int biomeIndex, int greeceBiomeIndex, int land)
    {
        if (rec == null || land < 0) return false;
        if (biomeIndex == 5 && biomeIndex == greeceBiomeIndex)
            return land == GreeceBerserkerCabinLand
                && (rec.CabinLand >= 0 || rec.Position != NorseBerserkerHermitPosition.GemLocked);
        return rec.CabinLand == land;
    }

    internal static bool ApplyLegacyV1Migration(NorseBerserkerCampaignRecord rec, int loadedVersion, int greeceBiomeIndex)
    {
        if (rec == null || rec.Position != NorseBerserkerHermitPosition.GemLocked) return false;
#if KTC_GAME_248 || KTC_GAME_250
        if (rec.BiomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex && rec.CabinLand >= 0) return false;
#endif
        if (rec.BiomeIndex == 5 && rec.BiomeIndex == greeceBiomeIndex)
        {
            bool wrongGreeceLand = rec.CabinLand >= 0 && rec.CabinLand != GreeceBerserkerCabinLand;
            bool legacyGreecePlacement = loadedVersion == NorseBerserkerSaveDocument.LegacyVersion
                && (rec.CabinLand >= 0 || rec.HasCabinX);
            if (!wrongGreeceLand && !legacyGreecePlacement) return false;
            rec.CabinLand = -1;
            rec.HasCabinX = false;
            rec.CabinX = 0f;
            return true;
        }

        if (loadedVersion != NorseBerserkerSaveDocument.LegacyVersion || !rec.HasCabinX) return false;
        rec.HasCabinX = false;
        rec.CabinX = 0f;
        return true;
    }

    internal static bool IsUnlockedForMapIcon(NorseBerserkerHermitPosition position)
        => position is NorseBerserkerHermitPosition.Roaming or NorseBerserkerHermitPosition.PickedUp
            or NorseBerserkerHermitPosition.Stolen or NorseBerserkerHermitPosition.Passenger;

    internal static bool IsValidCabinX(float cabinX, float groundMin, float groundMax)
        => float.IsFinite(cabinX) && float.IsFinite(groundMin) && float.IsFinite(groundMax)
            && groundMax - groundMin > 2f && cabinX >= groundMin + 1f && cabinX <= groundMax - 1f;

    internal static bool CanPayCabin(NorseBerserkerCampaignRecord rec, int currentLand, bool hasLiveHermitInScene)
        => rec != null && !hasLiveHermitInScene && rec.CabinLand == currentLand
            && (rec.Position is NorseBerserkerHermitPosition.GemLocked
                or NorseBerserkerHermitPosition.CoinLocked or NorseBerserkerHermitPosition.Stolen
                || (rec.Position == NorseBerserkerHermitPosition.Roaming && rec.HermitLand != currentLand));

    internal static bool CanPayCabin(NorseBerserkerCampaignRecord rec, int biomeIndex, int greeceBiomeIndex,
        int currentLand, bool hasLiveHermitInScene)
        => rec != null && !hasLiveHermitInScene && IsCabinOnLand(rec, biomeIndex, greeceBiomeIndex, currentLand)
            && (rec.Position is NorseBerserkerHermitPosition.GemLocked
                or NorseBerserkerHermitPosition.CoinLocked or NorseBerserkerHermitPosition.Stolen
                || (rec.Position == NorseBerserkerHermitPosition.Roaming && rec.HermitLand != currentLand));

    internal static bool ShouldUsePostLossCoinCost(NorseBerserkerCampaignRecord rec)
        => rec != null && rec.Position != NorseBerserkerHermitPosition.GemLocked;

    internal static bool ShouldSpawnHermitOnLoad(NorseBerserkerCampaignRecord rec, int currentLand, out bool mountOnPlayer)
    {
        mountOnPlayer = rec != null && rec.Position == NorseBerserkerHermitPosition.Passenger;
        return mountOnPlayer || (rec != null && rec.Position == NorseBerserkerHermitPosition.Roaming
            && rec.HermitLand == currentLand);
    }

    internal static bool ApplyReignAdvance(NorseBerserkerCampaignRecord rec, int currentReign)
    {
        if (rec == null || currentReign < 0) return false;
        if (rec.LastReign < 0)
        {
            rec.LastReign = currentReign;
            return false;
        }

        if (currentReign <= rec.LastReign) return false;
        rec.LastReign = currentReign;
        if (rec.Position != NorseBerserkerHermitPosition.GemLocked)
        {
            rec.Position = NorseBerserkerHermitPosition.CoinLocked;
            rec.HasHermitX = false;
            rec.HermitX = 0f;
        }
        return true;
    }

    internal static void ApplyCabinPaid(NorseBerserkerCampaignRecord rec, int currentLand, float spawnX)
    {
        rec.Position = NorseBerserkerHermitPosition.Roaming;
        rec.HermitLand = currentLand;
        rec.HermitX = spawnX;
        rec.HasHermitX = true;
    }

    internal static bool IsValidPosition(int position) => position is >= 0 and <= 5;

    internal static void ApplyNativeStatusTransition(NorseBerserkerCampaignRecord rec, int nativePositionInt,
        int player, int land, int currentLand)
    {
        if (rec == null || !IsValidPosition(nativePositionInt)) return;
        var position = (NorseBerserkerHermitPosition)nativePositionInt;
        if (position == NorseBerserkerHermitPosition.GemLocked && ShouldUsePostLossCoinCost(rec))
            position = NorseBerserkerHermitPosition.CoinLocked;

        rec.Position = position;
        if (player is 0 or 1) rec.PreferredPlayer = player;
        rec.HermitLand = land >= 0 ? land : currentLand;
        if (position is NorseBerserkerHermitPosition.Passenger or NorseBerserkerHermitPosition.Stolen
            or NorseBerserkerHermitPosition.CoinLocked)
            rec.HasHermitX = false;
    }

    internal static void ApplyBoatDeparture(NorseBerserkerCampaignRecord rec, bool carryingOrAboard, int preferredPlayer)
    {
        if (!carryingOrAboard) return;
        rec.Position = NorseBerserkerHermitPosition.Passenger;
        rec.PreferredPlayer = preferredPlayer == 1 ? 1 : 0;
        rec.HasHermitX = false;
    }

    internal static void ApplyStolenRecovery(NorseBerserkerCampaignRecord rec, int currentLand, float spawnX)
        => ApplyCabinPaid(rec, currentLand, spawnX);
}

internal static class StatusRedirectScope
{
    private const int Capacity = 16;
    [ThreadStatic] private static uint _mask;
    [ThreadStatic] private static int _depth;
    [ThreadStatic] private static int _overflow;

    internal static bool IsScoped => _depth > 0;
    internal static bool IsRedirecting => IsScoped && ((_mask >> (_depth - 1)) & 1u) != 0;

    internal static void Push(bool redirect)
    {
        if (_depth == Capacity)
        {
            _overflow++;
            return;
        }

        uint bit = 1u << _depth;
        _mask = redirect ? _mask | bit : _mask & ~bit;
        _depth++;
    }

    internal static void Pop()
    {
        if (_overflow != 0) _overflow--;
        else if (_depth != 0) _depth--;
    }
}
