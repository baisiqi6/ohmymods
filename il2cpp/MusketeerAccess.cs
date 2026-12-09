using UnityEngine;

namespace KingdomEnhancedMod;

internal static class MusketeerAccess
{
    internal static Transform World { get { try { return Managers.Inst?.world?.gameLayer; } catch { return null; } } }
    internal static bool TrackAllowed
    {
#if IL2CPP
        get { try { return !Il2CppFastRead.IsOnline() && Il2CppFastRead.HasWorldAuth() && Il2CppFastRead.IsLive(World) && Il2CppFastRead.BiomeIndex() >= 0; } catch { return false; } }
#else
        get { try { return !NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth && World != null && BiomeHolder.Inst != null && BiomeHolder.Inst.BiomeIndex >= 0; } catch { return false; } }
#endif
    }
    internal static bool Enabled => TrackAllowed && ModConfig.Enabled != null && ModConfig.Enabled.Value && ModConfig.MusketeerEnabled != null && ModConfig.MusketeerEnabled.Value;
#if IL2CPP
    internal static bool Playing { get
        {
            try
            {
                if (!Enabled || !(Il2CppFastRead.TimeScale() > 0f)) return false;
                var game = Managers.Inst.game;
                return Il2CppFastRead.IsLive(game) && game.state == Game.State.Playing;
            }
            catch { return false; }
        } }
    internal static bool InWorld(Component component) { try { return Il2CppFastRead.IsLive(component) && InWorld(component.gameObject); } catch { return false; } }
#else
    internal static bool Playing { get { try { return Enabled && Time.timeScale > 0f && Managers.Inst.game != null && Managers.Inst.game.state == Game.State.Playing; } catch { return false; } } }
    internal static bool InWorld(Component component) { try { return component != null && InWorld(component.gameObject); } catch { return false; } }
#endif
    internal static bool InWorld(GameObject root)
    {
#if IL2CPP
        try { var layer = World; return Il2CppFastRead.IsLive(root) && Il2CppFastRead.ActiveInHierarchy(root) && Il2CppFastRead.IsLive(layer) && Il2CppFastRead.IsLive(layer.gameObject) && Il2CppFastRead.ActiveInHierarchy(layer.gameObject) && Il2CppFastRead.SceneHandle(root) == Il2CppFastRead.SceneHandle(layer.gameObject) && root.transform.IsChildOf(layer); }
#else
        try { var layer = World; return root != null && root.activeInHierarchy && layer != null && layer.gameObject != null && layer.gameObject.activeInHierarchy && root.scene.handle == layer.gameObject.scene.handle && root.transform.IsChildOf(layer); }
#endif
        catch { return false; }
    }
}
