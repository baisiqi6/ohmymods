using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class NorseBerserkerAssets
{
    private const string Buildings = "Prefabs/Buildings and Interactive";
    private const string CabinName = "Hermit House Knight_norselands";
    private const string TowerName = "Tower_upgrade_Berzerker_norselands";
    private const string TowerShopName = "BerzerkerTowerShop_norselands";
    private const string LeaderToolName = "ToolBerserkerLeader";

    private static GameObject _cabin, _hermit, _tower, _leaderTool;
    private static RuntimeAnimatorController _animator;

    internal static GameObject CabinPrefab => _cabin != null ? _cabin : _cabin = LoadBuilding<Cabin>(CabinName);
    internal static GameObject BerserkerTowerPrefab => _tower != null ? _tower : _tower = LoadBuilding<TowerKnight>(TowerName);

    internal static GameObject HermitPrefab
    {
        get
        {
            if (_hermit != null) return _hermit;
            _hermit = Resources.Load<GameObject>("Prefabs/Characters/Hermit Knight");
            if (_hermit != null) return _hermit;

            var managers = Managers.Inst;
            var holder = managers != null ? managers.holder : null;
            var hermits = holder != null ? holder.hermits : null;
            int index = (int)Hermit.HermitType.Knight;
            if (hermits == null || index >= hermits.Length) return null;
            var knight = hermits[index];
            return _hermit = knight != null ? knight.gameObject : null;
        }
    }

    internal static RuntimeAnimatorController HermitNorseAnimator
    {
        get
        {
            if (_animator != null) return _animator;
            var swapData = Resources.Load<BiomeSwapData>("Biome/SwapData/NorselandsSwapData");
            if (swapData == null)
            {
                var biome = Resources.Load<BiomeData>("Biome/NorselandsBiomeData");
                if (biome != null) swapData = biome.swapData;
            }
            var swaps = swapData != null ? swapData.animatorSwapPool : null;
            if (swaps == null) return null;

            RuntimeAnimatorController byOriginal = null;
            for (int i = 0; i < swaps.Count; i++)
            {
                var entry = swaps[i];
                if (entry == null) continue;
                var swap = entry.swap;
                if (swap == null) continue;
                if (string.Equals(swap.name, "hermit_knight_norselands", StringComparison.OrdinalIgnoreCase))
                    return _animator = swap;
                var original = entry.original;
                if (original != null && string.Equals(original.name, "hermit_knight", StringComparison.OrdinalIgnoreCase))
                    byOriginal = swap;
            }
            return _animator = byOriginal;
        }
    }

    internal static GameObject LeaderToolPrefab
    {
        get
        {
            if (_leaderTool != null) return _leaderTool;
            _leaderTool = Resources.Load<GameObject>("Prefabs/Objects/" + LeaderToolName);
            if (_leaderTool != null) return _leaderTool;

            var tower = BerserkerTowerPrefab;
            var knight = tower != null ? tower.GetComponent<TowerKnight>() : null;
            var shop = knight != null ? knight.shieldShopPrefab : null;
            var shield = shop != null ? shop.shieldPrefab : null;
            if (shield != null && shield.gameObject.name == LeaderToolName)
                _leaderTool = shield.gameObject;
            return _leaderTool;
        }
    }

    private static GameObject LoadBuilding<T>(string name) where T : Component
    {
        var prefab = Resources.Load<GameObject>(Buildings + "/norselands/" + name);
        if (prefab != null) return prefab;
        foreach (var item in Resources.LoadAll<T>(Buildings))
        {
            if (item != null && item.gameObject.name == name) return item.gameObject;
        }
        return null;
    }

    internal static bool IsLocalCampaignWorldAllowed()
    {
        var holder = BiomeHolder.Inst;
        var loaded = GlobalSaveData._loaded;
        return ModConfig.Enabled != null && ModConfig.Enabled.Value && holder != null
            && NorseBerserkerHermitLogic.IsEligibleBiome(holder.BiomeIndex, BiomeHolder.GreeceBiomeIndex)
            && !NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth
            && loaded != null && loaded.currentChallenge == 0;
    }

    internal static bool EnsureLeaderPools()
    {
        if (!IsLocalCampaignWorldAllowed()) return false;
        var toolPool = PatchRoles_Castle.EnsureBerserkerLeaderToolPool(LeaderToolPrefab);

        var managers = Managers.Inst;
        var holder = managers != null ? managers.holder : null;
        var tags = holder != null ? holder.tagCharacterPairs : null;
        if (tags != null)
        {
            if (tags.ContainsKey("BerserkerLeader")) PatchRoles_Castle.EnsurePoolForCharacter("BerserkerLeader");
            if (tags.ContainsKey("Berserker")) PatchRoles_Castle.EnsurePoolForCharacter("Berserker");
        }
        return toolPool != null;
    }

    internal static GameObject GetReadyTower()
    {
        var tower = BerserkerTowerPrefab;
        if (tower == null) return null;
        var knight = tower.GetComponent<TowerKnight>();
        var shop = knight != null ? knight.shieldShopPrefab : null;
        var shield = shop != null ? shop.shieldPrefab : null;
        if (shop == null || shop.gameObject.name != TowerShopName || shield == null
            || shield.gameObject != LeaderToolPrefab || BiomeData.GetAssetSwap(tower) != tower)
            return null;
        return EnsureLeaderPools() ? tower : null;
    }
}

internal static class NorseBerserkerHermitRegistry
{
    internal sealed class Instance
    {
        internal readonly Component Component;
        internal readonly GameObject GameObject;
        internal readonly IntPtr Pointer, ObjectPointer;
        internal readonly int InstanceId, ObjectId;
        internal readonly short NetId;
        internal GameObject Carrier;
        internal IntPtr CarrierPtr;

        internal Instance(Component component, short netId)
        {
            Component = component;
            GameObject = component.gameObject;
            Pointer = component.Pointer;
            ObjectPointer = GameObject.Pointer;
            InstanceId = component.GetInstanceID();
            ObjectId = GameObject.GetInstanceID();
            NetId = netId;
        }

        internal bool Matches(Component component)
            => component != null && component.Pointer == Pointer && component.GetInstanceID() == InstanceId
                && MatchesObject(component.gameObject);

        internal bool MatchesObject(GameObject go)
            => go != null && go.Pointer == ObjectPointer && go.GetInstanceID() == ObjectId;
    }

    // Retiring objects keep their identity until Unity runs their destruction callbacks.
    private static readonly Dictionary<IntPtr, Instance> Instances = new();

    internal static void Register(Component component, short netId = 0)
    {
        var entry = new Instance(component, netId);
        Instances[entry.ObjectPointer] = entry;
    }

    internal static Instance Find(Component component)
    {
        if (component == null) return null;
        var go = component.gameObject;
        return go != null && Instances.TryGetValue(go.Pointer, out var entry) && entry.Matches(component)
            ? entry : null;
    }

    internal static bool IsBerserkerHermit(Hermit hermit) => Find(hermit) != null;

    internal static void Forget(Hermit hermit)
    {
        var entry = Find(hermit);
        if (entry != null) Instances.Remove(entry.ObjectPointer);
    }

    internal static void RemoveDestroyed()
    {
        var destroyed = new List<IntPtr>();
        foreach (var pair in Instances)
        {
            if (pair.Value.Component == null) destroyed.Add(pair.Key);
        }
        foreach (var pointer in destroyed) Instances.Remove(pointer);
    }

    internal static short AllocateNetId()
    {
        var postbox = NetworkPostbox.Instance;
        var dynamic = postbox != null ? postbox.DynamicObjects : null;
        var semiStatic = postbox != null ? postbox.SemiStaticObjects : null;
        for (short id = 890; id >= 700; id--)
        {
            if ((dynamic != null && dynamic.ContainsKey(id)) || (semiStatic != null && semiStatic.ContainsKey(id)))
                continue;

            bool reserved = false;
            foreach (var entry in Instances.Values)
            {
                if (entry.NetId != id || entry.Component == null) continue;
                reserved = true;
                break;
            }
            if (!reserved) return id;
        }
        return 0;
    }
}

internal static class NorseBerserkerHermitRuntime
{
    private sealed class Scene
    {
        internal CampaignSaveData Save;
        internal NorseBerserkerCampaignRecord Record;
        internal Transform Layer;
        internal Kingdom Kingdom;
        internal int Land, Biome, SceneHandle;
        internal Cabin Cabin;
        internal Hermit Hermit;
    }

    private static Scene _scene;
    private static readonly HashSet<string> Logged = new();

    private static bool WorldAllowed() => NorseBerserkerAssets.IsLocalCampaignWorldAllowed();

    private static UIMapIcon _berserkerMapIcon;

    internal static void WireMapIcons()
    {
        MapMountIcons.CanShowLand13BerserkerHermitIcon = IsGreeceMapIconAllowed;
        MapMountIcons.ResolveLand13BerserkerHermitIcon = ResolveNorseBerserkerMapIcon;
        MapMountIcons.RepaintLand13BerserkerHermitIcon = RepaintNorseBerserkerMapIcon;
    }

#if ANDROID
    internal static void ClearMapIcons()
    {
        MapMountIcons.CanShowLand13BerserkerHermitIcon = null;
        MapMountIcons.ResolveLand13BerserkerHermitIcon = null;
        MapMountIcons.RepaintLand13BerserkerHermitIcon = null;
        _berserkerMapIcon = null;
    }
#endif

    private static bool IsGreeceMapIconAllowed()
    {
        var holder = BiomeHolder.Inst;
        var loaded = GlobalSaveData._loaded;
        return ModConfig.Enabled != null && ModConfig.Enabled.Value && holder != null
            && holder.BiomeIndex == 5 && holder.BiomeIndex == BiomeHolder.GreeceBiomeIndex
            && !NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth
            && loaded != null && loaded.currentChallenge == 0;
    }

#if KTC_GAME_248 || KTC_GAME_250
    internal static bool CanShowEgyptMapIcon()
        => ExtensionIslandRuntime.TryScope(out var campaign)
            && campaign.BiomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex
            && NorseBerserkerHermitPersistence.TryGetCurrentLiveRecord(out var record, out _, out _)
            && NorseBerserkerHermitLogic.CanShowEgyptCabinIcon(record, CrossWorldMountRuntime.GrantEnabled());
#endif

    private static UIMapIcon ResolveNorseBerserkerMapIcon()
    {
        if (IsBerserkerMapIconSource(_berserkerMapIcon) && _berserkerMapIcon.gameObject != null) return _berserkerMapIcon;
        var campaign = Resources.Load<CampaignData>("data/campaigndata_norselands");
        var prefabs = campaign != null ? campaign.mapLandPrefabs : null;
        if (prefabs == null) return null;
        foreach (var prefab in prefabs)
        {
            if (prefab == null) continue;
            foreach (var icon in prefab.GetComponentsInChildren<UIMapIcon>(true))
            {
                if (IsBerserkerMapIconSource(icon)) return _berserkerMapIcon = icon;
            }
            foreach (var host in prefab.GetComponentsInChildren<UIDynamicMapIcon>(true))
            {
                if (host == null || host._mapIcons == null) continue;
                foreach (var icon in host._mapIcons)
                {
                    if (IsBerserkerMapIconSource(icon)) return _berserkerMapIcon = icon;
                }
            }
        }
        return null;
    }

    private static bool IsBerserkerMapIconSource(UIMapIcon icon)
        => icon != null && (int)icon.iconType == 2 && icon.typeSelection == 4
            && icon.sprites != null && icon.sprites.Length >= 2 && icon.sprites[0] != null && icon.sprites[1] != null;

    private static bool IsCurrentReign(CampaignSaveData.ReignInfo reign, CampaignSaveData campaign)
    {
#if MONO
        if (campaign == null) return false;
#else
        if (reign == null || campaign == null) return false;
#endif
        var currentReign = campaign.currentReign;
#if !MONO
        if (currentReign == null) return false;
#endif
        if (reign.landData != null && currentReign.landData != null)
            return reign.landData.Pointer == currentReign.landData.Pointer;
        return reign.hermitStatuses != null && currentReign.hermitStatuses != null
            && reign.hermitStatuses.Pointer == currentReign.hermitStatuses.Pointer;
    }

    private static void RepaintNorseBerserkerMapIcon(UIMapIcon icon, CampaignSaveData.ReignInfo reign, int landIndex)
    {
        if (icon == null || icon.icon == null || icon.sprites == null || icon.sprites.Length < 2) return;
        bool allowed = IsGreeceMapIconAllowed();
#if KTC_GAME_248 || KTC_GAME_250
        allowed |= landIndex == MountIslandSplitPolicy.EgyptPrimaryLand && CanShowEgyptMapIcon();
#endif
        bool unlocked = allowed && IsCurrentReign(reign, CampaignSaveData.current)
            && NorseBerserkerHermitPersistence.TryReadCurrentCampaignPosition(out var position)
            && NorseBerserkerHermitLogic.IsUnlockedForMapIcon(position);
        Sprite target = unlocked ? icon.sprites[0] : icon.sprites[1];
        if (target == null) return;
        icon.icon.sprite = target;
#if KTC_GAME_248 || KTC_GAME_250
        if (landIndex == MountIslandSplitPolicy.EgyptPrimaryLand
            && ExtensionIslandRuntime.CurrentBiomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex
            && icon.GetComponent<RectTransform>() is RectTransform rect)
            rect.sizeDelta = new Vector2(target.rect.width, target.rect.height);
#endif
    }

    internal static void OnApplyToScene(CampaignSaveData save)
    {
        WireMapIcons();
        PatchRoles_PetGuard.IgnoreNativeHermitFilter = NorseBerserkerHermitRegistry.IsBerserkerHermit;
        PatchRoles_PetGuard.TryRecallExtraHermits = TryRecallStolenHermit;
        NorseBerserkerHermitPersistence.OnBeforeIslandSave = SampleHermitPosition;

        NorseBerserkerHermitRegistry.RemoveDestroyed();
        var managers = Managers.Inst;
        var world = managers != null ? managers.world : null;
        var layer = world != null ? world.gameLayer : null;
        var kingdom = managers != null ? managers.kingdom : null;
        var current = CampaignSaveData.current;
        if (save == null || current == null || save.Pointer != current.Pointer || layer == null || kingdom == null
            || !WorldAllowed() || !NorseBerserkerHermitPersistence.TryGetCurrentLiveRecord(out var record, out int land, out int biome)
            || !NorseBerserkerHermitLogic.IsEligibleBiome(biome, BiomeHolder.GreeceBiomeIndex) || land < 0)
        {
            RetireScene();
            return;
        }

        int sceneHandle = (int)layer.gameObject.scene.handle;
        bool resetAtReignChange = record.LastReign >= 0 && save.reign > record.LastReign
            && record.Position != NorseBerserkerHermitPosition.GemLocked;
        if (_scene == null || _scene.Save.Pointer != save.Pointer || _scene.Record != record || _scene.Land != land
            || _scene.Biome != biome || _scene.Layer == null || _scene.Layer.Pointer != layer.Pointer
            || _scene.SceneHandle != sceneHandle || _scene.Kingdom == null || _scene.Kingdom.Pointer != kingdom.Pointer
            || resetAtReignChange)
        {
            RetireScene();
            _scene = new Scene { Save = save, Record = record, Layer = layer, Kingdom = kingdom, Land = land, Biome = biome, SceneHandle = sceneHandle };
        }

        var scene = _scene;
        NorseBerserkerAssets.EnsureLeaderPools();
        NorseBerserkerHermitLogic.ApplyReignAdvance(record, save.reign);
        if (record.Position == NorseBerserkerHermitPosition.PickedUp && !HasLiveHermit(scene))
        {
            // The saved Greed cannot carry the mod instance after a scene reload.
            MarkStolen(scene, record.PreferredPlayer, record.HermitLand);
        }
        bool firstCabin = record.CabinLand < 0
            && NorseBerserkerHermitLogic.ShouldPlaceCabinOnLand(biome, BiomeHolder.GreeceBiomeIndex, land);
#if KTC_GAME_248 || KTC_GAME_250
        if (biome == MountIslandSplitPolicy.EgyptBiomeIndex)
        {
            firstCabin = record.CabinLand < 0
                && NorseBerserkerHermitLogic.ShouldPlaceFirstEgyptCabin(land, CrossWorldMountRuntime.GrantEnabled());
            if (scene.Cabin == null && record.CabinLand == land && record.HasCabinX
                && NorseBerserkerAssets.CabinPrefab != null)
                scene.Cabin = SpawnCabin(scene, record.CabinX);
        }
#endif
        if (scene.Cabin == null
            && (firstCabin || NorseBerserkerHermitLogic.IsCabinOnLand(record, biome, BiomeHolder.GreeceBiomeIndex, land))
            && NorseBerserkerAssets.CabinPrefab != null
            && TryBuildPlacementInput(layer, kingdom, land, sceneHandle, null, 0, out var input))
        {
            float groundMin = input.MinPlayableX, groundMax = input.MaxPlayableX;
            bool savedInBounds = record.CabinLand == land && record.HasCabinX
                && NorseBerserkerHermitLogic.IsValidCabinX(record.CabinX, groundMin, groundMax);
            float cabinSpawnX = record.CabinX;
            bool canSpawn = savedInBounds; // Keep an in-bounds saved cabin if no new site fits.
            if ((!savedInBounds || !NorseBerserkerCabinPlacementPlanner.HasSavedCabinClearance(input, cabinSpawnX))
                && NorseBerserkerCabinPlacementPlanner.TryRelocateCabin(input, record, land, out float repairedX))
            {
                cabinSpawnX = repairedX;
                canSpawn = true;
            }
            if (canSpawn)
            {
                scene.Cabin = SpawnCabin(scene, cabinSpawnX);
                if (scene.Cabin != null && firstCabin)
                {
                    record.CabinLand = land;
                    record.CabinX = cabinSpawnX;
                    record.HasCabinX = true;
                }
            }
        }

        if (HasLiveHermit(scene) || !NorseBerserkerHermitLogic.ShouldSpawnHermitOnLoad(record, land, out bool mount))
            return;
        var player = record.PreferredPlayer == 1 && kingdom.playerTwo != null ? kingdom.playerTwo : kingdom.playerOne;
        float nearPlayer = player != null ? LocalX(scene, player.transform) : CampfireX(scene) + 2f;
        float spawnX = !mount && record.HasHermitX ? record.HermitX : nearPlayer;
        if (!TrySpawnHermit(scene, ref spawnX)) return;
        if (!mount) return;

        if (player != null && player.passenger == null)
        {
            player.PickUpPassenger(scene.Hermit, false);
            if (NorseBerserkerHermitRegistry.IsBerserkerHermit(player.passenger)) return;
        }
        NorseBerserkerHermitLogic.ApplyCabinPaid(record, land, spawnX);
    }

    private static void RetireScene()
    {
        var previous = _scene;
        _scene = null;
        if (previous == null) return;
        if (previous.Cabin != null) Object.Destroy(previous.Cabin.gameObject);
        if (previous.Hermit == null) return;
        try
        {
            // A reused Player can still reference the retiring actor until Unity destroys it.
            if (previous.Kingdom == null || NetworkBigBoss.IsOnline || !NetworkBigBoss.HasWorldAuth) return;
            var one = previous.Kingdom.playerOne;
            var two = previous.Kingdom.playerTwo;
            if (one != null && one.passenger == previous.Hermit) one.DumpPassenger(false);
            if (two != null && two.passenger == previous.Hermit) two.DumpPassenger(false);
        }
        catch (Exception error) { NoteOnce("retire-passenger", error.Message); }
        finally
        {
            if (previous.Hermit != null) Object.Destroy(previous.Hermit.gameObject);
        }
    }

    private static bool TryCurrentScene(out Scene scene)
    {
        scene = _scene;
        if (scene == null || !WorldAllowed() || scene.Layer == null || scene.Kingdom == null) return false;
        var current = CampaignSaveData.current;
        var managers = Managers.Inst;
        var world = managers != null ? managers.world : null;
        var layer = world != null ? world.gameLayer : null;
        var kingdom = managers != null ? managers.kingdom : null;
        return current != null && current.Pointer == scene.Save.Pointer && layer != null
            && layer.Pointer == scene.Layer.Pointer && (int)layer.gameObject.scene.handle == scene.SceneHandle
            && kingdom != null && kingdom.Pointer == scene.Kingdom.Pointer
            && NorseBerserkerHermitPersistence.TryGetCurrentLiveRecord(out var record, out _, out _)
            && record == scene.Record;
    }

    private static bool HasLiveHermit(Scene scene)
        => NorseBerserkerHermitRegistry.IsBerserkerHermit(scene.Hermit)
            && scene.Hermit.gameObject.activeInHierarchy && (int)scene.Hermit.gameObject.scene.handle == scene.SceneHandle;

    private static float LocalX(Scene scene, Transform transform) => LocalX(scene.Layer, transform);

    private static float LocalX(Transform layer, Transform transform) => layer.InverseTransformPoint(transform.position).x;

    private static float CampfireX(Scene scene) => CampfireX(scene.Layer, scene.Kingdom);

    private static float CampfireX(Transform layer, Kingdom kingdom)
    {
        var position = layer.position;
        position.x = kingdom.campfirePosition;
        return layer.InverseTransformPoint(position).x;
    }

    private static bool TryBounds(Transform layer, int sceneHandle, out float min, out float max)
    {
        min = max = 0f;
        var ground = World.GroundCollider;
        if (ground == null || !ground.enabled || (int)ground.gameObject.scene.handle != sceneHandle)
            return false;
        var bounds = ground.bounds;
        float a = layer.InverseTransformPoint(bounds.min).x;
        float b = layer.InverseTransformPoint(bounds.max).x;
        min = Math.Min(a, b);
        max = Math.Max(a, b);
        return float.IsFinite(min) && float.IsFinite(max) && max - min > 2f;
    }

    private static bool TryGroundTopY(Transform layer, int sceneHandle, out float topY)
    {
        topY = 0f;
        var ground = World.GroundCollider;
        if (ground == null || !ground.enabled || (int)ground.gameObject.scene.handle != sceneHandle)
            return false;
        topY = layer.InverseTransformPoint(ground.bounds.max).y;
        return float.IsFinite(topY);
    }

    internal static bool TrySelectForestCabinX(Transform layer, Kingdom kingdom, int land, int sceneHandle, out float chosenX)
        => TrySelectForestCabinX(layer, kingdom, land, sceneHandle, out chosenX, null, 0);

    internal static bool TrySelectForestCabinX(Transform layer, Kingdom kingdom, int land, int sceneHandle,
        out float chosenX, IReadOnlyList<PlacementObstacle> extraObstacles, int seedOffset)
    {
        chosenX = 0f;
        return TryBuildPlacementInput(layer, kingdom, land, sceneHandle, extraObstacles, seedOffset, out var input)
            && NorseBerserkerCabinPlacementPlanner.TrySelectCabinX(input, out chosenX);
    }

    private static bool TryBuildPlacementInput(Transform layer, Kingdom kingdom, int land, int sceneHandle,
        IReadOnlyList<PlacementObstacle> extraObstacles, int seedOffset, out CabinPlacementInput input)
    {
        input = default;
        if (!TryBounds(layer, sceneHandle, out float min, out float max)) return false;

        var obstacles = new List<PlacementObstacle>();
        var seen = new HashSet<int>();
        CollectMountAreaLandmarks(layer, seen, obstacles);
        var portals = new List<float>();
        foreach (var portal in layer.GetComponentsInChildren<Portal>())
        {
            if (portal == null) continue;
            float x = LocalX(layer, portal.transform);
            if (float.IsFinite(x)) portals.Add(x);
            AddObstacle(layer, portal, seen, obstacles);
        }
        Collect<Cabin>(layer, seen, obstacles);
        Collect<Farmhouse>(layer, seen, obstacles);
        Collect<BeggarCamp>(layer, seen, obstacles);
        Collect<SteedSpawn>(layer, seen, obstacles);
        Collect<Statue>(layer, seen, obstacles);
        Collect<Boat>(layer, seen, obstacles);
        Collect<Wharf>(layer, seen, obstacles);
        Collect<Wall>(layer, seen, obstacles);
        Collect<Tower>(layer, seen, obstacles);
        Collect<WorkableBuilding>(layer, seen, obstacles);
        Collect<PayableShop>(layer, seen, obstacles);
        Collect<PayableGemChest>(layer, seen, obstacles);
        Collect<Merchant>(layer, seen, obstacles);
        CollectOtherPayables(layer, seen, obstacles);
        if (extraObstacles != null) obstacles.AddRange(extraObstacles);

        float campfire = CampfireX(layer, kingdom);
        float left = campfire, right = campfire;
        foreach (var wall in layer.GetComponentsInChildren<Wall>())
        {
            if (wall == null || !NorseBerserkerCabinPlacementPlanner.IsBuiltWallForExtent(
                wall.level, wall.isIntact, wall.destructionHandled, wall.gameObject.name)) continue;
            float x = LocalX(layer, wall.transform);
            left = Math.Min(left, x);
            right = Math.Max(right, x);
        }

        var trees = new List<float>();
        foreach (var tree in layer.GetComponentsInChildren<PayableTree>())
        {
            if (tree != null) trees.Add(LocalX(layer, tree.transform));
        }

        var nativeCabin = kingdom.cabin;
        bool hasNativeCabin = nativeCabin != null && nativeCabin.transform.IsChildOf(layer);
        float nativeX = hasNativeCabin ? LocalX(layer, nativeCabin.transform) : 0f;
        input = new CabinPlacementInput(campfire, min, max, left, right, hasNativeCabin, nativeX, obstacles, trees, land + seedOffset, portals);
        return true;
    }

    private static void CollectMountAreaLandmarks(Transform layer, HashSet<int> seen, List<PlacementObstacle> obstacles)
    {
        foreach (var persistent in layer.GetComponentsInChildren<Persistent>())
        {
            if (persistent == null || !NorseBerserkerCabinPlacementPlanner.IsMountAreaLandmarkPath(persistent.path)) continue;
            float centerX = LocalX(layer, persistent.transform);
            if (!float.IsFinite(centerX) || !seen.Add(persistent.gameObject.GetInstanceID())) continue;

            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var collider in persistent.GetComponentsInChildren<Collider2D>())
            {
                if (collider != null && collider.enabled && !collider.isTrigger)
                    ExpandLocalBoundsX(layer, collider.bounds, ref min, ref max);
            }
            foreach (var renderer in persistent.GetComponentsInChildren<SpriteRenderer>())
            {
                if (renderer != null && renderer.enabled && renderer.sprite != null)
                    ExpandLocalBoundsX(layer, renderer.bounds, ref min, ref max);
            }
            obstacles.Add(NorseBerserkerCabinPlacementPlanner.BuildMountAreaObstacle(centerX, min < max, min, max));
        }
    }

    private static void ExpandLocalBoundsX(Transform layer, Bounds bounds, ref float min, ref float max)
    {
        Vector3 center = bounds.center;
        float centerX = layer.InverseTransformPoint(center).x;
        Vector3 extents = bounds.extents;
        // Android strips InverseTransformVector. Use each axis endpoint relative to the center.
        float halfWidth = Math.Abs(layer.InverseTransformPoint(center + new Vector3(extents.x, 0f, 0f)).x - centerX)
            + Math.Abs(layer.InverseTransformPoint(center + new Vector3(0f, extents.y, 0f)).x - centerX)
            + Math.Abs(layer.InverseTransformPoint(center + new Vector3(0f, 0f, extents.z)).x - centerX);
        float left = centerX - halfWidth, right = centerX + halfWidth;
        if (!float.IsFinite(left) || !float.IsFinite(right)) return;
        min = Math.Min(min, left);
        max = Math.Max(max, right);
    }

    private static void CollectOtherPayables(Transform layer, HashSet<int> seen, List<PlacementObstacle> obstacles)
    {
        foreach (var payable in layer.GetComponentsInChildren<Payable>())
        {
            if (payable == null || payable.TryCast<PayableTree>() != null || payable.TryCast<PayableBush>() != null
                || payable.TryCast<Hermit>() != null || payable.TryCast<Steed>() != null
                || payable.TryCast<PayablePlayer>() != null || payable.TryCast<Bomb>() != null
                || NorseBerserkerHermitRegistry.Find(payable) != null)
                continue;
            AddObstacle(layer, payable, seen, obstacles);
        }
    }

    private static void Collect<T>(Transform layer, HashSet<int> seen, List<PlacementObstacle> obstacles) where T : Component
    {
        foreach (var component in layer.GetComponentsInChildren<T>())
        {
            if (typeof(T) == typeof(Cabin) && NorseBerserkerHermitRegistry.Find(component) != null) continue;
            AddObstacle(layer, component, seen, obstacles);
        }
    }

    private static void AddObstacle(Transform layer, Component component, HashSet<int> seen, List<PlacementObstacle> obstacles)
    {
        if (component == null || !seen.Add(component.gameObject.GetInstanceID())) return;
        float min = layer.InverseTransformPoint(component.transform.position).x;
        float max = min;
        foreach (var collider in component.GetComponentsInChildren<Collider2D>())
        {
            if (collider == null || !collider.enabled || collider.isTrigger) continue;
            var bounds = collider.bounds;
            float a = layer.InverseTransformPoint(bounds.min).x;
            float b = layer.InverseTransformPoint(bounds.max).x;
            min = Math.Min(min, Math.Min(a, b));
            max = Math.Max(max, Math.Max(a, b));
        }
        obstacles.Add(new PlacementObstacle(min, max));
    }

    private static T Spawn<T>(GameObject prefab, Scene scene, Vector3 localPosition, string name,
        Action<T> prepare) where T : Component
    {
        if (prefab == null)
        {
            NoteOnce(name, "Missing prefab for " + name);
            return null;
        }

        var tempParent = new GameObject("KEM_NorseBerserkerSpawnTemp");
        GameObject go = null;
        try
        {
            tempParent.SetActive(false);
            go = Object.Instantiate(prefab, scene.Layer.TransformPoint(localPosition), Quaternion.identity, tempParent.transform);
            if (go == null) return null;
            go.SetActive(false);
            go.name = name;
            var component = go.GetComponent<T>();
            var persistent = go.GetComponent<Persistent>();
            if (component == null || persistent == null)
                throw new InvalidOperationException("Missing native components on " + name);

            foreach (var item in go.GetComponentsInChildren<Persistent>(true))
            {
                if (item == null) continue;
                item.persistObject = false;
                item.persistInactive = false;
                item._persistInstance = false;
            }
            prepare(component);

            go.transform.SetParent(scene.Layer, true);
            go.transform.localPosition = localPosition;
            go.SetActive(true);
            return component;
        }
        catch (Exception)
        {
            if (go != null) Object.Destroy(go);
            throw;
        }
        finally
        {
            Object.Destroy(tempParent);
        }
    }

    private static Cabin SpawnCabin(Scene scene, float x)
        => Spawn<Cabin>(NorseBerserkerAssets.CabinPrefab, scene, new Vector3(x, 0f, 1.4f), "KEM_NorseBerserkerCabin", cabin =>
        {
            NorseBerserkerHermitRegistry.Register(cabin);
            if (NorseBerserkerHermitLogic.ShouldUsePostLossCoinCost(scene.Record)) cabin.SetCostToPostLoss();
        });

    private static bool TrySpawnHermit(Scene scene, ref float x)
    {
        if (HasLiveHermit(scene) || !float.IsFinite(x)) return false;
        if (scene.Hermit != null)
        {
            Object.Destroy(scene.Hermit.gameObject);
            scene.Hermit = null;
        }
        if (TryBounds(scene.Layer, scene.SceneHandle, out float min, out float max)) x = Math.Clamp(x, min + 1f, max - 1f);

        var controller = NorseBerserkerAssets.HermitNorseAnimator;
        short netId = NorseBerserkerHermitRegistry.AllocateNetId();
        if (controller == null || netId == 0)
        {
            NoteOnce("hermit-spawn", "Missing Norse animator or available Hermit network ID");
            return false;
        }

        var prefab = NorseBerserkerAssets.HermitPrefab;
        var prefabTransform = prefab != null ? prefab.transform : null;
        Vector3 prefabPosition = prefabTransform != null ? prefabTransform.localPosition : default;
        bool hasGroundTop = TryGroundTopY(scene.Layer, scene.SceneHandle, out float groundTop);
        NorseBerserkerHermitLogic.ComputeHermitSpawnHeightAndDepth(hasGroundTop, groundTop,
            prefabPosition.y, prefabPosition.z, out float spawnY, out float spawnZ);

        scene.Hermit = Spawn<Hermit>(prefab, scene, new Vector3(x, spawnY, spawnZ),
            "KEM_NorseBerserkerHermit", hermit =>
            {
                var animator = hermit.animator;
                if (animator == null) animator = hermit.GetComponentInChildren<Animator>(true);
                if (animator == null) throw new InvalidOperationException("Missing animator on Knight Hermit prefab");
                animator.runtimeAnimatorController = controller;
                foreach (var swapper in hermit.GetComponentsInChildren<BiomeAnimationSwapper>(true))
                {
                    if (swapper != null) swapper.enabled = false;
                }
                NorseBerserkerHermitRegistry.Register(hermit, netId);
            });
        return scene.Hermit != null;
    }

    private static bool CanPayCabin(Cabin cabin)
        => TryCurrentScene(out var scene) && scene.Cabin != null && scene.Cabin.Pointer == cabin.Pointer
            && NorseBerserkerHermitLogic.CanPayCabin(scene.Record, scene.Biome, BiomeHolder.GreeceBiomeIndex, scene.Land, HasLiveHermit(scene))
            && NorseBerserkerAssets.HermitPrefab != null && NorseBerserkerAssets.HermitNorseAnimator != null
            && NorseBerserkerHermitRegistry.AllocateNetId() != 0;

    private static void PayCabin(Cabin cabin)
    {
        if (!CanPayCabin(cabin)) return;
        var scene = _scene;
        var player = cabin._interactingPlayer;
        if (player == null) player = cabin.PlayerSelecting;
        float cabinX = LocalX(scene, cabin.transform);
        float sign = player != null && LocalX(scene, player.transform) < cabinX ? -1f : 1f;
        float x = cabinX + NorseBerserkerHermitLogic.CabinDoorExitOffsetX * sign;
        if (!TrySpawnHermit(scene, ref x)) return;

        NorseBerserkerHermitLogic.ApplyCabinPaid(scene.Record, scene.Land, x);
        cabin.SetCostToPostLoss();
        if (scene.Kingdom.playerOne != null) cabin.Deselect(scene.Kingdom.playerOne);
        if (scene.Kingdom.playerTwo != null) cabin.Deselect(scene.Kingdom.playerTwo);
    }

    private static void SampleHermitPosition()
    {
        if (!TryCurrentScene(out var scene) || !HasLiveHermit(scene)) return;
        if (IsRidingOrAboard(scene, scene.Kingdom.boat, out int player))
        {
            NorseBerserkerHermitLogic.ApplyBoatDeparture(scene.Record, true, player);
            return;
        }
        if (scene.Record.Position != NorseBerserkerHermitPosition.Roaming || scene.Record.HermitLand != scene.Land) return;
        float x = LocalX(scene, scene.Hermit.transform);
        if (!float.IsFinite(x)) return;
        scene.Record.HermitX = x;
        scene.Record.HasHermitX = true;
    }

    private static bool TryHandleGreedSteal(CampaignSaveData save, int player, int land)
    {
        if (!TryCurrentScene(out var scene) || save == null || save.Pointer != scene.Save.Pointer
            || scene.Record.Position != NorseBerserkerHermitPosition.PickedUp) return false;

        var native = save.GetHermitStatus(Hermit.HermitType.Knight);
        if (native.position == Hermit.HermitPosition.PickedUp && HasLiveHermit(scene))
        {
            var entry = NorseBerserkerHermitRegistry.Find(scene.Hermit);
            var droppable = scene.Hermit.droppable;
            var thief = droppable != null ? droppable._thiefRef : null;
            if ((thief != null && thief.activeInHierarchy)
                || (entry.Carrier != null && entry.Carrier.Pointer == entry.CarrierPtr && entry.Carrier.activeInHierarchy))
                return false;
        }

        MarkStolen(scene, player, land);
        return true;
    }

    private static void MarkStolen(Scene scene, int player, int land)
    {
        NorseBerserkerHermitLogic.ApplyNativeStatusTransition(scene.Record, (int)Hermit.HermitPosition.Stolen,
            player, land, scene.Land);
        if (scene.Cabin != null) scene.Cabin.SetCostToPostLoss();
    }

    private static void RecoverAtPortal(BombablePortal portal)
    {
        if (portal == null || !TryCurrentScene(out var scene)
            || scene.Record.Position != NorseBerserkerHermitPosition.Stolen || scene.Record.HermitLand != scene.Land
            || !portal.transform.IsChildOf(scene.Layer) || HasLiveHermit(scene)) return;
        float x = LocalX(scene, portal.transform);
        if (TrySpawnHermit(scene, ref x)) NorseBerserkerHermitLogic.ApplyStolenRecovery(scene.Record, scene.Land, x);
    }

    private static bool TryRecallStolenHermit(CampaignSaveData save, Kingdom kingdom)
    {
        if (!TryCurrentScene(out var scene) || save == null || save.Pointer != scene.Save.Pointer
            || kingdom == null || kingdom.Pointer != scene.Kingdom.Pointer
            || scene.Record.Position != NorseBerserkerHermitPosition.Stolen) return true;

        var player = kingdom.playerOne;
        if (player == null || HasLiveHermit(scene)) return false;
        float x = LocalX(scene, player.transform);
        if (!TrySpawnHermit(scene, ref x)) return false;
        NorseBerserkerHermitLogic.ApplyStolenRecovery(scene.Record, scene.Land, x);
        return true;
    }

    private static void BoatDeparture(Boat boat)
    {
        if (boat == null || !TryCurrentScene(out var scene)) return;
        var record = scene.Record;
        bool ridingOrAboard = IsRidingOrAboard(scene, boat, out int player);
        NorseBerserkerHermitLogic.ApplyBoatDeparture(record,
            ridingOrAboard || record.Position == NorseBerserkerHermitPosition.Passenger, player);
    }

    private static bool IsRidingOrAboard(Scene scene, Boat boat, out int player)
    {
        player = scene.Record.PreferredPlayer;
        var hermit = scene.Hermit;
        if (hermit == null) return false;

        var one = scene.Kingdom.playerOne;
        var two = scene.Kingdom.playerTwo;
        bool ridingOne = one != null && one.passenger == hermit;
        bool ridingTwo = two != null && two.passenger == hermit;
        player = ridingTwo ? 1 : ridingOne ? 0 : player;
        var passengers = boat != null ? boat.incomingHermits : null;
        bool aboard = boat != null && (hermit.OnBoat || hermit.transform.IsChildOf(boat.transform)
            || (passengers != null && passengers.Contains(hermit)));
        return ridingOne || ridingTwo || aboard;
    }

    private static void NoteOnce(string eventName, string message)
    {
        if (Logged.Add(eventName))
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[Norse Berserker Hermit] " + message);
    }

    private static bool PushStatusScope(bool redirect)
    {
        StatusRedirectScope.Push(redirect);
        return true;
    }

    [HarmonyPatch(typeof(PoolManager), "InitPools")]
    private static class PoolInitPatch
    {
        private static void Postfix()
        {
            WireMapIcons();
            try { NorseBerserkerAssets.EnsureLeaderPools(); }
            catch (Exception error) { NoteOnce("init-pools", error.Message); }
        }
    }

    [HarmonyPatch(typeof(Holder), nameof(Holder.InitializeTagCharacterPairs))]
    private static class HolderInitPatch
    {
        private static void Postfix()
        {
            WireMapIcons();
            try { NorseBerserkerAssets.EnsureLeaderPools(); }
            catch (Exception error) { NoteOnce("holder-init", error.Message); }
        }
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.ApplyToScene))]
    private static class ApplyToScenePatch
    {
        private static void Postfix(CampaignSaveData __instance)
        {
            try { OnApplyToScene(__instance); }
            catch (Exception error) { NoteOnce("apply", error.Message); }
        }
    }

    [HarmonyPatch(typeof(Hermit), "GetNetworkIDFromTag")]
    private static class NetworkIdPatch
    {
        private static void Postfix(Hermit __instance, ref short __result)
        {
            var entry = NorseBerserkerHermitRegistry.Find(__instance);
            if (entry != null) __result = entry.NetId;
        }
    }

    [HarmonyPatch(typeof(Hermit), nameof(Hermit.OnDestroy))]
    private static class HermitDestroyPatch
    {
        private static void Postfix(Hermit __instance) => NorseBerserkerHermitRegistry.Forget(__instance);
    }

    [HarmonyPatch(typeof(BiomeAnimationSwapper), "OnEnable")]
    private static class AnimationPatch
    {
        private static bool Prefix(BiomeAnimationSwapper __instance)
        {
            if (__instance == null
                || !NorseBerserkerHermitRegistry.IsBerserkerHermit(__instance.GetComponentInParent<Hermit>())) return true;
            var controller = NorseBerserkerAssets.HermitNorseAnimator;
            var anim = __instance._animator;
            if (anim == null)
            {
                anim = __instance.GetComponent<Animator>();
                if (anim != null) __instance._animator = anim;
            }
            if (controller != null && anim != null)
            {
                anim.runtimeAnimatorController = controller;
                var managers = Managers.Inst;
                var game = managers != null ? managers.game : null;
                if (game != null && game.InPlayableState) Util.AnimatorForceUpdate(anim);
            }
            return false;
        }
    }

    [HarmonyPatch]
    private static class CabinLifecyclePatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Cabin), "OnEnable");
            yield return AccessTools.DeclaredMethod(typeof(Cabin), "OnDisable");
        }

        private sealed class Snapshot
        {
            internal Kingdom Kingdom;
            internal Cabin NativeCabin;
        }

        private static void Prefix(Cabin __instance, out Snapshot __state)
        {
            __state = null;
            if (NorseBerserkerHermitRegistry.Find(__instance) == null) return;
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
            if (NorseBerserkerHermitRegistry.Find(__instance) == null) return true;
            __result = CanPayCabin(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(Cabin), nameof(Cabin.Pay))]
    private static class CabinPayPatch
    {
        private static bool Prefix(Cabin __instance)
        {
            if (NorseBerserkerHermitRegistry.Find(__instance) == null) return true;
            try { PayCabin(__instance); }
            catch (Exception error) { NoteOnce("pay-cabin", error.Message); }
            return false;
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.PickUpPassenger))]
    private static class PickUpPassengerPatch
    {
        private static void Prefix(Hermit __0, out bool __state)
            => __state = PushStatusScope(NorseBerserkerHermitRegistry.IsBerserkerHermit(__0));

        private static void Finalizer(bool __state) { if (__state) StatusRedirectScope.Pop(); }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.DumpPassenger))]
    private static class DumpPassengerPatch
    {
        private static void Prefix(Player __instance, out bool __state)
            => __state = PushStatusScope(NorseBerserkerHermitRegistry.IsBerserkerHermit(__instance != null ? __instance.passenger : null));

        private static void Finalizer(bool __state) { if (__state) StatusRedirectScope.Pop(); }
    }

    [HarmonyPatch(typeof(Hermit), "OnPickedUp")]
    private static class PickedUpPatch
    {
        private static void Prefix(Hermit __instance, Droppable __0, out bool __state)
        {
            var entry = NorseBerserkerHermitRegistry.Find(__instance);
            if (entry != null)
            {
                // OnPickedUp receives the carried Droppable. Its thief field identifies the Greed.
                entry.Carrier = __0 != null ? __0._thiefRef : null;
                entry.CarrierPtr = entry.Carrier != null ? entry.Carrier.Pointer : IntPtr.Zero;
            }
            __state = PushStatusScope(entry != null);
        }

        private static void Finalizer(bool __state) { if (__state) StatusRedirectScope.Pop(); }
    }

    [HarmonyPatch(typeof(Hermit), "OnDropped")]
    private static class DroppedPatch
    {
        private static void Prefix(Hermit __instance, out bool __state)
        {
            var entry = NorseBerserkerHermitRegistry.Find(__instance);
            if (entry != null)
            {
                entry.Carrier = null;
                entry.CarrierPtr = IntPtr.Zero;
            }
            __state = PushStatusScope(entry != null);
        }

        private static void Finalizer(bool __state) { if (__state) StatusRedirectScope.Pop(); }
    }

    [HarmonyPatch]
    private static class HermitBoatPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Hermit), "ShouldGetOnBoat");
            yield return AccessTools.DeclaredMethod(typeof(Hermit), nameof(Hermit.OnBoatReady));
        }

        private static void Prefix(Hermit __instance, out bool __state)
            => __state = PushStatusScope(NorseBerserkerHermitRegistry.IsBerserkerHermit(__instance));

        private static void Finalizer(bool __state) { if (__state) StatusRedirectScope.Pop(); }
    }

    [HarmonyPatch]
    private static class GreedDespawnPatch
    {
#if MONO
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Troll), "DespawnRoutine");
            yield return MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Lurker), "DespawnRoutine");
            yield return MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(AnubisWarriorEnemy), "DespawnRoutine");
        }
#else
        private static readonly Dictionary<Type, MethodInfo> OwnerGetters = new();

        private static IEnumerable<MethodBase> TargetMethods()
        {
            // Iterator numbers vary by interop version. These native routines write
            // Stolen from Enemy.loot before despawning it, while both hermits may be live.
            Assembly gameAssembly = typeof(Troll).Assembly;
            string gameNamespace = typeof(Troll).Namespace;
            foreach (string name in new[] { nameof(Troll), "Lurker", "AnubisWarriorEnemy" })
            {
                string fullName = string.IsNullOrEmpty(gameNamespace) ? name : gameNamespace + "." + name;
                Type enemy = gameAssembly.GetType(fullName) ?? AccessTools.TypeByName(name);
                if (enemy == null) continue;
                foreach (Type iterator in enemy.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (!iterator.Name.StartsWith("_DespawnRoutine_d__", StringComparison.Ordinal)) continue;
                    MethodInfo moveNext = AccessTools.DeclaredMethod(iterator, "MoveNext");
                    MethodInfo owner = AccessTools.PropertyGetter(iterator, "__4__this");
                    if (moveNext == null || owner == null) continue;
                    OwnerGetters[iterator] = owner;
                    yield return moveNext;
                }
            }
        }
#endif

        private static void Prefix(object __instance, MethodBase __originalMethod, out bool __state)
        {
            __state = false;
            try
            {
#if MONO
                var enemy = MonoStateMachineHelper.GetField<Enemy>(__instance, "<>4__this");
#else
                if (!OwnerGetters.TryGetValue(__originalMethod.DeclaringType, out var getter)) return;
                var enemy = (Enemy)getter.Invoke(__instance, null);
#endif
                var loot = enemy != null ? enemy.loot : null;
                var hermit = loot != null ? loot.GetComponent<Hermit>() : null;
                if (hermit != null) __state = PushStatusScope(NorseBerserkerHermitRegistry.IsBerserkerHermit(hermit));
            }
            catch (Exception error) { NoteOnce("greed-despawn", error.Message); }
        }

        private static void Finalizer(bool __state) { if (__state) StatusRedirectScope.Pop(); }
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.GetHermitStatus))]
    private static class GetHermitStatusPatch
    {
        private static bool Prefix(CampaignSaveData __instance, Hermit.HermitType __0, ref Hermit.HermitStatus __result)
        {
            if (!StatusRedirectScope.IsRedirecting || __0 != Hermit.HermitType.Knight) return true;
            if (TryCurrentScene(out var scene) && __instance.Pointer == scene.Save.Pointer)
            {
                __result = new Hermit.HermitStatus
                {
                    position = (Hermit.HermitPosition)scene.Record.Position,
                    player = scene.Record.PreferredPlayer,
                    land = scene.Record.HermitLand
                };
            }
            else __result = default;
            return false;
        }
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.SetHermitStatus))]
    private static class SetHermitStatusPatch
    {
        private static bool Prefix(CampaignSaveData __instance, Hermit.HermitType __0, Hermit.HermitPosition __1, int __2, int __3)
        {
            if (__0 != Hermit.HermitType.Knight) return true;
            if (StatusRedirectScope.IsRedirecting)
            {
                if (TryCurrentScene(out var scene) && __instance.Pointer == scene.Save.Pointer)
                {
                    if (__1 == Hermit.HermitPosition.Stolen) MarkStolen(scene, __2, __3);
                    else NorseBerserkerHermitLogic.ApplyNativeStatusTransition(scene.Record, (int)__1, __2, __3, scene.Land);
                }
                return false;
            }

            return StatusRedirectScope.IsScoped || __1 != Hermit.HermitPosition.Stolen
                || !TryHandleGreedSteal(__instance, __2, __3);
        }
    }

    [HarmonyPatch(typeof(BombablePortal), "SpitOutHermits")]
    private static class PortalPatch
    {
        private static void Postfix(BombablePortal __instance)
        {
            try { RecoverAtPortal(__instance); }
            catch (Exception error) { NoteOnce("portal", error.Message); }
        }
    }

    [HarmonyPatch(typeof(Boat), nameof(Boat.SailAway))]
    private static class BoatDeparturePatch
    {
        private static void Postfix(Boat __instance)
        {
            try { BoatDeparture(__instance); }
            catch (Exception error) { NoteOnce("boat", error.Message); }
        }
    }

    private static bool HasKnightUpgrade(PayableUpgrade payable, Player player)
    {
        if (payable == null || player == null || !NorseBerserkerHermitRegistry.IsBerserkerHermit(player.passenger))
            return false;
        var routes = payable.passengerUpgrades;
        if (routes == null) return false;
        foreach (var route in routes)
        {
            var prefab = route != null ? route.prefab : null;
            if (prefab != null && prefab.GetComponent<TowerKnight>() != null) return true;
        }
        return false;
    }

    private static GameObject GetReadyTower()
    {
        try
        {
            var tower = NorseBerserkerAssets.GetReadyTower();
            if (tower != null) return tower;
            NoteOnce("tower", "Norse Berserker tower, shop, or leader tool pool unavailable");
        }
        catch (Exception error) { NoteOnce("tower", error.Message); }
        return null;
    }

    [HarmonyPatch(typeof(PayableUpgrade), nameof(PayableUpgrade.CanPay))]
    private static class UpgradeCanPayPatch
    {
        private static void Postfix(PayableUpgrade __instance, Player __0, ref bool __result)
        {
            if (__result && WorldAllowed() && HasKnightUpgrade(__instance, __0) && GetReadyTower() == null)
                __result = false;
        }
    }

    [HarmonyPatch(typeof(PayableUpgrade), "GetUpgradePrefab")]
    private static class UpgradePrefabPatch
    {
        private static void Prefix(PayableUpgrade __instance, out bool __state)
        {
            __state = false;
            if (__instance == null || !WorldAllowed()) return;
            var player = __instance._interactingPlayer;
            if (player == null) player = __instance.PlayerSelecting;
            __state = HasKnightUpgrade(__instance, player);
        }

        private static void Postfix(bool __state, ref GameObject __result)
        {
            if (!__state || __result == null || __result.GetComponent<TowerKnight>() == null) return;
            var tower = GetReadyTower();
            if (tower != null) __result = tower;
        }
    }
}
