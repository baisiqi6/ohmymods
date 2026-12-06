using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal static class ToolAssignmentPolicy
{
    internal const int MinimumCarrierCount = 32;
    internal const int MaximumScore = 10000;

    internal readonly record struct Candidate(float X, bool GlobalRange);
    internal readonly record struct Carrier(float X, float SpotRange);
    internal readonly record struct Assignment(int[] Targets, int CandidateCount, int EligibleCount, int ScoreCalls);

    internal delegate bool ReadDroppable(int index, out Candidate? candidate);
    internal delegate bool ReadCarrier(int index, out Carrier carrier);

    internal static bool ShouldReplace(int carrierCount) => carrierCount >= MinimumCarrierCount;

    internal static bool IsExcluded(bool fake, string tag) => fake || tag is
        "Currency" or "HermitBaker" or "HermitBallista" or "HermitFire" or "HermitHorn"
        or "HermitHorsekeeper" or "HermitKnight" or "HermitDemolisher" or "Persephone" or "Dog";

    internal static bool IsGlobalRange(string tag) => tag == "PapyrusScroll";

    internal static bool TryAssign(
        int carrierCount,
        int droppableCount,
        ReadDroppable readDroppable,
        ReadCarrier readCarrier,
        Func<int, int, int> calculateScore,
        Func<int, int, Func<int, int, int>, int[]> solve,
        out Assignment assignment)
    {
        assignment = default;
        if (!ShouldReplace(carrierCount))
            return false;

        var candidates = new List<(int Index, Candidate Drop)>();
        bool hasLocalCandidate = false;
        for (int i = 0; i < droppableCount; i++)
        {
            if (!readDroppable(i, out Candidate? candidate))
                return false;
            if (candidate is Candidate drop)
            {
                candidates.Add((i, drop));
                hasLocalCandidate |= !drop.GlobalRange && float.IsFinite(drop.X);
            }
        }

        // -1 denotes the null target that the registrar applies to an unassigned carrier.
        var targets = new int[carrierCount];
        Array.Fill(targets, -1);
        if (candidates.Count == 0)
        {
            assignment = new Assignment(targets, 0, 0, 0);
            return true;
        }
        if (candidates.Count > carrierCount)
            return false;

        var carriers = new Carrier[carrierCount];
        for (int i = 0; i < carrierCount; i++)
            if (!readCarrier(i, out carriers[i]))
                return false;

        // For a single candidate the direct range scan is linear, including best-carrier selection.
        (float X, int Index)[] sorted = null;
        int sortedCount = 0;
        float maxRange = 0;
        var unordered = new List<int>();
        if (candidates.Count > 1 && hasLocalCandidate)
        {
            sorted = new (float X, int Index)[carrierCount];
            for (int i = 0; i < carriers.Length; i++)
            {
                Carrier carrier = carriers[i];
                if (!float.IsFinite(carrier.X) || !float.IsFinite(carrier.SpotRange))
                    unordered.Add(i);
                else if (carrier.SpotRange >= 0f)
                {
                    sorted[sortedCount++] = (carrier.X, i);
                    maxRange = MathF.Max(maxRange, carrier.SpotRange);
                }
            }
            Array.Sort(sorted, 0, sortedCount);
        }

        var eligible = new List<(int Index, int[] Scores)>();
        var scored = new List<(int Carrier, int Score)>();
        int scoreCalls = 0;
        foreach (var (dropIndex, drop) in candidates)
        {
            scored.Clear();
            bool hasEligibleScore = false;
            if (sorted == null || drop.GlobalRange || !float.IsFinite(drop.X))
            {
                for (int i = 0; i < carrierCount; i++)
                    ScoreIfInRange(i);
            }
            else
            {
                int start = FindRangeBoundary(sorted, sortedCount, drop.X, maxRange, lower: true);
                int end = FindRangeBoundary(sorted, sortedCount, drop.X, maxRange, lower: false);
                for (int i = start; i < end; i++)
                    ScoreIfInRange(sorted[i].Index);
                foreach (int i in unordered)
                    ScoreIfInRange(i);
            }

            if (hasEligibleScore)
            {
                var row = new int[carrierCount];
                Array.Fill(row, int.MaxValue);
                foreach (var (carrierIndex, score) in scored)
                    row[carrierIndex] = score;
                eligible.Add((dropIndex, row));
            }

            void ScoreIfInRange(int carrierIndex)
            {
                Carrier carrier = carriers[carrierIndex];
                // Keep unordered comparisons eligible, as in the native distance gate.
                if (!drop.GlobalRange && MathF.Abs(drop.X - carrier.X) > carrier.SpotRange)
                    return;

                int score = calculateScore(carrierIndex, dropIndex);
                scoreCalls++;
                scored.Add((carrierIndex, score));
                hasEligibleScore |= score < MaximumScore;
            }
        }

        if (eligible.Count == 1)
        {
            var (dropIndex, scores) = eligible[0];
            int minimum = MaximumScore;
            int best = -1;
            for (int i = 0; i < scores.Length; i++)
            {
                if (scores[i] < minimum)
                {
                    minimum = scores[i];
                    best = i;
                }
            }
            targets[best] = dropIndex;
        }
        else if (eligible.Count > 1)
        {
            int[] carriersByTool = solve(eligible.Count, carrierCount, (tool, carrier) => eligible[tool].Scores[carrier]);
            if (carriersByTool == null || carriersByTool.Length != eligible.Count)
                return false;

            for (int tool = 0; tool < eligible.Count; tool++)
            {
                int carrier = carriersByTool[tool];
                var (dropIndex, scores) = eligible[tool];
                if ((uint)carrier < (uint)carrierCount && scores[carrier] < MaximumScore && targets[carrier] == -1)
                    targets[carrier] = dropIndex;
            }
        }

        assignment = new Assignment(targets, candidates.Count, eligible.Count, scoreCalls);
        return true;
    }

    private static int FindRangeBoundary(
        (float X, int Index)[] sorted, int count, float dropX, float range, bool lower)
    {
        int start = 0;
        int end = count;
        while (start < end)
        {
            int mid = start + (end - start) / 2;
            float x = sorted[mid].X;
            // Use the native rounded subtraction even for the search bounds. Computing
            // dropX +/- range can exclude pairs at a floating-point rounding boundary.
            bool far = MathF.Abs(dropX - x) > range;
            bool beforeBoundary = lower ? x < dropX && far : x <= dropX || !far;
            if (beforeBoundary)
                start = mid + 1;
            else
                end = mid;
        }
        return start;
    }
}
