using KingdomEnhancedMod;
using UnityEngine;
using Object = UnityEngine.Object;

const int NorseLeaderId = 30130;
const int NorseArcherId = 30131;
const int GreeceLeaderId = 30132;
const int GreeceArcherId = 30133;
const int GhostArrowId = 30134;

(string Name, Action Test)[] tests =
{
    ("Unloading raw ghost assets preserves the clones and projectile pools", UnloadPreservesClones),
    ("Losing one summon clone replaces only that clone", ReplaceOnlyMissingClone),
    ("Double InitPools retires all obsolete pools before the replacement is registered", DoubleInitKeepsReplacement),
    ("Destroyed ID and name entries recover without a false conflict", DeadCacheEntriesRecover),
    ("A live foreign sync ID owner survives and diagnostics resume after recovery", ForeignSyncIdFailsClosed),
    ("A live foreign name owner blocks pool creation", ForeignNameFailsClosed),
};
int failures = 0;
foreach (var (name, test) in tests)
{
    try
    {
        test();
        Console.WriteLine("PASS " + name);
    }
    catch (Exception e)
    {
        failures++;
        Console.WriteLine("FAIL " + name + " — " + e.Message);
    }
}
Console.WriteLine($"GhostSquads pools: {tests.Length - failures} passed, {failures} failed");
return failures == 0 ? 0 : 1;

void UnloadPreservesClones()
{
    var (manager, sources, projectiles) = SetUp(WorldShopPlan.EgyptBiomeIndex);
    var originalPools = Enumerable.Range(NorseLeaderId, 8).Select(id => manager.cachedSyncIdPoolPairs[id]).ToArray();
    var originalClones = originalPools.Take(4).Select(pool => pool.prefab).ToArray();
    Require(originalClones.All(prefab => prefab.Persistent && !prefab.activeSelf), "summon clones must stay inactive and persistent");
    int cloneCount = Resources.CloneCount;
    int loadCount = Resources.LoadCount;

    Resources.UnloadUnusedAssets();
    Require(sources.All(source => source == null && !ReferenceEquals(source, null)), "raw templates must become Unity fake-null");
    bool readyImmediatelyAfterUnload = PatchDivine_GhostSquads.EgyptPoolsReady();
    PatchDivine_GhostSquads.EnsurePools();
    Require(readyImmediatelyAfterUnload, "unloading raw assets invalidated readiness");
    for (int i = 0; i < originalPools.Length; i++)
        Require(ReferenceEquals(originalPools[i], manager.cachedSyncIdPoolPairs[NorseLeaderId + i]),
            $"syncID {NorseLeaderId + i} changed after raw assets were unloaded");

    manager.InitPools();
    PatchDivine_GhostSquads.EnsurePools();
    Object.EndFrame();
    Require(PatchDivine_GhostSquads.EgyptPoolsReady(), "rebuild after unloading raw assets left Egypt unready");
    Require(Resources.CloneCount == cloneCount && Resources.LoadCount == loadCount, "loaded or cloned a raw template again");
    for (int i = 0; i < originalClones.Length; i++) RequireRegistered(manager, originalClones[i], NorseLeaderId + i);
    for (int i = 0; i < projectiles.Length; i++) RequireRegistered(manager, projectiles[i], GhostArrowId + i);

    // Read the regular Norse attack descriptor as well as the legacy fallback used above.
    var archer = originalClones[1].GetComponent<WarriorGhost>();
    archer._arrowAttack = Attack(projectiles[0].GetComponent<Arrow>());
    archer._arrowPrefab = null;
    manager.InitPools();
    PatchDivine_GhostSquads.EnsurePools();
    Object.EndFrame();
    RequireRegistered(manager, projectiles[0], GhostArrowId);
    Require(PatchDivine_GhostSquads.EgyptPoolsReady(), "regular Norse attack descriptor became unusable");

    var greeceArcher = originalClones[3].GetComponent<WarriorGhost>();
    greeceArcher._arrowPrefab = new GameObject("Unregistered fallback").Attach(new Arrow());
    Require(!PatchDivine_GhostSquads.EgyptPoolsReady(), "Egypt skipped the Greek archer's legacy arrow reference");
}

void ReplaceOnlyMissingClone()
{
    foreach (int missingId in new[] { NorseLeaderId, NorseArcherId, GreeceLeaderId, GreeceArcherId })
    {
        var (manager, _, _) = SetUp(WorldShopPlan.EgyptBiomeIndex);
        var clones = Enumerable.Range(NorseLeaderId, 4).ToDictionary(id => id, id => manager.cachedSyncIdPoolPairs[id].prefab);
        int cloneCount = Resources.CloneCount;
        int loadCount = Resources.LoadCount;
        Object.Destroy(clones[missingId]);
        Object.EndFrame();
        manager.InitPools();

        PatchDivine_GhostSquads.EnsurePools();
        Object.EndFrame();
        Require(Resources.CloneCount == cloneCount + 1, $"expected one replacement for syncID {missingId}");
        Require(Resources.LoadCount == loadCount + 1, $"expected to resolve only the source for syncID {missingId}");
        Require(manager.GetComponentsInChildren<Pool>(true).Count(p => p.sync && p.syncID == missingId) == 1,
            $"orphaned physical pool survived for syncID {missingId}");
        foreach (var (id, original) in clones)
        {
            var actual = manager.cachedSyncIdPoolPairs[id].prefab;
            Require(ReferenceEquals(original, actual) == (id != missingId), $"wrong clone identity for syncID {id}");
            RequireRegistered(manager, actual, id);
        }
    }
}

void DoubleInitKeepsReplacement()
{
    // The first EnsurePools represents re-registration from Init_Prefix.
    var (manager, _, _) = SetUp(BiomeHolder.GreeceBiomeIndex);
    Pool pool1 = manager.cachedSyncIdPoolPairs[NorseLeaderId];
    GameObject prefab = pool1.prefab;
    RequireRegistered(manager, prefab, NorseLeaderId);

    manager.InitPools();
    Require(Pool.GetPoolFromPrefabAsset(prefab) == null && manager.cachedPools.Count == 0
        && manager.cachedNamePoolPairs.Count == 0 && manager.cachedSyncIdPoolPairs.Count == 0,
        "native InitPools must clear the prefab table and all three caches");

    // Include stale entries left under our own prefab name / old sync IDs plus a live unrelated entry.
    var inactiveOld = manager.CreatePoolFor(prefab);
    inactiveOld.syncID = 30002;
    inactiveOld.gameObject.SetActive(false);
    manager.cachedPools.Add(pool1);
    manager.cachedPools.Add(inactiveOld);
    manager.cachedNamePoolPairs[prefab.name] = pool1;
    manager.cachedSyncIdPoolPairs[NorseLeaderId] = pool1;
    manager.cachedSyncIdPoolPairs[inactiveOld.syncID] = inactiveOld;
    var unrelatedPrefab = new GameObject("Unrelated");
    var unrelated = manager.CreatePoolFor(unrelatedPrefab);
    unrelated.sync = true;
    unrelated.syncID = 31000;
    manager.cachedPools.Add(unrelated);
    manager.cachedSyncIdPoolPairs[unrelated.syncID] = unrelated;
    manager.cachedNamePoolPairs[unrelatedPrefab.name] = unrelated;

    PatchDivine_GhostSquads.EnsurePools(); // Init_Postfix re-registration
    Require(pool1.DisableCount == 1 && pool1.PrefabMappingAtDisable == null,
        "Pool_1 did not run OnDisable synchronously before Pool_2 registration");
    Pool pool2 = RequireRegistered(manager, prefab, NorseLeaderId);
    Require(pool1 != null && !ReferenceEquals(pool1, pool2), "old pool should still exist until frame end");
    Require(!manager.cachedPools.Contains(pool1) && !manager.cachedPools.Contains(inactiveOld)
        && !manager.cachedSyncIdPoolPairs.ContainsKey(inactiveOld.syncID),
        "obsolete cache entries survived replacement");

    Object.EndFrame();
    Require(pool1 == null && inactiveOld == null && pool1.DisableCount == 1 && inactiveOld.DisableCount == 1,
        "a retired pool survived or ran OnDisable again at frame end");
    Require(ReferenceEquals(pool2, RequireRegistered(manager, prefab, NorseLeaderId)), "frame-end destruction wiped Pool_2");
    Require(ReferenceEquals(unrelated, RequireRegistered(manager, unrelatedPrefab, unrelated.syncID)), "unrelated pool changed");
}

void DeadCacheEntriesRecover()
{
    var (manager, _, _) = SetUp(BiomeHolder.GreeceBiomeIndex);
    Pool dead = manager.cachedSyncIdPoolPairs[NorseLeaderId];
    GameObject prefab = dead.prefab;
    Object.Destroy(dead.gameObject);
    Object.EndFrame();
    manager.cachedPools.Remove(dead);
    Require(dead == null && !ReferenceEquals(dead, null), "expected a destroyed pool wrapper in both dictionaries");

    PatchDivine_GhostSquads.EnsurePools();
    RequireRegistered(manager, prefab, NorseLeaderId);
    Require(Errors().Count == 0, "destroyed entries reported a conflict");
}

void ForeignSyncIdFailsClosed()
{
    var (manager, sources, _) = SetUp(BiomeHolder.GreeceBiomeIndex);
    var wantedPrefab = manager.cachedSyncIdPoolPairs[NorseLeaderId].prefab;
    manager.InitPools();
    var foreign = manager.CreatePoolFor(new GameObject("ForeignSyncPrefab"));
    foreign.sync = true;
    foreign.syncID = NorseLeaderId;
    foreign.gameObject.name = "ForeignSyncPool";
    manager.cachedPools.Add(foreign);
    manager.cachedNamePoolPairs[foreign.prefab.name] = foreign;
    manager.cachedSyncIdPoolPairs[NorseLeaderId] = foreign;

    PatchDivine_GhostSquads.EnsurePools();
    Require(ReferenceEquals(foreign, RequireRegistered(manager, foreign.prefab, NorseLeaderId)), "overwrote foreign owner");
    Require(Pool.GetPoolFromPrefabAsset(wantedPrefab) == null, "created a pool despite a sync ID conflict");
    Require(Errors().Count == 1 && Errors()[0].Contains("30130") && Errors()[0].Contains("ForeignSyncPool")
        && Errors()[0].Contains("ForeignSyncPrefab"), "missing sync ID conflict details");
    PatchDivine_GhostSquads.EnsurePools();
    Require(Errors().Count == 1, "partial readiness reset the error latch");

    manager.cachedSyncIdPoolPairs.Remove(NorseLeaderId);
    PatchDivine_GhostSquads.EnsurePools();
    Require(Pool.GetPoolFromPrefabAsset(wantedPrefab) == null && !manager.cachedSyncIdPoolPairs.ContainsKey(NorseLeaderId),
        "created a duplicate sync ID pool while a foreign physical pool still owned 30130");
    Require(Errors().Count == 1, "uncached physical sync ID conflict reset the error latch");

    string foreignName = foreign.prefab.name;
    Object.Destroy(foreign.gameObject);
    Object.EndFrame();
    manager.cachedPools.Remove(foreign);
    manager.cachedNamePoolPairs.Remove(foreignName);

    PatchDivine_GhostSquads.EnsurePools();
    RequireRegistered(manager, wantedPrefab, NorseLeaderId);

    NetworkBigBoss.HasWorldAuth = true;
    var ability = new GameObject("Cerberus").Attach(new SummonGhostSteedAbility
    {
        _rider = new GameObject("Rider").Attach(new Component()),
        _vanguardPrefab = sources[2].GetComponent<WarriorGhostLeader>(),
        _archerPrefab = sources[3].GetComponent<WarriorGhost>(),
        _vanguardsToSpawn = 1,
        _archersToSpawn = 4,
    });
    PatchDivine_GhostSquads.AfterActivate(ability);
    Require(ability.StartedCoroutines == 1, "Cerberus did not start its supplement with valid caches");

    var hijacker = manager.CreatePoolFor(new GameObject("HijackSyncPrefab"));
    hijacker.gameObject.name = "HijackSyncPool";
    manager.cachedSyncIdPoolPairs[NorseLeaderId] = hijacker;
    PatchDivine_GhostSquads.AfterActivate(ability);
    Require(ability.StartedCoroutines == 1, "Cerberus still spawned with a foreign sync mapping");
    Require(Errors().Count == 2, "recovery did not reset the error latch");
}

void ForeignNameFailsClosed()
{
    var (manager, _, _) = SetUp(BiomeHolder.GreeceBiomeIndex);
    var wantedPrefab = manager.cachedSyncIdPoolPairs[NorseLeaderId].prefab;
    manager.InitPools();
    var foreign = manager.CreatePoolFor(new GameObject("ForeignNamePrefab"));
    foreign.gameObject.name = "ForeignNamePool";
    manager.cachedNamePoolPairs[wantedPrefab.name] = foreign;

    PatchDivine_GhostSquads.EnsurePools();
    Require(ReferenceEquals(foreign, manager.cachedNamePoolPairs[wantedPrefab.name]), "overwrote foreign name owner");
    Require(Pool.GetPoolFromPrefabAsset(wantedPrefab) == null && !manager.cachedSyncIdPoolPairs.ContainsKey(NorseLeaderId),
        "name conflict left a partially registered pool");
    Require(Errors().Count == 1 && Errors()[0].Contains("ForeignNamePool") && Errors()[0].Contains("ForeignNamePrefab"),
        "missing name conflict details");
}

(PoolManager Manager, GameObject[] Sources, GameObject[] Projectiles) SetUp(int biome)
{
    // Reset the scene and process-level prefab cache between cases.
    if (Managers.Inst.pools != null) Object.Destroy(Managers.Inst.pools.gameObject);
    PatchDivine_GhostSquads.TryGetEgyptSquadPrefabs(out var greeceLeader, out var greeceArcher, out var norseLeader, out var norseArcher);
    foreach (var prefab in new Component[] { greeceLeader, greeceArcher, norseLeader, norseArcher })
        if (prefab != null) Object.Destroy(prefab.gameObject);
    Object.EndFrame();
    Resources.UnloadUnusedAssets();
    Pool.ClearPrefabTable();
    Errors().Clear();

    var ghostArrow = new GameObject("GhostArrow").Attach(new Arrow());
    var fireArrow = new GameObject("FireArrow").Attach(new Arrow());
    var sling = new GameObject("GhostSlingBullet").Attach(new Arrow());
    var fireSling = new GameObject("FireSlingBullet").Attach(new Arrow());
    var sources = new[]
    {
        RegisterGhost("Norselands", "Warrior_Ghost_Leader_norselands", new WarriorGhostLeader()),
        RegisterGhost("Norselands", "Warrior_Ghost_norselands", new WarriorGhost
        {
            _arrowPrefab = ghostArrow,
            _fireArrowAttack = Attack(fireArrow),
        }),
        RegisterGhost("Greece", "Warrior_Ghost_Leader_Greece", new WarriorGhostLeaderGreece()),
        RegisterGhost("Greece", "Warrior_Ghost_Greece", new WarriorGhostGreece
        {
            _arrowAttack = Attack(sling),
            _fireArrowAttack = Attack(fireSling),
            _arrowPrefab = ghostArrow,
        }),
    };
    BiomeHolder.Inst.BiomeIndex = biome;
    var manager = new GameObject("PoolManager").Attach(new PoolManager());
    Managers.Inst.pools = manager;
    manager.InitPools();
    PatchDivine_GhostSquads.EnsurePools();
    return (manager, sources, new[] { ghostArrow.gameObject, fireArrow.gameObject, sling.gameObject, fireSling.gameObject });
}

static ArrowAttack Attack(Arrow arrow) => new() { _arrowPrefab = arrow };

static GameObject RegisterGhost(string biome, string name, Component component)
{
    var prefab = new GameObject(name);
    prefab.Attach(component);
    Resources.Register($"Prefabs/Characters/{biome}/{name}", prefab);
    return prefab;
}

static Pool RequireRegistered(PoolManager manager, GameObject prefab, int id)
{
    var pool = Pool.GetPoolFromPrefabAsset(prefab);
    Require(pool != null && pool.prefab == prefab && pool.sync && pool.syncID == id, $"prefab table missing valid pool for {id}");
    Require(manager.cachedPools.Contains(pool) && manager.cachedNamePoolPairs.GetValueOrDefault(prefab.name) == pool
        && manager.cachedSyncIdPoolPairs.GetValueOrDefault(id) == pool, $"manager cache disagrees with prefab table for {id}");
    return pool;
}

static List<string> Errors() => KingdomEnhancedPlugin.Instance.LogSource.Errors;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
