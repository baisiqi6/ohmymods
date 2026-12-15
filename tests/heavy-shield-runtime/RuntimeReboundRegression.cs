using System;
using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;

// Host-boundary regression for the ApplyCollisionDamage rebound witness. It links the
// production combat/hook classes and drives the same Prefix -> ReceiveDamage -> native
// pause -> Postfix sequence through the real patch methods (Postfix is private, so the
// synthetic Harmony boundary is invoked by reflection). It does not qualify live game
// timing or actual interop wrapper behavior.
internal static class RuntimeReboundRegression
{
    private static Action<bool, string> _check;
    private static MethodInfo _postfix;
    private static MethodInfo _finalizer;
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;

    private static void Check(bool ok, string label) => _check(ok, label);

    internal static void Run(Action<bool, string> check)
    {
        _check = check;
        _postfix = typeof(HeavyShieldTrollImpact).GetMethod("Postfix", Hidden);
        _finalizer = typeof(HeavyShieldTrollImpact).GetMethod("Finalizer", Hidden);
        Console.WriteLine("rebound hook installed=" + (_postfix != null) + " finalizer=" + (_finalizer != null));

        FrontWall();
        RearFirstContactRedirectsToShieldAndRebounds();
        CloseEnemyHomeClampHoldsPosition();
        ProgressiveTrollContact();
        TrollPrefabRebound();
        PausedTrollCollisionRetiresIntent();
        UnrelatedTrollContactsSkipGameState();
        StealerAndRearCenter();
#if !ANDROID
        StealerPrefabMask();
#endif
        ChildRendererBarrierSelection();
        FrontContactAfterBlockUsesStoredShieldX();
        FrontWallEligibility();
        PositiveRight();
        PositiveLeft();
        WrongNativeDirection();
        FacingDiffersFromHomeSide();
        CompletedUnblockedScopeStaysConsumed();
        SameSecondSecondBlock();
        NestedScopes();
        TwoSequentialImpactsSameFrame();
        RearProtected();
        SpecialTroll();
#if (KTC_GAME_248 || KTC_GAME_250) && !ANDROID
        LurkerCollision();
#endif
#if !MONO
        RenumberedPauseBinding();
#endif
        FailureCases();
        Console.WriteLine("PASS HeavyShield rebound boundary: right/left replace, failures preserve native pause");
    }

#if !MONO
    private static void RenumberedPauseBinding()
    {
        Check(PauseMotionBinding.Resolve(typeof(Enemy)) == null, "absent PauseMotion fails closed");
        Check(PauseMotionBinding.Resolve(typeof(AmbiguousPauseOwner)) == null, "ambiguous PauseMotion fails closed");

        var binding = PauseMotionBinding.Resolve(typeof(Windows253Troll));
        var owner = new Windows253Troll();
        var routine = new Windows253Troll._PauseMotion_d__119 { __4__this = owner, __1__state = 1, duration = .25f };
        object pause = null;
        bool matched = binding != null && binding.TryMatch(routine, owner,
            (state, duration) => state == 1 && duration == .25f, out pause);
        Check(matched, "2.5.3 PauseMotion properties bind and match");
        if (!matched) return;

        binding.SetVelocity(pause, new Vector2(4f, -2f));
        Check(routine.velocityAfter.x == 4f && routine.velocityAfter.y == -2f, "2.5.3 PauseMotion velocity is rewritten");
    }

    private sealed class Windows253Troll : Enemy
    {
        internal class _PauseMotion_d__119 : Il2CppSystem.Collections.IEnumerator
        {
            public Windows253Troll __4__this { get; set; }
            public int __1__state { get; set; }
            public float duration { get; set; }
            public Vector2 velocityAfter { get; set; }
        }
    }

    private sealed class AmbiguousPauseOwner : Enemy
    {
        internal sealed class _PauseMotion_d__118 : Windows253Troll._PauseMotion_d__119 { }
        internal sealed class _PauseMotion_d__119 : Windows253Troll._PauseMotion_d__119 { }
    }
#endif

#if (KTC_GAME_248 || KTC_GAME_250) && !ANDROID
    private static void LurkerCollision()
    {
        var aim = typeof(HeavyShieldLurkerIntent).GetMethod("Prefix", Hidden);
        var impact = typeof(HeavyShieldLurkerImpact).GetMethod("Prefix", Hidden);
        var rebound = typeof(HeavyShieldLurkerImpact).GetMethod("Postfix", Hidden);
        foreach (var (recordIntent, matchingDamage, freshPause) in new[]
            { (true, true, true), (false, true, true), (true, false, true), (true, true, false) })
        {
            using var f = new Fixture();
            Prepare(f, "Lurker collision");
            var root = new GameObject("Lurker");
            root.transform.SetParent(Managers.Inst.world.gameLayer, false);
            root.transform.position = new(5.5f, 0);
            root.AddComponent<Damageable>();
            var lurker = root.AddComponent<Lurker>();
            lurker.Type = (EnemyType)14;
            lurker.knightBounceForce = new(2, 3);
            if (recordIntent)
            {
                object[] args = { lurker, f.Damage, null };
                aim.Invoke(null, args);
                HeavyShieldCombat.ExitCollisionIntent((int)args[2]);
            }
            var pause = new Lurker._PauseMotion_d__123
            { __4__this = lurker, __1__state = 1, duration = 1f / 15f, velocityAfter = new(2, 3) };
            if (!freshPause) lurker._pauseMotion = pause;
            object[] collision = { lurker, f.Damage, null };
            impact.Invoke(null, collision);
            using var witness = (IDisposable)collision[2];
            f.Damage.ReceiveDamage(1, root, matchingDamage ? lurker.damageSource : DamageSource.GreedProjectile);
            Check(f.Damage.NativeHits == 0, "collision and projectile damage stay blocked");
            lurker._pauseMotion = pause;
            rebound.Invoke(null, collision);
            float expectedX = recordIntent && matchingDamage && freshPause ? 3.6f : 2f;
            Check(Math.Abs(pause.velocityAfter.x - expectedX) < .0001f,
                "Lurker rebound rewrites only the fresh pause from a witnessed shield block");
        }
    }
#endif

    private static void PositiveRight()
    {
        using var f = new Fixture();
        Prepare(f, "right");
        var troll = TrollAt(5.5f);
        troll.transform.localScale = new Vector3(1.5f, -2f, 1f);
        troll.knightBounceForce = new Vector2(2f, 3f);
        var trollPosition = troll.transform.position;
        int trollPositionWrites = troll.transform.PositionWrites;
        var targetPosition = f.Go.transform.position;
        var trollScale = troll.transform.localScale;
        IDisposable state;
        var pause = BlockingImpact(f, troll, out state);
        using (state)
        {
            Check(f.Damage.NativeHits == 0, "right same-impact block holds");
            var native = pause.velocityAfter;
            bool installed = InvokePostfix(troll, f.Damage, state);
            if (!installed)
            {
                Check(SameBits(pause.velocityAfter.x, native.x) && SameBits(pause.velocityAfter.y, native.y),
                    "baseline without postfix leaves the native 0.8*velocity pause unchanged");
                Console.WriteLine("baseline rebound absent; native pause stays " + native.x + "," + native.y);
            }
            Check(installed, "ApplyCollisionDamage postfix installed");
            Check(HeavyShieldNativeHooks.Installed, "impact postfix is part of the installed hook set");
            Expect(pause, 5.4f, -6.9f, "right rebound uses stronger horizontal and signed vertical response");
            Check(pause.VectorWrites == 1, "right one vector write");
            Check(ReferenceEquals(troll._pauseMotion, pause), "right reuses native pause instance");
            Check(troll.PushCalls == 0 && troll.PauseCalls == 0 && troll.CoroutineCalls == 0,
                "right no OnPush/PauseMotion/StartCoroutine");
            Check(troll.transform.PositionWrites == trollPositionWrites
                && troll.transform.position.x == trollPosition.x && troll.transform.position.y == trollPosition.y
                && f.Go.transform.position.x == targetPosition.x && f.Go.transform.position.y == targetPosition.y
                && troll.transform.localScale.x == trollScale.x && troll.transform.localScale.y == trollScale.y,
                "right no transform or scale write");
            InvokePostfix(troll, f.Damage, state);
            Expect(pause, 5.4f, -6.9f, "right repeated postfix never multiplies again");
            Check(pause.VectorWrites == 1, "right repeated postfix zero writes");
        }
    }

    private static void PositiveLeft()
    {
        using var f = new Fixture(side: HeavyShieldQuota.Side.Left);
        Prepare(f, "left");
        var troll = TrollAt(-5.5f);
        troll.transform.localScale = new Vector3(1.5f, -2f, 1f);
        troll.knightBounceForce = new Vector2(-2f, 3f);
        IDisposable state;
        var pause = BlockingImpact(f, troll, out state);
        using (state)
        {
            Check(f.Damage.NativeHits == 0, "left same-impact block holds");
            Check(InvokePostfix(troll, f.Damage, state), "left postfix installed");
            Expect(pause, -5.4f, -6.9f, "left X leaves defender while Y keeps signed scale");
            Check(pause.VectorWrites == 1, "left one vector write");
        }
    }

    private static void WrongNativeDirection()
    {
        using var f = new Fixture();
        Prepare(f, "direction");
        var troll = TrollAt(5.5f);
        troll.transform.localScale = new Vector3(1.5f, -2f, 1f);
        // The witnessed front, not the sign of the native force, owns direction.
        troll.knightBounceForce = new Vector2(-2f, 3f);
        IDisposable state;
        var pause = BlockingImpact(f, troll, out state);
        using (state)
        {
            Check(InvokePostfix(troll, f.Damage, state), "direction postfix installed");
            Expect(pause, 5.4f, -6.9f, "inward native X is normalized to the shield front");
            Check(pause.VectorWrites == 1, "inward native vector normalized exactly once");
        }
    }

    private static void FacingDiffersFromHomeSide()
    {
        using var f = new Fixture(side: HeavyShieldQuota.Side.Left);
        Prepare(f, "turned shield");
        // The production SetFacing path is also used by repair and banner orders.
        var entries = (System.Collections.IDictionary)typeof(HeavyShieldRuntime)
            .GetField("Entries", Hidden).GetValue(null);
        var entry = entries[f.Handle.GoId];
        typeof(HeavyShieldRuntime).GetMethod("SetFacing", Hidden)
            .Invoke(null, new[] { entry, (object)1 });
        var troll = TrollAt(f.Go.transform.position.x + .5f);
        troll.knightBounceForce = new Vector2(2f, 3f);
        var pause = BlockingImpact(f, troll, out var state);
        using (state)
        {
            Check(f.Damage.NativeHits == 0, "turned left-side career blocks on its actual right-facing front");
            InvokePostfix(troll, f.Damage, state);
            Expect(pause, 3.6f, 3.45f, "successful contact direction owns rebound, not home side");
        }
    }

    private static void CompletedUnblockedScopeStaysConsumed()
    {
        using var f = new Fixture();
        Prepare(f, "late block");
        var troll = TrollAt(5.5f);
        troll.knightBounceForce = new Vector2(2f, 3f);
        HeavyShieldCombat.ObserveCollisionIntent(troll, f.Damage);
        using var scope = HeavyShieldCombat.EnterCollision(troll, f.Damage);
        InvokePostfix(troll, f.Damage, scope); // Normal return without a block ends this receipt.
        f.Damage.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        var pause = NativePause(troll);
        InvokePostfix(troll, f.Damage, scope);
        Check(f.Damage.NativeHits == 0 && pause.VectorWrites == 0,
            "completed unblocked receipt cannot acquire a late block and rebound");
    }

    private static void SameSecondSecondBlock()
    {
        using var f = new Fixture();
        Prepare(f, "same-second");
        var troll = TrollAt(5.5f);
        troll.knightBounceForce = new Vector2(2f, 3f);
        float now = Time.time;
        IDisposable first;
        var pause1 = BlockingImpact(f, troll, out first);
        using (first)
        {
            Check(f.Damage.NativeHits == 0, "same-second first block holds");
            Check(InvokePostfix(troll, f.Damage, first), "same-second first postfix installed");
            Expect(pause1, 3.6f, 3.45f, "same-second first rebound");
        }
        IDisposable second;
        var pause2 = BlockingImpact(f, troll, out second);
        using (second)
        {
            Check(Time.time == now, "same-second second impact keeps the same game time");
            Check(f.Damage.NativeHits == 0, "same-second second block holds without durability proof");
            Check(InvokePostfix(troll, f.Damage, second), "same-second second postfix installed");
            Expect(pause2, 3.6f, 3.45f, "same-second second rebound");
            int durability = State(f).Durability;
            if (HasNaturalSecondPolicy())
                Check(durability == HeavyShieldBlockPolicy.InitialDurability - 1,
                    "same-second second block stays free under the natural-second policy");
            else
                Console.WriteLine("B-only staging: natural-second policy absent; A+B durability assertion deferred");
        }
    }

    private static void NestedScopes()
    {
        using var f = new Fixture();
        Prepare(f, "nested");
        var troll = TrollAt(5.5f);
        troll.knightBounceForce = new Vector2(2f, 3f);
        HeavyShieldCombat.ObserveCollisionIntent(troll, f.Damage);
        var outer = HeavyShieldCombat.EnterCollision(troll, f.Damage);
        f.Damage.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        Check(f.Damage.NativeHits == 0, "nested outer block holds");
        var pause1 = NativePause(troll);
        HeavyShieldCombat.ObserveCollisionIntent(troll, f.Damage);
        var inner = HeavyShieldCombat.EnterCollision(troll, f.Damage);
        f.Damage.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        Check(f.Damage.NativeHits == 0, "nested inner block holds");
        var pause2 = NativePause(troll);
        using (inner)
        {
            Check(InvokePostfix(troll, f.Damage, inner), "nested inner postfix installed");
            Expect(pause2, 3.6f, 3.45f, "nested inner scope consumes its own witness");
            Check(pause1.VectorWrites == 0, "nested inner never borrows outer pause");
        }
        var pause3 = NativePause(troll);
        using (outer)
        {
            Check(InvokePostfix(troll, f.Damage, outer), "nested outer postfix installed");
            Expect(pause3, 3.6f, 3.45f, "nested outer scope consumes only its own witness");
            Check(pause2.VectorWrites == 1, "nested outer leaves inner pause untouched");
        }
    }

    private static void TwoSequentialImpactsSameFrame()
    {
        using var f = new Fixture();
        Prepare(f, "two impacts");
        var a = TrollAt(5.5f);
        var b = TrollAt(6.0f);
        a.knightBounceForce = new Vector2(2f, 3f);
        b.knightBounceForce = new Vector2(2f, 3f);
        float now = Time.time;
        IDisposable first;
        var pauseA = BlockingImpact(f, a, out first);
        using (first)
        {
            Check(InvokePostfix(a, f.Damage, first), "two-impact first postfix");
            Expect(pauseA, 3.6f, 3.45f, "two-impact first rebound");
        }
        IDisposable second;
        var pauseB = BlockingImpact(f, b, out second);
        using (second)
        {
            Check(Time.time == now, "two impacts remain in one frame time");
            Check(InvokePostfix(b, f.Damage, second), "two-impact second postfix");
            Expect(pauseB, 3.6f, 3.45f, "two-impact second rebound");
            Check(a.PushCalls + b.PushCalls + a.PauseCalls + b.PauseCalls + a.CoroutineCalls + b.CoroutineCalls == 0,
                "two impacts add no native calls");
        }
    }

    private static void RearProtected()
    {
        using var f = new Fixture();
        Prepare(f, "rear");
        var troll = TrollAt(2.5f);
        troll.knightBounceForce = new Vector2(2f, 3f);
        IDisposable state;
        var pause = BlockingImpact(f, troll, out state);
        using (state)
        {
            Check(f.Damage.NativeHits == 0, "rear hit protected independent of facing");
            InvokePostfix(troll, f.Damage, state);
            Expect(pause, -3.6f, 3.45f, "real rear hit rebounds away from the contact side");
            Check(troll.transform.position.x == 2.5f, "rear hit never teleports through the shield");
        }
    }

    private static void SpecialTroll()
    {
        using var f = new Fixture();
        Prepare(f, "special");
        var troll = TrollAt(5.5f);
        troll.Type = EnemyType.Boss;
        troll.knightBounceForce = new Vector2(2f, 3f);
        IDisposable state;
        var pause = BlockingImpact(f, troll, out state);
        using (state)
        {
            Check(f.Damage.NativeHits == 0, "special troll protected without a rebound ticket");
            InvokePostfix(troll, f.Damage, state);
            Check(pause.VectorWrites == 0, "special troll never rebounds");
        }
    }

    private static void FailureCases()
    {
        NoChange("null pause", (troll, _) => troll._pauseMotion = null);
        NoChange("foreign wrapper", (troll, _) => troll._pauseMotion = new Il2CppSystem.Collections.IEnumerator());
        NoChange("foreign owner", (troll, pause) => pause.__4__this = TrollAt(6.2f));
        NoChange("illegal state", (_, pause) => pause.__1__state = 2);
        NoChange("wrong state -1", (_, pause) => pause.__1__state = -1);
        NoChange("zero duration", (_, pause) => pause.duration = 0f);
        NoChange("nonfinite duration", (_, pause) => pause.duration = float.NaN);
        NoChange("nonfinite force", (troll, _) => troll.knightBounceForce = new Vector2(float.PositiveInfinity, 3f));
        NoChange("nonfinite force y", (troll, _) => troll.knightBounceForce = new Vector2(2f, float.NaN));
        NoChange("nonfinite scale y", (troll, _) => troll.transform.localScale = new Vector3(1f, float.PositiveInfinity));
        NoChange("nonfinite source x", (troll, _) => troll.transform.position = new Vector3(float.NaN, 0f));
        NoChange("dead source", (troll, _) => troll.GetComponent<Damageable>().isDead = true);

        // Arrow blocks never borrow the enclosing Troll scope's witness.
        {
            using var f = new Fixture();
            Prepare(f, "arrow");
            var troll = TrollAt(5.5f);
            HeavyShieldCombat.ObserveCollisionIntent(troll, f.Damage);
            var outer = HeavyShieldCombat.EnterCollision(troll, f.Damage);
            var shooter = new GameObject("enemy archer");
            f.Damage.ReceiveDamage(1, shooter, DamageSource.GreedProjectile);
            Check(f.Damage.NativeHits == 0, "arrow block is still a block");
            var pause = NativePause(troll);
            using (outer)
            {
                InvokePostfix(troll, f.Damage, outer);
                Check(pause.VectorWrites == 0, "arrow block never borrows outer Troll witness");
            }
        }

        // The entry pause pointer is the old native instance; no replacement means no write.
        {
            using var f = new Fixture();
            Prepare(f, "old pause");
            var troll = TrollAt(5.5f);
            var old = NativePause(troll);
            old.VectorWrites = 0;
            HeavyShieldCombat.ObserveCollisionIntent(troll, f.Damage);
            var state = HeavyShieldCombat.EnterCollision(troll, f.Damage);
            f.Damage.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
            Check(f.Damage.NativeHits == 0, "old-pause block holds");
            using (state)
            {
                InvokePostfix(troll, f.Damage, state);
                Check(old.VectorWrites == 0 && ReferenceEquals(troll._pauseMotion, old),
                    "unchanged entry pause is never rewritten");
            }
        }

        // Finalizer only disposes and preserves the original exception; no rebound in finally.
        {
            using var f = new Fixture();
            Prepare(f, "finalizer");
            var troll = TrollAt(5.5f);
            IDisposable state;
            var pause = BlockingImpact(f, troll, out state);
            var exception = new InvalidOperationException("controlled native failure");
            try
            {
                var returned = _finalizer == null ? null : (Exception)_finalizer.Invoke(null, new object[] { exception, state });
                Check(ReferenceEquals(returned, exception), "finalizer returns the original exception");
                InvokePostfix(troll, f.Damage, state);
                Check(pause.VectorWrites == 0, "exception finalizer never emits rebound");
            }
            finally { state.Dispose(); }
        }

        // Playback can stop after a successful block but before the native tail returns.
        {
            using var f = new Fixture();
            Prepare(f, "paused postfix");
            var troll = TrollAt(5.5f);
            troll.knightBounceForce = new(2f, 3f);
            var pause = BlockingImpact(f, troll, out var state);
            using (state)
            {
                Time.timeScale = 0f;
                try { InvokePostfix(troll, f.Damage, state); }
                finally { Time.timeScale = 1f; }
                InvokePostfix(troll, f.Damage, state);
                Check(pause.VectorWrites == 0, "non-playing postfix leaves the owned pause untouched and cannot replay");
            }
        }

        // Campaign generation change invalidates the prefix witness.
        {
            using var f = new Fixture();
            Prepare(f, "campaign");
            var troll = TrollAt(5.5f);
            IDisposable state;
            var pause = BlockingImpact(f, troll, out state);
            long generation = HeavyShieldIdentity.Generation;
            HeavyShieldIdentity.Generation++;
            try
            {
                using (state)
                {
                    InvokePostfix(troll, f.Damage, state);
                    Check(pause.VectorWrites == 0, "campaign generation change never rebounds");
                }
            }
            finally { HeavyShieldIdentity.Generation = generation; }
        }

        // Same-life proof fails after source/target pool life reuse.
        {
            using var f = new Fixture();
            Prepare(f, "source reuse");
            var troll = TrollAt(5.5f);
            IDisposable state;
            var pause = BlockingImpact(f, troll, out state);
            troll.gameObject.SetActive(false);
            troll.gameObject.SetActive(true);
            using (state)
            {
                InvokePostfix(troll, f.Damage, state);
                Check(pause.VectorWrites == 0, "reused source life never rebounds");
            }
        }
        {
            using var f = new Fixture();
            Prepare(f, "target reuse");
            var troll = TrollAt(5.5f);
            IDisposable state;
            var pause = BlockingImpact(f, troll, out state);
            f.Go.SetActive(false);
            f.Go.SetActive(true);
            using (state)
            {
                InvokePostfix(troll, f.Damage, state);
                Check(pause.VectorWrites == 0, "reused target life never rebounds");
            }
        }

    }

    private static void FrontWall()
    {
        foreach (int facing in new[] { -1, 1 })
        {
            using var f = new Fixture(side: facing < 0 ? HeavyShieldQuota.Side.Left : HeavyShieldQuota.Side.Right);
            Prepare(f, "471 front");
            float x = f.Go.transform.position.x, front = x + facing * .45f;
            var pike = new GameObject("rear Pikeman");
            pike.transform.SetParent(Managers.Inst.world.gameLayer, false);
            pike.transform.position = new(x - facing, 0);
            pike.AddComponent<Character>();
            var pikeDamage = pike.AddComponent<Damageable>();

            void Contact(Enemy enemy, Type hook, DamageSource kind)
            {
                var body = enemy.gameObject.AddComponent<Rigidbody2D>();
                body.velocity = new(-8 * facing, -2);
                enemy.transform.position = new(x - .25f * facing, .5f);
                Check(InvokeIntent(hook, enemy, f.Damage), "471 shield contact still enters native");
                Check(Near(enemy.transform.position.x, front) && body.velocity.x == 0 && body.velocity.y == -2,
                    "471 first contact clamps and removes inward X before native TryDamage");
                Check(!InvokeIntent(hook, enemy, pikeDamage), "471 rear contact cannot overwrite native collision target");
                var nativeTarget = enemy is Troll nativeTroll ? nativeTroll._collidingDamageable
#if KTC_GAME_248 || KTC_GAME_250
                    : ((Lurker)enemy)._collidingDamageable;
#else
                    : null;
#endif
                Check(nativeTarget == f.Damage, "471 original TryDamage still owns the exact shield target");
                var impact = HeavyShieldCombat.EnterCollision(enemy, f.Damage);
                using (impact)
                {
                    Check(impact is HeavyShieldCollisionScope, "471 rear contact preserved the shield impact ticket");
                    f.Damage.ReceiveDamage(1, enemy.gameObject, kind);
                    enemy.transform.position = new(x - .2f * facing, .5f); // native tail drift
                    if (enemy is Troll troll)
                    {
                        troll.knightBounceForce = new(0, 3);
                        var pause = NativePause(troll);
                        pause.__1__state = 0; pause.duration = .2f;
                        pause.velocityAfter = new(float.NaN, 1f);
                        pause.VectorWrites = 0;
                        InvokePostfix(troll, f.Damage, impact);
                        Expect(pause, 2.5f * facing, 3.45f, "471 over-center state 0 uses minimum outward speed");
                    }
#if KTC_GAME_248 || KTC_GAME_250
                    else if (enemy is Lurker lurker)
                    {
                        lurker.knightBounceForce = new(-2 * facing, 3);
                        var pause = new Lurker._PauseMotion_d__123
                        { __4__this = lurker, __1__state = 0, duration = .2f, velocityAfter = new(-6 * facing, 0) };
                        lurker._pauseMotion = pause;
                        typeof(HeavyShieldLurkerImpact).GetMethod("Postfix", Hidden)
                            .Invoke(null, new object[] { lurker, f.Damage, impact });
                        Check(Near(pause.velocityAfter.x, 3.6f * facing), "471 Lurker wrong-signed force rebounds out");
                    }
#endif
                    Check(Near(enemy.transform.position.x, front) && pikeDamage.Health == 10,
                        "471 completed collision stays in front before physics");
                }
            }

            Contact(TrollAt(x), typeof(HeavyShieldTrollIntent), DamageSource.Troll);
#if KTC_GAME_248 || KTC_GAME_250
            var lurkerRoot = new GameObject("Lurker");
            lurkerRoot.transform.SetParent(Managers.Inst.world.gameLayer, false);
            lurkerRoot.AddComponent<Damageable>();
            var lurker = lurkerRoot.AddComponent<Lurker>();
            lurker.Type = (EnemyType)14;
            Contact(lurker, typeof(HeavyShieldLurkerIntent), lurker.damageSource);
            // Exercise the per-instance match with a synthetic alternate melee kind,
            // independent of the prefab default and without a Troll component.
            lurker.damageSource = DamageSource.Ogre;
            lurker.transform.position = new(x - .25f * facing, 0);
            lurker.GetComponent<Rigidbody2D>().velocity = new(-8 * facing, 0);
            pikeDamage.ReceiveDamage(1, lurkerRoot, lurker.damageSource);
            Check(pikeDamage.NativeHits == 0 && Near(lurker.transform.position.x, front),
                "471 Lurker rear hit follows its actual melee source");
#endif
            var stealerRoot = new GameObject("CrownStealer");
            stealerRoot.transform.SetParent(Managers.Inst.world.gameLayer, false);
            stealerRoot.AddComponent<Damageable>();
            var stealer = stealerRoot.AddComponent<CrownStealer>();
            stealer.Type = EnemyType.Stealer;
            stealer.damageSource = DamageSource.Stealer; // prefab override
            var stealerBody = stealerRoot.AddComponent<Rigidbody2D>();
            foreach (var victim in new[] { f.Damage, pikeDamage })
            {
                stealerRoot.transform.position = new(x - .25f * facing, 0);
                stealerBody.velocity = new(-8 * facing, -.5f);
                victim.ReceiveDamage(1, stealerRoot, DamageSource.Stealer);
                Check(Near(stealerRoot.transform.position.x, front) && stealerBody.velocity.x * facing * .8f >= 2.5f
                    && stealerBody.velocity.y == -.5f && pikeDamage.Health == 10,
                    "471 Stealer native .8 tail pushes outward and covered Pikeman takes no damage");
            }
            Check(State(f).Durability == HeavyShieldBlockPolicy.InitialDurability - 1, "471 redirected hits share natural-second wear");

            var runner = TrollAt(x - .4f * facing);
            var runnerBody = runner.gameObject.AddComponent<Rigidbody2D>();
            runnerBody.velocity = new(-8 * facing, -.25f);
            f.Archer._enemyScanner.Rows = new[] { runner.gameObject };
            Managers.Inst.kingdom.Home = Math.Abs(x) + 4f;
            try
            {
                Step(f);
                Check(Near(runner.transform.position.x, front) && runnerBody.velocity.x * facing >= 0 && runnerBody.velocity.y == -.25f,
                    "471 scanner catches grounded overrun without damage callback and preserves vertical velocity");
                Check((f.Archer._mover._goalPosition - x) * facing <= .001f, "471 shield holds rather than walking through the enemy");
            }
            finally { Managers.Inst.kingdom.Home = 5f; }

            runner.transform.position = new(x - 1.4f * facing, 0);
            runnerBody.velocity = new(8 * facing, 0);
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), runner, pikeDamage), "471 rear approach keeps native intent");
            pikeDamage.ReceiveDamage(1, runner.gameObject, DamageSource.Troll);
            Check(pikeDamage.Health == 9 && Near(runner.transform.position.x, x - 1.4f * facing), "471 rear attack stays native");

            runner.transform.position = new(x - .25f * facing, 0);
            runnerBody.velocity = new(-8 * facing, 0);
            pikeDamage.ReceiveDamage(1, runner.gameObject, DamageSource.GreedProjectile);
            Check(pikeDamage.Health == 8 && Near(runner.transform.position.x, x - .25f * facing), "471 projectile stays native");

            NetworkBigBoss.HasWorldAuth = false;
            try
            {
                Check(InvokeIntent(typeof(HeavyShieldTrollIntent), runner, pikeDamage), "471 client intent stays native");
                pikeDamage.ReceiveDamage(1, runner.gameObject, DamageSource.Troll);
                Check(pikeDamage.Health == 7 && runnerBody.velocity.x == -8 * facing, "471 client world is untouched");
            }
            finally { NetworkBigBoss.HasWorldAuth = true; }
            Time.timeScale = 0;
            try
            {
                Check(InvokeIntent(typeof(HeavyShieldTrollIntent), runner, pikeDamage), "471 paused intent stays native");
                pikeDamage.ReceiveDamage(1, runner.gameObject, DamageSource.Troll);
                Check(pikeDamage.Health == 6 && runnerBody.velocity.x == -8 * facing, "471 paused world is untouched");
            }
            finally { Time.timeScale = 1; }
            f.Damage.isDead = true;
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), runner, pikeDamage), "471 dead shield is not a front wall");
            pikeDamage.ReceiveDamage(1, runner.gameObject, DamageSource.Troll);
            Check(pikeDamage.Health == 5 && runnerBody.velocity.x == -8 * facing, "471 dead shield cannot absorb rear hit");
        }
    }

    private static void CloseEnemyHomeClampHoldsPosition()
    {
        foreach (int facing in new[] { -1, 1 })
        {
            using var f = new Fixture(side: facing < 0 ? HeavyShieldQuota.Side.Left : HeavyShieldQuota.Side.Right);
            Prepare(f, "471 close-enemy clamp");
            float home = 4.75f * facing, postBack = home - facing * 1f;
            var ogre = TrollAt(postBack + facing * .2f);
            ogre.Type = EnemyType.Ogre;
            f.Archer._enemyScanner.Rows = new[] { ogre.gameObject };
            f.Go.transform.position = new(postBack, 0);
            Step(f);
            for (int i = 0; i < 6 && !HeavyShieldActorVisuals.GuardReady(f.Archer, f.Handle.Life, exactSelection: true); i++)
                Step(f);
            Check(HeavyShieldActorVisuals.GuardReady(f.Archer, f.Handle.Life, exactSelection: true),
                "471 close-enemy fixture settles guard ready");
            f.Go.transform.position = new(postBack, 0);
            Step(f);
            Check(Near(f.Archer._mover._goalPosition, postBack) && f.Archer._mover._goalSpeed == 0f,
                "471 close enemy at post edge holds current ground instead of retreating behind home - 1");

            float farBehind = home - facing * 2f;
            f.Go.transform.position = new(farBehind, 0);
            ogre.transform.position = new(farBehind + facing * 1.0f, 0);
            Step(f);
            Check(Near(f.Archer._mover._goalPosition, farBehind + facing * .3f),
                "471 shield approaching post stops 0.7 short of enemy instead of crossing through");
        }
    }

    private static void RearFirstContactRedirectsToShieldAndRebounds()
    {
        foreach (int facing in new[] { -1, 1 })
        {
            using var f = new Fixture(side: facing < 0 ? HeavyShieldQuota.Side.Left : HeavyShieldQuota.Side.Right);
            Prepare(f, "471 rear-first contact");
            float x = f.Go.transform.position.x, front = x + facing * HeavyShieldRuntime.ShieldFrontClearance;
            var pike = new GameObject("pikeman");
            pike.transform.SetParent(Managers.Inst.world.gameLayer, false);
            pike.transform.position = new(x - facing * .5f, 0f);
            pike.AddComponent<Character>();
            var pikeDamage = pike.AddComponent<Damageable>();

            var troll = TrollAt(x - facing * .25f);
            troll.knightBounceForce = new(-7f, 1f);
            var body = troll.gameObject.AddComponent<Rigidbody2D>();
            body.velocity = new(-8f * facing, -1f);
            // Pikeman TryDamage fires first with no prior shield target.
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, pikeDamage)
                && troll._collidingDamageable == f.Damage,
                "471 rear-first Troll contact redirects native TryDamage to the front shield");
            Check(Near(troll.transform.position.x, front) && body.velocity.x == 0f && body.velocity.y == -1f,
                "471 rear-first contact clamps front and halts inward motion");
            Check(!InvokeIntent(typeof(HeavyShieldTrollIntent), troll, pikeDamage)
                && troll._collidingDamageable == f.Damage,
                "471 duplicate rear overlap keeps the redirected shield target untouched");

            var impact = HeavyShieldCombat.EnterCollision(troll, f.Damage);
            using (impact)
            {
                Check(impact is HeavyShieldCollisionScope, "471 redirected Troll contact opens rebound scope");
                f.Damage.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
                var pause = NativePause(troll);
                InvokePostfix(troll, f.Damage, impact);
                Expect(pause, 12.6f * facing, 1.15f, "471 rear-first Troll contact rebounds outward at full shield strength");
                Check(f.Damage.NativeHits == 0 && pikeDamage.Health == 10
                    && State(f).Durability == HeavyShieldBlockPolicy.InitialDurability - 1,
                    "471 rear-first Troll contact blocks without harming Pikeman and consumes normal shield wear");
            }

#if (KTC_GAME_248 || KTC_GAME_250) && !ANDROID
            var lurkerRoot = new GameObject("LurkerRearFirst");
            lurkerRoot.transform.SetParent(Managers.Inst.world.gameLayer, false);
            lurkerRoot.transform.position = new(x - facing * .25f, 0f);
            lurkerRoot.AddComponent<Damageable>();
            var lurker = lurkerRoot.AddComponent<Lurker>();
            lurker.Type = (EnemyType)14;
            lurker.knightBounceForce = new(-7f, 1f);
            var lurkerBody = lurkerRoot.AddComponent<Rigidbody2D>();
            lurkerBody.velocity = new(-8f * facing, -1f);
            Check(InvokeIntent(typeof(HeavyShieldLurkerIntent), lurker, pikeDamage)
                && lurker._collidingDamageable == f.Damage,
                "471 rear-first Lurker contact redirects native TryDamage to the front shield");
            Check(!InvokeIntent(typeof(HeavyShieldLurkerIntent), lurker, pikeDamage)
                && lurker._collidingDamageable == f.Damage,
                "471 duplicate rear Lurker overlap preserves redirected shield target");
            object[] lurkerCollision = { lurker, f.Damage, null };
            typeof(HeavyShieldLurkerImpact).GetMethod("Prefix", Hidden).Invoke(null, lurkerCollision);
            using var lurkerScope = (IDisposable)lurkerCollision[2];
            Check(lurkerScope is HeavyShieldCollisionScope, "471 redirected Lurker contact opens rebound scope");
            f.Damage.ReceiveDamage(1, lurkerRoot, lurker.damageSource);
            var lp = new Lurker._PauseMotion_d__123
            { __4__this = lurker, __1__state = 1, duration = 1f / 15f, velocityAfter = new(-6f * facing, 0f) };
            lurker._pauseMotion = lp;
            typeof(HeavyShieldLurkerImpact).GetMethod("Postfix", Hidden).Invoke(null, lurkerCollision);
            Check(Near(lp.velocityAfter.x, 12.6f * facing) && Near(lp.velocityAfter.y, 1.15f),
                "471 rear-first Lurker contact rebounds outward at full shield strength");
#endif
        }
    }

    private static void ProgressiveTrollContact()
    {
        foreach (int facing in new[] { -1, 1 })
        {
            using var f = new Fixture(side: facing < 0 ? HeavyShieldQuota.Side.Left : HeavyShieldQuota.Side.Right);
            Prepare(f, "471 progressive Troll contact");
            float x = f.Go.transform.position.x, front = x + facing * HeavyShieldRuntime.ShieldFrontClearance;
            var troll = TrollAt(x + .6f * facing);
            var body = troll.gameObject.AddComponent<Rigidbody2D>();
            body.velocity = new(-8 * facing, -.5f);
            troll.knightBounceForce = new(2 * facing, 3);
            f.Archer._enemyScanner.Rows = new[] { troll.gameObject };
            int durability = State(f).Durability;

            foreach (float depth in new[] { .6f, .4f, .27f })
            {
                troll.transform.position = new(x + depth * facing, 0);
                Step(f);
                Check(Near(troll.transform.position.x, x + depth * facing) && body.velocity.x == -8 * facing,
                    $"471 Drive leaves incoming Troll at depth {depth} to reach the native trigger");
                Check(troll._collidingDamageable == null && State(f).Durability == durability,
                    "471 scanning alone does not select a native victim or consume shield durability");
            }

            // The simulated motion has reached the Archer/Troll trigger overlap (0.28125).
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, f.Damage) && troll._collidingDamageable == f.Damage,
                "471 first trigger contact selects the shield in native TryDamage");
            object[] args = { troll, f.Damage, null };
            typeof(HeavyShieldTrollImpact).GetMethod("Prefix", Hidden).Invoke(null, args);
            var state = (IDisposable)args[2];
            try
            {
                troll.ApplyCollisionDamage(f.Damage);
                Check(InvokePostfix(troll, f.Damage, state), "471 native Troll impact runs the rebound postfix");
                var pause = (TrollPauseMotion)troll._pauseMotion;
                float outward = pause.velocityAfter.x * facing;
                Check(State(f).Durability == durability - 1 && f.Damage.NativeHits == 0,
                    "471 first native Troll impact consumes one durability and blocks HP damage");
                Check(Near(troll.transform.position.x, front) && body.velocity.x == 0 && body.velocity.y == -.5f
                    && pause.VectorWrites == 1 && outward >= 3.6f && outward <= 5.4f,
                    "471 first native Troll impact clamps to the front and schedules an outward rebound");
            }
            finally { _finalizer.Invoke(null, new object[] { null, state }); }
        }
    }

    private static void TrollPrefabRebound()
    {
        foreach (var (facing, scale, depth) in new[]
        {
            (1, Vector3.one, .27f),
            (-1, new Vector3(-1f, 1f, 1f), .27f),
            (1, new Vector3(-1f, 1f, 1f), -.25f),
            (-1, Vector3.one, -.25f),
        })
        {
            using var f = new Fixture(side: facing < 0 ? HeavyShieldQuota.Side.Left : HeavyShieldQuota.Side.Right);
            string label = $"471 Mac 2.4.0 Troll prefab facing {facing}, scale {scale.x}, depth {depth}";
            Prepare(f, label);
            float x = f.Go.transform.position.x;
            var troll = TrollAt(x + depth * facing);
            troll.knightBounceForce = new Vector2(-7f, 1f);
            troll.transform.localScale = scale;
            var body = troll.gameObject.AddComponent<Rigidbody2D>();
            body.velocity = new Vector2(-8f * facing, -.5f);
            int durability = State(f).Durability;

            // Simulate the first OnTriggerEnter2D dispatch to native TryDamage.
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, f.Damage) && troll._collidingDamageable == f.Damage,
                label + " selects the shield on first overlap");
            object[] args = { troll, f.Damage, null };
            typeof(HeavyShieldTrollImpact).GetMethod("Prefix", Hidden).Invoke(null, args);
            var state = (IDisposable)args[2];
            try
            {
                troll.ApplyCollisionDamage(f.Damage);
                Check(InvokePostfix(troll, f.Damage, state), label + " runs the native impact postfix");
                var pause = (TrollPauseMotion)troll._pauseMotion;
                Expect(pause, 12.6f * facing, 1.15f, label + " rebounds outward above the vanilla knight range");
                Check(pause.VectorWrites == 1 && Near(troll.transform.position.x, x + facing * HeavyShieldRuntime.ShieldFrontClearance),
                    label + " sets the native pause once and clamps position to the shield front");
                Check(State(f).Durability == durability - 1 && f.Damage.NativeHits == 0,
                    label + " blocks HP damage and spends exactly one durability");
            }
            finally { _finalizer.Invoke(null, new object[] { null, state }); }
        }
    }

    private static void PausedTrollCollisionRetiresIntent()
    {
        using var f = new Fixture();
        Prepare(f, "471 paused collision ticket");
        var troll = TrollAt(f.Go.transform.position.x + .27f);
        foreach (bool applyCollision in new[] { true, false })
        {
            string ingress = applyCollision ? "ApplyCollisionDamage" : "TryDamage";
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, f.Damage)
                && troll._collidingDamageable == f.Damage, $"471 records a shield intent before paused {ingress}");
            float timeScale = Time.timeScale;
            Time.timeScale = 0f;
            try
            {
                if (applyCollision)
                {
                    using var paused = HeavyShieldCombat.EnterCollision(troll, f.Damage);
                    Check(paused is not HeavyShieldCollisionScope, "471 paused impact cannot use the witness");
                }
                else
                {
                    Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, f.Damage),
                        "471 paused shield TryDamage stays native");
                }
            }
            finally { Time.timeScale = timeScale; }

            using (var resumed = HeavyShieldCombat.EnterCollision(troll, f.Damage))
                Check(resumed is not HeavyShieldCollisionScope, $"471 paused {ingress} retires the pre-pause witness");
        }
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, f.Damage), "471 fresh TryDamage stays native after resume");
        using var fresh = HeavyShieldCombat.EnterCollision(troll, f.Damage);
        Check(fresh is HeavyShieldCollisionScope, "471 only a fresh shield intent authorizes the resumed impact");
    }

    private static void UnrelatedTrollContactsSkipGameState()
    {
        using var f = new Fixture();
        Prepare(f, "471 game state reads");
        float x = f.Go.transform.position.x;
        var pending = TrollAt(x + .27f);
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), pending, f.Damage), "471 records a pending shield collision");

        var troll = TrollAt(x - .25f);
        troll.gameObject.AddComponent<Rigidbody2D>().velocity = new Vector2(-8f, 0f);
        var wall = new GameObject("wall");
        wall.transform.SetParent(Managers.Inst.world.gameLayer, false);
        wall.transform.position = new(x - .5f, 0f);
        var wallDamage = wall.AddComponent<Damageable>();
        var ally = new GameObject("distant ally");
        ally.transform.SetParent(Managers.Inst.world.gameLayer, false);
        ally.transform.position = new(x - 12f, 0f);
        ally.AddComponent<Character>();
        var allyDamage = ally.AddComponent<Damageable>();
        var unboundDamage = new Damageable();

        var game = Managers.Inst.game;
        game.StateReads = 0;
        for (int i = 0; i < 3; i++)
        {
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, wallDamage), "471 wall overlap reaches native TryDamage");
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, allyDamage), "471 distant ally overlap reaches native TryDamage");
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, unboundDamage), "471 unbound target reaches native TryDamage");
        }
        ally.transform.position = new(x - .5f, 1.5f);
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, allyDamage), "471 rear overlap outside the height window stays native");
        troll.transform.position = new(x - .25f, 1.5f);
        Check(!HeavyShieldRuntime.TryFrontContact(troll, f.Damage, true, out _), "471 direct contact outside the height window is rejected");
        troll.transform.position = new(x - .25f, 0f);
        Check(game.StateReads == 0, $"471 unrelated TryDamage contacts skip Game.state (read {game.StateReads} times)");
        using (var impact = HeavyShieldCombat.EnterCollision(pending, f.Damage))
            Check(impact is HeavyShieldCollisionScope, "471 unrelated contacts preserve the pending impact witness");

        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), pending, f.Damage), "471 records the shield target again");
        game.StateReads = 0;
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), pending, null) && game.StateReads == 0,
            "471 null target reaches native TryDamage without reading Game.state");
        using (var impact = HeavyShieldCombat.EnterCollision(pending, f.Damage))
            Check(impact is not HeavyShieldCollisionScope, "471 target replacement retires the same Troll's stale witness");

        ally.transform.position = new(x - .5f, 0f);
        Check(HeavyShieldRuntime.TryFrontContact(troll.gameObject, allyDamage, false, out _)
            && HeavyShieldRuntime.TryFrontContact(troll.gameObject, f.Damage, true, out _),
            "471 near rear and direct contacts are valid while playing");
        float timeScale = Time.timeScale;
        Time.timeScale = 0f;
        try
        {
            game.StateReads = 0;
            Check(!HeavyShieldRuntime.TryFrontContact(troll.gameObject, allyDamage, false, out _), "471 paused rear contact is rejected");
            Check(!HeavyShieldRuntime.TryFrontContact(troll.gameObject, f.Damage, true, out _), "471 paused direct contact is rejected");
            Check(game.StateReads == 0, "471 pause check skips Game.state");
        }
        finally { Time.timeScale = timeScale; }

        troll.transform.position = new(x + .3f, 0f);
        wallDamage.gameObject.transform.position = new(x - .5f, 0f);
        game.StateReads = 0;
        Check(!HeavyShieldRuntime.TryFrontContact(troll.gameObject, wallDamage, false, out _) && game.StateReads == 0,
            "471 nearby wall behind shield skips Game.state");
        troll.transform.position = new(x + 12f, 0f);
        game.StateReads = 0;
        Check(!HeavyShieldRuntime.TryFrontContact(troll.gameObject, f.Damage, true, out _) && game.StateReads == 0,
            "471 far direct hit stays outside front reach and skips Game.state");

        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), pending, f.Damage), "471 records shield target before paused detach");
        Time.timeScale = 0f;
        try
        {
            Check(HeavyShieldRuntime.DetachCarrier(f.Handle), "471 detaches shield while paused");
            HeavyShieldRuntime.Tick();
            Check(!HeavyShieldRuntime.HasActiveBarriers, "471 no active barrier remains while paused");
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), pending, null),
                "471 null target while paused & detached reaches native TryDamage");
        }
        finally { Time.timeScale = timeScale; }
        using var f2 = new Fixture();
        Prepare(f2, "471 backup shield");
        using (var resumed = HeavyShieldCombat.EnterCollision(pending, f.Damage))
            Check(resumed is not HeavyShieldCollisionScope, "471 detached-while-paused stale ticket is retired before re-attach");
    }

    internal static void PausedEmptyLedgerRetiresIntent(Action<bool, string> check)
    {
        _check = check;
        Check(!HeavyShieldRuntime.HasActiveEntries, "471 empty ledger prerequisite");
        using var f = new Fixture();
        Prepare(f, "471 empty-ledger paused detach");
        var troll = TrollAt(f.Go.transform.position.x + .27f);
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, f.Damage), "471 records ticket before empty-ledger detach");
        float timeScale = Time.timeScale;
        Time.timeScale = 0f;
        try
        {
            Check(HeavyShieldRuntime.DetachCarrier(f.Handle) && !HeavyShieldRuntime.HasActiveEntries,
                "471 detaches last shield into empty ledger while paused");
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, null),
                "471 null target retires ticket cleanly in paused empty ledger");
        }
        finally { Time.timeScale = timeScale; }
        using var f2 = new Fixture();
        Prepare(f2, "471 empty-ledger backup shield");
        using (var resumed = HeavyShieldCombat.EnterCollision(troll, f.Damage))
            Check(resumed is not HeavyShieldCollisionScope, "471 empty-ledger detached-while-paused stale ticket is retired before re-attach");
        troll.gameObject.SetActive(false);
    }

    private static void StealerAndRearCenter()
    {
        foreach (int facing in new[] { -1, 1 })
        {
            using var f = new Fixture(side: facing < 0 ? HeavyShieldQuota.Side.Left : HeavyShieldQuota.Side.Right);
            Prepare(f, "471 Stealer front");
            float x = f.Go.transform.position.x, front = x + facing * .45f;
            var pike = new GameObject("rear Pikeman");
            pike.transform.SetParent(Managers.Inst.world.gameLayer, false);
            pike.transform.position = new(x - facing, 0);
            pike.AddComponent<Character>();
            var pikeDamage = pike.AddComponent<Damageable>();
            var stealerRoot = new GameObject("CrownStealer");
            stealerRoot.transform.SetParent(Managers.Inst.world.gameLayer, false);
            stealerRoot.AddComponent<Damageable>();
            var stealer = stealerRoot.AddComponent<CrownStealer>();
            stealer.Type = EnemyType.Stealer;
            var body = stealerRoot.AddComponent<Rigidbody2D>();
            void Approach(float depth)
            {
                stealerRoot.transform.position = new(x + depth * facing, 0);
                body.velocity = new(-8 * facing, -.5f);
            }

#if !ANDROID
            stealer._mover = stealerRoot.AddComponent<Mover>();
            Approach(-.25f);
            Check(InvokeStealerHook("HeavyShieldStealerIntent", stealer, f.Damage, () => stealer.TryDamage(f.Damage))
                && stealer._collidingDamageable == f.Damage && Near(stealerRoot.transform.position.x, front)
                && body.velocity.x == 0 && body.velocity.y == -.5f && stealer._mover.PauseCalls == 0,
                "471 Stealer shield TryDamage stays native after stopping");
            Approach(-1.1f);
            Check(!InvokeStealerHook("HeavyShieldStealerIntent", stealer, pikeDamage, () => stealer.TryDamage(pikeDamage))
                && stealer._collidingDamageable == f.Damage && Near(stealerRoot.transform.position.x, front)
                && body.velocity.x * facing >= 3.125f && body.velocity.y == -.5f && stealer._mover.PauseCalls == 1,
                "471 Stealer rear TryDamage preserves shield target and pushes with a pause");

            var shieldCollider = f.Go.AddComponent<Collider2D>();
            var pikeHitbox = new GameObject("rear Pikeman child hitbox");
            pikeHitbox.transform.SetParent(pike.transform, false);
            var pikeCollider = pikeHitbox.AddComponent<Collider2D>();
            stealer._collidingDamageable = null;
            Approach(-.25f);
            Check(InvokeStealerHook("HeavyShieldStealerTrigger", stealer, shieldCollider, () => stealer.OnTriggerEnter2D(shieldCollider))
                && stealer._collidingDamageable == f.Damage && Near(stealerRoot.transform.position.x, front)
                && body.velocity.x == 0 && body.velocity.y == -.5f && stealer._mover.PauseCalls == 1,
                "471 Stealer shield trigger stays native after stopping");
            Approach(-1.1f);
            Check(!InvokeStealerHook("HeavyShieldStealerTrigger", stealer, pikeCollider, () => stealer.OnTriggerEnter2D(pikeCollider))
                && stealer._collidingDamageable == f.Damage && Near(stealerRoot.transform.position.x, front)
                && body.velocity.x * facing >= 3.125f && body.velocity.y == -.5f && stealer._mover.PauseCalls == 2,
                "471 Stealer rear child trigger preserves shield target and pushes with a pause");

            var loot = new GameObject("loot trigger");
            loot.transform.SetParent(Managers.Inst.world.gameLayer, false);
            loot.transform.position = pike.transform.position;
            loot.AddComponent<Character>(); // would be in the rear-rank zone if it had Damageable
            var lootCollider = loot.AddComponent<Collider2D>();
            Approach(-1.1f);
            Check(InvokeStealerHook("HeavyShieldStealerTrigger", stealer, lootCollider, () => stealer.OnTriggerEnter2D(lootCollider))
                && stealer._collidingDamageable == f.Damage && Near(stealerRoot.transform.position.x, x - 1.1f * facing)
                && body.velocity.x == -8 * facing && stealer._mover.PauseCalls == 2,
                "471 Stealer non-Damageable trigger stays native without a stop");
#endif

            Check(stealer.damageSource == DamageSource.Troll, "471 Stealer uses the native constructor default");
            foreach (var victim in new[] { f.Damage, pikeDamage })
            {
                Approach(victim == f.Damage ? -.25f : -1.1f);
                victim.ReceiveDamage(1, stealerRoot, stealer.damageSource);
                Check(victim.NativeCalls == 0 && Near(stealerRoot.transform.position.x, front)
                    && body.velocity.x * facing * .8f >= 2.5f && body.velocity.y == -.5f,
                    "471 default Stealer source blocks direct and past-center damage with outward push");
            }
            var troll = TrollAt(x - 1.1f * facing);
            var trollBody = troll.gameObject.AddComponent<Rigidbody2D>();
            trollBody.velocity = new(-8 * facing, 0);
            pikeDamage.ReceiveDamage(1, troll.gameObject, troll.damageSource);
            Check(pikeDamage.NativeCalls == 0 && Near(troll.transform.position.x, front)
                && trollBody.velocity.x * facing >= 2.5f, "471 Troll past rear center is blocked and pushed outward");

            Approach(-1.5f); // still within OverrunDepth, but beyond the rear victim margin
            pikeDamage.ReceiveDamage(1, stealerRoot, stealer.damageSource);
            Check(pikeDamage.NativeCalls == 1 && Near(stealerRoot.transform.position.x, x - 1.5f * facing)
                && body.velocity.x == -8 * facing, "471 outside victim margin leaves damage native");
        }
    }

#if !ANDROID
    private static void StealerPrefabMask()
    {
        foreach (int facing in new[] { -1, 1 })
        {
            using var f = new Fixture(side: facing < 0 ? HeavyShieldQuota.Side.Left : HeavyShieldQuota.Side.Right);
            Prepare(f, "471 Stealer prefab mask");
            float x = f.Go.transform.position.x, front = x + facing * HeavyShieldRuntime.ShieldFrontClearance;
            f.Damage.DamagedByMask = (DamageSource)239657;
            var shieldCollider = f.Go.AddComponent<Collider2D>();
            var pike = new GameObject("rear Pikeman");
            pike.transform.SetParent(Managers.Inst.world.gameLayer, false);
            pike.transform.position = new(x - facing, 0);
            pike.AddComponent<Character>();
            var pikeDamage = pike.AddComponent<Damageable>();
            pikeDamage.DamagedByMask = (DamageSource)239657;
            var pikeCollider = pike.AddComponent<Collider2D>();
            var pickupCollider = new GameObject("coin trigger").AddComponent<Collider2D>();
            var stealerRoot = new GameObject("CrownStealer prefab");
            stealerRoot.transform.SetParent(Managers.Inst.world.gameLayer, false);
            stealerRoot.AddComponent<Damageable>();
            var stealer = stealerRoot.AddComponent<CrownStealer>();
            stealer.Type = EnemyType.Stealer;
            stealer.damageSource = DamageSource.Stealer;
            stealer._mover = stealerRoot.AddComponent<Mover>();
            var body = stealerRoot.AddComponent<Rigidbody2D>();
            Check(!f.Damage.IsDamagedBy(stealer.damageSource) && !pikeDamage.IsDamagedBy(stealer.damageSource),
                "471 prefab masks reject Stealer as a native damage source for both soldiers");

            void Approach(float depth)
            {
                stealerRoot.transform.position = new(x + depth * facing, 0);
                body.velocity = new(-8 * facing, -.5f);
            }

            var cases = new (string Hook, object Target, Action Native, bool Shield)[]
            {
                ("HeavyShieldStealerTrigger", shieldCollider, () => stealer.OnTriggerEnter2D(shieldCollider), true),
                ("HeavyShieldStealerTrigger", pikeCollider, () => stealer.OnTriggerEnter2D(pikeCollider), false),
                ("HeavyShieldStealerIntent", f.Damage, () => stealer.TryDamage(f.Damage), true),
                ("HeavyShieldStealerIntent", pikeDamage, () => stealer.TryDamage(pikeDamage), false),
            };
            for (int i = 0; i < cases.Length; i++)
            {
                var (hook, target, native, shield) = cases[i];
                Approach(shield ? .2f : -1.1f);
                Check(InvokeStealerHook(hook, stealer, target, native) == shield && stealer._collidingDamageable == null,
                    $"471 prefab {hook} for {(shield ? "shield" : "rear rank")} does not set a native damage target");
                Check(Near(stealerRoot.transform.position.x, front) && body.velocity.x * facing >= 3.125f
                    && body.velocity.y == -.5f && stealer._mover.PauseCalls == i + 1
                    && Near(stealer._mover.LastPauseTimeout, .35f),
                    "471 prefab Stealer is pushed off the front and its Mover is paused despite the native mask rejection");
            }

            Approach(-1.1f);
            bool nativePickup = false;
            Check(InvokeStealerHook("HeavyShieldStealerTrigger", stealer, pickupCollider,
                    () => { nativePickup = true; stealer.OnTriggerEnter2D(pickupCollider); }) && nativePickup
                && stealer._collidingDamageable == null && Near(stealerRoot.transform.position.x, x - 1.1f * facing)
                && body.velocity.x == -8 * facing && stealer._mover.PauseCalls == cases.Length,
                "471 prefab non-Damageable pickup runs native without a clamp or extra pause");
        }
    }

    private static bool InvokeStealerHook(string name, CrownStealer stealer, object target, Action original)
    {
        var hook = typeof(HeavyShieldCombat).Assembly.GetType("KingdomEnhancedMod." + name);
        bool runOriginal = hook == null || (bool)hook.GetMethod("Prefix", Hidden).Invoke(null, new[] { stealer, target });
        try { if (runOriginal) original(); }
        finally { hook?.GetMethod("Finalizer", Hidden).Invoke(null, new object[] { null }); }
        return runOriginal;
    }
#endif

    private static void ChildRendererBarrierSelection()
    {
        using var f = new Fixture();
        f.Go.Components.Remove(typeof(SpriteRenderer));
        var earlier = new GameObject("initially inactive sprite sibling");
        earlier.transform.SetParent(f.Go.transform, false);
        earlier.AddComponent<SpriteRenderer>();
        earlier.SetActive(false);
        var child = new GameObject("native shield sprite child");
        child.transform.SetParent(f.Go.transform, false);
        f.Archer._spriteRenderer = child.AddComponent<SpriteRenderer>();
        Prepare(f, "471 child renderer");

        var enemy = TrollAt(0);
        enemy.Type = EnemyType.Stealer; // an overrun candidate that cannot start a bash
        var body = enemy.gameObject.AddComponent<Rigidbody2D>();
        f.Archer._enemyScanner.Rows = new[] { enemy.gameObject };
        float x = f.Go.transform.position.x;
        int scans = GameObject.SpriteHierarchyLookups;
        for (int i = 0; i < 3; i++)
        {
            enemy.transform.position = new(x - .4f, 0);
            body.velocity = new(-8, 0);
            Step(f);
            Check(Near(enemy.transform.position.x, x + .45f) && body.velocity.x == 0,
                "471 Drive scans and catches the overrun with a child renderer on consecutive frames");
        }
#if IL2CPP && !ANDROID
        Check(GameObject.SpriteHierarchyLookups <= scans + 1, "471 Drive reuses the cached child selection across frames");
#else
        // The host build uses the compatibility renderer lookup, which has no child cache.
        // Verify the actual compiled call-site flags instead of simulating a cache in the stub.
        var runtime = typeof(HeavyShieldRuntime);
        int barrier = runtime.GetMethod("IsFrontBarrier", Hidden).MetadataToken;
        bool CallsBarrierWith(MethodInfo method, bool exact)
        {
            byte[] il = method.GetMethodBody().GetILAsByteArray();
            for (int i = 1; i + 4 < il.Length; i++)
                if (il[i] == 0x28 && il[i - 1] == (exact ? 0x17 : 0x16) // call after ldc.i4.1 or ldc.i4.0
                    && BitConverter.ToInt32(il, i + 1) == barrier) return true;
            return false;
        }
        Check(CallsBarrierWith(runtime.GetMethod("Drive", Hidden), exact: false)
            && CallsBarrierWith(runtime.GetMethod("TryFrontContactCore", Hidden), exact: true)
            && CallsBarrierWith(runtime.GetMethod("TryRearContact", Hidden), exact: true)
            && CallsBarrierWith(typeof(HeavyShieldRuntime.FrontContact).GetMethod("Stop", BindingFlags.NonPublic | BindingFlags.Instance), exact: true),
            "471 Drive uses cached selection while front/rear contacts and post-block commit require exact selection");
#endif

        earlier.SetActive(true); // change selection after the scan, while the original child stays live
        try
        {
            scans = GameObject.SpriteHierarchyLookups;
            Check(!HeavyShieldRuntime.TryFrontContact(enemy.gameObject, f.Damage, true, out _)
                && GameObject.SpriteHierarchyLookups > scans,
                "471 collision commit rechecks child selection and rejects a newly preferred native renderer");
        }
        finally { earlier.SetActive(false); } // restore the original renderer selection for fixture detach
    }

    private static void FrontContactAfterBlockUsesStoredShieldX()
    {
        using var f = new Fixture();
        Prepare(f, "600 stored shieldX");
        const float shieldX = 100.3f; // (double)100.3f + (double)0.45f != (double)(float)(100.3f + 0.45f) on Mono
        Check((double)shieldX + (double)HeavyShieldRuntime.ShieldFrontClearance != (double)(float)(shieldX + HeavyShieldRuntime.ShieldFrontClearance),
            "600 fixture coordinate exercises Mono float64/float32 clearance rounding difference");

        f.Go.transform.position = new(shieldX, 0f);
        var troll = TrollAt(shieldX + 0.10f);
        var body = troll.gameObject.AddComponent<Rigidbody2D>();
        body.velocity = new(-4f, 0f);
        Check(HeavyShieldRuntime.TryFrontContact(troll, f.Damage, true, out var contact)
            && contact.ShieldX == shieldX
            && contact.FrontX == (float)(shieldX + HeavyShieldRuntime.ShieldFrontClearance),
            "600 front contact records exact stored shieldX and frontX");

        contact.Stop(push: false, afterBlock: true);
        Check(troll.transform.position.x == contact.FrontX && body.velocity.x == 0f,
            "600 stationary shield afterBlock stop clamps to FrontX and zeroes inward velocity");

        // A moved carrier must still abort the stale afterBlock commit.
        troll.transform.position = new(shieldX + 0.10f, 0f);
        body.velocity = new(-4f, 0f);
        f.Go.transform.position = new(shieldX + 0.01f, 0f);
        contact.Stop(push: false, afterBlock: true);
        Check(troll.transform.position.x == shieldX + 0.10f && body.velocity.x == -4f,
            "600 moved shield aborts stale afterBlock commit");

        // Ensure FrontContact.Stop IL never reloads ShieldFrontClearance (0.45f) to recompute FrontX.
        byte[] il = typeof(HeavyShieldRuntime.FrontContact)
            .GetMethod("Stop", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetMethodBody().GetILAsByteArray();
        int clearanceBits = BitConverter.SingleToInt32Bits(HeavyShieldRuntime.ShieldFrontClearance);
        bool loadsClearance = false;
        for (int i = 0; i + 4 < il.Length; i++)
            if (il[i] == 0x22 && BitConverter.ToInt32(il, i + 1) == clearanceBits) { loadsClearance = true; break; }
        Check(!loadsClearance, "600 FrontContact.Stop IL does not recompute shield.x + Facing * ShieldFrontClearance");
    }

    private static void FrontWallEligibility()
    {
        using var outer = new Fixture();
        using var inner = new Fixture();
        Prepare(outer, "outer shield");
        inner.Go.transform.position = new(4.3f, 0);
        Prepare(inner, "inner shield");
        var pikeman = new GameObject("Pikeman");
        pikeman.transform.SetParent(Managers.Inst.world.gameLayer, false);
        pikeman.transform.position = new(3.5f, 0);
        pikeman.AddComponent<Character>();
        var pike = pikeman.AddComponent<Damageable>();
        var troll = TrollAt(4.5f);
        var body = troll.gameObject.AddComponent<Rigidbody2D>();
        body.velocity = new(-4f, 0);
        inner.Damage.invulnerable = true;
        inner.Damage.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        inner.Damage.invulnerable = false;
        inner.Archer._character._inspiredUntil = Time.time + 1f;
        inner.Damage.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        inner.Archer._character._inspiredUntil = 0f;
        Check(inner.Damage.NativeCalls == 2 && inner.Damage.Health == 10
            && State(outer).Durability == HeavyShieldBlockPolicy.InitialDurability && body.velocity.x == -4f,
            "471 invulnerable and inspired rear shields execute native no-damage behavior without outer wear");
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, outer.Damage), "471 outer shield receives native intent");
        Check(!InvokeIntent(typeof(HeavyShieldTrollIntent), troll, inner.Damage)
            && troll._collidingDamageable == outer.Damage, "471 inner shield cannot overwrite the original outer target");
        inner.Damage.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        pike.Allowed = false; // The long native entry itself ignores IsDamagedBy().
        pike.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        pike.Allowed = true;
        Check(pike.NativeCalls == 0 && inner.Damage.NativeCalls == 2 && State(outer).Durability == HeavyShieldBlockPolicy.InitialDurability - 1
            && State(inner).Durability == HeavyShieldBlockPolicy.InitialDurability,
            "471 outermost shield owns one redirected block across two front walls");
        Check(Near(troll.transform.position.x, 5.2f), "471 outermost shield supplies the clamp coordinate");

        HeavyShieldActorVisuals.Suspend(inner.Archer, inner.Handle.Life);
        troll.transform.position = new(4.5f, 0);
        body.velocity = new(0f, 0);
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, pike), "471 paused rear attacker gives no proof of a front approach");
        pike.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        Check(pike.NativeHits == 1 && Near(troll.transform.position.x, 4.5f), "471 stationary rear attacker can hit normally");

        HeavyShieldActorVisuals.Suspend(outer.Archer, outer.Handle.Life);
        troll.transform.position = new(4.5f, 0);
        body.velocity = new(-4f, 0);
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, pike), "471 stale visual cannot intercept intent");
        pike.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        Check(pike.NativeHits == 2 && body.velocity.x == -4f, "471 stale visual cannot protect allies");

        using var broken = new Fixture();
        Check(broken.Attach(new(0, true, false)), "471 pending break restored");
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, broken.Damage), "471 broken shield leaves collision alone");
        pike.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        Check(pike.NativeHits == 3 && Near(troll.transform.position.x, 4.5f), "471 broken shield cannot protect allies");

        broken.Dispose();
        using var active = new Fixture();
        Prepare(active, "active shield");
        ModConfig.HeavyShieldEnabled.Value = false;
        try
        {
            Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, pike), "471 disabled shield leaves intent alone");
            pike.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
            Check(pike.NativeHits == 4 && body.velocity.x == -4f, "471 disabled shield leaves rear damage alone");
        }
        finally { ModConfig.HeavyShieldEnabled.Value = true; }

        troll.transform.position = new(4.5f, float.NaN);
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, pike), "471 nonfinite source does not authorize interception");
        pike.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        Check(pike.NativeHits == 5 && body.velocity.x == -4f, "471 nonfinite source does not authorize motion writes");

        troll.transform.SetParent(null, false);
        troll.transform.position = new(4.5f, 0);
        Check(InvokeIntent(typeof(HeavyShieldTrollIntent), troll, pike), "471 off-world source keeps native intent");
        pike.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        Check(pike.NativeHits == 6 && body.velocity.x == -4f, "471 off-world source gets no clamp");
    }

    private static bool InvokeIntent(Type hook, Enemy source, Damageable target)
    {
        object[] args = { source, target, null };
        bool runOriginal = (bool)hook.GetMethod("Prefix", Hidden).Invoke(null, args);
        try
        {
            if (runOriginal)
            {
                var actualTarget = (Damageable)args[1];
                if (source is Troll troll) troll.TryDamage(actualTarget);
#if KTC_GAME_248 || KTC_GAME_250
                else if (source is Lurker lurker) lurker.TryDamage(actualTarget);
#endif
            }
        }
        finally { hook.GetMethod("Finalizer", Hidden).Invoke(null, new object[] { null, args[2] }); }
        return runOriginal;
    }

    private static void NoChange(string label, Action<Troll, TrollPauseMotion> mutate, bool expectBlock = true)
    {
        using var f = new Fixture();
        Prepare(f, label);
        var troll = TrollAt(5.5f);
        troll.knightBounceForce = new Vector2(2f, 3f);
        IDisposable state;
        var pause = BlockingImpact(f, troll, out state);
        mutate(troll, pause);
        var before = pause.velocityAfter;
        int writes = pause.VectorWrites;
        using (state)
        {
            Check(f.Damage.NativeHits == (expectBlock ? 0 : 1), label + " native block outcome");
            InvokePostfix(troll, f.Damage, state);
            Check(pause.VectorWrites == writes && SameBits(pause.velocityAfter.x, before.x)
                && SameBits(pause.velocityAfter.y, before.y),
                label + " leaves native pause vector unchanged");
        }
    }

    private static bool HasNaturalSecondPolicy()
        => typeof(HeavyShieldBlockPolicy).GetField("ChargeIntervalSeconds",
            BindingFlags.NonPublic | BindingFlags.Static) != null;

    private static HeavyShieldSavedCombatState State(Fixture f)
    {
        Check(HeavyShieldRuntime.CaptureCombat(f.Handle, out var state), "capture exact rebound career");
        return state;
    }

    private static void Prepare(Fixture f, string label)
    {
        if (f.Handle.Side == HeavyShieldQuota.Side.Left) f.Go.transform.position = new Vector3(-4.75f, 0f);
        Check(f.Attach(new HeavyShieldSavedCombatState(HeavyShieldBlockPolicy.InitialDurability, false, false)), label + " attach");
        HeavyShieldRuntime.Tick();
        for (int i = 0; i < 8; i++) Step(f);
        Check(HeavyShieldActorVisuals.GuardReady(f.Archer, f.Handle.Life), label + " guard");
    }

    private static void Step(Fixture f, float dt = .25f)
    {
        Time.deltaTime = dt;
        Time.time += dt;
        Time.unscaledTime += dt;
        Time.unscaledTimeAsDouble += dt;
        Time.frameCount++;
        HeavyShieldActorVisuals.Tick(f.Handle.GoId);
        HeavyShieldRuntime.Tick();
    }

    private static Troll TrollAt(float x)
    {
        var go = new GameObject("troll");
        go.transform.SetParent(Managers.Inst.world.gameLayer, false);
        go.transform.position = new Vector3(x, 0f);
        var troll = go.AddComponent<Troll>();
        troll.Type = EnemyType.TrollWeak;
        go.AddComponent<Damageable>();
        return troll;
    }

    private static TrollPauseMotion BlockingImpact(Fixture f, Troll troll, out IDisposable state)
    {
        HeavyShieldCombat.ObserveCollisionIntent(troll, f.Damage);
        state = HeavyShieldCombat.EnterCollision(troll, f.Damage);
        f.Damage.ReceiveDamage(1, troll.gameObject, DamageSource.Troll);
        return NativePause(troll);
    }

    private static TrollPauseMotion NativePause(Troll troll)
    {
        var pause = new TrollPauseMotion
        {
            __4__this = troll,
            __1__state = 1,
            duration = 1f / 15f,
            velocityAfter = new Vector2(2.5f, 3.5f),
        };
        pause.VectorWrites = 0; // the native 0.8*velocity construction is not a rebound write
        troll._pauseMotion = pause;
        return pause;
    }

    private static bool InvokePostfix(Troll troll, Damageable target, IDisposable state)
    {
        if (_postfix == null) return false;
        _postfix.Invoke(null, new object[] { troll, target, state });
        return true;
    }

    private static void Expect(TrollPauseMotion pause, float x, float y, string label)
        => Check(Near(pause.velocityAfter.x, x) && Near(pause.velocityAfter.y, y),
            label + $" (got {pause.velocityAfter.x}, {pause.velocityAfter.y}; expected {x}, {y})");

    private static bool Near(float a, float b) => Math.Abs(a - b) <= 1e-5f;
    private static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
}
