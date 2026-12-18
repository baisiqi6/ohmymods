using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// Cerberus' Greece summon is natively one WarriorGhostLeaderGreece plus four
/// WarriorGhostGreece archers.  The Norselands artefact uses the same formation
/// interfaces, but its concrete classes have different lifetime/AI overrides.
///
/// The first configured Greece squad uses the native routine. The ability
/// tracks all supplemental squads and Anubis warriors for native cleanup.
/// Cross-biome prefabs use deterministic synced pools.
/// </summary>
public static class PatchDivine_GhostSquads
{
    private const float OriginalCerberusCooldownSeconds = 30f;
    private const float EnhancedCerberusCooldownSeconds = 22.5f;
    internal const int SyncIdMin = 30130;
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
    internal const int SyncIdMax = 30131;
#else
    internal const int SyncIdMax = 30137;
#endif

    private const int NorseLeaderSyncId = 30130;
    private const int NorseArcherSyncId = 30131;
    private const string GreeceLeaderName = "Warrior_Ghost_Leader_Greece";
    private const string GreeceArcherName = "Warrior_Ghost_Greece";
    private const string NorseLeaderName = "Warrior_Ghost_Leader_norselands";
    private const string NorseArcherName = "Warrior_Ghost_norselands";
    private const string NorseSummonLeaderName = "KEM_Warrior_Ghost_Leader_Norse_CerberusSummon";
    private const string NorseSummonArcherName = "KEM_Warrior_Ghost_Norse_CerberusSummon";

    private static WarriorGhostLeader _norseSummonLeader;
    private static WarriorGhost _norseSummonArcher;
    private static bool _loggedReady;
    private static bool _loggedFailure;
    private static readonly Dictionary<IntPtr, int> CerberusGenerations = new();
    private static int _nextCerberusGeneration;
    private static IntPtr _suppressUpdateStatusPtr;

    internal const string CerberusAnubisPrefabName = AnubisFlailPolicy.AnubisWarriorPrefix + "_CerberusSummon";
#if KTC_GAME_248 || KTC_GAME_250 || GHOST_SQUADS_POOL_TESTS
    // Reserve an unused slot in the cross-world artefact pool block (30300..30399, dependency slots use 30300..30395)
    // so Cerberus Anubis does not collide with GreeceLeaderSyncId (30132) when Egypt & Greece pools coexist in Greece.
    private const int CerberusAnubisSyncId = 30396;
    // Share the canonical Anubis FX syncIDs with PatchRoles_EgyptKnightSquad (reserved 30140..30149)
    // so PC and Android 2.4.5 map identical syncIDs regardless of pool registration order.
    private const int CerberusSpawnEffectSyncId = 30141;
    private const int CerberusDespawnEffectSyncId = 30142;
    private static WarriorGhostLeader _cerberusAnubisSource;
    private static WarriorGhostLeader _cerberusAnubisPrefab;
    private static bool _searchedAnubisResources;
    private static bool _searchedAnubisEgyptBiome;
    private static bool _loggedMissingAnubis;
    private static bool _loggedAnubisFailure;
#endif

#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
    private const int GreeceLeaderSyncId = 30132;
    private const int GreeceArcherSyncId = 30133;
    private const int GhostArrowSyncId = 30134;
    private const int FireArrowSyncId = 30135;
    private const int SlingBulletSyncId = 30136;
    private const int FireSlingBulletSyncId = 30137;
    private const string GreeceSummonLeaderName = "KEM_Warrior_Ghost_Leader_Greece_EgyptSummon";
    private const string GreeceSummonArcherName = "KEM_Warrior_Ghost_Greece_EgyptSummon";

    private static WarriorGhostLeaderGreece _greeceSummonLeader;
    private static WarriorGhostGreece _greeceSummonArcher;
    private static bool _loggedEgyptReady;
#endif

    internal static void EnsurePools()
    {
        if (!ModConfig.Enabled.Value) return;
        if (BiomeHolder.Inst == null) return;
        int biomeIndex = BiomeHolder.Inst.BiomeIndex;
#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
        bool foreignFlail = false;
#if KTC_GAME_248 || KTC_GAME_250
        foreignFlail = CrossWorldArtefactsRuntime.EgyptAvailable
            && ChallengeData.Current == null && biomeIndex is CrossWorldArtefactsPolicy.NorseBiomeIndex
                or CrossWorldArtefactsPolicy.GreeceBiomeIndex;
#endif
        if (biomeIndex == WorldShopPlan.EgyptBiomeIndex || foreignFlail)
        {
            try
            {
                EnsureEgyptPools();
            }
            catch (Exception e)
            {
                LogFailure("Egypt pool setup failed", e);
            }
            if (biomeIndex != BiomeHolder.GreeceBiomeIndex) return;
        }
#endif
        if (biomeIndex != BiomeHolder.GreeceBiomeIndex) return;

        PoolManager pools = GetCerberusPoolManager();
        // Register deterministically on both host and client regardless of local
        // slider values so shared FX syncIDs never diverge in co-op.
        TryEnsureNorsePools(pools);
        TryEnsureCerberusAnubisPools(pools);
    }

    private static PoolManager GetCerberusPoolManager()
    {
        PoolManager pools = Managers.Inst != null ? Managers.Inst.pools : null;
#if ANDROID
        if (!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(pools)) return null;
#endif
        return pools;
    }

    private static bool TryEnsureNorsePools(PoolManager pools)
    {
        if (pools == null) return false;
        try
        {
            if (!EnsureNorseSummonPrefabs()) return false;

            bool leaderReady = EnsureSyncedPool(pools, _norseSummonLeader.gameObject,
                NorseLeaderSyncId, "ghost-leader:norse-native-behaviour");
            bool archerReady = EnsureSyncedPool(pools, _norseSummonArcher.gameObject,
                NorseArcherSyncId, "ghost-archer:norse-native-behaviour");

            if (leaderReady && archerReady && PoolsReady(pools))
            {
                _loggedFailure = false;
                if (!_loggedReady)
                {
                    _loggedReady = true;
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                        "[GhostSquads] Norse native-behaviour pools ready (syncIDs=30130/30131, duration=30s)");
                }
                return true;
            }
        }
        catch (Exception e)
        {
            LogFailure("pool setup failed", e);
        }
        return false;
    }

#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
    private static void EnsureEgyptPools()
    {
        PoolManager pools = Managers.Inst != null ? Managers.Inst.pools : null;
#if ANDROID
        if (!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(pools)) return;
#endif
        if (pools == null || !EnsureNorseSummonPrefabs() || !EnsureGreeceSummonPrefabs()) return;

        // Attack descriptors point to the original projectile assets.
        foreach (var (prefab, syncId) in EgyptProjectiles())
        {
            if (prefab == null) continue;
            Pool existing = Pool.GetPoolFromPrefabAsset(prefab);
            if (existing != null && existing.syncID != syncId)
            {
                if (!IsEgyptProjectileReady(pools, prefab, syncId))
                {
                    LogFailure("projectile pool '" + prefab.name + "' has incompatible sync state (sync="
                        + existing.sync + ", syncID=" + existing.syncID + ")", null);
                    return;
                }
                continue;
            }
            if (!EnsureSyncedPool(pools, prefab, syncId, prefab.name)) return;
        }

        if (!EnsureSyncedPool(pools, _norseSummonLeader.gameObject, NorseLeaderSyncId, NorseSummonLeaderName)
            || !EnsureSyncedPool(pools, _norseSummonArcher.gameObject, NorseArcherSyncId, NorseSummonArcherName)
            || !EnsureSyncedPool(pools, _greeceSummonLeader.gameObject, GreeceLeaderSyncId, GreeceSummonLeaderName)
            || !EnsureSyncedPool(pools, _greeceSummonArcher.gameObject, GreeceArcherSyncId, GreeceSummonArcherName))
            return;

        if (!EgyptPoolsReady()) return;

        _loggedFailure = false;
        if (!_loggedEgyptReady)
        {
            _loggedEgyptReady = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                "[GhostSquads] Egypt supplemental ghost and projectile pools ready (syncIDs=30130..30137)");
        }
    }

    private static bool EnsureGreeceSummonPrefabs()
    {
        if (_greeceSummonLeader != null && _greeceSummonArcher != null) return true;

        if (_greeceSummonLeader == null)
            _greeceSummonLeader = CloneSummonPrefab(
                FindGreecePrefab<WarriorGhostLeaderGreece>(GreeceLeaderName), GreeceSummonLeaderName);
        if (_greeceSummonArcher == null)
            _greeceSummonArcher = CloneSummonPrefab(
                FindGreecePrefab<WarriorGhostGreece>(GreeceArcherName), GreeceSummonArcherName);
        return _greeceSummonLeader != null && _greeceSummonArcher != null;
    }

    private static T FindGreecePrefab<T>(string name) where T : Component
    {
        const string directory = "Prefabs/Characters/Greece";
        GameObject prefab = Resources.Load<GameObject>(directory + "/" + name);
        T direct = prefab != null ? prefab.GetComponent<T>() : null;
        if (direct != null && direct.gameObject.name == name) return direct;

        T found = null;
        foreach (T candidate in Resources.LoadAll<T>(directory))
        {
            if (candidate == null || candidate.gameObject == null || candidate.gameObject.name != name) continue;
            if (found != null) return null;
            found = candidate;
        }
        return found;
    }

    private static GameObject ResolveArrowGameObject(Arrow arrow)
        => arrow != null ? arrow.gameObject : null;

    private static GameObject ResolveAttackProjectilePrefab(ArrowAttack attack)
        => attack != null ? ResolveArrowGameObject(attack._arrowPrefab) : null;

    private static IEnumerable<(GameObject Prefab, int SyncId)> EgyptProjectiles()
    {
        GameObject ghostArrow = ResolveAttackProjectilePrefab(_norseSummonArcher._arrowAttack);
        if (ghostArrow == null) ghostArrow = ResolveArrowGameObject(_norseSummonArcher._arrowPrefab);
        yield return (ghostArrow, GhostArrowSyncId);
        yield return (ResolveAttackProjectilePrefab(_norseSummonArcher._fireArrowAttack), FireArrowSyncId);
        yield return (ResolveAttackProjectilePrefab(_greeceSummonArcher._arrowAttack), SlingBulletSyncId);
        yield return (ResolveAttackProjectilePrefab(_greeceSummonArcher._fireArrowAttack), FireSlingBulletSyncId);
    }

    internal static bool EgyptPoolsReady()
    {
        PoolManager pools = Managers.Inst != null ? Managers.Inst.pools : null;
        if (pools == null
            || !TryGetEgyptSquadPrefabs(out var greeceLeader, out var greeceArcher, out var norseLeader, out var norseArcher))
            return false;

        if (!IsOwnPoolReady(pools, norseLeader.gameObject, NorseLeaderSyncId)
            || !IsOwnPoolReady(pools, norseArcher.gameObject, NorseArcherSyncId)
            || !IsOwnPoolReady(pools, greeceLeader.gameObject, GreeceLeaderSyncId)
            || !IsOwnPoolReady(pools, greeceArcher.gameObject, GreeceArcherSyncId))
            return false;

        foreach (var (prefab, syncId) in EgyptProjectiles())
        {
            if (prefab != null && !IsEgyptProjectileReady(pools, prefab, syncId)) return false;
        }

        // In 2.5.1 the legacy Greece arrow reference is the same Ghost Arrow asset.
        GameObject fallback = ResolveArrowGameObject(_greeceSummonArcher._arrowPrefab);
        return fallback == null || IsEgyptProjectileReady(pools, fallback, GhostArrowSyncId);
    }

    private static bool IsEgyptProjectileReady(PoolManager manager, GameObject prefab, int syncId)
    {
        Pool pool = Pool.GetPoolFromPrefabAsset(prefab);
        if (pool == null || pool.prefab != prefab) return false;
        if (pool.syncID == syncId) return IsOwnPoolReady(manager, prefab, syncId);
        return pool.sync
            && manager.cachedPools != null && manager.cachedPools.Contains(pool)
            && manager.cachedSyncIdPoolPairs != null && manager.cachedSyncIdPoolPairs.ContainsKey(pool.syncID)
            && manager.cachedSyncIdPoolPairs[pool.syncID] == pool;
    }

    internal static bool TryGetEgyptSquadPrefabs(
        out WarriorGhostLeader greeceLeader, out WarriorGhost greeceArcher,
        out WarriorGhostLeader norseLeader, out WarriorGhost norseArcher)
    {
        greeceLeader = _greeceSummonLeader;
        greeceArcher = _greeceSummonArcher;
        norseLeader = _norseSummonLeader;
        norseArcher = _norseSummonArcher;
        return greeceLeader != null && greeceArcher != null && norseLeader != null && norseArcher != null;
    }
#endif

    internal static bool TryEnsureCerberusAnubisPools(PoolManager pools)
    {
#if KTC_GAME_248 || KTC_GAME_250 || GHOST_SQUADS_POOL_TESTS
        if (pools == null) return false;
        try
        {
            if (_cerberusAnubisSource == null)
            {
                if (!ReferenceEquals(_cerberusAnubisSource, null))
                    _searchedAnubisResources = _searchedAnubisEgyptBiome = false;
                _cerberusAnubisSource = ResolveCerberusAnubisSource();
            }
            if (_cerberusAnubisSource == null) return false;

            if (_cerberusAnubisPrefab == null)
            {
                _cerberusAnubisPrefab = CloneSummonPrefab(
                    _cerberusAnubisSource, CerberusAnubisPrefabName, logFailure: LogAnubisFailure);
                if (_cerberusAnubisPrefab == null) return false;
#if !GHOST_SQUADS_POOL_TESTS
                var persistent = _cerberusAnubisPrefab.GetComponent<Persistent>();
                if (persistent != null)
                {
                    persistent.persistObject = false;
                    persistent.persistInactive = false;
                }
#endif
            }

            // A persistent clone can outlive its source and the source's FX assets.
            if (_cerberusAnubisPrefab._spawnEffectPrefab == null)
                _cerberusAnubisPrefab._spawnEffectPrefab = _cerberusAnubisSource._spawnEffectPrefab;
            if (_cerberusAnubisPrefab._deSpawnEffectPrefab == null)
                _cerberusAnubisPrefab._deSpawnEffectPrefab = _cerberusAnubisSource._deSpawnEffectPrefab;
            GameObject spawnFx = _cerberusAnubisPrefab._spawnEffectPrefab;
            GameObject despawnFx = _cerberusAnubisPrefab._deSpawnEffectPrefab;
            if (!EnsureAnubisEffectPool(pools, spawnFx, CerberusSpawnEffectSyncId)
                || (despawnFx != spawnFx && !EnsureAnubisEffectPool(pools, despawnFx, CerberusDespawnEffectSyncId))
                || !EnsureSyncedPool(pools, _cerberusAnubisPrefab.gameObject, CerberusAnubisSyncId,
                    CerberusAnubisPrefabName, LogAnubisFailure))
                return false;

            if (!CerberusAnubisPoolsReady(pools))
            {
                LogAnubisFailure("Anubis pool caches were not ready", null);
                return false;
            }
            _loggedAnubisFailure = false;
            return true;
        }
        catch (Exception error)
        {
            LogAnubisFailure("Anubis pool setup failed", error);
        }
#endif
        return false;
    }

    internal static bool CerberusAnubisPoolsReady(PoolManager pools)
    {
#if KTC_GAME_248 || KTC_GAME_250 || GHOST_SQUADS_POOL_TESTS
        return pools != null && _cerberusAnubisPrefab != null
            && IsOwnPoolReady(pools, _cerberusAnubisPrefab.gameObject, CerberusAnubisSyncId)
            && IsAnubisEffectPoolReady(pools, _cerberusAnubisPrefab._spawnEffectPrefab)
            && IsAnubisEffectPoolReady(pools, _cerberusAnubisPrefab._deSpawnEffectPrefab);
#else
        return false;
#endif
    }

#if KTC_GAME_248 || KTC_GAME_250 || GHOST_SQUADS_POOL_TESTS
    private static WarriorGhostLeader ResolveCerberusAnubisSource()
    {
        const string name = AnubisFlailPolicy.AnubisWarriorPrefix;
        const string directory = "Prefabs/Characters";
        if (!_searchedAnubisResources)
        {
            var direct = FindAnubisSource(Resources.Load<GameObject>(directory + "/Egypt/" + name));
            if (direct != null) return direct;
        }

        var holder = BiomeHolder.Inst;
        if (!_searchedAnubisEgyptBiome && holder != null)
        {
            const int egypt = WorldShopPlan.EgyptBiomeIndex;
            var data = holder.biomeData;
            var paths = holder.biomePathStrings;
            BiomeData biome = data != null && egypt < data.Length ? data[egypt] : null;
            if (biome == null && paths != null && egypt < paths.Length && !string.IsNullOrEmpty(paths[egypt]))
                biome = Resources.Load<BiomeData>(paths[egypt]);
            _searchedAnubisEgyptBiome = biome != null;
            var swaps = biome != null && biome.swapData != null ? biome.swapData.prefabSwapPool : null;
            for (int i = 0; swaps != null && i < swaps.Count; i++)
            {
                var swap = swaps[i];
                if (swap == null) continue;
                var match = FindAnubisSource(swap.swap);
                if (match == null) match = FindAnubisSource(swap.original);
                if (match != null) return match;
            }
        }

        if (!_searchedAnubisResources)
        {
            _searchedAnubisResources = true;
            var leaders = Resources.LoadAll<WarriorGhostLeader>(directory);
            for (int i = 0; leaders != null && i < leaders.Length; i++)
            {
                var leader = leaders[i];
                if (leader != null && leader.gameObject.name == name) return leader;
            }
        }
        if (!_loggedMissingAnubis)
        {
            _loggedMissingAnubis = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[GhostSquads] Anubis prefab unavailable for Cerberus.");
        }
        return null;
    }

    private static WarriorGhostLeader FindAnubisSource(GameObject prefab)
        => prefab != null && prefab.name == AnubisFlailPolicy.AnubisWarriorPrefix
            ? prefab.GetComponent<WarriorGhostLeader>() : null;

    private static Pool GetNamedPool(PoolManager pools, string name)
        => pools.cachedNamePoolPairs != null && pools.cachedNamePoolPairs.TryGetValue(name, out var pool)
            ? pool : null;

    private static bool EnsureAnubisEffectPool(PoolManager pools, GameObject fx, int syncId)
    {
        if (ReferenceEquals(fx, null)) return true;
        if (fx == null)
        {
            LogAnubisFailure("Anubis effect asset is unloaded", null);
            return false;
        }
        Pool byAsset = Pool.GetPoolFromPrefabAsset(fx);
        Pool byName = GetNamedPool(pools, fx.name);
        // An unloaded FX can leave an orphan of our own pool. Let the existing
        // rebuild path retire it before registering the newly resolved asset.
        if (byAsset == null && (byName == null
            || (byName.prefab == null && !ReferenceEquals(byName.prefab, null)
                && byName.sync && byName.syncID == syncId)))
            return EnsureSyncedPool(pools, fx, syncId, fx.name, LogAnubisFailure);
        if (IsAnubisEffectPoolReady(pools, fx)) return true;

        LogAnubisFailure("Anubis effect '" + fx.name + "' has an incompatible pool", null);
        return false;
    }

    private static bool IsAnubisEffectPoolReady(PoolManager pools, GameObject fx)
    {
        if (ReferenceEquals(fx, null)) return true;
        if (fx == null) return false;
        Pool byAsset = Pool.GetPoolFromPrefabAsset(fx);
        if (byAsset == null || byAsset.prefab != fx || !byAsset.sync) return false;
        Pool byName = GetNamedPool(pools, fx.name);
        if (byName != null && byName != byAsset) return false;
        return pools.cachedPools != null && pools.cachedPools.Contains(byAsset)
            && pools.cachedSyncIdPoolPairs != null
            && pools.cachedSyncIdPoolPairs.TryGetValue(byAsset.syncID, out var byId) && byId == byAsset;
    }

    private static void LogAnubisFailure(string message, Exception exception)
    {
        if (_loggedAnubisFailure || ModConfig.FlailOfAnubisWarriorCount.Value <= 0) return;
        _loggedAnubisFailure = true;
        WriteFailure(message, exception);
    }
#endif

    private static bool EnsureNorseSummonPrefabs()
    {
        if (_norseSummonLeader != null && _norseSummonArcher != null) return true;

        if (_norseSummonLeader == null)
            _norseSummonLeader = CloneSummonPrefab(
                FindNorsePrefab<WarriorGhostLeader, WarriorGhostLeaderGreece>(NorseLeaderName),
                NorseSummonLeaderName, leader => leader.TryCast<WarriorGhostLeaderGreece>() == null);
        if (_norseSummonArcher == null)
            _norseSummonArcher = CloneSummonPrefab(
                FindNorsePrefab<WarriorGhost, WarriorGhostGreece>(NorseArcherName),
                NorseSummonArcherName, archer => archer.TryCast<WarriorGhostGreece>() == null);
        return _norseSummonLeader != null && _norseSummonArcher != null;
    }

    private static T CloneSummonPrefab<T>(T source, string name, Func<T, bool> validate = null,
        Action<string, Exception> logFailure = null) where T : Component
    {
        logFailure ??= LogFailure;
        if (source == null)
        {
            logFailure("exact ghost source prefab for '" + name + "' was not found", null);
            return null;
        }

        GameObject inactiveRoot = new GameObject("KEM_GhostSquadPrefabStaging");
        inactiveRoot.SetActive(false);
        try
        {
            GameObject clone = UnityEngine.Object.Instantiate(source.gameObject, inactiveRoot.transform, false);
            T summon = clone != null ? clone.GetComponent<T>() : null;
            if (summon == null || (validate != null && !validate(summon)))
            {
                logFailure("clone '" + name + "' did not preserve its ghost behaviour component", null);
                return null;
            }

            clone.SetActive(false);
            clone.name = name;
            clone.transform.SetParent(null, false);
            UnityEngine.Object.DontDestroyOnLoad(clone);
            return summon;
        }
        finally
        {
            UnityEngine.Object.Destroy(inactiveRoot);
        }
    }

    private static T FindNorsePrefab<T, TGreece>(string name) where T : Component where TGreece : Component
    {
        const string directory = "Prefabs/Characters";
        GameObject prefab = Resources.Load<GameObject>(directory + "/Norselands/" + name);
        T direct = prefab != null ? prefab.GetComponent<T>() : null;
        if (direct != null && direct.gameObject.name == name && direct.TryCast<TGreece>() == null) return direct;

        T found = null;
        var candidates = Resources.LoadAll<T>(directory);
        for (int i = 0; candidates != null && i < candidates.Length; i++)
        {
            T candidate = candidates[i];
            if (candidate == null || candidate.gameObject == null || candidate.gameObject.name != name
                || candidate.TryCast<TGreece>() != null) continue;
            if (found != null) return null;
            found = candidate;
        }
        return found;
    }

    private static bool EnsureSyncedPool(PoolManager manager, GameObject prefab, int syncId, string label,
        Action<string, Exception> logFailure = null)
    {
        logFailure ??= LogFailure;
        if (manager.cachedSyncIdPoolPairs != null && manager.cachedSyncIdPoolPairs.TryGetValue(syncId, out Pool byId))
        {
            if (byId == null)
            {
                manager.cachedSyncIdPoolPairs.Remove(syncId);
            }
            else if (byId.prefab != null && byId.prefab != prefab)
            {
                logFailure(label + " syncID " + syncId + " is already owned by " + DescribePool(byId), null);
                return false;
            }
        }

        Pool pool = Pool.GetPoolFromPrefabAsset(prefab);
        Pool[] physicalPools = pool == null ? manager.GetComponentsInChildren<Pool>(true) : null;
        if (manager.cachedNamePoolPairs != null
            && manager.cachedNamePoolPairs.TryGetValue(prefab.name, out Pool byName)
            && byName != null && byName != pool
            && !(physicalPools != null && (byName.prefab == prefab || (byName.prefab == null && byName.sync && byName.syncID == syncId))
                && ContainsPool(physicalPools, byName)))
        {
            logFailure(label + " prefab name '" + prefab.name + "' is already mapped to " + DescribePool(byName), null);
            return false;
        }

        if (pool == null)
        {
            if (physicalPools != null)
            {
                for (int i = 0; i < physicalPools.Length; i++)
                {
                    Pool existing = physicalPools[i];
                    if (existing != null && existing.prefab != null && existing.prefab != prefab
                        && existing.sync && existing.syncID == syncId)
                    {
                        logFailure(label + " syncID " + syncId + " is already owned by " + DescribePool(existing), null);
                        return false;
                    }
                }

                foreach (Pool old in physicalPools)
                {
                    if (old == null || (old.prefab != prefab && !(old.prefab == null && old.sync && old.syncID == syncId)))
                        continue;

                    // OnDisable removes the prefab lookup. Run it before CreatePoolFor writes the replacement.
                    if (old.gameObject.activeSelf) old.gameObject.SetActive(false);
                    manager.cachedPools?.Remove(old);
                    RemoveIfMapped(manager.cachedNamePoolPairs, prefab.name, old);
                    RemoveIfMapped(manager.cachedSyncIdPoolPairs, syncId, old);
                    if (old.syncID != syncId)
                        RemoveIfMapped(manager.cachedSyncIdPoolPairs, (int)old.syncID, old);
                    UnityEngine.Object.Destroy(old.gameObject);
                }
            }

            pool = manager.CreatePoolFor(prefab);
            if (pool == null)
            {
                logFailure("CreatePoolFor returned null for " + label, null);
                return false;
            }
            pool.sync = true;
            pool.syncID = (short)syncId;
        }

        if (!pool.sync || pool.syncID != syncId)
        {
            logFailure(label + " has unexpected pool sync configuration", null);
            return false;
        }

        if (manager.cachedPools != null && !manager.cachedPools.Contains(pool))
            manager.cachedPools.Add(pool);
        if (manager.cachedNamePoolPairs != null)
            manager.cachedNamePoolPairs[prefab.name] = pool;
        if (manager.cachedSyncIdPoolPairs != null)
            manager.cachedSyncIdPoolPairs[syncId] = pool;
        return true;
    }

    private static string DescribePool(Pool pool)
        => "pool '" + pool.gameObject.name + "' (prefab '" + (pool.prefab != null ? pool.prefab.name : "<missing>") + "')";

    private static bool ContainsPool(Pool[] pools, Pool target)
    {
        for (int i = 0; i < pools.Length; i++)
        {
            if (pools[i] == target) return true;
        }
        return false;
    }

    private static void RemoveIfMapped<TKey>(
        Il2CppSystem.Collections.Generic.Dictionary<TKey, Pool> pairs, TKey key, Pool old)
    {
        if (pairs != null && pairs.TryGetValue(key, out Pool existing) && (existing == null || existing == old))
            pairs.Remove(key);
    }

    private static bool IsOwnPoolReady(PoolManager manager, GameObject prefab, int syncId)
    {
        Pool pool = Pool.GetPoolFromPrefabAsset(prefab);
        return pool != null && pool.prefab == prefab && pool.sync && pool.syncID == syncId
            && manager.cachedPools != null && manager.cachedPools.Contains(pool)
            && manager.cachedNamePoolPairs != null && manager.cachedNamePoolPairs.ContainsKey(prefab.name)
            && manager.cachedNamePoolPairs[prefab.name] == pool
            && manager.cachedSyncIdPoolPairs != null && manager.cachedSyncIdPoolPairs.ContainsKey(syncId)
            && manager.cachedSyncIdPoolPairs[syncId] == pool;
    }

    private static bool PoolsReady(PoolManager manager)
        => manager != null && _norseSummonLeader != null && _norseSummonArcher != null
            && IsOwnPoolReady(manager, _norseSummonLeader.gameObject, NorseLeaderSyncId)
            && IsOwnPoolReady(manager, _norseSummonArcher.gameObject, NorseArcherSyncId);

    internal readonly record struct CerberusActivation(CerberusSummonPlan Plan, int Generation);

    internal static bool BeforeActivate(SummonGhostSteedAbility ability, out CerberusActivation state)
    {
        state = default;
        InvalidateCerberusGeneration(ability);
        ApplyCooldownProfile(ability);
        if (!IsGreeceCerberus(ability)) return true;

        RestoreNativeCounts(ability);
        if (!ModConfig.Enabled.Value) return true;
        if (!NetworkBigBoss.HasWorldAuth)
        {
            EnsurePools();
            return true;
        }

        PoolManager pools = GetCerberusPoolManager();
        int greece = ModConfig.FlailOfAnubisGreeceSquadCount.Value;
        int norse = ModConfig.FlailOfAnubisNorseSquadCount.Value;
        int anubis = ModConfig.FlailOfAnubisWarriorCount.Value;
        if (norse > 0 && !TryEnsureNorsePools(pools))
        {
            LogFailure("supplement pools were not ready at activation", null);
            return greece > 0;
        }

        var plan = CerberusSummonPolicy.CreatePlan(true, greece, norse, anubis,
            anubis > 0 && TryEnsureCerberusAnubisPools(pools));
        if (!plan.HasSupplement) return plan.NeedsNativeSquad;

        if (ability._activeGhosts == null || ability.TryCast<IGhostHolder>() == null)
        {
            LogFailure("Cerberus could not track supplemental ghosts", null);
            return plan.NeedsNativeSquad;
        }

        int generation = unchecked(++_nextCerberusGeneration);
        CerberusGenerations[ability.Pointer] = generation;
        state = new CerberusActivation(plan, generation);
        if (!plan.NeedsNativeSquad)
        {
            // The native Activate checks for zero ghosts before enabling fog.
            // Leave cooldown and fog alone until the supplement starts.
            ability._vanguardsToSpawn = 0;
            ability._archersToSpawn = 0;
            _suppressUpdateStatusPtr = ability.Pointer;
        }
        return true;
    }

    internal static void FinishActivate(SummonGhostSteedAbility ability, CerberusActivation state, Exception exception)
    {
        if (!state.Plan.HasSupplement) return;
        if (!state.Plan.NeedsNativeSquad)
        {
            _suppressUpdateStatusPtr = IntPtr.Zero;
            RestoreNativeCounts(ability);
        }
        if (ability == null) return;

        IntPtr pointer = ability.Pointer;
        if (exception != null)
        {
            ClearCerberusGeneration(pointer, state.Generation);
            return;
        }
        if (!CanContinue(ability, pointer, state.Generation))
        {
            FinishSupplement(ability, pointer, state);
            return;
        }
        try
        {
            ability.StartCoroutine(SpawnSupplementalSquads(ability, pointer, state).WrapToIl2Cpp());
        }
        catch (Exception error)
        {
            LogFailure("supplement could not start", error);
            FinishSupplement(ability, pointer, state);
        }
    }

    internal static void AfterActivate(SummonGhostSteedAbility ability)
    {
        if (BeforeActivate(ability, out var state))
            FinishActivate(ability, state, null);
    }

    private static bool IsGreeceCerberus(SummonGhostSteedAbility ability)
        => ability != null && ability.gameObject != null && ability.gameObject.activeInHierarchy
            && BiomeHolder.Inst != null && BiomeHolder.Inst.BiomeIndex == BiomeHolder.GreeceBiomeIndex
            && ability._rider != null && ability._vanguardPrefab != null && ability._archerPrefab != null
            && ability._vanguardPrefab.gameObject.name == GreeceLeaderName
            && ability._archerPrefab.gameObject.name == GreeceArcherName;

    private static void RestoreNativeCounts(SummonGhostSteedAbility ability)
    {
        if (ability == null) return;
        ability._vanguardsToSpawn = 1;
        ability._archersToSpawn = AnubisFlailPolicy.ArchersPerSquad;
    }

    internal static bool IsSummonStatusSuppressed(SummonGhostSteedAbility ability)
        => _suppressUpdateStatusPtr != IntPtr.Zero && ability.Pointer == _suppressUpdateStatusPtr;

    internal static void ApplyCooldownProfile(SummonGhostSteedAbility ability)
    {
        if (ability == null) return;
        ability._cooldown = ModConfig.Enabled.Value
            ? EnhancedCerberusCooldownSeconds
            : OriginalCerberusCooldownSeconds;
    }

    internal static void InvalidateCerberusGeneration(SummonGhostSteedAbility ability)
    {
        if (ability != null) CerberusGenerations.Remove(ability.Pointer);
    }

    private static bool IsCurrentCerberusGeneration(IntPtr pointer, int generation)
        => CerberusGenerations.TryGetValue(pointer, out int current) && current == generation;

    private static void ClearCerberusGeneration(IntPtr pointer, int generation)
    {
        if (IsCurrentCerberusGeneration(pointer, generation)) CerberusGenerations.Remove(pointer);
    }

    private static void FinishSupplement(SummonGhostSteedAbility ability, IntPtr pointer, CerberusActivation state)
    {
        if (!IsCurrentCerberusGeneration(pointer, state.Generation)) return;
        CerberusGenerations.Remove(pointer);
        if (!state.Plan.NeedsNativeSquad && ability != null && ability.gameObject != null
            && ability.gameObject.activeInHierarchy && NetworkBigBoss.HasWorldAuth
            && BiomeHolder.Inst != null && BiomeHolder.Inst.BiomeIndex == BiomeHolder.GreeceBiomeIndex
            && ability._activeGhosts != null
            && ability._activeGhosts.Count == 0)
            ability.UpdateSummonStatus();
    }

    private static IEnumerator SpawnSupplementalSquads(
        SummonGhostSteedAbility ability, IntPtr pointer, CerberusActivation state)
    {
        var plan = state.Plan;
        int generation = state.Generation;
        try
        {
            // With no native squad, StartCoroutine must spawn the first unit
            // on its initial MoveNext so the mount is tracked this frame.
            if (plan.NeedsNativeSquad)
            {
                int nativeSize = 1 + AnubisFlailPolicy.ArchersPerSquad;
                float deadline = Time.time + 3f;
                while (CanContinue(ability, pointer, generation) && ability._activeGhosts.Count < nativeSize)
                {
                    if (Time.time >= deadline)
                    {
                        LogFailure("native 1+4 squad did not finish before the supplement timeout", null);
                        yield break;
                    }
                    yield return null;
                }
            }

            if (!CanContinue(ability, pointer, generation)) yield break;
            IGhostHolder holder = ability.TryCast<IGhostHolder>();
            float facing = ability._rider.transform.localScale.x;
#if KTC_GAME_248 || KTC_GAME_250 || GHOST_SQUADS_POOL_TESTS
            for (int index = 0; index < plan.AnubisWarriors; index++)
            {
                if (!CanContinue(ability, pointer, generation)) yield break;
                if (_cerberusAnubisPrefab == null
                    || SpawnGhost(ability, holder, _cerberusAnubisPrefab.gameObject,
                        CerberusSummonPolicy.ComputeAnubisSpawnOffsetX(index, plan.AnubisWarriors, facing),
                        AnubisFlailPolicy.AnubisWarriorDurationSeconds, index) == null)
                    break;
                yield return null;
            }
#endif
            int totalSquads = plan.GreeceSquads + plan.NorseSquads;
            for (int squadIndex = plan.NeedsNativeSquad ? 1 : 0; squadIndex < totalSquads; squadIndex++)
            {
                bool isGreece = AnubisFlailPolicy.IsGreeceSquad(squadIndex, plan.GreeceSquads);
                WarriorGhostLeader leaderPrefab = isGreece ? ability._vanguardPrefab : _norseSummonLeader;
                WarriorGhost archerPrefab = isGreece ? ability._archerPrefab : _norseSummonArcher;
                int duration = AnubisFlailPolicy.GetSquadDurationSeconds(squadIndex, plan.GreeceSquads);
                WarriorGhostLeader leader = null;
                for (int member = 0; member <= AnubisFlailPolicy.ArchersPerSquad; member++)
                {
                    if (!CanContinue(ability, pointer, generation)) yield break;
                    GameObject prefab = member == 0 ? leaderPrefab.gameObject : archerPrefab.gameObject;
                    float offset = AnubisFlailPolicy.ComputeSpawnOffsetX(squadIndex, totalSquads, member, facing);
                    HelsGhost ghost = SpawnGhost(ability, holder, prefab, offset, duration);
                    if (ghost == null) yield break;
                    ghost.AddToFormation(ref leader);
                    if (leader == null)
                    {
                        LogFailure("spawned ghost did not establish a formation", null);
                        yield break;
                    }
                    yield return null;
                }
            }
        }
        finally
        {
            FinishSupplement(ability, pointer, state);
        }
    }

    private static HelsGhost SpawnGhost(
        SummonGhostSteedAbility ability, IGhostHolder holder, GameObject prefab,
        float offset, int durationSeconds, int anubisIndex = -1)
    {
        try
        {
            Vector3 position = ability.transform.position;
            position.x += offset;
            GameObject spawned = Pool.SpawnGO(
                prefab, position, Quaternion.identity, null, false, false, true);
            HelsGhost ghost = spawned != null ? spawned.GetComponent<HelsGhost>() : null;
            if (ghost == null)
            {
                LogFailure("Pool.SpawnGO returned an invalid ghost", null);
                return null;
            }

            ghost.GhostHolder = holder;
            ghost.Summoner = ability._rider;
            if (durationSeconds > 0)
                ghost.Duration = durationSeconds;
#if KTC_GAME_248 || KTC_GAME_250 || GHOST_SQUADS_POOL_TESTS
            if (anubisIndex >= 0) ghost.FormationPos = anubisIndex;
#endif
            ghost.StartDeathCountdown();
            ability._activeGhosts.Add(ghost);
            return ghost;
        }
        catch (Exception e)
        {
            LogFailure("supplement spawn failed", e);
            return null;
        }
    }

    private static bool CanContinue(SummonGhostSteedAbility ability, IntPtr pointer, int generation)
        => IsCurrentCerberusGeneration(pointer, generation)
            && ModConfig.Enabled.Value && NetworkBigBoss.HasWorldAuth
            && BiomeHolder.Inst != null && BiomeHolder.Inst.BiomeIndex == BiomeHolder.GreeceBiomeIndex
            && ability != null && ability.gameObject != null && ability.gameObject.activeInHierarchy
            && ability._rider != null && ability._activeGhosts != null;

    private static void LogFailure(string message, Exception exception)
    {
        if (_loggedFailure) return;
        _loggedFailure = true;
        WriteFailure(message, exception);
    }

    private static void WriteFailure(string message, Exception exception)
    {
        string text = "[GhostSquads] " + message;
        if (exception != null) text += ": " + exception;
        KingdomEnhancedPlugin.Instance?.LogSource.LogError(text);
    }
}

internal readonly record struct CerberusSummonPlan(int GreeceSquads, int NorseSquads, int AnubisWarriors)
{
    internal bool NeedsNativeSquad => GreeceSquads > 0;
    internal bool HasSupplement => GreeceSquads > 1 || NorseSquads > 0 || AnubisWarriors > 0;
}

internal static class CerberusSummonPolicy
{
    internal static CerberusSummonPlan CreatePlan(
        bool modEnabled, int greece, int norse, int anubis, bool anubisAvailable)
        => modEnabled
            ? new CerberusSummonPlan(AnubisFlailPolicy.NormalizeSquadCount(greece),
                AnubisFlailPolicy.NormalizeSquadCount(norse),
                anubisAvailable ? AnubisFlailPolicy.NormalizeWarriorCount(anubis) : 0)
            : new CerberusSummonPlan(1, 0, 0);

    internal static float ComputeAnubisSpawnOffsetX(int index, int total, float facing)
    {
        float offset = total <= 4 ? (0.5f * (total - 1) - index) * 0.6f : 2.4f - 4.8f * index / (total - 1);
        return offset * (facing >= 0f ? 1f : -1f);
    }
}

[HarmonyPatch(typeof(SummonGhostSteedAbility), nameof(SummonGhostSteedAbility.Activate))]
public static class SummonGhostSteedAbility_ExpandedSquads_Patch
{
    [HarmonyPrefix]
    internal static bool Activate_Prefix(SummonGhostSteedAbility __instance,
        out PatchDivine_GhostSquads.CerberusActivation __state)
        => PatchDivine_GhostSquads.BeforeActivate(__instance, out __state);

    [HarmonyFinalizer]
    internal static void Activate_Finalizer(SummonGhostSteedAbility __instance,
        PatchDivine_GhostSquads.CerberusActivation __state, Exception __exception)
        => PatchDivine_GhostSquads.FinishActivate(__instance, __state, __exception);
}

[HarmonyPatch(typeof(SummonGhostSteedAbility), nameof(SummonGhostSteedAbility.RemoveActiveGhost))]
public static class SummonGhostSteedAbility_RemoveActiveGhost_Cooldown_Patch
{
    [HarmonyPrefix]
    public static void Prefix(SummonGhostSteedAbility __instance)
    {
        PatchDivine_GhostSquads.ApplyCooldownProfile(__instance);
    }
}

/// <summary>
/// UpdateSummonStatus starts cooldown/fog coroutines when the last ghost is
/// removed.  During scene teardown (area unload while leash-held ghosts are
/// still alive) the component is already deactivating and the native
/// StartCoroutine call receives a null routine (observed ArgumentNullException
/// in the il2cpp trampoline). Also skip the zero-ghost check while Activate is
/// setting up a summon with no native squad.
/// </summary>
[HarmonyPatch(typeof(SummonGhostSteedAbility), "UpdateSummonStatus")]
public static class SummonGhostSteedAbility_UpdateSummonStatus_Teardown_Guard_Patch
{
    [HarmonyPrefix]
    public static bool Prefix(SummonGhostSteedAbility __instance)
    {
        if (__instance == null || __instance.gameObject == null) return false;
        if (!__instance.gameObject.activeInHierarchy) return false;
        return !PatchDivine_GhostSquads.IsSummonStatusSuppressed(__instance);
    }
}

[HarmonyPatch(typeof(SummonGhostSteedAbility), nameof(SummonGhostSteedAbility.DespawnUnits))]
public static class SummonGhostSteedAbility_DespawnUnits_Cooldown_Patch
{
    [HarmonyPrefix]
    public static void Prefix(SummonGhostSteedAbility __instance)
    {
        PatchDivine_GhostSquads.InvalidateCerberusGeneration(__instance);
        PatchDivine_GhostSquads.ApplyCooldownProfile(__instance);
    }
}
