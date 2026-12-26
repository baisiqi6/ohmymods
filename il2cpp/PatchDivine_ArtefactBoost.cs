using System;
using System.Collections.Generic;
#if (BIE || ANDROID) && !ARTEFACT_BOOST_POLICY_ONLY
using HarmonyLib;
#endif

namespace KingdomEnhancedMod;

internal static class ArtefactBoostPolicy
{
    internal static readonly int[] ThorStrikes = { 6, 10, 15, 20, 25 };
    internal static readonly int[] ArtemisArrows = { 6, 12, 18, 24, 30, 36 };

    internal static int SanitizeThorStrikes(int count) => Nearest(count, ThorStrikes);
    internal static int SanitizeArtemisArrows(int count) => Nearest(count, ArtemisArrows);

    private static int Nearest(int count, int[] options)
    {
        count = Math.Clamp(count, options[0], options[options.Length - 1]);
        int best = options[0];
        foreach (int option in options)
            if (Math.Abs(count - option) < Math.Abs(count - best)) best = option;
        return best;
    }

    internal readonly record struct ThorFields(int Count, float Min, float Max);

    internal static ThorFields ResolveThor(ThorFields native, bool enabled, int requested, out int requiredPoolCapacity)
    {
        int count = SanitizeThorStrikes(requested);
        requiredPoolCapacity = 0;
        if (!enabled || count <= 6) return native;

        requiredPoolCapacity = count + 4;
        if (!float.IsFinite(native.Min) || !float.IsFinite(native.Max) || native.Min <= 0f || native.Max < native.Min)
            return native with { Count = count };

        float avg = (native.Min + native.Max) * 0.5f;
        float scale = Math.Min(1f, 4f / (count * avg));
        float min = Math.Max(0.10f, Math.Max(3f / count, native.Min * scale));
        float maxCeiling = Math.Max(min, 5f / count);
        float maxFloor = Math.Max(min, Math.Min(native.Max, 0.20f));
        float max = Math.Clamp(native.Max * scale, maxFloor, maxCeiling);
        return new ThorFields(count, min, max);
    }

    internal static int ResolveArtemis(int native, bool enabled, int requested, out int requiredPoolCapacity)
    {
        int count = SanitizeArtemisArrows(requested);
        requiredPoolCapacity = enabled && count > 6 ? count + 4 : 0;
        return requiredPoolCapacity > 0 ? count : native;
    }

    internal static int ResolvePoolCapacity(int capacity, int required)
        => capacity > 0 && capacity < required ? required : capacity;

    internal static string FormatCount(int count) => count == 6 ? "原版 (6)" : count.ToString();
}

internal sealed class ArtefactBoostTracker
{
    private readonly record struct Record<T>(T Native, T LastApplied);

    private readonly Dictionary<int, Record<ArtefactBoostPolicy.ThorFields>> _thor = new();
    private readonly Dictionary<int, Record<int>> _artemis = new();

    internal ArtefactBoostPolicy.ThorFields ApplyThor(int id, ArtefactBoostPolicy.ThorFields current,
        bool enabled, int requested, out int requiredPoolCapacity)
    {
        if (!_thor.TryGetValue(id, out var record) || current != record.LastApplied)
            record = new(current, current);
        var target = ArtefactBoostPolicy.ResolveThor(record.Native, enabled, requested, out requiredPoolCapacity);
        _thor[id] = new(record.Native, target);
        return target;
    }

    internal int ApplyArtemis(int id, int current, bool enabled, int requested, out int requiredPoolCapacity)
    {
        if (!_artemis.TryGetValue(id, out var record) || current != record.LastApplied)
            record = new(current, current);
        int target = ArtefactBoostPolicy.ResolveArtemis(record.Native, enabled, requested, out requiredPoolCapacity);
        _artemis[id] = new(record.Native, target);
        return target;
    }
}

#if (BIE || ANDROID) && !ARTEFACT_BOOST_POLICY_ONLY
[HarmonyPatch]
internal static class PatchDivine_ArtefactBoost
{
    private static readonly ArtefactBoostTracker Tracker = new();

    private static void EnsureCapacity(UnityEngine.Component prefab, int required)
    {
        if (required <= 0 || prefab == null) return;
        var resolved = BiomeData.GetAssetSwap(prefab.gameObject);
        if (resolved == null) resolved = prefab.gameObject;
        Pool pool = Pool.GetPoolFromPrefabAsset(resolved);
        if (pool == null) return;
        int capacity = pool.capacity;
        int target = ArtefactBoostPolicy.ResolvePoolCapacity(capacity, required);
        if (target != capacity) pool.capacity = target;
    }

    private static void ApplyProfile(ItemOfPower item)
    {
        if (item == null) return;
        bool enabled = ModConfig.Enabled.Value && ModConfig.ArtefactBoostEnabled.Value;
#if IL2CPP
        var thor = item.TryCast<ThorItem>();
        var artemis = item.TryCast<ArtemisBow>();
#else
        var thor = item as ThorItem;
        var artemis = item as ArtemisBow;
#endif
        if (thor != null)
        {
            var range = thor._secondsBetweenStrikesRange;
            var target = Tracker.ApplyThor(item.GetInstanceID(),
                new ArtefactBoostPolicy.ThorFields(thor._numberOfLightningStrikes, range.min, range.max),
                enabled, ModConfig.ThorLightningStrikeCount.Value, out int capacity);
            thor._numberOfLightningStrikes = target.Count;
            thor._secondsBetweenStrikesRange = new FloatRange(target.Min, target.Max);
            EnsureCapacity(thor._lightningStrikePrefab, capacity);
        }
        else if (artemis != null)
        {
            artemis._arrowsToFire = Tracker.ApplyArtemis(item.GetInstanceID(), artemis._arrowsToFire,
                enabled, ModConfig.ArtemisBowArrowCount.Value, out int capacity);
            EnsureCapacity(artemis._arrowPrefab, capacity);
        }
    }

    internal static void OnSettingsChanged(object sender, EventArgs e)
    {
        try
        {
            foreach (ItemOfPower item in UnityEngine.Object.FindObjectsOfType<ItemOfPower>())
                ApplyProfile(item);
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[ArtefactBoost] Refresh failed: " + error.Message);
        }
    }

    [HarmonyPatch(typeof(ItemOfPower), nameof(ItemOfPower.OnEnable))]
    [HarmonyPostfix]
    private static void OnEnablePostfix(ItemOfPower __instance)
    {
        try { ApplyProfile(__instance); }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[ArtefactBoost] OnEnable failed: " + error.Message);
        }
    }

    [HarmonyPatch(typeof(ItemOfPower), nameof(ItemOfPower.TriggerItemAbility))]
    [HarmonyPrefix]
    private static void TriggerItemAbilityPrefix(ItemOfPower __instance)
    {
        try { ApplyProfile(__instance); }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[ArtefactBoost] Trigger failed: " + error.Message);
        }
    }
}
#endif
