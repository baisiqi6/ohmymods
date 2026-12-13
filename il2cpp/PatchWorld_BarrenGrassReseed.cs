#if (IL2CPP || MONO) && (BIE || ANDROID)
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using static KingdomEnhancedMod.BarrenGrassReseedPolicy;

namespace KingdomEnhancedMod;

[HarmonyPatch]
internal static class PatchWorld_BarrenGrassReseed
{
    private const float InitialSettleSeconds = 1.5f;
    private const float ForestDebounceSeconds = 1.5f;
    private const float SpringThawDelaySeconds = 2f;
    private const float PeriodicIntervalSeconds = 20f;
    private const int OverlapBufferCapacity = 16;

    private static Il2CppReferenceArray<Collider2D> _overlapBuffer;
    private static readonly List<float> LiveGrassXs = new();
    private static readonly List<(float Min, float Max)> ForestIntervals = new();
    private static readonly bool[] _openSamples = new bool[MaxScanSamples];
    private static readonly HashSet<string> LoggedWarnings = new();
    private static int _notGrassableMask;
    private static IntPtr _worldPtr;
    private static float _nextCheckAt = float.PositiveInfinity;
    private static float _springThawUntil = float.NegativeInfinity;
    private static bool _wasWinter;

    [HarmonyPatch(typeof(World), nameof(World.OnLevelLoaded))]
    [HarmonyPostfix]
    private static void LevelLoaded(World __instance)
    {
        try
        {
            float now = Il2CppFastRead.UnscaledTimeNow();
            if (float.IsFinite(now)) ScheduleInitialCheck(__instance.Pointer, now);
            else ResetState();
        }
        catch (Exception error) { LogOnce(nameof(LevelLoaded), error.Message); }
    }

    [HarmonyPatch(typeof(Forest), nameof(Forest.UpdateRegion))]
    [HarmonyPostfix]
    private static void ForestRegionUpdated()
    {
        try
        {
            if (ModConfig.Enabled?.Value != true || _worldPtr == IntPtr.Zero || !Il2CppFastRead.HasWorldAuth())
                return;

            float now = Il2CppFastRead.UnscaledTimeNow();
            // A forest change can advance a periodic check outside winter after the spring thaw delay has elapsed.
            if (!_wasWinter && float.IsFinite(now) && now >= _springThawUntil)
                _nextCheckAt = MathF.Min(_nextCheckAt, now + ForestDebounceSeconds);
        }
        catch (Exception error) { LogOnce(nameof(ForestRegionUpdated), error.Message); }
    }

#if ANDROID
    internal static void Tick()
    {
        var managers = Il2CppFastRead.ManagersInst();
        if (!Il2CppFastRead.IsLive(managers)) return;
        var world = managers.world;
        if (Il2CppFastRead.IsLive(world)) WorldUpdated(world);
    }

    internal static void ResetForDeinitialize() => ResetState();
#endif

#if !ANDROID
    [HarmonyPatch(typeof(World), nameof(World.Update))]
    [HarmonyPostfix]
#endif
    private static void WorldUpdated(World __instance)
    {
        try
        {
            if (ModConfig.Enabled?.Value != true) return;
            float now = Il2CppFastRead.UnscaledTimeNow();
            if (!float.IsFinite(now)) return;

            IntPtr pointer = __instance.Pointer;
            if (pointer != _worldPtr)
            {
                ScheduleInitialCheck(pointer, now);
                return;
            }
            if (now < _nextCheckAt) return;

            _nextCheckAt = now + PeriodicIntervalSeconds;
            TryReseed(__instance, now);
        }
        catch (Exception error) { LogOnce(nameof(WorldUpdated), error.Message); }
    }

    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.OnDisable))]
    [HarmonyPrefix]
    private static void KingdomDisabled() => ResetState();

    [HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
    [HarmonyPrefix]
    private static void PrepareUnload() => ResetState();

    private static void ScheduleInitialCheck(IntPtr pointer, float now)
    {
        _worldPtr = pointer;
        _wasWinter = false;
        _springThawUntil = float.NegativeInfinity;
        _nextCheckAt = now + InitialSettleSeconds;
    }

    private static void ResetState()
    {
        _worldPtr = IntPtr.Zero;
        _nextCheckAt = float.PositiveInfinity;
        _springThawUntil = float.NegativeInfinity;
        _wasWinter = false;
        LiveGrassXs.Clear();
        ForestIntervals.Clear();
    }

    private static void TryReseed(World world, float now)
    {
        if (!Il2CppFastRead.IsLive(world) || !Il2CppFastRead.HasWorldAuth()) return;
        var managers = Il2CppFastRead.ManagersInst();
        if (!Il2CppFastRead.IsLive(managers)) return;
        var game = managers.game;
        var layer = world.gameLayer;
        bool layerActive = Il2CppFastRead.IsLive(layer) && Il2CppFastRead.ComponentActiveInHierarchy(layer);
        bool playing = Il2CppFastRead.IsLive(game)
            && Il2CppFastRead.GameState(game, requireLiveState: true) == Game.State.Playing;
        float timeScale = Il2CppFastRead.TimeScale();
        bool clientPendingCatchup = NetworkBigBoss.IsClientPresent && !NetworkBigBoss.HasClientCaughtUp;
        if (!ShouldRunPass(true, true, clientPendingCatchup, playing, layerActive, timeScale, isWinter: false))
            return;

        bool isWinter = world.IsWinter;
        if (_wasWinter && !isWinter)
        {
            _wasWinter = false;
            _springThawUntil = _nextCheckAt = now + SpringThawDelaySeconds;
            return;
        }
        _wasWinter = isWinter;
        if (!ShouldRunPass(true, true, clientPendingCatchup, playing, layerActive, timeScale, isWinter)) return;

        var ground = World.GroundCollider;
        if (!Il2CppFastRead.IsLive(ground)) return;
        var groundTransform = ground.transform;
        if (!Il2CppFastRead.IsLive(groundTransform)
            || !TryComputeScanBounds(Il2CppFastRead.Position(groundTransform).x, ground.size.x,
                ReadWorldBoundsMargin(), out float scanLeft, out float scanRight)
            || !TryComputeSampleGrid(scanLeft, scanRight, out float step, out int sampleCount))
            return;

        var holder = managers.holder;
        if (!Il2CppFastRead.IsLive(holder)) return;
        var grassPrefab = holder.grassPrefab;
        if (!Il2CppFastRead.IsLive(grassPrefab)) return;
        var prefabAsset = grassPrefab.gameObject;
        if (!Il2CppFastRead.IsLive(prefabAsset)) return;
        var swappedCandidate = BiomeData.GetAssetSwap(prefabAsset);
        var swapped = Il2CppFastRead.IsLive(swappedCandidate) ? swappedCandidate : prefabAsset;
        if (Pool.GetPoolFromPrefabAsset(swapped) == null) return;
        float spacing = NormalizeGrassSpacing(grassPrefab.spacing);

        if (_notGrassableMask == 0) _notGrassableMask = LayerMask.GetMask("NotGrassable");
        if (_notGrassableMask == 0)
        {
            LogOnce("NotGrassable", "Layer mask unavailable. Skipping reseed.");
            return;
        }
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(_notGrassableMask);
        if (!TryCollectLiveGrass(world, out float grassY, out float grassZ)) return;
        CollectForestIntervals(world);

        _overlapBuffer ??= new Il2CppReferenceArray<Collider2D>((long)OverlapBufferCapacity);
#if NETSTANDARD2_1
        var forestIntervals = ForestIntervals.ToArray();
        var liveGrassXs = LiveGrassXs.ToArray();
#else
        var forestIntervals = CollectionsMarshal.AsSpan(ForestIntervals);
        var liveGrassXs = CollectionsMarshal.AsSpan(LiveGrassXs);
#endif
        float x0 = scanLeft;
        for (int i = 0; i < sampleCount; i++)
        {
            float x1 = MathF.Min(scanRight, scanLeft + (i + 1) * step);
            _openSamples[i] = x1 > x0 && world.IsRangeWithinBounds(x0, x1)
                && !OverlapsAnyInterval(x0, x1, forestIntervals)
                && IsOpenSample(x0, x1, grassY, filter);
            x0 = x1;
        }

        Span<float> plannedSeeds = stackalloc float[MaxSeedsPerScan];
        int planned = PlanSeeds(scanLeft, step, _openSamples.AsSpan(0, sampleCount),
            liveGrassXs, spacing, MaxSeedsPerScan, plannedSeeds);
        int seeded = 0;
        for (int i = 0; i < planned; i++)
        {
            float x = plannedSeeds[i];
            float left = x + spacing * 0.25f;
            float right = x + spacing * 0.75f;
            if (!world.IsRangeWithinBounds(left, right)
                || world.GetForestForPosition(x) != null || world.GetForestForPosition(x + spacing) != null
                || OverlapArea(left, right, grassY, filter) != 0)
                continue;

            // Pool.Spawn applies the biome swap and syncs the spawn. Grass.OnEnable registers it with World.
            var grass = Pool.Spawn<Grass>(grassPrefab, new Vector3(x, grassY, grassZ), Quaternion.identity, layer, true);
            if (Il2CppFastRead.IsLive(grass)) seeded++;
        }
        if (seeded > 0)
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo($"[BarrenGrassReseed] Seeded {seeded} grass patch(es).");
    }

    private static float ReadWorldBoundsMargin()
    {
        try { return World.WorldBoundsMargin; }
        catch (Exception error)
        {
            LogOnce(nameof(ReadWorldBoundsMargin), error.Message);
            return DefaultWorldBoundsMargin;
        }
    }

    private static bool TryCollectLiveGrass(World world, out float grassY, out float grassZ)
    {
        LiveGrassXs.Clear();
        grassY = 1f;
        grassZ = 0f;
        var members = world._grass;
        if (members == null) return true;

        var grassSet = members.TryCast<Il2CppSystem.Collections.Generic.HashSet<Grass>>();
        if (grassSet == null)
        {
            LogOnce(nameof(TryCollectLiveGrass), "World._grass is not a HashSet<Grass>. Skipping reseed.");
            return false;
        }

        foreach (var grass in grassSet)
        {
            if (!Il2CppFastRead.IsLive(grass) || !Il2CppFastRead.ComponentActiveInHierarchy(grass)) continue;
            var position = Il2CppFastRead.ComponentPosition(grass);
            if (!float.IsFinite(position.x)) continue;
            if (LiveGrassXs.Count == 0)
            {
                if (!float.IsFinite(position.y) || !float.IsFinite(position.z)) return false;
                grassY = position.y;
                grassZ = position.z;
            }
            LiveGrassXs.Add(position.x);
        }
        return true;
    }

    private static void CollectForestIntervals(World world)
    {
        ForestIntervals.Clear();
        var forests = world.forests;
        if (forests == null) return;
        int count = forests.Count;
        for (int i = 0; i < count; i++)
        {
            var forest = forests[i];
            if (!Il2CppFastRead.IsLive(forest)) continue;
            var region = forest.GetRegion();
            if (float.IsFinite(region.width) && region.width > 0f
                && float.IsFinite(region.xMin) && float.IsFinite(region.xMax))
                ForestIntervals.Add((region.xMin, region.xMax));
        }
    }

    private static int OverlapArea(float x0, float x1, float grassY, ContactFilter2D filter)
        => Physics2D.OverlapArea(new Vector2(x0, grassY), new Vector2(x1, grassY + 1f), filter, _overlapBuffer);

    private static bool IsOpenSample(float x0, float x1, float grassY, ContactFilter2D filter)
    {
        int hits = OverlapArea(x0, x1, grassY, filter);
        if (hits < 0 || hits >= _overlapBuffer.Length) return false;

        for (int i = 0; i < hits; i++)
            if (!IsGrassCollider(_overlapBuffer[i])) return false;
        return true;
    }

    private static bool IsGrassCollider(Collider2D hit)
    {
        if (!Il2CppFastRead.IsLive(hit)) return false;
        var transform = hit.transform;
        if (!Il2CppFastRead.IsLive(transform)) return false;
        var parent = transform.parent;
        return (Il2CppFastRead.IsLive(parent) && Il2CppFastRead.IsLive(parent.GetComponent<Grass>()))
            || Il2CppFastRead.IsLive(hit.GetComponent<Grass>());
    }

    private static void LogOnce(string operation, string message)
    {
        try
        {
            if (LoggedWarnings.Add(operation))
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[BarrenGrassReseed] {operation}: {message}");
        }
        catch (Exception) { }
    }
}
#endif
