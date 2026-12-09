using System;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class ArcherOptionsScope
{
#if !ANDROID
    private static int _playingFrame, _playingEpoch;
    private static IntPtr _playingWorldPtr;
#endif

    internal static bool IsActive
    {
        get
        {
            try
            {
#if !ANDROID
                if (!OptionalQoLScope.IsActive) return false;
                int frame = OptionalQoLScope.CurrentFrameToken();
                int epoch = OptionalQoLScope.FrameCacheEpoch;
                if (frame > 0 && frame == _playingFrame && epoch == _playingEpoch) return true;

                var managers = Managers.Inst;
                var game = managers?.game;
#if IL2CPP && (BIE6 || ANDROID)
                if (!Il2CppFastRead.IsLive(game) || !game.playingOrInMenuWithClient) return false;
#else
                if (game == null || !game.playingOrInMenuWithClient) return false;
#endif
                if (frame > 0)
                {
                    _playingFrame = frame;
                    _playingEpoch = epoch;
#if IL2CPP && (BIE6 || ANDROID)
                    _playingWorldPtr = Il2CppFastRead.IsLive(managers.world) ? managers.world.Pointer : IntPtr.Zero;
#else
                    _playingWorldPtr = managers.world != null ? managers.world.Pointer : IntPtr.Zero;
#endif
                }
                return true;
#else
#if IL2CPP && (BIE6 || ANDROID)
                return OptionalQoLScope.IsActive && Il2CppFastRead.IsLive(Managers.Inst)
                    && Il2CppFastRead.IsLive(Managers.Inst.game) && Managers.Inst.game.playingOrInMenuWithClient;
#else
                return OptionalQoLScope.IsActive && Managers.Inst != null
                    && Managers.Inst.game != null && Managers.Inst.game.playingOrInMenuWithClient;
#endif
#endif
            }
            catch { return false; }
        }
    }
    internal static bool IsCurrent(Component component) => OptionalQoLScope.IsCurrent(component);

    internal static bool TryGetContext(out IntPtr world, out IntPtr layer, out int scene)
    {
        world = layer = IntPtr.Zero; scene = 0;
        try
        {
            var current = Managers.Inst?.world;
            var root = current?.gameLayer;
#if IL2CPP && (BIE6 || ANDROID)
            if (!Il2CppFastRead.IsLive(current) || !Il2CppFastRead.IsLive(root)) return false;
#else
            if (current == null || root == null) return false;
#endif
            IntPtr worldPtr = current.Pointer;
            if (worldPtr == IntPtr.Zero) return false;
#if !ANDROID
            int frame = OptionalQoLScope.CurrentFrameToken();
            if (frame > 0 && frame == _playingFrame && _playingEpoch == OptionalQoLScope.FrameCacheEpoch
                && worldPtr != _playingWorldPtr)
                OptionalQoLScope.InvalidateFrameCache();
            if (!IsActive || !OptionalQoLScope.TryGetLayerSceneInfo(root, out scene)) return false;
            _playingWorldPtr = worldPtr;
            world = worldPtr; layer = root.Pointer;
            return layer != IntPtr.Zero;
#else
#if IL2CPP && (BIE6 || ANDROID)
            if (!IsActive || !Il2CppFastRead.IsLive(root.gameObject) || !Il2CppFastRead.ActiveInHierarchy(root.gameObject)) return false;
            world = worldPtr; layer = root.Pointer; scene = Il2CppFastRead.SceneHandle(root.gameObject);
#else
            if (!IsActive || root.gameObject == null || !root.gameObject.activeInHierarchy) return false;
            world = worldPtr; layer = root.Pointer; scene = root.gameObject.scene.handle;
#endif
            return layer != IntPtr.Zero;
#endif
        }
        catch { return false; }
    }
}
