// Source-linked Android tests for the real banner, including the observer postfixes.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    private static int _passed, _failed;
    private static readonly Type Banner = typeof(HeavyShieldBanner);

    private static void Check(bool ok, string label)
    {
        if (ok) { _passed++; return; }
        _failed++;
        Console.WriteLine("FAIL " + label);
    }

    private static MethodInfo Observer(string name, Type owner, string target)
    {
        var type = Banner.GetNestedType(name, BindingFlags.NonPublic);
        var patch = type?.GetCustomAttribute<HarmonyPatch>();
        var postfix = type?.GetMethod("Postfix", PrivateStatic);
        Check(patch?.TargetType == owner && patch.TargetMethod == target
            && postfix?.IsDefined(typeof(HarmonyPostfix), false) == true, name + " patches " + target);
        return postfix;
    }

    private static long ActivationWatermark() =>
        (long)Banner.GetField("_nextActivation", PrivateStatic).GetValue(null);

    private static GameObject InScene(long pointer, float x, Transform parent = null)
    {
        var transform = new Transform { Pointer = new IntPtr(pointer), position = new Vector3 { x = x }, Parent = parent };
        var go = new GameObject { Pointer = new IntPtr(pointer + 1), transform = transform, scene = new Scene { handle = 11 } };
        transform.gameObject = go;
        return go;
    }

    private static int Main()
    {
        var activate = Observer("ActivateObserver", typeof(Player), nameof(Player.ActivateFormation));
        var disable = Observer("DisableObserver", typeof(Formation), nameof(Formation.OnDisable));
        if (activate == null || disable == null) return Report();

        const long world = 123456;
        var campaign = new HeavyShieldCampaignToken("campaign", new IntPtr(7), new IntPtr(8), 9,
            HeavyShieldIdentityPhase.Loaded);
        var layer = InScene(world, 0f).transform;
        var formation = new Formation
        {
            Pointer = new IntPtr(20), gameObject = InScene(21, 0f, layer), side = Formation.Side.Left,
            Types = new[] { Formation.UnitTypes.Pikemen, Formation.UnitTypes.None },
            units = new FormationUnit[2], UnitSpacing = new[] { .5f, 1f },
            Anchors = new[] { -9f, -9.8f }, overrideMoveSpeed = 2f, isActiveAndEnabled = false
        };
        var pikeRoot = InScene(23, -9f, layer);
        formation.units[0] = new Pikeman
        {
            GetGO = pikeRoot, Owner = formation, _damageable = new Damageable { gameObject = pikeRoot }
        };
        formation.units[1] = new FormationUnit { GetGO = InScene(25, -9.8f, layer), Owner = formation };
        var player = new Player { Pointer = new IntPtr(27), gameObject = InScene(28, 1.6f, layer), _formation = formation };
        Managers.Inst = new Managers { world = new World { gameLayer = layer }, kingdom = new Kingdom { playerOne = player } };
        var session = new HeavyShieldIdentity.Session { Land = 3, World = world };
        var receipt = new Guid("00000000-0000-0000-0000-0000000000a1");
        const long life = 5;
        var candidates = new List<HeavyShieldBannerCandidate>
        {
            new(receipt, life, -1, 1.5f, true),
            new(new Guid("00000000-0000-0000-0000-0000000000b2"), 6, -1, 2.5f, true),
        };

        void Activate(bool runOriginal)
        {
            if (runOriginal) player.ActivateFormation();
            activate.Invoke(null, new object[] { player, runOriginal });
        }

        void Tick() => HeavyShieldBanner.Tick(campaign, world, candidates, true);

        void CheckNoCapture(string label)
        {
            Check(!HeavyShieldBanner.IsAssigned(receipt, life)
                && !HeavyShieldBanner.TryGetOrder(receipt, life, out var absent) && absent == default, label);
        }

        foreach (var (context, identity, landSession) in new (string, HeavyShieldCampaignToken?, HeavyShieldIdentity.Session)[]
        {
            ("missing identity", null, session),
            ("missing session", campaign, null),
            ("missing land", campaign, new HeavyShieldIdentity.Session { Land = -1, World = world }),
        })
        {
            HeavyShieldIdentity.Campaign = identity;
            HeavyShieldIdentity.Current = landSession;
            Activate(true);
            Tick();
            CheckNoCapture(context + " fails closed");
            Check(ActivationWatermark() == 0, context + " consumes no activation token");
        }
        Check(KingdomEnhancedPlugin.Instance.LogSource.Calls == 1, "context diagnostic is emitted once");

        HeavyShieldIdentity.Campaign = campaign;
        HeavyShieldIdentity.Current = session;
        Activate(false);
        Tick();
        CheckNoCapture("skipped native activation and context recovery do not synthesize a capture");
        Check(ActivationWatermark() == 0, "skipped native activation consumes no token");

        Activate(true);
        Check(ActivationWatermark() == 1 && !HeavyShieldBanner.IsAssigned(receipt, life),
            "activation records one token and waits for Tick to select");
        Tick();
        Check(HeavyShieldBanner.IsAssigned(receipt, life) && !HeavyShieldBanner.IsAssigned(receipt, life + 1)
            && !HeavyShieldBanner.IsAssigned(candidates[1].Receipt, candidates[1].Life),
            "Tick binds the nearest eligible receipt and life only");
        Check(HeavyShieldBanner.TryGetOrder(receipt, life, out var order)
            && order == new HeavyShieldBannerOrder(-9.4f, -1, 2f, false) && formation.LastAnchorSlot == 0,
            "order uses the live pike front, side offset and native speed");
        Check(!HeavyShieldBanner.TryGetOrder(receipt, life + 1, out _), "wrong life cannot read an order");

        formation.RejectLayoutReads = true;
        CheckHold("directed musketeer transaction", () => PatchMusketeerFormation.DirectedTransaction = formation,
            () => PatchMusketeerFormation.DirectedTransaction = null);
        CheckHold("dirty fleet rows", () => PatchWorld_FleetBoatFormation.DirtyRows = formation,
            () => PatchWorld_FleetBoatFormation.DirtyRows = null);
        formation.RejectLayoutReads = false;
        Check(HeavyShieldBanner.TryGetOrder(receipt, life, out var resumed) && resumed == order,
            "clean layout resumes the original order");

        disable.Invoke(null, new object[] { formation, false });
        Check(HeavyShieldBanner.IsAssigned(receipt, life), "skipped native disable leaves capture active");
        formation.OnDisable();
        disable.Invoke(null, new object[] { formation, true });
        CheckNoCapture("disable observer clears assignment immediately");
        Tick();
        CheckNoCapture("Tick does not recreate a disabled capture");
        HeavyShieldBanner.Reset();
        Check(ActivationWatermark() == 1, "capture teardown does not reuse or advance the activation token");

        return Report();

        void CheckHold(string source, Action setDirty, Action clearDirty)
        {
            setDirty();
            Check(HeavyShieldBanner.TryGetOrder(receipt, life, out var hold)
                && hold == new HeavyShieldBannerOrder(0f, -1, 0f, true),
                source + " holds without reading the temporary layout");
            clearDirty();
        }
    }

    private static int Report()
    {
        Console.WriteLine($"PASS {_passed} assertions / {_failed} failed (ANDROID source-linked banner escort)");
        return _failed == 0 ? 0 : 1;
    }
}
