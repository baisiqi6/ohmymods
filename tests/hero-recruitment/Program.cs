using System.Reflection;
using System.Collections;
using System.Text;
using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    static int passed;
    static string Root=Path.Combine(Path.GetTempPath(),"kem-hero-recruitment-"+Guid.NewGuid().ToString("N"));
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);passed++;}
    static string H(string value)=>HeroRecruitmentArchive.Hash(value,"test");
    static HeroPurchaseReceipt Receipt(int side,string id="native-1")=>new(){Id=Guid.NewGuid(),Side=side,NativeId=id};
    static void Main()
    {
        Directory.CreateDirectory(Root);
        try { ArchiveTests(); RuntimeTests(); BoardingLifecycle(); SeatDisplayTests(); SlotIdentityTests(); ContextTests(); DisjointPaidHistory(); FailedDisjointLoad(); DisjointHistoryGuards(); DisjointHistoryMutations(); NativeLoadLifecycle(); DisjointHistoryDiskChanges(); DisjointHistoryWriteGuards(); DisjointHistoryReentryAfterWriteFailure(); DisjointHistoryScale(); DisjointHistoryNestedLoad(); DisjointRollbackForward(); Console.WriteLine($"PASS {passed} assertions (synthetic fixtures; production recruitment runtime and archive)"); }
        finally {Directory.Delete(Root,true);}
    }
    static void ArchiveTests()
    {
        var archive=new HeroRecruitmentArchive();var left=Receipt(-1);var right=Receipt(1,"native-2");
        Check(archive.Record(H("island1"), H("paid"), new[]{left,right}, HeroRecruitmentArchive.HashKindLegacy, true),"two seats accepted");
        Check(archive.TryGet(H("island1"),H("paid"),out var snap)&&snap.Seats.Count==2,"exact restore");
        Check(!archive.TryGet(H("island2"),H("paid"),out _),"other island isolated");
        Check(!archive.TryGet(H("island1"),H("vanilla-resave"),out _),"vanilla resave no guessed restore");
        Check(archive.LatestReservations(H("island1")).Count==2,"unknown source conservatively retains prepared purchases");
        Check(archive.ConfirmBaseline(H("island1"), H("paid"), new[]{left,right}, HeroRecruitmentArchive.HashKindLegacy, true),"native load confirms baseline");
        Check(archive.LatestReservations(H("island1")).Count==2&&archive.LatestReservations(H("island1")).All(x=>x.NativeId==""),"mismatch retains confirmed seats without owner guess");
        Check(!archive.Record(H("island1"), H("paid"), new[]{left}, HeroRecruitmentArchive.HashKindLegacy, true),"same snapshot conflicting purchase forbidden");
        Check(!archive.Record(H("island1"), H("duplicate-side"), new[]{left,Receipt(-1,"other")}, HeroRecruitmentArchive.HashKindLegacy, true),"duplicate side rejected");
        Check(!archive.Record(H("island1"), H("duplicate-owner"), new[]{left,Receipt(1)}, HeroRecruitmentArchive.HashKindLegacy, true),"duplicate native owner rejected");
        var duplicate=left.Copy();duplicate.Side=1;duplicate.NativeId="x";
        Check(!archive.Record(H("island1"), H("duplicate-guid"), new[]{left,duplicate}, HeroRecruitmentArchive.HashKindLegacy, true),"duplicate GUID rejected");
        Check(archive.Record(H("island1"), H("death"), Array.Empty<HeroPurchaseReceipt>(), HeroRecruitmentArchive.HashKindLegacy, true),"empty snapshot clears dead seats");
        var decoded=HeroRecruitmentArchive.Decode(archive.Encode(),out bool future);
        Check(!future&&decoded.TryGet(H("island1"),H("death"),out var empty)&&empty.Seats.Count==0,"empty death state roundtrip");
        Check(decoded.Encode().SequenceEqual(archive.Encode()),"deterministic encoding");
        for(int i=0;i<12;i++)Check(archive.Record(H("island1"), H("history"+i), new[]{left}, HeroRecruitmentArchive.HashKindLegacy, true),"history append");
        Check(archive.Scopes[H("island1")].Count==8,"bounded snapshot history");
        Check(archive.TryGet(H("island1"),H("paid"),out _),"confirmed baseline not evicted by uncommitted history");
        Check(archive.Record(H("islandX"), H("paid"), new[]{left}, HeroRecruitmentArchive.HashKindLegacy, true),"second scope recorded");
        string ctx=HeroRecruitmentArchive.ContextKey("global-v35",1,0,1);
        Check(archive.EnsureContext(ctx,H("island1"),true),"context registered to its first epoch");
        Check(archive.EnsureContext(ctx,H("islandX"),true)&&archive.Contexts[ctx].Epochs.Count==2,"confirmed generation appends an epoch");
        Check(archive.Contexts[ctx].Active==H("islandX"),"newest epoch is active");
        Check(archive.EnsureContext(ctx,H("island1"),false)&&archive.Contexts[ctx].Active==H("island1"),"older epoch rollback switches active");
        Check(archive.Contexts[ctx].Epochs.SequenceEqual(new[]{H("island1"),H("islandX")}),"newer epoch kept for rollback");
        Check(!archive.EnsureContext(ctx,H("island2"),false)&&!archive.EnsureContext(ctx,H("island2"),true),"epoch without a recorded scope refused");
        Check(!archive.EnsureContext(ctx,"not-a-hash",true),"invalid context key refused");
        Check(archive.Record(H("islandZ"),H("paid"),new[]{left},HeroRecruitmentArchive.HashKindLegacy,true),"third scope recorded");
        Check(archive.EnsureContext(HeroRecruitmentArchive.ContextKey("global-v35",1,0,2),H("islandZ"),false),"other land is an independent context");
        var contextRoundtrip=HeroRecruitmentArchive.Decode(archive.Encode(),out _);
        Check(contextRoundtrip.Contexts[ctx].Active==H("island1")&&contextRoundtrip.Contexts[ctx].Epochs.Count==2,"contexts roundtrip");
        // Provenance and hash function are part of a snapshot's identity, and epochs are single-owner.
        Check(!archive.Record(H("islandX"),H("paid"),new[]{left},HeroRecruitmentFingerprint.Kind,true),"same hash with a different kind refused");
        Check(!archive.Record(H("islandX"),H("paid"),new[]{left},HeroRecruitmentArchive.HashKindLegacy,false),"same hash with different provenance refused");
        Check(archive.Record(H("islandY"),H("paid"),new[]{left},HeroRecruitmentFingerprint.Kind,false),"kind-2 snapshot accepted");
        Check(archive.TryGet(H("islandY"),H("paid"),out var kinded)&&kinded.HashKind==HeroRecruitmentFingerprint.Kind&&!kinded.LegacyV1,"kind-2 provenance roundtrip");
        Check(!archive.EnsureContext(HeroRecruitmentArchive.ContextKey("global-v35",1,0,3),H("island1"),true),"epoch owned by another context is never migrated");
        string capContext=HeroRecruitmentArchive.ContextKey("global-v35",1,0,4);
        for(int i=0;i<HeroRecruitmentArchive.MaxEpochs;i++)
        {
            string scope=HeroRecruitmentArchive.NewScope();
            Check(archive.Record(scope,H("cap"),Array.Empty<HeroPurchaseReceipt>(),HeroRecruitmentArchive.HashKindLegacy,true),"cap scope recorded");
            Check(archive.EnsureContext(capContext,scope,true),"cap epoch registered");
        }
        string extra=HeroRecruitmentArchive.NewScope();
        Check(archive.Record(extra,H("cap"),Array.Empty<HeroPurchaseReceipt>(),HeroRecruitmentArchive.HashKindLegacy,true),"extra scope recorded");
        Check(!archive.EnsureContext(capContext,extra,true)&&archive.Contexts[capContext].Epochs.Count==HeroRecruitmentArchive.MaxEpochs,"epoch cap fails closed instead of dropping history");
        Check(archive.Scopes.ContainsKey(extra),"cap failure preserves every scope");
        Check(HeroRecruitmentArchive.Decode(archive.Encode(),out _).Contexts[capContext].Epochs.Count==HeroRecruitmentArchive.MaxEpochs,"capped context roundtrips");
        string valid=Encoding.UTF8.GetString(archive.Encode());
        HeroRecruitmentArchive.Decode(Encoding.UTF8.GetBytes(valid.Replace("\"schemaVersion\":2","\"schemaVersion\":3")),out future);
        Check(future,"future version detected");
        foreach(var invalid in new[]{valid.Replace("\"schemaVersion\":2","\"schemaVersion\":2,\"schemaVersion\":2"),valid.Replace("\"schemaVersion\":2","\"schemaVersion\":2,\"extra\":true"),"{}"})
        {bool rejected=false;try{HeroRecruitmentArchive.Decode(Encoding.UTF8.GetBytes(invalid),out _);}catch{rejected=true;}Check(rejected,"malformed schema rejected");}
        {bool rejected=false;try{HeroRecruitmentArchive.Decode(Encoding.UTF8.GetBytes(valid.Replace("\"contexts\":[","\"contextGroup\":[")),out _);}catch{rejected=true;}Check(rejected,"v2 without contexts rejected");}
        {bool dangling=false;try{HeroRecruitmentArchive.Decode(Encoding.UTF8.GetBytes(valid.Replace("\"epochs\":[\""+H("island1")+"\",\""+H("islandX")+"\"]","\"epochs\":[\""+H("island1")+"\",\""+new string('a',64)+"\"]")),out _);}catch{dangling=true;}Check(dangling,"epoch without a stored scope is corrupt");}
        {bool badKind=false;try{HeroRecruitmentArchive.Decode(Encoding.UTF8.GetBytes(valid.Replace("\"hashKind\":1","\"hashKind\":3")),out _);}catch{badKind=true;}Check(badKind,"unknown hash kind is corrupt");}
        {bool noKind=false;try{HeroRecruitmentArchive.Decode(Encoding.UTF8.GetBytes(valid.Replace("\"hashKind\":1,","")),out _);}catch{noKind=true;}Check(noKind,"missing hashKind is corrupt");}
        {bool noLegacy=false;try{HeroRecruitmentArchive.Decode(Encoding.UTF8.GetBytes(valid.Replace(",\"legacyV1\":true","")),out _);}catch{noLegacy=true;}Check(noLegacy,"missing legacyV1 is corrupt");}
        {var duplicateContext=System.Text.Json.Nodes.JsonNode.Parse(valid);var contexts=duplicateContext["contexts"].AsArray();var other=contexts.First(x=>x["context"].GetValue<string>()!=ctx);other["active"]=H("island1");other["epochs"]=new System.Text.Json.Nodes.JsonArray(H("island1"));bool shared=false;try{HeroRecruitmentArchive.Decode(Encoding.UTF8.GetBytes(duplicateContext.ToJsonString()),out _);}catch{shared=true;}Check(shared,"two contexts sharing an epoch is corrupt");}
        string v1Text="{\"schemaVersion\":1,\"scopes\":[{\"scope\":\""+H("only")+"\",\"baseline\":\"\",\"snapshots\":[{\"hash\":\""+H("paid")+"\",\"seats\":[{\"id\":\"11111111111111111111111111111111\",\"side\":-1,\"nativeId\":\"n1\"}]}]}]}";
        var v1Decoded=HeroRecruitmentArchive.Decode(Encoding.UTF8.GetBytes(v1Text),out bool v1Future);
        Check(!v1Future&&v1Decoded.Scopes.Count==1&&v1Decoded.Contexts.Count==0,"legacy v1 file accepted without contexts");
        string path=Path.Combine(Root,"archive.json");var missing=HeroRecruitmentArchiveStore.Load(path);
        Check(missing.Writable&&missing.Status==HeroRecruitmentArchiveStore.State.Missing,"missing archive initializable");
        Check(HeroRecruitmentArchiveStore.Save(path,missing,archive),"initial atomic save");
        var read=HeroRecruitmentArchiveStore.Load(path);Check(read.Writable,"read written archive");
        Check(!HeroRecruitmentArchiveStore.Save(path,missing,archive),"stale writer refused");
        Check(HeroRecruitmentArchiveStore.Save(path,read,archive),"replacement save makes backup");
        byte[] backup=File.ReadAllBytes(path+".bak");File.WriteAllText(path,"broken");
        var recovered=HeroRecruitmentArchiveStore.Load(path);Check(recovered.RecoveredBackup&&!recovered.Writable,"corrupt main valid backup readonly");
        Check(!HeroRecruitmentArchiveStore.Save(path,recovered,archive)&&File.ReadAllBytes(path+".bak").SequenceEqual(backup),"corrupt primary never destroys valid backup");
        File.WriteAllText(path,"{\"schemaVersion\":99,\"scopes\":[]}");
        Check(HeroRecruitmentArchiveStore.Load(path).Status==HeroRecruitmentArchiveStore.State.Unsupported,"future main not downgraded to backup");
    }

    static void Reset(bool keepFile=false)
    {
        foreach(string name in new[]{"Candidates","Islands","Logged","BoundRoots"})
        {
            object field=typeof(HeroRecruitment).GetField(name,BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
            field.GetType().GetMethod("Clear").Invoke(field,null);
        }
        foreach(string name in new[]{"_current","_load","_save"})typeof(HeroRecruitment).GetField(name,BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,null);
        typeof(HeroRecruitment).GetField("_nextSweep",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,0f);
        BepInEx.Paths.ConfigPath=Path.Combine(Root,"config");
        if(!keepFile&&Directory.Exists(BepInEx.Paths.ConfigPath))Directory.Delete(BepInEx.Paths.ConfigPath,true);
        Managers.Inst=new(){world=new(){gameLayer=new GameObject().Add(new Transform())}};
        GlobalSaveData.filename="global-v35";
        GlobalSaveData.loaded=new(){currentCampaign=1};CampaignSaveData.current=new(){CurrentIsland=new(){land=1}};
        GlobalSaveData.loaded.campaigns.Add(new CampaignSaveData());GlobalSaveData.loaded.campaigns.Add(CampaignSaveData.current);
        Place();
        HeroArcherRuntime.Enabled=true;HeroArcherRuntime.ActivateSuccess=true;HeroArcherNetwork.AllowsLocalHero=true;Time.time+=10;Time.unscaledTime+=10;
        Time.frameCount++;HeroRecruitment.Tick();
        if(!keepFile)Load("before-purchase");
    }
    // A first-visit island can still carry land == 0 when placed in a nonzero slot.
    static void Place(IslandSaveData island=null,int slot=-1)
    {
        island??=CampaignSaveData.current.CurrentIsland;
        slot=slot>=0?slot:island.land;
        var list=CampaignSaveData.current._islands;
        while(list.Count<=slot)list.Add(new IslandSaveData{land=0,isNew=false});
        list[slot]=island;
    }
    static (Character c,Archer a,Persistent p) Actor(int side,bool archer=true)
    {
        var root=new GameObject();var damage=root.Add(new Damageable());var character=root.Add(new Character{_damageable=damage});
        var a=archer?root.Add(new Archer{side=side}):null;var persistent=root.Add(new Persistent());
        root.Add(new Embarkee{_owner=character});return(character,a,persistent);
    }
    static IslandSaveData.ObjectData Record(string id)=>new(){uniqueID=id,componentData2=new(){new(){name="Character",type="CharacterData"},new(){name="Archer",type="ArcherData"}}};
    static void Save(string json,params (string id,Persistent p)[] owners)
        => Save(CampaignSaveData.current.CurrentIsland.land, json, owners);
    static void Save(int land, string json, params (string id, Persistent p)[] owners)
    {
        var island=CampaignSaveData.current.CurrentIsland;island.Json=Raw(json);island.objects=new(owners.Select(x=>Record(x.id)));
        IslandSaveData.CurrentlySavingIsland=island;IslandSaveData.isSavingGame=true;
        var capture=new HeroRecruitment.SaveCapture{Campaign=1,Land=land,Challenge=0};
        foreach(var pair in owners)capture.Capture(pair.p,pair.id);
        capture.MarkerSeen=true; // stand-in for the native UpdateSavedWithRevisions tail
        capture.Apply();IslandSaveData.CurrentlySavingIsland=null;IslandSaveData.isSavingGame=false;
    }
    // Test islands must be valid JSON: the kind-2 fingerprint refuses opaque labels exactly like the
    // real JsonUtility output it is fed at runtime.
    static string Raw(string label)=>label.Length>0&&label[0]=='{'?label:"{\"label\":\""+label+"\"}";
    static void Load(string json,params (string id,Persistent p)[] owners)
    {
        var island=CampaignSaveData.current.CurrentIsland;island.Json=Raw(json);island.isNew=false;island.objects=new(owners.Select(x=>Record(x.id)));
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(island);
        for(int i=0;i<owners.Length;i++)capture.Capture(island.objects[i],owners[i].p);
        capture.End(true);
    }
    static HeroRecruitmentArchive Disk()=>HeroRecruitmentArchiveStore.Load(HeroRecruitment.ArchivePath).Archive;
    // issue #153 re-baseline: once the native wallet holds rights, the prefs-embedded archive is
    // the operative one; the sidecar is a historical mirror.
    static HeroRecruitmentArchive NativeDisk()
    {
        GlobalSaveData.loaded.prefs.contents.TryGetValue("KingdomEnhancedMod_HeroRights_v1",out var stored);
        using var doc=System.Text.Json.JsonDocument.Parse(stored);
        return HeroRecruitmentArchive.Decode(Convert.FromBase64String(doc.RootElement.GetProperty("Archive").GetString()),out _);
    }
    static void Generate(int land,string json)
    {
        CampaignSaveData.current.CurrentIsland=new(){land=land,isNew=true,playTimeDays=0,Json=Raw(json)};Place();
        var virgin=new HeroRecruitment.VirginCapture();virgin.Begin(CampaignSaveData.current);virgin.Complete(CampaignSaveData.current);
    }
    static void RecycleHook(GameObject root,float delay,bool nativeRecycled,bool postfix=true)
    {
        var type=typeof(HeroRecruitment).GetNestedType("DespawnPatch",BindingFlags.NonPublic);
        object[] args={root,delay,null};
        type.GetMethod("Before",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);
        if(nativeRecycled)root.activeInHierarchy=false;
        if(postfix)type.GetMethod("After",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new[]{args[2]});
    }
    static void BoardingLifecycle()
    {
        foreach (bool initiallyEnabled in new[] { false, true })
        {
            Reset();
            var hero=Actor(-1);var ordinary=Actor(1);
            var protectedUnit=hero.a._embarkee;var normalUnit=ordinary.a._embarkee;
            var boat=new GameObject().Add(new Embarkable());
            protectedUnit.enabled=initiallyEnabled;
            HeroRecruitment.Observe(hero.a);
            Check(HeroRecruitment.TryPurchase(out _),"paid boarding lifecycle fixture");
            Check(!protectedUnit.enabled,"purchased embarkee initially unavailable");

            // OnEnable can redistribute immediately, before the next recruitment sweep.
            void Bell(Embarkee e)
            {
                if (HeroBoardingPolicy.AssignmentScore(e, 5)>=100000) return;
                if (!HeroBoardingPolicy.BlocksTarget(e,boat)) e.SetEmbarkableTarget(boat,0);
                if (!HeroBoardingPolicy.BlocksEmbark(e)) e.Embark();
            }
            protectedUnit.Enabling=Bell;
            protectedUnit.enabled=true;
            Bell(normalUnit);
            Check(protectedUnit.EmbarkableTarget==null&&!protectedUnit.IsEmbarked&&normalUnit.IsEmbarked,
                "synchronous enable and the bell cannot board a hero or block an ordinary archer");
            Check(HeroBoardingPolicy.AssignmentScore(protectedUnit,5)==100000
                && HeroBoardingPolicy.AssignmentScore(normalUnit,5)==5,
                "reassignment rejects the paid archer before taking a slot from a native unit");
            Check(HeroBoardingPolicy.BlocksTarget(protectedUnit,boat)&&HeroBoardingPolicy.BlocksEmbark(protectedUnit),
                "direct knight target and embark paths are guarded independently of the registrar");
            Check(!HeroBoardingPolicy.BlocksTarget(protectedUnit,null),"native null-target cleanup remains legal");
            Time.frameCount++;Time.unscaledTime+=3;
            HeroRecruitment.Tick();
            Check(!protectedUnit.enabled&&HeroRecruitment.IsPurchased(hero.a),"native re-enable is re-borrowed without losing the receipt");
            hero.c._damageable.Die();
            Check(protectedUnit.enabled&&!HeroBoardingPolicy.BlocksEmbark(protectedUnit),"release returns this life to the last native enabled value");
        }

        Reset();
        var preDisabled=Actor(-1);
        var disabled=preDisabled.a._embarkee;
        disabled.enabled=false;
        HeroRecruitment.Observe(preDisabled.a);
        Check(HeroRecruitment.TryPurchase(out _),"pre-disabled paid fixture");
        disabled.EmbarkableTarget=new GameObject().Add(new Embarkable());
        Time.frameCount++;Time.unscaledTime+=3;
        HeroRecruitment.Tick();
        Check(disabled.EmbarkableTarget==null&&!disabled.enabled,"native cleanup clears a stale target on a disabled hero");
        preDisabled.c._damageable.Die();
        Check(!disabled.enabled,"never restores a disable it did not own");

        Reset();
        var saved=Actor(-1);
        HeroRecruitment.Observe(saved.a);
        Check(HeroRecruitment.TryPurchase(out _),"saved hero fixture");
        Save("board-paid",("hero-record",saved.p));
        Reset(true);
        var rebound=Actor(-1);
        var unrelated=Actor(1);
        var island=CampaignSaveData.current.CurrentIsland;
        island.Json=Raw("board-paid");island.isNew=false;island.objects=new(new[]{Record("hero-record")});
        var savedBoat=new GameObject().Add(new Embarkable());
        var pop=PopBegin(island);
        Check(!HeroBoardingPolicy.BlocksTarget(rebound.a._embarkee,savedBoat),"unbound receipt never guesses a passenger");
        ((HeroRecruitment.LoadCapture)pop[1]).Capture(island.objects[0],rebound.p);
        Check(HeroBoardingPolicy.BlocksTarget(rebound.a._embarkee,savedBoat)
            &&HeroBoardingPolicy.AssignmentScore(rebound.a._embarkee,5)==100000
            &&!HeroBoardingPolicy.BlocksTarget(unrelated.a._embarkee,savedBoat),
            "exact saved binding is protected before load finalization");
        // Native ApplyData assigns the stored target directly, then calls Embark.
        rebound.a._embarkee.EmbarkableTarget=savedBoat;
        if (!HeroBoardingPolicy.BlocksEmbark(rebound.a._embarkee)) rebound.a._embarkee.Embark();
        Check(HeroBoardingPolicy.AssignmentScore(rebound.a._embarkee,5)==5,
            "already embarked save data is not forcibly disembarked by the score policy");
        PopEnd(pop,true);
        Check(HeroRecruitment.IsPurchased(rebound.a)&&rebound.a._embarkee.IsEmbarked&&rebound.a._embarkee.enabled,
            "loading keeps a prior real passenger and its paid identity intact");
        // Desktop's native score asks the Archer eligibility getter before our score postfix.
        int nativeScore=HeroBoardingPolicy.BlocksCanEmbark(rebound.a)?100000:5;
        Check(HeroBoardingPolicy.AssignmentScore(rebound.a._embarkee,nativeScore)==5,
            "a restored passenger survives the next ordinary redistribution");
        Check(HeroBoardingPolicy.BlocksTarget(rebound.a._embarkee,new GameObject().Add(new Embarkable())),
            "preserving an old passenger does not permit a new target");

        var demoted=Actor(0,false);
        var transfer=new HeroRecruitment.ReplacementCapture();
        transfer.Begin(rebound.c);
        transfer.Complete(demoted.c);
        var paidCareer=demoted.c.GetComponent<Embarkee>();
        Check(HeroBoardingPolicy.AssignmentScore(paidCareer,5)==100000&&HeroBoardingPolicy.BlocksEmbark(paidCareer),
            "a paid non-Archer successor is protected by career, not appearance or Archer getter");
        Check(HeroBoardingPolicy.AssignmentScore(unrelated.a._embarkee,5)==5,
            "the unrelated native unit keeps its score");
    }

    static void RuntimeTests()
    {
        Reset();var a=Actor(-1);var b=Actor(1);HeroRecruitment.Observe(a.a);HeroRecruitment.Observe(b.a);
        Check(!HeroRecruitment.IsPurchased(a.a)&&HeroRecruitment.CanPurchase,"old free selection not migrated");
        HeroArcherRuntime.ActivateSuccess=false;
        Check(!HeroRecruitment.TryPurchase(out _)&&!HeroRecruitment.IsPurchased(a.a)&&HeroRecruitment.CanPurchase,"failed visual activation rolls back purchase and seat");
        HeroArcherRuntime.ActivateSuccess=true;
        byte[] zeroBaseline=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        int coins=20;Check(HeroRecruitment.TryPurchase(out _),"first native shop recruitment");coins-=8;
        Check(coins==12,"native 8 coin payment represented outside purchase logic");
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(zeroBaseline),"purchase does not bind old snapshot or write archive");
        var first=HeroRecruitment.IsPurchased(a.a)?a:b;var second=HeroRecruitment.IsPurchased(a.a)?b:a;
        int fixedSide=HeroRecruitment.SeatSide(first.a);
        HeroArcherRuntime.Enabled=false;
        Check(HeroRecruitment.IsPurchased(first.a)&&!HeroRecruitment.CanPurchase,"switch off retains purchase blocks charges");
        HeroArcherRuntime.Enabled=true;Check(HeroRecruitment.IsPurchased(first.a),"switch on restores purchased actor");
        first.a.gameObject.activeInHierarchy=false;
        Time.frameCount++;Time.time+=3;Time.unscaledTime+=3;HeroRecruitment.Tick();
        Check(!HeroRecruitment.IsPurchased(first.a),"temporary inactive hero suspends effects");
        first.a.gameObject.activeInHierarchy=true;HeroRecruitment.OnEnable(first.a);HeroRecruitment.Observe(first.a);
        Check(HeroRecruitment.IsPurchased(first.a)&&HeroRecruitment.SeatSide(first.a)==fixedSide,"same owner temporary enable preserves paid identity and seat");
        first.a.Recruitable=false;first.a.side=-fixedSide;
        Check(HeroRecruitment.IsPurchased(first.a)&&HeroRecruitment.SeatSide(first.a)==fixedSide,"tower embark side changes do not change receipt");
        first.a.Recruitable=true;
        Check(HeroRecruitment.TryPurchase(out _),"other side second purchase");
        Check(!HeroRecruitment.CanPurchase&&!HeroRecruitment.TryPurchase(out _),"two seats prevents repeated charge");
        // A native role replacement has a new root and later pools the previous root.
        var peasant=Actor(0,false);var transfer=new HeroRecruitment.ReplacementCapture();transfer.Begin(first.c);transfer.Complete(peasant.c);
        HeroRecruitment.OnPoolDespawn(first.c.gameObject);
        Check(!HeroRecruitment.IsPurchased(first.a)&&!HeroRecruitment.CanPurchase,"equipment loss retains full seat count");
        Save("paid-and-demoted",("demoted",peasant.p),("second",second.p));
        var file=HeroRecruitmentArchiveStore.Load(HeroRecruitment.ArchivePath);
        Check(file.Status==HeroRecruitmentArchiveStore.State.Valid,"paid demoted hero saved");
        var rows=file.Archive.Scopes.Single().Value[0].Seats;
        Check(rows.Count==2&&rows.Any(x=>x.NativeId=="demoted"),"nonarcher successor persisted by exact native ID");
        var promoted=Actor(-fixedSide);transfer=new();transfer.Begin(peasant.c);transfer.Complete(promoted.c);HeroRecruitment.OnPoolDespawn(peasant.c.gameObject);
        Check(HeroRecruitment.IsPurchased(promoted.a)&&HeroRecruitment.SeatSide(promoted.a)==fixedSide,"pickup bow restores exact successor and fixed side");
        RecycleHook(promoted.c.gameObject,1,false);Check(HeroRecruitment.IsPurchased(promoted.a),"delayed recycle only schedules, preserves identity");
        RecycleHook(promoted.c.gameObject,0,false);Check(HeroRecruitment.IsPurchased(promoted.a),"recycle native guard refusal preserves identity");
        RecycleHook(promoted.c.gameObject,0,false,false);Check(HeroRecruitment.IsPurchased(promoted.a),"throw before native completion preserves identity");
        RecycleHook(promoted.c.gameObject,0,true);promoted.c.gameObject.activeInHierarchy=true;HeroRecruitment.OnEnable(promoted.a);HeroRecruitment.Observe(promoted.a);
        Check(!HeroRecruitment.IsPurchased(promoted.a)&&!HeroRecruitment.CanPurchase,"unproven pool reuse reserves without inheritance");
        byte[] originalArchive=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        for(int i=0;i<10;i++)Save("unresolved-"+i,("other",second.p));
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(originalArchive),"unresolved saves preserve provable origin history");
        Check(HeroRecruitment.StatusText.Contains("待恢复"),"unresolved seat explained in status");
        // Exact reload restores native owner mapping including a saved demotion.
        Reset(true);var loadedPeasant=Actor(0,false);var loadedOther=Actor((int)second.a.side);
        Load("paid-and-demoted",("demoted",loadedPeasant.p),("second",loadedOther.p));
        Check(HeroRecruitment.IsPurchased(loadedOther.a),"exact saved archer restored");
        var promotedAgain=Actor(-fixedSide);transfer=new();transfer.Begin(loadedPeasant.c);transfer.Complete(promotedAgain.c);
        Check(HeroRecruitment.IsPurchased(promotedAgain.a)&&HeroRecruitment.SeatSide(promotedAgain.a)==fixedSide,"saved peasant later restores hero");
        promotedAgain.c._damageable.Die();HeroRecruitment.Observe(promotedAgain.a);var replacement=Actor(fixedSide);HeroRecruitment.Observe(replacement.a);
        Check(HeroRecruitment.CanPurchase&&!HeroRecruitment.IsPurchased(promotedAgain.a),"confirmed death releases only its seat");
        Check(HeroRecruitment.HasFallenSeat(fixedSide)&&!HeroRecruitment.HasFallenSeat(-fixedSide),"only confirmed dead side receives torn banner feedback");
        Check(HeroRecruitment.TryPurchase(out _),"death vacancy requires fresh purchase");
        Check(!HeroRecruitment.HasFallenSeat(fixedSide),"successful new purchase replaces torn banner");
        Reset(true);var mismatch=Actor(-1);Load("vanilla-resave",("demoted",mismatch.p));HeroRecruitment.Observe(mismatch.a);
        Check(!HeroRecruitment.IsPurchased(mismatch.a)&&!HeroRecruitment.CanPurchase,"vanilla mismatch reserves seats never guesses owner");
        CampaignSaveData.current.CurrentIsland=new(){land=2};Place();Time.frameCount++;HeroRecruitment.Tick();var islandTwo=Actor(-1);HeroRecruitment.Observe(islandTwo.a);
        // issue #153 re-baseline: a Tick-created state (no load this session) now runs the real native
        // gate first and reads native-unavailable/待确认 until the island actually loads.
        Check(!HeroRecruitment.CanPurchase&&HeroRecruitment.StatusText.Contains("待确认"),"new island before its first load stays purchase-gated");
        Load("island-two-before-purchase",("free",islandTwo.p));
        Check(HeroRecruitment.CanPurchase,"other island not locked by unrelated old seats");
        Reset();var unsaved=Actor(-1);HeroRecruitment.Observe(unsaved.a);Check(HeroRecruitment.TryPurchase(out _),"unsaved purchase");
        Reset(true);var reloaded=Actor(-1);Load("before-purchase",("native",reloaded.p));HeroRecruitment.Observe(reloaded.a);
        Check(!HeroRecruitment.IsPurchased(reloaded.a)&&HeroRecruitment.CanPurchase,"8 coins and purchase both rollback with unsaved native session");
        Reset();var notCommitted=Actor(-1);HeroRecruitment.Observe(notCommitted.a);Check(HeroRecruitment.TryPurchase(out _),"purchase before simulated disk failure");
        for(int i=0;i<12;i++)Save("prepared-not-committed-"+i,("paid",notCommitted.p));
        var pendingArchive=HeroRecruitmentArchiveStore.Load(HeroRecruitment.ArchivePath).Archive;
        string scope=pendingArchive.Scopes.Keys.Single();
        Check(pendingArchive.TryGet(scope,pendingArchive.Baselines[scope],out var baseline)&&baseline.Seats.Count==0&&baseline.HashKind==HeroRecruitmentFingerprint.Kind,"zero native baseline survives twelve uncommitted saves");
        Reset(true);var oldDiskActor=Actor(-1);Load("before-purchase",("free",oldDiskActor.p));HeroRecruitment.Observe(oldDiskActor.a);
        Check(!HeroRecruitment.IsPurchased(oldDiskActor.a)&&HeroRecruitment.CanPurchase,"native disk failure reload does not lock unpaid old snapshot");
        Reset();var paidBeforeVanilla=Actor(-1);HeroRecruitment.Observe(paidBeforeVanilla.a);Check(HeroRecruitment.TryPurchase(out _),"purchase before native then vanilla save");
        Save("native-paid-before-vanilla",("paid",paidBeforeVanilla.p));
        Reset(true);var vanillaUnknown=Actor(-1);Load("vanilla-new-hash-without-mod-paid-reload",("paid",vanillaUnknown.p));HeroRecruitment.Observe(vanillaUnknown.a);
        Check(!HeroRecruitment.IsPurchased(vanillaUnknown.a)&&!HeroRecruitment.CanPurchase&&HeroRecruitment.StatusText.Contains("待恢复"),"unknown vanilla resave reserves unconfirmed paid history without guessing");
        Reset();var freshForOnline=Actor(-1);HeroRecruitment.Observe(freshForOnline.a);
        HeroArcherNetwork.AllowsLocalHero=false;Check(!HeroRecruitment.CanPurchase&&!HeroRecruitment.TryPurchase(out _),"online no purchase");
        HeroArcherNetwork.AllowsLocalHero=true;
        Directory.CreateDirectory(Path.GetDirectoryName(HeroRecruitment.ArchivePath));File.WriteAllText(HeroRecruitment.ArchivePath,"{\"schemaVersion\":99,\"scopes\":[]}");
        Check(!HeroRecruitment.TryPurchase(out _),"future archive appearing during play blocks purchase");
        Check(File.ReadAllText(HeroRecruitment.ArchivePath).Contains("99"),"unsupported archive left untouched");
        Reset();CampaignSaveData.current.CurrentIsland=new(){land=7};Place();Time.frameCount++;HeroRecruitment.Tick();
        var newIslandArcher=Actor(-1);HeroRecruitment.Observe(newIslandArcher.a);
        Check(!HeroRecruitment.CanPurchase,"virgin island before native apply not initialized");
        var virgin=new HeroRecruitment.VirginCapture();virgin.Begin(CampaignSaveData.current);
        Check(!HeroRecruitment.CanPurchase,"virgin prefix alone cannot enable charge");
        virgin.Complete(CampaignSaveData.current);
        Check(HeroRecruitment.CanPurchase,"successful native new-island apply enables shop without restart");
        Check(HeroRecruitment.TryPurchase(out _),"first native generated island purchase");
        var repeatVirgin=new HeroRecruitment.VirginCapture();repeatVirgin.Begin(CampaignSaveData.current);repeatVirgin.Complete(CampaignSaveData.current);
        Check(HeroRecruitment.IsPurchased(newIslandArcher.a),"repeated virgin callback cannot erase a paid receipt");
        CampaignSaveData.current.CurrentIsland=new(){land=8,isNew=false};Place();Time.frameCount++;HeroRecruitment.Tick();
        var oldIslandArcher=Actor(-1);HeroRecruitment.Observe(oldIslandArcher.a);virgin=new();virgin.Begin(CampaignSaveData.current);virgin.Complete(CampaignSaveData.current);
        Check(!HeroRecruitment.CanPurchase,"existing island is not treated as virgin");
        Reset();var reusedPointer=Actor(-1);HeroRecruitment.Observe(reusedPointer.a);Check(HeroRecruitment.TryPurchase(out _),"purchase before pointer reuse test");
        reusedPointer.c.gameObject.InstanceId+=100000;
        HeroRecruitment.OnEnable(reusedPointer.a);HeroRecruitment.Observe(reusedPointer.a);
        Check(!HeroRecruitment.IsPurchased(reusedPointer.a)&&!HeroRecruitment.CanPurchase,"native pointer reuse with different GameObject identity never inherits purchase");
    }

    static void SeatDisplayTests()
    {
        Reset();HeroRecruitment.Tick();var left=Actor(-1);HeroRecruitment.Observe(left.a);
        Check(HeroRecruitment.GetShopSeatState(0)==HeroShopSeatState.Unavailable,"invalid side is unavailable");
        Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Available,"left-only candidate shows left available");
        Check(HeroRecruitment.GetShopSeatState(1)==HeroShopSeatState.Unavailable,"left-only candidate never marks right available");
        left.a.Recruitable=false;
        Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Unavailable,"temporarily ineligible free archer does not advertise stock");
        left.a.Recruitable=true;HeroArcherRuntime.Enabled=false;
        Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Unavailable,"disabled empty seat unavailable");
        HeroArcherRuntime.Enabled=true;HeroArcherNetwork.AllowsLocalHero=false;
        Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Unavailable,"online display unavailable");
        HeroArcherNetwork.AllowsLocalHero=true;
        Check(HeroRecruitment.TryPurchase(out _),"buy displayed left candidate");
        left.a.Recruitable=false;left.a.gameObject.activeInHierarchy=false;
        Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Occupied,"temporary inactive/tower hero still shown as occupied");
        HeroArcherRuntime.Enabled=false;
        Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Occupied,"effect toggle off preserves occupied label");
        HeroArcherRuntime.Enabled=true;left.a.gameObject.activeInHierarchy=true;
        var right=Actor(1);HeroRecruitment.Observe(right.a);
        Check(HeroRecruitment.GetShopSeatState(1)==HeroShopSeatState.Available,"vacant right side has its own candidate");
        left.a.side=1;left.a.Recruitable=true;right.a.Recruitable=false;
        Check(HeroRecruitment.GetShopSeatState(1)==HeroShopSeatState.Unavailable,"already purchased left hero moving right is not right stock");
        right.a.Recruitable=true;RecycleHook(left.a.gameObject,0,true);
        Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Reserved,"unbound purchased side is reserved never available");
        Check(HeroRecruitment.GetShopSeatState(1)==HeroShopSeatState.Unavailable,"global unresolved owner gate blocks other-side stock");
        Reset();HeroRecruitment.Tick();right=Actor(1);HeroRecruitment.Observe(right.a);
        Check(HeroRecruitment.GetShopSeatState(1)==HeroShopSeatState.Available&&HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Unavailable,"right-only candidate does not advertise left stock");
        byte[] untouched=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        for(int i=0;i<20;i++){HeroRecruitment.GetShopSeatState(-1);HeroRecruitment.GetShopSeatState(1);}
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(untouched),"display queries never mutate archive");
        File.WriteAllText(HeroRecruitment.ArchivePath,"{\"schemaVersion\":99,\"scopes\":[]}");
        Check(!HeroRecruitment.TryPurchase(out _)&&HeroRecruitment.GetShopSeatState(1)==HeroShopSeatState.Unavailable,"read-only archive suppresses empty-side stock");
        Reset();HeroRecruitment.Tick();left=Actor(-1);HeroRecruitment.Observe(left.a);
        var global=GlobalSaveData.loaded;GlobalSaveData.loaded=null;
        Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Unavailable,"missing global context display unavailable");
        GlobalSaveData.loaded=global;Time.frameCount++;
        Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Unavailable,"query before current-frame Tick is fail-closed without hashing");
        HeroRecruitment.Tick();Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Available,"current-frame Tick enables read-only display");
        CampaignSaveData.current.CurrentIsland=new(){land=99};Place();Time.frameCount++;HeroRecruitment.Tick();left=Actor(-1);HeroRecruitment.Observe(left.a);
        Check(HeroRecruitment.GetShopSeatState(-1)==HeroShopSeatState.Unavailable,"unconfirmed island baseline never advertises stock");
    }

    static string Seats(string describe){int i=describe.IndexOf('[');return i<0?"":describe.Substring(i);}
    static string Epoch(string describe){int i=describe.IndexOf("epoch=",StringComparison.Ordinal);if(i<0)return "";i+=6;int j=describe.IndexOf(' ',i);string prefix=describe.Substring(i,j-i);return Disk().Scopes.Keys.Single(x=>x.StartsWith(prefix,StringComparison.Ordinal));}
    static string ContextOf(int campaign,int challenge,int land)=>HeroRecruitmentArchive.ContextKey(GlobalSaveData.filename,campaign,challenge,land);


    // The game recreates island.realStartDateTime on every load; identity must not follow it.
    static void ReloadIdentity()
    {
        Reset();
        var left=Actor(-1);var right=Actor(1);HeroRecruitment.Observe(left.a);HeroRecruitment.Observe(right.a);
        Check(HeroRecruitment.TryPurchase(out _)&&HeroRecruitment.TryPurchase(out _),"both seats purchased before the reload");
        Save("day0",("native-left",left.p),("native-right",right.p));
        string context=ContextOf(1,0,1);string epoch=Epoch(HeroRecruitment.DescribeForTests());
        string[] rows=Disk().Scopes[epoch][0].Seats.OrderBy(x=>x.Side).Select(x=>x.Id.ToString("N")).ToArray();
        CampaignSaveData.current.CurrentIsland.realStartDateTime=new DateTime(2026,9,2);
        var l2=Actor(-1);var r2=Actor(1);
        Load("day0",("native-left",l2.p),("native-right",r2.p));
        Check(HeroRecruitment.IsPurchased(l2.a)&&HeroRecruitment.IsPurchased(r2.a),"both paid seats restored after a reload with a recreated creation time");
        Check(Epoch(HeroRecruitment.DescribeForTests())==epoch,"reload keeps the same epoch");
        var after=Disk();
        Check(after.Contexts[context].Epochs.Count==1&&after.Contexts[context].Active==epoch,"one context, one epoch after the reload");
        Check(after.Scopes[epoch][0].Seats.OrderBy(x=>x.Side).Select(x=>x.Id.ToString("N")).SequenceEqual(rows),"reload keeps the same receipt GUIDs");
        int count=after.Scopes[epoch].Count;
        Save("day0",("native-left",l2.p),("native-right",r2.p));
        var l3=Actor(-1);var r3=Actor(1);
        Load("day0",("native-left",l3.p),("native-right",r3.p));
        Check(HeroRecruitment.IsPurchased(l3.a)&&HeroRecruitment.IsPurchased(r3.a),"repeated save/load keeps both seats");
        var repeat=Disk();
        Check(repeat.Scopes[epoch].Count==count&&repeat.Scopes[epoch][0].Seats.OrderBy(x=>x.Side).Select(x=>x.Id.ToString("N")).SequenceEqual(rows),"repeated save/load duplicates neither snapshots nor GUIDs");
    }

    // A confirmed new generation owns a fresh epoch; an older save still rolls back to its own.
    static void EpochRollback()
    {
        Reset();
        var a=Actor(-1);HeroRecruitment.Observe(a.a);
        Check(HeroRecruitment.TryPurchase(out _),"old-generation purchase");
        Save("old-generation",("old-hero",a.p));
        string context=ContextOf(1,0,1);string oldEpoch=Disk().Contexts[context].Active;
        Generate(1,"new-generation-island");
        var generated=Disk();string newEpoch=generated.Contexts[context].Active;
        Check(newEpoch!=oldEpoch&&generated.Contexts[context].Epochs.SequenceEqual(new[]{newEpoch,oldEpoch}),"new generation appends its own epoch");
        Check(generated.Scopes.ContainsKey(oldEpoch)&&generated.Scopes.ContainsKey(newEpoch),"both epoch scopes retained");
        Check(!HeroRecruitment.CanPurchase&&!HeroRecruitment.IsPurchased(a.a)&&HeroRecruitment.StatusText.Contains("加载确认"),"new generation inherits no old seat and waits for its own native baseline");
        var p2=Actor(-1);Load("old-generation",("old-hero",p2.p));
        Check(HeroRecruitment.IsPurchased(p2.a)&&HeroRecruitment.SeatSide(p2.a)==-1,"older epoch rolls back with its paid receipt");
        var rolled=Disk();
        var rolledNative=NativeDisk();
        var nativeContext=rolledNative.Contexts.Values.Single();
        Check(nativeContext.Active==oldEpoch,"rollback restores the operative native active epoch");
        Check(nativeContext.Epochs.Contains(oldEpoch),"the paid native epoch history is retained");
        Check(Disk().Contexts[context].Epochs.Contains(oldEpoch)&&Disk().Contexts[context].Epochs.Contains(newEpoch),"sidecar mirror keeps both epoch scopes for rollback");
    }

    // A native snapshot we never recorded reserves every provable seat; it must not write or charge.
    static void UnknownSnapshot()
    {
        Reset();
        var a=Actor(-1);HeroRecruitment.Observe(a.a);
        Check(HeroRecruitment.TryPurchase(out _),"purchase before an unknown native resave");
        Save("recorded",("paid-hero",a.p));
        byte[] file=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        var b=Actor(-1);
        Load("vanilla-resave",("paid-hero",b.p));
        Check(!HeroRecruitment.IsPurchased(b.a)&&!HeroRecruitment.CanPurchase,"unknown snapshot reserves the paid seat without guessing an owner");
        Check(HeroRecruitment.StatusText.Contains("待恢复")&&HeroRecruitment.DescribeForTests().Contains("unresolved=True"),"unresolved quota is explained");
        Check(Seats(HeroRecruitment.DescribeForTests()).Contains(":reserved:"),"reserved seat carries no native owner");
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(file),"unknown snapshot writes nothing");
    }

    // Two legacy epochs claiming different paid histories for the same island: never pick one blindly.
    static void ConflictingHistory()
    {
        Reset();
        string raw=Raw("conflict-island");
        string scopeA=HeroRecruitmentArchive.NewScope(),scopeB=HeroRecruitmentArchive.NewScope();
        string v1="{\"schemaVersion\":1,\"scopes\":["
            +"{\"scope\":\""+scopeA+"\",\"baseline\":\"\",\"snapshots\":[{\"hash\":\""+HeroRecruitmentArchive.Hash(raw,scopeA)+"\",\"seats\":[{\"id\":\"22222222222222222222222222222222\",\"side\":-1,\"nativeId\":\"hero-A\"}]}]},"
            +"{\"scope\":\""+scopeB+"\",\"baseline\":\"\",\"snapshots\":[{\"hash\":\""+HeroRecruitmentArchive.Hash(raw,scopeB)+"\",\"seats\":[{\"id\":\"33333333333333333333333333333333\",\"side\":1,\"nativeId\":\"hero-B\"}]}]}]}";
        File.WriteAllText(HeroRecruitment.ArchivePath,v1);
        var c1=Actor(-1);var c2=Actor(1);
        Load(raw,("hero-A",c1.p),("hero-B",c2.p));
        Check(!HeroRecruitment.IsPurchased(c1.a)&&!HeroRecruitment.IsPurchased(c2.a),"conflicting histories restore nothing");
        Check(!HeroRecruitment.CanPurchase&&HeroRecruitment.StatusText.Contains("待恢复"),"conflicting histories fail closed with the quota reserved");
        Check(HeroRecruitment.DescribeForTests().Contains("kind=conflict"),"conflict reported in the diagnostic");
        Check(File.ReadAllText(HeroRecruitment.ArchivePath)==v1,"conflicting archive is left untouched");
    }

    // Same file, other campaign / challenge / land: independent contexts, and a generation that
    // never completes must alter neither the context nor the archive.
    static void IsolationAndGeneration()
    {
        Reset();
        var a=Actor(-1);HeroRecruitment.Observe(a.a);
        Check(HeroRecruitment.TryPurchase(out _),"campaign one land one purchase");
        Save("campaign-one",("hero",a.p));
        // issue #153 re-baseline: a different campaign index means a different campaign OBJECT in the
        // real game; the native wallet keys rights by that object's private GUID, so reusing one
        // campaign object under another index is not an isolation case anymore.
        var originalCampaign=CampaignSaveData.current;
        GlobalSaveData.loaded.currentCampaign=2;
        var campaignTwo=new CampaignSaveData{CurrentIsland=new(){land=1}};GlobalSaveData.loaded.campaigns.Add(campaignTwo);
        CampaignSaveData.current=campaignTwo;Place();Time.frameCount++;
        var b=Actor(-1);Load("campaign-two",("free",b.p));HeroRecruitment.Observe(b.a);
        Check(HeroRecruitment.CanPurchase&&!HeroRecruitment.IsPurchased(b.a),"other campaign is an independent context");
        GlobalSaveData.loaded.currentCampaign=1;GlobalSaveData.loaded.currentChallenge=1;
        GlobalSaveData.loaded.challenges.Add(new CampaignSaveData());
        var challengeOne=new CampaignSaveData{CurrentIsland=new(){land=1}};GlobalSaveData.loaded.challenges.Add(challengeOne);
        CampaignSaveData.current=challengeOne;Place();Time.frameCount++;
        var c=Actor(-1);Load("challenge-one",("free",c.p));HeroRecruitment.Observe(c.a);
        Check(HeroRecruitment.CanPurchase&&!HeroRecruitment.IsPurchased(c.a),"other challenge is an independent context");
        GlobalSaveData.loaded.currentChallenge=0;CampaignSaveData.current=originalCampaign;
        CampaignSaveData.current.CurrentIsland=new(){land=2};Place();Time.frameCount++;
        var d=Actor(-1);Load("land-two",("free",d.p));HeroRecruitment.Observe(d.a);
        Check(HeroRecruitment.CanPurchase&&!HeroRecruitment.IsPurchased(d.a),"other land is an independent context");
        byte[] before=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        CampaignSaveData.current.CurrentIsland=new(){land=3,isNew=true,playTimeDays=0,Json=Raw("virgin-three")};Place();
        var virgin=new HeroRecruitment.VirginCapture();virgin.Begin(CampaignSaveData.current);
        Managers.Inst.world=new(){gameLayer=new GameObject().Add(new Transform())};
        Time.frameCount++;HeroRecruitment.Tick();
        virgin.Complete(CampaignSaveData.current);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before),"aborted generation writes nothing");
        Check(!HeroRecruitment.CanPurchase&&!Disk().Contexts.ContainsKey(ContextOf(1,0,3)),"aborted generation registers no context and no charge");
        var virgin2=new HeroRecruitment.VirginCapture();virgin2.Begin(CampaignSaveData.current);virgin2.Complete(CampaignSaveData.current);
        var e=Actor(-1);HeroRecruitment.Observe(e.a);
        Check(HeroRecruitment.CanPurchase&&Disk().Contexts.ContainsKey(ContextOf(1,0,3)),"confirmed new generation registers its epoch and can charge");
    }


    // A known context must still search unclaimed legacy scopes when its own match is a v1 empty
    // baseline: a fabricated empty epoch must never hide the paid epoch.
    static void LegacyBranches()
    {
        Reset();
        string j0=Raw("legacy-j0"),j1=Raw("legacy-j1");
        string scope651=HeroRecruitmentArchive.NewScope(),scope7035=HeroRecruitmentArchive.NewScope();
        string v1="{\"schemaVersion\":1,\"scopes\":["
            +"{\"scope\":\""+scope651+"\",\"baseline\":\"\",\"snapshots\":[{\"hash\":\""+HeroRecruitmentArchive.Hash(j0,scope651)+"\",\"seats\":[{\"id\":\"44444444444444444444444444444444\",\"side\":-1,\"nativeId\":\"hero-651\"}]}]},"
            +"{\"scope\":\""+scope7035+"\",\"baseline\":\"\",\"snapshots\":[{\"hash\":\""+HeroRecruitmentArchive.Hash(j0,scope7035)+"\",\"seats\":[]},{\"hash\":\""+HeroRecruitmentArchive.Hash(j1,scope7035)+"\",\"seats\":[{\"id\":\"55555555555555555555555555555555\",\"side\":1,\"nativeId\":\"hero-7035\"}]}]}]}";
        File.WriteAllText(HeroRecruitment.ArchivePath,v1);
        string context=ContextOf(1,0,1);
        var newest=Actor(1);Load(j1,("hero-7035",newest.p));
        Check(HeroRecruitment.IsPurchased(newest.a)&&HeroRecruitment.SeatSide(newest.a)==1,"latest paid epoch is restored under its own scope");
        Check(Disk().Contexts[context].Active==scope7035,"context pinned to the paid scope");
        var older=Actor(-1);Load(j0,("hero-651",older.p));
        Check(HeroRecruitment.IsPurchased(older.a)&&HeroRecruitment.SeatSide(older.a)==-1,"known context still recovers the older paid epoch");
        var rolled=Disk();
        Check(rolled.Contexts[context].Active==scope651&&rolled.Contexts[context].Epochs.Contains(scope7035),"older epoch becomes active and the newer one is preserved");
        var again=Actor(1);Load(j1,("hero-7035",again.p));
        Check(HeroRecruitment.IsPurchased(again.a)&&Disk().Contexts[context].Active==scope7035,"reloading the latest save restores its paid epoch");
        Check(Disk().Contexts[context].Epochs.Count==2,"both paid epochs stay in history");
    }

    // A v2-authoritative empty state beats legacy paid history for the same native snapshot: the v2
    // lineage already released that seat, so the legacy receipt must not resurrect it.
    static void AuthoritativeEmpty()
    {
        Reset();
        string raw=Raw("released-island");
        string context=ContextOf(1,0,1);
        string legacyScope=HeroRecruitmentArchive.NewScope(),v2Scope=HeroRecruitmentArchive.NewScope();
        var seeded=new HeroRecruitmentArchive();
        Check(seeded.Record(legacyScope,HeroRecruitmentArchive.Hash(raw,legacyScope),new[]{new HeroPurchaseReceipt{Id=new Guid("66666666666666666666666666666666"),Side=-1,NativeId="legacy-hero"}},HeroRecruitmentArchive.HashKindLegacy,true),"legacy paid epoch seeded");
        Check(seeded.EnsureContext(context,legacyScope,true),"legacy epoch claimed");
        Check(seeded.Record(v2Scope,HeroRecruitmentFingerprint.Hash(raw,v2Scope),Array.Empty<HeroPurchaseReceipt>(),HeroRecruitmentFingerprint.Kind,false),"authoritative empty epoch seeded");
        Check(seeded.EnsureContext(context,v2Scope,true),"authoritative epoch claimed");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,seeded.Encode());
        var actor=Actor(-1);HeroRecruitment.Observe(actor.a);
        Load(raw,("legacy-hero",actor.p));
        Check(!HeroRecruitment.IsPurchased(actor.a)&&HeroRecruitment.CanPurchase,"authoritative empty beats legacy paid and cannot resurrect the seat");
        Check(HeroRecruitment.DescribeForTests().Contains("kind=authoritative-empty")&&HeroRecruitment.DescribeForTests().Contains("v1=False"),"authoritative empty reported without v1 provenance");
        Check(Disk().Scopes.ContainsKey(legacyScope),"legacy history is preserved, just not authoritative");
    }

    // An epoch owned by one context is never a migration source for another one.
    static void OwnershipIsolation()
    {
        Reset();
        string shared=Raw("shared-island");
        string context=ContextOf(1,0,1);
        string scope=HeroRecruitmentArchive.NewScope();
        var seeded=new HeroRecruitmentArchive();
        Check(seeded.Record(scope,HeroRecruitmentArchive.Hash(shared,scope),new[]{new HeroPurchaseReceipt{Id=new Guid("77777777777777777777777777777777"),Side=-1,NativeId="owned-hero"}},HeroRecruitmentArchive.HashKindLegacy,true),"owned scope seeded");
        Check(seeded.EnsureContext(context,scope,true),"scope owned by campaign one");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,seeded.Encode());
        GlobalSaveData.loaded.currentCampaign=2;
        var other=Actor(-1);CampaignSaveData.current.CurrentIsland=new(){land=1};Place();
        Load(shared,("owned-hero",other.p));HeroRecruitment.Observe(other.a);
        Check(!HeroRecruitment.IsPurchased(other.a)&&HeroRecruitment.CanPurchase,"another context never migrates an owned epoch");
        Check(Disk().Contexts[context].Epochs.SequenceEqual(new[]{scope}),"original ownership is unchanged");
        GlobalSaveData.loaded.currentCampaign=1;CampaignSaveData.current.CurrentIsland=new(){land=1};Place();Time.frameCount++;
        var owner=Actor(-1);Load(shared,("owned-hero",owner.p));
        Check(HeroRecruitment.IsPurchased(owner.a)&&HeroRecruitment.SeatSide(owner.a)==-1,"the owning context still restores its seat");
    }

    static string Drift(string label,int play,int last,int islandTime,bool extra=false)
        =>"{\"label\":\""+label+"\",\"playTimeDays\":"+play+",\"lastPlayedTimeDays\":"+last+",\"_islandTimePlayed\":"+islandTime
          +",\"objects\":["+(extra?"{\"uniqueID\":\"changed\"}":"")+"]}";

    // v2 snapshots use the clock-independent fingerprint: clock variants of one island reload the
    // same receipts, while any object change is an unknown snapshot that never charges.
    static void ClockDrift()
    {
        Reset();
        string first=Drift("drift",10,9,100),second=Drift("drift",11,10,105),third=Drift("drift",12,11,110);
        var left=Actor(-1);var right=Actor(1);HeroRecruitment.Observe(left.a);HeroRecruitment.Observe(right.a);
        Check(HeroRecruitment.TryPurchase(out _)&&HeroRecruitment.TryPurchase(out _),"two seats purchased for the drift test");
        Save(first,("native-left",left.p),("native-right",right.p));
        string epoch=Epoch(HeroRecruitment.DescribeForTests());
        var l1=Actor(-1);var r1=Actor(1);
        Load(second,("native-left",l1.p),("native-right",r1.p));
        Check(HeroRecruitment.IsPurchased(l1.a)&&HeroRecruitment.IsPurchased(r1.a)&&Epoch(HeroRecruitment.DescribeForTests())==epoch,"clock drift alone restores the receipts");
        string receipts=Seats(HeroRecruitment.DescribeForTests());
        var l2=Actor(-1);var r2=Actor(1);
        Load(third,("native-left",l2.p),("native-right",r2.p));
        Check(HeroRecruitment.IsPurchased(l2.a)&&HeroRecruitment.IsPurchased(r2.a)&&Seats(HeroRecruitment.DescribeForTests())==receipts,"a second clock variant restores the same receipt GUIDs");
        byte[] before=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        var l3=Actor(-1);var r3=Actor(1);
        Load(Drift("drift",10,9,100,true),("native-left",l3.p),("native-right",r3.p));
        Check(!HeroRecruitment.IsPurchased(l3.a)&&!HeroRecruitment.CanPurchase,"a real object change is an unknown snapshot and never charges");
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before),"an unknown snapshot writes nothing");
    }

    // A legacy empty snapshot may pin a context, but loading it must not launder v1 provenance.
    static void LegacyEmptyFlag()
    {
        Reset();
        string raw=Raw("legacy-empty-island");
        string context=ContextOf(1,0,1);
        string scope=HeroRecruitmentArchive.NewScope();
        string v1="{\"schemaVersion\":1,\"scopes\":[{\"scope\":\""+scope+"\",\"baseline\":\"\",\"snapshots\":[{\"hash\":\""+HeroRecruitmentArchive.Hash(raw,scope)+"\",\"seats\":[]}]}]}";
        File.WriteAllText(HeroRecruitment.ArchivePath,v1);
        Load(raw);
        var disk=Disk();
        Check(disk.Contexts[context].Active==scope,"legacy empty snapshot pins the epoch");
        Check(disk.TryGet(scope,HeroRecruitmentArchive.Hash(raw,scope),out var snapshot)&&snapshot.LegacyV1&&snapshot.HashKind==HeroRecruitmentArchive.HashKindLegacy,"confirmed legacy empty keeps its v1 provenance");
        Check(disk.Baselines[scope]==snapshot.Hash,"baseline points at the confirmed legacy snapshot");
        var later=Actor(-1);HeroRecruitment.Observe(later.a);
        Check(HeroRecruitment.CanPurchase&&!HeroRecruitment.IsPurchased(later.a),"an unlaundered legacy empty context may still charge");
        string paidScope=HeroRecruitmentArchive.NewScope();
        Check(disk.Record(paidScope,HeroRecruitmentArchive.Hash(raw,paidScope),new[]{new HeroPurchaseReceipt{Id=new Guid("88888888888888888888888888888888"),Side=1,NativeId="hero-late"}},HeroRecruitmentArchive.HashKindLegacy,true),"late legacy paid scope recorded");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,disk.Encode());
        var late=Actor(1);Load(raw,("hero-late",late.p));
        Check(HeroRecruitment.IsPurchased(late.a)&&HeroRecruitment.SeatSide(late.a)==1,"legacy paid exact match still recovers over a legacy empty baseline");
        Check(Disk().Contexts[context].Epochs.Count==2,"the recovered epoch joins the same context");
    }

    // A failed load never alters the active epoch or the archive.
    static void FailedLoad()
    {
        Reset();
        var a=Actor(-1);HeroRecruitment.Observe(a.a);
        Check(HeroRecruitment.TryPurchase(out _),"purchase before the failed load");
        Save("failed-load-state",("paid",a.p));
        byte[] before=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        string epoch=Epoch(HeroRecruitment.DescribeForTests());
        var island=CampaignSaveData.current.CurrentIsland;
        island.Json=Raw("failed-load-island");island.isNew=false;island.objects=new();
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(island);capture.End(false);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before),"failed load writes nothing");
        Check(Epoch(HeroRecruitment.DescribeForTests())==epoch,"failed load keeps the active epoch");
        Check(HeroRecruitment.IsPurchased(a.a),"failed load keeps the paid seat");
    }

    // Repeated virgin callbacks in one world reuse the epoch; a new-world regeneration appends one.
    static void OldReign()
    {
        Reset();
        string context=ContextOf(1,0,1);
        Generate(1,"first-reign");
        string firstEpoch=Disk().Contexts[context].Active;
        int initialEpochs=Disk().Contexts[context].Epochs.Count;
        var a=Actor(-1);HeroRecruitment.Observe(a.a);
        Check(HeroRecruitment.TryPurchase(out _),"old reign purchase");
        Save("first-reign-state",("old-hero",a.p));
        var repeat=new HeroRecruitment.VirginCapture();repeat.Begin(CampaignSaveData.current);repeat.Complete(CampaignSaveData.current);
        Check(Disk().Contexts[context].Epochs.Count==initialEpochs&&HeroRecruitment.IsPurchased(a.a),"repeated virgin callback keeps existing epochs and its seat");
        Managers.Inst.world=new(){gameLayer=new GameObject().Add(new Transform())};
        Time.frameCount++;HeroRecruitment.Tick();
        Generate(1,"second-reign");
        var disk=Disk();
        Check(disk.Contexts[context].Active!=firstEpoch&&disk.Contexts[context].Epochs.Count==initialEpochs+1&&disk.Scopes.ContainsKey(firstEpoch),"a new world regeneration appends an epoch and keeps the old scope");
        Check(!HeroRecruitment.IsPurchased(a.a),"a new reign inherits no old seat");
        var rolled=Actor(-1);Load("first-reign-state",("old-hero",rolled.p));
        Check(HeroRecruitment.IsPurchased(rolled.a)&&HeroRecruitment.SeatSide(rolled.a)==-1,"the old reign still rolls back with its paid receipt");
    }

    static void ContextTests()
    {
        ReloadIdentity();
        EpochRollback();
        UnknownSnapshot();
        ConflictingHistory();
        IsolationAndGeneration();
        LegacyBranches();
        AuthoritativeEmpty();
        OwnershipIsolation();
        ClockDrift();
        LegacyEmptyFlag();
        FailedLoad();
        OldReign();
        ConflictingFingerprint();
    }


    // issue-85 red fixture: one native island whose complete Character set is disjoint from every
    // unknown paid history row must not stay unresolved forever. Old production keeps the whole
    // archive unresolved (no context, no baseline, no charge); the new gate registers the current
    // context with one fresh kind-2 empty baseline while preserving every old row, and the normal
    // FindPurchase/TryPurchase training gate must then succeed.
    static void DisjointPaidHistory()
    {
        Reset();
        string context=ContextOf(1,0,1);
        string paidScope=HeroRecruitmentArchive.NewScope();
        string paidHash=HeroRecruitmentArchive.Hash(Raw("foreign-island"),paidScope);
        var seeded=new HeroRecruitmentArchive();
        Check(seeded.Record(paidScope,paidHash,new[]{
            new HeroPurchaseReceipt{Id=new Guid("11111111111111111111111111111111"),Side=-1,NativeId="old-hero-left"},
            new HeroPurchaseReceipt{Id=new Guid("22222222222222222222222222222222"),Side=1,NativeId="old-hero-right"}},
            HeroRecruitmentArchive.HashKindLegacy,true),"disjoint fixture: unknown paid scope seeded");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,seeded.Encode());
        var left=Actor(-1);var right=Actor(1);
        var island=CampaignSaveData.current.CurrentIsland;
        island.Json=Raw("disjoint-island");island.isNew=false;
        island.objects=new(){Record("current-left"),Record("current-right")};
        CampaignSaveData.current.carryForward.present=false;
        byte[] seededBytes=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(island);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(seededBytes),"disjoint load begin writes nothing");
        capture.Capture(island.objects[0],left.p);capture.Capture(island.objects[1],right.p);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(seededBytes),"disjoint load capture writes nothing");
        capture.End(true);
        var disk=Disk();
        Check(disk.Contexts.ContainsKey(context),"successful disjoint load registers the current context");
        Check(disk.TryGetContext(context,out var registered)&&registered.Epochs.Count==1
            &&registered.Active!=paidScope&&disk.Scopes.ContainsKey(registered.Active),
            "the current snapshot owns exactly one fresh epoch");
        string epoch=registered.Active;
        Check(disk.Baselines.ContainsKey(epoch)&&disk.TryGet(epoch,disk.Baselines[epoch],out var baseline)
            &&baseline.Seats.Count==0&&baseline.HashKind==HeroRecruitmentFingerprint.Kind&&!baseline.LegacyV1,
            "the fresh epoch pins a kind-2 empty baseline");
        Check(disk.Baselines[epoch]==HeroRecruitmentFingerprint.Hash(island.Json,epoch),"the baseline pins the exact loaded snapshot");
        Check(disk.Scopes.Count==2&&disk.TryGet(paidScope,paidHash,out var old)&&old.Seats.Count==2
            &&old.Seats.Any(x=>x.NativeId=="old-hero-left")&&old.Seats.Any(x=>x.NativeId=="old-hero-right")
            &&old.HashKind==HeroRecruitmentArchive.HashKindLegacy&&old.LegacyV1,
            "every unknown paid row and its provenance is preserved");
        HeroRecruitment.Observe(left.a);
        Check(HeroRecruitment.CanPurchase,"disjoint history reaches the normal purchase gate");
        Check(HeroRecruitment.TryPurchase(out _)&&HeroRecruitment.IsPurchased(left.a)&&HeroRecruitment.SeatSide(left.a)==-1,
            "the normal training purchase succeeds after a disjoint load");
        byte[] adopted=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(adopted)&&Disk().Contexts[context].Epochs.Count==1,
            "end re-entry never creates a second epoch");
    }

    // A disjoint unlock is only valid through a successful load: begin/capture/end(false) writes
    // nothing, registers no context and never opens the purchase gate for the failed island.
    static void FailedDisjointLoad()
    {
        Reset();
        string paidScope=HeroRecruitmentArchive.NewScope();
        string paidHash=HeroRecruitmentArchive.Hash(Raw("foreign-island"),paidScope);
        var seeded=new HeroRecruitmentArchive();
        Check(seeded.Record(paidScope,paidHash,new[]{new HeroPurchaseReceipt{Id=new Guid("33333333333333333333333333333333"),Side=-1,NativeId="old-hero-left"}},HeroRecruitmentArchive.HashKindLegacy,true),"failed-load fixture: unknown paid scope seeded");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,seeded.Encode());
        var left=Actor(-1);
        var island=new IslandSaveData{land=3,isNew=false,Json=Raw("failed-disjoint-island"),objects=new(){Record("current-left")}};
        CampaignSaveData.current.CurrentIsland=island;Place(island);
        CampaignSaveData.current.carryForward.present=false;
        string context=ContextOf(1,0,3);
        byte[] seededBytes=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(island);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(seededBytes),"failed load begin writes nothing");
        capture.Capture(island.objects[0],left.p);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(seededBytes),"failed load capture writes nothing");
        capture.End(false);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(seededBytes),"failed load end writes nothing");
        var disk=Disk();
        Check(!disk.Contexts.ContainsKey(context)&&disk.Contexts.Count==0,"failed load registers no context");
        Check(disk.Scopes.Count==1&&disk.TryGet(paidScope,paidHash,out var old)&&old.Seats.Count==1&&old.Seats[0].NativeId=="old-hero-left","failed load preserves every unknown paid row");
        Check(!HeroRecruitment.CanPurchase&&!HeroRecruitment.TryPurchase(out _),"failed load never unlocks the purchase gate");
    }

    // issue-85 shared fixtures: one unknown paid history scope whose owners are disjoint from the
    // synthetic current island, plus the standard complete disjoint island shape.
    static HeroPurchaseReceipt OldReceipt(string native,int side=-1)=>new(){Id=Guid.NewGuid(),Side=side,NativeId=native};
    static (string scope,string hash) SeedForeignPaid(params HeroPurchaseReceipt[] receipts)
    {
        string scope=HeroRecruitmentArchive.NewScope();
        string hash=HeroRecruitmentArchive.Hash(Raw("foreign-island"),scope);
        var seeded=new HeroRecruitmentArchive();
        Check(seeded.Record(scope,hash,receipts,HeroRecruitmentArchive.HashKindLegacy,true),"foreign paid scope seeded");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,seeded.Encode());
        return (scope,hash);
    }
    static void PrepareDisjointIsland(params IslandSaveData.ObjectData[] records)
    {
        var island=CampaignSaveData.current.CurrentIsland;
        island.Json=Raw("disjoint-island");island.isNew=false;island.objects=new(records);
        if(CampaignSaveData.current.carryForward==null)CampaignSaveData.current.carryForward=new();
        CampaignSaveData.current.carryForward.present=false;
    }
    static void ExpectDisjointRejected(string label)
    {
        byte[] before=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(CampaignSaveData.current.CurrentIsland);capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before),label+": writes nothing");
        Check(!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),label+": registers no context");
    }
    static IslandSaveData.ObjectData PlainRecord(string id)=>new(){uniqueID=id,componentData2=new(){new(){name="Building",type="BuildingData"}}};
    static IslandSaveData.ObjectData EmbarkedRecord(string id)=>new(){uniqueID=id,componentData2=new(){new(){name="Character",type="CharacterData"},new(){name="Embarkee",type="EmbarkeeData"}}};
    static IslandSaveData.ObjectData NullComponentsRecord(string id)=>new(){uniqueID=id,componentData2=null};
    static IslandSaveData.ObjectData NullElementRecord(string id)=>new(){uniqueID=id,componentData2=new(){null,new(){name="Character",type="CharacterData"}}};

    // issue-85 guard matrix: every precondition of the disjoint adoption fails closed, writes
    // nothing and registers no context.
    static void DisjointHistoryGuards()
    {
        // An unsaved purchase in this world is never replaced by a fresh epoch.
        Reset();
        var paid=Actor(-1);HeroRecruitment.Observe(paid.a);
        Check(HeroRecruitment.TryPurchase(out _),"guard fixture: unsaved purchase");
        SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        ExpectDisjointRejected("unsaved purchase");

        // Begin and End must both read carryForward.present == false; unreadable never unlocks.
        SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        CampaignSaveData.current.carryForward.present=true;
        ExpectDisjointRejected("carry true at begin");
        PrepareDisjointIsland(Record("current-left"));
        CampaignSaveData.current.carryForward.present=true;
        byte[] guarded=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(CampaignSaveData.current.CurrentIsland);
        CampaignSaveData.current.carryForward.present=false;
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(guarded)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"carry true at begin only: no adoption");
        PrepareDisjointIsland(Record("current-left"));
        guarded=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        CampaignSaveData.current.carryForward.present=true;
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(guarded)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"carry true at end only: no adoption");
        PrepareDisjointIsland(Record("current-left"));
        CampaignSaveData.current.carryForward=null;
        ExpectDisjointRejected("unreadable begin carry");

        // Losing local authority between Begin and End must never write a baseline.
        SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        byte[] online=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        HeroArcherNetwork.AllowsLocalHero=false;
        capture.End(true);
        HeroArcherNetwork.AllowsLocalHero=true;
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(online)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1))
            &&HeroRecruitment.DescribeForTests().Contains("unresolved=True"),"lost local authority blocks adoption and keeps the load unresolved");

        // A world that never resolves to an active game layer (0 at both ends) proves nothing.
        SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        byte[] worldless=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        Managers.Inst.world.gameLayer.gameObject.activeInHierarchy=false;
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        capture.End(true);
        Managers.Inst.world.gameLayer.gameObject.activeInHierarchy=true;
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(worldless)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1))
            &&HeroRecruitment.DescribeForTests().Contains("unresolved=True"),"ineffective world layer blocks adoption");

        // A legacy owner that is still one of this island's Character ids is overlap evidence —
        // including embarked characters, which the gate must never filter out.
        SeedForeignPaid(OldReceipt("current-left"));
        PrepareDisjointIsland(EmbarkedRecord("current-left"),Record("current-right"));
        ExpectDisjointRejected("character id intersection");

        // Malformed member tables reject only the gate, never the load itself.
        SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"),PlainRecord("current-left"));
        ExpectDisjointRejected("duplicate object id");
        PrepareDisjointIsland(Record("current-left"),Record("current-left"));
        ExpectDisjointRejected("duplicate character id");
        PrepareDisjointIsland(Record(""));
        ExpectDisjointRejected("empty character id");
        PrepareDisjointIsland(Record(new string('x',257)));
        ExpectDisjointRejected("oversized character id");
        PrepareDisjointIsland(PlainRecord("building"));
        ExpectDisjointRejected("no character record");
        PrepareDisjointIsland(Record("current-left"),null);
        ExpectDisjointRejected("null object record");
        PrepareDisjointIsland();
        ExpectDisjointRejected("empty object table");
        PrepareDisjointIsland(Record("current-left"));
        CampaignSaveData.current.CurrentIsland.Json="not-json";
        ExpectDisjointRejected("unparseable raw json");

        // Begin alone can never write a baseline.
        SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        byte[] unfinished=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(unfinished),"unfinished load writes nothing");
        capture.End(false);
    }

    // issue-85: End must observe the same campaign/island/world/context and the same member table
    // (order-insensitive classification) as Begin; any change in between must not adopt.
    static void DisjointHistoryMutations()
    {
        Reset();
        SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        byte[] before=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(CampaignSaveData.current.CurrentIsland);
        Managers.Inst.world=new(){gameLayer=new GameObject().Add(new Transform())};
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"world change blocks adoption");

        PrepareDisjointIsland(Record("current-left"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        CampaignSaveData.current=new(){CurrentIsland=CampaignSaveData.current.CurrentIsland};Place();
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"campaign instance change blocks adoption");

        PrepareDisjointIsland(Record("current-left"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        CampaignSaveData.current.CurrentIsland=new(){land=1,isNew=false,Json=Raw("disjoint-island"),objects=new(){Record("current-left")}};Place();
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"island instance change blocks adoption");

        PrepareDisjointIsland(Record("current-left"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        CampaignSaveData.current.CurrentIsland.land=4;
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"context change blocks adoption");
        CampaignSaveData.current.CurrentIsland.land=1;

        PrepareDisjointIsland(Record("current-left"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        CampaignSaveData.current.CurrentIsland.objects.Add(Record("current-right"));
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"member change blocks adoption");

        // issue-85 contract revision (2026-09-29): native ObjectData.SetDecay can legitimately
        // erase a Character descriptor (componentData2) after Begin, so Character -> nonCharacter
        // must no longer block adoption; the allowed downgrade direction is verified in
        // NativeLoadLifecycle. Only the opposite direction, a non-Character becoming a Character,
        // still rejects.
        PrepareDisjointIsland(PlainRecord("building"),Record("current-right"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        CampaignSaveData.current.CurrentIsland.objects[0].componentData2=new(){new(){name="Character",type="CharacterData"}};
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"non-character promotion blocks adoption");

        // Replacing a member instance with the same id/classification must not pass; reordering
        // the same instances must still adopt.
        PrepareDisjointIsland(Record("current-left"),Record("current-right"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        CampaignSaveData.current.CurrentIsland.objects[0]=Record("current-left");
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"same-id member replacement blocks adoption");

        PrepareDisjointIsland(PlainRecord(""),Record("current-left"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        CampaignSaveData.current.CurrentIsland.objects[0]=PlainRecord("");
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"empty-id member replacement blocks adoption");

        PrepareDisjointIsland(Record("current-left"),Record("current-right"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        CampaignSaveData.current.CurrentIsland.objects.Reverse();
        capture.End(true);
        Check(Disk().Contexts.ContainsKey(ContextOf(1,0,1))&&Disk().Contexts[ContextOf(1,0,1)].Epochs.Count==1,"member reordering still adopts");
    }

    // issue-85 native load lifecycle (actual 2.4): TryPopObjectsToScene sorts and redistributes
    // decay, then its cleanup (734990, store at 7349EE) disconnects island.objects before the
    // successful return. End must not re-read that consumed field: it re-enumerates the retained
    // Begin wrapper instead, accepts only the same-list order-insensitive pointer+id multiset with
    // Character -> nonCharacter degradation allowed (native ObjectData.SetDecay erases
    // componentData2), still requires the complete Begin Character set for the history decision,
    // and releases the retained wrapper on every exit path.
    static object SourceRef(HeroRecruitment.LoadCapture capture)=>typeof(HeroRecruitment.LoadCapture)
        .GetField("Source",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(capture);
    static (IslandSaveData island,byte[] bytes) LifecycleFixture(params IslandSaveData.ObjectData[] records)
    {
        Reset();
        SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(records);
        return (CampaignSaveData.current.CurrentIsland,File.ReadAllBytes(HeroRecruitment.ArchivePath));
    }
    static bool LifecycleAdopted()=>Disk().Contexts.ContainsKey(ContextOf(1,0,1));
    static bool LifecycleUnchanged(byte[] bytes)=>File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(bytes);
    static void NativeLoadLifecycle()
    {
        // Direct production path: the stub reproduces the native finally-clear on the successful
        // return; the candidate adopts exactly one fresh epoch (baseline red: End throws NRE).
        var fixture=LifecycleFixture(Record("current-left"),Record("current-right"));
        var island=fixture.island;
        Check(island.objects!=null&&island.objects.Count==2,"lifecycle: begin sees the original native table");
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(island);
        Check(island.TryPopObjectsToScene()&&island.objects==null,"lifecycle: native consumption disconnects the field");
        Check(LifecycleUnchanged(fixture.bytes),"lifecycle: consumed field writes nothing before End");
        capture.End(true);
        Check(SourceRef(capture)==null,"lifecycle: End releases the retained source");
        var disk=Disk();
        Check(disk.Contexts.ContainsKey(ContextOf(1,0,1))&&disk.Contexts[ContextOf(1,0,1)].Epochs.Count==1,"lifecycle: consumed field still adopts one fresh epoch");
        Check(disk.Baselines[disk.Contexts[ContextOf(1,0,1)].Active]==HeroRecruitmentFingerprint.Hash(island.Json,disk.Contexts[ContextOf(1,0,1)].Active),"lifecycle: baseline pins the frozen Begin json");
        Check(disk.Scopes.Count==2,"lifecycle: the unknown paid scope stays");
        var hero=Actor(-1);HeroRecruitment.Observe(hero.a);
        Check(HeroRecruitment.CanPurchase&&HeroRecruitment.TryPurchase(out _)&&HeroRecruitment.SeatSide(hero.a)==-1,"lifecycle: normal 8-coin purchase gate opens after the native load");
        int scopes=disk.Scopes.Count;
        island.objects=new(){Record("current-left"),Record("current-right")};
        var reload=new HeroRecruitment.LoadCapture();reload.Begin(island);reload.End(true);
        Check(Disk().Contexts[ContextOf(1,0,1)].Epochs.Count==1&&Disk().Scopes.Count==scopes,"lifecycle: exact reload adds no epoch");

        // The real PopPatch chain with a reordered retained table: native sorting must not matter.
        fixture=LifecycleFixture(Record("current-left"),Record("current-right"));
        island=fixture.island;
        var args=PopBegin(island);
        island.objects.Reverse();
        island.TryPopObjectsToScene();
        PopEnd(args,true);
        Check(SourceRef((HeroRecruitment.LoadCapture)args[1])==null&&LifecycleAdopted(),"hook lifecycle: reordered consumed table adopts and releases");

        // Same native list still attached (synthetic unreleased path): a legitimate partial or full
        // Character downgrade must still adopt; all-downgraded may leave End with zero Characters.
        fixture=LifecycleFixture(Record("current-left"),Record("current-right"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        island.objects[1].componentData2=null;
        capture.End(true);
        Check(SourceRef(capture)==null&&LifecycleAdopted(),"partial character decay still adopts on the unreleased list");
        fixture=LifecycleFixture(Record("current-left"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        island.objects[0].componentData2=null;
        island.TryPopObjectsToScene();
        capture.End(true);
        Check(LifecycleAdopted(),"all-character decay with a consumed field still adopts");

        // The history decision must use the complete Begin Character set: an old paid id whose
        // descriptor decayed away after Begin may not become eligible and get re-charged.
        Reset();
        SeedForeignPaid(OldReceipt("current-left"));
        PrepareDisjointIsland(Record("current-left"),Record("current-right"));
        island=CampaignSaveData.current.CurrentIsland;
        byte[] bytes=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture=new();capture.Begin(island);
        island.objects[0].componentData2=null;island.objects[1].componentData2=null;
        island.TryPopObjectsToScene();
        capture.End(true);
        Check(LifecycleUnchanged(bytes)&&!LifecycleAdopted(),"paid id hidden by decay still blocks adoption");

        // A released non-null field pointing at a different table rejects even with identical
        // members; a deferred mutation of the retained same list (add/remove/replace/id/null)
        // rejects even though the field is already null.
        fixture=LifecycleFixture(Record("current-left"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        var kept=island.objects[0];
        island.TryPopObjectsToScene();
        island.objects=new(new[]{kept});
        capture.End(true);
        Check(LifecycleUnchanged(fixture.bytes)&&!LifecycleAdopted()&&SourceRef(capture)==null,"different released table with identical members blocks adoption");

        fixture=LifecycleFixture(Record("current-left"),Record("current-right"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        var retained=island.objects;
        island.TryPopObjectsToScene();
        retained.Add(Record("added"));
        capture.End(true);
        Check(LifecycleUnchanged(fixture.bytes)&&!LifecycleAdopted(),"deferred member add blocks adoption");

        fixture=LifecycleFixture(Record("current-left"),Record("current-right"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        retained=island.objects;
        island.TryPopObjectsToScene();
        retained.RemoveAt(1);
        capture.End(true);
        Check(LifecycleUnchanged(fixture.bytes)&&!LifecycleAdopted(),"deferred member removal blocks adoption");

        fixture=LifecycleFixture(Record("current-left"),Record("current-right"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        retained=island.objects;
        island.TryPopObjectsToScene();
        retained[0]=Record("current-left");
        capture.End(true);
        Check(LifecycleUnchanged(fixture.bytes)&&!LifecycleAdopted(),"deferred member replacement blocks adoption");

        fixture=LifecycleFixture(Record("current-left"),Record("current-right"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        retained=island.objects;
        island.TryPopObjectsToScene();
        retained[0].uniqueID="changed";
        capture.End(true);
        Check(LifecycleUnchanged(fixture.bytes)&&!LifecycleAdopted(),"deferred id change blocks adoption");

        fixture=LifecycleFixture(Record("current-left"),Record("current-right"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        retained=island.objects;
        island.TryPopObjectsToScene();
        retained[0]=null;
        capture.End(true);
        Check(LifecycleUnchanged(fixture.bytes)&&!LifecycleAdopted(),"deferred null member blocks adoption");

        // A failed or throwing native pop consumes the field too, must not adopt, and the original
        // native exception must propagate unchanged through the finalizer.
        fixture=LifecycleFixture(Record("current-left"));
        island=fixture.island;
        island.PopReturn=false;
        var failed=PopBegin(island);
        Check(!island.TryPopObjectsToScene()&&island.objects==null,"lifecycle: failed pop still consumes the field");
        PopEnd(failed,false);
        Check(LifecycleUnchanged(fixture.bytes)&&!LifecycleAdopted()&&SourceRef((HeroRecruitment.LoadCapture)failed[1])==null,"failed native pop does not adopt and releases the source");
        island.PopReturn=true;

        fixture=LifecycleFixture(Record("current-left"));
        island=fixture.island;
        island.PopThrows=true;
        var thrown=PopBegin(island);
        Exception error=null;
        try{island.TryPopObjectsToScene();}catch(InvalidOperationException e){error=e;}
        Check(error!=null&&island.objects==null,"lifecycle: throwing pop still consumes the field");
        var returned=PopEnd(thrown,false,error);
        Check(ReferenceEquals(returned,error)&&LifecycleUnchanged(fixture.bytes)&&!LifecycleAdopted(),"throwing native pop propagates its exception and does not adopt");
        island.PopThrows=false;

        // Release on the remaining End exits: rejected shape, conflict, forced StateNull, re-entry.
        fixture=LifecycleFixture(Record("current-left"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        island.objects.Clear();
        capture.End(true);
        Check(LifecycleUnchanged(fixture.bytes)&&SourceRef(capture)==null,"rejected End releases the retained source");

        fixture=LifecycleFixture(Record("current-left"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        capture.Conflict=true;
        capture.End(true);
        Check(SourceRef(capture)==null&&!LifecycleAdopted(),"conflicted End releases the retained source");
        capture.End(true);
        Check(SourceRef(capture)==null,"re-entry End keeps the source released");

        fixture=LifecycleFixture(Record("current-left"));
        island=fixture.island;
        capture=new();capture.Begin(island);
        typeof(HeroRecruitment.LoadCapture).GetField("State",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(capture,null);
        capture.End(true);
        Check(SourceRef(capture)==null,"StateNull End releases the retained source");

        fixture=LifecycleFixture(Record("current-left"));
        island=fixture.island;
        capture=new();capture.Begin(island);capture.End(true);
        int epochs=Disk().Contexts[ContextOf(1,0,1)].Epochs.Count;
        capture.End(true);
        Check(SourceRef(capture)==null&&Disk().Contexts[ContextOf(1,0,1)].Epochs.Count==epochs,"re-entry keeps one epoch and a released source");
    }

    // issue-85: a sidecar change between Begin and End (a late match, a late context claim, a
    // late overlapping or empty receipt) must be honored by the fresh-disk re-check.
    static void DisjointHistoryDiskChanges()
    {
        Reset();
        var seeded=SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(CampaignSaveData.current.CurrentIsland);
        var late=new HeroRecruitmentArchive();
        Check(late.Record(seeded.scope,seeded.hash,new[]{OldReceipt("old-hero-left")},HeroRecruitmentArchive.HashKindLegacy,true)
            &&late.Record(seeded.scope,HeroRecruitmentFingerprint.Hash(Raw("disjoint-island"),seeded.scope),new[]{OldReceipt("late-match")},HeroRecruitmentFingerprint.Kind,false),"late match fixture built");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,late.Encode());
        byte[] changed=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(changed)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"late matching snapshot blocks adoption");

        seeded=SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        var claimed=new HeroRecruitmentArchive();
        Check(claimed.Record(seeded.scope,seeded.hash,new[]{OldReceipt("old-hero-left")},HeroRecruitmentArchive.HashKindLegacy,true)
            &&claimed.EnsureContext(ContextOf(1,0,1),seeded.scope,true),"late claim fixture built");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,claimed.Encode());
        changed=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(changed)
            &&Disk().Contexts[ContextOf(1,0,1)].Epochs.Count==1&&Disk().Contexts[ContextOf(1,0,1)].Active==seeded.scope,"late context claim blocks adoption and stays untouched");

        seeded=SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        var overlap=new HeroRecruitmentArchive();
        Check(overlap.Record(seeded.scope,seeded.hash,new[]{OldReceipt("current-left")},HeroRecruitmentArchive.HashKindLegacy,true),"late overlap fixture built");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,overlap.Encode());
        changed=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(changed)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"late overlapping receipt blocks adoption");

        seeded=SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);
        var empty=new HeroRecruitmentArchive();
        Check(empty.Record(seeded.scope,seeded.hash,new[]{OldReceipt("")},HeroRecruitmentArchive.HashKindLegacy,true),"late empty id fixture built");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,empty.Encode());
        changed=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(changed)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"late empty native id blocks adoption");
    }

    // issue-85: a read-only backup, an unsupported future schema or exhausted context capacity
    // must keep the island unresolved without writing or publishing.
    static void DisjointHistoryWriteGuards()
    {
        Reset();
        SeedForeignPaid(OldReceipt("old-hero-left"));
        File.Copy(HeroRecruitment.ArchivePath,HeroRecruitment.ArchivePath+".bak",true);
        File.WriteAllText(HeroRecruitment.ArchivePath,"broken");
        PrepareDisjointIsland(Record("current-left"));
        byte[] broken=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        byte[] backup=File.ReadAllBytes(HeroRecruitment.ArchivePath+".bak");
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(CampaignSaveData.current.CurrentIsland);capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(broken)&&File.ReadAllBytes(HeroRecruitment.ArchivePath+".bak").SequenceEqual(backup),"read-only backup is never written");
        Check(HeroRecruitment.DescribeForTests().Contains("readonly=True"),"read-only archive stays closed");
        File.Delete(HeroRecruitment.ArchivePath+".bak");

        File.WriteAllText(HeroRecruitment.ArchivePath,"{\"schemaVersion\":99,\"scopes\":[]}");
        PrepareDisjointIsland(Record("current-left"));
        byte[] unsupported=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(unsupported)&&!HeroRecruitment.CanPurchase&&!HeroRecruitment.TryPurchase(out _),"unsupported archive is never written and stays closed");

        var capped=new HeroRecruitmentArchive();
        for(int i=0;i<HeroRecruitmentArchive.MaxContexts;i++)
        {
            string cap=HeroRecruitmentArchive.NewScope();
            Check(capped.Record(cap,HeroRecruitmentArchive.Hash("cap"+i,cap),Array.Empty<HeroPurchaseReceipt>(),HeroRecruitmentArchive.HashKindLegacy,true),"capacity scope "+i);
            Check(capped.EnsureContext(HeroRecruitmentArchive.ContextKey("global-v35",1,0,100+i),cap,true),"capacity context "+i);
        }
        string capPaid=HeroRecruitmentArchive.NewScope();
        Check(capped.Record(capPaid,HeroRecruitmentArchive.Hash(Raw("foreign-island"),capPaid),new[]{OldReceipt("old-hero-left")},HeroRecruitmentArchive.HashKindLegacy,true),"capacity paid scope");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,capped.Encode());
        byte[] capBytes=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        PrepareDisjointIsland(Record("current-left"));
        capture=new();capture.Begin(CampaignSaveData.current.CurrentIsland);capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(capBytes),"context capacity writes nothing");
        Check(Disk().Contexts.Count==HeroRecruitmentArchive.MaxContexts&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"context capacity registers no new context");
        Check(HeroRecruitment.DescribeForTests().Contains("readonly=True"),"context capacity fails closed");
    }

    // issue-85 lifecycle revision (2026-09-29): End releases its retained native list wrapper on
    // every exit, so a failed first commit cannot be retried by re-entering End (the plan drops
    // retry/background recovery). The island stays unresolved and read-only until the next real
    // load, which then adopts exactly one epoch. This deliberately replaces the previous
    // re-entry-as-retry expectation; the retention contract cannot survive that old shape.
    static void DisjointHistoryReentryAfterWriteFailure()
    {
        Reset();
        SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        byte[] allowed=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        var island=CampaignSaveData.current.CurrentIsland;
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(island);
        File.WriteAllText(HeroRecruitment.ArchivePath,"{\"schemaVersion\":99,\"scopes\":[]}");
        byte[] blocked=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(blocked)&&HeroRecruitment.DescribeForTests().Contains("readonly=True"),"unsupported archive fails the first end closed");
        Check(SourceRef(capture)==null,"failed first end releases the retained source");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,allowed);
        capture.End(true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(allowed)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"end re-entry is not a retry after the source was released");
        Check(HeroRecruitment.DescribeForTests().Contains("readonly=True"),"failed first end stays closed until the next load");
        var next=new HeroRecruitment.LoadCapture();next.Begin(island);next.End(true);
        Check(Disk().Contexts.ContainsKey(ContextOf(1,0,1))&&Disk().Contexts[ContextOf(1,0,1)].Epochs.Count==1,"the next real load adopts exactly one epoch");
        Check(!HeroRecruitment.DescribeForTests().Contains("readonly=True"),"successful adoption clears the read-only state");
        var hero=Actor(-1);HeroRecruitment.Observe(hero.a);
        Check(HeroRecruitment.CanPurchase&&HeroRecruitment.TryPurchase(out _),"re-adopted context reaches the normal purchase gate");
    }

    // issue-85: a nested load chain must never let an enclosing finalizer adopt. The real PopPatch
    // chain is exercised through reflection so Previous/_load link naturally.
    static object[] PopBegin(IslandSaveData island)
    {
        var type=typeof(HeroRecruitment).GetNestedType("PopPatch",BindingFlags.NonPublic);
        object[] args={island,null};
        type.GetMethod("Before",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);
        return args;
    }
    static Exception PopEnd(object[] args,bool success)=>PopEnd(args,success,null);
    static Exception PopEnd(object[] args,bool success,Exception error)
    {
        var type=typeof(HeroRecruitment).GetNestedType("PopPatch",BindingFlags.NonPublic);
        return (Exception)type.GetMethod("Finally",BindingFlags.NonPublic|BindingFlags.Static)
            .Invoke(null,new object[]{error,success,args[1]});
    }
    static void DisjointHistoryNestedLoad()
    {
        Reset();
        SeedForeignPaid(OldReceipt("old-hero-left"));
        PrepareDisjointIsland(Record("current-left"));
        byte[] bytes=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        var island=CampaignSaveData.current.CurrentIsland;

        var outer=PopBegin(island);
        var inner=PopBegin(island);
        PopEnd(inner,true);
        PopEnd(outer,true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(bytes)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"nested load chain writes nothing");
        Check(!HeroRecruitment.CanPurchase&&!HeroRecruitment.TryPurchase(out _),"nested load chain never unlocks purchase");

        // An inner begin that fails before touching runtime state must still mark its ancestors.
        var outer2=PopBegin(island);
        var failed=PopBegin(null);
        PopEnd(failed,false);
        PopEnd(outer2,true);
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(bytes)&&!Disk().Contexts.ContainsKey(ContextOf(1,0,1)),"early-failing nested begin still blocks the outer gate");
    }

    // issue-85: null component data / null elements classify as non-Character without blocking the
    // gate, 308-scale Character counts are supported, and reloading the same snapshot confirms the
    // adopted epoch instead of appending a second one.
    static void DisjointHistoryScale()
    {
        Reset();
        // The same native id may legitimately appear in several historical scopes; only a match
        // against the current complete Character set may block, never a global uniqueness rule.
        string first=HeroRecruitmentArchive.NewScope(),second=HeroRecruitmentArchive.NewScope();
        var seeded=new HeroRecruitmentArchive();
        Check(seeded.Record(first,HeroRecruitmentArchive.Hash(Raw("foreign-island"),first),new[]{OldReceipt("shared-hero")},HeroRecruitmentArchive.HashKindLegacy,true),"shared history seeded");
        Check(seeded.Record(second,HeroRecruitmentArchive.Hash(Raw("foreign-island-two"),second),new[]{OldReceipt("shared-hero")},HeroRecruitmentArchive.HashKindLegacy,true),"same native id in a second scope seeded");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,seeded.Encode());
        var records=new List<IslandSaveData.ObjectData>{NullComponentsRecord("noise-null"),NullElementRecord("noise-element"),EmbarkedRecord("embarked-current"),PlainRecord("building")};
        for(int i=0;i<300;i++)records.Add(Record("current-"+i));
        PrepareDisjointIsland(records.ToArray());
        var capture=new HeroRecruitment.LoadCapture();capture.Begin(CampaignSaveData.current.CurrentIsland);capture.End(true);
        string context=ContextOf(1,0,1);
        var disk=Disk();
        Check(disk.Contexts.ContainsKey(context)&&disk.Contexts[context].Epochs.Count==1,"300+ characters with null-component and embarked noise adopt one epoch");
        Check(disk.Scopes[first][0].Seats.Count==1&&disk.Scopes[second][0].Seats.Count==1,"both shared histories stay untouched");
        string epoch=disk.Contexts[context].Active;
        int scopes=disk.Scopes.Count;
        var again=new HeroRecruitment.LoadCapture();again.Begin(CampaignSaveData.current.CurrentIsland);again.End(true);
        disk=Disk();
        Check(disk.Contexts[context].Epochs.Count==1&&disk.Contexts[context].Active==epoch&&disk.Scopes.Count==scopes,"same snapshot reload never adds an epoch");
        var hero=Actor(-1);HeroRecruitment.Observe(hero.a);
        Check(HeroRecruitment.CanPurchase&&HeroRecruitment.TryPurchase(out _),"adopted context reaches the normal purchase gate");
    }

    // issue-85: inside one ContextKey the adopted new generation (N) and the older exact lineage
    // (O) alternate as the active epoch; every historical scope stays, and each load only ever
    // owns the receipts of the snapshot it actually matched.
    static void DisjointRollbackForward()
    {
        Reset();
        string context=ContextOf(1,0,1);
        string oRaw=Raw("O-legacy"),nLoadRaw=Raw("N-loaded"),nPaidRaw=Raw("N-paid");
        string foreign=HeroRecruitmentArchive.NewScope(),oScope=HeroRecruitmentArchive.NewScope();
        var seeded=new HeroRecruitmentArchive();
        Check(seeded.Record(foreign,HeroRecruitmentArchive.Hash(Raw("foreign-island"),foreign),new[]{OldReceipt("foreign-hero")},HeroRecruitmentArchive.HashKindLegacy,true),"foreign history seeded");
        Check(seeded.Record(oScope,HeroRecruitmentArchive.Hash(oRaw,oScope),new[]{OldReceipt("o-hero")},HeroRecruitmentArchive.HashKindLegacy,true),"O history seeded");
        File.WriteAllBytes(HeroRecruitment.ArchivePath,seeded.Encode());

        // N adopts a fresh epoch out of the unknown disjoint history.
        var nIsland=CampaignSaveData.current.CurrentIsland;
        nIsland.Json=nLoadRaw;nIsland.isNew=false;nIsland.objects=new(){Record("n-hero")};
        CampaignSaveData.current.carryForward.present=false;
        var nLoad=new HeroRecruitment.LoadCapture();nLoad.Begin(nIsland);nLoad.End(true);
        var nHero=Actor(-1);HeroRecruitment.Observe(nHero.a);
        Check(HeroRecruitment.TryPurchase(out _),"N purchase after disjoint adoption");
        var disk=Disk();
        string nEpoch=disk.Contexts[context].Active;
        Check(disk.Contexts[context].Epochs.Count==1&&nEpoch!=oScope&&disk.Scopes.ContainsKey(oScope),"N adopted its own epoch while O history stays");
        Save("N-paid",("n-hero",nHero.p));
        disk=Disk();
        var nPaid=disk.Scopes[nEpoch].First(x=>x.Seats.Count>0);
        Check(nPaid.Seats.Count==1&&nPaid.Seats[0].NativeId=="n-hero","N paid snapshot stores its own receipt");
        string nReceipt=nPaid.Seats[0].Id.ToString("N");

        // O rolls back to its exact legacy receipt in the same context.
        var oIsland=new IslandSaveData{land=1,isNew=false,Json=oRaw,objects=new(){Record("o-hero")}};
        CampaignSaveData.current.CurrentIsland=oIsland;Place(oIsland);
        var oHero=Actor(-1);
        var oLoad=new HeroRecruitment.LoadCapture();oLoad.Begin(oIsland);oLoad.Capture(oIsland.objects[0],oHero.p);oLoad.End(true);
        // issue #153 re-baseline: once N staged the native wallet, an older-generation rollback may not
        // import the pre-native sidecar purchase (the deliberate anti-rollback-import rule); O
        // adopts a fresh epoch and stays purchase-gated until its own native baseline exists.
        Check(!HeroRecruitment.IsPurchased(oHero.a)&&!HeroRecruitment.IsPurchased(nHero.a)&&!HeroRecruitment.CanPurchase,"O rollback adopts a fresh epoch and never merges the N receipt");
        disk=Disk();
        Check(disk.Contexts[context].Epochs.Count==1&&disk.Contexts[context].Active==nEpoch&&disk.Scopes[nEpoch].Any(x=>x.Seats.Count>0),"the N paid snapshot stays the sidecar's operative history");

        // Forward to the paid N snapshot: the same context switches back, GUID preserved.
        var paidIsland=new IslandSaveData{land=1,isNew=false,Json=nPaidRaw,objects=new(){Record("n-hero")}};
        CampaignSaveData.current.CurrentIsland=paidIsland;Place(paidIsland);
        var nHero2=Actor(-1);
        var forward=new HeroRecruitment.LoadCapture();forward.Begin(paidIsland);forward.Capture(paidIsland.objects[0],nHero2.p);forward.End(true);
        Check(HeroRecruitment.IsPurchased(nHero2.a)&&HeroRecruitment.SeatSide(nHero2.a)==-1,"N forwards to its paid receipt");
        Check(!HeroRecruitment.IsPurchased(oHero.a),"the N forward never merges the O receipt");
        var final=Disk();
        Check(final.Contexts[context].Epochs.Count==1&&final.Contexts[context].Active==nEpoch,"the N lineage survives the N/O round trip as the operative epoch");
        Check(final.Scopes[nEpoch].Any(x=>x.Seats.Count==1&&x.Seats[0].Id.ToString("N")==nReceipt),"N receipt GUID survives the round trip in the sidecar mirror");
        var nativeFinal=NativeDisk();var nativeActive=nativeFinal.Contexts.Values.Single();
        Check(nativeFinal.TryGet(nativeActive.Active,nativeFinal.Baselines[nativeActive.Active],out var nativePaid)&&nativePaid.Seats.Single().Id.ToString("N")==nReceipt,"the native wallet holds the operative paid baseline");
        Check(final.Scopes.ContainsKey(foreign)&&final.Scopes[foreign][0].Seats.Count==1&&final.Scopes[foreign][0].Seats[0].NativeId=="foreign-hero","foreign history rows stay untouched");
    }


    // issue #153: positional island identity. The collision that started everything: a
    // never-visited placeholder keeps land 0 exactly like the home slot, so a land-keyed context
    // showed the home purchase on the new island. Slot keys must keep every island isolated.
    static void SlotIdentityTests()
    {
        // 1. Home pays on slot 0 (land 0); placeholder slot 5 also reports land 0.
        Reset();
        var homeIsland=new IslandSaveData{land=0,isNew=false,playTimeDays=1,Json=Raw("home")};
        var list=CampaignSaveData.current._islands;
        while(list.Count<=5)list.Add(new IslandSaveData{land=0,isNew=false});
        list[0]=homeIsland;CampaignSaveData.current.CurrentIsland=homeIsland;
        Time.frameCount++;HeroRecruitment.Tick();
        var home=Actor(-1);Load("home");HeroRecruitment.Observe(home.a);
        Check(HeroRecruitment.TryPurchase(out _),"home purchase on slot 0 (land 0)");
        Save("home-paid",("home-hero",home.p));
        Check(Disk().Contexts.ContainsKey(ContextOf(1,0,0)),"home context keyed by its slot");
        var placeholder=list[5];placeholder.isNew=true;placeholder.playTimeDays=0;placeholder.Json=Raw("virgin-five");
        CampaignSaveData.current.CurrentIsland=placeholder;Time.frameCount++;HeroRecruitment.Tick();
        var traveler=Actor(-1);HeroRecruitment.Observe(traveler.a);
        Check(!HeroRecruitment.IsPurchased(traveler.a)&&!HeroRecruitment.CanPurchase,"placeholder (land 0, slot 5) inherits nothing from home (land 0, slot 0)");
        var virgin=new HeroRecruitment.VirginCapture();virgin.Begin(CampaignSaveData.current);virgin.Complete(CampaignSaveData.current);
        Save(5,"slot5-first",("slot5-hero",traveler.p));
        Check(Disk().Contexts.ContainsKey(ContextOf(1,0,5))&&Disk().Contexts[ContextOf(1,0,5)].Epochs.Count==1,"slot 5 owns its own fresh context");
        Check(Disk().Contexts.ContainsKey(ContextOf(1,0,0))&&Disk().Contexts[ContextOf(1,0,0)].Epochs.Count==1,"home keeps exactly its own context");
        // Stale the home island's live candidate like a real island unload would, then re-observe
        // this island's own archer: the slot-5 purchase can only ever pick slot 5's unit.
        Time.time+=10;Time.unscaledTime+=10;Time.frameCount++;HeroRecruitment.Tick();
        HeroRecruitment.Observe(traveler.a);
        Check(HeroRecruitment.TryPurchase(out _),"slot 5 purchase after its own first save");

        // 2. Back home: identity preserved; the slot-5 hero never leaks in.
        Save(5,"slot5-paid",("slot5-hero",traveler.p));
        CampaignSaveData.current.CurrentIsland=homeIsland;Place(homeIsland);Time.frameCount++;HeroRecruitment.Tick();
        var homeAgain=Actor(-1);Load("home-paid",("home-hero",homeAgain.p));
        Check(HeroRecruitment.IsPurchased(homeAgain.a)&&HeroRecruitment.SeatSide(homeAgain.a)==-1,"home identity preserved after the slot-5 visit");
        Check(!HeroRecruitment.IsPurchased(traveler.a),"the slot-5 receipt never leaks into home");

        // 3. B purchase + save + reload + consecutive switches keep each island isolated.
        CampaignSaveData.current.CurrentIsland=placeholder;Place(placeholder,5);Time.frameCount++;HeroRecruitment.Tick();
        var traveler2=Actor(-1);Load("slot5-paid",("slot5-hero",traveler2.p));
        Check(HeroRecruitment.IsPurchased(traveler2.a)&&HeroRecruitment.SeatSide(traveler2.a)==-1,"slot-5 identity survives save + reload (consecutive switch)");
        Check(!HeroRecruitment.IsPurchased(homeAgain.a),"the home receipt stays on home across consecutive switches");

        // 4. A populated island whose land disagrees with its slot is an unknown shape: fail closed.
        Reset();
        int contextsBefore=Disk().Contexts.Count;
        var divergent=new IslandSaveData{land=3,isNew=false,playTimeDays=2,Json=Raw("divergent")};
        var dlist=CampaignSaveData.current._islands;
        while(dlist.Count<=5)dlist.Add(new IslandSaveData{land=0,isNew=false});
        dlist[5]=divergent;CampaignSaveData.current.CurrentIsland=divergent;
        Time.frameCount++;HeroRecruitment.Tick();var divergentActor=Actor(-1);HeroRecruitment.Observe(divergentActor.a);
        Check(!HeroRecruitment.CanPurchase,"divergent land/slot island stays purchase-gated");
        var virginD=new HeroRecruitment.VirginCapture();virginD.Begin(CampaignSaveData.current);virginD.Complete(CampaignSaveData.current);
        Check(Disk().Contexts.Count==contextsBefore,"divergent island writes no context and no epoch");

        // 5. Epoch cap: a context at the cap degrades write-locked, and the epoch-cap no-op save
        //    releases exactly a stale capture responsibility for the same source (#153 D4).
        Reset();
        var capHero=Actor(-1);HeroRecruitment.Observe(capHero.a);
        Check(HeroRecruitment.TryPurchase(out _),"cap-context purchase");
        Save("cap-paid",("cap-hero",capHero.p));
        for(int i=0;i<7;i++)
        {
            var foreignIsland=new IslandSaveData{land=1,isNew=false,playTimeDays=1,Json=Raw("foreign-generation-"+i)};
            CampaignSaveData.current.CurrentIsland=foreignIsland;Place(foreignIsland);Time.frameCount++;
            var rowActor=Actor(-1);
            Load("foreign-generation-"+i,("row-"+i,rowActor.p));
            Save("foreign-generation-"+i,("row-"+i,rowActor.p));
        }
        Check(NativeSaveAllowed(),"capped context still saves while healthy");
        var strangerIsland=new IslandSaveData{land=1,isNew=false,playTimeDays=1,Json=Raw("cap-unknown")};
        CampaignSaveData.current.CurrentIsland=strangerIsland;Place(strangerIsland);Time.frameCount++;
        var stranger=Actor(-1);
        Load("cap-unknown",("stranger",stranger.p));
        Check(HeroRecruitment.DescribeForTests().Contains("kind=epoch-cap")&&!HeroRecruitment.CanPurchase,"epoch-capped context degrades write-locked without purchase");
        Check(NativeSaveAllowed(),"no responsibility yet: global save allowed");
        HeroNativeRights.NoteCaptureInvalid(CampaignSaveData.current.Pointer,1);
        Check(!NativeSaveAllowed(),"a stale capture responsibility refuses the global save");
        IslandSaveData.CurrentlySavingIsland=strangerIsland;IslandSaveData.isSavingGame=true;
        var capCapture=new HeroRecruitment.SaveCapture{Campaign=1,Land=1,Challenge=0};
        capCapture.Capture(stranger.p,"stranger");capCapture.MarkerSeen=true;capCapture.Apply();
        Check(NativeSaveAllowed(),"epoch-cap no-op save releases the stale source responsibility (issue #153 D4)");

        // 6. The pre-capture failure path resolves the slot only through the frozen owner's own
        //    current island (review #3 P1-2): the land argument is an equation check, never a slot.
        Reset();
        var camp=CampaignSaveData.current;
        var islandFour=new IslandSaveData{land=4,isNew=false,playTimeDays=1,Json=Raw("island-four")};
        camp.CurrentIsland=islandFour;Place(islandFour);Time.frameCount++;HeroRecruitment.Tick();
        var four=Actor(-1);Load("island-four");HeroRecruitment.Observe(four.a);
        Check(HeroRecruitment.TryPurchase(out _),"probe island purchase establishes rights");
        Save("island-four-paid",("four-hero",four.p));
        Check(NativeSaveAllowed(),"probe island clean before failure probes");
        var capA=new HeroRecruitment.SaveCapture{Campaign=1,Land=4,Challenge=0};capA.FreezeSource();capA.NoteCaptureInvalid();
        Check(!NativeSaveAllowed(),"current island matching the save argument resolves its slot and records the responsibility");
        Save("island-four-settle",("four-hero",four.p));
        Check(NativeSaveAllowed(),"a complete capture settles the probe responsibility");
        var drifted=new IslandSaveData{land=2,isNew=false,playTimeDays=1,Json=Raw("drifted")};
        camp.CurrentIsland=drifted;Place(drifted);
        var capB=new HeroRecruitment.SaveCapture{Campaign=1,Land=4,Challenge=0};capB.FreezeSource();capB.NoteCaptureInvalid();
        Check(NativeSaveAllowed(),"a drifted current island (other land) resolves no slot and records nothing");
        var capC=new HeroRecruitment.SaveCapture{Campaign=1,Land=-1,Challenge=0};capC.FreezeSource();capC.NoteCaptureInvalid();
        Check(NativeSaveAllowed(),"a missing land argument records nothing");
        var divergentDrift=new IslandSaveData{land=3,isNew=false,playTimeDays=1,Json=Raw("divergent-drift")};
        var dlist2=camp._islands;while(dlist2.Count<=5)dlist2.Add(new IslandSaveData{land=0,isNew=false});
        dlist2[5]=divergentDrift;camp.CurrentIsland=divergentDrift;
        var capD=new HeroRecruitment.SaveCapture{Campaign=1,Land=3,Challenge=0};capD.FreezeSource();capD.NoteCaptureInvalid();
        Check(NativeSaveAllowed(),"a drifted divergent island is refused by the table, never keyed by its land");

        FirstLandingSaveSlots();
        FirstLandingColdReload();
        FirstLandingProjectionGuards();
    }

    static void FirstLandingSaveSlots()
    {
        Reset();
        var campaign = CampaignSaveData.current;
        var virginIsland = new IslandSaveData { isNew = true, Json = Raw("virgin-seven") };
        campaign.CurrentIsland = virginIsland;
        Place(virginIsland, 7);
        Time.frameCount++;
        HeroRecruitment.Tick();
        var virgin = new HeroRecruitment.VirginCapture();
        virgin.Begin(campaign);
        virgin.Complete(campaign);
        string virginEpoch = Disk().Contexts[ContextOf(1, 0, 7)].Active;

        var actor = Actor(-1);
        var resolveInvalidSlot = typeof(HeroRecruitment.SaveCapture).GetMethod("ResolveInvalidSlot",
            BindingFlags.Instance | BindingFlags.NonPublic);

        void CheckSlot(IslandSaveData island, int land, int expectedSlot)
        {
            campaign.CurrentIsland = island;
            IslandSaveData.CurrentlySavingIsland = island;
            IslandSaveData.isSavingGame = true;
            try
            {
                var capture = new HeroRecruitment.SaveCapture { Campaign = 1, Land = land, Challenge = 0 };
                capture.FreezeSource();
                Check((int)resolveInvalidSlot.Invoke(capture, new object[] { campaign.Pointer }) == expectedSlot,
                    $"failed save to land {land} resolves slot {expectedSlot} from the campaign table");
                capture.Capture(actor.p, "first-landing");
                Check(capture.IslandSlot == expectedSlot && capture.Island == (expectedSlot >= 0 ? island : null),
                    $"explicit save to land {land} captures slot {expectedSlot}");
                if (expectedSlot < 0) return;

                capture.MarkerSeen = true;
                capture.Apply();
                Check(NativeSaveAllowed() && NativeDisk().Contexts.Values.Any(context => context.Active == virginEpoch),
                    "the first explicit save stages hero rights for slot seven");
            }
            finally
            {
                IslandSaveData.CurrentlySavingIsland = null;
                IslandSaveData.isSavingGame = false;
            }
        }

        CheckSlot(virginIsland, 7, 7);
        Check(virginIsland.land == 0, "first capture preserves the native land default");
        var divergent = new IslandSaveData { land = 3 };
        Place(divergent, 5);
        CheckSlot(divergent, 3, -1);
        var drifted = new IslandSaveData { land = 2 };
        Place(drifted, 2);
        CheckSlot(drifted, 4, -1);
        CheckSlot(virginIsland, 4, -1);
    }

    static void FirstLandingColdReload()
    {
        const int slot = 7;
        const string rawZero = """{"land":0,"objects":[{"uniqueID":"hero-left"},{"uniqueID":"hero-right"}]}""";
        string rawSeven = rawZero.Replace("\"land\":0", "\"land\":7", StringComparison.Ordinal);
        Reset();
        var campaign = CampaignSaveData.current;
        var island = new IslandSaveData { isNew = true, Json = """{"land":0,"objects":[]}""" };
        campaign.CurrentIsland = island;
        Place(island, slot);
        var virgin = new HeroRecruitment.VirginCapture();
        virgin.Begin(campaign);
        virgin.Complete(campaign);

        var left = Actor(-1);
        var right = Actor(1);
        HeroRecruitment.Observe(left.a);
        Check(island.land == 0 && HeroRecruitment.TryPurchase(out _), "buy the first hero while slot seven still has land zero");
        Save(slot, rawZero, ("hero-left", left.p), ("hero-right", right.p));
        Check(NativeSaveAllowed(), "the explicit slot-seven save settles the first purchase");
        var archive = NativeDisk();
        string epoch = archive.Contexts.Values.Single().Active;
        string zeroHash = HeroRecruitmentFingerprint.Hash(rawZero, epoch);
        string sevenHash = HeroRecruitmentFingerprint.Hash(rawSeven, epoch);
        Check(archive.TryGet(epoch, zeroHash, out var first) && first.Seats.Count == 1 && first.Seats[0].NativeId == "hero-left",
            "the first native save stores only the left hero under the land-zero fingerprint");
        Check(!archive.TryGet(epoch, sevenHash, out _), "the first save has no land-seven fingerprint");

        void Reopen(KeyValuePair<string, string>[] prefs)
        {
            Reset(keepFile: true);
            if (prefs != null)
                foreach (var pair in prefs)
                    GlobalSaveData.loaded.prefs.SetString(pair.Key, pair.Value);
            // _TryLoad normalizes land before LoadCapture sees the recreated island.
            var reopened = new IslandSaveData { land = slot };
            CampaignSaveData.current.CurrentIsland = reopened;
            Place(reopened, slot);
            left = Actor(-1);
            right = Actor(1);
            Load(rawSeven, ("hero-left", left.p), ("hero-right", right.p));
            string state = HeroRecruitment.DescribeForTests();
            Check(state.Contains("kind=paid ") && state.Contains("unresolved=False"),
                $"cold slot-seven load resolves a paid snapshot (native rights: {prefs != null}): {state}");
            Check(HeroRecruitment.IsPurchased(left.a) && HeroRecruitment.SeatSide(left.a) == -1 && NativeSaveAllowed(),
                "the restored left hero binds to its record and native save is allowed");
        }

        var savedPrefs = GlobalSaveData.loaded.prefs.contents.ToArray();
        Reopen(null);
        Reopen(savedPrefs);
        Check(!HeroRecruitment.IsPurchased(right.a), "the ordinary right archer has no restored seat");
        HeroRecruitment.Observe(right.a);
        Check(HeroRecruitment.TryPurchase(out _) && HeroRecruitment.IsPurchased(right.a), "buy the second hero after cold reload");
        Save(slot, rawSeven, ("hero-left", left.p), ("hero-right", right.p));
        Check(NativeSaveAllowed(), "the second purchase commits with the same objects at land seven");
        archive = NativeDisk();
        Check(archive.TryGet(epoch, sevenHash, out var second) && second.Seats.Count == 2
            && second.Seats.Any(seat => seat.Id == first.Seats[0].Id),
            "the land-seven snapshot stores two seats and preserves the first receipt");
        Check(archive.TryGet(epoch, zeroHash, out var old) && old.Seats.Count == 1,
            "the conflicting projected candidate still exists for the next load");

        Reopen(GlobalSaveData.loaded.prefs.contents.ToArray());
        Check(HeroRecruitment.IsPurchased(right.a) && HeroRecruitment.SeatSide(right.a) == 1,
            "the exact land-seven snapshot restores both heroes without mixing in the land-zero snapshot");
    }

    static void FirstLandingProjectionGuards()
    {
        const string rawZero = """{"land":0,"objects":[{"uniqueID":"hero-left"},{"uniqueID":"hero-right"}]}""";
        const string rawSeven = """{"land":7,"objects":[{"uniqueID":"hero-left"},{"uniqueID":"hero-right"}]}""";
        Reset();
        var island = new IslandSaveData { land = 7 };
        CampaignSaveData.current.CurrentIsland = island;
        Place(island, 7);
        string context = ContextOf(1, 0, 7);
        string first = HeroRecruitmentArchive.NewScope(), second = HeroRecruitmentArchive.NewScope();
        var archive = new HeroRecruitmentArchive();
        Check(archive.Record(first, HeroRecruitmentFingerprint.Hash(rawZero, first),
            new[] { Receipt(-1, "hero-left") }, HeroRecruitmentFingerprint.Kind, false)
            && archive.EnsureContext(context, first, true), "seed the first owned land-zero epoch");
        Check(archive.Record(second, HeroRecruitmentFingerprint.Hash(rawZero, second),
            new[] { Receipt(1, "hero-right") }, HeroRecruitmentFingerprint.Kind, false),
            "seed the second land-zero epoch with a different seat");
        var left = Actor(-1);
        var right = Actor(1);
        File.WriteAllBytes(HeroRecruitment.ArchivePath, archive.Encode());
        Load(rawSeven, ("hero-left", left.p), ("hero-right", right.p));
        Check(HeroRecruitment.IsPurchased(left.a) && !HeroRecruitment.IsPurchased(right.a),
            "an unclaimed epoch cannot introduce a projected conflict");
        Check(archive.EnsureContext(context, second, true), "both projected claims now belong to slot seven");
        File.WriteAllBytes(HeroRecruitment.ArchivePath, archive.Encode());
        Load(rawSeven, ("hero-left", left.p), ("hero-right", right.p));
        string state = HeroRecruitment.DescribeForTests();
        Check(state.Contains("kind=conflict ") && state.Contains("unresolved=True") && !HeroRecruitment.CanPurchase
            && !HeroRecruitment.IsPurchased(left.a) && !HeroRecruitment.IsPurchased(right.a),
            "disagreeing projected seats quarantine without restoring either hero");

        Load(rawSeven.Replace("\"land\":7", "\"land\":3", StringComparison.Ordinal),
            ("hero-left", left.p), ("hero-right", right.p));
        state = HeroRecruitment.DescribeForTests();
        Check(state.Contains("unresolved=True") && !state.Contains("kind=conflict "),
            "wrong JSON land cannot match either projected epoch");
        island.land = 0;
        Load(rawSeven, ("hero-left", left.p), ("hero-right", right.p));
        state = HeroRecruitment.DescribeForTests();
        Check(state.Contains("unresolved=True") && !state.Contains("kind=conflict "),
            "slot seven is not trusted for projection while the native island still reports land zero");
        island.land = 3;
        var divergent = new HeroRecruitment.LoadCapture();
        divergent.Begin(island);
        divergent.End(true);
        Check(HeroRecruitment.DescribeForTests() == state && !HeroRecruitment.CanPurchase,
            "native land three in slot seven is rejected before resolving receipts");
    }

    static bool NativeSaveAllowed()
    {
        var method=typeof(HeroNativeRights).GetMethod("Prepare",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
        return (bool)method.Invoke(null,new object[]{GlobalSaveData.loaded});
    }

    static void ConflictingFingerprint()
    {
        Reset();var a=Actor(-1);HeroRecruitment.Observe(a.a);
        Check(HeroRecruitment.TryPurchase(out _),"collision test has a paid runtime receipt");
        byte[] before=File.ReadAllBytes(HeroRecruitment.ArchivePath);
        Save("before-purchase",("collision-owner",a.p));
        Check(File.ReadAllBytes(HeroRecruitment.ArchivePath).SequenceEqual(before),"same fingerprint conflicting purchase cannot overwrite old snapshot");
        // issue #153 re-baseline: the native wallet is the authority now — it stages the paid receipt,
        // and the sidecar mirror keeping its older bytes no longer degrades the session to readonly.
        Check(HeroRecruitment.IsPurchased(a.a)&&!HeroRecruitment.CanPurchase,"conflict preserves the paid runtime owner and blocks further charges");
    }
}
