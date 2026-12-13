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

    internal static string NormalizePrefabPath(string path) => path?.Trim().Replace('\\', '/');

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
