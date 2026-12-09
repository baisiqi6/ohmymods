using System;
using System.Globalization;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// 帧耗时看门狗（2026-09-24 玩家报告两次明显卡顿、日志无错误，需帧级证据定位）。
/// 每帧读 unscaledDeltaTime：超过 100ms 且过了启动暖机（600 帧）记一行，带当时上下文——
/// GC 代际收集数（卡顿=分配压力的铁证）、面板/暂停/武士冲刺状态。有界：会话 ≤16 行、
/// 行间 ≥2s；&gt;1s 的帧大概率是切屏/失焦，照记但标注。纯只读诊断，不改任何行为。
/// 对抗审查豁免依据（边界规则）：logging-only、只读、有界，先例=守家图腾候选诊断（PR #36）。
/// </summary>
internal static class PatchDiag_FrameWatch
{
    private const float ThresholdSeconds = 0.1f;
    private const int WarmupFrames = 600, MaxLines = 16;
    private const float MinGapSeconds = 2f;

    private static int _lines;
    private static float _lastLineAt = -10f;
    private static int _lastGen0, _lastGen1;
    private const int SummaryCapacity = 2048, MaxSummaries = 24;
    private static readonly float[] Samples = new float[SummaryCapacity];
    private static readonly float[] Sorted = new float[SummaryCapacity];
    private static double _activeSeconds;
    private static float _summaryMax;
    private static int _summaryFrames, _summaries, _lastSummaryGen0, _lastSummaryGen1, _summaryGc0, _summaryGc1;
    private static bool _summaryPaused;

    internal static void Tick()
    {
        try
        {
#if IL2CPP
            if ((_lines >= MaxLines && _summaries >= MaxSummaries) || Il2CppFastRead.FrameCount() < WarmupFrames) return;
            float dt = Il2CppFastRead.UnscaledDeltaTimeNow();
#else
            if ((_lines >= MaxLines && _summaries >= MaxSummaries) || Time.frameCount < WarmupFrames) return;
            float dt = Time.unscaledDeltaTime;
#endif
            if (_lines < MaxLines && !(dt < ThresholdSeconds)) LogHitch(dt);
            if (_summaries < MaxSummaries && dt > 0f && float.IsFinite(dt))
            {
#if IL2CPP
                bool active = Il2CppFastRead.TimeScale() > 0f;
#else
                bool active = Time.timeScale > 0f;
#endif
                if (active) Sample(dt);
                else PauseSummaryGc();
            }
        }
        catch
        {
            // 诊断失败不得影响任何帧。
        }
    }

    private static void LogHitch(float dt)
    {
#if IL2CPP
        float now = Il2CppFastRead.UnscaledTimeNow();
#else
        float now = Time.unscaledTime;
#endif
        if (now - _lastLineAt < MinGapSeconds) return;
        _lastLineAt = now;

        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1);
        int gc0 = Math.Max(0, gen0 - _lastGen0), gc1 = Math.Max(0, gen1 - _lastGen1);
        _lastGen0 = gen0; _lastGen1 = gen1;

        _lines++;
        string hint = dt > 1f ? " (likely focus loss / scene work)" : "";
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
#if IL2CPP
            "[FrameWatch] dt=" + (dt * 1000f).ToString("0") + "ms frame=" + Il2CppFastRead.FrameCount()
            + " timeScale=" + Il2CppFastRead.TimeScale().ToString("0.##")
#else
            "[FrameWatch] dt=" + (dt * 1000f).ToString("0") + "ms frame=" + Time.frameCount
            + " timeScale=" + Time.timeScale.ToString("0.##")
#endif
            + " panel=" + ModPanel.IsShown
            + " panelPaused=" + PatchUI_PanelFocus.Engaged
            + " samuraiCut=" + PatchRoles_SamuraiPowerDash.ActiveCutLeases
            + " gc0=" + gc0 + " gc1=" + gc1
            + hint);
    }

    private static void PauseSummaryGc()
    {
        if (_summaryFrames == 0 || _summaryPaused) return;
        _summaryGc0 += Math.Max(0, GC.CollectionCount(0) - _lastSummaryGen0);
        _summaryGc1 += Math.Max(0, GC.CollectionCount(1) - _lastSummaryGen1);
        _summaryPaused = true;
    }

    private static void Sample(float dt)
    {
        if (_summaryFrames == 0 || _summaryPaused)
        {
            _lastSummaryGen0 = GC.CollectionCount(0);
            _lastSummaryGen1 = GC.CollectionCount(1);
            _summaryPaused = false;
        }
        KeepTail(dt, _summaryFrames++);
        _summaryMax = Math.Max(_summaryMax, dt);
        _activeSeconds += dt;
        if (_activeSeconds < 30d || _summaryFrames < 60) return;

        int count = Math.Min(_summaryFrames, SummaryCapacity);
        Array.Copy(Samples, Sorted, count);
        Sorted.AsSpan(0, count).Sort();
        int p99Index = count - 1 - Math.Min(_summaryFrames / 100, count - 1);
        int slowCount = Math.Min((_summaryFrames + 99) / 100, count);
        double slowSeconds = 0d;
        for (int i = count - slowCount; i < count; i++) slowSeconds += Sorted[i];
        double avg = 1000d * _activeSeconds / _summaryFrames;
        int gc0 = _summaryGc0 + Math.Max(0, GC.CollectionCount(0) - _lastSummaryGen0);
        int gc1 = _summaryGc1 + Math.Max(0, GC.CollectionCount(1) - _lastSummaryGen1);
        string line = string.Create(CultureInfo.InvariantCulture,
            $"[FrameWatch] summary window={_activeSeconds:0.0}s frames={_summaryFrames} avg={avg:0.0}ms ({1000d / avg:0}fps) p99={Sorted[p99Index] * 1000f:0.0}ms low1={slowCount / slowSeconds:0}fps max={_summaryMax * 1000f:0.0}ms gc0={gc0} gc1={gc1}");
        _summaries++;
        _summaryFrames = 0;
        _activeSeconds = 0d;
        _summaryMax = 0f;
        _summaryGc0 = 0;
        _summaryGc1 = 0;
        _summaryPaused = false;
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(line);
    }

    // 72 fps already exceeds 2048 frames in 30s. Keep the actual slow tail in a min heap
    // instead of dropping early frames or diluting the 1% low with a capped frame count.
    private static void KeepTail(float dt, int frames)
    {
        if (frames < SummaryCapacity)
        {
            Samples[frames] = dt;
            if (frames == SummaryCapacity - 1)
                for (int i = SummaryCapacity / 2 - 1; i >= 0; i--) SiftDown(i, Samples[i]);
        }
        else if (dt > Samples[0])
        {
            SiftDown(0, dt);
        }
    }

    private static void SiftDown(int index, float value)
    {
        for (int child = index * 2 + 1; child < SummaryCapacity; child = index * 2 + 1)
        {
            if (child + 1 < SummaryCapacity && Samples[child + 1] < Samples[child]) child++;
            if (Samples[child] >= value) break;
            Samples[index] = Samples[child];
            index = child;
        }
        Samples[index] = value;
    }
}
