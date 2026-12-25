using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
#if IL2CPP
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal sealed class TradingPostCaravanVisuals
{
    private readonly Transform _layer;
    private readonly float _ground, _z;
    private readonly Material _material;
    private readonly int _sortingLayer, _sortingOrder, _gameLayer;
    private readonly CoinCourierFxHandle[] _teleports = new CoinCourierFxHandle[4];
    private int _nextTeleport;
    private readonly List<Texture2D> _textures = new();
    private readonly List<Sprite[]> _atlases = new();
    private readonly Dictionary<SpriteRenderer, CustomShopLighting> _lights = new();
    private readonly GameObject _root;
    private readonly Sprite[] _post, _chest, _stall, _banners;
    private readonly Sprite _sign;
    private readonly Flight[] _flights = new Flight[6];
    private int _nextFlight;
    private CaravanState _displayedState = CaravanState.Idle;
    private int _displayedDirection;
    private float _displayedX = float.NaN, _caravanGroundX = float.NaN, _caravanGround;
    private sealed class Flight
    {
        internal GameObject Root;
        internal SpriteRenderer Renderer;
        internal Animator Animator;
        internal Vector3 From, To;
        internal float Age;
        internal bool Active;
    }
#if MONO
    private static readonly RaycastHit2D[] GroundHits = new RaycastHit2D[4];
#else
    private static Il2CppStructArray<RaycastHit2D> _groundHits;
#endif
    private readonly SpriteRenderer[] _caravan = new SpriteRenderer[5];
    private readonly Animator[] _animators = new Animator[5];
    private static readonly int Speed = Animator.StringToHash("Speed"), Pack = Animator.StringToHash("Pack");

    internal TradingPostCaravanVisuals(Transform layer, SpriteRenderer reference, float anchorX)
    {
        _layer = layer; _ground = ResolveGroundY(anchorX); _z = reference.transform.position.z;
        _material = reference.sharedMaterial; _sortingLayer = reference.sortingLayerID;
        _sortingOrder = reference.sortingOrder; _gameLayer = reference.gameObject.layer;
        _root = new GameObject("KEM_TradingPostCaravan");
        _root.transform.SetParent(layer, false);
        try
        {
            _post = Load(TradingPostCaravanAtlas.Post); _chest = Load(TradingPostCaravanAtlas.Chest);
            _stall = Load(TradingPostCaravanAtlas.Stall); _banners = Load(TradingPostCaravanAtlas.Banners);
            _sign = CreateSignSprite();
        }
        catch { Clear(); throw; }
    }

    internal static float ResolveGroundY(float x)
    {
        var ground = World.GroundCollider;
        if (ground == null) return 0.875f;
        float top = ground.bounds.max.y;
        if (!float.IsFinite(top)) return 0.875f;
#if MONO
        var hits = GroundHits;
#else
        var hits = _groundHits ??= new Il2CppStructArray<RaycastHit2D>(4);
#endif
        float start = top + 2f;
        int count = Physics2D.LinecastNonAlloc(new Vector2(x, start), new Vector2(x, top - 6f), hits, 1 << ground.gameObject.layer);
        float best = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit2D hit = hits[i];
            if (hit.collider != null) best = Math.Max(best, start - hit.distance);
        }
        return float.IsFinite(best) ? best : top;
    }

    private Sprite CreateSignSprite()
    {
        var texture = new Texture2D(24, 32, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        _textures.Add(texture);
        var pixels = new Color32[24 * 32];
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 24; x++)
        {
            if (x >= 10 && x <= 13 && y < 20) pixels[y * 24 + x] = new Color32(83, 51, 31, 255);
            if (x >= 2 && x <= 21 && y >= 13 && y <= 30)
                pixels[y * 24 + x] = x == 2 || x == 21 || y == 13 || y == 30
                    ? new Color32(69, 43, 30, 255) : new Color32(152, 102, 63, 255);
            if (x >= 9 && x <= 14 && y >= 19 && y <= 25) pixels[y * 24 + x] = new Color32(231, 185, 92, 255);
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        var sprite = Sprite.Create(texture, new Rect(0, 0, 24, 32), new Vector2(0.5f, 0f), 32f);
        _atlases.Add(new[] { sprite });
        return sprite;
    }

    internal float Ground => _ground;
    internal Transform Root => _root.transform;
    internal int SortingLayerId => _sortingLayer;
    internal int SortingOrder => _sortingOrder;
    internal Material SharedMaterial => _material;
    private Sprite[] Load(TradingPostCaravanAtlas.Layout layout)
    {
        using var stream = typeof(TradingPostCaravanVisuals).Assembly.GetManifestResourceStream("KingdomEnhancedMod." + layout.Name + ".png");
        if (stream == null) throw new InvalidDataException(layout.Name);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var texture = new Texture2D(layout.Width, layout.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        _textures.Add(texture);
        if (!ImageConversion.LoadImage(texture, buffer.ToArray(), false) || texture.width != layout.Width || texture.height != layout.Height)
            throw new InvalidDataException(layout.Name);
        var sprites = new Sprite[layout.Columns * layout.Rows];
        _atlases.Add(sprites);
        for (int i = 0; i < sprites.Length; i++)
        {
            var origin = layout.FrameOrigin(i);
            sprites[i] = Sprite.Create(texture, new Rect(origin.X, origin.Y, layout.FrameWidth, layout.FrameHeight),
                new Vector2(0.5f, 0f), TradingPostCaravanAtlas.PixelsPerUnit);
        }
        return sprites;
    }

    internal GameObject Node(string name, float x, float offsetY = 0, bool resolveGround = false)
    {
        var root = new GameObject(name);
        root.layer = _gameLayer;
        root.transform.SetParent(Root, false);
        root.transform.position = new Vector3(x, (resolveGround ? ResolveGroundY(x) : _ground) + offsetY, _z);
        return root;
    }

    private SpriteRenderer Renderer(string name, float x, float y, Sprite sprite, int order, bool resolveGround = true)
    {
        var renderer = Node(name, x, y, resolveGround).AddComponent<SpriteRenderer>();
        renderer.sprite = sprite; renderer.sharedMaterial = _material;
        renderer.sortingLayerID = _sortingLayer;
        renderer.sortingOrder = _sortingOrder + order;
        return renderer;
    }

    internal GameObject CreateSign(float x) => Renderer("KEM_TradingPurchase", x, 0, _sign, 2).gameObject;
    internal SpriteRenderer CreatePost(float x) => Renderer("KEM_TradingPost", x, 0, _post[0], 0);
    internal SpriteRenderer CreateChest(Vector3 postBottom, bool built)
    {
        var chest = Renderer("KEM_TradingChest", postBottom.x + TradingPostCaravanPolicy.ChestOffsetX, 0, _chest[0], 1, false);
        chest.transform.position = postBottom + new Vector3(TradingPostCaravanPolicy.ChestOffsetX, TradingPostCaravanPolicy.ChestOffsetY, 0);
        Lit(chest);
        chest.gameObject.SetActive(built);
        return chest;
    }
    internal SpriteRenderer CreateStall(float x) => Lit(Renderer("KEM_PortalMarketStall", x, 0, _stall[0], 0));
    internal SpriteRenderer CreateBanner(float x, ForeignMercenaryKind kind) => Renderer("KEM_PortalMarketBanner", x, 0, _banners[(int)kind], 1);
    private SpriteRenderer Lit(SpriteRenderer renderer)
    {
        var light = new CustomShopLighting("TradingPostCaravan");
        renderer.gameObject.SetActive(false);
        light.Attach(renderer.transform, CampaignSaveData.current?.BiomeIndex ?? 0);
        _lights.Add(renderer, light);
        renderer.gameObject.SetActive(true);
        return renderer;
    }
    internal void AnimatePost(SpriteRenderer post, SpriteRenderer chest, PostRecord state, float now)
    {
        if (post != null) SetFrame(post, _post[state.Built ? 1 + (int)(now / 0.4f) % 3 : 0]);
        if (chest != null)
        {
            if (chest.gameObject.activeSelf != state.Built) chest.gameObject.SetActive(state.Built);
            SetFrame(chest, _chest[TradingPostCaravanPolicy.ChestFrame(state.ChestCoins)]);
        }
    }
    internal void AnimateStall(SpriteRenderer stall, float now) => SetFrame(stall, _stall[(int)(now / 0.8f) % 2]);
    private static void SetFrame(SpriteRenderer renderer, Sprite sprite)
    {
        if (renderer.sprite != sprite) renderer.sprite = sprite;
    }

    internal void Remove(SpriteRenderer renderer)
    {
        if (ReferenceEquals(renderer, null)) return;
        if (_lights.Remove(renderer, out var light)) light.Dispose();
        if (renderer != null) { renderer.gameObject.SetActive(false); Object.Destroy(renderer.gameObject); }
    }

    internal void Tick(float delta)
    {
        foreach (var light in _lights.Values) light.Tick(true);
        foreach (var flight in _flights)
        {
            if (flight == null || !flight.Active) continue;
            flight.Age += delta;
            float t = flight.Age / 0.45f;
            if (t >= 1f)
            {
                flight.Active = false;
                NativeCoinFlightVisual.DeactivateNode(flight.Root, flight.Renderer);
            }
            else if (NativeCoinFlightVisual.TrySampleArc(flight.From, flight.To, t, 0.7f, out var position))
                NativeCoinFlightVisual.SetPosition(flight.Root.transform, position);
        }
    }

    internal void Coin(Vector3 from, Vector3 to)
    {
        int index = _nextFlight++ % _flights.Length;
        var flight = _flights[index];
        if (flight == null)
        {
            var root = Node("KEM_TradingCoin", from.x);
            root.SetActive(false);
            flight = _flights[index] = new Flight
            {
                Root = root, Renderer = root.AddComponent<SpriteRenderer>(), Animator = root.AddComponent<Animator>()
            };
        }
        from.z = to.z = _z;
        flight.From = from; flight.To = to; flight.Age = 0;
        flight.Active = NativeCoinFlightVisual.BeginNode(flight.Root, flight.Renderer, flight.Animator,
            from, _sortingLayer, _sortingOrder + 5, _material);
    }

    internal void TradingCoins(float x, int count)
    {
        float groundY = ResolveGroundY(x);
        for (int i = 0; i < count; i++)
            Coin(new Vector3(x + (i - 1) * 0.65f, groundY + 0.8f, _z),
                new Vector3(x, groundY + 1.35f, _z));
    }

    private void CreateCaravan()
    {
#if IL2CPP
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(TradingPostCaravanAnimReceiver)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(TradingPostCaravanAnimReceiver));
#endif
        var merchant = Managers.Inst?.holder?.merchant;
        var mule = merchant != null && merchant.mulePrefab != null ? BiomeData.GetPrefabSwap(merchant.mulePrefab) ?? merchant.mulePrefab : null;
        for (int i = 0; i < _caravan.Length; i++)
        {
            GameObject prefab = i < 3 ? merchant?.gameObject : mule?.gameObject;
            var animator = prefab?.GetComponentInChildren<Animator>(true);
            var source = animator?.GetComponent<SpriteRenderer>() ?? prefab?.GetComponentInChildren<SpriteRenderer>(true);
            var renderer = _caravan[i] = Renderer("KEM_CaravanMember", 0, 0, source?.sprite ?? _sign, 3, false);
            if (source != null) renderer.sharedMaterial = source.sharedMaterial;
            if (animator != null && animator.runtimeAnimatorController != null)
            {
                renderer.gameObject.AddComponent<TradingPostCaravanAnimReceiver>();
                var visualAnimator = renderer.gameObject.AddComponent<Animator>();
                visualAnimator.runtimeAnimatorController = animator.runtimeAnimatorController;
                _animators[i] = visualAnimator;
                if (i >= 3) visualAnimator.SetBool(Pack, true);
            }
        }
    }

    internal void DrawCaravan(CaravanState state, float x, int direction)
    {
        if (state == CaravanState.Idle && _caravan[0] == null) return;
        if (_caravan[0] == null) CreateCaravan();
        bool stateChanged = _displayedState != state;
        bool directionChanged = _displayedDirection != direction;
        bool moved = _displayedX != x || directionChanged;
        if (!stateChanged && !moved) return;
        _displayedState = state; _displayedDirection = direction; _displayedX = x;
        if (state != CaravanState.Idle && (!float.IsFinite(_caravanGroundX) || Math.Abs(x - _caravanGroundX) >= 1f))
        {
            _caravanGroundX = x;
            _caravanGround = ResolveGroundY(x);
        }
        float y = float.IsFinite(_caravanGroundX) ? _caravanGround : _ground;
        for (int i = 0; i < _caravan.Length; i++)
        {
            var renderer = _caravan[i];
            if (renderer.gameObject.activeSelf != (state != CaravanState.Idle)) renderer.gameObject.SetActive(state != CaravanState.Idle);
            if (state == CaravanState.Idle) continue;
            if (moved) NativeCoinFlightVisual.SetPosition(renderer.transform,
                new Vector3(x - direction * i * TradingPostCaravanPolicy.FormationSpacing, y, _z));
            if (directionChanged) renderer.transform.localScale = new Vector3(direction, 1f, 1f);
            if (stateChanged && _animators[i] != null) _animators[i].SetFloat(Speed, state == CaravanState.Trading ? 0f : 1f);
        }
    }

    internal void DropStallCoins(float x, int count)
    {
        if (count <= 0 || _root == null) return;
        float groundY = ResolveGroundY(x);
        Vector3 rootPos = _root.transform.position;
        for (int i = 0; i < count; i++)
        {
            float spread = (i - (count - 1) * 0.5f) * 0.25f;
            var worldPos = new Vector3(x + spread, groundY + 0.55f, _z);
            var coin = CurrencyType.Coins.SpawnCurrency(worldPos, Quaternion.identity);
            if (coin == null) { Coin(worldPos, worldPos + new Vector3(0f, 0.7f, 0f)); continue; }
            var offset = new Vector2(worldPos.x - rootPos.x, worldPos.y - rootPos.y);
            coin.Drop(_root, new Vector2(spread * 1.4f, 2.0f + i * 0.12f), offset, PickUpPolicy.Nobody, switchToAnyPlayer: true);
        }
    }

    internal void Teleport(float from, float to)
    {
        PlayTeleport(from);
        PlayTeleport(to);
        ArtefactOrbitVisuals.PlayChime(_layer, new Vector3(to, ResolveGroundY(to), _z));
    }

    private void PlayTeleport(float x)
    {
        int index = _nextTeleport++ % _teleports.Length;
        if (_teleports[index].Generation != 0) CoinCourierTeleportFx.Cancel(_teleports[index]);
        _teleports[index] = CoinCourierTeleportFx.Begin(new Vector3(x, ResolveGroundY(x), _z), Color.white, 1f, _sortingLayer, _sortingOrder + 3);
    }

    internal void Clear()
    {
        foreach (var handle in _teleports) if (handle.Generation != 0) CoinCourierTeleportFx.Cancel(handle);
        foreach (var light in _lights.Values) light.Dispose();
        _lights.Clear();
        if (_root != null) { _root.SetActive(false); Object.Destroy(_root); }
        foreach (var atlas in _atlases) foreach (var sprite in atlas) if (sprite != null) Object.Destroy(sprite);
        foreach (var texture in _textures) if (texture != null) Object.Destroy(texture);
    }
}

public sealed class TradingPostCaravanAnimReceiver : MonoBehaviour
{
#if IL2CPP
    public TradingPostCaravanAnimReceiver(IntPtr pointer) : base(pointer) { }
#endif
    public void PassthroughAnimationSend(int animCode) { }
    public void PlayFootstepSound() { }
}
