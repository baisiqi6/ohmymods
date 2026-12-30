using System;
#if !PALACE_LANTERNS_CORE_ONLY
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class PalaceNightLanterns
{
    // X is relative to the central gate, Y is above the calibrated street plane.
    internal static readonly (float X, float Height)[] Landmarks =
    {
        // Central palace gate (side turrets + central gate eaves).
        (-4.85f, 2.35f), (-1.85f, 2.55f), (1.85f, 2.55f), (4.85f, 2.35f),
        // West/east moon gates and wings.
        (-15.5f, 1.75f), (-8.1f, 1.50f), (9.0f, 1.50f), (14.2f, 1.50f),
        // Pear garden theatre (wings + central stage beam).
        (27.5f, 2.05f), (32.3f, 2.75f), (37.1f, 2.05f),
        // Lotus water gallery and pavilion.
        (40.0f, 1.65f), (55.8f, 2.10f),
        // Rainbow bridge and both water markets.
        (65.8f, 2.10f), (70.3f, 1.55f), (77.2f, 1.55f), (82.5f, 1.85f),
        // Well quarter shops and residential gate.
        (100.25f, 2.30f), (104.7f, 1.75f), (112.1f, 1.75f), (121.9f, 1.35f),
        // Reading hall, academy and Tang tower.
        (151.3f, 2.20f), (173.0f, 1.85f), (176.1f, 1.85f), (185.15f, 3.20f),
        // West ferry, merchant row, cargo yard, food street, inn and imperial avenue.
        (-190.3f, 1.85f), (-178.6f, 2.45f), (-146.8f, 2.75f), (-134.0f, 1.65f),
        (-106.7f, 2.55f), (-98.6f, 1.60f), (-79.4f, 2.60f), (-52.5f, 2.50f),
    };

    internal static float ComputeNightIntensity(float currentTime)
    {
        if (!float.IsFinite(currentTime)) return 0f;
        currentTime %= 24f;
        if (currentTime < 0f) currentTime += 24f;
        if (currentTime <= 4.5f || currentTime >= 19.5f) return 1f;
        if (currentTime < 6.5f) return (6.5f - currentTime) / 2f;
        if (currentTime <= 17.5f) return 0f;
        return (currentTime - 17.5f) / 2f;
    }

    internal static float ComputeFlicker(double elapsedSeconds, float phase)
        => 0.90f + 0.10f * (0.5f + 0.5f * MathF.Sin((float)elapsedSeconds * 2.1f + phase));
}

#if !PALACE_LANTERNS_CORE_ONLY
internal sealed class PalaceNightLanternOwner
{
    private GameObject _root, _pending;
    private Texture2D _coreTexture, _haloTexture;
    private Sprite _coreSprite, _haloSprite;
    private readonly SpriteRenderer[] _cores = new SpriteRenderer[PalaceNightLanterns.Landmarks.Length];
    private SpriteRenderer[] _halos;
    private bool _active;

    internal static PalaceNightLanternOwner TryCreate(CourtBinding binding, float unitZ,
        double anchorWorldX, double groundWorldY)
    {
        PalaceNightLanternOwner owner = null;
        try
        {
            Material emissive = null, additive = null;
            var materials = Resources.FindObjectsOfTypeAll<Material>();
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null) continue;
                if (material.name == "Pow-Emissive") emissive = material;
                else if (material.name == "Pow-Emissive-Additive") additive = material;
                if (emissive != null && additive != null) break;
            }
            if (emissive == null) return null;

            owner = new PalaceNightLanternOwner();
            owner.Build(binding, unitZ + 0.015f, (float)anchorWorldX, (float)groundWorldY, emissive, additive);
            return owner;
        }
        catch (Exception)
        {
            owner?.TryClear();
            return null;
        }
    }

    private void Build(CourtBinding binding, float z, float anchorX, float groundY,
        Material emissive, Material additive)
    {
        SpriteRenderer reference = binding.Reference;
        _root = new GameObject("palace-night-lanterns");
        _root.SetActive(false);
        _root.layer = reference.gameObject.layer;
        _root.transform.SetParent(binding.Parent, false);
        _root.transform.position = new Vector3(anchorX, groundY, z);
        _root.transform.localScale = Vector3.one;

        _coreTexture = new Texture2D(8, 10, TextureFormat.RGBA32, false);
        _coreSprite = CreateSprite(_coreTexture, DrawCore(), "palace-lantern-core");
        if (additive != null)
        {
            _haloTexture = new Texture2D(48, 48, TextureFormat.RGBA32, false);
            _haloSprite = CreateSprite(_haloTexture, DrawHalo(), "palace-lantern-halo");
            _halos = new SpriteRenderer[_cores.Length];
        }
        for (int i = 0; i < _cores.Length; i++)
        {
            var landmark = PalaceNightLanterns.Landmarks[i];
            var position = new Vector3(anchorX + landmark.X, groundY + landmark.Height, z);
            if (_halos != null)
                _halos[i] = AddRenderer(reference, position, _haloSprite, additive, "halo-" + i);
            _cores[i] = AddRenderer(reference, position, _coreSprite, emissive, "lantern-" + i);
        }
    }

    private SpriteRenderer AddRenderer(SpriteRenderer reference, Vector3 position,
        Sprite sprite, Material material, string name)
    {
        _pending = new GameObject(name);
        _pending.transform.SetParent(_root.transform, false);
        GameObject go = _pending;
        _pending = null;
        go.layer = reference.gameObject.layer;
        go.transform.position = position;
        var renderer = go.AddComponent<SpriteRenderer>();
        renderer.sortingLayerID = reference.sortingLayerID;
        renderer.sortingOrder = reference.sortingOrder;
        renderer.sharedMaterial = material;
        renderer.sprite = sprite;
        return renderer;
    }

    private static Sprite CreateSprite(Texture2D texture, Color32[] pixels, string name)
    {
        texture.name = name;
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.anisoLevel = 0;
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f), 32f, 0u, SpriteMeshType.FullRect);
        if (sprite == null) throw new InvalidOperationException("lantern sprite unavailable");
        return sprite;
    }

    private static Color32[] DrawCore()
    {
        // Gold cap and tassel, vermilion silhouette and a warm paper centre.
        string[] rows =
        {
            "...gg...",
            "..gggg..",
            ".rrrrrr.",
            "rryyyyrr",
            "ryyyyyyr",
            "ryyyyyyr",
            "rryyyyrr",
            ".rrrrrr.",
            "..gggg..",
            "...gg...",
        };
        var pixels = new Color32[8 * 10];
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < 8; x++)
                pixels[(9 - y) * 8 + x] = rows[y][x] switch
                {
                    'g' => new Color32(223, 150, 61, 255),
                    'r' => new Color32(180, 43, 28, 255),
                    'y' => new Color32(255, 192, 83, 255),
                    _ => default,
                };
        return pixels;
    }

    private static Color32[] DrawHalo()
    {
        var pixels = new Color32[48 * 48];
        for (int y = 0; y < 48; y++)
            for (int x = 0; x < 48; x++)
            {
                // Four-pixel coarse steps and a soft additive falloff.
                int dx = (x / 4) * 2 - 11;
                int dy = (y / 4) * 2 - 11;
                int radiusSquared = dx * dx + dy * dy;
                byte alpha = radiusSquared <= 9 ? (byte)80 : radiusSquared <= 25 ? (byte)54
                    : radiusSquared <= 64 ? (byte)28 : radiusSquared <= 121 ? (byte)10 : (byte)0;
                if (alpha > 0) pixels[y * 48 + x] = new Color32(255, 168, 52, alpha);
            }
        return pixels;
    }

    internal void Tick(double elapsedSeconds, float currentTime)
    {
        if (_root == null) return;
        float intensity = PalaceNightLanterns.ComputeNightIntensity(currentTime);
        if (intensity <= 0.001f)
        {
            if (_active) { _root.SetActive(false); _active = false; }
            return;
        }
        if (!_active) { _root.SetActive(true); _active = true; }
        for (int i = 0; i < _cores.Length; i++)
        {
            bool unlocked = PalaceCloudExpansionRuntime.IsRelativeXUnlockedForCurrentCampaign(PalaceNightLanterns.Landmarks[i].X);
            _cores[i].enabled = unlocked;
            if (_halos != null) _halos[i].enabled = unlocked;
            if (!unlocked) continue;
            float brightness = intensity * PalaceNightLanterns.ComputeFlicker(elapsedSeconds, i * 1.71f);
            _cores[i].color = new Color(1f, 0.92f, 0.82f, brightness);
            if (_halos != null) _halos[i].color = new Color(1f, 1f, 1f, brightness);
        }
    }

    internal bool TryClear()
    {
        bool cleared = true;
        try { if (_root != null && (bool)_root && _active) _root.SetActive(false); }
        catch (Exception) { cleared = false; }
        cleared &= DestroyOwned(ref _pending);
        cleared &= DestroyOwned(ref _root);
        cleared &= DestroyOwned(ref _coreSprite);
        cleared &= DestroyOwned(ref _haloSprite);
        cleared &= DestroyOwned(ref _coreTexture);
        cleared &= DestroyOwned(ref _haloTexture);
        _active = false;
        return cleared;
    }

    private static bool DestroyOwned<T>(ref T value) where T : UnityEngine.Object
    {
        try
        {
            if (value != null && (bool)value) UnityEngine.Object.Destroy(value);
            value = null;
            return true;
        }
        catch (Exception) { return false; }
    }
}
#endif
