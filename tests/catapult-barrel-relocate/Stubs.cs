using UnityEngine;
using Numerics = System.Numerics;

namespace HarmonyLib
{
    internal sealed class HarmonyPatch : Attribute
    {
        internal HarmonyPatch(Type type, string method) { }
    }
    internal sealed class HarmonyPrefix : Attribute { }
    internal sealed class HarmonyPostfix : Attribute { }
}

namespace UnityEngine
{
    internal readonly record struct Vector3(float x, float y, float z)
    {
        internal Numerics.Vector3 Native => new(x, y, z);
        internal static Vector3 From(Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
        internal static Vector3 One => new(1, 1, 1);
        public static Vector3 operator +(Vector3 a, Vector3 b) => From(a.Native + b.Native);
        public static Vector3 operator -(Vector3 a, Vector3 b) => From(a.Native - b.Native);
        public static Vector3 operator *(Vector3 a, Vector3 b) => From(a.Native * b.Native);
        public static Vector3 operator /(Vector3 a, Vector3 b) => From(a.Native / b.Native);
    }

    internal readonly record struct Quaternion(Numerics.Quaternion Native)
    {
        internal float x => Native.X;
        internal float y => Native.Y;
        internal float z => Native.Z;
        internal float w => Native.W;
        internal static Quaternion identity => new(Numerics.Quaternion.Identity);
        internal static Quaternion Inverse(Quaternion q) => new(Numerics.Quaternion.Inverse(q.Native));
        internal static Quaternion EulerZ(float angle) => new(Numerics.Quaternion.CreateFromAxisAngle(Numerics.Vector3.UnitZ, angle));
        internal static float Angle(Quaternion a, Quaternion b) =>
            360f / MathF.PI * MathF.Acos(MathF.Min(1f, MathF.Abs(Numerics.Quaternion.Dot(a.Native, b.Native))));
        internal Vector3 Rotate(Vector3 v) => Vector3.From(Numerics.Vector3.Transform(v.Native, Native));
        public static Quaternion operator *(Quaternion a, Quaternion b) => new(a.Native * b.Native);
    }

    internal readonly record struct Scene(int handle);

    internal sealed class GameObject
    {
        internal Transform transform;
        internal Scene scene = new(1);
        internal bool activeSelf = true;
        internal bool activeInHierarchy => activeSelf && (transform.parent?.gameObject.activeInHierarchy ?? true);

        internal GameObject(Transform parent = null)
        {
            transform = new Transform(this) { parent = parent };
            if (parent != null) scene = parent.gameObject.scene;
        }

        internal void SetActive(bool value) => activeSelf = value;
    }

    internal sealed class Transform(GameObject go)
    {
        internal GameObject gameObject = go;
        internal IntPtr Pointer => (IntPtr)GetHashCode();
        internal Transform parent;
        internal Vector3 localPosition;
        internal Vector3 localScale = Vector3.One;
        internal Quaternion localRotation = Quaternion.identity;
        internal Vector3 position => parent != null ? parent.TransformPoint(localPosition) : localPosition;
        internal Vector3 lossyScale => parent != null ? parent.lossyScale * localScale : localScale;
        internal Quaternion rotation => parent != null ? parent.rotation * localRotation : localRotation;

        internal Vector3 TransformPoint(Vector3 point) => position + rotation.Rotate(lossyScale * point);
        internal Vector3 InverseTransformPoint(Vector3 point) => Quaternion.Inverse(rotation).Rotate(point - position) / lossyScale;
        internal bool IsChildOf(Transform ancestor) => this == ancestor || (parent?.IsChildOf(ancestor) ?? false);
        internal void SetParent(Transform target, bool worldPositionStays)
        {
            var oldPosition = position;
            var oldRotation = rotation;
            var oldScale = lossyScale;
            parent = target;
            if (!worldPositionStays) return;
            localPosition = target.InverseTransformPoint(oldPosition);
            localRotation = Quaternion.Inverse(target.rotation) * oldRotation;
            localScale = oldScale / target.lossyScale;
        }
    }

    internal static class Time { internal static int frameCount; }
}

internal sealed class Managers
{
    internal static Managers Inst;
    internal World world;
    internal Game game;
    internal Kingdom kingdom = new();
}

internal sealed class Kingdom
{
    private readonly HashSet<object> _work = new();
    internal int WorkCount => _work.Count;
    internal void AddWork(object work) => _work.Add(work);
    internal void RemoveWork(object work) => _work.Remove(work);
    internal bool CheckWork(object work) => _work.Contains(work);
}

internal sealed class World
{
    private static int _next;
    internal IntPtr Pointer = (IntPtr)(++_next);
    internal Transform gameLayer = new GameObject().transform;
}

internal sealed class Game
{
    internal enum State { Loading, Playing, NetworkClientPlaying }
    internal State state = State.Playing;
}

internal static class NetworkBigBoss
{
    internal static bool HasWorldAuth, IsClientPresent, HasClientCaughtUp;
}

internal enum Side { Left = -1, Right = 1 }

internal sealed class Catapult
{
    internal enum State { Moving, Reloading, Ready, Firing }
    private static int _nextId;
    internal IntPtr Pointer;
    internal int Id = ++_nextId;
    internal GameObject gameObject;
    internal Transform transform => gameObject.transform;
    internal GameObject storedBarrelParent;
    internal PayableWorkshop owningWorkshop;
    internal object _currentFormation, parentHeaderRef = new();
    internal int _oilQueueIndex = 1;
    internal int queuedOilBarrels;
    internal Side side = Side.Right;
    internal State _state;
    internal bool AtWall;
    internal int Displayed, Sends;

    internal int GetInstanceID() => Id;
    internal bool IsInPosition() => AtWall;
    internal void SetupStoredBarrelStatuses() => Displayed = queuedOilBarrels;
    internal void SetBarrelParentState(bool value)
    {
        storedBarrelParent.SetActive(value);
        storedBarrelParent.transform.SetParent(value ? Managers.Inst.world.gameLayer : transform, true);
    }
    internal void SendOilNum() => Sends++;
    internal void Awake() => SetBarrelParentState(false);
    internal void SetState(State state)
    {
        _state = state;
        if ((state == State.Ready || state == State.Reloading) && !storedBarrelParent.activeSelf)
            SetBarrelParentState(true);
    }
    internal void Start() { }
    internal void OnEnable() { }
    internal void OnDisable() { }
    internal void DeserializeFromData() { }
    internal void TryRecruit() { }
    internal void RecvStateUpdate() { }
    internal void RecvOilNum()
    {
        SetupStoredBarrelStatuses();
        if (queuedOilBarrels == 0) SetBarrelParentState(false);
    }
}

internal sealed class PayableWorkshop { internal PayableWorkshopBarrel barrelCounterpart; }

internal sealed class PayableWorkshopBarrel
{
    internal GameObject gameObject;
    internal Transform transform => gameObject.transform;
    internal bool enabled = true;
    internal RollableOilBarrel rollableBarrelPrefab = new();
    internal HashSet<RollableOilBarrel> _activeBarrels = new();
    internal void AddActiveBarrel(RollableOilBarrel barrel) => _activeBarrels.Add(barrel);
}

internal sealed class RollableOilBarrel
{
    internal GameObject gameObject = new();
    internal Transform transform => gameObject.transform;
    internal bool enabled, _delivered = true, ThrowTargetSetup;
    internal Catapult Target;
    internal PayableWorkshopBarrel Owner;
    internal Side Side;

    internal void SetSideAndTarget(Side side, Catapult target, PayableWorkshopBarrel workshop)
    {
        if (ThrowTargetSetup) throw new InvalidOperationException("target setup");
        Side = side;
        Target = target;
        Owner = workshop;
    }
}

internal sealed class BiomeData
{
    internal static BiomeData Current;
    internal GameObject Swapped = new();
    internal T GetAssetSwapForThis<T>(T go) where T : class => (T)(object)Swapped;
}

internal sealed class Pool
{
    internal static Pool Available;
    internal static RollableOilBarrel OriginalPrefab;
    internal static int SpawnCalls, DespawnCalls, Recycles, FailSetupOn, InactiveOn;
    internal int capacity, cached, total;

    internal static Pool GetPoolFromPrefabAsset(GameObject go) => go == BiomeData.Current.Swapped ? Available : null;
    internal static T Spawn<T>(T prefab, Vector3 position, Quaternion rotation, Transform parent,
        bool assertNonNullPrefab) where T : class
    {
        if (!ReferenceEquals(prefab, OriginalPrefab) || !assertNonNullPrefab)
            throw new InvalidOperationException("native spawn contract");
        SpawnCalls++;
        var pool = Available;
        if (pool.cached > 0) pool.cached--;
        else if (pool.capacity > 0 && pool.total >= pool.capacity) Recycles++;
        else pool.total++;
        var barrel = new RollableOilBarrel
        {
            gameObject = new GameObject(parent),
            ThrowTargetSetup = SpawnCalls == FailSetupOn
        };
        barrel.transform.localPosition = parent.InverseTransformPoint(position);
        barrel.transform.localRotation = rotation;
        if (SpawnCalls == InactiveOn) barrel.gameObject.SetActive(false);
        else Managers.Inst?.kingdom?.AddWork(barrel);
        return (T)(object)barrel;
    }

    internal static void Despawn(GameObject go, bool syncDespawn)
    {
        if (!syncDespawn) throw new InvalidOperationException("cleanup must allow native despawn synchronization");
        DespawnCalls++;
        Available.cached++;
        go.SetActive(false);
    }
}

namespace KingdomEnhancedMod
{
    internal static class ModConfig
    {
        internal static class Enabled { internal static bool Value = true; }
    }

    internal sealed class KingdomEnhancedPlugin
    {
        internal static KingdomEnhancedPlugin Instance = new();
        internal Logger LogSource = new();
        internal sealed class Logger { internal void LogWarning(string text) { } }
    }
}
