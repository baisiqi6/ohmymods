using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;
#if ANDROID
using Il2CppCoatsink.Common;
#else
using Coatsink.Common;
#endif
#if ANDROID
using PayAction = Il2CppSystem.Action<Il2Cpp.Player>;
#elif IL2CPP
using PayAction = Il2CppSystem.Action<Player>;
#else
using PayAction = System.Action<Player>;
#endif
#if IL2CPP
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
#endif
using Policy = KingdomEnhancedMod.CitizenSettlementPolicy;
using Codec = KingdomEnhancedMod.CitizenSettlementSyncCodec;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class CitizenSettlementApi
{
    internal readonly struct SettlementSnapshot
    {
        internal readonly int Key, Level;
        internal readonly float WorldX, WellWorldX, LeftStallWorldX, RightStallWorldX;
        internal readonly bool IsSheltered;

        internal SettlementSnapshot(int key, float x, int level, bool sheltered)
        {
            Key = key; WorldX = x; Level = level; IsSheltered = sheltered;
            WellWorldX = x + Policy.WellOffsetX;
            LeftStallWorldX = x + Policy.LeftStallOffsetX;
            RightStallWorldX = x + Policy.RightStallOffsetX;
        }
    }

    internal static int TryGetSettlements(List<SettlementSnapshot> dest) => PatchWorld_CitizenSettlement.CopySettlements(dest);
    internal static bool TryGetSettlementLevel(CitizenHousePayable house, out int level)
        => PatchWorld_CitizenSettlement.TryGetLevel(house, out level);
}

internal static class PatchWorld_CitizenSettlement
{
    private sealed class Slot
    {
        internal CitizenHousePayable House;
        internal int Key, Level = 1, NativeCount, SignPrice, BuildingFrame = -1;
        internal uint RemoteRevision;
        internal float HouseX, NativeCooldown, LastKnownProgress, LastWellFeedback = -10f, GroundY, ReferenceZ;
        internal float VisualOffsetX, SignOffset;
        internal PayableBlocker Blocker;
        internal Vector3 NativePosition;
        internal bool Sheltered, Applied, ReferenceChecked, ResolvedInPlaying, DropActive;
        internal SpriteRenderer Building, Reference, Sign;
        internal GameObject Root, SignRoot, Drop;
        internal SpriteRenderer DropRenderer;
        internal float DropStarted;
        internal Material Material;
        internal CustomShopLighting Lighting;
        internal CitizenSettlementUpgradeOwner Owner;
        internal PayableComponent Payable;
        internal PayAction Callback, Started;
        internal readonly List<SpriteRenderer> Hidden = new();
        internal readonly List<(SpriteRenderer Renderer, int Order)> CitizenOrders = new();
        internal readonly HashSet<int> InitializedCitizens = new();
    }

    private sealed class PendingPurchase
    {
        internal Codec.PurchaseRequest Request;
        internal Player Player;
        internal Wallet Wallet;
        internal int Price;
        internal float RetryAt;
    }

    private sealed class RemoteArm
    {
        internal uint Id;
        internal int Land, Key, Level, Price, InitialCoins;
        internal float Deadline;
    }

    private static readonly Dictionary<IntPtr, Slot> Slots = new();
    private static readonly List<Slot> OrderedSlots = new();
    private static readonly List<Slot> LayoutSlots = new();
    private static readonly Dictionary<IntPtr, Slot> Owners = new();
    private static readonly Dictionary<IntPtr, Slot> Payables = new();
    private static readonly Dictionary<int, Codec.Settlement> Remote = new();
    private static readonly Dictionary<uint, Codec.PurchaseResult> Receipts = new();
    private static readonly Queue<Codec.PurchaseRequest> ArmRequests = new();
    private static readonly Queue<Codec.PurchaseRequest> Requests = new();
    private static readonly List<Codec.Settlement> SnapshotRows = new();
    private static readonly List<Peasant> LeisurePeasants = new();
    private static bool _leisurePeasantsScanned;
    private static Codec.Settlement[][] _pages;
    private static PendingPurchase _pending;
    private static Codec.PurchaseResult? _receivedResult;
    private static (uint Id, bool Approved)? _receivedArmResult;
    private static RemoteArm _remoteArm;
    private static Slot _armSlot;
    private static Player _armPayer;
    private static uint _armId;
    private static int _armPrice;
    private static bool _armAuthorized;
    private static float _armDeadline;
    private static Sprite[] _frames, _signs;
    private static Texture2D _atlas, _signTexture, _dropTexture;
    private static Sprite _dropSprite;
    private static bool _registered, _seeded, _dirty = true, _wasOnline;
    private static int _land = -1, _generation;
    private static uint _revision, _remoteRevision, _assemblingRevision, _requestId;
    private static float _nextSafety, _nextLeisure, _nextPeasantScan, _nextSnapshot, _nextBindCheck;
    private static Transform _layer;

    private static bool Enabled => ModConfig.Enabled?.Value == true && ModConfig.CitizenSettlementEnabled?.Value == true;
    private static bool Host => CitizenSettlementPersistence.Host;

#if IL2CPP
    private static float ReadTimeNow() =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.TimeNow :
#endif
        Il2CppFastRead.TimeNow();

    private static float ReadUnscaledTime() =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.UnscaledTime :
#endif
        Il2CppFastRead.UnscaledTimeNow();

    private static float ReadDeltaTime() =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.DeltaTime :
#endif
        Il2CppFastRead.DeltaTime();

    private static float ReadTimeScale() =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.TimeScale :
#endif
        Il2CppFastRead.TimeScale();

    private static Managers ReadManagers() =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.Managers :
#endif
        Il2CppFastRead.ManagersInst();

    private static Transform ReadGameLayer(Managers managers) =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.Layer :
#endif
        managers?.world?.gameLayer;

    private static Game ReadGame(Managers managers) =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.Game :
#endif
        managers?.game;

    private static Kingdom ReadKingdom(Managers managers) =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.Kingdom :
#endif
        managers?.kingdom;

    private static bool ReadOnline() =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.IsOnline :
#endif
        Il2CppFastRead.IsOnline();

    private static bool ReadClientCaughtUp() => Il2CppFastRead.HasClientCaughtUp();
    private static bool ReadClientPresent() => Il2CppFastRead.IsClientPresent();

    private static bool ReadSaving() =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.IsSavingGame :
#endif
        Il2CppFastRead.IsSavingGame();

    private static bool ReadActive(Behaviour behaviour) => behaviour != null && Il2CppFastRead.BehaviourActiveAndEnabled(behaviour);
    private static float ReadX(Component component) => Il2CppFastRead.ComponentPosition(component).x;

    private static int ReadLand(Game game) => game != null ? Il2CppFastRead.CurrentLand(game) : -1;

    private static Game.State ReadGameState(Game game) =>
#if !ANDROID
        FrameWorldContext.Frame >= 0 ? FrameWorldContext.State : Il2CppFastRead.GameState(game);
#else
        Il2CppFastRead.GameState(game);
#endif

    private static int ResolveFieldOffset<T>(string name)
    {
        try
        {
            IntPtr type = Il2CppClassPointerStore<T>.NativeClassPtr;
            if (type == IntPtr.Zero)
            {
                RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
                type = Il2CppClassPointerStore<T>.NativeClassPtr;
            }
            IntPtr field = type == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(type, name);
            return field == IntPtr.Zero ? -1 : checked((int)IL2CPP.il2cpp_field_get_offset(field));
        }
        catch { return -1; }
    }

    private static class HouseFieldOffsets
    {
        internal static readonly int SpawnProgress = ResolveFieldOffset<CitizenHousePayable>("<_timePassedSinceLastSpawn>k__BackingField");
        internal static readonly int AvailableCitizens = ResolveFieldOffset<CitizenHousePayable>("<_numberOfAvailableCitizens>k__BackingField");
    }

    private static class SteedFieldOffsets
    {
        internal static readonly int Stamina = ResolveFieldOffset<Steed>("<Stamina>k__BackingField");
    }

    private static class CampaignFieldOffsets
    {
        internal static readonly int FurthestUnlockedTech = ResolveFieldOffset<CampaignSaveData>("furthestUnlockedTech");
    }

    private static unsafe bool TryReadField<TValue>(Il2CppObjectBase obj, int offset, out TValue value)
        where TValue : unmanaged
    {
        value = default;
        if (offset <= 0 || ReferenceEquals(obj, null)) return false;
        IntPtr ptr = obj.Pointer;
        if (ptr == IntPtr.Zero) return false;
        value = Unsafe.ReadUnaligned<TValue>((byte*)ptr + offset);
        GC.KeepAlive(obj);
        return true;
    }

    private static float ReadSpawnProgress(CitizenHousePayable house)
        => TryReadField(house, HouseFieldOffsets.SpawnProgress, out float value) ? value : house._timePassedSinceLastSpawn;

    private static int ReadAvailableCitizens(CitizenHousePayable house)
        => TryReadField(house, HouseFieldOffsets.AvailableCitizens, out int value) ? value : house._numberOfAvailableCitizens;

    private static float ReadSteedStamina(Steed steed)
        => TryReadField(steed, SteedFieldOffsets.Stamina, out float value) ? value : steed.Stamina;

    private static void ReadTechUnlocked(Kingdom kingdom, out bool stone, out bool iron)
    {
        stone = iron = false;
        if (kingdom == null) return;
        if (!Il2CppFastRead.HasWorldAuth())
        {
            stone = kingdom.clientsideStoneTechCapture;
            iron = kingdom.clientsideIronTechCapture;
            return;
        }
#if !ANDROID
        FrameWorldContext.SaveObservation save = default;
        bool hasSave = FrameWorldContext.Frame >= 0 && FrameWorldContext.TryGetSave(out save);
        var campaign = hasSave ? save.Campaign : CampaignSaveData.current;
        var global = hasSave ? save.Global : GlobalSaveData._loaded;
#else
        var campaign = CampaignSaveData.current;
        var global = GlobalSaveData._loaded;
#endif
        int age = campaign != null && TryReadField(campaign, CampaignFieldOffsets.FurthestUnlockedTech, out int rawTech)
            ? rawTech : (int)(campaign?.FurthestUnlockedTech ?? TechnologyAge.None);
        if (global != null && global._currentChallenge != 0)
        {
            var challenge = ChallengeData.Current;
            if (challenge != null) age = Math.Max(age, (int)challenge.unlockedTechAge);
        }
        stone = age >= (int)TechnologyAge.Stone;
        iron = age >= (int)TechnologyAge.Iron;
    }
#else
    private static float ReadTimeNow() => FrameWorldContext.Frame >= 0 ? FrameWorldContext.TimeNow : Time.time;
    private static float ReadUnscaledTime() => FrameWorldContext.Frame >= 0 ? FrameWorldContext.UnscaledTime : Time.unscaledTime;
    private static float ReadDeltaTime() => FrameWorldContext.Frame >= 0 ? FrameWorldContext.DeltaTime : Time.deltaTime;
    private static float ReadTimeScale() => FrameWorldContext.Frame >= 0 ? FrameWorldContext.TimeScale : Time.timeScale;
    private static Managers ReadManagers() => FrameWorldContext.Frame >= 0 ? FrameWorldContext.Managers : Managers.Inst;
    private static Transform ReadGameLayer(Managers managers) => FrameWorldContext.Frame >= 0 ? FrameWorldContext.Layer : managers?.world?.gameLayer;
    private static Game ReadGame(Managers managers) => FrameWorldContext.Frame >= 0 ? FrameWorldContext.Game : managers?.game;
    private static Kingdom ReadKingdom(Managers managers) => FrameWorldContext.Frame >= 0 ? FrameWorldContext.Kingdom : managers?.kingdom;
    private static bool ReadOnline() => FrameWorldContext.Frame >= 0 ? FrameWorldContext.IsOnline : NetworkBigBoss.IsOnline;
    private static bool ReadClientCaughtUp() => NetworkBigBoss.HasClientCaughtUp;
    private static bool ReadClientPresent() => NetworkBigBoss.IsClientPresent;
    private static bool ReadSaving() => FrameWorldContext.Frame >= 0 ? FrameWorldContext.IsSavingGame : IslandSaveData.isSavingGame;
    private static bool ReadActive(Behaviour behaviour) => behaviour != null && behaviour.isActiveAndEnabled;
    private static float ReadX(Component component) => component.transform.position.x;
    private static int ReadLand(Game game) => game?.currentLand ?? -1;
    private static Game.State ReadGameState(Game game) => FrameWorldContext.Frame >= 0 ? FrameWorldContext.State : game.state;
    private static float ReadSpawnProgress(CitizenHousePayable house) => house._timePassedSinceLastSpawn;
    private static int ReadAvailableCitizens(CitizenHousePayable house) => house._numberOfAvailableCitizens;
    private static float ReadSteedStamina(Steed steed) => steed.Stamina;

    private static void ReadTechUnlocked(Kingdom kingdom, out bool stone, out bool iron)
    {
        stone = kingdom?.StoneBuildingUnlocked == true;
        iron = kingdom?.IronBuildingUnlocked == true;
    }
#endif

    private static bool IsSimulationActive(Managers managers, float scale, bool host)
    {
        var game = ReadGame(managers);
        if (game == null || ReadSaving()) return false;
        var state = ReadGameState(game);
        if (state is Game.State.Intro or Game.State.Playing or Game.State.NetworkClientPlaying) return scale > 0f;
        // Online co-op keeps world simulation running while Host or Client views the pause menu.
        return state == Game.State.Menu && ReadOnline() && (host ? ReadClientPresent() : ReadClientCaughtUp());
    }

    private static int Land => ReadLand(ReadGame(ReadManagers()));
    private static bool Playing => IsSimulationActive(ReadManagers(), ReadTimeScale(), Host);

    internal static int CopySettlements(List<CitizenSettlementApi.SettlementSnapshot> dest)
    {
        dest.Clear();
        if (!Enabled) return 0;
        foreach (var slot in Slots.Values)
            if (ReadActive(slot.House))
                dest.Add(new(slot.Key, SettlementCenterX(slot), slot.Level, slot.Sheltered));
        return dest.Count;
    }

    internal static bool TryGetLevel(CitizenHousePayable house, out int level)
    {
        level = 1;
        if (!Enabled || house == null || !Slots.TryGetValue(house.Pointer, out var slot)) return false;
        level = slot.Level;
        return true;
    }

    private static Slot Observe(CitizenHousePayable house)
    {
        CitizenHallRestock.Observe(house);
        if (house == null || house.citizens == null || house.citizens.Count == 0 || house.citizens[0] == null) return null;
        if (Slots.TryGetValue(house.Pointer, out var slot)) return slot;
        float houseX = ReadX(house);
        slot = new Slot
        {
            House = house, HouseX = houseX, Key = Policy.QuantizeX(houseX),
            NativeCount = house.citizens.Count, NativeCooldown = house._cooldownOfSpawning,
            NativePosition = house.citizens[0].transform.localPosition,
            LastKnownProgress = ReadSpawnProgress(house)
        };
        Slots.Add(house.Pointer, slot);
        _dirty = true;
        return slot;
    }

    private static int ResolveLevel(Slot slot, bool host, int land)
    {
        if (!Enabled) return 1;
        slot.Key = Policy.QuantizeX(slot.HouseX);
        if (host) return land < 0 ? 1 : CitizenSettlementPersistence.GetLevel(land, slot.Key);
        foreach (var row in Remote.Values)
            if (Policy.MatchKey(row.Key, slot.Key)) return row.Level;
        return slot.Level;
    }

    private static void EnsureCapacity(Slot slot, int count)
    {
        var house = slot.House;
        var source = house.citizens[0];
        while (house.citizens.Count < count)
        {
            // Keep new RPC-bearing visual objects outside the native hall hierarchy.
            var holding = new GameObject("KEM_CitizenSlot");
            holding.SetActive(false);
            holding.transform.SetParent(house.transform.parent, false);
            holding.transform.position = source.transform.position;
            var clone = Object.Instantiate(source, holding.transform, true);
            clone.SetActive(false);
            clone.name = "KEM_VisualCitizen";
            var gender = clone.GetComponent<GenderSelector>();
            if (gender != null)
            {
                gender._parentHeaderRef = null;
                gender._genderRPCIndex = -1;
                gender.enabled = false;
            }
            clone.transform.SetParent(house.transform.parent, true);
            Object.Destroy(holding);
            house.citizens.Add(clone);
        }
    }

    private static void InitializeCloneAppearance(Slot slot, int index)
    {
        if (index < slot.NativeCount || index >= slot.House.citizens.Count || slot.InitializedCitizens.Contains(index)) return;
        var clone = slot.House.citizens[index];
        if (clone == null || !clone.activeInHierarchy) return;
        try
        {
            var gender = clone.GetComponent<GenderSelector>();
            if (gender != null)
            {
                var sourceSelector = slot.House.citizens[0].GetComponent<GenderSpriteSelector>();
                var cloneSelector = clone.GetComponent<GenderSpriteSelector>();
                if (sourceSelector != null && cloneSelector != null)
                    cloneSelector._originalSprite = sourceSelector._originalSprite;
                // SkinRecolor.Awake has already chosen this visual citizen's local skin.
                gender.IsFemale = gender.TrySetGender((index & 1) != 0);
            }
        }
        catch (Exception error) { Warn(error); }
        slot.InitializedCitizens.Add(index);
    }

    private static void PositionCitizens(Slot slot, bool refreshSorting = true)
    {
        var house = slot.House;
        float center = SettlementCenterX(slot);
        TryGetWallBounds(ReadKingdom(ReadManagers()), out float? wl, out float? wr);
        for (int i = 0; i < house.citizens.Count; i++)
        {
            var citizen = house.citizens[i];
            if (citizen == null) continue;
            if (slot.Level == 1 && i == 0) citizen.transform.localPosition = slot.NativePosition;
            else
            {
                var position = house.citizens[0].transform.position;
                int layout = house.citizens.Count > 4 ? 3 : slot.Level == 1 ? 2 : slot.Level;
                if (i < Policy.MaxCitizens(layout))
                    position.x = Policy.ClampInsideWalls(center + Policy.CitizenOffset(layout, i), slot.HouseX, wl, wr);
                citizen.transform.position = position;
            }
            if (refreshSorting && slot.Building != null)
                foreach (var renderer in citizen.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    if (!slot.CitizenOrders.Exists(item => item.Renderer == renderer))
                        slot.CitizenOrders.Add((renderer, renderer.sortingOrder));
                    renderer.sortingOrder = Math.Max(renderer.sortingOrder, slot.Building.sortingOrder + 1);
                }
        }
    }

    private static void ShowCitizens(Slot slot)
    {
        for (int i = 0; i < slot.House.citizens.Count; i++)
        {
            var citizen = slot.House.citizens[i];
            bool visible = !slot.Sheltered && i < slot.House._numberOfAvailableCitizens;
            if (citizen != null && citizen.activeSelf != visible) citizen.SetActive(visible);
            if (visible) InitializeCloneAppearance(slot, i);
        }
    }

    private static void ApplyLevel(Slot slot, int level, bool deferBuilding = false)
    {
        slot.Level = level;
        int capacity = Math.Max(Policy.MaxCitizens(level), slot.House._numberOfAvailableCitizens);
        EnsureCapacity(slot, capacity);
        TrimCapacity(slot, capacity);
        slot.House._cooldownOfSpawning = Policy.ComputeCooldown(slot.NativeCooldown, level);
        if (level >= 2)
        {
            if (!deferBuilding) CreateBuilding(slot);
        }
        else RemoveBuilding(slot);
        PositionCitizens(slot);
        slot.Applied = true;
        _dirty = true;
    }

    private static void TrimCapacity(Slot slot, int capacity)
    {
        var citizens = slot.House.citizens;
        for (int i = citizens.Count - 1; i >= Math.Max(slot.NativeCount, capacity); i--)
        {
            var clone = citizens[i];
            citizens.RemoveAt(i);
            slot.InitializedCitizens.Remove(i);
            if (clone != null) { clone.SetActive(false); Object.Destroy(clone); }
        }
    }

    private static bool InsideCitizen(Slot slot, Transform transform)
    {
        foreach (var citizen in slot.House.citizens)
            if (citizen != null && (transform == citizen.transform || transform.IsChildOf(citizen.transform))) return true;
        return false;
    }

    private static void FindReference(Slot slot)
    {
        if (slot.Reference != null || slot.ReferenceChecked) return;
        slot.ReferenceChecked = Playing;
        float largest = 0f;
        foreach (var renderer in slot.House.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (renderer == null || renderer.sprite == null || InsideCitizen(slot, renderer.transform)
                || renderer.GetComponentInParent<CurrencyIndicator>() != null || renderer.GetComponentInParent<LockIndicator>() != null) continue;
            var material = renderer.sharedMaterial;
            if (material == null || !material.name.StartsWith("Pow-Diffuse", StringComparison.Ordinal)) continue;
            var size = renderer.bounds.size;
            float area = size.x * size.y;
            if (area > largest) { largest = area; slot.Reference = renderer; }
        }
        if (slot.Reference == null) return;
        var ground = World.GroundCollider;
        slot.GroundY = Policy.ResolveGroundY(ground != null, ground != null ? ground.bounds.max.y : 0f);
        slot.ReferenceZ = slot.Reference.transform.position.z;
        slot.Material = new Material(slot.Reference.sharedMaterial) { name = "KEM CitizenSettlement Pow-Diffuse" };
        if (slot.Material.HasProperty("_Overlay")) slot.Material.SetColor("_Overlay", Color.clear);
        if (slot.Material.HasProperty("_Flash")) slot.Material.SetFloat("_Flash", 0f);
    }

    private static void LoadArt()
    {
        if (_frames != null) return;
        using var stream = typeof(PatchWorld_CitizenSettlement).Assembly.GetManifestResourceStream("KingdomEnhancedMod.CitizenSettlementAtlas.png");
        if (stream == null) throw new InvalidDataException("CitizenSettlementAtlas.png");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        _atlas = new Texture2D(Policy.AtlasWidth, Policy.AtlasHeight, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        if (!ImageConversion.LoadImage(_atlas, bytes.ToArray(), true) || _atlas.width != Policy.AtlasWidth || _atlas.height != Policy.AtlasHeight)
            throw new InvalidDataException("Citizen settlement atlas dimensions");
        using var signStream = typeof(PatchWorld_CitizenSettlement).Assembly.GetManifestResourceStream("KingdomEnhancedMod.CitizenSettlementSignAtlas.png");
        if (signStream == null) throw new InvalidDataException("CitizenSettlementSignAtlas.png");
        using var signBytes = new MemoryStream();
        signStream.CopyTo(signBytes);
        _signTexture = new Texture2D(Policy.SignAtlasWidth, Policy.SignAtlasHeight, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        if (!ImageConversion.LoadImage(_signTexture, signBytes.ToArray(), true) || _signTexture.width != Policy.SignAtlasWidth || _signTexture.height != Policy.SignAtlasHeight)
            throw new InvalidDataException("Citizen settlement sign atlas dimensions");
        _frames = new Sprite[Policy.FrameCount];
        for (int i = 0; i < _frames.Length; i++)
        {
            var origin = Policy.FrameOrigin(i);
            _frames[i] = Sprite.Create(_atlas, new Rect(origin.X, origin.Y, Policy.FrameWidth, Policy.FrameHeight),
                new Vector2(0.5f, 0f), Policy.PixelsPerUnit);
        }
        _signs = new Sprite[Policy.SignFrameCount];
        for (int i = 0; i < _signs.Length; i++)
        {
            var origin = Policy.SignFrameOrigin(i);
            _signs[i] = Sprite.Create(_signTexture, new Rect(origin.X, origin.Y, Policy.SignFrameWidth, Policy.SignFrameHeight),
                new Vector2(0.5f, 0f), Policy.PixelsPerUnit);
        }
        _dropTexture = new Texture2D(3, 4, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        var blue = new Color32(99, 194, 240, 255);
        _dropTexture.SetPixels32(new Color32[] { default, blue, default, blue, blue, blue, blue, blue, blue, default, blue, default });
        _dropTexture.Apply();
        _dropSprite = Sprite.Create(_dropTexture, new Rect(0, 0, 3, 4), new Vector2(0.5f, 0f), Policy.PixelsPerUnit);
    }

    private static SpriteRenderer AddRenderer(GameObject root, Slot slot, Sprite sprite, int order)
    {
        root.layer = slot.Reference.gameObject.layer;
        var renderer = root.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sharedMaterial = slot.Material;
        renderer.sortingLayerID = slot.Reference.sortingLayerID;
        renderer.sortingOrder = order;
        return renderer;
    }

    private static float SettlementCenterX(Slot slot) => slot.HouseX + (slot.Level >= 2 ? slot.VisualOffsetX : 0f);

    private static bool TryGetWallBounds(Kingdom kingdom, out float? wallLeft, out float? wallRight)
    {
        if (CitizenHallRestock.TryWallBounds(kingdom, out float left, out float right))
        {
            wallLeft = left;
            wallRight = right;
            return true;
        }
        wallLeft = wallRight = null;
        return false;
    }

    private static void RefreshVisualLayouts(Managers managers, Kingdom kingdom)
    {
        LayoutSlots.Clear();
        bool hasUpgraded = false;
        foreach (var slot in Slots.Values)
        {
            if (!ReadActive(slot.House)) continue;
            LayoutSlots.Add(slot);
            hasUpgraded |= slot.Level >= 2;
        }
        if (!hasUpgraded) return;

        bool hasPlayableBounds = WorldBoundsCompat.TryGetPlayableBounds(out float playLeft, out float playRight);
        bool hasWalls = TryGetWallBounds(kingdom, out float? wl, out float? wr);
        var inputs = new Policy.SettlementLayoutInput[LayoutSlots.Count];
        for (int i = 0; i < LayoutSlots.Count; i++)
        {
            var slot = LayoutSlots[i];
            slot.HouseX = ReadX(slot.House);
            float? minBoundX = hasPlayableBounds ? playLeft : null, maxBoundX = hasPlayableBounds ? playRight : null;
            if (hasWalls && slot.HouseX > wl.Value && slot.HouseX < wr.Value)
            {
                minBoundX = minBoundX.HasValue ? Math.Max(minBoundX.Value, wl.Value) : wl.Value;
                maxBoundX = maxBoundX.HasValue ? Math.Min(maxBoundX.Value, wr.Value) : wr.Value;
            }
            inputs[i] = new(slot.Key, slot.HouseX, slot.Level, minBoundX, maxBoundX);
        }
        var offsets = Policy.ComputeCanonicalVisualOffsets(inputs, CollectStaticObstacles(managers, kingdom));
        for (int i = 0; i < LayoutSlots.Count; i++)
        {
            var slot = LayoutSlots[i];
            if (slot.Level < 2) continue;
            float nextOffset = offsets[i];
            if (slot.Root == null)
            {
                slot.VisualOffsetX = nextOffset;
                continue;
            }
            if (!HasActiveSignPayment(slot, kingdom) && Math.Abs(nextOffset - slot.VisualOffsetX) >= 0.05f)
            {
                slot.VisualOffsetX = nextOffset;
                slot.Root.transform.position = new Vector3(SettlementCenterX(slot), slot.GroundY,
                    slot.ReferenceZ + Policy.BuildingZOffset);
            }
            PositionCitizens(slot, refreshSorting: false);
        }
    }

    private static List<Policy.SettlementObstacle> CollectStaticObstacles(Managers managers, Kingdom kingdom)
    {
        var obstacles = new List<Policy.SettlementObstacle>();
        var layer = ReadGameLayer(managers);
        if (layer == null) return obstacles;

        // Canonical layout accounts for every registered hall independently of its current visuals.
        var ownedRoots = new HashSet<IntPtr>();
        foreach (var slot in Slots.Values)
        {
            if (slot.House != null) ownedRoots.Add(slot.House.transform.Pointer);
            if (slot.Root != null) ownedRoots.Add(slot.Root.transform.Pointer);
            if (slot.SignRoot != null) ownedRoots.Add(slot.SignRoot.transform.Pointer);
            if (slot.Drop != null) ownedRoots.Add(slot.Drop.transform.Pointer);
            if (slot.Blocker != null) ownedRoots.Add(slot.Blocker.transform.Pointer);
        }
        foreach (var slot in Owners.Values)
            if (slot.Owner != null) ownedRoots.Add(slot.Owner.transform.Pointer);

        foreach (var farm in layer.GetComponentsInChildren<Farmhouse>(false))
            if (farm != null && farm.gameObject.activeInHierarchy && !IsSettlementObject(farm.transform))
                Add(farm.transform.position.x, Policy.FarmhouseHalfWidth, Policy.ObstaclePriorityHigh);
        foreach (var field in layer.GetComponentsInChildren<Farmland>(false))
            if (field != null && field.gameObject.activeInHierarchy && !IsSettlementObject(field.transform))
                Add(field.transform.position.x, Policy.FarmlandHalfWidth, Policy.ObstaclePriorityHigh);

        var all = managers?.payables?.AllPayables;
        for (int i = 0; all != null && i < all.Length; i++)
        {
            var payable = all[i];
            if (payable == null || !payable.isActiveAndEnabled || Slots.ContainsKey(payable.Pointer) || Payables.ContainsKey(payable.Pointer)
                || !payable.transform.IsChildOf(layer) || IsSettlementObject(payable.transform)) continue;
            if (payable.GetComponent<Steed>() != null || payable.GetComponent<PayablePlayer>() != null
                || payable.GetComponent<Merchant>() != null || payable.GetComponent<PayableBush>() != null
                || payable.GetComponent<PayableTree>() != null) continue;

            float distance = payable.payablePlacementExclusionDistance;
            int priority = Policy.ObstaclePriorityStandard;
            if (payable.GetComponent<PayableShop>() != null)
            {
                distance = Math.Max(distance, Policy.NativeShopMinHalfWidth);
                priority = Policy.ObstaclePriorityHigh;
            }
            else if (payable.GetComponent<Farmhouse>() != null) continue;
            else if (payable.GetComponent<CitizenHousePayable>() is { } house && house != null)
            {
                Add(ReadX(house), Policy.NativeHouseHalfWidth, Policy.ObstaclePriorityStandard);
                continue;
            }
            Add(payable.PayableExclusionPoint(), distance, priority);
        }

        var raising = managers?.shopPlanner?.raisingShops;
        for (int i = 0; raising != null && i < raising.Length; i++)
        {
            var shop = raising[i];
            if (shop == null || shop.gameObject == null || !shop.gameObject.activeInHierarchy
                || !shop.transform.IsChildOf(layer) || IsSettlementObject(shop.transform)) continue;
            Add(shop.transform.position.x + shop.payablePlacementExclusionOffset.x,
                Math.Max(shop.payablePlacementExclusionDistance, Policy.NativeShopMinHalfWidth), Policy.ObstaclePriorityHigh);
        }

        var blockers = managers?.payables?._allBlockers;
        for (int i = 0; blockers != null && i < blockers.Count; i++)
        {
            var blocker = blockers[i];
            if (blocker == null || !blocker.isActiveAndEnabled
                || !blocker.transform.IsChildOf(layer) || IsSettlementObject(blocker.transform)) continue;
            Add(blocker.GetExclusionPoint(), blocker.exclusionDistance, Policy.ObstaclePriorityStandard);
        }
        if (kingdom?.AllPortals != null)
            foreach (var portal in kingdom.AllPortals)
                if (portal != null && portal.gameObject.activeInHierarchy && portal.transform.IsChildOf(layer)
                    && !IsSettlementObject(portal.transform))
                    Add(portal.transform.position.x, 2.4f, Policy.ObstaclePriorityStandard);

        return obstacles;

        bool IsSettlementObject(Transform transform)
        {
            for (var node = transform; node != null && node != layer; node = node.parent)
                if (ownedRoots.Contains(node.Pointer)) return true;
            return false;
        }

        void Add(float x, float distance, int priority)
        {
            if (float.IsFinite(x) && float.IsFinite(distance) && distance > 0f)
                obstacles.Add(new(x - distance, x + distance, priority));
        }
    }

    private static float SignWorldX(Slot slot, Kingdom kingdom)
    {
        TryGetWallBounds(kingdom, out float? wl, out float? wr);
        return Policy.ResolveSignWorldX(slot.HouseX, slot.Level, slot.VisualOffsetX, wl, wr);
    }

    private static bool HasActiveSignPayment(Slot slot, Kingdom kingdom)
    {
        if (_pending?.Request.Key == slot.Key) return true;
        float now = ReadUnscaledTime();
        if (_remoteArm != null && now <= _remoteArm.Deadline && Policy.MatchKey(_remoteArm.Key, slot.Key)) return true;
        if (slot.Payable == null) return false;
        // Cancelled arms can outlive the native transaction. Only live authorizations freeze the sign.
        if (_armSlot == slot && (Active(_armPayer) || (_armId != 0 && now < _armDeadline))) return true;
        return Active(kingdom?.playerOne) || Active(kingdom?.playerTwo);

        bool Active(Player player) => player != null && player.hasLocalAuthority
            && (player._completingPayable == slot.Payable
                || player.selectedPayable == slot.Payable && player._payState != Player.PayState.None);
    }

    private static GameObject NewRoot(Slot slot, string name, float offset, float zOffset = 0f)
    {
        var root = new GameObject(name);
        root.SetActive(false);
        root.transform.SetParent(slot.House.transform.parent, false);
        var position = slot.House.transform.position;
        position.x += offset;
        position.y = slot.GroundY;
        position.z = slot.ReferenceZ + zOffset;
        root.transform.position = position;
        return root;
    }

    private static void CreateBuilding(Slot slot, bool layoutsRefreshed = false)
    {
        if (slot.Building != null) return;
        FindReference(slot);
        if (slot.Reference == null) return;
        LoadArt();
        if (!layoutsRefreshed)
        {
            var managers = ReadManagers();
            RefreshVisualLayouts(managers, ReadKingdom(managers));
        }
        slot.Root = NewRoot(slot, "KEM_CitizenSettlement", slot.VisualOffsetX, Policy.BuildingZOffset);
        slot.Building = AddRenderer(slot.Root, slot, _frames[(slot.Level - 2) * 4], slot.Reference.sortingOrder);
        slot.Blocker = slot.Root.AddComponent<PayableBlocker>();
        slot.Blocker.exclusionOffset = Vector2.zero;
        slot.Blocker.exclusionDistance = Policy.SettlementHalfWidth;
        foreach (var renderer in slot.House.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (renderer == null || renderer.sprite == null || !renderer.enabled || InsideCitizen(slot, renderer.transform)
                || !renderer.gameObject.activeInHierarchy
                || renderer.GetComponentInParent<CurrencyIndicator>() != null || renderer.GetComponentInParent<LockIndicator>() != null) continue;
            var material = renderer.sharedMaterial;
            if (material == null || !material.name.StartsWith("Pow-Diffuse", StringComparison.Ordinal)) continue;
            AndroidUnityCompat.Hide(renderer);
            slot.Hidden.Add(renderer);
        }
        slot.Lighting = new CustomShopLighting("CitizenSettlement");
        slot.Lighting.Attach(slot.Root.transform, CampaignSaveData.current?.BiomeIndex ?? 0);
        slot.Root.SetActive(true);
    }

    private static void RemoveBuilding(Slot slot)
    {
        foreach (var renderer in slot.Hidden) if (renderer != null) AndroidUnityCompat.Show(renderer);
        slot.Hidden.Clear();
        foreach (var order in slot.CitizenOrders)
            if (order.Renderer != null) order.Renderer.sortingOrder = order.Order;
        slot.CitizenOrders.Clear();
        slot.Lighting?.Dispose();
        slot.Lighting = null;
        if (slot.Root != null) { slot.Root.SetActive(false); Object.Destroy(slot.Root); }
        if (slot.Drop != null) { slot.Drop.SetActive(false); Object.Destroy(slot.Drop); }
        slot.Root = slot.Drop = null;
        slot.Blocker = null;
        slot.VisualOffsetX = 0f;
        slot.Building = null;
        slot.DropRenderer = null;
        slot.DropActive = false;
        slot.BuildingFrame = -1;
    }

    private static void RefreshSign(Slot slot)
    {
        int price = Policy.UpgradePrice(slot.Level);
        if (!Enabled || price == 0)
        {
            RemoveSign(slot);
            return;
        }
        FindReference(slot);
        if (slot.Reference == null) return;
        LoadArt();
        var kingdom = ReadKingdom(ReadManagers());
        float signX = SignWorldX(slot, kingdom), signOffset = signX - slot.HouseX;
        float signZ = slot.Level >= 2 ? Policy.BuildingZOffset + Policy.SignZOffset : 0f;
        if (slot.Payable != null)
        {
            if (slot.SignPrice == price)
            {
                if (Math.Abs(slot.SignOffset - signOffset) <= 0.05f || HasActiveSignPayment(slot, kingdom)) return;
                slot.SignRoot.transform.position = new Vector3(signX, slot.GroundY, slot.ReferenceZ + signZ);
                slot.SignOffset = signOffset;
                return;
            }
            RemoveSign(slot);
        }
#if IL2CPP
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(CitizenSettlementUpgradeOwner)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(CitizenSettlementUpgradeOwner),
                new RegisterTypeOptions { Interfaces = new[] { typeof(IPayableComponentOwner) } });
#endif
        slot.SignOffset = signOffset;
        slot.SignRoot = NewRoot(slot, "KEM_CitizenSettlementUpgrade", signOffset, signZ);
        slot.Sign = AddRenderer(slot.SignRoot, slot, _signs[slot.Level - 1], slot.Reference.sortingOrder + 1);
        slot.Owner = slot.SignRoot.AddComponent<CitizenSettlementUpgradeOwner>();
        slot.Callback = (PayAction)((Player player) => Complete(slot, player));
        slot.Started = (PayAction)((Player player) => Arm(slot, player));
        Owners.Add(slot.Owner.Pointer, slot);
        var payable = slot.Payable = slot.SignRoot.AddComponent<PayableComponent>();
#if MONO
        IPayableComponentOwner owner = slot.Owner;
        payable.OnTransactionStartedCallback += slot.Started;
#else
        var owner = slot.Owner.Cast<IPayableComponentOwner>();
        payable.add_OnTransactionStartedCallback(slot.Started);
#endif
        payable.Init(owner);
        payable.Price = slot.SignPrice = price;
        payable.Currency = CurrencyType.Coins;
        payable.priceIncrease = 0;
        payable.indicatorSpacing = 0.4f;
        payable.indicatorOffset = Vector2.zero;
        payable.playerPayPointOffset = Vector2.zero;
        payable.playerPayDistance = Policy.SignRadius;
        payable.payablePlacementExclusionDistance = 0f;
        payable.payablePlacementExclusionOffset = Vector2.zero;
        payable.repositionInSplitScreen = false;
        payable.glowOnSelect = false;
        payable.needsNewNetId = false;
        Payables.Add(payable.Pointer, slot);
        slot.SignRoot.SetActive(true);
    }

    internal static PayAction PayCallback(IntPtr pointer) => Owners.TryGetValue(pointer, out var slot) ? slot.Callback : null;
    private static bool HasRemoteLevel(Slot slot)
    {
        if (_remoteRevision == 0) return false;
        foreach (var row in Remote.Values)
            if (Policy.MatchKey(row.Key, slot.Key)) return row.Level == slot.Level && !row.Sheltered;
        return false;
    }

    internal static bool CanPay(IntPtr pointer, Player player)
        => Owners.TryGetValue(pointer, out var slot) && CanPay(slot, player, Host);

    private static bool CanPay(Slot slot, Player player, bool host)
        => slot != null && player != null && player.hasLocalAuthority && IsSimulationActive(ReadManagers(), ReadTimeScale(), host)
            && (host || player.playerId == 1 && _pending == null && HasRemoteLevel(slot))
            && Eligible(slot, ReadKingdom(ReadManagers())) && Nearby(slot, player);

    internal static LockIndicator.LockReason LockReason(IntPtr pointer)
    {
        if (!Owners.TryGetValue(pointer, out var slot)) return LockIndicator.LockReason.NotLocked;
        ReadTechUnlocked(ReadKingdom(ReadManagers()), out bool stone, out bool iron);
        if (slot.Level == 1 && !stone) return LockIndicator.LockReason.StoneTechRequired;
        if (slot.Level == 2 && !iron) return LockIndicator.LockReason.IronTechRequired;
        return LockIndicator.LockReason.NotLocked;
    }

    private static bool Eligible(Slot slot, Kingdom kingdom)
    {
        if (!Enabled || !ReadActive(slot.House) || slot.Sheltered
            || slot.Payable == null || slot.SignPrice != Policy.UpgradePrice(slot.Level)) return false;
        ReadTechUnlocked(kingdom, out bool stone, out bool iron);
        return Policy.IsUpgradeUnlocked(slot.Level, stone, iron);
    }

    private static bool Nearby(Slot slot, Player player, float margin = 0.25f)
    {
        if (player == null || slot?.House == null) return false;
        var kingdom = ReadKingdom(ReadManagers());
        float signX = SignWorldX(slot, kingdom);
        if (slot.SignRoot != null && HasActiveSignPayment(slot, kingdom))
            signX = slot.SignRoot.transform.position.x;
        return Policy.IsWithinSignRange(ReadX(player), signX, margin);
    }

    private static void ClearClientArm()
    {
        _armSlot = null;
        _armPayer = null;
        _armId = 0;
        _armPrice = 0;
        _armAuthorized = false;
        _armDeadline = 0f;
    }

    private static void Arm(Slot slot, Player player)
    {
        bool host = Host;
        if (!CanPay(slot, player, host)) return;
        ClearClientArm();
        _armSlot = slot;
        _armPayer = player;
        _armPrice = slot.SignPrice;
        if (host)
        {
            _armAuthorized = true;
            return;
        }
        var managers = ReadManagers();
        int land = ReadLand(ReadGame(managers));
        if (land < 0 || (player.wallet?.Coins ?? 0) < _armPrice || !ReadClientCaughtUp())
        {
            ClearClientArm();
            player.CancelTransaction();
            return;
        }
        if (++_requestId == 0) ++_requestId;
        _armId = _requestId;
        _armDeadline = ReadUnscaledTime() + 4f;
        if (!Send(Codec.KindPurchaseArm, Codec.EncodePurchaseRequest(new(land, _armId, slot.Key, slot.Level, _armPrice))))
        {
            ClearClientArm();
            player.CancelTransaction();
        }
    }

    private static bool BeforeInsertCoin(Player player)
    {
        if (player == null || player.selectedPayable == null || !Payables.TryGetValue(player.selectedPayable.Pointer, out var slot))
            return true;
        if (Host || !ReadOnline()) return true;
        if (_armSlot == slot && _armPayer == player && _armAuthorized && ReadUnscaledTime() < _armDeadline) return true;
        if (_armSlot != slot || _armPayer != player || ReadUnscaledTime() >= _armDeadline)
        {
            ClearClientArm();
            player.CancelTransaction();
        }
        return false;
    }

    private static bool Upgrade(Slot slot, Kingdom kingdom, int land)
    {
        int level = slot.Level + 1;
        if (!Host || !IsSimulationActive(ReadManagers(), ReadTimeScale(), true) || !Eligible(slot, kingdom)
            || !CitizenSettlementPersistence.SetLevel(land, slot.Key, level)) return false;
        slot.Level = level; // The durable record owns the payment once committed.
        slot.Applied = false;
        slot.Payable.forceBlockPayment = true;
        _dirty = true;
        try
        {
            var pos = slot.SignRoot.transform.position;
            ArtefactOrbitVisuals.PlayChime(slot.SignRoot.transform.parent, pos);
            PixelFxPlayer.Play(PixelFxKind.ShieldBashWave, PixelFxChannel.Teleport, pos, false,
                slot.Sign.sortingLayerID, slot.Sign.sortingOrder + 1, slot.Sign.gameObject.layer, slot.Sign);
            Managers.Inst?.stats?.Increment(Stat.CoinsSpent, Policy.UpgradePrice(level - 1));
        }
        catch (Exception error) { Warn(error); }
        return true;
    }

    private static void Complete(Slot slot, Player player)
    {
        if (player == null) return;
        var managers = ReadManagers();
        bool host = Host;
        int land = ReadLand(ReadGame(managers));
        int price = Policy.UpgradePrice(slot.Level);
        bool accepted = IsSimulationActive(managers, ReadTimeScale(), host) && land >= 0
            && Eligible(slot, ReadKingdom(managers)) && Nearby(slot, player, 0.35f) && player.hasLocalAuthority
            && player._completingPayable == slot.Payable && player._floatingCurrency?.Count == price
            && (host || player.playerId == 1 && _armSlot == slot && _armPayer == player && _armAuthorized
                && _armId != 0 && _armPrice == price && ReadUnscaledTime() < _armDeadline);
        try
        {
            if (accepted) accepted = host ? Upgrade(slot, ReadKingdom(managers), land) : BeginRemote(slot, player, land, price);
        }
        catch (Exception error) { accepted = false; Warn(error); }
        if (!accepted) RefundFloating(player);
        if (_armSlot == slot && _armPayer == player) ClearClientArm();
    }

    private static bool BeginRemote(Slot slot, Player player, int land, int price)
    {
        if (_pending != null || !HasRemoteLevel(slot) || !ReadClientCaughtUp()) return false;
        var request = new Codec.PurchaseRequest(land, _armId, slot.Key, slot.Level, price);
        if (!Send(Codec.KindPurchaseRequest, Codec.EncodePurchaseRequest(request))) return false;
        _pending = new PendingPurchase
        {
            Request = request, Player = player, Wallet = player.wallet, Price = price,
            RetryAt = ReadUnscaledTime() + 0.5f
        };
        // Native Player.UpdatePayState retires floating coins via PayableTransactionComplete once Complete returns.
        return true;
    }

    private static void RefundFloating(Player player)
    {
        if (player?._floatingCurrency?.Count > 0) { player.CancelTransaction(); player.DropFloatingCurrency(); }
    }

    private static void SettleRemote(bool approved)
    {
        var pending = _pending;
        if (pending == null) return;
        _pending = null;
        if (approved) return;
        var wallet = pending.Wallet != null ? pending.Wallet : pending.Player?.wallet;
        try { wallet?.AddCurrency(CurrencyType.Coins, pending.Price); }
        catch (Exception error) { Warn(error); }
    }

    private static void CancelSign(Slot slot, Player player)
    {
        if (_armSlot == slot && _armPayer == player) ClearClientArm();
        if (player == null || !player.hasLocalAuthority || slot.Payable == null) return;
        if (player._completingPayable == slot.Payable || player.selectedPayable == slot.Payable && player._completingPayable == null)
        {
            RefundFloating(player);
            if (player._completingPayable == slot.Payable) player._completingPayable = null;
            if (player.selectedPayable == slot.Payable) player.DeselectPayable();
        }
    }

    internal static void CancelPendingTransactions()
    {
        var kingdom = ReadKingdom(ReadManagers());
        foreach (var slot in Slots.Values)
        {
            CancelSign(slot, kingdom?.playerOne);
            CancelSign(slot, kingdom?.playerTwo);
        }
        while (ArmRequests.Count > 0)
        {
            var arm = ArmRequests.Dequeue();
            Send(Codec.KindPurchaseArmResult, Codec.EncodePurchaseResult(new(arm.Land, arm.Id, arm.Key, false)));
        }
        while (Requests.Count > 0)
        {
            var request = Requests.Dequeue();
            if (!Receipts.TryGetValue(request.Id, out var result))
            {
                result = new(request.Land, request.Id, request.Key, false);
                Receipts.Add(request.Id, result);
            }
            Send(Codec.KindPurchaseResult, Codec.EncodePurchaseResult(result));
        }
    }

    private static void RemoveSign(Slot slot)
    {
        if (_armSlot == slot) ClearClientArm();
        if (slot.Payable != null)
        {
            slot.Payable.forceBlockPayment = true;
            var kingdom = ReadKingdom(ReadManagers());
            CancelSign(slot, kingdom?.playerOne);
            CancelSign(slot, kingdom?.playerTwo);
            if (slot.Started != null)
            {
#if MONO
                slot.Payable.OnTransactionStartedCallback -= slot.Started;
#else
                slot.Payable.remove_OnTransactionStartedCallback(slot.Started);
#endif
            }
            Payables.Remove(slot.Payable.Pointer);
        }
        if (slot.Owner != null) Owners.Remove(slot.Owner.Pointer);
        if (slot.SignRoot != null)
        {
            slot.SignRoot.SetActive(false);
            Object.Destroy(slot.SignRoot);
        }
        slot.SignRoot = null;
        slot.Payable = null;
        slot.SignPrice = 0;
        slot.SignOffset = 0f;
        slot.Owner = null;
        slot.Sign = null;
        slot.Callback = null;
        slot.Started = null;
    }

    private static void Restore(Slot slot)
    {
        RemoveSign(slot);
        RemoveBuilding(slot);
        if (slot.House != null)
        {
            slot.House._cooldownOfSpawning = slot.NativeCooldown;
            slot.House._numberOfAvailableCitizens = Math.Min(slot.NativeCount, slot.House._numberOfAvailableCitizens);
            TrimCapacity(slot, slot.NativeCount);
            if (slot.House.citizens.Count > 0) slot.House.citizens[0].transform.localPosition = slot.NativePosition;
            slot.Sheltered = false;
            CitizenHallRestock.SetSheltered(slot.House, slot.Sheltered);
            ShowCitizens(slot);
        }
        if (slot.Material != null) Object.Destroy(slot.Material);
        slot.Material = null;
        slot.Reference = null;
        slot.ReferenceChecked = false;
        slot.Level = 1;
        slot.Applied = false;
        slot.ResolvedInPlaying = false;
    }

    private static void Forget(CitizenHousePayable house)
    {
        CitizenHallRestock.Forget(house);
        if (house == null || !Slots.Remove(house.Pointer, out var slot)) return;
        Restore(slot);
        _dirty = true;
    }

    internal static void ClearAll()
    {
        foreach (var slot in Slots.Values) Restore(slot);
        Slots.Clear();
        LayoutSlots.Clear();
        CitizenHallRestock.ClearAll();
        Owners.Clear();
        Payables.Clear();
        ResetNetwork();
        DisposeArt();
        LeisurePeasants.Clear();
        _leisurePeasantsScanned = false;
        _seeded = false;
        _layer = null;
        _land = -1;
        _nextSafety = _nextLeisure = _nextPeasantScan = _nextBindCheck = 0f;
    }

    private static void DisposeArt()
    {
        if (_frames != null)
            foreach (var frame in _frames) if (frame != null) Object.Destroy(frame);
        if (_signs != null)
            foreach (var sign in _signs) if (sign != null) Object.Destroy(sign);
        if (_dropSprite != null) Object.Destroy(_dropSprite);
        if (_atlas != null) Object.Destroy(_atlas);
        if (_signTexture != null) Object.Destroy(_signTexture);
        if (_dropTexture != null) Object.Destroy(_dropTexture);
        _frames = _signs = null;
        _dropSprite = null;
        _atlas = _signTexture = _dropTexture = null;
    }

    private static bool Danger(Slot slot)
    {
        var house = slot.House;
#if IL2CPP
        var scale = Il2CppFastRead.ComponentLocalScale(house);
        var position = Il2CppFastRead.ComponentPosition(house);
#else
        var scale = house.transform.localScale;
        var position = house.transform.position;
#endif
        float range = house._enemyCloseDistance;
        return Scanner.ScanAny(scale, position, range, house._enemiesLayer, range, 8f) != null;
    }

    private static void RecoverWell(Slot slot, Player player, float centerX, float dt, float now)
    {
        if (player == null || !player.hasLocalAuthority || player.steed == null || slot.Level < 2
            || Math.Abs(ReadX(player) - centerX - Policy.WellOffsetX) > Policy.WellRadius) return;
        var steed = player.steed;
        float before = ReadSteedStamina(steed);
        if (before >= 1f && steed._tiredTimer <= 0f) return;
        float after = Policy.RecoverStamina(before, dt);
        if (after >= Policy.WellTiredClearThreshold && steed._tiredTimer > 0f) steed._tiredTimer = 0f;
        if (after <= before) return;
        steed.Stamina = after;
        if (now < slot.LastWellFeedback + Policy.WellFeedbackIntervalSeconds || slot.Building == null) return;
        slot.LastWellFeedback = slot.DropStarted = now;
        if (slot.Drop == null)
        {
            slot.Drop = NewRoot(slot, "KEM_WellDroplet", slot.VisualOffsetX + Policy.WellOffsetX,
                Policy.BuildingZOffset + Policy.DropZOffset);
            slot.DropRenderer = AddRenderer(slot.Drop, slot, _dropSprite, slot.Building.sortingOrder + 2);
        }
        slot.Drop.SetActive(true);
        slot.DropActive = true;
    }

    private static bool Idle(IHaglet behaviour)
    {
#if MONO
        var haglet = behaviour as Haglet;
#else
        var haglet = behaviour?.TryCast<Haglet>();
#endif
#if MONO
        return haglet != null && haglet.started && Il2CppFastRead.HagletLatestGoto(haglet) == 1;
#else
        return haglet != null && Il2CppFastRead.HagletStarted(haglet) && Il2CppFastRead.HagletLatestGoto(haglet) == 1;
#endif
    }

    private static void Leisure(Slot slot, Kingdom kingdom, float centerX, float time)
    {
        if (slot.Level != 3 || slot.Sheltered || !kingdom.isDaytime || !kingdom.isSafe) return;
        int count = 0;
        TryGetWallBounds(kingdom, out float? wl, out float? wr);
        bool Guide(Mover mover, float speed)
        {
            if (mover == null || mover.movingToGoal || Math.Abs(ReadX(mover) - centerX) > 5f) return false;
            int choice = (int)(time / 2f + count) % 3;
            float target = centerX + (choice == 0 ? Policy.LeftStallOffsetX : choice == 1 ? Policy.RightStallOffsetX : Policy.WellOffsetX);
            target = Policy.ClampInsideWalls(target, slot.HouseX, wl, wr);
            if (Math.Abs(ReadX(mover) - target) < 0.35f) return false;
            mover.SetGoal(target, speed);
            return ++count >= 2;
        }
        if (kingdom._workers != null)
            foreach (var worker in kingdom._workers)
                if (ReadActive(worker) && worker._currentWork == null && worker._queuedWork == null
                    && worker._targetTool == null && Idle(worker.behaviour) && Guide(worker._mover, 0.5f)) return;
        if (kingdom._farmers != null)
            foreach (var farmer in kingdom._farmers)
                if (ReadActive(farmer) && farmer._farmland == null && farmer._currentJob == null
                    && farmer._targetTool == null && Idle(farmer.behaviour) && Guide(farmer._mover, 0.5f)) return;
        if (!_leisurePeasantsScanned)
        {
            _leisurePeasantsScanned = true;
            LeisurePeasants.Clear();
            foreach (var peasant in Object.FindObjectsOfType<Peasant>()) LeisurePeasants.Add(peasant);
        }
        foreach (var peasant in LeisurePeasants)
            if (ReadActive(peasant) && peasant._target == null && Idle(peasant.behaviour)
                && Guide(peasant._mover, 0.5f)) return;
    }

    internal static void Tick()
    {
        try { TickCore(); }
        catch (Exception error) { Warn(error); }
    }

    private static void TickCore()
    {
#if BIE6 && !ANDROID
        if (UndergroundLandRuntime.IsCurrentLandUnderground()) return;
#endif
        var managers = ReadManagers();
        var layer = ReadGameLayer(managers);
        int land = ReadLand(ReadGame(managers));
        if (layer == null || land < 0) return;
        if (_layer != layer || _land != land)
        {
            // Early ApplyData may already have registered the new houses.
            if (_layer != null)
            {
                var old = new List<CitizenHousePayable>();
                foreach (var slot in Slots.Values)
                    if (slot.House != null && !slot.House.transform.IsChildOf(layer)) old.Add(slot.House);
                foreach (var house in old) Forget(house);
                ResetNetwork();
                _seeded = false;
            }
            _layer = layer;
            _land = land;
        }
        if (!_registered)
        {
            CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelCitizenSettlement, Receive,
                (player, generation) => { if (player == 1 && generation == _generation) ResetNetwork(); }, ResetNetwork);
            _registered = true;
        }
        bool host = Host;
        float scale = ReadTimeScale();
        bool active = IsSimulationActive(managers, scale, host);
        if (!_seeded && active)
        {
            _seeded = true;
            foreach (var house in Object.FindObjectsOfType<CitizenHousePayable>()) Observe(house);
        }
        float now = ReadUnscaledTime();
        if (_receivedArmResult is { } armResult)
        {
            _receivedArmResult = null;
            if (_armSlot != null && _armId == armResult.Id)
            {
                if (armResult.Approved && now < _armDeadline) _armAuthorized = true;
                else
                {
                    var payer = _armPayer;
                    ClearClientArm();
                    payer?.CancelTransaction();
                }
            }
        }
        if (_receivedResult is { } result)
        {
            _receivedResult = null;
            if (_pending != null && result.Id == _pending.Request.Id && result.Land == _pending.Request.Land
                && result.Key == _pending.Request.Key) SettleRemote(result.Approved);
        }
        if (!Enabled)
        {
            foreach (var slot in Slots.Values) if (slot.Applied || slot.Payable != null) Restore(slot);
            if (_wasOnline || _pending != null || _armSlot != null || _generation != 0) ResetNetwork();
            return;
        }
        if (!active) return;
        float time = ReadTimeNow();
        float dt = ReadDeltaTime();
        bool safety = now >= _nextSafety, leisure = now >= _nextLeisure;
        if (safety) _nextSafety = now + 0.5f;
        if (leisure)
        {
            _nextLeisure = now + 2f;
            if (now >= _nextPeasantScan)
            {
                _nextPeasantScan = now + 12f;
                _leisurePeasantsScanned = false;
            }
        }
        var kingdom = ReadKingdom(managers);
        OrderedSlots.Clear();
        OrderedSlots.AddRange(Slots.Values);
        OrderedSlots.Sort((a, b) => a.Key.CompareTo(b.Key));
        bool refreshLayouts = safety;
        foreach (var slot in OrderedSlots)
        {
            if (!ReadActive(slot.House)) continue;
            float houseX = slot.HouseX = ReadX(slot.House);
            int level = slot.Level;
            if (!slot.Applied || !slot.ResolvedInPlaying
                || !Policy.MatchKey(slot.Key, Policy.QuantizeX(houseX)))
            {
                level = ResolveLevel(slot, host, land);
                slot.ResolvedInPlaying = true;
            }
            if (!slot.Applied || level != slot.Level)
            {
                ApplyLevel(slot, level, deferBuilding: true);
                refreshLayouts = true;
            }
            if (!host && _remoteRevision != 0 && slot.RemoteRevision != _remoteRevision)
            {
                slot.RemoteRevision = _remoteRevision;
                foreach (var row in Remote.Values)
                    if (Policy.MatchKey(row.Key, slot.Key))
                    {
                        if (slot.Level != row.Level)
                        {
                            ApplyLevel(slot, row.Level, deferBuilding: true);
                            refreshLayouts = true;
                        }
                        else EnsureCapacity(slot, Policy.MaxCitizens(row.Level));
                        slot.Sheltered = row.Sheltered;
                        CitizenHallRestock.SetSheltered(slot.House, slot.Sheltered);
                        PositionCitizens(slot);
                        ShowCitizens(slot);
                        break;
                    }
            }
            if (slot.Level >= 2 && slot.Building == null)
            {
                FindReference(slot);
                refreshLayouts |= slot.Reference != null;
            }
        }
        // Resolve all levels before calculating the shared layout or activating any new blockers.
        if (refreshLayouts) RefreshVisualLayouts(managers, kingdom);
        foreach (var slot in OrderedSlots)
        {
            if (!ReadActive(slot.House)) continue;
            if (slot.Level >= 2 && slot.Building == null)
            {
                CreateBuilding(slot, layoutsRefreshed: refreshLayouts);
                if (slot.Building != null) PositionCitizens(slot);
            }
            RefreshSign(slot);
            slot.Lighting?.Tick(true);
            if (slot.Payable != null)
                slot.Payable.forceBlockPayment = slot.Sheltered || !host && (_pending != null || _remoteRevision == 0);
            if (host && safety && slot.Level >= 2 && (slot.Sheltered || ReadAvailableCitizens(slot.House) > 0))
            {
                bool danger = Danger(slot);
                if (danger != slot.Sheltered)
                {
                    slot.Sheltered = danger;
                    CitizenHallRestock.SetSheltered(slot.House, slot.Sheltered);
                    ShowCitizens(slot);
                    _dirty = true;
                }
            }
            if (slot.Building != null)
            {
                int frame = (slot.Level - 2) * Policy.FramesPerLevel + (int)(time / Policy.FrameSeconds) % Policy.FramesPerLevel;
                if (slot.BuildingFrame != frame)
                {
                    slot.BuildingFrame = frame;
                    slot.Building.sprite = _frames[frame];
                }
            }
            float centerX = SettlementCenterX(slot);
            RecoverWell(slot, kingdom?.playerOne, centerX, dt, now);
            RecoverWell(slot, kingdom?.playerTwo, centerX, dt, now);
            if (slot.Drop != null && slot.DropActive)
            {
                float t = (now - slot.DropStarted) / 0.65f;
                if (t >= 1f) { slot.Drop.SetActive(false); slot.DropActive = false; }
                else
                {
                    slot.Drop.transform.position = new Vector3(centerX + Policy.WellOffsetX, slot.GroundY + 0.55f + t * 0.6f,
                        slot.ReferenceZ + Policy.BuildingZOffset + Policy.DropZOffset);
                    slot.DropRenderer.color = new Color(1f, 1f, 1f, 1f - t);
                }
            }
            if (host && leisure && kingdom != null) Leisure(slot, kingdom, centerX, time);
        }
        TickNetwork(kingdom, land, now, host);
    }

    private static bool Send(byte kind, byte[] payload)
    {
        if (!ReadOnline() || !ReadClientCaughtUp()) return false;
        if (_generation == 0)
        {
            if (!CoopRpcTransport.TryGetBindingGeneration(1, out int generation) || generation == 0) return false;
            _generation = generation;
        }
        return CoopRpcTransport.Enqueue(1, CoopRpcTransport.ChannelCitizenSettlement, kind, payload);
    }

    private static void ResetNetwork()
    {
        ClearClientArm();
        _pending = null;
        _remoteArm = null;
        _receivedResult = null;
        _receivedArmResult = null;
        Remote.Clear();
        Receipts.Clear();
        ArmRequests.Clear();
        Requests.Clear();
        _pages = null;
        _remoteRevision = _assemblingRevision = 0;
        foreach (var slot in Slots.Values) slot.RemoteRevision = 0;
        _generation = 0;
        _dirty = true;
        _wasOnline = false;
        _nextSnapshot = _nextBindCheck = 0f;
    }

    private static bool ValidateRemotePayer(Slot slot, Player player, Kingdom kingdom, int expectedLevel, float now)
        => player != null && !player.hasLocalAuthority && player.hasCrown && !player.IsPetrified && !player.isGliding
            && player.actionState != Player.ActionState.Transformed && player.steed?.ShouldBlockPlayerPayment() != true
            && Eligible(slot, kingdom) && slot.Level == expectedLevel
            && Nearby(slot, player, 0.55f);

    private static Slot FindMatchingSlot(int key)
    {
        foreach (var slot in Slots.Values)
            if (Policy.MatchKey(slot.Key, key)) return slot;
        return null;
    }

    private static void TickNetwork(Kingdom kingdom, int land, float now, bool host)
    {
        if (!ReadOnline())
        {
            if (_wasOnline || _generation != 0) ResetNetwork();
            return;
        }
        if (_generation == 0)
        {
            if (now < _nextBindCheck) return;
            _nextBindCheck = now + 0.25f;
            if (!CoopRpcTransport.TryGetBindingGeneration(1, out int generation) || generation == 0) return;
            _generation = generation;
        }
        _wasOnline = true;
        if (host)
        {
            bool active = IsSimulationActive(ReadManagers(), ReadTimeScale(), true);
            var p2 = kingdom?.playerTwo;
            bool clientPresent = ReadClientPresent();
            while (ArmRequests.Count > 0)
            {
                var req = ArmRequests.Dequeue();
                bool approved = false;
                var slot = req.Land == land && active && clientPresent ? FindMatchingSlot(req.Key) : null;
                if (slot != null && slot.Level >= 2 && !HasActiveSignPayment(slot, kingdom))
                {
                    RefreshVisualLayouts(ReadManagers(), kingdom);
                    RefreshSign(slot);
                }
                if (slot != null && ValidateRemotePayer(slot, p2, kingdom, req.Level, now))
                {
                    int coins = p2.wallet?.Coins ?? 0;
                    if (coins >= req.Price)
                    {
                        _remoteArm = new RemoteArm
                        {
                            Id = req.Id, Land = land, Key = slot.Key, Level = req.Level,
                            Price = req.Price, InitialCoins = coins, Deadline = now + 30f
                        };
                        approved = true;
                    }
                }
                Send(Codec.KindPurchaseArmResult, Codec.EncodePurchaseResult(new(req.Land, req.Id, req.Key, approved)));
            }
            while (Requests.Count > 0)
            {
                var request = Requests.Dequeue();
                if (!Receipts.TryGetValue(request.Id, out var result))
                {
                    bool approved = false;
                    var arm = _remoteArm;
                    if (arm != null && arm.Id == request.Id)
                    {
                        var slot = request.Land == land && active && clientPresent
                            && arm.Land == land && Policy.MatchKey(arm.Key, request.Key) && arm.Level == request.Level
                            && arm.Price == request.Price && now <= arm.Deadline
                            ? FindMatchingSlot(request.Key) : null;
                        bool valid = slot != null && ValidateRemotePayer(slot, p2, kingdom, request.Level, now)
                            && p2.wallet != null && Policy.CoinsPaid(arm.InitialCoins, p2.wallet.Coins, request.Price);
                        _remoteArm = null;
                        if (valid) approved = Upgrade(slot, kingdom, land);
                    }
                    result = new(request.Land, request.Id, request.Key, approved);
                    Receipts.Add(request.Id, result);
                }
                Send(Codec.KindPurchaseResult, Codec.EncodePurchaseResult(result));
            }
            if (!_dirty && now < _nextSnapshot) return;
            SnapshotRows.Clear();
            foreach (var slot in Slots.Values)
                if (ReadActive(slot.House))
                    SnapshotRows.Add(new(slot.Key, slot.HouseX, slot.Level, slot.Sheltered,
                        Math.Clamp(ReadAvailableCitizens(slot.House), 0, Policy.MaxCitizens(slot.Level))));
            SnapshotRows.Sort((a, b) => a.Key.CompareTo(b.Key));
            if (++_revision == 0) ++_revision;
            int pages = Math.Max(1, (SnapshotRows.Count + Codec.MaxSettlementsPerPacket - 1) / Codec.MaxSettlementsPerPacket);
            for (int i = 0; i < pages; i++)
            {
                int start = i * Codec.MaxSettlementsPerPacket;
                Send(Codec.KindSnapshot, Codec.EncodeSnapshot(land, _revision, i, pages,
                    SnapshotRows.GetRange(start, Math.Min(Codec.MaxSettlementsPerPacket, SnapshotRows.Count - start))));
            }
            _dirty = false;
            _nextSnapshot = now + 2f;
        }
        else if (_pending != null && now >= _pending.RetryAt)
        {
            _pending.RetryAt = now + 0.5f;
            Send(Codec.KindPurchaseRequest, Codec.EncodePurchaseRequest(_pending.Request));
        }
    }

    private static void Receive(int player, int generation, byte kind, ReadOnlySpan<byte> payload)
    {
        if (player != 1 || generation == 0) return;
        if (_generation == 0)
        {
            if (!CoopRpcTransport.TryGetBindingGeneration(1, out int active) || active != generation) return;
            _generation = generation;
        }
        else if (generation != _generation) return;
        if (Host)
        {
            if (kind == Codec.KindPurchaseArm && Codec.TryDecodePurchaseRequest(payload, out var arm))
                ArmRequests.Enqueue(arm);
            else if (kind == Codec.KindPurchaseRequest && Codec.TryDecodePurchaseRequest(payload, out var request))
                Requests.Enqueue(request);
            return;
        }
        if (kind == Codec.KindPurchaseArmResult && Codec.TryDecodePurchaseResult(payload, out var armResult))
        {
            if (_armSlot != null && armResult.Id == _armId && armResult.Land == Land
                && Policy.MatchKey(armResult.Key, _armSlot.Key))
                _receivedArmResult = (armResult.Id, armResult.Approved);
            return;
        }
        if (kind == Codec.KindPurchaseResult && Codec.TryDecodePurchaseResult(payload, out var result))
        {
            if (_pending != null && result.Id == _pending.Request.Id && result.Land == _pending.Request.Land
                && result.Key == _pending.Request.Key) _receivedResult = result;
            return;
        }
        if (kind != Codec.KindSnapshot || !Codec.TryDecodeSnapshot(payload, out int land, out uint revision,
                out int page, out int pages, out var rows) || land != Land) return;
        if (_remoteRevision != 0 && unchecked((int)(revision - _remoteRevision)) <= 0) return;
        if (revision != _assemblingRevision)
        {
            if (_assemblingRevision != 0 && unchecked((int)(revision - _assemblingRevision)) <= 0) return;
            _assemblingRevision = revision;
            _pages = new Codec.Settlement[pages][];
        }
        if (_pages == null || _pages.Length != pages) return;
        _pages[page] = rows;
        foreach (var part in _pages) if (part == null) return;
        var complete = new Dictionary<int, Codec.Settlement>();
        foreach (var part in _pages)
            foreach (var row in part)
                if (!complete.TryAdd(row.Key, row)) { _pages = null; return; }
        Remote.Clear();
        foreach (var pair in complete) Remote.Add(pair.Key, pair.Value);
        _remoteRevision = revision;
        _pages = null;
    }

    private static bool _warned;
    internal static void Warn(Exception error)
    {
        if (_warned) return;
        _warned = true;
        Debug.LogWarning("[CitizenSettlement] " + error);
    }

    [HarmonyPatch(typeof(CitizenHousePayable), "Awake")]
    internal static class AwakePatch
    {
        [HarmonyPostfix] private static void Postfix(CitizenHousePayable __instance) => Observe(__instance);
    }

    [HarmonyPatch(typeof(CitizenHousePayable), "OnEnable")]
    internal static class EnablePatch
    {
        [HarmonyPostfix] private static void Postfix(CitizenHousePayable __instance) => Observe(__instance);
    }

    [HarmonyPatch(typeof(CitizenHousePayable), "OnDisable")]
    internal static class DisablePatch
    {
        [HarmonyPrefix] private static void Prefix(CitizenHousePayable __instance) => Forget(__instance);
    }

    [HarmonyPatch(typeof(CitizenHousePayable), "ApplyData")]
    internal static class ApplyDataPatch
    {
        [HarmonyPrefix]
#if IL2CPP
        private static void Prefix(CitizenHousePayable __instance, Il2CppSystem.Object __0)
#else
        private static void Prefix(CitizenHousePayable __instance, object __0)
#endif
        {
            var slot = Observe(__instance);
            if (slot == null) return;
#if IL2CPP
            var data = __0?.TryCast<CitizenHousePayableData>();
#else
            var data = __0 as CitizenHousePayableData;
#endif
            slot.Level = ResolveLevel(slot, Host, Land);
            EnsureCapacity(slot, Math.Max(Policy.MaxCitizens(slot.Level), data?.numberOfAvaliableCitizens ?? 0));
            PositionCitizens(slot);
        }

        [HarmonyPostfix]
        private static void Postfix(CitizenHousePayable __instance)
        {
            if (!Slots.TryGetValue(__instance.Pointer, out var slot)) return;
            if (!Enabled)
            {
                if (slot.House.citizens.Count > slot.NativeCount) Restore(slot);
                return;
            }
            slot.LastKnownProgress = ReadSpawnProgress(__instance);
            __instance._cooldownOfSpawning = Policy.ComputeCooldown(slot.NativeCooldown, slot.Level);
            slot.Applied = false;
            try
            {
                ApplyLevel(slot, slot.Level);
                if (Playing) RefreshSign(slot);
            }
            catch (Exception error) { Warn(error); }
        }
    }

    [HarmonyPatch(typeof(CitizenHousePayable), "SpawnPeasant")]
    internal static class SpawnPatch
    {
        [HarmonyPrefix]
        private static void Prefix(CitizenHousePayable __instance)
        {
            if (__instance.citizens.Count >= Policy.MaxLevel3Capacity
                || ReadAvailableCitizens(__instance) < __instance.citizens.Count) return;
            var slot = Observe(__instance);
            if (slot != null)
            {
                EnsureCapacity(slot, __instance.citizens.Count + 1);
                PositionCitizens(slot);
            }
        }
        [HarmonyPostfix]
        private static void Postfix(CitizenHousePayable __instance)
        {
            if (!Slots.TryGetValue(__instance.Pointer, out var slot)) return;
            InitializeCloneAppearance(slot, ReadAvailableCitizens(__instance) - 1);
            if (slot.Sheltered) ShowCitizens(slot);
        }
    }

    [HarmonyPatch(typeof(CitizenHousePayable), "Update")]
    internal static class UpdatePatch
    {
        [HarmonyPostfix] private static void Postfix(CitizenHousePayable __instance) => RecordProgress(__instance);
    }

    [HarmonyPatch(typeof(CitizenHousePayable), "Pay")]
    internal static class PayPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(CitizenHousePayable __instance)
        {
            int available = ReadAvailableCitizens(__instance);
            return available > 0 && available <= __instance.citizens.Count;
        }
        [HarmonyPostfix] private static void Postfix(CitizenHousePayable __instance) => RecordProgress(__instance);
    }

    private static void RecordProgress(CitizenHousePayable house)
    {
        if (Slots.TryGetValue(house.Pointer, out var slot)) slot.LastKnownProgress = ReadSpawnProgress(house);
    }

    [HarmonyPatch(typeof(CitizenHousePayable), "DeSpawnPeasants")]
    internal static class DespawnPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(CitizenHousePayable __instance)
        {
            if (!Enabled || !Slots.TryGetValue(__instance.Pointer, out var slot)
                || slot.Level < 2 && (Host || __instance.citizens.Count <= slot.NativeCount)) return true;
            __instance._timePassedSinceLastSpawn = Math.Max(ReadSpawnProgress(__instance), slot.LastKnownProgress);
            slot.Sheltered = true;
            CitizenHallRestock.SetSheltered(slot.House, slot.Sheltered);
            ShowCitizens(slot);
            _dirty = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(CitizenHousePayable), "SendDespawnPeasants")]
    internal static class DespawnSendPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(CitizenHousePayable __instance)
            => !Enabled || !Slots.TryGetValue(__instance.Pointer, out var slot) || slot.Level < 2;
    }

    [HarmonyPatch(typeof(CitizenHousePayable), "CanPay")]
    internal static class CanPayPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CitizenHousePayable __instance, ref bool __result)
        {
            if (Enabled && Slots.TryGetValue(__instance.Pointer, out var slot) && slot.Sheltered) __result = false;
        }
    }

    [HarmonyPatch]
    internal static class PaymentHooks
    {
        [HarmonyPatch(typeof(Payable), nameof(Payable.TransactionComplete))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool CompletePayment(Payable __instance)
        {
            if (!Payables.TryGetValue(__instance.Pointer, out var slot)) return true;
            var kingdom = ReadKingdom(ReadManagers());
            var player = __instance.interactingPlayer;
            if (player == null && kingdom?.playerOne?._completingPayable == __instance) player = kingdom.playerOne;
            if (player == null && kingdom?.playerTwo?._completingPayable == __instance) player = kingdom.playerTwo;
            Complete(slot, player);
            return false;
        }

        [HarmonyPatch(typeof(Player), nameof(Player.AddCurrencyToSelectedPayable))]
        [HarmonyPrefix]
        private static bool InsertCoin(Player __instance) => BeforeInsertCoin(__instance);

        [HarmonyPatch(typeof(Payable), "SendInteractingPlayer", new[] { typeof(int) })]
        [HarmonyPrefix]
        private static bool SendPlayer(Payable __instance) => !Payables.ContainsKey(__instance.Pointer);

        [HarmonyPatch(typeof(Payable), "SendTransactionStarted", new[] { typeof(Player) })]
        [HarmonyPrefix]
        private static bool SendStarted(Payable __instance) => !Payables.ContainsKey(__instance.Pointer);
    }
}

#if MONO
public sealed class CitizenSettlementUpgradeOwner : MonoBehaviour, IPayableComponentOwner
#else
public sealed class CitizenSettlementUpgradeOwner : MonoBehaviour
#endif
{
#if IL2CPP
    public CitizenSettlementUpgradeOwner(IntPtr pointer) : base(pointer) { }
#endif
    public PayAction OnPay => PatchWorld_CitizenSettlement.PayCallback(this.Pointer);
    public bool CanPay(Player player) => PatchWorld_CitizenSettlement.CanPay(this.Pointer, player);
#if MONO
    public bool IsLocked(Player player, out LockIndicator.LockReason reason)
    {
        reason = PatchWorld_CitizenSettlement.LockReason(this.Pointer);
        return reason != LockIndicator.LockReason.NotLocked;
    }
#else
    public bool IsLocked(Player player, IntPtr reason)
    {
        if (reason == IntPtr.Zero) return true;
        var value = PatchWorld_CitizenSettlement.LockReason(this.Pointer);
        Marshal.WriteInt32(reason, (int)value);
        return value != LockIndicator.LockReason.NotLocked;
    }
#endif
}
