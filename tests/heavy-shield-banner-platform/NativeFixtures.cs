// Minimal managed stand-ins for the Android interop surface used by the real banner.
using System;

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class HarmonyPatch : Attribute
    {
        internal readonly Type TargetType;
        internal readonly string TargetMethod;
        public HarmonyPatch(Type targetType, string targetMethod) =>
            (TargetType, TargetMethod) = (targetType, targetMethod);
    }

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class HarmonyPostfix : Attribute { }
}

namespace UnityEngine
{
    public struct Vector3 { public float x; }

    public sealed class Transform
    {
        public IntPtr Pointer { get; init; }
        public Vector3 position { get; init; }
        public GameObject gameObject { get; set; }
        internal Transform Parent { get; init; }
        public bool IsChildOf(Transform parent) => Parent == parent;
    }

    public sealed class GameObject
    {
        public IntPtr Pointer { get; init; }
        public bool activeInHierarchy { get; init; } = true;
        public Transform transform { get; init; }
        public Scene scene { get; init; }
        internal Damageable Damageable { get; init; }
        public T GetComponent<T>() where T : class => Damageable as T;
    }

    public struct Scene { public int handle; }
}

public sealed class Damageable
{
    public bool isDead { get; init; }
    public UnityEngine.GameObject gameObject { get; init; }
}

public class FormationUnit
{
    public UnityEngine.GameObject GetGO { get; init; }
    internal Formation Owner { get; init; }
    public Formation GetFormation() => Owner;
    public T TryCast<T>() where T : class => this as T;
}

public sealed class Pikeman : FormationUnit
{
    public Damageable _damageable { get; init; }
}

public sealed class Formation
{
    public enum Side { Left = -1, Right = 1 }
    public enum FormationType { None, PlayerFormation }
    public enum UnitTypes { None, Pikemen, Total }

    internal bool RejectLayoutReads;
    internal int LastAnchorSlot = -1;
    internal float[] Anchors { get; init; }
    internal UnitTypes[] Types { get; init; }
    public IntPtr Pointer { get; init; }
    public int GetInstanceID() => Pointer.ToInt32();
    public UnitTypes[] unitTypes => RejectLayoutReads
        ? throw new InvalidOperationException("temporary formation layout was read") : Types;
    public FormationUnit[] units { get; init; }
    public float[] UnitSpacing { get; init; }
    public float startOffset { get; init; }
    public float overrideMoveSpeed { get; init; }
    public bool lockSide { get; init; } = true;
    public Side side { get; init; }
    public bool isActiveAndEnabled { get; set; } = true;
    public FormationType GetFormationType => FormationType.PlayerFormation;
    public UnityEngine.GameObject gameObject { get; init; }
    public float GetFormationPosition(int index, Player unit)
    {
        LastAnchorSlot = index;
        return Anchors[index];
    }
    public float RestrictPosition(float x) => Math.Clamp(x, -10f, 10f);
    public void OnDisable() => isActiveAndEnabled = false;
}

public sealed class Player
{
    public IntPtr Pointer { get; init; }
    public int GetInstanceID() => Pointer.ToInt32();
    public bool hasLocalAuthority { get; init; } = true;
    public bool isActiveAndEnabled { get; init; } = true;
    public bool IsFormationActive => _formation?.isActiveAndEnabled == true;
    public UnityEngine.Transform transform => gameObject.transform;
    public UnityEngine.GameObject gameObject { get; init; }
    public Formation _formation { get; init; }
    public void ActivateFormation() => _formation.isActiveAndEnabled = true;
}

public sealed class World
{
    public UnityEngine.Transform gameLayer { get; init; }
}

public sealed class Kingdom
{
    public Player playerOne { get; init; }
    public Player playerTwo { get; init; }
}

public sealed class Managers
{
    public static Managers Inst { get; set; }
    public World world { get; init; }
    public Kingdom kingdom { get; init; }
}
