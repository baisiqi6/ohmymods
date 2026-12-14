using System.Reflection;
using UnityEngine;

namespace UnityEngine
{
    public class Object
    {
        private static int _nextId;
        private readonly int _id = ++_nextId;
        public IntPtr Pointer => new(_id);
        public int GetInstanceID() => _id;
    }

    public class GameObject : Object
    {
        public string name = "actor";
        public bool activeInHierarchy = true;
        public Scene scene;
        private readonly List<object> _components = new();
        public T AddComponent<T>() where T : class, new()
        {
            var component = new T();
            if (component is Embarkee embarkee) embarkee.gameObject = this;
            _components.Add(component);
            return component;
        }
        public T GetComponent<T>() where T : class
        {
            for (int i = 0; i < _components.Count; i++)
                if (_components[i] is T match) return match;
            return null;
        }
    }

    public struct Scene { public bool IsValid() => true; }

    public class Transform : Object
    {
        public readonly GameObject gameObject = new();
        private Vector3 _scale = new(1f, 1f, 1f);
        public int Writes { get; private set; }
        public Vector3 localScale { get => _scale; set { _scale = value; Writes++; } }
    }

    public struct Vector3(float x, float y, float z)
    {
        public float x = x, y = y, z = z;
        public float this[int axis]
        {
            get => axis == 0 ? x : axis == 1 ? y : z;
            set { if (axis == 0) x = value; else if (axis == 1) y = value; else z = value; }
        }
    }

    public static class Time { public static int frameCount; public static float timeScale = 1f; }
}

public class Mover : UnityEngine.Object
{
    public readonly Transform transform = new();
    public bool enabled = true;
    public T GetComponent<T>() where T : class => transform.gameObject.GetComponent<T>();
    public void Update() => transform.localScale = new(-1f, 1f, 1f);
    public void SetSpeed(float speed) { }
    public void SetSpeed(float speed, int direction) => transform.localScale = new(direction, 1f, 1f);
}

public class Embarkee : UnityEngine.Object
{
    public GameObject gameObject;
    public bool IsEmbarked, IsTargetingEmbarkable;
}

public class BiomeHolder
{
    public static BiomeHolder Inst = new();
    public const int GreeceBiomeIndex = 3;
    public int BiomeIndex = 6;
}

public class Managers { public void OnLevelLoaded() { } }
public class Archer { }
public class Knight { }
public class Player { }

namespace HarmonyLib
{
    public class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string method) { }
        public HarmonyPatch(Type type, string method, Type[] arguments) { }
    }
    public class HarmonyPrefix : Attribute { }
    public class HarmonyPostfix : Attribute { }
    public class HarmonyFinalizer : Attribute { }
    public class HarmonyPriority : Attribute { public HarmonyPriority(int priority) { } }
    public static class Priority { public const int First = 800, Last = 0; }
    public enum HarmonyPatchType { All }

    public sealed class HarmonyMethod(Type type, string name)
    {
        public readonly MethodInfo Method = type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
        public int priority;
    }

    public sealed class Harmony
    {
        public string Id => "grounding-test";
        public int InstallCount, UninstallCount;
        public HarmonyMethod Prefix, Postfix, Finalizer;
        public void Patch(MethodInfo original, HarmonyMethod prefix, HarmonyMethod postfix, HarmonyMethod finalizer)
        {
            if (original != typeof(Mover).GetMethod(nameof(Mover.Update))) throw new Exception("Unexpected Harmony target");
            Prefix = prefix;
            Postfix = postfix;
            Finalizer = finalizer;
            InstallCount++;
        }
        public void Unpatch(MethodInfo original, HarmonyPatchType type, string id) => UninstallCount++;
    }

    public static class AccessTools { public static MethodInfo Method(Type type, string name, Type[] arguments) => type.GetMethod(name, arguments); }
}

namespace KingdomEnhancedMod
{
    internal static class ModConfig
    {
        internal static readonly Setting Enabled = new();
        internal static readonly SpeedSetting SpeedMultiplier = new();
        internal sealed class Setting { public bool Value = true; }
        internal sealed class SpeedSetting { public float Value = 2f; }
    }

    internal sealed class KingdomEnhancedPlugin
    {
        internal static KingdomEnhancedPlugin Instance { get; } = new();
        internal Logger LogSource { get; } = new();
        internal sealed class Logger
        {
            public void LogWarning(string message) => throw new Exception(message);
            public void LogError(object message) => throw new Exception(message.ToString());
            public void LogInfo(string message) { }
        }
    }

    internal sealed class ScaleRegistryHolder
    {
        internal static ScaleRegistryHolder Instance { get; } = new();
        internal static void EnsureCreated() { }
        internal static void RetryPendingCreation() { }
    }

    internal static class Il2CppFastRead { internal static int FrameCount() => Time.frameCount; }
    internal static class MonoObjectIdentity
    {
        internal static IntPtr Key(object actor) => actor is UnityEngine.Object obj ? obj.Pointer : IntPtr.Zero;
    }
    internal enum FrameWatchBucket { MoverUpd, MoverSet, KnightUpd, ArcherUpd }
    internal static class PatchDiag_FrameWatch
    {
        internal static bool MoverCensusFrameActive => false;
        internal static bool RecordingCounters => true;
        internal static int UntrackedCalls, MoverProbes;
        internal static void RecordMoverUntrackedCall() => UntrackedCalls++;
        internal static void ObserveMoverCensus(Mover mover) { }
        internal readonly struct Probe : IDisposable
        {
            internal Probe(FrameWatchBucket bucket) { if (bucket == FrameWatchBucket.MoverUpd) MoverProbes++; }
            public void Dispose() { }
        }
        internal static class ScaleLateInterval { internal static int InspectSlow, Snap, FastHit, EmbarkLookup, FullReconcile, Drifted; }
    }

    internal static class SquadFollowGuard
    {
        internal static bool HasActiveLeases => false;
        internal static bool TryGetTrackedMover(IntPtr ptr, out Mover mover) { mover = null; return false; }
        internal static void BeforeMoverUpdate(Mover mover) { }
    }

    internal static class SamuraiChoreoMotion
    {
        internal static bool HasActiveYields => false;
        internal static bool TryGetTrackedMover(IntPtr ptr, out Mover mover) { mover = null; return false; }
        internal static bool BeforeMoverUpdate(Mover mover) => true;
    }

    internal static class PatchRoles_DeadlandsPowers
    {
        internal struct MoverBoost { internal bool Applied; }
        internal static readonly Dictionary<IntPtr, Mover> ByMover = new();
        internal static int BeforeCalls, RestoreCalls;
        internal static bool HasArcherUpdateWork => false;
        internal static void BeforeMoverUpdate(ref MoverBoost boost, Mover mover) { BeforeCalls++; boost.Applied = true; }
        internal static void RestoreMoverBoost(MoverBoost boost, Mover mover) => RestoreCalls++;
        internal static void ObserveKnightStyle(Knight knight) { }
        internal static void KnightUpdatePrefix(Knight knight) { }
        internal static void ArcherUpdatePrefix(Archer archer) { }
    }

    internal static class PatchRoles_KnightStyle { internal static Action<Knight> KnightScaleApplied; }
    internal static class PatchRoles_GreekFire { internal static void OnKnightUpdate(Knight knight) { } }
    internal static class PatchRoles_MedievalNorsePowers { internal static void ReconcileOnUpdate(Knight knight) { } }
    internal static class PatchRoles_SamuraiPowerDash
    {
        internal static void OnKnightUpdatePrefix(Knight knight) { }
        internal static void Tick(Knight knight) { }
    }

    internal static class WorldEntityRegistry
    {
        internal static readonly Action<Archer> ObserveArcherDelegate = _ => { };
        internal static bool NeedsArcherObservation(IntPtr ptr) => false;
    }

    internal static class HeroArcherCombat
    {
        internal static bool WantsUpdateObservation => false;
        internal static void Observe(Archer archer) { }
    }

    internal static class PatchArcher_Options
    {
        internal static Action<Archer> OnArcherObserved => null;
        internal static bool WantsRateUpdate => false;
        internal static bool HasPendingTimerProbes => false;
        internal static void ClearUpdateCaches() { }
        internal static void OnArcherUpdateEnter(Archer archer) { }
        internal static void OnArcherUpdateExit(Archer archer) { }
        internal static void OnArcherUpdateFailed(Archer archer, Exception error) { }
    }
}
