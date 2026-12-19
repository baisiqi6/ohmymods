using System;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

[HarmonyPatch(typeof(Damageable))]
internal static class PatchWorld_EnemyHealth
{
    private static readonly EnemyHealthPolicy _policy = new();
    private static bool _wasActive;
    [ThreadStatic] private static int _fatalDepth;
    internal static bool IsFatalDamageActive => _fatalDepth > 0;

    [HarmonyPatch(nameof(Damageable.ReceiveDamage), new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) })]
    [HarmonyPrefix, HarmonyPriority(Priority.Low)]
    public static bool ReceiveDamage_Prefix(Damageable __instance, ref int __0, GameObject __1, DamageSource __2)
    {
        try
        {
            bool active = ModConfig.Enabled.Value && ModConfig.EnemyDoubleHealth.Value;
            if (!active)
            {
                if (_wasActive)
                {
                    _wasActive = false;
                    _policy.ClearAll();
                }
                return true;
            }
            _wasActive = true;

            if (__instance == null || !NetworkBigBoss.HasWorldAuth) return true;
            var target = __instance.gameObject;
            if (target == null || !target.activeInHierarchy || __instance.invulnerable
                || !__instance.useHitPoints || __instance.hitPoints <= 0 || __0 <= 0)
                return true;

            bool isFatal = IsFatalDamageActive;
            bool isSelf = __1 != null && __1 == target;
            if (isFatal || isSelf) return true;
            if (__instance.GetComponent<Enemy>() == null) return true;

            var decision = _policy.ApplyDamage(__instance.GetInstanceID(), __0, isFatalBypass: false, isSelfDamage: false);
            __0 = decision.AppliedDamage;
            // The original still handles knockback, sound, and damage callbacks at zero damage.
            if (decision.ShouldFlash)
            {
                PatchWorld_GreedGrowBoss.NotifyBossHit(__instance.GetInstanceID());
                __instance.HitFlash();
            }
        }
        catch (Exception ex)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError($"[EnemyHealth] ReceiveDamage prefix failed: {ex}");
        }

        return true;
    }

    [HarmonyPatch(nameof(Damageable.ReceiveFatalDamage), new[] { typeof(GameObject), typeof(DamageSource) })]
    [HarmonyPrefix]
    public static void ReceiveFatalDamage_Prefix(out bool __state)
    {
        __state = true;
        _fatalDepth++;
    }

    [HarmonyPatch(nameof(Damageable.ReceiveFatalDamage), new[] { typeof(GameObject), typeof(DamageSource) })]
    [HarmonyFinalizer]
    public static Exception ReceiveFatalDamage_Finalizer(Exception __exception, bool __state)
    {
        if (__state && _fatalDepth > 0) _fatalDepth--;
        return __exception;
    }

    [HarmonyPatch(nameof(Damageable.Reset), new Type[0])]
    [HarmonyPrefix]
    public static void Reset_Prefix(Damageable __instance) => ResetDamageable(__instance);

    internal static void ResetDamageable(Damageable damageable)
    {
        if (damageable == null) return;
        _policy.ResetEntity(damageable.GetInstanceID());
        PatchWorld_GreedGrowBoss.ResetDamageable(damageable);
    }

    // IL2CPP inlines Damageable.Reset() into Damageable.OnDisable(), so pooled enemies
    // must also clear carry on the public EnemyManager.AddEnemy registration entry.
    [HarmonyPatch(typeof(EnemyManager), nameof(EnemyManager.AddEnemy), new[] { typeof(Enemy) })]
    internal static class AddEnemyResetPatch
    {
        [HarmonyPrefix]
        public static void Prefix(Enemy __0)
        {
            if (__0 == null) return;
            try
            {
                var damageable = __0.damageable;
                if (damageable == null) damageable = __0.GetComponent<Damageable>();
                if (damageable != null) _policy.ResetEntity(damageable.GetInstanceID());
                PatchWorld_GreedGrowBoss.ResetEnemy(__0, damageable);
            }
            catch (Exception ex)
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogError($"[EnemyHealth] AddEnemy reset failed: {ex}");
            }
        }
    }
}
