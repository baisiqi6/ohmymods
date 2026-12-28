using KingdomEnhancedMod;
using UnityEngine;
using static AutoRestockTests.Program;

namespace AutoRestockTests;

internal static class CitizenHallCases
{
    private const int Hall = PatchEconomy_AutoRestock.RoleCitizenHall;
    private const int Peasant = 4;

    private static Env Setup(int threshold = 4, int cap = 6)
    {
        var env = NewEnv();
        env.Banker._stashedCoins = 100;
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            var wall = Fake.Attach(new Wall(), Fake.NewGO("wall", env.Layer));
            wall.transform.position = new Vector3(side == Side.Left ? -20 : 20, 0, 0);
            env.Kingdom.intactWall[side] = wall.gameObject;
        }
        ModConfig.AutoRestockCitizenHallsEnabled.Value = true;
        ModConfig.AutoRestockCitizenHallsTarget.Value = threshold;
        ModConfig.AutoRestockPeasantsTarget.Value = cap;
        return env;
    }

    private static readonly float[] TownOffsets = { -3.3f, -2f, -0.8f, 0.8f, 2f, 3.3f };

    private static CitizenHousePayable House(Env env, int available, float x = 5, bool ships = true, int capacity = 6)
    {
        var hall = Fake.Attach(new CitizenHousePayable { Price = 2, _numberOfAvailableCitizens = available },
            Fake.NewGO("citizen hall", env.Layer));
        hall.transform.position = new Vector3(x, 0, 0);
        int slots = System.Math.Max(capacity, available);
        for (int i = 0; i < slots; i++)
        {
            var slot = Fake.NewGO("citizen_" + i, env.Layer);
            float offset = slots == 1 ? 0f : TownOffsets[System.Math.Min(i, TownOffsets.Length - 1)];
            slot.transform.position = new Vector3(x + offset, 0, 0);
            hall.citizens.Add(slot);
        }
        if (ships)
            hall.TransactionCompleteF = _ =>
            {
                hall._numberOfAvailableCitizens--;
                AutoRestockCounts.SetLive(Peasant, AutoRestockCounts.LiveCount(Peasant) + 1);
            };
        CitizenHallRestock.Observe(hall);
        return hall;
    }

    internal static void Run()
    {
        Program.Run("citizen_hall_prefers_fullest_and_ignores_bread_stock", () =>
        {
            var env = Setup(cap: 1);
            var smaller = House(env, 4);
            var fullest = House(env, 6, 15);
            AutoRestockCounts.SetStock(Peasant, 100);
            env.Tick();
            Eq(Reserved, 1, "hall-only role schedules despite bakery stock");
            Ok(PumpUntil(env, () => fullest.TransactionCompleteCalls == 1 && Reserved == 0), "purchase completes");
            Eq(smaller.TransactionCompleteCalls, 0, "smaller hall waits");
            Eq(fullest._numberOfAvailableCitizens, 5, "one citizen purchased");
            Eq(env.Banker._stashedCoins, 96, "double native price");
            Has(PatchEconomy_AutoRestock.GetSummary(Hall), "已达上限", "idle cap reached");
        });

        Program.Run("citizen_hall_spawn_slot_outside_wall_skips_and_cancels_inflight", () =>
        {
            var env = Setup(cap: 2);
            // Center 19 < right wall 20, but slot #5 is at 19 + 3.3 = 22.3 (outside wall).
            var protruding = House(env, 6, 19);
            env.Tick();
            Eq(Reserved, 0, "protruding spawn slot is not scheduled");
            Has(PatchEconomy_AutoRestock.GetSummary(Hall), "出货位在墙外", "summary reports protruding spawn slot");

            // Adding a safe hall allows purchase while protruding hall stays untouched.
            var safe = House(env, 4, 5);
            env.Frame();
            Ok(PumpUntil(env, () => safe.TransactionCompleteCalls == 1 && Reserved == 0), "safe hall completes");
            Eq(protruding.TransactionCompleteCalls, 0, "protruding hall never purchased");
            Eq(Spend, 1, "only safe hall debited");

            // In-flight order cancels with zero debit when a 6th citizen spawns outside the wall.
            // Center 17.5: slot #4 (offset +2.0 -> 19.5 < 20) is safe, slot #5 (offset +3.3 -> 20.8 > 20) protrudes.
            var shifting = House(env, 5, 17.5f);
            env.Frame();
            Eq(Reserved, 1, "slot #4 inside wall schedules");
            shifting._numberOfAvailableCitizens = 6;
            env.Frame();
            Eq(Reserved, 0, "spawn slot moving outside wall cancels order in flight");
            Eq(shifting.TransactionCompleteCalls, 0, "cancelled before native pay");
            Eq(Spend, 1, "no second debit");
        });

        Program.Run("citizen_hall_native_level_one_and_threshold_change", () =>
        {
            var env = Setup();
            var hall = House(env, 1);
            env.Tick();
            Eq(Reserved, 0, "threshold four blocks one native citizen");
            Has(PatchEconomy_AutoRestock.GetSummary(Hall), "待攒满", "waiting for more citizens");
            ModConfig.AutoRestockCitizenHallsTarget.Value = 1;
            env.Frame();
            Ok(PumpUntil(env, () => hall.TransactionCompleteCalls == 1), "one citizen threshold schedules");
            Eq(hall._numberOfAvailableCitizens, 0, "native hall purchased");
        });

        Program.Run("citizen_hall_wall_and_shelter_gates", () =>
        {
            var env = Setup();
            var outside = House(env, 6, 21);
            env.Tick();
            Has(PatchEconomy_AutoRestock.GetSummary(Hall), "墙外跳过", "outside hall skipped");
            var inside = House(env, 6);
            CitizenHallRestock.SetSheltered(inside, true);
            env.Frame();
            Has(PatchEconomy_AutoRestock.GetSummary(Hall), "夜间避难中", "safe sheltered hall skipped");
            Eq(Spend, 0, "no purchase");
            CitizenHallRestock.SetSheltered(inside, false);
            env.Frame();
            Eq(Reserved, 1, "unsheltered hall schedules");
            env.Kingdom.intactWall[Side.Right].GetComponent<Wall>().isIntact = false;
            env.Frame();
            Eq(Reserved, 0, "wall breach interrupts");
            Eq(Spend, 0, "no debit");
            Eq(outside.TransactionCompleteCalls + inside.TransactionCompleteCalls, 0, "no native transaction");
            var leftSafe = House(env, 4, -5);
            env.Frame();
            Ok(PumpUntil(env, () => leftSafe.TransactionCompleteCalls == 1 && Reserved == 0),
                "intact opposite wing continues purchasing while breached side stays skipped");
            Eq(leftSafe._numberOfAvailableCitizens, 3, "stops once opposite wing drops below threshold");
            Eq(inside.TransactionCompleteCalls, 0, "breached side remains skipped");
        });

        Program.Run("citizen_hall_cap_change_and_incoming_revalidate", () =>
        {
            var env = Setup(cap: 2);
            var hall = House(env, 6);
            AutoRestockCounts.SetLive(Peasant, 1);
            env.Tick();
            Eq(Reserved, 1, "one slot left");
            AutoRestockCounts.SetIncoming(Peasant, 1);
            env.Frame();
            Eq(Reserved, 0, "incoming recruit satisfies cap");
            Eq(Spend, 0, "no debit");
            ModConfig.AutoRestockPeasantsTarget.Value = 3;
            env.Frame();
            Eq(Reserved, 1, "changed cap wakes planner");
            hall._numberOfAvailableCitizens = 3;
            env.Frame();
            Eq(Reserved, 0, "available population fell below threshold");
            Eq(Spend, 0, "still no debit");
        });

        Program.Run("citizen_hall_unconfirmed_native_payment_faults_once", () =>
        {
            var env = Setup();
            var hall = House(env, 6, ships: false);
            env.Tick();
            Ok(PumpUntil(env, () => Spend == 1 && Reserved == 0), "unconfirmed purchase finishes");
            for (int i = 0; i < 100; i++) env.Frame(.1f);
            Eq(Spend, 1, "faulted hall does not debit again");
            Eq(hall.TransactionCompleteCalls, 1, "single native transaction");
            Has(PatchEconomy_AutoRestock.GetSummary(Hall), "店铺故障", "fault displayed");
        });

        Program.Run("citizen_hall_registry_forget_and_clear", () =>
        {
            var env = Setup();
            var hall = House(env, 4);
            Ok(CitizenHallRestock.Refresh(env.M, true), "registered hall snapshot");
            Eq(CitizenHallRestock.TotalCount, 1, "one tracked hall");
            Eq(CitizenHallRestock.EligibleCount, 1, "one eligible hall");
            CitizenHallRestock.Forget(hall);
            CitizenHallRestock.Refresh(env.M, true);
            Eq(CitizenHallRestock.TotalCount, 0, "forgotten hall excluded");
            CitizenHallRestock.Observe(hall);
            CitizenHallRestock.ClearAll();
            CitizenHallRestock.Refresh(env.M, true);
            Eq(CitizenHallRestock.TotalCount, 0, "clear drops all hall references");
        });
    }
}
