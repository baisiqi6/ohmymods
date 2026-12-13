#if (IL2CPP || MONO) && (BIE || ANDROID)
using System;
using System.Collections.Generic;
#if ANDROID
using Il2CppCoatsink.Common;
#else
using Coatsink.Common;
#endif
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

[HarmonyPatch]
internal static class PatchRoles_WorkerSpeedCombat
{
    private sealed class TrackedWorkerSpeed(Worker worker)
    {
        internal readonly Worker Worker = worker;
        internal DualSpeedBaseline Baseline;
    }

    private sealed class TrackedPeasantSpeed(Peasant peasant)
    {
        internal readonly Peasant Peasant = peasant;
        internal DualSpeedBaseline Baseline;
    }

    private sealed class NorseWorker(Worker worker)
    {
        internal readonly Worker Worker = worker;
        internal readonly IntPtr Pointer = worker.Pointer;
        internal Animator Animator = worker._animator;
        internal NpcShieldUser ShieldUser = worker.npcShieldUser;
        internal Transform ShieldTransform;
        internal GameObject ShieldGo;
        internal Haglet Behaviour;
        internal MeleeReachBaseline Reach;
        internal bool SoloGuardOwned;
    }

    private static readonly Dictionary<IntPtr, TrackedWorkerSpeed> _workerSpeeds = new();
    private static readonly Dictionary<IntPtr, TrackedPeasantSpeed> _peasantSpeeds = new();
    private static readonly List<NorseWorker> _norseWorkers = new();
    private static readonly Dictionary<IntPtr, int> _norseIndex = new();
    private static readonly List<IntPtr> _deadKeys = new();
    private static readonly HashSet<string> _loggedErrors = new();

    private static bool IsModEnabled() => ModConfig.Enabled != null && ModConfig.Enabled.Value;
    private static bool IsWorkerSpeedEnabled() => ModConfig.NonNorseWorkerSpeedEnabled != null && ModConfig.NonNorseWorkerSpeedEnabled.Value;
    private static bool IsPeasantSpeedEnabled() => ModConfig.NorsePeasantSpeedEnabled != null && ModConfig.NorsePeasantSpeedEnabled.Value;
    // Lifecycle hooks may run before a UNetRouter attaches; hot paths use the zero-alloc cached network stamp.
    private static bool HasAuthority() => Il2CppFastRead.HasWorldAuth() && !ProgramDirector.IsClient;
    private static bool HasAuthorityHotPath() => Il2CppFastRead.HasWorldAuth() && (Il2CppFastRead.NetworkSource().Flags & 2) == 0;

    private static NpcShieldUser ResolveShieldUser(Worker worker)
    {
        var user = worker.npcShieldUser;
        return Il2CppFastRead.IsLive(user) ? user : worker.GetComponent<NpcShieldUser>();
    }

    private static void LogOnce(string where, Exception error)
    {
        if (!_loggedErrors.Add(where)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[WorkerSpeedCombat] {where}: {error.Message}"); }
        catch { }
    }

    [HarmonyPatch(typeof(Worker), nameof(Worker.OnEnable))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void WorkerEnabled(Worker __instance)
    {
        try
        {
            if (!Il2CppFastRead.IsLive(__instance)) return;
            IntPtr pointer = __instance.Pointer;
            bool enabled = IsModEnabled() && HasAuthority();
            if (WorkerSpeedCombatPolicy.ClassifyWorker(__instance.gameObject.name, __instance.canAttack) == WorkerKind.NonNorse)
            {
                if (!_workerSpeeds.TryGetValue(pointer, out var speed))
                    _workerSpeeds.Add(pointer, speed = new TrackedWorkerSpeed(__instance));
                ReconcileWorkerSpeed(speed, enabled && IsWorkerSpeedEnabled());
                return;
            }

            if (!_norseIndex.TryGetValue(pointer, out int index))
            {
                if (enabled) __instance.nextAttackTime = 0f;
                index = _norseWorkers.Count;
                _norseIndex.Add(pointer, index);
                var tracked = new NorseWorker(__instance) { ShieldUser = ResolveShieldUser(__instance) };
                _norseWorkers.Add(tracked);
            }
            bool inFormation = Il2CppFastRead.IsLive(__instance.currentFormation);
            ReconcileMeleeReach(_norseWorkers[index], enabled && !inFormation);
        }
        catch (Exception e) { LogOnce("Worker.OnEnable", e); }
    }

    [HarmonyPatch(typeof(Worker), nameof(Worker.TryRecruit))]
    [HarmonyPostfix]
    private static void WorkerJoinedFormation(Worker __instance, bool __result)
    {
        if (!__result) return;
        try
        {
            if (!Il2CppFastRead.IsLive(__instance)) return;
            if (!_norseIndex.TryGetValue(__instance.Pointer, out int index)) return;
            var entry = _norseWorkers[index];
            // Native shield-wall formation owns APShieldWall and native melee dimensions.
            entry.SoloGuardOwned = false;
            ReconcileMeleeReach(entry, false);
        }
        catch (Exception e) { LogOnce("Worker.TryRecruit", e); }
    }

    [HarmonyPatch(typeof(Worker), nameof(Worker.OnLeaveFormation))]
    [HarmonyPostfix]
    private static void WorkerLeftFormation(Worker __instance)
    {
        try
        {
            if (!Il2CppFastRead.IsLive(__instance)) return;
            if (!_norseIndex.TryGetValue(__instance.Pointer, out int index)) return;
            var entry = _norseWorkers[index];
            entry.SoloGuardOwned = false;
            bool inFormation = Il2CppFastRead.IsLive(__instance.currentFormation);
            ReconcileMeleeReach(entry, IsModEnabled() && HasAuthority() && !inFormation);
        }
        catch (Exception e) { LogOnce("Worker.OnLeaveFormation", e); }
    }

    [HarmonyPatch(typeof(Worker), nameof(Worker.OnDisable))]
    [HarmonyPostfix]
    private static void WorkerDisabled(Worker __instance)
    {
        try
        {
            if (__instance is null) return;
            IntPtr pointer = __instance.Pointer;
            bool live = Il2CppFastRead.IsLive(__instance);
            if (_workerSpeeds.Remove(pointer, out var speed) && live) ReconcileWorkerSpeed(speed, false);
            if (!_norseIndex.TryGetValue(pointer, out int index)) return;

            if (live) RestoreNorseWorker(_norseWorkers[index]);
            RemoveNorseWorkerAt(index);
        }
        catch (Exception e) { LogOnce("Worker.OnDisable", e); }
    }

    [HarmonyPatch(typeof(Worker), nameof(Worker.OnDestroy))]
    [HarmonyPostfix]
    private static void WorkerDestroyed(Worker __instance)
    {
        try
        {
            if (__instance is null) return;
            IntPtr pointer = __instance.Pointer;
            _workerSpeeds.Remove(pointer);
            if (_norseIndex.TryGetValue(pointer, out int index)) RemoveNorseWorkerAt(index);
        }
        catch (Exception e) { LogOnce("Worker.OnDestroy", e); }
    }

    [HarmonyPatch(typeof(Worker), nameof(Worker.HandleAuthorityChange))]
    [HarmonyPostfix]
    private static void WorkerAuthorityChanged(Worker __instance, bool __0)
    {
        try
        {
            if (!Il2CppFastRead.IsLive(__instance)) return;
            IntPtr pointer = __instance.Pointer;
            bool hasAuthority = __0 && HasAuthority();
            bool enabled = IsModEnabled() && hasAuthority;
            if (_workerSpeeds.TryGetValue(pointer, out var speed))
                ReconcileWorkerSpeed(speed, enabled && IsWorkerSpeedEnabled());
            if (!_norseIndex.TryGetValue(pointer, out int index)) return;

            var entry = _norseWorkers[index];
            bool inFormation = Il2CppFastRead.IsLive(__instance.currentFormation);
            ReconcileMeleeReach(entry, enabled && !inFormation);
            ReconcileSoloGuard(entry, enabled, hasAuthority, inFormation, enabled ? Il2CppFastRead.TimeNow() : 0f);
        }
        catch (Exception e) { LogOnce("Worker.HandleAuthorityChange", e); }
    }

    [HarmonyPatch(typeof(Peasant), nameof(Peasant.OnEnable))]
    [HarmonyPostfix]
    private static void PeasantEnabled(Peasant __instance) => TrackPeasant(__instance);

    [HarmonyPatch(typeof(WarriorPeasant), nameof(WarriorPeasant.OnEnable))]
    [HarmonyPostfix]
    private static void WarriorPeasantEnabled(WarriorPeasant __instance) => TrackPeasant(__instance);

    private static void TrackPeasant(Peasant peasant)
    {
        try
        {
            if (!Il2CppFastRead.IsLive(peasant)) return;
            IntPtr pointer = peasant.Pointer;
            if (!_peasantSpeeds.TryGetValue(pointer, out var entry))
            {
                if (!WorkerSpeedCombatPolicy.IsNorseSpearPeasant(peasant.gameObject.name,
                        peasant.TryCast<WarriorPeasant>() != null)) return;
                _peasantSpeeds.Add(pointer, entry = new TrackedPeasantSpeed(peasant));
            }
            ReconcilePeasantSpeed(entry, IsModEnabled() && IsPeasantSpeedEnabled() && HasAuthority());
        }
        catch (Exception e) { LogOnce("Peasant.OnEnable", e); }
    }

    [HarmonyPatch(typeof(Peasant), nameof(Peasant.OnDisable))]
    [HarmonyPostfix]
    private static void PeasantDisabled(Peasant __instance) => UntrackPeasant(__instance);

    [HarmonyPatch(typeof(WarriorPeasant), nameof(WarriorPeasant.OnDisable))]
    [HarmonyPostfix]
    private static void WarriorPeasantDisabled(WarriorPeasant __instance) => UntrackPeasant(__instance);

    private static void UntrackPeasant(Peasant peasant)
    {
        try
        {
            if (peasant is null) return;
            if (_peasantSpeeds.Remove(peasant.Pointer, out var entry) && Il2CppFastRead.IsLive(peasant))
                ReconcilePeasantSpeed(entry, false);
        }
        catch (Exception e) { LogOnce("Peasant.OnDisable", e); }
    }

    [HarmonyPatch(typeof(Peasant), nameof(Peasant.OnDestroy))]
    [HarmonyPostfix]
    private static void PeasantDestroyed(Peasant __instance)
    {
        try
        {
            if (__instance is not null) _peasantSpeeds.Remove(__instance.Pointer);
        }
        catch (Exception e) { LogOnce("Peasant.OnDestroy", e); }
    }

    [HarmonyPatch(typeof(Peasant), nameof(Peasant.HandleAuthorityChange))]
    [HarmonyPostfix]
    private static void PeasantAuthorityChanged(Peasant __instance, bool __0)
    {
        try
        {
            if (!Il2CppFastRead.IsLive(__instance)) return;
            if (_peasantSpeeds.TryGetValue(__instance.Pointer, out var entry))
                ReconcilePeasantSpeed(entry, __0 && IsModEnabled() && IsPeasantSpeedEnabled() && HasAuthority());
        }
        catch (Exception e) { LogOnce("Peasant.HandleAuthorityChange", e); }
    }

    [HarmonyPatch(typeof(Kingdom), "OnDisable")]
    [HarmonyPrefix]
    private static void KingdomDisabling()
    {
        try
        {
            // Release live claims before discarding the registry, regardless of island teardown order.
            RefreshWorkerSpeeds(false);
            RefreshPeasantSpeeds(false);
            foreach (var entry in _norseWorkers)
                if (Il2CppFastRead.IsLive(entry.Worker)) RestoreNorseWorker(entry);
        }
        catch (Exception e) { LogOnce("Kingdom.OnDisable", e); }
        finally
        {
            _workerSpeeds.Clear();
            _peasantSpeeds.Clear();
            _norseWorkers.Clear();
            _norseIndex.Clear();
        }
    }

    internal static void OnWorkerSpeedSettingChanged(object sender, EventArgs args) => RefreshAllWorkerSpeeds();
    internal static void OnPeasantSpeedSettingChanged(object sender, EventArgs args) => RefreshAllPeasantSpeeds();
    internal static void OnModEnabledChanged(object sender, EventArgs args) => OnModEnabledChanged();

    internal static void RefreshAllWorkerSpeeds()
    {
        try { RefreshWorkerSpeeds(IsModEnabled() && IsWorkerSpeedEnabled() && HasAuthority()); }
        catch (Exception e) { LogOnce("RefreshAllWorkerSpeeds", e); }
    }

    internal static void RefreshAllPeasantSpeeds()
    {
        try { RefreshPeasantSpeeds(IsModEnabled() && IsPeasantSpeedEnabled() && HasAuthority()); }
        catch (Exception e) { LogOnce("RefreshAllPeasantSpeeds", e); }
    }

    internal static void OnModEnabledChanged()
    {
        try
        {
            bool hasAuthority = HasAuthority();
            bool enabled = IsModEnabled() && hasAuthority;
            RefreshWorkerSpeeds(enabled && IsWorkerSpeedEnabled());
            RefreshPeasantSpeeds(enabled && IsPeasantSpeedEnabled());
            for (int i = _norseWorkers.Count - 1; i >= 0; i--)
            {
                var entry = _norseWorkers[i];
                if (!Il2CppFastRead.IsLive(entry.Worker))
                {
                    RemoveNorseWorkerAt(i);
                    continue;
                }
                bool inFormation = Il2CppFastRead.IsLive(entry.Worker.currentFormation);
                ReconcileMeleeReach(entry, enabled && !inFormation);
                if (!enabled) ReconcileSoloGuard(entry, false, hasAuthority, inFormation, 0f);
            }
        }
        catch (Exception e) { LogOnce("OnModEnabledChanged", e); }
    }

    private static void RefreshWorkerSpeeds(bool boost)
    {
        _deadKeys.Clear();
        foreach (var pair in _workerSpeeds)
        {
            if (Il2CppFastRead.IsLive(pair.Value.Worker)) ReconcileWorkerSpeed(pair.Value, boost);
            else _deadKeys.Add(pair.Key);
        }
        for (int i = 0; i < _deadKeys.Count; i++) _workerSpeeds.Remove(_deadKeys[i]);
        _deadKeys.Clear();
    }

    private static void RefreshPeasantSpeeds(bool boost)
    {
        _deadKeys.Clear();
        foreach (var pair in _peasantSpeeds)
        {
            if (Il2CppFastRead.IsLive(pair.Value.Peasant)) ReconcilePeasantSpeed(pair.Value, boost);
            else _deadKeys.Add(pair.Key);
        }
        for (int i = 0; i < _deadKeys.Count; i++) _peasantSpeeds.Remove(_deadKeys[i]);
        _deadKeys.Clear();
    }

    private static void ReconcileWorkerSpeed(TrackedWorkerSpeed entry, bool boost)
    {
        if (!boost && !entry.Baseline.Active) return;
        var worker = entry.Worker;
        float oldWalk = worker.walkSpeed, oldRun = worker.runSpeed;
        WorkerSpeedCombatPolicy.EvaluateSpeedPair(entry.Baseline, oldWalk, oldRun, boost, out var next,
            out float walk, out float run, out bool writeWalk, out bool writeRun, out _);
        if (writeWalk) worker.walkSpeed = walk;
        if (writeRun) worker.runSpeed = run;
        entry.Baseline = next;
        if (writeWalk || writeRun) SyncMoverSpeed(worker._mover, oldWalk, oldRun, walk, run);
    }

    private static void ReconcilePeasantSpeed(TrackedPeasantSpeed entry, bool boost)
    {
        if (!boost && !entry.Baseline.Active) return;
        var peasant = entry.Peasant;
        float oldWalk = peasant.walkSpeed, oldRun = peasant.runSpeed;
        WorkerSpeedCombatPolicy.EvaluateSpeedPair(entry.Baseline, oldWalk, oldRun, boost, out var next,
            out float walk, out float run, out bool writeWalk, out bool writeRun, out _);
        if (writeWalk) peasant.walkSpeed = walk;
        if (writeRun) peasant.runSpeed = run;
        entry.Baseline = next;
        if (writeWalk || writeRun) SyncMoverSpeed(peasant._mover, oldWalk, oldRun, walk, run);
    }

    private static void SyncMoverSpeed(Mover mover, float oldWalk, float oldRun, float walk, float run)
    {
        if (!Il2CppFastRead.IsLive(mover)) return;
        bool hasGoal = Il2CppFastRead.MoverGoalMode(mover) != Mover.GoalMode.Off;
        float speed = hasGoal ? mover._goalSpeed : mover._moveSpeed;
        if (!WorkerSpeedCombatPolicy.ShouldSyncMoverSpeed(speed, oldWalk, oldRun, walk, run, out float next)) return;
        if (hasGoal) mover._goalSpeed = next;
        else mover._moveSpeed = next;
    }

    private static void ReconcileMeleeReach(NorseWorker entry, bool enhance)
    {
        if (!enhance && !entry.Reach.Active) return;
        var worker = entry.Worker;
        Rect box = worker.hitBox;
        WorkerSpeedCombatPolicy.EvaluateMeleeReach(entry.Reach, worker.attackRange, box.x, box.y, box.width,
            box.height, enhance, out var next, out float range, out float width, out bool writeRange,
            out bool writeHitBox, out _);
        if (writeRange) worker.attackRange = range;
        if (writeHitBox)
        {
            box.width = width;
            worker.hitBox = box;
        }
        entry.Reach = next;
    }

    private static void RestoreNorseWorker(NorseWorker entry)
    {
        bool inFormation = Il2CppFastRead.IsLive(entry.Worker.currentFormation);
        ReconcileMeleeReach(entry, false);
        ReconcileSoloGuard(entry, false, false, inFormation, 0f);
    }

    private static void RemoveNorseWorkerAt(int index)
    {
        // Use the registered identity even if the Unity object has already been destroyed.
        _norseIndex.Remove(_norseWorkers[index].Pointer);
        int last = _norseWorkers.Count - 1;
        if (index != last)
        {
            var moved = _norseWorkers[last];
            _norseWorkers[index] = moved;
            _norseIndex[moved.Pointer] = index;
        }
        _norseWorkers.RemoveAt(last);
    }

    internal static void TickLate()
    {
        if (_norseWorkers.Count == 0) return;
        bool enabled = IsModEnabled();
        bool hasAuthority = HasAuthorityHotPath();
        float now = enabled && hasAuthority ? Il2CppFastRead.TimeNow() : 0f;
        for (int i = _norseWorkers.Count - 1; i >= 0; i--)
        {
            var entry = _norseWorkers[i];
            if (!Il2CppFastRead.IsLive(entry.Worker))
            {
                RemoveNorseWorkerAt(i);
                continue;
            }
            if (!Il2CppFastRead.ComponentActiveInHierarchy(entry.Worker))
            {
                entry.SoloGuardOwned = false;
                continue;
            }

            if (enabled)
            {
                if (!Il2CppFastRead.IsLive(entry.Animator)) entry.Animator = entry.Worker._animator;
                if (!Il2CppFastRead.IsLive(entry.ShieldUser)) entry.ShieldUser = ResolveShieldUser(entry.Worker);
                if (HasShield(entry.ShieldUser)) MaintainShieldDepth(entry);
            }
            bool inFormation = Il2CppFastRead.IsLive(entry.Worker.currentFormation);
            bool wantSoloReach = enabled && hasAuthority && !inFormation;
            if (wantSoloReach != entry.Reach.Active) ReconcileMeleeReach(entry, wantSoloReach);
            ReconcileSoloGuard(entry, enabled, hasAuthority, inFormation, now);
        }
    }

    private static bool HasShield(NpcShieldUser shieldUser)
        => Il2CppFastRead.IsLive(shieldUser) && shieldUser.hasShield;

    private static void MaintainShieldDepth(NorseWorker entry)
    {
        if (!Il2CppFastRead.IsLive(entry.ShieldTransform) || !Il2CppFastRead.IsLive(entry.ShieldGo))
        {
            var shield = entry.ShieldUser.shield;
            if (!Il2CppFastRead.IsLive(shield)) return;
            var transform = shield.transform;
            if (!Il2CppFastRead.TransformIsChildOf(transform, entry.Worker.transform)) return;
            entry.ShieldGo = shield;
            entry.ShieldTransform = transform;
        }

        if (!Il2CppFastRead.ActiveInHierarchy(entry.ShieldGo)) return;
        Vector3 pos = Il2CppFastRead.LocalPosition(entry.ShieldTransform);
        if (!(pos.z > WorkerSpeedCombatPolicy.NorseFrontShieldLocalZ)) return;
        bool isPushing = Il2CppFastRead.IsLive(entry.Animator)
            && Il2CppFastRead.BehaviourActiveAndEnabled(entry.Animator)
            && ReadAnimatorBool(entry.Animator, Worker.APPush);
        if (WorkerSpeedCombatPolicy.TryResolveShieldLocalZ(true, true, true, isPushing, pos.z, out float targetZ))
        {
            pos.z = targetZ;
            Il2CppFastRead.TransformSetLocalPosition(entry.ShieldTransform, pos);
        }
    }

    private static void ReconcileSoloGuard(NorseWorker entry, bool enabled, bool hasAuthority, bool inFormation, float now)
    {
        if ((!enabled || !hasAuthority) && !entry.SoloGuardOwned) return;
        var worker = entry.Worker;
        bool wantsSoloGuard = enabled && hasAuthority && !inFormation && WantsSoloGuard(entry, now);
        WorkerSpeedCombatPolicy.ResolveSoloGuardTransition(entry.SoloGuardOwned, inFormation, wantsSoloGuard,
            out bool nextOwned, out bool writeAnimator, out bool animatorValue);
        if (writeAnimator)
        {
            if (!Il2CppFastRead.IsLive(entry.Animator)) entry.Animator = worker._animator;
            if (!Il2CppFastRead.IsLive(entry.Animator) || !Il2CppFastRead.BehaviourActiveAndEnabled(entry.Animator))
            {
                if (!nextOwned) entry.SoloGuardOwned = false;
                return;
            }
            SetShieldWallBool(worker, entry.Animator, animatorValue, hasAuthority);
        }
        entry.SoloGuardOwned = nextOwned;
    }

    private static bool WantsSoloGuard(NorseWorker entry, float now)
    {
        var worker = entry.Worker;
        bool attacking = WorkerSpeedCombatPolicy.IsAttackInProgress(
            (int)worker.attackState, (int)Worker.AttackState.None, (int)Worker.AttackState.Complete);
        if (!worker.canAttack || !HasShield(entry.ShieldUser) || attacking) return false;
        float nextAttackTime = worker.nextAttackTime;
        if (!float.IsFinite(now) || !float.IsFinite(nextAttackTime) || now < nextAttackTime) return false;

        var scanner = worker._enemyScanner;
        if (scanner is null) return false;
        var closest = ScannerGetClosest(scanner, false);
        if (!Il2CppFastRead.IsLive(closest)) return false;

        float workerX = Il2CppFastRead.ComponentPosition(worker).x;
        float range = worker.attackRange;
        float distance = MathF.Abs(workerX - Il2CppFastRead.GameObjectPosition(closest).x);
        if (!(distance > range && distance <= WorkerSpeedCombatPolicy.NorseSoloGuardRange)) return false;

        if (!TryReadBehaviourState(worker, entry, out int state)) return false;
        if (state == Worker.Flee || state == Worker.Grabbed || state == Worker.Inert || state == Worker.InFormation
            || state == Worker.PlayerControl) return false;

        // Native target selection also checks work assignment, petrification, and ShouldFlee.
        Damageable target = worker.GetAttackTarget();
        if (!Il2CppFastRead.IsLive(target)) return false;
        float targetDistance = MathF.Abs(workerX - Il2CppFastRead.ComponentPosition(target).x);
        return WorkerSpeedCombatPolicy.ShouldHoldSoloShieldReady(true, true, WorkerKind.Norse, true, true,
            false, false, false, true, targetDistance, range, now, nextAttackTime);
    }

    private static bool TryReadBehaviourState(Worker worker, NorseWorker entry, out int state)
    {
        state = 0;
        var callable = worker.behaviour;
        if (callable is null) return false;

        var behaviour = entry?.Behaviour;
        if (behaviour is null || behaviour.Pointer != callable.Pointer)
        {
            behaviour = callable.TryCast<Haglet>();
            if (entry is not null) entry.Behaviour = behaviour;
        }
        if (behaviour is null) return false;
        state = Il2CppFastRead.HagletLatestGoto(behaviour);
        return true;
    }

    private static void SetShieldWallBool(Worker worker, Animator animator, bool value, bool send)
    {
        var sync = send ? worker._animSyncRef : null;
        if (Il2CppFastRead.IsLive(sync) && sync.parentHeaderRef != null && sync._animRPCIndex >= 0)
            sync.SetAndSendAnimationBool(animator, Worker.APShieldWall, value);
        else
            animator.SetBool(Worker.APShieldWall, value);
    }

#if MONO
    private static bool ReadAnimatorBool(Animator animator, int parameter) => animator.GetBool(parameter);
#else
    private static unsafe class AnimatorCalls
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int, byte> GetBool =
            (delegate* unmanaged[Cdecl]<IntPtr, int, byte>)UnityTimeRead.Resolve("UnityEngine.Animator::GetBoolID_Injected");
    }

    private static unsafe bool ReadAnimatorBool(Animator animator, int parameter)
    {
        IntPtr pointer = animator.m_CachedPtr;
        return pointer != IntPtr.Zero && AnimatorCalls.GetBool != null
            ? AnimatorCalls.GetBool(pointer, parameter) != 0 : animator.GetBool(parameter);
    }
#endif

    [HarmonyPatch(typeof(Worker), nameof(Worker.ShouldFlee))]
    [HarmonyPostfix]
    private static void ShouldFlee(Worker __instance, ref bool __result)
    {
        if (!__result || !IsModEnabled()) return;
        try
        {
            if (!Il2CppFastRead.IsLive(__instance) || !__instance.canAttack) return;
            if (!HasAuthorityHotPath() || !Managers.InstExists) return;

            var entry = _norseIndex.TryGetValue(__instance.Pointer, out int index) ? _norseWorkers[index] : null;
            var shieldUser = entry != null && Il2CppFastRead.IsLive(entry.ShieldUser)
                ? entry.ShieldUser : ResolveShieldUser(__instance);
            if (!HasShield(shieldUser)) return;

            var kingdom = Managers.Inst.kingdom;
            if (!Il2CppFastRead.IsLive(kingdom)) return;
            bool isWithinWalls = kingdom.IsWithinWalls(Il2CppFastRead.ComponentPosition(__instance).x);
            if (isWithinWalls) return;
            bool inFormation = Il2CppFastRead.IsLive(__instance.currentFormation);
            if (inFormation) return;

            if (!TryReadBehaviourState(__instance, entry, out int state)) return;
            bool isAlreadyFleeing = state == Worker.Flee;
            var scanner = __instance._enemyScanner;
            if (isAlreadyFleeing || scanner is null) return;

            // canAttack already identifies the Norse prefab here, so no name marshalling is needed.
            WorkerKind kind = WorkerSpeedCombatPolicy.ClassifyWorker(null, true);
            if (WorkerSpeedCombatPolicy.ShouldSuppressOutsideWallFlee(true, __result, true, kind, true, true,
                    isWithinWalls, inFormation, isAlreadyFleeing, ScannerGetCount(scanner, true),
                    __instance.fleeIfMoreThanThisManyEnemies, Il2CppFastRead.TimeNow(), __instance.nextAttackTime,
                    __instance.fleeDurationAfterAttack))
                __result = false;
        }
        catch (Exception e) { LogOnce("Worker.ShouldFlee", e); }
    }

    private static int ScannerGetCount(Scanner scanner, bool ignoreLurkerInTree)
    {
#if KTC_GAME_248 || KTC_GAME_250
        return scanner.GetCount(ignoreLurkerInTree);
#else
        return scanner.GetCount();
#endif
    }

    private static GameObject ScannerGetClosest(Scanner scanner, bool ignoreLurkerInTree)
    {
        // The object-returning binding uses Il2CppObjectPool. The out binding creates a GameObject wrapper per call.
#if KTC_GAME_248 || KTC_GAME_250
        return scanner.GetClosest(ignoreLurkerInTree);
#else
        return scanner.GetClosest();
#endif
    }
}
#endif
