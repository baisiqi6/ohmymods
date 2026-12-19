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
        internal SpriteRenderer Renderer;
        internal Vector3 Start;
        internal float Elapsed;
        internal bool Incoming, Dissipating, Moving;
    }

    private static readonly Dictionary<int, (Texture2D Texture, Sprite Sprite)> Monuments = new();
    private static Texture2D _orbTexture, _pedestalTexture;
    private static Sprite _pedestal;
    private static readonly Sprite[] Orbs = new Sprite[Art.OrbFrames];
    private static AudioClip _chime;
    private static AudioSource _speaker;
    private static bool _chimeUnavailable;

    private readonly Dictionary<int, Icon> _orbit = new();
    private readonly List<Icon> _effects = new();
    private readonly List<SpriteRenderer> _hiddenHand = new();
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

    internal static Sprite SidePedestal()
    {
        if (_pedestal != null) return _pedestal;
        const int size = 12;
        var pixels = new Color32[size * size];
        var rim = new Color32(49, 48, 59, 255);
        var gem = new Color32(94, 214, 224, 255);
        var shine = new Color32(236, 250, 232, 255);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int r = Math.Abs(x - 5) + Math.Abs(y - 5);
                if (r > 5) continue;
                pixels[y * size + x] = r == 5 ? rim : (x < 5 && y > 5) ? shine : gem;
            }
        _pedestalTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        _pedestalTexture.SetPixels32(pixels);
        _pedestalTexture.Apply(false, false);
        return _pedestal = MakeSprite(_pedestalTexture, 0, size, size, Art.OrbPivot);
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
        texture.Apply(false, false);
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

    internal static SpriteRenderer AddRenderer(GameObject root, Sprite sprite, SpriteRenderer reference, int order)
    {
        var renderer = root.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        if (reference != null)
        {
            renderer.sortingLayerID = reference.sortingLayerID;
            renderer.sortingOrder = reference.sortingOrder + order;
            if (reference.sharedMaterial != null) renderer.sharedMaterial = reference.sharedMaterial;
        }
        return renderer;
    }

    private Icon CreateIcon(int item, Vector3 start)
    {
        if (_layer == null || !CrossWorldArtefactsRuntime.TryGetCachedItemVisual(item, out var sprite, out var material))
            return null;
        var root = new GameObject("KEM_OrbitArtefact_" + item);
        root.transform.SetParent(_layer, false);
        root.transform.position = start;
        var renderer = AddRenderer(root, sprite, _reference, 4);
        if (material != null) renderer.sharedMaterial = material;
        float size = Math.Max(sprite.bounds.size.x, sprite.bounds.size.y);
        if (size > 0f) root.transform.localScale = Vector3.one * (0.5f / size);
        return new Icon { Renderer = renderer, Start = start };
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
        RestoreHand();
        for (int i = _effects.Count - 1; i >= 0; i--)
        {
            if (!_effects[i].Incoming) continue;
            Destroy(_effects[i]);
            _effects.RemoveAt(i);
        }
        RotationRemaining = Policy.RotateAnimationDuration;
        if (_orbit.Remove(incoming, out var existing)) incomingStart = existing.Renderer.transform.position;
        else existing = CreateIcon(incoming, incomingStart);
        if (existing != null && equipped != null)
        {
            existing.Start = incomingStart;
            existing.Elapsed = 0f;
            existing.Incoming = true;
            existing.Renderer.color = Color.white;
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
        var icon = CreateIcon(outgoing, handBefore);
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
        if (_reference == null && state.Orbit.Count > 0) _reference = player.GetComponentInChildren<SpriteRenderer>();
        RotationRemaining = Mathf.Max(0f, RotationRemaining - dt);
        for (int index = 0; index < state.Orbit.Count; index++)
        {
            var entry = state.Orbit[index];
            Vector3 target = Slot(player, index, state.Orbit.Count);
            if (!_orbit.TryGetValue(entry.ItemType, out var icon))
            {
                icon = CreateIcon(entry.ItemType, target);
                if (icon == null) continue;
                _orbit.Add(entry.ItemType, icon);
            }
            icon.Elapsed += dt;
            var t = icon.Renderer.transform;
            t.position = icon.Moving ? Arc(icon.Start, target, icon.Elapsed, -0.8f)
                : Vector3.Lerp(t.position, target, 1f - Mathf.Exp(-12f * dt));
            if (icon.Elapsed >= Policy.RotateAnimationDuration) icon.Moving = false;
            icon.Renderer.sortingOrder = (_reference != null ? _reference.sortingOrder : 0) + 4 + index;
            float flash = Mathf.Clamp01(entry.FlashRemaining / Policy.ReadyFlashDuration);
            icon.Renderer.color = entry.RemainingCooldown > 0f
                ? new Color(0.53f, 0.59f, 0.68f, 0.82f)
                : new Color(1f + 0.8f * flash, 1f + 0.8f * flash, 1f + 0.8f * flash, 1f);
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
                icon.Renderer.transform.position = Arc(icon.Start, equipped.transform.position, icon.Elapsed, 0.95f);
            }
            if (icon.Dissipating)
            {
                float left = 1f - icon.Elapsed / Policy.RotateAnimationDuration;
                var color = icon.Renderer.color;
                color.a = left;
                icon.Renderer.color = color;
                icon.Renderer.transform.localScale *= Mathf.Exp(-7f * dt);
                icon.Renderer.transform.position += Vector3.up * (0.7f * dt);
            }
        }
        if (!incoming) RestoreHand();
        if (ready) PlayChime(layer, player.transform.position);
    }

    internal Vector3 OrbitPosition(Player player, int index, ArtefactOrbitPlayerState state)
        => _orbit.TryGetValue(state.Orbit[index].ItemType, out var icon)
            ? icon.Renderer.transform.position : Slot(player, index, state.Orbit.Count);

    private void RestoreHand()
    {
        foreach (var renderer in _hiddenHand)
            if (renderer != null && AndroidUnityCompat.IsHidden(renderer)) AndroidUnityCompat.Show(renderer);
        _hiddenHand.Clear();
    }

    private static void Destroy(Icon icon)
    {
        if (icon?.Renderer != null) Object.Destroy(icon.Renderer.gameObject);
    }

    internal void Clear()
    {
        RestoreHand();
        foreach (var icon in _orbit.Values) Destroy(icon);
        foreach (var icon in _effects) Destroy(icon);
        _orbit.Clear();
        _effects.Clear();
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
        if (_pedestal != null) Object.Destroy(_pedestal);
        if (_pedestalTexture != null) Object.Destroy(_pedestalTexture);
        foreach (var orb in Orbs)
            if (orb != null) Object.Destroy(orb);
        if (_orbTexture != null) Object.Destroy(_orbTexture);
        Array.Clear(Orbs, 0, Orbs.Length);
        _speaker = null;
        _chime = null;
        _pedestal = null;
        _orbTexture = _pedestalTexture = null;
        _chimeUnavailable = false;
    }
}
