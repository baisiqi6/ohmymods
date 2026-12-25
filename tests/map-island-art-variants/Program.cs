using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using KingdomEnhancedMod;
using ShoreArtTests;
using UnityEngine;

internal static class Program
{
    private const string AResource = "KingdomEnhancedMod.KEM_MapExtensionIsland.png";
    private const string BResource = "KingdomEnhancedMod.KEM_MapExtensionIslandCrescent.png";
    private const string CResource = "KingdomEnhancedMod.KEM_MapExtensionIslandEgypt.png";
    private static int _checks, _failures;

    private static void Check(bool condition, string name)
    {
        _checks++;
        if (!condition) { _failures++; Console.WriteLine("FAIL " + name); }
    }

    private static string Sha(byte[] values)
        => Convert.ToHexString(SHA256.HashData(values)).ToLowerInvariant();

    private static byte[] Read(string resource)
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (stream == null) throw new InvalidOperationException("fixture missing: " + resource);
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] Rgba(Color32[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++)
        {
            bytes[i * 4] = values[i].r; bytes[i * 4 + 1] = values[i].g;
            bytes[i * 4 + 2] = values[i].b; bytes[i * 4 + 3] = values[i].a;
        }
        return bytes;
    }

    private static bool SamePixels(Color32[] left, Color32[] right)
        => left != null && right != null && Rgba(left).SequenceEqual(Rgba(right));

    // Reviewed palette contract after remapping the source RGB: primary 227 plateau, 189 cliff,
    // 245 shallow shore and 255 highlight must remain; the two dark detail tones must be gone.
    private static bool ToneContract(Color32[] shore, out int primary)
    {
        var counts = new SortedDictionary<byte, int>();
        foreach (Color32 pixel in shore)
        {
            if (pixel.a == 0) continue;
            counts.TryGetValue(pixel.r, out int count);
            counts[pixel.r] = count + 1;
        }
        primary = 0;
        int best = -1;
        foreach (KeyValuePair<byte, int> pair in counts)
            if (pair.Value > best) { best = pair.Value; primary = pair.Key; }
        return primary == 227 && !counts.ContainsKey(116) && !counts.ContainsKey(155) &&
            counts.ContainsKey(189) && counts.ContainsKey(227) &&
            counts.ContainsKey(245) && counts.ContainsKey(255);
    }

    private static bool SameFloat(float left, float right)
        => BitConverter.SingleToInt32Bits(left) == BitConverter.SingleToInt32Bits(right);

    private static void SameMetadata(MapExtensionIslandArt.ShorePrep left,
        MapExtensionIslandArt.ShorePrep right, string name)
    {
        Check(left.SrcWidth == right.SrcWidth && left.SrcHeight == right.SrcHeight &&
            left.BboxX == right.BboxX && left.BboxY == right.BboxY &&
            left.BboxWidth == right.BboxWidth && left.BboxHeight == right.BboxHeight &&
            SameFloat(left.Aspect, right.Aspect) && left.IslandPixels == right.IslandPixels &&
            left.ComponentCount == right.ComponentCount && left.GrayMin == right.GrayMin &&
            left.GrayMax == right.GrayMax && left.LevelsUsed == right.LevelsUsed, name);
    }

    private static void TestA(Color32[] raw, int width, int height)
    {
        byte[] before = Rgba(raw);
        var expected = MapExtensionIslandArt.BuildPrep(raw, width, height, 224);
        var actual = MapExtensionIslandArtVariant.Prepare(11, raw, width, height);
        Check(actual != null, "A has prepared result");
        if (actual == null) return;
        Check(actual.Width == 228 && actual.Height == 84, "A strict unchanged frame");
        SameMetadata(expected, actual, "A source diagnostic metadata unchanged");
        int primary;
        Check(ToneContract(actual.Shore, out primary),
            "A prepared palette primary 227 without 116/155 primary=" + primary);
        Check(SamePixels(expected.Shore, actual.Shore), "A shore byte exact legacy BuildPrep224");
        Check(SamePixels(expected.Outline, actual.Outline), "A outline byte exact legacy");
        Check(expected.Mask.SequenceEqual(actual.Mask), "A alpha mask unchanged");
        Check(expected.PlacementMask.SequenceEqual(actual.PlacementMask) &&
            expected.PlacementPixels == actual.PlacementPixels, "A placement mask unchanged");
        Check(before.SequenceEqual(Rgba(raw)), "A source input never written");
    }

    private static void TestB(Color32[] raw, int width, int height)
    {
        byte[] before = Rgba(raw);
        var original224 = MapExtensionIslandArt.BuildPrep(raw, width, height, 224);
        Check(original224.Width == 228 && original224.Height == 83, "B224 is discarded intermediate");
        var small = MapExtensionIslandArt.BuildPrep(raw, width, height, 222);
        Check(small.Width == 226 && small.Height == 82, "B222 reference canvas");
        var actual = MapExtensionIslandArtVariant.Prepare(13, raw, width, height);
        Check(actual != null, "B has prepared result");
        if (actual == null) return;
        Check(actual.Width == 228 && actual.Height == 84, "B final strict frame");
        SameMetadata(small, actual, "B source diagnostic metadata survives letterbox");
        bool pixels = true, mask = true, border = true, outline = true, tones = true;
        for (int y = 0; y < 84; y++) for (int x = 0; x < 228; x++)
        {
            int i = y * 228 + x;
            bool inner = x >= 1 && x <= 226 && y >= 1 && y <= 82;
            if (inner)
            {
                int source = (y - 1) * 226 + x - 1;
                Color32 a = small.Shore[source], b = actual.Shore[i];
                pixels &= a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
                a = small.Outline[source]; b = actual.Outline[i];
                pixels &= a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
                mask &= small.Mask[source] == actual.Mask[i];
            }
            else border &= actual.Shore[i].a == 0 && actual.Outline[i].a == 0 && !actual.Mask[i];
            Color32 p = actual.Shore[i], ring = actual.Outline[i];
            tones &= p.a == 0 || p.a == 255 && p.r == p.g && p.g == p.b &&
                MapExtensionIslandArt.TonePalette.Contains(p.r);
            outline &= ring.a == 0 || ring.a == 255 && ring.r == 255 && ring.g == 255 &&
                ring.b == 255 && !actual.Mask[i];
        }
        Check(pixels && mask && border, "B shore outline and mask exact +1/+1 transparent letterbox");
        Check(tones && outline, "B palette tones binary alpha and white external outline");
        int primary;
        Check(ToneContract(actual.Shore, out primary),
            "B prepared palette primary 227 without 116/155 primary=" + primary);
        Check(actual.Mask.Count(value => value) == 10611 && actual.IslandPixels == 10611, "B alpha pixel count");
        string preparedHash = Sha(Rgba(actual.Shore));
        Check(preparedHash == "4a8867d3feeda0f1c4096f02123bdae6335b3a0b6d096cbe98ed3d185cc1a5b4",
            "B RGBA matches reviewed palette-remapped preparation sha256=" + preparedHash);
        Check(actual.PlacementPixels == 5652 && actual.PlacementMask.Count(value => value) == 5652,
            "B independently authored top mask pixel count");
        Check(Sha(actual.PlacementMask.Select(value => value ? (byte)1 : (byte)0).ToArray()) ==
            "e57bbbfc108c5433550aaa610379412a29be363c602b72dd9c18311026625739",
            "B mask exact independent review golden bottom-up bool bytes");
        bool inside = true, west = true;
        for (int y = 0; y < 84; y++) for (int x = 0; x < 228; x++)
            if (actual.PlacementMask[y * 228 + x])
            {
                inside &= actual.Mask[y * 228 + x] && actual.Outline[y * 228 + x].a == 0;
                west &= !(x >= 29 && x <= 34 && 83 - y >= 28 && 83 - y <= 43);
            }
        Check(inside && west, "B top mask excludes sea outline and west vertical cliff");
        Check(before.SequenceEqual(Rgba(raw)), "B source input never written");
        var again = MapExtensionIslandArtVariant.Prepare(13, raw, width, height);
        actual.Mask[0] = true; actual.PlacementMask[0] = true;
        Check(!again.Mask[0] && !again.PlacementMask[0], "B preparation arrays are not shared mutable state");
    }

    private static void TestC(Color32[] raw, int width, int height)
    {
        Check(width == 224 && height == 80, "C reviewed source dimensions");
        var expected = MapExtensionIslandArt.BuildPrep(raw, width, height, 224);
        var actual = MapExtensionIslandArtVariant.Prepare(14, raw, width, height);
        Check(actual != null && actual.Width == 228 && actual.Height == 84, "C strict frame without padding");
        if (actual == null) return;
        SameMetadata(expected, actual, "C metadata preserved");
        Check(SamePixels(expected.Shore, actual.Shore) && SamePixels(expected.Outline, actual.Outline)
            && expected.Mask.SequenceEqual(actual.Mask), "C shore, outline and alpha unchanged from BuildPrep224");
        Check(actual.PlacementPixels == 7251 && actual.PlacementMask.Count(value => value) == 7251,
            "C placement pixel count: " + actual.PlacementPixels);
        Check(!actual.PlacementMask.Where((value, i) => value && !actual.Mask[i]).Any(),
            "C top mask excludes transparent shore pixels");

        MapIconAnchorSet anchors = MapExtensionIslandArtVariant.AnchorsFor(14);
        Check(anchors != null && anchors.IsValid && !ReferenceEquals(anchors, MapExtensionIslandArtVariant.AnchorsFor(13)),
            "C has a separate valid anchor profile");
        if (anchors == null) return;
        for (int pass = 0; pass < 2; pass++)
        {
            int count = pass == 0 ? 18 : 16;
            for (int i = 0; i < count; i++)
            {
                float expectedX = (pass == 0 ? MapExtensionIslandLayout.PreferredAnchorX : MapExtensionIslandLayout.FallbackAnchorX)[i];
                float expectedY = pass == 0
                    ? i == 8 ? 0.6904762f : MapExtensionIslandLayout.PreferredAnchorY[i]
                    : i == 6 ? 0.6666667f : MapExtensionIslandLayout.FallbackAnchorY[i];
                Check(anchors.TryGet(i, pass, out float x, out float y)
                    && SameFloat(x, expectedX) && SameFloat(y, expectedY)
                    && actual.PlacementMask[(int)Math.Round(y * actual.Height) * actual.Width + (int)Math.Round(x * actual.Width)],
                    $"C anchor {i}/{pass} lies on its placement mask");
            }
            Check(!anchors.TryGet(count, pass, out _, out _), $"C anchor pass {pass} length is {count}");
        }
    }

    private static void TestEgyptCacheRecovery()
    {
        MapExtensionIslandArt.Reset();
        Check(MapExtensionIslandArt.TryEnsure(11) && MapExtensionIslandArt.TryEnsure(13), "A and B cache fixtures ready");
        var a = MapExtensionIslandArt.PrepFor(11);
        var b = MapExtensionIslandArt.PrepFor(13);
        int alive = UnityEngine.Object.AliveCount;
        ImageConversion.FailNext = true;
        Check(!MapExtensionIslandArt.TryEnsure(14) && MapExtensionIslandArt.PrepFor(14) == null
            && MapExtensionIslandArt.ShoreFor(14) == null && MapExtensionIslandArt.OutlineFor(14) == null
            && ReferenceEquals(a, MapExtensionIslandArt.PrepFor(11)) && ReferenceEquals(b, MapExtensionIslandArt.PrepFor(13))
            && UnityEngine.Object.AliveCount == alive, "C decode fault cleans up and keeps sibling caches");
        int created = UnityEngine.Object.CreateCount;
        Check(!MapExtensionIslandArt.TryEnsure(14) && UnityEngine.Object.CreateCount == created, "C decode fault latched");

        MapExtensionIslandArt.Reset();
        Check(MapExtensionIslandArt.TryEnsure(11) && MapExtensionIslandArt.TryEnsure(13)
            && MapExtensionIslandArt.TryEnsure(14), "C decode recovers after cache reset");
        var c = MapExtensionIslandArt.PrepFor(14);
        Sprite cShore = MapExtensionIslandArt.ShoreFor(14);
        Sprite cOutline = MapExtensionIslandArt.OutlineFor(14);
        Check(c != null && c.PlacementPixels == 7251 && cShore != MapExtensionIslandArt.ShoreFor(11)
            && cShore != MapExtensionIslandArt.ShoreFor(13) && cOutline != MapExtensionIslandArt.OutlineFor(11)
            && cOutline != MapExtensionIslandArt.OutlineFor(13), "C keeps its own prepared image and sprite pair");

        var native = new Sprite();
        var image = new UnityEngine.UI.Image { sprite = native };
        Check(MapExtensionIslandArt.TryBorrow(image, cShore, new object()) != null, "C shore lease created");
        image.ThrowOnSet = true;
        MapExtensionIslandArt.Reset();
        Check(MapExtensionIslandArt.PendingRestores > 0 && image.sprite == cShore &&
            ReferenceEquals(c, MapExtensionIslandArt.PrepFor(14)), "C restore fault retains its lease and cache");
        image.ThrowOnSet = false;
        MapExtensionIslandArt.Reset();
        Check(image.sprite == native && MapExtensionIslandArt.PendingRestores == 0
            && MapExtensionIslandArt.LeaseCount == 0 && MapExtensionIslandArt.PrepFor(14) == null
            && MapExtensionIslandArt.ShoreFor(14) == null && MapExtensionIslandArt.OutlineFor(14) == null,
            "C restore succeeds and clears its cache");
    }

    private static void TestAnchors()
    {
        Check(MapExtensionIslandArtVariant.AnchorsFor(11) == null, "A uses exact legacy null profile");
        Check(MapExtensionIslandArtVariant.AnchorsFor(-1) == null &&
            MapExtensionIslandArtVariant.AnchorsFor(12) == null, "unknown returns no profile");
        MapIconAnchorSet profile = MapExtensionIslandArtVariant.AnchorsFor(13);
        Check(profile != null && profile.IsValid, "B immutable anchor profile valid");
        if (profile == null) return;
        Check(ReferenceEquals(profile, MapExtensionIslandArtVariant.AnchorsFor(13)), "B profile reused immutable");
        float[] bx = { .30701753f, .5701754f, .80263156f, .39473686f, .65789473f, .21491228f, .80263156f, .48245615f };
        float[] by = { .5833333f, .6547619f, .5119048f, .78571427f, .48809522f, .4642857f, .3690476f, .4642857f };
        for (int slot = 0; slot < 18; slot++)
        {
            Check(profile.TryGet(slot, 0, out float x, out float y) &&
                SameFloat(x, slot < 8 ? bx[slot] : MapExtensionIslandLayout.PreferredAnchorX[slot]) &&
                SameFloat(y, slot < 8 ? by[slot] : MapExtensionIslandLayout.PreferredAnchorY[slot]),
                "B exact mixed primary slot " + slot);
            bool disabled = float.IsNaN(MapExtensionIslandLayout.FallbackAnchorX[slot]) ||
                float.IsNaN(MapExtensionIslandLayout.FallbackAnchorY[slot]);
            bool found = profile.TryGet(slot, 1, out x, out y);
            Check(disabled ? !found : found && SameFloat(x, MapExtensionIslandLayout.FallbackAnchorX[slot]) &&
                SameFloat(y, MapExtensionIslandLayout.FallbackAnchorY[slot]), "B exact secondary/NaN semantics " + slot);
        }
        Check(!profile.TryGet(18, 0, out _, out _) && !profile.TryGet(-1, 0, out _, out _), "B range is 18, not8");
        float oldX = MapExtensionIslandLayout.PreferredAnchorX[8];
        float oldFX = MapExtensionIslandLayout.FallbackAnchorX[0];
        try
        {
            MapExtensionIslandLayout.PreferredAnchorX[8] = .99f;
            MapExtensionIslandLayout.FallbackAnchorX[0] = .99f;
            Check(profile.TryGet(8, 0, out float x, out _) && SameFloat(x, oldX) &&
                profile.TryGet(0, 1, out x, out _) && SameFloat(x, oldFX),
                "B cloned data cannot be changed through legacy source arrays");
        }
        finally
        {
            MapExtensionIslandLayout.PreferredAnchorX[8] = oldX;
            MapExtensionIslandLayout.FallbackAnchorX[0] = oldFX;
        }
    }

    private static void TestCachesAndSharedLeases()
    {
        MapExtensionIslandArt.Reset();
        int created = UnityEngine.Object.CreateCount;
        Check(!MapExtensionIslandArt.TryEnsure(12) && MapExtensionIslandArt.ShoreFor(12) == null &&
            MapExtensionIslandArt.OutlineFor(12) == null && MapExtensionIslandArt.PrepFor(12) == null &&
            MapExtensionIslandArt.ReadResourceBytes(12) == null && UnityEngine.Object.CreateCount == created,
            "unknown service land rejects without cache or Unity allocation");
        Check(MapExtensionIslandArt.TryEnsure(13) && !MapExtensionIslandArt.Ready &&
            MapExtensionIslandArt.Shore == null && MapExtensionIslandArt.Prep == null,
            "cold B decodes its own resource without touching A");
        var bShore = MapExtensionIslandArt.ShoreFor(13);
        var bOutline = MapExtensionIslandArt.OutlineFor(13);
        var bPrep = MapExtensionIslandArt.PrepFor(13);
        Check(bShore != null && bOutline != null && bShore.texture.width == 228 &&
            bShore.texture.height == 84 && bPrep.PlacementPixels == 5652, "B cache has strict frame and own mask");
        Check(MapExtensionIslandArt.TryEnsure() && MapExtensionIslandArt.Ready, "legacy ensure alias still loads A");
        var aShore = MapExtensionIslandArt.Shore;
        var aOutline = MapExtensionIslandArt.Outline;
        var aPrep = MapExtensionIslandArt.Prep;
        Check(aShore != bShore && aOutline != bOutline && !ReferenceEquals(aPrep, bPrep) &&
            ReferenceEquals(MapExtensionIslandArt.PrepFor(13), bPrep), "A and B distinct pairs and prep identities");
        var nativeA = new Sprite(); var nativeB = new Sprite();
        var imageA = new UnityEngine.UI.Image { sprite = nativeA };
        var imageB = new UnityEngine.UI.Image { sprite = nativeB };
        object ownerA = new object(), ownerB = new object();
        Check(MapExtensionIslandArt.TryBorrow(imageA, aShore, ownerA) != null &&
            MapExtensionIslandArt.TryBorrow(imageB, bShore, ownerB) != null &&
            MapExtensionIslandArt.LeaseCount == 2, "both caches use the shared image lease registry");
        Check(!MapExtensionIslandArt.DestroyCacheIfUnused() && MapExtensionIslandArt.Shore != null &&
            MapExtensionIslandArt.ShoreFor(13) != null, "A/B leases prevent cache destruction");
        MapExtensionIslandArt.ReleaseOwner(ownerA);
        Check(imageA.sprite == nativeA && imageB.sprite == bShore &&
            !MapExtensionIslandArt.DestroyCacheIfUnused() && MapExtensionIslandArt.Shore != null,
            "A released but live B lease still protects both pairs");
        MapExtensionIslandArt.ReleaseOwner(ownerB);
        Check(imageB.sprite == nativeB && MapExtensionIslandArt.DestroyCacheIfUnused() &&
            MapExtensionIslandArt.Shore == null && MapExtensionIslandArt.ShoreFor(13) == null &&
            MapExtensionIslandArt.Prep == null && MapExtensionIslandArt.PrepFor(13) == null,
            "last release allows both cache pairs and prep identities to clear");
        Check(MapExtensionIslandArt.TryEnsure(13) && MapExtensionIslandArt.TryEnsure(11) &&
            !ReferenceEquals(MapExtensionIslandArt.Prep, aPrep) &&
            !ReferenceEquals(MapExtensionIslandArt.PrepFor(13), bPrep), "destroy/rebuild generates fresh per-land prep keys");

        // A failed B restore must retain both pairs while its shared lease is outstanding.
        aPrep = MapExtensionIslandArt.Prep; bPrep = MapExtensionIslandArt.PrepFor(13);
        imageB = new UnityEngine.UI.Image { sprite = nativeB };
        MapExtensionIslandArt.TryBorrow(imageB, MapExtensionIslandArt.ShoreFor(13), ownerB);
        imageB.ThrowOnSet = true;
        int destroyed = UnityEngine.Object.DestroyCount;
        MapExtensionIslandArt.Reset();
        Check(MapExtensionIslandArt.PendingRestores > 0 && UnityEngine.Object.DestroyCount == destroyed &&
            ReferenceEquals(MapExtensionIslandArt.Prep, aPrep) &&
            ReferenceEquals(MapExtensionIslandArt.PrepFor(13), bPrep), "B before-write setter throw keeps restore responsibility and both pairs");
        imageB.ThrowOnSet = false;
        MapExtensionIslandArt.Reset();
        Check(imageB.sprite == nativeB && MapExtensionIslandArt.PendingRestores == 0 &&
            MapExtensionIslandArt.LeaseCount == 0 && MapExtensionIslandArt.Prep == null &&
            MapExtensionIslandArt.PrepFor(13) == null, "B before-write failure recovery clears both pairs after restore");

        MapExtensionIslandArt.TryEnsure(11); MapExtensionIslandArt.TryEnsure(13);
        aPrep = MapExtensionIslandArt.Prep; bPrep = MapExtensionIslandArt.PrepFor(13);
        imageB = new UnityEngine.UI.Image { sprite = nativeB };
        MapExtensionIslandArt.TryBorrow(imageB, MapExtensionIslandArt.ShoreFor(13), ownerB);
        imageB.WriteThenThrowSet = true; imageB.ReadFaultAfterWriteThrow = true;
        destroyed = UnityEngine.Object.DestroyCount;
        MapExtensionIslandArt.Reset();
        Check(imageB._sprite == nativeB && MapExtensionIslandArt.PendingRestores > 0 &&
            UnityEngine.Object.DestroyCount == destroyed && ReferenceEquals(MapExtensionIslandArt.Prep, aPrep) &&
            ReferenceEquals(MapExtensionIslandArt.PrepFor(13), bPrep), "B write-then-throw with unknown readback retains both pairs");
        imageB.WriteThenThrowSet = false; imageB.ReadFaultAfterWriteThrow = false; imageB.ThrowOnGet = false;
        MapExtensionIslandArt.Reset();
        Check(imageB.sprite == nativeB && MapExtensionIslandArt.LeaseCount == 0 &&
            MapExtensionIslandArt.PendingRestores == 0 && MapExtensionIslandArt.Prep == null &&
            MapExtensionIslandArt.PrepFor(13) == null, "B write-then-throw recovery finalizes before cache destruction");

        // Existing fake hooks cover B decode and first-Sprite failures without changing shared stubs.
        MapExtensionIslandArt.TryEnsure(11); aPrep = MapExtensionIslandArt.Prep;
        int alive = UnityEngine.Object.AliveCount;
        ImageConversion.FailNext = true;
        Check(!MapExtensionIslandArt.TryEnsure(13) && ReferenceEquals(MapExtensionIslandArt.Prep, aPrep) &&
            MapExtensionIslandArt.PrepFor(13) == null && UnityEngine.Object.AliveCount == alive,
            "B decode failure cleans temporaries and cannot substitute A cache");
        created = UnityEngine.Object.CreateCount;
        Check(!MapExtensionIslandArt.TryEnsure(13) && UnityEngine.Object.CreateCount == created,
            "B failed attempt does not retry on every ensure");
        MapExtensionIslandArt.Reset();
        MapExtensionIslandArt.TryEnsure(11); aPrep = MapExtensionIslandArt.Prep;
        alive = UnityEngine.Object.AliveCount;
        Sprite.FailNextCreate = true;
        Check(!MapExtensionIslandArt.TryEnsure(13) && ReferenceEquals(MapExtensionIslandArt.Prep, aPrep) &&
            MapExtensionIslandArt.ShoreFor(13) == null && MapExtensionIslandArt.OutlineFor(13) == null &&
            UnityEngine.Object.AliveCount == alive, "B Sprite failure cleans its partial pair and preserves A");
        MapExtensionIslandArt.Reset();
        Check(MapExtensionIslandArt.TryEnsure(13), "B retry is available only after explicit cache reset");
        MapExtensionIslandArt.Reset();
    }

    private static void TestInvalid()
    {
        Check(MapExtensionIslandArtVariant.Prepare(12, new Color32[1], 1, 1) == null, "unknown prepare rejected");
        Check(MapExtensionIslandArtVariant.Prepare(11, null, 1, 1) == null, "null pixels rejected");
        Check(MapExtensionIslandArtVariant.Prepare(13, new Color32[1], 0, 1) == null &&
            MapExtensionIslandArtVariant.Prepare(13, new Color32[1], -1, 1) == null, "nonpositive dimensions rejected");
        Check(MapExtensionIslandArtVariant.Prepare(11, new Color32[1], int.MaxValue, 2) == null &&
            MapExtensionIslandArtVariant.Prepare(13, new Color32[1], 65536, 65536) == null,
            "long dimensions guard rejects int multiplication overflow before BuildPrep");
        Check(MapExtensionIslandArtVariant.Prepare(13, new Color32[6], 2, 4) == null,
            "source length mismatch rejected");
        var oversized = new Color32[3500 * 1250];
        Array.Fill(oversized, new Color32(227, 227, 227, 255));
        Check(MapExtensionIslandArtVariant.Prepare(11, oversized, 3500, 1250) == null,
            "opaque >4M A-shaped input rejected before allocating legacy prep scratch arrays");
        var opaque = Enumerable.Repeat(new Color32(227, 227, 227, 255), 64).ToArray();
        Check(MapExtensionIslandArtVariant.Prepare(11, opaque, 8, 8) == null &&
            MapExtensionIslandArtVariant.Prepare(13, opaque, 8, 8) == null, "unexpected prepared dimensions rejected");
        Check(MapExtensionIslandArtVariant.Prepare(13, new Color32[64], 8, 8) == null,
            "empty alpha rejected");
    }

    private static void TestFullColorEgypt()
    {
        string[] islandHashes =
        {
            "2bf17bb588d9d001ee49f2f430d7953336164c33078398bfae76471586a63476",
            "b98fb5cd43527bbb589662923c6a0f75f78a713bbbf4406d1a7a198855a8a483",
            "f02649c5c485cbec384d1e1133ed7a37677a161a6914667a6863045f48115611"
        };
        string[] landmarkHashes =
        {
            "97da558c9a2d236436976d8cf03fa310b721e0c332432190787481e4c8a3f470",
            "d66f94ad62063009019ce96e01dd1e221b98ccf771559e77fbec39fb42b06893",
            "d4bc0d74f65092847d435a46859080708bce1433f5f5ea70a5d6313829df4ea3"
        };
        int[] bodyPixels = { 9217, 9510, 9264 };
        float[] widths = { 25, 24, 21, 25, 21, 21, 29, 29, 26, 28, 28, 40, 22, 24, 40, 20 };
        float[] heights = { 16, 22, 26, 17, 18, 18, 13, 13, 14, 18, 13, 25, 19, 32, 26, 20 };
        foreach (int land in new[] { 6, 10, 12, -1 })
            Check(!MapExtensionIslandArtVariant.IsSupported(land)
                && MapExtensionIslandArtVariant.ResourceNameFor(land) == null, "unsupported land " + land);

        for (int i = 0; i < 3; i++)
        {
            int land = i + 7;
            string name = $"KingdomEnhancedMod.KEM_MapEgyptIsland{land}.png";
            byte[] island = Read(name);
            byte[] landmark = Read($"KingdomEnhancedMod.KEM_MapEgyptLandmark{land}.png");
            Png.DecodeBottomUp(island, out int width, out int height, out Color32[] source);
            Png.DecodeBottomUp(landmark, out int lw, out int lh, out _);
            Check(width == 228 && height == 84 && Sha(island) == islandHashes[i], name + " exact asset");
            Check(lw == 88 && lh == 56 && Sha(landmark) == landmarkHashes[i], name + " exact landmark");
            Check(MapExtensionIslandArtVariant.IsSupported(land) &&
                MapExtensionIslandArtVariant.ResourceNameFor(land) == name, name + " routes to its own asset");

            var prep = MapExtensionIslandArtVariant.Prepare(land, source, width, height);
            Check(prep != null && prep.Width == 228 && prep.Height == 84 && prep.LevelsUsed == 0, name + " full-color frame");
            if (prep == null) continue;
            var opaque = source.Select(p => p.a > 24 ? new Color32(p.r, p.g, p.b, 255) : default).ToArray();
            Check(SamePixels(opaque, prep.Shore) && prep.Shore.Any(p => p.r == 222 && p.g == 192 && p.b == 149),
                name + " exact RGBA including warm sand and detached ripples");

            // An opaque connected subset holding a majority of opaque pixels must be the largest component.
            int seed = Array.IndexOf(prep.Mask, true);
            var reached = new HashSet<int> { seed };
            var pending = new Stack<int>();
            pending.Push(seed);
            while (pending.Count > 0 && seed >= 0)
                foreach (int n in Neighbors(pending.Pop(), width, height))
                    if (prep.Mask[n] && reached.Add(n)) pending.Push(n);
            int opaqueCount = opaque.Count(p => p.a != 0);
            Check(prep.IslandPixels == bodyPixels[i] && reached.Count == bodyPixels[i]
                && prep.Mask.Count(m => m) == reached.Count && reached.All(p => opaque[p].a == 255)
                && opaqueCount > reached.Count && reached.Count * 2 > opaqueCount && prep.ComponentCount > 1,
                name + " largest four-connected body excludes detached pixels");
            var expectedRing = prep.Mask.Select((m, j) => !m && Neighbors(j, width, height).Any(n => prep.Mask[n])
                ? new Color32(255, 255, 255, 255) : default).ToArray();
            Check(SamePixels(expectedRing, prep.Outline), name + " exact white outer ring");

            int frontCliff = 0;
            bool safe = true;
            for (int x = 0; x < width; x++)
            {
                bool reachedSand = false;
                for (int y = 0; y < height; y++)
                {
                    int j = y * width + x;
                    Color32 pixel = opaque[j];
                    bool body = prep.Mask[j];
                    if (body && pixel.r >= 205 && pixel.g >= 175 && pixel.b >= 130
                        && (pixel.r < 240 || pixel.g < 218)) reachedSand = true;
                    if (body && !reachedSand && pixel.r < 200) frontCliff++;
                    if (prep.PlacementMask[j] && (!body || !reachedSand)) safe = false;
                }
            }
            Check(safe && frontCliff > 500 && prep.PlacementPixels > 5000
                && prep.PlacementPixels == prep.PlacementMask.Count(m => m), name + " broad plateau above cliffs and jetty");

            bool detail = MapExtensionShapePlan.TryPlanDetailBox(MapExtensionShapePlan.DetailPageHalfWidth,
                MapExtensionShapePlan.DetailLegendRight, MapExtensionShapePlan.DetailWaterGap,
                MapExtensionShapePlan.DetailMaxWidth, width / (float)height, MapExtensionShapePlan.DetailCenterY,
                out MapIconBox frame, out _);
            Check(detail, name + " production detail frame");
            MapIconBox area = MapWorldLayout.IconAreaOf(frame);
            var mask = new MapShoreMask(width, height, prep.PlacementMask);
            var placements = new List<MapIconPlacement>();
            foreach (int count in new[] { 8, 10, 16 })
            {
                var requests = Enumerable.Range(0, count)
                    .Select(j => new MapIconRequest(MapIconKind.Steed, 100 + j, j, widths[j], heights[j])).ToList();
                bool placed = MapExtensionIslandLayout.TryPlan(area, requests, null, frame, mask,
                    placements, out float scale, out int failed, anchors: MapExtensionIslandArtVariant.AnchorsFor(land));
                Check(placed && failed == 0 && placements.Select(p => p.RequestIndex).Distinct().Count() == count
                    && placements.All(p => MapExtensionIslandLayout.FootprintInsideShore(
                        new MapIconBox(p.X, p.Y, p.X + p.Request.Width * scale, p.Y + p.Request.Height * scale), frame, mask)),
                    name + $" {count} complete icon footprints in the sand at {scale:F2}");
            }
            var page = new MapIconBox(-MapExtensionShapePlan.DetailPageHalfWidth, -MapExtensionShapePlan.DetailPageHalfHeight,
                MapExtensionShapePlan.DetailPageHalfWidth, MapExtensionShapePlan.DetailPageHalfHeight);
            Check(MapExtensionShapePlan.TryComputeDetailIconArea(frame, page, 0f, out MapIconBox detailArea),
                name + " grounded detail area");
            var legacy = Enumerable.Range(0, 16).Select(j =>
            {
                MapIconSizePolicy.Normalize(widths[j], heights[j], MapIconKind.Steed, out float w, out float h);
                return new MapIconRequest(MapIconKind.Steed, 100 + j, j, w, h);
            }).ToList();
            if (land == 8)
            {
                bool ok = MapExtensionIslandLayout.TryPlan(detailArea, legacy, null, frame, mask,
                    placements, out float scale, out int failed, anchors: MapExtensionIslandArtVariant.AnchorsFor(land),
                    footGrounded: true);
                Check(ok && failed == 0 && placements.Count == legacy.Count &&
                    placements.All(p => MapExtensionIslandLayout.FootGroundedInsideShore(
                        new MapIconBox(p.X, p.Y, p.X + p.Request.Width * scale, p.Y + p.Request.Height * scale), frame, mask)),
                    name + $" legacy sixteen grounded on one page scale={scale:F2}");
            }
            Console.WriteLine($"Egypt {land} body={prep.IslandPixels} placement={prep.PlacementPixels} components={prep.ComponentCount}");
        }
        Check(MapExtensionIslandArtVariant.Prepare(7, new Color32[228 * 84], 228, 84) == null
            && MapExtensionIslandArtVariant.Prepare(8, new Color32[228 * 83], 228, 84) == null
            && MapExtensionIslandArtVariant.Prepare(9, new Color32[228 * 84], 84, 228) == null,
            "Egypt rejects empty, truncated and misdimensioned source art");
    }

    private static IEnumerable<int> Neighbors(int index, int width, int height)
    {
        if (index % width > 0) yield return index - 1;
        if (index % width < width - 1) yield return index + 1;
        if (index >= width) yield return index - width;
        if (index < width * (height - 1)) yield return index + width;
    }

    private static int Main()
    {
        Check(MapExtensionIslandArtVariant.IsSupported(11), "physical11 supported");
        if (_failures > 0) return 1;
        Check(MapExtensionIslandArtVariant.IsSupported(13) && MapExtensionIslandArtVariant.IsSupported(14)
            && !MapExtensionIslandArtVariant.IsSupported(10) &&
            !MapExtensionIslandArtVariant.IsSupported(12) && !MapExtensionIslandArtVariant.IsSupported(-1),
            "support only physical11/13/14");
        Check(MapExtensionIslandArtVariant.ResourceNameFor(11) == AResource &&
            MapExtensionIslandArtVariant.ResourceNameFor(13) == BResource &&
            MapExtensionIslandArtVariant.ResourceNameFor(14) == CResource &&
            MapExtensionIslandArtVariant.ResourceNameFor(12) == null, "exact per-land resource names");
        byte[] a = Read(AResource), b = Read(BResource), c = Read(CResource);
        Check(Sha(c) == "7a75ae49de5df4c6b0c887d3c3d369fbf69272ad4266870ca26ef50279bc2125",
            "C reviewed raw bytes embedded");
        Check(Sha(a) == "902048ccf274bafd3ecc84c010e0b022ed958883db6865de75f09fb4f4aff4e5" &&
            Sha(b) == "699cd2f30e9944db68d87ec0179e97ac75f2c608d6298f9df164e1120a1ae744", "reviewed raw asset bytes embedded");
        Png.DecodeBottomUp(a, out int aw, out int ah, out Color32[] ap);
        Png.DecodeBottomUp(b, out int bw, out int bh, out Color32[] bp);
        Png.DecodeBottomUp(c, out int cw, out int ch, out Color32[] cp);
        TestA(ap, aw, ah); TestB(bp, bw, bh); TestC(cp, cw, ch);
        TestFullColorEgypt();
        TestAnchors(); TestInvalid(); TestCachesAndSharedLeases(); TestEgyptCacheRecovery();
        Console.WriteLine("Map art variant checks=" + _checks + " failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
