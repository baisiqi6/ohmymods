using System;
using System.Collections.Generic;
namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class)] public sealed class HarmonyPatch:Attribute { public HarmonyPatch(Type t,string n,Type[] p){} }
    [AttributeUsage(AttributeTargets.Method)] public sealed class HarmonyPrefix:Attribute{}
    [AttributeUsage(AttributeTargets.Method)] public sealed class HarmonyPostfix:Attribute{}
    [AttributeUsage(AttributeTargets.Method)] public sealed class HarmonyPriority:Attribute{public HarmonyPriority(int priority){}}
    public static class Priority { public const int First=800; }
}
namespace UnityEngine
{
    public class Object { private static long next; public IntPtr Pointer=(IntPtr)(++next); }
    public class GameObject:Object
    {
        private static int nextId; public int Id=++nextId; public bool activeInHierarchy=true; public bool ThrowOnRead;
        private readonly Dictionary<Type,Component> components=new();
        public int GetInstanceID()=>Id;
        public T Add<T>(T value) where T:Component {value.gameObject=this;components[typeof(T)]=value;return value;}
        public T GetComponent<T>() where T:Component {if(ThrowOnRead)throw new Exception("unknown native component");return components.TryGetValue(typeof(T),out var c)?(T)c:null;}
    }
    public class Component:Object {public GameObject gameObject;}
    public static class Time {public static float unscaledTime=100;}
}
public class GuardSlot:UnityEngine.Component {public Archer archer;}
public class Knight:UnityEngine.Component
{
    public readonly HashSet<Archer> Followers=new();
    public Embarkee _embarkee;
}
public class Embarkable:UnityEngine.Component {}
public class Embarkee:UnityEngine.Component
{
    public bool IsEmbarked;
    public Embarkable EmbarkableTarget;
}
public class Character:UnityEngine.Component { public bool isStationary; }
public class Archer:UnityEngine.Component
{
    public bool Purchased,inGuardSlot,ThrowOnPurchase;
    public GuardSlot _guardSlot;
    public Knight _knight;
    public Embarkee _embarkee;
    public Character _character;
    public int ExitCount;
    public int RemoveFromKnightCalls;
    public Action NativeExit;
    public Action NativeUnlink;
    public bool IsAvailableForJob(UnityEngine.GameObject job)=>true;
    public void AssignJob(UnityEngine.GameObject job){}
    public void SetGuardSlot(GuardSlot slot){}
    public void ExitGuardSlot(){ExitCount++;if(NativeExit!=null){NativeExit();return;}if(_guardSlot!=null)_guardSlot.archer=null;_guardSlot=null;inGuardSlot=false;}
    public void RemoveFromKnight(bool swap)
    {
        RemoveFromKnightCalls++;
        NativeUnlink?.Invoke();
        _knight?.Followers.Remove(this);
        _knight=null;
    }
}
namespace KingdomEnhancedMod
{
#if IL2CPP
    internal static class Il2CppFastRead
    {
        internal static bool IsLive(UnityEngine.Object value)=>value!=null;
        internal static int ComponentGameObjectInstanceId(UnityEngine.Component component)=>component.gameObject.GetInstanceID();
        internal static IntPtr ComponentGameObjectObjectPtr(UnityEngine.Component component)=>component.gameObject.Pointer;
        internal static bool ArcherInGuardSlot(Archer archer)=>archer.inGuardSlot;
        internal static bool EmbarkeeIsEmbarked(Embarkee embarkee)=>embarkee.IsEmbarked;
        internal static bool CharacterStationary(Character character)=>character.isStationary;
        internal static float UnscaledTimeNow()=>UnityEngine.Time.unscaledTime;
    }
#endif
    internal static class HeroArcherRuntime {internal static bool Enabled=true;}
    internal static class HeroRecruitment {internal static bool IsPurchased(Archer a){if(a.ThrowOnPurchase)throw new Exception();return a.Purchased&&a.gameObject.activeInHierarchy;}}
    internal class KingdomEnhancedPlugin {internal static KingdomEnhancedPlugin Instance=new();internal Log LogSource=new();}
    internal class Log {internal void LogWarning(string message){}}
}
