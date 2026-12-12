using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)]
    sealed class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string method, Type[] arguments) { }
    }

    [AttributeUsage(AttributeTargets.Method)]
    sealed class HarmonyPostfix : Attribute { }
}

namespace UnityEngine
{
    public class Object
    {
        private static long _next;
        public IntPtr Pointer { get; } = new(++_next);
        public bool Destroyed { get; private set; }

        public static void Destroy(Object obj)
        {
            if (obj == null) return;
            if (obj is GameObject go) go.DestroyContents();
            obj.Destroyed = true;
        }

        public static bool operator ==(Object a, Object b)
        {
            bool aNull = ReferenceEquals(a, null) || a.Destroyed;
            bool bNull = ReferenceEquals(b, null) || b.Destroyed;
            return aNull || bNull ? aNull && bNull : ReferenceEquals(a, b);
        }

        public static bool operator !=(Object a, Object b) => !(a == b);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => Pointer.GetHashCode();
    }

    public class Component : Object
    {
        protected Component(GameObject root = null) { gameObject = root; }
        public GameObject gameObject { get; internal set; }
        public Transform transform => gameObject.transform;
    }

    public struct Vector3
    {
        public float x, y, z;
        public static Vector3 one => new(1f, 1f, 1f);
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t)
            => new(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
    }

    public record struct Vector2(float X, float Y);
    public record struct Rect(float X, float Y, float Width, float Height)
    {
        public float x { get => X; set => X = value; }
        public float y { get => Y; set => Y = value; }
        public bool Contains(Vector2 point)
            => point.X >= X && point.X < X + Width && point.Y >= Y && point.Y < Y + Height;
    }
    public record struct Color(float R, float G, float B, float A)
    {
        public static Color white => new(1f, 1f, 1f, 1f);
    }
    public record struct Color32(byte R, byte G, byte B, byte A);
    public enum TextureFormat { RGBA32 }
    public enum FilterMode { Point }
    public enum TextureWrapMode { Clamp }
    public enum SpriteMeshType { FullRect }

    public class Texture2D : Object
    {
        public Texture2D(int width, int height, TextureFormat format, bool mipmap)
        {
            this.width = width;
            this.height = height;
        }
        public readonly int width, height;
        public FilterMode filterMode;
        public TextureWrapMode wrapMode;
        public void SetPixels32(Color32[] pixels) { }
        public void Apply(bool mipmap, bool noLongerReadable) { }
    }

    public class Sprite : Object
    {
        public Rect Region;
        public Vector2 NormalizedPivot;
        public float PixelsPerUnit;

        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float ppu,
            uint extrude, SpriteMeshType meshType)
            => new() { Region = rect, NormalizedPivot = pivot, PixelsPerUnit = ppu };
    }

    public class Shader : Object { }

    public class Material : Object
    {
        public Material(Shader shader) { }
    }

    public class SpriteRenderer : Component
    {
        public Sprite sprite;
        public Material sharedMaterial = new(null);
        public Color color = Color.white;
        public bool enabled = true;
        public int sortingLayerID, sortingOrder;
    }

    public enum AnimatorUpdateMode { Normal, UnscaledTime }
    public enum AnimatorCullingMode { AlwaysAnimate, CullCompletely }
    public class RuntimeAnimatorController : Object { }

    public class Animator : Component
    {
        public RuntimeAnimatorController runtimeAnimatorController;
        public AnimatorUpdateMode updateMode;
        public AnimatorCullingMode cullingMode;
        public bool enabled;
        public int StateHash, Layer;
        public float Phase;
        public static int StringToHash(string name) => StringComparer.Ordinal.GetHashCode(name);

        public void Play(int state, int layer, float phase)
        {
            if (!gameObject.activeInHierarchy || !enabled || !gameObject.GetComponent<SpriteRenderer>().enabled)
                throw new InvalidOperationException("Animator must start on the visible node");
            gameObject.Events.Add("play");
            StateHash = state;
            Layer = layer;
            Phase = phase;
        }

        public void Update(float delta)
        {
            if (delta != 0f || gameObject.Events[^1] != "play")
                throw new InvalidOperationException("Expected zero-delta evaluation immediately after Play");
            gameObject.Events.Add("update(0)");
        }

        public void AdvanceFrame(float unscaledDelta)
        {
            if (enabled && gameObject.activeInHierarchy)
                Phase = (Phase + unscaledDelta * (updateMode == AnimatorUpdateMode.Normal ? Time.timeScale : 1f)) % 1f;
        }
    }

    public class Transform(GameObject owner) : Component(owner)
    {
        public Transform parent;
        public Vector3 localScale = Vector3.one;
        public Vector3 position;
        public readonly List<Transform> Children = new();

        public void SetParent(Transform value, bool keepWorld)
        {
            parent?.Children.Remove(this);
            parent = value;
            parent?.Children.Add(this);
        }
    }

    public record struct Scene(int handle);

    public class GameObject : Object
    {
        public static readonly List<GameObject> Created = new();
        private readonly Dictionary<Type, object> _components = new();
        public readonly Transform transform;
        public readonly string name;
        public readonly List<string> Events = new();
        public bool activeSelf { get; private set; } = true;
        public bool activeInHierarchy => activeSelf && (transform.parent == null || transform.parent.gameObject.activeInHierarchy);
        public Scene scene;
        public int ComponentReads;

        public GameObject(string name)
        {
            this.name = name;
            transform = new Transform(this);
            Created.Add(this);
        }
        public void SetActive(bool value)
        {
            Events.Add(value ? "activate" : "deactivate");
            activeSelf = value;
        }

        internal void DestroyContents()
        {
            SetActive(false);
            foreach (Transform child in transform.Children.ToArray()) Destroy(child.gameObject);
            foreach (object component in _components.Values)
                if (component is Object obj) Destroy(obj);
            transform.SetParent(null, false);
            Destroy(transform);
        }
        public T AddComponent<T>() where T : class, new() => Put(new T());
        public T Put<T>(T value) where T : class
        {
            _components[typeof(T)] = value;
            if (value is Component component) component.gameObject = this;
            return value;
        }
        public T GetComponent<T>() where T : class
        {
            ComponentReads++;
            return _components.TryGetValue(typeof(T), out object component) ? (T)component : null;
        }
        public T GetComponentInChildren<T>() where T : class
        {
            T component = GetComponent<T>();
            if (component != null) return component;
            foreach (Transform child in transform.Children)
            {
                if (!child.gameObject.activeSelf) continue;
                component = child.gameObject.GetComponentInChildren<T>();
                if (component != null) return component;
            }
            return null;
        }
    }

    public static class Time
    {
        public static float time, deltaTime, timeScale;
    }

    public static class LayerMask
    {
        public static int Mask = 1;
        public static int GetMask(string name) => Mask;
    }
}

enum CurrencyType { Coins, Gems }

class DroppableCurrency : Component { }
class CurrencyConfig { public DroppableCurrency Prefab { get; set; } }
class CurrencyManager : UnityEngine.Object
{
    public CurrencyConfig Config { get; set; }
    public int Reads { get; private set; }

    public bool TryGetData(CurrencyType type, out CurrencyConfig config)
    {
        Reads++;
        config = Config;
        return type == CurrencyType.Coins && config != null;
    }
}
class BiomeData : UnityEngine.Object
{
    public static BiomeData Current { get; set; }
    public BiomeData baseData { get; set; }
    public BiomeSwapData swapData { get; set; } = new();
}
class BiomeSwapData : UnityEngine.Object
{
    public record PrefabSwap(GameObject original, GameObject swap);
    public record AnimatorSwap(RuntimeAnimatorController original, RuntimeAnimatorController swap);
    public record SpriteSwap(Sprite original, Sprite swap);

    public readonly List<PrefabSwap> prefabSwapPool = new();
    public readonly List<AnimatorSwap> animatorSwapPool = new();
    public readonly List<SpriteSwap> spriteSwapPool = new();
    public Func<GameObject, GameObject> PrefabLookup { get; set; } = original => original;

    public GameObject GetPrefabSwap(GameObject original) => PrefabLookup(original);
}
class CurrencyMap<T>
{
    public T Coins;
    public T this[CurrencyType type] => Coins;
}
class Sound
{
    public int Calls;
    public bool Throws;
    public void Play(Vector3 point, bool a, bool b, bool c)
    {
        Calls++;
        if (Throws) throw new InvalidOperationException("test sound");
    }
}
class Wallet : UnityEngine.Object
{
    public GameObject gameObject;
    public int Balance, TotalCapacity = 5, payTaxesAbove = 1, Writes;
    public int PostfixCoinReads;
    private int _coinReads;
    public bool _payingTaxes, RefuseWrite, ThrowWrite, ThrowReadback;
    public Action AfterWrite;
    public Sound payTaxesSound;
    public CurrencyMap<Sound> currencyPickupSound;
    public int Coins
    {
        get
        {
            _coinReads++;
            return ThrowReadback && Writes > 0 ? throw new InvalidOperationException("test readback") : Balance;
        }
    }

    public void SetCurrency(CurrencyType type, int value)
    {
        Writes++;
        if (!RefuseWrite && type == CurrencyType.Coins) Balance = Math.Clamp(value, 0, TotalCapacity);
        AfterWrite?.Invoke();
        if (ThrowWrite) throw new InvalidOperationException("test setter threw after committing");
        int beforePostfix = _coinReads;
        KingdomEnhancedMod.PatchEconomy_TaxCollection.OnWalletCurrencyChanged(this, type);
        PostfixCoinReads += _coinReads - beforePostfix;
    }
}
class Damageable { public bool isDead; }
class Character : Component
{
    public bool grabbed, inert;
    public Damageable _damageable = new();
    public Wallet wallet;
    public Character(GameObject go) : base(go)
    {
        wallet = new Wallet { gameObject = go };
        go.Put(this);
    }
    public T GetComponent<T>() where T : class => gameObject.GetComponent<T>();
}
class Knight { }
class Beggar { }
class Peasant { }
class Worker { }
class Berserker { }
class Player { }
class Archer { }
class Farmer { }
class Fisher { }
class Embarkee { public bool IsEmbarked, IsTargetingEmbarkable; }
class Banker : UnityEngine.Object { public int Stash; }
class Kingdom : UnityEngine.Object
{
    public CharacterRoster _characters;
    public int RosterEnumerations;
    public Kingdom() => _characters = new CharacterRoster(this);

    public sealed class CharacterRoster(Kingdom owner) : IEnumerable<Character>
    {
        private readonly List<Character> _entries = new();
        public void Add(Character character) => _entries.Add(character);
        public IEnumerator<Character> GetEnumerator()
        {
            owner.RosterEnumerations++;
            return _entries.GetEnumerator();
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
    public readonly List<Portal> AllPortals = new();
    public float campfirePosition = 0f;
    public bool isDaytime = true;
    public float Left = -10f, Right = 10f;
}
class Portal : Component
{
    public Portal() : base(new GameObject("portal")) { }
    public enum State { Idle, Destroyed }
    public State state;
}
class World : UnityEngine.Object
{
    public Transform gameLayer = new GameObject("layer").transform;
}
class Game : UnityEngine.Object
{
    public enum State { Playing, Menu }
    public State state = State.Playing;
    public int currentLand;
}
class Director : UnityEngine.Object { public bool IsNight; public float currentTime = 12f; }
class EnemyManager : UnityEngine.Object { public bool isRedMoon, isDarkness; }
class Managers
{
    public static Managers Inst;
    public Kingdom kingdom = new();
    public World world = new();
    public CurrencyManager currency { get; set; }
    public Game game = new();
    public Director director = new();
    public EnemyManager enemies = new();
}
static class NetworkBigBoss { public static bool HasWorldAuth, IsOnline; }
static class Scanner
{
    public static readonly GameObject Enemy = new("enemy");
    public static int Calls;
    public static float LastHeight;
    public static Func<Vector3, float, bool> Enemies = (_, _) => false;
    public static GameObject ScanClosest(Transform probe, float radius, int mask, object filter,
        float behind, float height, bool both)
    {
        Calls++;
        LastHeight = height;
        return Enemies(probe.position, radius) ? Enemy : null;
    }
}

namespace KingdomEnhancedMod
{
    static class HeavyShieldIdentity
    {
        internal static GameObject CareerRoot;
        internal static bool IsKnownCareerRoot(GameObject root) => root == CareerRoot;
    }
    sealed class ToggleEntry { public bool Value = true; }
    static class ModConfig { public static ToggleEntry Enabled = new(), AutoTaxCollectionEnabled = new(); }
    static class GreekBankScope
    {
        public static bool IsActive = true;
        public static bool IsInCurrentLayer(Character character)
            => character.transform.parent == Managers.Inst.world.gameLayer;
    }
    enum TaxBankDepositOutcome { NotApplied, Applied, Indeterminate }
    static class PatchEconomy_Banker
    {
        public static TaxBankDepositOutcome Outcome;
        public static int Attempts;
        public static TaxBankDepositOutcome TryDepositOneForTax(Banker banker)
        {
            Attempts++;
            // Model an unknown result that did write. Refunding it would duplicate money.
            if (Outcome != TaxBankDepositOutcome.NotApplied) banker.Stash++;
            return Outcome;
        }
    }
    sealed class TestLog
    {
        public readonly List<string> Warnings = new();
        public readonly List<string> Infos = new();
        public void LogWarning(object value) => Warnings.Add(value.ToString());
        public void LogInfo(object value) => Infos.Add(value.ToString());
    }
    sealed class KingdomEnhancedPlugin
    {
        public static readonly KingdomEnhancedPlugin Instance = new();
        public readonly TestLog LogSource = new();
    }

    // Native movement/lease boundary. The actual shared eight-slot allocator is tested separately.
    static class BankAssistantCoordinator
    {
        public static Action<Banker, Managers, bool> TaxCollectionTickHook;
        public static Action<bool> TaxCollectionResetHook;
        public static Banker Banker;
        public static readonly GameObject[] Actors = new GameObject[8];
        public static readonly bool[] Reserved = new bool[8];
        public static readonly List<float> Placements = new();
        public static readonly List<bool> Returns = new();
        public static int Reservations;

        public static bool IsCurrentTaxBanker(Banker banker) => banker == Banker && GreekBankScope.IsActive;
        public static bool TryGetWallInterior(Kingdom kingdom, out float left, out float right)
        {
            left = kingdom.Left; right = kingdom.Right;
            return float.IsFinite(left) && float.IsFinite(right) && left <= right;
        }
        public static bool TryReserveForTax(int maxConcurrent, out int index, out GameObject actor)
        {
            if (Array.FindAll(Reserved, x => x).Length < maxConcurrent)
            {
                index = Array.IndexOf(Reserved, false);
                actor = Actors[index];
                Reserved[index] = true;
                Reservations++;
                return true;
            }
            index = -1; actor = null;
            return false;
        }
        public static bool TaxReservationValid(int index, GameObject actor)
            => Reserved[index] && Actors[index] == actor && actor.activeInHierarchy;
        public static bool PlaceTaxAssistant(int index, GameObject actor, Vector3 position, float faceX)
        {
            actor.transform.position = position;
            Placements.Add(position.x);
            return true;
        }
        public static bool MoveTaxAssistant(int index, GameObject actor, float targetX, float speed,
            float deltaTime, out bool arrived)
        {
            Vector3 pos = actor.transform.position;
            float distance = targetX - pos.x;
            arrived = MathF.Abs(distance) <= speed * deltaTime;
            pos.x = arrived ? targetX : pos.x + MathF.CopySign(speed * deltaTime, distance);
            actor.transform.position = pos;
            return true;
        }
        public static bool FaceTaxAssistant(int index, GameObject actor, float faceX) => true;
        public static void ReleaseTaxAssistant(int index, GameObject actor, bool returnHome)
        {
            if (Actors[index] != actor || !Reserved[index]) return;
            Reserved[index] = false;
            Returns.Add(returnHome);
            if (returnHome) actor.transform.position = default;
        }
    }
}
