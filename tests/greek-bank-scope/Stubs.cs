// Stubs.cs — fake game / interop / config surface for the Greek bank-scope regression.
//
// These types exist only so the UNMODIFIED production files (GreekBankScope, GreekScaleScope,
// PatchEconomy_Banker, PatchEconomy_AutoRestock) can be compiled and driven deterministically.
// They model observable native behavior at the boundary the bank code uses — identity,
// liveness, layer/scene membership, PlayerPrefs, and the claim/policy mutation counters —
// never the algorithm under test.
//
// Deliberate models:
// - UnityEngine.Object implements Unity's fake-null (a destroyed wrapper == null).
// - GameObject captures the current Sim scene handle at construction, like Unity's scene
//   binding; another world means another handle and therefore another fixture.
// - Object.Destroy invokes DestroyListener first (stands in for Unity calling OnDestroy),
//   so Harmony prefix behavior (duplicate NetID-903 skip) can be observed.
// - Scanner is NOT a Unity Component (verified against the real 2.4 interop). Its identity
//   is interop Pointer + wrapper, exactly what the production receipt code must handle.
using Object = UnityEngine.Object;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Il2CppInterop.Runtime
{
    // Marker namespace so production `using Il2CppInterop.Runtime;` resolves.
}

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppArrayBase<T> : IEnumerable<T>
    {
        private readonly T[] _items;

        public Il2CppArrayBase(int length) { _items = new T[length]; }
        public Il2CppArrayBase(T[] items) { _items = items ?? new T[0]; }

        public int Length => _items.Length;
        public int Count => _items.Length;
        public T this[int index] { get => _items[index]; set => _items[index] = value; }
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
    }

    public class Il2CppReferenceArray<T> : Il2CppArrayBase<T> where T : class
    {
        public Il2CppReferenceArray(long length) : base((int)length) { }
        public Il2CppReferenceArray(T[] items) : base(items) { }
    }
}

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    public class HarmonyPatch : Attribute
    {
        public HarmonyPatch() { }
        public HarmonyPatch(Type type) { }
        public HarmonyPatch(Type type, string method) { }
        public HarmonyPatch(Type type, string method, Type[] argumentTypes) { }
    }

    [AttributeUsage(AttributeTargets.Method)] public class HarmonyPrefix : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class HarmonyPostfix : Attribute { }
}

namespace Coatsink.Common
{
    // Marker namespace so production `using Coatsink.Common;` resolves.
    /// <summary>原生保存回执位（与真实 2.4 位值一致）：Save|Failure = 0x88。</summary>
    [Flags]
    public enum SaveLoadResult
    {
        Save = 8,
        Delete = 16,
        Cancelled = 32,
        Success = 64,
        Failure = 128,
    }

    /// <summary>协程 Return&lt;T&gt; 按值槽的最小形状（_Save_d__89.@return）。</summary>
    public static class Routine
    {
        public sealed class Return<T>
        {
            public T value;
        }
    }
}

namespace Il2CppSystem
{
    /// <summary>interop Il2CppSystem.Object 的最小替身（BankerData 基类，供 TryCast）。</summary>
    public class Object
    {
        public T TryCast<T>() where T : class => this as T;
    }

    /// <summary>interop 形状单参委托替身（原生 SaveAsync 回调）。</summary>
    public delegate void Action<in T>(T obj);
}

namespace Il2CppSystem.Collections.Generic
{
    /// <summary>
    /// interop 形状字典替身：只实现生产真正使用的成员。Reads/OnGet 是共享账本文档读取的
    /// 观察面（旧 PlayerPrefs 余额键观察迁移到此：文档在 GlobalSaveData.prefs.contents 里）。
    /// </summary>
    public class Dictionary<TKey, TValue>
    {
        private readonly System.Collections.Generic.Dictionary<TKey, TValue> _items =
            new System.Collections.Generic.Dictionary<TKey, TValue>();

        public int Reads;

        /// <summary>Test hook: models a native callback landing inside the shared-ledger document read.</summary>
        public Action<TKey> OnGet;

        public int Count => _items.Count;

        public TValue this[TKey key]
        {
            get => Read(key);
            set => _items[key] = value;
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            Reads++;
            OnGet?.Invoke(key);
            return _items.TryGetValue(key, out value);
        }

        public bool ContainsKey(TKey key) => _items.ContainsKey(key);
        public void Remove(TKey key) => _items.Remove(key);
        public void Clear() => _items.Clear();

        private TValue Read(TKey key)
        {
            Reads++;
            OnGet?.Invoke(key);
            return _items[key];
        }
    }
}

namespace BepInEx.Configuration
{
    public class ConfigEntry<T>
    {
        public T Value;
        public ConfigEntry() { }
        public ConfigEntry(T value) { Value = value; }
    }
}

namespace UnityEngine
{
    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => new Vector3(0f, 0f, 0f);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 a, float scale) => new Vector3(a.x * scale, a.y * scale, a.z * scale);
        public float this[int index]
        {
            get => index == 0 ? x : index == 1 ? y : z;
            set { if (index == 0) x = value; else if (index == 1) y = value; else z = value; }
        }
        public static float Distance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        public static Vector3 MoveTowards(Vector3 current, Vector3 target, float maxDelta)
        {
            float distance = Distance(current, target);
            if (distance <= maxDelta || distance == 0f) return target;
            return current + (target - current) * (maxDelta / distance);
        }
    }

    public struct Quaternion { public static Quaternion identity => default; }

    public struct Scene
    {
        public int handle;
        public bool valid;
        public bool IsValid() => valid;
    }

    public static class Mathf
    {
        public static int Min(int a, int b) => a < b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static float Abs(float value) => Math.Abs(value);
        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
        public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
        public static float MoveTowards(float current, float target, float maxDelta)
        {
            if (Math.Abs(target - current) <= maxDelta) return target;
            return current + Math.Sign(target - current) * maxDelta;
        }
        public static float Sign(float value) => value >= 0f ? 1f : -1f;
        public static bool Approximately(float a, float b) => Math.Abs(a - b) < 1e-6f;
    }

    public static class Time
    {
        public static float time;
        public static float deltaTime;
        public static float unscaledTime;
        public static float timeScale = 1f;
        public static int frameCount;
    }

    public static class Random
    {
        public static float Range(float min, float max) => (min + max) * 0.5f;
    }

    public static class PlayerPrefs
    {
        public static readonly Dictionary<string, int> Ints = new Dictionary<string, int>();
        public static readonly List<string> SetKeys = new List<string>();
        public static int HasKeyCalls, GetIntCalls, SetIntCalls, SaveCalls;
        /// <summary>Test hook: models a native callback landing inside the shared-ledger read.</summary>
        public static Action<string> OnGet;

        public static bool HasKey(string key) { HasKeyCalls++; return Ints.ContainsKey(key); }
        public static int GetInt(string key) { GetIntCalls++; OnGet?.Invoke(key); return Ints.TryGetValue(key, out int value) ? value : 0; }
        public static void SetInt(string key, int value) { SetIntCalls++; SetKeys.Add(key); Ints[key] = value; }
        public static void Save() { SaveCalls++; }
        public static void ResetAll()
        {
            Ints.Clear(); SetKeys.Clear();
            HasKeyCalls = GetIntCalls = SetIntCalls = SaveCalls = 0;
            OnGet = null;
        }
    }

    public class Object
    {
        private static int _nextId;
        private static long _nextPointer;
        internal static readonly List<Object> All = new List<Object>();

        public int Id;
        public IntPtr Pointer;
        public bool Alive = true;
        public string name = "";

        public Object()
        {
            Id = ++_nextId;
            Pointer = (IntPtr)(0x10000000L + _nextPointer++ * 0x40L);
            All.Add(this);
        }

        public int GetInstanceID() => Id;

        public T TryCast<T>() where T : class => this as T;

        public static bool operator ==(Object left, Object right)
        {
            bool leftNull = (object)left == null;
            bool rightNull = (object)right == null;
            if (leftNull && rightNull) return true;
            if (rightNull) return !left.Alive;
            if (leftNull) return !right.Alive;
            return left.Id == right.Id;
        }

        public static bool operator !=(Object left, Object right) => !(left == right);

        public override bool Equals(object other) => other is Object o && this == o;

        public override int GetHashCode() => Id;

        /// <summary>Test hook standing in for Unity calling OnDestroy before the wrapper dies.</summary>
        public static Action<GameObject> DestroyListener;

        public static readonly List<GameObject> Destroyed = new List<GameObject>();

        public static void Destroy(Object target)
        {
            if (target == null) return;
            GameObject owner = target as GameObject;
            if (owner == null)
            {
                Component component = target as Component;
                owner = component != null ? component.gameObject : null;
            }
            if (owner != null) DestroyListener?.Invoke(owner);
            target.Alive = false;
            if (owner != null) Destroyed.Add(owner);
        }

        public static Il2CppArrayBase<T> FindObjectsOfType<T>() where T : Object
            => new Il2CppArrayBase<T>(All.OfType<T>().Where(item => item.Alive).ToArray());
    }

    public class Component : Object
    {
        public GameObject gameObject;

        public Transform transform => gameObject != null ? gameObject.transform : null;
        public T GetComponent<T>() where T : Component => gameObject != null ? gameObject.GetComponent<T>() : null;
        public T GetComponentInParent<T>() where T : Component => gameObject != null ? gameObject.GetComponentInParent<T>() : null;
    }

    public class Behaviour : Component
    {
        public bool enabled = true;
        public bool isActiveAndEnabled => enabled && gameObject != null && gameObject.activeInHierarchy;
    }

    public class Transform : Component
    {
        private Transform _parent;
        public readonly List<Transform> Children = new List<Transform>();
        private Vector3 _position;
        /// <summary>Fixture position read fault: throws only when Sim.FaultPosition == this.</summary>
        public Vector3 position
        {
            get
            {
                if (ReferenceEquals(Sim.FaultPosition, this))
                    throw new InvalidOperationException("position read fault (fixture hook)");
                return _position;
            }
            set => _position = value;
        }
        private Vector3 _localScale = new Vector3(1f, 1f, 1f);
        public int Writes;

        /// <summary>Parent tracking feeds GetComponentsInChildren so structure scans see the hierarchy.</summary>
        public Transform Parent
        {
            get => _parent;
            set
            {
                _parent = value;
                if (value != null && !value.Children.Contains(this)) value.Children.Add(this);
            }
        }

        public Vector3 localScale
        {
            get => _localScale;
            set { Writes++; _localScale = value; }
        }

        public bool IsChildOf(Transform parent)
        {
            for (Transform current = this; current != null; current = current.Parent)
                if (ReferenceEquals(current, parent)) return true;
            return false;
        }

        /// <summary>Fixture traversal: models Unity subtree scans (includeInactive).</summary>
        public T[] GetComponentsInChildren<T>(bool includeInactive) where T : Component
        {
            // 与独立探针同一语义：每次遍历前消费一次注入回调（模拟同 context 重入通知）。
            Action callback = Sim.TraversalCallback;
            Sim.TraversalCallback = null;
            callback?.Invoke();
            var found = new List<T>();
            CollectComponents(this, includeInactive, found);
            return found.ToArray();
        }

        private static void CollectComponents<T>(Transform node, bool includeInactive, List<T> found)
            where T : Component
        {
            if (Sim.ThrowOnChildTraversal)
                throw new InvalidOperationException("traversal fault (fixture hook)");
            if (node == null) return;
            GameObject owner = node.gameObject;
            if (owner == null) return;
            if (!includeInactive && !owner.activeInHierarchy) return;
            T component = owner.GetComponent<T>();
            if (component != null) found.Add(component);
            for (int i = 0; i < node.Children.Count; i++)
                CollectComponents(node.Children[i], includeInactive, found);
        }
    }

    public class GameObject : Object
    {
        public readonly List<Component> Components = new List<Component>();
        private readonly Transform _transform;
        public bool ActiveSelf = true;
        public Scene scene;

        public GameObject(string name = "actor")
        {
            this.name = name;
            scene = Sim.CurrentScene;
            _transform = new Transform { gameObject = this };
            Components.Add(_transform);
        }

        public Transform transform => _transform;

        public bool activeInHierarchy
        {
            get
            {
                if (!Alive) return false;
                for (Transform current = _transform; current != null; current = current.Parent)
                {
                    if (current.gameObject == null || !current.gameObject.Alive) return false;
                    if (!current.gameObject.ActiveSelf) return false;
                }
                return true;
            }
        }

        public void SetActive(bool value) => ActiveSelf = value;

        public T AddComponent<T>() where T : Component
        {
            var constructor = typeof(T).GetConstructor(new[] { typeof(IntPtr) });
            T component = constructor != null
                ? (T)constructor.Invoke(new object[] { IntPtr.Zero })
                : (T)Activator.CreateInstance(typeof(T));
            component.gameObject = this;
            Components.Add(component);
            return component;
        }

        public T GetComponent<T>() where T : Component => Components.OfType<T>().FirstOrDefault();

        public T GetComponentInParent<T>() where T : Component
        {
            for (Transform current = _transform; current != null; current = current.Parent)
            {
                T found = current.gameObject.GetComponent<T>();
                if (found != null) return found;
            }
            return null;
        }
    }
}

// ---------------------------------------------------------------------------
// Game surface (global namespace, as the game assembly exposes it).
// ---------------------------------------------------------------------------
public enum CurrencyType { Coins, Jade, Eggs }
public enum DropType { Player, Wildlife, Citizen }
public enum PickUpPolicy { Everyone, OnlyClaimer, Nobody }
public enum Side { Left, Right }
public enum Stat { BiggestStash, BiggestWinterStash, CoinsInBank }
public enum Season { Spring, Summer, Autumn, Winter }

public class Game : Object
{
    public enum State { Menu, Playing, Paused }
    public State state = State.Playing;
    /// <summary>现场岛（SharedBankNative.Scene 的 land 证据）。</summary>
    public int currentLand;
}

public class World : Object
{
    public Transform gameLayer;
}

public class Player : Object
{
    public Payable selectedPayable;
    public Payable _completingPayable;
}

public class Payable : Behaviour
{
    public int Price = 10, priceIncrease;
    public CurrencyType Currency;
    public bool forceBlockPayment, selectedByP1, selectedByP2;
    public Player PlayerSelecting, interactingPlayer;
    public object parentHeaderRef = new object();
    public int _payRPCIndex = 1;
    public int DeselectCalls, TransactionCompleteCalls;
    public Vector3 GetApproximateGameLayerPosition() => new Vector3(0f, 0f, 0f);
    public bool CanPay(Player player) => true;
    public void Deselect(Player player) { DeselectCalls++; selectedByP1 = selectedByP2 = false; PlayerSelecting = null; }
    public virtual void TransactionComplete() { TransactionCompleteCalls++; }
}

public class TowerKnight : Behaviour {  }
public class PayableShield : Payable
{
    public enum Status { Empty, Available, Taken, Broken }
    public TowerKnight syncMediator;
    public bool syncSelf = true;
    public Droppable shieldPrefab;
    public Transform shieldPosition;
    public bool castleConstructing;
    public Status status;
}

public class WorkableBuilding : Object
{
    public bool UnderConstruction;
}

public class Droppable : Behaviour
{
    public object parentHeaderRef = new object();
    public virtual bool TryFriendlyClaim(GameObject claimer, float range) => true;
}

public class DroppableCurrency : Droppable
{
    public DropType droppedBy = DropType.Player;
    public CurrencyType CurrencyType;
    public PickUpPolicy pickUpPolicy = PickUpPolicy.Everyone;
    public GameObject friendlyClaimer;
    public bool pickedUp;
    public bool Fake;
    public int MoveToCalls;

    public bool IsFake() => Fake;
    public void SetFake(bool value) => Fake = value;
    public override bool TryFriendlyClaim(GameObject claimer, float range) { friendlyClaimer = claimer; return true; }
    public void ClearFriendlyClaimIfClaimer(GameObject claimer)
    {
        if (friendlyClaimer == claimer) friendlyClaimer = null;
    }
    public void SendPolicyRPC() { }
    public void MoveTo(Transform target, Vector3 offset, bool destroyAfter) => MoveToCalls++;
}

public class CurrencyManager : Behaviour
{
    public DroppableCurrency CoinPrefab;
    public T GetCurrencyTypePrefab<T>(CurrencyType type) where T : Droppable => CoinPrefab as T;
}

/// <summary>Real 2.4 Scanner is an interop class, NOT a Unity Component (no gameObject).</summary>
public class Scanner
{
    public IntPtr Pointer;
    public float range, rangeBehind, _interval;

    public Scanner()
    {
        Pointer = (IntPtr)(0x30000000L + _nextScanner++ * 0x40L);
    }

    private static long _nextScanner;
}

public class Wallet : Behaviour
{
    public int TotalCapacity = 1000;
    /// <summary>Native final pickup entry; the fixed-domain wallet gate prefixes it.</summary>
    public int SuckCurrencyCalls;
    public bool SuckCurrency(DroppableCurrency currency, bool playSound)
    {
        SuckCurrencyCalls++;
        return true;
    }
}

public class Castle : Behaviour
{
    public readonly List<int> StashCalls = new List<int>();
    public void SetStash(int value) => StashCalls.Add(value);
}

public class Stats : Object
{
    public readonly Dictionary<Stat, int> MaxCalls = new Dictionary<Stat, int>();
    public readonly Dictionary<Stat, int> StatCalls = new Dictionary<Stat, int>();
    public void SetMax(Stat stat, int value) => MaxCalls[stat] = value;
    public void SetStat(Stat stat, int value, bool animate) => StatCalls[stat] = value;
}

public class Director : Object
{
    public Season CurrentSeason = Season.Spring;
}

public class Banker : Behaviour
{
    public int _stashedCoins;
    public float coinScanRange, coinGatherTargetPercentage, runSpeed, wanderRange;
    public int playerMaxCoins;
    public Scanner _coinScanner;
    public Wallet _wallet;
    public DroppableCurrency _targetCoin;
    public StateMachine _fsm;
    public Mover _mover;
    public int InterestPerDay;
    /// <summary>原生 Banker.BeginRegisteringRPCs 写入的 903 登记回指（双向登记的另一侧）。</summary>
    public CRPCHeader parentHeaderRef;

    /// <summary>原生 BankerData Apply 体：typed stashedCoins 覆盖本体字段。</summary>
    public void Persistent_IBehaviour_ApplyData(Il2CppSystem.Object data)
        => _stashedCoins = data.TryCast<BankerData>().stashedCoins;
    /// <summary>One-shot native setter fault, used by the restore-retry regression.</summary>
    public bool FailWalkSpeedWrite;
    public int AwakeCalls, UpdateCalls, OnDestroyCalls, DayStartCalls, OpenDoorCalls,
        FinaliseCalls, ClaimCoinsCalls;

    private float _walkSpeed;

    public float walkSpeed
    {
        get => _walkSpeed;
        set
        {
            if (FailWalkSpeedWrite)
            {
                FailWalkSpeedWrite = false; // commit-then-throw is modelled by the retry test
                throw new InvalidOperationException("native walkSpeed setter fault");
            }
            _walkSpeed = value;
        }
    }

    public void Awake() { AwakeCalls++; }
    public void Update() { UpdateCalls++; }
    public void OnDestroy() { OnDestroyCalls++; }
    public void OpenCastleDoor() { OpenDoorCalls++; }
    public void FinaliseEmerge() { FinaliseCalls++; }
    public void ClaimCoins() { ClaimCoinsCalls++; }
    public bool ShouldHide() => true;
    public bool ShouldEmerge() => true;

    /// <summary>Native day-start: 原版利息只在这里加一次。</summary>
    public void HandleOnDayStart()
    {
        DayStartCalls++;
        if (InterestPerDay != 0) _stashedCoins += InterestPerDay;
    }
}

/// <summary>
/// Native FSM stub: Current ids match the verified 2.4 mapping
/// (GrabCoin=0, Idle=1, DropOff=4, Payout=5). GoToState only queues, exactly like native.
/// </summary>
public class StateMachine
{
    public int Current;
    public int _queuedState;
    public bool _executeQueuedState;
    public float _waitUntilTime;
    public int GoToStateCalls;

    public void GoToState(int state)
    {
        GoToStateCalls++;
        _queuedState = state;
        _executeQueuedState = true;
    }

    public void GoToState(int state, bool force) => GoToState(state);
}

public class Mover : Component
{
    public enum GoalMode { Off = 0, Position = 1, Object = 2 }
    public enum OffsetMode { Distance = 0, Formation = 1, Strict = 2 }

    public bool movingToGoal;
    public GoalMode goalMode;
    public float _goalPosition;
    public GameObject _goalObject;
    public int StopCalls;

    public void Stop() { StopCalls++; movingToGoal = false; }
}

public class Wall : Behaviour { }

public class PayableUpgrade : Behaviour
{
    /// <summary>原生成品证据：未建 Wall0 只有 PayableUpgrade.nextPrefab 直接指向带 Wall 的预制。</summary>
    public GameObject nextPrefab;
}

public class OrderedWalls
{
    private readonly Dictionary<Side, List<Wall>> _walls = new Dictionary<Side, List<Wall>>();
    public List<Wall> this[Side side]
    {
        get => _walls.TryGetValue(side, out List<Wall> value) ? value : null;
        set => _walls[side] = value;
    }
}

public class Kingdom : Object
{
    public Banker banker;
    public Castle castle;
    public float campfirePosition;
    public bool HasBorderLoaded = true;
    public bool isSafe = true;
    public bool isDaytime = true; // 原生 Kingdom.isDaytime（居民作息）；测试默认白天
    public Player playerOne, playerTwo;
    public OrderedWalls _orderedWalls = new OrderedWalls();
    public readonly Dictionary<Side, float> Borders = new Dictionary<Side, float>();
    public readonly Dictionary<Side, Dictionary<int, Wall>> WallByIndex = new Dictionary<Side, Dictionary<int, Wall>>();

    public float GetBorderSide(Side side) => Borders.TryGetValue(side, out float value) ? value : 0f;

    public Wall GetWall(Side side, int index)
    {
        return _orderedWalls[side][index];
    }

    public Player GetNearestPlayerWithCrown(Vector3 position) => new Player();
}

public class Managers : Object
{
    public static Managers Inst;
    public World world;
    public Kingdom kingdom;
    public PoolManager pools;
    public DroppableRegistrar dropManager;
    public Game game;
    public Stats stats;
    public CurrencyManager currency;
    public Director director;
    public int OnLevelLoadedCalls;

    /// <summary>Native successful-load notification (postfix host for the fixed domain).</summary>
    public void OnLevelLoaded(bool fromSave) { OnLevelLoadedCalls++; }
}

public class DroppableRegistrar : Behaviour
{
    public readonly List<Droppable> Droppables = new List<Droppable>();
    public int QueryCalls;

    public void GetDroppablesInRange<T>(float position, float range, Il2CppArrayBase<T> buffer,
        out int count, object filter) where T : Droppable
    {
        QueryCalls++;
        int written = 0;
        for (int i = 0; i < Droppables.Count && written < buffer.Length; i++)
            if (Droppables[i] is T typed) buffer[written++] = typed;
        count = written;
    }
}

public class PoolManager : Behaviour {

 }

public class Pool : Behaviour
{
    public static void Despawn(GameObject go, bool sync) => UnityEngine.Object.Destroy(go);
    public GameObject prefab;
    public static readonly Dictionary<GameObject, Pool> ByPrefab = new Dictionary<GameObject, Pool>();

    public static Pool GetPoolFromPrefabAsset(GameObject prefab)
        => prefab != null && ByPrefab.TryGetValue(prefab, out Pool pool) ? pool : null;

    public static T Spawn<T>(T prefab, Vector3 position, Quaternion rotation, Transform parent,
        bool active) where T : Droppable
    {
        if (prefab == null) return null;
        T clone = (T)Activator.CreateInstance(typeof(T));
        clone.gameObject = new GameObject(prefab.name + "(Clone)");
        clone.gameObject.transform.Parent = parent;
        clone.gameObject.transform.position = position;
        return clone;
    }
}

public class PayableShop : Payable
{
    public Droppable itemPrefab;
    public int maxItems = 99, _limitedNumItems = 99;
    public WorkableBuilding _workableBuilding = new WorkableBuilding();
    public int Items;
    public int GetItemCount() => Items;
    public override void TransactionComplete() { base.TransactionComplete(); Items++; }
}

public class PayableShopBaker : PayableShop { }

// ---------------------------------------------------------------------------
// Shared bank native surface：真实 SharedBankNative.cs / SharedBankState.cs 的编译边界。
// 旧 PP 共享余额键（MyMod_SharedBankStash 的 GetInt/SetInt 观察，已删除）迁移到本观察面：
// 共享余额 = 当前 campaign account 的 R3 Live（SharedBankState），文档快照存在
// GlobalSaveData.prefs.contents["MyMod_SharedBankNative_v1"]。以下替身只模拟原生可观察
// 行为（catalog/account/903 登记/文档存储/Apply 收据），账本算法仍在被链接的生产源里。
// ---------------------------------------------------------------------------
public class PrefsSaveData : UnityEngine.Object
{
    public Il2CppSystem.Collections.Generic.Dictionary<string, string> contents = new();
}

public class CampaignSaveData : UnityEngine.Object { }

public class GlobalSaveData : UnityEngine.Object
{
    public static GlobalSaveData _loaded;
    public PrefsSaveData prefs = new();
    public List<CampaignSaveData> campaigns = new();
    public List<CampaignSaveData> challenges = new();
    public int currentCampaign, currentChallenge;

    public CampaignSaveData GetCurrentCampaign()
        => currentChallenge == 0 ? campaigns[currentCampaign] : challenges[currentChallenge - 1];

    /// <summary>原生 SaveAsync 的最小形状（SharedBankNative.AsyncGate 的门控目标）。</summary>
    public void SaveAsync(Il2CppSystem.Action<Coatsink.Common.SaveLoadResult> callback) { }

    /// <summary>真实 _Save_d__89 的最小形状（SharedBankNative.SyncGate 读取 state/@return）。</summary>
    public sealed class _Save_d__89
    {
        public int __1__state;
        public GlobalSaveData __4__this;
        private Coatsink.Common.Routine.Return<Coatsink.Common.SaveLoadResult> _stored = new();
        public Coatsink.Common.Routine.Return<Coatsink.Common.SaveLoadResult> @return
        {
            get => new() { value = _stored.value }; // boxed copy, as the interop Return slot behaves
            set => _stored = new() { value = value.value };
        }
        public bool MoveNext() => false;
    }
}

public class Persistent : UnityEngine.Component { }

public class BankerData : Il2CppSystem.Object
{
    public int stashedCoins;
}

/// <summary>原生登记类型（实测 2.4：Dynamic = 1，SemiStatic = 2）。</summary>
public enum CRPCType { Static = 0, Dynamic = 1, SemiStatic = 2 }

/// <summary>原生 RPC 登记头：903 银行家身份的双向登记一侧。</summary>
public class CRPCHeader : UnityEngine.Object
{
    public short NetID;
    public int netID;
    public CRPCType HeaderType;
    public GameObject referencedGO;
}

/// <summary>固定 903 动态登记表的最小 NetworkPostbox 替身。</summary>
public class NetworkPostbox : UnityEngine.Object
{
    public static NetworkPostbox Instance;
    public readonly Dictionary<short, CRPCHeader> DynamicObjects = new();
}

public class IslandSaveData : UnityEngine.Object
{
    public static IslandSaveData CurrentlySavingIsland;
    public static bool isSavingGame;
    public int land;
    public List<ObjectData> objects = new();
    public void Save(int campaign, int land, int challenge) { }
    public string GetID(Persistent root) => "";
    public bool TryPopObjectsToScene() => true;
    public Persistent TryCreateOrFind(ObjectData row) => null;
    public void UpdateSavedWithRevisions() { }

    public sealed class ObjectData : UnityEngine.Object
    {
        public string uniqueID;
        public int netID;
        public List<ComponentData> componentData2 = new();
    }

    public sealed class ComponentData : UnityEngine.Object
    {
        public new string name;
        public string type, data;
    }
}

public static class NetworkBigBoss
{
    public static bool HasWorldAuth = true;
    public static bool IsOnline = false;
    public static bool IsClientPresent = false;
    public static bool HasClientCaughtUp = true;
}

public class BiomeHolder
{
    public static BiomeHolder Inst = new BiomeHolder();
    public const int GreeceBiomeIndex = 5;

    private int _biomeIndex = GreeceBiomeIndex;
    public bool FailRead;

    public int BiomeIndex
    {
        get => FailRead ? throw new InvalidOperationException("biome read fault") : _biomeIndex;
        set => _biomeIndex = value;
    }
}

// ---------------------------------------------------------------------------
// Fixture helpers shared by the harness and the stubs.
// ---------------------------------------------------------------------------
public static class Sim
{
    public static int SceneHandle = 1;
    public static bool SceneValid = true;
    /// <summary>Issue 100 夹具钩子：模拟结构遍历中途抛异常（不得部分发布）。</summary>
    public static bool ThrowOnChildTraversal;
    /// <summary>遍历前消费一次的注入回调（同 context 重入成功通知）。</summary>
    public static Action TraversalCallback;
    /// <summary>该 Transform 的 position getter 抛错（位置读取故障）。</summary>
    public static Transform FaultPosition;
    public static Scene CurrentScene => new Scene { handle = SceneHandle, valid = SceneValid };

    /// <summary>Creates a layer GameObject in the current scene era, as a world switch would.</summary>
    public static GameObject NewLayer(string name = "GameLayer") => new GameObject(name);

    public static GameObject NewActor(string name = "actor", Transform parent = null)
    {
        GameObject actor = new GameObject(name);
        if (parent != null) actor.transform.Parent = parent;
        return actor;
    }
}

// ---------------------------------------------------------------------------
// Mod-side surface used by the production bank files.
// ---------------------------------------------------------------------------
public class ManualLogSource
{
    public readonly List<string> Infos = new List<string>();
    public readonly List<string> Warnings = new List<string>();
    public readonly List<string> Errors = new List<string>();
    public void LogInfo(string message) => Infos.Add(message);
    public void LogWarning(string message) => Warnings.Add(message);
    public void LogError(object message) => Errors.Add(Convert.ToString(message));
}

public class KingdomEnhancedPlugin
{
    public static KingdomEnhancedPlugin Instance = new KingdomEnhancedPlugin();
    public ManualLogSource LogSource = new ManualLogSource();
}

namespace KingdomEnhancedMod
{
    using BepInEx.Configuration;

    public static class ModConfig
    {
        public static ConfigEntry<bool> MusketeerEnabled = new();
        public static ConfigEntry<bool> AutoRestockMusketeersEnabled = new();
        public static ConfigEntry<int> AutoRestockMusketeersTarget = new() { Value = 15 };
        public static ConfigEntry<bool> AutoRestockPapyrusScrollsEnabled = new();
        public static ConfigEntry<int> AutoRestockPapyrusScrollsTarget = new() { Value = 4 };
        public static ConfigEntry<bool> AutoRestockBerserkerTowersEnabled = new();
        public static ConfigEntry<bool> AutoRestockKnightTowersEnabled = new();
        public static ConfigEntry<bool> AutoRestockForgeSwordsEnabled = new() { Value = false };
        public static ConfigEntry<bool> AutoRestockPikemenEnabled = new() { Value = false };
        public static ConfigEntry<int> AutoRestockPikemenLeftTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockPikemenRightTarget = new() { Value = 15 };
        public static ConfigEntry<bool> AutoRestockJavelinThrowersEnabled = new() { Value = false };
        public static ConfigEntry<int> AutoRestockJavelinThrowersTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockForgeSwordsTarget = new() { Value = 4 };
        public static ConfigEntry<int> AutoRestockNinjasLeftTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockNinjasRightTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockBerserkersLeftTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockBerserkersRightTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockCatapultBarrelsLeftTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockCatapultBarrelsRightTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockFireTowerAmmoLeftTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockFireTowerAmmoRightTarget = new() { Value = 15 };

        public static ConfigEntry<bool> AutoRestockFarmersEnabled = new ConfigEntry<bool>(false), AutoRestockCatapultBarrelsEnabled = new ConfigEntry<bool>(false), AutoRestockFireTowerAmmoEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<int> AutoRestockFarmersTarget = new ConfigEntry<int>(15), AutoRestockCatapultBarrelsTarget = new ConfigEntry<int>(15), AutoRestockFireTowerAmmoTarget = new ConfigEntry<int>(15);
        public static ConfigEntry<bool> Enabled = new ConfigEntry<bool>(true);
        public static ConfigEntry<bool> AutoRestockWorkersEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<bool> AutoRestockArchersEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<bool> AutoRestockNinjasEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<bool> AutoRestockBerserkersEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<bool> AutoRestockPeasantsEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<bool> AutoRestockCitizenHallsEnabled = new ConfigEntry<bool>(false);
        public static ConfigEntry<int> AutoRestockWorkersTarget = new ConfigEntry<int>(5);
        public static ConfigEntry<int> AutoRestockArchersTarget = new ConfigEntry<int>(5);
        public static ConfigEntry<int> AutoRestockNinjasTarget = new ConfigEntry<int>(5);
        public static ConfigEntry<int> AutoRestockBerserkersTarget = new ConfigEntry<int>(5);
        public static ConfigEntry<int> AutoRestockPeasantsTarget = new ConfigEntry<int>(5);
        public static ConfigEntry<int> AutoRestockCitizenHallsTarget = new ConfigEntry<int>(4);

        public static void ResetConfig()
        {
            Enabled = new ConfigEntry<bool>(true);
            AutoRestockForgeSwordsEnabled.Value = false;
            AutoRestockForgeSwordsTarget.Value = 4;
            AutoRestockWorkersEnabled = new ConfigEntry<bool>(false);
            AutoRestockArchersEnabled = new ConfigEntry<bool>(false);
            AutoRestockNinjasEnabled = new ConfigEntry<bool>(false);
            AutoRestockBerserkersEnabled = new ConfigEntry<bool>(false);
            AutoRestockPeasantsEnabled = new ConfigEntry<bool>(false);
            AutoRestockCitizenHallsEnabled = new ConfigEntry<bool>(false);
            AutoRestockWorkersTarget = new ConfigEntry<int>(5);
            AutoRestockArchersTarget = new ConfigEntry<int>(5);
            AutoRestockNinjasTarget = new ConfigEntry<int>(5);
            AutoRestockBerserkersTarget = new ConfigEntry<int>(5);
            AutoRestockPeasantsTarget = new ConfigEntry<int>(5);
            AutoRestockCitizenHallsTarget = new ConfigEntry<int>(4);
        }
    }

    /// <summary>Fake counts cache: only the surface AutoRestock reads.</summary>
    internal static class AutoRestockCounts
    {
        internal const int RolePapyrusScroll = 6;
        internal const int RoleForgeSword = 7;
        internal const int RolePikeman = 8;
        internal const int RoleJavelinThrower = 9;
        private static readonly int[] Live = new int[5];
        private static readonly int[] Stock = new int[5];
        private static readonly List<PayableShop> ShopsCache = new List<PayableShop>();

        public static long Version { get; private set; }
        public static List<PayableShop> Shops => ShopsCache;
        public static int ResetCalls, RefreshCalls, HookCalls;
        public static bool RefreshResult = true;

        public static int LiveCount(int role) => role >= 0 && role < Live.Length ? Live[role] : 0;
        public static int StockCount(int role) => role >= 0 && role < Stock.Length ? Stock[role] : 0;
        public static int IncomingCount(int role) => 0;
        public static int LiveCount(int role, int side) => side == 1 ? LiveCount(role) : 0;
        public static int StockCount(int role, int side) => side == 1 ? StockCount(role) : 0;
        public static int IncomingCount(int role, int side) => 0;
        public static int SideOf(PayableShop shop) => 1;
        public static int SideOfCached(IntPtr goPtr, IntPtr shopPtr) => 1;
        public static bool HasShop(int role, int side) => side == 1 && ShopsCache.Exists(shop => ClassifyShop(shop) == role);

        public static int ClassifyShop(PayableShop shop)
        {
            if (shop == null || shop.itemPrefab == null) return -1;
            if (shop is PayableShopBaker) return 4;
            string tag = shop.itemPrefab.name;
            if (tag == "Hammer") return 0;
            if (tag == "Bow") return 1;
            if (tag == "Katana") return 2;
            if (tag == "Axe") return 3;
            return -1;
        }

        public static bool Refresh(Managers managers) { RefreshCalls++; return RefreshResult; }
        public static void Reset() { ResetCalls++; }
        internal static void HookShopAddItem(PayableShop shop) { HookCalls++; }

        public static void SetLive(int role, int value) { Live[role] = value; Version++; }
        public static void SetStock(int role, int value) { Stock[role] = value; Version++; }
        internal static void AddShop(PayableShop shop) => ShopsCache.Add(shop);

        public static void Clear()
        {
            Array.Clear(Live, 0, Live.Length);
            Array.Clear(Stock, 0, Stock.Length);
            ShopsCache.Clear();
            Version = 0; ResetCalls = RefreshCalls = HookCalls = 0; RefreshResult = true;
        }
    }

    /// <summary>
    /// Assistant coordinator stand-in: the real coordinator lives in
    /// PatchEconomy_BankAssistants.cs (its own file, covered by the real 2.4 build and the
    /// root-owned AutoRestock regression). Only the reservation/gate surface the bank code
    /// calls is modelled here, with observable calls for the scope tests.
    /// </summary>
    internal static class BankAssistantCoordinator
    {
        internal static Banker MainBanker;
        internal static bool LeaseValid = true;
        internal static readonly List<int> Reserved = new List<int>();
        internal static readonly List<(int Index, GameObject Actor, bool ReturnHome)> Releases =
            new List<(int, GameObject, bool)>();
        internal static int ReserveCalls, Teleports;

        internal static bool IsCurrentRestockBanker(Banker banker)
            => banker != null && ReferenceEquals(banker, MainBanker)
                && ModConfig.Enabled.Value && NetworkBigBoss.HasWorldAuth
                && Time.timeScale > 0f
                && Managers.Inst != null && Managers.Inst.game != null
                && Managers.Inst.game.state == Game.State.Playing;

        internal static bool RestockContextReady() => IsCurrentRestockBanker(MainBanker);

        internal static bool TryReserveForRestock(out int index, out GameObject actor, bool allowSecondBusyBorrow = true)
        {
            ReserveCalls++;
            index = -1;
            actor = null;
            if (!LeaseValid || !RestockContextReady()) return false;
            index = Reserved.Count;
            Reserved.Add(index);
            actor = Sim.NewActor("Assistant" + index, Managers.Inst.world.gameLayer.transform);
            return true;
        }

        internal static bool RestockReservationValid(int index, GameObject actor)
            => LeaseValid && actor != null && actor.Alive && RestockContextReady();

        internal static bool PlaceRestockAssistant(int index, GameObject actor, Vector3 position, float faceX)
            => actor != null && actor.Alive;

        internal static bool MoveRestockAssistant(int index, GameObject actor, float targetX,
            float speed, float deltaTime, out bool arrived)
        {
            arrived = false;
            return actor != null && actor.Alive;
        }

        internal static void ReleaseRestockAssistant(int index, GameObject actor, bool returnHome)
        {
            Releases.Add((index, actor, returnHome));
            if (returnHome && actor != null && actor.Alive) Teleports++;
            Reserved.Remove(index);
        }

        internal static void ResetCoord()
        {
            MainBanker = null;
            LeaseValid = true;
            Reserved.Clear();
            Releases.Clear();
            ReserveCalls = Teleports = 0;
        }
    }

    /// <summary>Assistant bridge surface the bank file calls (no-op stand-in).</summary>
    internal static class PatchEconomy_BankAssistants
    {
        internal static int EnsureCalls;
        internal static bool Bound;

        public static void EnsureForMainBanker(Banker banker)
        {
            EnsureCalls++;
            Bound = true;
        }

        internal static bool IsBound(Banker banker) => Bound && banker != null;
    }
}

public class BiomeData { public static BiomeData Current = new BiomeData(); public T GetAssetSwapForThis<T>(T original) where T : UnityEngine.Object => original; }

namespace KingdomEnhancedMod {
internal static class MusketeerIdentity { internal static bool TryGetRestockCounts(out int live,out int guns) { live=guns=0; return false; } }
internal static class MusketeerShop {
 internal const int Price=4; internal enum AutoPurchaseResult { Rejected,Purchased,PaidUncertain }
 internal static bool TryGetAutoRestockTarget(out Payable target) { target=null;return false; }
 internal static bool CanAutoRestock(Payable target,out string reason) { reason="disabled in bank scope fixture"; return false; }
 internal static AutoPurchaseResult PurchaseForAutoRestock(Payable target,Banker banker,System.Action onDebited,out string reason) { throw new System.InvalidOperationException("unexpected musketeer call in bank scope fixture"); }
} }

namespace KingdomEnhancedMod {
/// <summary>
/// 边界替身：本套件不覆盖金币哥布林。银行补丁若意外触到 courier 身份门，立即以明确的
/// NotSupportedException 暴露越界，绝不给出可能被当成 courier 验收的答案。
/// </summary>
internal static class CoinCourierBankScope {
 internal static bool IsCurrentAuthorityBanker(Banker banker) => throw new System.NotSupportedException("coin courier scope is not covered by the greek bank fixture");
} }

// Data-only game boundary: MainBankerFixedDomain excludes the production wall-spot marker.
// The selection algorithm remains linked production code; no wall-placement logic is modelled.
namespace KingdomEnhancedMod
{
    internal static class PatchWorld_WallSpots
    {
        internal const string MarkerPrefix = "KEM_WallSpot";
    }
}

namespace KingdomEnhancedMod
{
    internal static class CitizenHallRestock
    {
        internal static bool IsReady => false;
        internal static long Version => 0;
        internal static int TotalCount => 0;
        internal static int SafeCount => 0;
        internal static int UnshelteredSafeCount => 0;
        internal static int MaxAvailable => 0;
        internal static int EligibleCount => 0;
        internal static bool Refresh(Managers managers, bool force) => false;
        internal static bool TryWallBounds(Kingdom kingdom, out float left, out float right)
        { left = right = 0f; return false; }
        internal static void Reset() { }
        internal static void GetPayables(System.Collections.Generic.List<Payable> output) => output.Clear();
        internal static int Available(Payable target) => -1;
        internal static bool CanPurchase(Payable target, out string reason)
        { reason = "unavailable"; return false; }
    }
}
