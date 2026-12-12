using UnityEngine;

namespace UnityEngine
{
    public class Object
    {
        public bool Destroyed;
        public static bool operator ==(Object left, Object right)
        {
            if (ReferenceEquals(left, null)) return ReferenceEquals(right, null) || right.Destroyed;
            if (ReferenceEquals(right, null)) return left.Destroyed;
            return ReferenceEquals(left, right);
        }
        public static bool operator !=(Object left, Object right) => !(left == right);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
        public static void Destroy(Object value) => value.Destroyed = true;
        public static void DontDestroyOnLoad(Object value) { }
        public static GameObject Instantiate(GameObject source, Transform parent) => new(source.name);
    }

    public sealed class GameObject(string name) : Object
    {
        public string name = name;
        public readonly Transform transform = new();
        public WarriorGhostLeader Leader;
        public void SetActive(bool value) { }
        public T GetComponent<T>() where T : class => Leader as T;
    }

    public sealed class Transform
    {
        public void SetParent(Transform parent, bool worldPositionStays) { }
    }

    public static class Resources
    {
        public static readonly Dictionary<string, Object> Assets = new();
        public static T Load<T>(string path) where T : Object => Assets.GetValueOrDefault(path) as T;
        public static T[] LoadAll<T>(string path) => Array.Empty<T>();
    }
}

public sealed class WarriorGhostLeader : UnityEngine.Object
{
    public GameObject gameObject;
    public GameObject _spawnEffectPrefab;
    public GameObject _deSpawnEffectPrefab;
}

public sealed class Persistent
{
    public bool persistObject;
    public bool persistInactive;
}

public sealed class Managers
{
    public static Managers Inst;
    public readonly PoolManager pools = new();
}

public sealed class PoolManager
{
    public readonly Dictionary<int, Pool> cachedSyncIdPoolPairs = new();
    public readonly Dictionary<string, Pool> cachedNamePoolPairs = new();
    public readonly List<Pool> cachedPools = new();
    public Pool GetPoolByPrefabName(string name) => cachedNamePoolPairs.GetValueOrDefault(name);
}

public sealed class Pool
{
    public bool sync;
    public short syncID;
    public GameObject Prefab;
    public static Pool GetPoolFromPrefabAsset(GameObject prefab)
        => Managers.Inst.pools.cachedPools.Find(pool => pool.Prefab == prefab);
}

public sealed class BiomeHolder
{
    public static BiomeHolder Inst;
    public readonly BiomeData[] biomeData = new BiomeData[7];
    public readonly string[] biomePathStrings = new string[7];
}

public sealed class BiomeData : UnityEngine.Object
{
    public readonly BiomeSwapData swapData = new();
}

public sealed class BiomeSwapData : UnityEngine.Object
{
    public readonly List<PrefabSwap> prefabSwapPool = new();
    public sealed class PrefabSwap : UnityEngine.Object
    {
        public GameObject original;
        public GameObject swap;
    }
}

namespace KingdomEnhancedMod
{
    internal static class WorldShopPlan
    {
        internal const int EgyptBiomeIndex = 6;
    }

    internal static class KingdomEnhancedPlugin
    {
        internal static Plugin Instance = new();
        internal sealed class Plugin
        {
            public readonly Logger LogSource = new();
        }
        internal sealed class Logger
        {
            public void LogInfo(string message) { }
        }
    }

    internal static class PatchRoles_Castle
    {
        internal static Pool EnsureEgyptKnightSquadPool(GameObject prefab, short id, int capacity, bool expendable)
        {
            var pm = Managers.Inst.pools;
            if (pm.cachedSyncIdPoolPairs.TryGetValue(id, out var existing)) return existing;
            var pool = new Pool { sync = true, syncID = id, Prefab = prefab };
            pm.cachedSyncIdPoolPairs.Add(id, pool);
            pm.cachedNamePoolPairs.Add(prefab.name, pool);
            pm.cachedPools.Add(pool);
            return pool;
        }
    }

    internal static partial class PatchRoles_EgyptKnightSquad
    {
        private static bool IsWorldPlaying() => true;
        private static void LogFailure(string stage, Exception error) => throw new InvalidOperationException(stage, error);
    }
}
