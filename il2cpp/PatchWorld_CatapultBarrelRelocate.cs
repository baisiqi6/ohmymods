using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class PatchWorld_CatapultBarrelRelocate
{
    private sealed class Anchor
    {
        internal int InstanceId;
        internal Vector3 LocalPos;
        internal Quaternion LocalRot;
        internal Vector3 LocalScale;
        internal int SettledFrame;
        internal bool HasStarted;
        internal bool WasDisabled;
        internal readonly CatapultBarrelRelocatePolicy Policy = new();
    }

    private static readonly Dictionary<IntPtr, Anchor> Anchors = new();
    private static IntPtr _world, _layer;
    private static int _scene;
    private static bool _faultLogged;

    [HarmonyPatch(typeof(Catapult), nameof(Catapult.Awake))]
    internal static class Awake
    {
        [HarmonyPrefix]
        internal static void Prefix(Catapult __instance)
        {
            try
            {
                ObserveWorld(out _);
                var stack = __instance.storedBarrelParent;
                if (stack == null) return;
                Transform parent = __instance.transform;
                Transform child = stack.transform;
                Vector3 localPos = parent.InverseTransformPoint(child.position);
                Quaternion localRot = Quaternion.Inverse(parent.rotation) * child.rotation;
                Vector3 localScale = child.parent == parent
                    ? child.localScale : RelativeScale(child.lossyScale, parent.lossyScale);
                if (!Finite(localPos) || !Finite(localScale)
                    || !float.IsFinite(localRot.x) || !float.IsFinite(localRot.y)
                    || !float.IsFinite(localRot.z) || !float.IsFinite(localRot.w)) return;

                Anchors[__instance.Pointer] = new Anchor
                {
                    InstanceId = __instance.GetInstanceID(),
                    LocalPos = localPos,
                    LocalRot = localRot,
                    LocalScale = localScale
                };
            }
            catch (Exception ex) { LogFault(ex); }
        }
    }

    [HarmonyPatch(typeof(Catapult), nameof(Catapult.Start))]
    internal static class Start
    {
        [HarmonyPostfix]
        internal static void Postfix(Catapult __instance) => FinishLoad(__instance);
    }

    [HarmonyPatch(typeof(Catapult), nameof(Catapult.DeserializeFromData))]
    internal static class DeserializeFromData
    {
        [HarmonyPrefix]
        internal static void Prefix(Catapult __instance)
        {
            try { FindAnchor(__instance, out _)?.Policy.BeginLoad(); }
            catch (Exception ex) { LogFault(ex); }
        }

        [HarmonyPostfix]
        internal static void Postfix(Catapult __instance) => FinishLoad(__instance);
    }

    [HarmonyPatch(typeof(Catapult), nameof(Catapult.TryRecruit))]
    internal static class TryRecruit
    {
        [HarmonyPostfix]
        internal static void Postfix(Catapult __instance)
        {
            try
            {
                Anchor anchor = FindAnchor(__instance, out _);
                if (__instance._currentFormation != null) anchor?.Policy.ClearMovement();
            }
            catch (Exception ex) { LogFault(ex); }
        }
    }

    [HarmonyPatch(typeof(Catapult), nameof(Catapult.OnEnable))]
    internal static class OnEnable
    {
        [HarmonyPostfix]
        internal static void Postfix(Catapult __instance)
        {
            try
            {
                Anchor anchor = FindAnchor(__instance, out _);
                if (anchor == null || !anchor.WasDisabled) return;
                anchor.WasDisabled = false;
                var stack = __instance.storedBarrelParent;
                if (stack != null)
                {
                    SnapToAnchor(__instance.transform, anchor, stack.transform);
                    stack.SetActive(false);
                }
                if (anchor.HasStarted) FinishLoad(__instance);
            }
            catch (Exception ex) { LogFault(ex); }
        }
    }

    [HarmonyPatch(typeof(Catapult), nameof(Catapult.OnDisable))]
    internal static class OnDisable
    {
        [HarmonyPostfix]
        internal static void Postfix(Catapult __instance)
        {
            try
            {
                Anchor anchor = FindAnchor(__instance, out _);
                if (anchor == null) return;
                anchor.Policy.BeginLoad();
                anchor.WasDisabled = true;
            }
            catch (Exception ex) { LogFault(ex); }
        }
    }

    [HarmonyPatch(typeof(Catapult), nameof(Catapult.SetState))]
    internal static class SetState
    {
        [HarmonyPostfix]
        internal static void Postfix(Catapult __instance, Catapult.State __0) => UpdateAnchor(__instance, __0);
    }

    [HarmonyPatch(typeof(Catapult), nameof(Catapult.RecvStateUpdate))]
    internal static class RecvStateUpdate
    {
        [HarmonyPostfix]
        internal static void Postfix(Catapult __instance) => UpdateAnchor(__instance, null);
    }

    [HarmonyPatch(typeof(Catapult), nameof(Catapult.RecvOilNum))]
    internal static class RecvOilNum
    {
        [HarmonyPostfix]
        internal static void Postfix(Catapult __instance) => UpdateAnchor(__instance, null);
    }

    private static void FinishLoad(Catapult catapult)
    {
        try
        {
            Anchor anchor = FindAnchor(catapult, out _);
            if (anchor == null) return;
            anchor.HasStarted = true;
            anchor.WasDisabled = false;
            anchor.SettledFrame = Time.frameCount;
            anchor.Policy.FinishLoad();
        }
        catch (Exception ex) { LogFault(ex); }
    }

    private static void ObserveWorld(out Transform layer)
    {
        Managers managers = Managers.Inst;
        World world = managers != null ? managers.world : null;
        layer = world != null ? world.gameLayer : null;
        IntPtr worldPtr = world != null ? world.Pointer : IntPtr.Zero;
        IntPtr layerPtr = layer != null ? layer.Pointer : IntPtr.Zero;
        int scene = layer != null ? layer.gameObject.scene.handle : 0;
        // Awake can precede the first usable game layer. Keep those prefab anchors.
        if ((_world != IntPtr.Zero && _world != worldPtr)
            || (_layer != IntPtr.Zero && (_layer != layerPtr || _scene != scene)))
        {
            Anchors.Clear();
            _faultLogged = false;
        }
        _world = worldPtr;
        _layer = layerPtr;
        _scene = scene;
    }

    private static Anchor FindAnchor(Catapult catapult, out Transform layer)
    {
        ObserveWorld(out layer);
        if (!Anchors.TryGetValue(catapult.Pointer, out Anchor anchor)) return null;
        if (anchor.InstanceId == catapult.GetInstanceID()) return anchor;
        Anchors.Remove(catapult.Pointer);
        return null;
    }

    private static void UpdateAnchor(Catapult catapult, Catapult.State? newState)
    {
        try
        {
            Anchor anchor = FindAnchor(catapult, out Transform layer);
            if (anchor == null) return;
            if (catapult._currentFormation != null)
            {
                anchor.Policy.ClearMovement();
                return;
            }
            if (!anchor.Policy.LoadSettled) return;
            Game game = Managers.Inst?.game;
            Transform catapultTransform = catapult.transform;
            if (!ModConfig.Enabled.Value || layer == null || !layer.gameObject.activeInHierarchy
                || game == null || (game.state != Game.State.Playing && game.state != Game.State.NetworkClientPlaying)
                || catapult.gameObject.scene.handle != _scene || !catapultTransform.IsChildOf(layer)
                || !Finite(catapultTransform.position))
            {
                anchor.Policy.ClearMovement();
                return;
            }

            bool host = NetworkBigBoss.HasWorldAuth;
            if (host)
            {
                if (anchor.SettledFrame == Time.frameCount) return;
                if (newState == Catapult.State.Moving)
                {
                    anchor.Policy.ObserveMoving();
                    return;
                }
                if ((newState != Catapult.State.Ready && newState != Catapult.State.Reloading)
                    || !anchor.Policy.WasMoving || !anchor.Policy.TrySettle(catapult.IsInPosition())) return;
            }

            var barrelParent = catapult.storedBarrelParent;
            if (barrelParent == null) return;
            Transform stack = barrelParent.transform;
            Vector3 oldStackPos = stack.position;
            Vector3 newAnchorPos = catapultTransform.TransformPoint(anchor.LocalPos);
            if (!Finite(oldStackPos) || !Finite(newAnchorPos)) return;
            int queued = catapult.queuedOilBarrels;
            if (host)
            {
                int sideSign = catapult.side == Side.Left ? -1 : catapult.side == Side.Right ? 1 : 0;
                RelocateAction action = CatapultBarrelRelocatePolicy.EvaluateRelocate(
                    oldStackPos.x, newAnchorPos.x, sideSign, queued);
                if (action != RelocateAction.None)
                    Relocate(catapult, anchor, stack, layer, oldStackPos, queued,
                        action == RelocateAction.ReanchorAndEject);
            }
            else
            {
                bool drifted = stack.parent == catapultTransform && (stack.localPosition != anchor.LocalPos
                    || stack.localScale != anchor.LocalScale || Quaternion.Angle(stack.localRotation, anchor.LocalRot) > 0.01f);
                if (!CatapultBarrelRelocatePolicy.ShouldSnapVisual(oldStackPos.x, newAnchorPos.x, drifted)) return;
                SnapToAnchor(catapultTransform, anchor, stack);
                catapult.SetupStoredBarrelStatuses();
                catapult.SetBarrelParentState(queued > 0 || catapult._state == Catapult.State.Reloading
                    || catapult._state == Catapult.State.Ready);
            }
        }
        catch (Exception ex) { LogFault(ex); }
    }

    private static void Relocate(Catapult catapult, Anchor anchor, Transform stack, Transform layer,
        Vector3 oldStackPos, int queued, bool eject)
    {
        SnapToAnchor(catapult.transform, anchor, stack);
        bool clientPresent = NetworkBigBoss.IsClientPresent;
        bool canSync = NetworkBigBoss.HasClientCaughtUp && catapult.parentHeaderRef != null
            && catapult._oilQueueIndex >= 0;
        int spawned = eject && queued > 0 && (!clientPresent || canSync)
            ? EjectBarrels(catapult, layer, oldStackPos.x, queued) : 0;
        if (spawned > 0)
            catapult.queuedOilBarrels = CatapultBarrelRelocatePolicy.QueueAfterEjection(queued, spawned);

        try
        {
            if (spawned > 0 && canSync)
                catapult.SendOilNum();
        }
        finally
        {
            catapult.SetupStoredBarrelStatuses();
            // Native detaches to gameLayer while preserving the corrected world pose.
            catapult.SetBarrelParentState(true);
        }
    }

    private static int EjectBarrels(Catapult catapult, Transform layer, float oldStackX, int queued)
    {
        int spawned = 0;
        PayableWorkshopBarrel workshop = null;
        RollableOilBarrel barrel = null;
        bool attemptedRegistration = false;
        try
        {
            workshop = catapult.owningWorkshop?.barrelCounterpart;
            var biome = BiomeData.Current;
            if (workshop == null || !workshop.enabled || !workshop.gameObject.activeInHierarchy
                || workshop._activeBarrels == null || biome == null) return 0;
            var prefab = workshop.rollableBarrelPrefab;
            if (prefab == null) return 0;
            var resolvedGo = biome.GetAssetSwapForThis<GameObject>(prefab.gameObject);
            Pool pool = resolvedGo != null ? Pool.GetPoolFromPrefabAsset(resolvedGo) : null;
            if (pool == null) return 0;
            Transform workshopTransform = workshop.transform;
            Vector3 workshopPos = workshopTransform.position;
            if (!Finite(workshopPos)) return 0;
            Vector3 spawnPos = new(oldStackX, workshopPos.y, workshopPos.z);
            Transform parent = workshopTransform.parent;
            Transform spawnParent = parent != null ? parent.parent : null;
            if (spawnParent == null) spawnParent = layer;
            Side side = catapult.side;
            while (spawned < queued && CatapultBarrelRelocatePolicy.CanSpawn(pool.capacity, pool.cached, pool.total))
            {
                // SpawnGO applies the biome swap internally. It must receive the original prefab.
                barrel = Pool.Spawn<RollableOilBarrel>(prefab, spawnPos, Quaternion.identity, spawnParent, true);
                if (barrel == null || !barrel.gameObject.activeInHierarchy) break;
                barrel.enabled = true;
                barrel._delivered = false;
                attemptedRegistration = true;
                workshop.AddActiveBarrel(barrel);
                barrel.SetSideAndTarget(side, catapult, workshop);
                barrel.transform.localScale = new Vector3((float)side, 1f, 1f);
                spawned++;
                barrel = null;
                attemptedRegistration = false;
            }
        }
        catch (Exception ex) { LogFault(ex); }
        if (barrel != null)
            DiscardFailedBarrel(workshop, barrel, attemptedRegistration);
        return spawned;
    }

    private static void DiscardFailedBarrel(PayableWorkshopBarrel workshop, RollableOilBarrel barrel, bool registered)
    {
        if (registered)
        {
            try { workshop._activeBarrels.Remove(barrel); }
            catch (Exception ex) { LogFault(ex); }
        }
        try
        {
            Kingdom kingdom = Managers.Inst?.kingdom;
            if (kingdom != null && kingdom.CheckWork(barrel))
                kingdom.RemoveWork(barrel);
        }
        catch (Exception ex) { LogFault(ex); }
        try { Pool.Despawn(barrel.gameObject, true); }
        catch (Exception ex)
        {
            LogFault(ex);
            try { barrel.gameObject.SetActive(false); }
            catch (Exception disableError) { LogFault(disableError); }
        }
    }

    private static void SnapToAnchor(Transform catapult, Anchor anchor, Transform stack)
    {
        stack.SetParent(catapult, false);
        stack.localPosition = anchor.LocalPos;
        stack.localRotation = anchor.LocalRot;
        stack.localScale = anchor.LocalScale;
    }

    private static Vector3 RelativeScale(Vector3 child, Vector3 parent) =>
        new(child.x / parent.x, child.y / parent.y, child.z / parent.z);

    private static bool Finite(Vector3 value) =>
        float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

    private static void LogFault(Exception ex)
    {
        if (_faultLogged) return;
        _faultLogged = true;
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[CatapultBarrelRelocate] " + ex); }
        catch { }
    }
}
