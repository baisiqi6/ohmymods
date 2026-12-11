using System;
using System.Collections.Generic;
#if BIE || ANDROID
using HarmonyLib;
#endif

namespace KingdomEnhancedMod;

internal static class OtherArtefactCooldownPolicy
{
    internal const float MinCooldownMultiplier = 0.2f;
    internal const float MaxCooldownMultiplier = 1f;

    // Numeric IDs also cover DLC items whose enum members are absent from older interop assemblies.
    internal static bool IsEligibleItemType(int itemType) => itemType is 1 or 2 or 5 or 7 or 8 or 9 or 10;

    internal static float NormalizeCooldownMultiplier(float raw)
        => float.IsFinite(raw) ? Math.Clamp(raw, MinCooldownMultiplier, MaxCooldownMultiplier) : 1f;

    internal static float ComputeEffectiveCooldown(float nativeCooldown, bool modEnabled, float multiplier)
    {
        if (!float.IsFinite(nativeCooldown) || nativeCooldown <= 0f) return nativeCooldown;
        return modEnabled ? nativeCooldown * NormalizeCooldownMultiplier(multiplier) : nativeCooldown;
    }
}

internal sealed class OtherArtefactCooldownTracker
{
    private const float FieldEpsilon = 1e-4f;
    private readonly object _lock = new();
    // Item fields retain their last applied value across unequip and re-equip.
    private readonly Dictionary<int, Record> _records = new();

    private readonly record struct Record(float Native, float LastApplied);

    internal bool ComputeTarget(int instanceId, float currentCooldown, bool modEnabled, float multiplier,
        out float targetCooldown)
    {
        targetCooldown = currentCooldown;
        if (!float.IsFinite(currentCooldown) || currentCooldown <= 0f) return false;

        lock (_lock)
        {
            if (!_records.TryGetValue(instanceId, out Record record)
                || MathF.Abs(currentCooldown - record.LastApplied) > FieldEpsilon)
                record = new Record(currentCooldown, currentCooldown);

            targetCooldown = OtherArtefactCooldownPolicy.ComputeEffectiveCooldown(record.Native, modEnabled, multiplier);
            _records[instanceId] = new Record(record.Native, targetCooldown);
            return true;
        }
    }
}

#if BIE || ANDROID
[HarmonyPatch]
internal static class PatchDivine_OtherArtefactCooldown
{
    private static readonly OtherArtefactCooldownTracker Tracker = new();

    private static void ApplyProfile(ItemOfPower item)
    {
        if (item == null || !OtherArtefactCooldownPolicy.IsEligibleItemType((int)item.itemType)) return;

        if (Tracker.ComputeTarget(item.GetInstanceID(), item._itemCooldown, ModConfig.Enabled.Value,
                ModConfig.OtherArtefactCooldownMultiplier.Value, out float target))
            item._itemCooldown = target;
    }

    internal static void OnCooldownSettingsChanged(object sender, EventArgs e)
    {
        try
        {
            foreach (ItemOfPower item in UnityEngine.Object.FindObjectsOfType<ItemOfPower>())
                ApplyProfile(item);
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                "[OtherArtefactCooldown] Could not refresh equipped artefacts: " + error.Message);
        }
    }

    [HarmonyPatch(typeof(ItemOfPower), nameof(ItemOfPower.OnEnable))]
    [HarmonyPostfix]
    private static void OnEnablePostfix(ItemOfPower __instance)
    {
        try { ApplyProfile(__instance); }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                "[OtherArtefactCooldown] OnEnable cooldown sync failed: " + error.Message);
        }
    }

    [HarmonyPatch(typeof(ItemOfPower), nameof(ItemOfPower.TriggerItemAbility))]
    [HarmonyPrefix]
    private static void TriggerItemAbilityPrefix(ItemOfPower __instance)
    {
        try { ApplyProfile(__instance); }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                "[OtherArtefactCooldown] Trigger cooldown sync failed: " + error.Message);
        }
    }
}
#endif
