using Mover = Il2Cpp.Mover;
using System;

namespace KingdomEnhancedMod;

public static class PatchWorld_Mover
{
    internal static IntPtr MoverKey(Mover instance)
        => instance is null ? IntPtr.Zero : instance.Pointer;

    internal static void SetSpeed_Prefix(Mover __instance, ref float moveSpeed)
    {
        if (PlayerSpeedPolicy.IsInDirCall(MoverKey(__instance))) return;
        ScalePlayerSpeed(__instance, ref moveSpeed);
    }

    internal static void SetSpeedDir_Prefix(Mover __instance, ref float moveSpeed, out PlayerSpeedPolicy.DirCallScope __state)
    {
        __state = PlayerSpeedPolicy.EnterDirCall(MoverKey(__instance));
        ScalePlayerSpeed(__instance, ref moveSpeed);
    }

    internal static Exception SetSpeedDir_Finalizer(Exception __exception, PlayerSpeedPolicy.DirCallScope __state)
    {
        PlayerSpeedPolicy.ExitDirCall(__state);
        return __exception;
    }

    private static void ScalePlayerSpeed(Mover __instance, ref float moveSpeed)
    {
        if (!ModConfig.Enabled.Value) return;
        float multiplier = PlayerSpeedPolicy.EffectiveMultiplier(ModConfig.SpeedMultiplier.Value);
        if (multiplier <= PlayerSpeedPolicy.MinMultiplier) return;
        if (moveSpeed <= 0f || float.IsNaN(moveSpeed) || float.IsInfinity(moveSpeed)) return;

        try
        {
            Player player = __instance.GetComponent<Player>();
            if (player == null || !player.hasLocalAuthority || !OptionalQoLScope.IsActive || !OptionalQoLScope.IsCurrent(player)) return;

            moveSpeed = PlayerSpeedPolicy.ClampScaledSpeed(moveSpeed, multiplier);
        }
        catch (Exception e)
        {
            MelonLoader.MelonLogger.Error(e);
        }
    }
}
