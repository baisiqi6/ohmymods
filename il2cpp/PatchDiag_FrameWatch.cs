using System;
#if !FRAME_WATCH_HOST
using System.Diagnostics;
using System.Globalization;
using System.Text;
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
    // Tick enables probes on the Unity player-loop thread only.
    [ThreadStatic] private static bool _probeActive;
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

    internal readonly struct Probe : IDisposable
    {
        private readonly FrameWatchBucket _bucket;
        private readonly long _start, _clr;
#if IL2CPP
        private readonly long _boehm;
#endif
        private readonly (long Ticks, long ClrBytes, long BoehmBytes) _siblings;

        internal Probe(FrameWatchBucket bucket)
        {
            if (!_probeActive)
            {
                this = default;
                return;
            }
            _bucket = bucket;
            _clr = GC.GetAllocatedBytesForCurrentThread();
#if IL2CPP
            _boehm = ReadBoehmUsed();
#endif
            _siblings = Window.BeginBucket();
            _start = Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (_start == 0) return;
            long ticks = Stopwatch.GetTimestamp() - _start;
            long clrDelta = GC.GetAllocatedBytesForCurrentThread() - _clr;
            long boehmDelta = 0;
#if IL2CPP
            long used = ReadBoehmUsed();
            if (!_boehmUnavailable) boehmDelta = used - _boehm;
#endif
            Window.EndBucket(_bucket, ticks, clrDelta, boehmDelta, _siblings);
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
        _probeActive = false;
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
                bool activeNow = TimeScale() > 0f && !ModPanel.IsShown;
                SyncBoehmPauseState(activeNow);
                _sampleFrame = frame;
                _sampleClr = clr;
                _sampleGen0 = gen0;
                _sampleGen1 = gen1;
                if (sampled && slow)
                    LogSlow(frame - 1, dt, timing, clrDelta, boehmDelta, gc0, gc1);
                if (sampled && Window.Ready) LogSummary();
                _probeActive = activeNow && _summaries < MaxSummaries;
            }
            if (_lines < MaxLines && dt >= 0.1f) LogHitch(dt, frame);
        }
        catch
        {
            Window.DiscardBucketInterval();
            _probeActive = false;
            // Diagnostics are fail-soft.
        }
    }

    private static long ReadBoehmDelta()
    {
#if IL2CPP
        long used = ReadBoehmUsed();
        if (!_boehmUnavailable)
        {
            long delta = _hasBoehmUsed ? used - _sampleBoehm : 0;
            _sampleBoehm = used;
            _hasBoehmUsed = true;
            return delta;
        }
#endif
        return 0;
    }

#if IL2CPP
    private static long ReadBoehmUsed()
    {
        if (!_boehmUnavailable)
        {
            try { return IL2CPP.il2cpp_gc_get_used_size(); }
            catch { _boehmUnavailable = true; }
        }
        return 0;
    }
#endif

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
        var (mod, detour) = FormatBreakdown();
        _summaries++;
        Window.Reset();
        var log = KingdomEnhancedPlugin.Instance?.LogSource;
        log?.LogInfo(line);
        log?.LogInfo(mod);
        log?.LogInfo(detour);
    }

    private static (string Mod, string Detour) FormatBreakdown()
    {
        const string units = " [calls/f,ms/f,clrMB,boehmMB]";
        var builder = new StringBuilder(512).Append("[FrameWatch] breakdown-mod").Append(units);
        AppendBucket(builder, "upd", FrameWatchBucket.Upd);
        AppendBucket(builder, "hero", FrameWatchBucket.Hero);
        AppendBucket(builder, "musk", FrameWatchBucket.Musk);
        AppendBucket(builder, "gun", FrameWatchBucket.Gun);
        AppendBucket(builder, "cal", FrameWatchBucket.Cal);
        AppendBucket(builder, "pop", FrameWatchBucket.Pop);
        AppendBucket(builder, "bank", FrameWatchBucket.Bank);
        AppendBucket(builder, "bankLate", FrameWatchBucket.BankLate);
        AppendBucket(builder, "scaleLate", FrameWatchBucket.ScaleLate);
        AppendBucket(builder, "shieldLate", FrameWatchBucket.ShieldLate);
        string mod = builder.ToString();

        builder.Clear().Append("[FrameWatch] breakdown-detour").Append(units);
        AppendBucket(builder, "moverUpd", FrameWatchBucket.MoverUpd);
        AppendBucket(builder, "moverSet", FrameWatchBucket.MoverSet);
        AppendBucket(builder, "knightUpd", FrameWatchBucket.KnightUpd);
        AppendBucket(builder, "archerUpd", FrameWatchBucket.ArcherUpd);
        AppendBucket(builder, "spatial", FrameWatchBucket.Spatial);
        var totals = Window.ComputeBreakdownSummary((long)(Window.Seconds * Stopwatch.Frequency));
        AppendBucket(builder, "detourSum", totals.DetourSum);
        builder.Append(CultureInfo.InvariantCulture,
            $" unattributed=-/{Ms(totals.UnattributedTicks) / Window.Frames:0.000}/{MiB(totals.UnattributedClr):0.000}/{MiB(totals.UnattributedBoehm):0.000}");
        return (mod, builder.ToString());
    }

    private static void AppendBucket(StringBuilder builder, string name, FrameWatchBucket bucket) =>
        AppendBucket(builder, name, Window.Bucket(bucket));

    private static void AppendBucket(StringBuilder builder, string name, BucketStats stats)
    {
        builder.Append(CultureInfo.InvariantCulture,
            $" {name}={(double)stats.Calls / Window.Frames:0.00}/{Ms(stats.Ticks) / Window.Frames:0.000}/{MiB(stats.ClrBytes):0.000}/{MiB(stats.BoehmBytes):0.000}");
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

internal enum FrameWatchBucket
{
    Upd = 0, Hero = 1, Musk = 2, Gun = 3, Cal = 4, Pop = 5, Bank = 6, BankLate = 7,
    ScaleLate = 8, ShieldLate = 9, MoverUpd = 10, MoverSet = 11, KnightUpd = 12,
    ArcherUpd = 13, Spatial = 14, Count = 15
}

internal struct BucketStats
{
    internal long Calls, Ticks, ClrBytes, BoehmBytes;

    internal void Add(in BucketStats stats)
    {
        Calls += stats.Calls;
        Ticks += stats.Ticks;
        ClrBytes += stats.ClrBytes;
        BoehmBytes += stats.BoehmBytes;
    }
}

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
    private readonly BucketStats[] _buckets = new BucketStats[(int)FrameWatchBucket.Count];
    // Match the global allocation counters' Tick-to-Tick interval, including
    // callbacks that Unity runs before the following ModPanel.Update.
    private readonly BucketStats[] _intervalBuckets = new BucketStats[(int)FrameWatchBucket.Count];
    private (long Ticks, long ClrBytes, long BoehmBytes) _bucketChildren;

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

    internal (long Ticks, long ClrBytes, long BoehmBytes) BeginBucket()
    {
        var siblings = _bucketChildren;
        _bucketChildren = default;
        return siblings;
    }

    internal void EndBucket(FrameWatchBucket bucket, long ticks, long clrDelta, long boehmDelta,
        (long Ticks, long ClrBytes, long BoehmBytes) siblings)
    {
        // Charge nested and reentrant work to the innermost bucket. Keep raw
        // child deltas here so a collection inside a child is removed from its parent.
        RecordBucket(bucket, ticks - _bucketChildren.Ticks,
            clrDelta - _bucketChildren.ClrBytes, boehmDelta - _bucketChildren.BoehmBytes);
        _bucketChildren = (siblings.Ticks + ticks, siblings.ClrBytes + clrDelta, siblings.BoehmBytes + boehmDelta);
    }

    internal void RecordBucket(FrameWatchBucket bucket, long ticks, long clrDelta, long boehmDelta)
    {
        ref BucketStats stats = ref _intervalBuckets[(int)bucket];
        stats.Calls++;
        stats.Ticks += ticks;
        stats.ClrBytes += Math.Max(0, clrDelta);
        stats.BoehmBytes += Math.Max(0, boehmDelta);
    }

    internal BucketStats Bucket(FrameWatchBucket bucket) => _buckets[(int)bucket];

    internal (long TopLevelTicks, long TopLevelClr, long TopLevelBoehm, BucketStats DetourSum,
        long UnattributedTicks, long UnattributedClr, long UnattributedBoehm) ComputeBreakdownSummary(long frameTicks)
    {
        BucketStats topLevel = default, detourSum = default;
        for (int i = 0; i < (int)FrameWatchBucket.MoverUpd; i++)
            topLevel.Add(_buckets[i]);
        for (int i = (int)FrameWatchBucket.MoverUpd; i < _buckets.Length; i++)
            detourSum.Add(_buckets[i]);
        topLevel.Add(detourSum);

        return (topLevel.Ticks, topLevel.ClrBytes, topLevel.BoehmBytes, detourSum,
            Math.Max(0, frameTicks - topLevel.Ticks),
            Math.Max(0, ClrBytes - topLevel.ClrBytes),
            Math.Max(0, BoehmBytes - topLevel.BoehmBytes));
    }

    internal void DiscardBucketInterval()
    {
        Array.Clear(_intervalBuckets);
        _bucketChildren = default;
    }

    internal bool Finish(int frame, float dt, long clr, long boehmDelta, int gc0, int gc1,
        out FrameWatchTiming timing, out bool slow)
    {
        ref Frame previous = ref _pending[(frame - 1) & 1];
        timing = default;
        slow = false;
        if (previous.Number != frame - 1 || !previous.Active)
        {
            DiscardBucketInterval();
            return false;
        }
        timing = previous.Timing;
        previous = default;
        if (dt <= 0f || !float.IsFinite(dt))
        {
            DiscardBucketInterval();
            return false;
        }

        for (int i = 0; i < _buckets.Length; i++)
            _buckets[i].Add(_intervalBuckets[i]);
        DiscardBucketInterval();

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
        Array.Clear(_buckets);
        DiscardBucketInterval();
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
