using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class MetroOutpostVisuals
{
    internal static Func<float> TrooperScaleProvider, EngineerScaleProvider;
    internal const int Building = 0, Mound = 1, Dust = 2, Wire = 3, Bottle = 4, Weld = 5, Supply = 6, Trooper = 7, Engineer = 8;
    private readonly record struct Layout(string Name, int W, int H, int Columns, int Rows, float PivotX, float PivotY);
    private static readonly Layout[] Layouts =
    {
        new("MetroOutpostBuildingsAtlas",180,72,3,2,.5f,0),
        new("MetroOutpostBreachFg",196,26,1,1,.5f,0),
        new("MetroOutpostBreachDustAtlas",48,32,4,1,.5f,0),
        new("MetroBarbedWireAtlas",36,18,3,1,.5f,0),
        new("MetroMolotovProjAtlas",16,16,4,1,.5f,.5f),
        new("MetroWeldingArcAtlas",16,16,4,1,.5f,.5f),
        new("MetroResupplyIconAtlas",16,16,2,1,.5f,.5f),
        new("MetroAssaultTrooperAtlas",52,52,8,6,.2596f,.2308f),
        new("MetroFieldEngineerAtlas",52,52,8,6,.2981f,.2308f)
    };
    private static readonly Texture2D[] Textures = new Texture2D[Layouts.Length];
    private static readonly Sprite[][] Sprites = new Sprite[Layouts.Length][];
    private static readonly Dictionary<(int, int), Sprite> Crops = new();
    private static Material _material;
    private static Sprite _pixel;
    private static Texture2D _pixelTexture;
    private static int _layer;
    private static float _buildingZ, _actorZ;
    internal static float Ground { get; private set; }
    internal static bool Ready => _material != null;
    private sealed class Effect
    {
        internal SpriteRenderer View;
        internal MetroFx Kind;
        internal float Start, X, TargetX;
    }
    private static readonly List<Effect> Effects = new();

    private static bool ReferenceOk(SpriteRenderer r) => r != null && r.enabled && r.sprite != null && r.sharedMaterial != null
        && r.sharedMaterial.name.StartsWith("Pow-Diffuse", StringComparison.Ordinal);
    private static SpriteRenderer Find(Component component)
    {
        if (component != null)
            foreach (var r in component.GetComponentsInChildren<SpriteRenderer>(false))
                if (ReferenceOk(r)) return r;
        return null;
    }
    internal static bool Prepare(Transform layer, Kingdom kingdom, float ground)
    {
        Ground = ground;
        if (Ready) return true;
        var reference = ZhugeVisuals.FindShopReferenceRenderer(layer);
        if (!ReferenceOk(reference)) reference = Find(kingdom.castle);
        if (!ReferenceOk(reference))
            foreach (var p in layer.GetComponentsInChildren<PayableTeleporter>(false))
            { reference = Find(p); if (ReferenceOk(reference)) break; }
        if (!ReferenceOk(reference)) reference = ZhugeVisuals.FindReferenceRenderer(layer);
        if (!ReferenceOk(reference)) return false;
        _material = new Material(reference.sharedMaterial) { name = "KEM Metro Pow-Diffuse" };
        if (_material.HasProperty("_Overlay")) _material.SetColor("_Overlay", Color.clear);
        if (_material.HasProperty("_Flash")) _material.SetFloat("_Flash", 0);
        _layer = reference.gameObject.layer;
        _buildingZ = reference.transform.position.z + .02f;
        _actorZ = reference.transform.position.z - .02f;
        // Use the actual character plane where available, keeping foreground behind the ruler.
        var player = kingdom.playerOne;
        if (player != null)
        {
            var playerZ = player.transform.position.z;
            _buildingZ = Math.Max(_buildingZ, playerZ + .04f);
            _actorZ = playerZ + .01f;
        }
        for (int i = 0; i < Layouts.Length; i++) Load(i);
        return true;
    }
    private static void Load(int index)
    {
        if (Sprites[index] != null) return;
        var l = Layouts[index];
        using var stream = typeof(MetroOutpostVisuals).Assembly.GetManifestResourceStream("KingdomEnhancedMod." + l.Name + ".png");
        if (stream == null) throw new InvalidDataException(l.Name);
        using var data = new MemoryStream(); stream.CopyTo(data);
        var texture = new Texture2D(l.W * l.Columns, l.H * l.Rows, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        if (!ImageConversion.LoadImage(texture, data.ToArray(), true) || texture.width != l.W * l.Columns || texture.height != l.H * l.Rows)
        { Object.Destroy(texture); throw new InvalidDataException(l.Name); }
        var frames = new Sprite[l.Columns * l.Rows];
        for (int i = 0; i < frames.Length; i++)
            frames[i] = Sprite.Create(texture, new Rect(i % l.Columns * l.W, (l.Rows - 1 - i / l.Columns) * l.H, l.W, l.H), new Vector2(l.PivotX, l.PivotY), MetroOutpostPolicy.Ppu);
        Textures[index] = texture; Sprites[index] = frames;
    }
    internal static SpriteRenderer Create(Transform parent, string name, int atlas, int frame, float x, float y, bool background = false)
    {
        var go = new GameObject("KEM_Metro_" + name); go.layer = _layer; go.transform.SetParent(parent, false);
        go.transform.position = new Vector3(x, y, background ? _buildingZ : _actorZ);
        var r = go.AddComponent<SpriteRenderer>(); r.sharedMaterial = _material; r.sortingLayerID = 0; r.sortingOrder = 0;
        r.sprite = Sprites[atlas][frame]; return r;
    }
    internal static void Frame(SpriteRenderer r, int atlas, int frame) => r.sprite = Sprites[atlas][frame];
    internal static void Breach(SpriteRenderer building, SpriteRenderer mound, int variant, float elapsed)
    {
        building.enabled = elapsed >= .7f;
        if (elapsed >= 2.3f) building.sprite = Sprites[Building][variant];
        else if (elapsed >= .7f)
        {
            int rows = MetroOutpostPolicy.RevealRows(elapsed);
            if (!Crops.TryGetValue((variant, rows), out var sprite))
            {
                sprite = Sprite.Create(Textures[Building], new Rect(variant * 180, 72 - rows, 180, rows), new Vector2(.5f, 0), 32f);
                Crops.Add((variant, rows), sprite);
            }
            building.sprite = sprite;
        }
        if (mound == null) return;
        mound.enabled = elapsed > 0 && elapsed < MetroOutpostPolicy.BreachDuration;
        var p = mound.transform.position;
        p.y = Ground - 26f / 32f * (elapsed < .7f ? 1 - Mathf.Clamp01(elapsed / .35f) : Mathf.Clamp01((elapsed - 2.3f) / .8f));
        p.z = _buildingZ - .01f;
        mound.transform.position = p;
    }
    internal static void Pose(SpriteRenderer view, MetroRole role, int frame, bool left, float x)
    {
        Frame(view, role == MetroRole.Trooper ? Trooper : Engineer, frame);
        view.flipX = left; view.transform.position = new Vector3(x, Ground, _actorZ);
        float scale = (role == MetroRole.Trooper ? TrooperScaleProvider : EngineerScaleProvider)?.Invoke() ?? 1f;
        view.transform.localScale = new Vector3(scale, scale, 1f);
    }
    private static Sprite Pixel()
    {
        if (_pixel != null) return _pixel;
        _pixelTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        _pixelTexture.SetPixel(0, 0, Color.white); _pixelTexture.Apply();
        return _pixel = Sprite.Create(_pixelTexture, new Rect(0, 0, 1, 1), new Vector2(.5f, .5f), 1);
    }
    internal static void Play(Transform layer, MetroOutpostSync.Fx fx, float now)
    {
        int atlas = fx.Kind switch { MetroFx.Molotov => Bottle, MetroFx.Weld => Weld, MetroFx.Resupply => Supply, _ => Dust };
        var view = Create(layer, fx.Kind.ToString(), atlas, 0, fx.X, Ground);
        if (fx.Kind == MetroFx.Shot)
        {
            view.sprite = Pixel(); view.color = new Color(1f, .94f, .62f);
            view.transform.localScale = new Vector3(Math.Max(.05f, Math.Abs(fx.TargetX - fx.X)), .03125f, 1);
            view.transform.position = new Vector3((fx.X + fx.TargetX) * .5f, Ground + .54f, _actorZ - .001f);
        }
        Effects.Add(new() { View = view, Kind = fx.Kind, Start = now, X = fx.X, TargetX = fx.TargetX });
    }
    internal static void Tick(float now)
    {
        for (int i = Effects.Count - 1; i >= 0; i--)
        {
            var e = Effects[i]; float t = now - e.Start;
            float duration = e.Kind switch { MetroFx.Shot => .075f, MetroFx.Molotov => .75f, MetroFx.Weld => .6f, MetroFx.Resupply => 1.6f, _ => .36f };
            if (t >= duration) { Destroy(e.View); Effects.RemoveAt(i); continue; }
            if (e.Kind == MetroFx.Shot) continue;
            if (e.Kind == MetroFx.Molotov)
            {
                float u = t / duration; Frame(e.View, Bottle, (int)(t / .06f) % 4);
                e.View.transform.position = new Vector3(Mathf.Lerp(e.X, e.TargetX, u), Ground + .65f * (1 - u) + 2.5f * 4 * u * (1 - u), _actorZ);
            }
            else if (e.Kind == MetroFx.Weld)
            {
                float phase = t % .2f; Frame(e.View, Weld, phase < .05f ? 0 : phase < .09f ? 1 : phase < .15f ? 2 : 3);
                e.View.transform.position = new Vector3(e.X, Ground + .5f, _actorZ);
            }
            else if (e.Kind == MetroFx.Resupply)
            {
                Frame(e.View, Supply, (int)(t / .4f) % 2);
                e.View.transform.position = new Vector3(e.X, Ground + 1f + t * .15f, _actorZ);
            }
            else Frame(e.View, Dust, t < .06f ? 0 : t < .14f ? 1 : t < .24f ? 2 : 3);
        }
    }
    internal static void Destroy(SpriteRenderer r)
    {
        if (r == null) return;
        r.gameObject.SetActive(false); Object.Destroy(r.gameObject);
    }
    internal static void ClearAll()
    {
        foreach (var e in Effects) Destroy(e.View); Effects.Clear();
        foreach (var crop in Crops.Values) Object.Destroy(crop); Crops.Clear();
        for (int i = 0; i < Sprites.Length; i++)
        {
            if (Sprites[i] != null) foreach (var sprite in Sprites[i]) Object.Destroy(sprite);
            if (Textures[i] != null) Object.Destroy(Textures[i]);
            Sprites[i] = null; Textures[i] = null;
        }
        if (_pixel != null) Object.Destroy(_pixel); if (_pixelTexture != null) Object.Destroy(_pixelTexture);
        if (_material != null) Object.Destroy(_material);
        _pixel = null; _pixelTexture = null; _material = null;
    }
}
