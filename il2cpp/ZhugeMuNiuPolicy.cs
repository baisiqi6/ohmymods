using System;

namespace KingdomEnhancedMod;

internal enum ZhugeMuNiuRelease
{
    Keep,
    Reassign,
    Unlink,
}

internal static class ZhugeMuNiuPolicy
{
    internal const float FurrowWidth = 3.25f;
    internal const float FurrowTravelHalfWidth = FurrowWidth * 0.5f - 0.175f;
    internal const float DuskMarginHours = 0.35f;

    internal static bool EligibleFarm(int level, int maxFarmlands)
        => (level == 1 || level == 2) && maxFarmlands > 0;

    internal static int MaxFarmlands(int level, int maxFarmlands, int nativeMax, bool enabled)
        => enabled && EligibleFarm(level, maxFarmlands) ? nativeMax + 1 : nativeMax;

    internal static bool IsExpanded(int count, int nativeMax) => count > nativeMax;

    internal static bool BetterLeaf(float farmX, float candidateX, float bestX)
    {
        float difference = MathF.Abs(candidateX - farmX) - MathF.Abs(bestX - farmX);
        return difference > 0.0001f || (ZhugeTimeMath.NearZero(difference) && candidateX > bestX);
    }

    internal static bool IsCandidateLeaf(bool farmable, bool hasChild) => farmable && !hasChild;

    internal static bool CanUseOrdinaryField(bool farmable, bool dedicated) => farmable && !dedicated;

    internal static bool CanPlow(bool daytime, bool winter, bool redMoon, float hour, float dayEndHour, bool threatNearby)
        => !winter && !threatNearby && ZhugeTimeMath.IsSafeDaylightWindow(daytime, redMoon, hour, dayEndHour, DuskMarginHours);

    internal static ZhugeMuNiuRelease Release(bool enabled, bool winter, bool nativeOverLimit, bool isLeaf)
    {
        if (isLeaf && (winter || nativeOverLimit)) return ZhugeMuNiuRelease.Unlink;
        return enabled && !winter ? ZhugeMuNiuRelease.Keep : ZhugeMuNiuRelease.Reassign;
    }

    internal static int BonusCoins(int previousPoints, int currentPoints, int farmPoints, bool extraCoin)
        => previousPoints >= 0 && farmPoints > 0 && previousPoints >= farmPoints - 1 && currentPoints == 0
            ? extraCoin ? 3 : 2 : 0;
}

internal struct ZhugeMuNiuPlow
{
    internal const float Speed = 1.15f;
    internal const float TurnDuration = 0.42f;
    private const float FarmingInterval = 1.35f;
    private float _turnRemaining;
    private float _workRemaining;

    internal float X { get; private set; }
    internal bool MovingRight { get; private set; }
    internal bool Turning => _turnRemaining > 0f;
    internal float TurnProgress => Math.Clamp(1f - _turnRemaining / TurnDuration, 0f, 1f);

    internal ZhugeMuNiuPlow(float x, bool movingRight)
    {
        X = x;
        MovingRight = movingRight;
        _turnRemaining = 0f;
        _workRemaining = FarmingInterval;
    }

    internal bool Advance(float deltaTime, float tileX)
    {
        if (Turning)
        {
            _turnRemaining = MathF.Max(0f, _turnRemaining - deltaTime);
            if (!Turning) MovingRight = !MovingRight;
            return false;
        }

        float direction = MovingRight ? 1f : -1f;
        float edge = tileX + direction * ZhugeMuNiuPolicy.FurrowTravelHalfWidth;
        float traveled = Math.Clamp((edge - X) * direction, 0f, Speed * deltaTime);
        X += direction * traveled;
        if ((edge - X) * direction <= 0.0001f)
        {
            X = edge;
            _turnRemaining = TurnDuration;
        }

        _workRemaining -= traveled / Speed;
        if (_workRemaining > 0f) return false;
        _workRemaining += FarmingInterval;
        return true;
    }
}
