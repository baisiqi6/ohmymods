using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal readonly struct ZhugePlacementRange
{
    internal readonly float MinX, MaxX;

    internal ZhugePlacementRange(float minX, float maxX) => (MinX, MaxX) = (minX, maxX);
}

internal enum ZhugeCottagePlacementMode { None, Strict, ForestFallback }

internal static class ZhugeCottagePlacementPlanner
{
    internal const float AltarShopSpacing = 2.5f;
    internal const float ForestTreePreferredClearance = 1.25f;
    private const float CottageHalfWidth = ZhugeAtlasContract.CottageCellWidth / ZhugeAtlasContract.PixelsPerUnit / 2f;
    private const float AltarHalfWidth = ZhugeAtlasContract.AltarCellWidth / ZhugeAtlasContract.PixelsPerUnit / 2f;

    // Include gates, walls, farmhouses, camps, mount landmarks, statues, wharfs and existing huts as ranges.
    // overlapsPayables takes the center and half width and applies PayableManager's native exclusions.
    internal static bool TryPlaceCottage(int land, bool unlocked, float campfireX, float minX, float maxX,
        IReadOnlyList<ZhugePlacementRange> landmarks, Func<float, float, bool> overlapsPayables, out float x)
    {
        x = 0f;
        if (unlocked || land <= 0 || !float.IsFinite(campfireX)) return false;

        // Favor the woods away from the camp. Scan both sides before moving farther out.
        return TryPlace(campfireX, 14f, minX, maxX, CottageHalfWidth, preferRight: (land & 1) != 0,
            landmarks, overlapsPayables, null, out x);
    }

    internal static bool TryPlaceCottage(int land, bool unlocked, float campfireX, float minX, float maxX,
        IReadOnlyList<ZhugePlacementRange> strictLandmarks, Func<float, float, bool> overlapsStrictPayables,
        IReadOnlyList<ZhugePlacementRange> forestLandmarks, Func<float, float, bool> overlapsForestPayables,
        IReadOnlyList<float> treeXs, out float x, out ZhugeCottagePlacementMode mode, out float nearestTreeDistance)
    {
        x = 0f;
        mode = ZhugeCottagePlacementMode.None;
        nearestTreeDistance = float.PositiveInfinity;
        if (unlocked || land <= 0 || !float.IsFinite(campfireX)) return false;

        if (overlapsStrictPayables != null && TryPlace(campfireX, 14f, minX, maxX, CottageHalfWidth,
            preferRight: (land & 1) != 0, strictLandmarks, overlapsStrictPayables, null, out x))
        {
            mode = ZhugeCottagePlacementMode.Strict;
            nearestTreeDistance = NearestTreeDistance(x, treeXs);
            return true;
        }

        if (!float.IsFinite(minX) || !float.IsFinite(maxX) || maxX <= minX || overlapsForestPayables == null)
            return false;

        int dir = (land & 1) != 0 ? 1 : -1;
        float limit = Math.Max(campfireX - minX, maxX - campfireX);
        float bestX = 0f, bestDistance = -1f;
        for (float offset = 14f; offset <= limit && offset + 0.5f > offset; offset += 0.5f)
        {
            if (Consider(campfireX + dir * offset) || Consider(campfireX - dir * offset)) break;
        }
        if (bestDistance < 0f) return false;
        x = bestX;
        mode = ZhugeCottagePlacementMode.ForestFallback;
        nearestTreeDistance = bestDistance;
        return true;

        bool Consider(float candidate)
        {
            if (!(candidate - CottageHalfWidth > minX && candidate + CottageHalfWidth < maxX)
                || !ClearsObstacles(candidate, CottageHalfWidth, forestLandmarks, overlapsForestPayables)) return false;

            float distance = NearestTreeDistance(candidate, treeXs);
            if (distance > bestDistance)
            {
                bestX = candidate;
                bestDistance = distance;
            }
            return distance >= ForestTreePreferredClearance;
        }
    }

    private static float NearestTreeDistance(float x, IReadOnlyList<float> treeXs)
    {
        float distance = float.PositiveInfinity;
        for (int i = 0; treeXs != null && i < treeXs.Count; i++)
            if (float.IsFinite(treeXs[i])) distance = Math.Min(distance, Math.Abs(x - treeXs[i]));
        return distance;
    }

    internal static bool TryPlaceAltar(int land, bool unlocked, float campfireX, float minX, float maxX,
        float? heroShopX, float? musketeerShopX, float? heavyShieldShopX,
        IReadOnlyList<ZhugePlacementRange> landmarks, Func<float, float, bool> overlapsPayables, out float x)
    {
        x = 0f;
        if (!unlocked || land < 0 || !float.IsFinite(campfireX)) return false;

        return TryPlace(campfireX, 2.5f, minX, maxX, AltarHalfWidth, preferRight: true, landmarks,
            overlapsPayables, candidate => FarFromShop(candidate, campfireX - 3f)
                && FarFromShop(candidate, heroShopX) && FarFromShop(candidate, musketeerShopX)
                && FarFromShop(candidate, heavyShieldShopX), out x);
    }

    private static bool FarFromShop(float x, float? shopX)
        => !shopX.HasValue || MathF.Abs(x - shopX.Value) >= AltarShopSpacing;

    internal static bool TryPlacePavilion(int land, bool unlocked, float campfireX, float minX, float maxX,
        float? townLeftX, float? townRightX, IReadOnlyList<float> shopXs, IReadOnlyList<ZhugePlacementRange> landmarks,
        Func<float, float, bool> overlapsPayables, out float x)
        => TryPlacePavilion(land, unlocked, campfireX, minX, maxX, townLeftX, townRightX, shopXs, landmarks,
            overlapsPayables, out x, out _);

    internal static bool TryPlacePavilion(int land, bool unlocked, float campfireX, float minX, float maxX,
        float? townLeftX, float? townRightX, IReadOnlyList<float> shopXs, IReadOnlyList<ZhugePlacementRange> landmarks,
        Func<float, float, bool> overlapsPayables, out float x, out float placedHalfWidth)
    {
        x = placedHalfWidth = 0f;
        if (!unlocked || land < 0 || !float.IsFinite(campfireX) || !float.IsFinite(minX)
            || !float.IsFinite(maxX) || minX >= maxX || overlapsPayables == null) return false;

        if (!HasTown(townLeftX, townRightX)) return false;
        float left = Math.Max(minX, townLeftX.Value), right = Math.Min(maxX, townRightX.Value);
        float first = left + ZhugeAtlasContract.PavilionBuildingHalfWidth;
        float last = right - ZhugeAtlasContract.PavilionBuildingHalfWidth;
        if (first > last) return false;
        float anchor = Math.Clamp(campfireX, first, last);

        foreach (float halfWidth in new[]
        {
            ZhugeAtlasContract.PavilionExclusionHalfWidth,
            ZhugeAtlasContract.PavilionBuildingHalfWidth,
        })
        {
            if (!TryWidth(halfWidth, out x)) continue;
            placedHalfWidth = halfWidth;
            return true;
        }
        return false;

        bool TryWidth(float halfWidth, out float candidate)
        {
            candidate = 0f;
            float shopClearance = halfWidth + ZhugeAtlasContract.NativeShopMinHalfWidth;
            float limit = Math.Max(last - anchor, anchor - first);
            for (float offset = 0f; offset <= limit && offset + 0.5f > offset; offset += 0.5f)
            {
                float rightProbe = anchor + offset, leftProbe = anchor - offset;
                if (Fits(rightProbe)) { candidate = rightProbe; return true; }
                if (offset != 0f && Fits(leftProbe)) { candidate = leftProbe; return true; }
            }

            var blocked = new List<ZhugePlacementRange>();
            for (int i = 0; landmarks != null && i < landmarks.Count; i++)
                AddBlocked(landmarks[i].MinX - halfWidth, landmarks[i].MaxX + halfWidth);
            for (int i = 0; shopXs != null && i < shopXs.Count; i++)
                AddBlocked(shopXs[i] - shopClearance, shopXs[i] + shopClearance);
            blocked.Sort((a, b) => a.MinX.CompareTo(b.MinX));

            // Sweep the union of closed obstacle ranges, keeping town edges only where uncovered.
            var gaps = new List<(float Low, float High, bool OpenLow, bool OpenHigh)>();
            float gapLow = first;
            bool openLow = false;
            foreach (var range in blocked)
            {
                if (gapLow < range.MinX) gaps.Add((gapLow, range.MinX, openLow, true));
                gapLow = Math.Max(gapLow, range.MaxX);
                openLow = true;
            }
            if (gapLow < last || !openLow) gaps.Add((gapLow, last, openLow, false));

            gaps.Sort((a, b) => GapDistance(a.Low, a.High).CompareTo(GapDistance(b.Low, b.High)));
            foreach (var gap in gaps)
            {
                float inset = Math.Min(0.01f, (gap.High - gap.Low) * 0.25f);
                float lowProbe = gap.Low + inset, highProbe = gap.High - inset;
                float clampedAnchor = Math.Clamp(anchor, gap.OpenLow ? lowProbe : gap.Low,
                    gap.OpenHigh ? highProbe : gap.High);
                if (TryProbe(clampedAnchor, out candidate) || TryProbe((gap.Low + gap.High) * 0.5f, out candidate)
                    || TryProbe(lowProbe, out candidate) || (!gap.OpenLow && TryProbe(gap.Low, out candidate))
                    || TryProbe(highProbe, out candidate) || (!gap.OpenHigh && TryProbe(gap.High, out candidate)))
                    return true;

                bool TryProbe(float probe, out float result)
                {
                    // An inset can round back to a blocked endpoint in a very small gap.
                    result = 0f;
                    if ((gap.OpenLow && probe <= gap.Low) || (gap.OpenHigh && probe >= gap.High) || !Fits(probe))
                        return false;
                    result = probe;
                    return true;
                }
            }
            // Shop clearance permits touching an exact boundary, even in a single-point gap.
            for (int i = 0; shopXs != null && i < shopXs.Count; i++)
            {
                float leftEdge = shopXs[i] - shopClearance, rightEdge = shopXs[i] + shopClearance;
                if (Fits(leftEdge)) { candidate = leftEdge; return true; }
                if (Fits(rightEdge)) { candidate = rightEdge; return true; }
            }
            return false;

            void AddBlocked(float low, float high)
            {
                low = Math.Max(first, low);
                high = Math.Min(last, high);
                if (low <= high) blocked.Add(new ZhugePlacementRange(low, high));
            }

            float GapDistance(float low, float high) => Math.Abs(anchor - Math.Clamp(anchor, low, high));

            bool Fits(float probe) => probe >= first && probe <= last && AwayFromShops(probe)
                && ClearsObstacles(probe, halfWidth, landmarks, overlapsPayables);

            bool AwayFromShops(float candidate)
            {
                for (int i = 0; shopXs != null && i < shopXs.Count; i++)
                    if (!float.IsFinite(shopXs[i]) || !(MathF.Abs(candidate - shopXs[i]) >= shopClearance)) return false;
                return true;
            }
        }
    }

    internal static bool PavilionOverlapsAnyRange(float pavilionX, float pavilionHalfWidth,
        IReadOnlyList<ZhugePlacementRange> obstacles, float epsilon = 1e-3f)
    {
        if (!float.IsFinite(pavilionX) || !(pavilionHalfWidth > 0f) || obstacles == null) return false;
        foreach (var obstacle in obstacles)
            if (obstacle.MinX < obstacle.MaxX
                && pavilionX - pavilionHalfWidth + epsilon < obstacle.MaxX
                && pavilionX + pavilionHalfWidth - epsilon > obstacle.MinX)
                return true;
        return false;
    }

    private static bool HasTown(float? left, float? right)
        => left.HasValue && right.HasValue && float.IsFinite(left.Value) && float.IsFinite(right.Value)
            && left.Value < right.Value;

    internal static bool PavilionInsideTown(float? townLeftX, float? townRightX, float pavilionX)
        => HasTown(townLeftX, townRightX)
            && pavilionX - ZhugeAtlasContract.PavilionBuildingHalfWidth >= townLeftX.Value - 1e-4f
            && pavilionX + ZhugeAtlasContract.PavilionBuildingHalfWidth <= townRightX.Value + 1e-4f;

    internal static bool PavilionWallEligible(bool sameLayer, bool activeInHierarchy, bool isIntact,
        bool includeScaffolding, bool underConstruction)
        => sameLayer && ((activeInHierarchy && isIntact) || (includeScaffolding && underConstruction));

    internal static float? PavilionRetentionWallX(int sideSign, float? found, float border, float unwalledBorder,
        bool hasOuterWall)
        => !hasOuterWall && (!found.HasValue || (sideSign < 0 ? border < found.Value : border > found.Value))
            && MathF.Abs(border - unwalledBorder) > 0.01f ? border : found;

    private static bool TryPlace(float center, float initialOffset, float minX, float maxX, float halfWidth,
        bool preferRight, IReadOnlyList<ZhugePlacementRange> landmarks, Func<float, float, bool> overlapsPayables,
        Func<float, bool> extraClearance, out float x)
    {
        x = 0f;
        if (!float.IsFinite(minX) || !float.IsFinite(maxX) || maxX <= minX || overlapsPayables == null) return false;

        int dir = preferRight ? 1 : -1;
        float limit = Math.Max(center - minX, maxX - center);
        for (float offset = initialOffset; offset <= limit && offset + 0.5f > offset; offset += 0.5f)
        {
            float first = center + dir * offset;
            float second = center - dir * offset;
            if (Fits(first)) { x = first; return true; }
            if (offset != 0f && Fits(second)) { x = second; return true; }
        }
        return false;

        bool Fits(float candidate)
        {
            float left = candidate - halfWidth, right = candidate + halfWidth;
            if (left <= minX || right >= maxX || (extraClearance != null && !extraClearance(candidate))) return false;
            return ClearsObstacles(candidate, halfWidth, landmarks, overlapsPayables);
        }
    }

    private static bool ClearsObstacles(float candidate, float halfWidth, IReadOnlyList<ZhugePlacementRange> landmarks,
        Func<float, float, bool> overlapsPayables)
    {
        float left = candidate - halfWidth, right = candidate + halfWidth;
        for (int i = 0; landmarks != null && i < landmarks.Count; i++)
        {
            var obstacle = landmarks[i];
            if (left < obstacle.MaxX && right > obstacle.MinX) return false;
        }
        return !overlapsPayables(candidate, halfWidth);
    }

#if !ZHUGE_CORE_ONLY
    internal static bool OverlapsPayables(PayableManager manager, float center, float halfWidth, bool ignoreTrees = false)
        => manager == null || manager.OverlapsAnyExclusions(center, halfWidth, ignoreTrees);
#endif
}

internal enum ZhugeVisitPayment { Ignored, CancelAndRefund, VisitAccepted, Unlocked }

internal sealed class ZhugeThreeVisitsReceipt
{
    internal const int Price = 1;
    internal const int RequiredVisits = 3;
#if !ZHUGE_CORE_ONLY
    internal const CurrencyType Currency = CurrencyType.Gems;
#endif

    internal long Payer { get; private set; }
    private ZhugeCampaignRecord _record;
    private int _armedAtVisit;
    private bool _settled;

    internal bool TryArm(ZhugeCampaignRecord record, long payer, bool canPay)
    {
        if (!canPay || record == null || record.Unlocked || payer == 0 || Payer != 0) return false;
        Payer = payer;
        _record = record;
        _armedAtVisit = record.Visits;
        return true;
    }

    // Only call for this payable's native completion. Keep the settled receipt until the callback unwinds.
    internal ZhugeVisitPayment Consume(ZhugeCampaignRecord record, long payer, bool completed, int gems, bool canPay)
    {
        if (payer == 0 || !completed) return ZhugeVisitPayment.Ignored;
        if (Payer != payer) return gems > 0 ? ZhugeVisitPayment.CancelAndRefund : ZhugeVisitPayment.Ignored;
        if (_settled) return ZhugeVisitPayment.Ignored;
        _settled = true;
        if (!canPay || !ReferenceEquals(_record, record) || record.Unlocked || record.Visits != _armedAtVisit
            || gems != Price) return ZhugeVisitPayment.CancelAndRefund;
        record.Visits++;
        return record.Unlocked ? ZhugeVisitPayment.Unlocked : ZhugeVisitPayment.VisitAccepted;
    }

    internal ZhugeVisitPayment Cancel(long payer)
    {
        if (payer == 0 || Payer != payer || _settled) return ZhugeVisitPayment.Ignored;
        _settled = true;
        return ZhugeVisitPayment.CancelAndRefund;
    }

    internal void Reset()
    {
        Payer = 0;
        _record = null;
        _settled = false;
    }
}

internal static class ZhugeCottageAnimation
{
    private static readonly float[] DoorFrameSeconds = { 0.12f, 0.09f, 0.09f, 0.16f };
    internal const float ExitStepSeconds = 0.16f;
    internal static readonly float ExitStartSeconds = DoorFrameSeconds[0] + DoorFrameSeconds[1] + DoorFrameSeconds[2];
    internal static readonly float ExitEndSeconds = ExitStartSeconds + 4 * ExitStepSeconds;

    // A negative elapsed time displays the settled state, including on load after the third visit.
    internal static int CottageFrame(int visits, float elapsed = -1f)
    {
        if (visits < ZhugeThreeVisitsReceipt.RequiredVisits) return Math.Clamp(visits, 0, 2);
        if (elapsed < 0f) return 7;
        for (int i = 0; i < DoorFrameSeconds.Length; i++)
        {
            if (elapsed < DoorFrameSeconds[i]) return 3 + i;
            elapsed -= DoorFrameSeconds[i];
        }
        return 7;
    }

    internal static int ExitDoorFrame(float elapsed)
        => elapsed >= ExitStartSeconds && elapsed < ExitEndSeconds
            ? 28 + Math.Clamp((int)((elapsed - ExitStartSeconds) / ExitStepSeconds), 0, 3) : -1;
}

internal enum ZhugeKongmingAction { Idle, Fan, Stroll, Stargaze, DispatchWave, EastWindChant, ExitDoor }

internal sealed class ZhugeKongmingActorState
{
    internal const float DispatchRange = 2.5f;
    internal const float DispatchCooldown = 12f;
    internal const float MinimumRest = 5f;
    internal const float MaximumRest = 12f;
    internal const float RestFraction = 0.75f;

    private readonly float _anchorX;
    private readonly float _minWalkOffsetX, _maxWalkOffsetX;
    private uint _random;
    private float _elapsed, _duration, _restSeconds, _dispatchRemaining, _strollFrom, _strollTo;
    private int _nextAmbient;
    private bool _wavedThisPass;

    internal ZhugeKongmingAction Action { get; private set; }
    internal float X { get; private set; }
    internal bool FacingRight { get; private set; } = true;
    internal int Frame { get; private set; }

    internal ZhugeKongmingActorState(float anchorX, uint seed,
        float minWalkOffsetX = ZhugeAtlasContract.PavilionKongmingMinWalkOffsetX,
        float maxWalkOffsetX = ZhugeAtlasContract.PavilionKongmingMaxWalkOffsetX)
    {
        _anchorX = X = anchorX;
        _minWalkOffsetX = minWalkOffsetX;
        _maxWalkOffsetX = maxWalkOffsetX;
        _random = seed == 0 ? 1u : seed;
        BeginRest();
    }

    internal void Tick(float dt, bool eastWindActive, float? liumaX = null, float doorElapsed = -1f)
    {
        if (!(dt > 0f) || !float.IsFinite(dt)) return;

        bool liumaNearby = liumaX.HasValue && MathF.Abs(liumaX.Value - X) <= DispatchRange;
        if (!liumaNearby) _wavedThisPass = false;
        _dispatchRemaining -= dt;

        int exit = ZhugeCottageAnimation.ExitDoorFrame(doorElapsed);
        if (exit >= 0)
        {
            Action = ZhugeKongmingAction.ExitDoor;
            Frame = exit;
            return;
        }
        if (eastWindActive)
        {
            if (Action != ZhugeKongmingAction.EastWindChant) _elapsed = 0f;
            Action = ZhugeKongmingAction.EastWindChant;
            _elapsed = (_elapsed + dt) % 2f;
            Frame = 20 + Math.Min((int)(_elapsed * 2f), 3);
            return;
        }
        if (Action is ZhugeKongmingAction.EastWindChant or ZhugeKongmingAction.ExitDoor) BeginRest();

        if (liumaNearby && !_wavedThisPass && _dispatchRemaining <= 0f && Action != ZhugeKongmingAction.DispatchWave)
        {
            _wavedThisPass = true;
            _dispatchRemaining = DispatchCooldown;
            FacingRight = liumaX.Value >= X;
            Begin(ZhugeKongmingAction.DispatchWave, 1.6f);
        }

        float remaining = Math.Min(dt, 60f);
        while (remaining >= _duration - _elapsed)
        {
            remaining -= _duration - _elapsed;
            _elapsed = _duration;
            UpdatePose();
            if (Action == ZhugeKongmingAction.Idle) BeginAmbient();
            else BeginRest();
        }
        _elapsed += remaining;
        UpdatePose();
    }

    private void BeginRest()
    {
        _random = unchecked(_random * 1664525u + 1013904223u);
        _restSeconds = MinimumRest + (MaximumRest - MinimumRest) * ((_random >> 8) / 16777215f);
        Begin(ZhugeKongmingAction.Idle, _restSeconds);
        Frame = 0;
    }

    private void BeginAmbient()
    {
        var action = (ZhugeKongmingAction)(1 + _nextAmbient);
        _nextAmbient = (_nextAmbient + 1) % 3;
        if (action == ZhugeKongmingAction.Stroll)
        {
            _strollFrom = X;
            _strollTo = _anchorX + (X <= _anchorX ? _maxWalkOffsetX : _minWalkOffsetX);
            FacingRight = _strollTo > X;
        }
        Begin(action, _restSeconds * (1f - RestFraction) / RestFraction);
    }

    private void Begin(ZhugeKongmingAction action, float duration)
        => (Action, _duration, _elapsed) = (action, duration, 0f);

    private void UpdatePose()
    {
        float progress = _elapsed / _duration;
        switch (Action)
        {
            case ZhugeKongmingAction.Idle:
                Frame = (int)(_elapsed / 0.85f) % 4;
                break;
            case ZhugeKongmingAction.Fan:
                Frame = 4 + Math.Min((int)(progress * 4), 3);
                break;
            case ZhugeKongmingAction.Stroll:
                Frame = 8 + Math.Min((int)(progress * 8), 7);
                X = _strollFrom + (_strollTo - _strollFrom) * progress;
                break;
            case ZhugeKongmingAction.Stargaze:
                Frame = 16 + Math.Min((int)(progress * 4), 3);
                break;
            case ZhugeKongmingAction.DispatchWave:
                Frame = 24 + Math.Min((int)(progress * 4), 3);
                break;
        }
    }
}

internal static class ZhugeStargazeAltar
{
    internal const int Price = 10;
#if !ZHUGE_CORE_ONLY
    internal const CurrencyType Currency = CurrencyType.Coins;
#endif

    internal static int Frame(bool ready, bool active, bool coolingDown, float visualSeconds)
        => active ? 4 : coolingDown ? 5 : ready ? 1 + (int)(Math.Max(0f, visualSeconds) % 1.2f / 0.4f) : 0;
}

internal static class ZhugePavilionFrames
{
    internal const int RearCell = 0;
    internal const int FrontCell = 1;

    internal static int DecorCell(float visualSeconds) => Alternate(2, visualSeconds, 1.4f);

    internal static int LeftAltarCell(bool ready, bool active, bool coolingDown, float visualSeconds)
        => active ? Alternate(6, visualSeconds, 0.45f) : ready && !coolingDown ? 5 : 4;

    internal static int RightWorkshopCell(bool workshopUnlocked, bool capacityFull, bool warmHighlight)
        => !workshopUnlocked ? 8 : capacityFull ? 11 : warmHighlight ? 10 : 9;

    private static int Alternate(int first, float seconds, float interval)
        => seconds % (interval * 2f) >= interval ? first + 1 : first;
}
