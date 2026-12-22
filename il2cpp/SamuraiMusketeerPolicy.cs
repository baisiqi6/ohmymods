using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace KingdomEnhancedMod;

internal static class SamuraiMusketeerPolicy
{
    internal const int SamuraiStyleIndex = 2;
    internal const int MaxPerKnight = 2;
    internal const float RangeMultiplier = 0.75f;
    internal const int MaxTargetsPerShot = 3;
    internal const int PelletCount = 5;
    private static readonly float[] Angles = { -5.5f, -2.5f, 0f, 2.5f, 5.5f };
    private static readonly float[] RangeFactors = { 0.92f, 0.96f, 1f, 0.96f, 0.92f };
    internal static ReadOnlySpan<float> PelletAngles => Angles;
    internal static ReadOnlySpan<float> PelletRangeFactors => RangeFactors;
    internal const float ShotCycleSeconds = 2.80f;
    internal const float PrepSeconds = 0.20f;
    internal const float IntervalSeconds = 0.10f;
    internal const float CooldownBaseSeconds = 2.50f;
    internal const float SamuraiSlot0Distance = 0.75f;
    internal const float SamuraiSlot1Distance = 1.35f;
    internal const float OrdinaryBaseDistance = 2.10f;
    internal const float OrdinarySlotSpacing = 0.55f;

    internal static int ComputeBandDamage(float distance, float maxRange)
    {
        if (!float.IsFinite(distance) || !float.IsFinite(maxRange) ||
            distance < 0f || !(maxRange > 0f) || distance > maxRange) return 0;
        if (distance <= maxRange / 3f) return 5;
        return distance <= maxRange / 3f * 2f ? 3 : 1;
    }

    internal static float ComputeDesiredFollowDistance(bool isSamuraiMusketeer, int slotIndex,
        bool squadHasSamuraiMusketeers, float nativeDistance)
    {
        if (isSamuraiMusketeer) return slotIndex == 0 ? SamuraiSlot0Distance : SamuraiSlot1Distance;
        return squadHasSamuraiMusketeers ? OrdinaryBaseDistance + OrdinarySlotSpacing * slotIndex : nativeDistance;
    }

    internal static int ComputeEffectiveMaxArchers(int baseMaxArchers, int boundSamuraiCount)
        => baseMaxArchers + Math.Clamp(boundSamuraiCount, 0, MaxPerKnight);

    internal static bool TryComputeNightWallOffset(float knightX, float facing, float wallSign, float wallX,
        float pullback, float ceiling, float originalOffset, out float adjustedOffset)
    {
        adjustedOffset = originalOffset;
        if (!float.IsFinite(knightX) || !float.IsFinite(facing) || MathF.Abs(facing) < 0.01f
            || (wallSign != 1f && wallSign != -1f) || !float.IsFinite(wallX)
            || !float.IsFinite(pullback) || pullback <= 0f || !float.IsFinite(ceiling) || ceiling < pullback
            || !float.IsFinite(originalOffset)) return false;

        float spacing = MathF.Max(0f, MathF.Abs(originalOffset) - SamuraiSlot0Distance);
        float frontMin = MathF.Max(1.5f, pullback - 1.5f);
        float frontMax = MathF.Max(frontMin, ceiling - 1.5f);
        float slot0Depth = (wallX - knightX) * wallSign + SamuraiSlot0Distance * MathF.Abs(facing);
        float targetDepth = Math.Clamp(slot0Depth, frontMin, frontMax) + spacing;
        adjustedOffset = (wallX - wallSign * targetDepth - knightX) / facing;
        return float.IsFinite(adjustedOffset);
    }

    internal static bool ShouldRetainBinding(bool featureEnabled, bool knightLive, bool knightActive,
        bool knightIsKnightTag, bool knightDead, bool knightInert, int knightStyle, bool archerLive,
        bool archerIsMusketeerUnit, bool archerDead)
        => featureEnabled && knightLive && knightActive && knightIsKnightTag && !knightDead && !knightInert
            && knightStyle == SamuraiStyleIndex && archerLive && archerIsMusketeerUnit && !archerDead;

    internal readonly record struct Recruit<T>(T Unit, float X, int StableId, bool IsFree);

    internal static IEnumerable<T> SelectNearestFreeMusketeers<T>(IEnumerable<Recruit<T>> candidates,
        float knightX, int needed)
        => candidates.Where(c => c.IsFree && float.IsFinite(c.X) && float.IsFinite(knightX))
            .OrderBy(c => Math.Abs((double)c.X - knightX)).ThenBy(c => c.StableId)
            .Take(Math.Clamp(needed, 0, MaxPerKnight)).Select(c => c.Unit);
}

internal sealed record SamuraiMusketeerCarriedSquad(int KnightOrdinal, Guid KnightIdentity, int[] ArcherOrdinals);
internal sealed record SamuraiMusketeerVoyageRecord(string File, int Campaign, int Challenge, int OriginLand,
    int[] KnightCoins, int ArcherCount, SamuraiMusketeerCarriedSquad[] Squads);

internal static class SamuraiMusketeerVoyageCodec
{
    internal const int MaxCarriedKnights = 16;
    internal const int MaxCarriedArchers = 256;
    internal const int MaxJsonLength = 8192;

    internal static bool IsValid(SamuraiMusketeerVoyageRecord record)
    {
        if (record == null || string.IsNullOrWhiteSpace(record.File) || record.File.Length > 512
            || record.File.Any(char.IsControl) || record.File is "." or ".."
            || record.File.IndexOfAny(new[] { '/', '\\', ':' }) >= 0
            || record.Campaign < 0 || record.Challenge < 0 || record.OriginLand < 0
            || record.KnightCoins is not { Length: > 0 and <= MaxCarriedKnights } || record.KnightCoins.Any(coin => coin < 0)
            || record.ArcherCount is < 1 or > MaxCarriedArchers
            || record.Squads is not { Length: > 0 } || record.Squads.Length > record.KnightCoins.Length) return false;

        var knights = new HashSet<int>();
        var archers = new HashSet<int>();
        foreach (var squad in record.Squads)
        {
            if (squad == null || (uint)squad.KnightOrdinal >= record.KnightCoins.Length
                || !knights.Add(squad.KnightOrdinal) || squad.KnightIdentity == Guid.Empty
                || squad.ArcherOrdinals is not { Length: > 0 and <= SamuraiMusketeerPolicy.MaxPerKnight }) return false;
            foreach (int ordinal in squad.ArcherOrdinals)
                if ((uint)ordinal >= record.ArcherCount || !archers.Add(ordinal)) return false;
        }
        return true;
    }

    internal static bool TryMatchCarryForward(SamuraiMusketeerVoyageRecord record, int currentLand,
        IReadOnlyList<int> spawnedKnightCoins, int spawnedArcherCount)
        => IsValid(record) && currentLand >= 0 && currentLand != record.OriginLand
            && spawnedArcherCount == record.ArcherCount && spawnedKnightCoins != null
            && record.KnightCoins.SequenceEqual(spawnedKnightCoins);

    internal static string Encode(SamuraiMusketeerVoyageRecord record)
        => IsValid(record) ? JsonSerializer.Serialize(record) : null;

    internal static bool TryDecode(string json, out SamuraiMusketeerVoyageRecord record)
    {
        record = null;
        if (string.IsNullOrEmpty(json) || json.Length > MaxJsonLength) return false;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty(nameof(SamuraiMusketeerVoyageRecord.Campaign), out _)
                || !root.TryGetProperty(nameof(SamuraiMusketeerVoyageRecord.Challenge), out _)
                || !root.TryGetProperty(nameof(SamuraiMusketeerVoyageRecord.OriginLand), out _)) return false;
            if (!root.TryGetProperty(nameof(SamuraiMusketeerVoyageRecord.Squads), out var squads)
                || squads.ValueKind != JsonValueKind.Array) return false;
            foreach (var squad in squads.EnumerateArray())
                if (squad.ValueKind != JsonValueKind.Object
                    || !squad.TryGetProperty(nameof(SamuraiMusketeerCarriedSquad.KnightOrdinal), out _)) return false;
            var decoded = root.Deserialize<SamuraiMusketeerVoyageRecord>();
            if (!IsValid(decoded)) return false;
            record = decoded;
            return true;
        }
        catch (JsonException) { return false; }
    }
}
