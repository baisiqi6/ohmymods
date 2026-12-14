using KingdomEnhancedMod;
using UnityEngine;
using Handoff = KingdomEnhancedMod.BankAssistantHandoffVisuals;

static class Program
{
    private static int _passed;

    private sealed class Scene
    {
        internal readonly Transform Layer = new GameObject("gameLayer").transform;
        internal readonly Kingdom Kingdom = new() { campfirePosition = -2f };
        internal readonly Banker Banker;
        internal readonly SpriteRenderer Body;
        internal readonly TestCoinSound Pickup = new(), Dropoff = new();
        internal readonly Sprite SwappedSprite = new();
        internal readonly RuntimeAnimatorController SwappedController = new("world coin spin");

        internal Scene()
        {
            var root = Sim.NewActor("banker", Layer);
            root.transform.position = new Vector3(3f, 2f, .5f);
            Banker = root.AddComponent<Banker>();
            Body = root.AddComponent<SpriteRenderer>();
            Body.color = Color.white;
            Banker._wallet = root.AddComponent<Wallet>();
            Banker._wallet.currencyPickupSound = new() { [CurrencyType.Coins] = Pickup };
            Banker.dropoffSound = Dropoff;

            var prefab = new GameObject("coin prefab");
            var coin = prefab.AddComponent<DroppableCurrency>();
            var renderer = prefab.AddComponent<SpriteRenderer>();
            var animator = prefab.AddComponent<Animator>();
            animator.runtimeAnimatorController = new RuntimeAnimatorController("base coin spin");
            var swaps = new BiomeSwapData();
            swaps.spriteSwapPool.Add(new() { original = renderer.sprite, swap = SwappedSprite });
            swaps.animatorSwapPool.Add(new() { original = animator.runtimeAnimatorController, swap = SwappedController });
            BiomeData.Current = new BiomeData { swapData = swaps };
            Managers.Inst = new Managers
            {
                world = new World { gameLayer = Layer }, kingdom = Kingdom,
                currency = new CurrencyManager { CoinPrefab = coin }
            };
        }

        internal GameObject Begin(int index = 0, int carried = 7)
        {
            GameObject actor = Sim.NewActor("assistant", Layer);
            actor.transform.position = new Vector3(0f, 2f, .5f);
            actor.AddComponent<SpriteRenderer>();
            Handoff.Begin(index, actor, actor.transform, Handoff.VaultLanding(Kingdom.campfirePosition,
                actor.transform.position), carried);
            return actor;
        }

        internal void Tick(float delta)
        {
            Time.time += delta;
            Handoff.Tick(Banker, Kingdom, Layer, delta, Time.time);
        }
    }

    private static GameObject[] Views(bool activeOnly = true)
        => UnityEngine.Object.All.OfType<GameObject>().Where(view => view.name == "KEM_BankAssistantHandoffCoin"
            && (!activeOnly || view.activeInHierarchy)).ToArray();

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static bool Near(float a, float b) => MathF.Abs(a - b) < .001f;

    private static void Test(string name, Action test)
    {
        Handoff.Clear();
        Array.Clear(BankAssistantTeleportVisuals.Waiting);
        Time.time = 0f;
        NetworkBigBoss.IsOnline = false;
        Managers.COOP_ENABLED = false;
        foreach (var view in Views(false)) UnityEngine.Object.Destroy(view);
        UnityEngine.Object.All.Clear();
        test();
        _passed++;
        Console.WriteLine("PASS " + name);
    }

    private static void Main()
    {
        Test("coin tiers and intact-wall stand placement", () =>
        {
            foreach (var (carried, expected) in new[] { (-1, 0), (0, 0), (1, 3), (6, 3), (7, 4), (13, 4), (14, 5), (100, 5) })
                Check(Handoff.MapHandoffCoinCount(carried) == expected, "tier for " + carried);
            Check(Near(Handoff.ComputeStandX(0, -2f, 0f, -5f, 5f), -1.22f), "left arrival");
            Check(Near(Handoff.ComputeStandX(7, 2f, 0f, -5f, 5f), 1.46f), "right arrival with slot offset");
            Check(Near(Handoff.ComputeStandX(0, -2f, 0f, -1f, 5f), -1f), "clamped approach side");
            Check(Near(Handoff.ComputeStandX(0, -2f, 0f, -.5f, 5f), 1.22f), "opposite side when crowded");
            Check(Near(Handoff.ComputeStandX(0, -2f, 0f, 5f, -5f), -1.22f), "reversed wall bounds stay total");
            Check(Near(Handoff.ComputeStandX(0, float.NaN, 2f, -5f, 5f), 3.22f), "non-finite arrival defaults cleanly");
        });
        Test("banker visibility follows day, live root, state and opacity", () =>
        {
            var scene = new Scene();
            bool Outdoor() => Handoff.TryGetOutdoorLanding(scene.Banker, scene.Kingdom, out _);
            Check(Handoff.TryGetOutdoorLanding(scene.Banker, scene.Kingdom, out Vector3 landing)
                && Near(landing.x, 3f) && Near(landing.y, 2.45f), "outdoor banker landing");
            scene.Banker._fsm = new StateMachine { Current = 2 };
            Check(!Outdoor(), "hidden banker");
            scene.Banker._fsm.Current = 1;
            scene.Body.color = new Color(1, 1, 1, .49f);
            Check(!Outdoor(), "faded banker");
            scene.Body.color = new Color(1, 1, 1, .50f);
            Check(Outdoor(), "opacity threshold included");
            scene.Body.enabled = false;
            Check(!Outdoor(), "disabled renderer");
            scene.Body.enabled = true;
            scene.Banker.enabled = false;
            Check(!Outdoor(), "disabled banker component");
            scene.Banker.enabled = true;
            scene.Banker.gameObject.SetActive(false);
            Check(!Outdoor(), "inactive banker object");
            scene.Banker.gameObject.SetActive(true);
            scene.Kingdom.isDaytime = false;
            Check(!Outdoor(), "vault at night");
        });
        Test("reveal precedes launch and native world sprite and spin are reused", () =>
        {
            var scene = new Scene();
            scene.Begin();
            BankAssistantTeleportVisuals.Waiting[0] = true;
            scene.Tick(.119f);
            Check(Views().Length == 0 && Handoff.IsActive(0), "waiting produces no coin");
            BankAssistantTeleportVisuals.Waiting[0] = false;
            scene.Tick(.002f);
            GameObject view = Views().Single();
            var animator = view.GetComponent<Animator>();
            Check(view.GetComponent<SpriteRenderer>().sprite == scene.SwappedSprite
                && animator.runtimeAnimatorController == scene.SwappedController && animator.enabled
                && animator.PlayedState == Animator.StringToHash("coin_spin"), "native biome assets and playback");
            Check(Near(view.transform.position.y, 2.42f), "origin starts at the visible assistant");
            Check(view.Components.Count == 3, "only Transform, SpriteRenderer and Animator");
            scene.Tick(0f);
            Check(Near(view.transform.position.y, 2.42f), "zero scaled delta freezes flight");
            scene.Tick(.03f);
            Check(view.transform.position.y > 2.42f, "flight climbs the arc");
            // The view and bookkeeping are warm, and these ticks cross no launch or landing.
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) scene.Tick(.0001f);
            Check(GC.GetAllocatedBytesForCurrentThread() == before, "warm ticks allocate zero managed bytes in the host");
        });
        Test("moving banker is tracked and hiding redirects future throws toward the vault", () =>
        {
            var scene = new Scene();
            var actor = scene.Begin(carried: 6);
            scene.Tick(.01f);
            var first = Views().Single();
            scene.Banker.transform.position = new Vector3(4f, 2f, .5f);
            scene.Tick(.10f);
            Check(Near(first.transform.position.x, 4f * .10f / .36f), "first arc tracks the banker");
            scene.Banker._fsm = new StateMachine { Current = 2 };
            scene.Tick(.13f);
            var second = Views().Single(view => view != first);
            Check(second.transform.position.x < 0f && actor.transform.localScale.x < 0f, "next throw and facing use vault");
            Check(first.transform.position.x > 2f, "launched throw keeps the last outdoor target");
            scene.Tick(.14f);
            Check(Near(scene.Pickup.Plays.Single().Position.x, 4f), "first landing at tracked point");
            scene.Tick(.22f);
            var vault = scene.Pickup.Plays.Last().Position;
            Check(Near(vault.x, -1.7f) && Near(vault.y, 3.05f) && Near(vault.z, .5f), "vault landing on town plane");
        });
        Test("five throws finish in 0.80 seconds with throttled fallback sound", () =>
        {
            var scene = new Scene();
            scene.Banker._wallet.currencyPickupSound = null;
            scene.Begin(carried: 14);
            scene.Tick(.01f);
            for (int i = 0; i < 79; i++) scene.Tick(.01f);
            Check(Handoff.IsActive(0), "active just before .80s");
            scene.Tick(.011f);
            Check(!Handoff.IsActive(0) && Views().Length == 0, "inactive after .80s");
            Check(Views(false).Sum(view => view.GetComponent<Animator>().PlayCalls) == 5, "all five launched");
            var sounds = scene.Dropoff.Plays;
            Check(sounds.Count >= 2 && sounds.Count < 5 && scene.Pickup.Plays.Count == 0, "throttled dropoff fallback");
            for (int i = 1; i < sounds.Count; i++)
                Check(sounds[i].At - sounds[i - 1].At >= .11999f, "sound interval");
        });
        Test("cancel, actor loss, pool reuse and multiplayer transition clean up on the first tick", () =>
        {
            var scene = new Scene();
            var a = scene.Begin();
            var b = scene.Begin(1);
            scene.Tick(.01f);
            Check(Views().Length == 2, "two active throws");
            Handoff.Forget(a.GetInstanceID());
            Check(!Handoff.IsActive(0) && Handoff.IsActive(1) && Views().Length == 1, "forget only cancels owner");
            b.SetActive(false);
            scene.Tick(.01f);
            Check(Views().Length == 0 && !Handoff.HasActive, "inactive actor cancels immediately");
            scene.Begin(2);
            scene.Tick(.01f);
            Check(Views(false).Length == 2, "a cleared view is reused");
            NetworkBigBoss.IsOnline = true;
            scene.Tick(.01f);
            Check(Views().Length == 0 && !Handoff.HasActive, "online transition clears offline presentation");
            NetworkBigBoss.IsOnline = false;
            scene.Begin(2);
            scene.Tick(.01f);
            Managers.COOP_ENABLED = true;
            scene.Tick(0f);
            Check(Views().Length == 0 && !Handoff.HasActive, "paused zero-delta tick still clears on local co-op");
        });
        Test("nine simultaneous handoffs launch all 45 coins across the pool without dropping any throw", () =>
        {
            var scene = new Scene();
            for (int i = 0; i < 9; i++) scene.Begin(i, 20);
            for (int f = 0; f < 90; f++) scene.Tick(.01f);
            Check(!Handoff.HasActive && Views().Length == 0, "all nine handoffs finished cleanly");
            Check(Views(false).Sum(view => view.GetComponent<Animator>().PlayCalls) == 45, "all 9 x 5 coins launched");
            Check(Views(false).Length <= 45, "pooled view count bounded by worst-case concurrent slots");
            Handoff.Clear();
            Check(Views().Length == 0 && !Handoff.HasActive, "clear deactivates the pool");
        });
        Console.WriteLine($"bank-assistant-handoff: {_passed} passed");
    }
}
