using UnityEngine;

namespace UnityEngine
{
    public class Object
    {
        private static long _nextPointer;
        public IntPtr Pointer { get; set; } = (IntPtr)(++_nextPointer);
    }

    public struct Scene { public int handle; }

    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform => gameObject.transform;
        public bool enabled = true;
    }

    public class GameObject : Object
    {
        public GameObject(Transform parent = null)
        {
            transform = new Transform { gameObject = this, Parent = parent };
        }

        public readonly Transform transform;
        public bool activeInHierarchy = true;
        public Scene scene = new() { handle = 1 };
        public string name;
    }

    public class Transform : Component
    {
        public Transform Parent;

        public bool IsChildOf(Transform layer)
        {
            for (Transform current = this; current != null; current = current.Parent)
                if (current == layer) return true;
            return false;
        }
    }
}

public class World : UnityEngine.Object { public Transform gameLayer; }
public class Kingdom : UnityEngine.Object
{
    private List<PayableShield> _payableShields = new();
    public void Register(PayableShield shield) => _payableShields.Add(shield);
    public void ClearRegistry() => _payableShields.Clear();
    public void SetRegistryReady(bool ready) => _payableShields = ready ? new() : null;
}
public class Managers
{
    public World world;
    public Kingdom kingdom;
}
public class Payable : Component { }
public class TowerKnight : Component { }
public class PayableShield : Payable
{
    public enum Status { Empty, Available, Taken, Broken }
    public TowerKnight syncMediator;
    public bool syncSelf = true;
    public Component shieldPrefab;
    public Transform shieldPosition;
    public bool castleConstructing;
    public Status status;
}

public static class Pool
{
    public static bool Ready = true;
    public static object GetPoolFromPrefabAsset(GameObject prefab) => Ready && prefab != null ? prefab : null;
}

namespace KingdomEnhancedMod
{
    internal static class PatchEconomy_AutoRestock
    {
        internal const int RoleBerserkerTower = 11;
        internal const int RoleKnightTower = 12;
    }
}
