using System;
using System.Linq;
using UnityEngine;
using KingdomEnhancedMod;
internal static partial class Program
{
    private static void Setup(int biomeIndex = 5, int land = 11)
    {
        BiomeHolder.Inst.BiomeIndex = biomeIndex;
        MountIslandGemRewards.Clear();GameObject.All.Clear();GameObject.Scans=0;Time.unscaledTime=1;IslandSaveData.registeredPersistents.Clear();IslandSaveData.idsByObject.Clear();IslandSaveData.objectsByID.Clear();
        NetworkBigBoss.IsOnline=false;NetworkBigBoss.HasWorldAuth=true;ModConfig.Enabled.Value=true;ModConfig.CrossWorldMountsEnabled.Value=true;ExtensionIslandRuntime.BindingReady=true;ExtensionIslandRuntime.OnResolve=null;ExtensionIslandRuntime.Calls=0;CoinCourierGround.Standable=true;Level.isGenerating=false;Resources.FailAfter=int.MaxValue;Resources.OmitChest=false;
        var layer=new GameObject("GameLayer");var level=new GameObject("Level");level.transform.SetParent(layer.transform,false);var l=level.AddComponent<Level>();var ground=new GameObject("Ground").AddComponent<BoxCollider2D>();ground.bounds=new Bounds{min=new Vector3(-100,0),max=new Vector3(100,0)};l.GroundCollider=ground;World.GroundCollider=ground;
        Managers.Inst=new Managers{game=new Game(),world=new World{gameLayer=layer.transform},level=l,kingdom=new Kingdom(),payables=new PayableManager()};
        GlobalSaveData.loaded=new GlobalSaveData();CampaignSaveData.current=new CampaignSaveData();GlobalSaveData.loaded.campaigns.Add(CampaignSaveData.current);GlobalSaveData.loaded.prefs.contents[HeavyShieldSaveSchema.Key]="{\"version\":4,\"campaigns\":[{\"slot\":0,\"guid\":\""+A+"\",\"islands\":[]}]}";CampaignSaveData.current.islands[11]=new IslandSaveData{land=11};CampaignSaveData.current.islands[13]=new IslandSaveData{land=13};for(int n=0;n<14;n++)CampaignSaveData.current._islands.Add(null);CampaignSaveData.current._islands[11]=CampaignSaveData.current.islands[11];CampaignSaveData.current._islands[13]=CampaignSaveData.current.islands[13];
        CampaignSaveData.current.BiomeIndex = biomeIndex;
        CampaignSaveData.current.CurrentLand = Managers.Inst.game.currentLand = land;
        var ready=MountIslandGemRewards.BeginLevelLoad(Managers.Inst.level); MountIslandGemRewards.EndLevelLoad(ready,true);
        Resources.Prefab=new GameObject("GemChestFixedAmount");Resources.Prefab.SetActive(false);Resources.Prefab.AddComponent<Chest>();Resources.Prefab.AddComponent<FixedTransform>();Resources.Prefab.AddComponent<Collider2D>();Resources.Prefab.AddComponent<Persistent>().path="Prefabs/Objects/GemChestFixedAmount";Resources.Prefab.SetActive(true);IslandSaveData.registeredPersistents.Clear();
    }
    private static Chest[] Boxes()=>Managers.Inst.world.gameLayer.GetComponentsInChildren<Chest>(true);
    private static Chest Restore(int index,float localY=0)
    {
        var go=UnityEngine.Object.Instantiate(Resources.Prefab,Managers.Inst.world.gameLayer,false);
        go.name="KEM.MountIslandGems.v1/"+A+"/11/1/"+index;go.GetComponent<Chest>().currencyAmount=7;
        go.transform.localPosition=new Vector3(10+index*10,localY,1.5f);
        CampaignSaveData.current.GetIsland(11).objects.Add(new IslandSaveData.ObjectData{uniqueID="saved-"+index,name=go.name,prefabPath="Prefabs/Objects/GemChestFixedAmount",localPosition=go.transform.localPosition});
        return go.GetComponent<Chest>();
    }
    private static void Save(bool marker = true, bool normal = true, bool dropRow = false, int land = 11)
    {
        var capture = MountIslandGemRewards.BeginIslandSave(0, land, 0);
        var island = CampaignSaveData.current.GetIsland(land);
        IslandSaveData.CurrentlySavingIsland = island;
        island.NativeCapture();
        if (dropRow && island.objects.Count > 0) island.objects.RemoveAt(0);
        if (marker) MountIslandGemRewards.ObserveMarker(island, true);
        IslandSaveData.idsByObject.Clear();
        IslandSaveData.objectsByID.Clear();
        IslandSaveData.CurrentlySavingIsland = null;
        MountIslandGemRewards.EndIslandSave(capture, normal);
    }

    private static void RemoveRawSlot(int land, bool shortRows)
    {
        var campaign = CampaignSaveData.current;
        campaign.islands.Remove(land);
        var rows = campaign._islands;
        if (shortRows)
        {
            if (rows.Count > land) rows.RemoveRange(land, rows.Count - land);
        }
        else
        {
            while (rows.Count <= land) rows.Add(null);
            rows[land] = null;
        }
    }

    private static T PayableAt<T>(float x) where T : Payable, new()
    {
        var payable = new GameObject(typeof(T).Name).AddComponent<T>();
        payable.transform.position = new Vector3(x, 0);
        return payable;
    }

    static partial void RuntimeTests()
    {
        Test("runtime prepares all four native fixed boxes without template writes",()=>{Setup();MountIslandGemRewards.Tick();Equal(4,Boxes().Length);Equal(28,Boxes().Sum(c=>c.currencyAmount));Equal(true,Boxes().All(c=>c.isFixedAmount && c.currencyType==CurrencyType.Gems && c.GetComponent<Persistent>().ShouldPersist()));Equal(1,Resources.Prefab.GetComponent<Chest>().currencyAmount);MountIslandGemRewards.Tick();Equal(4,Boxes().Length);});
        Test("runtime issues on Egypt 7/8/9 and leaves Greece 7/8/9 native", () =>
        {
            for (int land = 7; land <= 9; land++)
            {
                Setup(6, land);
                MountIslandGemRewards.Tick();
                Equal(4, Boxes().Length);
                Equal(28, Boxes().Sum(chest => chest.currencyAmount));
                Setup(5, land);
                MountIslandGemRewards.Tick();
                Equal(0, Boxes().Length);
            }
        });
        Test("dense trees and bushes leave room for four seven-gem chests", () =>
        {
            Setup(6, 7);
            Managers.Inst.payables.AllPayables = Enumerable.Range(0, 45)
                .Select<int, Payable>(i => i % 2 == 0 ? PayableAt<PayableTree>(-88 + 4 * i)
                    : PayableAt<PayableBush>(-88 + 4 * i)).ToArray();
            MountIslandGemRewards.Tick();
            var boxes = Boxes();
            Equal(4, boxes.Length);
            Equal(true, boxes.All(chest => chest.currencyAmount == 7 && chest.currencyType == CurrencyType.Gems));
        });
        Test("interactive payables require six meters of clearance even at expanded offsets", () =>
        {
            Setup();
            Managers.Inst.level.GroundCollider.bounds = new Bounds
                { min = new Vector3(-112, 0), max = new Vector3(112, 0) };
            var payables = Enumerable.Range(0, 10).Select(i => PayableAt<Payable>(-78 + 4 * i)).ToArray();
            Managers.Inst.payables.AllPayables = payables;
            MountIslandGemRewards.Tick();
            var boxes = Boxes();
            Equal(4, boxes.Length);
            Equal(-84f, boxes.Min(chest => chest.transform.position.x));
            Equal(true, boxes.All(chest => payables.All(payable =>
                Math.Abs(chest.transform.position.x - payable.transform.position.x) >= 6f)));
        });
        Test("dense interactive mounds spaced every eight meters fall back to two-point-five meter clearance", () =>
        {
            Setup(6, 7);
            var payables = Enumerable.Range(0, 23).Select(i => PayableAt<Payable>(-88 + 8 * i)).ToArray();
            Managers.Inst.payables.AllPayables = payables;
            MountIslandGemRewards.Tick();
            var boxes = Boxes();
            Equal(4, boxes.Length);
            Equal(28, boxes.Sum(chest => chest.currencyAmount));
            Equal(true, boxes.All(chest => payables.All(payable =>
                Math.Abs(chest.transform.position.x - payable.transform.position.x) >= 2.5f)));
        });
        Test("interactive payables blocking all offsets prevent the entire batch", () =>
        {
            Setup();
            Managers.Inst.level.GroundCollider.bounds = new Bounds
                { min = new Vector3(-112, 0), max = new Vector3(112, 0) };
            Managers.Inst.payables.AllPayables = Enumerable.Range(0, 27)
                .Select(i => PayableAt<Payable>(-108 + 4 * i)).ToArray();
            MountIslandGemRewards.Tick();
            Equal(0, Boxes().Length);
        });
        Test("incomplete creation rolls back before interaction and never remints",()=>{Setup();Resources.FailAfter=2;MountIslandGemRewards.Tick();Equal(0,Boxes().Length);Resources.FailAfter=10;MountIslandGemRewards.Tick();Equal(0,Boxes().Length);});
        Test("owner identity, feature OFF and wrong income block issuance",()=>{Setup();ExtensionIslandRuntime.BindingReady=false;MountIslandGemRewards.Tick();Equal(0,Boxes().Length);ExtensionIslandRuntime.BindingReady=true;ModConfig.CrossWorldMountsEnabled.Value=false;MountIslandGemRewards.Tick();Equal(0,Boxes().Length);ModConfig.CrossWorldMountsEnabled.Value=true;Managers.Inst.game.currentLevelConfig.incomeMultiplier=2;MountIslandGemRewards.Tick();Equal(0,Boxes().Length);});
        Test("unopened global-only prepare stays native and cannot publish live",()=>{Setup();MountIslandGemRewards.Tick();Equal(true,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));var prefs=GlobalSaveData.loaded.prefs;var p=MountIslandGemRewards.BeginPrepare(prefs);prefs.NativePrepare();MountIslandGemRewards.EndPrepare(p,true);Equal(false,prefs.contents.ContainsKey(MountIslandGemRewardState.Key));});
        Test("exact marker publishes only complete native rows; prepare checks copy",()=>{Setup();MountIslandGemRewards.Tick();Save();Equal(true,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));var prefs=GlobalSaveData.loaded.prefs;var p=MountIslandGemRewards.BeginPrepare(prefs);prefs.NativePrepare();MountIslandGemRewards.EndPrepare(p,true);Equal(Saved(A,1),prefs.contents[MountIslandGemRewardState.Key]);});
        Test("wrong marker, failed capture and missing row cannot issue marker",()=>{Setup();MountIslandGemRewards.Tick();Save(marker:false);Equal(false,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));Save(normal:false);Equal(false,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));Save(dropRow:true);Equal(false,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));});
        Test("stale scene capture cannot stage",()=>{Setup();MountIslandGemRewards.Tick();var c=MountIslandGemRewards.BeginIslandSave(0,11,0);var island=CampaignSaveData.current.GetIsland(11);IslandSaveData.CurrentlySavingIsland=island;island.NativeCapture();MountIslandGemRewards.ObserveMarker(island,true);IslandSaveData.idsByObject.Clear();IslandSaveData.objectsByID.Clear();Managers.Inst.world.gameLayer=new GameObject("replacement").transform;MountIslandGemRewards.EndIslandSave(c,true);Equal(false,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));});
        Test("saved batch with no boxes prevents cold-read regrant",()=>{Setup();GlobalSaveData.loaded.prefs.contents[MountIslandGemRewardState.Key]=Saved(A,1);MountIslandGemRewards.Tick();Equal(0,Boxes().Length);});
        Test("owned boxes without marker fail closed",()=>{Setup();var go=UnityEngine.Object.Instantiate(Resources.Prefab,Managers.Inst.world.gameLayer,false);go.name="KEM.MountIslandGems.v1/"+A+"/11/1/0";MountIslandGemRewards.Tick();Equal(1,Boxes().Length);});
        Test("OFF and menu preserve native loot and allow exact capture",()=>{Setup();MountIslandGemRewards.Tick();ModConfig.Enabled.Value=false;Managers.Inst.game.state=Game.State.Menu;MountIslandGemRewards.Tick();Equal(4,Boxes().Length);Save();Equal(true,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));});
        Test("Prefs copied key mismatch refuses unsafe payload",()=>{Setup();MountIslandGemRewards.Tick();Save();var prefs=GlobalSaveData.loaded.prefs;var p=MountIslandGemRewards.BeginPrepare(prefs);prefs.NativePrepare();prefs.srzEntries.Clear();bool threw=false;try{MountIslandGemRewards.EndPrepare(p,true);}catch(InvalidOperationException){threw=true;}Equal(true,threw);});
        Test("owned native spill drains same iterator before save and preserves fade",()=>{Setup();MountIslandGemRewards.Tick();var iterator=new Chest._SpillCurrency_d__26{__4__this=Boxes()[0]};Equal(true,iterator.MoveNext());Equal(7,iterator.Drops);Equal(3,iterator.__1__state);Equal(0,iterator.FadeCalls);Equal(false,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));Save();Equal(true,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));Equal(false,iterator.MoveNext());Equal(1,iterator.FadeCalls);});
        Test("nonowned original chest spill remains timed and never blocks save",()=>{Setup();MountIslandGemRewards.Tick();var iterator=new Chest._SpillCurrency_d__26{__4__this=Resources.Prefab.GetComponent<Chest>()};iterator.MoveNext();Equal(0,iterator.Drops);Equal(1,iterator.__1__state);Equal(true,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));});
        Test("owned spill native exception latches unknown and refuses writes",()=>{Setup();MountIslandGemRewards.Tick();var iterator=new Chest._SpillCurrency_d__26{__4__this=Boxes()[0],ThrowNative=true};bool threw=false;try{iterator.MoveNext();}catch(Exception){threw=true;}Equal(true,threw);Equal(false,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));});
        Test("source island voyage save stages even after CurrentLand changes",()=>{Setup();MountIslandGemRewards.Tick();CampaignSaveData.current.CurrentLand=13;Save();Equal(true,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));var prefs=GlobalSaveData.loaded.prefs;var p=MountIslandGemRewards.BeginPrepare(prefs);prefs.NativePrepare();MountIslandGemRewards.EndPrepare(p,true);Equal(Saved(A,1),prefs.contents[MountIslandGemRewardState.Key]);});
        Test("repeated and nested capture markers stay exact and idempotent",()=>{Setup();MountIslandGemRewards.Tick();var outer=MountIslandGemRewards.BeginIslandSave(0,11,0);var inner=MountIslandGemRewards.BeginIslandSave(0,13,0);MountIslandGemRewards.EndIslandSave(inner,true);var island=CampaignSaveData.current.GetIsland(11);IslandSaveData.CurrentlySavingIsland=island;island.NativeCapture();MountIslandGemRewards.ObserveMarker(island,true);MountIslandGemRewards.ObserveMarker(island,true);IslandSaveData.idsByObject.Clear();IslandSaveData.objectsByID.Clear();IslandSaveData.CurrentlySavingIsland=null;MountIslandGemRewards.EndIslandSave(outer,true);MountIslandGemRewards.EndIslandSave(outer,true);Equal(true,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));});
        Test("two islands grant independently and returning never adds another batch",()=>{Setup();MountIslandGemRewards.Tick();Save();var originalLayer=Managers.Inst.world.gameLayer;var originalLevel=Managers.Inst.level;var next=new GameObject("island13");var nextLevel=new GameObject("level13").AddComponent<Level>();nextLevel.transform.SetParent(next.transform,false);nextLevel.GroundCollider=World.GroundCollider;Managers.Inst.world.gameLayer=next.transform;Managers.Inst.level=nextLevel;Managers.Inst.game.currentLand=13;CampaignSaveData.current.CurrentLand=13;var ready=MountIslandGemRewards.BeginLevelLoad(nextLevel);MountIslandGemRewards.EndLevelLoad(ready,true);MountIslandGemRewards.Tick();Equal(4,Boxes().Length);Managers.Inst.world.gameLayer=originalLayer;Managers.Inst.level=originalLevel;Managers.Inst.game.currentLand=11;CampaignSaveData.current.CurrentLand=11;ready=MountIslandGemRewards.BeginLevelLoad(originalLevel);MountIslandGemRewards.EndLevelLoad(ready,true);MountIslandGemRewards.Tick();Equal(4,Boxes().Length);Equal(28,Boxes().Sum(c=>c.currencyAmount));});
        Test("prefab income and owner mismatch never mint",()=>{Setup();Managers.Inst.level.GroundCollider=new GameObject("wrong ground").AddComponent<BoxCollider2D>();MountIslandGemRewards.Tick();Equal(0,Boxes().Length);});
        Test("restored batch capture failure cannot save missing unopened boxes",()=>{Setup();GlobalSaveData.loaded.prefs.contents[MountIslandGemRewardState.Key]=Saved(A,1);Restore(0);Restore(1);MountIslandGemRewards.Tick();Save(marker:false);Equal(false,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));Save();Equal(true,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));});
        Test("restored OFF boxes still validate capture and preserve prior batch",()=>{Setup();GlobalSaveData.loaded.prefs.contents[MountIslandGemRewardState.Key]=Saved(A,1);Restore(0);ModConfig.Enabled.Value=false;MountIslandGemRewards.Tick();Save(dropRow:true);Equal(false,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));});
        Test("skipped native Prefs Prepare cannot silently write old serialized entries",()=>{Setup();MountIslandGemRewards.Tick();Save();var scope=MountIslandGemRewards.BeginPrepare(GlobalSaveData.loaded.prefs);bool threw=false;try{MountIslandGemRewards.EndPrepare(scope,false);}catch(InvalidOperationException){threw=true;}Equal(true,threw);});
        Test("scene success witness requires exact config and completed load",()=>{Setup();Managers.Inst.game.currentLevelConfig=new LevelConfig();MountIslandGemRewards.Tick();Equal(0,Boxes().Length);var load=MountIslandGemRewards.BeginLevelLoad(Managers.Inst.level);MountIslandGemRewards.EndLevelLoad(load,false);MountIslandGemRewards.Tick();Equal(0,Boxes().Length);load=MountIslandGemRewards.BeginLevelLoad(Managers.Inst.level);MountIslandGemRewards.EndLevelLoad(load,true);MountIslandGemRewards.Tick();Equal(4,Boxes().Length);});
        Test("new load revokes prior success before native body",()=>{Setup();var load=MountIslandGemRewards.BeginLevelLoad(Managers.Inst.level);MountIslandGemRewards.Tick();Equal(0,Boxes().Length);MountIslandGemRewards.EndLevelLoad(load,true);Level.isGenerating=true;MountIslandGemRewards.Tick();Equal(0,Boxes().Length);Level.isGenerating=false;Time.unscaledTime+=1;MountIslandGemRewards.Tick();Equal(4,Boxes().Length);});
        Test("durable GUID resolver does not need palace or HeavyShield money-ready",()=>{Setup();Equal(true,MountIslandGemRewards.TryReadDurableGuid(GlobalSaveData.loaded,CampaignSaveData.current,out string guid,out int slot));Equal(A,guid);Equal(0,slot);});
        Test("durable GUID resolver waits for absent map and rejects duplicate slot",()=>{Setup();var prefs=GlobalSaveData.loaded.prefs;string raw=prefs.contents[HeavyShieldSaveSchema.Key];prefs.contents.Remove(HeavyShieldSaveSchema.Key);Equal(false,MountIslandGemRewards.TryReadDurableGuid(GlobalSaveData.loaded,CampaignSaveData.current,out _,out _));prefs.contents[HeavyShieldSaveSchema.Key]="{\"version\":4,\"campaigns\":[{\"slot\":0,\"guid\":\""+A+"\",\"islands\":[]},{\"slot\":0,\"guid\":\""+B+"\",\"islands\":[]}]}";Equal(false,MountIslandGemRewards.TryReadDurableGuid(GlobalSaveData.loaded,CampaignSaveData.current,out _,out _));prefs.contents[HeavyShieldSaveSchema.Key]=raw;Equal(true,MountIslandGemRewards.TryReadDurableGuid(GlobalSaveData.loaded,CampaignSaveData.current,out _,out _));});
        Test("durable GUID double-owner read rejects mid-read raw campaign change",()=>{Setup();ExtensionIslandRuntime.Calls=0;ExtensionIslandRuntime.OnResolve=()=>{if(ExtensionIslandRuntime.Calls==2)CampaignSaveData.current=new CampaignSaveData();};Equal(false,MountIslandGemRewards.TryReadDurableGuid(GlobalSaveData.loaded,CampaignSaveData.current,out _,out _));});
        Test("source batch payload changed after bind prevents issuance and preserves bytes",()=>{Setup();ExtensionIslandRuntime.BindingReady=false;MountIslandGemRewards.Tick();ExtensionIslandRuntime.BindingReady=true;GlobalSaveData.loaded.prefs.contents[MountIslandGemRewardState.Key]="future unknown";MountIslandGemRewards.Tick();Equal(0,Boxes().Length);Equal("future unknown",GlobalSaveData.loaded.prefs.contents[MountIslandGemRewardState.Key]);});
        Test("malformed native clone rolls back root even when Chest component missing",()=>{Setup();Resources.OmitChest=true;MountIslandGemRewards.Tick();Equal(0,Managers.Inst.world.gameLayer.GetComponentsInChildren<Persistent>(true).Length);});
        Test("native FixedTransform Start cannot move owned boxes off probed ground",()=>{Setup();Managers.Inst.world.gameLayer.position=new Vector3(0,5,0);MountIslandGemRewards.Tick();Equal(4,Boxes().Length);foreach(var chest in Boxes()){chest.GetComponent<FixedTransform>().Fix();Equal(0f,chest.transform.position.y);Equal(1.5f,chest.transform.localPosition.z);}Equal(.875f,Resources.Prefab.GetComponent<FixedTransform>().y);});
        Test("restored native fixed transform preserves saved position through Start",()=>{Setup();GlobalSaveData.loaded.prefs.contents[MountIslandGemRewardState.Key]=Saved(A,1);var chest=Restore(0,-3);chest.GetComponent<FixedTransform>().Fix();MountIslandGemRewards.Tick();Equal(-3f,chest.transform.localPosition.y);chest.GetComponent<FixedTransform>().Fix();Equal(-3f,chest.transform.localPosition.y);});
        Test("loaded saved boxes bind before first Tick or native trigger",()=>{Setup();GlobalSaveData.loaded.prefs.contents[MountIslandGemRewardState.Key]=Saved(A,1);var chest=Restore(0,-4);var load=MountIslandGemRewards.BeginLevelLoad(Managers.Inst.level);MountIslandGemRewards.EndLevelLoad(load,true);Equal(-4f,chest.GetComponent<FixedTransform>().y);var spill=new Chest._SpillCurrency_d__26{__4__this=chest};spill.MoveNext();Equal(7,spill.Drops);Equal(false,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));});
        Test("capture observer never creates missing raw native island slots",()=>{Setup();MountIslandGemRewards.Tick();CampaignSaveData.current._islands.Clear();CampaignSaveData.current.GetterCalls=0;var scope=MountIslandGemRewards.BeginIslandSave(0,11,0);MountIslandGemRewards.EndIslandSave(scope,true);Equal(0,CampaignSaveData.current.GetterCalls);Equal(0,CampaignSaveData.current._islands.Count);Equal(false,MountIslandGemRewards.CanSave(GlobalSaveData.loaded));});
        foreach (bool shortRows in new[] { true, false })
        {
            string shape = shortRows ? "short list" : "null slot";
            foreach (var (biome, land, bit) in new[] { (6, 7, 1), (6, 8, 2), (6, 9, 4), (5, 11, 1), (5, 13, 2), (5, 14, 4) })
            {
                Test($"first save creates raw island {land} from {shape}", () =>
                {
                    Setup(biome, land);
                    RemoveRawSlot(land, shortRows);
                    var campaign = CampaignSaveData.current;
                    MountIslandGemRewards.Tick();
                    Equal(4, Boxes().Length);
                    Equal(0, campaign.GetterCalls);
                    Save(land: land);
                    Equal(1, campaign.GetterCalls);
                    var island = campaign._islands[land];
                    Equal(0, island.land);
                    Equal(true, MountIslandGemRewards.CanSave(GlobalSaveData.loaded));

                    var prefs = GlobalSaveData.loaded.prefs;
                    var prepare = MountIslandGemRewards.BeginPrepare(prefs);
                    prefs.NativePrepare();
                    MountIslandGemRewards.EndPrepare(prepare, true);
                    string batch = Saved(A, bit);
                    Equal(batch, prefs.contents[MountIslandGemRewardState.Key]);
                    var payload = System.Text.Json.Nodes.JsonNode.Parse(NativePayload(batch));
                    var islands = payload["campaigns"][0]["_islands"].AsArray();
                    islands.Clear();
                    for (int i = 0; i < land; i++) islands.Add(null);
                    islands.Add(System.Text.Json.Nodes.JsonNode.Parse("{\"objects\":" + JsonUtility.ToJson(island.objects, false) + "}"));
                    Equal(true, MountIslandGemRewards.CanWriteNativePayload("/test/save", "global-v16", Zip(payload.ToJsonString()), out _));
                });
            }

            foreach (var (marker, normal) in new[] { (false, true), (false, false), (true, false) })
            {
                Test($"first save from {shape} fails closed with marker={marker}, normal={normal}", () =>
                {
                    Setup();
                    RemoveRawSlot(11, shortRows);
                    MountIslandGemRewards.Tick();
                    Equal(4, Boxes().Length);
                    Save(marker: marker, normal: normal);
                    Equal(false, MountIslandGemRewards.CanSave(GlobalSaveData.loaded));
                    Equal(false, MountIslandGemRewards.CanWriteNativePayload("/test/save", "global-v16", Zip(NativePayload(null)), out string reason));
                    Equal("gem-native-capture-unsafe", reason);
                });
            }

            foreach (bool restored in new[] { false, true })
            {
                Test($"staged island missing its raw row ({shape}, restored={restored}) fails closed", () =>
                {
                    Setup();
                    GlobalSaveData.loaded.prefs.contents[MountIslandGemRewardState.Key] = Saved(A, 1);
                    if (restored)
                    {
                        Restore(0);
                        MountIslandGemRewards.Tick();
                        Equal(true, MountIslandGemRewards.CanSave(GlobalSaveData.loaded));
                    }
                    RemoveRawSlot(11, shortRows);
                    MountIslandGemRewards.Tick();
                    Save();
                    Equal(false, MountIslandGemRewards.CanSave(GlobalSaveData.loaded));
                    Equal(false, MountIslandGemRewards.CanWriteNativePayload("/test/save", "global-v16", Zip(NativePayload(Saved(A, 1))), out string reason));
                    Equal("gem-native-capture-unsafe", reason);
                });
            }
        }
        foreach (var (biome, land) in new[] { (6, 7), (5, 11) })
        {
            Test($"first save with land zero stages the marker in slot {land}", () =>
            {
                Setup(biome, land);
                var campaign = CampaignSaveData.current;
                campaign._islands[land] = null;
                var island = campaign.GetIsland(land);
                MountIslandGemRewards.Tick();
                Equal(4, Boxes().Length);
                campaign.GetterCalls = 0;
                Save(land: land);
                Equal(0, island.land);
                Equal(1, campaign.GetterCalls);
                Equal(true, MountIslandGemRewards.CanSave(GlobalSaveData.loaded));
                var prefs = GlobalSaveData.loaded.prefs;
                var prepare = MountIslandGemRewards.BeginPrepare(prefs);
                prefs.NativePrepare();
                MountIslandGemRewards.EndPrepare(prepare, true);
                Equal(Saved(A, 1), prefs.contents[MountIslandGemRewardState.Key]);
            });
            Test($"wrong nonzero land cannot stage the marker in slot {land}", () =>
            {
                Setup(biome, land);
                var island = CampaignSaveData.current.GetIsland(land);
                MountIslandGemRewards.Tick();
                Equal(4, Boxes().Length);
                island.land = 3;
                Save(land: land);
                Equal(false, MountIslandGemRewards.CanSave(GlobalSaveData.loaded));
            });
        }
        Test("warm completed Tick performs no owner reads, scans or writer allocation",()=>{Setup();MountIslandGemRewards.Tick();Save();var field=typeof(MountIslandGemRewards).GetField("_writer",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);object before=field.GetValue(null);Equal(false,before==null);int calls=ExtensionIslandRuntime.Calls,scans=GameObject.Scans;for(int n=0;n<50;n++){Time.unscaledTime++;MountIslandGemRewards.Tick();}Equal(calls,ExtensionIslandRuntime.Calls);Equal(scans,GameObject.Scans);Equal(true,ReferenceEquals(before,field.GetValue(null)));});
        Test("no successful scene witness means Tick cannot poll native catalog",()=>{Setup();MountIslandGemRewards.BeginLevelLoad(Managers.Inst.level);int calls=ExtensionIslandRuntime.Calls;for(int n=0;n<30;n++){Time.unscaledTime++;MountIslandGemRewards.Tick();}Equal(calls,ExtensionIslandRuntime.Calls);});
        Test("successful native prepare wakes deferred GUID work immediately",()=>{Setup();ExtensionIslandRuntime.BindingReady=false;MountIslandGemRewards.Tick();Equal(0,Boxes().Length);ExtensionIslandRuntime.BindingReady=true;MountIslandGemRewards.EndPrepare(null,true);MountIslandGemRewards.Tick();Equal(4,Boxes().Length);});
        Test("pool or layer replacement does not remint same-session batch",()=>{Setup();MountIslandGemRewards.Tick();Managers.Inst.world.gameLayer=new GameObject("new layer").transform;MountIslandGemRewards.Tick();Equal(0,Boxes().Length);});
    }
}
