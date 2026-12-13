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

#if IL2CPP && (BIE6 || ANDROID)
    // Desktop startup assigns Time.frameCount. The standalone IL2CPP startup fixture
    // has no native interop and continues to exercise its injected frame token.
    internal static int CurrentFrameToken() => Il2CppFastRead.FrameCount();
#else
    internal static int CurrentFrameToken() => FrameTokenProvider != null ? FrameTokenProvider() : 0;
#endif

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
#if IL2CPP && (BIE6 || ANDROID)
                int index = Il2CppFastRead.BiomeIndex();
#else
                var biome = BiomeHolder.Inst;
                int index = biome != null ? biome.BiomeIndex : -1;
#endif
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
#if IL2CPP && (BIE6 || ANDROID)
        if (!Il2CppFastRead.IsLive(layer)) return false;
#else
        if (layer == null) return false;
#endif
        int frame = CurrentFrameToken();
#if MONO
        IntPtr pointer = frame > 0 ? Il2CppFastRead.Ptr(layer) : IntPtr.Zero;
#else
        IntPtr pointer = frame > 0 ? layer.Pointer : IntPtr.Zero;
#endif
        if (frame > 0 && frame == _layerFrame && pointer == _layerPtr && _layerActiveCached)
        {
            sceneHandle = _layerSceneHandle;
            return true;
        }

#if IL2CPP && (BIE6 || ANDROID)
        if (!Il2CppFastRead.ComponentActiveInHierarchy(layer)) return false;
        sceneHandle = Il2CppFastRead.ComponentSceneHandle(layer);
#else
        var layerObject = layer.gameObject;
        if (layerObject == null || !layerObject.activeInHierarchy) return false;
        sceneHandle = layerObject.scene.handle;
#endif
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
#if IL2CPP && (BIE6 || ANDROID)
            if (!Il2CppFastRead.IsLive(component)) return false;
            var managers = Il2CppFastRead.ManagersInst();
            var world = Il2CppFastRead.IsLive(managers) ? managers.world : null;
            var layer = Il2CppFastRead.IsLive(world) ? world.gameLayer : null;
            return Il2CppFastRead.ComponentActiveInHierarchy(component)
                && TryGetLayerSceneInfo(layer, out int sceneHandle)
                && Il2CppFastRead.ComponentSceneHandle(component) == sceneHandle
                && Il2CppFastRead.ComponentIsInLayer(component, layer);
#else
            if (component == null) return false;
            var go = component.gameObject;
            var world = Managers.Inst != null ? Managers.Inst.world : null;
            var layer = world != null ? world.gameLayer : null;
            return go != null && go.activeInHierarchy
                && TryGetLayerSceneInfo(layer, out int sceneHandle)
                && go.scene.handle == sceneHandle && component.transform.IsChildOf(layer);
#endif
        }
        catch { return false; }
    }
}
