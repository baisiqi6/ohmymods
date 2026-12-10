using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
#if IL2CPP
using static KingdomEnhancedMod.Il2CppFastRead;
#endif

namespace KingdomEnhancedMod;

/// <summary>Bounded farm activity patrol. Native Cat still owns its movement and activity selection.</summary>
internal static class FarmCatMovement
{
    private const int FarmState = (int)Cat.State.FarmCating;
    private const float CheckInterval = 0.5f;
    private readonly record struct Goal(Mover.GoalMode Mode, IntPtr Object, float Target, float Speed,
        float Offset, Mover.OffsetMode OffsetMode);
    private sealed class Life
    {
        internal Cat Cat;
        internal Farmhouse Farm;
        internal Mover Mover;
        internal StateMachine Fsm;
        internal Droppable Droppable;
        internal Embarkee Embarkee;
        internal Transform Transform, FarmTransform;
        internal GameObject Object, FarmObject;
        internal readonly List<(IntPtr Plot, GAPS Gaps)> Plots = new();
        internal IntPtr Layer;
        internal Goal Goal;
        internal float Margin, NextCheck, NextRecovery, Started, LastX, Travel;
        internal bool Tracking, RecoveryFault;
    }
    private sealed class FarmCache
    {
        internal float Until;
        internal IntPtr Layer;
        internal int Scene;
        internal readonly List<(float Min, float Max)> Regions = new();
    }

    private static readonly Dictionary<IntPtr, Life> Lives = new();
    private static readonly Dictionary<IntPtr, FarmCache> Farms = new();
    private static int _slot;

    internal static void Enabled(Cat cat, bool originalRan)
    {
        if (!originalRan) { Disabled(cat); return; }
        if (IsLive(cat))
            Lives[cat.Pointer] = new Life { Cat = cat, NextCheck = TimeNow() + (uint)_slot++ % 24 * (CheckInterval / 24f) };
    }

    internal static void Disabled(Cat cat) { if (!ReferenceEquals(cat, null)) Lives.Remove(cat.Pointer); }

    private static bool CanPatrol(bool observeFrame = false)
    {
        try
        {
#if BIE && IL2CPP && !ANDROID
            if (observeFrame && FrameWorldContext.Frame >= 0)
                return ModConfig.Enabled?.Value == true && FrameWorldContext.TimeScale is > 0f and < float.PositiveInfinity
                    && !FrameWorldContext.IsOnline && FrameWorldContext.HasWorldAuth && !FrameWorldContext.IsSavingGame
                    && ReferenceEquals(IslandSaveData.CurrentlySavingIsland, null);
#endif
            return ModConfig.Enabled?.Value == true && TimeScale() is > 0f and < float.PositiveInfinity
                && !IsOnline() && HasWorldAuth() && !IsSavingGame() && IslandSaveData.CurrentlySavingIsland == null;
        }
        catch (Exception) { return false; }
    }

    private static bool Context(out Kingdom kingdom, out Transform layer, out int scene, bool observeFrame = false)
    {
        kingdom = null; layer = null; scene = 0;
        try
        {
#if BIE && IL2CPP && !ANDROID
            if (observeFrame && FrameWorldContext.Frame >= 0)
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
#if IL2CPP
            var managers = ManagersInst();
#else
            var managers = Managers.Inst;
#endif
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
        catch (Exception) { return false; }
    }

#if !ANDROID
    private static float _nextContextProbe;

    internal static void Tick()
    {
        if (Lives.Count == 0) return;
#if BIE && IL2CPP
        float now = FrameWorldContext.TimeNow;
#else
        float now = TimeNow();
#endif
        if (now < _nextContextProbe) return;
        if (!CanPatrol(observeFrame: true)) { ResetTracking(); return; }

        Life first = null, second = null;
        foreach (Life life in Lives.Values)
        {
            if (now < life.NextCheck) continue;
            if (first == null || life.NextCheck < first.NextCheck) { second = first; first = life; }
            else if (second == null || life.NextCheck < second.NextCheck) second = life;
        }
        if (first == null) return;
        if (!Context(out var kingdom, out var layer, out int scene, observeFrame: true))
        {
            _nextContextProbe = now + CheckInterval; ResetTracking(); return;
        }
        Check(first);
        if (second != null && Owns(second)) Check(second);

        void Check(Life life)
        {
            Schedule(life, now);
            Inspect(life, kingdom, layer, scene, now);
        }
    }

    private static void ResetTracking()
    {
        foreach (Life life in Lives.Values) life.Tracking = false;
    }
#endif

    internal static void Updated(Cat cat, bool originalRan)
    {
        if (ReferenceEquals(cat, null) || !Lives.TryGetValue(cat.Pointer, out Life life)) return;
        if (!originalRan || !CanPatrol()) { life.Tracking = false; return; }
        float now = TimeNow();
#if IL2CPP
        if (now < life.NextCheck) return;
        Schedule(life, now);
#endif
        if (Context(out var kingdom, out var layer, out int scene)) Inspect(life, kingdom, layer, scene, now);
        else life.Tracking = false;
    }

    private static void Schedule(Life life, float now)
        => life.NextCheck = Math.Max(life.NextCheck + CheckInterval, now + CheckInterval / 2f);

    private static IntPtr Pointer(UnityEngine.Object obj) => obj?.Pointer ?? IntPtr.Zero;
    private static bool Owns(Life life) => Lives.TryGetValue(life.Cat.Pointer, out var current) && current == life;

    private static bool Bind(Life life, Farmhouse farm)
    {
        if (Pointer(life.Farm) == farm.Pointer) return IsLive(life.Mover) && IsLive(life.Droppable);
        var cat = life.Cat;
        life.Farm = null; life.RecoveryFault = false; life.Plots.Clear();
        life.Object = cat.gameObject; life.Transform = cat.transform;
        life.Mover = cat.mover; life.Fsm = cat.fsm;
        if (!IsLive(life.Mover) || life.Fsm == null) return false;
        life.Margin = Margin(life.Object);
        life.Droppable = cat.GetComponent<Droppable>();
        life.Embarkee = cat.GetComponent<Embarkee>();
        life.FarmObject = farm.gameObject; life.FarmTransform = farm.transform;
        life.Farm = farm;
        return IsLive(life.Droppable);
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
        // Resource prefabs have no world-space bounds.
        var collider = obj.scene.IsValid() ? obj.GetComponent<Collider2D>() : null;
        float extent = IsLive(collider) ? collider.bounds.extents.x : 0f;
        return extent >= 0f && Mover.PositionEpsilon > 0f ? extent + Mover.PositionEpsilon : float.NaN;
    }

    private static bool Borders(Kingdom kingdom, float margin, out float left, out float right)
    {
        left = BorderSideIntact(kingdom, Side.Left) + margin;
        right = BorderSideIntact(kingdom, Side.Right) - margin;
        return float.IsFinite(left) && float.IsFinite(right) && left <= right;
    }

    private static bool Project(Life life, Transform layer, int scene, float now, float left, float right,
        float x, float target, out float point, out bool targetInside)
    {
        point = x; targetInside = false;
        IntPtr farmPtr = life.Farm.Pointer;
        if (!Farms.TryGetValue(farmPtr, out FarmCache cache))
        {
            if (Farms.Count >= 256) Farms.Clear();
            Farms[farmPtr] = cache = new FarmCache();
        }
#if IL2CPP
        bool refresh = cache.Regions.Count == 0 || cache.Layer != layer.Pointer || cache.Scene != scene || now >= cache.Until;
#else
        bool refresh = true;
#endif
        if (refresh)
        {
            cache.Regions.Clear();
            cache.Until = 0f;
            float home = Position(life.FarmTransform).x;
            var plots = life.Farm.farmlands;
            if (!float.IsFinite(home) || plots == null) return false;
            cache.Regions.Add((home - 4f, home + 4f));
            int count = plots.Count;
            for (int i = 0; i < count; i++)
            {
                var plot = plots[i];
                if (!IsLive(plot) || Pointer(plot.farmhouse) != farmPtr) return false;
                var transform = plot.transform;
                if (!InWorld(plot.gameObject, transform, layer, scene) || !UnitX(transform)) return false;
                if (i == life.Plots.Count) life.Plots.Add(default);
                var cached = life.Plots[i];
                if (cached.Plot != plot.Pointer || !IsLive(cached.Gaps))
                    life.Plots[i] = cached = (plot.Pointer, plot.GetComponent<GAPS>());
                if (!IsLive(cached.Gaps)) return false;
                var region = cached.Gaps.GetRegion();
                float min = region.xMin, max = region.xMax;
                if (!float.IsFinite(min) || !float.IsFinite(max) || min >= max) return false;
                cache.Regions.Add((min, max));
            }
            if (life.Plots.Count > count) life.Plots.RemoveRange(count, life.Plots.Count - count);
            cache.Layer = layer.Pointer;
            cache.Scene = scene;
            cache.Until = now + CheckInterval;
        }

        float best = float.PositiveInfinity;
        for (int i = 0; i < cache.Regions.Count; i++)
        {
            var r = cache.Regions[i];
            float min = Math.Max(r.Min, left), max = Math.Min(r.Max, right);
            if (min > max) continue;
            targetInside |= target >= min && target <= max;
            float candidate = Math.Clamp(x, min, max), distance = Math.Abs(x - candidate);
            if (distance < best) { best = distance; point = candidate; }
        }
        return float.IsFinite(best);
    }

    private static bool UnitX(Transform t) => Math.Abs(Math.Abs(LossyScale(t).x) - 1f) <= 0.000001f;

    internal static bool TryBirth(Farmhouse farm, Cat prefab, Transform layer, float candidate, out float x)
    {
        x = candidate;
        try
        {
            if (!float.IsFinite(candidate) || !CanPatrol() || !Context(out var kingdom, out var current, out int scene)
                || layer?.Pointer != current.Pointer || !IsLive(farm) || !IsLive(prefab)
                || !InWorld(farm.gameObject, farm.transform, layer, scene)
                || !UnitX(farm.transform) || !UnitX(prefab.transform)
                || !Borders(kingdom, Margin(prefab.gameObject), out float left, out float right)) return false;
            float home = Position(farm.transform).x;
            float min = Math.Max(left, home - 4f), max = Math.Min(right, home + 4f);
            if (!float.IsFinite(home) || min > max) return false;
            x = Math.Clamp(candidate, min, max);
            return true;
        }
        catch (Exception) { return false; }
    }

    private static void Inspect(Life life, Kingdom kingdom, Transform layer, int scene, float now)
    {
        bool tracking = life.Tracking;
        life.Tracking = false;
        try
        {
            var cat = life.Cat;
            if (!IsLive(cat)) { Disabled(cat); return; }
            var farm = cat.farmHouse;
            tracking &= Pointer(life.Farm) == Pointer(farm);
#if IL2CPP
            if (!BehaviourEnabled(cat) || !cat.domesticated
#else
            if (!cat.enabled || !cat.domesticated
#endif
                || IsLive(cat.followingPlayer) || !IsLive(farm) || !Bind(life, farm)
                || !InWorld(life.Object, life.Transform, layer, scene) || !InWorld(life.FarmObject, life.FarmTransform, layer, scene)
                || !UnitX(life.Transform) || !UnitX(life.FarmTransform)
#if IL2CPP
                || DroppablePickedUp(life.Droppable)
#else
                || life.Droppable.pickedUp
#endif
                || (IsLive(life.Embarkee) && (EmbarkeeIsEmbarked(life.Embarkee) || IsLive(life.Embarkee.EmbarkableTarget)))) return;
            var mover = life.Mover;
            var fsm = life.Fsm;
            if (KnightState(fsm) != FarmState || fsm._executeQueuedState || !fsm._shouldRunCallbacks
                || fsm._owner?.Pointer != cat.Pointer
#if IL2CPP
                || !BehaviourEnabled(mover)
#else
                || !mover.enabled
#endif
                || mover._pauseTimeout > 0f || !MoverMovingToGoal(mover)) return;

            Goal goal = ReadGoal(mover, out GameObject target);
            float x = Position(life.Transform).x;
            if (!float.IsFinite(x) || !float.IsFinite(goal.Speed) || goal.Speed <= 0f
                || !Borders(kingdom, life.Margin, out float left, out float right)) return;
            float destination, pointToCheck;
            bool invalid = false;
            if (goal.Mode == Mover.GoalMode.Position) pointToCheck = destination = goal.Target;
            else if (goal.Mode == Mover.GoalMode.Object)
            {
                var coin = cat.playCoin;
                var transform = IsLive(target) ? target.transform : null;
                float offset = goal.Offset;
                invalid = !IsLive(coin) || coin.pickedUp
#if IL2CPP
                    || !BehaviourActiveAndEnabled(coin)
#else
                    || !coin.isActiveAndEnabled
#endif
                    || Pointer(coin.gameObject) != goal.Object
                    || !InWorld(target, transform, layer, scene);
                pointToCheck = invalid ? x : Position(transform).x;
                destination = goal.OffsetMode switch
                {
                    Mover.OffsetMode.Distance when offset >= 0f => Math.Clamp(x, pointToCheck - offset, pointToCheck + offset),
                    Mover.OffsetMode.Formation when !invalid => pointToCheck + offset * LocalScale(transform).x,
                    Mover.OffsetMode.Strict => pointToCheck + offset,
                    _ => pointToCheck
                };
            }
            else return;

            if (!invalid)
            {
                if (!float.IsFinite(destination) || !float.IsFinite(pointToCheck)
                    || !Project(life, layer, scene, now, left, right, destination, pointToCheck, out float projected, out bool targetInside)) return;
                if (projected != destination && goal.Mode == Mover.GoalMode.Position)
                {
                    mover.SetGoal(projected, goal.Speed);
                    return;
                }
                invalid = !targetInside || projected != destination;
                if (!invalid && Math.Abs(destination - x) <= Mover.PositionEpsilon) return;
            }

            bool changed = life.Goal != goal || life.Layer != layer.Pointer;
            if (!tracking || changed || now < life.Started || (life.Travel += Math.Abs(x - life.LastX)) >= 0.05f)
            { life.Started = now; life.Travel = 0f; }
            if (changed) life.RecoveryFault = false;
            life.Tracking = true; life.LastX = x; life.Goal = goal; life.Layer = layer.Pointer;
            if ((!invalid && now - life.Started < 4f) || now < life.NextRecovery || life.RecoveryFault) return;

            // Only recovery needs the iterator. Do not interrupt sleeping/animation waits.
            if (!fsm._states.TryGetValue(FarmState, out var state) || state == null || !state.IsRunning
                || state.CoroutineStack == null || state.CoroutineStack.Count != 1) return;
            var routine = state.CoroutineStack.Peek()?.TryCast<Cat._FarmCatRoutine_d__74>();
            if (routine == null || routine.__4__this?.Pointer != cat.Pointer
                || (goal.Mode == Mover.GoalMode.Object ? routine.__1__state != 4 : routine.__1__state is not (1 or 2 or 4 or 8))) return;

            life.NextRecovery = now + 5f;
            life.Tracking = false;
            life.RecoveryFault = true;
            cat.ResetPlayCoin();
            if (!CanFinishRecovery(life, goal)) return;
            cat.OnAnimPlayWithCoin();
            if (!CanFinishRecovery(life, goal)) return;
            if (!(cat.nextPlayWithCoinTime >= life.NextRecovery)) cat.nextPlayWithCoinTime = life.NextRecovery;
            if (!(cat.nextCatchMouseTime >= life.NextRecovery)) cat.nextCatchMouseTime = life.NextRecovery;
            fsm.GoToState(FarmState);
            mover.Stop(); // Next native Update consumes the queue before stepping the old wait.
            life.RecoveryFault = false;
        }
        catch (Exception) { life.Tracking = false; }
    }

    private static Goal ReadGoal(Mover mover, out GameObject target)
    {
        var mode = MoverGoalMode(mover);
        target = mode == Mover.GoalMode.Object ? mover._goalObject : null;
        return mode == Mover.GoalMode.Object
            ? new(mode, Pointer(target), 0f, mover._goalSpeed, mover._goalOffset, mover._goalOffsetMode)
            : new(mode, IntPtr.Zero, mover._goalPosition, mover._goalSpeed, 0f, default);
    }

    private static bool CanFinishRecovery(Life life, Goal goal)
        => Owns(life) && CanPatrol()
#if IL2CPP
            && ManagersInst()?.game?.state == Game.State.Playing
#else
            && Managers.Inst?.game?.state == Game.State.Playing
#endif
            && !life.Fsm._executeQueuedState && KnightState(life.Fsm) == FarmState
            && Pointer(life.Cat.farmHouse) == Pointer(life.Farm)
            && MoverMovingToGoal(life.Mover) && ReadGoal(life.Mover, out _) == goal;

#if !IL2CPP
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
    private static Vector3 LossyScale(Transform t) => t.lossyScale;
    private static Vector3 LocalScale(Transform t) => t.localScale;
    private static bool MoverMovingToGoal(Mover mover) => mover.movingToGoal;
    private static Mover.GoalMode MoverGoalMode(Mover mover) => mover.goalMode;
    private static int KnightState(StateMachine state) => state.Current;
    private static bool EmbarkeeIsEmbarked(Embarkee e) => e.IsEmbarked;
#endif
}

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
        => FarmCatMovement.Updated(__instance, __runOriginal);
}
