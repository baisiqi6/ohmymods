#if !ZHUGE_CORE_ONLY
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

#if ANDROID
using Il2Cpp;
#endif

namespace KingdomEnhancedMod;

[HarmonyPatch(typeof(RollableOilBarrel), nameof(RollableOilBarrel.JobAvailable))]
internal static class RollableOilBarrel_JobAvailable_Patch
{
    private static void Postfix(RollableOilBarrel __instance, ref bool __result)
    {
        if (__result && ZhugeLiumaRuntime.IsCarriedBarrel(__instance)) __result = false;
    }
}

[HarmonyPatch(typeof(Droppable), nameof(Droppable.OnEnable))]
internal static class Droppable_OnEnable_Patch
{
    private static void Postfix(Droppable __instance) => ZhugeLiumaRuntime.OnDroppableEnabled(__instance);
}

[HarmonyPatch(typeof(Droppable), nameof(Droppable.OnDisable))]
internal static class Droppable_OnDisable_Patch
{
    private static void Prefix(Droppable __instance) => ZhugeLiumaRuntime.OnDroppableDisabled(__instance);
}

[HarmonyPatch(typeof(Droppable), nameof(Droppable.CanBePickedUp), typeof(IPickupAttributeProvider))]
internal static class Droppable_CanBePickedUp_Patch
{
    private static void Postfix(Droppable __instance, ref bool __result)
    {
        if (__result && ZhugeLiumaRuntime.IsCarriedTool(__instance)) __result = false;
    }
}

[HarmonyPatch(typeof(Droppable), nameof(Droppable.CanBePickedUpByEnemy))]
internal static class Droppable_CanBePickedUpByEnemy_Patch
{
    private static void Postfix(Droppable __instance, ref bool __result)
    {
        if (__result && ZhugeLiumaRuntime.IsCarriedTool(__instance)) __result = false;
    }
}

[HarmonyPatch(typeof(Farmhouse), nameof(Farmhouse.CurrentMaxFarmlands))]
internal static class Farmhouse_CurrentMaxFarmlands_Patch
{
    private static void Postfix(Farmhouse __instance, ref int __result)
        => __result = ZhugeMuNiuRuntime.ModifyMaxFarmlands(__instance, __result, ZhugeRuntime.IsMuNiuActive);
}

[HarmonyPatch(typeof(Farmland), nameof(Farmland.BecomeChild), typeof(Farmhouse), typeof(Farmland), typeof(Side))]
internal static class Farmland_BecomeChild_Patch
{
    private static void Postfix(Farmland __instance)
        => ZhugeMuNiuRuntime.OnFarmlandBecomeChild(__instance, Managers.Inst?.kingdom, ZhugeRuntime.IsMuNiuActive);
}

[HarmonyPatch(typeof(Farmland), nameof(Farmland.ReceiveFarming))]
internal static class Farmland_ReceiveFarming_Patch
{
    private static void Prefix(Farmland __instance, out int __state)
        => __state = ZhugeMuNiuRuntime.OnBeforeReceiveFarming(__instance);

    private static void Postfix(Farmland __instance, int __state)
        => ZhugeMuNiuRuntime.OnAfterReceiveFarming(__instance, __state);
}

[HarmonyPatch(typeof(Kingdom), nameof(Kingdom.ReassignFarms))]
internal static class Kingdom_ReassignFarms_Patch
{
    private static void Prefix(Kingdom __instance, out List<Farmland> __state)
    {
        __state = null;
        if (!ZhugeRuntime.IsMuNiuActive) return;
        __state = new List<Farmland>(2);
        ZhugeMuNiuRuntime.OnPreReassignFarms(__instance, __state);
    }

    private static void Finalizer(Kingdom __instance, List<Farmland> __state)
    {
        if (__state != null) ZhugeMuNiuRuntime.OnPostReassignFarms(__instance, __state);
    }
}

[HarmonyPatch(typeof(Kingdom), nameof(Kingdom.GetClosestFarmland), typeof(float))]
internal static class Kingdom_GetClosestFarmland_Patch
{
    private static void Postfix(Kingdom __instance, float __0, ref Farmland __result)
        => __result = ZhugeMuNiuRuntime.FilterClosestFarmland(__instance, __0, __result);
}

[HarmonyPatch(typeof(OilBarrel), nameof(OilBarrel.HitObject), typeof(GameObject), typeof(bool))]
internal static class OilBarrel_HitObject_Patch
{
    private static void Prefix(OilBarrel __instance, bool __1) => ZhugeEastWindRuntime.BeginOilBarrelHit(__instance, __1);
    private static void Finalizer(OilBarrel __instance) => ZhugeEastWindRuntime.EndOilBarrelHit(__instance);
}

[HarmonyPatch(typeof(SpilledOilPool), nameof(SpilledOilPool.Ignite))]
internal static class SpilledOilPool_Ignite_Patch
{
    private static void Prefix(SpilledOilPool __instance) => ZhugeEastWindRuntime.BeginSpilledOilIgnite(__instance);
    private static void Finalizer(SpilledOilPool __instance) => ZhugeEastWindRuntime.EndSpilledOilIgnite(__instance);
}

[HarmonyPatch(typeof(ManualAttackObject), nameof(ManualAttackObject.OnEnable))]
internal static class ManualAttackObject_OnEnable_Patch
{
    private static void Postfix(ManualAttackObject __instance)
    {
#if MONO
        var area = __instance as DamagingArea;
#else
        var area = __instance?.TryCast<DamagingArea>();
#endif
        if (area != null) ZhugeEastWindRuntime.OnDamagingAreaEnabled(area);
    }
}
#endif
