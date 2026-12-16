using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;
#if HERO_TOWER_MONO && IL2CPP
#error The Mono regression run must compile the non-IL2CPP policy.
#elif IL2CPP
Console.WriteLine("mode: IL2CPP");
#else
Console.WriteLine("mode: Mono");
#endif
int passed=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;}
Archer Actor(bool hero=true)=>new GameObject().Add(new Archer{Purchased=hero});
GuardSlot Slot(Archer a=null){var s=new GameObject().Add(new GuardSlot{archer=a});if(a!=null){a._guardSlot=s;a.inGuardSlot=true;}return s;}
bool Prefix(string nested,Archer actor,object job)=> (bool)typeof(HeroArcherTowerPolicy).GetNestedType(nested,BindingFlags.NonPublic)!.GetMethod("Before",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,new[]{actor,job})!;
bool Available(Archer actor,GameObject job,bool original){object[] args={actor,job,original};typeof(HeroArcherTowerPolicy).GetNestedType("AvailabilityPatch",BindingFlags.NonPublic)!.GetMethod("After",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,args);return(bool)args[2];}
void Reset(){HeroArcherRuntime.Enabled=false;HeroArcherTowerPolicy.Observe(null);HeroArcherRuntime.Enabled=true;Time.unscaledTime+=5;}
Reset();var hero=Actor();var ordinary=Actor(false);var slot=Slot();var otherJob=new GameObject();
Check(!Available(hero,slot.gameObject,true),"hero refused at native availability gate");
Check(!Available(ordinary,slot.gameObject,false),"native refusal never promoted to true");
Check(Available(ordinary,slot.gameObject,true),"ordinary tower candidate unchanged");
Check(Available(hero,otherJob,true),"non-tower job unchanged");
Check(!Prefix("AssignmentPatch",hero,slot.gameObject),"inlined AssignJob tower path blocked");
Check(Prefix("AssignmentPatch",ordinary,slot.gameObject),"ordinary native assignment proceeds");
Check(Prefix("AssignmentPatch",hero,otherJob),"hero non-tower assignment proceeds");
Check(!Prefix("SetSlotPatch",hero,slot),"direct SetGuardSlot blocked");
Check(!Prefix("EnterSlotPatch",hero,slot),"direct EnterGuardSlot blocked");
Check(Prefix("SetSlotPatch",ordinary,slot)&&Prefix("EnterSlotPatch",ordinary,slot),"ordinary direct tower paths unchanged");
var knightJob=new GameObject();knightJob.Add(new Knight());
Check(!Available(hero,knightJob,true)&&!Prefix("AssignmentPatch",hero,knightJob),"paid hero cannot be recruited by a knight");
Check(Available(ordinary,knightJob,true)&&Prefix("AssignmentPatch",ordinary,knightJob),"ordinary knight following unchanged");
knightJob.Add(new GuardSlot());Check(!Prefix("AssignmentPatch",hero,knightJob),"mixed components cannot bypass either job gate");
var knight=knightJob.GetComponent<Knight>();
var landFollower = Actor();
landFollower._knight = knight;
knight.Followers.Add(landFollower);
HeroArcherTowerPolicy.Observe(landFollower);
Check(landFollower.RemoveFromKnightCalls == 1 && landFollower._knight == null
    && !knight.Followers.Contains(landFollower), "land follower unlinks on the first observation");

hero._knight=ordinary._knight=knight;
knight.Followers.Add(hero);knight.Followers.Add(ordinary);
hero._embarkee=new Embarkee{IsEmbarked=true};
HeroArcherTowerPolicy.Observe(hero);
Check(hero.RemoveFromKnightCalls==0&&knight.Followers.Contains(hero),"already embarked hero is left to the native passenger lifecycle");
hero._embarkee.IsEmbarked=false;
hero.NativeUnlink=()=>HeroArcherTowerPolicy.Observe(hero);
HeroArcherTowerPolicy.Observe(hero);
Check(hero.RemoveFromKnightCalls == 0 && knight.Followers.Contains(hero), "first passenger remains linked immediately after landing");
Time.unscaledTime += 1.25f;
HeroArcherTowerPolicy.Observe(hero);
Check(hero.RemoveFromKnightCalls == 0 && knight.Followers.Contains(hero), "follower stays linked inside the 1.5-second settle window");
Time.unscaledTime += 0.25f;
HeroArcherTowerPolicy.Observe(hero);
HeroArcherTowerPolicy.Observe(hero);
HeroArcherTowerPolicy.Observe(ordinary);
Check(hero.RemoveFromKnightCalls==1&&hero._knight==null&&!knight.Followers.Contains(hero)&&hero.Purchased,
    "legacy follower unlinks once from both sides without losing its paid identity");
Check(ordinary._knight==knight&&knight.Followers.Contains(ordinary),"ordinary follower roster is untouched");

var boardingFollower = Actor();
boardingFollower._knight = knight;
knight.Followers.Add(boardingFollower);
knight._embarkee = new Embarkee { EmbarkableTarget = new Embarkable() };
for (int i = 0; i < 4; i++)
{
    Time.unscaledTime += 0.5f;
    HeroArcherTowerPolicy.Observe(boardingFollower);
}
Check(boardingFollower.RemoveFromKnightCalls == 0 && knight.Followers.Contains(boardingFollower),
    "knight's boat target prevents unlink throughout boarding");
knight._embarkee.EmbarkableTarget = null;
Time.unscaledTime += 1.25f;
HeroArcherTowerPolicy.Observe(boardingFollower);
Check(boardingFollower.RemoveFromKnightCalls == 0 && knight.Followers.Contains(boardingFollower),
    "boarding observations extend the settle window from the most recent busy frame");
Time.unscaledTime += 0.25f;
HeroArcherTowerPolicy.Observe(boardingFollower);
Check(boardingFollower.RemoveFromKnightCalls == 1 && boardingFollower._knight == null,
    "extended boarding does not spend unlink attempts");

var failingFollower = Actor();
failingFollower._knight = knight;
knight.Followers.Add(failingFollower);
failingFollower.NativeUnlink = () => throw new Exception("native unlink failure");
failingFollower._character = new Character { isStationary = true };
HeroArcherTowerPolicy.Observe(failingFollower);
Check(failingFollower.RemoveFromKnightCalls == 0, "stationary follower is left linked");
failingFollower._character.isStationary = false;
Time.unscaledTime += 1.5f;
HeroArcherTowerPolicy.Observe(failingFollower);
Time.unscaledTime += 0.5f;
HeroArcherTowerPolicy.Observe(failingFollower);
Check(failingFollower.RemoveFromKnightCalls == 1, "knight unlink failure is throttled");
for (int i = 0; i < 4; i++)
{
    Time.unscaledTime += 1f;
    HeroArcherTowerPolicy.Observe(failingFollower);
}
Check(failingFollower.RemoveFromKnightCalls == 3 && failingFollower._knight == knight
    && knight.Followers.Contains(failingFollower) && failingFollower.Purchased,
    "knight unlink stops after three failed attempts and preserves the roster and purchase");
Check(Prefix("AssignmentPatch",hero,null)&&Prefix("SetSlotPatch",hero,null),"null input belongs to native caller");
var unknown=new GameObject{ThrowOnRead=true};Check(Prefix("AssignmentPatch",hero,unknown),"unreadable job fails open");
hero.ThrowOnPurchase=true;Check(Prefix("AssignmentPatch",hero,slot.gameObject),"unknown ownership fails open");hero.ThrowOnPurchase=false;
Check(Prefix("AssignmentPatch",null,slot.gameObject),"null actor fails open");
HeroArcherRuntime.Enabled=false;
Check(Available(hero,slot.gameObject,true)&&Prefix("AssignmentPatch",hero,slot.gameObject)&&Prefix("SetSlotPatch",hero,slot)&&Prefix("EnterSlotPatch",hero,slot),"off restores all native tower gates");
var oldSlot=Slot(hero);HeroArcherTowerPolicy.Observe(hero);Check(hero.ExitCount==0&&hero._guardSlot==oldSlot,"off does not evict purchased unit");
HeroArcherRuntime.Enabled=true;HeroArcherTowerPolicy.Observe(hero);
Check(hero.ExitCount==1&&hero._guardSlot==null&&!hero.inGuardSlot&&oldSlot.archer==null,"reenable exits exact prior slot through native cleanup");
HeroArcherTowerPolicy.Observe(hero);Check(hero.ExitCount==1,"no repeated exit when already clear");
var normalSlot=Slot(ordinary);HeroArcherTowerPolicy.Observe(ordinary);Check(ordinary.ExitCount==0&&normalSlot.archer==ordinary,"normal occupied tower untouched");
Reset();hero=Actor();oldSlot=Slot(hero);int nested=0;
hero.NativeExit=()=>{nested++;oldSlot.archer=null;HeroArcherTowerPolicy.Observe(hero);Check(!Available(hero,oldSlot.gameObject,true)&&!Prefix("AssignmentPatch",hero,oldSlot.gameObject),"synchronous distribution cannot reassign hero");Check(Available(ordinary,oldSlot.gameObject,true),"synchronous ordinary refill permitted");oldSlot.archer=ordinary;hero._guardSlot=null;hero.inGuardSlot=false;};
HeroArcherTowerPolicy.Observe(hero);Check(nested==1&&hero.ExitCount==1&&oldSlot.archer==ordinary,"reentry safe while native normal refill is preserved");
Reset();hero=Actor();oldSlot=Slot();hero._guardSlot=oldSlot;oldSlot.archer=ordinary;
HeroArcherTowerPolicy.Observe(hero);Check(hero.ExitCount==0&&oldSlot.archer==ordinary,"stale hero link cannot evict other occupant");
Reset();hero=Actor();hero.inGuardSlot=true;HeroArcherTowerPolicy.Observe(hero);Check(hero.ExitCount==1&&!hero.inGuardSlot,"orphan local guard flag repaired only by native exit");
Reset();hero=Actor();oldSlot=Slot(hero);hero.NativeExit=()=>throw new Exception("native failure");
for(int i=0;i<20;i++)HeroArcherTowerPolicy.Observe(hero);Check(hero.ExitCount==1,"failure is throttled instead of repeated each frame");
for(int i=0;i<10;i++){Time.unscaledTime+=2;HeroArcherTowerPolicy.Observe(hero);}Check(hero.ExitCount==3,"three-attempt bound on same native assignment");
HeroArcherRuntime.Enabled=false;HeroArcherTowerPolicy.Observe(hero);HeroArcherRuntime.Enabled=true;hero.NativeExit=null;HeroArcherTowerPolicy.Observe(hero);Check(hero.ExitCount==4&&hero._guardSlot==null,"toggle permits safe retry after native failure");
Reset();for(int i=0;i<9;i++){var stale=Actor();Slot(stale);stale.NativeExit=()=>throw new Exception();HeroArcherTowerPolicy.Observe(stale);stale.Purchased=false;}
hero=Actor();Slot(hero);HeroArcherTowerPolicy.Observe(hero);Check(hero.ExitCount==1&&hero._guardSlot==null,"bounded stale release registry never blocks new living hero");
Reset();hero=Actor();hero.gameObject.activeInHierarchy=false;Slot(hero);HeroArcherTowerPolicy.Observe(hero);Check(hero.ExitCount==0,"inactive or off-world ownership does not mutate actor");
Reset();var shield=Actor(false);HeavyShieldIdentity.Bind(shield.gameObject);HeroArcherRuntime.Enabled=false;
Check(!Available(shield,slot.gameObject,true)&&!Prefix("AssignmentPatch",shield,slot.gameObject),"shield excludes tower even with hero feature off");
Check(!Available(shield,knightJob,true)&&!Prefix("AssignmentPatch",shield,knightJob),"shield excludes knight following");
Check(!Prefix("SetSlotPatch",shield,slot)&&!Prefix("EnterSlotPatch",shield,slot),"shield excludes both direct slot paths");
Check(Prefix("AssignmentPatch",shield,null)&&Prefix("SetSlotPatch",shield,null),"shield native null cleanup remains available");
HeavyShieldIdentity.Reset();
Console.WriteLine($"PASS {passed} assertions (real tower policy and hook bodies)");
