using System;
using static KingdomEnhancedMod.DuskSafeAutosavePolicy;

Action[] tests =
[
    DuskHourBoundaries, DuskGuards, DawnToDawn, RepeatedMiddayRecovery, NightLoad,
    DaytimeUnsafeLoad, NativeCannotSaveAtDawn, TriggerClassification, OtherSaveTriggersPreserveQuota,
    DisabledAndClientPassThrough, BothDayCountersIdentifyARecord, SameDayNightfall, ResetAndReseed
];

int failures = 0;
foreach (var test in tests)
{
    try
    {
        test();
        Console.WriteLine($"PASS {test.Method.Name}");
    }
    catch (Exception error)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {test.Method.Name}: {error.Message}");
    }
}

Console.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
return failures == 0 ? 0 : 1;

static void DuskHourBoundaries()
{
    float[] openHours = [17.99f, MathF.BitDecrement(18.0f), 24.0f, 25.0f, float.NaN,
        float.PositiveInfinity, float.NegativeInfinity, -1f];
    foreach (float hour in openHours)
        Assert(!Blocks(hour), $"recovery should be allowed at hour {hour}");

    float[] blockedHours = [18.0f, 18.5f, 20.09f, 21.8f, MathF.BitDecrement(24.0f)];
    foreach (float hour in blockedHours)
        Assert(Blocks(hour), $"recovery should be blocked at hour {hour}");
}

static void DuskGuards()
{
    Assert(Blocks(19f), "unsafe daytime host at dusk is blocked");
    Assert(!Blocks(19f, isDaytime: false), "night leaves safety to the native check");
    Assert(!Blocks(19f, isSafe: true), "an already-safe kingdom stays safe at dusk");
    Assert(!Blocks(19f, isLevelLoading: true), "native level-load recovery remains available at dusk");
    Assert(!Blocks(19f, modEnabled: false), "disabled mod leaves daytime recovery to the native check");
    Assert(!Blocks(19f, hasWorldAuth: false), "client leaves daytime recovery to the native check");
}

static void DawnToDawn()
{
    State state = default;
    SeedOnLevelLoaded(ref state, 13, 5, isDaytime: true, isSafe: true);
    AssertState(state, true, 13, 5, false, "Day 13 dawn load");

    RecordBecomeUnsafe(ref state, isDaytime: true); // 14:00
    Assert(!Blocks(14f + 50f / 60f), "14:50 recovery becomes safe");
    Assert(!TrySafeAutosave(ref state, 13, 5), "14:50 recovery is a duplicate save");

    RecordBecomeUnsafe(ref state, isDaytime: true); // 17:11
    Assert(Blocks(18f + 55f / 60f), "18:55 recovery stays unsafe and produces no safe save trigger");
    AssertState(state, true, 13, 5, false, "dusk lockout leaves the day record intact");

    RecordBecomeUnsafe(ref state, isDaytime: false); // 21:50
    AssertState(state, true, 13, 5, true, "nightfall is observed even while already unsafe");
    Assert(!Blocks(5f + 10f / 60f), "Day 14 05:10 dawn becomes safe");
    Assert(TrySafeAutosave(ref state, 14, 6), "Day 14 dawn autosave is allowed");
    AssertState(state, true, 14, 6, false, "Day 14 dawn consumes the new quota");

    RecordBecomeUnsafe(ref state, isDaytime: true);
    Assert(!Blocks(14.5f), "Day 14 14:30 recovery becomes safe");
    Assert(!TrySafeAutosave(ref state, 14, 6), "Day 14 14:30 autosave is suppressed");
}

static void RepeatedMiddayRecovery()
{
    State state = default;
    Assert(TrySafeAutosave(ref state, 13, 5), "initial dawn autosave is allowed");

    float[] recoveryHours = [11f, 14f + 50f / 60f, 16.5f];
    foreach (float hour in recoveryHours)
    {
        RecordBecomeUnsafe(ref state, isDaytime: true);
        Assert(!Blocks(hour), $"recovery is allowed at hour {hour}");
        Assert(!TrySafeAutosave(ref state, 13, 5), $"duplicate save is suppressed at hour {hour}");
    }

    AssertState(state, true, 13, 5, false, "daytime attacks preserve the dawn record");
}

static void NightLoad()
{
    State state = default;
    SeedOnLevelLoaded(ref state, 13, 5, isDaytime: false, isSafe: false);
    AssertState(state, false, 0, 0, true, "night load marks nightfall");
    Assert(!Blocks(5.5f), "dawn recovery is allowed after night load");
    Assert(TrySafeAutosave(ref state, 14, 6), "first dawn save is allowed after night load");
    Assert(!TrySafeAutosave(ref state, 14, 6), "subsequent same-day autosave is suppressed");
}

static void DaytimeUnsafeLoad()
{
    State state = default;
    SeedOnLevelLoaded(ref state, 13, 5, isDaytime: true, isSafe: false);
    AssertState(state, false, 0, 0, false, "mid-attack load leaves the quota free");
    Assert(!Blocks(13f), "first midday recovery becomes safe");
    Assert(TrySafeAutosave(ref state, 13, 5), "first midday recovery saves");

    RecordBecomeUnsafe(ref state, isDaytime: true);
    Assert(!Blocks(15f), "second midday recovery becomes safe");
    Assert(!TrySafeAutosave(ref state, 13, 5), "second recovery that day skips the duplicate save");
}

static void NativeCannotSaveAtDawn()
{
    State state = default;
    SeedOnLevelLoaded(ref state, 13, 5, isDaytime: true, isSafe: true);
    RecordBecomeUnsafe(ref state, isDaytime: false);
    Assert(!TrySafeAutosave(ref state, 14, 6, nativeCanSave: false), "native cave/queen block prevents dawn save");
    AssertState(state, true, 13, 5, true, "native rejection leaves the new day's quota free");

    RecordBecomeUnsafe(ref state, isDaytime: true);
    Assert(TrySafeAutosave(ref state, 14, 6), "later same-day recovery can save");
    RecordBecomeUnsafe(ref state, isDaytime: true);
    Assert(!TrySafeAutosave(ref state, 14, 6), "the next recovery that day skips the duplicate save");
}

static void TriggerClassification()
{
    for (int flags = 0; flags < 32; flags++)
    {
        bool inRun = (flags & 1) != 0;
        bool nativeCanSave = (flags & 2) != 0;
        bool safeMet = (flags & 4) != 0;
        bool saveNowMet = (flags & 8) != 0;
        bool forceRetry = (flags & 16) != 0;
        Assert(IsPureSafeAutosaveTrigger(inRun, nativeCanSave, safeMet, saveNowMet, forceRetry) == (flags == 7),
            $"unexpected classification for inRun={inRun}, nativeCanSave={nativeCanSave}, safeMet={safeMet}, "
            + $"saveNowMet={saveNowMet}, forceRetry={forceRetry}");
    }
}

static void OtherSaveTriggersPreserveQuota()
{
    State state = default;
    Assert(TrySafeAutosave(ref state, 13, 5, inRun: false), "manual and prompt saves keep native CanSave");
    Assert(TrySafeAutosave(ref state, 13, 5, saveNowMet: true), "TriggerSave takes precedence over a safe edge");
    Assert(TrySafeAutosave(ref state, 13, 5, forceRetry: true), "forced retry takes precedence over a safe edge");
    AssertState(state, false, 0, 0, false, "other saves leave the quota free");

    Assert(TrySafeAutosave(ref state, 13, 5), "pure safe edge still saves once");
    Assert(!TrySafeAutosave(ref state, 13, 5), "duplicate pure safe edge is suppressed");
    Assert(TrySafeAutosave(ref state, 13, 5, inRun: false), "manual and prompt saves pass after quota is used");
    Assert(TrySafeAutosave(ref state, 13, 5, saveNowMet: true), "TriggerSave passes after quota is used");
    Assert(TrySafeAutosave(ref state, 13, 5, forceRetry: true), "forced retry passes after quota is used");
}

static void DisabledAndClientPassThrough()
{
    State state = default;
    SeedOnLevelLoaded(ref state, 13, 5, isDaytime: true, isSafe: true);
    Assert(EvaluatePureSafeAutosave(ref state, false, true, 13, 5), "disabled mod permits same-day save");
    Assert(EvaluatePureSafeAutosave(ref state, true, false, 13, 5), "client permits same-day save");
    AssertState(state, true, 13, 5, false, "disabled/client saves preserve the recorded day");
    Assert(!TrySafeAutosave(ref state, 13, 5), "re-enabled authority deduplicates the recorded day");

    RecordBecomeUnsafe(ref state, isDaytime: false);
    Assert(EvaluatePureSafeAutosave(ref state, false, true, 14, 6), "disabled mod permits next-day save");
    AssertState(state, true, 13, 5, true, "disabled mod leaves the night marker and day counters intact");
    Assert(EvaluatePureSafeAutosave(ref state, true, false, 14, 6), "client permits next-day save");
    AssertState(state, true, 13, 5, true, "client leaves the night marker and day counters intact");
    Assert(TrySafeAutosave(ref state, 14, 6), "quota remains free after re-enabling on the host");
    AssertState(state, true, 14, 6, false, "the allowed save replaces the recorded day");
}

static void BothDayCountersIdentifyARecord()
{
    State state = default;
    SeedOnLevelLoaded(ref state, 13, 5, isDaytime: true, isSafe: true);
    Assert(TrySafeAutosave(ref state, 13, 1), "an island change with the same reign day permits a save");
    Assert(!TrySafeAutosave(ref state, 13, 1), "the new island record deduplicates");
    Assert(TrySafeAutosave(ref state, 1, 1), "a reign reset with the same island day permits a save");
    Assert(TrySafeAutosave(ref state, 2, 2), "a change in both counters permits a save");
    AssertState(state, true, 2, 2, false, "both counters are updated");
}

static void SameDayNightfall()
{
    State state = default;
    SeedOnLevelLoaded(ref state, 13, 5, isDaytime: true, isSafe: true);
    RecordBecomeUnsafe(ref state, isDaytime: false);
    RecordBecomeUnsafe(ref state, isDaytime: true);
    AssertState(state, true, 13, 5, true, "a daytime attack preserves previously observed nightfall");
    Assert(TrySafeAutosave(ref state, 13, 5), "blood-moon dawn saves even with both day counters unchanged");
    AssertState(state, true, 13, 5, false, "the dawn save clears the night marker");
    Assert(!TrySafeAutosave(ref state, 13, 5), "that day's later recovery is deduplicated");
}

static void ResetAndReseed()
{
    State state = default;
    SeedOnLevelLoaded(ref state, 13, 5, isDaytime: true, isSafe: true);
    RecordBecomeUnsafe(ref state, isDaytime: false);
    SeedOnLevelLoaded(ref state, 13, 5, isDaytime: true, isSafe: true);
    AssertState(state, true, 13, 5, false, "loading a safe save clears the stale night marker");
    Assert(!TrySafeAutosave(ref state, 13, 5), "the freshly seeded safe record takes effect");

    SeedOnLevelLoaded(ref state, 2, 1, isDaytime: false, isSafe: true);
    AssertState(state, false, 0, 0, true, "a night load discards the previous record even if saved safe");
    SeedOnLevelLoaded(ref state, 2, 1, isDaytime: true, isSafe: false);
    AssertState(state, false, 0, 0, false, "an unsafe daytime load clears all fields");

    Assert(TrySafeAutosave(ref state, 2, 1), "the fresh level can save on recovery");
    RecordBecomeUnsafe(ref state, isDaytime: false);
    state = default; // ResetState on unload.
    AssertState(state, false, 0, 0, false, "unload clears the record and night marker");
    Assert(TrySafeAutosave(ref state, 2, 1), "the old session's quota is gone even when counters match");
}

static bool Blocks(float hour, bool modEnabled = true, bool hasWorldAuth = true, bool isLevelLoading = false,
    bool isDaytime = true, bool isSafe = false)
    => ShouldBlockDuskBecomeSafe(modEnabled, hasWorldAuth, isLevelLoading, isDaytime, isSafe, hour);

static bool TrySafeAutosave(ref State state, int reignDay, int islandDay, bool nativeCanSave = true,
    bool inRun = true, bool saveNowMet = false, bool forceRetry = false)
    => nativeCanSave && (!IsPureSafeAutosaveTrigger(inRun, nativeCanSave, true, saveNowMet, forceRetry)
        || EvaluatePureSafeAutosave(ref state, true, true, reignDay, islandDay));

static void AssertState(State state, bool recorded, int reignDay, int islandDay, bool nightSeen, string context)
{
    var actual = (state.HasSafeAutosaveRecord, state.LastTotalDaysInReign, state.LastIslandDays,
        state.NightSeenSinceLastSafeSave);
    var expected = (recorded, reignDay, islandDay, nightSeen);
    Assert(actual == expected, $"{context}. Expected {expected}, got {actual}.");
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
