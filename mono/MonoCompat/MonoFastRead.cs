using System;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class Il2CppFastRead
{
    internal static bool IsLive(UnityEngine.Object obj) => obj != null;
    internal static IntPtr Ptr(UnityEngine.Object obj) => MonoObjectIdentity.Ptr(obj);
    internal static IntPtr Ptr(object obj) => MonoObjectIdentity.Ptr(obj);
    internal static bool Same(object a, object b) => MonoObjectIdentity.Same(a, b);

    internal static Managers ManagersInst() => Managers.Inst;
    internal static float TimeNow() => Time.time;
    internal static float UnscaledTimeNow() => Time.unscaledTime;
    internal static double UnscaledSeconds() => Time.unscaledTimeAsDouble;
    internal static float DeltaTime() => Time.deltaTime;
    internal static float UnscaledDeltaTimeNow() => Time.unscaledDeltaTime;
    internal static float TimeScale() => Time.timeScale;
    internal static int FrameCount() => Time.frameCount;

    internal static int ScreenWidth() => Screen.width;
    internal static int ScreenHeight() => Screen.height;
    internal static bool GetKey(KeyCode key) => Input.GetKey(key);
    internal static bool GetKeyDown(KeyCode key) => Input.GetKeyDown(key);

    internal static int BiomeIndex() => BiomeHolder.Inst != null ? BiomeHolder.Inst.BiomeIndex : -1;
    internal static Game.State GameState(Game game) => IsLive(game) ? game.state : Game.State.Quitting;
    internal static bool ActiveInHierarchy(GameObject obj) => IsLive(obj) && obj.activeInHierarchy;
    internal static bool ComponentActiveInHierarchy(Component component)
        => IsLive(component) && IsLive(component.gameObject) && component.gameObject.activeInHierarchy;
    internal static int SceneHandle(GameObject obj) => IsLive(obj) ? obj.scene.handle : 0;
    internal static int ComponentSceneHandle(Component component)
        => IsLive(component) && IsLive(component.gameObject) ? component.gameObject.scene.handle : 0;
    internal static bool ComponentIsInLayer(Component component, Transform layer)
        => IsLive(component) && IsLive(layer) && component.transform.IsChildOf(layer);

    internal static Vector3 Position(Transform transform) => IsLive(transform) ? transform.position : default;
    internal static Vector3 LocalPosition(Transform transform) => IsLive(transform) ? transform.localPosition : default;
    internal static Vector3 LocalScale(Transform transform) => IsLive(transform) ? transform.localScale : default;
    internal static void TransformSetLocalScale(Transform transform, Vector3 scale)
    {
        if (IsLive(transform)) transform.localScale = scale;
    }

    internal static int InstanceId(UnityEngine.Object obj) => ReferenceEquals(obj, null) ? 0 : obj.GetInstanceID();
    internal static bool IsOnline() => NetworkBigBoss.IsOnline;
    internal static bool HasWorldAuth() => NetworkBigBoss.HasWorldAuth;
    internal static bool IsClientPresent() => NetworkBigBoss.IsClientPresent;
    internal static bool IsMainSceneActive() => ProgramDirector.IsMainSceneActive();
    internal static bool IsSavingGame() => IslandSaveData.isSavingGame;
    internal static bool RendererEnabled(Renderer renderer) => IsLive(renderer) && renderer.enabled;
    internal static bool RendererForceRenderingOff(Renderer renderer) => IsLive(renderer) && renderer.forceRenderingOff;
    internal static string GlobalSaveFilename(string fallback) => CloudSaveManager.GlobalSaveFilename ?? fallback;
    internal static string RuntimeTypeName(object obj) => obj?.GetType().Name;
}
