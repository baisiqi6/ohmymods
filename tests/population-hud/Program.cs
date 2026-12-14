using KingdomEnhancedMod;
using UnityEngine;
using Counts=KingdomEnhancedMod.PopulationCounts;

static class Program
{
 static int passed,failed;
 static void Eq<T>(T expected,T actual,string label){if(!EqualityComparer<T>.Default.Equals(expected,actual))throw new Exception($"{label}: expected {expected}, got {actual}");}
 static void Test(string name,Action action)
 {
  Counts.Reset();Managers.ThrowInst=false;Managers.Inst=new();Time.unscaledTime=0;
  MusketeerIdentity.Reset();HeavyShieldIdentity.Reset();ModConfig.MusketeerShopEnabled.Value=false;
  PatchRoles_Crossbowman.RecomputeState=CrossbowRecomputeState.Disabled;
  NetworkBigBoss.HasWorldAuth=true;
  ModConfig.Enabled.Value=ModConfig.ShowPopulationHud.Value=true;ModConfig.AutoRestockWorkersEnabled.Value=false;
  ModConfig.AutoRestockCatapultBarrelsEnabled.Value=ModConfig.AutoRestockFireTowerAmmoEnabled.Value=false;
  SiegeAmmoCounts.Ready=true;SiegeAmmoCounts.Barrels=SiegeAmmoCounts.FireAmmo=0;
  GUI.Labels.Clear();GUI.ThrowLabel=false;Event.current=new(){type=EventType.Repaint};Screen.width=1280;Screen.height=720;
  try{action();passed++;Console.WriteLine("PASS "+name);}catch(Exception ex){failed++;Console.WriteLine("FAIL "+name+": "+ex.Message);}
 }
 static Character Actor<T>(Managers m) where T:Component,new()
 {
  var go=new GameObject();go.scene=m.world.gameLayer.gameObject.scene;go.transform.parent=m.world.gameLayer;
  var c=go.AddComponent<Character>();c._damageable=go.AddComponent<Damageable>();go.AddComponent<T>();m.kingdom._characters.Items.Add(c);return c;
 }
 static Character Unknown(Managers m)
 {
  var go=new GameObject();go.scene=m.world.gameLayer.gameObject.scene;go.transform.parent=m.world.gameLayer;
  var c=go.AddComponent<Character>();c._damageable=go.AddComponent<Damageable>();m.kingdom._characters.Items.Add(c);return c;
 }
 static bool Read(float time,bool enabled=true){Time.unscaledTime=time;return Counts.Refresh(Managers.Inst,enabled,time);}
 static void Settle(){Eq(true,Read(0),"first sample");Eq(true,Read(1),"delayed seed one");Eq(true,Read(2),"delayed seed two");}
 static int Total(){int n=Counts.Knights;for(int i=0;i<Counts.RoleCount;i++)n+=Counts.Role(i);return n;}
 static void Main()
 {
  Test("Squires ride their own row, not the knight count (2026-09-24 ruling)",()=>{
   var m=Managers.Inst;var k=Actor<Knight>(m).gameObject.GetComponent<Knight>();k.Style=3;k.Resolved=true;
   var squire=Actor<Knight>(m).gameObject.GetComponent<Knight>();squire.tag="Squire";Settle();
   Eq(1,Counts.Knights,"real knight only");
   Eq(0,Counts.UnknownKnights,"a squire never lands in the unknown-knight counter");
   Eq(1,Counts.Role(Counts.SquireRole),"the squire rides its own row");
   Eq(1,Counts.Style(3),"style counting ignores squires");
   Eq(2,Total(),"no lost units");
   var sqGo=squire.gameObject;sqGo.GetComponent<Damageable>().isDead=true;Read(5);
   Eq(0,Counts.Role(Counts.SquireRole),"a dead squire leaves its row");
   Eq(1,Counts.Knights,"the real knight stays");
  });
  Test("Knight followers split out of the archer count",()=>{
   var m=Managers.Inst;var c=Actor<Archer>(m);var archer=c.gameObject.GetComponent<Archer>();
   var k=Actor<Knight>(m).gameObject.GetComponent<Knight>();Settle();
   Eq(1,Counts.Role(Counts.ArcherRole),"free archer counted");Eq(0,Counts.Role(Counts.FollowerRole),"no follower yet");
   archer._knight=k;Read(3);
   Eq(0,Counts.Role(Counts.ArcherRole),"follower leaves archer count");Eq(1,Counts.Role(Counts.FollowerRole),"follower counted separately");Eq(2,Total(),"no lost units");
   archer._knight=null;Read(4);
   Eq(1,Counts.Role(Counts.ArcherRole),"leaving the squad restores the archer");Eq(0,Counts.Role(Counts.FollowerRole),"follower removed");
   MusketeerIdentity.Bind(archer);archer._knight=k;Read(5);
   Eq(1,Counts.Role(Counts.MusketeerRole),"musketeer precedence over follower split");Eq(0,Counts.Role(Counts.FollowerRole),"no follower double count");
  });
  Test("Crossbowmen split out of the free archer count",()=>{
   var m=Managers.Inst;var c=Actor<Archer>(m);var archer=c.gameObject.GetComponent<Archer>();Settle();
   Eq(1,Counts.Role(Counts.ArcherRole),"plain archer counted as hunter");Eq(0,Counts.Role(Counts.CrossbowmanRole),"no crossbowman yet");
   archer.IsCrossbow=true;Read(3);
   Eq(0,Counts.Role(Counts.ArcherRole),"crossbowman leaves the hunter count");Eq(1,Counts.Role(Counts.CrossbowmanRole),"crossbowman counted separately");Eq(1,Total(),"no lost units");
   var k=Actor<Knight>(m).gameObject.GetComponent<Knight>();archer._knight=k;Read(4);
   Eq(1,Counts.Role(Counts.FollowerRole),"squad crossbowman stays in the follower row");Eq(0,Counts.Role(Counts.CrossbowmanRole),"follower precedence over the crossbow split");
   archer._knight=null;archer.IsCrossbow=false;Read(5);
   Eq(1,Counts.Role(Counts.ArcherRole),"demotion restores the plain hunter row");
  });
  Test("Tower occupancy excludes free archers and crossbowmen while preserving career priority",()=>
  {
   var m=Managers.Inst;
   var archer=Actor<Archer>(m).gameObject.GetComponent<Archer>();
   var crossbow=Actor<Archer>(m).gameObject.GetComponent<Archer>();crossbow.IsCrossbow=true;
   var knight=Actor<Knight>(m).gameObject.GetComponent<Knight>();
   var follower=Actor<Archer>(m).gameObject.GetComponent<Archer>();follower._knight=knight;follower.IsCrossbow=true;
   var musketeer=Actor<Archer>(m).gameObject.GetComponent<Archer>();musketeer._knight=knight;MusketeerIdentity.Bind(musketeer);
   var shield=Actor<Archer>(m).gameObject.GetComponent<Archer>();shield._knight=knight;
   MusketeerIdentity.Bind(shield);HeavyShieldIdentity.Bind(shield.gameObject);
   var slot=new GuardSlot();
   foreach(var archerCareer in new[]{follower,musketeer,shield})
   {archerCareer.inGuardSlot=true;archerCareer._guardSlot=slot;}
   Settle();
   int scans=m.kingdom._characters.Enumerations;
   Eq(1,Counts.Role(Counts.ArcherRole),"ground archer");
   Eq(1,Counts.Role(Counts.CrossbowmanRole),"ground crossbowman");
   int time=3;
   foreach(var (inGuardSlot,guardSlot) in new[]{(true,(GuardSlot)null),(false,slot),(true,slot)})
   {
    archer.inGuardSlot=crossbow.inGuardSlot=inGuardSlot;
    archer._guardSlot=crossbow._guardSlot=guardSlot;
    Eq(true,Read(time++),"sample while occupied");
    Eq(0,Counts.Role(Counts.ArcherRole),"tower archer excluded");
    Eq(0,Counts.Role(Counts.CrossbowmanRole),"tower crossbowman excluded");
    Eq(1,Counts.Role(Counts.HeavyShieldRole),"shield precedes all archer states");
    Eq(1,Counts.Role(Counts.MusketeerRole),"musketeer precedes follower and tower states");
    Eq(1,Counts.Role(Counts.FollowerRole),"follower precedes tower and crossbow states");
    archer.inGuardSlot=crossbow.inGuardSlot=false;
    archer._guardSlot=crossbow._guardSlot=null;
    Eq(true,Read(time++),"sample after exit");
    Eq(1,Counts.Role(Counts.ArcherRole),"archer returns to ground");
    Eq(1,Counts.Role(Counts.CrossbowmanRole),"crossbowman returns to ground");
   }
   Eq(scans,m.kingdom._characters.Enumerations,"tower state uses the cached roster");
  });
  Test("Berserker leader tag, flag, and untagged actors split from ordinary berserkers",()=>
  {
   var m=Managers.Inst;
   var ordinary=Actor<Berserker>(m).gameObject.GetComponent<Berserker>();ordinary.gameObject.tag="Berserker";
   var taggedLeader=Actor<Berserker>(m).gameObject;taggedLeader.tag="BerserkerLeader";
   var flaggedLeader=Actor<Berserker>(m).gameObject.GetComponent<Berserker>();
   flaggedLeader.gameObject.tag="Berserker";flaggedLeader.isLeader=true;
   Actor<Berserker>(m).gameObject.GetComponent<Berserker>().isLeader=true;
   Actor<Berserker>(m);
   Settle();
   int scans=m.kingdom._characters.Enumerations;
   Eq(2,Counts.Role(Counts.BerserkerRole),"ordinary tagged and untagged actors");
   Eq(3,Counts.Role(Counts.BerserkerLeaderRole),"tagged leader and both flag paths");
   ordinary.isLeader=true;
   Eq(true,Read(3),"sample after promotion in place");
   Eq(1,Counts.Role(Counts.BerserkerRole),"promoted actor leaves the ordinary row");
   Eq(4,Counts.Role(Counts.BerserkerLeaderRole),"promoted actor enters the leader row");
   Eq(5,Total(),"every actor counts once");
   Eq(scans,m.kingdom._characters.Enumerations,"no rebuild on flag change");
  });
  Test("Musketeer identity binds and unbinds after delayed seeds without rebuilding or double counting",()=>
  {
   var m=Managers.Inst;var c=Actor<Archer>(m);var archer=c.gameObject.GetComponent<Archer>();Settle();
   int scans=m.kingdom._characters.Enumerations,components=c.gameObject.ComponentReads,reads=MusketeerIdentity.Reads;
   MusketeerIdentity.Bind(archer);Read(2.1f);Eq(reads,MusketeerIdentity.Reads,"no per-frame identity query");
   Eq(1,Counts.Role(Counts.ArcherRole),"prior complete snapshot retained");Read(3);
   Eq(0,Counts.Role(Counts.ArcherRole),"marked actor removed from archers");Eq(1,Counts.Role(Counts.MusketeerRole),"late identity promoted");Eq(1,Total(),"no duplicate actor");
   MusketeerIdentity.Unbind(archer);Read(4);Eq(1,Counts.Role(Counts.ArcherRole),"identity removal restores archer");Eq(0,Counts.Role(Counts.MusketeerRole),"musketeer removed");
   Eq(scans,m.kingdom._characters.Enumerations,"no rebuild for either identity transition");Eq(components,c.gameObject.ComponentReads,"cached archer avoids component searches");
  });
  Test("Delayed confirmed identity survives shop disable and known pause",()=>
  {
   var m=Managers.Inst;var c=Actor<Archer>(m);var archer=c.gameObject.GetComponent<Archer>();MusketeerIdentity.Bind(archer);MusketeerIdentity.Ready=false;
   Settle();Eq(0,Counts.Role(Counts.MusketeerRole),"unconfirmed identity omitted");MusketeerIdentity.Ready=true;Read(3);
   Eq(false,ModConfig.MusketeerShopEnabled.Value,"shop disabled");Eq(1,Counts.Role(Counts.MusketeerRole),"confirmed career independent of shop flag");
   m.game.state=Game.State.Menu;Read(4);Eq(1,Counts.Role(Counts.MusketeerRole),"pause retains confirmed population");
   ModConfig.MusketeerShopEnabled.Value=true;Read(5);ModConfig.MusketeerShopEnabled.Value=false;Read(6);
   Eq(1,Counts.Role(Counts.MusketeerRole),"turning shop off retains profession");Eq(0,Counts.Role(Counts.ArcherRole),"no archer duplicate");
  });
  Test("Musketeer death inactive pool reuse and foreign layer exclude stale careers",()=>
  {
   var m=Managers.Inst;var c=Actor<Archer>(m);var archer=c.gameObject.GetComponent<Archer>();MusketeerIdentity.Bind(archer);Settle();
   c._damageable.isDead=true;Read(3);Eq(0,Total(),"dead musketeer excluded");c._damageable.isDead=false;c.gameObject.activeInHierarchy=false;Read(4);Eq(0,Total(),"pooled inactive excluded");
   MusketeerIdentity.Unbind(archer);c.gameObject.activeInHierarchy=true;Counts.NotifyRosterChanged();Read(5);
   Eq(0,Counts.Role(Counts.MusketeerRole),"pool life no stale career");Eq(1,Counts.Role(Counts.ArcherRole),"reused ordinary archer counted once");
   MusketeerIdentity.Bind(archer);Read(6);c.transform.parent=new GameObject().transform;Read(7);Eq(0,Total(),"foreign layer excluded");
   c.transform.parent=m.world.gameLayer;c.gameObject.scene=new(){handle=99};Read(8);Eq(0,Total(),"foreign scene excluded");
  });
  Test("World switch clears former musketeer and only counts newly confirmed current-world identities",()=>
  {
   var m=Managers.Inst;var c=Actor<Archer>(m);var old=c.gameObject.GetComponent<Archer>();MusketeerIdentity.Bind(old);Settle();
   m.world=new();var next=Actor<Archer>(m).gameObject.GetComponent<Archer>();Read(2.1f);
   Eq(0,Counts.Role(Counts.MusketeerRole),"old island profession absent");Eq(1,Counts.Role(Counts.ArcherRole),"new island ordinary actor");
   c.transform.parent=m.world.gameLayer;Counts.NotifyRosterChanged();Read(3.1f);Eq(0,Counts.Role(Counts.MusketeerRole),"foreign identity not exposed even when attached");
   MusketeerIdentity.Bind(next);Read(4.1f);Eq(1,Counts.Role(Counts.MusketeerRole),"new current identity confirmed");Eq(1,Counts.Role(Counts.ArcherRole),"old unknown actor remains ordinary archer");
  });
  Test("Online authority does not manufacture unsupported musketeer recognition and clients remain unavailable",()=>
  {
   var m=Managers.Inst;var a=Actor<Archer>(m).gameObject.GetComponent<Archer>();MusketeerIdentity.Bind(a);MusketeerIdentity.Online=true;
   Read(0);Eq(0,Counts.Role(Counts.MusketeerRole),"online registry does not expose career");Eq(1,Counts.Role(Counts.ArcherRole),"native host archer rule preserved");
   NetworkBigBoss.HasWorldAuth=false;m.game.state=Game.State.NetworkClientPlaying;Read(1);Eq(false,Counts.Ready,"client not ready");Eq(true,Counts.ClientUnavailable,"existing client boundary");
  });
  Test("All eight component professions, unknown NPC exclusion and stale Peasant names",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);Actor<Archer>(m);Actor<Farmer>(m);Actor<Pikeman>(m);
   Actor<Ninja>(m).gameObject.GetComponent<Ninja>()._isFisher=true;Actor<Berserker>(m);Actor<Peasant>(m);Actor<Beggar>(m);Unknown(m);
   Eq(true,Read(0),"ready");for(int i=0;i<8;i++)Eq(1,Counts.Role(i),"role "+i);Eq(8,Total(),"no unknown default villager");
  });
  Test("Original eight indices knight styles and native archer subclasses stay unchanged beside musketeer",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);Actor<Archer>(m);Actor<Farmer>(m);Actor<Pikeman>(m);Actor<Ninja>(m);Actor<Berserker>(m);Actor<Peasant>(m);Actor<Beggar>(m);
   // Ordinary crossbow/hero appearance does not provide a confirmed musketeer identity.
   Actor<Archer>(m).gameObject.name="Crossbowman";Actor<Archer>(m).gameObject.name="HeroArcher";
   MusketeerIdentity.Bind(Actor<Archer>(m).gameObject.GetComponent<Archer>());
   var k=Actor<Knight>(m).gameObject.GetComponent<Knight>();k.Style=3;k.Resolved=true;
   MusketeerIdentity.Bind(k.gameObject.AddComponent<Archer>());Read(0);
   Eq(15,Counts.RoleCount,"contiguous role array");Eq(8,Counts.MusketeerRole,"musketeer slot unchanged");Eq(9,Counts.FollowerRole,"follower role unchanged");Eq(10,Counts.SquireRole,"squire role unchanged");Eq(11,Counts.CrossbowmanRole,"crossbowman slot unchanged");Eq(12,Counts.HeavyShieldRole,"shield role appended");Eq(13,Counts.JavelinThrowerRole,"javelin role appended");Eq(14,Counts.BerserkerLeaderRole,"leader role appended");Eq(15,Counts.KnightRole,"separate knight sentinel");
   for(int i=0;i<8;i++)Eq(i==1?3:1,Counts.Role(i),"preserved role "+i);
   Eq(1,Counts.Role(Counts.MusketeerRole),"only original archer entry reclassified");Eq(1,Counts.Knights,"knight precedence retained");Eq(1,Counts.Style(3),"Greek style retained");Eq(12,Total(),"exclusive complete total");
  });
  Test("Component precedence is exclusive, including Beggar before Peasant and Knight before Berserker",()=>
  {
   var m=Managers.Inst;
   Actor<Knight>(m).gameObject.AddComponent<Berserker>();Actor<Berserker>(m).gameObject.AddComponent<Ninja>();
   Actor<Ninja>(m).gameObject.AddComponent<Pikeman>();Actor<Pikeman>(m).gameObject.AddComponent<Farmer>();
   Actor<Farmer>(m).gameObject.AddComponent<Archer>();Actor<Archer>(m).gameObject.AddComponent<Worker>();
   Actor<Worker>(m).gameObject.AddComponent<Beggar>();Actor<Beggar>(m).gameObject.AddComponent<Peasant>();Actor<Peasant>(m);
   Read(0);for(int i=0;i<8;i++)Eq(1,Counts.Role(i),"exclusive role "+i);Eq(1,Counts.Knights,"knight priority");Eq(9,Total(),"one role per GO");
  });
  Test("Native Character and GameObject identities both deduplicate roster aliases",()=>
  {
   var m=Managers.Inst;var c=Actor<Worker>(m);m.kingdom._characters.Items.Add(c);
   var sameGo=c.gameObject.AddComponent<Character>();sameGo._damageable=c._damageable;m.kingdom._characters.Items.Add(sameGo);
   var samePointer=Actor<Worker>(m);samePointer.Pointer=c.Pointer;
   Read(0);Eq(1,Counts.Role(0),"deduplicated worker");
  });
  Test("Dead inactive outside-layer and outside-scene entries are excluded",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);Actor<Worker>(m)._damageable.isDead=true;
   Actor<Worker>(m).gameObject.activeInHierarchy=false;Actor<Worker>(m).transform.parent=new GameObject().transform;
   Actor<Worker>(m).gameObject.scene=new(){handle=99};Read(0);Eq(1,Counts.Role(0),"only current live actor");
  });
  Test("Cached active death and parent changes update each second without roster enumeration",()=>
  {
   var m=Managers.Inst;var c=Actor<Worker>(m);Settle();int scans=m.kingdom._characters.Enumerations;
   c._damageable.isDead=true;Read(2.1f);Eq(1,Counts.Role(0),"sample interval preserves known count");Read(3);Eq(0,Counts.Role(0),"death observed");
   c._damageable.isDead=false;c.gameObject.activeInHierarchy=false;Read(4);Eq(0,Counts.Role(0),"inactive excluded");
   c.gameObject.activeInHierarchy=true;c.transform.parent=null;Read(5);Eq(0,Counts.Role(0),"detached excluded");
   c.transform.parent=m.world.gameLayer;Read(6);Eq(1,Counts.Role(0),"active current-layer actor returns");Eq(scans,m.kingdom._characters.Enumerations,"no steady roster traversal");
  });
  Test("Damageable component fallback is captured once and not queried in stable samples",()=>
  {
   var m=Managers.Inst;var c=Actor<Worker>(m);c._damageable=null;Settle();int reads=c.gameObject.ComponentReads;
   for(int i=3;i<30;i++)Read(i);Eq(1,Counts.Role(0),"component fallback alive");Eq(reads,c.gameObject.ComponentReads,"no stable component searches");
  });
  Test("Javelin tag counts a live actor without stealing an existing profession",()=>
  {
   var m=Managers.Inst;var javelin=Unknown(m);javelin.gameObject.tag="JavelinThrower";
   var archer=Actor<Archer>(m);archer.gameObject.tag="JavelinThrower";Unknown(m);
   Read(0);Eq(1,Counts.Role(13),"native javelin row");Eq(1,Counts.Role(Counts.ArcherRole),"existing profession wins");
   Eq(true,javelin.gameObject.ComponentReads<=1,"native javelin only checks Archer");
   Eq(1,archer.gameObject.ComponentReads,"Archer confirmation is reused by the roster");
   Eq(2,Total(),"unknown actor excluded");javelin._damageable.isDead=true;Read(3);
   Eq(0,Counts.Role(13),"dead javelin thrower excluded");
  });
  Test("Native tags confirm their own component and a mismatched tag uses component precedence",()=>
  {
   var m=Managers.Inst;
   var tagged=new (Character Actor,string Tag)[]{
    (Actor<Worker>(m),"Worker"),(Actor<Archer>(m),"Archer"),(Actor<Farmer>(m),"Farmer"),
    (Actor<Pikeman>(m),"Pikeman"),(Actor<Ninja>(m),"Ninja"),(Actor<Berserker>(m),"Berserker"),
    (Actor<Peasant>(m),"Peasant"),(Actor<Beggar>(m),"Beggar")
   };
   foreach(var item in tagged)item.Actor.gameObject.tag=item.Tag;
   var mislabeled=Actor<Knight>(m);mislabeled.gameObject.tag="Worker";mislabeled.gameObject.AddComponent<Berserker>();
   Read(0);
   for(int i=0;i<tagged.Length;i++){
    Eq(1,Counts.Role(i),"native role "+i);
    Eq(1,tagged[i].Actor.gameObject.ComponentReads,"single component confirmation for "+tagged[i].Tag);
   }
   Eq(1,Counts.Knights,"mismatch preserves knight precedence");
  });
  Test("All six knight worlds plus unresolved remain separate and late style resolves from cache",()=>
  {
   var m=Managers.Inst;for(int i=0;i<6;i++){var k=Actor<Knight>(m).gameObject.GetComponent<Knight>();k.Style=i;k.Resolved=true;}
   var late=Actor<Knight>(m).gameObject.GetComponent<Knight>();Settle();Eq(7,Counts.Knights,"knight total");Eq(1,Counts.UnknownKnights,"unresolved visible");
   for(int i=0;i<6;i++)Eq(1,Counts.Style(i),"world "+i);int scans=m.kingdom._characters.Enumerations;
   late.Style=3;late.Resolved=true;Read(3);Eq(2,Counts.Style(3),"late Greek style");Eq(0,Counts.UnknownKnights,"unknown cleared");Eq(scans,m.kingdom._characters.Enumerations,"style refresh uses cached Knight");
  });
  Test("Resolved out-of-range knight style is unknown rather than Medieval",()=>
  {
   var k=Actor<Knight>(Managers.Inst).gameObject.GetComponent<Knight>();k.Style=8;k.Resolved=true;Read(0);
   Eq(1,Counts.UnknownKnights,"unknown index");Eq(0,Counts.Style(0),"no Medieval fallback");
  });
  Test("Steady frames perform at most one cached sample per second and never rebuild",()=>
  {
   var m=Managers.Inst;Actor<Archer>(m);Settle();int scans=m.kingdom._characters.Enumerations;long version=Counts.Version;
   for(int i=1;i<50;i++)Read(2+i*.01f);Eq(version,Counts.Version,"no subsecond sample");
   for(int i=3;i<80;i++)Read(i);Eq(scans,m.kingdom._characters.Enumerations,"bounded startup scans only");Eq(3,scans,"initial plus two delayed seeds");
   Eq(version,Counts.Version,"unchanged samples keep the published version");
  });
  Test("Dirty roster updates add remove and pooled reclassification without restock enabled",()=>
  {
   var m=Managers.Inst;var worker=Actor<Worker>(m);Settle();m.kingdom._characters.Items.Remove(worker);Actor<Farmer>(m);
   Counts.NotifyRosterChanged();Counts.NotifyRosterChanged();Read(3);Eq(0,Counts.Role(0),"removed worker");Eq(1,Counts.Role(2),"added farmer");Eq(false,ModConfig.AutoRestockWorkersEnabled.Value,"restock stays disabled");
   m.kingdom._characters.Items.Add(worker);worker.gameObject.AddComponent<Ninja>();Counts.NotifyRosterChanged();Read(4);
   Eq(1,Counts.Role(4),"same pooled identity reclassified");Eq(0,Counts.Role(0),"no stale worker count");
  });
  Test("Late components after AddCharacter are picked up by bounded delayed seeds",()=>
  {
   var m=Managers.Inst;var c=Unknown(m);Read(0);Eq(0,Total(),"unknown initially omitted");
   c.gameObject.AddComponent<Worker>();Read(1);Eq(1,Counts.Role(0),"late worker recognized");
   Read(2);int scans=m.kingdom._characters.Enumerations;for(int i=3;i<20;i++)Read(i);Eq(scans,m.kingdom._characters.Enumerations,"delayed retries stop");
  });
  Test("Dirty roster preserves last complete snapshot until next sample without HUD flicker",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);Settle();int scans=m.kingdom._characters.Enumerations;
   Actor<Worker>(m);Counts.NotifyRosterChanged();Eq(true,Read(2.5f),"known snapshot stays ready");Eq(1,Counts.Role(0),"previous complete count retained");
   Eq(scans,m.kingdom._characters.Enumerations,"dirty waits for next second");Read(3);Eq(2,Counts.Role(0),"next sample publishes fresh count");
   Read(4);Read(5);Read(6);
   Eq(scans+1,m.kingdom._characters.Enumerations,"a roster notification triggers exactly one rebuild");
  });
  Test("Unchanged population keeps HUD text references and version across samples",()=>
  {
   Actor<Worker>(Managers.Inst);Settle();
   Time.unscaledTime=10;PopulationHud.Tick();PopulationHud.Draw();
   string[] text=GUI.Labels.Select(label=>label.Text).ToArray();
   Eq(true,text.Contains("工匠  1"),"initial HUD text");
   long countsVersion=Counts.Version,hudVersion=PopulationHud.Version;
   for(int time=11;time<=13;time++){
    Eq(true,Read(time),"count sampled");
    GUI.Labels.Clear();PopulationHud.Tick();PopulationHud.Draw();
    Eq(countsVersion,Counts.Version,"same counts version");
    Eq(hudVersion,PopulationHud.Version,"same HUD version");
    Eq(text.Length,GUI.Labels.Count,"same number of labels");
    for(int i=0;i<text.Length;i++)Eq(true,ReferenceEquals(text[i],GUI.Labels[i].Text),"cached label "+i);
   }
  });
  Test("Late parent attachment is recognized from the cached Entry",()=>
  {
   var m=Managers.Inst;var c=Actor<Archer>(m);c.transform.parent=null;Settle();Eq(0,Counts.Role(1),"not attached yet");
   int scans=m.kingdom._characters.Enumerations;c.transform.parent=m.world.gameLayer;Read(3);Eq(1,Counts.Role(1),"late parent admitted");Eq(scans,m.kingdom._characters.Enumerations,"no reseed needed");
  });
  Test("Missing live damageable hides data and retries to recover",()=>
  {
   var m=Managers.Inst;var c=Unknown(m);c.gameObject.AddComponent<Worker>();c._damageable=null;
   // The normal helper added a damageable fallback; create a distinct incomplete actor instead.
   m.kingdom._characters.Items.Clear();var go=new GameObject();go.transform.parent=m.world.gameLayer;
   var incomplete=go.AddComponent<Character>();go.AddComponent<Worker>();m.kingdom._characters.Items.Add(incomplete);
   Eq(false,Read(0),"missing liveness hides overlay");Eq(false,Counts.Ready,"not a trustworthy zero");
   incomplete._damageable=go.AddComponent<Damageable>();Eq(false,Read(.5f),"one second backoff");Eq(true,Read(1),"retry recovered");Eq(1,Counts.Role(0),"recovered worker");
  });
  Test("Roster fault retries are bounded and a new event unlocks recovery",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);m.kingdom._characters.ThrowEnumeration=true;
   Eq(false,Read(0),"first fault");for(int i=1;i<10;i++)Read(i*.05f);Eq(1,m.kingdom._characters.Enumerations,"fault backoff");
   Read(1);Read(2);for(int i=3;i<20;i++)Read(i);Eq(3,m.kingdom._characters.Enumerations,"three attempts then latch");Eq(false,Counts.Ready,"hidden after persistent fault");
   m.kingdom._characters.ThrowEnumeration=false;Counts.NotifyRosterChanged();Eq(true,Read(20),"event recovers");Eq(1,Counts.Role(0),"fresh trustworthy count");
  });
  Test("Partial roster exceptions do not publish partial totals",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);Actor<Archer>(m);m.kingdom._characters.ThrowAfter=1;
   Eq(false,Read(0),"partial enumeration rejected");Eq(false,Counts.Ready,"no partial publication");
   m.kingdom._characters.ThrowAfter=-1;Read(1);Eq(2,Total(),"complete retry publishes both");
  });
  Test("Cached native identity changes cannot keep an old actor counted",()=>
  {
   var m=Managers.Inst;var c=Actor<Worker>(m);Settle();c.Pointer=(IntPtr)987654;Read(3);Eq(0,Counts.Role(0),"changed wrapper identity rejected");
   Counts.NotifyRosterChanged();Read(4);Eq(1,Counts.Role(0),"explicit roster event admits new identity");
  });
  Test("New scene handle and new layer immediately replace old island population",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);Settle();m.world.gameLayer.gameObject.scene=new(){handle=88};
   Eq(true,Read(2.1f),"scene switch bypasses old sample timer");Eq(0,Counts.Role(0),"old scene actors excluded");
   m.world.gameLayer=new GameObject().transform;Actor<Farmer>(m);Read(2.2f);Eq(0,Counts.Role(0),"old layer excluded");Eq(1,Counts.Role(2),"new layer actor");
  });
  Test("New kingdom or world identity reseeds before one second expires",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);Read(0);m.kingdom=new();Actor<Archer>(m);Read(.1f);Eq(0,Counts.Role(0),"new kingdom drops old roster");Eq(1,Counts.Role(1),"new kingdom roster");
   m.world=new();Actor<Farmer>(m);Read(.2f);Eq(0,Counts.Role(1),"old world layer gone");Eq(1,Counts.Role(2),"new world population");
  });
  Test("Known paused world retains counts while loading and fresh menu clear them",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);Read(0);m.game.state=Game.State.Menu;Eq(true,Read(.1f),"pause retains known world");Eq(1,Counts.Role(0),"paused count");
   m.game.state=Game.State.Loading;Eq(false,Read(.2f),"loading clears");Eq(false,Counts.Ready,"loading hidden");m.game.state=Game.State.Menu;Eq(false,Read(.3f),"fresh menu cannot adopt stale world");
   m.game.state=Game.State.Playing;Eq(true,Read(.4f),"playing resumes");Eq(1,Counts.Role(0),"host count");
  });
  Test("Client empty native roster is explicitly unavailable instead of a ready zero snapshot",()=>
  {
   var m=Managers.Inst;m.game.state=Game.State.NetworkClientPlaying;NetworkBigBoss.HasWorldAuth=false;
   Eq(false,Read(0),"client never ready");Eq(true,Counts.ClientUnavailable,"client limitation exposed");Eq(0,m.kingdom._characters.Enumerations,"client roster never used");
   for(int i=1;i<10;i++)Read(i);Eq(0,m.kingdom._characters.Enumerations,"no client retries or false zero publication");
   m.game.state=Game.State.Loading;Read(10);Eq(false,Counts.ClientUnavailable,"loading clears notice state");
  });
  Test("Host to client clears cached numbers and regained authority immediately reseeds",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);Read(0);Eq(1,Counts.Role(0),"host worker");
   NetworkBigBoss.HasWorldAuth=false;m.game.state=Game.State.NetworkClientPlaying;Read(.1f);
   Eq(false,Counts.Ready,"old host snapshot cleared immediately");Eq(true,Counts.ClientUnavailable,"notice replaces host numbers");Eq(0,Counts.Role(0),"old worker number inaccessible");Eq(0,Counts.Knights,"no stale knight totals");
   m.kingdom._characters.Items.Clear();Actor<Farmer>(m);NetworkBigBoss.HasWorldAuth=true;m.game.state=Game.State.Playing;
   Eq(true,Read(.2f),"host regain bypasses old sample timer");Eq(false,Counts.ClientUnavailable,"notice removed");Eq(1,Counts.Role(2),"fresh host roster seeded");Eq(0,Counts.Role(0),"no old worker");
  });
  Test("Disable releases roster and re-enable rebuilds without consulting restock",()=>
  {
   var m=Managers.Inst;Actor<Worker>(m);Read(0);Eq(false,Read(.1f,false),"disabled");Eq(false,Counts.Ready,"hidden");m.kingdom._characters.Items.Clear();Actor<Ninja>(m);
   Eq(true,Read(.2f),"re-enabled");Eq(0,Counts.Role(0),"old count gone");Eq(1,Counts.Role(4),"new count shown");
  });
  Test("HUD Draw uses cached text, inherits font chain, and only paints on Repaint",()=>
  {
   Actor<Worker>(Managers.Inst);PopulationHud.Tick();int scans=Managers.Inst.kingdom._characters.Enumerations;
   Event.current.type=EventType.Layout;PopulationHud.Draw();Eq(0,GUI.Labels.Count,"layout does not draw");Event.current.type=EventType.MouseDown;PopulationHud.Draw();Eq(0,GUI.Labels.Count,"input does not draw");
   Event.current.type=EventType.Repaint;PopulationHud.Draw();Eq(50,GUI.Labels.Count,"25 labels with shadows, unknown omitted");
   Eq("本岛人数",GUI.Labels[1].Text,"scope title");Eq(54f,GUI.Labels[1].Rect.y,"title above roster");
   Eq("工匠  1",GUI.Labels[3].Text,"cached worker label");Eq(16f,GUI.Labels[3].Rect.x,"left position");Eq(76f,GUI.Labels[3].Rect.y,"top position");
   Eq(GUI.skin.label.FontChain,GUI.Labels[1].Style.FontChain,"native CJK font chain inherited");Eq(15,GUI.Labels[1].Style.fontSize,"font size");Eq(scans,Managers.Inst.kingdom._characters.Enumerations,"Draw never enumerates");
  });
  Test("HUD unknown knight adds a fourth style row and independent display switch hides it",()=>
  {
   Actor<Knight>(Managers.Inst);PopulationHud.Tick();PopulationHud.Draw();Eq(52,GUI.Labels.Count,"unknown extra label");Eq(true,GUI.Labels.Any(x=>x.Text=="待识别  1"),"unknown text");
   GUI.Labels.Clear();ModConfig.ShowPopulationHud.Value=false;PopulationHud.Tick();PopulationHud.Draw();Eq(0,GUI.Labels.Count,"disabled HUD hidden");Eq(false,Counts.Ready,"disabled counts clear");
  });
  Test("Ordinary berserkers and leaders draw separate counts without HUD label collisions",()=>
  {
   var m=Managers.Inst;MusketeerIdentity.Bind(Actor<Archer>(m).gameObject.GetComponent<Archer>());Actor<Knight>(m);
   Actor<Berserker>(m);
   for(int i=0;i<2;i++)Actor<Berserker>(m).gameObject.tag="BerserkerLeader";
   PopulationHud.Tick();PopulationHud.Draw();var labels=GUI.Labels.Where((_,i)=>i%2==1).ToList();
   Eq(26,labels.Count,"complete layout including unresolved knight");
   Eq(116f,labels.Single(x=>x.Text=="狂战士  1").Rect.y,"ordinary berserker keeps the third profession row");
   Eq(156f,labels.Single(x=>x.Text=="火枪手  1").Rect.y,"fifth profession row");
   Eq(196f,labels.Single(x=>x.Text=="宝石盾卫  0").Rect.y,"seventh profession row");
   Eq(196f,labels.Single(x=>x.Text=="标枪兵  0").Rect.y,"javelin fills the seventh profession row");
   Eq(216f,labels.Single(x=>x.Text=="狂战士队长  2").Rect.y,"leader occupies the eighth profession row");
   Eq(242f,labels.Single(x=>x.Text=="骑士  1").Rect.y,"knight below all professions");
   Eq(262f,labels.Single(x=>x.Text=="中世纪  0").Rect.y,"styles below knight");
   Eq(302f,labels.Single(x=>x.Text=="埃及  0").Rect.y,"Egypt in third style row");
   Eq(322f,labels.Single(x=>x.Text=="待识别  1").Rect.y,"unresolved gets a fourth style row");
   Eq(348f,labels.Single(x=>x.Text=="火药桶  0").Rect.y,"ammo after unresolved");
   for(int i=0;i<labels.Count;i++)for(int j=i+1;j<labels.Count;j++)
   {
    var a=labels[i].Rect;var b=labels[j].Rect;
    Eq(false,a.x<b.x+b.width&&b.x<a.x+a.width&&a.y<b.y+b.height&&b.y<a.y+a.height,"labels do not overlap");
   }
  });
  Test("Resolved HUD leaves only three rows between the knight summary and ammo",()=>
  {
   var knight=Actor<Knight>(Managers.Inst).gameObject.GetComponent<Knight>();knight.Style=5;knight.Resolved=true;
   PopulationHud.Tick();PopulationHud.Draw();var labels=GUI.Labels.Where((_,i)=>i%2==1).ToList();
   Eq(302f,labels.Single(x=>x.Text=="埃及  1").Rect.y,"Egypt style drawn");
   Eq(false,labels.Any(x=>x.Text.StartsWith("待识别")),"no unresolved row");
   Eq(328f,labels.Single(x=>x.Text=="火药桶  0").Rect.y,"ammo moves up when the fourth style row is empty");
  });
  Test("Client HUD paints only title and unavailable notice and clears notice on disable",()=>
  {
   Managers.Inst.game.state=Game.State.NetworkClientPlaying;NetworkBigBoss.HasWorldAuth=false;
   PopulationHud.Tick();PopulationHud.Draw();Eq(4,GUI.Labels.Count,"two text labels plus shadows only");Eq("本岛人数",GUI.Labels[1].Text,"client scope title");
   Eq("联机客机人数暂不可用",GUI.Labels[3].Text,"client limitation text");Eq(330f,GUI.Labels[3].Rect.width,"notice has full width");
   GUI.Labels.Clear();ModConfig.ShowPopulationHud.Value=false;PopulationHud.Tick();PopulationHud.Draw();Eq(0,GUI.Labels.Count,"disabled notice hidden");Eq(false,Counts.ClientUnavailable,"disabled state cleared");
  });
  Test("Disabling HUD or whole mod resets cache without touching Managers singleton",()=>
  {
   foreach(bool wholeMod in new[]{false,true})
   {
    Managers.ThrowInst=false;ModConfig.Enabled.Value=ModConfig.ShowPopulationHud.Value=true;Actor<Worker>(Managers.Inst);PopulationHud.Tick();Eq(true,Counts.Ready,"enabled HUD ready");
    if(wholeMod)ModConfig.Enabled.Value=false;else ModConfig.ShowPopulationHud.Value=false;
    Managers.ThrowInst=true;int reads=Managers.InstReads;PopulationHud.Tick();Eq(reads,Managers.InstReads,"disabled does not read singleton");Eq(false,Counts.Ready,"disabled clears known roster");
   }
   Managers.ThrowInst=false;
  });
  Test("HUD global GUI state restores on successful and failing draw",()=>
  {
   Actor<Worker>(Managers.Inst);PopulationHud.Tick();
   var skin=GUI.skin;var color=new Color(.1f,.2f,.3f,.4f);var content=new Color(.3f,.4f,.5f,.6f);var background=new Color(.6f,.7f,.8f,.9f);var matrix=new Matrix4x4{sx=7,sy=8};
   foreach(bool fail in new[]{false,true})
   {
    GUI.color=color;GUI.contentColor=content;GUI.backgroundColor=background;GUI.matrix=matrix;GUI.enabled=false;GUI.changed=true;GUI.depth=123;GUI.ThrowLabel=fail;
    PopulationHud.Draw();Eq(skin,GUI.skin,"skin restored");Eq(color,GUI.color,"color restored");Eq(content,GUI.contentColor,"content restored");Eq(background,GUI.backgroundColor,"background restored");Eq(matrix,GUI.matrix,"matrix restored");Eq(false,GUI.enabled,"enabled restored");Eq(true,GUI.changed,"changed restored");Eq(123,GUI.depth,"depth restored");
   }
  });
  Test("HUD scales within narrow screen bounds",()=>
  {
   Time.unscaledTime=100;Actor<Worker>(Managers.Inst);PopulationHud.Tick();Screen.width=160;Screen.height=100;PopulationHud.Draw();Eq(true,GUI.Labels.Count>0,"narrow layout drawn");
   foreach(var label in GUI.Labels){Eq(true,label.Rect.x*label.Matrix.sx>=0,"left inside screen");Eq(true,(label.Rect.x+label.Rect.width)*label.Matrix.sx<=Screen.width,"right inside screen");}
  });
  Test("HUD singleton faults back off and disable still resets immediately during retry delay",()=>
  {
   Actor<Worker>(Managers.Inst);PopulationHud.Tick();Eq(true,Counts.Ready,"initial cache");
   Managers.ThrowInst=true;PopulationHud.Tick();int reads=Managers.InstReads;
   Time.unscaledTime=.5f;PopulationHud.Tick();Eq(reads,Managers.InstReads,"no subsecond singleton retries");
   ModConfig.ShowPopulationHud.Value=false;PopulationHud.Tick();Eq(false,Counts.Ready,"disable overrides backoff and clears cache");Eq(reads,Managers.InstReads,"no singleton access on disable");
   Managers.ThrowInst=false;
  });
  Test("Ammo HUD refreshes without population changes and automatic buying stays off",()=>
  {
   Time.unscaledTime=100;Actor<Farmer>(Managers.Inst);SiegeAmmoCounts.Barrels=7;SiegeAmmoCounts.FireAmmo=9;
   PopulationHud.Tick();PopulationHud.Draw();Eq(true,GUI.Labels.Any(x=>x.Text=="火药桶  7"),"barrel total");Eq(true,GUI.Labels.Any(x=>x.Text=="希腊火弹药  9"),"tower total");
   var initialText=GUI.Labels.Select(x=>x.Text).ToArray();
   int created=GUIContent.CreatedCount,sets=GUIContent.TextSetCount;
   GUI.Labels.Clear();PopulationHud.Draw();
   Eq(0,GUI.StringLabelCalls,"all HUD draws use the GUIContent overload");
   Eq(created,GUIContent.CreatedCount,"unchanged repaint creates no content");
   Eq(sets,GUIContent.TextSetCount,"unchanged repaint never sets text");
   Eq(true,initialText.SequenceEqual(GUI.Labels.Select(x=>x.Text)),"unchanged repaint draws the same text");
   long version=Counts.Version;GUI.Labels.Clear();SiegeAmmoCounts.Barrels=6;Time.unscaledTime=100.1f;
   PopulationHud.Tick();PopulationHud.Draw();Eq(version,Counts.Version,"population version unchanged");
   Eq(created,GUIContent.CreatedCount,"barrel change reuses content");
   Eq(sets+1,GUIContent.TextSetCount,"barrel change sets only one slot for both passes");
   Eq(true,initialText.Select(text=>text=="火药桶  7"?"火药桶  6":text).SequenceEqual(GUI.Labels.Select(x=>x.Text)),"both passes draw the exact new barrel text and all other labels are unchanged");
   Eq(false,ModConfig.AutoRestockCatapultBarrelsEnabled.Value,"HUD never enables purchase");
   GUI.Labels.Clear();SiegeAmmoCounts.Ready=false;PopulationHud.Tick();PopulationHud.Draw();Eq(true,GUI.Labels.Any(x=>x.Text=="火药桶  —"),"unavailable is not fake zero");
  });
  Test("Hiding HUD retains ammo cache demand for active automatic restock",()=>
  {
   Time.unscaledTime=200;ModConfig.ShowPopulationHud.Value=false;ModConfig.AutoRestockFireTowerAmmoEnabled.Value=true;
   PopulationHud.Tick();Eq(true,SiegeAmmoCounts.LastEnabled,"auto still needs cache");PopulationHud.Draw();Eq(0,GUI.Labels.Count,"HUD hidden");
   ModConfig.Enabled.Value=false;PopulationHud.Tick();Eq(false,SiegeAmmoCounts.LastEnabled,"whole mod disables demand");
  });
  Test("Crossbow row shows waiting then the real count keyed by recompute state",()=>{
   var m=Managers.Inst;var c=Actor<Archer>(m);var archer=c.gameObject.GetComponent<Archer>();
   PatchRoles_Crossbowman.RecomputeState=CrossbowRecomputeState.Waiting;
   Time.unscaledTime=2; // 越过上个用例遗留的 1s 故障退避门
   PopulationHud.Tick();PopulationHud.Draw();
   Eq(true,GUI.Labels.Any(x=>x.Text=="弩手  等待重算"),"waiting row instead of a premature zero");
   archer.IsCrossbow=true;Read(3);
   long version=Counts.Version;
   GUI.Labels.Clear();PatchRoles_Crossbowman.RecomputeState=CrossbowRecomputeState.Completed;
   PopulationHud.Tick();PopulationHud.Draw();
   Eq(true,GUI.Labels.Any(x=>x.Text=="弩手  1"),"completed row shows the real count");
   Eq(version,Counts.Version,"state switch re-rendered without a population version change");
   GUI.Labels.Clear();PatchRoles_Crossbowman.RecomputeState=CrossbowRecomputeState.Failed;
   PopulationHud.Tick();PopulationHud.Draw();
   Eq(true,GUI.Labels.Any(x=>x.Text=="弩手  1（部分未完成）"),"failed row keeps the real count plus a short mark");
   GUI.Labels.Clear();PatchRoles_Crossbowman.RecomputeState=CrossbowRecomputeState.Disabled;
   PopulationHud.Tick();PopulationHud.Draw();
   Eq(true,GUI.Labels.Any(x=>x.Text=="弩手  1"),"disabled row is a plain real count");
  });
  Test("Paused world keeps the waiting row and the init state untouched",()=>{
   var m=Managers.Inst;var c=Actor<Archer>(m);c.gameObject.GetComponent<Archer>().IsCrossbow=true;
   PatchRoles_Crossbowman.RecomputeState=CrossbowRecomputeState.Waiting;
   Time.unscaledTime=2; // 越过上个用例遗留的 1s 故障退避门
   PopulationHud.Tick();PopulationHud.Draw();
   Eq(true,GUI.Labels.Any(x=>x.Text=="弩手  等待重算"),"waiting shown before pause");
   m.game.state=Game.State.Menu;Time.unscaledTime=3;
   GUI.Labels.Clear();PopulationHud.Tick();PopulationHud.Draw();
   Eq(true,GUI.Labels.Any(x=>x.Text=="弩手  等待重算"),"pause alone never advances the waiting row");
   Eq(CrossbowRecomputeState.Waiting,PatchRoles_Crossbowman.RecomputeState,"display never rewrites the init state");
   Eq(1,Counts.Role(Counts.CrossbowmanRole),"paused counts stay real");
  });
  Test("Purchased shield has one dedicated row and preserves the native actor total",()=>{
   var m=Managers.Inst;var shield=Actor<Archer>(m);Actor<Archer>(m);Settle();
   Eq(2,Counts.Role(Counts.ArcherRole),"ordinary baseline");
   HeavyShieldIdentity.Bind(shield.gameObject);Read(3);
   Eq(1,Counts.Role(Counts.ArcherRole),"shield leaves archer row");Eq(1,Counts.Role(Counts.HeavyShieldRole),"shield row");Eq(2,Total(),"exact actor total");
   PopulationHud.Tick();PopulationHud.Draw();Eq(true,GUI.Labels.Any(x=>x.Text=="宝石盾卫  1"),"player sees shield count");
   shield._damageable.isDead=true;Read(4);Eq(0,Counts.Role(Counts.HeavyShieldRole),"dead shield no longer counted");Eq(1,Total(),"living native actor retained");
  });
  Console.WriteLine($"RESULT: {passed} passed, {failed} failed");Environment.ExitCode=failed==0?0:1;
 }
}
