using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Stocks solo/splitscreen farms after the native save loader relinks their cats.</summary>
public static class PatchWorld_FarmCats
{
    internal const int EgyptBiomeIndex = 6;
    internal const string NorseCatName = "Cat_norselands", EgyptCatName = "Cat_egypt";
    private const string MarkerPrefix = "KEM_FarmCat";
    private const float DelaySeconds = 5f;
    private const int CatsPerFarmhouse = 4, CatsPerBreed = CatsPerFarmhouse / 2;
    private const float CatScaleY = 1.25f;
    private const string CatDirectory = "Prefabs/Characters/Norselands";
    private const string EgyptCatResourcePath = CatDirectory + "/" + EgyptCatName;

    private static IntPtr _stockedWorld, _stockedLayer;
    private static bool _loggedOnlineSkip, _loggedNoPrefab;
    private static Cat _norseCatPrefab;
#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
    private static Cat _egyptCatPrefab;
#endif
    private static Func<GameObject, Pool> _registerSyncedPool;

    internal static bool IsSupportedBiome(int biomeIndex, int greeceBiomeIndex)
    {
        if (biomeIndex < 0) return false;
        if (biomeIndex == greeceBiomeIndex) return true;
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
        return false;
#else
        return biomeIndex == EgyptBiomeIndex;
#endif
    }

    public static void Schedule(World world)
    {
        try
        {
            if (world == null || world.gameObject == null) return;
#if ANDROID && IL2CPP
            // Probe explicitly installs only its legacy Cat callbacks. Register the new
            // native hooks here, without enabling assembly-wide Android patch discovery.
            InstallAndroidHooks();
            EnsureCatPools(PatchRoles_Castle.RegisterFarmCatPool);
#endif
            world.StartCoroutine(FarmCatsRoutine(world).WrapToIl2Cpp());
        }
        catch (Exception e) { KingdomEnhancedPlugin.Instance?.LogSource.LogError("[FarmCats] schedule failed: " + e); }
    }

#if ANDROID && IL2CPP
    private static bool _androidHooksInstalled;
    private static void InstallAndroidHooks()
    {
        if (_androidHooksInstalled) return;
        var harmony = new HarmonyLib.Harmony("OhMyMods.Android.FarmCatGoals");
        try
        {
            harmony.CreateClassProcessor(typeof(Mover_PositionGoal_FarmCat_Patch)).Patch();
            harmony.CreateClassProcessor(typeof(Mover_ObjectGoal_FarmCat_Patch)).Patch();
            harmony.CreateClassProcessor(typeof(Cat_ShouldFlee_FarmCat_Patch)).Patch();
            harmony.CreateClassProcessor(typeof(Cat_SavedState_FarmCats_Patch)).Patch();
            harmony.CreateClassProcessor(typeof(Cat_ApplyData_FarmMovement_Patch)).Patch();
            harmony.CreateClassProcessor(typeof(Pool_FastDespawn_FarmCats_Patch)).Patch();
            harmony.CreateClassProcessor(typeof(PoolManager_InitPools_FarmCats_Patch)).Patch();
            _androidHooksInstalled = true;
        }
        catch
        {
            harmony.UnpatchSelf();
            throw;
        }
    }
#endif

    private static IEnumerator FarmCatsRoutine(World world)
    {
        yield return new WaitForSeconds(DelaySeconds);
        try { StockFarmCats(world); }
        catch (Exception e) { KingdomEnhancedPlugin.Instance?.LogSource.LogError("[FarmCats] " + e); }
    }

    internal static void EnsureCatPools(Func<GameObject, Pool> registerSyncedPool = null)
    {
        if (registerSyncedPool != null) _registerSyncedPool = registerSyncedPool;
        var biome = BiomeHolder.Inst;
        if (biome == null || !IsSupportedBiome(biome.BiomeIndex, BiomeHolder.GreeceBiomeIndex)) return;
        EnsureExactPool(ResolveNorseCatPrefab());
        EnsureExactPool(ResolveEgyptCatPrefab());
    }

    private static Pool EnsureExactPool(Cat prefab)
    {
        if (prefab == null) return null;
        var asset = prefab.gameObject;
        var pm = Managers.Inst?.pools;
        if (pm == null) return null;
        var pool = Pool.GetPoolFromPrefabAsset(asset);
        if (pool == null || pool.prefab != asset) pool = pm.GetPoolByPrefabName(asset.name);
        if (_registerSyncedPool != null) pool = _registerSyncedPool(asset) ?? pool;
#if !ANDROID || !IL2CPP
        if (_registerSyncedPool == null && pool == null) pool = pm.CreatePoolFor(asset);
#endif
        // The Android callback is the only writer permitted to create pools.
        return pool != null && pool.prefab == asset ? pool : null;
    }

    private readonly record struct Breed(Cat Prefab, Pool Pool, string Name, string Path)
    {
        internal bool Available => Prefab != null;
    }

    private static Breed ResolveBreed(Cat prefab, string name)
    {
        if (prefab == null) return default;
        // Use the exact prefab's serialized path, not the current biome's swap.
        var persistent = prefab.GetComponent<Persistent>();
        string path = persistent != null ? persistent.path : null;
        if (string.IsNullOrEmpty(path))
        {
            string candidate = CatDirectory + "/" + name;
            if (Resources.Load<GameObject>(candidate) == prefab.gameObject) path = candidate;
        }
        return new(prefab, EnsureExactPool(prefab), name, path);
    }

    private static void StockFarmCats(World world)
    {
        if (world == null || ModConfig.Enabled?.Value != true) return;
        Transform layer = world.gameLayer;
        if (layer == null || (_stockedWorld == world.Pointer && _stockedLayer == layer.Pointer)) return;
        var biomeHolder = BiomeHolder.Inst;
        if (biomeHolder == null) return;
        int biomeIndex = biomeHolder.BiomeIndex;
        if (!IsSupportedBiome(biomeIndex, BiomeHolder.GreeceBiomeIndex)) return;
        bool greek = biomeIndex == BiomeHolder.GreeceBiomeIndex;
        if (NetworkBigBoss.IsOnline)
        {
            if (!_loggedOnlineSkip)
            {
                _loggedOnlineSkip = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[FarmCats] online session detected; skipping solo/splitscreen stocking");
            }
            return;
        }
        if (!NetworkBigBoss.HasWorldAuth || Managers.Inst?.kingdom == null) return;
#if IL2CPP
        if (Managers.Inst?.world != world || IslandSaveData.isSavingGame || IslandSaveData.CurrentlySavingIsland != null) return;
#endif

        var farmhouses = UnityEngine.Object.FindObjectsOfType<Farmhouse>();
        if (farmhouses == null || farmhouses.Length == 0) return;
        var norse = ResolveBreed(ResolveNorseCatPrefab(), NorseCatName);
        var egypt = ResolveBreed(ResolveEgyptCatPrefab(), EgyptCatName);
        if (!norse.Available)
        {
            if (!_loggedNoPrefab)
            {
                _loggedNoPrefab = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[FarmCats] Holder.catPrefab unavailable; skipping this load");
            }
            return;
        }

        _stockedWorld = world.Pointer;
        _stockedLayer = layer.Pointer;
        // Index the loaded population once. This counts native and mod cats alike,
        // using the same active/owned semantics as native Cat.OnEnable/OnDisable.
        var cats = UnityEngine.Object.FindObjectsOfType<Cat>();
        var farms = new Dictionary<IntPtr, List<Cat>>();
        if (cats != null)
            for (int i = 0; i < cats.Length; i++)
            {
                var cat = cats[i];
                if (cat == null || !cat.domesticated || cat.farmHouse == null
                    || cat.gameObject == null || !cat.gameObject.activeInHierarchy) continue;
                var key = cat.farmHouse.Pointer;
                if (!farms.TryGetValue(key, out var list)) farms.Add(key, list = new());
                list.Add(cat);
            }

        int spawned = 0, retired = 0;
        bool deferred = false;
        for (int i = 0; i < farmhouses.Length; i++)
        {
            var farm = farmhouses[i];
            if (farm == null || farm.transform == null) continue;
            farms.TryGetValue(farm.Pointer, out var existing);
            StockFarm(farm, existing, layer, greek, norse, egypt, ref spawned, ref retired, ref deferred);
        }

        // A later normal load callback may retry a deferred/failed birth. No polling.
        if (deferred) { _stockedWorld = IntPtr.Zero; _stockedLayer = IntPtr.Zero; }
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
            "[FarmCats] spawned " + spawned + ", retired " + retired
            + " cats at " + farmhouses.Length + " farmhouses (biome=" + biomeIndex + ")");
    }

    private static void StockFarm(Farmhouse farm, List<Cat> existing, Transform layer, bool greek,
        Breed norse, Breed egypt, ref int spawned, ref int retired, ref bool deferred)
    {
        int total = existing?.Count ?? 0, egyptCount = 0, norseCount = 0;
        for (int i = 0; i < total; i++)
        {
            var cat = existing[i];
            if (greek) EnsureCatScale(cat);
            string breed = BreedOf(cat.gameObject);
            if (breed == EgyptCatName) egyptCount++;
            else if (breed == NorseCatName) norseCount++;
        }

        // Preserve the existing 6→4 cleanup, including over-cap native/protected
        // populations. Never add to a farm whose native retirement is uncertain.
        for (int i = (existing?.Count ?? 0) - 1; i >= 0 && total > CatsPerFarmhouse; i--)
        {
            var cat = existing[i];
            string retiredBreed = BreedOf(cat.gameObject);
            if (TryRetireFarmCat(cat, farm, out bool uncertain))
            {
                total--; retired++;
                if (retiredBreed == EgyptCatName) egyptCount--;
                else if (retiredBreed == NorseCatName) norseCount--;
                existing.RemoveAt(i);
            }
            if (uncertain) return;
        }

        while (total < CatsPerFarmhouse)
        {
            // Unknown legacy identities occupy a slot, but are not evidence of
            // a migration candidate. For empty farms this alternates Norse/Egypt.
            var breed = egypt.Available && egyptCount < CatsPerBreed && (norseCount > egyptCount || norseCount >= CatsPerBreed)
                ? egypt : norse;
            if (!TryBirthPosition(breed, farm, layer, out var birth)) { deferred = true; return; }
            var cat = CreateUnboundCat(breed, birth, layer);
            if (cat == null || !FinishBirth(cat, farm, greek)) { deferred = true; return; }
            (existing ??= new()).Add(cat);
            if (breed.Name == EgyptCatName) egyptCount++; else norseCount++;
            total++; spawned++;
        }

        // Balance only known excess on load, including a prior partial migration.
        if (total != CatsPerFarmhouse || !egypt.Available) return;
        bool egyptMajority = egyptCount > CatsPerBreed;
        int majorityCount = egyptMajority ? egyptCount : norseCount;
        int minorityCount = egyptMajority ? norseCount : egyptCount;
        int quota = Math.Min(majorityCount - CatsPerBreed, CatsPerBreed - minorityCount);
        if (quota <= 0) return;
        var from = egyptMajority ? egypt : norse;
        var to = egyptMajority ? norse : egypt;
        // No retirement unless both identities have a usable save path and
        // an exact pool, so fallback instantiation is never part of migration.
        if (from.Pool == null || to.Pool == null || string.IsNullOrEmpty(from.Path) || string.IsNullOrEmpty(to.Path)) return;
        for (int i = existing.Count - 1; i >= 0 && quota > 0; i--)
        {
            var cat = existing[i];
            if (!CanRetireFarmCat(cat, farm) || BreedOf(cat.gameObject) != from.Name) continue;
            if (!TryBirthPosition(to, farm, layer, out var birth)) { deferred = true; return; }
            // Stage unbound and bind only after retirement, keeping the farm at four or fewer.
            var replacement = CreateUnboundCat(to, birth, layer);
            if (replacement == null) { deferred = true; return; }
            if (!TryRetireFarmCat(cat, farm, out bool uncertain))
            {
                RemoveSpawn(replacement.gameObject);
                if (uncertain) return;
                continue;
            }
            retired++;
            if (!FinishBirth(replacement, farm, greek)) { deferred = true; return; }
            existing[i] = replacement;
            quota--; spawned++;
        }
    }

    private static bool HasMarker(GameObject root)
        => root != null && root.name?.StartsWith(MarkerPrefix + "_", StringComparison.Ordinal) == true;

    internal static string BreedOf(GameObject root)
    {
        if (root == null) return null;
        string name = root.name;
        if (name?.Contains(EgyptCatName, StringComparison.OrdinalIgnoreCase) == true) return EgyptCatName;
        if (name?.Contains(NorseCatName, StringComparison.OrdinalIgnoreCase) == true) return NorseCatName;
        // Legacy KEM_FarmCat_<x> saves do not contain a breed in ObjectData.name.
        var persistent = root.GetComponent<Persistent>();
        string path = persistent != null ? persistent.path : null;
        if (path?.Contains(EgyptCatName, StringComparison.OrdinalIgnoreCase) == true) return EgyptCatName;
        if (path?.Contains(NorseCatName, StringComparison.OrdinalIgnoreCase) == true) return NorseCatName;
        return null;
    }

    private static bool CanRetireFarmCat(Cat cat, Farmhouse farm)
    {
        if (cat == null || !cat.domesticated || cat.farmHouse != farm || !HasMarker(cat.gameObject)
            || !cat.gameObject.activeInHierarchy || cat.followingPlayer != null
            || cat.playingWithCoin || cat.playCoin != null) return false;
        var droppable = cat.GetComponent<Droppable>();
        var fsm = cat.fsm;
        if (droppable == null || droppable.pickedUp || fsm == null || fsm._executeQueuedState
            || fsm.Current != (int)Cat.State.FarmCating) return false;
        var embarkee = cat.GetComponent<Embarkee>();
        return embarkee == null || (!embarkee.IsEmbarked && embarkee.EmbarkableTarget == null);
    }

    private static bool TryRetireFarmCat(Cat cat, Farmhouse farmhouse, out bool uncertain)
    {
        uncertain = false;
        try
        {
            if (!CanRetireFarmCat(cat, farmhouse)) return false;
            var go = cat.gameObject;
#if IL2CPP
            bool pooled = Pool.origin != null && Pool.origin.TryGetValue(go, out var owner) && owner != null;
#else
            bool pooled = false;
#endif
            Pool.DespawnOrDestroy(go);
            // Destroy is deferred for non-pooled objects. A pooled object that
            // remains active, however, must not be disabled behind its pool's back.
            if (!pooled && go != null && go.activeInHierarchy) go.SetActive(false);
            uncertain = go != null && go.activeInHierarchy;
            return !uncertain;
        }
        catch (Exception e)
        {
            try { KingdomEnhancedPlugin.Instance?.LogSource.LogError("[FarmCats] retire failed: " + e); } catch { }
            // A native callback can throw AFTER deactivation. If unreadable,
            // do not act on another cat in this farmhouse on this load.
            try { if (cat == null || cat.gameObject == null || !cat.gameObject.activeInHierarchy) return true; }
            catch { }
            uncertain = true;
            return false;
        }
    }

    private static bool TryBirthPosition(Breed breed, Farmhouse farm, Transform layer, out Vector3 position)
    {
        position = farm.transform.position;
        float candidate = position.x + UnityEngine.Random.Range(-4f, 4f);
        position.y += .5f;
        if (!FarmCatMovement.TryBirth(farm, breed.Prefab, layer, candidate, out float safeX)) return false;
        position.x = safeX;
        return true;
    }

    private static Cat CreateUnboundCat(Breed breed, Vector3 position, Transform layer)
    {
        GameObject go = null;
        try
        {
            // SpawnGO applies the current biome's swap even to explicit asset arguments.
            // FastSpawn on the exact pool preserves identity and native sync activation.
            go = breed.Pool != null
                ? breed.Pool.FastSpawn(position, Quaternion.identity, layer)
                : UnityEngine.Object.Instantiate(breed.Prefab.gameObject, position, Quaternion.identity, layer);
            var cat = go != null ? go.GetComponent<Cat>() : null;
            if (cat == null) { RemoveSpawn(go); return null; }
            // Never let a recycled instance's previous ownership affect stocking.
            cat.farmHouse = null;
            cat.domesticated = true;
            go.name = MarkerPrefix + "_" + breed.Name + "_" + position.x.ToString("F1", CultureInfo.InvariantCulture);
            var persistent = go.GetComponent<Persistent>();
            if (persistent != null && !string.IsNullOrEmpty(breed.Path) && persistent.path != breed.Path)
                persistent.path = breed.Path;
            cat.SetColor(Color.white);
            return cat;
        }
        catch (Exception e)
        {
            RemoveSpawn(go);
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[FarmCats] spawn setup failed: " + e);
            return null;
        }
    }

    private static bool FinishBirth(Cat cat, Farmhouse farm, bool greek)
    {
        try
        {
            cat.farmHouse = farm;
#if IL2CPP
            FarmCatMovement.Bound(cat);
#endif
            if (greek) EnsureCatScale(cat);
#if IL2CPP && !ANDROID
            // OnEnable runs before this spawn writes the final marker and path.
            RoleScaleRuntime.Track(cat);
#endif
            return true;
        }
        catch (Exception e)
        {
            RemoveSpawn(cat.gameObject);
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[FarmCats] bind failed: " + e);
            return false;
        }
    }

    private static void RemoveSpawn(GameObject go)
    {
        if (go == null) return;
        try
        {
            Pool.DespawnOrDestroy(go);
            if (go != null && go.activeInHierarchy) go.SetActive(false);
        }
        catch (Exception) { }
    }

    private static void EnsureCatScale(Cat cat)
    {
        try
        {
            GreekScaleScope.ApplyY(cat.transform, CatScaleY); // Never touch X (facing/speed) or Z.
            var mover = cat.GetComponent<Mover>();
#if ANDROID
            if (mover != null) GreekScaleScope.Register(mover, CatScaleY);
#else
            if (mover != null) ScaleRegistryHolder.Register(mover, CatScaleY);
#endif
        }
        catch (Exception e) { KingdomEnhancedPlugin.Instance?.LogSource.LogError("[FarmCats/scale] " + e); }
    }

    private static Cat ResolveNorseCatPrefab()
    {
        if (_norseCatPrefab != null) return _norseCatPrefab;
        var holder = Managers.Inst?.holder;
        var cat = holder != null ? holder.catPrefab : null;
        if (cat != null && BreedOf(cat.gameObject) != EgyptCatName) return _norseCatPrefab = cat;
        return _norseCatPrefab = LoadCat(NorseCatName, CatDirectory + "/" + NorseCatName);
    }

    private static Cat ResolveEgyptCatPrefab()
    {
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
        return null;
#else
        return _egyptCatPrefab != null ? _egyptCatPrefab : _egyptCatPrefab = LoadCat(EgyptCatName, EgyptCatResourcePath);
#endif
    }

    private static Cat LoadCat(string name, string path)
    {
        var asset = Resources.Load<GameObject>(path);
        if (asset != null && asset.name == name) return asset.GetComponent<Cat>();
        var prefabs = Resources.LoadAll<GameObject>(CatDirectory);
        for (int i = 0; prefabs != null && i < prefabs.Length; i++)
        {
            var prefab = prefabs[i];
            if (prefab != null && prefab.name == name) return prefab.GetComponent<Cat>();
        }
        return null; // Optional asset in older editions; this is not a warning.
    }

    internal static void ResetPooledCat(Pool pool, GameObject clone)
    {
        var prefab = pool?.prefab;
        if (prefab == null || clone == null || clone.activeInHierarchy) return;
        bool isFarmCat = prefab == _norseCatPrefab?.gameObject;
#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
        isFarmCat |= prefab == _egyptCatPrefab?.gameObject;
#endif
        if (!isFarmCat || !HasMarker(clone)) return;
        // The next caller might be the native rescue/buyback path. Neither the
        // marked name nor the old farmhouse may be inherited across pool lives.
        clone.name = prefab.name;
        var cat = clone.GetComponent<Cat>();
        if (cat == null) return;
        cat.farmHouse = null;
        cat.domesticated = false;
#if IL2CPP
        FarmCatMovement.Disabled(cat);
#endif
    }

    internal static void ProtectReturnedCat(Cat cat)
    {
        var root = cat.gameObject;
        if (HasMarker(root)) root.name = BreedOf(root) ?? NorseCatName;
#if IL2CPP
        FarmCatMovement.Bound(cat);
#endif
    }
}

[HarmonyPatch(typeof(World), nameof(World.OnLevelLoaded))]
public static class World_FarmCats_Stock_Host_Patch
{
    [HarmonyPostfix]
    private static void Postfix(World __instance)
    {
        if (ModConfig.Enabled.Value && __instance != null) PatchWorld_FarmCats.Schedule(__instance);
    }
}

#if IL2CPP
[HarmonyPatch(typeof(PoolManager), nameof(PoolManager.InitPools))]
internal static class PoolManager_InitPools_FarmCats_Patch
{
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void Postfix(PoolManager __instance, bool __runOriginal)
    {
        if (!__runOriginal) return;
        try
        {
            if (Managers.Inst?.pools == __instance)
                PatchWorld_FarmCats.EnsureCatPools(PatchRoles_Castle.RegisterFarmCatPool);
        }
        catch (Exception e) { KingdomEnhancedPlugin.Instance?.LogSource.LogError("[FarmCats/pools] " + e); }
    }
}

[HarmonyPatch(typeof(Pool), nameof(Pool.FastDespawn))]
internal static class Pool_FastDespawn_FarmCats_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Pool __instance, GameObject __0)
        => PatchWorld_FarmCats.ResetPooledCat(__instance, __0);
}

// Native portal rescue and buyback use this entry; island restore uses
// Persistent.IBehaviour.ApplyData instead and retains its saved mod marker.
[HarmonyPatch(typeof(Cat), nameof(Cat.SetFromSavedState))]
internal static class Cat_SavedState_FarmCats_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Cat __instance) => PatchWorld_FarmCats.ProtectReturnedCat(__instance);
}
#endif
