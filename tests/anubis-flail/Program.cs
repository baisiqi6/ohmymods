using System;
using KingdomEnhancedMod;

var cases = new Action[]
{
    Descriptor, Cooldown, WarriorCounts, Squads, FormationOffsets,
    OtherArtefactPolicy, OtherArtefactTracker, OtherArtefactTrackerInvalidFields
};
int failures = 0;
foreach (var test in cases)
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
Console.WriteLine($"{cases.Length - failures}/{cases.Length} passed");
return failures == 0 ? 0 : 1;

static void Descriptor()
{
    const string anubis = "Anubis_Warrior_egypt_01";
    const int egypt = WorldShopPlan.EgyptBiomeIndex;
    Equal(true, AnubisFlailPolicy.IsFlailOfAnubisDescriptor(11, anubis, egypt));
    Equal(false, AnubisFlailPolicy.IsFlailOfAnubisDescriptor(2, anubis, egypt));
    Equal(false, AnubisFlailPolicy.IsFlailOfAnubisDescriptor(2, "Warrior_Ghost_Leader_norselands", 3));
    Equal(false, AnubisFlailPolicy.IsFlailOfAnubisDescriptor(11, anubis, 5));
    foreach (int biome in new[] { 3, 5, egypt })
    {
        Equal(true, AnubisFlailPolicy.IsFlailOfAnubisDescriptor(11, anubis, biome, allowForeign: true));
        Equal(false, AnubisFlailPolicy.IsFlailOfAnubisDescriptor(2, anubis, biome, allowForeign: true));
    }
    foreach (int biome in new[] { -1, 0, 1, 2, 4, 7 })
        Equal(false, AnubisFlailPolicy.IsFlailOfAnubisDescriptor(11, anubis, biome, allowForeign: true));
    foreach (string name in new[] { null, "", "Warrior_Ghost_Leader_Greece", "anubis_Warrior_egypt", "Clone_" + anubis })
        Equal(false, AnubisFlailPolicy.IsFlailOfAnubisDescriptor(11, name, egypt));
}

static void Cooldown()
{
    foreach (var (value, expected) in new[]
    {
        (0.2f, 0.2f), (0.5f, 0.5f), (1f, 1f), (-1f, 0.2f), (2f, 1f),
        (float.NaN, 1f), (float.PositiveInfinity, 1f), (float.NegativeInfinity, 1f)
    })
    {
        Equal(expected, AnubisFlailPolicy.NormalizeCooldownMultiplier(value));
        Near(60f * expected, AnubisFlailPolicy.ComputeEffectiveCooldown(true, value));
        Equal(60f, AnubisFlailPolicy.ComputeEffectiveCooldown(false, value));
    }
}

static void WarriorCounts()
{
    Equal(25, AnubisFlailPolicy.AnubisWarriorDurationSeconds);
    foreach (var (raw, expected) in new[] { (int.MinValue, 0), (0, 0), (4, 4), (16, 16), (int.MaxValue, 16) })
    {
        Equal(expected, AnubisFlailPolicy.NormalizeWarriorCount(raw));
        Equal(expected, AnubisFlailPolicy.ComputeEffectiveWarriorCount(true, raw));
        Equal(4, AnubisFlailPolicy.ComputeEffectiveWarriorCount(false, raw));
    }
}

static void Squads()
{
    Equal(4, AnubisFlailPolicy.SupplementalSquadCount);
    Equal(4, AnubisFlailPolicy.ArchersPerSquad);
    Equal(2, AnubisFlailPolicy.DefaultGreeceSquadCount);
    Equal(2, AnubisFlailPolicy.DefaultNorseSquadCount);
    for (int squad = 0; squad < AnubisFlailPolicy.SupplementalSquadCount; squad++)
    {
        Equal(squad < 2, AnubisFlailPolicy.IsGreeceSquad(squad));
        Equal(squad < 2 ? 0 : 30, AnubisFlailPolicy.GetSquadDurationSeconds(squad));
    }
    Equal(false, AnubisFlailPolicy.IsGreeceSquad(-1));

    foreach (var (raw, expected) in new[] { (int.MinValue, 0), (0, 0), (2, 2), (4, 4), (int.MaxValue, 4) })
        Equal(expected, AnubisFlailPolicy.NormalizeSquadCount(raw));

    for (int greeceCount = 0; greeceCount <= 4; greeceCount++)
    for (int norseCount = 0; norseCount <= 4; norseCount++)
    for (int squad = 0; squad < greeceCount + norseCount; squad++)
    {
        Equal(squad < greeceCount, AnubisFlailPolicy.IsGreeceSquad(squad, greeceCount));
        Equal(squad < greeceCount ? 0 : 30, AnubisFlailPolicy.GetSquadDurationSeconds(squad, greeceCount));
    }
}

static void FormationOffsets()
{
    Near(1.5f, AnubisFlailPolicy.ComputeSpawnOffsetX(0, 0, 0f));
    Near(0.15f, AnubisFlailPolicy.ComputeSpawnOffsetX(1, 0, 2f));
    Near(-1.2f, AnubisFlailPolicy.ComputeSpawnOffsetX(2, 0, 1f));
    Near(-2.55f, AnubisFlailPolicy.ComputeSpawnOffsetX(3, 0, 1f));
    Near(-3.67f, AnubisFlailPolicy.ComputeSpawnOffsetX(3, 4, 1f));
    Near(3.67f, AnubisFlailPolicy.ComputeSpawnOffsetX(3, 4, -2f));

    Near(1.5f, AnubisFlailPolicy.ComputeSpawnOffsetX(0, 0, 0, 1f));
    for (int total = 1; total <= 8; total++)
    {
        Near(1.5f, AnubisFlailPolicy.ComputeSpawnOffsetX(0, total, 0, 1f));
        if (total > 4)
            Near(-3.9f, AnubisFlailPolicy.ComputeSpawnOffsetX(total - 1, total, 0, 1f));

        float step = total > 4 ? 5.4f / (total - 1) : 1.35f;
        for (int squad = 0; squad < total; squad++)
        {
            float leader = AnubisFlailPolicy.ComputeSpawnOffsetX(squad, total, 0, 1f);
            Near(1.5f - squad * step, leader);
            for (int member = 1; member <= 4; member++)
            {
                float memberOffset = leader - 0.28f * member;
                Near(memberOffset, AnubisFlailPolicy.ComputeSpawnOffsetX(squad, total, member, 1f));
                Near(-memberOffset, AnubisFlailPolicy.ComputeSpawnOffsetX(squad, total, member, -1f));
            }
        }
    }
}

static void OtherArtefactPolicy()
{
    int[] eligibleTypes = { 1, 2, 5, 7, 8, 9, 10 };
    for (int type = 0; type <= 13; type++)
        Equal(Array.IndexOf(eligibleTypes, type) >= 0, OtherArtefactCooldownPolicy.IsEligibleItemType(type));
    Equal(false, OtherArtefactCooldownPolicy.IsEligibleItemType(-1));

    foreach (var (raw, expected) in new[]
    {
        (0.1f, 0.2f), (0.2f, 0.2f), (0.5f, 0.5f), (1f, 1f), (1.2f, 1f),
        (float.NaN, 1f), (float.PositiveInfinity, 1f), (float.NegativeInfinity, 1f)
    })
    {
        Equal(expected, OtherArtefactCooldownPolicy.NormalizeCooldownMultiplier(raw));
        Near(35f * expected, OtherArtefactCooldownPolicy.ComputeEffectiveCooldown(35f, true, raw));
        Equal(35f, OtherArtefactCooldownPolicy.ComputeEffectiveCooldown(35f, false, raw));
    }
}

static void OtherArtefactTracker()
{
    var tracker = new OtherArtefactCooldownTracker();
    const int id = 42;
    Equal(true, tracker.ComputeTarget(id, 35f, true, 0.5f, out float cooldown));
    Near(17.5f, cooldown);
    // Re-equip the same instance while its field still contains the last applied value.
    Equal(true, tracker.ComputeTarget(id, cooldown, true, 0.5f, out cooldown));
    Near(17.5f, cooldown);
    Equal(true, tracker.ComputeTarget(id, cooldown, true, 0.2f, out cooldown));
    Near(7f, cooldown);
    Equal(true, tracker.ComputeTarget(id, cooldown + 0.00005f, true, 0.8f, out cooldown));
    Near(28f, cooldown);
    Equal(true, tracker.ComputeTarget(id, cooldown, false, 0.2f, out cooldown));
    Near(35f, cooldown);
    Equal(true, tracker.ComputeTarget(id, cooldown, true, 0.2f, out cooldown));
    Near(7f, cooldown);

    Equal(true, tracker.ComputeTarget(43, 25f, true, 0.2f, out float otherCooldown));
    Near(5f, otherCooldown);
    Equal(true, tracker.ComputeTarget(id, 20f, true, 0.2f, out cooldown));
    Near(4f, cooldown);
    Equal(true, tracker.ComputeTarget(id, cooldown, false, 0.2f, out cooldown));
    Near(20f, cooldown);
    Equal(true, tracker.ComputeTarget(43, otherCooldown, false, 0.2f, out otherCooldown));
    Near(25f, otherCooldown);
}

static void OtherArtefactTrackerInvalidFields()
{
    var tracker = new OtherArtefactCooldownTracker();
    const int id = 42;
    Equal(true, tracker.ComputeTarget(id, 60f, true, 0.5f, out float cooldown));
    foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        Equal(invalid, OtherArtefactCooldownPolicy.ComputeEffectiveCooldown(invalid, true, 0.5f));
        Equal(false, tracker.ComputeTarget(id, invalid, true, 0.5f, out _));
    }
    Equal(true, tracker.ComputeTarget(id, cooldown, false, 0.5f, out cooldown));
    Near(60f, cooldown);
}

static void Near(float expected, float actual)
{
    if (!float.IsFinite(actual) || MathF.Abs(expected - actual) > 0.0001f)
        throw new Exception($"Expected {expected}, got {actual}");
}

static void Equal<T>(T expected, T actual)
{
    if (!Equals(expected, actual))
        throw new Exception($"Expected {expected}, got {actual}");
}
