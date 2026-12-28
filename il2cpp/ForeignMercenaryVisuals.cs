using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class ForeignMercenaryVisuals
{
    private static readonly Sprite[][] Frames = new Sprite[ForeignMercenaryCatalog.Count][];
    private static readonly Texture2D[] Atlases = new Texture2D[ForeignMercenaryCatalog.Count];
    private static readonly string[] Names = { "M1_SultanCannoneer", "M3_HeavyCrossbow", "M4_EasternGeneral",
        "M5_LineMusketeer", "M10_SengokuSamurai" };
    private static SpriteRenderer _reference;
    private static Material _material;
    private static Texture2D _pixelTexture;
    private static Sprite _pixel;
    private static readonly List<(GameObject Root, float End)> Effects = new();
    internal static Func<ForeignMercenaryKind, float> ScaleMultiplierProvider;
    internal static bool Ready => _material != null;
    internal static float Z { get; private set; }
    private static int _layer, _sortingLayer, _order;

    internal static bool Prepare()
    {
        if (Ready) return true;
        foreach (var archer in Object.FindObjectsOfType<Archer>())
            if (archer != null && FindReference(archer.gameObject)) return true;
        foreach (var knight in Object.FindObjectsOfType<Knight>())
            if (knight != null && FindReference(knight.gameObject)) return true;
        var castle = Managers.Inst?.kingdom?.castle;
        return castle != null && FindReference(castle.gameObject);
    }

    private static bool FindReference(GameObject root)
    {
        foreach (var sr in root.GetComponentsInChildren<SpriteRenderer>(false))
        {
            if (sr == null || !sr.enabled || sr.sprite == null || sr.sharedMaterial == null
                || !sr.sharedMaterial.name.StartsWith("Pow-Diffuse", StringComparison.Ordinal)) continue;
            _reference = sr;
            _material = new Material(sr.sharedMaterial) { name = "KEM Mercenary Pow-Diffuse" };
            if (_material.HasProperty("_Overlay")) _material.SetColor("_Overlay", Color.clear);
            if (_material.HasProperty("_Flash")) _material.SetFloat("_Flash", 0f);
            _layer = sr.gameObject.layer; _sortingLayer = sr.sortingLayerID; _order = sr.sortingOrder;
            Z = sr.transform.position.z;
            return true;
        }
        return false;
    }

    private static Sprite[] Load(ForeignMercenaryKind kind)
    {
        int index = (int)kind;
        if (Frames[index] != null) return Frames[index];
        using var stream = typeof(ForeignMercenaryVisuals).Assembly.GetManifestResourceStream(
            "KingdomEnhancedMod.Merc" + Names[index] + "Atlas.png");
        if (stream == null) throw new InvalidDataException(Names[index]);
        using var data = new MemoryStream();
        stream.CopyTo(data);
        var tex = new Texture2D(ForeignMercenaryPolicy.AtlasWidth, ForeignMercenaryPolicy.AtlasHeight,
            TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        if (!ImageConversion.LoadImage(tex, data.ToArray(), true) || tex.width != ForeignMercenaryPolicy.AtlasWidth
            || tex.height != ForeignMercenaryPolicy.AtlasHeight)
        {
            Object.Destroy(tex);
            throw new InvalidDataException(Names[index]);
        }
        var frames = new Sprite[ForeignMercenaryPolicy.FrameCount];
        for (int i = 0; i < frames.Length; i++)
        {
            var (x,y) = ForeignMercenaryPolicy.FrameOrigin(i);
            frames[i] = Sprite.Create(tex, new Rect(x,y,ForeignMercenaryPolicy.FrameWidth,ForeignMercenaryPolicy.FrameHeight), new Vector2(0.5f,0f), ForeignMercenaryPolicy.Ppu);
        }
        Atlases[index] = tex;
        return Frames[index] = frames;
    }

    internal static SpriteRenderer Create(ForeignMercenaryKind kind, Transform parent, float x, float y)
    {
        var sprite = Load(kind)[0];
        var go = new GameObject("KEM_ForeignMercenary_" + kind);
        go.transform.SetParent(parent, false);
        go.transform.position = new Vector3(x, y, Z);
        var renderer = go.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        float scale = ScaleMultiplierProvider?.Invoke(kind) ?? 1f;
        renderer.transform.localScale = new Vector3(scale, scale, 1f);
        Configure(renderer, _order);
        return renderer;
    }
    private static void Configure(SpriteRenderer sr, int order)
    {
        sr.gameObject.layer = _layer;
        sr.sharedMaterial = _material;
        sr.sortingLayerID = _sortingLayer;
        sr.sortingOrder = order;
    }
    internal static void Pose(SpriteRenderer sr, ForeignMercenaryKind kind, int frame, bool left, float x, float y, bool warcry)
    {
        sr.sprite = Frames[(int)kind][frame];
        sr.flipX = left;
        float scale = ScaleMultiplierProvider?.Invoke(kind) ?? 1f;
        sr.transform.localScale = new Vector3(scale, scale, 1f);
        sr.transform.position = new Vector3(x, y, Z);
        // The cloned world shader receives the same global day/night lighting as its donor.
        var tint = _reference != null ? _reference.color : Color.white;
        if (warcry) tint = new Color(tint.r,tint.g*0.94f,tint.b*0.78f,tint.a);
        sr.color = tint;
    }
    internal static void Destroy(SpriteRenderer sr)
    {
        if (sr == null) return;
        sr.gameObject.SetActive(false);
        Object.Destroy(sr.gameObject);
    }
    private static Sprite Pixel()
    {
        if (_pixel != null) return _pixel;
        _pixelTexture = new Texture2D(1,1,TextureFormat.RGBA32,false) { filterMode = FilterMode.Point };
        _pixelTexture.SetPixel(0,0,Color.white); _pixelTexture.Apply();
        return _pixel = Sprite.Create(_pixelTexture, new Rect(0,0,1,1), new Vector2(0.5f,0.5f), 1f);
    }
    internal static void Play(ForeignMercenarySync.Fx fx, Transform parent, float now)
    {
        if (!Ready || parent == null) return;
        Color color = fx.Kind switch
        {
            MercFx.Cannon => new Color(1f,0.48f,0.14f),
            MercFx.Musket => new Color(0.78f,0.76f,0.68f),
            MercFx.Hit or MercFx.Death => new Color(0.65f,0.34f,0.23f),
            MercFx.Recruit => new Color(1f, 0.92f, 0.55f),
            _ => new Color(1f,0.86f,0.43f)
        };
        var root = new GameObject("KEM_MercFx_" + fx.Kind);
        root.transform.SetParent(parent,false);
        Effects.Add((root, now + (fx.Kind == MercFx.Warcry ? 0.8f : fx.Kind == MercFx.Recruit ? 0.55f : 0.35f)));
        bool ray = fx.Kind is MercFx.Bolt or MercFx.Musket;
        bool ring = fx.Kind is MercFx.Warcry or MercFx.Parry;
        float radius = fx.Kind == MercFx.Warcry ? 6f : fx.Kind == MercFx.Cannon ? 1.3f
            : fx.Kind == MercFx.Recruit ? 0.95f : 0.65f;
        int count = ray ? 18 : 16;
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)(count - 1);
            float angle = i * Mathf.PI * 2f / count;
            float x = ray ? Mathf.Lerp(fx.X,fx.TargetX,t) : fx.TargetX + Mathf.Cos(angle)*radius*(ring ? 1f : 0.4f + t*0.6f);
            float y = ray ? Mathf.Lerp(fx.Y,fx.TargetY,t) + 0.55f : fx.TargetY + 0.45f + Mathf.Sin(angle)*radius*(ring ? 0.17f : 0.5f);
            var go = new GameObject("Pixel");
            go.transform.SetParent(root.transform,false);
            go.transform.position = new Vector3(x,y,Z);
            go.transform.localScale = Vector3.one * (ray ? 0.075f : 0.11f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = Pixel();
            sr.color = fx.Kind switch
            {
                MercFx.Parry or MercFx.Recruit when i % 2 == 0 => Color.white,
                MercFx.Cannon when i % 3 == 0 => new Color(0.38f,0.35f,0.32f),
                MercFx.Bolt when i % 2 == 0 => Color.white,
                _ => color
            };
            Configure(sr,_order+1);
        }
        if (fx.Kind == MercFx.Recruit)
        {
            try { ArtefactOrbitVisuals.PlayChime(parent, new Vector3(fx.TargetX, fx.TargetY, Z)); }
            catch (Exception error) { PatchRoles_ForeignMercenaries.Warn(error); }
        }
    }
    internal static void Tick(float now)
    {
        for (int i = Effects.Count - 1; i >= 0; i--)
        {
            if (now < Effects[i].End) continue;
            Object.Destroy(Effects[i].Root);
            Effects.RemoveAt(i);
        }
    }
    internal static void ClearAll()
    {
        foreach (var effect in Effects) if (effect.Root != null) Object.Destroy(effect.Root);
        Effects.Clear();
        if (_material != null) Object.Destroy(_material);
        _material = null; _reference = null;
        for (int i = 0; i < Frames.Length; i++)
        {
            if (Frames[i] != null) foreach (var sprite in Frames[i]) if (sprite != null) Object.Destroy(sprite);
            if (Atlases[i] != null) Object.Destroy(Atlases[i]);
            Frames[i] = null; Atlases[i] = null;
        }
        if (_pixel != null) Object.Destroy(_pixel);
        if (_pixelTexture != null) Object.Destroy(_pixelTexture);
        _pixel = null; _pixelTexture = null;
    }
}
