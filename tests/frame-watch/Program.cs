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

static void Sample(FrameWatchWindow window, int start)
{
    for (int frame = start; frame < start + 10000; frame++)
    {
        window.MarkActive(frame, true);
        window.Record(frame, FrameWatchSection.Update, frame);
        window.Record(frame, FrameWatchSection.Periodic, 8, "pass");
        window.Finish(frame + 1, .01f, 10, 20, 0, 0, out _, out _);
    }
}
Sample(window, 2000);
long before = GC.GetAllocatedBytesForCurrentThread();
Sample(window, 12000);
Check(GC.GetAllocatedBytesForCurrentThread() == before, "steady-state recording and sampling allocate zero bytes");
Console.WriteLine("FrameWatch: all checks passed");
