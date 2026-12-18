using KingdomEnhancedMod;
using static AutoRestockTests.Program;

namespace AutoRestockTests;

internal static class SidedLanes
{
    internal static void RunAll()
    {
        Run("single_safe_wing_pauses_ninja_and_berserker_only_on_that_wing", SafeWingPausesRecruiting);
        Run("single_safe_wing_still_restocks_siege_ammo", SafeWingStillRestocksAmmo);
        Run("safe_wing_cancels_unpaid_orders_on_scan_and_non_tax_actions", SafeWingCancelsUnpaid);
        Run("safe_wing_lets_paid_orders_finish_departing", SafeWingKeepsPaidDeparture);
        Run("matching_wing_safety_wakes_sleeping_restock_without_advancing_time", MatchingSafetyWakesRestock);
        Run("missing_or_throwing_enemy_manager_allows_restock", EnemyManagerFailOpen);
        Run("equal_price_uses_least_stock_without_ignoring_lower_price", () =>
        {
            var e = NewEnv();
            Role(0, true, 10);
            var fuller = e.MakeShop(0, 2);
            fuller.Items = 3;
            var empty = e.MakeShop(0, 3);
            var best = e.MakeShop(0, 2);
            best.Items = 1;
            e.Banker._stashedCoins = 4;
            e.Tick();
            Ok(PumpUntil(e, () => Spend == 1), "one completed purchase");
            Eq(best.TransactionCompleteCalls, 1, "least stock among the cheapest stores");
            Eq(fuller.TransactionCompleteCalls + empty.TransactionCompleteCalls, 0, "other stores untouched");
        });
        Run("same_role_two_wings_finalize_independently_at_exact_threshold", () =>
        {
            var e = NewEnv();
            Role(2, true, 1);
            var left = e.MakeShop(2, 2);
            left.transform.position = new Vector3(-10, 0, 0);
            var right = e.MakeShop(2, 2);
            right.transform.position = new Vector3(10, 0, 0);
            e.Banker._stashedCoins = 8;
            e.Tick();
            Eq(Reserved, 2, "both wings independently leased");
            Ok(PumpUntil(e, () => Spend == 2), "opposite reservation must not suppress either commit");
            Eq(left.TransactionCompleteCalls, 1, "left purchased");
            Eq(right.TransactionCompleteCalls, 1, "right purchased");
        });
        Run("sided_zero_cancels_only_its_own_order_and_cooldown", () =>
        {
            var e = NewEnv();
            Role(2, true, 1);
            var left = e.MakeShop(2, 2);
            left.transform.position = new Vector3(-10, 0, 0);
            var right = e.MakeShop(2, 2);
            e.Banker._stashedCoins = 8;
            e.Tick();
            ModConfig.AutoRestockNinjasLeftTarget.Value = 0;
            e.Frame();
            Eq(Reserved, 1, "only left order canceled");
            Has(PatchEconomy_AutoRestock.GetSummary(2, 0), "已关闭", "zero disables left");
            Has(PatchEconomy_AutoRestock.GetSummary(2, 1), "采购 1", "right still in flight");
            Ok(PumpUntil(e, () => Spend == 1), "right purchase completes");
            Eq(left.TransactionCompleteCalls, 0, "left not debited");
            Eq(right.TransactionCompleteCalls, 1, "right bought");
        });
        Run("unbuilt_wing_does_not_block_other_wing_or_take_slot", () =>
        {
            var e = NewEnv();
            Role(6, true, 1);
            e.MakeAmmo(6, 5, 0);
            e.Banker._stashedCoins = 20;
            e.Tick();
            Eq(Reserved, 1, "right alone can dispatch");
            Has(PatchEconomy_AutoRestock.GetSummary(6, 0), "左侧未建", "missing left not logged as a blocker");
            Has(PatchEconomy_AutoRestock.GetSummary(6, 1), "采购 1", "right still gets stocked");
        });
        Run("ammo_then_worker_then_archer_independent_of_role_index", () =>
        {
            var e = NewEnv();
            Role(0, true, 1);
            Role(1, true, 1);
            Role(6, true, 1);
            var worker = e.MakeShop(0, 1);
            var archer = e.MakeShop(1, 1);
            var barrel = e.MakeAmmo(6, 1, 0);
            e.Banker._stashedCoins = 4;
            e.Tick();
            Eq(Reserved, 2, "both highest available tiers leased");
            Ok(PumpUntil(e, () => Spend == 2), "both purchases finish");
            Eq(barrel.TransactionCompleteCalls, 1, "T1 precedes shop roles");
            Eq(worker.TransactionCompleteCalls, 1, "T2 precedes archers");
            Eq(archer.TransactionCompleteCalls, 0, "no budget left for T3");
        });
        Run("T1_and_T3_round_robin_remember_their_own_success_across_other_tiers", () =>
        {
            var e = NewEnv();
            var ammoLeft = e.MakeAmmo(6, 1, 0);
            ammoLeft.transform.position = new Vector3(-12, 0, 0);
            var ammoRight = e.MakeAmmo(6, 1, 0);
            var archer = e.MakeShop(1, 1);
            var ninja = e.MakeShop(2, 1);
            Role(1, true, 9);
            Role(2, true, 9);

            void Round(bool ammoOn, Payable expected)
            {
                Role(6, ammoOn, 9);
                e.Banker._stashedCoins = 2;
                e.Tick();
                Eq(Reserved, 1, "one slot financed");
                int bought = Spend;
                Ok(PumpUntil(e, () => Spend > bought && Reserved == 0), "one purchase and exit");
                Eq(expected.TransactionCompleteCalls, 1, "rotated to the next still-deficient lane");
                Eq(Spend, bought + 1, "one debit per round");
            }

            Round(true, ammoLeft);
            Round(false, archer);
            Round(true, ammoRight);
            Round(false, ninja);
            Eq(ammoLeft.TransactionCompleteCalls + ammoRight.TransactionCompleteCalls
                + archer.TransactionCompleteCalls + ninja.TransactionCompleteCalls, 4, "both tiers advanced independently");
        });
        Run("only_T1_may_borrow_a_second_busy_farm_assistant", () =>
        {
            var e = NewEnv();
            BankAssistantCoordinator.OnlyFarmAssistants = true;
            Role(0, true, 1);
            Role(5, true, 1);
            Role(1, true, 1);
            e.MakeShop(0, 1);
            e.MakeShop(5, 1);
            e.MakeShop(1, 1);
            e.Banker._stashedCoins = 20;
            e.Tick();
            Eq(Reserved, 1, "only a single farm assistant for T2/T3");
            Has(PatchEconomy_AutoRestock.GetSummary(0), "采购 1", "T2 worker has first lease");
            Eq(BankAssistantCoordinator.AllowSecondBusyBorrow.ToArray(), new[] { false, false, false }, "neither tier allows a second busy borrow");

            Role(7, true, 1);
            e.MakeAmmo(7, 1, 0);
            e.Tick();
            Eq(Reserved, 2, "T1 may borrow the second assistant alongside the lower tier");
            Eq(BankAssistantCoordinator.AllowSecondBusyBorrow.Last(), true, "T1 sends explicit permission");
            Has(PatchEconomy_AutoRestock.GetSummary(7, 1), "采购 1", "fire tower gets second lease");

            e = NewEnv();
            BankAssistantCoordinator.OnlyFarmAssistants = true;
            Role(1, true, 1);
            Role(2, true, 1);
            e.MakeShop(1, 1);
            e.MakeShop(2, 1);
            e.Banker._stashedCoins = 20;
            e.Tick();
            Eq(Reserved, 1, "T3 can borrow one farm collector but not two");
            Eq(BankAssistantCoordinator.AllowSecondBusyBorrow.ToArray(), new[] { false, false }, "T3 does not request second busy borrow");
        });
        Run("same_sum_quota_swap_replans_without_a_count_version_change", () =>
        {
            var e = NewEnv();
            Role(2, true, 1);
            ModConfig.AutoRestockNinjasRightTarget.Value = 0;
            var left = e.MakeShop(2, 2);
            var right = e.MakeShop(2, 2);
            left.transform.position = new Vector3(-10, 0, 0);
            e.Banker._stashedCoins = 8;
            e.Tick();
            Eq(Reserved, 1, "left started and right is disabled");
            long version = AutoRestockCounts.Version;

            ModConfig.AutoRestockNinjasLeftTarget.Value = 0;
            ModConfig.AutoRestockNinjasRightTarget.Value = 1;
            e.Tick(); // same clock, balance and counts as before
            Eq(version, AutoRestockCounts.Version, "settings-only change");
            Eq(Reserved, 1, "left canceled and right immediately replaced it");
            Has(PatchEconomy_AutoRestock.GetSummary(2, 0), "已关闭", "left closed");
            Has(PatchEconomy_AutoRestock.GetSummary(2, 1), "采购 1", "right not put into left's cooldown");
            Ok(PumpUntil(e, () => Spend == 1), "right completes");
            Eq(left.TransactionCompleteCalls, 0, "no payment on canceled side");
            Eq(right.TransactionCompleteCalls, 1, "right paid once");

            // No prior order or timer can mask a failure to notice a quota change.
            e = NewEnv();
            Role(2, true, 1);
            ModConfig.AutoRestockNinjasRightTarget.Value = 0;
            left = e.MakeShop(2, 2);
            left.transform.position = new Vector3(-10, 0, 0);
            right = e.MakeShop(2, 2);
            left.Items = 1;
            AutoRestockCounts.HookShopAddItem(left);
            e.Banker._stashedCoins = 4;
            e.Tick();
            Eq(Reserved, 0, "left met; scheduler waiting indefinitely on unchanged state");
            ModConfig.AutoRestockNinjasLeftTarget.Value = 0;
            ModConfig.AutoRestockNinjasRightTarget.Value = 1;
            e.Tick();
            Eq(Reserved, 1, "settings alone wake previously satisfied planner");
        });
        Run("fire_tower_summary_distinguishes_retired_unbuilt_and_full", () =>
        {
            var e = NewEnv();
            Role(7, true, 12);
            e.Banker._stashedCoins = 20;
            e.Tick();
            Has(PatchEconomy_AutoRestock.GetSummary(7, 0), "左侧未建", "empty left wing");
            Has(PatchEconomy_AutoRestock.GetSummary(7, 1), "右侧未建", "empty right wing");

            var left = (PayableComponent)e.MakeAmmo(7, 2, 0);
            left.transform.position = new Vector3(-10, 0, 0);
            left.Owner.JobOpen = false;
            var right = (PayableComponent)e.MakeAmmo(7, 2, 9);
            SiegeAmmoCounts.SetCount(7, 9);
            e.Tick();
            Has(PatchEconomy_AutoRestock.GetSummary(7, 0), "左侧无前线火塔（仅剩旧内塔）", "left is retired");
            Has(PatchEconomy_AutoRestock.GetSummary(7, 1), "弹药已满，等待消耗", "right is a full frontline tower");
            Eq(Reserved, 0, "neither lane can purchase yet");

            left.Owner.JobOpen = true;
            e.Tick();
            Eq(Reserved, 1, "reactivation alone wakes the planner");
            Has(PatchEconomy_AutoRestock.GetSummary(7, 0), "采购 1", "left orders after reactivation");
            Eq(Spend, 0, "no coins spent before the order is delivered");

            right.Owner.JobOpen = false;
            SiegeAmmoCounts.SetCount(7, 0);
            e.Tick();
            Has(PatchEconomy_AutoRestock.GetSummary(7, 1), "右侧无前线火塔（仅剩旧内塔）", "right is retired");
        });
        Run("fire_tower_retirement_cancels_purchase_with_another_same_wing_site", () =>
        {
            var e = NewEnv();
            Role(7, true, 12);
            e.Banker._stashedCoins = 20;
            var inner = (PayableComponent)e.MakeAmmo(7, 1, 0);
            var outer = (PayableComponent)e.MakeAmmo(7, 2, 0);
            e.Tick();
            Eq(Reserved, 1, "cheaper inner tower has an order while usable");

            inner.Owner.JobOpen = false;
            e.Frame(tax: false);
            Eq(Reserved, 0, "live gate cancels order despite a usable tower on the same wing");
            Eq(Spend, 0, "retired tower never debited the bank");
            e.SetTime(2.1f);
            Ok(PumpUntil(e, () => Spend == 1), "frontline tower receives the replacement order");
            Eq(inner.TransactionCompleteCalls, 0, "retired tower received no jars");
            Eq(outer.TransactionCompleteCalls, 1, "frontline tower received one jar");
        });
        Run("berserkers_and_fire_towers_both_support_two_wings_and_missing_right", () =>
        {
            foreach (int role in new[] { 3, 7 })
            {
                var e = NewEnv();
                Role(role, true, 1);
                Payable left = role == 3 ? e.MakeShop(3, 2) : e.MakeAmmo(7, 2, 0);
                left.transform.position = new Vector3(-10, 0, 0);
                e.Banker._stashedCoins = 8;
                e.Tick();
                Eq(Reserved, 1, "single built wing can order");
                Has(PatchEconomy_AutoRestock.GetSummary(role, 1), "右侧未建", "missing right is isolated");
                Payable right = role == 3 ? e.MakeShop(3, 2) : e.MakeAmmo(7, 2, 0);
                if (role == 3) AutoRestockCounts.SetStock(3, 0); // publish a registry-only version change
                right.selectedByP1 = true;
                e.Tick();
                Has(PatchEconomy_AutoRestock.GetSummary(role, 1), "玩家支付占用", "right has its own block reason");
                Has(PatchEconomy_AutoRestock.GetSummary(role, 0), "采购 1", "left not affected by right blocker");
                right.selectedByP1 = false;
                e.SetTime(2.1f);
                Eq(Reserved, 2, "both wings have an order once the right side is buyable");
                Ok(PumpUntil(e, () => Spend == 2), "both wings can pay independently");
                Eq(left.TransactionCompleteCalls, 1, "left paid once");
                Eq(right.TransactionCompleteCalls, 1, "right paid once");
            }
        });
    }

    private static void SafeWingPausesRecruiting()
    {
        foreach (bool rightSafe in new[] { true, false })
        {
            var e = NewEnv();
            e.Enemies.RightSafe = rightSafe;
            e.Enemies.LeftSafe = !rightSafe;
            e.Banker._stashedCoins = 20;
            int safeSide = rightSafe ? 1 : 0;
            var shops = new[] { e.MakeShop(2, 1), e.MakeShop(2, 1), e.MakeShop(3, 1), e.MakeShop(3, 1) };
            for (int i = 0; i < shops.Length; i++)
                shops[i].transform.position = new Vector3(i % 2 == 0 ? -10 : 10, 0, 0);
            Role(2, true, 1);
            Role(3, true, 1);

            e.Tick();
            foreach (int role in new[] { 2, 3 })
            {
                Eq(PatchEconomy_AutoRestock.GetSummary(role, safeSide), "现有 0 · 待领 0 · 采购 0 · 该侧已安全", "safe wing does not order");
                Has(PatchEconomy_AutoRestock.GetSummary(role, 1 - safeSide), "采购 1", "opposite wing orders");
            }
            Eq(Reserved, 2, "only two orders on the wing with enemies");
            Ok(PumpUntil(e, () => Spend == 2 && Reserved == 0), "both roles buy and walk out");
            for (int i = 0; i < shops.Length; i++)
                Eq(shops[i].TransactionCompleteCalls, i % 2 == safeSide ? 0 : 1, "native purchases stay on the wing with enemies");
            Eq(e.Banker._stashedCoins, 16, "only the two opposite-wing orders are charged");
        }
    }

    private static void SafeWingStillRestocksAmmo()
    {
        var e = NewEnv();
        e.Enemies.RightSafe = true;
        Role(2, true, 1);
        Role(6, true, 1);
        Role(7, true, 1);
        var ninja = e.MakeShop(2, 1);
        var barrel = e.MakeAmmo(6, 1, 0);
        var jar = e.MakeAmmo(7, 1, 0);
        e.Banker._stashedCoins = 10;
        e.Tick();

        Has(PatchEconomy_AutoRestock.GetSummary(2, 1), "该侧已安全", "recruiting is paused on the same wing");
        Ok(PumpUntil(e, () => Spend == 2), "the safe wing can still buy both ammo types");
        Eq(ninja.TransactionCompleteCalls, 0, "right ninja shop stayed paused");
        Eq(barrel.TransactionCompleteCalls, 1, "right barrel purchased");
        Eq(jar.TransactionCompleteCalls, 1, "right jar purchased");
        Eq(e.Banker._stashedCoins, 6, "both ammo purchases debited");
    }

    private static void SafeWingCancelsUnpaid()
    {
        foreach (int role in new[] { 2, 3 })
        foreach (string action in new[] { "scan", "last coin", "purchase" })
        {
            var e = NewEnv();
            Role(role, true, 1);
            var right = e.MakeShop(role, 1);
            e.Banker._stashedCoins = 10;
            e.Tick();
            Eq(Reserved, 1, "right order started while both wings have enemies");

            int coinsBefore = action == "purchase" ? 2 : 1;
            Ok(PumpUntil(e, () => AutoRestockCoinSlotVisual.TotalCoinsLaunched == coinsBefore), "order reached the expected coin stage");
            if (action == "scan")
            {
                e.Enemies.RightSafe = true;
                e.Tick();
            }
            else
            {
                if (action == "purchase")
                {
                    e.Frame(0.23f, tax: false);
                    Eq(AutoRestockCoinSlotVisual.SeatedCoinCount, 2, "both coins landed before the final wait expires");
                }
                Eq(Spend, 0, "order is still unpaid");
                e.Enemies.RightSafe = true;
                e.Frame(action == "last coin" ? 0.21f : 0.13f, tax: false);
                Eq(AutoRestockCoinSlotVisual.TotalCoinsLaunched, coinsBefore, "no additional visual coin after the safety flip");
                Eq(Reserved, 0, "due action cancels on the non-tax frame");
                e.Tick();
            }

            Eq(Reserved, 0, "unpaid assistant released and lane blocked");
            Eq(right.TransactionCompleteCalls, 0, "canceled order never calls native purchase");
            Eq(Spend, 0, "canceled order never spends");
            Eq(e.Banker._stashedCoins, 10, "balance untouched");
            Eq(PatchEconomy_AutoRestock.GetSummary(role, 1), "现有 0 · 待领 0 · 采购 0 · 该侧已安全", "scan refreshes the safe wing summary");

            e.Enemies.RightSafe = false;
            e.Tick();
            Eq(Reserved, 1, "redirect ending clears the canceled order's retry delay immediately");
        }
    }

    private static void SafeWingKeepsPaidDeparture()
    {
        var e = NewEnv();
        Role(2, true, 1);
        Role(3, true, 1);
        var ninja = e.MakeShop(2, 1);
        var berserker = e.MakeShop(3, 1);
        e.Banker._stashedCoins = 10;
        e.Tick();
        Ok(PumpUntil(e, () => Spend == 2), "both right orders paid");
        Eq(Reserved, 2, "paid assistants are still walking out");

        e.Enemies.RightSafe = true;
        int movesBefore = BankAssistantCoordinator.MoveCalls;
        e.Frame();
        Eq(Reserved, 2, "safety scan preserves both departure reservations");
        Eq(BankAssistantCoordinator.MoveCalls, movesBefore + 2, "both paid assistants keep walking");
        Ok(PumpUntil(e, () => Reserved == 0), "both departure reservations released after walking out");
        Eq(ninja.TransactionCompleteCalls, 1, "ninja charged once");
        Eq(berserker.TransactionCompleteCalls, 1, "berserker charged once");
        Eq(Spend, 2, "no extra debit on departure");
        Eq(e.Banker._stashedCoins, 6, "balance reflects the original purchases");
    }

    private static void MatchingSafetyWakesRestock()
    {
        foreach (bool bothSafe in new[] { true, false })
        {
            var e = NewEnv();
            Role(2, true, 1);
            Role(3, true, 1);
            foreach (int role in new[] { 2, 3 })
            {
                var left = e.MakeShop(role, 1);
                left.transform.position = new Vector3(-10, 0, 0);
                left.Items = 1;
                AutoRestockCounts.HookShopAddItem(left);
            }
            var ninja = e.MakeShop(2, 1);
            var berserker = e.MakeShop(3, 1);
            e.Banker._stashedCoins = 10;
            e.Enemies.RightSafe = true;
            e.Tick();
            Eq(Reserved, 0, "left wing met, right wing paused");
            var nextScan = typeof(PatchEconomy_AutoRestock).GetField("_nextScanTime", BindingFlags.NonPublic | BindingFlags.Static);
            Eq((float)nextScan.GetValue(null), float.PositiveInfinity, "planner is asleep with no timed scan");
            long countsVersion = AutoRestockCounts.Version;
            float now = Time.time;

            e.Enemies.LeftSafe = e.Enemies.RightSafe = bothSafe;
            e.Tick();
            Eq(Time.time, now, "wake in the same frame");
            Eq(AutoRestockCounts.Version, countsVersion, "counts did not wake the planner");
            Eq(e.Banker._stashedCoins, 10, "balance did not wake the planner");
            Eq(Reserved, 2, "safety alone resumes both right orders");
            Ok(PumpUntil(e, () => Spend == 2), "both resumed orders complete");
            Eq(ninja.TransactionCompleteCalls, 1, "right ninja restocked");
            Eq(berserker.TransactionCompleteCalls, 1, "right berserker restocked");
        }
    }

    private static void EnemyManagerFailOpen()
    {
        foreach (bool missing in new[] { true, false })
        {
            var e = NewEnv();
            e.Enemies.RightSafe = true;
            if (missing) e.M.enemies = null;
            else e.Enemies.ThrowOnQuery = true;
            Role(2, true, 1);
            Role(3, true, 1);
            var ninja = e.MakeShop(2, 1);
            var berserker = e.MakeShop(3, 1);
            e.Banker._stashedCoins = 10;
            e.Tick();

            Eq(Reserved, 2, "unavailable enemy manager does not block dispatch");
            Ok(PumpUntil(e, () => Spend == 2), "unavailable enemy manager does not block debit");
            Eq(ninja.TransactionCompleteCalls, 1, "right ninja restocked");
            Eq(berserker.TransactionCompleteCalls, 1, "right berserker restocked");
            Eq(KingdomEnhancedPlugin.Instance.LogSource.Warnings.Count, 0, "no tick fault escapes the native query guard");
        }
    }
}
