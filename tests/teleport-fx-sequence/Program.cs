using System;
using System.IO;
using System.Linq;
using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    private static int frameId;

    private static int Main()
    {
        KingdomEnhancedPlugin.Instance = new KingdomEnhancedPlugin();
        CheckStrip(CoinCourierTeleportVariant.Goblin, CoinCourierTeleportStyle.Horizontal, .12f, "goblin");
        CheckStrip(CoinCourierTeleportVariant.Assistant, CoinCourierTeleportStyle.Vertical, .18f, "assistant");
        CheckValidation();
        CheckCapacityAndCancellation();
        CheckPauseAndFrameDedup();
        CheckProductionReveal(30, 4);
        CheckProductionReveal(60, 8);
        PixelFxPlayer.ResetForTests();
        Console.WriteLine("PASS teleport FX sequence (7 cases)");
        return 0;
    }

    private static void CheckStrip(CoinCourierTeleportVariant variant, CoinCourierTeleportStyle style, float anchor, string file)
    {
        var actor = new GameObject("body") { layer = 13 };
        var body = actor.AddComponent<SpriteRenderer>();
        body.sprite = new Sprite(); // A foreign body sprite need not expose readable geometry.
        body.sharedMaterial = new Material(null);
        Texture2D.ThrowOnGetPixels = true;
        int bodyReads = Texture2D.GetPixelsCalls;
        var from = new Vector3(-4f, 3f, 2f);
        var to = new Vector3(9f, -2f, 1f);
        var color = new Color(.2f, .4f, .6f, .8f);
        var departure = CoinCourierTeleportFx.Begin(from, color, 1.4f, 22, 35, style,
            CoinCourierTeleportDirection.Departure, anchor, body, variant);
        var arrival = CoinCourierTeleportFx.Begin(to, color, 1.4f, 22, 35, style,
            CoinCourierTeleportDirection.Arrival, anchor, body, variant);
        Check(departure.IsValid && arrival.IsValid, "departure and arrival start together");
        var roots = Roots();
        Check(roots.Length == 2 && roots.All(root => root.Components.Count == 2 && root.transform.Children.Count == 0),
            "each endpoint uses exactly one SpriteRenderer without children");
        Check(roots.Any(root => root.transform.position.Equals(from))
            && roots.Any(root => root.transform.position.Equals(to)), "both endpoints preserve world XYZ");

        using var stream = typeof(PixelFxPlayer).Assembly.GetManifestResourceStream($"KingdomEnhancedMod.fx_teleport_{file}.png");
        using var reference = new MemoryStream();
        stream.CopyTo(reference);
        foreach (var root in roots)
        {
            var renderer = root.GetComponent<SpriteRenderer>();
            Check(renderer.sprite.texture.PngBytes.SequenceEqual(reference.ToArray()), $"{variant} uses its authored strip");
            Check(renderer.sprite.rect.x == 0 && renderer.sprite.rect.width == 44 && renderer.sprite.rect.height == 36,
                "F0 rect");
            Check(root.layer == 13 && renderer.sortingLayerID == 22 && renderer.sortingOrder == 35
                && ReferenceEquals(renderer.sharedMaterial, body.sharedMaterial), "source layer/sorting/material");
            Check(root.transform.localScale.x == 1.4f && renderer.color.r == 1f && renderer.color.a == .8f,
                "requested scale and alpha preserve the authored palette");
        }

        Tick(anchor * .75f);
        Check(Roots().All(root => Frame(root) == 1), "F1 immediately before the peak window");
        Tick(anchor * .25f);
        Check(Roots().All(root => Frame(root) == 2), $"F2 at the {anchor}s anchor");
        Tick(anchor * .25f);
        Check(Roots().All(root => Frame(root) == 3), "F3 after the peak window");
        Check(Texture2D.GetPixelsCalls == bodyReads, "teleport never reads actor body pixels");
        Check(GameObject.LineRendererAdds == 0, "zero line renderers");
        CoinCourierTeleportFx.Cancel(departure);
        Check(Roots().Single().transform.position.Equals(to), "departure cancel leaves arrival alive");
        Tick(1f);
        Check(Roots().Length == 0, "arrival expires");
    }

    private static void CheckValidation()
    {
        var body = new GameObject("empty-body").AddComponent<SpriteRenderer>();
        bool Rejected(SpriteRenderer source) => !CoinCourierTeleportFx.Begin(Vector3.zero, Color.white,
            1f, 0, 0, CoinCourierTeleportStyle.Horizontal, CoinCourierTeleportDirection.Arrival, .12f, source).IsValid;
        Check(Rejected(null) && Rejected(body), "requireBody rejects null renderer and null sprite");
        bool RejectedConfig(CoinCourierTeleportStyle style, CoinCourierTeleportDirection direction, float anchor) =>
            !CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f, 0, 0, style, direction, anchor).IsValid;
        Check(RejectedConfig((CoinCourierTeleportStyle)9, CoinCourierTeleportDirection.Arrival, .12f)
            && RejectedConfig(CoinCourierTeleportStyle.Horizontal, (CoinCourierTeleportDirection)9, .12f)
            && RejectedConfig(CoinCourierTeleportStyle.Horizontal, CoinCourierTeleportDirection.Arrival, float.NaN)
            && RejectedConfig(CoinCourierTeleportStyle.Horizontal, CoinCourierTeleportDirection.Arrival, .02f)
            && RejectedConfig(CoinCourierTeleportStyle.Horizontal, CoinCourierTeleportDirection.Arrival, .22f),
            "invalid style, direction and anchor rejected");
        Check(CoinCourierTeleportFx.ActiveCount == 0, "invalid input consumes no slot");
    }

    private static void CheckCapacityAndCancellation()
    {
        Check(CoinCourierTeleportFx.MaxConcurrent == 20, "20-effect cap");
        var handles = Enumerable.Range(0, 21).Select(i =>
            CoinCourierTeleportFx.Begin(new Vector3(i, 0f, 0f), Color.white, 1f)).ToArray();
        Check(handles.All(h => h.IsValid) && Roots().Length == 20
            && Roots().All(root => root.transform.position.x != 0f), "oldest recycled at cap");
        Check(handles[0].Slot == handles[20].Slot && handles[0].Generation != handles[20].Generation,
            "recycle uses a fresh generation");
        CoinCourierTeleportFx.Cancel(handles[0]);
        Check(CoinCourierTeleportFx.ActiveCount == 20, "stale cancellation is inert");
        CoinCourierTeleportFx.Cancel(handles[20]);
        Check(CoinCourierTeleportFx.ActiveCount == 19, "current handle cancels one effect");
        CoinCourierTeleportFx.Clear();
        var fresh = CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f);
        CoinCourierTeleportFx.Cancel(handles[20]);
        Check(fresh.IsValid && CoinCourierTeleportFx.ActiveCount == 1, "clear leaves old generations invalid");
        CoinCourierTeleportFx.Cancel(fresh);
    }

    private static void CheckPauseAndFrameDedup()
    {
        CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f);
        var root = Roots().Single();
        Tick(.05f);
        Check(Frame(root) == 1, "playing advances a frame");
        CoinCourierTeleportFx.TickForFrame(.07f, frameId);
        Tick(0f);
        Check(Frame(root) == 1, "duplicate and paused ticks leave the frame unchanged");
        CoinCourierTeleportFx.TickForFrame(.07f, frameId);
        Check(Frame(root) == 2, "one positive tick can still advance the paused frame ID");
        CoinCourierTeleportFx.Clear();
#if ANDROID
        Check(AndroidTexturePixels.ReadCalls == 2 && Texture2D.GetPixels32Calls == 0
            && SpriteRenderer.FlipYReads == 0 && SpriteRenderer.FlipYWrites == 0, "Android owned PNG path avoids unavailable pixel/flipY calls");
#endif
    }

    private static void CheckProductionReveal(int fps, int lastF1Offset)
    {
        const float revealDelay = .18f;
        float dt = 1f / fps;
        int spawnFrame = ++Time.frameCount;
        var departure = CoinCourierTeleportFx.Begin(Vector3.zero, Color.white, 1f, 0, 0,
            CoinCourierTeleportStyle.Horizontal, CoinCourierTeleportDirection.Departure, revealDelay);
        var arrival = CoinCourierTeleportFx.Begin(new Vector3(1f, 0f, 0f), Color.white, 1f, 0, 0,
            CoinCourierTeleportStyle.Horizontal, CoinCourierTeleportDirection.Arrival, revealDelay);
        Check(departure.IsValid && arrival.IsValid, $"{fps} FPS: both goblin endpoints started");
        var roots = Roots();

        CoinCourierTeleportFx.Tick(dt);
        Check(roots.All(root => Frame(root) == 0), $"{fps} FPS: goblin strips start at F0");
        float elapsed = 0f;
        while (elapsed < revealDelay)
        {
            elapsed += dt;
            Time.frameCount++;
            CoinCourierTeleportFx.Tick(dt);
            // Both offsets sample .133s, just before the authored F2 window.
            if (Time.frameCount == spawnFrame + lastF1Offset)
                Check(roots.All(root => Frame(root) == 1), $"{fps} FPS: goblin strips stay at F1 before the peak");
        }

        Check(roots.All(root => Frame(root) == 2), $"{fps} FPS: goblin strips show F2 on the first reveal frame");
        CoinCourierTeleportFx.Clear();
        Console.WriteLine($"PASS {fps} FPS production-order goblin reveal at F2");
    }

    private static void Tick(float delta) => CoinCourierTeleportFx.TickForFrame(delta, ++frameId);
    private static int Frame(GameObject root) => (int)(root.GetComponent<SpriteRenderer>().sprite.rect.x / 44);
    private static GameObject[] Roots() => GameObject.All.Where(root => !root.Destroyed && root.name == "KEM_PixelFx"
        && root.GetComponent<SpriteRenderer>() is { enabled: true }).ToArray();
    private static void Check(bool passed, string why) { if (!passed) throw new InvalidOperationException(why); }
}
