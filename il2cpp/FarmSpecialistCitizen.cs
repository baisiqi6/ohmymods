using System;
using System.Collections.Generic;
#if !ZHUGE_CORE_ONLY
using UnityEngine;
using Object = UnityEngine.Object;
#if ANDROID
using Il2Cpp;
#endif
#if MONO
using Coatsink.Common;
using HarmonyLib;
#endif
#endif

namespace KingdomEnhancedMod;

internal enum FarmSpecialistKind { None = 0, MuNiu = 1, PastureKeeper = 2, PastureGroom = 3 }

internal sealed class FarmSpecialistTracking<TTool, TCitizen>
{
    internal sealed class ToolEntry
    {
        internal readonly FarmSpecialistKind Kind;
        internal readonly TTool Data;
        internal bool Transferred { get; private set; }

        internal ToolEntry(FarmSpecialistKind kind, TTool data) => (Kind, Data) = (kind, data);

        internal bool TryTransfer()
        {
            if (Transferred) return false;
            Transferred = true;
            return true;
        }
    }

    private readonly Dictionary<int, ToolEntry> _tools = new();
    private readonly Dictionary<int, (FarmSpecialistKind Kind, TCitizen Data)> _citizens = new();

    internal Dictionary<int, ToolEntry>.ValueCollection Tools => _tools.Values;
    internal Dictionary<int, (FarmSpecialistKind Kind, TCitizen Data)>.ValueCollection Citizens => _citizens.Values;

    internal bool TrackTool(int id, FarmSpecialistKind kind, TTool data)
        => kind != FarmSpecialistKind.None && _tools.TryAdd(id, new(kind, data));

    internal bool TryGetTool(int id, out ToolEntry entry) => _tools.TryGetValue(id, out entry);
    internal bool EndTool(int id, out ToolEntry entry) => _tools.Remove(id, out entry);

    internal bool BindCitizen(int id, FarmSpecialistKind kind, TCitizen data)
        => kind != FarmSpecialistKind.None && _citizens.TryAdd(id, (kind, data));

    internal bool TryGetCitizen(int id, out (FarmSpecialistKind Kind, TCitizen Data) entry)
        => _citizens.TryGetValue(id, out entry);

    internal bool ReleaseCitizen(int id, out (FarmSpecialistKind Kind, TCitizen Data) entry)
        => _citizens.Remove(id, out entry);

    internal void Clear()
    {
        _tools.Clear();
        _citizens.Clear();
    }
}

internal static class FarmSpecialistCitizen
{
    internal static void MatchNearestIndices(IReadOnlyList<float> savedXs, IReadOnlyList<float> liveXs,
        float maxDistance, List<(int SavedIndex, int LiveIndex)> matches)
    {
        matches.Clear();
        if (!float.IsFinite(maxDistance) || maxDistance < 0f || savedXs.Count == 0 || liveXs.Count == 0) return;
        var savedUsed = new bool[savedXs.Count];
        var liveUsed = new bool[liveXs.Count];
        while (matches.Count < Math.Min(savedXs.Count, liveXs.Count))
        {
            float bestDistance = maxDistance;
            int bestSaved = -1, bestLive = -1;
            for (int s = 0; s < savedXs.Count; s++)
            {
                if (savedUsed[s]) continue;
                for (int l = 0; l < liveXs.Count; l++)
                {
                    if (liveUsed[l]) continue;
                    float distance = MathF.Abs(savedXs[s] - liveXs[l]);
                    if (distance <= bestDistance && (bestSaved < 0 || distance < bestDistance))
                        (bestSaved, bestLive, bestDistance) = (s, l, distance);
                }
            }
            if (bestSaved < 0) return;
            savedUsed[bestSaved] = liveUsed[bestLive] = true;
            matches.Add((bestSaved, bestLive));
        }
    }

    internal enum CoinShieldOutcome { Ignore = 0, AbsorbWithCoins = 1, DropRemainingCoinsAndDemote = 2 }

    internal static CoinShieldOutcome EvaluateCoinShieldHit(int heldCoins, int damageMultiplier)
    {
        if (heldCoins <= 0 || damageMultiplier <= 0) return CoinShieldOutcome.Ignore;
        return heldCoins >= damageMultiplier
            ? CoinShieldOutcome.AbsorbWithCoins
            : CoinShieldOutcome.DropRemainingCoinsAndDemote;
    }

    internal static bool UsesCoinShield(FarmSpecialistKind kind)
        => kind == FarmSpecialistKind.PastureKeeper || kind == FarmSpecialistKind.PastureGroom;

#if !ZHUGE_CORE_ONLY
    internal struct DamageShieldState
    {
        internal bool Active;
        internal bool DropCoinsBeforeDemote;
        internal float CoinDropProbability;
        internal int DemoteAtCoins;
        internal DroppableTool DropItem;
    }

    private static readonly Dictionary<int, float> PopSpawnXs = new();
    private sealed class Tool
    {
        internal int Id;
        internal DroppableTool Native;
        internal SpriteRenderer Renderer;
        internal Sprite OriginalSprite;
        internal Animator Animator;
        internal bool AnimatorEnabled;
        internal bool SelfDestruct;
    }

    private sealed class Citizen
    {
        internal int Id;
        internal Farmer Native;
        internal Mover Mover;
        internal Mover.FacingMode NativeFacingMode;
        internal Rigidbody2D Body;
        internal Wallet Wallet;
        internal bool OnlyPlayerCoins, CanGrabCoins;
        internal SpriteRenderer NativeRenderer, Visual;
        internal bool NativeRendererEnabled;
        internal float KnockbackRemaining;
    }

    private static readonly FarmSpecialistTracking<Tool, Citizen> Tracking = new();
    private static readonly Dictionary<FarmSpecialistKind, Sprite> ToolSprites = new();
    private static readonly Dictionary<FarmSpecialistKind, (Action<Farmer, DroppableTool> Promoted,
        Action<Farmer> Released, Action<int, bool> ToolEnded, Func<bool> CanPickup)> Callbacks = new();

#if BIE || (ANDROID && IL2CPP)
    internal readonly record struct ClientCitizenPose(short NetId, byte Frame, bool FacingRight, float X, float Y, float Z);

    private sealed class ClientTool
    {
        internal short NetId;
        internal DroppableTool Native;
        internal SpriteRenderer Renderer;
        internal Sprite OriginalSprite;
        internal Animator Animator;
        internal bool AnimatorEnabled;
    }

    private sealed class ClientCitizen
    {
        internal short NetId;
        internal Farmer Native;
        internal SpriteRenderer NativeRenderer, Visual;
        internal bool NativeRendererEnabled;
        internal int LastFrame = -1;
    }

    private static readonly Dictionary<FarmSpecialistKind, List<ClientTool>> ClientTools = new();
    private static readonly Dictionary<FarmSpecialistKind, List<ClientCitizen>> ClientCitizens = new();

    internal static short TryGetDynamicNetId(GameObject go)
    {
        short id = go == null ? (short)0
            : NetworkPostbox.Instance?.GetHeaderFromDynamicObject(go, tolerateFaults: true)?.NetID ?? 0;
        return id > 0 ? id : (short)0;
    }

    internal static bool TryFindDynamicObject(short netId, Transform layer, out GameObject go)
    {
        go = null;
        if (netId <= 0 || layer == null) return false;
        var objects = NetworkPostbox.Instance?.DynamicObjects;
        if (objects == null || !objects.TryGetValue(netId, out var header) || header == null || header.NetID != netId)
            return false;
        var candidate = header.referencedGO;
        if (candidate == null || !candidate.activeInHierarchy || !candidate.transform.IsChildOf(layer)) return false;
        go = candidate;
        return true;
    }

    internal static void CollectToolNetIds(FarmSpecialistKind kind, Transform layer, List<short> netIds, int maxCount)
    {
        netIds.Clear();
        foreach (var entry in Tracking.Tools)
        {
            if (netIds.Count >= maxCount) break;
            var tool = entry.Data.Native;
            if (entry.Kind != kind || entry.Transferred || !IsGroundTool(tool, layer)) continue;
            short netId = TryGetDynamicNetId(tool.gameObject);
            if (netId > 0) netIds.Add(netId);
        }
    }

    internal static void SyncClientTools(FarmSpecialistKind kind, ReadOnlySpan<short> netIds, Transform layer, Sprite spriteOverride)
    {
        if (!ClientTools.TryGetValue(kind, out var tools)) ClientTools.Add(kind, tools = new());
        for (int i = tools.Count - 1; i >= 0; i--)
        {
            var entry = tools[i];
            if (netIds.IndexOf(entry.NetId) >= 0 && IsGroundTool(entry.Native, layer)
                && TryFindDynamicObject(entry.NetId, layer, out var go) && go == entry.Native.gameObject) continue;
            RestoreClientTool(entry);
            tools.RemoveAt(i);
        }

        if (spriteOverride == null) return;
        foreach (short netId in netIds)
        {
            if (!TryFindDynamicObject(netId, layer, out var go)) continue;
            ClientTool entry = null;
            foreach (var tracked in tools)
                if (tracked.NetId == netId) { entry = tracked; break; }
            if (entry == null)
            {
                var tool = go.GetComponent<DroppableTool>();
                if (!IsGroundTool(tool, layer)) continue;
                var renderer = tool.GetComponentInChildren<SpriteRenderer>(true);
                var animator = tool.GetComponentInChildren<Animator>(true);
                entry = new ClientTool
                {
                    NetId = netId, Native = tool, Renderer = renderer, OriginalSprite = renderer != null ? renderer.sprite : null,
                    Animator = animator, AnimatorEnabled = animator != null && animator.enabled,
                };
                tools.Add(entry);
            }

            if (entry.Animator != null && entry.Animator.enabled) entry.Animator.enabled = false;
            if (entry.Renderer != null && entry.Renderer.sprite != spriteOverride) entry.Renderer.sprite = spriteOverride;
        }
    }

    private static void RestoreClientTool(ClientTool tool)
    {
        if (tool.Renderer != null) tool.Renderer.sprite = tool.OriginalSprite;
        if (tool.Animator != null) tool.Animator.enabled = tool.AnimatorEnabled;
    }

    internal static void SyncClientCitizens(FarmSpecialistKind kind, ReadOnlySpan<ClientCitizenPose> poses,
        Transform layer, SpriteRenderer reference, Func<int, Sprite> spriteForFrame, float dt, bool paused, int orderOffset = 0)
    {
        if (!ClientCitizens.TryGetValue(kind, out var citizens)) ClientCitizens.Add(kind, citizens = new());
        for (int i = citizens.Count - 1; i >= 0; i--)
        {
            var entry = citizens[i];
            bool present = false;
            foreach (var pose in poses)
                if (pose.NetId == entry.NetId) { present = true; break; }
            if (present) continue;
            DestroyClientCitizen(entry);
            citizens.RemoveAt(i);
        }

        if (layer == null) return;
        foreach (var pose in poses)
        {
            if (pose.NetId <= 0) continue;
            ClientCitizen entry = null;
            foreach (var tracked in citizens)
                if (tracked.NetId == pose.NetId) { entry = tracked; break; }
            if (entry == null)
            {
                entry = new ClientCitizen { NetId = pose.NetId };
                citizens.Add(entry);
            }

            // Online guests can have a disabled Farmer with an enabled renderer.
            var farmer = TryFindDynamicObject(pose.NetId, layer, out var go) ? go.GetComponent<Farmer>() : null;
            if (entry.Native != farmer || (farmer == null && entry.NativeRenderer != null))
            {
                RestoreClientFarmer(entry);
                if (farmer != null)
                {
                    entry.Native = farmer;
                    entry.NativeRenderer = FarmerRenderer(farmer);
                    entry.NativeRendererEnabled = entry.NativeRenderer != null && entry.NativeRenderer.enabled;
                }
            }
            if (entry.NativeRenderer != null) entry.NativeRenderer.enabled = false;

            bool first = entry.Visual == null;
            if (first)
            {
                var root = new GameObject("KEM_FarmSpecialist_" + kind);
                root.transform.SetParent(layer, false);
                entry.Visual = root.AddComponent<SpriteRenderer>();
                ZhugeVisuals.ApplyAppearance(entry.Visual, reference, orderOffset);
                if (orderOffset == 0) entry.Visual.sortingOrder = 0;
            }
            var visual = entry.Visual;
            if (first || entry.LastFrame != pose.Frame || visual.sprite == null)
            {
                visual.sprite = spriteForFrame(pose.Frame);
                entry.LastFrame = pose.Frame;
            }
            ZhugeVisuals.SetFlipX(visual, !pose.FacingRight);
            var target = new Vector3(pose.X, pose.Y, pose.Z);
            var current = visual.transform.position;
            if (first || (target - current).sqrMagnitude > 2.25f * 2.25f)
                ZhugeVisuals.SetPosition(visual.transform, target);
            else if (!paused && dt > 0f)
                ZhugeVisuals.SetPosition(visual.transform, Vector3.Lerp(current, target, Mathf.Min(1f, 14f * dt)));
        }
    }

    internal static void SyncClientHiddenFarmers(FarmSpecialistKind kind, ReadOnlySpan<short> netIds, Transform layer)
    {
        if (!ClientCitizens.TryGetValue(kind, out var citizens)) ClientCitizens.Add(kind, citizens = new());
        for (int i = citizens.Count - 1; i >= 0; i--)
        {
            var entry = citizens[i];
            if (netIds.IndexOf(entry.NetId) >= 0) continue;
            RestoreClientFarmer(entry);
            citizens.RemoveAt(i);
        }

        foreach (short netId in netIds)
        {
            if (netId <= 0) continue;
            ClientCitizen entry = null;
            foreach (var tracked in citizens)
                if (tracked.NetId == netId) { entry = tracked; break; }

            var farmer = TryFindDynamicObject(netId, layer, out var go) ? go.GetComponent<Farmer>() : null;
            if (entry == null)
            {
                if (farmer == null) continue;
                entry = new ClientCitizen { NetId = netId };
                citizens.Add(entry);
            }
            if (entry.Native != farmer || (farmer == null && entry.NativeRenderer != null))
            {
                RestoreClientFarmer(entry);
                if (farmer != null)
                {
                    entry.Native = farmer;
                    entry.NativeRenderer = FarmerRenderer(farmer);
                    entry.NativeRendererEnabled = entry.NativeRenderer != null && entry.NativeRenderer.enabled;
                }
            }
            if (entry.NativeRenderer != null) entry.NativeRenderer.enabled = false;
        }
    }

    private static void RestoreClientFarmer(ClientCitizen entry)
    {
        if (entry.NativeRenderer != null) entry.NativeRenderer.enabled = entry.NativeRendererEnabled;
        entry.Native = null;
        entry.NativeRenderer = null;
    }

    private static void DestroyClientCitizen(ClientCitizen entry)
    {
        RestoreClientFarmer(entry);
        if (entry.Visual == null) return;
        ZhugeVisuals.SetEnabled(entry.Visual, false);
        Object.Destroy(entry.Visual.gameObject);
    }

    private static void ReleaseClientFarmer(Farmer farmer)
    {
        if (farmer == null) return;
        foreach (var citizens in ClientCitizens.Values)
            foreach (var citizen in citizens)
                if (citizen.Native == farmer) RestoreClientFarmer(citizen);
    }

    private static void ReleaseClientTool(Droppable droppable)
    {
        foreach (var tools in ClientTools.Values)
            for (int i = tools.Count - 1; i >= 0; i--)
                if (tools[i].Native == droppable)
                {
                    RestoreClientTool(tools[i]);
                    tools.RemoveAt(i);
                }
    }

    internal static void ClearClient(FarmSpecialistKind? kind = null)
    {
        foreach (var pair in ClientTools)
        {
            if (kind.HasValue && pair.Key != kind.Value) continue;
            foreach (var entry in pair.Value) RestoreClientTool(entry);
            pair.Value.Clear();
        }
        foreach (var pair in ClientCitizens)
        {
            if (kind.HasValue && pair.Key != kind.Value) continue;
            foreach (var entry in pair.Value) DestroyClientCitizen(entry);
            pair.Value.Clear();
        }
    }
#endif

#if MONO
    // These fields are public in the IL2CPP interop assemblies and private in the Mono assembly.
    private static readonly AccessTools.FieldRef<Farmer, IHaglet> FarmerBehaviour =
        AccessTools.FieldRefAccess<Farmer, IHaglet>("behaviour");
    private static readonly AccessTools.FieldRef<Farmer, Farmland> FarmerFarmland =
        AccessTools.FieldRefAccess<Farmer, Farmland>("_farmland");
    private static readonly AccessTools.FieldRef<Farmer, Forageable> FarmerJob =
        AccessTools.FieldRefAccess<Farmer, Forageable>("_currentJob");
    private static readonly AccessTools.FieldRef<Farmer, Forageable> FarmerQueuedJob =
        AccessTools.FieldRefAccess<Farmer, Forageable>("_queuedJob");
    private static readonly AccessTools.FieldRef<Farmer, SpriteRenderer> FarmerRenderer =
        AccessTools.FieldRefAccess<Farmer, SpriteRenderer>("_spriteRenderer");
    private static readonly AccessTools.FieldRef<Farmer, Mover> FarmerMover =
        AccessTools.FieldRefAccess<Farmer, Mover>("_mover");
    private static readonly AccessTools.FieldRef<Farmer, Rigidbody2D> FarmerBody =
        AccessTools.FieldRefAccess<Farmer, Rigidbody2D>("_rigidbody");
    private static readonly AccessTools.FieldRef<Farmer, Wallet> FarmerWallet =
        AccessTools.FieldRefAccess<Farmer, Wallet>("_wallet");
    private static readonly System.Reflection.MethodInfo GetShopPrefab = AccessTools.Method(
        typeof(ShopPlanner), "GetShopPrefab", new[] { typeof(PayableShop.ShopType) });
#else
    private static SpriteRenderer FarmerRenderer(Farmer farmer) => farmer._spriteRenderer;
#endif

    internal static void RegisterCallbacks(FarmSpecialistKind kind, Action<Farmer, DroppableTool> onPromoted,
        Action<Farmer> onReleased, Action<int, bool> onToolEnded, Func<bool> canPickup = null)
    {
        if (kind != FarmSpecialistKind.None) Callbacks[kind] = (onPromoted, onReleased, onToolEnded, canPickup);
    }

    // Register at scene setup as well when saved citizens are restored before any tool is tracked.
    internal static void SetToolSprite(FarmSpecialistKind kind, Sprite spriteOverride)
    {
        if (kind == FarmSpecialistKind.None) return;
        if (spriteOverride == null) ToolSprites.Remove(kind);
        else ToolSprites[kind] = spriteOverride;
    }

    internal static DroppableTool SpawnTool(Transform layer, GameObject dropper, FarmSpecialistKind kind,
        Vector3 worldPos, Vector2 dropForce, Sprite spriteOverride)
    {
        if (layer == null || kind == FarmSpecialistKind.None) return null;
        var managers = Managers.Inst;
        if (managers == null || managers.pools == null) return null;
        var prefab = FindScythePrefab(managers);
        if (prefab == null) return null;
        if (Pool.GetPoolFromPrefabAsset(prefab.gameObject) == null
            && managers.pools.CreatePoolFor(prefab.gameObject) == null) return null;

        var tool = Pool.Spawn(prefab, worldPos, Quaternion.identity, layer);
        if (tool == null) return null;
        tool.dropper = dropper;
        tool.Drop(dropForce, PickUpPolicy.Anybody);
        if (!TrackExistingTool(tool, kind, spriteOverride))
        {
            Pool.Despawn(tool.gameObject);
            return null;
        }
        return tool;
    }

    private static DroppableTool FindScythePrefab(Managers managers)
    {
        var holder = managers.holder;
        var farmer = holder != null ? holder.GetCharacterByTag("Farmer") : null;
        if (farmer != null) farmer = BiomeData.GetAssetSwap(farmer.gameObject)?.GetComponent<Character>();
        var prefab = farmer != null ? farmer.dropItem : null;
        var planner = managers.shopPlanner;
        if (prefab == null && planner != null)
        {
#if MONO
            var shop = GetShopPrefab?.Invoke(planner, new object[] { PayableShop.ShopType.Scythe }) as GameObject;
#else
            var shop = planner.GetShopPrefab(PayableShop.ShopType.Scythe);
#endif
            var payable = shop != null ? shop.GetComponent<PayableShop>() : null;
            if (payable != null) prefab = AsTool(payable.itemPrefab);
        }
        if (prefab == null)
            prefab = Resources.Load<DroppableTool>("Prefabs/Objects/ToolScythe")
                ?? Resources.Load<GameObject>("Prefabs/Objects/ToolScythe")?.GetComponent<DroppableTool>();
        if (prefab == null)
        {
            foreach (var candidate in Resources.LoadAll<DroppableTool>("Prefabs/Objects"))
            {
                if (candidate == null || candidate.name != "ToolScythe") continue;
                prefab = candidate;
                break;
            }
        }
        return prefab != null ? BiomeData.GetAssetSwap(prefab.gameObject)?.GetComponent<DroppableTool>() : null;
    }

    internal static bool TrackExistingTool(DroppableTool tool, FarmSpecialistKind kind, Sprite spriteOverride)
    {
        if (tool == null || kind == FarmSpecialistKind.None) return false;
        int id = tool.GetInstanceID();
        if (Tracking.TryGetTool(id, out var existing)) return existing.Kind == kind && !existing.Transferred;

        var renderer = tool.GetComponentInChildren<SpriteRenderer>(true);
        var animator = tool.GetComponentInChildren<Animator>(true);
        var data = new Tool
        {
            Id = id, Native = tool, Renderer = renderer, OriginalSprite = renderer != null ? renderer.sprite : null,
            Animator = animator, AnimatorEnabled = animator != null && animator.enabled, SelfDestruct = tool.selfDestruct,
        };
        if (!Tracking.TrackTool(id, kind, data)) return false;
        if (spriteOverride != null) SetToolSprite(kind, spriteOverride);
        else ToolSprites.TryGetValue(kind, out spriteOverride);
        if (animator != null) animator.enabled = false;
        if (renderer != null && spriteOverride != null) renderer.sprite = spriteOverride;
        tool.selfDestruct = false;
        // A demotion drop may already be waiting in the native despawn coroutine.
        if (data.SelfDestruct) RestartPickupPolicy(tool);
        return true;
    }

    internal static bool IsSpecialistTool(Droppable droppable) => TryGetToolKind(droppable, out _);

    internal static bool TryGetToolKind(Droppable droppable, out FarmSpecialistKind kind)
    {
        kind = FarmSpecialistKind.None;
        if (droppable == null || !Tracking.TryGetTool(droppable.GetInstanceID(), out var entry)) return false;
        if (entry.Transferred) return false;
        kind = entry.Kind;
        return true;
    }

    internal static int CountTools(FarmSpecialistKind kind, Transform layer)
    {
        int count = 0;
        foreach (var entry in Tracking.Tools)
            if (entry.Kind == kind && !entry.Transferred && IsGroundTool(entry.Data.Native, layer)) count++;
        return count;
    }

    internal static void CollectToolXs(FarmSpecialistKind kind, Transform layer, List<float> xs)
    {
        xs.Clear();
        foreach (var entry in Tracking.Tools)
        {
            var tool = entry.Data.Native;
            if (entry.Kind == kind && !entry.Transferred && IsGroundTool(tool, layer))
                xs.Add(tool.transform.position.x);
        }
    }

    private static bool IsGroundTool(DroppableTool tool, Transform layer)
        => layer != null && tool != null && tool.isActiveAndEnabled && !tool.pickedUp && tool.transform.IsChildOf(layer);

    internal static bool BindCitizen(Farmer farmer, FarmSpecialistKind kind, Transform layer, SpriteRenderer reference,
        int orderOffset = 2, bool attachVisual = true)
    {
        if (farmer == null || layer == null || kind == FarmSpecialistKind.None) return false;
        int id = farmer.gameObject.GetInstanceID();
        if (Tracking.TryGetCitizen(id, out var existing)) return existing.Kind == kind;

#if MONO
        var wallet = FarmerWallet(farmer);
        var mover = FarmerMover(farmer);
        var body = FarmerBody(farmer);
#else
        var wallet = farmer._wallet;
        var mover = farmer._mover;
        var body = farmer._rigidbody;
#endif
        var renderer = FarmerRenderer(farmer);
        SpriteRenderer visual = null;
        if (attachVisual)
        {
            var root = new GameObject("KEM_FarmSpecialist_" + kind);
            root.transform.SetParent(layer, false);
            visual = root.AddComponent<SpriteRenderer>();
            ZhugeVisuals.ApplyAppearance(visual, reference, orderOffset);
            if (orderOffset == 0) visual.sortingOrder = 0;
        }
        var citizen = new Citizen
        {
            Id = id, Native = farmer, Mover = mover, Body = body, Wallet = wallet,
            NativeFacingMode = mover != null ? mover.facingMode : default,
            OnlyPlayerCoins = wallet != null && wallet.onlyGrabPlayerCoins,
            CanGrabCoins = wallet != null && wallet.CanGrabCoins,
            NativeRenderer = renderer, NativeRendererEnabled = renderer != null && renderer.enabled, Visual = visual,
        };
        Tracking.BindCitizen(id, kind, citizen);

#if MONO
        FarmerBehaviour(farmer)?.Stop(true);
        FarmerFarmland(farmer) = null;
        FarmerJob(farmer) = null;
        FarmerQueuedJob(farmer) = null;
#else
        farmer.behaviour?.TryCast<Coatsink.Common.Haglet>()?.Stop(true);
        farmer._farmland = null;
        farmer._currentJob = null;
        farmer._queuedJob = null;
#endif
        if (wallet != null)
        {
            wallet.CanGrabCoins = true;
            wallet.onlyGrabPlayerCoins = true;
        }
        if (renderer != null) renderer.enabled = false;
        if (mover != null) mover.Stop();
        return true;
    }

    internal static void UnbindCitizen(Farmer farmer, bool restoreNative)
        => ReleaseCitizen(farmer, restoreNative, resumeBehaviour: true);

    private static void ReleaseCitizen(Farmer farmer, bool restoreNative, bool resumeBehaviour)
    {
        if (farmer == null || !Tracking.ReleaseCitizen(farmer.gameObject.GetInstanceID(), out var entry)) return;
        RestoreCitizen(entry.Data, restoreNative, resumeBehaviour);
        if (Callbacks.TryGetValue(entry.Kind, out var callbacks)) callbacks.Released?.Invoke(farmer);
    }

    private static void RestoreCitizen(Citizen citizen, bool restoreNative, bool resumeBehaviour)
    {
        if (citizen.Visual != null)
        {
            citizen.Visual.enabled = false;
            Object.Destroy(citizen.Visual.gameObject);
        }
        if (!restoreNative) return;
        if (citizen.NativeRenderer != null) citizen.NativeRenderer.enabled = citizen.NativeRendererEnabled;
        if (citizen.Wallet != null)
        {
            citizen.Wallet.CanGrabCoins = citizen.CanGrabCoins;
            citizen.Wallet.onlyGrabPlayerCoins = citizen.OnlyPlayerCoins;
        }
        if (citizen.Mover != null)
        {
            citizen.Mover.Stop();
            citizen.Mover.facingMode = citizen.NativeFacingMode;
        }
        if (resumeBehaviour && citizen.Native != null && citizen.Native.isActiveAndEnabled)
        {
#if MONO
            var behaviour = FarmerBehaviour(citizen.Native);
#else
            var behaviour = citizen.Native.behaviour?.TryCast<Coatsink.Common.Haglet>();
#endif
            behaviour?.Reset();
            behaviour?.Start();
        }
    }

    internal static bool IsKnockedBack(Farmer farmer)
        => farmer != null && Tracking.TryGetCitizen(farmer.gameObject.GetInstanceID(), out var entry)
            && entry.Data.KnockbackRemaining > 0f;

    internal static bool SyncCitizenPosition(Farmer farmer, bool facingRight, float desiredX, float dt,
        Vector3? scaleOverride = null)
    {
        if (farmer == null || !Tracking.TryGetCitizen(farmer.gameObject.GetInstanceID(), out var entry)) return false;
        var citizen = entry.Data;
        var transform = farmer.transform;
        var position = transform.position;
        var body = citizen.Body;
        var velocity = body != null ? body.velocity : Vector2.zero;
        bool recovering = IsKnockedBack(farmer);
        if (recovering) citizen.KnockbackRemaining -= dt;
        else if (MathF.Abs(velocity.x) > 1.5f) citizen.KnockbackRemaining = 0.25f;
        if (citizen.KnockbackRemaining > 0f) return false;

        if (recovering) desiredX = position.x;
        if (citizen.Mover != null)
        {
            citizen.Mover.Stop();
            citizen.Mover.facingMode = facingRight ? Mover.FacingMode.Right : Mover.FacingMode.Left;
        }
        var nativeScale = transform.localScale;
        var scale = scaleOverride ?? nativeScale;
        scale.x = facingRight ? MathF.Abs(scale.x) : -MathF.Abs(scale.x);
        if (scale != nativeScale) ZhugeVisuals.SetLocalScale(transform, scale);
        position.x = desiredX;
        if (body != null)
        {
            var bodyPosition = body.position;
            bodyPosition.x = desiredX;
            body.position = bodyPosition;
            body.velocity = new Vector2(0f, velocity.y);
        }
        ZhugeVisuals.SetPosition(transform, position);
        return !recovering;
    }

    internal static float UpdateCitizenPose(Farmer farmer, Sprite sprite, bool facingRight, float desiredX,
        Vector3 layerGroundPos, float dt)
    {
        if (farmer == null) return desiredX;
        if (!Tracking.TryGetCitizen(farmer.gameObject.GetInstanceID(), out var entry)) return farmer.transform.position.x;
        SyncCitizenPosition(farmer, facingRight, desiredX, dt);
        float x = farmer.transform.position.x;
        var citizen = entry.Data;
        var visual = citizen.Visual;
        if (visual == null) return x;
        if (visual.sprite != sprite) visual.sprite = sprite;
        ZhugeVisuals.SetFlipX(visual, !facingRight);
        layerGroundPos.x = x;
        ZhugeVisuals.SetPosition(visual.transform, layerGroundPos);
        return x;
    }

    internal static bool HasCitizens => Tracking.Citizens.Count != 0;

    internal static bool IsSpecialist(Farmer farmer) => TryGetKind(farmer, out _);
    internal static bool IsSpecialist(GameObject root) => root != null && Tracking.TryGetCitizen(root.GetInstanceID(), out _);
    internal static bool IsProtectedEmbarkee(Embarkee embarkee) => embarkee != null && IsSpecialist(embarkee.gameObject);

    internal static bool TryGetKind(Farmer farmer, out FarmSpecialistKind kind)
    {
        kind = FarmSpecialistKind.None;
        if (farmer == null || !Tracking.TryGetCitizen(farmer.gameObject.GetInstanceID(), out var entry)) return false;
        kind = entry.Kind;
        return true;
    }

    internal static bool ShouldBlockToolPickup(Droppable droppable, IPickupAttributeProvider picker)
    {
        if (!TryGetToolKind(droppable, out var kind)) return false;
        var go = picker?.GetGO;
        if (go == null) return false;
        var warrior = go.GetComponent<WarriorPeasant>();
        if (warrior != null && (warrior.DespawnOnLoad || warrior.PlayerId != -1)) return true;
        return Callbacks.TryGetValue(kind, out var callbacks) && callbacks.CanPickup != null && !callbacks.CanPickup();
    }

    internal static bool IsTemporaryOrPlayerControlled(Farmer farmer)
        => farmer != null && (farmer.DespawnOnLoad || farmer.PlayerId != -1);

    // Promote returns the replacement Farmer before native pickup despawns the tool.
    internal static void OnCharacterPromoted(DroppableTool tool, Character promoted)
    {
        if (tool == null || promoted == null || !Tracking.TryGetTool(tool.GetInstanceID(), out var entry)) return;
        var farmer = promoted.GetComponent<Farmer>();
        if (farmer != null && !IsTemporaryOrPlayerControlled(farmer) && Callbacks.TryGetValue(entry.Kind, out var callbacks) &&
            callbacks.Promoted != null && entry.TryTransfer())
            callbacks.Promoted(farmer, tool);
    }

    internal static void OnCharacterDropItem(Character character, Droppable dropped)
    {
        if (character == null || dropped == null || !TryGetKind(character.GetComponent<Farmer>(), out var kind)) return;
        ToolSprites.TryGetValue(kind, out var sprite);
        TrackExistingTool(AsTool(dropped), kind, sprite);
    }

    private static DroppableTool AsTool(Droppable droppable)
    {
        if (droppable == null) return null;
#if IL2CPP
        return droppable.TryCast<DroppableTool>();
#else
        return droppable as DroppableTool;
#endif
    }

    // Demote cleanup runs after DropItem so the native drop can inherit the kind.
    internal static void OnCharacterDemote(Character character)
    {
        if (character != null) ReleaseCitizen(character.GetComponent<Farmer>(), true, resumeBehaviour: false);
    }

    internal static void OnCharacterPreReceiveDamage(Character character, int damageMultiplier, out DamageShieldState state)
    {
        state = default;
        if (!HasCitizens || character == null) return;
        var farmer = character.GetComponent<Farmer>();
        if (!TryGetKind(farmer, out var kind) || !UsesCoinShield(kind)) return;
        var wallet = character.wallet;
        int heldCoins = wallet != null ? wallet.Coins : 0;
        var outcome = EvaluateCoinShieldHit(heldCoins, damageMultiplier);
        if (outcome == CoinShieldOutcome.Ignore) return;

        state = new DamageShieldState
        {
            Active = true,
            DropCoinsBeforeDemote = character.dropCoinsBeforeDemote,
            CoinDropProbability = character.coinDropProbability,
            DemoteAtCoins = character.demoteAtCoins,
            DropItem = character.dropItem,
        };
        character.dropCoinsBeforeDemote = true;
        character.coinDropProbability = 1f;
        if (outcome == CoinShieldOutcome.AbsorbWithCoins)
        {
            character.demoteAtCoins = -1;
            character.dropItem = null;
        }
        else
        {
            character.demoteAtCoins = 0;
        }
    }

    internal static void OnCharacterPostReceiveDamage(Character character, DamageShieldState state)
    {
        if (!state.Active || character == null) return;
        character.dropCoinsBeforeDemote = state.DropCoinsBeforeDemote;
        character.coinDropProbability = state.CoinDropProbability;
        character.demoteAtCoins = state.DemoteAtCoins;
        character.dropItem = state.DropItem;
    }

    internal static void OnFarmerDisabled(Farmer farmer)
    {
#if BIE || (ANDROID && IL2CPP)
        ReleaseClientFarmer(farmer);
#endif
        if (farmer != null) PopSpawnXs.Remove(farmer.gameObject.GetInstanceID());
        ReleaseCitizen(farmer, true, resumeBehaviour: false);
    }

    internal static void OnFarmerEnabled(Farmer farmer)
    {
        if (farmer == null) return;
#if BIE || (ANDROID && IL2CPP)
        ReleaseClientFarmer(farmer);
#endif
        if (IslandSaveData.poppingObjectsToScene)
        {
            float x = farmer.transform.position.x;
            if (float.IsFinite(x)) PopSpawnXs[farmer.gameObject.GetInstanceID()] = x;
        }
        if (IsSpecialist(farmer)) ReleaseCitizen(farmer, true, resumeBehaviour: false);
    }

    internal static bool TryGetPopSpawnX(Farmer farmer, out float x)
    {
        if (farmer != null && PopSpawnXs.TryGetValue(farmer.gameObject.GetInstanceID(), out x)) return true;
        x = 0f;
        return false;
    }

    internal static void ClearPopSpawnXs() => PopSpawnXs.Clear();

    internal static void OnDroppableDisabled(Droppable droppable)
    {
        if (droppable == null) return;
        int id = droppable.GetInstanceID();
#if BIE || (ANDROID && IL2CPP)
        ReleaseClientTool(droppable);
#endif
        if (!Tracking.EndTool(id, out var entry)) return;
        bool pickedUp = droppable.pickedUp;
        RestoreTool(entry.Data);
        if (Callbacks.TryGetValue(entry.Kind, out var callbacks)) callbacks.ToolEnded?.Invoke(id, pickedUp);
    }

    private static void RestoreTool(Tool tool)
    {
        if (tool.Renderer != null) tool.Renderer.sprite = tool.OriginalSprite;
        if (tool.Animator != null) tool.Animator.enabled = tool.AnimatorEnabled;
        if (tool.Native != null)
        {
            tool.Native.selfDestruct = tool.SelfDestruct;
            if (tool.SelfDestruct && tool.Native.isActiveAndEnabled) RestartPickupPolicy(tool.Native);
        }
    }

    private static void RestartPickupPolicy(DroppableTool tool)
    {
        var policy = tool.pickUpPolicy;
        tool.pickUpPolicy = policy;
    }

    internal static void OnPreReassignFarms(Kingdom kingdom, List<Farmer> tempRemoved)
    {
        tempRemoved.Clear();
        if (kingdom == null) return;
#if MONO
        var farmers = kingdom.Farmers;
#else
        var farmers = kingdom._farmers;
#endif
        if (farmers == null) return;
        foreach (var entry in Tracking.Citizens)
        {
            var farmer = entry.Data.Native;
            if (farmer != null && farmers.Remove(farmer)) tempRemoved.Add(farmer);
        }
    }

    internal static void OnPostReassignFarms(Kingdom kingdom, List<Farmer> tempRemoved)
    {
        if (kingdom != null)
        {
#if MONO
            var farmers = kingdom.Farmers;
#else
            var farmers = kingdom._farmers;
#endif
            if (farmers != null)
                foreach (var farmer in tempRemoved)
                    if (farmer != null && farmer.isActiveAndEnabled) farmers.Add(farmer);
        }
        tempRemoved.Clear();
    }

    internal static void Clear(bool restoreNative, FarmSpecialistKind? kind = null, bool resumeBehaviour = true,
        bool clearPopSpawnXs = false)
    {
        var tools = new List<Tool>();
        foreach (var entry in Tracking.Tools)
            if (!kind.HasValue || entry.Kind == kind.Value) tools.Add(entry.Data);
        foreach (var tool in tools)
        {
            Tracking.EndTool(tool.Id, out _);
            if (restoreNative) RestoreTool(tool);
        }
        var citizens = new List<Citizen>();
        foreach (var entry in Tracking.Citizens)
            if (!kind.HasValue || entry.Kind == kind.Value) citizens.Add(entry.Data);
        foreach (var citizen in citizens)
        {
            Tracking.ReleaseCitizen(citizen.Id, out _);
            RestoreCitizen(citizen, restoreNative, resumeBehaviour);
        }
        if (kind.HasValue) ToolSprites.Remove(kind.Value);
        else ToolSprites.Clear();
        if (clearPopSpawnXs || !kind.HasValue) PopSpawnXs.Clear();
    }
#endif
}
