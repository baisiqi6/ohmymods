using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class CitizenHallRestock
{
    private static readonly Dictionary<IntPtr, (CitizenHousePayable House, bool Sheltered)> Houses = new();
    private static readonly List<IntPtr> Stale = new();
    private static (int Total, int Safe, int Unsheltered, int Max, int Eligible) _counts;
    internal static bool IsReady { get; private set; }
    internal static long Version { get; private set; }
    internal static int TotalCount => _counts.Total;
    internal static int SafeCount => _counts.Safe;
    internal static int UnshelteredSafeCount => _counts.Unsheltered;
    internal static int MaxAvailable => _counts.Max;
    internal static int EligibleCount => _counts.Eligible;

    internal static void Observe(CitizenHousePayable house)
    {
        if (house != null && Houses.TryAdd(house.Pointer, (house, false))) Version++;
    }

    internal static void SetSheltered(CitizenHousePayable house, bool sheltered)
    {
        if (house != null && Houses.TryGetValue(house.Pointer, out var row) && row.Sheltered != sheltered)
        {
            Houses[house.Pointer] = (house, sheltered);
            Version++;
        }
    }

    internal static void Forget(CitizenHousePayable house)
    {
        if (!ReferenceEquals(house, null) && Houses.Remove(house.Pointer)) Version++;
    }

    internal static void ClearAll()
    {
        Houses.Clear();
        Reset();
    }

    internal static void Reset()
    {
        if (IsReady || _counts != default) Version++;
        IsReady = false;
        _counts = default;
    }

    private static bool InLayer(CitizenHousePayable house, Transform layer)
        => house != null && house.enabled && house.gameObject.activeInHierarchy
            && house.gameObject.scene.handle == layer.gameObject.scene.handle
            && house.transform.IsChildOf(layer);

    private static bool IntactWallX(Kingdom kingdom, Side side, out float x)
    {
        x = 0f;
        var wallObject = kingdom.intactWall?[side];
        if (wallObject == null || !wallObject.activeInHierarchy || wallObject.GetComponent<Wall>()?.isIntact != true)
            return false;
        float wallX = wallObject.transform.position.x;
        float borderX = kingdom.GetBorderSideIntact(side);
        x = side == Side.Left ? Math.Max(borderX, wallX) : Math.Min(borderX, wallX);
        return float.IsFinite(x);
    }

    internal static bool TryWallBounds(Kingdom kingdom, out float left, out float right)
    {
        left = right = 0f;
        if (kingdom == null || !kingdom.HasBorderLoaded) return false;
        float center = kingdom.campfirePosition;
        if (!float.IsFinite(center)) return false;
        bool leftOk = IntactWallX(kingdom, Side.Left, out float leftX);
        bool rightOk = IntactWallX(kingdom, Side.Right, out float rightX);
        if (!leftOk && !rightOk) return false;
        left = leftOk ? leftX : center;
        right = rightOk ? rightX : center;
        return float.IsFinite(left) && float.IsFinite(right) && left < right;
    }

    private static bool Inside(CitizenHousePayable house, float left, float right)
    {
        float x = house.transform.position.x;
        return float.IsFinite(x) && x > left && x < right;
    }

    private static bool SpawnSlotInside(CitizenHousePayable house, int available, float left, float right)
    {
        var citizens = house.citizens;
        if (citizens == null || available <= 0 || available > citizens.Count) return false;
        var slot = citizens[available - 1];
        if (slot == null) return false;
        float x = slot.transform.position.x;
        return float.IsFinite(x) && x > left && x < right;
    }

    internal static bool Refresh(Managers managers, bool force)
    {
        var layer = managers?.world?.gameLayer;
        var kingdom = managers?.kingdom;
        if (layer == null || kingdom == null || !kingdom.HasBorderLoaded)
        {
            Reset();
            return false;
        }
        (int Total, int Safe, int Unsheltered, int Max, int Eligible) counts = default;
        bool walls = TryWallBounds(kingdom, out float left, out float right);
        int threshold = ModConfig.AutoRestockCitizenHallsTarget.Value;
        Stale.Clear();
        foreach (var pair in Houses)
        {
            var house = pair.Value.House;
            if (house == null) { Stale.Add(pair.Key); continue; }
            if (!InLayer(house, layer)) continue;
            counts.Total++;
            if (!walls || !Inside(house, left, right)) continue;
            counts.Safe++;
            if (pair.Value.Sheltered) continue;
            counts.Unsheltered++;
            int available = house._numberOfAvailableCitizens;
            counts.Max = Math.Max(counts.Max, available);
            if (available >= threshold && SpawnSlotInside(house, available, left, right)) counts.Eligible++;
        }
        for (int i = 0; i < Stale.Count; i++) Houses.Remove(Stale[i]);
        Stale.Clear();
        if (!IsReady || _counts != counts) Version++;
        _counts = counts;
        return IsReady = true;
    }

    internal static void GetPayables(List<Payable> output)
    {
        output.Clear();
        if (!IsReady) return;
        foreach (var row in Houses.Values)
            if (row.House != null) output.Add(row.House);
    }

    private static CitizenHousePayable AsHouse(Payable target)
    {
#if IL2CPP
        return target == null ? null : target.TryCast<CitizenHousePayable>();
#else
        return target as CitizenHousePayable;
#endif
    }

    internal static int Available(Payable target) => AsHouse(target)?._numberOfAvailableCitizens ?? -1;

    internal static bool CanPurchase(Payable target, out string reason)
    {
        reason = "国民厅未就绪";
        var house = AsHouse(target);
        var managers = Managers.Inst;
        var layer = managers?.world?.gameLayer;
        if (!IsReady || house == null || layer == null || !InLayer(house, layer)
            || !Houses.TryGetValue(house.Pointer, out var row)) return false;
        reason = "墙外跳过";
        if (!TryWallBounds(managers.kingdom, out float left, out float right) || !Inside(house, left, right)) return false;
        reason = "夜间避难中";
        if (row.Sheltered) return false;
        int available = house._numberOfAvailableCitizens;
        reason = "待攒满";
        if (available < ModConfig.AutoRestockCitizenHallsTarget.Value) return false;
        reason = "出货位在墙外";
        if (!SpawnSlotInside(house, available, left, right)) return false;
        reason = "原生付款暂不可用";
        return house.CanPay(null);
    }
}
