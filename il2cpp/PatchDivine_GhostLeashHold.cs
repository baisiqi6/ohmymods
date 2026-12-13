using System;
using System.Collections;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;

#if MONO
using ChargeRoutine = System.Object;
#elif ANDROID && IL2CPP
using ChargeRoutine = Il2Cpp.WarriorGhostLeaderGreece._Charge_d__6;
#else
using ChargeRoutine = WarriorGhostLeaderGreece._Charge_d__6;
#endif

namespace KingdomEnhancedMod;

internal enum GhostLeaderAction { FollowSummoner, ChaseEnemy, BlockEnemy }

internal static class GhostFollowDecision
{
    internal const float MinFollowLeashDistance = 12f;
    internal const float DefaultEnemyChaseDistance = 12f;
    internal const float LeaderFollowOffset = 1f;
    internal const float LeaderTickSeconds = 0.25f;
    internal const float OrphanArcherFollowStopDistance = 2.5f;
    internal const float OrphanArcherFollowOffset = 2.0f;

    internal static GhostLeaderAction DetermineLeaderAction(
        bool hasLiveEnemy, bool shouldBlock, float distToSummoner, float distToEnemy,
        float maxPlayerDistance, float maxEnemyChaseDistance)
    {
        float chaseDistance = maxEnemyChaseDistance > 0f ? maxEnemyChaseDistance : DefaultEnemyChaseDistance;
        if (!hasLiveEnemy || distToSummoner > Math.Max(maxPlayerDistance, MinFollowLeashDistance)
            || distToEnemy > chaseDistance)
            return GhostLeaderAction.FollowSummoner;

        return shouldBlock ? GhostLeaderAction.BlockEnemy : GhostLeaderAction.ChaseEnemy;
    }

    internal static float ComputeLeaderFollowGoalX(float summonerX, float summonerScaleX)
        => summonerX + (summonerScaleX >= 0f ? LeaderFollowOffset : -LeaderFollowOffset);

    internal static bool ShouldOrphanArcherFollow(
        bool hasLiveLeader, bool hasShootingTarget, bool isAlive, float distToSummoner)
        => isAlive && !hasLiveLeader && !hasShootingTarget && distToSummoner > OrphanArcherFollowStopDistance;
}

/// <summary>Give Greek ghosts a timed lifetime in place of native distance despawn.</summary>
public static class PatchDivine_GhostLeashHold
{
    private const float TickSeconds = 0.5f;
    private const float LifetimeSeconds = 60f;

    private static bool _loggedFailure;

    internal static IEnumerator Supervise(
        HelsGhost ghost, Func<Damageable> resolveDamageable, string kind, WarriorGhostGreece archer = null)
    {
        float expireAt = Time.time + LifetimeSeconds;
        while (true)
        {
            yield return new WaitForSeconds(TickSeconds);
            try
            {
                if (ghost == null || ghost.gameObject == null || !ghost.gameObject.activeInHierarchy)
                    yield break;

                Damageable damageable = resolveDamageable();
                if (damageable != null && damageable.hitPoints <= 0) yield break;

                Player summoner = ghost.Summoner;
                if (summoner == null)
                {
                    KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                        "[GhostLeashHold] " + kind + " lost its Summoner; killing");
                    break;
                }

                if (Time.time >= expireAt)
                {
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                        "[GhostLeashHold] " + kind + " expired after " + LifetimeSeconds + "s; killing");
                    break;
                }

                if (archer != null)
                {
                    WarriorGhostLeader leader = archer._warriorGhostLeader;
                    bool hasLiveLeader = leader != null && leader.gameObject != null
                        && leader.gameObject.activeInHierarchy && leader.damageable != null
                        && leader.damageable.hitPoints > 0;
                    float dx = Mathf.Abs(archer.transform.position.x - summoner.transform.position.x);
                    if (GhostFollowDecision.ShouldOrphanArcherFollow(
                        hasLiveLeader, archer._shootingTarget != null, damageable != null, dx))
                    {
                        Mover mover = archer._mover ?? archer.GetComponent<Mover>();
                        if (mover != null)
                        {
                            mover.SetFacingMode(Mover.FacingMode.Ahead, null);
                            mover.SetGoal(summoner.gameObject, archer._runSpeed,
                                GhostFollowDecision.OrphanArcherFollowOffset, Mover.OffsetMode.Distance);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                LogFailure(kind + " supervision failed", e);
                break;
            }
        }

        if (ghost != null) ghost.KillUnit();
    }

    internal static void LogFailure(string message, Exception exception)
    {
        if (_loggedFailure) return;
        _loggedFailure = true;
        string text = "[GhostLeashHold] " + message;
        if (exception != null) text += ": " + exception;
        KingdomEnhancedPlugin.Instance?.LogSource.LogError(text);
    }
}

[HarmonyPatch(typeof(WarriorGhostLeaderGreece),
    nameof(WarriorGhostLeaderGreece.StartDeathCountdown))]
public static class WarriorGhostLeaderGreece_StartDeathCountdown_LeashHold_Patch
{
    [HarmonyPrefix]
    public static bool Prefix(WarriorGhostLeaderGreece __instance)
    {
        if (!ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth) return true;
        try
        {
            __instance.StartCoroutine(PatchDivine_GhostLeashHold.Supervise(
                __instance, () => __instance.damageable, "leader").WrapToIl2Cpp());
            return false;
        }
        catch (Exception e)
        {
            // Retain the native distance despawn if the replacement countdown cannot start.
            PatchDivine_GhostLeashHold.LogFailure("leader supervision start failed", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(WarriorGhostGreece),
    nameof(WarriorGhostGreece.StartDeathCountdown))]
public static class WarriorGhostGreece_StartDeathCountdown_LeashHold_Patch
{
    [HarmonyPrefix]
    public static bool Prefix(WarriorGhostGreece __instance)
    {
        if (!ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth) return true;
        try
        {
            __instance.StartCoroutine(PatchDivine_GhostLeashHold.Supervise(
                __instance, () => __instance._damageable, "archer", __instance).WrapToIl2Cpp());
            return false;
        }
        catch (Exception e)
        {
            PatchDivine_GhostLeashHold.LogFailure("archer supervision start failed", e);
            return true;
        }
    }
}

// The Greece leader's ShouldFollowPlayer and ShouldCharge share native addresses.
// Use the unique Charge iterator entry point for the follow and combat decisions.
#if MONO
[HarmonyPatch]
#else
[HarmonyPatch(typeof(WarriorGhostLeaderGreece._Charge_d__6),
    nameof(WarriorGhostLeaderGreece._Charge_d__6.MoveNext))]
#endif
public static class WarriorGhostLeaderGreece_ChargeMoveNext_Follow_Patch
{
#if MONO
    private static System.Reflection.MethodBase TargetMethod()
        => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(WarriorGhostLeaderGreece), "Charge");
#endif
    [HarmonyPrefix]
    public static bool Prefix(ChargeRoutine __instance, ref bool __result)
    {
        if (!ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth) return true;
        try
        {
#if MONO
            if (__instance == null || MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") < 0 || MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") > 1) return true;
#else
            if (__instance == null || __instance.__1__state < 0 || __instance.__1__state > 1) return true;
#endif
#if MONO
            WarriorGhostLeaderGreece leader = MonoStateMachineHelper.GetField<WarriorGhostLeaderGreece>(__instance, "<>4__this");
#else
            WarriorGhostLeaderGreece leader = __instance.__4__this;
#endif
            if (leader == null || leader.damageable == null || leader.damageable.hitPoints <= 0) return true;
            Player summoner = leader.Summoner;
            if (summoner == null) return true;
            Mover mover = leader._mover ?? leader.GetComponent<Mover>();
            if (mover == null) return true;

            Damageable enemy = leader._enemy;
            bool shouldBlock = IsLiveEnemy(enemy) && leader.ShouldBlock();
            // ShouldBlock can replace the current enemy with the scanner's closest target.
            enemy = leader._enemy;
            bool hasLiveEnemy = IsLiveEnemy(enemy);
            float leaderX = leader.transform.position.x;
            float distToSummoner = Mathf.Abs(leaderX - summoner.transform.position.x);
            float distToEnemy = hasLiveEnemy ? Mathf.Abs(enemy.transform.position.x - leaderX) : float.PositiveInfinity;
            var action = GhostFollowDecision.DetermineLeaderAction(hasLiveEnemy, shouldBlock, distToSummoner,
                distToEnemy, leader._maxPlayerDistance, leader._maxEnemyChaseDistance);

            switch (action)
            {
                case GhostLeaderAction.FollowSummoner:
                    StopBlockingIfActive(leader);
                    mover.SetFacingMode(Mover.FacingMode.Ahead, null);
                    float goalX = GhostFollowDecision.ComputeLeaderFollowGoalX(
                        summoner.transform.position.x, summoner.transform.localScale.x);
                    mover.SetGoal(goalX, leader._runSpeed);
                    break;
                case GhostLeaderAction.BlockEnemy:
                    mover.SetFacingMode(Mover.FacingMode.Target, enemy.gameObject);
                    leader.Block();
                    break;
                case GhostLeaderAction.ChaseEnemy:
                    mover.SetFacingMode(Mover.FacingMode.Target, enemy.gameObject);
                    StopBlockingIfActive(leader);
                    mover.SetGoal(enemy.gameObject, leader._runSpeed, 0f);
                    break;
            }

#if MONO
            MonoStateMachineHelper.SetField(__instance, "<>2__current", StateMachine.WaitForSeconds(GhostFollowDecision.LeaderTickSeconds));
#else
            __instance.__2__current = StateMachine.WaitForSeconds(GhostFollowDecision.LeaderTickSeconds);
#endif
#if MONO
            MonoStateMachineHelper.SetField(__instance, "<>1__state", 1);
#else
            __instance.__1__state = 1;
#endif
            __result = true;
            return false;
        }
        catch (Exception e)
        {
            PatchDivine_GhostLeashHold.LogFailure("leader follow tick failed", e);
            return true;
        }
    }

    private static bool IsLiveEnemy(Damageable enemy)
        => enemy != null && enemy.gameObject != null && enemy.gameObject.activeInHierarchy && enemy.hitPoints > 0;

    private static void StopBlockingIfActive(WarriorGhostLeaderGreece leader)
    {
        if (leader._animator != null && leader._animator.GetBool(WarriorGhostLeader.APBlock))
            leader.StopBlocking();
    }
}

// The Greece archer's unique ShouldCharge lets the native FollowKnight and Shoot states run.
[HarmonyPatch(typeof(WarriorGhostGreece), nameof(WarriorGhostGreece.ShouldCharge))]
public static class WarriorGhostGreece_ShouldCharge_Follow_Patch
{
    [HarmonyPrefix]
    public static bool Prefix(ref bool __result)
    {
        if (!ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth) return true;
        __result = false;
        return false;
    }
}
