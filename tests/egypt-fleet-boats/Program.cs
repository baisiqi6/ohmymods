using Policy = KingdomEnhancedMod.EgyptFleetBoatPolicy;
using Mode = KingdomEnhancedMod.EgyptFleetBoatPolicy.ReconciliationMode;

int checks = 0;
void Equal<T>(T expected, T actual, string scenario)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{scenario}: expected {expected}, got {actual}");
    checks++;
}

foreach (var (stone, iron, tech, castle, era, wall, expected) in new[]
{
    (false, false, 1, 3, 1, 2, 0),
    (true, false, 0, -1, 0, 0, 2),
    (false, false, 2, -1, 0, 0, 2),
    (false, false, 0, 4, 0, 0, 2),
    (false, false, 0, -1, 2, 0, 2),
    (false, false, 0, -1, 0, 3, 2),
    (false, true, 0, -1, 0, 0, 4),
    (false, false, 3, -1, 0, 0, 4),
    (false, false, 0, 6, 0, 0, 4),
    (false, false, 0, -1, 3, 0, 4),
    (true, false, 0, -1, 0, 5, 4)
})
    Equal(expected, Policy.EvaluateTierTarget(stone, iron, tech, castle, era, wall), "tier sources");

foreach (var (carry, tier, active, standby, riverless, mode, desired, target, spawn) in new[]
{
    (-4, -2, -3, -1, false, Mode.Complete, 0, 0, 0),
    (0, 2, 0, 0, false, Mode.SpawnActive, 2, 0, 2),
    (2, 2, 2, 0, false, Mode.Complete, 2, 0, 0),
    (2, 4, 2, 0, false, Mode.SpawnActive, 4, 0, 2),
    (10, 2, 3, 0, false, Mode.SpawnActive, 4, 0, 1),
    (4, 2, 10, 0, false, Mode.Complete, 4, 0, 0),
    (4, 4, 2, 2, false, Mode.MixedAnomalousDeferred, 4, 0, 0),
    (4, 2, 2, 8, true, Mode.MixedAnomalousDeferred, 4, 0, 0),
    (2, 2, 2, 2, false, Mode.Complete, 2, 0, 0),
    (2, 4, 0, 2, false, Mode.PromoteStandby, 4, 4, 0),
    (0, 4, 0, 4, true, Mode.Complete, 4, 0, 0),
    (3, 2, 0, 0, true, Mode.PromoteStandbyRiverless, 3, 3, 0),
    (4, 2, 2, 0, true, Mode.ActiveRiverlessDeferred, 4, 0, 0)
})
{
    var plan = Policy.ComputeReconciliation(carry, tier, active, standby, riverless);
    Equal((mode, desired, target, spawn),
        (plan.Mode, plan.Desired, plan.TargetStandby, plan.SpawnCount), "ownership reconciliation");
    if (target > 0 || spawn > 0)
    {
        var repeat = Policy.ComputeReconciliation(carry, tier, active + spawn, Math.Max(standby, target), riverless);
        Equal(Mode.Complete, repeat.Mode, "rerun after materializing");
    }
}

for (int boat = 1; boat <= 4; boat++)
{
    int normal = boat % 2 == 1 ? -1 : 1;
    Equal(normal, Policy.ResolveFleetBoatSide(boat, false, false), "two threats");
    Equal(normal, Policy.ResolveFleetBoatSide(boat, true, true), "both sides clear");
    Equal(1, Policy.ResolveFleetBoatSide(boat, true, false), "left clear");
    Equal(-1, Policy.ResolveFleetBoatSide(boat, false, true), "right clear");
}
Equal(true, Policy.ShouldRebalanceFleetSides(true, false, 2, 2), "one-sided clear always realigns");
Equal(true, Policy.ShouldRebalanceFleetSides(false, true, 2, 2), "right clear always realigns");
Equal(false, Policy.ShouldRebalanceFleetSides(true, true, 2, 2), "balanced dual-clear keeps native sides");
Equal(false, Policy.ShouldRebalanceFleetSides(false, false, 2, 1), "near-balanced dual-threat keeps native sides");
Equal(true, Policy.ShouldRebalanceFleetSides(true, true, 4, 0), "skewed dual-clear rebalances");
Equal(true, Policy.ShouldRebalanceFleetSides(false, false, 0, 2), "skewed dual-threat rebalances");
Console.WriteLine($"Egypt fleet boats: PASS ({checks} assertions)");
