using System;
using System.Collections.Generic;
using System.Linq;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.ToolAssignmentPolicy;

internal static class Program
{
    private static readonly string[] ExcludedTags =
    {
        "Currency", "HermitBaker", "HermitBallista", "HermitFire", "HermitHorn",
        "HermitHorsekeeper", "HermitKnight", "HermitDemolisher", "Persephone", "Dog"
    };

    private static readonly DangerWalls IntactOuterWalls = new(
        LeftIntactX: -324.5f, RightIntactX: 165.8f, LeftBorderX: -324.5f, RightBorderX: 165.8f);

    private static readonly DangerWalls CompactOuterWalls = new(
        LeftIntactX: -30f, RightIntactX: 30f, LeftBorderX: -30f, RightBorderX: 30f);

    private static int Main()
    {
        Action[] tests =
        {
            Filtering, FullyExcluded, AllOutOfRange, AllScoresRejected, SingleTool,
            NonLocalAndUnorderedRanges, FloatBoundaries, InvalidSnapshots, PopulationBoundary,
            DenseWallAssignment, OneCarrierCompetingTools, ThreeCarriersFourTools, CompetingTools,
            RandomizedFullMatrix, NearestCarrierPrunes, DangerIntervals, WallBoundedEnemyScan,
            WallClampRequiresValidLimits, BrokenOuterWallWithIntactInnerWall, WallClampPreservesNearbyScans,
            FiniteScoringFormula, NonFiniteScoreFallback, PigeonholeTopK, OutsideWallsCutoff,
            NightWallSafetyThresholdRetention, EgyptCarrierPrefilter, IncompatibleCarrierKinds,
            CarrierTagCompatibility, UnknownCarrierKind, MixedCarrierKinds
        };
        foreach (Action test in tests)
        {
            test();
            Console.WriteLine("PASS " + test.Method.Name);
        }
        Console.WriteLine($"{tests.Length} passed, 0 failed");
        return 0;
    }

    private static void Filtering()
    {
        foreach (string tag in ExcludedTags)
            Check(IsExcluded(false, tag), $"excluded {tag}");
        foreach (string tag in new[] { "Hammer", "Bow", "PapyrusScroll", "currency", "Untagged" })
        {
            Check(!IsExcluded(false, tag), $"candidate {tag}");
            Check(IsExcluded(true, tag), $"fake {tag}");
        }
        Check(IsGlobalRange("PapyrusScroll") && !IsGlobalRange("Bow"), "global tag");
    }

    private static void FullyExcluded()
    {
        var fixture = new Fixture(Residents(), ExcludedTags.Select(tag => new Drop(tag, null))
            .Append(new Drop("Hammer", null, Fake: true)).ToArray());
        var result = fixture.Apply();
        Check(result.CandidateCount == 0 && result.EligibleCount == 0, "all excluded");
        Check(fixture.DropReads == 11 && fixture.DangerReads == 0 && fixture.CarrierReads == 0
            && result.CanPickupCalls == 0 && result.FallbackScoreCalls == 0
            && fixture.SolverCalls == 0, "no danger, carrier or solver work");
        Check(fixture.Targets.All(target => target == -1), "all existing targets cleared");

        var empty = new Fixture(Residents(), Array.Empty<Drop>());
        Check(empty.Apply().EligibleCount == 0 && empty.DangerReads == 0 && empty.CarrierReads == 0
            && empty.Targets.All(target => target == -1), "empty list clears existing targets");
    }

    private static void AllOutOfRange()
    {
        var fixture = new Fixture(Residents(), new[] { new Drop("Hammer", -10) });
        CheckCleared(fixture, 0);
    }

    private static void AllScoresRejected()
    {
        var carriers = Residents();
        carriers[2] = new Carrier(2, 2, 10000);
        var fixture = new Fixture(carriers, new[] { new Drop("Hammer", 2) })
        {
            CanPickup = (c, _) => c == 2
        };
        CheckCleared(fixture, 5);
        Check(fixture.TargetingReads.SequenceEqual(new[] { (2, 0) }), "target queried only after pickup succeeds");
    }

    private static void CheckCleared(Fixture fixture, int canPickupCalls)
    {
        var result = fixture.Apply();
        Check(result.CandidateCount == 1 && result.EligibleCount == 0, "zero eligible");
        Check(fixture.DangerReads == 1 && fixture.CarrierReads == 32 && fixture.PickupReads.Count == canPickupCalls
            && result.CanPickupCalls == canPickupCalls && result.FallbackScoreCalls == 0
            && fixture.SolverCalls == 0, "zero eligible work");
        Check(fixture.Targets.All(target => target == -1), "zero eligible clears existing targets");
    }

    private static void SingleTool()
    {
        Carrier?[] carriers = Residents();
        carriers[3] = new Carrier(8, 2);
        carriers[5] = new Carrier(4, 2);
        var fixture = new Fixture(carriers, new[] { new Drop("Currency", null), new Drop("Bow", 6), new Drop("Bow", 1000) })
        {
            CanPickup = (c, _) => c is 3 or 5
        };
        var result = fixture.Apply();
        Check(result.EligibleCount == 1 && fixture.SolverCalls == 0, "single tool bypasses solver");
        Check(fixture.PickupReads.FindIndex(pair => pair.Carrier == 5)
            < fixture.PickupReads.FindIndex(pair => pair.Carrier == 3), "tie sees larger index first");
        Check(fixture.Targets[3] == 1 && fixture.Targets.Count(target => target != -1) == 1,
            "minimum wins, ties prefer lowest registration index");
        fixture.CheckAgainstFullMatrix();

        carriers = Enumerable.Repeat<Carrier?>(new Carrier(100, 0), 32).ToArray();
        carriers[9] = new Carrier(0, 10);
        carriers[4] = new Carrier(5, 10);
        var fartherTie = new Fixture(carriers, new[] { new Drop("Bow", 0) })
        {
            IsTargeting = (c, _) => c == 4
        };
        fartherTie.Apply();
        Check(fartherTie.PickupReads.SequenceEqual(new[] { (9, 0), (4, 0) }) && fartherTie.Targets[4] == 0,
            "a farther carrier whose floor ties the best score can win the registration tie break");
    }

    private static void NonLocalAndUnorderedRanges()
    {
        Carrier?[] carriers = Residents();
        carriers[0] = new Carrier(float.NaN, -1);
        carriers[1] = new Carrier(5000, float.NaN, float.NaN);
        carriers[2] = new Carrier(5000, float.PositiveInfinity);
        carriers[3] = new Carrier(5000, float.NegativeInfinity);
        carriers[4] = new Carrier(float.PositiveInfinity, 0);
        carriers[5] = new Carrier(float.NegativeInfinity, 0);
        var fixture = new Fixture(carriers, new[]
        {
            new Drop("PapyrusScroll", 31), new Drop("Bow", float.NaN),
            new Drop("Bow", 50000), new Drop("Bow", float.PositiveInfinity),
            new Drop("Bow", float.NegativeInfinity)
        })
        {
            CanPickup = (c, d) => c == Winner(d),
            NativeScore = (c, d) => c == Winner(d) ? 0 : int.MaxValue
        };
        fixture.Apply();
        fixture.CheckScorePairs();
        fixture.CheckAgainstFullMatrix();
        Check(fixture.Targets[31] == 0 && fixture.Targets[30] == 1
            && fixture.Targets[1] == 2 && fixture.Targets[4] == 3 && fixture.Targets[5] == 4,
            "global, NaN and infinity assignments");

        static int Winner(int drop) => drop switch { 0 => 31, 1 => 30, 2 => 1, 3 => 4, _ => 5 };
    }

    private static void FloatBoundaries()
    {
        Carrier?[] carriers = Residents();
        // A negative penalty keeps the distant finite pair below the score cutoff.
        carriers[0] = new Carrier(-1, 16777216, -335544320);
        carriers[1] = new Carrier(-2, 16777216, -335544320);
        carriers[2] = new Carrier(0, 0);
        carriers[3] = new Carrier(float.Epsilon, -0f);
        carriers[4] = new Carrier(-float.MaxValue, float.MaxValue);
        carriers[5] = new Carrier(16777217, -1);
        var fixture = new Fixture(carriers, new[]
        {
            new Drop("Hammer", 16777216), new Drop("Bow", float.MaxValue), new Drop("Bow", -0f)
        }) { CanPickup = (_, _) => false };
        fixture.Apply();
        Check(fixture.PickupReads.Contains((0, 0)) && !fixture.PickupReads.Contains((1, 0)),
            "rounded subtraction and inclusive distance boundary");
        Check(fixture.PickupReads.Contains((2, 2)) && !fixture.PickupReads.Contains((3, 2)),
            "signed zero and subnormal boundary");
        Check(!fixture.ScoreReads.Contains((4, 1)) && !fixture.PickupReads.Contains((4, 1)),
            "finite local range rejects an overflowing distance before scoring");
    }

    private static void InvalidSnapshots()
    {
        var badTool = new Fixture(Residents(), new[] { new Drop("Hammer", null) });
        Check(!badTool.TryApply(out _) && badTool.DangerReads == 0 && badTool.CarrierReads == 0, "missing candidate transform");
        var badDangers = new Fixture(Residents(), new[] { new Drop("Hammer", 0) }) { DangersValid = false };
        Check(!badDangers.TryApply(out _) && badDangers.DangerReads == 1 && badDangers.CarrierReads == 0,
            "invalid dangers fail before carrier snapshot");
        Carrier?[] carriers = Residents();
        carriers[^1] = null;
        var badCarrier = new Fixture(carriers, new[] { new Drop("Hammer", 0) });
        Check(!badCarrier.TryApply(out _) && badCarrier.PickupReads.Count == 0 && badCarrier.ScoreReads.Count == 0
            && badCarrier.SolverCalls == 0, "missing carrier transform fails before scoring");
        Check(badTool.Targets.Concat(badDangers.Targets).Concat(badCarrier.Targets).All(target => target == 999),
            "failed snapshots leave targets untouched");
    }

    private static void PopulationBoundary()
    {
        Check(MinimumCarrierCount == 1 && !ShouldReplace(0) && ShouldReplace(1), "threshold 1");
        var empty = new Fixture(Residents(0), new[] { new Drop("Bow", 0) });
        Check(!empty.TryApply(out _) && empty.DropReads == 0 && empty.DangerReads == 0 && empty.CarrierReads == 0,
            "zero residents keep the native fast path");
        foreach (int count in new[] { 1, 3, 31, 32 })
        {
            var fixture = new Fixture(Residents(count), new[] { new Drop("Bow", 0) });
            Check(ShouldReplace(count) && fixture.Apply().EligibleCount == 1 && fixture.Targets[0] == 0,
                $"{count} residents use replacement");
            fixture.CheckAgainstFullMatrix();
        }
    }

    private static void DenseWallAssignment()
    {
        var carriers = Enumerable.Range(0, 32).Select(i => (Carrier?)new Carrier(12f + i * 0.25f, 50f)).ToArray();
        var fixture = new Fixture(carriers, Enumerable.Repeat(new Drop("Hammer", -12f), 33).ToArray())
        {
            Walls = CompactOuterWalls,
            EnemyXs = new[] { -32f },
            CanPickup = (carrier, drop) => carrier == drop || (carrier == 0 && drop == 32),
            IsTargeting = (carrier, drop) => carrier == drop
        };
        var result = fixture.Apply();
        Check(result.CandidateCount == 33 && result.EligibleCount == 33 && result.FallbackScoreCalls == 0
            && fixture.SolverCalls == 1 && fixture.SolverDimensions == (32, 33), "dense wall assignment uses carrier rows");
        Check(fixture.Targets.SequenceEqual(Enumerable.Range(0, 32)), "all 32 carriers get their preferred hammer");
        fixture.CheckAgainstFullMatrix();
    }

    private static void OneCarrierCompetingTools()
    {
        var carriers = new Carrier?[] { new Carrier(12f, 32f) };
        foreach (var (firstX, secondX, eligible, winner) in new[]
        {
            (-50f, -12f, 1, 1),
            (-16f, -12f, 2, 1),
            (-12f, -12f, 2, 0)
        })
        {
            var fixture = new Fixture(carriers, new[] { new Drop("Sword", firstX), new Drop("Hammer", secondX) })
            {
                Walls = CompactOuterWalls,
                EnemyXs = new[] { -32f }
            };
            var result = fixture.Apply();
            Check(result.CandidateCount == 2 && result.EligibleCount == eligible && result.FallbackScoreCalls == 0
                && fixture.SolverCalls == 0 && fixture.Targets[0] == winner,
                $"one carrier at 12, tools at {firstX} and {secondX}, expected target {winner}");
            fixture.CheckAgainstFullMatrix();
        }
    }

    private static void ThreeCarriersFourTools()
    {
        var carriers = new Carrier?[] { new Carrier(12f, 32f), new Carrier(14f, 32f), new Carrier(16f, 32f) };
        foreach (bool fourthInRange in new[] { false, true })
        {
            var fixture = new Fixture(carriers, new[]
            {
                new Drop("Sword", -12f), new Drop("Hammer", -13f), new Drop("Bow", -14f),
                new Drop("Hammer", fourthInRange ? -15f : -50f)
            })
            {
                Walls = CompactOuterWalls,
                EnemyXs = new[] { -32f },
                CanPickup = (c, d) => (c, d) is (0, 0) or (1, 0) or (0, 1) or (2, 2) or (2, 3)
            };
            var result = fixture.Apply();
            int eligible = fourthInRange ? 4 : 3;
            Check(result.CandidateCount == 4 && result.EligibleCount == eligible && result.FallbackScoreCalls == 0
                && fixture.SolverCalls == 1 && fixture.SolverDimensions == (3, eligible),
                $"three carriers with {eligible} eligible tools");
            Check(fixture.Targets.SequenceEqual(new[] { 1, 0, 2 }), "joint optimum leaves tool 0 for carrier 1");
            fixture.CheckAgainstFullMatrix(exactTargets: false);
        }
    }

    private static void CompetingTools()
    {
        var fixture = new Fixture(Residents(), new[]
        {
            new Drop("Hammer", 0), new Drop("Currency", null), new Drop("Bow", 0),
            new Drop("Bow", null, Fake: true), new Drop("Bow", 0)
        })
        {
            CanPickup = (c, d) => (c, d) is (0, 0) or (1, 0) or (0, 2) or (2, 2)
        };
        var result = fixture.Apply();
        Check(result.CandidateCount == 3 && result.EligibleCount == 2 && fixture.SolverCalls == 1,
            "competing tools use compact rows");
        Check(fixture.Targets[0] == 2 && fixture.Targets[1] == 0, "solver minimizes joint cost");
        fixture.CheckAgainstFullMatrix();

        var carriers = Residents();
        carriers[1] = carriers[0];
        Drop[] ties = { new("Bow", 0), new("Hammer", 0) };
        var tied = new Fixture(carriers, ties) { CanPickup = (c, _) => c < 2 };
        tied.Apply();
        tied.CheckAgainstFullMatrix();

        var shared = new Fixture(carriers, ties) { CanPickup = (c, _) => c == 0 };
        shared.Apply();
        shared.CheckAgainstFullMatrix(exactTargets: false);

        var overThreshold = new Fixture(carriers, ties)
        {
            EnemyXs = new[] { float.NaN },
            NativeScore = (c, d) => (c, d) switch
            {
                (0, 0) => 0, (0, 1) or (1, 0) => 9999, (1, 1) => 10000, _ => int.MaxValue
            }
        };
        overThreshold.Apply();
        Check(overThreshold.Targets[0] == 0 && overThreshold.Targets[1] == -1
            && overThreshold.CheckAgainstFullMatrix() == 0, "finite over-threshold score retains native joint-cost choice");
    }

    private static void RandomizedFullMatrix()
    {
        var random = new Random(360);
        for (int run = 0; run < 120; run++)
        {
            const int carrierCount = 32;
            int toolCount = new[] { 2, 8, 9, 19, carrierCount }[run % 5];
            var carriers = new Carrier?[carrierCount];
            var drops = new Drop[toolCount + run % 6];
            var pickup = new bool[carrierCount, drops.Length];
            var targeting = new bool[carrierCount, drops.Length];
            int[] order = Enumerable.Range(0, carrierCount).OrderBy(_ => random.Next()).ToArray();
            for (int c = 0; c < carrierCount; c++)
                carriers[c] = new Carrier(
                    random.Next(-80, 81) / 2f, random.Next(0, 80), random.Next(-60, 160), random.Next(4) == 0);
            if (run % 2 == 1)
                carriers[order[1]] = carriers[order[0]];
            for (int d = 0; d < drops.Length; d++)
            {
                for (int c = 0; c < carrierCount; c++)
                {
                    pickup[c, d] = random.Next(4) != 0;
                    targeting[c, d] = random.Next(7) == 0;
                }
                if (d >= toolCount)
                {
                    drops[d] = d % 2 == 0 || toolCount == carrierCount
                        ? new Drop("Dog", null)
                        : new Drop("Hammer", 1000);
                    continue;
                }
                drops[d] = new Drop(d % 7 == 0 ? "PapyrusScroll" : "Hammer", carriers[order[d]].Value.X);
                pickup[order[d], d] = true;
            }
            var fixture = new Fixture(carriers, drops)
            {
                CanPickup = (c, d) => pickup[c, d],
                IsTargeting = (c, d) => targeting[c, d],
                KingdomSafe = run % 3 == 0,
                IsWithinWalls = x => MathF.Abs(x) <= 15f
            };
            var result = fixture.Apply();
            Check(result.EligibleCount == toolCount && fixture.SolverCalls == 1, "rectangular or square eligible matrix");
            Check(result.FallbackScoreCalls == 0, "finite randomized cases use managed scoring");
            fixture.CheckAgainstFullMatrix(exactTargets: false);
        }

        RandomizedDenseWallMatrix(random);
    }

    private static void RandomizedDenseWallMatrix(Random random)
    {
        bool sawCarrierRows = false;
        for (int run = 0; run < 120; run++)
        {
            int carrierCount = 1 + run % 6;
            int toolCount = carrierCount + random.Next(1, 5);
            var carriers = new Carrier?[carrierCount];
            var drops = new Drop[toolCount];
            var pickup = new bool[carrierCount, toolCount];
            for (int c = 0; c < carrierCount; c++)
            {
                carriers[c] = new Carrier(random.Next(-20, 21), random.Next(4, 71), random.Next(-60, 160));
                for (int d = 0; d < toolCount; d++)
                    pickup[c, d] = random.Next(4) != 0;
            }
            for (int d = 0; d < toolCount; d++)
                drops[d] = new Drop("Hammer", random.Next(-30, 31));

            float leftBorder = random.Next(-40, -24);
            float rightBorder = random.Next(25, 41);
            var fixture = new Fixture(carriers, drops)
            {
                Walls = new DangerWalls(random.Next(3) == 0 ? null : leftBorder,
                    random.Next(3) == 0 ? null : rightBorder, leftBorder, rightBorder),
                EnemyXs = new[] { leftBorder - random.Next(1, 9), rightBorder + random.Next(1, 9), random.Next(-55, 56) },
                CanPickup = (c, d) => pickup[c, d]
            };
            var result = fixture.Apply();
            Check(result.CandidateCount == toolCount && result.FallbackScoreCalls == 0,
                "dense randomized wall cases use managed scoring");
            if (carrierCount > 1 && result.EligibleCount > carrierCount)
            {
                Check(fixture.SolverDimensions == (carrierCount, result.EligibleCount), "dense solver uses carrier rows");
                sawCarrierRows = true;
            }
            fixture.CheckAgainstFullMatrix(exactTargets: false);
        }
        Check(sawCarrierRows, "dense randomized wall cases exercise carrier rows");
    }

    private static void NearestCarrierPrunes()
    {
        var carriers = Enumerable.Range(0, 32).Select(i => (Carrier?)new Carrier(i * 10f, 500f)).ToArray();
        var fixture = new Fixture(carriers, new[] { new Drop("Bow", 0) });
        var result = fixture.Apply();
        Check(result.CanPickupCalls == 1 && result.FallbackScoreCalls == 0 && fixture.Targets[0] == 0,
            "the nearest resident with zero cost makes all farther residents unnecessary");
    }

    private static void DangerIntervals()
    {
        foreach (float dir in new[] { -1f, 1f })
        {
            float start = dir * 3f;
            float drop = dir * 13f;
            var carriers = Enumerable.Repeat<Carrier?>(new Carrier(1000f, 0f), 32).ToArray();
            carriers[0] = new Carrier(start, 10f);
            for (int axis = 0; axis < 3; axis++)
            {
                float reach = axis == 0 ? 15f : 5f;
                CheckDanger(start - dir * 0.01f, blocked: false);
                CheckDanger(start, blocked: true);
                CheckDanger(drop, blocked: true);
                CheckDanger(drop + dir * reach, blocked: true);
                CheckDanger(drop + dir * (reach + 0.01f), blocked: false);
                CheckDanger(float.NaN, blocked: false);

                void CheckDanger(float x, bool blocked)
                {
                    var fixture = new Fixture(carriers, new[] { new Drop("Bow", drop) })
                    {
                        NativeScore = (c, _) => c == 0 ? 9 : int.MaxValue
                    };
                    // Mixed order and infinities exercise the sorted finite-endpoint query.
                    float[] positions = { float.PositiveInfinity, x, float.NegativeInfinity };
                    if (axis == 0)
                        fixture.EnemyXs = positions;
                    else if (axis == 1)
                        fixture.PortalXs = positions;
                    else
                        fixture.SpawnerXs = positions;

                    var result = fixture.Apply();
                    bool fallback = float.IsNaN(x);
                    Check(result.FallbackScoreCalls == (fallback ? 1 : 0) && result.DangerCount == 3
                        && result.CanPickupCalls == (blocked || fallback ? 0 : 1)
                        && fixture.Targets[0] == (blocked ? -1 : 0), $"danger axis {axis}, direction {dir}, x {x}");
                    fixture.CheckAgainstFullMatrix();
                }
            }
        }
        Check(new DangerAxis(new[] { 2f, float.NaN }).HasAnyInRange(0f, 1f), "NaN axis matches every finite interval");
    }

    private static void WallBoundedEnemyScan()
    {
        var cases = new (float Carrier, float Drop, float Enemy, bool Blocked)[]
        {
            (168f, -214.3f, -350f, false),
            (168f, -214.3f, -600f, false),
            (168f, -214.3f, -250f, true),
            (168f, -214.3f, -324.5f, true),
            (168f, -214.3f, 167f, true), // Enemy is beside the carrier, beyond the carrier's own wall.
            (-326.7f, 55.6f, 190f, false),
            (-326.7f, 55.6f, 440f, false),
            (-326.7f, 55.6f, 100f, true)
        };
        foreach (int count in new[] { 3, 32 })
        foreach (bool kingdomSafe in new[] { true, false })
        foreach (var (carrierX, dropX, enemyX, blocked) in cases)
        {
            var fixture = WallFixture(IntactOuterWalls, carrierX, dropX, count, kingdomSafe);
            fixture.EnemyXs = new[] { enemyX };
            CheckDangerAssignment(fixture, blocked,
                $"{count} residents, kingdomSafe={kingdomSafe}, carrier={carrierX}, sword={dropX}, enemy={enemyX}");
        }
    }

    private static void WallClampRequiresValidLimits()
    {
        CheckBlocked(IntactOuterWalls with { LeftIntactX = null }, 168f, -214.3f, -350f, "broken outer wall");
        CheckBlocked(new DangerWalls(LeftBorderX: -6f, RightBorderX: 6f), 360f, -2f, -350f, "campfire borders with no walls");
        CheckBlocked(IntactOuterWalls with { LeftIntactX = -100f }, 168f, -200f, -350f, "sword beyond intact inner wall");
        CheckBlocked(IntactOuterWalls, 0f, -350f, -380f, "sword beyond ordinary border and intact wall");
        CheckBlocked(IntactOuterWalls with { LeftIntactX = -400f }, 0f, -350f, -450f, "sword beyond ordinary border");
        CheckBlocked(IntactOuterWalls with { LeftIntactX = -330f }, 0f, -324.5f, -350f, "sword on ordinary border");
        CheckBlocked(IntactOuterWalls with { RightBorderX = float.NaN }, 168f, -214.3f, -350f, "unordered border");
        CheckBlocked(IntactOuterWalls with { LeftIntactX = float.NegativeInfinity }, 168f, -214.3f, -350f,
            "nonfinite wall");

        var shortScan = WallFixture(IntactOuterWalls, -170f, -214.3f);
        shortScan.EnemyXs = new[] { -300f };
        CheckDangerAssignment(shortScan, blocked: false, "wall beyond the original scan does not extend it");

        static void CheckBlocked(DangerWalls walls, float carrierX, float dropX, float enemyX, string description)
        {
            var fixture = WallFixture(walls, carrierX, dropX);
            fixture.EnemyXs = new[] { enemyX };
            CheckDangerAssignment(fixture, blocked: true, description);
        }
    }

    private static void BrokenOuterWallWithIntactInnerWall()
    {
        foreach (float dir in new[] { -1f, 1f })
        {
            // The intact inner wall at dir * 20 is absent from the outer-wall snapshot.
            var walls = dir < 0f
                ? CompactOuterWalls with { LeftIntactX = null }
                : CompactOuterWalls with { RightIntactX = null };
            var fixture = WallFixture(walls, -dir * 12f, dir * 12f);
            fixture.EnemyXs = new[] { dir * 25f };
            CheckDangerAssignment(fixture, blocked: true,
                $"enemy between the broken outer wall and intact inner wall, direction {dir}");
        }
    }

    private static void WallClampPreservesNearbyScans()
    {
        const float nearbyX = -326f;
        var fixture = WallFixture(IntactOuterWalls, 168f, -322f);
        fixture.EnemyXs = new[] { nearbyX };
        CheckDangerAssignment(fixture, blocked: false, "enemy beyond the wall");

        fixture.PortalXs = new[] { nearbyX };
        CheckDangerAssignment(fixture, blocked: true, "portal beyond the wall within the original nearby interval");

        fixture.PortalXs = Array.Empty<float>();
        fixture.SpawnerXs = new[] { nearbyX };
        CheckDangerAssignment(fixture, blocked: true, "spawner beyond the wall within the original nearby interval");
    }

    private static Fixture WallFixture(DangerWalls walls, float carrierX, float dropX, int count = 3, bool kingdomSafe = true)
    {
        var carriers = Enumerable.Repeat<Carrier?>(new Carrier(1000f, 0f), count).ToArray();
        carriers[0] = new Carrier(carrierX, 500f);
        return new Fixture(carriers, new[] { new Drop("Sword", dropX) })
        {
            Walls = walls,
            KingdomSafe = kingdomSafe,
            IsWithinWalls = x => x > (walls.LeftBorderX ?? float.NegativeInfinity)
                && x < (walls.RightBorderX ?? float.PositiveInfinity)
        };
    }

    private static void CheckDangerAssignment(Fixture fixture, bool blocked, string description)
    {
        int expected = blocked ? 0 : 1;
        var result = fixture.Apply();
        Check(result.EligibleCount == expected && result.CanPickupCalls == expected && result.FallbackScoreCalls == 0
            && fixture.Targets[0] == (blocked ? -1 : 0), description);
        fixture.CheckAgainstFullMatrix();
    }

    private static void FiniteScoringFormula()
    {
        CheckScore(5.125f, 91.75f, targeting: false, safe: true, inside: false, exempt: false, expected: 194);
        CheckScore(5.125f, 91.75f, targeting: false, safe: false, inside: true, exempt: false, expected: 194);
        CheckScore(5.125f, 91.75f, targeting: false, safe: false, inside: false, exempt: false, expected: 9694);
        CheckScore(5.125f, 91.75f, targeting: false, safe: false, inside: false, exempt: true, expected: 194);
        CheckScore(11.5f, 1234f, targeting: true, safe: true, inside: true, exempt: false, expected: 130);
        CheckScore(12f, 1234f, targeting: true, safe: true, inside: true, exempt: false, expected: 190);
        CheckScore(4f, 1234f, targeting: true, safe: true, inside: true, exempt: false, expected: 0);
        CheckScore(8f, -159.25f, targeting: false, safe: true, inside: true, exempt: false, expected: 0);
        CheckScore(8f, -158.75f, targeting: false, safe: true, inside: true, exempt: false, expected: 1);
        CheckScore(0f, -200f, targeting: false, safe: true, inside: true, exempt: false, expected: 0);

        static void CheckScore(float x, float penalty, bool targeting, bool safe, bool inside, bool exempt, int expected)
        {
            var carriers = Enumerable.Repeat<Carrier?>(new Carrier(1000f, 0f), 32).ToArray();
            carriers[0] = new Carrier(0f, 20f, penalty, exempt);
            carriers[1] = new Carrier(200f, 0f);
            var fixture = new Fixture(carriers, new[] { new Drop("Bow", x), new Drop("Hammer", 200f) })
            {
                KingdomSafe = safe,
                IsWithinWalls = _ => inside,
                IsTargeting = (c, _) => c == 0 && targeting
            };
            var result = fixture.Apply();
            Check(result.EligibleCount == 2 && result.FallbackScoreCalls == 0
                && fixture.SolverCost(0, 0) == expected, $"expected score {expected} at distance {x}");
            Check(fixture.DangerReads == 1 && fixture.WallReads == (safe ? 0 : 2)
                && fixture.WallExemptionReads == (!safe && !inside ? 32 : 0), "wall snapshot gates");
            fixture.CheckAgainstFullMatrix();
        }
    }

    private static void NonFiniteScoreFallback()
    {
        const float dropX = 1e38f;
        var carriers = Enumerable.Repeat<Carrier?>(new Carrier(dropX, 0f), 32).ToArray();
        carriers[0] = new Carrier(dropX, 0f, 5f);
        carriers[1] = new Carrier(-float.MaxValue, float.MaxValue);
        carriers[2] = new Carrier(-1.5e38f, float.MaxValue);
        carriers[3] = new Carrier(dropX, 0f, float.PositiveInfinity);
        carriers[4] = new Carrier(float.NaN, 0f);
        var fixture = new Fixture(carriers, new[] { new Drop("PapyrusScroll", dropX) })
        {
            Walls = new DangerWalls(RightIntactX: 2e38f, LeftBorderX: -2e38f, RightBorderX: 2e38f),
            CanPickup = (c, _) => c == 0,
            NativeScore = (c, _) => c == 2 ? 0 : int.MaxValue
        };
        var result = fixture.Apply();
        fixture.CheckScorePairs();
        Check(result.FallbackScoreCalls == 4 && fixture.Targets[2] == 0,
            "overflowing distance and endpoint, nonfinite penalty and nonfinite carrier X use native scores");
        Check(fixture.ScoreReads.Take(2).SequenceEqual(new[] { (3, 0), (4, 0) }), "unordered residents run first");
        fixture.CheckAgainstFullMatrix();
    }

    private static void PigeonholeTopK()
    {
        const int residents = 158;
        const int candidates = 11;
        const int eligible = 6;
        var carriers = Enumerable.Range(0, residents).Select(i => (Carrier?)new Carrier(i * 2f, 500f)).ToArray();
        float[] blockedXs = { 0f, 20f, 280f, 314f };
        Drop[] drops = Enumerable.Range(0, eligible).Select(i => new Drop(i == 0 ? "PapyrusScroll" : "Bow", 120.1f + i * 0.15f))
            .Concat(blockedXs.Select(x => new Drop("Bow", x)))
            .Append(new Drop("Bow", 150f))
            .Concat(Enumerable.Repeat(new Drop("Currency", null), 5))
            .ToArray();
        var fixture = new Fixture(carriers, drops)
        {
            CanPickup = (_, d) => d < eligible,
            PortalXs = blockedXs
        };
        var result = fixture.Apply();
        Check(result.CandidateCount == candidates && result.EligibleCount == eligible && result.FallbackScoreCalls == 0,
            "six eligible tools and five rejected tools use managed scoring");
        Check(result.CanPickupCalls < residents * candidates / 4
            && Enumerable.Range(0, eligible).All(d => fixture.PickupReads.Count(pair => pair.Drop == d) <= candidates + 6),
            "eligible tools stop after checking about K nearby residents");
        Check(!fixture.PickupReads.Any(pair => pair.Drop >= eligible && pair.Drop < eligible + blockedXs.Length)
            && fixture.PickupReads.Any(pair => pair.Drop == candidates - 1), "danger and pickup rejection both exercised");
        long cost = fixture.CheckAgainstFullMatrix(exactTargets: false);
        Console.WriteLine($"  CanPickupCalls={result.CanPickupCalls}/{residents * candidates}, FallbackScoreCalls=0, full-matrix cost={cost}");

        var noDangers = new Fixture(carriers, drops) { CanPickup = (_, d) => d < eligible };
        var noDangersResult = noDangers.Apply();
        Check(noDangersResult.FallbackScoreCalls == 0 && noDangersResult.EligibleCount == eligible
            && noDangers.PickupReads.Count(pair => pair.Drop >= eligible) == (candidates - eligible) * residents
            && noDangersResult.CanPickupCalls <= (candidates - eligible) * residents + eligible * (candidates + 6),
            "pickup-only rejections still scan every in-range resident while eligible tools prune");
        cost = noDangers.CheckAgainstFullMatrix(exactTargets: false);
        Console.WriteLine($"  No dangers CanPickupCalls={noDangersResult.CanPickupCalls}/{residents * candidates}, full-matrix cost={cost}");
    }

    private static void OutsideWallsCutoff()
    {
        var carriers = Enumerable.Range(0, 158).Select(i => (Carrier?)new Carrier(i * (300f / 157f), 500f)).ToArray();
        carriers[14] = new Carrier(27.5f, 500f);
        var fixture = new Fixture(carriers, new[] { new Drop("Bow", 0f) })
        {
            KingdomSafe = false,
            IsWithinWalls = _ => false,
            CanPickup = (_, _) => false
        };
        var result = fixture.Apply();
        Check(result.EligibleCount == 0 && result.CanPickupCalls == 14 && result.FallbackScoreCalls == 0
            && fixture.PickupReads.All(pair => carriers[pair.Carrier].Value.X < 27.5f),
            "wall score floor reaches 10000 at 27.5m even with the targeting bonus");
        Console.WriteLine($"  Outside walls CanPickupCalls={result.CanPickupCalls}/{carriers.Length}");
    }

    private static void NightWallSafetyThresholdRetention()
    {
        // Nighttime inside/outside-wall joint-cost regression:
        // Tool 0 (inside wall, x=0), Tool 1 (outside wall, x=2).
        // Carrier 0 (x=0): (0, 9540); Carrier 1 (x=30): (600, 10060).
        // Retaining finite >= 10000 score 10060 yields joint cost 0 + 10060 < 9540 + 600,
        // keeping Carrier 0 on the safe inside-wall tool and leaving Carrier 1 unassigned.
        Carrier?[] carriers = Enumerable.Range(0, 32).Select(i => i switch
        {
            0 => (Carrier?)new Carrier(0f, 100f),
            1 => new Carrier(30f, 100f),
            _ => new Carrier(500f + i, 5f)
        }).ToArray();
        Drop[] drops = { new("Bow", 0f), new("Hammer", 2f) };
        var fixture = new Fixture(carriers, drops)
        {
            KingdomSafe = false,
            IsWithinWalls = x => x <= 1f
        };
        var result = fixture.Apply();
        Check(result.EligibleCount == 2 && fixture.SolverCalls == 1, "both tools eligible");
        Check(fixture.Targets[0] == 0 && fixture.Targets[1] == -1,
            "carrier 0 keeps safe inside-wall tool while carrier 1 is left unassigned");
        fixture.CheckAgainstFullMatrix();
    }

    private static void EgyptCarrierPrefilter()
    {
        CarrierKind[] kinds = Enumerable.Repeat(CarrierKind.Archer, 78)
            .Concat(Enumerable.Repeat(CarrierKind.Farmer, 36))
            .Concat(Enumerable.Repeat(CarrierKind.Knight, 10))
            .Concat(Enumerable.Repeat(CarrierKind.JavelinThrower, 9))
            .Concat(Enumerable.Repeat(CarrierKind.Worker, 9))
            .Concat(Enumerable.Repeat(CarrierKind.Berserker, 7)).ToArray();
        Drop[] drops = Enumerable.Repeat(new Drop("Cat", 134), 24)
            .Concat(Enumerable.Repeat(new Drop("Bread", 134), 7))
            .Concat(Enumerable.Repeat(new Drop("Bow", 134), 4))
            .Concat(Enumerable.Repeat(new Drop("Hammer", 134), 4))
            .Concat(Enumerable.Repeat(new Drop("Katana", 134), 4))
            .Concat(new[] { new Drop("BerserkerTool", 133.25f), new Drop("BerserkerTool", 134.25f) }).ToArray();
        var fixture = new Fixture(Enumerable.Range(0, kinds.Length).Select(i => (Carrier?)new Carrier(i, 500)).ToArray(), drops)
        {
            CarrierKinds = kinds,
            CanPickup = (carrier, drop) => carrier is >= 133 and < 142 && drop >= 43
        };

        Assignment result = fixture.Apply();
        Check(result.CandidateCount == 2 && fixture.CarrierReads == 9, "Egypt snapshot reads only nine workers for two tools");
        Check(result.CanPickupCalls is > 0 and <= 18
            && fixture.PickupReads.All(pair => pair.Carrier is >= 133 and < 142 && pair.Drop >= 43),
            "only worker and BerserkerTool pairs reach pickup checks");
        long cost = fixture.CheckAgainstFullMatrix();
        Console.WriteLine($"  Egypt CarrierReads={fixture.CarrierReads}/149, CanPickupCalls={result.CanPickupCalls}, full-matrix cost={cost}");
    }

    private static void IncompatibleCarrierKinds()
    {
        Drop[] drops = Enumerable.Repeat(new Drop("Cat", 0), 24)
            .Concat(Enumerable.Repeat(new Drop("Bread", 0), 7))
            .Concat(Enumerable.Repeat(new Drop("Bow", 0), 4)).ToArray();
        var fixture = new Fixture(Residents(), drops)
        {
            CarrierKinds = Enumerable.Repeat(CarrierKind.Archer, 32).ToArray(),
            DangersValid = false,
            CanPickup = (_, _) => false
        };

        Assignment result = fixture.Apply();
        Check(result.CandidateCount == 0 && result.Targets.All(target => target == -1),
            "incompatible tools leave every target clear");
        Check(fixture.DangerReads == 0 && fixture.CarrierReads == 0 && fixture.PickupReads.Count == 0,
            "incompatible tools skip danger, carrier, and pickup reads");
        Console.WriteLine($"  Incompatible DangerReads={fixture.DangerReads}, CarrierReads={fixture.CarrierReads}, CanPickupCalls={result.CanPickupCalls}");
    }

    private static void CarrierTagCompatibility()
    {
        var cases = new (CarrierKind Kind, string[] Allowed, string[] Rejected)[]
        {
            (CarrierKind.Archer, new[] { "NpcShield" }, new[] { "Bow", "Armor" }),
            (CarrierKind.Farmer, new[] { "PapyrusScroll" }, new[] { "Scythe", "NpcShield" }),
            (CarrierKind.Knight, new[] { "Armor" }, new[] { "Sword", "NpcShield" }),
            (CarrierKind.Berserker, new[] { "BerserkerLeaderTool" }, new[] { "BerserkerTool", "Armor" }),
            (CarrierKind.JavelinThrower, new[] { "Javelin" }, new[] { "Bow", "NpcShield" }),
            (CarrierKind.Worker, new[] { "NpcShield", "BerserkerTool", "PapyrusScroll" }, new[] { "Hammer", "BerserkerLeaderTool" }),
            (CarrierKind.Peasant, new[] { "Bow", "Hammer", "Katana", "Javelin", "CustomTool", null },
                new[] { "Bread", "Cat", "Crown" })
        };
        foreach (var (kind, allowed, rejected) in cases)
        {
            foreach (string tag in allowed)
                Check(CanKindEverPickupTag(kind, tag), $"{kind} must keep {tag ?? "null"}");
            foreach (string tag in rejected)
                Check(!CanKindEverPickupTag(kind, tag), $"{kind} must reject {tag}");
        }
    }

    private static void UnknownCarrierKind()
    {
        CarrierKind[] kinds = Enumerable.Repeat(CarrierKind.Knight, 32).ToArray();
        kinds[31] = CarrierKind.Unknown;
        var fixture = new Fixture(Residents(), new[] { new Drop("FutureTool", 31) })
        {
            CarrierKinds = kinds,
            CanPickup = (carrier, _) => carrier == 31
        };

        Assignment result = fixture.Apply();
        Check(CanKindEverPickupTag(CarrierKind.Unknown, null) && CanKindEverPickupTag(CarrierKind.Unknown, "Cat"),
            "unknown kind defers to native even for missing tags and known exclusions of other kinds");
        Check(fixture.CarrierReads == 1 && fixture.PickupReads.SequenceEqual(new[] { (31, 0) })
            && result.Targets[31] == 0, "unknown carrier reads and receives a future tool");
    }

    private static void MixedCarrierKinds()
    {
        Carrier?[] carriers = Residents();
        carriers[1] = new Carrier(1, float.NaN);
        CarrierKind[] kinds = Enumerable.Repeat(CarrierKind.Archer, 32).ToArray();
        kinds[2] = CarrierKind.Worker;
        var fixture = new Fixture(carriers, new[] { new Drop("NpcShield", float.NaN), new Drop("BerserkerTool", 0),
            new Drop("BerserkerTool", float.NaN) })
        {
            CarrierKinds = kinds,
            CanPickup = (carrier, drop) => drop == 0 || carrier == 2
        };

        fixture.Apply();
        Check(fixture.PickupReads.SequenceEqual(new[] { (2, 1) }),
            "finite drop skips incompatible sorted and unordered carriers");
        Check(fixture.ScoreReads.Count == 33 && fixture.ScoreReads.All(pair => pair.Drop == 0 || pair.Carrier == 2),
            "nonfinite drop skips incompatible carriers before native fallback");
    }

    private static Carrier?[] Residents(int count = 32)
        => Enumerable.Range(0, count).Select(i => (Carrier?)new Carrier(i, 2)).ToArray();

    private static void Check(bool success, string description)
    {
        if (!success)
            throw new InvalidOperationException(description);
    }

    private readonly record struct Drop(string Tag, float? X, bool Fake = false);

    private sealed class Fixture
    {
        private readonly Carrier?[] _carriers;
        private readonly Drop[] _drops;
        public bool DangersValid = true;
        public bool KingdomSafe = true;
        public CarrierKind[] CarrierKinds;
        public float[] EnemyXs = Array.Empty<float>();
        public float[] PortalXs = Array.Empty<float>();
        public float[] SpawnerXs = Array.Empty<float>();
        public DangerWalls Walls { get; init; }
        public Func<float, bool> IsWithinWalls = _ => true;
        public Func<int, int, bool> CanPickup = (_, _) => true;
        public Func<int, int, bool> IsTargeting = (_, _) => false;
        public Func<int, int, int> NativeScore = (_, _) => int.MaxValue;
        public Func<int, int, int> SolverCost;
        public int DropReads;
        public int DangerReads;
        public int WallReads;
        public int CarrierReads;
        public int WallExemptionReads;
        public int SolverCalls;
        public (int Rows, int Columns) SolverDimensions;
        public readonly List<(int Carrier, int Drop)> PickupReads = new();
        public readonly List<(int Carrier, int Drop)> TargetingReads = new();
        public readonly List<(int Carrier, int Drop)> ScoreReads = new();
        public int[] Targets;

        public Fixture(Carrier?[] carriers, Drop[] drops)
        {
            _carriers = carriers;
            _drops = drops;
            Targets = Enumerable.Repeat(999, carriers.Length).ToArray();
        }

        public bool TryApply(out Assignment result)
        {
            if (!TryAssign(_carriers.Length, _drops.Length, ReadDrop, ReadDangerSnapshot, ReadWalls, ReadCarrier,
                ReadPickup, ReadTargeting, ReadNativeScore, Solve, out result, CarrierKinds))
                return false;
            Targets = result.Targets;
            return true;
        }

        public Assignment Apply()
        {
            Check(TryApply(out Assignment result), "replacement should return a result");
            return result;
        }

        public void CheckScorePairs()
        {
            var expected = from d in Enumerable.Range(0, _drops.Length)
                           from c in Enumerable.Range(0, _carriers.Length)
                           where ShouldScore(c, d) && NeedsNativeScore(c, d)
                           select (c, d);
            Check(ScoreReads.OrderBy(pair => pair.Drop).ThenBy(pair => pair.Carrier).SequenceEqual(expected),
                "native calls match all and only the in-range pairs requiring fallback");
        }

        public long CheckAgainstFullMatrix(bool exactTargets = true)
        {
            int size = Math.Max(_carriers.Length, _drops.Length);
            var full = new int[size, size];
            for (int carrier = 0; carrier < _carriers.Length; carrier++)
                for (int drop = 0; drop < _drops.Length; drop++)
                    full[carrier, drop] = ReferenceCost(carrier, drop);

            int[] reference = Hungarian(size, size, (c, d) => full[c, d]);
            int matched = 0;
            int expectedMatched = 0;
            long cost = 0;
            long expectedCost = 0;
            var claimed = new HashSet<int>();
            for (int c = 0; c < _carriers.Length; c++)
            {
                int d = reference[c];
                int expected = d < _drops.Length && full[c, d] < 10000 ? d : -1;
                if (exactTargets)
                    Check(Targets[c] == expected, $"full matrix carrier {c}, expected {expected}, got {Targets[c]}");
                if (expected >= 0)
                {
                    expectedMatched++;
                    expectedCost += full[c, expected];
                }
                if (Targets[c] >= 0)
                {
                    Check(claimed.Add(Targets[c]) && full[c, Targets[c]] < 10000, "only legal and unique targets");
                    matched++;
                    cost += full[c, Targets[c]];
                }
            }
            Check(matched == expectedMatched && cost == expectedCost, $"full matrix expected {expectedMatched} matches at {expectedCost}, got {matched} at {cost}");
            return cost;
        }

        private int ReferenceCost(int c, int d)
        {
            if (!ShouldScore(c, d))
                return int.MaxValue;
            if (NeedsNativeScore(c, d))
                return NativeScore(c, d);

            Carrier carrier = _carriers[c].Value;
            float drop = _drops[d].X.Value;
            float dx = MathF.Abs(drop - carrier.X);
            float dir = drop < carrier.X ? -1f : 1f;
            float enemyEnd = drop + dir * (dx + 5f);
            if (drop > (Walls.LeftBorderX ?? float.NegativeInfinity)
                && drop < (Walls.RightBorderX ?? float.PositiveInfinity))
            {
                float? intact = dir < 0f ? Walls.LeftIntactX : Walls.RightIntactX;
                if (intact is float wall && float.IsFinite(wall) && (wall - drop) * dir > 0f)
                    enemyEnd = dir < 0f ? MathF.Max(wall, enemyEnd) : MathF.Min(wall, enemyEnd);
            }
            if (InRange(EnemyXs, carrier.X, enemyEnd)
                || InRange(PortalXs, carrier.X, drop + dir * 5f)
                || InRange(SpawnerXs, carrier.X, drop + dir * 5f)
                || !CanPickup(c, d))
                return int.MaxValue;

            float score = 20f * dx;
            if (!KingdomSafe && !IsWithinWalls(drop) && !carrier.WallExempt)
                score += 9500f;
            if (IsTargeting(c, d))
                score -= dx < 12f ? 100f : 50f;
            else
                score += carrier.StateChangePenalty;
            return score > 0f ? (score >= int.MaxValue ? int.MaxValue : (int)score) : 0;

            static bool InRange(float[] xs, float a, float b)
                => xs.Any(x => Math.Min(a, b) <= x && x <= Math.Max(a, b));
        }

        private bool NeedsNativeScore(int c, int d)
        {
            float drop = _drops[d].X.Value;
            Carrier carrier = _carriers[c].Value;
            float dx = drop - carrier.X;
            float sign = dx < 0f ? -1f : 1f;
            return !float.IsFinite(drop) || !float.IsFinite(carrier.X) || !float.IsFinite(carrier.StateChangePenalty)
                || !float.IsFinite(drop + sign * (Math.Abs(dx) + 5f)) || !float.IsFinite(drop + sign * 5f)
                || EnemyXs.Any(float.IsNaN) || PortalXs.Any(float.IsNaN) || SpawnerXs.Any(float.IsNaN);
        }

        private bool ShouldScore(int carrier, int drop)
        {
            Drop item = _drops[drop];
            Carrier resident = _carriers[carrier].Value;
            return !item.Fake && Array.IndexOf(ExcludedTags, item.Tag) == -1
                && (item.Tag == "PapyrusScroll" || !(MathF.Abs(item.X.Value - resident.X) > resident.SpotRange));
        }

        private bool ReadDrop(int index, out Candidate? candidate)
        {
            DropReads++;
            Drop drop = _drops[index];
            candidate = null;
            if (IsExcluded(drop.Fake, drop.Tag))
                return true;
            if (!drop.X.HasValue)
                return false;
            candidate = new Candidate(drop.X.Value, IsGlobalRange(drop.Tag), Tag: drop.Tag);
            return true;
        }

        private bool ReadDangerSnapshot(out Dangers dangers, out bool safe)
        {
            DangerReads++;
            safe = KingdomSafe;
            dangers = new Dangers(new DangerAxis((float[])EnemyXs.Clone()),
                new DangerAxis((float[])PortalXs.Clone()), new DangerAxis((float[])SpawnerXs.Clone()), Walls);
            return DangersValid;
        }

        private bool ReadWalls(float x)
        {
            WallReads++;
            return IsWithinWalls(x);
        }

        private bool ReadCarrier(int index, bool checkWallExemption, out Carrier carrier)
        {
            CarrierReads++;
            if (checkWallExemption)
                WallExemptionReads++;
            carrier = _carriers[index].GetValueOrDefault();
            carrier = carrier with { WallExempt = checkWallExemption && carrier.WallExempt };
            return _carriers[index].HasValue;
        }

        private bool ReadPickup(int carrier, int drop)
        {
            PickupReads.Add((carrier, drop));
            return CanPickup(carrier, drop);
        }

        private bool ReadTargeting(int carrier, int drop)
        {
            TargetingReads.Add((carrier, drop));
            return IsTargeting(carrier, drop);
        }

        private int ReadNativeScore(int carrier, int drop)
        {
            ScoreReads.Add((carrier, drop));
            return NativeScore(carrier, drop);
        }

        private int[] Solve(int rows, int columns, Func<int, int, int> cost)
        {
            SolverCalls++;
            SolverCost = cost;
            SolverDimensions = (rows, columns);
            Check(rows >= 2 && rows <= columns, "solver dimensions");
            return Hungarian(rows, columns, cost);
        }
    }

    // Reference Hungarian solver with 64-bit potentials. The full comparison feeds it
    // every original carrier/tool cell, including rejected entries and dummy assignments.
    private static int[] Hungarian(int rows, int columns, Func<int, int, int> cost)
    {
        var rowPotential = new long[rows + 1];
        var columnPotential = new long[columns + 1];
        var matchedRow = new int[columns + 1];
        var predecessor = new int[columns + 1];
        for (int row = 1; row <= rows; row++)
        {
            matchedRow[0] = row;
            int column = 0;
            var reducedCosts = Enumerable.Repeat(long.MaxValue, columns + 1).ToArray();
            var visited = new bool[columns + 1];
            do
            {
                visited[column] = true;
                int currentRow = matchedRow[column];
                long delta = long.MaxValue;
                int nextColumn = 0;
                for (int j = 1; j <= columns; j++)
                {
                    if (visited[j])
                        continue;
                    long reduced = cost(currentRow - 1, j - 1) - rowPotential[currentRow] - columnPotential[j];
                    if (reduced < reducedCosts[j])
                    {
                        reducedCosts[j] = reduced;
                        predecessor[j] = column;
                    }
                    if (reducedCosts[j] < delta)
                    {
                        delta = reducedCosts[j];
                        nextColumn = j;
                    }
                }

                for (int j = 0; j <= columns; j++)
                {
                    if (visited[j])
                    {
                        rowPotential[matchedRow[j]] += delta;
                        columnPotential[j] -= delta;
                    }
                    else
                        reducedCosts[j] -= delta;
                }
                column = nextColumn;
            } while (matchedRow[column] != 0);

            do
            {
                int previousColumn = predecessor[column];
                matchedRow[column] = matchedRow[previousColumn];
                column = previousColumn;
            } while (column != 0);
        }

        var result = new int[rows];
        for (int column = 1; column <= columns; column++)
            if (matchedRow[column] != 0)
                result[matchedRow[column] - 1] = column - 1;
        return result;
    }
}
