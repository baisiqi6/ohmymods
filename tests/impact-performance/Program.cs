// Managed allocation and Unity-call budget for the production impact strip.
using System;
using System.Linq;
using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    private static void Main()
    {
        ArcherOptionsScope.World = new GameObject("world");
        ArcherOptionsScope.Layer = new GameObject("layer");
        ArcherOptionsScope.Scene = 1;
        ModConfig.ArcherImpactEnabled.Value = true;
        PatchArcher_GreekImpact.Eligible = true;

        MeasureTicks(0f, 5_000);
        Check(UnityEngine.Object.Created.OfType<Texture2D>().Count() == 0, "idle never loads a texture");

        GameObject owner = new("owner");
        owner.transform.SetParent(ArcherOptionsScope.Layer.transform, false);
        var archer = owner.AddComponent<Archer>();
        for (int i = 0; i < 16; i++)
        {
            if (i % 4 == 0) Time.frameCount++;
            var root = new GameObject("arrow") { layer = 9 };
            root.transform.SetParent(ArcherOptionsScope.Layer.transform, false);
            root.transform.position = new Vector3(i, 2f, 0f);
            var arrow = root.AddComponent<Arrow>();
            arrow.archer = archer.gameObject;
            arrow._spriteRenderer = root.AddComponent<SpriteRenderer>();
            arrow._spriteRenderer.sortingOrder = i;
            var candidate = PatchArcher_Impact.Capture(arrow, null, false);
            arrow._hasHit = true;
            PatchArcher_Impact.OnNativeHit(arrow, candidate);
        }

        var roots = UnityEngine.Object.Created.OfType<GameObject>().Where(go => go.name == "KEM_PixelFx").ToArray();
        Check(roots.Length == 16 && PixelFxPlayer.ActiveCount(PixelFxChannel.ArcherImpact) == 16, "live cap reached");
        var renderers = roots.Select(go => go.GetComponent<SpriteRenderer>()).ToArray();
        Check(renderers.All(renderer => renderer.enabled && renderer.sprite.rect.x == 0f), "all show F0");
        var texture = renderers[0].sprite.texture;
        Check(texture.width == 196 && texture.height == 28 && renderers.All(renderer => renderer.sprite.texture == texture),
            "sixteen effects share the decoded seven-frame strip");
        int objects = UnityEngine.Object.Created.Count;
        int destroyCalls = UnityEngine.Object.DestroyRequests;

        foreach (var (delta, frame) in new[] { (.0675f, 1), (.0575f, 2), (.0625f, 3), (.0675f, 4), (.0725f, 5), (.075f, 6) })
        {
            MeasureTicks(delta / 500, 500);
            Check(renderers.All(renderer => renderer.enabled && renderer.sprite.rect.x == frame * 28f), $"all reach F{frame}");
        }

        MeasureTicks(.001f, 100);
        Check(renderers.All(renderer => !renderer.enabled && renderer.sprite == null), "expiry releases all slots");
        Check(UnityEngine.Object.Created.Count == objects && UnityEngine.Object.DestroyRequests == destroyCalls, "no Unity object churn");
        Check(Mesh.CreatedCount == 0 && Mesh.VertexUploads == 0 && Mathf.PerlinCalls == 0 && Shader.Finds == 0,
            "zero mesh, upload, noise and shader lookup calls");
        Check(Texture2D.CreatedCount == 1 && Texture2D.SetPixelCalls == 0 && Texture2D.ApplyCalls == 0,
            "no generated white texture");
        MeasureTicks(.02f, 5_000);
        PixelFxPlayer.ResetForTests();
        Console.WriteLine("PASS impact performance: 16 live effects, seven frames, 0 managed bytes per tick window");
    }

    private static void MeasureTicks(float delta, int count)
    {
        Time.deltaTime = 0f;
        PatchArcher_Impact.Tick(); // Warm the same tick entry point before measuring.
        Time.deltaTime = delta;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++)
        {
            Time.frameCount++;
            Time.time += delta;
            PatchArcher_Impact.Tick();
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(bytes == 0, $"tick window allocated {bytes} bytes");
    }

    private static void Check(bool passed, string message) { if (!passed) throw new InvalidOperationException(message); }
}
