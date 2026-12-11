using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Lease native Object-follow offsets; preserve the original goal, speed and Wait.</summary>
internal static class SquadFollowGuard
{
    private sealed class Lease
    {
        internal IntPtr Key;
        internal Archer Archer;
        internal Knight Knight;
        internal Mover Mover;
        internal GameObject Goal;
        internal World World;
        internal Transform Layer;
        internal float Original, Written, Speed;
        internal bool ClampLogged, Confirmed, Station, StationLogged;
        internal Mover StationMover;
        internal float StationX, StationFacing;
        internal Coatsink.Common.Haglet CachedBehaviour;
        internal IntPtr CachedBehaviourPtr;
    }
    private static readonly Dictionary<IntPtr, Lease> Ledger = new();
    internal static bool HasActiveLeases => Ledger.Count != 0;

#if IL2CPP && (BIE || ANDROID)
    internal static bool TryGetTrackedMover(IntPtr pointer, out Mover mover)
    {
        bool tracked = Ledger.TryGetValue(pointer, out var lease);
        mover = lease?.Mover;
        return tracked;
    }
#endif

    private static void RecordLease(IntPtr key, Lease lease)
    {
        bool wasEmpty = Ledger.Count == 0;
        Ledger[key] = lease;
#if BIE || ANDROID
        if (wasEmpty) EntityUpdateDispatch.NotifyMoverDemand();
#endif
    }
    private static readonly List<Lease> Snapshot = new();
    private static readonly HashSet<string> Logged = new();
    private static bool Reconciling;
    private static int ClampLogCount, StationLogCount;
    private static readonly HashSet<IntPtr> LoggedClampLeaders = new();
    private static readonly Dictionary<IntPtr, (World World, Transform Layer)> SuppressedObservers = new();

    private static void Info(string key, string message)
    {
        if (!Logged.Add(key)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[SquadFollowGuard] " + message); }
        catch { }
    }
    private static void Error(Exception e) => Info("error", "guard failed safely: " + e.GetType().Name);
    private static bool Live(UnityEngine.Object obj)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(obj);
#else
        return obj != null;
#endif
    }
    private static Vector3 Position(Component component)
    {
#if IL2CPP
        return Il2CppFastRead.ComponentPosition(component);
#else
        return component.transform.position;
#endif
    }
    private static Vector3 Position(GameObject owner)
    {
#if IL2CPP
        return Il2CppFastRead.GameObjectPosition(owner);
#else
        return owner.transform.position;
#endif
    }
    private static Vector3 LocalScale(Component component)
    {
#if IL2CPP
        return Il2CppFastRead.ComponentLocalScale(component);
#else
        return component.transform.localScale;
#endif
    }
    private static Vector3 LocalScale(GameObject owner)
    {
#if IL2CPP
        return Il2CppFastRead.GameObjectLocalScale(owner);
#else
        return owner.transform.localScale;
#endif
    }
    private static float TimeScale()
    {
#if IL2CPP
        return Il2CppFastRead.TimeScale();
#else
        return Time.timeScale;
#endif
    }
    private static bool HasWorldAuth()
    {
#if IL2CPP
        return Il2CppFastRead.HasWorldAuth();
#else
        return NetworkBigBoss.HasWorldAuth;
#endif
    }
#if IL2CPP
    private static int _worldFrame;
    private static Managers _frameManagers;
    private static World _checkedWorld;
    private static Transform _checkedLayer;
#endif
    private static Managers CurrentManagers()
    {
#if IL2CPP
        int frame = Il2CppFastRead.FrameCount();
        // Use the live singleton backing field to notice a same-frame manager swap.
        // Fall back to the native getter when it still needs to resolve the singleton.
        var managers = Il2CppFastRead.ManagersInst();
        if (frame <= 0 || _worldFrame != frame || !Same(managers, _frameManagers))
        {
            _frameManagers = managers;
            _worldFrame = frame;
            _checkedWorld = null;
            _checkedLayer = null;
        }
        return managers;
#else
        return Managers.Inst;
#endif
    }
    private static Kingdom CurrentKingdom()
    {
        var managers = CurrentManagers();
#if IL2CPP
        return Live(managers) ? managers.kingdom : null;
#else
        return managers != null ? managers.kingdom : null;
#endif
    }
    private static bool Same(UnityEngine.Object a, UnityEngine.Object b) => Live(a) && Live(b) && a.Pointer == b.Pointer;
    private static bool SameOwner(Component component, GameObject owner)
    {
#if IL2CPP
        return Live(owner) && Il2CppFastRead.ComponentGameObjectObjectPtr(component) == owner.Pointer;
#else
        return Live(component) && Same(component.gameObject, owner);
#endif
    }
    private static bool Active(Component c)
    {
#if IL2CPP
        return Il2CppFastRead.ComponentActiveInHierarchy(c);
#else
        if (!Live(c)) return false;
        var go = c.gameObject;
        return Live(go) && go.activeInHierarchy;
#endif
    }
    private static bool TryCurrentWorld(out World world, out Transform layer)
    {
        var managers = CurrentManagers();
#if IL2CPP
        world = Live(managers) ? managers.world : null;
#else
        world = managers != null ? managers.world : null;
#endif
        layer = Live(world) ? world.gameLayer : null;
#if IL2CPP
        // Re-read the two owning fields so a gameLayer replacement cannot reuse the snapshot.
        if (_worldFrame > 0 && Same(world, _checkedWorld) && Same(layer, _checkedLayer)) return true;
#endif
#if IL2CPP
        bool valid = Il2CppFastRead.ComponentGameObjectPtr(world) != IntPtr.Zero
            && Il2CppFastRead.ComponentGameObjectPtr(layer) != IntPtr.Zero;
        if (valid && _worldFrame > 0)
        {
            _checkedWorld = world;
            _checkedLayer = layer;
        }
#else
        bool valid = Live(world) && Live(world.gameObject) && Live(layer) && Live(layer.gameObject);
#endif
        return valid;
    }
#if IL2CPP
    private static bool InLayer(Component actor, Transform layer) => Il2CppFastRead.ComponentIsInLayer(actor, layer);
#else
    private static bool InLayer(Component actor, Transform layer) => Live(actor) && InLayer(actor.transform, layer);
    private static bool InLayer(Transform t, Transform layer)
    {
        if (!Live(t) || !Live(layer)) return false;
        var p = t.parent;
        return (Live(p) && p.Pointer == layer.Pointer) || t.IsChildOf(layer);
    }
#endif
    private static bool CurrentWorld(Lease l, World world, Transform layer)
    {
        if (!Same(world, l.World) || !Same(layer, l.Layer)) return false;
#if IL2CPP
        if (!InLayer(l.Archer, layer) || !InLayer(l.Knight, layer)) return false;
        IntPtr archer = Il2CppFastRead.ComponentTransformObjectPtr(l.Archer);
        return (archer != IntPtr.Zero && archer == Il2CppFastRead.ComponentTransformObjectPtr(l.Mover))
            || InLayer(l.Mover, layer);
#else
        var archer = Live(l.Archer) ? l.Archer.transform : null;
        if (!InLayer(archer, layer) || !InLayer(l.Knight, layer)) return false;
        var mover = Live(l.Mover) ? l.Mover.transform : null;
        return Same(archer, mover) || InLayer(mover, layer);
#endif
    }
    private static bool Suppressed(IntPtr key, World world, Transform layer)
    {
        if (!SuppressedObservers.TryGetValue(key, out var scope)) return false;
        if (Same(scope.World, world) && Same(scope.Layer, layer)) return true;
        SuppressedObservers.Remove(key);
        return false;
    }
    private static void RefuseObservation(Lease l)
    {
        if (!Live(l.Mover)) return;
        // If an old actor survives/reparents into the current layer without a new native goal,
        // refuse automatic rebasing there too. This stores no old Original or actor reference.
        if (TryCurrentWorld(out var world, out var layer) && InLayer(l.Archer, layer) && InLayer(l.Mover, layer))
            SuppressedObservers[l.Key] = (world, layer);
        else SuppressedObservers[l.Key] = (l.World, l.Layer);
    }
#if IL2CPP
    private static bool InGuardSlot(Archer a) => Il2CppFastRead.ArcherInGuardSlot(a);
    private static bool IsDead(Damageable d) => Il2CppFastRead.DamageableIsDead(d);
    private static bool IsInert(Character c) => Il2CppFastRead.CharacterInert(c);
    private static bool IsGrabbed(Character c) => Il2CppFastRead.CharacterGrabbed(c);
    private static bool IsStationary(Character c) => Il2CppFastRead.CharacterStationary(c);
    private static bool IsCharging(Knight k) => Il2CppFastRead.KnightIsCharging(k);
    private static bool IsRetreating(Knight k) => Il2CppFastRead.KnightIsRetreating(k);
    private static Side KnightSide(Knight k) => Il2CppFastRead.KnightSide(k);
    private static int KnightState(Knight k) => Il2CppFastRead.KnightState(k._fsm);
    private static Mover.GoalMode GoalMode(Mover m) => Il2CppFastRead.MoverGoalMode(m);
    private static bool MovingToGoal(Mover m) => Il2CppFastRead.MoverMovingToGoal(m);
    private static bool IsDaytime(Kingdom k) => Il2CppFastRead.KingdomIsDaytime(k);
    private static float BorderSideIntact(Kingdom k, Side side) => Il2CppFastRead.BorderSideIntact(k, side);
#else
    private static bool InGuardSlot(Archer a) => a.inGuardSlot;
    private static bool IsDead(Damageable d) => d.isDead;
    private static bool IsInert(Character c) => c.inert;
    private static bool IsGrabbed(Character c) => c.grabbed;
    private static bool IsStationary(Character c) => c.isStationary;
    private static bool IsCharging(Knight k) => k.isCharging;
    private static bool IsRetreating(Knight k) => k.isRetreating;
    private static Side KnightSide(Knight k) => k.side;
    private static int KnightState(Knight k) => k._fsm.Current;
    private static Mover.GoalMode GoalMode(Mover m) => m.goalMode;
    private static bool MovingToGoal(Mover m) => m.movingToGoal;
    private static bool IsDaytime(Kingdom k) => k.isDaytime;
    private static float BorderSideIntact(Kingdom k, Side side) => k.GetBorderSideIntact(side);
#endif
    private static bool FreeCharacter(Character c) => Live(c) && !IsInert(c) && !IsGrabbed(c) && !IsStationary(c);
    private static bool BoatTask(Embarkee e)
    {
#if IL2CPP
        return Live(e) && (Il2CppFastRead.EmbarkeeIsEmbarked(e)
            || Il2CppFastRead.EmbarkeeTargetingEmbarkable(e) || Live(e.EmbarkableTarget));
#else
        return e != null && (e.IsEmbarked || e.IsTargetingEmbarkable || e.EmbarkableTarget != null);
#endif
    }
    private static bool LiveKnight(Knight k) => Active(k) && Live(k._damageable) && !IsDead(k._damageable);
#if IL2CPP
    private static bool FreeArcher(Archer a) => Active(a) && !InGuardSlot(a) && !Live(a._guardSlot) &&
        Live(a._mover) && Live(a._damageable) && !IsDead(a._damageable) && FreeCharacter(a._character) &&
        (ReferenceEquals(a._unitController, null) || !a.ShouldPlayerControl())
        && Position(a).y <= 2.5f && !Live(a._currentFormation)
        && !HeavyShieldIdentity.IsKnownCareerRoot(a) && !BoatTask(a._embarkee);
    private static bool AvailableKnight(Knight k) => LiveKnight(k) && FreeCharacter(k._character) &&
        Live(k._mover) && !k._beingControlled
        && (ReferenceEquals(k._unitController, null) || !k.ShouldPlayerControl())
        && !Live(k._currentFormation) &&
        !Live(k.helPuzzlePillar) && !BoatTask(k._embarkee);
#else
    private static bool FreeArcher(Archer a) => Active(a) && !InGuardSlot(a) && a._guardSlot == null &&
        Live(a._mover) && Live(a._damageable) && !IsDead(a._damageable) && FreeCharacter(a._character) &&
        !a.ShouldPlayerControl() && Position(a).y <= 2.5f && a.GetFormation() == null
        && !HeavyShieldIdentity.IsKnownCareerRoot(a.gameObject) && !BoatTask(a._embarkee);
    private static bool AvailableKnight(Knight k) => LiveKnight(k) && FreeCharacter(k._character) &&
        Live(k._mover) &&
        !k._beingControlled && !k.ShouldPlayerControl() && k.GetFormation() == null &&
        !Live(k.helPuzzlePillar) && !BoatTask(k._embarkee);
#endif
    private static bool FreeKnight(Knight k) => AvailableKnight(k) && !IsCharging(k) && !k._shouldCharge;
    private static int State(Archer a, Lease lease = null)
    {
        var behaviour = a.behaviour;
        if (behaviour == null)
        {
            if (lease != null)
            {
                lease.CachedBehaviourPtr = IntPtr.Zero;
                lease.CachedBehaviour = null;
            }
            return -1;
        }
        Coatsink.Common.Haglet h;
        if (lease == null) h = behaviour.Cast<Coatsink.Common.Haglet>();
        else
        {
            IntPtr pointer = behaviour.Pointer;
            if (lease.CachedBehaviourPtr != pointer)
            {
                lease.CachedBehaviour = behaviour.Cast<Coatsink.Common.Haglet>();
                lease.CachedBehaviourPtr = pointer;
            }
            h = lease.CachedBehaviour;
        }
#if IL2CPP
        return h != null && Il2CppFastRead.HagletStarted(h) ? Il2CppFastRead.HagletLatestGoto(h) : -1;
#else
        return h != null && h.started ? h.latestGoto : -1;
#endif
    }
    private static bool Follows(Archer a, Lease lease = null)
    {
#if IL2CPP
        // A non-Follow2 haglet cannot own this tuple, including by day.
        return Live(a) && State(a, lease) == 2 && FreeArcher(a) && LiveKnight(a._knight);
#else
        return FreeArcher(a) && LiveKnight(a._knight) && State(a, lease) == 2;
#endif
    }
    private static bool WallFollower(Knight k, Kingdom kingdom, bool confirmed)
    {
        if (IsCharging(k) || k._shouldCharge || k._fsm == null) return false;
        var state = KnightState(k);
        var side = KnightSide(k);
        if ((state != Knight.State.Stand && state != Knight.State.GoToWall) ||
            (side != Side.Left && side != Side.Right)) return false;
        // Once confirmed, a defensive dash can cross the wall without turning into an expedition.
        // GoToWall is explicit home defense, including native isRetreating and save/load outside the wall.
        if (confirmed || state == Knight.State.GoToWall) return true;
        float depth = (BorderSideIntact(kingdom, side) - Position(k).x) * (float)side;
        return float.IsFinite(depth) && depth >= -.5f && depth <= 15f;
    }
    internal static bool IsWallFollower(Archer a, Kingdom kingdom)
    {
        try
        {
            if (!ModConfig.Enabled.Value || !HasWorldAuth() || !Live(kingdom) || IsDaytime(kingdom)) return false;
            Lease lease = null;
            bool confirmed = Live(a) && Live(a._mover) && Ledger.TryGetValue(a._mover.Pointer, out lease) && lease.Confirmed && Owns(lease);
            return Follows(a, lease) && AvailableKnight(a._knight)
                && WallFollower(a._knight, kingdom, confirmed) && a._mover._pauseTimeout <= 0;
        }
        catch (Exception e) { Error(e); return false; }
    }
    internal static bool IsOrdinaryWallArcher(Archer a)
    {
        try
        {
            return ModConfig.Enabled.Value && HasWorldAuth() && FreeArcher(a) &&
                !Live(a._knight) && a._mover._pauseTimeout <= 0 && a.ShouldGoToWall() && State(a) == 8;
        }
        catch (Exception e) { Error(e); return false; }
    }
    internal static bool IsDayAssemblingKnight(Knight k)
    {
        try
        {
            return ModConfig.Enabled.Value && HasWorldAuth() && FreeKnight(k) && !IsRetreating(k) &&
                k._fsm != null && KnightState(k) == Knight.State.Assemble && k._mover._pauseTimeout <= 0;
        }
        catch (Exception e) { Error(e); return false; }
    }
    private static bool TryOffset(Knight k, GameObject goal, Kingdom kingdom, float original, out float adjusted)
    {
        adjusted = original;
        float x = Position(goal).x, facing = LocalScale(goal).x;
        float wall = BorderSideIntact(kingdom, KnightSide(k)), sign = (float)KnightSide(k);
#if IL2CPP
        float pullback = Il2CppFastRead.FollowerAnchorPullback(k);
#else
        float pullback = PatchRoles_KnightStyle.GetFollowerAnchorPullback(k);
#endif
#if IL2CPP
        if (!float.IsFinite(x) || !float.IsFinite(facing) || MathF.Abs(facing) < .01f ||
#else
        if (!float.IsFinite(x) || !float.IsFinite(facing) || Mathf.Abs(facing) < .01f ||
#endif
            !float.IsFinite(wall) || !float.IsFinite(pullback) || pullback <= 0) return false;
        float anchor = x + original * facing;
        if (!float.IsFinite(anchor)) return false;
        float depth = (wall - anchor) * sign;
        if (depth < pullback)
            adjusted = (wall - sign * pullback - x) / facing; // 浅锚点下限（死地 6.5 / 普通 4.2）
        else
        {
            // archer-night-band brief v2「随从侧」：对称深天花板。锚点深于
            // Cap−2（后排展距≈2：前排≈锚点−2、后排≈锚点+2，实机租约日志口径）
            // 时前挪，让随从弓手整体留在射击带 ≤Cap 内、对贴墙敌人保有射程。
            // 天花板取 max(pullback, Cap−2)：死地随从（弩手射程 12）拉回量 6.5
            // 高于通用天花板，避免与 6.5 设计对同一锚点交叉钳制——其天花板即
            // 自身设计深度；普通随从 4.2 下限 + 5.0 天花板 = 射击带内。
            // 只在夜间守墙租约通道内生效（墙外/白天/任务切换均在调用前判掉）。
#if IL2CPP
            float ceiling = Il2CppFastRead.MaxF(pullback, PatchRoles_ArcherNightBand.Cap - 2f);
#else
            float ceiling = Mathf.Max(pullback, PatchRoles_ArcherNightBand.Cap - 2f);
#endif
            if (depth > ceiling) adjusted = (wall - sign * ceiling - x) / facing;
        }
        return float.IsFinite(adjusted);
    }
    private static bool ChargeTask(Knight k) => IsCharging(k) && !k._shouldCharge &&
        k._fsm != null && KnightState(k) == Knight.State.Charge;

    private static bool TryStationOffset(Lease l, bool available, out float adjusted)
    {
        adjusted = l.Original;
        if (!available) { l.Station = false; return false; }
        var k = l.Knight;
        var leaderMover = k._mover;
        if (l.Station)
        {
            // A new native Position goal, including a same-position reissue with movingToGoal=true,
            // must finish its own travel before we capture again. Block.Stop keeps the old position.
            bool sameGoal = Same(leaderMover, l.StationMover) && leaderMover._goalPosition == l.StationX &&
                !MovingToGoal(leaderMover) && (GoalMode(leaderMover) == Mover.GoalMode.Position ||
                (GoalMode(leaderMover) == Mover.GoalMode.Off && leaderMover._moveSpeed == 0));
            if (!sameGoal) l.Station = false;
        }
        if (!l.Station)
        {
            float goalX = leaderMover._goalPosition, x = Position(k).x, facing = LocalScale(k).x;
            // movingToGoal=false alone is also true for an en-route Block/Stop. Require the actual
            // native Position goal and its arrival tolerance, shared by portal and serpent Charge.
            if (GoalMode(leaderMover) != Mover.GoalMode.Position || MovingToGoal(leaderMover) ||
                leaderMover._pauseTimeout > 0 || !float.IsFinite(goalX) || !float.IsFinite(x) ||
#if IL2CPP
                MathF.Abs(x - goalX) > .0625f || !float.IsFinite(facing) || MathF.Abs(facing) < .01f) return false;
#else
                Mathf.Abs(x - goalX) > .0625f || !float.IsFinite(facing) || Mathf.Abs(facing) < .01f) return false;
#endif
            l.Station = true;
            l.StationLogged = false;
            l.StationMover = leaderMover;
            l.StationX = goalX;
            l.StationFacing = facing;
        }
        float currentX = Position(k).x, currentFacing = LocalScale(k).x;
        float target = l.StationX + l.Original * l.StationFacing;
#if IL2CPP
        if (!float.IsFinite(currentX) || !float.IsFinite(currentFacing) || MathF.Abs(currentFacing) < .01f ||
#else
        if (!float.IsFinite(currentX) || !float.IsFinite(currentFacing) || Mathf.Abs(currentFacing) < .01f ||
#endif
            !float.IsFinite(target)) { l.Station = false; return false; }
        adjusted = (target - currentX) / currentFacing;
        if (!float.IsFinite(adjusted)) { l.Station = false; return false; }
        return true;
    }
    private static bool TryDefenseOffset(Lease l, Kingdom kingdom, out float adjusted, out bool follows)
    {
        // Both callers have already verified authority. Keep Follow2 separate
        // from the defense gate so a disabled/daytime lease can stay dormant.
        follows = Follows(l.Archer, l);
        bool candidate = ModConfig.Enabled.Value && follows;
        bool station = candidate && ChargeTask(l.Knight) && AvailableKnight(l.Knight);
        if (TryStationOffset(l, station, out adjusted)) { l.Confirmed = false; return true; }
        // Daytime still validates Follow2 above, but needs no leader formation/boat checks.
        l.Confirmed = candidate && Live(kingdom) && !IsDaytime(kingdom)
            && !IsCharging(l.Knight) && !l.Knight._shouldCharge
            && AvailableKnight(l.Knight) && WallFollower(l.Knight, kingdom, l.Confirmed);
        return l.Confirmed && TryOffset(l.Knight, l.Goal, kingdom, l.Original, out adjusted);
    }
    internal static void AdjustAnchor(Mover mover, GameObject goal, float speed, ref float offset, Mover.OffsetMode mode)
    {
        try
        {
            if (!Live(mover) || !TryCurrentWorld(out var world, out var layer)) return;
            SuppressedObservers.Remove(mover.Pointer); // An explicit native SetGoal is a new authorized baseline.
            Ledger.TryGetValue(mover.Pointer, out var prior);
            bool owned = prior != null && Owns(prior);
            bool sameTask = owned && Same(goal, prior.Goal) && mode == Mover.OffsetMode.Formation;
            bool reassert = sameTask && offset == prior.Written && speed == prior.Speed;
            float original = reassert ? prior.Original : offset;
            Ledger.Remove(mover.Pointer); // Every non-exact native argument supplies a fresh baseline.
            if (reassert && HasWorldAuth())
            {
                if (mover._pauseTimeout > 0 || TimeScale() <= 0) { RecordLease(prior.Key, prior); return; }
                offset = original;
            }
            if (!HasWorldAuth() || !Live(goal) || mode != Mover.OffsetMode.Formation ||
                !float.IsFinite(original) || !float.IsFinite(speed) || speed <= 0) return;
            var a = FindArcher(mover);
            var kingdom = CurrentKingdom();
            if (!Follows(a) || !Same(a._mover, mover) || !SameOwner(a._knight, goal) ||
                !InLayer(a, layer) || !InLayer(a._knight, layer) || !InLayer(mover, layer)) return;
            var lease = new Lease { Key = mover.Pointer, Archer = a, Knight = a._knight, Mover = mover, Goal = goal,
                World = world, Layer = layer, Original = original, Written = original, Speed = speed, Confirmed = sameTask && prior.Confirmed,
                Station = sameTask && prior.Station, StationMover = sameTask ? prior.StationMover : null,
                StationX = sameTask ? prior.StationX : 0, StationFacing = sameTask ? prior.StationFacing : 0,
                StationLogged = sameTask && prior.StationLogged };
            float adjusted = original;
            if (mover._pauseTimeout <= 0 && TimeScale() > 0 && !TryDefenseOffset(lease, kingdom, out adjusted, out _))
                adjusted = original;
            lease.Written = adjusted;
            RecordLease(mover.Pointer, lease);
            offset = adjusted; // Observe unchanged daytime/deep targets too: Follow2 need not call SetGoal again at dusk.
            if (lease.Station) LogStation(lease);
            else if (lease.Confirmed) LogClamp(lease, kingdom);
        }
        catch (Exception e) { Error(e); }
    }
    // Called from the existing shared Archer roster pass after loading; never discovers actors itself.
    internal static void ObserveCurrentFollow(Archer archer)
    {
        Lease lease = null;
        try
        {
            if (!HasWorldAuth() || !Live(archer) || !Live(archer._mover)) return;
            var mover = archer._mover;
            if (!TryCurrentWorld(out var world, out var layer)) return;
            // Even an invalid old receipt belongs to its original ownership reconciliation path.
            // Do not silently replace it or re-adopt a tuple that an external writer took over.
            if (Ledger.ContainsKey(mover.Pointer) || Suppressed(mover.Pointer, world, layer) ||
                !Follows(archer) || !Same(FindArcher(mover), archer) ||
                !InLayer(archer, layer) || !InLayer(archer._knight, layer) || !InLayer(mover, layer) ||
                GoalMode(mover) != Mover.GoalMode.Object || mover._goalOffsetMode != Mover.OffsetMode.Formation ||
                !SameOwner(archer._knight, mover._goalObject) ||
                !float.IsFinite(mover._goalOffset) || !float.IsFinite(mover._goalSpeed) || mover._goalSpeed <= 0) return;
            lease = new Lease { Key = mover.Pointer, Archer = archer, Knight = archer._knight, Mover = mover,
                Goal = mover._goalObject, World = world, Layer = layer,
                Original = mover._goalOffset, Written = mover._goalOffset, Speed = mover._goalSpeed };
            RecordLease(lease.Key, lease);
            UpdateLease(lease); // Field-only adjustment; keeps the current native Wait and pause.
        }
        catch (Exception e)
        {
            if (lease != null) { try { Release(lease); } catch { Forget(lease); } }
            Error(e);
        }
    }

    private static Archer FindArcher(Mover mover)
    {
#if IL2CPP
        return Il2CppFastRead.ComponentLookupOnRoot<Archer>(mover);
#else
        return mover.GetComponent<Archer>();
#endif
    }
    private static void LogClamp(Lease l, Kingdom kingdom)
    {
        if (l.ClampLogged || ClampLogCount >= 8 || l.Original == l.Written) return;
        var k = l.Knight;
        float x = Position(l.Goal).x, facing = LocalScale(l.Goal).x;
        float wall = kingdom.GetBorderSideIntact(k.side);
        // Reserve diagnostics for actual leader excursions, once per leader, so four initial
        // follower spacing adjustments cannot consume the useful natural-night evidence budget.
        if ((wall - x) * (float)k.side >= 0 || !LoggedClampLeaders.Add(k.Pointer)) return;
        l.ClampLogged = true;
        Info("clamp-" + ClampLogCount++, $"defense clamp leader={k.Pointer} leaderX={x:F2} facing={facing:F2} archerX={Position(l.Archer).x:F2} nativeX={x + l.Original * facing:F2} clampedX={x + l.Written * facing:F2} wall={wall:F2} state={k._fsm.Current} retreat={k.isRetreating}");
    }
    private static void LogStation(Lease l)
    {
        if (l.StationLogged || StationLogCount >= 4) return;
        l.StationLogged = true;
        Info("station-" + StationLogCount++, $"charge station leader={l.Knight.Pointer} stationX={l.StationX:F2} stationFacing={l.StationFacing:F2} targetX={l.StationX + l.Original * l.StationFacing:F2} leaderX={Position(l.Knight).x:F2} state={l.Knight._fsm.Current}");
    }
    private static bool Current(Lease l) => Ledger.TryGetValue(l.Key, out var current) && ReferenceEquals(current, l);
    private static void Forget(Lease l) { if (Current(l)) Ledger.Remove(l.Key); }
    private static bool Owns(Lease l) => TryCurrentWorld(out var world, out var layer) && Owns(l, world, layer);
    private static bool Owns(Lease l, World world, Transform layer) => CurrentWorld(l, world, layer) && Live(l.Archer) && Same(l.Archer._mover, l.Mover) &&
        Same(l.Archer._knight, l.Knight) && SameOwner(l.Knight, l.Goal) &&
        GoalMode(l.Mover) == Mover.GoalMode.Object && Same(l.Mover._goalObject, l.Goal) &&
        l.Mover._goalOffsetMode == Mover.OffsetMode.Formation &&
        float.IsFinite(l.Mover._goalOffset) && float.IsFinite(l.Mover._goalSpeed) &&
        l.Mover._goalOffset == l.Written && l.Mover._goalSpeed == l.Speed;
    private static void Release(Lease l)
    {
        if (!TryCurrentWorld(out _, out _)) return; // A temporarily unavailable scope cannot authorize restoration or retirement.
        Forget(l);
        // A field write preserves the native Wait, pause, and any callbacks associated with SetGoal.
        if (HasWorldAuth() && Owns(l)) l.Mover._goalOffset = l.Original;
    }
    private static void UpdateLease(Lease l)
    {
        if (!TryCurrentWorld(out var world, out var layer)) return; // Keep pending ownership while loading temporarily hides the scope.
        if (!HasWorldAuth() || !Owns(l, world, layer))
        {
            // An automatic roster seed must not undo the external-writer/authority protection
            // on a later pass. Only a new native SetGoal or world Clear permits adoption again.
            RefuseObservation(l);
            Forget(l);
            return;
        }
        if (l.Mover._pauseTimeout > 0 || TimeScale() <= 0) return;
        var kingdom = CurrentKingdom();
        if (!TryDefenseOffset(l, kingdom, out float adjusted, out bool follows))
        {
            l.Mover._goalOffset = l.Original;
            l.Written = l.Original;
            l.Confirmed = false;
            // Retain a dormant exact tuple while native Follow2 continues through day/night or leader missions.
            if (!follows) Forget(l);
            return;
        }
        l.Mover._goalOffset = adjusted;
        l.Written = adjusted;
        if (l.Station) LogStation(l);
        else LogClamp(l, kingdom);
    }
    // Called first in the EXISTING Mover.Update prefix, before temporary speed multipliers.
    // Exactly one dictionary lookup for this mover; no scene scan or SetGoal on the frame path.
    internal static void BeforeMoverUpdate(Mover mover)
    {
        if (Ledger.Count == 0 || ReferenceEquals(mover, null)) return;
        Lease lease = null;
        try
        {
            if (!Ledger.TryGetValue(mover.Pointer, out lease) || !Live(mover)) return;
            UpdateLease(lease);
        }
        catch (Exception e)
        {
            if (lease != null) { try { Release(lease); } catch { Forget(lease); } }
            Error(e);
        }
    }
    internal static void Reconcile()
    {
        if (Reconciling || Ledger.Count == 0) return;
        Reconciling = true;
        try
        {
            Snapshot.Clear();
            Snapshot.AddRange(Ledger.Values);
            foreach (var lease in Snapshot)
            {
                try { if (Current(lease)) UpdateLease(lease); }
                catch (Exception e)
                {
                    try { Release(lease); } catch { Forget(lease); }
                    Error(e);
                }
            }
        }
        catch (Exception e) { Error(e); }
        finally { Snapshot.Clear(); Reconciling = false; }
    }
    // OnLevelLoaded can run after current-world Archer Follow2 already called SetGoal. Keep only
    // those exact current-world receipts so loading does not promote our written clamp to Original.
    internal static void BeginWorld(World incomingWorld)
    {
        InvalidateWorldSnapshot();
        try
        {
            if (!TryCurrentWorld(out var world, out var layer) || !Same(incomingWorld, world))
            {
                Info("world-unready", "world boundary deferred: current World/gameLayer identity is unavailable or mismatched");
                return;
            }
            foreach (var lease in new List<Lease>(Ledger.Values))
            {
                try
                {
                    bool sameScope = Same(lease.World, world) && Same(lease.Layer, layer);
                    bool live = Active(lease.Archer) && Live(lease.Archer._damageable) && !IsDead(lease.Archer._damageable) &&
                        LiveKnight(lease.Knight) && Active(lease.Mover);
                    if (sameScope && live && Owns(lease)) continue;
                    // This is a refusal marker only, never a saved baseline or a way to revive old receipts.
                    if (Live(lease.Mover) && (sameScope || InLayer(lease.Archer, layer)))
                        SuppressedObservers[lease.Key] = (world, layer);
                    Forget(lease); // No writes into current or departing-world actors during a boundary.
                }
                catch (Exception e) { Forget(lease); Error(e); }
            }
            foreach (var key in new List<IntPtr>(SuppressedObservers.Keys))
            {
                var scope = SuppressedObservers[key];
                if (!Same(scope.World, world) || !Same(scope.Layer, layer)) SuppressedObservers.Remove(key);
            }
        }
        catch (Exception e) { Error(e); } // Unavailable identity is deferred, never guessed or destructively cleared.
    }
    private static void InvalidateWorldSnapshot()
    {
#if IL2CPP
        _worldFrame = 0;
        _frameManagers = null;
        _checkedWorld = null;
        _checkedLayer = null;
        Il2CppFastRead.InvalidateFrameCache();
#endif
    }
    internal static void Clear()
    {
        InvalidateWorldSnapshot();
        // World teardown drops receipts only; never write into actors of the departing world.
        Ledger.Clear();
        SuppressedObservers.Clear();
    }
}
