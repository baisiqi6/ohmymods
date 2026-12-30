#if BIE6 && !ANDROID
using System;
using HarmonyLib;
using UnityEngine;
#if IL2CPP
using BlockList = Il2CppSystem.Collections.Generic.List<LevelBlock>;
using LandList = Il2CppSystem.Collections.Generic.List<CampaignSaveData.LandMapData>;
#else
using BlockList = System.Collections.Generic.List<LevelBlock>;
using LandList = System.Collections.Generic.List<CampaignSaveData.LandMapData>;
#endif

namespace KingdomEnhancedMod;

internal static class UndergroundLandRuntime
{
    private static bool _installed;
    private static LevelConfig _config;
    private static IntPtr _holder;
    private static int _biome = -1;
    private static GameObject _blockOwner;

    internal static void InstallOnce(Harmony harmony)
    {
        if (_installed) return;
        harmony.Patch(AccessTools.Method(typeof(Level), nameof(Level.GenerateCurrentConfig), new[] { typeof(int) }),
            prefix: new HarmonyMethod(typeof(UndergroundLandRuntime), nameof(BeforeGenerate)));
        harmony.Patch(AccessTools.Method(typeof(LevelLayout), "GetBlocks"),
            postfix: new HarmonyMethod(typeof(UndergroundLandRuntime), nameof(AfterGetBlocks)) { priority = Priority.Last });
        harmony.Patch(AccessTools.Method(typeof(Level), "GenerateInternal"),
            finalizer: new HarmonyMethod(typeof(UndergroundLandRuntime), nameof(ReleaseBlock)));
        harmony.Patch(AccessTools.Method(typeof(Director), "ScheduleWaveToday"),
            prefix: new HarmonyMethod(typeof(UndergroundLandRuntime), nameof(SurfaceOnly)));
        harmony.Patch(AccessTools.Method(typeof(Kingdom), "SpawnStartingPeasants"),
            prefix: new HarmonyMethod(typeof(UndergroundLandRuntime), nameof(SurfaceOnly)));
        var onButtonMap = AccessTools.Method(typeof(Menu), nameof(Menu.OnButtonMap));
        if (onButtonMap != null)
            harmony.Patch(onButtonMap, prefix: new HarmonyMethod(typeof(UndergroundLandRuntime), nameof(SurfaceOnly)));
        var updateMenuStatus = AccessTools.Method(typeof(Menu), nameof(Menu.UpdateMenuStatus));
        if (updateMenuStatus != null)
            harmony.Patch(updateMenuStatus, postfix: new HarmonyMethod(typeof(UndergroundLandRuntime), nameof(AfterUpdateMenuStatus)));
        _installed = true;
    }

    internal static bool TryHostScope(out CampaignSaveData campaign)
    {
        campaign = null;
        var global = GlobalSaveData._loaded;
        if (global == null || global.InChallenge || global.currentCampaign < 0
            || NetworkBigBoss.Instance == null || NetworkBigBoss.IsOnline || !NetworkBigBoss.HasWorldAuth
            || Managers.Inst?.game == null) return false;
        var current = CampaignSaveData.current;
        var holder = BiomeHolder.Inst;
        if (current == null || global.GetCurrentCampaign()?.Pointer != current.Pointer
            || holder == null || holder.biomePathStrings == null || current.BiomeIndex < 0
            || current.BiomeIndex >= holder.biomePathStrings.Length) return false;
        campaign = current;
        return true;
    }

    internal static bool IsCurrentLandUnderground()
    {
        var managers = Managers.Inst;
        if (managers != null && managers.game != null && managers.game.currentLand == UndergroundMetroPolicy.LandIndex) return true;
        return GlobalSaveData._loaded != null && GlobalSaveData._loaded.currentCampaign >= 0
            && CampaignSaveData.current?.CurrentLand == UndergroundMetroPolicy.LandIndex;
    }

    private static bool SurfaceOnly() => !IsCurrentLandUnderground();

    private static void AfterUpdateMenuStatus(Menu __instance)
    {
        if (IsCurrentLandUnderground() && __instance != null && __instance.mapButton != null)
            __instance.mapButton.gameObject.SetActive(false);
    }

    internal static bool TryHandleConfigRequest(BiomeHolder holder, int configIndex, out LevelConfig result)
    {
        result = null;
        if (configIndex != UndergroundMetroPolicy.LandIndex || holder == null
            || holder.Pointer != BiomeHolder.Inst?.Pointer || !TryHostScope(out var campaign)
            || campaign.CurrentLand != configIndex) return false;
        if (_config == null || _holder != holder.Pointer || _biome != holder.BiomeIndex)
        {
            if (_config != null) UnityEngine.Object.Destroy(_config);
            _config = UnityEngine.Object.Instantiate(holder.GetConfigFromIndex(0));
            _holder = holder.Pointer;
            _biome = holder.BiomeIndex;
            _config.name = "KEM_Underground_L15";
#if IL2CPP
            _config.sharedBlocksConfigs = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<SharedBlocksConfig>(0);
#else
            _config.sharedBlocksConfigs = Array.Empty<SharedBlocksConfig>();
#endif
            _config.islandMonumentID = -1;
            _config.gemCount = 0;
            _config.questType = QuestType.None;
            _config.riverless = true;
            _config.caveless = true;
            _config.minLevelWidth = (int)(2 * UndergroundMetroPolicy.HalfWidth);
            _config.startingCoins = _config.startingGems = _config.startingBeggars = _config.startingPeasants = 0;
        }
        result = _config;
        return true;
    }

    private static bool BeforeGenerate()
    {
        if (GlobalSaveData._loaded == null || CampaignSaveData.current?.CurrentLand != UndergroundMetroPolicy.LandIndex)
            return true;
        if (!TryHostScope(out var campaign) || IslandSaveData.isSavingGame) return false;
        return EnsureLandSlots(campaign);
    }

    internal static bool EnsureLandSlots(CampaignSaveData campaign)
    {
        var reign = campaign.currentReign;
#if IL2CPP
        if (reign == null) return false;
#endif
        var lands = reign.landData ?? new LandList();
        while (lands.Count < UndergroundMetroPolicy.RequiredFileCapacity)
            lands.Add(new CampaignSaveData.LandMapData());
        reign.landData = lands;
        campaign.currentReign = reign;
        return campaign.currentReign.landData.Count >= UndergroundMetroPolicy.RequiredFileCapacity;
    }

    private static void AfterGetBlocks(LevelLayout __instance, ref BlockList __result)
    {
        if (!TryHostScope(out var campaign) || campaign.CurrentLand != UndergroundMetroPolicy.LandIndex
            || Managers.Inst.game.currentLand != UndergroundMetroPolicy.LandIndex) return;

        Tile ground = null;
        Campfire fire = null;
        PrefabPlaceholder firePlaceholder = null;
        Beach left = null, right = null;
        Beach unoriented = null;
        foreach (var block in __instance.blocks)
        {
            if (block == null) continue;
            foreach (var tile in block.GetComponentsInChildren<Tile>(true))
                if (ground == null && !tile.noGround && tile.GetWidth() > 0f) ground = tile;
            fire ??= block.GetComponentInChildren<Campfire>(true);
            foreach (var placeholder in block.GetComponentsInChildren<PrefabPlaceholder>(true))
            {
                if (placeholder.prefab == null) continue;
                if (firePlaceholder == null && placeholder.prefab.GetComponent<Campfire>() != null) firePlaceholder = placeholder;
            }
            var beach = block.GetComponentInChildren<Beach>(true);
            if (beach != null)
            {
                if (block.side == LevelBlockSide.Left || block.groupOne == LevelBlockGroup.BeachLeft) left ??= beach;
                else if (block.side == LevelBlockSide.Right || block.groupOne == LevelBlockGroup.BeachRight) right ??= beach;
                else unoriented ??= beach;
            }
        }
        if (left == null && right == null && unoriented != null)
        {
            if (unoriented.transform.localScale.x < 0f) left = unoriented;
            else right = unoriented;
        }
        if (ground == null || (fire == null && firePlaceholder == null) || (left == null && right == null))
            throw new InvalidOperationException("Underground native terrain/Campfire/Beach template missing");

        _blockOwner = new GameObject("KEM Underground Template");
        _blockOwner.SetActive(false);
        var owned = new GameObject("Underground 160u");
        owned.transform.SetParent(_blockOwner.transform, false);
        var levelBlock = owned.AddComponent<LevelBlock>();
        levelBlock.absoluteCenter = true;
        var layer = new GameObject(ContentLayers.GameLayer.ToString());
        layer.transform.SetParent(owned.transform, false);
        float width = ground.GetWidth();
        int count = Mathf.RoundToInt(2f * UndergroundMetroPolicy.HalfWidth / width);
        if (count <= 0 || Mathf.Abs(count * width - 2f * UndergroundMetroPolicy.HalfWidth) > .01f)
            throw new InvalidOperationException("Native tile width does not divide 160u");
        for (int i = 0; i < count; i++)
        {
            var tile = CloneAt(ground, layer.transform, -UndergroundMetroPolicy.HalfWidth + i * width).GetComponent<Tile>();
            tile.noSnow = true;
            ClearScatter(tile);
            foreach (var grass in tile.GetComponentsInChildren<Grass>(true))
                UnityEngine.Object.DestroyImmediate(grass.gameObject);
        }
        var camp = CloneAt(fire != null ? (Component)fire : firePlaceholder, layer.transform, 0f);
        if (fire != null) camp.tag = "Campfire";
        // Omit TriggerGameStart so first solo dive skips native IntroSequence (which expects CameraTargetIntro).
        var west = CloneAt(left != null ? left : right, layer.transform, -UndergroundMetroPolicy.HalfWidth);
        var east = CloneAt(right != null ? right : left, layer.transform, UndergroundMetroPolicy.HalfWidth);
        if (left == null) Flip(west.transform);
        if (right == null) Flip(east.transform);
        levelBlock.BuildIndex();
        levelBlock.ComputeDimensions();
        if (levelBlock.GetWidth() != 2 * UndergroundMetroPolicy.HalfWidth)
            throw new InvalidOperationException("Underground terrain width is not 160u");
        __result = new BlockList();
        __result.Add(levelBlock);
    }

    private static GameObject CloneAt(Component source, Transform parent, float x)
    {
        var clone = UnityEngine.Object.Instantiate(source.gameObject, parent, false);
        var local = source.transform.localPosition;
        clone.transform.localPosition = new Vector3(x, local.y, local.z);
        clone.SetActive(true);
        return clone;
    }

    private static void Flip(Transform transform)
    {
        var scale = transform.localScale;
        transform.localScale = new Vector3(-scale.x, scale.y, scale.z);
    }

    private static void ClearScatter(Tile tile)
    {
        tile.scatterTree = tile.scatterShrub = tile.scatterShrubBirds = tile.scatterFireflies = false;
        tile.scatterShrubBig = tile.scatterShrubBigBG = tile.scatterGlowingTree = false;
        tile.scatterTreeBG = tile.scatterTreeCurtain = tile.scatterTreeCurtainMid = tile.scatterTreeCurtainFar = false;
        tile.scatterMoss = tile.scatterWaterReed = tile.scatterWaterStatue = tile.scatterRoots = false;
        tile.scatterHill = tile.scatterRocks = tile.scatterWall = tile.scatterFarmhouse = tile.scatterTower = false;
        tile.scatterHermesShade = tile.scatterEggMound = tile.scatterBackdropNear = tile.scatterBackdropFar = false;
        tile.scatterExtremeForegroundItems = tile.scatterHumanoidTrees = tile.scatterLightBeamBG = false;
        tile.scatterForegroundCloudLayer1 = tile.scatterForegroundCloudLayer2 = tile.scatterForegroundCloudLayer3 = false;
        tile.scatterForegroundCloudLayer4 = tile.scatterForegroundCloudLayer5 = tile.scatterForegroundCloudLayer6 = false;
    }

    private static Exception ReleaseBlock(Exception __exception)
    {
        if (_blockOwner != null) UnityEngine.Object.DestroyImmediate(_blockOwner);
        _blockOwner = null;
        return __exception;
    }

    internal static bool ShouldBlockDefeatGreed(Game game)
        => game != null && game.currentLand == UndergroundMetroPolicy.LandIndex;

    internal static bool TryShouldBlockPlayerMover(Mover mover, int? moveDir = null)
    {
        if (!IsCurrentLandUnderground() || mover == null) return false;
        var kingdom = Managers.Inst?.kingdom;
        if (kingdom == null) return false;
        var player = Matches(kingdom.playerOne, mover) ? kingdom.playerOne
            : Matches(kingdom.playerTwo, mover) ? kingdom.playerTwo : null;
        return player != null && UndergroundCampaignPolicy.ShouldBlockPlayerWalk(player.transform.position.x,
            moveDir ?? Math.Sign(mover.transform.localScale.x), UndergroundGameplayVisuals.EffectiveCleared);
    }

    private static bool Matches(Player player, Mover mover)
        => player != null && player.hasLocalAuthority && player.mover != null && player.mover.Pointer == mover.Pointer;
}
#endif
