using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class PatchRoles_GreeceFireHermitCabin
{
    private const string Buildings = "Prefabs/Buildings and Interactive";
    private const string SpawnName = "KEM_GreeceHermitCabin";

    private sealed class Scene
    {
        internal CampaignSaveData Save;
        internal Transform Layer;
        internal Kingdom Kingdom;
        internal int Land, SceneHandle;
        internal readonly List<ManagedCabin> Cabins = new(GreeceHermitQuotaPolicy.MaxLand11FallbackCabins);

        internal bool MatchesWorld(CampaignSaveData save, Transform layer, Kingdom kingdom, int land, int sceneHandle)
            => Save.Pointer == save.Pointer && Layer != null && Layer.Pointer == layer.Pointer
                && Kingdom != null && Kingdom.Pointer == kingdom.Pointer && Land == land && SceneHandle == sceneHandle;

        internal bool MatchesCabins(IReadOnlyList<GreeceVanillaHermitSpec> specs)
        {
            if (Cabins.Count != specs.Count) return false;
            for (int i = 0; i < specs.Count; i++)
            {
                var managed = Cabins[i];
                if ((int)managed.HermitType != specs[i].HermitTypeId || !managed.Matches(managed.Cabin, SceneHandle))
                    return false;
            }
            return true;
        }
    }

    private sealed class ManagedCabin
    {
        internal Hermit.HermitType HermitType;
        internal Cabin Cabin;
        internal GameObject GameObject;
        internal IntPtr Pointer, ObjectPointer;
        internal int InstanceId, ObjectId;
        internal bool PostLossApplied;

        internal bool Matches(Cabin cabin, int sceneHandle)
        {
            if (cabin == null || cabin.Pointer != Pointer || cabin.GetInstanceID() != InstanceId) return false;
            var go = cabin.gameObject;
            return go != null && go.Pointer == ObjectPointer && go.GetInstanceID() == ObjectId
                && (int)go.scene.handle == sceneHandle;
        }
    }

    private static Scene _scene;
    private static readonly Dictionary<int, GameObject> _prefabs = new();

    private static bool ModEnabled => ModConfig.Enabled != null && ModConfig.Enabled.Value;

    private static void WireMapIcons()
    {
        MapMountIcons.CollectLand11HermitTypeIds = CollectLand11HermitTypeIds;
        NorseBerserkerHermitRuntime.WireMapIcons();
    }

#if ANDROID
    internal static void ClearForDeinitialize()
    {
        MapMountIcons.CollectLand11HermitTypeIds = null;
        _prefabs.Clear();
        RetireCabins();
    }
#endif

    private static void CollectLand11HermitTypeIds(List<int> target)
    {
        var save = CampaignSaveData.current;
        var holder = BiomeHolder.Inst;
        var loaded = GlobalSaveData._loaded;
        if (save != null && save.biomeIndex == BiomeHolder.GreeceBiomeIndex && holder != null
            && loaded != null && GreeceFireHermitCabinPolicy.IsEligibleMapIcon(
            ModEnabled, holder.BiomeIndex, BiomeHolder.GreeceBiomeIndex,
            NetworkBigBoss.IsOnline, NetworkBigBoss.HasWorldAuth, loaded.currentChallenge))
        {
            foreach (var spec in ComputeFallback(save)) target.Add(spec.HermitTypeId);
        }
    }

    private static IReadOnlyList<GreeceVanillaHermitSpec> ComputeFallback(CampaignSaveData save)
        => GreeceHermitQuotaPolicy.ComputeLand11FallbackHermits(
            PatchWorld_GreeceHermitQuota.CollectVisitedVanillaHermitLands(save),
            PatchWorld_GreeceHermitQuota.CollectSpawnedVanillaHermitGroups(save));

    private static bool TryGetEligibleWorld(CampaignSaveData save, out Transform layer, out Kingdom kingdom,
        out int land, out int sceneHandle)
    {
        layer = null;
        kingdom = null;
        land = sceneHandle = -1;
        var current = CampaignSaveData.current;
        var loaded = GlobalSaveData._loaded;
        if (save == null || current == null || save.Pointer != current.Pointer || loaded == null) return false;
        land = save.CurrentLand;
        if (!GreeceFireHermitCabinPolicy.IsEligibleScene(ModEnabled, save.biomeIndex, BiomeHolder.GreeceBiomeIndex,
            land, NetworkBigBoss.IsOnline, NetworkBigBoss.HasWorldAuth, loaded.currentChallenge)) return false;

        var managers = Managers.Inst;
        var world = managers != null ? managers.world : null;
        layer = world != null ? world.gameLayer : null;
        kingdom = managers != null ? managers.kingdom : null;
        if (layer == null || kingdom == null) return false;
        sceneHandle = (int)layer.gameObject.scene.handle;
        return true;
    }

    private static GameObject GetPrefab(GreeceVanillaHermitSpec spec)
    {
        if (_prefabs.TryGetValue(spec.HermitTypeId, out var prefab) && prefab != null) return prefab;
        prefab = Resources.Load<GameObject>(Buildings + "/greece/" + spec.CabinPrefabName);
        if (prefab != null) return _prefabs[spec.HermitTypeId] = prefab;
        foreach (var cabin in Resources.LoadAll<Cabin>(Buildings))
        {
            if (cabin != null && cabin.gameObject.name == spec.CabinPrefabName)
                return _prefabs[spec.HermitTypeId] = cabin.gameObject;
        }
        return null;
    }

    private static void OnApplyToScene(CampaignSaveData save)
    {
        if (!TryGetEligibleWorld(save, out var layer, out var kingdom, out int land, out int sceneHandle))
        {
            RetireCabins();
            return;
        }
        var specs = ComputeFallback(save);
        if (specs.Count == 0)
        {
            RetireCabins();
            return;
        }
        if (_scene != null && _scene.MatchesWorld(save, layer, kingdom, land, sceneHandle) && _scene.MatchesCabins(specs))
            return;

        RetireCabins();
        var scene = new Scene { Save = save, Layer = layer, Kingdom = kingdom, Land = land, SceneHandle = sceneHandle };
        _scene = scene;
        PlacementObstacle[] extraObstacles = null;
        try
        {
            for (int i = 0; i < specs.Count; i++)
            {
                var spec = specs[i];
                var prefab = GetPrefab(spec);
                if (prefab == null || !NorseBerserkerHermitRuntime.TrySelectForestCabinX(
                    layer, kingdom, land, sceneHandle, out float x, extraObstacles, seedOffset: i)) continue;

                if (SpawnCabin(scene, spec, prefab, x) && i + 1 < specs.Count)
                    extraObstacles = new[] { new PlacementObstacle(x - 8f, x + 8f) };
            }
        }
        catch
        {
            RetireCabins();
            throw;
        }
    }

    private static bool SpawnCabin(Scene scene, GreeceVanillaHermitSpec spec, GameObject prefab, float x)
    {
        var tempParent = new GameObject(SpawnName);
        try
        {
            tempParent.SetActive(false);
            var position = new Vector3(x, 0f, 1.4f);
            var go = Object.Instantiate(prefab, scene.Layer.TransformPoint(position), Quaternion.identity, tempParent.transform);
            if (go == null) return false;
            go.SetActive(false);
            go.name = SpawnName;
            var cabin = go.GetComponent<Cabin>();
            if (cabin == null) throw new InvalidOperationException("Missing Cabin on " + spec.CabinPrefabName);
            foreach (var persistent in go.GetComponentsInChildren<Persistent>(true))
            {
                if (persistent == null) continue;
                persistent.persistObject = false;
                persistent.persistInactive = false;
                persistent._persistInstance = false;
            }

            var managed = new ManagedCabin
            {
                HermitType = (Hermit.HermitType)spec.HermitTypeId,
                Cabin = cabin, GameObject = go, Pointer = cabin.Pointer, ObjectPointer = go.Pointer,
                InstanceId = cabin.GetInstanceID(), ObjectId = go.GetInstanceID()
            };
            var status = scene.Save.GetHermitStatus(managed.HermitType);
            ApplyPostLossCostIfNeeded(managed, (int)status.position, HasLiveHermitInScene(scene, managed.HermitType));
            scene.Cabins.Add(managed);
            go.transform.SetParent(scene.Layer, true);
            go.transform.localPosition = position;
            go.SetActive(true);
            return true;
        }
        finally
        {
            Object.Destroy(tempParent);
        }
    }

    private static void RetireCabins()
    {
        var scene = _scene;
        if (scene == null) return;
        try
        {
            // Keep identity available to the OnDisable patch while retiring the cabin.
            foreach (var managed in scene.Cabins)
            {
                if (managed.GameObject != null) managed.GameObject.SetActive(false);
            }
        }
        finally
        {
            _scene = null;
            foreach (var managed in scene.Cabins)
            {
                if (managed.GameObject != null) Object.Destroy(managed.GameObject);
            }
        }
    }

    private static ManagedCabin FindManagedCabin(Cabin cabin)
    {
        var scene = _scene;
        if (scene == null) return null;
        foreach (var managed in scene.Cabins)
        {
            if (managed.Matches(cabin, scene.SceneHandle)) return managed;
        }
        return null;
    }

    private static void ApplyPostLossCostIfNeeded(ManagedCabin managed, int position, bool hasLiveHermit)
    {
        if (managed.PostLossApplied
            || (!hasLiveHermit && !GreeceFireHermitCabinPolicy.ShouldUsePostLossCoinCost(position))) return;
        managed.Cabin.SetCostToPostLoss();
        managed.PostLossApplied = true;
    }

    private static bool CanPayManagedCabin(ManagedCabin managed)
    {
        var scene = _scene;
        if (!TryGetEligibleWorld(scene.Save, out var layer, out var kingdom, out int land, out int sceneHandle)
            || !scene.MatchesWorld(scene.Save, layer, kingdom, land, sceneHandle)) return false;

        var status = scene.Save.GetHermitStatus(managed.HermitType);
        int position = (int)status.position;
        if (!GreeceFireHermitCabinPolicy.CanPayCabin(position, false))
        {
            ApplyPostLossCostIfNeeded(managed, position, false);
            return false;
        }
        bool hasLive = HasLiveHermitInScene(scene, managed.HermitType);
        ApplyPostLossCostIfNeeded(managed, position, hasLive);
        return !hasLive;
    }

    private static bool HasLiveHermitInScene(Scene scene, Hermit.HermitType hermitType)
    {
        if (HasPassenger(scene.Kingdom.playerOne, hermitType) || HasPassenger(scene.Kingdom.playerTwo, hermitType)) return true;
        var hermits = scene.Kingdom.hermits;
        if (hermits == null) return false;
        for (int i = 0; i < hermits.Count; i++)
        {
            var hermit = hermits[i];
            if (hermit == null) continue;
            var go = hermit.gameObject;
            if (go != null && go.activeInHierarchy && (int)go.scene.handle == scene.SceneHandle
                && GreeceFireHermitCabinPolicy.IsMatchingNativeLiveHermit(
                    (int)hermitType, (int)hermit.Type, NorseBerserkerHermitRegistry.IsBerserkerHermit(hermit)))
                return true;
        }
        return false;
    }

    private static bool HasPassenger(Player player, Hermit.HermitType hermitType)
    {
        if (player == null) return false;
        var passenger = player.passenger;
        return passenger != null && GreeceFireHermitCabinPolicy.IsMatchingNativeLiveHermit(
            (int)hermitType, (int)passenger.Type, NorseBerserkerHermitRegistry.IsBerserkerHermit(passenger));
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.ApplyToScene))]
    private static class ApplyToScenePatch
    {
        [HarmonyPrepare]
        private static bool Prepare()
        {
            WireMapIcons();
            return true;
        }

        private static void Postfix(CampaignSaveData __instance)
        {
            WireMapIcons();
            try { OnApplyToScene(__instance); }
            catch (Exception error)
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[Greece Hermit Cabins] " + error.Message);
            }
        }
    }

    [HarmonyPatch]
    private static class CabinLifecyclePatch
    {
        private sealed class Snapshot
        {
            internal Kingdom Kingdom;
            internal Cabin NativeCabin;
        }

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Cabin), "OnEnable");
            yield return AccessTools.DeclaredMethod(typeof(Cabin), "OnDisable");
        }

        private static void Prefix(Cabin __instance, out Snapshot __state)
        {
            __state = null;
            if (FindManagedCabin(__instance) == null) return;
            var managers = Managers.Inst;
            var kingdom = managers != null ? managers.kingdom : null;
            if (kingdom != null) __state = new Snapshot { Kingdom = kingdom, NativeCabin = kingdom.cabin };
        }

        private static void Postfix(Snapshot __state)
        {
            if (__state != null && __state.Kingdom != null) __state.Kingdom.cabin = __state.NativeCabin;
        }

        private static void Finalizer(Snapshot __state, Exception __exception)
        {
            if (__exception != null) Postfix(__state);
        }
    }

    [HarmonyPatch(typeof(Cabin), "get_canPay")]
    private static class CabinCanPayPatch
    {
        private static bool Prefix(Cabin __instance, ref bool __result)
        {
            var managed = FindManagedCabin(__instance);
            if (managed == null) return true;
            __result = CanPayManagedCabin(managed);
            return false;
        }
    }

    [HarmonyPatch(typeof(Cabin), nameof(Cabin.Pay))]
    private static class CabinPayPatch
    {
        private static bool Prefix(Cabin __instance)
        {
            var managed = FindManagedCabin(__instance);
            return managed == null || CanPayManagedCabin(managed);
        }

        private static void Postfix(Cabin __instance, bool __runOriginal)
        {
            if (!__runOriginal) return;
            var managed = FindManagedCabin(__instance);
            if (managed == null) return;
            __instance.SetCostToPostLoss();
            managed.PostLossApplied = true;
            var kingdom = _scene.Kingdom;
            if (kingdom != null && kingdom.playerOne != null) __instance.Deselect(kingdom.playerOne);
            if (kingdom != null && kingdom.playerTwo != null) __instance.Deselect(kingdom.playerTwo);
        }
    }
}
