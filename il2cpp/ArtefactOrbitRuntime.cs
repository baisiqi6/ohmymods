using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
#if ANDROID
using ItemBasedRulerAbility = Il2CppRulers.ItemBasedRulerAbility;
#else
using Rulers;
#endif
using UnityEngine;
using Policy = KingdomEnhancedMod.ArtefactOrbitPolicy;
using Sync = KingdomEnhancedMod.ArtefactOrbitSync;

namespace KingdomEnhancedMod;

internal static class ArtefactOrbitRuntime
{
    private sealed class Session
    {
        internal Player Player;
        internal ItemBasedRulerAbility Ability;
        internal bool HandRestored;
        internal bool HandDeduped;
        internal int RideDepth;
        internal int PendingItem;
        internal float PendingCooldown;
        internal float LastHandExpiry;
        internal uint PendingRotateReqId;
        internal bool ClientEquipped;
        internal float? ClientRideCooldown;
        internal readonly ArtefactOrbitVisuals Visuals = new();
        internal readonly HashSet<object> Casts = new();

        internal void Clear()
        {
            Player = null;
            Ability = null;
            HandRestored = false;
            HandDeduped = false;
            RideDepth = 0;
            PendingItem = 0;
            PendingCooldown = LastHandExpiry = 0f;
            PendingRotateReqId = 0;
            ClientEquipped = false;
            ClientRideCooldown = null;
            Casts.Clear();
            Visuals.Clear();
        }
    }

    private sealed class ShrineReceipt
    {
        internal Session Session;
        internal ArtefactOrbitPlayerState State;
        internal Player Player;
        internal int OldItem, Bought, PreviousPending;
        internal float OldCooldown, PreviousCooldown;
        internal Vector3 Hand, Incoming;
    }

    private static readonly Session[] Sessions = { new(), new() };
    private static readonly bool[] SceneHandRestored = new bool[2];
    private static ArtefactOrbitCampaign _campaign, _clientCampaign;
    private static readonly Sync.Engine SyncEngine = CreateSyncEngine();
    private static OrbitSyncState _clientSnapshot;
    private static bool _onlineClient, _hostSceneReady;
    private static int _biome = -1;
    private static Transform _layer;
    private static IntPtr _restoredLayerPtr;
    private static int _land = -1, _restoredLand = -1;

    internal static bool IsPlaying(Game.State state) => state is Game.State.Playing or Game.State.NetworkClientPlaying;

    internal static bool IsPlayable(Game game)
        => game != null && game.InPlayableState && Time.timeScale > 0f && Time.deltaTime > 0f
            && ArtefactOrbitPersistence.CanRunOrbit(GlobalSaveData.loaded);

    internal static ArtefactOrbitPlayerState GetState(Player player)
        => ForPlayer(player) != null ? _campaign?.Players[player.playerId] : null;

    private static Session ForPlayer(Player player)
        => player != null && player.playerId is 0 or 1
            && Sessions[player.playerId].Player == player ? Sessions[player.playerId] : null;

    internal static Player LocalPlayer(Kingdom kingdom, int id)
        => kingdom == null ? null : id == 0 ? kingdom.playerOne : Managers.IsP2Active ? kingdom.playerTwo : null;

    private static bool IsOnlineClient => NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth;

    private static Sync.Engine CreateSyncEngine()
    {
        var engine = new Sync.Engine(CaptureHostState, ExecuteHostAction, QueuePacket, ClearClientState);
        CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelArtefactOrbit, engine.Receive,
            engine.OnBindingInvalidated, engine.OnSessionReset);
        return engine;
    }

    private static void QueuePacket(byte kind, ReadOnlySpan<byte> bytes)
        => CoopRpcTransport.Enqueue(Sync.PlayerOne, CoopRpcTransport.ChannelArtefactOrbit, kind, bytes);

    internal static void NotifyHostDirty() => SyncEngine.NotifyHostDirty();

    private static bool HostSceneReady(Game game, Transform layer)
        => _campaign != null && _layer != null && _layer == layer && _land == game?.currentLand
            && _biome == CampaignSaveData.current?.BiomeIndex && layer.gameObject.activeInHierarchy
            && game.state is Game.State.Playing or Game.State.Menu or Game.State.SailingAway
            && ArtefactOrbitPersistence.IsLocalCampaign(GlobalSaveData.loaded);

    private static void SyncTick()
    {
        var managers = Managers.Inst;
        var game = managers?.game;
        var layer = managers?.world?.gameLayer;
        int land = game?.currentLand ?? -1;
        bool online = NetworkBigBoss.IsOnline;
        bool host = NetworkBigBoss.HasWorldAuth;
        bool client = online && !host;
        if (client != _onlineClient)
        {
            ClearClientState();
            ClearScene();
            ResetSceneRestore();
            _onlineClient = client;
        }

        bool ready = online && host && HostSceneReady(game, layer);
        if (ready != _hostSceneReady)
        {
            _hostSceneReady = ready;
            NotifyHostDirty();
        }

        int generation = 0;
        if (online) CoopRpcTransport.TryGetBindingGeneration(Sync.PlayerOne, out generation);
        SyncEngine.Tick(online, host, generation, Time.unscaledTime, land);
        if (!client) return;

        int biome = game != null && layer != null ? CampaignSaveData.current?.BiomeIndex ?? -1 : -1;
        if (SyncEngine.DequeueClientState(out var snapshot))
        {
            _clientSnapshot = snapshot;
            ArtefactOrbitMonument.ObserveClientPurchase(snapshot);
        }
        bool valid = _clientSnapshot is { Enabled: true } && _clientSnapshot.Land == land
            && _clientSnapshot.Biome == biome && layer != null && layer.gameObject.activeInHierarchy
            && (IsPlaying(game.state) || game.state == Game.State.Menu)
            && ArtefactOrbitPersistence.CanRunOrbit(GlobalSaveData.loaded);
        if (_clientCampaign != null && (!valid || _layer != layer || _land != land || _biome != biome))
        {
            // Preserve a reply already received on the outgoing scene long enough to settle its coins.
            if (SyncEngine.DequeueActionOutcome(out var retiringStatus, out var retiringResult))
                ArtefactOrbitMonument.ApplyClientActionOutcome(retiringStatus, retiringResult);
            ArtefactOrbitMonument.CancelClientPurchase();
            SyncEngine.CancelPendingAction();
            ClearScene();
            _clientCampaign = null;
        }
        if (!valid) ArtefactOrbitMonument.ApplyClientSnapshot(null);
        else if (_clientCampaign == null || snapshot != null)
        {
            if (_clientCampaign == null)
            {
                _campaign = _clientCampaign = new ArtefactOrbitCampaign(biome);
                _layer = layer;
                _land = land;
                _biome = biome;
                BindPlayers(managers.kingdom);
            }
            ApplyClientSnapshot(_clientSnapshot);
        }

        if (SyncEngine.DequeueActionOutcome(out var status, out var result))
        {
            if (result.Request.Action != Sync.ActionKind.Rotate)
                ArtefactOrbitMonument.ApplyClientActionOutcome(status, result);
            else
            {
                var slot = Sessions[result.Request.PlayerId];
                bool matches = slot.PendingRotateReqId == result.Request.ReqId;
                if (matches) slot.PendingRotateReqId = 0;
                if (matches && valid && result.Request.Land == _land && status == Sync.ActionStatus.Approved)
                {
                    slot.PendingItem = result.NewHandItem;
                    slot.PendingCooldown = result.NewHandCd;
                    ApplyPendingClientCooldown(slot);
                }
            }
        }
    }

    private static void ClearClientState()
    {
        if (_clientCampaign != null) ClearScene();
        _clientCampaign = null;
        _clientSnapshot = null;
        ArtefactOrbitMonument.ApplyClientSnapshot(null);
        ArtefactOrbitMonument.CancelClientPurchase();
    }

    private static OrbitSyncState CaptureHostState()
    {
        var players = new[] { OrbitPlayerSyncSnapshot.Empty, OrbitPlayerSyncSnapshot.Empty };
        bool monument = false;
        int monumentBiome = 0;
        float x = 0f, y = 0f, z = 0f;
        if (_hostSceneReady)
        {
            for (int i = 0; i < players.Length; i++)
            {
                var state = _campaign.Players[i];
                var ability = Sessions[i].Ability;
                int hand = ability != null ? (int)ability.CurrentItemType : state.HandItem;
                if (!Policy.IsItem(hand)) hand = 0;
                var orbit = new List<(int, float)>(state.Orbit.Count);
                foreach (var entry in state.Orbit)
                    if (entry.ItemType != hand) orbit.Add((entry.ItemType, entry.RemainingCooldown));
                players[i] = new OrbitPlayerSyncSnapshot(state.UnlockedSlots, state.EnabledSlots, hand,
                    ability != null ? Remaining(ability) : state.HandRemainingCd, orbit.ToArray());
            }
            ArtefactOrbitMonument.TryGetHostMonumentSnapshot(out monument, out monumentBiome, out x, out y, out z);
        }
        return new OrbitSyncState(0, _land, _biome, _hostSceneReady, monument, monumentBiome, x, y, z, players);
    }

    private static void ApplyClientSnapshot(OrbitSyncState snapshot)
    {
        for (int i = 0; i < Sessions.Length; i++)
        {
            var incoming = snapshot.Players[i];
            var current = _clientCampaign.Players[i];
            bool sameOrbit = current.Orbit.Count == incoming.Orbit.Length;
            for (int j = 0; sameOrbit && j < current.Orbit.Count; j++)
                sameOrbit = current.Orbit[j].ItemType == incoming.Orbit[j].ItemType;

            var next = current;
            if (current.UnlockedSlots != incoming.UnlockedSlots || current.EnabledSlots != incoming.EnabledSlots)
            {
                next = new ArtefactOrbitPlayerState(incoming.UnlockedSlots, incoming.EnabledSlots);
                if (sameOrbit) next.Orbit.AddRange(current.Orbit);
                _clientCampaign.Players[i] = next;
            }
            var slot = Sessions[i];
            if (!sameOrbit)
            {
                foreach (var entry in current.Orbit)
                    if (!ContainsOrbitItem(incoming.Orbit, entry.ItemType))
                        slot.Visuals.Dissipate(entry.ItemType);
                next.Orbit.Clear();
                foreach (var (item, cd) in incoming.Orbit) next.Orbit.Add(new ArtefactOrbitEntry(item, cd));
            }
            else
            {
                for (int j = 0; j < next.Orbit.Count; j++)
                    if (Math.Abs(next.Orbit[j].RemainingCooldown - incoming.Orbit[j].RemainingCd) > 0.75f)
                        next.Orbit[j].RemainingCooldown = incoming.Orbit[j].RemainingCd;
            }

            bool handChanged = current.HandItem != incoming.HandItem;
            if (handChanged)
            {
                slot.PendingRotateReqId = 0;
                if (slot.PendingItem != incoming.HandItem) slot.PendingItem = 0;
            }
            next.HandItem = incoming.HandItem;
            float liveCd = slot.Ability != null ? Remaining(slot.Ability) : 0f;
            bool sameLiveHand = slot.Ability != null && incoming.HandItem != 0
                && (int)slot.Ability.CurrentItemType == incoming.HandItem;
            // Do not let a snapshot captured before host sees P2's cast wipe P2's fresh local cooldown to zero.
            bool staleLocalZeroCd = i == 1 && !handChanged && !slot.ClientEquipped && sameLiveHand
                && incoming.HandCd <= 0.01f && liveCd > 0.01f;
            next.HandRemainingCd = staleLocalZeroCd ? liveCd : incoming.HandCd;
            if (sameLiveHand && !staleLocalZeroCd
                && (handChanged || slot.ClientEquipped || Math.Abs(liveCd - incoming.HandCd) > 0.75f))
            {
                ApplyCooldown(slot.Ability, incoming.HandCd);
                slot.ClientEquipped = false;
                slot.ClientRideCooldown = null;
                if (slot.PendingItem == incoming.HandItem) slot.PendingItem = 0;
            }
        }
        ArtefactOrbitMonument.ApplyClientSnapshot(snapshot);
    }

    internal static bool TryBeginClientAction(Sync.ActionKind action, byte expectedPrice, out uint requestId)
        => SyncEngine.TryBeginAction(_land, action, 1, expectedPrice, Time.unscaledTime, out requestId);

    internal static void CancelPendingClientAction() => SyncEngine.CancelPendingAction();

    private static bool ContainsOrbitItem((int ItemType, float RemainingCd)[] orbit, int item)
    {
        for (int i = 0; i < orbit.Length; i++)
            if (orbit[i].ItemType == item) return true;
        return false;
    }

    private static bool IsOnlineHostMenu(Game game)
        => NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth && NetworkBigBoss.IsClientPresent
            && game != null && game.state == Game.State.Menu && Time.timeScale > 0f && Time.deltaTime > 0f;

    private static bool CanProcessHostRemote(Game game)
        => game != null && Time.timeScale > 0f && Time.deltaTime > 0f
            && ArtefactOrbitPersistence.CanRunOrbit(GlobalSaveData.loaded)
            && (game.InPlayableState || IsOnlineHostMenu(game));

    private static OrbitActionResult ExecuteHostAction(OrbitActionRequest request)
    {
        var managers = Managers.Inst;
        var game = managers?.game;
        var player = managers?.kingdom?.playerTwo;
        if (!NetworkBigBoss.IsOnline || !NetworkBigBoss.HasWorldAuth || !_hostSceneReady
            || !CanProcessHostRemote(game)
            || request.Land != _land || request.PlayerId != 1
            || player == null || !player.gameObject.activeInHierarchy || player.damageable?.isDead == true)
            return new OrbitActionResult(request, false);

        if (request.Action != Sync.ActionKind.Rotate)
            return new OrbitActionResult(request, ArtefactOrbitMonument.TryExecuteHostAction(request, player));

        var slot = ForPlayer(player);
        var state = GetState(player);
        if (request.ExpectedPrice != 0 || !CanRotate(slot, state, managers.kingdom))
            return new OrbitActionResult(request, false);
        try
        {
            bool approved = Rotate(slot, state, out int item, out float cd);
            return new OrbitActionResult(request, approved, approved ? item : 0, approved ? cd : 0f);
        }
        catch (Exception error)
        {
            ArtefactOrbitPersistence.Warn(error);
            return new OrbitActionResult(request, false);
        }
    }

    internal static void Tick()
    {
        SyncTick();
        var managers = Managers.Inst;
        var game = managers?.game;
        var layer = managers?.world?.gameLayer;
        if (game == null || (!IsPlaying(game.state) && game.state is not (Game.State.Menu or Game.State.SailingAway))
            || layer == null || !layer.gameObject.activeInHierarchy)
        {
            if (_layer != null || _campaign != null) ClearScene();
            ResetSceneRestore();
            return;
        }
        if (layer.Pointer != _restoredLayerPtr || game.currentLand != _restoredLand)
        {
            _restoredLayerPtr = layer.Pointer;
            _restoredLand = game.currentLand;
            Array.Clear(SceneHandRestored, 0, SceneHandRestored.Length);
        }
        if (!ArtefactOrbitPersistence.CanRunOrbit(GlobalSaveData.loaded))
        {
            if (_layer != null || _campaign != null) ClearScene();
            return;
        }
        // SailingAway captures the outgoing island while its scene is still live.
        // Keep the equipped item binding until that scene is actually replaced.
        if (_campaign != null && (_layer != layer || _land != game.currentLand)) ClearScene();
        bool hostMenu = IsOnlineHostMenu(game);
        if ((!IsPlaying(game.state) || !IsPlayable(game)) && !hostMenu) return;
        var campaign = _clientCampaign;
        if (!_onlineClient)
        {
            if (!ArtefactOrbitPersistence.TryGetCurrent(out campaign))
            {
                if (_campaign != null) ClearScene();
                return;
            }
            if (_layer != layer || _land != game.currentLand || !ReferenceEquals(_campaign, campaign))
            {
                ClearScene();
                _layer = layer;
                _land = game.currentLand;
                _biome = CampaignSaveData.current?.BiomeIndex ?? -1;
                _campaign = campaign;
                NotifyHostDirty();
            }
        }
        if (campaign == null) return;

        BindPlayers(managers.kingdom);
        for (int i = 0; i < Sessions.Length; i++)
        {
            var slot = Sessions[i];
            var player = slot.Player;
            var state = campaign.Players[i];
            int ready = state.TickCooldowns(Time.deltaTime);
            if (_onlineClient)
            {
                TickClientCooldown(slot, state);
                if (slot.Ability == null) continue;
                slot.Visuals.Update(layer, player, slot.Ability.CurrentItem, state, Time.deltaTime, ready != 0);
                continue;
            }
            if (slot.Ability == null) continue;
            if (!slot.HandRestored)
            {
                slot.HandRestored = true;
                SceneHandRestored[i] = true;
                if (state.HandItem != 0 && (int)slot.Ability.CurrentItemType == state.HandItem)
                    ApplyCooldown(slot.Ability, state.HandRemainingCd);
            }
            if (!slot.HandDeduped)
            {
                slot.HandDeduped = true;
                // A saved orbit entry must never coexist with the current live hand (including post-online edits).
                int duplicate = state.IndexOf((int)slot.Ability.CurrentItemType);
                if (duplicate >= 0)
                {
                    state.Orbit.RemoveAt(duplicate);
                    NotifyHostDirty();
                }
            }
            if (NetworkBigBoss.IsOnline)
            {
                float expiry = slot.Ability.CurrentItem?._nextActivationTime ?? 0f;
                if (expiry != slot.LastHandExpiry)
                {
                    slot.LastHandExpiry = expiry;
                    NotifyHostDirty();
                }
            }
            slot.Visuals.Update(layer, player, slot.Ability.CurrentItem, state, Time.deltaTime, ready != 0);
        }
#if !ANDROID
        if (_onlineClient)
        {
            if (Il2CppFastRead.GetKeyDown(KeyCode.Q) || Il2CppFastRead.GetKeyDown(KeyCode.P)) TryRotate(1);
        }
        else if (!hostMenu)
        {
            if (Il2CppFastRead.GetKeyDown(KeyCode.Q)) TryRotate(0);
            if (!NetworkBigBoss.IsOnline && Managers.IsP2Active && Il2CppFastRead.GetKeyDown(KeyCode.P)) TryRotate(1);
        }
#endif
    }

    private static void BindPlayers(Kingdom kingdom)
    {
        for (int i = 0; i < Sessions.Length; i++)
        {
            var slot = Sessions[i];
            var player = LocalPlayer(kingdom, i);
            if (slot.Player != player)
            {
                slot.Clear();
                slot.Player = player;
                slot.HandRestored = SceneHandRestored[i];
                NotifyHostDirty();
            }
            if (player != null && slot.Ability == null)
            {
                slot.Ability = player.GetComponentInChildren<ItemBasedRulerAbility>();
                slot.ClientEquipped = slot.Ability != null;
                if (slot.Ability != null) NotifyHostDirty();
            }
        }
    }

    private static void TickClientCooldown(Session slot, ArtefactOrbitPlayerState state)
    {
        state.HandRemainingCd = Math.Max(0f, state.HandRemainingCd - Time.deltaTime);
        if (slot.Ability == null) return;
        if (ApplyPendingClientCooldown(slot)) return;
        if (!slot.ClientEquipped) return;

        slot.ClientEquipped = false;
        int item = (int)slot.Ability.CurrentItemType;
        if (slot.ClientRideCooldown is { } rideCd)
            ApplyCooldown(slot.Ability, rideCd);
        else if (item != 0 && item == state.HandItem)
            ApplyCooldown(slot.Ability, state.HandRemainingCd);
        else
        {
            // The native equip can arrive before the orbit snapshot and action result.
            int index = state.IndexOf(item);
            if (index >= 0) ApplyCooldown(slot.Ability, state.Orbit[index].RemainingCooldown);
        }
        slot.ClientRideCooldown = null;
    }

    private static bool ApplyPendingClientCooldown(Session slot)
    {
        if (slot.PendingItem == 0 || slot.Ability == null || (int)slot.Ability.CurrentItemType != slot.PendingItem)
            return false;
        // Never let a delayed/retransmitted ready-item rotation result wipe a fresh local cast cooldown.
        if (slot.PendingCooldown > 0.01f || Remaining(slot.Ability) <= 0.01f)
            ApplyCooldown(slot.Ability, slot.PendingCooldown);
        slot.PendingItem = 0;
        slot.ClientEquipped = false;
        slot.ClientRideCooldown = null;
        return true;
    }

    private static float Remaining(ItemBasedRulerAbility ability)
    {
        var item = ability?.CurrentItem;
        // CooldownRemaining feeds the vanilla indicator and caps at the base duration.
        // CanActivate checks the timestamp, including extensions from the actual cast.
        return item != null ? Policy.ClampNonNeg(item._nextActivationTime - Time.time) : 0f;
    }

    private static Vector3 HandPosition(Player player, ItemBasedRulerAbility ability)
        => ability?.CurrentItem != null ? ability.CurrentItem.transform.position : player.transform.position + Vector3.up;

    private static bool IsBusyCasting(Session slot)
    {
        var player = slot?.Player;
        var ability = slot?.Ability;
        if (player == null || ability == null || !ability.isActiveAndEnabled || slot.RideDepth != 0
            || slot.Visuals.RotationRemaining > 0f || slot.Casts.Count > 0
            || player.actionState is Player.ActionState.Transformed or Player.ActionState.Immobile or Player.ActionState.ManualAttack
            || ability._isAbilityAnimationRunning || ability._channelingStarted) return true;
#if MONO
        return ability.CurrentItem is LokiStaff loki && (int)loki._currentForm != 0;
#else
        var loki = ability.CurrentItem?.TryCast<LokiStaff>();
        return loki != null && (int)loki._currentForm != 0;
#endif
    }

    private static bool CanRotate(Session slot, ArtefactOrbitPlayerState state, Kingdom kingdom)
    {
        if (IsBusyCasting(slot) || state == null || state.EnabledSlots == 0 || state.Orbit.Count == 0) return false;
        int next = state.Orbit[0].ItemType;
        var partner = LocalPlayer(kingdom, 1 - slot.Player.playerId);
        // Match native shrine eligibility. Some artefacts share a fixed native RPC ID across players.
        return (partner == null || (int)partner.equippedItemOfPower != next)
            && BiomeHolder.Inst?.curBiomeAssets?.GetItemOfPowerByType((ItemOfPower.ItemType)next) != null;
    }

    private static bool CanControlPlayer(int playerIndex, Player player)
        => player != null && player.hasLocalAuthority
            && (!NetworkBigBoss.IsOnline || playerIndex == (NetworkBigBoss.HasWorldAuth ? 0 : 1));

    private static bool TryRotate(int playerIndex)
    {
        if (playerIndex is not (0 or 1)) return false;
        var slot = Sessions[playerIndex];
        if (!CanControlPlayer(playerIndex, slot.Player)) return false;
        var managers = Managers.Inst;
        var state = _campaign?.Players[playerIndex];
        if (!IsPlayable(managers?.game) || _layer != managers?.world?.gameLayer || _land != managers.game.currentLand
            || slot.Player != LocalPlayer(managers.kingdom, playerIndex) || !CanRotate(slot, state, managers.kingdom)) return false;
        if (IsOnlineClient)
        {
            if (!TryBeginClientAction(Sync.ActionKind.Rotate, 0, out uint reqId)) return false;
            slot.PendingRotateReqId = reqId;
            return true;
        }

        return Rotate(slot, state, out _, out _);
    }

    private static bool Rotate(Session slot, ArtefactOrbitPlayerState state, out int next, out float nextCd)
    {
        var ability = slot.Ability;
        int oldItem = (int)ability.CurrentItemType;
        float oldCd = Remaining(ability);
        next = state.Orbit[0].ItemType;
        nextCd = state.Orbit[0].RemainingCooldown;
        Vector3 incoming = slot.Visuals.OrbitPosition(slot.Player, 0, state);
        Vector3 handBefore = HandPosition(slot.Player, ability);
        slot.PendingItem = next;
        slot.PendingCooldown = nextCd;
        try
        {
            slot.Player.equippedItemOfPower = (ItemOfPower.ItemType)next;
        }
        finally { slot.PendingItem = 0; }
        if ((int)ability.CurrentItemType != next) return false;
        state.TryRotate(oldItem, oldCd, out _, out _, out int tail);
        NotifyHostDirty();
        try { slot.Visuals.Swap(slot.Player, state, next, oldItem, tail, handBefore, incoming, ability.CurrentItem); }
        catch (Exception error) { ArtefactOrbitPersistence.Warn(error); }
        return true;
    }

#if ANDROID
    internal static bool HasOrbitItemsForTouchButton(int playerIndex)
        => playerIndex is 0 or 1 && IsPlayable(Managers.Inst?.game) && _layer != null
            && Sessions[playerIndex].Player == LocalPlayer(Managers.Inst?.kingdom, playerIndex)
            && CanControlPlayer(playerIndex, Sessions[playerIndex].Player)
            && _campaign?.Players[playerIndex] is { EnabledSlots: > 0, Orbit.Count: > 0 };

    internal static bool TryTriggerTouchRotate(int playerIndex) => TryRotate(playerIndex);
#endif

    internal static void OnBeforeIslandSave(ArtefactOrbitCampaign campaign)
    {
        var kingdom = Managers.Inst?.kingdom;
        for (int i = 0; i < Sessions.Length; i++)
        {
            var player = LocalPlayer(kingdom, i);
            if (player == null || !player.gameObject.activeInHierarchy) continue;
            var slot = ForPlayer(player);
            var ability = slot?.Ability;
            if (ability == null) ability = player.GetComponentInChildren<ItemBasedRulerAbility>();
            if (ability == null) continue;
            var state = campaign.Players[i];
            int item = (int)ability.CurrentItemType;
            if (slot?.HandRestored != true && item == state.HandItem) continue;
            state.HandItem = item;
            state.HandRemainingCd = Remaining(ability);
        }
    }

    internal static void SetSlotCount(Player player, bool unlock)
    {
        var slot = ForPlayer(player);
        var state = GetState(player);
        if (!NetworkBigBoss.HasWorldAuth || slot == null || state == null) return;
        if (unlock) state.UnlockNextSlot();
        else
        {
            if (state.UnlockedSlots > 0)
            {
                int nextEnabled = (state.EnabledSlots + 1) % (state.UnlockedSlots + 1);
                for (int i = nextEnabled; i < state.Orbit.Count; i++)
                    slot.Visuals.Dissipate(state.Orbit[i].ItemType);
            }
            state.CycleEnabledSlots(out _);
        }
        NotifyHostDirty();
    }

    internal static void PrepareHostForeignShrineEquip(Player player, int boughtItem, out int oldItem, out float oldCd)
    {
        var slot = ForPlayer(player);
        var state = GetState(player);
        oldItem = slot?.Ability != null ? (int)slot.Ability.CurrentItemType : (int)player.equippedItemOfPower;
        oldCd = Remaining(slot?.Ability);
        if (!NetworkBigBoss.HasWorldAuth || slot?.Ability == null || state == null) return;
        int index = state.IndexOf(boughtItem);
        slot.PendingItem = boughtItem;
        slot.PendingCooldown = index >= 0 ? state.Orbit[index].RemainingCooldown : 0f;
    }

    internal static void CompleteHostForeignShrineEquip(Player player, int oldItem, float oldCd, int boughtItem)
    {
        CancelHostForeignShrineEquip(player);
        if (!NetworkBigBoss.HasWorldAuth || oldItem == boughtItem) return;
        var slot = ForPlayer(player);
        var state = GetState(player);
        if (state == null) return;
        state.ApplyShrinePurchase(oldItem, oldCd, boughtItem, out var result);
        if (slot != null && result.FromOrbit) slot.Visuals.Dissipate(boughtItem);
        NotifyHostDirty();
    }

    internal static void CancelHostForeignShrineEquip(Player player)
    {
        var slot = ForPlayer(player);
        if (slot != null) slot.PendingItem = 0;
    }

    private static void ResetSceneRestore()
    {
        _restoredLayerPtr = IntPtr.Zero;
        _restoredLand = -1;
        Array.Clear(SceneHandRestored, 0, SceneHandRestored.Length);
    }

    private static void ClearScene()
    {
        foreach (var session in Sessions) session.Clear();
        _campaign = null;
        _layer = null;
        _land = _biome = -1;
        NotifyHostDirty();
    }

    internal static void Clear()
    {
        SyncEngine.OnSessionReset();
        ClearClientState();
        ClearScene();
        ResetSceneRestore();
        ArtefactOrbitVisuals.Release();
    }

    private static void ApplyCooldown(ItemBasedRulerAbility ability, float remaining)
    {
        StopCooldownRoutine(ability, ability.abilityCooldownRoutine);
        StopCooldownRoutine(ability, ability._emissiveLerpRoutine);
        StopCooldownRoutine(ability, ability._spriteSaturationLerpRoutine);
        StopCooldownRoutine(ability, ability._ambientLerpRoutine);
        ability.abilityCooldownRoutine = null;
        ability._emissiveLerpRoutine = null;
        ability._spriteSaturationLerpRoutine = null;
        ability._ambientLerpRoutine = null;

        var item = ability.CurrentItem;
        float until = remaining > 0.001f && item != null ? Time.time + remaining : 0f;
        ability.nextActivationTime = until;
        ability.isCooldownAnimationOver = until == 0f;
        if (item == null) return;
        item._nextActivationTime = until;
        if (until > 0f)
        {
            ability.OnItemCooldownStarted();
            // Some items cap CooldownRemaining at their base duration, even when the
            // native activation timestamp includes extra cast time.
            if (Mathf.Abs(ability.nextActivationTime - until) > 0.001f)
            {
                StopCooldownRoutine(ability, ability.abilityCooldownRoutine);
                ability.abilityCooldownRoutine = ability.StartCoroutine(ability.SignalCooldownOver(remaining));
                ability.nextActivationTime = until;
            }
            ability.StartAbilityOnCooldownIndicator();
        }
        else ability.StopAbilityOnCooldownIndicator();
    }

    private static void StopCooldownRoutine(ItemBasedRulerAbility ability, Coroutine routine)
    {
        if (routine != null) ability.StopCoroutine(routine);
    }

    [HarmonyPatch(typeof(ItemBasedRulerAbility), "SetRulerItemLocal", new[] { typeof(ItemOfPower.ItemType) })]
    internal static class EquipPatch
    {
        private struct SavedCooldown
        {
            internal int Item;
            internal float Remaining;
        }

        private static void Prefix(ItemBasedRulerAbility __instance, ItemOfPower.ItemType __0, out SavedCooldown __state)
        {
            CrossWorldArtefactsRuntime.EnsureForeignReadyForItem((int)__0);
            __state = default;
            if (_campaign == null || !ArtefactOrbitPersistence.CanRunOrbit(GlobalSaveData.loaded)) return;
            if (__instance == null || ForPlayer(__instance.player) == null) return;
            __state = new SavedCooldown { Item = (int)__instance.CurrentItemType, Remaining = Remaining(__instance) };
        }

        private static void Postfix(ItemBasedRulerAbility __instance, ItemOfPower.ItemType __0, SavedCooldown __state)
        {
            if (_campaign == null || !ArtefactOrbitPersistence.CanRunOrbit(GlobalSaveData.loaded)) return;
            var slot = ForPlayer(__instance.player);
            if (slot == null) return;
            slot.Ability = __instance;
            slot.Casts.Clear();
            int item = (int)__0;
            if (IsOnlineClient)
            {
                slot.ClientEquipped = true;
                if (slot.RideDepth == 0) slot.ClientRideCooldown = null;
                return;
            }
            // Preserve live cooldown on same-item rebuilds such as native OnP2JoinLeave.
            float cooldown = item > 0 && item == slot.PendingItem ? slot.PendingCooldown
                : item > 0 && item == __state.Item && __state.Remaining > 0f ? __state.Remaining : 0f;
            ApplyCooldown(__instance, cooldown);
            NotifyHostDirty();
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.Ride), new[] { typeof(Steed), typeof(bool), typeof(bool) })]
    internal static class RidePatch
    {
        private static void Prefix(Player __instance, out Session __state)
        {
            __state = ForPlayer(__instance);
            if (__state == null || __state.RideDepth++ != 0) return;
            if (IsOnlineClient)
            {
                __state.ClientRideCooldown = Remaining(__state.Ability);
                return;
            }
            __state.PendingItem = (int)__instance.equippedItemOfPower;
            __state.PendingCooldown = Remaining(__state.Ability);
        }

        private static Exception Finalizer(Exception __exception, Session __state)
        {
            if (__state != null && --__state.RideDepth == 0)
            {
                if (!IsOnlineClient) __state.PendingItem = 0;
                else if (!__state.ClientEquipped) __state.ClientRideCooldown = null;
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(ChangeItemOfPowerShop), nameof(ChangeItemOfPowerShop.CanPay), new[] { typeof(Player) })]
    internal static class ShrineCanPayPatch
    {
        private static void Postfix(Player __0, ref bool __result)
        {
            if (!__result || !ArtefactOrbitPersistence.CanRunOrbit(GlobalSaveData.loaded)) return;
            var slot = ForPlayer(__0);
            if (slot != null && IsBusyCasting(slot)) __result = false;
        }
    }

    [HarmonyPatch(typeof(ChangeItemOfPowerShop), nameof(ChangeItemOfPowerShop.Pay))]
    internal static class ShrinePayPatch
    {
        private static void Prefix(ChangeItemOfPowerShop __instance, out ShrineReceipt __state)
        {
            __state = null;
            if (IsOnlineClient || !ArtefactOrbitPersistence.CanRunOrbit(GlobalSaveData.loaded)) return;
            var player = __instance.interactingPlayer;
            var slot = ForPlayer(player);
            var state = GetState(player);
            if (slot?.Ability == null || state == null || IsBusyCasting(slot)) return;
            int index = __instance.currentItemIndex;
            var items = __instance._allItemsOfPower;
            if (items == null || index < 0 || index >= items.Count) return;
            int bought = (int)items[index];
            int inOrbit = state.IndexOf(bought);
            __state = new ShrineReceipt
            {
                Session = slot, State = state, Player = player, OldItem = (int)slot.Ability.CurrentItemType,
                OldCooldown = Remaining(slot.Ability), Bought = bought,
                Hand = HandPosition(player, slot.Ability), PreviousPending = slot.PendingItem,
                PreviousCooldown = slot.PendingCooldown,
                Incoming = inOrbit >= 0 ? slot.Visuals.OrbitPosition(player, inOrbit, state)
                    : __instance.transform.position + Vector3.up * 1.4f
            };
            slot.PendingItem = bought;
            slot.PendingCooldown = inOrbit >= 0 ? state.Orbit[inOrbit].RemainingCooldown : 0f;
        }

        private static void Postfix(ShrineReceipt __state)
        {
            if (__state == null || __state.Session.Ability == null) return;
            var receipt = __state;
            var ability = receipt.Session.Ability;
            if (receipt.OldItem == receipt.Bought || (int)ability.CurrentItemType != receipt.Bought) return;
            receipt.State.ApplyShrinePurchase(receipt.OldItem, receipt.OldCooldown, receipt.Bought, out var result);
            NotifyHostDirty();
            if (result.OutgoingIndex >= 0 || receipt.State.EnabledSlots > 0 && receipt.Bought > 0)
                receipt.Session.Visuals.Swap(receipt.Player, receipt.State, result.NewHandItem,
                    receipt.OldItem, result.OutgoingIndex, receipt.Hand, receipt.Incoming, ability.CurrentItem);
        }

        private static Exception Finalizer(Exception __exception, ShrineReceipt __state)
        {
            if (__state != null)
            {
                __state.Session.PendingItem = __state.PreviousPending;
                __state.Session.PendingCooldown = __state.PreviousCooldown;
            }
            return __exception;
        }
    }

    [HarmonyPatch]
    internal static class ShrineVisualCachePatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(ChangeItemOfPowerShop), "Awake");
            yield return AccessTools.DeclaredMethod(typeof(ChangeItemOfPowerShop), "OnEnable");
        }

        private static void Postfix(ChangeItemOfPowerShop __instance)
            => CrossWorldArtefactsRuntime.CacheItemVisuals(__instance);
    }

    // Watch the native iterators themselves: Ra and Hel start the cooldown before
    // their beam/summon work finishes. A false MoveNext also covers early exits.
    [HarmonyPatch]
    internal static class CastRoutinePatch
    {
        private static readonly Dictionary<MethodBase, MemberInfo> Owners = new();

        private static MethodBase Routine(Type owner, string name)
        {
#if MONO
            var method = MonoStateMachineHelper.ResolveMoveNextByMethod(owner, name);
            Owners[method] = AccessTools.Field(method.DeclaringType, "<>4__this");
#else
            Type iterator = Array.Find(owner.GetNestedTypes(),
                type => type.Name.StartsWith("_" + name + "_d__", StringComparison.Ordinal));
            if (iterator == null) throw new MissingMethodException(owner.Name, name);
            var method = AccessTools.DeclaredMethod(iterator, "MoveNext");
            Owners[method] = AccessTools.Property(iterator, "__4__this");
#endif
            return method;
        }

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return Routine(typeof(MedusaShield), "StartAbilityRoutine");
            yield return Routine(typeof(MedusaShield), "Gaze");
            yield return Routine(typeof(HermesStaff), "StartAbilityRoutine");
            yield return Routine(typeof(ThorItem), "StartAbilityCoroutine");
            yield return Routine(typeof(ArtemisBow), "StartAbilityRoutine");
            yield return Routine(typeof(HephaestusHammer), "StartAbilityRoutine");
            yield return Routine(typeof(HelsHead), "SpawnUnits");
#if KTC_GAME_248 || KTC_GAME_250
            yield return Routine(typeof(StaffOfRa), "StartAbilityRoutine");
            yield return Routine(typeof(StaffOfRa), "DespawnBeamAfterDelay");
#endif
        }

        private static void Postfix(object __instance, MethodBase __originalMethod, bool __result)
        {
            if (_campaign == null || !Owners.TryGetValue(__originalMethod, out var owner)) return;
#if MONO
            var item = ((FieldInfo)owner).GetValue(__instance) as ItemOfPower;
            object key = __instance;
#else
            if (__instance is not Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase native) return;
            var wrapper = __originalMethod.DeclaringType.IsInstanceOfType(native)
                ? native : Activator.CreateInstance(__originalMethod.DeclaringType, native.Pointer);
            var item = ((PropertyInfo)owner).GetValue(wrapper) as ItemOfPower;
            object key = native.Pointer;
#endif
            if (item == null) return;
            foreach (var slot in Sessions)
            {
                if (slot.Ability == null || slot.Ability.CurrentItem != item) continue;
                if (__result) slot.Casts.Add(key);
                else slot.Casts.Remove(key);
                break;
            }
        }

        private static Exception Finalizer(object __instance, Exception __exception)
        {
            if (__exception == null || __instance == null) return __exception;
#if MONO
            object key = __instance;
#else
            if (__instance is not Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase native) return __exception;
            object key = native.Pointer;
#endif
            foreach (var slot in Sessions) slot.Casts.Remove(key);
            return __exception;
        }
    }

    [HarmonyPatch]
    internal static class CastCancelPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(ItemBasedRulerAbility), "OnDisable");
            yield return AccessTools.DeclaredMethod(typeof(ItemBasedRulerAbility), "CancelRulerAbility");
        }

        private static void Prefix(ItemBasedRulerAbility __instance, MethodBase __originalMethod)
        {
            var slot = ForPlayer(__instance.player);
            if (slot == null) return;
            if (__originalMethod.Name == "OnDisable")
            {
                slot.Casts.Clear();
                slot.Ability = null;
                return;
            }
            var item = __instance.CurrentItem;
#if MONO
            if (item is ArtemisBow or StaffOfRa) slot.Casts.Clear();
#else
            if (item != null && (item.TryCast<ArtemisBow>() != null
#if KTC_GAME_248 || KTC_GAME_250
                || item.TryCast<StaffOfRa>() != null
#endif
                )) slot.Casts.Clear();
#endif
        }
    }
}
