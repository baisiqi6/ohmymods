using System;
#if !HEAVY_SHIELD_COMBAT_CORE_ONLY
using System.Collections.Generic;
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

// The top frame always wins, including disabled and overflow frames. A token is
// idempotent so Harmony finalizers can safely close after either normal or exceptional return.
internal sealed class HeavyShieldIngressStack<T>
{
    internal const int Capacity = 32;
    private readonly T[] _values = new T[Capacity];
    private readonly bool[] _active = new bool[Capacity];
    private int _depth;
    private bool _corrupt;
    internal int Depth => _depth;
    internal sealed class Scope : IDisposable
    {
        private HeavyShieldIngressStack<T> _owner;
        private readonly int _depth;
        internal Scope(HeavyShieldIngressStack<T> owner, int depth) { _owner = owner; _depth = depth; }
        public void Dispose() { var owner = _owner; _owner = null; owner?.CloseFrame(_depth); }
    }
    internal Scope Push(T value, bool active) => new(this, PushFrame(value, active));
    internal int PushFrame(T value, bool active)
    {
        int depth = ++_depth;
        if (depth <= Capacity) { _values[depth - 1] = value; _active[depth - 1] = active; }
        return depth;
    }
    internal bool TryPeek(out T value)
    {
        value = default;
        if (_corrupt || _depth <= 0 || _depth > Capacity || !_active[_depth - 1]) return false;
        value = _values[_depth - 1];
        return true;
    }
    internal void CloseFrame(int depth)
    {
        if (depth != _depth) { _corrupt = true; return; }
        if (_depth <= Capacity) { _values[_depth - 1] = default; _active[_depth - 1] = false; }
        if (--_depth == 0) _corrupt = false;
    }
}

#if !HEAVY_SHIELD_COMBAT_CORE_ONLY
internal static class HeavyShieldCombat
{
    internal readonly struct Impact
    {
        internal readonly Damageable Target;
        internal readonly GameObject Source;
        internal readonly DamageSource Kind;
        internal readonly CombatTargetToken TargetLife, SourceLife;
        internal readonly HeavyShieldCareerHandle Career;
        // Only a confirmed collision frame carries a rebound witness.
        internal readonly HeavyShieldCollisionScope Witness;
        internal Impact(Damageable target, GameObject source, DamageSource kind,
            CombatTargetToken targetLife, CombatTargetToken sourceLife,
            HeavyShieldCareerHandle career, HeavyShieldCollisionScope witness = null)
        { Target = target; Source = source; Kind = kind; TargetLife = targetLife; SourceLife = sourceLife;
          Career = career; Witness = witness; }
        internal Impact WithWitness(HeavyShieldCollisionScope witness)
            => new(Target, Source, Kind, TargetLife, SourceLife, Career, witness);
    }
    [ThreadStatic] private static HeavyShieldIngressStack<Impact> _impacts;
    [ThreadStatic] private static int _damageDepth;
    private static readonly Dictionary<int, Impact> CollisionIntents = new(64);
    private static long _intentWorld, _intentGeneration;
    private static string _intentCampaign;
    private static HeavyShieldIngressStack<Impact> Impacts => _impacts ??= new();
    internal static bool InNativeDamageStack => _damageDepth != 0 || (_impacts?.Depth ?? 0) != 0;
    internal static void EnterDamage() => ++_damageDepth;
    internal static void ExitDamage() => --_damageDepth;

    internal static bool EnterCollisionIntent(Enemy enemy, ref Damageable target, out int state)
    {
        state = 0;
        if (!HeavyShieldRuntime.HasActiveEntries && (_impacts?.Depth ?? 0) == 0 && CollisionIntents.Count == 0) return true;
        // A nested native TryDamage must mask any enclosing witness. The frame
        // depth is a value token, not a per-contact disposable allocation.
        state = Impacts.PushFrame(default, false);
        try
        {
            if (HeavyShieldRuntime.HasActiveBarriers && HeavyShieldRuntime.IsLive(target) && TryCollisionKind(enemy, out _))
            {
                bool direct = HeavyShieldRuntime.IsTrackedDamageable(target);
                if (HeavyShieldRuntime.TryFrontContact(enemy, target, direct, out var contact))
                {
                    contact.Stop(push: false);
                    if (contact.Barrier.DamagePtr != target.Pointer)
                    {
                        if (HasShieldTarget(enemy, contact.Barrier.DamagePtr) || !HeavyShieldRuntime.IsLive(contact.Barrier.Damage))
                            return false;
                        // Rear-first contact: no active shield target exists yet, so redirect
                        // native selection to the front shield instead of stalling with no rebound.
                        target = contact.Barrier.Damage;
                    }
                }
            }
        }
        catch { } // a failed native read does not swallow a collision
        ObserveCollisionIntent(enemy, target);
        return true;
    }

    private static bool HasShieldTarget(Enemy enemy, IntPtr shieldPtr)
    {
        if (CollisionIntents.Count != 0
            && CollisionIntents.TryGetValue(HeavyShieldRuntime.RootId(enemy), out var intent)
            && HeavyShieldRuntime.IsLive(intent.Target) && intent.Target.Pointer == shieldPtr) return true;
        var nativeTarget = enemy is Troll troll ? troll._collidingDamageable
#if KTC_GAME_248 || KTC_GAME_250
            : enemy is Lurker lurker ? lurker._collidingDamageable
#endif
            : null;
        return HeavyShieldRuntime.IsLive(nativeTarget) && nativeTarget.Pointer == shieldPtr;
    }

    internal static void ExitCollisionIntent(int state)
    {
        if (state != 0) _impacts.CloseFrame(state);
    }

    internal static bool EnterStealerIntent(CrownStealer stealer, Damageable target)
    {
        if (!HeavyShieldRuntime.HasActiveBarriers) return true;
        try
        {
            return !HeavyShieldRuntime.IsLive(target) || !HeavyShieldRuntime.IsLive(stealer)
                || HeavyShieldRuntime.EnemyTypeOf(stealer) != EnemyType.Stealer
                || StopStealerContact(stealer, target);
        }
        catch { return true; } // a failed native read does not swallow a collision
    }

    internal static bool EnterStealerTrigger(CrownStealer stealer, Collider2D other)
    {
        if (!HeavyShieldRuntime.HasActiveBarriers) return true;
        try
        {
            if (!HeavyShieldRuntime.IsLive(other) || !HeavyShieldRuntime.IsLive(stealer)
                || HeavyShieldRuntime.EnemyTypeOf(stealer) != EnemyType.Stealer) return true;
            // Match the native trigger's lookup, including hitboxes below the Damageable.
            var target = other.GetComponentInParent<Damageable>();
            return !HeavyShieldRuntime.IsLive(target) || StopStealerContact(stealer, target);
        }
        catch { return true; }
    }

    private static bool StopStealerContact(CrownStealer stealer, Damageable target)
    {
        bool direct = HeavyShieldRuntime.IsTrackedDamageable(target);
        if (!HeavyShieldRuntime.TryFrontContact(stealer, target, direct, out var contact)) return true;
        bool shield = contact.Barrier.DamagePtr == target.Pointer;
        bool push = !shield || !target.IsDamagedBy(stealer.damageSource);
        contact.Stop(push);
        if (push)
        {
            try
            {
                var mover = stealer._mover;
                if (HeavyShieldRuntime.IsLive(mover)) mover.Pause(HeavyShieldRuntime.StealerBouncePauseSeconds);
            }
            catch { }
        }
        // Native selection still owns the shield target. A rear overlap must not replace it.
        return shield;
    }

    internal static void ObserveCollisionIntent(Enemy enemy, Damageable target)
    {
        try
        {
            if (!HeavyShieldRuntime.HasActiveEntries && CollisionIntents.Count == 0) return;
            bool tracked = HeavyShieldRuntime.IsTrackedDamageable(target);
            if ((!tracked && CollisionIntents.Count == 0) || !HeavyShieldRuntime.IsLive(enemy)) return;
            if (!ResetIntentContext()) return;
            int id = HeavyShieldRuntime.RootId(enemy);
            if (id == 0) return;
            // A new native aim retires the previous ticket even while paused.
            CollisionIntents.Remove(id);
            if (!tracked || !HeavyShieldRuntime.Playing) return;
            if (CollisionIntents.Count >= 64 || !TryImpact(target, enemy, out var impact)) return;
            CollisionIntents[id] = impact;
        }
        catch { }
    }

    internal static IDisposable EnterCollision(Enemy enemy, Damageable target)
    {
        try
        {
            if (CollisionIntents.Count != 0 && HeavyShieldRuntime.IsLive(enemy) && ResetIntentContext()
                && CollisionIntents.Remove(HeavyShieldRuntime.RootId(enemy), out var intent) && HeavyShieldRuntime.Playing
                && TryImpact(target, enemy, out var impact)
                && SameImpact(intent, impact) && HeavyShieldIdentity.TryGetCampaign(out var campaign))
            {
                var scope = new HeavyShieldCollisionScope(enemy, campaign);
                impact = impact.WithWitness(scope);
                scope.Attach(impact, Impacts.Push(impact, true));
                return scope;
            }
        }
        catch { }
        return Impacts.Push(default, false);
    }

    private static bool TryImpact(Damageable target, Enemy enemy, out Impact value)
    {
        value = default;
        if (!HeavyShieldRuntime.IsLive(target) || !HeavyShieldRuntime.IsLive(enemy) || !HeavyShieldRuntime.Playing) return false;
        var source = enemy.gameObject;
        if (!HeavyShieldRuntime.InWorld(source)
            || !HeavyShieldRuntime.TryGetCareer(target, out var career)
            || !HeavyShieldIdentity.ValidateCareer(career)) return false;
        if (!TryCollisionKind(enemy, out var kind) || !HeavyShieldRuntime.Finite(HeavyShieldRuntime.Position(enemy))
            || !HeavyShieldRuntime.Finite(HeavyShieldRuntime.Position(target))) return false;
        var sourceDamage = HeavyShieldRuntime.Lookup<Damageable>(source);
        if (!HeavyShieldRuntime.IsLive(sourceDamage) || sourceDamage.isDead || !sourceDamage.enabled
            || !CombatTargetLife.TryResolve(sourceDamage, out var sourceLife)
            || !CombatTargetLife.TryResolve(target, out var targetLife)) return false;
        value = new Impact(target, source, kind, targetLife, sourceLife, career);
        return true;
    }
    private static bool TryCollisionKind(Enemy enemy, out DamageSource kind)
    {
        kind = default;
        if (enemy is Troll troll && HeavyShieldRuntime.IsLive(troll) && HeavyShieldRuntime.IsOrdinaryTroll(HeavyShieldRuntime.EnemyTypeOf(troll))
            && troll.damageSource == DamageSource.Troll)
        { kind = DamageSource.Troll; return true; }
#if KTC_GAME_248 || KTC_GAME_250
        if (enemy is Lurker lurker && HeavyShieldRuntime.IsLive(lurker) && (int)HeavyShieldRuntime.EnemyTypeOf(lurker) == HeavyShieldRuntime.LurkerEnemyType)
        { kind = lurker.damageSource; return true; }
#endif
        return false;
    }

    private static bool IsFrontDamage(GameObject source, DamageSource kind, out bool isStealer)
    {
        isStealer = false;
        if (!HeavyShieldRuntime.IsLive(source)) return false;
        var stealer = HeavyShieldRuntime.Lookup<CrownStealer>(source);
        isStealer = HeavyShieldRuntime.IsLive(stealer) && HeavyShieldRuntime.EnemyTypeOf(stealer) == EnemyType.Stealer
            && stealer.damageSource == kind;
        if (isStealer) return true;
        if (kind == DamageSource.Troll
            && TryCollisionKind(HeavyShieldRuntime.Lookup<Troll>(source), out _)) return true;
#if KTC_GAME_248 || KTC_GAME_250
        return TryCollisionKind(HeavyShieldRuntime.Lookup<Lurker>(source), out var lurkerKind) && lurkerKind == kind;
#else
        return false;
#endif
    }

    private static bool CanBeFrontDamage(DamageSource kind)
    {
        if (kind == DamageSource.Troll || kind == DamageSource.Stealer) return true;
#if KTC_GAME_248 || KTC_GAME_250
        // Lurker's collision kind is a native per-instance field, not an enum member.
        // Never infer a melee contact from the same object's ranged damage.
        return kind != 0 && kind is not (DamageSource.Arrow or DamageSource.Bolt or DamageSource.GreedProjectile
            or DamageSource.BoulderFriendly or DamageSource.BoulderEnemy or DamageSource.Fire or DamageSource.Trap
            or DamageSource.SerpentAttack);
#else
        return false;
#endif
    }

    private static bool SameImpact(in Impact a, in Impact b)
        => a.Career == b.Career && a.Kind == b.Kind && CombatTargetToken.Matches(a.TargetLife, b.TargetLife)
            && CombatTargetToken.Matches(a.SourceLife, b.SourceLife);

    private static bool ResetIntentContext()
    {
        if (!HeavyShieldIdentity.TryGetCampaign(out var campaign)) { CollisionIntents.Clear(); return false; }
        long world = Managers.Inst.world.gameLayer.Pointer.ToInt64();
        if (world != _intentWorld || campaign.OwnerGeneration != _intentGeneration || campaign.Guid != _intentCampaign)
        {
            CollisionIntents.Clear(); _intentWorld = world; _intentGeneration = campaign.OwnerGeneration; _intentCampaign = campaign.Guid;
        }
        return true;
    }

    internal static bool TryDefendDamage(Damageable target, int damage, GameObject source, DamageSource kind)
    {
        bool direct = HeavyShieldRuntime.IsTrackedDamageable(target);
        bool isStealer = false;
        HeavyShieldRuntime.FrontContact contact = default;
        try
        {
            if (CanBeFrontDamage(kind) && HeavyShieldRuntime.HasActiveBarriers && IsDamageRequest(target, damage)
                && IsFrontDamage(source, kind, out isStealer))
                HeavyShieldRuntime.TryFrontContact(source, target, direct, out contact, checkInspiration: true);
        }
        catch { } // optional front-wall reads cannot revoke the ordinary direct block

        if (contact.Barrier != null && contact.Barrier.DamagePtr != target.Pointer)
        {
            if (TryBlock(contact.Barrier.Damage, damage, source, kind, allowWitness: false))
            {
                try { contact.Stop(push: true, afterBlock: true); } catch { }
                return true;
            }
            contact = default;
        }
        if (!direct || !TryBlock(target, damage, source, kind, contact.Facing)) return false;
        if (contact.Barrier != null)
        {
            try { contact.Stop(push: isStealer, afterBlock: true); } catch { }
        }
        return true;
    }

    private static bool IsDamageRequest(Damageable target, int damage)
        => damage > 0 && HeavyShieldRuntime.IsLive(target) && !target.invulnerable && !target.isDead
            && target.enabled && target.gameObject.activeInHierarchy;

    internal static bool TryBlock(Damageable target, int damage, GameObject source, DamageSource kind,
        int frontFacing = 0, bool allowWitness = true)
    {
        HeavyShieldRuntime.ObserveIncomingDamage(target, damage);
        try
        {
            // Match native would-damage gates first. Ineligible requests still run
            // native (including its no-damage side effects), without spending shield.
            if (!IsDamageRequest(target, damage)
                || !HeavyShieldRuntime.TryGetCareer(target, out var career)
                || !HeavyShieldRuntime.TryBlock(career)) return false;
        }
        catch { return false; }

        // Protection belongs to the target life, independent of the ingress stack,
        // source type, location or animation. Only optional collision feedback needs a
        // real top-frame witness with exact current source and target life proofs.
        try
        {
            if (allowWitness && _impacts != null && _impacts.TryPeek(out var ticket) && ticket.Witness != null
                && HeavyShieldRuntime.IsLive(source)
                && ticket.Target.Pointer == target.Pointer && ticket.Source.Pointer == source.Pointer && ticket.Kind == kind
                && TryImpact(target, ticket.Witness.Source, out var current) && SameImpact(ticket, current))
                ticket.Witness.MarkBlocked(HeavyShieldRuntime.Position(ticket.Witness.Source).x
                    - HeavyShieldRuntime.Position(target).x, frontFacing);
        }
        catch { } // feedback can never revoke the committed block
        return true;
    }
    internal static void ObserveDamageEnd(Damageable target, GameObject source, DamageSource kind, bool completedNormally)
    {
        try { HeavyShieldRuntime.ObserveNativeDeath(target); } catch { }
        try
        {
            if (_impacts != null && _impacts.TryPeek(out var ticket)
                && HeavyShieldRuntime.IsLive(target) && HeavyShieldRuntime.IsLive(source)
                && ticket.Target.Pointer == target.Pointer && ticket.Source.Pointer == source.Pointer && ticket.Kind == kind)
                ticket.Witness?.RecordDamageReturn(completedNormally);
        }
        catch { }
    }
}
#endif
