using System;
using System.Collections.Generic;
#if !IL2CPP
using System.Reflection;
#endif
using HarmonyLib;
using UnityEngine;
#if ANDROID
using RewiredPlayer = Il2CppRewired.Player;
#else
using RewiredPlayer = Rewired.Player;
#endif

namespace KingdomEnhancedMod;

internal static class TeleporterNetworkApi
{
    internal static bool IsNetworkActive => PatchWorld_TeleporterNetwork.IsNetworkActive;

    internal static int GetSortedActiveTeleporters(List<PayableTeleporter> destination) =>
        PatchWorld_TeleporterNetwork.GetSortedActiveTeleporters(destination);

    internal static bool TryGetBeaconAssignment(PayableTeleporter portal,
        out TeleporterNetworkPolicy.BeaconAssignment assignment) =>
        PatchWorld_TeleporterNetwork.TryGetBeaconAssignment(portal, out assignment);

    internal static void SetMarketBadge(PayableTeleporter portal, bool active, Color accent) =>
        PatchWorld_TeleporterNetwork.SetMarketBadge(portal, active, accent);
}

internal static class PatchWorld_TeleporterNetwork
{
    private sealed class PendingLaunch
    {
        internal PayableTeleporter Entrance, OriginalLinkedTo;
        internal Player Player;
    }

    private sealed class NetworkSelectSession
    {
        internal TeleporterExit Exit;
        internal PayableTeleporter Entrance;
        internal Player Player;
        internal int StartFrame;
        internal long SelectedKey;
        internal float SelectedX;
        internal TeleporterNetworkPolicy.DirectionalInputState InputState;
    }

    private sealed class Beacon
    {
        internal GameObject Root;
        internal SpriteRenderer Body, Core, Halo, MarketBadge;
        internal TeleporterNetworkPolicy.BeaconAssignment Assignment;
        internal bool Highlighted;
    }

    private sealed class BeaconSprites
    {
        internal Sprite Body, Core, Halo;
    }

    private static PendingLaunch _pendingLaunch;
    private static readonly Dictionary<long, NetworkSelectSession> _sessions = new();
    private static readonly List<PayableTeleporter> _portals = new();
    private static readonly List<TeleporterStation> _stations = new();
    private static readonly List<TeleporterNetworkPolicy.BeaconAssignment> _assignments = new();
    private static readonly Dictionary<long, Beacon> _beacons = new();
    private static readonly Dictionary<long, Color> _badges = new();
    private static readonly Dictionary<int, BeaconSprites> _sprites = new();
    private static readonly List<long> _removed = new();
    private static Sprite _marketSprite;
    private static bool _beaconsDirty = true;
    private static float _nextRefresh;

    internal static bool IsNetworkActive =>
        ModConfig.Enabled?.Value == true && ModConfig.TeleporterNetworkEnabled?.Value == true;

    private static long ObjectKey(UnityEngine.Object obj) => obj != null ? obj.GetInstanceID() : 0L;

    private static bool IsLive(Component component) =>
        component != null && component.gameObject.activeInHierarchy;

    private static bool IsActivePortal(PayableTeleporter portal) =>
        IsLive(portal) && portal.isActiveAndEnabled && float.IsFinite(portal.transform.position.x);

    private static int ComparePortals(PayableTeleporter a, PayableTeleporter b) =>
        TeleporterNetworkPolicy.CompareStations(
            new(ObjectKey(a), a.transform.position.x, true),
            new(ObjectKey(b), b.transform.position.x, true));

    internal static int GetSortedActiveTeleporters(List<PayableTeleporter> destination)
    {
        destination.Clear();
        // The native world roster is maintained by PayableTeleporter.OnEnable/OnDisable.
        // A finished, unpaired portal may be a landing station; its own Pay stays vanilla.
        var teleporters = Managers.Inst?.world?.teleporters;
        if (teleporters == null) return 0;
        for (int i = 0; i < teleporters.Count; i++)
        {
            var portal = teleporters[i];
            if (IsActivePortal(portal)) destination.Add(portal);
        }
        destination.Sort(ComparePortals);
        return destination.Count;
    }

    private static void RefreshStations()
    {
        GetSortedActiveTeleporters(_portals);
        _stations.Clear();
        foreach (var portal in _portals)
            _stations.Add(new(ObjectKey(portal), portal.transform.position.x, true));
    }

    [HarmonyPatch(typeof(PayableTeleporter), nameof(PayableTeleporter.CanPay))]
    internal static class CanPayPatch
    {
        [HarmonyPrefix]
        private static void Prefix(PayableTeleporter __instance, out PayableTeleporter __state)
        {
            __state = null;
            if (!IsNetworkActive || !IsLive(__instance) || __instance.linkedTo == null
                || __instance.linkedTo.gameObject.activeSelf) return;
            if (GetSortedActiveTeleporters(_portals) < 2) return;
            __state = __instance.linkedTo;
            __instance.linkedTo = null;
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(PayableTeleporter __instance, PayableTeleporter __state, Exception __exception)
        {
            if (__state != null && __instance != null) __instance.linkedTo = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(PayableTeleporter), nameof(PayableTeleporter.Pay))]
    internal static class PayPatch
    {
        [HarmonyPrefix]
        private static void Prefix(PayableTeleporter __instance, out PayableTeleporter __state)
        {
            __state = null;
            if (!IsNetworkActive || !IsLive(__instance) || __instance.linkedTo == null
                || __instance.teleporterExitPrefab == null) return;
            var player = __instance.interactingPlayer;
            if (!IsLive(player) || !player.hasLocalAuthority || GetSortedActiveTeleporters(_portals) < 2) return;
            __state = __instance.linkedTo;
            _pendingLaunch = new PendingLaunch { Entrance = __instance, Player = player, OriginalLinkedTo = __state };
            __instance.linkedTo = null;
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(PayableTeleporter __instance, PayableTeleporter __state, Exception __exception)
        {
            _pendingLaunch = null;
            if (__state != null && __instance != null) __instance.linkedTo = __state;
            return __exception;
        }
    }

    [HarmonyPatch]
    internal static class NetworkHooks
    {
        [HarmonyPatch(typeof(TeleporterExit), nameof(TeleporterExit.Initialize))]
        [HarmonyPostfix]
        private static void AfterTeleporterExitInitialize(TeleporterExit __instance, Player player, PayableTeleporter entrance)
        {
            var pending = _pendingLaunch;
            if (pending == null || !IsLive(__instance) || !IsLive(entrance) || !IsLive(player)
                || ObjectKey(entrance) != ObjectKey(pending.Entrance)
                || ObjectKey(player) != ObjectKey(pending.Player)) return;

            _pendingLaunch = null;
            RefreshStations();
            var session = new NetworkSelectSession
            {
                Exit = __instance, Entrance = entrance, Player = player, StartFrame = Time.frameCount,
                SelectedKey = ObjectKey(entrance), SelectedX = entrance.transform.position.x
            };
            _sessions[ObjectKey(__instance)] = session;
            int index = TeleporterNetworkPolicy.ChooseInitialIndex(_stations, ObjectKey(entrance),
                ObjectKey(pending.OriginalLinkedTo));
            if (index < 0)
            {
                __instance.AbortTeleport();
                return;
            }
            Select(session, index, feedback: false);
        }

        [HarmonyPatch(typeof(TeleporterExit), nameof(TeleporterExit.ReceiveInput))]
        [HarmonyPrefix]
        private static bool BeforeTeleporterExitReceiveInput(TeleporterExit __instance, RewiredPlayer rewiredPlayer)
        {
            long key = ObjectKey(__instance);
            if (!_sessions.TryGetValue(key, out var session)) return true;
            if (__instance._rigidbody != null) __instance._rigidbody.linearVelocity = Vector2.zero;
            if (__instance.isBeingDestroyed || rewiredPlayer == null) return false;

            RefreshStations();
            if (_stations.Count == 0 || !IsNetworkActive)
            {
                __instance.AbortTeleport();
                return false;
            }

            int index = TeleporterNetworkPolicy.ReconcileSelectionIndex(_stations, session.SelectedKey,
                session.SelectedX, ObjectKey(session.Entrance));
            if (index < 0)
            {
                __instance.AbortTeleport();
                return false;
            }
            if (_stations[index].Key != session.SelectedKey || _stations[index].X != session.SelectedX)
                Select(session, index, feedback: false);

            int direction = TeleporterNetworkPolicy.NormalizeAxis(rewiredPlayer.GetAxisRaw(0));
            bool confirm = Time.frameCount != session.StartFrame && rewiredPlayer.GetButtonDown(1);
            int step = TeleporterNetworkPolicy.StepDirectionInput(ref session.InputState,
                _stations.Count >= 2 ? direction : 0, Time.deltaTime);
            if (step != 0)
            {
                index = TeleporterNetworkPolicy.WrapIndex(index + step, _stations.Count);
                Select(session, index, feedback: true);
            }
            if (confirm)
            {
                _sessions.Remove(key);
                Complete(session, _portals[index]);
            }
            return false;
        }

        [HarmonyPatch(typeof(TeleporterExit), nameof(TeleporterExit.DoTeleport))]
        [HarmonyPrefix]
        private static bool BeforeTeleporterExitDoTeleport(TeleporterExit __instance)
        {
            long key = ObjectKey(__instance);
            if (!_sessions.TryGetValue(key, out var session)) return true;
            if (__instance.isBeingDestroyed || Time.frameCount == session.StartFrame) return false;
            RefreshStations();
            if (_stations.Count == 0 || !IsNetworkActive)
            {
                __instance.AbortTeleport();
                return false;
            }
            int index = TeleporterNetworkPolicy.ReconcileSelectionIndex(_stations, session.SelectedKey,
                session.SelectedX, ObjectKey(session.Entrance));
            if (index < 0)
            {
                __instance.AbortTeleport();
                return false;
            }
            _sessions.Remove(key);
            Complete(session, _portals[index]);
            return false;
        }

        [HarmonyPatch(typeof(TeleporterExit), nameof(TeleporterExit.AbortTeleport))]
        [HarmonyPostfix]
        private static void AfterTeleporterExitAbortTeleport(TeleporterExit __instance)
        {
            if (!_sessions.Remove(ObjectKey(__instance))) return;
            __instance._whooshEmitter?.Stop();
            if (IsLive(__instance._player))
            {
                var camera = CameraMarshaller.Inst?.GetCamera(__instance.camID);
                if (camera != null)
                {
                    bool snap = TeleporterNetworkPolicy.ShouldSnapCamera(
                        camera.transform.position.x, __instance._player.transform.position.x);
                    camera.SetTarget(__instance._player.gameObject, snap);
                }
            }
        }

        [HarmonyPatch(typeof(TeleporterExit), "OnDestroy")]
        [HarmonyPostfix]
        private static void AfterTeleporterExitOnDestroy(TeleporterExit __instance) =>
            _sessions.Remove(ObjectKey(__instance));

        [HarmonyPatch(typeof(PayableTeleporter), "OnEnable")]
        [HarmonyPostfix]
        private static void AfterPayableTeleporterOnEnable() => _beaconsDirty = true;

        [HarmonyPatch(typeof(PayableTeleporter), "OnDisable")]
        [HarmonyPostfix]
        private static void AfterPayableTeleporterOnDisable(PayableTeleporter __instance)
        {
            _beaconsDirty = true;
            long key = ObjectKey(__instance);
            RemoveBeacon(key);
            _badges.Remove(key);
        }
    }

    private static void Select(NetworkSelectSession session, int index, bool feedback)
    {
        var station = _stations[index];
        session.SelectedKey = station.Key;
        session.SelectedX = station.X;
        var exit = session.Exit;
        var position = exit.transform.position;
        position.x = station.X;
        exit.transform.position = position;
        if (exit._rigidbody != null) exit._rigidbody.linearVelocity = Vector2.zero;
        FocusCamera(exit, station.X);
        if (!feedback) return;
        exit._timeRemaining = TeleporterNetworkPolicy.RefreshTimeRemaining(exit._timeRemaining, exit.timeout);
        _portals[index].sparksSpawner?.Spawn();
    }

    private static void FocusCamera(TeleporterExit exit, float targetX)
    {
        var camera = CameraMarshaller.Inst?.GetCamera(exit.camID);
        if (camera == null) return;
        bool snap = TeleporterNetworkPolicy.ShouldSnapCamera(camera.transform.position.x, targetX);
        camera.SetTarget(exit.gameObject, snap, useLead: false);
    }

#if !IL2CPP
    private static readonly FieldInfo TeleporterExitOnTeleportField =
        typeof(TeleporterExit).GetField("OnTeleport", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
#endif

    private static void InvokeTeleporterExitOnTeleport()
    {
#if IL2CPP
        TeleporterExit.OnTeleport?.Invoke();
#else
        (TeleporterExitOnTeleportField?.GetValue(null) as Action)?.Invoke();
#endif
    }

    private static void Complete(NetworkSelectSession session, PayableTeleporter selected)
    {
        var exit = session.Exit;
        var player = session.Player;
        try
        {
            var game = Managers.Inst?.game;
            if (game != null && IsLive(player))
            {
#if IL2CPP
                var controllable = player.Cast<IControllable>();
#else
                IControllable controllable = player;
#endif
                if (!NetworkBigBoss.HasWorldAuth || player.playerId == 0)
                    game.SendInputTo(controllable);
                else
                    game.SendSecondaryInputTo(controllable);

                if (IsActivePortal(selected) && ObjectKey(selected) != ObjectKey(session.Entrance))
                {
                    selected.TeleportPlayer(player);
                    InvokeTeleporterExitOnTeleport();
                }
                else
                    player.TeleportFlash();
            }
        }
        finally
        {
            try
            {
                if (IsLive(player))
                    CameraMarshaller.Inst?.GetCamera(exit.camID)?.SetTarget(player.gameObject);
                exit._whooshEmitter?.Stop();
                exit.exitSound?.Play(exit.transform.position);
                exit.sparksSpawner?.Spawn();
            }
            finally
            {
                exit._timeRemaining = 0f;
                exit.FadeOutAndDestroy();
            }
        }
    }

    internal static bool TryGetBeaconAssignment(PayableTeleporter portal,
        out TeleporterNetworkPolicy.BeaconAssignment assignment)
    {
        if (IsNetworkActive && IsActivePortal(portal))
        {
            long key = ObjectKey(portal);
            foreach (var candidate in _assignments)
                if (candidate.Key == key)
                {
                    assignment = candidate;
                    return true;
                }
        }
        assignment = default;
        return false;
    }

    internal static void SetMarketBadge(PayableTeleporter portal, bool active, Color accent)
    {
        if (!IsNetworkActive || !IsLive(portal)) return;
        long key = ObjectKey(portal);
        if (active) _badges[key] = accent;
        else _badges.Remove(key);
        if (_beacons.TryGetValue(key, out var beacon)) UpdateBadge(key, beacon);
    }

    private static void UpdateBadge(long key, Beacon beacon)
    {
        bool active = _badges.TryGetValue(key, out Color accent);
        if (active) beacon.MarketBadge.color = accent;
        beacon.MarketBadge.enabled = active;
    }

    internal static void ClearAll()
    {
        _pendingLaunch = null;
        // If a local preview survives until unload, release its input before dropping the session.
        try
        {
            if (_sessions.Count > 0 && Managers.Inst?.game != null)
                foreach (var session in new List<NetworkSelectSession>(_sessions.Values))
                    if (IsLive(session.Exit) && IsLive(session.Player) && !session.Exit.isBeingDestroyed)
                        session.Exit.AbortTeleport();
        }
        finally
        {
            _sessions.Clear();
            ClearBeacons();
            _portals.Clear();
            _stations.Clear();
        }
    }

    private static void ClearBeacons()
    {
        foreach (var beacon in _beacons.Values)
            if (beacon.Root != null)
            {
                beacon.Root.SetActive(false);
                UnityEngine.Object.Destroy(beacon.Root);
            }
        _beacons.Clear();
        _badges.Clear();
        _assignments.Clear();
        _removed.Clear();
        _beaconsDirty = true;
        _nextRefresh = 0f;
    }

    private static void RemoveBeacon(long key)
    {
        if (!_beacons.TryGetValue(key, out var beacon)) return;
        _beacons.Remove(key);
        if (beacon.Root != null)
        {
            beacon.Root.SetActive(false);
            UnityEngine.Object.Destroy(beacon.Root);
        }
    }

    internal static void Tick()
    {
        if (!IsNetworkActive)
        {
            if (_beacons.Count > 0 || _badges.Count > 0 || _assignments.Count > 0) ClearBeacons();
            return;
        }
        if (_beaconsDirty || Time.time >= _nextRefresh)
        {
            _beaconsDirty = false;
            _nextRefresh = Time.time + 0.35f;
            RefreshBeacons();
        }
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 5f);
        foreach (var pair in _beacons)
        {
            bool selected = false;
            foreach (var session in _sessions.Values)
                if (session.SelectedKey == pair.Key)
                {
                    selected = true;
                    break;
                }
            var beacon = pair.Value;
            if (beacon.Root == null || (!selected && !beacon.Highlighted)) continue;
            beacon.Highlighted = selected;
            beacon.Halo.color = new Color(1f, 1f, 1f, selected ? 0.32f + pulse * 0.12f : 0.24f);
            float scale = selected ? 1.02f + 0.10f * pulse : 1f;
            beacon.Core.transform.localScale = new Vector3(scale, scale, 1f);
            beacon.Core.transform.localPosition = new Vector3(
                (1f - scale) * 2.5f / 32f, (1f - scale) * 24f / 32f, 0f);
        }
    }

    private static void RefreshBeacons()
    {
        RefreshStations();
        var kingdom = Managers.Inst?.kingdom;
        var dock = kingdom?.boatSailPosition;
        float dockX = float.NaN;
        if (dock != null) dockX = dock.transform.position.x;
        else if (kingdom?.boat != null) dockX = kingdom.boat.transform.position.x;
        TeleporterNetworkPolicy.AssignBeacons(_stations, float.IsFinite(dockX), dockX, _assignments);

        _removed.Clear();
        foreach (var pair in _beacons)
        {
            bool found = false;
            foreach (var station in _stations)
                if (station.Key == pair.Key) { found = true; break; }
            if (!found || pair.Value.Root == null) _removed.Add(pair.Key);
        }
        foreach (long key in _removed)
        {
            RemoveBeacon(key);
            _badges.Remove(key);
        }

        for (int i = 0; i < _assignments.Count; i++)
        {
            var assignment = _assignments[i];
            if (!_beacons.TryGetValue(assignment.Key, out var beacon))
            {
                beacon = BuildBeacon(_portals[i]);
                if (beacon == null) continue;
                _beacons.Add(assignment.Key, beacon);
            }
            else if (beacon.Assignment.PaletteSlot == assignment.PaletteSlot) continue;

            var sprites = GetSprites(assignment);
            beacon.Assignment = assignment;
            beacon.Body.sprite = sprites.Body;
            beacon.Core.sprite = sprites.Core;
            beacon.Halo.sprite = sprites.Halo;
            UpdateBadge(assignment.Key, beacon);
        }
    }

    private static Beacon BuildBeacon(PayableTeleporter portal)
    {
        SpriteRenderer reference = ResolvePortalArchRenderer(portal);
        if (reference == null) return null;
        var root = new GameObject("KEM_TeleporterBeacon");
        root.transform.SetParent(portal.transform, false);
        root.transform.localPosition = new Vector3(1.12f, -0.04f, 0f);
        root.layer = reference.gameObject.layer;
        var body = AddLayer(root, "Body", reference, 1, Vector3.zero);
        body.sharedMaterial = reference.sharedMaterial;
        // The core keeps the body sprite's ground pivot; its pulse compensates around the window.
        var core = AddLayer(root, "Core", reference, 2, Vector3.zero);
        var halo = AddLayer(root, "Halo", reference, 3, new Vector3(2.5f / 32f, 24f / 32f, 0f));
        halo.color = new Color(1f, 1f, 1f, 0.24f);
        var badge = AddLayer(root, "MarketBadge", reference, 4, new Vector3(2.5f / 32f, 36f / 32f, 0f));
        badge.sprite = GetMarketSprite();
        badge.enabled = false;
        return new Beacon { Root = root, Body = body, Core = core, Halo = halo, MarketBadge = badge };
    }

    private static SpriteRenderer ResolvePortalArchRenderer(PayableTeleporter portal)
    {
        long ringKey = ObjectKey(portal.ring);
        var surfaceRenderer = portal.surface != null ? portal.surface.GetComponent<SpriteRenderer>() : null;
        long surfaceKey = ObjectKey(surfaceRenderer);
        SpriteRenderer powFallback = null;
        SpriteRenderer anyFallback = null;
        foreach (var renderer in portal.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (renderer == null) continue;
            long key = ObjectKey(renderer);
            if (key == ringKey || key == surfaceKey) continue;
            if (IsUnderBeaconRoot(renderer.transform, portal.transform)) continue;
            var material = renderer.sharedMaterial;
            if (material == null) continue;
            string name = material.name ?? string.Empty;
            if (name.StartsWith("Pow-Diffuse", StringComparison.Ordinal)) return renderer;
            if (powFallback == null && name.StartsWith("Pow-", StringComparison.Ordinal)) powFallback = renderer;
            if (anyFallback == null) anyFallback = renderer;
        }
        return powFallback ?? anyFallback;
    }

    private static bool IsUnderBeaconRoot(Transform current, Transform stopAt)
    {
        while (current != null && current != stopAt)
        {
            if (current.name == "KEM_TeleporterBeacon") return true;
            current = current.parent;
        }
        return false;
    }

    private static SpriteRenderer AddLayer(GameObject root, string name, SpriteRenderer reference, int order, Vector3 position)
    {
        var child = new GameObject(name);
        child.layer = root.layer;
        child.transform.SetParent(root.transform, false);
        child.transform.localPosition = position;
        var renderer = child.AddComponent<SpriteRenderer>();
        renderer.sortingLayerID = reference.sortingLayerID;
        renderer.sortingOrder = reference.sortingOrder + order;
        return renderer;
    }

    private static Color32 Pixel((byte R, byte G, byte B) rgb) => new(rgb.R, rgb.G, rgb.B, 255);

    private static BeaconSprites GetSprites(TeleporterNetworkPolicy.BeaconAssignment assignment)
    {
        if (_sprites.TryGetValue(assignment.PaletteSlot, out var cached)) return cached;
        var primary = Pixel(assignment.Primary);
        var highlight = Pixel(assignment.Highlight);
        var shadow = Pixel(assignment.Shadow);
        var iron = new Color32(53, 48, 45, 255);
        var edge = new Color32(112, 102, 85, 255);
        var stone = new Color32(101, 94, 83, 255);
        var stoneLight = new Color32(157, 145, 121, 255);
        var body = new Color32[20 * 32];
        // Worn stone footing, squared wrought-iron post, curved arm and peaked lantern.
        Fill(body, 20, 2, 0, 9, 2, iron);
        Fill(body, 20, 3, 1, 7, 3, stone);
        Fill(body, 20, 3, 3, 7, 1, stoneLight);
        Fill(body, 20, 5, 4, 3, 24, iron);
        Fill(body, 20, 5, 4, 1, 23, edge);
        Fill(body, 20, 6, 27, 5, 2, iron);
        Fill(body, 20, 8, 29, 4, 1, edge);
        Fill(body, 20, 11, 28, 2, 2, iron);
        Fill(body, 20, 7, 27, 6, 1, edge);
        Fill(body, 20, 9, 20, 7, 7, iron);
        Fill(body, 20, 8, 20, 9, 1, edge);
        Fill(body, 20, 8, 26, 9, 1, edge);
        Fill(body, 20, 9, 27, 7, 1, iron);
        Fill(body, 20, 10, 28, 5, 1, iron);
        Fill(body, 20, 11, 29, 3, 1, edge);
        Fill(body, 20, 12, 30, 1, 2, iron);
        // Pennant below the lantern, with a distinct blue anchor on the dock station.
        Fill(body, 20, 8, 8, 9, 10, shadow);
        Fill(body, 20, 9, 9, 7, 8, primary);
        Fill(body, 20, 8, 18, 10, 1, edge);
        if (assignment.IsDockPortal)
        {
            Fill(body, 20, 12, 10, 1, 6, highlight);
            Fill(body, 20, 11, 15, 3, 1, highlight);
            Fill(body, 20, 10, 10, 5, 1, highlight);
            Fill(body, 20, 10, 11, 1, 2, highlight);
            Fill(body, 20, 14, 11, 1, 2, highlight);
        }
        else
        {
            Fill(body, 20, 11, 13, 3, 2, highlight);
            Fill(body, 20, 11, 8, 3, 1, default);
            Fill(body, 20, 12, 9, 1, 1, default);
        }

        var core = new Color32[20 * 32];
        Fill(core, 20, 10, 21, 5, 5, shadow);
        Fill(core, 20, 11, 21, 3, 5, primary);
        Fill(core, 20, 12, 22, 1, 3, highlight);
        var halo = new Color32[24 * 24];
        for (int y = 0; y < 24; y++)
        for (int x = 0; x < 24; x++)
        {
            float d = Mathf.Sqrt((x - 11.5f) * (x - 11.5f) + (y - 11.5f) * (y - 11.5f));
            byte alpha = d < 4f ? (byte)120 : d < 7f ? (byte)68 : d < 10f ? (byte)30 : d < 12f ? (byte)12 : (byte)0;
            halo[y * 24 + x] = new Color32(primary.r, primary.g, primary.b, alpha);
        }
        cached = new BeaconSprites
        {
            Body = CreateSprite(body, 20, 32, new Vector2(0.5f, 0f)),
            Core = CreateSprite(core, 20, 32, new Vector2(0.5f, 0f)),
            Halo = CreateSprite(halo, 24, 24, new Vector2(0.5f, 0.5f))
        };
        _sprites.Add(assignment.PaletteSlot, cached);
        return cached;
    }

    private static Sprite GetMarketSprite()
    {
        if (_marketSprite != null) return _marketSprite;
        var pixels = new Color32[12 * 12];
        var dark = new Color32(110, 101, 85, 255);
        var white = new Color32(255, 255, 255, 255);
        Fill(pixels, 12, 2, 3, 8, 5, dark);
        Fill(pixels, 12, 3, 4, 6, 3, white);
        Fill(pixels, 12, 2, 8, 2, 2, white);
        Fill(pixels, 12, 5, 8, 2, 4, white);
        Fill(pixels, 12, 8, 8, 2, 2, white);
        return _marketSprite = CreateSprite(pixels, 12, 12, new Vector2(0.5f, 0.5f));
    }

    private static void Fill(Color32[] pixels, int width, int x, int y, int w, int h, Color32 color)
    {
        for (int row = y; row < y + h; row++)
        for (int col = x; col < x + w; col++)
            pixels[row * width + col] = color;
    }

    private static Sprite CreateSprite(Color32[] pixels, int width, int height, Vector2 pivot)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        var sprite = Sprite.Create(texture, new Rect(0, 0, width, height), pivot, 32f, 0u, SpriteMeshType.FullRect);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
