using UnityEngine;

namespace KingdomEnhancedMod;

internal static class MusketeerAccess
{
    internal static Transform World
    {
        get
        {
            try
            {
#if IL2CPP
                return Il2CppFastRead.ManagersInst()?.world?.gameLayer;
#else
                return Managers.Inst?.world?.gameLayer;
#endif
            }
            catch { return null; }
        }
    }
    internal static bool TrackAllowed
    {
#if IL2CPP
        get { try { return Il2CppFastRead.HasWorldAuth() && Il2CppFastRead.IsLive(World) && Il2CppFastRead.BiomeIndex() >= 0; } catch { return false; } }
#else
        get { try { return NetworkBigBoss.HasWorldAuth && World != null && BiomeHolder.Inst != null && BiomeHolder.Inst.BiomeIndex >= 0; } catch { return false; } }
#endif
    }
    internal static bool Enabled => TrackAllowed && ModConfig.Enabled != null && ModConfig.Enabled.Value && ModConfig.MusketeerEnabled != null && ModConfig.MusketeerEnabled.Value;

    internal static bool IsActivePlayState(Game game)
    {
        if (game == null) return false;
        var state = game.state;
        if (state == Game.State.Playing) return true;
#if BIE || (ANDROID && IL2CPP)
        return state == Game.State.Menu && NetworkBigBoss.IsOnline && game.playingOrInMenuWithClient;
#else
        return false;
#endif
    }

#if IL2CPP
    internal static bool Playing { get
        {
            try
            {
                if (!Enabled || !(Il2CppFastRead.TimeScale() > 0f)) return false;
                var game = Il2CppFastRead.ManagersInst()?.game;
                return Il2CppFastRead.IsLive(game) && IsActivePlayState(game);
            }
            catch { return false; }
        } }
    internal static bool InWorld(Component component)
    {
        try
        {
            if (!Il2CppFastRead.IsLive(component) || !Il2CppFastRead.ComponentActiveInHierarchy(component)) return false;
            var layer = World;
            if (!Il2CppFastRead.IsLive(layer)) return false;
#if BIE && !ANDROID
            var layerObject = FrameWorldContext.LiveLayerRoot(layer);
#else
            var layerObject = layer.gameObject;
#endif
            return Il2CppFastRead.IsLive(layerObject) && Il2CppFastRead.ActiveInHierarchy(layerObject)
                && Il2CppFastRead.ComponentSceneHandle(component) == Il2CppFastRead.SceneHandle(layerObject)
                && Il2CppFastRead.ComponentIsInLayer(component, layer);
        }
        catch { return false; }
    }
#else
    internal static bool Playing { get { try { return Enabled && Time.timeScale > 0f && IsActivePlayState(Managers.Inst?.game); } catch { return false; } } }
    internal static bool InWorld(Component component) { try { return component != null && InWorld(component.gameObject); } catch { return false; } }
#endif
    internal static bool InWorld(GameObject root)
    {
#if IL2CPP
        return InWorld(root, null);
#else
        try { var layer = World; return root != null && root.activeInHierarchy && layer != null && layer.gameObject != null && layer.gameObject.activeInHierarchy && root.scene.handle == layer.gameObject.scene.handle && root.transform.IsChildOf(layer); }
        catch { return false; }
#endif
    }

#if IL2CPP
    internal static bool InWorld(GameObject root, Transform transform)
    {
        try
        {
            if (!Il2CppFastRead.IsLive(root) || !Il2CppFastRead.ActiveInHierarchy(root)) return false;
            var layer = World;
            if (!Il2CppFastRead.IsLive(layer)) return false;
#if BIE && !ANDROID
            var layerObject = FrameWorldContext.LiveLayerRoot(layer);
#else
            var layerObject = layer.gameObject;
#endif
            return Il2CppFastRead.IsLive(layerObject) && Il2CppFastRead.ActiveInHierarchy(layerObject)
                && Il2CppFastRead.SceneHandle(root) == Il2CppFastRead.SceneHandle(layerObject)
                && (ReferenceEquals(transform, null) ? Il2CppFastRead.GameObjectIsInLayer(root, layer)
                    : Il2CppFastRead.TransformIsInLayer(transform, layer));
        }
        catch { return false; }
    }
#endif
}
