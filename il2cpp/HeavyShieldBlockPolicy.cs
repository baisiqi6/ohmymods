using System;

namespace KingdomEnhancedMod;

// One instance belongs to one shield soldier's current life. The game bridge owns
// identity, native damage, knockback and the deferred Peasant conversion.
internal sealed class HeavyShieldBlockPolicy
{
    internal const int InitialDurability = 90;
    // Half-open natural-second gate: a hit at exactly +1s is charged, +0.999s is not.
    internal const double ChargeIntervalSeconds = 1d;
    internal const int BashDamage = 1;
    internal const int MaxBashTargets = 3;
    internal const float BashCooldownSeconds = 10f;
    internal const float MinBashCooldownSeconds = 2f;
    internal const int MaxDemoteAttempts = 1;

    internal enum HitResult : byte
    {
        PassThrough,
        Blocked,
        ShieldBroken
    }

    internal enum LifeState : byte
    {
        Inactive,
        Guarding,
        PendingDemote,
        Demoting,
        Demoted,
        Dead
    }

    internal LifeState State { get; private set; }
    internal int Durability { get; private set; }
    internal bool BashActive => _bashActive;
    internal bool RetirementUnknown { get; private set; }
    internal bool PendingBreak => State == LifeState.PendingDemote || State == LifeState.Demoting;

    private bool _bashActive;
    private bool _hasBashed;
    private float _nextBashAt;
    private long _target0;
    private long _target1;
    private long _target2;
    private int _targetCount;
    private ulong _nextDemoteLease;
    private ulong _activeDemoteLease;
    private int _demoteAttempts;
    private bool _impactClaimed;
    // Transient per life: not persisted, never refreshed by repeat attachment or repair.
    private bool _hasChargeAt;
    private double _lastChargeAt;

    // Call on unload, disable, load/restore and pool reuse before binding a new life.
    internal void Reset()
    {
        State = LifeState.Inactive;
        Durability = 0;
        _hasBashed = false;
        _nextBashAt = 0f;
        _activeDemoteLease = 0;
        _demoteAttempts = 0;
        RetirementUnknown = false;
        _hasChargeAt = false;
        _lastChargeAt = 0d;
        ClearBash();
    }

    // Only the shop-work completion owner calls this after the exact career,
    // job and claim have been checked. No native calls or callbacks in this commit.
    internal bool TryRepair(int expectedDurability)
    {
        if (State != LifeState.Guarding || _bashActive || RetirementUnknown
            || expectedDurability <= 0 || expectedDurability >= InitialDurability
            || Durability != expectedDurability) return false;
        Durability = InitialDurability;
        return true;
    }

    internal bool Activate()
    {
        if (State != LifeState.Inactive) return false;
        State = LifeState.Guarding;
        Durability = InitialDurability;
        _hasChargeAt = false;
        _lastChargeAt = 0d;
        return true;
    }

    // A repeated attachment never calls Activate. Loaded wear is the authority.
    internal bool Restore(int durability, bool pendingBreak, bool retirementUnknown)
    {
        if (State != LifeState.Inactive || durability < 0 || durability > InitialDurability
            || (durability == 0) != pendingBreak || (retirementUnknown && !pendingBreak)) return false;
        Durability = durability;
        RetirementUnknown = retirementUnknown;
        State = retirementUnknown ? LifeState.Demoting : pendingBreak ? LifeState.PendingDemote : LifeState.Guarding;
        _demoteAttempts = retirementUnknown ? MaxDemoteAttempts : 0;
        return true;
    }

    // nowSeconds is the production unscaled natural clock sampled once per impact.
    // A valid forward sample charges at most one point per ChargeIntervalSeconds;
    // invalid or backwards samples keep the old once-per-hit charge without moving
    // the stamp, so a bad clock can never grant unlimited free blocks.
    internal HitResult EvaluateHit(double nowSeconds)
    {
        if (State != LifeState.Guarding) return HitResult.PassThrough;
        bool charge;
        if (!double.IsFinite(nowSeconds) || (_hasChargeAt && nowSeconds < _lastChargeAt))
            charge = true; // fallback: old per-hit wear, preserve the prior stamp
        else if (!_hasChargeAt || nowSeconds - _lastChargeAt >= ChargeIntervalSeconds)
        {
            charge = true;
            _hasChargeAt = true;
            _lastChargeAt = nowSeconds;
        }
        else charge = false;

        if (!charge) return HitResult.Blocked;
        --Durability;
        if (Durability > 0) return HitResult.Blocked;
        State = LifeState.PendingDemote;
        ClearBash();
        return HitResult.ShieldBroken;
    }

    // Begin only after the current damage chain and after checking native death.
    // Keep the lease while native conversion is uncertain; do not retry a call
    // that may already have created a Peasant.
    internal bool TryBeginDemote(out ulong lease)
    {
        lease = 0;
        if (State != LifeState.PendingDemote || _demoteAttempts >= MaxDemoteAttempts) return false;
        ++_demoteAttempts;
        if (++_nextDemoteLease == 0) ++_nextDemoteLease;
        _activeDemoteLease = _nextDemoteLease;
        lease = _activeDemoteLease;
        State = LifeState.Demoting;
        RetirementUnknown = true; // record before the native call can partially succeed
        return true;
    }

    // Call only after verifying that the native replacement succeeded.
    internal bool ConfirmDemote(ulong lease)
    {
        if (State != LifeState.Demoting || lease == 0 || lease != _activeDemoteLease) return false;
        _activeDemoteLease = 0;
        State = LifeState.Demoted;
        RetirementUnknown = false;
        return true;
    }

    // Call only after verifying that native conversion made no replacement.
    // An exception alone is not proof: it may have happened after creation.
    internal bool AbortDemoteUnchanged(ulong lease)
    {
        if (State != LifeState.Demoting || lease == 0 || lease != _activeDemoteLease) return false;
        _activeDemoteLease = 0;
        // Native Demote is at-most-once even when the caller saw no replacement.
        // Keep the uncertain retirement occupied for identity reconciliation.
        State = LifeState.Demoting;
        RetirementUnknown = true;
        return true;
    }

    internal void MarkDead()
    {
        State = LifeState.Dead;
        Durability = 0;
        _activeDemoteLease = 0;
        RetirementUnknown = false;
        _hasChargeAt = false;
        _lastChargeAt = 0d;
        ClearBash();
    }

    // nowSeconds must be game time (paused time excluded); the bridge only invokes
    // target registration at the animation's impact frame.
    internal bool TryBeginBash(float nowSeconds) => TryBeginBash(nowSeconds, 0f);

    internal bool TryBeginBash(float nowSeconds, float cooldownReductionSeconds)
    {
        if (State != LifeState.Guarding || _bashActive || float.IsNaN(nowSeconds)
            || float.IsInfinity(nowSeconds) || (_hasBashed && nowSeconds < _nextBashAt))
            return false;
        ClearBash();
        _bashActive = true;
        _hasBashed = true;
        _nextBashAt = nowSeconds + Math.Max(MinBashCooldownSeconds,
            BashCooldownSeconds - Math.Max(0f, cooldownReductionSeconds));
        _impactClaimed = false;
        return true;
    }

    internal bool TryClaimBashImpact()
    {
        if (!_bashActive || _impactClaimed || State != LifeState.Guarding) return false;
        _impactClaimed = true;
        return true;
    }

    // targetIdentity must identify the current target life, not a reused instance ID.
    // The caller submits BashDamage and knockback only when this returns true.
    internal bool TryRegisterBashTarget(long targetIdentity, bool isOrdinaryEnemy)
    {
        if (!_bashActive || State != LifeState.Guarding || !isOrdinaryEnemy
            || targetIdentity == 0 || _targetCount >= MaxBashTargets
            || targetIdentity == _target0 || targetIdentity == _target1 || targetIdentity == _target2)
            return false;
        switch (_targetCount++)
        {
            case 0: _target0 = targetIdentity; break;
            case 1: _target1 = targetIdentity; break;
            default: _target2 = targetIdentity; break;
        }
        return true;
    }

    internal void EndBash() => ClearBash();

    private void ClearBash()
    {
        _bashActive = false;
        _targetCount = 0;
        _target0 = 0;
        _target1 = 0;
        _target2 = 0;
    }
}
