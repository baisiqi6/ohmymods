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
///   - 在两个单槽 SetSpeed 重载前缩放 moveSpeed 参数。
///   - 2.4.8 的 SetSpeedToGoal 与 FaceInfo.set_meanLine 等方法共享原生地址，
///     其中值类型调用会把栈指针传给 Mover detour，因此只挂玩家实际调用的 SetSpeed。
///   - 只对 Player 生效（单位速度不受影响），speed &lt;= 0 不动，上限 MaxSpeedCap。
/// IL2CPP 变化：Mono 的 ConditionalWeakTable&lt;Mover,Player&gt; 缓存弃用（Il2Cpp 对象缓存表不可靠），
///   改为每次 prefix 内联 GetComponent&lt;Player&gt;()（每帧一次，开销可忽略）。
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
[HarmonyPatch(typeof(Mover))]
public static class PatchWorld_Mover
{
    private const float MaxSpeedCap = 15f;

    [HarmonyPatch(nameof(Mover.SetSpeed), new[] { typeof(float) })]
    [HarmonyPrefix]
    public static void SetSpeed_Prefix(Mover __instance, ref float moveSpeed)
        => ScalePlayerSpeed(__instance, ref moveSpeed);

    [HarmonyPatch(nameof(Mover.SetSpeed), new[] { typeof(float), typeof(int) })]
    [HarmonyPrefix]
    public static void SetSpeedDir_Prefix(Mover __instance, ref float moveSpeed)
        => ScalePlayerSpeed(__instance, ref moveSpeed);

    private static void ScalePlayerSpeed(Mover __instance, ref float moveSpeed)
    {
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.MoverSet);
#endif
        if (!ModConfig.Enabled.Value || ModConfig.SpeedMultiplier.Value <= 1) return;
        if (moveSpeed <= 0f) return;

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
            moveSpeed = Il2CppFastRead.MinF(moveSpeed * ModConfig.SpeedMultiplier.Value, MaxSpeedCap);
#else
            Player player = __instance.GetComponent<Player>();
            if (player == null) return;
            moveSpeed = Mathf.Min(moveSpeed * ModConfig.SpeedMultiplier.Value, MaxSpeedCap);
#endif
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }
}
