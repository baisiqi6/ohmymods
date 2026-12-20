using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    private static int _checks;
    private static void Check(bool value, string name) { _checks++; if (!value) throw new Exception("FAIL " + name); }
    private static void Next() { Time.frameCount++; Time.unscaledTime += .6f; Time.time += .6f; }
    // The performance suite calls this two-parameter setup via reflection.
    private static void Setup(bool mold = false, bool greek = false)
        => SetupWithNativeSorting(mold, greek, sortingOrder: 0, sortingLayerID: 0);

    private static SpriteRenderer SetupWithNativeSorting(bool mold, bool greek, int sortingOrder, int sortingLayerID)
    {
        Check(CustomShopStocks.Shield.ReleaseAll(), "test world returns exact prior stock fields before reset");
        ModConfig.HeavyShieldEnabled.Value = ModConfig.Enabled.Value = true;
        // Each case is an independent process/world in effect, without running Unity/IL2CPP initialization.
        foreach (var name in new[] { "_object", "_points", "_kingdom", "_layer", "_postbox", "_renderers", "_v2", "_bowPrefab", "_bowPool", "_pools", "_paidBow" })
            typeof(HeavyShieldShopShell).GetField(name, BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);
        foreach (var name in new[] { "_clearing", "_retiring", "_menuSuspended", "_failureLogged", "_economyFault" })
            typeof(HeavyShieldShopShell).GetField(name, BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, false);
        foreach (var name in new[] { "_retryAt", "_cleanupRetryAt", "_nextBowCheck", "_nextSiteCheck" })
            typeof(HeavyShieldShopShell).GetField(name, BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, 0f);
        HeavyShieldIdentity.Ready = true; HeavyShieldIdentity.Unknown = false; HeavyShieldIdentity.Mold = mold;
        HeavyShieldIdentity.LeftExtra = false; HeavyShieldIdentity.RightExtra = false;
        HeavyShieldIdentity.Pending.Clear(); HeavyShieldIdentity.Paid.Clear();
        HeavyShieldIdentity.Reserves = HeavyShieldIdentity.GemCommits = HeavyShieldIdentity.BowBinds = HeavyShieldIdentity.Cancels = HeavyShieldIdentity.UnknownCalls = 0;
        HeavyShieldIdentity.ReserveCalls = HeavyShieldIdentity.SeenReceiptCount = 0;
        HeavyShieldIdentity.ReserveRefused = HeavyShieldIdentity.ReserveThrows = HeavyShieldIdentity.ReserveMalformed = HeavyShieldIdentity.ReserveThrowsAfterReservation = false;
        HeavyShieldIdentity.GemResult = HeavyShieldIdentity.BowResult = HeavyShieldCommitResult.Applied;
        HeavyShieldRuntime.CarrierPreflightReady = true;
        Pool.SpawnCalls = 0; Pool.ReturnNull = Pool.ThrowAfterSpawn = false; Pool.ReturnExisting = Pool.LastIssued = null;
        NetworkBigBoss.IsOnline = false; NetworkBigBoss.HasWorldAuth = true; IslandSaveData.isSavingGame = false;
        Time.unscaledTime = 100; Time.time = 100; Time.frameCount = 10; NetworkPostbox.Instance = new();
        BiomeHolder.Inst = new() { BiomeIndex = greek ? BiomeHolder.GreeceBiomeIndex : 0 };
        Managers.Inst = new(); var layer = new GameObject("GameLayer"); Managers.Inst.world.gameLayer = layer.transform;
        var kingdom = new GameObject("Kingdom").AddComponent<Kingdom>(); Managers.Inst.kingdom = kingdom;
        kingdom.playerOne = new GameObject("PlayerOne").AddComponent<Player>(); kingdom.playerTwo = new GameObject("PlayerTwo").AddComponent<Player>();
        var pool = new GameObject("ToolBow (Pool)").AddComponent<Pool>(); var prefab = new GameObject("ToolBow") { tag = "Bow" };
        prefab.AddComponent<DroppableTool>(); prefab.AddComponent<Persistent>(); prefab.AddComponent<SpriteRenderer>(); pool.prefab = prefab;
        Managers.Inst.pools = new GameObject("Pools").AddComponent<PoolManager>(); Managers.Inst.pools.BowPool = pool;
        var native = new GameObject("NativeBowShop"); native.transform.SetParent(layer.transform, false); native.transform.position = new(8, .875f, 0);
        var shop = native.AddComponent<PayableShop>(); native.AddComponent<ShopTag>().type = PayableShop.ShopType.Bow;
        var nativeRenderer = native.AddComponent<SpriteRenderer>();
        nativeRenderer.sprite = new Sprite { pivot = Vector2.zero };
        nativeRenderer.sortingOrder = sortingOrder;
        nativeRenderer.sortingLayerID = sortingLayerID;
        nativeRenderer.sharedMaterial = new object();
        Managers.Inst.payables.Items.Add(shop);
        HeavyShieldShopShell.Tick(true);
        return nativeRenderer;
    }
    private static PayableComponent Point(HeavyShieldPurchaseKind kind)
        => Managers.Inst.payables.Items.Single(p => p.gameObject.name == "shield_pay_" + kind);
    private static Player P1 => Managers.Inst.kingdom.playerOne;
    private static Player P2 => Managers.Inst.kingdom.playerTwo;
    private static void Fill(Player payer, CurrencyType currency, int price)
    { payer._floatingCurrency.Clear(); for (int i = 0; i < price; i++) payer._floatingCurrency.Add(new(currency)); }

    private static void FixedPricesAndReadonly()
    {
        Setup(); Check(NetworkPostbox.Instance.SemiStaticObjects.Count == 5, "five independently registered headers");
        foreach (var kind in Enum.GetValues<HeavyShieldPurchaseKind>())
        {
            var point = Point(kind); int price = HeavyShieldShopPayment.PriceFor(kind);
            Check(point.Price == price, "fixed price " + kind);
            Check(point.Currency == (HeavyShieldShopPayment.IsGem(kind) ? CurrencyType.Gems : CurrencyType.Coins), "fixed currency " + kind);
            Check(point.priceIncrease == 0, "zero native priceIncrease " + kind);
            Check(point.Owner.OnPay != null, "native owner callback " + kind);
        }
        var mold = Point(HeavyShieldPurchaseKind.Mold);
        Check(mold.Owner.CanPay(P1), "mold initial eligible");
        for (int i = 0; i < 5; i++) mold.Owner.CanPay(P1);
        Check(HeavyShieldIdentity.Reserves == 0, "CanPay never reserves");
        HeavyShieldRuntime.CarrierPreflightReady = false;
        Check(!mold.Owner.CanPay(P1), "carrier preflight prevents first charge");
        HeavyShieldRuntime.CarrierPreflightReady = true; HeavyShieldIdentity.Ready = false;
        Check(!mold.Owner.CanPay(P1), "identity readiness prevents first charge");
    }
    private static void GemPhases()
    {
        Setup();
        foreach (var kind in new[] { HeavyShieldPurchaseKind.Mold, HeavyShieldPurchaseKind.ExtraLeft, HeavyShieldPurchaseKind.ExtraRight })
        {
            var point = Point(kind); Check(point.Owner.CanPay(P1), "gem phase eligible " + kind);
            int writes = point.PriceWrites + point.CurrencyWrites;
            point.Start(P1); Check(HeavyShieldIdentity.Pending.Count == 1, "Started freezes one lease " + kind);
            Check(point.Owner.CanPay(P1), "own armed reservation remains CanPay " + kind);
            Check(!point.Owner.CanPay(P2), "different payer excluded " + kind);
            Fill(P1, CurrencyType.Gems, point.Price); point.CompleteNative(P1, false);
            Check(HeavyShieldIdentity.GemCommits == (int)kind + 1, "one gem commit " + kind);
            Check(point.PriceWrites + point.CurrencyWrites == writes, "OnPay preserves native price/currency " + kind);
            point.Owner.OnPay.Invoke(P1); Check(HeavyShieldIdentity.GemCommits == (int)kind + 1, "repeated OnPay ignored " + kind);
            Check(Point(HeavyShieldPurchaseKind.ShieldLeft).forceBlockPayment, "phase cannot switch during floating cleanup " + kind);
            Next(); HeavyShieldShopShell.Tick(true);
            Check(Point(HeavyShieldPurchaseKind.ShieldLeft).forceBlockPayment, "unsettled native floating still blocks " + kind);
            P1._floatingCurrency.Clear(); P1._completingPayable = null; P1._payState = Player.PayState.None;
            HeavyShieldShopShell.Tick(true); // same frame as earlier tick is now after original Completed frame.
            Check(!Point(HeavyShieldPurchaseKind.ShieldLeft).forceBlockPayment, "later driver phase after native cleanup " + kind);
        }
        Check(HeavyShieldIdentity.Mold && HeavyShieldIdentity.LeftExtra && HeavyShieldIdentity.RightExtra, "separate campaign gem purchases");
        Check(P1.WalletAdds == 0, "no fabricated gem refunds");
    }
    private static void Cancellation()
    {
        Setup(); var point = Point(HeavyShieldPurchaseKind.Mold); point.Start(P1); Fill(P1, CurrencyType.Gems, 2);
        P1.DelayDrop = true; HeavyShieldShopShell.CancelPendingTransactionsBeforeNativeSave();
        Check(P1.DropCalls > 0 && HeavyShieldIdentity.Cancels == 0, "Drop return with nonempty list is not refund proof");
        Check(HeavyShieldIdentity.Pending.Count == 1, "partial gem keeps lease until actual Clear");
        P1._floatingCurrency.Clear(); P1._payState = Player.PayState.None; P1._completingPayable = null;
        Next(); HeavyShieldShopShell.Tick(true);
        Check(HeavyShieldIdentity.Cancels == 1 && HeavyShieldIdentity.Pending.Count == 0, "confirmed native cleanup releases once");
        HeavyShieldShopShell.CancelPendingTransactionsBeforeNativeSave(); Next(); HeavyShieldShopShell.Tick(true);
        Check(HeavyShieldIdentity.Cancels == 1 && P1.WalletAdds == 0, "no repeated cancellation or wallet credit");
        Setup(true); point = Point(HeavyShieldPurchaseKind.ShieldRight); point.Start(P1); Fill(P1, CurrencyType.Coins, 3);
        HeavyShieldShopShell.CancelPendingTransactionsBeforeNativeSave();
        Check(HeavyShieldIdentity.Cancels == 1 && Pool.SpawnCalls == 0, "partial coin cancellation never issues");
        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); point.Start(P1); Fill(P1, CurrencyType.Gems, 1);
        P1.CancelTransaction(); P1.DropFloatingCurrency(); P1._payState = Player.PayState.None; // native release-button flow
        Next(); HeavyShieldShopShell.Tick(true);
        Check(HeavyShieldIdentity.Cancels == 1, "native cancellation observed without explicit save cancellation");
        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); point.Start(P1); Fill(P1, CurrencyType.Gems, 1); P1.ThrowAfterDrop = true;
        HeavyShieldShopShell.CancelPendingTransactionsBeforeNativeSave();
        Check(HeavyShieldIdentity.Unknown && HeavyShieldIdentity.Cancels == 0, "drop throw locks uncertainty even if list now empty");
    }
    private static void InvalidReceipts()
    {
        Setup(); var point = Point(HeavyShieldPurchaseKind.Mold); point.Start(P1);
        Fill(P1, CurrencyType.Gems, 4); P1._floatingCurrency[2].CurrencyType = CurrencyType.Coins; point.CompleteNative(P1);
        Check(HeavyShieldIdentity.GemCommits == 0 && HeavyShieldIdentity.Unknown, "mixed native currencies never commit");
        Check(P1.WalletAdds == 0 && HeavyShieldIdentity.Pending.Count == 1, "mixed floats retain unknown slot without refunds");
        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); point.Start(P1); Fill(P1, CurrencyType.Gems, 3); point.CompleteNative(P1);
        Check(HeavyShieldIdentity.GemCommits == 0 && HeavyShieldIdentity.Unknown, "wrong completed amount locks unknown");
        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); point.Start(P1); Fill(P1, CurrencyType.Gems, 4);
        P1._completingPayable = Point(HeavyShieldPurchaseKind.ExtraLeft); P1._payState = Player.PayState.Completed; point.Owner.OnPay.Invoke(P1);
        Check(HeavyShieldIdentity.GemCommits == 0 && !HeavyShieldIdentity.Unknown, "foreign completing payable ignored");
        P2._completingPayable = point; P2._payState = Player.PayState.Completed; Fill(P2, CurrencyType.Gems, 4); point.Owner.OnPay.Invoke(P2);
        Check(HeavyShieldIdentity.GemCommits == 0, "different Completed payer ignored");
    }
    private static void MoreTests()
    {
        Setup(true); var point = Point(HeavyShieldPurchaseKind.ShieldRight);
        Check(point.Owner.CanPay(P1), "coin recruitment ready"); point.Start(P1);
        Check(!Point(HeavyShieldPurchaseKind.ShieldLeft).Owner.CanPay(P2), "both side points compete for single rack slot");
        point.Start(P2); Check(HeavyShieldIdentity.Reserves == 1, "second Started cannot reserve same slot");
        Fill(P1, CurrencyType.Coins, 6); int writes = point.PriceWrites + point.CurrencyWrites; point.CompleteNative(P1);
        Check(Pool.SpawnCalls == 1 && HeavyShieldIdentity.BowBinds == 1, "one native ToolBow issued and identity-bound");
        Check(HeavyShieldIdentity.Paid[Pool.LastIssued].Side == HeavyShieldQuota.Side.Right, "selected right side stays fixed");
        Check(point.PriceWrites + point.CurrencyWrites == writes, "coin OnPay preserves price/currency");
        point.Owner.OnPay.Invoke(P1); Check(Pool.SpawnCalls == 1, "repeated native completion never reissues");
        Next(); HeavyShieldShopShell.Tick(true);
        Check(!Point(HeavyShieldPurchaseKind.ShieldLeft).Owner.CanPay(P1), "paid tool occupies rack and seat");
        var bow = Pool.LastIssued; var position = bow.transform.position;
        bow.friendlyClaimer = new GameObject("claimer"); bow.transform.position = new(7, 1, 0);
        HeavyShieldShopShell.ObservePaidBow(bow); Next(); HeavyShieldShopShell.Tick(true);
        Check(bow.transform.position.x == 7 && HeavyShieldIdentity.Paid.Count == 1, "claimed paid tool not stolen/reanchored");
        var ordinary = new GameObject("OrdinaryBow") { tag = "Bow" }.AddComponent<DroppableTool>();
        ordinary.transform.SetParent(Managers.Inst.world.gameLayer, false); ordinary.transform.position = new(9, 2, 0);
        HeavyShieldShopShell.ObservePaidBow(ordinary);
        Check(ordinary.transform.position.x == 9 && !ordinary.Fake && !ordinary.pickedUp, "ordinary Bow untouched by rack observer");

        Setup(true); point = Point(HeavyShieldPurchaseKind.ShieldLeft); point.Start(P1); Fill(P1, CurrencyType.Coins, 6);
        Pool.ReturnNull = true; point.CompleteNative(P1); point.Owner.OnPay.Invoke(P1); Next(); HeavyShieldShopShell.Tick(true);
        Check(HeavyShieldIdentity.Unknown && Pool.SpawnCalls == 1 && HeavyShieldIdentity.BowBinds == 0, "unknown null issuance locks without retry");
        HeavyShieldShopShell.CancelPendingTransactionsBeforeNativeSave();
        Check(HeavyShieldIdentity.Cancels == 0 && P1.WalletAdds == 0, "unknown issuance gets no native cancellation/refund replay");

        Setup(true); point = Point(HeavyShieldPurchaseKind.ShieldLeft); point.Start(P1); Fill(P1, CurrencyType.Coins, 6);
        HeavyShieldIdentity.BowResult = HeavyShieldCommitResult.Unknown; point.CompleteNative(P1);
        Check(HeavyShieldIdentity.Unknown && Pool.SpawnCalls == 1 && HeavyShieldIdentity.BowBinds == 1, "unknown binding keeps issued receipt");
        Check(Pool.LastIssued.Fake && Pool.LastIssued.pickedUp, "exact new unbound issue not left as free ordinary Bow");
        point.Owner.OnPay.Invoke(P1); Check(Pool.SpawnCalls == 1 && HeavyShieldIdentity.UnknownCalls == 1, "unknown hold once");

        Setup(true); point = Point(HeavyShieldPurchaseKind.ShieldLeft);
        var cachedGo = new GameObject("ToolBow cached active") { tag = "Bow" }; cachedGo.transform.SetParent(Managers.Inst.world.gameLayer, false);
        var cached = cachedGo.AddComponent<DroppableTool>(); cachedGo.AddComponent<Persistent>();
        Managers.Inst.pools.BowPool._activeCache.Add(cachedGo); Pool.ReturnExisting = cached;
        point.Start(P1); Fill(P1, CurrencyType.Coins, 6); point.CompleteNative(P1);
        Check(HeavyShieldIdentity.Unknown && HeavyShieldIdentity.BowBinds == 0, "cached active pool return is not a new paid issue");
        Check(!cached.Fake && !cached.pickedUp && cached.dropper == null, "cached active ordinary Bow fields not borrowed");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); point.Start(P1); Fill(P1, CurrencyType.Gems, 4);
        HeavyShieldIdentity.GemResult = HeavyShieldCommitResult.Rejected; point.CompleteNative(P1);
        Check(HeavyShieldIdentity.LastReason == "commit-rejected-refund-unproven", "definite commit rejection distinguished");
        point.Owner.OnPay.Invoke(P1); HeavyShieldShopShell.CancelPendingTransactionsBeforeNativeSave();
        Check(P1.WalletAdds == 0 && HeavyShieldIdentity.Cancels == 0 && HeavyShieldIdentity.GemCommits == 1, "unverified refund never invented or repeated");
        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); point.Start(P1); Fill(P1, CurrencyType.Gems, 4);
        HeavyShieldIdentity.GemResult = HeavyShieldCommitResult.Unknown; point.CompleteNative(P1);
        Check(HeavyShieldIdentity.LastReason == "commit-outcome-unknown", "unknown commit diagnostic distinguished");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); point.Start(P1); Fill(P1, CurrencyType.Gems, 4);
        P1._completingPayable = point; P1._payState = Player.PayState.Completed;
        HeavyShieldShopShell.Tick(false);
        Check(NetworkPostbox.Instance.SemiStaticObjects.Count == 5 && !point.forceBlockPayment, "retirement leaves Completed receipt available for native callback");
        point.CompleteNative(P1); Next(); HeavyShieldShopShell.Tick(false);
        Check(HeavyShieldIdentity.GemCommits == 1 && NetworkPostbox.Instance.SemiStaticObjects.Count == 0, "retirement after native cleanup only");
        Setup(true); point = Point(HeavyShieldPurchaseKind.ExtraLeft); point.gameObject.SetActive(false);
        Check(NetworkPostbox.Instance.SemiStaticObjects.Count == 5 && Point(HeavyShieldPurchaseKind.ShieldRight).Owner.CanPay(P1), "one hidden interaction does not destroy shop");
        Setup(true); Managers.Inst.game.state = Game.State.Menu; HeavyShieldShopShell.Tick(true);
        Check(NetworkPostbox.Instance.SemiStaticObjects.Count == 5 && !Point(HeavyShieldPurchaseKind.ShieldLeft).Owner.CanPay(P1), "pause retains five point shop without new fees");

        // The pure production receipt also proves same-frame deferral and callback reentrancy.
        Setup(true);
        var core = new HeavyShieldShopPayment(HeavyShieldPurchaseKind.ShieldLeft);
        Check(core.TryArm(11, 12, 13, true, HeavyShieldIdentity.TryReservePurchase, (l,r)=>{}), "production core arms immutable lease");
        var native = new HeavyShieldShopPayment.NativeReceipt(11, 12, 12, true, 6, CurrencyType.Coins, 6, i => CurrencyType.Coins);
        int commits = 0;
        var outcome = core.Complete(in native, 13, 20, true, lease =>
        {
            commits++; Check(core.Complete(in native, 13, 20, true, _ => throw new Exception("replay"), (l,r)=>{}) == HeavyShieldShopPayment.Outcome.Ignored, "reentrant callback sees latch");
            return HeavyShieldCommitResult.Applied;
        }, (l,r)=>{});
        Check(outcome == HeavyShieldShopPayment.Outcome.Applied && commits == 1, "one reentrant commit");
        Check(!core.ObserveSettled(20, true, true, true), "no same-frame phase switch");
        Check(core.ObserveSettled(21, true, true, true), "following native-cleaned frame can retire receipt");
        Check(!core.TryArm(1, 2, 3, false, HeavyShieldIdentity.TryReservePurchase, (l,r)=>{}), "false preflight no reservation");
    }
    public static int Main()
    {
        try
        {
            ForeignWorldDuringRestore(); InterruptedWithdrawal(); StockRelocation(); BambooLightRegression();
            NativeLightRegression(); FixedPricesAndReadonly(); GemPhases(); Cancellation(); InvalidReceipts();
            MoreTests(); VisualBorrowing(); BilateralPresentation(); LayerSortingMatchesNativeBand(); FailedStartedTests(); EgyptianShopPlacement();
#if ANDROID
            AndroidSharedPixelConsumer();
#endif
            Console.WriteLine("PASS " + _checks + " production payment/native adapter assertions");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
    private static void EgyptianShopPlacement()
    {
        Setup();
        HeavyShieldShopShell.Tick(false);
        BiomeHolder.Inst = new() { BiomeIndex = 6 };
        var kingdom = Managers.Inst.kingdom;
        var payables = Managers.Inst.payables.Items;
        var ground = payables.Single(p => p is PayableShop);
        var log = KingdomEnhancedPlugin.Instance.LogSource.Infos;
        log.Clear();
        kingdom.Left = -1;
        kingdom.Right = 1;
        void Retry()
        {
            Time.unscaledTime += 6f;
            HeavyShieldShopShell.Tick(true);
        }
        Retry();
        Retry();
        Check(log.Count(s => s.Contains("create skipped stage=find-position biome=6 left=-1 right=1 halfWidth=3.25")) == 1,
            "Egypt V2 sizing is logged once when finding a position fails");
        kingdom.Left = -20;
        kingdom.Right = 20;
        payables.Remove(ground);
        Retry();
        Retry();
        Check(log.Count(s => s.Contains("create skipped stage=ground-reference biome=6 left=-20 right=20 halfWidth=3.25")) == 1,
            "new ground-reference reason is logged once");
        payables.Add(ground);
        Retry();
        var visuals = typeof(HeavyShieldShopShell).GetField("_v2", BindingFlags.NonPublic | BindingFlags.Static);
        Check(visuals.GetValue(null) != null
            && NetworkPostbox.Instance.SemiStaticObjects.Count == 5,
            "Egypt creates the V2 shield shop after native ground becomes available");
    }
    private static void BambooLightRegression()
    {
        Setup(true);
        var owner = new GameObject("bamboo-light-owner"); owner.SetActive(false);
        var light = new CustomShopLighting("bamboo");
        Check(light.Attach(owner.transform, BiomeHolder.BambooBiomeIndex), "Bamboo attaches below an inactive shop root");
        var prop = owner.transform.children.Single().gameObject;
        var register = prop.GetComponentsInChildren<AutoLightRegister>(true).Single();
        Check(!register.nightLightOnly, "Bamboo Attach disables the cloned day/night writer before publication");
        Check(register.EnableCalls == 0 && !prop.activeInHierarchy, "Bamboo policy is configured before any first activation");
        owner.SetActive(true);
        Check(register.EnableCalls == 0, "shop activation leaves unsampled Bamboo prop unpublished");
        Blender.LightsOn = true; light.Tick(true);
        Check(prop.activeInHierarchy && register.EnableCalls == 1 && register.FirstEnableNightLightOnly == false,
            "first ambient activation exposes the corrected policy to native lifecycle boundary");
        light.Dispose();
        Check(prop.Destroyed && !prop.activeSelf && owner.transform.children.Count == 0, "Bamboo Dispose removes its exact clone");

        foreach (string fault in new[] { "missing-register", "multiple-registers", "silent-policy-write", "throw-policy-write", "missing-lamp" })
        {
            owner.SetActive(false); light = new CustomShopLighting(fault);
            UnityEngine.Object.BambooRegisterCount = fault == "missing-register" ? 0 : fault == "multiple-registers" ? 2 : 1;
            UnityEngine.Object.OmitBambooLamp = fault == "missing-lamp";
            AutoLightRegister.IgnoreNightLightOnlyWrites = fault == "silent-policy-write";
            AutoLightRegister.ThrowNightLightOnlyWrites = fault == "throw-policy-write";
            int created = UnityEngine.Object.InstantiateCalls, destroyed = UnityEngine.Object.DestroyCalls;
            try
            {
                Check(!light.Attach(owner.transform, BiomeHolder.BambooBiomeIndex), "Bamboo rejects " + fault);
                Check(UnityEngine.Object.InstantiateCalls == created + 1 && UnityEngine.Object.DestroyCalls == destroyed + 1,
                    "Bamboo failed Attach destroys exactly its new clone: " + fault);
                var rejected = UnityEngine.Object.LastInstantiated;
                Check(rejected.Destroyed && !rejected.activeSelf && owner.transform.children.Count == 0,
                    "Bamboo failed Attach leaves no published or parented clone: " + fault);
                Check(rejected.GetComponentsInChildren<AutoLightRegister>(true).All(r => r.EnableCalls == 0),
                    "Bamboo rejects before the first native activation: " + fault);
                light.Dispose();
                Check(UnityEngine.Object.DestroyCalls == destroyed + 1, "Bamboo failed Attach cleanup is idempotent: " + fault);
            }
            finally
            {
                UnityEngine.Object.BambooRegisterCount = 1; UnityEngine.Object.OmitBambooLamp = false;
                AutoLightRegister.IgnoreNightLightOnlyWrites = AutoLightRegister.ThrowNightLightOnlyWrites = false;
            }
        }
        foreach (int biome in new[] { 0, BiomeHolder.GreeceBiomeIndex })
        {
            owner.SetActive(false); light = new CustomShopLighting("fire-control");
            Check(light.Attach(owner.transform, biome), "Fire donor still attaches without a Bamboo registrar: " + biome);
            prop = owner.transform.children.Single().gameObject;
            Check(!prop.GetComponentInChildren<FirePlaceholder>(true).burnsAtNightOnly,
                "Fire donor retains its original pre-activation policy setup: " + biome);
            Check(prop.GetComponentsInChildren<AutoLightRegister>(true).Length == 0, "Fire donor does not acquire Bamboo components: " + biome);
            light.Dispose();
        }
    }
    private static void NativeLightRegression()
    {
        Setup(true);
        var owner = new GameObject("light-regression-owner"); owner.SetActive(false);
        var light = new CustomShopLighting("regression");
        Check(light.Attach(owner.transform, 0), "native light adapter attaches under inactive owner");
        var prop = owner.transform.children.Single().gameObject;
        owner.SetActive(true); Blender.LightsOn = true; light.Tick(true);
        Check(prop.activeSelf, "ambient sample enables owned prop");
        light.Dispose();
        Check(prop.Destroyed && !prop.activeSelf, "Dispose removes the exact owned lit prop");
        owner.SetActive(false); light = new CustomShopLighting("adoption");
        Check(light.Attach(owner.transform, 0), "adoption fixture attaches owned light");
        prop = owner.transform.children.Single().gameObject;
        var adopter = new GameObject("foreign-light-owner"); prop.transform.SetParent(adopter.transform, false);
        Blender.LightsOn = true; light.Tick(true);
        Check(!prop.activeSelf, "old helper cannot change adopted light active state");
        light.Dispose(); Check(!prop.Destroyed, "old helper cannot destroy adopted light");
        owner.SetActive(false); light = new CustomShopLighting("ground");
        Check(light.Attach(owner.transform, 0), "second native light adapter attaches");
        prop = owner.transform.children.Single().gameObject;
        Check(prop.transform.localPosition.y == 0, "native light root stays on shop ground");
        owner.SetActive(true); Blender.Throw = true;
        int logs = KingdomEnhancedPlugin.Instance.LogSource.Errors;
        for (int i = 0; i < 100; i++) { Time.time += .3f; light.Tick(true); }
        Check(KingdomEnhancedPlugin.Instance.LogSource.Errors - logs <= 3, "native sample failures do not flood logs");
        Blender.Throw = false; light.Dispose();
        owner.SetActive(false); light = new CustomShopLighting("failed-clone");
        GameObject.ThrowPlaceholderRead = true;
        Check(!light.Attach(owner.transform, 0), "unreadable cloned placeholder rejects attachment");
        GameObject.ThrowPlaceholderRead = false;
        Check(owner.transform.children.Count == 0, "failed attachment removes its unpublished clone");
        light.Dispose();
    }
    private static void StockRelocation()
    {
        Setup(true);
        var point = Point(HeavyShieldPurchaseKind.ShieldLeft); point.Start(P1); Fill(P1, CurrencyType.Coins, 6); point.CompleteNative(P1);
        var bow = Pool.LastIssued; HeavyShieldIdentity.TryGetPaidBow(bow, out var handle);
        bow.CurrentEnemyPolicy = PickUpPolicy.EnemyOnly;
        int births = Pool.SpawnCalls;
        Managers.Inst.kingdom.Left = -19; Next(); HeavyShieldShopShell.Tick(true);
        Check(!CustomShopStocks.Shield.Pending && bow.pickUpPolicy == PickUpPolicy.Anybody,
            "changed border inside existing footprint leaves stock untouched");
        Managers.Inst.kingdom.Left = 1; Next(); HeavyShieldShopShell.Tick(true);
        Check(CustomShopStocks.Shield.Pending && bow.pickUpPolicy == PickUpPolicy.Blocked && bow.CurrentEnemyPolicy == PickUpPolicy.Blocked,
            "territory withdrawal protects both pickup policies");
        Check(HeavyShieldShopShell.IsStockParked(bow) && bow.gameObject.activeInHierarchy && bow.GetComponent<Persistent>().ShouldPersist(),
            "withdrawal hides only paid visual and retains native active persistence");
        Next(); HeavyShieldShopShell.Tick(true); Next(); HeavyShieldShopShell.Tick(true);
        Check(!CustomShopStocks.Shield.Pending && bow.pickUpPolicy == PickUpPolicy.Anybody && bow.CurrentEnemyPolicy == PickUpPolicy.EnemyOnly,
            "new rack restores exact original policies");
        Check(bow.transform.position.x > 1 && Pool.SpawnCalls == births && HeavyShieldIdentity.Paid[bow] == handle,
            "relocation moves the same paid object without spawning or changing its identity");
        Check(!HeavyShieldShopShell.IsStockParked(bow), "new rack returns owned shield visibility");
        foreach (string exit in new[] { "feature-off", "online-host", "online-client", "world-loss" })
        {
            Check(CustomShopStocks.Shield.Capture(bow, Managers.Inst.world.gameLayer), "terminal test holds exact stock " + exit);
            bool enabled = exit != "feature-off";
            if (exit.StartsWith("online")) { NetworkBigBoss.IsOnline = true; NetworkBigBoss.HasWorldAuth = exit == "online-host"; }
            var oldWorld = Managers.Inst.world.gameLayer;
            if (exit == "world-loss") Managers.Inst.world.gameLayer = new GameObject("replacement-world").transform;
            bool onlineHost = exit == "online-host";
            Check(CustomShopStocks.Shield.CheckContext(enabled) && CustomShopStocks.Shield.Pending == onlineHost,
                "context retains stock only on the online host " + exit);
            if (onlineHost)
                Check(bow.pickUpPolicy == PickUpPolicy.Blocked && bow.CurrentEnemyPolicy == PickUpPolicy.Blocked
                    && CustomShopStocks.Shield.ReleaseAll(), "online host retains both protections until explicit teardown");
            Check(bow.pickUpPolicy == PickUpPolicy.Anybody && bow.CurrentEnemyPolicy == PickUpPolicy.EnemyOnly
                && !HeavyShieldShopShell.IsStockParked(bow), "terminal leaves usable visible stock " + exit);
            NetworkBigBoss.IsOnline = false; NetworkBigBoss.HasWorldAuth = true; Managers.Inst.world.gameLayer = oldWorld;
        }
    }
    private static void InterruptedWithdrawal()
    {
        foreach (bool failTeardown in new[] { false, true })
        {
            Setup(true);
            var point = Point(HeavyShieldPurchaseKind.ShieldLeft); point.Start(P1); Fill(P1, CurrencyType.Coins, 6); point.CompleteNative(P1);
            var bow = Pool.LastIssued; bow.CurrentEnemyPolicy = PickUpPolicy.EnemyOnly;
            Managers.Inst.payables.BlockAllSites = true;
            NetworkPostbox.Instance.ThrowNextDeregister = failTeardown;
            Managers.Inst.kingdom.Left = 1; Next(); HeavyShieldShopShell.Tick(true);
            if (!failTeardown)
            {
                Next(); HeavyShieldShopShell.Tick(true);
                Check(CustomShopStocks.Shield.Pending, "no-site flow retains explicit rebuild responsibility");
                Managers.Inst.game.state = Game.State.Menu; Next(); HeavyShieldShopShell.Tick(true);
                Check(CustomShopStocks.Shield.Pending && bow.pickUpPolicy == PickUpPolicy.Blocked,
                    "pause retains pending same-world stock without exposing payment");
                Managers.Inst.game.state = Game.State.Playing;
            }
            else Check(!CustomShopStocks.Shield.Pending && !HeavyShieldShopShell.IsStockParked(bow),
                "failed teardown aborts hold before retrying cleanup");
            ModConfig.HeavyShieldEnabled.Value = false;
            Next(); HeavyShieldShopShell.Tick(false); Next(); HeavyShieldShopShell.Tick(false);
            Check(!CustomShopStocks.Shield.Pending && bow.pickUpPolicy == PickUpPolicy.Anybody
                && bow.CurrentEnemyPolicy == PickUpPolicy.EnemyOnly && !HeavyShieldShopShell.IsStockParked(bow),
                "real disabled Tick restores stock and cannot replay old withdrawal");
        }
    }
    private static void ForeignWorldDuringRestore()
    {
        Setup(true);
        var point = Point(HeavyShieldPurchaseKind.ShieldLeft); point.Start(P1); Fill(P1, CurrencyType.Coins, 6); point.CompleteNative(P1);
        var bow = Pool.LastIssued; bow.CurrentEnemyPolicy = PickUpPolicy.EnemyOnly;
        Managers.Inst.kingdom.Left = 1; Next(); HeavyShieldShopShell.Tick(true);
        Check(CustomShopStocks.Shield.Pending, "foreign world fixture starts with held exact stock");
        var foreign = new GameObject("foreign-stock-world"); foreign.transform.position = new Vector3(400, 0, 0);
        bow.OnEnemyPolicyWrite = value =>
        {
            if (value != PickUpPolicy.EnemyOnly) return;
            bow.OnEnemyPolicyWrite = null; bow.transform.SetParent(foreign.transform, false);
        };
        Next(); HeavyShieldShopShell.Tick(true); Next(); HeavyShieldShopShell.Tick(true);
        Check(bow.transform.IsChildOf(foreign.transform) && bow.transform.position.x >= 400,
            "marker cannot move foreign-world tool after controller ends old lease");
    }
    private static void VisualBorrowing()
    {
        Setup(true); var point = Point(HeavyShieldPurchaseKind.ShieldLeft); point.Start(P1); Fill(P1, CurrencyType.Coins, 6); point.CompleteNative(P1);
        var bow = Pool.LastIssued; var body = bow.GetComponent<SpriteRenderer>(); var nativeSprite = body.sprite;
        var marker = bow.GetComponent<HeavyShieldPaidBowVisual>();
        Check(marker != null && !body.enabled && bow._rigidbody.isKinematic, "paid identity borrows native visibility/physics");
        Check(body.sprite == nativeSprite, "native Bow sprite asset unchanged");
        var placed = bow.transform.position; bow.transform.position = new(6, 2, 0); Next(); HeavyShieldShopShell.Tick(true);
        Check(bow.transform.position.x == 6, "same paid life anchored only once");
        Check(HeavyShieldIdentity.TryGetPaidBow(bow, out var handle), "relocation retains the paid tool handle");
        var relocated = new Vector3(12, 3, 0);
        Check(marker.Place(bow, in handle, relocated) && bow.transform.position == relocated,
            "same paid tool follows a new rack position");
        Check(bow.transform.children.Count(t => t.gameObject.name == "KEM_PaidShield") == 1,
            "relocation reuses the owned shield visual");
        bow.friendlyClaimer = new GameObject("relocation claimant");
        Check(!marker.Place(bow, in handle, new Vector3(14, 3, 0)) && bow.transform.position == relocated,
            "relocation cannot move a claimed paid tool");
        bow.friendlyClaimer = null;
        marker.SetParked(true); SpriteRenderer.IgnoreEnabledWrites = true;
        bool refusedSilentRestore = false;
        try { marker.SetParked(false); } catch (InvalidOperationException) { refusedSilentRestore = true; }
        Check(refusedSilentRestore && marker.IsParked(), "silent native visibility restore retains responsibility");
        SpriteRenderer.IgnoreEnabledWrites = false; marker.SetParked(false);
        Check(!marker.IsParked(), "confirmed native visibility restore ends responsibility");
        bow.gameObject.SetActive(false);
        Check(body.enabled && !bow._rigidbody.isKinematic, "native pool disable returns borrowed fields");
        Check(HeavyShieldIdentity.Paid.Count == 1, "visual disable never releases paid career");
        bow.gameObject.SetActive(true); HeavyShieldIdentity.Paid.Clear();
        Check(body.enabled && body.sprite == nativeSprite, "ordinary pooled reuse retains native appearance");
        Check(HeavyShieldArt.TryGetPaidShieldSprite(out var shield) && shield.rect.width == 19 && shield.rect.height == 30, "final independent paid shield dimensions");
        Check(shield.texture.width == 19 && shield.texture.height == 30, "paid shield owns independent PNG texture");
        Check(shield.pivot.x == .5f && shield.pivot.y == 0 && shield.pixelsPerUnit == 48f, "paid shield bottom-center pivot and shop PPU");
    }
    private static void BilateralPresentation()
    {
        var bays = new[] {
            (HeavyShieldPurchaseKind.ExtraLeft, -2.25f),
            (HeavyShieldPurchaseKind.ShieldLeft, -1.3125f),
            (HeavyShieldPurchaseKind.Mold, 0f),
            (HeavyShieldPurchaseKind.ShieldRight, 1.46875f),
            (HeavyShieldPurchaseKind.ExtraRight, 2.375f)
        };
        foreach (bool greek in new[] { false, true })
        foreach (var kind in new[] { HeavyShieldPurchaseKind.ShieldLeft, HeavyShieldPurchaseKind.ShieldRight })
        {
            Setup(true, greek);
            string world = greek ? "Greece" : "Medieval";
            foreach (var (bay, x) in bays)
            {
                var payable = Point(bay);
                Check(payable.transform.localPosition.x == x && payable.indicatorOffset == new Vector2(0, .65f),
                    $"{world}: {bay} payment point and indicator align with the bay");
                Check(payable.payablePlacementExclusionDistance == (bay == HeavyShieldPurchaseKind.Mold ? 3.25f : 0f),
                    $"{world}: {bay} placement exclusion");
                CheckNoFacadeIcons(payable.transform, $"{world}: {bay}");
            }

            var renderers = (SpriteRenderer[])typeof(HeavyShieldShopShell).GetField("_renderers", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            Check(renderers.Length == 4 && new[] { renderers[0], renderers[2], renderers[3] }.All(r =>
                r.sprite is { } sprite && sprite.rect.width == 208 && sprite.rect.height == 96 && sprite.pixelsPerUnit == 32f),
                $"{world}: V2 rear, smith and front use 208x96 sprites at 32 PPU");
            Time.time = 0f;
            HeavyShieldShopShell.Tick(true);
            var firstMerchant = renderers[2].sprite;
            Time.time += 1.8f; Time.unscaledTime += .125f; Time.frameCount++;
            HeavyShieldShopShell.Tick(true);
            Check(ShopV2Art.TryGet(ShopV2Kind.Shield, ShopV2Layout.MerchantFirstCell + 2, out var animatedMerchant)
                && !ReferenceEquals(firstMerchant, animatedMerchant) && ReferenceEquals(animatedMerchant, renderers[2].sprite),
                $"{world}: V2 smith reaches animation frame 2 at 1.8 seconds");
            var point = Point(kind); point.Start(P1); Fill(P1, CurrencyType.Coins, 6); point.CompleteNative(P1);
            var bow = Pool.LastIssued;
            var shieldChildren = bow.transform.children.Where(t => t.gameObject.name == "KEM_PaidShield").ToArray();
            Check(shieldChildren.Length == 1 && HeavyShieldIdentity.Paid.Count == 1, "one physical paid shield across both pickup racks");
            bool right = kind == HeavyShieldPurchaseKind.ShieldRight;
            var rackOffset = bow.transform.position - point.transform.parent.position;
            Check(rackOffset.x == (right ? 1.46875f : -1.3125f) && Math.Abs(rackOffset.y - .12f) < .00001f
                && Math.Abs(rackOffset.z - (-.001f)) < .00001f, $"{world}: paid shield lands at the {kind} rack");
            var owned = shieldChildren[0].gameObject.GetComponent<SpriteRenderer>();
            Check(owned.flipX == right && owned.sprite.texture.width == 19, "paid shield direction follows purchased career side");
            Check(!Point(right ? HeavyShieldPurchaseKind.ShieldLeft : HeavyShieldPurchaseKind.ShieldRight).Owner.CanPay(P1), "opposite rack cannot create a second pending paid shield");
        }
    }
    private static void LayerSortingMatchesNativeBand()
    {
        foreach (bool greek in new[] { false, true })
        foreach (int order in new[] { 0, 5 })
        {
            var nativeRenderer = SetupWithNativeSorting(true, greek, sortingOrder: order, sortingLayerID: 17);
            string context = $"{(greek ? "Greece" : "Medieval")} V2 shop, native order {order}";
            var renderers = (SpriteRenderer[])typeof(HeavyShieldShopShell).GetField("_renderers", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            Check(renderers.Length == 4, $"{context}: four layer references");
            // V2 stores the layers as rear, state, merchant, front.
            float[] expectedZ = { 0f, -.002f, -.003f, -.001f };
            for (int i = 0; i < renderers.Length; i++)
                CheckLayer(renderers[i], expectedZ[i], $"layer {i}");

            var root = renderers[0].transform;
            var states = root.children.Where(t => t.gameObject.name.StartsWith("KEM_ShopV2_State", StringComparison.Ordinal)).ToArray();
            Check(states.Length == 4, $"{context}: four niche layers");
            foreach (var state in states)
                CheckLayer(state.gameObject.GetComponent<SpriteRenderer>(), -.002f, state.gameObject.name);
            CheckNoFacadeIcons(root, context);

            void CheckLayer(SpriteRenderer renderer, float z, string layer)
            {
                Check(renderer.sortingOrder == nativeRenderer.sortingOrder && renderer.sortingLayerID == nativeRenderer.sortingLayerID,
                    $"{context}: {layer} matches native sorting");
                Check(ReferenceEquals(renderer.sharedMaterial, nativeRenderer.sharedMaterial), $"{context}: {layer} shares native material");
                Check(renderer.transform.localPosition.z == z, $"{context}: {layer} local Z");
            }
        }
    }
    private static void CheckNoFacadeIcons(Transform root, string context)
    {
        Check(root.gameObject.GetComponentsInChildren<Transform>(true)
                .All(t => t.gameObject.name is not ("purchase_shield" or "extra_seat_shield")),
            $"{context}: no floating shield icons");
    }
    private static HeavyShieldShopPayment PaymentFor(HeavyShieldPurchaseKind kind)
    {
        var points = (Array)typeof(HeavyShieldShopShell).GetField("_points", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        foreach (var p in points)
        {
            var payment = (HeavyShieldShopPayment)p.GetType().GetField("Payment", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(p);
            if (payment.Kind == kind) return payment;
        }
        throw new Exception("payment not found");
    }
    private static void FailAndAddAfterCallback(HeavyShieldPurchaseKind kind, bool throws = false)
    {
        Setup(kind != HeavyShieldPurchaseKind.Mold);
        var point = Point(kind); Check(point.Owner.CanPay(P1), "failure path initially advertised " + kind);
        HeavyShieldIdentity.ReserveRefused = !throws; HeavyShieldIdentity.ReserveThrows = throws;
        point.Start(P1);
        var failed = PaymentFor(kind).FailedStart;
        Check(failed != null && failed.Pending && !PaymentFor(kind).Armed, "failed Started remains owned observation " + kind);
        Check(failed.Payer == P1.Pointer.ToInt64() && failed.Payable == point.Pointer.ToInt64()
            && failed.Kind == kind && failed.Price == point.Price && failed.Currency == point.Currency
            && failed.StartedFrame == Time.frameCount && failed.World == Managers.Inst.world.gameLayer.Pointer.ToInt64(), "frozen failure tuple " + kind);
        Check(P1.CancelCalls == 0 && P1.DropCalls == 0 && P1.CancelInsideStarted == 0 && P1.DropInsideStarted == 0, "Started does not reenter cancellation " + kind);
        Check(HeavyShieldIdentity.Pending.Count == 0 && !point.Owner.CanPay(P1), "no invented A lease or renewed CanPay " + kind);
        // Native Player can append the first currency only AFTER callback returns.
        P1._floatingCurrency.Add(new(point.Currency));
        HeavyShieldShopShell.Tick(true);
        Check(P1.CancelCalls == 0 && P1._floatingCurrency.Count == 1, "same Started frame cannot certify empty/drop " + kind);
        Next(); HeavyShieldShopShell.Tick(true);
        Check(P1.CancelCalls == 1 && P1.DropCalls == 1 && P1._floatingCurrency.Count == 0, "later driver exact cancellation drops post-callback currency " + kind);
        Check(failed.Pending && failed.DropReturned && !failed.Finished, "native Cancelling must settle before local failure cleanup " + kind);
        Check(HeavyShieldShopShell.StatusText.Contains("等待原生取消收尾"), "pending cancellation status " + kind);
        Next(); HeavyShieldShopShell.Tick(true);
        Check(P1.CancelCalls == 1 && P1.DropCalls == 1, "repeated tick never repeats native request " + kind);
        P1._payState = Player.PayState.None; Next(); HeavyShieldShopShell.Tick(true);
        Check(failed.Finished && !failed.Pending, "normal Drop + native settled finishes only local observation " + kind);
        Check(HeavyShieldIdentity.Cancels == 0 && P1.WalletAdds == 0 && HeavyShieldIdentity.GemCommits == 0 && Pool.SpawnCalls == 0, "failed startup no A release/refund/reissue " + kind);
        Check(!point.Owner.CanPay(P1) && !Point(HeavyShieldPurchaseKind.ShieldLeft).Owner.CanPay(P2)
            && HeavyShieldShopShell.StatusText.Contains("已暂停收费"), "after cleanup module remains explicitly paused " + kind);
        Next(); HeavyShieldShopShell.Tick(true); Check(P1.CancelCalls == 1 && HeavyShieldIdentity.ReserveCalls == 1, "no automatic reservation retry " + kind);
    }
    private static void FailedStartedTests()
    {
        foreach (var kind in Enum.GetValues<HeavyShieldPurchaseKind>()) FailAndAddAfterCallback(kind);
        FailAndAddAfterCallback(HeavyShieldPurchaseKind.Mold, true);

        Setup(); var point = Point(HeavyShieldPurchaseKind.Mold);
        HeavyShieldIdentity.SeenReceiptCount = 4095; Check(point.Owner.CanPay(P1), "capacity race before 4096 cap");
        HeavyShieldIdentity.SeenReceiptCount = 4096;
        for (int i = 0; i < 3; i++) Check(!point.Owner.CanPay(P1), "readonly 4096 preflight rejects new receipt");
        Check(HeavyShieldIdentity.SeenReceiptCount == 4096 && HeavyShieldIdentity.ReserveCalls == 0, "capacity query neither evicts nor reserves");
        point.Start(P1); P1._floatingCurrency.Add(new(CurrencyType.Gems)); Next(); HeavyShieldShopShell.Tick(true);
        Check(P1.CancelCalls == 1 && P1.DropCalls == 1 && HeavyShieldIdentity.ReserveCalls == 0, "already-started capacity race gets next tick cancellation");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); HeavyShieldIdentity.ReserveRefused = true;
        point.Start(P1); P1._floatingCurrency.Add(new(CurrencyType.Gems));
        P1.selectedPayable = Point(HeavyShieldPurchaseKind.ExtraLeft); Next(); HeavyShieldShopShell.Tick(true);
        Check(P1.CancelCalls == 0 && P1.DropCalls == 0 && P1._floatingCurrency.Count == 1, "foreign selected point never cancelled/dropped");
        Check(PaymentFor(HeavyShieldPurchaseKind.Mold).FailedStart.Unknown && HeavyShieldShopShell.StatusText.Contains("待确认"), "foreign transaction is Unknown");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); HeavyShieldIdentity.ReserveRefused = true; point.Start(P1);
        P1._floatingCurrency.Add(new(CurrencyType.Gems));
        var points = (Array)typeof(HeavyShieldShopShell).GetField("_points", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        points.GetValue(0).GetType().GetField("Payer", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(points.GetValue(0), P2);
        P2.selectedPayable = point; P2._payState = Player.PayState.Transaction; P2._floatingCurrency.Add(new(CurrencyType.Gems));
        Next(); HeavyShieldShopShell.Tick(true);
        Check(P1.CancelCalls == 0 && P2.CancelCalls == 0 && P2._floatingCurrency.Count == 1, "replacement payer cannot inherit failed cancellation ticket");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); HeavyShieldIdentity.ReserveRefused = true; point.Start(P1);
        P1._floatingCurrency.Add(new(CurrencyType.Gems));
        var life = typeof(HeavyShieldShopShell).GetField("_shopLife", BindingFlags.NonPublic | BindingFlags.Static);
        life.SetValue(null, (long)life.GetValue(null) + 1); Next(); HeavyShieldShopShell.Tick(true);
        Check(P1.CancelCalls == 0 && PaymentFor(HeavyShieldPurchaseKind.Mold).FailedStart.Unknown, "new shop life cannot borrow old failed ticket");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); HeavyShieldIdentity.ReserveRefused = true; point.Start(P1);
        P1._floatingCurrency.Add(new(CurrencyType.Gems)); Managers.Inst.world.gameLayer = new GameObject("OtherWorld").transform;
        Next(); HeavyShieldShopShell.Tick(true);
        Check(P1.CancelCalls == 0 && P1.DropCalls == 0 && NetworkPostbox.Instance.SemiStaticObjects.Count == 5, "world change holds old failure without foreign cancel/destroy");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); HeavyShieldIdentity.ReserveRefused = true; point.Start(P1);
        Fill(P1, CurrencyType.Gems, 4); P1._completingPayable = point; P1._payState = Player.PayState.Completed;
        Next(); HeavyShieldShopShell.Tick(true); point.Owner.OnPay.Invoke(P1);
        Check(PaymentFor(HeavyShieldPurchaseKind.Mold).FailedStart.Unknown && P1.CancelCalls == 0 && P1.DropCalls == 0
            && P1.WalletAdds == 0 && HeavyShieldIdentity.GemCommits == 0, "failed but Completed never cancelled/refunded/committed");
        point.CompleteNative(P1); Next(); HeavyShieldShopShell.Tick(true);
        Check(!point.Owner.CanPay(P1) && HeavyShieldIdentity.ReserveCalls == 1 && HeavyShieldIdentity.UnknownCalls == 0, "unarmed Completed consumption never creates a fake A receipt");

        Setup(true); point = Point(HeavyShieldPurchaseKind.ShieldRight); HeavyShieldIdentity.ReserveRefused = true; point.Start(P1);
        Fill(P1, CurrencyType.Coins, 1); P1.DelayDrop = true; Next(); HeavyShieldShopShell.Tick(true);
        var failure = PaymentFor(HeavyShieldPurchaseKind.ShieldRight).FailedStart;
        Next(); HeavyShieldShopShell.Tick(true);
        Check(failure.Pending && failure.DropReturned && P1.CancelCalls == 1 && P1.DropCalls == 1, "Drop return without native list Clear keeps failure pending");
        P1._floatingCurrency.Clear(); Next(); HeavyShieldShopShell.Tick(true);
        Check(failure.Pending, "empty list with Cancelling state cannot finish failure");
        P1._payState = Player.PayState.None; Next(); HeavyShieldShopShell.Tick(true);
        Check(failure.Finished && P1.CancelCalls == 1 && !point.Owner.CanPay(P1), "late native Clear and settled closes observation without fee recovery");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); HeavyShieldIdentity.ReserveRefused = true; point.Start(P1);
        Fill(P1, CurrencyType.Gems, 1); P1.ThrowAfterDrop = true; Next(); HeavyShieldShopShell.Tick(true);
        failure = PaymentFor(HeavyShieldPurchaseKind.Mold).FailedStart; P1._payState = Player.PayState.None;
        Next(); HeavyShieldShopShell.Tick(true);
        Check(failure.Unknown && failure.Pending && !failure.DropReturned && P1.CancelCalls == 1 && P1.DropCalls == 1,
            "Drop throw remains unknown even with empty list; no repeat");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); HeavyShieldIdentity.ReserveMalformed = true; point.Start(P1);
        Fill(P1, CurrencyType.Gems, 1); Next(); HeavyShieldShopShell.Tick(true); P1._payState = Player.PayState.None;
        Next(); HeavyShieldShopShell.Tick(true);
        Check(PaymentFor(HeavyShieldPurchaseKind.Mold).FailedStart.Finished && HeavyShieldIdentity.Pending.Count == 1
            && HeavyShieldIdentity.Unknown && HeavyShieldIdentity.Cancels == 0, "contract-mismatch cancellation never releases A partial/unknown reservation");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); HeavyShieldIdentity.ReserveThrowsAfterReservation = true; point.Start(P1);
        Fill(P1, CurrencyType.Gems, 1); Next(); HeavyShieldShopShell.Tick(true); P1._payState = Player.PayState.None;
        Next(); HeavyShieldShopShell.Tick(true);
        Check(HeavyShieldIdentity.Pending.Count == 1 && HeavyShieldIdentity.Unknown && HeavyShieldIdentity.Cancels == 0,
            "A partial reservation is preserved by its own failclosed state");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); HeavyShieldIdentity.ReserveRefused = true; point.Start(P1);
        Fill(P1, CurrencyType.Gems, 1); Managers.Inst.game.state = Game.State.Menu; Next(); HeavyShieldShopShell.Tick(true);
        Check(NetworkPostbox.Instance.SemiStaticObjects.Count == 5 && P1.CancelCalls == 1 && HeavyShieldShopShell.StatusText.Contains("等待原生取消收尾"), "menu retains failed point until native cleanup settles");
        P1._payState = Player.PayState.None; Next(); HeavyShieldShopShell.Tick(true);
        Check(NetworkPostbox.Instance.SemiStaticObjects.Count == 5 && !point.Owner.CanPay(P1), "menu settled shop stays closed to fees");

        Setup(); point = Point(HeavyShieldPurchaseKind.Mold); HeavyShieldIdentity.ReserveRefused = true; point.Start(P1);
        Fill(P1, CurrencyType.Gems, 1); HeavyShieldShopShell.CancelPendingTransactionsBeforeNativeSave();
        Check(P1.CancelCalls == 0, "save helper cannot shortcut failed-start delayed driver cancellation");
        Next(); HeavyShieldShopShell.Tick(false);
        Check(NetworkPostbox.Instance.SemiStaticObjects.Count == 5 && P1.CancelCalls == 1, "feature off retains failed point while native Cancelling");
        P1._payState = Player.PayState.None; Next(); HeavyShieldShopShell.Tick(false);
        Check(NetworkPostbox.Instance.SemiStaticObjects.Count == 0 && HeavyShieldIdentity.Cancels == 0, "feature off retires only after exact failed-start cleanup");
        Next(); HeavyShieldShopShell.Tick(true);
        Check(!Point(HeavyShieldPurchaseKind.Mold).Owner.CanPay(P1), "shop recreate does not clear module failure latch");
    }

#if ANDROID
    private static readonly BindingFlags HiddenStatic = BindingFlags.NonPublic | BindingFlags.Static;

    /// <summary>真实调用生产 consumer ShopV2Art.ValidateCells（RGBA32/ARGB32）：结构图通过、
    /// 透明 RGB 走原 InvalidDataException，另覆盖 helper unsupported/shortsize 与 GetPixels32 硬失败。
    /// host 只证 fixture 字节与路径，不证 Unity 实际颜色或完整 native ABI。</summary>
    private static void AndroidSharedPixelConsumer()
    {
        Texture2D.ThrowOnGetPixels32 = true;
        Texture2D.GetPixels32Calls = 0;
        int liveBefore = Texture2D.LiveImageDataCount;
        try
        {
            var validate = typeof(ShopV2Art).GetMethod("ValidateCells", HiddenStatic);
            Check(validate != null, "ShopV2Art.ValidateCells must exist");
            foreach (TextureFormat format in new[] { TextureFormat.RGBA32, TextureFormat.ARGB32 })
            {
                foreach (ShopV2Kind kind in Enum.GetValues<ShopV2Kind>())
                {
                    var texture = NativeTexture(kind, AtlasFixture(kind, false), format);
                    try { validate.Invoke(null, new object[] { kind, texture }); }
                    finally { texture.FreeImageData(); }
                }

                var badRgb = NativeTexture(ShopV2Kind.Shield, AtlasFixture(ShopV2Kind.Shield, true), format);
                try
                {
                    ExpectValidateFailure(validate, ShopV2Kind.Shield, badRgb,
                        typeof(InvalidDataException), "transparent RGB must be zero");
                }
                finally { badRgb.FreeImageData(); }
            }

            var unsupported = NativeTexture(ShopV2Kind.Shield, AtlasFixture(ShopV2Kind.Shield, false),
                TextureFormat.RGBA32);
            try
            {
                unsupported.format = TextureFormat.BGRA32;
                ExpectValidateFailure(validate, ShopV2Kind.Shield, unsupported,
                    typeof(InvalidOperationException), "unsupported image format");
            }
            finally { unsupported.FreeImageData(); }

            var shortSize = NativeTexture(ShopV2Kind.Shield, AtlasFixture(ShopV2Kind.Shield, false),
                TextureFormat.RGBA32);
            try
            {
                shortSize.imageDataSize -= 4;
                ExpectValidateFailure(validate, ShopV2Kind.Shield, shortSize,
                    typeof(InvalidOperationException), "image data size");
            }
            finally { shortSize.FreeImageData(); }

            Check(Texture2D.GetPixels32Calls == 0, "Android consumer must not call GetPixels32");
            Check(Texture2D.LiveImageDataCount == liveBefore, "test owner releases every native image buffer");
            Console.WriteLine("ANDROID_SHARED_PIXEL_CONSUMER_EXECUTED");
        }
        finally { Texture2D.ThrowOnGetPixels32 = false; }
    }

    private static Color32[] AtlasFixture(ShopV2Kind kind, bool transparentNonzeroRgb)
    {
        int width = ShopV2Layout.AtlasWidth(kind), height = ShopV2Layout.AtlasHeight(kind);
        int cellWidth = ShopV2Layout.CellWidth(kind), cellHeight = ShopV2Layout.CellHeight(kind);
        int rows = ShopV2Layout.Rows(kind);
        var pixels = new Color32[width * height];
        for (int slot = 0; slot < ShopV2Layout.FirstSeatCell; slot++)
        {
            int x = ShopV2Layout.ColumnOf(slot) * cellWidth;
            int y = (rows - 1 - ShopV2Layout.RowOf(slot)) * cellHeight;
            pixels[y * width + x] = new Color32
            {
                r = (byte)(0x11 + slot), g = (byte)(0x33 + slot), b = (byte)(0x77 + slot), a = 255
            };
        }
        if (transparentNonzeroRgb)
        {
            int slot = ShopV2Layout.FirstSeatCell;
            int x = ShopV2Layout.ColumnOf(slot) * cellWidth;
            int y = (rows - 1 - ShopV2Layout.RowOf(slot)) * cellHeight;
            pixels[y * width + x] = new Color32 { r = 0x41, g = 0x52, b = 0x63, a = 0 };
        }
        return pixels;
    }

    private static Texture2D NativeTexture(ShopV2Kind kind, Color32[] pixels, TextureFormat format)
        => NativeTexture(pixels, ShopV2Layout.AtlasWidth(kind), ShopV2Layout.AtlasHeight(kind), format);

    private static Texture2D NativeTexture(Color32[] pixels, int width, int height, TextureFormat format)
    {
        var raw = new byte[pixels.Length * 4];
        for (int i = 0; i < pixels.Length; i++)
        {
            int n = i * 4;
            if (format == TextureFormat.RGBA32)
            {
                raw[n] = pixels[i].r; raw[n + 1] = pixels[i].g;
                raw[n + 2] = pixels[i].b; raw[n + 3] = pixels[i].a;
            }
            else
            {
                raw[n] = pixels[i].a; raw[n + 1] = pixels[i].r;
                raw[n + 2] = pixels[i].g; raw[n + 3] = pixels[i].b;
            }
        }
        return NativeTexture(raw, width, height, format);
    }

    private static Texture2D NativeTexture(byte[] raw, int width, int height, TextureFormat format)
    {
        var texture = new Texture2D(width, height, format, false) { format = format };
        texture.SetImageData(raw);
        return texture;
    }

    private static void ExpectValidateFailure(MethodInfo validate, ShopV2Kind kind, Texture2D texture,
        Type expected, string fragment)
    {
        try { validate.Invoke(null, new object[] { kind, texture }); }
        catch (TargetInvocationException error)
        {
            Check(error.InnerException != null && expected.IsInstanceOfType(error.InnerException),
                "expected " + expected.Name + ", got " + (error.InnerException == null
                    ? "null" : error.InnerException.GetType().Name));
            Check(error.InnerException.Message.Contains(fragment),
                "expected message containing '" + fragment + "', got '" + error.InnerException.Message + "'");
            return;
        }
        throw new Exception("ValidateCells must fail: " + expected.Name + " / " + fragment);
    }
#endif

}
