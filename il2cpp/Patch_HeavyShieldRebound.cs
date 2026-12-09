using System;
using UnityEngine;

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
    internal int BlockDirection;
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
#if (KTC_GAME_248 || KTC_GAME_250) && !ANDROID
        if (Source is Lurker lurker && lurker != null) return lurker._pauseMotion?.Pointer ?? IntPtr.Zero;
#endif
        throw new InvalidOperationException("missing collision source");
    }

    // Called only after HeavyShieldRuntime.TryBlock returned true in HeavyShieldCombat.TryBlock.
    // Wear is deliberately not evidence: a rate-limited block that charges no durability still marks.
    internal void MarkBlocked(float relativeX)
    {
        if (_closed || Consumed || !float.IsFinite(relativeX) || relativeX == 0f) return;
        BlockDirection = Math.Sign(relativeX);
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
// Only its still-waiting velocityAfter vector is replaced; no coroutine, OnPush, damage,
// rigidbody or transform write is introduced.
internal static class HeavyShieldRebound
{
    private const float Strength = 1.2f;
    private static readonly float NativeDuration = 1f / 15f;

    internal static void Apply(HeavyShieldCollisionScope scope, Enemy source, Damageable target)
    {
        if (scope == null || !scope.TryConsumeBlocked()) return;
        try
        {
            if (!TryPrepare(scope, source, target, out int away)) return;
            if (source is Troll troll && HeavyShieldRuntime.IsOrdinaryTroll(troll.Type))
            {
                var current = troll._pauseMotion;
                if (current == null || !IsNewPause(scope, current.Pointer)) return;
                var pause = current.TryCast<PauseMotionRoutine>();
                if (pause == null || pause.__4__this == null || pause.__4__this.Pointer != troll.Pointer
                    || pause.__1__state != 1 || pause.duration != NativeDuration) return;
                if (TryVelocity(troll, troll.knightBounceForce, pause.velocityAfter, away, out var velocity))
                    pause.velocityAfter = velocity;
            }
#if (KTC_GAME_248 || KTC_GAME_250) && !ANDROID
            else if (source is Lurker lurker && (int)lurker.Type == HeavyShieldRuntime.LurkerEnemyType)
            {
                var current = lurker._pauseMotion;
                if (current == null || !IsNewPause(scope, current.Pointer)) return;
                var pause = current.TryCast<Lurker._PauseMotion_d__123>();
                if (pause == null || pause.__4__this == null || pause.__4__this.Pointer != lurker.Pointer
                    || pause.__1__state != 1 || !float.IsFinite(pause.duration) || pause.duration <= 0f) return;
                if (TryVelocity(lurker, lurker.knightBounceForce, pause.velocityAfter, away, out var velocity))
                    pause.velocityAfter = velocity;
            }
#endif
        }
        catch { }
    }

    private static bool IsNewPause(HeavyShieldCollisionScope scope, IntPtr pointer)
        => pointer != scope.OldPause && pointer != scope.DamageReturnPause;

    private static bool TryVelocity(Enemy source, Vector2 force, Vector2 nativeVelocity, int away, out Vector2 velocity)
    {
        velocity = default;
        if (!float.IsFinite(nativeVelocity.x) || !float.IsFinite(nativeVelocity.y)) return false;
        var scale = source.transform.localScale;
        float x = force.x * scale.x * Strength;
        float y = force.y * scale.y * Strength;
        if (!float.IsFinite(x) || x == 0f || !float.IsFinite(y) || Math.Sign(x) != away) return false;
        velocity = new Vector2(x, y);
        return true;
    }

    private static bool TryPrepare(HeavyShieldCollisionScope scope, Enemy source, Damageable target, out int away)
    {
        away = 0;
        var impact = scope.Impact;
        if (source == null || target == null || !scope.OldPauseKnown || !scope.DamageReturnKnown
            || !HeavyShieldRuntime.Playing || !HeavyShieldIdentity.ValidateCampaign(scope.Campaign)
            || !HeavyShieldIdentity.ValidateCareer(impact.Career)
            || scope.Source == null || scope.Source.Pointer != source.Pointer
            || source.gameObject.Pointer != impact.Source.Pointer || target.Pointer != impact.Target.Pointer
            || !HeavyShieldRuntime.InWorld(source.gameObject)
            || !HeavyShieldRuntime.TryGetCareer(target, out var career) || career != impact.Career
            || !CombatTargetLife.TryResolve(target, out var targetLife)
            || !CombatTargetToken.Matches(targetLife, impact.TargetLife)) return false;
        var sourceDamage = source.GetComponent<Damageable>();
        if (sourceDamage == null || sourceDamage.isDead || !sourceDamage.enabled
            || !CombatTargetLife.TryResolve(sourceDamage, out var sourceLife)
            || !CombatTargetToken.Matches(sourceLife, impact.SourceLife)) return false;

        float relativeX = source.transform.position.x - target.transform.position.x;
        if (!float.IsFinite(relativeX) || relativeX == 0f) return false;
        away = Math.Sign(relativeX);
        return away == scope.BlockDirection;
    }
}
