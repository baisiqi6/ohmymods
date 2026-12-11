using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class HeavyShieldNativeHooks
{
    // Actual 2.4 GameAssembly SHA256 CD8C2B...: all are single-slot long native entries.
    internal static readonly MethodBase DamageMethod = AccessTools.Method(typeof(Damageable), nameof(Damageable.ReceiveDamage),
        new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) }); // RVA 0x9bcf00
    internal static readonly MethodBase TrollIntentMethod = AccessTools.Method(typeof(Troll), "TryDamage", new[] { typeof(Damageable) }); // 0x7bbf90
    internal static readonly MethodBase TrollImpactMethod = AccessTools.Method(typeof(Troll), "ApplyCollisionDamage", new[] { typeof(Damageable) }); // 0x7b6f60
    internal static readonly MethodBase DemoteMethod = AccessTools.Method(typeof(Character), "Demote", Type.EmptyTypes); // token100666133, RVA0x97e520, 672B, sameSlots1
#if !ANDROID
    internal static readonly MethodBase StealerIntentMethod = AccessTools.Method(typeof(CrownStealer), "TryDamage", new[] { typeof(Damageable) });
    internal static readonly MethodBase StealerTriggerMethod = AccessTools.Method(typeof(CrownStealer), "OnTriggerEnter2D", new[] { typeof(Collider2D) });
#endif
#if KTC_GAME_248 || KTC_GAME_250
    internal static readonly MethodBase LurkerIntentMethod = AccessTools.Method(typeof(Lurker), "TryDamage", new[] { typeof(Damageable) });
    internal static readonly MethodBase LurkerImpactMethod = AccessTools.Method(typeof(Lurker), "ApplyCollisionDamage", new[] { typeof(Damageable) });
#endif
    internal static bool Installed => HeavyShieldHookQuery.Has(DamageMethod, typeof(HeavyShieldReceiveDamage))
        && HeavyShieldHookQuery.Has(TrollIntentMethod, typeof(HeavyShieldTrollIntent))
        && HeavyShieldHookQuery.Has(TrollImpactMethod, typeof(HeavyShieldTrollImpact), requirePostfix: true)
#if !ANDROID
        // Android will register these separately in AndroidProfessionCombatHooks.ResolveOwners.
        && HeavyShieldHookQuery.Has(StealerIntentMethod, typeof(HeavyShieldStealerIntent))
        && HeavyShieldHookQuery.Has(StealerTriggerMethod, typeof(HeavyShieldStealerTrigger))
#endif
#if KTC_GAME_248 || KTC_GAME_250
        && HeavyShieldHookQuery.Has(LurkerIntentMethod, typeof(HeavyShieldLurkerIntent))
        && HeavyShieldHookQuery.Has(LurkerImpactMethod, typeof(HeavyShieldLurkerImpact), requirePostfix: true)
#endif
        && HeavyShieldHookQuery.Has(DemoteMethod, typeof(HeavyShieldNativeDemote), requirePostfix: true);
}

[HarmonyPatch]
internal static class HeavyShieldNativeDemote
{
    private static MethodBase TargetMethod() => HeavyShieldNativeHooks.DemoteMethod;
    private static void Prefix(Character __instance, out HeavyShieldRuntime.NativeDemoteCapture __state)
        => __state = HeavyShieldRuntime.BeginNativeDemote(__instance);
    private static void Postfix(Character __result, HeavyShieldRuntime.NativeDemoteCapture __state)
        => HeavyShieldRuntime.ObserveNativeDemoteReturn(__state, __result);
    private static Exception Finalizer(Exception __exception, HeavyShieldRuntime.NativeDemoteCapture __state)
    { __state?.Dispose(); return __exception; }
}

[HarmonyPatch]
internal static class HeavyShieldReceiveDamage
{
    private static MethodBase TargetMethod() => HeavyShieldNativeHooks.DamageMethod;
    private static bool Prefix(Damageable __instance, int __0, GameObject __1, DamageSource __2,
        out bool __state)
    {
        __state = HeavyShieldRuntime.HasActiveEntries;
        if (!__state) return true;
        HeavyShieldCombat.EnterDamage();
        return !HeavyShieldCombat.TryDefendDamage(__instance, __0, __1, __2);
    }
    private static Exception Finalizer(Damageable __instance, GameObject __1, DamageSource __2, Exception __exception, bool __state)
    {
        if (!__state) return __exception;
        try { HeavyShieldCombat.ObserveDamageEnd(__instance, __1, __2, __exception == null); }
        finally { HeavyShieldCombat.ExitDamage(); }
        return __exception;
    }
}
[HarmonyPatch]
internal static class HeavyShieldTrollIntent
{
    private static MethodBase TargetMethod() => HeavyShieldNativeHooks.TrollIntentMethod;
    private static bool Prefix(Troll __instance, ref Damageable __0, out int __state)
        => HeavyShieldCombat.EnterCollisionIntent(__instance, ref __0, out __state);
    private static Exception Finalizer(Exception __exception, int __state)
    { HeavyShieldCombat.ExitCollisionIntent(__state); return __exception; }
}
[HarmonyPatch]
internal static class HeavyShieldTrollImpact
{
    private static MethodBase TargetMethod() => HeavyShieldNativeHooks.TrollImpactMethod;
    private static void Prefix(Troll __instance, Damageable __0, out IDisposable __state)
        => __state = HeavyShieldCombat.EnterCollision(__instance, __0);
    // Normal return only: consume this frame's positive block witness after the native
    // tail has created and first-ticked its PauseMotion. An exception skips the postfix.
    private static void Postfix(Troll __instance, Damageable __0, IDisposable __state)
        => HeavyShieldRebound.Apply(__state as HeavyShieldCollisionScope, __instance, __0);
    private static Exception Finalizer(Exception __exception, IDisposable __state)
    { __state?.Dispose(); return __exception; }
}
#if !ANDROID
[HarmonyPatch]
internal static class HeavyShieldStealerIntent
{
    private static MethodBase TargetMethod() => HeavyShieldNativeHooks.StealerIntentMethod;
    private static bool Prefix(CrownStealer __instance, Damageable __0)
        => HeavyShieldCombat.EnterStealerIntent(__instance, __0);
    private static Exception Finalizer(Exception __exception) => __exception;
}
[HarmonyPatch]
internal static class HeavyShieldStealerTrigger
{
    private static MethodBase TargetMethod() => HeavyShieldNativeHooks.StealerTriggerMethod;
    private static bool Prefix(CrownStealer __instance, Collider2D __0)
        => HeavyShieldCombat.EnterStealerTrigger(__instance, __0);
    private static Exception Finalizer(Exception __exception) => __exception;
}
#endif
#if KTC_GAME_248 || KTC_GAME_250
[HarmonyPatch]
internal static class HeavyShieldLurkerIntent
{
    private static MethodBase TargetMethod() => HeavyShieldNativeHooks.LurkerIntentMethod;
    private static bool Prefix(Lurker __instance, ref Damageable __0, out int __state)
        => HeavyShieldCombat.EnterCollisionIntent(__instance, ref __0, out __state);
    private static Exception Finalizer(Exception __exception, int __state)
    { HeavyShieldCombat.ExitCollisionIntent(__state); return __exception; }
}
[HarmonyPatch]
internal static class HeavyShieldLurkerImpact
{
    private static MethodBase TargetMethod() => HeavyShieldNativeHooks.LurkerImpactMethod;
    private static void Prefix(Lurker __instance, Damageable __0, out IDisposable __state)
        => __state = HeavyShieldCombat.EnterCollision(__instance, __0);
    private static void Postfix(Lurker __instance, Damageable __0, IDisposable __state)
        => HeavyShieldRebound.Apply(__state as HeavyShieldCollisionScope, __instance, __0);
    private static Exception Finalizer(Exception __exception, IDisposable __state)
    { __state?.Dispose(); return __exception; }
}
#endif
