using System;
using HarmonyLib;

namespace KingdomEnhancedMod;

/// <summary>
/// 弩箭塔 Bolt 飞行速度提升。2.4.8 的 BoltData.get_ShootForce 与 13 个其他方法（含值类型）
/// 共用原生地址且在 Bolt.Launch 中被内联。改在单槽 Bolt.get_ShootForce 上对瞄准路径（涵盖
/// Ballista.Update 与 Ballista.TrackTarget）返回倍率，同时在单槽 Bolt.Launch 调用期临时借用
/// _boltData._shootForce 并在 Finalizer 必还原；_launchDepth 避免非内联平台双重乘算。
/// </summary>
internal static class PatchWorld_BallistaBolt
{
    private const float ShootForceMultiplier = 1.25f;
    private static int _launchDepth;

    private struct ShootForceState
    {
        internal BoltData Data;
        internal float Original;
        internal bool Applied;
    }

    [HarmonyPatch(typeof(Bolt), nameof(Bolt.ShootForce), MethodType.Getter)]
    private static class ShootForceGetterPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ref float __result)
        {
            if (_launchDepth == 0 && ModConfig.Enabled?.Value == true
                && float.IsFinite(__result) && __result > 0f)
                __result *= ShootForceMultiplier;
        }
    }

    [HarmonyPatch(typeof(Bolt), nameof(Bolt.Launch))]
    private static class LaunchPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Bolt __instance, out ShootForceState __state)
        {
            __state = default;
            try
            {
                if (ModConfig.Enabled?.Value != true || __instance == null) return;
                ApplyShootForce(__instance._boltData, ref __state);
            }
            catch (Exception e) { LogError(e); }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(ShootForceState __state, Exception __exception)
            => RestoreShootForce(__state, __exception);
    }

    private static void ApplyShootForce(BoltData data, ref ShootForceState state)
    {
        if (data == null) return;
        float original = data._shootForce;
        if (!float.IsFinite(original) || original <= 0f) return;

        data._shootForce = original * ShootForceMultiplier;
        _launchDepth++;
        state = new ShootForceState { Data = data, Original = original, Applied = true };
    }

    private static Exception RestoreShootForce(ShootForceState state, Exception exception)
    {
        if (!state.Applied) return exception;
        try
        {
            state.Data._shootForce = state.Original;
        }
        catch (Exception e) { LogError(e); }
        finally
        {
            if (_launchDepth > 0) _launchDepth--;
        }
        return exception;
    }

    private static void LogError(Exception exception)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogError(exception); }
        catch { }
    }
}
