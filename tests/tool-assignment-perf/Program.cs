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

    private static int Main()
    {
        Action[] tests =
        {
            Filtering, FullyExcluded, AllOutOfRange, AllScoresRejected, SingleTool,
            NonLocalAndUnorderedRanges, FloatBoundaries, InvalidSnapshots, PopulationBoundary,
            DenseFallback, CompetingTools, RandomizedFullMatrix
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
            .Append(new Drop("Hammer", null, Fake: true)).ToArray(), (_, _) => 0);
        var result = fixture.Apply();
        Check(result.CandidateCount == 0 && result.EligibleCount == 0, "all excluded");
        Check(fixture.DropReads == 11 && fixture.CarrierReads == 0
            && fixture.ScoreReads.Count == 0 && fixture.SolverCalls == 0, "no carrier or solver work");
        Check(fixture.Targets.All(target => target == -1), "all existing targets cleared");

        var empty = new Fixture(Residents(), Array.Empty<Drop>(), (_, _) => 0);
        Check(empty.Apply().EligibleCount == 0 && empty.CarrierReads == 0
            && empty.Targets.All(target => target == -1), "empty list clears existing targets");
    }

    private static void AllOutOfRange()
    {
        var fixture = new Fixture(Residents(), new[] { new Drop("Hammer", -10) }, (_, _) => 0);
        CheckCleared(fixture, 0);
    }

    private static void AllScoresRejected()
    {
        var fixture = new Fixture(Residents(), new[] { new Drop("Hammer", 2) },
            (carrier, _) => carrier == 2 ? 10000 : 12345);
        CheckCleared(fixture, 5);
    }

    private static void CheckCleared(Fixture fixture, int scoreCalls)
    {
        var result = fixture.Apply();
        Check(result.CandidateCount == 1 && result.EligibleCount == 0, "zero eligible");
        Check(fixture.CarrierReads == 32 && fixture.ScoreReads.Count == scoreCalls
            && result.ScoreCalls == scoreCalls && fixture.SolverCalls == 0, "zero eligible work");
        Check(fixture.Targets.All(target => target == -1), "zero eligible clears existing targets");
    }

    private static void SingleTool()
    {
        Carrier?[] carriers = Residents();
        carriers[3] = new Carrier(8, 2);
        carriers[5] = new Carrier(4, 2);
        var fixture = new Fixture(carriers, new[] { new Drop("Currency", null), new Drop("Bow", 6), new Drop("Bow", 1000) },
            (carrier, _) => carrier == 3 || carrier == 5 ? -20 : 9999);
        var result = fixture.Apply();
        Check(result.EligibleCount == 1 && fixture.SolverCalls == 0, "single tool bypasses solver");
        Check(fixture.ScoreReads.FindIndex(pair => pair.Carrier == 5)
            < fixture.ScoreReads.FindIndex(pair => pair.Carrier == 3), "tie sees larger index first");
        Check(fixture.Targets[3] == 1 && fixture.Targets.Count(target => target != -1) == 1,
            "minimum wins, ties prefer lowest registration index");
        fixture.CheckAgainstFullMatrix();
    }

    private static void NonLocalAndUnorderedRanges()
    {
        Carrier?[] carriers = Residents();
        carriers[0] = new Carrier(float.NaN, -1);
        carriers[1] = new Carrier(5000, float.NaN);
        carriers[2] = new Carrier(5000, float.PositiveInfinity);
        carriers[3] = new Carrier(5000, float.NegativeInfinity);
        carriers[4] = new Carrier(float.PositiveInfinity, 0);
        carriers[5] = new Carrier(float.NegativeInfinity, 0);
        var fixture = new Fixture(carriers, new[]
        {
            new Drop("PapyrusScroll", 50000), new Drop("Bow", float.NaN),
            new Drop("Bow", 50000), new Drop("Bow", float.PositiveInfinity),
            new Drop("Bow", float.NegativeInfinity)
        }, (carrier, drop) => carrier == Winner(drop) ? 0 : int.MaxValue);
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
        carriers[0] = new Carrier(-1, 16777216);
        carriers[1] = new Carrier(-2, 16777216);
        carriers[2] = new Carrier(0, 0);
        carriers[3] = new Carrier(float.Epsilon, -0f);
        carriers[4] = new Carrier(-float.MaxValue, float.MaxValue);
        carriers[5] = new Carrier(16777217, -1);
        var fixture = new Fixture(carriers, new[]
        {
            new Drop("Hammer", 16777216), new Drop("Bow", float.MaxValue), new Drop("Bow", -0f)
        }, (carrier, drop) => 1 + carrier + drop * 32);
        fixture.Apply();
        fixture.CheckScorePairs();
        Check(fixture.ScoreReads.Contains((0, 0)) && !fixture.ScoreReads.Contains((1, 0)),
            "rounded subtraction and inclusive distance boundary");
        Check(fixture.ScoreReads.Contains((2, 2)) && !fixture.ScoreReads.Contains((3, 2)),
            "signed zero and subnormal boundary");
        Check(!fixture.ScoreReads.Contains((4, 1)), "finite-position subtraction can overflow");
    }

    private static void InvalidSnapshots()
    {
        var badTool = new Fixture(Residents(), new[] { new Drop("Hammer", null) }, (_, _) => 0);
        Check(!badTool.TryApply(out _) && badTool.CarrierReads == 0, "missing candidate transform");
        Carrier?[] carriers = Residents();
        carriers[^1] = null;
        var badCarrier = new Fixture(carriers, new[] { new Drop("Hammer", 0) }, (_, _) => 0);
        Check(!badCarrier.TryApply(out _) && badCarrier.ScoreReads.Count == 0
            && badCarrier.SolverCalls == 0, "missing carrier transform fails before scoring");
        Check(badTool.Targets.All(target => target == 999) && badCarrier.Targets.All(target => target == 999),
            "failed snapshots leave targets untouched");
    }

    private static void PopulationBoundary()
    {
        Check(MinimumCarrierCount == 32 && !ShouldReplace(31) && ShouldReplace(32), "threshold 32");
        var below = new Fixture(Residents(31), new[] { new Drop("Bow", 0) }, (_, _) => 0);
        Check(!below.TryApply(out _) && below.DropReads == 0 && below.CarrierReads == 0,
            "31 residents keep native assignment");
        var at = new Fixture(Residents(32), new[] { new Drop("Bow", 0) }, (carrier, _) => carrier);
        Check(at.Apply().EligibleCount == 1 && at.Targets[0] == 0, "32 residents use replacement");
    }

    private static void DenseFallback()
    {
        var fixture = new Fixture(Residents(), Enumerable.Repeat(new Drop("Hammer", 0), 33).ToArray(),
            (_, _) => 1);
        Check(!fixture.TryApply(out _) && fixture.CarrierReads == 0
            && fixture.ScoreReads.Count == 0 && fixture.SolverCalls == 0,
            "dense candidates fall back before carrier snapshot or native scoring");
        Check(fixture.Targets.All(target => target == 999), "fallback leaves targets untouched");
    }

    private static void CompetingTools()
    {
        var fixture = new Fixture(Residents(), new[]
        {
            new Drop("Hammer", 0), new Drop("Currency", null), new Drop("Bow", 0),
            new Drop("Bow", null, Fake: true), new Drop("Bow", 0)
        }, (carrier, drop) => (carrier, drop) switch
        {
            (0, 0) => 1, (1, 0) => 3, (0, 2) => 2, (1, 2) => 9999,
            (2, 2) => 9998, (2, 0) => 10000, _ => int.MaxValue
        });
        var result = fixture.Apply();
        Check(result.CandidateCount == 3 && result.EligibleCount == 2 && fixture.SolverCalls == 1,
            "competing tools use compact rows");
        Check(fixture.Targets[0] == 2 && fixture.Targets[1] == 0, "solver minimizes joint cost");
        fixture.CheckScorePairs();
        fixture.CheckAgainstFullMatrix();

        Drop[] ties = { new("Bow", 0), new("Hammer", 0) };
        var tied = new Fixture(Residents(), ties, (carrier, _) => carrier < 2 ? 1 : int.MaxValue);
        tied.Apply();
        tied.CheckAgainstFullMatrix();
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
            var costs = new int[carrierCount, drops.Length];
            int[] order = Enumerable.Range(0, carrierCount).OrderBy(_ => random.Next()).ToArray();
            for (int c = 0; c < carrierCount; c++)
                carriers[c] = new Carrier(random.Next(-30, 31), random.Next(0, 16));
            if (run % 2 == 1)
                carriers[order[1]] = carriers[order[0]];
            for (int d = 0; d < drops.Length; d++)
            {
                for (int c = 0; c < carrierCount; c++)
                    costs[c, d] = random.Next(100, 700);
                if (d >= toolCount)
                {
                    drops[d] = d % 2 == 0 || toolCount == carrierCount
                        ? new Drop("Dog", null)
                        : new Drop("Hammer", 1000);
                    continue;
                }
                drops[d] = new Drop("Hammer", carriers[order[d]].Value.X);
                costs[order[d], d] = random.Next(-100, 100);
            }
            if (run % 2 == 1)
            {
                // Two tools compete for the same minimum. The unique optimum gives
                // tool zero its second choice, leaving the shared minimum for tool one.
                costs[order[0], 0] = 0;
                costs[order[1], 0] = 2;
                costs[order[0], 1] = 1;
            }
            var fixture = new Fixture(carriers, drops, (c, d) => costs[c, d]);
            var result = fixture.Apply();
            Check(result.EligibleCount == toolCount && fixture.SolverCalls == 1, "rectangular or square eligible matrix");
            fixture.CheckScorePairs();
            fixture.CheckAgainstFullMatrix();
        }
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
        private readonly Func<int, int, int> _score;
        public int DropReads;
        public int CarrierReads;
        public int SolverCalls;
        public readonly List<(int Carrier, int Drop)> ScoreReads = new();
        public int[] Targets;

        public Fixture(Carrier?[] carriers, Drop[] drops, Func<int, int, int> score)
        {
            _carriers = carriers;
            _drops = drops;
            _score = score;
            Targets = Enumerable.Repeat(999, carriers.Length).ToArray();
        }

        public bool TryApply(out Assignment result)
        {
            if (!TryAssign(_carriers.Length, _drops.Length, ReadDrop, ReadCarrier, Score, Solve, out result))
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
                           where ShouldScore(c, d)
                           select (c, d);
            Check(ScoreReads.OrderBy(pair => pair.Drop).ThenBy(pair => pair.Carrier).SequenceEqual(expected),
                "score calls match all and only the pairs passing the native predicates");
        }

        public void CheckAgainstFullMatrix()
        {
            int size = Math.Max(_carriers.Length, _drops.Length);
            var full = new int[size, size];
            for (int carrier = 0; carrier < _carriers.Length; carrier++)
                for (int drop = 0; drop < _drops.Length; drop++)
                    full[carrier, drop] = ShouldScore(carrier, drop) ? _score(carrier, drop) : int.MaxValue;

            int[] reference = Hungarian(size, size, (c, d) => full[c, d]);
            for (int c = 0; c < _carriers.Length; c++)
            {
                int d = reference[c];
                int expected = d < _drops.Length && full[c, d] < 10000 ? d : -1;
                Check(Targets[c] == expected, $"full matrix carrier {c}, expected {expected}, got {Targets[c]}");
            }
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
            candidate = new Candidate(drop.X.Value, IsGlobalRange(drop.Tag));
            return true;
        }

        private bool ReadCarrier(int index, out Carrier carrier)
        {
            CarrierReads++;
            carrier = _carriers[index].GetValueOrDefault();
            return _carriers[index].HasValue;
        }

        private int Score(int carrier, int drop)
        {
            ScoreReads.Add((carrier, drop));
            return _score(carrier, drop);
        }

        private int[] Solve(int rows, int columns, Func<int, int, int> cost)
        {
            SolverCalls++;
            Check(rows >= 2 && rows <= columns && columns == _carriers.Length, "solver dimensions");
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
