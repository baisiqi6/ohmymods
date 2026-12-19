using System;
using KingdomEnhancedMod;

var cases = new (string Name, Action Run)[]
{
    (nameof(OneHpEnemy), OneHpEnemy),
    (nameof(MaskedEnemy), MaskedEnemy),
    (nameof(NinetyHpBoss), NinetyHpBoss),
    (nameof(MixedDamage), MixedDamage),
    (nameof(MaxIntDamage), MaxIntDamage),
    (nameof(IndependentEntitiesAndPoolReset), IndependentEntitiesAndPoolReset),
    (nameof(OddLethalHitFollowedByRespawnReset), OddLethalHitFollowedByRespawnReset),
    (nameof(ClearOnDeactivation), ClearOnDeactivation),
    (nameof(FatalAndSelfDamageBypass), FatalAndSelfDamageBypass),
    (nameof(NonPositiveDamageBypass), NonPositiveDamageBypass),
    (nameof(TrackingLimit), TrackingLimit)
};

int failures = 0;
foreach (var test in cases)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {test.Name}: {ex.Message}");
    }
}
Console.WriteLine($"{cases.Length - failures}/{cases.Length} passed");
return failures == 0 ? 0 : 1;

static void OneHpEnemy()
{
    var policy = new EnemyHealthPolicy();
    Equal((0, true, true), Describe(Hit(policy, 1, 1)));
    Equal((1, false, true), Describe(Hit(policy, 1, 1)));
}

static void MaskedEnemy()
{
    var policy = new EnemyHealthPolicy();
    int hp = 3;
    for (int arrow = 1; arrow <= 6; arrow++)
    {
        hp -= Hit(policy, 1, 1).AppliedDamage;
        Equal(3 - arrow / 2, hp);
    }
}

static void NinetyHpBoss()
{
    foreach (var sequence in new[]
    {
        new[] { 1 }, new[] { 2 }, new[] { 3 }, new[] { 5 }, new[] { 7 }, new[] { 10 },
        new[] { 1, 2, 3, 5, 7, 10 }
    })
    {
        var policy = new EnemyHealthPolicy();
        int hp = 90;
        int totalDamage = 0;
        int hit = 0;
        while (totalDamage < 180)
        {
            int incoming = Math.Min(sequence[hit % sequence.Length], 180 - totalDamage);
            hp -= Hit(policy, 1, incoming).AppliedDamage;
            totalDamage += incoming;
            hit++;
            Equal(90 - totalDamage / 2, hp);
        }
        Equal(0, hp);
        Equal(0, policy.TrackedCount);
    }
}

static void MixedDamage()
{
    var policy = new EnemyHealthPolicy();
    Equal(1, Hit(policy, 1, 3).AppliedDamage);
    Equal(2, Hit(policy, 1, 3).AppliedDamage);
    Equal(2, Hit(policy, 1, 4).AppliedDamage);
    Equal(2, Hit(policy, 1, 4).AppliedDamage);
    Equal(0, Hit(policy, 1, 1).AppliedDamage);
    Equal(2, Hit(policy, 1, 4).AppliedDamage);
    Equal(1, Hit(policy, 1, 1).AppliedDamage);
    Equal(0, policy.TrackedCount);
}

static void MaxIntDamage()
{
    var policy = new EnemyHealthPolicy();
    Equal(0, Hit(policy, 1, 1).AppliedDamage);
    Equal((1 << 30, false, true), Describe(Hit(policy, 1, int.MaxValue)));
    Equal(0, policy.TrackedCount);
}

static void IndependentEntitiesAndPoolReset()
{
    var policy = new EnemyHealthPolicy();
    Equal(0, Hit(policy, 1, 1).AppliedDamage);
    Equal(0, Hit(policy, 2, 1).AppliedDamage);
    Equal(2, policy.TrackedCount);
    policy.ResetEntity(1);
    Equal(1, policy.TrackedCount);
    Equal(0, Hit(policy, 1, 1).AppliedDamage);
    Equal(1, Hit(policy, 2, 1).AppliedDamage);
}

static void OddLethalHitFollowedByRespawnReset()
{
    // Repro for IL2CPP inlining Damageable.Reset() inside OnDisable():
    // 1 HP troll takes 3 dmg -> applied 1 (dies, leaves carry=1), respawns via AddEnemy reset.
    var policy = new EnemyHealthPolicy();
    var lethal = Hit(policy, 42, 3);
    Equal((1, false, true), Describe(lethal));
    Equal(1, policy.TrackedCount);

    policy.ResetEntity(42);
    Equal(0, policy.TrackedCount);
    Equal((0, true, true), Describe(Hit(policy, 42, 1)));
    Equal((1, false, true), Describe(Hit(policy, 42, 1)));
}

static void ClearOnDeactivation()
{
    var policy = new EnemyHealthPolicy();
    Hit(policy, 1, 1);
    Hit(policy, 2, 1);
    policy.ClearAll();
    Equal(0, policy.TrackedCount);
    Equal(0, Hit(policy, 1, 1).AppliedDamage);
    Equal(0, Hit(policy, 2, 1).AppliedDamage);
}

static void FatalAndSelfDamageBypass()
{
    foreach (bool fatal in new[] { true, false })
    {
        var policy = new EnemyHealthPolicy();
        Equal(0, Hit(policy, 1, 1).AppliedDamage);
        Equal((91, false, false), Describe(policy.ApplyDamage(1, 91, isFatalBypass: fatal, isSelfDamage: !fatal)));
        Equal(1, policy.TrackedCount);
        Equal(1, Hit(policy, 1, 1).AppliedDamage);
    }
}

static void NonPositiveDamageBypass()
{
    var policy = new EnemyHealthPolicy();
    Equal(0, Hit(policy, 1, 1).AppliedDamage);
    Equal((0, false, false), Describe(Hit(policy, 1, 0)));
    Equal((-3, false, false), Describe(Hit(policy, 1, -3)));
    Equal(1, policy.TrackedCount);
    Equal(1, Hit(policy, 1, 1).AppliedDamage);
}

static void TrackingLimit()
{
    var policy = new EnemyHealthPolicy();
    int limit = EnemyHealthPolicy.MaxTrackedEntities;
    for (int id = 0; id < limit; id++)
        Equal(0, Hit(policy, id, 1).AppliedDamage);

    Equal((1, false, true), Describe(Hit(policy, 0, 2)));
    Equal(1, Hit(policy, limit, 2).AppliedDamage);
    Equal(limit, policy.TrackedCount);
    Equal(0, Hit(policy, limit, 1).AppliedDamage);
    Equal(1, policy.TrackedCount);
    Equal(1, Hit(policy, limit, 1).AppliedDamage);
    Equal(0, Hit(policy, 0, 1).AppliedDamage);
}

static EnemyHealthPolicy.DamageDecision Hit(EnemyHealthPolicy policy, int id, int damage)
    => policy.ApplyDamage(id, damage, isFatalBypass: false, isSelfDamage: false);

static (int, bool, bool) Describe(EnemyHealthPolicy.DamageDecision decision)
    => (decision.AppliedDamage, decision.ShouldFlash, decision.Halved);

static void Equal<T>(T expected, T actual)
{
    if (!Equals(expected, actual))
        throw new InvalidOperationException($"Expected {expected}, got {actual}");
}
