#if IL2CPP || MONO
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

#if MONO
using DeleteCampaignRoutine = System.Object;
#elif ANDROID
#if KTC_GAME_248 || KTC_GAME_250
using DeleteCampaignRoutine = Il2Cpp.GlobalSaveData.__TryDeleteCampaign_d__94;
#else
using DeleteCampaignRoutine = Il2Cpp.GlobalSaveData.__TryDeleteCampaign_d__91;
#endif
#else
#if KTC_GAME_243 || KTC_GAME_248 || KTC_GAME_250
using DeleteCampaignRoutine = GlobalSaveData.__TryDeleteCampaign_d__94;
#else
using DeleteCampaignRoutine = GlobalSaveData.__TryDeleteCampaign_d__91;
#endif
#endif

#if MONO
using SpillRoutine = System.Collections.IEnumerator;
#elif ANDROID && IL2CPP
using SpillRoutine = Il2Cpp.Chest._SpillCurrency_d__26;
#else
using SpillRoutine = Chest._SpillCurrency_d__26;
#endif

namespace KingdomEnhancedMod;

internal static class PerIslandGemSupply
{
    private const string PrefabPath = "Prefabs/Objects/GemChestFixedAmount";
    private const string PrefsKey = PerIslandGemSupplyPolicy.PrefsKey;
    private const int MaxPoppedIslands = 32;
    private static readonly PerIslandGemSupplyKind[] Kinds =
    {
        PerIslandGemSupplyKind.HeavyShield, PerIslandGemSupplyKind.BerserkerHermit,
#if KTC_GAME_248 || KTC_GAME_250
        PerIslandGemSupplyKind.DemolisherHermit,
#endif
    };

    private sealed record Binding(CampaignSaveData Campaign, string Guid);
    private readonly record struct Scene(IntPtr Global, IntPtr Campaign, IntPtr Game, IntPtr World,
        IntPtr Level, IntPtr Layer, IntPtr Config, int Land);
    private readonly record struct NativeRow(string Name, string Id, string Path, float Y, string Json);
    private sealed record WriterSnapshot(string Path, string File, bool Safe, int Slot, string Raw,
        PerIslandGemNativePayload.IslandProof[] Proofs);

    private static IntPtr _global, _prefs;
    private static PerIslandGemSupplyState _state;
    private static string _expectedRaw, _nativePath, _nativeFile;
    private static bool _bindingUnsafe, _captureUnknown;
    private static Dictionary<IntPtr, Binding> _bindings = new();
    private static readonly Dictionary<(string Guid, int Land), NativeRow[]> RowProofs = new();
    private static readonly Dictionary<IntPtr, NativeRow[]> PoppedRows = new();
    private static IntPtr _poppedGlobal;
    private static readonly HashSet<(string Guid, int Land)> CaptureFaults = new();
    private static readonly HashSet<PerIslandGemBatchKey> UnstagedBatches = new();
    private static readonly HashSet<PerIslandGemBatchKey> EconomicEffects = new();
    private static readonly HashSet<PerIslandGemBatchKey> UncapturedSpills = new();
    private static readonly Dictionary<PerIslandGemSupplyKind, Batch> Batches = new();
    private static readonly HashSet<PerIslandGemSupplyKind> RestorationFaults = new();
    private static readonly HashSet<string> Diagnostics = new(StringComparer.Ordinal);
    private static Scene? _scene;
    private static IntPtr _loadedLevel;
    private static long _sceneEpoch;
    private static bool _evaluatePending, _lastEnabled, _lastShield;
    private static float _nextEvaluateAt;
    private static int _borderWaitRetries;
    private static WriterSnapshot _writer;
    [ThreadStatic] private static SaveScope _scope;

    private sealed class Box
    {
        internal GameObject Root;
        internal Chest Chest;
        internal Persistent Persistent;
        internal string Name;
        internal SpillRoutine Iterator;
        internal PerIslandGemDrain Drain;
        internal readonly List<(Collider2D Collider, bool Enabled)> Colliders = new();
    }

    private sealed record Batch(PerIslandGemOwner Owner, PerIslandGemSupplyKind Kind, List<Box> Boxes);
    private sealed class SaveScope
    {
        internal PerIslandGemSupplyState State;
        internal PerIslandGemOwner Owner;
        internal SaveScope Previous;
        internal PerIslandGemSupplyState.Capture Capture;
        internal IslandSaveData Island;
        internal NativeRow[] Prior, Rows;
    }

    private static bool Owned(string name) => PerIslandGemSupplyPolicy.IsSupplyChestName(name);
    private static PerIslandGemBatchKey Key(PerIslandGemOwner owner, PerIslandGemSupplyKind kind)
        => new(owner.Guid, owner.Land, kind);

    private static void Note(string message)
    {
        try
        {
            if (Diagnostics.Count < 32 && Diagnostics.Add(message))
                KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[PerIslandGemSupply] " + message);
        }
        catch (Exception) { }
    }

    private static void CaptureFault(string operation, Exception error)
    {
        _captureUnknown = true;
        PublishUnsafe();
        Note(operation + "/" + error.GetType().Name);
    }

    private static void Dirty()
    {
        _borderWaitRetries = 0;
        _evaluatePending = true;
    }

    private static void EvaluateIfPending()
    {
        bool enabled = ModConfig.Enabled?.Value == true;
        bool shield = ModConfig.HeavyShieldEnabled?.Value == true;
        if (enabled != _lastEnabled || shield != _lastShield)
        {
            _lastEnabled = enabled;
            _lastShield = shield;
            Dirty();
        }
        if (!_evaluatePending) return;
        if (_loadedLevel == IntPtr.Zero) { _evaluatePending = false; return; }
#if ANDROID
        float now = Il2CppFastRead.UnscaledTimeNow();
#elif BIE
#if MONO
        float now = Time.unscaledTime;
#else
        float now = FrameWorldContext.UnscaledTime;
#endif
#else
        float now = Il2CppFastRead.UnscaledTimeNow();
#endif
        if (now < _nextEvaluateAt) return;
        _nextEvaluateAt = now + .5f;
        var managers = Il2CppFastRead.ManagersInst();
        var game = managers != null ? managers.game : null;
        if (game == null || game.state != Game.State.Playing || !(Il2CppFastRead.TimeScale() > 0f)
            || IslandSaveData.isSavingGame || Level.isGenerating || !TryReadScene(out var scene)
            || scene.Level != _loadedLevel) return;
        if (!_scene.HasValue || Batches.Count == 0) _scene = scene;
        _evaluatePending = false;
        if (EvaluateCurrentScene(enabled, shield) && _borderWaitRetries < PerIslandGemSupplyPolicy.MaxBorderWaitRetries)
        {
            _borderWaitRetries++;
            _evaluatePending = true;
        }
    }

    private static bool TryReadScene(out Scene scene)
    {
        scene = default;
#if BIE6 && !ANDROID
        if (UndergroundLandRuntime.IsCurrentLandUnderground()) return false;
#endif
        var global = GlobalSaveData.loaded;
        var campaign = CampaignSaveData.current;
        var managers = Il2CppFastRead.ManagersInst();
        if (global == null || campaign == null || managers == null) return false;
        var game = managers.game;
        var world = managers.world;
        var level = managers.level;
        if (game == null || world == null || level == null) return false;
        var layer = world.gameLayer;
        var config = game.currentLevelConfig;
        var ground = level.GroundCollider;
        var worldGround = World.GroundCollider;
        if (layer == null || config == null || ground == null || worldGround == null
            || ground.Pointer != worldGround.Pointer) return false;
        scene = new Scene(global.Pointer, campaign.Pointer, game.Pointer, world.Pointer,
            level.Pointer, layer.Pointer, config.Pointer, game.currentLand);
        return scene.Land >= 0;
    }

    private static bool TryOwner(out PerIslandGemOwner owner, bool allowOnline = false)
    {
        owner = default;
        if (!_scene.HasValue || !TryReadScene(out var scene) || _scene.Value != scene || Level.isGenerating
            || !ExtensionIslandRuntime.TryResolveRawOwner(out var global, out int slot, out var campaign)
            || global.Pointer != _global || scene.Campaign != campaign.Pointer || !SourceMatches(global.prefs)
            || !PerIslandGemSupplyPolicy.CanTrackExistingSupply(global.InChallenge || global.currentChallenge != 0,
                NetworkBigBoss.HasWorldAuth) || (!allowOnline && NetworkBigBoss.IsOnline)
            || !_bindings.TryGetValue(campaign.Pointer, out var binding)) return false;
        int biome = campaign.biomeIndex;
        var holder = Il2CppFastRead.BiomeHolderInst();
        if (biome < 0 || !Il2CppFastRead.IsLive(holder) || holder.BiomeIndex != biome) return false;
        owner = new PerIslandGemOwner(campaign.Pointer, slot, binding.Guid, biome, scene.Land, _sceneEpoch);
        return true;
    }

    private static bool TryReadIsland(CampaignSaveData campaign, int land, out IslandSaveData island, bool allowMissing = false)
    {
        island = null;
        if (campaign == null) return false;
        var islands = campaign._islands;
        if (islands == null || land < 0) return false;
        if (land >= islands.Count || islands[land] == null) return allowMissing;
        var candidate = islands[land];
        int matches = 0;
#if MONO
        foreach (var row in islands) if (row.Pointer == candidate.Pointer) matches++;
#else
        foreach (var row in islands) if (row != null && row.Pointer == candidate.Pointer) matches++;
#endif
        if (matches != 1) return false;
        island = candidate;
        return true;
    }

    private static bool MatchesIslandLand(IslandSaveData island, int land)
        => island != null && PerIslandGemSupplyPolicy.MatchesIslandLand(island.land, land);

    private static bool Bind(GlobalSaveData global)
    {
        if (global == null || global.prefs == null || global.prefs.contents == null || global.campaigns == null) return false;
        var prefs = global.prefs;
        if (_state != null && _global == global.Pointer && _prefs == prefs.Pointer) return _state.Ready && SourceMatches(prefs);
        // The first bind can happen in OnLevelLoaded, after the native pop.
        ResetBinding(keepPoppedRows: _poppedGlobal == global.Pointer);
        var agent = (Filer.agent as Il2CppObjectBase)?.TryCast<Filer.DotNetAgent>();
        string file = GlobalSaveData.filename;
        if (agent == null || string.IsNullOrEmpty(agent.folder) || agent.folder != Filer.folder
            || string.IsNullOrEmpty(file) || Path.GetFileName(file) != file)
        {
            Note("native-writer-path");
            return false;
        }

        _nativeFile = file;
        _nativePath = Path.GetFullPath(Path.Combine(agent.folder, file));
        _global = global.Pointer;
        _prefs = prefs.Pointer;
        bool present = prefs.contents.TryGetValue(PrefsKey, out _expectedRaw);
        _state = new PerIslandGemSupplyState(present ? _expectedRaw ?? "" : null);
        if (!_state.Ready)
        {
            Note("invalid-prefs-preserved");
            return false;
        }

        for (int slot = 0; slot < global.campaigns.Count; slot++)
        {
            var campaign = global.campaigns[slot];
            if (campaign == null) continue;
            string guid = _state.SavedGuid(slot, campaign.biomeIndex);
            if (guid != null && !_bindings.TryAdd(campaign.Pointer, new Binding(campaign, guid)))
                _bindingUnsafe = true;
        }
        if (_bindingUnsafe) { PublishUnsafe(); Note("campaign-catalog-binding"); return false; }
        return SyncCatalog(global);
    }

    private static bool SourceMatches(PrefsSaveData prefs)
    {
        if (_state == null || _bindingUnsafe || prefs == null || prefs.Pointer != _prefs || prefs.contents == null) return false;
        bool found = prefs.contents.TryGetValue(PrefsKey, out string raw);
        if (found == (_expectedRaw != null) && raw == _expectedRaw) return true;
        _bindingUnsafe = true;
        PublishUnsafe();
        Note("prefs-source-changed");
        return false;
    }

    internal static HeavyShieldSaveDocument ReadShieldCatalog(PrefsSaveData prefs)
        => prefs != null && prefs.contents != null && prefs.contents.TryGetValue(HeavyShieldSaveSchema.Key, out string raw)
            && HeavyShieldSaveCodec.TryParse(raw, out var shield, out _) ? shield : null;

    private static bool SyncCatalog(GlobalSaveData global, CampaignSaveData created = null, HeavyShieldSaveDocument beforeCreate = null)
    {
        if (!_state.Ready) return true;
        var campaigns = global.campaigns;
        if (campaigns == null || global.currentCampaign < -1 || global.currentCampaign >= campaigns.Count) return false;
        var next = new Dictionary<IntPtr, Binding>();
        var order = new Dictionary<string, (int Slot, int Biome)>(StringComparer.Ordinal);
        var shield = ReadShieldCatalog(global.prefs);
        var reserved = new HashSet<string>(_bindings.Values.Select(binding => binding.Guid), StringComparer.Ordinal);
        bool retireScene = false;
        for (int slot = 0; slot < campaigns.Count; slot++)
        {
            var campaign = campaigns[slot];
            if (campaign == null) continue;
            bool newCampaign = created != null && created.Pointer == campaign.Pointer;
            _bindings.TryGetValue(campaign.Pointer, out var binding);
            int biome = campaign.biomeIndex;
            bool newWorld = binding != null && _state.SavedBiomeChanged(binding.Guid, biome);
            if (binding == null || newCampaign || newWorld)
            {
                if (binding != null && _scene?.Campaign == campaign.Pointer) retireScene = true;
                string preferred = newWorld ? null : shield?.Campaigns.SingleOrDefault(row => row.Slot == slot)?.Guid;
                // A newly created campaign cannot inherit a stale HeavyShield GUID from a recycled slot.
                if (newCampaign && beforeCreate?.Campaigns.Any(row => row.Slot == slot && row.Guid == preferred) == true)
                    preferred = null;
                binding = new Binding(campaign, _state.NewGuid(preferred, reserved));
                reserved.Add(binding.Guid);
            }
            if (!next.TryAdd(campaign.Pointer, binding) || !order.TryAdd(binding.Guid, (slot, biome)))
            {
                _bindingUnsafe = true;
                PublishUnsafe();
                Note("campaign-catalog-binding");
                return false;
            }
        }
        if (!_state.SyncCampaigns(order)) return false;
        if (retireScene) ClearScene();
        _bindings = next;
        foreach (var kind in Kinds)
        {
            if (!Batches.TryGetValue(kind, out var batch)) continue;
            if (!order.TryGetValue(batch.Owner.Guid, out var info)) Batches.Remove(kind);
            else if (batch.Owner.Slot != info.Slot)
                Batches[kind] = batch with { Owner = batch.Owner with { Slot = info.Slot } };
        }
        foreach (var key in RowProofs.Keys.ToArray()) if (!order.ContainsKey(key.Guid)) RowProofs.Remove(key);
        CaptureFaults.RemoveWhere(key => !order.ContainsKey(key.Guid));
        UnstagedBatches.RemoveWhere(key => !order.ContainsKey(key.Guid));
        EconomicEffects.RemoveWhere(key => !order.ContainsKey(key.Guid));
        UncapturedSpills.RemoveWhere(key => !order.ContainsKey(key.Guid));
        return true;
    }

    private static bool EvaluateCurrentScene(bool enabled, bool shield)
    {
        var global = GlobalSaveData.loaded;
        if (!Bind(global) || !SyncCatalog(global) || !TryOwner(out var owner, allowOnline: true)
            || CampaignSaveData.current.CurrentLand != owner.Land) return false;
        var managers = Il2CppFastRead.ManagersInst();
        var kingdom = managers.kingdom;
        int greece = BiomeHolder.GreeceBiomeIndex;
        bool isOnline = NetworkBigBoss.IsOnline;
        bool isChallenge = global.InChallenge || global.currentChallenge != 0;
        bool hasWorldAuth = NetworkBigBoss.HasWorldAuth;
        bool staged = _state.StagedMask(owner.Guid, owner.Land) != 0;
        float multiplier = 0f;
        bool demolisherCabin = false;
#if KTC_GAME_248 || KTC_GAME_250
        demolisherCabin = PatchRoles_EgyptDemolisherHermit.HasForestDemolisherCabinOnLand(owner.Land);
#endif
        bool mayIssue = !_captureUnknown && _state.HasPotentialSupply(owner, enabled, shield, greece,
                isOnline, isChallenge, hasWorldAuth, demolisherCabin)
            && TrySpillSetup(managers.game, out multiplier);
        if (!staged && !mayIssue) return false;
        if (!TryReadIsland(CampaignSaveData.current, owner.Land, out var island, allowMissing: true)
            || (island != null && !MatchesIslandLand(island, owner.Land))) return false;
        bool borderReady = kingdom != null && kingdom.HasBorderLoaded;
        if (mayIssue && !borderReady) return true;

        var layer = managers.world.gameLayer;
        var saved = ReadRestoredOwnedRows(island);
        var roots = FindOwnedRoots(layer);
        ObserveRestored(owner, saved, roots);
        if (!mayIssue) return false;

        bool buildable = float.IsFinite(kingdom.campfirePosition)
            && (kingdom.castle != null || kingdom.campfire != null);
        bool cabin = PerIslandGemSupplyPolicy.IsBerserkerSupplyLand(owner.BiomeIndex, greece, owner.Land)
            && NorseBerserkerHermitPersistence.TryGetCurrentLiveRecord(out var record, out int land, out int biome)
            && land == owner.Land && biome == owner.BiomeIndex
            && NorseBerserkerHermitLogic.IsCabinOnLand(record, biome, greece, land);
        var existingXs = roots.Select(root => root.transform.position.x).ToList();
        int blocked = 0;
        foreach (string name in saved.Select(row => row.Name).Concat(roots.Select(root => root.name)))
        {
            if (!TryChestKind(owner, name, out var kind)) { blocked = PerIslandGemSupplyPolicy.AllMask; break; }
            if (!Batches.ContainsKey(kind)) blocked |= PerIslandGemSupplyPolicy.Bit(kind);
        }

        PerIslandGemPlacementInput placement = null;
        foreach (var kind in Kinds)
        {
            if (_captureUnknown) break;
            if ((blocked & PerIslandGemSupplyPolicy.Bit(kind)) != 0 || !_state.CanIssue(owner, kind)
                || UncapturedSpills.Contains(Key(owner, kind))) continue;
            bool eligible = kind switch
            {
                PerIslandGemSupplyKind.HeavyShield => PerIslandGemSupplyPolicy.IsHeavyShieldEligible(
                    enabled, shield, isChallenge, isOnline, hasWorldAuth, owner.BiomeIndex, greece, owner.Land, buildable),
                PerIslandGemSupplyKind.BerserkerHermit => PerIslandGemSupplyPolicy.IsBerserkerHermitEligible(
                    enabled, isChallenge, isOnline, hasWorldAuth, owner.BiomeIndex, greece, owner.Land, cabin),
                PerIslandGemSupplyKind.DemolisherHermit => PerIslandGemSupplyPolicy.IsDemolisherHermitEligible(
                    enabled, isChallenge, isOnline, hasWorldAuth, owner.BiomeIndex, owner.Land, demolisherCabin),
                _ => false
            };
            if (!eligible || !PerIslandGemDrain.TrySpillSeed(PerIslandGemSupplyPolicy.Amount(kind), multiplier, out _)) continue;
            placement ??= ReadPlacement(layer, kingdom, managers.level.GroundCollider, existingXs);
            placement.Count = PerIslandGemSupplyPolicy.Count(kind);
            placement.Seed = unchecked(owner.Land * 2 + (int)kind);
            var groundYs = new Dictionary<float, float>();
            if (!PerIslandGemPlacementPlanner.TrySelect(placement, x =>
                {
                    if (!CoinCourierGround.TryStandable(x, out float y)) return false;
                    groundYs.Add(x, y);
                    return true;
                }, out float[] xs))
            {
                Note("no-safe-placement/" + kind);
                continue;
            }
            if (CreateBatch(owner, kind, layer, xs.Select(x => new Vector3(x, groundYs[x], layer.position.z)).ToArray()))
                existingXs.AddRange(xs);
        }
        if (blocked != 0) Note("orphan-chest");
        return false;
    }

    private static bool TryChestKind(PerIslandGemOwner owner, string name, out PerIslandGemSupplyKind kind)
        => PerIslandGemSupplyPolicy.TryParseChestName(name, out string guid, out int land, out kind, out _)
            && guid == owner.Guid && land == owner.Land;

    private static void ExcludeFromMapGemCount(Chest chest)
    {
        try
        {
            var managers = Managers.Inst;
            var kingdom = managers != null ? managers.kingdom : null;
            if (kingdom != null && chest != null) kingdom.RemoveGemChest(chest);
        }
        catch (Exception error) { Note("map-gem-count/" + error.GetType().Name); }
    }

    private static List<GameObject> FindOwnedRoots(Transform layer)
    {
        var roots = new List<GameObject>();
        foreach (var child in layer.GetComponentsInChildren<Transform>(true))
        {
            if (child == null || child.gameObject == null) continue;
            if (Owned(child.gameObject.name)) roots.Add(child.gameObject);
        }
        return roots;
    }

    private static PerIslandGemPlacementInput ReadPlacement(Transform layer, Kingdom kingdom,
        BoxCollider2D ground, List<float> existingXs)
    {
        var bounds = ground.bounds;
        var obstacles = new List<PerIslandGemObstacle>();
        var portals = new List<float>();
        var players = new List<float>();
        var trees = new List<float>();
        var seen = new HashSet<int>();
        float camp = kingdom.campfirePosition, left = camp, right = camp;
        foreach (var portal in layer.GetComponentsInChildren<Portal>())
        {
            if (portal == null) continue;
            portals.Add(portal.transform.position.x);
            Add(portal);
        }
        foreach (var portal in kingdom.AllPortals)
        {
            if (portal == null) continue;
            portals.Add(portal.transform.position.x);
            Add(portal);
        }
        foreach (var wall in layer.GetComponentsInChildren<Wall>())
        {
            if (wall == null) continue;
            Add(wall);
            if (!NorseBerserkerCabinPlacementPlanner.IsBuiltWallForExtent(wall.level, wall.isIntact,
                wall.destructionHandled, wall.gameObject.name)) continue;
            left = Math.Min(left, wall.transform.position.x);
            right = Math.Max(right, wall.transform.position.x);
        }
        Collect<Castle>();
        Collect<Cabin>();
        Collect<Farmhouse>();
        Collect<BeggarCamp>();
        Collect<SteedSpawn>();
        Collect<Statue>();
        Collect<Boat>();
        Collect<Wharf>();
        Collect<Tower>();
        Collect<WorkableBuilding>();
        Collect<PayableShop>();
        Collect<PayableGemChest>();
        Collect<Chest>();
        Collect<Merchant>();
        Add(kingdom.campfire);
        foreach (var payable in layer.GetComponentsInChildren<Payable>())
        {
            if (payable == null || payable.TryCast<PayableBush>() != null) continue;
            if (payable.TryCast<PayableTree>() != null) { trees.Add(payable.transform.position.x); continue; }
            Add(payable);
        }
        if (kingdom.playerOne != null) players.Add(kingdom.playerOne.transform.position.x);
        if (kingdom.playerTwo != null) players.Add(kingdom.playerTwo.transform.position.x);
        return new PerIslandGemPlacementInput
        {
            GroundMinX = bounds.min.x, GroundMaxX = bounds.max.x, CampfireX = camp, KingdomLeftX = left,
            KingdomRightX = right, Obstacles = obstacles, Portals = portals, Players = players,
            Trees = trees, ExistingXs = existingXs
        };

        void Collect<T>() where T : Component
        {
            foreach (var component in layer.GetComponentsInChildren<T>()) Add(component);
        }

        void Add(Component component)
        {
            if (component == null || component.gameObject == null || Owned(component.gameObject.name)
                || !seen.Add(component.gameObject.GetInstanceID())) return;
            float min = component.transform.position.x, max = min;
            foreach (var collider in component.GetComponentsInChildren<Collider2D>())
            {
                if (collider == null || !collider.enabled || collider.isTrigger) continue;
                var footprint = collider.bounds;
                min = Math.Min(min, footprint.min.x);
                max = Math.Max(max, footprint.max.x);
            }
            obstacles.Add(new PerIslandGemObstacle(min, max));
        }
    }

    private static Box ReadBox(GameObject root)
        => new() { Root = root, Name = root.name, Chest = root.GetComponent<Chest>(), Persistent = root.GetComponent<Persistent>() };

    private static bool ValidateBox(Box box, PerIslandGemSupplyKind kind)
    {
        if (box.Root == null || box.Chest == null || box.Persistent == null || box.Root.name != box.Name
            || box.Chest.currencyType != CurrencyType.Gems || box.Chest.currencyAmount != PerIslandGemSupplyPolicy.Amount(kind)
            || !box.Chest.isFixedAmount || box.Persistent.path != PrefabPath || !box.Persistent.ShouldPersist()) return false;
        int registrations = 0;
        foreach (var item in IslandSaveData.registeredPersistents)
#if MONO
            if (item.Pointer == box.Persistent.Pointer) registrations++;
#else
            if (item != null && item.Pointer == box.Persistent.Pointer) registrations++;
#endif
        return registrations == 1;
    }

    private static bool FixY(Box box, float y)
    {
        if (box.Root == null || box.Persistent == null || !float.IsFinite(y)) return false;
        var fixedTransform = box.Root.GetComponent<FixedTransform>();
        if (fixedTransform == null) return false;
        fixedTransform.SetFixY(y);
        box.Persistent.RecalcCache();
        return Math.Abs(box.Root.transform.localPosition.y - y) <= .02f;
    }

    private static bool CreateBatch(PerIslandGemOwner owner, PerIslandGemSupplyKind kind, Transform layer, Vector3[] positions)
    {
        var prefab = Resources.Load<GameObject>(PrefabPath);
        if (prefab == null || prefab.GetComponent<Chest>() == null || prefab.GetComponent<FixedTransform>() == null) return false;
        var persistent = prefab.GetComponent<Persistent>();
        if (persistent == null || persistent.path != PrefabPath) return false;
        var preparation = new GameObject("KEM_PerIslandGemPreparation");
        preparation.SetActive(false);
        var boxes = new List<Box>();
        try
        {
            for (int index = 0; index < positions.Length; index++)
            {
                var root = UnityEngine.Object.Instantiate(prefab, preparation.transform, false);
                if (root == null) throw new InvalidOperationException("instantiate");
                var box = new Box { Root = root };
                boxes.Add(box);
                root.SetActive(false);
                box.Chest = root.GetComponent<Chest>();
                box.Persistent = root.GetComponent<Persistent>();
                if (box.Chest == null || box.Persistent == null) throw new InvalidOperationException("components");
                foreach (var collider in root.GetComponentsInChildren<Collider2D>(true))
                {
                    if (collider == null) continue;
                    box.Colliders.Add((collider, collider.enabled));
                    collider.enabled = false;
                }
                if (!box.Colliders.Any(entry => entry.Enabled)) throw new InvalidOperationException("colliders");

                box.Name = root.name = PerIslandGemSupplyPolicy.ChestName(owner.Guid, owner.Land, kind, index);
                box.Chest.currencyType = CurrencyType.Gems;
                box.Chest.currencyAmount = PerIslandGemSupplyPolicy.Amount(kind);
                box.Chest.isFixedAmount = true;
                root.transform.SetParent(layer, false);
                var position = positions[index];
                position.z = root.transform.position.z;
                root.transform.position = position;
                root.SetActive(true);
                ExcludeFromMapGemCount(box.Chest);
                if (!FixY(box, layer.InverseTransformPoint(position).y) || !ValidateBox(box, kind)
                    || Math.Abs(root.transform.position.x - position.x) > .02f
                    || Math.Abs(root.transform.position.y - position.y) > .02f)
                    throw new InvalidOperationException("native-chest-registration");
            }
            if (!TryOwner(out var current) || current != owner || !_state.RecordLive(owner, kind))
                throw new InvalidOperationException("owner-changed");
            Batches.Add(kind, new Batch(owner, kind, boxes));
            UnstagedBatches.Add(Key(owner, kind));
            PublishUnsafe();
            foreach (var box in boxes)
                foreach (var entry in box.Colliders)
                    if (entry.Collider != null) entry.Collider.enabled = entry.Enabled;
            return true;
        }
        catch (Exception error)
        {
            _state.ForgetLive(owner, kind);
            Batches.Remove(kind);
            UnstagedBatches.Remove(Key(owner, kind));
            foreach (var box in boxes)
            {
                try
                {
                    if (box.Persistent != null) box.Persistent.DontPersistInstance(false);
                    if (box.Root != null) { box.Root.SetActive(false); UnityEngine.Object.Destroy(box.Root); }
                }
                catch (Exception rollbackError) { CaptureFault("spawn-rollback", rollbackError); }
            }
            Note("spawn/" + kind + "/" + error.GetType().Name);
            return false;
        }
        finally { UnityEngine.Object.Destroy(preparation); }
    }

    private static NativeRow[] ReadOwnedRows(IslandSaveData island)
    {
        if (island == null || island.objects == null) return Array.Empty<NativeRow>();
        var rows = new List<NativeRow>();
        foreach (var row in island.objects)
        {
#if MONO
            if (!Owned(row.name)) continue;
#else
            if (row == null || !Owned(row.name)) continue;
#endif
            rows.Add(new NativeRow(row.name, row.uniqueID, row.prefabPath, row.localPosition.y, JsonUtility.ToJson(row, false)));
        }
        return rows.ToArray();
    }

    private static NativeRow[] ReadRestoredOwnedRows(IslandSaveData island)
    {
        if (island == null) return Array.Empty<NativeRow>();
        return PoppedRows.TryGetValue(island.Pointer, out var popped) ? popped : ReadOwnedRows(island);
    }

    private static void ObserveRestored(PerIslandGemOwner owner, NativeRow[] saved, List<GameObject> roots)
    {
        int mask = _state.StagedMask(owner.Guid, owner.Land);
        if (mask == 0) return;
        var key = (owner.Guid, owner.Land);
        if (RowProofs.TryGetValue(key, out var proof) && !SameRows(proof, saved))
        {
            foreach (var kind in Kinds) if ((mask & PerIslandGemSupplyPolicy.Bit(kind)) != 0) RestorationFaults.Add(kind);
            Note("restored-island-rows-changed");
            return;
        }
        RowProofs.TryAdd(key, saved);
        foreach (var kind in Kinds)
        {
            if ((mask & PerIslandGemSupplyPolicy.Bit(kind)) == 0) continue;
            if (Batches.TryGetValue(kind, out var batch))
            {
                foreach (var box in batch.Boxes) ExcludeFromMapGemCount(box.Chest);
                continue;
            }
            var expected = new Dictionary<string, NativeRow>(StringComparer.Ordinal);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            bool safe = true;
            foreach (var row in saved)
            {
                if (!TryChestKind(owner, row.Name, out var rowKind) || rowKind != kind) continue;
                if (row.Path != PrefabPath || string.IsNullOrEmpty(row.Id) || !ids.Add(row.Id)
                    || !expected.TryAdd(row.Name, row)) safe = false;
            }
            var boxes = new List<Box>();
            foreach (var root in roots)
            {
                if (!TryChestKind(owner, root.name, out var rootKind) || rootKind != kind) continue;
                var box = ReadBox(root);
                if (!expected.Remove(box.Name, out var row) || !FixY(box, row.Y) || !ValidateBox(box, kind))
                {
                    safe = false;
                    break;
                }
                ExcludeFromMapGemCount(box.Chest);
                boxes.Add(box);
            }
            // Existing batches retain their completed iterators until the exact island save proves
            // the removal. A cold restoration can only be empty when the saved rows are empty.
            if (safe && expected.Count == 0)
            {
                Batches.Add(kind, new Batch(owner, kind, boxes));
                RestorationFaults.Remove(kind);
            }
            else
            {
                RestorationFaults.Add(kind);
                Note("restored-chest-mismatch/" + kind);
            }
        }
    }

    private static bool SameRows(NativeRow[] expected, NativeRow[] actual)
        => expected.Length == actual.Length && expected.OrderBy(row => row.Name, StringComparer.Ordinal)
            .ThenBy(row => row.Id, StringComparer.Ordinal)
            .SequenceEqual(actual.OrderBy(row => row.Name, StringComparer.Ordinal).ThenBy(row => row.Id, StringComparer.Ordinal));

    private static void ObserveLoadedIsland(Transform layer, List<GameObject> roots)
    {
        var global = GlobalSaveData.loaded;
        if (!Bind(global) || !_state.Ready || !SyncCatalog(global) || !TryOwner(out var owner, allowOnline: true)
            || CampaignSaveData.current.CurrentLand != owner.Land || _state.StagedMask(owner.Guid, owner.Land) == 0)
            return;
        if (!TryReadIsland(CampaignSaveData.current, owner.Land, out var island, allowMissing: true)
            || (island != null && !MatchesIslandLand(island, owner.Land)))
        {
            CaptureFaults.Add((owner.Guid, owner.Land));
            PublishUnsafe();
            return;
        }
        ObserveRestored(owner, ReadRestoredOwnedRows(island), roots ?? FindOwnedRoots(layer));
        if (RestorationFaults.Count != 0) PublishUnsafe();
    }

    private static void BeginIslandSave(SaveScope scope, int slot, int land, int challenge)
    {
        if (challenge != 0) return;
        var global = GlobalSaveData.loaded;
        if (global == null || !Bind(global) || !SyncCatalog(global) || !TryOwner(out var owner, allowOnline: true)
            || slot != owner.Slot) return;
        int effectiveLand = land >= 0 ? land : CampaignSaveData.current.CurrentLand;
        if (effectiveLand != owner.Land) return;
        if (_state.StagedMask(owner.Guid, owner.Land) == 0 && !Kinds.Any(kind => _state.LiveMatches(owner, kind))) return;

        scope.State = _state;
        scope.Owner = owner;
        PublishUnsafe();
        bool staged = _state.StagedMask(owner.Guid, owner.Land) != 0;
        bool found = TryReadIsland(CampaignSaveData.current, owner.Land, out var island, allowMissing: true);
        scope.Island = island;
        if (!found || (island != null && !MatchesIslandLand(island, owner.Land)))
            return;
        // The old rows cover the interval between native pop and the first island save.
        scope.Prior = ReadRestoredOwnedRows(island);
        if (staged)
        {
            ObserveRestored(owner, scope.Prior, FindOwnedRoots(Managers.Inst.world.gameLayer));
        }
        if (island != null) scope.Capture = _state.BeginCapture(owner, island.Pointer);
    }

    private static void ObserveMarker(IslandSaveData island, bool ran)
    {
        var scope = _scope;
        if (!ran || scope?.State == null || scope.Prior == null || scope.Rows != null
            || island == null || island.objects == null) return;
        var saving = IslandSaveData.CurrentlySavingIsland;
        if (saving == null || saving.Pointer != island.Pointer || !TryOwner(out var owner, allowOnline: true) || owner != scope.Owner
            || !TryReadIsland(CampaignSaveData.current, owner.Land, out var raw) || raw.Pointer != island.Pointer
            || !MatchesIslandLand(raw, owner.Land)
            || (scope.Island != null && scope.Island.Pointer != island.Pointer) || RestorationFaults.Count != 0) return;
        // A first-ever save may create the raw island row during IslandSave.Save itself.
        scope.Island = island;
        scope.Capture ??= scope.State.BeginCapture(owner, island.Pointer);
        if (scope.Capture == null) return;
        var rows = ReadOwnedRows(island);
        if (!NativeRowsComplete(owner, island, scope.Prior, rows)) return;
        scope.Rows = rows;
        scope.State.Marker(scope.Capture, island.Pointer);
    }

    private static bool NativeRowsComplete(PerIslandGemOwner owner, IslandSaveData island, NativeRow[] prior, NativeRow[] rows)
    {
        var owned = new Dictionary<string, NativeRow>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
            if (string.IsNullOrEmpty(row.Id) || !ids.Add(row.Id) || !owned.TryAdd(row.Name, row)) return false;
        // The native marker owns the ID maps. Count those IDs across the full rows, including vanilla objects.
        if (island.objects != null)
        {
            foreach (var row in island.objects)
            {
#if MONO
                if (string.IsNullOrEmpty(row.uniqueID) || !ids.Contains(row.uniqueID)) continue;
#else
                if (row == null || string.IsNullOrEmpty(row.uniqueID) || !ids.Contains(row.uniqueID)) continue;
#endif
                if (!owned.TryGetValue(row.name ?? "", out var native) || native.Id != row.uniqueID) return false;
            }
        }

        var proven = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kind in Kinds)
        {
            bool expected = (_state.StagedMask(owner.Guid, owner.Land) & PerIslandGemSupplyPolicy.Bit(kind)) != 0
                || _state.LiveMatches(owner, kind);
            if (!expected) continue;
            if (!Batches.TryGetValue(kind, out var batch) || batch.Owner != owner) return false;
            foreach (var box in batch.Boxes)
            {
                if (!proven.Add(box.Name)) return false;
                if (box.Drain != null)
                {
                    if (!box.Drain.Complete || box.Drain.Unknown || owned.ContainsKey(box.Name)) return false;
                    continue;
                }
                if (!ValidateBox(box, kind) || !IslandSaveData.idsByObject.TryGetValue(box.Persistent, out string id)
                    || !owned.Remove(box.Name, out var row) || row.Id != id || row.Path != PrefabPath || !float.IsFinite(row.Y)
                    || Math.Abs(row.Y - box.Root.transform.localPosition.y) > .02f) return false;
            }
        }
        // Existing rows without receipts may survive unchanged. A new unexplained row cannot be committed.
        var untouched = prior.Where(row => !proven.Contains(row.Name)).ToArray();
        return SameRows(untouched, owned.Values.ToArray());
    }

    private static void EndIslandSave(SaveScope scope, bool normal)
    {
        if (scope == null) return;
        if (ReferenceEquals(scope, _scope)) _scope = scope.Previous;
        if (scope.State == null) return;
        var key = (scope.Owner.Guid, scope.Owner.Land);
        bool exact = ReferenceEquals(scope.State, _state) && TryOwner(out var current, allowOnline: true) && current == scope.Owner;
        bool complete = exact && scope.Island != null && scope.Island.objects != null && scope.Rows != null
            && SameRows(scope.Rows, ReadOwnedRows(scope.Island)) && !_captureUnknown;
        if (scope.State.EndCapture(scope.Capture, scope.Owner, normal && exact, complete))
        {
            PoppedRows.Remove(scope.Island.Pointer);
            RowProofs[key] = scope.Rows;
            CaptureFaults.Remove(key);
            foreach (var kind in Kinds)
            {
                UnstagedBatches.Remove(Key(scope.Owner, kind));
                UncapturedSpills.Remove(Key(scope.Owner, kind));
            }
        }
        else
        {
            CaptureFaults.Add(key);
            Note("island-capture-incomplete");
        }
        // Keep the physical gate closed until Prefs has copied the new staged document.
        PublishUnsafe();
    }

    private static void ObserveIslandDeleted(int slot, int land)
    {
        if (slot < 0 || land < 0) return;
        var global = GlobalSaveData.loaded;
        if (global == null || !Bind(global) || !SyncCatalog(global) || slot >= global.campaigns.Count) return;
        var campaign = global.campaigns[slot];
        if (campaign == null || !_bindings.TryGetValue(campaign.Pointer, out var binding)) return;

        var key = (binding.Guid, land);
        RowProofs.Remove(key);
        CaptureFaults.Remove(key);
        UnstagedBatches.RemoveWhere(Matches);
        UncapturedSpills.RemoveWhere(Matches);
        EconomicEffects.RemoveWhere(batch => Matches(batch) && !_state.IsStaged(batch));
        if (_scene is { } scene && scene.Campaign == campaign.Pointer && scene.Land == land)
        {
            Batches.Clear();
            RestorationFaults.Clear();
            _state.ClearLive();
        }
        // The original save may still be writing a safe snapshot. Only release a discarded capture's block.
        var snapshot = Volatile.Read(ref _writer);
        if (snapshot?.Safe == false && CaptureFaults.Count == 0 && !_captureUnknown && !_bindingUnsafe
            && UncapturedSpills.Count == 0)
            Volatile.Write(ref _writer, null);

        bool Matches(PerIslandGemBatchKey batch) => batch.Guid == binding.Guid && batch.Land == land;
    }

    private static void PublishUnsafe()
    {
        if (_nativePath != null)
            Volatile.Write(ref _writer, new WriterSnapshot(_nativePath, _nativeFile, false, -1, null, null));
    }

    internal static bool CanWriteNativePayload(string folder, string filename, byte[] data, out string reason)
    {
        reason = null;
        var snapshot = Volatile.Read(ref _writer);
        if (snapshot == null || snapshot.File != filename) return true;
        string path;
        try { path = Path.GetFullPath(Path.Combine(folder, filename)); }
        catch (Exception) { reason = "per-island-gems-native-path"; return false; }
        if (snapshot.Path != path) return true;
        if (!snapshot.Safe) { reason = "per-island-gems-capture-unsafe"; return false; }
        return PerIslandGemNativePayload.Verify(data, snapshot.Slot, snapshot.Raw, snapshot.Proofs, out reason);
    }

    private sealed record PrepareScope(PrefsSaveData Prefs, int Slot, string Raw, PerIslandGemNativePayload.IslandProof[] Proofs);

    private static PrepareScope BeginPrepare(PrefsSaveData prefs)
    {
        var global = GlobalSaveData.loaded;
        if (global == null || prefs == null || global.prefs == null || global.prefs.Pointer != prefs.Pointer) return null;
        if (!Bind(global)) return null;
        if (!SyncCatalog(global)) { PublishUnsafe(); return null; }
        if (_captureUnknown || CaptureFaults.Count != 0 || RestorationFaults.Count != 0 || UncapturedSpills.Count != 0
            || EconomicEffects.Any(key => !_state.IsStaged(key))
            || HasUnstagedNativeRows())
        {
            PublishUnsafe();
            return null;
        }
        if (_expectedRaw == null && !_state.HasStaged)
        {
            Volatile.Write(ref _writer, null);
            return null;
        }

        PublishUnsafe();
        string raw = _state.StagedJson;
        if (raw == null) throw new InvalidOperationException("staged-capacity");
        string previous = _expectedRaw;
        var proofs = CollectProofs(global, raw);
        try
        {
            if (raw != previous) prefs.SetString(PrefsKey, raw);
            if (!prefs.contents.TryGetValue(PrefsKey, out string copied) || copied != raw)
                throw new InvalidOperationException("prefs-readback");
        }
        catch
        {
            if (previous != null) prefs.SetString(PrefsKey, previous);
            else prefs.contents.Remove(PrefsKey);
            throw;
        }
        _expectedRaw = raw;
        return new PrepareScope(prefs, global.currentCampaign, raw, proofs);
    }

    private static bool HasUnstagedNativeRows()
    {
        foreach (var key in UnstagedBatches)
        {
            var binding = _bindings.Values.FirstOrDefault(entry => entry.Guid == key.Guid);
            if (binding == null) continue;
            if (!TryReadIsland(binding.Campaign, key.Land, out var island, allowMissing: true)) return true;
            foreach (var row in ReadOwnedRows(island))
            {
                if (PerIslandGemSupplyPolicy.TryParseChestName(row.Name, out string guid, out int land, out var kind, out _)
                    && guid == key.Guid && land == key.Land && kind == key.Kind) return true;
            }
        }
        return false;
    }

    private static PerIslandGemNativePayload.IslandProof[] CollectProofs(GlobalSaveData global, string raw)
    {
        var proofs = new List<PerIslandGemNativePayload.IslandProof>();
        if (!PerIslandGemSupplyCodec.TryParse(raw, out var document)) return proofs.ToArray();
        foreach (var entry in document.Campaigns.Values)
        {
            var campaign = global.campaigns[entry.Slot];
            if (campaign == null || !_bindings.TryGetValue(campaign.Pointer, out var binding) || binding.Guid != entry.Guid)
                throw new InvalidOperationException("prefs-campaign-proof");
            foreach (int land in entry.Islands.Keys)
            {
                if (!TryReadIsland(campaign, land, out var island, allowMissing: true)
                    || (island != null && !MatchesIslandLand(island, land)))
                    throw new InvalidOperationException("prefs-island-proof");
                bool missing = island == null || island.objects == null;
                // A global-only save must still physically carry any previously proven unpaid rows.
                var rows = ReadOwnedRows(island);
                var key = (entry.Guid, land);
                if (RowProofs.TryGetValue(key, out var expected) && !SameRows(expected, rows))
                    throw new InvalidOperationException("prefs-row-proof-drift");
                RowProofs.TryAdd(key, rows);
                proofs.Add(new PerIslandGemNativePayload.IslandProof(entry.Slot, land, rows.Select(row => row.Json).ToArray(),
                    AllowMissingIsland: missing));
            }
        }
        return proofs.ToArray();
    }

    private static void EndPrepare(PrepareScope scope, bool normal)
    {
        if (!normal) { if (_state?.Ready == true && (_expectedRaw != null || _state.HasStaged)) PublishUnsafe(); return; }
        Dirty();
        if (scope == null) return;
        var prefs = scope.Prefs;
        if (!SourceMatches(prefs) || prefs.srzEntries == null) throw new InvalidOperationException("prefs-copy-missing");
        int matches = 0;
        foreach (var row in prefs.srzEntries)
        {
#if MONO
            if (row.key != PrefsKey) continue;
#else
            if (row == null || row.key != PrefsKey) continue;
#endif
            if (row.val != scope.Raw) throw new InvalidOperationException("prefs-copy-changed");
            matches++;
        }
        if (matches != 1) throw new InvalidOperationException("prefs-copy-count");
        Volatile.Write(ref _writer, new WriterSnapshot(_nativePath, _nativeFile, true, scope.Slot, scope.Raw, scope.Proofs));
    }

    private static bool TrySpillSetup(Game game, out float multiplier)
    {
        multiplier = 0f;
        if (game == null) return false;
        var config = game.currentLevelConfig;
        if (config == null) return false;
        multiplier = config.incomeMultiplier;
        return float.IsFinite(multiplier) && multiplier > 0f;
    }

    private sealed class SpillCall
    {
        internal Box Box;
        internal int Initial, Amount, Seed;
        internal bool CorrectCount, Seeded;
    }

    private static SpillCall BeginSpill(SpillRoutine iterator)
    {
#if MONO
        if (iterator == null || MonoStateMachineHelper.GetField<Chest>(iterator, "<>4__this") == null) return null;
#else
        if (iterator == null || iterator.__4__this == null) return null;
#endif
#if MONO
        var chest = MonoStateMachineHelper.GetField<Chest>(iterator, "<>4__this");
#else
        var chest = iterator.__4__this;
#endif
        var root = chest.gameObject;
        if (root == null || !Owned(root.name) || !TryOwner(out var owner, allowOnline: true)
            || !TryChestKind(owner, root.name, out var kind)
            || !Batches.TryGetValue(kind, out var batch) || batch.Owner != owner || RestorationFaults.Contains(kind)) return null;
        var box = batch.Boxes.Find(item => item.Name == root.name && item.Root != null && item.Chest != null
            && item.Chest.Pointer == chest.Pointer);
        if (box == null) return null;

        SpillCall call = null;
        try
        {
#if MONO
            int initial = MonoStateMachineHelper.GetField<int>(iterator, "<>1__state");
#else
            int initial = iterator.__1__state;
#endif
            int amount = PerIslandGemSupplyPolicy.Amount(kind);
            if (box.Iterator == null)
            {
                if (initial != 0 || !ValidateBox(box, kind) || !TrySpillSetup(Managers.Inst.game, out float startMultiplier)
                    || !PerIslandGemDrain.TrySpillSeed(amount, startMultiplier, out _))
                {
                    box.Drain?.Fail();
                    return null;
                }
                box.Iterator = iterator;
                box.Drain = new PerIslandGemDrain();
                var key = Key(owner, kind);
                EconomicEffects.Add(key);
                UncapturedSpills.Add(key);
                PublishUnsafe();
            }
            if (box.Iterator.Pointer != iterator.Pointer || box.Drain.Unknown)
            {
                box.Drain?.Fail();
                return null;
            }
            call = new SpillCall { Box = box, Initial = initial, Amount = amount };
            if (initial != 1) return call;
            if (chest.currencyAmount != amount || !TrySpillSetup(Managers.Inst.game, out float multiplier)
                || !PerIslandGemDrain.TrySpillSeed(amount, multiplier, out int seed)
                || Mathf.RoundToInt(seed * multiplier) < 2)
            {
                box.Drain?.Fail();
                return null;
            }
            call.CorrectCount = multiplier != 1f;
            if (seed != amount)
            {
                call.Seed = seed;
                call.Seeded = true;
                chest.currencyAmount = seed;
            }
            return call;
        }
        catch
        {
            box.Drain?.Fail();
            try { RestoreSeed(call); }
            catch (Exception error) { Note("spill-seed-restore/" + error.GetType().Name); }
            throw;
        }
    }

    private static void RestoreSeed(SpillCall call)
    {
        if (call != null && call.Seeded && call.Box.Chest != null && call.Box.Chest.currencyAmount == call.Seed)
            call.Box.Chest.currencyAmount = call.Amount;
    }

    private static void EndSpill(SpillCall call, bool ran, ref bool result)
    {
        if (call == null) return;
        var box = call.Box;
        var iterator = box.Iterator;
        if (!ran)
        {
            RestoreSeed(call);
            box.Drain.Fail();
            return;
        }
        if (call.Initial == 1 && call.CorrectCount)
        {
#if MONO
            if (MonoStateMachineHelper.GetField<int>(iterator, "<>1__state") != 2) { RestoreSeed(call); box.Drain.Fail(); }
#else
            if (iterator.__1__state != 2) { RestoreSeed(call); box.Drain.Fail(); }
#endif
#if MONO
            else MonoStateMachineHelper.SetField(iterator, "<numToDrop>5__2", call.Amount - 1);
#else
            else iterator._numToDrop_5__2 = call.Amount - 1;
#endif
        }
#if MONO
        result = box.Drain.AfterMove(call.Initial, () => MonoStateMachineHelper.GetField<int>(iterator, "<>1__state"), () => iterator.MoveNext(), result);
#else
        result = box.Drain.AfterMove(call.Initial, () => iterator.__1__state, () => iterator.MoveNext(), result);
#endif
        if (box.Drain.Unknown) Note("spill-incomplete");
    }

    private static void ClearScene()
    {
        _scene = null;
        _loadedLevel = IntPtr.Zero;
        _sceneEpoch++;
        _scope = null;
        _state?.ClearLive();
        Batches.Clear();
        RestorationFaults.Clear();
        _nextEvaluateAt = 0f;
        Dirty();
    }

    private static void ResetBinding(bool keepPoppedRows = false)
    {
        _global = _prefs = IntPtr.Zero;
        _state = null;
        _expectedRaw = _nativePath = _nativeFile = null;
        _bindings.Clear();
        RowProofs.Clear();
        if (!keepPoppedRows) PoppedRows.Clear();
        CaptureFaults.Clear();
        UnstagedBatches.Clear();
        EconomicEffects.Clear();
        UncapturedSpills.Clear();
        Batches.Clear();
        RestorationFaults.Clear();
        _bindingUnsafe = _captureUnknown = false;
        Volatile.Write(ref _writer, null);
    }

    internal static void Clear() => Clear(keepSaveBinding: false);

    private static void Clear(bool keepSaveBinding)
    {
        ClearScene();
        if (keepSaveBinding)
        {
            PoppedRows.Clear();
            UnstagedBatches.Clear();
            UncapturedSpills.Clear();
            EconomicEffects.RemoveWhere(key => _state?.IsStaged(key) != true);
            var snapshot = Volatile.Read(ref _writer);
            if (snapshot?.Safe == false && CaptureFaults.Count == 0 && !_captureUnknown && !_bindingUnsafe)
                Volatile.Write(ref _writer, null);
            return;
        }
        ResetBinding();
        Diagnostics.Clear();
    }

    private static void BeforeCampaignMutation(GlobalSaveData instance)
    {
        var global = GlobalSaveData.loaded;
        if (global == null || instance == null || global.Pointer != instance.Pointer) return;
#if KTC_GAME_248 || KTC_GAME_250
        PatchRoles_EgyptDemolisherHermit.BindPlacements(global);
#endif
        if (Bind(global) && !SyncCatalog(global)) PublishUnsafe();
    }

    [HarmonyPatch(typeof(Game), nameof(Game.Update))]
    private static class GameUpdatePatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try { EvaluateIfPending(); }
            catch (Exception error) { Note("evaluate/" + error.GetType().Name); }
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryPopObjectsToScene))]
    private static class PopObjectsPatch
    {
        [HarmonyPrefix]
        private static void Prefix(IslandSaveData __instance, bool __runOriginal)
        {
            if (!__runOriginal) return;
            try
            {
                if (__instance == null || __instance.objects == null) return;
                IntPtr global = GlobalSaveData.loaded?.Pointer ?? IntPtr.Zero;
                if (_poppedGlobal != global) PoppedRows.Clear();
                _poppedGlobal = global;
                IntPtr island = __instance.Pointer;
                if (PoppedRows.Count >= MaxPoppedIslands && !PoppedRows.ContainsKey(island))
                    PoppedRows.Remove(PoppedRows.Keys.First());
                PoppedRows[island] = ReadOwnedRows(__instance);
            }
            catch (Exception error) { CaptureFault("island-pop-rows", error); }
        }
    }

    [HarmonyPatch(typeof(Level), nameof(Level.OnLevelLoaded))]
    private static class LevelLoadedPatch
    {
        [HarmonyPrefix]
        private static void Prefix(out long __state)
        {
            ClearScene();
            __state = _sceneEpoch;
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Level __instance, long __state, bool __runOriginal, Exception __exception)
        {
            try
            {
                if (__runOriginal && __exception == null && __state == _sceneEpoch && __instance != null)
                {
                    _loadedLevel = __instance.Pointer;
                    Dirty();
                    if (TryReadScene(out var scene) && scene.Level == _loadedLevel)
                    {
                        _scene = scene;
                        var managers = Il2CppFastRead.ManagersInst();
                        var world = managers != null ? managers.world : null;
                        var layer = world != null ? world.gameLayer : null;
                        if (layer != null && layer.Pointer == scene.Layer)
                        {
                            List<GameObject> roots = null;
                            try
                            {
                                if (managers.kingdom != null)
                                {
                                    roots = FindOwnedRoots(layer);
                                    foreach (var root in roots)
                                        if (root != null) ExcludeFromMapGemCount(root.GetComponent<Chest>());
                                }
                            }
                            catch (Exception error) { Note("map-gem-count-load/" + error.GetType().Name); }
                            ObserveLoadedIsland(layer, roots);
                        }
                    }
                }
            }
            catch (Exception error) { CaptureFault("level-load", error); }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.ApplyToScene))]
    private static class ApplyToScenePatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(bool __runOriginal)
        {
            if (__runOriginal) Dirty();
        }
    }

    [HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
    private static class PrepareUnloadPatch
    {
        [HarmonyPostfix]
        private static void Postfix(bool __runOriginal)
        {
            // Discard live effects from this scene while retaining staged rows and any prepared write.
            if (!__runOriginal) return;
            try { Clear(keepSaveBinding: true); }
            catch (Exception error) { CaptureFault("unload", error); }
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
    private static class IslandSavePatch
    {
        [HarmonyPrefix]
        private static void Prefix(int __0, int __1, int __2, out SaveScope __state)
        {
            __state = new SaveScope { Previous = _scope };
            _scope = __state;
            try { BeginIslandSave(__state, __0, __1, __2); }
            catch (Exception error) { CaptureFault("island-save-begin", error); }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(SaveScope __state, bool __runOriginal, Exception __exception)
        {
            try { EndIslandSave(__state, __runOriginal && __exception == null); }
            catch (Exception error) { CaptureFault("island-save-end", error); }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Delete), new[] { typeof(int), typeof(int), typeof(int) })]
    private static class IslandDeletePatch
    {
        [HarmonyPostfix]
        private static void Postfix(int __0, int __1, int __2, bool __runOriginal)
        {
            if (!__runOriginal || __2 != 0) return;
            try { ObserveIslandDeleted(__0, __1); }
            catch (Exception error) { CaptureFault("island-delete", error); }
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.UpdateSavedWithRevisions))]
    private static class IslandMarkerPatch
    {
        [HarmonyPostfix]
        private static void Postfix(IslandSaveData __instance, bool __runOriginal)
        {
            try { ObserveMarker(__instance, __runOriginal); }
            catch (Exception error) { CaptureFault("island-save-marker", error); }
        }
    }

    [HarmonyPatch(typeof(PrefsSaveData), nameof(PrefsSaveData.PrepareBeforeSave))]
    private static class PrefsPreparePatch
    {
        [HarmonyPrefix]
        private static void Prefix(PrefsSaveData __instance, out PrepareScope __state)
        {
            __state = null;
            try { __state = BeginPrepare(__instance); }
            catch (Exception error) { PublishUnsafe(); Note("prefs-prepare-begin/" + error.GetType().Name); }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(PrepareScope __state, bool __runOriginal, Exception __exception)
        {
            try { EndPrepare(__state, __runOriginal && __exception == null); }
            catch (Exception error) { PublishUnsafe(); Note("prefs-prepare-end/" + error.GetType().Name); }
            return __exception;
        }
    }

#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(Chest._SpillCurrency_d__26), nameof(Chest._SpillCurrency_d__26.MoveNext))]
#endif
    private static class SpillPatch
    {
#if MONO
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Chest), "SpillCurrency");
#endif
        [HarmonyPrefix]
        private static void Prefix(SpillRoutine __instance, out SpillCall __state)
        {
            __state = null;
            try { __state = BeginSpill(__instance); }
            catch (Exception error) { Note("spill-begin/" + error.GetType().Name); }
        }

        [HarmonyPostfix]
        private static void Postfix(SpillCall __state, bool __runOriginal, ref bool __result)
        {
            try { EndSpill(__state, __runOriginal, ref __result); }
            catch (Exception error) { Fail(__state, error); }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(SpillCall __state, Exception __exception)
        {
            if (__state != null && __exception != null) Fail(__state, __exception);
            return __exception;
        }

        private static void Fail(SpillCall state, Exception error)
        {
            try { RestoreSeed(state); }
            catch (Exception restoreError) { CaptureFault("spill-seed-restore", restoreError); }
            if (state != null) state.Box.Drain.Fail();
            CaptureFault("spill", error);
        }
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.CreateNewCampaign))]
    private static class CampaignCreatePatch
    {
        [HarmonyPrefix]
        private static void Prefix(GlobalSaveData __instance, out HeavyShieldSaveDocument __state)
        {
            __state = null;
            try
            {
                BeforeCampaignMutation(__instance);
                if (__instance != null) __state = ReadShieldCatalog(__instance.prefs);
            }
            catch (Exception error) { CaptureFault("before-create", error); }
        }

        [HarmonyPostfix]
        private static void Postfix(GlobalSaveData __instance, CampaignSaveData __result, int __1, HeavyShieldSaveDocument __state)
        {
            try
            {
                var global = GlobalSaveData.loaded;
                if (__1 == 0 && global != null && __instance != null && global.Pointer == __instance.Pointer
                    && __result != null && Bind(global) && !SyncCatalog(global, __result, __state)) PublishUnsafe();
            }
            catch (Exception error) { CaptureFault("after-create", error); }
        }
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.SetCurrentBiome))]
    private static class CampaignSetBiomePatch
    {
        [HarmonyPostfix]
        private static void Postfix(CampaignSaveData __instance)
        {
            try
            {
                var global = GlobalSaveData.loaded;
                if (__instance != null && Bind(global) && _bindings.TryGetValue(__instance.Pointer, out var binding)
                    && _state.SavedBiomeChanged(binding.Guid, __instance.biomeIndex) && !SyncCatalog(global))
                    PublishUnsafe();
            }
            catch (Exception error) { CaptureFault("set-biome", error); }
        }
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.TryDeleteCampaignAsync))]
    private static class CampaignDeleteAsyncPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            try { BeforeCampaignMutation(GlobalSaveData.loaded); }
            catch (Exception error) { CaptureFault("before-delete", error); }
        }
    }

#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(DeleteCampaignRoutine), nameof(DeleteCampaignRoutine.MoveNext))]
#endif
    private static class CampaignDeleteRoutinePatch
    {
#if MONO
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(GlobalSaveData), "_TryDeleteCampaign");
#endif
        [HarmonyPrefix]
        private static void Prefix(DeleteCampaignRoutine __instance)
        {
            try
            {
#if MONO
                if (__instance != null && MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") == 0) BeforeCampaignMutation(GlobalSaveData.loaded);
#else
                if (__instance != null && __instance.__1__state == 0) BeforeCampaignMutation(GlobalSaveData.loaded);
#endif
            }
            catch (Exception error) { CaptureFault("delete-routine", error); }
        }
    }
}
#endif
