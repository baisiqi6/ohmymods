using System;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Scope shared by the three opt-in convenience features.</summary>
internal static class OptionalQoLScope
{
    internal static Func<int> FrameTokenProvider = null;
    internal static int FrameCacheEpoch { get; private set; }

    private static int _biomeFrame, _biomeIndexCached = -1;
    private static int _layerFrame, _layerSceneHandle;
    private static IntPtr _layerPtr;
    private static bool _layerActiveCached;

    internal static int CurrentFrameToken() => FrameTokenProvider != null ? FrameTokenProvider() : 0;

    internal static void InvalidateFrameCache()
    {
        _biomeFrame = 0;
        _biomeIndexCached = -1;
        _layerFrame = 0;
        _layerPtr = IntPtr.Zero;
        _layerSceneHandle = 0;
        _layerActiveCached = false;
        unchecked { FrameCacheEpoch++; }
    }

    internal static bool IsActive
    {
        get
        {
            try
            {
                if (ModConfig.Enabled == null || !ModConfig.Enabled.Value) return false;
                int frame = CurrentFrameToken();
                if (frame > 0 && frame == _biomeFrame && _biomeIndexCached >= 0) return true;
                var biome = BiomeHolder.Inst;
                int index = biome != null ? biome.BiomeIndex : -1;
                if (frame > 0 && index >= 0)
                {
                    _biomeFrame = frame;
                    _biomeIndexCached = index;
                }
                return index >= 0;
            }
            catch { return false; }
        }
    }

    internal static bool TryGetLayerSceneInfo(Transform layer, out int sceneHandle)
    {
        sceneHandle = 0;
        if (layer == null) return false;
        int frame = CurrentFrameToken();
        IntPtr pointer = frame > 0 ? layer.Pointer : IntPtr.Zero;
        if (frame > 0 && frame == _layerFrame && pointer == _layerPtr && _layerActiveCached)
        {
            sceneHandle = _layerSceneHandle;
            return true;
        }

        var layerObject = layer.gameObject;
        if (layerObject == null || !layerObject.activeInHierarchy) return false;
        sceneHandle = layerObject.scene.handle;
        if (frame > 0 && pointer != IntPtr.Zero)
        {
            _layerFrame = frame;
            _layerPtr = pointer;
            _layerActiveCached = true;
            _layerSceneHandle = sceneHandle;
        }
        return true;
    }

    internal static bool IsCurrent(Component component)
    {
        try
        {
            if (component == null) return false;
            var go = component.gameObject;
            var world = Managers.Inst != null ? Managers.Inst.world : null;
            var layer = world != null ? world.gameLayer : null;
            return go != null && go.activeInHierarchy
                && TryGetLayerSceneInfo(layer, out int sceneHandle)
                && go.scene.handle == sceneHandle && component.transform.IsChildOf(layer);
        }
        catch { return false; }
    }
}
