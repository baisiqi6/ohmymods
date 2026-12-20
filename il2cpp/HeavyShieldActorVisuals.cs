// Heavy-shield actor presentation only. The career owner must explicitly register a
// carrier life and send stance/action/wear changes. No spawn/promotion/damage hooks,
// scene scans, native Animator writes, or currency/network operations live here.
using System;
using System.Collections.Generic;
#if !HEAVY_SHIELD_VISUALS_CORE_ONLY
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal enum HeavyShieldStance { BackIdle, BackWalk, BackRun, GuardIdle, Advance }
internal enum HeavyShieldAction { None, Equip, Stow, Block, Bash, Break,
    WalkStart, WalkStartAlt, WalkStop, WalkStopAlt, RunStart, RunStop, Relax, RestEnter, Rest, RestExit }
internal enum HeavyShieldWear { Intact, Worn, Critical, Half }

/// <summary>Pure presentation clock using the final art's frame rate and loop metadata.
/// A repeated stance/wear update never resets phase. Leisure never owns native control.</summary>
internal sealed class HeavyShieldPoseMachine
{
    internal const float QuietDelay = 3f;
    internal const float RestDuration = 8f;
    private float _quietElapsed;
    private bool _quietAllowed, _alternateWalk;
    private static bool _loggedFrameRate;
    internal HeavyShieldStance Stance { get; private set; } = HeavyShieldStance.BackIdle;
    internal HeavyShieldWear Wear { get; private set; } = HeavyShieldWear.Intact;
    internal HeavyShieldAction Action { get; private set; }
    internal float Elapsed { get; private set; }
    internal HeavyShieldGaitClock Gait { get; } = new HeavyShieldGaitClock();

    internal static bool IsMovingStance(HeavyShieldStance stance)
        => stance == HeavyShieldStance.BackWalk || stance == HeavyShieldStance.BackRun
            || stance == HeavyShieldStance.Advance;

    private static double StrideWorld(HeavyShieldStance stance) => stance switch
    {
        HeavyShieldStance.BackWalk => HeavyShieldGaitClock.BackWalkStrideWorld,
        HeavyShieldStance.BackRun => HeavyShieldGaitClock.BackRunStrideWorld,
        HeavyShieldStance.Advance => HeavyShieldGaitClock.AdvanceStrideWorld,
        _ => 0d
    };

    internal void SetStance(HeavyShieldStance stance)
    {
        if ((uint)stance > (uint)HeavyShieldStance.Advance || Stance == stance) return;
        if (!IsMovingStance(Stance) || !IsMovingStance(stance)) Gait.ResetPhase();
        Stance = stance;
        if (Action == HeavyShieldAction.None) Elapsed = 0f;
    }

    internal void SetWear(HeavyShieldWear wear)
    {
        if ((uint)wear <= (uint)HeavyShieldWear.Half) Wear = wear;
    }

    internal static bool IsPresentationAction(HeavyShieldAction action)
        => action == HeavyShieldAction.None || action >= HeavyShieldAction.WalkStart && action <= HeavyShieldAction.RestExit;

    private static bool IsLeisureAction(HeavyShieldAction action)
        => action == HeavyShieldAction.Relax || action == HeavyShieldAction.RestEnter
            || action == HeavyShieldAction.Rest || action == HeavyShieldAction.RestExit;

    internal void InterruptLeisure()
    {
        _quietElapsed = 0f; _quietAllowed = false;
        if (IsLeisureAction(Action)) { Action = HeavyShieldAction.None; Elapsed = 0f; Gait.ResetPhase(); }
    }

    // Called with a read-only native motion sample. Edges, not steady moving conditions, trigger clips.
    internal void SetPresentation(HeavyShieldStance stance, bool threatened, bool motionKnown)
    {
        if ((uint)stance > (uint)HeavyShieldStance.Advance) return;
        var before = Stance;
        bool still = stance == HeavyShieldStance.BackIdle || stance == HeavyShieldStance.GuardIdle;
        if (threatened || !motionKnown || !still) InterruptLeisure();
        if (!motionKnown && IsPresentationAction(Action) && Action != HeavyShieldAction.None)
        { Action = HeavyShieldAction.None; Elapsed = 0f; Gait.ResetPhase(); }
        SetStance(stance);
        _quietAllowed = motionKnown && still && !threatened && IsPresentationAction(Action);
        if (!_quietAllowed) _quietElapsed = 0f;
        if (!motionKnown || threatened || before == stance || !IsPresentationAction(Action)) return;
        bool wasBack = before == HeavyShieldStance.BackIdle || before == HeavyShieldStance.BackWalk || before == HeavyShieldStance.BackRun;
        bool isBack = stance == HeavyShieldStance.BackIdle || stance == HeavyShieldStance.BackWalk || stance == HeavyShieldStance.BackRun;
        if (!wasBack || !isBack) return;
        if (stance == HeavyShieldStance.BackRun) Trigger(HeavyShieldAction.RunStart);
        else if (before == HeavyShieldStance.BackRun) Trigger(HeavyShieldAction.RunStop);
        else if (stance == HeavyShieldStance.BackWalk)
        {
            Trigger(_alternateWalk ? HeavyShieldAction.WalkStartAlt : HeavyShieldAction.WalkStart);
            _alternateWalk = !_alternateWalk;
        }
        else if (before == HeavyShieldStance.BackWalk)
            Trigger(_alternateWalk ? HeavyShieldAction.WalkStop : HeavyShieldAction.WalkStopAlt);
    }

    /// <summary>Called once per actual game event, never from a steady per-frame condition.</summary>
    internal bool Trigger(HeavyShieldAction action)
    {
        if ((uint)action > (uint)HeavyShieldAction.RestExit || action == HeavyShieldAction.None
            || Action == HeavyShieldAction.Break) return false;
        Action = action;
        Elapsed = 0f;
        Gait.ResetPhase(); // Fence even an event started and cancelled between two render samples.
        if (!IsLeisureAction(action)) _quietElapsed = 0f;
        return true;
    }

    internal void Tick(float deltaTime)
    {
        if (!float.IsFinite(deltaTime) || deltaTime <= 0f) return;
        float step = Math.Min(deltaTime, 0.25f);
        Elapsed = Math.Min(Elapsed + step, 10000f);
        if (_quietAllowed && IsPresentationAction(Action)) _quietElapsed = Math.Min(_quietElapsed + step, 10000f);
        if (Action == HeavyShieldAction.None)
        {
            if (_quietAllowed && _quietElapsed >= QuietDelay)
                Trigger(Stance == HeavyShieldStance.GuardIdle ? HeavyShieldAction.RestEnter : HeavyShieldAction.Relax);
            return;
        }
        if (Action == HeavyShieldAction.Break || !TrySequence(out var seq)) return;
        if (Action == HeavyShieldAction.Rest && Elapsed >= RestDuration)
        { Trigger(HeavyShieldAction.RestExit); return; }
        if (seq.Loop || Elapsed < SequenceDuration(seq)) return;
        if (Action == HeavyShieldAction.Equip) Stance = HeavyShieldStance.GuardIdle;
        if (Action == HeavyShieldAction.Stow) Stance = HeavyShieldStance.BackIdle;
        if (Action == HeavyShieldAction.RestEnter) { Trigger(HeavyShieldAction.Rest); return; }
        if (Action == HeavyShieldAction.RestExit) _quietElapsed = 0f;
        Action = HeavyShieldAction.None;
        Elapsed = 0f;
        Gait.ResetPhase();
    }

    // Event/idle clocks retain their original seconds. Only the three locomotion
    // loops consume actual carrier displacement; there is no timed-loop fallback.
    internal void Tick(float deltaTime, in HeavyShieldGaitSample sample)
    {
        bool beforeLoop = Action == HeavyShieldAction.None && IsMovingStance(Stance);
        bool playing = sample.Playing && float.IsFinite(deltaTime) && deltaTime > 0f;
        if (playing) Tick(deltaTime);
        var current = sample;
        current.Playing = playing;
        current.MovingLoop = beforeLoop && Action == HeavyShieldAction.None && IsMovingStance(Stance);
        Gait.Observe(current, StrideWorld(Stance)); // Includes paused/non-loop samples to discard their span.
    }

    internal bool TryFrame(out int frame)
    {
        frame = -1;
        if (!TrySequence(out var seq)) return false;
        if (Action == HeavyShieldAction.None && IsMovingStance(Stance))
        {
            int gaitOffset = Gait.FrameOffset(seq.Count);
            if (gaitOffset < 0) return false;
            frame = seq.First + gaitOffset;
            return HeavyShieldArtLayout.IsValidFrame(HeavyShieldAtlasId.Soldier, frame);
        }
        double sample = Math.Floor((double)Elapsed * SafeFrameRate(seq.Fps));
        int offset = seq.Loop ? (int)(sample % seq.Count) : (int)Math.Min(sample, seq.Count - 1);
        if (seq.Loop) offset %= seq.Count;
        else if (offset >= seq.Count) offset = seq.Count - 1;
        if (offset < 0) offset = 0;
        frame = seq.First + offset;
        return HeavyShieldArtLayout.IsValidFrame(HeavyShieldAtlasId.Soldier, frame);
    }

    internal static float SafeFrameRate(float fps)
    {
        if (float.IsFinite(fps) && fps > 0f) return fps;
        if (!_loggedFrameRate)
        {
            _loggedFrameRate = true;
#if !HEAVY_SHIELD_VISUALS_CORE_ONLY
            try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[HeavyShieldVisuals] invalid sequence FPS; using 12"); } catch { }
#endif
        }
        return 12f;
    }

    internal static float SequenceDuration(in HeavyShieldSequence seq) => Math.Max(1, seq.Count) / SafeFrameRate(seq.Fps);

    // Build wear keys once. Both pose advancement and frame selection use these in LateUpdate.
    private static readonly Dictionary<string, string[]> WearNames = BuildWearNames();
    private static Dictionary<string, string[]> BuildWearNames()
    {
        var keys = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (string name in new[] {
            "back_idle", "back_walk", "back_run", "guard_idle", "defense_advance",
            "equip", "stow", "block", "bash", "walk_start", "walk_start_alt",
            "walk_stop", "walk_stop_alt", "run_start", "run_stop", "relax_idle",
            "rest_enter", "rest_idle", "rest_exit" })
            keys.Add(name, new[] { "worn_" + name, "critical_" + name, "half_" + name });
        return keys;
    }

    private bool TrySequence(out HeavyShieldSequence seq)
    {
        string name = Action switch
        {
            HeavyShieldAction.Equip => "equip", HeavyShieldAction.Stow => "stow",
            HeavyShieldAction.Block => "block", HeavyShieldAction.Bash => "bash", HeavyShieldAction.Break => "break",
            HeavyShieldAction.WalkStart => "walk_start", HeavyShieldAction.WalkStartAlt => "walk_start_alt",
            HeavyShieldAction.WalkStop => "walk_stop", HeavyShieldAction.WalkStopAlt => "walk_stop_alt",
            HeavyShieldAction.RunStart => "run_start", HeavyShieldAction.RunStop => "run_stop",
            HeavyShieldAction.Relax => "relax_idle", HeavyShieldAction.RestEnter => "rest_enter",
            HeavyShieldAction.Rest => "rest_idle", HeavyShieldAction.RestExit => "rest_exit",
            _ => Stance switch {
                HeavyShieldStance.BackIdle => "back_idle", HeavyShieldStance.BackWalk => "back_walk",
                HeavyShieldStance.BackRun => "back_run", HeavyShieldStance.GuardIdle => "guard_idle",
                HeavyShieldStance.Advance => "defense_advance", _ => null }
        };
        seq = default;
        if (name == null) return false;
        if (Action != HeavyShieldAction.Break && Wear != HeavyShieldWear.Intact
            && WearNames.TryGetValue(name, out var names))
            name = names[(int)Wear - 1];
        return HeavyShieldArtLayout.TryGetSequence(HeavyShieldAtlasId.Soldier, name, out seq) && seq.Count > 0;
    }
}

#if !HEAVY_SHIELD_VISUALS_CORE_ONLY
/// <summary>Owned sprite on the native Archer renderer's transform. The future shield career
/// calls Register/Unregister with its own positive life lease; a local driver only ticks that
/// registered actor. Native forceRenderingOff is returned only while our recorded write remains.</summary>
internal static class HeavyShieldActorVisuals
{
    internal static Func<float> ScaleMultiplierProvider = null;

    private sealed class Visual
    {
        internal Archer Carrier;
        internal IntPtr Pointer;
        internal int GoId;
        internal long Life;
        internal bool ClientMirror;
        internal SpriteRenderer Native;
        internal GameObject CarrierGameObject, NativeGameObject;
        internal Transform CarrierTransform, NativeTransform, OwnTransform;
#if IL2CPP && !ANDROID
        internal Transform MotionParent;
        internal IntPtr NativeParentPtr;
        internal int LastProofFrame, NextChildScanFrame;
#endif
        internal SpriteRenderer Own;
        internal GameObject Root;
        internal int RootId;
        internal HeavyShieldPoseMachine Pose = new HeavyShieldPoseMachine();
        internal bool HidNative;
        internal int LastFrame = -1;
        internal int Facing = 1;
        internal bool Suspended;
        internal bool Initialized;
        internal HeavyShieldCareerHandle Career;
        internal IntPtr NativePointer;
        internal int NativeId, Scene;
        internal HeavyShieldBlockFx Fx;
    }

    private static readonly Dictionary<int, Visual> Active = new Dictionary<int, Visual>();
    private static readonly Dictionary<int, int> RootOwner = new Dictionary<int, int>();
#if ANDROID
    // Android 2.4 没有 Renderer 的 Get/SetPropertyBlock ICall，因此不创建每实例 block 用于复制。
    private static bool _loggedPropertyBlockSkip;
#else
    private static readonly MaterialPropertyBlock PropertyBlock = new MaterialPropertyBlock();
#endif
    private static bool _driverRegistered;
    private static bool _loggedFailure;

    internal static bool Register(Archer carrier, long life)
        => Register(carrier, life, false, 1, default, default, false, false);

    private static bool Register(Archer carrier, long life, bool clientMirror, int facing,
        HeavyShieldStance stance, HeavyShieldWear wear, bool threatened, bool motionKnown)
    {
        if (carrier == null || life <= 0) return false;
        int id = Id(carrier);
        IntPtr pointer = Pointer(carrier);
        if (id == 0 || pointer == IntPtr.Zero) return false;
        try
        {
            if (!carrier.gameObject.activeInHierarchy || (!clientMirror
                && (HeroArcherRuntime.IsHero(carrier) || MusketeerRuntime.IsMusketeer(carrier)))) return false;
        }
        catch (Exception) { return false; }
        if (Active.TryGetValue(id, out var old))
        {
            if (old.ClientMirror == clientMirror && Same(old, carrier, life)) return true;
            if (!Remove(id)) return false;
        }
        SpriteRenderer native = FindNative(carrier);
        if (native == null) return false;
        try { if (!AndroidUnityCompat.WouldRender(native)) return false; }
        catch (Exception) { return false; }
        if (!HeavyShieldArt.TryGetSoldierSprite(0, out Sprite first) || first == null) return false;
        if (!EnsureDriver()) return false;

        HeavyShieldCareerHandle career = default;
        if (!clientMirror && (!HeavyShieldIdentity.TryGetSoldier(carrier, out career) || career.Life != life
            || !HeavyShieldIdentity.ValidateCareer(career))) return false;
        var carrierObject = carrier.gameObject;
        var nativeTransform = native.transform;
        var state = new Visual { Carrier = carrier, Pointer = pointer, GoId = id, Life = life, Native = native,
            CarrierGameObject = carrierObject, CarrierTransform = carrierObject.transform,
            NativeGameObject = native.gameObject, NativeTransform = nativeTransform,
            Career = career, NativePointer = native.Pointer, NativeId = ObjectId(native), Scene = Scene(carrierObject),
            ClientMirror = clientMirror, Facing = clientMirror ? facing : career.Side == HeavyShieldQuota.Side.Left ? -1 : 1 };
        if (clientMirror)
        {
            state.Pose.SetWear(wear);
            state.Pose.SetPresentation(stance, threatened, motionKnown);
        }
        state.Pose.Gait.ResetPhase(); // Every new visual/life starts with no borrowed motion baseline.
        try
        {
            state.Root = new GameObject("KEM_HeavyShieldBody");
            state.RootId = state.Root.GetInstanceID();
            state.OwnTransform = state.Root.transform;
            state.OwnTransform.SetParent(state.NativeTransform, false);
            state.OwnTransform.localPosition = Vector3.zero;
            state.OwnTransform.localRotation = Quaternion.identity;
            state.OwnTransform.localScale = Vector3.one;
            state.Own = state.Root.AddComponent<SpriteRenderer>();
            if (state.Own == null) throw new InvalidOperationException("owned renderer absent");
            SetRenderEnabled(state.Own, false);
            state.Own.sprite = first;
            CopyLook(state);
            var driver = state.Root.AddComponent<HeavyShieldVisualDriver>();
            if (driver == null)
                throw new InvalidOperationException("visual driver absent");
            Active.Add(id, state);
            RootOwner.Add(state.RootId, id);
            Tick(id); // renderer/sprite/driver all ready before we hide native
            if (!HasQualifiedVisual(carrier, life)) { Remove(id); return false; }
            // Optional decoration only. A null/failed sink never rejects the body visual.
            try { state.Fx = HeavyShieldBlockFx.TryCreate(state.Own); }
            catch (Exception) { state.Fx = null; }
            return true;
        }
        catch (Exception e)
        {
            if (!Release(state))
            {
                Active[id] = state; // retain the restore credential for a later Clear/Unregister
                LogOnce("register rollback pending: " + e.GetType().Name);
                return false;
            }
            Active.Remove(id);
            RootOwner.Remove(state.RootId);
            Destroy(state.Root);
            LogOnce("register failed: " + e.GetType().Name);
            return false;
        }
    }

#if BIE || (ANDROID && IL2CPP)
    internal static void SyncClientSoldier(Archer carrier, int facing, HeavyShieldStance stance,
        HeavyShieldWear wear, bool threatened, bool motionKnown)
    {
        if (!TryClientMirror(carrier, out var state) || state.Suspended || !VisibilityProof(state, false))
        {
            if (state?.ClientMirror == true && !Remove(state.GoId)) return;
            Register(carrier, 1, true, facing, stance, wear, threatened, motionKnown);
            return;
        }
        SetFacing(carrier, state.Life, facing);
        state.Pose.SetWear(wear);
        state.Pose.SetPresentation(stance, threatened, motionKnown);
    }

    private static bool TryClientMirror(Archer carrier, out Visual state)
        => TryState(carrier, 1, out state) && state.ClientMirror;

    internal static void PruneClientMirrors(Func<Archer, bool> keep)
    {
        // Collect before removal so the same enumeration is safe on Unity Mono.
        List<int> stale = null;
        foreach (var pair in Active)
        {
            if (!pair.Value.ClientMirror || (keep != null && keep(pair.Value.Carrier)
                && VisibilityProof(pair.Value, false))) continue;
            (stale ??= new List<int>(HeavyShieldSync.MaxSoldiers)).Add(pair.Key);
        }
        if (stale != null)
            foreach (int id in stale) Remove(id);
    }

    internal static void ClearClientMirrors() => PruneClientMirrors(null);

    internal static void TriggerClientAction(Archer carrier, HeavyShieldAction action)
    {
        if (!TryClientMirror(carrier, out var state) || !Qualified(state)) return;
        state.Pose.Trigger(action);
        if (action is HeavyShieldAction.Block or HeavyShieldAction.Break) state.Fx?.OnBlock();
    }

    internal static void PlayClientBashWave(Archer carrier)
    {
        if (TryClientMirror(carrier, out var state) && Qualified(state))
            HeavyShieldBlockFx.PlayBashWave(state.Own, state.CarrierTransform.position, state.Facing);
    }
#endif

    internal static bool HasVisual(Archer carrier, long life)
        => TryState(carrier, life, out _);

    // Execution qualification is separate from the ledger used by teardown.
    internal static bool HasQualifiedVisual(Archer carrier, long life, bool exactSelection = false)
        => TryState(carrier, life, out var state) && Qualified(state, exactSelection: exactSelection);
#if IL2CPP || MONO
    internal static bool HasQualifiedVisualAfterSourceProof(Archer carrier, in HeavyShieldCareerHandle career)
        => TryState(carrier, career.Life, out var state) && state.Career == career
            && Qualified(state, sourceVerified: true);
#endif

    private static bool Qualified(Visual state, bool visibilityVerified = false,
        bool sourceVerified = false, bool exactSelection = false)
    {
        try
        {
            return state.Initialized && !state.Suspended && (visibilityVerified || VisibilityProof(state, false, sourceVerified, exactSelection))
                && Live(state.Root) && ActiveInHierarchy(state.Root) && Live(state.Own) && RenderEnabled(state.Own)
                && !AndroidUnityCompat.IsHidden(state.Own) && RootPointer(state.Own) == state.Root.Pointer
                && HasContent(state.Own) && state.LastFrame >= 0
                && state.HidNative && AndroidUnityCompat.HideProof(state.Native);
        }
        catch { return false; }
    }

    private static bool HasContent(SpriteRenderer renderer)
    {
#if IL2CPP && !ANDROID
        if (Il2CppFastRead.TryReadRendererContent(renderer, out bool hasContent)) return hasContent;
#endif
        return Live(renderer.sprite) && Live(renderer.sharedMaterial);
    }

    internal static bool GuardReady(Archer carrier, long life, bool exactSelection = false)
        => TryState(carrier, life, out var state)
            && (state.Pose.Stance == HeavyShieldStance.GuardIdle || state.Pose.Stance == HeavyShieldStance.Advance)
            && state.Pose.Action != HeavyShieldAction.Equip && state.Pose.Action != HeavyShieldAction.Stow
            && state.Pose.Action != HeavyShieldAction.Break && Qualified(state, exactSelection: exactSelection);

    internal static bool TryPose(Archer carrier, long life, out HeavyShieldAction action, out float elapsed)
    {
        action = HeavyShieldAction.None; elapsed = 0;
        if (!TryState(carrier, life, out var state)) return false;
        action = state.Pose.Action; elapsed = state.Pose.Elapsed; return true;
    }

    internal static void SetFacing(Archer carrier, long life, int facing)
    {
        if ((facing == -1 || facing == 1) && TryState(carrier, life, out var state))
        {
            if (state.Facing != facing) state.Pose.Gait.InvalidateBaseline();
            state.Facing = facing;
        }
    }

    internal static void Suspend(Archer carrier, long life)
    {
        if (TryState(carrier, life, out var state))
        {
#if IL2CPP && !ANDROID
            ResetVisibilityProof(state);
#endif
            state.Pose.Gait.InvalidateBaseline();
            state.Suspended = true;
            HideFx(state);
            if (Live(state.Own)) SetRenderEnabled(state.Own, false);
        }
    }

    internal static void SetStance(Archer carrier, long life, HeavyShieldStance stance)
    {
        if (TryState(carrier, life, out var state)) state.Pose.SetStance(stance);
    }

    internal static void SetPresentation(Archer carrier, long life, HeavyShieldStance stance, bool threatened, bool motionKnown)
    { if (TryState(carrier, life, out var state)) state.Pose.SetPresentation(stance, threatened, motionKnown); }

    internal static void InterruptLeisure(Archer carrier, long life)
    { if (TryState(carrier, life, out var state)) state.Pose.InterruptLeisure(); }

    internal static void SetWear(Archer carrier, long life, HeavyShieldWear wear)
    {
        if (TryState(carrier, life, out var state)) state.Pose.SetWear(wear);
    }

    internal static bool Trigger(Archer carrier, long life, HeavyShieldAction action)
        => TryState(carrier, life, out var state) && state.Pose.Trigger(action);

    internal static SpriteRenderer GetOwnedRenderer(Archer carrier, long life)
        => TryState(carrier, life, out var state) && Live(state.Own) ? state.Own : null;

    // Only the successful runtime damage boundary sends this event. Replaying a saved
    // Break pose must not manufacture a new impact flash.
    internal static void NotifySuccessfulBlock(Archer carrier, long life)
    {
        try
        {
            if (TryState(carrier, life, out var state) && Qualified(state)) state.Fx?.OnBlock();
        }
        catch (Exception) { } // Decoration never changes an already accepted block.
    }

    internal static bool Unregister(Archer carrier, long life)
    {
        if (!TryState(carrier, life, out var state)) return false;
        return Remove(state.GoId);
    }

    internal static void Clear()
    {
        var keys = new List<int>(Active.Keys);
        for (int i = 0; i < keys.Count; i++) Remove(keys[i]);
        if (Active.Count == 0)
        {
            try { HeavyShieldBlockFx.ClearUnused(); } catch (Exception) { }
        }
    }

    internal static void OnDriverDisabled(int rootId)
    {
        if (RootOwner.TryGetValue(rootId, out int actorId)) Remove(actorId);
    }

    internal static void TickRoot(int rootId)
    {
        if (RootOwner.TryGetValue(rootId, out int actorId)) Tick(actorId);
    }

    // The driver is per registered actor: no all-scene or all-character walk.
    internal static void Tick(int id)
    {
        if (!Active.TryGetValue(id, out var state)) return;
        if (!VisibilityProof(state, false) || !Live(state.Root) || !Live(state.Own))
        {
            Remove(id);
            return;
        }
        try
        {
            if (state.Suspended) { SetRenderEnabled(state.Own, false); HideFx(state); return; }
            // Initialize one complete safe frame during Register. Later invalidation cannot be silently repaired by LateUpdate.
            if (state.Initialized && !Qualified(state, visibilityVerified: true))
            {
#if IL2CPP && !ANDROID
                ResetVisibilityProof(state);
#endif
                state.Suspended = true; SetRenderEnabled(state.Own, false); HideFx(state); return;
            }
#if IL2CPP && !ANDROID
            float delta = Il2CppFastRead.DeltaTime();
#else
            float delta = Time.deltaTime;
#endif
            bool playing =
#if BIE || (ANDROID && IL2CPP)
                state.ClientMirror ? HeavyShieldNetwork.ClientPlaying :
#endif
                HeavyShieldRuntime.Playing;
            state.Pose.Tick(delta, SampleMotion(state, playing));
            bool nativeVisible = AndroidUnityCompat.NativeVisible(state.Native, state.HidNative);
            if (!nativeVisible)
            {
                SetRenderEnabled(state.Own, false);
                HideFx(state);
                return;
            }
            if (!state.Pose.TryFrame(out int frame)
                || !HeavyShieldArt.TryGetSoldierSprite(frame, out Sprite sprite) || !Live(sprite))
            {
                Remove(id);
                return;
            }
            CopyLook(state);
            if (state.LastFrame != frame) { state.Own.sprite = sprite; state.LastFrame = frame; }
            if (!state.HidNative)
            {
                if (AndroidUnityCompat.IsHidden(state.Native)) { SetRenderEnabled(state.Own, false); HideFx(state); return; }
                state.HidNative = true; // record obligation before setter can partially succeed
                AndroidUnityCompat.Hide(state.Native);
            }
            else if (!AndroidUnityCompat.IsHidden(state.Native))
            {
                // Another system restored native visibility: relinquish instead of fighting it.
                state.HidNative = false;
                HideFx(state);
                Remove(id);
                return;
            }
            SetRenderEnabled(state.Own, true);
            state.Initialized = true;
            SyncFx(state);
        }
        catch (Exception e)
        {
            LogOnce("tick failed: " + e.GetType().Name);
            Remove(id);
        }
    }

    private static void SyncFx(Visual state)
    {
        var fx = state.Fx;
        if (fx == null) return;
        try { fx.Sync(state.Facing); } catch (Exception) { HideFx(state); }
    }

    private static void HideFx(Visual state)
    {
        var fx = state.Fx;
        if (fx == null) return;
        try { fx.HideAndCancel(); } catch (Exception) { }
    }

    private static bool TryState(Archer carrier, long life, out Visual state)
    {
        state = null;
        return life > 0 && Active.TryGetValue(Id(carrier), out state) && Same(state, carrier, life, idVerified: true);
    }

    private static bool Same(Visual state, Archer carrier, long life, bool idVerified = false)
        => state != null && Live(carrier) && state.Life == life && state.Pointer == carrier.Pointer
            && (idVerified || state.GoId == Id(carrier));

    private static bool Remove(int id)
    {
        if (!Active.TryGetValue(id, out var state)) return true;
#if IL2CPP && !ANDROID
        ResetVisibilityProof(state);
#endif
        state.Pose.Gait.InvalidateBaseline(); // A retained visibility-return credential cannot retain stride debt.
        try { if (Live(state.Own)) SetRenderEnabled(state.Own, false); }
        catch (Exception) { }
        try { state.Fx?.Dispose(); } catch (Exception) { }
        state.Fx = null;
        if (!Release(state)) return false; // keep the only restoration credential for retry
        Active.Remove(id);
        RootOwner.Remove(state.RootId);
        Destroy(state.Root);
        return true;
    }

    private static HeavyShieldGaitSample SampleMotion(Visual state, bool playing)
    {
        // The carrier is the physical root. The owned body is moved separately by
        // Bash, and must never feed its display leap back into locomotion.
        var root = state.CarrierTransform;
#if IL2CPP && !ANDROID
        var parent = state.MotionParent = Il2CppFastRead.ReadTransformParent(root, state.MotionParent);
        Vector3 position = Il2CppFastRead.Position(root), local = Il2CppFastRead.LocalPosition(root);
        int frame = Il2CppFastRead.FrameCount();
#else
        var parent = root.parent;
        Vector3 position = root.position, local = root.localPosition;
        int frame = Time.frameCount;
#endif
        var gait = state.Pose.Gait;
        Vector3 anchor = position;
        if (gait.HasBaseline)
        {
            var previous = new Vector3(gait.PreviousLocalX, gait.PreviousLocalY, gait.PreviousLocalZ);
#if IL2CPP && !ANDROID
            anchor = Live(parent) ? Il2CppFastRead.TransformPoint(parent, previous) : previous;
#else
            anchor = parent != null ? parent.TransformPoint(previous) : previous;
#endif
        }
        return new HeavyShieldGaitSample
        {
            Frame = frame, UnscaledTime = AndroidUnityCompat.UnscaledSeconds(),
            ParentId = Live(parent) ? ObjectId(parent) : 0,
            Facing = state.Facing, Playing = playing,
            LocalX = local.x, LocalY = local.y, LocalZ = local.z,
            WorldX = position.x, WorldY = position.y, AnchorX = anchor.x, AnchorY = anchor.y
        };
    }

    private static bool Release(Visual state)
    {
        if (!state.HidNative) return true;
        try
        {
            if (!VisibilityProof(state, true)) return false;
            // PC original was exactly `state.Native != null && state.Native.forceRenderingOff`, which
            // IsHidden reproduces verbatim on PC; on Android it is the shared `!enabled` field.
            // HideProof additionally requires `enabled` on PC, so it would skip returning our flag
            // when SetHideStatus disabled the native renderer; the ledger release uses IsHidden.
            if (AndroidUnityCompat.IsHidden(state.Native))
                AndroidUnityCompat.Show(state.Native);
            state.HidNative = false;
            return true;
        }
        catch (Exception) { return false; }
    }

    private static SpriteRenderer FindNative(Archer actor)
    {
        try
        {
#if IL2CPP && !ANDROID
            var r = Il2CppFastRead.GameObjectLookup<SpriteRenderer>(actor.gameObject);
            return Live(r) ? r : actor.GetComponentInChildren<SpriteRenderer>();
#else
            var r = actor.gameObject.GetComponent<SpriteRenderer>();
            return r != null ? r : actor.GetComponentInChildren<SpriteRenderer>();
#endif
        }
        catch (Exception) { return null; }
    }

    private static void CopyLook(Visual state)
    {
        SpriteRenderer native = state.Native, own = state.Own;
#if IL2CPP && !ANDROID
        int sortingLayer = Il2CppFastRead.RendererSortingLayerID(native);
        if (Il2CppFastRead.RendererSortingLayerID(own) != sortingLayer)
            Il2CppFastRead.RendererSetSortingLayerID(own, sortingLayer);
        int order = Il2CppFastRead.RendererSortingOrder(native);
        if (Il2CppFastRead.RendererSortingOrder(own) != order) Il2CppFastRead.RendererSetSortingOrder(own, order);
        Transform nativeTransform = state.NativeTransform;
        Transform ownTransform = state.OwnTransform;
#else
        own.sortingLayerID = native.sortingLayerID;
        own.sortingOrder = native.sortingOrder;
#endif
        // Art PPU already gives a 0.7 standing body. Cancel only inherited XY magnitude on our child;
        // never resize the native actor/Mover/colliders or move the native foot/pivot.
#if IL2CPP && !ANDROID
        Vector3 inherited = Il2CppFastRead.LossyScale(nativeTransform);
#else
        Vector3 inherited = native.transform.lossyScale;
#endif
        if (!float.IsFinite(inherited.x) || !float.IsFinite(inherited.y) || inherited.x == 0f || inherited.y == 0f)
            throw new InvalidOperationException("unknown native sprite scale");
        float inverseX = 1f / Math.Abs(inherited.x), inverseY = 1f / Math.Abs(inherited.y);
        if (!float.IsFinite(inverseX) || !float.IsFinite(inverseY) || inverseX <= 0f || inverseY <= 0f)
            throw new InvalidOperationException("unrepresentable native sprite scale");
        // This child is the complete shield body sprite. Its existing presentation
        // owner samples an absolute hop from the current native render anchor;
        // native feet, colliders, Mover goals and forces remain under their owner.
        var offset = HeavyShieldLeapBash.Sample(state.Pose.Action == HeavyShieldAction.Bash,
            state.Pose.Elapsed, state.Facing);
#if IL2CPP && !ANDROID
        Vector3 anchor = Il2CppFastRead.Position(nativeTransform);
        Vector3 position = new Vector3(anchor.x + offset.X, anchor.y + offset.Y, anchor.z);
        Vector3 current = Il2CppFastRead.Position(ownTransform);
        if (current.x != position.x || current.y != position.y || current.z != position.z)
            Il2CppFastRead.TransformSetPosition(ownTransform, position);
#else
        Vector3 anchor = native.transform.position;
        own.transform.position = new Vector3(anchor.x + offset.X, anchor.y + offset.Y, anchor.z);
#endif
        float scaleY = ScaleMultiplierProvider?.Invoke() ?? 1f;
        if (!float.IsFinite(scaleY) || scaleY <= 0f) scaleY = 1f;
#if IL2CPP && !ANDROID
        Vector3 scale = new Vector3(inverseX, inverseY * scaleY, 1f);
        Vector3 currentScale = Il2CppFastRead.LocalScale(ownTransform);
        if (currentScale.x != scale.x || currentScale.y != scale.y || currentScale.z != scale.z)
            Il2CppFastRead.TransformSetLocalScale(ownTransform, scale);
        float scaleX = Il2CppFastRead.LossyScale(ownTransform).x;
#else
        own.transform.localScale = new Vector3(inverseX, inverseY * scaleY, 1f);
        float scaleX = own.transform.lossyScale.x;
#endif
        if (!float.IsFinite(scaleX) || scaleX == 0f) throw new InvalidOperationException("unknown world sprite facing");
#if IL2CPP && !ANDROID
        // Compensate the native Mover's mirrored parent chain exactly once.
        bool flipX = (state.Facing < 0) != (scaleX < 0f);
        if (Il2CppFastRead.SpriteFlipX(own) != flipX) Il2CppFastRead.SpriteSetFlipX(own, flipX);
        bool flipY = Il2CppFastRead.SpriteFlipY(native);
        if (Il2CppFastRead.SpriteFlipY(own) != flipY) Il2CppFastRead.SpriteSetFlipY(own, flipY);
        Color color = Il2CppFastRead.SpriteColor(native);
        Color currentColor = Il2CppFastRead.SpriteColor(own);
        if (currentColor.r != color.r || currentColor.g != color.g || currentColor.b != color.b || currentColor.a != color.a)
            Il2CppFastRead.SpriteSetColor(own, color);
        GameObject ownObject = state.Root;
        int layer = Il2CppFastRead.GameObjectLayer(state.NativeGameObject);
        if (Il2CppFastRead.GameObjectLayer(ownObject) != layer) Il2CppFastRead.GameObjectSetLayer(ownObject, layer);
        Il2CppFastRead.CopySharedMaterialIfChanged(native, own);
#else
        own.flipX = (state.Facing < 0) != (scaleX < 0f); // compensate the native Mover's mirrored parent chain exactly once
#if ANDROID
        // Android 2.4 的 UnityEngine.SpriteRenderer 没有 flipY getter（缺失 ICall）；
        // 自有新 sprite 初始为未翻转，跳过这一个读取，颜色/层/排序/材质继续原路径复制。
#else
        own.flipY = native.flipY;
#endif
        own.color = native.color;
        own.gameObject.layer = native.gameObject.layer;
        if (native.sharedMaterial != null) own.sharedMaterial = native.sharedMaterial;
#endif
#if ANDROID
        // Android 2.4 没有 UnityEngine.Renderer 的 Internal_GetPropertyBlock / Internal_SetPropertyBlock
        // ICall（metadata 无方法定义，libil2cpp.so 无对应名称串），无法复制每实例 MaterialPropertyBlock
        // 属性。这里显式跳过而不是假装复制成功；只在首次跳过时记一次 info，之后静默避免刷屏。
        // 颜色/层/排序/材质仍按上面的原路径复制。
        if (!_loggedPropertyBlockSkip)
        {
            _loggedPropertyBlockSkip = true;
            try
            {
                KingdomEnhancedPlugin.Instance?.LogSource?.LogInfo(
                    "[HeavyShieldVisual] android: per-instance MaterialPropertyBlock not copied"
                    + " (Renderer Get/SetPropertyBlock ICall missing)");
            }
            catch { }
        }
#elif IL2CPP
        Il2CppFastRead.CopyPropertyBlock(native, own, PropertyBlock);
#else
        native.GetPropertyBlock(PropertyBlock);
        own.SetPropertyBlock(PropertyBlock);
#endif
    }

    private static bool EnsureDriver()
    {
        if (_driverRegistered) return true;
        try
        {
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(HeavyShieldVisualDriver)))
                ClassInjector.RegisterTypeInIl2Cpp(typeof(HeavyShieldVisualDriver));
            _driverRegistered = true;
            return true;
        }
        catch (Exception e) { LogOnce("driver registration failed: " + e.GetType().Name); return false; }
    }

    private static bool VisibilityProof(Visual state, bool allowInactive,
        bool sourceVerified = false, bool exactSelection = false)
    {
        try
        {
            var root = state.CarrierGameObject;
            var native = state.Native;
#if BIE || (ANDROID && IL2CPP)
            if (state.ClientMirror)
                return Live(state.Carrier) && state.Carrier.Pointer == state.Pointer
                    && Live(root) && RootPointer(state.Carrier) == root.Pointer
                    && (allowInactive || ActiveInHierarchy(root)) && Scene(root) == state.Scene
                    && Live(native) && native.Pointer == state.NativePointer && ObjectId(native) == state.NativeId
                    && Live(state.NativeGameObject) && RootPointer(native) == state.NativeGameObject.Pointer
                    && ChildOf(state.NativeTransform, state.CarrierTransform)
                    && (allowInactive || HeavyShieldNetwork.IsClientSoldier(state.Carrier));
#endif
            if (!Live(state.Carrier) || state.Carrier.Pointer != state.Pointer
                || !Live(root) || RootPointer(state.Carrier) != root.Pointer
                || root.Pointer != state.Career.Root || ObjectId(root) != state.Career.GoId
                || (!allowInactive && !ActiveInHierarchy(root)) || state.Career.Life != state.Life
                || Scene(root) != state.Scene || !Live(native) || native.Pointer != state.NativePointer
                || ObjectId(native) != state.NativeId || !Live(state.NativeGameObject)
                || RootPointer(native) != state.NativeGameObject.Pointer
                || !ChildOf(state.NativeTransform, state.CarrierTransform)
                || (!sourceVerified && !HeavyShieldRuntime.HasNativeSourceLife(state.Carrier, state.Career, allowInactive)))
            {
#if IL2CPP && !ANDROID
                ResetVisibilityProof(state);
#endif
                return false;
            }

#if IL2CPP && !ANDROID
            return RendererSelectionProof(state, root, allowInactive || exactSelection);
#else
            // Root renderers are preferred unconditionally by FindNative. Re-prove that
            // slot without visiting the hierarchy, including replacement while the old
            // renderer remains live. For a child renderer the original ordering/active
            // rules still apply (an earlier sibling can become eligible without reparenting).
            var current = state.NativeGameObject.Pointer == root.Pointer
                ? root.GetComponent<SpriteRenderer>()
                : FindNative(state.Carrier);
            return Live(current) && current.Pointer == state.NativePointer;
#endif
        }
        catch
        {
#if IL2CPP && !ANDROID
            ResetVisibilityProof(state);
#endif
            return false;
        }
    }

#if IL2CPP && !ANDROID
    private static void ResetVisibilityProof(Visual state)
    {
        state.LastProofFrame = state.NextChildScanFrame = 0;
        state.NativeParentPtr = IntPtr.Zero;
    }

    private static bool RendererSelectionProof(Visual state, GameObject root, bool exactSelection)
    {
        // The source-life, scene, root, renderer identity and ancestry checks above
        // stay live even when the selection of that renderer is reused this frame.
        int frame = Il2CppFastRead.FrameCount();
        bool child = state.NativeGameObject.Pointer != root.Pointer;
        bool activeChild = child && ActiveInHierarchy(state.NativeGameObject);
        // Selection prefers a renderer on the root over every child, even when
        // the previously selected child still exists and renders.
        var rootRenderer = Il2CppFastRead.GameObjectLookup<SpriteRenderer>(root);
        if (!child || Live(rootRenderer))
        {
            bool matches = Live(rootRenderer) && rootRenderer.Pointer == state.NativePointer;
            if (!matches) ResetVisibilityProof(state);
            else if (!exactSelection && frame > 0) state.LastProofFrame = frame;
            return matches;
        }

        // Combat, repair commit and visibility return require exact ordering,
        // even if an earlier sibling became active after the periodic scan.
        if (exactSelection || frame <= 0 || !activeChild)
        {
            var current = state.Carrier.GetComponentInChildren<SpriteRenderer>();
            bool matches = Live(current) && current.Pointer == state.NativePointer;
            if (!matches || !activeChild) ResetVisibilityProof(state);
            return matches;
        }

        if (state.LastProofFrame == frame) return true;

        Transform transform = state.NativeTransform;
        bool hasParent = Il2CppFastRead.TryTransformParentObjectPtr(transform, out IntPtr parentPtr);
        if (!hasParent || parentPtr == IntPtr.Zero || parentPtr != state.NativeParentPtr
            || frame < state.LastProofFrame || frame >= state.NextChildScanFrame)
        {
            var current = state.Carrier.GetComponentInChildren<SpriteRenderer>();
            if (!Live(current) || current.Pointer != state.NativePointer)
            {
                ResetVisibilityProof(state);
                return false;
            }
            if (!hasParent)
            {
                Transform parent = transform.parent;
                parentPtr = Live(parent) ? parent.Pointer : IntPtr.Zero;
            }
            state.NativeParentPtr = parentPtr;
            state.NextChildScanFrame = frame + 15;
        }
        state.LastProofFrame = frame;
        return true;
    }
#endif

    private static int Id(Component actor)
    {
        try
        {
#if IL2CPP && !ANDROID
            return Live(actor) ? Il2CppFastRead.ComponentGameObjectInstanceId(actor) : 0;
#else
            var root = actor != null ? actor.gameObject : null;
            return root != null ? root.GetInstanceID() : 0;
#endif
        }
        catch (Exception) { return 0; }
    }

    internal static int DriverRootId(Component driver) => Id(driver);

#if IL2CPP && !ANDROID
    private static bool Live(UnityEngine.Object value) => Il2CppFastRead.IsLive(value);
    private static int ObjectId(UnityEngine.Object value) => Il2CppFastRead.InstanceId(value);
    private static bool ActiveInHierarchy(GameObject value) => Il2CppFastRead.ActiveInHierarchy(value);
    private static IntPtr RootPointer(Component value) => Il2CppFastRead.ComponentGameObjectObjectPtr(value);
    private static int Scene(GameObject value) => Il2CppFastRead.SceneHandle(value);
    private static bool ChildOf(Transform child, Transform parent) => Il2CppFastRead.TransformIsChildOf(child, parent);
    private static bool RenderEnabled(Renderer renderer) => Il2CppFastRead.RendererEnabled(renderer);
    private static void SetRenderEnabled(Renderer renderer, bool enabled)
    {
        if (RenderEnabled(renderer) != enabled) Il2CppFastRead.RendererSetEnabled(renderer, enabled);
    }
#else
    private static bool Live(UnityEngine.Object value) => value != null;
    private static int ObjectId(UnityEngine.Object value) => value.GetInstanceID();
    private static bool ActiveInHierarchy(GameObject value) => value.activeInHierarchy;
    private static IntPtr RootPointer(Component value) => value.gameObject.Pointer;
    private static int Scene(GameObject value) => value.scene.handle;
    private static bool ChildOf(Transform child, Transform parent) => child.IsChildOf(parent);
    private static bool RenderEnabled(Renderer renderer) => renderer.enabled;
    private static void SetRenderEnabled(Renderer renderer, bool enabled) => renderer.enabled = enabled;
#endif
    private static IntPtr Pointer(Archer actor)
    {
        try { return actor != null ? actor.Pointer : IntPtr.Zero; }
        catch (Exception) { return IntPtr.Zero; }
    }
    private static void Destroy(UnityEngine.Object obj)
    {
        try { if (obj != null) UnityEngine.Object.Destroy(obj); }
        catch (Exception) { }
    }
    private static void LogOnce(string message)
    {
        if (_loggedFailure) return;
        _loggedFailure = true;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[HeavyShieldVisual] " + message); }
        catch (Exception) { }
    }
}

internal sealed class HeavyShieldVisualDriver : MonoBehaviour
{
#if IL2CPP
    public HeavyShieldVisualDriver(IntPtr pointer) : base(pointer) { }
#endif
    private void LateUpdate()
    {
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ShieldLate);
#endif
        try { HeavyShieldActorVisuals.TickRoot(HeavyShieldActorVisuals.DriverRootId(this)); }
        catch (Exception) { }
    }
    private void OnDisable()
    {
        try { HeavyShieldActorVisuals.OnDriverDisabled(gameObject.GetInstanceID()); }
        catch (Exception) { }
    }
    private void OnDestroy()
    {
        try { HeavyShieldActorVisuals.OnDriverDisabled(gameObject.GetInstanceID()); }
        catch (Exception) { }
    }
}
#endif
