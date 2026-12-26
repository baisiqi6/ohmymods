// patch-gg/pixelfx (https://github.com/patch-gg/pixelfx)
// Dynamic timing and shape reference only.
//
// MIT License
// Copyright (c) 2026 Patch
// Copyright (c) 2026 Hugo Duprez
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace KingdomEnhancedMod;

internal enum PixelFxChannel : byte { Shield, Musket, Teleport, ArcherImpact }

internal enum PixelFxKind : byte
{
    ShieldBlock,
    ShieldBashWave,
    MusketMuzzle,
    MusketHit,
    TeleportGoblin,
    TeleportAssistant,
    GreekFireBurst
}

internal readonly struct PixelFxHandle
{
    internal readonly int Slot;
    internal readonly long Generation;

    internal PixelFxHandle(int slot, long generation)
    {
        Slot = slot;
        Generation = generation;
    }

    internal bool IsValid => Generation > 0 && (uint)Slot < PixelFxPlayer.MaxSlots;
}

internal static class PixelFxPlayer
{
    internal const int MaxSlots = 96;

    private sealed class StripSpec
    {
        internal readonly string Resource;
        internal readonly int FrameWidth, StripHeight;
        internal readonly Vector2 PivotNormalized;
        internal readonly float AnchorSeconds;
        internal readonly float[] FrameEnds;
        internal bool LoadAttempted;
        internal Texture2D Texture;
        internal Sprite[] Sprites;
        internal int StripWidth => FrameWidth * FrameEnds.Length;

        internal StripSpec(string file, int frameWidth, int stripHeight, Vector2 pivot,
            float anchorSeconds, params float[] durations)
        {
            Resource = "KingdomEnhancedMod." + file;
            FrameWidth = frameWidth;
            StripHeight = stripHeight;
            PivotNormalized = pivot;
            AnchorSeconds = anchorSeconds;
            FrameEnds = durations;
            for (int i = 1; i < FrameEnds.Length; i++) FrameEnds[i] += FrameEnds[i - 1];
        }
    }

    private static readonly StripSpec[] Specs =
    {
        new("fx_shield_block.png", 32, 32, new Vector2(10f / 32f, 16f / 32f), 0.04f,
            0.04f, 0.04f, 0.05f, 0.05f, 0.06f, 0.06f),
        new("fx_shield_bash_wave.png", 56, 28, new Vector2(28f / 56f, 3f / 28f), 0.09f,
            0.04f, 0.05f, 0.06f, 0.07f, 0.07f, 0.07f),
        new("fx_musket_muzzle.png", 40, 24, new Vector2(3f / 40f, 11f / 24f), 0.04f,
            0.04f, 0.05f, 0.06f, 0.07f, 0.08f, 0.08f),
        new("fx_musket_hit.png", 24, 24, new Vector2(18f / 24f, 12f / 24f), 0.035f,
            0.035f, 0.045f, 0.05f, 0.055f, 0.055f),
        new("fx_teleport_goblin.png", 44, 36, new Vector2(22f / 44f, 3f / 36f), 0.1225f,
            0.045f, 0.05f, 0.055f, 0.06f, 0.055f, 0.055f, 0.06f),
        new("fx_teleport_assistant.png", 44, 36, new Vector2(22f / 44f, 3f / 36f), 0.1225f,
            0.045f, 0.05f, 0.055f, 0.06f, 0.055f, 0.055f, 0.06f),
        new("fx_greek_fire_burst.png", 28, 28, new Vector2(14f / 28f, 10f / 28f), 0.095f,
            0.04f, 0.055f, 0.06f, 0.065f, 0.07f, 0.075f, 0.075f)
    };

    private static readonly Dictionary<(PixelFxKind Fallback, string File), StripSpec> OptionalSpecs = new();

    private struct Slot
    {
        internal GameObject Root;
        internal Transform Transform;
        internal SpriteRenderer Renderer;
        internal Material DefaultMaterial;
        internal bool BorrowedMaterial;
        internal StripSpec Spec;
        internal PixelFxChannel Channel;
        internal int SubTag, ActiveIndex, Frame;
        internal int SpawnFrame;
        internal long Generation;
        internal float Age, SpeedScale;
    }

    private static readonly Slot[] Slots = new Slot[MaxSlots];
    private static readonly int[] _activeSlots = new int[MaxSlots];
    private static readonly int[] _channelActiveCounts = new int[4];
    private static int _activeCount;
    private static long _generation;
    private static bool _loggedRendererFailure;

    internal static int ActiveCount(PixelFxChannel channel) => _channelActiveCounts[(int)channel];

    internal static PixelFxHandle Play(PixelFxKind kind, PixelFxChannel channel, Vector3 position,
        bool flipX, int sortingLayerId, int sortingOrder, int layer, SpriteRenderer materialSource = null,
        float alpha = 1f, float scale = 1f, float anchorSeconds = 0f, int subTag = 0,
        int replaceOldestAtCount = 0, int skipFrame = int.MinValue)
        => PlayOptionalStrip(kind, null, channel, position, flipX, sortingLayerId, sortingOrder, layer,
            materialSource, alpha, scale, anchorSeconds, subTag, replaceOldestAtCount, skipFrame);

    internal static PixelFxHandle PlayOptionalStrip(PixelFxKind fallbackKind, string resourceFile,
        PixelFxChannel channel, Vector3 position, bool flipX, int sortingLayerId, int sortingOrder, int layer,
        SpriteRenderer materialSource = null, float alpha = 1f, float scale = 1f, float anchorSeconds = 0f,
        int subTag = 0, int replaceOldestAtCount = 0, int skipFrame = int.MinValue)
    {
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z)
            || !(scale > 0f && float.IsFinite(scale))
            || !(anchorSeconds >= 0f && float.IsFinite(anchorSeconds))
            || _generation == long.MaxValue) return default;
        StripSpec spec = ResolveStrip(fallbackKind, resourceFile);
        float speedScale = anchorSeconds > 0f ? spec.AnchorSeconds / anchorSeconds : 1f;
        if (!float.IsFinite(speedScale) || !EnsureLoaded(spec)) return default;

        if (replaceOldestAtCount > 0 && ActiveCount(channel) >= replaceOldestAtCount)
            ReleaseOldest(channel);
        if (_activeCount == MaxSlots) return default;

        int index = 0;
        while (Slots[index].Generation != 0) index++;
        ref Slot slot = ref Slots[index];
        try
        {
            EnsureRenderer(ref slot);
            slot.Renderer.sprite = spec.Sprites[0];
            var size = new Vector3(scale, scale, 1f);
#if IL2CPP && !ANDROID
            Il2CppFastRead.TransformSetLocalScale(slot.Transform, size);
#else
            slot.Transform.localScale = size;
#endif
            ApplyLook(ref slot, position, flipX, sortingLayerId, sortingOrder, layer, materialSource, alpha);
            SetEnabled(slot.Renderer, true);
        }
        catch (Exception e)
        {
            DiscardRenderer(ref slot, e);
            return default;
        }

        slot.Spec = spec;
        slot.Channel = channel;
        slot.SubTag = subTag;
        slot.Frame = 0;
        slot.SpawnFrame = skipFrame;
        slot.Age = 0f;
        slot.SpeedScale = speedScale;
        slot.Generation = ++_generation;
        slot.ActiveIndex = _activeCount;
        _activeSlots[_activeCount++] = index;
        _channelActiveCounts[(int)channel]++;
        return new PixelFxHandle(index, slot.Generation);
    }

    internal static void TickChannel(PixelFxChannel channel, float deltaSeconds, int currentFrame = int.MinValue)
    {
        if (_channelActiveCounts[(int)channel] == 0) return;
        if (!(deltaSeconds > 0f) || !float.IsFinite(deltaSeconds)) return;
        for (int i = _activeCount - 1; i >= 0; i--)
        {
            int index = _activeSlots[i];
            ref Slot slot = ref Slots[index];
            if (slot.Channel != channel) continue;
            if (currentFrame != int.MinValue && slot.SpawnFrame == currentFrame)
            {
                slot.SpawnFrame = int.MinValue;
                continue;
            }
            slot.SpawnFrame = int.MinValue;
            slot.Age += deltaSeconds * slot.SpeedScale;
            float[] ends = slot.Spec.FrameEnds;
            if (!IsLive(slot.Renderer) || slot.Age >= ends[ends.Length - 1])
            {
                Release(index);
                continue;
            }

            int frame = slot.Frame;
            while (frame + 1 < ends.Length && slot.Age >= ends[frame]) frame++;
            if (frame == slot.Frame) continue;
            try
            {
                slot.Renderer.sprite = slot.Spec.Sprites[frame];
                slot.Frame = frame;
            }
            catch (Exception e)
            {
                Release(index, e);
            }
        }
    }

    internal static bool UpdateSlotLook(PixelFxHandle handle, Vector3 position, bool flipX,
        int sortingLayerId, int sortingOrder, int layer, SpriteRenderer materialSource, float alpha = 1f)
    {
        if (!Matches(handle)) return false;
        ref Slot slot = ref Slots[handle.Slot];
        if (!IsLive(slot.Renderer))
        {
            Release(handle.Slot);
            return false;
        }
        try
        {
            ApplyLook(ref slot, position, flipX, sortingLayerId, sortingOrder, layer, materialSource, alpha);
            return true;
        }
        catch (Exception e)
        {
            Release(handle.Slot, e);
            return false;
        }
    }

    internal static void Cancel(PixelFxHandle handle)
    {
        if (Matches(handle)) Release(handle.Slot);
    }

    internal static void ClearChannel(PixelFxChannel channel, int? subTagFilter = null)
    {
        if (_channelActiveCounts[(int)channel] == 0) return;
        for (int i = _activeCount - 1; i >= 0; i--)
        {
            int index = _activeSlots[i];
            ref Slot slot = ref Slots[index];
            if (slot.Channel == channel && (!subTagFilter.HasValue || slot.SubTag == subTagFilter.Value))
                Release(index);
        }
    }

    internal static void ClearAll()
    {
        while (_activeCount > 0) Release(_activeSlots[_activeCount - 1]);
    }

    internal static void Shutdown()
    {
        ClearAll();
        for (int i = 0; i < Slots.Length; i++) Destroy(Slots[i].Root);
#if NETSTANDARD2_1
        Array.Clear(Slots, 0, Slots.Length);
#else
        Array.Clear(Slots);
#endif
#if NETSTANDARD2_1
        Array.Clear(_activeSlots, 0, _activeSlots.Length);
#else
        Array.Clear(_activeSlots);
#endif
#if NETSTANDARD2_1
        Array.Clear(_channelActiveCounts, 0, _channelActiveCounts.Length);
#else
        Array.Clear(_channelActiveCounts);
#endif
        _loggedRendererFailure = false;

        foreach (var entry in OptionalSpecs)
            if (entry.Value != Specs[(int)entry.Key.Fallback]) Unload(entry.Value);
        OptionalSpecs.Clear();
        foreach (StripSpec spec in Specs) Unload(spec);
    }

    internal static void ResetForTests()
    {
        Shutdown();
        _generation = 0;
    }

    private static bool Matches(PixelFxHandle handle) =>
        handle.IsValid && Slots[handle.Slot].Generation == handle.Generation;

    private static void ReleaseOldest(PixelFxChannel channel)
    {
        int oldest = -1;
        for (int i = 0; i < _activeCount; i++)
        {
            int index = _activeSlots[i];
            if (Slots[index].Channel == channel && (oldest < 0 || Slots[index].Generation < Slots[oldest].Generation))
                oldest = index;
        }
        if (oldest >= 0) Release(oldest);
    }

    private static void Release(int index, Exception fault = null)
    {
        ref Slot slot = ref Slots[index];
        _channelActiveCounts[(int)slot.Channel]--;
        int last = _activeSlots[--_activeCount];
        _activeSlots[slot.ActiveIndex] = last;
        Slots[last].ActiveIndex = slot.ActiveIndex;
        slot.Generation = 0;

        if (fault != null)
        {
            DiscardRenderer(ref slot, fault);
            return;
        }

        try
        {
            if (!IsLive(slot.Renderer)) return;
            SetEnabled(slot.Renderer, false);
            slot.Renderer.sprite = null;
            RestoreMaterial(ref slot);
        }
        catch (Exception e)
        {
            DiscardRenderer(ref slot, e);
        }
    }

    private static void EnsureRenderer(ref Slot slot)
    {
        if (IsLive(slot.Renderer)) return;
        Destroy(slot.Root);
        slot.Root = new GameObject("KEM_PixelFx");
        slot.Transform = slot.Root.transform;
        slot.Renderer = slot.Root.AddComponent<SpriteRenderer>();
        SetEnabled(slot.Renderer, false);
        slot.DefaultMaterial = slot.Renderer.sharedMaterial;
        slot.BorrowedMaterial = false;
    }

    private static void ApplyLook(ref Slot slot, Vector3 position, bool flipX, int sortingLayerId,
        int sortingOrder, int layer, SpriteRenderer materialSource, float alpha)
    {
        SpriteRenderer renderer = slot.Renderer;
        Color color = Color.white;
        color.a = float.IsFinite(alpha) ? Math.Clamp(alpha, 0f, 1f) : 1f;
#if IL2CPP && !ANDROID
        Il2CppFastRead.GameObjectSetLayer(slot.Root, layer);
        Il2CppFastRead.TransformSetPosition(slot.Transform, position);
        Il2CppFastRead.RendererSetSortingLayerID(renderer, sortingLayerId);
        Il2CppFastRead.RendererSetSortingOrder(renderer, sortingOrder);
        Il2CppFastRead.SpriteSetFlipX(renderer, flipX);
        Il2CppFastRead.SpriteSetColor(renderer, color);
#else
        slot.Root.layer = layer;
        slot.Transform.position = position;
        renderer.sortingLayerID = sortingLayerId;
        renderer.sortingOrder = sortingOrder;
        renderer.flipX = flipX;
        renderer.color = color;
#endif
        if (IsLive(materialSource))
        {
#if IL2CPP && !ANDROID
            Il2CppFastRead.CopySharedMaterialIfChanged(materialSource, renderer);
            slot.BorrowedMaterial = true;
            return;
#else
            Material material = materialSource.sharedMaterial;
            if (IsLive(material))
            {
                renderer.sharedMaterial = material;
                slot.BorrowedMaterial = true;
                return;
            }
#endif
        }
        RestoreMaterial(ref slot);
    }

    private static void RestoreMaterial(ref Slot slot)
    {
        if (!slot.BorrowedMaterial) return;
        if (IsLive(slot.DefaultMaterial)) slot.Renderer.sharedMaterial = slot.DefaultMaterial;
        slot.BorrowedMaterial = false;
    }

    private static void SetEnabled(SpriteRenderer renderer, bool enabled)
    {
#if IL2CPP && !ANDROID
        Il2CppFastRead.RendererSetEnabled(renderer, enabled);
#else
        renderer.enabled = enabled;
#endif
    }

    private static bool IsLive(UnityEngine.Object value)
    {
#if IL2CPP && !ANDROID
        return Il2CppFastRead.IsLive(value);
#else
        return value != null;
#endif
    }

    private static void DiscardRenderer(ref Slot slot, Exception fault)
    {
        Destroy(slot.Root);
        slot = default;
        if (_loggedRendererFailure) return;
        _loggedRendererFailure = true;
        LogOnce("renderer: " + fault.Message);
    }

    private static bool EnsureLoaded(StripSpec spec)
    {
        if (spec.LoadAttempted) return spec.Sprites != null;
        spec.LoadAttempted = true;
        return LoadStrip(ref spec, spec.Resource, null);
    }

    private static StripSpec ResolveStrip(PixelFxKind fallbackKind, string resourceFile)
    {
        StripSpec fallback = Specs[(int)fallbackKind];
        if (string.IsNullOrEmpty(resourceFile)) return fallback;
        var key = (fallbackKind, resourceFile);
        if (OptionalSpecs.TryGetValue(key, out StripSpec spec)) return spec;

        if (LoadStrip(ref spec, "KingdomEnhancedMod." + resourceFile, resourceFile))
            spec.LoadAttempted = true;
        else
            spec = fallback;
        OptionalSpecs.Add(key, spec);
        return spec;
    }

    private static StripSpec CreateOptionalSpec(string file, int width, int height)
    {
        if (file == "SamuraiMusketeerBlastFx.png")
        {
            if (width != 288 || height != 32) return null;
            const float hold = 1f / 12f;
            return new StripSpec(file, 48, 32, new Vector2(4f / 48f, 16f / 32f), hold,
                hold, hold, hold, hold, hold, hold);
        }
        const int frameWidth = 44, stripHeight = 36;
        if (height != stripHeight || width % frameWidth != 0) return null;
        var pivot = new Vector2(22f / frameWidth, 3f / stripHeight);
        return (width / frameWidth) switch
        {
            6 => new StripSpec(file, frameWidth, stripHeight, pivot, 0.1425f,
                0.055f, 0.055f, 0.065f, 0.07f, 0.065f, 0.07f),
            7 => new StripSpec(file, frameWidth, stripHeight, pivot, 0.1225f,
                0.045f, 0.05f, 0.055f, 0.06f, 0.055f, 0.055f, 0.06f),
            8 => new StripSpec(file, frameWidth, stripHeight, pivot, 0.1075f,
                0.04f, 0.045f, 0.045f, 0.05f, 0.05f, 0.05f, 0.05f, 0.05f),
            _ => null
        };
    }

    private static bool LoadStrip(ref StripSpec spec, string resourceName, string optionalFile)
    {
        Texture2D texture = null;
        Sprite[] sprites = null;
        try
        {
            using Stream resource = typeof(PixelFxPlayer).Assembly.GetManifestResourceStream(resourceName);
            if (resource == null)
            {
                if (optionalFile != null) return false;
                throw new InvalidDataException("missing embedded strip");
            }
            var bytes = new byte[checked((int)resource.Length)];
            for (int offset = 0; offset < bytes.Length;)
            {
                int read = resource.Read(bytes, offset, bytes.Length - offset);
                if (read == 0) throw new EndOfStreamException();
                offset += read;
            }

            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, false))
                throw new InvalidDataException("invalid PNG or unexpected strip dimensions");
            if (optionalFile != null) spec = CreateOptionalSpec(optionalFile, texture.width, texture.height);
            if (spec == null || texture.width != spec.StripWidth || texture.height != spec.StripHeight)
                throw new InvalidDataException("invalid PNG or unexpected strip dimensions");
#if ANDROID
            var pixels = AndroidTexturePixels.ReadOwnedPng(texture, spec.StripWidth, spec.StripHeight);
#else
            var pixels = texture.GetPixels32();
#endif
            if (pixels == null || pixels.Length != spec.StripWidth * spec.StripHeight)
                throw new InvalidDataException("strip pixels unavailable");
            bool visible = false;
            for (int i = 0; i < pixels.Length && !visible; i++) visible = pixels[i].a != 0;
            if (!visible) throw new InvalidDataException("fully transparent strip");

            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.anisoLevel = 0;
            texture.Apply(false, true);
#if IL2CPP
            texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
#endif
            sprites = new Sprite[spec.FrameEnds.Length];
            for (int f = 0; f < sprites.Length; f++)
            {
                sprites[f] = Sprite.Create(texture, new Rect(f * spec.FrameWidth, 0, spec.FrameWidth, spec.StripHeight),
                    spec.PivotNormalized, 32f, 0u, SpriteMeshType.FullRect);
                if (!IsLive(sprites[f])) throw new InvalidDataException("could not create strip frame");
#if IL2CPP
                sprites[f].hideFlags = HideFlags.DontUnloadUnusedAsset;
#endif
            }
            spec.Texture = texture;
            spec.Sprites = sprites;
            return true;
        }
        catch (Exception e)
        {
            if (sprites != null)
                for (int i = 0; i < sprites.Length; i++) Destroy(sprites[i]);
            Destroy(texture);
            LogOnce(resourceName + ": " + e.Message);
            return false;
        }
    }

    private static void Unload(StripSpec spec)
    {
        if (spec.Sprites != null)
            foreach (Sprite sprite in spec.Sprites) Destroy(sprite);
        Destroy(spec.Texture);
        spec.Sprites = null;
        spec.Texture = null;
        spec.LoadAttempted = false;
    }

    private static void Destroy(UnityEngine.Object value)
    {
        try { if (IsLive(value)) UnityEngine.Object.Destroy(value); }
        catch { }
    }

    private static void LogOnce(string message)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[PixelFx] " + message); }
        catch { }
    }
}
