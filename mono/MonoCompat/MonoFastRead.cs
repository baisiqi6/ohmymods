using System;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class Il2CppFastRead
{
    internal static bool IsLive(UnityEngine.Object obj) => MonoFastRead.IsLive(obj);
    internal static bool IsLive(UnityEngine.Object obj, out IntPtr pointer)
        => CachedPtr(obj, out pointer) != IntPtr.Zero;
    internal static IntPtr CachedPtr(UnityEngine.Object obj) => MonoFastRead.CachedPtr(obj);
    internal static IntPtr CachedPtr(UnityEngine.Object obj, out IntPtr pointer)
    {
        pointer = MonoObjectIdentity.Key(obj);
        return MonoFastRead.CachedPtr(obj);
    }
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
    internal static EventType EventTypeOf(Event ev) => ev.type;

    internal static BiomeHolder BiomeHolderInst() => BiomeHolder.Inst;
    internal static int BiomeIndex()
    {
        var holder = BiomeHolderInst();
        return IsLive(holder) ? holder.BiomeIndex : -1;
    }

    internal static int BiomeIndex(int frame, NetworkStamp network) => BiomeIndex();

    internal static Game.State GameState(Game game) => GameState(game, requireLiveState: false);
    internal static Game.State GameState(Game game, bool requireLiveState)
        => IsLive(game) ? game.state : Game.State.Quitting;
    internal static int CurrentLand(Game game) => game.currentLand;
    internal static NetworkPostbox NetworkPostboxInst() => NetworkPostbox.Instance;
    internal static Mover PlayerMover(Player player) => player.mover;

    internal static bool ActiveSelf(GameObject obj) => IsLive(obj) && obj.activeSelf;
    internal static bool ActiveInHierarchy(GameObject obj) => IsLive(obj) && obj.activeInHierarchy;
    internal static bool BehaviourEnabled(Behaviour behaviour) => IsLive(behaviour) && behaviour.enabled;
    internal static bool BehaviourActiveAndEnabled(Behaviour behaviour) => IsLive(behaviour) && behaviour.isActiveAndEnabled;

    private static GameObject ComponentGameObject(Component component) => IsLive(component) ? component.gameObject : null;
    private static Transform ComponentTransform(Component component) => IsLive(component) ? component.transform : null;
    internal static bool ComponentActiveInHierarchy(Component component)
        => ActiveInHierarchy(ComponentGameObject(component));
    internal static IntPtr ComponentGameObjectPtr(Component component) => MonoObjectIdentity.Key(ComponentGameObject(component));
    internal static IntPtr ComponentGameObjectObjectPtr(Component component) => ComponentGameObjectPtr(component);
    internal static IntPtr ComponentTransformPtr(Component component) => MonoObjectIdentity.Key(ComponentTransform(component));
    internal static IntPtr ComponentTransformObjectPtr(Component component) => ComponentTransformPtr(component);
    internal static int ComponentGameObjectInstanceId(Component component) => InstanceId(ComponentGameObject(component));
    internal static bool TryComponentGameObjectIdentity(Component component, out IntPtr pointer, out int id)
    {
        var obj = ComponentGameObject(component);
        bool live = IsLive(obj);
        pointer = live ? MonoObjectIdentity.Key(obj) : IntPtr.Zero;
        id = live ? InstanceId(obj) : 0;
        return id != 0;
    }

    internal static int SceneHandle(GameObject obj) => IsLive(obj) ? obj.scene.handle : 0;
    internal static int ComponentSceneHandle(Component component) => SceneHandle(ComponentGameObject(component));

    internal static bool TransformIsChildOf(Transform child, Transform parent)
        => IsLive(child) && IsLive(parent) && child.IsChildOf(parent);
    internal static bool TransformIsInLayer(Transform transform, Transform layer)
        => IsLive(transform) && IsLive(layer) && (transform == layer || transform.IsChildOf(layer));
    internal static bool ComponentIsInLayer(Component component, Transform layer)
        => TransformIsInLayer(ComponentTransform(component), layer);
    internal static bool GameObjectIsInLayer(GameObject obj, Transform layer)
        => IsLive(obj) && TransformIsInLayer(obj.transform, layer);

    internal static Vector3 Position(Transform transform) => IsLive(transform) ? transform.position : default;
    internal static Vector3 LocalPosition(Transform transform) => IsLive(transform) ? transform.localPosition : default;
    internal static Vector3 LocalScale(Transform transform) => IsLive(transform) ? transform.localScale : default;
    internal static Vector3 LossyScale(Transform transform) => IsLive(transform) ? transform.lossyScale : default;
    internal static Vector3 ComponentPosition(Component component) => Position(ComponentTransform(component));
    internal static Vector3 ComponentLocalScale(Component component) => LocalScale(ComponentTransform(component));
    internal static Vector3 ComponentLossyScale(Component component) => LossyScale(ComponentTransform(component));
    internal static Vector3 GameObjectPosition(GameObject obj) => IsLive(obj) ? Position(obj.transform) : default;
    internal static Vector3 GameObjectLocalScale(GameObject obj) => IsLive(obj) ? LocalScale(obj.transform) : default;
    internal static int GameObjectLayer(GameObject obj) => IsLive(obj) ? obj.layer : 0;
    internal static void GameObjectSetLayer(GameObject obj, int layer)
    {
        if (IsLive(obj)) obj.layer = layer;
    }

    internal static void TransformSetPosition(Transform transform, Vector3 position)
    {
        if (IsLive(transform)) transform.position = position;
    }

    internal static void TransformSetLocalPosition(Transform transform, Vector3 position)
    {
        if (IsLive(transform)) transform.localPosition = position;
    }

    internal static void TransformSetLocalScale(Transform transform, Vector3 scale)
    {
        if (IsLive(transform)) transform.localScale = scale;
    }

    internal static Vector3 TransformPoint(Transform transform, Vector3 local) => transform.TransformPoint(local);
    internal static Transform ReadTransformParent(Transform child, Transform cached)
    {
        var parent = IsLive(child) ? child.parent : null;
        return IsLive(cached) && cached == parent ? cached : parent;
    }

    internal static bool TryTransformParentObjectPtr(Transform child, out IntPtr parent)
    {
        bool live = IsLive(child);
        parent = live ? MonoObjectIdentity.Key(child.parent) : IntPtr.Zero;
        return live;
    }

    internal static int InstanceId(UnityEngine.Object obj) => ReferenceEquals(obj, null) ? 0 : obj.GetInstanceID();
    internal static bool IsOnline() => NetworkBigBoss.IsOnline;
    internal static bool IsOnline(int frame, NetworkStamp network) => IsOnline();
    internal static bool HasWorldAuth() => NetworkBigBoss.HasWorldAuth;
    internal static bool HasWorldAuth(int frame, NetworkStamp network) => HasWorldAuth();
    internal static bool IsClientPresent() => NetworkBigBoss.IsClientPresent;
    internal static bool HasClientCaughtUp() => NetworkBigBoss.HasClientCaughtUp;
    internal static bool IsMainSceneActive() => ProgramDirector.IsMainSceneActive();
    internal static bool IsSavingGame() => IslandSaveData.isSavingGame;

    internal static bool RendererEnabled(Renderer renderer) => IsLive(renderer) && renderer.enabled;
    internal static bool RendererForceRenderingOff(Renderer renderer) => IsLive(renderer) && renderer.forceRenderingOff;
    internal static int RendererSortingLayerID(Renderer renderer) => IsLive(renderer) ? renderer.sortingLayerID : 0;
    internal static int RendererSortingOrder(Renderer renderer) => IsLive(renderer) ? renderer.sortingOrder : 0;
    internal static void RendererSetEnabled(Renderer renderer, bool enabled)
    {
        if (IsLive(renderer)) renderer.enabled = enabled;
    }

    internal static void RendererSetSortingLayerID(Renderer renderer, int id)
    {
        if (IsLive(renderer)) renderer.sortingLayerID = id;
    }

    internal static void RendererSetSortingOrder(Renderer renderer, int order)
    {
        if (IsLive(renderer)) renderer.sortingOrder = order;
    }

    internal static Color SpriteColor(SpriteRenderer renderer) => IsLive(renderer) ? renderer.color : default;
    internal static bool SpriteFlipX(SpriteRenderer renderer) => IsLive(renderer) && renderer.flipX;
    internal static bool SpriteFlipY(SpriteRenderer renderer) => IsLive(renderer) && renderer.flipY;
    internal static void SpriteSetColor(SpriteRenderer renderer, Color color)
    {
        if (IsLive(renderer)) renderer.color = color;
    }

    internal static void SpriteSetFlipX(SpriteRenderer renderer, bool flip)
    {
        if (IsLive(renderer)) renderer.flipX = flip;
    }

    internal static void SpriteSetFlipY(SpriteRenderer renderer, bool flip)
    {
        if (IsLive(renderer)) renderer.flipY = flip;
    }

    internal static Bounds ColliderBounds(Collider2D collider) => IsLive(collider) ? collider.bounds : default;
    internal static Vector2 BoxColliderSize(BoxCollider2D collider) => IsLive(collider) ? collider.size : default;
    internal static bool ArcherInGuardSlot(Archer archer) => archer.inGuardSlot;
    internal static float BorderSideIntact(Kingdom kingdom, Side side) => kingdom.GetBorderSideIntact(side);
    internal static bool CharacterGrabbed(Character character) => character.grabbed;
    internal static bool CharacterInert(Character character) => character.inert;
    internal static bool DamageableIsDead(Damageable damageable) => damageable.isDead;
    internal static bool EmbarkeeIsEmbarked(Embarkee embarkee) => embarkee.IsEmbarked;
    internal static bool EmbarkeeTargetingEmbarkable(Embarkee embarkee) => embarkee.IsTargetingEmbarkable;
    internal static bool KingdomIsDaytime(Kingdom kingdom) => kingdom.isDaytime;
    internal static bool KingdomHasBorderLoaded(Kingdom kingdom) => IsLive(kingdom) && kingdom._hasBorderLoaded;
    internal static int KnightState(StateMachine state) => state.Current;
    internal static Mover.GoalMode MoverGoalMode(Mover mover) => mover.goalMode;
    internal static bool MoverMovingToGoal(Mover mover) => mover.movingToGoal;
    internal static Portal.State PortalState(Portal portal) => portal.state;
    internal static bool PoppingObjectsToScene() => IslandSaveData.poppingObjectsToScene;
    internal static T GameObjectLookup<T>(GameObject root) where T : Component => IsLive(root) ? root.GetComponent<T>() : null;
    internal static T ComponentLookupOnRoot<T>(Component component) where T : Component
        => GameObjectLookup<T>(ComponentGameObject(component));

    internal static float MaxF(float a, float b) => Mathf.Max(a, b);
    internal static float MinF(float a, float b) => Mathf.Min(a, b);
    internal static float ClampF(float value, float min, float max) => Mathf.Clamp(value, min, max);
    internal static float Clamp01F(float value) => Mathf.Clamp01(value);
    internal static bool ApproximatelyF(float a, float b) => Mathf.Approximately(a, b);
    internal static Color ColorWhite => Color.white;
    internal static Matrix4x4 ScaleMatrix(float scale) => Matrix4x4.Scale(new Vector3(scale, scale, 1f));

    // Mono reads managed properties directly and keeps no frame snapshot.
    internal static void InvalidateFrameCache() { }

    internal static string GlobalSaveFilename(string cached) => GlobalSaveData.filename;
    internal static string RuntimeTypeName(object obj) => obj?.GetType().Name;

    internal static float BankBorderSide(Kingdom kingdom, Side side) => kingdom.GetBorderSide(side);
    internal static bool KnightIsCharging(Knight knight) => knight.isCharging;
    internal static bool KnightIsRetreating(Knight knight) => knight.isRetreating;
    internal static Side KnightSide(Knight knight) => knight.side;
    internal static int HagletLatestGoto(Coatsink.Common.Haglet haglet) => haglet.latestGoto;
    internal static bool GuiEnabled { get => GUI.enabled; set => GUI.enabled = value; }
    internal static bool GuiChanged { get => GUI.changed; set => GUI.changed = value; }

    internal static void RendererSetForceRenderingOff(Renderer renderer, bool value)
    {
        if (IsLive(renderer)) renderer.forceRenderingOff = value;
    }

    internal readonly record struct NetworkStamp(IntPtr Boss, IntPtr Router, IntPtr Connection, int Flags);

    internal static NetworkStamp NetworkSource()
    {
        var network = NetworkBigBoss.Instance;
        if (network == null) return default;
        var router = network.activeNetRouter;
        if (router == null) return new NetworkStamp(network.Pointer, IntPtr.Zero, IntPtr.Zero, 0);
        int flags = (router.isHost ? 1 : 0) | (router.isClient ? 2 : 0)
            | (router.host_hasClientConnected ? 4 : 0) | (router.host_hasClientCaughtUp ? 8 : 0)
            | (router.client_hasCaughtUp ? 16 : 0);
        return new NetworkStamp(network.Pointer, router.Pointer, router.connection.Pointer, flags);
    }
}
