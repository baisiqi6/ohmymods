using System;
#if IL2CPP && (BIE || ANDROID)
using System.Runtime.InteropServices;
#endif
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// Candidate-stage Squid filtering plus a deterministic 5% TrollWeak counter.
/// Temporary changes to native collections are always undone by a finalizer.
/// </summary>
public static class PatchDivine_FriendlyTroll
{
    private const uint FnvOffset = 2166136261u;
    private const uint FnvPrime = 16777619u;
    private const uint DesignationSchema = 0x46544231u; // "FTB1"
    private const float MovementMultiplier = 1.5f;
    private const float TargetRangeMultiplier = 2f;
    private const float PursuitOuterRange = 10f;
    private const float PursuitTickInterval = 0.25f;
    private const int TrollChaseState = 1;
    private const int TargetInjectionPoolLimit = 8;

    private sealed class SquidFilterState
    {
        internal EnemyManager Manager;
        internal readonly List<Squid> Removed = new();
        internal bool Restored;
    }

    private sealed class TargetInjectionState
    {
        internal TargetCacher Cache;
        internal readonly List<Damageable> Injected = new();
        internal bool Restored;
    }

    private sealed class FriendlyEntry
    {
        internal FriendlyTroll Troll;
        internal Damageable Damageable;
        internal Damageable.DamageEvent DamageHandler;
        internal bool DamageHandlerAttempted;
        internal bool DamageHandlerSubscribed;
        internal IntPtr DamageableProfilePointer;
        internal bool InvulnerabilityProfileCaptured;
        internal bool InvulnerabilityBaseline;
        // 位4（BoulderFriendly）自有保护回执：仅当本 life 成功把原位4从当前
        // Damageable 撤下才为 true；原位4=0 不拥有恢复权，绝不以 prefab 常量补位。
        internal bool OwnsBoulderFriendlyBit;
        // entry 局部退出状态：ReleasePending=有待归还的位4（等待中不 claim/不选目标），
        // RemovalDue=归还成功后应完成注销（由下一次 Prune 收走，避免遍历中改字典）。
        internal bool ReleasePending;
        internal bool RemovalDue;
        internal bool RpcSyncPending;
        internal bool RpcPendingValue;
    }

    private sealed class FriendlyMovementProfile
    {
        internal FriendlyTroll Troll;
        internal float RunSpeed;
        internal float MaxAttackDistance;
        internal bool Enhanced;
    }

    private sealed class TrollState
    {
        internal Troll Troll;
        internal bool Active;
        internal bool HasDesignation;
        internal bool Designated;
        internal uint IdentityHash;
        internal short NetId;
        internal bool DamageLogged;
        internal Coatsink.Common.Haglet Behaviour;
        internal Mover Mover;
        internal bool PursuitSteered;
        internal IntPtr ConditionPointer;
#if IL2CPP && (BIE || ANDROID)
        internal IntPtr CounterPointer;
#endif
    }

    private static readonly Dictionary<int, Squid> ActiveSquids = new();
    private static readonly Dictionary<int, FriendlyEntry> ActiveFriendlies = new();
    private static readonly List<int> StaleFriendlyIds = new();
    private static bool _staleFriendlyIdsInUse;
    [ThreadStatic] private static Troll[] _chargeCallers;
    [ThreadStatic] private static int _chargeCallerDepth;
    private static readonly Dictionary<int, FriendlyMovementProfile> FriendlyMovementProfiles = new();
    private static readonly Dictionary<int, TrollState> TrollStates = new();
    private static readonly Dictionary<int, TrollState> ActiveCounterTrolls = new();
#if IL2CPP && (BIE || ANDROID)
    private static readonly Dictionary<IntPtr, Troll> ActiveCounterTrollsByPtr = new();
    [ThreadStatic] private static bool _untrackedChargeCaller;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte TrollFindPriorityNative(IntPtr instance, IntPtr targetPtrRef, IntPtr methodInfo);

    internal static readonly NativeDetourHelper.Target ChargeTarget =
        new(typeof(Troll), "FindPriorityChargeTarget", typeof(bool), typeof(GameObject).MakeByRefType());
    private static TrollFindPriorityNative _origFindPriority;
    private static bool _chargeInstallAttempted;
#endif
    private static readonly Dictionary<IntPtr, List<TrollState>> CounterTrollsByCondition = new();
    private static readonly List<TrollState> UnboundCounterTrolls = new();
    private static readonly Stack<TargetInjectionState> TargetInjectionPool = new(TargetInjectionPoolLimit);
    private static readonly HashSet<uint> LoggedSpecials = new();
    private static readonly HashSet<int> LoggedFriendlyRegistrations = new();
    private static readonly HashSet<uint> LoggedTargetQueries = new();
    private static readonly HashSet<uint> LoggedTargetInjections = new();
    private static readonly HashSet<string> LoggedErrors = new();
    private static bool _loggedSquidFilter;
    private static bool _loggedMissingIdentity;
    private static bool _pursuitCoordinatorRegistered;
    private static FriendlyTrollPursuitCoordinator _pursuitCoordinator;
    private static IntPtr _pursuitWorldPointer;
    private static float _nextPursuitTickAt;

    private static void LogErrorOnce(string key, Exception exception)
    {
        if (!LoggedErrors.Add(key)) return;
        KingdomEnhancedPlugin.Instance?.LogSource.LogError(
            $"[FriendlyTrollBalance] {key}: {exception}");
    }

    private static bool IsUsable(Component component)
    {
        try
        {
#if IL2CPP
            return Il2CppFastRead.ComponentActiveInHierarchy(component);
#else
            return component != null && component.gameObject != null
                && component.gameObject.activeInHierarchy;
#endif
        }
        catch
        {
            return false;
        }
    }

    private static TrollState GetTrollState(Troll troll)
    {
        int id = troll.GetInstanceID();
        if (TrollStates.TryGetValue(id, out TrollState state))
        {
            if (state.Troll.Pointer == troll.Pointer)
            {
                state.Troll = troll;
#if IL2CPP && (BIE || ANDROID)
                if (state.CounterPointer != IntPtr.Zero) ActiveCounterTrollsByPtr[state.CounterPointer] = troll;
#endif
                return state;
            }
            RemoveCounterTroll(id);
        }

        state = new TrollState { Troll = troll };
        TrollStates[id] = state;
        return state;
    }

    private static void EnsurePursuitCoordinator()
    {
        try
        {
#if IL2CPP
            Managers managers = Il2CppFastRead.ManagersInst();
            World world = managers?.world;
            if (!Il2CppFastRead.IsLive(world)
                || Il2CppFastRead.ComponentGameObjectObjectPtr(world) == IntPtr.Zero) return;

            if (Il2CppFastRead.IsLive(_pursuitCoordinator)
                && _pursuitWorldPointer == world.Pointer)
            {
                try
                {
                    if (Il2CppFastRead.ComponentActiveInHierarchy(_pursuitCoordinator))
                    {
                        _pursuitCoordinator.Wake();
                        return;
                    }
                }
                catch { }

                _pursuitCoordinator = null;
                _pursuitWorldPointer = IntPtr.Zero;
            }
#else
            Managers managers = Managers.Inst;
            World world = managers?.world;
            if (world == null || world.gameObject == null) return;

            if (_pursuitCoordinator != null
                && _pursuitWorldPointer == world.Pointer)
            {
                try
                {
                    if (_pursuitCoordinator.gameObject != null
                        && _pursuitCoordinator.gameObject.activeInHierarchy)
                    {
                        _pursuitCoordinator.Wake();
                        return;
                    }
                }
                catch { }

                _pursuitCoordinator = null;
                _pursuitWorldPointer = IntPtr.Zero;
            }
#endif

            if (!_pursuitCoordinatorRegistered)
            {
                if (!ClassInjector.IsTypeRegisteredInIl2Cpp(
                        typeof(FriendlyTrollPursuitCoordinator)))
                {
                    ClassInjector.RegisterTypeInIl2Cpp(
                        typeof(FriendlyTrollPursuitCoordinator));
                }
                _pursuitCoordinatorRegistered = true;
            }

            FriendlyTrollPursuitCoordinator coordinator =
                world.GetComponent<FriendlyTrollPursuitCoordinator>();
            if (coordinator == null)
            {
                coordinator = world.gameObject
                    .AddComponent<FriendlyTrollPursuitCoordinator>();
            }
            if (coordinator == null) return;

            _pursuitCoordinator = coordinator;
            _pursuitWorldPointer = world.Pointer;
            _nextPursuitTickAt = Time.time;
            coordinator.Wake();
        }
        catch { }
    }

    internal static void TickPursuit(FriendlyTrollPursuitCoordinator coordinator)
    {
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.TrollTarget);
#endif
        if (!IsCurrentPursuitCoordinator(coordinator)
            || (ActiveCounterTrolls.Count == 0 && ActiveFriendlies.Count == 0))
        {
            coordinator.Sleep();
            return;
        }

#if IL2CPP
        Managers managers = Il2CppFastRead.ManagersInst();
#else
        Managers managers = Managers.Inst;
#endif

#if IL2CPP
        if (!Il2CppFastRead.HasWorldAuth())
#else
        if (!NetworkBigBoss.HasWorldAuth)
#endif
        {
            ClearPursuitSteering(false);
            RestoreAllOwnedBoulderBits();
            return;
        }

        var world = managers?.world;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(world) || world.Pointer != _pursuitWorldPointer)
#else
        if (world == null || world.Pointer != _pursuitWorldPointer)
#endif
        {
            ClearPursuitSteering(false);
            RestoreAllOwnedBoulderBits();
            return;
        }

        if (!ModConfig.Enabled.Value)
        {
            // 关闭：先归还自有位4（不依赖暂停/time 门），但不提前 return——
            // 仍按既有 cadence 跑 Prune/Reconcile 完成原 invulnerability baseline/RPC
            // 恢复；恢复后不再做 counter steering。
            RestoreAllOwnedBoulderBits();
        }

        // 同 world 暂停（F5/Esc：game 瞬时 null、state 非 Playing 或 timeScale=0）
        // 不是所有权结束：保留 owned 位4与责任，只停止新维护；恢复 Playing 后
        // 即使尚未到下一个 0.25s tick，已撤的位4也必须仍然保持被保护状态。
        var game = managers.game;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(game) || Il2CppFastRead.GameState(game) != Game.State.Playing
            || Il2CppFastRead.TimeScale() <= 0f) return;
        float now = Il2CppFastRead.TimeNow();
#else
        if (game == null || game.state != Game.State.Playing || Time.timeScale <= 0f) return;
        float now = Time.time;
#endif
        if (now < _nextPursuitTickAt) return;
        _nextPursuitTickAt = now + PursuitTickInterval;
        // Lifecycle hooks intentionally use public OnDisable only. Objects can still
        // disappear without a callback during scene teardown, so prune stale entries
        // lazily before consuming either registry.
        PruneFriendlyRegistries();
        PruneTrollRegistries();
        ReconcileFriendlyInvulnerability();

        // Live friendlies still need periodic mask and deferred RPC reconciliation
        // even when there is no counter troll. Failed releases stay in the same registry.
        if (ActiveCounterTrolls.Count == 0 && ActiveFriendlies.Count == 0)
        {
            coordinator.Sleep();
            return;
        }

        if (!ModConfig.Enabled.Value)
        {
            ClearPursuitSteering(true);
            return;
        }

        foreach (TrollState state in ActiveCounterTrolls.Values)
        {
            if (!TryGetPursuitActor(state, out Troll troll, out Mover mover))
            {
                state.PursuitSteered = false;
                continue;
            }

            float trollX = troll.transform.position.x;
            float nearestDistance = PursuitOuterRange + 1f;
            FriendlyEntry nearest = null;
            foreach (FriendlyEntry friendly in ActiveFriendlies.Values)
            {
                if (!IsPursuitTarget(friendly, troll)) continue;
                float distance = Mathf.Abs(friendly.Troll.transform.position.x - trollX);
                if (distance <= PursuitOuterRange && distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = friendly;
                }
            }

            float innerRange = Mathf.Max(0f, troll.chargeRange);
            if (nearest != null && nearestDistance > innerRange)
            {
                int direction = nearest.Troll.transform.position.x > trollX ? 1 : -1;
                mover.SetSpeed(troll.runSpeed, direction);
                state.PursuitSteered = true;
                continue;
            }

            // At or inside the native charge range, make no movement write: the existing
            // exact-range TargetCacher injection and Troll charge state own the actor.
            if (nearest != null)
            {
                state.PursuitSteered = false;
                continue;
            }

            if (state.PursuitSteered) RestoreNativeChase(troll, mover);
            state.PursuitSteered = false;
        }
    }

    private static bool IsCurrentPursuitCoordinator(
        FriendlyTrollPursuitCoordinator coordinator)
    {
        try
        {
#if IL2CPP
            return Il2CppFastRead.IsLive(coordinator) && Il2CppFastRead.IsLive(_pursuitCoordinator)
                && coordinator.Pointer == _pursuitCoordinator.Pointer
                && Il2CppFastRead.ComponentActiveInHierarchy(coordinator);
#else
            return coordinator != null && _pursuitCoordinator != null
                && coordinator.Pointer == _pursuitCoordinator.Pointer
                && coordinator.gameObject != null
                && coordinator.gameObject.activeInHierarchy;
#endif
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetPursuitActor(TrollState state, out Troll troll,
        out Mover mover)
    {
        troll = state?.Troll;
        mover = null;
        if (state == null || !state.Active || !state.HasDesignation
            || !state.Designated || !IsUsable(troll)
            || !IsWeakTroll(troll)
#if IL2CPP
            || !Il2CppFastRead.BehaviourEnabled(troll)
#else
            || !troll.enabled
#endif
            || troll.loot != null
            || troll.shouldRetreat || troll.IsDespawning
            || troll._unitController != null || troll._shouldCharge)
            return false;

        Damageable damageable = troll.damageable;
        Petrifiable petrifiable = troll._petrifiable;
        if (!IsLiveDamageable(damageable) || damageable.invulnerable
            || petrifiable == null || petrifiable.IsPetrified)
            return false;

        try
        {
            if (troll._behaviour == null) return false;
            if (state.Behaviour == null
                || state.Behaviour.Pointer != troll._behaviour.Pointer)
            {
                state.Behaviour = troll._behaviour.Cast<Coatsink.Common.Haglet>();
            }
            if (state.Behaviour == null
                || state.Behaviour.latestGoto != TrollChaseState)
                return false;

            Mover currentMover = troll._mover;
            if (currentMover == null) return false;
            if (state.Mover == null || state.Mover.Pointer != currentMover.Pointer)
                state.Mover = currentMover;
            if (state.Mover.IsPaused() || state.Mover.movingToGoal) return false;

            mover = state.Mover;
            return true;
        }
        catch { return false; }
    }

    private static bool IsPursuitTarget(FriendlyEntry friendly, Troll troll)
    {
        if (friendly == null || friendly.ReleasePending || friendly.RemovalDue
            || !IsUsable(friendly.Troll))
            return false;
        if (FriendlyTrollDisguise.IsProtected(friendly.Troll)) return false;
        Damageable damageable = friendly.Damageable;
        try
        {
            return IsUsable(damageable) && IsLiveDamageable(damageable)
                && damageable.IsDamagedBy(troll.damageSource);
        }
        catch
        {
            return false;
        }
    }

    private static void RestoreNativeChase(Troll troll, Mover mover)
    {
        try
        {
            if (troll == null || mover == null || troll._behaviour == null) return;
            Coatsink.Common.Haglet behaviour =
                troll._behaviour.Cast<Coatsink.Common.Haglet>();
            if (behaviour == null || behaviour.latestGoto != TrollChaseState) return;

            float targetX;
            float multiplier = troll.GetWaveSpeedMultiplier(
                troll.transform.position.x, troll.waveType, out targetX,
                troll._waveTargetOffset);
            float speed = troll._currentWalkSpeed > 0f
                ? troll._currentWalkSpeed : troll.walkSpeed;
            int direction = targetX > troll.transform.position.x ? 1 : -1;
            mover.SetSpeed(speed * multiplier, direction);
        }
        catch { }
    }

    private static void ClearPursuitSteering(bool restoreAuthorityMovement)
    {
        foreach (TrollState state in ActiveCounterTrolls.Values)
        {
            if (!state.PursuitSteered) continue;
            if (restoreAuthorityMovement && TryGetPursuitActor(state,
                    out Troll troll, out Mover mover))
            {
                RestoreNativeChase(troll, mover);
            }
            state.PursuitSteered = false;
        }
    }

    internal static void DisablePursuitCoordinator(
        FriendlyTrollPursuitCoordinator coordinator)
    {
        if (coordinator == null || _pursuitCoordinator == null
            || coordinator.Pointer != _pursuitCoordinator.Pointer)
            return;

        // World unload owns mover shutdown. Do not write into the hierarchy while it is
        // recursively disabling; only relinquish the authority-side steering markers
        // and hand back the owned BoulderFriendly bit4.
        ClearPursuitSteering(false);
        RestoreAllOwnedBoulderBits();
        _pursuitCoordinator = null;
        _pursuitWorldPointer = IntPtr.Zero;
        _nextPursuitTickAt = 0f;
    }

    private static void CaptureInvulnerabilityProfile(FriendlyEntry entry)
    {
        Damageable damageable = entry?.Damageable;
        if (damageable == null) return;

        try
        {
            entry.DamageableProfilePointer = damageable.Pointer;
            // Native persistence can save the modded false value. Including the prefab
            // profile preserves the real baseline across a later mod-enabled save/load.
            entry.InvulnerabilityBaseline = damageable.invulnerable
                || damageable.isInvulnerableInitially;
            entry.InvulnerabilityProfileCaptured = true;
            entry.RpcSyncPending = false;
            entry.RpcPendingValue = entry.InvulnerabilityBaseline;
        }
        catch
        {
            entry.DamageableProfilePointer = IntPtr.Zero;
            entry.InvulnerabilityProfileCaptured = false;
        }
    }

    private static bool CanWriteInvulnerability(FriendlyEntry entry)
        => CanWriteInvulnerability(entry, requireLiveState: true);

    private static bool CanWriteInvulnerability(FriendlyEntry entry, bool requireLiveState)
    {
        try
        {
#if IL2CPP
            if (!FriendlyTrollDisguise.HasWorldAuthForTargeting()
                || entry == null || !Il2CppFastRead.IsLive(entry.Troll)
                || !Il2CppFastRead.IsLive(entry.Damageable)
                || !entry.InvulnerabilityProfileCaptured
                || entry.DamageableProfilePointer != entry.Damageable.Pointer
                || !Il2CppFastRead.ComponentActiveInHierarchy(entry.Troll)
                || !Il2CppFastRead.ComponentActiveInHierarchy(entry.Damageable))
                return false;

            Managers managers = Il2CppFastRead.ManagersInst();
            if (!Il2CppFastRead.IsLive(managers?.world)) return false;
            Game game = managers.game;
            if (!Il2CppFastRead.IsLive(game) || Il2CppFastRead.GameState(game, requireLiveState) != Game.State.Playing)
                return false;

            Damageable current = Il2CppFastRead.ComponentLookupOnRoot<Damageable>(entry.Troll);
            return Il2CppFastRead.IsLive(current) && current.Pointer == entry.Damageable.Pointer;
#else
            if (!NetworkBigBoss.HasWorldAuth
                || entry == null || entry.Troll == null
                || entry.Damageable == null
                || !entry.InvulnerabilityProfileCaptured
                || entry.DamageableProfilePointer != entry.Damageable.Pointer
                || !entry.Troll.gameObject.activeInHierarchy
                || !entry.Damageable.gameObject.activeInHierarchy)
                return false;

            Managers managers = Managers.Inst;
            if (managers?.world == null || managers.game == null
                || managers.game.state != Game.State.Playing)
                return false;

            Damageable current = entry.Troll.GetComponent<Damageable>();
            return current != null && current.Pointer == entry.Damageable.Pointer;
#endif
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyOrRestoreFriendlyInvulnerability(FriendlyEntry entry)
    {
#if IL2CPP
        if (entry == null || !Il2CppFastRead.IsLive(entry.Damageable)) return;
#else
        if (entry == null || entry.Damageable == null) return;
#endif

        try
        {
            // 先按原路径捕获/补齐 profile，首轮保护不因 profile 未捕获而漏掉。
            if (!entry.InvulnerabilityProfileCaptured
                || entry.DamageableProfilePointer != entry.Damageable.Pointer)
            {
                CaptureInvulnerabilityProfile(entry);
            }

            // 再完成位4窄化：未能确证位4已撤（读/写失败或仍为4）时本轮不解除
            // 无敌、不伪造回执；既有维护路径后续重试。
            if (!ApplyOrRestoreFriendlyBoulderMask(entry)) return;

#if IL2CPP
            if (!CanWriteInvulnerability(entry, requireLiveState: false)) return;
#else
            if (!CanWriteInvulnerability(entry)) return;
#endif

            bool desired = ModConfig.Enabled.Value
                ? false : entry.InvulnerabilityBaseline;
#if IL2CPP
            bool changed = entry.Damageable._isInvulnerable != desired;
            bool rpcReady = Il2CppFastRead.IsClientPresent()
                && Il2CppFastRead.HasClientCaughtUp()
#else
            bool changed = entry.Damageable.invulnerable != desired;
            bool rpcReady = NetworkBigBoss.IsClientPresent
                && NetworkBigBoss.HasClientCaughtUp
#endif
                && entry.Damageable.parentHeaderRef != null
                && entry.Damageable._invulnerableIndex >= 0;
#if IL2CPP
            bool needsRpcPendingUpdate = !rpcReady && (!entry.RpcSyncPending || entry.RpcPendingValue != desired);
            bool needsPendingFlush = rpcReady && !changed && entry.RpcSyncPending && entry.RpcPendingValue == desired;
            if (!changed && !needsRpcPendingUpdate && !needsPendingFlush) return;
            if (!CanWriteInvulnerability(entry, requireLiveState: true)) return;
#endif
            if (!rpcReady)
            {
                entry.RpcSyncPending = true;
                entry.RpcPendingValue = desired;
            }

            if (changed) entry.Damageable.invulnerable = desired;
            if (!rpcReady) return;

            if (changed)
            {
                // The public setter above already emitted the native RPC exactly once.
                entry.RpcSyncPending = false;
                return;
            }

            if (entry.RpcSyncPending && entry.RpcPendingValue == desired)
            {
                // A pre-header/pre-catch-up setter could not send. Re-enter the public
                // setter with the same value once; do not call the private send thunk.
                entry.Damageable.invulnerable = desired;
                entry.RpcSyncPending = false;
            }
        }
        catch { }
    }

    private static void RestoreFriendlyInvulnerability(FriendlyEntry entry)
    {
        if (!CanWriteInvulnerability(entry)) return;

        try
        {
            if (entry.DamageableProfilePointer == entry.Damageable.Pointer
#if IL2CPP
                && entry.Damageable._isInvulnerable
#else
                && entry.Damageable.invulnerable
#endif
                    != entry.InvulnerabilityBaseline)
            {
                entry.Damageable.invulnerable = entry.InvulnerabilityBaseline;
            }
        }
        catch { }
        finally
        {
            entry.RpcSyncPending = false;
        }
    }

    private static void ReconcileFriendlyInvulnerability()
    {
        foreach (FriendlyEntry entry in ActiveFriendlies.Values)
            ApplyOrRestoreFriendlyInvulnerability(entry);
    }

    /// <returns>
    /// true = 位4安全（已撤 / 原位4=0 / 当前无需保护），可继续既有 invulnerable=false；
    /// false = 读/写失败或位4仍未撤下，本次不得解除无敌、不得伪造回执。
    /// </returns>
    private static bool ApplyOrRestoreFriendlyBoulderMask(FriendlyEntry entry)
    {
#if IL2CPP
        if (entry == null || !Il2CppFastRead.IsLive(entry.Damageable)) return true;
#else
        if (entry == null || entry.Damageable == null) return true;
#endif

        try
        {
            if (entry.ReleasePending || entry.RemovalDue)
            {
                // 待归还/待注销：只重试归还；等待期间不 claim、不解除无敌。
                if (entry.OwnsBoulderFriendlyBit
                    && !RestoreOwnedBoulderFriendlyBit(entry))
                    return false;
                entry.ReleasePending = false;
                return false;
            }

            if (ModConfig.Enabled.Value)
            {
#if IL2CPP
                if (!FriendlyTrollDisguise.HasWorldAuthForTargeting())
                {
                    RestoreOwnedBoulderFriendlyBit(entry);
                    return true;
                }
                if ((entry.Damageable.damagedBy & DamageSource.BoulderFriendly) == 0)
                    return true;
#endif
                if (CanWriteInvulnerability(entry))
                    return TryClaimBoulderFriendlyBit(entry);
            }

#if IL2CPP
            if (!ModConfig.Enabled.Value || !FriendlyTrollDisguise.HasWorldAuthForTargeting())
#else
            if (!ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth)
#endif
                RestoreOwnedBoulderFriendlyBit(entry);
            // 其余情况（启用态但同 world 暂停、非 Playing 或绑定暂不可写）：
            // 不撤也不归还，保留现状与责任，等待恢复或明确退出边界。
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryClaimBoulderFriendlyBit(FriendlyEntry entry)
    {
        Damageable damageable = entry.Damageable;
        DamageSource current = damageable.damagedBy;
        if ((current & DamageSource.BoulderFriendly) == 0) return true;

        damageable.damagedBy = current & ~DamageSource.BoulderFriendly;
        // 每次现读 current：位4为1必须再清并复验。已 owned 的重清失败不得擦掉归还权；
        // 未 owned 的只有本次成功清位才新增回执；失败不伪造回执。
        if ((damageable.damagedBy & DamageSource.BoulderFriendly) != 0) return false;
        entry.OwnsBoulderFriendlyBit = true;
        return true;
    }

    private enum LocalBitWriteEligibility
    {
        Writable,
        TargetGone,
        Unknown
    }

    /// <summary>
    /// 本地归还，返回是否确证责任终结：成功写回并读回确认位4已还、或确证目标已毁/
    /// collected → true（清 owned）；活组件异常 / 身份不符 / 未知异常 → false（保留 owned，
    /// 交给既有维护重试）。不依赖 authority/Playing/active（inactive 但存活仍需归还）。
    /// </summary>
    private static bool RestoreOwnedBoulderFriendlyBit(FriendlyEntry entry)
    {
        if (entry == null || !entry.OwnsBoulderFriendlyBit) return true;

        try
        {
            LocalBitWriteEligibility eligibility = CheckLocalBitWriteEligibility(entry);
            if (eligibility == LocalBitWriteEligibility.TargetGone)
            {
                entry.OwnsBoulderFriendlyBit = false;
                entry.ReleasePending = false;
                return true;
            }
            if (eligibility != LocalBitWriteEligibility.Writable)
                return false;

            Damageable damageable = entry.Damageable;
            damageable.damagedBy = damageable.damagedBy
                | DamageSource.BoulderFriendly;
            if ((damageable.damagedBy & DamageSource.BoulderFriendly) == 0)
                return false;
            entry.OwnsBoulderFriendlyBit = false;
            entry.ReleasePending = false;
            return true;
        }
        catch (ObjectCollectedException)
        {
            // 句柄确证不可用：责任终结，不写。
            entry.OwnsBoulderFriendlyBit = false;
            entry.ReleasePending = false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static LocalBitWriteEligibility CheckLocalBitWriteEligibility(FriendlyEntry entry)
    {
        try
        {
            Damageable damageable = entry.Damageable;
            FriendlyTroll troll = entry.Troll;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(damageable) || !Il2CppFastRead.IsLive(troll))
                return LocalBitWriteEligibility.TargetGone;
            IntPtr damageableRoot = Il2CppFastRead.ComponentGameObjectObjectPtr(damageable);
            if (damageableRoot == IntPtr.Zero)
                return LocalBitWriteEligibility.TargetGone;
            IntPtr trollRoot = Il2CppFastRead.ComponentGameObjectObjectPtr(troll);
            if (trollRoot == IntPtr.Zero)
                return LocalBitWriteEligibility.TargetGone;
            if (damageableRoot != trollRoot)
                return LocalBitWriteEligibility.Unknown;
#else
            if (damageable == null || troll == null)
                return LocalBitWriteEligibility.TargetGone;
            if (damageable.gameObject == null || troll.gameObject == null)
                return LocalBitWriteEligibility.TargetGone;
            if (damageable.gameObject != troll.gameObject)
                return LocalBitWriteEligibility.Unknown;
#endif
            return LocalBitWriteEligibility.Writable;
        }
        catch (ObjectCollectedException)
        {
            return LocalBitWriteEligibility.TargetGone;
        }
        catch
        {
            return LocalBitWriteEligibility.Unknown;
        }
    }

    private static void RestoreAllOwnedBoulderBits()
    {
        foreach (FriendlyEntry entry in ActiveFriendlies.Values)
            RestoreOwnedBoulderFriendlyBit(entry);
    }

    private static void RegisterFriendly(FriendlyTroll friendly)
    {
        if (!IsUsable(friendly)) return;

#if IL2CPP
        int id = Il2CppFastRead.InstanceId(friendly);
#else
        int id = friendly.GetInstanceID();
#endif
        if (!ActiveFriendlies.TryGetValue(id, out FriendlyEntry entry)
#if IL2CPP
            || !Il2CppFastRead.IsLive(entry.Troll) || entry.Troll.Pointer != friendly.Pointer)
#else
            || entry.Troll == null || entry.Troll.Pointer != friendly.Pointer)
#endif
        {
            if (entry != null && !RemoveFriendlyEntry(id, entry))
            {
                // 旧 entry 归还失败保留中：本 id 不得被新 entry 覆写。
                return;
            }
            entry = new FriendlyEntry();
            ActiveFriendlies[id] = entry;
        }

        // Keep the driver awake even if returning an old Damageable's bit fails.
        EnsurePursuitCoordinator();
        entry.Troll = friendly;
#if IL2CPP
        Damageable currentDamageable = Il2CppFastRead.ComponentLookupOnRoot<Damageable>(friendly);
#else
        Damageable currentDamageable = friendly.GetComponent<Damageable>();
#endif
        if (!SameNativeComponent(entry.Damageable, currentDamageable))
        {
            RestoreFriendlyInvulnerability(entry);
            // 换 Damageable：先向仍存活的旧实例归还本 entry 自有的位4，
            // 不能因 GetComponent 已指向新实例而拒绝旧实例归还；
            // 归还失败前不绑定/保护新实例，旧责任留给既有维护重试。
            if (!RestoreOwnedBoulderFriendlyBit(entry))
            {
                entry.ReleasePending = true;
                return;
            }
            UnsubscribeFriendlyDamage(entry);
            entry.Damageable = currentDamageable;
            entry.DamageHandlerAttempted = false;
            entry.DamageableProfilePointer = IntPtr.Zero;
            entry.InvulnerabilityProfileCaptured = false;
            CaptureInvulnerabilityProfile(entry);
        }
        else if (!entry.InvulnerabilityProfileCaptured)
            CaptureInvulnerabilityProfile(entry);

        ApplyOrRestoreFriendlyInvulnerability(entry);
        EnsureFriendlyDamageSubscription(entry);

        StateMachine fsm = friendly._fsm;
#if IL2CPP
        if (ModConfig.Enabled.Value && FriendlyTrollDisguise.HasWorldAuthForTargeting()
            && Il2CppFastRead.IsLive(entry.Damageable) && fsm != null
#else
        if (ModConfig.Enabled.Value && NetworkBigBoss.HasWorldAuth
            && entry.Damageable != null && fsm != null
#endif
            && LoggedFriendlyRegistrations.Add(id))
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                $"[FriendlyTrollDiag] stage=friendly-active id={id} "
                + $"fsm=0x{fsm.Pointer.ToInt64():X} hp={entry.Damageable.hitPoints}.");
        }
    }

    private static bool SameNativeComponent(Component left, Component right)
    {
        try
        {
#if IL2CPP
            bool leftLive = Il2CppFastRead.IsLive(left), rightLive = Il2CppFastRead.IsLive(right);
            if (!leftLive || !rightLive) return leftLive == rightLive;
#else
            if (left == null || right == null) return left == null && right == null;
#endif
            return left.Pointer == right.Pointer;
        }
        catch
        {
            return false;
        }
    }

    private static void EnsureFriendlyDamageSubscription(FriendlyEntry entry)
    {
        if (entry == null || entry.DamageHandlerAttempted
            || !ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth
            || !IsUsable(entry.Troll) || entry.Damageable == null)
            return;

        entry.DamageHandlerAttempted = true;
        try
        {
            FriendlyEntry capturedEntry = entry;
            System.Action<int, GameObject, DamageSource> managedHandler =
                (damageMultiplier, damager, source) => ObserveFriendlyDamage(
                    capturedEntry, damageMultiplier, damager, source);
#if MONO
            Damageable.DamageEvent handler = managedHandler.Invoke;
#else
            Damageable.DamageEvent handler = managedHandler;
#endif
            if (handler == null) return;

            entry.DamageHandler = handler;
#if MONO
            entry.Damageable.OnReceiveDamage += handler;
#else
            entry.Damageable.add_OnReceiveDamage(handler);
#endif
            entry.DamageHandlerSubscribed = true;
        }
        catch (Exception exception)
        {
            entry.DamageHandlerSubscribed = false;
            entry.DamageHandler = null;
            LogErrorOnce("friendly damage diagnostic subscription failed", exception);
        }
    }

    private static void ObserveFriendlyDamage(FriendlyEntry entry,
        int damageMultiplier, GameObject damager, DamageSource source)
    {
        if (!ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth
            || entry == null || damager == null || !IsUsable(entry.Troll)
            || entry.Damageable == null)
            return;

        try
        {
            int friendlyId = entry.Troll.GetInstanceID();
            if (!ActiveFriendlies.TryGetValue(friendlyId,
                    out FriendlyEntry activeEntry)
                || !ReferenceEquals(activeEntry, entry))
                return;

            Troll troll = damager.GetComponent<Troll>();
            if (troll == null || source != troll.damageSource)
                return;

            int trollId = troll.GetInstanceID();
            if (!ActiveCounterTrolls.TryGetValue(trollId,
                    out TrollState trollState)
                || !trollState.Active || !trollState.HasDesignation
                || !trollState.Designated || trollState.DamageLogged
                || trollState.Troll == null
                || trollState.Troll.GetInstanceID() != trollId
                || trollState.Troll.Pointer != troll.Pointer)
                return;

            trollState.DamageLogged = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                $"[FriendlyTrollDiag] stage=native-damage net={trollState.NetId} "
                + $"hash=0x{trollState.IdentityHash:X8} friendly={friendlyId} "
                + $"multiplier={damageMultiplier} source={source} "
                + $"hpAfterEvent={entry.Damageable.hitPoints}.");
        }
        catch (Exception exception)
        {
            LogErrorOnce("native damage event observation failed", exception);
        }
    }

    private static void UnsubscribeFriendlyDamage(FriendlyEntry entry)
    {
        if (entry == null || !entry.DamageHandlerSubscribed) return;

        try
        {
            if (entry.Damageable != null && entry.DamageHandler != null)
#if MONO
                entry.Damageable.OnReceiveDamage -= entry.DamageHandler;
#else
                entry.Damageable.remove_OnReceiveDamage(entry.DamageHandler);
#endif
        }
        catch (Exception exception)
        {
            LogErrorOnce("friendly damage diagnostic unsubscribe failed", exception);
        }
        finally
        {
            entry.DamageHandlerSubscribed = false;
            entry.DamageHandler = null;
        }
    }

    /// <returns>true = entry 已不在表内（成功移除或本就不存在）；false = 归还失败保留中。</returns>
    private static bool RemoveFriendlyEntry(int id, FriendlyEntry expected)
    {
        if (!ActiveFriendlies.TryGetValue(id, out FriendlyEntry entry)
            || (expected != null && !ReferenceEquals(entry, expected)))
            return true;

        // 回池/替换/销毁/退出：只向仍存活的原组件归还本地自有位4；已毁不写。
        if (!RestoreOwnedBoulderFriendlyBit(entry))
        {
            // 归还失败：保留 entry/订阅/绑定，标记待归还+待注销，由既有 Prune/Tick/Register 重试；
            // 同 id 新 entry 不得覆写。归还成功后（本调用或后续维护）再完成注销。
            entry.ReleasePending = true;
            entry.RemovalDue = true;
            return false;
        }

        UnsubscribeFriendlyDamage(entry);
        ActiveFriendlies.Remove(id);
        return true;
    }

    private static FriendlyMovementProfile CaptureMovementProfile(FriendlyTroll friendly)
    {
#if IL2CPP
        int id = Il2CppFastRead.InstanceId(friendly);
#else
        int id = friendly.GetInstanceID();
#endif
        if (FriendlyMovementProfiles.TryGetValue(id, out FriendlyMovementProfile profile)
#if IL2CPP
            && Il2CppFastRead.IsLive(profile.Troll) && profile.Troll.Pointer == friendly.Pointer)
#else
            && profile.Troll != null && profile.Troll.Pointer == friendly.Pointer)
#endif
            return profile;

        profile = new FriendlyMovementProfile
        {
            Troll = friendly,
            RunSpeed = friendly._runSpeed,
            MaxAttackDistance = friendly._maxAttackDistance
        };
        FriendlyMovementProfiles[id] = profile;
        return profile;
    }

    private static void ApplyOrRestoreMovementProfile(FriendlyTroll friendly)
    {
#if IL2CPP
        if (!Il2CppFastRead.IsLive(friendly)
            || Il2CppFastRead.ComponentGameObjectObjectPtr(friendly) == IntPtr.Zero) return;
#else
        if (friendly == null || friendly.gameObject == null) return;
#endif

        try
        {
            FriendlyMovementProfile profile = CaptureMovementProfile(friendly);
            bool shouldEnhance = ModConfig.Enabled.Value;
            if (profile.Enhanced == shouldEnhance) return;

            friendly._runSpeed = shouldEnhance
                ? profile.RunSpeed * MovementMultiplier
                : profile.RunSpeed;
            friendly._maxAttackDistance = shouldEnhance
                ? profile.MaxAttackDistance * TargetRangeMultiplier
                : profile.MaxAttackDistance;
            profile.Enhanced = shouldEnhance;
        }
        catch (Exception exception)
        {
            LogErrorOnce("movement profile update failed", exception);
        }
    }

    private static void PruneFriendlyRegistries()
    {
        var staleIds = new List<int>();
        foreach (KeyValuePair<int, FriendlyEntry> pair in ActiveFriendlies)
        {
            FriendlyEntry entry = pair.Value;
            if (!IsUsable(entry.Troll))
            {
                staleIds.Add(pair.Key);
                continue;
            }
            // 待注销且归还已完成：先收 pending removal，避免在 Reconcile 遍历中改字典。
            if (entry.RemovalDue && !entry.ReleasePending
                && !entry.OwnsBoulderFriendlyBit)
            {
                staleIds.Add(pair.Key);
            }
        }
        foreach (int id in staleIds)
        {
            if (ActiveFriendlies.TryGetValue(id, out FriendlyEntry entry))
                RemoveFriendlyEntry(id, entry);
        }

    }

    private static void PruneTrollRegistries()
    {
        var staleIds = new List<int>();
        foreach (KeyValuePair<int, TrollState> pair in TrollStates)
        {
            TrollState state = pair.Value;
            if (state == null || !IsUsable(state.Troll)) staleIds.Add(pair.Key);
            else if (ActiveCounterTrolls.ContainsKey(pair.Key)) RefreshCounterCondition(state);
        }

        foreach (int id in staleIds)
        {
            TrollStates.Remove(id);
            RemoveCounterTroll(id);
        }
    }

    private static void DeregisterFriendly(FriendlyTroll friendly)
    {
        try
        {
            if (friendly == null) return;
            int id = friendly.GetInstanceID();
            if (ActiveFriendlies.TryGetValue(id, out FriendlyEntry entry)
                && (entry.Troll == null || entry.Troll.Pointer == friendly.Pointer))
                RemoveFriendlyEntry(id, entry);
        }
        catch (Exception exception)
        {
            LogErrorOnce("friendly deregistration failed", exception);
        }
    }

    /// <summary>
    /// Init 前缀的新 life 边界：先尽力归还本实例旧 entry 的位4。
    /// 归还成功/确证目标已毁 → 正常移除；未知失败按根裁决不阻原生 Init，
    /// 一次日志留痕后放弃旧 life 回执（清 owned/pending，绝不跨 life 回写）。
    /// normal off/remove/replace 路径不套此例外，仍失败保 entry 重试。
    /// </summary>
    private static void ReleaseStaleFriendlyEntryOnInit(FriendlyTroll friendly)
    {
        try
        {
            if (friendly == null) return;

            int id = friendly.GetInstanceID();
            if (!ActiveFriendlies.TryGetValue(id, out FriendlyEntry entry)
                || entry.Troll == null
                || entry.Troll.Pointer != friendly.Pointer)
                return;

            bool abandoned = false;
            if (!RestoreOwnedBoulderFriendlyBit(entry))
            {
                // 归还责任处置不依赖诊断成功：先清旧回执并完成移除，再尝试日志。
                entry.OwnsBoulderFriendlyBit = false;
                entry.ReleasePending = false;
                entry.RemovalDue = false;
                abandoned = true;
            }

            RemoveFriendlyEntry(id, entry);

            if (abandoned)
            {
                TryLogErrorOnce(
                    "friendly init boundary release abandoned",
                    new InvalidOperationException(
                        "old-owned bit4 could not be returned; dropping old life receipt"
                        + " (old id=" + id + " ptr=0x"
                        + friendly.Pointer.ToInt64().ToString("X") + ")"));
            }
        }
        catch (Exception exception)
        {
            TryLogErrorOnce("friendly init boundary release failed", exception);
        }
    }

    /// <summary>诊断异常本地吞掉：日志 sink 抛错绝不外抛、绝不阻断原生 Init。</summary>
    private static void TryLogErrorOnce(string key, Exception exception)
    {
        try
        {
            LogErrorOnce(key, exception);
        }
        catch { }
    }

    private static uint Mix(uint hash, uint value)
    {
        hash ^= value;
        return unchecked(hash * FnvPrime);
    }

    private static bool TryComputeDesignation(Troll troll, out uint identityHash,
        out short netId)
    {
        identityHash = 0u;
        netId = -1;
        try
        {
            GlobalSaveData global = GlobalSaveData.loaded;
            CampaignSaveData campaign = CampaignSaveData.current;
            NetworkPostbox postbox = NetworkPostbox.Instance;
            IslandSaveData island = campaign?.CurrentIsland;
            if (global == null || campaign == null || island == null || postbox == null)
                return false;

            CRPCHeader header = postbox.GetHeaderFromDynamicObject(troll.gameObject, true);
            // A zero/negative dynamic id is the native "unregistered" sentinel;
            // never turn it into a valid-looking ushort hash designation.
            if (header == null || header.NetID <= 0) return false;
            netId = header.NetID;

            uint hash = FnvOffset;
            hash = Mix(hash, DesignationSchema);
            hash = Mix(hash, unchecked((uint)global.currentCampaign));
            hash = Mix(hash, unchecked((uint)global.currentChallenge));
            hash = Mix(hash, unchecked((uint)campaign.CurrentLand));
            hash = Mix(hash, unchecked((uint)campaign.reign));
            // 2.4 stores an Il2Cpp DateTime here. It improves separation between
            // deleted/restarted island saves, but is not claimed as globally unique.
            long islandStartTicks = island.realStartDateTime.Ticks;
            hash = Mix(hash, unchecked((uint)islandStartTicks));
            hash = Mix(hash, unchecked((uint)(islandStartTicks >> 32)));
            // Dynamic NetID is deliberately treated as the stable sync-slot identity.
            // Pool reuse can therefore repeat a slot's result within the same reign;
            // this is the accepted no-custom-RPC boundary and remains ~5% long-run.
            hash = Mix(hash, unchecked((uint)(ushort)netId));
            identityHash = hash;
            return true;
        }
        catch (Exception exception)
        {
            LogErrorOnce("stable designation identity unavailable", exception);
            return false;
        }
    }

    private static void DesignateFromStableIdentity(Troll troll)
    {
        if (!ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth
            || troll == null || !IsWeakTroll(troll))
            return;

        TrollState state = GetTrollState(troll);
        if (!TryComputeDesignation(troll, out uint identityHash, out short netId))
        {
            if (state.PursuitSteered
                && TryGetPursuitActor(state, out Troll pursuitTroll,
                    out Mover pursuitMover))
            {
                RestoreNativeChase(pursuitTroll, pursuitMover);
            }
            state.PursuitSteered = false;
            state.HasDesignation = false;
            state.Designated = false;
            RemoveCounterTroll(troll.GetInstanceID());
            if (!_loggedMissingIdentity)
            {
                _loggedMissingIdentity = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                    "[FriendlyTrollBalance] TrollWeak identity/header unavailable; "
                    + "designation failed closed for this activation.");
            }
            return;
        }

        state.Active = true;
        state.HasDesignation = true;
        if (state.IdentityHash != identityHash) state.DamageLogged = false;
        state.IdentityHash = identityHash;
        state.NetId = netId;
        bool newDesignation = identityHash % 20u == 0u;
        if (!newDesignation && state.PursuitSteered
            && TryGetPursuitActor(state, out Troll previousPursuitTroll,
                out Mover previousPursuitMover))
        {
            RestoreNativeChase(previousPursuitTroll, previousPursuitMover);
        }
        state.Designated = newDesignation;
        if (!newDesignation) state.PursuitSteered = false;
        int id = troll.GetInstanceID();
        if (state.Designated)
        {
            RegisterCounterTroll(id, state);
            EnsurePursuitCoordinator();
        }
        else RemoveCounterTroll(id);

        if (state.Designated && LoggedSpecials.Add(identityHash))
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                $"[FriendlyTrollBalance] designated TrollWeak counter "
                + $"(net={netId}, hash=0x{identityHash:X8}).");
        }
    }

    private static bool SameDelegate(TargetCacher.SearchConditionDelegate left,
        TargetCacher.SearchConditionDelegate right)
    {
        return left is not null && right is not null && left.Pointer != IntPtr.Zero && left.Pointer == right.Pointer;
    }

    private static bool MatchesPriorityQuery(Troll troll, float position, float range,
        TargetCacher.SearchConditionDelegate condition, TargetCacher.SearchConditionDelegate ignore)
    {
        return !(Mathf.Abs(TargetX(troll) - position) > 0.01f
            || Mathf.Abs(troll.chargeRange - range) > 0.01f
            || !SameDelegate(condition, troll.TargetPrioritySearchConditionDelegate)
            || !SameDelegate(ignore, troll.TargetIgnoreSearchConditionDelegate));
    }

    private static float TargetX(Component component)
    {
#if IL2CPP
        return Il2CppFastRead.ComponentPosition(component).x;
#else
        return component.transform.position.x;
#endif
    }

    private static bool IsLiveDamageable(Damageable damageable)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(damageable) && !Il2CppFastRead.DamageableIsDead(damageable);
#else
        return damageable != null && !damageable.isDead;
#endif
    }

    private static bool IsWeakTroll(Troll troll)
    {
#if IL2CPP
        return troll._type == EnemyType.TrollWeak;
#else
        return troll.Type == EnemyType.TrollWeak;
#endif
    }

    private static void RegisterCounterTroll(int id, TrollState state)
    {
        if (!ActiveCounterTrolls.TryGetValue(id, out var old) || !ReferenceEquals(old, state))
        {
#if IL2CPP && (BIE || ANDROID)
            IntPtr pointer = state.Troll.Pointer;
#endif
            RemoveCounterTroll(id);
            ActiveCounterTrolls[id] = state;
#if IL2CPP && (BIE || ANDROID)
            state.CounterPointer = pointer;
            ActiveCounterTrollsByPtr[pointer] = state.Troll;
#endif
            UnboundCounterTrolls.Add(state);
        }
        RefreshCounterCondition(state);
    }

    private static void RemoveCounterTroll(int id)
    {
        if (!ActiveCounterTrolls.Remove(id, out var state)) return;
#if IL2CPP && (BIE || ANDROID)
        ActiveCounterTrollsByPtr.Remove(state.CounterPointer);
        state.CounterPointer = IntPtr.Zero;
#endif
        UnindexCounterCondition(state);
    }

    private static void UnindexCounterCondition(TrollState state)
    {
        IntPtr key = state.ConditionPointer;
        if (key == IntPtr.Zero) UnboundCounterTrolls.Remove(state);
        else if (CounterTrollsByCondition.TryGetValue(key, out var bucket))
        {
            bucket.Remove(state);
            if (bucket.Count == 0) CounterTrollsByCondition.Remove(key);
        }
        state.ConditionPointer = IntPtr.Zero;
    }

    private static void RefreshCounterCondition(TrollState state)
        => BindCounterCondition(state, state.Troll.TargetPrioritySearchConditionDelegate?.Pointer ?? IntPtr.Zero);

    private static void BindCounterCondition(TrollState state, IntPtr key)
    {
        if (key == state.ConditionPointer) return;
        UnindexCounterCondition(state);
        state.ConditionPointer = key;
        if (key == IntPtr.Zero) UnboundCounterTrolls.Add(state);
        else
        {
            if (!CounterTrollsByCondition.TryGetValue(key, out var bucket))
                CounterTrollsByCondition.Add(key, bucket = new List<TrollState>(1));
            bucket.Add(state);
        }
    }

    private static TrollState FindCallingCounterTroll(float position, float range,
        TargetCacher.SearchConditionDelegate condition,
        TargetCacher.SearchConditionDelegate ignore)
    {
        if (condition is null || ignore is null) return null;
        IntPtr key = condition.Pointer;
        if (key == IntPtr.Zero) return null;

        // Only visit pending bindings. Bind removes the current item on success,
        // so reverse iteration is stable and an all-bound miss touches no actor.
        for (int i = UnboundCounterTrolls.Count - 1; i >= 0; i--)
        {
            TrollState state = UnboundCounterTrolls[i];
            if (IsUsable(state.Troll)) RefreshCounterCondition(state);
        }

        if (!CounterTrollsByCondition.TryGetValue(key, out var bucket)) return null;
        TrollState match = null;
        foreach (TrollState state in bucket)
        {
            try
            {
                Troll troll = state.Troll;
                if (!state.Active || !state.HasDesignation || !state.Designated
                    || !IsUsable(troll) || !IsWeakTroll(troll)
                    || !MatchesPriorityQuery(troll, position, range, condition, ignore)) continue;
                if (match != null) return null; // Both delegates and geometry collide: no exact caller.
                match = state;
            }
            catch (Exception exception)
            {
                LogErrorOnce("counter caller identification failed", exception);
            }
        }
        return match;
    }

    private static TargetInjectionState RentTargetInjection(TargetCacher cache)
    {
        var state = TargetInjectionPool.Count != 0 ? TargetInjectionPool.Pop() : new TargetInjectionState();
        state.Cache = cache;
        return state;
    }

    private static void ReturnTargetInjection(TargetInjectionState state)
    {
        if (state == null || state.Cache is null) return;
        try { RestoreTargets(state); }
        finally
        {
            state.Injected.Clear();
            state.Cache = null;
            state.Restored = false;
            if (TargetInjectionPool.Count < TargetInjectionPoolLimit) TargetInjectionPool.Push(state);
        }
    }

    private static void RestoreSquids(SquidFilterState state)
    {
        if (state == null || state.Restored) return;
        state.Restored = true;
        if (state.Manager == null || state.Removed.Count == 0) return;
        try
        {
            EnemyManager current = Managers.Inst?.enemies;
            if (current == null || current.Pointer != state.Manager.Pointer) return;

            var allEnemies = state.Manager.AllEnemies;
            foreach (Squid squid in state.Removed)
            {
                try
                {
                    if (IsUsable(squid) && !allEnemies.Contains(squid))
                        allEnemies.Add(squid);
                }
                catch (Exception exception)
                {
                    LogErrorOnce("one Squid candidate could not be restored", exception);
                }
            }
        }
        catch (Exception exception)
        {
            LogErrorOnce("Squid candidate restoration failed", exception);
        }
    }

    private static void RestoreTargets(TargetInjectionState state)
    {
        if (state == null || state.Restored) return;
        state.Restored = true;
        if (state.Cache == null) return;
        try
        {
            foreach (Damageable damageable in state.Injected)
            {
                try { state.Cache.DeregisterPriorityTarget(damageable); }
                catch (Exception exception)
                {
                    LogErrorOnce("one priority target could not be restored", exception);
                }
            }
        }
        catch (Exception exception)
        {
            LogErrorOnce("priority target restoration failed", exception);
        }
    }

    [HarmonyPatch(typeof(Squid), nameof(Squid.OnEnable))]
    private static class SquidOnEnablePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Squid __instance)
        {
            try { ActiveSquids[__instance.GetInstanceID()] = __instance; }
            catch (Exception e) { LogErrorOnce("Squid registration failed", e); }
        }
    }

    [HarmonyPatch(typeof(Squid), nameof(Squid.OnDisable))]
    private static class SquidOnDisablePatch
    {
        [HarmonyPrefix]
        private static void Prefix(Squid __instance)
        {
            try { ActiveSquids.Remove(__instance.GetInstanceID()); }
            catch (Exception e) { LogErrorOnce("Squid deregistration failed", e); }
        }
    }

    [HarmonyPatch(typeof(FriendlyTroll), nameof(FriendlyTroll.Update))]
    private static class FriendlyTrollUpdatePatch
    {
        [HarmonyPrefix]
        private static void Prefix(FriendlyTroll __instance,
            out SquidFilterState __state)
        {
#if !ANDROID && BIE
            using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.TrollTarget);
#endif
            __state = null;
            try
            {
                if (!IsUsable(__instance) || __instance._fsm == null) return;
                RegisterFriendly(__instance);
                ApplyOrRestoreMovementProfile(__instance);
                if (!ModConfig.Enabled.Value) return;

                Damageable existingTarget = __instance._target;
#if IL2CPP
                if (Il2CppFastRead.IsLive(Il2CppFastRead.ComponentLookupOnRoot<Squid>(existingTarget)))
#else
                if (existingTarget != null && existingTarget.GetComponent<Squid>() != null)
#endif
                    __instance._target = null;

                if (ActiveSquids.Count == 0) return;
                EnemyManager manager = Managers.Inst?.enemies;
                if (manager == null || manager.AllEnemies == null) return;

                var allEnemies = manager.AllEnemies;
                var state = new SquidFilterState { Manager = manager };
                __state = state;
                foreach (Squid squid in ActiveSquids.Values)
                {
                    if (IsUsable(squid) && allEnemies.Contains(squid))
                        state.Removed.Add(squid);
                }

                foreach (Squid squid in state.Removed) allEnemies.Remove(squid);
                if (state.Removed.Count == 0) return;

                if (!_loggedSquidFilter)
                {
                    _loggedSquidFilter = true;
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                        $"[FriendlyTrollBalance] candidate-stage Squid filter active "
                        + $"({state.Removed.Count} excluded; CrownStealer remains valid).");
                }
            }
            catch (Exception exception)
            {
                RestoreSquids(__state);
                __state = null;
                LogErrorOnce("Squid candidate filtering failed", exception);
            }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception,
            SquidFilterState __state)
        {
#if !ANDROID && BIE
            using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.TrollTarget);
#endif
            RestoreSquids(__state);
            return __exception;
        }

        [HarmonyPostfix]
        private static void Postfix(SquidFilterState __state)
        {
#if !ANDROID && BIE
            using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.TrollTarget);
#endif
            RestoreSquids(__state);
        }
    }

    [HarmonyPatch(typeof(FriendlyTroll), nameof(FriendlyTroll.Init))]
    private static class FriendlyInitPatch
    {
        /// <summary>
        /// 新 life 边界：Init 前缀在原生初始化前释放本实例旧 entry——向仍存活的旧
        /// Damageable 归还自有位4、清回执并从 ActiveFriendlies 移除。这样池复用的
        /// 同一实例/同一指针进入新 life 时不会继承旧 owned 回执；随后后缀
        /// RegisterFriendly 按新 life 的原生 mask 重新登记（原位4=0 则不再拥有）。
        /// 同 life 后续的 ApplyData/DeserializeFromData 再登记是幂等的：claim 只
        /// 在位4仍在且未拥有时触发，此时位4已撤，不会重捕或虚构回执。
        /// </summary>
        [HarmonyPrefix]
        private static void Prefix(FriendlyTroll __instance)
        {
            ReleaseStaleFriendlyEntryOnInit(__instance);
        }

        [HarmonyPostfix]
        private static void Postfix(FriendlyTroll __instance)
        {
            RegisterFriendly(__instance);
            ApplyOrRestoreMovementProfile(__instance);
        }
    }

    [HarmonyPatch(typeof(FriendlyTroll), nameof(FriendlyTroll.ApplyData))]
    private static class FriendlyApplyDataPatch
    {
        [HarmonyPostfix]
        private static void Postfix(FriendlyTroll __instance)
        {
            RegisterFriendly(__instance);
            ApplyOrRestoreMovementProfile(__instance);
        }
    }

    [HarmonyPatch(typeof(FriendlyTroll), nameof(FriendlyTroll.DeserializeFromData))]
    private static class FriendlyDeserializePatch
    {
        [HarmonyPostfix]
        private static void Postfix(FriendlyTroll __instance)
        {
            RegisterFriendly(__instance);
            ApplyOrRestoreMovementProfile(__instance);
        }
    }

    [HarmonyPatch(typeof(FriendlyTroll), nameof(FriendlyTroll.ResetAndDespawn))]
    private static class FriendlyResetPatch
    {
        [HarmonyPrefix]
        private static void Prefix(FriendlyTroll __instance)
        {
            RestoreFriendlyInvulnerability(__instance);
            RestoreMovementProfile(__instance);
            DeregisterFriendly(__instance);
        }
    }

    private static void RestoreFriendlyInvulnerability(FriendlyTroll friendly)
    {
        if (friendly == null) return;

        try
        {
            int id = friendly.GetInstanceID();
            if (ActiveFriendlies.TryGetValue(id, out FriendlyEntry entry)
                && entry.Troll != null
                && entry.Troll.Pointer == friendly.Pointer)
            {
                RestoreFriendlyInvulnerability(entry);
            }
        }
        catch { }
    }

    private static void RestoreMovementProfile(FriendlyTroll friendly)
    {
        if (friendly == null) return;

        try
        {
            int id = friendly.GetInstanceID();
            if (!FriendlyMovementProfiles.TryGetValue(id,
                    out FriendlyMovementProfile profile)
                || profile.Troll == null || profile.Troll.Pointer != friendly.Pointer
                || !profile.Enhanced)
                return;

            friendly._runSpeed = profile.RunSpeed;
            friendly._maxAttackDistance = profile.MaxAttackDistance;
            profile.Enhanced = false;
        }
        catch (Exception exception)
        {
            LogErrorOnce("movement profile restoration failed", exception);
        }
    }

    [HarmonyPatch(typeof(Troll), nameof(Troll.OnEnable))]
    private static class TrollOnEnablePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Troll __instance)
        {
            try
            {
                TrollState state = GetTrollState(__instance);
                state.Active = true;
                state.HasDesignation = false;
                state.Designated = false;
                state.IdentityHash = 0u;
                state.NetId = -1;
                state.DamageLogged = false;
                state.Behaviour = null;
                state.Mover = null;
                state.PursuitSteered = false;
                RemoveCounterTroll(__instance.GetInstanceID());
            }
            catch (Exception e) { LogErrorOnce("Troll activation reset failed", e); }
        }
    }

    [HarmonyPatch(typeof(Troll), nameof(Troll.OnDisable))]
    private static class TrollOnDisablePatch
    {
        [HarmonyPrefix]
        private static void Prefix(Troll __instance)
        {
            try
            {
                TrollState state = GetTrollState(__instance);
                state.Active = false;
                state.HasDesignation = false;
                state.Designated = false;
                state.IdentityHash = 0u;
                state.NetId = -1;
                state.DamageLogged = false;
                state.Behaviour = null;
                state.Mover = null;
                state.PursuitSteered = false;
                int id = __instance.GetInstanceID();
                RemoveCounterTroll(id);
                TrollStates.Remove(id);
            }
            catch (Exception e) { LogErrorOnce("Troll deactivation reset failed", e); }
        }
    }

    [HarmonyPatch(typeof(EnemyBlueprint), nameof(EnemyBlueprint.Instantiate))]
    private static class EnemyBlueprintInstantiatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(EnemyBlueprint __instance, Enemy __result)
        {
            if (!ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth
                || __instance == null || __instance.type != EnemyType.TrollWeak
                || __result == null)
                return;
            try
            {
                Troll troll = __result.GetComponent<Troll>();
                if (troll != null && IsWeakTroll(troll))
                    DesignateFromStableIdentity(troll);
            }
            catch (Exception e) { LogErrorOnce("spawn-time designation failed", e); }
        }
    }

    [HarmonyPatch(typeof(Troll), nameof(Troll.ApplyData))]
    private static class TrollApplyDataPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Troll __instance)
        {
            if (ModConfig.Enabled.Value && NetworkBigBoss.HasWorldAuth)
                DesignateFromStableIdentity(__instance);
        }
    }

    [HarmonyPatch(typeof(Troll), nameof(Troll.HandleAuthorityChange))]
    private static class TrollAuthorityPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Troll __instance, bool newAuthorityState)
        {
#if IL2CPP
            try
            {
                // Check the wrapper without invoking Unity equality on an unverified native receiver.
                if (__instance is null) return;
                IntPtr pointer = __instance.Pointer;
                if (pointer == IntPtr.Zero) return;

                IntPtr expectedClass = Il2CppClassPointerStore<Troll>.NativeClassPtr;
                if (expectedClass == IntPtr.Zero)
                {
                    System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Troll).TypeHandle);
                    expectedClass = Il2CppClassPointerStore<Troll>.NativeClassPtr;
                }
                if (expectedClass == IntPtr.Zero) return;

                IntPtr actualClass = IL2CPP.il2cpp_object_get_class(pointer);
                if (actualClass == IntPtr.Zero || (actualClass != expectedClass
                    && !IL2CPP.il2cpp_class_is_assignable_from(expectedClass, actualClass))) return;
            }
            catch (Exception e)
            {
                TryLogErrorOnce("Troll authority change native class check failed", e);
                return;
            }
#endif
            if (ModConfig.Enabled.Value && newAuthorityState)
                DesignateFromStableIdentity(__instance);
        }
    }

#if IL2CPP && (BIE || ANDROID)
    internal static void InstallNativeDetours()
    {
        if (_chargeInstallAttempted) return;
        _chargeInstallAttempted = true;
        NativeDetourHelper.TryInstall<TrollFindPriorityNative>(ChargeTarget, FindPriorityCallback, out _origFindPriority);
    }

    private static byte FindPriorityCallback(IntPtr instance, IntPtr targetPtrRef, IntPtr methodInfo)
    {
#if ANDROID
        try
        {
            if (_origFindPriority == null)
            {
                if (targetPtrRef != IntPtr.Zero) Marshal.WriteIntPtr(targetPtrRef, IntPtr.Zero);
                return 0;
            }
            if (!NativeDetourHelper.AndroidCallbacksEnabled)
                return _origFindPriority(instance, targetPtrRef, methodInfo);
            return RunFindPriority(instance, targetPtrRef, methodInfo);
        }
        catch (Exception ex)
        {
            // Native FindPriorityChargeTarget zeroes out target on false; never let managed exceptions unwind across ARM64.
            if (targetPtrRef != IntPtr.Zero)
                try { Marshal.WriteIntPtr(targetPtrRef, IntPtr.Zero); } catch { }
            try { KingdomEnhancedPlugin.Instance?.LogSource.LogError(ex); } catch { }
            return 0;
        }
    }

    private static byte RunFindPriority(IntPtr instance, IntPtr targetPtrRef, IntPtr methodInfo)
    {
#endif
        bool previousUntracked = _untrackedChargeCaller;
        if (ActiveFriendlies.Count == 0 || ActiveCounterTrollsByPtr.Count == 0
            || !ActiveCounterTrollsByPtr.TryGetValue(instance, out Troll troll))
        {
            // Preserve the explicit caller boundary, including queries nested inside a counter's call.
            _untrackedChargeCaller = true;
            try { return _origFindPriority(instance, targetPtrRef, methodInfo); }
            finally { _untrackedChargeCaller = previousUntracked; }
        }

        _chargeCallers ??= new Troll[4];
        if (_chargeCallerDepth == _chargeCallers.Length)
            Array.Resize(ref _chargeCallers, _chargeCallerDepth * 2);
        _chargeCallers[_chargeCallerDepth++] = troll;
        _untrackedChargeCaller = false;
        try { return _origFindPriority(instance, targetPtrRef, methodInfo); }
        finally
        {
            _chargeCallers[--_chargeCallerDepth] = null;
            _untrackedChargeCaller = previousUntracked;
        }
    }
#endif

#if !IL2CPP || (!BIE && !ANDROID)
    [HarmonyPatch(typeof(Troll), "FindPriorityChargeTarget")]
    private static class ChargeCallerPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Troll __instance, out int __state)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.TrollTarget);
#endif
            __state = 0;
            _chargeCallers ??= new Troll[4];
            if (_chargeCallerDepth == _chargeCallers.Length)
                Array.Resize(ref _chargeCallers, _chargeCallerDepth * 2);
            _chargeCallers[_chargeCallerDepth++] = __instance;
            __state = _chargeCallerDepth;
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, int __state)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.TrollTarget);
#endif
            if (__state != 0)
            {
                _chargeCallerDepth = __state - 1;
                _chargeCallers[_chargeCallerDepth] = null;
            }
            return __exception;
        }
    }
#endif

    [HarmonyPatch(typeof(TargetCacher), nameof(TargetCacher.GetClosestPriorityTargetWithinRange))]
    private static class PriorityTargetPatch
    {
        [HarmonyPrefix]
        private static void Prefix(TargetCacher __instance, float pos, float range,
            TargetCacher.SearchConditionDelegate conditionDelegate,
            TargetCacher.SearchConditionDelegate ignoreDelegate,
            out TargetInjectionState __state)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.TrollTarget);
#endif
            __state = null;
#if IL2CPP && (BIE || ANDROID)
            if (_untrackedChargeCaller) return;
#endif
            if (ActiveFriendlies.Count == 0 || ActiveCounterTrolls.Count == 0
                || conditionDelegate is null || ignoreDelegate is null
                || !ModConfig.Enabled.Value) return;
#if IL2CPP
            if (!FriendlyTrollDisguise.HasWorldAuthForTargeting()) return;
#else
            if (!NetworkBigBoss.HasWorldAuth) return;
#endif

            bool useSharedStale = false;
            try
            {
                Troll troll;
                TrollState trollState;
                if (_chargeCallerDepth != 0)
                {
                    troll = _chargeCallers[_chargeCallerDepth - 1];
#if IL2CPP
                    if (!Il2CppFastRead.IsLive(troll)
                        || !ActiveCounterTrolls.TryGetValue(Il2CppFastRead.InstanceId(troll), out trollState)
                        || !trollState.Active || !trollState.HasDesignation || !trollState.Designated
                        || !Il2CppFastRead.IsLive(trollState.Troll) || trollState.Troll.Pointer != troll.Pointer
#else
                    if (troll == null
                        || !ActiveCounterTrolls.TryGetValue(troll.GetInstanceID(), out trollState)
                        || !trollState.Active || !trollState.HasDesignation || !trollState.Designated
                        || trollState.Troll == null || trollState.Troll.Pointer != troll.Pointer
#endif
                        || !IsUsable(troll) || !IsWeakTroll(troll)) return;
                    // The explicit caller also covers a delegate initialized/replaced
                    // after designation, before the next registry maintenance pass.
                    if (!MatchesPriorityQuery(troll, pos, range, conditionDelegate, ignoreDelegate)) return;
                    BindCounterCondition(trollState, conditionDelegate.Pointer);
                }
                else
                {
                    trollState = FindCallingCounterTroll(pos, range, conditionDelegate, ignoreDelegate);
                    if (trollState == null) return;
                    troll = trollState.Troll;
                }
                if (LoggedTargetQueries.Add(trollState.IdentityHash))
                {
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                        $"[FriendlyTrollDiag] stage=counter-query net={trollState.NetId} "
                        + $"hash=0x{trollState.IdentityHash:X8} range={range:F2} "
                        + $"activeFriendlies={ActiveFriendlies.Count}.");
                }

                useSharedStale = !_staleFriendlyIdsInUse;
                if (useSharedStale) _staleFriendlyIdsInUse = true;
                var stale = useSharedStale ? StaleFriendlyIds : new List<int>();
                foreach (KeyValuePair<int, FriendlyEntry> pair in ActiveFriendlies)
                {
                    FriendlyEntry entry = pair.Value;
                    if (entry.ReleasePending || entry.RemovalDue) continue;

                    Damageable damageable = entry.Damageable;
                    if (!IsUsable(entry.Troll) || !IsLiveDamageable(damageable))
                    {
                        stale.Add(pair.Key);
                        continue;
                    }

                    if (Mathf.Abs(TargetX(entry.Troll) - pos) > range
                        || FriendlyTrollDisguise.IsProtected(entry.Troll)
                        || !damageable.IsDamagedBy(troll.damageSource)
                        || __instance._trollPriorityTargets.Contains(damageable))
                        continue;

                    __state ??= RentTargetInjection(__instance);
                    __instance.RegisterPriorityTarget(damageable);
                    __state.Injected.Add(damageable);
                }

                foreach (int id in stale)
                {
                    if (ActiveFriendlies.TryGetValue(id, out FriendlyEntry entry))
                        RemoveFriendlyEntry(id, entry);
                }
                if (__state == null) return;

                if (LoggedTargetInjections.Add(trollState.IdentityHash))
                {
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                        $"[FriendlyTrollDiag] stage=friendly-injected net={trollState.NetId} "
                        + $"hash=0x{trollState.IdentityHash:X8} "
                        + $"targets={__state.Injected.Count}.");
                }
            }
            catch (Exception exception)
            {
                ReturnTargetInjection(__state);
                __state = null;
                LogErrorOnce("friendly priority injection failed", exception);
            }
            finally
            {
                if (useSharedStale)
                {
                    StaleFriendlyIds.Clear();
                    _staleFriendlyIdsInUse = false;
                }
            }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception,
            TargetInjectionState __state)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.TrollTarget);
#endif
            // The postfix still owns the lease until the finalizer runs, so a
            // nested query cannot rent state that either hook has yet to consume.
            ReturnTargetInjection(__state);
            return __exception;
        }


        [HarmonyPostfix]
        private static void Postfix(TargetInjectionState __state)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.TrollTarget);
#endif
            RestoreTargets(__state);
        }
    }

}

/// <summary>
/// Scaled-time, authority-only steering and reconciliation bridge.
/// </summary>
public sealed class FriendlyTrollPursuitCoordinator : MonoBehaviour
{
    private bool _sleeping;

#if IL2CPP
    public FriendlyTrollPursuitCoordinator(IntPtr pointer) : base(pointer) { }
#endif

    internal void Wake()
    {
        if (!enabled) enabled = true;
    }

    internal void Sleep()
    {
        // Unity calls OnDisable synchronously when the enabled setter deactivates
        // this behaviour. Keep the guard scoped to that call.
        _sleeping = true;
        try { enabled = false; }
        finally { _sleeping = false; }
    }

    private void Update()
    {
        PatchDivine_FriendlyTroll.TickPursuit(this);
    }

    public void OnDisable()
    {
        if (!_sleeping) PatchDivine_FriendlyTroll.DisablePursuitCoordinator(this);
    }

    private void OnDestroy() => PatchDivine_FriendlyTroll.DisablePursuitCoordinator(this);
}
