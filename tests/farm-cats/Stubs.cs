namespace HarmonyLib
{
 [AttributeUsage(AttributeTargets.Class|AttributeTargets.Method,AllowMultiple=true)]
 public class HarmonyPatch:Attribute{public Type Target;public string Name;public HarmonyPatch(Type t,string n){Target=t;Name=n;}public HarmonyPatch(Type t,string n,Type[] args){Target=t;Name=n;}}
 public class HarmonyPrefix:Attribute{}public class HarmonyPostfix:Attribute{}
}
namespace UnityEngine
{
 public class Object
 {
  static long next;public IntPtr Pointer=(IntPtr)Interlocked.Increment(ref next);public bool Destroyed,PendingDestroy;public string name="Object";public static int Forbidden;
  public int GetInstanceID()=>(int)Pointer;
  public static bool operator ==(Object a,Object b)=>ReferenceEquals(a,b)||((a is null||a.Destroyed)&&(b is null||b.Destroyed));public static bool operator !=(Object a,Object b)=>!(a==b);
  public override bool Equals(object o)=>ReferenceEquals(this,o);public override int GetHashCode()=>Pointer.GetHashCode();public static implicit operator bool(Object o)=>o!=null;
  public T Cast<T>() where T:class=>this as T;
  public static int SceneScans;
  public static T[] FindObjectsOfType<T>(){SceneScans++;if(typeof(T)==typeof(Cat))return Scene.Cats.Where(c=>c!=null&&c.gameObject.activeInHierarchy).Cast<T>().ToArray();if(typeof(T)==typeof(Farmhouse))return Scene.Farms.Where(f=>f!=null&&f.gameObject.activeInHierarchy).Cast<T>().ToArray();Forbidden++;throw new Exception("Unexpected scene scan type");}
  public static void Destroy(Object obj){obj.PendingDestroy=true;}
  public static GameObject Instantiate(GameObject prefab,Vector3 pos,Quaternion rot,Transform layer){Pool.Instantiates++;return Pool.SpawnExact(prefab,pos);}
 }
 public class Component:Object{public GameObject gameObject;public Transform transform=>gameObject.transform;public bool enabled=true;public T GetComponent<T>() where T:class=>gameObject.GetComponent<T>();}
 public class MonoBehaviour:Component{public void StartCoroutine(System.Collections.IEnumerator routine){Scene.Routines.Add(routine);}}
 public class GameObject:Object
 {
  readonly List<Component> components=new();public bool activeSelf=true,ThrowAfterDeactivate,ThrowOnActiveRead;private bool activeInHierarchyValue=true;public Transform transform;public TestScene scene=new();
  public bool activeInHierarchy {get{if(ThrowOnActiveRead)throw new InvalidOperationException("Injected active-state observation failure");return activeInHierarchyValue;}set=>activeInHierarchyValue=value;}
  public GameObject(){transform=new Transform{gameObject=this};}
  public T AddComponent<T>() where T:Component,new(){var c=new T{gameObject=this};components.Add(c);return c;}
  public T GetComponent<T>() where T:class=>components.OfType<T>().FirstOrDefault();
  public bool CompareTag(string tag)=>name==tag;
  public void SetActive(bool active){activeSelf=activeInHierarchy=active;if(!active&&ThrowAfterDeactivate)throw new InvalidOperationException("Injected callback failure after SetActive(false)");}
 }
 public class Transform:Component{public Vector3 position,localScale=Vector3.one;}
 public struct Vector3{public float x,y,z;public Vector3(float x,float y=0,float z=0){this.x=x;this.y=y;this.z=z;}public static Vector3 one=>new(1,1,1);public float this[int i]{get=>i==0?x:i==1?y:z;set{if(i==0)x=value;else if(i==1)y=value;else z=value;}}}
 public class TestScene{public bool IsValid()=>true;}
 public static class Mathf{public static float Abs(float a)=>MathF.Abs(a);public static float Min(float a,float b)=>MathF.Min(a,b);public static float Max(float a,float b)=>MathF.Max(a,b);public static bool Approximately(float a,float b)=>MathF.Abs(a-b)<.00001f;public static float Clamp(float a,float min,float max)=>Math.Clamp(a,min,max);public static float Sign(float a)=>a<0?-1:1;}
 public static class Time{public static float time=100,timeScale=1;public static int frameCount;}
 public struct Color{public static Color white=>new();}
 public struct Quaternion{public static Quaternion identity=>new();}
 public static class Random{public static float Range(float min,float max)=>(min+max)/2;}
 public class WaitForSeconds{public WaitForSeconds(float seconds){}}
 public static class Resources
 {
  public static Func<string,Object> LoadOverride;
  public static Func<string, Object[]> LoadAllOverride;
  public static T Load<T>(string path) where T:class=>LoadOverride?.Invoke(path) as T;
  public static T[] LoadAll<T>(string path) where T:class=>LoadAllOverride?.Invoke(path).OfType<T>().ToArray()??Array.Empty<T>();
 }
}
namespace Coatsink.Common
{
 public class IHaglet:UnityEngine.Object{}
 public class Haglet:IHaglet{public int latestGoto=2;public bool started=true;}
 public class Wait{public readonly object Identity=new();}
}
public enum Side{Left=-1,Right=1}
public class StateMachine{public int Current=Knight.State.Stand;public bool _executeQueuedState;}
public class Character:UnityEngine.Component{public bool inert,grabbed,isStationary;}
public class Damageable:UnityEngine.Component{public bool isDead;}
public class Formation{}
public class GuardSlot{}
public class Embarkee:UnityEngine.Component{public bool IsEmbarked,IsTargetingEmbarkable;public object EmbarkableTarget;}
public class Knight:UnityEngine.MonoBehaviour
{
 public static class State{public const int Stand=0,GoToWall=1,Assemble=2,Charge=3,InFormation=4,MoveToEmbark=5;}
 public int Style;public bool KnownStyle=true;public float _retreatSpeed=2,_runSpeed=6;public Side side=Side.Right;public bool isCharging,_shouldCharge,isRetreating,_beingControlled,ControlRequested;
 public StateMachine _fsm=new();public Character _character;public Damageable _damageable;public Mover _mover;
 public Embarkee _embarkee=new();public UnityEngine.GameObject helPuzzlePillar;public Formation Formation;
 public Formation GetFormation()=>Formation;public bool ShouldPlayerControl()=>ControlRequested;
}
public class Archer:UnityEngine.MonoBehaviour
{
 public Knight _knight;public Mover _mover;public Character _character;public Damageable _damageable;public Embarkee _embarkee=new();
 public Coatsink.Common.IHaglet behaviour=new Coatsink.Common.Haglet();public GuardSlot _guardSlot;public bool inGuardSlot,ControlRequested,_beingControlled,GoToWall=true;
 public Formation Formation;public Formation GetFormation()=>Formation;public bool ShouldPlayerControl()=>ControlRequested;public bool ShouldGoToWall()=>GoToWall;
 public bool IsGrabbed()=>_character?.grabbed??false;public bool HasEmbarkableTarget()=>_embarkee?.EmbarkableTarget!=null;public bool IsInFormation()=>Formation!=null;
}
public class Kingdom:UnityEngine.MonoBehaviour{public bool isDaytime;public float Left=-100,Right=100;public float GetBorderSideIntact(Side side)=>side==Side.Left?Left:Right;}
public class Managers{public static Managers Inst=new();public Holder holder=new();public PoolManager pools=new();public Kingdom kingdom=new GameObjectHolder().Kingdom;private class GameObjectHolder{public Kingdom Kingdom=new UnityEngine.GameObject().AddComponent<Kingdom>();}}
public static class NetworkBigBoss{public static bool HasWorldAuth=true,IsOnline;}
public class Mover:UnityEngine.Component
{
 public delegate bool ObjectPrefixDelegate(Mover mover,UnityEngine.GameObject goal,float speed,ref float offset,OffsetMode mode);
 public static ObjectPrefixDelegate Intercept;
 public enum GoalMode{Off,Position,Object}public enum OffsetMode{Distance,Formation,Strict}
 public GoalMode goalMode;public UnityEngine.GameObject _goalObject;public float _goalPosition,_goalSpeed,_goalOffset,_pauseTimeout;public OffsetMode _goalOffsetMode;
 public int ObjectCalls,PositionCalls,Stops,Unpauses;public Action OnObjectGoal;public bool ThrowOnObjectGoal;
 public Coatsink.Common.Wait LastWait;
 public Coatsink.Common.Wait SetGoal(UnityEngine.GameObject goal,float speed,float offset=0,OffsetMode mode=OffsetMode.Distance)
 {if(Intercept!=null&&!Intercept(this,goal,speed,ref offset,mode))return null;ObjectCalls++;if(ThrowOnObjectGoal)throw new InvalidOperationException("Injected native goal failure");_goalObject=goal;_goalSpeed=speed;_goalOffset=offset;_goalOffsetMode=mode;goalMode=GoalMode.Object;LastWait=new();OnObjectGoal?.Invoke();return LastWait;}
 public Coatsink.Common.Wait SetGoal(float goal,float speed){PositionCalls++;_goalPosition=goal;_goalSpeed=speed;_goalObject=null;goalMode=GoalMode.Position;return LastWait=new();}
 public void Stop(){Stops++;goalMode=GoalMode.Off;}public void UnPause(){Unpauses++;_pauseTimeout=0;}
 public float DynamicDestination=>goalMode==GoalMode.Object?_goalObject.transform.position.x+_goalOffset*(_goalOffsetMode==OffsetMode.Formation?_goalObject.transform.localScale.x:1):_goalPosition;
}
public class Holder{public Cat catPrefab;}
public class World:UnityEngine.MonoBehaviour{public UnityEngine.Transform gameLayer=new UnityEngine.GameObject().transform;public void OnLevelLoaded(){}}
public class Farmhouse:UnityEngine.MonoBehaviour{}
public class Droppable:UnityEngine.Component{public bool pickedUp;}
public class Persistent:UnityEngine.Component{public string path;}
public class Cat:UnityEngine.MonoBehaviour
{
 public enum State{Roaming=0,Fleeing=1,Following=2,FarmCating=3,Grabbed=4}
 public bool domesticated,playingWithCoin;
 public Farmhouse farmHouse;
 public object followingPlayer;
 public Droppable playCoin;
 public StateMachine fsm=new(){Current=(int)State.FarmCating};
 public void SetColor(UnityEngine.Color color){}
}
public class BiomeHolder{public static BiomeHolder Inst=new();public static int GreeceBiomeIndex=5,NorselandsBiomeIndex=4;public int BiomeIndex=5;public string[] biomePathStrings=new string[6];}
public class BiomeData:UnityEngine.Object{public BiomeAssets biomeSpecificAssets;public BiomeSwapData swapData;}
public class BiomeAssets{public List<Character> uniqueCharacters=new();}
public class BiomeSwapData{public List<PrefabSwapData> prefabSwapPool=new();}
public class PrefabSwapData{public UnityEngine.GameObject swap;}
public static class Scene{public static readonly List<Cat> Cats=new();public static readonly List<Farmhouse> Farms=new();public static readonly List<System.Collections.IEnumerator> Routines=new();}
public class PoolManager
{
 public readonly Dictionary<UnityEngine.GameObject,Pool> Pools=new();
 public bool RefuseCreate;
 public Pool GetPoolByPrefabName(string name)=>Pools.Values.FirstOrDefault(p=>p.prefab.name==name);
 public Pool CreatePoolFor(UnityEngine.GameObject prefab)=>RefuseCreate?null:Pools[prefab]=new Pool{prefab=prefab};
}
public class Pool
{
 public static readonly List<UnityEngine.GameObject> Retired=new();
 public static bool Deferred,ThrowRetire;
 public static int Spawned,FastSpawns,SwapSpawns,Instantiates;
 public static Action<UnityEngine.GameObject> RetireOverride,AfterActivation;
 public static Func<UnityEngine.GameObject,UnityEngine.GameObject> Swap;
 public static Func<UnityEngine.GameObject,bool> RejectSpawn;
 public static readonly List<Cat> SpawnedPrefabs=new();
 public UnityEngine.GameObject prefab;
 public static Pool GetPoolFromPrefabAsset(UnityEngine.GameObject go)=>Managers.Inst.pools.Pools.TryGetValue(go,out var pool)?pool:null;
 public static void DespawnOrDestroy(UnityEngine.GameObject go){Retired.Add(go);if(RetireOverride!=null){RetireOverride(go);return;}if(ThrowRetire)throw new InvalidOperationException("Injected native retire failure");if(Deferred)UnityEngine.Object.Destroy(go);else go.SetActive(false);}
 public UnityEngine.GameObject FastSpawn(UnityEngine.Vector3 pos,UnityEngine.Quaternion rot,UnityEngine.Transform layer)
 {
  FastSpawns++;
  if(RejectSpawn?.Invoke(prefab)==true)return null;
  return SpawnExact(prefab,pos);
 }
 public static UnityEngine.GameObject SpawnGO(UnityEngine.GameObject prefab,UnityEngine.Vector3 pos)
 {
  SwapSpawns++;
  return SpawnExact(Swap?.Invoke(prefab)??prefab,pos);
 }
 public static UnityEngine.GameObject SpawnExact(UnityEngine.GameObject prefab,UnityEngine.Vector3 pos)
 {
  Spawned++;SpawnedPrefabs.Add(prefab.GetComponent<Cat>());
  var go=new UnityEngine.GameObject{name=prefab.name};go.transform.position=pos;go.transform.localScale=prefab.transform.localScale;
  var cat=go.AddComponent<Cat>();go.AddComponent<Droppable>();
  var path=prefab.GetComponent<Persistent>()?.path;
  if(path!=null)go.AddComponent<Persistent>().path="stale pooled path";
  Scene.Cats.Add(cat);
  AfterActivation?.Invoke(go);
  return go;
 }
}
namespace BepInEx.Unity.IL2CPP.Utils.Collections{public static class Extensions{public static System.Collections.IEnumerator WrapToIl2Cpp(this System.Collections.IEnumerator source)=>source;}}
namespace KingdomEnhancedMod{public static class ScaleRegistryHolder{public static void Register(Mover mover,float scale)=>GreekScaleScope.Register(mover,scale);public static void RetryPendingCreation(){}}}
// This existing suite isolates stocking/retirement; the full production birth geometry and
// adapter are linked and exercised by tests/farm-cat-movement, rather than mirrored here.
namespace KingdomEnhancedMod{internal static class FarmCatMovement{internal static bool TryBirth(Farmhouse farm,Cat prefab,UnityEngine.Transform layer,float candidate,out float x){x=candidate;return true;}}}
namespace KingdomEnhancedMod
{
 public static class ModConfig{public class Option{public bool Value=true;}public static Option Enabled=new();}
 public static class PatchRoles_KnightStyle{public static float GetFollowerAnchorPullback(Knight k)=>k.Style==1?6.5f:4.2f;public static bool TryGetResolvedStyleIndex(Knight k,out int style){style=k.Style;return k.KnownStyle;}}
 public class KingdomEnhancedPlugin{public static KingdomEnhancedPlugin Instance=new();public Logger LogSource=new();public class Logger{public readonly List<string> Lines=new();public bool Throw;public void LogInfo(string text){if(Throw)throw new Exception("Logger failure");Lines.Add(text);}public void LogWarning(string text)=>LogInfo(text);public void LogError(string text)=>LogInfo(text);}}
}
