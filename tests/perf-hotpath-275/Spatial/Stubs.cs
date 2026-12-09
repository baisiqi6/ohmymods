using UnityEngine;

namespace HarmonyLib
{
    public static class Priority { public const int Low = 200; public const int High = 600; }
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class HarmonyPatch(Type type, string method) : Attribute
    {
        public Type Type { get; } = type;
        public string Method { get; } = method;
    }
    public sealed class HarmonyPrefix : Attribute { }
    public sealed class HarmonyPostfix : Attribute { }
    public sealed class HarmonyFinalizer : Attribute { }
    public sealed class HarmonyPriority(int priority) : Attribute
    {
        public int Value { get; } = priority;
    }
}

namespace Il2CppInterop.Runtime.InteropTypes
{
    public class Il2CppObjectBase
    {
        private static int _next;
        public IntPtr Pointer { get; init; } = (IntPtr)(++_next);
    }
}

namespace Il2CppSystem.Collections.Generic
{
    public sealed class List<T>(params T[] items) : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        private readonly System.Collections.Generic.List<T> _items = new(items);
        public int _version;
        public int Count => _items.Count;
        public T this[int i] => _items[i];
        public void Add(T item) { _items.Add(item); _version++; }
        public void Remove(T item) { if (_items.Remove(item)) _version++; }
    }
}

namespace UnityEngine
{
    public class Object : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        public bool Destroyed;
        public static bool operator ==(Object a, Object b) =>
            ReferenceEquals(a, null) ? ReferenceEquals(b, null) || b.Destroyed
            : ReferenceEquals(b, null) ? a.Destroyed : a.Pointer == b.Pointer;
        public static bool operator !=(Object a, Object b) => !(a == b);
        public override bool Equals(object other) => other is Object obj && this == obj;
        public override int GetHashCode() => Pointer.GetHashCode();
    }
    public sealed class GameObject : Object { }
    public sealed class Transform { public (float x, float y) position; }
    public class Component : Object
    {
        public readonly Transform transform = new();
        private readonly GameObject _gameObject = new();
        public int GameObjectReads;
        public GameObject gameObject { get { GameObjectReads++; return _gameObject; } }
    }
}

namespace Coatsink.Common
{
    public sealed class HagletBehaviourTime { public void Update() { } }
}

namespace KingdomEnhancedMod
{
    public static class ModConfig
    {
        public sealed class Setting { public bool Value = true; }
        public static Setting Enabled = new();
    }
    public sealed class KingdomEnhancedPlugin
    {
        public static KingdomEnhancedPlugin Instance = new();
        public readonly Logger LogSource = new();
        public sealed class Logger
        {
            public int Warnings;
            public void LogWarning(object value) => Warnings++;
        }
    }
}

public sealed class TargetCacher : Component
{
    // Real interop delegates are proxy objects, not CLR delegates.
    public sealed class SearchConditionDelegate(Func<Damageable, bool> impl)
    {
        public bool Invoke(Damageable d) => impl(d);
    }
    public Il2CppSystem.Collections.Generic.List<Damageable> _trollPriorityTargets = new();
    public Il2CppSystem.Collections.Generic.List<Damageable> _trollLowPriorityTargets = new();
    public Damageable GetClosestPriorityTargetWithinRange(float pos, float range,
        SearchConditionDelegate conditionDelegate = null, SearchConditionDelegate ignoreDelegate = null) =>
        throw new NotSupportedException();
    public Damageable GetClosestLowPriorityTargetWithinRange(float pos, float range,
        SearchConditionDelegate conditionDelegate = null) => throw new NotSupportedException();
    public void RegisterPriorityTarget(Damageable obj) => _trollPriorityTargets.Add(obj);
    public void RegisterLowPriorityTarget(Damageable obj) => _trollLowPriorityTargets.Add(obj);
    public void DeregisterPriorityTarget(Damageable obj) => _trollPriorityTargets.Remove(obj);
    public void DeregisterLowPriorityTarget(Damageable obj) => _trollLowPriorityTargets.Remove(obj);
}
public sealed class Damageable : Component { public int Id; }
public sealed class Droppable : Component
{
    public bool _fake, Pickable = true, PassesCondition = true;
    public GameObject enemyClaimer;
    public bool CanBePickedUpByEnemy() => Pickable;
}
public sealed class Managers : Component
{
    public static Managers Inst;
    public DroppableRegistrar dropManager;
}
public sealed class DroppableRegistrar : Component
{
    public Il2CppSystem.Collections.Generic.List<Droppable> _droppedItemList = new();
}
public sealed class Troll : Component
{
    public sealed class Behaviour { public int arg0; }
    public const int Birthing = 1;
    public static Droppable[] sharedTargetToolBuffer = new Droppable[250];
    public Behaviour _behaviour = new();
    public float lootRange;
    public Droppable _targetLoot;
    public bool ShouldGrabLoot() => throw new NotSupportedException();
    public bool DroppableSearchCondition(Droppable item) => item.PassesCondition;
}
