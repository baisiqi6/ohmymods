using System;

namespace KingdomEnhancedMod;

internal enum RelocateAction
{
    None,
    ReanchorOnly,
    ReanchorAndEject
}

internal sealed class CatapultBarrelRelocatePolicy
{
    internal const float RelocateDistanceThreshold = 4f;
    internal const float EmptyStackDistanceThreshold = 0.5f;

    internal bool LoadSettled { get; private set; }
    internal bool WasMoving { get; private set; }

    internal void BeginLoad()
    {
        LoadSettled = false;
        WasMoving = false;
    }

    internal void FinishLoad()
    {
        LoadSettled = true;
        WasMoving = false;
    }

    internal void ClearMovement() => WasMoving = false;

    internal void ObserveMoving() => WasMoving = LoadSettled;

    internal bool TrySettle(bool inPosition)
    {
        if (!LoadSettled || !WasMoving || !inPosition) return false;
        ClearMovement();
        return true;
    }

    internal static RelocateAction EvaluateRelocate(float oldX, float anchorX, int sideSign, int queued)
    {
        if (queued < 0 || !float.IsFinite(oldX) || !float.IsFinite(anchorX))
            return RelocateAction.None;
        float delta = anchorX - oldX;
        if (!float.IsFinite(delta))
            return RelocateAction.None;
        if (queued == 0)
            return MathF.Abs(delta) > EmptyStackDistanceThreshold
                ? RelocateAction.ReanchorOnly
                : RelocateAction.None;
        if (sideSign != 0)
        {
            float forward = delta * sideSign;
            if (!float.IsFinite(forward))
                return RelocateAction.None;
            if (forward > RelocateDistanceThreshold)
                return RelocateAction.ReanchorAndEject;
        }
        return MathF.Abs(delta) > RelocateDistanceThreshold
            ? RelocateAction.ReanchorOnly
            : RelocateAction.None;
    }

    internal static bool ShouldSnapVisual(float oldX, float anchorX, bool attachedDrift) =>
        float.IsFinite(oldX) && float.IsFinite(anchorX)
        && (attachedDrift || PastThreshold(oldX, anchorX, RelocateDistanceThreshold));

    private static bool PastThreshold(float oldX, float anchorX, float threshold)
    {
        float distance = MathF.Abs(oldX - anchorX);
        return float.IsFinite(distance) && distance > threshold;
    }

    internal static bool CanSpawn(int capacity, int cached, int total) =>
        capacity <= 0 || cached > 0 || total < capacity;

    internal static int QueueAfterEjection(int queued, int spawned) => queued - spawned;
}
