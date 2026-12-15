using System;
using System.Collections.Generic;
#if ANDROID && IL2CPP
using Wait = Il2CppCoatsink.Common.Wait;
#else
using Wait = Coatsink.Common.Wait;
#endif
using HarmonyLib;
using UnityEngine;
#if IL2CPP
using static KingdomEnhancedMod.Il2CppFastRead;
#endif

namespace KingdomEnhancedMod;

/// <summary>Native Cat selects activities. This adapter owns admission to the farm's movement range and failed-path recovery.</summary>
internal static class FarmCatMovement
{
    private const int FarmState = (int)Cat.State.FarmCating;
    private const int FleeState = (int)Cat.State.Fleeing;
    private const float RegionInterval = .5f, StallTime = 1.25f, Progress = .08f, HomeStopDistance = .25f;
    private const float RetryActivityAfter = 5f, ReturnSpeed = .8f;
    private const float BirthHeight = .5f;

    private readonly record struct Region(float MinX, float MaxX, Vector3 Home, bool HasIntactEnclosure)
    {
        internal bool Contains(float x) => x >= MinX && x <= MaxX;
        internal float Clamp(float x) => Math.Clamp(x, MinX, MaxX);
    }

    private sealed class FarmCache
    {
        internal Farmhouse Farm;
        internal GameObject Object;
        internal Transform Transform;
        internal float Until, LocalMin, LocalMax, Left, Right;
#if MONO
        internal Transform Layer;
#else
        internal IntPtr Layer;
#endif
        internal int Scene;
        internal Vector3 Home;
        internal int Users;
        internal bool LeftIntact, RightIntact, Valid;
    }

    private sealed class Life
    {
        internal Cat Cat;
        internal IntPtr Key;
        internal Mover Mover;
        internal StateMachine Fsm;
        internal Droppable Droppable;
        internal Embarkee Embarkee;
        internal Transform Transform;
        internal GameObject Object;
        internal FarmCache Farm;
        internal Life Next, Previous;
        internal bool WritingGoal, Returning, Tracking;
        internal float Started, ProgressX, GoalX, Margin;
        internal IntPtr GoalObject;
    }

    private static readonly Dictionary<IntPtr, Life> Lives = new();
    private static readonly Dictionary<IntPtr, Life> ByMover = new();
#if MONO
    private static readonly Dictionary<Mover, Life> ByMoverRef = new(MonoRefEqualityComparer<Mover>.Instance);
#endif
    private static readonly Dictionary<IntPtr, FarmCache> Farms = new();
    private static HarmonyLib.Harmony _goalHarmony;
    private static int _inGoalHook;
    private static Life _first;
    private static float _nextContextProbe;

    internal static void Enabled(Cat cat, bool originalRan)
    {
        Disabled(cat);
        if (!originalRan || !IsLive(cat)) return;
        var life = new Life { Cat = cat, Key = cat.Pointer };
        Lives.Add(life.Key, life);
        life.Next = _first;
        if (_first != null) _first.Previous = life;
        _first = life;
        // Save application and FastSpawn's caller can bind a farm after OnEnable.
        // Until then the mover is absent from ByMover and never pays the farm checks.
        Bound(cat);
    }

    internal static void Disabled(Cat cat)
    {
        if (ReferenceEquals(cat, null) || !Lives.Remove(cat.Pointer, out Life life)) return;
        if (life.Previous == null) _first = life.Next;
        else life.Previous.Next = life.Next;
        if (life.Next != null) life.Next.Previous = life.Previous;
        // Leave Next intact for a traversal that entered before this callback.
        life.Previous = null;
        Unbind(life);
    }

    internal static void Bound(Cat cat)
    {
        try
        {
            if (!ReferenceEquals(cat, null) && Lives.TryGetValue(cat.Pointer, out var life)) ReadBinding(life);
        }
        catch (Exception) { /* OnEnable and save completion cannot fail on a transitioning farm. */ }
    }

    private static IntPtr Pointer(UnityEngine.Object obj) => obj?.Pointer ?? IntPtr.Zero;
    private static bool Owns(Life life) => Lives.TryGetValue(life.Key, out var current) && current == life;

    private static void Unbind(Life life)
    {
        var mover = Pointer(life.Mover);
        if (ByMover.TryGetValue(mover, out var current) && current == life)
        {
            ByMover.Remove(mover);
#if MONO
            ByMoverRef.Remove(life.Mover);
#endif
        }
        if (life.Farm != null && --life.Farm.Users == 0) Farms.Remove(life.Farm.Farm.Pointer);
        life.Farm = null;
        life.Mover = null;
        life.Fsm = null;
        life.Transform = null;
        life.Object = null;
        life.Droppable = null;
        life.Embarkee = null;
        life.Tracking = life.Returning = false;
        if (ByMover.Count == 0 && _inGoalHook == 0) UninstallGoalHooks();
    }

    private static bool ReadBinding(Life life)
    {
        var cat = life.Cat;
        if (!IsLive(cat)) { if (Owns(life)) Disabled(cat); return false; }
        var farm = IsDomestic(cat) ? cat.farmHouse : null;
#if MONO
        if (life.Farm != null && ReferenceEquals(life.Farm.Farm, farm) && IsLive(farm)) return true;
#else
        if (life.Farm != null && life.Farm.Farm.Pointer == Pointer(farm) && IsLive(farm)) return true;
#endif
        Unbind(life);
        if (!IsLive(farm) || !IsLive(cat.mover) || cat.fsm == null
            || !PatchWorld_FarmCats.IsSupportedBiome(BiomeIndex(), BiomeHolder.GreeceBiomeIndex)) return false;

        life.Object = cat.gameObject;
        life.Transform = cat.transform;
        life.Droppable = cat.GetComponent<Droppable>();
        life.Embarkee = cat.GetComponent<Embarkee>();
        if (!IsLive(life.Droppable)) return false;
        life.Mover = cat.mover;
        life.Fsm = cat.fsm;
        try { life.Margin = Margin(life.Object); }
        catch (Exception) { life.Margin = Mover.PositionEpsilon; }
        if (!Farms.TryGetValue(farm.Pointer, out var cache))
            Farms.Add(farm.Pointer, cache = new FarmCache { Farm = farm, Transform = farm.transform, Object = farm.gameObject });
        cache.Users++;
        life.Farm = cache;
        IntPtr moverKey = life.Mover.Pointer;
#if MONO
        if (ByMover.TryGetValue(moverKey, out var previous)) ByMoverRef.Remove(previous.Mover);
        ByMoverRef[life.Mover] = life;
#endif
        ByMover[moverKey] = life;
        InstallGoalHooks();
        return true;
    }

    private static void InstallGoalHooks()
    {
        if (_goalHarmony != null) return;
        var harmony = new HarmonyLib.Harmony("OhMyMods.FarmCatGoals");
        try
        {
            harmony.Patch(typeof(Mover).GetMethod(nameof(Mover.SetGoal), new[] { typeof(float), typeof(float) }),
                prefix: new HarmonyMethod(typeof(Mover_PositionGoal_FarmCat_Patch), nameof(Mover_PositionGoal_FarmCat_Patch.Prefix)));
            harmony.Patch(typeof(Mover).GetMethod(nameof(Mover.SetGoal),
                    new[] { typeof(GameObject), typeof(float), typeof(float), typeof(Mover.OffsetMode) }),
                prefix: new HarmonyMethod(typeof(Mover_ObjectGoal_FarmCat_Patch), nameof(Mover_ObjectGoal_FarmCat_Patch.Prefix)));
            _goalHarmony = harmony;
        }
        catch (Exception e)
        {
            try { harmony.UnpatchSelf(); }
            catch (Exception) { }
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[FarmCats] goal hooks: " + e);
        }
    }

    private static void UninstallGoalHooks()
    {
        var harmony = _goalHarmony;
        if (harmony == null) return;
        _goalHarmony = null;
        try { harmony.UnpatchSelf(); }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[FarmCats] goal unhook: " + e);
        }
    }

    private static bool CanPatrol(bool frame = false)
    {
#if BIE && IL2CPP && !ANDROID
        if (frame && FrameWorldContext.Frame >= 0)
            return ModConfig.Enabled?.Value == true && FrameWorldContext.TimeScale is > 0f and < float.PositiveInfinity
                && !FrameWorldContext.IsOnline && FrameWorldContext.HasWorldAuth && !FrameWorldContext.IsSavingGame
                && ReferenceEquals(IslandSaveData.CurrentlySavingIsland, null);
#endif
        return ModConfig.Enabled?.Value == true && TimeScale() is > 0f and < float.PositiveInfinity
            && !IsOnline() && HasWorldAuth() && !IsSavingGame() && IslandSaveData.CurrentlySavingIsland == null;
    }

    private static bool Context(out Kingdom kingdom, out Transform layer, out int scene, bool frame = false)
    {
        kingdom = null; layer = null; scene = 0;
#if BIE && IL2CPP && !ANDROID
        if (frame && FrameWorldContext.Frame >= 0)
        {
            if (FrameWorldContext.State != Game.State.Playing
                || !PatchWorld_FarmCats.IsSupportedBiome(FrameWorldContext.Biome, BiomeHolder.GreeceBiomeIndex)) return false;
            kingdom = FrameWorldContext.Kingdom;
            layer = FrameWorldContext.Layer;
            if (!IsLive(kingdom) || !IsLive(layer)) return false;
            scene = FrameWorldContext.SceneHandle(layer);
            return true;
        }
#endif
        var managers = ManagersInst();
        var game = managers?.game;
        if (!IsLive(game) || GameState(game) != Game.State.Playing
            || !PatchWorld_FarmCats.IsSupportedBiome(BiomeIndex(), BiomeHolder.GreeceBiomeIndex)) return false;
        kingdom = managers.kingdom;
        layer = managers.world?.gameLayer;
        if (!IsLive(kingdom) || !IsLive(layer)) return false;
#if IL2CPP
        scene = ComponentSceneHandle(layer);
#else
        scene = SceneHandle(layer.gameObject);
#endif
        return true;
    }

    internal static void Tick()
    {
        if (ByMover.Count == 0 && _goalHarmony != null && _inGoalHook == 0) UninstallGoalHooks();
        if (Lives.Count == 0) return;
#if BIE && IL2CPP && !ANDROID
        float now = FrameWorldContext.TimeNow;
#else
        float now = TimeNow();
#endif
        if (now < _nextContextProbe) return;
        try
        {
            if (CanPatrol(frame: true) && Context(out var kingdom, out var layer, out int scene, frame: true))
            {
                // Recovery calls native code that can remove or reactivate a Cat.
                // Iterate over enable lives without invalidating an enumerator or allocating a snapshot.
                for (var life = _first; life != null;)
                {
                    var next = life.Next;
                    if (Owns(life)) InspectSafe(life, kingdom, layer, scene, now);
                    life = next;
                }
                return;
            }
        }
        catch (Exception) { /* A transitioning world is not a valid movement scope. */ }
        _nextContextProbe = now + RegionInterval;
        foreach (var life in Lives.Values) life.Tracking = false;
    }

    internal static void Updated(Cat cat, bool originalRan)
    {
        if (ByMover.Count == 0 && _goalHarmony != null && _inGoalHook == 0) UninstallGoalHooks();
        if (ReferenceEquals(cat, null) || !Lives.TryGetValue(cat.Pointer, out var life)) return;
        try
        {
            if (originalRan && CanPatrol() && Context(out var kingdom, out var layer, out int scene))
            {
                InspectSafe(life, kingdom, layer, scene, TimeNow());
                return;
            }
        }
        catch (Exception) { }
        life.Tracking = false;
    }

    private static bool InWorld(GameObject obj, Transform transform, Transform layer, int scene)
        => IsLive(obj) && IsLive(transform) && ActiveInHierarchy(obj) && SceneHandle(obj) == scene
#if IL2CPP
            && TransformIsChildOf(transform, layer);
#else
            && transform.IsChildOf(layer);
#endif

    private static float Margin(GameObject obj)
    {
        var collider = obj.scene.IsValid() ? obj.GetComponent<Collider2D>() : null;
        float extent = IsLive(collider) ? collider.bounds.extents.x : 0f;
        return float.IsFinite(extent) && extent > 0f ? extent + Mover.PositionEpsilon : Mover.PositionEpsilon;
    }

    private static void ReadWalls(Kingdom kingdom, FarmCache cache)
    {
        // A border coordinate can still be finite with no physical wall on that side.
        cache.LeftIntact = cache.RightIntact = false;
        try
        {
            var walls = kingdom.intactWall;
            var left = walls?.left;
            var right = walls?.right;
            cache.Left = ReadSide(kingdom, left, Side.Left, out cache.LeftIntact);
            cache.Right = ReadSide(kingdom, right, Side.Right, out cache.RightIntact);
        }
        catch (Exception) { /* A missing wall table never erases the local range. */ }
    }

    private static float ReadSide(Kingdom kingdom, GameObject wall, Side side, out bool intact)
    {
        intact = false;
        try
        {
            if (IsLive(wall) && ActiveInHierarchy(wall))
            {
                float x = BorderSideIntact(kingdom, side);
                intact = float.IsFinite(x);
                return x;
            }
        }
        catch (Exception) { }
        return float.NaN;
    }

    private static Region Project(FarmCache cache, float margin)
    {
        float home = cache.Home.x, min = cache.LocalMin, max = cache.LocalMax;
        float left = cache.Left + margin, right = cache.Right - margin;
        // Clip each wall only if that side leaves the farmhouse itself reachable.
        // No wall, crossed walls and farms built outside still retain local space.
        bool leftProtects = cache.LeftIntact && float.IsFinite(left) && left <= home;
        bool rightProtects = cache.RightIntact && float.IsFinite(right) && right >= home;
        if (leftProtects) min = Math.Max(min, left);
        if (rightProtects) max = Math.Min(max, right);
        bool enclosed = cache.LeftIntact && cache.RightIntact && home > cache.Left && home < cache.Right;
        return new(min, max, cache.Home, enclosed);
    }

    private static bool TryRegion(Life life, Kingdom kingdom, Transform layer, int scene, float now, out Region region)
    {
        region = default;
        var cache = life.Farm;
#if MONO
        var layerKey = layer;
#else
        var layerKey = layer.Pointer;
#endif
        if (cache.Layer != layerKey || cache.Scene != scene
            || now >= cache.Until || now < cache.Until - RegionInterval)
        {
            cache.Layer = layerKey;
            cache.Scene = scene;
            cache.Until = now + RegionInterval;
            cache.Valid = false;
            if (!InWorld(cache.Object, cache.Transform, layer, scene)) return false;
            cache.Home = Position(cache.Transform);
            if (!float.IsFinite(cache.Home.x) || !float.IsFinite(cache.Home.y)) return false;
            cache.LocalMin = cache.Home.x - 4f;
            cache.LocalMax = cache.Home.x + 4f;
            ReadWalls(kingdom, cache);
            var plots = cache.Farm.farmlands;
            for (int i = 0; plots != null && i < plots.Count; i++)
            {
                var plot = plots[i];
#if MONO
                if (!IsLive(plot) || !ReferenceEquals(plot.farmhouse, cache.Farm)) continue;
#else
                if (!IsLive(plot) || Pointer(plot.farmhouse) != cache.Farm.Pointer) continue;
#endif
                try
                {
                    if (!InWorld(plot.gameObject, plot.transform, layer, scene)) continue;
                    var gaps = plot.GetComponent<GAPS>();
                    if (!IsLive(gaps)) continue;
                    var bounds = gaps.GetRegion(); // world space; no second translation
                    if (float.IsFinite(bounds.xMin) && float.IsFinite(bounds.xMax) && bounds.xMin < bounds.xMax)
                    {
                        cache.LocalMin = Math.Min(cache.LocalMin, bounds.xMin);
                        cache.LocalMax = Math.Max(cache.LocalMax, bounds.xMax);
                    }
                }
                catch (Exception) { /* One unreadable plot cannot erase the farmhouse's local range. */ }
            }
            cache.Valid = true;
        }
        if (!cache.Valid) return false;
        region = Project(cache, life.Margin);
        return true;
    }

    internal static bool TryBirth(Farmhouse farm, Cat prefab, Transform layer, float candidate, out float x)
    {
        x = candidate;
        try
        {
            if (!float.IsFinite(x) || !CanPatrol() || !Context(out var kingdom, out var current, out int scene)
                || layer?.Pointer != current.Pointer || !IsLive(farm) || !IsLive(prefab)
                || !InWorld(farm.gameObject, farm.transform, layer, scene)) return false;
            var home = Position(farm.transform);
            if (!float.IsFinite(home.x) || !float.IsFinite(home.y)) return false;
            var cache = new FarmCache { Home = home, LocalMin = home.x - 4f, LocalMax = home.x + 4f };
            ReadWalls(kingdom, cache);
            x = Project(cache, Margin(prefab.gameObject)).Clamp(x);
            return true;
        }
        catch (Exception) { return false; }
    }

    private static bool CanControl(Life life, out int state)
    {
        var fsm = life.Fsm;
        state = KnightState(fsm);
        return state is FarmState or FleeState && fsm._shouldRunCallbacks && !fsm._executeQueuedState
#if MONO
            && ReferenceEquals(fsm._owner, life.Cat)
#else
            && fsm._owner?.Pointer == life.Key
#endif
            && BehaviourEnabled(life.Cat) && BehaviourEnabled(life.Mover)
            && !IsLive(life.Cat.followingPlayer) && !DroppablePickedUp(life.Droppable)
            && (!IsLive(life.Embarkee) || (!EmbarkeeIsEmbarked(life.Embarkee) && !IsLive(life.Embarkee.EmbarkableTarget)));
    }

    private static bool ForGoal(Life life, float now, out Region region, out int state)
    {
        region = default;
        state = default;
        return ReadBinding(life) && CanControl(life, out state) && CanPatrol()
            && Context(out var kingdom, out var layer, out int scene)
            && InWorld(life.Object, life.Transform, layer, scene)
            && TryRegion(life, kingdom, layer, scene, now, out region);
    }

    internal static bool PositionGoal(Mover __instance, ref float __0)
    {
#if MONO
        if (ByMoverRef.Count == 0 || __instance is null || !ByMoverRef.TryGetValue(__instance, out Life life)) return true;
#else
        if (ByMover.Count == 0 || ReferenceEquals(__instance, null) || !ByMover.TryGetValue(__instance.Pointer, out Life life)) return true;
#endif
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.MoverSet);
#endif
        if (life.WritingGoal || !float.IsFinite(__0)) return true;
        _inGoalHook++;
        try
        {
            if (ForGoal(life, TimeNow(), out var region, out int state))
                __0 = life.Returning || (state == FleeState && region.HasIntactEnclosure)
                    ? region.Home.x : region.Clamp(__0);
        }
        catch (Exception) { }
        finally { _inGoalHook--; }
        return true;
    }

    private static bool LegalObject(Region region, int scene, GameObject target, float x, float offset,
        Mover.OffsetMode mode, out float destination)
    {
        destination = x;
        if (!IsLive(target) || !ActiveInHierarchy(target) || SceneHandle(target) != scene) return false;
        float targetX = GameObjectPosition(target).x;
        if (!region.Contains(targetX)) return false;
        destination = mode switch
        {
            Mover.OffsetMode.Distance when offset >= 0f => Math.Clamp(x, targetX - offset, targetX + offset),
            Mover.OffsetMode.Formation => targetX + offset * LocalScale(target.transform).x,
            Mover.OffsetMode.Strict => targetX + offset,
            _ => targetX
        };
        return region.Contains(destination);
    }

    internal static bool ObjectGoal(Mover __instance, GameObject __0, float __1, float __2,
        Mover.OffsetMode __3, ref Wait __result)
    {
#if MONO
        if (ByMoverRef.Count == 0 || __instance is null || !ByMoverRef.TryGetValue(__instance, out Life life)) return true;
#else
        if (ByMover.Count == 0 || ReferenceEquals(__instance, null) || !ByMover.TryGetValue(__instance.Pointer, out Life life)) return true;
#endif
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.MoverSet);
#endif
        if (life.WritingGoal) return true;
        Region region;
        float now;
        _inGoalHook++;
        try
        {
            try
            {
                now = TimeNow();
                if (!ForGoal(life, now, out region, out int state)
                    || (!life.Returning && state == FarmState
                        && LegalObject(region, life.Farm.Scene, __0, Position(life.Transform).x, __2, __3, out _))) return true;
            }
            catch (Exception) { return true; }

            // Never install an out-of-range object goal, even if cancellation fails.
            // Supply a native Wait, not a null/custom IEnumerator, to the running Cat iterator.
            try
            {
                if (Restart(life, region, now, Mover.GoalMode.Object, null, requireSameGoal: false))
                    __result = SendHome(life, region);
            }
            catch (Exception) { }
            return false;
        }
        finally { _inGoalHook--; }
    }

    internal static bool ShouldFlee(Cat __instance, ref bool __result)
    {
        if (ReferenceEquals(__instance, null) || !Lives.TryGetValue(__instance.Pointer, out var life)) return true;
        try
        {
            if (ForGoal(life, TimeNow(), out var region, out _) && region.HasIntactEnclosure
                && region.Contains(Position(life.Transform).x))
            {
                __result = false;
                return false;
            }
        }
        catch (Exception) { }
        return true;
    }

    private static void InspectSafe(Life life, Kingdom kingdom, Transform layer, int scene, float now)
    {
        try
        {
            if (life.Returning && life.Fsm._executeQueuedState && life.Fsm._queuedState == FarmState)
            {
                life.Tracking = false;
                return;
            }
            if (ReadBinding(life) && CanControl(life, out int state)
                && InWorld(life.Object, life.Transform, layer, scene)
                && TryRegion(life, kingdom, layer, scene, now, out var region))
            {
                Inspect(life, region, state, now);
                return;
            }
        }
        catch (Exception) { }
        life.Tracking = life.Returning = false;
    }

    private static void Inspect(Life life, Region region, int state, float now)
    {
        var mover = life.Mover;
        float x = Position(life.Transform).x;
        if (!float.IsFinite(x) || mover._pauseTimeout > 0f) { life.Tracking = false; return; }

        bool outside = !region.Contains(x);
        if (life.Returning && !outside && Math.Abs(x - region.Home.x) <= HomeStopDistance)
            life.Returning = false;

        if ((state == FleeState && region.HasIntactEnclosure) || (outside && !life.Returning))
        {
            if (Restart(life, region, now, MoverGoalMode(mover), null, requireSameGoal: false))
                SendHome(life, region);
            return;
        }

        if (!MoverMovingToGoal(mover))
        {
            life.Tracking = false;
            if (life.Returning) SendHome(life, region);
            return;
        }

        var mode = MoverGoalMode(mover);
        float goalX = mover._goalPosition;
        GameObject target = null;
        if (mode == Mover.GoalMode.Object)
        {
            target = mover._goalObject;
            var coin = life.Cat.playCoin;
            if (!LegalObject(region, life.Farm.Scene, target, x, mover._goalOffset, mover._goalOffsetMode, out goalX)
                || (IsLive(coin) && Pointer(coin.gameObject) == Pointer(target)
                    && (DroppablePickedUp(coin) || !BehaviourActiveAndEnabled(coin))))
            {
                if (Restart(life, region, now, mode, target)) SendHome(life, region);
                return;
            }
        }
        else if (mode != Mover.GoalMode.Position) { life.Tracking = false; return; }
        else if (!region.Contains(goalX))
        {
            // Only pre-existing goals or a change in cached geometry reach this path.
            mover.SetGoal(region.Clamp(goalX), mover._goalSpeed);
            life.Tracking = false;
            return;
        }

        if (Math.Abs(goalX - x) <= Mover.PositionEpsilon) { life.Tracking = false; return; }
        IntPtr goalObject = Pointer(target);
        if (!life.Tracking || goalObject != life.GoalObject || (goalObject == IntPtr.Zero && goalX != life.GoalX)
            || now < life.Started || Math.Abs(x - life.ProgressX) >= Progress)
        {
            life.Tracking = true;
            life.Started = now;
            life.ProgressX = x;
            life.GoalX = goalX;
            life.GoalObject = goalObject;
            return;
        }

        if (now - life.Started < StallTime) return;
        bool wasReturning = life.Returning;
        if (!Restart(life, region, now, mode, target, positionGoal: goalX)) return;
        if (wasReturning)
        {
            // The return path itself is blocked. Use the same ground-relative anchor as
            // farm births, on the farmhouse side of the seam, only while we still own recovery.
            var position = region.Home;
            position.y += BirthHeight;
            if (CanFinishRecovery(life, queued: true))
            {
#if IL2CPP
                var ground = World.GroundCollider;
                if (IsLive(ground) && BehaviourEnabled(ground))
                {
                    var bounds = ground.bounds;
                    if (position.x >= bounds.min.x && position.x <= bounds.max.x && float.IsFinite(bounds.max.y))
                        position.y = Math.Max(position.y, bounds.max.y + BirthHeight);
                }
#endif
                var body = mover.rigidbody;
                if (IsLive(body))
                {
                    body.velocity = Vector2.zero;
                    body.position = new Vector2(position.x, position.y);
                }
                TransformSetPosition(life.Transform, position);
            }
            life.Returning = false;
        }
        else if (Math.Abs(x - region.Home.x) > HomeStopDistance)
            SendHome(life, region);
    }

    private static Wait SendHome(Life life, Region region)
    {
        life.WritingGoal = true;
        try { return life.Mover.SetGoal(region.Home.x, ReturnSpeed); }
        finally { life.WritingGoal = false; }
    }

    private static bool CanFinishRecovery(Life life, bool queued = false)
    {
        if (!Owns(life) || !CanPatrol() || !Context(out _, out var layer, out int scene)
            || Pointer(life.Cat.farmHouse) != life.Farm?.Farm.Pointer || !IsDomestic(life.Cat)
            || !InWorld(life.Object, life.Transform, layer, scene)) return false;
        if (!queued) return CanControl(life, out _);
        return life.Fsm._executeQueuedState && life.Fsm._queuedState == FarmState
            && !IsLive(life.Cat.followingPlayer) && !DroppablePickedUp(life.Droppable)
            && KnightState(life.Fsm) is FarmState or FleeState
            && (!IsLive(life.Embarkee) || (!EmbarkeeIsEmbarked(life.Embarkee) && !IsLive(life.Embarkee.EmbarkableTarget)));
    }

    private static bool Restart(Life life, Region region, float now, Mover.GoalMode mode,
        GameObject target, bool requireSameGoal = true, float positionGoal = 0f)
    {
        life.Tracking = false;
        if (!CanFinishRecovery(life)) return false;
        var cat = life.Cat;
        var coin = cat.playCoin;
        try
        {
            if (IsLive(coin)) cat.ResetPlayCoin();
        }
        catch (Exception) { /* The old coin can disappear before its native unsubscribe. */ }
        if (!CanFinishRecovery(life)) return false;
        if (requireSameGoal && (MoverGoalMode(life.Mover) != mode
            || (mode == Mover.GoalMode.Object && Pointer(life.Mover._goalObject) != Pointer(target))
            || (mode == Mover.GoalMode.Position && life.Mover._goalPosition != positionGoal))) return false;
        // A stale reference must not send the next native state change through
        // the same failed cleanup. Do not overwrite a callback's new coin.
        if (!ReferenceEquals(coin, null) && Pointer(cat.playCoin) == Pointer(coin)) cat.playCoin = null;
        cat.playingWithCoin = false; // Do not call the animation event, which can throw the coin outward.
        float until = now + RetryActivityAfter;
        if (!(cat.nextPlayWithCoinTime >= until)) cat.nextPlayWithCoinTime = until;
        if (!(cat.nextCatchMouseTime >= until)) cat.nextCatchMouseTime = until;

        // Queue before Stop: otherwise Cat can consume the old Wait as a successful catch.
        life.Fsm.GoToState(FarmState);
        if (!CanFinishRecovery(life, queued: true)) return false;
        life.Mover.Stop();
        if (!CanFinishRecovery(life, queued: true)) return false;
        life.Returning = Math.Abs(Position(life.Transform).x - region.Home.x) > HomeStopDistance;
        return true;
    }

#if IL2CPP
    private static bool IsDomestic(Cat o) => o._domesticated_k__BackingField;
#else
    private static bool IsDomestic(Cat o) => o.domesticated;
    private static Managers ManagersInst() => Managers.Inst;
    private static float TimeNow() => Time.time;
    private static float TimeScale() => Time.timeScale;
    private static int BiomeIndex() => BiomeHolder.Inst?.BiomeIndex ?? -1;
    private static bool IsOnline() => NetworkBigBoss.IsOnline;
    private static bool HasWorldAuth() => NetworkBigBoss.HasWorldAuth;
    private static bool IsSavingGame() => IslandSaveData.isSavingGame;
    private static bool IsLive(UnityEngine.Object o) => o != null;
    private static bool ActiveInHierarchy(GameObject o) => o.activeInHierarchy;
    private static int SceneHandle(GameObject o) => o.scene.handle;
    private static Game.State GameState(Game game) => game.state;
    private static float BorderSideIntact(Kingdom k, Side side) => k.GetBorderSideIntact(side);
    private static Vector3 Position(Transform t) => t.position;
    private static Vector3 GameObjectPosition(GameObject o) => o.transform.position;
    private static Vector3 LocalScale(Transform t) => t.localScale;
    private static void TransformSetPosition(Transform t, Vector3 p) => t.position = p;
    private static bool BehaviourEnabled(Component o) => o is Behaviour behaviour && behaviour.enabled;
    private static bool BehaviourActiveAndEnabled(Component o) => o is Behaviour behaviour && behaviour.isActiveAndEnabled;
    private static bool DroppablePickedUp(Droppable o) => o.pickedUp;
    private static bool MoverMovingToGoal(Mover mover) => mover.movingToGoal;
    private static Mover.GoalMode MoverGoalMode(Mover mover) => mover.goalMode;
    private static int KnightState(StateMachine state) => state.Current;
    private static bool EmbarkeeIsEmbarked(Embarkee e) => e.IsEmbarked;
#endif
}

internal static class Mover_PositionGoal_FarmCat_Patch
{
    [HarmonyPrefix] internal static bool Prefix(Mover __instance, ref float __0)
        => FarmCatMovement.PositionGoal(__instance, ref __0);
}

internal static class Mover_ObjectGoal_FarmCat_Patch
{
    [HarmonyPrefix] internal static bool Prefix(Mover __instance, GameObject __0, float __1, float __2,
        Mover.OffsetMode __3, ref Wait __result)
        => FarmCatMovement.ObjectGoal(__instance, __0, __1, __2, __3, ref __result);
}

[HarmonyPatch(typeof(Cat), nameof(Cat.ShouldFlee))]
internal static class Cat_ShouldFlee_FarmCat_Patch
{
    [HarmonyPrefix] internal static bool Prefix(Cat __instance, ref bool __result)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.OtherUpd);
#endif
        return FarmCatMovement.ShouldFlee(__instance, ref __result);
    }
}

#if IL2CPP || MONO
#if MONO
[HarmonyPatch]
#else
[HarmonyPatch(typeof(Cat), nameof(Cat.Persistent_IBehaviour_ApplyData))]
#endif
internal static class Cat_ApplyData_FarmMovement_Patch
{
#if MONO
    private static System.Reflection.MethodBase TargetMethod()
        => MonoStateMachineHelper.ResolveExplicitInterfaceMethod(typeof(Cat), typeof(Persistent.IBehaviour), "ApplyData");
#endif
    [HarmonyPostfix] internal static void Postfix(Cat __instance) => FarmCatMovement.Bound(__instance);
}
#endif

[HarmonyPatch(typeof(Cat), nameof(Cat.OnEnable))]
internal static class Cat_OnEnable_FarmMovement_Patch
{
    [HarmonyPostfix] internal static void Postfix(Cat __instance, bool __runOriginal)
        => FarmCatMovement.Enabled(__instance, __runOriginal);
}
[HarmonyPatch(typeof(Cat), nameof(Cat.OnDisable))]
internal static class Cat_OnDisable_FarmMovement_Patch
{
    [HarmonyPrefix] internal static void Prefix(Cat __instance) => FarmCatMovement.Disabled(__instance);
}
#if !IL2CPP || ANDROID
[HarmonyPatch(typeof(Cat), nameof(Cat.Update))]
#endif
internal static class Cat_Update_FarmMovement_Patch
{
#if !IL2CPP || ANDROID
    [HarmonyPostfix]
#endif
    internal static void Postfix(Cat __instance, bool __runOriginal)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.OtherUpd);
#endif
        FarmCatMovement.Updated(__instance, __runOriginal);
    }
}
