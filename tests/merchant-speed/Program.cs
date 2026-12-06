using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KingdomEnhancedMod;

internal static class Program
{
    private const BindingFlags DeclaredMethods = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static Action<Merchant> _merchantEnable;
    private static Action<Merchant> _merchantUpdate;
    private static Action<Merchant> _merchantDisable;
    private static Action<Merchant> _merchantDestroy;
    private static Action<Mule> _muleFollow;
    private static Action<Mule> _muleDisable;

    private static int Main()
    {
        (string Name, Action Test)[] tests =
        {
            ("Hook allowlist and signatures", HookAllowlist),
            ("Island width, deadzone and cap", WidthPolicy),
            ("Speed claim validation and release planning", SpeedPolicy),
            ("Live island, delayed load, bounds and map setting independence", LiveIsland),
            ("Merchant and Mule speed, idempotence and Follow", PairSync),
            ("Merchant active goals, Leave and stationary states", MerchantStates),
            ("Third-party walk and Mover writes", ExternalWrites),
            ("Mod toggle, lifecycle and pointer reuse", Lifecycle),
            ("Partial writes, rollback and next-frame retry", WriteFailures),
            ("Bounded claims and stale-key reclamation", ClaimCapacity),
            ("World authority, client Mule and missing difficulty", Authority),
            ("2.4.8 braking, follow distance and Halt simulation", Braking)
        };

        int failed = 0;
        foreach (var (name, test) in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception e)
            {
                failed++;
                Console.Error.WriteLine($"FAIL {name}: {e}");
            }
        }

        Console.WriteLine($"{tests.Length - failed}/{tests.Length} passed");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Speed(float expected, float actual, string message)
        => Check(float.IsFinite(actual) && Math.Abs(expected - actual) <= 1e-5f,
            $"{message} (expected {expected}, got {actual})");

    private static void HookAllowlist()
    {
        var root = typeof(PatchEconomy_MerchantSpeed);
        var containers = root.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Prepend(root);
        var hooks = containers.SelectMany(type =>
            type.GetCustomAttributes<HarmonyPatch>().SelectMany(patch =>
                type.GetMethods(DeclaredMethods).Where(method => method.IsDefined(typeof(HarmonyPrefix))
                    || method.IsDefined(typeof(HarmonyPostfix))).Select(method => (patch, method)))
            .Concat(type.GetMethods(DeclaredMethods).SelectMany(method =>
                method.GetCustomAttributes<HarmonyPatch>().Select(patch => (patch, method))))).ToArray();

        var patches = containers.SelectMany(type => type.GetCustomAttributes<HarmonyPatch>()
            .Concat(type.GetMethods(DeclaredMethods).SelectMany(method =>
                method.GetCustomAttributes<HarmonyPatch>()))).ToArray();
        Check(patches.Length == 6 && hooks.Length == 6, "exactly six installation targets");

        MethodInfo Find<TActor, TPhase>(string name, params Type[] signature) where TPhase : Attribute
        {
            var match = hooks.Single(pair => pair.patch.DeclaringType == typeof(TActor)
                && pair.patch.MethodName == name && pair.patch.ArgumentTypes.SequenceEqual(signature));
            Check(match.method.IsDefined(typeof(TPhase)), $"{name} has the requested patch timing");
            Check(typeof(TActor).GetMethod(name, DeclaredMethods, null, signature, null) != null,
                $"{name} resolves to a declared target");
            return match.method;
        }

        _merchantEnable = Find<Merchant, HarmonyPostfix>("OnEnable").CreateDelegate<Action<Merchant>>();
        _merchantUpdate = Find<Merchant, HarmonyPrefix>("Update").CreateDelegate<Action<Merchant>>();
        _merchantDisable = Find<Merchant, HarmonyPostfix>("OnDisable").CreateDelegate<Action<Merchant>>();
        _merchantDestroy = Find<Merchant, HarmonyPostfix>("OnDestroy").CreateDelegate<Action<Merchant>>();
        _muleFollow = Find<Mule, HarmonyPostfix>(nameof(Mule.Follow), typeof(Merchant))
            .CreateDelegate<Action<Mule>>();
        _muleDisable = Find<Mule, HarmonyPostfix>("OnDisable").CreateDelegate<Action<Mule>>();
    }

    private static void WidthPolicy()
    {
        Speed(100f, MerchantSpeedPolicy.MinValidBaselineWidth, "minimum baseline");
        Speed(1.15f, MerchantSpeedPolicy.DeadzoneRatio, "deadzone");
        Speed(4f, MerchantSpeedPolicy.MaxSpeedMultiplier, "maximum multiplier");
        Speed(8f, MerchantSpeedPolicy.DefaultWorldBoundsMargin, "default margin");
        Speed(1e-4f, MerchantSpeedPolicy.FieldEpsilon, "speed comparison epsilon");

        foreach (var (width, expected) in new (float, float)[]
        {
            (1000, 1), (1110, 1), (1150, 1), (1200, 1.2f), (2000, 2), (3000, 3),
            (4000, 4), (5000, 4), (8000, 4)
        })
            Speed(expected, MerchantSpeedPolicy.ComputeWidthMultiplier(width, 1000f, 0), $"width {width}");

        Speed(3f, MerchantSpeedPolicy.ComputeWidthMultiplier(3600f, 1000f, 200), "difficulty included");
        Speed(3f, MerchantSpeedPolicy.ComputeWidthMultiplier(3000f, 1000f, -200), "negative difficulty ignored");
        Speed(2f, MerchantSpeedPolicy.ComputeWidthMultiplier(200f, 100f, 0), "minimum valid baseline included");
        foreach (float baseline in new[] { 1f, 0f, -1f, 99f, float.NaN, float.PositiveInfinity })
            Speed(1f, MerchantSpeedPolicy.ComputeWidthMultiplier(3000f, baseline, 1000), $"bad baseline {baseline}");
        foreach (float width in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            Speed(1f, MerchantSpeedPolicy.ComputeWidthMultiplier(width, 1000f, 0), $"bad width {width}");

        Speed(321f, MerchantSpeedPolicy.ResolveActualIslandWidth(321f, -100f, 100f, 8f), "collider takes priority");
        Speed(220f, MerchantSpeedPolicy.ResolveActualIslandWidth(0f, -100f, 100f, 10f), "bounds and explicit margin");
        Speed(200f, MerchantSpeedPolicy.ResolveActualIslandWidth(-1f, -100f, 100f, 0f), "zero margin is valid");
        foreach (float margin in new[] { -1f, float.NaN, float.PositiveInfinity })
            Speed(216f, MerchantSpeedPolicy.ResolveActualIslandWidth(float.NaN, -100f, 100f, margin), "default margin");
        Speed(0f, MerchantSpeedPolicy.ResolveActualIslandWidth(0f, 10f, 10f, 8f), "collapsed bounds");
        Speed(0f, MerchantSpeedPolicy.ResolveActualIslandWidth(0f, 10f, -10f, 8f), "inverted bounds");
        Speed(0f, MerchantSpeedPolicy.ResolveActualIslandWidth(0f, float.NaN, 10f, 8f), "NaN bounds");
        Speed(0f, MerchantSpeedPolicy.ResolveActualIslandWidth(0f, -float.MaxValue, float.MaxValue, 8f), "overflowing bounds");

        Speed(1f, MerchantSpeedPolicy.ResolveMerchantTargetMultiplier(true, true, false, float.NaN), "invalid merchant ratio");
        Speed(4f, MerchantSpeedPolicy.ResolveMuleTargetMultiplier(true, 8f), "Mule target cap");
        Speed(1f, MerchantSpeedPolicy.ResolveMuleTargetMultiplier(true, -1f), "Mule target floor");
        Check(!MerchantSpeedPolicy.ShouldSyncMoverGoalSpeed(true, float.NaN, 1f, 1f, 3f),
            "invalid current goal speed");
        Check(!MerchantSpeedPolicy.ShouldSyncMoverFreeMoveSpeed(true, 1f, 1f, 1f, float.PositiveInfinity),
            "invalid target free speed");
    }

    private static void SpeedPolicy()
    {
        MerchantSpeedPolicy.EvaluateSpeedUpdate(default, float.MaxValue, 4f,
            out var claim, out _, out bool write, out _, out _, out bool release);
        Check(!claim.Active && !write && !release, "overflowing walk speed creates no claim");

        MerchantSpeedPolicy.EvaluateSpeedUpdate(default, 0.75f, 3f,
            out claim, out float target, out write, out float previous, out float original, out release);
        Check(claim.Active && write && !release, "first boost plans a claim");
        Speed(0.75f, claim.OriginalSpeed, "first boost records native speed");
        Speed(2.25f, claim.LastAppliedSpeed, "first boost records target");
        Speed(2.25f, target, "boost walk target");
        Speed(0.75f, previous, "boost previous goal speed");
        Speed(0.75f, original, "boost original goal speed");

        foreach (var (invalidWalk, multiplier) in new[] { (float.NaN, 1f), (0f, 1f), (2.25f, float.PositiveInfinity) })
        {
            MerchantSpeedPolicy.EvaluateSpeedUpdate(claim, invalidWalk, multiplier,
                out var retained, out _, out write, out _, out _, out release);
            Check(retained.Active && !write && !release, "invalid inputs preserve responsibility");
            Speed(0.75f, retained.OriginalSpeed, "retained original");
            Speed(2.25f, retained.LastAppliedSpeed, "retained applied speed");
        }

        MerchantSpeedPolicy.EvaluateSpeedUpdate(claim, 2.25f, 1f,
            out var restored, out target, out write, out previous, out original, out release);
        Check(!restored.Active && write && release, "return to 1x plans release after synchronization");
        Speed(0.75f, target, "restore walk target");
        Speed(2.25f, previous, "restore previous goal speed");
        Speed(0.75f, original, "restore original goal speed");
    }

    private static void SetIsland(float width)
    {
        var ground = new UnityEngine.BoxCollider2D { size = (width, 1f) };
        World.GroundCollider = ground;
        World.WorldBoundsMargin = 8f;
        Managers.Inst = new Managers
        {
            level = new Level { GroundCollider = ground },
            world = new World { worldBounds = new Sided<float> { left = 0f, right = width - 16f } },
            game = new Game { currentLevelConfig = new LevelConfig { minLevelWidth = 1000f } }
        };
    }

    private static void Reset(float islandWidth = 3000f)
    {
        SetIsland(islandWidth);
        ModConfig.Enabled.Value = true;
        ModConfig.MapSizeMultiplier.Value = 1f;
        NetworkBigBoss.HasWorldAuth = true;
        ProgramDirector.IsClient = false;
        BiomeHolder.Inst = new BiomeHolder();
        CampaignSaveData.current = new CampaignSaveData();
    }

    private static Merchant NewPair(bool follow = true)
    {
        var merchant = new Merchant { _mule = new Mule() };
        merchant._mover.goalMode = Mover.GoalMode.Position;
        merchant._mover._goalSpeed = 0.75f;
        merchant._mover._moveSpeed = 0.5f;
        if (follow) merchant._mule.Follow(merchant);
        return merchant;
    }

    private static void PairSpeed(Merchant merchant, float merchantSpeed, float muleSpeed, string message)
    {
        Speed(merchantSpeed, merchant.walkSpeed, message + " Merchant walk");
        Speed(muleSpeed, merchant._mule.walkSpeed, message + " Mule walk");
        Speed(merchantSpeed, merchant._mover._goalSpeed, message + " Merchant goal");
        Speed(muleSpeed, merchant._mule._mover._goalSpeed, message + " Mule goal");
    }

    private static void DisablePair(Merchant merchant)
    {
        _merchantDisable(merchant);
        _muleDisable(merchant._mule);
    }

    private static void LiveIsland()
    {
        Reset(1110f);
        var merchant = NewPair();
        var mule = merchant._mule;
        int initialMerchantGoalWrites = merchant._mover.Goal.Writes;
        int initialMuleGoalWrites = mule._mover.Goal.Writes;
        foreach (float setting in new[] { 1f, 3f, 8f })
        {
            ModConfig.MapSizeMultiplier.Value = setting;
            _merchantEnable(merchant);
            _merchantUpdate(merchant);
            PairSpeed(merchant, 0.75f, 0.80f, "existing vanilla island");
        }
        Check(merchant.Walk.Writes == 0 && mule.Walk.Writes == 0, "vanilla island never writes walkSpeed");
        Check(merchant._mover.Goal.Writes == initialMerchantGoalWrites
            && mule._mover.Goal.Writes == initialMuleGoalWrites, "vanilla island never writes goal speed");

        Managers.Inst = null;
        World.GroundCollider = null;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 0.80f, "before world is loaded");
        SetIsland(3000f);
        var logger = KingdomEnhancedPlugin.Instance.LogSource;
        int logCount = logger.InfoCount;
        foreach (float setting in new[] { 8f, 1f, 2f })
        {
            ModConfig.MapSizeMultiplier.Value = setting;
            _merchantUpdate(merchant);
            PairSpeed(merchant, 2.25f, 2.4f, "existing 3x island");
        }
        Check(logger.InfoCount == logCount + 1, "only changed width snapshots log");

        var oldGround = World.GroundCollider;
        SetIsland(2000f);
        Managers.Inst.level.GroundCollider = oldGround;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 0.80f, "different level and world colliders");
        Managers.Inst.level.GroundCollider = World.GroundCollider;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 1.5f, 1.6f, "new island aligned");
        World.GroundCollider = null;
        Managers.Inst.level.GroundCollider = oldGround;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 0.80f, "world collider missing while level collider exists");
        Managers.Inst.level.GroundCollider = null;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 1.5f, 1.6f, "world bounds fallback");
        Managers.Inst.game.currentLevelConfig = null;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 0.80f, "missing level config");
        DisablePair(merchant);
    }

    private static void PairSync()
    {
        Reset();
        var merchant = NewPair(follow: false);
        var mule = merchant._mule;
        var raft = mule._muleRaft;
        var move = mule._mover.Move;
        move.Value = 0.42f;

        mule.Follow(merchant);
        mule.TPMuleOnPositionUpdate(12f);
        _muleFollow(mule);
        Speed(2.4f, mule.walkSpeed, "Follow synchronizes walk immediately");
        Speed(2.4f, mule._mover._goalSpeed, "Follow synchronizes goal immediately");
        Check(ReferenceEquals(mule._mover._goalObject, merchant), "follow goal is preserved");
        Check(ReferenceEquals(raft, mule._muleRaft), "Mule raft is preserved");
        Speed(0.65f, mule.followDistance, "follow distance is preserved");
        Speed(0.65f, mule._mover._goalOffset, "follow offset is preserved");
        Speed(0.42f, move.Value, "active Mule move speed is untouched");
        Speed(12f, mule.X, "teleport position survives Follow patch");
        mule.TPMuleOnPositionUpdate(-4f);
        Speed(-4f, mule.X, "subsequent position sync still teleports");

        _merchantEnable(merchant);
        for (int frame = 0; frame < 20; frame++)
        {
            _merchantUpdate(merchant);
            _merchantEnable(merchant);
            PairSpeed(merchant, 2.25f, 2.4f, "same multiplier and idempotent");
        }
        Check(merchant.Walk.Writes == 1 && mule.Walk.Writes == 1, "steady state does not write again");
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 100; frame++) _merchantUpdate(merchant);
        Check(GC.GetAllocatedBytesForCurrentThread() == before, "steady-state adapter allocates no managed memory in the offline harness");
        Speed(0.80f / 0.75f, mule.walkSpeed / merchant.walkSpeed, "relative speeds preserved");
        Speed(2f, merchant.supplyTimeInHours, "supply timer is unchanged");
        DisablePair(merchant);
    }

    private static void MerchantStates()
    {
        Reset();
        var merchant = NewPair();
        var mover = merchant._mover;
        foreach (var (state, width, expected) in new[] { ("GoToCastle", 3000f, 2.25f), ("GoToSpawner", 4000f, 3f) })
        {
            mover._goalSpeed = merchant.walkSpeed; // The state calls SetGoal with the current walk speed.
            SetIsland(width);
            int moveWrites = mover.Move.Writes;
            _merchantUpdate(merchant);
            Speed(expected, mover._goalSpeed, state + " retargets active goal");
            Check(mover.Move.Writes == moveWrites, state + " does not write active free movement");
        }

        SetIsland(2000f);
        mover.goalMode = Mover.GoalMode.Off;
        mover._moveSpeed = merchant.walkSpeed; // Leave invokes SetSpeed for its fade-out.
        _merchantUpdate(merchant);
        Speed(1.5f, mover._moveSpeed, "Leave fade-out uses scaled free movement");
        ModConfig.Enabled.Value = false;
        _merchantUpdate(merchant);
        Speed(0.75f, mover._moveSpeed, "Leave speed is restored on toggle");
        ModConfig.Enabled.Value = true;

        foreach (string state in new[] { "Halt", "ReadyToDrop", "Stop" })
        {
            mover._moveSpeed = 0f;
            int writes = mover.Move.Writes;
            _merchantUpdate(merchant);
            Speed(0f, mover._moveSpeed, state + " stays still");
            Check(mover.Move.Writes == writes, state + " issues no free-speed write");
            ModConfig.Enabled.Value = false;
            _merchantUpdate(merchant);
            Check(mover.Move.Writes == writes, state + " still untouched on restore");
            ModConfig.Enabled.Value = true;
        }

        merchant._mule._mover.goalMode = Mover.GoalMode.Off;
        merchant._mule._mover._moveSpeed = 0.80f;
        _merchantUpdate(merchant);
        Speed(0.80f, merchant._mule._mover._moveSpeed, "Leave exception does not apply to Mule");
        Speed(2f, merchant.supplyTimeInHours, "supply timer is unchanged");
        DisablePair(merchant);
    }

    private static void ExternalWrites()
    {
        Reset();
        var merchant = NewPair();
        _merchantUpdate(merchant);
        merchant.walkSpeed = 0.95f;
        merchant._mover._goalSpeed = 1.31f;
        merchant._mule.walkSpeed = 0.90f;
        _merchantUpdate(merchant);
        Speed(2.85f, merchant.walkSpeed, "externally changed walk speed becomes the new baseline");
        Speed(1.31f, merchant._mover._goalSpeed, "foreign goal speed is preserved");
        Speed(2.7f, merchant._mule.walkSpeed, "Mule adopts third-party walk baseline");
        Speed(2.7f, merchant._mule._mover._goalSpeed, "still-owned Mule goal follows new baseline");

        merchant._mover._goalSpeed = 0.95f;
        _merchantUpdate(merchant);
        Speed(2.85f, merchant._mover._goalSpeed, "native original goal is synchronized even with no walk write");
        merchant.walkSpeed = 1.10f;
        merchant._mover._goalSpeed = 1.34f;
        ModConfig.Enabled.Value = false;
        _merchantUpdate(merchant);
        Speed(1.10f, merchant.walkSpeed, "foreign walk value wins on restore");
        Speed(1.34f, merchant._mover._goalSpeed, "foreign goal value wins on restore");
        Speed(0.90f, merchant._mule.walkSpeed, "Mule restores its new baseline");
        Speed(0.90f, merchant._mule._mover._goalSpeed, "Mule restores its goal to the new baseline");
        DisablePair(merchant);
    }

    private static void Lifecycle()
    {
        Reset();
        var merchant = NewPair();
        _merchantEnable(merchant);
        PairSpeed(merchant, 2.25f, 2.4f, "enabled");
        ModConfig.Enabled.Value = false;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 0.80f, "disabled");
        int writes = merchant.Walk.Writes + merchant._mule.Walk.Writes;
        _merchantUpdate(merchant);
        Check(writes == merchant.Walk.Writes + merchant._mule.Walk.Writes, "no writes after release");
        ModConfig.Enabled.Value = true;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 2.25f, 2.4f, "re-enabled without compounding");
        DisablePair(merchant);
        PairSpeed(merchant, 0.75f, 0.80f, "OnDisable restores both objects");
        _merchantEnable(merchant);
        PairSpeed(merchant, 2.25f, 2.4f, "pooled re-enable");

        var replacement = NewPair();
        replacement.Pointer = merchant.Pointer;
        replacement._mule.Pointer = merchant._mule.Pointer;
        replacement.walkSpeed = 0.9f;
        replacement._mover._goalSpeed = 0.9f;
        _merchantEnable(replacement);
        Speed(2.7f, replacement.walkSpeed, "same pointer and distinct instance IDs keep separate ownership");
        DisablePair(replacement);
        Speed(0.9f, replacement.walkSpeed, "replacement restores its own baseline");
        PairSpeed(merchant, 2.25f, 2.4f, "replacement cleanup keeps the first claim");

        merchant.Destroyed = true;
        var logger = KingdomEnhancedPlugin.Instance.LogSource;
        int warnings = logger.WarningCount;
        _merchantDestroy(merchant);
        _muleDisable(merchant._mule);
        Check(logger.WarningCount == warnings, "destroy skips native speed fields");
    }

    private static void WriteFailures()
    {
        Reset();
        var merchant = NewPair();
        var logger = KingdomEnhancedPlugin.Instance.LogSource;
        int warnings = logger.WarningCount;

        merchant._mover.Goal.FailuresAfterWrite = 1;
        _merchantEnable(merchant);
        Speed(0.75f, merchant.walkSpeed, "failed initial boost rolls back walk");
        Speed(0.75f, merchant._mover._goalSpeed, "setter that throws after mutating is rolled back");
        Speed(2.4f, merchant._mule.walkSpeed, "Merchant failure does not block Mule sync");
        _merchantUpdate(merchant);
        PairSpeed(merchant, 2.25f, 2.4f, "initial boost retries without compounding");

        ModConfig.Enabled.Value = false;
        merchant._mover.Goal.FailuresBeforeWrite = 1;
        merchant._mule._mover.Goal.FailuresBeforeWrite = 1;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 2.25f, 2.4f, "failed restore rolls back walk and keeps the claim");
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 0.80f, "next frame restores both");
        Check(logger.WarningCount == warnings + 2, "repeat failures are deduplicated by actor kind");

        ModConfig.Enabled.Value = true;
        merchant.Walk.FailuresAfterWrite = 1;
        merchant.Walk.FailBeforeWriteNumber = merchant.Walk.Writes + 2;
        _merchantUpdate(merchant);
        Speed(2.25f, merchant.walkSpeed, "an interrupted rollback leaves the attempted value pending");
        ModConfig.Enabled.Value = false;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 0.80f, "next frame resolves interrupted rollback");
        DisablePair(merchant);
    }

    private static void ClaimCapacity()
    {
        Reset();
        var population = Enumerable.Range(0, 16).Select(_ => NewPair()).ToArray();
        foreach (var merchant in population) _merchantEnable(merchant);
        PairSpeed(population[15], 2.25f, 2.4f, "claims at capacity");

        var overflow = NewPair();
        _merchantEnable(overflow);
        PairSpeed(overflow, 0.75f, 0.80f, "full tables preserve live claims");
        population[0].Destroyed = true;
        population[0]._mule.Destroyed = true;
        _merchantUpdate(overflow);
        PairSpeed(overflow, 2.25f, 2.4f, "stale keys reclaimed on overflow");
        population[1].Destroyed = true;
        _merchantDestroy(population[1]);
        var afterDestroy = NewPair();
        _merchantEnable(afterDestroy);
        Speed(2.25f, afterDestroy.walkSpeed, "OnDestroy releases a Merchant tracking slot");
        Speed(0.80f, afterDestroy._mule.walkSpeed, "live Mule remains tracked until its own cleanup");
        foreach (var merchant in population.Skip(1)) DisablePair(merchant);
        DisablePair(overflow);
        DisablePair(afterDestroy);
    }

    private static void Authority()
    {
        Reset(3600f);
        BiomeHolder.Inst.difficultyLevels[CampaignSaveData.current.difficultyLevel] =
            new DifficultyData { levelSizeAddition = 200 };
        var merchant = NewPair();
        _merchantUpdate(merchant);
        PairSpeed(merchant, 2.25f, 2.4f, "single player or host uses real difficulty baseline");

        foreach (var (hasAuth, isClient) in new[] { (true, true), (false, true), (false, false) })
        {
            NetworkBigBoss.HasWorldAuth = hasAuth;
            ProgramDirector.IsClient = isClient;
            _merchantUpdate(merchant);
            PairSpeed(merchant, 0.75f, 2.4f, $"authority={hasAuth}, client={isClient}");
        }

        ProgramDirector.IsClient = true;
        CampaignSaveData.current = null;
        SetIsland(1000f);
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 0.80f, "client vanilla island");
        SetIsland(3000f);
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 2.4f, "client missing campaign falls back to zero difficulty bonus");
        CampaignSaveData.current = new CampaignSaveData();
        BiomeHolder.Inst.ThrowOnRead = true;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 2.4f, "unavailable difficulty table is isolated");
        ModConfig.Enabled.Value = false;
        _merchantUpdate(merchant);
        PairSpeed(merchant, 0.75f, 0.80f, "client Mule restores on toggle");
        DisablePair(merchant);
    }

    private const float FixedStep = 0.02f;
    private const float Gravity = 15f;
    private const float Friction = 0.4f;
    private const float RubberBandDist = 0.75f;
    private const float PositionEpsilon = 0.0625f;

    private struct BrakingBody(float x)
    {
        internal float X = x;
        internal float Velocity;
        internal bool MovingToGoal;
        internal int Reversals;
        private int _lastDirection = 0;

        internal void Tick(float distance, float goalSpeed, bool goalActive, float freeSpeed = 0f)
        {
            MovingToGoal = goalActive && Math.Abs(distance) > PositionEpsilon;
            float desired = MovingToGoal
                ? Math.Sign(distance) * goalSpeed * (0.4f + 0.6f * Math.Min(1f, Math.Abs(distance) / RubberBandDist))
                : freeSpeed;
            // Model the dynamic Mover's velocity drive and passive friction while slowing.
            if (HasSpeedChangedDynamic(Velocity, desired))
                Velocity = desired;
            else
                Velocity = Math.Sign(Velocity) * Math.Max(0f, Math.Abs(Velocity) - Gravity * Friction * FixedStep);

            int direction = Math.Sign(Velocity);
            if (direction != 0)
            {
                if (_lastDirection != 0 && direction != _lastDirection) Reversals++;
                _lastDirection = direction;
            }
            X += Velocity * FixedStep;
        }
    }

    private static bool HasSpeedChangedDynamic(float velocity, float desired)
        => desired != 0f && (Math.Sign(velocity) != Math.Sign(desired) || Math.Abs(desired) > Math.Abs(velocity));

    private static void Braking()
    {
        Reset(8000f);
        var merchant = NewPair();
        _merchantUpdate(merchant);
        PairSpeed(merchant, 3.0f, 3.2f, "simulation uses production cap");

        const float destination = 15f;
        var merchantBody = new BrakingBody(0f);
        var muleBody = new BrakingBody(-0.65f);
        int merchantStopped = -1;
        int muleSettled = -1;
        for (int step = 0; step < 1000; step++)
        {
            merchantBody.Tick(destination - merchantBody.X, merchant._mover._goalSpeed, merchantStopped < 0);
            if (!merchantBody.MovingToGoal && merchantStopped < 0) merchantStopped = step;

            float separation = merchantBody.X - muleBody.X;
            float followError = Math.Sign(separation) * Math.Max(0f, Math.Abs(separation) - merchant._mule.followDistance);
            muleBody.Tick(followError, merchant._mule._mover._goalSpeed, true);
            if (merchantStopped >= 0 && muleSettled < 0 && Math.Abs(separation) <= 1f)
                muleSettled = step;
        }

        Check(merchantStopped > 0 && !merchantBody.MovingToGoal, "Merchant triggers native arrival condition");
        Check(Math.Abs(merchantBody.X - destination) < 0.2f, "Merchant final stop is within 0.2 units");
        Check(Math.Abs(muleBody.X - merchantBody.X) <= 1f, "Mule final stop is within 1 unit");
        Check(muleSettled >= merchantStopped && (muleSettled - merchantStopped) * FixedStep < 5f,
            "Mule settles within the native 5-second wait");
        Check(muleBody.Reversals <= 1 && muleBody.Velocity == 0f, "Mule has no sustained oscillation");

        var halted = new BrakingBody(0f) { Velocity = merchant._mover._goalSpeed };
        merchant._mover.goalMode = Mover.GoalMode.Off;
        merchant._mover._moveSpeed = 0f;
        _merchantUpdate(merchant);
        for (int step = 0; step < 100; step++)
            halted.Tick(0f, 0f, false, merchant._mover._moveSpeed);
        Check(halted.Velocity == 0f && halted.X > 0f && halted.X < 1f && halted.X < 2.0f,
            "Halt coasts less than 1 unit and stays within the 2-unit player spot range");
        DisablePair(merchant);
    }
}
