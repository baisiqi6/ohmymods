using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    internal sealed class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string method) { }
    }

    internal sealed class HarmonyPrefix : Attribute { }
    internal sealed class HarmonyPostfix : Attribute { }
}

namespace Il2CppSystem.Collections.Generic
{
    public class HashSet<T> : System.Collections.Generic.HashSet<T> { }
}

namespace BepInEx.Unity.IL2CPP.Utils.Collections
{
    internal static class CollectionExtensions
    {
        internal static IEnumerator WrapToIl2Cpp(this IEnumerator routine) => routine;
    }
}

namespace Coatsink.Common
{
    public interface IHaglet { }

    public class Haglet : IHaglet
    {
        public int latestGoto;
    }
}

namespace UnityEngine
{
    public class Object
    {
        private static int _nextId;
        private readonly int _id = ++_nextId;

        public IntPtr Pointer { get; set; }
        public bool Destroyed { get; set; }

        public Object() => Pointer = (IntPtr)_id;
        public int GetInstanceID() => _id;

        public static bool operator ==(Object left, Object right) =>
            ReferenceEquals(left, right) ||
            ((left is null || left.Destroyed) && (right is null || right.Destroyed));

        public static bool operator !=(Object left, Object right) => !(left == right);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => _id;
    }

    public class GameObject : Object
    {
        public bool activeInHierarchy = true;
        public bool HeavyShieldCareer;
        public readonly Transform transform = new();
    }

    public class MonoBehaviour : Object
    {
        public GameObject gameObject = new();
        public Transform transform => gameObject.transform;
        public bool enabled = true;
    }

    public class Transform { public Vector3 position; }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y = 0f, float z = 0f) => (this.x, this.y, this.z) = (x, y, z);
    }

    public sealed class WaitForSeconds
    {
        public float Seconds { get; }
        public WaitForSeconds(float seconds) => Seconds = seconds;
    }

    public static class Time { public static float timeScale = 1f; }
}

public enum Side { Left = -1, Neutral = 0, Right = 1 }

public class World : MonoBehaviour
{
    public readonly List<IEnumerator> Routines = new();
    public void OnLevelLoaded() { }

    public void StartCoroutine(IEnumerator routine)
    {
        if (routine.MoveNext()) Routines.Add(routine);
    }
}

public class Game : UnityEngine.Object
{
    public enum State { Menu, Playing }
    public State state = State.Playing;
}

public class Kingdom : UnityEngine.Object
{
    public float Left = -100f;
    public float Right = 100f;
    public float campfirePosition;
    public float GetBorderSideIntact(Side side) => side == Side.Left ? Left : Right;
}

public class Director : UnityEngine.Object
{
    public float currentTime = 12f;
    public TimesOfDay CurrentTimesOfDay = new();
}

public class TimesOfDay
{
    public float dawnStart = 5f;
    public float eveningStart = 17.5f;
    public float nightStart = 21f;
}

public class Managers
{
    public static Managers Inst;
    public World world = new();
    public Game game = new();
    public Kingdom kingdom = new();
    public Director director = new();
    public EnemyManager enemies = new();
}

public class EnemyManager : UnityEngine.Object { public Il2CppSystem.Collections.Generic.HashSet<Enemy> _enemies = new(); }

public class Enemy : MonoBehaviour
{
    public bool isAttacking = true;
    public bool shouldRetreat;
    public bool IsDespawning;
    public UnityEngine.Object loot;
    public Damageable damageable = new();
}

public class Lurker : Enemy
{
    public bool isInTree;
    public Coatsink.Common.IHaglet _behaviour;
    public static int GoToTree => 1024;
    public static int ClimbTree => 2048;
    public static int LurkInTree => 4096;
    public static int Chase => 1;
    public static int Charge => 8;
}

public class Damageable : UnityEngine.Object { public bool isDead; }
public class Knight : MonoBehaviour { }
public class GuardSlot : MonoBehaviour { }
public class Formation : MonoBehaviour { }

public class Character : UnityEngine.Object
{
    public bool inert;
    public bool grabbed;
    public bool isStationary;
}

public class Embarkee : UnityEngine.Object
{
    public bool IsEmbarked;
    public bool IsTargetingEmbarkable;
    public UnityEngine.Object EmbarkableTarget;
}

public class Archer : MonoBehaviour
{
    public float returnToWallTime = 23f;
    public float runSpeed = 1.6f;
    public Side _guardSide = Side.Right;
    public Knight _knight;
    public bool inGuardSlot;
    public GuardSlot _guardSlot;
    public Formation Formation;
    public bool PlayerControlled;
    public Embarkee _embarkee;
    public Damageable _damageable = new();
    public Character _character = new();
    public Formation GetFormation() => Formation;
    public bool ShouldPlayerControl() => PlayerControlled;
    public void OnDisable() { }
    public void OnEnable() { }
}

public static class NetworkBigBoss { public static bool HasWorldAuth = true; }

namespace KingdomEnhancedMod
{
    internal static class UnitScanCache
    {
        internal static Archer[] Archers = Array.Empty<Archer>();
        internal static Archer[] GetArchers(float maxAgeSec)
        {
            if (maxAgeSec != 2f) throw new ArgumentOutOfRangeException(nameof(maxAgeSec));
            return Archers;
        }
    }

    internal static class HeavyShieldIdentity
    {
        internal static bool IsKnownCareerRoot(GameObject root) => root.HeavyShieldCareer;
    }

    internal static class ModConfig
    {
        internal static Switch Enabled = new();
        internal sealed class Switch { public bool Value = true; }
    }

    internal sealed class KingdomEnhancedPlugin
    {
        internal static readonly KingdomEnhancedPlugin Instance = new();
        internal readonly Logger LogSource = new();

        internal sealed class Logger
        {
            internal readonly List<string> Info = new();
            internal readonly List<string> Warnings = new();
            internal void LogInfo(string message) => Info.Add(message);
            internal void LogWarning(string message) => Warnings.Add(message);
        }
    }
}
