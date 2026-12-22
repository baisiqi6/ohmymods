using System.Text.Json;
using KingdomEnhancedMod;
using UnityEngine;
using UObject = UnityEngine.Object;

internal static class Program
{
    private static readonly Vector3 Origin = new(2f, -3f, 4f);
    private static int passed;

    private static void Main()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.json")));
        var strips = manifest.RootElement.GetProperty("strips").EnumerateArray().ToArray();
        var kinds = Enum.GetValues<PixelFxKind>();
        float[] lifetimes = { .30f, .36f, .38f, .24f, .38f, .38f, .44f };
        Check(kinds.Length == strips.Length && strips.Length == lifetimes.Length, "fixture covers all seven strips");
        for (int i = 0; i < kinds.Length; i++)
        {
            int index = i;
            Test(strips[i].GetProperty("id").GetString(), () =>
                CheckStrip(kinds[index], strips[index], lifetimes[index]));
        }
        Test("F2 peak anchor scaling", CheckAnchors);
        Test("96 lazy renderers, reuse and generation-safe cancel", CheckPool);
        Test("filtered clear and constant-time idle channel", CheckChannels);
        Test("shutdown releases every channel and cached strip while retiring old handles", CheckShutdown);
        Test("flip, alpha, and material lifetime", CheckLook);
        Test("externally destroyed renderer recovers", CheckExternalDestroy);
        Test("nonfinite and invalid input never acquires a slot", CheckInvalidInput);
        Test("corrupt PNG and partial sprite build clean up and reset", CheckLoadFailure);
        Test("optional strip honors six-frame timing, shares its decode and unloads", CheckOptionalStrip);
        Test("Samurai blast: six 48×32 frames at 12 FPS, authored pivot and 0.5s lifetime", CheckSamuraiBlast);
        Test("missing, corrupt and wrong-size optional strips use the shared fallback", CheckOptionalFallback);
        Console.WriteLine($"pixel-fx: {passed} passed");
    }

    private static void Test(string name, Action test)
    {
        UObject.Created.Clear();
        KingdomEnhancedPlugin.Instance.LogSource.Warnings.Clear();
        ImageConversion.Loads = 0;
        Sprite.CreateCalls = Sprite.FailAtCreate = 0;
        Texture2D.GetPixels32Calls = 0;
#if ANDROID
        AndroidTexturePixels.ReadCalls = 0;
#endif
        try
        {
            test();
            passed++;
            Console.WriteLine("PASS " + name);
        }
        finally
        {
            PixelFxPlayer.ResetForTests();
            ImageConversion.MutateInput = null;
        }
    }

    private static PixelFxHandle Play(PixelFxKind kind = PixelFxKind.ShieldBlock,
        PixelFxChannel channel = PixelFxChannel.Shield, int subTag = 0, float anchor = 0f) =>
        PixelFxPlayer.Play(kind, channel, Origin, false, 0, 0, 0, anchorSeconds: anchor, subTag: subTag);

    private static SpriteRenderer Current()
        => UObject.Created.OfType<SpriteRenderer>().Single(renderer => !renderer.Destroyed && renderer.enabled);

    private const string OptionalSix = "optional-teleport-six.png";

    private static PixelFxHandle PlayOptional(string file, float anchor = .12f)
        => PixelFxPlayer.PlayOptionalStrip(PixelFxKind.TeleportAssistant, file, PixelFxChannel.Teleport,
            Origin, false, 0, 0, 0, alpha: .85f, anchorSeconds: anchor);

    private static void CheckOptionalStrip()
    {
        var handle = PlayOptional(OptionalSix);
        Check(handle.IsValid && Sprite.CreateCalls == 6, "six optional frames built");
        var renderer = Current();
        var initial = renderer.sprite;
        var texture = initial.texture;
        Check(texture.width == 264 && texture.height == 36 && initial.pivot == new Vector2(22f, 3f)
            && initial.pixelsPerUnit == 32f && texture.filterMode == FilterMode.Point
            && texture.wrapMode == TextureWrapMode.Clamp, "optional strip geometry and sampling");
        Check(renderer.color == new Color(1f, 1f, 1f, .85f), "white vertex RGB and authored alpha");
        PixelFxPlayer.TickChannel(PixelFxChannel.Teleport, .119f);
        Check(renderer.sprite.rect.x == 88, "F2 before the reveal");
        PixelFxPlayer.TickChannel(PixelFxChannel.Teleport, .002f);
        Check(renderer.sprite.rect.x == 88, "F2 after the reveal");
        PixelFxPlayer.TickChannel(PixelFxChannel.Teleport, .25f);
        Check(!renderer.enabled, "six-frame strip expires");
        Check(PlayOptional(OptionalSix).IsValid && ImageConversion.Loads == 1
            && Current().sprite == initial, "repeat uses the cached sprites");
        PixelFxPlayer.Shutdown();
        Check(texture.Destroyed && initial.Destroyed, "shutdown frees the optional strip");
        Check(PlayOptional(OptionalSix).IsValid && ImageConversion.Loads == 2
            && Current().sprite != initial, "post-shutdown play loads a fresh strip");
    }

    private static void CheckOptionalFallback()
    {
        var warnings = KingdomEnhancedPlugin.Instance.LogSource.Warnings;
        var missing = PlayOptional("fx_teleport_banker_dwarf.png");
        var fallback = Current().sprite.texture;
        Check(missing.IsValid && fallback.width == 308 && ImageConversion.Loads == 1 && warnings.Count == 0,
            "missing optional resource only decodes fallback and stays silent");
        PixelFxPlayer.Cancel(missing);
        PixelFxPlayer.Cancel(PlayOptional("fx_teleport_banker_dwarf.png"));
        Check(ImageConversion.Loads == 1 && warnings.Count == 0, "missing strip remains silent");

        ImageConversion.MutateInput = bytes => bytes[..20];
        var corrupt = PlayOptional(OptionalSix);
        Check(corrupt.IsValid && Current().sprite.texture == fallback && warnings.Count == 1,
            "corrupt optional strip warns and uses the loaded fallback");
        PixelFxPlayer.Cancel(corrupt);
        ImageConversion.MutateInput = null;
        PixelFxPlayer.Cancel(PlayOptional(OptionalSix));
        Check(ImageConversion.Loads == 2 && warnings.Count == 1, "corrupt optional strip failure is cached");

        var wrongSize = PlayOptional("fx_shield_block.png");
        Check(wrongSize.IsValid && Current().sprite.texture == fallback && warnings.Count == 2
            && ImageConversion.Loads == 3, "wrong-sized strip falls back and warns once");
        PixelFxPlayer.Cancel(wrongSize);
        PixelFxPlayer.Cancel(PlayOptional("fx_shield_block.png"));
        Check(ImageConversion.Loads == 3 && warnings.Count == 2, "invalid dimensions are cached");
    }

    private static void CheckSamuraiBlast()
    {
        const float hold = 1f / 12f, epsilon = .00001f;
        var handle = PixelFxPlayer.PlayOptionalStrip(PixelFxKind.MusketMuzzle, "SamuraiMusketeerBlastFx.png",
            PixelFxChannel.Musket, Origin, true, 0, 0, 0, scale: .9f, anchorSeconds: hold);
        Check(handle.IsValid && Sprite.CreateCalls == 6 && ImageConversion.Loads == 1, "six embedded blast frames loaded");
        var renderer = Current();
        var texture = renderer.sprite.texture;
        Check(texture.width == 288 && texture.height == 32, "embedded blast dimensions");
        for (int frame = 0; frame < 6; frame++)
        {
            Sprite sprite = renderer.sprite;
            Check(renderer.enabled && sprite.texture == texture && sprite.rect == new Rect(frame * 48, 0, 48, 32),
                $"blast frame {frame} uses its authored cell");
            Check(sprite.pivot == new Vector2(4f, 16f) && sprite.pixelsPerUnit == 32f, "blast pivot and PPU");
            PixelFxPlayer.TickChannel(PixelFxChannel.Musket, frame == 0 ? hold - epsilon : hold - 2f * epsilon);
            Check(renderer.enabled && renderer.sprite == sprite, $"blast frame {frame} holds until its 12 FPS boundary");
            PixelFxPlayer.TickChannel(PixelFxChannel.Musket, 2f * epsilon);
        }
        Check(!renderer.enabled && renderer.sprite == null, "blast expires immediately after 0.5 seconds");
    }

    private static void CheckStrip(PixelFxKind kind, JsonElement strip, float lifetime)
    {
        int Int(string name) => strip.GetProperty(name).GetInt32();
        int width = Int("cellWidth"), height = Int("cellHeight"), frames = Int("frames");
        var pivot = strip.GetProperty("pivotUnityNormalized");
        var durations = strip.GetProperty("frameDurationsSeconds").EnumerateArray().Select(t => t.GetSingle()).ToArray();
        Check(durations.Length == frames && Near(durations.Sum(), lifetime)
            && Near(strip.GetProperty("totalSeconds").GetSingle(), lifetime), "authored duration sum");

        var handle = Play(kind);
        Check(handle.IsValid && handle.Generation == 1, "first lease");
        var renderer = Current();
        var texture = renderer.sprite.texture;
        Check(texture.width == Int("sheetWidth") && texture.height == Int("sheetHeight"), "decoded IHDR dimensions");
        Check(texture.filterMode == FilterMode.Point && texture.wrapMode == TextureWrapMode.Clamp && texture.anisoLevel == 0,
            "pixel sampling configuration");

        var palette = texture.Pixels.Where(pixel => pixel.a > 0)
            .Select(pixel => $"#{pixel.r:X2}{pixel.g:X2}{pixel.b:X2}").ToHashSet();
        Check(palette.SetEquals(strip.GetProperty("paletteHex").EnumerateArray().Select(color => color.GetString())),
            "decoded authored palette unchanged");
        Check(texture.Pixels.All(pixel => pixel.a == 255 || pixel == default), "binary alpha and clear RGB");
        Check(renderer.color == Color.white, "white vertex color preserves the original palette");

        float elapsed = 0f;
        for (int frame = 0; frame < frames; frame++)
        {
            Sprite sprite = renderer.sprite;
            Check(renderer.enabled && sprite.texture == texture && sprite.rect == new Rect(frame * width, 0, width, height),
                $"frame {frame} rectangle on the single strip texture");
            Check(sprite.pixelsPerUnit == Int("pixelsPerUnit")
                && Near(sprite.pivot.x, pivot[0].GetSingle() * width, .0001f)
                && Near(sprite.pivot.y, pivot[1].GetSingle() * height, .0001f), "frame PPU and Unity pivot");
            PixelFxPlayer.TickChannel(PixelFxChannel.Shield, durations[frame] - .0001f);
            Check(ReferenceEquals(sprite, renderer.sprite), $"frame {frame} holds for its authored duration");
            PixelFxPlayer.TickChannel(PixelFxChannel.Shield, .00011f);
            elapsed += durations[frame] + .00001f;
        }
        Check(Near(elapsed, lifetime, .0001f) && !renderer.enabled && renderer.sprite == null, "expires after last frame");
        Check(Sprite.CreateCalls == frames && ImageConversion.Loads == 1, "each frame built once");
#if ANDROID
        Check(AndroidTexturePixels.ReadCalls == 1 && Texture2D.GetPixels32Calls == 0, "Android uses owned PNG reader only");
#else
        Check(Texture2D.GetPixels32Calls == 1, "desktop reads the decoded strip once");
#endif
        Check(renderer.gameObject.Components.Count == 2
            && !UObject.Created.Any(component => component is MonoBehaviour or ParticleSystem), "one renderer, zero behaviours or particles");

        PixelFxPlayer.ResetForTests();
        Check(UObject.Created.OfType<Sprite>().All(sprite => sprite.Destroyed)
            && texture.Destroyed && renderer.gameObject.Destroyed, "reset destroys sprites, texture and renderer");
        Check(Play(kind).Generation == 1 && ImageConversion.Loads == 2, "reset opens decode and lease generation again");
    }

    private static void CheckAnchors()
    {
        foreach (float anchor in new[] { .12f, .18f })
        foreach (PixelFxKind kind in new[] { PixelFxKind.TeleportGoblin, PixelFxKind.TeleportAssistant })
        {
            Play(kind, PixelFxChannel.Teleport, anchor: anchor);
            var renderer = Current();
            PixelFxPlayer.TickChannel(PixelFxChannel.Teleport, anchor * .75f);
            Check(renderer.sprite.rect.x == 44, "F1 before peak");
            PixelFxPlayer.TickChannel(PixelFxChannel.Teleport, anchor * .25f);
            Check(renderer.sprite.rect.x == 88, "F2 at requested anchor");
            PixelFxPlayer.TickChannel(PixelFxChannel.Teleport, anchor * .25f);
            Check(renderer.sprite.rect.x == 132, "F3 after peak");
            PixelFxPlayer.TickChannel(PixelFxChannel.Teleport, anchor * 2f);
            Check(!renderer.enabled, "scaled lifetime");
        }
    }

    private static void CheckPool()
    {
        Check(PixelFxPlayer.MaxSlots == 96 && UObject.Created.Count == 0, "starts lazy with a 96-slot cap");
        var handles = Enumerable.Range(0, 96).Select(_ => Play()).ToArray();
        Check(handles.All(handle => handle.IsValid) && PixelFxPlayer.ActiveCount(PixelFxChannel.Shield) == 96, "all slots available");
        Check(!Play().IsValid && UObject.Created.OfType<SpriteRenderer>().Count() == 96, "hard cap limits renderer count");
        PixelFxPlayer.Cancel(handles[0]);
        var fresh = Play();
        Check(fresh.Slot == handles[0].Slot && fresh.Generation > handles[0].Generation, "slot reused with a new lease");
        PixelFxPlayer.Cancel(handles[0]);
        Check(PixelFxPlayer.ActiveCount(PixelFxChannel.Shield) == 96, "stale handle leaves new occupant alive");
        PixelFxPlayer.Cancel(fresh);
        Check(PixelFxPlayer.ActiveCount(PixelFxChannel.Shield) == 95, "fresh handle cancels once");
        PixelFxPlayer.ClearAll();
        Check(UObject.Created.OfType<SpriteRenderer>().All(r => !r.enabled && r.sprite == null), "ClearAll releases all renderers");
        Check(Play().Generation > fresh.Generation && UObject.Created.OfType<SpriteRenderer>().Count() == 96,
            "ClearAll preserves generation and reuses renderers");
    }

    private static void CheckChannels()
    {
        var tagged = Play(subTag: 1);
        var other = Play(subTag: 2);
        var muzzle = Play(PixelFxKind.MusketMuzzle, PixelFxChannel.Musket, 1);
        Check(tagged.IsValid && other.IsValid && muzzle.IsValid, "three active effects");
        PixelFxPlayer.ClearChannel(PixelFxChannel.Shield, 1);
        Check(PixelFxPlayer.ActiveCount(PixelFxChannel.Shield) == 1 && PixelFxPlayer.ActiveCount(PixelFxChannel.Musket) == 1,
            "filter targets one subtag in one channel");
        PixelFxPlayer.Cancel(tagged);
        Check(PixelFxPlayer.ActiveCount(PixelFxChannel.Shield) == 1, "filtered handle retired");
        PixelFxPlayer.ClearChannel(PixelFxChannel.Shield);
        Check(PixelFxPlayer.ActiveCount(PixelFxChannel.Shield) == 0 && PixelFxPlayer.ActiveCount(PixelFxChannel.Musket) == 1,
            "unfiltered clear is channel-local");
        for (int i = 1; i < PixelFxPlayer.MaxSlots; i++)
            Check(Play(PixelFxKind.MusketMuzzle, PixelFxChannel.Musket).IsValid, "fill the other channel");
        PixelFxPlayer.TickChannel(PixelFxChannel.Shield, .1f);
        UObject.LiveChecks = 0;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) PixelFxPlayer.TickChannel(PixelFxChannel.Shield, .1f);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Check(allocated == 0 && UObject.LiveChecks == 0 && PixelFxPlayer.ActiveCount(PixelFxChannel.Musket) == 96,
            "idle tick does no Unity work or allocation with a full foreign channel");
        Check(UObject.Created.OfType<SpriteRenderer>().Where(r => r.enabled).All(r => r.sprite.rect.x == 0), "no foreign frame advance");
        PixelFxPlayer.ClearAll();
        Check(PixelFxPlayer.ActiveCount(PixelFxChannel.Musket) == 0, "ClearAll resets channel counts");
    }

    private static void CheckShutdown()
    {
        var channels = Enum.GetValues<PixelFxChannel>();
        var handles = new[]
        {
            Play(PixelFxKind.ShieldBlock, PixelFxChannel.Shield),
            Play(PixelFxKind.MusketMuzzle, PixelFxChannel.Musket),
            Play(PixelFxKind.TeleportGoblin, PixelFxChannel.Teleport),
            Play(PixelFxKind.GreekFireBurst, PixelFxChannel.ArcherImpact)
        };
        var idleHandles = new[]
        {
            Play(PixelFxKind.ShieldBashWave, PixelFxChannel.Shield),
            Play(PixelFxKind.MusketHit, PixelFxChannel.Musket),
            Play(PixelFxKind.TeleportAssistant, PixelFxChannel.Teleport)
        };
        Check(handles.Concat(idleHandles).All(handle => handle.IsValid), "all seven strips loaded");
        foreach (var handle in idleHandles) PixelFxPlayer.Cancel(handle);
        Check(channels.All(channel => PixelFxPlayer.ActiveCount(channel) == 1), "all four channels simultaneously active");
        var roots = UObject.Created.OfType<GameObject>().Where(root => root.name == "KEM_PixelFx").ToArray();
        var sprites = UObject.Created.OfType<Sprite>().ToArray();
        var textures = UObject.Created.OfType<Texture2D>().ToArray();
        Check(roots.Length == 7 && textures.Length == 7 && sprites.Length == Sprite.CreateCalls,
            "capture active and idle roots and all decoded assets");

        PixelFxPlayer.Shutdown();
        Check(channels.All(channel => PixelFxPlayer.ActiveCount(channel) == 0), "shutdown empties all channels");
        Check(roots.All(root => root.Destroyed) && sprites.All(sprite => sprite.Destroyed)
            && textures.All(texture => texture.Destroyed), "shutdown destroys every root, sprite and texture");
        PixelFxPlayer.Shutdown();
        Check(channels.All(channel => PixelFxPlayer.ActiveCount(channel) == 0), "second shutdown is idempotent");

        var fresh = Play();
        Check(fresh.IsValid && fresh.Slot == handles[0].Slot && fresh.Generation > idleHandles[^1].Generation,
            "play reuses a slot with a generation newer than every pre-shutdown handle");
        foreach (var old in handles.Concat(idleHandles))
        {
            PixelFxPlayer.Cancel(old);
            Check(!PixelFxPlayer.UpdateSlotLook(old, Origin, true, 0, 0, 0, null), "old look update rejected");
        }
        var renderer = Current();
        Check(PixelFxPlayer.ActiveCount(PixelFxChannel.Shield) == 1 && !renderer.flipX
            && renderer.sprite is { Destroyed: false } && !renderer.sprite.texture.Destroyed && ImageConversion.Loads == 8,
            "fresh play decodes live assets and old handles leave it active and unchanged");
    }

    private static void CheckLook()
    {
        var source = new GameObject("source").AddComponent<SpriteRenderer>();
        var first = Play();
        var renderer = Current();
        var defaultMaterial = renderer.sharedMaterial;
        Check(!renderer.flipX, "right-facing polarity");
        Check(PixelFxPlayer.UpdateSlotLook(first, Origin, true, 3, 5, 7, source, .25f)
            && renderer.flipX && renderer.color == new Color(1f, 1f, 1f, .25f), "left-facing polarity and alpha");
        Check(renderer.transform.position == Origin && renderer.gameObject.layer == 7 && renderer.sortingLayerID == 3
            && renderer.sortingOrder == 5 && renderer.sharedMaterial == source.sharedMaterial, "look and material inherited");
        Check(PixelFxPlayer.UpdateSlotLook(first, Origin, false, 1, 2, 3, null) && renderer.sharedMaterial == defaultMaterial,
            "dropping the source restores a live default");
        PixelFxPlayer.UpdateSlotLook(first, Origin, true, 3, 5, 7, source);
        PixelFxPlayer.Cancel(first);
        Check(renderer.sharedMaterial == defaultMaterial, "release restores a live default");
        var second = Play();
        PixelFxPlayer.UpdateSlotLook(second, Origin, true, 3, 5, 7, source);
        UObject.Destroy(defaultMaterial);
        Check(PixelFxPlayer.UpdateSlotLook(second, Origin, false, 0, 0, 0, null) && renderer.enabled,
            "look update skips destroyed default");
        PixelFxPlayer.UpdateSlotLook(second, Origin, true, 3, 5, 7, source);
        PixelFxPlayer.Cancel(second);
        Check(!renderer.Destroyed && renderer.sprite == null && !renderer.enabled, "release skips destroyed default");
    }

    private static void CheckExternalDestroy()
    {
        var stale = Play();
        var lost = Current();
        UObject.Destroy(lost);
        PixelFxPlayer.TickChannel(PixelFxChannel.Shield, .01f);
        Check(PixelFxPlayer.ActiveCount(PixelFxChannel.Shield) == 0, "destroyed renderer releases its active lease");
        var fresh = Play();
        Check(fresh.IsValid && fresh.Slot == stale.Slot && lost.gameObject.Destroyed && Current() != lost,
            "reuse replaces the dead renderer root");
        PixelFxPlayer.Cancel(stale);
        Check(Current().sprite != null && ImageConversion.Loads == 1, "new lease survives, no PNG reload");
    }

    private static void CheckInvalidInput()
    {
        bool Reject(Vector3 position, float scale = 1f, float anchor = 0f)
            => !PixelFxPlayer.Play(PixelFxKind.ShieldBlock, PixelFxChannel.Shield, position,
                false, 0, 0, 0, scale: scale, anchorSeconds: anchor).IsValid;
        Check(Reject(new Vector3(float.NaN, 2, 3)) && Reject(new Vector3(1, float.PositiveInfinity, 3))
            && Reject(new Vector3(1, 2, float.NegativeInfinity)), "all position axes checked");
        foreach (float value in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            Check(Reject(Origin, scale: value), "bad scale rejected");
        foreach (float value in new[] { -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            Check(Reject(Origin, anchor: value), "bad anchor rejected");
        Check(ImageConversion.Loads == 0 && UObject.Created.Count == 0, "invalid inputs do not decode or create");
        Check(Play().IsValid, "zero anchor is valid");
        var initial = Current().sprite;
        foreach (float delta in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
            PixelFxPlayer.TickChannel(PixelFxChannel.Shield, delta);
        Check(ReferenceEquals(initial, Current().sprite), "invalid tick deltas do not advance");
        PixelFxPlayer.TickChannel(PixelFxChannel.Shield, 20f);
        Check(PixelFxPlayer.ActiveCount(PixelFxChannel.Shield) == 0, "large tick expires safely");
    }

    private static void CheckLoadFailure()
    {
        ImageConversion.MutateInput = bytes => bytes[..(bytes.Length / 2)];
        Check(!Play().IsValid && !Play().IsValid && ImageConversion.Loads == 1, "corrupt strip fails closed once");
        Check(UObject.Created.OfType<Texture2D>().Single().Destroyed && !UObject.Created.OfType<GameObject>().Any(),
            "decode failure destroys the partial texture before creating any root");
        PixelFxPlayer.ResetForTests();
        ImageConversion.MutateInput = null;
        Sprite.FailAtCreate = 3;
        Check(!Play().IsValid && UObject.Created.OfType<Sprite>().Count() == 2
            && UObject.Created.OfType<Sprite>().All(sprite => sprite.Destroyed)
            && UObject.Created.OfType<Texture2D>().All(texture => texture.Destroyed), "partial sprite build cleaned up");
        Check(PixelFxPlayer.ActiveCount(PixelFxChannel.Shield) == 0, "failed load leaves no live slots");
        PixelFxPlayer.ResetForTests();
        Sprite.FailAtCreate = 0;
        Check(Play().IsValid && Current().sprite != null, "valid load works after reset");
    }

    private static bool Near(float a, float b, float tolerance = .00001f) => MathF.Abs(a - b) <= tolerance;
    private static void Check(bool passed, string message) { if (!passed) throw new InvalidOperationException(message); }
}
