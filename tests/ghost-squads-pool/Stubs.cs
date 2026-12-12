using UnityEngine;

namespace UnityEngine
{
    public class Object
    {
        private static readonly Queue<GameObject> PendingDestroy = new();
        private static int _nextPointer;
        public IntPtr Pointer { get; private set; } = new(++_nextPointer);
        internal bool Destroyed;
        protected void RenewPointer() => Pointer = new IntPtr(++_nextPointer);

        // Unity keeps the managed wrapper after its native object is gone.
        public static bool operator ==(Object first, Object second)
        {
            if (first is null) return second is null || second.Destroyed;
            if (second is null) return first.Destroyed;
            return ReferenceEquals(first, second);
        }

        public static bool operator !=(Object first, Object second) => !(first == second);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => base.GetHashCode();

        public static GameObject Instantiate(GameObject prefab, Transform parent, bool preserveWorld)
        {
            Resources.CloneCount++;
            return prefab.Clone(parent);
        }

        public static void DontDestroyOnLoad(GameObject obj) => obj.Persistent = true;
        public static void Destroy(GameObject obj) => PendingDestroy.Enqueue(obj);

        public static void EndFrame()
        {
            while (PendingDestroy.TryDequeue(out var obj))
                if (obj != null) obj.DestroyNow();
        }
    }

    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform => gameObject.transform;
        public T TryCast<T>() where T : class => this as T;

        internal Component CloneFor(GameObject owner)
        {
            var copy = (Component)MemberwiseClone();
            copy.RenewPointer();
            copy.gameObject = owner;
            return copy;
        }

    }

    public sealed class GameObject : Object
    {
        private Component _component;
        public string name;
        public Transform transform;
        public bool activeSelf = true;
        public bool activeInHierarchy => activeSelf && (transform.Parent?.gameObject.activeInHierarchy ?? true);
        internal bool Persistent;

        public GameObject(string name)
        {
            this.name = name;
            transform = new Transform(this);
        }

        public T Attach<T>(T component) where T : Component
        {
            _component = component;
            component.gameObject = this;
            return component;
        }

        public T GetComponent<T>() where T : Component => _component as T;

        public void SetActive(bool active)
        {
            bool wasActive = activeInHierarchy;
            activeSelf = active;
            if (wasActive && !activeInHierarchy && _component is Pool pool) pool.OnDisable();
        }

        internal GameObject Clone(Transform parent)
        {
            var copy = new GameObject(name) { activeSelf = activeSelf };
            copy.transform.SetParent(parent, false);
            if (_component != null) copy.Attach(_component.CloneFor(copy));
            return copy;
        }

        internal void DestroyNow()
        {
            foreach (var child in transform.Children.ToArray()) child.gameObject.DestroyNow();
            SetActive(false);
            transform.SetParent(null, false);
            Destroyed = true;
            if (_component is not null) _component.Destroyed = true;
        }
    }

    public sealed class Transform(GameObject owner)
    {
        public GameObject gameObject = owner;
        public Transform Parent { get; private set; }
        public List<Transform> Children { get; } = new();
        public Vector3 position;
        public Vector3 localScale;

        public void SetParent(Transform parent, bool preserveWorld)
        {
            Parent?.Children.Remove(this);
            Parent = parent;
            Parent?.Children.Add(this);
        }
    }

    public static class Resources
    {
        private static readonly Dictionary<string, Object> Assets = new();
        public static int LoadCount;
        public static int CloneCount;

        public static void Register(string path, Object asset) => Assets.Add(path, asset);

        public static T Load<T>(string path) where T : Object
        {
            LoadCount++;
            return Assets.TryGetValue(path, out var asset) ? asset as T : null;
        }

        public static T[] LoadAll<T>(string path) where T : Component
        {
            LoadCount++;
            return Assets.Where(entry => entry.Key.StartsWith(path + "/"))
                .Select(entry => (entry.Value as GameObject)?.GetComponent<T>())
                .Where(component => component != null).ToArray();
        }

        // Only raw ghost templates are resource roots in this fixture. Their clones retain
        // the projectile dependencies copied by Instantiate, independently of the templates.
        public static void UnloadUnusedAssets()
        {
            foreach (var asset in Assets.Values)
            {
                if (asset is GameObject prefab) prefab.DestroyNow();
                else asset.Destroyed = true;
            }
            Assets.Clear();
        }
    }

    public struct Vector3 { public float x; }
    public struct Quaternion { public static Quaternion identity => default; }
    public static class Time { public static float time; }
}

public sealed class Pool : Component
{
    private static readonly Dictionary<GameObject, Pool> ByPrefab = new();
    public GameObject prefab;
    public bool sync;
    public short syncID;
    public int DisableCount { get; private set; }
    public Pool PrefabMappingAtDisable { get; private set; }

    public void OnDisable()
    {
        DisableCount++;
        PrefabMappingAtDisable = GetPoolFromPrefabAsset(prefab);
        ByPrefab.Remove(prefab);
    }

    public static Pool GetPoolFromPrefabAsset(GameObject prefab) => ByPrefab.GetValueOrDefault(prefab);
    public static void Register(Pool pool) => ByPrefab[pool.prefab] = pool;
    public static void ClearPrefabTable() => ByPrefab.Clear();
    public static bool FailSpawn;
    public static GameObject SpawnGO(GameObject prefab, Vector3 position, Quaternion rotation,
        Transform parent, bool force, bool inactive, bool sync)
    {
        if (FailSpawn) throw new InvalidOperationException("Injected spawn failure");
        if (GetPoolFromPrefabAsset(prefab) == null) throw new InvalidOperationException("Missing pool: " + prefab.name);
        var spawned = prefab.Clone(parent);
        spawned.transform.position = position;
        spawned.SetActive(!inactive);
        return spawned;
    }
}

public sealed class PoolManager : Component
{
    public List<Pool> cachedPools = new();
    public Il2CppSystem.Collections.Generic.Dictionary<string, Pool> cachedNamePoolPairs = new();
    public Il2CppSystem.Collections.Generic.Dictionary<int, Pool> cachedSyncIdPoolPairs = new();

    public Pool[] GetComponentsInChildren<T>(bool includeInactive = false) => transform.Children
        .Select(child => child.gameObject)
        .Where(child => includeInactive || child.activeInHierarchy)
        .Select(child => child.GetComponent<Pool>()).ToArray();

    public Pool CreatePoolFor(GameObject prefab)
    {
        var poolObject = new GameObject("Pool_" + prefab.name);
        poolObject.transform.SetParent(transform, false);
        var pool = poolObject.Attach(new Pool { prefab = prefab });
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

namespace Il2CppSystem.Collections.Generic
{
    public class Dictionary<TKey, TValue> : System.Collections.Generic.Dictionary<TKey, TValue> { }
}

public class WarriorGhostLeader : HelsGhost
{
    public GameObject _spawnEffectPrefab;
    public GameObject _deSpawnEffectPrefab;
}
public class WarriorGhostLeaderGreece : WarriorGhostLeader { }
public class WarriorGhost : HelsGhost
{
    public ArrowAttack _arrowAttack;
    public ArrowAttack _fireArrowAttack;
    public Arrow _arrowPrefab;
}
public class WarriorGhostGreece : WarriorGhost { }
public class Arrow : Component { }
public class ArrowAttack : Component { public Arrow _arrowPrefab; }
public interface IGhostHolder { }
public class HelsGhost : Component
{
    public IGhostHolder GhostHolder;
    public Component Summoner;
    public int Duration;
    public int FormationPos = -1;
    public bool CountdownStarted { get; private set; }
    public WarriorGhostLeader FormationLeader { get; private set; }
    public void StartDeathCountdown() => CountdownStarted = true;
    public void AddToFormation(ref WarriorGhostLeader leader)
    {
        if (this is WarriorGhostLeader self) leader = self;
        FormationLeader = leader;
    }
}
public class SummonGhostSteedAbility : Component, IGhostHolder
{
    public Component _rider;
    public WarriorGhostLeader _vanguardPrefab;
    public WarriorGhost _archerPrefab;
    public int _vanguardsToSpawn;
    public int _archersToSpawn;
    public List<HelsGhost> _activeGhosts = new();
    public float _cooldown;
    public int StartedCoroutines { get; private set; }
    public int StatusUpdates { get; private set; }
    public bool FogActive { get; private set; }
    public bool CooldownStarted { get; private set; }
    private readonly List<System.Collections.IEnumerator> _coroutines = new();

    public void Activate()
    {
        for (int i = 0; i < _vanguardsToSpawn; i++)
            _activeGhosts.Add(_vanguardPrefab.gameObject.Clone(null).GetComponent<HelsGhost>());
        for (int i = 0; i < _archersToSpawn; i++)
            _activeGhosts.Add(_archerPrefab.gameObject.Clone(null).GetComponent<HelsGhost>());
        UpdateSummonStatus();
        FogActive = true;
    }
    public void DespawnUnits() { }
    public void RemoveActiveGhost() { }
    public void UpdateSummonStatus()
    {
        if (!KingdomEnhancedMod.SummonGhostSteedAbility_UpdateSummonStatus_Teardown_Guard_Patch.Prefix(this)) return;
        StatusUpdates++;
        if (_activeGhosts.Count > 0) return;
        FogActive = false;
        CooldownStarted = true;
    }
    public void StartCoroutine(System.Collections.IEnumerator routine)
    {
        StartedCoroutines++;
        if (routine.MoveNext()) _coroutines.Add(routine);
    }
    public void AdvanceCoroutines()
    {
        foreach (var routine in _coroutines.ToArray())
            if (!routine.MoveNext()) _coroutines.Remove(routine);
    }
}
public class BiomeHolder : UnityEngine.Object
{
    public static BiomeHolder Inst = new();
    public const int GreeceBiomeIndex = 5;
    public int BiomeIndex;
    public BiomeData[] biomeData = new BiomeData[7];
    public string[] biomePathStrings = new string[7];
}
public class BiomeData : UnityEngine.Object { public PrefabSwapData swapData; }
public class PrefabSwapData { public List<PrefabSwap> prefabSwapPool = new(); }
public class PrefabSwap { public GameObject original; public GameObject swap; }
public class Managers : UnityEngine.Object
{
    public static Managers Inst = new();
    public PoolManager pools;
}
public static class NetworkBigBoss { public static bool HasWorldAuth; }

namespace KingdomEnhancedMod
{
    public static class WorldShopPlan { public const int EgyptBiomeIndex = 6; }
    public static class ModConfig
    {
        public static readonly Setting Enabled = new();
        public static readonly CountSetting FlailOfAnubisWarriorCount = new(4);
        public static readonly CountSetting FlailOfAnubisGreeceSquadCount = new(2);
        public static readonly CountSetting FlailOfAnubisNorseSquadCount = new(2);
        public sealed class Setting { public bool Value = true; }
        public sealed class CountSetting(int value) { public int Value = value; }
    }
    public class KingdomEnhancedPlugin
    {
        public static KingdomEnhancedPlugin Instance = new();
        public TestLog LogSource = new();
    }
    public class TestLog
    {
        public List<string> Errors = new();
        public void LogInfo(string message) { }
        public void LogError(string message) => Errors.Add(message);
    }
}

namespace HarmonyLib
{
    public sealed class HarmonyPatch(Type type, string method) : Attribute
    {
        public Type Type { get; } = type;
        public string Method { get; } = method;
    }
    public sealed class HarmonyPrefix : Attribute { }
    public sealed class HarmonyPostfix : Attribute { }
    public sealed class HarmonyFinalizer : Attribute { }
}

namespace BepInEx.Unity.IL2CPP.Utils.Collections
{
    public static class CoroutineExtensions
    {
        public static System.Collections.IEnumerator WrapToIl2Cpp(this System.Collections.IEnumerator routine)
            => routine;
    }
}
