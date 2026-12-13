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
    public readonly int Seed;

    internal CabinPlacementInput(float campfireX, float minPlayableX, float maxPlayableX,
        float leftWallExtentX, float rightWallExtentX, bool hasNativeCabin, float nativeCabinX,
        IReadOnlyList<PlacementObstacle> obstacles, IReadOnlyList<float> treeXs, int seed)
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
        Seed = seed;
    }
}

internal static class NorseBerserkerCabinPlacementPlanner
{
    private const float CabinHalfFootprint = 3f;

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
        (bool Forest, bool Opposite, float Clearance, float Band) best = default;
        chosenX = 0f;

        for (float x = min; x <= max && x + 1f > x; x += 1f)
        {
            if (Math.Abs(x - input.CampfireX) < minCampDistance || (outsideWalls && !IsOuter(input, x)))
                continue;

            float clearance = GetClearance(input.Obstacles, x);
            if (clearance < minClearance || (outsideWalls && clearance == minClearance)) continue;

            bool opposite = input.HasNativeCabin
                && ((input.NativeCabinX < input.CampfireX && x > input.CampfireX)
                    || (input.NativeCabinX > input.CampfireX && x < input.CampfireX));
            float wall = x < input.CampfireX ? input.LeftWallExtentX : input.RightWallExtentX;
            float wallDistance = Math.Abs(x - wall);
            float band = -Math.Max(0f, Math.Max(25f - wallDistance, wallDistance - 90f));
            // Compare in priority order. Scan order and the seed resolve equal scores.
            var score = outsideWalls
                ? (HasNearbyOuterTree(input, x), opposite, Math.Min(clearance, 20f), band)
                : (false, false, clearance, opposite ? 1f : 0f);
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
