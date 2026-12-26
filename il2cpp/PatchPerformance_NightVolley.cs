using System;
using System.Collections;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// Night-volley performance probe.  The defense-depth clamps put every archer
/// inside bow range, so volley sizes can exceed the native peak by several
/// times; each Arrow carries a Rigidbody2D, a trigger collider and a
/// TrailRenderer, and the fixed shoot cooldown synchronises volleys into
/// spikes.  Sample concurrent arrows plus frame times and log only when it
/// matters (many arrows or slow frames), deduplicated by coarse bands.
///
/// Hosted on a World coroutine (per-frame yields): Director.Update proved
/// unhookable in 2.4.0 (AOT inlining), so the original postfix never ran.
///
/// 天亮顿挫诊断扩展：用户报告"每天天刚亮时卡很久"，怀疑是原生每日自动存档
/// 在天亮时刻触发的一次性长顿挫。为此在夜间探针之外新增独立的天亮采样窗口
/// （累计区间 5.5<t<7.0），用单独一套累计器量化该时段的 avg/max 帧耗时，
/// 两套累计器互不污染；夜间探针（>=17.5 或 <=5.5）的口径与日志完全不变。
/// </summary>
public static class PatchPerformance_NightVolley
{
    internal static Func<int> ActiveArrowCountProvider = null;
    private const float SampleInterval = 15f;
    private const int ArrowLogThreshold = 30;
    private const float SlowFrameMs = 25f;

    private static IntPtr _probeWorld;
    // OnLevelLoaded can be raised more than once while a scene is settling and
    // the wrapper pointer is not guaranteed to be stable across those raises.
    // A generation token lets the newest probe retire every older coroutine at
    // its next yield, so diagnostics never accumulate across reloads.
    private static int _probeGeneration;
    private static float _nextSampleAt;
    private static float _frameSum;
    private static float _frameMax;
    private static int _frameCount;
    // 天亮窗口独立累计器（与上方夜间累计器互不污染）：
    // 诊断每日天亮顿挫（疑原生自动存档）的量化探针专用，
    // 仅在 5.5<t<7.0 时段的帧会计入这里。
    private static float _dawnFrameSum;
    private static float _dawnFrameMax;
    private static int _dawnFrameCount;
    // Low-frequency state probe for reports that workers stay in night posture
    // and enemy waves arrive late.  This is diagnostics only: it never writes
    // Director/Kingdom time or changes the native scheduler.
    private static float _nextClockSampleAt;
    private static bool _lastClockNight;
    private static bool _lastClockDaytime;
    private static int _lastClockDay = -1;
    private static bool _clockStateInitialized;
    private static float _nextClockProbeAt;
    private static System.Collections.Generic.HashSet<string> _loggedBands
        = new System.Collections.Generic.HashSet<string>();

    internal static bool TryStartProbe(World world, out int generation)
    {
        generation = 0;
        if (!Live(world)) return false;

        IntPtr pointer;
        try { pointer = world.Pointer; }
        catch { return false; }
        if (pointer == IntPtr.Zero || _probeWorld == pointer) return false;

        _probeWorld = pointer;
        generation = unchecked(++_probeGeneration);
        _loggedBands.Clear();
        _nextSampleAt = 0f;
        _frameSum = 0f;
        _frameMax = 0f;
        _frameCount = 0;
        _dawnFrameSum = 0f;
        _dawnFrameMax = 0f;
        _dawnFrameCount = 0;
        _nextClockSampleAt = 0f;
        _nextClockProbeAt = 0f;
        _clockStateInitialized = false;
        _lastClockDay = -1;
        return true;
    }

    internal static IEnumerator ProbeRoutine(World world, int generation)
    {
        if (!IsCurrentProbe(world, generation)) yield break;
        while (Live(world) && Live(world.gameObject))
        {
            yield return null;
            if (!IsCurrentProbe(world, generation)) yield break;
            if (!ModConfig.Enabled.Value) continue;

#if IL2CPP
            float now = Il2CppFastRead.UnscaledTimeNow();
            float dt = Il2CppFastRead.DeltaTime();
#else
            float now = Time.unscaledTime;
            float dt = Time.deltaTime;
#endif
            EmitClockSample(now);
            if (dt > 0f && dt < 1f)
            {
                _frameSum += dt;
                _frameCount++;
                if (dt > _frameMax) _frameMax = dt;

                // 天亮窗口累计：夜间窗口先判，5.0~5.5 重叠期归夜间探针，
                // 只有 5.5<t<7.0 的帧计入 dawn 累计器，两套累计器互不污染。
                if (TryReadClock(out float hour) && !IsNightWindow(hour) && IsDawnWindow(hour))
                {
                    _dawnFrameSum += dt;
                    _dawnFrameCount++;
                    if (dt > _dawnFrameMax) _dawnFrameMax = dt;
                }
            }

            if (_nextSampleAt == 0f) { _nextSampleAt = now + SampleInterval; continue; }
            if (now < _nextSampleAt) continue;
            _nextSampleAt = now + SampleInterval;

            try { EmitSample(); EmitDawnSample(); }
            catch (Exception e)
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogError("[DefensePerf] " + e);
            }
        }
    }

    private static bool IsCurrentProbe(World world, int generation)
    {
        try
        {
            return Live(world) && generation == _probeGeneration
                && _probeWorld == world.Pointer;
        }
        catch { return false; }
    }

    /// <summary>
    /// Emits a bounded, state-change/30-second snapshot of the native clock.
    /// The three values are intentionally logged together because peasants use
    /// Kingdom.isDaytime while serpent/enemy scheduling uses Director.IsNight.
    /// A mismatch or a frozen currentTime is actionable evidence; changing any
    /// of them here would corrupt save, farming, and wave scheduling.
    /// 2026-09-30 血月诊断（只读，非修复）：仅在真正输出日志时追加
    /// clockSpeed/kingdomSafe/worldAuth/redMoon/darkness/endlessNight/
    /// dangerous/enemyState/gameState/playing 列。状态每 0.25 秒检查一次，
    /// 扩展列仅输出时读取，enemies/game 为空时写 none。
    /// </summary>
    private static void EmitClockSample(float now)
    {
        if (now < _nextClockProbeAt) return;
        _nextClockProbeAt = now + 0.25f;
        Managers managers = Managers.Inst;
        Director director = Live(managers) ? managers.director : null;
        Kingdom kingdom = Live(managers) ? managers.kingdom : null;
        if (!Live(director) || !Live(kingdom)) return;
        Game game = managers.game;
#if IL2CPP
        if (Live(game) && Il2CppFastRead.GameState(game) == Game.State.Menu && Il2CppFastRead.TimeScale() <= 0f) return;
#else
        if (game != null && game.state == Game.State.Menu && Time.timeScale <= 0f) return;
#endif

        bool isNight = director.IsNight;
#if IL2CPP
        bool isDaytime = Il2CppFastRead.KingdomIsDaytime(kingdom);
#else
        bool isDaytime = kingdom.isDaytime;
#endif
        int islandDays = director.CurrentIslandDays;
        bool changed = !_clockStateInitialized
            || isNight != _lastClockNight
            || isDaytime != _lastClockDaytime
            || islandDays != _lastClockDay;
        if (!changed && now < _nextClockSampleAt) return;

        _clockStateInitialized = true;
        _lastClockNight = isNight;
        _lastClockDaytime = isDaytime;
        _lastClockDay = islandDays;
        _nextClockSampleAt = now + 30f;

        // 仅在真正要输出日志时读取这些只读诊断列（非每帧）。
        EnemyManager enemies = managers.enemies;

        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
            "[ClockDiag] t=" + director.currentTime.ToString("F2")
            + " isNight=" + isNight
            + " kingdomDaytime=" + isDaytime
            + " islandDays=" + islandDays
            + " timeScale=" + Time.timeScale.ToString("F2")
            + " clockSpeed=" + director.ClockSpeedModifier.ToString("F2")
            + " kingdomSafe=" + kingdom.isSafe
            + " worldAuth=" + NetworkBigBoss.HasWorldAuth
            + " redMoon=" + (enemies != null ? enemies.isRedMoon.ToString() : "none")
            + " darkness=" + (enemies != null ? enemies.isDarkness.ToString() : "none")
            + " endlessNight=" + (enemies != null ? enemies.isEndlessNight.ToString() : "none")
            + " dangerous=" + (enemies != null ? enemies.IsDangerous.ToString() : "none")
            + " enemyState=" + (enemies != null ? enemies.GetOutput() : "none")
            + " gameState=" + (game != null ? game.state.ToString() : "none")
            + " playing=" + (game != null ? (game.state == Game.State.Playing).ToString() : "none"));
    }

    // The staggered-volley design targets night wall defense only; daytime
    // wildlife hunting never masses volleys, so skip its windows entirely
    // (also saves the FindObjectsOfType scan during the day).
    private static bool Live(UnityEngine.Object value)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(value);
#else
        return value != null;
#endif
    }

    private static bool TryReadClock(out float hour)
    {
        var managers = Managers.Inst;
        Director director = Live(managers) ? managers.director : null;
        // Keep the native clock semantics on every interop lane.
        hour = Live(director) ? director.currentTime : float.NaN;
        return !float.IsNaN(hour);
    }

    private static bool IsNightWindow() => TryReadClock(out float hour) && IsNightWindow(hour);
    private static bool IsNightWindow(float hour) => hour >= 17.5f || hour <= 5.5f;

    // The overlap with the night window belongs to the night probe.
    private static bool IsDawnWindow(float hour) => hour >= 5.0f && hour <= 7.0f;

    private static void EmitSample()
    {
        float avgMs = _frameCount > 0 ? _frameSum / _frameCount * 1000f : 0f;
        float maxMs = _frameMax * 1000f;
        _frameSum = 0f;
        _frameMax = 0f;
        _frameCount = 0;
        if (avgMs <= 0f) return;
        if (!IsNightWindow()) return;

        int arrowCount = ActiveArrowCountProvider?.Invoke() ?? (UnityEngine.Object.FindObjectsOfType<Arrow>()?.Length ?? 0);
        if (arrowCount < ArrowLogThreshold && maxMs < SlowFrameMs) return;

        float timeOfDay = Managers.Inst != null && Managers.Inst.director != null
            ? Managers.Inst.director.currentTime : -1f;
        string band = (arrowCount / 30) + "|" + (int)(maxMs / 10f);
        if (!_loggedBands.Add(band)) return;

        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
            "[DefensePerf] arrows=" + arrowCount
            + " avgFrame=" + avgMs.ToString("F1") + "ms"
            + " maxFrame=" + maxMs.ToString("F1") + "ms"
            + " t=" + timeOfDay.ToString("F1") + "h");
    }

    // 天亮采样输出：与夜间探针共用 15s 采样节拍，但累计与输出完全独立。
    // 天亮没有箭雨，不需要 arrows 计数；也不做阈值过滤与频段去重——
    // 窗口很短（约 1.5 游戏小时），每 15s 一行直接输出，用来量化
    // 每日天亮顿挫（疑原生自动存档）的 avg/max 帧幅度。
    private static void EmitDawnSample()
    {
        float timeOfDay = Managers.Inst != null && Managers.Inst.director != null
            ? Managers.Inst.director.currentTime : -1f;

        // 窗口结束（t>=7.0）：清零 dawn 累计器（丢弃跨窗残留），等明天再累计。
        if (timeOfDay >= 7.0f)
        {
            _dawnFrameSum = 0f;
            _dawnFrameMax = 0f;
            _dawnFrameCount = 0;
            return;
        }

        if (_dawnFrameCount == 0) return;
        float avgMs = _dawnFrameSum / _dawnFrameCount * 1000f;
        float maxMs = _dawnFrameMax * 1000f;
        _dawnFrameSum = 0f;
        _dawnFrameMax = 0f;
        _dawnFrameCount = 0;
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
            "[DefensePerf] dawn: avgFrame=" + avgMs.ToString("F1") + "ms"
            + " maxFrame=" + maxMs.ToString("F1") + "ms"
            + " t=" + timeOfDay.ToString("F1") + "h");
    }
}

[HarmonyPatch(typeof(World), nameof(World.OnLevelLoaded))]
public static class World_NightVolley_Probe_Host_Patch
{
    [HarmonyPostfix]
    private static void Postfix(World __instance)
    {
        if (!ModConfig.Enabled.Value || __instance == null) return;
        try
        {
            if (!PatchPerformance_NightVolley.TryStartProbe(__instance, out int generation))
                return;
            __instance.StartCoroutine(
                PatchPerformance_NightVolley.ProbeRoutine(__instance, generation).WrapToIl2Cpp());
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[DefensePerf] probe start failed: " + e);
        }
    }
}
