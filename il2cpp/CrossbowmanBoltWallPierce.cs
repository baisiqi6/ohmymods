using System;
using UnityEngine;
#if ANDROID
using Il2CppInterop.Runtime.Injection;
#else
using System.Collections.Generic;
using HarmonyLib;
#endif

namespace KingdomEnhancedMod;

#if ANDROID
/// <summary>
/// Android 2.4.0 的 libunity.so 未编译 Collider2D::get/set_excludeLayers_Injected ICall，
/// 保留原有 MonoBehaviour + HeroArcherWallPierce 逐墙账本与原生弹道（不引入未注册补丁或拍墙回归）。
/// </summary>
public sealed class CrossbowmanBoltWallPierce : MonoBehaviour
{
    private static bool _loggedAttachFailure;
    private static bool _loggedEnableFailure;
    private static bool _loggedDisableFailure;

#if IL2CPP
    public CrossbowmanBoltWallPierce(IntPtr pointer) : base(pointer) { }
#endif

    private void OnEnable()
    {
        try { HeroArcherWallPierce.Apply(GetComponent<Arrow>()); }
        catch (Exception e) { LifecycleFailure(ref _loggedEnableFailure, "enable", e); }
    }

    private void OnDisable()
    {
        try { HeroArcherWallPierce.Restore(GetComponent<Arrow>()); }
        catch (Exception e) { LifecycleFailure(ref _loggedDisableFailure, "disable", e); }
    }

    internal static bool ConfigureObstacleExclusion(Arrow boltArrow)
    {
        try
        {
            if (boltArrow == null || boltArrow.gameObject == null) return false;
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(CrossbowmanBoltWallPierce)))
                ClassInjector.RegisterTypeInIl2Cpp<CrossbowmanBoltWallPierce>();
            if (boltArrow.gameObject.GetComponent<CrossbowmanBoltWallPierce>() != null) return true;
            boltArrow.gameObject.AddComponent<CrossbowmanBoltWallPierce>();
            return true;
        }
        catch (Exception e)
        {
            if (!_loggedAttachFailure)
            {
                _loggedAttachFailure = true;
                KingdomEnhancedPlugin.Instance?.LogSource?.LogError(
                    "[CrossbowmanBoltPierce] attach failed; bolts keep native wall collisions: " + e);
            }
            return false;
        }
    }

    private static void LifecycleFailure(ref bool logged, string step, Exception e)
    {
        if (logged) return;
        logged = true;
        KingdomEnhancedPlugin.Instance?.LogSource?.LogError(
            "[CrossbowmanBoltPierce] lifecycle " + step + " failed; bolt keeps native wall collisions: " + e);
    }
}
#else
/// <summary>
/// 专属弩矢 prefab 在进池前排除 Obstacles。只有当前克隆 SO 和通过回读验证的
/// prefab 同时就绪，才跳过原生弹道的障碍物避让。
/// </summary>
internal static class CrossbowmanBoltWallPierce
{
    private static IntPtr _configuredBoltPtr;
    private static bool _loggedConfigurationFailure;
    private static bool _loggedConfigurationSuccess;
    private static bool _loggedTrajectoryFailure;

    internal static bool ConfigureObstacleExclusion(Arrow boltArrow)
    {
        _configuredBoltPtr = IntPtr.Zero;
        var colliders = new List<Collider2D>();
        LayerMask[] originals = null;
        int attempted = 0;
        try
        {
            int obstaclesMask = LayerMask.GetMask("Obstacles");
            if (obstaclesMask == 0)
            {
                LogOnce(ref _loggedConfigurationFailure, "obstacle exclusion failed: Obstacles layer missing", true);
                return false;
            }

            GameObject bolt = boltArrow != null ? boltArrow.gameObject : null;
            IntPtr boltPtr = bolt != null ? bolt.Pointer : IntPtr.Zero;
            if (boltPtr == IntPtr.Zero)
            {
                LogOnce(ref _loggedConfigurationFailure, "obstacle exclusion failed: bolt prefab has no native identity", true);
                return false;
            }

            var hierarchy = bolt.GetComponentsInChildren<Collider2D>(true);
            for (int i = 0; i < hierarchy.Length; i++)
                AddUniqueCollider(colliders, hierarchy[i]);
            AddUniqueCollider(colliders, boltArrow._collider);
            if (colliders.Count == 0)
            {
                LogOnce(ref _loggedConfigurationFailure, "obstacle exclusion failed: no bolt colliders", true);
                return false;
            }

            originals = new LayerMask[colliders.Count];
            for (int i = 0; i < colliders.Count; i++)
                originals[i] = colliders[i].excludeLayers;

            for (int i = 0; i < colliders.Count; i++)
            {
                Collider2D collider = colliders[i];
                // setter 可能已改变 native 值才抛异常，当前尝试也纳入回滚。
                attempted = i + 1;
                collider.excludeLayers = (LayerMask)(originals[i].value | obstaclesMask);
                if ((collider.excludeLayers.value & obstaclesMask) != obstaclesMask)
                    throw new InvalidOperationException("collider excludeLayers did not retain Obstacles");
            }

            _configuredBoltPtr = boltPtr;
            LogOnce(ref _loggedConfigurationSuccess,
                $"obstacle exclusion ready: mask=0x{obstaclesMask:X}, colliders={colliders.Count}", false);
            return true;
        }
        catch (Exception e)
        {
            for (int i = attempted - 1; i >= 0; i--)
            {
                try { colliders[i].excludeLayers = originals[i]; }
                catch (Exception) { /* 继续归还其余碰撞体，弹道始终回退原生。 */ }
            }
            _configuredBoltPtr = IntPtr.Zero;
            LogOnce(ref _loggedConfigurationFailure, "obstacle exclusion failed", true, e);
            return false;
        }
    }

    private static void AddUniqueCollider(List<Collider2D> colliders, Collider2D candidate)
    {
        if (candidate == null) return;
        IntPtr ptr = candidate.Pointer;
        foreach (Collider2D collider in colliders)
        {
            if (ReferenceEquals(collider, candidate) || (ptr != IntPtr.Zero && ptr == collider.Pointer))
                return;
        }
        colliders.Add(candidate);
    }

    internal static bool IsObstacleExclusionActiveFor(IntPtr boltPrefabPtr)
        => boltPrefabPtr != IntPtr.Zero && _configuredBoltPtr == boltPrefabPtr;

    internal static bool TrySelectLowTrajectory(ArrowAttack attack, Vector2 targetPos, float gravity,
        bool forceHighShot, bool isBoostedShot, bool isJavelinShot, out Vector2 result)
    {
        result = default;
        try
        {
            if (ModConfig.Enabled != null && !ModConfig.Enabled.Value) return false;
            if (isJavelinShot) return false;
            IntPtr gate = PatchRoles_Crossbowman.ClonedAttackSoPointer;
            if (gate == IntPtr.Zero || attack == null || attack.Pointer != gate) return false;
            if (!IsObstacleExclusionActiveFor(PatchRoles_Crossbowman.ClonedBoltPrefabPointer)) return false;

            float magnitude = isBoostedShot ? attack._boostedShotMagnitude : attack._shotMagnitude;
            if (!float.IsFinite(magnitude) || magnitude <= 0f) return false;
            bool hasSolution = Util.ComputeTrajectoryAngle(targetPos, magnitude,
                out Vector2 lowShot, out Vector2 highShot, gravity);
            Vector2 chosen = (hasSolution && !forceHighShot) ? lowShot : highShot;
            result = Vector2.ClampMagnitude(chosen * magnitude, magnitude);
            return true;
        }
        catch (Exception e)
        {
            result = default;
            LogOnce(ref _loggedTrajectoryFailure, "low trajectory failed; using native BestShotInternal", true, e);
            return false;
        }
    }

    internal static void ResetForTests()
    {
        _configuredBoltPtr = IntPtr.Zero;
        _loggedConfigurationFailure = false;
        _loggedConfigurationSuccess = false;
        _loggedTrajectoryFailure = false;
    }

    private static void LogOnce(ref bool logged, string detail, bool isError, Exception cause = null)
    {
        if (logged) return;
        logged = true;
        try
        {
            var log = KingdomEnhancedPlugin.Instance?.LogSource;
            if (isError) log?.LogError("[CrossbowmanBoltPierce] " + detail + (cause != null ? ": " + cause : ""));
            else log?.LogInfo("[CrossbowmanBoltPierce] " + detail);
        }
        catch (Exception) { /* 日志故障不改变碰撞和弹道结果。 */ }
    }
}

[HarmonyPatch(typeof(ArrowAttack), "BestShotInternal")]
internal static class ArrowAttack_BestShotInternal_CrossbowmanLowTrajectory_Patch
{
    [HarmonyPrefix]
    internal static bool Prefix(ArrowAttack __instance, Vector2 targetPos, float gravity,
        bool forceHighShot, bool isBoostedShot,
#if KTC_GAME_248 || KTC_GAME_250
        bool isJavelinShot,
#endif
        ref Vector2 __result)
    {
#if !KTC_GAME_248 && !KTC_GAME_250
        const bool isJavelinShot = false;
#endif
        if (!CrossbowmanBoltWallPierce.TrySelectLowTrajectory(__instance, targetPos, gravity,
            forceHighShot, isBoostedShot, isJavelinShot, out Vector2 forced))
            return true;
        __result = forced;
        return false;
    }
}
#endif
