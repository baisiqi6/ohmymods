// Focused regression for BankAssistantTeleportVisuals against the real shared teleport FX.
// Scope: presentation state machine only (two-ended strips, reveal window, hard invalidation,
// repeat/jump churn, pool-recycle forget, fail-open paths, pause freeze). Wiring through the
// coordinator lives in tests/greek-bank-assistants-scope.
using System;
using System.Collections.Generic;
using System.Linq;
using KingdomEnhancedMod;
using UnityEngine;

static class Program
{
    static int _passed, _failed;

    static void Test(string label, Action body)
    {
        ResetWorld();
        try
        {
            body();
            _passed++;
            Console.WriteLine("PASS " + label);
        }
        catch (Exception e)
        {
            _failed++;
            Console.WriteLine("FAIL " + label + ": " + e.Message);
        }
    }

    static void Assert(bool value, string label)
    {
        if (!value) throw new Exception(label);
    }

    static void Eq(int expected, int actual, string label)
    {
        if (expected != actual) throw new Exception(label + ": " + actual + ", expected " + expected);
    }

    static void Eq(float expected, float actual, string label)
    {
        if (Math.Abs(expected - actual) > 0.0005f)
            throw new Exception(label + ": " + actual + ", expected " + expected);
    }

    static GameObject NewActor(string name)
    {
        var actor = new GameObject(name);
        return actor;
    }

    static void ResetWorld()
    {
        for (int i = 0; i < 9; i++) BankAssistantTeleportVisuals.EndSlot(i);
        PixelFxPlayer.ResetForTests();
        GameObject.All.Clear();
        GameObject.PixelFxRendererAdds = GameObject.FailPixelFxRendererAddAt = 0;
        Time.time = 0f;
        Time.deltaTime = 0.02f;
        Time.frameCount++;
        NetworkBigBoss.IsOnline = false;
        KingdomEnhancedPlugin.Instance = new KingdomEnhancedPlugin();
    }

    static SpriteRenderer[] ActiveEffects() => GameObject.All
        .Where(g => g.name == "KEM_PixelFx" && g.activeInHierarchy)
        .Select(g => g.GetComponent<SpriteRenderer>())
        .Where(r => r != null && r.enabled).ToArray();

    static void CheckProductionReveal(int fps)
    {
        float dt = 1f / fps;
        int spawnFrame = Time.frameCount;
        var actor = NewActor("assistant");
        var renderer = actor.AddComponent<SpriteRenderer>();
        Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero, Vector3.one), "started");
        var effects = ActiveEffects();
        Eq(2, effects.Length, "both assistant endpoints started");

        CoinCourierTeleportFx.Tick(dt);
        Assert(!renderer.enabled && effects.All(effect => effect.sprite.rect.x == 0f), "spawn frame is hidden with F0 effects");
        while (Time.time < BankAssistantTeleportVisuals.RevealDelaySeconds)
        {
            Time.time = (++Time.frameCount - spawnFrame) * dt;
            BankAssistantTeleportVisuals.ValidateSlot(0, actor, false, false, true);
            CoinCourierTeleportFx.Tick(dt);
            if (Time.time < BankAssistantTeleportVisuals.RevealDelaySeconds)
                Assert(!renderer.enabled, "assistant stays hidden until the reveal frame");
        }

        Assert(renderer.enabled && !BankAssistantTeleportVisuals.IsWaiting(0), "assistant revealed on the first eligible frame");
        Assert(effects.All(effect => effect.enabled && effect.sprite.rect.x == 88f), "both strips show F2 on the reveal frame");
    }

    static int Main()
    {
        Test("native and atlas assistants play one authored strip per endpoint at the actor's reveal", () =>
        {
            using var resource = typeof(PixelFxPlayer).Assembly.GetManifestResourceStream(
                "KingdomEnhancedMod.fx_teleport_assistant.png");
            using var expected = new System.IO.MemoryStream();
            resource.CopyTo(expected);
            var approved = expected.ToArray();
            foreach (int slot in new[] { 0, 3, 4, 7, 8 })
            {
                var actor = NewActor("assistant-" + slot);
                actor.layer = 12;
                var renderer = actor.AddComponent<SpriteRenderer>();
                renderer.sortingLayerID = 7;
                renderer.sortingOrder = 42;
                renderer.sharedMaterial = new Material();
                var from = new Vector3(2f, 2.3f, -.7f);
                var to = new Vector3(7f, 3.5f, .4f);
                Assert(BankAssistantTeleportVisuals.NotifyTeleport(slot, actor, from, to), "presentation started");
                var effects = ActiveEffects();
                Eq(2, effects.Length, "one renderer per endpoint");
                Assert(effects.Any(r => r.transform.position == from) && effects.Any(r => r.transform.position == to),
                    "endpoints preserve airborne XYZ");
                foreach (var effect in effects)
                {
                    Assert(effect.sprite.texture.PngBytes.SequenceEqual(approved), "assistant strip for both slot styles");
                    Assert(effect.gameObject.Components.Count == 2 && effect.transform.localScale.x > 0f,
                        "one sprite component and a positive scale");
                    Assert(effect.sortingLayerID == 7 && effect.sortingOrder == 42 && effect.gameObject.layer == 12
                        && ReferenceEquals(effect.sharedMaterial, renderer.sharedMaterial), "actor sort/layer/material");
                    Eq(0f, effect.sprite.rect.x, "F0 at start");
                }
                Assert(!renderer.enabled && BankAssistantTeleportVisuals.IsWaiting(slot), "actor waits during the window");
                CoinCourierTeleportFx.TickForFrame(.12f, ++Time.frameCount);
                Assert(effects.All(r => r.sprite.rect.x == 88f), "F2 at .12 seconds");
                BankAssistantTeleportVisuals.EndSlot(slot);
                Assert(renderer.enabled && ActiveEffects().Length == 0, "end restores actor and cancels both handles");
            }
        });
        Test("the actor is hidden for the reveal window and the strips keep fading through it", () =>
        {
            var actor = NewActor("assistant");
            var renderer = actor.AddComponent<SpriteRenderer>();
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero, new Vector3(5f, 0f, 0f)), "started");

            Time.time = 0.119f;
            BankAssistantTeleportVisuals.ValidateSlot(0, actor, false, false, true);
            Assert(!renderer.enabled, "no reveal before the deadline");
            Assert(BankAssistantTeleportVisuals.IsWaiting(0), "still waiting at 0.119s");

            Time.time = 0.12f;
            BankAssistantTeleportVisuals.ValidateSlot(0, actor, false, false, true);
            Assert(renderer.enabled, "revealed at the deadline");
            Assert(!BankAssistantTeleportVisuals.IsWaiting(0), "wait released");
            Assert(BankAssistantTeleportVisuals.NeedsValidation(0), "revealed slot still owns its handles");
            Eq(2, CoinCourierTeleportFx.ActiveCount, "strips keep playing after the reveal");

            BankAssistantTeleportVisuals.ValidateSlot(0, actor, false, false, true);
            Assert(renderer.enabled, "post-reveal validation keeps visibility");
            BankAssistantTeleportVisuals.EndSlot(0);
            Assert(!BankAssistantTeleportVisuals.NeedsValidation(0), "record closed");
            Eq(0, CoinCourierTeleportFx.ActiveCount, "revealed handles stay owned and cancellable");
        });
        Test("all ten approved identity strips activate cleanly and unknown names fall back silently", () =>
        {
            static byte[] ReadEmbedded(string resourceName)
            {
                using var stream = typeof(PixelFxPlayer).Assembly.GetManifestResourceStream(resourceName)
                    ?? throw new Exception("missing embedded resource " + resourceName);
                using var ms = new System.IO.MemoryStream();
                stream.CopyTo(ms);
                return ms.ToArray();
            }

            string[] identities = { "banker", "banker_bamboo", "banker_deadlands", "banker_norselands",
                "banker_greece", "banker_egypt", "banker_eastern", "banker_desert", "banker_royal", "banker_dwarf" };
            byte[] fallbackPng = ReadEmbedded("KingdomEnhancedMod.fx_teleport_assistant.png");
            for (int i = 0; i < identities.Length; i++)
            {
                string key = identities[i];
                Assert(BankAssistantTeleportVisuals.TryResolveResourceFile(key, out string file)
                    && file == $"fx_teleport_{key}.png", "canonical resource for " + key);
                Assert(BankAssistantTeleportVisuals.ExtractIdentityKey($"KEM_BankAssistant_0_{key}") == key
                    && BankAssistantTeleportVisuals.ExtractIdentityKey($"KEM_BankAssistant_8_{key}(Clone)") == key,
                    "prefab and clone names resolve for " + key);

                byte[] expectedPng = ReadEmbedded("KingdomEnhancedMod." + file);
                Assert(!expectedPng.SequenceEqual(fallbackPng), "authored strip differs from generic fallback for " + key);
                int slot = i % 9;
                var actor = NewActor($"KEM_BankAssistant_{slot}_{key}(Clone)");
                actor.AddComponent<SpriteRenderer>();
                Assert(BankAssistantTeleportVisuals.NotifyTeleport(slot, actor, Vector3.zero, Vector3.one),
                    "inferred identity started for " + key);
                var effects = ActiveEffects();
                Eq(2, effects.Length, "two endpoints for " + key);
                Assert(effects.All(effect => effect.sprite.texture.width == 308 && effect.sprite.texture.height == 36
                    && effect.sprite.texture.PngBytes.SequenceEqual(expectedPng)
                    && effect.sprite.rect.x == 0f && effect.color.Equals(new Color(1f, 1f, 1f, .85f))),
                    "exact authored strip F0 and white RGB for " + key);
                CoinCourierTeleportFx.TickForFrame(.12f, ++Time.frameCount);
                Assert(effects.All(effect => effect.sprite.rect.x == 88f), "F2 peak at .12s for " + key);
                BankAssistantTeleportVisuals.EndSlot(slot);
                Eq(0, ActiveEffects().Length, "slot cleanup for " + key);
            }
            foreach (string name in new[] { null, "KEM_BankAssistant_0_(Clone)", "KEM_BankAssistant_9_banker",
                "KEM_BankAssistant_0_banker_unknown", "KEM_BankAssistant_x_banker", "banker" })
                Assert(BankAssistantTeleportVisuals.ExtractIdentityKey(name) == null, "invalid actor name " + name);
            Assert(!BankAssistantTeleportVisuals.TryResolveResourceFile("BANKER", out _), "identity keys are ordinal");

            var generic = NewActor("assistant");
            generic.AddComponent<SpriteRenderer>();
            byte[] easternPng = ReadEmbedded("KingdomEnhancedMod.fx_teleport_banker_eastern.png");
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(4, generic, Vector3.zero, Vector3.one, "banker_eastern"),
                "explicit key activates strip");
            Assert(ActiveEffects().All(effect => effect.sprite.texture.PngBytes.SequenceEqual(easternPng)),
                "explicit key uses authored eastern strip");
            BankAssistantTeleportVisuals.EndSlot(4);
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, generic, Vector3.zero, Vector3.one),
                "generic name falls back");
            Assert(ActiveEffects().All(effect => effect.sprite.texture.PngBytes.SequenceEqual(fallbackPng)),
                "unrecognized name keeps generic assistant strip");
            BankAssistantTeleportVisuals.EndSlot(0);
            Eq(0, KingdomEnhancedPlugin.Instance.LogSource.Warnings.Count, "no warnings");
        });
        Test("30 FPS production-order assistant reveal at F2", () => CheckProductionReveal(30));
        Test("60 FPS production-order assistant reveal at F2", () => CheckProductionReveal(60));
        Test("hard invalidation cancels the owned handles and restores the captured enabled value", () =>
        {
            var actor = NewActor("assistant");
            var renderer = actor.AddComponent<SpriteRenderer>();
            var other = NewActor("other");

            bool Run(GameObject currentActor, bool reserved, bool cleanup, bool inLayer, bool deactivate)
            {
                if (deactivate) actor.SetActive(false);
                BankAssistantTeleportVisuals.ValidateSlot(0, currentActor, reserved, cleanup, inLayer);
                if (deactivate) actor.SetActive(true);
                return true;
            }

            var cases = new (string Label, Func<bool> Run)[]
            {
                ("actor null", () => Run(null, false, false, true, false)),
                ("pointer mismatch", () => Run(other, false, false, true, false)),
                ("inactive actor", () => Run(actor, false, false, true, true)),
                ("outside current layer", () => Run(actor, false, false, false, false)),
                ("reserved for restock", () => Run(actor, true, false, true, false)),
                ("cleanup pending", () => Run(actor, false, true, true, false)),
            };
            foreach (var item in cases)
            {
                Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor,
                    new Vector3(1f, 0f, 0f), new Vector3(4f, 0f, 0f)), item.Label + ": started");
                Assert(!renderer.enabled, item.Label + ": hidden");
                item.Run();
                Assert(renderer.enabled, item.Label + ": restored");
                Assert(!BankAssistantTeleportVisuals.IsWaiting(0), item.Label + ": released");
                Eq(0, CoinCourierTeleportFx.ActiveCount, item.Label + ": handles cancelled");
            }
        });
        Test("a revealed pair stays owned through the residual window and cancels without touching others", () =>
        {
            var a = NewActor("assistant-a");
            var rendererA = a.AddComponent<SpriteRenderer>();
            var b = NewActor("assistant-b");
            var rendererB = b.AddComponent<SpriteRenderer>();
            CoinCourierFxHandle foreign = CoinCourierTeleportFx.Begin(new Vector3(-5f, 0f, 0f), Color.white, 1f, 1, 1);
            Assert(foreign.IsValid, "foreign effect started");

            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, a, Vector3.zero, new Vector3(3f, 0f, 0f)), "a started");
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(1, b, Vector3.zero, new Vector3(3f, 0f, 0f)), "b started");
            Eq(5, CoinCourierTeleportFx.ActiveCount, "foreign + two pairs");

            Time.time = 0.12f;
            BankAssistantTeleportVisuals.ValidateSlot(0, a, false, false, true);
            BankAssistantTeleportVisuals.ValidateSlot(1, b, false, false, true);
            Assert(rendererA.enabled && rendererB.enabled, "both revealed");
            Assert(!BankAssistantTeleportVisuals.IsWaiting(0) && !BankAssistantTeleportVisuals.IsWaiting(1), "waits over");
            Eq(5, CoinCourierTeleportFx.ActiveCount, "strips still playing in the residual window");

            Time.time = 0.18f;
            BankAssistantTeleportVisuals.EndSlot(0);
            Eq(3, CoinCourierTeleportFx.ActiveCount, "a's residual pair cancelled at .18s");
            Assert(rendererA.enabled, "a's renderer untouched by the residual cancel");
            BankAssistantTeleportVisuals.Forget(b.GetInstanceID());
            Eq(1, CoinCourierTeleportFx.ActiveCount, "b's residual pair cancelled by instance id");
            Assert(rendererB.enabled, "b's renderer untouched by the residual cancel");
            CoinCourierTeleportFx.Cancel(foreign);
            Eq(0, CoinCourierTeleportFx.ActiveCount, "the foreign handle still owned its slot");
        });
        Test("hard cleanup after the reveal never rewrites the renderer", () =>
        {
            var actor = NewActor("assistant");
            var renderer = actor.AddComponent<SpriteRenderer>();
            var cleanups = new (string Label, Action Run)[]
            {
                ("EndSlot", () => BankAssistantTeleportVisuals.EndSlot(0)),
                ("Forget", () => BankAssistantTeleportVisuals.Forget(actor.GetInstanceID())),
                ("reserved validation", () => BankAssistantTeleportVisuals.ValidateSlot(0, actor, true, false, true)),
            };
            foreach (var item in cleanups)
            {
                Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero,
                    new Vector3(3f, 0f, 0f)), item.Label + ": started");
                Time.time += 0.12f;
                BankAssistantTeleportVisuals.ValidateSlot(0, actor, false, false, true);
                Assert(renderer.enabled, item.Label + ": revealed");
                renderer.enabled = false;   // reveal 之后原生/他人改写
                Time.time += 0.06f;
                item.Run();
                Assert(!renderer.enabled, item.Label + ": post-reveal cleanup must not overwrite the renderer");
                Assert(!BankAssistantTeleportVisuals.IsWaiting(0), item.Label + ": released");
                Assert(!BankAssistantTeleportVisuals.NeedsValidation(0), item.Label + ": record closed");
                renderer.enabled = true;
            }
            Eq(0, CoinCourierTeleportFx.ActiveCount, "all owned pairs cancelled");
        });
        Test("failure at the second endpoint cancels the first and leaves the actor visible", () =>
        {
            var actor = NewActor("assistant");
            var renderer = actor.AddComponent<SpriteRenderer>();
            GameObject.FailPixelFxRendererAddAt = 2;
            Assert(!BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero,
                new Vector3(4f, 0f, 0f)), "partial pair rejected");
            Eq(2, GameObject.PixelFxRendererAdds, "both endpoint constructions attempted");
            Assert(renderer.enabled && !BankAssistantTeleportVisuals.IsWaiting(0)
                && !BankAssistantTeleportVisuals.NeedsValidation(0), "no hide or presentation record");
            Eq(0, CoinCourierTeleportFx.ActiveCount, "first endpoint cancelled");
            Eq(0, ActiveEffects().Length, "no enabled renderer from the partial pair");
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero,
                new Vector3(4f, 0f, 0f)) && !renderer.enabled, "recovers and hides only with both ends");
        });
        Test("a renderer exception fails open and warns once from the FX owner", () =>
        {
            var actor = NewActor("assistant");
            var renderer = actor.AddComponent<SpriteRenderer>();
            GameObject.FailPixelFxRendererAddAt = 1;
            Assert(!BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero,
                new Vector3(4f, 0f, 0f)), "exception path rejected");
            Assert(renderer.enabled && !BankAssistantTeleportVisuals.IsWaiting(0), "actor stays visible");
            var warnings = KingdomEnhancedPlugin.Instance.LogSource.Warnings;
            Eq(1, warnings.Count(w => w.Contains("[PixelFx]")), "FX owner warns once");
            Eq(0, warnings.Count(w => w.Contains("[BankAssistantTeleportVisuals]")), "no duplicate caller warning");
            Eq(0, ActiveEffects().Length, "no visible partial effect after the failure");
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero,
                new Vector3(4f, 0f, 0f)), "recovers with both ends");
        });
        Test("a repeated teleport cancels the previous pair and restores the value captured first", () =>
        {
            var actor = NewActor("assistant");
            var renderer = actor.AddComponent<SpriteRenderer>();
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero, new Vector3(3f, 0f, 0f)), "first");
            Eq(2, CoinCourierTeleportFx.ActiveCount, "first pair");
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, new Vector3(3f, 0f, 0f), new Vector3(6f, 0f, 0f)), "second");
            Eq(2, CoinCourierTeleportFx.ActiveCount, "the first pair was cancelled, not stacked");
            Assert(!renderer.enabled, "still hidden once");

            Time.time = 0.12f;
            BankAssistantTeleportVisuals.ValidateSlot(0, actor, false, false, true);
            Assert(renderer.enabled, "revealed after the second window");

            // 残影相重复传送：先取消上一对残影，再开始新一次。
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, new Vector3(6f, 0f, 0f), new Vector3(9f, 0f, 0f)), "third");
            Eq(2, CoinCourierTeleportFx.ActiveCount, "residual pair cancelled before the new pair");
            Assert(!renderer.enabled, "hidden again");
            Time.time = 0.24f;
            BankAssistantTeleportVisuals.ValidateSlot(0, actor, false, false, true);
            Assert(renderer.enabled, "third window revealed");

            // 原生本就不可见的角色：恢复捕获的原值 false，绝不无条件写 true。
            var actor2 = NewActor("assistant-invisible");
            var renderer2 = actor2.AddComponent<SpriteRenderer>();
            renderer2.enabled = false;
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(1, actor2, Vector3.zero, new Vector3(2f, 0f, 0f)), "started");
            Time.time = 0.52f;
            BankAssistantTeleportVisuals.ValidateSlot(1, actor2, false, false, true);
            Assert(!renderer2.enabled, "captured original false is preserved");
        });
        Test("ending a slot never touches another owner's effect", () =>
        {
            var actor = NewActor("assistant");
            actor.AddComponent<SpriteRenderer>();
            CoinCourierFxHandle foreign = CoinCourierTeleportFx.Begin(new Vector3(-5f, 0f, 0f), Color.white, 1f, 3, 9);
            Assert(foreign.IsValid, "foreign effect started");
            Eq(1, CoinCourierTeleportFx.ActiveCount, "foreign slot");

            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero, new Vector3(1f, 0f, 0f)), "presentation");
            Eq(3, CoinCourierTeleportFx.ActiveCount, "assistant pair added");
            BankAssistantTeleportVisuals.EndSlot(0);
            Eq(1, CoinCourierTeleportFx.ActiveCount, "only the assistant's pair ended");
            CoinCourierTeleportFx.Cancel(foreign);
            Eq(0, CoinCourierTeleportFx.ActiveCount, "the foreign handle still owns its slot");
        });
        Test("pool recycling forgets only the matching instance", () =>
        {
            var a = NewActor("assistant-a");
            var rendererA = a.AddComponent<SpriteRenderer>();
            var b = NewActor("assistant-b");
            var rendererB = b.AddComponent<SpriteRenderer>();
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, a, Vector3.zero, new Vector3(1f, 0f, 0f)), "a hidden");
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(1, b, Vector3.zero, new Vector3(1f, 0f, 0f)), "b hidden");
            Eq(4, CoinCourierTeleportFx.ActiveCount, "both pairs alive");

            BankAssistantTeleportVisuals.Forget(a.GetInstanceID());
            Assert(rendererA.enabled, "matching actor restored");
            Assert(!rendererB.enabled, "other actor untouched");
            Eq(2, CoinCourierTeleportFx.ActiveCount, "only the matching handles cancelled");
            Assert(!BankAssistantTeleportVisuals.IsWaiting(0), "slot 0 cleared");
            Assert(BankAssistantTeleportVisuals.IsWaiting(1), "slot 1 retained");

            BankAssistantTeleportVisuals.Forget(999999);
            Assert(BankAssistantTeleportVisuals.IsWaiting(1), "unknown instance id is a no-op");
            BankAssistantTeleportVisuals.EndSlot(1);
            Assert(rendererB.enabled, "b restored by its own end");
            Eq(0, CoinCourierTeleportFx.ActiveCount, "b handles cancelled");
        });
        Test("out-of-range slots are rejected without touching any state", () =>
        {
            var actor = NewActor("assistant");
            var renderer = actor.AddComponent<SpriteRenderer>();
            Assert(!BankAssistantTeleportVisuals.NotifyTeleport(-1, actor, Vector3.zero, Vector3.one), "negative index rejected");
            Assert(!BankAssistantTeleportVisuals.NotifyTeleport(9, actor, Vector3.zero, Vector3.one), "index 9 rejected");
            Assert(!BankAssistantTeleportVisuals.IsWaiting(-1) && !BankAssistantTeleportVisuals.IsWaiting(9), "no wait for invalid slots");
            BankAssistantTeleportVisuals.EndSlot(9);
            BankAssistantTeleportVisuals.ValidateSlot(9, actor, false, false, true);
            Assert(renderer.enabled, "renderer untouched");
            Eq(0, CoinCourierTeleportFx.ActiveCount, "no effects");
        });
        Test("an actor without a root SpriteRenderer stays native-visible and plays nothing", () =>
        {
            var actor = NewActor("assistant-no-renderer");
            Assert(!BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero, new Vector3(3f, 0f, 0f)), "rejected");
            Eq(0, CoinCourierTeleportFx.ActiveCount, "no effects");
            Assert(!BankAssistantTeleportVisuals.IsWaiting(0), "no wait");
        });
        Test("shared pool exhaustion fails open and recovers when two slots are freed", () =>
        {
            var actor = NewActor("assistant");
            var renderer = actor.AddComponent<SpriteRenderer>();
            var handles = Enumerable.Range(0, PixelFxPlayer.MaxSlots).Select(_ =>
                PixelFxPlayer.Play(PixelFxKind.TeleportGoblin, PixelFxChannel.Musket, Vector3.zero,
                    false, 0, 0, 0)).ToArray();
            Assert(handles.All(h => h.IsValid), "another channel fills the shared pool");
            Assert(!BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero,
                new Vector3(2f, 0f, 0f)), "begin fails at the shared cap");
            Assert(renderer.enabled && !BankAssistantTeleportVisuals.IsWaiting(0), "no hide or wait");
            Eq(PixelFxPlayer.MaxSlots, PixelFxPlayer.ActiveCount(PixelFxChannel.Musket), "no foreign slots replaced");
            PixelFxPlayer.Cancel(handles[0]);
            PixelFxPlayer.Cancel(handles[1]);
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero,
                new Vector3(2f, 0f, 0f)), "recovers");
            Assert(!renderer.enabled && BankAssistantTeleportVisuals.IsWaiting(0), "waits only with real effects");
        });
        Test("online suppression keeps every presentation path native-visible", () =>
        {
            var actor = NewActor("assistant");
            var renderer = actor.AddComponent<SpriteRenderer>();
            NetworkBigBoss.IsOnline = true;
            Assert(!BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero, new Vector3(4f, 0f, 0f)), "suppressed online");
            Eq(0, CoinCourierTeleportFx.ActiveCount, "zero FX online");
            Assert(renderer.enabled, "never hidden online");
            Assert(!BankAssistantTeleportVisuals.IsWaiting(0), "no delay online");
        });
        Test("a paused frame neither advances the strips nor closes the window", () =>
        {
            var actor = NewActor("assistant");
            var renderer = actor.AddComponent<SpriteRenderer>();
            Assert(BankAssistantTeleportVisuals.NotifyTeleport(0, actor, Vector3.zero, new Vector3(2f, 0f, 0f)), "started");
            var effect = ActiveEffects().First();
            Sprite before = effect.sprite;

            CoinCourierTeleportFx.TickForFrame(0f, 800001);
            Eq(2, CoinCourierTeleportFx.ActiveCount, "non-positive delta leaves effects alone");
            Assert(ReferenceEquals(effect.sprite, before), "sprite frame unchanged while paused");

            BankAssistantTeleportVisuals.ValidateSlot(0, actor, false, false, true);
            Assert(!renderer.enabled, "window stays open while game time does not advance");
        });
        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }
}
