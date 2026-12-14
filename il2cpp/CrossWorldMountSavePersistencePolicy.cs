using System;

namespace KingdomEnhancedMod;

internal enum SwampEggRecoveryDecision
{
    None,
    SpawnGemLocked,
    SpawnCoinLocked,
}

internal static class CrossWorldMountSavePersistencePolicy
{
    internal const string SwampTemplePrefabPath = "Prefabs/Environment/MountAreas/Temple";
    internal const string SwampEggPrefabPath = "Prefabs/Environment/MountAreas/Egg";
    internal const int SwampLizardSteedTypeId = 2;
    internal const float SwampEggOffsetFromTempleX = 2.33f - 2.51f;
    internal const float SwampEggOffsetFromTempleY = 0.85f;
    internal const float SwampEggOffsetFromTempleZ = 1.40f;
    internal const int SkeletonHorseSteedTypeId = 45;
    internal const int SkeletonHorseGemPrice = 3;
    internal const string SkeletonHorseFacilityName = "Steed_SkeletonHorse_Egypt";
    internal const string SkeletonHorseTriggerName = "SteedSpawnTrigger";
    internal const int EgyptGreekMountGemPrice = 3;

    internal static bool IsEgyptGreekMountIsland(int biomeIndex, int physicalLand)
        => biomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex
            && physicalLand == MountIslandSplitPolicy.EgyptTertiaryLand;

    // SteedPosition.GemLocked is the only first-payment state. CoinLocked is native post-loss rehire.
    internal static bool ShouldSetEgyptGreekMountGemPrice(int position) => position == 0;

    internal static bool UseNightChariot(int dayPosition, int nightPosition)
        => dayPosition == 0 && nightPosition != 0;

    internal static string NormalizePrefabPath(string path) => path?.Trim().Replace('\\', '/');

    internal static bool ShouldUpdateSkeletonHorsePrice(bool currencyIsGems, int price) => currencyIsGems && price == 0;

    internal static bool IsSkeletonHorseFacilityName(string name)
    {
        string path = NormalizePrefabPath(name);
        if (string.IsNullOrEmpty(path)) return false;
        string leaf = path.Substring(path.LastIndexOf('/') + 1).TrimStart();
        const string cloneSuffix = "(Clone)";
        if (leaf.EndsWith(cloneSuffix, StringComparison.Ordinal))
            leaf = leaf.Substring(0, leaf.Length - cloneSuffix.Length).TrimEnd();
        return string.Equals(leaf, SkeletonHorseFacilityName, StringComparison.Ordinal);
    }

    internal static bool ShouldRejectPooledSaveLoad(string requestedPrefabPath, ulong requestedPrefabPointer,
        ulong poolPrefabPointer, string poolPersistentPath)
    {
        string requestedPath = NormalizePrefabPath(requestedPrefabPath);
        if (string.IsNullOrEmpty(requestedPath)) return false;
        if (requestedPrefabPointer != 0 && poolPrefabPointer != 0)
            return requestedPrefabPointer != poolPrefabPointer;

        string poolPath = NormalizePrefabPath(poolPersistentPath);
        return !string.IsNullOrEmpty(poolPath)
            && !string.Equals(requestedPath, poolPath, StringComparison.OrdinalIgnoreCase);
    }

    internal static SwampEggRecoveryDecision EvaluateSwampEggRecovery(bool modEnabled, bool isLand13Scope,
        bool fromSave, bool hasTempleAnchor, bool hasExistingEggSteedSpawn, int steedStatusPosition,
        bool hasLiveLizardOnIsland, bool grantedOnOtherLand)
    {
        if (!modEnabled || !isLand13Scope || !fromSave || !hasTempleAnchor || hasExistingEggSteedSpawn
            || hasLiveLizardOnIsland || grantedOnOtherLand)
            return SwampEggRecoveryDecision.None;

        return steedStatusPosition switch
        {
            0 => SwampEggRecoveryDecision.SpawnGemLocked,
            1 => SwampEggRecoveryDecision.SpawnCoinLocked,
            _ => SwampEggRecoveryDecision.None,
        };
    }
}
