#if BIE || ANDROID
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
#if IL2CPP
#if ANDROID
using BlueprintList = Il2CppSystem.Collections.Generic.List<Il2Cpp.EnemyBlueprint>;
#else
using BlueprintList = Il2CppSystem.Collections.Generic.List<EnemyBlueprint>;
#endif
#else
using BlueprintList = System.Collections.Generic.List<EnemyBlueprint>;
#endif
using static KingdomEnhancedMod.UnifiedBiomeEnemiesPolicy;

namespace KingdomEnhancedMod;

internal static class PatchWorld_UnifiedBiomeEnemies
{
    private static readonly string[] PoolSources =
    {
        "Object Pools/Greece", "Object Pools/Norselands", "Object Pools/OakAndBirch"
    };

    private static readonly HashSet<string> ReportedErrors = new();
    private static PoolManager _reportedManager;
    private static BiomeData _reportedBiome;

    // Public lifecycle hooks also cover native calls that bypass the InitPools detour.
    [HarmonyPatch(typeof(PoolManager))]
    private static class PoolHooks
    {
        [HarmonyPostfix, HarmonyPatch("InitPools")]
        private static void InitPools(PoolManager __instance) => EnsureUnifiedEnemyPools(__instance);

        [HarmonyPostfix, HarmonyPatch("Init")]
        private static void Init(PoolManager __instance) => EnsureUnifiedEnemyPools(__instance);

        [HarmonyPostfix, HarmonyPatch("ResetPools")]
        private static void ResetPools(PoolManager __instance) => EnsureUnifiedEnemyPools(__instance);

        [HarmonyPostfix, HarmonyPatch("OnLevelLoaded")]
        private static void OnLevelLoaded(PoolManager __instance) => EnsureUnifiedEnemyPools(__instance);
    }

    private static void EnsureUnifiedEnemyPools(PoolManager pm)
    {
        try
        {
            // Always register empty zero-preload native pools so coop catchup, save loads, and
            // mid-session toggles never hit missing pools even when ModConfig.Enabled starts off.
            if (pm == null || !pm.isActiveAndEnabled
                || pm.cachedPools == null || pm.cachedNamePoolPairs == null || pm.cachedSyncIdPoolPairs == null
                || BiomeHolder.Inst == null || BiomeHolder.Inst.LoadedBiome == null) return;

            // Init can return before main scene pools are built. OnLevelLoaded must still
            // see an empty native cache so it can initialize the vanilla pools.
            if (pm.cachedPools.Count == 0) return;

            var biome = BiomeHolder.Inst.LoadedBiome;
            if (_reportedManager != pm || _reportedBiome != biome)
            {
                _reportedManager = pm;
                _reportedBiome = biome;
                ReportedErrors.Clear();
            }

            // Zero-preload pools remain available to queued waves and both peers even when the option is off.
            bool complete = true;
            foreach (string name in TargetPoolPrefabNames)
            {
                if (!pm.cachedNamePoolPairs.TryGetValue(name, out var pool) || pool == null
                    || !IsPrefabPoolReady(pool.prefab) || !ExtraDependencyReady(pm, name, pool.prefab))
                {
                    complete = false;
                    break;
                }
            }
            if (complete) return;

            var collections = new BiomeObjectPools[PoolSources.Length];
            for (int i = 0; i < collections.Length; i++)
                collections[i] = Resources.Load<BiomeObjectPools>(PoolSources[i]);

            var added = new List<string>();
            foreach (string name in TargetPoolPrefabNames)
            {
                if (pm.cachedNamePoolPairs.TryGetValue(name, out var existing) && existing != null
                    && IsPrefabPoolReady(existing.prefab))
                {
                    EnsureExtraDependency(pm, name, existing.prefab, collections, added);
                    continue;
                }

                var template = FindTemplate(collections, name);
                if (template == null)
                {
                    Report(name, "native pool definition missing");
                    continue;
                }
                EnsureExtraDependency(pm, name, template.prefab, collections, added);
                RegisterPool(pm, template, added);
            }

            if (added.Count > 0)
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[UnifiedBiomeEnemies] Pools: " + string.Join(", ", added));
        }
        catch (Exception e)
        {
            Report("pools", "registration failed", e);
        }
    }

    private static Pool FindTemplate(BiomeObjectPools[] collections, string name)
    {
        if (IsExcludedEnemyName(name)) return null;
        foreach (var collection in collections)
        {
            if (collection == null || collection.biomeObjectPools == null) continue;
            foreach (var pool in collection.biomeObjectPools)
                if (pool != null && pool.prefab != null && pool.prefab.name == name) return pool;
        }
        return null;
    }

    private static GameObject ExtraDependency(string name, GameObject prefab)
    {
        if (prefab == null) return null;
        prefab = BiomeData.GetAssetSwap(prefab) ?? prefab;
        if (name == "GreedArcher") return prefab.GetComponent<GreedArcher>()?._arrowAttack?._arrowPrefab?.gameObject;
        if (name == "CrownStealer") return prefab.GetComponent<CrownStealer>()?.gooSpawner?.prefab?.gameObject;
        return null;
    }

    private static bool ExtraDependencyReady(PoolManager pm, string name, GameObject prefab)
    {
        var dependency = ExtraDependency(name, prefab);
        if (dependency == null || IsExcludedEnemyName(dependency.name)) return true;
        var effective = BiomeData.GetAssetSwap(dependency) ?? dependency;
        var pool = Pool.GetPoolFromPrefabAsset(effective);
        return pool != null && pool.prefab != null
            && pm.cachedNamePoolPairs.TryGetValue(pool.prefab.name, out var named) && named == pool;
    }

    private static void EnsureExtraDependency(PoolManager pm, string name, GameObject prefab,
        BiomeObjectPools[] collections, List<string> added)
    {
        var dependency = ExtraDependency(name, prefab);
        if (dependency == null || IsExcludedEnemyName(dependency.name)
            || ExtraDependencyReady(pm, name, prefab)) return;
        dependency = BiomeData.GetAssetSwap(dependency) ?? dependency;
        var template = FindTemplate(collections, dependency.name);
        if (template == null || template.prefab != dependency)
        {
            Report(dependency.name, "native dependency pool definition missing");
            return;
        }
        RegisterPool(pm, template, added);
    }

    private static void RegisterPool(PoolManager pm, Pool template, List<string> added)
    {
        var prefab = template.prefab;
        string name = prefab.name;
        if (IsExcludedEnemyName(name)) return;

        if (pm.cachedNamePoolPairs.TryGetValue(name, out var named) && named != null)
        {
            if (named.prefab != prefab) Report(name, "name collision");
            else if (Pool.GetPoolFromPrefabAsset(prefab) == null) Report(name, "named pool absent from native index");
            return;
        }

        var indexed = Pool.GetPoolFromPrefabAsset(prefab);
        if (indexed != null)
        {
            if (indexed.prefab != prefab)
            {
                Report(name, "native prefab collision");
                return;
            }
            if (HasSyncCollision(pm, template) || HasSyncCollision(pm, indexed)) return;
            AddToCaches(pm, name, indexed);
            added.Add(name + "=" + indexed.syncID);
            return;
        }

        if (HasSyncCollision(pm, template)) return;

        foreach (var orphan in pm.GetComponentsInChildren<Pool>())
        {
            if (orphan != null && orphan.prefab == prefab && Pool.GetPoolFromPrefabAsset(prefab) == null)
            {
                orphan.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(orphan.gameObject);
            }
        }

        var pool = UnityEngine.Object.Instantiate(template, pm.transform);
        try
        {
            pool.preload = 0;
            pool.SetName();
            pool.Init();
        }
        catch (Exception e)
        {
            pool.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(pool.gameObject);
            Report(name, "pool initialization failed", e);
            return;
        }

        AddToCaches(pm, name, pool);
        added.Add(name + "=" + pool.syncID);
    }

    private static bool HasSyncCollision(PoolManager pm, Pool pool)
    {
        var prefab = pool.prefab;
        if (pool.sync)
        {
            if (pool.syncID == 0)
            {
                Report(prefab.name, "native sync ID is zero");
                return true;
            }
            if (pm.cachedSyncIdPoolPairs.TryGetValue(pool.syncID, out var owner)
                && owner != null && owner.prefab != prefab)
            {
                Report(prefab.name, "sync ID collision");
                return true;
            }
        }

        foreach (var cached in pm.cachedPools)
        {
            if (cached != null && cached.syncID == pool.syncID && (cached.sync || pool.sync) && cached.prefab != prefab)
            {
                Report(prefab.name, "cached pool sync ID collision");
                return true;
            }
        }
        return false;
    }

    private static void AddToCaches(PoolManager pm, string name, Pool pool)
    {
        if (!pm.cachedPools.Contains(pool)) pm.cachedPools.Add(pool);
        pm.cachedNamePoolPairs[name] = pool;
        if (pool.sync && pool.syncID != 0) pm.cachedSyncIdPoolPairs[(int)pool.syncID] = pool;
    }

    // BiomeAnimationSwapper/BiomeSpriteSwapper use the original asset when no swap exists.
    // AudioEmitter uses its own AudioPool instances, independently of PoolManager.
    private static bool IsPrefabPoolReady(GameObject prefab)
    {
        if (prefab == null) return false;
        var effective = BiomeData.GetAssetSwap(prefab) ?? prefab;
        var pool = Pool.GetPoolFromPrefabAsset(effective);
        // Native Pool.Init indexes both the original prefab and its biome swap.
        return pool != null && pool.prefab != null
            && (pool.prefab == effective || BiomeData.GetAssetSwap(pool.prefab) == effective);
    }

    private static bool OptionalPoolReady(GameObject prefab) => prefab == null || IsPrefabPoolReady(prefab);

    private static bool BossReady(GameObject prefab, bool withStealer)
    {
        if (!IsPrefabPoolReady(prefab)) return false;
        var effective = BiomeData.GetAssetSwap(prefab) ?? prefab;
        var boss = effective.GetComponent<Boss>();
        return boss != null && OptionalPoolReady(boss.droppableMaskPrefab?.gameObject)
            && OptionalPoolReady(boss.gauntletPrefab?.gameObject)
            && (!withStealer || (OptionalPoolReady(boss.crownStealerPrefab?.gameObject)
                && OptionalPoolReady(ExtraDependency("CrownStealer", boss.crownStealerPrefab?.gameObject))));
    }

    [HarmonyPatch(typeof(EnemyManager), nameof(EnemyManager.GetEnemies),
        new[] { typeof(Wave), typeof(int), typeof(int), typeof(int), typeof(bool) })]
    private static class WavePatch
    {
        [HarmonyPostfix]
        private static void Postfix(EnemyManager __instance, Wave __0, BlueprintList __result)
        {
            try
            {
                if (!NetworkBigBoss.HasWorldAuth || !ModConfig.Enabled.Value || !ModConfig.UnifiedBiomeEnemiesEnabled.Value
                    || __0 == null || __result == null || __result.Count == 0 || __instance == null || __instance.director == null)
                    return;

                UnifiedWaveKind kind = __0.type switch
                {
                    WaveType.Retaliation => UnifiedWaveKind.Retaliation,
                    WaveType.BossWave => UnifiedWaveKind.BloodMoon,
                    WaveType.Regular => __instance.isRedMoon ? UnifiedWaveKind.BloodMoon : UnifiedWaveKind.Regular,
                    _ => UnifiedWaveKind.Unsupported
                };
                if (kind == UnifiedWaveKind.Unsupported) return;

                int crushers = 0, knights = 0, archers = 0, bossesWithStealers = 0, gauntletBosses = 0;
                foreach (var blueprint in __result)
                {
                    switch (blueprint.type)
                    {
                        case EnemyType.Crusher: crushers++; break;
                        case EnemyType.Knight: knights++; break;
                        case EnemyType.Archer: archers++; break;
                        case EnemyType.BossWithStealer: bossesWithStealers++; break;
                        case EnemyType.GauntletBoss: gauntletBosses++; break;
                    }
                }
                int day = ComputeEffectiveDay(__instance.director.CurrentDayForSpawning, ModConfig.EnemyTimelineSpeed.Value);
                var supplement = ComputeSupplement(kind, day, ModConfig.EnemyCountMultiplier.Value,
                    crushers, knights, archers, bossesWithStealers, gauntletBosses);

                uint waveId = __result[0].waveID;
                WaveType waveType = __0.type;
                bool retreatAtDawn = waveType != WaveType.BossWave && waveType != WaveType.Retaliation
                    && waveType != WaveType.PortalDefence && waveType != WaveType.EventWave;

                void Add(EnemyType type, int count)
                {
                    for (int i = 0; i < count; i++)
                        __result.Add(new EnemyBlueprint(type, waveId)
                        {
                            waveType = waveType,
                            trollRetreatAtDawn = retreatAtDawn
                        });
                }

                if (supplement.Crushers > 0 && IsPrefabPoolReady(__instance.crusherPrefab?.gameObject))
                    Add(EnemyType.Crusher, supplement.Crushers);

                if (supplement.Knights > 0 && IsPrefabPoolReady(__instance.knightPrefab?.gameObject))
                {
                    var archer = __instance.archerPrefab?.gameObject;
                    if (supplement.Archers == 0 || (IsPrefabPoolReady(archer)
                        && OptionalPoolReady(ExtraDependency("GreedArcher", archer))))
                    {
                        Add(EnemyType.Knight, supplement.Knights);
                        Add(EnemyType.Archer, supplement.Archers);
                    }
                }

                if (supplement.BossWithStealers > 0 && BossReady(__instance.bossWithStealerPrefab?.gameObject, true))
                    Add(EnemyType.BossWithStealer, supplement.BossWithStealers);
                if (supplement.GauntletBosses > 0 && BossReady(__instance.bossPrefab?.gameObject, false))
                    Add(EnemyType.GauntletBoss, supplement.GauntletBosses);
            }
            catch (Exception e)
            {
                Report("wave", "supplement failed", e);
            }
        }
    }

    private static void Report(string name, string reason, Exception exception = null)
    {
        string key = name + ": " + reason;
        if (ReportedErrors.Add(key))
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[UnifiedBiomeEnemies] " + key
                + (exception == null ? "" : " (" + exception.Message + ")"));
    }
}
#endif
