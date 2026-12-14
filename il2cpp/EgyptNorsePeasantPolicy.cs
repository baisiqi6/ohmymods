using System;

namespace KingdomEnhancedMod;

internal static class EgyptNorsePeasantPolicy
{
    internal const float EgyptNorseCivilianScaleY = 1.10f;

    internal sealed class PromotionSequence
    {
        private int _holderId;
        private bool _nextUsesNorse = true;

        internal bool NextUsesNorse(int holderId)
        {
            if (_holderId != holderId)
            {
                _holderId = holderId;
                _nextUsesNorse = true;
            }
            return _nextUsesNorse;
        }

        internal void Complete(int holderId, bool expectedNorse, bool? resultIsNorse)
        {
            if (holderId == _holderId && _nextUsesNorse == expectedNorse && resultIsNorse == expectedNorse)
                _nextUsesNorse = !_nextUsesNorse;
        }
    }

    internal static int ComputeBackfillCount(int norseCount, int egyptCount)
        => Math.Max(0, (norseCount + egyptCount) / 2 - norseCount);

    internal static bool IsIdleCandidate(bool enabled, bool inert, bool grabbed, bool stationary,
        bool stunned, bool hasTarget, bool petrified, bool embarked, bool boarding, bool hasPurchasedCareer,
        int gotoState)
        => enabled && !inert && !grabbed && !stationary && !stunned && !hasTarget
            && !petrified && !embarked && !boarding && !hasPurchasedCareer && gotoState is 0 or 1;

    internal static int CompareCandidates(float leftX, int leftId, float rightX, int rightId)
    {
        int positionOrder = leftX.CompareTo(rightX);
        return positionOrder != 0 ? positionOrder : leftId.CompareTo(rightId);
    }
}
