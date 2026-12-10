using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;
internal static class Program
{
 static int passed,failed;
 const string EgyptCatPath = "Prefabs/Characters/Norselands/Cat_egypt";
 static readonly Type Production=typeof(PatchWorld_FarmCats);
 static readonly Dictionary<FieldInfo,object> Defaults=Production.GetFields(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).Where(f=>!f.IsLiteral&&!f.IsInitOnly).ToDictionary(f=>f,f=>f.GetValue(null));
 static void Check(bool b,string why){if(!b)throw new Exception(why);}static void Eq<T>(T expected,T actual,string why){if(!EqualityComparer<T>.Default.Equals(expected,actual))throw new Exception($"{why}: expected {expected}, got {actual}");}
 static void Test(string name,Action body)
 {
  foreach(var field in Defaults)field.Key.SetValue(null,field.Value);Scene.Cats.Clear();Scene.Farms.Clear();Scene.Routines.Clear();Pool.Retired.Clear();Pool.Spawned=Pool.FastSpawns=Pool.SwapSpawns=Pool.Instantiates=0;Pool.Deferred=Pool.ThrowRetire=false;Pool.RetireOverride=Pool.AfterActivation=null;Pool.Swap=null;Pool.RejectSpawn=null;
  ModConfig.Enabled.Value=true;NetworkBigBoss.HasWorldAuth=true;NetworkBigBoss.IsOnline=false;Managers.Inst=new();BiomeHolder.Inst=new();
  Managers.Inst.holder.catPrefab=Prefab("Cat_norselands");UnityEngine.Object.SceneScans=UnityEngine.Object.Forbidden=0;KingdomEnhancedPlugin.Instance.LogSource.Throw=false;KingdomEnhancedPlugin.Instance.LogSource.Lines.Clear();
  Resources.LoadOverride = null;Resources.LoadAllOverride=null;
  Pool.SpawnedPrefabs.Clear();
  try{body();Eq(0,UnityEngine.Object.Forbidden,"no new scene query types");passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e.GetBaseException().Message);}
 }
 static Farmhouse Farm(bool listed=true){var farm=new GameObject().AddComponent<Farmhouse>();if(listed)Scene.Farms.Add(farm);return farm;}
 static Cat Cat(Farmhouse farm,bool mod=true,bool domestic=true)
 {var go=new GameObject{name=mod?"KEM_FarmCat_old_save":"NativeCat"};var cat=go.AddComponent<Cat>();cat.farmHouse=farm;cat.domesticated=domestic;go.AddComponent<Droppable>();Scene.Cats.Add(cat);return cat;}
 static Cat Prefab(string name)
 {
  var root=new GameObject{name=name};
  root.AddComponent<Persistent>().path="Prefabs/Characters/Norselands/"+name;
  return root.AddComponent<Cat>();
 }
 static Cat EgyptPrefab()
 {
  var egypt=Prefab("Cat_egypt");
  Resources.LoadOverride=path=>path==EgyptCatPath?egypt.gameObject:null;
  return egypt;
 }
 static Cat[] LegacyEgypt(Farmhouse farm,int count=4,bool mod=true)
 {
  var cats=Cats(farm,count,mod);
  foreach(var cat in cats)cat.gameObject.AddComponent<Persistent>().path=EgyptCatPath;
  return cats;
 }
 static Cat[] Cats(Farmhouse farm,int count,bool mod=true)=>Enumerable.Range(0,count).Select(_=>Cat(farm,mod)).ToArray();
 static int Alive(Farmhouse farm)=>Scene.Cats.Count(c=>c.gameObject.activeInHierarchy&&c.domesticated&&c.farmHouse==farm);
 static int AliveBreed(Farmhouse farm,string breed)=>Scene.Cats.Count(c=>c.gameObject.activeInHierarchy&&c.domesticated&&c.farmHouse==farm&&PatchWorld_FarmCats.BreedOf(c.gameObject)==breed);
 static World World()=>new GameObject().AddComponent<World>();
 static void Stock(World world)=>Production.GetMethod("StockFarmCats",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{world});
 static bool Retire(Cat cat,Farmhouse farm)=>Retire(cat,farm,out _);
 static bool Retire(Cat cat,Farmhouse farm,out bool uncertain){object[] args={cat,farm,false};bool result=(bool)Production.GetMethod("TryRetireFarmCat",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);uncertain=(bool)args[2];return result;}
 static void Main()
 {
  Test("Old six marked farm cats reduce to exactly four",()=>{var f=Farm();Cats(f,6);Stock(World());Eq(4,Alive(f),"four cats remain");Eq(2,Pool.Retired.Count,"only two excess cats retired");Eq(0,Pool.Spawned,"no replacement spawn");});
  Test("Two native plus four mod cats keep native and remove only two mod cats",()=>{var f=Farm();var native=Cats(f,2,false);Cats(f,4);Stock(World());Eq(4,Alive(f),"combined total four");Check(native.All(c=>c.gameObject.activeInHierarchy),"all native cats retained");Check(Pool.Retired.All(go=>go.name.StartsWith("KEM_FarmCat")),"only marked instances retired");});
  Test("More than four native cats are never removed",()=>{var f=Farm();Cats(f,6,false);Stock(World());Eq(6,Alive(f),"native population preserved");Eq(0,Pool.Retired.Count,"native cats not deleted");Eq(0,Pool.Spawned,"already over target");});
  Test("Native surplus remains even after removable mod cats are exhausted",()=>{var f=Farm();var native=Cats(f,6,false);Cats(f,2);Stock(World());Eq(6,Alive(f),"native six retained");Eq(2,Pool.Retired.Count,"only mod surplus removed");Check(native.All(c=>c.gameObject.activeInHierarchy),"native cats stay active");});
  Test("Already four cats are not retired or supplemented",()=>{var f=Farm();Cats(f,4);Stock(World());Eq(0,Pool.Retired.Count,"no retire at target");Eq(0,Pool.Spawned,"no spawn at target");});
  Test("Underfilled farmhouse is supplemented to four using original spawn path",()=>{var f=Farm();Cats(f,1);Stock(World());Eq(4,Alive(f),"fills to four");Eq(3,Pool.Spawned,"only deficit spawned");Check(Scene.Cats.All(c=>c.domesticated&&c.farmHouse==f),"spawn setup unchanged");});
  Test("Deferred native Destroy still retires only the two surplus cats",()=>{var f=Farm();Cats(f,6);Pool.Deferred=true;Stock(World());Eq(2,Pool.Retired.Count,"does not delete all six while destruction is pending");Eq(4,Alive(f),"active count immediately four");Check(Pool.Retired.All(go=>go.PendingDestroy&&!go.activeInHierarchy),"pending deletion is synchronously inactive");Eq(0,Pool.Spawned,"no false replacement spawn");});
  Test("Picked-up and player-following cats cannot be selected for retirement",()=>{var f=Farm();var cats=Cats(f,6);cats[5].GetComponent<Droppable>().pickedUp=true;cats[4].followingPlayer=new object();Stock(World());Check(cats[5].gameObject.activeInHierarchy&&cats[4].gameObject.activeInHierarchy,"protected cats survive");Eq(4,Alive(f),"remove two eligible alternatives only");});
  Test("All protected marked cats remain above target without forced retirement",()=>{var f=Farm();var cats=Cats(f,6);foreach(var c in cats)c.GetComponent<Droppable>().pickedUp=true;Stock(World());Eq(6,Alive(f),"protected population kept");Eq(0,Pool.Retired.Count,"no native retirement call");Eq(0,Pool.Spawned,"no supplemental cats");});
  Test("Different farm, unbound, wild and unmarked cats fail direct retirement recheck",()=>{var f=Farm();var other=Farm(false);var foreign=Cat(other);var unbound=Cat(null);var wild=Cat(f,domestic:false);var native=Cat(f,mod:false);Check(!Retire(foreign,f)&&!Retire(unbound,f)&&!Retire(wild,f)&&!Retire(native,f),"unrelated or unsafe cats rejected");Eq(0,Pool.Retired.Count,"no native retire calls");});
  Test("Stock cleanup never crosses farmhouse binding",()=>{var f=Farm();var other=Farm(false);Cats(f,6);var foreign=Cats(other,6);Stock(World());Eq(4,Alive(f),"target farm reduced");Check(foreign.All(c=>c.gameObject.activeInHierarchy),"unlisted other farm untouched");});
  Test("Failed retire calls stop this farmhouse without decrementing count or spawning replacements",()=>{var f=Farm();Cats(f,6);Pool.ThrowRetire=true;Stock(World());Eq(6,Alive(f),"failed retirees remain counted");Eq(1,Pool.Retired.Count,"stop after first uncertain retirement");Eq(0,Pool.Spawned,"failure never creates compensating extra cats");Check(KingdomEnhancedPlugin.Instance.LogSource.Lines.Any(l=>l.Contains("retired 0")),"summary counts only successful retirement");});
  Test("Online world performs no cat changes or scans and does not consume single-player guard",()=>{var f=Farm();Cats(f,6);var w=World();NetworkBigBoss.IsOnline=true;Stock(w);Eq(6,Alive(f),"online cats unchanged");Eq(0,UnityEngine.Object.SceneScans,"online skips scans");Eq(0,Pool.Retired.Count,"online no retire");NetworkBigBoss.IsOnline=false;Stock(w);Eq(4,Alive(f),"later eligible load still runs");});
  Test("Non-Greek biome and non-authoritative world remain untouched",()=>{var f=Farm();Cats(f,6);BiomeHolder.Inst.BiomeIndex=0;Stock(World());Eq(6,Alive(f),"non-Greek unchanged");BiomeHolder.Inst.BiomeIndex=5;NetworkBigBoss.HasWorldAuth=false;Stock(World());Eq(6,Alive(f),"client unchanged");Eq(0,UnityEngine.Object.SceneScans,"excluded worlds skip scans");});
  Test("Config-off actual level-load hook does not schedule stocking",()=>{ModConfig.Enabled.Value=false;var hook=typeof(World_FarmCats_Stock_Host_Patch).GetMethod("Postfix",BindingFlags.Static|BindingFlags.NonPublic);hook.Invoke(null,new object[]{World()});Eq(0,Scene.Routines.Count,"disabled hook does not schedule coroutine");});
  Test("Repeated same-world load is idempotent and does not scan again",()=>{var f=Farm();Cats(f,6);var w=World();Stock(w);int scans=UnityEngine.Object.SceneScans;Stock(w);Eq(4,Alive(f),"stable population");Eq(2,Pool.Retired.Count,"no further retire");Eq(scans,UnityEngine.Object.SceneScans,"no repeated same-world scan");});
  Test("Pool deactivation followed by exception counts actual completed retirement",()=>{var f=Farm();Cats(f,6);Pool.RetireOverride=go=>{go.SetActive(false);throw new InvalidOperationException("Pool callback failed after deactivation");};Stock(World());Eq(4,Alive(f),"exactly four remain despite callback errors");Eq(2,Pool.Retired.Count,"completed side effects counted, not all six retired");Eq(0,Pool.Spawned,"no replacement spawning");Check(KingdomEnhancedPlugin.Instance.LogSource.Lines.Any(l=>l.Contains("retired 2")),"actual retirement summary");});
  Test("SetActive deactivation followed by callback exception counts actual completed retirement",()=>{var f=Farm();var cats=Cats(f,6);foreach(var cat in cats)cat.gameObject.ThrowAfterDeactivate=true;Pool.Deferred=true;Stock(World());Eq(4,Alive(f),"exactly four remain after deferred Destroy and SetActive error");Eq(2,Pool.Retired.Count,"two completed retirements only");Eq(0,Pool.Spawned,"no extra supplementation");});
  Test("Still-active partial failure stops only its farmhouse and cannot over-delete after frame end",()=>{var uncertainFarm=Farm();Cats(uncertainFarm,6);var healthyFarm=Farm();Cats(healthyFarm,6);Pool.RetireOverride=go=>{if(go.GetComponent<Cat>().farmHouse==uncertainFarm){UnityEngine.Object.Destroy(go);throw new InvalidOperationException("Deferred native deletion queued before failure");}go.SetActive(false);};Stock(World());Eq(6,Alive(uncertainFarm),"pending deletion was not falsely counted");Eq(4,Alive(healthyFarm),"unrelated farmhouse still completes");Eq(1,Pool.Retired.Count(go=>go.GetComponent<Cat>().farmHouse==uncertainFarm),"no second uncertain candidate");Eq(2,Pool.Retired.Count(go=>go.GetComponent<Cat>().farmHouse==healthyFarm),"healthy farm retires exactly surplus");foreach(var go in Pool.Retired.Where(go=>go.PendingDestroy))go.SetActive(false);Eq(5,Alive(uncertainFarm),"later deferred completion cannot drop below four");Eq(0,Pool.Spawned,"no extra cats generated from uncertainty");});
  Test("Unobservable post-exception state is explicitly uncertain",()=>{var f=Farm();var cat=Cat(f);Pool.RetireOverride=go=>{go.ThrowOnActiveRead=true;throw new InvalidOperationException("Native state became unreadable");};bool result=Retire(cat,f,out bool uncertain);Check(!result&&uncertain,"cannot claim success when state cannot be observed");Eq(1,Pool.Retired.Count,"one attempted native operation");});
  Test("Cat scale restores native axes outside Greece and returns without Mover",()=>{
   var cat=Cat(Farm());cat.transform.localScale=new Vector3(-1.3f,.8f,.9f);
   var scale=Production.GetMethod("EnsureCatScale",BindingFlags.Static|BindingFlags.NonPublic);
   GreekScaleScope.Tick();scale.Invoke(null,new object[]{cat});Eq(1.25f,cat.transform.localScale.y,"Greek cat target");
   BiomeHolder.Inst.BiomeIndex=0;GreekScaleScope.Tick();Eq(.8f,cat.transform.localScale.y,"foreign baseline restored");Eq(-1.3f,cat.transform.localScale.x,"facing magnitude retained");Eq(.9f,cat.transform.localScale.z,"z retained");
   BiomeHolder.Inst.BiomeIndex=5;GreekScaleScope.Tick();Eq(1.25f,cat.transform.localScale.y,"Greek return reapplies no-Mover cat");
  });
  Test("Foreign-first cat stays native and equal-target cat still registers",()=>{
   var scale=Production.GetMethod("EnsureCatScale",BindingFlags.Static|BindingFlags.NonPublic);
   var foreign=Cat(Farm());foreign.transform.localScale=new Vector3(-.7f,.6f,1.4f);BiomeHolder.Inst.BiomeIndex=0;GreekScaleScope.Tick();
   scale.Invoke(null,new object[]{foreign});Eq(.6f,foreign.transform.localScale.y,"foreign does not scale");
   BiomeHolder.Inst.BiomeIndex=5;GreekScaleScope.Tick();Eq(1.25f,foreign.transform.localScale.y,"deferred request applies in Greece");
   var equal=Cat(Farm());equal.transform.localScale=new Vector3(-1,1.25f,1);var mover=equal.gameObject.AddComponent<Mover>();
   scale.Invoke(null,new object[]{equal});Check(GreekScaleScope.TryGet(mover,out var desired)&&desired==1.25f,"target equality still registers guard");
  });
#if !ANDROID
  foreach (var biome in new[]{5,6}) Test("Native prefab identity survives balanced stocking in biome "+biome,()=>{
   BiomeHolder.Inst.BiomeIndex=biome;
   GreekScaleScope.Tick();
   var egypt=EgyptPrefab();
   var farm=Farm();
   Pool.Swap=_=>egypt.gameObject; // native SpawnGO would turn the entire population Egyptian
   Stock(World());
   Eq(4,Pool.FastSpawns,"exact FastSpawn calls");
   Eq(0,Pool.SwapSpawns,"biome swap path not entered");
   Eq(0,Pool.Instantiates,"no fallback when pools are available");
   Eq(4,Alive(farm),"four cats");
   Eq(2,Pool.SpawnedPrefabs.Count(p=>p==egypt),"two Egypt prefab requests");
   Eq(2,Pool.SpawnedPrefabs.Count(p=>p==Managers.Inst.holder.catPrefab),"two Norse prefab requests");
   Eq(2,Scene.Cats.Count(c=>c.gameObject.name.StartsWith("KEM_FarmCat_Cat_egypt_")),"Egypt identity");
   Eq(2,Scene.Cats.Count(c=>c.gameObject.name.StartsWith("KEM_FarmCat_Cat_norselands_")),"Norse identity");
   Check(Scene.Cats.All(c=>c.transform.localScale.y==(biome==5?1.25f:1f)),"world-specific scale");
  });
  Test("Egypt retires only marked surplus and preserves native cats",()=>{
   BiomeHolder.Inst.BiomeIndex=6;
   var farm=Farm();
   var native=Cats(farm,2,mod:false);
   var wild=Cat(farm,mod:false,domestic:false);
   Cats(farm,4);
   var prefab=new GameObject().AddComponent<Cat>();
   Resources.LoadOverride=path=>path==EgyptCatPath?prefab.gameObject:null;
   Stock(World());
   Eq(4,Alive(farm),"four domesticated cats remain");
   Eq(2,Pool.Retired.Count,"only two surplus cats retired");
   Eq(0,Pool.Spawned,"no extra cats spawned");
   Check(Pool.Retired.All(go=>go.name.StartsWith("KEM_FarmCat")),"only marked cats retired");
   Check(native.All(c=>c.gameObject.activeInHierarchy)&&wild.gameObject.activeInHierarchy,"native tame and wild cats survive");
  });
  Test("Old single-breed managed Egypt save migrates to 2+2 in one bounded pass",()=>{
   BiomeHolder.Inst.BiomeIndex=6;
   EgyptPrefab();
   var farm=Farm();
   var old=LegacyEgypt(farm);
   Pool.AfterActivation=_=>Eq(4,Alive(farm),"staged replacement does not bind before retirement");
   Pool.RetireOverride=go=>{Eq(4,Alive(farm),"pre-retirement cap");go.SetActive(false);Eq(3,Alive(farm),"one slot freed");};
   Stock(World());
   Eq(4,Alive(farm),"four active after migration");
   Eq(2,old.Count(c=>c.gameObject.activeInHierarchy),"two legacy cats retained");
   Eq(2,Pool.Retired.Count,"two retired");
   Eq(2,Pool.Spawned,"two exact Norse replacements");
   Check(Pool.SpawnedPrefabs.All(p=>p==Managers.Inst.holder.catPrefab),"swapping did not erase Norse breed");
   Stock(World());
   Eq(2,Pool.Retired.Count,"new load is idempotent");
   Eq(2,Pool.Spawned,"no additional replacement");
  });
  foreach(string protection in new[]{"native","rescued","holding","following","following state","grabbed","coin","queued grab"})
   Test("Migration preserves "+protection+" cats",()=>{
    BiomeHolder.Inst.BiomeIndex=6;
    EgyptPrefab();
    var farm=Farm();
    var cats=LegacyEgypt(farm);
    var cat=cats[3];
    switch(protection)
    {
     case "native":cat.gameObject.name="Cat_egypt";break;
     case "rescued":PatchWorld_FarmCats.ProtectReturnedCat(cat);break;
     case "holding":cat.GetComponent<Droppable>().pickedUp=true;break;
     case "following":cat.followingPlayer=new object();break;
     case "following state":cat.fsm.Current=(int)global::Cat.State.Following;break;
     case "grabbed":cat.fsm.Current=(int)global::Cat.State.Grabbed;break;
     case "coin":cat.playingWithCoin=true;break;
     case "queued grab":cat.fsm._executeQueuedState=true;break;
    }
    Stock(World());
    Check(cat.gameObject.activeInHierarchy&&!Pool.Retired.Contains(cat.gameObject),"protected cat never retired");
    Eq(4,Alive(farm),"four remain");
    Eq(2,Pool.Retired.Count,"safe alternatives exchanged");
   });
  Test("A full protected legacy farm is untouched",()=>{
   EgyptPrefab();var farm=Farm();var cats=LegacyEgypt(farm);
   foreach(var cat in cats)cat.GetComponent<Droppable>().pickedUp=true;
   Stock(World());
   Eq(4,Alive(farm),"protected farm unchanged");
   Eq(0,Pool.Retired.Count,"none retired");
   Eq(0,Pool.Spawned,"none created");
  });
  Test("Failure to stage a replacement leaves the original four cats intact",()=>{
   EgyptPrefab();var farm=Farm();LegacyEgypt(farm);
   Pool.RejectSpawn=p=>p==Managers.Inst.holder.catPrefab.gameObject;
   Stock(World());
   Eq(4,Alive(farm),"failed stage does not reduce population");
   Eq(0,Pool.Retired.Count,"no source cat lost");
  });
  Test("A temporarily protected 3+1 farm balances on the next load",()=>{
   EgyptPrefab();var farm=Farm();var cats=LegacyEgypt(farm);
   for(int i=0;i<3;i++)cats[i].playCoin=new GameObject().AddComponent<Droppable>();
   Stock(World());
   Eq(1,Pool.Spawned,"one eligible cat exchanged");
   Eq(3,AliveBreed(farm,PatchWorld_FarmCats.EgyptCatName),"protected majority remains");
   Eq(1,AliveBreed(farm,PatchWorld_FarmCats.NorseCatName),"one minority cat");
   Check(cats.Take(3).All(c=>c.gameObject.activeInHierarchy),"coin-playing cats survived");
   foreach(var cat in cats)cat.playCoin=null;
   Stock(World());
   Eq(2,Pool.Spawned,"only one more replacement needed");
   Eq(2,AliveBreed(farm,PatchWorld_FarmCats.EgyptCatName),"two Egypt cats left");
   Eq(2,AliveBreed(farm,PatchWorld_FarmCats.NorseCatName),"two Norse cats");
   Eq(4,Alive(farm),"population unchanged on reload");
   Stock(World());
   Eq(2,Pool.Retired.Count,"balanced reload is idempotent");
   Eq(2,Pool.Spawned,"no further spawns");
  });
  Test("Three managed Egypt cats are filled and balanced on the same load",()=>{
   EgyptPrefab();var farm=Farm();var cats=LegacyEgypt(farm,3);
   var activationCounts=new List<int>();
   Pool.AfterActivation=_=>activationCounts.Add(Alive(farm));
   Stock(World());
   Eq("3,4",string.Join(",",activationCounts),"fill first, then stage the replacement unbound");
   Eq(1,Pool.Retired.Count,"only one majority cat exchanged");
   Check(cats.Any(c=>c.gameObject==Pool.Retired[0]),"only a legacy Egypt cat retired");
   Eq(2,AliveBreed(farm,PatchWorld_FarmCats.EgyptCatName),"two Egypt cats");
   Eq(2,AliveBreed(farm,PatchWorld_FarmCats.NorseCatName),"two Norse cats");
   Eq(4,Alive(farm),"four cats remain");
  });
  Test("Three native Egypt cats and a managed Norse cat remain 3+1",()=>{
   EgyptPrefab();var farm=Farm();var native=LegacyEgypt(farm,3,mod:false);
   var norse=Cat(farm);
   norse.gameObject.name="KEM_FarmCat_Cat_norselands_0.0";
   Stock(World());
   Eq(0,Pool.Retired.Count,"neither the native majority nor the managed minority is retired");
   Eq(0,Pool.Spawned,"no replacement attempted");
   Check(native.All(c=>c.gameObject.activeInHierarchy)&&norse.gameObject.activeInHierarchy,"all four survive");
   Eq(3,AliveBreed(farm,PatchWorld_FarmCats.EgyptCatName),"three native Egypt cats");
   Eq(1,AliveBreed(farm,PatchWorld_FarmCats.NorseCatName),"one Norse cat");
  });
  Test("Explicit breed names win over stale pooled paths, with case-insensitive legacy fallback",()=>{
   var cat=Cat(Farm());var persistent=cat.gameObject.AddComponent<Persistent>();
   persistent.path=EgyptCatPath.ToUpperInvariant();
   Eq("Cat_egypt",PatchWorld_FarmCats.BreedOf(cat.gameObject),"legacy marker uses saved path");
   cat.gameObject.name="KEM_FarmCat_Cat_norselands_0.0";
   Eq("Cat_norselands",PatchWorld_FarmCats.BreedOf(cat.gameObject),"explicit Norse identity wins");
  });
  Test("Subdirectory lookup can resolve the optional Egypt prefab",()=>{
   var egypt=Prefab("Cat_egypt");var farm=Farm();
   Resources.LoadAllOverride=path=>new UnityEngine.Object[]{egypt.gameObject};
   Stock(World());
   Eq(2,Pool.SpawnedPrefabs.Count(p=>p==egypt),"by-name fallback found exact Egypt prefab");
   Eq(4,Alive(farm),"four total");
  });
  Test("Instantiation is a fallback only when the exact pool is unavailable",()=>{
   var egypt=EgyptPrefab();var farm=Farm();
   Managers.Inst.pools.RefuseCreate=true;
   Stock(World());
   Eq(4,Pool.Instantiates,"no pool available");
   Eq(0,Pool.SwapSpawns,"still bypasses biome swap");
   Eq(2,Pool.SpawnedPrefabs.Count(p=>p==egypt),"fallback keeps both breeds");
   Eq(4,Alive(farm),"all four bound");
  });
  Test("Typed paths restore both prefabs through the name cache without swap",()=>{
   var egypt=EgyptPrefab();
   var norse=Managers.Inst.holder.catPrefab;
   var farm=Farm();
   Stock(World());
   var saved=Scene.Cats.Select(c=> (c.gameObject.name, c.GetComponent<Persistent>().path)).ToArray();
   Scene.Cats.Clear();
   Managers.Inst.pools=new PoolManager(); // native definitions rebuild
   int registrations=0;
   PatchWorld_FarmCats.EnsureCatPools(prefab=>{registrations++;return Managers.Inst.pools.CreatePoolFor(prefab);});
   Eq(2,registrations,"both exact assets registered again");
   foreach(var (name,path) in saved)
   {
    var asset=path==EgyptCatPath?egypt.gameObject:norse.gameObject;
    Eq(asset.GetComponent<Persistent>().path,path,"saved path from exact asset");
    var pool=Managers.Inst.pools.GetPoolByPrefabName(asset.name);
    Check(pool!=null&&pool.prefab==asset,"native save name resolves correct pool");
    if(path==EgyptCatPath)Check(name.StartsWith("KEM_FarmCat_Cat_egypt_"),"Egypt marker retained");
   }
   Eq(2,saved.Count(item=>item.path==EgyptCatPath),"two distinct Egyptian saves");
  });
  Test("Pooled release clears the mod marker and old farm before native reuse",()=>{
   EgyptPrefab();var farm=Farm();Stock(World());
   var cat=Scene.Cats.First(c=>PatchWorld_FarmCats.BreedOf(c.gameObject)=="Cat_egypt");
   var prefab=Pool.SpawnedPrefabs.First(p=>p.gameObject.name=="Cat_egypt");
   var pool=Pool.GetPoolFromPrefabAsset(prefab.gameObject);
   cat.gameObject.SetActive(false);
   PatchWorld_FarmCats.ResetPooledCat(pool,cat.gameObject);
   Eq("Cat_egypt",cat.gameObject.name,"native breed name retained");
   Check(cat.farmHouse==null&&!cat.domesticated,"no previous farm on reuse");
  });
  Test("Egypt missing asset falls back silently to native-scale Norse cats",()=>{
   BiomeHolder.Inst.BiomeIndex=6;
   var farm=Farm();Stock(World());
   Eq(4,Alive(farm),"fallback fills the farm");
   Check(Pool.SpawnedPrefabs.All(p=>p==Managers.Inst.holder.catPrefab),"fallback uses Holder.catPrefab");
   Check(Scene.Cats.All(c=>c.transform.localScale.y==1f),"native Egypt scale");
   Check(!KingdomEnhancedPlugin.Instance.LogSource.Lines.Any(x=>x.Contains("unavailable")||x.Contains("not resolved")),"no missing optional asset warning");
  });
#endif
  Test("Greece without Egypt assets uses the Holder prefab and applies Greek scale",()=>{
   GreekScaleScope.Tick();
   var fullFarm=Farm();
   var existing=Cats(fullFarm,4);
   var emptyFarm=Farm();
   var norse=Managers.Inst.holder.catPrefab;
   int loads=0;
   Resources.LoadOverride=path=>{loads++;return null;};
   Stock(World());
#if ANDROID
   Eq(0,loads,"Android does not resolve the Egypt asset");
#else
   Eq(1,loads,"optional Egypt asset probed once this stock");
#endif
   Eq(4,Alive(emptyFarm),"Greek farm is filled");
   Eq(4,Pool.SpawnedPrefabs.Count,"four Greek pool requests");
   Check(Pool.SpawnedPrefabs.All(p=>p==norse),"Greek pool receives the Holder prefab");
   Check(existing.All(c=>c.transform.localScale.y==1.25f),"existing cats scaled");
   Check(Scene.Cats.Where(c=>c.farmHouse==emptyFarm).All(c=>c.transform.localScale.y==1.25f),"new cats scaled");
  });
  foreach(int biome in new[]{-1,3,4
#if ANDROID
   ,6
#endif
  })
   Test("Stock skips unsupported biome "+biome,()=>{
    BiomeHolder.Inst.BiomeIndex=biome;
    var fullFarm=Farm();
    Cats(fullFarm,6);
    var emptyFarm=Farm();
    Stock(World());
    Eq(0,UnityEngine.Object.SceneScans,"no scans");
    Eq(0,Pool.Spawned,"no spawns");
    Eq(0,Pool.Retired.Count,"no retirements");
    Eq(6,Alive(fullFarm),"full farm preserved");
    Eq(0,Alive(emptyFarm),"empty farm untouched");
   });
  Console.WriteLine($"RESULT {passed} passed, {failed} failed");Environment.ExitCode=failed==0?0:1;
 }
}
