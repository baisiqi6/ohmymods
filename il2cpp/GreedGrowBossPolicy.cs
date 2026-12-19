using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal static class GreedGrowBossPolicy
{
    internal const int MaxConcurrentTransforms = 3;
    internal const int MaxEvaluatedTrolls = 4096;
    internal const int FrameCount = 18;
    internal const int FramesPerSecond = 10;
    internal const float Duration = (float)FrameCount / FramesPerSecond;
    internal const byte WireKindTransform = 1;
    internal const int WireBytes = 6;

    internal static float ComputeChance(int day, int startDay, int maxChancePercent, bool isBloodMoon)
    {
        if (day < startDay) return 0f;
        float cap = Math.Clamp(maxChancePercent, 1, 20);
        float progress = Math.Min((long)day - startDay, 40) / 40f;
        float percent = 1f + (cap - 1f) * progress;
        if (isBloodMoon) percent = Math.Min(percent * 1.5f, 25f);
        return percent / 100f;
    }

    internal static bool CanEvaluateHit(int previousHitPoints, int appliedDamage, bool hasMask,
        bool friendly, bool retreating, bool selfDamage, bool fatalDamage, bool hasLoot, int activeTransforms,
        bool playerControlled = false)
    {
        if (friendly || playerControlled || retreating || selfDamage || fatalDamage || hasLoot
            || previousHitPoints <= 0 || appliedDamage <= 0 || activeTransforms >= MaxConcurrentTransforms)
            return false;

        int remaining = previousHitPoints - appliedDamage;
        return hasMask
            ? previousHitPoints > 1 && remaining <= 1
            : previousHitPoints == 1 && remaining <= 0;
    }

    internal static int ComputeFrameIndex(float elapsed)
    {
        if (!(elapsed >= 0f && elapsed < Duration)) return -1;
        return Math.Min((int)(elapsed * FramesPerSecond), FrameCount - 1);
    }

    internal static bool TryEncodeTransform(Span<byte> payload, int netId, sbyte facingSign)
    {
        if (payload.Length != WireBytes || !IsValidTransform(netId, facingSign)) return false;
        BinaryPrimitives.WriteInt32LittleEndian(payload, netId);
        payload[4] = unchecked((byte)facingSign);
        payload[5] = 0;
        return true;
    }

    internal static bool TryDecodeTransform(ReadOnlySpan<byte> payload, out int netId, out sbyte facingSign)
    {
        netId = 0;
        facingSign = 0;
        if (payload.Length != WireBytes || payload[5] != 0) return false;
        int id = BinaryPrimitives.ReadInt32LittleEndian(payload);
        sbyte sign = unchecked((sbyte)payload[4]);
        if (!IsValidTransform(id, sign)) return false;
        netId = id;
        facingSign = sign;
        return true;
    }

    private static bool IsValidTransform(int netId, sbyte facingSign)
        => netId is >= 1 and <= short.MaxValue && facingSign is -1 or 1;

    internal sealed class EvaluationTracker
    {
        private readonly LinkedList<int> _fifo = new();
        private readonly Dictionary<int, LinkedListNode<int>> _evaluated = new();

        internal bool TryMarkEvaluated(int trollId)
        {
            if (_evaluated.ContainsKey(trollId)) return false;
            if (_evaluated.Count == MaxEvaluatedTrolls) Reset(_fifo.First.Value);
            _evaluated.Add(trollId, _fifo.AddLast(trollId));
            return true;
        }

        internal void Reset(int trollId)
        {
            if (_evaluated.Remove(trollId, out var node)) _fifo.Remove(node);
        }

        internal void Clear()
        {
            _evaluated.Clear();
            _fifo.Clear();
        }
    }
}
