using System;
using UnityEngine;

#if !MONO
#if ANDROID && IL2CPP
#if KTC_GAME_248 || KTC_GAME_250
using PauseMotionRoutine = Il2Cpp.Troll._PauseMotion_d__117;
#else
using PauseMotionRoutine = Il2Cpp.Troll._PauseMotion_d__114;
#endif
#else
#if KTC_GAME_248 || KTC_GAME_250
using PauseMotionRoutine = Troll._PauseMotion_d__117;
#else
using PauseMotionRoutine = Troll._PauseMotion_d__114;
#endif
#endif

#endif

namespace KingdomEnhancedMod;

// One ApplyCollisionDamage call's positive block witness. The current collision frame
// and the exact damage source and target must all match before it can mark or consume.
internal sealed class HeavyShieldCollisionScope : IDisposable
{
    internal readonly Enemy Source;
    internal readonly IntPtr OldPause;
    internal readonly bool OldPauseKnown;
    internal HeavyShieldCombat.Impact Impact;
    internal readonly HeavyShieldCampaignToken Campaign;
    internal bool Blocked;
    internal bool Consumed;
    internal int BlockDirection, FrontFacing;
    internal IntPtr DamageReturnPause { get; private set; }
    internal bool DamageReturnKnown => _damageReturnKnown && !_damageReturnFailed;
    private bool _damageReturnKnown, _damageReturnFailed;
    private bool _closed;
    private IDisposable _frame;

    internal HeavyShieldCollisionScope(Enemy source, in HeavyShieldCampaignToken campaign)
    {
        Source = source;
        Campaign = campaign;
        try
        {
            OldPause = ReadPausePointer();
            OldPauseKnown = true;
        }
        catch { }
    }

    internal void Attach(in HeavyShieldCombat.Impact impact, IDisposable frame)
    { Impact = impact; _frame = frame; }

    private IntPtr ReadPausePointer()
    {
        if (Source is Troll troll && troll != null) return troll._pauseMotion?.Pointer ?? IntPtr.Zero;
#if KTC_GAME_248 || KTC_GAME_250
        if (Source is Lurker lurker && lurker != null) return lurker._pauseMotion?.Pointer ?? IntPtr.Zero;
#endif
        throw new InvalidOperationException("missing collision source");
    }

    // Called only after HeavyShieldRuntime.TryBlock returned true in HeavyShieldCombat.TryBlock.
    // Wear is deliberately not evidence: a rate-limited block that charges no durability still marks.
    internal void MarkBlocked(float relativeX, int frontFacing)
    {
        if (_closed || Consumed || Blocked || !float.IsFinite(relativeX)
            || (relativeX == 0f && frontFacing == 0)) return;
        FrontFacing = frontFacing;
        BlockDirection = frontFacing != 0 ? frontFacing : Math.Sign(relativeX);
        Blocked = true;
    }

    // ReceiveDamage's Finalizer runs even when our Prefix blocked the hit. A child
    // collision may have replaced _pauseMotion inside that chain. Only a pause created
    // after this return boundary can belong to the enclosing native collision tail.
    internal void RecordDamageReturn(bool completedNormally)
    {
        if (_closed || Consumed) return;
        if (!completedNormally || _damageReturnFailed)
        { _damageReturnFailed = true; _damageReturnKnown = false; return; }
        if (!Blocked) return;
        try
        {
            DamageReturnPause = ReadPausePointer();
            _damageReturnKnown = true; // Known null is distinct from a failed observation.
        }
        catch { _damageReturnFailed = true; _damageReturnKnown = false; }
    }

    // The postfix consumes exactly once before validating anything. A repeated call, a
    // disposed scope, or an exception return therefore can never emit a second rebound.
    internal bool TryConsumeBlocked()
    {
        if (_closed || Consumed) return false;
        Consumed = true;
        return Blocked;
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        Blocked = false;
        var frame = _frame;
        _frame = null;
        frame?.Dispose();
    }
}

// Reuses the native PauseMotion that ApplyCollisionDamage already created and started.
// Replace only the owned pause's outgoing vector. A front witness also repairs
// any center crossing by the native tail without starting another coroutine.
internal static class HeavyShieldRebound
{
    private const float HorizontalStrength = 1.8f;
    private const float VerticalStrength = 1.15f;
#if MONO
    private static readonly Type TrollPause = MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Troll), "PauseMotion").DeclaringType;
    private static readonly Type LurkerPause = MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Lurker), "PauseMotion").DeclaringType;
#endif

    internal static void Apply(HeavyShieldCollisionScope scope, Enemy source, Damageable target)
    {
        if (scope == null || !scope.TryConsumeBlocked()) return;
        try
        {
            if (!TryPrepare(scope, source, target, out var position)) return;
            int away = scope.BlockDirection;
            float frontX = 0f;
            bool clamp = scope.FrontFacing != 0
                && HeavyShieldRuntime.TryReboundFront(target, scope.FrontFacing, position, out frontX);
            if (source is Troll troll && HeavyShieldRuntime.IsOrdinaryTroll(HeavyShieldRuntime.EnemyTypeOf(troll)))
            {
                var current = troll._pauseMotion;
                if (current == null || !IsNewPause(scope, current.Pointer)) return;
#if MONO
                if (current.GetType() != TrollPause
                    || MonoStateMachineHelper.GetField<Troll>(current, "<>4__this") != troll
                    || !IsWaiting(MonoStateMachineHelper.GetField<int>(current, "<>1__state"),
                        MonoStateMachineHelper.GetField<float>(current, "duration"))
                    || !TryVelocity(troll, troll.knightBounceForce, away, out var velocity)) return;
                MonoStateMachineHelper.SetField(current, "velocityAfter", velocity);
#else
                var pause = current.TryCast<PauseMotionRoutine>();
                if (pause == null || pause.__4__this == null || pause.__4__this.Pointer != troll.Pointer
                    || !IsWaiting(pause.__1__state, pause.duration)
                    || !TryVelocity(troll, troll.knightBounceForce, away, out var velocity)) return;
                pause.velocityAfter = velocity;
#endif
            }
#if KTC_GAME_248 || KTC_GAME_250
            else if (source is Lurker lurker && (int)HeavyShieldRuntime.EnemyTypeOf(lurker) == HeavyShieldRuntime.LurkerEnemyType)
            {
                var current = lurker._pauseMotion;
                if (current == null || !IsNewPause(scope, current.Pointer)) return;
#if MONO
                if (current.GetType() != LurkerPause
                    || MonoStateMachineHelper.GetField<Lurker>(current, "<>4__this") != lurker
                    || !IsWaiting(MonoStateMachineHelper.GetField<int>(current, "<>1__state"),
                        MonoStateMachineHelper.GetField<float>(current, "duration"))
                    || !TryVelocity(lurker, lurker.knightBounceForce, away, out var velocity)) return;
                MonoStateMachineHelper.SetField(current, "velocityAfter", velocity);
#else
                var pause = current.TryCast<Lurker._PauseMotion_d__123>();
                if (pause == null || pause.__4__this == null || pause.__4__this.Pointer != lurker.Pointer
                    || !IsWaiting(pause.__1__state, pause.duration)
                    || !TryVelocity(lurker, lurker.knightBounceForce, away, out var velocity)) return;
                pause.velocityAfter = velocity;
#endif
            }
#endif
            else return;
            if (clamp) HeavyShieldRuntime.ClampFront(source.gameObject, position, frontX, away);
        }
        catch { }
    }

    private static bool IsWaiting(int state, float duration)
        => (state == 0 || state == 1) && float.IsFinite(duration) && duration > 0f;

    private static bool IsNewPause(HeavyShieldCollisionScope scope, IntPtr pointer)
        => pointer != IntPtr.Zero && pointer != scope.OldPause && pointer != scope.DamageReturnPause;

    private static bool TryVelocity(Enemy source, Vector2 force, int away, out Vector2 velocity)
    {
        velocity = default;
        if (away != -1 && away != 1) return false;
        var scale = HeavyShieldRuntime.ReboundScale(source);
        float x = Math.Abs(force.x * scale.x) * HorizontalStrength;
        float y = force.y * scale.y * VerticalStrength;
        if (!float.IsFinite(x) || !float.IsFinite(y)) return false;
        velocity = new Vector2(away * Math.Max(x, HeavyShieldRuntime.MinFrontBounceSpeedX), y);
        return true;
    }

    private static bool TryPrepare(HeavyShieldCollisionScope scope, Enemy source, Damageable target, out Vector3 position)
    {
        position = default;
        var impact = scope.Impact;
        if (source == null || target == null || !scope.OldPauseKnown || !scope.DamageReturnKnown
            || !HeavyShieldRuntime.Playing || !HeavyShieldIdentity.ValidateCampaign(scope.Campaign)
            || !HeavyShieldIdentity.ValidateCareer(impact.Career)
            || scope.Source == null || scope.Source.Pointer != source.Pointer
            || source.gameObject.Pointer != impact.Source.Pointer || target.Pointer != impact.Target.Pointer
            || !HeavyShieldRuntime.InWorld(source.gameObject)
            || !HeavyShieldRuntime.IsReboundTarget(target, impact.Career)
            || !CombatTargetLife.TryResolve(target, out var targetLife)
            || !CombatTargetToken.Matches(targetLife, impact.TargetLife)) return false;
        var sourceDamage = HeavyShieldRuntime.Lookup<Damageable>(source.gameObject);
        if (sourceDamage == null || sourceDamage.isDead || !sourceDamage.enabled
            || !CombatTargetLife.TryResolve(sourceDamage, out var sourceLife)
            || !CombatTargetToken.Matches(sourceLife, impact.SourceLife)) return false;

        position = HeavyShieldRuntime.Position(source);
        return float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z);
    }
}
