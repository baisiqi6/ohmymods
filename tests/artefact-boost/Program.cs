using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.ArtefactBoostPolicy;
using Thor = KingdomEnhancedMod.ArtefactBoostPolicy.ThorFields;

int checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    checks++;
}

var native = new Thor(6, 0.30f, 1.00f);
foreach (int count in Policy.ThorStrikes)
{
    Check(Policy.SanitizeThorStrikes(count) == count, "Thor valid tier");
    var result = Policy.ResolveThor(native, true, count, out int required);
    if (count == 6)
        Check(result == native && required == 0, "Thor original tier restores native values");
    else
    {
        Check(result.Count == count && required == count + 4, "Thor enhanced pool demand");
        Check(result.Min >= 0.10f && result.Max >= result.Min
            && result.Min * count >= 3f - 0.0001f && result.Max * count <= 5f + 0.0001f,
            "Thor duration and interval bounds");
        Check(Math.Abs((result.Min + result.Max) * 0.5f * count - 4f) < 1f, "Thor average duration");
    }
    Check(Policy.ResolveThor(native, false, count, out required) == native && required == 0, "Thor disabled");
}

foreach (int count in Policy.ArtemisArrows)
{
    Check(Policy.SanitizeArtemisArrows(count) == count, "Artemis valid tier");
    int result = Policy.ResolveArtemis(5, true, count, out int capacity);
    Check(result == (count == 6 ? 5 : count) && capacity == (count == 6 ? 0 : count + 4),
        "Artemis original and enhanced tiers");
    Check(Policy.ResolveArtemis(5, false, count, out capacity) == 5 && capacity == 0, "Artemis disabled");
}
Check(Policy.SanitizeThorStrikes(int.MinValue) == 6 && Policy.SanitizeThorStrikes(int.MaxValue) == 25,
    "Thor extremes");
Check(Policy.SanitizeThorStrikes(9) == 10 && Policy.SanitizeThorStrikes(13) == 15, "Thor nearest");
Check(Policy.SanitizeArtemisArrows(int.MinValue) == 6 && Policy.SanitizeArtemisArrows(int.MaxValue) == 36,
    "Artemis extremes");
Check(Policy.SanitizeArtemisArrows(17) == 18 && Policy.SanitizeArtemisArrows(33) == 30, "Artemis nearest/tie");

foreach (var invalid in new[] { new Thor(4, float.NaN, 1), new Thor(4, 1, float.PositiveInfinity),
    new Thor(4, float.NegativeInfinity, 1), new Thor(4, 0, 1), new Thor(4, 2, 1) })
{
    var target = Policy.ResolveThor(invalid, true, 25, out int capacity);
    Check(target == invalid with { Count = 25 } && capacity == 29, "invalid interval preserves original range");
}
foreach (int capacity in new[] { -1, 0, 1, 25, 40, 60 })
    Check(Policy.ResolvePoolCapacity(capacity, 40) == (capacity <= 0 ? capacity : Math.Max(capacity, 40)),
        "finite pool grows only as required");
Check(Policy.ResolvePoolCapacity(15, 0) == 15, "disabled retains existing pool capacity");

var tracker = new ArtefactBoostTracker();
var thor = tracker.ApplyThor(1, native, true, 25, out _);
thor = tracker.ApplyThor(1, thor, true, 10, out _);
Check(thor == Policy.ResolveThor(native, true, 10, out _), "Thor tier switch uses original interval");
Check(tracker.ApplyThor(1, thor, true, 6, out int requiredPool) == native && requiredPool == 0,
    "Thor unequip/re-enable at original tier");
thor = tracker.ApplyThor(1, native, true, 20, out _);
Check(tracker.ApplyThor(1, thor, false, 20, out requiredPool) == native && requiredPool == 0, "Thor disable restore");
var other = new Thor(3, 0.5f, 0.7f);
thor = tracker.ApplyThor(1, other, true, 15, out _);
Check(tracker.ApplyThor(1, thor, false, 15, out _) == other, "native replacement refreshes baseline");
int arrows = tracker.ApplyArtemis(2, 5, true, 36, out _);
arrows = tracker.ApplyArtemis(2, arrows, true, 12, out _);
Check(arrows == 12, "Artemis tier change");
Check(tracker.ApplyArtemis(2, arrows, true, 6, out requiredPool) == 5 && requiredPool == 0, "Artemis restore");
Check(tracker.ApplyArtemis(3, 7, false, 36, out _) == 7, "separate instance native count");
arrows = tracker.ApplyArtemis(2, 5, true, 24, out _);
Check(tracker.ApplyArtemis(2, arrows, false, 24, out requiredPool) == 5 && requiredPool == 0, "Artemis disable restore");
Console.WriteLine($"Artefact boost: {checks} checks passed");
