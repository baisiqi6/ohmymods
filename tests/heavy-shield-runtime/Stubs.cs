// Synthetic native boundary only: tests execute the linked production runtime/combat/visual/life code.
// These objects cannot qualify live game behavior or replace actual interop compilation.
#if KTC_GAME_248 || KTC_GAME_250
global using TrollPauseMotion = Troll._PauseMotion_d__117;
#else
global using TrollPauseMotion = Troll._PauseMotion_d__114;
#endif
using System.Reflection;
using KingdomEnhancedMod;
internal static class NativeBoundaryWrites { internal static int Count; }
namespace Il2CppInterop.Runtime.InteropTypes
{
    public class Il2CppObjectBase { private static int Next; public IntPtr Pointer = (IntPtr)(++Next);
        public T TryCast<T>() where T : class => this as T; }
}
namespace Il2CppSystem.Collections
{
    public class IEnumerator : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase { }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T> : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase { private T[] Rows; public Il2CppReferenceArray(T[] rows){Rows=rows;} public int Length=>Rows.Length;
        public T this[int i] {get=>Rows[i];set=>Rows[i]=value;} }
}
namespace Il2CppInterop.Runtime.Attributes { public class HideFromIl2CppAttribute : Attribute {} }
// The ANDROID diagnostic in HeavyShieldRuntime's existing attach catch reads Signature; the host
// boundary only needs the exception shape, never a live missing ICall.
namespace Il2CppInterop.Runtime
{
    public class MissingIl2CppInternalCallException : Exception
    {
        public string Signature;
        public MissingIl2CppInternalCallException(string message) : base(message) { }
    }
}
namespace Il2CppInterop.Runtime.Injection
{ public static class ClassInjector { public static bool IsTypeRegisteredInIl2Cpp(Type t)=>true; public static void RegisterTypeInIl2Cpp<T>(){} public static void RegisterTypeInIl2Cpp(Type t){} } }
namespace UnityEngine
{
    public class Object : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase { public virtual int GetInstanceID()=>Pointer.ToInt32();public static void Destroy(Object o) { if(o is GameObject g){g.SetActive(false);g.SendMessage("OnDestroy");} else if(o is Texture2D t)t.Destroyed=true; else if(o is Sprite s)s.Destroyed=true; } }
    public class Component : Object { public GameObject gameObject; public Transform transform=>gameObject.transform;
        public T GetComponentInChildren<T>() where T:Component
        {
            if(typeof(T)==typeof(SpriteRenderer)) GameObject.SpriteHierarchyLookups++;
            return Find(transform);
            static T Find(Transform root)
            {
                if(root.GetComponent<T>() is T component) return component;
                foreach(var child in root.Children)
                    if(child.gameObject.activeInHierarchy && Find(child) is T match) return match;
                return null;
            }
        }
        public T GetComponent<T>() where T:Component=>gameObject.GetComponent<T>(); }
    public class Behaviour : Component { protected bool On=true;public int EnabledWrites;public bool isActiveAndEnabled=>enabled&&gameObject!=null&&gameObject.activeInHierarchy;
        public virtual bool enabled {get=>On;set{NativeBoundaryWrites.Count++;EnabledWrites++;bool changed=On!=value;On=value;
            if(changed&&gameObject?.activeInHierarchy==true)GameObject.Message(this,value?"OnEnable":"OnDisable");}} }
    public class MonoBehaviour : Behaviour { public MonoBehaviour(){} public MonoBehaviour(IntPtr p){Pointer=p;} }
    public class GameObject : Object
    {
        private static int NextId; public static int LifeAdds,Created,SpriteHierarchyLookups,SpriteRootLookups;
        public static readonly List<GameObject> FxRoots = new(); private int Id=++NextId; public string name; public int layer; public bool activeInHierarchy=true;
        public Transform transform; public Scene scene; public Dictionary<Type,Component> Components=new();
        public GameObject(string n="root"){NativeBoundaryWrites.Count++;Created++;name=n;transform=new Transform{gameObject=this}; if (n.StartsWith("KEM_")) FxRoots.Add(this);}
        public override int GetInstanceID()=>Id;
        public T AddComponent<T>() where T:Component
        { NativeBoundaryWrites.Count++;var ctor=typeof(T).GetConstructor(new[]{typeof(IntPtr)}); T c=(T)(ctor!=null?ctor.Invoke(new object[]{(IntPtr)(Id+10000)}):Activator.CreateInstance(typeof(T)));
          c.gameObject=this;Components[typeof(T)]=c;if(typeof(T)==typeof(CombatTargetLifeMarker))LifeAdds++;Message(c,"OnEnable");return c; }
        public T GetComponent<T>() where T:Component { if(typeof(T)==typeof(SpriteRenderer)) SpriteRootLookups++; return Components.Values.OfType<T>().FirstOrDefault(); }
        public void SetActive(bool active) {NativeBoundaryWrites.Count++;activeInHierarchy=active;foreach(var c in Components.Values.ToArray())if(c is not Behaviour b||b.enabled)Message(c,active?"OnEnable":"OnDisable");}
        public void SendMessage(string name){foreach(var c in Components.Values.ToArray())Message(c,name);}
        internal static void Message(Component c,string name)=>c.GetType().GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance)?.Invoke(c,null);
    }
    // Test geometry supports translation and signed/non-unit scale; rotations are
    // intentionally not simulated. World/local positions must stay consistent.
    public class Transform : Component {public Vector3 localPosition;public Vector3 localScale=Vector3.one;public Quaternion localRotation;public Transform parent;
        internal readonly List<Transform> Children=new();
        public int PositionWrites;
        public Vector3 position {get=>parent==null?localPosition:parent.TransformPoint(localPosition);set{PositionWrites++;localPosition=parent==null?value:parent.InverseTransformPoint(value);}}
        public Vector3 lossyScale=>parent==null?localScale:new(localScale.x*parent.lossyScale.x,localScale.y*parent.lossyScale.y,localScale.z*parent.lossyScale.z);
        public Vector3 TransformPoint(Vector3 p){var w=position;var s=lossyScale;return new(w.x+p.x*s.x,w.y+p.y*s.y,w.z+p.z*s.z);}
        public Vector3 InverseTransformPoint(Vector3 p){var w=position;var s=lossyScale;return new((p.x-w.x)/s.x,(p.y-w.y)/s.y,(p.z-w.z)/s.z);}
        public void SetParent(Transform p,bool v){var w=position;if(parent!=p){parent?.Children.Remove(this);parent=p;p?.Children.Add(this);}if(v)position=w;} public bool IsChildOf(Transform t)=>this==t||parent!=null&&parent.IsChildOf(t); }
    public struct Scene {public int handle;}
    public struct LayerMask { public int value; }
    public struct ContactFilter2D { public LayerMask layerMask; public bool useLayerMask,useTriggers,useDepth,useOutsideDepth,useNormalAngle,useOutsideNormalAngle; }
    public struct Vector2 { public float x,y; public Vector2(float a,float b){x=a;y=b;} }
    public struct Vector3 { public float x,y,z;public Vector3(float a,float b,float c=0){x=a;y=b;z=c;}
        public static Vector3 zero=>new();public static Vector3 one=>new(1,1,1);
        public static Vector3 operator -(Vector3 a,Vector3 b)=>new(a.x-b.x,a.y-b.y,a.z-b.z); }
    public struct Quaternion { public static Quaternion identity=>new(); }
    public struct Color { public static Color white => new(1f,1f,1f,1f); public int Value; public float r,g,b,a;
        public Color(int n){Value=n;r=g=b=a=1f;} public Color(float rr,float gg,float bb,float aa=1f){Value=0;r=rr;g=gg;b=bb;a=aa;}
        public static bool operator ==(Color x,Color y)=>x.Value==y.Value&&x.r==y.r&&x.g==y.g&&x.b==y.b&&x.a==y.a;
        public static bool operator !=(Color x,Color y)=>!(x==y);public override bool Equals(object o)=>o is Color c&&c==this;public override int GetHashCode()=>Value; }
    public struct Color32 { public byte r,g,b,a; public Color32(byte rr,byte gg,byte bb,byte aa){r=rr;g=gg;b=bb;a=aa;} }
    public struct Rect { public float x,y,width,height; public Rect(float xx,float yy,float w,float h){x=xx;y=yy;width=w;height=h;} }
    public enum TextureFormat { RGBA32=4, ARGB32=5 }
    public enum FilterMode { Point=0, Bilinear=1 }
    public enum TextureWrapMode { Repeat=0, Clamp=1 }
    public enum SpriteMeshType { FullRect=0, Tight=1 }
    public class Texture2D : Object
    {
        public int width,height; public TextureFormat format; public FilterMode filterMode; public TextureWrapMode wrapMode; public int anisoLevel;
        internal Color32[] Pixels; public int GetPixels32Calls,SetPixels32Calls,ApplyCalls; public bool Unreadable,Destroyed;
        public Texture2D(int w,int h,TextureFormat f,bool mipmaps){width=w;height=h;format=f;Pixels=new Color32[w*h];}
        public Color32[] GetPixels32(){GetPixels32Calls++;if(Unreadable)throw new Exception("texture not readable");var copy=new Color32[Pixels.Length];Array.Copy(Pixels,copy,Pixels.Length);return copy;}
        public void SetPixels32(Color32[] pixels){SetPixels32Calls++;if(pixels==null||pixels.Length!=Pixels.Length)throw new Exception("texture pixel length");Array.Copy(pixels,Pixels,Pixels.Length);}
        public void Apply(bool updateMipmaps,bool makeNoLongerReadable){ApplyCalls++;}
        internal Color32[] ReadOwnedPixels() => (Color32[])Pixels.Clone();
        public ulong GetImageDataSize()=>(ulong)(Pixels.Length*4);
        public IntPtr GetWritableImageData(int mipLevel)=>IntPtr.Zero;
    }
    public static class ImageConversion
    {
        public static bool LoadImage(Texture2D texture, byte[] bytes, bool markNonReadable)
        {
            if (!PixelFxTests.PngHeader.TryReadDimensions(bytes, out int width, out int height)) return false;
            texture.width = width;
            texture.height = height;
            texture.Pixels = new Color32[width * height];
            texture.Pixels[0].a = 255; // This boundary models decoded dimensions and a visible strip.
            return true;
        }
    }
    public class Sprite : Object
    {
        public static int CreateCalls; public Texture2D texture; public Rect rect; public float pixelsPerUnit; private Vector2 Pivot; public bool Destroyed;
        public Vector2 pivot=>Pivot;
        public static Sprite Create(Texture2D texture,Rect rect,Vector2 pivot,float pixelsPerUnit,uint extrude,SpriteMeshType meshType)
        {CreateCalls++;if(texture==null)throw new Exception("sprite texture required");return new Sprite{texture=texture,rect=rect,Pivot=new Vector2(pivot.x*rect.width,pivot.y*rect.height),pixelsPerUnit=pixelsPerUnit};}
    }
    public class RuntimeAnimatorController : Object {}
    public class Animator : Behaviour {public RuntimeAnimatorController runtimeAnimatorController=new();public float Speed;public bool ReadFails;public int SpeedReads;public static int StringReads,IntReads;
        // Unity's string overload is StringToHash(name) + GetFloat(int); the Android 2.4 player has no
        // Animator::GetFloatString_Injected ICall, so the ANDROID production path caches StringToHash and
        // uses the int overload. The ANDROID string overload throws (like flipY) to prove it is unused.
        public static int StringToHash(string name)=>name!=null?name.GetHashCode():0;
        public float GetFloat(int id){SpeedReads++;IntReads++;if(ReadFails)throw new Exception("animation sample unavailable");if(id!=StringToHash("Speed"))throw new Exception("unexpected animator parameter");return Speed;}
#if ANDROID
        public float GetFloat(string name){SpeedReads++;StringReads++;throw new Exception("Android 2.4 Animator has no GetFloat(string) ICall");}
#else
        public float GetFloat(string name){SpeedReads++;StringReads++;if(ReadFails)throw new Exception("animation sample unavailable");if(name!="Speed")throw new Exception("unexpected animator parameter");return Speed;}
#endif
    }
    public class Material : Object {}
    public class MaterialPropertyBlock {}
    // Synthetic renderer boundary: the real Renderer owns enabled/forceRenderingOff; SpriteRenderer
    // only adds sprite properties. Android 2.4 has no forceRenderingOff ICall, so the ANDROID stub
    // throws (like flipY) to prove the compat path never reads or writes it.
    public class Renderer : Behaviour { public int VisibilityWrites;
#if ANDROID
        public static int ForceOffReads,ForceOffWrites;
        public bool forceRenderingOff{get{ForceOffReads++;throw new Exception("Android 2.4 Renderer has no forceRenderingOff ICall");}
            set{ForceOffWrites++;throw new Exception("Android 2.4 Renderer has no forceRenderingOff ICall");}}
#else
        private bool Off;
        public bool forceRenderingOff {get=>Off;set{NativeBoundaryWrites.Count++;VisibilityWrites++;Off=value;}}
#endif
    }
    public class SpriteRenderer : Renderer { public bool flipX;
        public static Action<SpriteRenderer,bool> BeforeEnabledChange;
        public override bool enabled { get=>base.enabled; set { BeforeEnabledChange?.Invoke(this,value);base.enabled=value; } }
#if ANDROID
        public static int FlipYReads,FlipYWrites;
        public bool flipY{get{FlipYReads++;throw new Exception("Android 2.4 SpriteRenderer has no flipY getter");}set{FlipYWrites++;throw new Exception("Android 2.4 SpriteRenderer has no flipY setter");}}
#else
        public bool flipY;
#endif
        public int sortingLayerID,sortingOrder;public Color color=new(1f,1f,1f,1f);
        public Sprite sprite;public Material sharedMaterial=new(); public void GetPropertyBlock(MaterialPropertyBlock b){}public void SetPropertyBlock(MaterialPropertyBlock b){NativeBoundaryWrites.Count++;} }
    public class Collider2D : Component
    {
        public T GetComponentInParent<T>() where T:Component
        {
            for(var node=transform;node!=null;node=node.parent)
                if(node.GetComponent<T>() is T component)return component;
            return null;
        }
    }
    public class Rigidbody2D : Component {public bool VelocityReadFails;public int VelocityReads;private Vector2 Velocity;
        public Vector2 velocity {get{VelocityReads++;if(VelocityReadFails)throw new Exception("physical velocity unavailable");return Velocity;}set=>Velocity=value;}
        public Vector2 linearVelocity { get => velocity; set => velocity = value; }
        public float linearVelocityX { get => velocity.x; set => velocity = new(value, velocity.y); } }
    public static class Time {public static float time,deltaTime=.2f,timeScale=1,unscaledTime;public static int frameCount {get;set;}public static bool UnscaledFails;
        private static double Unscaled;
        public static double unscaledTimeAsDouble {get{if(UnscaledFails)throw new Exception("clock unavailable");return Unscaled;}set{Unscaled=value;}}}
}
#if ANDROID
namespace Il2CppCoatsink.Common { public class IHaglet : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase {}
    public class Haglet : IHaglet {public bool stopped,completed,executing;} }
namespace Coatsink.Common { public class IHaglet : Il2CppCoatsink.Common.Haglet {}
    public class Haglet : IHaglet {} }
#else
namespace Coatsink.Common { public class IHaglet : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase {}
    public class Haglet : IHaglet {public bool stopped,completed,executing;} }
#endif
public enum Side {Left=-1,Right=1}
public enum EnemyType {TrollWeak,TrollMedium,ToughTroll,Ogre,Squid,Boss,KillerBoss,Stealer,BossWithStealer,GauntletBoss,Crusher,Knight,Archer,Object}
[Flags] public enum DamageSource { Troll=1, Arrow=2, BoulderFriendly=4, BoulderEnemy=8, Knight=16, Ogre=32, Bolt=64, PlayerSteed=128, Pike=256, Fire=512, Stealer=1024, Boar=2048, Trap=4096, Crusher=8192, Fleet=16384, GreedProjectile=32768, SerpentAttack=65536 }
public static class NetworkBigBoss { public static bool HasWorldAuth=true,IsOnline; }
public static class ProgramDirector {public static bool Main=true;public static bool IsMainSceneActive()=>Main;}
public class Game
{
    public enum State {Playing,Other}
    public int StateReads;
    private State _state;
    public State state { get { StateReads++; return _state; } set => _state = value; }
}
public class World {public UnityEngine.Transform gameLayer=new UnityEngine.GameObject("world").transform;}
public class Managers { public static Managers Inst=new();public World world=new();public Game game=new();public TargetCacher targetCache=new();public Kingdom kingdom=new(); }
public class Kingdom {public Player playerOne,playerTwo;public float Home=5;public bool GuardPositionFault;
    public KeyValuePair<Side,float> GetGuardPosition(Side s)=>GuardPositionFault
        ? throw new InvalidOperationException("guard anchor unavailable") : new(s,Home*(int)s);}
public class TargetCacher { public List<Damageable> _trollPriorityTargets=new();public bool FailDeregister;public int Writes;
    public void RegisterPriorityTarget(Damageable d){NativeBoundaryWrites.Count++;Writes++;if(!_trollPriorityTargets.Contains(d))_trollPriorityTargets.Add(d);}
    public void DeregisterPriorityTarget(Damageable d){NativeBoundaryWrites.Count++;Writes++;if(FailDeregister)throw new Exception("target release failed");_trollPriorityTargets.Remove(d);} }
public class Mover : UnityEngine.Behaviour
{ public enum GoalMode {Off,Position,Object}public enum OffsetMode{Distance,Formation,Strict}public enum FacingMode {Ahead,Left=-1,Right=1,Target=2}
    public int CommandWrites;public GoalMode goalMode;public float _goalPosition,_goalSpeed,_goalOffset;public UnityEngine.GameObject _goalObject,facingTarget;
    public OffsetMode _goalOffsetMode;public FacingMode facingMode;
    public float ActualSpeedValue;public bool ActualSpeedFails;public int ActualSpeedReads;
    public float ActualSpeed {get{ActualSpeedReads++;if(ActualSpeedFails)throw new Exception("actual speed unavailable");return ActualSpeedValue;}}
    public UnityEngine.Rigidbody2D Body;public bool BodyReadFails;public int BodyReads;
    public UnityEngine.Rigidbody2D rigidbody {get{BodyReads++;if(BodyReadFails)throw new Exception("body unavailable");return Body;}}
    public int PauseCalls;
    public float LastPauseTimeout;
    public void Pause(float timeout) { PauseCalls++; LastPauseTimeout = timeout; }
    public void SetGoalNoHaglet(float x,float s){NativeBoundaryWrites.Count++;CommandWrites++;_goalPosition=x;_goalSpeed=s;goalMode=GoalMode.Position;_goalObject=null;}
    public void SetFacingMode(FacingMode f,UnityEngine.GameObject g){NativeBoundaryWrites.Count++;CommandWrites++;facingMode=f;facingTarget=g;}
    public void Stop(){goalMode=GoalMode.Off;_goalSpeed=0f;}
}
public class Persistent : UnityEngine.Behaviour {}
public class Embarkee : UnityEngine.Behaviour {public bool IsEmbarked,IsTargetingEmbarkable;public static Action MutationCheck;
    public override bool enabled {get=>base.enabled;set{MutationCheck?.Invoke();base.enabled=value;}} }
public class Peasant : UnityEngine.Component {}
public class Character : UnityEngine.Behaviour {public bool grabbed;public UnityEngine.Color outfitColor=new(1),outfitSecondaryColor=new(2);
    private bool _grabbable=true;
    public bool GrabbableReadFault;
    public int GrabbableWrites;
    public bool grabbable
    {
        get => GrabbableReadFault ? throw new InvalidOperationException("grab flag unavailable") : _grabbable;
        set { GrabbableWrites++; _grabbable=value; }
    }
    public float _inspiredUntil;public int InspiredDamageCallbacks;
    public bool IsInspired()=>UnityEngine.Time.time<_inspiredUntil;
    public void OnPreDamageInspired(ref int damage,UnityEngine.GameObject source,DamageSource kind){InspiredDamageCallbacks++;if(UnityEngine.Time.time<_inspiredUntil)damage=0;}
    public static int Demotes;public Func<Character> DemoteResult;public Character Demote(){using var scope=HeavyShieldRuntime.BeginNativeDemote(this);
        Demotes++;var result=DemoteResult?.Invoke();HeavyShieldRuntime.ObserveNativeDemoteReturn(scope,result);return result;} }
public class Damageable : UnityEngine.Behaviour
{
    public bool invulnerable,isDead;public int Health=10,NativeHits,NativeCalls;public bool Allowed=true;
    public DamageSource? DamagedByMask;
    public int surface;
    public bool IsInBlockingFormation;
    public Action AfterReceive; // Controlled synchronous extension before the real damage Finalizer.
    private static readonly System.Reflection.MethodInfo Prefix = typeof(HeavyShieldReceiveDamage)
        .GetMethod("Prefix", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
    private static readonly System.Reflection.MethodInfo Finalizer = typeof(HeavyShieldReceiveDamage)
        .GetMethod("Finalizer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
    public bool IsDamagedBy(DamageSource d) => Allowed && (!DamagedByMask.HasValue || (DamagedByMask.Value & d) != 0);
    public void ReceiveDamage(int damage,UnityEngine.GameObject source,DamageSource kind)=>ReceiveDamage(damage,source,kind,new());
    public void ReceiveDamage(int damage,UnityEngine.GameObject source,DamageSource kind,UnityEngine.Vector2 push)
    {
        object[] args = { this, damage, source, kind, null };
        Exception fault = null;
        try
        {
            bool original = (bool)Prefix.Invoke(null, args);
            if(original){NativeCalls++;var character=GetComponent<Character>();if(character!=null)character.OnPreDamageInspired(ref damage,source,kind);}
            if(original && !invulnerable){NativeHits++;Health-=damage;isDead=Health<=0;}
            AfterReceive?.Invoke();
        }
        catch (Exception ex) { fault = ex; throw; }
        finally { Finalizer.Invoke(null, new object[] { this, source, kind, fault, args[4] }); }
    }
}
public class ArrowAttack : UnityEngine.Object {}
public class Scanner
{
    public UnityEngine.GameObject[] Rows=Array.Empty<UnityEngine.GameObject>();
    public UnityEngine.Transform observer;
    public float range=6,rangeBehind=6,_height=6,_interval=.5f,_lastRefresh;
    public bool _excludeDead; public string[] _tags; public object additionalRequirements;
    public UnityEngine.ContactFilter2D _contactFilter=new(){layerMask=new(){value=65536},useLayerMask=true,useTriggers=true};
    public int _numFiltered, Refreshes; public Action OnRefresh;
    public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.GameObject> _filtered=new(new UnityEngine.GameObject[12]);
    public void Refresh(bool force)
    {
        if(!force && UnityEngine.Time.time-_lastRefresh<_interval)return;
        Refreshes++;_lastRefresh=UnityEngine.Time.time;_numFiltered=Math.Min(Rows.Length,12);
        for(int i=0;i<_numFiltered;i++)_filtered[i]=Rows[i]; // Deliberately retain the stale tail like native Scanner.
        OnRefresh?.Invoke();
    }
    public int GetAll(out Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.GameObject> rows)
    {
        Refresh(false);int n=0;for(int i=0;i<_numFiltered;i++)if(_filtered[i]!=null&&_filtered[i].activeInHierarchy)_filtered[n++]=_filtered[i];
        _numFiltered=n;rows=_filtered;return n;
    }
}
public class Archer : UnityEngine.Behaviour
{
    public enum AttackMode {Ranged,Melee,Shield}
    public Character _character;public Damageable _damageable;public Mover _mover;public Persistent persistent;
    public UnityEngine.SpriteRenderer _spriteRenderer;public UnityEngine.Animator _animator;public Embarkee Embarkee;
    public object _guardSlot,_knight,_currentFormation,_unitController;public Scanner _enemyScanner=new();public Side _guardSide;
    public int _guardDepth,_absoluteFaceIndex;public AttackMode _desiredAttackMode,_attackMode;
    public ArrowAttack ActiveArrowAttack=new();public float _cooldown,walkSpeed=1;
    public Coatsink.Common.IHaglet behaviour=new Coatsink.Common.Haglet(),shoot=new Coatsink.Common.Haglet(),attack=new Coatsink.Common.Haglet();
    public bool StopFails,JobExitFails;public int NativeDisables,NativeEnables,NativeJobExits;public Action NativeAfterDisable;public static Action MutationCheck;
    public override bool enabled
    {get=>base.enabled;set { MutationCheck?.Invoke();if(base.enabled==value)return;base.enabled=value;
        foreach(Coatsink.Common.Haglet h in new[]{behaviour,shoot,attack}){h.stopped=!value&&!StopFails;h.executing=false;}
        if(!value){NativeDisables++;if(!JobExitFails){NativeJobExits+=(_guardSlot!=null?1:0)+(_knight!=null?1:0)+(_currentFormation!=null?1:0);_guardSlot=null;_knight=null;_currentFormation=null;}
            Managers.Inst.targetCache.DeregisterPriorityTarget(_damageable);_guardSide=Side.Left;_guardDepth=0;_absoluteFaceIndex=0;
            _desiredAttackMode=AttackMode.Ranged;_attackMode=AttackMode.Ranged;_cooldown=0;_character.outfitColor=new(10);
            _animator.runtimeAnimatorController=new();ActiveArrowAttack=null;NativeAfterDisable?.Invoke();}
        else {NativeEnables++;Managers.Inst.targetCache.RegisterPriorityTarget(_damageable);}
    }}
}
public class Enemy : UnityEngine.Component {public EnemyType Type;}
public class Troll : Enemy
{
    public DamageSource damageSource=DamageSource.Troll;
    public UnityEngine.Vector2 knightBounceForce;
    private Il2CppSystem.Collections.IEnumerator _currentPause;
    public bool PauseReadFault;
    public Il2CppSystem.Collections.IEnumerator _pauseMotion
    {
        get { if(PauseReadFault) throw new InvalidOperationException("controlled pause getter fault"); return _currentPause; }
        set => _currentPause = value;
    }
    public int PushCalls,PauseCalls,CoroutineCalls;
    public Damageable _collidingDamageable;
    public void TryDamage(Damageable d){_collidingDamageable=d;}
    public void ApplyCollisionDamage(Damageable d)
    {
        if(_collidingDamageable!=d) return;
        d.ReceiveDamage(1,gameObject,damageSource);
        _pauseMotion=new TrollPauseMotion{__4__this=this,__1__state=1,duration=1f/15f,velocityAfter=new(2.5f,3.5f),VectorWrites=0};
    }
    public void OnPush(UnityEngine.Vector2 v){PushCalls++;}
    public Il2CppSystem.Collections.IEnumerator PauseMotion(float duration,UnityEngine.Vector2 after)
    {PauseCalls++;return new TrollPauseMotion{__4__this=this,duration=duration,velocityAfter=after};}
    public void StartCoroutine(Il2CppSystem.Collections.IEnumerator e){CoroutineCalls++;}
#if KTC_GAME_248 || KTC_GAME_250
    public class _PauseMotion_d__117 : Il2CppSystem.Collections.IEnumerator
#else
    public class _PauseMotion_d__114 : Il2CppSystem.Collections.IEnumerator
#endif
    {
        public int __1__state;
        public Troll __4__this;
        public float duration;
        private UnityEngine.Vector2 _velocityAfter;
        public int VectorWrites;
        public UnityEngine.Vector2 velocityAfter
        {get=>_velocityAfter;set{_velocityAfter=value;VectorWrites++;}}
    }
}
#if (KTC_GAME_248 || KTC_GAME_250) && !ANDROID
public class AnubisWarriorEnemy : Enemy {}
public class Lurker : Enemy
{
    public DamageSource damageSource = DamageSource.Troll;
    public UnityEngine.Vector2 knightBounceForce;
    public Il2CppSystem.Collections.IEnumerator _pauseMotion;
    public Damageable _collidingDamageable;
    public void TryDamage(Damageable target) {_collidingDamageable=target;}
    public void ApplyCollisionDamage(Damageable target) {}
    public class _PauseMotion_d__123 : Il2CppSystem.Collections.IEnumerator
    {
        public int __1__state;
        public Lurker __4__this;
        public float duration;
        public UnityEngine.Vector2 velocityAfter;
    }
}
#endif
public class GreedArcher : Enemy {}
public class CrownStealer : Enemy
{
    public DamageSource damageSource=DamageSource.Troll;
    public Damageable _collidingDamageable;
    public Mover _mover;
    public void TryDamage(Damageable d){if(d.IsDamagedBy(damageSource))_collidingDamageable=d;}
    public void OnTriggerEnter2D(UnityEngine.Collider2D other)
    {
        var damage=other.GetComponentInParent<Damageable>();
        if(damage!=null)TryDamage(damage);
    }
}
namespace HarmonyLib
{
    public class HarmonyPatch : Attribute {public HarmonyPatch(){}public HarmonyPatch(Type type,string method){}}
    public class HarmonyPostfix : Attribute {}
    public static class AccessTools {public static MethodInfo Method(Type t,string n,Type[] p)=>t.GetMethod(n,p);}
    public class Patch {public MethodInfo PatchMethod;}
    // Deliberately no PatchManager type: the real helper must use the live compat query.
    public class PatchInfo { public Patch[] prefixes, finalizers, postfixes; }
    public class Patches
    {
        public System.Collections.ObjectModel.ReadOnlyCollection<Patch> Prefixes, Finalizers, Postfixes;
        public Patches(List<Patch> p, List<Patch> f, List<Patch> after)
        { Prefixes=p.AsReadOnly(); Finalizers=f.AsReadOnly(); Postfixes=after.AsReadOnly(); }
    }
    public class Harmony
    {public static bool Installed=true;public static Patches GetPatchInfo(MethodBase m)
        {if(!Installed||m==null)return null;Type t=m.DeclaringType==typeof(Damageable)?typeof(HeavyShieldReceiveDamage)
            :m.DeclaringType==typeof(Character)?typeof(HeavyShieldNativeDemote)
            :m.DeclaringType==typeof(CrownStealer)?(m.Name=="TryDamage"?typeof(HeavyShieldStealerIntent):typeof(HeavyShieldStealerTrigger))
#if (KTC_GAME_248 || KTC_GAME_250) && !ANDROID
            :m.DeclaringType==typeof(Lurker)?(m.Name=="TryDamage"?typeof(HeavyShieldLurkerIntent):typeof(HeavyShieldLurkerImpact))
#endif
            :(m.Name=="TryDamage"?typeof(HeavyShieldTrollIntent):typeof(HeavyShieldTrollImpact));
            var p=new List<Patch>();p.Add(new(){PatchMethod=t.GetMethod("Prefix",BindingFlags.NonPublic|BindingFlags.Static)});
            var finals=new List<Patch>();var f=t.GetMethod("Finalizer",BindingFlags.NonPublic|BindingFlags.Static);if(f!=null)finals.Add(new(){PatchMethod=f});
            var posts=new List<Patch>();var after=t.GetMethod("Postfix",BindingFlags.NonPublic|BindingFlags.Static);if(after!=null)posts.Add(new(){PatchMethod=after});return new Patches(p,finals,posts);} }
}
namespace KingdomEnhancedMod
{
    internal class BoolConfig {internal bool Value=true;}
    internal static class ModConfig {internal static BoolConfig Enabled=new(),HeavyShieldEnabled=new();}
    internal class Logger {internal int Warnings,Infos;internal List<string> WarningMessages=new();
        internal void LogWarning(string s){Warnings++;WarningMessages.Add(s);}internal void LogInfo(string s){Infos++;} }
    internal class KingdomEnhancedPlugin {internal static KingdomEnhancedPlugin Instance=new();internal Logger LogSource=new();}
    internal static class HeavyShieldArt
    {
        internal static bool Available=true;internal static int SpriteReads;
        private static readonly UnityEngine.Texture2D[] Textures=new UnityEngine.Texture2D[2];
        private static readonly UnityEngine.Sprite[][] Frames={new UnityEngine.Sprite[HeavyShieldArtLayout.SoldierFrameCount],new UnityEngine.Sprite[HeavyShieldArtLayout.SoldierFrameCount]};
        internal static bool TryGetSoldierSprite(int n,out UnityEngine.Sprite sprite)=>TryGetSoldierSprite(n,HeavyShieldArtDensity.Detail,out sprite);
        internal static bool TryGetSoldierSprite(int n,HeavyShieldArtDensity density,out UnityEngine.Sprite sprite)
        {
            sprite=null;if(!Available||n<0||n>=HeavyShieldArtLayout.SoldierFrameCount)return false;
            int d=density==HeavyShieldArtDensity.Coarse?1:density==HeavyShieldArtDensity.Detail?0:-1;if(d<0)return false;
            var texture=Textures[d]??(Textures[d]=MakeTexture(d==1));
            var rows=Frames[d];sprite=rows[n]??(rows[n]=MakeSprite(texture,d==1,n));SpriteReads++;return sprite!=null;
        }
        // A fixed, varied source atlas: stable texture identity, binary/partial alpha and
        // several luminance levels so the palette can be inspected without game assets.
        private static UnityEngine.Texture2D MakeTexture(bool coarse)
        {
            int width=coarse?HeavyShieldArtLayout.SoldierColumns*HeavyShieldArtLayout.SoldierCoarseCellWidth:HeavyShieldArtLayout.SoldierSheetWidth;
            int height=coarse?HeavyShieldArtLayout.SoldierRows*HeavyShieldArtLayout.SoldierCoarseCellHeight:HeavyShieldArtLayout.SoldierSheetHeight;
            var texture=new UnityEngine.Texture2D(width,height,UnityEngine.TextureFormat.RGBA32,false);
            var pixels=new UnityEngine.Color32[width*height];
            for(int y=0;y<height;y++)
            {
                int row=y*width;
                for(int x=0;x<width;x++)
                {
                    bool clear=(x%11)<2&&(y%7)<2;
                    byte v=(byte)((x*7+y*13)&255);
                    pixels[row+x]=clear?new UnityEngine.Color32(0,0,0,0)
                        :new UnityEngine.Color32((byte)(v/3),v,(byte)(255-v),(byte)(x%23==0?128:255));
                }
            }
            texture.SetPixels32(pixels);texture.filterMode=UnityEngine.FilterMode.Point;
            texture.wrapMode=UnityEngine.TextureWrapMode.Clamp;texture.anisoLevel=0;texture.Apply(false,false);
            return texture;
        }
        private static UnityEngine.Sprite MakeSprite(UnityEngine.Texture2D texture,bool coarse,int frame)
        {
            int cellWidth=coarse?HeavyShieldArtLayout.SoldierCoarseCellWidth:HeavyShieldArtLayout.SoldierCellWidth;
            int cellHeight=coarse?HeavyShieldArtLayout.SoldierCoarseCellHeight:HeavyShieldArtLayout.SoldierCellHeight;
            int columns=HeavyShieldArtLayout.SoldierColumns;
            int rows=HeavyShieldArtLayout.SoldierRows;
            int column=frame%columns,row=frame/columns;
            float y=(rows-1-row)*cellHeight;
            var rect=new UnityEngine.Rect(column*cellWidth,y,cellWidth,cellHeight);
            var pivot=coarse?new UnityEngine.Vector2(HeavyShieldArtLayout.SoldierCoarsePivotX,HeavyShieldArtLayout.SoldierCoarsePivotY)
                :new UnityEngine.Vector2(HeavyShieldArtLayout.SoldierPivotX,HeavyShieldArtLayout.SoldierPivotY);
            float ppu=coarse?HeavyShieldArtLayout.SoldierCoarsePixelsPerUnit:HeavyShieldArtLayout.SoldierPixelsPerUnit;
            return UnityEngine.Sprite.Create(texture,rect,pivot,ppu,0u,UnityEngine.SpriteMeshType.FullRect);
        }
    }
    internal static class HeroArcherRuntime {internal static bool IsHero(Archer a)=>false;}
    internal static class MusketeerRuntime {internal static bool IsMusketeer(Archer a)=>false;}
    internal static class HeavyShieldIdentity
    {internal sealed class Session { internal bool KeyReady=true,Unknown=false,StageFault=false; internal int Land=0; internal long World; }
        internal static Session Current=new();
        internal static HeavyShieldIdentityPhase CurrentPhase=HeavyShieldIdentityPhase.Loaded;
        internal static HashSet<HeavyShieldCareerHandle> Careers=new();internal static Dictionary<Guid,HeavyShieldSavedCombatState> Saved=new();
        internal static HashSet<Guid> Unresolved=new();internal static Dictionary<IntPtr,long> Lives=new();
        internal static Dictionary<Guid,HashSet<HeavyShieldExitKind>> ExitProofs=new();internal static List<HeavyShieldExitKind> ConfirmedKinds=new();internal static bool EconomyUnknown;
        internal static long Generation=1;internal static bool TryGetCampaign(out HeavyShieldCampaignToken token)
        {token=new("campaign",(IntPtr)10,(IntPtr)20,Generation,CurrentPhase);return true;}
        internal static bool ThrowRepairReadback, ThrowCombatUpdate;
        internal static bool TryGetCombatState(in HeavyShieldCareerHandle h,out HeavyShieldSavedCombatState state)
        {if(ThrowRepairReadback)throw new Exception("controlled state readback fault");return Saved.TryGetValue(h.Receipt,out state)&&ValidateCareer(h);}
        // Identity's real commit is tested in heavy-shield-identity. This controlled dependency
        // lets this suite exercise Runtime/Repair ordering and gates, not native identity proof.
        internal static bool TryCompleteRepair(in HeavyShieldCareerHandle h,in HeavyShieldRepairCompletion c,HeavyShieldBlockPolicy policy)
        {
            if(!ValidateCareer(h)||!Saved.TryGetValue(h.Receipt,out var old)||old.Durability!=c.ExpectedDurability
                ||old.PendingBreak||old.RetirementUnknown||!policy.TryRepair(c.ExpectedDurability))return false;
            Saved[h.Receipt]=new(90,false,false);return true;
        }
        internal static int Exits,Proofs;internal static bool FailUpdate;internal static bool ValidateCareer(in HeavyShieldCareerHandle h)
            =>Careers.Contains(h)&&h.World==Managers.Inst.world.gameLayer.Pointer.ToInt64()&&Lives.TryGetValue(h.Root,out var life)&&life==h.Life;
        internal static bool ValidateCampaign(in HeavyShieldCampaignToken c)=>TryGetCampaign(out var current)
            &&c.Guid==current.Guid&&c.Global==current.Global&&c.Campaign==current.Campaign&&c.OwnerGeneration==current.OwnerGeneration
            &&c.Phase is HeavyShieldIdentityPhase.Allocated or HeavyShieldIdentityPhase.Staged or HeavyShieldIdentityPhase.Loaded;
        internal static bool TryGetSoldier(Archer carrier,out HeavyShieldCareerHandle h)
        {h=default;if(carrier==null)return false;foreach(var c in Careers)if(c.Root==carrier.gameObject.Pointer&&ValidateCareer(c)&&!Unresolved.Contains(c.Receipt)){h=c;return true;}return false;}
        internal static void ObservePoolFreshLife(UnityEngine.GameObject root,bool fresh){if(fresh)Lives[root.Pointer]=Lives.TryGetValue(root.Pointer,out var n)?n+1:1;}
        internal static void ObservePoolDespawn(UnityEngine.GameObject root,float delay)
        {if(root==null||delay>0)return;foreach(var c in Careers)if(c.Root==root.Pointer&&ValidateCareer(c)&&!Unresolved.Contains(c.Receipt)){Unresolved.Add(c.Receipt);EconomyUnknown=true;return;}}
        internal static bool UpdateCombatState(in HeavyShieldCareerHandle h,in HeavyShieldSavedCombatState s){if(ThrowCombatUpdate)throw new Exception("controlled combat persistence fault");if(FailUpdate||!ValidateCareer(h)||Unresolved.Contains(h.Receipt))return false;Saved[h.Receipt]=s;return true;}
        internal static bool ObserveNativeExitProof(in HeavyShieldCareerHandle h,HeavyShieldExitKind k)
        {if(!ValidateCareer(h)||Unresolved.Contains(h.Receipt))return false;if(!ExitProofs.TryGetValue(h.Receipt,out var proof))ExitProofs[h.Receipt]=proof=new();proof.Add(k);Proofs++;return true;}
        internal static bool ConfirmExit(in HeavyShieldCareerHandle h,HeavyShieldExitKind k,Character successor)
        {if(!ValidateCareer(h)||Unresolved.Contains(h.Receipt)||!ExitProofs.TryGetValue(h.Receipt,out var proof)||!proof.Contains(k)
            ||(k==HeavyShieldExitKind.DemotedToPeasant&&(successor==null||successor.GetComponent<Peasant>()==null))
            ||(k==HeavyShieldExitKind.Dead&&successor!=null)||!Careers.Remove(h))return false;Exits++;ConfirmedKinds.Add(k);return true;} }
}

// Unexercised integration boundary APIs, so the real root Pool callbacks can be linked directly.
public class IslandSaveData {public static bool isSavingGame; public class ObjectData{}}
public class PrefsSaveData {} public class GlobalSaveData {} public class CampaignSaveData {}
namespace KingdomEnhancedMod
{
    internal static class HeavyShieldShopShell
    {
        internal static bool SiteEnabled; internal static HeavyShieldRepairSite Site;
        internal static bool TryGetRepairSite(out HeavyShieldRepairSite site){site=Site;return SiteEnabled;}
        internal static void Tick(bool e){} internal static void CancelPendingTransactionsBeforeNativeSave(){}
    }
    internal static class HeavyShieldPersistence
    {
        internal static bool SerializationInProgress; internal static Action PrepareFinalizerObserver;
        internal class SaveCapture{} internal class LoadCapture{} internal class CreateCapture{} internal class GenerationCapture{} internal class PrepareCapture{}
        internal static void TickBinding(){}internal static SaveCapture BeginNativeIslandSave(int a,int b,int c)=>null;
        internal static void ObserveNativeId(SaveCapture c,Persistent p,string id){}internal static void ObserveNativeIslandCaptured(SaveCapture c,IslandSaveData i){}
        internal static void EndNativeIslandSave(SaveCapture c,bool n){}internal static LoadCapture BeginNativeIslandLoad(IslandSaveData i)=>null;
        internal static void ObserveNativeLoadRow(LoadCapture c,IslandSaveData.ObjectData row,Persistent p){}
        internal static CreateCapture BeginNativeLoadRow(LoadCapture c,IslandSaveData.ObjectData row)=>null;
        internal static void EndNativeLoadRow(CreateCapture c){}internal static void EndNativeIslandLoad(LoadCapture c,bool s){}
        internal static void PrepareNativePrefs(PrefsSaveData p){}internal static void BeforeCampaignMutation(GlobalSaveData g){}
        internal static PrepareCapture BeginNativePrefsPrepare(PrefsSaveData p)=>null;
        internal static void EndNativePrefsPrepare(PrepareCapture c,bool n){SerializationInProgress=false;PrepareFinalizerObserver?.Invoke();}
        internal static void AfterCampaignCreated(GlobalSaveData g,CampaignSaveData c){}internal static GenerationCapture BeginNativeGeneration(CampaignSaveData c)=>null;
        internal static void EndNativeGeneration(GenerationCapture c,CampaignSaveData s,bool n){}
    }
}
#if ANDROID
namespace KingdomEnhancedMod
{
    /// <summary>Host stand-in only: the device build links android/AndroidTexturePixels.cs.</summary>
    internal static class AndroidTexturePixels
    {
        internal static int ReadCalls;
        internal static UnityEngine.Color32[] ReadOwnedPng(UnityEngine.Texture2D texture, int width, int height)
        {
            ReadCalls++;
            if (texture == null) throw new InvalidOperationException("texture required");
            return texture.ReadOwnedPixels();
        }
    }
}
#endif
