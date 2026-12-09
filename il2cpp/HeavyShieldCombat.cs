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
        public void Dispose() { var owner = _owner; _owner = null; owner?.Close(_depth); }
    }
    internal Scope Push(T value, bool active)
    {
        int depth = ++_depth;
        if (depth <= Capacity) { _values[depth - 1] = value; _active[depth - 1] = active; }
        return new Scope(this, depth);
    }
    internal bool TryPeek(out T value)
    {
        value = default;
        if (_corrupt || _depth <= 0 || _depth > Capacity || !_active[_depth - 1]) return false;
        value = _values[_depth - 1];
        return true;
    }
    private void Close(int depth)
    {
        if (depth != _depth) { _corrupt = true; return; }
        if (_depth <= Capacity) { _values[_depth - 1] = default; _active[_depth - 1] = false; }
        if (--_depth == 0) _corrupt = false;
    }
}

#if !HEAVY_SHIELD_COMBAT_CORE_ONLY
internal static class HeavyShieldCombat
{
    internal sealed class DamageScope : IDisposable
    {
        private bool _closed;
        internal DamageScope() { ++_damageDepth; }
        public void Dispose() { if (!_closed) { _closed = true; --_damageDepth; } }
    }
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
    private static readonly Dictionary<int, Impact> CollisionIntents = new();
    private static long _intentWorld, _intentGeneration;
    private static string _intentCampaign;
    private static HeavyShieldIngressStack<Impact> Impacts => _impacts ??= new();
    internal static bool InNativeDamageStack => _damageDepth != 0 || Impacts.Depth != 0;
    internal static DamageScope EnterDamage() => new();
    internal static IDisposable EnterCollisionIntent(Enemy enemy, Damageable target)
    {
        ObserveCollisionIntent(enemy, target);
        return Impacts.Push(default, false);
    }

    internal static void ObserveCollisionIntent(Enemy enemy, Damageable target)
    {
        try
        {
            if (!HeavyShieldRuntime.HasActiveEntries && CollisionIntents.Count == 0) return;
            if (CollisionIntents.Count == 0 && !HeavyShieldRuntime.IsTrackedDamageable(target)) return;
            int id = enemy != null ? enemy.gameObject.GetInstanceID() : 0;
            if (id == 0) return;
            CollisionIntents.Remove(id);
            if (!HeavyShieldRuntime.Playing || !ResetIntentContext()) return;
            if (CollisionIntents.Count >= 64 || !TryImpact(target, enemy, out var impact)) return;
            CollisionIntents[id] = impact;
        }
        catch { }
    }

    internal static IDisposable EnterCollision(Enemy enemy, Damageable target)
    {
        try
        {
            int id = enemy.gameObject.GetInstanceID();
            if (HeavyShieldRuntime.Playing && ResetIntentContext()
                && CollisionIntents.Remove(id, out var intent) && TryImpact(target, enemy, out var impact)
                && SameImpact(intent, impact) && HeavyShieldIdentity.TryGetCampaign(out var campaign))
            {
                var scope = new HeavyShieldCollisionScope(enemy, campaign);
                impact = impact.WithWitness(scope);
                scope.Attach(impact, Impacts.Push(impact, true));
                return scope;
            }
            CollisionIntents.Remove(id);
        }
        catch { }
        return Impacts.Push(default, false);
    }

    private static bool TryImpact(Damageable target, Enemy enemy, out Impact value)
    {
        value = default;
        if (!HeavyShieldRuntime.Playing || target == null || enemy == null) return false;
        var source = enemy.gameObject;
        if (!HeavyShieldRuntime.InWorld(source)
            || !HeavyShieldRuntime.TryGetCareer(target, out var career)
            || !HeavyShieldIdentity.ValidateCareer(career)) return false;
        DamageSource kind;
        if (enemy is Troll troll && HeavyShieldRuntime.IsOrdinaryTroll(troll.Type)
            && troll.damageSource == DamageSource.Troll)
            kind = DamageSource.Troll;
#if (KTC_GAME_248 || KTC_GAME_250) && !ANDROID
        else if (enemy is Lurker lurker && (int)lurker.Type == HeavyShieldRuntime.LurkerEnemyType)
            kind = lurker.damageSource;
#endif
        else return false;
        var sourceDamage = source.GetComponent<Damageable>();
        if (sourceDamage == null || sourceDamage.isDead || !sourceDamage.enabled
            || !CombatTargetLife.TryResolve(sourceDamage, out var sourceLife)
            || !CombatTargetLife.TryResolve(target, out var targetLife)) return false;
        value = new Impact(target, source, kind, targetLife, sourceLife, career);
        return true;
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

    internal static bool TryBlock(Damageable target, int damage, GameObject source, DamageSource kind)
    {
        HeavyShieldRuntime.ObserveIncomingDamage(target, damage);
        try
        {
            // Match native would-damage gates first. Ineligible requests still run
            // native (including its no-damage side effects), without spending shield.
            if (damage <= 0 || target == null || target.invulnerable || target.isDead
                || !target.enabled || !target.gameObject.activeInHierarchy
                || !HeavyShieldRuntime.TryGetCareer(target, out var career)
                || !HeavyShieldRuntime.TryBlock(career)) return false;
        }
        catch { return false; }

        // Protection belongs to the target life, independent of the ingress stack,
        // source type, location or animation. Only optional collision feedback needs a
        // real top-frame witness with exact current source and target life proofs.
        try
        {
            if (source != null && Impacts.TryPeek(out var ticket) && ticket.Witness != null
                && ticket.Target.Pointer == target.Pointer && ticket.Source.Pointer == source.Pointer && ticket.Kind == kind
                && TryImpact(target, ticket.Witness.Source, out var current) && SameImpact(ticket, current))
                ticket.Witness.MarkBlocked(source.transform.position.x - target.transform.position.x);
        }
        catch { } // feedback can never revoke the committed block
        return true;
    }
    internal static void ObserveDamageEnd(Damageable target, GameObject source, DamageSource kind, bool completedNormally)
    {
        try { HeavyShieldRuntime.ObserveNativeDeath(target); } catch { }
        try
        {
            if (target != null && source != null && Impacts.TryPeek(out var ticket)
                && ticket.Target.Pointer == target.Pointer && ticket.Source.Pointer == source.Pointer && ticket.Kind == kind)
                ticket.Witness?.RecordDamageReturn(completedNormally);
        }
        catch { }
    }
}
#endif
