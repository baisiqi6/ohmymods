using System;
using System.Linq;
using KingdomEnhancedMod;
using UnityEngine;
using static KingdomEnhancedMod.TaxCollectionRules;
using static KingdomEnhancedMod.BankAssistantCoordinator;

static class Program
{
    static int _passed, _failed;

    static void Test(string name, Action test)
    {
        try { test(); _passed++; Console.WriteLine("PASS " + name); }
        catch (Exception e) { _failed++; Console.WriteLine("FAIL " + name + " — " + e.Message); }
    }

    static void Check(bool value, string why)
    {
        if (!value) throw new InvalidOperationException(why);
    }

    static void Eq<T>(T want, T actual, string why) where T : IEquatable<T>
        => Check(want.Equals(actual), $"{why}: expected {want}, got {actual}");

    sealed class Env
    {
        public readonly Managers M = new();
        public readonly Banker B = new();

        public Env()
        {
            PatchEconomy_TaxCollection.Install();
            TaxCollectionResetHook(false);
            GameObject.Created.Clear();
            Managers.Inst = M;
            BankAssistantCoordinator.Banker = B;
            Array.Clear(Reserved);
            Placements.Clear();
            Returns.Clear();
            Reservations = 0;
            for (int i = 0; i < Actors.Length; i++)
            {
                Actors[i] = new GameObject("tax assistant");
                Actors[i].transform.SetParent(M.world.gameLayer, false);
                var renderer = Actors[i].AddComponent<SpriteRenderer>();
                renderer.sortingLayerID = 4;
                renderer.sortingOrder = 10;
            }
            Time.time = 0f; Time.timeScale = 1f;
            NetworkBigBoss.HasWorldAuth = true; NetworkBigBoss.IsOnline = false;
            GreekBankScope.IsActive = true;
            ModConfig.Enabled = new ToggleEntry(); ModConfig.AutoTaxCollectionEnabled = new ToggleEntry();
            LayerMask.Mask = 1;
            Scanner.Enemies = (_, _) => false;
            PatchEconomy_Banker.Outcome = TaxBankDepositOutcome.Applied;
            PatchEconomy_Banker.Attempts = 0;
            KingdomEnhancedPlugin.Instance.LogSource.Warnings.Clear();
        }

        public Character Citizen(float x, int coins = 5, int capacity = 5, int threshold = 1)
        {
            var go = new GameObject("citizen");
            go.transform.SetParent(M.world.gameLayer, false);
            go.transform.position = new Vector3(x, 0f, 0f);
            go.AddComponent<Archer>();
            var citizen = new Character(go);
            citizen.wallet.Balance = coins;
            citizen.wallet.TotalCapacity = capacity;
            citizen.wallet.payTaxesAbove = threshold;
            M.kingdom._characters.Add(citizen);
            return citizen;
        }

        public Portal PortalAt(float x, bool destroyed = false)
        {
            var portal = new Portal { state = destroyed ? Portal.State.Destroyed : Portal.State.Idle };
            portal.transform.position = new Vector3(x, 0f, 0f);
            M.kingdom.AllPortals.Add(portal);
            return portal;
        }

        public void Frames(int count, float delta = 0.05f)
        {
            for (int i = 0; i < count; i++)
            {
                Time.deltaTime = delta; Time.time += delta;
                TaxCollectionTickHook(B, M, true);
            }
        }
        public void Until(Func<bool> condition, string failure)
        {
            for (int i = 0; i < 300 && !condition(); i++) Frames(1);
            Check(condition(), failure);
        }
        public int Active => Reserved.Count(x => x);
        public GameObject[] Visuals => GameObject.Created
            .Where(o => o.GetComponent<SpriteRenderer>()?.sprite != null).ToArray();
    }

    static CitizenCandidate Candidate(long id, float x, float first)
        => new(id, x, 5, 5, 1, false, true, false, first);

    static int Main()
    {
        Test("wallet fullness and first-coin rules", () =>
        {
            Check(!IsWalletTaxableFull(4, 5, 1, false), "half full");
            Check(IsWalletTaxableFull(5, 5, 1, false), "full");
            Check(!IsWalletTaxableFull(5, 5, 5, false), "threshold");
            Check(!IsWalletTaxableFull(5, 5, -1, false), "disabled threshold");
            Check(!IsWalletTaxableFull(5, 5, 1, true), "native paying");
            Check(!IsWalletTaxableFull(5, 0, 1, false), "invalid capacity");
            Check(!CanContinueCollection(4, 5, 1, false, 0, 2), "strict first coin");
            Check(CanContinueCollection(4, 5, 1, false, 1, 2), "continue after first coin");
            Check(!CanContinueCollection(5, 5, 1, false, 1, 30), "trip cap");
            Eq(4, CoinsDue(5, 1), "due above threshold");
            Eq(0, CoinsDue(int.MinValue, 5), "invalid negative balance cannot overflow");
        });

        Test("oldest full first, stable ties, spacing preference and fallback, exclusive chain", () =>
        {
            CitizenCandidate[] citizens = { Candidate(3, 0, 0), Candidate(4, 20, 2), Candidate(2, 4, 0) };
            Check(TrySelectNewTarget(citizens, Array.Empty<long>(), Array.Empty<float>(), out var target), "select");
            Eq(2L, target.TargetId, "oldest with stable id tie");
            Check(TrySelectNewTarget(citizens, new long[] { 2 }, new float[] { 0 }, out target), "spaced");
            Eq(4L, target.TargetId, "prefer dispersed candidate");
            Check(TrySelectNewTarget(citizens, new long[] { 2, 4 }, new float[] { 0 }, out target), "fallback");
            Eq(3L, target.TargetId, "fallback still excludes claims");
            Check(TrySelectChainTarget(citizens, new long[] { 3 }, 0f, 29, out target), "chain");
            Eq(2L, target.TargetId, "nearest eligible unclaimed neighbor");
            Check(!TrySelectChainTarget(citizens, Array.Empty<long>(), 0f, 30, out _), "cap cannot chain");
        });

        Test("unqualified, paying, carried, dead and boarding citizens never touched", () =>
        {
            var e = new Env();
            var half = e.Citizen(1, 3);
            var knight = e.Citizen(1); knight.gameObject.AddComponent<Knight>();
            var beggar = e.Citizen(1); beggar.gameObject.AddComponent<Beggar>();
            var peasant = e.Citizen(1); peasant.gameObject.AddComponent<Peasant>();
            var worker = e.Citizen(1); worker.gameObject.AddComponent<Worker>();
            var berserker = e.Citizen(1); berserker.gameObject.AddComponent<Berserker>();
            var player = e.Citizen(1); player.gameObject.AddComponent<Player>();
            var banker = e.Citizen(1); banker.gameObject.AddComponent<Banker>();
            var embarked = e.Citizen(1); embarked.gameObject.Put(new Embarkee { IsEmbarked = true });
            var boarding = e.Citizen(1); boarding.gameObject.Put(new Embarkee { IsTargetingEmbarkable = true });
            e.Citizen(1).grabbed = true;
            e.Citizen(1).inert = true;
            e.Citizen(1)._damageable.isDead = true;
            e.Citizen(1).wallet._payingTaxes = true;
            e.Citizen(1, 5, 5, 5);
            e.Citizen(1).gameObject.SetActive(false);
            e.Citizen(1).transform.SetParent(new GameObject("outside layer").transform, false);
            e.Frames(60);
            Eq(0, Reservations, "no lease for ineligible targets");
            Eq(0, half.gameObject.ComponentReads, "half wallets skipped before any GetComponent");
            Eq(0, e.M.kingdom._characters.Sum(c => c.wallet.Writes), "wallets untouched");
        });

        Test("only one tax collector for one hunter; each coin is conserved and visual only", () =>
        {
            var e = new Env();
            var c = e.Citizen(1);
            c.wallet.payTaxesSound = new Sound { Throws = true };
            c.wallet.currencyPickupSound = new CurrencyMap<Sound> { Coins = new Sound() };
            e.Until(() => e.B.Stash == 1, "first transfer");
            Eq(1, Reservations, "exclusive hunter even with free slots");
            Eq(4, c.wallet.Balance, "first transfer is one coin");
            Eq(1, c.wallet.payTaxesSound.Calls, "sound tried without blocking commit");
            Eq(0, c.wallet.currencyPickupSound.Coins.Calls, "prefer the tax sound when present");
            c.wallet.payTaxesSound = null;
            var fx = e.Visuals.Single();
            Eq(4, fx.GetComponent<SpriteRenderer>().sortingLayerID, "sorting layer");
            Eq(12, fx.GetComponent<SpriteRenderer>().sortingOrder, "sorting order");
            e.Frames(40);
            Eq(1, Reservations, "no duplicate hunter dispatch");
            Eq(1, c.wallet.Balance, "retain native threshold");
            Eq(4, e.B.Stash, "exactly four stash credits");
            Eq(4, c.wallet.Writes, "exactly four wallet writes");
            Check(c.wallet.currencyPickupSound.Coins.Calls > 0, "native coin pickup sound is the fallback");
            Eq(0, e.Active, "lease returned");
            Check(Returns.Single(), "returned home");
        });

        Test("runtime dispatch spreads occupied slots; max three concurrent", () =>
        {
            var e = new Env();
            foreach (float x in new[] { 1f, 2f, 3f, 20f, -20f }) e.Citizen(x, 30, 30, 1);
            e.Frames(1);
            Eq(3, e.Active, "maximum three");
            Check(Placements.Contains(16.5f) && Placements.Contains(-16.5f), "take both distant routes");
        });

        Test("chain without instant placement; a 28-coin trip only takes two more", () =>
        {
            var e = new Env();
            var first = e.Citizen(1, 29, 29, 1);
            var second = e.Citizen(4, 4);
            e.Until(() => first.wallet.Balance == 1, "28 collected");
            second.wallet.Balance = 5;
            e.Until(() => e.B.Stash == 30, "chain collected two");
            Eq(3, second.wallet.Balance, "rest of next target untouched");
            Eq(1, Reservations, "same assistant handles both targets");
            Eq(0, Placements.Count, "chain runs rather than teleports");
            e.Frames(60);
            Eq(30, e.B.Stash, "trip never takes coin 31");
            Check(Returns.Single(), "full trip goes home");
        });

        Test("arrival revalidates first coin and 8-second approach timeout", () =>
        {
            var e = new Env(); var c = e.Citizen(7);
            e.Frames(5); Eq(1, e.Active, "approaching");
            c.wallet.Balance = 3;
            e.Frames(65);
            Eq(0, c.wallet.Writes, "half bag at arrival never charged");

            e = new Env(); c = e.Citizen(6); e.M.kingdom.Right = 200f;
            e.Frames(1);
            for (int i = 0; i < 161; i++)
            {
                c.transform.position = new Vector3(Actors[0].transform.position.x + 6, 0, 0);
                e.Frames(1);
            }
            Eq(0, c.wallet.Writes, "unreachable target not charged");
            e.Until(() => Returns.Contains(true), "timed-out collector returns");
        });

        Test("outside day boundaries, portal ring and entry bias", () =>
        {
            Check(!IsDaytimeSafeForOutside(true, false, 5.5f, false, false), "dawn cutoff strict");
            Check(!IsDaytimeSafeForOutside(true, false, 17.5f, false, false), "dusk cutoff strict");
            Check(!IsDaytimeSafeForOutside(true, false, float.NaN, false, false), "invalid clock");
            Check(IsPositionSafeOutside(16f, -10f, 10f, false, 0f, true, 30f), "14 is inclusive");
            Check(!IsPositionSafeOutside(-17f, -10f, 10f, true, -30f, false, 0f), "left portal ring");
            Check(!IsPositionSafeOutside(16f, -10f, 10f, false, 0f, true, float.NaN), "invalid right portal");
            Eq(8.5f, ComputeEntryX(12, 0, -10, 10, false, 0, true, 30), "can enter inside wall");
            Eq(-8.5f, ComputeEntryX(-12, 0, -10, 10, true, -30, false, 0), "left entry towards camp");
            var e = new Env(); var c = e.Citizen(17); var portal = e.PortalAt(30);
            e.Frames(25); Eq(0, Reservations, "live portal blocks outside");
            portal.state = Portal.State.Destroyed;
            e.Until(() => e.B.Stash == 1, "destroyed portal opens safe daytime path");
            Eq(13.5f, Placements.Single(), "landing biased home");
            e.M.director.IsNight = true;
            e.Frames(45);
            Eq(4, c.wallet.Balance, "night aborts mid-hand-off");
            Check(Returns.Single(), "retreat home at night");
        });

        Test("red moon, darkness, dusk, missing clock, enemy and missing layer fail closed", () =>
        {
            foreach (Action<Env> block in new Action<Env>[]
            {
                e => e.M.enemies.isRedMoon = true, e => e.M.enemies.isDarkness = true,
                e => e.M.director.currentTime = 17.5f, e => e.M.director = null,
                e => e.M.enemies = null, e => e.M.kingdom.isDaytime = false,
                e => Scanner.Enemies = (p, r) => p.x == 17f && r == 14f,
                e => LayerMask.Mask = 0
            })
            {
                var e = new Env(); e.Citizen(17); block(e); e.Frames(25);
                Eq(0, Reservations, "unsafe outside never sent");
            }
            {
                var e = new Env(); e.Citizen(17);
                Scanner.Enemies = (p, _) => p.x == 13.5f;
                e.Frames(1);
                Eq(0, Placements.Count, "unsafe landing not used");
                Eq(0, e.Active, "failed landing relinquishes the lease");
            }
            {
                var e = new Env(); var c = e.Citizen(2);
                Scanner.Enemies = (_, r) => r == 8f;
                e.Frames(25);
                Eq(0, c.wallet.Writes, "wall interior still checks local threat");
            }
            {
                var e = new Env(); var c = e.Citizen(17);
                e.Until(() => e.B.Stash == 1, "outside starts safe");
                Scanner.Enemies = (_, _) => true;
                e.Frames(60);
                Eq(4, c.wallet.Balance, "enemy aborts before next transfer");
                Check(Returns.Single(), "retreat from outside danger");
            }
        });

        Test("bank NotApplied refunds exactly once; Indeterminate never refunds or retries the target", () =>
        {
            foreach (var outcome in new[] { TaxBankDepositOutcome.NotApplied, TaxBankDepositOutcome.Indeterminate })
            {
                var e = new Env(); var c = e.Citizen(1);
                PatchEconomy_Banker.Outcome = outcome;
                e.Until(() => e.Active == 0 && Reservations > 0, "aborted trip returns");
                bool refunded = outcome == TaxBankDepositOutcome.NotApplied;
                Eq(refunded ? 2 : 1, c.wallet.Writes, "refund only for certain non-commit");
                Eq(refunded ? 5 : 4, c.wallet.Balance, "wallet balance");
                Eq(refunded ? 0 : 1, e.B.Stash, "bank balance");
                Eq(5, c.wallet.Balance + e.B.Stash, "total conserved in simulated outcome");
                Eq(1, PatchEconomy_Banker.Attempts, "settlement aborted");
                Eq(0, e.Visuals.Length, "no visual until commit confirmed");
                if (!refunded) Eq(1, KingdomEnhancedPlugin.Instance.LogSource.Warnings.Count, "unknown logged");
            }
        });

        Test("native capacity clamp cannot remove extra coins or silently prevent a refund", () =>
        {
            var e = new Env(); var overfull = e.Citizen(1, 8, 5);
            e.Frames(40);
            Eq(8, overfull.wallet.Balance, "over-capacity wallet untouched");
            Eq(0, overfull.wallet.Writes, "no clamped multi-coin debit");
            Eq(0, e.B.Stash, "no credit for an unsafe debit");

            e = new Env(); var shrinking = e.Citizen(1);
            e.Until(() => e.B.Stash == 1, "first coin");
            shrinking.wallet.TotalCapacity = 2;
            e.Frames(30);
            Eq(4, shrinking.wallet.Balance, "capacity change does not clamp an ongoing debit");
            Eq(1, e.B.Stash, "only the first confirmed coin reached the bank");
        });

        Test("wallet refused, unreadable or replaced must never be credited", () =>
        {
            for (int fault = 0; fault < 3; fault++)
            {
                var e = new Env(); var c = e.Citizen(1);
                Wallet original = c.wallet;
                switch (fault)
                {
                    case 0: original.RefuseWrite = true; break;
                    case 1: original.ThrowReadback = true; break;
                    case 2: original.AfterWrite = () => c.wallet = new Wallet(); break;
                }
                e.Until(() => e.Active == 0 && Reservations > 0, "wallet fault stopped");
                Eq(1, original.Writes, "no speculative rewrite");
                Eq(0, PatchEconomy_Banker.Attempts, "uncertain or refused wallet never credited");
                Eq(0, e.B.Stash, "no stray bank credit");
            }
            var applied = new Env(); var citizen = applied.Citizen(1);
            citizen.wallet.ThrowWrite = true;
            applied.Until(() => applied.B.Stash == 1, "confirmed wallet decrement despite setter throwing");
            Eq(4, citizen.wallet.Balance, "readback proves debit");
        });

        Test("paused flight follows on resume; switch, network, scope and world cleanup", () =>
        {
            var e = new Env(); var c = e.Citizen(1);
            e.Until(() => e.B.Stash == 1, "start flight");
            var fx = e.Visuals.Single();
            var before = fx.transform.position;
            Time.timeScale = 0f;
            e.Frames(5);
            Eq(1, e.B.Stash, "no paused debit");
            Eq(before.x, fx.transform.position.x, "flight frozen");
            Eq(before.y, fx.transform.position.y, "arc frozen");
            Time.timeScale = 1f;
            Actors[0].transform.position = new Vector3(0.5f, 0, 0);
            e.M.game.state = Game.State.Menu;
            e.Frames(5);
            Eq(before.x, fx.transform.position.x, "flight frozen outside Playing");
            Eq(1, e.B.Stash, "no menu debit");
            e.M.game.state = Game.State.Playing;
            e.Frames(1);
            Check(fx.transform.position.y > before.y, "arc moves on resume");
            Check(fx.transform.position.x > 0.87f, "flight follows the relocated bag");
            ModConfig.AutoTaxCollectionEnabled.Value = false;
            e.Frames(12);
            Eq(0, e.Active, "independent switch clears order");
            Check(Returns.Single(), "current world switch sends home");
            Check(!fx.activeInHierarchy, "switch clears in-flight visuals");
            Eq(4, c.wallet.Balance, "disabled switch does not debit");
            ModConfig.AutoTaxCollectionEnabled.Value = true;
            e.Citizen(1);
            e.Until(() => e.B.Stash == 2, "switch re-enables dispatch");
            NetworkBigBoss.IsOnline = true;
            e.Frames(40);
            Eq(0, e.Active, "online releases locally");
            Check(!Returns.Last(), "online never moves old actor");
            Eq(2, e.B.Stash, "online does not collect");

            e = new Env(); e.Citizen(1); GreekBankScope.IsActive = false;
            e.Frames(25); Eq(0, Reservations, "foreign world no dispatch");
            GreekBankScope.IsActive = true; e.Until(() => e.B.Stash == 1, "Greek world collects");
            e.M.game.currentLand++;
            e.M.world = new World();
            e.Frames(1);
            Check(!Returns.Single(), "world transition is local cleanup only");
            Check(e.Visuals.All(o => !o.activeInHierarchy), "old flights removed");
            Eq(1, e.B.Stash, "no stale-world settlement");

            e = new Env(); e.Citizen(1);
            e.Until(() => e.B.Stash == 1, "scene swap starts with a pending handoff");
            e.M.world.gameLayer.gameObject.scene = new Scene(2);
            e.Frames(1);
            Check(!Returns.Single(), "scene handle change is local cleanup even with unchanged pointers");
            Check(e.Visuals.All(o => !o.activeInHierarchy), "scene swap clears old flight");
            Check(Scanner.LastHeight >= 10f, "enemy scan vertical envelope covers overhead flyers");
        });

        Console.WriteLine($"Tax collection: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }
}
