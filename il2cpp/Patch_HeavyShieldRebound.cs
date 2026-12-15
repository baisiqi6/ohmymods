using System;
using UnityEngine;

#if !MONO
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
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
#else
    private static readonly PauseMotionBinding TrollPause = PauseMotionBinding.Resolve(typeof(Troll));
#if KTC_GAME_248 || KTC_GAME_250
    private static readonly PauseMotionBinding LurkerPause = PauseMotionBinding.Resolve(typeof(Lurker));
#endif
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
                if (TrollPause == null || !TrollPause.TryMatch(current, troll, IsWaiting, out var pause)
                    || !TryVelocity(troll, troll.knightBounceForce, away, out var velocity)) return;
                TrollPause.SetVelocity(pause, velocity);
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
                if (LurkerPause == null || !LurkerPause.TryMatch(current, lurker, IsWaiting, out var pause)
                    || !TryVelocity(lurker, lurker.knightBounceForce, away, out var velocity)) return;
                LurkerPause.SetVelocity(pause, velocity);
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

#if !MONO
internal sealed class PauseMotionBinding
{
    private const BindingFlags InstanceMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly Func<Il2CppObjectBase, object> _tryCast;
    private readonly Func<object, Enemy> _owner;
    private readonly Func<object, int> _state;
    private readonly Func<object, float> _duration;
    private readonly Action<object, Vector2> _setVelocity;

    private PauseMotionBinding(Func<Il2CppObjectBase, object> tryCast, Func<object, Enemy> owner,
        Func<object, int> state, Func<object, float> duration, Action<object, Vector2> setVelocity)
    {
        _tryCast = tryCast;
        _owner = owner;
        _state = state;
        _duration = duration;
        _setVelocity = setVelocity;
    }

    internal static PauseMotionBinding Resolve(Type ownerType)
    {
        try
        {
            Type pauseType = null;
            foreach (var nested in ownerType.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!nested.Name.StartsWith("_PauseMotion_d__", StringComparison.Ordinal)) continue;
                if (pauseType != null) return null;
                pauseType = nested;
            }
            if (pauseType == null || !typeof(Il2CppObjectBase).IsAssignableFrom(pauseType)) return null;

            var tryCast = typeof(Il2CppObjectBase).GetMethod("TryCast", BindingFlags.Public | BindingFlags.Instance,
                null, Type.EmptyTypes, null);
            if (tryCast == null) return null;
            var cast = tryCast.MakeGenericMethod(pauseType).CreateDelegate<Func<Il2CppObjectBase, object>>();
            var owner = BindGetter<Enemy>(pauseType, "__4__this");
            var state = BindGetter<int>(pauseType, "__1__state");
            var duration = BindGetter<float>(pauseType, "duration");
            var setVelocity = BindVelocitySetter(pauseType, "velocityAfter");
            if (owner == null || state == null || duration == null || setVelocity == null) return null;

            return new PauseMotionBinding(cast, owner, state, duration, setVelocity);
        }
        catch { return null; }
    }

    private static Func<object, T> BindGetter<T>(Type pauseType, string name)
    {
        var property = pauseType.GetProperty(name, InstanceMembers);
        if (property != null)
        {
            var getter = property.GetMethod;
            if (getter == null || property.GetIndexParameters().Length != 0
                || !typeof(T).IsAssignableFrom(property.PropertyType)) return null;
            return pause => (T)getter.Invoke(pause, null);
        }
        var field = pauseType.GetField(name, InstanceMembers);
        return field != null && typeof(T).IsAssignableFrom(field.FieldType)
            ? pause => (T)field.GetValue(pause)
            : null;
    }

    private static Action<object, Vector2> BindVelocitySetter(Type pauseType, string name)
    {
        var property = pauseType.GetProperty(name, InstanceMembers);
        if (property != null)
        {
            var setter = property.SetMethod;
            if (setter == null || property.GetIndexParameters().Length != 0
                || property.PropertyType != typeof(Vector2)) return null;
            return (pause, velocity) => setter.Invoke(pause, new object[] { velocity });
        }
        var field = pauseType.GetField(name, InstanceMembers);
        return field != null && !field.IsInitOnly && field.FieldType == typeof(Vector2)
            ? (pause, velocity) => field.SetValue(pause, velocity)
            : null;
    }

    internal bool TryMatch(Il2CppObjectBase current, Enemy owner, Func<int, float, bool> isWaiting, out object pause)
    {
        pause = _tryCast(current);
        if (pause == null) return false;
        var pauseOwner = _owner(pause);
        return pauseOwner != null && pauseOwner.Pointer == owner.Pointer && isWaiting(_state(pause), _duration(pause));
    }

    internal void SetVelocity(object pause, Vector2 velocity) => _setVelocity(pause, velocity);
}
#endif
