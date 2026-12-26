using System;
using System.Collections.Generic;
using System.Diagnostics;
#if ANDROID
using Il2CppCoatsink.Common;
#else
using Coatsink.Common;
#endif
using Clip = UnityEngine.AnimationClip;
using HarmonyLib;
using UnityEngine;
using Policy = KingdomEnhancedMod.CrossWorldArtefactsPolicy;
using Sync = KingdomEnhancedMod.CrossWorldArtefactsSync;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal readonly struct OrbitItemVisual
{
    internal readonly Sprite[] Frames;
    internal readonly Material Material;
    internal readonly Vector2 VisibleCenter, VisibleSize;
    internal readonly Vector2[] FrameCenters;

    internal OrbitItemVisual(Sprite[] frames, Material material, Vector2 center, Vector2 size, Vector2[] frameCenters)
        => (Frames, Material, VisibleCenter, VisibleSize, FrameCenters) = (frames, material, center, size, frameCenters);
}

internal static class CrossWorldArtefactsRuntime
{
    private static readonly int[] Biomes = { Policy.NorseBiomeIndex, Policy.GreeceBiomeIndex, Policy.EgyptBiomeIndex };
    private static readonly bool[] LoadedBiomes = new bool[Policy.EgyptBiomeIndex + 1];
    private static readonly ItemOfPower[] Items = new ItemOfPower[Policy.MaximumItemType + 1];
    private static readonly ChangeItemOfPowerShop[] ShrineAssets = new ChangeItemOfPowerShop[Policy.EgyptBiomeIndex + 1];
    private static readonly bool[] ReadyItems = new bool[Policy.MaximumItemType + 1];
    private static Dictionary<GameObject, Pool> PoolTemplates;
    private static PoolManager _registeredPoolsManager;
    private static readonly List<Pool> OwnedPools = new();
    private static readonly HashSet<string> Reported = new(StringComparer.Ordinal);
    private static bool _searchedShrines;

    private sealed class Shrine
    {
        internal GameObject Root;
        internal ChangeItemOfPowerShop Shop;
        internal GameObject StagingParent;
        internal int RootId, ShopId, PendingItemIndex;
        internal float HalfWidth;
    }

    private static readonly Shrine[] Shrines = new Shrine[Policy.EgyptBiomeIndex + 1];
    private static readonly List<Shrine> Retired = new();
    private static readonly HashSet<int> ShrineRoots = new(), ShrineComponents = new();
    private static Transform _worldLayer;
    private static int _land = -1;
    private static int _biome = -1;
    private static long _nextPlacementCheck;
    private static readonly Sync.Engine SyncEngine = CreateSyncEngine();
    private static bool _lastHostEnabled, _wasOnlineClient, _clientMirrorDirty;
    private static ShrineSyncState _clientDesiredState;
    private static ClientPurchase _pendingClientPurchase;

    private sealed class ClientPurchase
    {
        internal ShrinePurchaseRequest Request;
        internal ChangeItemOfPowerShop Shop;
        internal Player Player;
        internal IntPtr ShopPtr, PlayerPtr;
        internal DroppableCurrency[] Coins;
    }

    private static readonly Sprite[] ItemSprites = new Sprite[Policy.MaximumItemType + 1];
    private static readonly Material[] ItemMaterials = new Material[Policy.MaximumItemType + 1];
    private static AudioEmitter _itemSwitchSound;

    private const string PuzzlePrefabs = "prefabs/buildings and interactive/puzzles/";
    private const string GreekRewards = "prefabs/buildings and interactive/greece/quests/quest_reward_";
    private const string EgyptianRewards = "prefabs/buildings and interactive/egypt/quests/quest_egypt_reward_";
    private const string ObjectVisuals = "Object Visuals";
    private const string HelItemPrefab = "prefabs/itemsofpower/helshead";
    private const string HelIdlePrefix = "puzzle_hel_head_idle_";
    private const string EmissiveName = "Pow-Emissive", AdditiveName = "Pow-Emissive-Additive";

    private static readonly OrbitItemVisual[] OrbitVisuals = new OrbitItemVisual[Items.Length];
    private static readonly bool[] OrbitVisualAttempted = new bool[Items.Length];
    private static Material _orbitEmissive, _orbitAdditive, _orbitDefault;
    private static Sprite _orbitGlow;
    private static bool _orbitGlowSearched, _orbitGlowHadSprite, _orbitGlowHadAdditive, _orbitDefaultMissing;

    internal static bool TryGetOrbitItemVisual(int itemType, out OrbitItemVisual visual)
    {
        visual = default;
        if (!ArtefactOrbitPolicy.IsItem(itemType) || itemType >= 9 && !EgyptAvailable) return false;
        var cached = OrbitVisuals[itemType];
        if (!OrbitVisualAttempted[itemType]
            || cached.Frames != null && (!HasLiveFrames(cached.Frames) || cached.Material == null))
        {
            OrbitVisualAttempted[itemType] = true;
            OrbitVisuals[itemType] = LoadOrbitItemVisual(itemType);
        }
        visual = OrbitVisuals[itemType];
        if (visual.Frames != null && _orbitEmissive != null && visual.Material != _orbitEmissive)
            OrbitVisuals[itemType] = visual = new OrbitItemVisual(visual.Frames, _orbitEmissive,
                visual.VisibleCenter, visual.VisibleSize, visual.FrameCenters);
        return visual.Frames != null && HasLiveFrames(visual.Frames);
    }

    private static bool HasLiveFrames(Sprite[] frames)
    {
        if (frames == null || frames.Length == 0) return false;
        for (int i = 0; i < frames.Length; i++)
            if (frames[i] == null) return false;
        return true;
    }

    private static OrbitItemVisual LoadOrbitItemVisual(int itemType)
    {
        var (path, child, spriteName) = itemType switch
        {
            1 => (PuzzlePrefabs + "thor/thorpuzzlestatue", "hammer", "puzzle_thor_hammer"),
            2 => (PuzzlePrefabs + "hel/helpuzzle", "", "puzzle_hel_head"),
            3 => (PuzzlePrefabs + "heimdall/heimdallpuzzle", "water_statues/horn", "puzzle_heimdall_horn"),
            4 => (PuzzlePrefabs + "puzzle_loki_norselands", "staff", "puzzle_loki_staff"),
            5 => (GreekRewards + "hephaestus", ObjectVisuals, "hephaestus_hammer_reward"),
            6 => (GreekRewards + "hermes", ObjectVisuals, "hermes_staff_reward"),
            7 => (GreekRewards + "artemis", ObjectVisuals, "artemis_bow_reward"),
            8 => (GreekRewards + "athena", ObjectVisuals, "athena_shield_reward"),
            9 => (EgyptianRewards + "staffofra", ObjectVisuals, "Item_Staff_Egypt"),
            10 => (EgyptianRewards + "bookofthedead", ObjectVisuals, "Item_Book_Egypt_Scale_Front"),
            11 => (EgyptianRewards + "flailofanubis", ObjectVisuals, "Item_Flail_Egypt"),
            12 => (EgyptianRewards + "scepterofkhonsu", "RewardRoot/" + ObjectVisuals, "Item_Sceptre_Egypt"),
            _ => throw new ArgumentOutOfRangeException(nameof(itemType))
        };
        var prefab = Resources.Load<GameObject>(path);
        var renderer = FindOrbitRenderer(prefab, child, spriteName,
            itemType == 10 ? "Book_Of_The_Dead_Pickup_Egypt" : null);
        Sprite sprite = renderer != null ? renderer.sprite : null;
        Material sourceMaterial = renderer != null ? renderer.sharedMaterial : null;
        Sprite[] frames = itemType == 2 ? FindHelFrames(ref sprite) : null;

        if (frames == null && sprite == null)
        {
            if (Items[itemType] == null && BiomeHolder.Inst != null) LoadAssets(BiomeHolder.Inst);
            var item = Items[itemType];
            var itemPrefab = item != null ? item.gameObject : itemType == 2 ? Resources.Load<GameObject>(HelItemPrefab) : null;
            renderer = FindOrbitRenderer(itemPrefab, "", null);
            if (renderer != null)
            {
                sprite = renderer.sprite;
                sourceMaterial = renderer.sharedMaterial;
            }
            else if (!TryGetCachedItemVisual(itemType, out sprite, out sourceMaterial)) return default;
        }

        frames ??= new[] { sprite };
        ComputeVisibleBounds(frames[0], out var center, out var size);
        Vector2[] frameCenters = null;
        if (frames.Length > 1)
        {
            frameCenters = new Vector2[frames.Length];
            frameCenters[0] = center;
            for (int i = 1; i < frames.Length; i++)
            {
                ComputeVisibleBounds(frames[i], out frameCenters[i], out var frameSize);
                size = Vector2.Max(size, frameSize);
            }
        }

        CacheOrbitMaterial(sourceMaterial);
        FindOrbitMaterials();
        var material = _orbitEmissive;
        if (material == null)
        {
            string name = sourceMaterial != null ? sourceMaterial.name : "";
            material = sourceMaterial != null && sourceMaterial.shader != null
                && name.IndexOf("Sparkle", StringComparison.OrdinalIgnoreCase) < 0
                && name.IndexOf("Recolor", StringComparison.OrdinalIgnoreCase) < 0
                ? sourceMaterial : OrbitDefaultMaterial();
        }
        return new OrbitItemVisual(frames, material, center, size, frameCenters);
    }

    private static SpriteRenderer FindOrbitRenderer(GameObject prefab, string childPath, string spriteName,
        string fallbackName = null)
    {
        if (prefab == null) return null;
        var target = childPath.Length == 0 ? prefab.transform : prefab.transform.Find(childPath);
        var renderer = target != null ? target.GetComponent<SpriteRenderer>() : null;
        if (Matches(renderer, spriteName)) return renderer;

        SpriteRenderer fallback = null;
        var renderers = prefab.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            renderer = renderers[i];
            if (Matches(renderer, spriteName)) return renderer;
            if (fallback == null && fallbackName != null && Matches(renderer, fallbackName)) fallback = renderer;
        }
        return fallback;

        static bool Matches(SpriteRenderer candidate, string expected)
        {
            var sprite = candidate != null ? candidate.sprite : null;
            return sprite != null && (expected == null || string.Equals(sprite.name, expected, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static Sprite[] FindHelFrames(ref Sprite fallback)
    {
        var frames = new Sprite[6];
        var sprites = Resources.FindObjectsOfTypeAll<Sprite>();
        for (int i = 0; i < sprites.Length; i++)
        {
            var sprite = sprites[i];
            if (sprite == null) continue;
            string name = sprite.name;
            if (fallback == null && name == "puzzle_hel_head") fallback = sprite;
            if (name.Length != HelIdlePrefix.Length + 1 || !name.StartsWith(HelIdlePrefix, StringComparison.Ordinal)) continue;
            int frame = name[HelIdlePrefix.Length] - '0';
            if ((uint)frame < (uint)frames.Length) frames[frame] = sprite;
        }
        for (int i = 0; i < frames.Length; i++)
            if (frames[i] == null) return null;
        return frames;
    }

    internal static bool TryGetOrbitGlowAssets(out Material additiveMaterial, out Sprite nativeGlowSprite)
    {
        if (!_orbitGlowSearched || _orbitGlowHadSprite && _orbitGlow == null || _orbitGlowHadAdditive && _orbitAdditive == null)
        {
            _orbitGlowSearched = true;
            if (_orbitGlow == null)
            {
                var hel = Items[2] != null ? Items[2].gameObject : Resources.Load<GameObject>(HelItemPrefab);
                var glow = FindOrbitRenderer(hel, "Torch/Fire/Glow", "glow");
                if (glow != null)
                {
                    _orbitGlow = glow.sprite;
                    CacheOrbitMaterial(glow.sharedMaterial);
                }
                if (_orbitGlow == null)
                {
                    var sprites = Resources.FindObjectsOfTypeAll<Sprite>();
                    for (int i = 0; i < sprites.Length; i++)
                    {
                        var sprite = sprites[i];
                        if (sprite == null || sprite.name != "glow") continue;
                        _orbitGlow = sprite;
                        break;
                    }
                }
            }
            FindOrbitMaterials();
            if (_orbitGlow != null) _orbitGlowHadSprite = true;
            if (_orbitAdditive != null) _orbitGlowHadAdditive = true;
        }
        additiveMaterial = _orbitAdditive;
        nativeGlowSprite = _orbitGlow;
        return additiveMaterial != null && nativeGlowSprite != null;
    }

    private static void CacheOrbitMaterial(Material material)
    {
        if (material == null || material.shader == null) return;
        string name = material.name;
        if (_orbitEmissive == null && name == EmissiveName) _orbitEmissive = material;
        if (_orbitAdditive == null && name == AdditiveName) _orbitAdditive = material;
    }

    private static void FindOrbitMaterials()
    {
        if (_orbitEmissive != null && _orbitAdditive != null) return;
        var materials = Resources.FindObjectsOfTypeAll<Material>();
        for (int i = 0; i < materials.Length && (_orbitEmissive == null || _orbitAdditive == null); i++)
        {
            var material = materials[i];
            if (material != null && (material.name == EmissiveName || material.name == AdditiveName))
                CacheOrbitMaterial(material);
        }
    }

    internal static Material OrbitDefaultMaterial()
    {
        if (_orbitDefault == null && !_orbitDefaultMissing)
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader != null) _orbitDefault = new Material(shader) { name = "KEM_OrbitSprites" };
            else _orbitDefaultMissing = true;
        }
        return _orbitDefault;
    }

    private static void ComputeVisibleBounds(Sprite sprite, out Vector2 center, out Vector2 size)
    {
        var vertices = sprite.vertices;
        if (vertices != null && vertices.Length > 0)
        {
            var min = vertices[0];
            var max = min;
            for (int i = 1; i < vertices.Length; i++)
            {
                min = Vector2.Min(min, vertices[i]);
                max = Vector2.Max(max, vertices[i]);
            }
            size = max - min;
            if (size.x > 0f && size.y > 0f && float.IsFinite(size.x) && float.IsFinite(size.y))
            {
                center = (min + max) * 0.5f;
                return;
            }
        }
        var bounds = sprite.bounds;
        center = new Vector2(bounds.center.x, bounds.center.y);
        size = new Vector2(bounds.size.x, bounds.size.y);
    }

    internal static bool TryGetCachedItemVisual(int itemType, out Sprite sprite, out Material material)
    {
        sprite = ArtefactOrbitPolicy.IsItem(itemType) ? ItemSprites[itemType] : null;
        if (sprite == null && ArtefactOrbitPolicy.IsItem(itemType))
        {
            RefreshCachedItemVisuals();
            sprite = ItemSprites[itemType];
        }
        material = sprite != null ? ItemMaterials[itemType] : null;
        return sprite != null;
    }

    private static void RefreshCachedItemVisuals()
    {
        foreach (int source in Biomes)
            if (ShrineAssets[source] != null) CacheItemVisuals(ShrineAssets[source]);
        var prefabs = BiomeHolder.Inst?.curBiomeAssets?.uniqueShopPrefabs;
        for (int i = 0; prefabs != null && i < prefabs.Count; i++)
        {
            var tag = prefabs[i];
            if (tag == null || tag.type != PayableShop.ShopType.ChangeItem) continue;
            var shop = tag.GetComponent<ChangeItemOfPowerShop>();
            if (shop != null) CacheItemVisuals(shop);
        }
    }

    internal static void CacheItemVisuals(ChangeItemOfPowerShop shop)
    {
        var entries = shop.ItemsToShow;
        for (int i = 0; entries != null && i < entries.Length; i++)
        {
            var entry = entries[i];
            if (entry == null || !ArtefactOrbitPolicy.IsItem((int)entry.ItemType)) continue;
            var renderer = entry.SpriteRenderer;
            if (renderer == null || renderer.sprite == null) continue;
            ItemSprites[(int)entry.ItemType] = renderer.sprite;
            ItemMaterials[(int)entry.ItemType] = renderer.sharedMaterial;
        }
        if (shop.itemSwitchSound != null) _itemSwitchSound = shop.itemSwitchSound;
    }

    internal static void PlayCachedItemSwitchSound(Vector3 position)
    {
        if (_itemSwitchSound != null) _itemSwitchSound.Play(position);
    }

    internal static bool ForeignShrinesInTown(Transform layer, int biome, bool egypt, float left, float right)
    {
        int count = 0;
        foreach (int source in Biomes)
        {
            if (source == biome || Policy.FirstItem(source, egypt) == 0) continue;
            var shrine = Shrines[source];
            if (shrine?.Root != null && shrine.StagingParent == null && shrine.Shop != null
                && shrine.Shop.isActiveAndEnabled && shrine.Root.transform.IsChildOf(layer)
                && Policy.InsideTown(shrine.Root.transform.position.x, shrine.HalfWidth, left, right)) count++;
        }
        return count == ArtefactOrbitPolicy.RequiredForeignShrines(egypt);
    }

    internal static List<HeroShopPlacement.Interval> MonumentExclusions(PayableManager payables, float castleX)
        => CollectExclusions(payables, castleX, null);

    internal static bool Enabled => ModConfig.Enabled?.Value == true && ModConfig.CrossWorldArtefactsEnabled?.Value == true;
    internal static bool EgyptAvailable
    {
        get
        {
#if KTC_GAME_248 || KTC_GAME_250
            if (LoadedBiomes[Policy.EgyptBiomeIndex])
                return HasFullItemSet(Policy.EgyptBiomeIndex);
            var paths = BiomeHolder.Inst?.biomePathStrings;
            return paths != null && paths.Length > Policy.EgyptBiomeIndex
                && !string.IsNullOrEmpty(paths[Policy.EgyptBiomeIndex]);
#else
            return false;
#endif
        }
    }

    internal static bool IsSupported(int biome) => Policy.FirstItem(biome, EgyptAvailable) != 0;

    private static bool HasFullItemSet(int biome)
    {
        int first = Policy.FirstItem(biome, true);
        for (int item = first; item < first + Policy.ArtefactsPerBiome; item++)
            if (Items[item] == null) return false;
        return true;
    }

    private static void Report(string message)
    {
        if (Reported.Add(message))
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[CrossWorldArtefacts] " + message);
    }

    private static void LoadAssets(BiomeHolder holder)
    {
        var paths = holder.biomePathStrings;
        foreach (int biome in Biomes)
        {
#if !KTC_GAME_248 && !KTC_GAME_250
            if (biome == Policy.EgyptBiomeIndex) continue;
#endif
            if (paths == null || biome >= paths.Length || string.IsNullOrEmpty(paths[biome])) continue;
            var data = holder.biomeData;
            var asset = data != null && biome < data.Length ? data[biome] : null;
            if (asset == null && LoadedBiomes[biome] && HasFullItemSet(biome)) continue;
            if (asset == null) asset = Resources.Load<BiomeData>(paths[biome]);
            if (asset == null) continue;
            LoadedBiomes[biome] = true;
            var items = asset.biomeSpecificAssets?.itemsOfPower;
            for (int i = 0; items != null && i < items.Count; i++)
            {
                var prefab = items[i];
                if (prefab == null) continue;
                int item = (int)prefab.itemType;
                if (Policy.IsNativeItem(item, biome, true) && prefab.gameObject.activeSelf)
                    Items[item] = prefab;
            }

            if (ShrineAssets[biome] != null) continue;
            var shops = asset.biomeSpecificAssets?.uniqueShopPrefabs;
            for (int i = 0; shops != null && i < shops.Count; i++)
            {
                var tag = shops[i];
                var shop = tag != null ? tag.GetComponent<ChangeItemOfPowerShop>() : null;
                if (!MatchesShrine(shop, biome)) continue;
                ShrineAssets[biome] = shop;
                CacheItemVisuals(shop);
                break;
            }
        }
    }

    private static bool MatchesShrine(ChangeItemOfPowerShop shop, int biome)
    {
        var entries = shop != null ? shop.ItemsToShow : null;
        if (entries == null || entries.Length != Policy.ArtefactsPerBiome || shop.itemNone == null) return false;
        int seen = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (entry == null || entry.SpriteRenderer == null
                || !Policy.IsNativeItem((int)entry.ItemType, biome, true)) return false;
            seen |= 1 << ((int)entry.ItemType - Policy.FirstItem(biome, true));
        }
        return seen == (1 << Policy.ArtefactsPerBiome) - 1;
    }

    private static void FindMissingShrines()
    {
        if (_searchedShrines) return;
        bool missing = false;
        foreach (int biome in Biomes)
            missing |= IsSupported(biome) && ShrineAssets[biome] == null;
        if (!missing) return;

        _searchedShrines = true;
        var shops = Resources.LoadAll<ChangeItemOfPowerShop>("Prefabs/Buildings and Interactive");
        for (int i = 0; shops != null && i < shops.Length; i++)
            foreach (int biome in Biomes)
                if (IsSupported(biome) && ShrineAssets[biome] == null && MatchesShrine(shops[i], biome))
                    ShrineAssets[biome] = shops[i];
    }

    private static bool IsForeignItem(int item, int biome, bool egyptAvailable)
        => item > 0 && item < Items.Length && (item < 9 || egyptAvailable)
            && !Policy.IsNativeItem(item, biome, egyptAvailable);

    private static bool ShouldPreloadForeignAssets(int currentBiome)
    {
        if (Enabled || NetworkBigBoss.IsOnline && !HasWorldAuthority()) return true;
        bool egyptAvailable = EgyptAvailable;
        try
        {
            var campaign = CampaignSaveData.current;
            for (int item = 1; campaign != null && item < Items.Length; item++)
                if (IsForeignItem(item, currentBiome, egyptAvailable)
                    && campaign.GetRulerItemStatus((ItemOfPower.ItemType)item).lockState == Player.LockState.Unlocked)
                    return true;
        }
        catch (Exception) { }
        try
        {
            var kingdom = Managers.Inst?.kingdom;
            if (kingdom?.playerOne != null && IsForeignItem((int)kingdom.playerOne.equippedItemOfPower, currentBiome, egyptAvailable)
                || kingdom?.playerTwo != null && IsForeignItem((int)kingdom.playerTwo.equippedItemOfPower, currentBiome, egyptAvailable))
                return true;
        }
        catch (Exception) { }
        try
        {
            if (ArtefactOrbitPersistence.TryGetCurrent(out var binding))
                foreach (var player in binding.Players)
                {
                    if (IsForeignItem(player.HandItem, currentBiome, egyptAvailable)) return true;
                    foreach (var entry in player.Orbit)
                        if (IsForeignItem(entry.ItemType, currentBiome, egyptAvailable)) return true;
                }
        }
        catch (Exception) { }
        return false;
    }

    internal static void EnsureForeignReadyForItem(int itemType)
    {
        var holder = BiomeHolder.Inst;
        if (itemType <= 0 || ChallengeData.Current != null || holder == null
            || !IsSupported(holder.BiomeIndex) || !IsForeignItem(itemType, holder.BiomeIndex, EgyptAvailable)) return;
        var pairs = holder.curBiomeAssets?._itemOfPowerPairs;
        bool missingPair = pairs != null && !pairs.ContainsKey((ItemOfPower.ItemType)itemType);
        if (Items[itemType] == null || !ReadyItems[itemType] || missingPair)
        {
            InjectItems(holder.curBiomeAssets, force: true);
            RegisterPools(Managers.Inst?.pools, force: true);
        }
    }

    private static bool HasLoadedForeignAssets(int currentBiome, PoolManager manager)
    {
        if (manager != null && _registeredPoolsManager != manager) return false;
        foreach (int biome in Biomes)
            if (biome != currentBiome && IsSupported(biome) && !LoadedBiomes[biome])
                return false;
        return true;
    }

    private static void InjectItems(BiomeSpecificAssets assets, bool force = false)
    {
        var holder = BiomeHolder.Inst;
        if (holder == null || assets == null || ChallengeData.Current != null) return;
        var pairs = assets._itemOfPowerPairs;
        if (pairs == null || Policy.FirstItem(holder.BiomeIndex, true) == 0) return;

        if (!force && !ShouldPreloadForeignAssets(holder.BiomeIndex)) return;
        LoadAssets(holder);
        if (!IsSupported(holder.BiomeIndex)) return;
        for (int item = 1; item < Items.Length; item++)
        {
            if (item >= 9 && !EgyptAvailable) break;
            var prefab = Items[item];
            if (prefab != null && !pairs.ContainsKey(prefab.itemType))
                pairs.Add(prefab.itemType, prefab);
        }
    }

    internal static void RegisterPools(PoolManager manager, bool force = false)
    {
        if (manager == null || manager.cachedPools == null || ChallengeData.Current != null) return;
#if ANDROID
        if (!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(manager)) return;
#endif
        var holder = BiomeHolder.Inst;
        if (holder == null || Policy.FirstItem(holder.BiomeIndex, true) == 0) return;
        if (!force && !ShouldPreloadForeignAssets(holder.BiomeIndex)) return;
        LoadAssets(holder);
        if (!IsSupported(holder.BiomeIndex)) return;

        try
        {
            for (int item = 1; item < Items.Length; item++)
            {
                ReadyItems[item] = false;
                if (Policy.IsNativeItem(item, holder.BiomeIndex, EgyptAvailable) || item >= 9 && !EgyptAvailable)
                    continue;
                var prefab = Items[item];
                if (prefab == null) continue;
                try { ReadyItems[item] = RegisterDependencies(manager, item, prefab.gameObject); }
                catch (Exception e) { Report("Pool registration for " + prefab.name + " failed: " + e.Message); }
            }
            _registeredPoolsManager = manager;
        }
        finally { PoolTemplates = null; }
    }

    private static bool RegisterDependencies(PoolManager manager, int item, GameObject root)
    {
        bool ready = true;
        void Add(GameObject prefab, int slot, bool defaultSync = false)
        {
            if (prefab != null && !EnsurePool(manager, prefab, Policy.DependencySyncId(item, slot), defaultSync))
                ready = false;
        }

        // Several Egypt items reuse Norse/Greek components with different serialized assets.
        // Inspect the component and follow its prefab references, independent of the item enum.
        var thor = root.GetComponent<ThorItem>();
        if (thor != null && thor._lightningStrikePrefab != null)
        {
            Add(thor._lightningStrikePrefab.gameObject, 0, true);
            Add(thor._lightningStrikePrefab.dustEffect, 1);
        }
        var ghosts = root.GetComponent<HelsHead>();
        if (ghosts != null)
        {
            var leader = ghosts._vanguardPrefab;
            var archer = ghosts._archerPrefab;
            if (leader != null)
            {
                Add(leader.gameObject, 0, true);
#if KTC_GAME_248 || KTC_GAME_250
                Add(leader._spawnEffectPrefab, 1, true);
                Add(leader._deSpawnEffectPrefab, 2, true);
#endif
            }
            if (archer != null)
            {
                Add(archer.gameObject, 3, true);
                Add(archer._arrowPrefab?.gameObject, 4, true);
                Add(archer._arrowAttack?._arrowPrefab?.gameObject, 5, true);
                Add(archer._fireArrowAttack?._arrowPrefab?.gameObject, 6, true);
            }
        }
        var heimdal = root.GetComponent<HeimdalItem>();
        if (heimdal != null)
        {
            var portals = heimdal._portalTemplates;
            for (int i = 0; portals != null && i < portals.Length && i * 2 + 1 < 8; i++)
            {
                var portal = portals[i];
                if (portal == null) continue;
                // The portals themselves are instantiated. Their teleport animators use Pool.Spawn.
                Add(portal._teleportEntranceEffectPrefab?.gameObject, i * 2);
                Add(portal._teleportExitEffectPrefab?.gameObject, i * 2 + 1);
            }
        }
        var loki = root.GetComponent<LokiStaff>();
        if (loki != null)
        {
            Add(loki._originalTransformTargetPrefab, 0, true);
            if (loki._lastValidTarget != null && loki._lastValidTarget != loki._originalTransformTargetPrefab)
                Add(loki._lastValidTarget, 1, true);
        }
        var hammer = root.GetComponent<HephaestusHammer>();
        if (hammer != null) Add(hammer._anvilPrefab?.gameObject, 0, true);
        var hermes = root.GetComponent<HermesStaff>();
        var friendly = hermes != null ? hermes._friendlyTrollPrefab : null;
        if (friendly != null)
        {
            Add(friendly.gameObject, 0, true);
            Add(friendly._trollPrefab?.gameObject, 1, true);
            Add(friendly._maskPrefab?.gameObject, 2);
            if (friendly._trollPrefab != null) Add(friendly._trollPrefab.maskPrefab?.gameObject, 3);
        }
        var artemis = root.GetComponent<ArtemisBow>();
        if (artemis != null && artemis._arrowPrefab != null)
        {
            Add(artemis._arrowPrefab.gameObject, 0, true);
            Add(artemis._arrowPrefab._impactEffect, 1);
        }
        // Medusa's particle system is instantiated directly and has no pooled dependency.
#if KTC_GAME_248 || KTC_GAME_250
        var ra = root.GetComponent<StaffOfRa>();
        if (ra != null && ra._beamPrefab != null)
            Add(ra._beamPrefab._impactEffect, 0); // StaffOfRa instantiates its beam.
#endif
        return ready;
    }

    private static void LoadPoolTemplates()
    {
        if (PoolTemplates != null) return;
        PoolTemplates = new();
        var collections = Resources.LoadAll<BiomeObjectPools>("Object Pools");
        for (int i = 0; collections != null && i < collections.Length; i++)
        {
            var collection = collections[i];
            if (collection == null) continue;
            var definitions = collection.biomeObjectPools;
            for (int j = 0; definitions != null && j < definitions.Length; j++)
            {
                var definition = definitions[j];
                if (definition != null && definition.prefab != null && !PoolTemplates.ContainsKey(definition.prefab))
                    PoolTemplates.Add(definition.prefab, definition);
            }
        }
    }

    private static bool EnsurePool(PoolManager manager, GameObject prefab, short reservedId, bool defaultSync)
    {
        var pool = Pool.GetPoolFromPrefabAsset(prefab);
        if (pool != null && manager.cachedPools.Contains(pool)) return true;
        for (int i = 0; i < manager.cachedPools.Count; i++)
        {
            var cached = manager.cachedPools[i];
            if (cached != null && cached.prefab == prefab)
                return pool == cached;
        }

        LoadPoolTemplates();
        PoolTemplates.TryGetValue(prefab, out var template);
        bool sync = template != null ? template.sync : defaultSync;
        short id = 0;
        if (sync)
        {
            short nativeId = template != null ? template.syncID : (short)0;
            id = nativeId > 0 && !PatchRoles_Castle.IsReservedSyncId(nativeId) && SyncIdFree(manager, nativeId)
                ? nativeId : reservedId;
            if (!SyncIdFree(manager, id))
            {
                Report("Sync ID " + id + " already in use for " + prefab.name);
                return false;
            }
        }

        bool created = pool == null;
        if (created)
        {
            pool = manager.CreatePoolFor(prefab); // Vanilla calls Pool.Init(prefab).
            if (pool != null) OwnedPools.Add(pool);
        }
        if (pool == null || pool.prefab != prefab || !pool.transform.IsChildOf(manager.transform)) return false;
        // Reusing an existing active pool must not reset its instances or switch their network ID.
        if (created)
        {
            pool.preload = template != null ? template.preload : 0;
            pool.capacity = template != null ? template.capacity : 0; // Vanilla's unlimited capacity.
            pool.expendable = template != null && template.expendable;
            pool.sync = sync;
            pool.syncID = id;
            // Init registered both prefab and persistent path. Reinitialize only when the
            // target build has not registered it, or the template needs its expendable cache.
            if (pool.expendable || Pool.GetPoolFromPrefabAsset(prefab) == null) pool.Init(prefab);
            pool.SetName();
        }
        else if (pool.sync && !SyncIdFree(manager, pool.syncID)) return false;

        if (!manager.cachedNamePoolPairs.ContainsKey(prefab.name))
            manager.cachedNamePoolPairs.Add(prefab.name, pool);
        if (pool.sync) manager.cachedSyncIdPoolPairs.Add(pool.syncID, pool);
        manager.cachedPools.Add(pool);
        return Pool.GetPoolFromPrefabAsset(prefab) == pool;
    }

    private static void BeforePoolRebuild(PoolManager manager)
    {
        _registeredPoolsManager = null;
        Array.Clear(ReadyItems, 0, ReadyItems.Length);
        for (int i = OwnedPools.Count - 1; i >= 0; i--)
        {
            var pool = OwnedPools[i];
            if (pool != null)
            {
                if (!pool.transform.IsChildOf(manager.transform)) continue;
                // Pool.OnDisable removes static lookups, so retire this pool before
                // vanilla publishes new lookups for the same prefab and persistent path.
                pool.gameObject.SetActive(false);
                pool.Reset();
                Object.Destroy(pool.gameObject);
            }
            OwnedPools.RemoveAt(i);
        }
    }

    private static bool SyncIdFree(PoolManager manager, short id)
        => !manager.cachedSyncIdPoolPairs.ContainsKey(id)
            && (NetworkPostbox.Instance == null
                || NetworkPostbox.Instance.GetHeaderFromID(id, CRPCType.Dynamic) == null
                && NetworkPostbox.Instance.GetHeaderFromID(id, CRPCType.SemiStatic) == null);

    private static void ApplyCastAnimation(ItemOfPower item)
    {
        var player = item._player;
        var holder = BiomeHolder.Inst;
        if (player == null || ChallengeData.Current != null || holder == null || !IsSupported(holder.BiomeIndex)
            || Policy.IsNativeItem((int)item.itemType, holder.BiomeIndex, EgyptAvailable)) return;

        var animations = item.useItemAnimations;
        for (int i = 0; animations != null && i < animations.Count; i++)
        {
            var pair = animations[i];
            if (pair.Model == player.model && pair.Animation != null) return;
        }

        Clip fallback = null;
        var native = holder.curBiomeAssets?.itemsOfPower;
        for (int i = 0; native != null && i < native.Count; i++)
        {
            var candidates = native[i]?.useItemAnimations;
            for (int j = 0; candidates != null && j < candidates.Count; j++)
            {
                var pair = candidates[j];
                Clip clip = pair.Animation;
                if (clip == null) continue;
                if (pair.Model == player.model)
                {
                    player.SetSpecialAnimation(clip);
                    return;
                }
                if (fallback == null) fallback = clip;
            }
        }
        if (fallback != null) player.SetSpecialAnimation(fallback);
    }

    private static void AllowCitizenBuff(Buffable buffable, BuffData buff)
    {
        if (buff == null || buff.BuffType != BuffType.DamageInvulnerability
            || ChallengeData.Current != null || !IsSupported(BiomeHolder.Inst?.BiomeIndex ?? -1)) return;
        var list = buffable._applicableBuffs;
        if (list == null || list.Contains(BuffType.DamageInvulnerability)) return;
        var go = buffable.gameObject;
        // A squire is a Knight component with the Squire tag.
        if (go.GetComponent<Knight>() != null || go.GetComponent<Archer>() != null
            || go.GetComponent<Pikeman>() != null
#if KTC_GAME_248 || KTC_GAME_250
            || go.GetComponent<JavelinThrower>() != null
#endif
            || go.GetComponent<Berserker>() != null || go.GetComponent<Catapult>() != null)
            list.Add(BuffType.DamageInvulnerability);
    }

    internal static string Status => !Enabled ? "已关闭" : _biome < 0
        ? "当前世界不可用" : "石堡或解锁本世界任一神器后，在双侧完好城墙之间交换神器。";

    internal static void Tick()
    {
        ArtefactOrbitRuntime.Tick();
        ArtefactOrbitMonument.Tick();
        bool onlineClient = SyncTick();
        if (onlineClient)
        {
            long mirrorNow = Stopwatch.GetTimestamp();
            if (!_clientMirrorDirty && mirrorNow < _nextPlacementCheck) return;
            _clientMirrorDirty = false;
            _nextPlacementCheck = mirrorNow + Stopwatch.Frequency;
            ForgetRetired();
            ReconcileClientMirror();
            return;
        }
        if (!Enabled || _land >= 0 && !HasWorldAuthority())
        {
            if (_land >= 0) ClearShrines();
            return;
        }

        long now = Stopwatch.GetTimestamp();
        if (now < _nextPlacementCheck) return;
        _nextPlacementCheck = now + Stopwatch.Frequency;
        ForgetRetired();

        var managers = Managers.Inst;
        var game = managers?.game;
        if (game == null || !HasWorldAuthority() || ChallengeData.Current != null)
        {
            if (_land >= 0) ClearShrines();
            return;
        }
        var state = game.state;
        var campaign = CampaignSaveData.current;
        var kingdom = managers.kingdom;
        var layer = managers.world?.gameLayer;
        int biome = campaign?.BiomeIndex ?? -1;
        if (state != Game.State.Playing && state != Game.State.Menu || layer == null
            || kingdom == null || !layer.gameObject.activeInHierarchy || !IsSupported(biome))
        {
            if (_land >= 0) ClearShrines();
            return;
        }
        if (!HasLoadedForeignAssets(biome, managers.pools))
        {
            InjectItems(BiomeHolder.Inst?.curBiomeAssets, force: true);
            RegisterPools(managers.pools, force: true);
        }
        int land = game.currentLand;
        if (_worldLayer != layer || _land != land || _biome != biome)
        {
            RetireAll();
            (_worldLayer, _land, _biome) = (layer, land, biome);
            SyncEngine.NotifyHostDirty();
        }

        var castle = kingdom.castle;
        bool stoneKeep = castle != null && castle.level >= Castle.Level.Castle5;
        bool nativeUnlock = false;
        if (!stoneKeep)
        {
            int first = Policy.FirstItem(biome, EgyptAvailable);
            for (int i = first; i < first + Policy.ArtefactsPerBiome; i++)
                nativeUnlock |= campaign.GetRulerItemStatus((ItemOfPower.ItemType)i).lockState == Player.LockState.Unlocked;
        }
        if (!Policy.CanPlaceShrines(biome, EgyptAvailable, true, true, false, stoneKeep, nativeUnlock))
        {
            RetireAll();
            return;
        }

        float? left = ZhugeRuntime.FindTownWallX(kingdom, layer, Side.Left);
        float? right = ZhugeRuntime.FindTownWallX(kingdom, layer, Side.Right);
        var payables = managers.payables;
        if (!left.HasValue || !right.HasValue || payables == null || castle == null)
        {
            RetireAll();
            return;
        }

        FindMissingShrines();
        float castleX = castle.transform.position.x;
        foreach (int source in Biomes)
        {
            if (source == biome || !IsSupported(source)) continue;
            var shrine = Shrines[source];
            var prefab = ShrineAssets[source];
            if (shrine != null)
            {
                if (shrine.Root == null || !HasReadyItems(source)
                    || !Fits(shrine.Root.transform.position.x, shrine.HalfWidth, left.Value, right.Value,
                        CollectExclusions(payables, castleX, shrine.Root.transform)))
                {
                    Retire(source);
                    continue;
                }
                if (shrine.StagingParent != null && state == Game.State.Playing)
                {
                    try { Activate(shrine, layer); }
                    catch (Exception e)
                    {
                        Retire(source);
                        Report("Shrine activation failed for biome " + source + ": " + e.Message);
                    }
                }
            }
            else if (prefab != null && state == Game.State.Playing && HasReadyItems(source))
            {
                float halfWidth = Math.Max(Policy.ShrineClearance, prefab.payablePlacementExclusionDistance);
                var exclusions = CollectExclusions(payables, castleX, null);
                if (HeroShopPlacement.Find(left.Value, right.Value, halfWidth,
                    x => Fits(x, halfWidth, left.Value, right.Value, exclusions)
                        && !payables.OverlapsAnyExclusions(x, halfWidth, false),
                    () => exclusions, out float x))
                {
                    var baseline = prefab.transform.position;
                    Stage(source, prefab, layer, new Vector3(x, baseline.y, baseline.z), halfWidth);
                }
            }
        }
    }

    private static Sync.Engine CreateSyncEngine()
    {
        var engine = new Sync.Engine(CaptureHostShrineState, ValidateClientPurchase, QueueSyncPacket, OnClientSessionCleared);
        CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelCrossWorldArtefacts, engine.Receive,
            engine.OnBindingInvalidated, engine.OnSessionReset);
        return engine;
    }

    private static void QueueSyncPacket(byte kind, ReadOnlySpan<byte> bytes)
        => CoopRpcTransport.Enqueue(Sync.PlayerOne, CoopRpcTransport.ChannelCrossWorldArtefacts, kind, bytes);

    private static bool SyncTick()
    {
        bool online = NetworkBigBoss.IsOnline;
        bool host = online && HasWorldAuthority();
        bool client = online && !host;
        int generation = 0;
        if (online) CoopRpcTransport.TryGetBindingGeneration(Sync.PlayerOne, out generation);
        if (client != _wasOnlineClient)
        {
            ClearShrines();
            _wasOnlineClient = client;
        }
        if (host)
        {
            bool enabled = Enabled && ChallengeData.Current == null;
            if (enabled != _lastHostEnabled) SyncEngine.NotifyHostDirty();
            _lastHostEnabled = enabled;
        }

        int land = client ? Managers.Inst?.game?.currentLand ?? -1 : -1;
        SyncEngine.Tick(online, host, generation, UnityEngine.Time.unscaledTime, land);
        if (client && SyncEngine.DequeuePurchaseOutcome(out var outcome)) ApplyPurchaseOutcome(outcome);
        if (client && SyncEngine.DequeueClientState(out var state))
        {
            _clientDesiredState = state;
            _clientMirrorDirty = true;
        }
        return client;
    }

    private static bool IsActiveShrine(Shrine shrine)
        => shrine?.Root != null && shrine.StagingParent == null && shrine.Shop != null;

    private static ShrineSyncState CaptureHostShrineState()
    {
        bool enabled = Enabled && ChallengeData.Current == null;
        var entries = new List<ShrineSyncEntry>(2);
        if (enabled && _land >= 0 && Managers.Inst?.game?.currentLand == _land
            && CampaignSaveData.current?.BiomeIndex == _biome && Managers.Inst?.world?.gameLayer == _worldLayer)
        {
            foreach (int source in Biomes)
            {
                var shrine = Shrines[source];
                if (!IsActiveShrine(shrine)) continue;
                int index = shrine.Shop.currentItemIndex;
                if (index is < 1 or > Policy.ArtefactsPerBiome) continue;
                var pos = shrine.Root.transform.position;
                entries.Add(new ShrineSyncEntry((byte)source, (byte)index, pos.x, pos.y, pos.z, shrine.HalfWidth));
            }
        }
        return new ShrineSyncState(0, _land, _biome, enabled, entries.ToArray());
    }

    private static bool ValidateClientPurchase(ShrinePurchaseRequest request)
    {
        var managers = Managers.Inst;
        if (!HasWorldAuthority() || !Enabled || ChallengeData.Current != null || request.PayerPlayerId != 1
            || request.Land != _land || managers?.game?.currentLand != _land
            || managers?.world?.gameLayer != _worldLayer || CampaignSaveData.current?.BiomeIndex != _biome
            || !IsActiveShrine(Shrines[request.SourceBiome])) return false;
        bool supported = request.SourceBiome != Policy.EgyptBiomeIndex
            || LoadedBiomes[Policy.EgyptBiomeIndex] && HasFullItemSet(Policy.EgyptBiomeIndex);
        if (!supported || !Policy.IsNativeItem(request.ItemType, request.SourceBiome, true)) return false;
        var kingdom = managers.kingdom;
        var buyer = kingdom?.playerTwo;
        if (buyer == null || !buyer.gameObject.activeInHierarchy
            || (kingdom.playerOne != null && (int)kingdom.playerOne.equippedItemOfPower == request.ItemType))
            return false;
        var item = (ItemOfPower.ItemType)request.ItemType;
        if (buyer.equippedItemOfPower == item
            || BiomeHolder.Inst?.curBiomeAssets?.GetItemOfPowerByType(item) == null)
            return false;
        // Apply on the host so SendSetItem (gated on IsClientPresent) replicates natively and registers its RPC header.
        ArtefactOrbitRuntime.PrepareHostForeignShrineEquip(buyer, request.ItemType, out int oldItem, out float oldCd);
        try
        {
            buyer.equippedItemOfPower = item;
            if (buyer.equippedItemOfPower != item) return false;
            ArtefactOrbitRuntime.CompleteHostForeignShrineEquip(buyer, oldItem, oldCd, request.ItemType);
            return true;
        }
        finally { ArtefactOrbitRuntime.CancelHostForeignShrineEquip(buyer); }
    }

    private static void ReconcileClientMirror()
    {
        var desired = _clientDesiredState;
        var managers = Managers.Inst;
        var game = managers?.game;
        var layer = managers?.world?.gameLayer;
        if (!Enabled || ChallengeData.Current != null || desired == null || !desired.Enabled || game == null
            || desired.Land != game.currentLand || desired.Biome != CampaignSaveData.current?.BiomeIndex
            || (!ArtefactOrbitRuntime.IsPlaying(game.state) && game.state != Game.State.Menu)
            || layer == null || !layer.gameObject.activeInHierarchy)
        {
            if (_land >= 0 || _pendingClientPurchase != null) ClearShrines();
            return;
        }

        if (!HasLoadedForeignAssets(desired.Biome, managers.pools))
        {
            InjectItems(BiomeHolder.Inst?.curBiomeAssets, force: true);
            RegisterPools(managers.pools, force: true);
        }
        if (_worldLayer != layer || _land != desired.Land || _biome != desired.Biome)
        {
            RetireAll();
            (_worldLayer, _land, _biome) = (layer, desired.Land, desired.Biome);
        }
        FindMissingShrines();
        int sources = 0;
        foreach (var entry in desired.Entries)
        {
            int source = entry.SourceBiome;
            var prefab = ShrineAssets[source];
            if (!entry.Active || !IsSupported(source) || prefab == null || !HasReadyItems(source)) continue;
            sources |= 1 << source;
            if (!ArtefactOrbitRuntime.IsPlaying(game.state)) continue;

            var pos = new Vector3(entry.X, entry.Y, entry.Z);
            var shrine = Shrines[source];
            if (shrine != null && (shrine.Root == null || shrine.Shop == null
                || (shrine.Root.transform.position - pos).sqrMagnitude > 0.01f * 0.01f
                || shrine.HalfWidth != entry.HalfWidth))
            {
                Retire(source);
                shrine = null;
            }
            if (shrine == null)
            {
                Stage(source, prefab, layer, pos, entry.HalfWidth);
                if (Shrines[source] is { } staged) staged.PendingItemIndex = entry.ItemIndex;
                continue;
            }

            shrine.PendingItemIndex = entry.ItemIndex;
            bool activating = shrine.StagingParent != null;
            bool busy = !activating && IsShrineBusy(shrine.Shop, source);
            try
            {
                if (activating) Activate(shrine, layer);
                if (activating || (!busy && shrine.Shop.currentItemIndex != shrine.PendingItemIndex))
                {
                    shrine.Shop.currentItemIndex = shrine.PendingItemIndex;
                    shrine.Shop.SetActiveGameObject();
                }
            }
            catch (Exception e)
            {
                Retire(source);
                Report("Shrine mirror update failed for biome " + source + ": " + e.Message);
            }
        }
        foreach (int source in Biomes)
            if ((sources & (1 << source)) == 0) Retire(source);
    }

    private static bool HasWorldAuthority()
#if IL2CPP
        => Il2CppFastRead.HasWorldAuth();
#else
        => NetworkBigBoss.HasWorldAuth;
#endif

    private static bool HasReadyItems(int biome)
    {
        int first = Policy.FirstItem(biome, EgyptAvailable);
        for (int i = first; i < first + Policy.ArtefactsPerBiome; i++)
            if (!ReadyItems[i]) return false;
        return true;
    }

    private static bool Fits(float x, float width, float left, float right,
        List<HeroShopPlacement.Interval> exclusions)
    {
        if (!Policy.InsideTown(x, width, left, right)) return false;
        foreach (var exclusion in exclusions)
            if (Policy.Overlaps(x, width, exclusion.Low, exclusion.High)) return false;
        return true;
    }

    private static List<HeroShopPlacement.Interval> CollectExclusions(PayableManager payables, float castleX, Transform self)
    {
        var exclusions = new List<HeroShopPlacement.Interval>();
        void Add(float x, float width) => exclusions.Add(new HeroShopPlacement.Interval(x - width, x + width));

        Add(castleX, 3f);
        var all = payables.AllPayables;
        for (int i = 0; all != null && i < all.Length; i++)
        {
            var payable = all[i];
            if (payable == null || self != null && payable.transform.IsChildOf(self)) continue;
            float distance = payable.payablePlacementExclusionDistance;
            if (distance < Policy.ShrineClearance
                && (payable.GetComponent<Merchant>() != null || payable.GetComponent<PayableShop>() != null))
                distance = Policy.ShrineClearance;
            if (distance > 0f) Add(payable.PayableExclusionPoint(), distance);
        }
        var blockers = payables._allBlockers;
        for (int i = 0; blockers != null && i < blockers.Count; i++)
        {
            var blocker = blockers[i];
            if (blocker != null && (self == null || !blocker.transform.IsChildOf(self)))
                Add(blocker.GetExclusionPoint(), blocker.exclusionDistance);
        }
        foreach (var sibling in Shrines)
            if (sibling?.Root != null && sibling.Root.transform != self)
                Add(sibling.Root.transform.position.x, sibling.HalfWidth);
        return exclusions;
    }

    private static void Stage(int source, ChangeItemOfPowerShop prefab, Transform layer, Vector3 position, float width)
    {
        var parent = new GameObject("KEM_ForeignShrineStaging");
        parent.SetActive(false);
        parent.transform.SetParent(layer, false);
        try
        {
            var root = Object.Instantiate(prefab.gameObject, position, Quaternion.identity, parent.transform);
            var shop = root.GetComponent<ChangeItemOfPowerShop>();
            if (shop == null || root.GetComponent<WorkableBuilding>() == null
                || root.GetComponent<ConstructionBuildingComponent>() == null)
                throw new InvalidOperationException("The shrine prefab is missing a required shop or construction component.");
            root.name = "KEM_ForeignShrine_" + source;
            Strip<Persistent>(root);
            Strip<CRPCStamp>(root);
            Strip<ShopTag>(root);
            Strip<QuestCompletedEnabler>(root);
#if KTC_GAME_248 || KTC_GAME_250
            Strip<QuestCompletedEnablerMP>(root);
            Strip<QuestStepEnabler>(root);
#endif
            foreach (var construction in root.GetComponentsInChildren<ConstructionBuildingComponent>(true))
            {
                construction._statToIncrementOnBuilt = 0;
                construction._buildingCompleteSound = null;
                construction._buildingCompleteAddSound = null;
            }
            var shrine = new Shrine
            {
                Root = root, Shop = shop, StagingParent = parent, HalfWidth = width,
                RootId = root.GetInstanceID(), ShopId = shop.GetInstanceID()
            };
            ShrineRoots.Add(shrine.RootId);
            ShrineComponents.Add(shrine.ShopId);
            Shrines[source] = shrine;
        }
        catch (Exception e)
        {
            Object.Destroy(parent);
            Report("Shrine staging failed for biome " + source + ": " + e.Message);
        }
    }

    private static void Strip<T>(GameObject root) where T : Component
    {
        foreach (var component in root.GetComponentsInChildren<T>(true))
            Object.Destroy(component);
    }

    private static void Activate(Shrine shrine, Transform layer)
    {
        // Destroy is deferred by Unity. The staged hierarchy has stayed inactive across a frame.
        var root = shrine.Root;
        root.transform.SetParent(layer, true);
        Object.Destroy(shrine.StagingParent);
        shrine.StagingParent = null;
        if (!root.activeSelf) root.SetActive(true);
        root.GetComponent<WorkableBuilding>().CompleteConstruction();
        foreach (var light in root.GetComponentsInChildren<Light>(true))
        {
            light.gameObject.SetActive(true);
            light.enabled = true;
        }
        SyncEngine.NotifyHostDirty();
    }

    private static void Retire(int biome)
    {
        var shrine = Shrines[biome];
        if (shrine == null) return;
        if (_pendingClientPurchase?.Request.SourceBiome == biome) CancelClientPurchase();
        Shrines[biome] = null;
        if (shrine.Root != null)
        {
            shrine.Root.SetActive(false);
            Object.Destroy(shrine.Root);
        }
        if (shrine.StagingParent != null) Object.Destroy(shrine.StagingParent);
        Retired.Add(shrine);
        SyncEngine.NotifyHostDirty();
    }

    private static void ForgetRetired()
    {
        for (int i = Retired.Count - 1; i >= 0; i--)
        {
            var shrine = Retired[i];
            if (shrine.Root != null) continue;
            ShrineRoots.Remove(shrine.RootId);
            ShrineComponents.Remove(shrine.ShopId);
            Retired.RemoveAt(i);
        }
    }

    private static void RetireAll()
    {
        foreach (int biome in Biomes) Retire(biome);
        ForgetRetired();
    }

    internal static void OnPrepareUnload()
    {
        try { Clear(); }
        finally
        {
            Array.Clear(Items, 0, Items.Length);
            Array.Clear(ShrineAssets, 0, ShrineAssets.Length);
            Array.Clear(LoadedBiomes, 0, LoadedBiomes.Length);
            Array.Clear(ReadyItems, 0, ReadyItems.Length);
            OwnedPools.Clear();
            PoolTemplates = null;
            _registeredPoolsManager = null;
            _searchedShrines = false;
        }
    }

    internal static void Clear()
    {
        ArtefactOrbitMonument.Clear();
        ArtefactOrbitRuntime.Clear();
        SyncEngine.OnSessionReset();
        _clientDesiredState = null;
        _clientMirrorDirty = false;
        ClearShrines();
        Array.Clear(ItemSprites, 0, ItemSprites.Length);
        Array.Clear(ItemMaterials, 0, ItemMaterials.Length);
        Array.Clear(OrbitVisuals, 0, OrbitVisuals.Length);
        Array.Clear(OrbitVisualAttempted, 0, OrbitVisualAttempted.Length);
        if (_orbitDefault != null) Object.Destroy(_orbitDefault);
        _orbitEmissive = _orbitAdditive = _orbitDefault = null;
        _orbitGlow = null;
        _orbitGlowSearched = _orbitGlowHadSprite = _orbitGlowHadAdditive = _orbitDefaultMissing = false;
        _itemSwitchSound = null;
    }

    private static void ClearShrines()
    {
        if (_pendingClientPurchase != null) CancelClientPurchase();
        RetireAll();
        _worldLayer = null;
        _land = _biome = -1;
        _nextPlacementCheck = 0;
        SyncEngine.NotifyHostDirty();
    }

    internal static bool IsForeignShrine(Component shop)
        => ShrineComponents.Count != 0 && shop != null && ShrineComponents.Contains(shop.GetInstanceID());

    private static void BeginClientPurchase(Payable payable)
    {
        var player = payable.interactingPlayer;
        if (_pendingClientPurchase != null && (player != null && player.Pointer == _pendingClientPurchase.PlayerPtr
            || payable.Pointer == _pendingClientPurchase.ShopPtr))
            CancelClientPurchase();
        else if (TryBeginClientPurchase(payable, player))
            return;

        payable.forceBlockPayment = false;
        RefundFloatingCoins(player);
    }

    private static bool TryBeginClientPurchase(Payable payable, Player player)
    {
        var managers = Managers.Inst;
        if (player == null || !player.hasLocalAuthority || player.playerId != 1 || !Enabled
            || ChallengeData.Current != null || managers?.game?.currentLand != _land
            || managers?.world?.gameLayer != _worldLayer || CampaignSaveData.current?.BiomeIndex != _biome)
            return false;

        foreach (int source in Biomes)
        {
            var shrine = Shrines[source];
            if (!IsActiveShrine(shrine) || shrine.Shop.Pointer != payable.Pointer) continue;
            var shop = shrine.Shop;
            var items = shop._allItemsOfPower;
            int index = shop.currentItemIndex;
            if (items == null || index < 1 || index >= items.Count) return false;
            int item = (int)items[index];
            if (!Policy.IsNativeItem(item, source, EgyptAvailable)) return false;

            var floating = player._floatingCurrency;
            var coins = new DroppableCurrency[floating?.Count ?? 0];
            for (int i = 0; i < coins.Length; i++)
            {
#if MONO
                var coin = floating[i] as DroppableCurrency;
#else
                var coin = floating[i]?.TryCast<DroppableCurrency>();
#endif
                if (coin == null || coin.CurrencyType != CurrencyType.Coins) return false;
                coins[i] = coin;
            }
            if (!SyncEngine.TryBeginPurchase(_land, (byte)source, (byte)item, 1, UnityEngine.Time.unscaledTime, out uint reqId))
                return false;

            _pendingClientPurchase = new ClientPurchase
            {
                Request = new ShrinePurchaseRequest(reqId, _land, (byte)source, (byte)item, 1),
                Shop = shop, ShopPtr = shop.Pointer, Player = player, PlayerPtr = player.Pointer, Coins = coins
            };
            // Player completes and clears its floating list as soon as TransactionComplete returns.
            // Keep this payment's coins out of that list until its arbiter reply is consumed.
            floating?.Clear();
            payable.forceBlockPayment = true;
            return true;
        }
        return false;
    }

    private static bool IsShrineBusy(ChangeItemOfPowerShop shop, int source)
    {
        if (_pendingClientPurchase?.Request.SourceBiome == source) return true;
        if (shop.interactingPlayer != null) return true;
        var kingdom = Managers.Inst?.kingdom;
        return IsPlayerAtShop(kingdom?.playerOne, shop) || IsPlayerAtShop(kingdom?.playerTwo, shop);
    }

    private static bool IsPlayerAtShop(Player player, ChangeItemOfPowerShop shop)
        => player != null && ((player._payState is Player.PayState.Holding or Player.PayState.Transaction
                && player.selectedPayable != null && player.selectedPayable.Pointer == shop.Pointer)
            || (player._payState == Player.PayState.Completed
                && player._completingPayable != null && player._completingPayable.Pointer == shop.Pointer));

    private static void ApplyPurchaseOutcome(Sync.PendingPurchaseOutcome outcome)
    {
        var pending = TakeClientPurchase();
        if (pending == null) return;

        var request = outcome.Request;
        var shop = pending.Shop;
        var player = pending.Player;
        var managers = Managers.Inst;
        if (outcome.Status == Sync.PurchaseStatus.Approved && request.Equals(pending.Request)
            && IsActiveShrine(Shrines[request.SourceBiome]) && shop != null && shop.Pointer == pending.ShopPtr
            && player != null && player.Pointer == pending.PlayerPtr
            && player.hasLocalAuthority && Enabled && ChallengeData.Current == null && _land == request.Land
            && managers?.game?.currentLand == _land && managers?.world?.gameLayer == _worldLayer
            && CampaignSaveData.current?.BiomeIndex == _biome && HasReadyItems(request.SourceBiome))
        {
            var items = shop._allItemsOfPower;
            for (int i = 1; items != null && i < items.Count; i++)
            {
                if ((int)items[i] != request.ItemType) continue;
                int previousIndex = shop.currentItemIndex;
                shop.interactingPlayer = player;
                shop.currentItemIndex = i;
                try
                {
                    shop.PerformPay();
                    ConsumePendingCoins(pending);
                }
                finally
                {
                    if (shop != null)
                    {
                        if (shop.interactingPlayer != null && shop.interactingPlayer.Pointer == pending.PlayerPtr)
                            shop.interactingPlayer = null;
                        var current = Shrines[request.SourceBiome];
                        shop.currentItemIndex = current != null && current.PendingItemIndex is >= 1 and <= Policy.ArtefactsPerBiome
                            ? current.PendingItemIndex : previousIndex;
                        shop.SetActiveGameObject();
                    }
                }
                return;
            }
        }
        // If host's native SendSetItem already delivered the approved item before timeout fired, consume instead of refunding.
        if (outcome.Status == Sync.PurchaseStatus.TimedOut && request.Equals(pending.Request)
            && player != null && player.Pointer == pending.PlayerPtr
            && (int)player.equippedItemOfPower == request.ItemType)
        {
            ConsumePendingCoins(pending);
            return;
        }
        RefundPendingCoins(pending);
    }

    private static void ConsumePendingCoins(ClientPurchase pending)
    {
        foreach (var coin in pending.Coins)
            if (coin != null) coin.PayableTransactionComplete();
    }

    private static ClientPurchase TakeClientPurchase()
    {
        var pending = _pendingClientPurchase;
        _pendingClientPurchase = null;
        if (pending?.Shop != null && pending.Shop.Pointer == pending.ShopPtr)
            pending.Shop.forceBlockPayment = false;
        return pending;
    }

    private static void CancelClientPurchase()
    {
        SyncEngine.CancelPendingPurchase();
        var pending = TakeClientPurchase();
        if (pending != null) RefundPendingCoins(pending);
    }

    private static void OnClientSessionCleared()
    {
        _clientDesiredState = null;
        _clientMirrorDirty = false;
        ClearShrines();
    }

    private static void RefundFloatingCoins(Player player)
    {
        if (player != null && player.hasLocalAuthority && player._floatingCurrency?.Count > 0)
        {
            player.CancelTransaction();
            player.DropFloatingCurrency();
        }
    }

    private static void RefundPendingCoins(ClientPurchase pending)
    {
        var layer = Managers.Inst?.world?.gameLayer;
        int missingCoins = 0;
        foreach (var coin in pending.Coins)
        {
            if (coin != null && layer != null) coin.DropFromIndicator();
            else missingCoins++;
        }
        var player = pending.Player;
        if (missingCoins > 0 && player != null && player.Pointer == pending.PlayerPtr)
            player.wallet?.AddCurrency(CurrencyType.Coins, missingCoins);
    }

    [HarmonyPatch(typeof(BiomeSpecificAssets), nameof(BiomeSpecificAssets.InitializeAssets))]
    internal static class AssetsPatch
    {
        private static void Postfix(BiomeSpecificAssets __instance) => InjectItems(__instance);
    }

    [HarmonyPatch(typeof(ItemOfPower), "OnEnable")]
    internal static class CastAnimationPatch
    {
        private static void Postfix(ItemOfPower __instance) => ApplyCastAnimation(__instance);
    }

    [HarmonyPatch(typeof(Buffable), nameof(Buffable.ActivateBuff))]
    internal static class CitizenBuffPatch
    {
        private static void Prefix(Buffable __instance, BuffData __0) => AllowCitizenBuff(__instance, __0);
    }

    [HarmonyPatch(typeof(PoolManager), "InitPools")]
    internal static class PoolPatch
    {
        private static void Prefix(PoolManager __instance) => BeforePoolRebuild(__instance);

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(PoolManager __instance) => RegisterPools(__instance);
    }

#if ANDROID
    [HarmonyPatch(typeof(World), nameof(World.OnLevelLoaded))]
    internal static class PoolActivationPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix() => RegisterPools(Managers.Inst?.pools);
    }
#endif

    [HarmonyPatch]
    internal static class ShopPlannerPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(ShopPlanner), nameof(ShopPlanner.AddShop), new[] { typeof(GameObject) });
            yield return AccessTools.Method(typeof(ShopPlanner), nameof(ShopPlanner.RemoveShop), new[] { typeof(GameObject) });
        }

        private static bool Prefix(GameObject __0)
            => ShrineRoots.Count == 0 || __0 == null || !ShrineRoots.Contains(__0.GetInstanceID());
    }

    [HarmonyPatch(typeof(ChangeItemOfPowerShop), "UpdateShrineVisuals")]
    internal static class ShrineVisualPatch
    {
        private static bool Prefix(ChangeItemOfPowerShop __instance)
        {
            if (!IsForeignShrine(__instance)) return true;
            bool online = NetworkBigBoss.IsOnline;
            if (online && !HasWorldAuthority()) return false;
            __instance.currentItemIndex = Policy.NextShrineItem(__instance.currentItemIndex);
            __instance.SetActiveGameObject();
            if (online) SyncEngine.NotifyHostDirty();
            var position = __instance.transform.position;
            if (__instance.glowHeadSound != null) __instance.glowHeadSound.Play(position);
            if (__instance.glowLoopEmitter == null && __instance.glowLoopSound != null)
                __instance.glowLoopEmitter = __instance.glowLoopSound.Play(position);
            return false;
        }
    }

    [HarmonyPatch(typeof(Payable), "TransactionComplete")]
    internal static class ShrinePaymentPatch
    {
        private static bool Prefix(Payable __instance)
        {
            if (!NetworkBigBoss.IsOnline) return true;
#if BIE || ANDROID
            if (ZhugeRuntime.IsZhugePayable(__instance))
            {
                if (HasWorldAuthority()) __instance.PerformPay();
                else ZhugeRuntime.BeginClientPurchase(__instance);
                return false;
            }
            if (FarmPastureRuntime.IsPasturePayable(__instance))
            {
                if (HasWorldAuthority()) __instance.PerformPay();
                else FarmPastureRuntime.BeginClientPurchase(__instance);
                return false;
            }
            if (CoinCourierShop.IsShopPayable(__instance))
            {
                if (HasWorldAuthority()) __instance.PerformPay();
                else CoinCourierShop.BeginClientPurchase(__instance);
                return false;
            }
            if (HeavyShieldShopShell.IsShopPayable(__instance))
            {
                if (HasWorldAuthority()) __instance.PerformPay();
                else HeavyShieldShopShell.BeginClientPurchase(__instance);
                return false;
            }
            if (MusketeerShop.IsShopPayable(__instance))
            {
                if (HasWorldAuthority()) __instance.PerformPay();
                else MusketeerShop.BeginClientPurchase(__instance);
                return false;
            }
            if (HeroShop.IsShopPayable(__instance))
            {
                if (HasWorldAuthority()) __instance.PerformPay();
                else HeroShop.BeginClientPurchase(__instance);
                return false;
            }
#endif
            if (ArtefactOrbitMonument.IsMonumentPayable(__instance))
            {
                if (HasWorldAuthority()) __instance.PerformPay();
                else ArtefactOrbitMonument.BeginClientPurchase(__instance);
                return false;
            }
            if (!IsForeignShrine(__instance)) return true;
            if (HasWorldAuthority()) __instance.PerformPay();
            else BeginClientPurchase(__instance);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class ShrinePaymentRpcPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Payable), "SendInteractingPlayer", new[] { typeof(int) });
            yield return AccessTools.Method(typeof(Payable), "SendTransactionStarted", new[] { typeof(Player) });
        }

        private static bool Prefix(Payable __instance)
            => !IsForeignShrine(__instance) && !ArtefactOrbitMonument.IsMonumentPayable(__instance)
#if BIE || ANDROID
                && !HeroShop.IsShopPayable(__instance) && !MusketeerShop.IsShopPayable(__instance)
                && !HeavyShieldShopShell.IsShopPayable(__instance) && !CoinCourierShop.IsShopPayable(__instance)
                && !ZhugeRuntime.IsZhugePayable(__instance) && !FarmPastureRuntime.IsPasturePayable(__instance)
#endif
                ;
    }
}
