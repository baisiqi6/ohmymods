using System;
using System.Collections.Generic;
using System.Linq;
using KingdomEnhancedMod;

namespace MapWidthTests
{
    internal static class PlannerTests
    {
        internal static void Run()
        {
            Console.WriteLine("planner:");

            Case.Run("multiplier 1 is a no-op plan", () =>
            {
                MapWidthPlan plan = MapWidthPlanner.Plan(100, 1f, Candidates.Standard());
                Check.True(plan.Success, "m=1 must succeed");
                Check.Equal(0, plan.AddedWidth, "m=1 adds nothing");
                Check.Equal(100, plan.PlannedWidth, "m=1 keeps baseline");
                Check.Equal(0, plan.Paddings.Length, "m=1 has no paddings");
            });

            Case.Run("invalid multiplier fails closed", () =>
            {
                foreach (float multiplier in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
                {
                    MapWidthPlan plan = MapWidthPlanner.Plan(100, multiplier, Candidates.Standard());
                    Check.False(plan.Success, "multiplier " + multiplier + " must fail");
                    Check.Equal("multiplier-invalid", plan.Failure, "multiplier failure reason");
                }
            });

            Case.Run("invalid baseline and target overflow fail closed", () =>
            {
                Check.Equal("baseline-out-of-range",
                    MapWidthPlanner.Plan(-1, 2f, Candidates.Standard()).Failure, "negative baseline");
                Check.Equal("baseline-out-of-range",
                    MapWidthPlanner.Plan(MapWidthPlanner.MaxTotalWidth + 1, 1f, Candidates.Standard()).Failure,
                    "baseline beyond cap");
                Check.Equal("target-out-of-range",
                    MapWidthPlanner.Plan(MapWidthPlanner.MaxTotalWidth, 2f, Candidates.Standard()).Failure,
                    "target beyond cap");
            });

            Case.Run("exact 2x uses an exact representable combination", () =>
            {
                // 84 = 12+12+20+20+20（也等于 20+16*4）：必须命中精确解。
                MapWidthPlan plan = MapWidthPlanner.Plan(84, 2f, Candidates.Standard());
                Check.True(plan.Success, "must succeed");
                Check.Equal(84, plan.AddedWidth, "added width equals need");
                Check.Equal(168, plan.PlannedWidth, "planned width is exactly 2x");
                Check.Equal(0.0, plan.TargetWidth - plan.PlannedWidth, "exact solution error is zero");
            });

            Case.Run("exact 5x on real widths", () =>
            {
                MapWidthPlan plan = MapWidthPlanner.Plan(40, 5f, Candidates.Standard());
                Check.True(plan.Success, "must succeed");
                Check.Equal(160, plan.AddedWidth, "5x of 40 needs +160");
                Check.Equal(200, plan.PlannedWidth, "planned width 5x");
            });

            Case.Run("fractional multiplier snaps to nearest representable width", () =>
            {
                // W0=30, m=1.5 → 目标 45，需 +15：16（误差1）胜过 12（误差3）。
                MapWidthPlan plan = MapWidthPlanner.Plan(30, 1.5f, Candidates.Standard());
                Check.True(plan.Success, "must succeed");
                Check.Equal(16, plan.AddedWidth, "nearest representable added width");
                Check.Equal(46, plan.PlannedWidth, "planned width");
                Check.Equal(1.0, Math.Abs(plan.PlannedWidth - 45.0), "error 1 unit");
            });

            Case.Run("equidistant widths round up", () =>
            {
                // 目标 28，需 +14：12 与 16 等距（各差 2）→ 并列向上取 16。
                MapWidthPlan plan = MapWidthPlanner.Plan(14, 2f, Candidates.Standard());
                Check.True(plan.Success, "must succeed");
                Check.Equal(16, plan.AddedWidth, "tie must round up");
                Check.Equal(30, plan.PlannedWidth, "planned width after tie-up");
            });

            Case.Run("sub-grid need rounds down to no padding", () =>
            {
                // W0=100, m=1.02 → 目标 102，需 +2：0（差2）优于 8（差6）。
                MapWidthPlan plan = MapWidthPlanner.Plan(100, 1.02f, Candidates.Standard());
                Check.True(plan.Success, "must succeed");
                Check.Equal(0, plan.AddedWidth, "below half-grid need keeps native width");
                Check.Equal(100, plan.PlannedWidth, "planned width stays");
            });

            Case.Run("short expansion prefers forest even when clearing uses fewer blocks", () =>
            {
                var candidates = Candidates.Standard();
                MapWidthPlan plan = MapWidthPlanner.Plan(24, 2f, candidates);
                Check.True(plan.Success, "must succeed");
                Check.Equal(24, plan.AddedWidth, "added width");
                Check.Equal(3, plan.Paddings.Length, "three forest blocks beat two clearings");
                foreach (int index in plan.Paddings)
                {
                    Check.False(candidates[index].IsClearing, "must use forest blocks for +24");
                }
            });

            Case.Run("one clearing supplies the remainder with the fewest total blocks", () =>
            {
                var candidates = Candidates.Standard();
                MapWidthPlan plan = MapWidthPlanner.Plan(28, 2f, candidates);
                Check.True(plan.Success, "must succeed");
                Check.Equal(28, plan.AddedWidth, "exact despite the 4-unit remainder");
                Check.Equal(2, plan.Paddings.Length, "20+8 beats 12+8+8 with the same clearing count");
                Check.Equal(1, CountClearings(plan.Paddings, candidates), "only one clearing is needed");
            });

            Case.Run("single-seam plan interleaves sparse clearings between forest runs", () =>
            {
                var candidates = Candidates.Standard();
                MapWidthPlan plan = MapWidthPlanner.Plan(176, 2f, candidates);
                Check.True(plan.Success, "must succeed");
                Check.Equal(176, plan.AddedWidth, "exact width");
                Check.Equal(2, CountClearings(plan.Paddings, candidates), "two clearings over 176 units");
                AssertForestBuffers(plan.Paddings, candidates, 48);
            });

            Case.Run("norse widths solve exactly", () =>
            {
                // Norse 无 Small：44 = 20+8+8+8。
                var candidates = Candidates.Norse();
                MapWidthPlan plan = MapWidthPlanner.Plan(44, 2f, candidates);
                Check.True(plan.Success, "must succeed");
                Check.Equal(44, plan.AddedWidth, "exact norse combination");
                Check.Equal(88, plan.PlannedWidth, "planned width 2x");
                Check.Equal(1, CountClearings(plan.Paddings, candidates), "no small clearing required");
            });

            foreach (var (multiplier, width, clearings) in new[] { (2f, 704, 2), (3f, 1056, 4), (5f, 1760, 8) })
            {
                Case.Run("Egypt island 1 retains continuous forest at " + multiplier + "x", () =>
                {
                    var candidates = Candidates.Standard();
                    MapWidthPlan plan = MapWidthPlanner.Plan(352, multiplier, candidates, 2);
                    Check.True(plan.Success, "must succeed");
                    Check.Equal(width, plan.PlannedWidth, "exact total width");
                    Check.Equal(width - 352, plan.Paddings.Sum(i => candidates[i].Width), "exact added width");
                    int[][] seams = MapWidthPlanner.DistributeToSeams(plan.Paddings, candidates, 2);
                    Check.Equal(2, seams.Length, "two seams");
                    foreach (int[] seam in seams)
                    {
                        Check.Equal(clearings, CountClearings(seam, candidates), "clearings per seam");
                        Check.Equal((width - 352) / 2, seam.Sum(i => candidates[i].Width), "equal added seam widths");
                        AssertForestBuffers(seam, candidates, 48);
                    }
                });
            }

            Case.Run("three seams use exactly two large and one medium clearing to match parity", () =>
            {
                var candidates = Candidates.Standard();
                MapWidthPlan plan = MapWidthPlanner.Plan(352, 2f, candidates, 3);
                Check.True(plan.Success, "must succeed");
                Check.Equal(704, plan.PlannedWidth, "exact total width");
                Check.True(plan.Paddings.Select(i => candidates[i].Width).OrderBy(width => width)
                    .SequenceEqual(Enumerable.Repeat(8, 37).Concat(new[] { 16, 20, 20 })), "exact 352-unit composition");
                foreach (int[] seam in MapWidthPlanner.DistributeToSeams(plan.Paddings, candidates, 3))
                {
                    Check.Equal(1, CountClearings(seam, candidates), "exactly one clearing per seam");
                    AssertForestBuffers(seam, candidates, 8);
                }
            });

            Case.Run("six short seams add no cadence clearings", () =>
            {
                var candidates = Candidates.Standard();
                MapWidthPlan plan = MapWidthPlanner.Plan(300, 2f, candidates, 6);
                Check.True(plan.Success, "must succeed");
                Check.Equal(600, plan.PlannedWidth, "exact total width");
                Check.Equal(1, CountClearings(plan.Paddings, candidates), "only the 4-unit remainder needs a clearing");
                int[][] seams = MapWidthPlanner.DistributeToSeams(plan.Paddings, candidates, 6);
                Check.Equal(300, seams.Sum(seam => seam.Sum(i => candidates[i].Width)), "all 300 units distributed");
                foreach (int[] seam in seams) AssertForestBuffers(seam, candidates, 8);
            });

            Case.Run("nonpositive plan seam counts use the default single seam", () =>
            {
                var candidates = Candidates.Standard();
                var single = MapWidthPlanner.Plan(176, 2f, candidates);
                foreach (int seamCount in new[] { 0, -2 })
                {
                    var plan = MapWidthPlanner.Plan(176, 2f, candidates, seamCount);
                    Check.True(plan.Success, "nonpositive seam count must not reject the plan");
                    Check.True(single.Paddings.SequenceEqual(plan.Paddings), "same order as the default seam");
                }
            });

            Case.Run("single terrain types still produce exact minimum-block plans", () =>
            {
                foreach (bool isClearing in new[] { false, true })
                {
                    var candidates = Candidates.Standard().Where(c => c.IsClearing == isClearing).ToArray();
                    MapWidthPlan plan = MapWidthPlanner.Plan(160, 2f, candidates, 2);
                    Check.True(plan.Success, "must succeed with only one terrain type");
                    Check.Equal(320, plan.PlannedWidth, "exact total width");
                    Check.Equal(isClearing ? 8 : 20, plan.Paddings.Length, "fewest blocks");
                    Check.Equal(160, plan.Paddings.Sum(i => candidates[i].Width), "exact padding sum");
                }
            });

            Case.Run("missing width-16 clearing steps down to nearest even cadence instead of forest-only fallback", () =>
            {
                var candidates = new[]
                {
                    new MapWidthCandidate("Forest_Blocks|3|8", 8, false),
                    new MapWidthCandidate("Clearing Small_Blocks|5|12", 12, true),
                    new MapWidthCandidate("Clearing Large_Blocks|5|20", 20, true),
                };
                // W0=352, 5x, seams=3 -> +1408, target=15（奇数乘 12/20 无法整除 8）-> 自动降 1 步取 14x20 + 141x8 = 1408。
                MapWidthPlan plan = MapWidthPlanner.Plan(352, 5f, candidates, 3);
                Check.True(plan.Success, "must succeed");
                Check.Equal(1760, plan.PlannedWidth, "exact total width");
                Check.Equal(14, CountClearings(plan.Paddings, candidates), "14 large clearings instead of 0");
                int[][] seams = MapWidthPlanner.DistributeToSeams(plan.Paddings, candidates, 3);
                Check.Equal(1408, seams.Sum(seam => seam.Sum(i => candidates[i].Width)), "all 1408 units distributed");
                foreach (int[] seam in seams)
                {
                    int c = CountClearings(seam, candidates);
                    Check.True(c == 4 || c == 5, "each seam keeps 4 or 5 clearings, got " + c);
                    AssertForestBuffers(seam, candidates, 56);
                }
            });

            Case.Run("inexact cadence construction falls back to the exact DP solution", () =>
            {
                var candidates = new[]
                {
                    new MapWidthCandidate("Forest", 7, false),
                    new MapWidthCandidate("Clearing Large", 19, true),
                    new MapWidthCandidate("Clearing Medium", 15, true),
                };
                // 168-19-19=130，168-19-15=134，均不能用 7 宽森林填齐。
                MapWidthPlan plan = MapWidthPlanner.Plan(168, 2f, candidates, 2);
                Check.True(plan.Success, "must succeed");
                Check.Equal(336, plan.PlannedWidth, "exact total width");
                Check.Equal(168, plan.Paddings.Sum(i => candidates[i].Width), "exact padding sum");
                Check.Equal(0, CountClearings(plan.Paddings, candidates), "keep the exact forest-only solution");
            });

            Case.Run("error stays within half of the smallest block", () =>
            {
                foreach (int baseline in new[] { 84, 132, 300, 977 })
                {
                    for (int step = 101; step <= 500; step++)
                    {
                        float multiplier = step / 100f;
                        MapWidthPlan plan = MapWidthPlanner.Plan(baseline, multiplier, Candidates.Standard());
                        if (!plan.Success) throw new Exception("baseline=" + baseline + " m=" + multiplier + " failed: " + plan.Failure);
                        double error = Math.Abs(plan.PlannedWidth - (double)baseline * multiplier);
                        if (error > 4.0 + 1e-9) throw new Exception("error " + error + " at baseline=" + baseline + " m=" + multiplier);
                        int sum = 0;
                        for (int i = 0; i < plan.Paddings.Length; i++) sum += Candidates.Standard()[plan.Paddings[i]].Width;
                        if (sum != plan.AddedWidth) throw new Exception("paddings sum mismatch");
                    }
                }
            });

            Case.Run("input ordering does not change the plan", () =>
            {
                var candidates = Candidates.Standard();
                candidates.Add(new MapWidthCandidate("Other Forest", 8, false));
                candidates.Add(new MapWidthCandidate("Other Clearing", 20, true));
                var reversed = new List<MapWidthCandidate>(candidates);
                reversed.Reverse();
                foreach (var (baseline, seamCount) in new[] { (60, 1), (352, 3) })
                {
                    MapWidthPlan basePlan = MapWidthPlanner.Plan(baseline, 2f, candidates, seamCount);
                    MapWidthPlan other = MapWidthPlanner.Plan(baseline, 2f, reversed, seamCount);
                    Check.True(basePlan.Success && other.Success, "both plans succeed");
                    Check.Equal(basePlan.AddedWidth, other.AddedWidth, "same added width");
                    Check.True(basePlan.Paddings.Select(i => candidates[i].Key)
                        .SequenceEqual(other.Paddings.Select(i => reversed[i].Key)), "same padding keys in the same order");
                }
            });

            Case.Run("normal big island at the cap is not rejected by a small limit", () =>
            {
                // W0 = 2^19（远超任何正常岛），2x 目标恰在上限内：必须成功而不是被小上限挡掉。
                var candidates = Candidates.Standard();
                MapWidthPlan plan = MapWidthPlanner.Plan(1 << 19, 2f, candidates);
                Check.True(plan.Success, "baseline at half cap must still plan: " + plan.Failure);
                Check.Equal(1 << 19, plan.AddedWidth, "exact at cap");
                Check.Equal(MapWidthPlanner.MaxTotalWidth, plan.PlannedWidth, "cap is inclusive");
                Check.Equal(1 << 19, plan.Paddings.Sum(i => candidates[i].Width), "exact padding sum at cap");
            });

            Case.Run("no candidates fails", () =>
            {
                Check.Equal("no-candidates",
                    MapWidthPlanner.Plan(100, 2f, new List<MapWidthCandidate>()).Failure, "empty candidate list");
                var invalid = new List<MapWidthCandidate>
                {
                    new MapWidthCandidate("zero|5|0", 0, true),
                    new MapWidthCandidate("neg|5|-8", -8, true),
                    new MapWidthCandidate("huge|5|" + (MapWidthPlanner.MaxTotalWidth + 1), MapWidthPlanner.MaxTotalWidth + 1, true),
                };
                Check.Equal("no-candidates", MapWidthPlanner.Plan(100, 2f, invalid).Failure, "all invalid candidates");
            });

            Case.Run("invalid candidates are ignored, valid ones still used", () =>
            {
                var mixed = new List<MapWidthCandidate>
                {
                    new MapWidthCandidate("zero|5|0", 0, true),
                    new MapWidthCandidate("Clearing Small_Blocks|5|12", 12, true),
                };
                MapWidthPlan plan = MapWidthPlanner.Plan(100, 1.24f, mixed);
                Check.True(plan.Success, "valid candidate remains");
                Check.Equal(24, plan.AddedWidth, "12+12");
                foreach (int index in plan.Paddings) Check.Equal(12, mixed[index].Width, "only the valid width");
            });

            Case.Run("seam assignment is deterministic round robin", () =>
            {
                int[] slots = MapWidthPlanner.AssignSeams(7, 3);
                Check.Equal(7, slots.Length, "slot count");
                for (int i = 0; i < slots.Length; i++) Check.Equal(i % 3, slots[i], "slot " + i);
                Check.Equal(0, MapWidthPlanner.AssignSeams(0, 5).Length, "no paddings");
                bool threw = false;
                try { MapWidthPlanner.AssignSeams(3, 0); }
                catch (ArgumentOutOfRangeException) { threw = true; }
                Check.True(threw, "zero seams must throw");
            });

            Case.Run("distribution balances each terrain type, preserving its order and filtering invalid blocks", () =>
            {
                var candidates = new[]
                {
                    new MapWidthCandidate("Forest A", 8, false),
                    new MapWidthCandidate("Forest B", 8, false),
                    new MapWidthCandidate("Forest C", 8, false),
                    new MapWidthCandidate("Clearing A", 12, true),
                    new MapWidthCandidate("Clearing B", 16, true),
                    new MapWidthCandidate("Invalid", 0, false),
                };
                int[][] seams = MapWidthPlanner.DistributeToSeams(
                    new[] { -1, 1, 4, 5, 2, 0, 6, 3, 0, 1 }, candidates, 3);
                Check.Equal(3, seams.Length, "one bucket per seam");
                Check.True(seams[0].SequenceEqual(new[] { 1, 4, 2 }), "first seam has one extra forest and one clearing");
                Check.True(seams[1].SequenceEqual(new[] { 0, 3, 0 }), "second seam has one extra forest and one clearing");
                Check.True(seams[2].SequenceEqual(new[] { 1 }), "third seam gets the last forest");
            });

            Case.Run("scarce forest fills internal gaps before seam edges", () =>
            {
                var candidates = Candidates.Standard();
                int[][] seams = MapWidthPlanner.DistributeToSeams(new[] { 0, 1, 2, 3, 3 }, candidates, 1);
                Check.True(seams[0].SequenceEqual(new[] { 0, 3, 1, 3, 2 }),
                    "two forests separate three clearings even without enough blocks for edge buffers");
            });

            Case.Run("distribution rejects nonpositive seam counts even without padding", () =>
            {
                foreach (int seamCount in new[] { 0, -1 })
                {
                    bool threw = false;
                    try { MapWidthPlanner.DistributeToSeams(Array.Empty<int>(), Candidates.Standard(), seamCount); }
                    catch (ArgumentOutOfRangeException) { threw = true; }
                    Check.True(threw, "seamCount=" + seamCount + " must throw");
                }
            });
        }

        private static int CountClearings(int[] blocks, IReadOnlyList<MapWidthCandidate> candidates)
        {
            int count = 0;
            foreach (int index in blocks)
                if (candidates[index].IsClearing) count++;
            return count;
        }

        private static void AssertForestBuffers(int[] blocks, IReadOnlyList<MapWidthCandidate> candidates, int minInteriorWidth)
        {
            bool seenClearing = false;
            int forestWidth = 0;
            foreach (int index in blocks)
            {
                MapWidthCandidate block = candidates[index];
                if (!block.IsClearing)
                {
                    forestWidth += block.Width;
                    continue;
                }
                Check.True(forestWidth >= (seenClearing ? minInteriorWidth : 8),
                    "a clearing must have enough preceding forest, got " + forestWidth);
                seenClearing = true;
                forestWidth = 0;
            }
            Check.True(!seenClearing || forestWidth >= 8, "trailing forest buffer");
        }
    }
}
