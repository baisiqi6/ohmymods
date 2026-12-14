using System;
using UnityEngine;
#if IL2CPP || MONO
// Mono provides the same read API through MonoCompat/MonoFastRead.cs.
using HandoffRead = KingdomEnhancedMod.Il2CppFastRead;
#endif

namespace KingdomEnhancedMod;

// Display-only coins. The coordinator owns collection, credit and preemption.
internal static class BankAssistantHandoffVisuals
{
    private const float LaunchWindowSeconds = 0.44f;
    private const float CoinFlightSeconds = 0.36f;
    private const float ArcHeight = 0.42f;
    private const float OriginHeight = 0.42f;
    private const float MinSoundIntervalSeconds = 0.12f;

    private struct HandoffSlot
    {
        internal GameObject Actor;
        internal Transform Transform;
        internal int ActorId, Count, Launched;
        internal bool Started;
        internal float Elapsed;
        internal Vector3 Vault;
    }

    private struct CoinSlot
    {
        internal GameObject Root;
        internal Transform Transform;
        internal SpriteRenderer Renderer;
        internal Animator Animator;
        internal int Owner; // Assistant slot plus one. Zero is free.
        internal bool FollowsBanker;
        internal float LaunchAt;
        internal Vector3 From, To;
    }

    private static readonly HandoffSlot[] Handoffs = new HandoffSlot[9];
    private static readonly CoinSlot[] Coins = new CoinSlot[45];
    private static int _activeCount;
    private static float _nextSoundAt;

    internal static int MapHandoffCoinCount(int carriedCoins)
        => carriedCoins <= 0 ? 0 : carriedCoins <= 6 ? 3 : carriedCoins <= 13 ? 4 : 5;

    internal static float ComputeStandX(int slotIndex, float fromX, float targetX, float wallLeft, float wallRight)
    {
        if (!float.IsFinite(targetX)) return 0f;
        if (!float.IsFinite(fromX)) fromX = targetX;
        if (!float.IsFinite(wallLeft) || !float.IsFinite(wallRight)) return targetX;
        if (wallLeft > wallRight) (wallLeft, wallRight) = (wallRight, wallLeft);
        float offset = 1.22f + (slotIndex & 3) * 0.08f;
        if (fromX < targetX) offset = -offset;
        float stand = Math.Clamp(targetX + offset, wallLeft, wallRight);
        if (MathF.Abs(stand - targetX) >= 0.90f) return stand;
        float opposite = Math.Clamp(targetX - offset, wallLeft, wallRight);
        return MathF.Abs(opposite - targetX) > MathF.Abs(stand - targetX) ? opposite : stand;
    }

    internal static Vector3 VaultLanding(float campfireX, Vector3 stand)
        => new Vector3(campfireX + 0.30f, stand.y + 1.05f, stand.z);

    private static bool IsMainBankerVisibleOutdoors(Banker banker)
    {
#if IL2CPP || MONO
        if (!HandoffRead.IsLive(banker) || !HandoffRead.ComponentActiveInHierarchy(banker)
            || !HandoffRead.BehaviourEnabled(banker)) return false;
#else
        if (banker == null || !banker.gameObject.activeInHierarchy || !banker.enabled) return false;
#endif
        StateMachine fsm = banker._fsm;
        if (fsm != null && BankerState(fsm) == 2) return false; // Banker.State.Hide

#if IL2CPP || MONO
        SpriteRenderer renderer = HandoffRead.ComponentLookupOnRoot<SpriteRenderer>(banker);
        return HandoffRead.IsLive(renderer) && HandoffRead.RendererEnabled(renderer)
            && HandoffRead.SpriteColor(renderer).a >= 0.50f;
#else
        SpriteRenderer renderer = banker.GetComponent<SpriteRenderer>();
        return renderer != null && renderer.enabled && renderer.color.a >= 0.50f;
#endif
    }

    private static int BankerState(StateMachine fsm)
    {
#if IL2CPP || MONO
        return HandoffRead.KnightState(fsm); // Shared StateMachine.Current accessor.
#else
        return (int)fsm.Current;
#endif
    }

    internal static bool TryGetOutdoorLanding(Banker banker, Kingdom kingdom, out Vector3 landing)
    {
        landing = default;
        try
        {
#if IL2CPP || MONO
            if (!HandoffRead.KingdomIsDaytime(kingdom) || !IsMainBankerVisibleOutdoors(banker)) return false;
            landing = HandoffRead.ComponentPosition(banker);
#else
            if (!kingdom.isDaytime || !IsMainBankerVisibleOutdoors(banker)) return false;
            landing = banker.transform.position;
#endif
            landing.y += 0.45f;
            return float.IsFinite(landing.x) && float.IsFinite(landing.y) && float.IsFinite(landing.z);
        }
        catch { return false; } // An unreadable banker uses the vault presentation.
    }

    internal static bool HasActive => _activeCount > 0;
    internal static bool IsActive(int index) => (uint)index < (uint)Handoffs.Length && Handoffs[index].Count > 0;
    internal static bool IsOfflineSinglePlayer => !BankAssistantHotRead.IsOnline() && !Managers.COOP_ENABLED;

    internal static void Begin(int index, GameObject actor, Transform actorTransform, Vector3 vault, int carriedCoins)
    {
        CancelSlot(index);
        int count = MapHandoffCoinCount(carriedCoins);
        if (count == 0) return;
        Handoffs[index] = new HandoffSlot
        {
            Actor = actor, Transform = actorTransform, ActorId = BankAssistantHotRead.InstanceId(actor),
            Vault = vault, Count = count
        };
        _activeCount++;
    }

    internal static void Tick(Banker banker, Kingdom kingdom, Transform layer, float delta, float now)
    {
        if (_activeCount == 0) return;
        if (!IsOfflineSinglePlayer)
        {
            Clear();
            return;
        }
        if (!(delta > 0f) || !float.IsFinite(delta)) return;

        bool outdoors = TryGetOutdoorLanding(banker, kingdom, out Vector3 bankerLanding);
        for (int i = 0; i < Handoffs.Length; i++)
        {
            ref HandoffSlot slot = ref Handoffs[i];
            if (slot.Count == 0) continue;
            if (!BankAssistantHotRead.Live(slot.Actor) || !BankAssistantHotRead.Active(slot.Actor))
            {
                CancelSlot(i);
                continue;
            }
            if (BankAssistantTeleportVisuals.IsWaiting(i)) continue;
            if (slot.Started) slot.Elapsed += delta;
            slot.Started = true;
            BankAssistantCoordinator.FaceTowards(slot.Transform, outdoors ? bankerLanding.x : slot.Vault.x);
        }

        foreach (ref CoinSlot coin in Coins.AsSpan())
        {
            if (coin.Owner == 0) continue;
            float elapsed = Handoffs[coin.Owner - 1].Elapsed;
            if (coin.FollowsBanker && outdoors) coin.To = bankerLanding;
            else coin.FollowsBanker = false;
            if (!BankAssistantHotRead.Live(coin.Root)) Recycle(ref coin);
            else if (elapsed >= coin.LaunchAt + CoinFlightSeconds)
            {
                PlayLandingSound(banker, coin.To, now);
                Recycle(ref coin);
            }
            else if (NativeCoinFlightVisual.TrySampleArc(coin.From, coin.To,
                (elapsed - coin.LaunchAt) / CoinFlightSeconds, ArcHeight, out Vector3 position))
                NativeCoinFlightVisual.SetPosition(coin.Transform, position);
        }

        for (int i = 0; i < Handoffs.Length; i++)
        {
            ref HandoffSlot slot = ref Handoffs[i];
            if (!slot.Started) continue;
            if (slot.Elapsed >= LaunchWindowSeconds + CoinFlightSeconds)
            {
                CancelSlot(i);
                continue;
            }
            while (slot.Launched < slot.Count)
            {
                float launchAt = slot.Launched >= slot.Count - 1
                    ? LaunchWindowSeconds
                    : LaunchWindowSeconds * slot.Launched / (slot.Count - 1);
                if (slot.Elapsed < launchAt) break;
                slot.Launched++;
                if (slot.Elapsed < launchAt + CoinFlightSeconds)
                    Launch(i, slot, layer, outdoors ? bankerLanding : slot.Vault, outdoors, launchAt);
            }
        }
    }

    private static void Launch(int index, in HandoffSlot slot, Transform layer, Vector3 target, bool outdoors, float launchAt)
    {
        foreach (ref CoinSlot coin in Coins.AsSpan())
        {
            if (coin.Owner != 0) continue;
            try
            {
                SpriteRenderer source = slot.Actor.GetComponent<SpriteRenderer>();
                if (!BankAssistantHotRead.Live(source)) return;
                Vector3 from = BankAssistantHotRead.Position(slot.Transform) + new Vector3(0f, OriginHeight, 0f);
                float progress = (slot.Elapsed - launchAt) / CoinFlightSeconds;
                if (!NativeCoinFlightVisual.TrySampleArc(from, target, progress, ArcHeight, out Vector3 position)) return;

                if (!BankAssistantHotRead.Live(coin.Root))
                {
                    coin.Root = new GameObject("KEM_BankAssistantHandoffCoin");
                    coin.Root.SetActive(false);
                    coin.Transform = coin.Root.transform;
                    coin.Renderer = coin.Root.AddComponent<SpriteRenderer>();
                    coin.Animator = coin.Root.AddComponent<Animator>();
                }
                if (coin.Transform.parent != layer) coin.Transform.SetParent(layer, false);
#if IL2CPP || MONO
                HandoffRead.GameObjectSetLayer(coin.Root, HandoffRead.GameObjectLayer(slot.Actor));
                int sortingLayer = HandoffRead.RendererSortingLayerID(source);
                int sortingOrder = HandoffRead.RendererSortingOrder(source);
#else
                coin.Root.layer = slot.Actor.layer;
                int sortingLayer = source.sortingLayerID, sortingOrder = source.sortingOrder;
#endif
                if (!NativeCoinFlightVisual.BeginNode(coin.Root, coin.Renderer, coin.Animator, position,
                    sortingLayer, sortingOrder + 2, source.sharedMaterial)) return;
                coin.Owner = index + 1;
                coin.FollowsBanker = outdoors;
                coin.LaunchAt = launchAt;
                coin.From = from;
                coin.To = target;
            }
            catch
            {
                Discard(ref coin);
            }
            return;
        }
    }

    private static void PlayLandingSound(Banker banker, Vector3 target, float now)
    {
        if (now < _nextSoundAt || !BankAssistantHotRead.Live(banker)) return;
        _nextSoundAt = now + MinSoundIntervalSeconds;
        try
        {
            var sound = banker._wallet?.currencyPickupSound?[CurrencyType.Coins];
            if (sound == null) sound = banker.dropoffSound;
            if (sound != null) sound.Play(target, false, false, false);
        }
        catch { } // Sound cannot hold a slot or change bank state.
    }

    private static void Recycle(ref CoinSlot coin)
    {
        coin.Owner = 0;
        try { NativeCoinFlightVisual.DeactivateNode(coin.Root, coin.Renderer); }
        catch { Discard(ref coin); }
    }

    private static void Discard(ref CoinSlot coin)
    {
        try { if (BankAssistantHotRead.Live(coin.Root)) UnityEngine.Object.Destroy(coin.Root); }
        catch { } // A lost view must release the slot even during world teardown.
        finally { coin = default; }
    }

    internal static void CancelSlot(int index)
    {
        if (!IsActive(index)) return;
        Handoffs[index] = default;
        _activeCount--;
        foreach (ref CoinSlot coin in Coins.AsSpan())
            if (coin.Owner == index + 1) Recycle(ref coin);
    }

    internal static void Forget(int instanceId)
    {
        for (int i = 0; i < Handoffs.Length; i++)
            if (IsActive(i) && Handoffs[i].ActorId == instanceId) CancelSlot(i);
    }

    internal static void Clear()
    {
        Array.Clear(Handoffs, 0, Handoffs.Length);
        _activeCount = 0;
        foreach (ref CoinSlot coin in Coins.AsSpan())
            if (coin.Owner != 0) Recycle(ref coin);
        _nextSoundAt = 0f;
        NativeCoinFlightVisual.ClearTemplateCache();
    }
}
