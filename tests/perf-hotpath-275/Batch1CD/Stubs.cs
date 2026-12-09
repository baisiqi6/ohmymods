namespace UnityEngine
{
    public class Object
    {
        public nint Pointer;
        public int Id;
        public int GetInstanceID() => Id;

        public static T[] FindObjectsOfType<T>() where T : Object => Queries<T>.Read();
        public static T[] FindObjectsByType<T>(FindObjectsInactive inactive, FindObjectsSortMode sort)
            where T : Object => Queries<T>.Read();
    }

    internal static class Queries<T>
    {
        internal static T[] Matches = Array.Empty<T>();
        internal static int Reads;
        internal static T[] Read() { Reads++; return Matches; }
    }

    public enum FindObjectsInactive { Exclude }
    public enum FindObjectsSortMode { None }

    public class GameObject : Object
    {
        public bool activeInHierarchy = true;
        public Scene scene;
    }

    public struct Scene { public int handle; }

    public class Component : Object
    {
        private GameObject _root;
        public int RootReads;
        public bool RootCollected;
        public GameObject gameObject
        {
            get
            {
                RootReads++;
                if (RootCollected) throw new Il2CppInterop.Runtime.ObjectCollectedException();
                return _root;
            }
            set => _root = value;
        }
        public Transform transform => this as Transform;
    }

    public class Transform : Component
    {
        public Transform Parent;
        public bool IsChildOf(Transform root) => this == root || Parent?.IsChildOf(root) == true;
    }

    public static class Time { public static float time; public static int frameCount; }
}

namespace Il2CppSystem.Collections.Generic
{
    public interface ICollection<T>
    {
        int Count { get; }
        void CopyTo(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<T> destination, int start);
    }
}

namespace Il2CppInterop.Runtime
{
    public class ObjectCollectedException : Exception { }
}

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T> : List<T>
    {
        public Il2CppReferenceArray(int size) : base(new T[size]) { }
    }
}

public class BiomeHolder
{
    public static BiomeHolder Inst;
    public int Index, Reads;
    public int BiomeIndex { get { Reads++; return Index; } }
}
public class Managers { public static Managers Inst; public World world; public Kingdom kingdom; public Game game; }
public class World : UnityEngine.Object { public UnityEngine.Transform gameLayer; }
public class Game
{
    public bool Playing;
    public int Reads;
    public bool playingOrInMenuWithClient { get { Reads++; return Playing; } }
}
public class Archer : UnityEngine.Component { }
public class Knight : UnityEngine.Component { public bool enabled; }
public class Wall : UnityEngine.Component { }
public class Banker : UnityEngine.Component { }
public class Arrow : UnityEngine.Component { }
public class WorldEatingSerpent : UnityEngine.Component { }

public class Kingdom
{
    private WorldEatingSerpent _serpent;
    public bool SerpentReadFails;
    public WorldEatingSerpent Serpent
    {
        get => SerpentReadFails ? throw new InvalidOperationException("invalid kingdom singleton") : _serpent;
        set => _serpent = value;
    }
    public EntityList<Archer> Archers = new();
    public EntityList<Knight> Knights = new();
    public EntityList<Wall> Walls = new();
}

public class EntityList<T> : List<T>, Il2CppSystem.Collections.Generic.ICollection<T>
{
    public bool FailCopy;
    public void CopyTo(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<T> destination, int start)
    {
        if (FailCopy) throw new InvalidOperationException("kingdom list changed");
        for (int i = 0; i < Count; i++) destination[start + i] = this[i];
    }
}

namespace KingdomEnhancedMod
{
    internal static class ModConfig
    {
        internal sealed class Setting { internal bool Value = true; }
        internal static Setting Enabled = new();
        internal static void Init(object config) { }
    }

    internal class CrossbowmanMarker : UnityEngine.Component { }
    internal static class CrossbowmanLifecycle
    {
        internal static CrossbowmanMarker[] Active = Array.Empty<CrossbowmanMarker>();
        internal static CrossbowmanMarker[] CopyActiveMarkers() => Active;
    }

    internal static class PatchArcher_Options
    {
        internal static Action<Arrow> OnArrowEnabled;
        internal static Action<Archer> OnArcherObserved;
        internal static Action PrepareWindowObserver;
    }
    internal static class PatchEconomy_Banker
    {
        internal static Func<Banker[]> ActiveBankersProvider;
        internal static Action<Banker> OnBankerObserved, OnBankerDestroyed;
    }
    internal static class PatchPerformance_NightVolley { internal static Func<int> ActiveArrowCountProvider; }
    internal static class HeroArcherWallPierce { internal static Func<Wall[]> ActiveWallsProvider; }
    internal static class WallEngineersPatches { internal static Action<Wall> OnWallDisabled; internal static Action OnKingdomDisabled; }
    internal static class Knight_OnEnable_KnightStyleRederive_Patch { internal static Action<Knight> OnKnightEnabled; }
    internal static class PatchRoles_SamuraiPowerDash { internal static Action<Knight> OnKnightObserved; }
    internal static class PatchWorld_SerpentLeash { internal static Action<WorldEatingSerpent> OnSerpentEnabled; }
    internal static class HeroRecruitment
    {
        internal static class DespawnPatch { internal static Action<UnityEngine.GameObject> OnImmediatePoolDespawn; }
    }

    internal static class HeavyShieldNativeKeyReader { internal static void BindMainThread() { } }
    internal static class CombatTargetLife { internal static void Initialize() { } }
    internal static class HeroArcherVisuals { internal static void RecordPrepareWindow() { } }
    internal static class PalacePlayable { internal static void InstallOnce(HarmonyLib.Harmony harmony) { } }
    internal static class PatchUI_PanelFocus { internal static void InstallInputGate(HarmonyLib.Harmony harmony) { } }
    internal static class ModPanel { internal static void EnsureCreated() { } }
    internal static class Managers_OnLevelLoaded_MainBankerFixedDomain_Patch { internal static Action OnLevelLoaded; }
    internal static class PatchEconomy_TaxCollection { internal static void Install() { } }
    internal static class MyPluginInfo
    {
        internal const string PLUGIN_GUID = "test", PLUGIN_NAME = "test", PLUGIN_VERSION = "1";
    }
    internal static class SamuraiChoreoMotion
    {
        internal static Func<bool> Warm;
        internal static bool TryWarmDriverRegistration() => Warm();
    }
    internal static class SamuraiDashVisuals
    {
        internal static Func<bool> Warm;
        internal static bool TryWarmDriverRegistration() => Warm();
    }
}
namespace BepInEx
{
    public class BepInPlugin : Attribute { public BepInPlugin(string id, string name, string version) { } }
    public class BepInProcess : Attribute { public BepInProcess(string name) { } }
}
namespace BepInEx.Logging
{
    public class ManualLogSource
    {
        public void LogInfo(string message) { }
        public void LogError(Exception error) { }
    }
}
namespace BepInEx.Unity.IL2CPP
{
    public abstract class BasePlugin
    {
        public Logging.ManualLogSource Log = new();
        public object Config = new();
        public abstract void Load();
    }
}
namespace HarmonyLib
{
    public class Harmony
    {
        public static Action Patched;
        public Harmony(string id) { }
        public void PatchAll(System.Reflection.Assembly assembly) => Patched();
    }
}

namespace KingdomEnhancedMod
{
    internal static class Il2CppFastRead
    {
        internal static float TimeNow() => UnityEngine.Time.time;
    }
}
