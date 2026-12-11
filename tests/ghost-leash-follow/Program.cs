using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KingdomEnhancedMod;
using UnityEngine;
using Charge = WarriorGhostLeaderGreece._Charge_d__6;
using LeaderPrefix = KingdomEnhancedMod.WarriorGhostLeaderGreece_ChargeMoveNext_Follow_Patch;
using ArcherPrefix = KingdomEnhancedMod.WarriorGhostGreece_ShouldCharge_Follow_Patch;
using LeaderCountdown = KingdomEnhancedMod.WarriorGhostLeaderGreece_StartDeathCountdown_LeashHold_Patch;
using ArcherCountdown = KingdomEnhancedMod.WarriorGhostGreece_StartDeathCountdown_LeashHold_Patch;

int passed = 0;
int failed = 0;
Run("leader policy honors the 12-unit minimum and the configured chase range", LeaderPolicy);
Run("follow offsets and orphan archer policy use the correct boundaries", FollowPolicy);
Run("only the four audited methods are Harmony targets", PatchTargets);
Run("leader follows the summoner and leaves idle blocking state alone", FollowSummoner);
Run("leader follows after disengaging from a block", Disengage);
Run("leader attacks or blocks a nearby active enemy", Engage);
Run("leader uses the enemy refreshed by the native block decision", RefreshedEnemy);
Run("dead, inactive and destroyed enemies do not redirect the leader", IgnoreInvalidEnemy);
Run("leader respects enable, authority, iterator and life guards", LeaderGuards);
Run("leader uses the attached mover and falls back if the follow tick throws", MoverFallback);
Run("archer charge is suppressed only on the enabled authority", ArcherCharge);
Run("countdown prefixes start supervision and fall back if startup throws", CountdownPrefixes);
Run("supervisor expires distant ghosts at 60 seconds without pinning them", Expiry);
Run("supervisor kills once and logs once on missing summoner", MissingSummoner);
Run("supervisor exits without killing already dead, inactive or destroyed ghosts", TerminatedGhost);
Run("supervisor guides an archer with a missing, dead or inactive leader", OrphanArcher);
Run("supervisor leaves native leader follow and shooting alone", NativeArcher);
Console.WriteLine($"passed={passed} failed={failed}");
return failed == 0 ? 0 : 1;

void Run(string name, Action test)
{
    ModConfig.Enabled.Value = true;
    NetworkBigBoss.HasWorldAuth = true;
    Time.time = 0f;
    try
    {
        test();
        passed++;
        Console.WriteLine("PASS " + name);
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine($"FAIL {name}: {e.Message}");
    }
}

static void LeaderPolicy()
{
    var cases = new (bool Enemy, bool Block, float Summoner, float EnemyDistance,
        float Leash, float ChaseRange, GhostLeaderAction Expected)[]
    {
        (false, true, 1f, 1f, 6.5f, 12f, GhostLeaderAction.FollowSummoner),
        (true, false, 9f, 4f, 6.5f, 12f, GhostLeaderAction.ChaseEnemy),
        (true, true, 12f, 12f, 6.5f, 12f, GhostLeaderAction.BlockEnemy),
        (true, true, 12.01f, 1f, 6.5f, 12f, GhostLeaderAction.FollowSummoner),
        (true, false, 1f, 12.01f, 6.5f, 12f, GhostLeaderAction.FollowSummoner),
        (true, false, 13f, 3f, 15f, 12f, GhostLeaderAction.ChaseEnemy),
        (true, false, 1f, 4f, 6.5f, 3f, GhostLeaderAction.FollowSummoner),
        (true, false, 1f, 12f, 6.5f, 0f, GhostLeaderAction.ChaseEnemy),
        (true, false, 1f, 12.01f, 6.5f, -1f, GhostLeaderAction.FollowSummoner)
    };
    foreach (var (enemy, block, summoner, distance, leash, chaseRange, expected) in cases)
        Equal(expected, GhostFollowDecision.DetermineLeaderAction(enemy, block, summoner, distance, leash, chaseRange),
            $"leader policy at summoner={summoner}, enemy={distance}, leash={leash}, chase range={chaseRange}");
}

static void FollowPolicy()
{
    Equal(11f, GhostFollowDecision.ComputeLeaderFollowGoalX(10f, 1f), "right follow offset");
    Equal(9f, GhostFollowDecision.ComputeLeaderFollowGoalX(10f, -1f), "left follow offset");
    Equal(11f, GhostFollowDecision.ComputeLeaderFollowGoalX(10f, 0f), "zero scale uses right offset");
    True(GhostFollowDecision.ShouldOrphanArcherFollow(false, false, true, 2.51f), "live idle orphan outside stop range");
    True(!GhostFollowDecision.ShouldOrphanArcherFollow(false, false, true, 2.5f), "orphan at stop range");
    True(!GhostFollowDecision.ShouldOrphanArcherFollow(true, false, true, 30f), "live leader");
    True(!GhostFollowDecision.ShouldOrphanArcherFollow(false, true, true, 30f), "shooting target");
    True(!GhostFollowDecision.ShouldOrphanArcherFollow(false, false, false, 30f), "dead orphan");
}

static void PatchTargets()
{
    var expected = new[]
    {
        (typeof(WarriorGhostLeaderGreece), "StartDeathCountdown"),
        (typeof(WarriorGhostGreece), "StartDeathCountdown"),
        (typeof(Charge), "MoveNext"),
        (typeof(WarriorGhostGreece), "ShouldCharge")
    };
    var targets = typeof(GhostFollowDecision).Assembly.GetTypes()
        .Select(type => type.GetCustomAttribute<HarmonyPatch>())
        .Where(patch => patch != null).Select(patch => patch.Target).ToArray();
    Equal(expected.Length, targets.Length, "Harmony target count");
    True(expected.All(targets.Contains), "targets match the audited entry points");
}

static void FollowSummoner()
{
    var leader = new WarriorGhostLeaderGreece();
    leader.transform.position.x = 30f;
    leader.Summoner.transform.position.x = 10f;
    leader.Summoner.transform.localScale.x = -1f;
    Charge charge = StartCharge(leader);
    TickCharge(charge);
    CheckLeaderFollow(leader, 9f);

    leader.Summoner.transform.position.x = 14f;
    leader.Summoner.transform.localScale.x = 1f;
    TickCharge(charge);
    CheckLeaderFollow(leader, 15f);
    Equal(2, leader._mover.GoalCalls, "initial and resumed ticks update the goal");
    Equal(0, leader.StopBlockingCalls, "idle animator sends no StopBlocking calls");
}

static void Disengage()
{
    var leader = new WarriorGhostLeaderGreece { _enemy = new Damageable(), WantsToBlock = true };
    leader.Summoner.transform.position.x = 20f;
    leader._animator.SetBool(WarriorGhostLeader.APBlock, true);
    Charge charge = StartCharge(leader);
    TickCharge(charge);
    CheckLeaderFollow(leader, 21f);
    Equal(0, leader.BlockCalls, "leash wins over a nearby enemy");
    Equal(1, leader.StopBlockingCalls, "left blocking on disengage");
    TickCharge(charge);
    Equal(1, leader.StopBlockingCalls, "no repeated unblock on the next tick");
}

static void Engage()
{
    var leader = new WarriorGhostLeaderGreece { _enemy = new Damageable(), WantsToBlock = true };
    leader._enemy.transform.position.x = 3f;
    leader.Summoner.transform.position.x = 9f;
    Charge charge = StartCharge(leader);
    TickCharge(charge);
    Equal(1, leader.BlockCalls, "blocked nearby enemy");
    Equal(0, leader._mover.GoalCalls, "block did not issue a chase goal");
    CheckEnemyFacing(leader);

    leader.WantsToBlock = false;
    TickCharge(charge);
    Equal(1, leader.StopBlockingCalls, "chase ends the block");
    Equal(leader._enemy.gameObject, leader._mover.GoalTarget, "chase goal");
    Equal(leader._runSpeed, leader._mover.GoalSpeed, "chase speed");
    Equal(0f, leader._mover.GoalOffset, "chase offset");
    CheckEnemyFacing(leader);
}

static void IgnoreInvalidEnemy()
{
    foreach (Damageable enemy in new[]
    {
        new Damageable { hitPoints = 0 },
        new Damageable { gameObject = new GameObject { activeInHierarchy = false } },
        new Damageable { gameObject = null }
    })
    {
        var leader = new WarriorGhostLeaderGreece { _enemy = enemy, WantsToBlock = true };
        TickCharge(StartCharge(leader));
        CheckLeaderFollow(leader, 1f);
        Equal(0, leader.BlockCalls, "ignored invalid enemy");
    }
}

static void RefreshedEnemy()
{
    var nearEnemy = new Damageable();
    nearEnemy.transform.position.x = 5f;
    var farEnemy = new Damageable();
    farEnemy.transform.position.x = 20f;
    var leader = new WarriorGhostLeaderGreece { _enemy = new Damageable() };
    leader.ScanEnemyOnBlockCheck = () => nearEnemy;
    Charge charge = StartCharge(leader);
    TickCharge(charge);
    Equal(nearEnemy.gameObject, leader._mover.GoalTarget, "chase uses the refreshed target");
    CheckEnemyFacing(leader);

    leader.ScanEnemyOnBlockCheck = () => farEnemy;
    leader.WantsToBlock = true;
    TickCharge(charge);
    CheckLeaderFollow(leader, 1f);
    Equal(0, leader.BlockCalls, "refreshed target is outside chase range");
}

static void LeaderGuards()
{
    var leader = new WarriorGhostLeaderGreece();
    Charge charge = StartCharge(leader);
    ModConfig.Enabled.Value = false;
    NativeCharge(charge);
    ModConfig.Enabled.Value = true;
    NetworkBigBoss.HasWorldAuth = false;
    NativeCharge(charge);
    NetworkBigBoss.HasWorldAuth = true;
    NativeCharge(null);
    NativeCharge(StartCharge(null));
    foreach (int invalidState in new[] { -1, 2 })
    {
        charge.__1__state = invalidState;
        NativeCharge(charge);
        Equal(invalidState, charge.__1__state, "iterator state unchanged on fallthrough");
    }
    charge.__1__state = 0;
    leader.damageable.hitPoints = 0;
    NativeCharge(charge);
    leader.damageable = null;
    NativeCharge(charge);
    leader.damageable = new Damageable();
    leader.Summoner = null;
    NativeCharge(charge);
    Equal(0, leader._mover.GoalCalls, "no move command when native handles charge");
    Equal(0, leader._mover.FacingCalls, "no facing command when native handles charge");
}

static void MoverFallback()
{
    var leader = new WarriorGhostLeaderGreece { _mover = null };
    Charge charge = StartCharge(leader);
    NativeCharge(charge);
    leader.AttachedMover = new Mover();
    TickCharge(charge);
    Equal(1, leader.AttachedMover.GoalCalls, "follows using the attached mover");
    leader.AttachedMover.ThrowOnSetGoal = true;
    NativeCharge(charge);
}

static void ArcherCharge()
{
    bool result = true;
    True(!ArcherPrefix.Prefix(ref result) && !result, "charge suppressed for enabled authority");
    result = true;
    ModConfig.Enabled.Value = false;
    True(ArcherPrefix.Prefix(ref result) && result, "disabled archer charge remains native");
    ModConfig.Enabled.Value = true;
    NetworkBigBoss.HasWorldAuth = false;
    True(ArcherPrefix.Prefix(ref result) && result, "non-authoritative archer charge remains native");
}

static void CountdownPrefixes()
{
    var leader = new WarriorGhostLeaderGreece();
    var archer = new WarriorGhostGreece();
    ModConfig.Enabled.Value = false;
    True(LeaderCountdown.Prefix(leader) && ArcherCountdown.Prefix(archer), "disabled countdown remains native");
    ModConfig.Enabled.Value = true;
    NetworkBigBoss.HasWorldAuth = false;
    True(LeaderCountdown.Prefix(leader) && ArcherCountdown.Prefix(archer), "non-authoritative countdown remains native");
    NetworkBigBoss.HasWorldAuth = true;
    True(leader.Coroutine == null && archer.Coroutine == null, "gated countdown created no supervisor");

    leader.ThrowOnStartCoroutine = archer.ThrowOnStartCoroutine = true;
    True(LeaderCountdown.Prefix(leader) && ArcherCountdown.Prefix(archer), "startup failure retains native countdown");
    leader.ThrowOnStartCoroutine = archer.ThrowOnStartCoroutine = false;
    True(!LeaderCountdown.Prefix(leader) && !ArcherCountdown.Prefix(archer), "successful startup skips distance despawn");
    Equal(0.5f, ((WaitForSeconds)leader.Coroutine.Current).Seconds, "leader supervisor cadence");
    Equal(0.5f, ((WaitForSeconds)archer.Coroutine.Current).Seconds, "archer supervisor cadence");
}

static void Expiry()
{
    Time.time = 10f;
    var leader = new WarriorGhostLeaderGreece();
    leader.Summoner.transform.position.x = 30f;
    var log = KingdomEnhancedPlugin.Instance.LogSource;
    int priorExpiryLogs = log.InfoCount;
    IEnumerator timer = PatchDivine_GhostLeashHold.Supervise(leader, () => leader.damageable, "leader");
    TickSupervisor(timer, 10f, true);
    TickSupervisor(timer, 10.5f, true);
    TickSupervisor(timer, 69.5f, true);
    Equal(0, leader.KillCalls, "alive before 60 seconds");
    TickSupervisor(timer, 70f, false);
    TickSupervisor(timer, 70.5f, false);
    Equal(1, leader.KillCalls, "expires once");
    Equal(1, log.InfoCount - priorExpiryLogs, "one expiry log");
    Equal(0, leader._mover.PinCalls, "neither stops nor pauses a distant leader");
}

static void MissingSummoner()
{
    var archer = new WarriorGhostGreece { Summoner = null };
    var log = KingdomEnhancedPlugin.Instance.LogSource;
    int priorErrors = log.ErrorCount;
    True(!ArcherCountdown.Prefix(archer), "archer countdown replaced");
    TickSupervisor(archer.Coroutine, 0.5f, false);
    TickSupervisor(archer.Coroutine, 1f, false);
    Equal(1, archer.KillCalls, "missing summoner kills once");
    Equal(1, log.ErrorCount - priorErrors, "one missing summoner log");
}

static void TerminatedGhost()
{
    foreach (Action<WarriorGhostLeaderGreece> terminate in new Action<WarriorGhostLeaderGreece>[]
    {
        ghost => ghost.gameObject.activeInHierarchy = false,
        ghost => ghost.damageable.hitPoints = 0,
        ghost => ghost.gameObject = null
    })
    {
        Time.time = 0f;
        var ghost = new WarriorGhostLeaderGreece();
        True(!LeaderCountdown.Prefix(ghost), "leader countdown replaced");
        terminate(ghost);
        ghost.Summoner = null;
        TickSupervisor(ghost.Coroutine, 60f, false);
        Equal(0, ghost.KillCalls, "teardown exits before missing summoner and expiry checks");
    }
    IEnumerator missing = PatchDivine_GhostLeashHold.Supervise(null, () => throw new Exception("read after destroy"), "leader");
    TickSupervisor(missing, 0f, true);
    TickSupervisor(missing, 0.5f, false);
}

static void OrphanArcher()
{
    foreach (WarriorGhostLeader leader in new WarriorGhostLeader[]
    {
        null,
        new() { damageable = new Damageable { hitPoints = 0 } },
        new() { gameObject = new GameObject { activeInHierarchy = false } }
    })
    {
        Time.time = 0f;
        var mover = new Mover();
        var archer = new WarriorGhostGreece { _warriorGhostLeader = leader, _mover = null, AttachedMover = mover };
        archer.Summoner.transform.position.x = 30f;
        True(!ArcherCountdown.Prefix(archer), "archer countdown replaced");
        TickSupervisor(archer.Coroutine, 0.5f, true);
        Equal(1, mover.GoalCalls, "orphan follows when distant");
        Equal(archer.Summoner.gameObject, mover.GoalTarget, "follows the summoner's GameObject");
        Equal(archer._runSpeed, mover.GoalSpeed, "uses the archer's run speed");
        Equal(2f, mover.GoalOffset, "orphan follow offset");
        Equal(Mover.OffsetMode.Distance, mover.GoalOffsetMode, "distance offset mode");
        Equal(Mover.FacingMode.Ahead, mover.Facing, "faces ahead");
        Equal<GameObject>(null, mover.FacingTarget, "no forced facing target");
        Equal(0, mover.PinCalls, "no pinning");

        archer.transform.position.x = 27.5f;
        TickSupervisor(archer.Coroutine, 1f, true);
        Equal(1, mover.GoalCalls, "no new command inside the stop range");
        archer._damageable.hitPoints = 0;
        TickSupervisor(archer.Coroutine, 1.5f, false);
        Equal(0, archer.KillCalls, "dead archer exits without killing again");
    }
}

static void NativeArcher()
{
    foreach (var archer in new[]
    {
        new WarriorGhostGreece { _warriorGhostLeader = new WarriorGhostLeader() },
        new WarriorGhostGreece { _shootingTarget = new GameObject() }
    })
    {
        Time.time = 0f;
        archer.Summoner.transform.position.x = 30f;
        True(!ArcherCountdown.Prefix(archer), "archer countdown replaced");
        TickSupervisor(archer.Coroutine, 0.5f, true);
        Equal(0, archer._mover.GoalCalls, "native archer movement untouched");
        Equal(0, archer._mover.FacingCalls, "native archer facing untouched");
        Equal(0, archer._mover.PinCalls, "native archer never pinned");
    }
}

static Charge StartCharge(WarriorGhostLeaderGreece leader) => new() { __4__this = leader };

static void TickCharge(Charge charge)
{
    bool result = false;
    True(!LeaderPrefix.Prefix(charge, ref result) && result, "prefix supplies a successful MoveNext");
    Equal(1, charge.__1__state, "iterator will resume in the wait state");
    Equal(0.25f, ((WaitForSeconds)charge.__2__current).Seconds, "leader cadence");
}

static void NativeCharge(Charge charge)
{
    bool result = false;
    True(LeaderPrefix.Prefix(charge, ref result) && !result, "prefix leaves MoveNext to native");
}

static void CheckLeaderFollow(WarriorGhostLeaderGreece leader, float goal)
{
    Equal(goal, leader._mover.GoalX, "follow goal");
    Equal(leader._runSpeed, leader._mover.GoalSpeed, "follow speed");
    Equal(Mover.FacingMode.Ahead, leader._mover.Facing, "follow facing");
    Equal<GameObject>(null, leader._mover.FacingTarget, "no forced facing target");
    Equal(0, leader._mover.PinCalls, "no movement pinning");
}

static void CheckEnemyFacing(WarriorGhostLeaderGreece leader)
{
    Equal(Mover.FacingMode.Target, leader._mover.Facing, "face the enemy");
    Equal(leader._enemy.gameObject, leader._mover.FacingTarget, "enemy facing target");
}

static void TickSupervisor(IEnumerator coroutine, float time, bool expected)
{
    Time.time = time;
    Equal(expected, coroutine.MoveNext(), $"supervisor running at t={time}");
}

static void True(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

static void Equal<T>(T expected, T actual, string message)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{message} (expected {expected}, got {actual})");
}
