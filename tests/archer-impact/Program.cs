// Exercises the production Harmony entry points around a model of native Arrow.HitObject.
// Unity doubles expose visibility, resource ownership and native side effects to the assertions.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    private static int Passed, Failed;
    private static Type Production => typeof(PatchArcher_Impact);
    private static Type HookType;
    private static MethodInfo PrefixMethod, PostfixMethod, FinalizerMethod;
    private static Dictionary<FieldInfo, object> InitialFields;
    private static Material TrailMaterial;
    private static int NativeRuns;
    private static Action<GameObject> DuringNativeHit;
    private static readonly List<string> Failures = new();

    private static void Main()
    {
        InitialFields = Production.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .ToDictionary(f => f, f => f.GetValue(null));
        HookType = Production.Assembly.GetTypes().FirstOrDefault(t => t.GetCustomAttributes<HarmonyLib.HarmonyPatch>()
            .Any(a => a.TargetType == typeof(Arrow) && a.MethodName == "HitObject"));
        if (HookType == null) throw new Exception("missing Arrow.HitObject impact hook host");
        PrefixMethod = HookType.GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        PostfixMethod = HookType.GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        FinalizerMethod = HookType.GetMethod("Finalizer", BindingFlags.NonPublic | BindingFlags.Static);
        TrailMaterial = new Material(Shader.Find("Sprites/Default"));
        TrailMaterial.color = new Color(.25f, .5f, .75f, 1f);
        TrailMaterial.mainTexture = null;

        HookSurface();
        NativeAcceptance();
        PixelFireVisuals();
        HeroOriginFx();
        Budgets();
        PoolAndFailures();

        Console.WriteLine($"RESULT {Passed} passed, {Failed} failed");
        foreach (string failure in Failures) Console.WriteLine("FAILURE: " + failure);
        Environment.Exit(Failed == 0 ? 0 : 1);
    }

    // ============================================================
    // Harness
    // ============================================================

    private static void Eq<T>(T want, T got, string why)
    {
        if (!EqualityComparer<T>.Default.Equals(want, got)) throw new Exception($"{why}: expected {want}, got {got}");
    }

    private static void Check(bool condition, string why) { if (!condition) throw new Exception(why); }

    private static void Near(float want, float got, string why, float tolerance = .001f)
    {
        if (MathF.Abs(want - got) > tolerance)
            throw new Exception($"{why}: expected {want}, got {got}");
    }

    private static void Same(Vector3 want, Vector3 got, string why)
    {
        if (MathF.Abs(want.x - got.x) > .001f || MathF.Abs(want.y - got.y) > .001f || MathF.Abs(want.z - got.z) > .001f)
            throw new Exception($"{why}: expected ({want.x},{want.y},{want.z}), got ({got.x},{got.y},{got.z})");
    }

    private static void Test(string name, Action action)
    {
        Setup();
        try
        {
            action();
            Passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception e)
        {
            Failed++;
            Failures.Add(name + ": " + e.GetBaseException().Message);
            Console.WriteLine("FAIL " + name + ": " + e.GetBaseException().Message);
        }
    }

    private static KingdomEnhancedPlugin.LogSink Log => KingdomEnhancedPlugin.Instance.LogSource;

    private static void Setup()
    {
        PatchArcher_GreekImpact.Eligible = true;
        PatchArcher_GreekImpact.HeroOrigin = false;
        PatchArcher_GreekImpact.HeroEnabled = false;
        // Leave the previous test through the module's own disable path, then restore module statics.
        ModConfig.ArcherImpactEnabled.Value = false;
        try { PatchArcher_Impact.Tick(); } catch { }
        PixelFxPlayer.ResetForTests();
        PatchArcher_GreekImpact.ResetHitBoundary();
        SpriteRenderer.ThrowOnSpriteWrite = false;
        foreach (FieldInfo field in Production.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
        {
            if (field.GetValue(null) is HashSet<string> strings) strings.Clear();
            else if (!field.IsLiteral && !field.IsInitOnly) field.SetValue(null, InitialFields[field]);
        }

        foreach (GameObject go in UnityEngine.Object.Created.OfType<GameObject>()) go.DestroyDeep();
        UnityEngine.Object.Created.Clear();
        TrailMaterial.Destroyed = false;
        TrailMaterial.InstanceWrites = 0;
        UnityEngine.Object.DestroyedObjects.Clear();
        UnityEngine.Object.DestroyRequests = 0;
        UnityEngine.Object.DoubleDestroys = 0;
        GameObject.Activations.Clear();
        GameObject.SetActiveTrueCalls = 0;
        Renderer.SortingWrites = 0;
        Renderer.ThrowOnSortingWrite = false;
        Transform.ThrowOnSetParent = false;
        Material.CreatedCount = 0;
        Shader.Finds = 0;
        Shader.FindLog.Clear();
        Shader.Available = true;
        Shader.BlockPrimary = false;
        Quaternion.EulerCalls = 0;
        Texture2D.CreatedCount = 0;
        Texture2D.SetPixelCalls = 0;
        Texture2D.ApplyCalls = 0;
        Texture2D.ThrowOnSetPixel = false;
        Texture2D.ThrowOnApply = false;
        Mesh.RejectedGeometryWrites = 0;
        DuringNativeHit = null;
        Mesh.CreatedCount = 0;
        Mesh.VertexUploads = 0;
        Mesh.UvWrites = 0;
        Mesh.TriangleWrites = 0;
        Mesh.BoundsRecalculations = 0;
        Mesh.BoundsWrites = 0;
        Mesh.NormalRecalculations = 0;
        Mathf.RoundCalls = 0;
        Mathf.PerlinCalls = 0;
        ParticleSystem.Plays = 0;
        ParticleSystem.MainAccesses = 0;
        ParticleSystem.ThrowOnPlay = false;
        Rigidbody2D.TorqueCalls = 0;
        Pool.DespawnCalls = 0;
        Pool.LastDespawnDelay = 0f;
        UnityEngine.Random.Calls = 0;
        Time.time = 1f;
        Time.frameCount = 1;
        Time.timeScale = 1f;
        NativeRuns = 0;
        Log.Warnings.Clear();
        Log.Infos.Clear();
        Log.Errors.Clear();
        UnityEngine.Object.Created.Add(TrailMaterial);

        NetworkBigBoss.HasWorldAuth = true;
        ModConfig.ArcherImpactEnabled.Value = true;
        ArcherOptionsScope.Active = true;
        ArcherOptionsScope.World = new GameObject("World");
        ArcherOptionsScope.Scene = 1;
        ArcherOptionsScope.Layer = new GameObject("WorldLayer");
        PatchArcher_Impact.Tick(); // idle tick: silent, allocation free
        ResetCounts();
    }

    /// <summary>Zero observability counters after fixture construction so assertions measure production work only.</summary>
    private static void ResetCounts()
    {
        GameObject.Activations.Clear();
        GameObject.SetActiveTrueCalls = 0;
        UnityEngine.Object.DestroyRequests = 0;
        UnityEngine.Object.DoubleDestroys = 0;
        UnityEngine.Object.DestroyedObjects.Clear();
        Renderer.SortingWrites = 0;
        Material.CreatedCount = 0;
        Shader.Finds = 0;
        Shader.FindLog.Clear();
        Quaternion.EulerCalls = 0;
        Texture2D.CreatedCount = 0;
        Texture2D.SetPixelCalls = 0;
        Texture2D.ApplyCalls = 0;
        Mesh.RejectedGeometryWrites = 0;
        Mesh.CreatedCount = 0;
        Mesh.VertexUploads = 0;
        Mesh.UvWrites = 0;
        Mesh.TriangleWrites = 0;
        Mesh.BoundsRecalculations = 0;
        Mesh.BoundsWrites = 0;
        Mathf.RoundCalls = 0;
        Mathf.PerlinCalls = 0;
        ParticleSystem.Plays = 0;
        ParticleSystem.MainAccesses = 0;
        Rigidbody2D.TorqueCalls = 0;
        Pool.DespawnCalls = 0;
        UnityEngine.Random.Calls = 0;
        NativeRuns = 0;
        Log.Warnings.Clear();
    }

    private static void Tick(float delta = 0f)
    {
        Time.time += delta;
        Time.frameCount++;
        Time.deltaTime = delta;
        PatchArcher_Impact.Tick();
    }

    // Harmony calls the finalizer on both success and failure; a native exception skips the postfix.
    private static void NativeHit(Arrow arrow, GameObject target, bool physicalHit = false)
    {
        object[] prefixArgs = { arrow, target, physicalHit, null };
        Exception failure = null;
        try
        {
            InvokeHook(PrefixMethod, prefixArgs);
            NativeHitObject(arrow, target, physicalHit);
            InvokeHook(PostfixMethod, new[] { arrow, prefixArgs[3] });
        }
        catch (Exception error) { failure = error; }
        var result = (Exception)InvokeHook(FinalizerMethod, new[] { arrow, prefixArgs[3], failure });
        Check(ReferenceEquals(failure, result), "finalizer preserves the native exception");
        if (result != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(result).Throw();
    }

    private static object InvokeHook(MethodInfo method, object[] args)
    {
        try { return method.Invoke(null, args); }
        catch (TargetInvocationException error) { throw error.InnerException ?? error; }
    }

    // -------- mirrored native Arrow.HitObject (author-Arrow.cs, observation only) --------

    private static void NativeHitObject(Arrow arrow, GameObject target, bool physicalHit)
    {
        NativeRuns++;
        if (arrow._hasHit || !NetworkBigBoss.HasWorldAuth) return;
        float despawnDelay = 2f;
        bool bounce = false, crusherHit = false;
        Wall wall = target.GetComponentInParent<Wall>();
        Damageable damageable = target.GetComponentInParent<Damageable>();
        Crusher crusher = target.GetComponentInParent<Crusher>();
        if (physicalHit && wall != null)
        {
            arrow.wallHitSound.Play(arrow.transform.position, false, false, false);
            if (wall.isIntact) bounce = UnityEngine.Random.value < .5f;
            TryDamage(arrow, damageable);
        }
        else if (crusher != null && !crusher.IsStunned)
        {
            arrow.wallHitSound.Play(arrow.transform.position, false, false, false);
            crusherHit = true;
        }
        else if (damageable != null && damageable.IsDamagedBy(arrow._damageSource))
        {
            TryDamage(arrow, damageable);
            if (damageable.surface == DamageSurface.Structure) { arrow.wallHitSound.Play(arrow.transform.position, false, false, false); bounce = true; }
            else despawnDelay = .2f;
        }
        else
        {
            if (!target.CompareTag("Ground")) return;
            arrow.groundHitSound.Play(arrow.transform.position, false, false, false);
        }

        if (bounce && arrow.canBounce)
        {
            if (!physicalHit)
            {
                arrow._rigidbody.velocity = new Vector2(arrow._rigidbody.velocity.x * -.4f, arrow._rigidbody.velocity.y * -.4f);
                arrow._rigidbody.AddTorque(0f, ForceMode2D.Impulse);
            }
        }
        else if (crusherHit)
        {
            arrow._rigidbody.velocity = new Vector2(arrow._rigidbody.velocity.x * -.4f, arrow._rigidbody.velocity.y * -.4f);
            arrow._rigidbody.AddTorque(0f, ForceMode2D.Impulse);
        }
        else
        {
            arrow._rigidbody.isKinematic = true;
            arrow._rigidbody.velocity = Vector2.zero;
            arrow._rigidbody.angularVelocity = Vector2.zero;
        }

        DuringNativeHit?.Invoke(target); // modelled native side effects on the target (kill / pool / component loss)
        arrow._hasHit = true;
        arrow._orientToVelocity = false;
        if (arrow._impactSpawner != null)
        {
            arrow._impactSpawner.Play();
            arrow._spriteRenderer.enabled = false;
            despawnDelay = arrow._impactSpawner.main.startLifetime.constantMax;
        }
        if (arrow.authorityActive) Pool.Despawn(arrow.gameObject, despawnDelay, false);
    }

    private static void TryDamage(Arrow arrow, Damageable damageable)
    {
        if (!arrow.authorityActive || damageable == null) return;
        if (!damageable.IsDamagedBy(arrow._damageSource)) return;
        int amount = arrow._perfect ? arrow.hitDamage * arrow.perfectDamageMultiplier : arrow.hitDamage;
        damageable.ReceiveDamage(amount, arrow.gameObject, arrow._damageSource);
    }

    // -------- fixtures --------

    private static Archer NewArcher(GameObject layer = null)
    {
        var go = new GameObject("Archer");
        go.transform.SetParent((layer ?? ArcherOptionsScope.Layer).transform, false);
        return go.AddComponent<Archer>();
    }

    private static Arrow NewArrow(Archer owner, Vector3 at, int sortingLayer = 7, int sortingOrder = 123,
        bool sprite = true, bool trailMaterial = true, bool impactSpawner = true, int goLayer = 0,
        GameObject parent = null)
    {
        var go = new GameObject("Arrow") { layer = goLayer };
        go.transform.SetParent((parent ?? ArcherOptionsScope.Layer).transform, false);
        var arrow = go.AddComponent<Arrow>();
        arrow.transform.position = at;
        arrow.archer = owner != null ? owner.gameObject : null;
        arrow._rigidbody = go.AddComponent<Rigidbody2D>();
        arrow.wallHitSound = go.AddComponent<AudioEmitter>();
        arrow.groundHitSound = go.AddComponent<AudioEmitter>();
        if (sprite)
        {
            arrow._spriteRenderer = go.AddComponent<SpriteRenderer>();
            arrow._spriteRenderer.sortingLayerID = sortingLayer;
            arrow._spriteRenderer.sortingOrder = sortingOrder;
        }
        if (trailMaterial)
        {
            arrow._trail = go.AddComponent<TrailRenderer>();
            arrow._trail.sharedMaterial = TrailMaterial;
        }
        if (impactSpawner) arrow._impactSpawner = go.AddComponent<ParticleSystem>();
        return arrow;
    }

    private static (GameObject go, Damageable damageable) NewTarget(Vector3 at)
    {
        var go = new GameObject("Enemy") { tag = "Enemy" };
        go.transform.position = at;
        return (go, go.AddComponent<Damageable>());
    }

    private static GameObject NewGround(Vector3 at)
    {
        var go = new GameObject("Ground") { tag = "Ground" };
        go.transform.position = at;
        return go;
    }

    private static List<GameObject> BuiltRoots() =>
        UnityEngine.Object.Created.OfType<GameObject>().Where(go => go.name == "KEM_PixelFx").ToList();

    private static List<GameObject> EffectRoots() => BuiltRoots().Where(IsShowing).ToList();

    private static bool IsShowing(GameObject root) => root != null && RendererOf(root) is { enabled: true, sprite: not null };

    private static SpriteRenderer RendererOf(GameObject root) => root.GetComponent<SpriteRenderer>();

    private static void CheckNoProceduralFx()
    {
        Eq(0, Mesh.CreatedCount, "no meshes");
        Eq(0, Mesh.VertexUploads, "no vertex uploads");
        Eq(0, Texture2D.SetPixelCalls + Texture2D.ApplyCalls, "no white texture writes or uploads");
        Check(UnityEngine.Object.Created.OfType<Texture2D>().All(texture => texture.width != 1 || texture.height != 1),
            "no one-pixel texture");
        Eq(0, Shader.Finds, "no shader lookup");
        Eq(0, Mathf.PerlinCalls, "no Perlin sampling");
    }

    private static string Snapshot(Arrow arrow, Damageable damageable) => string.Join("|",
        arrow._hasHit, arrow._orientToVelocity, arrow._rigidbody.isKinematic,
        arrow._rigidbody.velocity.x, arrow._rigidbody.velocity.y, arrow._rigidbody.angularVelocity.x,
        arrow._spriteRenderer.enabled, arrow._trail.enabled, arrow._trail.time,
        arrow.transform.position.x, arrow.transform.position.y, arrow.transform.localScale.x,
        damageable.HitCount, damageable.TotalDamage, damageable.LastSource,
        ParticleSystem.Plays, ParticleSystem.MainAccesses, Pool.DespawnCalls, Pool.LastDespawnDelay,
        Rigidbody2D.TorqueCalls, UnityEngine.Random.Calls);

    private static void HookSurface()
    {
        Test("Hook is an explicit non-generic Arrow.HitObject wrapper without bare helper names", () =>
        {
            Check(!HookType.IsGenericType, "hook host must not be generic");
            Check(HookType.IsAbstract && HookType.IsSealed, "hook host must be static");
            Check(PrefixMethod?.GetCustomAttribute<HarmonyLib.HarmonyPrefix>() != null
                && PostfixMethod?.GetCustomAttribute<HarmonyLib.HarmonyPostfix>() != null
                && FinalizerMethod?.GetCustomAttribute<HarmonyLib.HarmonyFinalizer>() != null, "three Harmony entry points present");
            Check(FinalizerMethod.ReturnType == typeof(Exception)
                && FinalizerMethod.GetParameters().Any(p => p.Name == "__exception")
                && FinalizerMethod.GetParameters().Any(p => p.Name == "__state"), "finalizer receives state and preserves the exception");
            Check(PrefixMethod.GetParameters().Any(p => p.Name == "__state" && p.IsOut), "prefix captures __state");
            Check(PostfixMethod.GetParameters().Any(p => p.Name == "__state"), "postfix consumes __state");
            Check(PrefixMethod.GetParameters().Any(p => p.Name == "target"), "prefix sees the native target");
            Check(PrefixMethod.GetParameters().Any(p => p.Name == "physicalHit"), "prefix sees physicalHit");
            Eq(2, PostfixMethod.GetParameters().Length, "postfix reads no live target");
            Check(Production.GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static) == null,
                "module type must not expose a bare Prefix helper");
            Check(Production.GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static) == null,
                "module type must not expose a bare Postfix helper");
            Check(Production.GetMethod("Finalizer", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static) == null,
                "module type must not expose a bare Finalizer helper");
            Eq(1, HookType.GetCustomAttributes<HarmonyLib.HarmonyPatch>()
                .Count(a => a.TargetType == typeof(Arrow) && a.MethodName == "HitObject"), "exactly one HitObject hook");
        });
    }

    // ============================================================
    // Native acceptance boundary
    // ============================================================

    private static void NativeAcceptance()
    {
        Test("Unqualified projectile keeps native damage without a Greek impact visual", () =>
        {
            var arrow = NewArrow(NewArcher(), new Vector3(3f, 2f, 0f));
            var (target, damageable) = NewTarget(new Vector3(3.2f, 2f, 0f));
            PatchArcher_GreekImpact.Eligible = false;
            NativeHit(arrow, target);
            Eq(1, damageable.TotalDamage, "native damage remains");
            Eq(0, EffectRoots().Count, "no unqualified visual");
        });
        Test("Accepted hit spawns one sprite strip at the hit point with arrow renderer sorting", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(3f, 2f, 0f), sortingLayer: 7, sortingOrder: 123, goLayer: 6);
            var (targetGo, damageable) = NewTarget(new Vector3(3.2f, 2f, 0f));
            ResetCounts();

            NativeHit(arrow, targetGo);

            Eq(1, NativeRuns, "native HitObject invoked once");
            Eq(1, damageable.HitCount, "native damage applied exactly once");
            Eq(1, damageable.TotalDamage, "native damage amount untouched");
            Eq(1, Pool.DespawnCalls, "native despawn requested once");
            Eq(.4f, Pool.LastDespawnDelay, "native despawn delay untouched");
            Check(arrow._hasHit, "native accepted the hit");
            Eq(1, ParticleSystem.Plays, "native particle effect played once");

            var roots = EffectRoots();
            Eq(1, roots.Count, "exactly one burst");
            GameObject root = roots[0];
            Check(root.activeSelf, "burst visible without waiting for a tick");
            Same(new Vector3(3f, 2f, 0f), root.transform.position, "burst at the native hit position");
            Eq(0, Quaternion.EulerCalls, "pixel grid stays axis aligned (author random z-rotation not migrated)");
            Check(root.transform.parent == null, "burst is not parented into the arrow");
            Eq(6, root.layer, "burst copies the arrow GameObject layer");
            Eq(1, BuiltRoots().Count, "exactly one pool root built");

            var renderer = RendererOf(root);
            Check(renderer.enabled && renderer.sprite != null, "single renderer displays F0");
            Eq(1, UnityEngine.Object.Created.OfType<SpriteRenderer>().Count(r => r.gameObject == root),
                "exactly one SpriteRenderer");
            Eq(0, root.transform.children.Count, "no child layer");
            Eq(7, renderer.sortingLayerID, "sorting layer from arrow renderer");
            Eq(124, renderer.sortingOrder, "burst draws at arrow order plus one");
            Eq(196, renderer.sprite.texture.width, "seven-frame strip");
            Eq(28f, renderer.sprite.rect.width, "frame width");
            Eq(1, Texture2D.CreatedCount, "one strip texture");
            CheckNoProceduralFx();
            Eq(0, TrailMaterial.InstanceWrites, "borrowed trail material untouched");
            Check(!TrailMaterial.Destroyed, "arrow material remains live");
            Eq(1, PatchArcher_GreekImpact.EndCalls, "postfix confirms the transaction");
            Eq(1, PatchArcher_GreekImpact.AbortCalls, "finalizer runs on success");
            Eq(0, PatchArcher_GreekImpact.PendingHits, "transaction closed");
        });

        Test("Duplicate HitObject call on the same arrow cannot spawn a second burst", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f));
            var (targetGo, damageable) = NewTarget(new Vector3(1.2f, 1f, 0f));
            NativeHit(arrow, targetGo);
            ResetCounts();

            NativeHit(arrow, targetGo); // native early-returns on _hasHit

            Eq(1, NativeRuns, "second native invocation reached its early return");
            Eq(1, damageable.HitCount, "damage not repeated");
            Eq(0, Pool.DespawnCalls, "despawn not repeated");
            Eq(1, EffectRoots().Count, "still exactly one burst");
            Eq(1, BuiltRoots().Count, "no second allocation");
        });

        Test("Client without world authority gets no burst and no native acceptance", () =>
        {
            NetworkBigBoss.HasWorldAuth = false;
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f));
            var (targetGo, damageable) = NewTarget(new Vector3(1.2f, 1f, 0f));
            ResetCounts();

            NativeHit(arrow, targetGo);

            Check(!arrow._hasHit, "native client path stops before _hasHit");
            Eq(0, damageable.HitCount, "client deals no authoritative damage");
            Eq(0, EffectRoots().Count, "no client burst (no duplicated flame)");
        });

        Test("Arrow without an archer owner keeps native damage but draws no burst", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(2f, 0f, 0f));
            arrow.archer = null; // unrelated projectile (crossbow bolt / ballista / debris)
            var (targetGo, damageable) = NewTarget(new Vector3(2.2f, 0f, 0f));
            ResetCounts();

            NativeHit(arrow, targetGo);

            Eq(1, damageable.HitCount, "native projectile damage unchanged");
            Eq(0, EffectRoots().Count, "unrelated projectile draws no flame");
        });

        Test("Arrow owned by a GameObject without an Archer component draws no burst", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(2f, 0f, 0f));
            arrow.archer = new GameObject("SomeOtherOwner");
            var (targetGo, damageable) = NewTarget(new Vector3(2.2f, 0f, 0f));
            ResetCounts();

            NativeHit(arrow, targetGo);

            Eq(1, damageable.HitCount, "native damage unchanged");
            Eq(0, EffectRoots().Count, "no burst for non-archer owners");
        });

        Test("Archer outside the current world scope is ignored while native damage lands", () =>
        {
            var foreignLayer = new GameObject("OtherWorldLayer");
            var archer = NewArcher(foreignLayer);
            var arrow = NewArrow(archer, new Vector3(4f, 0f, 0f));
            var (targetGo, damageable) = NewTarget(new Vector3(4.2f, 0f, 0f));
            ResetCounts();

            NativeHit(arrow, targetGo);

            Check(!ArcherOptionsScope.IsCurrent(archer), "fixture archer is out of scope");
            Eq(1, damageable.HitCount, "native damage unchanged for out-of-scope archer");
            Eq(0, EffectRoots().Count, "out-of-scope archer draws no burst");
        });

        Test("Inactive scope refuses bursts and a later world transition rebuilds fresh", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f));
            var (targetGo, damageable) = NewTarget(new Vector3(1.2f, 1f, 0f));

            ArcherOptionsScope.Active = false; // main menu / world change
            NativeHit(arrow, targetGo);
            Eq(0, EffectRoots().Count, "no burst while the scope is inactive");
            Tick();
            Eq(0, EffectRoots().Count, "nothing to release");

            ArcherOptionsScope.Active = true; // new world, same current layer
            arrow._hasHit = false;
            ResetCounts();
            NativeHit(arrow, targetGo);

            Eq(2, damageable.HitCount, "second native hit accepted");
            Eq(1, EffectRoots().Count, "burst after the world transition");
            Eq(0, Mesh.CreatedCount, "mesh-free pool slot");
            Eq(1, Texture2D.CreatedCount, "one strip texture for the new slot");
        });

        Test("Replacing the live world identity releases the old pool while the scope stays active", () =>
        {
            var archerA = NewArcher();
            var arrowA = NewArrow(archerA, new Vector3(1f, 1f, 0f));
            var (targetA, _) = NewTarget(new Vector3(1.2f, 1f, 0f));
            NativeHit(arrowA, targetA);
            GameObject firstRoot = EffectRoots().Single();
            var strip = RendererOf(firstRoot).sprite.texture;
            Check(ArcherOptionsScope.IsCurrent(arrowA), "fixture arrow starts current");

            // World A -> B with the scope still active: real identity replacement.
            ArcherOptionsScope.World = new GameObject("WorldB");
            ArcherOptionsScope.Layer = new GameObject("LayerB");
            ArcherOptionsScope.Scene = 7;
            ResetCounts();
            Tick();

            Check(!IsShowing(firstRoot), "old-world burst released on identity change");
            Check(strip != null, "global strip remains available for reuse");
            Eq(0, EffectRoots().Count, "no burst survives world replacement");
            Eq(0, UnityEngine.Object.DoubleDestroys, "no duplicate destroy requests");

            arrowA._hasHit = false;
            NativeHit(arrowA, targetA);
            Eq(0, EffectRoots().Count, "stale-world arrow draws no flame in the new world");

            var archerB = NewArcher();
            var arrowB = NewArrow(archerB, new Vector3(3f, 3f, 0f));
            var (targetB, _) = NewTarget(new Vector3(3.2f, 3f, 0f));
            ResetCounts();
            NativeHit(arrowB, targetB);

            Eq(1, EffectRoots().Count, "burst in the new world");
            Check(ReferenceEquals(firstRoot, EffectRoots().Single()), "renderer reused across worlds");
            Check(ReferenceEquals(strip, RendererOf(firstRoot).sprite.texture), "strip reused across worlds");
            Eq(0, Texture2D.CreatedCount, "no repeat decode after world change");
            Eq(0, UnityEngine.Object.DoubleDestroys, "no double destroy across the rebuild");
        });

        Test("Replacing only the layer inside the same world also releases the pool", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f));
            var (targetGo, _) = NewTarget(new Vector3(1.2f, 1f, 0f));
            NativeHit(arrow, targetGo);
            GameObject firstRoot = EffectRoots().Single();

            ArcherOptionsScope.Layer = new GameObject("LayerA2"); // same world pointer, new layer
            ResetCounts();
            Tick();

            Check(!IsShowing(firstRoot), "pool released when only the layer identity changes");
            Eq(0, EffectRoots().Count, "no burst survives the layer replacement");
        });

        Test("Unresolvable context releases the pool and refuses new bursts", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f));
            var (targetGo, damageable) = NewTarget(new Vector3(1.2f, 1f, 0f));
            NativeHit(arrow, targetGo);
            GameObject firstRoot = EffectRoots().Single();

            ArcherOptionsScope.World = null; // trusted context gone while the scope still reports active
            ResetCounts();
            Tick();
            Check(!IsShowing(firstRoot), "pool released when no trusted context resolves");

            arrow._hasHit = false;
            NativeHit(arrow, targetGo);
            Eq(2, damageable.HitCount, "native damage still applied");
            Eq(0, EffectRoots().Count, "no burst without a trusted context");
        });

        Test("Arrow left in a stale scene draws no burst even with a current owner", () =>
        {
            var archer = NewArcher();
            var staleLayer = new GameObject("StaleLayer");
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f), parent: staleLayer);
            var (targetGo, damageable) = NewTarget(new Vector3(1.2f, 1f, 0f));
            ResetCounts();

            NativeHit(arrow, targetGo);

            Check(ArcherOptionsScope.IsCurrent(archer), "owner is current");
            Check(!ArcherOptionsScope.IsCurrent(arrow), "fixture arrow is stale");
            Eq(1, damageable.HitCount, "native damage unchanged for the stale arrow");
            Eq(0, EffectRoots().Count, "no burst for an arrow outside the current scene");
        });

        Test("Disabled archer owner draws no burst while native damage still lands", () =>
        {
            var archer = NewArcher();
            archer.enabled = false;
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f));
            var (targetGo, damageable) = NewTarget(new Vector3(1.2f, 1f, 0f));
            ResetCounts();

            NativeHit(arrow, targetGo);

            Check(!archer.isActiveAndEnabled, "fixture owner is disabled");
            Eq(1, damageable.HitCount, "native damage unchanged for a disabled owner");
            Eq(0, EffectRoots().Count, "no burst from a disabled owner");
        });

        Test("Recycled arrow with _hasHit cleared by OnEnable spawns a fresh burst from the same slot", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f));
            var (targetGo, _) = NewTarget(new Vector3(1.2f, 1f, 0f));
            NativeHit(arrow, targetGo);
            Tick(.45f);
            arrow._hasHit = false; // Arrow.OnEnable pool reuse
            ResetCounts();

            NativeHit(arrow, targetGo);

            Eq(1, EffectRoots().Count, "pooled arrow hit again spawns one burst");
            Eq(1, BuiltRoots().Count, "slot reused instead of a new pool root");
            Eq(0, Mesh.CreatedCount, "reused slot keeps its meshes");
            Eq(0, Material.CreatedCount, "reused slot keeps its materials");
            Eq(0f, RendererOf(EffectRoots().Single()).sprite.rect.x, "reused slot restarts at F0");
        });

        Test("Native exception skips the postfix and leaves no partial burst, later hits recover", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f));
            var (targetGo, damageable) = NewTarget(new Vector3(1.2f, 1f, 0f));
            ParticleSystem.ThrowOnPlay = true;
            ResetCounts();

            bool threw = false;
            try { NativeHit(arrow, targetGo); } catch (InvalidOperationException) { threw = true; }

            Check(threw, "native failure surfaced to the caller");
            Check(arrow._hasHit, "native set _hasHit before failing (postfix skipped)");
            Eq(1, damageable.HitCount, "native damage already applied");
            Eq(0, EffectRoots().Count, "no burst when the postfix is skipped");
            Eq(0, BuiltRoots().Count, "no pool allocation at all");
            Eq(0, UnityEngine.Object.DestroyRequests, "nothing to clean up");
            Eq(0, PatchArcher_GreekImpact.EndCalls, "postfix skipped on native throw");
            Eq(1, PatchArcher_GreekImpact.AbortCalls, "finalizer aborts once");
            Eq(0, PatchArcher_GreekImpact.PendingHits, "no pending transaction after throw");

            ParticleSystem.ThrowOnPlay = false;
            var nextArrow = NewArrow(archer, new Vector3(5f, 1f, 0f));
            var (nextTarget, _) = NewTarget(new Vector3(5.2f, 1f, 0f));
            NativeHit(nextArrow, nextTarget);
            Eq(1, EffectRoots().Count, "next hit recovers");
        });

        Test("Burst leaves the native arrow state identical to a disabled-module run", () =>
        {
            var archer = NewArcher();
            ModConfig.ArcherImpactEnabled.Value = false;
            var offArrow = NewArrow(archer, new Vector3(1f, 1f, 0f), sortingLayer: 5, sortingOrder: -321);
            offArrow._perfect = true;
            var (offTarget, offDamageable) = NewTarget(new Vector3(1.2f, 1f, 0f));
            ResetCounts();

            NativeHit(offArrow, offTarget);
            string baseline = Snapshot(offArrow, offDamageable);
            Eq(1, offDamageable.HitCount, "baseline native damage");
            Eq(0, EffectRoots().Count, "baseline run draws nothing");

            ModConfig.ArcherImpactEnabled.Value = true;
            var onArrow = NewArrow(archer, new Vector3(1f, 1f, 0f), sortingLayer: 5, sortingOrder: -321);
            onArrow._perfect = true;
            var (onTarget, onDamageable) = NewTarget(new Vector3(1.2f, 1f, 0f));
            ResetCounts();

            NativeHit(onArrow, onTarget);

            Eq(1, EffectRoots().Count, "enabled run draws the burst");
            Eq(baseline, Snapshot(onArrow, onDamageable), "native arrow/damage/particle state identical with the burst");
            Eq(5, RendererOf(EffectRoots().Single()).sortingLayerID, "sorting layer follows the arrow renderer");
            Eq(-320, RendererOf(EffectRoots().Single()).sortingOrder, "sorting order offset from the arrow renderer");
            Eq(0, UnityEngine.Random.Calls, "module consumed no UnityEngine.Random");
        });

        Test("Sorting order saturates instead of overflowing at int.MaxValue", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(0f, 0f, 0f), sortingOrder: int.MaxValue);
            var (targetGo, _) = NewTarget(new Vector3(.2f, 0f, 0f));
            ResetCounts();

            NativeHit(arrow, targetGo);

            Eq(int.MaxValue, RendererOf(EffectRoots().Single()).sortingOrder, "saturated sorting order");
        });

        Test("Missing arrow sprite renderer is ignored with one bounded warning and no allocation", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f), sprite: false, impactSpawner: false);
            var (targetGo, damageable) = NewTarget(new Vector3(1.2f, 1f, 0f));
            ResetCounts();

            for (int i = 0; i < 6; i++)
            {
                arrow._hasHit = false;
                NativeHit(arrow, targetGo);
            }

            Eq(6, damageable.HitCount, "native damage kept for all ignored hits");
            Eq(0, EffectRoots().Count, "no burst without a renderer depth source");
            Eq(0, BuiltRoots().Count, "no pool allocation");
            Eq(1, Log.Warnings.Count(w => w.Contains("renderer unavailable")), "warning logged once");
        });

        Test("Config off keeps accepted hits completely free of module work", () =>
        {
            var archer = NewArcher();
            var arrow = NewArrow(archer, new Vector3(1f, 1f, 0f));
            var (targetGo, damageable) = NewTarget(new Vector3(1.2f, 1f, 0f));
            ModConfig.ArcherImpactEnabled.Value = false;
            ResetCounts();

            NativeHit(arrow, targetGo);
            Tick();

            Eq(1, damageable.HitCount, "native hit unaffected by the disabled module");
            Eq(0, EffectRoots().Count, "no burst while disabled");
            Eq(0, UnityEngine.Object.DestroyRequests, "no allocation or destroy work");
            Eq(0, GameObject.Activations.Count, "no activations");
            Eq(0, Shader.Finds, "no shader probes while disabled");
        });

        Test("Idle ticks are no-ops: no allocation, no destroy, no exception", () =>
        {
            ResetCounts();
            for (int i = 0; i < 120; i++) Tick(.02f);

            Eq(0, BuiltRoots().Count, "nothing built while idle");
            Eq(0, UnityEngine.Object.DestroyRequests, "nothing destroyed while idle");
            Eq(0, Material.CreatedCount, "no material while idle");
            Eq(0, Mesh.CreatedCount, "no mesh while idle");
        });

        Test("Disabling clears a burst and re-enabling reuses its resources", () =>
        {
            GameObject root = SpawnOriginBurst(false, 2f);
            Sprite first = RendererOf(root).sprite;
            ModConfig.ArcherImpactEnabled.Value = false;
            PatchArcher_GreekImpact.HeroEnabled = false;
            Tick();
            Check(!IsShowing(root), "disable clears live effect");
            ModConfig.ArcherImpactEnabled.Value = true;
            ResetCounts();
            Check(ReferenceEquals(root, SpawnOriginBurst(false, 3f)), "enable reuses the same root");
            Check(ReferenceEquals(first, RendererOf(root).sprite), "enable reuses the same frame");
            Eq(0, Texture2D.CreatedCount, "no resource churn");
        });

        Test("Native acceptance alone cannot play FX when the damage transaction refuses commit", () =>
        {
            PatchArcher_GreekImpact.RefuseCommit = true;
            var arrow = NewArrow(NewArcher(), new Vector3(1f, 1f, 0f));
            var (target, damaged) = NewTarget(new Vector3(1.2f, 1f, 0f));
            NativeHit(arrow, target);
            Check(arrow._hasHit && damaged.HitCount == 1, "native hit still accepted");
            Eq(0, EffectRoots().Count, "unconfirmed transaction draws nothing");
            Eq(0, PatchArcher_GreekImpact.PendingHits, "finalizer clears the refused ticket");
        });

        Test("Native kill can remove the target without changing the captured hit position", () =>
        {
            var hit = new Vector3(1f, 1f, .5f);
            var arrow = NewArrow(NewArcher(), hit);
            var (target, damaged) = NewTarget(new Vector3(1.2f, 1f, 0f));
            DuringNativeHit = go =>
            {
                go.RemoveComponent<Damageable>();
                arrow.transform.position = new Vector3(10f, 20f, 30f);
            };
            NativeHit(arrow, target);
            Eq(1, damaged.HitCount, "native damage landed before pooling");
            Check(target.GetComponent<Damageable>() == null, "pooled target no longer exposes damageable");
            Same(hit, EffectRoots().Single().transform.position, "effect uses the prefix snapshot");
        });

        Test("Ground acceptance and native early return still govern the visual", () =>
        {
            var at = new Vector3(2f, 1f, 0f);
            var owner = NewArcher();
            var miss = NewArrow(owner, at);
            NativeHit(miss, new GameObject("undamageable"));
            Check(!miss._hasHit && EffectRoots().Count == 0, "native early return draws nothing");
            var groundArrow = NewArrow(owner, at);
            NativeHit(groundArrow, NewGround(at));
            Check(groundArrow._hasHit && EffectRoots().Count == 1, "accepted ground hit draws one strip");
        });
    }

    private static void PixelFireVisuals()
    {
        Test("Seven author frames play in order on one unchanged renderer and expire", () =>
        {
            GameObject root = SpawnOriginBurst(false, 2f);
            SpriteRenderer renderer = RendererOf(root);
            Texture2D texture = renderer.sprite.texture;
            float[] sampleTimes = { .02f, .0675f, .125f, .1875f, .255f, .3275f, .4025f };
            float elapsed = 0f;
            for (int frame = 0; frame < sampleTimes.Length; frame++)
            {
                Tick(sampleTimes[frame] - elapsed);
                elapsed = sampleTimes[frame];
                Check(ReferenceEquals(renderer, RendererOf(EffectRoots().Single())), "same renderer for every frame");
                Check(ReferenceEquals(texture, renderer.sprite.texture), "same strip texture for every frame");
                Eq(frame * 28f, renderer.sprite.rect.x, "frame X");
                Eq(28f, renderer.sprite.rect.height, "frame height");
                Eq(32f, renderer.sprite.pixelsPerUnit, "PPU");
            }
            Tick(.05f);
            Check(!renderer.enabled && renderer.sprite == null, "expired renderer returns to pool");
            Eq(1, BuiltRoots().Count, "only one slot was allocated");
            CheckNoProceduralFx();
        });
    }

    /// <summary>
    /// 英雄来源的 FX 交接：只由「合资格箭 + 其来源」决定是否画；关英雄只清英雄特效，关希腊只清希腊特效。
    /// （真实资格判定由 greek-impact 套件的真实 PatchArcher_GreekImpact 覆盖；本套件覆盖 FX 侧的消费与清理。）
    /// </summary>
    private static void HeroOriginFx()
    {
        Test("Hero-only (Greek switch off) draws the burst for its own arrow", () =>
        {
            ModConfig.ArcherImpactEnabled.Value = false;      // 希腊总门关闭
            PatchArcher_GreekImpact.HeroEnabled = true;       // 英雄门打开
            PatchArcher_GreekImpact.HeroOrigin = true;
            var arrow = NewArrow(NewArcher(), new Vector3(2f, 1f, 0f));
            var (target, damageable) = NewTarget(new Vector3(2.2f, 1f, 0f));
            ResetCounts();

            NativeHit(arrow, target);

            Eq(1, EffectRoots().Count, "hero hit draws exactly one burst without the Greek switch");
            Eq(1, damageable.HitCount, "native hit path untouched by the FX gate");
        });

        Test("Hero switch does not enable a Greek-origin arrow", () =>
        {
            ModConfig.ArcherImpactEnabled.Value = false;
            PatchArcher_GreekImpact.HeroEnabled = true;       // 只开英雄
            PatchArcher_GreekImpact.HeroOrigin = false;       // 但这一发是希腊来源（非英雄）
            var arrow = NewArrow(NewArcher(), new Vector3(2f, 1f, 0f));
            var (target, _) = NewTarget(new Vector3(2.2f, 1f, 0f));
            ResetCounts();

            NativeHit(arrow, target);

            Eq(0, EffectRoots().Count, "origin gates never OR-enable the other source");
        });

        Test("Closing the hero switch clears only hero effects while Greek effects keep running", () =>
        {
            var heroRoot = SpawnOriginBurst(true, 2f);
            var greekRoot = SpawnOriginBurst(false, 5f);
            Eq(2, EffectRoots().Count, "both origins drawn while both switches are on");

            PatchArcher_GreekImpact.HeroEnabled = false;      // 只关英雄
            Tick();

            Check(!IsShowing(heroRoot), "hero effect released");
            Check(IsShowing(greekRoot), "greek effect untouched");
            Eq(1, EffectRoots().Count, "exactly the greek effect remains");
        });

        Test("Closing the Greek switch clears only Greek effects while hero effects keep running", () =>
        {
            var heroRoot = SpawnOriginBurst(true, 2f);
            var greekRoot = SpawnOriginBurst(false, 5f);
            Eq(2, EffectRoots().Count, "both origins drawn while both switches are on");

            ModConfig.ArcherImpactEnabled.Value = false;      // 只关希腊
            Tick();

            Check(!IsShowing(greekRoot), "greek effect released");
            Check(IsShowing(heroRoot), "hero effect untouched");
            Eq(1, EffectRoots().Count, "exactly the hero effect remains");
        });

        Test("Closing both switches releases all origin slots", () =>
        {
            SpawnOriginBurst(true, 2f);
            SpawnOriginBurst(false, 5f);
            Eq(2, EffectRoots().Count, "both origins drawn");

            PatchArcher_GreekImpact.HeroEnabled = false;
            ModConfig.ArcherImpactEnabled.Value = false;
            Tick();

            Eq(0, EffectRoots().Count, "every effect released");
            Check(BuiltRoots().All(root => RendererOf(root).sprite == null), "idle renderers release sprite references");
        });
    }

    /// <summary>命中一次并返回其特效 root（按命中点区分来源）。</summary>
    private static GameObject SpawnOriginBurst(bool heroOrigin, float x)
    {
        PatchArcher_GreekImpact.Eligible = true;
        PatchArcher_GreekImpact.HeroOrigin = heroOrigin;
        PatchArcher_GreekImpact.HeroEnabled = true;
        var arrow = NewArrow(NewArcher(), new Vector3(x, 1f, 0f));
        var (target, _) = NewTarget(new Vector3(x + .2f, 1f, 0f));
        NativeHit(arrow, target);
        return EffectRoots().First(g => MathF.Abs(g.transform.position.x - x) < .01f);
    }

    private static void Budgets()
    {
        Test("A same-frame volley presents at most four bursts without dropping native hits", () =>
        {
            Eq(4, PatchArcher_Impact.MaxSpawnsPerFrame, "frame limit");
            var owner = NewArcher();
            for (int i = 0; i < 10; i++) Hit(owner, i);
            Eq(4, EffectRoots().Count, "four visual starts");
            Eq(10, NativeRuns, "all native hits reached");
        });

        Test("Sustained hits respect the 24 per second sliding window", () =>
        {
            Eq(24, PatchArcher_Impact.MaxSpawnsPerSecond, "one-second limit");
            var owner = NewArcher();
            // Expire prior effects on the rendering clock to exercise the independent rate limit.
            for (int frame = 0; frame < 6; frame++)
            {
                for (int hit = 0; hit < 4; hit++) Hit(owner, hit);
                Eq(4, EffectRoots().Count, "rate budget permits the first 24");
                Time.deltaTime = .45f;
                PatchArcher_Impact.Tick();
                Time.time += .125f;
                Time.frameCount++;
            }
            Hit(owner, 7f);
            Eq(0, EffectRoots().Count, "25th start dropped inside one second");
            Time.time = 2f;
            Time.frameCount++;
            Hit(owner, 8f);
            Eq(1, EffectRoots().Count, "oldest rate entries expire after one second");
        });

        Test("The 16 live slots cap holds across frames", () =>
        {
            Eq(16, PatchArcher_Impact.MaxEffects, "live effect limit");
            var owner = NewArcher();
            for (int i = 0; i < 24; i++)
            {
                if (i % 4 == 0) Tick(.01f);
                Hit(owner, i);
            }
            Eq(16, EffectRoots().Count, "bounded live effects");
            Eq(16, BuiltRoots().Count, "only 16 roots created");
            Eq(1, Texture2D.CreatedCount, "all effects share one strip");
            CheckNoProceduralFx();
        });
    }

    private static void Hit(Archer owner, float x)
    {
        var arrow = NewArrow(owner, new Vector3(x, 1f, 0f));
        var (target, damageable) = NewTarget(new Vector3(x + .2f, 1f, 0f));
        NativeHit(arrow, target);
        Eq(1, damageable.HitCount, "native damage remains");
    }

    private static void PoolAndFailures()
    {
        Test("Reused renderer follows new hit position and sorting", () =>
        {
            GameObject root = SpawnOriginBurst(false, 2f);
            Tick(.45f);
            var arrow = NewArrow(NewArcher(), new Vector3(7f, 1f, 3f), sortingLayer: 21, sortingOrder: 70, goLayer: 5);
            var (target, _) = NewTarget(new Vector3(7.2f, 1f, 0f));
            NativeHit(arrow, target);
            Check(ReferenceEquals(root, EffectRoots().Single()), "root reused");
            Same(arrow.transform.position, root.transform.position, "new position");
            Eq(5, root.layer, "new game layer");
            Eq(21, RendererOf(root).sortingLayerID, "new sorting layer");
            Eq(71, RendererOf(root).sortingOrder, "new sorting order");
        });

        Test("An externally destroyed renderer root is retired and rebuilt", () =>
        {
            GameObject old = SpawnOriginBurst(false, 2f);
            UnityEngine.Object.Destroy(old);
            Tick(.01f);
            Eq(0, PixelFxPlayer.ActiveCount(PixelFxChannel.ArcherImpact), "external destruction releases active slot");
            Check(SpawnOriginBurst(false, 4f) != old, "recovery creates a live root");
            Eq(0, UnityEngine.Object.DoubleDestroys, "no double destroy");
        });

        Test("Spawn-time renderer write failure leaves no orphan and keeps native damage", () =>
        {
            var owner = NewArcher();
            var arrow = NewArrow(owner, new Vector3(2f, 1f, 0f));
            var (target, damaged) = NewTarget(new Vector3(2.2f, 1f, 0f));
            Renderer.ThrowOnSortingWrite = true;
            NativeHit(arrow, target);
            Eq(1, damaged.HitCount, "native damage accepted");
            Eq(0, EffectRoots().Count, "no partial effect visible");
            Check(BuiltRoots().Single().Destroyed, "partial root destroyed");
            Renderer.ThrowOnSortingWrite = false;
            Hit(owner, 3f);
            Eq(1, EffectRoots().Count, "renderer failure is recoverable on the next hit");
        });

        Test("Frame sprite write failure drops the slot and preserves native arrow state", () =>
        {
            var arrow = NewArrow(NewArcher(), new Vector3(2f, 1f, 0f));
            var (target, _) = NewTarget(new Vector3(2.2f, 1f, 0f));
            NativeHit(arrow, target);
            GameObject root = EffectRoots().Single();
            SpriteRenderer.ThrowOnSpriteWrite = true;
            Tick(.05f);
            Check(root.Destroyed && EffectRoots().Count == 0, "faulted renderer released");
            Check(arrow._hasHit && !arrow._orientToVelocity && arrow._rigidbody.isKinematic
                && !arrow._spriteRenderer.enabled, "native visibility, movement and acceptance untouched");
            Eq(1, ParticleSystem.Plays, "native particle effect untouched");
        });
    }
}
