using HarmonyLib;

namespace KingdomEnhancedMod;

// Actual 2.4: Embarkee.SetEmbarkableTarget 0x4fd4c0 (380 bytes) and Embarkee.Embark 0x4fc500
// (477 bytes) are unique long bodies and neither checks component.enabled. Knight's
// __EmbarkArchers_d__248.MoveNext calls SetEmbarkableTarget(-1) directly, bypassing CanEmbark,
// so the native eligibility predicates alone cannot keep a paid hero off a boat.
//
// The hooks are read-only gates. Assignment, a non-null boarding target, or a boarding call is refused
// only when the embarkee is confirmed to belong to a live purchased career in the current
// island/world (registered candidate identity, never a wrapper guess). Null-target cleanup stays
// available for the native OnDisable/Unregister path, and every other unit keeps the native
// behaviour. The predicates never Tick, never borrow or release an embarkee, never disable or
// restore anything, never clear a target and never redistribute the registrar; they only read
// the existing purchase tables.
internal static class HeroBoardingPolicy
{
    internal static bool BlocksCanEmbark(Archer actor)
    {
        if (actor == null) return false;
        var embarkee = actor._embarkee;
        return HeroRecruitment.IsProtectedEmbarkeeCareer(embarkee) && !embarkee.IsEmbarked;
    }

    internal static bool BlocksTarget(Embarkee embarkee, Embarkable target)
        => target != null && HeroRecruitment.IsProtectedEmbarkeeCareer(embarkee, duringLoad: true);

    // Native ApplyData restores an old passenger by assigning its original fields directly and
    // calling Embark before load finalization. Keep that existing load path, while the score
    // and non-null target gates still reject new assignments once the binding is known.
    internal static bool BlocksEmbark(Embarkee embarkee)
        => HeroRecruitment.IsProtectedEmbarkeeCareer(embarkee);

    internal static int AssignmentScore(Embarkee embarkee, int nativeScore)
    {
        // ApplyAssignments disembarks a non-stowaway whose assignment is refused. Preserve
        // native restoration of a ship passenger from an older save, without admitting new ones.
        return nativeScore < 100000 && HeroRecruitment.IsProtectedEmbarkeeCareer(embarkee, duringLoad: true)
            && !embarkee.IsEmbarked
            ? 100000 : nativeScore;
    }

#if !ANDROID
    [HarmonyPatch(typeof(Archer), "get_CanEmbark")]
    internal static class CanEmbarkPatch
    {
        [HarmonyPostfix]
        private static void After(Archer __instance, ref bool __result)
        {
            if (__result && BlocksCanEmbark(__instance)) __result = false;
        }
    }
#endif

#if IL2CPP || MONO
    // Same native scoring target as FleetGreekSquads. Gate the inputs to the assignment
    // algorithm as well as its application, so a newly enabled hero cannot claim an ordinary
    // passenger's place. Android's existing one-target registration uses the scoring hook
    // instead of the narrower Archer getter, which cannot cover other paid career forms.
    [HarmonyPatch(typeof(EmbarkableRegistrar), nameof(EmbarkableRegistrar.CalculateEmbarkeeScore),
        new[] { typeof(int), typeof(int) })]
#if ANDROID
    internal static class CanEmbarkPatch
#else
    internal static class ScorePatch
#endif
    {
        [HarmonyPostfix]
        private static void After(EmbarkableRegistrar __instance, int __0, ref int __result)
        {
            try
            {
                var units = __instance?._tempUnitCache;
                if (units != null && (uint)__0 < (uint)units.Count)
                    __result = AssignmentScore(units[__0], __result);
            }
            catch { } // An unavailable native cache is not proof of a paid owner.
        }
    }
#endif

    [HarmonyPatch(typeof(Embarkee), nameof(Embarkee.SetEmbarkableTarget),
        new[] { typeof(Embarkable), typeof(int) })]
    internal static class TargetPatch
    {
#if MONO
        [HarmonyPrepare]
        private static bool Prepare()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Knight), "EmbarkArchers", "_EmbarkArchers") != null;
#endif
        [HarmonyPrefix]
        private static bool Before(Embarkee __instance, Embarkable __0) => !BlocksTarget(__instance, __0);
    }

    [HarmonyPatch(typeof(Embarkee), nameof(Embarkee.Embark), new System.Type[0])]
    internal static class EmbarkPatch
    {
        [HarmonyPrefix]
        private static bool Before(Embarkee __instance) => !BlocksEmbark(__instance);
    }
}
