using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal enum CarrierKind : byte
{
    Unknown = 0,
    Peasant = 1,
    Worker = 2,
    Archer = 3,
    Farmer = 4,
    Knight = 5,
    Berserker = 6,
    JavelinThrower = 7
}

internal static class ToolAssignmentPolicy
{
    internal const int MinimumCarrierCount = 1;
    internal const int MaximumScore = 10000;

    internal readonly record struct Candidate(float X, bool GlobalRange, bool NeedsWallPenalty = false, string Tag = null);
    internal readonly record struct Carrier(float X, float SpotRange, float StateChangePenalty = 0f, bool WallExempt = false);
    internal readonly record struct Assignment(
        int[] Targets, int CandidateCount, int EligibleCount, int CanPickupCalls, int FallbackScoreCalls, int DangerCount);

    internal readonly struct DangerAxis
    {
        private readonly float[] _positions;

        // Takes ownership of the snapshot array.
        internal DangerAxis(float[] positions)
        {
            _positions = positions;
            Array.Sort(_positions);
            HasNaN = Count != 0 && float.IsNaN(_positions[0]);
        }

        internal int Count => _positions?.Length ?? 0;
        internal bool HasNaN { get; }

        internal bool HasAnyInRange(float startX, float endX)
        {
            if (HasNaN)
                return true;
            int count = Count;
            if (count == 0)
                return false;

            float lo = MathF.Min(startX, endX);
            float hi = MathF.Max(startX, endX);
            int start = 0;
            int end = count;
            while (start < end)
            {
                int mid = start + (end - start) / 2;
                if (_positions[mid] < lo)
                    start = mid + 1;
                else
                    end = mid;
            }
            return start < count && _positions[start] <= hi;
        }
    }

    internal readonly record struct DangerWalls(float? LeftIntactX = null, float? RightIntactX = null,
        float? LeftBorderX = null, float? RightBorderX = null)
    {
        internal float ClampEnemyEnd(float dropX, float enemyEnd, float dir)
        {
            if (!float.IsFinite(enemyEnd) || !float.IsFinite(dropX))
                return enemyEnd;
            if ((LeftBorderX is float leftBorder && !(dropX > leftBorder))
                || (RightBorderX is float rightBorder && !(dropX < rightBorder)))
                return enemyEnd;

            if (dir < 0f && LeftIntactX is float leftWall && float.IsFinite(leftWall)
                && leftWall < dropX && enemyEnd < leftWall)
                return leftWall;
            if (dir >= 0f && RightIntactX is float rightWall && float.IsFinite(rightWall)
                && rightWall > dropX && enemyEnd > rightWall)
                return rightWall;
            return enemyEnd;
        }
    }

    internal readonly record struct Dangers(DangerAxis Enemies, DangerAxis Portals, DangerAxis Spawners,
        DangerWalls Walls = default)
    {
        internal bool HasNaN => Enemies.HasNaN || Portals.HasNaN || Spawners.HasNaN;
        internal int Count => Enemies.Count + Portals.Count + Spawners.Count;
    }

    internal delegate bool ReadDroppable(int index, out Candidate? candidate);
    internal delegate bool ReadDangers(out Dangers dangers, out bool kingdomSafe);
    internal delegate bool ReadCarrier(int index, bool checkWallExemption, out Carrier carrier);

    internal static bool ShouldReplace(int carrierCount) => carrierCount >= MinimumCarrierCount;

    internal static bool IsExcluded(bool fake, string tag) => fake || tag is
        "Currency" or "HermitBaker" or "HermitBallista" or "HermitFire" or "HermitHorn"
        or "HermitHorsekeeper" or "HermitKnight" or "HermitDemolisher" or "Persephone" or "Dog";

    internal static bool IsGlobalRange(string tag) => tag == "PapyrusScroll";

    internal static bool CanKindEverPickupTag(CarrierKind kind, string tag) => kind switch
    {
        CarrierKind.Archer => tag == "NpcShield",
        CarrierKind.Farmer => tag == "PapyrusScroll",
        CarrierKind.Knight => tag == "Armor",
        CarrierKind.Berserker => tag == "BerserkerLeaderTool",
        CarrierKind.JavelinThrower => tag == "Javelin",
        CarrierKind.Worker => tag is "NpcShield" or "BerserkerTool" or "PapyrusScroll",
        CarrierKind.Peasant => tag is not ("Bread" or "Cat" or "Crown"),
        _ => true
    };

    private static int KindBit(CarrierKind kind) => 1 << (int)kind;

    internal static bool TryAssign(
        int carrierCount,
        int droppableCount,
        ReadDroppable readDroppable,
        ReadDangers readDangers,
        Func<float, bool> isWithinWalls,
        ReadCarrier readCarrier,
        Func<int, int, bool> canPickup,
        Func<int, int, bool> isTargeting,
        Func<int, int, int> fallbackScore,
        Func<int, int, Func<int, int, int>, int[]> solve,
        out Assignment assignment,
        CarrierKind[] carrierKinds = null)
    {
        assignment = default;
        if (!ShouldReplace(carrierCount))
            return false;

        bool filterKinds = carrierKinds != null && carrierKinds.Length == carrierCount;
        int presentMask = 0;
        int wantedMask = 0;
        if (filterKinds)
        {
            for (int i = 0; i < carrierCount; i++)
                presentMask |= KindBit(carrierKinds[i]);
        }

        var candidates = new List<(int Index, Candidate Drop)>();
        for (int i = 0; i < droppableCount; i++)
        {
            if (!readDroppable(i, out Candidate? candidate))
                return false;
            if (candidate is not Candidate drop)
                continue;

            if (filterKinds)
            {
                int compatibleMask = 0;
                for (CarrierKind kind = CarrierKind.Unknown; kind <= CarrierKind.JavelinThrower; kind++)
                {
                    int bit = KindBit(kind);
                    if ((presentMask & bit) != 0 && CanKindEverPickupTag(kind, drop.Tag))
                        compatibleMask |= bit;
                }
                if (compatibleMask == 0)
                    continue;
                wantedMask |= compatibleMask;
            }
            candidates.Add((i, drop));
        }

        // -1 denotes the null target that the registrar applies to an unassigned carrier.
        var targets = new int[carrierCount];
        Array.Fill(targets, -1);
        if (candidates.Count == 0)
        {
            assignment = new Assignment(targets, 0, 0, 0, 0, 0);
            return true;
        }
        if (!readDangers(out Dangers dangers, out bool kingdomSafe))
            return false;

        bool anyCandidateNeedsWallPenalty = false;
        if (!kingdomSafe)
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                var (index, drop) = candidates[i];
                bool needsWallPenalty = !isWithinWalls(drop.X);
                candidates[i] = (index, drop with { NeedsWallPenalty = needsWallPenalty });
                anyCandidateNeedsWallPenalty |= needsWallPenalty;
            }
        }

        var carriers = new Carrier[carrierCount];
        var sorted = new (float X, int Index)[carrierCount];
        int sortedCount = 0;
        float maxFiniteRange = 0f;
        float minNonPositivePenalty = 0f;
        bool anyWallExemptCarrier = false;
        var unordered = new List<int>();
        for (int i = 0; i < carriers.Length; i++)
        {
            if (filterKinds && (wantedMask & KindBit(carrierKinds[i])) == 0)
                continue;
            if (!readCarrier(i, anyCandidateNeedsWallPenalty, out Carrier carrier))
                return false;

            carriers[i] = carrier;
            if (float.IsFinite(carrier.X) && float.IsFinite(carrier.SpotRange)
                && float.IsFinite(carrier.StateChangePenalty) && carrier.SpotRange >= 0f)
            {
                sorted[sortedCount++] = (carrier.X, i);
                maxFiniteRange = MathF.Max(maxFiniteRange, carrier.SpotRange);
                minNonPositivePenalty = MathF.Min(minNonPositivePenalty, carrier.StateChangePenalty);
                anyWallExemptCarrier |= carrier.WallExempt;
            }
            else
            {
                // Negative finite ranges still participate for PapyrusScroll.
                unordered.Add(i);
            }
        }
        Array.Sort(sorted, 0, sortedCount);

        var eligible = new List<(int Index, int[] Scores)>();
        int matchingLimit = Math.Min(candidates.Count, carrierCount);
        var topK = new PriorityQueue<int, long>(matchingLimit);
        int canPickupCalls = 0;
        int fallbackScoreCalls = 0;
        bool dangerHasNaN = dangers.HasNaN;
        foreach (var (dropIndex, drop) in candidates)
        {
            topK.Clear();
            int[] row = null;
            bool hasEligible = false;
            bool finiteDropX = float.IsFinite(drop.X);
            bool useNativeScores = dangerHasNaN || !finiteDropX;
            if (!finiteDropX)
            {
                for (int i = 0; i < carrierCount; i++)
                    ScoreIfInRange(i, MathF.Abs(drop.X - carriers[i].X));
            }
            else
            {
                foreach (int i in unordered)
                    ScoreIfInRange(i, MathF.Abs(drop.X - carriers[i].X));

                // The endpoints grow outward on each side. If either extreme can
                // overflow, score the in-range tail so native fallback remains reachable.
                bool canPruneScores = !useNativeScores && sortedCount != 0
                    && HasFiniteEnds(drop.X, sorted[0].X) && HasFiniteEnds(drop.X, sorted[sortedCount - 1].X);
                float wallFloor = drop.NeedsWallPenalty && !anyWallExemptCarrier ? 9500f : 0f;
                int right = LowerBound(sorted, sortedCount, drop.X);
                int left = right - 1;
                while (left >= 0 || right < sortedCount)
                {
                    float leftDistance = left >= 0 ? MathF.Abs(drop.X - sorted[left].X) : float.PositiveInfinity;
                    float rightDistance = right < sortedCount ? MathF.Abs(drop.X - sorted[right].X) : float.PositiveInfinity;
                    bool takeLeft = left >= 0 && leftDistance <= rightDistance;
                    float dx = takeLeft ? leftDistance : rightDistance;
                    if (!drop.GlobalRange && dx > maxFiniteRange)
                        break;

                    if (canPruneScores)
                    {
                        float maxBonus = dx < 12f ? -100f : -50f;
                        int intFloor = ClampScore(dx * 20f + wallFloor + maxBonus + minNonPositivePenalty);
                        // Stop once no remaining carrier can reach < MaximumScore when this tool has
                        // no eligible carrier yet, or once K cheaper carriers dominate. A matching
                        // uses at most K carriers, so the other tools cannot occupy all of them.
                        if ((!hasEligible && intFloor >= MaximumScore)
                            || (topK.Count == matchingLimit && intFloor > topK.Peek()))
                            break;
                    }

                    int carrierIndex = takeLeft ? sorted[left--].Index : sorted[right++].Index;
                    ScoreIfInRange(carrierIndex, dx);
                }
            }

            if (hasEligible)
                eligible.Add((dropIndex, row));

            void ScoreIfInRange(int carrierIndex, float dx)
            {
                if (filterKinds && !CanKindEverPickupTag(carrierKinds[carrierIndex], drop.Tag))
                    return;

                Carrier carrier = carriers[carrierIndex];
                // Keep unordered comparisons eligible, as in the native distance gate.
                if (!drop.GlobalRange && dx > carrier.SpotRange)
                    return;

                float dir = GetDangerEnds(drop.X, carrier.X, dx, out float enemyEnd, out float nearbyEnd);
                int score;
                if (useNativeScores || !float.IsFinite(carrier.X) || !float.IsFinite(carrier.StateChangePenalty)
                    || !float.IsFinite(enemyEnd) || !float.IsFinite(nearbyEnd))
                {
                    fallbackScoreCalls++;
                    score = fallbackScore(carrierIndex, dropIndex);
                }
                else
                {
                    enemyEnd = dangers.Walls.ClampEnemyEnd(drop.X, enemyEnd, dir);
                    if (dangers.Enemies.HasAnyInRange(carrier.X, enemyEnd)
                        || dangers.Portals.HasAnyInRange(carrier.X, nearbyEnd)
                        || dangers.Spawners.HasAnyInRange(carrier.X, nearbyEnd))
                        return;

                    canPickupCalls++;
                    if (!canPickup(carrierIndex, dropIndex))
                        return;
                    score = CalculateFiniteScore(carrier, drop, dx, isTargeting(carrierIndex, dropIndex));
                }

                // Retain finite >= MaximumScore entries so multi-tool Hungarian matches
                // native joint-cost trade-offs (such as nighttime outside-wall tools).
                if (score == int.MaxValue)
                    return;
                if (score < MaximumScore)
                    hasEligible = true;
                if (row == null)
                {
                    row = new int[carrierCount];
                    Array.Fill(row, int.MaxValue);
                }
                row[carrierIndex] = score;
                if (topK.Count < matchingLimit)
                    topK.Enqueue(score, -(long)score);
                else if (score < topK.Peek())
                {
                    topK.Dequeue();
                    topK.Enqueue(score, -(long)score);
                }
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
        else if (eligible.Count > 1 && carrierCount == 1)
        {
            int minimum = MaximumScore;
            // Eligible tools retain their original order, so ties keep the smallest drop index.
            foreach (var (dropIndex, scores) in eligible)
            {
                if (scores[0] < minimum)
                {
                    minimum = scores[0];
                    targets[0] = dropIndex;
                }
            }
        }
        else if (eligible.Count > carrierCount)
        {
            int[] toolsByCarrier = solve(carrierCount, eligible.Count, (carrier, tool) => eligible[tool].Scores[carrier]);
            if (toolsByCarrier == null || toolsByCarrier.Length != carrierCount)
                return false;

            var usedTools = new bool[eligible.Count];
            for (int carrier = 0; carrier < carrierCount; carrier++)
            {
                int tool = toolsByCarrier[carrier];
                if ((uint)tool < (uint)eligible.Count && !usedTools[tool]
                    && eligible[tool].Scores[carrier] < MaximumScore)
                {
                    targets[carrier] = eligible[tool].Index;
                    usedTools[tool] = true;
                }
            }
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

        assignment = new Assignment(targets, candidates.Count, eligible.Count, canPickupCalls, fallbackScoreCalls, dangers.Count);
        return true;
    }

    private static bool HasFiniteEnds(float dropX, float carrierX)
    {
        GetDangerEnds(dropX, carrierX, MathF.Abs(dropX - carrierX), out float enemyEnd, out float nearbyEnd);
        return float.IsFinite(enemyEnd) && float.IsFinite(nearbyEnd);
    }

    private static float GetDangerEnds(float dropX, float carrierX, float dx, out float enemyEnd, out float nearbyEnd)
    {
        float dir = dropX - carrierX < 0f ? -1f : 1f;
        enemyEnd = dropX + dir * (dx + 5f);
        nearbyEnd = dropX + dir * 5f;
        return dir;
    }

    private static int CalculateFiniteScore(Carrier carrier, Candidate drop, float dx, bool targeting)
    {
        float score = dx * 20f;
        if (drop.NeedsWallPenalty && !carrier.WallExempt)
            score += 9500f;
        if (targeting)
        {
            score -= 50f;
            if (dx < 12f)
                score -= 50f;
        }
        else
        {
            score += carrier.StateChangePenalty;
        }
        return ClampScore(score);
    }

    private static int ClampScore(float score)
        => score > 0f ? (score >= int.MaxValue ? int.MaxValue : (int)score) : 0;

    private static int LowerBound((float X, int Index)[] sorted, int count, float dropX)
    {
        int start = 0;
        int end = count;
        while (start < end)
        {
            int mid = start + (end - start) / 2;
            if (sorted[mid].X < dropX)
                start = mid + 1;
            else
                end = mid;
        }
        return start;
    }
}
