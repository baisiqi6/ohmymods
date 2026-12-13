using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

#if MONO
using ScatterPrefabs = ScatteredObject[];
#elif ANDROID && IL2CPP
using ScatterPrefabs = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2Cpp.ScatteredObject>;
#else
using ScatterPrefabs = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<ScatteredObject>;
#endif

namespace KingdomEnhancedMod;

internal static class WallScatterResumePolicy
{
    internal const float DefaultMinSpacing = 6f;
    internal const float DefaultSpacing = 10f;
    internal const float MinStepFloor = 2f;
    internal const int MaxResumeCalls = 64;

    internal static bool IsValidRange(float regionMin, float regionMax, float start, float end) =>
        float.IsFinite(regionMin) && float.IsFinite(regionMax) && regionMax > regionMin
        && float.IsFinite(start) && float.IsFinite(end) && MathF.Abs(end - start) > 0.001f;

    private static float PositiveFiniteOr(float value, float fallback) =>
        float.IsFinite(value) && value > 0f ? value : fallback;

    internal static bool TryComputeNextStart(float regionMin, float regionMax, float currentStart, float end,
        int placedInAttempt, bool hasFurthestPlacedX, float furthestPlacedX,
        float minSpacing, float spacing, float rawDistFromEdge, int resumesSoFar, out float nextStart)
    {
        nextStart = default;
        if (resumesSoFar >= MaxResumeCalls || !IsValidRange(regionMin, regionMax, currentStart, end))
            return false;

        float stallStep = MathF.Max(MinStepFloor, PositiveFiniteOr(minSpacing, DefaultMinSpacing));
        float placedStep = MathF.Max(stallStep, PositiveFiniteOr(spacing, DefaultSpacing));
        float distFromEdge = PositiveFiniteOr(rawDistFromEdge, 0f);
        float dir = end > currentStart ? 1f : -1f;
        float usableEnd = dir > 0f
            ? MathF.Min(end, regionMax - distFromEdge)
            : MathF.Max(end, regionMin + distFromEdge);

        float candidate = currentStart + dir * stallStep;
        if (placedInAttempt > 0 && hasFurthestPlacedX && float.IsFinite(furthestPlacedX))
        {
            float fromPlacement = furthestPlacedX + dir * placedStep;
            if ((fromPlacement - currentStart) * dir >= stallStep)
                candidate = fromPlacement;
        }

        // At extreme coordinates a positive step can round back to currentStart.
        if (float.IsFinite(candidate) && (candidate - currentStart) * dir > 0f
            && (usableEnd - candidate) * dir >= 0f)
        {
            nextStart = candidate;
            return true;
        }

        return false;
    }
}

/// <summary>
/// When native Wall0 scattering stalls on scenery, advance the start and let the
/// same native routine continue. Placement, snap and overlap rules remain native.
/// </summary>
[HarmonyPatch(typeof(Level), nameof(Level.PopulateRegionWithScatteredObjects))]
internal static class PatchWorld_WallScatterResume
{
    private const string WallTag = "WallFoundation";
    private static bool _resuming;

    internal sealed class ResumeState
    {
        internal readonly ScatteredObject WallPrefab;
        internal readonly HashSet<IntPtr> SeenPointers = new();

        internal ResumeState(ScatteredObject wallPrefab) => WallPrefab = wallPrefab;
    }

    [HarmonyPrefix]
    internal static void Prefix(Level __instance, ScatterPrefabs prefabs,
        Rect region, float startPoint, float end, out ResumeState __state)
    {
        __state = null;
        try
        {
            if (_resuming || !ModConfig.Enabled.Value || !MapWidthScope.IsExpandedGenerationActive
                || __instance == null || !WallScatterResumePolicy.IsValidRange(region.xMin, region.xMax, startPoint, end)
                || !IsWallScatterFamily(prefabs, out ScatteredObject wallPrefab)) return;

            var state = new ResumeState(wallPrefab);
            ScanWalls(__instance.transform, state.SeenPointers, 0f);
            __state = state;
        }
        catch (Exception e)
        {
            LogFailure("snapshot", e);
        }
    }

    [HarmonyPostfix]
    internal static void Postfix(Level __instance, ScatterPrefabs prefabs,
        Rect region, float startPoint, float end, bool deepLog, ref int __result, ResumeState __state)
    {
        if (__state == null || _resuming) return;

        try
        {
            int initial = __result;
            int placed = initial;
            int extraPlaced = 0;
            int resumes = 0;
            float dir = end > startPoint ? 1f : -1f;
            Transform root = __instance.transform;
            float furthest = ScanWalls(root, __state.SeenPointers, dir);
            ScatteredObject wall = __state.WallPrefab;
            float minSpacing = wall.MinSpacing;
            float spacing = wall.Spacing;
            float distFromEdge = wall.DistFromRegionEdge;

            try
            {
                _resuming = true;
                while (WallScatterResumePolicy.TryComputeNextStart(region.xMin, region.xMax, startPoint, end,
                    placed, float.IsFinite(furthest), furthest, minSpacing, spacing, distFromEdge, resumes,
                    out float nextStart))
                {
                    resumes++;
                    placed = __instance.PopulateRegionWithScatteredObjects(prefabs, region, nextStart, end, deepLog);
                    if (placed > 0)
                    {
                        __result += placed;
                        extraPlaced += placed;
                    }

                    startPoint = nextStart;
                    furthest = ScanWalls(root, __state.SeenPointers, dir);
                }
            }
            finally
            {
                _resuming = false;
                if (extraPlaced > 0)
                {
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                        $"[WallScatterResume] region=[{region.xMin:F1},{region.xMax:F1}] dir={(dir > 0f ? "+X" : "-X")} "
                        + $"resumes={resumes} initial={initial} extraPlaced={extraPlaced}");
                }
            }
        }
        catch (Exception e)
        {
            LogFailure("retry", e);
        }
    }

    private static void LogFailure(string operation, Exception error)
    {
        try
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[WallScatterResume] {operation} failed: {error}");
        }
        catch
        {
            // Logging must not turn a recovery failure into a generation failure.
        }
    }

    private static bool IsWallScatterFamily(ScatterPrefabs prefabs, out ScatteredObject wallPrefab)
    {
        wallPrefab = null;
        if (prefabs == null || prefabs.Length == 0) return false;

        for (int i = 0; i < prefabs.Length; i++)
        {
            ScatteredObject prefab = prefabs[i];
            if (prefab == null || prefab.gameObject == null || !prefab.gameObject.CompareTag(WallTag)) continue;
            wallPrefab = prefab;
            return true;
        }

        return false;
    }

    // A zero direction is the prefix snapshot: record identities without reading positions.
    private static float ScanWalls(Transform root, HashSet<IntPtr> seen, float dir)
    {
        float furthest = float.NaN;
        var tagged = GameObject.FindGameObjectsWithTag(WallTag);
        for (int i = 0; i < tagged.Length; i++)
        {
            GameObject go = tagged[i];
            if (go == null) continue;
            Transform t = go.transform;
            if (t == null || !t.IsChildOf(root) || !seen.Add(go.Pointer) || dir == 0f) continue;

            float x = t.position.x;
            if (float.IsFinite(x) && (!float.IsFinite(furthest) || (x - furthest) * dir > 0f))
                furthest = x;
        }
        return furthest;
    }
}
