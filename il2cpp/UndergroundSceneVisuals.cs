#if BIE6 && !ANDROID
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class UndergroundSceneVisuals
{
    private static Transform _layer;
    private static GameObject _root;
    private static Material _material;
    private static int _renderLayer;
    private static int _sortingLayerId;
    private static int _sortingOrder;
    private static readonly Dictionary<string, Sprite> Sprites = new();
    private static readonly List<Texture2D> Textures = new();
    private static readonly List<SpriteRenderer> Pulses = new();
    private static readonly List<Renderer> Hidden = new();
    private static readonly List<Payable> DisabledPayables = new();
    private static readonly List<GameObject> HiddenLayers = new();

    internal static void Tick()
    {
        var m = Managers.Inst;
        var layer = m?.world?.gameLayer;
        if (!ReferenceEquals(_layer, null)
            && (m?.game?.currentLand != UndergroundMetroPolicy.LandIndex || layer == null || _layer != layer))
            Clear();
        if (m?.game?.currentLand != UndergroundMetroPolicy.LandIndex || m.game.state != Game.State.Playing
            || m.level == null || m.kingdom == null || layer == null || World.GroundCollider == null) return;
        if (_root == null)
        {
            try { Build(m, layer); }
            catch (Exception error)
            {
                Clear();
                KingdomEnhancedPlugin.Instance?.LogSource.LogError(error);
                return;
            }
        }
        float phase = .5f + .5f * Mathf.Sin(Time.unscaledTime * 1.65f);
        foreach (var renderer in Pulses)
            if (renderer != null) renderer.color = new Color(1f, .9f + .1f * phase, .94f + .06f * phase, 1f);
    }

    private static void Build(Managers m, Transform layer)
    {
        var fire = GameObject.FindGameObjectWithTag("Campfire");
        var reference = fire != null ? fire.GetComponentInChildren<SpriteRenderer>(true) : null;
        if (reference == null && m.kingdom.playerOne != null)
            reference = m.kingdom.playerOne.GetComponentInChildren<SpriteRenderer>(true);
        _material = reference != null ? reference.sharedMaterial : null;
        _renderLayer = reference != null ? reference.gameObject.layer : layer.gameObject.layer;
        _sortingLayerId = reference != null ? reference.sortingLayerID : 0;
        _sortingOrder = reference != null ? reference.sortingOrder : 0;
        if (fire != null)
        {
            foreach (var renderer in fire.GetComponentsInChildren<Renderer>(true))
                if (renderer.enabled) { renderer.enabled = false; Hidden.Add(renderer); }
            foreach (var payable in fire.GetComponentsInChildren<Payable>(true))
                if (payable.enabled) { payable.enabled = false; DisabledPayables.Add(payable); }
        }
        // These are presentation-only parallax layers; the GameLayer and native ground stay live.
        foreach (var contentLayer in new[] { ContentLayers.BackdropFarLayer, ContentLayers.BackdropNearLayer,
            ContentLayers.BackgroundFarLayer, ContentLayers.BackgroundNearLayer, ContentLayers.BackgroundMidLayer,
            ContentLayers.ForestCurtainNearLayer, ContentLayers.ForestCurtainMidLayer, ContentLayers.ForestCurtainFarLayer })
        {
            var background = m.level.GetLayer(contentLayer);
            if (background != null && background.activeSelf) { background.SetActive(false); HiddenLayers.Add(background); }
        }
        _layer = layer;
        _root = new GameObject("KEM Underground Visuals");
        _root.layer = _renderLayer;
        _root.transform.SetParent(layer, false);
        float groundY = World.GroundCollider.bounds.max.y;
        float unitZ = m.kingdom.playerOne != null ? m.kingdom.playerOne.transform.position.z : layer.position.z + 1f;
        foreach (var placement in UndergroundMetroPolicy.BuildBackgroundSegments())
            Paint(placement.Resource, placement.X, groundY - UndergroundMetroPolicy.TunnelDeckOffset, unitZ + .08f, false);
        var roof = Paint("roof", 0, groundY + UndergroundMetroPolicy.TunnelCeilingHeight, unitZ + .09f, false);
        roof.transform.localScale = new Vector3(160f, 18f - UndergroundMetroPolicy.TunnelCeilingHeight, 1f);
        roof.color = new Color(.055f, .042f, .065f, 1f);
        foreach (var placement in UndergroundMetroPolicy.BuildStationSigns())
            Paint(placement.Resource, placement.X, groundY + UndergroundMetroPolicy.StationSignHeight, unitZ + .06f, false);
        foreach (var placement in UndergroundMetroPolicy.BuildLandmarks())
        {
            if (placement.Resource == "sentry_turret_t1.png") continue;
            float depth = placement.Resource == "metro_wreck_car.png" ? .04f : .02f;
            var renderer = Paint(placement.Resource, placement.X, groundY, unitZ + depth, placement.FlipX);
            if (placement.Resource.StartsWith("spore_", StringComparison.Ordinal)
                || placement.Resource == "central_power_station.png") Pulses.Add(renderer);
        }
    }

    private static SpriteRenderer Paint(string resource, float x, float y, float z, bool flip)
    {
        if (!Sprites.TryGetValue(resource, out var sprite))
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Textures.Add(texture);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            float ppu = 32f;
            if (resource == "roof")
            {
                texture.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
                texture.Apply();
                ppu = 2f;
            }
            else
            {
                using var stream = typeof(UndergroundSceneVisuals).Assembly.GetManifestResourceStream("KingdomEnhancedMod.Underground." + resource);
                if (stream == null) throw new InvalidOperationException("Missing underground asset " + resource);
                using var data = new MemoryStream();
                stream.CopyTo(data);
                if (!ImageConversion.LoadImage(texture, data.ToArray(), true))
                    throw new InvalidOperationException("Invalid underground asset " + resource);
            }
            sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, 0), ppu);
            Sprites.Add(resource, sprite);
        }
        var node = new GameObject(resource);
        node.layer = _renderLayer;
        node.transform.SetParent(_root.transform, false);
        node.transform.position = new Vector3(x, y, z);
        var renderer = node.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sortingLayerID = _sortingLayerId;
        renderer.sortingOrder = _sortingOrder;
        if (_material != null) renderer.sharedMaterial = _material;
        renderer.flipX = flip;
        return renderer;
    }

    private static void Clear()
    {
        if (_root != null) UnityEngine.Object.Destroy(_root);
        foreach (var sprite in Sprites.Values) if (sprite != null) UnityEngine.Object.Destroy(sprite);
        foreach (var texture in Textures) if (texture != null) UnityEngine.Object.Destroy(texture);
        foreach (var renderer in Hidden) if (renderer != null) renderer.enabled = true;
        foreach (var payable in DisabledPayables) if (payable != null) payable.enabled = true;
        foreach (var background in HiddenLayers) if (background != null) background.SetActive(true);
        Sprites.Clear(); Textures.Clear(); Pulses.Clear(); Hidden.Clear(); DisabledPayables.Clear(); HiddenLayers.Clear();
        _root = null;
        _layer = null;
        _material = null;
    }
}
#endif
