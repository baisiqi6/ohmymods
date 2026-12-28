namespace KingdomEnhancedMod;

internal static class BossWallOcclusionPolicy
{
    internal static bool ShouldBlockImpact(bool activeScope, int scopeBossId, int damagerId, bool isStructure,
        float bossX, float targetX, bool hasLeftWall, float leftWallX, bool hasRightWall, float rightWallX)
    {
        if (!activeScope || scopeBossId == 0 || damagerId != scopeBossId || isStructure) return false;
        if (!float.IsFinite(bossX) || !float.IsFinite(targetX)) return false;
        return (hasLeftWall && float.IsFinite(leftWallX) && bossX < leftWallX && targetX >= leftWallX)
            || (hasRightWall && float.IsFinite(rightWallX) && bossX > rightWallX && targetX <= rightWallX);
    }
}
