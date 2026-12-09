using UnityEngine;
using Coatsink.Common;

namespace UnityEngine
{
    public partial class GameObject
    {
        public T GetComponentInParent<T>() where T : class
        {
            for (var current = transform; current != null; current = current.parent)
                if (current.gameObject.GetComponent<T>() is T component) return component;
            return null;
        }
    }
    public class Collider { public (Vector3 min, Vector3 max) bounds; }
}
namespace Coatsink.Common
{
    public partial class IHaglet { public void Goto(int value) => Cast<Haglet>().latestGoto = value; }
}
public partial class Managers
{
    public Game game = new();
}
public class Game { public enum State { Playing } public State state; }
public partial class World
{
    public static Collider GroundCollider = new() { bounds = (new Vector3(-100), new Vector3(100)) };
}
public partial class Kingdom
{
    public KeyValuePair<Side, float> GetGuardPosition(Side side) => new(side, 0);
}
public partial class Mover
{
    public Vector3 GetGoal() => new(DynamicDestination);
}
public class Enemy : MonoBehaviour { public bool shouldRetreat; }
public sealed class TargetArray : UnityEngine.Object
{
    private readonly GameObject[] items;
    public TargetArray(params GameObject[] items) => this.items = items;
    public int Length => items.Length;
    public int Reads, Writes;
    public GameObject this[int i] { get { Reads++; return items[i]; } set { Writes++; items[i] = value; } }
}
public class Scanner : UnityEngine.Object
{
    public int ObserverReads, CountWrites;
    public Transform Observer;
    public Transform observer { get { ObserverReads++; return Observer; } }
    public TargetArray _filtered;
    public int NativeCount;
    public int _numFiltered { get => NativeCount; set { CountWrites++; NativeCount = value; } }
    public void Refresh(bool force) { }
}
public class Berserker : MonoBehaviour
{
    public enum State { FollowTarget, GotoWall, Attack, Rage, GrabDroppable }
    public sealed class Fsm { public int Current; public void GoToState(int state) => Current = state; }
    public Fsm fsm = new();
    public Scanner enemyScanner;
    public Character character = new();
    public Damageable damageable = new();
    public Mover mover = new();
    public Side side = Side.Right;
    public Knight followTarget;
    public GameObject droppableTarget;
    public float distanceFromWall;
    public bool ShouldPlayerControl() => false;
    public void Update() { }
    public void OnEnable() { }
    public void OnDisable() { }
}
public class Ninja : MonoBehaviour
{
    public const int ChaseEnemies = 1, PositioningForAmbush = 2, ReturningToDojo = 3;
    public Scanner _frontScanner, _behindScanner, _rangeAttackScanner;
    public IHaglet behaviour;
    public Mover _mover = new();
    public Character _character = new();
    public Damageable _damageable = new();
    public GameObject targetEnemy;
    public float _chaseEnemyTime;
    public bool _isFisher;
    public bool IsAmbushTime() => false;
    public void Update() { }
    public void OnEnable() { }
    public void OnDisable() { }
}
