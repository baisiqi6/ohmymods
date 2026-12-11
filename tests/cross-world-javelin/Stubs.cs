using UnityEngine;

namespace UnityEngine
{
    public class Object
    {
        private static readonly Queue<GameObject> PendingDestroy = new();
        internal bool Destroyed;

        public static bool operator ==(Object a, Object b)
        {
            if (a is null) return b is null || b.Destroyed;
            if (b is null) return a.Destroyed;
            return ReferenceEquals(a, b);
        }

        public static bool operator !=(Object a, Object b) => !(a == b);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => base.GetHashCode();

        public static void Destroy(GameObject obj) => PendingDestroy.Enqueue(obj);
        public static void EndFrame()
        {
            while (PendingDestroy.TryDequeue(out var obj))
            {
                obj.SetActive(false);
                obj.Destroyed = true;
                if (obj.Component is not null) obj.Component.Destroyed = true;
            }
        }
    }

    public class Component : Object
    {
        public GameObject gameObject;
        public bool CompareTag(string tag) => gameObject.CompareTag(tag);
    }

    public sealed class GameObject(string name, string tag = "Untagged") : Object
    {
        public readonly string name = name;
        public bool activeSelf { get; private set; } = true;
        internal Component Component { get; private set; }
        public bool ThrowOnCompareTag { get; set; }

        public T Attach<T>(T component) where T : Component
        {
            Component = component;
            component.gameObject = this;
            return component;
        }

        public T GetComponent<T>() where T : Component => Component as T;

        public bool CompareTag(string expected) => ThrowOnCompareTag
            ? throw new InvalidOperationException("Cannot read tag")
            : tag == expected;

        public void SetActive(bool active)
        {
            bool wasActive = activeSelf;
            activeSelf = active;
            if (wasActive && !active && Component is Pool pool) pool.OnDisable();
        }
    }

    public static class Resources
    {
        public static readonly Dictionary<string, GameObject> Assets = new();
        public static readonly List<string> Loads = new();

        public static T Load<T>(string path) where T : Object
        {
            Loads.Add(path);
            return Assets.GetValueOrDefault(path) as T;
        }
    }
}

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string methodName) { }
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class HarmonyPrefix : Attribute { }
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class HarmonyPostfix : Attribute { }
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class HarmonyFinalizer : Attribute { }
}

namespace Il2CppSystem
{
    public sealed class Nullable<T> where T : struct
    {
        public Nullable() { }
        public Nullable(T value)
        {
            HasValue = true;
            Value = value;
        }
        public bool HasValue { get; }
        public T Value { get; }
    }
}

public sealed class Castle : Component
{
    public enum Level { Castle1, Castle2, Castle3, Castle4, Castle5, Castle6 }
    public Level level;
}

public class DroppableTool : Component { }

public sealed class PayableShop : Component
{
    public enum ShopType { JavelinShop = 16 }
    public DroppableTool itemPrefab;
}

public enum Side { Left, Right }

public sealed class ShopPlanner : Component
{
    public Dictionary<PayableShop.ShopType, GameObject> shopTypePrefabPairs = new();
    public List<GameObject> raisingShops = new();
    public GameObject[] _placedShops = new GameObject[17];
    public List<(PayableShop.ShopType Type, Il2CppSystem.Nullable<Side> Side)> _queuedShopPlacements = new();

    public int StatusReads { get; private set; }
    public int QueueCalls { get; private set; }
    public bool ThrowOnQueue { get; set; }

    public bool IsPlacedOrQueued(PayableShop.ShopType type)
    {
        StatusReads++;
        return _placedShops[(int)type] != null || _queuedShopPlacements.Any(entry => entry.Type == type);
    }

    public void QueueNewShopForPlacement(PayableShop.ShopType type, Il2CppSystem.Nullable<Side> side)
    {
        // Mirrors IL2CPP wrapper calling Il2CppObjectBaseToPtrNotNull(side) before unboxing.
        if (side is null) throw new NullReferenceException("IL2CPP interop rejects C# null for boxed Nullable<Side>");
        QueueCalls++;
        if (ThrowOnQueue) throw new InvalidOperationException("Cannot queue shop");
        _queuedShopPlacements.Add((type, side));
    }
}

public sealed class BiomeHolder : Component
{
    public static BiomeHolder Inst;
    public const int GreeceBiomeIndex = 5;
    public int BiomeIndex;
}

public static class NetworkBigBoss
{
    public static bool HasWorldAuth;
}

public sealed class Managers : Component
{
    public static Managers Inst;
    public ShopPlanner shopPlanner;
    public Holder holder;
    public PoolManager pools;
}

public class Character : Component { }

public sealed class JavelinThrower : Character
{
    public ArrowAttack _arrowAttack;
}

public sealed class ArrowAttack : UnityEngine.Object
{
    public Arrow _arrowPrefab;
}

public sealed class Arrow : Component
{
    public DroppableTool _droppableTool;
}

public sealed class Holder : Component
{
    public Dictionary<string, Character> tagCharacterPairs = new();
}

public sealed class Pool : Component
{
    private static readonly Dictionary<GameObject, Pool> ByPrefab = new();
    public PoolManager Manager;
    public GameObject prefab;
    public int preload = 7;
    public bool sync;
    public short syncID = -1;
    public int capacity = 9;
    public bool expendable = true;

    public static Pool GetPoolFromPrefabAsset(GameObject prefab) => ByPrefab.GetValueOrDefault(prefab);
    internal static void Register(Pool pool) => ByPrefab[pool.prefab] = pool;
    internal static void ClearPrefabTable() => ByPrefab.Clear();

    // Native removal is not owner-checked. Late OnDisable can erase the replacement's keys.
    public void OnDisable()
    {
        ByPrefab.Remove(prefab);
        Manager.cachedNamePoolPairs.Remove(prefab.name);
        if (sync) Manager.cachedSyncIdPoolPairs.Remove(syncID);
        Manager.cachedPools.Remove(this);
    }
}

public sealed class PoolManager : Component
{
    public List<Pool> cachedPools = new();
    public Dictionary<string, Pool> cachedNamePoolPairs = new();
    public Dictionary<int, Pool> cachedSyncIdPoolPairs = new();
    public readonly List<Pool> Created = new();

    public T[] GetComponentsInChildren<T>() where T : Component => Created
        .Where(pool => pool != null && pool.gameObject.activeSelf).OfType<T>().ToArray();

    public Pool CreatePoolFor(GameObject prefab)
    {
        var pool = new GameObject("Pool_" + prefab.name).Attach(new Pool { Manager = this, prefab = prefab });
        Created.Add(pool);
        Pool.Register(pool);
        return pool;
    }

    public void InitPools()
    {
        cachedPools.Clear();
        cachedNamePoolPairs.Clear();
        cachedSyncIdPoolPairs.Clear();
        Pool.ClearPrefabTable();
    }
}

public sealed class Boat : Component
{
    public int maxJavelinThrower;
    public void OnEnable() { }
}

namespace KingdomEnhancedMod
{
    public static class ModConfig
    {
        public static readonly Setting Enabled = new();
        public sealed class Setting { public bool Value { get; set; } }
    }

    public sealed class KingdomEnhancedPlugin
    {
        public static KingdomEnhancedPlugin Instance;
        public readonly TestLog LogSource = new();
    }

    public sealed class TestLog
    {
        public readonly List<string> Info = new();
        public readonly List<string> Warnings = new();
        public readonly List<string> Errors = new();
        public void LogInfo(object message) => Info.Add(message.ToString());
        public void LogWarning(object message) => Warnings.Add(message.ToString());
        public void LogError(object message) => Errors.Add(message.ToString());
    }
}
