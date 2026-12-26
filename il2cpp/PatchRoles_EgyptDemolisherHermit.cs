#if KTC_GAME_248 || KTC_GAME_250
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;
using Policy = KingdomEnhancedMod.EgyptDemolisherHermitPolicy;

namespace KingdomEnhancedMod;

internal static class PatchRoles_EgyptDemolisherHermit
{
    private const Hermit.HermitType Demolisher = Hermit.HermitType.Demolisher;
    private const string HermitName = "HermitDemolisher";
    private const string CabinName = "Hermit House Demolisher_egypt";
    private static Hermit _hermitPrefab;
    private static GameObject _cabinPrefab, _effectPrefab;
    private static Pool _effectPool;
    private static Cabin _cabin;
    private static IntPtr _cabinCampaign, _placementGlobal;
    private static int _cabinLand = -1;
    private static Dictionary<IntPtr, Policy.Placement> _placements;

    private static bool Enabled => ModConfig.Enabled?.Value == true;

    private static bool CanUseCabin(GlobalSaveData global)
        => global != null && Policy.CanUseCabin(Enabled, NetworkBigBoss.IsOnline,
            NetworkBigBoss.HasWorldAuth, global.currentChallenge);

    internal static bool CanShowGreeceMapIcon()
        => CanUseCabin(GlobalSaveData.loaded) && CampaignSaveData.current?.BiomeIndex == Policy.GreeceBiome;

    internal static bool HasForestDemolisherCabinOnLand(int land)
    {
        var save = CampaignSaveData.current;
        return _cabin != null && _cabin.isActiveAndEnabled && save != null && save.Pointer == _cabinCampaign
            && land == _cabinLand && land == save.CurrentLand
            && PerIslandGemSupplyPolicy.IsDemolisherForestLand(save.BiomeIndex, land);
    }

    private static GameObject LoadPrefab(string folder, string path, string name)
    {
        var prefab = Resources.Load<GameObject>(folder + "/" + path);
        if (prefab != null) return prefab;
        foreach (var candidate in Resources.LoadAll<GameObject>(folder))
            if (candidate != null && candidate.name == name) return candidate;
        return null;
    }

    private static bool IsCrossWorldAssetsNeeded()
    {
        var biome = BiomeHolder.Inst;
        return Enabled && biome != null && biome.BiomeIndex != Policy.EgyptBiome;
    }

    private static Hermit EnsureHolderAssets(Holder holder)
    {
        if (holder == null || !IsCrossWorldAssetsNeeded()) return null;
        if (holder.demolishEffectPrefab == null)
        {
            if (_effectPrefab == null)
            {
                _effectPrefab = Resources.Load<GameObject>("Prefabs/Effects/DemolishEffect")
                    ?? Resources.Load<GameObject>("Prefabs/DemolishEffect")
                    ?? Resources.Load<GameObject>("Prefabs/Particles/DemolishEffect");
                if (_effectPrefab == null)
                {
                    foreach (var folder in new[] { "Prefabs/Effects", "Prefabs/Particles" })
                    {
                        foreach (var prefab in Resources.LoadAll<GameObject>(folder))
                        {
                            if (prefab != null && (prefab.name == "DemolishEffect" || prefab.GetComponent<DemolishEffect>() != null))
                            {
                                _effectPrefab = prefab;
                                break;
                            }
                        }
                        if (_effectPrefab != null) break;
                    }
                }
            }
            if (_effectPrefab != null) holder.demolishEffectPrefab = _effectPrefab;
        }

        var hermits = holder.hermits;
        if (hermits == null || hermits.Length <= Policy.HermitTypeId) return null;
        if (hermits[Policy.HermitTypeId] != null) return hermits[Policy.HermitTypeId];
        if (_hermitPrefab == null)
        {
            var prefab = LoadPrefab("Prefabs/Characters", "Egypt/" + HermitName, HermitName);
            if (prefab != null) _hermitPrefab = prefab.GetComponent<Hermit>();
        }
        if (_hermitPrefab != null && _hermitPrefab.Type == Demolisher) hermits[Policy.HermitTypeId] = _hermitPrefab;
        return hermits[Policy.HermitTypeId];
    }

    // SpawnGO resolves biome swaps before its lookup. The effect RPC already runs on both peers.
    private static void EnsureEffectPool(PoolManager pools, GameObject prefab)
    {
        if (prefab == null) return;
        var effective = BiomeData.GetAssetSwap(prefab);
        if (effective == null || Pool.GetPoolFromPrefabAsset(effective) != null) return;
        if (_effectPool != null && _effectPool.prefab == effective)
        {
            _effectPool.gameObject.SetActive(false);
            Object.Destroy(_effectPool.gameObject);
        }
        _effectPool = pools.CreatePoolFor(effective);
        pools.cachedPools.Add(_effectPool);
        pools.cachedNamePoolPairs[effective.name] = _effectPool;
    }

    // Bind saved slots to native campaign objects before the campaign list can compact or a slot is reused.
    internal static bool BindPlacements(GlobalSaveData global)
    {
        if (global == null || global.campaigns == null || global.prefs?.contents == null) return false;
        if (_placementGlobal == global.Pointer) return _placements != null;
        _placementGlobal = global.Pointer;
        _placements = null;
        global.prefs.contents.TryGetValue(Policy.PrefsKey, out string raw);
        if (!Policy.TryReadPlacements(raw, out var rows)) return false;
        _placements = new();
        foreach (var row in rows.Values)
        {
            if (row.Slot >= global.campaigns.Count) continue;
            var save = global.campaigns[row.Slot];
            if (save != null && save.BiomeIndex == row.BiomeIndex) _placements[save.Pointer] = row;
        }
        return true;
    }

    private static void SavePlacements(PrefsSaveData prefs)
    {
        var global = GlobalSaveData.loaded;
        if (global?.prefs == null || prefs.Pointer != global.prefs.Pointer || !BindPlacements(global)) return;
        var rows = new List<Policy.Placement>();
        for (int slot = 0; slot < global.campaigns.Count; slot++)
        {
            var save = global.campaigns[slot];
            if (save != null && _placements.TryGetValue(save.Pointer, out var row) && row.BiomeIndex == save.BiomeIndex)
                rows.Add(row with { Slot = slot });
        }
        if (rows.Count == 0) prefs.contents.Remove(Policy.PrefsKey);
        else prefs.SetString(Policy.PrefsKey, Policy.WritePlacements(rows));
    }

    private static void ApplyToScene(CampaignSaveData save)
    {
        var global = GlobalSaveData.loaded;
        var managers = Managers.Inst;
        var layer = managers?.world?.gameLayer;
        var kingdom = managers?.kingdom;
        int land = save.CurrentLand, biome = save.BiomeIndex;
        if (!CanUseCabin(global) || !ReferenceMatches(save, CampaignSaveData.current)
            || layer == null || kingdom == null
            || (biome != Policy.GreeceBiome && !PerIslandGemSupplyPolicy.IsDemolisherForestLand(biome, land)))
        {
            RetireCabin();
            return;
        }
        if (_cabin != null && _cabinCampaign == save.Pointer && _cabinLand == land && _cabin.transform.parent == layer) return;
        RetireCabin();

        bool forest = biome != Policy.GreeceBiome;
        Policy.Placement placement = null;
        if (forest)
        {
            if (!ReferenceMatches(save, global.GetCampaign(global.currentCampaign, 0)) || !BindPlacements(global)) return;
            if (_placements.TryGetValue(save.Pointer, out var stored) && stored.BiomeIndex == biome) placement = stored;
        }
        if (!Policy.ShouldPlaceCabin(biome, land, ExtensionIslandMapPlan.TertiaryPhysical, placement)) return;

        if (_cabinPrefab == null)
            _cabinPrefab = LoadPrefab("Prefabs/Buildings and Interactive", "egypt/" + CabinName, CabinName);
        if (_cabinPrefab == null) return;

        float x;
        if (placement?.HasCabinX == true) x = placement.CabinX;
        else
        {
            var obstacles = new List<PlacementObstacle>();
            foreach (var cabin in layer.GetComponentsInChildren<Cabin>())
            {
                if (cabin == null || NorseBerserkerHermitRegistry.Find(cabin) == null) continue;
                float berserkerX = layer.InverseTransformPoint(cabin.transform.position).x;
                obstacles.Add(new PlacementObstacle(berserkerX - 10f, berserkerX + 10f));
            }
            if (!NorseBerserkerHermitRuntime.TrySelectForestCabinX(layer, kingdom, land, (int)layer.gameObject.scene.handle,
                out x, obstacles, seedOffset: Policy.HermitTypeId)) return;
        }

        if (!SpawnCabin(save, layer, kingdom, x) || !forest || placement?.HasCabinX == true) return;
        int slot = global.currentCampaign;
        string guid = placement?.Guid ?? PerIslandGemSupply.ReadShieldCatalog(global.prefs)
            ?.Campaigns.Find(row => row.Slot == slot)?.Guid ?? Guid.NewGuid().ToString("D");
        _placements[save.Pointer] = new Policy.Placement(slot, guid, biome, land, true, x);
    }

    private static bool ReferenceMatches(CampaignSaveData a, CampaignSaveData b)
        => a != null && b != null && a.Pointer == b.Pointer;

    private static bool SpawnCabin(CampaignSaveData save, Transform layer, Kingdom kingdom, float x)
    {
        var staging = new GameObject("KEM_EgyptDemolisherCabin");
        try
        {
            staging.SetActive(false);
            var position = new Vector3(x, 0f, 1.4f);
            var go = Object.Instantiate(_cabinPrefab, layer.TransformPoint(position), Quaternion.identity, staging.transform);
            if (go == null) return false;
            go.SetActive(false);
            go.name = staging.name;
            var cabin = go.GetComponent<Cabin>();
            if (cabin == null || cabin.hermitPrefab == null
                || cabin.hermitPrefab.Type != Demolisher || cabin.hermitType != Demolisher) return false;
            foreach (var persistent in go.GetComponentsInChildren<Persistent>(true))
            {
                if (persistent == null) continue;
                persistent.persistObject = false;
                persistent.persistInactive = false;
                persistent._persistInstance = false;
                persistent.enabled = false;
            }
            if (save.GetHermitStatus(Demolisher).position == Hermit.HermitPosition.CoinLocked && !HasLiveHermit(kingdom))
                cabin.SetCostToPostLoss();
            _cabin = cabin;
            _cabinCampaign = save.Pointer;
            _cabinLand = save.CurrentLand;
            go.transform.SetParent(layer, true);
            go.transform.localPosition = position;
            go.SetActive(true);
            return true;
        }
        finally
        {
            Object.Destroy(staging);
        }
    }

    private static bool HasLiveHermit(Kingdom kingdom)
    {
        if (kingdom == null) return false;
        foreach (var hermit in kingdom.hermits)
            if (hermit != null && hermit.Type == Demolisher && hermit.isActiveAndEnabled) return true;
        return false;
    }

    private static void RetireCabin()
    {
        if (_cabin != null)
        {
            _cabin.gameObject.SetActive(false);
            Object.Destroy(_cabin.gameObject);
        }
        _cabin = null;
    }

    internal static void OnPrepareUnload() => ClearForDeinitialize();

    internal static void ClearForDeinitialize()
    {
        _hermitPrefab = null;
        _cabinPrefab = null;
        _effectPrefab = null;
        RetireCabin();
        _effectPool = null;
        _placements = null;
        _placementGlobal = IntPtr.Zero;
    }

#if !MONO
    private static Il2CppSystem.Reflection.MethodInfo _passengerChangeMethod;
#endif

    private static bool SubscribePassengerChange(Player player, Payable payable)
    {
#if MONO
        player.OnPassangerChange += payable.OnPassangerChange;
        return true;
#else
        // Bind the native method so Payable.OnDisable removes the same target and method.
        _passengerChangeMethod ??= Il2CppInterop.Runtime.Il2CppType.Of<Payable>()
            .GetMethod("OnPassangerChange", Il2CppSystem.Reflection.BindingFlags.Instance
                | Il2CppSystem.Reflection.BindingFlags.NonPublic);
        if (_passengerChangeMethod == null) return false;
        var callback = Il2CppSystem.Delegate.CreateDelegate(
            Il2CppInterop.Runtime.Il2CppType.Of<Il2CppSystem.Action>(), payable, _passengerChangeMethod);
        var action = callback?.TryCast<Il2CppSystem.Action>();
        if (action == null) return false;
        player.add_OnPassangerChange(action);
        return true;
#endif
    }

    [HarmonyPatch(typeof(Payable), "IsDemolishionValid",
        new[] { typeof(IDestructiblePlayerStructure), typeof(Player) }, new[] { ArgumentType.Ref, ArgumentType.Normal })]
    private static class ValidateDemolitionPatch
    {
        private static void Postfix(Payable __instance, ref IDestructiblePlayerStructure __0, Player __1, ref bool __result)
        {
            var save = CampaignSaveData.current;
            if (__result || !Enabled || save == null || save.BiomeIndex == Policy.EgyptBiome || __1 == null) return;
            var kingdom = Managers.Inst?.kingdom;
            if (kingdom == null) return;
            if (__1 == kingdom.playerOne && !__instance.playerOneSubscriped)
            {
                if (SubscribePassengerChange(__1, __instance)) __instance.playerOneSubscriped = true;
            }
            else if (__1 == kingdom.playerTwo && !__instance.playerTwoSubscriped)
            {
                if (SubscribePassengerChange(__1, __instance)) __instance.playerTwoSubscriped = true;
            }
            var passenger = __1.passenger;
            if (passenger == null || passenger.Type != Demolisher) return;
            var destructible = __instance.GetComponent<IDestructiblePlayerStructure>();
            if (destructible == null || destructible.IsImmune) return;
            __0 = destructible;
            __result = true;
        }
    }

    [HarmonyPatch(typeof(Wall), nameof(Wall.DestroyWall), new[] { typeof(short), typeof(bool) })]
    private static class ResetWallPatch
    {
        private static void Prefix(Wall __instance, bool __1, out bool __state)
        {
            __state = false;
            var save = CampaignSaveData.current;
            if (!__1 || !Enabled || save == null || save.BiomeIndex == Policy.EgyptBiome
                || __instance == null || __instance.resetWallPrefab != null) return;
            var location = Managers.Inst?.holder?.wallLocationPrefab;
            if (location == null) return;
            var prefab = BiomeData.GetAssetSwap(location);
            if (prefab == null) return;
            __instance.resetWallPrefab = prefab;
            __state = true;
        }

        private static void Finalizer(Wall __instance, bool __state)
        {
            if (__state && __instance != null) __instance.resetWallPrefab = null;
        }
    }

    [HarmonyPatch(typeof(Holder), nameof(Holder.Init))]
    private static class HolderInitPatch
    {
        private static void Postfix(Holder __instance) => EnsureHolderAssets(__instance);
    }

    [HarmonyPatch(typeof(PoolManager), "InitPools")]
    private static class PoolInitPatch
    {
#if ANDROID
        // AndroidProfessionPoolLifecycle authorizes writes after native InitPools returns.
        [HarmonyPriority(Priority.Last)]
#endif
        private static void Postfix(PoolManager __instance)
        {
#if ANDROID
            if (!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(__instance)) return;
#endif
            if (!IsCrossWorldAssetsNeeded()) return;
            var holder = Managers.Inst?.holder;
            var hermit = EnsureHolderAssets(holder);
            if (holder == null) return;
            EnsureEffectPool(__instance, holder.demolishEffectPrefab);
            if (hermit != null)
                PatchRoles_Castle.EnsureEgyptKnightSquadPool(hermit.gameObject, Policy.HermitSyncId, -1, expendable: false);
        }
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.ApplyToScene))]
    private static class ApplyToScenePatch
    {
        [HarmonyPriority(Priority.Low)]
        private static void Postfix(CampaignSaveData __instance) => ApplyToScene(__instance);
    }

    [HarmonyPatch(typeof(PrefsSaveData), nameof(PrefsSaveData.PrepareBeforeSave))]
    private static class PrefsPreparePatch
    {
        private static void Prefix(PrefsSaveData __instance) => SavePlacements(__instance);
    }

    [HarmonyPatch]
    private static class CabinLifecyclePatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Cabin), "OnEnable");
            yield return AccessTools.DeclaredMethod(typeof(Cabin), "OnDisable");
        }

        private static void Prefix(Cabin __instance, out (Kingdom Kingdom, Cabin Original) __state)
        {
            __state = default;
            if (_cabin == null || __instance != _cabin) return;
            var kingdom = Managers.Inst?.kingdom;
            if (kingdom != null) __state = (kingdom, kingdom.cabin);
        }

        private static void Finalizer((Kingdom Kingdom, Cabin Original) __state)
        {
            if (__state.Kingdom != null) __state.Kingdom.cabin = __state.Original;
        }
    }

    [HarmonyPatch(typeof(Cabin), "get_canPay")]
    private static class CabinCanPayPatch
    {
        private static void Postfix(Cabin __instance, ref bool __result)
        {
            if (!__result || _cabin == null || __instance != _cabin) return;
            var save = CampaignSaveData.current;
            if (!CanUseCabin(GlobalSaveData.loaded) || save == null || save.Pointer != _cabinCampaign)
            {
                __result = false;
                return;
            }
            if (save.GetHermitStatus(Demolisher).position != Hermit.HermitPosition.CoinLocked) return;
            __result = !HasLiveHermit(Managers.Inst?.kingdom);
            if (__result) __instance.SetCostToPostLoss();
        }
    }

    [HarmonyPatch(typeof(Cabin), nameof(Cabin.Pay))]
    private static class CabinPayPatch
    {
        private static bool Prefix(Cabin __instance)
        {
            if (_cabin == null || __instance != _cabin) return true;
            var save = CampaignSaveData.current;
            if (!CanUseCabin(GlobalSaveData.loaded) || save == null || save.Pointer != _cabinCampaign) return false;
            var pos = save.GetHermitStatus(Demolisher).position;
            return pos == Hermit.HermitPosition.GemLocked
                || (pos == Hermit.HermitPosition.CoinLocked && !HasLiveHermit(Managers.Inst?.kingdom));
        }

        private static void Postfix(Cabin __instance, bool __runOriginal)
        {
            if (!__runOriginal || _cabin == null || __instance != _cabin) return;
            __instance.SetCostToPostLoss();
            var kingdom = Managers.Inst?.kingdom;
            if (kingdom?.playerOne != null) __instance.Deselect(kingdom.playerOne);
            if (kingdom?.playerTwo != null) __instance.Deselect(kingdom.playerTwo);
        }
    }
}
#endif
