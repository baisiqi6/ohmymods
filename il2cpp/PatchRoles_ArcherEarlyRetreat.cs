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
#if !ANDROID && BIE
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        try
        {
            if (ModConfig.Enabled == null || !ModConfig.Enabled.Value || !HasWorldAuth())
            {
                RestoreAllAndClear();
                return;
            }

            var managers = Managers.Inst;
            var game = managers?.game;
            var currentWorld = managers?.world;
            var kingdom = managers?.kingdom;
            var director = managers?.director;
            if (!Live(game) || ReadGameState(game) != Game.State.Playing || !Live(world) || !Live(currentWorld)
                || world.Pointer != _supervisorWorld || currentWorld.Pointer != world.Pointer
                || !Live(kingdom) || !Live(director))
            {
                RestoreAllAndClear();
                return;
            }
            if (TimeScale() <= 0f) return;

            var times = director.CurrentTimesOfDay;
            DuskSchedule dusk = times != null ? new DuskSchedule(true, times.dawnStart, times.eveningStart, times.nightStart)
                : default;
            float leftWall = Border(kingdom, Side.Left);
            float rightWall = Border(kingdom, Side.Right);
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
#if !ANDROID && BIE
        finally { PatchDiag_FrameWatch.RecordPeriodic("archer-retreat", t0); }
#endif
    }

    private static ThreatSnapshot ReadThreats(EnemyManager manager, float leftWall, float rightWall, float campfire)
    {
        ThreatSnapshot snapshot = default;
        var enemies = Live(manager) ? manager._enemies : null;
        if (enemies == null) return snapshot;

        foreach (var enemy in enemies)
        {
            try
            {
                if (!Live(enemy) || enemy.Pointer == IntPtr.Zero) continue;
                var go = enemy.gameObject;
#if IL2CPP
                if (!Live(go) || !Active(go) || !enemy.isAttacking || enemy.shouldRetreat
                    || enemy.IsDespawning || Live(enemy.loot))
                    continue;
#else
                if (!Live(go) || !Active(go) || !enemy.isAttacking || enemy.shouldRetreat
                    || enemy.IsDespawning || enemy.loot != null)
                    continue;
#endif

                var damageable = enemy.damageable;
                if (Live(damageable) && IsDead(damageable)) continue;
                if (IsTreeLurker(enemy)) continue;
                AccumulateEnemyThreat(ref snapshot, Position(enemy.transform).x, leftWall, rightWall, campfire);
            }
            catch (Exception e) { LogOnce("read enemy", e); }
        }
        return snapshot;
    }

    private static bool IsTreeLurker(Enemy enemy)
    {
#if (KTC_GAME_248 || KTC_GAME_250) && !ANDROID
#if IL2CPP
        var lurker = enemy.TryCast<Lurker>();
#else
        var lurker = enemy as Lurker;
#endif
        if (!Live(lurker)) return false;
        if (lurker.isInTree) return true;

        var behaviour = lurker._behaviour;
        if (behaviour == null) return false;
#if IL2CPP
        var haglet = behaviour.TryCast<Coatsink.Common.Haglet>();
#else
        var haglet = behaviour as Coatsink.Common.Haglet;
#endif
        if (haglet == null) return false;

        int state = haglet.latestGoto;
        return state == Lurker.LurkInTree || state == Lurker.ClimbTree || state == Lurker.GoToTree;
#else
        return false;
#endif
    }

    private static (bool Recalled, bool Released) UpdateArcher(Archer archer, in DuskSchedule dusk,
        in ThreatSnapshot threats, float leftWall, float rightWall)
    {
        if (!Live(archer) || archer.Pointer == IntPtr.Zero) return default;

        IntPtr pointer = archer.Pointer;
        var go = archer.gameObject;
        Side side = archer._guardSide;
        if (!Live(go) || !Active(go) || !Enabled(archer) || (side != Side.Left && side != Side.Right)
            || !IsFreeArcher(archer, go))
        {
            RestoreAndForget(archer);
            return default;
        }

        var position = Position(archer.transform);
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
        if (Live(archer._knight) || InGuardSlot(archer) || Live(archer._guardSlot)) return false;

        var damageable = archer._damageable;
        if (Live(damageable) && IsDead(damageable)) return false;
        var character = archer._character;
        if (Live(character) && IsUnavailable(character)) return false;
        var embarkee = archer._embarkee;
#if IL2CPP
        if (Live(embarkee) && (IsEmbarked(embarkee) || embarkee.IsTargetingEmbarkable
            || Live(embarkee.EmbarkableTarget)))
            return false;
#else
        if (Live(embarkee) && (IsEmbarked(embarkee) || embarkee.IsTargetingEmbarkable
            || embarkee.EmbarkableTarget != null))
            return false;
#endif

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
                var go = Live(archer) && archer.Pointer == pointer ? archer.gameObject : null;
                if (Live(go) && Active(go) && Enabled(archer) && go.GetInstanceID() == entry.GoId)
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

#if IL2CPP
    private static bool Live(UnityEngine.Object value) => Il2CppFastRead.IsLive(value);
    private static bool Active(GameObject value) => Il2CppFastRead.ActiveInHierarchy(value);
    private static bool Enabled(Archer value) => Il2CppFastRead.BehaviourEnabled(value);
    private static Vector3 Position(Transform value) => Il2CppFastRead.Position(value);
    private static bool IsDead(Damageable value) => Il2CppFastRead.DamageableIsDead(value);
    private static bool InGuardSlot(Archer value) => Il2CppFastRead.ArcherInGuardSlot(value);
    private static bool IsEmbarked(Embarkee value) => Il2CppFastRead.EmbarkeeIsEmbarked(value);
    private static bool IsUnavailable(Character value) => Il2CppFastRead.CharacterInert(value)
        || Il2CppFastRead.CharacterGrabbed(value) || Il2CppFastRead.CharacterStationary(value);
    private static float Border(Kingdom value, Side side) => Il2CppFastRead.BorderSideIntact(value, side);
    private static float TimeScale() => Il2CppFastRead.TimeScale();
    private static bool HasWorldAuth() => Il2CppFastRead.HasWorldAuth();
    private static Game.State ReadGameState(Game value) => Il2CppFastRead.GameState(value);
#else
    private static bool Live(UnityEngine.Object value) => value != null;
    private static bool Active(GameObject value) => value.activeInHierarchy;
    private static bool Enabled(Archer value) => value.enabled;
    private static Vector3 Position(Transform value) => value.position;
    private static bool IsDead(Damageable value) => value.isDead;
    private static bool InGuardSlot(Archer value) => value.inGuardSlot;
    private static bool IsEmbarked(Embarkee value) => value.IsEmbarked;
    private static bool IsUnavailable(Character value) => value.inert || value.grabbed || value.isStationary;
    private static float Border(Kingdom value, Side side) => value.GetBorderSideIntact(side);
    private static float TimeScale() => Time.timeScale;
    private static bool HasWorldAuth() => NetworkBigBoss.HasWorldAuth;
    private static Game.State ReadGameState(Game value) => value.state;
#endif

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
