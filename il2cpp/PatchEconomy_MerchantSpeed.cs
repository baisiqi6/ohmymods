using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class PatchEconomy_MerchantSpeed
{
    private const int MaxClaimsPerType = 16;
    private static readonly Dictionary<(IntPtr Pointer, int InstanceId), TrackedSpeed> MerchantClaims
        = new(MaxClaimsPerType);
    private static readonly Dictionary<(IntPtr Pointer, int InstanceId), TrackedSpeed> MuleClaims
        = new(MaxClaimsPerType);
    private static readonly HashSet<string> LoggedErrors = new();

    private static (IntPtr Ground, float Width, IntPtr Config, float Baseline, int Difficulty, float Multiplier)?
        _lastWidthObservation;

    private enum MoverSpeedField { None, Goal, FreeMove }

    private struct TrackedSpeed
    {
        internal SpeedClaim Claim;
        internal PendingRollback Rollback;
    }

    private struct PendingRollback
    {
        internal float Target;
        internal bool WalkWritten;
        internal float PreviousWalk;
        internal MoverSpeedField MoverField;
        internal (IntPtr Pointer, int InstanceId) MoverKey;
        internal float PreviousMover;

        internal bool IsPending => WalkWritten || MoverField != MoverSpeedField.None;
    }

    [HarmonyPatch(typeof(Merchant), "OnEnable")]
    private static class MerchantEnable
    {
        [HarmonyPostfix]
        private static void Postfix(Merchant __instance) => SyncPair(__instance);
    }

    [HarmonyPatch(typeof(Merchant), "Update")]
    private static class MerchantUpdate
    {
        [HarmonyPrefix]
        private static void Prefix(Merchant __instance) => SyncPair(__instance);
    }

    [HarmonyPatch(typeof(Merchant), "OnDisable")]
    private static class MerchantDisable
    {
        [HarmonyPostfix]
        private static void Postfix(Merchant __instance) => SyncActor(__instance, MerchantClaims, true, 1f);
    }

    [HarmonyPatch(typeof(Merchant), "OnDestroy")]
    private static class MerchantDestroy
    {
        [HarmonyPostfix]
        private static void Postfix(Merchant __instance)
        {
            try
            {
                // Unity null comparison can reject an object whose identity is still available during destruction.
                if (__instance is not null) MerchantClaims.Remove(Identity(__instance));
            }
            catch (Exception e) { LogOnce("Merchant.OnDestroy", e); }
        }
    }

    [HarmonyPatch(typeof(Mule), nameof(Mule.Follow), new[] { typeof(Merchant) })]
    private static class MuleFollow
    {
        [HarmonyPostfix]
        private static void Postfix(Mule __instance)
        {
            bool enabled = ReadEnabled();
            float multiplier = enabled ? ReadIslandMultiplier() : 1f;
            SyncActor(__instance, MuleClaims, false, MerchantSpeedPolicy.ResolveMuleTargetMultiplier(enabled, multiplier));
        }
    }

    [HarmonyPatch(typeof(Mule), "OnDisable")]
    private static class MuleDisable
    {
        [HarmonyPostfix]
        private static void Postfix(Mule __instance) => SyncActor(__instance, MuleClaims, false, 1f);
    }

    private static void SyncPair(Merchant merchant)
    {
        try
        {
            if (merchant == null) return;

            bool enabled = ReadEnabled();
            float islandMultiplier = enabled ? ReadIslandMultiplier() : 1f;
            float merchantMultiplier = ReadMerchantMultiplier(enabled, islandMultiplier);
            SyncActor(merchant, MerchantClaims, true, merchantMultiplier);

            float muleMultiplier = MerchantSpeedPolicy.ResolveMuleTargetMultiplier(enabled, islandMultiplier);
            if (muleMultiplier > 1f || MuleClaims.Count != 0)
                SyncActor(merchant._mule, MuleClaims, false, muleMultiplier);
        }
        catch (Exception e) { LogOnce("Merchant pair", e); }
    }

    private static void SyncActor(Component actor, Dictionary<(IntPtr Pointer, int InstanceId), TrackedSpeed> claims,
        bool isMerchant, float multiplier)
    {
        try
        {
            if ((multiplier <= 1f && claims.Count == 0) || actor == null) return;
            var key = Identity(actor);
            if (key.Pointer == IntPtr.Zero) return;

            bool tracked = claims.TryGetValue(key, out var entry);
            if (!tracked && (multiplier <= 1f || !HasRoom(claims))) return;

            if (entry.Rollback.IsPending)
            {
                try { RollBack(actor, ref entry.Rollback); }
                finally
                {
                    if (entry.Claim.Active || entry.Rollback.IsPending) claims[key] = entry;
                    else claims.Remove(key);
                }
            }

            float walk = ReadWalkSpeed(actor);
            MerchantSpeedPolicy.EvaluateSpeedUpdate(entry.Claim, walk, multiplier,
                out var next, out float target, out bool writeWalk, out float previous, out float original,
                out bool release);
            if (original <= 0f) return;

            Mover mover = GetMover(actor);
            var moverField = PlanMoverWrite(mover, isMerchant, previous, original, entry.Claim, target,
                out float previousMover);
            var rollback = new PendingRollback
            {
                Target = target,
                PreviousWalk = walk,
                MoverKey = moverField != MoverSpeedField.None ? Identity(mover) : default,
                PreviousMover = previousMover
            };

            try
            {
                if (writeWalk)
                {
                    rollback.WalkWritten = true;
                    WriteWalkSpeed(actor, target);
                }
                if (moverField != MoverSpeedField.None)
                {
                    rollback.MoverField = moverField;
                    WriteMoverSpeed(mover, moverField, target);
                }
            }
            catch (Exception e)
            {
                // A native setter can throw after writing. Compare against our attempted value on rollback.
                try { RollBack(actor, ref rollback); }
                catch (Exception rollbackError) { LogOnce("speed rollback", rollbackError); }
                if (rollback.IsPending)
                {
                    entry.Rollback = rollback;
                    claims[key] = entry;
                }
                LogOnce(isMerchant ? "Merchant speed" : "Mule speed", e);
                return;
            }

            if (release)
                claims.Remove(key);
            else if (!entry.Claim.Active || next.OriginalSpeed != entry.Claim.OriginalSpeed
                || next.LastAppliedSpeed != entry.Claim.LastAppliedSpeed)
                claims[key] = new TrackedSpeed { Claim = next };
        }
        catch (Exception e) { LogOnce(isMerchant ? "Merchant speed" : "Mule speed", e); }
    }

    private static MoverSpeedField PlanMoverWrite(Mover mover, bool isMerchant, float previous, float original,
        in SpeedClaim claim, float target, out float current)
    {
        current = 0f;
        if (mover == null) return MoverSpeedField.None;

        // A foreign walkSpeed change can supply a new baseline while the Mover still holds our old value.
        float previousOwned = claim.Active ? claim.LastAppliedSpeed : previous;
        if (mover.goalMode != Mover.GoalMode.Off)
        {
            current = mover._goalSpeed;
            if (MerchantSpeedPolicy.ShouldSyncMoverGoalSpeed(true, current, previous, original, target)
                || MerchantSpeedPolicy.ShouldSyncMoverGoalSpeed(true, current, previousOwned, original, target))
                return MoverSpeedField.Goal;
        }
        else if (isMerchant)
        {
            // Leave's fade-out is the Merchant's positive, non-goal walk. Stop/Halt always use zero.
            current = mover._moveSpeed;
            if (MerchantSpeedPolicy.ShouldSyncMoverFreeMoveSpeed(true, current, previous, original, target)
                || MerchantSpeedPolicy.ShouldSyncMoverFreeMoveSpeed(true, current, previousOwned, original, target))
                return MoverSpeedField.FreeMove;
        }
        return MoverSpeedField.None;
    }

    private static void RollBack(Component actor, ref PendingRollback rollback)
    {
        if (rollback.WalkWritten)
        {
            if (MerchantSpeedPolicy.MatchesSpeed(ReadWalkSpeed(actor), rollback.Target))
                WriteWalkSpeed(actor, rollback.PreviousWalk);
            rollback.WalkWritten = false;
        }

        var field = rollback.MoverField;
        if (field == MoverSpeedField.None) return;
        Mover mover = GetMover(actor);
        if (mover != null && Identity(mover) == rollback.MoverKey
            && (mover.goalMode == Mover.GoalMode.Off) == (field == MoverSpeedField.FreeMove))
        {
            float current = field == MoverSpeedField.Goal ? mover._goalSpeed : mover._moveSpeed;
            if (current > 0f && MerchantSpeedPolicy.MatchesSpeed(current, rollback.Target))
                WriteMoverSpeed(mover, field, rollback.PreviousMover);
        }
        rollback.MoverField = MoverSpeedField.None;
    }

    private static (IntPtr Pointer, int InstanceId) Identity(Component actor)
        => (actor.Pointer, actor.GetInstanceID());

    private static Mover GetMover(Component actor)
        => actor is Merchant merchant ? merchant._mover : ((Mule)actor)._mover;

    private static float ReadWalkSpeed(Component actor)
        => actor is Merchant merchant ? merchant.walkSpeed : ((Mule)actor).walkSpeed;

    private static void WriteWalkSpeed(Component actor, float speed)
    {
        if (actor is Merchant merchant) merchant.walkSpeed = speed;
        else ((Mule)actor).walkSpeed = speed;
    }

    private static void WriteMoverSpeed(Mover mover, MoverSpeedField field, float speed)
    {
        if (field == MoverSpeedField.Goal) mover._goalSpeed = speed;
        else mover._moveSpeed = speed;
    }

    private static bool HasRoom(Dictionary<(IntPtr Pointer, int InstanceId), TrackedSpeed> claims)
    {
        if (claims.Count < MaxClaimsPerType) return true;

        Span<(IntPtr Pointer, int InstanceId)> stale = stackalloc (IntPtr, int)[MaxClaimsPerType];
        int count = 0;
        foreach (var key in claims.Keys)
        {
            var actor = UnityEngine.Object.FindObjectFromInstanceID(key.InstanceId);
            if (actor == null || actor.Pointer != key.Pointer)
                stale[count++] = key;
        }
        for (int i = 0; i < count; i++) claims.Remove(stale[i]);
        // Leave new actors at native speed when every slot belongs to a live object.
        return claims.Count < MaxClaimsPerType;
    }

    private static bool ReadEnabled()
    {
        try { return ModConfig.Enabled != null && ModConfig.Enabled.Value; }
        catch (Exception e) { LogOnce("Mod toggle", e); return false; }
    }

    private static float ReadMerchantMultiplier(bool enabled, float islandMultiplier)
    {
        if (islandMultiplier <= 1f) return 1f;
        try
        {
            return MerchantSpeedPolicy.ResolveMerchantTargetMultiplier(enabled,
                NetworkBigBoss.HasWorldAuth, ProgramDirector.IsClient, islandMultiplier);
        }
        catch (Exception e) { LogOnce("world authority", e); return 1f; }
    }

    private static float ReadIslandMultiplier()
        => ReadIslandWidthMultiplier(MerchantSpeedPolicy.MaxSpeedMultiplier, logMerchantObservation: true);

    internal static float ReadIslandWidthMultiplier(float maxMultiplier)
        => ReadIslandWidthMultiplier(maxMultiplier, logMerchantObservation: false);

    private static float ReadIslandWidthMultiplier(float maxMultiplier, bool logMerchantObservation)
    {
        try
        {
            if (!Managers.InstExists) return 1f;
            var managers = Managers.Inst;
            if (managers == null) return 1f;

            var ground = World.GroundCollider;
            var levelGround = ReadLevelGround(managers.level);
            IntPtr groundPtr = ground != null ? ground.Pointer : IntPtr.Zero;
            bool aligned = ground != null
                ? (levelGround == null || groundPtr == levelGround.Pointer)
                : levelGround == null;
            float groundWidth = ground != null ? ground.size.x : 0f;
            float left = 0f, right = 0f, margin = 0f;
            if (aligned && (!float.IsFinite(groundWidth) || groundWidth <= 0f))
            {
                var world = managers.world;
                var bounds = world != null ? world.worldBounds : null;
                if (bounds != null)
                {
                    left = bounds.left;
                    right = bounds.right;
                    margin = World.WorldBoundsMargin;
                }
            }

            float width = MerchantSpeedPolicy.ResolveActualIslandWidth(groundWidth, left, right, margin);
            var game = managers.game;
            LevelConfig config = game != null ? game.currentLevelConfig : null;
            float baseline = config != null ? config.minLevelWidth : 0f;
            int difficulty = aligned && config != null ? ReadDifficultyAddition() : 0;
            float multiplier = aligned
                ? MerchantSpeedPolicy.ComputeWidthMultiplier(width, baseline, difficulty, maxMultiplier) : 1f;
            if (!logMerchantObservation) return multiplier;

            var observation = (groundPtr, MathF.Round(width),
                config != null ? config.Pointer : IntPtr.Zero, baseline, difficulty, multiplier);
            if (!_lastWidthObservation.HasValue || !_lastWidthObservation.Value.Equals(observation))
            {
                _lastWidthObservation = observation;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                    $"[MerchantSpeed] island={width:0.#} baseline={baseline:0.#}+{difficulty} multiplier={multiplier:0.###}");
            }
            return multiplier;
        }
        catch (Exception e) { LogOnce("island width", e); return 1f; }
    }

    private static BoxCollider2D ReadLevelGround(Level level)
    {
        if (level == null) return null;
        try { return level.GroundCollider; }
        catch (Exception) { return null; }
    }

    private static int ReadDifficultyAddition()
    {
        try
        {
            var biome = BiomeHolder.Inst;
            var campaign = CampaignSaveData.current;
            if (biome == null || campaign == null) return 0;
            var levels = biome.difficultyLevels;
            return levels != null && levels.TryGetValue(campaign.difficultyLevel, out DifficultyData diff)
                && diff != null ? diff.levelSizeAddition : 0;
        }
        catch (Exception e) { LogOnce("difficulty bonus", e); return 0; }
    }

    private static void LogOnce(string operation, Exception exception)
    {
        if (!LoggedErrors.Add(operation)) return;
        try
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[MerchantSpeed] {operation}: {exception.Message}");
        }
        catch (Exception)
        {
            // Logging failure must not interrupt the original Unity callback.
        }
    }
}
