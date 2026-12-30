using System;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// 君主移动速度倍率（ModConfig.SpeedMultiplier）。
///
/// 实现原理（沿用 Mono 版 Patch_Mover v3 的结论）：
///   - 玩家（Player）是 Rewired 输入直接控制，每帧调 Mover.SetSpeed(walkSpeed/runSpeed, direction)
///     （不走 SetGoal）；SetSpeed 直接写 _moveSpeed（GoalMode.Off，不走 Lerp）。
///   - Win 2.5.1 的 SetSpeed(float, int) 调用 SetSpeed(float)，Win 2.4.3/2.4.8 则内联单参逻辑。
///     双参 Prefix 设置线程局部守卫并缩放，嵌套单参 Prefix 跳过同一 Mover，Finalizer 恢复外层状态。
///   - 2.4.8 的 SetSpeedToGoal 与 FaceInfo.set_meanLine 等方法共享原生地址，
///     其中值类型调用会把栈指针传给 Mover detour，因此只挂玩家实际调用的 SetSpeed。
///   - 仅缩放 Player 的正有限速度，缩放上限为 25f（PlayerSpeedPolicy.MaxSpeedCap）。
///   - IL2CPP 优先比较已登记玩家的 Mover 原生指针，玩家尚未登记时查询根节点的 Player 组件。
///
/// 2.4.0 签名验证（E:/QQ/.../BepInEx/interop/Assembly-CSharp.dll）：
///   - Mover.SetSpeed(float moveSpeed)          存在 ✓ public
///   - Mover.SetSpeed(float moveSpeed, int dir) 存在 ✓ public
///   - Mover.SetSpeedToGoal(float moveSpeed)    存在 ✓ public
///   - Mover.Update()                           存在 ✓ private
///   - Mover._moveSpeed                         存在 ✓ public float
///   结论：Mover 无漂移。此前 get_type_members.py 报"仅构造函数"是该脚本 bug——其正则未匹配
///   `unsafe` 关键字（Cpp2IL 桩方法均带 unsafe），漏报全部方法；实际 Update/SetSpeed 均健在。
///   （详见 notes-world.md「Mover 漂移结论」）
/// </summary>
[HarmonyPatch(typeof(Mover), nameof(Mover.SetSpeed), new[] { typeof(float) })]
public static class PatchWorld_Mover
{
    [HarmonyPrefix]
    public static void SetSpeed_Prefix(Mover __instance, ref float moveSpeed)
    {
        if (PlayerSpeedPolicy.IsInDirCall(MoverKey(__instance))) return;
        ScalePlayerSpeed(__instance, ref moveSpeed);
    }

    internal static IntPtr MoverKey(Mover instance)
    {
#if IL2CPP
        return instance is null ? IntPtr.Zero : instance.Pointer;
#else
        return instance == null ? IntPtr.Zero : new IntPtr(instance.GetInstanceID());
#endif
    }

    internal static void ScalePlayerSpeed(Mover __instance, ref float moveSpeed, bool checkBoundary = true)
    {
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.MoverSet);
#endif
#if BIE6 && !ANDROID
        if (checkBoundary && UndergroundLandRuntime.TryShouldBlockPlayerMover(__instance)) { moveSpeed = 0f; return; }
        if (checkBoundary && PalaceCloudExpansionRuntime.TryShouldBlockPlayerMover(__instance)) { moveSpeed = 0f; return; }
#endif
        if (!ModConfig.Enabled.Value) return;
        float multiplier = PlayerSpeedPolicy.EffectiveMultiplier(ModConfig.SpeedMultiplier.Value);
        if (multiplier <= PlayerSpeedPolicy.MinMultiplier) return;
        if (moveSpeed <= 0f || float.IsNaN(moveSpeed) || float.IsInfinity(moveSpeed)) return;

        try
        {
#if IL2CPP
            var kingdom = Il2CppFastRead.ManagersInst()?.kingdom;
            var first = Il2CppFastRead.IsLive(kingdom) ? kingdom.playerOne : null;
            var second = Il2CppFastRead.IsLive(kingdom) ? kingdom.playerTwo : null;
            bool hasFirst = Il2CppFastRead.IsLive(first);
            bool hasSecond = Il2CppFastRead.IsLive(second);
            if (hasFirst || hasSecond)
            {
                IntPtr pointer = __instance.Pointer;
                if ((!hasFirst || Il2CppFastRead.PlayerMover(first)?.Pointer != pointer)
                    && (!hasSecond || Il2CppFastRead.PlayerMover(second)?.Pointer != pointer))
                    return;
            }
            else if (!Il2CppFastRead.IsLive(Il2CppFastRead.ComponentLookupOnRoot<Player>(__instance))) return;
#else
            Player player = __instance.GetComponent<Player>();
            if (player == null) return;
#endif
            moveSpeed = PlayerSpeedPolicy.ClampScaledSpeed(moveSpeed, multiplier);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }
}

[HarmonyPatch(typeof(Mover), nameof(Mover.SetSpeed), new[] { typeof(float), typeof(int) })]
internal static class PatchWorld_Mover_WithDirection
{
    [HarmonyPrefix]
    public static void SetSpeedDir_Prefix(Mover __instance, ref float moveSpeed, out PlayerSpeedPolicy.DirCallScope __state, int __1 = 0)
    {
        __state = PlayerSpeedPolicy.EnterDirCall(PatchWorld_Mover.MoverKey(__instance));
#if BIE6 && !ANDROID
        if (UndergroundLandRuntime.TryShouldBlockPlayerMover(__instance, __1)) { moveSpeed = 0f; return; }
        if (PalaceCloudExpansionRuntime.TryShouldBlockPlayerMover(__instance, __1)) { moveSpeed = 0f; return; }
#endif
        PatchWorld_Mover.ScalePlayerSpeed(__instance, ref moveSpeed, checkBoundary: false);
    }

    [HarmonyPostfix]
    public static void SetSpeedDir_Postfix(Mover __instance)
    {
        if (GreekScaleScope.HasMoverScaleDemand) GreekScaleScope.Maintain(__instance);
    }

    [HarmonyFinalizer]
    public static Exception SetSpeedDir_Finalizer(Exception __exception, PlayerSpeedPolicy.DirCallScope __state)
    {
        PlayerSpeedPolicy.ExitDirCall(__state);
        return __exception;
    }
}
