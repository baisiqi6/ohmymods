using System;
using KingdomEnhancedMod;
using UnityEngine;
using static AutoRestockTests.Program;
using Visual = KingdomEnhancedMod.AutoRestockCoinSlotVisual;

namespace AutoRestockTests;

internal static class CoinSlotVisualTests
{
    internal static void Run()
    {
        Program.Run("coin_slots_native_indicator_arc_and_landing", NativeRingAndArc);
        Program.Run("coin_slots_native_center_and_multiline_layout", Layout);
        Program.Run("coin_slots_degraded_payable_layout_and_ring", Fallback);
        Program.Run("coin_slots_four_target_types", AllTargets);
        Program.Run("coin_slots_capacity_wrap_and_order_isolation", CapacityAndIsolation);
        Program.Run("coin_slots_each_phase_yields_immediately_to_players", PlayerPriority);
        Program.Run("coin_slots_pause_bridge_restores_without_extra_coins", PauseAndRestore);
        Program.Run("coin_slots_low_frame_rate_still_holds_final_landing", LowFrameRate);
        Program.Run("coin_slots_dissipation_ends_or_yields_to_player", Dissipation);
        Program.Run("coin_slots_world_layer_scene_reset_and_paid_fault_cleanup", Lifecycle);
        Program.Run("coin_slots_environment_refreshes_native_indicator", EnvironmentRefresh);
        Program.Run("coin_slots_tick_allocates_zero_bytes_idle_and_active", NoTickAllocations);
    }

    private static (Env Env, PayableShop Shop, long Id) AtCounter(int price = 1,
        Action<Env, PayableShop> configure = null)
    {
        var e = NewEnv();
        Role(0, true, 1);
        var shop = e.MakeShop(0, price);
        configure?.Invoke(e, shop);
        e.Banker._stashedCoins = 2 * price;
        e.Tick();
        Arrive(e);
        long id = Visual.FindOrderId(shop);
        Ok(id != 0, "visual starts on arrival");
        return (e, shop, id);
    }

    private static void Near(float value, float expected, string message)
        => Ok(MathF.Abs(value - expected) < 0.0001f, $"{message}, got {value}, expected {expected}");

    private static void Near(Vector3 value, Vector3 expected, string message)
    {
        Near(value.x, expected.x, message + " x");
        Near(value.y, expected.y, message + " y");
        Near(value.z, expected.z, message + " z");
    }

    private static CurrencyIndicator Indicator(Env e, float alpha, int layer, int order)
    {
        var indicator = e.Currency.Indicator = Fake.Attach(new CurrencyIndicator(), Fake.NewGO("native indicator"));
        var child = Fake.NewGO("native indicator sprite", indicator.transform);
        indicator.Renderer = Fake.Attach(new SpriteRenderer
        {
            sprite = new Sprite(),
            sharedMaterial = new Material(),
            color = new Color(.75f, .8f, .85f, alpha),
            sortingLayerID = layer,
            sortingOrder = order
        }, child);
        return indicator;
    }

    private static void NativeRingAndArc()
    {
        RuntimeAnimatorController biomeController = new();
        Sprite biomeSprite = new();
        CurrencyIndicator indicator = null;
        var (e, shop, id) = AtCounter(configure: (env, target) =>
        {
            indicator = Indicator(env, .8f, 17, 30);
            indicator.transform.localScale = new Vector3(2f, 2f, 1f);
            indicator.Renderer.transform.localScale = new Vector3(.5f, .75f, 1f);
            indicator.Renderer.transform.position = new Vector3(.02f, -.03f, .01f);
            var coinBase = env.Currency.CoinPrefab.gameObject;
            var baseSprite = new Sprite();
            var baseController = new RuntimeAnimatorController();
            Fake.Attach(new SpriteRenderer { sprite = baseSprite }, coinBase);
            Fake.Attach(new Animator { runtimeAnimatorController = baseController }, coinBase);
            var swap = BiomeData.Current.swapData = new BiomeSwapData();
            swap.spriteSwapPool.Add(new() { original = baseSprite, swap = biomeSprite });
            swap.animatorSwapPool.Add(new() { original = baseController, swap = biomeController });
        });
        var ring = Visual.InspectSlot(id, 0);
        var other = Visual.InspectSlot(id, 1);
        Eq(Visual.ActiveSlotCount, 2, "doubled price has two rings before any draw");
        Near(ring.CoinPos, new Vector3(-.2f, 1.35f, -3.1f), "left coin position");
        Near(other.CoinPos, new Vector3(.2f, 1.35f, -3.1f), "right coin position");
        Near(ring.RingPos.z, -3f, "ring is behind coin");
        Near(ring.Ring.transform.position, ring.RingPos + new Vector3(.02f, -.03f, .01f), "native child offset");
        Near(ring.Ring.transform.localScale, new Vector3(1f, 1.5f, 1f), "native scale");
        Eq(ring.Ring.sprite, indicator.Renderer.sprite, "native ring sprite");
        Eq(ring.Ring.sharedMaterial, indicator.Renderer.sharedMaterial, "native material");
        Eq(ring.Ring.sortingLayerID, 17, "numeric native ring layer");
        Eq(ring.Ring.sortingOrder, 31, "ring draws above native order");
        Near(ring.Ring.color.a, .4f, "empty ring dims native alpha");

        e.Frame(.16f);
        var flying = Visual.InspectSlot(id, 0);
        Vector3 hand = new(.9f, .72f, 0f);
        Eq(flying.Coin.sprite, biomeSprite, "native biome coin sprite");
        Eq(flying.Animator.runtimeAnimatorController, biomeController, "native biome spin");
        Ok(flying.Animator.enabled, "animator runs in flight");
        Eq(flying.Coin.sortingLayerID, 17, "coin inherits numeric layer");
        Eq(flying.Coin.sortingOrder, 32, "coin draws above ring");
        Near(flying.Coin.transform.position, hand, "launch from assistant hand");
        e.Frame(.11f);
        Near(flying.Coin.transform.position,
            (hand + flying.CoinPos) * .5f + new Vector3(0f, .45f, 0f), "parabola midpoint");
        e.Frame(.091f);
        Eq(Visual.ActiveFlightCount, 2, "cadence permits overlapping flights");
        Eq(Visual.FilledSlotCount, 0, "launches leave rings empty until landing");
        e.Frame(.020f);
        Eq(Visual.FilledSlotCount, 1, "first coin fills first ring only");
        Eq(Visual.SeatedCoinCount, 1, "first coin is seated");
        Near(flying.Coin.transform.position, flying.CoinPos, "lands at native depth");
        Near(flying.Coin.transform.localScale.x, 1.16f, "land pop");
        Near(flying.Animator.Phase, 0f, "settles on front frame");
        Eq(flying.Animator.StateHash, Animator.StringToHash("coin_spin"), "settles native state");
        Ok(!flying.Animator.enabled, "settled coin stops animating");
        Near(flying.Ring.color.a, .76f, "filled ring brightens");
        e.Frame(.081f);
        Near(flying.Coin.transform.localScale.x, 1f, "pop returns to base scale");
        Ok(shop.interactingPlayer == null && !shop.selectedByP1 && !shop.selectedByP2,
            "visual payment leaves native interaction untouched");
        Eq(Spend, 0, "visual launch and landing have no debit");
    }

    private static void Layout()
    {
        var e = NewEnv();
        var shop = e.MakeShop(0, 5);
        shop.transform.position = new Vector3(8f, 2f, 4f);
        shop.NativeSpacing = .6f;
        shop.indicatorSpacing = float.NaN;
        Ok(Visual.BeginOrder(shop, 1, 5, 10, null), "double-cost layout opens");
        Near(Visual.InspectSlot(1, 0).CoinPos, new Vector3(6.8f, 3.35f, .9f), "centered bottom left");
        Near(Visual.InspectSlot(1, 4).CoinPos, new Vector3(9.2f, 3.35f, .9f), "centered bottom right");
        Near(Visual.InspectSlot(1, 5).CoinPos, new Vector3(6.8f, 3.75f, .9f), "centered second row");
        Visual.ClearOrder(1);
        shop.Price = 7;
        shop.indicatorSpacing = .5f;
        shop.NativeRowSpacing = .65f;
        Ok(Visual.BeginOrder(shop, 2, 7, 14, null), "double-cost three rows");
        Near(Visual.InspectSlot(2, 0).CoinPos, new Vector3(6.75f, 3.35f, .9f), "full row of six");
        Near(Visual.InspectSlot(2, 6).CoinPos, new Vector3(6.75f, 4f, .9f), "native row spacing");
        Near(Visual.InspectSlot(2, 12).CoinPos, new Vector3(7.75f, 4.65f, .9f), "partial top row centered");
        Near(Visual.InspectSlot(2, 13).CoinPos, new Vector3(8.25f, 4.65f, .9f), "partial top row right");
        Visual.ClearOrder(2);
        Ok(Visual.BeginOrder(shop, 3, 7, 7, null), "native-count layout opens");
        for (int i = 0; i < 7; i++)
            Near(Visual.InspectSlot(3, i).CoinPos, shop.FloatingCoinPosition(i), "direct native placement");
        Visual.ClearOrder(3);
        shop.Price = 5;
        Ok(Visual.BeginOrder(shop, 4, 5, 9, null), "odd visible count opens");
        Near(Visual.InspectSlot(4, 4).CoinPos, new Vector3(7f, 3.75f, .9f), "odd top row starts centered");
        Near(Visual.InspectSlot(4, 8).CoinPos, new Vector3(9f, 3.75f, .9f), "odd top row ends centered");
    }

    private static void Fallback()
    {
        var e = NewEnv();
        var barrel = e.MakeAmmo(6, 2, 0);
        barrel.transform.position = new Vector3(3f, 4f, 5f);
        barrel.FloatingPosition = _ => throw new NullReferenceException("uninitialized native transform");
        barrel.indicatorSpacing = float.PositiveInfinity;
        barrel.indicatorOffset = new Vector2(.2f, 1f);
        barrel.coinOffset = new Vector2(.1f, .25f);
        var assistant = Fake.NewGO("assistant", e.Layer);
        Fake.Attach(new SpriteRenderer { sortingLayerID = 19, sortingOrder = 27 }, assistant);
        Ok(Visual.BeginOrder(barrel, 1, 2, 4, assistant), "throwing native position falls back");
        var slot = Visual.InspectSlot(1, 0);
        Near(slot.CoinPos, new Vector3(2.7f, 5.25f, 1.9f), "sanitized spacing and offsets");
        Eq(slot.Ring.sortingLayerID, 19, "falls back to assistant layer");
        Eq(slot.Ring.sortingOrder, 28, "falls back to assistant sorting order");
        Sprite sprite = slot.Ring.sprite;
        Eq(sprite.Pivot, new Vector2(.5f, 0f), "fallback pivot");
        Eq(sprite.PixelsPerUnit, 32f, "fallback pixels per unit");
        Eq(sprite.Texture.Width, 14, "fallback width");
        Eq(sprite.Texture.Height, 14, "fallback height");
        Eq(sprite.Texture.Format, TextureFormat.RGBA32, "fallback format");
        Eq(sprite.Texture.filterMode, FilterMode.Point, "crisp pixels");
        Ok(sprite.Texture.Pixels[7 * 14 + 7].a is > 0 and < 255, "ring has translucent interior");
        Ok(e.Currency.CoinPrefab.gameObject.GetComponent<SpriteRenderer>() == null, "currency prefab supplies no sprite");
        Ok(Visual.LaunchCoin(1, 0, default), "coin falls back without native appearance");
        Ok(Visual.InspectSlot(1, 0).Coin.sprite != null, "procedural coin is visible");

        Visual.ClearOrder(1);
        barrel.FloatingPosition = _ => new Vector3(float.NaN, 0f, 0f);
        barrel.indicatorOffset = barrel.coinOffset = default;
        Fake.Attach(new SpriteRenderer { sortingLayerID = 21, sortingOrder = 31 }, barrel.gameObject);
        Ok(Visual.BeginOrder(barrel, 2, 2, 4, assistant), "non-finite native sample falls back");
        slot = Visual.InspectSlot(2, 0);
        Near(slot.CoinPos, new Vector3(2.4f, 5.35f, 1.9f), "default offset");
        Eq(slot.Ring.sortingLayerID, 21, "shop sorting precedes assistant sorting");
        Eq(slot.Ring.sortingOrder, 32, "uses numeric shop order");
    }

    private static void AllTargets()
    {
        foreach (int role in new[] { 0, 6, 7, 8 })
        {
            var e = NewEnv();
            Role(role, true, 1);
            Payable target;
            if (role == 0) target = e.MakeShop(0, 2);
            else if (role < 8) target = e.MakeAmmo(role, 2, 0);
            else
            {
                target = Fake.Attach(new PayableComponent { Price = 4 }, Fake.NewGO("musketeer", e.Layer));
                ModConfig.MusketeerEnabled.Value = true;
                MusketeerShop.Setup(target, e.Kingdom);
            }
            e.Banker._stashedCoins = target.Price * 2;
            e.Tick();
            Arrive(e);
            Ok(Visual.FindOrderId(target) != 0, "role " + role + " opens a visual");
            Eq(Visual.ActiveSlotCount, target.Price * 2, "doubled payment slots");
        }

        // Custom zero-offset Payable (matches real MusketeerShop): FloatingCoinPosition returns root Y,
        // so ReadLayout must lift slots above the stall roof and center on payablePlacementExclusionOffset.x.
        var customEnv = NewEnv();
        Role(8, true, 1);
        var musketShop = Fake.Attach(new PayableComponent { Price = 4 }, Fake.NewGO("musketeer_zero_off", customEnv.Layer));
        musketShop.transform.position = new Vector3(12f, 2f, 3f);
        musketShop.payablePlacementExclusionOffset = new Vector2(0.75f, 0f);
        musketShop.FloatingPosition = i => musketShop.transform.position + new Vector3((i - 1.5f) * 0.4f, 0f, -3.1f);
        Fake.Attach(new SpriteRenderer { sprite = new Sprite { bounds = new Bounds(new Vector3(0f, 2.4375f, 0f)) } }, musketShop.gameObject);
        ModConfig.MusketeerEnabled.Value = true;
        MusketeerShop.Setup(musketShop, customEnv.Kingdom);
        customEnv.Banker._stashedCoins = 8;
        customEnv.Tick();
        Ok(PumpUntil(customEnv, () => Visual.FindOrderId(musketShop) != 0), "zero-offset musketeer opens visual");
        long musketId = Visual.FindOrderId(musketShop);
        var slot0 = Visual.InspectSlot(musketId, 0);
        var slot3 = Visual.InspectSlot(musketId, 3);
        Near((slot0.CoinPos.x + slot3.CoinPos.x) * 0.5f, 12.75f, "musketeer centered at LayoutCenterX");
        Near(slot0.CoinPos.y, 3.95f, "musketeer slots lifted above roof instead of ground");
    }

    private static void CapacityAndIsolation()
    {
        var e = NewEnv();
        var shop = e.MakeShop(0, 100);
        var oldRings = new SpriteRenderer[200];
        Ok(Visual.BeginOrder(shop, 1, 100, 200, null), "large price opens");
        Eq(Visual.ActiveSlotCount, 200, "full 200 slots supported without truncation");
        for (int i = 0; i < 200; i++) oldRings[i] = Visual.InspectSlot(1, i).Ring;
        for (int i = 0; i < 200; i++)
        {
            Ok(Visual.LaunchCoin(1, i, default), "every coin launches into its own slot");
            Visual.Tick(.23f);
            Eq(Visual.FilledSlotCount, i + 1, "sequential 1..200 filling without wrap overwrite");
        }
        Eq(Visual.TotalCoinsLaunched, 200, "all large-order coins counted");
        Eq(Visual.SeatedCoinCount, 200, "all 200 coins seated in dedicated slots");
        Ok(Visual.InspectSlot(1, 0).Coin != Visual.InspectSlot(1, 24).Coin, "no modulo overwrite at 25+");
        Visual.CompleteOrder(1);
        for (int i = 2; i <= 4; i++) Ok(Visual.BeginOrder(shop, i, 100, 200, null), "fixed order capacity");
        Ok(!Visual.BeginOrder(shop, 5, 100, 200, null), "fifth order cannot grow the pool");
        Visual.ClearOrder(1);
        Ok(Visual.HasActiveOrder(2), "clearing old ID keeps another order at the same target");
        Ok(Visual.BeginOrder(shop, 5, 100, 200, null), "freed order slot is reusable");
        Eq(Visual.InspectSlot(5, 0).Ring, oldRings[0], "reuses pooled native node");
        Near(oldRings[0].color.a, .5f, "reused ring starts empty");
        Eq(Visual.FilledSlotCount, 0, "no stale fills after reuse");
    }

    private static void PlayerPriority()
    {
        Action<Env, PayableShop>[] engage =
        {
            (_, shop) => shop.selectedByP1 = true,
            (_, shop) => shop.selectedByP2 = true,
            (_, shop) => shop.PlayerSelecting = new Player(),
            (e, shop) => e.Kingdom.playerOne = new Player { selectedPayable = shop },
            (e, shop) => e.Kingdom.playerTwo = new Player { _completingPayable = shop },
        };
        for (int phase = 0; phase < 3; phase++)
        foreach (var select in engage)
        {
            var (e, shop, id) = AtCounter();
            if (phase >= 1) e.Frame(.16f);
            if (phase == 2) e.Frame(.21f);
            var slot = Visual.InspectSlot(id, 0);
            select(e, shop);
            e.Frame(.01f, tax: false);
            Eq(Visual.ActiveOrderCount, 0, "same-frame cleanup before next deadline");
            Eq(Reserved, 0, "assistant lease released");
            Eq(Spend, 0, "monarch wins before debit");
            Ok(!slot.Ring.gameObject.activeInHierarchy, "ring invisible immediately");
            Ok(slot.Coin == null || !slot.Coin.gameObject.activeInHierarchy, "coin invisible immediately");
        }
    }

    private static void PauseAndRestore()
    {
        var (e, shop, id) = AtCounter(2);
        e.Frame(.16f);
        var oldRoot = Visual.SceneRoot;
        var oldRing = Visual.InspectSlot(id, 0).Ring;
        Time.timeScale = 0f;
        BankAssistantCoordinator.TaxCollectionTickHook?.Invoke(e.Banker, e.M, false);
        Ok(oldRoot.Destroyed && !oldRing.gameObject.activeInHierarchy, "bank pause path destroys and hides the visual tree");
        Eq(Reserved, 1, "pause preserves lease");
        Eq(Visual.ActiveOrderCount, 0, "zero pause residue");
        Eq(Visual.TotalCoinsLaunched, 1, "pause emits nothing");
        Time.timeScale = 1f;
        e.Frame(.01f, tax: false);
        Eq(Visual.FindOrderId(shop), id, "restore owns the same order");
        Eq(Visual.ActiveSlotCount, 4, "restore opens all slots");
        Eq(Visual.FilledSlotCount, 1, "already-sent coin restored seated");
        Eq(Visual.ActiveFlightCount, 0, "restore starts no duplicate flight");
        Near(Visual.InspectSlot(id, 0).Coin.transform.localScale.x, 1f, "restored coin is settled");
        e.M.game = null;
        e.Frame(.01f, tax: false);
        Eq(Visual.ActiveOrderCount, 0, "missing game clears visuals");
        e.M.game = e.Game;
        Ok(PumpUntil(e, () => shop.TransactionCompleteCalls == 1), "restored order finishes");
        Eq(Visual.TotalCoinsLaunched, 4, "each paid coin was launched once");
        Eq(Spend, 1, "restoring presentation never repeats debit");

        (e, shop, id) = AtCounter();
        e.Frame(.16f);
        e.Frame(.21f);
        e.Game.state = Game.State.Menu;
        BankAssistantCoordinator.TaxCollectionTickHook?.Invoke(e.Banker, e.M, false);
        Eq(Visual.ActiveSlotCount, 0, "pause clears the final flight");
        e.Game.state = Game.State.Playing;
        e.Frame(.5f, tax: false);
        Eq(Visual.FilledSlotCount, 2, "final wait restores both coins seated");
        Eq(Spend, 0, "no debit on the frame the final visual returns");
        e.Frame(.11f, tax: false);
        Eq(Spend, 0, "restored final coins hold before debit");
        e.Frame(.012f, tax: false);
        Eq(shop.TransactionCompleteCalls, 1, "restored final wait pays after the hold");
    }

    private static void LowFrameRate()
    {
        var (e, shop, _) = AtCounter();
        e.Frame(.16f);
        e.Frame(.21f);
        e.Frame(.41f);
        Eq(Visual.SeatedCoinCount, 2, "late frame snaps both coins into slots");
        Eq(Spend, 0, "late frame does not skip the visible landing pause");
        e.Frame(.11f);
        Eq(Spend, 0, "still holds before 0.12s");
        e.Frame(.012f);
        Eq(shop.TransactionCompleteCalls, 1, "purchase starts after visible hold");
    }

    private static void Dissipation()
    {
        foreach (bool select in new[] { false, true })
        {
            var (e, shop, id) = AtCounter();
            Ok(PumpUntil(e, () => shop.TransactionCompleteCalls == 1), "paid");
            Ok(!Visual.HasActiveOrder(id), "active order is detached after payment");
            Eq(Visual.ActiveOrderCount, 1, "completed visual starts fading");
            var slot = Visual.InspectSlot(id, 0);
            float alpha = slot.Ring.color.a;
            e.Frame(.06f);
            Ok(slot.Ring.color.a < alpha && slot.Ring.transform.localScale.x < 1f, "fade and shrink");
            if (select) e.Kingdom.playerTwo = new Player { selectedPayable = shop };
            e.Frame(select ? .01f : .061f);
            Eq(Visual.ActiveOrderCount, 0, "fade ends cleanly");
            Ok(!slot.Ring.gameObject.activeInHierarchy, "completed ring hidden");
            Ok(!slot.Coin.gameObject.activeInHierarchy, "completed coin hidden");
            Eq(Reserved, 1, "assistant walks out independently");
            Eq(Spend, 1, "paid completion is not repeated");
        }
    }

    private static void Lifecycle()
    {
        foreach (string mode in new[] { "world", "layer", "scene", "reload", "bank reset", "paid fault" })
        {
            var (e, shop, id) = AtCounter();
            e.Frame(.16f);
            var root = Visual.SceneRoot;
            var saved = Visual.InspectSlot(id, 0);
            switch (mode)
            {
                case "world": e.World.Pointer += 1; break;
                case "layer":
                    e.Layer = e.World.gameLayer = Fake.NewGO("replacement layer").transform;
                    e.Banker.transform.Parent = e.Layer;
                    break;
                case "scene":
                    e.Layer.gameObject.Scene = e.Banker.gameObject.Scene = new Scene { handle = 2 };
                    break;
                case "reload": PatchEconomy_AutoRestock.Reset(false); break;
                case "bank reset": BankAssistantCoordinator.TaxCollectionResetHook?.Invoke(false); break;
                case "paid fault":
                    shop.TransactionCompleteF = _ => throw new InvalidOperationException("native shipment failed");
                    Ok(PumpUntil(e, () => Spend == 1), "paid fault exercises post-debit boundary");
                    break;
            }
            if (mode != "bank reset") e.Frame(.01f, tax: false);
            Eq(Visual.ActiveOrderCount, 0, mode + " clears visual");
            Ok(!saved.Ring.gameObject.activeInHierarchy, mode + " hides rings immediately");
            Ok(!saved.Coin.gameObject.activeInHierarchy, mode + " hides coins immediately");
            Eq(Spend, mode == "paid fault" ? 1 : 0, "debit only when already committed");
            if (mode != "paid fault") Ok(root.Destroyed, "environment disposal destroys shared root");
        }
    }

    private static void EnvironmentRefresh()
    {
        var e = NewEnv();
        var shop = e.MakeShop(0, 2);
        var first = Indicator(e, 1f, 13, 25);
        Ok(Visual.BeginOrder(shop, 1, 2, 4, null), "first native template");
        var oldRoot = Visual.SceneRoot;
        var oldSlot = Visual.InspectSlot(1, 0);
        Eq(oldSlot.Ring.sprite, first.Renderer.sprite, "native template cached");
        BiomeData.Current = new BiomeData();
        var second = Indicator(e, 1f, 14, 26);
        Visual.Tick(.01f);
        Ok(oldRoot.Destroyed && !oldSlot.Ring.gameObject.activeInHierarchy, "biome stamp clears old template");
        Ok(Visual.BeginOrder(shop, 2, 2, 4, null), "new stamp can open");
        Eq(Visual.InspectSlot(2, 0).Ring.sprite, second.Renderer.sprite, "new environment uses the new template");
    }

    private static void NoTickAllocations()
    {
        var e = NewEnv();
        var shop = e.MakeShop(0, 4);
        Visual.Tick(.001f);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Visual.Tick(.001f);
        Eq(GC.GetAllocatedBytesForCurrentThread() - before, 0L, "idle tick allocations");

        Ok(Visual.BeginOrder(shop, 1, 4, 8, null), "active allocation probe");
        Ok(Visual.LaunchCoin(1, 0, default), "flying allocation probe");
        Visual.Tick(.001f);
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Visual.Tick(.001f);
        Eq(GC.GetAllocatedBytesForCurrentThread() - before, 0L, "active ticks including landing");

        Visual.CompleteOrder(1);
        Visual.Tick(.001f);
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Visual.Tick(.001f);
        Eq(GC.GetAllocatedBytesForCurrentThread() - before, 0L, "fade ticks including cleanup");
    }
}
