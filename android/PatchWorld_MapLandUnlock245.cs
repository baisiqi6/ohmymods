#if ANDROID && KTC_GAME_248 && !KTC_GAME_250
using HarmonyLib;
using Il2Cpp;
#endif

namespace KingdomEnhancedMod;

internal static class MapLandUnlock245Policy
{
    internal static bool Evaluate(bool requireCompletion, bool primaryStarted, bool primaryCompleted,
        bool hasAdditional, bool additionalStarted, bool additionalCompleted)
    {
        bool primaryOk = requireCompletion ? primaryCompleted : primaryStarted;
        if (!primaryOk) return false;
        if (!hasAdditional) return true;
        return requireCompletion ? additionalCompleted : additionalStarted;
    }
}

#if ANDROID && KTC_GAME_248 && !KTC_GAME_250
[HarmonyPatch(typeof(UIMainMapLand), nameof(UIMainMapLand.IsUnlockedCheck))]
internal static class UIMainMapLand_IsUnlockedCheck_245_Patch
{
    [HarmonyPrefix]
    private static bool Prefix(UIMainMapLand __instance, ref bool __result)
    {
        if (__instance == null) return true;

        bool requireCompletion = __instance._requireCompletion;
        QuestType primary = __instance._lockedByQuest;
        QuestType additional = __instance._lockedByAdditionalQuest;
        bool hasAdditional = additional != QuestType.None;

        if (requireCompletion)
        {
            bool primaryCompleted = QuestManager.GetQuestCompleted(primary);
            bool additionalCompleted = primaryCompleted && hasAdditional && QuestManager.GetQuestCompleted(additional);
            __result = MapLandUnlock245Policy.Evaluate(requireCompletion, primaryStarted: false, primaryCompleted,
                hasAdditional, additionalStarted: false, additionalCompleted);
        }
        else
        {
            bool primaryStarted = QuestManager.GetQuestStarted(primary);
            bool additionalStarted = primaryStarted && hasAdditional && QuestManager.GetQuestStarted(additional);
            __result = MapLandUnlock245Policy.Evaluate(requireCompletion, primaryStarted, primaryCompleted: false,
                hasAdditional, additionalStarted, additionalCompleted: false);
        }
        return false;
    }
}
#endif
