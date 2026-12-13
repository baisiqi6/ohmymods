using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KingdomEnhancedMod;

// Pure native-Prefs payload. The native string is the only durable authority for
// HeavyShield gems and paid careers. A live receipt is not a persisted receipt.
internal static class HeavyShieldSaveSchema
{
    internal const string Key = "KEM.HeavyShield.Campaigns.v1";
    internal const int LegacyVersion = 1;
    internal const int DurabilityVersion = 2;
    internal const int FingerprintVersion = 3;
    internal const int FortyDurabilityVersion = 4;
    internal const int CampaignUnlockVersion = 5;
    internal const int Version = 6;
    internal const int MaxCampaigns = 32;
    internal const int MaxIslands = 128;
    internal const int MaxClaimsPerIsland = 4;
    internal const int MaxDocumentBytes = 256 * 1024;
    internal const int MaxNativeIdLength = 512;
    internal const int LegacyMaxDurability = 3;
    internal const int PreviousMaxDurability = 4;
    internal const int FortyMaxDurability = 40;
    internal const int MaxDurability = 90;
}

internal sealed class HeavyShieldSaveDocument
{
    public int Version { get; set; } = HeavyShieldSaveSchema.Version;
    public List<HeavyShieldSavedCampaign> Campaigns { get; set; } = new();
}

internal sealed class HeavyShieldSavedCampaign
{
    public int Slot { get; set; }
    public string Guid { get; set; }
    // Legacy v1–v5 wire fields. Version 6 stores these on each island.
    public string MoldReceipt { get; set; }
    public string LeftExtraReceipt { get; set; }
    public string RightExtraReceipt { get; set; }
    public List<HeavyShieldSavedIsland> Islands { get; set; } = new();
}

internal sealed class HeavyShieldSavedIsland
{
    public int Challenge { get; set; }
    public int Land { get; set; }
    public string SnapshotHash { get; set; }
    // V1/V2 hashes cover raw island JSON. V3 explicitly records which digest
    // each row carries so a legacy digest is never relabelled as canonical.
    public int HashKind { get; set; } = HeavyShieldSnapshotFingerprint.LegacyKind;
    public string MoldReceipt { get; set; }
    public string LeftExtraReceipt { get; set; }
    public string RightExtraReceipt { get; set; }
    public List<HeavyShieldSavedClaim> Claims { get; set; } = new();
}

internal enum HeavyShieldSavedClaimPhase : byte
{
    PaidTool = 1, Soldier = 2, PaidToolUnresolved = 3, SoldierUnresolved = 4
}

internal sealed class HeavyShieldSavedClaim
{
    public string Receipt { get; set; }
    public HeavyShieldQuota.Side Side { get; set; }
    public HeavyShieldSavedClaimPhase Phase { get; set; }
    // Empty native ID is allowed only for a quarantined claim; never for a
    // normally restored paid tool or soldier.
    public string NativeId { get; set; }
    private int _durability = HeavyShieldSaveSchema.MaxDurability;
    // Presence belongs to this freshly deserialized object, never native Prefs.
    // V1 omitted this field with a default of three; V2 must carry it explicitly.
    internal bool DurabilitySpecified { get; private set; }
    public int Durability
    {
        get => _durability;
        set { _durability = value; DurabilitySpecified = true; }
    }
    public bool PendingBreak { get; set; }
    public bool RetirementUnknown { get; set; }
}

internal enum HeavyShieldNativeKeyRead : byte
{
    Failed, ConfirmedMissing, Present
}

internal enum HeavyShieldSnapshotResolution : byte
{
    Unknown, ConfirmedFresh, Exact
}

internal static class HeavyShieldSaveCaptureGate
{
    internal static bool CanStage(bool normalReturn, bool sceneExactAtBegin,
        bool markerSeen, bool conflict, bool sameSceneAtEnd, bool exactIsland)
        => normalReturn && sceneExactAtBegin && markerSeen && !conflict
           && sameSceneAtEnd && exactIsland;
}

internal static class HeavyShieldKeyGate
{
    // Native CanPay may ask before Started. A never advertises a charge until
    // the first-key SetString/readback has succeeded in a prior TickBinding.
    internal static bool CanAdvertise(bool contextReady, bool keyReady)
        => contextReady && keyReady;
}

// Exact TryCreateOrFind scope mask. An inner ordinary row temporarily masks an
// outer paid row; exiting restores the prior proof. The native adapter uses this
// same core, so synthetic tests exercise the actual nesting rule.
internal sealed class HeavyShieldLoadRowMask
{
    internal sealed class Scope
    {
        internal Scope Previous;
        internal bool Owned;
        internal bool Closed;
    }

    private Scope _top;
    internal bool Active => _top != null && _top.Owned && !_top.Closed;
    internal Scope Begin()
    {
        var scope = new Scope { Previous = _top };
        _top = scope;
        return scope;
    }
    internal bool MarkOwned(Scope scope)
    {
        if (scope == null || scope.Closed || !ReferenceEquals(_top, scope)) return false;
        scope.Owned = true;
        return true;
    }
    internal void End(Scope scope)
    {
        if (scope == null || scope.Closed) return;
        scope.Closed = true;
        if (ReferenceEquals(_top, scope)) _top = scope.Previous;
    }
}

internal static class HeavyShieldSaveCodec
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string NewGuid() => Guid.NewGuid().ToString("D");

    internal static string SnapshotHash(string campaignGuid, int challenge, int land, string rawIslandJson)
    {
        if (!CanonicalGuid(campaignGuid, out _) || challenge < 0 || land < 0
            || string.IsNullOrEmpty(rawIslandJson)) return null;
        string material = campaignGuid + ":" + challenge + ":" + land + ":" + rawIslandJson;
#if NETSTANDARD2_1
        return MonoBclCompat.ToHexString(MonoBclCompat.HashSha256(Encoding.UTF8.GetBytes(material))).ToLowerInvariant();
#else
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material))).ToLowerInvariant();
#endif
    }

    // Missing is a trusted observation only after a successful native key read.
    // A known campaign/island record with an empty claim list still requires an
    // exact snapshot hash. Mismatch never becomes an empty fresh island.
    internal static HeavyShieldSnapshotResolution Resolve(
        HeavyShieldNativeKeyRead keyRead, HeavyShieldSaveDocument document,
        int slot, int challenge, int land, string snapshotHash,
        out HeavyShieldSavedCampaign campaign, out HeavyShieldSavedIsland island)
    {
        campaign = null;
        island = null;
        if (keyRead == HeavyShieldNativeKeyRead.Failed) return HeavyShieldSnapshotResolution.Unknown;
        if (keyRead == HeavyShieldNativeKeyRead.ConfirmedMissing)
            return document == null ? HeavyShieldSnapshotResolution.ConfirmedFresh : HeavyShieldSnapshotResolution.Unknown;
        if (keyRead != HeavyShieldNativeKeyRead.Present || document == null
            || !TryValidate(document, out _) || !ValidHash(snapshotHash))
            return HeavyShieldSnapshotResolution.Unknown;
        foreach (var row in document.Campaigns)
            if (row.Slot == slot) { campaign = row; break; }
        if (campaign == null) return HeavyShieldSnapshotResolution.Unknown;
        foreach (var row in campaign.Islands)
            if (row.Challenge == challenge && row.Land == land)
            { island = row; break; }
        if (island == null) return HeavyShieldSnapshotResolution.Unknown;
        return string.Equals(island.SnapshotHash, snapshotHash, StringComparison.Ordinal)
            ? HeavyShieldSnapshotResolution.Exact : HeavyShieldSnapshotResolution.Unknown;
    }

    internal static bool TryParse(string json, out HeavyShieldSaveDocument document, out string reason)
    {
        document = null;
        reason = null;
        if (string.IsNullOrWhiteSpace(json)) { reason = "empty"; return false; }
        if (Encoding.UTF8.GetByteCount(json) > HeavyShieldSaveSchema.MaxDocumentBytes)
        { reason = "size"; return false; }
        int sourceVersion = HeavyShieldSaveSchema.LegacyVersion;
        try
        {
            using var raw = JsonDocument.Parse(json);
            if (raw.RootElement.ValueKind != JsonValueKind.Object)
            { reason = "document"; return false; }
            if (raw.RootElement.TryGetProperty("version", out var version)
                && (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out sourceVersion)))
            { reason = "document"; return false; }
            if (sourceVersion < HeavyShieldSaveSchema.LegacyVersion
                || sourceVersion > HeavyShieldSaveSchema.Version)
            { reason = "document"; return false; }
            if (!ValidSourceHashKinds(raw.RootElement, sourceVersion))
            { reason = "hash-kind"; return false; }
            document = JsonSerializer.Deserialize<HeavyShieldSaveDocument>(json, Options);
            document.Version = sourceVersion;
            if (document.Campaigns != null)
                foreach (var campaign in document.Campaigns)
                    if (campaign?.Islands != null)
                        foreach (var island in campaign.Islands)
                            if (island?.Claims != null)
                                foreach (var claim in island.Claims)
                                    if (claim != null && !claim.DurabilitySpecified)
                                    {
                                        if (sourceVersion != HeavyShieldSaveSchema.LegacyVersion)
                                        { document = null; reason = "claim"; return false; }
                                        claim.Durability = HeavyShieldSaveSchema.LegacyMaxDurability;
                                    }
        }
        catch { document = null; reason = "json"; return false; }
        if (TryValidate(document, out reason))
        {
            // Validate against the source version before upgrading only this
            // isolated object. The caller still owns the original native string.
            foreach (var campaign in document.Campaigns)
                foreach (var island in campaign.Islands)
                    foreach (var claim in island.Claims)
                    {
                        // Historical quarantined flags remain verbatim. They are not
                        // permission to activate an inconsistent career at runtime.
                        if (!HeavyShieldDurabilityMigration.TryUpgrade(sourceVersion,
                            claim.Durability, claim.Durability == 0, out int upgraded))
                        { document = null; reason = "durability"; return false; }
                        claim.Durability = upgraded;
                    }
            if (sourceVersion < HeavyShieldSaveSchema.Version)
            {
                foreach (var campaign in document.Campaigns) MigrateCampaignReceipts(campaign);
                document.Version = HeavyShieldSaveSchema.Version;
                if (!TryValidate(document, out reason)) { document = null; return false; }
            }
            return true;
        }
        document = null;
        return false;
    }

    private static void MigrateCampaignReceipts(HeavyShieldSavedCampaign campaign)
    {
        // Source validation requires a mold and at least one island for any purchase.
        if (campaign.MoldReceipt == null) return;
        var primary = campaign.Islands[0];
        foreach (var island in campaign.Islands)
            if (island.Challenge < primary.Challenge
                || (island.Challenge == primary.Challenge && island.Land < primary.Land))
                primary = island;
        foreach (var island in campaign.Islands)
        {
            if (island == primary)
            {
                island.MoldReceipt = campaign.MoldReceipt;
                island.LeftExtraReceipt = campaign.LeftExtraReceipt;
                island.RightExtraReceipt = campaign.RightExtraReceipt;
                continue;
            }
            island.MoldReceipt = DeriveMigratedReceipt(campaign.Guid, island.Challenge,
                island.Land, "mold", campaign.MoldReceipt);
            if (campaign.LeftExtraReceipt != null)
                island.LeftExtraReceipt = DeriveMigratedReceipt(campaign.Guid, island.Challenge,
                    island.Land, "left-extra", campaign.LeftExtraReceipt);
            if (campaign.RightExtraReceipt != null)
                island.RightExtraReceipt = DeriveMigratedReceipt(campaign.Guid, island.Challenge,
                    island.Land, "right-extra", campaign.RightExtraReceipt);
        }
        campaign.MoldReceipt = campaign.LeftExtraReceipt = campaign.RightExtraReceipt = null;
    }

    internal static string DeriveMigratedReceipt(string campaignGuid, int challenge, int land,
        string kind, string legacyReceipt)
    {
        string material = "KEM.HeavyShield.v6.migrate:" + campaignGuid + ":"
            + challenge.ToString(CultureInfo.InvariantCulture) + ":"
            + land.ToString(CultureInfo.InvariantCulture) + ":" + kind + ":" + legacyReceipt;
#if NETSTANDARD2_1
        byte[] hash = MonoBclCompat.HashSha256(Encoding.UTF8.GetBytes(material));
#else
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(material));
#endif
        hash[6] = (byte)((hash[6] & 0x0f) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        return new Guid(BinaryPrimitives.ReadInt32BigEndian(hash),
            BinaryPrimitives.ReadInt16BigEndian(hash.AsSpan(4)),
            BinaryPrimitives.ReadInt16BigEndian(hash.AsSpan(6)),
            hash[8], hash[9], hash[10], hash[11], hash[12], hash[13], hash[14], hash[15]).ToString("D");
    }

    internal static bool TrySerialize(HeavyShieldSaveDocument document, out string json, out string reason)
    {
        json = null;
        if (!TryValidate(document, out reason)) return false;
        try
        {
            string serialized = JsonSerializer.Serialize(document, Options);
            if (Encoding.UTF8.GetByteCount(serialized) > HeavyShieldSaveSchema.MaxDocumentBytes)
            { reason = "size"; return false; }
            json = serialized;
            return true;
        }
        catch { reason = "serialize"; return false; }
    }

    // Native campaign pointers, captured before mutation, decide survivor
    // membership. Slots merely describe their current order; a new object at
    // an old slot has a new GUID and cannot inherit the deleted record.
    internal static bool TryReconcileStaged(HeavyShieldSaveDocument staged,
        IReadOnlyDictionary<string, int> survivors, out HeavyShieldSaveDocument result)
    {
        result = null;
        if (survivors == null || !TrySerialize(staged, out string json, out _)
            || !TryParse(json, out result, out _)) return false;
        result.Campaigns.RemoveAll(x => !survivors.ContainsKey(x.Guid));
        foreach (var row in result.Campaigns) row.Slot = survivors[row.Guid];
        if (TryValidate(result, out _)) return true;
        result = null;
        return false;
    }

    internal static bool TryValidate(HeavyShieldSaveDocument document, out string reason)
    {
        reason = null;
        if (document == null || document.Version < HeavyShieldSaveSchema.LegacyVersion
            || document.Version > HeavyShieldSaveSchema.Version
            || document.Campaigns == null || document.Campaigns.Count > HeavyShieldSaveSchema.MaxCampaigns)
        { reason = "document"; return false; }
        int maxDurability = document.Version switch
        {
            HeavyShieldSaveSchema.LegacyVersion => HeavyShieldSaveSchema.LegacyMaxDurability,
            HeavyShieldSaveSchema.DurabilityVersion or HeavyShieldSaveSchema.FingerprintVersion
                => HeavyShieldSaveSchema.PreviousMaxDurability,
            HeavyShieldSaveSchema.FortyDurabilityVersion => HeavyShieldSaveSchema.FortyMaxDurability,
            _ => HeavyShieldSaveSchema.MaxDurability,
        };
        var slots = new HashSet<int>();
        var campaigns = new HashSet<string>(StringComparer.Ordinal);
        var receipts = new HashSet<Guid>();
        bool legacyEntitlements = document.Version <= HeavyShieldSaveSchema.CampaignUnlockVersion;
        foreach (var campaign in document.Campaigns)
        {
            if (campaign == null || campaign.Slot < 0 || !slots.Add(campaign.Slot)
                || !CanonicalGuid(campaign.Guid, out _) || !campaigns.Add(campaign.Guid)
                || campaign.Islands == null || campaign.Islands.Count > HeavyShieldSaveSchema.MaxIslands)
            { reason = "campaign"; return false; }
            bool campaignPaid = campaign.MoldReceipt != null || campaign.LeftExtraReceipt != null
                || campaign.RightExtraReceipt != null;
            if (campaignPaid && (!legacyEntitlements || campaign.Islands.Count == 0
                || !ValidEntitlements(campaign.MoldReceipt, campaign.LeftExtraReceipt,
                    campaign.RightExtraReceipt, receipts)))
            { reason = "entitlement"; return false; }
            var islands = new HashSet<(int, int)>();
            foreach (var island in campaign.Islands)
            {
                if (island == null || island.Challenge < 0 || island.Land < 0
                    || !islands.Add((island.Challenge, island.Land))
                    || (island.HashKind != HeavyShieldSnapshotFingerprint.LegacyKind
                        && island.HashKind != HeavyShieldSnapshotFingerprint.CanonicalKind)
                    || (document.Version < HeavyShieldSaveSchema.FingerprintVersion
                        && island.HashKind != HeavyShieldSnapshotFingerprint.LegacyKind)
                    || !ValidHash(island.SnapshotHash) || island.Claims == null
                    || island.Claims.Count > HeavyShieldSaveSchema.MaxClaimsPerIsland)
                { reason = "island"; return false; }
                string moldReceipt = island.MoldReceipt;
                string leftExtraReceipt = island.LeftExtraReceipt;
                string rightExtraReceipt = island.RightExtraReceipt;
                if (legacyEntitlements)
                {
                    if (moldReceipt != null || leftExtraReceipt != null || rightExtraReceipt != null)
                    { reason = "entitlement"; return false; }
                    moldReceipt = campaign.MoldReceipt;
                    leftExtraReceipt = campaign.LeftExtraReceipt;
                    rightExtraReceipt = campaign.RightExtraReceipt;
                }
                else if (!ValidEntitlements(moldReceipt, leftExtraReceipt, rightExtraReceipt, receipts))
                { reason = "entitlement"; return false; }
                int left = 0, right = 0, shop = 0;
                foreach (var claim in island.Claims)
                {
                    if (claim == null || !CanonicalGuid(claim.Receipt, out var receipt)
                        || !receipts.Add(receipt) || claim.Side > HeavyShieldQuota.Side.Right
                        || claim.Phase < HeavyShieldSavedClaimPhase.PaidTool
                        || claim.Phase > HeavyShieldSavedClaimPhase.SoldierUnresolved
                        || claim.Durability < 0 || claim.Durability > maxDurability
                        || claim.NativeId == null || claim.NativeId.Length > HeavyShieldSaveSchema.MaxNativeIdLength
                        || ((claim.Phase == HeavyShieldSavedClaimPhase.PaidTool
                             || claim.Phase == HeavyShieldSavedClaimPhase.Soldier)
                            && claim.NativeId.Length == 0))
                    { reason = "claim"; return false; }
                    if (claim.Side == HeavyShieldQuota.Side.Left) left++; else right++;
                    if (claim.Phase == HeavyShieldSavedClaimPhase.PaidTool
                        || claim.Phase == HeavyShieldSavedClaimPhase.PaidToolUnresolved) shop++;
                }
                if (left > (leftExtraReceipt == null ? 1 : 2)
                    || right > (rightExtraReceipt == null ? 1 : 2)
                    || shop > 1 || (island.Claims.Count > 0 && moldReceipt == null))
                { reason = "quota"; return false; }
            }
        }
        return true;
    }

    private static bool ValidSourceHashKinds(JsonElement root, int version)
    {
        if (!root.TryGetProperty("campaigns", out var campaigns)
            || campaigns.ValueKind != JsonValueKind.Array) return false;
        foreach (var campaign in campaigns.EnumerateArray())
        {
            if (campaign.ValueKind != JsonValueKind.Object
                || !campaign.TryGetProperty("islands", out var islands)
                || islands.ValueKind != JsonValueKind.Array) return false;
            foreach (var island in islands.EnumerateArray())
            {
                if (island.ValueKind != JsonValueKind.Object) return false;
                bool present = island.TryGetProperty("hashKind", out var kind);
                int kindCount = 0;
                foreach (var property in island.EnumerateObject())
                    if (property.Name == "hashKind") kindCount++;
                if (kindCount > 1) return false;
                if (!present)
                {
                    if (version >= HeavyShieldSaveSchema.FingerprintVersion) return false;
                    continue;
                }
                if (kind.ValueKind != JsonValueKind.Number || !kind.TryGetInt32(out int value)
                    || (value != HeavyShieldSnapshotFingerprint.LegacyKind
                        && value != HeavyShieldSnapshotFingerprint.CanonicalKind)
                    || (version < HeavyShieldSaveSchema.FingerprintVersion
                        && value != HeavyShieldSnapshotFingerprint.LegacyKind)) return false;
            }
        }
        return true;
    }

    private static bool ValidEntitlements(string mold, string leftExtra, string rightExtra, HashSet<Guid> seen)
        => (mold != null || (leftExtra == null && rightExtra == null))
           && OptionalReceipt(mold, seen) && OptionalReceipt(leftExtra, seen)
           && OptionalReceipt(rightExtra, seen);

    private static bool OptionalReceipt(string value, HashSet<Guid> seen)
        => value == null || (CanonicalGuid(value, out var receipt) && receipt != Guid.Empty && seen.Add(receipt));

    private static bool CanonicalGuid(string value, out Guid guid)
        => Guid.TryParseExact(value, "D", out guid)
           && value == guid.ToString("D");

    private static bool ValidHash(string value)
    {
        if (value == null || value.Length != 64) return false;
        foreach (char c in value)
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
        return true;
    }
}
