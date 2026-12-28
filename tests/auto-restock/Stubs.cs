// Stubs.cs — fake game/native/config/coordinator/counts/ledger APIs for the
// AutoRestock behavior tests. These model only observable surface behavior,
// never the production algorithm under test.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator *(Vector3 v, float s) => new Vector3(v.x * s, v.y * s, v.z * s);
        public static Vector3 one => new Vector3(1, 1, 1);
    }

    public readonly record struct Vector2(float x, float y)
    {
        public static Vector2 operator +(Vector2 a, Vector2 b) => new Vector2(a.x + b.x, a.y + b.y);
    }

    public struct Color(float red, float green, float blue, float alpha)
    {
        public float r = red, g = green, b = blue, a = alpha;
        public static Color white => new(1, 1, 1, 1);
    }
    public readonly record struct Color32(byte r, byte g, byte b, byte a);
    public readonly record struct Rect(float x, float y, float width, float height);
    public enum TextureFormat { RGBA32 }
    public enum FilterMode { Point }
    public enum TextureWrapMode { Clamp }
    public enum SpriteMeshType { FullRect }
    public enum AnimatorUpdateMode { Normal }
    public enum AnimatorCullingMode { AlwaysAnimate }

    public class Texture2D(int width, int height, TextureFormat format, bool mipChain) : Object
    {
        public readonly int Width = width, Height = height;
        public readonly TextureFormat Format = format;
        public readonly bool MipChain = mipChain;
        public Color32[] Pixels;
        public FilterMode filterMode;
        public TextureWrapMode wrapMode;
        public void SetPixels32(Color32[] pixels) => Pixels = pixels;
        public void Apply(bool updateMipmaps, bool makeNoLongerReadable) { }
    }

    public readonly record struct Bounds(Vector3 max);

    public class Sprite : Object
    {
        public Texture2D Texture;
        public Vector2 Pivot;
        public float PixelsPerUnit;
        public Bounds bounds;
        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float ppu, uint extrude, SpriteMeshType mesh)
            => new() { Texture = texture, Pivot = pivot, PixelsPerUnit = ppu };
    }

    public class Material : Object { }
    public class RuntimeAnimatorController : Object { }
    public class SpriteRenderer : Component
    {
        public bool enabled = true;
        public int sortingLayerID, sortingOrder;
        public Sprite sprite;
        public Material sharedMaterial;
        public Color color = Color.white;
    }
    public class Animator : Component
    {
        public bool enabled = true;
        public RuntimeAnimatorController runtimeAnimatorController;
        public AnimatorUpdateMode updateMode;
        public AnimatorCullingMode cullingMode;
        public int Updates;
        public float Phase;
        public int StateHash;
        public static int StringToHash(string state) => StringComparer.Ordinal.GetHashCode(state);
        public void Play(int state, int layer, float phase) { StateHash = state; Phase = phase; }
        public void Update(float deltaTime) => Updates++;
    }

    public struct Quaternion { public static Quaternion identity => default; }

    public static class Mathf
    {
        public static int Min(int a, int b) => a < b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Abs(float v) => Math.Abs(v);
        public static float MoveTowards(float a,float b,float step) => Math.Abs(b-a)<=step ? b : a+Math.Sign(b-a)*step;
    }

    public static class Random
    {
        public static float Range(float a, float b) => (a + b) * 0.5f;
    }

    public static class Time
    {
        public static float time;
        public static float unscaledTime => time;
        public static float deltaTime;
        public static float timeScale = 1f;
    }

    public struct Scene { public int handle; }

    public class Object
    {
        private static long _nextPointer = 0x900000;
        public virtual IntPtr Pointer { get; set; } = (IntPtr)(++_nextPointer);
        public bool Destroyed;
        public static void Destroy(Object value) => value.Destroyed = true;
    }

    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform;
    }

    public class Transform : Component
    {
        public Vector3 position;
        public Vector3 localScale = Vector3.one;
        public Transform Parent;
        public Transform parent => Parent;
        public void SetParent(Transform parent, bool worldPositionStays) => Parent = parent;
        public Vector3 InverseTransformPoint(Vector3 point) => point - position;
        public bool IsChildOf(Transform t)
        {
            for (Transform c = this; c != null; c = c.Parent)
                if (ReferenceEquals(c, t)) return true;
            return false;
        }
    }

    public class GameObject : Object
    {
        public readonly List<Component> Components = new();
        public T GetComponent<T>() where T : class => Components.OfType<T>().FirstOrDefault();
        public string Name;
        public string Tag;
        public bool Active = true;
        public int Id;
        public Scene Scene;
        public Transform Transform;
        public GameObject() { }
        public GameObject(string name) { Name = name; Transform = new Transform { gameObject = this }; }
        public T AddComponent<T>() where T : Component, new()
            => AutoRestockTests.Program.Fake.Attach(new T(), this);
        public T GetComponentInChildren<T>() where T : class => GetComponent<T>();
        public string name { get => Name; set => Name = value; }
        public bool CompareTag(string t) => Tag == t;
        public bool activeInHierarchy
        {
            get
            {
                for (Transform t = Transform; t != null; t = t.Parent)
                    if (!t.gameObject.Active || t.gameObject.Destroyed) return false;
                return true;
            }
        }
        public Transform transform => Transform;
        public bool activeSelf => Active;
        public Scene scene => Scene;
        public int GetInstanceID() => Id;
        public void SetActive(bool v) => Active = v;
    }
}

// ---------------------------------------------------------------------------
// Game interop stubs (global namespace, as the game assembly would expose).
// ---------------------------------------------------------------------------
public enum CurrencyType { Coins, Jade }

public class Game
{
    public enum State { Menu, Playing, Paused }
    public State state = State.Playing;
}

public class World
{
    public Transform gameLayer;
    public IntPtr Pointer;
}

public class Player
{
    public IntPtr Pointer;
    public System.Collections.Generic.List<DroppableCurrency> _floatingCurrency = new();
    public Payable selectedPayable;
    public Payable _completingPayable;
}

// Payable models the native surface both shop and ammo targets expose to the
// service: price/currency/selection/network fields plus the single native
// TransactionComplete purchase path. PayableShop adds only the shop-only slots.
public class Payable : Component
{
    public bool enabled = true;
    private IntPtr _ptr;
    public override IntPtr Pointer { get => gameObject?.Pointer ?? _ptr; set => _ptr = value; }
    public int Price = 1, priceIncrease;
    public float indicatorSpacing = 0.4f, NativeSpacing = 0.4f, NativeRowSpacing = 0.4f;
    public Vector2 indicatorOffset, coinOffset, payablePlacementExclusionOffset;
    public Func<int, Vector3> FloatingPosition;
    public readonly object _coinIndicatorsP1 = new(), _coinIndicatorsP2 = new();
    public CurrencyType Currency = CurrencyType.Coins;
    public bool forceBlockPayment;
    public bool selectedByP1, selectedByP2;
    public Player PlayerSelecting, interactingPlayer;
    public object parentHeaderRef = new object();
    public int _payRPCIndex = 1;
    public Func<Player, bool> CanPayF = _ => true;
    public int TransactionCompleteCalls;
    public float TransactionCompleteTime;
    public int BalanceAtPay = int.MinValue; // balance observed inside native purchase
    public int DeselectCalls;
    public bool DeselectThrows;
    public Action<Payable> TransactionCompleteF;

    public T TryCast<T>() where T : class => this as T;
    public virtual bool CanPay(Player p) => CanPayF(p);
    public Vector3 FloatingCoinPosition(int index)
    {
        if (FloatingPosition != null) return FloatingPosition(index);
        int bottom = Price <= 6 ? Price : Price / 2;
        bool top = index >= bottom && Price > 6;
        int column = top ? index - bottom : index;
        int rowCount = top ? Price - bottom : bottom;
        return transform.position + new Vector3(
            indicatorOffset.x + coinOffset.x + (column - 0.5f * (rowCount - 1)) * NativeSpacing,
            1.35f + indicatorOffset.y + coinOffset.y + (top ? NativeRowSpacing : 0f), -3.1f);
    }
    public float GetApproximateGameLayerPosition() => transform.position.x;
    public virtual void TransactionComplete()
    {
        TransactionCompleteCalls++;
        TransactionCompleteTime = Time.time;
        TransactionCompleteF?.Invoke(this);
    }
    public void Deselect(Player player)
    {
        DeselectCalls++;
        if (DeselectThrows) throw new InvalidOperationException("cleanup failed");
        selectedByP1 = selectedByP2 = false; PlayerSelecting = null;
    }
}

public class CitizenHousePayable : Payable
{
    public int _numberOfAvailableCitizens;
    public readonly List<GameObject> citizens = new();
}
public class Wall : Component { public bool isIntact = true; }

public class TowerKnight : Component { public bool enabled = true; }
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

public class WorkableBuilding { public bool UnderConstruction; }

public class Droppable : Component
{
    public string tag;
}

public class DroppableCurrency : Droppable { }

public class CurrencyIndicator : Component { public SpriteRenderer Renderer; }
public class CurrencyConfig { public DroppableCurrency Prefab; }

public class CurrencyManager : UnityEngine.Object
{
    public DroppableCurrency CoinPrefab;
    public CurrencyIndicator Indicator;
    public CurrencyIndicator GetCurrencyTypeIndicator(CurrencyType type) => Indicator;
    public bool TryGetData(CurrencyType type, out CurrencyConfig config)
    {
        config = CoinPrefab == null ? null : new CurrencyConfig { Prefab = CoinPrefab };
        return config != null;
    }
}

public enum Side { Left = -1, None = 0, Right = 1 }

public class EnemyManager : UnityEngine.Object
{
    public bool LeftSafe, RightSafe, ThrowOnQuery;

    public bool IsSideCompletelySafe(Side side) => side switch
    {
        Side.Left => LeftSafe,
        Side.Right => RightSafe,
        _ => throw new KeyNotFoundException()
    };

    public bool GetSafeSideOverride(Side side, out Side overrideSide)
    {
        if (ThrowOnQuery) throw new InvalidOperationException("Threat safety unavailable");
        Side opposite = side == Side.Left ? Side.Right : Side.Left;
        if (IsSideCompletelySafe(side) && !IsSideCompletelySafe(opposite))
        {
            overrideSide = opposite;
            return true;
        }
        overrideSide = side;
        return false;
    }
}

public class Managers
{
    public static Managers Inst;
    public World world;
    public Kingdom kingdom;
    public Game game;
    public Stats stats;
    public CurrencyManager currency;
    public EnemyManager enemies;
}

public class Kingdom : UnityEngine.Object
{
    private readonly List<PayableShield> _payableShields = new();
    public void AddPayableShield(PayableShield shield)
    {
        _payableShields.Add(shield);
        KingdomEnhancedMod.HermitTowerRestock.HookAddShield(this, shield);
    }
    public bool isDaytime = true;
    public bool HasBorderLoaded = true;
    public readonly Dictionary<Side, GameObject> intactWall = new() { [Side.Left] = null, [Side.Right] = null };
    public float GetBorderSideIntact(Side side) => intactWall[side]?.transform.position.x ?? 0f;
    public float campfirePosition;
    public Player playerOne, playerTwo;
    public Func<float, Player> CrownFinder = _ => new Player();
    public Player GetNearestPlayerWithCrown(float x) => CrownFinder(x);
}

public class Banker : Component { public int _stashedCoins; }

public class PayableShop : Payable
{
    public Droppable itemPrefab;
    public int maxItems = 99;
    public int _limitedNumItems = 99;
    public WorkableBuilding _workableBuilding = new WorkableBuilding();

    public int Items;                       // native stock
    public bool SuppressItemSpawn;           // #49: simulate a pay whose native body died
                                             // (swallowed NRE) before CreateItem ran
    public int GetItemCountCalls;
    public int GetItemCount() { GetItemCountCalls++; return Items; }
    public override void TransactionComplete()
    {
        base.TransactionComplete();
        if (!SuppressItemSpawn) Items++;
    }
}

public class PayableShopBaker : PayableShop { }

// Ammo targets: PayableWorkshopBarrel (role 6) and the FireTower's
// PayableComponent (role 7, same GameObject as its owner).
public interface IPayableComponentOwner { IntPtr Pointer { get; } }
public class FireTower : Component, IPayableComponentOwner
{
    public bool JobOpen = true;
    public bool JobAvailable() => JobOpen;
    public object _parentHeaderRef = new object(); public int _fireJarsActiveIndex = 1;
    public bool enabled = true;
    public override IntPtr Pointer { get => gameObject?.Pointer ?? base.Pointer; set => base.Pointer = value; }
    public int _maxFireJars = 9, _fireJarsActiveNum;
    public GameObject[] _fakeFireJars = Enumerable.Range(0,9).Select(_ => new GameObject()).ToArray();
}

public class PayableWorkshopBarrel : Payable { public RollableOilBarrel rollableBarrelPrefab = new() { gameObject = new GameObject() }; }
public class RollableOilBarrel : Component { }
public class BiomeData : UnityEngine.Object
{
    public static BiomeData Current = new();
    public static GameObject Swap;
    public BiomeData baseData;
    public BiomeSwapData swapData;
    public T GetAssetSwapForThis<T>(T original) where T : class => Swap as T ?? original;
}

public class BiomeSwapData : UnityEngine.Object
{
    public class Entry<T> { public T original, swap; }
    public readonly List<Entry<GameObject>> prefabSwapPool = new();
    public readonly List<Entry<Sprite>> spriteSwapPool = new();
    public readonly List<Entry<RuntimeAnimatorController>> animatorSwapPool = new();
    public GameObject GetPrefabSwap(GameObject original)
    {
        foreach (var entry in prefabSwapPool)
            if (entry.original == original) return entry.swap;
        return original;
    }
}

public class PayableComponent : Payable { public FireTower Owner; public IPayableComponentOwner _owner => Owner; }

public static class NetworkBigBoss
{
    public static bool HasWorldAuth = true;
    public static bool IsOnline = false;
    public static bool IsClientPresent = false;
    public static bool HasClientCaughtUp = true;
}

public static class Pool
{
    public static int SpawnCalls;
    public static bool PoolAssetAvailable = true;

    public static T Spawn<T>(T prefab, Vector3 pos, Quaternion rot, Transform parent = null, bool active = true) where T : Droppable
    {
        SpawnCalls++;
        throw new InvalidOperationException("unexpected physical coin spawn");
    }

    public static GameObject RequiredPoolPrefab;
    public static object GetPoolFromPrefabAsset(GameObject go) => PoolAssetAvailable && (RequiredPoolPrefab == null || RequiredPoolPrefab == go) ? new object() : null;

    public static void ResetPool()
    {
        SpawnCalls = 0;
        PoolAssetAvailable = true;
        RequiredPoolPrefab = null;
        BiomeData.Current = new();
        BiomeData.Swap = null;
    }
}

public class ManualLogSource
{
    public readonly List<string> Infos = new();
    public readonly List<string> Warnings = new();
    public void LogInfo(string m) => Infos.Add(m);
    public void LogWarning(string m) => Warnings.Add(m);
}

public class KingdomEnhancedPlugin
{
    public static KingdomEnhancedPlugin Instance = new();
    public ManualLogSource LogSource = new();
}

// ---------------------------------------------------------------------------
// Sibling mod-API stubs (namespace KingdomEnhancedMod).
// ---------------------------------------------------------------------------
namespace KingdomEnhancedMod
{
    // The bank scope itself is exercised by the direct bank regression suite.
    internal static class GreekBankScope
    {
        internal enum Scope { Unknown, Inactive, Active }
        internal static bool IsActive = true;
        internal static int BiomeIndex;
        internal static bool IsEgyptActive => ModConfig.Enabled.Value && BiomeIndex == 6;
        internal static Scope Current() => IsActive ? Scope.Active : Scope.Inactive;
    }
    public class ConfigEntry<T> { public T Value; }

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
        public static ConfigEntry<int> AutoRestockFireTowerAmmoLeftTarget = new() { Value = 12 };
        public static ConfigEntry<int> AutoRestockFireTowerAmmoRightTarget = new() { Value = 12 };
        public static ConfigEntry<bool> Enabled = new() { Value = true };
        public static ConfigEntry<bool> AutoRestockWorkersEnabled = new();
        public static ConfigEntry<bool> AutoRestockArchersEnabled = new();
        public static ConfigEntry<bool> AutoRestockNinjasEnabled = new();
        public static ConfigEntry<bool> AutoRestockBerserkersEnabled = new();
        public static ConfigEntry<bool> AutoRestockPeasantsEnabled = new();
        public static ConfigEntry<bool> AutoRestockCitizenHallsEnabled = new();
        public static ConfigEntry<bool> AutoRestockFarmersEnabled = new();
        public static ConfigEntry<bool> AutoRestockCatapultBarrelsEnabled = new();
        public static ConfigEntry<bool> AutoRestockFireTowerAmmoEnabled = new();
        public static ConfigEntry<int> AutoRestockPeasantsTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockCitizenHallsTarget = new() { Value = 4 };
        public static ConfigEntry<int> AutoRestockWorkersTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockArchersTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockNinjasTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockBerserkersTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockFarmersTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockCatapultBarrelsTarget = new() { Value = 15 };
        public static ConfigEntry<int> AutoRestockFireTowerAmmoTarget = new() { Value = 12 };

        public static void ResetConfig()
        {
            Enabled = new ConfigEntry<bool> { Value = true };
            MusketeerEnabled.Value = false; AutoRestockMusketeersEnabled.Value = false; AutoRestockMusketeersTarget.Value = 15;
            AutoRestockPapyrusScrollsEnabled.Value = false;
            AutoRestockPapyrusScrollsTarget.Value = 4;
            AutoRestockForgeSwordsEnabled.Value = false;
            AutoRestockPikemenEnabled.Value = false;
            AutoRestockPikemenLeftTarget.Value = 15;
            AutoRestockPikemenRightTarget.Value = 15;
            AutoRestockJavelinThrowersEnabled.Value = false;
            AutoRestockJavelinThrowersTarget.Value = 15;
            AutoRestockBerserkerTowersEnabled.Value = false;
            AutoRestockKnightTowersEnabled.Value = false;
            AutoRestockForgeSwordsTarget.Value = 4;
            AutoRestockWorkersEnabled = new ConfigEntry<bool>();
            AutoRestockArchersEnabled = new ConfigEntry<bool>();
            AutoRestockNinjasEnabled = new ConfigEntry<bool>();
            AutoRestockBerserkersEnabled = new ConfigEntry<bool>();
            AutoRestockPeasantsEnabled = new ConfigEntry<bool>();
            AutoRestockCitizenHallsEnabled = new ConfigEntry<bool>();
            AutoRestockFarmersEnabled = new ConfigEntry<bool>();
            AutoRestockCatapultBarrelsEnabled = new ConfigEntry<bool>();
            AutoRestockFireTowerAmmoEnabled = new ConfigEntry<bool>();
            AutoRestockPeasantsTarget = new ConfigEntry<int> { Value = 15 };
            AutoRestockCitizenHallsTarget = new ConfigEntry<int> { Value = 4 };
            AutoRestockWorkersTarget = new ConfigEntry<int> { Value = 15 };
            AutoRestockArchersTarget = new ConfigEntry<int> { Value = 15 };
            AutoRestockNinjasTarget = new ConfigEntry<int> { Value = 15 };
            AutoRestockBerserkersTarget = new ConfigEntry<int> { Value = 15 };
            AutoRestockFarmersTarget = new ConfigEntry<int> { Value = 15 };
            AutoRestockCatapultBarrelsTarget = new ConfigEntry<int> { Value = 15 };
            AutoRestockFireTowerAmmoTarget = new ConfigEntry<int> { Value = 12 };
            AutoRestockNinjasLeftTarget.Value = 15;
            AutoRestockNinjasRightTarget.Value = 15;
            AutoRestockBerserkersLeftTarget.Value = 15;
            AutoRestockBerserkersRightTarget.Value = 15;
            AutoRestockCatapultBarrelsLeftTarget.Value = 15;
            AutoRestockCatapultBarrelsRightTarget.Value = 15;
            AutoRestockFireTowerAmmoLeftTarget.Value = 12;
            AutoRestockFireTowerAmmoRightTarget.Value = 12;
        }
    }

    /// <summary>Fake counts cache. Tests mutate counts (which bump Version,
    /// mimicking counter events) and observe Refresh/Reset call patterns.
    /// Role 5 (Farmer) mirrors production identification: ShopScythe GO tag.</summary>
    internal static class AutoRestockCounts
    {
        internal const int RolePapyrusScroll = 6;
        internal const int RoleForgeSword = 7;
        internal const int RolePikeman = 8;
        internal const int RoleJavelinThrower = 9;
        internal static readonly string[] Tags = { "Hammer", "Bow", "Katana", "BerserkerTool", "Bread", "Scythe", "PapyrusScroll", "Untagged", "Pike", "Javelin" };
        internal static readonly int[] Live = new int[Tags.Length];
        internal static readonly int[] Stock = new int[Tags.Length];
        internal static readonly int[] Incoming = new int[Tags.Length];
        internal static bool RefreshResult = true;
        internal static long _version;
        internal static readonly List<PayableShop> _shops = new();
        internal static int RefreshCalls, ResetCalls, HookCalls;

        internal static long Version => _version;
        internal static List<PayableShop> Shops => _shops;
        internal static int LiveCount(int role) => (uint)role < Live.Length ? Live[role] : 0;
        internal static int StockCount(int role) => (uint)role < Stock.Length ? Stock[role] : 0;
        internal static int IncomingCount(int role) => role == 4 && (uint)role < Incoming.Length ? Incoming[role] : 0;
        private static readonly int[] LeftStock = new int[Tags.Length];
        internal static int SideOf(PayableShop shop)
            => shop.gameObject.CompareTag("ShopPikeLeft") ? 0 : shop.gameObject.CompareTag("ShopPikeRight") ? 1
                : shop.transform.position.x < Managers.Inst.kingdom.campfirePosition ? 0 : 1;
        internal static int SideOfCached(IntPtr goPtr, IntPtr shopPtr)
        {
            var shop = _shops.FirstOrDefault(s => s.gameObject.Pointer == goPtr && s.Pointer == shopPtr);
            return shop != null ? SideOf(shop) : -1;
        }
        internal static bool HasShop(int role, int side)
            => _shops.Any(shop => ClassifyShop(shop) == role && SideOf(shop) == side);
        internal static int LiveCount(int role, int side) => side == 1 ? LiveCount(role) : 0;
        internal static int StockCount(int role, int side) => side == 0 ? LeftStock[role] : StockCount(role) - LeftStock[role];
        internal static int IncomingCount(int role, int side) => side == 1 ? IncomingCount(role) : 0;
        internal static int ClassifyShop(PayableShop shop)
        {
            if(shop == null || shop.itemPrefab == null) return -1;
            for(int r=0;r<4;r++) if(shop.itemPrefab.tag == Tags[r]) return r;
            if(shop.gameObject.CompareTag("ShopScythe")) return 5;
            if(shop is PayableShopBaker) return 4;
            if(shop.gameObject.CompareTag("ShopForge")) return RoleForgeSword;
            if(shop.gameObject.CompareTag("ShopPikeLeft") || shop.gameObject.CompareTag("ShopPikeRight")) return RolePikeman;
            if(shop.gameObject.CompareTag("ShopJavelin")) return RoleJavelinThrower;
            if(shop.gameObject.CompareTag("ShopArtisan") || shop.itemPrefab.tag == "PapyrusScroll") return RolePapyrusScroll;
            return -1;
        }
        /// <summary>Test hook: models a native callback landing inside the tax-tick refresh.</summary>
        internal static Action OnRefresh;
        internal static bool Refresh(Managers managers) { RefreshCalls++; OnRefresh?.Invoke(); return RefreshResult; }
        internal static void Reset() { ResetCalls++; }

        internal static void HookShopAddItem(PayableShop shop)
        {
            HookCalls++;
            int r=ClassifyShop(shop);
            if (r >= 0)
            {
                Stock[r]++;
                if (SideOf(shop) == 0) LeftStock[r]++;
                _version++;
            }
        }

        internal static void SetLive(int role, int v) { Live[role] = v; _version++; }
        internal static void SetStock(int role, int v) { Stock[role] = v; _version++; }
        internal static void SetIncoming(int role, int v) { Incoming[role] = v; _version++; }

        internal static void ResetCounts()
        {
            Array.Clear(Live); Array.Clear(Stock); Array.Clear(Incoming); Array.Clear(LeftStock);
            RefreshResult = true; _version = 0; _shops.Clear();
            RefreshCalls = ResetCalls = HookCalls = 0;
            OnRefresh = null;
        }
    }

    /// <summary>Contract stub for the ammo worker (SiegeAmmoCounts). Cached Counts
    /// are only published by Refresh (mirroring the cached-target read model):
    /// native ammo changes made by a pay land in Native and become visible on the
    /// next successful refresh, which is why the final commit force-refreshes.</summary>
    internal static class SiegeAmmoCounts
    {
        internal static readonly int[] Native = new int[8];
        internal static readonly int[] Counts = new int[8];
        private static readonly int[] NativeLeft = new int[8], PublishedLeft = new int[8];
        private static readonly bool[] Frontline = new bool[2], Retired = new bool[2];
        internal static readonly Dictionary<Payable,int> Local = new();
        internal static readonly List<Payable> Targets6 = new();
        internal static readonly List<Payable> Targets7 = new();
        internal static bool Ready = true, Unavailable = false, RefreshResult = true;
        internal static bool LastForce;
        internal static int RefreshCalls, ForceCalls, GetPayablesCalls;
        internal static long _version;

        internal static long Version => _version;
        internal static bool IsReady => Ready;
        internal static bool ClientUnavailable => Unavailable;
        internal static int Count(int role) => role == 6 || role == 7 ? Counts[role] : 0;
        internal static int Count(int role, int side) => side == 0 ? PublishedLeft[role] : Counts[role] - PublishedLeft[role];
        internal static int SideOf(Payable payable)
            => payable.transform.position.x < Managers.Inst.kingdom.campfirePosition ? 0 : 1;
        internal static int SideOfCached(IntPtr goPtr, int goId, IntPtr payablePtr)
        {
            var target = Targets6.Concat(Targets7).FirstOrDefault(p =>
                p.gameObject.Pointer == goPtr && p.gameObject.GetInstanceID() == goId && p.Pointer == payablePtr);
            return target != null ? SideOf(target) : -1;
        }
        internal static bool HasSite(int role, int side)
            => role == 7 ? Frontline[side] : Targets6.Any(target => SideOf(target) == side);
        internal static bool HasRetiredSite(int role, int side) => role == 7 && Retired[side];
        internal static void RecordPurchase(int role, Payable payable)
        {
            Native[role]++;
            if (SideOf(payable) == 0) NativeLeft[role]++;
        }
        internal static void GetPayables(int role, List<Payable> output)
        {
            GetPayablesCalls++;
            output.Clear(); // contract: clear/fill cached targets
            if(role == 6) output.AddRange(Targets6);
            else if(role == 7) output.AddRange(Targets7.OfType<PayableComponent>().Where(t => t.Owner.JobAvailable()));
        }
        internal static int Classify(Payable payable)
        {
            if(payable is PayableWorkshopBarrel) return 6;
            if(payable is PayableComponent c && c.Owner != null
                && ReferenceEquals(c.Owner.gameObject, c.gameObject)) return 7;
            return -1;
        }
        internal static int CountAt(Payable payable)
            => payable != null && Local.TryGetValue(payable, out int v) ? v : 0;
        internal static bool Refresh(Managers managers, bool enabled, float now, bool force = false)
        {
            RefreshCalls++;
            LastForce = force;
            if(force) ForceCalls++;
            if(!enabled || !RefreshResult) return false;
            bool moved = false;
            for(int role=6;role<=7;role++)
            {
                if (Counts[role] == Native[role] && PublishedLeft[role] == NativeLeft[role]) continue;
                Counts[role] = Native[role];
                PublishedLeft[role] = NativeLeft[role];
                moved = true;
            }
            for (int side = 0; side < 2; side++)
            {
                bool frontline = Targets7.OfType<PayableComponent>().Any(t => SideOf(t) == side && t.Owner.JobAvailable());
                bool retired = Targets7.OfType<PayableComponent>().Any(t => SideOf(t) == side && !t.Owner.JobAvailable());
                if (frontline != Frontline[side] || retired != Retired[side]) moved = true;
                Frontline[side] = frontline;
                Retired[side] = retired;
            }
            if(moved) _version++;
            return true;
        }

        // Native-side writes (what the game itself would do) vs published cache.
        internal static void SetNative(int role, int v) { Native[role] = v; }
        internal static void SetCount(int role, int v) { Native[role] = v; Counts[role] = v; _version++; }
        internal static void SetLocal(Payable payable, int v) { Local[payable] = v; if (payable is PayableComponent c && c.Owner != null) c.Owner._fireJarsActiveNum = v; _version++; }

        internal static void ResetAmmo()
        {
            Array.Clear(Native); Array.Clear(Counts); Array.Clear(NativeLeft); Array.Clear(PublishedLeft); Local.Clear();
            Array.Clear(Frontline); Array.Clear(Retired);
            Targets6.Clear(); Targets7.Clear();
            Ready = true; Unavailable = false; RefreshResult = true; LastForce = false;
            RefreshCalls = ForceCalls = GetPayablesCalls = 0; _version = 0;
        }
    }

    /// <summary>Fake assistant coordinator; records reservations, releases
    /// (with the returnHome flag actually passed) and placements.</summary>
    internal static class BankAssistantCoordinator
    {
        internal static Action<Banker, Managers, bool> TaxCollectionTickHook;
        internal static Action<bool> TaxCollectionResetHook;
        internal sealed class Res { public int Index; public GameObject Actor; public bool Placed; }
        internal static readonly List<Res> Active = new();
        internal static readonly List<(int Index, bool ReturnHome)> Releases = new();
        internal static readonly List<float> ReserveTimes = new();
        internal static readonly Queue<GameObject> Actors = new();
        internal static int ReserveCalls, PlaceCalls;
        internal static bool OnlyFarmAssistants;
        internal static readonly List<bool> AllowSecondBusyBorrow = new();
        internal static bool FailReserve, FailPlace;
        internal static bool InvalidLease, FreezeMovement, MoveThrows;
        internal static Banker MainBanker;
        internal static int MoveCalls, HomeTeleports, MaxActive;
        internal static readonly Dictionary<GameObject, Vector3> Homes = new();
        internal static readonly List<(float Time,float X,float Speed)> Moves = new();
        /// <summary>Test hooks modelling native/cooperative callbacks inside the lease lifecycle:
        /// OnReserve fires after the helper is leased (carry deposit/teleport included),
        /// OnPlace after the placement RPC, OnMove inside the movement step.</summary>
        internal static Action OnReserve, OnPlace, OnMove;

        internal static bool IsCurrentRestockBanker(Banker banker) => banker != null && ReferenceEquals(banker,MainBanker)
            && ModConfig.Enabled.Value && NetworkBigBoss.HasWorldAuth && Time.timeScale>0f
            && Managers.Inst?.game?.state == Game.State.Playing
            && banker.gameObject.activeInHierarchy && banker.transform.IsChildOf(Managers.Inst.world.gameLayer);

        internal static bool TryReserveForRestock(out int index, out GameObject actor, bool allowSecondBusyBorrow = true)
        {
            ReserveCalls++;
            ReserveTimes.Add(Time.time);
            AllowSecondBusyBorrow.Add(allowSecondBusyBorrow);
            index = -1; actor = null;
            if (FailReserve || Actors.Count == 0 || Active.Count>=2 || !IsCurrentRestockBanker(MainBanker)) return false;
            if (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasClientCaughtUp) return false;
            if (OnlyFarmAssistants && Active.Count >= 1 && !allowSecondBusyBorrow) return false;
            while (Actors.Count > 0 && !Actors.Peek().transform.IsChildOf(Managers.Inst.world.gameLayer)) Actors.Dequeue();
            if (Actors.Count == 0) return false;
            actor = Actors.Dequeue();
            if(!Homes.ContainsKey(actor)) Homes[actor]=actor.transform.position;
            index = ReserveCalls * 7 + Active.Count + 1;
            Active.Add(new Res { Index = index, Actor = actor });
            MaxActive=Math.Max(MaxActive,Active.Count);
            OnReserve?.Invoke();
            return true;
        }

        internal static bool RestockReservationValid(int index, GameObject actor)
        {
            if (actor == null || InvalidLease || !IsCurrentRestockBanker(MainBanker)
                || !actor.activeInHierarchy || !actor.transform.IsChildOf(Managers.Inst.world.gameLayer)
                || actor.scene.handle != Managers.Inst.world.gameLayer.gameObject.scene.handle
                || (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasClientCaughtUp)) return false;
            foreach (Res r in Active)
                if (r.Index == index && ReferenceEquals(r.Actor, actor)) return true;
            return false;
        }

        internal static bool PlaceRestockAssistant(int index, GameObject actor, Vector3 position, float faceX)
        {
            PlaceCalls++;
            if (!RestockReservationValid(index, actor) || FailPlace
                || !float.IsFinite(position.x)) return false;
            actor.transform.position = position;
            foreach (Res r in Active) if (r.Index == index) r.Placed = true;
            OnPlace?.Invoke();
            return true;
        }

        internal static bool MoveRestockAssistant(int index,GameObject actor,float targetX,float speed,float delta,out bool arrived)
        {
            arrived=false; MoveCalls++;
            if(MoveThrows) throw new InvalidOperationException("move failed");
            if(!RestockReservationValid(index,actor) || !float.IsFinite(targetX) || !float.IsFinite(speed)
                || speed<=0 || !float.IsFinite(delta) || delta<0 || !float.IsFinite(speed*delta)) return false;
            var p=actor.transform.position;
            if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z)) return false;
            OnMove?.Invoke();
            if(!FreezeMovement) p.x=Mathf.MoveTowards(p.x,targetX,speed*delta);
            actor.transform.position=p;
            arrived=Math.Abs(actor.transform.position.x-targetX)<=0.02f;
            Moves.Add((Time.time,p.x,speed));
            return RestockReservationValid(index,actor);
        }

        internal static void ReleaseRestockAssistant(int index, GameObject actor, bool returnHome)
        {
            Res r = Active.Find(x => x.Index == index && ReferenceEquals(x.Actor, actor));
            if (r != null)
            {
                if(returnHome && RestockReservationValid(index,actor)) { actor.transform.position=Homes[actor]; HomeTeleports++; }
                Active.Remove(r);
                Actors.Enqueue(actor); // freed assistant becomes idle again
            }
            Releases.Add((index, returnHome));
        }

        internal static int ReservedCount => Active.Count;

        internal static void ResetCoord()
        {
            Active.Clear(); Releases.Clear(); ReserveTimes.Clear(); Actors.Clear();
            ReserveCalls = PlaceCalls = 0; FailReserve = FailPlace = false;
            OnlyFarmAssistants = false; AllowSecondBusyBorrow.Clear();
            MoveCalls=HomeTeleports=MaxActive=0; InvalidLease=FreezeMovement=MoveThrows=false;
            MainBanker=null; Homes.Clear(); Moves.Clear();
            OnReserve = OnPlace = OnMove = null;
            TaxCollectionTickHook = null;
            TaxCollectionResetHook = null;
        }
    }

    /// <summary>Fake ledger: the ONLY spend source. Debits banker._stashedCoins
    /// and records every attempt (amount + balance before).</summary>
    internal static class PatchEconomy_Banker
    {
        internal static int TrySpendCalls;
        internal static readonly List<int> SpendAmounts = new();
        internal static readonly List<(int Amount, int BalanceBefore)> Attempts = new();
        internal static bool FailNext;

        internal static bool TrySpendForAutoRestock(Banker banker, int amount)
        {
            TrySpendCalls++;
            Attempts.Add((amount, banker._stashedCoins));
            // Mirror the production final gate: current restock banker, bounded amount, sufficient balance.
            if (FailNext || !BankAssistantCoordinator.IsCurrentRestockBanker(banker)
                || amount <= 0 || amount > 200
                || banker._stashedCoins < amount) return false;
            banker._stashedCoins -= amount;
            SpendAmounts.Add(amount);
            return true;
        }

        internal static void ResetLedger()
        {
            TrySpendCalls = 0; SpendAmounts.Clear(); Attempts.Clear(); FailNext = false;
        }
    }
}

public enum Stat { CoinsSpent }
public class Stats { public int Calls; public float Spent; public bool Throws; public void Increment(Stat stat,float amount) { Calls++; if(Throws) throw new Exception("stats"); Spent+=amount; } }
