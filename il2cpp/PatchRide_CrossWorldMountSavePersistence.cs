using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using static KingdomEnhancedMod.CrossWorldMountSavePersistencePolicy;

namespace KingdomEnhancedMod;

internal static class CrossWorldMountSavePersistenceRuntime
{
    private const string LogPrefix = "[CrossWorldMountSavePersistence]";

    [ThreadStatic] private static int _activeScopeDepth;
    [ThreadStatic] private static string _requestedPrefabPath;
    private static int _loggedPoolMismatch;

    internal readonly struct SaveLoadScope
    {
        internal readonly bool Entered;
        internal readonly int PreviousDepth;
        internal readonly string PreviousPath;

        internal SaveLoadScope(int previousDepth, string previousPath)
        {
            Entered = true;
            PreviousDepth = previousDepth;
            PreviousPath = previousPath;
        }
    }

    internal static SaveLoadScope BeginSaveLoad(IslandSaveData.ObjectData data)
    {
        try
        {
            if (ModConfig.Enabled == null || !ModConfig.Enabled.Value || data == null) return default;

            var scope = new SaveLoadScope(_activeScopeDepth, _requestedPrefabPath);
            _requestedPrefabPath = data.prefabPath;
            _activeScopeDepth++;
            return scope;
        }
        catch (Exception e)
        {
            LogError("BeginSaveLoad failed: " + e.GetType().Name + " " + e.Message);
            return default;
        }
    }

    internal static void EndSaveLoad(SaveLoadScope scope)
    {
        if (!scope.Entered) return;
        _requestedPrefabPath = scope.PreviousPath;
        _activeScopeDepth = scope.PreviousDepth;
    }

    internal static void FilterPoolByPrefabName(string requestedName, ref Pool result)
    {
        if (_activeScopeDepth <= 0 || result == null) return;
        try
        {
            string requestedPath = _requestedPrefabPath;
            if (string.IsNullOrEmpty(requestedPath)) return;

            GameObject requestedPrefab = null;
            var cachedPrefabs = IslandSaveData.cachedPrefabs;
            if (cachedPrefabs != null) cachedPrefabs.TryGetValue(requestedPath, out requestedPrefab);
            if (requestedPrefab == null) requestedPrefab = Resources.Load<GameObject>(requestedPath);

            // FastSpawn or prefab initialization can look up other pools inside the same load call.
            string expectedName = requestedPrefab != null ? requestedPrefab.name : LeafName(requestedPath);
            if (!string.IsNullOrEmpty(expectedName) && !string.Equals(requestedName, expectedName,
                    StringComparison.OrdinalIgnoreCase)) return;

            GameObject poolPrefab = result.prefab;
            if (poolPrefab == null) poolPrefab = result._prefab;
            ulong requestedPointer = PrefabPointer(requestedPrefab);
            ulong poolPointer = PrefabPointer(poolPrefab);
            string poolPath = null;
            if (requestedPointer == 0 || poolPointer == 0)
            {
                Persistent poolPersistent = poolPrefab != null ? poolPrefab.GetComponent<Persistent>() : null;
                if (poolPersistent != null) poolPath = poolPersistent.path;
            }
            if (!ShouldRejectPooledSaveLoad(requestedPath, requestedPointer, poolPointer, poolPath)) return;

            // Returning no pool lets TryCreateOrFind instantiate the requested resource itself.
            result = null;
            if (Interlocked.Exchange(ref _loggedPoolMismatch, 1) == 0)
                Log($"Rejected a mismatched save-load pool for '{requestedName}' ({requestedPath}).");
        }
        catch (Exception e)
        {
            LogError("FilterPoolByPrefabName failed: " + e.GetType().Name + " " + e.Message);
        }
    }

    internal static void TryRecoverMissingSwampEggOnLoad(Level level, bool fromSave)
    {
        try
        {
            bool modEnabled = ModConfig.Enabled != null && ModConfig.Enabled.Value;
            if (!fromSave || !modEnabled || IslandSaveData.isSavingGame) return;

            Managers managers = Managers.Inst;
            Game game = managers != null ? managers.game : null;
            if (!ExtensionIslandRuntime.TryHostScope(out CampaignSaveData campaign)) return;
            int recoveryLand = MountIslandSplitPolicy.GetTargetLand(campaign.BiomeIndex, "swamp.eggsteed");
            bool isRecoveryScope = recoveryLand >= 0 && campaign.CurrentLand == recoveryLand
                && game != null && game.currentLand == recoveryLand;
            if (!isRecoveryScope) return;

            GameObject gameLayer = level != null ? level.GetLayer("GameLayer") : null;
            if (gameLayer == null)
            {
                World world = managers != null ? managers.world : null;
                Transform worldLayer = world != null ? world.gameLayer : null;
                if (worldLayer != null) gameLayer = worldLayer.gameObject;
            }
            if (gameLayer == null) return;

            Persistent temple = null;
            var postbox = NetworkPostbox.Instance;
            bool hasEggPath = false;
            foreach (Persistent persistent in gameLayer.GetComponentsInChildren<Persistent>(true))
            {
                if (persistent == null) continue;
                string normalizedPath = NormalizePrefabPath(persistent.path);
                if (temple == null && string.Equals(normalizedPath, SwampTemplePrefabPath,
                        StringComparison.OrdinalIgnoreCase))
                    temple = persistent;
                if (string.Equals(normalizedPath, SwampEggPrefabPath, StringComparison.OrdinalIgnoreCase))
                {
                    hasEggPath = true;
                    GameObject existingEgg = persistent.gameObject;
                    if (postbox != null && SpawnsSteed(existingEgg.GetComponent<SteedSpawn>(), SwampLizardSteedTypeId)
                        && postbox.GetHeaderFromObject(existingEgg, true) == null)
                        postbox.RegisterObject(existingEgg, CRPCType.SemiStatic);
                }
            }

            Transform parent = temple != null && temple.transform != null ? temple.transform.parent : null;
            if (parent == null) return;

            Kingdom kingdom = managers != null ? managers.kingdom : null;
            bool hasExistingEgg = hasEggPath || HasEggSpawn(kingdom, gameLayer);
            bool hasLiveLizard = !hasExistingEgg && HasLiveLizard(kingdom, gameLayer);
            var statuses = campaign.steedStatuses;
            int position = statuses != null && statuses.Length > SwampLizardSteedTypeId
                ? (int)campaign.GetSteedStatus((SteedType)SwampLizardSteedTypeId).position : -1;
            CrossWorldMountDefinition swamp = CrossWorldMountCatalog.BySteedType(SwampLizardSteedTypeId);
            CampaignSaveData.ReignInfo reign = campaign.currentReign;
#if MONO
            var landData = reign.landData;
#else
            var landData = reign != null ? reign.landData : null;
#endif
            bool grantedOnOtherLand = !hasExistingEgg && !hasLiveLizard && HasGrantOnOtherLand(campaign, landData, swamp, recoveryLand);
            SwampEggRecoveryDecision decision = EvaluateSwampEggRecovery(modEnabled, isRecoveryScope, fromSave,
                parent != null, hasExistingEgg, position, hasLiveLizard, grantedOnOtherLand);
            if (decision == SwampEggRecoveryDecision.None) return;

            BiomeHolder biomeHolder = BiomeHolder.Inst;
            CrossWorldMountDependencies.BeforeQuery(biomeHolder != null ? biomeHolder.curBiomeAssets : null);
            GameObject eggPrefab = Resources.Load<GameObject>(SwampEggPrefabPath);
            if (eggPrefab == null || !SpawnsSteed(eggPrefab.GetComponent<SteedSpawn>(), SwampLizardSteedTypeId)) return;

            Vector3 targetLocal = temple.transform.localPosition + new Vector3(
                SwampEggOffsetFromTempleX, SwampEggOffsetFromTempleY, SwampEggOffsetFromTempleZ);
            Vector3 worldPos = parent.TransformPoint(targetLocal);
            GameObject egg = UnityEngine.Object.Instantiate(eggPrefab, worldPos, Quaternion.identity, parent);
            if (egg == null) return;
            egg.transform.localPosition = targetLocal;
            egg.transform.localScale = Vector3.one;
            if (!egg.activeSelf) egg.SetActive(true);
            Persistent eggPersistent = egg.GetComponent<Persistent>();
            if (postbox != null)
            {
                // This recovery bypasses LevelBlock.CloneInto's native registration.
                CRPCHeader eggHeader = postbox.RegisterObject(egg, CRPCType.SemiStatic);
                if (eggHeader == null && NetworkBigBoss.IsOnline)
                {
                    egg.SetActive(false);
                    eggPersistent?.DontPersistInstance(false);
                    UnityEngine.Object.Destroy(egg);
                    throw new InvalidOperationException("Swamp Egg RPC registration failed");
                }
            }
            if (eggPersistent != null) eggPersistent.RecalcCache();

            if (decision == SwampEggRecoveryDecision.SpawnCoinLocked)
            {
                SteedSpawn spawned = egg.GetComponent<SteedSpawn>();
                if (spawned != null) spawned.SetCostToPostLoss();
            }

            string markerStatus = "landData unavailable";
            if (swamp != null && landData != null && recoveryLand < landData.Count)
                MountIslandMarkerRuntime.TryWriteMarker(campaign, campaign.reign,
                    CrossWorldMountDependencies.PointerOfList(landData), swamp, recoveryLand, out markerStatus);
            Log($"Restored Swamp Egg on land {recoveryLand} ({decision}). Lizard marker: {markerStatus}.");
        }
        catch (Exception e)
        {
            LogError("TryRecoverMissingSwampEggOnLoad failed: " + e.GetType().Name + " " + e.Message);
        }
    }

    internal static void EnsureLand14SkeletonHorseReady(Level level)
    {
        try
        {
            if (IslandSaveData.isSavingGame) return;
            bool hostScene = ModConfig.Enabled != null && ModConfig.Enabled.Value
                && ExtensionIslandRuntime.TryHostScope(out var campaign)
                && campaign.CurrentLand == MountIslandSplitPolicy.TertiaryLand;
            if (!hostScene && !(ExtensionIslandRuntime.TryClientExtensionScene(out int clientBiome, out int clientLand)
                && clientBiome == MountIslandSplitPolicy.GreeceBiomeIndex
                && clientLand == MountIslandSplitPolicy.TertiaryLand)) return;

            Managers managers = Managers.Inst;
            Game game = managers != null ? managers.game : null;
            if (game == null || game.currentLand != MountIslandSplitPolicy.TertiaryLand) return;
            GameObject gameLayer = level?.GetLayer("GameLayer");
            if (gameLayer == null) gameLayer = managers?.world?.gameLayer?.gameObject;
            if (gameLayer == null) return;

            var initialized = new HashSet<int>();
            foreach (Persistent persistent in gameLayer.GetComponentsInChildren<Persistent>(true))
            {
                if (persistent == null || persistent.gameObject == gameLayer) continue;
                if ((IsSkeletonHorseFacilityName(persistent.path) || IsSkeletonHorseFacilityName(persistent.name))
                    && initialized.Add(persistent.gameObject.GetInstanceID()))
                    InitializeSkeletonHorseFacility(persistent.gameObject);
            }

            Transform layerRoot = gameLayer.transform;
            foreach (SteedSpawn spawn in gameLayer.GetComponentsInChildren<SteedSpawn>(true))
            {
                if (!SpawnsSteed(spawn, SkeletonHorseSteedTypeId) || spawn.gameObject == gameLayer) continue;
                Transform root = spawn.transform;
                for (Transform node = root; node != null && node != layerRoot; node = node.parent)
                {
                    if (!initialized.Contains(node.gameObject.GetInstanceID()) && !IsSkeletonHorseFacilityName(node.name))
                        continue;
                    root = node;
                    break;
                }
                if (initialized.Add(root.gameObject.GetInstanceID()))
                    InitializeSkeletonHorseFacility(root.gameObject);
            }
        }
        catch (Exception e)
        {
            LogError("EnsureLand14SkeletonHorseReady failed: " + e.GetType().Name + " " + e.Message);
        }
    }

#if KTC_GAME_248 || KTC_GAME_250
    internal static bool ShouldAllowSteedSpawnTrigger(SteedSpawnTrigger trigger)
    {
        try
        {
            if (trigger == null || trigger.hasSpawned) return true;
            SteedSpawn spawn = trigger.steedSpawn;
            bool modEnabled = ModConfig.Enabled != null && ModConfig.Enabled.Value;
            if (!modEnabled || spawn == null) return true;

            bool hasWorldAuth = NetworkBigBoss.HasWorldAuth;
            bool hasClientCaughtUp = NetworkBigBoss.HasClientCaughtUp;
            InspectSteedSpawnState(spawn, hasWorldAuth, hasClientCaughtUp, out bool spawnHasSpawned, out bool requiresCoinRebuy);
            bool hasLiveMatching = !spawnHasSpawned && !requiresCoinRebuy && HasAnyLiveSteedMatching(spawn);
            if (!ShouldSuppressSteedSpawnTrigger(modEnabled, true, hasWorldAuth, hasClientCaughtUp,
                    spawnHasSpawned, hasLiveMatching, requiresCoinRebuy)) return true;

            if (spawnHasSpawned || hasLiveMatching || requiresCoinRebuy) trigger.hasSpawned = true;
            if (trigger.gameObject.activeSelf) trigger.gameObject.SetActive(false);
            if (spawnHasSpawned && spawn.steedPool != null && spawn.steedPool.Count > 0)
                spawn.steedPool.Clear();
            Log($"Suppressed SteedSpawnTrigger (spawned={spawnHasSpawned}, coinRebuy={requiresCoinRebuy}, live={hasLiveMatching}, authority={hasWorldAuth}, caughtUp={hasClientCaughtUp}).");
            return false;
        }
        catch (Exception e)
        {
            LogError("ShouldAllowSteedSpawnTrigger failed: " + e.GetType().Name + " " + e.Message);
            return true;
        }
    }

    private static void InspectSteedSpawnState(SteedSpawn spawn, bool hasWorldAuth, bool hasClientCaughtUp,
        out bool spawnHasSpawned, out bool requiresCoinRebuy)
    {
        spawnHasSpawned = false;
        requiresCoinRebuy = false;
        if (spawn.steeds == null) return;

        if (!hasWorldAuth)
        {
            spawnHasSpawned = spawn.HasSpawned;
            requiresCoinRebuy = hasClientCaughtUp && !spawnHasSpawned && spawn.price > 0
                && spawn._currency == CurrencyType.Coins;
            return;
        }

        CampaignSaveData campaign = CampaignSaveData.current;
        if (campaign == null) return;

        bool hasGemLocked = false;
        bool hasCoinLocked = false;
        foreach (Steed steed in spawn.steeds)
        {
            if (steed == null) continue;
            SteedPosition position = campaign.GetSteedStatus(steed.steedType).position;
            if (position == SteedPosition.GemLocked) hasGemLocked = true;
            if (position == SteedPosition.CoinLocked) hasCoinLocked = true;
        }
        spawnHasSpawned = !hasGemLocked && !hasCoinLocked;
        requiresCoinRebuy = hasCoinLocked && !hasGemLocked;
    }

    private static bool HasAnyLiveSteedMatching(SteedSpawn spawn)
    {
        Managers managers = Managers.Inst;
        Kingdom kingdom = managers?.kingdom;
        var registeredSteeds = kingdom?.spawnedSteeds;
        if (registeredSteeds != null)
        {
            foreach (Steed steed in registeredSteeds)
                if (IsLiveMatchingSteed(steed, spawn)) return true;
        }

        GameObject gameLayer = managers?.world?.gameLayer?.gameObject;
        if (gameLayer != null)
        {
            foreach (Steed steed in gameLayer.GetComponentsInChildren<Steed>(false))
                if (IsLiveMatchingSteed(steed, spawn)) return true;
        }

        return IsLiveMatchingSteed(kingdom?.playerOne?._steed, spawn)
            || IsLiveMatchingSteed(kingdom?.playerTwo?._steed, spawn);
    }

    private static bool IsLiveMatchingSteed(Steed steed, SteedSpawn spawn)
        => steed != null && steed.gameObject != null && steed.gameObject.activeInHierarchy
            && SpawnsSteed(spawn, (int)steed.steedType);

    internal static void CleanupDuplicateSkeletonHorsesOnLoad(Level level, bool fromSave)
    {
        try
        {
            if (!fromSave || ModConfig.Enabled == null || !ModConfig.Enabled.Value
                || !NetworkBigBoss.HasWorldAuth || IslandSaveData.isSavingGame) return;

            CampaignSaveData campaign = CampaignSaveData.current;
            bool riddenInCampaign = campaign != null
                && ((int)campaign.GetPlayerSteedType(0) == SkeletonHorseSteedTypeId
                    || (int)campaign.GetPlayerSteedType(1) == SkeletonHorseSteedTypeId);

            Managers managers = Managers.Inst;
            Kingdom kingdom = managers?.kingdom;
            GameObject gameLayer = level?.GetLayer("GameLayer") ?? managers?.world?.gameLayer?.gameObject;
            Steed p1Steed = kingdom?.playerOne?._steed;
            Steed p2Steed = kingdom?.playerTwo?._steed;
            var found = new List<Steed>();
            var seen = new HashSet<int>();

            void Add(Steed steed)
            {
                if (steed == null || (int)steed.steedType != SkeletonHorseSteedTypeId) return;
                GameObject go = steed.gameObject;
                if (go != null && go.activeInHierarchy && seen.Add(go.GetInstanceID()))
                    found.Add(steed);
            }

            if (gameLayer != null)
            {
                foreach (Steed steed in gameLayer.GetComponentsInChildren<Steed>(false)) Add(steed);
            }
            var registeredSteeds = kingdom?.spawnedSteeds;
            if (registeredSteeds != null)
            {
                foreach (Steed steed in registeredSteeds) Add(steed);
            }
            Add(p1Steed);
            Add(p2Steed);
            if (found.Count == 0 || (!riddenInCampaign && found.Count <= 1)) return;

            var candidates = new List<SteedDedupCandidate>(found.Count);
            foreach (Steed steed in found)
            {
                SteedMode mode = steed.CurrentMode;
                bool isRidden = mode == SteedMode.Player || SameSteed(steed, p1Steed) || SameSteed(steed, p2Steed);
                candidates.Add(new SteedDedupCandidate(isRidden, mode == SteedMode.Stabled));
            }
            int keepIndex = SelectSteedToKeep(candidates, riddenInCampaign);
            if (keepIndex < 0 && !riddenInCampaign) return;

            Steed keeper = keepIndex >= 0 ? found[keepIndex] : null;
            var postbox = NetworkPostbox.Instance;
            int removed = 0;
            for (int i = 0; i < found.Count; i++)
            {
                if (i == keepIndex || candidates[i].IsRidden) continue;
                Steed dup = found[i];
                GameObject go = dup.gameObject;
                dup.GetComponent<Persistent>()?.DontPersistInstance(false);

                // Duplicate steeds can share a NetID. Only remove the dynamic entry owned by this object.
                if (postbox != null && postbox.MasterDynCRPCHLookup != null
                    && postbox.MasterDynCRPCHLookup.TryGetValue(go, out var dupHeader))
                {
                    postbox.MasterDynCRPCHLookup.Remove(go);
                    if (dupHeader != null && postbox.DynamicObjects != null
                        && postbox.DynamicObjects.TryGetValue(dupHeader.NetID, out var current)
                        && current != null && current.referencedGO == go)
                        postbox.DynamicObjects.Remove(dupHeader.NetID);
                }

                go.SetActive(false);
                UnityEngine.Object.Destroy(go);
                removed++;
            }

            if (keeper != null && postbox != null && postbox.MasterDynCRPCHLookup != null && postbox.DynamicObjects != null
                && postbox.MasterDynCRPCHLookup.TryGetValue(keeper.gameObject, out var keptHeader)
                && keptHeader != null)
                postbox.DynamicObjects[keptHeader.NetID] = keptHeader;

            if (removed > 0)
                Log($"Cleaned {removed} duplicate SkeletonHorse instance(s) on load (kept={(keeper != null ? keeper.CurrentMode.ToString() : "CampaignRidden")}).");
        }
        catch (Exception e)
        {
            LogError("CleanupDuplicateSkeletonHorsesOnLoad failed: " + e.GetType().Name + " " + e.Message);
        }
    }

    private static bool SameSteed(Steed steed, Steed other)
        => steed != null && other != null && steed == other;

    internal static bool ConfigureEgyptGreekMountBlock(GameObject template, CrossWorldMountDefinition definition)
    {
        foreach (Persistent facility in template.GetComponentsInChildren<Persistent>(true))
        {
            if (facility != null && definition.ReceiptRecordMatches(facility.path, facility.name, null)
                && ConfigureEgyptGreekMountFacility(facility.gameObject, definition, null, false))
                return true;
        }
        return false;
    }

    internal static void RestoreEgyptGreekMountFacilities(Level level)
    {
        try
        {
            if (IslandSaveData.isSavingGame) return;
            bool isClientReadOnly = !ExtensionIslandRuntime.TryHostScope(out var campaign);
            if (!isClientReadOnly && (ModConfig.Enabled == null || !ModConfig.Enabled.Value)) return;
            int biome = campaign?.BiomeIndex ?? -1;
            int land = campaign?.CurrentLand ?? -1;
            if (isClientReadOnly && !ExtensionIslandRuntime.TryClientExtensionScene(out biome, out land)) return;
            if (!IsEgyptGreekMountIsland(biome, land)) return;
            var managers = Managers.Inst;
            if (managers?.game == null || managers.game.currentLand != land) return;
            var layer = level?.GetLayer("GameLayer") ?? managers.world?.gameLayer?.gameObject;
            if (layer == null) return;

            // Native island object restoration instantiates the original Resources prefab from Persistent.path.
            // Its serialized SteedSpawn data wins before this hook, including native post-loss coin costs.
            foreach (Persistent facility in layer.GetComponentsInChildren<Persistent>(true))
            {
                if (facility == null || !facility.gameObject.activeInHierarchy) continue;
                string path = facility.path;
                if (path == null || !path.StartsWith("Prefabs/Environment/MountAreas/Greece/", StringComparison.OrdinalIgnoreCase))
                    continue;
                string name = facility.name;
                foreach (var definition in CrossWorldMountCatalog.Definitions)
                {
                    if (!CrossWorldMountPolicy.ShouldGrantDefinition(biome, definition, land)
                        || !definition.ReceiptRecordMatches(path, name, null)) continue;
                    ConfigureEgyptGreekMountFacility(facility.gameObject, definition, campaign, isClientReadOnly);
                    break;
                }
            }
        }
        catch (Exception e)
        {
            LogError("RestoreEgyptGreekMountFacilities failed: " + e.GetType().Name + " " + e.Message);
        }
    }

    private static bool ConfigureEgyptGreekMountFacility(GameObject root, CrossWorldMountDefinition definition,
        CampaignSaveData campaign, bool isClientReadOnly)
    {
        foreach (PayableBlocker blocker in root.GetComponentsInChildren<PayableBlocker>(true))
            blocker.enabled = false;
        if (definition.Id == "greece.chariot")
            return ConfigureEgyptChariotFacility(root, campaign, isClientReadOnly);

        var spawns = root.GetComponentsInChildren<SteedSpawn>(true);

        int steedType = definition.SteedTypeId;
        SteedSpawn target = null;
        foreach (SteedSpawn spawn in spawns)
        {
            if (!SpawnsSteed(spawn, steedType)) continue;
            target = spawn;
            break;
        }
        if (target == null) return false;

        switch (definition.Id)
        {
            case "greece.hippocampus":
                // The rod and its payable are on a sibling of SteedSpawn.
                foreach (PayableFishingRod rod in root.GetComponentsInChildren<PayableFishingRod>(true))
                {
                    rod.enabled = false;
                    rod.gameObject.SetActive(false);
                }
                break;
            case "greece.cerberus":
                var cerberus = root.GetComponent<CerberusPuzzleController>();
                if (cerberus != null)
                {
                    cerberus.enabled = false;
                    if (Troll.CerberusPuzzleController == cerberus) Troll.CerberusPuzzleController = null;
                }
                DisableGreekPuzzlePayments(root);
                // Vanilla solves by FakePay with zero interaction radius. Direct payment spawns immediately.
                target.playerPayDistance = 1f;
                target.useSpawnAnimation = false;
                break;
            case "greece.chimera":
                // The unopened cave already hosts a native SteedSpawn referencing Chimera Greece.
                // Its sibling PayableUpgrade creates an unrelated scaffold construction stage.
                var upgrade = root.GetComponent<PayableUpgrade>();
                if (upgrade != null) upgrade.enabled = false;
                var construction = root.GetComponent<ConstructionBuildingComponent>();
                if (construction != null) construction.enabled = false;
                var workable = root.GetComponent<WorkableBuilding>();
                if (workable != null) workable.enabled = false;
                var scaffold = root.transform.Find("Scaffolding");
                if (scaffold != null) scaffold.gameObject.SetActive(false);
                var caveRock = root.transform.Find("Chimera_Cave_Rock");
                if (caveRock != null) caveRock.gameObject.SetActive(false);
                break;
        }

        ActivateEgyptGreekMountSpawn(target, steedType, campaign, isClientReadOnly);
        return true;
    }

    // Place Day/Night SteedSpawns on their respective Sun/Moon statues (-2.09 / +2.09) so both forms can be unlocked directly.
    private static bool ConfigureEgyptChariotFacility(GameObject root, CampaignSaveData campaign, bool isClientReadOnly)
    {
        var spawns = root.GetComponentsInChildren<SteedSpawn>(true);
        var chariot = root.GetComponent<ChariotPuzzleController>();
        if (chariot != null) chariot.enabled = false;
        foreach (ChariotAnimationHelper helper in root.GetComponentsInChildren<ChariotAnimationHelper>(true))
            helper.enabled = false;
        DisableGreekPuzzlePayments(root);

        Transform statueDay = root.transform.Find("StatueDay");
        Transform statueNight = root.transform.Find("StatueNight");
        float dayX = statueDay != null ? statueDay.localPosition.x : -2.09f;
        float nightX = statueNight != null ? statueNight.localPosition.x : 2.09f;
        bool configuredAny = false;

        foreach (SteedSpawn spawn in spawns)
        {
            if (spawn == null) continue;
            bool isDay = SpawnsSteed(spawn, (int)SteedType.TheChariotDay);
            bool isNight = !isDay && SpawnsSteed(spawn, (int)SteedType.TheChariotNight);
            if (!isDay && !isNight) continue;
            Vector3 lp = spawn.transform.localPosition;
            spawn.transform.localPosition = new Vector3(isDay ? dayX : nightX, lp.y, lp.z);
            ActivateEgyptGreekMountSpawn(spawn, isDay ? (int)SteedType.TheChariotDay : (int)SteedType.TheChariotNight, campaign, isClientReadOnly);
            configuredAny = true;
        }
        return configuredAny;
    }

    private static void ActivateEgyptGreekMountSpawn(SteedSpawn target, int steedType, CampaignSaveData campaign,
        bool isClientReadOnly)
    {
        target.forceBlockPayment = false;
        if (isClientReadOnly && target.HasSpawned) return;
        bool setGemPrice = isClientReadOnly
            ? target._currency != CurrencyType.Coins && target.price <= 0
            : ShouldSetEgyptGreekMountGemPrice(campaign == null ? 0 : (int)campaign.GetSteedStatus((SteedType)steedType).position);
        if (setGemPrice)
        {
            target._currency = CurrencyType.Gems;
            target.price = EgyptGreekMountGemPrice;
        }
        target.enabled = true;
        target.gameObject.SetActive(true);
    }

    private static void DisableGreekPuzzlePayments(GameObject root)
    {
        foreach (PayableComponent payment in root.GetComponentsInChildren<PayableComponent>(true))
            payment.enabled = false;
        foreach (CerberusPuzzlePillar pillar in root.GetComponentsInChildren<CerberusPuzzlePillar>(true))
            pillar.enabled = false;
        foreach (ChariotPuzzlePillar pillar in root.GetComponentsInChildren<ChariotPuzzlePillar>(true))
            pillar.enabled = false;
    }
#endif

    private static void InitializeSkeletonHorseFacility(GameObject root)
    {
#if KTC_GAME_248 || KTC_GAME_250
        foreach (QuestStepEnabler enabler in root.GetComponentsInChildren<QuestStepEnabler>(true))
        {
            if (enabler == null) continue;
            enabler.StopAllCoroutines();
            enabler.enabled = false;
        }
        // SteedSpawnTrigger.OnEnable unconditionally calls SteedSpawn.SpawnSteeds() without payment;
        // keep the trigger disabled and inactive so 3-Gem payment on SteedSpawn gates unlocking.
        foreach (SteedSpawnTrigger trigger in root.GetComponentsInChildren<SteedSpawnTrigger>(true))
        {
            if (trigger == null) continue;
            trigger.enabled = false;
            trigger.hasSpawned = false;
            if (trigger.gameObject.activeSelf) trigger.gameObject.SetActive(false);
        }
#endif
        Transform triggerTransform = FindTransformByName(root.transform, SkeletonHorseTriggerName);
        if (triggerTransform != null && triggerTransform.gameObject.activeSelf)
            triggerTransform.gameObject.SetActive(false);

        foreach (SteedSpawn spawn in root.GetComponentsInChildren<SteedSpawn>(true))
        {
            if (SpawnsSteed(spawn, SkeletonHorseSteedTypeId)
                && ShouldUpdateSkeletonHorsePrice(spawn._currency == CurrencyType.Gems, spawn.price))
                spawn.UpdateCurrency(CurrencyType.Gems, SkeletonHorseGemPrice);
        }
    }

    private static Transform FindTransformByName(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindTransformByName(root.GetChild(i), name);
            if (found != null) return found;
        }
        return null;
    }

    private static string LeafName(string path)
    {
        string normalized = NormalizePrefabPath(path);
        if (string.IsNullOrEmpty(normalized)) return null;
        int slash = normalized.LastIndexOf('/');
        return slash >= 0 ? normalized.Substring(slash + 1) : normalized;
    }

    private static ulong PrefabPointer(GameObject prefab) => prefab != null ? (ulong)prefab.Pointer.ToInt64() : 0;

    private static bool HasEggSpawn(Kingdom kingdom, GameObject gameLayer)
    {
        var registeredSpawns = kingdom != null ? kingdom.steedSpawns : null;
        if (registeredSpawns != null)
        {
            foreach (SteedSpawn spawn in registeredSpawns)
            {
                if (SpawnsSteed(spawn, SwampLizardSteedTypeId)) return true;
                if (spawn != null)
                {
                    Persistent persistent = spawn.GetComponent<Persistent>();
                    if (persistent != null && string.Equals(NormalizePrefabPath(persistent.path),
                            SwampEggPrefabPath, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }

        foreach (SteedSpawn spawn in gameLayer.GetComponentsInChildren<SteedSpawn>(true))
            if (SpawnsSteed(spawn, SwampLizardSteedTypeId)) return true;
        return false;
    }

    private static bool SpawnsSteed(SteedSpawn spawn, int steedTypeId)
    {
        if (spawn == null) return false;
        var steeds = spawn.steeds;
        if (steeds == null) return false;
        foreach (Steed steed in steeds)
            if (steed != null && (int)steed.steedType == steedTypeId) return true;
        return false;
    }

    private static bool HasLiveLizard(Kingdom kingdom, GameObject gameLayer)
    {
        var registeredSteeds = kingdom != null ? kingdom.spawnedSteeds : null;
        if (registeredSteeds != null)
        {
            foreach (Steed steed in registeredSteeds)
                if (IsLiveLizard(steed)) return true;
        }

        foreach (Steed steed in gameLayer.GetComponentsInChildren<Steed>(true))
            if (IsLiveLizard(steed)) return true;
        return false;
    }

    private static bool IsLiveLizard(Steed steed)
    {
        if (steed == null || (int)steed.steedType != SwampLizardSteedTypeId) return false;
        GameObject go = steed.gameObject;
        return go != null && go.activeInHierarchy;
    }

    private static bool HasGrantOnOtherLand(CampaignSaveData campaign,
        Il2CppSystem.Collections.Generic.List<CampaignSaveData.LandMapData> landData, CrossWorldMountDefinition swamp, int recoveryLand)
    {
        var islands = campaign._islands;
        if (landData == null || islands == null || swamp == null) return true;

        int landCount = landData.Count;
        int slotCount = Math.Max(landCount, islands.Count);
        for (int land = 0; land < slotCount; land++)
        {
            if (land == recoveryLand) continue;
            if (land < landCount)
            {
                var entry = landData[land];
#if MONO
                if (CrossWorldMountPolicy.Contains(
#else
                if (entry != null && CrossWorldMountPolicy.Contains(
#endif
                        CrossWorldMountRuntime.ToIntArray(entry.steedSpawns), SwampLizardSteedTypeId)) return true;
            }

            if (!MountIslandGrantAuthority.TryReadIslandReceipt(campaign, land, swamp, out bool found) || found)
                return true;
        }
        return false;
    }

    private static void Log(string message)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(LogPrefix + " " + message); }
        catch (Exception) { }
    }

    private static void LogError(string message)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogError(LogPrefix + " " + message); }
        catch (Exception) { }
    }
}

[HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryCreateOrFind))]
internal static class PatchRide_CrossWorldMount_SaveLoadScope
{
    [HarmonyPrefix]
    private static void Prefix(IslandSaveData.ObjectData __0, out CrossWorldMountSavePersistenceRuntime.SaveLoadScope __state)
        => __state = CrossWorldMountSavePersistenceRuntime.BeginSaveLoad(__0);

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, CrossWorldMountSavePersistenceRuntime.SaveLoadScope __state)
    {
        CrossWorldMountSavePersistenceRuntime.EndSaveLoad(__state);
        return __exception;
    }
}

[HarmonyPatch(typeof(PoolManager), nameof(PoolManager.GetPoolByPrefabName))]
internal static class PatchRide_CrossWorldMount_PoolNameGuard
{
    [HarmonyPostfix]
    private static void Postfix(string __0, ref Pool __result)
        => CrossWorldMountSavePersistenceRuntime.FilterPoolByPrefabName(__0, ref __result);
}

[HarmonyPatch(typeof(Level), nameof(Level.OnLevelLoaded))]
internal static class PatchRide_CrossWorldMount_SwampEggRecovery
{
    [HarmonyPostfix]
    private static void Postfix(Level __instance, bool __0, bool __runOriginal)
    {
        if (!__runOriginal) return;
        CrossWorldMountSavePersistenceRuntime.TryRecoverMissingSwampEggOnLoad(__instance, __0);
        CrossWorldMountSavePersistenceRuntime.EnsureLand14SkeletonHorseReady(__instance);
#if KTC_GAME_248 || KTC_GAME_250
        CrossWorldMountSavePersistenceRuntime.RestoreEgyptGreekMountFacilities(__instance);
        CrossWorldMountSavePersistenceRuntime.CleanupDuplicateSkeletonHorsesOnLoad(__instance, __0);
#endif
    }
}

#if KTC_GAME_248 || KTC_GAME_250
[HarmonyPatch(typeof(SteedSpawnTrigger), "OnEnable")]
internal static class PatchRide_SteedSpawnTrigger_Guard
{
    [HarmonyPrefix]
    private static bool Prefix(SteedSpawnTrigger __instance)
        => CrossWorldMountSavePersistenceRuntime.ShouldAllowSteedSpawnTrigger(__instance);
}
#endif
