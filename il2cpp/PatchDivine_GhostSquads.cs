using System;
using System.Collections;
#if !ANDROID
using System.Collections.Generic;
#endif
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// Cerberus' Greece summon is natively one WarriorGhostLeaderGreece plus four
/// WarriorGhostGreece archers.  The Norselands artefact uses the same formation
/// interfaces, but its concrete classes have different lifetime/AI overrides.
///
/// Keep each world's native behaviour: one native Greece squad remains
/// untouched, the supplement adds one Greece squad and two Norselands squads.
/// The Norselands prefabs are cloned while inactive into deterministic custom
/// synced pools because the native 2.4 archer pool ID collides with FleetBoat.
/// All twenty ghosts remain tracked by the Cerberus ability for cleanup.
/// Cerberus cooldown is 22.5 seconds while the mod is enabled, instead of 30.
/// </summary>
public static class PatchDivine_GhostSquads
{
    private const float OriginalCerberusCooldownSeconds = 30f;
    private const float EnhancedCerberusCooldownSeconds = 22.5f;
    internal const int SyncIdMin = 30130;
#if ANDROID
    internal const int SyncIdMax = 30131;
#else
    internal const int SyncIdMax = 30137;
#endif

    private const int NorseLeaderSyncId = 30130;
    private const int NorseArcherSyncId = 30131;
    internal const int NorseGhostDurationSeconds = 30;
    private const string GreeceLeaderName = "Warrior_Ghost_Leader_Greece";
    private const string GreeceArcherName = "Warrior_Ghost_Greece";
    private const string NorseLeaderName = "Warrior_Ghost_Leader_norselands";
    private const string NorseArcherName = "Warrior_Ghost_norselands";
    private const string NorseSummonLeaderName = "KEM_Warrior_Ghost_Leader_Norse_CerberusSummon";
    private const string NorseSummonArcherName = "KEM_Warrior_Ghost_Norse_CerberusSummon";

    private static WarriorGhostLeader _norseLeader;
    private static WarriorGhost _norseArcher;
    private static WarriorGhostLeader _norseSummonLeader;
    private static WarriorGhost _norseSummonArcher;
    private static bool _loggedReady;
    private static bool _loggedFailure;

#if !ANDROID
    private const int GreeceLeaderSyncId = 30132;
    private const int GreeceArcherSyncId = 30133;
    private const int GhostArrowSyncId = 30134;
    private const int FireArrowSyncId = 30135;
    private const int SlingBulletSyncId = 30136;
    private const int FireSlingBulletSyncId = 30137;
    private const string GreeceSummonLeaderName = "KEM_Warrior_Ghost_Leader_Greece_EgyptSummon";
    private const string GreeceSummonArcherName = "KEM_Warrior_Ghost_Greece_EgyptSummon";

    private static WarriorGhostGreece _greeceArcher;
    private static WarriorGhostLeaderGreece _greeceSummonLeader;
    private static WarriorGhostGreece _greeceSummonArcher;
    private static bool _loggedEgyptReady;
#endif

    internal static void EnsurePools()
    {
        if (!ModConfig.Enabled.Value) return;
        if (BiomeHolder.Inst == null) return;
        int biomeIndex = BiomeHolder.Inst.BiomeIndex;
#if !ANDROID
        if (biomeIndex == WorldShopPlan.EgyptBiomeIndex)
        {
            try
            {
                EnsureEgyptPools();
            }
            catch (Exception e)
            {
                LogFailure("Egypt pool setup failed", e);
            }
            return;
        }
#endif
        if (biomeIndex != BiomeHolder.GreeceBiomeIndex) return;

        try
        {
            PoolManager pools = Managers.Inst != null ? Managers.Inst.pools : null;
            if (pools == null) return;
            if (!EnsureNorseSummonPrefabs()) return;

            bool leaderReady = EnsureSyncedPool(pools, _norseSummonLeader.gameObject,
                NorseLeaderSyncId, "ghost-leader:norse-native-behaviour");
            bool archerReady = EnsureSyncedPool(pools, _norseSummonArcher.gameObject,
                NorseArcherSyncId, "ghost-archer:norse-native-behaviour");

            if (leaderReady && archerReady && !_loggedReady)
            {
                _loggedReady = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                    "[GhostSquads] Norse native-behaviour pools ready (syncIDs=30130/30131, duration=30s)");
            }
        }
        catch (Exception e)
        {
            LogFailure("pool setup failed", e);
        }
    }

#if !ANDROID
    private static void EnsureEgyptPools()
    {
        PoolManager pools = Managers.Inst != null ? Managers.Inst.pools : null;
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

        if (!_loggedEgyptReady && EgyptPoolsReady())
        {
            _loggedEgyptReady = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                "[GhostSquads] Egypt supplemental ghost and projectile pools ready (syncIDs=30130..30137)");
        }
    }

    private static bool EnsureGreeceSummonPrefabs()
    {
        if (_greeceSummonLeader != null && _greeceSummonArcher != null && _greeceArcher != null) return true;

        var sourceLeader = FindGreecePrefab<WarriorGhostLeaderGreece>(GreeceLeaderName);
        var sourceArcher = FindGreecePrefab<WarriorGhostGreece>(GreeceArcherName);
        if (sourceLeader == null || sourceArcher == null)
        {
            LogFailure("exact Greece ghost prefabs were not found", null);
            return false;
        }

        GameObject inactiveRoot = new GameObject("KEM_EgyptGhostSquadPrefabStaging");
        inactiveRoot.SetActive(false);
        try
        {
            GameObject leaderGo = UnityEngine.Object.Instantiate(sourceLeader.gameObject, inactiveRoot.transform, false);
            GameObject archerGo = UnityEngine.Object.Instantiate(sourceArcher.gameObject, inactiveRoot.transform, false);
            var leader = leaderGo != null ? leaderGo.GetComponent<WarriorGhostLeaderGreece>() : null;
            var archer = archerGo != null ? archerGo.GetComponent<WarriorGhostGreece>() : null;
            if (leader == null || archer == null)
            {
                LogFailure("cloned prefabs did not preserve Greece behaviour components", null);
                return false;
            }

            leaderGo.SetActive(false);
            archerGo.SetActive(false);
            leaderGo.name = GreeceSummonLeaderName;
            archerGo.name = GreeceSummonArcherName;
            leaderGo.transform.SetParent(null, false);
            archerGo.transform.SetParent(null, false);
            UnityEngine.Object.DontDestroyOnLoad(leaderGo);
            UnityEngine.Object.DontDestroyOnLoad(archerGo);
            _greeceArcher = sourceArcher;
            _greeceSummonLeader = leader;
            _greeceSummonArcher = archer;
            return true;
        }
        finally
        {
            UnityEngine.Object.Destroy(inactiveRoot);
        }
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
        GameObject ghostArrow = ResolveAttackProjectilePrefab(_norseArcher._arrowAttack);
        if (ghostArrow == null) ghostArrow = ResolveArrowGameObject(_norseArcher._arrowPrefab);
        yield return (ghostArrow, GhostArrowSyncId);
        yield return (ResolveAttackProjectilePrefab(_norseArcher._fireArrowAttack), FireArrowSyncId);
        yield return (ResolveAttackProjectilePrefab(_greeceArcher._arrowAttack), SlingBulletSyncId);
        yield return (ResolveAttackProjectilePrefab(_greeceArcher._fireArrowAttack), FireSlingBulletSyncId);
    }

    internal static bool EgyptPoolsReady()
    {
        PoolManager pools = Managers.Inst != null ? Managers.Inst.pools : null;
        if (pools == null || _norseArcher == null || _greeceArcher == null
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
        GameObject fallback = ResolveArrowGameObject(_greeceArcher._arrowPrefab);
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

    private static bool EnsureNorseSummonPrefabs()
    {
        if (_norseSummonLeader != null && _norseSummonArcher != null && _norseArcher != null) return true;

        FindSourcePrefabs();
        if (_norseLeader == null || _norseArcher == null)
        {
            LogFailure("unique exact Norselands ghost prefabs were not found", null);
            return false;
        }

        GameObject inactiveRoot = new GameObject("KEM_GhostSquadPrefabStaging");
        inactiveRoot.SetActive(false);
        try
        {
            GameObject leaderGo = UnityEngine.Object.Instantiate(
                _norseLeader.gameObject, inactiveRoot.transform, false);
            GameObject archerGo = UnityEngine.Object.Instantiate(
                _norseArcher.gameObject, inactiveRoot.transform, false);
            if (leaderGo == null || archerGo == null)
            {
                LogFailure("inactive Norselands prefab clone returned null", null);
                return false;
            }

            leaderGo.SetActive(false);
            archerGo.SetActive(false);
            leaderGo.name = NorseSummonLeaderName;
            archerGo.name = NorseSummonArcherName;

            WarriorGhostLeader summonLeader = leaderGo.GetComponent<WarriorGhostLeader>();
            WarriorGhost summonArcher = archerGo.GetComponent<WarriorGhost>();
            if (summonLeader == null || summonArcher == null
                || summonLeader.TryCast<WarriorGhostLeaderGreece>() != null
                || summonArcher.TryCast<WarriorGhostGreece>() != null)
            {
                LogFailure("cloned prefabs did not preserve Norselands behaviour components", null);
                return false;
            }

            leaderGo.transform.SetParent(null, false);
            archerGo.transform.SetParent(null, false);
            UnityEngine.Object.DontDestroyOnLoad(leaderGo);
            UnityEngine.Object.DontDestroyOnLoad(archerGo);
            _norseSummonLeader = summonLeader;
            _norseSummonArcher = summonArcher;
            return true;
        }
        finally
        {
            UnityEngine.Object.Destroy(inactiveRoot);
        }
    }

    private static void FindSourcePrefabs()
    {
        const string directory = "Prefabs/Characters";
        const string norseDirectory = directory + "/Norselands/";
        if (_norseLeader == null)
        {
            GameObject prefab = Resources.Load<GameObject>(norseDirectory + NorseLeaderName);
            WarriorGhostLeader direct = prefab != null ? prefab.GetComponent<WarriorGhostLeader>() : null;
            if (direct != null && direct.gameObject.name == NorseLeaderName
                && direct.TryCast<WarriorGhostLeaderGreece>() == null)
            {
                _norseLeader = direct;
            }
            else
            {
                WarriorGhostLeader norse = null;
                int norseMatches = 0;
                var leaders = Resources.LoadAll<WarriorGhostLeader>(directory);
                for (int i = 0; leaders != null && i < leaders.Length; i++)
                {
                    WarriorGhostLeader leader = leaders[i];
                    if (leader == null || leader.gameObject == null) continue;
                    if (leader.gameObject.name == NorseLeaderName
                        && leader.TryCast<WarriorGhostLeaderGreece>() == null)
                    {
                        norse = leader;
                        norseMatches++;
                    }
                }
                _norseLeader = norseMatches == 1 ? norse : null;
            }
        }

        if (_norseArcher == null)
        {
            GameObject prefab = Resources.Load<GameObject>(norseDirectory + NorseArcherName);
            WarriorGhost direct = prefab != null ? prefab.GetComponent<WarriorGhost>() : null;
            if (direct != null && direct.gameObject.name == NorseArcherName
                && direct.TryCast<WarriorGhostGreece>() == null)
            {
                _norseArcher = direct;
            }
            else
            {
                WarriorGhost norse = null;
                int norseMatches = 0;
                var archers = Resources.LoadAll<WarriorGhost>(directory);
                for (int i = 0; archers != null && i < archers.Length; i++)
                {
                    WarriorGhost archer = archers[i];
                    if (archer == null || archer.gameObject == null) continue;
                    if (archer.gameObject.name == NorseArcherName
                        && archer.TryCast<WarriorGhostGreece>() == null)
                    {
                        norse = archer;
                        norseMatches++;
                    }
                }
                _norseArcher = norseMatches == 1 ? norse : null;
            }
        }
    }

    private static bool EnsureSyncedPool(PoolManager manager, GameObject prefab, int syncId, string label)
    {
        if (manager.cachedSyncIdPoolPairs != null && manager.cachedSyncIdPoolPairs.ContainsKey(syncId))
        {
            Pool byId = manager.cachedSyncIdPoolPairs[syncId];
            if (byId == null || byId.prefab != prefab)
            {
                LogFailure("syncID " + syncId + " is already owned by another prefab", null);
                return false;
            }
        }

        Pool pool = Pool.GetPoolFromPrefabAsset(prefab);
        if (pool == null)
        {
            Pool[] physicalPools = manager.GetComponentsInChildren<Pool>();
            for (int i = 0; i < physicalPools.Length; i++)
            {
                Pool old = physicalPools[i];
                if (old != null && old.prefab == prefab)
                    UnityEngine.Object.Destroy(old.gameObject);
            }

            pool = manager.CreatePoolFor(prefab);
            if (pool == null)
            {
                LogFailure("CreatePoolFor returned null for " + label, null);
                return false;
            }
            pool.sync = true;
            pool.syncID = (short)syncId;
        }

        if (!pool.sync || pool.syncID != syncId)
        {
            LogFailure(label + " has unexpected pool sync configuration", null);
            return false;
        }

        if (manager.cachedPools != null && !manager.cachedPools.Contains(pool))
            manager.cachedPools.Add(pool);
        if (manager.cachedNamePoolPairs != null)
        {
            if (manager.cachedNamePoolPairs.ContainsKey(prefab.name)
                && manager.cachedNamePoolPairs[prefab.name] != pool)
            {
                LogFailure(label + " prefab name is already mapped to another pool", null);
                return false;
            }
            manager.cachedNamePoolPairs[prefab.name] = pool;
        }
        if (manager.cachedSyncIdPoolPairs != null)
            manager.cachedSyncIdPoolPairs[syncId] = pool;
        return true;
    }

    private static bool PoolsReady()
    {
        if (_norseSummonLeader == null || _norseSummonArcher == null) return false;
        Pool leaderPool = Pool.GetPoolFromPrefabAsset(_norseSummonLeader.gameObject);
        Pool archerPool = Pool.GetPoolFromPrefabAsset(_norseSummonArcher.gameObject);
        return leaderPool != null && leaderPool.sync && leaderPool.syncID == NorseLeaderSyncId
            && archerPool != null && archerPool.sync && archerPool.syncID == NorseArcherSyncId;
    }

    internal static void AfterActivate(SummonGhostSteedAbility ability)
    {
        if (!ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth) return;
        if (ability == null || ability.gameObject == null || !ability.gameObject.activeInHierarchy) return;
        if (BiomeHolder.Inst == null || BiomeHolder.Inst.BiomeIndex != BiomeHolder.GreeceBiomeIndex) return;
        if (ability._rider == null || ability._vanguardPrefab == null || ability._archerPrefab == null) return;
        if (ability._vanguardPrefab.gameObject.name != GreeceLeaderName
            || ability._archerPrefab.gameObject.name != GreeceArcherName) return;

        // The native formation routine has one shared _spawnedLeader. Increasing
        // only its two count fields would attach all archers to the last leader,
        // so retain the native 1+4 and add three complete local formations.
        if (ability._vanguardsToSpawn != 1 || ability._archersToSpawn != 4)
        {
            LogFailure("native Cerberus summon is no longer configured as 1 leader + 4 archers", null);
            return;
        }
        if (ability.TryCast<IGhostHolder>() == null)
        {
            LogFailure("SummonGhostSteedAbility could not cast to IGhostHolder", null);
            return;
        }

        EnsurePools();
        if (!PoolsReady())
        {
            LogFailure("supplement pools were not ready at activation", null);
            return;
        }

        ability.StartCoroutine(SpawnSupplementalSquads(ability).WrapToIl2Cpp());
    }

    internal static void ApplyCooldownProfile(SummonGhostSteedAbility ability)
    {
        if (ability == null) return;
        ability._cooldown = ModConfig.Enabled.Value
            ? EnhancedCerberusCooldownSeconds
            : OriginalCerberusCooldownSeconds;
    }

    private static IEnumerator SpawnSupplementalSquads(SummonGhostSteedAbility ability)
    {
        float deadline = Time.time + 3f;
        while (ability != null && ability.gameObject != null && ability.gameObject.activeInHierarchy
            && ability._activeGhosts != null && ability._activeGhosts.Count < 5 && Time.time < deadline)
            yield return null;

        if (!CanContinue(ability) || ability._activeGhosts.Count < 5)
        {
            LogFailure("native 1+4 squad did not finish before the supplement timeout", null);
            yield break;
        }

        IGhostHolder holder = ability.TryCast<IGhostHolder>();
        if (holder == null) yield break;

        // Native squad #1 is Greece. Add Greece #2, then two true Norselands
        // behaviour squads. Every squad has its own local formation leader.
        for (int squadIndex = 1; squadIndex <= 3; squadIndex++)
        {
            bool isNorse = squadIndex > 1;
            WarriorGhostLeader leaderPrefab = isNorse ? _norseSummonLeader : ability._vanguardPrefab;
            WarriorGhost archerPrefab = isNorse ? _norseSummonArcher : ability._archerPrefab;
            int duration = isNorse ? NorseGhostDurationSeconds : 0;

            if (!CanContinue(ability)) yield break;
            WarriorGhostLeader leader = null;
            HelsGhost leaderGhost = SpawnGhost(
                ability, holder, leaderPrefab.gameObject, squadIndex, 0, duration);
            if (leaderGhost == null) yield break;
            leaderGhost.AddToFormation(ref leader);
            if (leader == null)
            {
                LogFailure("spawned leader did not establish a formation", null);
                yield break;
            }
            yield return null;

            for (int member = 1; member <= 4; member++)
            {
                if (!CanContinue(ability)) yield break;
                HelsGhost archer = SpawnGhost(
                    ability, holder, archerPrefab.gameObject, squadIndex, member, duration);
                if (archer == null) yield break;
                archer.AddToFormation(ref leader);
                yield return null;
            }
        }

        if (CanContinue(ability) && ability._activeGhosts.Count == 20)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                "[GhostSquads] Cerberus summon completed: leaders=4 archers=16 (2 Greece / 2 Norse native behaviour)");
        }
        else if (CanContinue(ability))
        {
            LogFailure(
                "supplement finished with an unexpected tracked ghost count="
                + ability._activeGhosts.Count,
                null);
        }
    }

    private static HelsGhost SpawnGhost(
        SummonGhostSteedAbility ability,
        IGhostHolder holder,
        GameObject prefab,
        int squadIndex,
        int memberIndex,
        int durationSeconds)
    {
        try
        {
            float facing = ability._rider.transform.localScale.x >= 0f ? 1f : -1f;
            float squadOffset = 1.5f - (squadIndex - 1) * 1.75f;
            float memberOffset = memberIndex == 0 ? 0f : memberIndex * 0.28f;
            Vector3 position = ability.transform.position;
            position.x += (squadOffset - memberOffset) * facing;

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

    private static bool CanContinue(SummonGhostSteedAbility ability)
    {
        return ModConfig.Enabled.Value && NetworkBigBoss.HasWorldAuth
            && ability != null && ability.gameObject != null && ability.gameObject.activeInHierarchy
            && ability._rider != null && ability._activeGhosts != null;
    }

    private static void LogFailure(string message, Exception exception)
    {
        if (_loggedFailure) return;
        _loggedFailure = true;
        string text = "[GhostSquads] " + message;
        if (exception != null) text += ": " + exception;
        KingdomEnhancedPlugin.Instance?.LogSource.LogError(text);
    }
}

[HarmonyPatch(typeof(SummonGhostSteedAbility), nameof(SummonGhostSteedAbility.Activate))]
public static class SummonGhostSteedAbility_ExpandedSquads_Patch
{
    [HarmonyPrefix]
    public static void Activate_Prefix(SummonGhostSteedAbility __instance)
    {
        PatchDivine_GhostSquads.ApplyCooldownProfile(__instance);
    }

    [HarmonyPostfix]
    public static void Activate_Postfix(SummonGhostSteedAbility __instance)
    {
        PatchDivine_GhostSquads.AfterActivate(__instance);
    }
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
/// in the il2cpp trampoline).  Skip it there; in normal play the ability is
/// active and the original runs untouched.
/// </summary>
[HarmonyPatch(typeof(SummonGhostSteedAbility), "UpdateSummonStatus")]
public static class SummonGhostSteedAbility_UpdateSummonStatus_Teardown_Guard_Patch
{
    [HarmonyPrefix]
    public static bool Prefix(SummonGhostSteedAbility __instance)
    {
        if (__instance == null || __instance.gameObject == null) return false;
        if (!__instance.gameObject.activeInHierarchy) return false;
        return true;
    }
}

[HarmonyPatch(typeof(SummonGhostSteedAbility), nameof(SummonGhostSteedAbility.DespawnUnits))]
public static class SummonGhostSteedAbility_DespawnUnits_Cooldown_Patch
{
    [HarmonyPrefix]
    public static void Prefix(SummonGhostSteedAbility __instance)
    {
        PatchDivine_GhostSquads.ApplyCooldownProfile(__instance);
    }
}
