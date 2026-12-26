using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;
using Wait = Coatsink.Common.Wait;

// 自由弓手夜间射击带（α′ + 安全走廊，archer-night-band）回归套件。两层覆盖：
//  A. 模块级（PatchRoles_ArcherNightBand.TryTakeRedirect）：门序矩阵/三分支深度
//     预检（浅位 [1.5,2.3)/中带放行/深位 [3.2,4.0]）/边界（==Floor/Floor−ε/[Floor,Cap]）/
//     带闸与下沿 −2.5/两侧与中性侧/带内确定性/火枪手纳入/白天零变化/遥测预算/
//     零字段写/权限。
//  B. 真实前缀集成（archerband 抽取：DayAssembleSpreadPrefix + MirrorNightArcherGoal +
//     NightParkedFollowerSweep）：浅/深位改写落点与递归守卫、墙外镜像抬到 ≥Floor、
//     排除项逐帧 goal 零改写、弩手通道优先、sweep 目标 ≤Cap 带与三态通道。
//  C. 深度钳制下界（archerband 抽取：ClampGuardDepthIndex + DepthClampPass）：负索引
//     钳到本拍 per-archer cap 的算术不变式、pass 门与心跳 neg/minDepth 对账。
internal static class Program
{
    private static int passed, failed;
    private const float Eps = 1e-4f;
    private const float Cap = PatchRoles_ArcherNightBand.Cap;
    private const float Spread = PatchRoles_ArcherNightBand.BandSpread;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Eq(float expected, float actual, string message)
    {
        if (MathF.Abs(expected - actual) > Eps) throw new Exception($"{message}: expected {expected}, got {actual}");
    }

    private static void Eq<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{message}: expected {expected}, got {actual}");
    }

    private static void InBand(float depth, string message) =>
        Check(depth >= Cap - Spread - Eps && depth <= Cap + Eps, $"{message}: depth {depth} outside [Cap-{Spread}, Cap]");

    private static void InShallowBand(float depth, string message) =>
        Check(depth >= PatchRoles_ArcherNightBand.Floor - Eps
            && depth <= PatchRoles_ArcherNightBand.Floor + Spread + Eps,
            $"{message}: depth {depth} outside [Floor, Floor+{Spread}]");

    private static void Test(string name, Action body)
    {
        Managers.Inst = new Managers();
        ModConfig.Enabled.Value = true;
        NetworkBigBoss.HasWorldAuth = true;
        PatchRoles_CrossbowDefense.NightGoal = false;
        PatchRoles_CrossbowDefense.Pullbacks = 0;
        SquadFollowGuard.WallArcher = true;
        SquadFollowGuard.WallFollower = true;
        UnityEngine.Random.NextFraction = 0f;
        Mover.FloatIntercept = null;
        UnitScanCache.Archers = System.Array.Empty<Archer>();
        ResetBandState();
        ResetPrefixState();
        KingdomEnhancedPlugin.Instance.LogSource.Infos.Clear();
        KingdomEnhancedPlugin.Instance.LogSource.Errors.Clear();
        try
        {
            body();
            Eq(0, KingdomEnhancedPlugin.Instance.LogSource.Errors.Count, "production error logs");
            passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception e)
        {
            failed++;
            Console.WriteLine("FAIL " + name + ": " + e.GetBaseException().Message);
        }
    }

    // ---- 状态重置（生产私有静态；与 expedition-follow 的私有字段重置同款） ----
    private static void ResetBandState()
    {
        var t = typeof(PatchRoles_ArcherNightBand);
        t.GetField("_nightLogs", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, 0);
        t.GetField("_firstMismatchLogged", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, false);
    }

    private static void ResetPrefixState()
    {
        var t = typeof(PatchWorld_DefenseSpacing);
        t.GetField("_inSetGoalRedirect", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, false);
        t.GetField("_loggedNightMirror", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, false);
        t.GetField("_loggedNightRegoal", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, false);
        t.GetField("_loggedNightRelocate", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, false);
        t.GetField("_loggedDepthClamp", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, false);
        t.GetField("_loggedHeartbeat", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, false);
    }

    // ---- C. 深度钳制下界（negative-guard-depth）工具 ----
    // 规格推导（非公式复制）：钳制落点 = 仍能放进深度带（≤Cap）的最大索引。生产
    // helper 经 source-extractor archerband 逐字抽入；pass 抽取真身按 3s 节拍调用
    //（测试推进 Unity 时钟越过下发点，走真实时钟门）。
    private static int LargestFittingIndex(float min, float spacing, float random)
    {
        int k = 0;
        while (min + (k + 1) * spacing + random <= Cap + Eps) k++;
        return k;
    }

    private static void RunDepthClamp()
    {
        UnityEngine.Time.unscaledTime += 10f;
        var method = typeof(PatchWorld_DefenseSpacing)
            .GetMethod("DepthClampPass", BindingFlags.Static | BindingFlags.NonPublic);
        if (method == null) throw new Exception("extracted DepthClampPass missing");
        method.Invoke(null, null);
    }

    private static void RearmDepthClampLog()
    {
        typeof(PatchWorld_DefenseSpacing)
            .GetField("_loggedDepthClamp", BindingFlags.Static | BindingFlags.NonPublic)
            ?.SetValue(null, false);
    }

    private static string DepthScanLine() =>
        Infos.LastOrDefault(s => s.Contains("[DefenseSpacing] first scan:"));

    // ---- 抽取产物入口 ----
    private static bool Intercept(Mover mover, float goal, ref float speed, ref Wait result)
    {
        var method = typeof(Mover_DefenseSpacing_DayAssemble_Spread_Patch)
            .GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
        if (method == null) throw new Exception("extracted SetGoal prefix hook missing");
        object[] args = { mover, goal, speed, result };
        bool run = (bool)method.Invoke(null, args);
        speed = (float)args[2];
        result = (Wait)args[3];
        return run;
    }

    private static void Sweep(Kingdom kingdom, params Archer[] archers)
    {
        var method = typeof(PatchWorld_DefenseSpacing)
            .GetMethod("NightParkedFollowerSweep", BindingFlags.Static | BindingFlags.NonPublic);
        if (method == null) throw new Exception("extracted night parked sweep missing");
        method.Invoke(null, new object[] { kingdom, archers });
    }

    // ---- 夹具 ----
    private static void Night() => Managers.Inst.director.currentTime = 20f;

    private static (Archer a, Mover m) NewArcher(Side side = Side.Right, float x = 96f)
    {
        var go = new GameObject();
        var a = go.AddComponent<Archer>();
        var m = go.AddComponent<Mover>();
        a._mover = m;
        a._guardSide = side;
        a._character = go.AddComponent<Character>();
        a._damageable = go.AddComponent<Damageable>();
        go.transform.position = new Vector3(x);
        return (a, m);
    }

    private static bool Redirect(Archer a, float goal, out float target) =>
        PatchRoles_ArcherNightBand.TryTakeRedirect(a, goal, out target);

    private static void Main()
    {
        Test("day crowd spread excludes boarding archers from goals and overlap pairs", () =>
        {
            Managers.Inst.director.currentTime = 12f;
            var (embarked, embarkedMover) = NewArcher(Side.Right, 80f);
            var (targeting, targetingMover) = NewArcher(Side.Right, 80f);
            var (targetOnly, targetMover) = NewArcher(Side.Right, 80f);
            var (ordinary, ordinaryMover) = NewArcher(Side.Right, 80f);
            ordinary.WallDuty = false;
            embarked._embarkee.IsEmbarked = true;
            targeting._embarkee.IsTargetingEmbarkable = true;
            targetOnly._embarkee.EmbarkableTarget = new object();
            var spread = typeof(PatchWorld_DefenseSpacing)
                .GetMethod("DayCrowdSpread", BindingFlags.Static | BindingFlags.NonPublic);
            var boardingCrowd = new[] { embarked, targeting, targetOnly, ordinary };
            spread.Invoke(null, new object[] { Managers.Inst.kingdom, boardingCrowd, boardingCrowd.Length });
            Eq(0, embarkedMover.NativeFloatGoals, "embarked archer keeps boarding goal");
            Eq(0, targetingMover.NativeFloatGoals, "targeting flag keeps boarding goal");
            Eq(0, targetMover.NativeFloatGoals, "target reference alone keeps boarding goal");
            Eq(0, ordinaryMover.NativeFloatGoals, "boarding units do not crowd an ordinary archer");

            var (neighbor, neighborMover) = NewArcher(Side.Right, 80f);
            neighbor.WallDuty = false;
            neighbor._embarkee = null;
            var mixedCrowd = new[] { embarked, targeting, targetOnly, ordinary, neighbor };
            spread.Invoke(null, new object[] { Managers.Inst.kingdom, mixedCrowd, mixedCrowd.Length });
            Eq(1, ordinaryMover.NativeFloatGoals, "ordinary crowded archer still spreads");
            Eq(1, neighborMover.NativeFloatGoals, "ordinary archer without Embarkee still spreads");
            Eq(0, embarkedMover.NativeFloatGoals + targetingMover.NativeFloatGoals + targetMover.NativeFloatGoals,
                "boarding units remain excluded when two ordinary archers overlap");
        });

        Test("day crowd spread preserves retreat goals", () =>
        {
            Managers.Inst.director.currentTime = 12f;
            var spread = typeof(PatchWorld_DefenseSpacing)
                .GetMethod("DayCrowdSpread", BindingFlags.Static | BindingFlags.NonPublic);

            void Verify(string reason, bool isSafe, bool wallDuty, float returnTime, int neighborGoals)
            {
                var kingdom = Managers.Inst.kingdom;
                kingdom.isSafe = isSafe;
                var (archer, mover) = NewArcher(Side.Right, 80f);
                var (neighbor, neighborMover) = NewArcher(Side.Right, 80f);
                archer.WallDuty = wallDuty;
                archer.returnToWallTime = returnTime;
                neighbor.WallDuty = false;
                var crowd = new[] { archer, neighbor };
                spread.Invoke(null, new object[] { kingdom, crowd, crowd.Length });
                Eq(0, mover.NativeFloatGoals, reason);
                Eq(neighborGoals, neighborMover.NativeFloatGoals, "neighbor spreads only if safe");
            }

            Verify("unsafe kingdom", false, false, 23f, 0);
            Verify("native wall duty", true, true, 23f, 1);
            Verify("exact return time", true, false, 12f, 1);
            Verify("immediate recall", true, false, -100f, 1);
        });

        // ================= A. 模块级 =================

        Test("deep right-side guard goal lands deterministically in the shooting band", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            Check(Redirect(a, 90f, out float target), "deep goal redirected");
            InBand(100f - target, "right target");
            for (int i = 0; i < 4; i++)
            {
                Check(Redirect(a, 90f, out float again), "repeat redirect");
                Eq(target, again, "same instanceID → stable target");
            }
            Check(Infos.Count >= 1 && Infos.All(s => s.Contains("[ArcherNightBand/redirect]")),
                "redirect telemetry only");
        });

        Test("deep left-side guard goal mirrors the same band", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Left);
            Check(Redirect(a, -90f, out float target), "deep left goal redirected");
            InBand((-100f - target) * -1f, "left target");
            Check(target < 0f && target > -100f, "target stays inside the left half");
        });

        Test("shallow kill-zone guard goal moves up into [Floor, Floor+spread)", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            Check(Redirect(a, 99f, out float target), "depth 1 (kill zone) redirected");
            InShallowBand(100f - target, "shallow right target");
            for (int i = 0; i < 3; i++)
            {
                Check(Redirect(a, 99f, out float again), "repeat redirect");
                Eq(target, again, "same instanceID → stable shallow target");
            }
            // 墙外近区（镜像窄带内）也由走廊接管：101.5 → 墙内 [1.5,2.3)
            var (b, _) = NewArcher(Side.Right);
            Check(Redirect(b, 101.5f, out float outsideNear), "outside-near-band shallow goal redirected");
            InShallowBand(100f - outsideNear, "outside-near target");
        });

        Test("corridor boundaries: ==Floor passes, Floor−ε rewrites, Cap passes", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            Check(!Redirect(a, 98.5f, out _), "depth == Floor passes untouched");
            var (b, _) = NewArcher(Side.Right);
            Check(Redirect(b, 98.5005f, out float t), "depth Floor−ε is a shallow candidate");
            InShallowBand(100f - t, "Floor−ε target");
            var (c, _) = NewArcher(Side.Right);
            Check(!Redirect(c, 97f, out _), "depth 3 inside [Floor,Cap] passes");
            Check(!Redirect(c, 96f, out _), "depth == Cap passes untouched");
            var (d, _) = NewArcher(Side.Right);
            Check(Redirect(d, 95.5f, out float deepT), "depth 4.5 (> Cap) is a deep candidate");
            InBand(100f - deepT, "deep target");
        });

        Test("shallow non-wall-state targets pass silently (key negative)", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            a.behaviour.latestGoto = 10;               // 追击/任务态：非城墙态
            Check(!Redirect(a, 99f, out _), "off-wall state shallow goal passes");
            var (b, _) = NewArcher(Side.Right);
            b.WallDuty = false;                        // ShouldGoToWall false
            Check(!Redirect(b, 99f, out _), "non-wall-duty shallow goal passes");
            Eq(0, Infos.Count, "silent gate leaves telemetry untouched");
        });

        Test("shallow goals beyond the −2.5 outside edge pass with an explicit band mismatch", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            Check(!Redirect(a, 103f, out _), "depth −3 state-8 goal passes");
            Check(Infos.Count == 1 && Infos[0].Contains("reason=band"), "lower edge is explicit");
            var (b, _) = NewArcher(Side.Right);
            Check(!Redirect(b, 106f, out _), "depth −6 passes");
            Eq(1, Infos.Count, "first-only mismatch telemetry");
        });

        Test("middle band and non-finite goals pass through untouched", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            Check(!Redirect(a, 98.5f, out _), "depth 1.5 (== Floor) passes");
            Check(!Redirect(a, 96.5f, out _), "depth 3.5 passes");
            Check(!Redirect(a, 96f, out _), "depth 4 (== Cap) passes");
            Check(!Redirect(a, float.NaN, out _), "NaN goal passes");
            Check(!Redirect(a, float.PositiveInfinity, out _), "infinite goal passes");
            Eq(0, Infos.Count, "middle band never logs");
        });

        Test("band gate caps only native-formula-scale targets", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            Check(Redirect(a, 88f, out _), "depth 12 (== allowed with nativeDepth 1) redirects");
            var (b, _) = NewArcher(Side.Right);
            Check(!Redirect(b, 87.5f, out _), "depth 12.5 beyond allowed stays native");
            var (c, _) = NewArcher(Side.Right);
            c._minDistanceFromWall = 20f;
            Check(Redirect(c, 80f, out _), "extreme native depth 20 passes max(12, native+1) = 21");
            var (d, _) = NewArcher(Side.Right);
            Check(!Redirect(d, 50f, out _), "unrelated deep goal (depth 50) stays native");
            Check(Infos.Any(s => s.Contains("[ArcherNightBand/mismatch]") && s.Contains("reason=band")),
                "first mismatch names the band gate");
        });

        Test("exclusion matrix leaves every qualified-but-excluded archer native", () =>
        {
            var entries = new (string, Action<Archer>)[]
            {
                ("knight follower", a => a._knight = new Knight()),
                ("guard slot", a => a._guardSlot = new GuardSlot()),
                ("in guard slot", a => a.inGuardSlot = true),
                ("tower height", a => a.transform.position = new Vector3(a.transform.position.x, 3f, 0f)),
                ("formation", a => a.Formation = new Formation()),
                ("player control", a => a.ControlRequested = true),
                ("inert", a => a._character.inert = true),
                ("grabbed", a => a._character.grabbed = true),
                ("stationary", a => a._character.isStationary = true),
                ("no character", a => a._character = null),
                ("embarked", a => a._embarkee.IsEmbarked = true),
                ("targeting embarkable", a => a._embarkee.IsTargetingEmbarkable = true),
                ("embarkable target", a => a._embarkee.EmbarkableTarget = new object()),
                ("crossbowman", a => a.Crossbow = true),
                ("hero", a => a.Hero = true),
                ("dead", a => a._damageable.isDead = true),
                ("not wall duty", a => a.WallDuty = false),
                ("off wall state", a => a.behaviour.latestGoto = 10),
                ("no behaviour", a => a.behaviour = null),
            };
            foreach (var entry in entries)
            {
                Night();
                var (a, _) = NewArcher(Side.Right);
                entry.Item2(a);
                bool r = Redirect(a, 90f, out _);
                Check(!r, "excluded: " + entry.Item1);
            }
            Check(Infos.Any(s => s.Contains("[ArcherNightBand/mismatch]")), "first mismatch recorded");
        });

        Test("the same exclusion set rejects shallow candidates", () =>
        {
            var entries = new (string, Action<Archer>)[]
            {
                ("knight follower", a => a._knight = new Knight()),
                ("guard slot", a => a._guardSlot = new GuardSlot()),
                ("in guard slot", a => a.inGuardSlot = true),
                ("tower height", a => a.transform.position = new Vector3(a.transform.position.x, 3f, 0f)),
                ("formation", a => a.Formation = new Formation()),
                ("player control", a => a.ControlRequested = true),
                ("inert", a => a._character.inert = true),
                ("grabbed", a => a._character.grabbed = true),
                ("stationary", a => a._character.isStationary = true),
                ("no character", a => a._character = null),
                ("embarked", a => a._embarkee.IsEmbarked = true),
                ("targeting embarkable", a => a._embarkee.IsTargetingEmbarkable = true),
                ("embarkable target", a => a._embarkee.EmbarkableTarget = new object()),
                ("crossbowman", a => a.Crossbow = true),
                ("hero", a => a.Hero = true),
                ("dead", a => a._damageable.isDead = true),
                ("not wall duty", a => a.WallDuty = false),
                ("off wall state", a => a.behaviour.latestGoto = 10),
                ("no behaviour", a => a.behaviour = null),
            };
            foreach (var entry in entries)
            {
                Night();
                var (a, _) = NewArcher(Side.Right);
                entry.Item2(a);
                Check(!Redirect(a, 99f, out _), "shallow excluded: " + entry.Item1);
            }
        });

        Test("musketeers take the corridor like ordinary archers, formation still passes", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            a.Musketeer = true;
            Check(Redirect(a, 99f, out float shallow), "musketeer shallow goal redirected");
            InShallowBand(100f - shallow, "musketeer shallow band");
            var (b, _) = NewArcher(Side.Left);
            b.Musketeer = true;
            Check(Redirect(b, -99f, out float left), "musketeer left goal redirected");
            InShallowBand((-100f - left) * -1f, "musketeer left band");
            Check(left < -96f && left > -100f, "left target stays inside the corridor");
            var (c, _) = NewArcher(Side.Right);
            c.Musketeer = true;
            Check(Redirect(c, 90f, out float deep), "musketeer deep goal redirected");
            InBand(100f - deep, "musketeer deep band");
            var (d, _) = NewArcher(Side.Right);
            d.Musketeer = true;
            d.Formation = new Formation();
            Check(!Redirect(d, 99f, out _), "formation musketeer shallow passes native");
            var (e, _) = NewArcher(Side.Right);
            e.Musketeer = true;
            e.Formation = new Formation();
            Check(!Redirect(e, 90f, out _), "formation musketeer deep passes native");
        });

        Test("shallow target depth is stable per instance and spread across ids", () =>
        {
            Night();
            var depths = new List<float>();
            var archers = new List<Archer>();
            for (int i = 0; i < 32; i++)
            {
                var (a, _) = NewArcher(Side.Right);
                archers.Add(a);
                Check(Redirect(a, 99f, out float t), "batch shallow redirect");
                depths.Add(100f - t);
            }
            Check(depths.All(d => d >= PatchRoles_ArcherNightBand.Floor - Eps
                && d <= PatchRoles_ArcherNightBand.Floor + Spread + Eps), "all inside [Floor, Floor+spread]");
            Check(depths.Distinct().Count() > 1, "hash actually spreads ids");
            for (int i = 0; i < archers.Count; i++)
            {
                Check(Redirect(archers[i], 99f, out float t), "repeat redirect");
                Eq(depths[i], 100f - t, "stable per instance");
            }
        });

        Test("first mismatch names the failing gate", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            a.Crossbow = true;
            Check(!Redirect(a, 90f, out _), "crossbowman excluded");
            Check(Infos.Count == 1 && Infos[0].Contains("reason=crossbowman"), "mismatch carries the gate name");
        });

        Test("neutral guard side resolves to the wall nearest the goal", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Neutral);
            Check(Redirect(a, 90f, out float right), "deep goal on the right redirects");
            InBand(100f - right, "right band");
            var (b, _) = NewArcher(Side.Neutral);
            Check(Redirect(b, -90f, out float left), "deep goal on the left redirects");
            InBand((-100f - left) * -1f, "left band");
        });

        Test("target depth is stable per instance and spread across ids", () =>
        {
            Night();
            var depths = new List<float>();
            var archers = new List<Archer>();
            for (int i = 0; i < 64; i++)
            {
                var (a, _) = NewArcher(Side.Right);
                archers.Add(a);
                Check(Redirect(a, 90f, out float t), "batch redirect");
                depths.Add(100f - t);
            }
            Check(depths.All(d => d >= Cap - Spread - Eps && d <= Cap + Eps), "all inside the band");
            Check(depths.Distinct().Count() > 1, "hash actually spreads ids");
            for (int i = 0; i < archers.Count; i++)
            {
                Check(Redirect(archers[i], 90f, out float t), "repeat redirect");
                Eq(depths[i], 100f - t, "stable per instance");
            }
        });

        Test("night window edges are inclusive", () =>
        {
            var (a, _) = NewArcher(Side.Right);
            Managers.Inst.director.currentTime = 17.5f;
            Check(Redirect(a, 90f, out _), "17.5 is night");
            var (b, _) = NewArcher(Side.Right);
            Managers.Inst.director.currentTime = 5.5f;
            Check(Redirect(b, 90f, out _), "5.5 is night");
            var (c, _) = NewArcher(Side.Right);
            Managers.Inst.director.currentTime = 17.49f;
            Check(!Redirect(c, 90f, out _), "17.49 is day");
        });

        Test("daytime is untouched and refills the nightly telemetry budget", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            Check(Redirect(a, 90f, out _), "night redirect");
            Managers.Inst.director.currentTime = 12f;
            var (b, _) = NewArcher(Side.Right);
            Check(!Redirect(b, 90f, out _), "daytime untouched");
            Eq(1, Infos.Count, "daytime adds no log");
            Night();
            var (c, _) = NewArcher(Side.Right);
            Check(Redirect(c, 90f, out _), "next night redirect");
            Eq(2, Infos.Count, "budget refilled after daytime");
        });

        Test("nightly telemetry budget is a hard six lines", () =>
        {
            Night();
            for (int i = 0; i < 8; i++)
            {
                var (a, _) = NewArcher(Side.Right);
                Check(Redirect(a, 90f, out _), "batch redirect");
            }
            Eq(6, Infos.Count, "six lines max");
            var (x, _) = NewArcher(Side.Right);
            x.Crossbow = true;
            Check(!Redirect(x, 90f, out _), "excluded after budget");
            Eq(6, Infos.Count, "no seventh line");
            Managers.Inst.director.currentTime = 12f;
            var (y, _) = NewArcher(Side.Right);
            Check(!Redirect(y, 90f, out _), "day resets");
            Eq(6, Infos.Count, "day itself adds nothing");
            Night();
            var (z, _) = NewArcher(Side.Right);
            Check(Redirect(z, 90f, out _), "new night redirect");
            Eq(7, Infos.Count, "one fresh line after reset");
        });

        Test("mod switch and authority gate all rewrites", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            ModConfig.Enabled.Value = false;
            Check(!Redirect(a, 90f, out _), "mod off");
            ModConfig.Enabled.Value = true;
            NetworkBigBoss.HasWorldAuth = false;
            Check(!Redirect(a, 90f, out _), "client");
            Eq(0, Infos.Count, "gated calls log nothing");
        });

        Test("redirect writes no actor fields (zero persistent writes)", () =>
        {
            Night();
            var (a, _) = NewArcher(Side.Right);
            int depth = a._guardDepth;
            float min = a._minDistanceFromWall, spacing = a._unitSpacingAtWall, random = a._guardRandomOffset;
            Vector3 pos = a.transform.position;
            Check(Redirect(a, 90f, out _), "redirect");
            Eq(depth, a._guardDepth, "guardDepth untouched");
            Eq(min, a._minDistanceFromWall, "min untouched");
            Eq(spacing, a._unitSpacingAtWall, "spacing untouched");
            Eq(random, a._guardRandomOffset, "random untouched");
            Check(pos.x == a.transform.position.x && pos.y == a.transform.position.y, "position untouched");

            var (b, _) = NewArcher(Side.Right);
            int shallowDepth = b._guardDepth;
            float shallowMin = b._minDistanceFromWall, shallowSpacing = b._unitSpacingAtWall,
                shallowRandom = b._guardRandomOffset;
            Check(Redirect(b, 99f, out _), "shallow redirect");
            Eq(shallowDepth, b._guardDepth, "shallow: guardDepth untouched");
            Eq(shallowMin, b._minDistanceFromWall, "shallow: min untouched");
            Eq(shallowSpacing, b._unitSpacingAtWall, "shallow: spacing untouched");
            Eq(shallowRandom, b._guardRandomOffset, "shallow: random untouched");
        });

        // ================= B. 真实前缀集成 =================

        Test("extracted prefix rewrites a deep archer goal under the recursion guard", () =>
        {
            Night();
            Mover.FloatIntercept = Intercept;
            var (a, m) = NewArcher(Side.Right);
            Wait redirected = m.SetGoal(90f, 2f);
            Check(redirected != null && ReferenceEquals(redirected, m.LastWait), "band redirect returns the native Wait");
            Eq(1, m.NativeFloatGoals, "one native goal execution (no recursion)");
            InBand(100f - m.Goal, "native goal replaced by a band target");
            Eq(2f, m.Speed, "existing speed chain preserved");
            Wait sentinel = new(), result = sentinel;
            float speed = 2f;
            Check(Intercept(m, 97f, ref speed, ref result), "middle-band goal passes through");
            Check(ReferenceEquals(sentinel, result), "pass-through preserves the incoming result");
            Wait native = m.SetGoal(97f, speed);
            Check(native != null && ReferenceEquals(native, m.LastWait), "native call returns its own Wait");
            Eq(2, m.NativeFloatGoals, "guard cleared: next goal lands normally");
            Eq(97f, m.Goal, "middle-band goal untouched");
        });

        Test("deep left-side goal is rewritten through the prefix with the left sign", () =>
        {
            Night();
            Mover.FloatIntercept = Intercept;
            var (a, m) = NewArcher(Side.Left, -96f);
            m.SetGoal(-90f, 2f);
            Eq(1, m.NativeFloatGoals, "one execution");
            InBand((-100f - m.Goal) * -1f, "left band");
            Check(m.Goal < -90f, "moved toward the left wall");
        });

        Test("extracted prefix rewrites a shallow kill-zone goal into the corridor", () =>
        {
            Night();
            Mover.FloatIntercept = Intercept;
            var (a, m) = NewArcher(Side.Right);
            m.SetGoal(99f, 2f);
            Eq(1, m.NativeFloatGoals, "one native goal execution (no recursion)");
            InShallowBand(100f - m.Goal, "shallow goal moved into [1.5,2.3)");
            Eq(2f, m.Speed, "existing speed chain preserved");
        });

        Test("prefix dispatches a musketeer shallow goal into the corridor", () =>
        {
            Night();
            Mover.FloatIntercept = Intercept;
            var (a, m) = NewArcher(Side.Right);
            a.Musketeer = true;
            m.SetGoal(99f, 2f);
            Eq(1, m.NativeFloatGoals, "musketeer corridor redirect recorded once");
            InShallowBand(100f - m.Goal, "musketeer target inside [1.5,2.3)");
        });

        Test("outside-narrow-band mirror lifts the target above the kill-band floor", () =>
        {
            Night();
            Mover.FloatIntercept = Intercept;
            var (a, m) = NewArcher(Side.Right);
            a.behaviour.latestGoto = 10;             // 非城墙态：走廊放行，镜像接管
            Wait result = m.SetGoal(101.5f, 2f);     // 墙外 1.5：镜像目标深度 2.25
            Check(result != null && ReferenceEquals(result, m.LastWait), "wall mirror returns the native Wait");
            Eq(1, m.NativeFloatGoals, "mirror redirect recorded once");
            Eq(97.75f, m.Goal, "mirrored to Floor+0.5×1.5 = 2.25 inside (Floor 1.5)");
            Check(100f - m.Goal >= PatchRoles_ArcherNightBand.Floor - Eps,
                "mirror target clears the corridor floor");
        });

        Test("excluded formation goals stay native even when reissued every frame", () =>
        {
            Night();
            Mover.FloatIntercept = Intercept;
            var (a, m) = NewArcher(Side.Right);
            a.Formation = new Formation();
            for (int i = 0; i < 10; i++) m.SetGoal(90f, 2f);
            Eq(10, m.NativeFloatGoals, "every issue lands native");
            Eq(90f, m.Goal, "goal never rewritten");

            var (b, n) = NewArcher(Side.Right);
            b.Formation = new Formation();
            for (int i = 0; i < 10; i++) n.SetGoal(99f, 2f);
            Eq(10, n.NativeFloatGoals, "shallow formation issue lands native too");
            Eq(99f, n.Goal, "shallow goal never rewritten");
        });

        Test("crossbowman deep goals never enter the archer band", () =>
        {
            Night();
            Mover.FloatIntercept = Intercept;
            var (a, m) = NewArcher(Side.Right);
            a.Crossbow = true;
            m.SetGoal(90f, 2f);
            Eq(1, m.NativeFloatGoals, "crossbow goal native");
            Eq(90f, m.Goal, "unchanged by the archer band");
        });

        Test("crossbowman wall goal still takes the crossbow deepening path", () =>
        {
            Night();
            Mover.FloatIntercept = Intercept;
            PatchRoles_CrossbowDefense.NightGoal = true;
            PatchRoles_CrossbowDefense.NightGoalX = 94f;
            var (a, m) = NewArcher(Side.Right);
            a.Crossbow = true;
            Wait result = m.SetGoal(90f, 2f);
            Check(result != null && ReferenceEquals(result, m.LastWait), "crossbow redirect returns the native Wait");
            Eq(1, m.NativeFloatGoals, "single redirect");
            Eq(94f, m.Goal, "crossbow target wins");
        });

        Test("daytime knight spread returns the redirected native Wait", () =>
        {
            Managers.Inst.kingdom.isDaytime = true;
            Mover.FloatIntercept = Intercept;
            var go = new GameObject();
            go.AddComponent<Knight>().DayAssembling = true;
            var mover = go.AddComponent<Mover>();
            Wait result = mover.SetGoal(104f, 4f);
            Eq(1, mover.NativeFloatGoals, "single daytime redirect");
            Eq(103.5f, mover.Goal, "spread target replaces the native goal");
            Check(result != null && ReferenceEquals(result, mover.LastWait), "day spread returns the native Wait");
        });

        Test("knight movers never enter the archer band", () =>
        {
            Night();
            Mover.FloatIntercept = Intercept;
            var kg = new GameObject();
            kg.AddComponent<Knight>();
            var km = kg.AddComponent<Mover>();
            km.SetGoal(50f, 4f);
            Eq(1, km.NativeFloatGoals, "knight goal reaches native");
            Eq(50f, km.Goal, "unchanged");
        });

        Test("parked sweep relocates outside archers into the ≤Cap band", () =>
        {
            Night();
            var (a, m) = NewArcher(Side.Right, 102f); // 墙外 depth −2
            UnityEngine.Random.NextFraction = 0f;    // 下界 Cap−2
            Sweep(Managers.Inst.kingdom, a);
            Eq(1, m.NativeFloatGoals, "one relocation goal");
            Eq(98f, m.Goal, "lower bound wall-2");
            float depth = (100f - m.Goal) * 1f;
            Check(depth <= Cap + Eps && depth >= Cap - 2f - Eps, "inside the ≤Cap band");

            var (b, n) = NewArcher(Side.Right, 102f);
            UnityEngine.Random.NextFraction = 1f;    // 上界 Cap
            Sweep(Managers.Inst.kingdom, b);
            Eq(1, n.NativeFloatGoals, "upper bound goal");
            Eq(96f, n.Goal, "upper bound wall-4");
        });

        foreach (var (side, x, goalX) in new[]
        {
            (Side.Right, 130f, 98f),
            (Side.Left, -130f, -98f),
            (Side.Right, 130f, 100f), // The wall line is also a valid return target.
        })
        {
            Test($"parked sweep preserves the {side} running return goal at {goalX}", () =>
            {
                Night();
                var (archer, mover) = NewArcher(side, x);
                mover.SetGoal(goalX, archer.runSpeed);

                Sweep(Managers.Inst.kingdom, archer);

                Eq(1, mover.NativeFloatGoals, "sweep did not reissue the goal");
                Eq(goalX, mover.Goal, "return goal preserved");
                Eq(archer.runSpeed, mover.Speed, "running speed preserved");
            });
        }

        Test("parked sweep replaces an active goal outside the wall", () =>
        {
            Night();
            var (archer, mover) = NewArcher(Side.Right, 130f);
            mover.SetGoal(115f, archer.walkSpeed);

            Sweep(Managers.Inst.kingdom, archer);

            Eq(2, mover.NativeFloatGoals, "sweep issued one correction");
            Eq(98f, mover.Goal, "corrected to wall-2");
            Eq(archer.walkSpeed, mover.Speed, "walks to the fallback goal");
        });

        Test("parked sweep replaces a stopped return goal", () =>
        {
            Night();
            var (archer, mover) = NewArcher(Side.Right, 130f);
            mover.SetGoal(98f, archer.runSpeed);
            mover._movingToGoal.value = false;
            UnityEngine.Random.NextFraction = 1f;

            Sweep(Managers.Inst.kingdom, archer);

            Eq(2, mover.NativeFloatGoals, "sweep issued one correction");
            Eq(96f, mover.Goal, "corrected to wall-4");
            Eq(archer.walkSpeed, mover.Speed, "walks to the fallback goal");
        });

        Test("parked sweep skips towers, in-band archers and keeps both alternate channels", () =>
        {
            Night();
            var (tower, tm) = NewArcher(Side.Right, 102f);
            tower.inGuardSlot = true;
            var (high, hm) = NewArcher(Side.Right, 102f);
            high.transform.position = new Vector3(102f, 3f, 0f);
            var (inside, im) = NewArcher(Side.Right, 97f); // 墙内 depth 3
            Sweep(Managers.Inst.kingdom, tower, high, inside);
            Eq(0, tm.NativeFloatGoals, "tower slot skipped");
            Eq(0, hm.NativeFloatGoals, "tower height skipped");
            Eq(0, im.NativeFloatGoals, "in-band archer untouched");

            var kg = new GameObject();
            var k = kg.AddComponent<Knight>();
            var (f, fm) = NewArcher(Side.Right, 102f);
            f._knight = k;
            Sweep(Managers.Inst.kingdom, f);
            Eq(0, fm.NativeFloatGoals, "follower takes the re-goal path only");
            Eq(1, fm.ObjectGoals, "native follow reissued");
            Check(ReferenceEquals(kg, fm.ObjectGoal), "goal is the knight object");
            Eq(-1f, fm.ObjectOffset, "native knightFollowDistance offset");
            Eq(Mover.OffsetMode.Formation, fm.ObjectMode, "native formation mode");

            var (x, xm) = NewArcher(Side.Right, 102f);
            x.Crossbow = true;
            Sweep(Managers.Inst.kingdom, x);
            Eq(0, xm.NativeFloatGoals, "crossbow relocation left to its pullback");
            Eq(1, PatchRoles_CrossbowDefense.Pullbacks, "crossbow pullback invoked");
        });

        Test("parked sweep is a no-op by day", () =>
        {
            Managers.Inst.director.currentTime = 12f;
            var (a, m) = NewArcher(Side.Right, 102f);
            Sweep(Managers.Inst.kingdom, a);
            Eq(0, m.NativeFloatGoals, "daytime sweep writes nothing");
        });

        // ================= C. 深度钳制下界（negative-guard-depth） =================

        Test("clamp helper: negative indices clamp to the tick cap at the band rear", () =>
        {
            // 实机事故参数（E 盘 shoplock 会话）：min=1.75 spacing=0.11 rnd=0.06。
            const float min = 1.75f, spacing = 0.11f, random = 0.06f;
            int cap = LargestFittingIndex(min, spacing, random);
            Check(cap > 0, "fixture cap is a real index");
            foreach (int d in new[] { -1, -24, -29, -64 })
            {
                int clamped = PatchWorld_DefenseSpacing.ClampGuardDepthIndex(d, min, spacing, random);
                Eq(cap, clamped, "d=" + d + " clamps to the per-archer cap");
                float effective = min + clamped * spacing + random;
                Check(effective > Cap - spacing - Eps && effective <= Cap + Eps,
                    "d=" + d + " effective depth " + effective + " outside (Cap-spacing, Cap]");
                Eq(clamped, PatchWorld_DefenseSpacing.ClampGuardDepthIndex(clamped, min, spacing, random),
                    "d=" + d + " clamp is a fixpoint");
            }
        });

        Test("clamp helper: in-range pass-through and cap+1 upper clamp", () =>
        {
            const float min = 1f, spacing = 1f, random = 0f;
            int cap = LargestFittingIndex(min, spacing, random);
            Check(cap >= 1, "fixture has a real cap");
            Eq(0, PatchWorld_DefenseSpacing.ClampGuardDepthIndex(0, min, spacing, random), "d=0 untouched");
            Eq(cap, PatchWorld_DefenseSpacing.ClampGuardDepthIndex(cap, min, spacing, random), "d=cap untouched");
            Eq(2, PatchWorld_DefenseSpacing.ClampGuardDepthIndex(2, min, spacing, random), "mid in-range untouched");
            Eq(cap, PatchWorld_DefenseSpacing.ClampGuardDepthIndex(cap + 1, min, spacing, random), "cap+1 upper clamp");
            Eq(cap, PatchWorld_DefenseSpacing.ClampGuardDepthIndex(9999, min, spacing, random), "far over-range upper clamp");
        });

        Test("clamp helper: rnd sweep keeps results inside [0, cap] and the band", () =>
        {
            int[] depths = { -64, -24, -1, 0, 1, 3, 6, 7, 12, 9999 };
            foreach (float random in new[] { -0.25f, 0f, 0.25f })
                foreach (float spacing in new[] { 0.11f, 1f })
                    foreach (float min in new[] { 1.75f, 1f })
                    {
                        int cap = LargestFittingIndex(min, spacing, random);
                        foreach (int d in depths)
                        {
                            int result = PatchWorld_DefenseSpacing.ClampGuardDepthIndex(d, min, spacing, random);
                            string ctx = "min=" + min + " spacing=" + spacing + " rnd=" + random + " d=" + d;
                            Check(result >= 0, ctx + ": result negative");
                            bool inRange = d >= 0 && d <= cap;
                            if (inRange) Eq(d, result, ctx + ": in-range changed");
                            else Eq(cap, result, ctx + ": out-of-range not at cap");
                            float effective = min + result * spacing + random;
                            Check(effective <= Cap + Eps, ctx + ": effective " + effective + " above Cap");
                            if (!inRange && result > 0)
                                Check(effective > Cap - spacing - Eps, ctx + ": clamp not at the rear");
                        }
                    }
        });

        Test("clamp helper: min beyond the band floors the cap at index 0", () =>
        {
            const float min = 8f, spacing = 1f, random = 0f;
            Eq(0, PatchWorld_DefenseSpacing.ClampGuardDepthIndex(-24, min, spacing, random), "negative clamps to 0");
            Eq(0, PatchWorld_DefenseSpacing.ClampGuardDepthIndex(0, min, spacing, random), "0 in range, unchanged");
            Eq(0, PatchWorld_DefenseSpacing.ClampGuardDepthIndex(5, min, spacing, random), "positive clamps to 0");
        });

        Test("depth pass: negative guard index clamps to the cap, heartbeat logs neg and minDepth", () =>
        {
            var (a, _) = NewArcher(Side.Right);
            a._guardDepth = -24;
            a._minDistanceFromWall = 1.75f;
            a._unitSpacingAtWall = 0.11f;
            a._guardRandomOffset = 0.06f;
            UnitScanCache.Archers = new[] { a };
            RunDepthClamp();
            int cap = LargestFittingIndex(1.75f, 0.11f, 0.06f);
            Eq(cap, a._guardDepth, "negative index rewritten to the per-archer cap");
            float effective = 1.75f + a._guardDepth * 0.11f + 0.06f;
            Check(effective > Cap - 0.11f - Eps && effective <= Cap + Eps, "landed at the band rear");
            string scan = DepthScanLine();
            Check(scan != null && scan.Contains("neg=1") && scan.Contains("minDepth=-24"),
                "neg= and minDepth= in the heartbeat");
            Check(scan != null && scan.Contains("d=" + cap) && !scan.Contains("d=-"),
                "sample shows the clamped value only");
        });

        Test("depth pass: the next scan sees the clamped field and reports neg=0", () =>
        {
            var (a, _) = NewArcher(Side.Right);
            a._guardDepth = -64;
            a._minDistanceFromWall = 1.75f;
            a._unitSpacingAtWall = 0.11f;
            a._guardRandomOffset = 0.06f;
            UnitScanCache.Archers = new[] { a };
            RunDepthClamp();
            int cap = a._guardDepth;
            Check(cap > 0, "first scan rewrote the negative index");
            // 心跳每世界一次：重置 one-shot 观测第二拍扫描（生产由下一世界/重载观测）。
            RearmDepthClampLog();
            RunDepthClamp();
            Eq(cap, a._guardDepth, "second scan leaves the in-range field untouched");
            string scan = DepthScanLine();
            Check(scan != null && scan.Contains("neg=0") && scan.Contains("minDepth=" + cap),
                "second scan reports no negative indices");
        });

        Test("depth pass: side and spacing gates leave negative indices untouched", () =>
        {
            var (neutral, _) = NewArcher(Side.Neutral);
            neutral._guardDepth = -24;
            neutral._minDistanceFromWall = 1.75f;
            neutral._unitSpacingAtWall = 0.11f;
            neutral._guardRandomOffset = 0.06f;
            UnitScanCache.Archers = new[] { neutral };
            RunDepthClamp();
            Eq(-24, neutral._guardDepth, "Neutral side gate skips the write");
            string scan = DepthScanLine();
            Check(scan != null && scan.Contains("d=-24") && scan.Contains("neg=0"),
                "Neutral archer sampled but not clamped");

            var (thin, _) = NewArcher(Side.Right);
            thin._guardDepth = -24;
            thin._minDistanceFromWall = 1.75f;
            thin._unitSpacingAtWall = 0.01f;
            thin._guardRandomOffset = 0.06f;
            UnitScanCache.Archers = new[] { thin };
            RearmDepthClampLog();
            RunDepthClamp();
            Eq(-24, thin._guardDepth, "spacing<=0.01 gate skips the write");
            scan = DepthScanLine();
            Check(scan != null && scan.Contains("d=-24") && scan.Contains("neg=0"),
                "thin-spacing archer sampled but not clamped");
        });

        Test("depth pass: over-range positives keep the upper clamp, in-range untouched", () =>
        {
            var (over, _) = NewArcher(Side.Right);
            over._guardDepth = 30;
            over._minDistanceFromWall = 1f;
            over._unitSpacingAtWall = 1f;
            over._guardRandomOffset = 0f;
            var (atCap, _) = NewArcher(Side.Right);
            atCap._guardDepth = 3;
            atCap._minDistanceFromWall = 1f;
            atCap._unitSpacingAtWall = 1f;
            atCap._guardRandomOffset = 0f;
            var (zero, _) = NewArcher(Side.Right);
            zero._guardDepth = 0;
            zero._minDistanceFromWall = 1f;
            zero._unitSpacingAtWall = 1f;
            zero._guardRandomOffset = 0f;
            UnitScanCache.Archers = new[] { over, atCap, zero };
            RunDepthClamp();
            Eq(LargestFittingIndex(1f, 1f, 0f), over._guardDepth, "upper clamp rewritten to cap");
            Eq(3, atCap._guardDepth, "d=cap left untouched");
            Eq(0, zero._guardDepth, "d=0 left untouched");
            string scan = DepthScanLine();
            Check(scan != null && scan.Contains("clamped=1") && scan.Contains("neg=0"),
                "one upper clamp, no lower clamp");
            Check(scan != null && scan.Contains("maxDepth=30") && scan.Contains("minDepth=0"),
                "raw depth distribution logged");
        });

        Console.WriteLine($"RESULT {passed} passed, {failed} failed");
        Environment.ExitCode = failed == 0 ? 0 : 1;
    }

    private static List<string> Infos => KingdomEnhancedPlugin.Instance.LogSource.Infos;
}
