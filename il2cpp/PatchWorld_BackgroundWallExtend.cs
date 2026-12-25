using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

public static class PatchWorld_BackgroundWallExtend
{
    private static readonly HashSet<string> LoggedOperations = new();

    [HarmonyPatch]
    private static class Hooks
    {
        [HarmonyPatch(typeof(Kingdom), "SetupBGComponent")]
        [HarmonyPostfix]
        private static void AfterSetupBGComponent(Kingdom __instance, bool __runOriginal)
        {
            try
            {
                if (!__runOriginal || ModConfig.Enabled?.Value != true || __instance == null) return;
                GameObject bgParent = __instance._bgWallParent;
                if (bgParent == null || !bgParent.activeSelf || !bgParent.activeInHierarchy) return;
                var segments = __instance.bgWallSegments;
                if (segments == null || segments.Length < 3) return;

                LogEnteredOnce(nameof(AfterSetupBGComponent));
                if (!TryReadWorldBounds(out float worldLeftX, out float worldRightX)) return;

                float existingMinLocalX = float.PositiveInfinity;
                float existingMaxLocalX = float.NegativeInfinity;
                int existingLeftCount = 0;
                int existingRightCount = 0;
                PopupSegment template = null;
                float templateDistance = float.PositiveInfinity;
                bool templateIsEdge = true;
                foreach (PopupSegment seg in segments)
                {
                    if (seg == null) continue;
                    float localX = seg.transform.localPosition.x;
                    if (!float.IsFinite(localX)) return;
                    existingMinLocalX = Math.Min(existingMinLocalX, localX);
                    existingMaxLocalX = Math.Max(existingMaxLocalX, localX);
                    if (localX < 0f) existingLeftCount++;
                    if (localX > 0f) existingRightCount++;

                    if (seg.woodComponentRef == null || seg.stoneComponentRef == null || seg.brickComponentRef == null
                        || seg.woodBGWallComp == null || seg.stoneBGWallComp == null || seg.brickBGWallComp == null)
                        continue;

                    bool isEdge = seg.IsEdge();
                    float distance = MathF.Abs(localX);
                    if (template == null || (templateIsEdge && !isEdge)
                        || (templateIsEdge == isEdge && distance < templateDistance))
                    {
                        template = seg;
                        templateDistance = distance;
                        templateIsEdge = isEdge;
                    }
                }

                if (template == null || !float.IsFinite(existingMinLocalX) || !float.IsFinite(existingMaxLocalX)) return;
                Transform parent = bgParent.transform;
                var plan = BackgroundWallExtendPolicy.ComputeExtension(parent.position.x, worldLeftX, worldRightX,
                    existingMinLocalX, existingMaxLocalX, existingLeftCount, existingRightCount, PopupSegment.SegmentSpace);
                if (!plan.HasWork) return;

                Vector3 templatePos = template.transform.localPosition;
                Quaternion templateRot = template.transform.localRotation;
                for (int step = 1; step <= plan.LeftAdd; step++)
                {
                    float localX = BackgroundWallExtendPolicy.ComputeLeftLocalX(existingMinLocalX, step, PopupSegment.SegmentSpace);
                    CloneSegment(template, parent, templatePos, templateRot, localX, plan.BaseLeftIndex - step);
                }
                for (int step = 1; step <= plan.RightAdd; step++)
                {
                    float localX = BackgroundWallExtendPolicy.ComputeRightLocalX(existingMaxLocalX, step, PopupSegment.SegmentSpace);
                    CloneSegment(template, parent, templatePos, templateRot, localX, plan.BaseRightIndex + step);
                }

                var orderedSegments = new List<PopupSegment>();
                foreach (PopupSegment seg in bgParent.GetComponentsInChildren<PopupSegment>(true))
                {
                    if (seg != null && seg.transform.parent == parent) orderedSegments.Add(seg);
                }
                orderedSegments.Sort((a, b) => a.transform.localPosition.x.CompareTo(b.transform.localPosition.x));
                for (int i = 0; i < orderedSegments.Count; i++)
                    orderedSegments[i].transform.SetSiblingIndex(i);

                __instance.AcquireWallSegments();
                __instance.UpdateBGIndeces();
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                    $"[BackgroundWallExtend] extended bgWallSegments: +left={plan.LeftAdd} +right={plan.RightAdd} total={__instance.bgWallSegments.Length}");
            }
            catch (Exception error) { LogErrorOnce(nameof(AfterSetupBGComponent), error); }
        }

        [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.AddWall), new[] { typeof(Wall) })]
        [HarmonyPostfix]
        private static void AfterAddWall(Kingdom __instance, Wall wall)
        {
            try
            {
                if (ModConfig.Enabled?.Value != true || __instance == null || wall == null || !__instance._hasBorderLoaded) return;
                GameObject bgParent = __instance._bgWallParent;
                if (bgParent == null || !bgParent.activeSelf || !bgParent.activeInHierarchy) return;

                Side side = wall.transform.position.x > __instance.campfirePosition ? Side.Right : Side.Left;
                var walls = __instance._orderedWalls?[side];
                if (walls != null && walls.Count > 0 && __instance.outerWall?[side] != null)
                    __instance.SetBGBorderPoint(side, __instance.GetBorderSide(side));
            }
            catch (Exception error) { LogErrorOnce(nameof(AfterAddWall), error); }
        }

        [HarmonyPatch(typeof(Kingdom), "SetBGBorderPoint", new[] { typeof(Side), typeof(float) })]
        [HarmonyPostfix]
        private static void AfterSetBGBorderPoint(Kingdom __instance, Side side, float extent, bool __runOriginal)
        {
            try
            {
                if (!__runOriginal || ModConfig.Enabled?.Value != true || __instance == null) return;
                GameObject bgParent = __instance._bgWallParent;
                if (bgParent == null || !bgParent.activeSelf || !bgParent.activeInHierarchy) return;
                var segments = __instance.bgWallSegments;
                if (segments == null || segments.Length == 0) return;

                LogEnteredOnce(nameof(AfterSetBGBorderPoint));
                bool isLeft = side == Side.Left;
                int start = isLeft ? __instance._cachedBGLeftIndex : __instance._cachedBGRightIndex;
                int step = isLeft ? -1 : 1;
                for (int i = start; i >= 0 && i < segments.Length; i += step)
                {
                    PopupSegment seg = segments[i];
                    if (seg == null) continue;
                    float x = seg.transform.position.x;
                    if (!BackgroundWallExtendPolicy.IsSegmentInsideExtent(x, extent, isLeft)) break;
                    if (!seg.IsActive()) continue;

                    bool shouldBeEdge = BackgroundWallExtendPolicy.IsEdgeSegment(x, extent, PopupSegment.SegmentSpace);
                    if (shouldBeEdge)
                    {
                        if (!seg.IsEdge()) seg.SetEdge();
                    }
                    else if (seg.IsEdge())
                    {
                        // Refresh the middle artwork while the old edge flag is still set.
                        seg.SetAge(seg.currentTechAge);
                        ClearEdgeFlags(seg);
                        seg.transform.localScale = Vector3.one;
                    }
                }
            }
            catch (Exception error) { LogErrorOnce(nameof(AfterSetBGBorderPoint), error); }
        }
    }

    private static bool TryReadWorldBounds(out float worldLeftX, out float worldRightX)
    {
        Managers managers = Managers.Inst;
        Level level = managers != null ? managers.level : null;
        BoxCollider2D ground = level != null && level.ground != null ? level.GroundCollider : null;
        if (ground == null) ground = World.GroundCollider;
        if (ground == null)
        {
            GameObject groundGo = GameObject.FindGameObjectWithTag("Ground");
            if (groundGo != null) ground = groundGo.GetComponent<BoxCollider2D>();
        }
        if (ground != null && ground.transform != null && float.IsFinite(ground.size.x) && ground.size.x > 0f)
        {
            float centerX = ground.transform.position.x + ground.offset.x;
            float halfW = ground.size.x * 0.5f;
            worldLeftX = centerX - halfW;
            worldRightX = centerX + halfW;
            if (float.IsFinite(worldLeftX) && float.IsFinite(worldRightX) && worldRightX > worldLeftX) return true;
        }

        if (level != null && level._levelEdges.max > level._levelEdges.min)
        {
            worldLeftX = level._levelEdges.min;
            worldRightX = level._levelEdges.max;
            return true;
        }

        worldLeftX = worldRightX = 0f;
        return false;
    }

    private static void CloneSegment(PopupSegment template, Transform parent, Vector3 templatePos,
        Quaternion templateRot, float localX, int segIndex)
    {
        PopupSegment clone = UnityEngine.Object.Instantiate(template, parent);
        clone.gameObject.name = "bg_segment(" + segIndex + ")";
        clone.transform.localPosition = new Vector3(localX, templatePos.y, templatePos.z);
        clone.transform.localRotation = templateRot;
        clone.transform.localScale = Vector3.one;
        ClearEdgeFlags(clone);
        clone.SetAge(TechnologyAge.None);
    }

    private static void ClearEdgeFlags(PopupSegment seg)
    {
        if (seg.woodBGWallComp != null) seg.woodBGWallComp.isEdge = false;
        if (seg.stoneBGWallComp != null) seg.stoneBGWallComp.isEdge = false;
        if (seg.brickBGWallComp != null) seg.brickBGWallComp.isEdge = false;
    }

    private static void LogEnteredOnce(string operation)
    {
        if (LoggedOperations.Add(operation))
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo($"[BackgroundWallExtend] {operation} entered");
    }

    private static void LogErrorOnce(string operation, Exception error)
    {
        try
        {
            if (LoggedOperations.Add(operation + ":error"))
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[BackgroundWallExtend] {operation}: {error}");
        }
        catch (Exception) { }
    }
}
