using System;
using KingdomEnhancedMod;

var cases = new Action[] { Descriptor, Cooldown, Squads, FormationOffsets };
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

static void Squads()
{
    Equal(4, AnubisFlailPolicy.SupplementalSquadCount);
    Equal(4, AnubisFlailPolicy.ArchersPerSquad);
    for (int squad = 0; squad < AnubisFlailPolicy.SupplementalSquadCount; squad++)
    {
        Equal(squad < 2, AnubisFlailPolicy.IsGreeceSquad(squad));
        Equal(squad < 2 ? 0 : 30, AnubisFlailPolicy.GetSquadDurationSeconds(squad));
    }
    Equal(false, AnubisFlailPolicy.IsGreeceSquad(-1));
}

static void FormationOffsets()
{
    Near(1.5f, AnubisFlailPolicy.ComputeSpawnOffsetX(0, 0, 0f));
    Near(0.15f, AnubisFlailPolicy.ComputeSpawnOffsetX(1, 0, 2f));
    Near(-1.2f, AnubisFlailPolicy.ComputeSpawnOffsetX(2, 0, 1f));
    Near(-2.55f, AnubisFlailPolicy.ComputeSpawnOffsetX(3, 0, 1f));
    Near(-3.67f, AnubisFlailPolicy.ComputeSpawnOffsetX(3, 4, 1f));
    Near(3.67f, AnubisFlailPolicy.ComputeSpawnOffsetX(3, 4, -2f));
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
