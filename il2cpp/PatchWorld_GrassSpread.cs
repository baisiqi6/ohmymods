using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

#if MONO
[HarmonyPatch]
#else
[HarmonyPatch(typeof(Grass._GrassUpdate_d__25), nameof(Grass._GrassUpdate_d__25.MoveNext))]
#endif
internal static class PatchWorld_GrassSpread
{
    private const int MaxLeases = 32;
    private const float WidthRefreshSeconds = 1f;

    // MoveNext runs on the Unity thread, and Expand can synchronously start another GrassUpdate.
    private static readonly HashSet<IntPtr> Active = new(MaxLeases);
    private static readonly Dictionary<IntPtr, IntervalLease> Pending = new(MaxLeases);
    private static readonly HashSet<string> LoggedErrors = new();
    private static (IntPtr World, float ReadAt, float Multiplier) _cachedWidth;

#if IL2CPP
    private static (int Frame, IntPtr World, bool IsWinter) _cachedWinter;
#endif

    internal readonly record struct IntervalLease(Grass Grass, IntPtr Pointer, float Original, float Applied);

#if MONO
    [HarmonyTargetMethod]
    private static System.Reflection.MethodBase TargetMethod()
        => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Grass), "GrassUpdate");

    [HarmonyPrefix]
    internal static void Prefix(object __instance, out IntervalLease __state)
#else
    [HarmonyPrefix]
    internal static void Prefix(Grass._GrassUpdate_d__25 __instance, out IntervalLease __state)
#endif
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.OtherUpd);
#endif
        __state = default;
        try
        {
            DrainPending();
            bool enabled = ModConfig.Enabled != null && ModConfig.Enabled.Value;
#if IL2CPP
            if (!enabled || !Il2CppFastRead.HasWorldAuth()) return;
#else
            if (!enabled || !NetworkBigBoss.HasWorldAuth || !Managers.InstExists) return;
            var world = Managers.Inst?.world;
            if (world == null || world.IsWinter) return;
#endif

#if MONO
            int state = MonoStateMachineHelper.GetField<int>(__instance, "<>1__state");
#else
            int state = __instance.__1__state;
#endif
            if (state != 0 && state != 1 && state != 2) return;
#if MONO
            var grass = MonoStateMachineHelper.GetField<Grass>(__instance, "<>4__this");
#else
            var grass = __instance.__4__this;
#endif
#if IL2CPP
            if (!Il2CppFastRead.IsLive(grass)) return;
#else
            if (grass == null) return;
#endif

            bool loopTick = state == 1 || state == 2;
            int stage = loopTick ? grass._stage : 0;
            int stageMax = loopTick ? Grass.STAGE_MAX : 0;
#if IL2CPP
            bool hasLeftPatch = loopTick && stage >= stageMax && Il2CppFastRead.IsLive(grass._leftPatch);
            bool hasRightPatch = hasLeftPatch && Il2CppFastRead.IsLive(grass._rightPatch);
#else
            bool hasLeftPatch = loopTick && stage >= stageMax && grass._leftPatch != null;
            bool hasRightPatch = hasLeftPatch && grass._rightPatch != null;
#endif
            if (!GrassSpreadPolicy.IsSpreadTick(state, stage, stageMax, hasLeftPatch, hasRightPatch))
                return; // Mature interior grass keeps the native wait and skips width and lease work.

#if IL2CPP
            // Most coroutine wakes never spread. Avoid singleton/season reads for those.
            var managers = Il2CppFastRead.ManagersInst();
            var world = Il2CppFastRead.IsLive(managers) ? managers.world : null;
            if (!Il2CppFastRead.IsLive(world) || IsWinter(world)) return;
#endif
            float multiplier = ReadMultiplier(world.Pointer);
            if (!GrassSpreadPolicy.ShouldAccelerateTick(true, true, false, multiplier,
                    state, stage, stageMax, hasLeftPatch, hasRightPatch))
                return;

            IntPtr pointer = grass.Pointer;
            if (pointer == IntPtr.Zero || Active.Count + Pending.Count >= MaxLeases
                || Active.Contains(pointer) || Pending.ContainsKey(pointer))
                return;

            float original = grass.updateInterval;
            float applied = GrassSpreadPolicy.ComputeScaledInterval(original, multiplier);
            if (applied.Equals(original)) return;

            // Record ownership before the setter, which can fail after writing.
            Active.Add(pointer);
            __state = new IntervalLease(grass, pointer, original, applied);
            grass.updateInterval = applied;
        }
        catch (Exception e)
        {
            Release(__state);
            __state = default;
            LogOnce("apply interval", e);
        }
    }

    [HarmonyFinalizer]
    internal static Exception Finalizer(Exception __exception, IntervalLease __state)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.OtherUpd);
#endif
        Release(__state);
        return __exception;
    }

    private static void Release(in IntervalLease lease)
    {
        if (lease.Pointer == IntPtr.Zero) return;
        try { Restore(lease); }
        catch (Exception e)
        {
            // Active and Pending share the same budget so a failed restore always has a slot.
            Pending[lease.Pointer] = lease;
            LogOnce("restore interval", e);
        }
        finally { Active.Remove(lease.Pointer); }
    }

    private static void Restore(in IntervalLease lease)
    {
#if IL2CPP
        if (Il2CppFastRead.IsLive(lease.Grass) && lease.Grass.updateInterval == lease.Applied)
#else
        if (lease.Grass != null && lease.Grass.updateInterval == lease.Applied)
#endif
            lease.Grass.updateInterval = lease.Original;
    }

    private static void DrainPending()
    {
        // .NET 6/8 dictionary enumerators permit removal of the restored entry.
        foreach (var (pointer, lease) in Pending)
        {
            try
            {
                Restore(lease);
                Pending.Remove(pointer);
            }
            catch (Exception e) { LogOnce("restore interval", e); }
        }
    }

#if IL2CPP
    private static bool IsWinter(World world)
    {
        int frame = Il2CppFastRead.FrameCount();
        if (frame <= 0) return world.IsWinter;
        IntPtr pointer = world.Pointer;
        if (_cachedWinter.Frame != frame || _cachedWinter.World != pointer)
            _cachedWinter = (frame, pointer, world.IsWinter);
        return _cachedWinter.IsWinter;
    }
#endif

    private static float ReadMultiplier(IntPtr world)
    {
        if (world == IntPtr.Zero) return 1f;
#if IL2CPP
        float now = Il2CppFastRead.UnscaledTimeNow();
#else
        float now = Time.unscaledTime;
#endif
        bool sameWorld = _cachedWidth.World == world;
        if (sameWorld && now >= _cachedWidth.ReadAt && now - _cachedWidth.ReadAt < WidthRefreshSeconds)
            return _cachedWidth.Multiplier;

        float previous = sameWorld ? _cachedWidth.Multiplier : 1f;
        float multiplier = PatchEconomy_MerchantSpeed.ReadIslandWidthMultiplier(GrassSpreadPolicy.MaxSpreadMultiplier);
        _cachedWidth = (world, now, multiplier);
        if (multiplier != previous)
        {
            try { KingdomEnhancedPlugin.Instance?.LogSource.LogInfo($"[GrassSpread] multiplier={multiplier:0.###}x"); }
            catch (Exception e) { LogOnce("log multiplier", e); }
        }
        return multiplier;
    }

    private static void LogOnce(string operation, Exception error)
    {
        try
        {
            if (LoggedErrors.Add(operation))
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[GrassSpread] {operation}: {error.Message}");
        }
        catch (Exception) { }
    }
}
