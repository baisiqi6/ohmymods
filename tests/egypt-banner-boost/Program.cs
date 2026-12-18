using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.EgyptBannerBoostPolicy;
using Group = KingdomEnhancedMod.EgyptSteedArchetype;
using Unit = KingdomEnhancedMod.EgyptBannerUnit;
using Buff = KingdomEnhancedMod.EgyptBuffKind;

int checks = 0;
void Check(bool condition, string scenario)
{
    if (!condition) throw new Exception(scenario);
    checks++;
}

var groups = new[]
{
    (Group.Expansion, new[] { 1, 3, 5, 6, 8, 9, 10, 11, 12, 18, 20, 23, 24, 28, 35, 38, 39, 42, 45 }),
    (Group.HeavyArmor, new[] { 0, 2, 4, 7, 14, 15, 19, 21, 30, 31, 36, 37, 40, 43 }),
    (Group.SwiftWind, new[] { 13, 16, 17, 22, 25, 26, 27, 29, 32, 33, 34, 41, 44 })
};
var expected = groups.SelectMany(group => group.Item2.Select(id => (Id: id, Archetype: group.Item1)))
    .ToDictionary(row => row.Id, row => row.Archetype);
Check(expected.Count == Policy.KnownSteedTypeCount, "all steed IDs covered");
for (int steed = 0; steed < 46; steed++)
{
    Check(Policy.ResolveArchetype(steed, out bool known) == expected[steed] && known, $"steed {steed}");
    Check(Policy.HasSteedUnitIncrease(steed) == (expected[steed] != Group.HeavyArmor), $"UI for steed {steed}");
}
foreach (int steed in new[] { -1, 46, int.MaxValue })
    Check(Policy.ResolveArchetype(steed, out bool known) == Group.Expansion && !known, $"unknown steed {steed}");

foreach (var (steed, extra, buffs) in new[]
{
    (1, 2, new[] { Buff.MovementSpeed125 }),
    (0, 0, new[] { Buff.HpIncrease3, Buff.AttackCooldownReduction, Buff.MovementSpeed125 }),
    (13, 1, new[] { Buff.AttackCooldownReduction, Buff.MovementSpeed150, Buff.WorkersWorkFaster }),
    (-1, 2, new[] { Buff.MovementSpeed125 })
})
{
    Check(Policy.GetBuffs(steed).SequenceEqual(buffs), $"buffs for steed {steed}");
    foreach (var (weapon, workers, archers, javelins, pikemen) in new[]
    {
        (0, 0, 4, 2, 1),
        (11, 0, 3, 5, 2),
        (10, 0, 3, 2, 5),
        (9, 0, 8, 2, 1),
        (12, 4, 4, 2, 2),
        (99, 0, 4, 2, 1)
    })
    {
        var land = Enumerable.Repeat(Unit.Worker, workers == 0 ? 0 : workers + extra)
            .Concat(Enumerable.Repeat(Unit.Archer, workers == 0 ? archers + extra : archers))
            .Concat(Enumerable.Repeat(Unit.JavelinThrower, javelins))
            .Concat(Enumerable.Repeat(Unit.Pikemen, pikemen));
        Check(Policy.BuildFormationUnits(weapon, steed, false).SequenceEqual(land), $"weapon {weapon}, steed {steed}");
        Check(Policy.BuildFormationUnits(weapon, steed, true).SequenceEqual(land.Prepend(Unit.FleetBoat)),
            $"fleet weapon {weapon}, steed {steed}");
    }
}
var mapped = new[] { 9, 11, 12, 12, 12, 11, 9, 10 };
for (int item = 1; item <= 8; item++)
{
    Check(Policy.MapItem(item, true) == mapped[item - 1], $"foreign item {item} maps to the expected weapon");
    Check(Policy.MapItem(item, false) == item, $"disabled mapping leaves item {item} unchanged");
    foreach (int steed in new[] { 0, 1, 13 })
    foreach (bool fleet in new[] { false, true })
    {
        Check(Policy.BuildFormationUnits(item, steed, fleet).SequenceEqual(
            Policy.BuildFormationUnits(mapped[item - 1], steed, fleet)), $"foreign item {item}, steed {steed}, fleet {fleet}");
        Check(Policy.BuildFormationUnits(item, steed, fleet, false).SequenceEqual(
            Policy.BuildFormationUnits(0, steed, fleet)), $"disabled mapping for {item}, steed {steed}, fleet {fleet}");
    }
}
Console.WriteLine($"Egypt banner boost: PASS ({checks} assertions)");
