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
            PendingCooldown = 0f;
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
    private static ArtefactOrbitCampaign _campaign;
    private static Transform _layer;
    private static IntPtr _restoredLayerPtr;
    private static int _land = -1, _restoredLand = -1;

    internal static bool IsPlayable(Game game)
        => game != null && game.InPlayableState && Time.timeScale > 0f && Time.deltaTime > 0f
            && ArtefactOrbitPersistence.IsLocalCampaign(GlobalSaveData.loaded);

    internal static ArtefactOrbitPlayerState GetState(Player player)
        => ForPlayer(player) != null ? _campaign?.Players[player.playerId] : null;

    private static Session ForPlayer(Player player)
        => player != null && player.playerId is 0 or 1
            && Sessions[player.playerId].Player == player ? Sessions[player.playerId] : null;

    internal static Player LocalPlayer(Kingdom kingdom, int id)
        => kingdom == null ? null : id == 0 ? kingdom.playerOne : Managers.IsP2Active ? kingdom.playerTwo : null;

    internal static void Tick()
    {
        var managers = Managers.Inst;
        var game = managers?.game;
        var layer = managers?.world?.gameLayer;
        if (game == null || game.state is not (Game.State.Playing or Game.State.Menu or Game.State.SailingAway)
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
        if (!ArtefactOrbitPersistence.IsLocalCampaign(GlobalSaveData.loaded))
        {
            if (_layer != null || _campaign != null) ClearScene();
            return;
        }
        // SailingAway captures the outgoing island while its scene is still live.
        // Keep the equipped item binding until that scene is actually replaced.
        if (_campaign != null && (_layer != layer || _land != game.currentLand)) ClearScene();
        if (game.state != Game.State.Playing || !IsPlayable(game)) return;
        if (!ArtefactOrbitPersistence.TryGetCurrent(out var campaign))
        {
            if (_campaign != null) ClearScene();
            return;
        }
        if (_layer != layer || _land != game.currentLand || !ReferenceEquals(_campaign, campaign))
        {
            ClearScene();
            _layer = layer;
            _land = game.currentLand;
            _campaign = campaign;
        }

        for (int i = 0; i < Sessions.Length; i++)
        {
            var slot = Sessions[i];
            var player = LocalPlayer(managers.kingdom, i);
            if (slot.Player != player)
            {
                slot.Clear();
                slot.Player = player;
                slot.HandRestored = SceneHandRestored[i];
            }
            var state = campaign.Players[i];
            int ready = state.TickCooldowns(Time.deltaTime);
            if (player == null) continue;
            if (slot.Ability == null) slot.Ability = player.GetComponentInChildren<ItemBasedRulerAbility>();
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
                if (duplicate >= 0) state.Orbit.RemoveAt(duplicate);
            }
            slot.Visuals.Update(layer, player, slot.Ability.CurrentItem, state, Time.deltaTime, ready != 0);
        }
#if !ANDROID
        if (Il2CppFastRead.GetKeyDown(KeyCode.Q)) TryRotate(0);
        if (Managers.IsP2Active && Il2CppFastRead.GetKeyDown(KeyCode.P)) TryRotate(1);
#endif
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

    private static bool CanRotate(Session slot) => !IsBusyCasting(slot);

    private static bool TryRotate(int playerIndex)
    {
        if (playerIndex is not (0 or 1)) return false;
        var managers = Managers.Inst;
        var slot = Sessions[playerIndex];
        if (!IsPlayable(managers?.game) || _layer != managers?.world?.gameLayer
            || slot.Player != LocalPlayer(managers?.kingdom, playerIndex) || !CanRotate(slot)) return false;
        var state = _campaign?.Players[playerIndex];
        if (state == null || state.EnabledSlots == 0 || state.Orbit.Count == 0) return false;
        var ability = slot.Ability;
        int oldItem = (int)ability.CurrentItemType;
        float oldCd = Remaining(ability);
        int next = state.Orbit[0].ItemType;
        var partner = LocalPlayer(managers.kingdom, 1 - playerIndex);
        // Match native shrine eligibility. Some artefacts share a fixed native RPC ID across players.
        if (partner != null && (int)partner.equippedItemOfPower == next) return false;
        if (BiomeHolder.Inst?.curBiomeAssets?.GetItemOfPowerByType((ItemOfPower.ItemType)next) == null) return false;
        Vector3 incoming = slot.Visuals.OrbitPosition(slot.Player, 0, state);
        Vector3 handBefore = HandPosition(slot.Player, ability);
        slot.PendingItem = next;
        slot.PendingCooldown = state.Orbit[0].RemainingCooldown;
        try
        {
            slot.Player.equippedItemOfPower = (ItemOfPower.ItemType)next;
        }
        finally { slot.PendingItem = 0; }
        if ((int)ability.CurrentItemType != next) return false;
        state.TryRotate(oldItem, oldCd, out _, out _, out int tail);
        slot.Visuals.Swap(slot.Player, state, next, oldItem, tail, handBefore, incoming, ability.CurrentItem);
        return true;
    }

#if ANDROID
    internal static bool HasOrbitItemsForTouchButton(int playerIndex)
        => playerIndex is 0 or 1 && IsPlayable(Managers.Inst?.game) && _layer != null
            && Sessions[playerIndex].Player == LocalPlayer(Managers.Inst?.kingdom, playerIndex)
            && Sessions[playerIndex].Player != null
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
        if (slot == null || state == null) return;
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
        _land = -1;
    }

    internal static void Clear()
    {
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
        private static void Postfix(ItemBasedRulerAbility __instance, ItemOfPower.ItemType __0)
        {
            if (_campaign == null || !ArtefactOrbitPersistence.IsLocalCampaign(GlobalSaveData.loaded)) return;
            var slot = ForPlayer(__instance.player);
            if (slot == null) return;
            slot.Ability = __instance;
            slot.Casts.Clear();
            int item = (int)__0;
            ApplyCooldown(__instance, item > 0 && item == slot.PendingItem ? slot.PendingCooldown : 0f);
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.Ride), new[] { typeof(Steed), typeof(bool), typeof(bool) })]
    internal static class RidePatch
    {
        private static void Prefix(Player __instance, out Session __state)
        {
            __state = ForPlayer(__instance);
            if (__state == null || __state.RideDepth++ != 0) return;
            __state.PendingItem = (int)__instance.equippedItemOfPower;
            __state.PendingCooldown = Remaining(__state.Ability);
        }

        private static Exception Finalizer(Exception __exception, Session __state)
        {
            if (__state != null && --__state.RideDepth == 0) __state.PendingItem = 0;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(ChangeItemOfPowerShop), nameof(ChangeItemOfPowerShop.CanPay), new[] { typeof(Player) })]
    internal static class ShrineCanPayPatch
    {
        private static void Postfix(Player __0, ref bool __result)
        {
            if (!__result || !ArtefactOrbitPersistence.IsLocalCampaign(GlobalSaveData.loaded)) return;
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
            if (!ArtefactOrbitPersistence.IsLocalCampaign(GlobalSaveData.loaded)) return;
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
