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
#if !MONO
        internal Coatsink.Common.Haglet CachedBehaviour;
        internal IntPtr CachedBehaviourPtr;
#endif
    }
    private static readonly Dictionary<IntPtr, Lease> Ledger = new();
#if MONO
    private static readonly Dictionary<Mover, Lease> LedgerByMover = new(MonoRefEqualityComparer<Mover>.Instance);
    internal static bool IsTrackedMover(Mover mover) => mover is not null && LedgerByMover.Count != 0 && LedgerByMover.ContainsKey(mover);
#endif
    internal static bool HasActiveLeases => Ledger.Count != 0;

#if (IL2CPP || MONO) && (BIE || ANDROID)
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
#if MONO
        if (Ledger.TryGetValue(key, out var previous) && previous.Mover is not null)
            LedgerByMover.Remove(previous.Mover);
        if (lease.Mover is not null) LedgerByMover[lease.Mover] = lease;
#endif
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
    private readonly struct DefenseWorld
    {
        internal readonly World World;
        internal readonly Transform Layer;
        internal readonly Kingdom Kingdom;
        internal readonly bool Authority, Daytime;
        private readonly float _leftIntact, _rightIntact;

        internal DefenseWorld(World world, Transform layer, Kingdom kingdom, bool authority)
        {
            World = world;
            Layer = layer;
            Kingdom = Live(kingdom) ? kingdom : null;
            Authority = authority;
            Daytime = ReferenceEquals(Kingdom, null) || IsDaytime(Kingdom);
            _leftIntact = _rightIntact = float.NaN;
            if (!Daytime)
            {
                _leftIntact = BorderSideIntact(Kingdom, Side.Left);
                _rightIntact = BorderSideIntact(Kingdom, Side.Right);
            }
        }

        internal float Intact(Side side) => side == Side.Left ? _leftIntact : _rightIntact;
    }

#if IL2CPP || MONO
    private static int _defenseFrame;
#if IL2CPP
    private static IntPtr _defenseManagers;
#endif
    private static Managers _defenseManagerRef;
    private static DefenseWorld _defenseWorld;
#endif

    private static Managers CurrentManagers()
    {
#if IL2CPP
        return Il2CppFastRead.ManagersInst();
#else
        return Managers.Inst;
#endif
    }

    private static bool TryDefenseWorld(out DefenseWorld context)
    {
        var managers = CurrentManagers();
#if IL2CPP
        int frame = Il2CppFastRead.FrameCount();
        IntPtr managerPtr = ReferenceEquals(managers, _defenseManagerRef) ? _defenseManagers
            : ReferenceEquals(managers, null) ? IntPtr.Zero : managers.Pointer;
        if (frame > 0 && _defenseFrame == frame && _defenseManagers == managerPtr)
#elif MONO
        int frame = Time.frameCount;
        if (frame > 0 && _defenseFrame == frame && ReferenceEquals(managers, _defenseManagerRef))
#endif
#if IL2CPP || MONO
        {
            context = _defenseWorld;
            return true;
        }
        ClearDefenseWorld();
#endif
        context = default;
        if (!TryCurrentWorld(managers, out var world, out var layer)) return false;
        bool authority = HasWorldAuth();
        context = new DefenseWorld(world, layer, authority ? managers.kingdom : null, authority);
#if IL2CPP
        if (frame > 0 && managerPtr != IntPtr.Zero)
#elif MONO
        if (frame > 0)
#endif
#if IL2CPP || MONO
        {
            _defenseWorld = context;
#if IL2CPP
            _defenseManagers = managerPtr;
#endif
            _defenseManagerRef = managers;
            _defenseFrame = frame;
        }
#endif
        return true;
    }
    private static bool Same(UnityEngine.Object a, UnityEngine.Object b) => Live(a)
#if MONO
        && a == b;
#else
        && (ReferenceEquals(a, b) || (Live(b) && a.Pointer == b.Pointer));
#endif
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
    private static bool TryCurrentWorld(out World world, out Transform layer) =>
        TryCurrentWorld(CurrentManagers(), out world, out layer);

    private static bool TryCurrentWorld(Managers managers, out World world, out Transform layer)
    {
#if IL2CPP
        world = Live(managers) ? managers.world : null;
#else
        world = managers != null ? managers.world : null;
#endif
        layer = Live(world) ? world.gameLayer : null;
#if IL2CPP
        return Il2CppFastRead.ComponentGameObjectPtr(world) != IntPtr.Zero
            && Il2CppFastRead.ComponentGameObjectPtr(layer) != IntPtr.Zero;
#else
        return Live(world) && Live(world.gameObject) && Live(layer) && Live(layer.gameObject);
#endif
    }
#if IL2CPP
    private static bool InLayer(Component actor, Transform layer) => Il2CppFastRead.ComponentIsInLayer(actor, layer);
#else
    private static bool InLayer(Component actor, Transform layer) => Live(actor) && InLayer(actor.transform, layer);
    private static bool InLayer(Transform t, Transform layer)
    {
        if (!Live(t) || !Live(layer)) return false;
        var p = t.parent;
#if MONO
        return (Live(p) && p == layer) || t.IsChildOf(layer);
#else
        return (Live(p) && p.Pointer == layer.Pointer) || t.IsChildOf(layer);
#endif
    }
#endif
    private static bool CurrentWorld(Lease l, World world, Transform layer)
    {
        // The caller has validated the current world and layer. Exact wrappers need no second read.
        if ((!ReferenceEquals(world, l.World) && !Same(world, l.World)) ||
            (!ReferenceEquals(layer, l.Layer) && !Same(layer, l.Layer))) return false;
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
    private static void RefuseObservation(Lease l, World world, Transform layer)
    {
        if (!Live(l.Mover)) return;
        // If an old actor survives/reparents into the current layer without a new native goal,
        // refuse automatic rebasing there too. This stores no old Original or actor reference.
        if (InLayer(l.Archer, layer) && InLayer(l.Mover, layer))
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
    private static bool AliveDamageable(Damageable damageable) => Live(damageable) && !IsDead(damageable);
    private static bool LiveKnight(Knight k) => Active(k) && AliveDamageable(k._damageable);
#if IL2CPP
    private static bool FreeArcher(Archer a, bool moverLive = false) => Active(a) && !InGuardSlot(a) && !Live(a._guardSlot) &&
        (moverLive || Live(a._mover)) && AliveDamageable(a._damageable) && FreeCharacter(a._character) &&
        (ReferenceEquals(a._unitController, null) || !a.ShouldPlayerControl())
        && Position(a).y <= 2.5f && !Live(a._currentFormation)
        // Career claims can be promoted or rebound on the same live root.
        && !HeavyShieldIdentity.IsKnownCareerRoot(a) && !BoatTask(a._embarkee);
    private static bool AvailableKnight(Knight k, Mover mover) => FreeCharacter(k._character) &&
        Live(mover) && !k._beingControlled
        && (ReferenceEquals(k._unitController, null) || !k.ShouldPlayerControl())
        && !Live(k._currentFormation) &&
        !Live(k.helPuzzlePillar) && !BoatTask(k._embarkee);
#else
    private static bool FreeArcher(Archer a, bool moverLive = false) => Active(a) && !InGuardSlot(a) && a._guardSlot == null &&
        (moverLive || Live(a._mover)) && AliveDamageable(a._damageable) && FreeCharacter(a._character) &&
        !a.ShouldPlayerControl() && Position(a).y <= 2.5f && a.GetFormation() == null
        && !HeavyShieldIdentity.IsKnownCareerRoot(a.gameObject) && !BoatTask(a._embarkee);
    private static bool AvailableKnight(Knight k, Mover mover) => FreeCharacter(k._character) &&
        Live(mover) &&
        !k._beingControlled && !k.ShouldPlayerControl() && k.GetFormation() == null &&
        !Live(k.helPuzzlePillar) && !BoatTask(k._embarkee);
#endif
    private static bool AvailableKnight(Knight k) => LiveKnight(k) && AvailableKnight(k, k._mover);
    private static bool FreeKnight(Knight k) => AvailableKnight(k) && !IsCharging(k) && !k._shouldCharge;
    private static int State(Archer a, Lease lease = null)
    {
        var behaviour = a.behaviour;
#if MONO
        var h = behaviour as Coatsink.Common.Haglet;
        return h != null && h.started ? h.latestGoto : -1;
#else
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
    private static bool WallFollower(Knight k, int state, Side side, bool confirmed, float wall)
    {
        if ((state != Knight.State.Stand && state != Knight.State.GoToWall) ||
            (side != Side.Left && side != Side.Right)) return false;
        // Once confirmed, a defensive dash can cross the wall without turning into an expedition.
        // GoToWall is explicit home defense, including native isRetreating and save/load outside the wall.
        if (confirmed || state == Knight.State.GoToWall) return true;
        float depth = (wall - Position(k).x) * (float)side;
        return float.IsFinite(depth) && depth >= -.5f && depth <= 15f;
    }
    internal static bool IsWallFollower(Archer a, Kingdom kingdom)
    {
        try
        {
            if (!ModConfig.Enabled.Value || !HasWorldAuth() || !Live(kingdom) || IsDaytime(kingdom)) return false;
            Lease lease = null;
            bool confirmed = Live(a) && Live(a._mover) && Ledger.TryGetValue(a._mover.Pointer, out lease) && lease.Confirmed && Owns(lease);
            if (!Follows(a, lease)) return false;
            var knight = a._knight;
            if (!AvailableKnight(knight, knight._mover) || IsCharging(knight) || knight._shouldCharge) return false;
            var fsm = knight._fsm;
            if (fsm == null) return false;
            var state = KnightState(knight);
            var side = KnightSide(knight);
            if (side != Side.Left && side != Side.Right) return false;
            float wall = confirmed || state == Knight.State.GoToWall ? float.NaN : BorderSideIntact(kingdom, side);
            return WallFollower(knight, state, side, confirmed, wall) && a._mover._pauseTimeout <= 0;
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
    internal delegate bool SamuraiNightOffsetDelegate(Knight knight, float knightX, float facing, float wallSign,
        float wallX, float pullback, float ceiling, float originalOffset, out float adjustedOffset);
    internal static SamuraiNightOffsetDelegate TrySamuraiSquadOffsetHook;

    private static bool TryOffset(Knight k, GameObject goal, Side side, float wall, float original, out float adjusted)
    {
        adjusted = original;
        float x = Position(goal).x, facing = LocalScale(goal).x;
        float sign = (float)side;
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
#if IL2CPP
        float ceiling = Il2CppFastRead.MaxF(pullback, PatchRoles_ArcherNightBand.Cap - 2f);
#else
        float ceiling = Mathf.Max(pullback, PatchRoles_ArcherNightBand.Cap - 2f);
#endif
        if (TrySamuraiSquadOffsetHook != null
            && TrySamuraiSquadOffsetHook(k, x, facing, sign, wall, pullback, ceiling, original, out float samuraiOffset))
        {
            adjusted = samuraiOffset;
            return true;
        }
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
            if (depth > ceiling) adjusted = (wall - sign * ceiling - x) / facing;
        }
        return float.IsFinite(adjusted);
    }
    private static bool TryStationOffset(Lease l, Mover leaderMover, bool available, out float adjusted)
    {
        adjusted = l.Original;
        if (!available) { l.Station = false; return false; }
        var k = l.Knight;
        var goalMode = GoalMode(leaderMover);
        if (l.Station)
        {
            // A new native Position goal, including a same-position reissue with movingToGoal=true,
            // must finish its own travel before we capture again. Block.Stop keeps the old position.
            bool sameGoal = Same(leaderMover, l.StationMover) && leaderMover._goalPosition == l.StationX &&
                !MovingToGoal(leaderMover) && (goalMode == Mover.GoalMode.Position ||
                (goalMode == Mover.GoalMode.Off && leaderMover._moveSpeed == 0));
            if (!sameGoal) l.Station = false;
        }
        float currentX = Position(k).x, currentFacing = LocalScale(k).x;
        if (!l.Station)
        {
            float goalX = leaderMover._goalPosition;
            // movingToGoal=false alone is also true for an en-route Block/Stop. Require the actual
            // native Position goal and its arrival tolerance, shared by portal and serpent Charge.
            if (goalMode != Mover.GoalMode.Position || MovingToGoal(leaderMover) ||
                leaderMover._pauseTimeout > 0 || !float.IsFinite(goalX) || !float.IsFinite(currentX) ||
#if IL2CPP
                MathF.Abs(currentX - goalX) > .0625f || !float.IsFinite(currentFacing) || MathF.Abs(currentFacing) < .01f) return false;
#else
                Mathf.Abs(currentX - goalX) > .0625f || !float.IsFinite(currentFacing) || Mathf.Abs(currentFacing) < .01f) return false;
#endif
            l.Station = true;
            l.StationLogged = false;
            l.StationMover = leaderMover;
            l.StationX = goalX;
            l.StationFacing = currentFacing;
        }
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
    private static bool TryDefenseOffset(Lease l, DefenseWorld context, out float adjusted, out bool follows)
    {
        // The owned tuple already identifies both actors and the archer's live Mover.
        var archer = l.Archer;
        var knight = l.Knight;
        follows = State(archer, l) == 2 && FreeArcher(archer, moverLive: true) && LiveKnight(knight);
        bool candidate = ModConfig.Enabled.Value && follows;
        bool charging = candidate && IsCharging(knight);
        bool mayStation = charging && !knight._shouldCharge;
        bool mayDefend = candidate && !charging && !context.Daytime && !knight._shouldCharge;
        int state = -1;
        Mover leaderMover = null;
        if (mayStation || mayDefend)
        {
            var fsm = knight._fsm;
            if (fsm != null)
            {
#if IL2CPP
                state = Il2CppFastRead.KnightState(fsm);
#else
                state = fsm.Current;
#endif
            }
            leaderMover = knight._mover;
        }
        bool station = mayStation && state == Knight.State.Charge && AvailableKnight(knight, leaderMover);
        if (TryStationOffset(l, leaderMover, station, out adjusted)) { l.Confirmed = false; return true; }
        Side side = mayDefend ? KnightSide(knight) : default;
        float wall = context.Intact(side);
        l.Confirmed = mayDefend && AvailableKnight(knight, leaderMover)
            && WallFollower(knight, state, side, l.Confirmed, wall);
        return l.Confirmed && TryOffset(knight, l.Goal, side, wall, l.Original, out adjusted);
    }
    internal static void AdjustAnchor(Mover mover, GameObject goal, float speed, ref float offset, Mover.OffsetMode mode)
    {
        try
        {
            if (!Live(mover)) return;
            var managers = CurrentManagers();
            if (!TryCurrentWorld(managers, out var world, out var layer)) return;
            IntPtr key = mover.Pointer;
            SuppressedObservers.Remove(key); // An explicit native SetGoal is a new authorized baseline.
            Ledger.TryGetValue(key, out var prior);
            bool owned = prior != null && Owns(prior, world, layer);
            bool sameTask = owned && Same(goal, prior.Goal) && mode == Mover.OffsetMode.Formation;
            bool reassert = sameTask && offset == prior.Written && speed == prior.Speed;
            float original = reassert ? prior.Original : offset;
            if (prior != null) Forget(prior); // Every non-exact native argument supplies a fresh baseline.
            bool authority = HasWorldAuth();
            if (reassert && authority)
            {
                if (mover._pauseTimeout > 0 || TimeScale() <= 0) { RecordLease(prior.Key, prior); return; }
                offset = original;
            }
            if (!authority || !Live(goal) || mode != Mover.OffsetMode.Formation ||
                !float.IsFinite(original) || !float.IsFinite(speed) || speed <= 0) return;
            var a = FindArcher(mover);
            if (!Follows(a) || !Same(a._mover, mover) || !SameOwner(a._knight, goal) ||
                !InLayer(a, layer) || !InLayer(a._knight, layer) || !InLayer(mover, layer)) return;
            var lease = new Lease { Key = key, Archer = a, Knight = a._knight, Mover = mover, Goal = goal,
                World = world, Layer = layer, Original = original, Written = original, Speed = speed, Confirmed = sameTask && prior.Confirmed,
                Station = sameTask && prior.Station, StationMover = sameTask ? prior.StationMover : null,
                StationX = sameTask ? prior.StationX : 0, StationFacing = sameTask ? prior.StationFacing : 0,
                StationLogged = sameTask && prior.StationLogged };
            float adjusted = original;
            Kingdom kingdom = null;
            if (mover._pauseTimeout <= 0 && TimeScale() > 0)
            {
                var context = new DefenseWorld(world, layer, managers.kingdom, true);
                kingdom = context.Kingdom;
                if (!TryDefenseOffset(lease, context, out adjusted, out _)) adjusted = original;
            }
            lease.Written = adjusted;
            RecordLease(key, lease);
            offset = adjusted; // Observe unchanged daytime/deep targets too: Follow2 need not call SetGoal again at dusk.
            if (lease.Station) LogStation(lease);
            else if (lease.Confirmed && Live(kingdom)) LogClamp(lease, kingdom);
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
    private static void Forget(Lease l)
    {
        if (!Current(l)) return;
        Ledger.Remove(l.Key);
#if MONO
        if (l.Mover is not null) LedgerByMover.Remove(l.Mover);
#endif
    }
    private static bool Owns(Lease l) => TryCurrentWorld(out var world, out var layer) && Owns(l, world, layer);
    private static bool Owns(Lease l, World world, Transform layer)
    {
        var archer = l.Archer;
        var mover = l.Mover;
        if (!CurrentWorld(l, world, layer) || !Same(archer._mover, mover) || !Same(archer._knight, l.Knight)
            || !SameOwner(l.Knight, l.Goal) || GoalMode(mover) != Mover.GoalMode.Object
            || !Same(mover._goalObject, l.Goal) || mover._goalOffsetMode != Mover.OffsetMode.Formation) return false;
        float offset = mover._goalOffset, speed = mover._goalSpeed;
        return float.IsFinite(offset) && float.IsFinite(speed) && offset == l.Written && speed == l.Speed;
    }
    private static void Release(Lease l)
    {
        if (!TryCurrentWorld(out var world, out var layer)) return; // A temporarily unavailable scope cannot authorize restoration or retirement.
        Forget(l);
        // A field write preserves the native Wait, pause, and any callbacks associated with SetGoal.
        if (HasWorldAuth() && Owns(l, world, layer)) l.Mover._goalOffset = l.Original;
    }
    private static void UpdateLease(Lease l)
    {
        if (!TryDefenseWorld(out var context)) return;
        if (!context.Authority)
        {
            RefuseObservation(l, context.World, context.Layer);
            Forget(l);
            return;
        }
        if (TimeScale() <= 0f) return;
        if (!Owns(l, context.World, context.Layer))
        {
            // An automatic roster seed must not undo the external-writer/authority protection
            // on a later pass. Only a new native SetGoal or world Clear permits adoption again.
            RefuseObservation(l, context.World, context.Layer);
            Forget(l);
            return;
        }
        if (l.Mover._pauseTimeout > 0) return;
        if (!TryDefenseOffset(l, context, out float adjusted, out bool follows))
        {
            if (l.Written != l.Original) l.Mover._goalOffset = l.Original;
            l.Written = l.Original;
            l.Confirmed = false;
            // Retain a dormant exact tuple while native Follow2 continues through day/night or leader missions.
            if (!follows) Forget(l);
            return;
        }
        if (l.Written != adjusted) l.Mover._goalOffset = adjusted;
        l.Written = adjusted;
        if (l.Station) LogStation(l);
        else LogClamp(l, context.Kingdom);
    }
    // Called first in the EXISTING Mover.Update prefix, before temporary speed multipliers.
    // Exactly one dictionary lookup for this mover; no scene scan or SetGoal on the frame path.
    internal static void BeforeMoverUpdate(Mover mover)
    {
#if MONO
        if (LedgerByMover.Count == 0 || mover is null) return;
#else
        if (Ledger.Count == 0 || ReferenceEquals(mover, null)) return;
#endif
        Lease lease = null;
        try
        {
#if MONO
            if (!LedgerByMover.TryGetValue(mover, out lease)) return;
#else
            if (!Ledger.TryGetValue(mover.Pointer, out lease)) return;
#endif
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
#if IL2CPP || MONO
    private static void ClearDefenseWorld()
    {
        _defenseFrame = 0;
        _defenseManagerRef = null;
#if IL2CPP
        _defenseManagers = IntPtr.Zero;
#endif
        _defenseWorld = default;
    }
#endif
    private static void InvalidateWorldSnapshot()
    {
#if IL2CPP || MONO
        ClearDefenseWorld();
#endif
#if IL2CPP
        Il2CppFastRead.InvalidateFrameCache();
#endif
    }
    internal static void Clear()
    {
        InvalidateWorldSnapshot();
        // World teardown drops receipts only; never write into actors of the departing world.
        Ledger.Clear();
#if MONO
        LedgerByMover.Clear();
#endif
        SuppressedObservers.Clear();
    }
}
