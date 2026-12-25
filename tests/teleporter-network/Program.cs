using KingdomEnhancedMod;
using static KingdomEnhancedMod.TeleporterNetworkPolicy;

Action[] tests = { Sorting, InitialSelection, DirectionInput, WrappingAndReconciliation, TimeoutAndCamera, DockAndBeacons };
int failures = 0;
foreach (var test in tests)
{
    try
    {
        test();
        Console.WriteLine($"PASS {test.Method.Name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {test.Method.Name}: {ex.Message}");
    }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
return failures == 0 ? 0 : 1;

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"Expected {expected}, got {actual}");
}

static List<TeleporterStation> Sorted(params TeleporterStation[] raw)
{
    var sorted = new List<TeleporterStation>();
    SortStations(raw, sorted);
    return sorted;
}

static void Sorting()
{
    var sorted = Sorted(new(3, 5, true), new(8, -2, true), new(1, 5, true),
        new(4, -100, false), new(6, float.NaN, true),
        new(9, float.PositiveInfinity, true), new(10, float.NegativeInfinity, true));
    Equal("8,1,3", string.Join(",", sorted.Select(s => s.Key)));
    SortStations(ReadOnlySpan<TeleporterStation>.Empty, sorted);
    Equal(0, sorted.Count);
}

static void InitialSelection()
{
    var sorted = Sorted(new(1, -10, true), new(2, 0, true), new(3, 10, true), new(4, 90, true));
    Equal(3, ChooseInitialIndex(sorted, 2, 4));
    Equal(0, ChooseInitialIndex(sorted, 2, 99));
    Equal(0, ChooseInitialIndex(sorted, 2, 2));
    Equal(0, ChooseInitialIndex(sorted, 99, 0));
    Equal(0, ChooseInitialIndex(Sorted(new TeleporterStation(2, 0, true)), 2, 99));
    Equal(-1, ChooseInitialIndex(Sorted(), 2, 3));
}

static void DirectionInput()
{
    foreach (var (axis, direction) in new[] { (-1f, -1), (-0.45f, -1), (-0.449f, 0),
        (0f, 0), (0.449f, 0), (0.45f, 1), (1f, 1),
        (float.NaN, 0), (float.PositiveInfinity, 0), (float.NegativeInfinity, 0) })
        Equal(direction, NormalizeAxis(axis));

    DirectionalInputState state = default;
    Equal(1, StepDirectionInput(ref state, 1, 0f));
    Equal(0.32f, state.RepeatCooldown);
    Equal(0, StepDirectionInput(ref state, 1, 0.31f));
    float remaining = state.RepeatCooldown;
    foreach (float dt in new[] { -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        Equal(0, StepDirectionInput(ref state, 1, dt));
        Equal(remaining, state.RepeatCooldown);
    }
    Equal(1, StepDirectionInput(ref state, 1, 0.02f));
    Equal(0.22f, state.RepeatCooldown);
    Equal(0, StepDirectionInput(ref state, 1, 0.21f));
    Equal(1, StepDirectionInput(ref state, 1, 0.02f));
    Equal(-1, StepDirectionInput(ref state, -1, 0f));
    Equal(0.32f, state.RepeatCooldown);
    Equal(0, StepDirectionInput(ref state, 0, 100f));
    Equal(0, state.HeldDirection);
    Equal(0f, state.RepeatCooldown);
    Equal(-1, StepDirectionInput(ref state, -1, 0f));
}

static void WrappingAndReconciliation()
{
    Equal(-1, WrapIndex(0, 0));
    Equal(0, WrapIndex(3, 3));
    Equal(2, WrapIndex(-1, 3));
    Equal(1, WrapIndex(-8, 3));
    Equal(1, WrapIndex(int.MinValue, 3));
    Equal(1, WrapIndex(int.MaxValue, 3));
    var sorted = Sorted(new(1, 0, true), new(2, 5, true), new(3, 10, true));
    Equal(2, ReconcileSelectionIndex(sorted, 3, 5f, 2));
    Equal(1, ReconcileSelectionIndex(sorted, 2, 5f, 2));
    Equal(0, ReconcileSelectionIndex(sorted, 99, 5f, 2));
    Equal(2, ReconcileSelectionIndex(sorted, 99, 9f, 2));
    Equal(0, ReconcileSelectionIndex(Sorted(new TeleporterStation(2, 0, true)), 99, 1f, 2));
    Equal(-1, ReconcileSelectionIndex(Sorted(), 99, 1f, 2));
}

static void TimeoutAndCamera()
{
    Equal(5f, RefreshTimeRemaining(2f, 12f));
    Equal(9f, RefreshTimeRemaining(9f, 12f));
    Equal(12f, RefreshTimeRemaining(20f, 12f));
    Equal(5f, RefreshTimeRemaining(15f, 3f));
    foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
        Equal(10f, RefreshTimeRemaining(15f, invalid));
    Equal(5f, RefreshTimeRemaining(float.NaN, 10f));
    Equal(false, ShouldSnapCamera(0f, 18f));
    Equal(true, ShouldSnapCamera(0f, -18.01f));
    Equal(true, ShouldSnapCamera(float.NaN, 0f));
    Equal(true, ShouldSnapCamera(float.PositiveInfinity, 0f));
}

static void DockAndBeacons()
{
    var sorted = Sorted(Enumerable.Range(0, 9)
        .Reverse().Select(i => new TeleporterStation(i + 1, i * 20, true)).ToArray());
    Equal(-1, FindDockPortalIndex(sorted, false, 20));
    Equal(-1, FindDockPortalIndex(sorted, true, float.NaN));
    Equal(-1, FindDockPortalIndex(sorted, true, -29));
    Equal(0, FindDockPortalIndex(sorted, true, -28));
    Equal(1, FindDockPortalIndex(sorted, true, 30));
    Equal(2, FindDockPortalIndex(sorted, true, 39));
    var assignments = new List<BeaconAssignment>();
    AssignBeacons(sorted, true, 39, assignments);
    Equal(1, assignments.Count(a => a.IsDockPortal));
    var dock = assignments[2];
    Equal(-1, dock.PaletteSlot);
    Equal((56, 182, 255), ((int)dock.Primary.R, (int)dock.Primary.G, (int)dock.Primary.B));
    Equal(((byte)184, (byte)242, (byte)255), dock.Highlight);
    Equal(((byte)22, (byte)90, (byte)138), dock.Shadow);
    var regular = assignments.Where(a => !a.IsDockPortal).ToArray();
    Equal("0,1,2,3,4,5,0,1", string.Join(",", regular.Select(a => a.PaletteSlot)));
    Equal(6, regular.Take(6).Select(a => a.Primary).Distinct().Count());
    Equal("245,194,66;56,212,122;232,74,95;168,100,245;242,133,48;50,201,184",
        string.Join(";", regular.Take(6).Select(a => $"{a.Primary.R},{a.Primary.G},{a.Primary.B}")));
    Equal(regular[0].Primary, regular[6].Primary);
    Equal(regular[1].Primary, regular[7].Primary);
    Equal("1,2,3,4,5,6,7,8,9", string.Join(",", assignments.Select(a => a.Key)));
    AssignBeacons(sorted, false, 39, assignments);
    Equal("0,1,2,3,4,5,0,1,2", string.Join(",", assignments.Select(a => a.PaletteSlot)));
}
