using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// Snapshots scoring inputs and searches nearby carriers before native pickup checks. Uses a private
/// JobAssigner for multi-tool assignments with the smaller side as rows.
/// </summary>
[HarmonyPatch(typeof(DroppableRegistrar), nameof(DroppableRegistrar.ReassignClaimers))]
internal static class PatchPerformance_ToolAssignment
{
    private static readonly Dictionary<IntPtr, int> RegistrarSlowPassCounts = new();
    private static readonly List<float> EnemyXs = new();
    private static readonly List<float> PortalXs = new();
    private static readonly List<float> SpawnerXs = new();

#if !MONO
    private static readonly IntPtr ArcherClass = ResolveNativeClass<Archer>();
    private static readonly IntPtr WorkerClass = ResolveNativeClass<Worker>();
    private static readonly IntPtr KnightClass = ResolveNativeClass<Knight>();
    private static readonly IntPtr BerserkerClass = ResolveNativeClass<Berserker>();
    private static readonly IntPtr PeasantClass = ResolveNativeClass<Peasant>();
    private static readonly IntPtr WarriorPeasantClass = ResolveNativeClass<WarriorPeasant>();
#if KTC_GAME_248 || KTC_GAME_250
    private static readonly IntPtr FarmerClass = ResolveNativeClass<Farmer>();
    private static readonly IntPtr JavelinThrowerClass = ResolveNativeClass<JavelinThrower>();
#endif

    private static IntPtr ResolveNativeClass<T>()
    {
        IntPtr ptr = Il2CppClassPointerStore<T>.NativeClassPtr;
        if (ptr == IntPtr.Zero)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
            ptr = Il2CppClassPointerStore<T>.NativeClassPtr;
        }
        return ptr;
    }

#endif
    private static JobAssigner _solver;
    private static JobAssigner.ComputeCost _reverseCostDelegate;
    private static Func<int, int, int> _reverseCost;
    private static bool _insideReplacement;
    private static IntPtr _lastRegistrarPointer;
    private static bool _failureLogged;

    [HarmonyPrefix]
    private static bool Prefix(DroppableRegistrar __instance)
    {
        if (ModConfig.Enabled?.Value != true)
            return true;

        // Native host logic owns assignment. A client that unexpectedly reaches
        // this wrapper must never mutate claims locally.
        if (!NetworkBigBoss.HasWorldAuth)
            return false;

        if (_insideReplacement)
            return true;

        long startTimestamp = Stopwatch.GetTimestamp();
        bool applicationStarted = false;
        _insideReplacement = true;

        try
        {
            if (!TrySnapshotRegistrar(__instance, out var carriers, out var droppables, out var carrierKinds))
                return true;

            IntPtr registrarPointer = __instance.Pointer;
            if (_lastRegistrarPointer != registrarPointer)
            {
                _lastRegistrarPointer = registrarPointer;
                _failureLogged = false;
            }

            Kingdom kingdom = null;
            if (!ToolAssignmentPolicy.TryAssign(
                carriers.Length,
                droppables.Length,
                ReadDroppable,
                ReadDangers,
                x => kingdom.IsWithinWalls(x),
                ReadCarrier,
                (c, d) => carriers[c].CanPickupDroppable(droppables[d]),
                (c, d) => carriers[c].IsTargetingDroppable(droppables[d]),
                __instance.CalculateCarrierScore,
                Solve,
                out var assignment,
                carrierKinds))
                return NetworkBigBoss.HasWorldAuth;

            var desired = new Droppable[carriers.Length];
            for (int i = 0; i < desired.Length; i++)
                if (assignment.Targets[i] >= 0)
                    desired[i] = droppables[assignment.Targets[i]];

            // Revalidate the native list order and world identity before writing any claims.
            if (!StillMatchesSnapshot(__instance, carriers, droppables))
                return NetworkBigBoss.HasWorldAuth;

            applicationStarted = true;
            ApplyDesiredTargets(carriers, desired);

            LogReplacementOnce(
                registrarPointer,
                carriers.Length,
                droppables.Length,
                assignment,
                Stopwatch.GetTimestamp() - startTimestamp);
            return false;

            bool ReadDroppable(int index, out ToolAssignmentPolicy.Candidate? candidate)
            {
                candidate = null;
                Droppable drop = droppables[index];
                bool fake = drop._fake;
                string tag = fake ? null : drop.tag;
                if (ToolAssignmentPolicy.IsExcluded(fake, tag))
                    return true;

                var transform = drop.transform;
                if (transform == null)
                    return false;

                candidate = new ToolAssignmentPolicy.Candidate(PositionX(transform), ToolAssignmentPolicy.IsGlobalRange(tag), false, tag);
                return true;
            }

            bool ReadDangers(out ToolAssignmentPolicy.Dangers dangers, out bool kingdomSafe)
            {
                Managers managers = Managers.Inst;
                kingdom = managers != null ? managers.kingdom : null;
                kingdomSafe = false;
                if (!TrySnapshotDangers(managers, kingdom, out dangers))
                    return false;

                kingdomSafe = kingdom.isSafe;
                return true;
            }

            bool ReadCarrier(int index, bool checkWallExemption, out ToolAssignmentPolicy.Carrier snapshot)
            {
                snapshot = default;
                IDroppableCarrier carrier = carriers[index];
                var transform = carrier.CarrierTransform;
                if (transform == null)
                    return false;

                bool wallExempt = false;
#if KTC_GAME_248 || KTC_GAME_250
                CarrierKind kind = carrierKinds[index];
                wallExempt = checkWallExemption && (kind == CarrierKind.JavelinThrower
                    || (kind == CarrierKind.Unknown && transform.TryGetComponent<JavelinThrower>(out _)));
#endif
                snapshot = new ToolAssignmentPolicy.Carrier(
                    PositionX(transform), carrier.ToolSpotRange, carrier.StateChangePenalty, wallExempt);
                return true;
            }
        }
        catch (Exception exception)
        {
            LogFailureOnce(exception, applicationStarted);

            // The authoritative registrar can rebuild every claim if application failed partway.
            return NetworkBigBoss.HasWorldAuth;
        }
        finally
        {
            _insideReplacement = false;
#if !ANDROID && BIE
            PatchDiag_FrameWatch.RecordPeriodic("tool-assignment", startTimestamp);
#endif
        }
    }

    private static float PositionX(Transform transform)
    {
#if IL2CPP
        return Il2CppFastRead.Position(transform).x;
#else
        return transform.position.x;
#endif
    }

    private static bool TrySnapshotDangers(Managers managers, Kingdom kingdom, out ToolAssignmentPolicy.Dangers dangers)
    {
        dangers = default;
        if (managers == null || kingdom == null)
            return false;

        var enemyManager = managers.enemies;
        var enemies = enemyManager != null ? enemyManager._enemies : null;
        var portals = kingdom._portals;
        var spawners = kingdom._enemyWaveSpawners;
        if (enemies == null || portals == null || spawners == null)
            return false;

        EnemyXs.Clear();
        PortalXs.Clear();
        SpawnerXs.Clear();

        // Enemies and portals are native hash sets. Copy to indexable arrays
        // so their IL2CPP enumerators never enter this scan.
        int enemyCount = enemies.Count;
        var enemySnapshot = enemyCount == 0 ? null : new Il2CppReferenceArray<Enemy>(enemyCount);
        if (enemySnapshot != null)
            enemies.CopyTo(enemySnapshot, 0);
        for (int i = 0; i < enemyCount; i++)
        {
            var enemy = enemySnapshot[i];
            var transform = enemy != null ? enemy.transform : null;
            if (transform == null)
                return false;
            if (Enemy.IsActiveThreat(enemy))
                EnemyXs.Add(PositionX(transform));
        }

        int portalCount = portals.Count;
        var portalSnapshot = portalCount == 0 ? null : new Il2CppReferenceArray<Portal>(portalCount);
        if (portalSnapshot != null)
            portals.CopyTo(portalSnapshot, 0);
        for (int i = 0; i < portalCount; i++)
        {
            var portal = portalSnapshot[i];
            var transform = portal != null ? portal.transform : null;
            if (transform == null)
                return false;
            PortalXs.Add(PositionX(transform));
        }

        for (int i = 0, n = spawners.Count; i < n; i++)
        {
            var spawner = spawners[i];
            var transform = spawner != null ? spawner.transform : null;
            if (transform == null)
                return false;
            if (EnemyWaveSpawner.IsActiveThreat(spawner))
                SpawnerXs.Add(PositionX(transform));
        }

        dangers = new ToolAssignmentPolicy.Dangers(
            new ToolAssignmentPolicy.DangerAxis(EnemyXs.ToArray()),
            new ToolAssignmentPolicy.DangerAxis(PortalXs.ToArray()),
            new ToolAssignmentPolicy.DangerAxis(SpawnerXs.ToArray()),
            SnapshotDangerWalls(kingdom));
        return true;
    }

    private static ToolAssignmentPolicy.DangerWalls SnapshotDangerWalls(Kingdom kingdom)
    {
        if (kingdom.border == null)
            return default;

        float leftBorder = Il2CppFastRead.BankBorderSide(kingdom, Side.Left);
        float rightBorder = Il2CppFastRead.BankBorderSide(kingdom, Side.Right);
        if (!float.IsFinite(leftBorder) || !float.IsFinite(rightBorder))
            return default;

        var outerWalls = kingdom.outerWall;
        return new ToolAssignmentPolicy.DangerWalls(
            ReadIntactWallX(outerWalls != null ? outerWalls[Side.Left] : null),
            ReadIntactWallX(outerWalls != null ? outerWalls[Side.Right] : null),
            leftBorder, rightBorder);

        static float? ReadIntactWallX(GameObject wallGo)
        {
            if (!Il2CppFastRead.IsLive(wallGo) || !Il2CppFastRead.ActiveInHierarchy(wallGo))
                return null;

            Wall wall = wallGo.GetComponent<Wall>();
            // The outer wall reference can outlive its intact state.
            if (!Il2CppFastRead.IsLive(wall) || !wall.isIntact)
                return null;

            Transform transform = wallGo.transform;
            if (!Il2CppFastRead.IsLive(transform))
                return null;

            float x = Il2CppFastRead.Position(transform).x;
            return float.IsFinite(x) ? x : null;
        }
    }

#if MONO
    private static CarrierKind ClassifyCarrier(IDroppableCarrier carrier) => carrier.GetType().Name switch
    {
        nameof(Archer) => CarrierKind.Archer,
        nameof(Worker) => CarrierKind.Worker,
        nameof(Knight) => CarrierKind.Knight,
        nameof(Berserker) => CarrierKind.Berserker,
        nameof(Peasant) or nameof(WarriorPeasant) => CarrierKind.Peasant,
        nameof(Farmer) => CarrierKind.Farmer,
        nameof(JavelinThrower) => CarrierKind.JavelinThrower,
        _ => CarrierKind.Unknown
    };
#else
    private static CarrierKind ClassifyCarrier(IntPtr pointer)
    {
        IntPtr nativeClass = IL2CPP.il2cpp_object_get_class(pointer);
        if (nativeClass == IntPtr.Zero) return CarrierKind.Unknown;
        if (nativeClass == ArcherClass) return CarrierKind.Archer;
        if (nativeClass == WorkerClass) return CarrierKind.Worker;
        if (nativeClass == KnightClass) return CarrierKind.Knight;
        if (nativeClass == BerserkerClass) return CarrierKind.Berserker;
        if (nativeClass == PeasantClass || nativeClass == WarriorPeasantClass) return CarrierKind.Peasant;
#if KTC_GAME_248 || KTC_GAME_250
        if (nativeClass == FarmerClass) return CarrierKind.Farmer;
        if (nativeClass == JavelinThrowerClass) return CarrierKind.JavelinThrower;
#endif
        return CarrierKind.Unknown;
    }
#endif

    private static bool TrySnapshotRegistrar(
        DroppableRegistrar registrar,
        out IDroppableCarrier[] carriers,
        out Droppable[] droppables,
        out CarrierKind[] carrierKinds)
    {
        carriers = null;
        droppables = null;
        carrierKinds = null;

        try
        {
            Managers managers = Managers.Inst;
            if (registrar == null || registrar.Pointer == IntPtr.Zero
                || registrar.gameObject == null || !registrar.gameObject.activeInHierarchy
                || managers == null || managers.dropManager == null
                || managers.dropManager.Pointer != registrar.Pointer
                || managers.kingdom == null
                || registrar._registeredCarriers == null
                || registrar._droppedItemList == null)
                return false;

            int carrierCount = registrar._registeredCarriers.Count;
            if (!ToolAssignmentPolicy.ShouldReplace(carrierCount))
                return false;

            int droppableCount = registrar._droppedItemList.Count;
            carriers = new IDroppableCarrier[carrierCount];
            droppables = new Droppable[droppableCount];
            carrierKinds = new CarrierKind[carrierCount];

            for (int i = 0; i < carrierCount; i++)
            {
                IDroppableCarrier carrier = registrar._registeredCarriers[i];
                IntPtr pointer = carrier?.Pointer ?? IntPtr.Zero;
                if (pointer == IntPtr.Zero)
                    return false;
                carriers[i] = carrier;
#if MONO
                carrierKinds[i] = ClassifyCarrier(carrier);
#else
                carrierKinds[i] = ClassifyCarrier(pointer);
#endif
            }

            for (int i = 0; i < droppableCount; i++)
            {
                Droppable droppable = registrar._droppedItemList[i];
                if (droppable == null || droppable.Pointer == IntPtr.Zero)
                    return false;
                droppables[i] = droppable;
            }

            return true;
        }
        catch
        {
            carriers = null;
            droppables = null;
            carrierKinds = null;
            return false;
        }
    }

    private static int[] Solve(int rows, int columns, Func<int, int, int> cost)
    {
        _solver ??= new JobAssigner();
#if MONO
        _reverseCostDelegate ??= ReverseCost;
#else
        _reverseCostDelegate ??= (JobAssigner.ComputeCost)(Func<int, int, int>)ReverseCost;
#endif
        _reverseCost = cost;
        try
        {
            var assignments = _solver.Compute(rows, columns, _reverseCostDelegate);
            if (assignments == null || assignments.Length != rows)
                return null;

            var result = new int[rows];
            for (int i = 0; i < result.Length; i++)
                result[i] = assignments[i];
            return result;
        }
        finally
        {
            _reverseCost = null;
        }
    }

    private static int ReverseCost(int row, int column)
        => _reverseCost?.Invoke(row, column) ?? int.MaxValue;

    private static bool StillMatchesSnapshot(
        DroppableRegistrar registrar,
        IDroppableCarrier[] carriers,
        Droppable[] droppables)
    {
        if (!NetworkBigBoss.HasWorldAuth)
            return false;

        Managers managers = Managers.Inst;
        if (managers == null || managers.dropManager == null
            || managers.dropManager.Pointer != registrar.Pointer
            || managers.kingdom == null
            || registrar.gameObject == null || !registrar.gameObject.activeInHierarchy
            || registrar._registeredCarriers == null
            || registrar._registeredCarriers.Count != carriers.Length
            || registrar._droppedItemList == null
            || registrar._droppedItemList.Count != droppables.Length)
            return false;

        for (int i = 0; i < carriers.Length; i++)
        {
            IDroppableCarrier current = registrar._registeredCarriers[i];
            if (current == null || current.Pointer != carriers[i].Pointer)
                return false;
        }

        for (int i = 0; i < droppables.Length; i++)
        {
            Droppable current = registrar._droppedItemList[i];
            if (current == null || current.Pointer != droppables[i].Pointer)
                return false;
        }

        return true;
    }

    private static void ApplyDesiredTargets(
        IDroppableCarrier[] carriers,
        Droppable[] desired)
    {
        // Release all changed/stale targets first. For a null desired target the
        // interface has no getter, so explicitly clearing is the safe native path.
        for (int i = 0; i < carriers.Length; i++)
        {
            Droppable target = desired[i];
            if (target == null || !carriers[i].IsTargetingDroppable(target))
                carriers[i].SetDroppableTarget(null);
        }

        // Reassert every desired claim, including unchanged targets. This repairs
        // stale duplicate-claimer states that may have been cleared above.
        for (int i = 0; i < carriers.Length; i++)
        {
            if (desired[i] != null)
                carriers[i].SetDroppableTarget(desired[i]);
        }
    }

    private static void LogReplacementOnce(
        IntPtr registrarPointer,
        int carriers,
        int rawDroppables,
        ToolAssignmentPolicy.Assignment assignment,
        long elapsedTicks)
    {
        double elapsedMilliseconds = elapsedTicks * 1000d / Stopwatch.Frequency;
        if (!RegistrarSlowPassCounts.TryAdd(registrarPointer, 0))
        {
            if (elapsedMilliseconds >= 5.0 && RegistrarSlowPassCounts[registrarPointer] < 3)
            {
                RegistrarSlowPassCounts[registrarPointer]++;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                    "[ToolAssignment] slow warm pass: carriers=" + carriers
                    + " rawDroppables=" + rawDroppables
                    + " eligibleDroppables=" + assignment.EligibleCount
                    + " canPickupCalls=" + assignment.CanPickupCalls
                    + " elapsed=" + elapsedMilliseconds.ToString("F3") + "ms");
            }
            return;
        }

        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
            "[ToolAssignment] sparse replacement active: carriers=" + carriers
            + " rawDroppables=" + rawDroppables
            + " candidateDroppables=" + assignment.CandidateCount
            + " eligibleDroppables=" + assignment.EligibleCount
            + " canPickupCalls=" + assignment.CanPickupCalls
            + " fallbackScoreCalls=" + assignment.FallbackScoreCalls
            + " dangers=" + assignment.DangerCount
            + " elapsed=" + elapsedMilliseconds.ToString("F3") + "ms");
    }

    private static void LogFailureOnce(Exception exception, bool applicationStarted)
    {
        if (_failureLogged)
            return;

        _failureLogged = true;
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
            "[ToolAssignment] sparse replacement failed "
            + (applicationStarted ? "during target application" : "before target application")
            + "; original assignment will run: "
            + exception.GetType().Name + ": " + exception.Message);
    }
}
