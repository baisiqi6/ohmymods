// Issue #343：直链生产资产构建、障碍物层屏蔽与低弹道 Prefix。
// 共编英雄穿墙/箭外观，gold 与 missing 模式分别检查 Artemis 资源有无。

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    private const int Obstacles = 1 << 20;
    private const int RootExclusion = 1 << 25;
    private const int ChildExclusion = 1 << 26;
    private static readonly Vector2 NearTarget = new Vector2(6f, 0f);
    private const float Gravity = -8f;
    private const string ArtemisResourceName = "KingdomEnhancedMod.ArtemisArrow.png";

    private static int _passes;
    private static int _failures;
    private static int _assertions;
    private static int _nextId = 100;
    private static string _mode = "gold";

    private static readonly Type Host = typeof(PatchRoles_Crossbowman);
    private static readonly BindingFlags StaticAll = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static int Main(string[] args)
    {
        foreach (string arg in args)
        {
            if (arg.StartsWith("--mode=", StringComparison.Ordinal)) _mode = arg.Substring("--mode=".Length);
        }
        Console.WriteLine("crossbowman bolt obstacle exclusion and trajectory stub tests, mode=" + _mode);
        bool embedded = FindArtemisResource() != null;
        Console.WriteLine("artemis resource embedded: " + embedded);
        Console.WriteLine();

        if (_mode == "missing" && embedded)
        {
            // 构建/增量问题（换属性但 MSBuild 复用旧输出）会让 missing 模式静默跑在 gold 程序集上。
            Console.WriteLine("INFRA: --mode=missing was requested but this build still embeds " + ArtemisResourceName + ".");
            Console.WriteLine("INFRA: rebuild without the resource first, e.g.:");
            Console.WriteLine("INFRA:   dotnet build -c Release -t:Rebuild -p:EmbedArtemis=false");
            Console.WriteLine("INFRA:   dotnet run -c Release --no-build -- --mode=missing");
            return 2;
        }
        if (_mode == "gold" && !embedded)
        {
            // 本套件编入真实 HeroArcherArrowVisuals.cs：gold 模式缺资源同样归因到构建，不误报成行为失败。
            Console.WriteLine("INFRA: --mode=gold requires the embedded " + ArtemisResourceName + " (the hero-visuals file is compiled into this suite).");
            Console.WriteLine("INFRA: rebuild with the resource, e.g.:");
            Console.WriteLine("INFRA:   dotnet build -c Release -t:Rebuild");
            Console.WriteLine("INFRA:   dotnet run -c Release --no-build");
            return 2;
        }
        if (_mode != "gold" && _mode != "missing")
        {
            Console.WriteLine("unknown mode: " + _mode);
            return 2;
        }

        RunSuite();

        Console.WriteLine();
        Console.WriteLine((_failures == 0 ? "ALL PASS" : "FAILURES") + ": pass=" + _passes + " fail=" + _failures
            + "; " + _assertions + " assertions");
        return _failures == 0 ? 0 : 1;
    }

    private static Stream FindArtemisResource()
        => typeof(HeroArcherArrowVisuals).Assembly.GetManifestResourceStream(ArtemisResourceName);

    // ============================================================
    // 断言与夹具
    // ============================================================

    private static void Check(bool value, string label)
    {
        _assertions++;
        if (!value) throw new Exception(label);
    }

    private static void Eq(float expected, float actual, string label)
    {
        _assertions++;
        if (!(MathF.Abs(expected - actual) <= 1e-4f))
            throw new Exception($"{label}: expected {expected}, got {actual}");
    }

    private static void Eqv(Vector2 expected, Vector2 actual, string label)
    {
        Eq(expected.x, actual.x, label + ".x");
        Eq(expected.y, actual.y, label + ".y");
    }

    private static void Test(string name, Action body)
    {
        ResetWorld();
        Console.WriteLine("== " + name);
        try
        {
            body();
            _passes++;
            Console.WriteLine("  PASS");
        }
        catch (Exception e)
        {
            _failures++;
            Console.WriteLine("  FAIL  " + e.Message);
        }
    }

    private static void ResetWorld()
    {
        // 宿主静态状态归零（readonly 的 BoltOriginOffset 与 const 常量保留初值——正是被测常量）
        foreach (FieldInfo field in Host.GetFields(StaticAll))
        {
            if (field.IsInitOnly || field.IsLiteral) continue;
            field.SetValue(null, null);
        }
        // _nextSyncId 是带初始值的 short 静态字段：恢复生产初始 31000，保持池注册路径真实
        Host.GetField("_nextSyncId", StaticAll).SetValue(null, (short)31000);

        HeroArcherArrowVisuals.ResetForTests();
        HeroArcherWallPierce.ResetForTests();
        CrossbowmanBoltWallPierce.ResetForTests();
        HeroArcherRuntime.Reset();
        ArcherOptionsScope.Reset();
        KingdomEnhancedPlugin.Instance = new PluginStub();
        UnityEngine.Object.ResetScene();
        Physics2D.Reset();
        LayerMask.ObstaclesMissing = false;
        Util.Reset();
        Resources.Reset();
        BiomeHolder.Inst = null;
        Il2CppInterop.Runtime.Injection.ClassInjector.Registered.Clear();
        Time.unscaledTime = 1000f;
        UnityEngine.Random.value = 0.5f;
        Managers.Inst = null;
        CampaignSaveData.current = null;
        ModConfig.CrossbowRecruitmentRatio.Value = .25f;
        ModConfig.Enabled = new ModConfig.BoolConfig();
        HeroRecruitment.Purchased.Clear();
        MusketeerIdentity.Marked.Clear();
        MusketeerIdentity.GunPromotionInProgress = false;
        CrossbowmanLifecycle.Applied.Clear();
        CrossbowmanLifecycle.Stripped.Clear();
        CrossbowmanLifecycle.Active.Clear();
        CrossbowmanLifecycle.Failed.Clear();
        CrossbowmanLifecycle.IdentityMissing.Clear();
        CrossbowmanLifecycle.OnApply = null;
        UnitScanCache.Markers = Array.Empty<CrossbowmanMarker>();
        _nextId = 100;
    }

    private static GameObject NewGo(string name) => new GameObject { name = name, InstanceId = _nextId++ };

    /// <summary>supervisor 夹具：World 需要有效 gameObject（生产门要求对象有效性）+ 管理器当前世界。</summary>
    private static World NewWorld() => new World { gameObject = NewGo("world") };

    private sealed class AssetHost
    {
        internal ArrowAttack BaseSo;
        internal Arrow BaseArrow;
        internal GameObject ArrowGo;
        internal Sprite BaseSprite;
    }

    /// <summary>原生基线：Holder["Archer"] prefab（Character+Archer+Animator）+ _arrowAttack SO
    /// + 原生箭 prefab（Arrow+SpriteRenderer+Collider2D）。弩手模块从这里克隆。</summary>
    private static AssetHost BuildNativeAssets()
    {
        GameObject arrowGo = NewGo("ArrowPrefab");
        Arrow baseArrow = arrowGo.AddComponent<Arrow>();
        SpriteRenderer arrowRenderer = arrowGo.AddComponent<SpriteRenderer>();
        arrowRenderer.sprite = new Sprite { name = "arrowSprite" };
        Collider2D arrowCollider = arrowGo.AddComponent<Collider2D>();
        arrowCollider.excludeLayers = RootExclusion;
        baseArrow._collider = arrowCollider;
        baseArrow._spriteRenderer = arrowRenderer;

        ArrowAttack baseSo = new ArrowAttack("Arrows")
        {
            _shotMagnitude = 8f,
            _boostedShotMagnitude = 10f,
            _arrowPrefab = baseArrow,
        };

        GameObject prefabGo = NewGo("ArcherPrefab");
        prefabGo.AddComponent<Character>();
        Archer archer = prefabGo.AddComponent<Archer>();
        prefabGo.AddComponent<Animator>().runtimeAnimatorController = new RuntimeAnimatorController { name = "archer" };
        archer.soldierAnimator = new RuntimeAnimatorController { name = "archer_soldier" };
        archer._arrowAttack = baseSo;

        Managers.Inst = new Managers
        {
            holder = new Holder { tagCharacterPairs = { ["Archer"] = prefabGo.GetComponent<Character>() } },
            pools = new PoolManager { gameObject = NewGo("pools") },
        };
        return new AssetHost { BaseSo = baseSo, BaseArrow = baseArrow, ArrowGo = arrowGo, BaseSprite = arrowRenderer.sprite };
    }

    /// <summary>登记一个可换皮的原生 Bolt prefab。</summary>
    private static void RegisterBoltSprite(string name, bool exactPath = true)
    {
        GameObject boltGo = NewGo(name);
        Bolt bolt = boltGo.AddComponent<Bolt>();
        SpriteRenderer renderer = boltGo.AddComponent<SpriteRenderer>();
        renderer.sprite = new Sprite { name = name + "-sprite" };
        string path = "Prefabs/Objects/" + name;
        if (exactPath) Resources.LoadRegistry.Add(path, boltGo);
        else Resources.LoadAllRegistry.Add(path, bolt);
    }

    private static Collider2D AddInactiveChildCollider(GameObject parent)
    {
        GameObject child = NewGo("inactive-child");
        child.SetActive(false);
        parent.AddChild(child);
        Collider2D collider = child.AddComponent<Collider2D>();
        collider.excludeLayers = ChildExclusion;
        return collider;
    }

    private static void RunEnsureAssets() => Host.GetMethod("EnsureAssets", StaticAll).Invoke(null, null);

    private static ArrowAttack HostSo() => (ArrowAttack)Host.GetField("_crossbowAttackSO", StaticAll).GetValue(null);

    private static GameObject HostBoltPrefab() => (GameObject)Host.GetField("_crossbowBoltPrefab", StaticAll).GetValue(null);

    private static bool Select(ArrowAttack attack, out Vector2 result,
        bool forceHigh = false, bool boosted = false, bool javelin = false)
        => CrossbowmanBoltWallPierce.TrySelectLowTrajectory(attack, NearTarget, Gravity,
            forceHigh, boosted, javelin, out result);

    private static bool RunPrefix(ArrowAttack attack, ref Vector2 result, bool javelin = false)
        => ArrowAttack_BestShotInternal_CrossbowmanLowTrajectory_Patch.Prefix(
            attack, NearTarget, Gravity, false, false,
#if KTC_GAME_248
            javelin,
#endif
            ref result);

    private static Vector2 NativeShot(ArrowAttack attack, bool forceHigh = false)
        => attack.BestShotInternal(NearTarget, default, Gravity, forceHigh, false
#if KTC_GAME_248
            , false
#endif
            );

    private static void CheckNativeFallback(ArrowAttack attack, string reason, bool boosted = false, bool javelin = false)
    {
        Check(!Select(attack, out Vector2 result, boosted: boosted, javelin: javelin), reason);
        Eqv(default, result, "rejected selection leaves the core result at default");
    }

    private static void CheckNoHeroOrGlobalCollisionWrites()
    {
        Check(HeroArcherWallPierce.LedgerCount == 0 && HeroArcherWallPierce.ScanCount == 0,
            "crossbow bolts never enter the hero wall ledger or wall scan");
        Check(Physics2D.Calls.Count == 0, "no Physics2D.IgnoreCollision calls");
        Check(Physics2D.IgnoreLayerCollisionCalls == 0, "no global layer collision changes");
    }

    private static void CheckFailedPrefab()
    {
        GameObject prefab = HostBoltPrefab();
        Check(prefab != null && HostSo() != null, "only the exclusion failed; the crossbow assets are still available");
        Check(!CrossbowmanBoltWallPierce.IsObstacleExclusionActiveFor(prefab.Pointer),
            "the failed prefab did not publish a readiness marker");
        CheckNativeFallback(HostSo(), "a matching SO with unverified obstacle exclusion must run native");
        Check(Util.ComputeCalls == 0, "fail-closed gate skips trajectory calculation");
        CheckNoHeroOrGlobalCollisionWrites();
    }

    private static int ExclusionErrors()
        => KingdomEnhancedPlugin.Instance.LogSource.CountContaining("obstacle exclusion failed");

    private static void CrossbowAssetRecoveryTests()
    {
        Test("unloaded crossbow controllers and arrow reference recover without cloning live assets", () =>
        {
            BuildNativeAssets();
            var archer = Managers.Inst.holder.tagCharacterPairs["Archer"].GetComponent<Archer>();
            var animator = archer.GetComponentInChildren<Animator>();
            var oldDeadlands = new RuntimeAnimatorController { name = "archer_soldier_deadlands" };
            Resources.FindAllRegistry.Add(oldDeadlands);
            RunEnsureAssets();
            var attack = HostSo();
            var bolt = HostBoltPrefab();
            var boltArrow = attack._arrowPrefab;

            UnityEngine.Object.Destroy(animator.runtimeAnimatorController);
            UnityEngine.Object.Destroy(archer.soldierAnimator);
            UnityEngine.Object.Destroy(oldDeadlands);
            animator.runtimeAnimatorController = new RuntimeAnimatorController { name = "archer-reloaded" };
            archer.soldierAnimator = new RuntimeAnimatorController { name = "soldier-reloaded" };
            var deadlands = new RuntimeAnimatorController { name = "archer_soldier_deadlands" };
            Resources.FindAllRegistry.Add(deadlands);
            attack._arrowPrefab = null;
            Host.GetField("_loggedApplyAborted", StaticAll).SetValue(null, true);
            int destroys = UnityEngine.Object.DestroyCalls.Count;
            RunEnsureAssets();

            Check(ReferenceEquals(attack, HostSo()) && ReferenceEquals(bolt, HostBoltPrefab()), "live clones retained");
            Check(ReferenceEquals(boltArrow, attack._arrowPrefab), "cached bolt Arrow reattached to the SO");
            Check(ReferenceEquals(animator.runtimeAnimatorController, Host.GetField("_baseAnimatorController", StaticAll).GetValue(null)),
                "native hunter controller refreshed");
            Check(ReferenceEquals(archer.soldierAnimator, PatchRoles_Crossbowman.BaseSoldierAnimator),
                "native soldier controller refreshed");
            Check(ReferenceEquals(deadlands, Host.GetField("_deadlandsController", StaticAll).GetValue(null)),
                "unloaded Deadlands controller immediately replaced");
            Check(!(bool)Host.GetField("_loggedApplyAborted", StaticAll).GetValue(null), "apply diagnostics rearmed");
            Check(UnityEngine.Object.DestroyCalls.Count == destroys, "recovery destroys no live clones");
        });

        Test("missing Deadlands skin backs off while the crossbow remains usable, then retries", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            var attack = HostSo();
            var expected = new RuntimeAnimatorController { name = "archer_soldier_deadlands" };
            Resources.FindAllRegistry.Add(expected);
            int firstScan = Resources.FindAllCalls;
            Time.unscaledTime += 1f;
            RunEnsureAssets();
            Check(Resources.FindAllCalls == firstScan && ReferenceEquals(attack, HostSo()), "optional skin failure respects cooldown");
            Time.unscaledTime += 30f;
            UnitScanCache.Markers = new[] { NewGo("active-crossbow").AddComponent<CrossbowmanMarker>() };
            Host.GetMethod("IntegrityPass", StaticAll).Invoke(null, null);
            Check(Resources.FindAllCalls == firstScan + 1, "resolution scans again after cooldown");
            Check(ReferenceEquals(expected, Host.GetField("_deadlandsController", StaticAll).GetValue(null)),
                "available Deadlands skin is recovered");
        });

        Test("crossbow replaces just the unloaded persistent clone", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            var oldAttack = HostSo();
            var oldBolt = HostBoltPrefab();
            UnityEngine.Object.Destroy(oldAttack);
            RunEnsureAssets();
            var attack = HostSo();
            Check(attack != null && !ReferenceEquals(oldAttack, attack), "missing attack SO replaced");
            Check(ReferenceEquals(oldBolt, HostBoltPrefab()) && ReferenceEquals(oldBolt.GetComponent<Arrow>(), attack._arrowPrefab),
                "surviving bolt is reused by the new SO");

            UnityEngine.Object.Destroy(oldBolt);
            RunEnsureAssets();
            var bolt = HostBoltPrefab();
            Check(bolt != null && !ReferenceEquals(oldBolt, bolt), "missing bolt prefab replaced");
            Check(ReferenceEquals(attack, HostSo()) && ReferenceEquals(bolt.GetComponent<Arrow>(), attack._arrowPrefab),
                "surviving SO now uses the new bolt");
        });
    }

    private static void RunSuite()
    {
        CrossbowRatioEntryTests();
        SupervisorStateTests();
        CrossbowAssetRecoveryTests();

        foreach (bool reskin in new[] { false, true })
            Test(reskin ? "reskinned prefab excludes only Obstacles" : "no-sprite prefab excludes only Obstacles",
                () =>
                {
                    CheckPrefabExclusion(reskin);
                    if (reskin) Check(Resources.BulkLoads.Count == 0, "exact bolt prefab avoids bulk loads");
                });

        Test("a BallistaBolt prefab without a sprite uses only the Objects fallback", () =>
        {
            BuildNativeAssets();
            GameObject unsprited = NewGo("BallistaBolt");
            unsprited.AddComponent<Bolt>();
            unsprited.AddComponent<SpriteRenderer>();
            Resources.LoadRegistry.Add("Prefabs/Objects/BallistaBolt", unsprited);
            RegisterBoltSprite("BackupBolt", exactPath: false);
            RunEnsureAssets();
            GameObject prefab = HostBoltPrefab();
            Check(prefab.GetComponent<SpriteRenderer>().sprite.name == "BackupBolt-sprite", "narrow fallback supplies the sprite");
            Check(prefab.GetComponent<CrossbowBoltScaleLifecycle>() != null, "fallback reskin attaches the scale lifecycle");
            Check(Resources.BulkLoads.Count == 1 && Resources.BulkLoads[0] == "Prefabs/Objects", "no empty-root scan");
        });

        Test("an incomplete Deadlands preload falls back to the full biome animator swap pool", () =>
        {
            var expected = new RuntimeAnimatorController { name = "archer_soldier_deadlands" };
            var fullSwap = new BiomeSwapData();
            fullSwap.animatorSwapPool.Add(new BiomeSwapData.AnimatorSwapData { swap = expected });
            const string biomePath = "Biomes/Deadlands";
            var paths = new string[BiomeHolder.DeadlandsBiomeIndex + 1];
            paths[BiomeHolder.DeadlandsBiomeIndex] = biomePath;
            BiomeHolder.Inst = new BiomeHolder { biomePathStrings = paths, DeadlandsPreload = new BiomeSwapData() };
            BiomeHolder.Inst.DeadlandsPreload.animatorSwapPool.Add(null);
            BiomeHolder.Inst.DeadlandsPreload.animatorSwapPool.Add(new BiomeSwapData.AnimatorSwapData
                { swap = new RuntimeAnimatorController { name = "archer_soldier" } });
            Resources.LoadRegistry.Add(biomePath, new BiomeData { swapData = fullSwap });
            Host.GetMethod("ResolveDeadlandsController", StaticAll).Invoke(null, null);
            Check(ReferenceEquals(expected, Host.GetField("_deadlandsController", StaticAll).GetValue(null)),
                "full Deadlands swap pool supplies archer_soldier_deadlands");
            Check(Resources.BulkLoads.Count == 0, "controller resolution never calls LoadAll");
        });

        Test("repeat configuration is idempotent and null fails closed", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            Arrow bolt = HostSo()._arrowPrefab;
            Check(CrossbowmanBoltWallPierce.ConfigureObstacleExclusion(bolt), "repeat succeeds");
            Check(bolt._collider.excludeLayers.value == (RootExclusion | Obstacles), "repeat preserves the exact mask");
            Check(KingdomEnhancedPlugin.Instance.LogSource.CountContaining("obstacle exclusion ready") == 1,
                "success summary is not repeated");
            Check(!CrossbowmanBoltWallPierce.ConfigureObstacleExclusion(null), "null returns false");
            Check(!CrossbowmanBoltWallPierce.ConfigureObstacleExclusion(new Arrow()), "missing gameObject returns false");
            Check(!CrossbowmanBoltWallPierce.IsObstacleExclusionActiveFor(bolt.gameObject.Pointer)
                && !CrossbowmanBoltWallPierce.IsObstacleExclusionActiveFor(IntPtr.Zero),
                "a failed configuration does not leave the old readiness marker or match zero");
            CheckNativeFallback(HostSo(), "after failed configuration the prefix defers");
        });

        Test("the Arrow collider fallback covers a collider absent from the hierarchy query", () =>
        {
            AssetHost assets = BuildNativeAssets();
            Collider2D child = AddInactiveChildCollider(assets.ArrowGo);
            child.OmitFromHierarchyQuery = true;
            assets.BaseArrow._collider = child;
            RunEnsureAssets();
            Collider2D fallback = HostSo()._arrowPrefab._collider;
            Check(fallback.Pointer != child.Pointer && fallback.gameObject == HostBoltPrefab().Children[0],
                "Instantiate redirects the serialized child reference to the clone");
            Check(fallback.excludeLayers.value == (ChildExclusion | Obstacles), "fallback collider configured");
            Check(child.excludeLayers.value == ChildExclusion, "original child is unchanged");
        });

        Test("the Arrow collider fallback deduplicates separate wrappers by native pointer", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            Arrow bolt = HostSo()._arrowPrefab;
            Collider2D collider = bolt._collider;
            Collider2D alias = new Collider2D { Pointer = collider.Pointer };
            bolt._collider = alias;
            int writes = collider.ExclusionWrites;
            Check(CrossbowmanBoltWallPierce.ConfigureObstacleExclusion(bolt), "configure with alias succeeds");
            Check(collider.ExclusionWrites == writes + 1 && alias.ExclusionWrites == 0,
                "the same native collider is not written via both wrappers");
        });

        Test("missing Obstacles layer fails closed and logs once", () =>
        {
            BuildNativeAssets();
            LayerMask.ObstaclesMissing = true;
            RunEnsureAssets();
            CheckFailedPrefab();
            Arrow bolt = HostSo()._arrowPrefab;
            Check(bolt._collider.excludeLayers.value == RootExclusion, "missing layer made no mask changes");
            Check(!CrossbowmanBoltWallPierce.ConfigureObstacleExclusion(bolt), "repeat still fails closed");
            Check(ExclusionErrors() == 1, "one configuration error logged");
        });

        Test("an Arrow without colliders fails closed", () =>
        {
            AssetHost assets = BuildNativeAssets();
            assets.ArrowGo.Components.Remove(assets.BaseArrow._collider);
            assets.BaseArrow._collider = null;
            RunEnsureAssets();
            CheckFailedPrefab();
            Check(ExclusionErrors() == 1, "missing collider logged once");
        });

        foreach (bool throws in new[] { true, false })
            Test(throws ? "throwing collider write rolls back the earlier successful write"
                : "ineffective collider write fails readback and rolls back the earlier write", () => CheckRollback(throws));

        Test("failed SO clone destroys the bolt and cannot authorize low trajectory", () =>
        {
            AssetHost assets = BuildNativeAssets();
            UnityEngine.Object.FailInstantiateFor = assets.BaseSo;
            RunEnsureAssets();
            var destroyed = UnityEngine.Object.DestroyCalls;
            Check(destroyed.Count == 1 && destroyed[0].name == "KEM_CrossbowBolt" && destroyed[0].Destroyed,
                "the unpublishable bolt was destroyed");
            Check(PatchRoles_Crossbowman.ClonedBoltPrefabPointer == IntPtr.Zero
                && PatchRoles_Crossbowman.ClonedAttackSoPointer == IntPtr.Zero,
                "no partial assets were published");
            Check(!CrossbowmanBoltWallPierce.IsObstacleExclusionActiveFor(destroyed[0].Pointer)
                && !CrossbowmanBoltWallPierce.IsObstacleExclusionActiveFor(PatchRoles_Crossbowman.ClonedBoltPrefabPointer),
                "neither the destroyed bolt nor the empty host identity can authorize a shot");
            CheckNativeFallback(assets.BaseSo, "native SO is not intercepted after a failed clone");
            CheckNoHeroOrGlobalCollisionWrites();

            UnityEngine.Object.FailInstantiateFor = null;
            RunEnsureAssets();
            Check(Select(HostSo(), out _), "a successful retry can authorize the new prefab");
        });

        Test("a different current bolt pointer cannot use the prior prefab's verified exclusion", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            IntPtr configured = HostBoltPrefab().Pointer;
            HostBoltPrefab().Pointer = new IntPtr(1);
            Check(CrossbowmanBoltWallPierce.IsObstacleExclusionActiveFor(configured), "fixture starts with a verified prefab");
            Check(!CrossbowmanBoltWallPierce.IsObstacleExclusionActiveFor(PatchRoles_Crossbowman.ClonedBoltPrefabPointer),
                "current prefab pointer must match");
            CheckNativeFallback(HostSo(), "pointer mismatch alone blocks the otherwise matching SO");
        });

        Test("matching SO and ready prefab choose a lower arc than the native wall-blocked shot", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            ArrowAttack attack = HostSo();
            Util.WallBlocksLowShot = true;
            Vector2 native = NativeShot(attack);
            Check(Util.ParabolaCastCalls == 1, "native reference casts against the wall");

            Vector2 forced = default;
            Check(!RunPrefix(attack, ref forced), "Prefix skips BestShotInternal after producing a result");
            Check(forced.y > 0f && forced.y < native.y, "low solution is flatter than the native blocked high shot");
            Check(Util.ParabolaCastCalls == 1, "Prefix does not call ParabolaCast");
            Util.WallBlocksLowShot = false;
            Eqv(NativeShot(attack), forced, "result matches the native unobstructed solution");
        });

        Test("boosted shots use the boosted magnitude", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            ArrowAttack attack = HostSo();
            Check(Select(attack, out Vector2 normal), "normal trajectory chosen");
            Check(Select(attack, out Vector2 boosted, boosted: true), "boosted trajectory chosen");
            Eq(16f, normal.magnitude, "normal magnitude");
            Eq(20f, boosted.magnitude, "boosted magnitude");
            Check(boosted.y < normal.y, "choosing the boosted magnitude also flattens the angle");
        });

        Test("result is clamped when the returned low solution is not unit length", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            Util.LowShotOverride = new Vector2(3f, 4f);
            Check(Select(HostSo(), out Vector2 result), "oversized solution is handled");
            Eqv(new Vector2(9.6f, 12.8f), result, "low direction is preserved but speed is clamped");
        });

        Test("explicit high arc and out-of-range targets use the native high fallback", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            ArrowAttack attack = HostSo();
            Check(Select(attack, out Vector2 high, forceHigh: true), "explicit high arc is handled");
            Eqv(NativeShot(attack, forceHigh: true), high, "native forced high solution");

            foreach (float direction in new[] { -1f, 1f })
            {
                Check(CrossbowmanBoltWallPierce.TrySelectLowTrajectory(attack, new Vector2(direction * 1000f, 0),
                    Gravity, false, false, false, out Vector2 unreachable), "out-of-range fallback is handled");
                Eqv(new Vector2(direction * 11.313708f, 11.313708f), unreachable, "native 45-degree fallback");
            }
        });

        Test("disabled mod, javelin, and other SOs reach native before solving", () =>
        {
            AssetHost assets = BuildNativeAssets();
            RunEnsureAssets();
            ArrowAttack attack = HostSo();
            CheckNativeFallback(attack, "javelin never enters the arrow solver", javelin: true);
#if KTC_GAME_248
            Vector2 original = new Vector2(2f, 3f);
            Vector2 result = original;
            Check(RunPrefix(attack, ref result, javelin: true), "2.4.8 Prefix forwards the javelin flag");
            Eqv(original, result, "native result slot is untouched when the Prefix defers");
#endif
            ModConfig.Enabled.Value = false;
            CheckNativeFallback(attack, "disabled mod");
            ModConfig.Enabled = null;
            CheckNativeFallback(null, "empty attack");
            CheckNativeFallback(assets.BaseSo, "ordinary archer SO");
            CheckNativeFallback(UnityEngine.Object.Instantiate(assets.BaseSo), "hero private clone, despite sharing arrow prefab");
            GameObject towerBolt = NewGo("TowerBolt");
            towerBolt.AddComponent<Bolt>();
            Collider2D towerCollider = towerBolt.AddComponent<Collider2D>();
            CheckNativeFallback(new ArrowAttack("BallistaAttack"), "native tower Bolt does not share the cloned attack SO");
            Check(towerCollider.excludeLayers.value == 0 && towerBolt.GetComponent<Arrow>() == null,
                "tower Bolt stays on its own native collision path");
            Check(Util.ComputeCalls == 0, "rejected shots never call the solver");
            Check(Select(attack, out _), "uninitialized config does not disable the valid clone");
        });

        Test("nonpositive and nonfinite magnitudes fall back before solving", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            ArrowAttack attack = HostSo();
            foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                attack._shotMagnitude = invalid;
                attack._boostedShotMagnitude = invalid;
                CheckNativeFallback(attack, "invalid normal magnitude " + invalid);
                CheckNativeFallback(attack, "invalid boosted magnitude " + invalid, boosted: true);
            }
            Check(Util.ComputeCalls == 0, "invalid magnitudes never reach solver");
        });

        Test("solver exception returns to native and is logged once", () =>
        {
            BuildNativeAssets();
            RunEnsureAssets();
            Util.ComputeThrows = true;
            CheckNativeFallback(HostSo(), "solver exception does not escape");
            Vector2 original = new Vector2(2f, 3f);
            Vector2 result = original;
            Check(RunPrefix(HostSo(), ref result), "Prefix defers when the solver throws");
            Eqv(original, result, "Prefix does not overwrite the native result slot");
            Check(KingdomEnhancedPlugin.Instance.LogSource.CountContaining("low trajectory failed") == 1,
                "repeated solver exception logs once");
        });

        Test("deadlands followers share the same verified SO and bolt prefab", () =>
        {
            AssetHost assets = BuildNativeAssets();
            RunEnsureAssets();
            Archer follower = NewGo("follower").AddComponent<Archer>();
            follower._arrowAttack = assets.BaseSo;
            follower.ActiveArrowAttack = assets.BaseSo;
            PatchRoles_Crossbowman.ApplySquadCrossbowPackage(follower);
            Check(follower.ActiveArrowAttack == HostSo() && Select(follower.ActiveArrowAttack, out _),
                "follower package authorizes the same verified crossbow trajectory");
        });

        Test("hook contract: 8 crossbowman hooks + 1 BestShotInternal + 2 hero-visuals hooks", CheckHooks);
    }

    private static void CheckPrefabExclusion(bool reskin)
    {
        AssetHost assets = BuildNativeAssets();
        Collider2D sourceChild = AddInactiveChildCollider(assets.ArrowGo);
        if (reskin) RegisterBoltSprite("BallistaBolt");
        Wall wall = NewGo("active-wall").AddComponent<Wall>();
        wall.Colliders.Add(wall.gameObject.AddComponent<Collider2D>());
        UnityEngine.Object.AllObjects.Add(wall);

        RunEnsureAssets();
        GameObject prefab = HostBoltPrefab();
        ArrowAttack attack = HostSo();
        Check(prefab != null && prefab.name == "KEM_CrossbowBolt" && !prefab.activeSelf,
            "dedicated inactive pool template");
        Check(attack != null && attack.Pointer != assets.BaseSo.Pointer
            && PatchRoles_Crossbowman.ClonedAttackSoPointer == attack.Pointer, "cloned SO gate");
        Check(PatchRoles_Crossbowman.ClonedBoltPrefabPointer == prefab.Pointer
            && CrossbowmanBoltWallPierce.IsObstacleExclusionActiveFor(prefab.Pointer), "verified clone pointer gate");
        Check(Managers.Inst.pools.cachedNamePoolPairs[prefab.name].prefab == prefab, "pool uses the verified prefab");
        Eqv(new Vector2(0.6f, 0.7f), attack._arrowOriginOffset, "cloned SO retains the origin offset");
        Eq(16f, attack._shotMagnitude, "shot magnitude x2");
        Eq(20f, attack._boostedShotMagnitude, "boosted magnitude x2");

        Arrow bolt = attack._arrowPrefab;
        Check(bolt.gameObject == prefab && bolt != assets.BaseArrow, "cloned Arrow is on the pooled prefab");
        Eq(2, bolt.hitDamage, "bolt damage");
        Eq(1, assets.BaseArrow.hitDamage, "native arrow damage");
        Check(bolt._alwaysDrawTrail, "bolt always-draw trail");
        Eq(0.25f, bolt._notPerfectTrailLength, "bolt trail length");
        Check((prefab.GetComponent<CrossbowBoltScaleLifecycle>() != null) == reskin, "visual lifecycle follows reskin");
        Check(reskin ? bolt._spriteRenderer.sprite.name == "BallistaBolt-sprite"
            : bolt._spriteRenderer.sprite == assets.BaseSprite, "expected bolt sprite");
        Check(assets.BaseArrow._spriteRenderer.sprite == assets.BaseSprite, "native sprite unchanged");
        Check(reskin || KingdomEnhancedPlugin.Instance.LogSource.Contains("no native Bolt sprite found"),
            "no-sprite downgrade is observable");

        CheckBoltMasks(prefab);
        Check(bolt._collider == prefab.GetComponent<Collider2D>()
            && bolt._collider.ExclusionWrites == assets.BaseArrow._collider.ExclusionWrites + 1,
            "hierarchy and serialized root collider are deduplicated by reference");
        Check(assets.BaseArrow._collider.excludeLayers.value == RootExclusion
            && sourceChild.excludeLayers.value == ChildExclusion, "original Arrow collision masks untouched");
        Check(KingdomEnhancedPlugin.Instance.LogSource.Contains("mask=0x100000, colliders=2"),
            "setup summary reports the mask and unique collider count");

        GameObject pooled = UnityEngine.Object.Instantiate(prefab);
        Check(!pooled.activeSelf && pooled.Pointer != prefab.Pointer, "pool clones the inactive template");
        CheckBoltMasks(pooled);
        pooled.SetActive(true);
        CheckBoltMasks(pooled);
        pooled.SetActive(false);
        pooled.SetActive(true);
        CheckBoltMasks(pooled);
        CheckNoHeroOrGlobalCollisionWrites();
    }

    private static void CheckBoltMasks(GameObject bolt)
    {
        int retainedCollisions = LayerMask.GetMask("Default", "Enemies", "Wildlife", "Player", "Citizens");
        Collider2D[] colliders = bolt.GetComponentsInChildren<Collider2D>(true);
        Check(colliders.Length == 2, "root and inactive child colliders are present");
        Check(colliders[0].excludeLayers.value == (RootExclusion | Obstacles), "root mask preserves prior exclusions");
        Check(colliders[1].excludeLayers.value == (ChildExclusion | Obstacles), "child mask preserves prior exclusions");
        foreach (Collider2D collider in colliders)
            Check((collider.excludeLayers.value & retainedCollisions) == 0,
                "ground, enemies, wildlife, player and citizens are not excluded");
    }

    private static void CheckRollback(bool throws)
    {
        AssetHost assets = BuildNativeAssets();
        Collider2D child = AddInactiveChildCollider(assets.ArrowGo);
        child.OnSetExclusion = mask =>
        {
            if ((mask.value & Obstacles) == 0) return mask;
            if (throws) throw new InvalidOperationException("stub: collider rejected write");
            return mask.value & ~Obstacles;
        };
        RunEnsureAssets();
        CheckFailedPrefab();
        Collider2D[] colliders = HostBoltPrefab().GetComponentsInChildren<Collider2D>(true);
        Check(colliders[0].excludeLayers.value == RootExclusion, "successful root write was rolled back");
        Check(colliders[0].ExclusionWrites == assets.BaseArrow._collider.ExclusionWrites + 2,
            "root was written then restored, not simply skipped");
        Check(colliders[1].excludeLayers.value == ChildExclusion, "child retains the original mask");
        Check(ExclusionErrors() == 1, "configuration failure logged once");
    }

    private static void CheckHooks()
    {
        var targets = new List<string>();
        foreach (Type type in Host.Assembly.GetTypes())
            foreach (HarmonyLib.HarmonyPatch patch in type.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch), false))
                targets.Add(patch.DeclaringType.Name + "." + patch.MethodName);
        targets.Sort(StringComparer.Ordinal);
        string[] expected =
        {
            "Archer.ConvertToHunter", "Archer.IsAvailableForJob", "Archer.OnDisable", "Archer.OnEnable",
            "Arrow.OnEnable", "ArrowAttack.BestShotInternal", "ArrowAttack.FireArrowInternal",
            "Character.Promote", "Pool.FastSpawn", "PoolManager.Init", "World.OnLevelLoaded",
        };
        Check(targets.Count == expected.Length, "exactly 11 hook targets: " + string.Join(", ", targets));
        for (int i = 0; i < expected.Length; i++)
            Check(targets[i] == expected[i], "hook " + i + " must be " + expected[i]);

        Type pierce = typeof(CrossbowmanBoltWallPierce);
        Check(pierce.IsAbstract && pierce.IsSealed && !typeof(MonoBehaviour).IsAssignableFrom(pierce),
            "bolt obstacle exclusion is a static class, not an injected component");
        Check(HasNoHarmonyAttributes(pierce) && HasNoHarmonyAttributes(typeof(HeroArcherWallPierce)),
            "collision helpers declare no Harmony hooks");

        MethodInfo target = typeof(ArrowAttack).GetMethod("BestShotInternal", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo prefix = typeof(ArrowAttack_BestShotInternal_CrossbowmanLowTrajectory_Patch).GetMethod("Prefix", StaticAll);
        foreach (ParameterInfo parameter in prefix.GetParameters())
        {
            if (parameter.Name.StartsWith("__", StringComparison.Ordinal)) continue;
            Check(Array.Exists(target.GetParameters(), p => p.Name == parameter.Name && p.ParameterType == parameter.ParameterType),
                "Prefix binds to the native argument " + parameter.Name);
        }
    }

    /// <summary>
    /// 读档重算 supervisor 生命周期（2026-09-29）：既有 15s scaled 等待不变、按真实结果发布
    /// Waiting/Completed/Failed/Disabled、换代后旧协程不得重算或写状态。
    /// </summary>
    private static void SupervisorStateTests()
    {
        Test("supervisor waits scaled 15s, then publishes honest recompute counts", () =>
        {
            PrepareSelectionAssets();
            ModConfig.CrossbowRecruitmentRatio.Value = .25f;
            var units = new List<Archer>();
            for (int i = 0; i < 8; i++) units.Add(NewRecruit("supervisor-" + i).archer);
            var world = NewWorld();
            Managers.Inst = new Managers { world = world };
            System.Collections.IEnumerator routine = PatchRoles_Crossbowman.SupervisorRoutine(world);
            Check(routine.MoveNext(), "wait window starts");
            Check(routine.Current is WaitForSeconds wait && wait.seconds == 15f,
                "first wait is the existing scaled WaitForSeconds(15) - pause only delays it");
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Waiting,
                "HUD-facing state is waiting during the window");
            Check(CrossbowmanLifecycle.Applied.Count == 0, "no recompute before the wait elapses");
            Check(routine.MoveNext(), "recompute ran and the integrity wait is queued");
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Completed, "completed after full apply");
            Check(CrossbowmanLifecycle.Applied.Count == 2, "25% of 8 eligible: two selected and attempted");
            Check(CrossbowmanLifecycle.IsCrossbowman(units[3]) && CrossbowmanLifecycle.IsCrossbowman(units[7]),
                "active identity only on the selected slots");
            Check(KingdomEnhancedPlugin.Instance.LogSource.Contains("eligible=8 selected=2 applied=2 active=2"),
                "one honest line distinguishes eligible/selected/applied/active");
        });

        Test("new world restarts waiting; the stale routine cannot write state or recompute", () =>
        {
            PrepareSelectionAssets();
            for (int i = 0; i < 4; i++) NewRecruit("stale-" + i);
            var worldA = NewWorld();
            Managers.Inst = new Managers { world = worldA };
            System.Collections.IEnumerator a = PatchRoles_Crossbowman.SupervisorRoutine(worldA);
            Check(a.MoveNext(), "world A waiting");
            var worldB = NewWorld();
            Managers.Inst.world = worldB; // 管理器已切到新世界（新 routine 由 OnLevelLoaded 启动）
            System.Collections.IEnumerator b = PatchRoles_Crossbowman.SupervisorRoutine(worldB);
            Check(b.MoveNext(), "world B restarts waiting");
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Waiting, "new world does not inherit the old state");
            Check(!a.MoveNext(), "stale routine exits before recomputing");
            Check(CrossbowmanLifecycle.Applied.Count == 0, "stale world never applied");
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Waiting, "stale routine never wrote state");
            Check(b.MoveNext(), "new world recompute runs");
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Completed, "new world completes");
            Check(CrossbowmanLifecycle.Applied.Count == 1, "new world applied its selected slot only");
            Check(KingdomEnhancedPlugin.Instance.LogSource.CountContaining("recompute on load") == 1,
                "exactly one recompute line across the world switch");
        });

        Test("manager switched but no new routine started: the old routine exits without recompute or state write", () =>
        {
            PrepareSelectionAssets();
            for (int i = 0; i < 4; i++) NewRecruit("window-" + i);
            var worldA = NewWorld();
            Managers.Inst = new Managers { world = worldA };
            System.Collections.IEnumerator a = PatchRoles_Crossbowman.SupervisorRoutine(worldA);
            Check(a.MoveNext(), "world A waiting with the manager on A");
            Managers.Inst.world = NewWorld(); // 管理器已换世界，但新 routine 还没 MoveNext（_supervisorWorld 仍是 A）
            Check(!a.MoveNext(), "old routine exits before touching the new world");
            Check(CrossbowmanLifecycle.Applied.Count == 0, "no recompute in the unowned window");
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Waiting,
                "no Completed/Failed write in the unowned window");
            Check(KingdomEnhancedPlugin.Instance.LogSource.CountContaining("recompute on load") == 0, "no recompute line");
        });

        Test("apply failure keeps failed state with selected != applied", () =>
        {
            PrepareSelectionAssets();
            ModConfig.CrossbowRecruitmentRatio.Value = .5f;
            var units = new List<Archer>();
            for (int i = 0; i < 4; i++) units.Add(NewRecruit("partial-" + i).archer);
            CrossbowmanLifecycle.Failed.Add(units[1]);
            var world = NewWorld();
            Managers.Inst = new Managers { world = world };
            System.Collections.IEnumerator routine = PatchRoles_Crossbowman.SupervisorRoutine(world);
            routine.MoveNext();
            routine.MoveNext();
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Failed, "failed state instead of false success");
            Check(CrossbowmanLifecycle.Applied.Count == 2, "both selected targets were attempted");
            Check(!CrossbowmanLifecycle.IsCrossbowman(units[1]), "failed target has no active identity");
            string log = string.Join("\n", KingdomEnhancedPlugin.Instance.LogSource.Lines);
            Check(log.Contains("eligible=4 selected=2 applied=1 active=1"), "reports selected vs applied honestly");
            Check(log.Contains("status=failed"), "failure is labelled");
        });

        Test("component without active identity is not counted as applied", () =>
        {
            PrepareSelectionAssets();
            ModConfig.CrossbowRecruitmentRatio.Value = 1f;
            var units = new List<Archer>();
            for (int i = 0; i < 2; i++) units.Add(NewRecruit("identity-" + i).archer);
            CrossbowmanLifecycle.IdentityMissing.Add(units[0]);
            var world = NewWorld();
            Managers.Inst = new Managers { world = world };
            System.Collections.IEnumerator routine = PatchRoles_Crossbowman.SupervisorRoutine(world);
            routine.MoveNext();
            routine.MoveNext();
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Failed,
                "marker present but Active=false is not success");
            string log = string.Join("\n", KingdomEnhancedPlugin.Instance.LogSource.Lines);
            Check(log.Contains("eligible=2 selected=2 applied=2 active=1"), "active count reflects real identities");
        });

        Test("disabled mod publishes disabled and recompute exception publishes failed", () =>
        {
            PrepareSelectionAssets();
            NewRecruit("disabled-0");
            ModConfig.Enabled.Value = false;
            var world = NewWorld();
            Managers.Inst = new Managers { world = world };
            System.Collections.IEnumerator routine = PatchRoles_Crossbowman.SupervisorRoutine(world);
            routine.MoveNext();
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Waiting, "wait window entered even when disabled");
            routine.MoveNext();
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Disabled, "disabled is not completed");
            Check(CrossbowmanLifecycle.Applied.Count == 0, "no apply while disabled");
            Check(KingdomEnhancedPlugin.Instance.LogSource.CountContaining("recompute on load") == 0, "no success line while disabled");

            ModConfig.Enabled.Value = true;
            UnityEngine.Object.FindObjectsOfTypeThrows = true;
            var worldB = NewWorld();
            Managers.Inst.world = worldB;
            System.Collections.IEnumerator faulted = PatchRoles_Crossbowman.SupervisorRoutine(worldB);
            faulted.MoveNext();
            faulted.MoveNext();
            Check(PatchRoles_Crossbowman.RecomputeState == CrossbowRecomputeState.Failed, "recompute exception is a failure");
        });
    }

    private static void CrossbowRatioEntryTests()
    {
        Test("four-slot ratio policy, invalid inputs, overflow continuity", () =>
        {
            float[] ratios = { .25f, .5f, .75f, 1f };
            string[] expected = { "0001", "0101", "0111", "1111" };
            for (int r = 0; r < ratios.Length; r++)
                for (int i = 0; i < 12; i++)
                    Check(CrossbowRatioPolicy.Selected(i, ratios[r]) == (expected[r][i & 3] == '1'),
                        "ratio=" + ratios[r] + " eligible=" + i);
            foreach (float invalid in new[] { 0f, .37f, 2f, float.NaN, float.PositiveInfinity })
            {
                Check(CrossbowRatioPolicy.Normalize(invalid) == .25f, "invalid ratio defaults to 25%");
                Check(CrossbowRatioPolicy.Selected(3, invalid) && !CrossbowRatioPolicy.Selected(2, invalid),
                    "invalid ratio keeps fourth-only selection");
            }
            Check(CrossbowRatioPolicy.Selected(int.MaxValue, .25f)
                && CrossbowRatioPolicy.Selected(int.MinValue, 1f)
                && !CrossbowRatioPolicy.Selected(int.MinValue, .25f),
                "signed wrap preserves four-slot cycle");
            Check(CrossbowRatioPolicy.SnapSlider(.25f) == .25f
                && CrossbowRatioPolicy.SnapSlider(.49f) == .5f
                && CrossbowRatioPolicy.SnapSlider(.74f) == .75f
                && CrossbowRatioPolicy.SnapSlider(.99f) == 1f
                && CrossbowRatioPolicy.SnapSlider(float.NaN) == .25f,
                "four UI detents and invalid raw fallback");
        });

        foreach (float ratio in new[] { .25f, .5f, .75f, 1f })
        {
            float selectedRatio = ratio;
            Test("real bow promotion entry " + (int)(ratio * 100f) + "%", () =>
            {
                PrepareSelectionAssets();
                ModConfig.CrossbowRecruitmentRatio.Value = selectedRatio;
                var units = new List<Archer>();
                for (int i = 0; i < 8; i++)
                {
                    (Character character, Archer archer) = NewRecruit("bow-" + i);
                    units.Add(archer);
                    PatchRoles_Crossbowman.OnBowPromoted(character);
                }
                for (int i = 0; i < units.Count; i++)
                    Check(CrossbowmanLifecycle.Applied.Contains(units[i])
                        == CrossbowRatioPolicy.Selected(i, selectedRatio), "promotion selected at eligible slot " + i);
                Check(CrossbowmanLifecycle.Stripped.Count == 8, "all eligible new lives clean prior marker");
            });
        }

        Test("hero, firearm and knight follower do not Strip or consume the promotion count", () =>
        {
            PrepareSelectionAssets();
            ModConfig.CrossbowRecruitmentRatio.Value = .5f;
            (Character first, Archer firstArcher) = NewRecruit("first");
            PatchRoles_Crossbowman.OnBowPromoted(first); // slot 1 -> normal
            (Character paid, Archer hero) = NewRecruit("paid-hero");
            HeroRecruitment.Purchased.Add(paid);
            PatchRoles_Crossbowman.OnBowPromoted(paid);
            (Character armed, Archer musketeer) = NewRecruit("musketeer");
            MusketeerIdentity.Marked.Add(armed.gameObject);
            PatchRoles_Crossbowman.OnBowPromoted(armed);
            (Character follower, Archer knightFollower) = NewRecruit("knight-follower");
            knightFollower._knight = new Knight();
            PatchRoles_Crossbowman.OnBowPromoted(follower);
            (Character second, Archer secondArcher) = NewRecruit("second");
            PatchRoles_Crossbowman.OnBowPromoted(second); // still slot 2 -> crossbow
            Check(CrossbowmanLifecycle.Applied.Count == 1
                && ReferenceEquals(CrossbowmanLifecycle.Applied[0], secondArcher), "only second ordinary recruit selected");
            Check(CrossbowmanLifecycle.Stripped.Count == 2
                && CrossbowmanLifecycle.Stripped.Contains(firstArcher)
                && CrossbowmanLifecycle.Stripped.Contains(secondArcher), "three special roles untouched before Strip");
            Check((int)Host.GetField("_bowPromoteCount", StaticAll).GetValue(null) == 2,
                "special roles do not consume ordinary counter");
        });

        Test("one paid hero stays untouched across promotion then load recompute", () =>
        {
            PrepareSelectionAssets();
            ModConfig.CrossbowRecruitmentRatio.Value = 1f;
            (Character paid, Archer hero) = NewRecruit("same-paid-hero");
            HeroRecruitment.Purchased.Add(paid);
            hero.gameObject.AddComponent<CrossbowmanMarker>();
            PatchRoles_Crossbowman.OnBowPromoted(paid);
            Check(CrossbowmanLifecycle.Applied.Count == 0 && CrossbowmanLifecycle.Stripped.Count == 0
                && (int)Host.GetField("_bowPromoteCount", StaticAll).GetValue(null) == 0,
                "paid career protects the same object in the bow promotion entry");
            RunLoadRecompute();
            Check(CrossbowmanLifecycle.Applied.Count == 0 && CrossbowmanLifecycle.Stripped.Count == 0,
                "paid career protects that same object in the load entry");
        });

        Test("changing ratio affects the next new recruit only", () =>
        {
            PrepareSelectionAssets();
            (Character first, _) = NewRecruit("first");
            PatchRoles_Crossbowman.OnBowPromoted(first); // 25%, no selection
            ModConfig.CrossbowRecruitmentRatio.Value = .5f;
            (Character second, Archer selected) = NewRecruit("second");
            PatchRoles_Crossbowman.OnBowPromoted(second); // second slot now selected
            Check(CrossbowmanLifecycle.Applied.Count == 1
                && ReferenceEquals(CrossbowmanLifecycle.Applied[0], selected), "next recruit reads current setting");
            Check(UnityEngine.Object.FindObjectsOfTypeCalls == 0, "setting change never scans existing actors");
        });

        foreach (float ratio in new[] { .25f, .5f, .75f, 1f })
        {
            float selectedRatio = ratio;
            Test("real load recompute entry " + (int)(ratio * 100f) + "%", () =>
            {
                PrepareSelectionAssets();
                ModConfig.CrossbowRecruitmentRatio.Value = selectedRatio;
                var units = new List<Archer>();
                for (int i = 0; i < 8; i++) units.Add(NewRecruit("load-" + i).archer);
                (Character paid, Archer hero) = NewRecruit("load-hero");
                HeroRecruitment.Purchased.Add(paid);
                hero.gameObject.AddComponent<CrossbowmanMarker>(); // skipped, not stripped
                (Character armed, Archer musketeer) = NewRecruit("load-musketeer");
                MusketeerIdentity.Marked.Add(armed.gameObject);
                (Character follower, Archer knightFollower) = NewRecruit("load-follower");
                knightFollower._knight = new Knight();
                RunLoadRecompute();
                for (int i = 0; i < units.Count; i++)
                    Check(CrossbowmanLifecycle.Applied.Contains(units[i])
                        == CrossbowRatioPolicy.Selected(i, selectedRatio), "load selected at eligible slot " + i);
                Check(!CrossbowmanLifecycle.Applied.Contains(hero)
                    && !CrossbowmanLifecycle.Stripped.Contains(hero)
                    && !CrossbowmanLifecycle.Applied.Contains(musketeer)
                    && !CrossbowmanLifecycle.Applied.Contains(knightFollower), "excluded roles untouched on load");
                Check(UnityEngine.Object.FindObjectsOfTypeCalls == 1, "one existing load scan, no extra scan");
            });
        }

        Test("one load batch keeps its ratio snapshot", () =>
        {
            PrepareSelectionAssets();
            for (int i = 0; i < 8; i++) NewRecruit("batch-" + i);
            CrossbowmanLifecycle.OnApply = _ => ModConfig.CrossbowRecruitmentRatio.Value = 1f;
            RunLoadRecompute();
            Check(CrossbowmanLifecycle.Applied.Count == 2,
                "first 25% Apply mutates setting but this batch remains 25%");
        });
    }

    private static (Character character, Archer archer) NewRecruit(string name)
    {
        GameObject go = NewGo(name);
        Character character = go.AddComponent<Character>();
        Archer archer = go.AddComponent<Archer>();
        UnityEngine.Object.AllObjects.Add(archer);
        return (character, archer);
    }

    private static void PrepareSelectionAssets()
    {
        GameObject bolt = NewGo("selection-bolt");
        Host.GetField("_crossbowBoltPrefab", StaticAll).SetValue(null, bolt);
        Host.GetField("_crossbowAttackSO", StaticAll).SetValue(null, new ArrowAttack { _arrowPrefab = bolt.AddComponent<Arrow>() });
    }

    private static void RunLoadRecompute()
        => Host.GetMethod("RecomputeOnLoad", StaticAll).Invoke(null, null);

    private static bool HasNoHarmonyAttributes(Type type)
    {
        if (type.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch), false).Length > 0) return false;
        foreach (MethodInfo method in type.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
        {
            if (method.GetCustomAttributes(typeof(HarmonyLib.HarmonyPrefix), false).Length > 0) return false;
            if (method.GetCustomAttributes(typeof(HarmonyLib.HarmonyPostfix), false).Length > 0) return false;
            if (method.GetCustomAttributes(typeof(HarmonyLib.HarmonyFinalizer), false).Length > 0) return false;
        }
        return true;
    }
}
