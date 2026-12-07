using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;

namespace KingdomEnhancedMod;

/// <summary>
/// Snapshots scoring inputs and searches nearby carriers before native pickup checks. Uses a private
/// transposed JobAssigner for multi-tool assignments with at most one row per carrier.
/// </summary>
[HarmonyPatch(typeof(DroppableRegistrar), nameof(DroppableRegistrar.ReassignClaimers))]
internal static class PatchPerformance_ToolAssignment
{
    private static readonly HashSet<IntPtr> LoggedRegistrars = new();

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
            if (!TrySnapshotRegistrar(__instance, out var carriers, out var droppables))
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
                out var assignment))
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

                candidate = new ToolAssignmentPolicy.Candidate(transform.position.x, ToolAssignmentPolicy.IsGlobalRange(tag));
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
                wallExempt = checkWallExemption && transform.TryGetComponent<JavelinThrower>(out _);
#endif
                snapshot = new ToolAssignmentPolicy.Carrier(
                    transform.position.x, carrier.ToolSpotRange, carrier.StateChangePenalty, wallExempt);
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
        }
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

        var enemyXs = new List<float>();
        foreach (var enemy in enemies)
        {
            var transform = enemy != null ? enemy.transform : null;
            if (transform == null)
                return false;
            if (Enemy.IsActiveThreat(enemy))
                enemyXs.Add(transform.position.x);
        }

        var portalXs = new List<float>();
        foreach (var portal in portals)
        {
            var transform = portal != null ? portal.transform : null;
            if (transform == null)
                return false;
            portalXs.Add(transform.position.x);
        }

        var spawnerXs = new List<float>();
        foreach (var spawner in spawners)
        {
            var transform = spawner != null ? spawner.transform : null;
            if (transform == null)
                return false;
            if (EnemyWaveSpawner.IsActiveThreat(spawner))
                spawnerXs.Add(transform.position.x);
        }

        dangers = new ToolAssignmentPolicy.Dangers(
            new ToolAssignmentPolicy.DangerAxis(enemyXs.ToArray()),
            new ToolAssignmentPolicy.DangerAxis(portalXs.ToArray()),
            new ToolAssignmentPolicy.DangerAxis(spawnerXs.ToArray()));
        return true;
    }

    private static bool TrySnapshotRegistrar(
        DroppableRegistrar registrar,
        out IDroppableCarrier[] carriers,
        out Droppable[] droppables)
    {
        carriers = null;
        droppables = null;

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

            for (int i = 0; i < carrierCount; i++)
            {
                IDroppableCarrier carrier = registrar._registeredCarriers[i];
                if (carrier == null || carrier.Pointer == IntPtr.Zero)
                    return false;
                carriers[i] = carrier;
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
            return false;
        }
    }

    private static int[] Solve(int eligibleCount, int carrierCount, Func<int, int, int> cost)
    {
        _solver ??= new JobAssigner();
        _reverseCostDelegate ??= (JobAssigner.ComputeCost)(Func<int, int, int>)ReverseCost;
        _reverseCost = cost;
        try
        {
            var assignments = _solver.Compute(eligibleCount, carrierCount, _reverseCostDelegate);
            if (assignments == null || assignments.Length != eligibleCount)
                return null;

            var result = new int[eligibleCount];
            for (int i = 0; i < result.Length; i++)
                result[i] = assignments[i];
            return result;
        }
        finally
        {
            _reverseCost = null;
        }
    }

    private static int ReverseCost(int toolRow, int carrierIndex)
        => _reverseCost?.Invoke(toolRow, carrierIndex) ?? int.MaxValue;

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
        if (!LoggedRegistrars.Add(registrarPointer))
            return;

        double elapsedMilliseconds = elapsedTicks * 1000d / Stopwatch.Frequency;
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
