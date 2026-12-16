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
    private static void Prefix(Droppable __instance)
    {
        FarmSpecialistCitizen.OnDroppableDisabled(__instance);
        ZhugeLiumaRuntime.OnDroppableDisabled(__instance);
    }
}

[HarmonyPatch(typeof(Droppable), nameof(Droppable.CanBePickedUp), typeof(IPickupAttributeProvider))]
internal static class Droppable_CanBePickedUp_Patch
{
    private static void Postfix(Droppable __instance, IPickupAttributeProvider __0, ref bool __result)
    {
        if (__result && (ZhugeLiumaRuntime.IsCarriedTool(__instance)
            || FarmSpecialistCitizen.ShouldBlockToolPickup(__instance, __0)))
            __result = false;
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
        => __result = ZhugeMuNiuRuntime.ModifyMaxFarmlands(__instance, __result);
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
    private static void Prefix(Kingdom __instance, out (List<Farmland> Fields, List<Farmer> Farmers) __state)
    {
        __state = default;
        if (!FarmSpecialistCitizen.HasCitizens) return;
        __state = (new List<Farmland>(), new List<Farmer>());
        FarmSpecialistCitizen.OnPreReassignFarms(__instance, __state.Farmers);
        ZhugeMuNiuRuntime.OnPreReassignFarms(__instance, __state.Fields);
    }

    private static void Finalizer(Kingdom __instance, (List<Farmland> Fields, List<Farmer> Farmers) __state)
    {
        if (__state.Farmers == null) return;
        FarmSpecialistCitizen.OnPostReassignFarms(__instance, __state.Farmers);
        ZhugeMuNiuRuntime.OnPostReassignFarms(__instance, __state.Fields);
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

[HarmonyPatch(typeof(Character), nameof(Character.Promote), typeof(DroppableTool), typeof(IUnitController))]
internal static class Character_Promote_FarmSpecialist_Patch
{
    private static void Postfix(DroppableTool __0, Character __result)
        => FarmSpecialistCitizen.OnCharacterPromoted(__0, __result);
}

[HarmonyPatch(typeof(Character), nameof(Character.DropItem))]
internal static class Character_DropItem_FarmSpecialist_Patch
{
    private static void Postfix(Character __instance, Droppable __result)
        => FarmSpecialistCitizen.OnCharacterDropItem(__instance, __result);
}

[HarmonyPatch(typeof(Character), nameof(Character.Demote), new System.Type[0])]
internal static class Character_Demote_FarmSpecialist_Patch
{
    private static void Prefix(Character __instance) => FarmSpecialistCitizen.OnCharacterDemote(__instance);
}

[HarmonyPatch(typeof(Character), "HandleOnReceiveDamage", typeof(int), typeof(GameObject), typeof(DamageSource))]
internal static class Character_HandleOnReceiveDamage_FarmSpecialist_Patch
{
    private static void Prefix(Character __instance, int __0, out FarmSpecialistCitizen.DamageShieldState __state)
        => FarmSpecialistCitizen.OnCharacterPreReceiveDamage(__instance, __0, out __state);

    [HarmonyFinalizer]
    private static System.Exception Finalizer(Character __instance, FarmSpecialistCitizen.DamageShieldState __state,
        System.Exception __exception)
    {
        FarmSpecialistCitizen.OnCharacterPostReceiveDamage(__instance, __state);
        return __exception;
    }
}

[HarmonyPatch(typeof(Farmer), "OnEnable")]
internal static class Farmer_OnEnable_FarmSpecialist_Patch
{
    private static void Postfix(Farmer __instance) => FarmSpecialistCitizen.OnFarmerEnabled(__instance);
}

[HarmonyPatch(typeof(Farmer), "OnDisable")]
internal static class Farmer_OnDisable_FarmSpecialist_Patch
{
    private static void Prefix(Farmer __instance) => FarmSpecialistCitizen.OnFarmerDisabled(__instance);
}

[HarmonyPatch(typeof(Farmer), nameof(Farmer.IsAvailable))]
internal static class Farmer_IsAvailable_FarmSpecialist_Patch
{
    private static void Postfix(Farmer __instance, ref bool __result)
    {
        if (__result && FarmSpecialistCitizen.IsSpecialist(__instance)) __result = false;
    }
}

[HarmonyPatch(typeof(Farmer), nameof(Farmer.AssignToFarm), typeof(Farmland))]
internal static class Farmer_AssignToFarm_FarmSpecialist_Patch
{
    private static bool Prefix(Farmer __instance) => !FarmSpecialistCitizen.IsSpecialist(__instance);
}

[HarmonyPatch(typeof(Farmer), nameof(Farmer.HasEmbarkableTarget))]
internal static class Farmer_HasEmbarkableTarget_FarmSpecialist_Patch
{
    private static void Postfix(Farmer __instance, ref bool __result)
    {
        if (__result && FarmSpecialistCitizen.IsSpecialist(__instance)) __result = false;
    }
}

[HarmonyPatch(typeof(Embarkee), "get_CanEmbark")]
internal static class Embarkee_CanEmbark_FarmSpecialist_Patch
{
    private static void Postfix(Embarkee __instance, ref bool __result)
    {
        if (__result && FarmSpecialistCitizen.IsProtectedEmbarkee(__instance)) __result = false;
    }
}

#if KTC_GAME_248 || KTC_GAME_250 || MONO

[HarmonyPatch(typeof(Farmer), "TryPickupPapyrusTool", typeof(DroppableTool))]
internal static class Farmer_TryPickupPapyrusTool_FarmSpecialist_Patch
{
    private static bool Prefix(Farmer __instance) => !FarmSpecialistCitizen.IsSpecialist(__instance);

    private static void Postfix(Farmer __instance, ref bool __result)
    {
        if (__result && FarmSpecialistCitizen.IsSpecialist(__instance)) __result = false;
    }
}

[HarmonyPatch(typeof(Farmer), nameof(Farmer.CanPickupDroppable), typeof(Droppable))]
internal static class Farmer_CanPickupDroppable_FarmSpecialist_Patch
{
    private static void Postfix(Farmer __instance, ref bool __result)
    {
        if (__result && FarmSpecialistCitizen.IsSpecialist(__instance)) __result = false;
    }
}
#endif
#endif
