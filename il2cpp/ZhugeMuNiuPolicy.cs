using System;
using System.Collections.Generic;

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

    internal static bool CanPurchaseMuNiu(bool workshopUnlocked, int liveOperators, int groundTools, int eligibleFarmhouses)
        => workshopUnlocked && liveOperators >= 0 && groundTools >= 0
            && (long)liveOperators + groundTools < eligibleFarmhouses;

    internal static float HomeShelterCenter(int farmLevel, float farmX, float campfireX, bool insideWalls)
        => farmLevel >= 2 && insideWalls ? farmX : campfireX;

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

    internal static (float MinEdge, float MaxEdge) ComputePatrolBounds(
        float farmX, float fieldX, List<float> sameSideFarmableXs)
    {
        if (fieldX == farmX) return (fieldX, fieldX);
        sameSideFarmableXs.Sort();
        int slot = sameSideFarmableXs.BinarySearch(fieldX);
        if (slot < 0)
        {
            slot = ~slot;
            sameSideFarmableXs.Insert(slot, fieldX);
        }

        const float maxSpacing = FurrowWidth + 0.75f;
        float side = fieldX - farmX;
        float low = fieldX;
        float high = fieldX;
        for (int i = slot - 1; i >= 0; i--)
        {
            float x = sameSideFarmableXs[i];
            if (!float.IsFinite(x) || (x - farmX) * side <= 0f || low - x > maxSpacing) break;
            low = x;
        }
        for (int i = slot + 1; i < sameSideFarmableXs.Count; i++)
        {
            float x = sameSideFarmableXs[i];
            if (!float.IsFinite(x) || (x - farmX) * side <= 0f || x - high > maxSpacing) break;
            high = x;
        }

        float min = low - FurrowTravelHalfWidth;
        float max = high + FurrowTravelHalfWidth;
        if (side > 0f) min = MathF.Max(min, MathF.Min(low, farmX + 0.25f));
        else max = MathF.Min(max, MathF.Max(high, farmX - 0.25f));
        return (min, max);
    }
}

internal enum ZhugeMuNiuPhase
{
    RestAtHome,
    RetreatToHome,
    WalkToFurrow,
    Plowing,
    MechStop,
    BreakRest,
    MechStart,
    WipeSweat,
    SowSeeds,
    CarryHome,
    UnloadGrain,
}

internal struct ZhugeMuNiuBehavior
{
    internal const float TurnDuration = 0.75f;
    internal const float PlowSpeed = 1.15f;
    internal const float WalkSpeed = 1.65f;
    internal const float CarrySpeed = 1.30f;
    internal const float FarmingInterval = 1.35f;
    private const float MechanicDuration = 0.6f;
    private const float BreakDuration = 4.2f;
    private const float HarvestBeat = 0.45f;
    private const float HarvestGestureDuration = 0.75f;
    private const float UnloadDuration = 0.9f;

    private float _elapsed;
    private float _workElapsed;
    private float _harvestElapsed;
    private int _passes;
    private bool _longBreakInterval;

    internal float X { get; private set; }
    internal bool MovingRight { get; private set; }
    internal bool FacingRight { get; private set; }
    internal bool Turning { get; private set; }
    internal bool PendingHarvest { get; private set; }
    internal ZhugeMuNiuPhase Phase { get; private set; }

    internal ZhugeMuNiuBehavior(float x, bool facingRight) : this()
    {
        X = x;
        MovingRight = FacingRight = facingRight;
    }

    internal void SyncX(float x) => X = x;

    internal void MarkHarvest()
    {
        if (Phase != ZhugeMuNiuPhase.Plowing || PendingHarvest) return;
        PendingHarvest = true;
        _harvestElapsed = 0f;
    }

    internal void CancelWork()
    {
        PendingHarvest = Turning = false;
        _workElapsed = _harvestElapsed = 0f;
        _passes = 0;
        _longBreakInterval = false;
        Enter(ZhugeMuNiuPhase.RetreatToHome);
    }

    // True only when it's time to advance the dedicated field's native farming points.
    internal bool Advance(float dt, bool canWork, float farmX, float restX, float minEdge, float maxEdge)
    {
        if (!canWork)
        {
            if (Phase != ZhugeMuNiuPhase.RestAtHome && Phase != ZhugeMuNiuPhase.RetreatToHome) CancelWork();
            if (WalkTo(restX, WalkSpeed * dt)) Enter(ZhugeMuNiuPhase.RestAtHome);
            return false;
        }

        if (Phase == ZhugeMuNiuPhase.RestAtHome || Phase == ZhugeMuNiuPhase.RetreatToHome)
            Enter(ZhugeMuNiuPhase.WalkToFurrow);

        _elapsed += dt;
        switch (Phase)
        {
            case ZhugeMuNiuPhase.WalkToFurrow:
                bool nearMin = MathF.Abs(minEdge - restX) <= MathF.Abs(maxEdge - restX);
                if (WalkTo(nearMin ? minEdge : maxEdge, WalkSpeed * dt))
                {
                    MovingRight = FacingRight = nearMin;
                    Enter(ZhugeMuNiuPhase.Plowing);
                }
                break;
            case ZhugeMuNiuPhase.Plowing:
                return AdvancePlowing(dt, minEdge, maxEdge);
            case ZhugeMuNiuPhase.MechStop:
                if (_elapsed >= MechanicDuration) Enter(ZhugeMuNiuPhase.BreakRest);
                break;
            case ZhugeMuNiuPhase.BreakRest:
                if (_elapsed >= BreakDuration) Enter(ZhugeMuNiuPhase.MechStart);
                break;
            case ZhugeMuNiuPhase.MechStart:
                if (_elapsed >= MechanicDuration) Enter(ZhugeMuNiuPhase.Plowing);
                break;
            case ZhugeMuNiuPhase.WipeSweat:
                if (_elapsed >= HarvestGestureDuration) Enter(ZhugeMuNiuPhase.SowSeeds);
                break;
            case ZhugeMuNiuPhase.SowSeeds:
                if (_elapsed >= HarvestGestureDuration)
                {
                    if (restX != X) FacingRight = restX > X;
                    Enter(ZhugeMuNiuPhase.CarryHome);
                }
                break;
            case ZhugeMuNiuPhase.CarryHome:
                if (WalkTo(restX, CarrySpeed * dt))
                {
                    FacingRight = farmX >= restX;
                    Enter(ZhugeMuNiuPhase.UnloadGrain);
                }
                break;
            case ZhugeMuNiuPhase.UnloadGrain:
                if (_elapsed >= UnloadDuration) Enter(ZhugeMuNiuPhase.WalkToFurrow);
                break;
        }
        return false;
    }

    private bool AdvancePlowing(float dt, float minEdge, float maxEdge)
    {
        X = Math.Clamp(X, minEdge, maxEdge);
        if (Turning)
        {
            if (_elapsed < TurnDuration) return false;
            Turning = false;
            MovingRight = FacingRight = !MovingRight;
            _elapsed = 0f;
            _passes++;
            if (PendingHarvest) BeginHarvest();
            else if (_passes >= BreakPassTarget())
            {
                _passes = 0;
                _longBreakInterval = !_longBreakInterval;
                Enter(ZhugeMuNiuPhase.MechStop);
            }
            return false;
        }

        float edge = MovingRight ? maxEdge : minEdge;
        float distance = MathF.Abs(edge - X);
        float step = PlowSpeed * dt;
        float workTime = MathF.Min(distance, step) / PlowSpeed;
        X = distance <= step ? edge : X + (MovingRight ? step : -step);
        _workElapsed += workTime;
        if (X == edge)
        {
            Turning = true;
            _elapsed = 0f;
        }

        bool cultivate = _workElapsed >= FarmingInterval;
        if (cultivate) _workElapsed -= FarmingInterval;
        if (PendingHarvest)
        {
            _harvestElapsed += workTime;
            if (!Turning && _harvestElapsed >= HarvestBeat) BeginHarvest();
        }
        return cultivate;
    }

    private int BreakPassTarget() => _longBreakInterval ? 6 : 4;

    private void BeginHarvest()
    {
        PendingHarvest = false;
        // Preserve mid-cycle pass progress across harvests so multi-tile farms still trigger mechanic breaks.
        if (_passes >= BreakPassTarget()) _passes = 0;
        _workElapsed = _harvestElapsed = 0f;
        Enter(ZhugeMuNiuPhase.WipeSweat);
    }

    private void Enter(ZhugeMuNiuPhase phase)
    {
        Phase = phase;
        _elapsed = 0f;
    }

    private bool WalkTo(float target, float step)
    {
        float distance = target - X;
        if (distance != 0f) FacingRight = distance > 0f;
        bool arrived = MathF.Abs(distance) <= step;
        X = arrived ? target : X + (FacingRight ? step : -step);
        return arrived;
    }

    internal static int FrameFor(in ZhugeMuNiuBehavior state, float clock)
    {
        int cycle = (int)(clock * 8f);
        return state.Phase switch
        {
            ZhugeMuNiuPhase.Plowing when state.Turning => TimedFrame(8, 8, state._elapsed, TurnDuration),
            ZhugeMuNiuPhase.Plowing => cycle & 7,
            ZhugeMuNiuPhase.WalkToFurrow or ZhugeMuNiuPhase.RetreatToHome => 16 + (cycle & 3),
            ZhugeMuNiuPhase.RestAtHome or ZhugeMuNiuPhase.BreakRest => 20 + ((int)(clock * 2f) & 3),
            ZhugeMuNiuPhase.MechStop => TimedFrame(24, 4, state._elapsed, MechanicDuration),
            ZhugeMuNiuPhase.MechStart => TimedFrame(28, 4, state._elapsed, MechanicDuration),
            ZhugeMuNiuPhase.WipeSweat => TimedFrame(32, 4, state._elapsed, HarvestGestureDuration),
            ZhugeMuNiuPhase.SowSeeds => TimedFrame(36, 4, state._elapsed, HarvestGestureDuration),
            ZhugeMuNiuPhase.CarryHome => 40 + (cycle & 3),
            ZhugeMuNiuPhase.UnloadGrain => TimedFrame(44, 4, state._elapsed, UnloadDuration),
            _ => 20,
        };
    }

    private static int TimedFrame(int first, int count, float elapsed, float duration)
        => first + Math.Min(count - 1, (int)(elapsed * count / duration));

    internal static bool EmitsDust(in ZhugeMuNiuBehavior state)
        => state.Phase == ZhugeMuNiuPhase.Plowing && !state.Turning;
}

internal struct ZhugeMuNiuLeisureState
{
    internal const float WalkHalfWidth = 1.4f;
    private const float CycleSeconds = 16f;
    private bool _startRight;
    private float _elapsed;

    internal float X { get; private set; }
    internal bool FacingRight { get; private set; }
    internal int Frame { get; private set; }

    internal ZhugeMuNiuLeisureState(float centerX, bool facingRight) : this()
    {
        _startRight = FacingRight = facingRight;
        X = centerX;
        Frame = 24;
    }

    internal void Advance(float dt, float centerX)
    {
        if (!(dt > 0f) || !float.IsFinite(dt) || !float.IsFinite(centerX)) return;
        _elapsed = (_elapsed + dt % (2f * CycleSeconds)) % (2f * CycleSeconds);
        float t = _elapsed % CycleSeconds;
        bool outwardRight = (_elapsed < CycleSeconds) == _startRight;
        float side = outwardRight ? WalkHalfWidth : -WalkHalfWidth;
        var (first, start, duration) = t switch
        {
            < 2f => (24, 0f, 2f),    // Look around before walking.
            < 4f => (16, 2f, 2f),
            < 6f => (28, 4f, 2f),    // Pet the ox.
            < 10f => (20, 6f, 4f),   // Sit.
            < 12f => (32, 10f, 2f),  // Fan.
            < 14f => (16, 12f, 2f),
            _ => (36, 14f, 2f),      // Feed the ox back at the shelter.
        };
        float progress = (t - start) / duration;
        float offset = t switch
        {
            < 2f => 0f,
            < 4f => side * progress,
            < 12f => side,
            < 14f => side * (1f - progress),
            _ => 0f,
        };
        X = centerX + offset;
        FacingRight = (t < 1f || t >= 12f) ? !outwardRight : outwardRight;
        Frame = first + (first == 16 ? (int)((t - start) * 6f) & 3 : Math.Min(3, (int)(progress * 4f)));
    }
}
