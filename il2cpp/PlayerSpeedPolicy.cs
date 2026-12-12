using System;
using System.Globalization;

namespace KingdomEnhancedMod;

internal static class PlayerSpeedPolicy
{
    internal const float MinMultiplier = 1f;
    internal const float MaxMultiplier = 5f;
    internal const float DefaultMultiplier = 2f;
    internal const float Step = 0.5f;
    internal const float StepsPerUnit = 2f;

    // 埃及和希腊战车在 5.0× 下分别达到 22.0 和 21.5，25f 为更快的坐骑保留余量。
    // 50 Hz FixedUpdate 下，25f 对应每步 0.50 世界单位。
    internal const float MaxSpeedCap = 25f;

    [ThreadStatic]
    private static IntPtr _activeDirMover;

    internal readonly struct DirCallScope
    {
        internal readonly bool Active;
        internal readonly IntPtr PreviousMover;

        internal DirCallScope(bool active, IntPtr previousMover)
        {
            Active = active;
            PreviousMover = previousMover;
        }
    }

    internal static DirCallScope EnterDirCall(IntPtr moverKey)
    {
        if (moverKey == IntPtr.Zero) return default;
        IntPtr previous = _activeDirMover;
        _activeDirMover = moverKey;
        return new DirCallScope(true, previous);
    }

    internal static bool IsInDirCall(IntPtr moverKey)
        => moverKey != IntPtr.Zero && _activeDirMover == moverKey;

    internal static void ExitDirCall(DirCallScope scope)
    {
        if (scope.Active) _activeDirMover = scope.PreviousMover;
    }

    internal static float Sanitize(float value, float fallback = DefaultMultiplier)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            value = float.IsNaN(fallback) || float.IsInfinity(fallback) ? DefaultMultiplier : fallback;

        float clamped = Math.Clamp(value, MinMultiplier, MaxMultiplier);
        return MathF.Round(clamped * StepsPerUnit, MidpointRounding.AwayFromZero) / StepsPerUnit;
    }

    internal static float SnapSlider(float raw) => Sanitize(raw, DefaultMultiplier);

    internal static float EffectiveMultiplier(float configuredMultiplier)
    {
        if (float.IsNaN(configuredMultiplier) || float.IsInfinity(configuredMultiplier)) return MinMultiplier;
        return Sanitize(configuredMultiplier, MinMultiplier);
    }

    internal static float ClampScaledSpeed(float moveSpeed, float effectiveMultiplier)
    {
        float scaled = moveSpeed * effectiveMultiplier;
        return scaled < MaxSpeedCap ? scaled : MaxSpeedCap;
    }

    internal static float ScaleSpeed(float moveSpeed, float configuredMultiplier)
    {
        if (float.IsNaN(moveSpeed) || float.IsInfinity(moveSpeed) || moveSpeed <= 0f) return moveSpeed;
        float multiplier = EffectiveMultiplier(configuredMultiplier);
        if (multiplier <= MinMultiplier) return moveSpeed;
        return ClampScaledSpeed(moveSpeed, multiplier);
    }

    internal static float ScaleSpeedWithDirection(IntPtr moverKey, float moveSpeed, float configuredMultiplier, out DirCallScope scope)
    {
        scope = EnterDirCall(moverKey);
        return ScaleSpeed(moveSpeed, configuredMultiplier);
    }

    internal static float ScaleSpeedSingle(IntPtr moverKey, float moveSpeed, float configuredMultiplier)
        => IsInDirCall(moverKey) ? moveSpeed : ScaleSpeed(moveSpeed, configuredMultiplier);

    internal static string FormatDisplay(float multiplier)
        => Sanitize(multiplier).ToString("0.0", CultureInfo.InvariantCulture) + " 倍";
}
