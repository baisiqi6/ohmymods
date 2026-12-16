using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal static class ShieldWallTotemPolicy
{
    internal const int EgyptBiomeIndex = 6; // 与 WorldShopPlan 一致，不依赖游戏 interop。

    internal static bool IsSupportedBiome(int biomeIndex, int greeceBiomeIndex)
    {
        if (biomeIndex < 0) return false;
        if (biomeIndex == greeceBiomeIndex) return true;
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
        return false;
#else
        return biomeIndex == EgyptBiomeIndex;
#endif
    }

    internal static bool AllowsTransplantedShieldWallWorker(
        bool isSupportedBiome, bool isShieldWallFormation, bool hasShield)
        => !isSupportedBiome || !isShieldWallFormation || hasShield;

    internal static bool AllowsTransplantedShieldWallArcher(
        bool isSupportedBiome, bool isShieldWallFormation, bool hasShield, bool belongsToNorseStyleKnight)
        => !isSupportedBiome || !isShieldWallFormation || (hasShield && belongsToNorseStyleKnight);

    internal static bool ShouldAbortEmptyActiveShieldWall(bool isActiveShieldWall, bool hasUnits)
        => isActiveShieldWall && !hasUnits;

    internal static float ComputeNormalizedTotemLocalZ(
        float borderWorldZ, float borderLossyScaleZ, float targetWorldZ, float fallbackLocalZ)
    {
        if (!float.IsFinite(borderWorldZ) || !float.IsFinite(borderLossyScaleZ)
            || !float.IsFinite(targetWorldZ) || !float.IsFinite(fallbackLocalZ)
            || MathF.Abs(borderLossyScaleZ) <= 1e-4f)
            return fallbackLocalZ;

        float localZ = (targetWorldZ - borderWorldZ) / borderLossyScaleZ;
        return !float.IsFinite(localZ) || MathF.Abs(localZ - fallbackLocalZ) < 0.01f
            ? fallbackLocalZ : localZ;
    }
}

internal sealed class ShieldWallPollCache
{
    internal const float DefaultTtlSeconds = 0.25f;
    private const int MaxEntries = 16;

    private readonly record struct Entry(float RecordedAt, bool Result);

    private readonly Dictionary<IntPtr, Entry> _entries = new(MaxEntries);
    private IntPtr _world;

    internal bool TryGet(IntPtr activator, IntPtr world, float now, out bool result)
    {
        result = false;
        if (activator == IntPtr.Zero || !float.IsFinite(now))
            return false;

        UseWorld(world);
        if (!_entries.TryGetValue(activator, out Entry entry))
            return false;

        if (now < entry.RecordedAt || now - entry.RecordedAt >= DefaultTtlSeconds)
        {
            Invalidate(activator);
            return false;
        }

        result = entry.Result;
        return true;
    }

    internal void Store(IntPtr activator, IntPtr world, float now, bool result)
    {
        if (activator == IntPtr.Zero || !float.IsFinite(now))
            return;

        UseWorld(world);
        if (_entries.Count >= MaxEntries && !_entries.ContainsKey(activator))
            _entries.Clear();
        _entries[activator] = new Entry(now, result);
    }

    internal void Invalidate(IntPtr activator) => _entries.Remove(activator);

    internal void Clear()
    {
        _entries.Clear();
        _world = IntPtr.Zero;
    }

    private void UseWorld(IntPtr world)
    {
        if (_world == world) return;
        _entries.Clear();
        _world = world;
    }
}
