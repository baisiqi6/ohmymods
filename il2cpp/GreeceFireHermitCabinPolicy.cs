namespace KingdomEnhancedMod;

internal static class GreeceFireHermitCabinPolicy
{
    internal const int TargetLand = 11;
    internal const int FireHermitTypeId = 6;

    internal static bool IsEligibleScene(bool modEnabled, int biomeIndex, int greeceBiomeIndex, int land,
        bool isOnline, bool hasWorldAuth, int currentChallenge)
        => land == TargetLand && IsEligibleMapIcon(modEnabled, biomeIndex, greeceBiomeIndex,
            isOnline, hasWorldAuth, currentChallenge);

    internal static bool IsEligibleMapIcon(bool modEnabled, int biomeIndex, int greeceBiomeIndex,
        bool isOnline, bool hasWorldAuth, int currentChallenge)
        => modEnabled && biomeIndex == 5 && biomeIndex == greeceBiomeIndex
            && !isOnline && hasWorldAuth && currentChallenge == 0;

    internal static bool ShouldUsePostLossCoinCost(int nativeHermitPosition) => nativeHermitPosition != 0;

    internal static bool CanPayCabin(int nativeHermitPosition, bool hasLiveFireHermitInScene)
        => !hasLiveFireHermitInScene && nativeHermitPosition is 0 or 1 or 4;
}
