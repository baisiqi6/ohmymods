using System;
using System.Collections.Generic;
using System.Text.Json;

namespace KingdomEnhancedMod;

internal struct PalaceCloudProgress
{
    public int WestSteps { get; set; }
    public int EastSteps { get; set; }
    public int WestPaid { get; set; }
    public int EastPaid { get; set; }

    internal void Sanitize()
    {
        WestSteps = Math.Clamp(WestSteps, 0, PalaceCloudExpansionPolicy.MaxStepsPerSide);
        EastSteps = Math.Clamp(EastSteps, 0, PalaceCloudExpansionPolicy.MaxStepsPerSide);
        WestPaid = ClampPaid(WestSteps, WestPaid);
        EastPaid = ClampPaid(EastSteps, EastPaid);
    }

    private static int ClampPaid(int steps, int paid)
        => steps == PalaceCloudExpansionPolicy.MaxStepsPerSide ? 0
            : Math.Clamp(paid, 0, PalaceCloudExpansionPolicy.StepCosts[steps] - 1);
}

internal static class PalaceCloudExpansionPolicy
{
    internal const int MaxStepsPerSide = 5;
    internal static readonly float[] Edges =
        { -200f, -158.50f, -125.16f, -91.72f, -58.50f, -20f, 17.44f, 58.50f, 91.75f, 126.38f, 158.50f, 200f };
    internal static readonly int[] StepCosts = { 15, 25, 40, 60, 80 };
    private static readonly string[] WestNames = { "礼仪御街", "官驿邮传坊", "市井食肆坊", "漕运码头", "西渡商市" };
    private static readonly string[] EastNames = { "梨园荷塘", "虹桥水市", "井坊民居", "花木书斋", "皇家书院唐塔" };

    internal static float WestUnlockedMinX(PalaceCloudProgress p)
    {
        p.Sanitize();
        return Edges[5 - p.WestSteps];
    }

    internal static float EastUnlockedMaxX(PalaceCloudProgress p)
    {
        p.Sanitize();
        return Edges[6 + p.EastSteps];
    }

    internal static bool IsDistrictUnlocked(PalaceCloudProgress p, int district)
    {
        p.Sanitize();
        return district >= 6 - p.WestSteps && district <= 6 + p.EastSteps;
    }

    internal static bool IsRelativeXUnlocked(PalaceCloudProgress p, float relX)
        => relX >= WestUnlockedMinX(p) - 0.5f && relX <= EastUnlockedMaxX(p) + 0.5f;

    internal static bool TryGetStele(PalaceCloudProgress p, int side, out int nextDistrict,
        out string districtName, out int cost, out int paid, out float steleRelX)
    {
        p.Sanitize();
        nextDistrict = cost = paid = 0;
        districtName = "";
        steleRelX = 0f;
        int steps = side < 0 ? p.WestSteps : p.EastSteps;
        if (side == 0 || steps == MaxStepsPerSide) return false;
        nextDistrict = side < 0 ? 5 - steps : 7 + steps;
        districtName = side < 0 ? WestNames[steps] : EastNames[steps];
        cost = StepCosts[steps];
        paid = side < 0 ? p.WestPaid : p.EastPaid;
        steleRelX = side < 0 ? WestUnlockedMinX(p) + 1.5f : EastUnlockedMaxX(p) - 1.5f;
        return true;
    }

    internal static bool ApplyPayment(ref PalaceCloudProgress p, int side, int availableCoins,
        out int charged, out bool unlocked, out int unlockedDistrict,
        out float oldBoundaryRelX, out float newBoundaryRelX)
    {
        charged = unlockedDistrict = 0;
        unlocked = false;
        oldBoundaryRelX = newBoundaryRelX = 0f;
        if (availableCoins <= 0 || !TryGetStele(p, side, out int district, out _, out int cost, out int paid, out _))
            return false;

        p.Sanitize();
        oldBoundaryRelX = side < 0 ? WestUnlockedMinX(p) : EastUnlockedMaxX(p);
        charged = Math.Min(availableCoins, cost - paid);
        paid += charged;
        unlocked = paid == cost;
        if (side < 0)
        {
            p.WestPaid = unlocked ? 0 : paid;
            if (unlocked) p.WestSteps++;
        }
        else
        {
            p.EastPaid = unlocked ? 0 : paid;
            if (unlocked) p.EastSteps++;
        }
        if (unlocked) unlockedDistrict = district;
        newBoundaryRelX = side < 0 ? WestUnlockedMinX(p) : EastUnlockedMaxX(p);
        return true;
    }

    internal static bool ShouldBlockWalk(PalaceCloudProgress p, float relX, int moveDir)
    {
        p.Sanitize();
        return (p.WestSteps < MaxStepsPerSide && moveDir < 0 && relX <= WestUnlockedMinX(p) + 0.65f)
            || (p.EastSteps < MaxStepsPerSide && moveDir > 0 && relX >= EastUnlockedMaxX(p) - 0.65f);
    }

    internal static float ComputeDissolveProgress(double elapsed, double startElapsed, float durationSeconds = 1.8f)
    {
        if (!double.IsFinite(elapsed) || !double.IsFinite(startElapsed)) return 1f;
        if (elapsed <= startElapsed) return 0f;
        if (!float.IsFinite(durationSeconds) || durationSeconds <= 0f) return 1f;
        float t = (float)Math.Clamp((elapsed - startElapsed) / durationSeconds, 0d, 1d);
        return t * t * (3f - 2f * t);
    }
}

// Flat GUID -> progress object. Insertion order records the oldest updated campaign first.
internal sealed class PalaceCloudStoreDocument
{
    internal const string Key = "KEM.Palace.CloudExpansion.v1";
    internal const int MaxCampaigns = 32;
    internal const int MaxChars = 8192;
    private readonly List<KeyValuePair<string, PalaceCloudProgress>> _entries = new();

    internal PalaceCloudProgress GetOrDefault(string guid)
    {
        foreach (var entry in _entries)
            if (string.Equals(entry.Key, guid, StringComparison.Ordinal)) return entry.Value;
        return default;
    }

    internal void Set(string guid, PalaceCloudProgress progress)
    {
        if (!ValidGuid(guid)) throw new ArgumentException("Invalid campaign GUID", nameof(guid));
        progress.Sanitize();
        _entries.RemoveAll(entry => string.Equals(entry.Key, guid, StringComparison.Ordinal));
        _entries.Add(new KeyValuePair<string, PalaceCloudProgress>(guid, progress));
        if (_entries.Count > MaxCampaigns) _entries.RemoveAt(0);
    }

    internal string Encode()
    {
        var values = new Dictionary<string, PalaceCloudProgress>(StringComparer.Ordinal);
        foreach (var entry in _entries) values.Add(entry.Key, entry.Value);
        string json = JsonSerializer.Serialize(values);
        if (json.Length > MaxChars) throw new InvalidOperationException("Cloud expansion document too large");
        return json;
    }

    internal static bool TryDecode(string json, out PalaceCloudStoreDocument document)
    {
        document = null;
        if (string.IsNullOrEmpty(json) || json.Length > MaxChars) return false;
        try
        {
            using var parsed = JsonDocument.Parse(json);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object) return false;
            var decoded = new PalaceCloudStoreDocument();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in parsed.RootElement.EnumerateObject())
            {
                if (!ValidGuid(entry.Name) || !seen.Add(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object)
                    return false;
                var fields = new HashSet<string>(StringComparer.Ordinal);
                var progress = new PalaceCloudProgress();
                foreach (var field in entry.Value.EnumerateObject())
                {
                    if (!fields.Add(field.Name) || field.Value.ValueKind != JsonValueKind.Number
                        || !field.Value.TryGetInt32(out int value)) return false;
                    switch (field.Name)
                    {
                        case nameof(PalaceCloudProgress.WestSteps): progress.WestSteps = value; break;
                        case nameof(PalaceCloudProgress.EastSteps): progress.EastSteps = value; break;
                        case nameof(PalaceCloudProgress.WestPaid): progress.WestPaid = value; break;
                        case nameof(PalaceCloudProgress.EastPaid): progress.EastPaid = value; break;
                        default: return false;
                    }
                }
                if (fields.Count != 4) return false;
                decoded.Set(entry.Name, progress);
            }
            document = decoded;
            return true;
        }
        catch (JsonException) { return false; }
    }

    private static bool ValidGuid(string guid)
        => guid?.Length == 36 && Guid.TryParseExact(guid, "D", out Guid id) && id != Guid.Empty;
}
