namespace HarmonyLib
{
 [AttributeUsage(AttributeTargets.Class|AttributeTargets.Method,AllowMultiple=true)] public class HarmonyPatch:Attribute {public HarmonyPatch(){}public HarmonyPatch(Type t,string method){}}
 public class HarmonyPostfix:Attribute{}
}
namespace UnityEngine
{
 public class Object
 {
  static int next; public int Id=++next;public IntPtr Pointer;public bool Invalid;
  public int IdCalls, FailIdAtCall;
  public Object(){Pointer=(IntPtr)Id;}
  public int GetInstanceID(){if(++IdCalls==FailIdAtCall)throw new InvalidOperationException("identity transient");if(Invalid)throw new InvalidOperationException("destroyed");return Id;}
 }
 public class Component:Object
 {
  GameObject owner;
  public int GameObjectReads;
  public GameObject gameObject { get { GameObjectReads++; return owner; } set => owner=value; }
  public Transform transform=>gameObject.transform;
  public T GetComponent<T>()where T:Component=>gameObject.GetComponent<T>();
 }
 public class GameObject:Object
 {
  public string name; public bool activeInHierarchy=true; public Scene scene=new(){valid=true};public Transform transform;readonly List<Component> components=new();
  public GameObject(string name="actor"){this.name=name;transform=new Transform{gameObject=this};}
  public T AddComponent<T>()where T:Component,new(){var c=new T{gameObject=this};components.Add(c);return c;}
  public T GetComponent<T>()where T:Component=>components.OfType<T>().FirstOrDefault();
 }
 public struct Scene {public bool valid;public bool IsValid()=>valid;}
 public struct Vector3
 {
  public float x,y,z;public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
  public static int IndexerCalls;
  public float this[int i]{get{IndexerCalls++;return i==0?x:i==1?y:z;}set{IndexerCalls++;if(i==0)x=value;else if(i==1)y=value;else z=value;}}
 }
 public class Transform:Component
 {
  Vector3 scale=new(1,1,1);public int Reads,Writes;public bool FailWrite,CommitBeforeFailure;public int FailReads;
  public Vector3 localScale{get{Reads++;if(FailReads-->0)throw new InvalidOperationException("read fault");return scale;}set{if(FailWrite){FailWrite=false;if(CommitBeforeFailure){scale=value;Writes++;}throw new InvalidOperationException("write fault");}scale=value;Writes++;}}
 }
 public class Animator {public bool Fisher;public bool GetBool(int key)=>Fisher;}
 public static class Time{public static int frameCount;public static float timeScale=1f;}
}
namespace Il2CppSystem{public class Object{}}
public class Mover:UnityEngine.Component{public bool enabled=true;}
public class WarriorGhostLeader : UnityEngine.Component
{
 public Mover _mover;
 public void OnEnable() {}
}
public class Embarkee:UnityEngine.Component{public bool IsEmbarked,IsTargetingEmbarkable;}
public class Ninja:UnityEngine.Component
{
 public static int APIsFisher{get;set;}=17;public bool _isFisher;public UnityEngine.Animator _animator=new();
 public void OnStyleSwap(int isFisher){}public void SetAnimation(int animCode){}public void Persistent_IBehaviour_ApplyData(Il2CppSystem.Object data){}public void DeserializeFromData(){}
}
public class Banker:UnityEngine.Component {public Mover _mover;public void OnEnable(){}}
public class Dog:UnityEngine.Component{public void OnEnable(){}}
public class Hermit:UnityEngine.Component
{
 public enum HermitType{Baker,Horn,Horse,Ballista,Knight,Fire,Other}public HermitType Type;public Mover mover;public void OnEnable(){}public void OnDestroy(){}
}
public class BiomeHolder {public static BiomeHolder Inst=new();public const int GreeceBiomeIndex=3;int index=3;public bool FailRead;public int BiomeIndex{get{if(FailRead)throw new InvalidOperationException("biome read fault");return index;}set=>index=value;}}
public static class NetworkBigBoss{public static bool HasWorldAuth=true;}
namespace KingdomEnhancedMod
{
 public static class ModConfig{public static Setting Enabled=new();public class Setting{public bool Value=true;}}
 public class KingdomEnhancedPlugin{public static KingdomEnhancedPlugin Instance;public Logger LogSource=new();public class Logger{public void LogError(object message)=>throw new Exception("adapter error: "+message);public void LogWarning(object message){}public void LogInfo(object message){}}}
#if !ANDROID
 public static class ScaleRegistryHolder
 {
  public static void RetryPendingCreation(){}
  public static void Register(Mover m,float y)=>GreekScaleScope.Register(m,y);
  public static bool TryGet(Mover m,out float y)=>GreekScaleScope.TryGet(m,out y);
  public static void Unregister(Mover m)=>GreekScaleScope.Unregister(m);
 }
#endif
}
