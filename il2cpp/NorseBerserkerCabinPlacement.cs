using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal readonly struct PlacementObstacle
{
    public readonly float MinX;
    public readonly float MaxX;

    internal PlacementObstacle(float minX, float maxX)
    {
        MinX = minX;
        MaxX = maxX;
    }
}

internal readonly struct CabinPlacementInput
{
    public readonly float CampfireX;
    public readonly float MinPlayableX, MaxPlayableX;
    public readonly float LeftWallExtentX, RightWallExtentX;
    public readonly bool HasNativeCabin;
    public readonly float NativeCabinX;
    public readonly IReadOnlyList<PlacementObstacle> Obstacles;
    public readonly IReadOnlyList<float> TreeXs;
    public readonly IReadOnlyList<float> PortalXs;
    public readonly int Seed;

    internal CabinPlacementInput(float campfireX, float minPlayableX, float maxPlayableX,
        float leftWallExtentX, float rightWallExtentX, bool hasNativeCabin, float nativeCabinX,
        IReadOnlyList<PlacementObstacle> obstacles, IReadOnlyList<float> treeXs, int seed,
        IReadOnlyList<float> portalXs = null)
    {
        CampfireX = campfireX;
        MinPlayableX = minPlayableX;
        MaxPlayableX = maxPlayableX;
        LeftWallExtentX = leftWallExtentX;
        RightWallExtentX = rightWallExtentX;
        HasNativeCabin = hasNativeCabin;
        NativeCabinX = nativeCabinX;
        Obstacles = obstacles;
        TreeXs = treeXs;
        PortalXs = portalXs;
        Seed = seed;
    }
}

internal static class NorseBerserkerCabinPlacementPlanner
{
    private const float CabinHalfFootprint = 3f;
    internal const float DefaultMountAreaHalfWidth = 4f;
    internal const float MinMountAreaHalfWidth = 3f;
    internal const float MaxMountAreaHalfWidth = 12f;

    internal static bool IsBuiltWallForExtent(int level, bool isIntact, bool destructionHandled, string objectName)
        => level > 0 && isIntact && !destructionHandled
            && (string.IsNullOrEmpty(objectName) || !objectName.StartsWith("Wall0", StringComparison.OrdinalIgnoreCase));

    internal static bool IsMountAreaLandmarkPath(string persistentPath)
        => !string.IsNullOrEmpty(persistentPath)
            && (persistentPath.Contains("MountAreas/", StringComparison.OrdinalIgnoreCase)
                || persistentPath.Contains("MountAreas\\", StringComparison.OrdinalIgnoreCase));

    internal static PlacementObstacle BuildMountAreaObstacle(float centerX, bool hasMeasuredBounds,
        float measuredMinX, float measuredMaxX)
    {
        if (!float.IsFinite(centerX)) return new PlacementObstacle(float.NaN, float.NaN);

        float defaultMin = centerX - DefaultMountAreaHalfWidth;
        float defaultMax = centerX + DefaultMountAreaHalfWidth;
        if (!hasMeasuredBounds || !float.IsFinite(measuredMinX) || !float.IsFinite(measuredMaxX)
            || measuredMaxX <= measuredMinX)
            return new PlacementObstacle(defaultMin, defaultMax);

        float boundMin = centerX - MaxMountAreaHalfWidth;
        float boundMax = centerX + MaxMountAreaHalfWidth;
        float min = Math.Clamp(measuredMinX, boundMin, boundMax);
        float max = Math.Clamp(measuredMaxX, boundMin, boundMax);
        if (max - min < 2f * MinMountAreaHalfWidth)
            return new PlacementObstacle(Math.Min(min, defaultMin), Math.Max(max, defaultMax));

        return new PlacementObstacle(min, max);
    }

    internal static bool HasSavedCabinClearance(CabinPlacementInput input, float savedCabinX)
        => float.IsFinite(savedCabinX) && savedCabinX >= input.MinPlayableX + 1f
            && savedCabinX <= input.MaxPlayableX - 1f && GetClearance(input.Obstacles, savedCabinX) >= CabinHalfFootprint;

    internal static bool TryRelocateCabin(CabinPlacementInput input, NorseBerserkerCampaignRecord record, int land,
        out float cabinX)
    {
        if (!TrySelectCabinX(input, out cabinX)) return false;
        if (record.CabinLand == land)
        {
            record.CabinX = cabinX;
            record.HasCabinX = true;
        }
        return true;
    }

    internal static bool TrySelectCabinX(CabinPlacementInput input, out float chosenX)
    {
        chosenX = 0f;
        if (!float.IsFinite(input.CampfireX) || !float.IsFinite(input.MinPlayableX)
            || !float.IsFinite(input.MaxPlayableX) || !float.IsFinite(input.LeftWallExtentX)
            || !float.IsFinite(input.RightWallExtentX) || (input.HasNativeCabin && !float.IsFinite(input.NativeCabinX)))
            return false;

        return TryBand(input, true, out chosenX) || TryBand(input, false, out chosenX);
    }

    private static bool TryBand(CabinPlacementInput input, bool outsideWalls, out float chosenX)
    {
        float margin = outsideWalls ? 8f : 6f;
        float min = input.MinPlayableX + margin;
        float max = input.MaxPlayableX - margin;
        float minCampDistance = outsideWalls ? 18f : 14f;
        float minClearance = CabinHalfFootprint + (outsideWalls ? 3.5f : 2.5f);
        bool leftFirst = (input.Seed & 1) == 0;
        bool found = false;
        (bool NotPastOutermostPortal, bool Forest, float Band, bool NotBehindPortal, bool Opposite, float Clearance) best = default;
        chosenX = 0f;

        float minLeftPortal = float.PositiveInfinity, maxLeftPortal = float.NegativeInfinity;
        float minRightPortal = float.PositiveInfinity, maxRightPortal = float.NegativeInfinity;
        if (outsideWalls && input.PortalXs != null)
        {
            foreach (float portalX in input.PortalXs)
            {
                if (!float.IsFinite(portalX)) continue;
                if (portalX < input.CampfireX)
                {
                    minLeftPortal = Math.Min(minLeftPortal, portalX);
                    maxLeftPortal = Math.Max(maxLeftPortal, portalX);
                }
                else if (portalX > input.CampfireX)
                {
                    minRightPortal = Math.Min(minRightPortal, portalX);
                    maxRightPortal = Math.Max(maxRightPortal, portalX);
                }
            }
        }

        for (float x = min; x <= max && x + 1f > x; x += 1f)
        {
            if (Math.Abs(x - input.CampfireX) < minCampDistance || (outsideWalls && !IsOuter(input, x)))
                continue;

            float clearance = GetClearance(input.Obstacles, x);
            if (clearance < minClearance || (outsideWalls && clearance == minClearance)) continue;

            bool opposite = input.HasNativeCabin
                && ((input.NativeCabinX < input.CampfireX && x > input.CampfireX)
                    || (input.NativeCabinX > input.CampfireX && x < input.CampfireX));
            bool onLeft = x < input.CampfireX;
            bool notPastOutermostPortal = onLeft ? x >= minLeftPortal || float.IsPositiveInfinity(minLeftPortal)
                : x <= maxRightPortal || float.IsNegativeInfinity(maxRightPortal);
            bool notBehindPortal = onLeft ? x >= maxLeftPortal : x <= minRightPortal;
            float wall = onLeft ? input.LeftWallExtentX : input.RightWallExtentX;
            float wallDistance = Math.Abs(x - wall);
            float band = -Math.Max(0f, Math.Max(25f - wallDistance, wallDistance - 90f));
            // The inner stretch compares only clearance and the opposite-side tiebreaker.
            // Scan order and the seed resolve equal scores.
            var score = outsideWalls
                ? (notPastOutermostPortal, HasNearbyOuterTree(input, x), band, notBehindPortal, opposite, Math.Min(clearance, 20f))
                : (false, false, clearance, false, false, opposite ? 1f : 0f);
            int comparison = score.CompareTo(best);
            if (found && (comparison < 0 || (comparison == 0 && leftFirst))) continue;
            best = score;
            chosenX = x;
            found = true;
        }

        return found;
    }

    private static bool IsOuter(CabinPlacementInput input, float x)
        => x < input.LeftWallExtentX - 4f || x > input.RightWallExtentX + 4f;

    private static bool HasNearbyOuterTree(CabinPlacementInput input, float x)
    {
        if (input.TreeXs == null) return false;
        foreach (float treeX in input.TreeXs)
        {
            if (IsOuter(input, treeX) && Math.Abs(treeX - x) <= 16f) return true;
        }
        return false;
    }

    private static float GetClearance(IReadOnlyList<PlacementObstacle> obstacles, float x)
    {
        float clearance = float.PositiveInfinity;
        if (obstacles == null) return clearance;
        foreach (var obstacle in obstacles)
        {
            if (!float.IsFinite(obstacle.MinX) || !float.IsFinite(obstacle.MaxX) || obstacle.MinX > obstacle.MaxX)
                return 0f;
            clearance = Math.Min(clearance, Math.Max(obstacle.MinX - x, x - obstacle.MaxX));
        }
        return clearance;
    }
}
