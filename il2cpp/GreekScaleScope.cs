using System;
using System.Collections.Generic;
using UnityEngine;
#if IL2CPP
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine.Rendering;
#endif

namespace KingdomEnhancedMod;

/// <summary>Owns only our scale writes. Scope follows the current world, never an actor's origin.</summary>
internal static class GreekScaleScope
{
    private enum Scope { Unknown, Inactive, Active }
    private enum Liveness { Alive, Missing, Deferred }
    // Wallets hold all-world requests directly. Actor overrides keep their historical scope.
    internal enum RequestScope { GreekOnly, EgyptOnly, EnabledAllWorlds }
    private const int EgyptBiomeIndex = 6;
    internal readonly record struct Identity(IntPtr Pointer, int Id, IntPtr ObjectPointer, int ObjectId);
    internal sealed class Request
    {
        internal Transform Target;
        internal Identity Key;
        internal RequestScope Scope;
        internal Vector3 Desired, Original, Written;
        internal int Axes, Owned;
        internal bool HasCustomRoleY;
        internal float CustomRoleY;
        internal bool CustomRoleMoverOnly;
        internal RequestScope EffectiveScope => HasCustomRoleY ? RequestScope.EnabledAllWorlds : Scope;
        internal int EffectiveAxes => HasCustomRoleY ? 2 : Axes;
        internal float EffectiveY => HasCustomRoleY ? CustomRoleY : Desired.y;
        internal Vector3 NativeBaseline;
        internal int NativeBaselineAxes;
        // Wallet coins use a one-shot correction: no lease survives success.
        internal bool OneShot;
        internal Vector3 OneShotBefore;
        internal IntPtr MoverPointer;
        internal int MoverId;
        internal Mover Mover;
#if IL2CPP
        internal IntPtr EngineMoverPointer;
        internal IntPtr EngineTargetPointer;
#endif
#if IL2CPP || MONO
        internal IntPtr NoEmbarkeeRootPtr;
        internal int NextEmbarkProbeFrame;
#endif
        internal Embarkee Embarkee;
        internal int NextLateRetryFrame;
        internal PendingWrite? Pending;
    }
    internal struct PendingWrite
    {
        internal Vector3 Result, Original, Written;
        internal int Owned;
    }

    private static readonly Dictionary<Identity, Request> Requests = new();
    private static readonly Dictionary<IntPtr, Request> ByMoverPointer = new();
    private static readonly Dictionary<IntPtr, Request> ActiveMoverDemands = new();
#if MONO && BIE6
    private static readonly Dictionary<Mover, Request> ActiveMoverDemandsRef = new(MonoRefEqualityComparer<Mover>.Instance);
#endif
    private static readonly Dictionary<IntPtr, Request> CustomMovers = new();
    private static readonly List<Request> LateSnapshot = new();
    private static bool _maintainingRegisteredY;
#if (IL2CPP || MONO) && !ANDROID
    private static bool _customDriverPending;
    private static int _nextCustomDriverRetryFrame;
#endif
    private static Scope _lastGreekScope = Scope.Unknown;
    private static Scope _lastEgyptScope = Scope.Unknown;
    private static Scope _lastEnabledScope = Scope.Unknown;
    private static int _nextPruneFrame;
    private static int _nextRetryFrame;
    private static bool _pending;
    private static bool? _lastLateEnabled;
#if !IL2CPP && !BIE && !ANDROID
    internal static Func<float> TestTimeScale { get; set; }
#endif
    private static bool _loggedFailure, _loggedWrite, _loggedScopeConflict;
    public static bool IsActive => CurrentScope(RequestScope.GreekOnly) == Scope.Active;
    public static bool IsEnabledAllWorldsActive => CurrentScope(RequestScope.EnabledAllWorlds) == Scope.Active;
    internal static bool HasMoverScaleDemand => ActiveMoverDemands.Count != 0;

    internal static bool TryGetActiveScaleRequest(IntPtr moverPtr, out Request request)
        => ActiveMoverDemands.TryGetValue(moverPtr, out request);

#if MONO && BIE6
    internal static bool TryGetActiveScaleRequest(Mover mover, out Request request)
    {
        request = null;
        return mover is not null && ActiveMoverDemandsRef.TryGetValue(mover, out request);
    }
#endif

    private static void RemoveMoverDemand(IntPtr pointer)
    {
#if MONO && BIE6
        if (ActiveMoverDemands.Remove(pointer, out var old)) ActiveMoverDemandsRef.Remove(old.Mover);
#else
        ActiveMoverDemands.Remove(pointer);
#endif
    }

    private static void RefreshMoverDemand(Request request)
    {
        IntPtr pointer = request.MoverPointer;
        if (pointer == IntPtr.Zero) return;
        bool needsDispatch = request.Pending != null || ((request.Owned & 2) != 0 && request.EffectiveY != 1f);
        if (!needsDispatch)
        {
            RemoveMoverDemand(pointer);
            return;
        }
#if BIE || ANDROID
        bool first = ActiveMoverDemands.Count == 0;
#endif
        if (ActiveMoverDemands.TryGetValue(pointer, out var old))
        {
#if MONO && BIE6
            if (old.Mover is not null) ActiveMoverDemandsRef.Remove(old.Mover);
#endif
        }
        ActiveMoverDemands[pointer] = request;
#if MONO && BIE6
        if (request.Mover is not null) ActiveMoverDemandsRef[request.Mover] = request;
#endif
#if BIE || ANDROID
        if (first) EntityUpdateDispatch.NotifyMoverDemand();
#endif
    }
    internal static bool IsEgyptScaleBiome()
    {
#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
        return ReadBiomeIndex() == EgyptBiomeIndex;
#else
        return false;
#endif
    }

    private static Scope CurrentScope(RequestScope requestScope)
    {
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
        if (requestScope == RequestScope.EgyptOnly) return Scope.Inactive;
#endif
        try
        {
            if (ModConfig.Enabled == null) return Scope.Unknown;
            if (!ModConfig.Enabled.Value) return Scope.Inactive;
            // All-world ownership follows the mod switch only; loading worlds keep
            // their retained ownership while the switch is unknown.
            if (requestScope == RequestScope.EnabledAllWorlds) return Scope.Active;
            return ScopeForBiome(requestScope, ReadBiomeIndex());
        }
        catch (Exception e) { ReportFailure(e); return Scope.Unknown; }
    }

    private static int ReadBiomeIndex()
    {
        try
        {
#if IL2CPP
            return Il2CppFastRead.BiomeIndex();
#else
            return BiomeHolder.Inst?.BiomeIndex ?? -1;
#endif
        }
        catch (Exception e) { ReportFailure(e); return -1; }
    }

    private static Scope ScopeForBiome(RequestScope requestScope, int index)
    {
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
        if (requestScope == RequestScope.EgyptOnly) return Scope.Inactive;
#endif
        if (index < 0) return Scope.Unknown;
#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
        if (requestScope == RequestScope.EgyptOnly)
            return index == EgyptBiomeIndex && index != BiomeHolder.GreeceBiomeIndex ? Scope.Active : Scope.Inactive;
#endif
        return index == BiomeHolder.GreeceBiomeIndex ? Scope.Active : Scope.Inactive;
    }

    private static void ReportScopeConflict(Transform target)
    {
        if (_loggedScopeConflict) return;
        _loggedScopeConflict = true;
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
            "[ScaleScope] Conflicting scope ignored for " + (target != null ? target.gameObject.name : "null"));
    }

    private static void ReportFailure(Exception error)
    {
        if (_loggedFailure) return;
        _loggedFailure = true;
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[ScaleScope] Native access deferred; retaining ownership for retry: " + error.GetType().Name);
    }

    private static bool Identify(Transform target, out Identity key)
        => Inspect(target, out key) == Liveness.Alive;

    private static Liveness Inspect(Transform target, out Identity key)
        => Inspect(target, out key, false, out _, out _);

    private static Liveness Inspect(Transform target, out Identity key, bool readActive, out bool active,
        out IntPtr rootEngine, bool measureLate = false)
    {
        key = default;
        active = false;
        rootEngine = IntPtr.Zero;
        try
        {
            // Scene-invalid objects are shared resource assets, not runtime clones.
#if IL2CPP
            if (!Il2CppFastRead.IsLive(target) || target.Pointer == IntPtr.Zero) return Liveness.Missing;
            if (Il2CppFastRead.TryReadComponentRoot(target, readActive,
                out var goPtr, out int goId, out bool validScene, out active, out rootEngine))
            {
#if !ANDROID && BIE
                if (measureLate) PatchDiag_FrameWatch.ScaleLateInterval.InspectFast++;
#endif
                if (!validScene) return Liveness.Missing;
                key = new Identity(target.Pointer, Il2CppFastRead.InstanceId(target), goPtr, goId);
                return Liveness.Alive;
            }
#if !ANDROID && BIE
            if (measureLate) PatchDiag_FrameWatch.ScaleLateInterval.InspectSlow++;
#endif
            var go = target.gameObject;
            if (!Il2CppFastRead.IsLive(go) || !go.scene.IsValid()) return Liveness.Missing;
            key = new Identity(target.Pointer, Il2CppFastRead.InstanceId(target), go.Pointer, Il2CppFastRead.InstanceId(go));
            active = readActive && Il2CppFastRead.ActiveInHierarchy(go);
#else
            if (target == null || target.Pointer == IntPtr.Zero) return Liveness.Missing;
#if !ANDROID && BIE
            if (measureLate) PatchDiag_FrameWatch.ScaleLateInterval.InspectSlow++;
#endif
            var go = target.gameObject;
            if (go == null || !go.scene.IsValid()) return Liveness.Missing;
            key = new Identity(target.Pointer, target.GetInstanceID(), go.Pointer, go.GetInstanceID());
            active = readActive && go.activeInHierarchy;
#endif
            return Liveness.Alive;
        }
        catch (Exception e) { ReportFailure(e); return Liveness.Deferred; }
    }

    private static Request Get(Transform target, RequestScope requestScope)
    {
        if (!Identify(target, out var key)) return null;
        if (!Requests.TryGetValue(key, out var request))
        {
            request = new Request
            {
                Target = target,
                Key = key,
                Scope = requestScope,
#if IL2CPP
                EngineTargetPointer = target.m_CachedPtr,
#endif
            };
            Requests.Add(key, request);
        }
        else if (request.Scope != requestScope)
        {
            if (request.HasCustomRoleY && request.Axes == 0 && requestScope != RequestScope.EnabledAllWorlds)
            {
                // A custom-only actor has no historical scope until its first calibration.
                request.Scope = requestScope;
                return request;
            }
            // A transform owns exactly one scope. Never let an unrelated caller
            // silently widen or narrow an existing lease.
            ReportScopeConflict(target);
            return null;
        }
        return request;
    }

    public static void ApplyY(Transform target, float y)
    {
#if IL2CPP
        // Knight style commits/strips pass through these scale lifecycle calls.
        Il2CppFastRead.InvalidateKnightStyles();
#endif
        ApplyY(target, y, RequestScope.GreekOnly);
    }

    public static void ApplyYEgypt(Transform target, float y)
        => ApplyY(target, y, RequestScope.EgyptOnly);

    private static void ApplyY(Transform target, float y, RequestScope requestScope)
    {
        var request = Get(target, requestScope);
        if (request == null) return;
        request.Desired.y = y;
        request.Axes |= 2;
        request.NativeBaselineAxes &= ~2;
        Reconcile(request, CurrentScope(request.EffectiveScope));
    }

    internal static void ApplyCustomRoleY(Transform target, Mover mover, float y)
    {
        if (!float.IsFinite(y) || !Identify(target, out var key)) return;
        if (!Requests.TryGetValue(key, out var request))
        {
            request = new Request
            {
                Target = target,
                Key = key,
                Scope = RequestScope.GreekOnly,
#if IL2CPP
                EngineTargetPointer = target.m_CachedPtr,
#endif
            };
            Requests.Add(key, request);
        }
        else if (request.Scope == RequestScope.EnabledAllWorlds || request.OneShot
            || ((request.Axes | request.Owned | (request.Pending?.Owned ?? 0)) & ~2) != 0)
        {
            ReportScopeConflict(target);
            return;
        }

        request.HasCustomRoleY = true;
        request.CustomRoleY = y;
        try
        {
            if (mover != null && mover.Pointer != IntPtr.Zero && mover.transform?.Pointer == key.Pointer)
            {
                bool customOnly = request.MoverPointer != mover.Pointer || request.CustomRoleMoverOnly;
                BindMover(request, mover);
                request.CustomRoleMoverOnly = customOnly;
            }
            else if (request.MoverPointer != IntPtr.Zero)
            {
                CustomMovers[request.MoverPointer] = request;
            }
        }
        catch (Exception e) { ReportFailure(e); }
#if (IL2CPP || MONO) && !ANDROID
        RequireLateScaleDriver();
#endif
        Reconcile(request, CurrentScope(request.EffectiveScope), identityVerified: true);
    }

    internal static void ClearCustomRoleY(Transform target)
    {
        if (!Identify(target, out var key) || !Requests.TryGetValue(key, out var request)
            || !request.HasCustomRoleY) return;
        request.HasCustomRoleY = false;
        if (request.MoverPointer != IntPtr.Zero
            && CustomMovers.TryGetValue(request.MoverPointer, out var customEntry)
            && ReferenceEquals(customEntry, request))
            CustomMovers.Remove(request.MoverPointer);
        if (request.CustomRoleMoverOnly) UnbindMover(request);
        Scope scope = request.Axes == 0 ? Scope.Inactive : CurrentScope(request.Scope);
        if (Reconcile(request, scope, identityVerified: true)) RemoveIfFinished(request);
    }

#if (IL2CPP || MONO) && !ANDROID
    private static void RequireLateScaleDriver()
    {
        if (ScaleRegistryHolder.Instance != null) return;
        _customDriverPending = true;
        EnsureCustomRoleDriver();
    }

    private static void EnsureCustomRoleDriver()
    {
        if (!_customDriverPending || Il2CppFastRead.FrameCount() < _nextCustomDriverRetryFrame) return;
        try
        {
            ScaleRegistryHolder.EnsureCreated();
            _customDriverPending = false;
        }
        catch (Exception e)
        {
            _nextCustomDriverRetryFrame = Il2CppFastRead.FrameCount() + 30;
            ReportFailure(e);
        }
    }
#endif

    public static void ApplyScale(Transform target, Vector3 scale)
        => ApplyScale(target, scale, RequestScope.GreekOnly, false, default);

    public static void ApplyScale(Transform target, Vector3 scale, Vector3 nativeBaseline)
        => ApplyScale(target, scale, RequestScope.GreekOnly, true, nativeBaseline);

    /// <summary>Wallet-only ownership: applies in every world whenever the mod is enabled.</summary>
    public static void ApplyScaleAllWorlds(Transform target, Vector3 scale)
        => ApplyScale(target, scale, RequestScope.EnabledAllWorlds, false, default);

    /// <summary>Wallet root/container: own X/Y only, leaving the authored Z untouched.</summary>
    public static void ApplyScaleXyAllWorlds(Transform target, Vector3 scale)
    {
        var request = Get(target, RequestScope.EnabledAllWorlds);
        if (request == null) return;
        request.Desired.x = scale.x;
        request.Desired.y = scale.y;
        request.Axes = 3;
        request.NativeBaselineAxes = 0;
        Reconcile(request, CurrentScope(RequestScope.EnabledAllWorlds));
    }

    private static void ApplyScale(Transform target, Vector3 scale, RequestScope requestScope,
        bool hasBaseline, Vector3 nativeBaseline)
    {
        var request = Get(target, requestScope);
        if (request == null) return;
        request.Desired = scale;
        request.Axes = 7;
        request.NativeBaseline = nativeBaseline;
        request.NativeBaselineAxes = hasBaseline ? 7 : 0;
        Reconcile(request, CurrentScope(requestScope));
    }

    /// <summary>
    /// One proven wallet-coin correction. It owns nothing after success: no desired
    /// value survives off/on, and each new proof supplies its own native baseline.
    /// </summary>
    public static void ApplyOneShotAllWorlds(Transform target, Vector3 scale, Vector3 nativeBaseline)
    {
        var request = Get(target, RequestScope.EnabledAllWorlds);
        if (request == null) return;
        if (!request.OneShot && (request.Axes != 0 || request.Owned != 0 || request.Pending != null))
        {
            // Bag root/container hold persistent leases; never convert one silently.
            ReportScopeConflict(target);
            return;
        }
        Vector3 current;
        try { current = target.localScale; }
        catch (Exception e)
        {
            // Without the incoming value there is no proof; never guess on retry.
            ReportFailure(e);
            FinishOneShot(request);
            RemoveIfFinished(request);
            return;
        }
        // A fresh complete proof replaces any previous one-shot baseline/target.
        request.OneShot = true;
        request.OneShotBefore = current;
        request.Desired = scale;
        request.Original = nativeBaseline;
        request.NativeBaseline = nativeBaseline;
        request.NativeBaselineAxes = 7;
        request.Axes = 7;
        request.Owned = 0;
        request.Pending = null;
        RefreshMoverDemand(request);
        if (Reconcile(request, CurrentScope(RequestScope.EnabledAllWorlds))) RemoveIfFinished(request);
    }

    private static void RemoveIfFinished(Request request)
    {
        if (request.EffectiveAxes == 0 && request.Owned == 0 && request.Pending == null)
            RemoveRequest(request);
    }

    private static void RemoveRequest(Request request)
    {
        if (!Requests.TryGetValue(request.Key, out var current) || !ReferenceEquals(current, request)) return;
        Requests.Remove(request.Key);
        UnbindMover(request);
    }

    private static void UnbindMover(Request request)
    {
        if (ByMoverPointer.TryGetValue(request.MoverPointer, out var current) && ReferenceEquals(current, request))
        {
            ByMoverPointer.Remove(request.MoverPointer);
            RemoveMoverDemand(request.MoverPointer);
        }
        if (CustomMovers.TryGetValue(request.MoverPointer, out var custom) && ReferenceEquals(custom, request))
            CustomMovers.Remove(request.MoverPointer);
        request.MoverPointer = IntPtr.Zero;
        request.MoverId = 0;
        request.Mover = null;
        request.CustomRoleMoverOnly = false;
#if IL2CPP
        request.EngineMoverPointer = IntPtr.Zero;
        request.NoEmbarkeeRootPtr = IntPtr.Zero;
        request.NextEmbarkProbeFrame = 0;
#endif
        request.Embarkee = null;
    }

    /// <summary>
    /// For coin visuals whose initial local scale already inherited our enlarged bag.
    /// The caller supplies a verified native prefab/container baseline; existing owned
    /// axes retain their original. Foreign requests never write this baseline directly.
    /// </summary>
    public static void ApplyInheritedScale(Transform target, Vector3 scale, Vector3 nativeBaseline)
    {
        var request = Get(target, RequestScope.GreekOnly);
        if (request == null) return;
        Vector3 current = target.localScale;
        ResolvePending(request, current);
        for (int axis = 0; axis < 3; axis++)
        {
            int bit = 1 << axis;
            if ((request.Owned & bit) != 0) continue;
            request.Original[axis] = nativeBaseline[axis];
            request.Written[axis] = current[axis];
            request.Owned |= bit;
        }
        request.Desired = scale;
        request.Axes = 7;
        request.NativeBaseline = nativeBaseline;
        request.NativeBaselineAxes = 7;
        RefreshMoverDemand(request);
        Reconcile(request, CurrentScope(RequestScope.GreekOnly));
    }

    // Register is deliberately deferred: Worker historically writes 1.175 at enable,
    // then its existing Mover guard uses 1.2. Keep that sequence unchanged.
    internal static void Register(Mover mover, float y)
        => Register(mover, y, RequestScope.GreekOnly);

    internal static void RegisterEgypt(Mover mover, float y)
    {
        Register(mover, y, RequestScope.EgyptOnly);
#if (IL2CPP || MONO) && !ANDROID
        // Anubis registers directly instead of going through ScaleRegistryHolder.Register.
        // Egypt-only sessions must still get the existing LateUpdate driver.
        if (mover != null) RequireLateScaleDriver();
#endif
    }

    private static void Register(Mover mover, float y, RequestScope requestScope)
    {
        if (mover == null || mover.Pointer == IntPtr.Zero) return;
        var request = Get(mover.transform, requestScope);
        if (request == null) return;
        BindMover(request, mover, y);
        request.CustomRoleMoverOnly = false;
        Scope scope = CurrentScope(request.EffectiveScope);
        if (scope != Scope.Active) Reconcile(request, scope);
    }

    private static void BindMover(Request request, Mover mover, float? calibration = null)
    {
        IntPtr pointer = mover.Pointer;
        int id = mover.GetInstanceID();
        if (request.MoverPointer != pointer || request.MoverId != id
#if MONO && BIE6
            || !ReferenceEquals(request.Mover, mover)
#endif
            )
        {
            UnbindMover(request);
            if (ByMoverPointer.TryGetValue(pointer, out var old)) UnbindMover(old);
        }
        if (calibration.HasValue)
        {
            request.Desired.y = calibration.Value;
            request.Axes |= 2;
        }
        request.MoverPointer = pointer;
        request.MoverId = id;
        request.Mover = mover;
#if IL2CPP
        request.EngineMoverPointer = mover.m_CachedPtr;
#endif
        ByMoverPointer[pointer] = request;
        if (request.HasCustomRoleY) CustomMovers[pointer] = request;
        request.NextLateRetryFrame = 0;
        RefreshMoverDemand(request);
    }

    internal static bool TryGet(Mover mover, out float y)
    {
        y = 1f;
        if (!Find(mover, out var request) || CurrentScope(request.EffectiveScope) != Scope.Active) return false;
        y = request.EffectiveY;
        return true;
    }

    internal static bool HasActiveOwner(Mover mover)
    {
        if (ReferenceEquals(mover, null) || ByMoverPointer.Count == 0
            || !ByMoverPointer.TryGetValue(mover.Pointer, out var request))
            return false;
        return CurrentScope(request.EffectiveScope) == Scope.Active
#if IL2CPP
            && Il2CppFastRead.IsLive(mover) && IsRegisteredMover(mover, request)
            && Il2CppFastRead.IsLive(request.Target)
            && request.Target.Pointer == request.Key.Pointer
            && Il2CppFastRead.InstanceId(request.Target) == request.Key.Id;
#else
            && mover != null && request.MoverId == mover.GetInstanceID()
            && Identify(mover.transform, out var key) && key == request.Key;
#endif
    }

    private static bool Find(Mover mover, out Request request)
    {
        request = null;
        try
        {
            return mover != null && ByMoverPointer.TryGetValue(mover.Pointer, out request)
#if IL2CPP
                && request.MoverId == Il2CppFastRead.InstanceId(mover)
#else
                && request.MoverId == mover.GetInstanceID()
#endif
                && Identify(mover.transform, out var key) && key == request.Key;
        }
        catch (Exception e) { ReportFailure(e); _pending = true; return false; }
    }

    internal static void Maintain(Mover mover)
    {
        if (ReferenceEquals(mover, null) || ByMoverPointer.Count == 0) return;
        Scope scope;
        try
        {
            if (!ByMoverPointer.TryGetValue(mover.Pointer, out var req)) return;
            scope = CurrentScope(req.EffectiveScope);
            if (scope == Scope.Unknown || (scope == Scope.Inactive && req.Owned == 0 && req.Pending == null)) return;
            if (scope == Scope.Active
                && req.EffectiveAxes == 2 && (req.Owned & 2) != 0 && req.Pending == null
                && req.Written.y == req.EffectiveY && IsRegisteredMover(mover, req))
            {
                if (HasExpectedY(req, out _, out _)) return;
            }
        }
        catch (Exception e) { ReportFailure(e); _pending = true; return; }
        if (Find(mover, out var request))
        {
            bool dummyHasScale = false;
            if (scope == Scope.Active
                && ShouldSkipForEmbarkee(request, mover, IntPtr.Zero, request.Key.ObjectPointer, 0, false,
                    ref dummyHasScale, out _))
                return;
            Reconcile(request, scope, identityVerified: true);
        }
    }

#if MONO && BIE6
    internal static void MaintainFromDispatch(Request request, Mover mover)
#else
    internal static void MaintainFromDispatch(Request request, IntPtr moverPtr, Mover mover = null)
#endif
    {
        // Update may have unbound the receipt or assigned the pointer to another life.
#if MONO && BIE6
        if (mover is null || !ActiveMoverDemandsRef.TryGetValue(mover, out var current)
            || !ReferenceEquals(current, request)) return;
#else
        if (!TryGetActiveScaleRequest(moverPtr, out var current) || !ReferenceEquals(current, request)) return;
#endif
        try
        {
#if IL2CPP
            // The receipt keeps the managed wrapper and its IL2CPP handle alive.
            mover ??= request.Mover;
            if (!Il2CppFastRead.IsLive(mover, out var pointer) || pointer != moverPtr
                || !IsRegisteredMover(mover, request)) return;
            IntPtr targetEngine = Il2CppFastRead.CachedPtr(request.Target, out var targetPointer);
            if (targetPointer != request.Key.Pointer || targetEngine == IntPtr.Zero
                || (request.EngineTargetPointer != IntPtr.Zero && targetEngine != request.EngineTargetPointer)) return;
#elif MONO && BIE6
            if (!MonoFastRead.IsLive(mover) || !ReferenceEquals(mover, request.Mover)
                || !MonoFastRead.IsLive(request.Target)) return;
#else
            if (mover == null || mover.Pointer != moverPtr || mover.GetInstanceID() != request.MoverId) return;
            var target = request.Target;
            if (target == null || target.Pointer != request.Key.Pointer || target.GetInstanceID() != request.Key.Id) return;
#endif
            Scope scope = CurrentScope(request.EffectiveScope);
            if (scope == Scope.Active)
            {
                bool dummyHasScale = false;
                if (ShouldSkipForEmbarkee(request, mover, IntPtr.Zero, request.Key.ObjectPointer, 0, false,
                    ref dummyHasScale, out _))
                    return;
                ReconcileMoverY(request, false, default, false);
            }
            else if (scope == Scope.Inactive) ReconcileCoreVerified(request, scope);
        }
        catch (Exception e) { ReportFailure(e); _pending = true; }
    }

    private static bool IsRegisteredMover(Mover mover, Request request)
    {
#if IL2CPP
        // The receipt retains request.Mover (keeping its IL2CPP handle alive), so matching
        // both the IL2CPP object pointer and live Unity engine pointer proves identity without boxing ID.
        if (mover.Pointer == request.MoverPointer && request.EngineMoverPointer != IntPtr.Zero
            && mover.m_CachedPtr == request.EngineMoverPointer) return true;
#endif
        return request.MoverId == mover.GetInstanceID();
    }

    private static bool HasExpectedY(Request request, out Vector3 currentScale, out bool hasScale)
    {
        currentScale = default;
        hasScale = false;
        Transform target = request.Target;
#if IL2CPP
        // Unity 6's generated value-returning getter boxes; its native out overload
        // shares the same transform read. Leave unusual wrappers to Unity's liveness check.
        IntPtr enginePointer = Il2CppFastRead.CachedPtr(target, out IntPtr targetPointer);
        if (targetPointer != request.Key.Pointer) return false;
        if (enginePointer != IntPtr.Zero)
        {
            currentScale = Il2CppFastRead.LocalScale(target, enginePointer);
            hasScale = true;
            return currentScale.y == request.EffectiveY;
        }
#else
        if (ReferenceEquals(target, null) || target.Pointer != request.Key.Pointer) return false;
#endif
        return target != null && target.localScale.y == request.EffectiveY;
    }

    /// <summary>Repairs late native facing writes on registered, active actor roots only.</summary>
    internal static void MaintainRegisteredY()
    {
        if (_maintainingRegisteredY || ByMoverPointer.Count == 0) return;
        bool? enabled = ModConfig.Enabled?.Value;
#if IL2CPP
        float timeScale = Il2CppFastRead.TimeScale();
#elif BIE || ANDROID
        float timeScale = Time.timeScale;
#else
        float timeScale = TestTimeScale != null ? TestTimeScale() : 1f;
#endif
        if (timeScale <= 0f && enabled == _lastLateEnabled) return;
        _lastLateEnabled = enabled;
        if (enabled != true) return;
        int biome = ReadBiomeIndex();
        Scope greek = ScopeForBiome(RequestScope.GreekOnly, biome);
        Scope egypt = ScopeForBiome(RequestScope.EgyptOnly, biome);
        bool scanCustom = CustomMovers.Count != 0;
        bool scanAll = greek == Scope.Active || egypt == Scope.Active;
        if (!scanAll && !scanCustom) return;
        _maintainingRegisteredY = true;
        bool measureLate = false;
#if !ANDROID && BIE
        measureLate = PatchDiag_FrameWatch.RecordingCounters;
#endif
        try
        {
            // Setters may reenter an adapter and change Requests. Reuse storage and
            // validate each snapshot entry again; a replacement request is a new lease.
            var source = scanAll ? ByMoverPointer : CustomMovers;
            foreach (var request in source.Values)
            {
                if (request.MoverPointer == IntPtr.Zero) continue;
                bool active = request.EffectiveScope switch
                {
                    RequestScope.GreekOnly => greek == Scope.Active,
                    RequestScope.EgyptOnly => egypt == Scope.Active,
                    RequestScope.EnabledAllWorlds => request.HasCustomRoleY && scanCustom,
                    _ => false
                };
                if (active) LateSnapshot.Add(request);
            }
#if !ANDROID && BIE
            if (measureLate) PatchDiag_FrameWatch.ScaleLateInterval.Snap += LateSnapshot.Count;
#endif
            int frame = LateSnapshot.Count != 0 ? CurrentFrame() : 0;
            for (int i = 0; i < LateSnapshot.Count; i++)
            {
                Request request = LateSnapshot[i];
                if (!Requests.TryGetValue(request.Key, out var current) || !ReferenceEquals(current, request)
                    || request.EffectiveAxes != 2 || (request.Owned & ~2) != 0
                    || (request.Pending != null && (request.Pending.Value.Owned & ~2) != 0)
                    || frame < request.NextLateRetryFrame) continue;
                try
                {
                    // An unchanged receipt needs no native identity or Embarkee lookup.
                    Vector3 currentScale = default;
                    bool hasScale = false;
                    if (request.Owned == 2 && request.Pending == null && request.Written.y == request.EffectiveY
                        && HasExpectedY(request, out currentScale, out hasScale))
                    {
#if !ANDROID && BIE
                        if (measureLate) PatchDiag_FrameWatch.ScaleLateInterval.FastHit++;
#endif
                        continue;
                    }
                    Mover mover = request.Mover;
#if IL2CPP
                    if (!Il2CppFastRead.IsLive(mover) || mover.Pointer != request.MoverPointer
                        || !IsRegisteredMover(mover, request)) continue;
#else
                    if (mover == null || mover.Pointer != request.MoverPointer
                        || mover.GetInstanceID() != request.MoverId) continue;
#endif
                    Liveness life = Inspect(request.Target, out var targetKey, true, out bool active,
                        out IntPtr rootEngine, measureLate);
                    if (life == Liveness.Deferred)
                    {
                        DeferLate(request);
                        continue;
                    }
                    if (life != Liveness.Alive || targetKey != request.Key || !active) continue;
#if IL2CPP
                    if (!Il2CppFastRead.BehaviourEnabled(mover)
                        || Il2CppFastRead.ComponentTransformObjectPtr(mover) != targetKey.Pointer) continue;
#else
                    if (!mover.enabled) continue;
                    var moverTransform = mover.transform;
                    if (moverTransform == null) continue;
                    if (moverTransform.Pointer != targetKey.Pointer)
                    {
                        life = Inspect(moverTransform, out var moverKey);
                        if (life == Liveness.Deferred) DeferLate(request);
                        if (life != Liveness.Alive || moverKey != request.Key) continue;
                    }
#endif
                    if (ShouldSkipForEmbarkee(request, mover, rootEngine, targetKey.ObjectPointer, frame,
                        measureLate, ref hasScale, out bool usedManagedLookup)) continue;
                    // Recheck the request and config after the native reads. Both
                    // world-specific scopes use the biome sampled for this pass.
                    if (ModConfig.Enabled?.Value != true
                        || !Requests.TryGetValue(request.Key, out current) || !ReferenceEquals(current, request)) continue;
                    if (request.EffectiveScope != RequestScope.EnabledAllWorlds)
                    {
#if IL2CPP
                        // Managed lookup fallbacks can reenter adapters. The direct
                        // native reads above can use the biome sampled for this pass.
                        int writeBiome = usedManagedLookup ? ReadBiomeIndex() : biome;
#else
                        int writeBiome = ReadBiomeIndex();
#endif
                        if (ScopeForBiome(request.EffectiveScope, writeBiome) != Scope.Active) continue;
                    }
                    ReconcileMoverY(request, measureLate, currentScale, hasScale && rootEngine != IntPtr.Zero);
                }
                catch (Exception e) { ReportFailure(e); DeferLate(request); }
            }
        }
        finally
        {
            LateSnapshot.Clear();
            _maintainingRegisteredY = false;
        }
    }

    private static bool ShouldSkipForEmbarkee(Request request, Mover mover, IntPtr rootEngine, IntPtr rootObjPtr,
        int frame, bool measureLate, ref bool hasScale, out bool usedManagedLookup)
    {
        var embarkee = request.Embarkee;
#if IL2CPP
        usedManagedLookup = rootEngine == IntPtr.Zero;
        if (!IsOnRoot(embarkee, rootObjPtr, request))
        {
            request.Embarkee = embarkee = null;
            if (frame <= 0) frame = CurrentFrame();
            if (frame <= 0 || request.NoEmbarkeeRootPtr != rootObjPtr
                || frame >= request.NextEmbarkProbeFrame)
            {
                request.NoEmbarkeeRootPtr = IntPtr.Zero;
                request.NextEmbarkProbeFrame = 0;
#if !ANDROID && BIE
                if (measureLate) PatchDiag_FrameWatch.ScaleLateInterval.EmbarkLookup++;
#endif
                if (!Il2CppFastRead.TryLookupComponentOnEngine(rootEngine, mover, out embarkee))
                {
                    usedManagedLookup = true;
                    hasScale = false;
                    embarkee = Il2CppFastRead.ComponentLookupOnRoot<Embarkee>(mover);
                }
                if (Il2CppFastRead.IsLive(embarkee))
                {
                    if (!IsOnRoot(embarkee, rootObjPtr, request)) return true;
                    request.Embarkee = embarkee;
                }
                else if (frame > 0 && rootObjPtr != IntPtr.Zero)
                {
                    request.NoEmbarkeeRootPtr = rootObjPtr;
                    request.NextEmbarkProbeFrame = frame + 30;
                }
            }
        }
        return Il2CppFastRead.IsLive(embarkee) && (Il2CppFastRead.EmbarkeeIsEmbarked(embarkee)
            || Il2CppFastRead.EmbarkeeTargetingEmbarkable(embarkee));
#else
        usedManagedLookup = true;
        if (!IsOnRoot(embarkee, rootObjPtr, request))
        {
            request.Embarkee = null; // A miss is never authoritative on a later frame.
#if MONO
            if (frame <= 0) frame = CurrentFrame();
            if (frame > 0 && request.NoEmbarkeeRootPtr == rootObjPtr && frame < request.NextEmbarkProbeFrame)
                return false;
            request.NoEmbarkeeRootPtr = IntPtr.Zero;
            request.NextEmbarkProbeFrame = 0;
#endif
#if !ANDROID && BIE
            if (measureLate) PatchDiag_FrameWatch.ScaleLateInterval.EmbarkLookup++;
#endif
            embarkee = mover.GetComponent<Embarkee>();
            if (embarkee != null)
            {
                if (!IsOnRoot(embarkee, rootObjPtr, request)) return true;
                request.Embarkee = embarkee;
            }
#if MONO
            else if (frame > 0 && rootObjPtr != IntPtr.Zero)
            {
                request.NoEmbarkeeRootPtr = rootObjPtr;
                request.NextEmbarkProbeFrame = frame + 30;
            }
#endif
        }
        return embarkee != null && (embarkee.IsEmbarked || embarkee.IsTargetingEmbarkable);
#endif
    }

    private static void ReconcileMoverY(Request request, bool measureLate, Vector3 currentScale, bool hasScale)
    {
        // Normal facing writes drift from an already committed Y
        // lease. Do not enter the per-axis transaction (the interop Vector3 indexer
        // boxes each get). First ownership and uncertain writes still use the full ledger.
        if (request.Owned != 2 || request.Pending != null || request.Written.y != request.EffectiveY)
        {
#if !ANDROID && BIE
            if (measureLate) PatchDiag_FrameWatch.ScaleLateInterval.FullReconcile++;
#endif
            ReconcileCoreVerified(request, Scope.Active);
            return;
        }
#if IL2CPP
        Vector3 value = hasScale ? currentScale : Il2CppFastRead.LocalScale(request.Target);
#else
        Vector3 value = request.Target.localScale;
#endif
        if (value.y == request.Written.y) return;
#if !ANDROID && BIE
        if (measureLate) PatchDiag_FrameWatch.ScaleLateInterval.Drifted++;
#endif
        value.y = request.Written.y;
        request.Pending = new PendingWrite { Result = value, Original = request.Original,
            Written = request.Written, Owned = request.Owned };
#if IL2CPP
        Il2CppFastRead.TransformSetLocalScale(request.Target, value);
#else
        request.Target.localScale = value;
#endif
        request.Pending = null;
    }

    private static bool IsOnRoot(Embarkee embarkee, IntPtr rootPointer, Request request)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(embarkee) && rootPointer != IntPtr.Zero
            && Il2CppFastRead.ComponentGameObjectObjectPtr(embarkee) == rootPointer;
#elif MONO && BIE6
        return MonoFastRead.IsLive(embarkee) && MonoFastRead.IsLive(request.Target)
            && ReferenceEquals(embarkee.gameObject, request.Target.gameObject);
#else
        if (embarkee == null) return false;
        var root = embarkee.gameObject;
        return root != null && root.Pointer == rootPointer;
#endif
    }

    private static void DeferLate(Request request)
    {
        request.NextLateRetryFrame = CurrentFrame() + 30;
        _pending = true;
    }

    private static int CurrentFrame()
    {
#if IL2CPP
        return Il2CppFastRead.FrameCount();
#else
        return Time.frameCount;
#endif
    }

    internal static void Unregister(Mover mover)
    {
        if (!Find(mover, out var request)) return;
        UnbindMover(request);
    }

    /// <summary>Explicit removal cancels the request; scope suspension retains it.</summary>
    public static void Restore(Transform target)
    {
#if IL2CPP
        // Knight style commits/strips pass through these scale lifecycle calls.
        Il2CppFastRead.InvalidateKnightStyles();
#endif
        if (!Identify(target, out var key) || !Requests.TryGetValue(key, out var request)) return;
        request.Axes = 0;
        if (request.HasCustomRoleY)
        {
            // A legacy role transition releases its calibration, while the live
            // role override remains until the new classification is known.
            request.NativeBaselineAxes = 0;
            request.CustomRoleMoverOnly = true;
            return;
        }
        UnbindMover(request);
        if (Reconcile(request, Scope.Inactive)) RemoveRequest(request);
    }

    public static Vector3 NativeScale(Transform target)
    {
        Vector3 scale = target.localScale;
        Liveness life = Inspect(target, out var key);
        if (life == Liveness.Deferred) throw new InvalidOperationException("Scale identity is temporarily unavailable");
        if (life != Liveness.Alive || !Requests.TryGetValue(key, out var request)) return scale;
        ResolvePending(request, scale);
        for (int axis = 0; axis < 3; axis++)
            if ((request.Owned & (1 << axis)) != 0 && scale[axis] == request.Written[axis])
                scale[axis] = request.Original[axis];
        return scale;
    }

    private static bool Same(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;

    // The generated IL2CPP Vector3 indexer boxes. Use the fields in the ledger.
    private static ref float Axis(ref Vector3 value, int axis)
    {
        if (axis == 0) return ref value.x;
        if (axis == 1) return ref value.y;
        return ref value.z;
    }

    private static void Commit(Request request, PendingWrite write)
    {
        request.Original = write.Original;
        request.Written = write.Written;
        request.Owned = write.Owned;
        RefreshMoverDemand(request);
    }

    private static void ResolvePending(Request request, Vector3 current)
    {
        if (request.Pending == null) return;
        PendingWrite pending = request.Pending.Value;
        // Facing or another independently owned axis may change before readback.
        // Confirm surviving axes separately, just as normal restoration does.
        for (int axis = 0; axis < 3; axis++)
        {
            if (Axis(ref current, axis) != Axis(ref pending.Result, axis)) continue;
            int bit = 1 << axis;
            Axis(ref request.Original, axis) = Axis(ref pending.Original, axis);
            Axis(ref request.Written, axis) = Axis(ref pending.Written, axis);
            request.Owned = (request.Owned & ~bit) | (pending.Owned & bit);
        }
        request.Pending = null;
        RefreshMoverDemand(request);
    }

    private static bool Reconcile(Request request, Scope scope, bool identityVerified = false)
    {
        try
        {
            if (request.OneShot) return ReconcileOneShot(request, scope);
            if (scope == Scope.Unknown) return true; // Loading is not evidence that ownership ended.
            return identityVerified ? ReconcileCoreVerified(request, scope) : ReconcileCore(request, scope);
        }
        catch (Exception e) { ReportFailure(e); _pending = true; return false; } // Native teardown/write faults retry on the existing Tick.
    }

    /// <summary>
    /// Corrects one proven coin inheritance and owns nothing afterwards. A fresh
    /// proof replaces the previous baseline; external writes are never replayed.
    /// </summary>
    private static bool ReconcileOneShot(Request request, Scope scope)
    {
        if (scope == Scope.Unknown) return true; // Keep the proof; never write while loading.
        if (scope != Scope.Active) { FinishOneShot(request); return true; } // No restore to the wrong incoming.
        Liveness life = Inspect(request.Target, out var key);
        if (life == Liveness.Deferred) { _pending = true; return false; }
        if (life != Liveness.Alive || key != request.Key) { FinishOneShot(request); return true; }
        Vector3 current = request.Target.localScale;
        // After a failed setter the pending transaction holds the pre-write value.
        // A committed-then-throw write is recognized by current == desired.
        Vector3 original = request.Pending != null ? request.Pending.Value.Original : request.OneShotBefore;
        Vector3 result = current;
        int axes = 0;
        for (int axis = 0; axis < 3; axis++)
        {
            int bit = 1 << axis;
            if ((request.Axes & bit) == 0) continue;
            if (current[axis] == request.Desired[axis]) continue; // Correction already committed.
            if (current[axis] == original[axis])
            {
                axes |= bit;
                result[axis] = request.Desired[axis];
            }
            // Any other value is an external writer; keep it and stop owning this axis.
        }
        request.Axes = axes;
        if (axes == 0) { FinishOneShot(request); return true; }
        var write = new PendingWrite
        {
            Result = result, Original = current, Written = request.Desired, Owned = axes
        };
        request.Pending = write;
        RefreshMoverDemand(request);
        request.Target.localScale = result;
        request.Pending = null;
        FinishOneShot(request);
        return true;
    }

    private static void FinishOneShot(Request request)
    {
        request.Axes = 0;
        request.Owned = 0;
        request.Pending = null;
        request.OneShot = false;
        request.OneShotBefore = default;
        RefreshMoverDemand(request);
    }

    private static bool ReconcileCore(Request request, Scope scope)
    {
        Liveness life = Inspect(request.Target, out var key);
        if (life == Liveness.Deferred) { _pending = true; return false; }
        if (life != Liveness.Alive || key != request.Key) return true;
        return ReconcileCoreVerified(request, scope);
    }

    private static bool ReconcileCoreVerified(Request request, Scope scope)
    {
#if IL2CPP
        Vector3 current = Il2CppFastRead.LocalScale(request.Target);
#else
        Vector3 current = request.Target.localScale;
#endif
        // An interop setter can commit and then throw; resolve its uncertain transaction
        // before computing another baseline. A failed read leaves this evidence intact.
        ResolvePending(request, current);
        var write = new PendingWrite { Result = current, Original = request.Original,
            Written = request.Written, Owned = request.Owned };
        for (int axis = 0; axis < 3; axis++)
        {
            int bit = 1 << axis;
            float currentAxis = Axis(ref current, axis);
            ref float resultAxis = ref Axis(ref write.Result, axis);
            if (scope == Scope.Active && (request.EffectiveAxes & bit) != 0)
            {
                // Preserve the original before our first write, including across native
                // Mover resets. Never assume that original is one.
                if ((write.Owned & bit) == 0)
                    Axis(ref write.Original, axis) = (request.NativeBaselineAxes & bit) != 0
                        ? Axis(ref request.NativeBaseline, axis) : currentAxis;
                resultAxis = axis == 1 ? request.EffectiveY : Axis(ref request.Desired, axis);
                Axis(ref write.Written, axis) = resultAxis;
                write.Owned |= bit;
            }
            else if ((request.Owned & bit) != 0)
            {
                if (currentAxis == Axis(ref request.Written, axis)) resultAxis = Axis(ref request.Original, axis);
                write.Owned &= ~bit; // A surviving external/native write belongs to its writer.
            }
        }
        if (!Same(write.Result, current))
        {
            request.Pending = write;
            RefreshMoverDemand(request);
#if IL2CPP
            Il2CppFastRead.TransformSetLocalScale(request.Target, write.Result);
#else
            request.Target.localScale = write.Result;
#endif
            request.Pending = null;
            Commit(request, write);
            if (!_loggedWrite && scope == Scope.Active)
            {
                _loggedWrite = true;
                string scopeName = request.EffectiveScope switch
                {
                    RequestScope.GreekOnly => "Greek",
                    RequestScope.EgyptOnly => "Egypt",
                    _ => "All-world"
                };
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[ScaleScope] " + scopeName + " scale applied; first target="
                    + request.Target.gameObject.name + " nativeY=" + write.Original.y + " targetY=" + write.Result.y);
            }
            return true;
        }
        Commit(request, write);
        return true;
    }

    /// <summary>Called by the existing main-thread panel; no new driver or scene scans.</summary>
    public static void Tick()
    {
#if !ANDROID
        ScaleRegistryHolder.RetryPendingCreation();
#endif
#if (IL2CPP || MONO) && !ANDROID
        EnsureCustomRoleDriver();
#endif
        Scope greek = CurrentScope(RequestScope.GreekOnly);
        Scope egypt = CurrentScope(RequestScope.EgyptOnly);
        Scope enabled = CurrentScope(RequestScope.EnabledAllWorlds);
        bool greekChanged = greek != _lastGreekScope;
        bool egyptChanged = egypt != _lastEgyptScope;
        bool enabledChanged = enabled != _lastEnabledScope;
#if IL2CPP
        int frame = Il2CppFastRead.FrameCount();
#else
        int frame = Time.frameCount;
#endif
        bool prune = frame >= _nextPruneFrame;
        bool retry = _pending && (prune || frame >= _nextRetryFrame);
        if (!greekChanged && !egyptChanged && !enabledChanged && !prune && !retry) return;
        // A persistently inaccessible wrapper must not turn this into an every-frame
        // registry traversal. Scope changes remain immediate; failed work backs off.
        _pending = false;
        _nextRetryFrame = frame + 30;
        _lastGreekScope = greek;
        _lastEgyptScope = egypt;
        _lastEnabledScope = enabled;
        if (prune) _nextPruneFrame = frame + 300;
        var dead = new List<Request>();
        foreach (var pair in Requests)
        {
            Request request = pair.Value;
            var (scope, changed) = request.EffectiveScope switch
            {
                RequestScope.EgyptOnly => (egypt, egyptChanged),
                RequestScope.EnabledAllWorlds => (enabled, enabledChanged),
                _ => (greek, greekChanged)
            };
            Liveness life = Inspect(request.Target, out var key);
            if (life == Liveness.Missing || (life == Liveness.Alive && key != pair.Key)) dead.Add(request);
            else if (life == Liveness.Deferred) _pending = true;
            else if (changed || retry)
            {
                if (Reconcile(request, scope) && scope != Scope.Unknown && request.EffectiveAxes == 0
                    && request.Owned == 0 && request.Pending == null)
                    dead.Add(request);
            }
        }
        foreach (var request in dead) RemoveRequest(request);
    }
}

#if IL2CPP
// These Unity 6 getters are zero-argument engine internal calls. Resolving the
// same entries avoids boxing their return values and keeps each read live.
internal static unsafe class UnityTimeRead
{
    private static readonly delegate* unmanaged[Cdecl]<float> ScaledTime =
        (delegate* unmanaged[Cdecl]<float>)Resolve("UnityEngine.Time::get_time()");
    private static readonly delegate* unmanaged[Cdecl]<float> Scale =
        (delegate* unmanaged[Cdecl]<float>)Resolve("UnityEngine.Time::get_timeScale()");

    internal static float TimeNow() => ScaledTime != null ? ScaledTime() : Time.time;
    internal static float TimeScale() => Scale != null ? Scale() : Time.timeScale;

    internal static IntPtr Resolve(string name)
    {
        try { return Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall(name); }
        catch { return IntPtr.Zero; }
    }
}

internal static unsafe class Il2CppFastRead
{
    private static readonly delegate* unmanaged[Cdecl]<float> UnscaledTime =
        (delegate* unmanaged[Cdecl]<float>)UnityTimeRead.Resolve("UnityEngine.Time::get_unscaledTime()");
    private static readonly delegate* unmanaged[Cdecl]<float> Delta =
        (delegate* unmanaged[Cdecl]<float>)UnityTimeRead.Resolve("UnityEngine.Time::get_deltaTime()");
    private static readonly delegate* unmanaged[Cdecl]<int> Frame =
        (delegate* unmanaged[Cdecl]<int>)UnityTimeRead.Resolve("UnityEngine.Time::get_frameCount()");
    private static readonly delegate* unmanaged[Cdecl]<int> Width =
        (delegate* unmanaged[Cdecl]<int>)UnityTimeRead.Resolve("UnityEngine.Screen::get_width()");
    private static readonly delegate* unmanaged[Cdecl]<int> Height =
        (delegate* unmanaged[Cdecl]<int>)UnityTimeRead.Resolve("UnityEngine.Screen::get_height()");
    private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> Active =
        (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.GameObject::get_activeInHierarchy_Injected");

    internal static float TimeNow() => UnityTimeRead.TimeNow();
    internal static float UnscaledTimeNow() => UnscaledTime != null ? UnscaledTime() : Time.unscaledTime;
    internal static float DeltaTime() => Delta != null ? Delta() : Time.deltaTime;
    internal static float TimeScale() => UnityTimeRead.TimeScale();
    internal static int FrameCount() => Frame != null ? Frame() : Time.frameCount;
    internal static int ScreenWidth() => Width != null ? Width() : Screen.width;
    internal static int ScreenHeight() => Height != null ? Height() : Screen.height;

    // Keep optional icalls lazy and retain the original binding when a runtime does not export one.
    private static class FrameInputCalls
    {
        internal static readonly delegate* unmanaged[Cdecl]<float> UnscaledDelta =
            (delegate* unmanaged[Cdecl]<float>)UnityTimeRead.Resolve("UnityEngine.Time::get_unscaledDeltaTime");
        internal static readonly delegate* unmanaged[Cdecl]<int, byte> Key =
            (delegate* unmanaged[Cdecl]<int, byte>)UnityTimeRead.Resolve("UnityEngine.Input::GetKeyInt");
        internal static readonly delegate* unmanaged[Cdecl]<int, byte> KeyDown =
            (delegate* unmanaged[Cdecl]<int, byte>)UnityTimeRead.Resolve("UnityEngine.Input::GetKeyDownInt");
    }

    private static class RendererReadCalls
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> Enabled =
            (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.Renderer::get_enabled_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int> SortingLayerID =
            (delegate* unmanaged[Cdecl]<IntPtr, int>)UnityTimeRead.Resolve("UnityEngine.Renderer::get_sortingLayerID_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int> SortingOrder =
            (delegate* unmanaged[Cdecl]<IntPtr, int>)UnityTimeRead.Resolve("UnityEngine.Renderer::get_sortingOrder_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> FlipX =
            (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.SpriteRenderer::get_flipX_Injected");
#if !ANDROID
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> FlipY =
            (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.SpriteRenderer::get_flipY_Injected");
#endif
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int> Layer =
            (delegate* unmanaged[Cdecl]<IntPtr, int>)UnityTimeRead.Resolve("UnityEngine.GameObject::get_layer_Injected");
    }

    private static class RenderWrites
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Color*, void> Color =
            (delegate* unmanaged[Cdecl]<IntPtr, Color*, void>)UnityTimeRead.Resolve("UnityEngine.SpriteRenderer::get_color_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> SharedMaterial =
            (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)UnityTimeRead.Resolve("UnityEngine.Renderer::GetSharedMaterial_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> Sprite =
            (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)UnityTimeRead.Resolve("UnityEngine.SpriteRenderer::get_sprite_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte, void> SetEnabled =
            (delegate* unmanaged[Cdecl]<IntPtr, byte, void>)UnityTimeRead.Resolve("UnityEngine.Renderer::set_enabled_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int, void> SetSortingLayerID =
            (delegate* unmanaged[Cdecl]<IntPtr, int, void>)UnityTimeRead.Resolve("UnityEngine.Renderer::set_sortingLayerID_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int, void> SetSortingOrder =
            (delegate* unmanaged[Cdecl]<IntPtr, int, void>)UnityTimeRead.Resolve("UnityEngine.Renderer::set_sortingOrder_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte, void> SetFlipX =
            (delegate* unmanaged[Cdecl]<IntPtr, byte, void>)UnityTimeRead.Resolve("UnityEngine.SpriteRenderer::set_flipX_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int, void> SetLayer =
            (delegate* unmanaged[Cdecl]<IntPtr, int, void>)UnityTimeRead.Resolve("UnityEngine.GameObject::set_layer_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Color*, void> SetColor =
            (delegate* unmanaged[Cdecl]<IntPtr, Color*, void>)UnityTimeRead.Resolve("UnityEngine.SpriteRenderer::set_color_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Bounds*, void> SetBounds =
            (delegate* unmanaged[Cdecl]<IntPtr, Bounds*, void>)UnityTimeRead.Resolve("UnityEngine.Mesh::set_bounds_Injected");
    }

#if !ANDROID
    private static class RendererVisibilityCalls
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte, void> SetForceRenderingOff =
            (delegate* unmanaged[Cdecl]<IntPtr, byte, void>)UnityTimeRead.Resolve("UnityEngine.Renderer::set_forceRenderingOff_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte, void> SetFlipY =
            (delegate* unmanaged[Cdecl]<IntPtr, byte, void>)UnityTimeRead.Resolve("UnityEngine.SpriteRenderer::set_flipY_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> ForceRenderingOff =
            (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.Renderer::get_forceRenderingOff_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> LegacyForceRenderingOff =
            ForceRenderingOff != null ? null : (delegate* unmanaged[Cdecl]<IntPtr, byte>)
                UnityTimeRead.Resolve("UnityEngine.Renderer::get_forceRenderingOff");
    }

    internal static bool RendererForceRenderingOff(Renderer renderer)
    {
        if (!IsLive(renderer)) return false;
        IntPtr ptr = renderer.m_CachedPtr;
        if (ptr != IntPtr.Zero && RendererVisibilityCalls.ForceRenderingOff != null)
            return RendererVisibilityCalls.ForceRenderingOff(ptr) != 0;
        if (RendererVisibilityCalls.LegacyForceRenderingOff == null) return renderer.forceRenderingOff;
        bool result = RendererVisibilityCalls.LegacyForceRenderingOff(renderer.Pointer) != 0;
        GC.KeepAlive(renderer);
        return result;
    }

    internal static void RendererSetForceRenderingOff(Renderer renderer, bool value)
    {
        if (ReferenceEquals(renderer, null)) return;
        IntPtr ptr = renderer.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(renderer)) renderer.forceRenderingOff = value; return; }
        if (RendererVisibilityCalls.SetForceRenderingOff != null) RendererVisibilityCalls.SetForceRenderingOff(ptr, BoolByte(value));
        else Renderer.set_forceRenderingOff_Injected(ptr, value);
    }

    internal static void CopySharedMaterialIfChanged(Renderer source, Renderer target)
    {
        if (!IsLive(source) || !IsLive(target)) return;
        IntPtr sourceHandle = RendererSharedMaterialHandle(source);
        if (sourceHandle != IntPtr.Zero && sourceHandle == RendererSharedMaterialHandle(target)) return;
        var material = source.sharedMaterial;
        if (!IsLive(material)) return;
        var current = target.sharedMaterial;
        if (ReferenceEquals(current, material)) return;
        IntPtr ptr = material.m_CachedPtr;
        if (ptr == IntPtr.Zero ? current != material : ReferenceEquals(current, null) || current.m_CachedPtr != ptr)
            target.sharedMaterial = material;
    }
#endif

    private static byte BoolByte(bool value) => value ? (byte)1 : (byte)0;

    // Unity 6 returns GC handles here, not Unity object pointers. Compare only handles
    // from the same getter; never use them as the receiver of another native call.
    internal static IntPtr RendererSharedMaterialHandle(Renderer renderer)
    {
        IntPtr ptr = ReferenceEquals(renderer, null) ? IntPtr.Zero : renderer.m_CachedPtr;
        return ptr != IntPtr.Zero && RenderWrites.SharedMaterial != null
            ? RenderWrites.SharedMaterial(ptr) : IntPtr.Zero;
    }

    internal static IntPtr SpriteRendererSpriteHandle(SpriteRenderer renderer)
    {
        IntPtr ptr = ReferenceEquals(renderer, null) ? IntPtr.Zero : renderer.m_CachedPtr;
        return ptr != IntPtr.Zero && RenderWrites.Sprite != null ? RenderWrites.Sprite(ptr) : IntPtr.Zero;
    }

    internal static Color SpriteColor(SpriteRenderer renderer)
    {
        if (ReferenceEquals(renderer, null)) return default;
        IntPtr ptr = renderer.m_CachedPtr;
        if (ptr == IntPtr.Zero) return IsLive(renderer) ? renderer.color : default;
        Color color = default;
        if (RenderWrites.Color != null) RenderWrites.Color(ptr, &color);
        else SpriteRenderer.get_color_Injected(ptr, out color);
        return color;
    }

    internal static void SpriteSetColor(SpriteRenderer renderer, Color value)
    {
        if (ReferenceEquals(renderer, null)) return;
        IntPtr ptr = renderer.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(renderer)) renderer.color = value; return; }
        if (RenderWrites.SetColor != null) RenderWrites.SetColor(ptr, &value);
        else SpriteRenderer.set_color_Injected(ptr, ref value);
    }

    internal static void RendererSetEnabled(Renderer renderer, bool value)
    {
        if (ReferenceEquals(renderer, null)) return;
        IntPtr ptr = renderer.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(renderer)) renderer.enabled = value; return; }
        if (RenderWrites.SetEnabled != null) RenderWrites.SetEnabled(ptr, BoolByte(value));
        else Renderer.set_enabled_Injected(ptr, value);
    }

    internal static void RendererSetSortingLayerID(Renderer renderer, int value)
    {
        if (ReferenceEquals(renderer, null)) return;
        IntPtr ptr = renderer.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(renderer)) renderer.sortingLayerID = value; return; }
        if (RenderWrites.SetSortingLayerID != null) RenderWrites.SetSortingLayerID(ptr, value);
        else Renderer.set_sortingLayerID_Injected(ptr, value);
    }

    internal static void RendererSetSortingOrder(Renderer renderer, int value)
    {
        if (ReferenceEquals(renderer, null)) return;
        IntPtr ptr = renderer.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(renderer)) renderer.sortingOrder = value; return; }
        if (RenderWrites.SetSortingOrder != null) RenderWrites.SetSortingOrder(ptr, value);
        else Renderer.set_sortingOrder_Injected(ptr, value);
    }

    internal static void SpriteSetFlipX(SpriteRenderer renderer, bool value)
    {
        if (ReferenceEquals(renderer, null)) return;
        IntPtr ptr = renderer.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(renderer)) renderer.flipX = value; return; }
        if (RenderWrites.SetFlipX != null) RenderWrites.SetFlipX(ptr, BoolByte(value));
        else SpriteRenderer.set_flipX_Injected(ptr, value);
    }

#if !ANDROID
    internal static void SpriteSetFlipY(SpriteRenderer renderer, bool value)
    {
        if (ReferenceEquals(renderer, null)) return;
        IntPtr ptr = renderer.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(renderer)) renderer.flipY = value; return; }
        if (RendererVisibilityCalls.SetFlipY != null) RendererVisibilityCalls.SetFlipY(ptr, BoolByte(value));
        else SpriteRenderer.set_flipY_Injected(ptr, value);
    }
#endif

    internal static void GameObjectSetLayer(GameObject obj, int value)
    {
        if (ReferenceEquals(obj, null)) return;
        IntPtr ptr = obj.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(obj)) obj.layer = value; return; }
        if (RenderWrites.SetLayer != null) RenderWrites.SetLayer(ptr, value);
        else GameObject.set_layer_Injected(ptr, value);
    }

    internal static void MeshSetBounds(Mesh mesh, Bounds value)
    {
        if (ReferenceEquals(mesh, null)) return;
        IntPtr ptr = mesh.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(mesh)) mesh.bounds = value; return; }
        if (RenderWrites.SetBounds != null) RenderWrites.SetBounds(ptr, &value);
        else Mesh.set_bounds_Injected(ptr, ref value);
    }

    private static class MeshCalls
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> CanAccess =
            (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.Mesh::get_canAccess_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, VertexAttribute, VertexAttributeFormat, int, IntPtr, int, int, int, MeshUpdateFlags, void> SetArray =
            (delegate* unmanaged[Cdecl]<IntPtr, VertexAttribute, VertexAttributeFormat, int, IntPtr, int, int, int, MeshUpdateFlags, void>)
                UnityTimeRead.Resolve("UnityEngine.Mesh::SetArrayForChannelImpl_Injected");
    }

    // Same channel, array range and flags as Mesh.vertices / Mesh.colors. Only
    // fully initialized arrays reach native code, and the IL2CPP array is rooted through the call.
    private static bool TrySetMeshArray(Mesh mesh, Il2CppObjectBase values, int length, VertexAttribute channel, int dimension)
    {
        if (MeshCalls.CanAccess == null || MeshCalls.SetArray == null || ReferenceEquals(mesh, null) || values == null) return false;
        IntPtr ptr = mesh.m_CachedPtr;
        if (ptr == IntPtr.Zero || MeshCalls.CanAccess(ptr) == 0) return false;
        MeshCalls.SetArray(ptr, channel, VertexAttributeFormat.Float32, dimension, values.Pointer, length, 0, length, MeshUpdateFlags.Default);
        GC.KeepAlive(values);
        return true;
    }

    internal static void MeshSetVertices(Mesh mesh, Il2CppStructArray<Vector3> values)
    {
        if (!TrySetMeshArray(mesh, values, values?.Length ?? 0, VertexAttribute.Position, 3)) mesh.vertices = values;
    }

#if ANDROID
    internal static void MeshSetColors(Mesh mesh, Il2CppStructArray<Color> values)
    {
        if (!TrySetMeshArray(mesh, values, values?.Length ?? 0, VertexAttribute.Color, 4)) mesh.colors = values;
    }
#else
    private static class UnscaledDoubleCall
    {
        internal static readonly delegate* unmanaged[Cdecl]<double> Read =
            (delegate* unmanaged[Cdecl]<double>)UnityTimeRead.Resolve("UnityEngine.Time::get_unscaledTimeAsDouble");
    }

    internal static double UnscaledSeconds() =>
        UnscaledDoubleCall.Read != null ? UnscaledDoubleCall.Read() : Time.unscaledTimeAsDouble;

    private static class PropertyBlockCalls
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int, Color*, void> SetColor =
            (delegate* unmanaged[Cdecl]<IntPtr, int, Color*, void>)UnityTimeRead.Resolve("UnityEngine.MaterialPropertyBlock::SetColorImpl_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> Has =
            (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.Renderer::HasPropertyBlock_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> Read =
            (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)UnityTimeRead.Resolve("UnityEngine.Renderer::Internal_GetPropertyBlock_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> Apply =
            (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)UnityTimeRead.Resolve("UnityEngine.Renderer::Internal_SetPropertyBlock_Injected");
    }

    internal static void CopyPropertyBlock(Renderer source, Renderer target, MaterialPropertyBlock block)
    {
        IntPtr from = source.m_CachedPtr, to = target.m_CachedPtr, buffer = block.m_Ptr;
        if (from != IntPtr.Zero && to != IntPtr.Zero && buffer != IntPtr.Zero
            && PropertyBlockCalls.Read != null && PropertyBlockCalls.Apply != null)
        {
            // Preserve external blocks and clear a stale target block when the source loses it.
            if (PropertyBlockCalls.Has == null || PropertyBlockCalls.Has(from) != 0 || PropertyBlockCalls.Has(to) != 0)
            {
                PropertyBlockCalls.Read(from, buffer);
                PropertyBlockCalls.Apply(to, buffer);
            }
            GC.KeepAlive(source);
            GC.KeepAlive(target);
            GC.KeepAlive(block);
            return;
        }
        source.GetPropertyBlock(block);
        target.SetPropertyBlock(block);
    }

    internal static void PropertyBlockSetColor(MaterialPropertyBlock block, int property, Color color)
    {
        IntPtr ptr = block.m_Ptr;
        if (ptr != IntPtr.Zero && PropertyBlockCalls.SetColor != null) PropertyBlockCalls.SetColor(ptr, property, &color);
        else block.SetColor(property, color);
        GC.KeepAlive(block);
    }

    internal static void RendererSetPropertyBlock(Renderer renderer, MaterialPropertyBlock block)
    {
        IntPtr ptr = renderer.m_CachedPtr, blockPtr = block.m_Ptr;
        if (ptr != IntPtr.Zero && blockPtr != IntPtr.Zero && PropertyBlockCalls.Apply != null) PropertyBlockCalls.Apply(ptr, blockPtr);
        else renderer.SetPropertyBlock(block);
        GC.KeepAlive(block);
    }
#endif

    internal static bool RendererEnabled(Renderer renderer)
    {
        IntPtr ptr = renderer.m_CachedPtr;
        return RendererReadCalls.Enabled != null && ptr != IntPtr.Zero
            ? RendererReadCalls.Enabled(ptr) != 0 : renderer.enabled;
    }

    internal static int RendererSortingLayerID(Renderer renderer)
    {
        IntPtr ptr = renderer.m_CachedPtr;
        return RendererReadCalls.SortingLayerID != null && ptr != IntPtr.Zero
            ? RendererReadCalls.SortingLayerID(ptr) : renderer.sortingLayerID;
    }

    internal static int RendererSortingOrder(Renderer renderer)
    {
        IntPtr ptr = renderer.m_CachedPtr;
        return RendererReadCalls.SortingOrder != null && ptr != IntPtr.Zero
            ? RendererReadCalls.SortingOrder(ptr) : renderer.sortingOrder;
    }

    internal static bool SpriteFlipX(SpriteRenderer renderer)
    {
        IntPtr ptr = renderer.m_CachedPtr;
        return RendererReadCalls.FlipX != null && ptr != IntPtr.Zero
            ? RendererReadCalls.FlipX(ptr) != 0 : renderer.flipX;
    }

#if !ANDROID
    internal static bool SpriteFlipY(SpriteRenderer renderer)
    {
        IntPtr ptr = renderer.m_CachedPtr;
        return RendererReadCalls.FlipY != null && ptr != IntPtr.Zero
            ? RendererReadCalls.FlipY(ptr) != 0 : renderer.flipY;
    }
#endif

    internal static int GameObjectLayer(GameObject obj)
    {
        IntPtr ptr = obj.m_CachedPtr;
        return RendererReadCalls.Layer != null && ptr != IntPtr.Zero
            ? RendererReadCalls.Layer(ptr) : obj.layer;
    }

    internal static float UnscaledDeltaTimeNow() => FrameInputCalls.UnscaledDelta != null
        ? FrameInputCalls.UnscaledDelta() : Time.unscaledDeltaTime;
    internal static bool GetKey(KeyCode key) => FrameInputCalls.Key != null
        ? FrameInputCalls.Key((int)key) != 0 : Input.GetKey(key);
    internal static bool GetKeyDown(KeyCode key) => FrameInputCalls.KeyDown != null
        ? FrameInputCalls.KeyDown((int)key) != 0 : Input.GetKeyDown(key);

    private static class GuiCalls
    {
        internal static readonly delegate* unmanaged[Cdecl]<Color*, void> GetColor =
            (delegate* unmanaged[Cdecl]<Color*, void>)UnityTimeRead.Resolve("UnityEngine.GUI::get_color_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<Color*, void> SetColor =
            (delegate* unmanaged[Cdecl]<Color*, void>)UnityTimeRead.Resolve("UnityEngine.GUI::set_color_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<Color*, void> GetContentColor =
            (delegate* unmanaged[Cdecl]<Color*, void>)UnityTimeRead.Resolve("UnityEngine.GUI::get_contentColor_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<Color*, void> SetContentColor =
            (delegate* unmanaged[Cdecl]<Color*, void>)UnityTimeRead.Resolve("UnityEngine.GUI::set_contentColor_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<Color*, void> GetBackgroundColor =
            (delegate* unmanaged[Cdecl]<Color*, void>)UnityTimeRead.Resolve("UnityEngine.GUI::get_backgroundColor_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<Color*, void> SetBackgroundColor =
            (delegate* unmanaged[Cdecl]<Color*, void>)UnityTimeRead.Resolve("UnityEngine.GUI::set_backgroundColor_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<Matrix4x4*, void> GetMatrix =
            (delegate* unmanaged[Cdecl]<Matrix4x4*, void>)UnityTimeRead.Resolve("UnityEngine.GUIClip::GetMatrix_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<Matrix4x4*, void> SetMatrix =
            (delegate* unmanaged[Cdecl]<Matrix4x4*, void>)UnityTimeRead.Resolve("UnityEngine.GUIClip::SetMatrix_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<byte> GetEnabled =
            (delegate* unmanaged[Cdecl]<byte>)UnityTimeRead.Resolve("UnityEngine.GUI::get_enabled");
        internal static readonly delegate* unmanaged[Cdecl]<byte, void> SetEnabled =
            (delegate* unmanaged[Cdecl]<byte, void>)UnityTimeRead.Resolve("UnityEngine.GUI::set_enabled");
        internal static readonly delegate* unmanaged[Cdecl]<byte> GetChanged =
            (delegate* unmanaged[Cdecl]<byte>)UnityTimeRead.Resolve("UnityEngine.GUI::get_changed");
        internal static readonly delegate* unmanaged[Cdecl]<byte, void> SetChanged =
            (delegate* unmanaged[Cdecl]<byte, void>)UnityTimeRead.Resolve("UnityEngine.GUI::set_changed");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, EventType> EventType =
            (delegate* unmanaged[Cdecl]<IntPtr, EventType>)UnityTimeRead.Resolve("UnityEngine.Event::get_type_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int> GetFontSize =
            (delegate* unmanaged[Cdecl]<IntPtr, int>)UnityTimeRead.Resolve("UnityEngine.GUIStyle::get_fontSize_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int, void> SetFontSize =
            (delegate* unmanaged[Cdecl]<IntPtr, int, void>)UnityTimeRead.Resolve("UnityEngine.GUIStyle::set_fontSize_Injected");
    }

    internal static EventType EventTypeOf(Event ev)
    {
        var ptr = ev.m_Ptr;
        return ptr != IntPtr.Zero && GuiCalls.EventType != null ? GuiCalls.EventType(ptr) : ev.type;
    }
    internal static int StyleFontSize(GUIStyle style)
    {
        var ptr = style.m_Ptr;
        return ptr != IntPtr.Zero && GuiCalls.GetFontSize != null ? GuiCalls.GetFontSize(ptr) : style.fontSize;
    }
    internal static void SetStyleFontSize(GUIStyle style, int size)
    {
        var ptr = style.m_Ptr;
        if (ptr != IntPtr.Zero && GuiCalls.SetFontSize != null) GuiCalls.SetFontSize(ptr, size);
        else style.fontSize = size;
    }
    internal static Color GuiColor
    {
        get
        {
            Color value = default;
            if (GuiCalls.GetColor != null) GuiCalls.GetColor(&value);
            else GUI.get_color_Injected(out value);
            return value;
        }
        set
        {
            if (GuiCalls.SetColor != null) GuiCalls.SetColor(&value);
            else GUI.set_color_Injected(ref value);
        }
    }
    internal static Color GuiContentColor
    {
        get
        {
            Color value = default;
            if (GuiCalls.GetContentColor != null) GuiCalls.GetContentColor(&value);
            else GUI.get_contentColor_Injected(out value);
            return value;
        }
        set
        {
            if (GuiCalls.SetContentColor != null) GuiCalls.SetContentColor(&value);
            else GUI.set_contentColor_Injected(ref value);
        }
    }
    internal static Color GuiBackgroundColor
    {
        get
        {
            Color value = default;
            if (GuiCalls.GetBackgroundColor != null) GuiCalls.GetBackgroundColor(&value);
            else GUI.get_backgroundColor_Injected(out value);
            return value;
        }
        set
        {
            if (GuiCalls.SetBackgroundColor != null) GuiCalls.SetBackgroundColor(&value);
            else GUI.set_backgroundColor_Injected(ref value);
        }
    }
    internal static Matrix4x4 GuiMatrix
    {
        get
        {
            Matrix4x4 value = default;
            if (GuiCalls.GetMatrix != null) GuiCalls.GetMatrix(&value);
            else GUIClip.GetMatrix_Injected(out value);
            return value;
        }
        set
        {
            if (GuiCalls.SetMatrix != null) GuiCalls.SetMatrix(&value);
            else GUIClip.SetMatrix_Injected(ref value);
        }
    }
    internal static bool GuiEnabled
    {
        get => GuiCalls.GetEnabled != null ? GuiCalls.GetEnabled() != 0 : GUI.enabled;
        set
        {
            if (GuiCalls.SetEnabled != null) GuiCalls.SetEnabled(value ? (byte)1 : (byte)0);
            else GUI.enabled = value;
        }
    }
    internal static bool GuiChanged
    {
        // Some Unity players only export the GUI icalls, not GUIUtility.Get/SetChanged.
        get => GuiCalls.GetChanged != null ? GuiCalls.GetChanged() != 0 : GUI.changed;
        set
        {
            if (GuiCalls.SetChanged != null) GuiCalls.SetChanged(value ? (byte)1 : (byte)0);
            else GUI.changed = value;
        }
    }

    internal static Color ColorWhite => new Color(1f, 1f, 1f, 1f);
    internal static Matrix4x4 ScaleMatrix(float scale) =>
        new Matrix4x4 { m00 = scale, m11 = scale, m22 = 1f, m33 = 1f };
    internal static float ClampF(float value, float min, float max) =>
        value < min ? min : value > max ? max : value;
    internal static float Clamp01F(float value) => ClampF(value, 0f, 1f);
    // Match Mathf's ordered comparisons even for NaN and signed zero.
    internal static float MinF(float a, float b) => a < b ? a : b;
    internal static float MaxF(float a, float b) => a > b ? a : b;
    internal static bool ApproximatelyF(float a, float b) =>
        MathF.Abs(b - a) < MaxF(1e-6f * MaxF(MathF.Abs(a), MathF.Abs(b)), 8f * Mathf.Epsilon);

    internal static bool ArcherInGuardSlot(Archer archer) => archer._inGuardSlot_k__BackingField;
    internal static bool KnightIsCharging(Knight knight) => knight._isCharging_k__BackingField;
    internal static bool KnightIsRetreating(Knight knight) => knight._isRetreating_k__BackingField;
    internal static Side KnightSide(Knight knight) => knight._side_k__BackingField;
    internal static int KnightState(StateMachine state) => state._Current_k__BackingField;
    internal static bool CharacterInert(Character character) => character._inert_k__BackingField;
    internal static bool CharacterGrabbed(Character character) => character._grabbed_k__BackingField;
    internal static bool CharacterStationary(Character character) => character._isStationary_k__BackingField;
    internal static bool DamageableIsDead(Damageable damageable) => damageable._isDead_k__BackingField;
    internal static bool EmbarkeeIsEmbarked(Embarkee embarkee) => embarkee._IsEmbarked_k__BackingField;
    internal static bool KingdomHasBorderLoaded(Kingdom kingdom) => kingdom._hasBorderLoaded;
    internal static bool PoppingObjectsToScene() => IslandSaveData._poppingObjectsToScene_k__BackingField;
    internal static int CurrentLand(Game game) => game._currentLand_k__BackingField;
    internal static Portal.State PortalState(Portal portal) => portal._state_k__BackingField;
    // Native pickedUp dispatches through HagletValue<bool>.value rather than
    // reading a Boolean from Droppable. Preserve virtual overrides and null behavior.
    internal static bool DroppablePickedUp(Droppable item)
        => HagletField<bool>.TryRead(item._pickedUp, out bool value) ? value : item.pickedUp;

    internal static bool DroppableIsFake(Droppable item) => item._fake;

    internal static bool EmbarkeeTargetingEmbarkable(Embarkee embarkee)
        => !EmbarkeeIsEmbarked(embarkee) && IsLive(embarkee._embarkable);

    internal static Mover.GoalMode MoverGoalMode(Mover mover) => mover._goalMode_k__BackingField;

    // Generated generic field getters route through PointerToValueGeneric, which can
    // value-box an inline primitive. Read only the known fields of these closed classes.
    private static (IntPtr Class, int Offset) InlineField<T>(string name)
    {
        try
        {
            IntPtr type = Il2CppClassPointerStore<T>.NativeClassPtr;
            if (type == IntPtr.Zero) return (IntPtr.Zero, -1);
            IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(type, name);
            return field == IntPtr.Zero
                ? (IntPtr.Zero, -1)
                : (type, checked((int)IL2CPP.il2cpp_field_get_offset(field)));
        }
        catch { return (IntPtr.Zero, -1); }
    }

    private static IntPtr NativeField<T>(string name)
    {
        try
        {
            var type = Il2CppClassPointerStore<T>.NativeClassPtr;
            if (type == IntPtr.Zero)
            {
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
                type = Il2CppClassPointerStore<T>.NativeClassPtr;
            }
            return type == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(type, name);
        }
        catch { return IntPtr.Zero; }
    }

    private static int NativeInstanceOffset<T>(string name)
    {
        try
        {
            IntPtr field = NativeField<T>(name);
            return field == IntPtr.Zero ? -1 : checked((int)IL2CPP.il2cpp_field_get_offset(field));
        }
        catch { return -1; }
    }

    private static bool TryReadInline<T>(Il2CppObjectBase obj, int offset, out T value) where T : struct
    {
        value = default;
        if (offset <= 0 || ReferenceEquals(obj, null)) return false;
        IntPtr ptr = obj.Pointer;
        if (ptr == IntPtr.Zero) return false;
        value = System.Runtime.CompilerServices.Unsafe.ReadUnaligned<T>((byte*)ptr + offset);
        GC.KeepAlive(obj);
        return true;
    }

    private static class HagletField<T> where T : struct
    {
        private static readonly (IntPtr Class, int Offset) Value = InlineField<Coatsink.Common.HagletValue<T>>("_value");
        private static readonly IntPtr BaseGetter = ResolveGetter();
        [ThreadStatic] private static IntPtr _checkedClass;
        [ThreadStatic] private static bool _inheritsGetter;

        private static IntPtr ResolveGetter()
        {
            try
            {
                return Value.Class == IntPtr.Zero ? IntPtr.Zero :
                    IL2CPP.il2cpp_class_get_method_from_name(Value.Class, "get_value", 0);
            }
            catch { return IntPtr.Zero; }
        }

        internal static bool TryRead(Coatsink.Common.HagletValue<T> obj, out T value)
        {
            value = default;
            if (Value.Offset <= 0 || ReferenceEquals(obj, null)) return false;
            IntPtr ptr = obj.Pointer;
            if (ptr == IntPtr.Zero) return false;
            IntPtr actualClass = IL2CPP.il2cpp_object_get_class(ptr);
            if (actualClass == IntPtr.Zero) return false;
            if (actualClass != Value.Class)
            {
                // Native gameplay dispatches through value. A subclass can only
                // use the inline field when it inherits that exact implementation.
                if (actualClass != _checkedClass)
                {
                    _inheritsGetter = BaseGetter != IntPtr.Zero
                        && IL2CPP.il2cpp_object_get_virtual_method(ptr, BaseGetter) == BaseGetter;
                    _checkedClass = actualClass;
                }
                if (!_inheritsGetter) return false;
            }
            value = System.Runtime.CompilerServices.Unsafe.ReadUnaligned<T>((byte*)ptr + Value.Offset);
            GC.KeepAlive(obj);
            return true;
        }
    }

    internal static bool MoverMovingToGoal(Mover mover)
    {
        var moving = mover._movingToGoal;
        return HagletField<bool>.TryRead(moving, out bool value) ? value : mover.movingToGoal;
    }
    internal static bool KingdomIsDaytime(Kingdom kingdom) => kingdom._isDaytime_k__BackingField;
    internal static int HagletLatestGoto(Coatsink.Common.Haglet haglet)
    {
        var latest = haglet._latestGoto;
        return HagletField<int>.TryRead(latest, out int value) ? value : haglet.latestGoto;
    }
    internal static bool HagletStarted(Coatsink.Common.Haglet haglet)
    {
        var state = haglet._state;
        if (HagletField<Coatsink.Common.Haglet.State>.TryRead(state, out var value))
        {
            if (value == Coatsink.Common.Haglet.State.Started) return true;
            if (value == Coatsink.Common.Haglet.State.Stopped || value == Coatsink.Common.Haglet.State.Completed) return false;
        }
        return haglet.started;
    }

    // Disassembly-verified: get_stopped/get_completed read _state.value and
    // get_executing checks execParams.contexts != None (0). Reading them inline
    // avoids boxing three booleans per Haglet check in HeavyShieldRuntime.Tick.
    internal static bool HagletStoppedAndIdle(Coatsink.Common.Haglet haglet)
    {
        if (haglet == null) return false;
        if (HagletField<Coatsink.Common.Haglet.State>.TryRead(haglet._state, out var value))
            return (value == Coatsink.Common.Haglet.State.Stopped || value == Coatsink.Common.Haglet.State.Completed)
                && haglet.execParams.contexts == Coatsink.Common.Haglet.ExecContext.None;
        return (haglet.stopped || haglet.completed) && !haglet.executing;
    }

    private static class UnityObjectFields
    {
        internal static readonly int CachedPtr = NativeInstanceOffset<UnityEngine.Object>("m_CachedPtr");
        internal static readonly bool HasCachedPtr = CachedPtr >= 2 * IntPtr.Size
            && CachedPtr < 256 && CachedPtr % IntPtr.Size == 0;
    }

    internal static IntPtr CachedPtr(UnityEngine.Object obj, out IntPtr pointer)
    {
        pointer = IntPtr.Zero;
        if (ReferenceEquals(obj, null)) return IntPtr.Zero;
        pointer = obj.Pointer;
        if (pointer == IntPtr.Zero) return IntPtr.Zero;
        if (!UnityObjectFields.HasCachedPtr) return obj.m_CachedPtr;
        IntPtr engine = *(IntPtr*)((byte*)pointer + UnityObjectFields.CachedPtr);
        GC.KeepAlive(obj);
        return engine;
    }

    internal static bool IsLive(UnityEngine.Object obj) =>
        !ReferenceEquals(obj, null) && (CachedPtr(obj, out _) != IntPtr.Zero || obj != null);

    internal static bool IsLive(UnityEngine.Object obj, out IntPtr pointer) =>
        CachedPtr(obj, out pointer) != IntPtr.Zero || (!ReferenceEquals(obj, null) && obj != null);

    // A direct read is enabled only after Unity's own getter agrees on the
    // first live object. Zero cached pointers always take the original path.
    private static int _instanceIdOffset; // 0 unchecked, -1 unavailable/checking, >0 verified
#if (!ANDROID && BIE) || (ANDROID && (KTC_GAME_248 || KTC_GAME_250))
    internal static int ComponentLookupReadyState => System.Threading.Volatile.Read(ref ComponentLookup<Embarkee>.State);
    internal static int ObjectLinksReadyState => System.Threading.Volatile.Read(ref ObjectLinks.State);
    internal static int InstanceIdOffsetState => System.Threading.Volatile.Read(ref _instanceIdOffset);
#endif
    private static class InstanceIdCall
    {
        internal static readonly delegate* unmanaged[Cdecl]<int> Offset =
            (delegate* unmanaged[Cdecl]<int>)UnityTimeRead.Resolve("UnityEngine.Object::GetOffsetOfInstanceIDInCPlusPlusObject()");
    }

    internal static int InstanceId(UnityEngine.Object obj)
    {
        if (ReferenceEquals(obj, null)) return 0;
        IntPtr ptr = CachedPtr(obj, out _);
        if (ptr == IntPtr.Zero) return obj.GetInstanceID();
        int offset = System.Threading.Volatile.Read(ref _instanceIdOffset);
        if (offset > 0)
        {
            int id = *(int*)((byte*)ptr + offset);
            GC.KeepAlive(obj);
            return id;
        }

        int expected = obj.GetInstanceID();
        if (offset == 0 && System.Threading.Interlocked.CompareExchange(ref _instanceIdOffset, -1, 0) == 0)
        {
#if ANDROID
            int candidate = InstanceIdCall.Offset != null ? InstanceIdCall.Offset() : 0;
#else
            int candidate = InstanceIdCall.Offset != null ? InstanceIdCall.Offset() : UnityEngine.Object.OffsetOfInstanceIDInCPlusPlusObject;
#endif
            if (candidate > 0 && candidate < 256 && candidate % sizeof(int) == 0
                && expected != 0 && obj.m_CachedPtr == ptr && *(int*)((byte*)ptr + candidate) == expected)
                System.Threading.Volatile.Write(ref _instanceIdOffset, candidate);
        }
        return expected;
    }

    internal static Managers ManagersInst()
    {
        var managers = Managers._Inst;
        return IsLive(managers) ? managers : Managers.Inst;
    }

    internal static BiomeHolder BiomeHolderInst()
    {
        var holder = BiomeHolder.inst;
        return IsLive(holder) ? holder : BiomeHolder.Inst;
    }

    private static bool IsLiveNative(Il2CppObjectBase obj) => obj != null && !obj.WasCollected;

    internal static NetworkPostbox NetworkPostboxInst()
    {
        var postbox = NetworkPostbox._inst;
        if (!IsLiveNative(postbox)) postbox = NetworkPostbox.Instance;
        return IsLiveNative(postbox) ? postbox : null;
    }

#if BIE && !ANDROID
    internal readonly record struct SemiCrpcStamp(IntPtr Postbox, IntPtr Header, IntPtr Object, IntPtr Engine,
        IntPtr Lookup, int LookupVersion, int LookupCount,
        IntPtr SemiStatic, int SemiStaticVersion, int SemiStaticCount,
        IntPtr Dynamic, int DynamicVersion, int DynamicCount,
        IntPtr Methods, int MethodCount, int NetId, CRPCType Type);

    // Only cache a successful lookup. Parent and referenced object are live checks on
    // every call, including on a cache hit. These tables can change within a frame.
    internal static bool SemiCrpcHeaderMatches(ref SemiCrpcStamp previous, NetworkPostbox postbox,
        CRPCHeader header, GameObject root, Payable payable, bool observeFrame, bool requireSemiStatic = false)
    {
        if (!IsLiveNative(postbox) || !IsLive(root) || !IsLive(payable) || !IsLiveNative(header)
            || NetworkPostboxInst()?.Pointer != postbox.Pointer
            || payable.parentHeaderRef?.Pointer != header.Pointer)
        {
            previous = default;
            return false;
        }

        var referenced = header.referencedGO;
        var methods = header.RemoteMethodList;
        var lookup = postbox.MasterSemiCRPCHLookup;
        var index = postbox.SemiStaticObjects;
        if (!IsLive(referenced) || referenced.Pointer != root.Pointer
            || methods == null || methods._size < 3 || lookup == null || index == null)
        {
            previous = default;
            return false;
        }

        SemiCrpcStamp current = default;
        if (observeFrame)
        {
            var dynamicObjects = postbox.DynamicObjects;
            // SemiStaticObjects is the ID index used for these registrations. Retain
            // DynamicObjects in the stamp as well so either table's rebuild expires it.
            if (dynamicObjects != null && root.m_CachedPtr != IntPtr.Zero)
            {
                current = new SemiCrpcStamp(postbox.Pointer, header.Pointer, root.Pointer, root.m_CachedPtr,
                    lookup.Pointer, lookup._version, lookup._count, index.Pointer, index._version, index._count,
                    dynamicObjects.Pointer, dynamicObjects._version, dynamicObjects._count,
                    methods.Pointer, methods._size, header.netID, header.headerType);
                if (current == previous && (!requireSemiStatic || current.Type == CRPCType.SemiStatic)) return true;
            }
            previous = default;
        }

        short id = header.NetID;
        bool matches = id != 0 && (!requireSemiStatic || header.HeaderType == CRPCType.SemiStatic)
            && lookup.TryGetValue(root, out var found) && found?.Pointer == header.Pointer
            && index.TryGetValue(id, out var indexed) && indexed?.Pointer == header.Pointer;
        if (!matches) previous = default;
        else if (current.Dynamic != IntPtr.Zero && unchecked((short)current.NetId) == id
            && (!requireSemiStatic || current.Type == CRPCType.SemiStatic)
            && DictionaryStampCheck<GameObject>.Supports(root, header)
            && DictionaryStampCheck<short>.Supports(id, header))
            previous = current;
        return matches;
    }

    // Dictionary version semantics vary by runtime. Probe real native dictionaries
    // once per closed key type, without mutating the postbox or a game's registrations.
    private static class DictionaryStampCheck<TKey>
    {
        private static bool? _supported;

        internal static bool Supports(TKey key, CRPCHeader value)
        {
            if (_supported.HasValue) return _supported.Value;
            try
            {
                var probe = new Il2CppSystem.Collections.Generic.Dictionary<TKey, CRPCHeader>();
                var empty = (probe._version, probe._count);
                probe.Add(key, value);
                var added = (probe._version, probe._count);
                probe[key] = null;
                var replaced = (probe._version, probe._count);
                bool removed = probe.Remove(key);
                return (_supported = empty != added && added != replaced && removed
                    && replaced != (probe._version, probe._count)).Value;
            }
            catch { _supported = false; return false; }
        }
    }
#endif

    private readonly struct NativeUnityRef
    {
        internal readonly IntPtr Object, Engine;
        internal NativeUnityRef(IntPtr obj, IntPtr engine) => (Object, Engine) = (obj, engine);
    }

    private static class ObjectLinks
    {
        internal static readonly int CachedPtrOffset = UnityObjectFields.CachedPtr;
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> ComponentTransform =
            Resolve("UnityEngine.Component::get_transform_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> ComponentGameObject =
            Resolve("UnityEngine.Component::get_gameObject_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> GameObjectTransform =
            Resolve("UnityEngine.GameObject::get_transform_Injected");
        internal static int State; // 0 unchecked, -1 unavailable/checking, 1 verified odd, 2 verified even slots

        private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr> Resolve(string method)
        {
            IntPtr call = UnityTimeRead.Resolve(method + "(System.IntPtr)");
            if (call == IntPtr.Zero) call = UnityTimeRead.Resolve(method);
            return (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)call;
        }

        // Unity 6 Object.MarshalledUnityObject / GCHandle native code distinguishes
        // odd GC handles from even managed reference slots.
        private static IntPtr ReadTarget(IntPtr handle, bool allowEven, out bool usedEven)
        {
            usedEven = false;
            long address = handle.ToInt64();
            if ((address & 1) != 0) return IL2CPP.il2cpp_gchandle_get_target(handle);
            if (!allowEven || (ulong)address < 0x10000UL || (address & (IntPtr.Size - 1)) != 0)
                return IntPtr.Zero;
            usedEven = true;
            return *(IntPtr*)handle;
        }

        internal static bool TryDecode(IntPtr handle, out NativeUnityRef result)
        {
            result = default;
            if (handle == IntPtr.Zero) return false;
            IntPtr obj = ReadTarget(handle, System.Threading.Volatile.Read(ref State) >= 2, out _);
            if (obj == IntPtr.Zero) return false;
            IntPtr engine = *(IntPtr*)((byte*)obj + CachedPtrOffset);
            if (engine == IntPtr.Zero) return false;
            result = new NativeUnityRef(obj, engine);
            return true;
        }

        internal static bool Matches(IntPtr handle, UnityEngine.Object expected) =>
            Matches(handle, expected, allowEven: System.Threading.Volatile.Read(ref State) >= 2, out _);

        internal static bool Matches(IntPtr handle, UnityEngine.Object expected, bool allowEven, out bool usedEven)
        {
            // Prove object identity before accepting its native object address.
            usedEven = false;
            if (handle == IntPtr.Zero || ReferenceEquals(expected, null)) return false;
            IntPtr engine = CachedPtr(expected, out IntPtr expectedPointer);
            if (engine == IntPtr.Zero) return false;
            IntPtr obj = ReadTarget(handle, allowEven, out usedEven);
            return obj != IntPtr.Zero && obj == expectedPointer
                && *(IntPtr*)((byte*)obj + CachedPtrOffset) == engine;
        }

        internal static bool Ready(Component component, IntPtr ptr)
        {
            int state = System.Threading.Volatile.Read(ref State);
            if (state != 0) return state > 0;
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
            // The desktop Unity 6 handle tagging is not a contract of the Android player.
            return false;
#else
            if (System.Threading.Interlocked.CompareExchange(ref State, -1, 0) != 0) return false;
            if (CachedPtrOffset <= 0 || CachedPtrOffset >= 256 || CachedPtrOffset % IntPtr.Size != 0
                || ComponentTransform == null || ComponentGameObject == null || GameObjectTransform == null)
                return false;
            try
            {
                var expectedObject = component.gameObject;
                var expectedTransform = component.transform;
                if (!IsLive(expectedObject) || !IsLive(expectedTransform)
                    || !Matches(ComponentGameObject(ptr), expectedObject, allowEven: true, out bool even1)
                    || !Matches(ComponentTransform(ptr), expectedTransform, allowEven: true, out bool even2)
                    || !Matches(GameObjectTransform(expectedObject.m_CachedPtr), expectedTransform, allowEven: true, out bool even3))
                    return false;
                System.Threading.Volatile.Write(ref State, even1 || even2 || even3 ? 2 : 1);
                return true;
            }
            catch { return false; }
#endif
        }
    }

    private static bool TryComponentLink(Component component, bool transform, out NativeUnityRef result)
    {
        result = default;
        IntPtr ptr = CachedPtr(component, out _);
        if (ptr == IntPtr.Zero || !ObjectLinks.Ready(component, ptr)) return false;
        IntPtr handle = transform ? ObjectLinks.ComponentTransform(ptr) : ObjectLinks.ComponentGameObject(ptr);
        bool success = ObjectLinks.TryDecode(handle, out result);
        GC.KeepAlive(component);
        return success;
    }

    private static GameObject ManagedGameObject(Component component)
        => IsLive(component) ? component.gameObject : null;

    internal static IntPtr ComponentGameObjectPtr(Component component)
    {
        if (TryComponentLink(component, false, out var link)) return link.Engine;
        var root = ManagedGameObject(component);
        return IsLive(root) ? root.m_CachedPtr : IntPtr.Zero;
    }

    internal static int ComponentGameObjectLayer(Component component)
    {
        if (RendererReadCalls.Layer != null && TryComponentLink(component, false, out var root))
            return RendererReadCalls.Layer(root.Engine);
        var obj = ManagedGameObject(component);
        return IsLive(obj) ? GameObjectLayer(obj) : 0;
    }

    internal static void ComponentSetGameObjectLayer(Component component, int value)
    {
        if (RenderWrites.SetLayer != null && RendererReadCalls.Layer != null
            && TryComponentLink(component, false, out var root))
        {
            if (RendererReadCalls.Layer(root.Engine) != value) RenderWrites.SetLayer(root.Engine, value);
            return;
        }
        var obj = ManagedGameObject(component);
        if (IsLive(obj) && GameObjectLayer(obj) != value) GameObjectSetLayer(obj, value);
    }

    internal static IntPtr ComponentGameObjectObjectPtr(Component component)
    {
        if (TryComponentLink(component, false, out var link)) return link.Object;
        var root = ManagedGameObject(component);
        return IsLive(root, out IntPtr pointer) ? pointer : IntPtr.Zero;
    }

    internal static IntPtr ComponentTransformPtr(Component component)
        => TryComponentLink(component, true, out var link) ? link.Engine
            : IsLive(component) ? component.transform?.m_CachedPtr ?? IntPtr.Zero : IntPtr.Zero;

    internal static IntPtr ComponentTransformObjectPtr(Component component)
    {
        if (TryComponentLink(component, true, out var link)) return link.Object;
        var transform = IsLive(component) ? component.transform : null;
        return IsLive(transform, out IntPtr pointer) ? pointer : IntPtr.Zero;
    }

    internal static IntPtr GameObjectTransformPtr(GameObject obj)
    {
        IntPtr ptr = CachedPtr(obj, out _);
        if (ptr == IntPtr.Zero && obj == null) return IntPtr.Zero;
        if (ptr != IntPtr.Zero && System.Threading.Volatile.Read(ref ObjectLinks.State) > 0
            && ObjectLinks.TryDecode(ObjectLinks.GameObjectTransform(ptr), out var link))
        {
            GC.KeepAlive(obj);
            return link.Engine;
        }
        return obj.transform?.m_CachedPtr ?? IntPtr.Zero;
    }

    internal static int ComponentGameObjectInstanceId(Component component)
    {
        int offset = System.Threading.Volatile.Read(ref _instanceIdOffset);
        if (offset > 0 && TryComponentLink(component, false, out var link))
        {
            int id = *(int*)((byte*)link.Engine + offset);
            GC.KeepAlive(component);
            return id;
        }
        return InstanceId(ManagedGameObject(component));
    }

    internal static bool TryComponentGameObjectIdentity(Component component, out IntPtr pointer, out int id)
    {
        int offset = System.Threading.Volatile.Read(ref _instanceIdOffset);
        if (offset > 0 && TryComponentLink(component, false, out var root))
        {
            pointer = root.Object;
            id = *(int*)((byte*)root.Engine + offset);
            GC.KeepAlive(component);
            return id != 0;
        }
        var obj = ManagedGameObject(component);
        bool live = IsLive(obj);
        pointer = live ? obj.Pointer : IntPtr.Zero;
        id = live ? InstanceId(obj) : 0;
        return id != 0;
    }

    internal static bool ComponentActiveInHierarchy(Component component)
    {
        if (Active != null && TryComponentLink(component, false, out var link))
        {
            bool active = Active(link.Engine) != 0;
            GC.KeepAlive(component);
            return active;
        }
        var root = ManagedGameObject(component);
        return IsLive(root) && ActiveInHierarchy(root);
    }

    internal static Vector3 ComponentPosition(Component component) =>
        TryComponentLink(component, true, out var link) ? ReadPosition(link.Engine)
            : IsLive(component) ? Position(component.transform) : default;

    internal static Vector3 ComponentLocalScale(Component component) =>
        TryComponentLink(component, true, out var link) ? ReadLocalScale(link.Engine)
            : IsLive(component) ? LocalScale(component.transform) : default;

    internal static Vector3 ComponentLossyScale(Component component) =>
        TransformCalls.LossyScale != null && TryComponentLink(component, true, out var link)
            ? ReadLossyScale(link.Engine) : IsLive(component) ? LossyScale(component.transform) : default;

    internal static Vector3 GameObjectPosition(GameObject obj)
    {
        var ptr = GameObjectTransformPtr(obj);
        return ptr != IntPtr.Zero ? ReadPosition(ptr) : IsLive(obj) ? Position(obj.transform) : default;
    }

    internal static Vector3 GameObjectLocalScale(GameObject obj)
    {
        var ptr = GameObjectTransformPtr(obj);
        return ptr != IntPtr.Zero ? ReadLocalScale(ptr) : IsLive(obj) ? LocalScale(obj.transform) : default;
    }

    internal static bool TransformIsInLayer(Transform transform, Transform layer)
        => IsLive(transform) && IsLive(layer)
            && (transform.Pointer == layer.Pointer || TransformIsChildOf(transform, layer));

    internal static bool ComponentIsInLayer(Component component, Transform layer)
    {
        if (!IsLive(layer) || !IsLive(component)) return false;
        var parent = layer.m_CachedPtr;
        if (parent != IntPtr.Zero && TransformCalls.IsChildOf != null
            && TryComponentLink(component, true, out var link))
            return link.Engine == parent || TransformCalls.IsChildOf(link.Engine, parent) != 0;
        return TransformIsInLayer(component.transform, layer);
    }

    internal static bool GameObjectIsInLayer(GameObject obj, Transform layer)
    {
        if (!IsLive(layer) || !IsLive(obj)) return false;
        if (TransformCalls.IsChildOf != null)
        {
            var parent = layer.m_CachedPtr;
            var child = GameObjectTransformPtr(obj);
            if (parent != IntPtr.Zero && child != IntPtr.Zero)
                return child == parent || TransformCalls.IsChildOf(child, parent) != 0;
        }
        return TransformIsInLayer(obj.transform, layer);
    }

    private static class ComponentLookup<T> where T : Component
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr> Read = Resolve();
        private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr> Resolve()
        {
            // Unlike GetComponent, TryGetComponent does not create a missing-component
            // placeholder on a miss. Keep the proof live: an Embarkee can be added later.
            const string method = "UnityEngine.GameObject::TryGetComponentInternal_Injected";
            IntPtr call = UnityTimeRead.Resolve(method + "(System.IntPtr,System.Type)");
            if (call == IntPtr.Zero) call = UnityTimeRead.Resolve(method);
            return (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)call;
        }
        internal static readonly Il2CppSystem.Type Type = ResolveType();
        internal static int State;

        private static Il2CppSystem.Type ResolveType()
        {
            try { return Il2CppType.Of<T>(); }
            catch { return null; }
        }
    }

    internal static T ComponentLookupOnRoot<T>(Component component) where T : Component
    {
        if (TryComponentLink(component, false, out var root)
            && TryLookupComponentOnEngine(root.Engine, component, out T result)) return result;
        return IsLive(component) ? component.GetComponent<T>() : null;
    }

    internal static bool TryLookupComponentOnEngine<T>(IntPtr rootEngine, Component witness, out T result)
        where T : Component
        => TryLookupComponent(rootEngine, witness, null, out result);

    internal static T GameObjectLookup<T>(GameObject root) where T : Component
    {
        if (!IsLive(root)) return null;
        return TryLookupComponent(root.m_CachedPtr, null, root, out T result) ? result : root.GetComponent<T>();
    }

    private static bool TryLookupComponent<T>(IntPtr root, Component witness, GameObject obj, out T result) where T : Component
    {
        result = null;
        var type = ComponentLookup<T>.Type;
        if (root == IntPtr.Zero || ComponentLookup<T>.Read == null || ReferenceEquals(type, null)
            || !ComponentLookupReady<T>(witness, obj, root)) return false;
        IntPtr handle = ComponentLookup<T>.Read(root, type.Pointer);
        GC.KeepAlive(type);
        GC.KeepAlive(witness);
        GC.KeepAlive(obj);
        if (handle == IntPtr.Zero) return true;
        if (!ObjectLinks.TryDecode(handle, out var link)) return false;
        result = Il2CppInterop.Runtime.Runtime.Il2CppObjectPool.Get<T>(link.Object);
        return true;
    }

    private static bool ComponentLookupReady<T>(Component component, GameObject obj, IntPtr root) where T : Component
    {
        int state = System.Threading.Volatile.Read(ref ComponentLookup<T>.State);
        if (state != 0) return state > 0;
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
        return false; // Desktop's tagged object handles are not an Android ABI.
#else
        if (System.Threading.Interlocked.CompareExchange(ref ComponentLookup<T>.State, -1, 0) != 0) return false;
        try
        {
            component ??= obj.transform;
            if (!IsLive(component) || !ObjectLinks.Ready(component, component.m_CachedPtr)) return false;
            var type = Il2CppType.Of<Transform>();
            var expected = component.transform;
            bool match = ObjectLinks.Matches(ComponentLookup<T>.Read(root, type.Pointer), expected);
            GC.KeepAlive(type);
            if (!match) return false;
            System.Threading.Volatile.Write(ref ComponentLookup<T>.State, 1);
            return true;
        }
        catch { return false; }
#endif
    }

    internal static bool ActiveInHierarchy(GameObject obj)
    {
        IntPtr ptr = obj.m_CachedPtr;
        return Active != null && ptr != IntPtr.Zero ? Active(ptr) != 0 : obj.activeInHierarchy;
    }

    private static class ActiveSelfCall
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> Read =
            (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.GameObject::get_activeSelf_Injected");
    }

    internal static bool ActiveSelf(GameObject obj)
    {
        IntPtr ptr = obj.m_CachedPtr;
        return ptr != IntPtr.Zero && ActiveSelfCall.Read != null ? ActiveSelfCall.Read(ptr) != 0 : obj.activeSelf;
    }

    private static class TransformCalls
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void> Position =
            (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)UnityTimeRead.Resolve("UnityEngine.Transform::get_position_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void> LocalScale =
            (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)UnityTimeRead.Resolve("UnityEngine.Transform::get_localScale_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void> LocalPosition =
            (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)UnityTimeRead.Resolve("UnityEngine.Transform::get_localPosition_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void> LossyScale =
            (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)UnityTimeRead.Resolve("UnityEngine.Transform::get_lossyScale_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void> SetPosition =
            (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)UnityTimeRead.Resolve("UnityEngine.Transform::set_position_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void> SetLocalScale =
            (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)UnityTimeRead.Resolve("UnityEngine.Transform::set_localScale_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void> SetLocalPosition =
            (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)UnityTimeRead.Resolve("UnityEngine.Transform::set_localPosition_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Matrix4x4*, void> Matrix =
            (delegate* unmanaged[Cdecl]<IntPtr, Matrix4x4*, void>)UnityTimeRead.Resolve("UnityEngine.Transform::get_localToWorldMatrix_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> Parent =
            (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)UnityTimeRead.Resolve("UnityEngine.Transform::GetParent_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte> IsChildOf =
            (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.Transform::IsChildOf_Injected");
    }

    private static class SceneCall
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, UnityEngine.SceneManagement.Scene*, void> Read =
            (delegate* unmanaged[Cdecl]<IntPtr, UnityEngine.SceneManagement.Scene*, void>)UnityTimeRead.Resolve("UnityEngine.GameObject::get_scene_Injected");
#if KTC_GAME_248 || KTC_GAME_250
        internal static readonly delegate* unmanaged[Cdecl]<void*, byte> Valid =
            (delegate* unmanaged[Cdecl]<void*, byte>)UnityTimeRead.Resolve("UnityEngine.SceneManagement.Scene::IsValidInternal_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<void*, byte> Loaded =
            (delegate* unmanaged[Cdecl]<void*, byte>)UnityTimeRead.Resolve("UnityEngine.SceneManagement.Scene::GetIsLoadedInternal_Injected");
#else
        internal static readonly delegate* unmanaged[Cdecl]<int, byte> Valid =
            (delegate* unmanaged[Cdecl]<int, byte>)ResolveSceneCall("IsValidInternal");
        internal static readonly delegate* unmanaged[Cdecl]<int, byte> Loaded =
            (delegate* unmanaged[Cdecl]<int, byte>)ResolveSceneCall("GetIsLoadedInternal");

        private static IntPtr ResolveSceneCall(string method)
        {
            const string scene = "UnityEngine.SceneManagement.Scene::";
            IntPtr call = UnityTimeRead.Resolve(scene + method + "(System.Int32)");
            return call != IntPtr.Zero ? call : UnityTimeRead.Resolve(scene + method);
        }
#endif
    }

    internal static bool IsMainSceneActive()
    {
#if !ANDROID
        if (SceneCall.Valid != null && SceneCall.Loaded != null)
        {
            var scene = ProgramDirector.mainSceneRef;
#if KTC_GAME_248 || KTC_GAME_250
            return SceneCall.Valid(&scene.m_Handle) != 0 && SceneCall.Loaded(&scene.m_Handle) != 0;
#else
            return SceneCall.Valid(scene.m_Handle) != 0 && SceneCall.Loaded(scene.m_Handle) != 0;
#endif
        }
#endif
        return ProgramDirector.IsMainSceneActive();
    }

    private static UnityEngine.SceneManagement.Scene ReadScene(IntPtr ptr)
    {
        UnityEngine.SceneManagement.Scene scene = default;
        if (SceneCall.Read != null) SceneCall.Read(ptr, &scene);
        else GameObject.get_scene_Injected(ptr, out scene);
        return scene;
    }

    private static int ReadSceneHandle(UnityEngine.SceneManagement.Scene scene)
    {
#if KTC_GAME_248 || KTC_GAME_250
        return scene.m_Handle.m_Value.m_Data;
#else
        return scene.m_Handle;
#endif
    }

    internal static int SceneHandle(GameObject obj)
    {
        if (ReferenceEquals(obj, null)) return default;
        IntPtr ptr = obj.m_CachedPtr;
        if (ptr == IntPtr.Zero) return IsLive(obj) ? obj.scene.handle : default;
        int result = ReadSceneHandle(ReadScene(ptr));
        GC.KeepAlive(obj);
        return result;
    }

    internal static int ComponentSceneHandle(Component component)
        => TryComponentLink(component, false, out var root)
            ? ReadSceneHandle(ReadScene(root.Engine)) : SceneHandle(ManagedGameObject(component));

    internal static bool TryReadComponentRoot(Component component, bool readActive,
        out IntPtr objectPtr, out int id, out bool validScene, out bool active, out IntPtr rootEngine)
    {
        objectPtr = rootEngine = IntPtr.Zero;
        id = 0;
        validScene = active = false;
        int offset = System.Threading.Volatile.Read(ref _instanceIdOffset);
        if (offset <= 0 || SceneCall.Valid == null || (readActive && Active == null)
            || !TryComponentLink(component, false, out var root)) return false;
        var scene = ReadScene(root.Engine);
#if KTC_GAME_248 || KTC_GAME_250
        validScene = SceneCall.Valid(&scene.m_Handle) != 0;
#else
        validScene = SceneCall.Valid(scene.m_Handle) != 0;
#endif
        objectPtr = root.Object;
        rootEngine = root.Engine;
        id = *(int*)((byte*)root.Engine + offset);
        active = validScene && readActive && Active(root.Engine) != 0;
        GC.KeepAlive(component);
        return true;
    }

    internal static Vector3 Position(Transform t)
    {
        if (ReferenceEquals(t, null)) return default;
        IntPtr ptr = t.m_CachedPtr;
        if (ptr == IntPtr.Zero) return IsLive(t) ? t.position : default;
        return ReadPosition(ptr);
    }

    private static Vector3 ReadPosition(IntPtr ptr)
    {
        Vector3 value = default;
        if (TransformCalls.Position != null) TransformCalls.Position(ptr, &value);
        else Transform.get_position_Injected(ptr, out value);
        return value;
    }

    internal static Vector3 LocalScale(Transform t)
    {
        if (ReferenceEquals(t, null)) return default;
        IntPtr ptr = CachedPtr(t, out _);
        return ptr == IntPtr.Zero ? (t != null ? t.localScale : default) : LocalScale(t, ptr);
    }

    internal static Vector3 LocalScale(Transform t, IntPtr enginePointer)
    {
        Vector3 scale = ReadLocalScale(enginePointer);
        GC.KeepAlive(t);
        return scale;
    }

    private static Vector3 ReadLocalScale(IntPtr ptr)
    {
        Vector3 value = default;
        if (TransformCalls.LocalScale != null) TransformCalls.LocalScale(ptr, &value);
        else Transform.get_localScale_Injected(ptr, out value);
        return value;
    }

    internal static Vector3 LocalPosition(Transform t)
    {
        if (ReferenceEquals(t, null)) return default;
        IntPtr ptr = t.m_CachedPtr;
        if (ptr == IntPtr.Zero) return IsLive(t) ? t.localPosition : default;
        Vector3 value = default;
        if (TransformCalls.LocalPosition != null) TransformCalls.LocalPosition(ptr, &value);
#if KTC_GAME_250
        else return t.localPosition; // This lane also supports older generated 2.5 references.
#else
        else Transform.get_localPosition_Injected(ptr, out value);
#endif
        return value;
    }

    internal static Vector3 LossyScale(Transform t)
    {
        if (ReferenceEquals(t, null)) return default;
        IntPtr ptr = t.m_CachedPtr;
        if (ptr == IntPtr.Zero) return IsLive(t) ? t.lossyScale : default;
        if (TransformCalls.LossyScale != null) return ReadLossyScale(ptr);
#if KTC_GAME_250
        return t.lossyScale; // This lane also supports older generated 2.5 references.
#else
        Transform.get_lossyScale_Injected(ptr, out var value);
        return value;
#endif
    }

    private static Vector3 ReadLossyScale(IntPtr ptr)
    {
        Vector3 value = default;
        TransformCalls.LossyScale(ptr, &value);
        return value;
    }

    internal static void TransformSetPosition(Transform t, Vector3 value)
    {
        if (ReferenceEquals(t, null)) return;
        IntPtr ptr = t.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(t)) t.position = value; return; }
        if (TransformCalls.SetPosition != null) TransformCalls.SetPosition(ptr, &value);
        else Transform.set_position_Injected(ptr, ref value);
    }

    internal static void TransformSetLocalScale(Transform t, Vector3 value)
    {
        if (ReferenceEquals(t, null)) return;
        IntPtr ptr = t.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(t)) t.localScale = value; return; }
        if (TransformCalls.SetLocalScale != null) TransformCalls.SetLocalScale(ptr, &value);
        else Transform.set_localScale_Injected(ptr, ref value);
    }

    internal static void TransformSetLocalPosition(Transform t, Vector3 value)
    {
        if (ReferenceEquals(t, null)) return;
        IntPtr ptr = t.m_CachedPtr;
        if (ptr == IntPtr.Zero) { if (IsLive(t)) t.localPosition = value; return; }
        if (TransformCalls.SetLocalPosition != null) TransformCalls.SetLocalPosition(ptr, &value);
#if KTC_GAME_250
        else t.localPosition = value;
#else
        else Transform.set_localPosition_Injected(ptr, ref value);
#endif
    }

    internal static bool TransformIsChildOf(Transform child, Transform parent)
    {
        IntPtr childPtr = CachedPtr(child, out _);
        if (childPtr == IntPtr.Zero && child == null) return false;
        IntPtr parentPtr = CachedPtr(parent, out _);
        if (parentPtr == IntPtr.Zero && parent == null) return false;
        if (childPtr == IntPtr.Zero || parentPtr == IntPtr.Zero || TransformCalls.IsChildOf == null)
            return child.IsChildOf(parent);
        bool result = TransformCalls.IsChildOf(childPtr, parentPtr) != 0;
        GC.KeepAlive(child);
        GC.KeepAlive(parent);
        return result;
    }

    private static int _parentLinkState;

    // A successful read with a zero object pointer means the Transform has no
    // parent. The handle itself is never exposed as a parent identity.
    internal static bool TryTransformParentObjectPtr(Transform child, out IntPtr parent)
    {
        parent = IntPtr.Zero;
        if (ReferenceEquals(child, null)) return false;
        IntPtr ptr = child.m_CachedPtr;
        if (ptr == IntPtr.Zero || TransformCalls.Parent == null || !ObjectLinks.Ready(child, ptr)) return false;
        int state = System.Threading.Volatile.Read(ref _parentLinkState);
        if (state < 0) return false;

        IntPtr handle = TransformCalls.Parent(ptr);
        if (handle == IntPtr.Zero) return state > 0;
        if (state == 0)
        {
            if (System.Threading.Interlocked.CompareExchange(ref _parentLinkState, -1, 0) != 0) return false;
            try
            {
                if (!ObjectLinks.Matches(handle, child.parent)) return false;
                System.Threading.Volatile.Write(ref _parentLinkState, 1);
            }
            catch { return false; }
        }
        if (!ObjectLinks.TryDecode(handle, out var result)) return false;
        parent = result.Object;
        GC.KeepAlive(child);
        return true;
    }

    internal static Vector3 TransformPoint(Transform transform, Vector3 local)
    {
        IntPtr ptr = transform.m_CachedPtr;
        if (ptr == IntPtr.Zero) return transform.TransformPoint(local);
        Transform.TransformPoint_Injected(ptr, ref local, out Vector3 world);
        return world;
    }

    internal static Transform ReadTransformParent(Transform child, Transform cached)
    {
        if (TryTransformParentObjectPtr(child, out IntPtr parent))
        {
            if (parent == IntPtr.Zero) return null;
            if (IsLive(cached) && cached.Pointer == parent) return cached;
        }
        return child.parent;
    }

    internal static bool TryReadRendererContent(SpriteRenderer renderer, out bool hasContent)
    {
        hasContent = false;
        if (RenderWrites.Sprite == null || RenderWrites.SharedMaterial == null
            || !IsLive(renderer) || renderer.m_CachedPtr == IntPtr.Zero
            || !ObjectLinks.Ready(renderer, renderer.m_CachedPtr)) return false;
        IntPtr sprite = SpriteRendererSpriteHandle(renderer), material = RendererSharedMaterialHandle(renderer);
        if (sprite == IntPtr.Zero || material == IntPtr.Zero) return true;
        if (!ObjectLinks.TryDecode(sprite, out _) || !ObjectLinks.TryDecode(material, out _)) return false;
        hasContent = true;
        return true;
    }

    internal static Matrix4x4 LocalToWorldMatrix(Transform t)
    {
        if (ReferenceEquals(t, null)) return default;
        IntPtr ptr = t.m_CachedPtr;
        if (ptr == IntPtr.Zero) return IsLive(t) ? t.localToWorldMatrix : default;
        Matrix4x4 value = default;
        if (TransformCalls.Matrix != null) TransformCalls.Matrix(ptr, &value);
        else Transform.get_localToWorldMatrix_Injected(ptr, out value);
        return value;
    }

    private static class AnimatorCall
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int, float> GetFloat =
            (delegate* unmanaged[Cdecl]<IntPtr, int, float>)UnityTimeRead.Resolve("UnityEngine.Animator::GetFloatID_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int, float, void> SetFloat =
            (delegate* unmanaged[Cdecl]<IntPtr, int, float, void>)UnityTimeRead.Resolve("UnityEngine.Animator::SetFloatID_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, int, int, AnimatorStateInfo*, void> Read =
            (delegate* unmanaged[Cdecl]<IntPtr, int, int, AnimatorStateInfo*, void>)UnityTimeRead.Resolve("UnityEngine.Animator::GetAnimatorStateInfo_Injected");
    }

    internal static float AnimatorGetFloat(Animator animator, int parameter)
    {
        IntPtr ptr = animator.m_CachedPtr;
        return ptr != IntPtr.Zero && AnimatorCall.GetFloat != null
            ? AnimatorCall.GetFloat(ptr, parameter) : animator.GetFloat(parameter);
    }

    internal static void AnimatorSetFloat(Animator animator, int parameter, float value)
    {
        if (!IsLive(animator)) return;
        IntPtr ptr = animator.m_CachedPtr;
        if (ptr != IntPtr.Zero && AnimatorCall.SetFloat != null) AnimatorCall.SetFloat(ptr, parameter, value);
        else animator.SetFloat(parameter, value);
    }

    internal static bool TryGetCurrentAnimatorStateInfo(Animator animator, int layer, out AnimatorStateInfo state)
    {
        state = default;
        if (!IsLive(animator)) return false;
        IntPtr ptr = animator.m_CachedPtr;
        if (ptr != IntPtr.Zero && AnimatorCall.Read != null)
        {
            AnimatorStateInfo value = default;
            AnimatorCall.Read(ptr, layer, (int)StateInfoIndex.CurrentState, &value);
            state = value;
        }
#if !ANDROID
        else if (ptr != IntPtr.Zero) Animator.GetAnimatorStateInfo_Injected(ptr, layer, StateInfoIndex.CurrentState, out state);
#endif
        else state = animator.GetCurrentAnimatorStateInfo(layer);
        return true;
    }

    private static int _authFrame, _onlineFrame, _presentFrame, _caughtUpFrame, _biomeFrame;
    private static bool _authority, _online, _clientPresent, _clientCaughtUp;
    internal readonly record struct NetworkStamp(IntPtr Boss, IntPtr Router, IntPtr Connection, int Flags);
    private static NetworkStamp _authSource, _onlineSource, _presentSource, _caughtUpSource;
    private static (IntPtr Holder, IntPtr Campaign, int Override, int Host, int Saved, NetworkStamp Network) _biomeSource;
    private static int _biomeIndex;

    private static class NetworkFields
    {
        internal static readonly IntPtr Boss = NativeField<NetworkBigBoss>("_inst");
        internal static readonly int Router = NativeInstanceOffset<NetworkBigBoss>("_activeNetRouter");
        internal static readonly int Connection = NativeInstanceOffset<UNetRouter>("connection");
        internal static readonly int Host = NativeInstanceOffset<UNetRouter>("isHost");
        internal static readonly int Client = NativeInstanceOffset<UNetRouter>("isClient");
        internal static readonly int Connected = NativeInstanceOffset<UNetRouter>("host_hasClientConnected");
        internal static readonly int HostCaughtUp = NativeInstanceOffset<UNetRouter>("host_hasClientCaughtUp");
        internal static readonly int ClientCaughtUp = NativeInstanceOffset<UNetRouter>("client_hasCaughtUp");
        internal static readonly bool Ready = UnityObjectFields.HasCachedPtr && Boss != IntPtr.Zero
            && Router > 0 && Connection > 0 && Host > 0 && Client > 0 && Connected > 0
            && HostCaughtUp > 0 && ClientCaughtUp > 0;
    }

    internal static NetworkStamp NetworkSource() => NetworkSource(FrameCount());

    private static NetworkStamp NetworkSource(int frame)
    {
        if (frame > 0 && NetworkFields.Ready)
        {
            IntPtr boss = IntPtr.Zero;
            IL2CPP.il2cpp_field_static_get_value(NetworkFields.Boss, &boss);
            if (boss != IntPtr.Zero && *(IntPtr*)((byte*)boss + UnityObjectFields.CachedPtr) != IntPtr.Zero)
            {
                IntPtr router = *(IntPtr*)((byte*)boss + NetworkFields.Router);
                if (router == IntPtr.Zero) return new NetworkStamp(boss, IntPtr.Zero, IntPtr.Zero, 0);
                byte* fields = (byte*)router;
                if (*(IntPtr*)(fields + UnityObjectFields.CachedPtr) != IntPtr.Zero)
                {
                    // The existing frame caches reuse the native answers. Keep their key
                    // live: joining and disconnecting can mutate it during a single frame.
                    int flags = (fields[NetworkFields.Host] != 0 ? 1 : 0)
                        | (fields[NetworkFields.Client] != 0 ? 2 : 0)
                        | (fields[NetworkFields.Connected] != 0 ? 4 : 0)
                        | (fields[NetworkFields.HostCaughtUp] != 0 ? 8 : 0)
                        | (fields[NetworkFields.ClientCaughtUp] != 0 ? 16 : 0);
                    return new NetworkStamp(boss, router, *(IntPtr*)(fields + NetworkFields.Connection), flags);
                }
            }
        }

        return ReadNetworkSourceLive();
    }

    private static NetworkStamp ReadNetworkSourceLive()
    {
        var network = NetworkBigBoss._inst;
        if (!IsLive(network, out IntPtr boss))
        {
            network = NetworkBigBoss.Instance;
            if (!IsLive(network, out boss)) return default;
        }
        var router = network._activeNetRouter;
        if (!IsLive(router, out IntPtr routerPointer)) return new NetworkStamp(boss, IntPtr.Zero, IntPtr.Zero, 0);
        // Join/leave can change role flags without replacing the router or waiting for another frame.
        int flags = (router.isHost ? 1 : 0) | (router.isClient ? 2 : 0)
            | (router.host_hasClientConnected ? 4 : 0) | (router.host_hasClientCaughtUp ? 8 : 0)
            | (router.client_hasCaughtUp ? 16 : 0);
        return new NetworkStamp(boss, routerPointer, router.connection?.Pointer ?? IntPtr.Zero, flags);
    }

    internal static bool HasWorldAuth()
    {
        int frame = FrameCount();
        return frame <= 0 ? NetworkBigBoss.HasWorldAuth : HasWorldAuth(frame, NetworkSource(frame));
    }

    internal static bool HasWorldAuth(int frame, NetworkStamp source)
    {
        if (frame <= 0) return NetworkBigBoss.HasWorldAuth;
        if (_authFrame == frame && _authSource == source) return _authority;
        bool value = NetworkBigBoss.HasWorldAuth;
        _authSource = source;
        _authFrame = frame;
        return _authority = value;
    }

    internal static bool IsOnline()
    {
        int frame = FrameCount();
        return frame <= 0 ? NetworkBigBoss.IsOnline : IsOnline(frame, NetworkSource(frame));
    }

    internal static bool IsOnline(int frame, NetworkStamp source)
    {
        if (frame <= 0) return NetworkBigBoss.IsOnline;
        if (_onlineFrame == frame && _onlineSource == source) return _online;
        bool value = NetworkBigBoss.IsOnline;
        _onlineSource = source;
        _onlineFrame = frame;
        return _online = value;
    }

    internal static bool IsClientPresent()
    {
        int frame = FrameCount();
        if (frame <= 0) return NetworkBigBoss.IsClientPresent;
        var source = NetworkSource(frame);
        if (_presentFrame == frame && _presentSource == source) return _clientPresent;
        bool value = NetworkBigBoss.IsClientPresent;
        _presentSource = source;
        _presentFrame = frame;
        return _clientPresent = value;
    }

    internal static bool HasClientCaughtUp()
    {
        int frame = FrameCount();
        if (frame <= 0) return NetworkBigBoss.HasClientCaughtUp;
        var source = NetworkSource(frame);
        if (_caughtUpFrame == frame && _caughtUpSource == source) return _clientCaughtUp;
        bool value = NetworkBigBoss.HasClientCaughtUp;
        _caughtUpSource = source;
        _caughtUpFrame = frame;
        return _clientCaughtUp = value;
    }

    private static int _gameStateFrame, _borderFrame;
    private static IntPtr _gameStateSource, _borderSource, _borderData;
    private static Game.State _gameState;
    private static bool _leftBorderRead, _rightBorderRead;
    private static int _leftBorderStamp, _rightBorderStamp;
    private static float _leftBorder, _rightBorder;

    private static class BorderFields
    {
        internal static readonly int Left = InlineField<Sided<float>>("left").Offset;
        internal static readonly int Right = InlineField<Sided<float>>("right").Offset;
    }

    internal static Game.State GameState(Game game) => GameState(game, requireLiveState: false);

    // Native writes must observe transitions that occur after another subsystem sampled the frame.
    internal static Game.State GameState(Game game, bool requireLiveState)
    {
        if (requireLiveState) return game.state;
        int frame = FrameCount();
        if (frame <= 0) return game.state;
        var source = game.Pointer;
        if (_gameStateFrame == frame && _gameStateSource == source) return _gameState;
        var value = game.state;
        _gameStateSource = source;
        _gameStateFrame = frame;
        return _gameState = value;
    }

    internal static bool IsSavingGame() => IslandSaveData.isSavingGame;

    internal static float BankBorderSide(Kingdom kingdom, Side side)
    {
        // The ordinary border and intact border are independent Sided<float> values.
        return TryReadInline(kingdom.border, side == Side.Left ? BorderFields.Left : BorderFields.Right, out float border)
            ? border : kingdom.GetBorderSide(side);
    }

    internal static float BorderSideIntact(Kingdom kingdom, Side side)
    {
        int frame = FrameCount();
        if (frame <= 0 || (side != Side.Left && side != Side.Right))
            return kingdom.GetBorderSideIntact(side);
        // A wall can fall or finish during this frame. Never persist a follow lease
        // based on the previous border simply because the frame number did not change.
        var borders = kingdom.borderIntact;
        bool left = side == Side.Left;
        if (!TryReadInline(borders, left ? BorderFields.Left : BorderFields.Right, out float border))
            return kingdom.GetBorderSideIntact(side);
        int stamp = BitConverter.SingleToInt32Bits(border);
        var source = kingdom.Pointer;
        var data = borders.Pointer;
        if (_borderFrame != frame || _borderSource != source || _borderData != data)
        {
            _borderSource = source;
            _borderData = data;
            _borderFrame = frame;
            _leftBorderRead = _rightBorderRead = false;
        }
        if (left)
        {
            if (!_leftBorderRead || _leftBorderStamp != stamp)
            {
                _leftBorder = kingdom.GetBorderSideIntact(side);
                _leftBorderStamp = stamp;
                _leftBorderRead = true;
            }
            return _leftBorder;
        }
        if (!_rightBorderRead || _rightBorderStamp != stamp)
        {
            _rightBorder = kingdom.GetBorderSideIntact(side);
            _rightBorderStamp = stamp;
            _rightBorderRead = true;
        }
        return _rightBorder;
    }

    internal static int BiomeIndex()
    {
        int frame = FrameCount();
        return BiomeIndex(frame, frame > 0 ? NetworkSource(frame) : default);
    }

    internal static int BiomeIndex(int frame, NetworkStamp network)
    {
        var holder = BiomeHolderInst();
        if (!IsLive(holder)) return -1;
        if (frame <= 0) return holder.BiomeIndex;
        // These live fields key the snapshot, but do not interpret the native getter.
        // In particular, a router can exist in a solo session.
        var campaign = CampaignSaveData.current;
        var source = (holder.Pointer, campaign?.Pointer ?? IntPtr.Zero,
            holder.biomeIndexOverride, holder.hostNewBiomeIndex, campaign?.biomeIndex ?? -1, network);
        if (_biomeFrame == frame && _biomeSource == source) return _biomeIndex;
        int index = holder.BiomeIndex;
        if (index >= 0)
        {
            _biomeSource = source;
            _biomeIndex = index;
            _biomeFrame = frame;
        }
        return index;
    }

    private static int _followerFrame;
    private static readonly Dictionary<(IntPtr Wrapper, IntPtr Engine), float> FollowerPullbacks = new();

    private static bool TryFollowerFrameKey(Knight knight, out (IntPtr, IntPtr) key)
    {
        key = default;
        int frame = FrameCount();
        IntPtr engine = knight.m_CachedPtr;
        if (frame <= 0 || engine == IntPtr.Zero) return false;
        if (_followerFrame != frame)
        {
            FollowerPullbacks.Clear();
            _followerFrame = frame;
        }
        key = (knight.Pointer, engine);
        return true;
    }

    // The style registry now performs a live pointer lookup without boxing.
    // Do not retain a second per-frame style table or cache identity transitions.
    internal static int KnightStyle(Knight knight)
        => PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int style) ? style : -1;

    internal static float FollowerAnchorPullback(Knight knight)
    {
        // The follow policy has its own legacy fallback; do not derive it from the style gate above.
        if (!TryFollowerFrameKey(knight, out var key))
            return PatchRoles_KnightStyle.GetFollowerAnchorPullback(knight);
        if (FollowerPullbacks.TryGetValue(key, out float pullback)) return pullback;
        pullback = PatchRoles_KnightStyle.GetFollowerAnchorPullback(knight);
        FollowerPullbacks[key] = pullback;
        return pullback;
    }

    internal static uint KnightStyleRevision { get; private set; }

    internal static void InvalidateKnightStyles()
    {
        _followerFrame = 0;
        KnightStyleRevision++;
    }

    internal static void InvalidateFrameCache()
    {
        _authFrame = _onlineFrame = _presentFrame = _caughtUpFrame = _biomeFrame = 0;
        _gameStateFrame = _borderFrame = 0;
        _gameStateSource = _borderSource = _borderData = IntPtr.Zero;
        _leftBorderRead = _rightBorderRead = false;
        InvalidateKnightStyles();
    }

    private static class BehaviourReads
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> Enabled =
            (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.Behaviour::get_enabled_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> ActiveAndEnabled =
            (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.Behaviour::get_isActiveAndEnabled_Injected");
    }

    internal static bool BehaviourEnabled(Behaviour behaviour)
    {
        IntPtr ptr = behaviour.m_CachedPtr;
        return ptr != IntPtr.Zero && BehaviourReads.Enabled != null
            ? BehaviourReads.Enabled(ptr) != 0 : behaviour.enabled;
    }

    internal static bool BehaviourActiveAndEnabled(Behaviour behaviour)
    {
        IntPtr ptr = behaviour.m_CachedPtr;
        return ptr != IntPtr.Zero && BehaviourReads.ActiveAndEnabled != null
            ? BehaviourReads.ActiveAndEnabled(ptr) != 0 : behaviour.isActiveAndEnabled;
    }

    private static class ColliderCalls
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Bounds*, void> Bounds =
            (delegate* unmanaged[Cdecl]<IntPtr, Bounds*, void>)UnityTimeRead.Resolve("UnityEngine.Collider2D::get_bounds_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector2*, void> Size =
            (delegate* unmanaged[Cdecl]<IntPtr, Vector2*, void>)UnityTimeRead.Resolve("UnityEngine.BoxCollider2D::get_size_Injected");
    }

    internal static Bounds ColliderBounds(Collider2D collider)
    {
        if (ReferenceEquals(collider, null)) return default;
        IntPtr ptr = collider.m_CachedPtr;
        if (ptr == IntPtr.Zero) return IsLive(collider) ? collider.bounds : default;
        Bounds value = default;
        if (ColliderCalls.Bounds != null) ColliderCalls.Bounds(ptr, &value);
        else Collider2D.get_bounds_Injected(ptr, out value);
        return value;
    }

    internal static Vector2 BoxColliderSize(BoxCollider2D collider)
    {
        if (ReferenceEquals(collider, null)) return default;
        IntPtr ptr = collider.m_CachedPtr;
        if (ptr == IntPtr.Zero) return IsLive(collider) ? collider.size : default;
        Vector2 value = default;
        if (ColliderCalls.Size != null) ColliderCalls.Size(ptr, &value);
        else BoxCollider2D.get_size_Injected(ptr, out value);
        return value;
    }

    internal static Mover PlayerMover(Player player) => player._mover_k__BackingField;

    private static class GlobalFilenameField
    {
        internal static readonly IntPtr Field = Resolve();

        private static IntPtr Resolve()
        {
            try
            {
                var type = Il2CppClassPointerStore<GlobalSaveData>.NativeClassPtr;
                if (type == IntPtr.Zero)
                {
                    System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(GlobalSaveData).TypeHandle);
                    type = Il2CppClassPointerStore<GlobalSaveData>.NativeClassPtr;
                }
                return type == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(type, "filename");
            }
            catch { return IntPtr.Zero; }
        }
    }

    // The generated getter converts this static native string on every call.
    // Compare its contents so slot/profile changes still invalidate cached keys.
    internal static string GlobalSaveFilename(string cached)
    {
        if (GlobalFilenameField.Field == IntPtr.Zero) return GlobalSaveData.filename;
        IntPtr value = IntPtr.Zero;
        IL2CPP.il2cpp_field_static_get_value(GlobalFilenameField.Field, &value);
        if (value == IntPtr.Zero) return null;
        int length = IL2CPP.il2cpp_string_length(value);
        if (length <= 0 || length > 256) return null;
        var name = new ReadOnlySpan<char>(IL2CPP.il2cpp_string_chars(value), length);
        return name.SequenceEqual(cached.AsSpan()) ? cached : new string(name);
    }
}
#endif
