using System.Text.Json.Nodes;
using KingdomEnhancedMod;
using UnityEngine;

internal static class PerIslandUnlockRegression
{
    private static long next = 16000000;
    private static int checks;

    internal static void Run()
    {
        checks = 0;
        SailAndReturn();
        RollbackAndCancel();
        MigrateFullyOccupiedIslands();
        IsolateSlotsAndChallenges();
        Console.WriteLine($"PASS per-island unlock lifecycle: {checks} checks");
    }

    private static void SailAndReturn()
    {
        var env = Setup();
        var island0 = env.campaigns[0]._islands[0];
        Load(0, island0);
        var mold0 = Pay(HeavyShieldPurchaseKind.Mold);
        var left0 = Pay(HeavyShieldPurchaseKind.ExtraLeft);
        var right0 = Pay(HeavyShieldPurchaseKind.ExtraRight);
        var leftSoldier = BuySoldier(HeavyShieldPurchaseKind.ShieldLeft, island0, "left0");
        var rightSoldier = BuySoldier(HeavyShieldPurchaseKind.ShieldRight, island0, "right0");
        Save(island0, leftSoldier, rightSoldier);
        var paidRow0 = Parse(Key(env)).Campaigns.Single().Islands.Single();
        Check(paidRow0.MoldReceipt == mold0.Receipt.ToString("D") && paidRow0.Claims.Count == 2,
            "island0 publishes its mold and both careers");

        var island1 = Generate(0, 1);
        CheckLocked("new island1");
        var mold1 = Pay(HeavyShieldPurchaseKind.Mold);
        var right1 = Pay(HeavyShieldPurchaseKind.ExtraRight);
        Save(island1);
        var saved = Parse(Key(env)).Campaigns.Single();
        Check(saved.Islands[0].MoldReceipt == paidRow0.MoldReceipt
            && saved.Islands[0].Claims.Select(c => c.Receipt).SequenceEqual(paidRow0.Claims.Select(c => c.Receipt)),
            "saving island1 preserves island0's mold and both soldiers");

        ModConfig.HeavyShieldEnabled.Value = false;
        var returned = Load(0, island0);
        Check(!HeavyShieldIdentity.GetQuotaView().Ready
            && (HeavyShieldIdentity.Current.MoldReceipt, HeavyShieldIdentity.Current.LeftExtraReceipt,
                HeavyShieldIdentity.Current.RightExtraReceipt)
                == (mold0.Receipt.ToString("D"), left0.Receipt.ToString("D"), right0.Receipt.ToString("D")),
            "return while disabled retains island0 receipts and closes purchase admission");
        ModConfig.HeavyShieldEnabled.Value = true;
        HeavyShieldPersistence.TickBinding();
        var view = HeavyShieldIdentity.GetQuotaView();
        Check(view.Ready && !view.Unknown && view.MoldUnlocked && view.LeftExtra && view.RightExtra
            && view.LeftLimit == 2 && view.RightLimit == 2 && view.LeftOccupied == 1 && view.RightOccupied == 1,
            "reenabling restores island0's purchased limits and occupation");
        var restored = ReadSoldiers(returned);
        Check(restored["left0"].Side == HeavyShieldQuota.Side.Left
            && restored["right0"].Side == HeavyShieldQuota.Side.Right
            && restored["left0"].Receipt.ToString("D") == paidRow0.Claims.Single(c => c.NativeId == "left0").Receipt
            && restored["right0"].Receipt.ToString("D") == paidRow0.Claims.Single(c => c.NativeId == "right0").Receipt,
            "island0 restores both exact soldier identities");

        Load(0, island1);
        view = HeavyShieldIdentity.GetQuotaView();
        Check(view.Ready && !view.Unknown && view.MoldUnlocked && !view.LeftExtra && view.RightExtra
            && view.LeftLimit == 1 && view.RightLimit == 2 && view.LeftOccupied == 0 && view.RightOccupied == 0
            && HeavyShieldIdentity.Current.MoldReceipt == mold1.Receipt.ToString("D")
            && HeavyShieldIdentity.Current.RightExtraReceipt == right1.Receipt.ToString("D")
            && HeavyShieldIdentity.Current.LeftExtraReceipt == null
            && HeavyShieldIdentity.CanReservePurchase(HeavyShieldPurchaseKind.ExtraLeft)
            && !HeavyShieldIdentity.CanReservePurchase(HeavyShieldPurchaseKind.ExtraRight),
            "return to island1 restores its mold and right extra only after the settings toggle");
    }

    private static void RollbackAndCancel()
    {
        var env = Setup();
        var island0 = env.campaigns[0]._islands[0];
        Load(0, island0);
        Check(HeavyShieldIdentity.TryReservePurchase(HeavyShieldPurchaseKind.Mold, out var stale)
            && HeavyShieldIdentity.ValidatePurchase(stale), "island0 arms a native mold payment");
        var island1 = Generate(0, 1);
        Check(!HeavyShieldIdentity.ValidatePurchase(stale)
            && HeavyShieldIdentity.CompleteGemPayment(stale) == HeavyShieldCommitResult.Rejected,
            "an armed island0 lease cannot validate or complete on island1");
        CheckLocked("island1 after stale completion");

        Check(HeavyShieldIdentity.TryReservePurchase(HeavyShieldPurchaseKind.Mold, out var cancelled)
            && HeavyShieldIdentity.ValidatePurchase(cancelled)
            && !HeavyShieldIdentity.CanReservePurchase(HeavyShieldPurchaseKind.Mold),
            "island1 arms one unsettled native payment");
        Check(HeavyShieldIdentity.ConfirmUnpaidCancellation(cancelled)
            && !HeavyShieldIdentity.ValidatePurchase(cancelled), "confirmed unpaid cancellation clears the exact lease");
        CheckLocked("island1 after unpaid cancellation");
        Save(island1);
        string lockedKey = Key(env);
        Pay(HeavyShieldPurchaseKind.Mold);
        Check(Key(env) == lockedKey && HeavyShieldIdentity.GetQuotaView().MoldUnlocked,
            "unsaved island1 payment is visible only live");
        Load(0, island1);
        CheckLocked("island1 after rolling back to its saved locked row");
        Check(Key(env) == lockedKey, "rollback leaves the native key byte-identical");

        var fresh = Setup();
        Generate(0, 0);
        Generate(0, 1);
        var island2 = Generate(0, 2);
        Pay(HeavyShieldPurchaseKind.Mold);
        island2.isNew = false;
        island2.playTimeDays = 1;
        Generate(0, 3);
        CheckLocked("island3 after leaving unsaved paid island2");
        Prepare(fresh.prefs);
        Check(Parse(Key(fresh)).Campaigns.Count == 0,
            "the paid origin cannot be enrolled as an unpaid historical baseline");
        Load(0, island2);
        Check(HeavyShieldIdentity.GetQuotaView().Unknown && !HeavyShieldIdentity.GetQuotaView().MoldUnlocked
            && !HeavyShieldIdentity.CanReservePurchase(HeavyShieldPurchaseKind.Mold),
            "unsaved newly generated island2 reload quarantines and cannot charge again");
    }

    private static void MigrateFullyOccupiedIslands()
    {
        var env = Setup();
        var island0 = env.campaigns[0]._islands[0];
        var island1 = AddIsland(0, 1);
        var campaign = new HeavyShieldSavedCampaign
        {
            Guid = HeavyShieldSaveCodec.NewGuid(), MoldReceipt = HeavyShieldSaveCodec.NewGuid(),
            LeftExtraReceipt = HeavyShieldSaveCodec.NewGuid(), RightExtraReceipt = HeavyShieldSaveCodec.NewGuid(),
        };
        foreach (var native in new[] { island1, island0 })
        {
            var saved = new HeavyShieldSavedIsland { Land = native.land,
                HashKind = HeavyShieldSnapshotFingerprint.CanonicalKind,
                SnapshotHash = HeavyShieldSnapshotFingerprint.Hash(campaign.Guid, 0, native.land, native.Json) };
            for (int i = 0; i < 4; i++)
            {
                string id = $"legacy-{native.land}-{i}";
                native.objects.Add(new() { Pointer = Ptr(), uniqueID = id });
                saved.Claims.Add(new() { Receipt = HeavyShieldSaveCodec.NewGuid(), NativeId = id,
                    Side = i < 2 ? HeavyShieldQuota.Side.Left : HeavyShieldQuota.Side.Right,
                    Phase = HeavyShieldSavedClaimPhase.Soldier, Durability = 70 + i });
            }
            campaign.Islands.Add(saved);
        }
        var legacy = new HeavyShieldSaveDocument { Version = 5, Campaigns = { campaign } };
        Check(HeavyShieldSaveCodec.TrySerialize(legacy, out var raw, out _), "fully occupied v5 serializes");
        env.prefs.contents[HeavyShieldSaveSchema.Key] = raw;
        CheckLegacyIsland(island0, campaign, campaign.MoldReceipt);
        CheckLegacyIsland(island1, campaign,
            HeavyShieldSaveCodec.DeriveMigratedReceipt(campaign.Guid, 0, 1, "mold", campaign.MoldReceipt));
        Check(Key(env) == raw, "v5 native authority stays intact until a save");
        var island2 = Generate(0, 2);
        CheckLocked("first new island after v5 migration");
        Save(island2);
        string v6 = Key(env);
        var wire = JsonNode.Parse(v6);
        var wireCampaign = wire["campaigns"][0].AsObject();
        Check(wire["version"].GetValue<int>() == 6
            && !wireCampaign.ContainsKey("moldReceipt") && !wireCampaign.ContainsKey("leftExtraReceipt")
            && !wireCampaign.ContainsKey("rightExtraReceipt") && wireCampaign["islands"].AsArray().Count == 3,
            "native Prepare publishes pure v6 JSON for both historical islands and locked island2");

        Setup(v6);
        var cold0 = CampaignSaveData.current._islands[0];
        var cold1 = AddIsland(0, 1);
        foreach (var pair in new[] { (cold0, island0), (cold1, island1) })
            foreach (var row in pair.Item2.objects)
                pair.Item1.objects.Add(new() { Pointer = Ptr(), uniqueID = row.uniqueID });
        var cold2 = AddIsland(0, 2);
        CheckLegacyIsland(cold0, campaign, campaign.MoldReceipt);
        CheckLegacyIsland(cold1, campaign,
            HeavyShieldSaveCodec.DeriveMigratedReceipt(campaign.Guid, 0, 1, "mold", campaign.MoldReceipt));
        Load(0, cold2);
        CheckLocked("cold v6 reload of island2");
    }

    private static void CheckLegacyIsland(IslandSaveData island, HeavyShieldSavedCampaign campaign, string mold)
    {
        var actors = Load(0, island);
        var view = HeavyShieldIdentity.GetQuotaView();
        Check(view.Ready && !view.Unknown && view.MoldUnlocked && view.LeftExtra && view.RightExtra
            && view.LeftOccupied == 2 && view.RightOccupied == 2 && HeavyShieldIdentity.Current.MoldReceipt == mold,
            $"historical island{island.land} restores all four occupants with local extras");
        var careers = ReadSoldiers(actors);
        foreach (var claim in campaign.Islands.Single(i => i.Land == island.land).Claims)
        {
            var career = careers[claim.NativeId];
            Check(career.Receipt.ToString("D") == claim.Receipt && career.Side == claim.Side
                && HeavyShieldIdentity.TryGetCombatState(career, out var combat) && combat.Durability == claim.Durability,
                $"historical soldier {claim.NativeId} restores exact receipt, side and v5 durability");
        }
    }

    private static void IsolateSlotsAndChallenges()
    {
        var env = Setup(slots: 2);
        var slot0 = env.campaigns[0]._islands[0];
        Load(0, slot0);
        string guid0 = HeavyShieldIdentity.Current.Guid;
        var mold = Pay(HeavyShieldPurchaseKind.Mold);
        Save(slot0);
        Focus(1, env.campaigns[1]._islands[0]);
        HeavyShieldPersistence.TickBinding();
        var slot1 = Generate(1, 0);
        CheckLocked("slot1 challenge0 land0");
        Check(HeavyShieldIdentity.Current.Guid != guid0, "same land in slot1 has different campaign lineage");
        Save(slot1);
        Load(0, slot0);
        Check(HeavyShieldIdentity.Current.MoldReceipt == mold.Receipt.ToString("D")
            && HeavyShieldIdentity.GetQuotaView().MoldUnlocked, "slot0 restores its unlock after saving slot1");

        var challenge1 = Setup(Key(env), challenge: 1, slots: 2);
        var newLand0 = Generate(0, 0);
        CheckLocked("slot0 challenge1 land0");
        Check(HeavyShieldIdentity.Current.Guid == guid0 && HeavyShieldIdentity.Current.Challenge == 1,
            "challenge1 uses the same campaign GUID and land under a distinct challenge");
        Save(newLand0);
        string bothChallenges = Key(challenge1);
        var sameCampaign = Parse(bothChallenges).Campaigns.Single(c => c.Slot == 0);
        Check(sameCampaign.Islands.Single(i => i.Challenge == 0 && i.Land == 0).MoldReceipt == mold.Receipt.ToString("D")
            && sameCampaign.Islands.Single(i => i.Challenge == 1 && i.Land == 0).MoldReceipt == null,
            "both challenges persist independent rows for slot0 land0");
        var coldChallenge1 = Setup(bothChallenges, challenge: 1, slots: 2);
        Load(0, coldChallenge1.campaigns[0]._islands[0]);
        CheckLocked("cold slot0 challenge1 land0");
        var challenge0 = Setup(bothChallenges, slots: 2);
        Load(0, challenge0.campaigns[0]._islands[0]);
        Check(HeavyShieldIdentity.GetQuotaView().MoldUnlocked
            && HeavyShieldIdentity.Current.MoldReceipt == mold.Receipt.ToString("D"),
            "challenge0 land0 restores its own unlock after publishing challenge1 land0");
        Load(1, challenge0.campaigns[1]._islands[0]);
        CheckLocked("cold slot1 with matching challenge and land");
    }

    private static GlobalSaveData Setup(string key = null, int challenge = 0, int slots = 1)
    {
        var env = new GlobalSaveData { Pointer = Ptr(), prefs = new() { Pointer = Ptr() }, currentChallenge = challenge };
        if (key != null) env.prefs.contents[HeavyShieldSaveSchema.Key] = key;
        GlobalSaveData._loaded = env;
        Managers.Inst = new Managers { game = new Game { Pointer = Ptr() }, world = new World { Pointer = Ptr() } };
        for (int slot = 0; slot < slots; slot++)
        {
            env.campaigns.Add(new() { Pointer = Ptr() });
            AddIsland(slot, 0);
        }
        Focus(0, env.campaigns[0]._islands[0]);
        Time.time = 0;
        Time.timeScale = 1;
        ModConfig.Enabled.Value = ModConfig.HeavyShieldEnabled.Value = true;
        Game.SavingEnabled = NetworkBigBoss.HasWorldAuth = true;
        NetworkBigBoss.IsOnline = false;
        IslandSaveData.isSavingGame = false;
        IslandSaveData.CurrentlySavingIsland = null;
        HeavyShieldRuntime.AttachSucceeds = HeavyShieldRuntime.PreflightSucceeds = true;
        HeavyShieldRuntime.DeferAttach = false;
        return env;
    }

    private static IslandSaveData AddIsland(int slot, int land)
    {
        var table = GlobalSaveData._loaded.campaigns[slot]._islands;
        var island = new IslandSaveData { Pointer = Ptr(), land = land, Json = $"{{\"land\":{land},\"rev\":1}}" };
        if (land == table.Count) table.Add(island);
        else table[land] = island;
        return island;
    }

    private static void Focus(int slot, IslandSaveData island)
    {
        GlobalSaveData._loaded.currentCampaign = slot;
        CampaignSaveData.current.CurrentIsland = island;
        CampaignSaveData.current.CurrentLand = island.land;
        Managers.Inst.game.currentLand = island.land;
        Managers.Inst.game.state = Game.State.Playing;
        Managers.Inst.world.gameLayer = Root().Add<Transform>();
    }

    private static IslandSaveData Generate(int slot, int land)
    {
        var island = AddIsland(slot, land);
        island.isNew = true;
        Focus(slot, island);
        var campaign = CampaignSaveData.current;
        var capture = HeavyShieldPersistence.BeginNativeGeneration(campaign);
        HeavyShieldPersistence.EndNativeGeneration(capture, campaign, true);
        HeavyShieldPersistence.TickBinding();
        Check(HeavyShieldIdentity.Current is { Unknown: false } live && live.Land == land && live.Slot == slot,
            $"native generation installs slot{slot} island{land}");
        return island;
    }

    private static Dictionary<string, Archer> Load(int slot, IslandSaveData island)
    {
        Focus(slot, island);
        var capture = HeavyShieldPersistence.BeginNativeIslandLoad(island);
        var actors = new Dictionary<string, Archer>();
        foreach (var row in island.objects)
        {
            var root = Root();
            actors.Add(row.uniqueID, root.Add<Archer>());
            var local = HeavyShieldPersistence.BeginNativeLoadRow(capture, row);
            HeavyShieldPersistence.ObserveNativeLoadRow(capture, row, root.Add<Persistent>());
            HeavyShieldPersistence.EndNativeLoadRow(local);
        }
        HeavyShieldPersistence.EndNativeIslandLoad(capture, true);
        HeavyShieldPersistence.TickBinding();
        return actors;
    }

    private static Dictionary<string, HeavyShieldCareerHandle> ReadSoldiers(Dictionary<string, Archer> actors)
    {
        var careers = new Dictionary<string, HeavyShieldCareerHandle>();
        foreach (var (id, actor) in actors)
        {
            Check(HeavyShieldIdentity.TryGetSoldier(actor, out var handle), "native row binds soldier " + id);
            careers.Add(id, handle);
        }
        return careers;
    }

    private static HeavyShieldPurchaseLease Pay(HeavyShieldPurchaseKind kind)
    {
        Check(HeavyShieldIdentity.TryReservePurchase(kind, out var lease)
            && HeavyShieldIdentity.ValidatePurchase(lease)
            && HeavyShieldIdentity.CompleteGemPayment(lease) == HeavyShieldCommitResult.Applied,
            "native payment settles " + kind);
        return lease;
    }

    private static (Persistent Root, string Id) BuySoldier(HeavyShieldPurchaseKind kind, IslandSaveData island, string id)
    {
        var bow = Root();
        bow.Tag = "Bow";
        var tool = bow.Add<DroppableTool>();
        Check(HeavyShieldIdentity.TryReservePurchase(kind, out var lease)
            && HeavyShieldIdentity.ValidatePurchase(lease)
            && HeavyShieldIdentity.BindIssuedPaidBow(lease, tool) == HeavyShieldCommitResult.Applied, "paid bow " + id);
        var soldier = Root().Add<Archer>();
        tool.pickedUp = true;
        HeavyShieldPromotionBridge.Before(Root().Add<Peasant>(), tool, out var promotion);
        bow.activeInHierarchy = false;
        HeavyShieldIdentity.ObservePoolDespawn(bow, 0);
        HeavyShieldPromotionBridge.After(soldier, promotion);
        HeavyShieldPromotionBridge.Finally(promotion);
        Check(HeavyShieldIdentity.TryGetSoldier(soldier, out var handle) && handle.Receipt == lease.Receipt,
            "paid bow promotes exact soldier " + id);
        island.objects.Add(new() { Pointer = Ptr(), uniqueID = id });
        return (soldier.gameObject.Add<Persistent>(), id);
    }

    private static void Save(IslandSaveData island, params (Persistent Root, string Id)[] soldiers)
    {
        var env = GlobalSaveData._loaded;
        IslandSaveData.isSavingGame = true;
        IslandSaveData.CurrentlySavingIsland = island;
        var capture = HeavyShieldPersistence.BeginNativeIslandSave(env.currentCampaign, island.land, env.currentChallenge);
        foreach (var (root, id) in soldiers) HeavyShieldPersistence.ObserveNativeId(capture, root, id);
        HeavyShieldPersistence.ObserveNativeIslandCaptured(capture, island);
        HeavyShieldPersistence.EndNativeIslandSave(capture, true);
        IslandSaveData.isSavingGame = false;
        IslandSaveData.CurrentlySavingIsland = null;
        Prepare(env.prefs);
        Check(Key(env) == env.prefs.SerializedContents[HeavyShieldSaveSchema.Key],
            $"island{island.land} save reaches the native Prefs copy");
    }

    private static void Prepare(PrefsSaveData prefs)
    {
        var capture = HeavyShieldPersistence.BeginNativePrefsPrepare(prefs);
        prefs.CopyToSerializedEntries();
        HeavyShieldPersistence.EndNativePrefsPrepare(capture, true);
    }

    private static void CheckLocked(string context)
    {
        var view = HeavyShieldIdentity.GetQuotaView();
        Check(view.Ready && !view.Unknown && !view.MoldUnlocked && !view.LeftExtra && !view.RightExtra
            && view.LeftLimit == 1 && view.RightLimit == 1 && view.LeftOccupied == 0 && view.RightOccupied == 0,
            context + " has locked entitlements and empty independent quota");
        Check(HeavyShieldIdentity.CanReservePurchase(HeavyShieldPurchaseKind.Mold)
            && !HeavyShieldIdentity.CanReservePurchase(HeavyShieldPurchaseKind.ExtraLeft)
            && !HeavyShieldIdentity.CanReservePurchase(HeavyShieldPurchaseKind.ExtraRight)
            && !HeavyShieldIdentity.CanReservePurchase(HeavyShieldPurchaseKind.ShieldLeft)
            && !HeavyShieldIdentity.CanReservePurchase(HeavyShieldPurchaseKind.ShieldRight)
            && HeavyShieldIdentity.StatusText.Contains("本岛盾模未解锁"), context + " quotes only the local mold");
    }

    private static string Key(GlobalSaveData env) => env.prefs.contents[HeavyShieldSaveSchema.Key];
    private static HeavyShieldSaveDocument Parse(string raw)
    {
        Check(HeavyShieldSaveCodec.TryParse(raw, out var doc, out var reason), "published key parses: " + reason);
        return doc;
    }

    private static IntPtr Ptr() => new(++next);
    private static GameObject Root() => new(++next, (int)next);
    private static void Check(bool ok, string label)
    {
        checks++;
        if (!ok) throw new Exception("per-island identity: " + label);
    }
}
