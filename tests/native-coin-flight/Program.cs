using System;
using System.Linq;
using KingdomEnhancedMod;
using UnityEngine;
using Object = UnityEngine.Object;

static class Program
{
    private const string CourierName = "KEM_CoinCourierCoin";
    private const string MailboxName = "KEM_FarmMailboxCoin";
    private const string TaxName = "KEM_TaxCoinFlight";

    private static int Main()
    {
        Action[] tests =
        {
            PrefabWorlds,
            AnimatorAndSpriteInheritance,
            PrefabChildScale,
            LaunchAnimationAndPause,
            RecycleOldestCourierCoin,
            CacheRefresh,
            MailboxWaitsForRecall,
            SharedFallbackAcrossConsumers,
            FallbackRecoversOnSameWorld,
            ArcSampling
        };
        int failed = 0;
        foreach (Action test in tests)
        {
            Reset();
            try { test(); Console.WriteLine("PASS " + test.Method.Name); }
            catch (Exception e) { failed++; Console.WriteLine("FAIL " + test.Method.Name + " — " + e.Message); }
        }
        Reset();
        Console.WriteLine($"Native coin flight: {tests.Length - failed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Reset()
    {
        CoinCourierCoinFlight.Clear();
        FarmMailboxVisuals.Clear();
        PatchEconomy_TaxCollection.Uninstall();
        GameObject.Created.Clear();
        Managers.Inst = new Managers();
        BiomeData.Current = null;
        Time.time = 0f;
        Time.timeScale = 1f;
    }

    private static void PrefabWorlds()
    {
        var classic = new CoinAsset("Coin", 1f);
        InstallCoin(classic);
        CheckAppearance(Courier(), classic);

        foreach (string name in new[] { "Coin_greece", "Coin_egypt", "Coin_norselands" })
        {
            var worldCoin = new CoinAsset(name, 1.25f);
            var biome = new BiomeData();
            if (name == "Coin_greece")
                biome.swapData.PrefabLookup = original => original == classic.Root ? worldCoin.Root : original;
            else
            {
                biome.swapData.PrefabLookup = _ => throw new InvalidOperationException("lookup dictionary not initialized");
                biome.swapData.prefabSwapPool.Add(new(classic.Root, worldCoin.Root));
            }
            Check(biome.swapData.animatorSwapPool.Count == 0, name + " fixture uses a prefab-only swap");
            BiomeData.Current = biome;
            CheckAppearance(Courier(), worldCoin);
        }
    }

    private static void AnimatorAndSpriteInheritance()
    {
        var classic = new CoinAsset("Coin", 1f);
        InstallCoin(classic);
        foreach (string name in new[] { "Coin_bamboo", "Coin_deadlands" })
        {
            var worldCoin = new CoinAsset(name, 1.2f);
            var parent = new BiomeData();
            parent.swapData.prefabSwapPool.Add(new(classic.Root, worldCoin.Root));
            var inheritedSpin = new RuntimeAnimatorController();
            parent.swapData.animatorSwapPool.Add(new(worldCoin.Animator.runtimeAnimatorController, inheritedSpin));
            parent.swapData.spriteSwapPool.Add(new(worldCoin.Renderer.sprite, new Sprite()));
            var child = new BiomeData { baseData = parent };
            var overrideSprite = new Sprite();
            child.swapData.spriteSwapPool.Add(new(worldCoin.Renderer.sprite, overrideSprite));
            BiomeData.Current = child;

            GameObject flight = Courier();
            CheckAppearance(flight, worldCoin, inheritedSpin, overrideSprite);
        }

        // A cyclic inheritance chain must reach the same bounded fallback as an empty chain.
        var cycle = new BiomeData();
        cycle.baseData = cycle;
        BiomeData.Current = cycle;
        CheckAppearance(Courier(), classic);
    }

    private static void PrefabChildScale()
    {
        var coin = new CoinAsset("Coin", 2f, nested: true);
        Transform middle = coin.Renderer.transform.parent;
        middle.localScale = new Vector3(3f, 4f, -2f);
        coin.Renderer.transform.localScale = new Vector3(0.5f, float.NaN, 0f);
        InstallCoin(coin);
        GameObject flight = Courier();
        CheckAppearance(flight, coin, scale: new Vector3(3f, 8f, 2f));
    }

    private static void LaunchAnimationAndPause()
    {
        var asset = new CoinAsset("Coin", 1f);
        InstallCoin(asset);
        var flights = Enumerable.Range(0, 5).Select(_ => Courier()).ToArray();
        var phases = flights.Select(f => f.GetComponent<Animator>().Phase).ToArray();
        Check(phases.All(p => p >= 0f && p < 1f) && phases.Distinct().Count() == flights.Length, "launch phases distinct and normalized");
        Check(flights.All(f => f.Events.TakeLast(3).SequenceEqual(new[] { "activate", "play", "update(0)" })),
            "activation precedes Play and immediate zero-delta evaluation");
        var animator = flights[0].GetComponent<Animator>();
        Check(animator.StateHash == Animator.StringToHash("coin_spin") && animator.Layer == 0, "spin instead of fill, on layer zero");
        Check(animator.updateMode == AnimatorUpdateMode.Normal && animator.cullingMode == AnimatorCullingMode.AlwaysAnimate,
            "Animator is scaled and ignores visibility culling");
        Check(flights.All(f => f.GetComponent<DroppableCurrency>() == null), "visual nodes have no native currency behaviour");
        Check(Managers.Inst.currency.Reads == 1, "rapid launches reuse the template");

        Time.timeScale = 0f;
        Vector3 before = flights[0].transform.position;
        animator.AdvanceFrame(0.1f);
        CoinCourierCoinFlight.Tick(0f);
        Check(animator.Phase == phases[0] && flights[0].transform.position.Equals(before), "scaled time freezes spin and trajectory");
        Time.timeScale = 1f;
        animator.AdvanceFrame(0.1f);
        CoinCourierCoinFlight.Tick(CoinCourierTiming.CoinFlightSeconds / 2f);
        Check(animator.Phase != phases[0], "spin resumes");
        CheckPosition(flights[0].transform.position, 1f, 0.38f, 3f, "courier arc midpoint preserves origin depth");
    }

    private static void RecycleOldestCourierCoin()
    {
        var first = new CoinAsset("Coin", 1f);
        InstallCoin(first);
        var pool = Enumerable.Range(0, CoinCourierTiming.CoinFlightCapacity).Select(_ => Courier()).ToArray();
        float phase = pool[0].GetComponent<Animator>().Phase;
        var second = new CoinAsset("Coin_greece", 1.4f);
        Managers.Inst.currency.Config.Prefab = second.Prefab;
        BiomeData.Current = new BiomeData();

        CoinCourierCoinFlight.Begin(new Vector3(8f, 3f, 4f), Vector3.one, 12, 34);
        Check(Flights(CourierName).Length == pool.Length && CoinCourierCoinFlight.ActiveCount == pool.Length, "pool remains bounded");
        CheckAppearance(pool[0], second);
        CheckAppearance(pool[1], first);
        Check(pool[0].Events.TakeLast(4).SequenceEqual(new[] { "deactivate", "activate", "play", "update(0)" }),
            "oldest slot is hidden while rebinding and spins immediately");
        Check(pool[0].GetComponent<Animator>().Phase != phase, "reused slot gets a fresh phase");
        CheckPosition(pool[0].transform.position, 8f, 3f, 4f, "reused slot activates at new origin");
        var renderer = pool[0].GetComponent<SpriteRenderer>();
        Check(renderer.sortingLayerID == 12 && renderer.sortingOrder == 34, "sorting is rebound");
        CoinCourierCoinFlight.Begin(Vector3.one, Vector3.one);
        CheckAppearance(pool[1], second);

        CoinCourierCoinFlight.Clear();
        Check(pool.All(f => f.Destroyed && !f.activeSelf) && CoinCourierCoinFlight.ActiveCount == 0, "clear destroys the whole pool");
        int reads = Managers.Inst.currency.Reads;
        CheckAppearance(Courier(), second);
        Check(Managers.Inst.currency.Reads == reads + 1, "clear invalidates the shared template");
    }

    private static void CacheRefresh()
    {
        var first = new CoinAsset("Coin", 1f);
        InstallCoin(first);
        CheckAppearance(Courier(), first);
        CheckAppearance(Courier(), first);
        Check(Managers.Inst.currency.Reads == 1, "unchanged world performs one prefab lookup");

        var transitions = new (string Name, Action Change)[]
        {
            ("biome", () => BiomeData.Current = new BiomeData()),
            ("world", () => Managers.Inst.world = new World { gameLayer = Managers.Inst.world.gameLayer }),
            ("layer", () => Managers.Inst.world.gameLayer = new GameObject("new layer").transform),
            ("scene", () => Managers.Inst.world.gameLayer.gameObject.scene = new Scene(4)),
            ("sprite destroyed", () => Object.Destroy(first.Renderer.sprite)),
            ("material destroyed", () => Object.Destroy(first.Renderer.sharedMaterial)),
            ("controller destroyed", () => Object.Destroy(first.Animator.runtimeAnimatorController))
        };
        foreach (var (name, change) in transitions)
        {
            var next = new CoinAsset(name, 1.1f);
            int reads = Managers.Inst.currency.Reads;
            change();
            Managers.Inst.currency.Config.Prefab = next.Prefab;
            CheckAppearance(Courier(), next);
            Check(Managers.Inst.currency.Reads == reads + 1, name + " forces a fresh lookup");
            first = next;
        }
        var replacement = new CoinAsset("new manager", 1.4f);
        InstallCoin(replacement);
        CheckAppearance(Courier(), replacement);
        Check(Managers.Inst.currency.Reads == 1, "currency manager identity participates in the stamp");
    }

    private static void MailboxWaitsForRecall()
    {
        var classic = new CoinAsset("Coin", 1f);
        InstallCoin(classic);
        var mailbox = Mailbox();
        FarmMailboxVisuals.ShowDeposit(Managers.Inst.world.gameLayer, mailbox, new Vector3(2f, 1f, 9f),
            new Vector3(4f, 1f, 3f), 2);
        GameObject[] flights = Flights(MailboxName);
        Check(flights.Length == 2 && flights.All(f => !f.activeSelf && !f.GetComponent<SpriteRenderer>().enabled),
            "queued slots are fully hidden");
        FarmMailboxVisuals.Tick(FarmMailboxPolicy.RecallDurationSeconds - 0.01f);
        FarmMailboxVisuals.Tick(0f);
        FarmMailboxVisuals.Tick(-5f);
        FarmMailboxVisuals.Tick(float.NaN);
        Check(Managers.Inst.currency.Reads == 0 && flights.All(f => !f.activeSelf), "delay and invalid delta keep the queue frozen");

        var next = new CoinAsset("new world", 1.25f);
        InstallCoin(next);
        FarmMailboxVisuals.Tick(0.011f);
        Check(flights[0].activeSelf && !flights[1].activeSelf, "only the first slot crosses zero age");
        CheckAppearance(flights[0], next);
        Check(flights[0].Events.TakeLast(3).SequenceEqual(new[] { "activate", "play", "update(0)" }), "first visible frame plays spin");
        Check(flights[0].GetComponent<SpriteRenderer>().sortingOrder == mailbox.sortingOrder + 2, "mailbox sorting offset");
        Vector3 before = flights[0].transform.position;
        FarmMailboxVisuals.Tick(0f);
        Check(flights[0].transform.position.Equals(before), "zero delta freezes an active mailbox flight");

        FarmMailboxVisuals.Tick(0.04f);
        CheckAppearance(flights[1], next);
        Check(flights[0].GetComponent<Animator>().Phase != flights[1].GetComponent<Animator>().Phase, "staggered launches use different phases");
        FarmMailboxVisuals.Tick(0.35f);
        Check(flights.All(f => !f.activeSelf && !f.GetComponent<SpriteRenderer>().enabled), "finished slots are hidden");
        FarmMailboxVisuals.Clear();
        Check(flights.All(f => f.Destroyed), "mailbox clear destroys pooled nodes");
        CheckAppearance(Courier(), next);
        Check(Managers.Inst.currency.Reads == 2, "mailbox clear invalidates the shared template");
    }

    private static void SharedFallbackAcrossConsumers()
    {
        GameObject taxFlight = StartTaxFlight(out Material taxHost);
        var mailbox = Mailbox();
        FarmMailboxVisuals.ShowDeposit(Managers.Inst.world.gameLayer, mailbox, Vector3.one, Vector3.one, 1);
        FarmMailboxVisuals.Tick(FarmMailboxPolicy.RecallDurationSeconds);
        GameObject mailboxFlight = Flights(MailboxName).Single();
        Managers.Inst.currency = new CurrencyManager { Config = new CurrencyConfig() };
        var courierHost = new Material(null);
        GameObject courierFlight = Courier(courierHost);

        Sprite fallback = taxFlight.GetComponent<SpriteRenderer>().sprite;
        Check(fallback != null && fallback.Region == new Rect(0f, 0f, 10f, 10f)
            && fallback.PixelsPerUnit == 32f && fallback.NormalizedPivot == new Vector2(0.5f, 0f),
            "single fallback uses native pixel density and bottom pivot");
        foreach (var (flight, host) in new[] { (taxFlight, taxHost), (mailboxFlight, mailbox.sharedMaterial), (courierFlight, courierHost) })
        {
            var renderer = flight.GetComponent<SpriteRenderer>();
            Check(flight.activeSelf && renderer.enabled && !flight.GetComponent<Animator>().enabled, "fallback remains visible without animation");
            Check(ReferenceEquals(renderer.sprite, fallback) && ReferenceEquals(renderer.sharedMaterial, host),
                "all consumers share the disk and keep their own host material");
        }
        Check(Courier().GetComponent<SpriteRenderer>().sharedMaterial != null, "no host material preserves the renderer default");
        PatchEconomy_TaxCollection.Uninstall();
        Check(taxFlight.Destroyed, "tax clear removes the visual");
    }

    private static void FallbackRecoversOnSameWorld()
    {
        Managers.Inst.currency = new CurrencyManager { Config = new CurrencyConfig() };
        var old = Courier();
        var asset = new CoinAsset("Coin", 1f);
        Managers.Inst.currency.Config.Prefab = asset.Prefab;
        CheckAppearance(Courier(), asset);

        asset.Animator.runtimeAnimatorController = null;
        NativeCoinFlightVisual.ClearTemplateCache();
        var hostMaterial = new Material(null);
        var fallback = Courier(hostMaterial);
        Check(!fallback.GetComponent<Animator>().enabled
            && ReferenceEquals(fallback.GetComponent<SpriteRenderer>().sprite, old.GetComponent<SpriteRenderer>().sprite)
            && ReferenceEquals(fallback.GetComponent<SpriteRenderer>().sharedMaterial, hostMaterial),
            "missing native controller shares the disk and uses the host material");
        asset.Animator.runtimeAnimatorController = new RuntimeAnimatorController();
        CheckAppearance(Courier(), asset);
    }

    private static void ArcSampling()
    {
        var from = new Vector3(0f, 1f, 2f);
        var to = new Vector3(4f, 3f, 6f);
        Check(NativeCoinFlightVisual.TrySampleArc(from, to, 0.5f, 0.42f, out Vector3 point), "arc can be sampled");
        CheckPosition(point, 2f, 2.42f, 4f, "midpoint combines linear XYZ and the full arc height");
        Check(NativeCoinFlightVisual.TrySampleArc(from, to, -1f, 0.42f, out point) && point.Equals(from), "clamp at origin");
        Check(NativeCoinFlightVisual.TrySampleArc(from, to, 2f, 0.42f, out point) && point.Equals(to), "clamp at destination");
        Check(!NativeCoinFlightVisual.TrySampleArc(from, to, float.NaN, 0.42f, out _), "non-finite time is rejected");
        uint sequence = 0;
        float[] phases = new float[16];
        for (int i = 0; i < phases.Length; i++) phases[i] = NativeCoinFlightVisual.NextPhase(ref sequence);
        Check(phases[0] == 0f && MathF.Abs(phases[1] - 0.61803399f) < 0.000001f
            && phases.All(p => p >= 0f && p < 1f) && phases.Distinct().Count() == phases.Length,
            "golden-ratio sequence deterministically spreads the phases");
    }

    private static void CheckAppearance(GameObject flight, CoinAsset coin, RuntimeAnimatorController controller = null,
        Sprite sprite = null, Vector3? scale = null)
    {
        var renderer = flight.GetComponent<SpriteRenderer>();
        Check(flight.activeSelf && renderer.enabled, "flight is visible");
        Check(ReferenceEquals(renderer.sharedMaterial, coin.Renderer.sharedMaterial)
            && renderer.color == coin.Renderer.color && ReferenceEquals(renderer.sprite, sprite ?? coin.Renderer.sprite), "authored renderer appearance");
        Check(flight.transform.localScale.Equals(scale ?? coin.Root.transform.localScale), "authored coin scale");
        Check(ReferenceEquals(flight.GetComponent<Animator>().runtimeAnimatorController,
            controller ?? coin.Animator.runtimeAnimatorController), "authored controller");
    }

    private static void InstallCoin(CoinAsset asset)
        => Managers.Inst.currency = new CurrencyManager { Config = new CurrencyConfig { Prefab = asset.Prefab } };

    private static SpriteRenderer Mailbox()
    {
        var renderer = new GameObject("mailbox").AddComponent<SpriteRenderer>();
        renderer.sortingLayerID = 6;
        renderer.sortingOrder = 10;
        return renderer;
    }

    private static GameObject Courier(Material host = null)
    {
        CoinCourierCoinFlight.Begin(new Vector3(0f, 0f, 3f), new Vector3(2f, 0f, 7f), 5, 6, host);
        return Flights(CourierName).Last();
    }

    private static GameObject StartTaxFlight(out Material host)
    {
        PatchEconomy_TaxCollection.Install();
        var banker = new Banker();
        var layer = Managers.Inst.world.gameLayer;
        BankAssistantCoordinator.Banker = banker;
        Array.Clear(BankAssistantCoordinator.Reserved);
        var actor = new GameObject("collector");
        actor.transform.SetParent(layer, false);
        BankAssistantCoordinator.Actors[0] = actor;
        host = actor.AddComponent<SpriteRenderer>().sharedMaterial;
        NetworkBigBoss.HasWorldAuth = true;
        PatchEconomy_Banker.Outcome = TaxBankDepositOutcome.Applied;
        var resident = new GameObject("archer");
        resident.transform.SetParent(layer, false);
        resident.transform.position = new Vector3(1f, 0f, 0f);
        resident.AddComponent<Archer>();
        var character = new Character(resident);
        character.wallet.Balance = 5;
        Managers.Inst.kingdom._characters.Add(character);
        for (int frame = 0; frame < 100 && banker.Stash == 0; frame++)
        {
            Time.deltaTime = 0.05f;
            Time.time += Time.deltaTime;
            BankAssistantCoordinator.TaxCollectionTickHook(banker, Managers.Inst, true);
        }
        Check(banker.Stash == 1 && character.wallet.Balance == 4, "one real tax transfer produced the visual");
        return Flights(TaxName).Single();
    }

    private static GameObject[] Flights(string name)
        => GameObject.Created.Where(go => go.name == name && go != null).ToArray();

    private static void CheckPosition(Vector3 point, float x, float y, float z, string message)
        => Check(MathF.Abs(point.x - x) < 0.00001f && MathF.Abs(point.y - y) < 0.00001f
            && MathF.Abs(point.z - z) < 0.00001f, message);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class CoinAsset
    {
        internal readonly GameObject Root;
        internal readonly DroppableCurrency Prefab;
        internal readonly SpriteRenderer Renderer;
        internal readonly Animator Animator;

        internal CoinAsset(string name, float scale, bool nested = false)
        {
            Root = new GameObject(name);
            Prefab = Root.AddComponent<DroppableCurrency>();
            Root.transform.localScale = new Vector3(scale, scale, scale);
            GameObject visuals = Root;
            if (nested)
            {
                var parent = new GameObject("coin container");
                parent.transform.SetParent(Root.transform, false);
                visuals = new GameObject("coin art");
                visuals.transform.SetParent(parent.transform, false);
            }
            Renderer = visuals.AddComponent<SpriteRenderer>();
            Renderer.sprite = new Sprite();
            Renderer.color = new Color(scale / 2f, 0.4f, 0.5f, 0.9f);
            Animator = visuals.AddComponent<Animator>();
            Animator.runtimeAnimatorController = new RuntimeAnimatorController();
        }
    }
}
