using System;

namespace KingdomEnhancedMod;

internal enum WorkerKind { NonNorse, Norse }

internal readonly record struct DualSpeedBaseline(bool Active, float BaseWalk, float BaseRun,
    float AppliedWalk, float AppliedRun);

internal readonly record struct MeleeReachBaseline(bool Active, float BaseRange, float BaseX,
    float BaseWidth, float AppliedRange, float AppliedWidth);

internal static class WorkerSpeedCombatPolicy
{
    internal const float SpeedMultiplier = 1.5f;
    internal const float NorseFrontShieldLocalZ = -0.001f;
    internal const float NorseSoloAttackRange = 1.20f;
    internal const float NorseSoloHitBoxFrontMargin = 0.05f;
    internal const float NorseSoloGuardRange = 3.0f;

    internal static WorkerKind ClassifyWorker(string objectName, bool canAttack)
        => canAttack || ContainsName(objectName, "norselands") ? WorkerKind.Norse : WorkerKind.NonNorse;

    internal static bool IsNorseSpearPeasant(string objectName, bool isWarriorPeasant)
        => isWarriorPeasant || ContainsName(objectName, "Peasant_norselands")
            || ContainsName(objectName, "WarriorPeasant");

    private static bool ContainsName(string name, string part)
        => !string.IsNullOrEmpty(name) && name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

    internal static void EvaluateSpeedPair(in DualSpeedBaseline current, float liveWalk, float liveRun,
        bool shouldBoost, out DualSpeedBaseline next, out float targetWalk, out float targetRun,
        out bool writeWalk, out bool writeRun, out bool release)
    {
        next = current;
        targetWalk = liveWalk;
        targetRun = liveRun;
        writeWalk = writeRun = false;
        release = !current.Active;
        if (!PositiveFinite(liveWalk) || !PositiveFinite(liveRun) || (!current.Active && !shouldBoost)) return;

        float baseWalk = current.Active && Matches(liveWalk, current.AppliedWalk) ? current.BaseWalk : liveWalk;
        float baseRun = current.Active && Matches(liveRun, current.AppliedRun) ? current.BaseRun : liveRun;
        float multiplier = shouldBoost ? SpeedMultiplier : 1f;
        float walk = baseWalk * multiplier;
        float run = baseRun * multiplier;
        if (!PositiveFinite(walk) || !PositiveFinite(run)) return;

        targetWalk = walk;
        targetRun = run;
        writeWalk = !Matches(liveWalk, walk);
        writeRun = !Matches(liveRun, run);
        release = !shouldBoost;
        next = shouldBoost ? new DualSpeedBaseline(true, baseWalk, baseRun, walk, run) : default;
    }

    internal static bool ShouldSyncMoverSpeed(float moverSpeed, float oldWalk, float oldRun, float newWalk,
        float newRun, out float nextMoverSpeed)
    {
        nextMoverSpeed = moverSpeed;
        if (!PositiveFinite(moverSpeed)) return false;
        if (Matches(moverSpeed, oldWalk) && !Matches(oldWalk, newWalk))
        {
            nextMoverSpeed = newWalk;
            return true;
        }
        if (Matches(moverSpeed, oldRun) && !Matches(oldRun, newRun))
        {
            nextMoverSpeed = newRun;
            return true;
        }
        return false;
    }

    internal static bool TryResolveShieldLocalZ(bool modEnabled, bool hasShield, bool shieldActive,
        bool isPushing, float currentLocalZ, out float targetLocalZ)
    {
        targetLocalZ = currentLocalZ;
        if (!modEnabled || !hasShield || !shieldActive || isPushing || !float.IsFinite(currentLocalZ)
            || currentLocalZ <= NorseFrontShieldLocalZ) return false;

        targetLocalZ = NorseFrontShieldLocalZ;
        return true;
    }

    internal static bool IsInPostAttackFleeCooldown(float now, float nextAttackTime, float fleeDurationAfterAttack)
        => nextAttackTime > 0f && fleeDurationAfterAttack > 0f && float.IsFinite(now)
            && float.IsFinite(nextAttackTime) && float.IsFinite(fleeDurationAfterAttack)
            && now < nextAttackTime + fleeDurationAfterAttack;

    internal static bool ShouldSuppressOutsideWallFlee(bool modEnabled, bool originalResult, bool hasWorldAuth,
        WorkerKind kind, bool canAttack, bool hasShield, bool isWithinWalls, bool inFormation, bool isAlreadyFleeing,
        int enemyCount, int maxEnemiesBeforeFlee, float now, float nextAttackTime, float fleeDurationAfterAttack)
        => modEnabled && originalResult && hasWorldAuth && kind == WorkerKind.Norse && canAttack && hasShield
            && !isWithinWalls && !inFormation && !isAlreadyFleeing && maxEnemiesBeforeFlee >= 0
            && enemyCount <= maxEnemiesBeforeFlee && !IsInPostAttackFleeCooldown(now, nextAttackTime, fleeDurationAfterAttack);

    internal static void EvaluateMeleeReach(in MeleeReachBaseline current, float liveRange, float liveX,
        float liveY, float liveWidth, float liveHeight, bool shouldEnhance, out MeleeReachBaseline next,
        out float targetRange, out float targetWidth, out bool writeRange, out bool writeHitBox, out bool release)
    {
        next = current;
        targetRange = liveRange;
        targetWidth = liveWidth;
        writeRange = writeHitBox = false;
        release = !current.Active;
        if (!PositiveFinite(liveRange) || !float.IsFinite(liveX) || !float.IsFinite(liveY)
            || !PositiveFinite(liveWidth) || !PositiveFinite(liveHeight) || (!current.Active && !shouldEnhance)) return;

        float baseRange = current.Active && Matches(liveRange, current.AppliedRange) ? current.BaseRange : liveRange;
        float baseWidth = current.Active && Matches(liveWidth, current.AppliedWidth) ? current.BaseWidth : liveWidth;
        float range = baseRange;
        float width = baseWidth;
        if (shouldEnhance)
        {
            range = Math.Max(baseRange, NorseSoloAttackRange);
            float desiredFront = range + NorseSoloHitBoxFrontMargin;
            width = Math.Max(baseWidth, desiredFront - liveX);
        }
        if (!PositiveFinite(range) || !PositiveFinite(width)) return;

        targetRange = range;
        targetWidth = width;
        writeRange = !Matches(liveRange, range);
        writeHitBox = !Matches(liveWidth, width);
        release = !shouldEnhance;
        next = shouldEnhance ? new MeleeReachBaseline(true, baseRange, liveX, baseWidth, range, width) : default;
    }

    // Native Worker.AttackRoutine leaves attackState at Complete after the first swing and never
    // resets it to None; only intermediate swing states count as an active attack in progress.
    internal static bool IsAttackInProgress(int attackState, int noneState, int completeState)
        => attackState != noneState && attackState != completeState;

    internal static bool ShouldHoldSoloShieldReady(bool modEnabled, bool hasWorldAuth, WorkerKind kind,
        bool canAttack, bool hasShield, bool inFormation, bool isBlockedBehaviourState, bool isAttackingOrFinishing,
        bool hasValidAttackTarget, float targetDistanceX, float attackRange, float now, float nextAttackTime)
        => modEnabled && hasWorldAuth && kind == WorkerKind.Norse && canAttack && hasShield && !inFormation
            && !isBlockedBehaviourState && !isAttackingOrFinishing && hasValidAttackTarget
            && float.IsFinite(targetDistanceX) && float.IsFinite(attackRange)
            && targetDistanceX <= NorseSoloGuardRange && targetDistanceX > attackRange
            && float.IsFinite(now) && float.IsFinite(nextAttackTime) && now >= nextAttackTime;

    internal static void ResolveSoloGuardTransition(bool currentlyOwned, bool inFormation, bool wantsSoloGuard,
        out bool nextOwned, out bool writeAnimator, out bool animatorValue)
    {
        nextOwned = !inFormation && wantsSoloGuard;
        writeAnimator = !inFormation && wantsSoloGuard != currentlyOwned;
        animatorValue = writeAnimator && wantsSoloGuard;
    }

    private static bool PositiveFinite(float value) => float.IsFinite(value) && value > 0f;

    private static bool Matches(float value, float expected)
        => float.IsFinite(value) && float.IsFinite(expected)
            && MathF.Abs(value - expected) <= 1e-5f * MathF.Max(MathF.Abs(value), MathF.Abs(expected));
}
