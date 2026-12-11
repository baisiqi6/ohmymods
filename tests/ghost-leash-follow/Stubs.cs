using System;
using System.Collections;
using UnityEngine;

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class HarmonyPatch : Attribute
    {
        internal HarmonyPatch(Type type, string method) => Target = (type, method);
        internal (Type Type, string Method) Target { get; }
    }

    internal sealed class HarmonyPrefix : Attribute { }
}

namespace BepInEx.Unity.IL2CPP.Utils.Collections
{
    internal static class CoroutineExtensions
    {
        internal static IEnumerator WrapToIl2Cpp(this IEnumerator coroutine) => coroutine;
    }
}

namespace UnityEngine
{
    public sealed class GameObject
    {
        public bool activeInHierarchy = true;
        public Transform transform = new();
    }

    public sealed class Transform
    {
        public Vector3 position;
        public Vector3 localScale = new() { x = 1f };
    }

    public struct Vector3
    {
        public float x;
    }

    public sealed class Animator
    {
        private bool _block;

        public bool GetBool(int parameter) => parameter == WarriorGhostLeader.APBlock && _block;
        public void SetBool(int parameter, bool value)
        {
            if (parameter != WarriorGhostLeader.APBlock) throw new ArgumentOutOfRangeException(nameof(parameter));
            _block = value;
        }
    }

    public sealed class WaitForSeconds
    {
        public WaitForSeconds(float seconds) => Seconds = seconds;
        public float Seconds { get; }
    }

    public static class Time
    {
        public static float time { get; set; }
    }

    public static class Mathf
    {
        public static float Abs(float value) => Math.Abs(value);
    }
}

public class Component
{
    public GameObject gameObject = new();
    public Transform transform => gameObject.transform;
}

public sealed class Player : Component { }

public sealed class Damageable : Component
{
    public int hitPoints = 5;
}

public sealed class Mover : Component
{
    public enum FacingMode { Ahead, Target }
    public enum OffsetMode { Distance }

    public int PinCalls { get; private set; }
    public int FacingCalls { get; private set; }
    public int GoalCalls { get; private set; }
    public bool ThrowOnSetGoal { get; set; }
    public FacingMode Facing { get; private set; }
    public GameObject FacingTarget { get; private set; }
    public float GoalX { get; private set; }
    public GameObject GoalTarget { get; private set; }
    public float GoalSpeed { get; private set; }
    public float GoalOffset { get; private set; }
    public OffsetMode GoalOffsetMode { get; private set; }

    public void ForceStop() => PinCalls++;
    public void Pause(float seconds) => PinCalls++;

    public void SetFacingMode(FacingMode facing, GameObject target)
    {
        FacingCalls++;
        Facing = facing;
        FacingTarget = target;
    }

    public void SetGoal(float goal, float speed)
    {
        if (ThrowOnSetGoal) throw new InvalidOperationException("scripted SetGoal failure");
        GoalCalls++;
        GoalX = goal;
        GoalTarget = null;
        GoalSpeed = speed;
    }

    public void SetGoal(GameObject goal, float speed, float offset, OffsetMode offsetMode = OffsetMode.Distance)
    {
        if (ThrowOnSetGoal) throw new InvalidOperationException("scripted SetGoal failure");
        GoalCalls++;
        GoalTarget = goal;
        GoalSpeed = speed;
        GoalOffset = offset;
        GoalOffsetMode = offsetMode;
    }
}

public class HelsGhost : Component
{
    public Player Summoner { get; set; } = new();
    public int KillCalls { get; private set; }
    public bool ThrowOnStartCoroutine { get; set; }
    public IEnumerator Coroutine { get; private set; }
    public Mover AttachedMover { get; set; }

    public void KillUnit() => KillCalls++;
    public T GetComponent<T>() where T : class => AttachedMover as T;

    public void StartCoroutine(IEnumerator coroutine)
    {
        if (ThrowOnStartCoroutine) throw new InvalidOperationException("scripted StartCoroutine failure");
        Coroutine = coroutine;
        Coroutine.MoveNext();
    }
}

public class WarriorGhostLeader : HelsGhost
{
    public const int APBlock = 7;
    public Damageable damageable = new();
    public Damageable _enemy;
    public Mover _mover = new();
    public Animator _animator = new();
    public float _runSpeed = 4f;
    public float _maxPlayerDistance = 6.5f;
    public float _maxEnemyChaseDistance = 12f;
    public bool WantsToBlock { get; set; }
    public Func<Damageable> ScanEnemyOnBlockCheck { get; set; }
    public int BlockCalls { get; private set; }
    public int StopBlockingCalls { get; private set; }

    public bool ShouldBlock()
    {
        if (ScanEnemyOnBlockCheck != null) _enemy = ScanEnemyOnBlockCheck();
        return WantsToBlock;
    }
    public void Block()
    {
        BlockCalls++;
        _animator.SetBool(APBlock, true);
    }

    public void StopBlocking()
    {
        StopBlockingCalls++;
        _animator.SetBool(APBlock, false);
    }
}

public sealed class WarriorGhostLeaderGreece : WarriorGhostLeader
{
    public void StartDeathCountdown() { }

    public sealed class _Charge_d__6
    {
        public int __1__state;
        public object __2__current;
        public WarriorGhostLeaderGreece __4__this;
        public bool MoveNext() => false;
    }
}

public sealed class WarriorGhostGreece : HelsGhost
{
    public Damageable _damageable = new();
    public Mover _mover = new();
    public WarriorGhostLeader _warriorGhostLeader;
    public GameObject _shootingTarget;
    public float _runSpeed = 3f;
    public float _maxPlayerDistance = 6.5f;

    public void StartDeathCountdown() { }
    public bool ShouldCharge() => true;
}

public static class StateMachine
{
    public static object WaitForSeconds(float secs) => new WaitForSeconds(secs);
}

public static class NetworkBigBoss
{
    public static bool HasWorldAuth { get; set; } = true;
}

namespace KingdomEnhancedMod
{
    internal static class ModConfig
    {
        internal static class Enabled
        {
            internal static bool Value { get; set; } = true;
        }
    }

    internal sealed class KingdomEnhancedPlugin
    {
        internal static KingdomEnhancedPlugin Instance { get; } = new();
        internal TestLog LogSource { get; } = new();

        internal sealed class TestLog
        {
            internal int InfoCount { get; private set; }
            internal int ErrorCount { get; private set; }
            internal void LogInfo(string message) => InfoCount++;
            internal void LogError(string message) => ErrorCount++;
        }
    }
}
