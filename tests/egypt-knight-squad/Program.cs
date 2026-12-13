using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.EgyptKnightSquadPolicy;
using Reason = KingdomEnhancedMod.EgyptKnightSquadPolicy.RetireReason;

var tests = new (string Name, Action Run)[]
{
    ("Eligibility and two-slot reconciliation", Eligibility),
    ("Active retirement, boarding and disembarkation", Retirement),
    ("One and two combat losses, style changes and next day", Deaths),
    ("World unload, load and pooled knight activation", Reset),
    ("Pool growth preserves active escorts", PoolGrowth),
    ("Left and right formations", Formation),
    ("Combat and relocation boundaries", Leashes),
    ("Countdown identity and version-specific slash", GhostRules),
    ("Egypt and custom scope take precedence over Y fallback", Scaling),
    ("Co-op menu stays live while solo menu pauses", WorldStates),
    ("A surviving escort template recovers its unloaded source and FX pools", SourceUnload),
};

foreach (var (name, run) in tests)
{
    run();
    Console.WriteLine($"PASS {name}");
}
Console.WriteLine($"EgyptKnightSquad: {tests.Length}/{tests.Length} passed.");

static void SourceUnload()
{
    static WarriorGhostLeader NewSource(string suffix)
    {
        var go = new UnityEngine.GameObject("Anubis_Warrior_egypt");
        var leader = new WarriorGhostLeader
        {
            gameObject = go,
            _spawnEffectPrefab = new("Spawn" + suffix),
            _deSpawnEffectPrefab = new("Despawn" + suffix)
        };
        go.Leader = leader;
        return leader;
    }

    const int egypt = WorldShopPlan.EgyptBiomeIndex;
    Managers.Inst = new();
    BiomeHolder.Inst = new();
    var first = NewSource("BeforeUnload");
    var biome = new BiomeData();
    biome.swapData.prefabSwapPool.Add(new() { swap = first.gameObject });
    BiomeHolder.Inst.biomeData[egypt] = biome;
    Equal(true, PatchRoles_EgyptKnightSquad.EnsurePools());
    var firstPools = Managers.Inst.pools.cachedSyncIdPoolPairs;
    var template = firstPools[30140].Prefab;
    Equal(first._spawnEffectPrefab, firstPools[30141].Prefab);
    Equal(first._deSpawnEffectPrefab, firstPools[30142].Prefab);

    UnityEngine.Object.Destroy(first);
    UnityEngine.Object.Destroy(first.gameObject);
    Equal(true, first == null && !ReferenceEquals(first, null));
    Managers.Inst = new();
    BiomeHolder.Inst = null;
    Equal(false, PatchRoles_EgyptKnightSquad.EnsurePools());
    Equal(0, Managers.Inst.pools.cachedSyncIdPoolPairs.Count);

    var recovered = NewSource("AfterUnload");
    BiomeHolder.Inst = new();
    var full = new BiomeData();
    full.swapData.prefabSwapPool.Add(new() { swap = first.gameObject, original = recovered.gameObject });
    const string biomePath = "Biomes/Egypt";
    UnityEngine.Resources.Assets[biomePath] = full;
    BiomeHolder.Inst.biomePathStrings[egypt] = biomePath;
    Equal(true, PatchRoles_EgyptKnightSquad.EnsurePools());
    var recoveredPools = Managers.Inst.pools.cachedSyncIdPoolPairs;
    Equal(template, recoveredPools[30140].Prefab);
    Equal(recovered._spawnEffectPrefab, recoveredPools[30141].Prefab);
    Equal(recovered._deSpawnEffectPrefab, recoveredPools[30142].Prefab);
}

static bool Eligible(string tag = "Knight", int style = 5, bool enabled = true,
    bool worldReady = true, bool active = true, bool behaviourEnabled = true, bool dead = false, bool inert = false,
    bool despawnOnLoad = false, bool embarked = false)
    => Policy.IsEligible(enabled, worldReady, active, behaviourEnabled, tag == "Knight", style,
        despawnOnLoad, dead, inert, embarked);

static void Eligibility()
{
    Equal(true, Eligible());
    Equal(false, Eligible(tag: "Squire"));
    Equal(false, Eligible(tag: "knight"));
    for (int style = -1; style <= 6; style++)
        Equal(style == 5, Eligible(style: style));
    Equal(false, Eligible(enabled: false));
    Equal(false, Eligible(worldReady: false));
    Equal(false, Eligible(active: false));
    Equal(false, Eligible(behaviourEnabled: false));
    Equal(false, Eligible(dead: true));
    Equal(false, Eligible(inert: true));
    Equal(false, Eligible(despawnOnLoad: true));
    Equal(false, Eligible(embarked: true));

    var roster = new Policy.Roster();
    Equal(0, Reconcile(roster, 12, Eligible(tag: "Squire")));
    Equal(0, Reconcile(roster, 12, Eligible(style: 4)));
    Equal(2, Reconcile(roster, 12, true));
    for (int i = 0; i < 20; i++)
        Equal(0, Reconcile(roster, 12, true));
    Equal(2, roster.ActiveCount);
    Equal(false, roster.TryOccupy(2, 12));
}

static void Retirement()
{
    foreach (var reason in new[] { Reason.KnightUnavailable, Reason.KnightDisabled,
        Reason.Demoted, Reason.Boarding, Reason.StyleChanged, Reason.ModDisabled, Reason.OutOfFormation })
    {
        var roster = new Policy.Roster();
        Equal(2, Reconcile(roster, 12, true));
        Equal(true, Policy.ShouldDespawn(reason, worldAuthority: true, unloading: false));
        Equal(true, roster.Release(0, 12, reason));
        Equal(true, roster.Release(1, 12, reason));
        Equal(0, roster.ActiveCount);
        Equal(0, roster.KilledCountOnDay);
    }

    var boarding = new Policy.Roster();
    Equal(2, Reconcile(boarding, 12, true));
    Equal(true, boarding.Release(0, 12, Reason.CombatDeath));
    Equal(true, boarding.Release(1, 12, Reason.Boarding));
    Equal(0, Reconcile(boarding, 12, Eligible(embarked: true)));
    Equal(false, boarding.CanOccupy(0, 12));
    Equal(true, boarding.CanOccupy(1, 12));
    Equal(false, boarding.TryOccupy(0, 12));
    Equal(1, Reconcile(boarding, 12, Eligible()));
    Equal(false, boarding.CanOccupy(0, 12));
    Equal(false, boarding.CanOccupy(1, 12));
    Equal(1, boarding.KilledCountOnDay);
    Equal(true, boarding.CanOccupy(0, 13));
    Equal(0, boarding.KilledCountOnDay);
}

static void Deaths()
{
    var roster = new Policy.Roster();
    Equal(2, Reconcile(roster, 12, true));
    Equal(true, roster.Release(1, 12, Reason.CombatDeath));
    Equal(false, roster.Release(1, 12, Reason.CombatDeath));
    Equal(1, roster.KilledCountOnDay);
    Equal(0, Reconcile(roster, 12, true));
    Equal(true, roster.Release(0, 12, Reason.StyleChanged));
    Equal(0, Reconcile(roster, 12, Eligible(style: 2)));
    Equal(true, roster.CanOccupy(0, 12));
    Equal(false, roster.CanOccupy(1, 12));
    Equal(1, Reconcile(roster, 12, Eligible()));
    Equal(true, roster.Release(0, 12, Reason.CombatDeath));
    Equal(2, roster.KilledCountOnDay);
    Equal(0, Reconcile(roster, 12, true));
    Equal(2, Reconcile(roster, 13, true));
    Equal(13, roster.RecordedDay);
    Equal(0, roster.KilledCountOnDay);
    Equal(true, roster.Release(1, 14, Reason.CombatDeath));
    Equal(14, roster.RecordedDay);
    Equal(1, roster.KilledCountOnDay);
}

static void Reset()
{
    Equal(false, Policy.ShouldDespawn(Reason.WorldUnload, worldAuthority: true, unloading: true));
    Equal(false, Policy.ShouldDespawn(Reason.KnightDisabled, worldAuthority: true, unloading: true));
    Equal(false, Policy.ShouldDespawn(Reason.StyleChanged, worldAuthority: false, unloading: false));
    Equal(false, Policy.ShouldDespawn(Reason.CombatDeath, worldAuthority: true, unloading: false));
    foreach (var reset in new[] { Reason.WorldUnload, Reason.KnightDisabled })
    {
        var roster = new Policy.Roster();
        Equal(2, Reconcile(roster, 12, true));
        Equal(true, roster.Release(0, 12, Reason.CombatDeath));
        Equal(true, roster.Release(1, 12, reset));
        Equal(1, roster.KilledCountOnDay);
        roster.Reset();
        Equal(0, roster.ActiveCount);
        Equal(0, roster.KilledCountOnDay);
        Equal(2, Reconcile(roster, 12, true));
    }
}

static void Formation()
{
    foreach (int side in new[] { -1, 1 })
    {
        float stand0 = Policy.ComputeFormationSlotX(10, 0, side, charging: false, retreating: false);
        float stand1 = Policy.ComputeFormationSlotX(10, 1, side, charging: false, retreating: false);
        Equal(-side, Math.Sign(stand0 - 10));
        Equal(-side, Math.Sign(stand1 - stand0));
        Equal(side, Math.Sign(Policy.ComputeFormationSlotX(10, 0, side, true, false) - 10));
        Equal(-side, Math.Sign(Policy.ComputeFormationSlotX(10, 1, side, true, false) - 10));
        float retreat0 = Policy.ComputeFormationSlotX(10, 0, side, true, true);
        float retreat1 = Policy.ComputeFormationSlotX(10, 1, side, true, true);
        Equal(-side, Math.Sign(retreat0 - 10));
        Equal(-side, Math.Sign(retreat1 - retreat0));
        Equal(retreat0, Policy.ComputeFormationSlotX(10, 0, side, false, true));
    }
}

static void PoolGrowth()
{
    Equal(16, Policy.InitialPoolCapacity);
    Equal(16, Policy.PoolCapacityForSpawn(16, 15, hasCachedObject: false));
    Equal(16, Policy.PoolCapacityForSpawn(16, 16, hasCachedObject: true));
    Equal(32, Policy.PoolCapacityForSpawn(16, 16, hasCachedObject: false));
    Equal(48, Policy.PoolCapacityForSpawn(32, 32, hasCachedObject: false));
    Equal(0, Policy.PoolCapacityForSpawn(0, 16, hasCachedObject: false));
    Equal(16, Policy.PoolCapacityForSpawn(16, 11, hasCachedObject: false, headroom: 4));
    Equal(28, Policy.PoolCapacityForSpawn(16, 12, hasCachedObject: false, headroom: 4));
    Equal(40, Policy.PoolCapacityForSpawn(28, 24, hasCachedObject: false, headroom: 4));
}

static void Leashes()
{
    Equal(10f, Policy.CombatLeash(charging: false));
    Equal(12f, Policy.CombatLeash(charging: true));
    Equal(true, Policy.WithinCombatLeash(20, 30, charging: false));
    Equal(false, Policy.WithinCombatLeash(20, 30.01f, charging: false));
    Equal(true, Policy.WithinCombatLeash(20, 8, charging: true));
    Equal(false, Policy.WithinCombatLeash(20, 7.99f, charging: true));
    Equal(true, Policy.WithinHardLeash(knightX: 20, escortX: 4, enemyX: 36));
    Equal(false, Policy.WithinHardLeash(20, 3.99f, 36));
    Equal(false, Policy.WithinHardLeash(20, 4, 36.01f));
    Equal(false, Policy.ShouldRelocate(20, 65));
    Equal(true, Policy.ShouldRelocate(20, -25.01f));
}

static void GhostRules()
{
    const string escort = "Anubis_Warrior_egypt_KnightEscort";
    Equal(true, Policy.IsEscortName(escort));
    Equal(true, Policy.IsEscortName(escort + "(Clone)"));
    Equal(true, Policy.IsEscortName(escort + " P1"));
    Equal(false, Policy.IsEscortName("Anubis_Warrior_egypt(Clone)"));
    Equal(false, Policy.IsEscortName("Anubis_Warrior_egypt P1"));
    Equal(false, Policy.IsEscortName(null));
#if KTC_GAME_248 || KTC_GAME_250
    Equal(true, Policy.ShouldUseSingleTargetSlash(true));
#else
    Equal(false, Policy.ShouldUseSingleTargetSlash(true));
#endif
    Equal(false, Policy.ShouldUseSingleTargetSlash(false));
}

static void Scaling()
{
    Equal(true, Policy.TryGetScaleY(true, false, false, 1f, out float fallback));
    Equal(0.775f, fallback);
    Equal(false, Policy.TryGetScaleY(true, true, false, 1.25f, out _));
    Equal(false, Policy.TryGetScaleY(true, true, true, 1.25f, out _));
    Equal(true, Policy.TryGetScaleY(false, false, false, 1.25f, out float disabled));
    Equal(1.25f, disabled);
    Equal(true, Policy.TryGetScaleY(true, false, true, 0.85f, out float retired));
    Equal(0.85f, retired);
}

static void WorldStates()
{
    Equal(true, Policy.IsWorldLive(Policy.GameStatePlaying, isClientPresent: false));
    Equal(true, Policy.IsWorldLive(Policy.GameStatePlaying, isClientPresent: true));
    Equal(false, Policy.IsWorldLive(Policy.GameStateMenu, isClientPresent: false));
    Equal(true, Policy.IsWorldLive(Policy.GameStateMenu, isClientPresent: true));
    Equal(false, Policy.IsWorldLive(0, isClientPresent: true));

    Equal(true, Policy.IsWorldPaused(Policy.GameStateMenu, isClientPresent: false));
    Equal(false, Policy.IsWorldPaused(Policy.GameStateMenu, isClientPresent: true));
    Equal(false, Policy.IsWorldPaused(Policy.GameStatePlaying, isClientPresent: false));
}

static int Reconcile(Policy.Roster roster, int day, bool eligible)
{
    int count = roster.Reconcile(day, eligible);
    int occupied = 0;
    for (int slot = 0; slot < Policy.Capacity && occupied < count; slot++)
    {
        if (roster.TryOccupy(slot, day))
            occupied++;
    }
    Equal(count, occupied);
    return occupied;
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"Expected {expected}, got {actual}.");
}
