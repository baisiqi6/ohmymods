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
    private const string CabinName = "Hermit House Fire_greece";
    private const string SpawnName = "KEM_GreeceFireHermitCabin";

    private sealed class Scene
    {
        internal CampaignSaveData Save;
        internal Transform Layer;
        internal Kingdom Kingdom;
        internal int Land, SceneHandle;
        internal Cabin Cabin;
        internal GameObject GameObject;
        internal IntPtr Pointer, ObjectPointer;
        internal int InstanceId, ObjectId;
        internal bool PostLossApplied;

        internal bool Matches(Cabin cabin)
        {
            if (cabin == null || cabin.Pointer != Pointer || cabin.GetInstanceID() != InstanceId) return false;
            var go = cabin.gameObject;
            return go != null && go.Pointer == ObjectPointer && go.GetInstanceID() == ObjectId
                && (int)go.scene.handle == SceneHandle;
        }

        internal bool MatchesWorld(CampaignSaveData save, Transform layer, Kingdom kingdom, int land, int sceneHandle)
            => Save.Pointer == save.Pointer && Layer != null && Layer.Pointer == layer.Pointer
                && Kingdom != null && Kingdom.Pointer == kingdom.Pointer && Land == land && SceneHandle == sceneHandle;
    }

    private static Scene _scene;
    private static GameObject _prefab;

    private static bool ModEnabled => ModConfig.Enabled != null && ModConfig.Enabled.Value;

    private static void WireMapIcons()
    {
        MapMountIcons.CanShowLand11FireHermitIcon = IsMapIconAllowed;
        NorseBerserkerHermitRuntime.WireMapIcons();
    }

#if ANDROID
    internal static void ClearForDeinitialize()
    {
        MapMountIcons.CanShowLand11FireHermitIcon = null;
        _prefab = null;
        RetireCabin();
    }
#endif

    private static bool IsMapIconAllowed()
    {
        var holder = BiomeHolder.Inst;
        var loaded = GlobalSaveData._loaded;
        return holder != null && loaded != null && GreeceFireHermitCabinPolicy.IsEligibleMapIcon(
            ModEnabled, holder.BiomeIndex, BiomeHolder.GreeceBiomeIndex,
            NetworkBigBoss.IsOnline, NetworkBigBoss.HasWorldAuth, loaded.currentChallenge);
    }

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

    private static GameObject GetPrefab()
    {
        if (_prefab != null) return _prefab;
        _prefab = Resources.Load<GameObject>(Buildings + "/greece/" + CabinName);
        if (_prefab != null) return _prefab;
        foreach (var cabin in Resources.LoadAll<Cabin>(Buildings))
        {
            if (cabin != null && cabin.gameObject.name == CabinName) return _prefab = cabin.gameObject;
        }
        return null;
    }

    private static void OnApplyToScene(CampaignSaveData save)
    {
        if (!TryGetEligibleWorld(save, out var layer, out var kingdom, out int land, out int sceneHandle))
        {
            RetireCabin();
            return;
        }
        if (_scene != null && _scene.Matches(_scene.Cabin) && _scene.MatchesWorld(save, layer, kingdom, land, sceneHandle))
            return;

        RetireCabin();
        var prefab = GetPrefab();
        if (prefab == null || !NorseBerserkerHermitRuntime.TrySelectForestCabinX(layer, kingdom, land, sceneHandle, out float x))
            return;

        var tempParent = new GameObject(SpawnName);
        GameObject go = null;
        try
        {
            tempParent.SetActive(false);
            var position = new Vector3(x, 0f, 1.4f);
            go = Object.Instantiate(prefab, layer.TransformPoint(position), Quaternion.identity, tempParent.transform);
            if (go == null) return;
            go.SetActive(false);
            go.name = SpawnName;
            var cabin = go.GetComponent<Cabin>();
            if (cabin == null) throw new InvalidOperationException("Missing Cabin on " + CabinName);
            foreach (var persistent in go.GetComponentsInChildren<Persistent>(true))
            {
                if (persistent == null) continue;
                persistent.persistObject = false;
                persistent.persistInactive = false;
                persistent._persistInstance = false;
            }

            var scene = new Scene
            {
                Save = save, Layer = layer, Kingdom = kingdom, Land = land, SceneHandle = sceneHandle,
                Cabin = cabin, GameObject = go, Pointer = cabin.Pointer, ObjectPointer = go.Pointer,
                InstanceId = cabin.GetInstanceID(), ObjectId = go.GetInstanceID()
            };
            var status = save.GetHermitStatus(Hermit.HermitType.Fire);
            ApplyPostLossCostIfNeeded(scene, (int)status.position, HasLiveFireHermitInScene(scene));
            go.transform.SetParent(layer, true);
            go.transform.localPosition = position;
            _scene = scene;
            go.SetActive(true);
        }
        catch
        {
            if (_scene != null) RetireCabin();
            else if (go != null) Object.Destroy(go);
            throw;
        }
        finally
        {
            Object.Destroy(tempParent);
        }
    }

    private static void RetireCabin()
    {
        var scene = _scene;
        if (scene == null) return;
        try
        {
            // Keep identity available to the OnDisable patch while retiring the cabin.
            if (scene.GameObject != null) scene.GameObject.SetActive(false);
        }
        finally
        {
            _scene = null;
            if (scene.GameObject != null) Object.Destroy(scene.GameObject);
        }
    }

    private static void ApplyPostLossCostIfNeeded(Scene scene, int position, bool hasLiveFireHermit)
    {
        if (scene.PostLossApplied
            || (!hasLiveFireHermit && !GreeceFireHermitCabinPolicy.ShouldUsePostLossCoinCost(position))) return;
        scene.Cabin.SetCostToPostLoss();
        scene.PostLossApplied = true;
    }

    private static bool CanPayFireCabin(Cabin cabin)
    {
        var scene = _scene;
        if (scene == null || !scene.Matches(cabin)
            || !TryGetEligibleWorld(scene.Save, out var layer, out var kingdom, out int land, out int sceneHandle)
            || !scene.MatchesWorld(scene.Save, layer, kingdom, land, sceneHandle)) return false;

        var status = scene.Save.GetHermitStatus(Hermit.HermitType.Fire);
        int position = (int)status.position;
        if (!GreeceFireHermitCabinPolicy.CanPayCabin(position, false))
        {
            ApplyPostLossCostIfNeeded(scene, position, false);
            return false;
        }
        bool hasLive = HasLiveFireHermitInScene(scene);
        ApplyPostLossCostIfNeeded(scene, position, hasLive);
        return !hasLive;
    }

    private static bool HasLiveFireHermitInScene(Scene scene)
    {
        if (HasFirePassenger(scene.Kingdom.playerOne) || HasFirePassenger(scene.Kingdom.playerTwo)) return true;
        var hermits = scene.Kingdom.hermits;
        if (hermits == null) return false;
        for (int i = 0; i < hermits.Count; i++)
        {
            var hermit = hermits[i];
            if (hermit == null) continue;
            var go = hermit.gameObject;
            if (go != null && go.activeInHierarchy && (int)go.scene.handle == scene.SceneHandle
                && hermit.Type == Hermit.HermitType.Fire)
                return true;
        }
        return false;
    }

    private static bool HasFirePassenger(Player player)
    {
        if (player == null) return false;
        var passenger = player.passenger;
        return passenger != null && passenger.Type == Hermit.HermitType.Fire;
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
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[Greece Fire Hermit Cabin] " + error.Message);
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
            if (_scene == null || !_scene.Matches(__instance)) return;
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
            if (_scene == null || !_scene.Matches(__instance)) return true;
            __result = CanPayFireCabin(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(Cabin), nameof(Cabin.Pay))]
    private static class CabinPayPatch
    {
        private static bool Prefix(Cabin __instance)
            => _scene == null || !_scene.Matches(__instance) || CanPayFireCabin(__instance);

        private static void Postfix(Cabin __instance, bool __runOriginal)
        {
            var scene = _scene;
            if (!__runOriginal || scene == null || !scene.Matches(__instance)) return;
            __instance.SetCostToPostLoss();
            scene.PostLossApplied = true;
            if (scene.Kingdom != null && scene.Kingdom.playerOne != null) __instance.Deselect(scene.Kingdom.playerOne);
            if (scene.Kingdom != null && scene.Kingdom.playerTwo != null) __instance.Deselect(scene.Kingdom.playerTwo);
        }
    }
}
