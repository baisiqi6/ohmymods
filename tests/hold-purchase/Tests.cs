// Tests.cs: behavior regression for il2cpp/PatchPlayer_HoldPurchase.cs (linked unmodified).
// Run with: dotnet run --project tests/hold-purchase (see WORKER.md for the full command).
// The suite drives the production Prefix/Postfix/Finalizer around a faithful copy of the
// vanilla 2.1.0 UpdatePayState state machine, so every assertion is about observable
// pay/coin behavior, never about production internals.
using System;
using System.Collections.Generic;
using System.Text;
using KingdomEnhancedMod;
using UnityEngine;

internal static partial class Program
{
    private static int _passed;
    private static int _failed;

    internal static int Main()
    {
        Run("off_matches_unpatched_vanilla_trace", OffMatchesUnpatchedTrace);
        Run("hold_continues_same_shop_without_release", ContinuesSameShop);
        Run("first_coin_and_holding_threshold_stay_vanilla", FirstCoinVanilla);
        Run("acceleration_is_quarter_interval_with_floor", AccelerationQuarterAndFloor);
        Run("release_ends_hold_and_needs_new_press", ReleaseEndsHold);
        Run("new_shop_needs_a_new_press", NewShopNeedsNewPress);
        Run("forge_sword_shop_joins_quick_buy_and_others_stay_out", ForgeSwordShopQuickBuy);
        Run("empty_wallet_stops_continuation_without_drop", EmptyWalletStops);
        Run("full_shelf_stops_continuation_without_drop", FullShelfStops);
        Run("pause_and_menu_stall_drop_the_session", PauseAndStallDrop);
        Run("scope_off_and_unknown_layer_are_inert", ScopeInert);
        Run("disabled_toggle_is_inert_and_keeps_vanilla_interval", DisabledToggleInert);
        Run("remote_or_tunneled_player_is_never_touched", RemotePlayerUntouched);
        Run("two_players_have_independent_sessions", TwoPlayersIsolated);
        Run("restore_failure_keeps_receipt_then_tick_repairs", RestoreFailureReceipt);
        Run("whitelist_excludes_change_shops_includes_bread", Whitelist);
        Run("native_throw_restores_interval_and_drops_session", NativeThrowSafe);
        Run("walking_out_of_range_ends_the_session", WalkAwayEnds);
        Run("starting_to_run_never_drops_a_coin", RunningPlayerNeverDrops);
        Run("client_purchase_waits_for_reply_then_continues", ClientWaitsForReply);
        Run("client_denial_stops_the_hold_and_refunds", ClientDenialStops);
        Run("foreign_perform_pay_is_not_our_receipt", ForeignReceiptIgnored);
        Run("banker_purchase_never_arms_our_hold", BankerPurchaseIsInert);
        Run("restore_never_gives_up_while_alive", RestoreNeverGivesUp);
        Run("panel_open_cancels_the_hold", PanelOpenCancels);
        Run("pending_restore_survives_release_and_repress_without_compounding", PendingAcrossRepress);
        Run("baker_wait_restock_resumes_after_beggar_frees_slot", BakerWaitsThenResumes);
        Run("baker_wait_times_out_at_stock_cap", BakerWaitTimesOutAtCap);
        Run("baker_wait_immediate_drop_on_occupied_reach_or_action", BakerWaitImmediateDrops);
        Run("tag_shop_full_shelf_still_stops_without_waiting", TagShopFullShelfNeverWaits);
        Run("baker_wait_wrong_shop_window_drops_without_purchase", BakerWaitWrongShopWindow);
        // issue #158: field transients that used to break continuation.
        Run("single_frame_hitch_keeps_hold_and_continues", HitchFrameKeepsHold);
        Run("oversize_gap_ends_hold_even_with_frame_evidence", OversizeGapEndsHold);
        Run("non_baker_reselect_flicker_gets_grace_then_continues", NonBakerFlickerGraceResumes);
        Run("non_baker_grace_times_out_at_cap", NonBakerGraceTimesOut);
        Run("cheap_shop_multi_round_accelerates_after_first_round", CheapShopMultiRoundAcceleration);
        // issue #168 (Codex independent review counterexamples, current prefab timings).
        IndependentScenarios();

        AmmoScenarios();
        RangeScenarios();
        ReviewScenarios();
        SinglePurchaseScenarios();
        BoatAndOptionalShopScenarios();
        Console.WriteLine();
        Console.WriteLine(_failed == 0
            ? "ALL PASS (" + _passed + " scenarios)"
            : _failed + " FAILED, " + _passed + " passed");
        return _failed == 0 ? 0 : 1;
    }

    private static void BoatAndOptionalShopScenarios()
    {
        Run("javelin_accelerates_and_stops_at_full_shelf", () => OptionalShopStops("ShopJavelin", 2, 3, 50, 3, "stock-no-wait"));
        Run("javelin_accelerates_and_stops_when_wallet_cannot_cover_price", () => OptionalShopStops("ShopJavelin", 2, 20, 7, 3, "wallet"));
        Run("artisan_accelerates_and_stops_at_full_shelf", () => OptionalShopStops("ShopArtisan", 6, 3, 50, 3, "stock-no-wait"));
        Run("artisan_accelerates_and_stops_with_fewer_than_six_coins", () => OptionalShopStops("ShopArtisan", 6, 20, 17, 2, "wallet"));
        Run("undefined_javelin_tag_is_cached_and_baker_continues", UndefinedJavelinTagKeepsBaker);
        Run("undefined_artisan_tag_is_cached_independently_of_javelin_and_baker", UndefinedArtisanTagKeepsJavelinAndBaker);
        Run("transient_javelin_tag_fault_allows_later_retry", () => TransientOptionalTagFault("ShopJavelin", 2));
        Run("transient_artisan_tag_fault_allows_later_retry", () => TransientOptionalTagFault("ShopArtisan", 6));
        Run("wharf_host_ends_hold_on_last_part_before_launch", WharfHostStopsAtLastPart);
        Run("assembled_wharf_only_launches_on_a_manual_payment", AssembledWharfDoesNotBind);
        Run("wharf_drops_when_launched_or_available_parts_are_missing", WharfInvalidStates);
        Run("wharf_client_continues_only_on_nonfinal_replies", WharfClientStopsAtLastReply);
        Run("border_accelerates_and_stops_after_last_squad", BorderStopsAtLastSquad);
        Run("ordinary_four_coin_payable_keeps_vanilla_cadence_and_never_rebuys", OrdinaryFourCoinPayableStaysVanilla);
    }

    private static void OptionalShopStops(string tag, int price, int limit, int coins, int purchases, string stopReason)
    {
        Reset();
        var env = new Env();
        Shop shop = env.AddShop(tag, 30f, price, limit, false);
        Player player = env.P1;
        Env.StandAt(player, shop);
        player.coins = coins;
        player.RecordReads = true;

        int injections = 0;
        for (int frame = 0; frame < 240; frame++)
            if (Env.Frame(player, true, frame == 0)) injections++;

        Eq(purchases, shop.Stock, "the shop buys up to the limiting condition");
        Eq(purchases - 1, injections, "only the first purchase uses a physical press");
        Eq(coins - price * purchases, player.coins, "the native flow deducts the exact price");
        HasRead(player, 0.1f, "long hold accelerates purchases");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "the hold terminates");
        Eq(0, player.GroundDrops, "no coins are dropped while holding");
        var logs = KingdomEnhancedPlugin.Instance.LogSource.Infos;
        True(logs.Exists(line => line.Contains("bind: branch=tag") && line.Contains("tag=" + tag)),
            "the same bind line records the tag and branch");
        True(HasInfo(logs, "drop: reason=" + stopReason), "the drop line records the limiting condition");
    }

    private static void UndefinedJavelinTagKeepsBaker()
    {
        Reset();
        var env = new Env();
        Shop shop = env.AddShop("Bakery", 30f, 2, 1, true);
        Shop otherBakery = env.AddShop("Bakery", 40f, 2, 1, true);
        int queries = 0;
        shop.gameObject.OnCompareJavelinTag = otherBakery.gameObject.OnCompareJavelinTag = () =>
        {
            queries++;
            throw new InvalidOperationException("Tag: ShopJavelin is not defined.");
        };
        Player player = env.P1;
        Env.StandAt(player, shop);
        player.coins = 50;

        Env.Hold(player, 100);
        Eq(1, shop.Stock, "first loaf fills the shelf");
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "Baker waits on the old tag table");
        True(HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "bind: branch=Baker"), "Baker still binds");
        shop.Stock = 0;
        for (int frame = 0; frame < 100; frame++) Env.Frame(player, true, false);
        Eq(2, player.Purchases, "Baker continues after the shelf frees up");
        Env.Frame(player, false, false);
        Env.StandAt(player, otherBakery);
        Env.Hold(player, 100);
        Eq(1, otherBakery.Stock, "a different Baker still binds and accepts payment");
        Eq(1, queries, "an undefined tag is queried only once across binds");
        Eq(0, player.GroundDrops, "Baker continuation never drops coins");
    }

    private static void UndefinedArtisanTagKeepsJavelinAndBaker()
    {
        Reset();
        var env = new Env();
        Shop bakery = env.AddShop("Bakery", 30f, 2, 1, true);
        Shop javelin = env.AddShop("ShopJavelin", 40f, 2, 3, false);
        int artisanQueries = 0;
        int javelinQueries = 0;
        bakery.gameObject.OnCompareArtisanTag = javelin.gameObject.OnCompareArtisanTag = () =>
        {
            artisanQueries++;
            throw new InvalidOperationException("Tag: ShopArtisan is not defined.");
        };
        javelin.gameObject.OnCompareJavelinTag = () => javelinQueries++;
        Player player = env.P1;
        player.coins = 50;
        Env.StandAt(player, bakery);
        Env.Hold(player, 100);
        Eq(1, bakery.Stock, "Baker still binds and waits on a full shelf");
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "Baker fallback survives the absent Artisan tag");
        bakery.Stock = 0;
        for (int frame = 0; frame < 100; frame++) Env.Frame(player, true, false);
        Eq(2, player.Purchases, "Baker continues when the shelf frees up");
        Env.Frame(player, false, false);
        Env.StandAt(player, javelin);
        Env.Hold(player, 180);
        Eq(3, javelin.Stock, "Javelin can still bind and continue after caching Artisan absence");
        Eq(1, artisanQueries, "Artisan absence is cached across binds");
        True(javelinQueries > 0, "the Javelin cache is independent");
        Eq(0, player.GroundDrops, "continuations do not drop coins");
    }

    private static void TransientOptionalTagFault(string tag, int price)
    {
        Reset();
        var env = new Env();
        Shop shop = env.AddShop(tag, 30f, price, 3, false);
        int queries = 0;
        Action transientFault = () =>
        {
            if (++queries == 1) throw new InvalidOperationException("temporary native tag read failure");
        };
        if (tag == "ShopJavelin") shop.gameObject.OnCompareJavelinTag = transientFault;
        else shop.gameObject.OnCompareArtisanTag = transientFault;
        Player player = env.P1;
        Env.StandAt(player, shop);
        player.coins = 50;

        Env.Hold(player, 240);
        Eq(1, shop.Stock, "the transient fault leaves the first hold as a native single purchase");
        Env.Frame(player, false, false);
        Env.Hold(player, 240);
        Eq(3, shop.Stock, "a later bind retries the tag and continues buying");
        True(queries > 1, "the transient fault does not cache tag absence");
    }

    private static void WharfHostStopsAtLastPart()
    {
        Reset();
        var env = new Env();
        Wharf wharf = env.AddWharf(3);
        Player player = env.P1;
        Env.StandAt(player, wharf);
        player.coins = 50;

        int injections = 0;
        for (int frame = 0; frame < 240 && wharf._availableParts.Count > 0; frame++)
            if (Env.Frame(player, true, frame == 0)) injections++;

        Eq(0, wharf._availableParts.Count, "all three parts are purchased during one hold");
        Eq(3, wharf._stackedParts.Count, "each payment stacks one part");
        Eq(2, injections, "two synthesized presses buy the remaining parts");
        Eq(44, player.coins, "the three parts cost six coins");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "the last part ends the hold in the payment frame");
        var logs = KingdomEnhancedPlugin.Instance.LogSource.Infos;
        True(HasInfo(logs, "bind: branch=wharf price=2"), "the log identifies the Wharf part branch");
        True(HasInfo(logs, "drop: reason=goods-invalid"), "the last part invalidates the goods session");

        wharf._stackedParts.Clear(); // Workers finish assembly before the next input frame.
        True(wharf.CanPay(player), "the next native payment would launch the boat");
        for (int frame = 0; frame < 120; frame++)
            Eq(false, Env.Frame(player, true, false), "continuing to hold never injects a launch payment");
        Eq(0, wharf.LaunchCalls, "no launch after the parts are exhausted");
        Eq(0, player.GroundDrops, "no ground drops after the parts are exhausted");
    }

    private static void AssembledWharfDoesNotBind()
    {
        Reset();
        var env = new Env();
        Wharf wharf = env.AddWharf(0);
        Player player = env.P1;
        Env.StandAt(player, wharf);
        player.coins = 50;

        for (int frame = 0; frame < 120; frame++)
            Eq(false, Env.Frame(player, true, frame == 0), "no synthesized press for a launch-ready Wharf");

        Eq(1, wharf.LaunchCalls, "a physical press still makes the native launch payment");
        Eq(1, player.Purchases, "only the manually initiated purchase completes");
        True(!HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "bind: branch="),
            "a launch-ready Wharf never binds as goods");
    }

    private static void WharfInvalidStates()
    {
        foreach (bool launched in new[] { true, false })
        {
            Reset();
            var env = new Env();
            Wharf wharf = env.AddWharf(3);
            Player player = env.P1;
            Env.StandAt(player, wharf);
            player.coins = 50;
            Env.Frame(player, true, true);
            Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "the part purchase starts a hold");

            if (launched) wharf._boatLaunched = true;
            else wharf._availableParts = null;
            PatchPlayer_HoldPurchase.Tick();
            Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "Tick rejects the invalid Wharf immediately");
            for (int frame = 0; frame < 120; frame++)
                Eq(false, Env.Frame(player, true, false), "an invalid Wharf produces no continuation");
            Eq(0, player.Purchases, "no purchase completes at the invalid Wharf");
            Eq(0, wharf.LaunchCalls, "no launch at the invalid Wharf");
        }
    }

    private static void WharfClientStopsAtLastReply()
    {
        Reset();
        var env = new Env();
        NetworkBigBoss.HasWorldAuth = false;
        Wharf wharf = env.AddWharf(3);
        Player player = env.P2;
        Env.StandAt(player, wharf);
        player.coins = 50;
        Env.Frame(player, true, true);

        int injections = 0;
        for (int remaining = 3; remaining > 0; remaining--)
        {
            for (int frame = 0; frame < 160 && !wharf.PendingReply; frame++)
                if (Env.Frame(player, true, false)) injections++;
            True(wharf.PendingReply, "the client submits the next part payment");
            Eq(remaining, wharf._availableParts.Count, "the part remains available until the reply");
            for (int frame = 0; frame < 20; frame++)
                Eq(false, Env.Frame(player, true, false), "the client never injects before a reply");
            Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "the hold survives the pending reply");
            Eq(null, player.selectedPayable, "the native wait clears the selected Wharf");

            wharf.RecvApproved();
            Eq(remaining - 1, wharf._availableParts.Count, "the successful reply consumes one part");
            Eq(remaining == 1 ? 0 : 1, PatchPlayer_HoldPurchase.ActiveSessionCount,
                "the receipt keeps the hold only while parts remain");
        }

        Eq(2, injections, "the first two replies each lead to one synthesized press");
        Eq(3, wharf._stackedParts.Count, "the three successful replies stacked three parts");
        wharf._stackedParts.Clear();
        for (int frame = 0; frame < 120; frame++)
            Eq(false, Env.Frame(player, true, false), "the final reply never arms a launch payment");
        Eq(false, wharf.PendingReply, "the client never submits a launch RPC");
        Eq(0, wharf.LaunchCalls, "the client never launches the boat");
        Eq(0, player.GroundDrops, "the client never drops a coin while waiting or stopping");
    }

    private static void BorderStopsAtLastSquad()
    {
        Reset();
        var env = new Env();
        var go = new GameObject { Id = 646, Scene = env.Layer.gameObject.Scene };
        go.Attach(new Transform { Parent = env.Layer, position = new Vector3(30f, 0f, 0f) });
        var border = new PayableBorder { Price = 4, PayPointX = 30f, Pointer = Env.Ptr(0x60000), SquadsAvailable = 3 };
        go.Attach(border);
        env.Managers.payables.All.Add(border);

        Player player = env.P1;
        Env.StandAt(player, border);
        player.coins = 50;
        player.RecordReads = true;

        Env.Hold(player, 29); // 0.58 s at the default 20 ms per frame.
        HasRead(player, 0.4f, "the first payment starts at native cadence");
        NoRead(player, 0.1f, "the border does not accelerate before 0.6 s");
        for (int frame = 0; frame < 3; frame++)
            Eq(false, Env.Frame(player, true, false), "the first payment is still in progress");
        HasRead(player, 0.1f, "the border uses one quarter of the native interval after 0.6 s");

        int injections = 0;
        for (int frame = 0; frame < 240 && border.SquadsAvailable > 0; frame++)
            if (Env.Frame(player, true, false)) injections++;

        Eq(3, border.SquadsSent, "one hold dispatches all three squads");
        Eq(2, injections, "only the first squad uses a physical press");
        Eq(false, border.CanPay(player), "CanPay closes immediately after the last squad");
        Eq(false, Env.Frame(player, true, false), "the next frame never injects another payment");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "the first continuation check ends the hold");
        for (int frame = 0; frame < 120; frame++)
            Eq(false, Env.Frame(player, true, false), "continuing to hold never injects another press");

        Eq(3, player.Purchases, "only the three dispatch payments complete");
        Eq(12, player.wallet.Launched, "exactly twelve coins are sent to the flag");
        Eq(38, player.coins, "there are no extra deductions");
        Eq(0, player.GroundDrops, "there are no ground drops");
        var logs = KingdomEnhancedPlugin.Instance.LogSource.Infos;
        True(HasInfo(logs, "bind: branch=border price=4"), "the log identifies the border branch");
        True(HasInfo(logs, "drop: reason=stock-no-wait"), "CanPay exhaustion ends the hold without waiting");
    }

    private static void OrdinaryFourCoinPayableStaysVanilla()
    {
        Reset();
        var env = new Env();
        Shop shop = env.AddShop("Untagged", 30f, 4, 10, false);
        Player player = env.P1;
        Env.StandAt(player, shop);
        player.coins = 50;
        player.RecordReads = true;

        for (int frame = 0; frame < 240; frame++)
            Eq(false, Env.Frame(player, true, frame == 0), "an ordinary four-coin payable never injects a press");

        HasRead(player, 0.4f, "the ordinary payment reads the native interval");
        foreach (float interval in player.Reads)
            Eq(0.4f, interval, "the ordinary payment always uses the native interval");
        Eq(1, player.Purchases, "only the manually initiated payment completes");
        Eq(46, player.coins, "only the native price is deducted");
        Eq(0, player.GroundDrops, "there are no ground drops");
    }

    // ------------------------------------------------------------- scenarios

    private static void OffMatchesUnpatchedTrace()
    {
        Reset();
        Env offEnv = new Env();
        offEnv.P1.timeBetweenCoins = 0.4f;
        ModConfig.HoldPurchaseEnabled.Value = false;
        string patchedTrace = Script(offEnv, true, out int patchedPurchases);

        Reset();
        Env referenceEnv = new Env();
        string referenceTrace = Script(referenceEnv, false, out int referencePurchases);

        Eq(referenceTrace, patchedTrace, "disabled toggle must reproduce the vanilla trace");
        Eq(referencePurchases, patchedPurchases, "disabled toggle purchase count");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "disabled toggle keeps no session");
        Eq(0, offEnv.P1.wallet.Dropped, "disabled toggle drops nothing");
        Eq(0.4f, offEnv.P1.timeBetweenCoins, "disabled toggle leaves the interval alone");
    }

    // 2026-09-23 用户要求：铁剑铺（ShopForge，Castle7 解锁的库存制 PayableShop）纳入长按快速购买。
    // 同场景负对照：非白名单 tag（ChangeItemShop）不得进入加速态。
    private static void ForgeSwordShopQuickBuy()
    {
        Reset();
        Env env = new Env(priceA: 6, limitA: 20);
        Shop forge = env.AddShop("ShopForge", 40f, 6, 20, false);
        Player p = env.P1;
        Env.StandAt(p, forge);
        p.coins = 100;
        int injections = 0;
        for (int i = 0; i < 200; i++)
            if (Env.Frame(p, true, i == 0)) injections++;
        True(p.Purchases >= 3, "forge: one hold keeps buying, got " + p.Purchases);
        Eq(p.Purchases, forge.TransactionCompleteCalls, "all purchases at the forge");
        Eq(0, env.ShopA.TransactionCompleteCalls, "the hammer shop is never paid");
        Eq(0, p.GroundDrops, "no coin may fall to the ground");

        Reset();
        Env other = new Env(priceA: 6, limitA: 20);
        Shop change = other.AddShop("ChangeItemShop", 40f, 6, 20, false);
        Player q = other.P1;
        Env.StandAt(q, change);
        q.coins = 100;
        q.RecordReads = true;
        int injections2 = 0;
        for (int i = 0; i < 120; i++)
            if (Env.Frame(q, true, i == 0)) injections2++;
        Eq(0, injections2, "non-whitelisted shop never gets a synthesized press");
        NoRead(q, 0.1f, "non-whitelisted shop never reads the accelerated interval");
    }

    private static void ContinuesSameShop()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;

        int injections = 0;
        for (int i = 0; i < 200; i++)          // 4 seconds of one continuous hold
            if (Env.Frame(p, true, i == 0)) injections++;

        True(p.Purchases >= 3, "one hold should keep buying, got " + p.Purchases);
        Eq(p.Purchases, env.ShopA.TransactionCompleteCalls, "all purchases at the same shop");
        Eq(0, env.ShopB.TransactionCompleteCalls, "the other shop is never paid");
        Eq(p.HoldingEntered - 1, injections, "every purchase after the first uses one synthesized press");
        Eq(0, p.GroundDrops, "no coin may fall to the ground");
        Eq(100 - p.Purchases * env.ShopA.Price - p._floatingCurrency.Count, p.wallet.Coins, "coin conservation");
        Eq(p.Purchases, env.ShopA.Stock, "shop stock grows by exactly one per purchase");
        Eq(p.Purchases + (p._payState == Native.Transaction || p._payState == Native.Completed ? 1 : 0), env.ShopA.TransactionStartedCalls, "one transaction per purchase");
        Eq(4, env.ShopA.Price, "price is never modified");
        Eq(0.4f, p.timeBetweenCoins, "interval restored at every frame boundary");
    }

    private static void FirstCoinVanilla()
    {
        Reset();
        Env env = new Env(priceA: 6, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        p.RecordReads = true;

        for (int i = 0; i < 12; i++) Env.Frame(p, true, i == 0);
        Eq(Native.Holding, p._payState, "still Holding before the vanilla keyDownThreshold");
        for (int i = 12; i < 15; i++) Env.Frame(p, true, false);
        Eq(Native.Transaction, p._payState, "Transaction starts on the vanilla threshold");

        float firstLaunch = p.CoinLaunchTimes[0];
        Between(0.26f, 0.30f, firstLaunch, "first coin launches only after the vanilla threshold");
        Eq(0.4f, p.timeBetweenCoins, "interval untouched before the 0.6s hold");
    }

    private static void AccelerationQuarterAndFloor()
    {
        Reset();
        Env env = new Env(priceA: 6, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        p.timeBetweenCoins = 0.2f;
        p.RecordReads = true;
        for (int i = 0; i < 90; i++) Env.Frame(p, true, i == 0);
        HasRead(p, 0.05f, "0.2s accelerates to 0.05s (one quarter)");
        Eq(0.2f, p.timeBetweenCoins, "interval restored after each frame");

        Reset();
        Env floorEnv = new Env(priceA: 6, limitA: 20);
        Player floorPlayer = floorEnv.P1;
        Env.StandAt(floorPlayer, floorEnv.ShopA);
        floorPlayer.coins = 100;
        floorPlayer.timeBetweenCoins = 0.05f;
        for (int i = 0; i < 40; i++) Env.Frame(floorPlayer, true, i == 0);   // past the 0.6s hold
        floorPlayer.Reads.Clear();
        floorPlayer.RecordReads = true;
        for (int i = 40; i < 120; i++) Env.Frame(floorPlayer, true, false);
        HasRead(floorPlayer, 0.03f, "quarter of 0.05s clamps up to the 0.03s floor");
        NoRead(floorPlayer, 0.05f, "the floor keeps the accelerated read at 0.03s");

        Reset();
        Env tinyEnv = new Env(priceA: 6, limitA: 20);
        Player tiny = tinyEnv.P1;
        Env.StandAt(tiny, tinyEnv.ShopA);
        tiny.coins = 100;
        tiny.timeBetweenCoins = 0.02f;
        for (int i = 0; i < 40; i++) Env.Frame(tiny, true, i == 0);
        tiny.Reads.Clear();
        tiny.RecordReads = true;
        for (int i = 40; i < 120; i++) Env.Frame(tiny, true, false);
        Eq(0.02f, tiny.timeBetweenCoins, "already faster than the floor is never slowed down");
        NoRead(tiny, 0.03f, "no write happened for a 0.02s original");
    }

    private static void ReleaseEndsHold()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;

        int purchasesWhileHeld = 0;
        for (int i = 0; i < 300; i++)
        {
            Env.Frame(p, true, i == 0);
            if (p.Purchases >= 2 && p._payState == Native.None)
            {
                purchasesWhileHeld = p.Purchases;
                break;
            }
        }
        True(purchasesWhileHeld >= 2, "precondition: hold bought repeatedly");
        Eq(Native.None, p._payState, "release happens between native transactions");

        Env.Frame(p, false, false);                    // release
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "release drops the session");
        for (int i = 0; i < 300; i++) Env.Frame(p, false, false);
        Eq(purchasesWhileHeld, p.Purchases, "released key buys nothing more");
        Eq(0, p.GroundDrops, "release between transactions drops nothing");
        Eq(0.4f, p.timeBetweenCoins, "interval restored on release");

        // Re-holding without a fresh press must stay vanilla (no payKeyDown).
        p.RecordReads = true;
        for (int i = 0; i < 100; i++) Env.Frame(p, true, false);
        Eq(purchasesWhileHeld, p.Purchases, "holding without a new press buys nothing");
        NoRead(p, 0.1f, "no acceleration without a fresh press");
        for (int i = 0; i < 100; i++) Env.Frame(p, true, i == 0);
        True(p.Purchases > purchasesWhileHeld, "a fresh press resumes buying");
    }

    private static void NewShopNeedsNewPress()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20, priceB: 4, limitB: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        for (int i = 0; i < 400; i++) { Env.Frame(p, true, i == 0); if (p.Purchases >= 2 && p._payState == Native.None) break; }
        True(p.Purchases >= 2, "precondition: shopping at A continues");
        int purchasesAtA = env.ShopA.TransactionCompleteCalls;

        // Walk to shop B while still holding: the hold ends, B must not auto-buy.
        Env.StandAt(p, env.ShopB);
        p.RecordReads = true;
        int injections = 0;
        for (int i = 0; i < 150; i++)
            if (Env.Frame(p, true, false)) injections++;
        Eq(0, injections, "a new shop never inherits the previous hold");
        Eq(0, env.ShopB.TransactionCompleteCalls, "no purchase at the new shop without a press");
        Eq(purchasesAtA, env.ShopA.TransactionCompleteCalls, "shop A untouched after leaving");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "changing the selected shop drops the session");
        NoRead(p, 0.1f, "no acceleration at the new shop before a press");

        Env.Frame(p, true, true);                      // fresh press at B
        for (int i = 0; i < 120; i++) Env.Frame(p, true, false);
        True(env.ShopB.TransactionCompleteCalls >= 1, "fresh press buys at the new shop");
        Eq(env.ShopB.TransactionCompleteCalls, p.Purchases - purchasesAtA,
            "purchases after the move all belong to shop B");
        Eq(0.4f, p.timeBetweenCoins, "interval back to vanilla after the frame");
    }

    private static void EmptyWalletStops()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 4;                                  // exactly one purchase
        int injections = 0;
        for (int i = 0; i < 200; i++)
            if (Env.Frame(p, true, i == 0)) injections++;

        Eq(1, p.Purchases, "wallet cannot fund a second purchase");
        Eq(0, injections, "no press is synthesized without money");
        Eq(0, p.GroundDrops, "no coin drops from the aborted continuation");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "session ends when it cannot continue");
        Eq(0, p.wallet.Coins, "wallet drained exactly once");
    }

    private static void FullShelfStops()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 2);      // shelf holds two items
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        int injections = 0;
        for (int i = 0; i < 200; i++)
            if (Env.Frame(p, true, i == 0)) injections++;

        Eq(2, p.Purchases, "only the two affordable shelf slots are bought");
        Eq(1, injections, "continuation stops once the shelf is full");
        Eq(0, p.GroundDrops, "full shelf never turns into a ground drop");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "session ends on a full shelf");
        Eq(2, env.ShopA.Stock, "shelf is full");
    }

    // ------------------------------------------- mead tower (baker) stock wait

    /// <summary>
    /// Fixture for the mead tower (Baker + PayableShop on one GO, shelf stock): holds the key
    /// until the first purchase fills the shelf, then lets the hold settle into the wait state.
    /// </summary>
    private static (Env Env, Shop Shop, Player Player) MeadWait(int limit = 1, int price = 4)
    {
        Reset();
        Env env = new Env();
        Shop shop = env.AddShop("Bakery", 30f, price, limit, true);
        Player p = env.P1;
        Env.StandAt(p, shop);
        p.coins = 100;
        KingdomEnhancedPlugin.Instance.LogSource.Infos.Clear();
        for (int i = 0; i < 300 && shop.Stock < 1; i++) Env.Frame(p, true, i == 0);
        Eq(1, p.Purchases, "precondition: the first purchase completed");
        for (int i = 0; i < 30; i++) Env.Frame(p, true, false);
        Eq(Native.None, p._payState, "precondition: idle between purchases");
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "precondition: the baker hold waits for restock");
        Eq(null, p.selectedPayable, "precondition: the native selection is cleared while the shelf is full");
        return (env, shop, p);
    }

    /// <summary>
    /// Baker shelf stock: after a purchase fills the shelf the hold waits for a beggar to free a
    /// slot instead of dropping; the freed shelf is re-selected by the native flow and the next
    /// frame continues with one synthesized press. Only native stock mutations free the slot -
    /// the mod must never synthesize while CanPay is false (the native None branch would then
    /// drop a coin on the ground), and never synthesize without the native selection.
    /// </summary>
    private static void BakerWaitsThenResumes()
    {
        (Env env, Shop shop, Player p) = MeadWait();
        int purchases = p.Purchases;
        int drops = p.GroundDrops;

        int injections = 0;
        for (int i = 0; i < 200; i++)
        {
            if (Env.Frame(p, true, false)) injections++;
            Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount,
                "the baker hold survives the lost selection");
        }
        Eq(0, injections, "the wait never synthesizes a press");
        Eq(purchases, p.Purchases, "the wait buys nothing");
        Eq(drops, p.GroundDrops, "the wait drops no coin");

        shop.Stock = 0;                                // a beggar ate the bread: one slot is free
        int resumed = 0;
        for (int i = 0; i < 240 && p.Purchases < 2; i++)
            if (Env.Frame(p, true, false)) resumed++;
        Eq(1, resumed, "the resumed purchase uses exactly one synthesized press");
        Eq(2, p.Purchases, "the freed shelf is bought again");
        Eq(1, shop.Stock, "the resold shelf holds one item again");
        Eq(drops, p.GroundDrops, "no coin may fall to the ground across the wait");

        Env.Frame(p, false, false);                    // release
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "release ends the hold");

        List<string> infos = KingdomEnhancedPlugin.Instance.LogSource.Infos;
        True(HasInfo(infos, "bind: branch=Baker"), "the bind line names the Baker branch");
        True(HasInfo(infos, "wait-stock: cause=stock"), "the wait line names the stock cause");
        Between(4.0f, 6.5f, InfoSeconds(infos, "wait-resume: waited="),
            "the resume line reports the measured wait");
        True(HasInfo(infos, "drop: reason=release receipts=2 waits=1"),
            "the aggregate drop line reports receipts and wait count");
    }

    /// <summary>Waiting past StockWaitCapSeconds (90s) drops the hold without buying or dropping.</summary>
    private static void BakerWaitTimesOutAtCap()
    {
        (Env env, Shop shop, Player p) = MeadWait();
        int purchases = p.Purchases;

        // dt 0.4 stays below StallSeconds (0.5): the frames do not look like a menu stall.
        int frames = 0;
        for (; frames < 400 && PatchPlayer_HoldPurchase.ActiveSessionCount > 0; frames++)
            Env.Frame(p, true, false, 0.4f);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "waiting past the cap ends the hold");
        True(frames > 200, "the cap must not trigger early, got " + frames + " frames");
        Eq(purchases, p.Purchases, "a timed out wait buys nothing");
        Eq(0, p.GroundDrops, "a timed out wait drops no coin");

        List<string> infos = KingdomEnhancedPlugin.Instance.LogSource.Infos;
        Between(90f, 91f, InfoSeconds(infos, "wait-timeout: waited="),
            "the timeout line reports the measured wait at the cap");
        True(HasInfo(infos, "drop: reason=no-stock-timeout"), "the drop line names the timeout");
    }

    /// <summary>Occupied shop, walking away and changing the action state all end the wait at once.</summary>
    private static void BakerWaitImmediateDrops()
    {
        (Env occupiedEnv, Shop occupiedShop, Player occupiedPlayer) = MeadWait();
        occupiedShop.interactingPlayer = occupiedEnv.P2;
        Env.Frame(occupiedPlayer, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "an occupied shop ends the wait");
        True(HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "drop: reason=occupied"),
            "the drop line names the occupancy");

        (Env reachEnv, Shop reachShop, Player reachPlayer) = MeadWait();
        Vector3 away = reachPlayer.transform.position;
        away.x = 100f;                                 // no payable within 0.5 of the player
        reachPlayer.transform.position = away;
        Env.Frame(reachPlayer, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "walking away ends the wait");
        True(HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "drop: reason=out-of-reach"),
            "the drop line names the distance");

        (Env runEnv, Shop runShop, Player runPlayer) = MeadWait();
        runPlayer.actionState = (int)PlayerAction.Run;
        Env.Frame(runPlayer, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "starting to run ends the wait");
        True(HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "drop: reason=action-state"),
            "the drop line names the action state");

        // The wallet check is explicitly not wait eligible (P1-4): a drained wallet ends the wait.
        (Env walletEnv, Shop walletShop, Player walletPlayer) = MeadWait();
        walletPlayer.wallet.Coins = 0;
        Env.Frame(walletPlayer, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "an empty wallet ends the wait");
        True(HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "drop: reason=wallet"),
            "the drop line names the wallet");

        // None of these ends may synthesize, buy or drop a coin afterwards.
        int purchases = occupiedPlayer.Purchases + reachPlayer.Purchases + runPlayer.Purchases
            + walletPlayer.Purchases;
        int drops = occupiedPlayer.GroundDrops + reachPlayer.GroundDrops + runPlayer.GroundDrops
            + walletPlayer.GroundDrops;
        int injections = 0;
        for (int i = 0; i < 60; i++)
        {
            if (Env.Frame(occupiedPlayer, true, false)) injections++;
            if (Env.Frame(reachPlayer, true, false)) injections++;
            if (Env.Frame(runPlayer, true, false)) injections++;
            if (Env.Frame(walletPlayer, true, false)) injections++;
        }
        Eq(0, injections, "ended waits never resume on their own");
        Eq(purchases, occupiedPlayer.Purchases + reachPlayer.Purchases + runPlayer.Purchases
            + walletPlayer.Purchases, "ended waits buy nothing");
        Eq(drops, occupiedPlayer.GroundDrops + reachPlayer.GroundDrops + runPlayer.GroundDrops
            + walletPlayer.GroundDrops, "ended waits drop no coin");
    }

    /// <summary>
    /// Scope boundary: only the Baker branch waits. A tag-whitelisted shop stops at a full shelf
    /// even though the shelf is freed right afterwards - the session is already gone.
    /// </summary>
    private static void TagShopFullShelfNeverWaits()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 1);
        Shop shop = env.ShopA;                         // ShopHammer tag, no Baker component
        Player p = env.P1;
        Env.StandAt(p, shop);
        p.coins = 100;
        KingdomEnhancedPlugin.Instance.LogSource.Infos.Clear();
        for (int i = 0; i < 300 && shop.Stock < 1; i++) Env.Frame(p, true, i == 0);
        Eq(1, p.Purchases, "precondition: one purchase completed");
        for (int i = 0; i < 30; i++) Env.Frame(p, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount,
            "a tag shop stops at a full shelf instead of waiting");
        True(HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "drop: reason=stock-no-wait"),
            "the drop line shows the shop was not wait eligible");

        shop.Stock = 0;                                // a freed shelf must not revive the hold
        int purchases = p.Purchases;
        int injections = 0;
        for (int i = 0; i < 200; i++)
            if (Env.Frame(p, true, false)) injections++;
        Eq(0, injections, "a dropped tag hold never resumes without a fresh press");
        Eq(purchases, p.Purchases, "no purchase after a tag shop stop");
        Eq(0, p.GroundDrops, "no ground drops after a tag shop stop");
    }

    /// <summary>
    /// Wrong shop window: while the baker hold waits, a closer selectable shop appears. The
    /// native flow re-selects it, so the wait must end (never synthesize against the wrong
    /// shop) and no purchase may happen at the rival shop.
    /// </summary>
    private static void BakerWaitWrongShopWindow()
    {
        (Env env, Shop shop, Player p) = MeadWait();
        Shop rival = env.AddShop("ShopBow", 30.25f, 4, 20, false);
        Env.StandAt(p, rival);                         // rival pay point is the closer one
        int purchases = p.Purchases;
        int drops = p.GroundDrops;

        Env.Frame(p, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "a closer rival shop ends the wait");
        int injections = 0;
        for (int i = 0; i < 200; i++)
            if (Env.Frame(p, true, false)) injections++;
        Eq(0, injections, "the wrong shop window never synthesizes a press");
        Eq(purchases, p.Purchases, "no purchase at the rival shop");
        Eq(0, rival.TransactionCompleteCalls, "the rival shop is never paid");
        Eq(drops, p.GroundDrops, "the wrong shop window drops no coin");
        True(HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "drop: reason=switched-shop"),
            "the drop line names the switched shop");
    }

    private static void PauseAndStallDrop()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        for (int i = 0; i < 5; i++) Env.Frame(p, true, i == 0);
        Eq(Native.Holding, p._payState, "precondition: holding at the shop");
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "precondition: one session");

        Time.timeScale = 0f;
        Env.Frame(p, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "pause drops the session");
        Time.timeScale = 1f;
        p.RecordReads = true;
        for (int i = 0; i < 200; i++) Env.Frame(p, true, false);
        Eq(1, p.Purchases, "after unpausing the native hold finishes one purchase");
        NoRead(p, 0.1f, "pause cancels acceleration for the rest of the hold");

        // Menu / load stall: frames stop, unscaled time keeps moving.
        Reset();
        Env stallEnv = new Env(priceA: 4, limitA: 20);
        Player stall = stallEnv.P1;
        Env.StandAt(stall, stallEnv.ShopA);
        stall.coins = 100;
        for (int i = 0; i < 5; i++) Env.Frame(stall, true, i == 0);
        Time.unscaledTime += 2f;                       // menu gap, no frames
        Env.Frame(stall, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "menu stall drops the session");
    }

    private static void ScopeInert()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        for (int i = 0; i < 400; i++) { Env.Frame(p, true, i == 0); if (p.Purchases >= 2 && p._payState == Native.None) break; }
        True(p.Purchases >= 2, "precondition: continuation active");

        OptionalQoLScope.IsActive = false;
        Env.Frame(p, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "leaving the world drops the session");
        p.RecordReads = true;
        int injections = 0;
        for (int i = 0; i < 150; i++)
            if (Env.Frame(p, true, false)) injections++;
        Eq(0, injections, "no synthetic press outside the world scope");
        NoRead(p, 0.1f, "no acceleration outside the world scope");
        Eq(0.4f, p.timeBetweenCoins, "interval stays vanilla outside the scope");
        OptionalQoLScope.IsActive = true;

        // Unknown layer / scene (IsCurrent false) behaves the same.
        Reset();
        Env layerEnv = new Env(priceA: 4, limitA: 20);
        Player layerPlayer = layerEnv.P1;
        Env.StandAt(layerPlayer, layerEnv.ShopA);
        layerPlayer.coins = 100;
        OptionalQoLScope.CurrentPredicate = _ => false;
        layerPlayer.RecordReads = true;
        int layerInjections = 0;
        for (int i = 0; i < 150; i++)
            if (Env.Frame(layerPlayer, true, i == 0)) layerInjections++;
        Eq(0, layerInjections, "an out of layer/scene player is never driven");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "no session for an out of layer player");
        NoRead(layerPlayer, 0.1f, "no acceleration for an out of layer player");
    }

    private static void DisabledToggleInert()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        for (int i = 0; i < 400; i++) { Env.Frame(p, true, i == 0); if (p.Purchases >= 2 && p._payState == Native.None) break; }
        int purchases = p.Purchases;
        True(purchases >= 2, "precondition: continuation active");

        ModConfig.HoldPurchaseEnabled.Value = false;
        PatchPlayer_HoldPurchase.Tick();
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "Tick clears sessions when disabled");
        Eq(0.4f, p.timeBetweenCoins, "interval restored when the toggle goes off");
        p.RecordReads = true;
        int injections = 0;
        for (int i = 0; i < 150; i++)
            if (Env.Frame(p, true, false)) injections++;
        Eq(0, injections, "disabled never synthesizes input");
        NoRead(p, 0.1f, "disabled never accelerates");

        ModConfig.HoldPurchaseEnabled = null;          // config not initialised yet
        Env.Frame(p, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "missing config entry is inert");
        NoRead(p, 0.1f, "missing config entry never accelerates");
    }

    private static void RemotePlayerUntouched()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        p.hasLocalAuthority = false;
        p.RecordReads = true;
        int injections = 0;
        for (int i = 0; i < 150; i++)
            if (Env.Frame(p, true, i == 0)) injections++;
        Eq(0, injections, "remote player input is never synthesized");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "no session for a remote player");
        NoRead(p, 0.1f, "no acceleration for a remote player");
        Eq(1, p.Purchases, "remote player still runs its own vanilla purchase");

        Reset();
        Env tunnelEnv = new Env(priceA: 4, limitA: 20);
        Player tunnel = tunnelEnv.P1;
        Env.StandAt(tunnel, tunnelEnv.ShopA);
        tunnel.coins = 100;
        tunnel.hasLocalAuthority = true;
        tunnel.TunnelInput = true;
        tunnel.RecordReads = true;
        int tunnelInjections = 0;
        for (int i = 0; i < 150; i++)
            if (Env.Frame(tunnel, true, i == 0)) tunnelInjections++;
        Eq(0, tunnelInjections, "tunneled input is never taken over");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "no session while tunneled");
        NoRead(tunnel, 0.1f, "no acceleration while tunneled");
    }

    private static void TwoPlayersIsolated()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20, priceB: 4, limitB: 20);
        Player p1 = env.P1;
        Player p2 = env.P2;
        Env.StandAt(p1, env.ShopA);
        Env.StandAt(p2, env.ShopB);
        p1.coins = 100;
        p2.coins = 100;

        int p1Injections = 0;
        int p2Injections = 0;
        for (int i = 0; i < 120; i++)
        {
            if (Env.Frame(p1, true, i == 0)) p1Injections++;
            if (Env.Frame(p2, true, i == 0)) p2Injections++;
            Eq(2, PatchPlayer_HoldPurchase.ActiveSessionCount, "both players hold their own session");
        }

        True(p1.Purchases >= 2, "player 1 keeps buying, got " + p1.Purchases);
        True(p2.Purchases >= 2, "player 2 keeps buying, got " + p2.Purchases);
        Eq(p1.Purchases, env.ShopA.TransactionCompleteCalls, "player 1 only pays shop A");
        Eq(p2.Purchases, env.ShopB.TransactionCompleteCalls, "player 2 only pays shop B");
        Eq(0, env.ShopA.TransactionCompleteCalls - p1.Purchases, "no cross player purchases");
        Eq(p1.HoldingEntered - 1, p1Injections, "player 1 continuation count");
        Eq(p2.HoldingEntered - 1, p2Injections, "player 2 continuation count");
        Eq(0, p1.GroundDrops + p2.GroundDrops, "no ground drops with two players");

        // Releasing player 1 must not disturb player 2's hold.
        int p2Purchases = p2.Purchases;
        Env.Frame(p1, false, false);
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "player 2 keeps its session");
        for (int i = 0; i < 60; i++) Env.Frame(p2, true, false);
        True(p2.Purchases > p2Purchases, "player 2 keeps buying after player 1 released");
        Eq(p1.Purchases, env.ShopA.TransactionCompleteCalls, "player 1 stopped at release");
    }

    private static void RestoreFailureReceipt()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;

        int launches = 0;
        Action<CurrencyType> record = p.wallet.OnLaunch;
        p.wallet.OnLaunch = type =>
        {
            record(type);
            launches++;
            if (launches == 3) p.FailAllIntervalWrites = true; // both Postfix and Finalizer fail
        };

        bool sawFailure = false;
        for (int i = 0; i < 60 && !sawFailure; i++)
        {
            Env.Frame(p, true, i == 0);
            if (PatchPlayer_HoldPurchase.PendingRestoreCount > 0) sawFailure = true;
        }
        True(sawFailure, "the failing restore must keep a receipt");
        Eq(1, PatchPlayer_HoldPurchase.PendingRestoreCount, "one receipt queued");
        Eq(0.1f, p.timeBetweenCoins, "temporary value still in place until the retry");
        True(KingdomEnhancedPlugin.Instance.LogSource.Warnings.Count > 0, "failure is logged");

        p.FailAllIntervalWrites = false;
        PatchPlayer_HoldPurchase.Tick();
        Eq(0, PatchPlayer_HoldPurchase.PendingRestoreCount, "Tick retries and clears the receipt");
        Eq(0.4f, p.timeBetweenCoins, "original interval returned by the retry");

        for (int i = 0; i < 60; i++) Env.Frame(p, true, false);
        Eq(0.4f, p.timeBetweenCoins, "later frames keep restoring normally");
        Eq(0, p.GroundDrops, "restore failure never disturbed the pay flow");
    }

    private static void Whitelist()
    {
        Reset();
        Env changeEnv = new Env(priceA: 4, limitA: 20);
        Shop changeShop = changeEnv.AddShop("ShopChangeRuler", 30f, 4, 20, false);
        Player changePlayer = changeEnv.P1;
        Env.StandAt(changePlayer, changeShop);
        changePlayer.coins = 100;
        changePlayer.RecordReads = true;
        int changeInjections = 0;
        for (int i = 0; i < 200; i++)
            if (Env.Frame(changePlayer, true, i == 0)) changeInjections++;
        Eq(0, changeInjections, "change-ruler shop never continues");
        NoRead(changePlayer, 0.1f, "change-ruler shop is never accelerated");
        True(changeShop.TransactionCompleteCalls >= 1, "change-ruler shop still works natively");
        Eq(0, changeShop.TransactionCompleteCalls - changePlayer.Purchases, "vanilla count");

        Reset();
        Env itemEnv = new Env(priceA: 4, limitA: 20);
        Shop itemShop = itemEnv.AddShop("ChangeItemShop", 30f, 4, 20, false);
        Player itemPlayer = itemEnv.P1;
        Env.StandAt(itemPlayer, itemShop);
        itemPlayer.coins = 100;
        itemPlayer.RecordReads = true;
        int itemInjections = 0;
        for (int i = 0; i < 120; i++)
            if (Env.Frame(itemPlayer, true, i == 0)) itemInjections++;
        Eq(0, itemInjections, "change-item shop never continues");
        NoRead(itemPlayer, 0.1f, "change-item shop is never accelerated");

        Reset();
        Env breadEnv = new Env(priceA: 4, limitA: 20);
        Shop bread = breadEnv.AddShop("Bakery", 30f, 4, 20, true);
        Player breadPlayer = breadEnv.P1;
        Env.StandAt(breadPlayer, bread);
        breadPlayer.coins = 100;
        int breadInjections = 0;
        for (int i = 0; i < 200; i++)
            if (Env.Frame(breadPlayer, true, i == 0)) breadInjections++;
        True(breadPlayer.Purchases >= 2, "bread shop restocks repeatedly");
        Eq(breadPlayer.HoldingEntered - 1, breadInjections, "bread shop uses the synthesized press");
        Eq(0, breadPlayer.GroundDrops, "bread shop never drops coins");
    }

    private static void NativeThrowSafe()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;

        int launches = 0;
        Action<CurrencyType> record = p.wallet.OnLaunch;
        p.wallet.OnLaunch = type =>
        {
            record(type);
            // Strike on the third coin: that frame already had the accelerated interval written.
            if (++launches == 3) p.wallet.ThrowOnLaunch = true;
        };

        bool threw = false;
        for (int i = 0; i < 120 && !threw; i++)
        {
            try
            {
                Env.Frame(p, true, i == 0);
            }
            catch (InvalidOperationException)
            {
                threw = true;
            }
        }
        True(threw, "native throw must propagate to the caller");
        True(launches >= 3, "the throw happened on an accelerated frame");
        Eq(0.4f, p.timeBetweenCoins, "Finalizer restored the interval after a native throw");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "Finalizer dropped the session");
        Eq(0, PatchPlayer_HoldPurchase.PendingRestoreCount, "no receipt left behind");
    }

    private static void WalkAwayEnds()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        for (int i = 0; i < 10; i++) Env.Frame(p, true, i == 0);
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "precondition: session active");

        Vector3 away = p.transform.position;
        away.x = 10f;                                  // no payable within 0.5 of the player
        p.transform.position = away;
        p.RecordReads = true;
        int purchases = p.Purchases;
        int injections = 0;
        for (int i = 0; i < 150; i++)
            if (Env.Frame(p, true, false)) injections++;
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "walking away drops the session");
        Eq(0, injections, "no press away from the shop");
        Eq(purchases, p.Purchases, "no purchase away from the shop");
        NoRead(p, 0.1f, "no acceleration after losing the shop");
    }

    private static void RunningPlayerNeverDrops()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;

        // Stop on the frame right after a completed purchase: that is exactly the frame
        // where the continuation press would be synthesized.
        for (int i = 0; i < 300; i++)
        {
            Env.Frame(p, true, i == 0);
            if (p.Purchases >= 1 && p._payState == Native.None) break;
        }
        True(p.Purchases >= 1 && p._payState == Native.None, "precondition: idle between purchases");
        int purchases = p.Purchases;

        // The player starts running while still holding the pay key: the native selection
        // block refuses the shop on this very frame, so the press must not be synthesized
        // (otherwise the native else branch would throw a coin on the ground).
        p.actionState = (int)PlayerAction.Run;
        bool injected = Env.Frame(p, true, false);
        Eq(false, injected, "no press while the player is running");
        Eq(0, p.GroundDrops, "running never turns into a ground drop");
        Eq(purchases, p.Purchases, "no purchase while running");

        for (int i = 0; i < 100; i++)
        {
            if (Env.Frame(p, true, false)) injected = true;
        }
        Eq(false, injected, "still no press while running");
        Eq(0, p.GroundDrops, "no coin dropped after running away");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "running ends the session");
    }

    /// <summary>
    /// Network client (no world auth): TransactionComplete only sets forceBlockPayment and the
    /// local pay state ends. The hold must survive the wait (native clears selectedPayable),
    /// stay silent until PerformPay arrives through the reply, then continue at the same shop.
    /// </summary>
    private static void ClientWaitsForReply()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        NetworkBigBoss.HasWorldAuth = false;
        Player p = env.P2;                                   // guest local player (playerId 1)
        Shop shop = env.ShopA;
        Env.StandAt(p, shop);
        p.coins = 100;
        p.RecordReads = true;
        Harness.WirePerformPayHook(shop);

        int injections = 0;
        for (int i = 0; i < 200 && !shop.PendingReply; i++)
            if (Env.Frame(p, true, i == 0)) injections++;
        True(shop.PendingReply, "client submitted the pay RPC");
        Eq(1, shop.TransactionCompleteCalls, "local insertion finished once");
        Eq(0, shop.PerformPayCalls, "no PerformPay before the reply");
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "hold survives the client wait");
        HasRead(p, 0.1f, "the client purchase is accelerated like the host");

        p.Reads.Clear();
        injections = 0;
        for (int i = 0; i < 40; i++)
        {
            if (Env.Frame(p, true, false)) injections++;
            Eq(null, p.selectedPayable, "native clears the selection while blocked");
            Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "same shop identity is kept");
        }
        Eq(0, injections, "no synthesized press while waiting");
        Eq(0, p.GroundDrops, "waiting never drops coins");
        NoRead(p, 0.1f, "no acceleration while waiting");

        // Reply code 1: forceBlockPayment cleared, PerformPay called, native re-selects the shop.
        shop.RecvApproved(p);
        Eq(1, shop.PerformPayCalls, "reply performs the payment");
        for (int i = 0; i < 80; i++)
            if (Env.Frame(p, true, false)) injections++;
        True(p.Purchases >= 2, "continuation resumes after the reply, got " + p.Purchases);
        Eq(p.HoldingEntered - 1, injections, "one synthesized press per continuation");
        Eq(0, p.GroundDrops, "no ground drops on the client");
        NetworkBigBoss.HasWorldAuth = true;
    }

    /// <summary>Reply code 2: forceBlockPayment cleared with a refund and never PerformPay.</summary>
    private static void ClientDenialStops()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        NetworkBigBoss.HasWorldAuth = false;
        Player p = env.P2;
        Shop shop = env.ShopA;
        Env.StandAt(p, shop);
        p.coins = 100;
        Harness.WirePerformPayHook(shop);

        for (int i = 0; i < 200 && !shop.PendingReply; i++) Env.Frame(p, true, i == 0);
        True(shop.PendingReply, "client submitted the pay RPC");
        int coinsAfterSpend = p.wallet.Coins;

        shop.RecvDenied(p.playerId);
        Eq(0, shop.PerformPayCalls, "denial never performs the payment");
        Eq(coinsAfterSpend + shop.Price, p.wallet.Coins, "denied purchase is refunded");

        int purchases = p.Purchases;
        int injections = 0;
        for (int i = 0; i < 150; i++)
            if (Env.Frame(p, true, false)) injections++;
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "denial ends the hold");
        Eq(0, injections, "a denial is never retried");
        Eq(purchases, p.Purchases, "no purchase after a denial");
        Eq(0, p.GroundDrops, "denial drops nothing");

        // A fresh press is allowed again afterwards.
        for (int i = 0; i < 60; i++) Env.Frame(p, true, i == 0);
        True(p.Purchases > purchases, "a fresh press may buy again after a denial");
        NetworkBigBoss.HasWorldAuth = true;
    }

    /// <summary>
    /// A PerformPay that belongs to another player at the same shop must never be taken as this
    /// hold's success receipt; the pending client wait ends instead of continuing on a false credit.
    /// </summary>
    private static void ForeignReceiptIgnored()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        NetworkBigBoss.HasWorldAuth = false;
        Player p = env.P2;
        Shop shop = env.ShopA;
        Env.StandAt(p, shop);
        p.coins = 100;
        Harness.WirePerformPayHook(shop);
        for (int i = 0; i < 200 && !shop.PendingReply; i++) Env.Frame(p, true, i == 0);
        True(shop.PendingReply, "client submitted the pay RPC");
        int purchases = p.Purchases;

        shop.RecvApproved(env.P1);                            // somebody else's transaction
        Eq(1, shop.PerformPayCalls, "foreign PerformPay happened on the same shop");
        int injections = 0;
        for (int i = 0; i < 150; i++)
            if (Env.Frame(p, true, false)) injections++;
        Eq(0, injections, "a foreign receipt never continues our hold");
        Eq(purchases, p.Purchases, "no extra purchase from a foreign receipt");
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "hold ends instead of waiting forever");
        Eq(0, p.GroundDrops, "no ground drops");
        NetworkBigBoss.HasWorldAuth = true;
    }

    /// <summary>
    /// Banker/restock style purchase at the same shop (outside the player input flow) must not
    /// start our hold's own buying; the player's purchase still follows the vanilla threshold.
    /// </summary>
    private static void BankerPurchaseIsInert()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Shop shop = env.ShopA;
        Env.StandAt(p, shop);
        p.coins = 100;
        Harness.WirePerformPayHook(shop);

        for (int i = 0; i < 5; i++) Env.Frame(p, true, i == 0);
        Eq(Native.Holding, p._payState, "precondition: holding, no purchase yet");

        shop.ExternalPurchase(p);                             // banker style, same shop
        Eq(1, shop.PerformPayCalls, "banker purchase performed pay");
        Eq(false, shop.PendingReply, "host path never waits for a reply");
        int injections = 0;
        for (int i = 5; i < 15; i++)
            if (Env.Frame(p, true, false)) injections++;
        Eq(0, injections, "no press before our own purchase completes");
        Eq(0, p.Purchases, "the banker purchase is not credited to the player");

        for (int i = 15; i < 200; i++)
            if (Env.Frame(p, true, false)) injections++;
        True(p.Purchases >= 1, "our own purchase still happens");
        Eq(p.HoldingEntered - 1, injections, "continuation count stays consistent");
        Eq(0, p.GroundDrops, "no ground drops");
    }

    /// <summary>
    /// A failing restore must never drop the receipt for a live object: it keeps retrying with
    /// backoff past the old give up count and only clears once the field is really returned.
    /// </summary>
    private static void RestoreNeverGivesUp()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        for (int i = 0; i < 40; i++) Env.Frame(p, true, i == 0);   // past the 0.6s hold

        // Every frame: write succeeds in the prefix, the restore in the postfix throws.
        int launches = 0;
        Action<CurrencyType> record = p.wallet.OnLaunch;
        p.wallet.OnLaunch = type =>
        {
            record(type);
            launches++;
            p.FailAllIntervalWrites = true;
        };
        for (int i = 0; i < 100 && PatchPlayer_HoldPurchase.PendingRestoreCount == 0; i++)
            Env.Frame(p, true, false);
        True(PatchPlayer_HoldPurchase.PendingRestoreCount >= 1, "failed restores keep a receipt");

        int retries = 0;
        while (retries < 14 && PatchPlayer_HoldPurchase.PendingRestoreCount > 0)
        {
            Time.unscaledTime += 10f;                          // defeat the backoff
            PatchPlayer_HoldPurchase.Tick();
            retries++;
        }
        True(retries > 8, "keeps retrying past the old 8 attempt give up, got " + retries);
        True(PatchPlayer_HoldPurchase.PendingRestoreCount >= 1, "receipt owned until it succeeds");

        p.FailAllIntervalWrites = false;
        Time.unscaledTime += 10f;
        PatchPlayer_HoldPurchase.Tick();
        Eq(0, PatchPlayer_HoldPurchase.PendingRestoreCount, "receipt cleared only after write back");
        Eq(0.4f, p.timeBetweenCoins, "the true original interval is returned");
    }

    /// <summary>Opening the settings panel must cancel the hold and keep it cancelled.</summary>
    private static void PanelOpenCancels()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        for (int i = 0; i < 400; i++)
        {
            Env.Frame(p, true, i == 0);
            if (p.Purchases >= 2 && p._payState == Native.None) break;
        }
        True(p.Purchases >= 2 && p._payState == Native.None, "precondition: idle between purchases");

        ModPanel.IsShown = true;
        Env.Frame(p, true, false);
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "the open panel drops the session");
        PatchPlayer_HoldPurchase.Tick();
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "Tick keeps it dropped");
        Eq(0.4f, p.timeBetweenCoins, "interval returned while the panel is open");

        p.RecordReads = true;
        int purchases = p.Purchases;
        int injections = 0;
        for (int i = 0; i < 150; i++)
            if (Env.Frame(p, true, false)) injections++;
        Eq(0, injections, "no press while the panel is open");
        Eq(purchases, p.Purchases, "no purchase while the panel is open");
        NoRead(p, 0.1f, "no acceleration while the panel is open");

        ModPanel.IsShown = false;
        for (int i = 0; i < 60; i++) Env.Frame(p, true, false);
        Eq(purchases, p.Purchases, "reopening does not resume without a fresh press");
        Env.Frame(p, true, true);
        for (int i = 0; i < 60; i++) Env.Frame(p, true, false);
        True(p.Purchases > purchases, "a fresh press works again after the panel closes");
    }

    private static void PendingAcrossRepress()
    {
        Reset();
        Env env = new Env(priceA: 20, limitA: 20);
        Player p = env.P1;
        p.coins = 200;
        int launches = 0;
        Action<CurrencyType> record = p.wallet.OnLaunch;
        p.wallet.OnLaunch = type => { record(type); if (++launches == 3) p.FailAllIntervalWrites = true; };
        for (int i = 0; i < 100 && PatchPlayer_HoldPurchase.PendingRestoreCount == 0; i++) Env.Frame(p, true, i == 0);
        True(PatchPlayer_HoldPurchase.PendingRestoreCount > 0, "old receipt exists");
        Env.Frame(p, false, false);
        // Reads still show our old applied interval. Permit new borrowing writes,
        // but fail returning the original until the explicit recovery below.
        p.FailAllIntervalWrites = false;
        p.FailOriginalRestore = true;
        p.RecordReads = true;
        for (int i = 0; i < 120; i++) Env.Frame(p, true, i == 0);
        NoRead(p, 0.03f, "new session cannot compound the old applied value");
        Eq(0.1f, p.timeBetweenCoins, "old owner retains its applied value");
        p.FailOriginalRestore = false;
        Time.unscaledTime += 10f;
        PatchPlayer_HoldPurchase.Tick();
        Eq(0.4f, p.timeBetweenCoins, "true original recovered after repress");
    }

    // ------------------------------------------------------------- helpers
    /// <summary>Scripted patched/vanilla comparison run: press, hold, release.</summary>
    private static string Script(Env env, bool patched, out int purchases)
    {
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        var trace = new StringBuilder();
        for (int i = 0; i < 80; i++)
        {
            bool payKey = i < 60;
            bool payKeyDown = i == 0;
            bool injected = false;
            if (patched)
            {
                injected = Harness.Frame(p, payKey, payKeyDown, false, 0.02f);
                Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "disabled run keeps no session");
            }
            else
            {
                Harness.NativeFrame(p, payKey, payKeyDown, 0.02f);
            }
            trace.Append(i).Append(':').Append(p._payState).Append(':')
                .Append(p.wallet.Coins).Append(':').Append(p.Purchases).Append(':')
                .Append(p.GroundDrops).Append(':').Append(injected ? 'I' : '-').Append(';');
        }
        purchases = p.Purchases;
        trace.Append("launches=");
        foreach (float t in p.CoinLaunchTimes) trace.Append(t.ToString("0.00")).Append(',');
        return trace.ToString();
    }

    private static void HasRead(Player player, float expected, string what)
    {
        foreach (float read in player.Reads)
            if (Math.Abs(read - expected) < 0.0005f) return;
        throw new Exception(what + ": no read of " + expected + " observed");
    }

    /// <summary>True when any logged line contains the marker.</summary>
    // ------------------------------------------------- issue #158: field transients

    /// <summary>
    /// One long in-game frame (autosave/GC): the frame's own unscaled length covers the whole
    /// gap, so the hold must survive it and keep buying without a fresh press.
    /// </summary>
    private static void HitchFrameKeepsHold()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        for (int i = 0; i < 30; i++) Env.Frame(p, true, i == 0);   // 0.6s: past the hold threshold
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "precondition: one live session");

        Env.Frame(p, true, false, 1.0f);                            // single 1s hitch frame
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "a hitch frame keeps the session");
        True(HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "hitch-continue"),
            "the hitch continuation is diagnosed once per session");

        int purchases = p.Purchases;
        for (int i = 0; i < 250; i++) Env.Frame(p, true, false);
        True(p.Purchases >= purchases + 1, "the hold keeps buying after the hitch, got "
            + p.Purchases + " (was " + purchases + ")");
        Eq(0, p.GroundDrops, "a hitch frame drops no coin");
    }

    /// <summary>
    /// A gap beyond the absolute cap ends the hold even when the frame's own length covers it
    /// (focus loss / load sized pauses are not distinguishable from giant hitches).
    /// </summary>
    private static void OversizeGapEndsHold()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        for (int i = 0; i < 30; i++) Env.Frame(p, true, i == 0);
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "precondition: one live session");

        Env.Frame(p, true, false, 8.0f);                            // gap > StallAbsoluteMaxSeconds
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "an oversize gap ends the session");
        int purchases = p.Purchases;
        for (int i = 0; i < 200; i++) Env.Frame(p, true, false);
        True(p.Purchases - purchases <= 1,
            "at most the in-flight vanilla round finishes; no new round is synthesized, got "
            + (p.Purchases - purchases));
    }

    /// <summary>
    /// A one-frame selection flicker on a non-Baker whitelisted shop (the native refresh clears
    /// selection for a frame) used to drop the session as stock-no-wait; the reentry grace must
    /// hold it until the native re-selects, then continue without a fresh press.
    /// </summary>
    private static void NonBakerFlickerGraceResumes()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Shop shop = env.ShopA;                                      // ShopHammer tag, not Baker
        Player p = env.P1;
        Env.StandAt(p, shop);
        p.coins = 100;
        for (int i = 0; i < 300 && p.Purchases < 1; i++) Env.Frame(p, true, i == 0);
        Eq(1, p.Purchases, "precondition: first purchase completed while holding");

        KingdomEnhancedPlugin.Instance.LogSource.Infos.Clear();
        p.selectedPayable = null;                                   // one-frame native clearing
        Env.Frame(p, true, false);
        Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount,
            "a selection flicker enters the reentry grace instead of dropping");
        True(HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "wait-grace"),
            "the grace wait is diagnosed");

        // issue #158 F-C: with the session surviving the flicker, HeldElapsed carries over, so
        // the resumed round must read the accelerated interval immediately (no fresh 0.6s gate).
        p.timeBetweenCoins = 0.4f;
        p.RecordReads = true;
        p.Reads.Clear();
        int purchases = p.Purchases;
        for (int i = 0; i < 250; i++) Env.Frame(p, true, false);
        True(p.Purchases >= purchases + 1, "the hold resumes and keeps buying after the flicker");
        HasRead(p, 0.1f, "the resumed round accelerates without re-arming the hold threshold");
        Eq(p.Purchases, shop.TransactionCompleteCalls, "all purchases stay at the same shop");
        Eq(0, p.GroundDrops, "the flicker frame drops no coin");
    }

    /// <summary>
    /// The reentry grace is bounded: a persistent selection failure ends the session at
    /// ReentryGraceSeconds instead of waiting forever (and never synthesizes a press).
    /// </summary>
    private static void NonBakerGraceTimesOut()
    {
        Reset();
        Env env = new Env(priceA: 4, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        for (int i = 0; i < 300 && p.Purchases < 1; i++) Env.Frame(p, true, i == 0);
        Eq(1, p.Purchases, "precondition: first purchase completed while holding");

        KingdomEnhancedPlugin.Instance.LogSource.Infos.Clear();
        int purchases = p.Purchases;
        for (int i = 0; i < 120; i++)                               // 2.4s of forced flicker > 1.5s cap
        {
            p.selectedPayable = null;                               // re-cleared every frame
            Env.Frame(p, true, false);
        }
        Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "the grace times out and ends the session");
        True(HasInfo(KingdomEnhancedPlugin.Instance.LogSource.Infos, "drop: reason=reentry-timeout"),
            "the timeout drop is diagnosed");
        Eq(purchases, p.Purchases, "the grace never synthesizes a purchase");
        Eq(0, p.GroundDrops, "the grace never drops a coin");
    }

    /// <summary>
    /// The user-facing pair of symptoms: a cheap shop where one vanilla round is shorter than
    /// the hold threshold. With continuation intact, every round after the first must run at
    /// the accelerated interval — proving acceleration and continuation share the fix.
    /// </summary>
    private static void CheapShopMultiRoundAcceleration()
    {
        Reset();
        Env env = new Env(priceA: 2, limitA: 20);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 100;
        p.timeBetweenCoins = 0.4f;
        p.RecordReads = true;
        for (int i = 0; i < 400; i++) Env.Frame(p, true, i == 0);
        True(p.Purchases >= 3, "one hold buys repeatedly at a cheap shop, got " + p.Purchases);
        HasRead(p, 0.1f, "rounds after the hold threshold read the accelerated interval");
        Eq(0.4f, p.timeBetweenCoins, "interval restored at every frame boundary");
        Eq(0, p.GroundDrops, "no coin ever falls");
    }

    // ------------------------------------------- issue #168 independent counterexamples

    /// <summary>Current 2.4 Player prefab timings (UnityPy read): keyDownThreshold 0.2s,
    /// timeBetweenCoins 0.3s — the Unity 1/3s delta clamp crosses both in one long frame.</summary>
    private static Player ArmedHold(out Env env, int price = 4)
    {
        Reset();
        env = new Env(priceA: price, limitA: 30);
        Player p = env.P1;
        Env.StandAt(p, env.ShopA);
        p.coins = 200;
        p.keyDownThreshold = 0.2f;
        p.touchPressedThreshold = 0.015f;
        p.timeBetweenCoins = 0.3f;
        p.timeBeforeTransaction = 0.3f;
        p.timeBeforeCancel = 0.7f;
        for (int i = 0; i < 300 && p.Purchases < 1; i++) Env.Frame(p, true, i == 0);
        Eq(1, p.Purchases, "armed");
        return p;
    }

    private static void IndependentScenarios()
    {
        // 1-coin shop: the injected press on a 1s hitch frame legitimately reaches Completed
        // inside the same native call; that outcome must retain the session.
        Run("independent_one_coin_hitch_reentry_completed_is_valid", () =>
        {
            Player p = ArmedHold(out Env e, 1);
            Eq(Native.None, p._payState, "reentry None");
            bool injected = Env.Frame(p, true, false, 1f);
            True(injected, "inject cheap item");
            Eq(Native.Completed, p._payState, "same call legitimately reaches Completed");
            Eq(0, p.GroundDrops, "no fallback coin");
            Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "valid Completed end state retains session");
        });
        // 4-coin shop: the same shape ends in Transaction and must retain the session too.
        Run("independent_one_second_hitch_on_reentry_continues", () =>
        {
            Player p = ArmedHold(out Env e);
            Eq(Native.None, p._payState, "before native reentry");
            bool injected = Env.Frame(p, true, false, 1f);
            True(injected, "synthesized fresh press");
            Eq(Native.Transaction, p._payState, "native legitimately advanced to transaction");
            Eq(0, p.GroundDrops, "no injection error currency fallback");
            Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "legitimate advanced-state hitch must retain session");
        });
        // Repeated 2s hitch frames keep the hold alive throughout.
        Run("independent_two_second_frames_continue", () =>
        {
            Player p = ArmedHold(out Env e);
            for (int i = 0; i < 4; i++) Env.Frame(p, true, false, 2f);
            Eq(1, PatchPlayer_HoldPurchase.ActiveSessionCount, "repeated slow frames");
            Eq(0, p.GroundDrops, "no ground drops");
        });
        // Sold out during grace drops even while waiting (CanPay false is a hard stop).
        Run("independent_grace_soldout_drops", () =>
        {
            Player p = ArmedHold(out Env e);
            p.selectedPayable = null;
            Env.Frame(p, true, false);
            e.ShopA.Blocked = true;
            p.selectedPayable = null;
            Env.Frame(p, true, false);
            Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "sold out drops even waiting");
            Eq(0, p.GroundDrops, "no coin drop");
        });
        // An ordinary missed callback (pause-shaped gap) still stops the hold.
        Run("independent_missed_callback_ordinary_frame_drops", () =>
        {
            Player p = ArmedHold(out Env e);
            Time.unscaledTime += 1f;
            Env.Frame(p, true, false);
            Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "missed ordinary frames stop");
        });
        // Grace recovery must not bypass the deadline: selection restoring after the 1.5s cap
        // ends the session instead of injecting (threshold raised to isolate injection itself).
        Run("independent_grace_expired_before_recovery_stops", () =>
        {
            Player p = ArmedHold(out Env e);
            p.selectedPayable = null;
            Env.Frame(p, true, false);
            p.selectedPayable = null;
            Env.Frame(p, true, false, 1f);
            p.selectedPayable = e.ShopA;
            p.keyDownThreshold = 1f;
            bool injected = Env.Frame(p, true, false, 1f);
            True(!injected, "must not inject expired hold after 2s wait");
            Eq(0, PatchPlayer_HoldPurchase.ActiveSessionCount, "elapsed 2s exceeds grace 1.5s");
        });
    }

    private static bool HasInfo(List<string> infos, string marker)
    {
        foreach (string line in infos)
            if (line.Contains(marker)) return true;
        return false;
    }

    /// <summary>Reads the seconds value that follows marker (its only "s"-suffixed number).</summary>
    private static float InfoSeconds(List<string> infos, string marker)
    {
        foreach (string line in infos)
        {
            int at = line.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) continue;
            at += marker.Length;
            int end = line.IndexOf('s', at);
            if (end < 0) break;
            return float.Parse(line.Substring(at, end - at).Replace(',', '.'),
                System.Globalization.CultureInfo.InvariantCulture);
        }
        throw new Exception("missing measured log value: " + marker);
    }

    private static void NoRead(Player player, float forbidden, string what)
    {
        foreach (float read in player.Reads)
            if (Math.Abs(read - forbidden) < 0.0005f)
                throw new Exception(what + ": forbidden read of " + forbidden + " observed");
    }

    private static void Reset()
    {
        Time.time = 0f;
        Time.deltaTime = 0f;
        Time.unscaledTime = 0f;
        Time.timeScale = 1f;
        OptionalQoLScope.IsActive = true;
        OptionalQoLScope.CurrentPredicate = _ => true;
        ModConfig.HoldPurchaseEnabled = new ConfigEntry<bool> { Value = true };
        ModPanel.IsShown = false;
        NetworkBigBoss.HasWorldAuth = true;
        MusketeerShop._object = null;
        MusketeerShop._payable = null;
        MusketeerShop._owner = null;
        MusketeerShop._layer = null;
        MusketeerShop._clearing = false;
        MusketeerShop._retiring = false;
        PatchPlayer_HoldPurchase.ResetOptionalTagSupportForTest();
        PatchPlayer_HoldPurchase.ResetAll();
        PatchPlayer_HoldPurchase.Tick();
        PatchPlayer_HoldPurchase.ResetAll();
        PatchPlayer_HoldPurchase.Tick();
        KingdomEnhancedPlugin.Instance.LogSource.Infos.Clear(); // each scenario must prove its own diagnostics
    }

    private static void Run(string name, Action body)
    {
        try
        {
            body();
            _passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception e)
        {
            _failed++;
            Console.WriteLine("FAIL " + name + " :: " + e.Message);
        }
    }

    private static void Eq<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception(what + " (expected " + expected + ", got " + actual + ")");
    }

    private static void True(bool condition, string what)
    {
        if (!condition) throw new Exception(what);
    }

    private static void Between(float min, float max, float actual, string what)
    {
        if (actual < min || actual > max)
            throw new Exception(what + " (expected [" + min + "," + max + "], got " + actual + ")");
    }
}
