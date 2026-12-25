using System;

namespace KingdomEnhancedMod;

public enum UnifiedWaveKind { Unsupported, Regular, BloodMoon, Retaliation }

public readonly struct UnifiedEnemySupplement
{
    public readonly int Crushers, Knights, Archers, BossWithStealers, GauntletBosses;

    public UnifiedEnemySupplement(int crushers, int knights, int archers, int bossWithStealers, int gauntletBosses)
    {
        Crushers = crushers;
        Knights = knights;
        Archers = archers;
        BossWithStealers = bossWithStealers;
        GauntletBosses = gauntletBosses;
    }
}

public static class UnifiedBiomeEnemiesPolicy
{
    public const int ArchersPerKnight = 5;
    public const int MaxCrushers = 6, MaxKnights = 4, MaxBossWithStealers = 3, MaxGauntletBosses = 3;

    public static readonly string[] TargetPoolPrefabNames =
    {
        "GreedProjectile", "CrownStealer", "DroppableBossGauntlet", "DroppableBossMask",
        "Crusher", "GreedKnight", "GreedArcher", "BossWithCrownstealer"
    };

    public static bool IsExcludedEnemyName(string prefabName) =>
        string.Equals(prefabName, "Lurker", StringComparison.OrdinalIgnoreCase);

    public static int ComputeEffectiveDay(int actualDay, float timelineSpeed)
    {
        float speed = float.IsFinite(timelineSpeed) && timelineSpeed > 1f ? timelineSpeed : 1f;
        return (int)Math.Min(int.MaxValue, Math.Round(Math.Max(0, actualDay) * speed, MidpointRounding.ToEven));
    }

    public static UnifiedEnemySupplement ComputeSupplement(UnifiedWaveKind waveKind, int effectiveDay,
        float countMultiplier, int existingCrushers, int existingKnights, int existingArchers,
        int existingBossWithStealers, int existingGauntletBosses)
    {
        if (effectiveDay < 0) return default;
        int crushers = 0, knights = 0, bossesWithStealers = 0, gauntletBosses = 0;
        int day = effectiveDay;
        switch (waveKind)
        {
            case UnifiedWaveKind.Retaliation:
                crushers = day >= 35 ? 3 : day >= 20 ? 2 : day >= 8 ? 1 : 0;
                knights = day >= 35 ? 2 : day >= 15 ? 1 : 0;
                break;
            case UnifiedWaveKind.BloodMoon:
                crushers = day >= 40 ? 3 : day >= 25 ? 2 : day >= 12 ? 1 : 0;
                knights = day >= 35 ? 2 : day >= 15 ? 1 : 0;
                bossesWithStealers = day >= 45 ? 2 : day >= 25 ? 1 : 0;
                gauntletBosses = day >= 50 ? 2 : day >= 30 ? 1 : 0;
                break;
            case UnifiedWaveKind.Regular:
                crushers = day >= 35 ? 2 : day >= 18 ? 1 : 0;
                knights = day >= 45 ? 2 : day >= 22 ? 1 : 0;
                bossesWithStealers = day >= 35 ? 1 : 0;
                gauntletBosses = day >= 40 ? 1 : 0;
                break;
            default:
                return default;
        }

        float scale = float.IsFinite(countMultiplier) && countMultiplier > 1f ? countMultiplier : 1f;
        crushers = existingCrushers <= 0 ? ScaleCount(crushers, scale, MaxCrushers) : 0;
        knights = existingKnights <= 0 ? ScaleCount(knights, scale, MaxKnights) : 0;
        int archers = existingArchers <= 0 ? knights * ArchersPerKnight : 0;
        bossesWithStealers = existingBossWithStealers <= 0 ? ScaleCount(bossesWithStealers, scale, MaxBossWithStealers) : 0;
        gauntletBosses = existingGauntletBosses <= 0 ? ScaleCount(gauntletBosses, scale, MaxGauntletBosses) : 0;
        return new UnifiedEnemySupplement(crushers, knights, archers, bossesWithStealers, gauntletBosses);
    }

    private static int ScaleCount(int baseCount, float scale, int maxCount)
    {
        if (baseCount <= 0) return 0;
        double rounded = Math.Round(baseCount * scale, MidpointRounding.ToEven);
        return (int)Math.Clamp(rounded, baseCount, maxCount);
    }
}
