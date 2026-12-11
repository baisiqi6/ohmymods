#if KTC_GAME_250 || (ANDROID && KTC_GAME_248)
using System;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

public static class PatchRoles_Javelin
{
    internal const short JavelinThrowerSyncId = 127;
    internal const short ToolJavelinSyncId = 128;
    internal const short JavelinProjectileSyncId = 129;
    internal const int DefaultBoatJavelinCapacity = 3;
    internal const string JavelinCharacterTag = "JavelinThrower";
    internal const string JavelinCharacterResourcePath = "Prefabs/Characters/Egypt/JavelinThrower";
    internal const string ToolJavelinResourcePath = "Prefabs/Objects/ToolJavelin";
    internal const string ToolJavelinTag = "Javelin";

    public static void EnsureJavelinShop(Castle castle, ShopPlanner initializedShopPlanner)
    {
        try
        {
            if (!ModConfig.Enabled.Value) return;
            var biomeHolder = BiomeHolder.Inst;
            if (biomeHolder == null) return;
            int biome = biomeHolder.BiomeIndex;
            if (!WorldShopPlan.Get(biome, BiomeHolder.GreeceBiomeIndex).Javelin) return;
            if (castle == null || castle.level < Castle.Level.Castle3 || !NetworkBigBoss.HasWorldAuth) return;

            var managers = Managers.Inst;
            var sp = managers != null ? managers.shopPlanner : null;
            if (sp == null || initializedShopPlanner != sp) return;

            const PayableShop.ShopType type = PayableShop.ShopType.JavelinShop;
            if (sp.shopTypePrefabPairs == null || !sp.shopTypePrefabPairs.ContainsKey(type))
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Javelin] Missing native JavelinShop prefab mapping");
                return;
            }
            if (sp.raisingShops == null || sp._placedShops == null || sp._queuedShopPlacements == null)
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Javelin] ShopPlanner queue state is unavailable");
                return;
            }
            if (JavelinSlotHasForeignShop(sp))
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[Javelin] JavelinShop slot is occupied by a foreign shop or unreadable");
                return;
            }
            if (!sp.IsPlacedOrQueued(type))
            {
                // IL2CPP interop unboxes Nullable<Side> via Il2CppObjectBaseToPtrNotNull;
                // passing C# null throws NullReferenceException at runtime.
                sp.QueueNewShopForPlacement(type, new Il2CppSystem.Nullable<Side>());
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[Javelin] Queued JavelinShop for biome " + biome);
            }

            EnsureRuntimePools(managers != null ? managers.holder : null);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Javelin] Shop registration failed: " + e);
        }
    }

    private static bool JavelinSlotHasForeignShop(ShopPlanner sp)
    {
        try
        {
            GameObject placed = sp._placedShops[(int)PayableShop.ShopType.JavelinShop];
            if (placed == null) return false;
            PayableShop ps = placed.GetComponent<PayableShop>();
            return ps == null || ps.itemPrefab == null || !ps.itemPrefab.CompareTag(ToolJavelinTag);
        }
        catch (Exception)
        {
            return true;
        }
    }

    public static void EnsureRuntimePools(Holder holder)
    {
        try
        {
            if (!ModConfig.Enabled.Value) return;
            var biomeHolder = BiomeHolder.Inst;
            if (biomeHolder == null || !WorldShopPlan.Get(biomeHolder.BiomeIndex, BiomeHolder.GreeceBiomeIndex).Javelin) return;

            var managers = Managers.Inst;
            var poolManager = managers != null ? managers.pools : null;
            if (poolManager == null) return;

            var characters = holder != null ? holder.tagCharacterPairs : null;
            GameObject javelinThrowerPrefab = characters != null
                && characters.TryGetValue(JavelinCharacterTag, out var character)
                && character != null ? character.gameObject : null;
            if (javelinThrowerPrefab == null)
                javelinThrowerPrefab = Resources.Load<GameObject>(JavelinCharacterResourcePath);
            if (javelinThrowerPrefab == null)
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Javelin] Missing JavelinThrower prefab");
                return;
            }

            var thrower = javelinThrowerPrefab.GetComponent<JavelinThrower>();
            var attack = thrower != null ? thrower._arrowAttack : null;
            var arrowPrefab = attack != null ? attack._arrowPrefab : null;
            var projectilePrefab = arrowPrefab != null ? arrowPrefab.gameObject : null;
            DroppableTool toolPrefab = arrowPrefab != null ? arrowPrefab._droppableTool : null;
            if (toolPrefab == null)
            {
                GameObject toolResource = Resources.Load<GameObject>(ToolJavelinResourcePath);
                toolPrefab = toolResource != null ? toolResource.GetComponent<DroppableTool>() : null;
            }
            var toolGo = toolPrefab != null ? toolPrefab.gameObject : null;

            // Use the same dependency order and sync IDs on hosts and clients.
            if (projectilePrefab != null)
                EnsureSyncedPool(poolManager, projectilePrefab, JavelinProjectileSyncId, "Javelin");
            else
                KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Javelin] Missing Javelin projectile prefab");
            if (toolGo != null)
                EnsureSyncedPool(poolManager, toolGo, ToolJavelinSyncId, "ToolJavelin");
            else
                KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Javelin] Missing ToolJavelin prefab");
            EnsureSyncedPool(poolManager, javelinThrowerPrefab, JavelinThrowerSyncId, JavelinCharacterTag);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Javelin] Runtime pool registration failed: " + e);
        }
    }

    private static void EnsureSyncedPool(PoolManager poolManager, GameObject prefab, short syncId, string label)
    {
#if ANDROID
        if (!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(poolManager)) return;
#endif
        var pools = poolManager.cachedPools;
        var names = poolManager.cachedNamePoolPairs;
        var syncIds = poolManager.cachedSyncIdPoolPairs;
        if (pools == null || names == null || syncIds == null) return;

        // Destroyed Unity wrappers compare equal to null and can be replaced.
        if (syncIds.TryGetValue(syncId, out var byId) && byId != null && byId.prefab != prefab)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Javelin] Refusing " + label + ": occupied syncID " + syncId);
            return;
        }
        string name = prefab.name;
        if (names.TryGetValue(name, out var byName) && byName != null && byName.prefab != prefab)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Javelin] Refusing " + label + ": occupied pool name " + name);
            return;
        }

        Pool pool = Pool.GetPoolFromPrefabAsset(prefab);
        if (pool != null && pool.sync && pool.syncID != syncId)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[Javelin] Refusing " + label + ": existing pool uses syncID " + pool.syncID + " instead of " + syncId);
            return;
        }

        bool created = pool == null;
        if (created)
        {
            DestroyOrphanPools(poolManager, prefab);
            pool = poolManager.CreatePoolFor(prefab);
            if (pool == null || pool.prefab != prefab)
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogError("[Javelin] CreatePoolFor did not return a matching pool for " + label);
                return;
            }
        }

        bool needsLog = created || !pool.sync || pool.syncID != syncId;
        pool.preload = 0;
        pool.sync = true;
        pool.syncID = syncId;
        pool.capacity = 0;
        pool.expendable = false;

        if (!pools.Contains(pool)) pools.Add(pool);
        names[name] = pool;
        syncIds[syncId] = pool;

        if (needsLog)
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[Javelin] Registered " + label + " pool (syncID=" + syncId + ")");
    }

    private static void DestroyOrphanPools(PoolManager poolManager, GameObject prefab)
    {
        foreach (var p in poolManager.GetComponentsInChildren<Pool>())
        {
            if (p != null && p.prefab == prefab && Pool.GetPoolFromPrefabAsset(prefab) == null)
            {
                var orphan = p.gameObject;
                // Native OnDisable removes lookup keys without checking ownership.
                orphan.SetActive(false);
                UnityEngine.Object.Destroy(orphan);
            }
        }
    }
}

[HarmonyPatch(typeof(Boat), nameof(Boat.OnEnable))]
public static class Boat_JavelinCapacity_Patch
{
    public sealed class State
    {
        public bool Applied;
        public int Original;
    }

    [HarmonyPrefix]
    public static void Prefix(Boat __instance, out State __state)
    {
        __state = new State();
        if (!ModConfig.Enabled.Value || __instance == null) return;
        var biomeHolder = BiomeHolder.Inst;
        if (biomeHolder == null || !WorldShopPlan.Get(biomeHolder.BiomeIndex, BiomeHolder.GreeceBiomeIndex).Javelin) return;
        if (__instance.maxJavelinThrower >= PatchRoles_Javelin.DefaultBoatJavelinCapacity) return;

        __state.Original = __instance.maxJavelinThrower;
        __state.Applied = true;
        __instance.maxJavelinThrower = PatchRoles_Javelin.DefaultBoatJavelinCapacity;
    }

    [HarmonyPostfix]
    public static void Postfix(Boat __instance, State __state) => Restore(__instance, __state);

    [HarmonyFinalizer]
    public static Exception Finalizer(Boat __instance, State __state, Exception __exception)
    {
        Restore(__instance, __state);
        return __exception;
    }

    private static void Restore(Boat boat, State state)
    {
        if (boat == null || state == null || !state.Applied) return;
        boat.maxJavelinThrower = state.Original;
        state.Applied = false;
    }
}
#endif
