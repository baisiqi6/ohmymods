#if KTC_GAME_248 || KTC_GAME_250
using System;
using System.Collections.Generic;
#if ANDROID
using Il2CppCoatsink.Common;
#else
using Coatsink.Common;
#endif
using HarmonyLib;
using UnityEngine;
using Policy = KingdomEnhancedMod.EgyptFleetBoatPolicy;

namespace KingdomEnhancedMod;

internal static class PatchWorld_EgyptFleetBoats
{
    private const string BoatName = "Boat_Fleet_Greece";
    private const string BoltName = "BallistaFleetBolt";
    private static FleetBoat _boatPrefab;
    private static Bolt _boltPrefab;
    private static EnemyManager _enemies;
#if MONO
    private static readonly Action<Side, bool> ThreatChanged = OnThreatChanged;
#else
    private static Il2CppSystem.Action<Side, bool> _threatChanged;
#endif

    internal static bool IsEligibleEgyptCampaign(CampaignSaveData campaign)
        => campaign != null && campaign.BiomeIndex == WorldConfigProfiles.EgyptBiomeIndex
            && GlobalSaveData.loaded != null && !GlobalSaveData.loaded.InChallenge
            && BiomeHolder.Inst?.BiomeIndex == WorldConfigProfiles.EgyptBiomeIndex;

    private static bool CanReconcile(CampaignSaveData campaign)
        => NetworkBigBoss.HasWorldAuth && ModConfig.Enabled?.Value == true
            && ModConfig.EgyptFleetBoatsEnabled?.Value == true && IsEligibleEgyptCampaign(campaign);

    private static bool ShouldRegisterPools()
    {
        if (BiomeHolder.Inst?.BiomeIndex != WorldConfigProfiles.EgyptBiomeIndex) return false;
        if (ModConfig.Enabled?.Value == true && ModConfig.EgyptFleetBoatsEnabled?.Value == true
            || NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) return true;
        try
        {
            var campaign = CampaignSaveData.current;
            if (campaign != null)
            {
                var carry = campaign.carryForward;
#if MONO
                if (carry.present && carry.numFleetBoats > 0) return true;
#else
                if (carry != null && carry.present && carry.numFleetBoats > 0) return true;
#endif
            }
        }
        catch (Exception) { }
        try
        {
            var kingdom = Managers.Inst?.kingdom;
            return kingdom != null && (kingdom.NumFleetBoatsOnStandby > 0 || kingdom.FleetBoatCount > 0);
        }
        catch (Exception) { return false; }
    }

    internal static void EnsurePools()
    {
        if (!ShouldRegisterPools()) return;
        var biome = BiomeHolder.Inst;
        var pools = Managers.Inst?.pools;
        if (biome?.BiomeIndex != WorldConfigProfiles.EgyptBiomeIndex
            || pools == null || pools.cachedSyncIdPoolPairs == null || pools.cachedNamePoolPairs == null)
            return;

        var boat = biome.curBiomeAssets?.fleetBoatPrefab;
        if (boat == null)
            boat = _boatPrefab != null ? _boatPrefab : FindResource<FleetBoat>(BoatName);
        if (boat == null) return;
        if (boat != _boatPrefab)
        {
            _boatPrefab = boat;
            _boltPrefab = null;
        }
        if (_boltPrefab == null)
        {
            var ballista = boat.GetComponentInChildren<Ballista>(true);
            _boltPrefab = ballista != null ? ballista.boltPrefab : null;
            if (_boltPrefab == null) _boltPrefab = FindResource<Bolt>(BoltName);
        }

        if (_boltPrefab == null || !EnsureSyncedPool(pools, _boltPrefab.gameObject, Policy.BallistaFleetBoltSyncId))
            return;
        EnsureSyncedPool(pools, boat.gameObject, Policy.FleetBoatSyncId);
    }

    private static T FindResource<T>(string prefabName) where T : Component
    {
        var folders = new[] { "Prefabs/Buildings and Interactive/Greece", "Prefabs/Objects" };
        foreach (var folder in folders)
        {
            var direct = Resources.Load<GameObject>(folder + "/" + prefabName)?.GetComponent<T>();
            if (direct != null && direct.gameObject.name == prefabName) return direct;
        }
        foreach (var folder in folders)
        {
            var assets = Resources.LoadAll<T>(folder);
            for (int i = 0; assets != null && i < assets.Length; i++)
            {
                T asset = assets[i];
                if (asset != null && asset.gameObject.name == prefabName) return asset;
            }
        }
        return null;
    }

    private static bool EnsureSyncedPool(PoolManager pools, GameObject prefab, short syncId)
    {
        if (HasSyncedPool(pools, prefab)) return true;
        PatchRoles_Castle.EnsureEgyptKnightSquadPool(prefab, syncId, -1, expendable: false);
        return HasSyncedPool(pools, prefab);
    }

    private static bool HasSyncedPool(PoolManager pools, GameObject prefab)
    {
        if (pools == null || pools.cachedSyncIdPoolPairs == null || prefab == null) return false;
        var pool = Pool.GetPoolFromPrefabAsset(prefab);
        return pool != null && pool.prefab == prefab && pool.sync && pool.syncID > 0
            && pools.cachedSyncIdPoolPairs.TryGetValue(pool.syncID, out Pool mapped)
            && mapped != null && mapped.Pointer == pool.Pointer;
    }

    private static void Reconcile(CampaignSaveData campaign, int carry, string trigger, bool isSceneLoad,
        GameObject upgraded = null)
    {
        if (!CanReconcile(campaign)) return;
        try
        {
            var managers = Managers.Inst;
            var kingdom = managers?.kingdom;
            var world = managers?.world;
            var root = world?.gameLayer;
            if (kingdom == null || root == null) return;
            BindThreatManager(managers.enemies);
            if (isSceneLoad) EnsurePools();

            int wallEra = 0, wallLevel = 0;
            ReadWalls(kingdom, Side.Left, ref wallEra, ref wallLevel);
            ReadWalls(kingdom, Side.Right, ref wallEra, ref wallLevel);
            // PayableUpgrade passes the replacement before all kingdom references settle.
            var upgradedCastle = upgraded != null ? upgraded.GetComponent<Castle>() : null;
            var castle = upgradedCastle != null ? upgradedCastle : kingdom.castle;
            if (upgraded != null) ReadWall(upgraded.GetComponent<Wall>(), ref wallEra, ref wallLevel);
            int tier = Policy.EvaluateTierTarget(kingdom.StoneBuildingUnlocked, kingdom.IronBuildingUnlocked,
                (int)campaign.FurthestUnlockedTech, castle != null ? (int)castle.level : -1, wallEra, wallLevel);
            int before = CountActiveBoats(kingdom, root);
            var plan = Policy.ComputeReconciliation(carry, tier, before, kingdom.NumFleetBoatsOnStandby,
                managers.game?.currentLevelConfig?.riverless != false);

            if (plan.TargetStandby > 0)
                kingdom._numFleetBoatsOnStandby = plan.TargetStandby;
            else if (plan.SpawnCount > 0)
            {
                try { TrySpawn(managers.pools, kingdom, root, plan.SpawnCount); }
                catch (Exception e)
                {
                    KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[EgyptFleetBoats] spawn " + trigger + ": " + e);
                }
                // Standby is the lossless representation when no active boat could be restored.
                if (before == 0 && CountActiveBoats(kingdom, root) == 0)
                    kingdom._numFleetBoatsOnStandby = plan.Desired;
            }

            int active = CountActiveBoats(kingdom, root);
            bool sideChanged = AlignThreatSide(managers.enemies, kingdom, root);
            if (active >= 2 && (active > before || isSceneLoad || sideChanged))
                PatchWorld_FleetBoatRecovery.ScheduleBerthRefresh(campaign, kingdom, world, root);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[EgyptFleetBoats] " + trigger + ": " + e);
        }
    }

    private static void ReadWalls(Kingdom kingdom, Side side, ref int era, ref int level)
    {
        var walls = kingdom._orderedWalls?[side];
        if (walls != null)
            for (int i = 0; i < walls.Count; i++)
                ReadWall(walls[i], ref era, ref level);
        var intact = kingdom.intactWall?[side];
        if (intact != null) ReadWall(intact.GetComponent<Wall>(), ref era, ref level);
    }

    private static void ReadWall(Wall wall, ref int era, ref int level)
    {
        if (wall == null) return;
        era = Math.Max(era, (int)wall.wallEraLevel);
        level = Math.Max(level, wall.level);
    }

    private static bool TryGetSpawnContext(PoolManager pools, Kingdom kingdom, out FleetBoat prefab,
        out Vector3 position)
    {
        prefab = _boatPrefab;
        position = Vector3.zero;
        if (prefab == null || _boltPrefab == null || !HasSyncedPool(pools, prefab.gameObject)
            || !HasSyncedPool(pools, _boltPrefab.gameObject)) return false;

        var sail = kingdom.boatSailPosition;
        var wall = kingdom.intactWall?[Side.Left];
        if (wall == null) wall = kingdom.intactWall?[Side.Right];
        float x = sail != null ? sail.transform.position.x + 5f
            : wall != null ? wall.transform.position.x : kingdom.campfirePosition;
        if (!float.IsFinite(x)) return false;
        position = new Vector3(x, 0f, 0f);
        return true;
    }

    private static void TrySpawn(PoolManager pools, Kingdom kingdom, Transform root, int count)
    {
        EnsurePools();
        if (!TryGetSpawnContext(pools, kingdom, out var prefab, out var position)) return;
        for (int i = 0; i < count; i++)
        {
            var boat = Pool.Spawn(prefab, position + new Vector3(i * 0.5f, 0f, 0f),
                Quaternion.identity, root, true);
            if (PatchWorld_FleetBoatRecovery.IsSceneBoat(boat, root) && IsRegistered(boat, kingdom))
                continue;
            if (boat != null) Pool.Despawn(boat.gameObject, true);
            break;
        }
    }

    private static bool IsRegistered(FleetBoat boat, Kingdom kingdom)
    {
        var boats = kingdom.FleetBoats;
        if (boats == null) return false;
        for (int i = 0; i < boats.Count; i++)
            if (boats[i] != null && boats[i].Pointer == boat.Pointer) return true;
        return false;
    }

    private static int CountActiveBoats(Kingdom kingdom, Transform root)
    {
        var boats = kingdom?.FleetBoats;
        if (boats == null || root == null || boats.Count == 0) return 0;
        var seen = new HashSet<IntPtr>();
        for (int i = 0; i < boats.Count; i++)
        {
            var boat = boats[i];
            if (PatchWorld_FleetBoatRecovery.IsSceneBoat(boat, root)) seen.Add(boat.Pointer);
        }
        return seen.Count;
    }

    private static bool AlignThreatSide(EnemyManager enemies, Kingdom kingdom, Transform root)
    {
        var boats = kingdom.FleetBoats;
        if (enemies == null || boats == null || boats.Count == 0) return false;
        bool leftSafe = enemies.IsSideCompletelySafe(Side.Left);
        bool rightSafe = enemies.IsSideCompletelySafe(Side.Right);
        if (leftSafe == rightSafe)
        {
            int leftCount = 0, rightCount = 0;
            for (int i = 0; i < boats.Count; i++)
            {
                var boat = boats[i];
                if (!PatchWorld_FleetBoatRecovery.IsSceneBoat(boat, root)) continue;
                if (boat.Side == Side.Left) leftCount++;
                else if (boat.Side == Side.Right) rightCount++;
            }
            if (!Policy.ShouldRebalanceFleetSides(leftSafe, rightSafe, leftCount, rightCount))
                return false;
        }
        bool changed = false;
        for (int i = 0; i < boats.Count; i++)
        {
            var boat = boats[i];
            if (!PatchWorld_FleetBoatRecovery.IsSceneBoat(boat, root) || boat._fsm == null || boat.HasFormation) continue;
            int state = boat._fsm.Current;
            if (state != FleetBoat.State.Idle && state != FleetBoat.State.GoToNewBase
                && state != FleetBoat.State.ReturningToBase) continue;
            var side = (Side)Policy.ResolveFleetBoatSide(boat._boatNumber, leftSafe, rightSafe);
            if (boat.Side == side) continue;
            boat.Side = side; // The native idle transition observes the changed side and returns to base.
            changed = true;
        }
        return changed;
    }

    // Native threat safety is refreshed asynchronously after a scene is loaded.
    private static void BindThreatManager(EnemyManager enemies)
    {
        if (_enemies == enemies)
        {
            _enemies = enemies;
            return;
        }
#if MONO
        var callback = ThreatChanged;
#else
        _threatChanged ??= (Action<Side, bool>)OnThreatChanged;
        var callback = _threatChanged;
#endif
        if (_enemies != null) _enemies.OnThreatStatusChanged -= callback;
        _enemies = enemies;
        if (_enemies != null) _enemies.OnThreatStatusChanged += callback;
    }

    private static void OnThreatChanged(Side side, bool safe)
    {
        var campaign = CampaignSaveData.current;
        if (!CanReconcile(campaign)) return;
        var managers = Managers.Inst;
        var world = managers?.world;
        var kingdom = managers?.kingdom;
        if (world == null || kingdom == null || world.gameLayer == null || managers.enemies != _enemies) return;
        if (AlignThreatSide(_enemies, kingdom, world.gameLayer) && CountActiveBoats(kingdom, world.gameLayer) >= 2)
            PatchWorld_FleetBoatRecovery.ScheduleBerthRefresh(campaign, kingdom, world, world.gameLayer);
    }

    internal static bool ShouldInjectFleetBoatSlot()
    {
        if (ModConfig.Enabled?.Value != true || ModConfig.EgyptFleetBoatsEnabled?.Value != true
            || !IsEligibleEgyptCampaign(CampaignSaveData.current)) return false;
        var managers = Managers.Inst;
        var root = managers?.world?.gameLayer;
        if (CountActiveBoats(managers?.kingdom, root) > 0) return true;
        // The native FleetBoats list is populated only on the authority.
        return !NetworkBigBoss.HasWorldAuth && root != null
            && PatchWorld_FleetBoatRecovery.IsSceneBoat(root.GetComponentInChildren<FleetBoat>(), root);
    }

    internal static void OnPrepareUnload() => ClearForDeinitialize();

    internal static void ClearForDeinitialize()
    {
        BindThreatManager(null);
#if !MONO
        _threatChanged = null;
#endif
        _boatPrefab = null;
        _boltPrefab = null;
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.ApplyToScene))]
    internal static class ApplyToScenePatch
    {
        private static void Prefix(CampaignSaveData __instance, out int __state)
        {
            __state = 0;
            if (!CanReconcile(__instance)) return;
            var carry = __instance.carryForward;
#if MONO
            if (carry.present)
#else
            if (carry != null && carry.present)
#endif
                __state = carry.numFleetBoats;
        }

        private static void Postfix(CampaignSaveData __instance, int __state)
        {
            Reconcile(__instance, __state, "apply-to-scene", isSceneLoad: true);
        }
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.ApplyFleetBoats))]
    internal static class ApplyFleetCarryPatch
    {
        private static bool Prefix(CampaignSaveData __instance) => !CanReconcile(__instance);
    }

    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.SetMinimumTechAge), typeof(TechnologyAge))]
    internal static class SetMinimumTechAgePatch
    {
        private static void Postfix()
        {
            if (Managers.Inst?.game?.state == Game.State.Playing)
                Reconcile(CampaignSaveData.current, 0, "tech-age", isSceneLoad: false);
        }
    }

    [HarmonyPatch(typeof(Castle), nameof(Castle.HandleOnPayableUpgraded), typeof(GameObject))]
    internal static class CastleUpgradedPatch
    {
        private static void Postfix(GameObject __0)
        {
            if (Managers.Inst?.game?.state == Game.State.Playing)
                Reconcile(CampaignSaveData.current, 0, "castle-upgrade", isSceneLoad: false, upgraded: __0);
        }
    }

    [HarmonyPatch(typeof(Wall), nameof(Wall.HandleOnPayableUpgrade), typeof(GameObject))]
    internal static class WallUpgradedPatch
    {
        private static void Postfix(GameObject __0)
        {
            if (Managers.Inst?.game?.state == Game.State.Playing)
                Reconcile(CampaignSaveData.current, 0, "wall-upgrade", isSceneLoad: false, upgraded: __0);
        }
    }

    [HarmonyPatch(typeof(PoolManager), nameof(PoolManager.InitPools))]
    internal static class PoolInitPatch
    {
        private static void Postfix() => EnsurePools();
    }
}
#endif
