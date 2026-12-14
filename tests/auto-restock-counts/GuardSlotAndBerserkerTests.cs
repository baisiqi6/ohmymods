using System.Collections;
using KingdomEnhancedMod;
using Counts = KingdomEnhancedMod.AutoRestockCounts;
using Hooks = KingdomEnhancedMod.AutoRestockCountsHooks;

internal static class GuardSlotAndBerserkerTests
{
    private const int ArcherRole = 1, BerserkerRole = 3, Left = 0, Right = 1;

    private static void Exit(Archer archer)
    {
        archer.ExitGuardSlot();
        Hooks.Archer_ExitGuardSlot.Postfix(archer);
    }

    internal static void Run()
    {
        Test.Run("archer_guard_slot_hooks_update_live_count_before_refresh", () =>
        {
            var e = new Env();
            var actor = e.MakeCharacter("Archer");
            var archer = actor.GetComponent<Archer>();
            var slot = new GuardSlot();
            Test.Assert(e.R(), "seed ready");
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "ground archer counted");
            int scans = e.Enums;
            long version = Counts.Version;
            actor.gameObject.throwOnGetComponent = true;

            archer.SetGuardSlot(slot);
            Hooks.Archer_SetGuardSlot.Postfix(archer);
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "slot assignment removes ground coverage immediately");
            Test.Eq(Counts.Version, version + 1, "assignment changes version once");
            archer.EnterGuardSlot(slot);
            Hooks.Archer_EnterGuardSlot.Postfix(archer);
            Test.Eq(Counts.Version, version + 1, "enter after assignment is idempotent");
            Exit(archer);
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "live archer restored immediately");
            Test.Eq(Counts.Version, version + 2, "exit changes version once");

            archer.EnterGuardSlot(slot);
            Hooks.Archer_EnterGuardSlot.Postfix(archer);
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "direct entry also removes coverage");
            Test.Eq(Counts.Version, version + 3, "direct entry changes version");
            Test.Assert(e.R(), "steady tower count ready");
            Test.Eq(e.Enums, scans, "guard hooks do not enumerate the roster");
        });

        Test.Run("archer_assign_job_updates_live_count_without_set_guard_slot", () =>
        {
            var e = new Env();
            var archer = e.MakeCharacter("Archer").GetComponent<Archer>();
            var groundJob = new UnityEngine.GameObject();
            var towerJob = new UnityEngine.GameObject();
            var slot = new GuardSlot();
            towerJob.Add(slot);
            e.SetPlaced(e.MakeShop("Bow", 1));
            Test.Assert(e.R(), "seed ready");
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "ground archer counted");
            long version = Counts.Version;

            void AssertSteadyRefresh(string stage)
            {
                int scans = e.Enums;
                int stockQueries = Native.GetItemCountCalls;
                int guardReads = archer.GuardSlotReads;
                UnityEngine.Time.frameCount++;
                Test.Assert(e.R(), stage + " refresh ready");
                Test.Eq(e.Enums, scans, stage + " refresh does not enumerate the roster");
                Test.Eq(Native.GetItemCountCalls, stockQueries, stage + " refresh does not query stock");
                Test.Eq(archer.GuardSlotReads, guardReads, stage + " refresh does not read guard fields");
            }

            archer.AssignJob(groundJob);
            Hooks.Archer_AssignJob.Postfix(archer);
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "non-guard job leaves ground coverage unchanged");
            Test.Eq(Counts.Version, version, "non-guard job leaves version unchanged");
            AssertSteadyRefresh("non-guard job");

            archer.AssignJob(towerJob);
            Hooks.Archer_AssignJob.Postfix(archer);
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "tower assignment removes coverage before climbing");
            Test.Eq(Counts.Version, version + 1, "tower assignment changes version once");
            AssertSteadyRefresh("tower assignment");

            archer.EnterGuardSlot(slot);
            Hooks.Archer_EnterGuardSlot.Postfix(archer);
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "enter after assignment does not remove coverage twice");
            Test.Eq(Counts.Version, version + 1, "enter after assignment leaves version unchanged");
            AssertSteadyRefresh("tower entry");

            Exit(archer);
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "exit restores ground coverage immediately");
            Test.Eq(Counts.Version, version + 2, "exit changes version once");
            AssertSteadyRefresh("tower exit");
        });

        Test.Run("seed_and_add_track_tower_archers_without_counting_them", () =>
        {
            var e = new Env();
            var seeded = e.MakeCharacter("Archer");
            var seededArcher = seeded.GetComponent<Archer>();
            seededArcher._guardSlot = new GuardSlot();
            Test.Assert(e.R(), "seed ready");
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "tower archer excluded at seed");
            Test.Eq(seeded._damageable.DeathSubscriberCount, 1, "tower archer subscribes to death");
            Exit(seededArcher);
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "seeded archer returns to ground count");

            var added = e.MakeCharacter("Archer");
            var addedArcher = added.GetComponent<Archer>();
            addedArcher.inGuardSlot = true;
            Hooks.Kingdom_AddCharacter.Postfix(e.Kingdom, added);
            long version = Counts.Version;
            Test.Assert(e.R(), "tower archer admitted");
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "tower archer adds no ground coverage");
            Test.Eq(Counts.Version, version, "uncounted admission does not change version");
            Test.Eq(added._damageable.DeathSubscriberCount, 1, "admitted archer subscribes to death");
            Exit(addedArcher);
            Test.Eq(Counts.LiveCount(ArcherRole), 2, "admitted archer counts on exit");

            Counts.Reset();
            Test.Eq(seeded._damageable.DeathSubscriberCount + added._damageable.DeathSubscriberCount, 0, "reset detaches death handlers");
            Test.Eq(((IDictionary)Refl.SF("_trackedArchers")).Count, 0, "reset clears the archer index");
        });

        Test.Run("tower_and_ground_deaths_and_tower_removal_never_restore_coverage", () =>
        {
            var e = new Env();
            var tower = e.MakeCharacter("Archer");
            var ground = e.MakeCharacter("Archer");
            var removed = e.MakeCharacter("Archer");
            tower.GetComponent<Archer>().inGuardSlot = removed.GetComponent<Archer>().inGuardSlot = true;
            Test.Assert(e.R(), "seed ready");
            long version = Counts.Version;
            tower._damageable.FireDeath();
            Exit(tower.GetComponent<Archer>());
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "tower death and exit leave the ground archer alone");
            Test.Eq(Counts.Version, version, "uncounted death and exit change no count");
            ground._damageable.FireDeath();
            Exit(ground.GetComponent<Archer>());
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "ground death remains excluded after exit");
            Test.Eq(Counts.Version, version + 1, "ground death changes count once");

            Hooks.Kingdom_RemoveCharacter.Prefix(removed);
            e.Kingdom._characters.Remove(removed);
            Test.Eq(removed._damageable.DeathSubscriberCount, 0, "tower removal detaches death handler");
            Test.Eq(((IDictionary)Refl.SF("_trackedArchers")).Count, 2, "tower removal drops the pointer index entry");
            Exit(removed.GetComponent<Archer>());
            Test.Assert(e.R(), "refresh ready after exits");
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "removed and dead archers remain excluded");
        });

        Test.Run("steady_refresh_does_not_poll_archer_guard_slots", () =>
        {
            var e = new Env();
            var ground = e.MakeCharacter("Archer").GetComponent<Archer>();
            var tower = e.MakeCharacter("Archer").GetComponent<Archer>();
            tower.EnterGuardSlot(new GuardSlot());
            e.SetPlaced(e.MakeShop("Bow", 1));
            Test.Assert(e.R(), "seed ready");
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "only the ground archer is counted");
            int groundReads = ground.GuardSlotReads, towerReads = tower.GuardSlotReads;
            int scans = e.Enums, stockQueries = Native.GetItemCountCalls;
            long version = Counts.Version;
            for (int i = 0; i < 5; i++)
            {
                UnityEngine.Time.frameCount++;
                Test.Assert(e.R(), "steady refresh ready");
            }
            Test.Eq(ground.GuardSlotReads - groundReads, 0, "steady refresh does not read ground archer guard fields");
            Test.Eq(tower.GuardSlotReads - towerReads, 0, "steady refresh does not read tower archer guard fields");
            Test.Eq(e.Enums, scans, "steady refresh does not enumerate the roster");
            Test.Eq(Native.GetItemCountCalls, stockQueries, "steady refresh does not poll stock");
            Test.Eq(Counts.Version, version, "steady refresh leaves version unchanged");

            var slot = new GuardSlot();
            ground.SetGuardSlot(slot);
            Hooks.Archer_SetGuardSlot.Postfix(ground);
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "assignment excludes the archer immediately");
            Test.Eq(Counts.Version, version + 1, "assignment changes version once");
            Exit(ground);
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "active archer is counted immediately on exit");
            Test.Eq(Counts.Version, version + 2, "active exit changes version once");
            ground.EnterGuardSlot(slot);
            Hooks.Archer_EnterGuardSlot.Postfix(ground);
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "direct entry excludes the archer immediately");
            Test.Eq(Counts.Version, version + 3, "direct entry changes version once");

            ground.gameObject.activeInHierarchy = false;
            Exit(ground);
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "inactive archer cannot add coverage on exit");
            Test.Eq(Counts.Version, version + 3, "inactive exit leaves version unchanged");
            Test.Eq(tower.GuardSlotReads, towerReads, "hooks do not read another archer's guard fields");
            Test.Eq(e.Enums, scans, "hooks do not enumerate the roster");
            Test.Eq(Native.GetItemCountCalls, stockQueries, "hooks do not query stock");
        });

        Test.Run("pending_archer_admission_uses_guard_slot_events_before_refresh", () =>
        {
            var e = new Env();
            Test.Assert(e.R(), "seed ready");
            long version = Counts.Version;
            var actor = e.MakeCharacter("Archer");
            var archer = actor.GetComponent<Archer>();
            var slot = new GuardSlot();
            Hooks.Kingdom_AddCharacter.Postfix(e.Kingdom, actor);
            archer.SetGuardSlot(slot);
            Hooks.Archer_SetGuardSlot.Postfix(archer);
            archer.EnterGuardSlot(slot);
            Hooks.Archer_EnterGuardSlot.Postfix(archer);
            Test.Eq(archer.GuardSlotReads, 0, "pending archer is not read by guard hooks");

            Test.Assert(e.R(), "pending tower archer admitted");
            Test.Eq(actor._damageable.DeathSubscriberCount, 1, "tower archer is tracked at admission");
            Test.Eq(Counts.LiveCount(ArcherRole), 0, "tower archer is excluded at admission");
            Test.Eq(Counts.Version, version, "tower admission leaves version unchanged");
            Exit(archer);
            Test.Eq(Counts.LiveCount(ArcherRole), 1, "admitted archer counts immediately on exit");
            Test.Eq(Counts.Version, version + 1, "admitted archer exit changes version once");
        });

        Test.Run("musketeer_and_heavy_shield_guard_hooks_do_not_add_bow_coverage", () =>
        {
            var e = new Env();
            var musketeer = e.MakeCharacter("Archer").GetComponent<Archer>();
            var shield = e.MakeCharacter("Archer").GetComponent<Archer>();
            musketeer.inGuardSlot = shield.inGuardSlot = true;
            MusketeerIdentity.Units.Add(musketeer);
            HeavyShieldIdentity.CareerRoot = shield.gameObject;
            try
            {
                Test.Assert(e.R(), "seed ready");
                long version = Counts.Version;
                Exit(musketeer);
                Exit(shield);
                Test.Assert(e.R(), "refresh ready");
                Test.Eq(Counts.LiveCount(ArcherRole), 0, "neither career enters bow coverage");
                Test.Eq(Counts.Version, version, "untracked careers leave version alone");
            }
            finally
            {
                MusketeerIdentity.Units.Remove(musketeer);
                HeavyShieldIdentity.CareerRoot = null;
            }
        });

        Test.Run("berserker_leaders_are_excluded_on_each_side_at_seed_add_and_promotion", () =>
        {
            var e = new Env();
            e.MakeCharacter("Berserker").GetComponent<Berserker>().side = Side.Left;
            var oldRight = e.MakeCharacter("Berserker");
            oldRight.GetComponent<Berserker>().side = Side.Right;
            var promotedInPlace = e.MakeCharacter("Berserker").GetComponent<Berserker>();
            promotedInPlace.side = Side.Right;
            var berserkerShop = e.MakeShop("BerserkerTool", 2, side: Side.Right);
            var leaderShop = e.MakeShop("BerserkerLeaderTool", 3, side: Side.Right);
            e.SetPlaced(berserkerShop, leaderShop);
            foreach (bool byFlag in new[] { true, false }) MakeLeader(e, byFlag);
            Test.Assert(e.R(), "seed ready");
            Test.Eq(Counts.LiveCount(BerserkerRole, Left), 1, "ordinary left");
            Test.Eq(Counts.LiveCount(BerserkerRole, Right), 2, "ordinary right");
            Test.Eq(Counts.StockCount(BerserkerRole, Right), 2, "only ordinary tools in stock");
            Test.Eq(leaderShop.GetItemCountCalls, 0, "leader tool shop is outside the registry");

            int scans = e.Enums;
            Hooks.Kingdom_RemoveCharacter.Prefix(oldRight);
            e.Kingdom._characters.Remove(oldRight);
            foreach (bool byFlag in new[] { true, false })
                Hooks.Kingdom_AddCharacter.Postfix(e.Kingdom, MakeLeader(e, byFlag));
            Test.Assert(e.R(), "prefab replacement and add ready");
            Test.Eq(Counts.LiveCount(BerserkerRole, Right), 1, "promoted prefab does not replace right-side coverage");
            Test.Eq(Counts.LiveCount(BerserkerRole, Left), 1, "left remains counted");

            long version = Counts.Version;
            promotedInPlace.isLeader = true;
            Test.Assert(e.R(), "in-place promotion synced");
            Test.Eq(Counts.LiveCount(BerserkerRole, Right), 0, "in-place promotion removes right coverage");
            Test.Eq(Counts.LiveCount(BerserkerRole, Left), 1, "in-place promotion leaves left untouched");
            Test.Eq(Counts.Version, version + 1, "in-place retirement changes version once");
            Test.Eq(promotedInPlace.GetComponent<Damageable>().DeathSubscriberCount, 0, "retirement detaches death handler");
            Test.Eq(e.Enums, scans, "promotion does not enumerate the roster");
        });
    }

    private static Character MakeLeader(Env env, bool byFlag)
    {
        var actor = env.MakeCharacter("Berserker");
        var berserker = actor.GetComponent<Berserker>();
        berserker.side = byFlag ? Side.Left : Side.Right;
        berserker.isLeader = byFlag;
        actor.gameObject.tag = byFlag ? "Berserker" : "BerserkerLeader";
        actor.gameObject.undefinedTag = "BerserkerLeader";
        return actor;
    }
}
