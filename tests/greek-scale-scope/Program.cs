using System.Collections;
using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;
using Scope=KingdomEnhancedMod.GreekScaleScope;

static class Program
{
 static int passed,failed;
 static void Eq(float expected,float actual,string label="scale"){if(expected!=actual)throw new Exception($"{label}: {actual}, expected {expected}");}
 static void True(bool value,string label){if(!value)throw new Exception(label);}
 static void Vector(Vector3 expected,Vector3 actual){for(int a=0;a<3;a++)Eq(expected[a],actual[a],"axis "+a);}
 static int RegistryCount()=>((IDictionary)typeof(Scope).GetField("Requests",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null)).Count;
 static Transform Plain(Vector3 scale){var t=new GameObject("coin").transform;t.localScale=scale;return t;}
 static void Test(string label,Action test)
 {
  ((IDictionary)typeof(Scope).GetField("Requests",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null)).Clear();
  BiomeHolder.Inst=new();ModConfig.Enabled=new();ModConfig.Enabled.Value=true;NetworkBigBoss.HasWorldAuth=true;Time.frameCount+=500;Scope.Tick();
  try{test();passed++;Console.WriteLine("PASS "+label);}catch(Exception e){failed++;Console.WriteLine("FAIL "+label+": "+e.Message);}
 }
 static Mover New(float y=.8f,string name="actor",float x=-1,float z=1.4f)
 {var go=new GameObject(name);go.transform.localScale=new(x,y,z);return go.AddComponent<Mover>();}
 static void Retry(){Time.frameCount+=30;Scope.Tick();}
 static void World(int index){BiomeHolder.Inst=new(){BiomeIndex=index};Scope.Tick();}
 static void Hook(Type type,string method,params object[] args)=>type.GetMethod(method,BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);
 static void Y(Mover m,float desired){Scope.ApplyY(m.transform,desired);Scope.Register(m,desired);}
 static void EnableSummon(Mover mover,bool cacheMover=true)
 {
  var leader=mover.gameObject.AddComponent<WarriorGhostLeader>();
  if(cacheMover)leader._mover=mover;
  Hook(typeof(PatchRoles_EgyptSummonScale),"OnEnable_Postfix",leader);
 }
 static void Main()
 {
  Test("Greek y only preserves facing and z",()=>{var m=New();Y(m,1.2f);Eq(1.2f,m.transform.localScale.y);Eq(-1,m.transform.localScale.x);Eq(1.4f,m.transform.localScale.z);});
  Test("foreign Ninja never touched",()=>{World(1);var m=New(.8f,"Ninja");var n=m.gameObject.AddComponent<Ninja>();int writes=m.transform.Writes;Hook(typeof(NinjaStyleScale_Patch),"OnStyleSwap_Postfix",n,0);Scope.Maintain(m);Eq(.8f,m.transform.localScale.y);Eq(writes,m.transform.Writes);True(!Scope.TryGet(m,out _),"foreign registry inactive");});
  Test("foreign imported Ninja scales in Greek",()=>{var m=New(.8f,"Ninja_shogun");var n=m.gameObject.AddComponent<Ninja>();Hook(typeof(NinjaStyleScale_Patch),"OnStyleSwap_Postfix",n,0);Eq(1.1f,m.transform.localScale.y);});
  Test("Greek to foreign restores nonunit baseline",()=>{var m=New();Y(m,1.2f);World(1);Eq(.8f,m.transform.localScale.y);Scope.Maintain(m);Eq(.8f,m.transform.localScale.y);});
  Test("Greek foreign Greek desired survives",()=>{var m=New();Y(m,1.2f);World(1);World(3);Eq(1.2f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("disabled enabled restores and reapplies",()=>{var m=New(1.4f);Y(m,1.2f);ModConfig.Enabled.Value=false;Scope.Tick();Eq(1.4f,m.transform.localScale.y);ModConfig.Enabled.Value=true;Scope.Tick();Eq(1.2f,m.transform.localScale.y);});
  Test("spawn while disabled queues desired",()=>{ModConfig.Enabled.Value=false;var m=New();Y(m,1.2f);Eq(.8f,m.transform.localScale.y);ModConfig.Enabled.Value=true;Scope.Tick();Scope.Maintain(m);Eq(1.2f,m.transform.localScale.y);});
  Test("foreign first request retained for Greek",()=>{World(1);var m=New();Y(m,1.2f);Eq(.8f,m.transform.localScale.y);World(3);Eq(1.2f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("unknown first request defers",()=>{BiomeHolder.Inst=null;Scope.Tick();var m=New();Y(m,1.2f);Eq(.8f,m.transform.localScale.y);World(3);Eq(1.2f,m.transform.localScale.y);});
  Test("negative biome unknown defers",()=>{World(-1);var m=New();Y(m,1.2f);Eq(.8f,m.transform.localScale.y);World(3);Eq(1.2f,m.transform.localScale.y);});
  Test("unknown retains owned baseline and target",()=>{var m=New();Y(m,1.2f);BiomeHolder.Inst=null;Scope.Tick();Scope.Maintain(m);Eq(1.2f,m.transform.localScale.y);Scope.ApplyY(m.transform,1.3f);Eq(1.2f,m.transform.localScale.y);World(3);Eq(1.3f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("unknown then foreign restores",()=>{var m=New();Y(m,1.2f);BiomeHolder.Inst=null;Scope.Tick();World(1);Eq(.8f,m.transform.localScale.y);});
  Test("unknown native write survives foreign exit",()=>{var m=New();Y(m,1.2f);BiomeHolder.Inst=null;Scope.Tick();m.transform.localScale=new(-1,1.4f,1.4f);Scope.Maintain(m);Eq(1.4f,m.transform.localScale.y);World(1);Eq(1.4f,m.transform.localScale.y);});
  Test("paused Mover restores without native setter",()=>{var m=New();Y(m,1.2f);BiomeHolder.Inst.BiomeIndex=1;Scope.Maintain(m);Eq(.8f,m.transform.localScale.y);});
  Test("Mover skips foreign idle and loading reads while honoring same-frame transitions",()=>{
   World(1);
   var m=New();var target=m.transform;
   Scope.Register(m,1.2f);
   int reads=target.Reads, identities=m.IdCalls;
   Scope.Maintain(m);
   Eq(reads,target.Reads,"foreign unowned scale reads");Eq(identities,m.IdCalls,"foreign unowned identity reads");
   BiomeHolder.Inst.BiomeIndex=BiomeHolder.GreeceBiomeIndex;
   Scope.Maintain(m);Vector(new(-1,1.2f,1.4f),target.localScale);
   reads=target.Reads;identities=m.IdCalls;
   BiomeHolder.Inst=null;
   Scope.Maintain(m);
   Eq(reads,target.Reads,"loading owned scale reads");Eq(identities,m.IdCalls,"loading owned identity reads");
   BiomeHolder.Inst=new(){BiomeIndex=1};
   Scope.Maintain(m);Vector(new(-1,.8f,1.4f),target.localScale);
  });
  Test("paused disabled Mover restores",()=>{var m=New();Y(m,1.2f);ModConfig.Enabled.Value=false;Scope.Maintain(m);Eq(.8f,m.transform.localScale.y);});
  Test("native active Mover reset does not replace original baseline",()=>{var m=New();Y(m,1.2f);m.transform.localScale=new(1,1,1);Scope.Maintain(m);Eq(1.2f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);Eq(1,m.transform.localScale.x);});
  Test("external y survives restoration",()=>{var m=New();Y(m,1.2f);m.transform.localScale=new(-1,1.4f,2);Scope.Restore(m.transform);Eq(1.4f,m.transform.localScale.y);Eq(2,m.transform.localScale.z);});
  Test("late drift reuses the inspected root and preserves embark transitions",()=>{
   var m=New();var t=m.transform;var go=m.gameObject;Y(m,1.2f);
   t.localScale=new(-1,1,2);t.GameObjectReads=0;
   Scope.MaintainRegisteredY();Vector(new(-1,1.2f,2),t.localScale);
   Eq(1,t.GameObjectReads,"read the target's owner once");
   var embarkee=go.AddComponent<Embarkee>();embarkee.IsTargetingEmbarkable=true;
   t.localScale=new(-1,1,2);Scope.MaintainRegisteredY();Eq(1,t.localScale.y);
   embarkee.IsTargetingEmbarkable=false;
   Scope.MaintainRegisteredY();Vector(new(-1,1.2f,2),t.localScale);
  });
  Test("late maintenance skips paused scale reads and resumes repairs",()=>{
   var m=New();var target=m.transform;Y(m,1.2f);
   Scope.MaintainRegisteredY();
   Time.timeScale=0f;
   Scope.TestTimeScale=()=>Time.timeScale;
   try {
    target.localScale=new(-1,1,2);
    int reads=target.Reads;
    Scope.MaintainRegisteredY();
    Eq(reads,target.Reads,"no paused native scale reads");
    ModConfig.Enabled.Value=false;Scope.Tick();
    Eq(1f,target.localScale.y,"config change relinquishes external Y while paused");
    ModConfig.Enabled.Value=true;Scope.Tick();
    target.localScale=new(-1,1,2);
   }
   finally { Scope.TestTimeScale=null;Time.timeScale=1f; }
   Scope.MaintainRegisteredY();Vector(new(-1,1.2f,2),target.localScale);
  });
  Test("steady animator drift does not call the interop Vector3 indexer",()=>{
   var m=New();var target=m.transform;Y(m,1.2f);
   Vector3.IndexerCalls=0;
   for(int frame=0;frame<20;frame++){
    target.localScale=new(frame%2==0?-1:1,1,2);
    Scope.MaintainRegisteredY();
    Eq(1.2f,target.localScale.y);
    Eq(frame%2==0?-1:1,target.localScale.x);
    Eq(2,target.localScale.z);
   }
   Eq(0,Vector3.IndexerCalls,"interop indexer calls");
   World(1);Eq(.8f,target.localScale.y,"first native baseline");
  });
  Test("external changed native baseline captured on reentry",()=>{var m=New();Y(m,1.2f);World(1);m.transform.localScale=new(-1,1.4f,2);World(3);World(1);Eq(1.4f,m.transform.localScale.y);});
  Test("ApplyY does not compound or recapture custom scale",()=>{var m=New();for(int i=0;i<100;i++)Y(m,1.2f);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("style swap original retained and fisher exactly one",()=>{var m=New();var n=m.gameObject.AddComponent<Ninja>();Hook(typeof(NinjaStyleScale_Patch),"OnStyleSwap_Postfix",n,0);Hook(typeof(NinjaStyleScale_Patch),"OnStyleSwap_Postfix",n,1);Scope.Maintain(m);Eq(1,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("client style sync applies without authority",()=>{NetworkBigBoss.HasWorldAuth=false;var m=New();var n=m.gameObject.AddComponent<Ninja>();n._animator.Fisher=false;Hook(typeof(NinjaStyleScale_Patch),"SetAnimation_Postfix",n,Ninja.APIsFisher);Eq(1.1f,m.transform.localScale.y);});
  Test("explicit Restore releases pending desired",()=>{var m=New();Y(m,1.2f);Scope.Restore(m.transform);World(1);World(3);Scope.Maintain(m);Eq(.8f,m.transform.localScale.y);True(!Scope.TryGet(m,out _),"released registry");});
  Test("Unregister only releases Mover binding",()=>{var m=New();Y(m,1.2f);Scope.ApplyY(m.transform,1);Scope.Unregister(m);Eq(1,m.transform.localScale.y);True(!Scope.TryGet(m,out _),"unbound");World(1);Eq(.8f,m.transform.localScale.y);World(3);Eq(1,m.transform.localScale.y);});
  Test("Worker historical immediate and registry sequence",()=>{var m=New();Scope.ApplyY(m.transform,1.175f);Scope.Register(m,1.2f);Eq(1.175f,m.transform.localScale.y);Scope.Maintain(m);Eq(1.2f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("instance ID reuse cannot inherit old registry",()=>{var old=New();Y(old,1.2f);var m=New(1.4f);m.gameObject.Id=old.gameObject.Id;m.transform.Id=old.transform.Id;m.Id=old.Id;Scope.Maintain(m);Eq(1.4f,m.transform.localScale.y);True(!Scope.TryGet(m,out _),"new pointer differs");});
  Test("pointer reuse cannot inherit old registry",()=>{var old=New();Y(old,1.2f);var m=New(1.4f);m.Pointer=old.Pointer;m.transform.Pointer=old.transform.Pointer;m.gameObject.Pointer=old.gameObject.Pointer;Scope.Maintain(m);Eq(1.4f,m.transform.localScale.y);True(!Scope.TryGet(m,out _),"new IDs differ");});
  Test("replacement Mover on same object cannot inherit registration",()=>{var old=New();Y(old,1.2f);var m=old.gameObject.AddComponent<Mover>();True(!Scope.TryGet(m,out _),"Mover identity differs");});
  Test("destroyed identity prunes without touching replacement",()=>{var m=New();Y(m,1.2f);m.transform.Pointer=IntPtr.Zero;Time.frameCount+=500;Scope.Tick();True(((IDictionary)typeof(Scope).GetField("Requests",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null)).Count==0,"pruned");});
  Test("shared asset never written or registered",()=>{var m=New();m.gameObject.scene=new(){valid=false};int writes=m.transform.Writes;Y(m,1.2f);Scope.ApplyScale(m.transform,new(2,2,2));Eq(writes,m.transform.Writes);True(!Scope.TryGet(m,out _),"asset not registered");});
  Test("runtime inactive prefab eligible and native clone baseline returned",()=>{var m=New();Y(m,1.2f);var native=Scope.NativeScale(m.transform);Eq(.8f,native.y);Eq(-1,native.x);Eq(1.4f,native.z);});
  Test("NativeScale external axes remain current",()=>{var m=New();Y(m,1.2f);m.transform.localScale=new(2,1.2f,3);var n=Scope.NativeScale(m.transform);Eq(2,n.x);Eq(.8f,n.y);Eq(3,n.z);});
  Test("NativeScale external y remains current",()=>{var m=New();Y(m,1.2f);m.transform.localScale=new(2,1.4f,3);Eq(1.4f,Scope.NativeScale(m.transform).y);});
  Test("vector axes ownership restores individually",()=>{var m=New();Scope.ApplyScale(m.transform,new(2,3,4));m.transform.localScale=new(2,5,4);World(1);Eq(-1,m.transform.localScale.x);Eq(5,m.transform.localScale.y);Eq(1.4f,m.transform.localScale.z);});
  Test("vector foreign target never written",()=>{World(1);var m=New();int writes=m.transform.Writes;Scope.ApplyScale(m.transform,new(2,3,4));Eq(writes,m.transform.Writes);});
  Test("stable Tick does not write or reassert nonactor transforms",()=>{var m=New();Scope.ApplyScale(m.transform,new(2,3,4));Scope.Tick();m.transform.localScale=new(2,9,4);int writes=m.transform.Writes;for(int i=0;i<600;i++){Time.frameCount++;Scope.Tick();}Eq(writes,m.transform.Writes);Eq(9,m.transform.localScale.y);});
  Test("Banker nonGreek .8 preserved Greek 1.075 restored",()=>{World(1);var m=New();var b=m.gameObject.AddComponent<Banker>();Hook(typeof(GreeceBankerScale_Patch),"OnEnable_Postfix",b);Eq(.8f,m.transform.localScale.y);World(3);Eq(1.075f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("Dog Greek target and foreign native",()=>{var m=New();var dog=m.gameObject.AddComponent<Dog>();Hook(typeof(DogScale_Patch),"OnEnable_Postfix",dog);Eq(1.3f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  foreach(var pair in new[]{(Hermit.HermitType.Baker,1.15f),(Hermit.HermitType.Horn,1.15f),(Hermit.HermitType.Horse,1.10f),(Hermit.HermitType.Ballista,1.20f),(Hermit.HermitType.Knight,1.05f),(Hermit.HermitType.Fire,1.25f)})
   Test("Hermit target preserved "+pair.Item1,()=>{var m=New(1.4f);var h=m.gameObject.AddComponent<Hermit>();h.Type=pair.Item1;Hook(typeof(HermitScale_Patch),"OnEnable_Postfix",h);Eq(pair.Item2,m.transform.localScale.y);World(1);Eq(1.4f,m.transform.localScale.y);});
  Test("identity read fault retains ownership for retry",()=>{var m=New();Y(m,1.2f);m.transform.Invalid=true;World(1);m.transform.Invalid=false;Retry();Eq(.8f,m.transform.localScale.y);});
  Test("scale read fault on scope exit retries",()=>{var m=New();Y(m,1.2f);m.transform.FailReads=1;World(1);Eq(1.2f,m.transform.localScale.y);Retry();Eq(.8f,m.transform.localScale.y);});
  Test("apply setter failure preserves original on retry",()=>{var m=New();m.transform.FailWrite=true;Y(m,1.2f);Eq(.8f,m.transform.localScale.y);Retry();Eq(1.2f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("restore setter failure retains ownership on retry",()=>{var m=New();Y(m,1.2f);m.transform.FailWrite=true;World(1);Eq(1.2f,m.transform.localScale.y);Retry();Eq(.8f,m.transform.localScale.y);});
  Test("explicit Restore setter failure retries cancellation",()=>{var m=New();Y(m,1.2f);m.transform.FailWrite=true;Scope.Restore(m.transform);Eq(1.2f,m.transform.localScale.y);Retry();Eq(.8f,m.transform.localScale.y);World(1);World(3);Eq(.8f,m.transform.localScale.y);});
  Test("apply setter commits then throws keeps baseline",()=>{var m=New();m.transform.FailWrite=true;m.transform.CommitBeforeFailure=true;Y(m,1.2f);Eq(1.2f,m.transform.localScale.y);Retry();World(1);Eq(.8f,m.transform.localScale.y);});
  Test("uncertain apply followed by read fault retains original",()=>{var m=New();m.transform.FailWrite=true;m.transform.CommitBeforeFailure=true;Y(m,1.2f);m.transform.FailReads=1;Retry();Retry();World(1);Eq(.8f,m.transform.localScale.y);});
  Test("uncertain restore commits then throws preserves future reentry",()=>{var m=New();Y(m,1.2f);m.transform.FailWrite=true;m.transform.CommitBeforeFailure=true;World(1);Eq(.8f,m.transform.localScale.y);Retry();World(3);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("NativeScale resolves uncertain committed write",()=>{var m=New();m.transform.FailWrite=true;m.transform.CommitBeforeFailure=true;Y(m,1.2f);Eq(.8f,Scope.NativeScale(m.transform).y);});
  Test("null config scope is unknown and nonthrowing",()=>{var m=New();Y(m,1.2f);ModConfig.Enabled=null;Retry();Scope.Maintain(m);Eq(1.2f,m.transform.localScale.y);ModConfig.Enabled=new(){Value=false};Retry();Eq(.8f,m.transform.localScale.y);});
  Test("biome read fault defers without ownership loss",()=>{var m=New();Y(m,1.2f);BiomeHolder.Inst.FailRead=true;Retry();Scope.Maintain(m);Eq(1.2f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("uncertain cancel during unknown retains pending restoration",()=>{var m=New();m.transform.FailWrite=true;m.transform.CommitBeforeFailure=true;Y(m,1.2f);m.transform.FailReads=1;Scope.Restore(m.transform);BiomeHolder.Inst=null;Retry();World(1);Eq(.8f,m.transform.localScale.y);World(3);Eq(.8f,m.transform.localScale.y);});
  Test("NativeScale identity fault does not bake custom scale",()=>{var m=New();Y(m,1.2f);m.transform.Invalid=true;bool threw=false;try{Scope.NativeScale(m.transform);}catch(InvalidOperationException){threw=true;}True(threw,"deferred rather than custom baseline");m.transform.Invalid=false;Eq(.8f,Scope.NativeScale(m.transform).y);});
  Test("healthy ownership transaction is a value type",()=>{True(typeof(Scope).GetNestedType("PendingWrite",BindingFlags.NonPublic).IsValueType,"no per-Mover transaction allocation");});
  Test("uncertain applied y survives facing change before readback",()=>{var m=New();m.transform.FailWrite=true;m.transform.CommitBeforeFailure=true;Y(m,1.2f);m.transform.localScale=new(1,1.2f,2);var baseline=Scope.NativeScale(m.transform);Eq(.8f,baseline.y);Eq(1,baseline.x);Eq(2,baseline.z);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("explicit coin native baseline replaces inherited custom parent scale",()=>{var m=New(2);Scope.ApplyScale(m.transform,new(1,1,1),new(1,1,1));World(1);Eq(1,m.transform.localScale.y);});
  Test("explicit baseline never writes untouched foreign coin",()=>{World(1);var m=New(2);int writes=m.transform.Writes;Scope.ApplyScale(m.transform,new(1,1,1),new(1,1,1));Eq(writes,m.transform.Writes);Eq(2,m.transform.localScale.y);});
  Test("explicit baseline survives unknown until first Greek write",()=>{World(-1);var m=New(2);Scope.ApplyScale(m.transform,new(1,1,1),new(.8f,.8f,.8f));Eq(2,m.transform.localScale.y);World(3);Eq(1,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("explicit repeated baseline does not replace owned original",()=>{var m=New(2);Scope.ApplyScale(m.transform,new(1,1,1),new(.8f,.8f,.8f));Scope.ApplyScale(m.transform,new(1,1,1),new(1.4f,1.4f,1.4f));World(1);Eq(.8f,m.transform.localScale.y);});
  Test("explicit baseline remains available for neutral copy",()=>{var m=New(2);Scope.ApplyScale(m.transform,new(1,1,1),new(.8f,.8f,.8f));Eq(.8f,Scope.NativeScale(m.transform).y);});
  Test("explicit baseline respects external surviving axes",()=>{var m=New(2);Scope.ApplyScale(m.transform,new(1,1,1),new(.8f,.8f,.8f));m.transform.localScale=new(1,3,1);World(1);Eq(3,m.transform.localScale.y);Eq(.8f,m.transform.localScale.x);});
  Test("ordinary request resets pending explicit baseline selection",()=>{World(1);var m=New(2);Scope.ApplyScale(m.transform,new(1,1,1),new(.8f,.8f,.8f));Scope.ApplyScale(m.transform,new(1,1,1));World(3);World(1);Eq(2,m.transform.localScale.y);});
  Test("indirect parent scaling during unknown restored in foreign",()=>{World(-1);var m=New(2);int writes=m.transform.Writes;Scope.ApplyInheritedScale(m.transform,new(1,1,1),new(1,1,1));Eq(writes,m.transform.Writes);Eq(2,m.transform.localScale.y);World(1);Eq(1,m.transform.localScale.y);});
  Test("indirect scale restores nonunit native baseline",()=>{var m=New(2.8f);Scope.ApplyInheritedScale(m.transform,new(1,1,1),new(.8f,1.4f,1.3f));Eq(1,m.transform.localScale.y);World(1);Eq(1.4f,m.transform.localScale.y);Eq(.8f,m.transform.localScale.x);Eq(1.3f,m.transform.localScale.z);});
  Test("indirect repeated ownership preserves first original",()=>{var m=New(2);Scope.ApplyInheritedScale(m.transform,new(1,1,1),new(.8f,.8f,.8f));Scope.ApplyInheritedScale(m.transform,new(1,1,1),new(1.4f,1.4f,1.4f));World(1);Eq(.8f,m.transform.localScale.y);});
  Test("all-world scope follows switch not biome or loading",()=>{World(1);var m=New();Scope.ApplyScaleAllWorlds(m.transform,new(2,2,1.5f));Eq(2,m.transform.localScale.x);Eq(2,m.transform.localScale.y);Eq(1.5f,m.transform.localScale.z);BiomeHolder.Inst=null;Scope.Tick();Eq(2,m.transform.localScale.x);ModConfig.Enabled.Value=false;Scope.Tick();Eq(-1,m.transform.localScale.x);Eq(.8f,m.transform.localScale.y);Eq(1.4f,m.transform.localScale.z);ModConfig.Enabled.Value=true;Scope.Tick();Eq(2,m.transform.localScale.x);World(3);Eq(2,m.transform.localScale.x);});
  Test("all-world XY owns x and y but never z",()=>{var m=New();Scope.ApplyScaleXyAllWorlds(m.transform,new(2,3,9));Eq(2,m.transform.localScale.x);Eq(3,m.transform.localScale.y);Eq(1.4f,m.transform.localScale.z);m.transform.localScale=new(2,3,5);World(1);Eq(2,m.transform.localScale.x);Eq(3,m.transform.localScale.y);Eq(5,m.transform.localScale.z);ModConfig.Enabled.Value=false;Scope.Tick();Eq(-1,m.transform.localScale.x);Eq(.8f,m.transform.localScale.y);Eq(5,m.transform.localScale.z);});
  Test("greek request rejects all-world rescope",()=>{var m=New();Scope.ApplyScale(m.transform,new(2,2,1));int writes=m.transform.Writes;Scope.ApplyScaleAllWorlds(m.transform,new(3,3,3));Eq(writes,m.transform.Writes);Eq(2,m.transform.localScale.x);Scope.ApplyY(m.transform,1.1f);Eq(1.1f,m.transform.localScale.y);True(!Scope.TryGet(m,out _),"no mover binding without Register");ModConfig.Enabled.Value=false;Scope.Tick();Eq(-1,m.transform.localScale.x);Eq(.8f,m.transform.localScale.y);Eq(1.4f,m.transform.localScale.z);});
  Test("all-world request rejects actor rescope",()=>{World(1);var m=New();Scope.ApplyScaleAllWorlds(m.transform,new(2,2,1));Scope.ApplyScale(m.transform,new(3,3,3));Eq(2,m.transform.localScale.x);Scope.Register(m,1.1f);Eq(2,m.transform.localScale.y);True(!Scope.TryGet(m,out _),"unpolluted mover registry");ModConfig.Enabled.Value=false;Scope.Tick();Eq(-1,m.transform.localScale.x);Eq(.8f,m.transform.localScale.y);});
  Test("all-world null config is unknown and replays when enabled",()=>{World(1);ModConfig.Enabled=null;Scope.Tick();var m=New();int writes=m.transform.Writes;Scope.ApplyScaleAllWorlds(m.transform,new(2,2,1));Eq(writes,m.transform.Writes);Scope.Tick();Eq(writes,m.transform.Writes);ModConfig.Enabled=new(){Value=true};Scope.Tick();Eq(2,m.transform.localScale.x);Eq(2,m.transform.localScale.y);});
  Test("one-shot setter failure retries then releases registry",()=>{var t=Plain(new(2,2,1));t.FailWrite=true;Scope.ApplyOneShotAllWorlds(t,new(1,1,1),new(1,1,1));Vector(new(2,2,1),t.localScale);Eq(1,RegistryCount(),"pending retained");Retry();Vector(new(1,1,1),t.localScale);Eq(0,RegistryCount(),"released after correction");});
  Test("one-shot committed setter throw finalizes without rewrite",()=>{var t=Plain(new(2,2,1));int writes=t.Writes;t.FailWrite=true;t.CommitBeforeFailure=true;Scope.ApplyOneShotAllWorlds(t,new(1,1,1),new(1,1,1));Vector(new(1,1,1),t.localScale);Eq(writes+1,t.Writes,"one committed write");Eq(1,RegistryCount(),"pending until observed");Retry();Eq(writes+1,t.Writes,"no retry write");Eq(0,RegistryCount(),"released");});
  Test("one-shot read fault defers pending transaction",()=>{var t=Plain(new(2,2,1));t.FailWrite=true;t.CommitBeforeFailure=true;Scope.ApplyOneShotAllWorlds(t,new(1,1,1),new(1,1,1));t.FailReads=1;int writes=t.Writes;Retry();Eq(writes,t.Writes,"no write during read fault");Eq(1,RegistryCount(),"pending kept");Retry();Eq(writes,t.Writes,"committed write not repeated");Eq(0,RegistryCount(),"released after readable retry");});
  Test("one-shot pending external write is never replayed",()=>{var t=Plain(new(2,2,1));t.FailWrite=true;Scope.ApplyOneShotAllWorlds(t,new(1,1,1),new(1,1,1));t.localScale=new(1.7f,1.8f,1.9f);int writes=t.Writes;Retry();Vector(new(1.7f,1.8f,1.9f),t.localScale);Eq(writes,t.Writes,"no blind retry");Eq(0,RegistryCount(),"abandoned");});
  Test("one-shot unknown proof applies once when enabled",()=>{ModConfig.Enabled=null;Scope.Tick();var t=Plain(new(2,2,1));Scope.ApplyOneShotAllWorlds(t,new(1,1,1),new(1,1,1));Vector(new(2,2,1),t.localScale);Eq(1,RegistryCount(),"proof retained while unknown");Scope.Tick();Eq(1,RegistryCount());ModConfig.Enabled=new(){Value=true};Scope.Tick();Vector(new(1,1,1),t.localScale);Eq(0,RegistryCount(),"released after apply");ModConfig.Enabled=new(){Value=false};Scope.Tick();Vector(new(1,1,1),t.localScale);});
  Test("one-shot deferred identity schedules retry",()=>{var t=Plain(new(2,2,1));t.FailIdAtCall=2;Scope.ApplyOneShotAllWorlds(t,new(1,1,1),new(1,1,1));Eq(1,RegistryCount(),"deferred proof kept");for(int i=0;i<20;i++)Retry();Vector(new(1,1,1),t.localScale);Eq(0,RegistryCount(),"released after identity recovers");});
  Test("one-shot unknown proof never overwrites an external write",()=>{ModConfig.Enabled=null;Scope.Tick();var t=Plain(new(2,2,1));Scope.ApplyOneShotAllWorlds(t,new(1,1,1),new(1,1,1));t.localScale=new(1.7f,1.8f,1.9f);ModConfig.Enabled=new(){Value=true};Scope.Tick();Vector(new(1.7f,1.8f,1.9f),t.localScale);Eq(0,RegistryCount(),"abandoned external axes");});
  Test("fresh one-shot proof replaces pending baseline",()=>{var t=Plain(new(2,2,1));t.FailWrite=true;Scope.ApplyOneShotAllWorlds(t,new(1,1,1),new(1,1,1));t.FailWrite=false;Scope.ApplyOneShotAllWorlds(t,new(.5f,.5f,.5f),new(.5f,.5f,.5f));Vector(new(.5f,.5f,.5f),t.localScale);Eq(0,RegistryCount(),"fresh proof wins");});
  Test("one-shot refuses a persistent all-world lease",()=>{var m=New();Scope.ApplyScaleAllWorlds(m.transform,new(2,2,1));Scope.ApplyOneShotAllWorlds(m.transform,new(1,1,1),new(1,1,1));Eq(2,m.transform.localScale.x);Eq(1,m.transform.localScale.z);ModConfig.Enabled.Value=false;Scope.Tick();Eq(-1,m.transform.localScale.x);Eq(1.4f,m.transform.localScale.z);});
  // fake Unity control flow only: postfixes run directly on stub actors; no native pool, serialization or network executes here.
  Test("Ninja ApplyData covers both saved fisher states",()=>{var m=New();var n=m.gameObject.AddComponent<Ninja>();n._isFisher=false;Hook(typeof(NinjaStyleScale_Patch),"ApplyData_Postfix",n);Eq(1.1f,m.transform.localScale.y);n._isFisher=true;Hook(typeof(NinjaStyleScale_Patch),"ApplyData_Postfix",n);Eq(1f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("Ninja Deserialize covers both saved fisher states",()=>{var m=New();var n=m.gameObject.AddComponent<Ninja>();n._isFisher=false;Hook(typeof(NinjaStyleScale_Patch),"DeserializeFromData_Postfix",n);Eq(1.1f,m.transform.localScale.y);n._isFisher=true;Hook(typeof(NinjaStyleScale_Patch),"DeserializeFromData_Postfix",n);Eq(1f,m.transform.localScale.y);World(1);Eq(.8f,m.transform.localScale.y);});
  Test("SetAnimation rejects non-fisher code and null animator",()=>{var m=New();var n=m.gameObject.AddComponent<Ninja>();n._animator.Fisher=false;int writes=m.transform.Writes;Hook(typeof(NinjaStyleScale_Patch),"SetAnimation_Postfix",n,Ninja.APIsFisher+77);Eq(writes,m.transform.Writes);Eq(.8f,m.transform.localScale.y);n._animator=null;Hook(typeof(NinjaStyleScale_Patch),"SetAnimation_Postfix",n,Ninja.APIsFisher);Eq(writes,m.transform.Writes);Eq(.8f,m.transform.localScale.y);True(!Scope.TryGet(m,out _),"rejected sync not registered");});
  Test("SetAnimation final animator bool beats authority field",()=>{var m=New();var n=m.gameObject.AddComponent<Ninja>();n._isFisher=true;n._animator.Fisher=false;Hook(typeof(NinjaStyleScale_Patch),"SetAnimation_Postfix",n,Ninja.APIsFisher);Eq(1.1f,m.transform.localScale.y);n._isFisher=false;n._animator.Fisher=true;Hook(typeof(NinjaStyleScale_Patch),"SetAnimation_Postfix",n,Ninja.APIsFisher);Eq(1f,m.transform.localScale.y);});
  Test("Hermit Other type never scaled or registered",()=>{var m=New(1.4f);var h=m.gameObject.AddComponent<Hermit>();h.Type=Hermit.HermitType.Other;int writes=m.transform.Writes;Hook(typeof(HermitScale_Patch),"OnEnable_Postfix",h);Eq(writes,m.transform.Writes);Eq(1.4f,m.transform.localScale.y);True(!Scope.TryGet(m,out _),"unlisted type not registered");World(1);World(3);Time.frameCount+=500;Scope.Tick();Eq(writes,m.transform.Writes);Eq(1.4f,m.transform.localScale.y);});
  Test("Hermit parked request retains then identity change hands off",()=>{var m=New(1.4f);var h=m.gameObject.AddComponent<Hermit>();h.Type=Hermit.HermitType.Ballista;Hook(typeof(HermitScale_Patch),"OnEnable_Postfix",h);Eq(1.20f,m.transform.localScale.y);m.gameObject.activeInHierarchy=false;Time.frameCount+=500;Scope.Tick();Scope.MaintainRegisteredY();Eq(1.20f,m.transform.localScale.y);True(Scope.TryGet(m,out _),"parked request retained");m.gameObject.activeInHierarchy=true;Hook(typeof(HermitScale_Patch),"OnEnable_Postfix",h);Eq(1.20f,m.transform.localScale.y);Eq(-1,m.transform.localScale.x);Eq(1.4f,m.transform.localScale.z);World(1);Eq(1.4f,m.transform.localScale.y);Eq(-1,m.transform.localScale.x);Eq(1.4f,m.transform.localScale.z);World(3);Eq(1.20f,m.transform.localScale.y);Eq(-1,m.transform.localScale.x);Eq(1.4f,m.transform.localScale.z);True(Scope.TryGet(m,out _),"ownership after restart");m.transform.Pointer=new IntPtr(4242);Time.frameCount+=500;Scope.Tick();True(!Scope.TryGet(m,out _),"stale identity dropped");int writes=m.transform.Writes;World(1);World(3);Eq(writes,m.transform.Writes);Eq(1.20f,m.transform.localScale.y);});
#if !ANDROID
  foreach (var name in new[]{"Anubis_Warrior_egypt","Anubis_Warrior_egypt(Clone)","Anubis_Warrior_egypt P1","Anubis_Warrior_egypt P1 [3F]"})
   Test("Egypt summon preserves facing and z through both maintenance paths: "+name,()=>{
    World(6);
    var mover=New(1f,name);
    var target=mover.transform;
    EnableSummon(mover,cacheMover:name=="Anubis_Warrior_egypt");
    Vector(new(-1,.775f,1.4f),target.localScale);
    True(Scope.TryGet(mover,out var y),"Egypt mover registered");
    Eq(.775f,y);
    target.localScale=new(-1,1f,1.4f);
    Scope.Maintain(mover);
    Vector(new(-1,.775f,1.4f),target.localScale);
    target.localScale=new(-1,1f,1.4f);
    Scope.MaintainRegisteredY();
    Vector(new(-1,.775f,1.4f),target.localScale);
    World(1);
    Vector(new(-1,1f,1.4f),target.localScale);
   });
  foreach (var biome in new[]{3,1})
   Test("Egypt summon waits outside Egypt and restores its nonunit baseline: "+biome,()=>{
    World(biome);
    var mover=New(1.3f,"Anubis_Warrior_egypt");
    var target=mover.transform;
    int writes=target.Writes;
    EnableSummon(mover);
    Scope.Maintain(mover);
    Scope.MaintainRegisteredY();
    Eq(writes,target.Writes,"no writes outside Egypt");
    True(!Scope.TryGet(mover,out _),"Egypt request suspended");
    World(6);
    Vector(new(-1,.775f,1.4f),target.localScale);
    World(biome);
    Vector(new(-1,1.3f,1.4f),target.localScale);
    World(6);
    ModConfig.Enabled.Value=false;
    Scope.Tick();
    Vector(new(-1,1.3f,1.4f),target.localScale);
   });
  Test("Egypt summon spawned while disabled applies when enabled",()=>{
   World(6);
   ModConfig.Enabled.Value=false;
   Scope.Tick();
   var mover=New(1f,"Anubis_Warrior_egypt");
   int writes=mover.transform.Writes;
   EnableSummon(mover);
   Eq(writes,mover.transform.Writes,"no writes while disabled");
   True(!Scope.TryGet(mover,out _),"disabled request suspended");
   ModConfig.Enabled.Value=true;
   Scope.Tick();
   Vector(new(-1,.775f,1.4f),mover.transform.localScale);
  });
  Test("Greek and Egypt requests cannot replace one another",()=>{
   var greek=New(1f,"Anubis_Warrior_egypt");
   Y(greek,1.2f);
   EnableSummon(greek);
   Vector(new(-1,1.2f,1.4f),greek.transform.localScale);
   World(6);
   Vector(new(-1,1f,1.4f),greek.transform.localScale);
   True(!Scope.TryGet(greek,out _),"Greek request remains Greek");

   var egypt=New(1f,"Anubis_Warrior_egypt");
   EnableSummon(egypt);
   Y(egypt,1.2f);
   Scope.ApplyScaleAllWorlds(egypt.transform,new(2,2,2));
   Vector(new(-1,.775f,1.4f),egypt.transform.localScale);
   True(Scope.TryGet(egypt,out var y),"Egypt request still registered");
   True(Scope.HasActiveOwner(egypt),"HasActiveOwner agrees with active Egypt scope");
   Eq(.775f,y);
   World(3);
   Scope.MaintainRegisteredY();
   Vector(new(-1,1f,1.4f),egypt.transform.localScale);
   Vector(new(-1,1.2f,1.4f),greek.transform.localScale);
   True(!Scope.HasActiveOwner(egypt),"HasActiveOwner becomes false outside Egypt");
  });
#else
  Test("Android Egypt scope is inactive even in Egypt",()=>{
   World(6);
   var mover=New(1f,"Anubis_Warrior_egypt");
   int writes=mover.transform.Writes;
   EnableSummon(mover);
   Scope.Maintain(mover);
   Scope.MaintainRegisteredY();
   Retry();
   True(!Scope.TryGet(mover,out _),"Egypt scope never active on Android");
   Eq(writes,mover.transform.Writes,"no Android writes");
   Vector(new(-1,1f,1.4f),mover.transform.localScale);
  });
#endif
  Test("Egypt hook ignores other ghost leaders and enemy Anubis",()=>{
   World(6);
   foreach (var name in new[]{"Warrior_Ghost_Leader_norselands","Warrior_Ghost_Leader_Greece","AnubisWarriorEnemy"})
   {
    var mover=New(name:name);
    int writes=mover.transform.Writes;
    EnableSummon(mover);
    Eq(writes,mover.transform.Writes,name+" writes");
    True(!Scope.TryGet(mover,out _),name+" unregistered");
   }
   Eq(0,RegistryCount(),"excluded actors have no pending requests");
  });
  Console.WriteLine($"{passed} passed, {failed} failed");if(failed!=0)Environment.Exit(1);
 }
}
