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
            BiomeData.Current = null;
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
            Scanner.Calls = 0;
            Scanner.Enemies = (_, _) => false;
            PatchEconomy_Banker.Outcome = TaxBankDepositOutcome.Applied;
            PatchEconomy_Banker.Attempts = 0;
            KingdomEnhancedPlugin.Instance.LogSource.Warnings.Clear();
            KingdomEnhancedPlugin.Instance.LogSource.Infos.Clear();
        }

        public Character Citizen(float x, int coins = 5, int capacity = 5, int threshold = 1, bool hunter = true)
        {
            var go = new GameObject("citizen");
            go.transform.SetParent(M.world.gameLayer, false);
            go.transform.position = new Vector3(x, 0f, 0f);
            if (hunter) go.AddComponent<Archer>();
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
            .Where(o => o.name == "KEM_TaxCoinFlight" && o != null && o.GetComponent<SpriteRenderer>()?.sprite != null).ToArray();
    }

    static CitizenCandidate Candidate(long id, float x, float first)
        => new(id, x, 5, 5, 1, false, true, false, first);

    private static (DroppableCurrency Prefab, SpriteRenderer Renderer, RuntimeAnimatorController Controller)
        TaxCoinPrefab(string name, float scale)
    {
        var root = new GameObject(name);
        var renderer = root.AddComponent<SpriteRenderer>();
        renderer.sprite = new Sprite();
        renderer.color = new Color(scale / 2f, 0.5f, 0.4f, 1f);
        root.transform.localScale = new Vector3(scale, scale, scale);
        var animator = root.AddComponent<Animator>();
        animator.runtimeAnimatorController = new RuntimeAnimatorController();
        return (root.AddComponent<DroppableCurrency>(), renderer, animator.runtimeAnimatorController);
    }

    static int Main()
    {
        Test("75% first-coin threshold, native reserve and 30 coin trip cap", () =>
        {
            Eq(9, TriggerCoins(12, 1), "archer trigger");
            Eq(12, TriggerCoins(15, 1), "farmer trigger");
            Eq(3, TriggerCoins(3, 1), "small 3-cap trigger");
            Eq(4, TriggerCoins(5, 1), "round up");
            Eq(3, TriggerCoins(4, 1), "exact 75%");
            Eq(2, TriggerCoins(2, 1), "small wallet");
            Eq(12, TriggerCoins(12, 11), "trigger must exceed the native reserve");
            Eq(-1, TriggerCoins(12, 12), "knight shield reserve");
            Eq(-1, TriggerCoins(0, 1), "invalid capacity");
            Eq(-1, TriggerCoins(12, -1), "disabled reserve");
            Check(!IsWalletTaxableReady(8, 12, 1, false), "not ready below trigger");
            Check(IsWalletTaxableReady(9, 12, 1, false), "ready at trigger");
            Check(!IsWalletTaxableReady(13, 12, 1, false), "over capacity not ready");
            Check(!CanContinueCollection(8, 12, 1, false, 0, 0), "archer below trigger");
            Check(CanContinueCollection(9, 12, 1, false, 0, 0), "archer at trigger");
            Check(CanContinueCollection(12, 15, 1, false, 0, 0), "farmer at trigger");
            Check(!CanContinueCollection(2, 3, 1, false, 0, 0), "fisher below trigger");
            Check(CanContinueCollection(3, 3, 1, false, 0, 0), "fisher at trigger");
            Check(!CanContinueCollection(12, 12, 12, false, 0, 0), "knight shield reserve");
            Check(!CanContinueCollection(5, 5, -1, false, 0, 0), "disabled threshold");
            Check(!CanContinueCollection(5, 5, 1, true, 0, 0), "native paying");
            Check(!CanContinueCollection(1, 0, 0, false, 0, 0), "invalid capacity");
            Check(CanContinueCollection(2, 5, 1, false, 1, 29), "collect down to native reserve");
            Check(!CanContinueCollection(1, 5, 1, false, 1, 29), "stop at native reserve");
            Check(!CanContinueCollection(6, 5, 1, false, 1, 29), "never debit above capacity");
            Check(!CanContinueCollection(5, 5, 1, false, 1, 30), "trip cap");
            Eq(4, CoinsDue(5, 1), "due above threshold");
            Eq(0, CoinsDue(int.MinValue, 5), "invalid negative balance cannot overflow");
        });

        Test("oldest ready first, stable ties, spacing preference and fallback, exclusive chain", () =>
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
            var peasant = e.Citizen(1, hunter: false); peasant.gameObject.AddComponent<Peasant>();
            var fisher = e.Citizen(1, 3, 3, hunter: false); fisher.gameObject.AddComponent<Fisher>();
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
            fisher.wallet.SetCurrency(CurrencyType.Coins, 3);
            e.Frames(1);
            Eq(0, Reservations, "fisher coin event is ignored");
        });

        Test("seed once, then zero idle roster or enemy scans and immediate coin event dispatch", () =>
        {
            var e = new Env();
            var c = e.Citizen(1, 8, 12);
            e.Frames(1);
            Eq(1, e.M.kingdom.RosterEnumerations, "one entry seed");
            e.Frames(50);
            Eq(1, e.M.kingdom.RosterEnumerations, "no idle roster polling");
            Eq(0, Scanner.Calls, "no idle enemy scanning");
            c.wallet.SetCurrency(CurrencyType.Gems, 9);
            e.Frames(1);
            Eq(0, Reservations, "gems do not wake tax dispatch");
            Eq(0, c.wallet.PostfixCoinReads, "gem hook skips wallet reads");
            c.wallet.SetCurrency(CurrencyType.Coins, 9);
            Eq(1, c.wallet.PostfixCoinReads, "external coin hook reads the updated balance");
            Eq(1, e.M.kingdom.RosterEnumerations, "wallet event never walks the roster");
            e.Frames(1);
            Eq(1, Reservations, "next frame dispatches without waiting for retry");
            Eq(1, e.M.kingdom.RosterEnumerations, "dispatch only consumes ready citizens");
        });

        Test("seed waits for roster readiness and still happens only once", () =>
        {
            var e = new Env();
            e.Citizen(1, 9, 12);
            var roster = e.M.kingdom._characters;
            e.M.kingdom._characters = null;
            e.Frames(40);
            Eq(0, e.M.kingdom.RosterEnumerations, "missing roster is not seeded");
            Eq(0, KingdomEnhancedPlugin.Instance.LogSource.Infos.Count, "no premature seed log");
            e.M.kingdom._characters = roster;
            e.Frames(1);
            Eq(1, e.M.kingdom.RosterEnumerations, "first available frame seeds");
            Eq(1, Reservations, "seed includes a partially full eligible wallet");
            e.Frames(50);
            Eq(1, e.M.kingdom.RosterEnumerations, "no refresh");
        });

        Test("wallet events keep queue order and evict dropped balances without component reads", () =>
        {
            var e = new Env();
            var removed = e.Citizen(1, 8, 12);
            var older = e.Citizen(2, 8, 12);
            var newer = e.Citizen(3, 8, 12);
            Scanner.Enemies = (_, _) => true;
            e.Frames(1);
            removed.wallet.SetCurrency(CurrencyType.Coins, 9);
            older.wallet.SetCurrency(CurrencyType.Coins, 9);
            e.Frames(1);
            newer.wallet.SetCurrency(CurrencyType.Coins, 9);
            e.Frames(1);
            int olderReads = older.gameObject.ComponentReads, removedReads = removed.gameObject.ComponentReads;
            older.wallet.SetCurrency(CurrencyType.Coins, 10);
            removed.wallet.SetCurrency(CurrencyType.Coins, 1);
            Eq(olderReads, older.gameObject.ComponentReads, "already queued wallet needs no component lookup");
            Eq(removedReads, removed.gameObject.ComponentReads, "below-trigger event evicts in O(1)");
            Scanner.Enemies = (_, _) => false;
            e.Frames(1);
            Check(KingdomEnhancedPlugin.Instance.LogSource.Infos.Any(s => s.Contains("first dispatch slot=0 targetX=2.0")),
                "repeated wallet event preserves first-ready order");
            Eq(removedReads, removed.gameObject.ComponentReads, "removed citizen not rechecked on dispatch");
            Eq(2, Reservations, "only the two remaining candidates dispatched");
            Eq(1, e.M.kingdom.RosterEnumerations, "queue changes never reseed");
        });

        Test("nighttime coin event stays queued for dawn; farmer with residual Peasant is taxable", () =>
        {
            var e = new Env();
            var hunter = e.Citizen(17, 8, 12);
            var farmer = e.Citizen(2, 12, 15, hunter: false);
            farmer.gameObject.AddComponent<Peasant>();
            farmer.gameObject.AddComponent<Farmer>();
            e.M.director.IsNight = true;
            e.Frames(1);
            hunter.wallet.SetCurrency(CurrencyType.Coins, 9);
            e.Frames(90);
            Eq(1, Reservations, "only the farmer can be visited at night");
            Eq(11, e.B.Stash, "farmer collected at 75% and keeps native reserve");
            Eq(9, hunter.wallet.Balance, "unsafe hunter untouched");
            e.M.director.IsNight = false;
            e.Until(() => hunter.wallet.Balance == 1, "dawn retry dispatches without another coin event");
            Eq(1, e.M.kingdom.RosterEnumerations, "dawn retries the queue only");
        });

        Test("paid heavy shield career is excluded from tax seed and wallet events", () =>
        {
            var e = new Env();
            var shield = e.Citizen(1, coins: 8, capacity: 9);
            var hunter = e.Citizen(2);
            HeavyShieldIdentity.CareerRoot = shield.gameObject;
            try
            {
                e.Frames(1);
                shield.wallet.SetCurrency(CurrencyType.Coins, 9);
                e.Until(() => hunter.wallet.Balance == 1, "ordinary archer remains taxable");
                e.Frames(90);
                Eq(1, Reservations, "only ordinary archer was visited");
                Eq(9, shield.wallet.Balance, "shield wallet untouched");
            }
            finally { HeavyShieldIdentity.CareerRoot = null; }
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
            Check(fx.GetComponent<SpriteRenderer>().sharedMaterial != null, "coin material resolved");
            e.Frames(40);
            Eq(1, Reservations, "no duplicate hunter dispatch");
            Eq(1, c.wallet.Balance, "retain native threshold");
            Eq(4, e.B.Stash, "exactly four stash credits");
            Eq(4, c.wallet.Writes, "exactly four wallet writes");
            Check(c.wallet.currencyPickupSound.Coins.Calls > 0, "native coin pickup sound is the fallback");
            Eq(0, e.Active, "lease returned");
            Check(Returns.Single(), "returned home");
            Check(KingdomEnhancedPlugin.Instance.LogSource.Infos.SequenceEqual(new[]
            {
                "[TaxCollection] seeded ready=1",
                "[TaxCollection] first dispatch slot=0 targetX=1.0 coins=5/5",
                "[TaxCollection] first coin credited slot=0 trip=1",
                "[TaxCollection] trip complete slot=0 coins=4 targets=1"
            }), "only the four expected diagnostics");
        });

        Test("runtime dispatch spreads occupied slots; max three concurrent", () =>
        {
            var e = new Env();
            foreach (float x in new[] { 1f, 2f, 3f, 20f, -20f }) e.Citizen(x, 30, 30, 1);
            e.Frames(1);
            Eq(3, e.Active, "maximum three");
            Check(Placements.Contains(16.5f) && Placements.Contains(-16.5f), "take both distant routes");
        });

        Test("a freed tax slot wakes the next waiting target before the retry clock", () =>
        {
            var e = new Env();
            var first = e.Citizen(1, 2, 2);
            e.Citizen(20, 30, 30);
            e.Citizen(-20, 30, 30);
            e.Citizen(9, 30, 30); // Outside the first collector's chain radius.
            e.Frames(1);
            float retryAt = Time.time + RetryIntervalSeconds;
            Eq(3, e.Active, "initially at capacity");
            e.Until(() => Reservations == 4, "slot release wakes waiting citizen");
            Check(Time.time < retryAt, "slot wake does not wait a second");
            Eq(1, first.wallet.Balance, "first target paid down to native reserve");
            Eq(3, e.Active, "released slot refilled without exceeding cap");
            Eq(1, e.M.kingdom.RosterEnumerations, "slot refill does not poll the roster");
        });

        Test("ready retry drops dead, inactive, off-layer and replaced wallets", () =>
        {
            var e = new Env();
            Scanner.Enemies = (_, _) => true;
            var dead = e.Citizen(1);
            var inactive = e.Citizen(2);
            var offLayer = e.Citizen(3);
            var replaced = e.Citizen(4);
            e.Frames(1);
            dead._damageable.isDead = true;
            inactive.gameObject.SetActive(false);
            offLayer.transform.SetParent(new GameObject("new layer").transform, false);
            var original = replaced.wallet;
            replaced.wallet = new Wallet { gameObject = replaced.gameObject };
            Scanner.Enemies = (_, _) => false;
            e.Frames(25);
            Eq(0, Reservations, "queued stale identities never dispatch");
            int scans = Scanner.Calls;
            e.Frames(50);
            Eq(scans, Scanner.Calls, "no retry scans once the stale queue drains");
            original.SetCurrency(CurrencyType.Coins, 5);
            e.Frames(1);
            Eq(0, Reservations, "old wallet event cannot re-enqueue its former owner");
            replaced.wallet.SetCurrency(CurrencyType.Coins, 4);
            e.Frames(1);
            Eq(1, Reservations, "new wallet event can enqueue its actual owner");
            Eq(1, e.M.kingdom.RosterEnumerations, "retirement never reseeds");
        });

        Test("chain without instant placement; a 28-coin trip only takes two more", () =>
        {
            var e = new Env();
            var first = e.Citizen(1, 29, 29, 1);
            var second = e.Citizen(4, 3);
            e.Until(() => first.wallet.Balance == 1, "28 collected");
            second.wallet.SetCurrency(CurrencyType.Coins, 5);
            e.Frames(1, CoinTransferIntervalSeconds + 0.05f); // Finish the current target and chain before the dispatch pass.
            e.Until(() => e.B.Stash == 30, "chain collected two");
            Eq(3, second.wallet.Balance, "rest of next target untouched");
            Eq(1, Reservations, "same assistant handles both targets");
            Eq(0, Placements.Count, "chain runs rather than teleports");
            e.Frames(60);
            Eq(30, e.B.Stash, "trip never takes coin 31");
            Check(Returns.Single(), "full trip goes home");
            Eq(1, e.M.kingdom.RosterEnumerations, "chain does not enumerate the roster");
            Check(KingdomEnhancedPlugin.Instance.LogSource.Infos.Contains(
                "[TaxCollection] trip complete slot=0 coins=30 targets=2"), "chain logs both paid targets");
        });

        Test("arrival revalidates first coin and 8-second approach timeout", () =>
        {
            var e = new Env(); var c = e.Citizen(7, 9, 12);
            e.Frames(5); Eq(1, e.Active, "approaching");
            c.wallet.SetCurrency(CurrencyType.Coins, 8);
            e.Frames(65);
            Eq(1, c.wallet.Writes, "below-trigger wallet at arrival is not charged");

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

        Test("bank NotApplied refunds exactly once; Indeterminate never refunds or immediately retries", () =>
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
                e.Frames(12);
                Eq(1, Reservations, "still-eligible wallet did not immediately redispatch");
                Eq(1, PatchEconomy_Banker.Attempts, "no repeat settlement during retry backoff");
                if (!refunded) Eq(1, KingdomEnhancedPlugin.Instance.LogSource.Warnings.Count, "unknown logged");
            }
        });

        Test("self debit and refund do not churn the queue or retry immediately", () =>
        {
            var e = new Env(); var c = e.Citizen(1, 4);
            PatchEconomy_Banker.Outcome = TaxBankDepositOutcome.NotApplied;
            e.Until(() => PatchEconomy_Banker.Attempts == 1, "at-trigger target attempted");
            Eq(4, c.wallet.Balance, "refund restores exact trigger balance");
            Eq(2, c.wallet.Writes, "one debit and one refund");
            Eq(0, c.wallet.PostfixCoinReads, "self debit and refund skip all wallet event reads");
            e.Frames(12);
            Eq(0, e.Active, "failed collection slot released");
            Eq(1, Reservations, "refund did not trigger a new dispatch");
            Eq(1, PatchEconomy_Banker.Attempts, "no immediate repeat transaction");
            Check(KingdomEnhancedPlugin.Instance.LogSource.Infos.All(s => !s.Contains("trip complete")),
                "no completed-trip log on an empty return");
            e.Until(() => Reservations == 2, "refunded target remains queued for timed retry");
            Eq(1, e.M.kingdom.RosterEnumerations, "refund still never polls the roster");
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
            int reads = c.gameObject.ComponentReads;
            c.wallet.SetCurrency(CurrencyType.Coins, 5);
            Eq(reads, c.gameObject.ComponentReads, "disabled wallet events take fast path");
            ModConfig.AutoTaxCollectionEnabled.Value = true;
            e.Until(() => e.B.Stash == 2, "switch re-enables dispatch");
            Eq(2, e.M.kingdom.RosterEnumerations, "enabling seeds again");
            var infos = KingdomEnhancedPlugin.Instance.LogSource.Infos;
            Eq(1, infos.Count(s => s.Contains("first dispatch")), "same-world toggle does not repeat first dispatch");
            Eq(1, infos.Count(s => s.Contains("first coin credited")), "same-world toggle does not repeat first credit");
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

        Test("Indeterminate bank fault halts further debits across full retry horizon", () =>
        {
            var e = new Env();
            var c1 = e.Citizen(1, 12, 12);
            var c2 = e.Citizen(3, 12, 12);
            PatchEconomy_Banker.Outcome = TaxBankDepositOutcome.Indeterminate;
            e.Until(() => PatchEconomy_Banker.Attempts == 1 && e.Active == 0, "first indeterminate aborts");
            e.Frames(140); // 7 seconds — far beyond RetryIntervalSeconds
            Eq(1, PatchEconomy_Banker.Attempts, "indeterminate bank freezes further tax debits");
            Eq(11, c1.wallet.Balance, "no repeated debit on target 1");
            Eq(12, c2.wallet.Balance, "second target untouched after bank fault");
            // Recovering via toggle reset clears the bank fault.
            PatchEconomy_Banker.Outcome = TaxBankDepositOutcome.Applied;
            ModConfig.AutoTaxCollectionEnabled.Value = false;
            e.Frames(1);
            ModConfig.AutoTaxCollectionEnabled.Value = true;
            e.Until(() => c2.wallet.Balance == 1, "toggle reset resumes collection after fault");
        });

        Test("enemy near collector start prevents dispatch churn", () =>
        {
            var e = new Env();
            var c = e.Citizen(6, 12, 12);
            // Collector starts at x=0; enemy at x=-5 threatens x=0 (radius 8) but not target x=6 (dist 11 > 8).
            Scanner.Enemies = (p, r) => MathF.Abs(p.x - (-5f)) <= r;
            e.Frames(140); // 7 seconds
            Eq(0, e.Active, "unsafe start never keeps an active order");
            Check(Reservations <= 10, "no 60x per-frame dispatch churn when collector start is unsafe");
            Eq(12, c.wallet.Balance, "target untouched while collector start is unsafe");
        });

        Test("transient boarding cancel retains queued citizen for collection", () =>
        {
            var e = new Env();
            var c = e.Citizen(17, 12, 12);
            e.M.director.IsNight = true;
            e.Frames(1); // seeds hunter at night (outside unsafe -> stays queued)
            var boat = c.gameObject.AddComponent<Embarkee>();
            boat.IsTargetingEmbarkable = true;
            e.Frames(25); // retry tick sees transient boarding state; must NOT drop from ReadyCitizens
            boat.IsTargetingEmbarkable = false;
            e.M.director.IsNight = false;
            e.Until(() => c.wallet.Balance == 1 && e.B.Stash == 11, "cancelled boarding citizen collected without new wallet event");
            Eq(1, e.M.kingdom.RosterEnumerations, "still zero roster polling");
        });

        Test("tax flights inherit Greek and Egyptian prefab swaps and Shogun and Dead Lands animator swaps", () =>
        {
            foreach (string world in new[] { "Greece", "Egypt", "Shogun", "Dead Lands" })
            {
                var e = new Env();
                e.Citizen(1);
                var baseCoin = TaxCoinPrefab("Coin", 1f);
                var worldCoin = TaxCoinPrefab(world, 1.25f);
                e.M.currency = new CurrencyManager { Config = new CurrencyConfig { Prefab = baseCoin.Prefab } };
                BiomeData.Current = new BiomeData();
                bool prefabSwap = world is "Greece" or "Egypt";
                if (prefabSwap)
                    BiomeData.Current.swapData.prefabSwapPool.Add(new(baseCoin.Prefab.gameObject, worldCoin.Prefab.gameObject));
                else
                    BiomeData.Current.swapData.animatorSwapPool.Add(new(baseCoin.Controller, worldCoin.Controller));
                e.Until(() => e.B.Stash == 1, world + " first transfer");

                GameObject flight = e.Visuals.Single();
                SpriteRenderer authored = prefabSwap ? worldCoin.Renderer : baseCoin.Renderer;
                SpriteRenderer actual = flight.GetComponent<SpriteRenderer>();
                Check(ReferenceEquals(actual.sharedMaterial, authored.sharedMaterial), world + " authored material");
                Check(ReferenceEquals(actual.sprite, authored.sprite), world + " authored sprite");
                Eq(authored.color, actual.color, world + " authored tint");
                Eq(authored.transform.localScale.x, flight.transform.localScale.x, world + " authored scale");
                Check(ReferenceEquals(flight.GetComponent<Animator>().runtimeAnimatorController, worldCoin.Controller),
                    world + " authored animation");
            }
        });

        Test("native tax coins start out of phase and both animation and flight freeze on pause", () =>
        {
            var e = new Env();
            e.Citizen(1);
            var coin = TaxCoinPrefab("Coin", 1f);
            e.M.currency = new CurrencyManager { Config = new CurrencyConfig { Prefab = coin.Prefab } };
            e.Until(() => e.B.Stash == 2, "two transfers");
            var flights = e.Visuals.Where(f => f.activeSelf).ToArray();
            Eq(2, flights.Length, "two concurrent tax flights");
            var animators = flights.Select(f => f.GetComponent<Animator>()).ToArray();
            Check(animators.All(a => a.StateHash == Animator.StringToHash("coin_spin") && a.Phase >= 0f && a.Phase < 1f),
                "active nodes immediately start the spin state");
            Check(animators[0].Phase != animators[1].Phase, "distinct phases");
            Eq(1, e.M.currency.Reads, "same environment reuses the template");

            var phase = animators[0].Phase;
            var position = flights[0].transform.position;
            Time.timeScale = 0f;
            animators[0].AdvanceFrame(0.1f);
            e.Frames(1);
            Eq(phase, animators[0].Phase, "scaled Animator stays on the paused phase");
            Eq(position.x, flights[0].transform.position.x, "trajectory stays on the paused frame");
            Time.timeScale = 1f;
            animators[0].AdvanceFrame(0.1f);
            Check(phase != animators[0].Phase, "spin resumes on the next frame");
        });

        Test("tax flights refresh on scene and world changes and degrade safely without the native prefab", () =>
        {
            var e = new Env();
            e.Citizen(1);
            var coin = TaxCoinPrefab("Coin", 1f);
            var replacement = TaxCoinPrefab("Coin_greece", 1.25f);
            e.M.currency = new CurrencyManager { Config = new CurrencyConfig { Prefab = coin.Prefab } };
            e.Until(() => e.B.Stash == 1, "first scene transfer");
            GameObject oldFlight = e.Visuals.Single();

            e.M.currency.Config.Prefab = replacement.Prefab;
            e.M.world.gameLayer.gameObject.scene = new Scene(23);
            e.Until(() => e.B.Stash == 2, "reloaded scene transfer");
            Check(oldFlight == null, "old scene flight destroyed");
            Check(ReferenceEquals(e.Visuals.Single().GetComponent<SpriteRenderer>().sprite, replacement.Renderer.sprite),
                "reloaded scene resolves its new sprite");

            e.M.world = new World();
            var citizen = e.Citizen(1);
            e.M.currency.Config.Prefab = null;
            e.Until(() => e.B.Stash == 3, "new world transfer without original coin assets");
            GameObject flight = e.Visuals.Single();
            var renderer = flight.GetComponent<SpriteRenderer>();
            Eq(new Rect(0f, 0f, 10f, 10f), renderer.sprite.Region, "fallback disk dimensions");
            Eq(new Vector2(0.5f, 0f), renderer.sprite.NormalizedPivot, "bottom-centered fallback");
            Check(ReferenceEquals(renderer.sharedMaterial, Actors[0].GetComponent<SpriteRenderer>().sharedMaterial),
                "host material survives fallback");
            Check(!flight.GetComponent<Animator>().enabled, "no controller leaves fallback sprite stable");
            Eq(4, citizen.wallet.Balance, "one real coin still reaches the bank");
        });

        Console.WriteLine($"Tax collection: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }
}
