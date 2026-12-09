using System;
#if !FRAME_WATCH_HOST
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
#if IL2CPP
using Il2CppInterop.Runtime;
#endif
#endif

namespace KingdomEnhancedMod;

#if !FRAME_WATCH_HOST
/// <summary>Bounded frame timing and GC observations. Only emitted log lines allocate.</summary>
internal static class PatchDiag_FrameWatch
{
    private const int WarmupFrames = 600, MaxLines = 16, MaxSummaries = 24;
    private const float MinGapSeconds = 2f;
    private static readonly FrameWatchWindow Window = new();
    private static int _lines, _summaries;
    private static float _lastLineAt = -10f;
    private static int _lastGen0, _lastGen1, _sampleGen0, _sampleGen1;
    private static long _sampleClr;
    private static int _sampleFrame = -1;
#if IL2CPP
    private static bool _boehmUnavailable, _hasBoehmUsed, _hasBoehmGc, _boehmActive;
    private static long _sampleBoehm;
    private static int _sampleBoehmGc, _boehmGcWindow;
#endif

#if IL2CPP
    private static int FrameCount() => Il2CppFastRead.FrameCount();
    private static float TimeScale() => Il2CppFastRead.TimeScale();
#else
    private static int FrameCount() => Time.frameCount;
    private static float TimeScale() => Time.timeScale;
#endif

    internal readonly struct Timing : IDisposable
    {
        private readonly FrameWatchSection _section;
        private readonly long _start;

        internal Timing(FrameWatchSection section)
        {
            _section = section;
            _start = _summaries < MaxSummaries ? Stopwatch.GetTimestamp() : 0;
        }

        public void Dispose()
        {
            if (_start == 0) return;
            Record(_section, _start);
        }
    }

    private static void Record(FrameWatchSection section, long start, string tag = null)
    {
        if (_summaries >= MaxSummaries) return;
        long ticks = Stopwatch.GetTimestamp() - start;
        try
        {
            int frame = FrameCount();
            if (frame < WarmupFrames) return;
            Window.Record(frame, section, ticks, tag);
            if (section == FrameWatchSection.Update)
                Window.MarkActive(frame, TimeScale() > 0f && !ModPanel.IsShown);
        }
        catch { /* Diagnostic reads must not affect the player loop. */ }
    }

    internal static void RecordPeriodic(string tag, long start) => Record(FrameWatchSection.Periodic, start, tag);

    internal static void Tick()
    {
        try
        {
            if (_lines >= MaxLines && _summaries >= MaxSummaries) return;
            int frame = FrameCount();
            if (frame < WarmupFrames) return;
#if IL2CPP
            float dt = Il2CppFastRead.UnscaledDeltaTimeNow();
#else
            float dt = Time.unscaledDeltaTime;
#endif
            if (_summaries < MaxSummaries && _sampleFrame != frame)
            {
                long clr = GC.GetTotalAllocatedBytes(false);
                int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1);
                long boehmDelta = ReadBoehmDelta();
                bool consecutive = _sampleFrame == frame - 1;
                long clrDelta = consecutive ? Math.Max(0, clr - _sampleClr) : 0;
                int gc0 = consecutive ? Math.Max(0, gen0 - _sampleGen0) : 0;
                int gc1 = consecutive ? Math.Max(0, gen1 - _sampleGen1) : 0;
                if (!consecutive) boehmDelta = 0;
                bool sampled = Window.Finish(frame, dt, clrDelta, boehmDelta, gc0, gc1, out var timing, out bool slow);
                SyncBoehmPauseState(TimeScale() > 0f && !ModPanel.IsShown);
                _sampleFrame = frame;
                _sampleClr = clr;
                _sampleGen0 = gen0;
                _sampleGen1 = gen1;
                if (sampled && slow)
                    LogSlow(frame - 1, dt, timing, clrDelta, boehmDelta, gc0, gc1);
                if (sampled && Window.Ready) LogSummary();
            }
            if (_lines < MaxLines && dt >= 0.1f) LogHitch(dt, frame);
        }
        catch
        {
            // Diagnostics are fail-soft.
        }
    }

    private static long ReadBoehmDelta()
    {
#if IL2CPP
        if (!_boehmUnavailable)
        {
            try
            {
                long used = IL2CPP.il2cpp_gc_get_used_size();
                long delta = _hasBoehmUsed ? used - _sampleBoehm : 0;
                _sampleBoehm = used;
                _hasBoehmUsed = true;
                return delta;
            }
            catch { _boehmUnavailable = true; }
        }
#endif
        return 0;
    }

    private static void SyncBoehmPauseState(bool activeNow)
    {
#if IL2CPP
        if (_boehmUnavailable) return;
        try
        {
            if (!_hasBoehmGc)
            {
                _sampleBoehmGc = Il2CppSystem.GC.CollectionCount(0);
                _hasBoehmGc = true;
                _boehmActive = activeNow;
                return;
            }
            if (activeNow == _boehmActive) return;
            int currentGc = Il2CppSystem.GC.CollectionCount(0);
            if (!activeNow && Window.Frames > 0)
                _boehmGcWindow += Math.Max(0, currentGc - _sampleBoehmGc);
            _sampleBoehmGc = currentGc;
            _boehmActive = activeNow;
        }
        catch { _boehmUnavailable = true; }
#endif
    }

    private static void ReadBoehmSummary(out long heap, out int collections)
    {
        heap = 0;
        collections = 0;
#if IL2CPP
        if (_boehmUnavailable) return;
        try
        {
            long currentHeap = IL2CPP.il2cpp_gc_get_heap_size();
            int currentGc = Il2CppSystem.GC.CollectionCount(0);
            collections = _boehmGcWindow + (_boehmActive ? Math.Max(0, currentGc - _sampleBoehmGc) : 0);
            heap = currentHeap;
            _boehmGcWindow = 0;
            _sampleBoehmGc = currentGc;
        }
        catch { _boehmUnavailable = true; }
#endif
    }

    private static double Ms(long ticks) => ticks * (1000.0 / Stopwatch.Frequency);
    private static double MiB(long bytes) => bytes / (1024d * 1024d);

    // tick* counters measure [ModPanel.Update(frame)..ModPanel.Update(frame+1)] alongside dt;
    // mod(...) reports recorded Mod CPU sections attributed to frame.
    private static void LogSlow(int frame, float dt, FrameWatchTiming timing, long clrBytes,
        long boehmDelta, int gc0, int gc1)
    {
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(string.Create(CultureInfo.InvariantCulture,
            $"[FrameWatch] slow dt={dt * 1000f:0.0}ms frame={frame} mod={Ms(timing.Total):0.0}ms (upd={Ms(timing.Update):0.0} late={Ms(timing.LateUpdate):0.0} gui={Ms(timing.Gui):0.0} bank={Ms(timing.Bank):0.0} coro={Ms(timing.Periodic):0.0}:{timing.PeriodicTag ?? "-"}) tickClrKB={clrBytes / 1024} tickBoehmDropKB={Math.Max(0, -boehmDelta) / 1024} tickClrGc={gc0}/{gc1}"));
    }

    private static void LogSummary()
    {
        var (p99, low1) = Window.Percentiles();
        var peak = Window.Peaks;
        ReadBoehmSummary(out long heap, out int collections);
        double avg = 1000d * Window.Seconds / Window.Frames;
        string line = string.Create(CultureInfo.InvariantCulture,
            $"[FrameWatch] summary window={Window.Seconds:0.0}s frames={Window.Frames} avg={avg:0.0}ms ({1000d / avg:0}fps) p99={p99 * 1000f:0.0}ms low1={low1:0}fps max={Window.MaxSeconds * 1000f:0.0}ms gc0={Window.Gc0} gc1={Window.Gc1} modAvg={Ms(Window.ModTicks) / Window.Frames:0.0}ms modMax={Ms(Window.ModMax):0.0}ms (upd={Ms(peak.Update):0.0} late={Ms(peak.LateUpdate):0.0} gui={Ms(peak.Gui):0.0} bank={Ms(peak.Bank):0.0} coro={Ms(peak.Periodic):0.0}) clrMB={MiB(Window.ClrBytes):0.0} boehmMB={MiB(Window.BoehmBytes):0.0} boehmGc={collections} boehmDrops={Window.BoehmDrops} boehmHeapMB={MiB(heap):0.0}");
        _summaries++;
        Window.Reset();
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(line);
    }

    private static void LogHitch(float dt, int frame)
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
            "[FrameWatch] dt=" + (dt * 1000f).ToString("0") + "ms frame=" + frame
            + " timeScale=" + TimeScale().ToString("0.##")
            + " panel=" + ModPanel.IsShown
            + " panelPaused=" + PatchUI_PanelFocus.Engaged
            + " samuraiCut=" + PatchRoles_SamuraiPowerDash.ActiveCutLeases
            + " gc0=" + gc0 + " gc1=" + gc1
            + hint);
    }

}
#endif

internal enum FrameWatchSection { Update, LateUpdate, Gui, Bank, Periodic }

internal struct FrameWatchTiming
{
    internal long Update, LateUpdate, Gui, Bank, Periodic, LongestPeriodic;
    internal string PeriodicTag;
    internal long Total => Update + LateUpdate + Gui + Bank + Periodic;
}

internal sealed class FrameWatchWindow
{
    private const int SummaryCapacity = 2048, SlowLimit = 8;
    private readonly float[] _samples = new float[SummaryCapacity];
    private readonly float[] _sorted = new float[SummaryCapacity];

    private struct Frame
    {
        internal int Number;
        internal bool Active;
        internal FrameWatchTiming Timing;
    }

    // Unity can run another behaviour's Update before ModPanel.Update. Two
    // slots let that work enter the current frame before Tick closes its predecessor.
    private readonly Frame[] _pending = new Frame[2];
    private int _slowLines;
    internal int Frames, Gc0, Gc1, BoehmDrops;
    internal long ModTicks, ModMax, ClrBytes, BoehmBytes;
    internal double Seconds;
    internal float MaxSeconds;
    internal FrameWatchTiming Peaks;
    internal bool Ready => Seconds >= 30d && Frames >= 60;

    private ref Frame ForFrame(int frame)
    {
        ref Frame slot = ref _pending[frame & 1];
        if (slot.Number != frame) slot = new Frame { Number = frame };
        return ref slot;
    }

    internal void MarkActive(int frame, bool active) => ForFrame(frame).Active = active;

    internal void Record(int frame, FrameWatchSection section, long ticks, string tag = null)
    {
        ref var timing = ref ForFrame(frame).Timing;
        switch (section)
        {
            case FrameWatchSection.Update: timing.Update += ticks; break;
            case FrameWatchSection.LateUpdate: timing.LateUpdate += ticks; break;
            case FrameWatchSection.Gui: timing.Gui += ticks; break;
            case FrameWatchSection.Bank: timing.Bank += ticks; break;
            case FrameWatchSection.Periodic:
                timing.Periodic += ticks;
                if (ticks > timing.LongestPeriodic)
                {
                    timing.LongestPeriodic = ticks;
                    timing.PeriodicTag = tag;
                }
                break;
        }
    }

    internal bool Finish(int frame, float dt, long clr, long boehmDelta, int gc0, int gc1,
        out FrameWatchTiming timing, out bool slow)
    {
        ref Frame previous = ref _pending[(frame - 1) & 1];
        timing = default;
        slow = false;
        if (previous.Number != frame - 1 || !previous.Active) return false;
        timing = previous.Timing;
        previous = default;
        if (dt <= 0f || !float.IsFinite(dt)) return false;

        KeepTail(dt, Frames++);
        Seconds += dt;
        MaxSeconds = Math.Max(MaxSeconds, dt);
        ModTicks += timing.Total;
        ModMax = Math.Max(ModMax, timing.Total);
        Peaks.Update = Math.Max(Peaks.Update, timing.Update);
        Peaks.LateUpdate = Math.Max(Peaks.LateUpdate, timing.LateUpdate);
        Peaks.Gui = Math.Max(Peaks.Gui, timing.Gui);
        Peaks.Bank = Math.Max(Peaks.Bank, timing.Bank);
        Peaks.Periodic = Math.Max(Peaks.Periodic, timing.Periodic);
        ClrBytes += clr;
        if (boehmDelta < 0) BoehmDrops++;
        else BoehmBytes += boehmDelta;
        Gc0 += Math.Max(0, gc0);
        Gc1 += Math.Max(0, gc1);
        slow = dt * 1000f >= 24f && _slowLines < SlowLimit;
        if (slow) _slowLines++;
        return true;
    }

    internal (float P99, double Low1) Percentiles()
    {
        int count = Math.Min(Frames, SummaryCapacity);
        Array.Copy(_samples, _sorted, count);
        _sorted.AsSpan(0, count).Sort();
        int p99Index = count - 1 - Math.Min(Frames / 100, count - 1);
        int slowCount = Math.Min((Frames + 99) / 100, count);
        double slowSeconds = 0d;
        for (int i = count - slowCount; i < count; i++) slowSeconds += _sorted[i];
        return (_sorted[p99Index], slowCount / slowSeconds);
    }

    internal void Reset()
    {
        Frames = Gc0 = Gc1 = BoehmDrops = _slowLines = 0;
        ModTicks = ModMax = ClrBytes = BoehmBytes = 0;
        Seconds = MaxSeconds = 0;
        Peaks = default;
    }

    // 72 fps already exceeds 2048 frames in 30s. Keep the actual slow tail in a min heap
    // instead of dropping early frames or diluting the 1% low with a capped frame count.
    private void KeepTail(float dt, int frames)
    {
        if (frames < SummaryCapacity)
        {
            _samples[frames] = dt;
            if (frames == SummaryCapacity - 1)
                for (int i = SummaryCapacity / 2 - 1; i >= 0; i--) SiftDown(i, _samples[i]);
        }
        else if (dt > _samples[0])
        {
            SiftDown(0, dt);
        }
    }

    private void SiftDown(int index, float value)
    {
        for (int child = index * 2 + 1; child < SummaryCapacity; child = index * 2 + 1)
        {
            if (child + 1 < SummaryCapacity && _samples[child + 1] < _samples[child]) child++;
            if (_samples[child] >= value) break;
            _samples[index] = _samples[child];
            index = child;
        }
        _samples[index] = value;
    }
}
