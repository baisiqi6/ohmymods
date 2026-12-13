// Coin courier visuals regression suite (managed doubles; no Unity runtime, no game).
// Verifies the frame table / phase math, the view lifecycle, the teleport-FX handle/generation
// contract, injected resource-failure cleanup, and cross-checks the runtime tables against the
// generated manifest.json. Passing this suite does not establish real rendering or in-game
// behaviour; the contact sheet / GIF previews and the in-game pass own that evidence.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    private static int passed, failed;
    private static string[] arguments = Array.Empty<string>();
    private static readonly BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    private static int Main(string[] args)
    {
        arguments = args;
        if (args.Length >= 2 && args[0] == "--preview-samples")
        {
            KingdomEnhancedPlugin.Instance = new KingdomEnhancedPlugin();
            DumpPreviewSamples(args[1]);
            return 0;
        }
        KingdomEnhancedPlugin.Instance = new KingdomEnhancedPlugin();

        Test("pose table covers the approved layout", PoseTableCoversLayout);
        Test("loop poses wrap on authored durations", LoopPosesWrap);
        Test("one-shot poses clamp and reject invalid phases", OneShotPosesClamp);
        Test("phase sweep stays inside each pose range", PhaseSweepStaysInRange);
        Test("view lifecycle keeps absolute mod sorting and reuses reference material", ViewLifecycle);
        Test("render placement, facing and visibility", RenderPlacementFacingVisibility);
        Test("render frame changes are idempotent per phase", RenderFrameIdempotence);
        Test("leisure coin samples follow hand, toss, catch and bag", LeisureCoinSampleSemantics);
        Test("leisure coin attaches only to a visible leisure view", LeisureCoinRenderIntegration);
        Test("leisure coin mirrors with the view and keeps its own scale", LeisureCoinMirrorsWithTheView);
        Test("leisure coin resources are shared, view-scoped and churn-free", LeisureCoinResourceLifecycle);
        Test("leisure coin rebinds lost sprites from the shared cache", LeisureCoinRebindsLostSharedSprite);
        Test("a throwing body path always hides the previous coin", LeisureCoinYieldsWhenTheBodyThrows);
        Test("leisure coin helper faults stay hidden and bounded", LeisureCoinHelperFaultsStayHidden);
        Test("a failed shared rebuild stays closed until shutdown", LeisureCoinModuleFailureStaysClosedUntilShutdown);
        Test("teleport FX plays the goblin strip", TeleportFxStripLifecycle);
        Test("teleport FX reuses its single renderer across styles", TeleportFxPoolReuse);
        Test("teleport FX refuses an unknown style", TeleportFxRejectsUnknownStyle);
        Test("teleport FX tick is once per frame", TeleportFxFrameDedup);
        Test("teleport FX cancel respects generations", TeleportFxCancellation);
        Test("teleport FX generations survive clear", TeleportFxGenerationSurvivesClear);
        Test("teleport FX preserves the fixed cap and component surface", TeleportFxComponentSurface);
        Test("teleport FX failure leaves no leaked objects", TeleportFxFailureCleanup);
        Test("visuals create failure leaves no leaked objects", VisualsCreateFailureCleanup);
        Test("atlas decode failure cleans sprites and texture", DecodeAtlasCleanup);
        Test("manifest matches the runtime tables", ManifestCrossCheck);

        Console.WriteLine("coin-courier-visuals: " + passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- checks

    private static void Check(bool condition, string why)
    {
        if (!condition) throw new Exception(why);
    }

    private static void Equal(int expected, int actual, string why)
    {
        if (expected != actual) throw new Exception(why + ": expected " + expected + ", got " + actual);
    }

    private static void Equal(string expected, string actual, string why)
    {
        if (expected != actual) throw new Exception(why + ": expected " + expected + ", got " + actual);
    }

    private static void Equal(float expected, float actual, string why)
    {
        if (expected != actual) throw new Exception(why + ": expected " + expected + ", got " + actual);
    }

    private static void Near(float expected, float actual, float tolerance, string why)
    {
        if (MathF.Abs(expected - actual) > tolerance)
            throw new Exception(why + ": expected " + expected + ", got " + actual);
    }

    private static void NearColor(Color expected, Color actual, float tolerance, string why)
    {
        Near(expected.r, actual.r, tolerance, why + " (r)");
        Near(expected.g, actual.g, tolerance, why + " (g)");
        Near(expected.b, actual.b, tolerance, why + " (b)");
        Near(expected.a, actual.a, tolerance, why + " (a)");
    }

    private static void Test(string name, Action body)
    {
        Cleanup();
        try
        {
            body();
            passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception error)
        {
            failed++;
            Console.WriteLine("FAIL " + name + ": " + error.GetBaseException().Message);
        }
        finally
        {
            Cleanup();
        }
    }

    private static void Cleanup()
    {
        try { CoinCourierVisuals.ShutdownModule(); } catch { }
        PixelFxPlayer.ResetForTests();
        SetStatic(typeof(CoinCourierVisuals), "_sprites", null);
        SetStatic(typeof(CoinCourierVisuals), "_atlasState", 0);
        SetStatic(typeof(CoinCourierTeleportFx), "_lastTickFrame", int.MinValue);
        ClearWarned(typeof(CoinCourierVisuals));
        GameObject.All.Clear();
        GameObject.ResetCounters();
        SpriteRenderer.SpriteWrites = 0;
        UnityEngine.Object.DestroyCalls = 0;
        Time.frameCount = 0;
        ImageConversion.Reset();
        Sprite.ResetCounters();
        Texture2D.ResetCounters();
        Texture2D.FillAlpha = 0;
    }

    private static void SetStatic(Type type, string field, object value)
    {
        var info = type.GetField(field, StaticFlags);
        if (info == null) throw new Exception("reflection target missing: " + type.Name + "." + field);
        info.SetValue(null, value);
    }

    private static object GetStatic(Type type, string field)
    {
        var info = type.GetField(field, StaticFlags);
        if (info == null) throw new Exception("reflection target missing: " + type.Name + "." + field);
        return info.GetValue(null);
    }

    private static void ClearWarned(Type type)
    {
        var info = type.GetField("Warned", StaticFlags);
        if (info != null) ((HashSet<string>)info.GetValue(null)).Clear();
    }

    private static int Frame(CoinCourierPose pose, float phase) => CoinCourierPoseTable.FrameIndex(pose, phase);

    private static IEnumerable<GameObject> EffectRoots()
        => GameObject.All.Where(go => !go.Destroyed && go.name == "KEM_PixelFx");

    private static SpriteRenderer EffectRenderer() => EffectRoots().Single().GetComponent<SpriteRenderer>();

    // ---------------------------------------------------------------- tests

    private static void PoseTableCoversLayout()
    {
        Equal(56, CoinCourierPoseTable.CellPixels, "cell px");
        Equal(32f, CoinCourierPoseTable.PixelsPerUnit, "ppu");
        Equal(28, CoinCourierPoseTable.PivotPixelX, "pivot x");
        Equal(12, CoinCourierPoseTable.PivotPixelY, "pivot y");
        Equal(32, CoinCourierPoseTable.FrameCount, "frame count");
        var spans = new (CoinCourierPose pose, int first, int last, float spf, bool loop)[]
        {
            (CoinCourierPose.Idle, 28, 31, 0.50f, true),
            (CoinCourierPose.Leisure, 8, 11, 0.60f, true),
            (CoinCourierPose.Run, 0, 7, 0.075f, true),
            (CoinCourierPose.Collect, 12, 15, 0.18f, false),
            (CoinCourierPose.Deliver, 16, 19, 0.20f, false),
            (CoinCourierPose.Jump, 20, 23, 0.10f, false),
            (CoinCourierPose.Fall, 24, 25, 0.12f, false),
            (CoinCourierPose.Land, 26, 27, 0.12f, false),
        };
        var covered = new List<int>();
        foreach (var (pose, first, last, spf, loop) in spans)
        {
            Equal(first, CoinCourierPoseTable.FirstFrame(pose), pose + " first");
            Equal(last, CoinCourierPoseTable.LastFrame(pose), pose + " last");
            Equal(last - first + 1, CoinCourierPoseTable.PoseFrameCount(pose), pose + " frames");
            Near(spf, CoinCourierPoseTable.PoseSecondsPerFrame(pose), 1e-6f, pose + " seconds per frame");
            Check(loop == CoinCourierPoseTable.IsLooping(pose), pose + " looping policy");
            for (int index = first; index <= last; index++) covered.Add(index);
        }
        Equal(32, covered.Count, "spanned frames");
        Check(covered.Distinct().Count() == 32, "no frame is claimed twice");
        Check(covered.Min() == 0 && covered.Max() == 31, "frames 0..31 fully covered");
    }

    private static void LoopPosesWrap()
    {
        Equal(0, Frame(CoinCourierPose.Run, 0f), "run start");
        Equal(0, Frame(CoinCourierPose.Run, 0.03f), "run first bin");
        Equal(1, Frame(CoinCourierPose.Run, 0.10f), "run second frame");
        Equal(3, Frame(CoinCourierPose.Run, 0.23f), "run mid frame");
        Equal(5, Frame(CoinCourierPose.Run, 0.40f), "run late frame");
        Equal(6, Frame(CoinCourierPose.Run, 0.52f), "run penultimate frame");
        Equal(7, Frame(CoinCourierPose.Run, 0.58f), "run last frame");
        Equal(0, Frame(CoinCourierPose.Run, 0.60f), "run wraps exactly at the authored duration");
        Equal(0, Frame(CoinCourierPose.Run, 0.605f), "run wraps shortly after the duration");
        Equal(1, Frame(CoinCourierPose.Run, 0.68f), "run keeps phase after a wrap");
        Equal(0, Frame(CoinCourierPose.Run, 1.20f), "run double wrap");

        Equal(28, Frame(CoinCourierPose.Idle, 0f), "idle start");
        Equal(29, Frame(CoinCourierPose.Idle, 0.55f), "idle second frame");
        Equal(30, Frame(CoinCourierPose.Idle, 1.10f), "idle third frame");
        Equal(31, Frame(CoinCourierPose.Idle, 1.60f), "idle last frame");
        Equal(28, Frame(CoinCourierPose.Idle, 2.00f), "idle wraps at 2s");
        Equal(28, Frame(CoinCourierPose.Idle, 6.05f), "idle multi-wrap");

        Equal(8, Frame(CoinCourierPose.Leisure, 0f), "leisure start");
        Equal(9, Frame(CoinCourierPose.Leisure, 0.70f), "leisure second frame");
        Equal(11, Frame(CoinCourierPose.Leisure, 2.30f), "leisure last frame");
        Equal(8, Frame(CoinCourierPose.Leisure, 2.40f), "leisure wraps at 2.4s");

        Equal(0, Frame(CoinCourierPose.Run, float.NaN), "NaN phase falls back to the first frame");
        Equal(0, Frame(CoinCourierPose.Run, -3f), "negative phase falls back to the first frame");
        Equal(0, Frame(CoinCourierPose.Run, float.PositiveInfinity), "infinite phase falls back to the first frame");

        int previous = -1;
        for (int step = 0; step < 600; step++)
        {
            int frame = Frame(CoinCourierPose.Run, 0.6f * step / 600f);
            Check(frame >= previous, "run sweep is non-decreasing inside one cycle");
            previous = frame;
        }
        Equal(7, previous, "run sweep reaches the last frame");
    }

    private static void OneShotPosesClamp()
    {
        Equal(12, Frame(CoinCourierPose.Collect, 0f), "collect start");
        Equal(12, Frame(CoinCourierPose.Collect, 0.10f), "collect first bin");
        Equal(13, Frame(CoinCourierPose.Collect, 0.20f), "collect second frame");
        Equal(14, Frame(CoinCourierPose.Collect, 0.40f), "collect third frame");
        Equal(15, Frame(CoinCourierPose.Collect, 0.60f), "collect last frame");
        Equal(15, Frame(CoinCourierPose.Collect, 0.72f), "collect clamps at the authored duration");
        Equal(15, Frame(CoinCourierPose.Collect, 50f), "collect stays on the last frame");
        Equal(15, Frame(CoinCourierPose.Collect, float.PositiveInfinity), "collect infinite phase clamps");
        Equal(12, Frame(CoinCourierPose.Collect, float.NaN), "collect NaN falls back to the first frame");
        Equal(12, Frame(CoinCourierPose.Collect, -1f), "collect negative falls back to the first frame");

        Equal(19, Frame(CoinCourierPose.Deliver, 0.79f), "deliver clamps to the last frame");
        Equal(19, Frame(CoinCourierPose.Deliver, 10f), "deliver holds the last frame");
        Equal(23, Frame(CoinCourierPose.Jump, 0.35f), "jump reaches the tuck frame");
        Equal(23, Frame(CoinCourierPose.Jump, 5f), "jump holds the tuck frame");
        Equal(25, Frame(CoinCourierPose.Fall, 0.13f), "fall reaches the last frame");
        Equal(25, Frame(CoinCourierPose.Fall, 5f), "fall holds the last frame");
        Equal(27, Frame(CoinCourierPose.Land, 0.13f), "land reaches the stand-up frame");
        Equal(27, Frame(CoinCourierPose.Land, 5f), "land holds the stand-up frame");

        Check(Frame(CoinCourierPose.Collect, 0.3f) == Frame(CoinCourierPose.Collect, 0.3f), "same phase is idempotent");
        int weird = CoinCourierPoseTable.FrameIndex((CoinCourierPose)99, 0.5f);
        Check(weird >= 0 && weird < 32, "out-of-range pose value fails safely");
    }

    private static void PhaseSweepStaysInRange()
    {
        foreach (CoinCourierPose pose in Enum.GetValues<CoinCourierPose>())
        {
            int first = CoinCourierPoseTable.FirstFrame(pose);
            int last = CoinCourierPoseTable.LastFrame(pose);
            bool looping = CoinCourierPoseTable.IsLooping(pose);
            int previous = Frame(pose, 0f);
            Check(previous >= first && previous <= last, pose + " start inside range");
            for (int step = 1; step <= 1200; step++)
            {
                int frame = Frame(pose, 2.5f * step / 1200f);
                Check(frame >= first && frame <= last, pose + " sweep inside range");
                int delta = frame - previous;
                Check(delta <= 1, pose + " never skips a frame forward");
                Check(delta >= 0 || looping, pose + " non-looping poses never jump backwards");
                previous = frame;
            }
        }
    }

    private static void ViewLifecycle()
    {
        var parent = new GameObject("world-root");
        var reference = new GameObject("reference").AddComponent<SpriteRenderer>();
        reference.sortingLayerID = 37;
        reference.sortingOrder = 12;
        var shared = new Material();
        reference.sharedMaterial = shared;

        var view = CoinCourierVisuals.Create(parent.transform, reference);
        Check(view != null, "view created");
        Equal(1, CoinCourierVisuals.LiveViewCount, "one live view");
        Equal(0, view.Renderer.sortingLayerID, "own sorting layer is the absolute numeric 0");
        Equal(1, view.Renderer.sortingOrder, "own sorting order is the absolute 1 (mod front decision)");
        Check(ReferenceEquals(shared, view.Renderer.sharedMaterial), "shared material reused, not cloned");
        Check(ReferenceEquals(parent.transform, view.Transform.parent), "parented under the caller transform");
        Check(!view.Renderer.enabled, "hidden until the first Render");
        // 共用视觉节点缩放（2026-10-03：X 仍 0.625，Y=0.625×1.05=0.65625 只提高身高；Z 恒 1）。
        Check(view.Transform.localScale == new Vector3(0.625f, 0.65625f, 1f),
            "view node carries the shared appearance scale from Create");

        Check(reference.sprite == null, "reference sprite untouched");
        Equal(37, reference.sortingLayerID, "reference sorting layer untouched");
        Equal(12, reference.sortingOrder, "reference sorting order untouched");
        Check(ReferenceEquals(shared, reference.sharedMaterial), "reference material untouched");

        // 参考排序任意变化都不能进入自有 view（绝对前置、无来源累加）。
        reference.sortingLayerID = -9;
        reference.sortingOrder = 32767;
        var second = CoinCourierVisuals.Create(parent.transform, reference);
        Equal(0, second.Renderer.sortingLayerID, "a different reference never changes the own layer");
        Equal(1, second.Renderer.sortingOrder, "a different reference never changes the own order");
        CoinCourierVisuals.Destroy(second);

        // 无参考时同样绝对，不依赖 Banker/商人/参考存在。
        var bare = CoinCourierVisuals.Create(parent.transform, null);
        Equal(0, bare.Renderer.sortingLayerID, "no reference still sorts on layer 0");
        Equal(1, bare.Renderer.sortingOrder, "no reference still sorts at order 1");
        CoinCourierVisuals.Destroy(bare);

        CoinCourierVisuals.Destroy(view);
        Equal(0, CoinCourierVisuals.LiveViewCount, "destroy removes the view");
        Check(view.Root == null, "root reference released");
        CoinCourierVisuals.Destroy(view);
        CoinCourierVisuals.Destroy(null);
        Equal(0, CoinCourierVisuals.LiveViewCount, "destroy is idempotent");

        var orphan = CoinCourierVisuals.Create(null, null);
        Check(orphan == null, "missing parent is rejected, not thrown");
    }

    private static void RenderPlacementFacingVisibility()
    {
        var parent = new GameObject("world-root");
        var view = CoinCourierVisuals.Create(parent.transform, null);
        Check(view != null, "view created without a reference");

        CoinCourierVisuals.Render(view, new Vector3(5f, 6f, 0f), true, CoinCourierPose.Run, 0f, true);
        Check(view.Transform.position == new Vector3(5f, 6f, 0f), "world position applied");
        Check(view.Transform.localScale == new Vector3(0.625f, 0.65625f, 1f),
            "facing right applies +appearance scale with z 1");
        Check(view.Renderer.enabled, "visible enables the renderer");

        CoinCourierVisuals.Render(view, new Vector3(5f, 6f, 0f), false, CoinCourierPose.Run, 0f, true);
        Check(view.Transform.localScale == new Vector3(-0.625f, 0.65625f, 1f),
            "facing left mirrors x only and keeps the appearance scale");
        // 绝对赋值幂等：同一朝向重复渲染、来回翻转都不累乘/不漂移。
        CoinCourierVisuals.Render(view, new Vector3(5f, 6f, 0f), false, CoinCourierPose.Run, 0f, true);
        Check(view.Transform.localScale == new Vector3(-0.625f, 0.65625f, 1f),
            "repeated render keeps the exact mirrored scale");
        CoinCourierVisuals.Render(view, new Vector3(5f, 6f, 0f), true, CoinCourierPose.Run, 0f, true);
        Check(view.Transform.localScale == new Vector3(0.625f, 0.65625f, 1f),
            "flipping back writes the same absolute scale");

        CoinCourierVisuals.Render(view, new Vector3(7f, 8f, 0f), false, CoinCourierPose.Run, 0f, false);
        Check(!view.Renderer.enabled, "invisible disables the renderer");
        Check(view.Transform.position == new Vector3(7f, 8f, 0f), "position still applied while hidden");

        CoinCourierVisuals.Destroy(view);
    }

    private static void RenderFrameIdempotence()
    {
        var sprites = new Sprite[32];
        var texture = new Texture2D(448, 224, TextureFormat.RGBA32, false);
        for (int index = 0; index < sprites.Length; index++) sprites[index] = new Sprite { texture = texture };
        SetStatic(typeof(CoinCourierVisuals), "_sprites", sprites);
        SetStatic(typeof(CoinCourierVisuals), "_atlasState", 1);

        var parent = new GameObject("world-root");
        var view = CoinCourierVisuals.Create(parent.transform, null);
        SpriteRenderer.SpriteWrites = 0;

        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Run, 0f, true);
        Equal(1, SpriteRenderer.SpriteWrites, "first render assigns a sprite");
        Check(ReferenceEquals(sprites[0], view.Renderer.sprite), "run phase 0 shows frame 0");

        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Run, 0f, true);
        Equal(1, SpriteRenderer.SpriteWrites, "same phase does not reassign");

        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Run, 0.23f, true);
        Equal(2, SpriteRenderer.SpriteWrites, "phase advance assigns once");
        Check(ReferenceEquals(sprites[3], view.Renderer.sprite), "run 0.23s shows frame 3");

        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Idle, 0f, true);
        Equal(3, SpriteRenderer.SpriteWrites, "pose change assigns once");
        Check(ReferenceEquals(sprites[28], view.Renderer.sprite), "idle starts at frame 28");

        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Idle, 1.5f, false);
        Equal(3, SpriteRenderer.SpriteWrites, "hidden render does not assign");
        Check(!view.Renderer.enabled, "hidden render disables the renderer");

        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Idle, 1.5f, true);
        Equal(4, SpriteRenderer.SpriteWrites, "re-shown render resumes frame updates");
        Check(ReferenceEquals(sprites[31], view.Renderer.sprite), "idle 1.5s shows frame 31");

        CoinCourierVisuals.Destroy(view);
    }

    // ---------------------------------------------------------------- leisure coin

    /// <summary>真实 Visuals/helper 告警计数（stub 日志 sink）。</summary>
    private static int WarningCount(string fragment)
    {
        int count = 0;
        var sink = KingdomEnhancedPlugin.Instance != null ? KingdomEnhancedPlugin.Instance.LogSource : null;
        if (sink == null) return 0;
        foreach (string message in sink.Warnings)
        {
            if (message.Contains(fragment)) count++;
        }
        return count;
    }

    private static GameObject LeisureCoinObject()
        => GameObject.All.FirstOrDefault(go => !go.Destroyed && go.name == CoinCourierLeisureCoin.ChildName);

    private static int LeisureCoinObjectsCreated()
        => GameObject.All.Count(go => go.name == CoinCourierLeisureCoin.ChildName);

    /// <summary>本地坐标是否落在 1 图集像素（1/32 单位）网格上。</summary>
    private static bool OnPixelGrid(float value)
        => MathF.Abs(value * 32f - MathF.Round(value * 32f)) < 1e-5f;

    /// <summary>给真实 Visuals 装一份替身图集（不触发内嵌 PNG 解码）：金币用例只关心身体帧可用。</summary>
    private static void InstallStubAtlas()
    {
        var texture = new Texture2D(448, 224, TextureFormat.RGBA32, false);
        var sprites = new Sprite[32];
        for (int index = 0; index < sprites.Length; index++) sprites[index] = new Sprite { texture = texture };
        SetStatic(typeof(CoinCourierVisuals), "_sprites", sprites);
        SetStatic(typeof(CoinCourierVisuals), "_atlasState", 1);
    }

    private static void LeisureCoinSampleSemantics()
    {
        // 只有 Leisure 有币；其余姿态一律"无币"（调用方据此立即隐藏）。
        foreach (CoinCourierPose pose in Enum.GetValues(typeof(CoinCourierPose)))
        {
            bool sampled = CoinCourierLeisureCoin.TrySample(pose, 0.72f, out CoinCourierLeisureCoin.Sample probe);
            Check(sampled == (pose == CoinCourierPose.Leisure), pose + " coin gating");
            if (!sampled) Check(!probe.Visible, pose + " never carries a coin");
        }

        Near(2.4f, CoinCourierLeisureCoin.LoopSeconds, 1e-6f, "loop follows the 4 x 0.6s leisure cadence");

        // 起点 = 帧 8 的手锚 (33,29)：脚点上方 15px、右侧 5px。
        CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, 0f, out CoinCourierLeisureCoin.Sample start);
        Check(start.Visible, "the coin is out while playing");
        Near(5f / 32f, start.X, 1e-6f, "play starts on the hand x");
        Near(15f / 32f, start.Y, 1e-6f, "play starts on the hand y");

        // 抛接：0.6s 离手、1.5s 落回抬手掌心 (25,25)。
        CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, 0.3f, out CoinCourierLeisureCoin.Sample held);
        Check(held.X == start.X && held.Y == start.Y, "the played coin stays in the same palm");
        float peak = float.MinValue;
        float peakAt = 0f;
        float lastX = 0f;
        bool first = true;
        for (float t = 0.6f; t < 1.5f; t += 0.001f)
        {
            CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, t, out CoinCourierLeisureCoin.Sample arc);
            Check(arc.Visible, "the tossed coin stays visible at " + t);
            if (arc.Y > peak) { peak = arc.Y; peakAt = t; }
            if (!first) Check(arc.X <= lastX + 1e-6f, "the toss travels toward the raised palm");
            lastX = arc.X;
            first = false;
        }
        Check(peak > (44f - 12f) / 32f, "the toss rises slightly above the head, peak=" + peak);
        Check(peak < (44f - 4f) / 32f, "the toss stays a low small arc, peak=" + peak);
        Check(peakAt > 0.6f && peakAt < 1.5f, "the apex sits inside the toss window, at=" + peakAt);
        CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, 1.5f, out CoinCourierLeisureCoin.Sample caught);
        Check(caught.Visible, "the coin is back in hand before the bag run");
        Near(-3f / 32f, caught.X, 1e-6f, "catch lands on the raised palm x");
        Near(19f / 32f, caught.Y, 1e-6f, "catch lands on the raised palm y");

        // 接住轻转 → 跟手回腰带 → 收袋隐藏；循环回起点重新拿出来。
        CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, 2f, out CoinCourierLeisureCoin.Sample bagRun);
        Check(bagRun.Visible, "still visible when the bag run starts");
        Check(bagRun.X == start.X && bagRun.Y == start.Y, "the bag run starts on the lowered hand");
        CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, 2.39f, out CoinCourierLeisureCoin.Sample inBag);
        Check(!inBag.Visible, "the coin is stowed at the end of the loop");
        Near(-6f / 32f, inBag.X, 1e-6f, "the stowed coin rests at the bag mouth x");
        Near(20f / 32f, inBag.Y, 1e-6f, "the stowed coin rests at the bag mouth y");
        CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, 2.4f + 0.42f, out CoinCourierLeisureCoin.Sample wrapped);
        Check(wrapped.X == start.X && wrapped.Y == start.Y, "the loop wraps back to the play pose");

        // 幂等 / 周期 / 量化 / 连续性（1/60s 步进无闪现）。
        CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, 1.23f, out CoinCourierLeisureCoin.Sample once);
        CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, 1.23f, out CoinCourierLeisureCoin.Sample twice);
        Check(once.X == twice.X && once.Y == twice.Y && once.WidthScale == twice.WidthScale,
            "same phase is idempotent");
        CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, 1.23f + 7f * 2.4f, out CoinCourierLeisureCoin.Sample later);
        Check(later.X == once.X && later.Y == once.Y && later.WidthScale == once.WidthScale,
            "the loop is periodic");
        var widths = new List<float>();
        float previousX = 0f;
        float previousY = 0f;
        bool second = false;
        for (float t = 0f; t < 2.4f; t += 1f / 60f)
        {
            CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, t, out CoinCourierLeisureCoin.Sample step);
            Check(OnPixelGrid(step.X) && OnPixelGrid(step.Y), "quantized position at " + t);
            widths.Add(step.WidthScale);
            if (second)
            {
                Near(0f, step.X - previousX, 2f / 32f, "continuous x at " + t);
                Near(0f, step.Y - previousY, 2f / 32f, "continuous y at " + t);
            }
            previousX = step.X;
            previousY = step.Y;
            second = true;
        }
        Check(widths.Distinct().Count() >= 3, "the coin really turns face <-> edge");
        foreach (float width in widths)
        {
            Check(width == 1f || width == 0.75f || width == 0.5f || width == 0.25f,
                "spin width stays in the four quantized steps, got " + width);
        }

        // 非法相位（NaN/±Inf/负值）确定性回退到循环起点，绝不随机。
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0.001f, -4.5f })
        {
            CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, bad, out CoinCourierLeisureCoin.Sample fallback);
            Check(fallback.X == start.X && fallback.Y == start.Y && fallback.WidthScale == start.WidthScale
                  && fallback.Visible, "invalid phase " + bad + " falls back to the loop start");
        }
    }

    private static void LeisureCoinRenderIntegration()
    {
        InstallStubAtlas();
        var parent = new GameObject("world-root");
        var view = CoinCourierVisuals.Create(parent.transform, null);
        Check(view != null, "view created");

        // 惰性：Run 与隐藏的 Leisure 都不建金币子对象。
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Run, 0f, true);
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0f, false);
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Idle, 0.4f, true);
        Check(LeisureCoinObject() == null, "no coin child before a visible leisure frame");

        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        GameObject coinObject = LeisureCoinObject();
        Check(coinObject != null, "a visible leisure frame attaches the coin child");
        Equal(1, LeisureCoinObjectsCreated(), "exactly one coin child per view");
        Check(ReferenceEquals(coinObject.transform.parent, view.Transform), "coin child hangs under the view root");
        var coinRenderer = coinObject.GetComponent<SpriteRenderer>();
        Check(coinRenderer != null, "coin child owns a sprite renderer");
        Equal(0, coinRenderer.sortingLayerID, "coin follows the body sorting layer");
        Equal(2, coinRenderer.sortingOrder, "coin draws one order in front of the body");
        Check(coinRenderer.sprite != null && coinRenderer.sprite.texture != null, "coin sprite is live");
        Check(ReferenceEquals(view.Renderer.sharedMaterial, coinRenderer.sharedMaterial),
            "coin reuses the body material instead of allocating one");
        Check(coinRenderer.enabled, "coin shows while playing");

        // 同一身体帧（都在 Leisure 帧 8 的 0..0.6s 窗口内）相位推进：身体切图不重写，金币照样转。
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0.04f, true);
        Vector3 playPosition = coinObject.transform.localPosition;
        float playWidth = coinObject.transform.localScale.x;
        int bodyWrites = SpriteRenderer.SpriteWrites;
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0.14f, true);
        Equal(bodyWrites, SpriteRenderer.SpriteWrites, "the body frame is not rewritten inside one window");
        CoinCourierLeisureCoin.TrySample(CoinCourierPose.Leisure, 0.14f, out CoinCourierLeisureCoin.Sample turned);
        Check(turned.WidthScale != playWidth, "the test really moved the spin inside one body frame");
        Near(turned.WidthScale, coinObject.transform.localScale.x, 1e-6f, "render applies the sampled spin");
        Check(coinObject.transform.localPosition == playPosition, "the held coin keeps the palm while playing");

        // 抛起相位：金币离开手往上走。
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0.75f, true);
        Check(coinObject.transform.localPosition.y > playPosition.y, "the toss lifts the coin off the palm");

        // 离开 Leisure / 隐藏：立即关，不残留。
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Idle, 0.4f, true);
        Check(!coinRenderer.enabled, "leaving leisure hides the coin immediately");
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0.3f, true);
        Check(coinRenderer.enabled, "a visible leisure frame brings the coin back");
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0.3f, false);
        Check(!coinRenderer.enabled, "a hidden render hides the coin immediately");

        // 身体当前帧画不出来（确证坏图集）：金币让位，绝不留下悬空币。
        SetStatic(typeof(CoinCourierVisuals), "_sprites", null);
        SetStatic(typeof(CoinCourierVisuals), "_atlasState", 2);
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0.9f, true);
        Check(coinRenderer.enabled == false, "a failed body frame never leaves the coin airborne");

        CoinCourierVisuals.Destroy(view);
    }

    private static void LeisureCoinMirrorsWithTheView()
    {
        InstallStubAtlas();
        var parent = new GameObject("world-root");
        var view = CoinCourierVisuals.Create(parent.transform, null);
        Check(view != null, "view created");
        CoinCourierVisuals.Render(view, new Vector3(5f, 6f, 0f), true, CoinCourierPose.Leisure, 0.75f, true);
        GameObject coinObject = LeisureCoinObject();
        Check(coinObject != null, "coin attached");
        Vector3 localPlacement = coinObject.transform.localPosition;
        Check(localPlacement.y > 0f, "the tossed coin sits above the foot pivot");
        Vector3 rightOffset = view.Transform.TransformVector(localPlacement);

        CoinCourierVisuals.Render(view, new Vector3(5f, 6f, 0f), false, CoinCourierPose.Leisure, 0.75f, true);
        Check(view.Transform.position == new Vector3(5f, 6f, 0f), "the foot anchor does not move when mirrored");
        Equal(1, LeisureCoinObjectsCreated(), "mirroring never rebuilds the coin child");
        Check(coinObject.transform.localPosition == localPlacement, "the local placement is mirror-independent");
        Check(coinObject.transform.localScale.x > 0f, "the coin keeps its own positive spin scale; the parent mirrors");
        Vector3 leftOffset = view.Transform.TransformVector(coinObject.transform.localPosition);
        Near(-rightOffset.x, leftOffset.x, 1e-6f, "mirroring flips the coin offset on x");
        Near(rightOffset.y, leftOffset.y, 1e-6f, "mirroring keeps the coin offset on y");

        CoinCourierVisuals.Destroy(view);
    }

    private static void LeisureCoinResourceLifecycle()
    {
        InstallStubAtlas();
        var parent = new GameObject("world-root");
        var view = CoinCourierVisuals.Create(parent.transform, null);
        Check(view != null, "view created");
        Texture2D.ResetCounters();
        Sprite.ResetCounters();

        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        GameObject coinObject = LeisureCoinObject();
        Check(coinObject != null, "coin attached");
        var coinRenderer = coinObject.GetComponent<SpriteRenderer>();
        Sprite sprite = coinRenderer.sprite;
        Equal(4, sprite.texture.width, "coin texture is 4px wide");
        Equal(4, sprite.texture.height, "coin texture is 4px tall");
        Equal(1, Texture2D.CreatedCount, "the coin texture is decoded once");
        Equal(1, Sprite.CreatedCount, "the coin sprite is created once");
        Color32[] written = sprite.texture.WrittenPixels;
        Check(written != null && written.Length == 16, "the 4x4 coin pixels were written");
        Equal((byte)0, written[0].a, "corner pixel stays transparent");
        Equal((byte)0, written[15].a, "corner pixel stays transparent");
        int highlight = 0;
        int rim = 0;
        int face = 0;
        foreach (Color32 pixel in written)
        {
            if (pixel.a == 0) continue;
            if (pixel.r == 255 && pixel.g == 244 && pixel.b == 190) highlight++;
            else if (pixel.r == 176 && pixel.g == 122 && pixel.b == 22) rim++;
            else if (pixel.r == 247 && pixel.g == 199 && pixel.b == 66) face++;
        }
        Equal(1, highlight, "one bright highlight pixel");
        Equal(8, rim, "gold rim ring");
        Equal(3, face, "bright face pixels");

        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0.5f, true);
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 1.2f, true);
        Equal(1, Texture2D.CreatedCount, "the shared coin texture never churns");
        Equal(1, Sprite.CreatedCount, "the shared coin sprite never churns");

        // 原生回收金币子对象：可以不再重建，但绝不逐帧热建。
        UnityEngine.Object.Destroy(coinObject);
        int created = LeisureCoinObjectsCreated();
        for (int i = 0; i < 5; i++)
        {
            CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, i * 0.1f, true);
        }
        Equal(created, LeisureCoinObjectsCreated(), "a reclaimed coin child is not rebuilt per frame");

        CoinCourierVisuals.Destroy(view);
        Check(coinObject.Destroyed, "destroying the view destroys its coin child");
        Equal(0, Texture2D.DestroyedCount, "the shared coin texture outlives the view");
        Equal(0, Sprite.DestroyedCount, "the shared coin sprite outlives the view");

        var second = CoinCourierVisuals.Create(parent.transform, null);
        Check(second != null, "second view created");
        CoinCourierVisuals.Render(second, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        GameObject secondCoin = LeisureCoinObject();
        Check(secondCoin != null, "the second view gets its own coin child");
        Check(ReferenceEquals(secondCoin.GetComponent<SpriteRenderer>().sprite, sprite),
            "the second view reuses the shared coin sprite");
        Equal(1, Texture2D.CreatedCount, "no second coin texture was decoded");

        var coinTexture = sprite.texture;
        CoinCourierVisuals.Destroy(second);
        Check(!sprite.Destroyed && !coinTexture.Destroyed, "the shared coin assets survived the views");
        CoinCourierVisuals.ShutdownModule();
        Check(sprite.Destroyed, "shutdown releases the shared coin sprite");
        Check(coinTexture.Destroyed, "shutdown releases the shared coin texture");
    }


    private static void LeisureCoinRebindsLostSharedSprite()
    {
        InstallStubAtlas();
        var parent = new GameObject("world-root");
        var first = CoinCourierVisuals.Create(parent.transform, null);
        var second = CoinCourierVisuals.Create(parent.transform, null);
        Check(first != null && second != null, "two views created");
        CoinCourierVisuals.Render(first, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        CoinCourierVisuals.Render(second, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        Check(first.LeisureCoin != null && second.LeisureCoin != null, "both views own a coin child");
        var firstCoin = first.LeisureCoin.Renderer;
        var secondCoin = second.LeisureCoin.Renderer;
        Sprite shared = firstCoin.sprite;
        Check(shared != null && ReferenceEquals(shared, secondCoin.sprite), "both views bind one shared coin sprite");

        // 1) 存活 view 的绑定被置空：同身体帧立即重绑共享缓存，不重建、不热建、不重写身体切图。
        Sprite.ResetCounters();
        Texture2D.ResetCounters();
        Sprite bodySprite = first.Renderer.sprite;
        firstCoin.sprite = null;
        CoinCourierVisuals.Render(first, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        Check(ReferenceEquals(firstCoin.sprite, shared), "a nulled binding rebinds the live shared sprite");
        Equal(0, Sprite.CreateCalls, "no rebuild while the shared cache is alive");
        Equal(0, Texture2D.CreatedCount, "no texture churn while the shared cache is alive");
        Check(firstCoin.enabled, "the rebound coin is visible again");
        Check(ReferenceEquals(first.Renderer.sprite, bodySprite), "the same body frame is not rewritten during the rebind");

        // 2) 共享切图被原生回收（显式 null 注入，child 绑定同时失效）：一次有界重建，两个 view 各自下一帧绑同一份 fresh。
        firstCoin.sprite = null;
        SetStatic(typeof(CoinCourierLeisureCoin), "_sprite", null);
        int createsBefore = Sprite.CreateCalls;
        int texturesBefore = Texture2D.CreatedCount;
        CoinCourierVisuals.Render(first, Vector3.zero, true, CoinCourierPose.Leisure, 0.3f, true);
        Sprite fresh = firstCoin.sprite;
        Check(fresh != null && fresh.texture != null, "the recovering view binds a live sprite");
        Check(!ReferenceEquals(fresh, shared), "the shared sprite generation really changed");
        Equal(createsBefore + 1, Sprite.CreateCalls, "the shared sprite is rebuilt exactly once");
        Equal(texturesBefore + 1, Texture2D.CreatedCount, "the shared texture is rebuilt exactly once");
        Check(secondCoin.enabled, "the other view keeps rendering until its own next render");
        secondCoin.sprite = new Sprite { texture = null };   // 第二个 view 自己的绑定也已失效
        CoinCourierVisuals.Render(second, Vector3.zero, true, CoinCourierPose.Leisure, 0.3f, true);
        Check(ReferenceEquals(secondCoin.sprite, fresh), "the second view rebinds the same fresh shared sprite");
        Equal(createsBefore + 1, Sprite.CreateCalls, "the second view never rebuilds the shared cache again");
        Check(secondCoin.enabled, "the rebinding view is visible again");

        // 3) 绑定到坏切图（texture 为 null）：重绑共享 fresh，同样不重建。
        firstCoin.sprite = new Sprite { texture = null };
        CoinCourierVisuals.Render(first, Vector3.zero, true, CoinCourierPose.Leisure, 0.6f, true);
        Check(ReferenceEquals(firstCoin.sprite, fresh), "a texture-less binding rebinds the shared fresh sprite");
        Equal(createsBefore + 1, Sprite.CreateCalls, "no extra rebuild for a texture-less binding");

        CoinCourierVisuals.Destroy(first);
        CoinCourierVisuals.Destroy(second);
    }

    private static void LeisureCoinYieldsWhenTheBodyThrows()
    {
        InstallStubAtlas();
        var parent = new GameObject("world-root");
        var view = CoinCourierVisuals.Create(parent.transform, null);
        Check(view != null, "view created");
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        Check(view.LeisureCoin != null, "coin attached");
        var coinRenderer = view.LeisureCoin.Renderer;
        Check(coinRenderer.enabled, "the coin shows before the fault");

        // 身体 renderer 被回收：Visible+Run 在 non-Leisure 分支前就抛，旧金币必须立刻让位。
        var bodyRenderer = view.Renderer;
        view.Renderer = null;
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Run, 0f, true);
        Check(!coinRenderer.enabled, "a throwing body path hides the previous coin (visible run)");
        view.Renderer = bodyRenderer;

        // hidden 分支同样先让位。
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        Check(coinRenderer.enabled, "a healthy render brings the coin back");
        view.Renderer = null;
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0f, false);
        Check(!coinRenderer.enabled, "a throwing body path hides the previous coin (hidden render)");
        view.Renderer = bodyRenderer;

        // 视图 Transform 缺失：第一步就抛，同样不能留下旧金币。
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        Check(coinRenderer.enabled, "coin back before the transform fault");
        var transform = view.Transform;
        view.Transform = null;
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Run, 0f, true);
        Check(!coinRenderer.enabled, "a missing view transform hides the previous coin");
        view.Transform = transform;

        CoinCourierVisuals.Destroy(view);
    }

    private static void LeisureCoinHelperFaultsStayHidden()
    {
        InstallStubAtlas();
        var parent = new GameObject("world-root");
        var view = CoinCourierVisuals.Create(parent.transform, null);
        Check(view != null, "view created");
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        var child = view.LeisureCoin;
        Check(child != null && child.Renderer.enabled, "coin attached and shown");
        GameObject childRoot = child.Root;

        // 1) 子对象部分回收（renderer 丢失、根还活）：先停用仍活的自有根（退路），再一次性 Failed、不逐帧重挂。
        child.Renderer = null;
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0.3f, true);
        Check(child.Failed, "a reclaimed coin renderer closes the decoration once");
        Check(!childRoot.activeSelf, "the still-alive own child root is deactivated as the hide fallback");
        Check(WarningCount("coin child was reclaimed") == 1, "the reclamation diagnostic is logged exactly once");
        int created = LeisureCoinObjectsCreated();
        for (int i = 0; i < 5; i++)
        {
            CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, i * 0.1f, true);
        }
        Equal(created, LeisureCoinObjectsCreated(), "no per-frame child rebuild after the fault");
        Check(WarningCount("coin child was reclaimed") == 1, "the diagnostic never repeats");

        // 2) Hide 不能因 Failed 早退：Failed 但 renderer 仍活的金币必须被关，且不碰其它 view。
        var second = CoinCourierVisuals.Create(parent.transform, null);
        CoinCourierVisuals.Render(second, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        var secondChild = second.LeisureCoin;
        Check(secondChild != null && secondChild.Renderer.enabled, "second view coin attached");
        secondChild.Failed = true;
        secondChild.Renderer.enabled = true;
        CoinCourierLeisureCoin.Hide(second);
        Check(!secondChild.Renderer.enabled, "Hide still closes a live renderer of a failed child");
        Check(secondChild.Root.activeSelf, "Hide never deactivates a child whose renderer it could close");

        // 3) 全新的 view 不受影响（fault 不外溢）。
        var third = CoinCourierVisuals.Create(parent.transform, null);
        CoinCourierVisuals.Render(third, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        Check(third.LeisureCoin != null && third.LeisureCoin.Renderer.enabled, "a fresh view still plays the coin");

        CoinCourierVisuals.Destroy(second);
        CoinCourierVisuals.Destroy(third);
    }

    private static void LeisureCoinModuleFailureStaysClosedUntilShutdown()
    {
        InstallStubAtlas();
        var parent = new GameObject("world-root");
        var view = CoinCourierVisuals.Create(parent.transform, null);
        Check(view != null, "view created");
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        var renderer = view.LeisureCoin.Renderer;
        Check(renderer.enabled, "coin shown before the failure injection");

        // 共享切图被回收 + 重建注入失败：本 view 先关，模块标记失败，绝不逐帧重试。
        Sprite.ResetCounters();
        Texture2D.ResetCounters();
        renderer.sprite = null;                                        // 存活的 child 绑定失效（真实丢失入口）
        SetStatic(typeof(CoinCourierLeisureCoin), "_sprite", null);    // 共享缓存同时被回收
        Sprite.ThrowAtCreateIndex = 1;                                 // 重建注入失败
        CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, 0.3f, true);
        Check(!renderer.enabled, "a failed shared rebuild hides the coin instead of keeping a dead binding");
        Equal(2, (int)GetStatic(typeof(CoinCourierLeisureCoin), "_state"), "the module cache is marked failed");
        int creates = Sprite.CreateCalls;
        int textures = Texture2D.CreatedCount;
        for (int i = 0; i < 6; i++)
        {
            CoinCourierVisuals.Render(view, Vector3.zero, true, CoinCourierPose.Leisure, i * 0.1f, true);
        }
        Equal(creates, Sprite.CreateCalls, "no sprite retry while the shared cache is failed");
        Equal(textures, Texture2D.CreatedCount, "no texture retry while the shared cache is failed");
        Check(!renderer.enabled, "the coin stays hidden while the shared cache is failed");
        Check(WarningCount("coin sprite invalidated") == 1, "the invalidation diagnostic is logged exactly once");

        // Shutdown 复位后新 view 正常（模块级失败不污染下一个世界）。
        Sprite.ResetCounters();
        Texture2D.ResetCounters();
        CoinCourierVisuals.ShutdownModule();
        InstallStubAtlas();   // 模块 Shutdown 同时释放共享图集，下一个世界自行重建
        int texturesAfterAtlas = Texture2D.CreatedCount;
        var next = CoinCourierVisuals.Create(parent.transform, null);
        CoinCourierVisuals.Render(next, Vector3.zero, true, CoinCourierPose.Leisure, 0f, true);
        Check(next.LeisureCoin != null && next.LeisureCoin.Renderer.enabled, "after shutdown a fresh view plays the coin again");
        Equal(texturesAfterAtlas + 1, Texture2D.CreatedCount, "the fresh module rebuilds its coin texture once");
        Equal(1, Sprite.CreateCalls, "the fresh module rebuilds its coin sprite once");
        CoinCourierVisuals.Destroy(next);
    }

    private static void TeleportFxStripLifecycle()
    {
        var anchor = new Vector3(2f, 3f, .5f);
        var handle = CoinCourierTeleportFx.Begin(anchor, new Color(.4f, .2f, .1f, .65f), 1.5f, 8, 17);
        Check(handle.IsValid, "goblin FX started");
        var renderer = EffectRenderer();
        Check(renderer.enabled && renderer.transform.position.Equals(anchor), "renderer at exact foot anchor");
        Equal(8, renderer.sortingLayerID, "sorting layer");
        Equal(17, renderer.sortingOrder, "sorting order");
        Equal(1.5f, renderer.transform.localScale.x, "scale");
        NearColor(new Color(1f, 1f, 1f, .65f), renderer.color, 1e-5f, "authored palette keeps white tint");
        Equal(308, renderer.sprite.texture.width, "seven frame strip width");
        Equal(32f, renderer.sprite.pixelsPerUnit, "PPU");
        Equal(0f, renderer.sprite.rect.x, "starts at F0");
        CoinCourierTeleportFx.TickForFrame(.12f, 1);
        Equal(88f, renderer.sprite.rect.x, "F2 at reveal time");
        CoinCourierTeleportFx.TickForFrame(.26f, 2);
        Check(!renderer.enabled && renderer.sprite == null, "whole strip expires");
        Equal(0, CoinCourierTeleportFx.ActiveCount, "pool drained");
    }

    private static void TeleportFxPoolReuse()
    {
        var first = CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f, 8, 17,
            CoinCourierTeleportStyle.Horizontal);
        var renderer = EffectRenderer();
        Sprite firstFrame = renderer.sprite;
        CoinCourierTeleportFx.Cancel(first);
        var second = CoinCourierTeleportFx.Begin(Vector3.one, Color.white, 1f, 3, 27,
            CoinCourierTeleportStyle.Vertical);
        Check(first.IsValid && second.IsValid && ReferenceEquals(EffectRenderer(), renderer)
            && ReferenceEquals(renderer.sprite, firstFrame), "both styles reuse the same variant renderer and strip");
        Check(renderer.transform.position.Equals(Vector3.one) && renderer.sortingOrder == 27, "reuse refreshes look");
    }

    private static void TeleportFxRejectsUnknownStyle()
    {
        var invalid = CoinCourierTeleportFx.Begin(Vector3.one, Color.white, 1f, 0, 0, (CoinCourierTeleportStyle)99);
        Check(!invalid.IsValid && !EffectRoots().Any(), "unknown style consumes no slot");
    }

    private static void TeleportFxFrameDedup()
    {
        CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f);
        var renderer = EffectRenderer();
        Time.frameCount = 100;
        CoinCourierTeleportFx.Tick(.05f);
        Equal(44f, renderer.sprite.rect.x, "first tick advances to F1");
        CoinCourierTeleportFx.TickForFrame(.07f, 100);
        Equal(44f, renderer.sprite.rect.x, "same frame deduplicates explicit tick");
        CoinCourierTeleportFx.TickForFrame(0f, 101);
        Equal(44f, renderer.sprite.rect.x, "zero game delta freezes");
        CoinCourierTeleportFx.TickForFrame(.07f, 101);
        Equal(88f, renderer.sprite.rect.x, "positive tick at the next frame advances to F2");
    }

    private static void TeleportFxCancellation()
    {
        var handle1 = CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f);
        var handle2 = CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f);
        Equal(2, CoinCourierTeleportFx.ActiveCount, "two active groups");

        CoinCourierTeleportFx.Cancel(handle1);
        Equal(1, CoinCourierTeleportFx.ActiveCount, "cancel removes only its own group");
        CoinCourierTeleportFx.Cancel(new CoinCourierFxHandle(-1, 0));
        Equal(1, CoinCourierTeleportFx.ActiveCount, "invalid handle is a no-op");

        var handle3 = CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f);
        Equal(2, CoinCourierTeleportFx.ActiveCount, "inactive slot is reused");
        Check(EffectRoots().Count(go => go.GetComponent<SpriteRenderer>().enabled) == 2, "both live renderers are enabled");
        CoinCourierTeleportFx.Cancel(handle1);
        Equal(2, CoinCourierTeleportFx.ActiveCount, "stale handle cannot cancel the reused effect");
        CoinCourierTeleportFx.Cancel(handle3);
        Equal(1, CoinCourierTeleportFx.ActiveCount, "fresh handle cancels the reused effect");
        CoinCourierTeleportFx.Cancel(handle3);
        Equal(1, CoinCourierTeleportFx.ActiveCount, "double cancel is a no-op");
        CoinCourierTeleportFx.Cancel(handle2);
        Equal(0, CoinCourierTeleportFx.ActiveCount, "pool drains to zero");

        var handles = new List<CoinCourierFxHandle>();
        for (int index = 0; index < CoinCourierTeleportFx.MaxConcurrent + 1; index++)
            handles.Add(CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f));
        Equal(CoinCourierTeleportFx.MaxConcurrent, CoinCourierTeleportFx.ActiveCount, "pool is capped by group");
        CoinCourierTeleportFx.Cancel(handles[0]);
        Equal(CoinCourierTeleportFx.MaxConcurrent, CoinCourierTeleportFx.ActiveCount,
            "oldest handle is stale after its slot was recycled");
        CoinCourierTeleportFx.Cancel(handles[handles.Count - 1]);
        Equal(CoinCourierTeleportFx.MaxConcurrent - 1, CoinCourierTeleportFx.ActiveCount,
            "newest handle cancels its own group");
    }

    private static void TeleportFxGenerationSurvivesClear()
    {
        var stale = CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f);
        Check(stale.IsValid, "first handle valid");
        CoinCourierTeleportFx.Clear();   // world end
        var fresh = CoinCourierTeleportFx.Begin(new Vector3(1f, 0f, 0f), Color.white, 1f);
        Check(fresh.IsValid, "fresh handle after clear");
        Equal(1, CoinCourierTeleportFx.ActiveCount, "fresh effect is active");
        Check(EffectRenderer().enabled, "fresh effect renderer is enabled");
        CoinCourierTeleportFx.Cancel(stale);
        Equal(1, CoinCourierTeleportFx.ActiveCount, "stale handle cannot cancel the post-clear effect");
        CoinCourierTeleportFx.Cancel(fresh);
        Equal(0, CoinCourierTeleportFx.ActiveCount, "fresh handle cancels its own effect");
    }

    private static void TeleportFxComponentSurface()
    {
        for (int index = 0; index < CoinCourierTeleportFx.MaxConcurrent + 1; index++)
            CoinCourierTeleportFx.Begin(new Vector3(index, 0f, 0f), Color.white, 1f);
        Equal(20, CoinCourierTeleportFx.ActiveCount, "active effects are capped");
        Equal(20, EffectRoots().Count(), "roots are capped");
        Check(EffectRoots().All(root => root.Components.Count == 2 && root.transform.Children.Count == 0
            && root.GetComponent<SpriteRenderer>() is { enabled: true }), "one renderer per effect");
        Equal(0, GameObject.LineRendererAdds, "no line renderers");
        CoinCourierTeleportFx.Clear();
        Check(EffectRoots().All(root => !root.GetComponent<SpriteRenderer>().enabled), "clear disables every slot");
    }

    private static void TeleportFxFailureCleanup()
    {
        GameObject.FailSpriteRendererAdd = 1;
        var handle = CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f);
        Check(!handle.IsValid, "failed renderer build yields an invalid handle");
        Equal(0, CoinCourierTeleportFx.ActiveCount, "no active effect after failure");
        Check(!EffectRoots().Any(), "failed root destroyed");
        GameObject.FailSpriteRendererAdd = -1;
        Check(CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f).IsValid
            && EffectRenderer().enabled, "pool recovers after renderer failure");
    }

    private static void VisualsCreateFailureCleanup()
    {
        var parent = new GameObject("world-root");
        GameObject.FailSpriteRendererAdd = 1;
        var view = CoinCourierVisuals.Create(parent.transform, null);
        Check(view == null, "failed create returns null");
        Equal(0, CoinCourierVisuals.LiveViewCount, "nothing was registered");
        Check(!GameObject.All.Any(go => !go.Destroyed && go.name == "KEM_CoinCourierView"),
            "failed view object was destroyed");

        GameObject.FailSpriteRendererAdd = -1;
        var recovered = CoinCourierVisuals.Create(parent.transform, null);
        Check(recovered != null, "create recovers after the injected failure");
        Equal(1, CoinCourierVisuals.LiveViewCount, "recovered view is registered");
        CoinCourierVisuals.Destroy(recovered);
    }

    private static void DecodeAtlasCleanup()
    {
        var decode = typeof(CoinCourierVisuals).GetMethod("DecodeAtlas", StaticFlags);
        Check(decode != null, "decode method present");

        ImageConversion.Result = true;
        Texture2D.FillAlpha = 255;
        Texture2D.ResetCounters();

        Sprite.ResetCounters();
        Sprite.ThrowAtCreateIndex = 6;   // six created, then the seventh throws
        bool failedDecode = (bool)decode.Invoke(null, new object[] { new byte[8] });
        Check(!failedDecode, "decode reports failure");
        Check(GetStatic(typeof(CoinCourierVisuals), "_sprites") == null, "no sprites were handed over");
        Check(GetStatic(typeof(CoinCourierVisuals), "_texture") == null, "no texture was handed over");
        Equal(5, Sprite.CreatedCount, "five sprites were created before the failure");
        Equal(5, Sprite.DestroyedCount, "all created sprites were destroyed");
        Equal(1, Texture2D.DestroyedCount, "the texture was destroyed");

        Sprite.ResetCounters();
        Texture2D.ResetCounters();
        bool okDecode = (bool)decode.Invoke(null, new object[] { new byte[8] });
        Check(okDecode, "decode succeeds without injection");
        var sprites = (Sprite[])GetStatic(typeof(CoinCourierVisuals), "_sprites");
        Equal(32, sprites.Length, "all 32 sprites handed over");
        Equal(32, Sprite.CreatedCount, "32 sprites created");
        Equal(0, Sprite.DestroyedCount, "nothing destroyed on success");
        Check(GetStatic(typeof(CoinCourierVisuals), "_texture") != null, "texture handed over on success");

        CoinCourierVisuals.ShutdownModule();
        Equal(32, Sprite.DestroyedCount, "shutdown releases sprites");
        Equal(1, Texture2D.DestroyedCount, "shutdown releases the texture");
    }

    // ---------------------------------------------------------------- preview dump

    /// <summary>
    /// 导出真实采样给 tools/preview_coin_courier_leisure.py 回放：idle 2s + leisure 2.4s、60Hz，
    /// 含身体帧号与金币局部/像素坐标、量化宽度、可见性与真实 4x4 币像素。
    /// 只写 JSON；GIF/contact sheet 由 Python 按这些样本 + 现图集合成，不是游戏录像。
    /// </summary>
    private static void DumpPreviewSamples(string path)
    {
        const float sampleHz = 60f;
        const float idleSeconds = 2f;
        float loopSeconds = CoinCourierLeisureCoin.LoopSeconds;
        var samples = new List<object>();
        int count = (int)MathF.Round((idleSeconds + loopSeconds) * sampleHz);
        for (int i = 0; i < count; i++)
        {
            float t = i / sampleHz;
            bool idle = t < idleSeconds;
            CoinCourierPose pose = idle ? CoinCourierPose.Idle : CoinCourierPose.Leisure;
            float phase = idle ? t : t - idleSeconds;
            int bodyFrame = CoinCourierPoseTable.FrameIndex(pose, phase);
            bool hasCoin = CoinCourierLeisureCoin.TrySample(pose, phase, out CoinCourierLeisureCoin.Sample coin);
            object coinPayload = hasCoin
                ? new
                {
                    x_px = 28f + coin.X * 32f,
                    y_px_top = 44f - coin.Y * 32f,
                    local_x = coin.X,
                    local_y = coin.Y,
                    width = coin.WidthScale,
                    visible = coin.Visible,
                }
                : null;
            samples.Add(new
            {
                t,
                pose = pose.ToString(),
                phase,
                body_frame = bodyFrame,
                coin = coinPayload,
            });
        }
        var coinRgba = new List<int[]>();
        foreach (Color32 pixel in CoinCourierLeisureCoin.CoinPixelsRgba)
        {
            coinRgba.Add(new[] { (int)pixel.r, (int)pixel.g, (int)pixel.b, (int)pixel.a });
        }
        var document = new
        {
            kind = "coin-courier-leisure-preview-samples",
            generated_by = "tests/coin-courier-visuals --preview-samples",
            note = "real C# samples (CoinCourierLeisureCoin.TrySample + CoinCourierPoseTable.FrameIndex); "
                 + "replayed into pixel previews by tools/preview_coin_courier_leisure.py - not in-game footage",
            timeline = new
            {
                idle_seconds = idleSeconds,
                leisure_seconds = loopSeconds,
                sample_hz = sampleHz,
                total_seconds = idleSeconds + loopSeconds,
                layout = "idle 0..2s, then leisure phase 0..2.4s",
            },
            body = new
            {
                atlas = "il2cpp/Assets/CoinCourierBAtlas.png",
                columns = CoinCourierPoseTable.AtlasColumns,
                rows = CoinCourierPoseTable.AtlasRows,
                cell = CoinCourierPoseTable.CellPixels,
                ppu = CoinCourierPoseTable.PixelsPerUnit,
                pivot_pixels = new[] { CoinCourierPoseTable.PivotPixelX, CoinCourierPoseTable.PivotPixelY },
                ground_row_from_top = 44,
                appearance_scale = new[] { CoinCourierVisuals.AppearanceScaleX, CoinCourierVisuals.AppearanceScaleY },
            },
            coin = new { pixels = CoinCourierLeisureCoin.CoinPixels, ppu = 32, rgba = coinRgba },
            samples,
        };
        File.WriteAllText(path, JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("preview samples: " + Path.GetFullPath(path) + " (" + samples.Count + " samples)");
    }

    private static string ResolveManifest()
    {
        if (arguments.Length > 0 && File.Exists(arguments[0])) return arguments[0];
        string fromEnvironment = Environment.GetEnvironmentVariable("COIN_COURIER_MANIFEST");
        if (!string.IsNullOrEmpty(fromEnvironment) && File.Exists(fromEnvironment)) return fromEnvironment;
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory != null)
            {
                string candidate = Path.Combine(directory.FullName,
                    "artifacts", "coin-courier-blueprint-b-20260927", "animation-draft", "manifest.json");
                if (File.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }
        }
        return null;
    }

    private static void ManifestCrossCheck()
    {
        if (Environment.GetEnvironmentVariable("COIN_COURIER_SKIP_MANIFEST") == "1")
        {
            Console.WriteLine("  SKIP manifest cross-check (COIN_COURIER_SKIP_MANIFEST=1)");
            return;
        }
        string path = ResolveManifest();
        Check(path != null,
            "manifest.json not found - run tools/prepare_coin_courier_b_atlas.py first, "
            + "or set COIN_COURIER_MANIFEST / COIN_COURIER_SKIP_MANIFEST=1");

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement root = document.RootElement;
        JsonElement atlas = root.GetProperty("atlas");
        Equal(8, atlas.GetProperty("columns").GetInt32(), "manifest atlas columns");
        Equal(4, atlas.GetProperty("rows").GetInt32(), "manifest atlas rows");
        Equal(56, atlas.GetProperty("cell")[0].GetInt32(), "manifest cell width");
        Equal(56, atlas.GetProperty("cell")[1].GetInt32(), "manifest cell height");
        Near(32f, atlas.GetProperty("pixels_per_unit").GetSingle(), 1e-6f, "manifest ppu");
        Equal(28, atlas.GetProperty("pivot_pixels")[0].GetInt32(), "manifest pivot x");
        Equal(12, atlas.GetProperty("pivot_pixels")[1].GetInt32(), "manifest pivot y");
        Equal(448, atlas.GetProperty("size")[0].GetInt32(), "manifest atlas width");
        Equal(224, atlas.GetProperty("size")[1].GetInt32(), "manifest atlas height");
        Equal(44, atlas.GetProperty("ground_row_from_top").GetInt32(), "manifest ground row");

        JsonElement frames = root.GetProperty("frames");
        Equal(32, frames.GetArrayLength(), "manifest frame count");

        var byName = new Dictionary<string, JsonElement>();
        foreach (JsonElement pose in root.GetProperty("poses").EnumerateArray())
            byName[pose.GetProperty("name").GetString()] = pose;

        var spans = new (CoinCourierPose pose, int first, int last, float spf, bool loop)[]
        {
            (CoinCourierPose.Idle, 28, 31, 0.50f, true),
            (CoinCourierPose.Leisure, 8, 11, 0.60f, true),
            (CoinCourierPose.Run, 0, 7, 0.075f, true),
            (CoinCourierPose.Collect, 12, 15, 0.18f, false),
            (CoinCourierPose.Deliver, 16, 19, 0.20f, false),
            (CoinCourierPose.Jump, 20, 23, 0.10f, false),
            (CoinCourierPose.Fall, 24, 25, 0.12f, false),
            (CoinCourierPose.Land, 26, 27, 0.12f, false),
        };
        foreach (var (pose, first, last, spf, loop) in spans)
        {
            string name = pose.ToString();
            Check(byName.ContainsKey(name), "manifest pose " + name + " present");
            JsonElement entry = byName[name];
            Equal(first, entry.GetProperty("first").GetInt32(), name + " first frame");
            Equal(last, entry.GetProperty("last").GetInt32(), name + " last frame");
            Equal(last - first + 1, entry.GetProperty("frames").GetInt32(), name + " frame count");
            Near(spf, entry.GetProperty("seconds_per_frame").GetSingle(), 1e-6f, name + " seconds per frame");
            Check(entry.GetProperty("looping").GetBoolean() == loop, name + " looping flag");
            int offset = entry.GetProperty("cell_offset_x").GetInt32();
            foreach (JsonElement frame in frames.EnumerateArray())
            {
                if (frame.GetProperty("pose").GetString() != name) continue;
                Equal(offset, frame.GetProperty("cell_pos")[0].GetInt32(), name + " frame honours the common x offset");
            }
        }

        foreach (JsonElement frame in frames.EnumerateArray())
        {
            int index = frame.GetProperty("index").GetInt32();
            string poseName = frame.GetProperty("pose").GetString();
            CoinCourierPose expected = spans.First(entry => entry.first <= index && index <= entry.last).pose;
            Equal(expected.ToString(), poseName, "frame " + index + " pose mapping");
            Equal((index % 8) * 56, frame.GetProperty("atlas_pos")[0].GetInt32(), "frame " + index + " atlas x");
            Equal((index / 8) * 56, frame.GetProperty("atlas_pos")[1].GetInt32(), "frame " + index + " atlas y");
            Check(frame.GetProperty("sha256").GetString().Length == 64, "frame " + index + " carries a sha256");
        }

        string atlasPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), "atlas", "CoinCourierBAtlas.png");
        Check(File.Exists(atlasPath), "atlas file exists next to the manifest");
        using var sha = SHA256.Create();
        string digest = Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(atlasPath))).ToLowerInvariant();
        Equal(atlas.GetProperty("sha256").GetString(), digest, "manifest atlas sha256 matches the file");
        Console.WriteLine("  manifest: " + Path.GetFullPath(path));
    }
}
