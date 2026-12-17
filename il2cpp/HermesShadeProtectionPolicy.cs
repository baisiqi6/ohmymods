using System;

namespace KingdomEnhancedMod;

internal static class HermesShadeProtectionPolicy
{
    internal const int DefaultHermesSoulCount = 7;
    internal const int AllShadesCollectedQuestStep = 8;
    internal const int CharonReadyQuestStep = 9;

    internal static bool ShouldAllowPurseRefill(bool hasWorldAuth, bool isGreeceBiome, bool questCompleted, int questStep)
        => hasWorldAuth && isGreeceBiome && !questCompleted
            && questStep > -CharonReadyQuestStep && questStep < CharonReadyQuestStep;

    internal static int ComputePurseRefillTarget(int totalCost, int dockCollectedSouls, int p2Shades)
    {
        int required = totalCost > 0 ? totalCost : DefaultHermesSoulCount;
        return Math.Max(0, required - Math.Max(0, dockCollectedSouls) - Math.Max(0, p2Shades));
    }

    internal static int ResolveRefillQuestStep(bool questStarted, int currentQuestStep)
    {
        if (currentQuestStep <= -CharonReadyQuestStep || currentQuestStep >= CharonReadyQuestStep)
            return currentQuestStep;
        return questStarted ? AllShadesCollectedQuestStep : -AllShadesCollectedQuestStep;
    }

    internal static bool ResolveBagStackFlag(bool isShade, int nthCoin, int visualCoinLimit)
        => isShade || nthCoin < visualCoinLimit;

    internal static bool ShouldInterceptBagTrigger(bool isShade) => isShade;

    internal static bool ShouldRunEmergencyDockFallback(bool hasWorldAuth, bool questCompleted, int questStep)
        => hasWorldAuth && !questCompleted
            && (questStep == AllShadesCollectedQuestStep || questStep == -AllShadesCollectedQuestStep);

    internal static int ComputeMissingDockShades(int totalCost, int collectedSouls, int p1Shades, int p2Shades,
        int uncollectedOnIsland)
    {
        int required = totalCost > 0 ? totalCost : DefaultHermesSoulCount;
        int accounted = Math.Max(0, collectedSouls) + Math.Max(0, p1Shades)
            + Math.Max(0, p2Shades) + Math.Max(0, uncollectedOnIsland);
        return Math.Max(0, required - accounted);
    }
}
