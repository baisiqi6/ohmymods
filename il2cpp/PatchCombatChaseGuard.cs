using System;
using System.Collections.Generic;
#if IL2CPP && (BIE || ANDROID)
using System.Runtime.InteropServices;
#endif
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Bound autonomous berserker pursuit; leave motion, attacks and ninja return routes native.</summary>
internal static class PatchCombatChaseGuard
{
    internal const float BerserkerLeash = 12f;
    internal const float HomeTolerance = 2f;

    private sealed class ActorState
    {
        internal Component Actor;
        internal Transform ActorTransform;
        internal Berserker Berserker;
        internal Ninja Ninja;
        internal IntPtr ActorKey, WorldKey, RootKey, FollowKey;
        internal IntPtr FrontScannerKey, BehindScannerKey, RangeScannerKey;
#if IL2CPP
        internal IntPtr EnginePtr;
#endif
        internal int InstanceId;
        internal readonly List<IntPtr> ScannerKeys = new(3);
        internal bool[] Keep = Array.Empty<bool>();
        internal bool HomeKnown, Returning, Filtering, SawDawnRetreat;
        internal float HomeX, FollowOffset;
    }

    private static readonly Dictionary<IntPtr, ActorState> Actors = new();
    private static readonly Dictionary<IntPtr, ActorState> Scanners = new();
#if IL2CPP && (BIE || ANDROID)
    private static readonly Dictionary<IntPtr, Scanner> ScannerCache = new();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ScannerRefreshNative(IntPtr instance, byte forceRefresh, IntPtr methodInfo);

    internal static readonly NativeDetourHelper.Target ScannerTarget =
        new(typeof(Scanner), nameof(Scanner.Refresh), typeof(void), typeof(bool));
    private static ScannerRefreshNative _origScannerRefresh;
    private static bool _scannerInstallAttempted;
#endif
    private static IntPtr CurrentWorld, CurrentRoot;
#if IL2CPP || MONO
    private static (int Frame, Il2CppFastRead.NetworkStamp Network, World World, Transform Root, Kingdom Kingdom) ContextStamp;
#endif
#if IL2CPP
    private static (IntPtr Ground, IntPtr Engine, int Frame) GroundStamp;
    private static float GroundMin, GroundMax;
    private static (IntPtr Kingdom, int Frame) GuardStamp;
    private static bool GuardLeftValid, GuardRightValid;
    private static Side GuardLeftSide, GuardRightSide;
    private static float GuardLeftValue, GuardRightValue;
#endif
    private static bool LoggedError, LoggedReturn, LoggedDawn;

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool Same(UnityEngine.Object a, UnityEngine.Object b) =>
        Present(a) && Present(b) && a.Pointer == b.Pointer;

    private static void Error(Exception error)
    {
        if (LoggedError) return;
        LoggedError = true;
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[CombatChase] " + error.GetType().Name); } catch { }
    }

    internal static void Clear()
    {
        Actors.Clear(); Scanners.Clear();
#if IL2CPP && (BIE || ANDROID)
        ScannerCache.Clear();
#endif
        CurrentWorld = CurrentRoot = IntPtr.Zero;
#if IL2CPP || MONO
        ContextStamp = default;
#endif
#if IL2CPP
        GroundStamp = default;
        GuardStamp = default;
        GuardLeftValid = GuardRightValid = false;
#endif
    }

    private static bool Context(out World world, out Transform root, out Kingdom kingdom,
        bool unpaused = false, bool refresh = false)
    {
        world = null; root = null; kingdom = null;
        if (!unpaused && TimeScale() <= 0f) return false; // Pause preserves the current plan without moving or filtering.
#if IL2CPP || MONO
        if (!ModConfig.Enabled.Value) { Clear(); return false; }
        int frame = Il2CppFastRead.FrameCount();
        var network = Il2CppFastRead.NetworkSource();
        var cached = ContextStamp;
        if (!refresh && frame > 0 && frame == cached.Frame && network == cached.Network
            && cached.World.m_CachedPtr != IntPtr.Zero && cached.Root.m_CachedPtr != IntPtr.Zero
            && cached.Kingdom.m_CachedPtr != IntPtr.Zero)
        {
            world = cached.World; root = cached.Root; kingdom = cached.Kingdom;
            return true;
        }
        ContextStamp = default;
        if (!Il2CppFastRead.HasWorldAuth(frame, network)) { Clear(); return false; }
        var managers = Il2CppFastRead.ManagersInst();
        var game = Il2CppFastRead.IsLive(managers) ? managers.game : null;
        if (!Il2CppFastRead.IsLive(game) || Il2CppFastRead.GameState(game, requireLiveState: refresh) != Game.State.Playing)
#else
        if (!ModConfig.Enabled.Value || !HasWorldAuth()) { Clear(); return false; }
        var managers = Managers.Inst;
        var game = managers != null ? managers.game : null;
        if (game == null || game.state != Game.State.Playing)
#endif
        { Clear(); return false; }
        var currentWorld = managers.world;
        var currentKingdom = managers.kingdom;
        var currentRoot = Present(currentWorld) ? currentWorld.gameLayer : null;
        if (!Present(currentWorld) || !Present(currentKingdom) || !Present(currentRoot)) { Clear(); return false; }
        world = currentWorld; root = currentRoot; kingdom = currentKingdom;
        if (CurrentWorld != world.Pointer || CurrentRoot != root.Pointer)
        {
            Clear(); CurrentWorld = world.Pointer; CurrentRoot = root.Pointer;
        }
#if IL2CPP || MONO
        ContextStamp = (frame, network, world, root, kingdom);
#endif
        return true;
    }

    private static bool ConfirmWriteContext(ActorState state, Kingdom observedKingdom, out Transform root)
    {
        // A transition can replace the scope before its old objects are destroyed.
        if (!Context(out var world, out root, out var kingdom, refresh: true)
            || world.Pointer != state.WorldKey || root.Pointer != state.RootKey) return false;
#if IL2CPP
        return kingdom.Pointer == observedKingdom.Pointer;
#else
        return true;
#endif
    }

    private static bool Live(Component actor, Transform root)
    {
#if IL2CPP
        return Present(actor) && actor.Pointer != IntPtr.Zero
            && Il2CppFastRead.ComponentActiveInHierarchy(actor) && Il2CppFastRead.ComponentIsInLayer(actor, root);
#else
        return Live(actor, root, out _);
#endif
    }

    private static bool Live(Component actor, Transform root, out Transform actorTransform,
        Transform cachedTransform = null)
    {
        actorTransform = null;
        if (!Present(actor) || actor.Pointer == IntPtr.Zero) return false;
#if IL2CPP
        if (!Il2CppFastRead.ComponentActiveInHierarchy(actor)) return false;
        if (Il2CppFastRead.IsLive(cachedTransform)
            && Il2CppFastRead.ComponentTransformObjectPtr(actor) == cachedTransform.Pointer)
        {
            actorTransform = cachedTransform;
            return InRoot(actorTransform, root);
        }
        if (!Il2CppFastRead.ComponentIsInLayer(actor, root)) return false;
        actorTransform = actor.transform;
        return Il2CppFastRead.IsLive(actorTransform);
#else
        var go = actor.gameObject;
        if (!Present(go) || !IsActive(go)) return false;
        actorTransform = actor.transform;
        if (!Present(actorTransform)) return false;
        return InRoot(actorTransform, root);
#endif
    }

    private static bool InRoot(Transform transform, Transform root)
    {
#if IL2CPP
        return Il2CppFastRead.TransformIsInLayer(transform, root);
#else
        var parent = transform.parent;
        return (Present(parent) && parent.Pointer == root.Pointer) || transform.IsChildOf(root);
#endif
    }

    private static bool Autonomous(ActorState state)
    {
        var b = state.Berserker;
        if (Present(b))
        {
            if (!Enabled(b) || b.fsm == null || !Present(b.mover)) return false;
            var character = b.character;
            var damageable = b.damageable;
            return CanAct(character, damageable)
#if IL2CPP
                && (ReferenceEquals(b._unitController, null) || !b.ShouldPlayerControl());
#else
                && !b.ShouldPlayerControl();
#endif
        }
        var n = state.Ninja;
        return Present(n) && Enabled(n) && !n._isFisher && Present(n._mover)
            && CanAct(n._character, n._damageable);
    }

    private static bool CanAct(Character character, Damageable damageable)
    {
        if (!Present(character) || !Present(damageable)) return false;
#if IL2CPP
        return !Il2CppFastRead.CharacterInert(character) && !Il2CppFastRead.CharacterGrabbed(character)
            && !Il2CppFastRead.DamageableIsDead(damageable);
#else
        return !character.inert && !character.grabbed && !damageable.isDead;
#endif
    }

    private static bool MatchesActor(ActorState state, Component actor)
    {
        if (state.ActorKey != actor.Pointer) return false;
#if IL2CPP
        IntPtr engine = actor.m_CachedPtr;
        if (state.EnginePtr != engine) return false;
        if (engine != IntPtr.Zero) return true;
#endif
        return state.InstanceId == actor.GetInstanceID();
    }

    private static void Forget(ActorState state)
    {
        if (Actors.TryGetValue(state.ActorKey, out var actor) && ReferenceEquals(actor, state))
            Actors.Remove(state.ActorKey);
        foreach (var key in state.ScannerKeys)
            UnbindScanner(state, key);
    }

    private static void UnbindScanner(ActorState state, IntPtr key)
    {
        if (!Scanners.TryGetValue(key, out var owner) || !ReferenceEquals(owner, state)) return;
        Scanners.Remove(key);
#if IL2CPP && (BIE || ANDROID)
        ScannerCache.Remove(key);
#endif
    }

    internal static void Release(Component actor)
    {
        if (Present(actor) && Actors.TryGetValue(actor.Pointer, out var state) && MatchesActor(state, actor))
            Forget(state);
    }

    private static void Bind(ActorState state, Scanner scanner, IntPtr key)
    {
        if (key == IntPtr.Zero || (Scanners.TryGetValue(key, out var current) && ReferenceEquals(current, state))
            || !Same(scanner.observer, state.ActorTransform)) return;
        if (!state.ScannerKeys.Contains(key)) state.ScannerKeys.Add(key);
        Scanners[key] = state;
#if IL2CPP && (BIE || ANDROID)
        ScannerCache[key] = scanner;
#endif
    }

    private static ActorState Ensure(Component actor, Berserker b, Ninja n, out Transform root, out Kingdom kingdom)
    {
        if (!Context(out var world, out root, out kingdom) || !Present(actor)) return null;
        IntPtr actorKey = actor.Pointer;
        Actors.TryGetValue(actorKey, out var state);
        if (!Live(actor, root, out var actorTransform, state?.ActorTransform)) return null;
        if (state != null &&
            (!MatchesActor(state, actor) || state.WorldKey != world.Pointer || state.RootKey != root.Pointer
                || !Same(state.ActorTransform, actorTransform)))
        { Forget(state); state = null; }
        if (state == null)
        {
            state = new ActorState { Actor = actor, ActorTransform = actorTransform, Berserker = b, Ninja = n,
                ActorKey = actorKey, WorldKey = world.Pointer, RootKey = root.Pointer };
#if IL2CPP
            state.EnginePtr = actor.m_CachedPtr;
            if (state.EnginePtr == IntPtr.Zero)
#endif
                state.InstanceId = actor.GetInstanceID();
            Actors.Add(state.ActorKey, state);
        }
        BindScanners(state, b, n);
        return state;
    }

    private static void BindScanners(ActorState state, Berserker b, Ninja n)
    {
        // Scanner replacement must not accumulate old keys or discard the live
        // actor's return state when a stale scanner is refreshed later.
        var front = Present(b) ? b.enemyScanner : n._frontScanner;
        var behind = Present(n) ? n._behindScanner : null;
        var range = Present(n) ? n._rangeAttackScanner : null;
        IntPtr frontKey = ScannerKey(front), behindKey = ScannerKey(behind), rangeKey = ScannerKey(range);
        if (state.FrontScannerKey != frontKey || state.BehindScannerKey != behindKey || state.RangeScannerKey != rangeKey)
        {
            for (int i = state.ScannerKeys.Count - 1; i >= 0; i--)
            {
                IntPtr key = state.ScannerKeys[i];
                if (key == frontKey || key == behindKey || key == rangeKey) continue;
                UnbindScanner(state, key);
                state.ScannerKeys.RemoveAt(i);
            }
            state.FrontScannerKey = frontKey;
            state.BehindScannerKey = behindKey;
            state.RangeScannerKey = rangeKey;
        }
        // Retry not-yet-bound scanners (e.g. observer initialized after OnEnable)
        // without rereading the observer of an already-owned binding.
        Bind(state, front, frontKey);
        Bind(state, behind, behindKey);
        Bind(state, range, rangeKey);
    }

    private static IntPtr ScannerKey(Scanner scanner) => Present(scanner) ? scanner.Pointer : IntPtr.Zero;

    private static bool Present(Scanner scanner) => scanner != null;

    private static bool Owns(ActorState state, Scanner scanner, Transform actorTransform)
    {
        if (!Same(scanner.observer, actorTransform)) return false;
        IntPtr key = scanner.Pointer;
        if (Present(state.Berserker))
            return ScannerKey(state.Berserker.enemyScanner) == key;
        var n = state.Ninja;
        return Present(n) && (ScannerKey(n._frontScanner) == key || ScannerKey(n._behindScanner) == key ||
            ScannerKey(n._rangeAttackScanner) == key);
    }

    private static Knight Follow(ActorState state, Transform root)
    {
        var knight = state.Berserker.followTarget;
        if (!Live(knight, root)) return null;
        var damageable = knight._damageable;
        if (!Present(damageable)) return null;
#if IL2CPP
        return !Il2CppFastRead.DamageableIsDead(damageable) ? knight : null;
#else
        return !damageable.isDead ? knight : null;
#endif
    }

    private static bool SaneHome(float x)
    {
        if (!Finite(x)) return false;
        var ground = World.GroundCollider;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(ground)) return false;
        var stamp = (ground.Pointer, ground.m_CachedPtr, Il2CppFastRead.FrameCount());
        if (GroundStamp != stamp)
        {
            var bounds = Il2CppFastRead.ColliderBounds(ground);
            GroundMin = bounds.m_Center.x - bounds.m_Extents.x;
            GroundMax = bounds.m_Center.x + bounds.m_Extents.x;
            GroundStamp = stamp;
        }
        float min = GroundMin, max = GroundMax;
#else
        if (ground == null) return false;
        var bounds = ground.bounds;
        float min = bounds.min.x, max = bounds.max.x;
#endif
        return Finite(min) && Finite(max) && max > min && x >= min - HomeTolerance && x <= max + HomeTolerance;
    }

    private static bool ToolTask(Berserker b) =>
        Present(b.droppableTarget) || BerserkerState(b) == (int)Berserker.State.GrabDroppable;

    private static void UpdateHome(ActorState state, Kingdom kingdom, Transform root)
    {
        var b = state.Berserker;
        var follow = Follow(state, root);
        IntPtr followKey = Present(follow) ? follow.Pointer : IntPtr.Zero;
        if (state.FollowKey != followKey)
        {
            // Native recruitment/disband wins over an older guard assignment.
            state.FollowKey = followKey; state.FollowOffset = 0f;
            state.HomeKnown = false; state.Returning = false;
        }
        if (Present(follow))
        {
            float followX = PositionX(follow.transform);
            if (!SaneHome(followX)) { state.HomeKnown = false; return; }
            if (BerserkerState(b) == (int)Berserker.State.FollowTarget &&
                GoalMode(b.mover) == Mover.GoalMode.Object
#if IL2CPP
                && Il2CppFastRead.IsLive(b.mover._goalObject)
                && b.mover._goalObject.Pointer == Il2CppFastRead.ComponentGameObjectObjectPtr(follow))
#else
                && Same(b.mover._goalObject, follow.gameObject))
#endif
            {
                float goalX = b.mover.GetGoal().x;
                if (SaneHome(goalX)) state.FollowOffset = goalX - followX;
            }
            state.HomeX = followX + state.FollowOffset;
            state.HomeKnown = SaneHome(state.HomeX);
            return;
        }
        if (state.Returning && BerserkerState(b) == (int)Berserker.State.GotoWall &&
            GoalMode(b.mover) == Mover.GoalMode.Position && !Present(b.mover._goalObject))
        {
            // The native wall route can legitimately change after a border/side/override update.
            float nativeGoal = b.mover.GetGoal().x;
            if (SaneHome(nativeGoal)) { state.HomeX = nativeGoal; state.HomeKnown = true; return; }
        }
        if (!state.HomeKnown || (!state.Returning && BerserkerState(b) != (int)Berserker.State.Attack))
        {
            ReadGuardPosition(kingdom, b.side, out var side, out float guardX);
            float home = guardX - (float)side * b.distanceFromWall;
            if ((side == Side.Left || side == Side.Right) && SaneHome(home)) { state.HomeX = home; state.HomeKnown = true; }
            else state.HomeKnown = false;
        }
    }

    private static void ReadGuardPosition(Kingdom kingdom, Side requested, out Side side, out float value)
    {
#if IL2CPP
        if (requested == Side.Left || requested == Side.Right)
        {
            var stamp = (kingdom.Pointer, Il2CppFastRead.FrameCount());
            if (GuardStamp != stamp)
            {
                GuardStamp = stamp;
                GuardLeftValid = GuardRightValid = false;
            }
            if (requested == Side.Left)
            {
                if (!GuardLeftValid)
                {
                    var guard = kingdom.GetGuardPosition(requested);
                    GuardLeftSide = guard.Key;
                    GuardLeftValue = guard.Value;
                    GuardLeftValid = true;
                }
                side = GuardLeftSide;
                value = GuardLeftValue;
                return;
            }
            if (!GuardRightValid)
            {
                var guard = kingdom.GetGuardPosition(requested);
                GuardRightSide = guard.Key;
                GuardRightValue = guard.Value;
                GuardRightValid = true;
            }
            side = GuardRightSide;
            value = GuardRightValue;
            return;
        }
#endif
        var nativeGuard = kingdom.GetGuardPosition(requested);
        side = nativeGuard.Key;
        value = nativeGuard.Value;
    }

    private static void RequestReturn(ActorState state)
    {
        if (!state.HomeKnown || ToolTask(state.Berserker)) return;
        state.Returning = true;
        if (LoggedReturn) return;
        LoggedReturn = true;
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[CombatChase] berserker native return requested"); } catch { }
    }

    private static void CheckDistance(ActorState state)
    {
        var b = state.Berserker;
        if (!state.HomeKnown || BerserkerState(b) != (int)Berserker.State.Attack) return;
        float x = PositionX(state.ActorTransform);
        if (Finite(x) && MathF.Abs(x - state.HomeX) > BerserkerLeash) RequestReturn(state);
    }

    private static bool DawnRetreat(GameObject target, bool daytime, Transform root)
    {
        if (!daytime || !Present(target)) return false;
#if IL2CPP
        var enemy = Il2CppFastRead.GameObjectLookup<Enemy>(target);
#else
        var enemy = target.GetComponent<Enemy>();
#endif
        if (!Present(enemy)) enemy = target.GetComponentInParent<Enemy>();
        return Present(enemy) && Live(enemy, root) && enemy.shouldRetreat;
    }

    internal static void Filter(Scanner scanner)
    {
        if (Scanners.Count == 0 || ReferenceEquals(scanner, null) ||
            !Scanners.TryGetValue(scanner.Pointer, out var state)) return;
        Filter(scanner, state);
    }

    private static void Filter(Scanner scanner, ActorState state)
    {
        if (state.Filtering) return;
        if (!Present(scanner)) return;
        if (scanner._numFiltered == 0) return;
        if (TimeScale() <= 0f) return; // Context's false result on pause must not retire actor state.
        if (!Context(out var world, out var root, out var kingdom, unpaused: true) ||
            !Live(state.Actor, root, out var actorTransform, state.ActorTransform) ||
            state.WorldKey != world.Pointer || state.RootKey != root.Pointer ||
            !MatchesActor(state, state.Actor) || !Same(state.ActorTransform, actorTransform))
        { Forget(state); return; }
        if (!Owns(state, scanner, actorTransform))
        {
            IntPtr key = scanner.Pointer;
            UnbindScanner(state, key);
            state.ScannerKeys.Remove(key);
            return;
        }
        if (!Autonomous(state)) return;
        var values = scanner._filtered;
        if (values == null) return;
        int original = scanner._numFiltered;
        int count = Math.Max(0, Math.Min(original, values.Length));
        if (count == 0 && original == 0) return; // A legitimate native empty cache stays untouched.
        state.Filtering = true;
        try
        {
            if (count != 0 && Present(state.Berserker))
            {
                if (ToolTask(state.Berserker)) state.Returning = false;
                UpdateHome(state, kingdom, root); CheckDistance(state);
            }
            bool sawRetreat = false;
            bool allKept = true;
            int eligible = 0;
            bool daytime = IsDaytime(kingdom);
            bool returning = Present(state.Berserker) && state.Returning;
            bool nightKeepsAll = !daytime && !returning;
            if (nightKeepsAll && original == count) return;
            if (state.Keep.Length < count) state.Keep = new bool[count];
            if (nightKeepsAll)
                Array.Fill(state.Keep, true, 0, count);
            else
            {
                for (int i = 0; i < count; i++)
                {
                    var target = values[i];
                    bool retreat = DawnRetreat(target, daytime, root);
                    sawRetreat |= retreat;
                    bool keep = !retreat && !returning;
                    allKept &= keep;
                    state.Keep[i] = keep;
                    if (keep && Present(target)) eligible++;
                }
            }
            if (sawRetreat)
            {
                state.SawDawnRetreat = true;
                if (!LoggedDawn)
                {
                    LoggedDawn = true;
                    try { KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[CombatChase] dawn retreat targets excluded"); } catch { }
                }
            }
            var b = state.Berserker;
            if (Present(b) && sawRetreat && eligible == 0 &&
                (BerserkerState(b) == (int)Berserker.State.Attack || BerserkerState(b) == (int)Berserker.State.Rage))
                RequestReturn(state);
            if (allKept && original == count) return;
            // Predicate reads complete before the first mutation, so exceptions cannot half-compact a cache.
            if (!ConfirmWriteContext(state, kingdom, out var currentRoot) ||
                !Live(state.Actor, currentRoot, out var currentTransform, state.ActorTransform) ||
                !Same(state.ActorTransform, currentTransform) ||
                !Autonomous(state) || !Owns(state, scanner, currentTransform) ||
                !MatchesActor(state, state.Actor) || scanner._filtered == null ||
                scanner._filtered.Pointer != values.Pointer || scanner._numFiltered != original ||
                !Scanners.TryGetValue(scanner.Pointer, out var registered) || !ReferenceEquals(registered, state)) return;
            int write = 0;
            for (int read = 0; read < count; read++)
                if (state.Keep[read]) values[write++] = values[read];
            for (int i = write; i < count; i++) values[i] = null;
            scanner._numFiltered = write;
        }
        finally { state.Filtering = false; }
    }

    internal static void TickBerserker(Berserker b, bool afterNativeUpdate)
        => TickBerserker(b, afterNativeUpdate, null);

    private static ActorState AfterNativeUpdate(Berserker actor, ActorState before,
        out Transform root, out Kingdom kingdom)
    {
        if (!Context(out var world, out root, out kingdom) || !Present(actor)) return null;
        if (!MatchesActor(before, actor) || before.WorldKey != world.Pointer || before.RootKey != root.Pointer
            || !Actors.TryGetValue(before.ActorKey, out var current) || !ReferenceEquals(current, before))
            return Ensure(actor, actor, null, out root, out kingdom);

        // Activity and ancestry must still be read after the original Update.
        if (!Live(actor, root, out var transform, before.ActorTransform)) return null;
        if (!Same(before.ActorTransform, transform)) return Ensure(actor, actor, null, out root, out kingdom);

        var scanner = actor.enemyScanner;
        IntPtr key = ScannerKey(scanner);
        if (before.FrontScannerKey != key)
            BindScanners(before, actor, null);
        else
            Bind(before, scanner, key); // Retry a scanner that gained its observer during Update.
        return before;
    }

    private static ActorState TickBerserker(Berserker b, bool afterNativeUpdate, ActorState before)
    {
        var state = before == null
            ? Ensure(b, b, null, out var root, out var kingdom)
            : AfterNativeUpdate(b, before, out root, out kingdom);
        // Death, player control and tool acquisition can all change in the native Update.
        if (state == null || !Autonomous(state)) return state;
        if (ToolTask(b)) { state.Returning = false; return state; }
        UpdateHome(state, kingdom, root); CheckDistance(state);
        if (!afterNativeUpdate || !state.Returning || !state.HomeKnown) return state;
        float x = PositionX(state.ActorTransform);
        if (!Finite(x)) return state;
        if (MathF.Abs(x - state.HomeX) <= HomeTolerance) { state.Returning = false; return state; }
        // Attack owns leap drag/bump cleanup until its coroutine naturally exits.
        int current = BerserkerState(b);
        if (current == (int)Berserker.State.Attack) return state;
        int desired = Present(Follow(state, root)) ? (int)Berserker.State.FollowTarget : (int)Berserker.State.GotoWall;
        if (current != desired)
        {
#if IL2CPP
            if (!ConfirmWriteContext(state, kingdom, out _)) return state;
#endif
            b.fsm.GoToState(desired);
        }
        return state;
    }

    internal static void TickNinja(Ninja n)
    {
        var state = Ensure(n, null, n, out var root, out var kingdom);
        if (state == null || !Autonomous(state)) return;
        var nativeBehaviour = n.behaviour;
        if (nativeBehaviour == null) return;
        bool daytime = IsDaytime(kingdom);
        var target = n.targetEnemy;
        bool retreatTarget = DawnRetreat(target, daytime, root);
        bool shouldReturn = daytime && (retreatTarget || (!Present(target) && state.SawDawnRetreat));
        state.SawDawnRetreat = false;
        if (!shouldReturn) return;
        // Ambush/slash finish their own short native action; only the pursuit loop is redirected.
        var behaviour = nativeBehaviour.Cast<Coatsink.Common.Haglet>();
        if (behaviour == null) return;
#if IL2CPP
        if (Il2CppFastRead.HagletLatestGoto(behaviour) != Ninja.ChaseEnemies) return;
        if (!ConfirmWriteContext(state, kingdom, out _)) return;
#else
        if (behaviour.latestGoto != Ninja.ChaseEnemies) return;
#endif
        if (retreatTarget) n.targetEnemy = null;
        n._chaseEnemyTime = 0f;
        nativeBehaviour.Goto(n.IsAmbushTime() ? Ninja.PositioningForAmbush : Ninja.ReturningToDojo);
    }

#if IL2CPP
    private static bool Present(UnityEngine.Object value) => Il2CppFastRead.IsLive(value);
    private static bool Enabled(MonoBehaviour value) => Il2CppFastRead.BehaviourEnabled(value);
    private static float PositionX(Transform value) => Il2CppFastRead.Position(value).x;
    private static int BerserkerState(Berserker actor) => Il2CppFastRead.KnightState(actor.fsm);
    private static Mover.GoalMode GoalMode(Mover mover) => Il2CppFastRead.MoverGoalMode(mover);
    private static float TimeScale() => Il2CppFastRead.TimeScale();
    private static bool IsDaytime(Kingdom kingdom) => Il2CppFastRead.KingdomIsDaytime(kingdom);
#else
    private static bool Present(UnityEngine.Object value) => value != null;
    private static bool IsActive(GameObject value) => value.activeInHierarchy;
    private static bool Enabled(MonoBehaviour value) => value.enabled;
    private static float PositionX(Transform value) => value.position.x;
    private static int BerserkerState(Berserker actor) => actor.fsm.Current;
    private static Mover.GoalMode GoalMode(Mover mover) => mover.goalMode;
    private static float TimeScale() => Time.timeScale;
    private static bool HasWorldAuth() => NetworkBigBoss.HasWorldAuth;
    private static bool IsDaytime(Kingdom kingdom) => kingdom.isDaytime;
#endif

#if IL2CPP && (BIE || ANDROID)
    internal static void InstallNativeDetours()
    {
        if (_scannerInstallAttempted) return;
        _scannerInstallAttempted = true;
        NativeDetourHelper.TryInstall<ScannerRefreshNative>(ScannerTarget, ScannerRefreshCallback, out _origScannerRefresh);
    }

    private static void ScannerRefreshCallback(IntPtr instance, byte forceRefresh, IntPtr methodInfo)
    {
#if ANDROID
        try
        {
            if (_origScannerRefresh == null) return;
            _origScannerRefresh(instance, forceRefresh, methodInfo);
            if (!NativeDetourHelper.AndroidCallbacksEnabled) return;
            if (!Scanners.TryGetValue(instance, out var state)) return;
            Filter(ScannerCache[instance], state);
        }
        catch (Exception e)
        {
            // Managed exceptions cannot cross the native ARM64 callback boundary.
            try { Error(e); } catch { }
        }
#else
        _origScannerRefresh(instance, forceRefresh, methodInfo);
        if (!Scanners.TryGetValue(instance, out var state)) return;

        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ChaseGuard);
        try { Filter(ScannerCache[instance], state); }
        catch (Exception e) { Error(e); }
#endif
    }
#endif

#if !IL2CPP || (!BIE && !ANDROID)
    [HarmonyPatch(typeof(Scanner), nameof(Scanner.Refresh), new Type[] { typeof(bool) })]
    private static class ScannerRefreshPatch
    {
        [HarmonyPostfix] private static void Postfix(Scanner __instance)
        {
#if MONO && !ANDROID
            if (Scanners.Count == 0 || ReferenceEquals(__instance, null)
                || !Scanners.TryGetValue(MonoObjectIdentity.Key(__instance), out var state)) return;
#if BIE
            using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ChaseGuard);
#endif
            try { Filter(__instance, state); } catch (Exception e) { Error(e); }
#else
#if !ANDROID && BIE
            using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ChaseGuard);
#endif
            try { Filter(__instance); } catch (Exception e) { Error(e); }
#endif
        }
    }
#endif
    [HarmonyPatch(typeof(Berserker), nameof(Berserker.Update))]
    private static class BerserkerUpdatePatch
    {
        [HarmonyPrefix] private static void Prefix(Berserker __instance, out ActorState __state)
        {
#if !ANDROID && BIE
            using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ChaseGuard);
#endif
            __state = null;
            try { __state = TickBerserker(__instance, false, null); } catch (Exception e) { Error(e); }
        }
        [HarmonyPostfix] private static void Postfix(Berserker __instance, ActorState __state)
        {
#if !ANDROID && BIE
            using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ChaseGuard);
#endif
            try { TickBerserker(__instance, true, __state); } catch (Exception e) { Error(e); }
        }
    }
    [HarmonyPatch(typeof(Ninja), nameof(Ninja.Update))]
    private static class NinjaUpdatePatch
    {
        [HarmonyPostfix] private static void Postfix(Ninja __instance)
        {
#if !ANDROID && BIE
            using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ChaseGuard);
#endif
            try { TickNinja(__instance); } catch (Exception e) { Error(e); }
        }
    }
    [HarmonyPatch(typeof(Berserker), nameof(Berserker.OnEnable))]
    private static class BerserkerEnablePatch
    {
        [HarmonyPostfix] private static void Postfix(Berserker __instance)
        { try { Release(__instance); Ensure(__instance, __instance, null, out _, out _); } catch (Exception e) { Error(e); } }
    }
    [HarmonyPatch(typeof(Ninja), nameof(Ninja.OnEnable))]
    private static class NinjaEnablePatch
    {
        [HarmonyPostfix] private static void Postfix(Ninja __instance)
        { try { Release(__instance); Ensure(__instance, null, __instance, out _, out _); } catch (Exception e) { Error(e); } }
    }
    [HarmonyPatch(typeof(Berserker), nameof(Berserker.OnDisable))]
    private static class BerserkerDisablePatch
    {
        [HarmonyPrefix] private static void Prefix(Berserker __instance)
        { try { Release(__instance); } catch (Exception e) { Error(e); } }
    }
    [HarmonyPatch(typeof(Ninja), nameof(Ninja.OnDisable))]
    private static class NinjaDisablePatch
    {
        [HarmonyPrefix] private static void Prefix(Ninja __instance)
        { try { Release(__instance); } catch (Exception e) { Error(e); } }
    }
}
