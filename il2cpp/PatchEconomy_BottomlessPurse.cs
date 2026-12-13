#if (IL2CPP || MONO) && !ANDROID && BIE
using System;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

[HarmonyPatch]
internal static class PatchEconomy_BottomlessPurse
{
    private static BottomlessPurseState _state;
    private static bool _retry, _faultLogged;

    internal static void OnSettingChanged(object sender, EventArgs args) => Sync();

    internal static void Sync() => SyncAtBoundary(refresh: false);

    [HarmonyPatch(typeof(Managers), nameof(Managers.OnLevelLoaded))]
    [HarmonyPostfix]
    private static void LevelLoaded()
    {
        try { SyncAtBoundary(refresh: true); }
        catch (Exception e) { LogOnce(e); }
    }

    private static void SyncAtBoundary(bool refresh)
    {
        try
        {
            bool modEnabled = ModConfig.Enabled?.Value == true;
            bool featureEnabled = ModConfig.BottomlessPurseEnabled?.Value == true;
            bool desired = modEnabled && featureEnabled;
            // A partly resolved capture can pick up the missing layer on the next bag event.
            if (!_retry && desired == _state.Applied &&
                (!desired || (!refresh && _state.Captured && _state.Debris1Layer >= 0 && _state.Debris2Layer >= 0)))
                return;
            Transition(modEnabled, featureEnabled);
        }
        catch (Exception e) { LogOnce(e); }
    }

    internal static void RestoreOnShutdown()
    {
        try
        {
            if (_state.Applied) Transition(modEnabled: false, featureEnabled: false);
        }
        catch (Exception e) { LogOnce(e); }
    }

    private static void Transition(bool modEnabled, bool featureEnabled)
    {
        bool desired = modEnabled && featureEnabled;
        int debris1 = _state.Captured ? _state.Debris1Layer : -1;
        int debris2 = _state.Captured ? _state.Debris2Layer : -1;
        if (desired)
        {
            if (debris1 < 0) debris1 = LayerMask.NameToLayer("Debris1");
            if (debris2 < 0) debris2 = LayerMask.NameToLayer("Debris2");
        }

        bool live1 = debris1 >= 0 && Physics2D.GetIgnoreLayerCollision(debris1, debris1);
        bool live2 = debris2 >= 0 && Physics2D.GetIgnoreLayerCollision(debris2, debris2);
        BottomlessPursePolicy.Evaluate(_state, modEnabled, featureEnabled, debris1, live1, debris2, live2,
            out var next, out bool write1, out bool target1, out bool write2, out bool target2);

        // Preserve the original values before the first write, including a partial native failure.
        if (desired) _state = next;
        _retry = true;
        try
        {
            if (write1) Physics2D.IgnoreLayerCollision(debris1, debris1, target1);
        }
        finally
        {
            if (write2) Physics2D.IgnoreLayerCollision(debris2, debris2, target2);
        }
        _state = next;
        _retry = false;
    }

    private static void LogOnce(Exception error)
    {
        if (_faultLogged) return;
        _faultLogged = true;
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[BottomlessPurse] " + error.Message);
    }
}
#endif
