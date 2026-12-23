#if KTC_GAME_248 || KTC_GAME_250
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

public static class PatchRoles_JavelinFissionFix
{
    private static bool ShouldBlockPeasantJavelinPickup(Droppable droppable)
    {
        if (droppable == null || droppable.parentShopRef != null) return false;
        if (!droppable.CompareTag("Javelin")) return false;

        GameObject dropper = droppable.dropper;
        bool dropperIsArrow = dropper != null && dropper.TryGetComponent<Arrow>(out _);
        bool dropperIsCharacter = !dropperIsArrow && dropper != null && dropper.TryGetComponent<Character>(out _);
        return !JavelinPickupPolicy.CanPeasantPickupJavelin(
            false, dropperIsArrow, dropperIsCharacter, JavelinPickupPolicy.HasUnarmedJavelinThrower);
    }

    private static bool AllowToolPickup(Peasant peasant, DroppableTool tool)
    {
        if (ModConfig.Enabled?.Value != true || !ShouldBlockPeasantJavelinPickup(tool)) return true;

        // Native SetDroppableTarget(null) also clears claims that belong to another unit.
        if (peasant != null && peasant._target == tool)
        {
            if (tool.friendlyClaimer == peasant.gameObject) tool.friendlyClaimer = null;
            peasant._target = null;
        }
        return false;
    }

    private static void SyncUnarmed(JavelinThrower thrower, bool hasJavelin)
        => JavelinPickupPolicy.SyncUnarmed(thrower.GetInstanceID(), thrower.isActiveAndEnabled, hasJavelin);

    private static void ReleasePreviousTargetIfOwned(JavelinThrower thrower, Droppable next)
    {
        var previous = thrower._targetJavelinTool;
        if (previous == null)
        {
            // Unity compares destroyed objects equal to null, though the reference can remain.
            if (previous is not null) thrower._targetJavelinTool = null;
            return;
        }

        bool sameAsNext = previous == next;
        bool ownedBySelf = !sameAsNext && previous.friendlyClaimer == thrower.gameObject;
        var action = JavelinPickupPolicy.DecidePreviousTargetRelease(true, sameAsNext, ownedBySelf);
        if (action == TargetReleaseAction.Keep) return;
        if (action == TargetReleaseAction.ClearClaimAndTarget) previous.friendlyClaimer = null;
        thrower._targetJavelinTool = null;
    }

    [HarmonyPatch]
    private static class Hooks
    {
        [HarmonyPatch(typeof(Arrow), "HitObject", new[] { typeof(GameObject), typeof(bool) })]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool BeforeArrowHit(Arrow __instance)
        {
            if (ModConfig.Enabled?.Value != true || __instance == null) return true;

            var projectile = __instance.gameObject;
            bool activeSelf = projectile != null && projectile.activeSelf;
            return !JavelinPickupPolicy.ShouldBlockDuplicateJavelinHit(
                __instance._droppableTool != null, __instance._hasHit, activeSelf);
        }

        [HarmonyPatch(typeof(Arrow), "HitObject", new[] { typeof(GameObject), typeof(bool) })]
        [HarmonyPostfix, HarmonyPriority(Priority.First)]
        private static void AfterArrowHit(Arrow __instance, bool __runOriginal)
        {
            if (!__runOriginal || ModConfig.Enabled?.Value != true || __instance == null) return;

            var projectile = __instance.gameObject;
            bool activeSelf = projectile != null && projectile.activeSelf;
            if (JavelinPickupPolicy.ShouldMarkJavelinHit(__instance._droppableTool != null, activeSelf))
                __instance._hasHit = true;
        }

        [HarmonyPatch(typeof(Peasant), nameof(Peasant.CanPickupDroppable), new[] { typeof(Droppable) })]
        [HarmonyPostfix]
        private static void AfterCanPickupDroppable(Droppable droppable, ref bool __result)
        {
            if (!__result || ModConfig.Enabled?.Value != true) return;
            if (ShouldBlockPeasantJavelinPickup(droppable)) __result = false;
        }

        [HarmonyPatch(typeof(Peasant), "HandleToolPickup", new[] { typeof(DroppableTool) })]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool BeforePeasantPickup(Peasant __instance, DroppableTool tool)
            => AllowToolPickup(__instance, tool);

        [HarmonyPatch(typeof(WarriorPeasant), "HandleToolPickup", new[] { typeof(DroppableTool) })]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool BeforeWarriorPeasantPickup(WarriorPeasant __instance, DroppableTool tool)
            => AllowToolPickup(__instance, tool);

        [HarmonyPatch(typeof(JavelinThrower), "OnEnable")]
        [HarmonyPostfix]
        private static void AfterThrowerEnabled(JavelinThrower __instance)
        {
            if (__instance != null) SyncUnarmed(__instance, __instance._hasJavelin);
        }

        [HarmonyPatch(typeof(JavelinThrower), "OnDisable")]
        [HarmonyPrefix]
        private static void BeforeThrowerDisabled(JavelinThrower __instance)
        {
            if (ModConfig.Enabled?.Value == true && __instance != null && NetworkBigBoss.HasWorldAuth)
                ReleasePreviousTargetIfOwned(__instance, null);
        }

        [HarmonyPatch(typeof(JavelinThrower), "OnDisable")]
        [HarmonyPostfix]
        private static void AfterThrowerDisabled(JavelinThrower __instance)
        {
            if (__instance != null) JavelinPickupPolicy.RemoveUnarmed(__instance.GetInstanceID());
        }

        [HarmonyPatch(typeof(JavelinThrower), "SetHasJavelin", new[] { typeof(bool), typeof(bool) })]
        [HarmonyPostfix]
        private static void AfterSetHasJavelin(JavelinThrower __instance, bool hasJavelin)
        {
            if (__instance != null) SyncUnarmed(__instance, hasJavelin);
        }

        [HarmonyPatch(typeof(JavelinThrower), nameof(JavelinThrower.SetDroppableTarget), new[] { typeof(Droppable) })]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool BeforeSetDroppableTarget(JavelinThrower __instance, Droppable droppable)
        {
            if (ModConfig.Enabled?.Value != true || __instance == null) return true;

            bool nextIsNull = droppable == null;
            if (nextIsNull || __instance._hasJavelin || droppable.CompareTag("Javelin"))
                ReleasePreviousTargetIfOwned(__instance, droppable);
            return !JavelinPickupPolicy.ShouldSkipNativeSetTarget(nextIsNull);
        }

        [HarmonyPatch(typeof(PoolManager), nameof(PoolManager.InitPools))]
        [HarmonyPostfix]
        private static void AfterInitPools() => JavelinPickupPolicy.ClearUnarmed();

        [HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
        [HarmonyPrefix]
        private static void BeforePrepareUnload() => JavelinPickupPolicy.ClearUnarmed();
    }
}
#endif
