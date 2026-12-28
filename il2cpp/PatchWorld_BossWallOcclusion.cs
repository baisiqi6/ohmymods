using System;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class PatchWorld_BossWallOcclusion
{
    private struct BashScope
    {
        internal bool Active, HasLeftWall, HasRightWall;
        internal int BossObjectId;
        internal float BossX, LeftWallX, RightWallX;
    }

    [ThreadStatic] private static BashScope _activeScope;

    internal static bool TryGetIntactWallX(Kingdom kingdom, Side side, out float wallX)
    {
        wallX = 0f;
        if (kingdom == null) return false;
        var wallObject = kingdom.intactWall?[side];
        if (wallObject == null || !wallObject.activeInHierarchy) return false;
        var wall = wallObject.GetComponent<Wall>();
        if (wall == null) return false;
        var damageable = wall._damageable;
        if (damageable == null) return false;
        var building = wall._workableBuilding;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(damageable) || Il2CppFastRead.DamageableIsDead(damageable)
            || damageable._hitPoints <= 0) return false;
        if (building != null && building._constructionBuilding != null
            && building._constructionBuilding._currentBuildPoints < building._constructionBuilding._buildPoints)
            return false;
#else
        if (damageable.isDead || damageable.hitPoints <= 0) return false;
        if (building != null && building.UnderConstruction) return false;
#endif
        wallX = wallObject.transform.position.x;
        return float.IsFinite(wallX);
    }

    [HarmonyPatch(typeof(Boss), nameof(Boss.OnAnimBashImpact))]
    internal static class BashScopePatch
    {
        [HarmonyPrefix]
        private static void Prefix(Boss __instance, out BashScope __state)
        {
            __state = _activeScope;
            _activeScope = default;
            if (ModConfig.Enabled?.Value != true || __instance == null || __instance.gameObject == null
                || Managers.Inst?.kingdom is not { } kingdom) return;

            // Snapshot both walls before the first hit, including a wall broken by this punch.
            bool hasLeftWall = TryGetIntactWallX(kingdom, Side.Left, out float leftWallX);
            bool hasRightWall = TryGetIntactWallX(kingdom, Side.Right, out float rightWallX);
            if (!hasLeftWall && !hasRightWall) return;
            _activeScope = new BashScope
            {
                Active = true,
                BossObjectId = __instance.gameObject.GetInstanceID(),
                BossX = __instance.transform.position.x,
                HasLeftWall = hasLeftWall,
                LeftWallX = leftWallX,
                HasRightWall = hasRightWall,
                RightWallX = rightWallX
            };
        }

        [HarmonyFinalizer]
        private static void Finalizer(BashScope __state) => _activeScope = __state;
    }

    internal static bool ShouldBlockActiveBash(Damageable target, GameObject damager, DamageSource source)
    {
        if (!_activeScope.Active) return false;
        if (source != DamageSource.Ogre || damager == null || target == null) return false;
        return BossWallOcclusionPolicy.ShouldBlockImpact(true, _activeScope.BossObjectId, damager.GetInstanceID(),
            target.surface == DamageSurface.Structure, _activeScope.BossX, target.transform.position.x,
            _activeScope.HasLeftWall, _activeScope.LeftWallX, _activeScope.HasRightWall, _activeScope.RightWallX);
    }

    [HarmonyPatch(typeof(Damageable), nameof(Damageable.ReceiveDamage),
        new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) })]
    internal static class DamageGuardPatch
    {
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool Prefix(Damageable __instance, ref int __0, GameObject __1, DamageSource __2)
        {
            if (!ShouldBlockActiveBash(__instance, __1, __2)) return true;
            // Zero damage too so later HarmonyX prefixes/postfixes ignore the vetoed hit.
            __0 = 0;
            return false;
        }
    }
}
