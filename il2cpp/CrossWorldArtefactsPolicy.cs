using System;

namespace KingdomEnhancedMod;

internal static class CrossWorldArtefactsPolicy
{
    internal const int NorseBiomeIndex = 3;
    internal const int GreeceBiomeIndex = 5;
    internal const int EgyptBiomeIndex = 6;
    internal const int CrossWorldArtefactsSyncIdMin = 30300;
    internal const int CrossWorldArtefactsSyncIdMax = 30399;
    internal const int ArtefactsPerBiome = 4;
    internal const int MaximumItemType = 12;
    internal const float ShrineClearance = 2f;

    internal static int FirstItem(int biome, bool egyptAvailable) => biome switch
    {
        NorseBiomeIndex => 1,
        GreeceBiomeIndex => 5,
        EgyptBiomeIndex when egyptAvailable => 9,
        _ => 0
    };

    internal static bool IsNativeItem(int item, int biome, bool egyptAvailable)
    {
        int first = FirstItem(biome, egyptAvailable);
        return first != 0 && item >= first && item < first + ArtefactsPerBiome;
    }

    internal static bool CanPlaceShrines(int biome, bool egyptAvailable, bool enabled, bool authority,
        bool challenge, bool stoneKeep, bool unlockedNativeItem)
        => enabled && authority && !challenge && FirstItem(biome, egyptAvailable) != 0
            && (stoneKeep || unlockedNativeItem);

    internal static int NextShrineItem(int currentIndex)
        => currentIndex is >= 1 and < ArtefactsPerBiome ? currentIndex + 1 : 1;

    internal static short DependencySyncId(int item, int slot)
    {
        if (item < 1 || item > MaximumItemType) throw new ArgumentOutOfRangeException(nameof(item));
        if (slot < 0 || slot >= 8) throw new ArgumentOutOfRangeException(nameof(slot));
        return (short)(CrossWorldArtefactsSyncIdMin + (item - 1) * 8 + slot);
    }

    internal static bool InsideTown(float x, float halfWidth, float leftWall, float rightWall)
        => halfWidth > 0f && leftWall < x - halfWidth && x + halfWidth < rightWall;

    internal static bool Overlaps(float x, float halfWidth, float low, float high)
        => x + halfWidth >= low && x - halfWidth <= high;
}
