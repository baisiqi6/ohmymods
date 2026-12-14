using System;

namespace KingdomEnhancedMod;

internal enum ZhugeLiumaJob
{
    None,
    Barrels,
    Tool,
    Materials,
}

internal static class ZhugeLiumaPolicy
{
    internal const int MaxBarrels = 6;
    internal const float EnemySafetyBufferUnits = 16f;
    internal const float WagonSpacing = 1.1f;
    internal const float BarrelUnloadInterval = 0.25f;

    internal static ZhugeLiumaJob ChooseJob(bool hasBarrel, bool hasTool, bool hasMaterials)
        => hasBarrel ? ZhugeLiumaJob.Barrels : hasTool ? ZhugeLiumaJob.Tool
            : hasMaterials ? ZhugeLiumaJob.Materials : ZhugeLiumaJob.None;

    internal static int SideOf(float x, float campfireX) => x < campfireX ? -1 : 1;

    internal static bool CanTakeBarrel(float x, float catapultX, float catapultDistance, float campfireX, int side)
        => (side == -1 || side == 1) && SideOf(x, campfireX) == side && SideOf(catapultX, campfireX) == side
            && catapultDistance > 0f && MathF.Abs(x - catapultX) > MathF.Max(catapultDistance + 2f, 6f);

    internal static bool CanJoinBarrelBatch(int count, int batchSide, int candidateSide, bool sameCatapult)
        => count < MaxBarrels && batchSide == candidateSide && sameCatapult;

    internal static float BarrelDropX(float catapultX, int side, float nativeDistance)
        => catapultX - side * MathF.Min(0.5f, nativeDistance * 0.5f);

    internal static bool IsFrontierTool(float x, float campfireX, float? wallX)
        => MathF.Abs(x - campfireX) >= 22f || (wallX.HasValue && (x - wallX.Value) * SideOf(x, campfireX) > 0f);

    internal static bool MustRetreat(bool isDaytime, bool isRedMoon, float hour, float dayEndHour, bool threatened)
        => threatened || !ZhugeTimeMath.IsSafeDaylightWindow(isDaytime, isRedMoon, hour, dayEndHour);

    internal static bool ThreatOnRoute(float trainX, float destinationX, float enemyX)
    {
        if (ZhugeTimeMath.NearZero(destinationX - trainX))
            return MathF.Abs(enemyX - trainX) <= EnemySafetyBufferUnits;
        int direction = destinationX < trainX ? -1 : 1;
        float ahead = (enemyX - trainX) * direction;
        return ahead >= -3f && ahead <= MathF.Abs(destinationX - trainX) + EnemySafetyBufferUnits;
    }

    internal static float RefugeX(float trainX, float campfireX, int side, float? wallX, int wagons)
    {
        float shelter = wallX.HasValue ? wallX.Value - side * (1.5f + wagons * WagonSpacing) : campfireX;
        if ((shelter - campfireX) * side < 0f) shelter = campfireX;
        return (trainX - shelter) * side > 0f ? shelter : trainX;
    }

    internal static float WagonX(float trainX, bool movingRight, int wagonIndex)
        => trainX + (movingRight ? -1f : 1f) * (wagonIndex + 1) * WagonSpacing;

    internal static int WagonFrame(ZhugeLiumaJob job, int cycle, bool materialsLoaded, bool moving)
        => job switch
        {
            ZhugeLiumaJob.Barrels => moving ? 8 + (cycle & 3) : 12 + (cycle & 1),
            ZhugeLiumaJob.Tool => 24 + (cycle & 3),
            ZhugeLiumaJob.Materials => materialsLoaded
                ? (moving ? 16 + (cycle & 3) : 20 + (cycle & 1))
                : (moving ? 22 + (cycle & 1) : 39),
            _ => 22 + (cycle & 1),
        };
}

internal struct ZhugeLiumaMaterialUnload
{
    private const float FrameDuration = 0.14f;
    private const int FrameCount = 7;
    private float _elapsed;
    internal bool Finished { get; private set; }
    internal int Frame => Finished ? 39 : 32 + Math.Min(FrameCount - 1, (int)(_elapsed / FrameDuration));

    // Completing the transition consumes the delivery even if the native work order expired.
    internal bool Advance(float deltaTime, bool canIncrementBuild)
    {
        if (Finished) return false;
        _elapsed += deltaTime;
        if (_elapsed < FrameDuration * FrameCount) return false;
        Finished = true;
        return canIncrementBuild;
    }
}
