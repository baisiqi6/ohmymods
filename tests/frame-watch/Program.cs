using System;
using KingdomEnhancedMod;

static void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
}

var window = new FrameWatchWindow();
window.Record(600, FrameWatchSection.Bank, 9);
window.MarkActive(600, true);
window.Record(600, FrameWatchSection.Update, 10);
window.Record(600, FrameWatchSection.LateUpdate, 20);
window.Record(600, FrameWatchSection.Gui, 3);
window.Record(600, FrameWatchSection.Gui, 4);
window.Record(600, FrameWatchSection.Periodic, 5, "short");
window.Record(600, FrameWatchSection.Periodic, 8, "long");
window.Record(601, FrameWatchSection.Bank, 99); // A producer already ran in the new frame.
Check(window.Finish(601, .024f, 1024, -2048, 1, 2, out var previous, out bool slow), "frame 600 sampled");
Check(previous.Update == 10 && previous.LateUpdate == 20 && previous.Gui == 7 && previous.Bank == 9,
    "Post-Update callbacks belong to the completed frame");
Check(previous.Periodic == 13 && previous.PeriodicTag == "long", "sum and longest pass");
Check(slow && window.ModTicks == 59 && window.ClrBytes == 1024 &&
    window.BoehmDrops == 1 && window.BoehmBytes == 0 && window.Gc0 == 1 && window.Gc1 == 2, "slow boundary and counters");
window.MarkActive(601, true);
Check(window.Finish(602, .023f, 2048, 4096, 0, 0, out var next, out slow), "frame 601 sampled");
Check(!slow && next.Bank == 99 && next.Update == 0 && next.PeriodicTag == null &&
    window.Peaks.Bank == 99 && window.ModMax == 99 && window.BoehmBytes == 4096, "next frame isolation");
Check(!window.Finish(602, .2f, 0, 0, 0, 0, out _, out _), "same frame sampled only once");
window.MarkActive(602, false);
Check(!window.Finish(603, .2f, 9000, -9000, 9, 9, out _, out _), "paused frame excluded");
Check(!window.Finish(605, .2f, 0, 0, 0, 0, out _, out _), "missing frame excluded");

int slowCount = 1;
for (int frame = 605; frame < 620; frame++)
{
    window.MarkActive(frame, true);
    window.Finish(frame + 1, .03f, 0, 0, 0, 0, out _, out slow);
    if (slow) slowCount++;
}
Check(slowCount == 8, "window slow log cap");
for (int frame = 620; frame <= 1620; frame++)
{
    window.MarkActive(frame, true);
    window.Finish(frame + 1, .03f, 0, 0, 0, 0, out _, out _);
}
Check(window.Ready && window.MaxSeconds == .03f, "30 active second window");
window.Record(1621, FrameWatchSection.Bank, 22);
window.Reset();
window.MarkActive(1621, true);
Check(window.Finish(1622, .03f, 0, 0, 0, 0, out next, out slow) &&
    slow && next.Bank == 22 && window.Frames == 1 && window.ClrBytes == 0 && window.BoehmDrops == 0,
    "summary reset preserves current-frame work and renews slow budget");

var breakdown = new FrameWatchWindow();
breakdown.RecordBucket(FrameWatchBucket.Upd, 10, 100, -50);
breakdown.RecordBucket(FrameWatchBucket.Upd, 20, -80, 50);
for (int bucket = 1; bucket < (int)FrameWatchBucket.Count; bucket++)
    breakdown.RecordBucket((FrameWatchBucket)bucket, bucket, bucket * 10, bucket * 5);
breakdown.MarkActive(600, true);
breakdown.Record(600, FrameWatchSection.LateUpdate, 90);
breakdown.Record(600, FrameWatchSection.Gui, 95);
breakdown.Record(600, FrameWatchSection.Update, 100);
breakdown.RecordFixedStep();
breakdown.RecordFixedStep();
breakdown.ScaleLateInterval.Snap = 9;
breakdown.ScaleLateInterval.FastHit = 8;
breakdown.UpdInterval.Record(FrameWatchUpdGroup.Hud, 11, -50);
breakdown.UpdInterval.Record(FrameWatchUpdGroup.Hud, 12, 40);
breakdown.UpdInterval.Record(FrameWatchUpdGroup.Misc, 13, 60);
breakdown.Finish(601, .01f, 2500, 1500, 0, 0, out _, out _);
Check(breakdown.FixedSteps == 2 && breakdown.ScaleLate.Snap == 9 && breakdown.ScaleLate.FastHit == 8,
    "fixed steps and scale counters enter the same interval as bucket timings");
Check(breakdown.Upd.Hud.Ticks == 23 && breakdown.Upd.Hud.BoehmBytes == 40 &&
    breakdown.Upd.Misc.Ticks == 13 && breakdown.Upd.Misc.BoehmBytes == 60,
    "Update groups accumulate separate slots and clamp each negative Boehm delta");
var update = breakdown.Bucket(FrameWatchBucket.Upd);
Check(update.Calls == 2 && update.Ticks == 30 && update.ClrBytes == 100 && update.BoehmBytes == 50,
    "bucket accumulates calls and ticks and clamps each negative heap delta");
var totals = breakdown.ComputeBreakdownSummary(300);
Check(totals.TopLevelTicks == 201 && totals.TopLevelClr == 1810 && totals.TopLevelBoehm == 905 &&
    totals.DetourSum.Calls == 9 && totals.DetourSum.Ticks == 126 &&
    totals.DetourSum.ClrBytes == 1260 && totals.DetourSum.BoehmBytes == 630,
    "top level counts the 19 exclusive buckets once and excludes existing parent timings");
Check(totals.UnattributedTicks == 99 && totals.UnattributedClr == 690 && totals.UnattributedBoehm == 595,
    "unattributed subtracts top-level ticks and bytes from the frame totals");

breakdown.MarkActive(601, false);
breakdown.RecordBucket(FrameWatchBucket.Spatial, 100, 100, 100);
breakdown.RecordFixedStep();
breakdown.ScaleLateInterval.Drifted = 10;
breakdown.UpdInterval.Record(FrameWatchUpdGroup.Hud, 100, 100);
breakdown.Finish(602, .01f, 0, 0, 0, 0, out _, out _);
breakdown.MarkActive(602, true);
breakdown.RecordBucket(FrameWatchBucket.Spatial, 100, 100, 100);
breakdown.UpdInterval.Record(FrameWatchUpdGroup.Misc, 100, 100);
breakdown.Finish(603, float.NaN, 0, 0, 0, 0, out _, out _);
breakdown.MarkActive(603, true);
breakdown.Finish(604, .01f, 0, 0, 0, 0, out _, out _);
Check(breakdown.Bucket(FrameWatchBucket.Spatial).Calls == 1, "paused and invalid intervals cannot leak into the next sample");
Check(breakdown.FixedSteps == 2 && breakdown.ScaleLate.Drifted == 0, "discarded intervals cannot leak new counters");
Check(breakdown.Upd.Hud.Ticks == 23 && breakdown.Upd.Misc.Ticks == 13,
    "paused and invalid intervals discard Update group timings");

breakdown.RecordBucket(FrameWatchBucket.Spatial, 100, 100, 100);
breakdown.MarkActive(604, true);
breakdown.Finish(605, .01f, 0, -1, 0, 0, out _, out _);
totals = breakdown.ComputeBreakdownSummary(200);
Check(totals.UnattributedTicks == 0 && totals.UnattributedClr == 590 && totals.UnattributedBoehm == 495,
    "unattributed timing clamps to zero when measured scopes exceed the frame time");
breakdown.RecordBucket(FrameWatchBucket.Spatial, 100, 600, 500);
breakdown.MarkActive(605, true);
breakdown.Finish(606, .01f, 0, -1, 0, 0, out _, out _);
totals = breakdown.ComputeBreakdownSummary(400);
Check(totals.UnattributedClr == 0 && totals.UnattributedBoehm == 0,
    "unattributed heap deltas clamp to zero when per-probe growth exceeds frame growth");
breakdown.RecordBucket(FrameWatchBucket.Upd, 100, 100, 100);
breakdown.UpdInterval.Record(FrameWatchUpdGroup.Hud, 100, 100);
breakdown.Reset();
Check(breakdown.FixedSteps == 0 && breakdown.ScaleLate.Snap == 0, "summary resets new counters");
breakdown.MarkActive(606, true);
breakdown.Finish(607, .01f, 0, 0, 0, 0, out _, out _);
Check(breakdown.Upd.Hud.Ticks == 0 && breakdown.Upd.Hud.BoehmBytes == 0 &&
    breakdown.Upd.Misc.Ticks == 0 && breakdown.Upd.Misc.BoehmBytes == 0,
    "summary reset clears Update totals and the pending interval");
for (int bucket = 0; bucket < (int)FrameWatchBucket.Count; bucket++)
{
    var stats = breakdown.Bucket((FrameWatchBucket)bucket);
    Check(stats.Calls == 0 && stats.Ticks == 0 && stats.ClrBytes == 0 && stats.BoehmBytes == 0,
        "reset clears each bucket and any uncommitted bucket data");
}

var nested = new FrameWatchWindow();
var outer = nested.BeginBucket();
var child = nested.BeginBucket();
var grandchild = nested.BeginBucket();
nested.EndBucket(FrameWatchBucket.Spatial, 10, 10, 20, grandchild);
nested.EndBucket(FrameWatchBucket.MoverSet, 45, 30, -150, child);
var sibling = nested.BeginBucket();
nested.EndBucket(FrameWatchBucket.MoverSet, 5, 5, 0, sibling);
nested.EndBucket(FrameWatchBucket.Upd, 100, 110, -100, outer);
nested.MarkActive(600, true);
nested.Finish(601, .01f, 130, 85, 0, 0, out _, out _);
var parentStats = nested.Bucket(FrameWatchBucket.Upd);
Check(parentStats.Ticks == 50 && parentStats.ClrBytes == 75 && parentStats.BoehmBytes == 50,
    "outer scope excludes both child calls, including a collection inside a child");
totals = nested.ComputeBreakdownSummary(150);
Check(totals.DetourSum.Calls == 3 && totals.DetourSum.Ticks == 50 &&
    totals.TopLevelTicks == 100 && totals.TopLevelClr == 110 && totals.TopLevelBoehm == 70 &&
    totals.UnattributedTicks == 50 && totals.UnattributedClr == 20 && totals.UnattributedBoehm == 15,
    "nested detour work is counted once in the window");

static void Sample(FrameWatchWindow window, int start)
{
    for (int frame = start; frame < start + 10000; frame++)
    {
        window.MarkActive(frame, true);
        window.Record(frame, FrameWatchSection.Update, frame);
        window.Record(frame, FrameWatchSection.Periodic, 8, "pass");
        window.RecordFixedStep();
        window.ScaleLateInterval.Snap++;
        window.ScaleLateInterval.InspectFast++;
        window.UpdInterval.Record(FrameWatchUpdGroup.Musk, 2, 1);
        window.UpdInterval.Record(FrameWatchUpdGroup.Misc, 4, -1);
        var parent = window.BeginBucket();
        var child = window.BeginBucket();
        window.EndBucket(FrameWatchBucket.Spatial, 2, 1, 2, child);
        window.EndBucket(FrameWatchBucket.MoverUpd, 8, 10, -20, parent);
        window.Finish(frame + 1, .01f, 10, 20, 0, 0, out _, out _);
    }
}
Sample(window, 2000);
long before = GC.GetAllocatedBytesForCurrentThread();
Sample(window, 12000);
Check(GC.GetAllocatedBytesForCurrentThread() == before, "steady-state recording and sampling allocate zero bytes");

var census = new FrameWatchMoverCensus();
census.Observe(new IntPtr(1), "Greece Archer(Clone)");
census.Observe(new IntPtr(2), "Greece Archer (7)(Clone)");
census.Observe(new IntPtr(3), "Greece Archer_12");
census.Observe(new IntPtr(3), "Duplicate");
census.Observe(IntPtr.Zero, "Invalid");
for (int i = 0; i < 12; i++)
    census.Observe(new IntPtr(i + 4), $"Type{(char)('A' + i)}");
string censusLine = census.Format();
Check(censusLine.StartsWith("[FrameWatch] mover-census total=15 top=[Greece Archer:3, TypeA:1", StringComparison.Ordinal) &&
    censusLine.EndsWith("TypeK:1]", StringComparison.Ordinal), "name suffixes, unique movers, deterministic top 12");

var pooledCensus = new FrameWatchMoverCensus();
pooledCensus.Observe(new IntPtr(1), "Archer P100 [1F7]");
pooledCensus.Observe(new IntPtr(2), "Archer [2ab]");
pooledCensus.Observe(new IntPtr(3), "Deer P");
pooledCensus.Observe(new IntPtr(4), "Troll_friendly P");
pooledCensus.Observe(new IntPtr(5), "Archer [XYZ]");
Check(pooledCensus.Format() == "[FrameWatch] mover-census total=5 top=[Archer:2, Archer [XYZ]:1, Deer:1, Troll_friendly:1]",
    "pool and hexadecimal instance tags are stripped without changing non-hex labels");

FrameWorldContextTests.Run();
Console.WriteLine("FrameWatch and frame context: all checks passed");
