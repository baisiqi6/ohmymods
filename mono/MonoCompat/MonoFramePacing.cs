using System;
#if MONO && !ANDROID && BIE && !FRAME_WATCH_HOST
using UnityEngine;
using UnityEngine.Scripting;
#endif

namespace KingdomEnhancedMod;

internal static class MonoFramePacing
{
    internal static (int Vsync, int TargetFps)? DecidePacing(bool modEnabled, double refreshHz,
        bool isPlaying, float timeScale, int stockVsync, int stockTargetFps)
    {
        if (!(refreshHz > 65d)) return null;
        if (!modEnabled) return (stockVsync, stockTargetFps);
        return (0, isPlaying && timeScale > 0f ? -1 : 60);
    }

#if MONO && !ANDROID && BIE && !FRAME_WATCH_HOST
    private static readonly bool HasDiagnosticOverride =
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OHMYMODS_MONO_PERF_VSYNC"))
        || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OHMYMODS_MONO_PERF_FPS"));
    private static bool _gcChecked;
    private static (int Vsync, int TargetFps)? _stock, _applied;
    private static double _cachedRefreshHz;
    private static float _nextRefreshCheckAt = -1f;
    private static int _lastScreenW, _lastScreenH;

    private static double ReadRefreshHz()
    {
        float now = Time.unscaledTime;
        int w = Screen.width, h = Screen.height;
        if (_nextRefreshCheckAt < 0f || now >= _nextRefreshCheckAt || w != _lastScreenW || h != _lastScreenH)
        {
            _cachedRefreshHz = Screen.currentResolution.refreshRateRatio.value;
            _nextRefreshCheckAt = now + 1f;
            _lastScreenW = w;
            _lastScreenH = h;
        }
        return _cachedRefreshHz;
    }

    internal static void Sync()
    {
        try
        {
            if (!_gcChecked)
            {
                _gcChecked = true;
                if (GarbageCollector.isIncremental)
                {
                    GarbageCollector.incrementalTimeSliceNanoseconds = 2_000_000UL;
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[MonoFramePacing] Incremental GC time slice set to 2 ms");
                }
            }

            if (HasDiagnosticOverride) return;
            bool enabled = ModConfig.Enabled?.Value == true;
            double refresh = ReadRefreshHz();
            bool manage = enabled && refresh > 65d;
            if (!manage && !_stock.HasValue) return;

            var stock = _stock ??= (QualitySettings.vSyncCount, Application.targetFrameRate);
            var target = manage
                ? DecidePacing(enabled, refresh,
                    Managers.Inst?.game?.state is Game.State.Playing or Game.State.NetworkClientPlaying,
                    Time.timeScale, stock.Vsync, stock.TargetFps) ?? stock
                : stock;
            if (_applied != target)
            {
                _applied = null;
                if (QualitySettings.vSyncCount != target.Vsync) QualitySettings.vSyncCount = target.Vsync;
                if (Application.targetFrameRate != target.TargetFps) Application.targetFrameRate = target.TargetFps;
                _applied = target;
            }
            if (!manage) _stock = _applied = null;
        }
        catch { /* Optional Unity settings must not interrupt ModPanel.Update. */ }
    }
#endif
}
