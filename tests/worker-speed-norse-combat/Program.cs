using System;
using System.Collections.Generic;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.WorkerSpeedCombatPolicy;

var cases = new Action[]
{
    WorkerClassification, PeasantClassification, SpeedLifecycle, SpeedExternalChanges, InvalidSpeeds,
    MoverSync, ShieldDepth, OutsideWallFlee, FleeCooldown, MeleeLifecycle, MeleeExternalChanges,
    InvalidMeleeInputs, SoloGuardEligibility, SoloGuardOwnership, SecondEncounterAndFormationLifecycle
};
int failures = 0;
foreach (var test in cases)
{
    try
    {
        test();
        Console.WriteLine($"PASS {test.Method.Name}");
    }
    catch (Exception e)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {test.Method.Name}: {e.Message}");
    }
}
Console.WriteLine($"{cases.Length - failures}/{cases.Length} passed");
return failures == 0 ? 0 : 1;

static void WorkerClassification()
{
    foreach (string name in new[] { "Worker", "Worker(Clone)", "WorkerPapyrus", "WorkerPapyrus(Clone)", "", null })
        Equal(WorkerKind.NonNorse, ClassifyWorker(name, false), $"Non-Norse {name}");
    foreach (string name in new[] { "Worker_norselands", "Worker_norselands(Clone)", "WORKER_NORSELANDS" })
        Equal(WorkerKind.Norse, ClassifyWorker(name, false), $"Norse {name}");
    Equal(WorkerKind.Norse, ClassifyWorker("Worker", true), "Attack-capable worker");
    Equal(WorkerKind.Norse, ClassifyWorker(null, true), "Unnamed attack-capable worker");
}

static void PeasantClassification()
{
    foreach (string name in new[] { "Peasant_norselands(Clone)", "WarriorPeasant", "warriorpeasant(Clone)", "Peasant_NORSELANDS" })
        Check(IsNorseSpearPeasant(name, false), $"Spear peasant {name}");
    foreach (string name in new[] { "Peasant", "Peasant(Clone)", "Peasant_greek", "Peasant_egypt", "", null })
        Check(!IsNorseSpearPeasant(name, false), $"Ordinary peasant {name}");
    Check(IsNorseSpearPeasant("Peasant", true), "Warrior wrapper with ordinary name");
    Check(IsNorseSpearPeasant(null, true), "Unnamed warrior wrapper");
}

static void SpeedLifecycle()
{
    var off = Speed(default, 0.65f, 1.60f, false);
    Equal((default, 0.65f, 1.60f, false, false, true), off, "Starts disabled");

    foreach (var (nativeRun, boostedRun) in new[] { (1.60f, 2.40f), (1.80f, 2.70f) })
    {
        var on = Speed(off.Next, 0.65f, nativeRun, true);
        Near(0.975f, on.Walk, "Boosted walk");
        Near(boostedRun, on.Run, "Boosted run");
        Check(on.Next.Active && on.WriteWalk && on.WriteRun && !on.Release, "Capture both native speeds");
        Equal((0.65f, nativeRun), (on.Next.BaseWalk, on.Next.BaseRun), "Stored walk/run");

        var same = Speed(on.Next, on.Walk, on.Run, true);
        Equal((on.Next, on.Walk, on.Run, false, false, false), same, "Repeated enable is idempotent");

        foreach (string reason in new[] { "Toggle-off", "Mod disable", "Pool OnDisable", "Authority loss" })
        {
            var restored = Speed(same.Next, same.Walk, same.Run, false);
            Equal((default, 0.65f, nativeRun, true, true, true), restored, reason);
            Equal(on, Speed(restored.Next, restored.Walk, restored.Run, true), $"Boost after {reason}");
        }

        var reused = Speed(default, 0.8f, 2f, true);
        Near(1.2f, reused.Walk, "Reused actor captures new walk");
        Equal(3f, reused.Run, "Reused actor captures new run");
    }
}

static void SpeedExternalChanges()
{
    var on = Speed(default, 0.65f, 1.60f, true);
    var updated = Speed(on.Next, 0.80f, on.Run, true);
    Near(1.20f, updated.Walk, "External walk becomes new baseline");
    Equal((0.80f, 1.60f, true, false), (updated.Next.BaseWalk, updated.Next.BaseRun, updated.WriteWalk, updated.WriteRun),
        "Each speed has independent ownership");
    Equal((default, 0.80f, 1.9f, true, false, true), Speed(updated.Next, updated.Walk, 1.9f, false),
        "Release restores owned walk and preserves external run");
    Equal((default, 0.75f, 1.60f, false, true, true), Speed(on.Next, 0.75f, on.Run, false),
        "Release preserves external walk and restores owned run");
    Equal((default, 0.75f, 1.90f, false, false, true), Speed(on.Next, 0.75f, 1.9f, false),
        "Release preserves two external writes");
}

static void InvalidSpeeds()
{
    var on = Speed(default, 0.65f, 1.60f, true);
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f, 0f })
    {
        Equal((default, invalid, 1f, false, false, true), Speed(default, invalid, 1f, true), "Reject invalid walk");
        Equal((default, 1f, invalid, false, false, true), Speed(default, 1f, invalid, true), "Reject invalid run");
        Equal((on.Next, invalid, on.Run, false, false, false), Speed(on.Next, invalid, on.Run, false),
            "Keep claim through invalid live input");
        Equal((default, 0.65f, 1.60f, true, true, true), Speed(on.Next, on.Walk, on.Run, false),
            "Restore after live input recovers");
    }
    Equal((default, float.MaxValue, 1f, false, false, true), Speed(default, float.MaxValue, 1f, true),
        "Reject overflow before writing either field");
}

static void MoverSync()
{
    Mover(0.65f, 0.65f, 1.60f, 0.975f, 2.40f, true, 0.975f);
    Mover(1.60f, 0.65f, 1.60f, 0.975f, 2.40f, true, 2.40f);
    Mover(2.40f, 0.975f, 2.40f, 0.65f, 1.60f, true, 1.60f);
    Mover(1f, 1f, 1f, 1.5f, 2f, true, 1.5f);
    Mover(1f, 1f, 1f, 1f, 2f, true, 2f);
    Mover(0.65f, 0.65f, 1.60f, 0.65f, 2.40f, false, 0.65f);
    foreach (float speed in new[] { 0f, -0.65f, 1.2f, 3.2f, float.NaN, float.PositiveInfinity })
        Mover(speed, 0.65f, 1.6f, 0.975f, 2.4f, false, speed);
}

static void ShieldDepth()
{
    foreach (float z in new[] { -0.05f, -0.001f, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
        Equal((false, z), Shield(z), "Keep shield depth");
    foreach (float z in new[] { -0.0005f, 0f, 0.001f })
        Equal((true, -0.001f), Shield(z), "Clamp shallow or positive depth");
    Equal((false, 0.001f), Shield(0.001f, pushing: true), "Preserve pushing pose");
    Equal((false, 0f), Shield(0f, enabled: false), "Disabled");
    Equal((false, 0f), Shield(0f, hasShield: false), "No shield");
    Equal((false, 0f), Shield(0f, active: false), "Inactive shield");
}

static void OutsideWallFlee()
{
    for (int enemies = 0; enemies <= 3; enemies++)
        Check(SuppressFlee(enemies: enemies), $"Suppress with {enemies} enemies");
    Check(!SuppressFlee(enemies: 4), "Keep flee above threshold");
    Check(!SuppressFlee(maxEnemies: -1), "Invalid threshold");
    Check(SuppressFlee(enemies: 0, maxEnemies: 0), "Zero threshold is valid");
    Check(!SuppressFlee(now: 10f, nextAttack: 9f), "Keep post-attack flee");
    Check(SuppressFlee(now: 1f, nextAttack: 0f), "Launch time is outside cooldown");
    Check(SuppressFlee(now: 11f, nextAttack: 9f), "Cooldown is over at equality");
    Check(!SuppressFlee(fleeing: true), "Keep existing flee");
    Check(!SuppressFlee(withinWalls: true), "Keep flee inside walls");
    Check(!SuppressFlee(formation: true), "Keep formation behaviour");
    Check(!SuppressFlee(shield: false), "Keep flee after shield breaks");
    Check(!SuppressFlee(kind: WorkerKind.NonNorse), "Keep Non-Norse behaviour");
    Check(!SuppressFlee(canAttack: false), "Keep unarmed worker behaviour");
    Check(!SuppressFlee(authority: false), "Keep client result");
    Check(!SuppressFlee(enabled: false), "Keep result while disabled");
    Check(!SuppressFlee(original: false), "Keep native false");
}

static void FleeCooldown()
{
    Check(IsInPostAttackFleeCooldown(5.99f, 4f, 2f), "Within cooldown");
    Check(IsInPostAttackFleeCooldown(3f, 4f, 2f), "Native next attack time is in the future");
    Check(!IsInPostAttackFleeCooldown(6f, 4f, 2f), "Cooldown boundary");
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, -1f })
    {
        Check(!IsInPostAttackFleeCooldown(1f, invalid, 2f), "Reject invalid time of next attack");
        Check(!IsInPostAttackFleeCooldown(1f, 4f, invalid), "Reject invalid duration");
    }
    foreach (float nonFinite in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        Check(!IsInPostAttackFleeCooldown(nonFinite, 4f, 2f), "Reject non-finite clock");
}

static void MeleeLifecycle()
{
    Equal((default, 0.57f, 0.85f, false, false, true), Reach(enhance: false), "No claim when disabled");
    var on = Reach();
    Equal(1.20f, on.Range, "Attack range increased");
    Near(1.53f, on.Width, "Hitbox width increased");
    Near(1.25f, -0.28f + on.Width, "Hitbox front extends beyond attack range");
    Check(on.WriteRange && on.WriteBox && on.Next.Active && !on.Release, "Own range and width");
    Equal((0.57f, -0.28f, 0.85f), (on.Next.BaseRange, on.Next.BaseX, on.Next.BaseWidth), "Native geometry captured");
    Equal((on.Next, on.Range, on.Width, false, false, false), Reach(on.Next, on.Range, width: on.Width),
        "Repeated enhancement is idempotent");
    Equal((default, 0.57f, 0.85f, true, true, true), Reach(on.Next, on.Range, width: on.Width, enhance: false),
        "Disable and pool return restore native geometry");

    var wider = Reach(range: 1.65f);
    Check(!wider.WriteRange && wider.WriteBox, "Keep longer native range and align front");
    Near(1.70f, -0.28f + wider.Width, "Wider hitbox aligns to longer range");
    var widest = Reach(range: 1.65f, width: 3f);
    Equal((1.65f, 3f, false, false), (widest.Range, widest.Width, widest.WriteRange, widest.WriteBox),
        "Keep longer native range and wider native box");
}

static void MeleeExternalChanges()
{
    var on = Reach();
    var offset = Reach(on.Next, on.Range, x: -0.5f, width: on.Width);
    Near(1.75f, offset.Width, "Align using the live offset");
    Equal(-0.5f, offset.Next.BaseX, "Remember the live offset");
    Equal((default, 0.57f, 0.85f, true, true, true),
        Reach(offset.Next, offset.Range, x: -0.5f, width: offset.Width, enhance: false), "Restore owned dimensions");
    Equal((default, 1.8f, 2.1f, false, false, true), Reach(on.Next, 1.8f, width: 2.1f, enhance: false),
        "Preserve external range and width changes at release");
}

static void InvalidMeleeInputs()
{
    var on = Reach();
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, -1f })
    {
        Equal((default, invalid, 0.85f, false, false, true), Reach(range: invalid), "Reject invalid range");
        Equal((default, 0.57f, invalid, false, false, true), Reach(width: invalid), "Reject invalid width");
        Equal((on.Next, on.Range, on.Width, false, false, false),
            Reach(on.Next, on.Range, width: on.Width, height: invalid, enhance: false), "Reject invalid height and keep claim");
    }
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        Equal((default, 0.57f, 0.85f, false, false, true), Reach(x: invalid), "Reject invalid x");
        Equal((default, 0.57f, 0.85f, false, false, true), Reach(y: invalid), "Reject invalid y");
    }
    Equal((default, float.MaxValue, 0.85f, false, false, true), Reach(range: float.MaxValue, x: -float.MaxValue),
        "Reject width overflow");
}

static void SoloGuardEligibility()
{
    Check(Guard(distance: 1.2001f), "Guard just outside melee range");
    Check(Guard(distance: 3f), "Guard includes outer boundary");
    Check(Guard(now: 4f, nextAttack: 4f), "Attack ready at equality");
    Check(!Guard(distance: 1.2f) && !Guard(distance: 0.5f), "Exit in melee range");
    Check(!Guard(distance: 3.0001f), "Exit beyond guard range");
    Check(!Guard(attacking: true), "Exit during attack or finishing");
    Check(!Guard(target: false), "Exit with no native target");
    Check(!Guard(now: 3f, nextAttack: 4f), "Exit before next attack");
    Check(!Guard(blocked: true), "Exit in blocked behaviour state");
    Check(!Guard(shield: false), "Exit after shield loss");
    Check(!Guard(enabled: false), "Exit on mod disable");
    Check(!Guard(authority: false), "Exit on authority loss");
    Check(!Guard(kind: WorkerKind.NonNorse), "Exclude Non-Norse workers");
    Check(!Guard(canAttack: false), "Exclude unarmed worker");
    Check(!Guard(formation: true), "Exclude native formation");
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        Check(!Guard(distance: invalid), "Reject non-finite target distance");
        Check(!Guard(range: invalid), "Reject non-finite range");
        Check(!Guard(now: invalid), "Reject non-finite clock");
        Check(!Guard(nextAttack: invalid), "Reject non-finite next attack time");
    }
}

static void SoloGuardOwnership()
{
    Equal((false, false, false), GuardTransition(false, false, false), "Idle has no write");
    Equal((true, true, true), GuardTransition(false, false, true), "Enter solo guard");
    Equal((true, false, false), GuardTransition(true, false, true), "No redundant animator write");
    Equal((false, true, false), GuardTransition(true, false, false), "Clear owned solo guard");
    Equal((false, false, false), GuardTransition(true, true, false), "Formation takes over with no animator write");
    Equal((false, false, false), GuardTransition(true, true, true), "Formation always takes precedence");
    Equal((false, false, false), GuardTransition(false, true, false), "Leave native formation animation alone");
}

static void SecondEncounterAndFormationLifecycle()
{
    const int none = 0, readying = 1, attackReady = 2, attacking = 3, complete = 4;
    Check(!IsAttackInProgress(none, none, complete), "None is resting");
    Check(IsAttackInProgress(readying, none, complete), "ReadyingAttack is active");
    Check(IsAttackInProgress(attackReady, none, complete), "AttackReady is active");
    Check(IsAttackInProgress(attacking, none, complete), "Attacking is active");
    Check(!IsAttackInProgress(complete, none, complete), "Complete is resting after first attack");

    // Encounter 1 -> swing -> Complete + cooldown -> Encounter 2 still raises solo guard.
    Check(Guard(attacking: IsAttackInProgress(none, none, complete), distance: 2.2f, now: 10f, nextAttack: 0f),
        "First encounter raises solo guard");
    Check(!Guard(attacking: IsAttackInProgress(attackReady, none, complete), distance: 1.1f, now: 10.5f, nextAttack: 0f),
        "Active swing clears solo guard");
    Check(!Guard(attacking: IsAttackInProgress(complete, none, complete), distance: 2.2f, now: 11.0f, nextAttack: 11.6f),
        "Complete during cooldown stays out of solo guard");
    Check(Guard(attacking: IsAttackInProgress(complete, none, complete), distance: 2.2f, now: 11.6f, nextAttack: 11.6f),
        "Second encounter with Complete state after cooldown raises solo guard again");

    // Joining native formation restores native melee dimensions and yields APShieldWall without clearing it;
    // leaving formation restores solo melee dimensions cleanly.
    var solo = Reach(enhance: true);
    Equal(1.20f, solo.Range, "Solo reach active before formation");
    Near(1.53f, solo.Width, "Solo hitbox active before formation");
    var inFormation = Reach(solo.Next, solo.Range, width: solo.Width, enhance: false);
    Equal((default, 0.57f, 0.85f, true, true, true), inFormation, "Formation restores native melee geometry");
    Equal((false, false, false), GuardTransition(true, true, false), "Formation preserves native shield wall pose");
    var afterFormation = Reach(inFormation.Next, inFormation.Range, width: inFormation.Width, enhance: true);
    Equal(1.20f, afterFormation.Range, "Solo reach reapplied after leaving formation");
    Near(1.53f, afterFormation.Width, "Solo hitbox reapplied after leaving formation");
}

static (DualSpeedBaseline Next, float Walk, float Run, bool WriteWalk, bool WriteRun, bool Release)
    Speed(DualSpeedBaseline baseline, float walk, float run, bool boost)
{
    EvaluateSpeedPair(baseline, walk, run, boost, out var next, out float targetWalk, out float targetRun,
        out bool writeWalk, out bool writeRun, out bool release);
    return (next, targetWalk, targetRun, writeWalk, writeRun, release);
}

static void Mover(float speed, float oldWalk, float oldRun, float walk, float run, bool write, float target)
{
    bool result = ShouldSyncMoverSpeed(speed, oldWalk, oldRun, walk, run, out float next);
    Equal((write, target), (result, next), $"Mover speed {speed}");
}

static (bool Write, float Z) Shield(float z, bool enabled = true, bool hasShield = true, bool active = true, bool pushing = false)
{
    bool write = TryResolveShieldLocalZ(enabled, hasShield, active, pushing, z, out float target);
    return (write, target);
}

static bool SuppressFlee(bool enabled = true, bool original = true, bool authority = true,
    WorkerKind kind = WorkerKind.Norse, bool canAttack = true, bool shield = true, bool withinWalls = false,
    bool formation = false, bool fleeing = false, int enemies = 3, int maxEnemies = 3, float now = 10f, float nextAttack = 0f)
    => ShouldSuppressOutsideWallFlee(enabled, original, authority, kind, canAttack, shield, withinWalls, formation,
        fleeing, enemies, maxEnemies, now, nextAttack, 2f);

static (MeleeReachBaseline Next, float Range, float Width, bool WriteRange, bool WriteBox, bool Release)
    Reach(MeleeReachBaseline baseline = default, float range = 0.57f, float x = -0.28f, float y = 0f,
        float width = 0.85f, float height = 0.50f, bool enhance = true)
{
    EvaluateMeleeReach(baseline, range, x, y, width, height, enhance, out var next, out float targetRange,
        out float targetWidth, out bool writeRange, out bool writeBox, out bool release);
    return (next, targetRange, targetWidth, writeRange, writeBox, release);
}

static bool Guard(bool enabled = true, bool authority = true, WorkerKind kind = WorkerKind.Norse, bool canAttack = true,
    bool shield = true, bool formation = false, bool blocked = false, bool attacking = false, bool target = true,
    float distance = 2f, float range = 1.20f, float now = 5f, float nextAttack = 0f)
    => ShouldHoldSoloShieldReady(enabled, authority, kind, canAttack, shield, formation, blocked, attacking, target,
        distance, range, now, nextAttack);

static (bool Own, bool Write, bool AnimatorValue) GuardTransition(bool owned, bool inFormation, bool wantsGuard)
{
    ResolveSoloGuardTransition(owned, inFormation, wantsGuard, out bool own, out bool write, out bool value);
    return (own, write, value);
}

static void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
}

static void Equal<T>(T expected, T actual, string name)
    => Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{name}: expected {expected}, got {actual}");

static void Near(float expected, float actual, string name)
    => Check(MathF.Abs(expected - actual) <= 1e-5f, $"{name}: expected {expected}, got {actual}");
