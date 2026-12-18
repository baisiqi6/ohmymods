using KingdomEnhancedMod;
using UnityEngine;
using Object = UnityEngine.Object;

const int NorseLeaderId = 30130;
const int NorseArcherId = 30131;
const int GreeceLeaderId = 30132;
const int GreeceArcherId = 30133;
const int GhostArrowId = 30134;
const int CerberusAnubisId = 30396;

(string Name, Action Test)[] tests =
{
    ("Unloading raw ghost assets preserves the clones and projectile pools", UnloadPreservesClones),
    ("Losing one summon clone replaces only that clone", ReplaceOnlyMissingClone),
    ("Double InitPools retires all obsolete pools before the replacement is registered", DoubleInitKeepsReplacement),
    ("Destroyed ID and name entries recover without a false conflict", DeadCacheEntriesRecover),
    ("A live foreign sync ID owner survives and diagnostics resume after recovery", ForeignSyncIdFailsClosed),
    ("A live foreign name owner blocks pool creation", ForeignNameFailsClosed),
    ("Cerberus resolves the Egypt resource, biome swaps and character scan", CerberusAnubisSourcePaths),
    ("Cerberus shares the knight escort FX pools", CerberusSharesKnightEffects),
    ("Cerberus heals unloaded Anubis source and FX while retaining its template", CerberusRepairsUnloadedEffects),
    ("Corrupt shared FX disable only the Anubis summon", CorruptSharedEffectsFailClosed),
    ("Anubis sync conflict preserves native activation and Norse pools are optional", CerberusPoolConflictIsolation),
    ("Cerberus plan clamps all counts and mirrors bounded spawn offsets", CerberusPlanMatrix),
    ("Cerberus suppresses the native first squad and starts supplements synchronously", CerberusNoNativeSquad),
    ("Despawn and repeated activation invalidate earlier supplements", CerberusCancelsPreviousGeneration),
    ("Cerberus restores native fields on exception and resolves an empty summon", CerberusFailedActivationAndSpawn),
    ("Cerberus handles native-only, default, maximum and disabled counts", CerberusNativeAndMaxCounts),
    ("Missing DLC silently degrades Cerberus and all-zero skips activation", CerberusWithoutDlcAndAllZero),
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

void CerberusAnubisSourcePaths()
{
    foreach (string path in new[] { "direct", "swap", "biome-path", "scan" })
    {
        var (manager, _, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
        var source = RegisterAnubis(path);
        // Host with local slider = 0 must still register 30396/FX deterministically for co-op parity,
        // without colliding with GreeceLeaderId (30132).
        SetCounts(0, 2, 2);
        PatchDivine_GhostSquads.EnsurePools();

        var clone = manager.cachedSyncIdPoolPairs[CerberusAnubisId].prefab;
        Require(clone != source.gameObject && clone.name == PatchDivine_GhostSquads.CerberusAnubisPrefabName
            && !clone.activeSelf && clone.Persistent && clone.transform.Parent == null, $"incorrect template for {path}");
        RequireRegistered(manager, clone, CerberusAnubisId);
        RequireRegistered(manager, source._spawnEffectPrefab, 30141);
        RequireRegistered(manager, source._deSpawnEffectPrefab, 30142);
        Require(PatchDivine_GhostSquads.CerberusAnubisPoolsReady(manager) && Errors().Count == 0,
            $"Anubis dependencies were not ready for {path}");
    }
}

void CerberusSharesKnightEffects()
{
    // Order 1 (PC): EgyptKnightSquad registers 30141/30142 before GhostSquads.
    var (manager, _, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
    var source = RegisterAnubis();
    Pool spawn = RegisterPool(manager, source._spawnEffectPrefab, 30141);
    Pool despawn = RegisterPool(manager, source._deSpawnEffectPrefab, 30142);
    SetCounts(4, 2, 2);
    PatchDivine_GhostSquads.EnsurePools();

    Require(RequireRegistered(manager, source._spawnEffectPrefab, 30141) == spawn
        && RequireRegistered(manager, source._deSpawnEffectPrefab, 30142) == despawn,
        "Cerberus displaced shared FX pools");
    Require(!manager.cachedSyncIdPoolPairs.ContainsKey(30133) && !manager.cachedSyncIdPoolPairs.ContainsKey(30134),
        "Cerberus registered duplicate FX pools");
    Require(PatchDivine_GhostSquads.CerberusAnubisPoolsReady(manager) && Errors().Count == 0, "shared FX rejected");

    // Unloading knight-owned 30141/30142 FX recovers cleanly under the same canonical IDs.
    var clone = manager.cachedSyncIdPoolPairs[CerberusAnubisId].prefab;
    Resources.UnloadUnusedAssets();
    var replacement = RegisterAnubis();
    PatchDivine_GhostSquads.EnsurePools();
    Object.EndFrame();
    Require(spawn == null && despawn == null, "orphaned knight-owned FX pools were not retired");
    RequireRegistered(manager, clone, CerberusAnubisId);
    RequireRegistered(manager, replacement._spawnEffectPrefab, 30141);
    RequireRegistered(manager, replacement._deSpawnEffectPrefab, 30142);
    Require(PatchDivine_GhostSquads.CerberusAnubisPoolsReady(manager) && Errors().Count == 0,
        "shared knight FX recovery failed after unload");

    // Order 2 (Android 2.4.5): GhostSquads registers first -> still maps canonical 30141/30142.
    var (manager2, _, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
    var source2 = RegisterAnubis();
    PatchDivine_GhostSquads.EnsurePools();
    RequireRegistered(manager2, source2._spawnEffectPrefab, 30141);
    RequireRegistered(manager2, source2._deSpawnEffectPrefab, 30142);
    Require(PatchDivine_GhostSquads.CerberusAnubisPoolsReady(manager2) && Errors().Count == 0,
        "GhostSquads-first registration did not use canonical 30141/30142 FX IDs");
}

void CerberusRepairsUnloadedEffects()
{
    var (manager, _, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
    var source = RegisterAnubis("scan");
    SetCounts(4, 2, 2);
    PatchDivine_GhostSquads.EnsurePools();
    var clone = manager.cachedSyncIdPoolPairs[CerberusAnubisId].prefab;
    var ghost = clone.GetComponent<WarriorGhostLeader>();
    Pool oldSpawnPool = manager.cachedSyncIdPoolPairs[30141];
    Pool oldDespawnPool = manager.cachedSyncIdPoolPairs[30142];

    Resources.UnloadUnusedAssets();
    Require(source == null && !ReferenceEquals(source, null) && ghost != null
        && ghost._spawnEffectPrefab == null && ghost._deSpawnEffectPrefab == null, "fixture did not unload source and FX");
    Require(!PatchDivine_GhostSquads.CerberusAnubisPoolsReady(manager), "unloaded FX reported ready");
    var replacement = RegisterAnubis("scan");

    PatchDivine_GhostSquads.EnsurePools();
    Object.EndFrame();
    Require(oldSpawnPool == null && oldDespawnPool == null, "orphaned FX pools were never retired");
    RequireRegistered(manager, clone, CerberusAnubisId);
    Require(ghost._spawnEffectPrefab == replacement._spawnEffectPrefab
        && ghost._deSpawnEffectPrefab == replacement._deSpawnEffectPrefab, "new FX were not restored on the existing clone");
    RequireRegistered(manager, ghost._spawnEffectPrefab, 30141);
    RequireRegistered(manager, ghost._deSpawnEffectPrefab, 30142);

    manager.InitPools();
    PatchDivine_GhostSquads.EnsurePools();
    Object.EndFrame();
    RequireRegistered(manager, clone, CerberusAnubisId);
    Require(PatchDivine_GhostSquads.CerberusAnubisPoolsReady(manager) && Errors().Count == 0,
        "InitPools did not restore the Anubis dependency chain");
}

void CorruptSharedEffectsFailClosed()
{
    var (manager, sources, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
    var source = RegisterAnubis();
    var conflict = RegisterPool(manager, source._spawnEffectPrefab, 30141);
    manager.cachedSyncIdPoolPairs.Remove(30141);
    SetCounts(4, 2, 1);
    var ability = CreateAbility(manager, sources);
    Activate(ability);
    RunSupplement(ability);
    Require(ability._activeGhosts.Count == 15 && ability._activeGhosts.All(ghost => ghost.Duration != 25),
        "corrupt Anubis FX blocked valid squads or let Anubis spawn");
    Require(Pool.GetPoolFromPrefabAsset(source._spawnEffectPrefab) == conflict
        && !manager.cachedSyncIdPoolPairs.ContainsKey(CerberusAnubisId), "Cerberus overwrote a corrupt shared FX pool");
    Require(Errors().Count == 1 && Errors()[0].Contains(source._spawnEffectPrefab.name), "missing FX conflict log");

    manager.cachedSyncIdPoolPairs[30141] = conflict;
    Require(PatchDivine_GhostSquads.TryEnsureCerberusAnubisPools(manager), "valid shared FX failed after repair");

    // A different prefab with the same FX name must fail closed rather than look ready.
    var (manager2, _, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
    var source2 = RegisterAnubis();
    RegisterPool(manager2, new GameObject(source2._spawnEffectPrefab.name), 30141);
    SetCounts(4, 2, 1);
    Require(!PatchDivine_GhostSquads.TryEnsureCerberusAnubisPools(manager2)
        && !PatchDivine_GhostSquads.CerberusAnubisPoolsReady(manager2),
        "different prefab sharing only an FX name was accepted as ready");
}

void CerberusPoolConflictIsolation()
{
    var (manager, sources, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
    RegisterAnubis();
    var foreign = RegisterPool(manager, new GameObject("ForeignAnubisSyncOwner"), CerberusAnubisId);
    manager.cachedSyncIdPoolPairs[NorseLeaderId] = foreign;
    SetCounts(4, 1, 0);
    var ability = CreateAbility(manager, sources);
    Activate(ability);
    Require(ability._activeGhosts.Count == 5 && ability.StartedCoroutines == 0 && ability.FogActive,
        "Anubis conflict blocked the native Greece squad");
    Require(manager.cachedSyncIdPoolPairs[CerberusAnubisId] == foreign && Errors().Count == 1 && Errors()[0].Contains(CerberusAnubisId.ToString()),
        "Anubis registration overwrote its foreign owner or gated on unrequested Norse");
    SetCounts(4, 0, 0);
    Require(!PatchDivine_GhostSquads.BeforeActivate(CreateAbility(manager, sources), out _),
        "Anubis pool conflict did not skip entirely empty activation");
}

static void CerberusPlanMatrix()
{
    foreach (var (enabled, available, greece, norse, anubis, expected, native, supplement) in new[]
    {
        (true, true, 0, 0, 0, new CerberusSummonPlan(0, 0, 0), false, false),
        (true, true, 0, 0, 4, new CerberusSummonPlan(0, 0, 4), false, true),
        (true, true, 0, 1, 0, new CerberusSummonPlan(0, 1, 0), false, true),
        (true, true, 1, 0, 0, new CerberusSummonPlan(1, 0, 0), true, false),
        (true, true, 2, 2, 4, new CerberusSummonPlan(2, 2, 4), true, true),
        (true, true, 10, 10, 20, new CerberusSummonPlan(4, 4, 16), true, true),
        (false, true, 4, 4, 16, new CerberusSummonPlan(1, 0, 0), true, false),
        (true, false, 0, 1, 4, new CerberusSummonPlan(0, 1, 0), false, true),
        (true, false, -1, -1, 4, new CerberusSummonPlan(0, 0, 0), false, false),
    })
    {
        var plan = CerberusSummonPolicy.CreatePlan(enabled, greece, norse, anubis, available);
        Require(plan == expected && plan.NeedsNativeSquad == native && plan.HasSupplement == supplement,
            $"unexpected summon plan {plan} for {greece}/{norse}/{anubis}");
    }
    for (int total = 1; total <= 16; total++)
        for (int index = 0; index < total; index++)
        {
            float offset = CerberusSummonPolicy.ComputeAnubisSpawnOffsetX(index, total, 1);
            Require(Math.Abs(offset) <= 2.400001f
                && offset == -CerberusSummonPolicy.ComputeAnubisSpawnOffsetX(index, total, -1), "invalid Anubis spread");
            if (index > 0)
                Require(offset < CerberusSummonPolicy.ComputeAnubisSpawnOffsetX(index - 1, total, 1), "overlapping Anubis positions");
        }
}

void CerberusNoNativeSquad()
{
    var (manager, sources, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
    RegisterAnubis();
    PatchDivine_GhostSquads.EnsurePools();
    SetCounts(4, 0, 1);
    var ability = CreateAbility(manager, sources);
    var other = CreateAbility(manager, sources);
    Require(SummonGhostSteedAbility_ExpandedSquads_Patch.Activate_Prefix(ability, out var state), "activation was skipped");
    Require(ability._vanguardsToSpawn == 0 && ability._archersToSpawn == 0, "native summon counts were not suppressed");
    Require(SummonGhostSteedAbility_UpdateSummonStatus_Teardown_Guard_Patch.Prefix(other), "another mount's status was suppressed");
    ability.Activate();
    Require(ability._activeGhosts.Count == 0 && ability.StatusUpdates == 0 && ability.FogActive && !ability.CooldownStarted,
        "native activation generated a ghost or entered cooldown early");

    SummonGhostSteedAbility_ExpandedSquads_Patch.Activate_Finalizer(ability, state, null);
    Require(ability._vanguardsToSpawn == 1 && ability._archersToSpawn == 4
        && SummonGhostSteedAbility_UpdateSummonStatus_Teardown_Guard_Patch.Prefix(ability),
        "finalizer did not restore counts and status updates");
    Require(ability._activeGhosts.Count == 1 && ability.FogActive && !ability.CooldownStarted, "first spawn was not synchronous");
    RunSupplement(ability);
    Require(ability._activeGhosts.Count == 9, "wrong number of Anubis and Norse ghosts");
    for (int i = 0; i < 4; i++)
    {
        var ghost = ability._activeGhosts[i];
        Require(ghost.gameObject.name == PatchDivine_GhostSquads.CerberusAnubisPrefabName
            && ghost.Duration == 25 && ghost.FormationPos == i && ghost.CountdownStarted
            && ReferenceEquals(ghost.GhostHolder, ability) && ghost.Summoner == ability._rider,
            $"Anubis initialization failed at index {i}");
    }
    var norseLeader = ability._activeGhosts[4];
    Require(ability._activeGhosts.Skip(4).All(ghost => ghost.Duration == 30 && ghost.FormationLeader == norseLeader),
        "Norse formation or lifetime changed");
}

void CerberusCancelsPreviousGeneration()
{
    var (manager, sources, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
    RegisterAnubis();
    PatchDivine_GhostSquads.EnsurePools();
    SetCounts(4, 0, 0);
    var ability = CreateAbility(manager, sources);
    Activate(ability);
    Require(ability._activeGhosts.Count == 1, "first generation did not start");
    ability._activeGhosts.Clear();
    Activate(ability);
    RunSupplement(ability);
    Require(ability._activeGhosts.Count == 4, "earlier generation spawned again or cleared the replacement");

    ability._activeGhosts.Clear();
    Activate(ability);
    SummonGhostSteedAbility_DespawnUnits_Cooldown_Patch.Prefix(ability);
    ability._activeGhosts.Clear();
    RunSupplement(ability);
    Require(ability._activeGhosts.Count == 0 && ability.StatusUpdates == 0, "cancelled generation changed summon state");
}

void CerberusFailedActivationAndSpawn()
{
    var (manager, sources, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
    RegisterAnubis();
    PatchDivine_GhostSquads.EnsurePools();
    SetCounts(4, 0, 0);
    var ability = CreateAbility(manager, sources);
    Require(PatchDivine_GhostSquads.BeforeActivate(ability, out var state), "failed to prepare activation");
    PatchDivine_GhostSquads.FinishActivate(ability, state, new InvalidOperationException("Injected native failure"));
    Require(ability._vanguardsToSpawn == 1 && ability._archersToSpawn == 4 && ability.StartedCoroutines == 0
        && SummonGhostSteedAbility_UpdateSummonStatus_Teardown_Guard_Patch.Prefix(ability),
        "exception leaked suppression or started a supplement");

    Pool.FailSpawn = true;
    try { Activate(ability); }
    finally { Pool.FailSpawn = false; }
    Require(ability._activeGhosts.Count == 0 && ability.StatusUpdates == 1 && !ability.FogActive && ability.CooldownStarted,
        "empty failed summon did not finish its fog and cooldown");
}

void CerberusNativeAndMaxCounts()
{
    var (manager, sources, _) = SetUp(BiomeHolder.GreeceBiomeIndex, ensurePools: false);
    RegisterAnubis();
    PatchDivine_GhostSquads.EnsurePools();
    foreach (var (enabled, anubis, greece, norse, expected) in new[]
    {
        (true, 0, 1, 0, 5),
        (true, 4, 2, 2, 24),
        (true, 16, 4, 4, 56),
        (false, 16, 0, 4, 5),
    })
    {
        ModConfig.Enabled.Value = enabled;
        SetCounts(anubis, greece, norse);
        var ability = CreateAbility(manager, sources);
        ability._vanguardsToSpawn = 0;
        ability._archersToSpawn = 0;
        Activate(ability);
        Require(ability._activeGhosts.Take(5).Count(ghost => ghost is WarriorGhostLeaderGreece) == 1
            && ability._activeGhosts.Take(5).Count(ghost => ghost is WarriorGhostGreece) == 4,
            "native 1+4 formation was not restored");
        RunSupplement(ability);
        Require(ability._activeGhosts.Count == expected && ability._cooldown == (enabled ? 22.5f : 30f),
            $"wrong count or cooldown for {anubis}/{greece}/{norse}");
    }
}

void CerberusWithoutDlcAndAllZero()
{
    var (manager, sources, _) = SetUp(BiomeHolder.GreeceBiomeIndex);
    foreach (int anubis in new[] { 0, 4 })
    {
        SetCounts(anubis, 0, 0);
        var ability = CreateAbility(manager, sources);
        Require(!PatchDivine_GhostSquads.BeforeActivate(ability, out _), "effective all-zero activation was allowed");
        Activate(ability);
        Require(!ability.FogActive && !ability.CooldownStarted && ability.StartedCoroutines == 0
            && ability._activeGhosts.Count == 0, "all zero leaked summon side effects");
    }
    foreach (int greece in new[] { 0, 2 })
    {
        SetCounts(4, greece, 1);
        var ability = CreateAbility(manager, sources);
        Activate(ability);
        Require(ability._activeGhosts.Count == (greece == 0 ? 1 : 6), "Norse-only fallback did not start immediately");
        RunSupplement(ability);
        Require(ability._activeGhosts.Count == (greece + 1) * 5, "missing DLC blocked valid squads");
    }
    Require(!manager.cachedSyncIdPoolPairs.ContainsKey(CerberusAnubisId) && Errors().Count == 0, "missing DLC logged a pool error");
}

static void SetCounts(int anubis, int greece, int norse)
{
    ModConfig.FlailOfAnubisWarriorCount.Value = anubis;
    ModConfig.FlailOfAnubisGreeceSquadCount.Value = greece;
    ModConfig.FlailOfAnubisNorseSquadCount.Value = norse;
}

static WarriorGhostLeader RegisterAnubis(string path = "direct")
{
    const string name = "Anubis_Warrior_egypt";
    var spawnFx = new GameObject("AnubisSpawnEffect");
    var despawnFx = new GameObject("AnubisDespawnEffect");
    Resources.Register("Effects/" + spawnFx.name, spawnFx);
    Resources.Register("Effects/" + despawnFx.name, despawnFx);
    var source = new GameObject(name).Attach(new WarriorGhostLeader
    {
        _spawnEffectPrefab = spawnFx,
        _deSpawnEffectPrefab = despawnFx,
    });
    if (path is "swap" or "biome-path")
    {
        var biome = new BiomeData { swapData = new PrefabSwapData() };
        if (path == "swap")
        {
            biome.swapData.prefabSwapPool.Add(new PrefabSwap { swap = source.gameObject });
            BiomeHolder.Inst.biomeData[6] = biome;
        }
        else
        {
            biome.swapData.prefabSwapPool.Add(new PrefabSwap { original = source.gameObject });
            BiomeHolder.Inst.biomePathStrings[6] = "Biomes/Egypt";
            Resources.Register("Biomes/Egypt", biome);
        }
        Resources.Register("Fixture/SwapOnly/" + name, source.gameObject);
    }
    else
    {
        Resources.Register("Prefabs/Characters/" + (path == "scan" ? "Nested/Egypt" : "Egypt") + "/" + name, source.gameObject);
    }
    return source;
}

static Pool RegisterPool(PoolManager manager, GameObject prefab, short syncId)
{
    var pool = manager.CreatePoolFor(prefab);
    pool.sync = true;
    pool.syncID = syncId;
    manager.cachedPools.Add(pool);
    manager.cachedNamePoolPairs[prefab.name] = pool;
    manager.cachedSyncIdPoolPairs[syncId] = pool;
    return pool;
}

static SummonGhostSteedAbility CreateAbility(PoolManager manager, GameObject[] sources)
{
    if (Pool.GetPoolFromPrefabAsset(sources[2]) == null) RegisterPool(manager, sources[2], 100);
    if (Pool.GetPoolFromPrefabAsset(sources[3]) == null) RegisterPool(manager, sources[3], 101);
    return new GameObject("Cerberus").Attach(new SummonGhostSteedAbility
    {
        _rider = new GameObject("Rider").Attach(new Component()),
        _vanguardPrefab = sources[2].GetComponent<WarriorGhostLeader>(),
        _archerPrefab = sources[3].GetComponent<WarriorGhost>(),
        _vanguardsToSpawn = 1,
        _archersToSpawn = 4,
    });
}

static void Activate(SummonGhostSteedAbility ability)
{
    bool runOriginal = SummonGhostSteedAbility_ExpandedSquads_Patch.Activate_Prefix(ability, out var state);
    if (runOriginal) ability.Activate();
    SummonGhostSteedAbility_ExpandedSquads_Patch.Activate_Finalizer(ability, state, null);
}

static void RunSupplement(SummonGhostSteedAbility ability)
{
    for (int frame = 0; frame < 60; frame++) ability.AdvanceCoroutines();
}

(PoolManager Manager, GameObject[] Sources, GameObject[] Projectiles) SetUp(int biome, bool ensurePools = true)
{
    // Reset the scene and process-level prefab cache between cases.
    if (Managers.Inst.pools != null)
    {
        var pool = Managers.Inst.pools.cachedSyncIdPoolPairs.GetValueOrDefault(CerberusAnubisId);
        if (pool != null && pool.prefab.name == PatchDivine_GhostSquads.CerberusAnubisPrefabName)
            Object.Destroy(pool.prefab);
        Object.Destroy(Managers.Inst.pools.gameObject);
    }
    var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
    typeof(PatchDivine_GhostSquads).GetField("_cerberusAnubisSource", flags)?.SetValue(null, null);
    typeof(PatchDivine_GhostSquads).GetField("_cerberusAnubisPrefab", flags)?.SetValue(null, null);
    typeof(PatchDivine_GhostSquads).GetField("_searchedAnubisResources", flags)?.SetValue(null, false);
    typeof(PatchDivine_GhostSquads).GetField("_searchedAnubisEgyptBiome", flags)?.SetValue(null, false);
    typeof(PatchDivine_GhostSquads).GetField("_loggedMissingAnubis", flags)?.SetValue(null, false);
    typeof(PatchDivine_GhostSquads).GetField("_loggedAnubisFailure", flags)?.SetValue(null, false);
    typeof(PatchDivine_GhostSquads).GetField("_loggedFailure", flags)?.SetValue(null, false);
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
    ModConfig.Enabled.Value = true;
    NetworkBigBoss.HasWorldAuth = true;
    SetCounts(0, 2, 2);
    BiomeHolder.Inst = new BiomeHolder { BiomeIndex = biome };
    var manager = new GameObject("PoolManager").Attach(new PoolManager());
    Managers.Inst.pools = manager;
    manager.InitPools();
    if (ensurePools) PatchDivine_GhostSquads.EnsurePools();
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
