using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;
using static KingdomEnhancedMod.ArcherEarlyRetreatPolicy;

namespace KingdomEnhancedMod;

[HarmonyPatch(typeof(World), nameof(World.OnLevelLoaded))]
internal static class PatchRoles_ArcherEarlyRetreat
{
    private const float TickInterval = 2f;
    private const int ThreatLogLimit = 4;

    // World coroutine and Archer lifecycle callbacks run on the Unity thread.
    private static readonly Dictionary<IntPtr, Entry> Entries = new();
    private static readonly HashSet<string> LoggedErrors = new();
    private static IntPtr _supervisorWorld;
    private static int _supervisorGeneration;
    private static bool _loggedActive;
    private static int _threatLogs;

    private sealed class Entry
    {
        internal Archer Archer;
        internal int GoId;
        internal float Original;
        internal float LastWritten;
        internal Side LatchedSide;
        internal bool ThreatLatched;
        internal bool Seen;
    }

    private readonly record struct DuskSchedule(bool Available, float Dawn, float Evening, float Night);

    [HarmonyPostfix]
    internal static void Postfix(World __instance)
    {
        try
        {
            if (__instance == null || __instance.gameObject == null) return;
            IntPtr pointer = __instance.Pointer;
            if (pointer == IntPtr.Zero) return;

            RestoreAllAndClear();
            if (_supervisorWorld != pointer)
            {
                _loggedActive = false;
                _threatLogs = 0;
            }

            _supervisorWorld = pointer;
            int generation = ++_supervisorGeneration;
            __instance.StartCoroutine(SupervisorRoutine(__instance, generation).WrapToIl2Cpp());
        }
        catch (Exception e) { LogOnce("start supervisor", e); }
    }

    private static IEnumerator SupervisorRoutine(World world, int generation)
    {
        var wait = new WaitForSeconds(TickInterval);
        try
        {
            while (IsCurrentSupervisor(world, generation))
            {
                yield return wait;
                if (!IsCurrentSupervisor(world, generation)) yield break;
                Tick(world);
            }
        }
        finally
        {
            if (generation == _supervisorGeneration)
            {
                RestoreAllAndClear();
                _supervisorWorld = IntPtr.Zero;
            }
        }
    }

    private static bool IsCurrentSupervisor(World world, int generation)
    {
        try
        {
            return generation == _supervisorGeneration && world != null && world.gameObject != null
                && _supervisorWorld == world.Pointer;
        }
        catch (Exception e)
        {
            LogOnce("check supervisor world", e);
            return false;
        }
    }

    internal static void Tick(World world)
    {
        try
        {
            if (ModConfig.Enabled == null || !ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth)
            {
                RestoreAllAndClear();
                return;
            }

            var managers = Managers.Inst;
            var game = managers?.game;
            var currentWorld = managers?.world;
            var kingdom = managers?.kingdom;
            var director = managers?.director;
            if (game == null || game.state != Game.State.Playing || world == null || currentWorld == null
                || world.Pointer != _supervisorWorld || currentWorld.Pointer != world.Pointer
                || kingdom == null || director == null)
            {
                RestoreAllAndClear();
                return;
            }
            if (Time.timeScale <= 0f) return;

            var times = director.CurrentTimesOfDay;
            DuskSchedule dusk = times != null ? new DuskSchedule(true, times.dawnStart, times.eveningStart, times.nightStart)
                : default;
            float leftWall = kingdom.GetBorderSideIntact(Side.Left);
            float rightWall = kingdom.GetBorderSideIntact(Side.Right);
            ThreatSnapshot threats = ReadThreats(managers.enemies, leftWall, rightWall, kingdom.campfirePosition);

            int recalled = 0;
            int released = 0;
            var archers = UnitScanCache.GetArchers(TickInterval);
            if (archers != null)
            {
                foreach (var archer in archers)
                {
                    try
                    {
                        var change = UpdateArcher(archer, dusk, threats, leftWall, rightWall);
                        if (change.Recalled) recalled++;
                        if (change.Released) released++;
                    }
                    catch (Exception e)
                    {
                        RestoreAndForget(archer);
                        LogOnce("update archer", e);
                    }
                }
            }

            PruneUnseen();
            if (!_loggedActive && Entries.Count > 0)
            {
                _loggedActive = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo($"[ArcherEarlyRetreat] active, archers={Entries.Count}");
            }
            if (_threatLogs < ThreatLogLimit && (recalled != 0 || released != 0))
            {
                _threatLogs++;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                    $"[ArcherEarlyRetreat] recalled={recalled}, released={released}");
            }
        }
        catch (Exception e) { LogOnce("tick", e); }
    }

    private static ThreatSnapshot ReadThreats(EnemyManager manager, float leftWall, float rightWall, float campfire)
    {
        ThreatSnapshot snapshot = default;
        var enemies = manager != null ? manager._enemies : null;
        if (enemies == null) return snapshot;

        foreach (var enemy in enemies)
        {
            try
            {
                if (enemy == null || enemy.Pointer == IntPtr.Zero) continue;
                var go = enemy.gameObject;
                if (go == null || !go.activeInHierarchy || !enemy.isAttacking || enemy.shouldRetreat
                    || enemy.IsDespawning || enemy.loot != null)
                    continue;

                var damageable = enemy.damageable;
                if (damageable != null && damageable.isDead) continue;
                AccumulateEnemyThreat(ref snapshot, enemy.transform.position.x, leftWall, rightWall, campfire);
            }
            catch (Exception e) { LogOnce("read enemy", e); }
        }
        return snapshot;
    }

    private static (bool Recalled, bool Released) UpdateArcher(Archer archer, in DuskSchedule dusk,
        in ThreatSnapshot threats, float leftWall, float rightWall)
    {
        if (archer == null || archer.Pointer == IntPtr.Zero) return default;

        IntPtr pointer = archer.Pointer;
        var go = archer.gameObject;
        Side side = archer._guardSide;
        if (go == null || !go.activeInHierarchy || !archer.enabled || (side != Side.Left && side != Side.Right)
            || !IsFreeArcher(archer, go))
        {
            RestoreAndForget(archer);
            return default;
        }

        var position = archer.transform.position;
        if (!(position.y <= 2.5f))
        {
            RestoreAndForget(archer);
            return default;
        }

        int goId = go.GetInstanceID();
        float current = archer.returnToWallTime;
        Entries.TryGetValue(pointer, out Entry entry);
        if (entry != null && entry.GoId != goId)
        {
            // The pointer now belongs to another root. There is no safe write-back.
            Entries.Remove(pointer);
            entry = null;
        }

        if (entry == null || !current.Equals(entry.LastWritten))
        {
            if (!float.IsFinite(current) || current <= 0f)
            {
                Entries.Remove(pointer);
                return default;
            }
            if (entry == null)
            {
                entry = new Entry { GoId = goId };
                Entries.Add(pointer, entry);
            }
            entry.Original = current;
            entry.LastWritten = current;
        }

        entry.Archer = archer;
        entry.Seen = true;
        bool wasLatched = entry.ThreatLatched;
        bool latchedForSide = wasLatched && entry.LatchedSide == side;
        float outside = side == Side.Left ? leftWall - position.x : position.x - rightWall;
        SideThreat threat = side == Side.Left ? threats.Left : threats.Right;
        float duskReturnTime = ComputeDuskReturnTime(entry.Original, dusk.Available, dusk.Dawn, dusk.Evening, dusk.Night);
        float target = EvaluateTargetReturnTime(entry.Original, duskReturnTime, outside, archer.runSpeed,
            in threat, latchedForSide, out bool nextLatched);

        if (!current.Equals(target))
        {
            archer.returnToWallTime = target;
            entry.LastWritten = target;
        }
        entry.LatchedSide = side;
        entry.ThreatLatched = nextLatched;
        return (nextLatched && !latchedForSide, wasLatched && !nextLatched);
    }

    private static bool IsFreeArcher(Archer archer, GameObject go)
    {
        if (archer._knight != null || archer.inGuardSlot || archer._guardSlot != null) return false;

        var damageable = archer._damageable;
        if (damageable != null && damageable.isDead) return false;
        var character = archer._character;
        if (character != null && (character.inert || character.grabbed || character.isStationary)) return false;
        var embarkee = archer._embarkee;
        if (embarkee != null && (embarkee.IsEmbarked || embarkee.IsTargetingEmbarkable
            || embarkee.EmbarkableTarget != null))
            return false;

        return !HeavyShieldIdentity.IsKnownCareerRoot(go) && archer.GetFormation() == null
            && !archer.ShouldPlayerControl();
    }

    private static void PruneUnseen()
    {
        // On .NET 6/8, removing keys does not invalidate dictionary enumeration.
        foreach (var (pointer, entry) in Entries)
        {
            if (entry.Seen)
            {
                entry.Seen = false;
                continue;
            }

            try
            {
                var archer = entry.Archer;
                var go = archer != null && archer.Pointer == pointer ? archer.gameObject : null;
                if (go != null && go.activeInHierarchy && archer.enabled && go.GetInstanceID() == entry.GoId)
                    continue;
                Entries.Remove(pointer);
                Restore(archer, pointer, entry);
            }
            catch (Exception e)
            {
                Entries.Remove(pointer);
                LogOnce("prune archer", e);
            }
        }
    }

    internal static void RestoreAndForget(Archer archer)
    {
        try
        {
            if (archer == null) return;
            IntPtr pointer = archer.Pointer;
            if (Entries.Remove(pointer, out Entry entry))
                Restore(archer, pointer, entry);
        }
        catch (Exception e) { LogOnce("restore archer", e); }
    }

    internal static void RestoreAllAndClear()
    {
        foreach (var (pointer, entry) in Entries)
        {
            try { Restore(entry.Archer, pointer, entry); }
            catch (Exception e) { LogOnce("restore all archers", e); }
        }
        Entries.Clear();
    }

    private static void Restore(Archer archer, IntPtr pointer, Entry entry)
    {
        if (archer == null || archer.Pointer != pointer || entry.Original.Equals(entry.LastWritten)) return;
        var go = archer.gameObject;
        if (go != null && go.GetInstanceID() == entry.GoId && archer.returnToWallTime.Equals(entry.LastWritten))
            archer.returnToWallTime = entry.Original;
    }

    private static void LogOnce(string operation, Exception error)
    {
        try
        {
            if (LoggedErrors.Add(operation))
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[ArcherEarlyRetreat] {operation}: {error.Message}");
        }
        catch (Exception) { }
    }
}

[HarmonyPatch(typeof(Archer), nameof(Archer.OnDisable))]
internal static class ArcherEarlyRetreatOnDisable
{
    [HarmonyPrefix]
    internal static void Prefix(Archer __instance) => PatchRoles_ArcherEarlyRetreat.RestoreAndForget(__instance);
}

[HarmonyPatch(typeof(Archer), nameof(Archer.OnEnable))]
internal static class ArcherEarlyRetreatOnEnable
{
    [HarmonyPrefix]
    internal static void Prefix(Archer __instance) => PatchRoles_ArcherEarlyRetreat.RestoreAndForget(__instance);
}
