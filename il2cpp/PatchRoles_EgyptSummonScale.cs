using System;
using HarmonyLib;

namespace KingdomEnhancedMod;

[HarmonyPatch(typeof(WarriorGhostLeader), nameof(WarriorGhostLeader.OnEnable))]
internal static class PatchRoles_EgyptSummonScale
{
    internal const float AnubisWarriorScaleY = 0.775f;

    internal static bool IsEgyptAnubisSummonName(string name)
        => !string.IsNullOrEmpty(name) && name.StartsWith("Anubis_Warrior_egypt", StringComparison.Ordinal);

    [HarmonyPostfix]
    private static void OnEnable_Postfix(WarriorGhostLeader __instance)
    {
        if (__instance == null || __instance.gameObject == null) return;

        try
        {
            if (!IsEgyptAnubisSummonName(__instance.gameObject.name)) return;

            Mover mover = __instance._mover != null ? __instance._mover : __instance.GetComponent<Mover>();
            GreekScaleScope.ApplyYEgypt(__instance.transform, AnubisWarriorScaleY);
            if (mover != null) GreekScaleScope.RegisterEgypt(mover, AnubisWarriorScaleY);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[EgyptSummonScale] " + e);
        }
    }
}
