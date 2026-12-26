using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
#if IL2CPP
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif
using UnityEngine;
using Art = KingdomEnhancedMod.ArtefactOrbitArtContract;
using Object = UnityEngine.Object;
using Policy = KingdomEnhancedMod.ArtefactOrbitPolicy;

namespace KingdomEnhancedMod;

internal sealed class ArtefactOrbitVisuals
{
    private sealed class Icon
    {
        internal Transform Root, ArtTransform, HaloTransform, RingTransform;
        internal SpriteRenderer Art, Halo, Ring;
        internal OrbitItemVisual Visual;
        internal Color Accent;
        internal Vector3 Start;
        internal float Elapsed, IconScale, HaloScale, MoteDelay;
        internal int Frame, SlotIndex;
        internal bool Incoming, Dissipating, Moving, Cooling;
    }

    private struct Mote
    {
        internal GameObject Root;
        internal Transform Transform;
        internal SpriteRenderer Renderer;
        internal Vector3 Velocity;
        internal Color Color;
        internal float Remaining, Lifetime, Scale;
    }

    private static readonly Dictionary<int, (Texture2D Texture, Sprite Sprite)> Monuments = new();
    private static Texture2D _orbTexture;
    private static readonly Sprite[] Orbs = new Sprite[Art.OrbFrames];
    private static (Texture2D Texture, Sprite Sprite) _softHalo, _readyRing, _moteStar;
    private const int GlowSize = 24, MoteSize = 5;
    private const float RingWidth = GlowSize / Art.PixelsPerUnit;
    private static AudioClip _chime;
    private static AudioSource _speaker;
    private static bool _chimeUnavailable;

    private readonly Dictionary<int, Icon> _orbit = new();
    private readonly List<Icon> _effects = new();
    private readonly List<SpriteRenderer> _hiddenHand = new();
    private readonly Mote[] _motes = new Mote[48];
    private int _moteCount;
    private Vector3 _lastPlayerPosition;
    private bool _hasPlayerPosition;
    private SpriteRenderer _reference;
    private Transform _layer;
    internal float RotationRemaining { get; private set; }

    internal static Sprite Monument(int biome)
    {
        var spec = Art.ForBiome(biome);
        int key = biome switch
        {
            CrossWorldArtefactsPolicy.GreeceBiomeIndex => CrossWorldArtefactsPolicy.GreeceBiomeIndex,
            CrossWorldArtefactsPolicy.EgyptBiomeIndex => CrossWorldArtefactsPolicy.EgyptBiomeIndex,
            _ => CrossWorldArtefactsPolicy.NorseBiomeIndex
        };
        if (Monuments.TryGetValue(key, out var cached) && cached.Sprite != null) return cached.Sprite;
        var texture = LoadTexture(spec.ResourceName, Art.MonumentWidth, Art.MonumentHeight, () => DrawMonument(key, spec));
        var sprite = MakeSprite(texture, 0, Art.MonumentWidth, Art.MonumentHeight, Art.MonumentPivot);
        Monuments[key] = (texture, sprite);
        return sprite;
    }

    internal static Sprite Orb(int frame)
    {
        if (_orbTexture == null)
        {
            _orbTexture = LoadTexture(Art.OrbsResourceName, Art.OrbSize * Art.OrbFrames, Art.OrbSize, DrawOrbs);
            for (int i = 0; i < Orbs.Length; i++)
                Orbs[i] = MakeSprite(_orbTexture, i * Art.OrbSize, Art.OrbSize, Art.OrbSize, Art.OrbPivot);
        }
        return Orbs[frame];
    }

    private static Sprite MakeSprite(Texture2D texture, int x, int width, int height, (float X, float Y) pivot)
        => Sprite.Create(texture, new Rect(x, 0, width, height), new Vector2(pivot.X, pivot.Y),
            Art.PixelsPerUnit, 0, SpriteMeshType.FullRect);

    private static Texture2D LoadTexture(string resource, int width, int height, Func<Color32[]> fallback)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = resource };
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
            if (stream != null)
            {
                using var bytes = new MemoryStream();
                stream.CopyTo(bytes);
                if (ImageConversion.LoadImage(texture, bytes.ToArray(), false) && texture.width == width && texture.height == height)
                {
#if ANDROID
                    AndroidTexturePixels.ReadOwnedPng(texture, width, height);
#endif
                    texture.Apply(false, true);
                    return texture;
                }
                throw new InvalidDataException("Invalid artefact orbit atlas: " + resource);
            }
        }
        catch (Exception error)
        {
            ArtefactOrbitPersistence.Warn(error);
            Object.Destroy(texture);
            texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = resource };
        }
        texture.SetPixels32(fallback());
        texture.Apply(false, true);
        return texture;
    }

    private static Color32[] DrawMonument(int biome, ArtefactMonumentSkinSpec spec)
    {
        const int width = Art.MonumentWidth;
        var pixels = new Color32[width * Art.MonumentHeight];
        var outline = new Color32(30, 35, 46, 255);
        var (shadow, stone, edge, trim, accent) = biome switch
        {
            CrossWorldArtefactsPolicy.GreeceBiomeIndex => (
                new Color32(82, 86, 94, 255), new Color32(142, 146, 152, 255),
                new Color32(188, 192, 196, 255), new Color32(198, 154, 74, 255), new Color32(78, 186, 204, 255)),
            CrossWorldArtefactsPolicy.EgyptBiomeIndex => (
                new Color32(118, 92, 58, 255), new Color32(174, 142, 92, 255),
                new Color32(214, 184, 126, 255), new Color32(214, 166, 62, 255), new Color32(58, 178, 192, 255)),
            _ => (
                new Color32(56, 64, 76, 255), new Color32(94, 105, 118, 255),
                new Color32(144, 158, 164, 255), new Color32(172, 134, 72, 255), new Color32(74, 174, 186, 255))
        };
        void Rect(int x, int y, int w, int h, Color32 color)
        {
            int x0 = Math.Max(0, x), y0 = Math.Max(0, y);
            int x1 = Math.Min(width, x + w), y1 = Math.Min(Art.MonumentHeight, y + h);
            for (int py = y0; py < y1; py++)
                for (int px = x0; px < x1; px++) pixels[py * width + px] = color;
        }
        int mid = width / 2;
        int mainX = mid + Mathf.RoundToInt(spec.UnlockLocalX * Art.PixelsPerUnit);
        int sideX = mid + Mathf.RoundToInt(spec.SwitchLocalX * Art.PixelsPerUnit);
        Rect(18, 0, width - 36, 9, outline);
        Rect(21, 2, width - 42, 5, stone);
        Rect(26, 8, width - 52, 7, shadow);
        Rect(mainX - 38, 14, 76, 48, outline);
        Rect(mainX - 35, 16, 70, 44, stone);
        Rect(mainX - 30, 19, 60, 38, shadow);
        Rect(mainX - 35, 17, 3, 42, edge);
        Rect(mainX - 40, 58, 80, 4, trim);
        Rect(mainX - 34, 62, 68, 3, accent);
        // Carve 5 pedestal cradles beneath each orb coordinate and draw integrated side switch plinth.
        foreach (var (ox, oy) in spec.OrbAnchors)
        {
            int cx = mid + Mathf.RoundToInt(ox * Art.PixelsPerUnit);
            int cy = Mathf.RoundToInt(oy * Art.PixelsPerUnit) - 9;
            int top = Math.Max(64, cy);
            Rect(cx - 5, 58, 10, top - 55, outline);
            Rect(cx - 3, 60, 6, top - 58, stone);
            Rect(cx - 4, top, 8, 3, trim);
        }
        Rect(sideX - 11, 9, 22, 26, outline);
        Rect(sideX - 9, 11, 18, 22, stone);
        Rect(sideX - 10, 32, 20, 3, trim);
        return pixels;
    }

    private static Color32[] DrawOrbs()
    {
        const int width = Art.OrbSize * Art.OrbFrames;
        var pixels = new Color32[width * Art.OrbSize];
        for (int f = 0; f < Art.OrbFrames; f++)
            for (int y = 1; y < 15; y++)
                for (int x = 1; x < 15; x++)
                {
                    int dx = x - 7, dy = y - 7;
                    int radius = Math.Abs(dx) + Math.Abs(dy);
                    if (radius > 7) continue;
                    Color32 color;
                    if (radius == 7) color = new Color32(49, 48, 59, 255);
                    else if (f == 0) color = radius < 5 ? new Color32(36, 41, 51, 255) : new Color32(137, 118, 84, 255);
                    else if (radius == 6) color = new Color32(180, 136, 68, 255);
                    else if (f == 1) color = dy > dx ? new Color32(103, 110, 124, 255) : new Color32(73, 75, 90, 255);
                    else if (dx < 0 && dy > 0) color = new Color32(230, 250, 220, 255);
                    else color = f == 2 ? new Color32(68, 201, 209, 255) : new Color32(104, 222, 232, 255);
                    pixels[y * width + f * Art.OrbSize + x] = color;
                }
        return pixels;
    }

    internal static SpriteRenderer AddRenderer(GameObject root, Sprite sprite, SpriteRenderer reference, int order,
        bool inheritMaterial = true)
    {
        var renderer = root.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        if (reference != null)
        {
            renderer.sortingLayerID = reference.sortingLayerID;
            renderer.sortingOrder = reference.sortingOrder + order;
            if (inheritMaterial && reference.sharedMaterial != null) renderer.sharedMaterial = reference.sharedMaterial;
        }
        return renderer;
    }

    private static Sprite EffectSprite(ref (Texture2D Texture, Sprite Sprite) asset, int size, string name,
        FilterMode filter, Func<int, int, byte> opacity)
    {
        if (asset.Sprite != null) return asset.Sprite;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { filterMode = filter, wrapMode = TextureWrapMode.Clamp, name = name };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = new Color32(255, 255, 255, opacity(x, y));
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        var sprite = MakeSprite(texture, 0, size, size, Art.OrbPivot);
        asset = (texture, sprite);
        return sprite;
    }

    private static byte HaloOpacity(int x, int y)
    {
        const float center = (GlowSize - 1) * 0.5f;
        float dx = x - center, dy = y - center;
        float strength = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy) / center);
        return (byte)(255f * strength * strength);
    }

    private static byte RingOpacity(int x, int y)
    {
        const float center = (GlowSize - 1) * 0.5f;
        float dx = x - center, dy = y - center;
        float radius = dx * dx + dy * dy;
        return radius >= 108f && radius <= 133f ? (byte)255 : (byte)0;
    }

    private static byte MoteOpacity(int x, int y)
    {
        int dx = Math.Abs(x - MoteSize / 2), dy = Math.Abs(y - MoteSize / 2);
        if (dx != 0 && dy != 0) return 0;
        return (byte)(255 - (dx + dy) * 65);
    }

    private SpriteRenderer AddIconLayer(Transform root, string name, Sprite sprite, Material material, int order)
    {
        var child = new GameObject(name);
        child.transform.SetParent(root, false);
        var renderer = AddRenderer(child, sprite, _reference, order, inheritMaterial: false);
        if (material != null) renderer.sharedMaterial = material;
        return renderer;
    }

    private void SetReference(Player player)
    {
        if (_reference != null) return;
        _reference = player.GetComponent<SpriteRenderer>();
        if (_reference == null) _reference = player.GetComponentInChildren<SpriteRenderer>();
    }

    private Icon CreateIcon(int item, Vector3 start, int index)
    {
        if (_layer == null || !CrossWorldArtefactsRuntime.TryGetOrbitItemVisual(item, out var visual))
            return null;

        CrossWorldArtefactsRuntime.TryGetOrbitGlowAssets(out var additive, out var glow);
        if (additive == null) additive = CrossWorldArtefactsRuntime.OrbitDefaultMaterial();
        if (glow == null) glow = EffectSprite(ref _softHalo, GlowSize, "KEM_OrbitHalo", FilterMode.Bilinear, HaloOpacity);
        var ringSprite = EffectSprite(ref _readyRing, GlowSize, "KEM_OrbitReadyRing", FilterMode.Point, RingOpacity);
        var root = new GameObject("KEM_OrbitArtefact_" + item).transform;
        root.SetParent(_layer, false);
        root.position = start;
        int order = 4 + index * 3;
        var art = AddIconLayer(root, "Art", visual.Frames[0], visual.Material, order);
        float iconScale = Policy.ComputeIconScale(visual.VisibleSize.x, visual.VisibleSize.y);
        art.transform.localScale = Vector3.one * iconScale;
        art.transform.localPosition = CenterArt(visual.VisibleCenter, iconScale);
        var halo = AddIconLayer(root, "Halo", glow, additive, order - 1);
        halo.transform.localPosition = new Vector3(0f, 0f, 0.004f);
        var ring = AddIconLayer(root, "ReadyRing", ringSprite, additive, order + 1);
        AndroidUnityCompat.Hide(ring);
        var glowSize = glow.bounds.size;
        var (r, g, b) = Policy.ResolveRealmAccent(item);
        return new Icon
        {
            Root = root, Art = art, Halo = halo, Ring = ring, Visual = visual,
            ArtTransform = art.transform, HaloTransform = halo.transform, RingTransform = ring.transform,
            Start = start, SlotIndex = index, IconScale = iconScale,
            Accent = new Color(r, g, b, 1f),
            HaloScale = 1f / Mathf.Max(0.01f, Mathf.Max(glowSize.x, glowSize.y))
        };
    }

    private static Vector3 CenterArt(Vector2 center, float scale) => new(-center.x * scale, -center.y * scale, 0f);

    private static void AnimateIcon(Icon icon, float time, Vector3 movement, bool cooling, float flash, float fade = 1f)
    {
        icon.Cooling = cooling;
        float phase = time * 2.7f + icon.SlotIndex * 0.9f;
        float wave = Mathf.Sin(phase);
        float tilt = wave * 5f;
        if (icon.Moving || icon.Incoming)
            tilt -= Mathf.Clamp(movement.x * 80f, -12f, 12f);
        icon.Root.localRotation = Quaternion.Euler(0f, 0f, tilt);

        var frames = icon.Visual.Frames;
        if (frames.Length > 1)
        {
            int frame = (int)(time * 7.5f + icon.SlotIndex * 0.65f) % frames.Length;
            if (frame != icon.Frame)
            {
                icon.Frame = frame;
                icon.Art.sprite = frames[frame];
                icon.ArtTransform.localPosition = CenterArt(icon.Visual.FrameCenters[frame], icon.IconScale);
            }
        }

        float pulse = (wave + 1f) * 0.5f;
        var halo = cooling ? new Color(0.55f, 0.65f, 0.80f, 0.10f) : icon.Accent;
        if (!cooling) halo.a = Mathf.Lerp(0.30f, 0.44f, pulse) + flash * 0.24f;
        halo.a *= fade;
        icon.Halo.color = halo;
        icon.HaloTransform.localScale = Vector3.one * (icon.HaloScale * (cooling ? 0.82f : Mathf.Lerp(1.05f, 1.20f, pulse)));
        icon.Art.color = cooling ? new Color(0.56f, 0.62f, 0.72f, 0.86f * fade)
            : new Color(1f + 0.28f * flash, 1f + 0.18f * flash, 1f + 0.08f * flash, fade);

        if (flash > 0f)
        {
            icon.RingTransform.localScale = Vector3.one * (Mathf.SmoothStep(0.55f, 1.45f, 1f - flash) / RingWidth);
            var color = icon.Accent;
            color.a = 0.75f * flash * flash;
            icon.Ring.color = color;
            if (AndroidUnityCompat.IsHidden(icon.Ring)) AndroidUnityCompat.Show(icon.Ring);
        }
        else if (!AndroidUnityCompat.IsHidden(icon.Ring)) AndroidUnityCompat.Hide(icon.Ring);
    }

    private void EmitTrail(Icon icon, Vector3 previous, Vector3 current, float dt, float time, bool playerMoving)
    {
        bool flying = icon.Moving || icon.Incoming;
        if (!flying && icon.Cooling)
        {
            icon.MoteDelay = 0f;
            return;
        }
        float interval = flying ? 0.020f : playerMoving ? 0.095f : 0.28f;
        // A short frame hitch can leave multiple samples on the arc. Bound catch-up to the recent segment.
        if (dt <= 0f) return;
        icon.MoteDelay = Mathf.Min(icon.MoteDelay, interval) - Mathf.Min(dt, 0.05f);
        while (icon.MoteDelay <= 0f)
        {
            float age = -icon.MoteDelay;
            var position = Vector3.Lerp(current, previous, age / dt);
            SpawnMote(icon, position, time - age, flying);
            icon.MoteDelay += interval;
        }
    }

    private void SpawnMote(Icon icon, Vector3 position, float time, bool flying)
    {
        int index = 0;
        for (; index < _moteCount; index++)
            if (_motes[index].Remaining <= 0f) break;
        if (index == _motes.Length)
        {
            index = 0;
            for (int i = 1; i < _moteCount; i++)
                if (_motes[i].Lifetime - _motes[i].Remaining > _motes[index].Lifetime - _motes[index].Remaining)
                    index = i;
        }

        ref var mote = ref _motes[index];
        if (index == _moteCount)
        {
            var sprite = EffectSprite(ref _moteStar, MoteSize, "KEM_OrbitStar", FilterMode.Point, MoteOpacity);
            mote.Root = new GameObject("KEM_OrbitMote");
            mote.Transform = mote.Root.transform;
            mote.Transform.SetParent(_layer, false);
            mote.Renderer = AddRenderer(mote.Root, sprite, _reference, 0, inheritMaterial: false);
            _moteCount++;
        }

        float drift = Mathf.Sin(time * 43f + icon.SlotIndex * 2.3f);
        mote.Velocity = new Vector3(drift * 0.18f, flying ? 0.12f : 0.24f, 0f);
        mote.Remaining = mote.Lifetime = 0.41f + drift * 0.09f;
        mote.Scale = (flying ? 0.82f : 0.56f) + drift * 0.12f;
        mote.Color = flying ? Color.Lerp(icon.Accent, Color.white, 0.32f) : icon.Accent;
        mote.Color.a = flying ? 0.90f : 0.55f;
        var material = icon.Halo.sharedMaterial;
        if (material != null) mote.Renderer.sharedMaterial = material;
        mote.Renderer.sortingLayerID = icon.Halo.sortingLayerID;
        mote.Renderer.sortingOrder = (_reference != null ? _reference.sortingOrder : 0) + 2;
        mote.Renderer.color = mote.Color;
        mote.Transform.position = position + new Vector3(drift * 0.06f, flying ? 0f : -0.10f, 0.008f);
        mote.Transform.localScale = Vector3.one * mote.Scale;
        mote.Root.SetActive(true);
    }

    private void UpdateMotes(float dt)
    {
        for (int i = 0; i < _moteCount; i++)
        {
            ref var mote = ref _motes[i];
            if (mote.Remaining <= 0f) continue;
            mote.Remaining -= dt;
            if (mote.Remaining <= 0f)
            {
                mote.Root.SetActive(false);
                continue;
            }
            float left = mote.Remaining / mote.Lifetime;
            mote.Transform.position += mote.Velocity * dt;
            mote.Transform.localScale = Vector3.one * (mote.Scale * Mathf.Lerp(0.25f, 1f, left));
            var color = mote.Color;
            color.a *= left * left;
            mote.Renderer.color = color;
        }
    }

    private static Vector3 Slot(Player player, int index, int count)
    {
        var (x, y, z) = Policy.ComputeOrbitOffset(index, count, Time.time, player.transform.localScale.x);
        return player.transform.position + new Vector3(x, y, z);
    }

    private static Vector3 Arc(Vector3 from, Vector3 to, float elapsed, float bend)
    {
        float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / Policy.RotateAnimationDuration));
        var control = (from + to) * 0.5f + Vector3.up * bend;
        return Vector3.Lerp(Vector3.Lerp(from, control, t), Vector3.Lerp(control, to, t), t);
    }

    internal void Swap(Player player, ArtefactOrbitPlayerState state, int incoming, int outgoing, int outgoingIndex,
        Vector3 handBefore, Vector3 incomingStart, ItemOfPower equipped)
    {
        SetReference(player);
        RestoreHand();
        for (int i = _effects.Count - 1; i >= 0; i--)
        {
            if (!_effects[i].Incoming) continue;
            Destroy(_effects[i]);
            _effects.RemoveAt(i);
        }
        RotationRemaining = Policy.RotateAnimationDuration;
        if (_orbit.Remove(incoming, out var existing)) incomingStart = existing.Root.position;
        else existing = CreateIcon(incoming, incomingStart, 0);
        if (existing != null && equipped != null)
        {
            existing.Start = incomingStart;
            existing.Elapsed = 0f;
            existing.Incoming = true;
            existing.Moving = false;
            existing.MoteDelay = 0f;
            _effects.Add(existing);
            foreach (var renderer in equipped.GetComponentsInChildren<SpriteRenderer>())
            {
                if (!AndroidUnityCompat.WouldRender(renderer)) continue;
                AndroidUnityCompat.Hide(renderer);
                _hiddenHand.Add(renderer);
            }
        }
        else Destroy(existing);

        if (outgoing <= 0 || outgoingIndex < 0 || outgoingIndex >= state.Orbit.Count) return;
        if (_orbit.Remove(outgoing, out var previous)) Destroy(previous);
        var icon = CreateIcon(outgoing, handBefore, outgoingIndex);
        if (icon == null) return;
        icon.Moving = true;
        _orbit.Add(outgoing, icon);
    }

    internal void Dissipate(int item)
    {
        if (!_orbit.Remove(item, out var icon)) return;
        icon.Dissipating = true;
        icon.Elapsed = 0f;
        _effects.Add(icon);
    }

    internal void Update(Transform layer, Player player, ItemOfPower equipped, ArtefactOrbitPlayerState state,
        float dt, bool ready)
    {
        _layer = layer;
        if (state.Orbit.Count > 0) SetReference(player);
        var playerPosition = player.transform.position;
        bool playerMoving = _hasPlayerPosition && (playerPosition - _lastPlayerPosition).sqrMagnitude > 0.015f * 0.015f;
        _lastPlayerPosition = playerPosition;
        _hasPlayerPosition = true;
        float time = Time.time;
        UpdateMotes(dt);
        RotationRemaining = Mathf.Max(0f, RotationRemaining - dt);
        for (int index = 0; index < state.Orbit.Count; index++)
        {
            var entry = state.Orbit[index];
            Vector3 target = Slot(player, index, state.Orbit.Count);
            if (!_orbit.TryGetValue(entry.ItemType, out var icon))
            {
                icon = CreateIcon(entry.ItemType, target, index);
                if (icon == null) continue;
                _orbit.Add(entry.ItemType, icon);
            }
            icon.Elapsed += dt;
            Vector3 previous = icon.Root.position;
            Vector3 position = icon.Moving ? Arc(icon.Start, target, icon.Elapsed, -0.8f)
                : Vector3.Lerp(previous, target, 1f - Mathf.Exp(-12f * dt));
            icon.Root.position = position;
            icon.SlotIndex = index;
            int order = (_reference != null ? _reference.sortingOrder : 0) + 4 + index * 3;
            icon.Art.sortingOrder = order;
            icon.Halo.sortingOrder = order - 1;
            icon.Ring.sortingOrder = order + 1;
            float flash = Mathf.Clamp01(entry.FlashRemaining / Policy.ReadyFlashDuration);
            AnimateIcon(icon, time, position - previous, entry.RemainingCooldown > 0f, flash);
            EmitTrail(icon, previous, position, dt, time, playerMoving);
            if (icon.Elapsed >= Policy.RotateAnimationDuration) icon.Moving = false;
        }

        bool incoming = false;
        for (int i = _effects.Count - 1; i >= 0; i--)
        {
            var icon = _effects[i];
            icon.Elapsed += dt;
            if (icon.Elapsed >= Policy.RotateAnimationDuration || icon.Incoming && equipped == null)
            {
                Destroy(icon);
                _effects.RemoveAt(i);
                continue;
            }
            if (icon.Incoming)
            {
                incoming = true;
                Vector3 previous = icon.Root.position;
                Vector3 position = Arc(icon.Start, equipped.transform.position, icon.Elapsed, 0.95f);
                icon.Root.position = position;
                AnimateIcon(icon, time, position - previous, false, 0f);
                EmitTrail(icon, previous, position, dt, time, playerMoving);
            }
            if (icon.Dissipating)
            {
                float left = 1f - icon.Elapsed / Policy.RotateAnimationDuration;
                icon.Root.localScale *= Mathf.Exp(-7f * dt);
                icon.Root.position += Vector3.up * (0.7f * dt);
                AnimateIcon(icon, time, Vector3.zero, icon.Cooling, 0f, left);
            }
        }
        if (!incoming) RestoreHand();
        if (ready) PlayChime(layer, playerPosition);
    }

    internal Vector3 OrbitPosition(Player player, int index, ArtefactOrbitPlayerState state)
        => _orbit.TryGetValue(state.Orbit[index].ItemType, out var icon)
            ? icon.Root.position : Slot(player, index, state.Orbit.Count);

    private void RestoreHand()
    {
        foreach (var renderer in _hiddenHand)
            if (renderer != null && AndroidUnityCompat.IsHidden(renderer)) AndroidUnityCompat.Show(renderer);
        _hiddenHand.Clear();
    }

    private static void Destroy(Icon icon)
    {
        if (icon?.Root != null) Object.Destroy(icon.Root.gameObject);
    }

    internal void Clear()
    {
        RestoreHand();
        foreach (var icon in _orbit.Values) Destroy(icon);
        foreach (var icon in _effects) Destroy(icon);
        _orbit.Clear();
        _effects.Clear();
        for (int i = 0; i < _moteCount; i++)
            if (_motes[i].Root != null) Object.Destroy(_motes[i].Root);
        Array.Clear(_motes, 0, _moteCount);
        _moteCount = 0;
        _hasPlayerPosition = false;
        _reference = null;
        _layer = null;
        RotationRemaining = 0f;
    }

    internal static void PlayChime(Transform layer, Vector3 position)
    {
        float volume = Managers.Inst?.audioManager?.soundVolume ?? 1f;
        if (volume <= 0f || layer == null) return;
        if (!_chimeUnavailable)
        {
            try
            {
                if (_chime == null)
                {
                    const int rate = 22050, length = rate / 3;
#if IL2CPP
                    var samples = new Il2CppStructArray<float>(length);
#else
                    var samples = new float[length];
#endif
                    for (int i = 0; i < length; i++)
                    {
                        float t = (float)i / rate;
                        float envelope = MathF.Min(1f, t * 240f) * MathF.Exp(-12f * t) * (1f - (float)i / length);
                        samples[i] = envelope * (0.64f * MathF.Sin(2f * MathF.PI * 988f * t)
                            + 0.26f * MathF.Sin(2f * MathF.PI * 1480f * t));
                    }
                    _chime = AudioClip.Create("KEM_ArtefactReady", length, 1, rate, false);
                    if (_chime == null || !_chime.SetData(samples, 0))
                        throw new InvalidOperationException("Could not create the artefact chime.");
                }
                if (_speaker != null && !_speaker.transform.IsChildOf(layer))
                {
                    Object.Destroy(_speaker.gameObject);
                    _speaker = null;
                }
                if (_speaker == null)
                {
                    var root = new GameObject("KEM_ArtefactChime");
                    root.transform.SetParent(layer, false);
                    _speaker = root.AddComponent<AudioSource>();
                    _speaker.playOnAwake = false;
                    _speaker.spatialBlend = 0.55f;
                }
                _speaker.transform.position = position;
                _speaker.PlayOneShot(_chime, 0.26f * volume);
                return;
            }
            catch (Exception) { _chimeUnavailable = true; }
        }
        CrossWorldArtefactsRuntime.PlayCachedItemSwitchSound(position);
    }

    internal static void Release()
    {
        if (_speaker != null) Object.Destroy(_speaker.gameObject);
        if (_chime != null) Object.Destroy(_chime);
        foreach (var pair in Monuments.Values)
        {
            if (pair.Sprite != null) Object.Destroy(pair.Sprite);
            if (pair.Texture != null) Object.Destroy(pair.Texture);
        }
        Monuments.Clear();
        foreach (var orb in Orbs)
            if (orb != null) Object.Destroy(orb);
        if (_orbTexture != null) Object.Destroy(_orbTexture);
        ReleaseEffectSprite(ref _softHalo);
        ReleaseEffectSprite(ref _readyRing);
        ReleaseEffectSprite(ref _moteStar);
        Array.Clear(Orbs, 0, Orbs.Length);
        _speaker = null;
        _chime = null;
        _orbTexture = null;
        _chimeUnavailable = false;
    }

    private static void ReleaseEffectSprite(ref (Texture2D Texture, Sprite Sprite) asset)
    {
        if (asset.Sprite != null) Object.Destroy(asset.Sprite);
        if (asset.Texture != null) Object.Destroy(asset.Texture);
        asset = default;
    }
}
