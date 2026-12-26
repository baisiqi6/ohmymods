using UnityEngine;

namespace KingdomEnhancedMod;

internal static class WorldBoundsCompat
{
    internal const float PlayableInset = 8f;

    internal static bool TryComputeStrictBounds(float centerX, float width, out float left, out float right)
    {
        left = right = 0f;
        if (!float.IsFinite(centerX) || !float.IsFinite(width) || width <= 0f) return false;

        float half = width * 0.5f;
        left = centerX - half;
        right = centerX + half;
        return float.IsFinite(left) && float.IsFinite(right) && left < right;
    }

    internal static bool TryComputePlayableBounds(float centerX, float width, out float left, out float right)
    {
        if (!TryComputeStrictBounds(centerX, width, out left, out right)) return false;

        left += PlayableInset;
        right -= PlayableInset;
        return float.IsFinite(left) && float.IsFinite(right) && left < right;
    }

    internal static bool TryGetStrictBounds(out float left, out float right)
    {
        left = right = 0f;
        BoxCollider2D ground = World.GroundCollider;
        if (ground == null || ground.transform == null) return false;
#if IL2CPP
        float width = Il2CppFastRead.BoxColliderSize(ground).x;
#else
        float width = ground.size.x;
#endif
        return TryComputeStrictBounds(ground.transform.position.x, width, out left, out right);
    }

    internal static bool TryGetPlayableBounds(out float left, out float right)
    {
        left = right = 0f;
        BoxCollider2D ground = World.GroundCollider;
        if (ground == null || ground.transform == null) return false;
#if IL2CPP
        float width = Il2CppFastRead.BoxColliderSize(ground).x;
#else
        float width = ground.size.x;
#endif
        return TryComputePlayableBounds(ground.transform.position.x, width, out left, out right);
    }
}
