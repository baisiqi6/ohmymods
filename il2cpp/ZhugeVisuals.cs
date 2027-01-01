#if !ZHUGE_CORE_ONLY
using System;
using UnityEngine;
using Object = UnityEngine.Object;
#if ANDROID
using Il2Cpp;
#endif

namespace KingdomEnhancedMod;

internal static class ZhugeVisuals
{
    private sealed class Atlas
    {
        private readonly string _resource;
        private readonly int _columns;
        private readonly int _rows;
        private readonly int _cellWidth;
        private readonly int _cellHeight;
        private readonly Vector2 _pivot;
        private readonly float _pixelsPerUnit;
        private Texture2D _texture;
        private Sprite[] _frames;
        private bool _loadFailed;

        internal Atlas(string resource, int columns, int rows, int cellWidth, int cellHeight,
            float pivotX, float pivotY, float pixelsPerUnit = ZhugeAtlasContract.PixelsPerUnit)
        {
            _resource = resource;
            _columns = columns;
            _rows = rows;
            _cellWidth = cellWidth;
            _cellHeight = cellHeight;
            _pivot = new Vector2(pivotX, pivotY);
            _pixelsPerUnit = pixelsPerUnit;
        }

        internal Sprite Get(int frame)
        {
            int total = _columns * _rows;
            if (frame < 0 || frame >= total) frame = 0;
            if (_loadFailed) return null;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(_texture) || _frames == null || !Il2CppFastRead.IsLive(_frames[frame])) Load();
#else
            if (_texture == null || _frames == null || _frames[frame] == null) Load();
#endif
            return _frames != null && frame < _frames.Length ? _frames[frame] : null;
        }

        private void Load()
        {
            Release();
            try
            {
                using var stream = typeof(ZhugeVisuals).Assembly.GetManifestResourceStream(_resource);
                if (stream == null) throw new InvalidOperationException("Missing embedded atlas " + _resource);
                byte[] bytes = new byte[checked((int)stream.Length)];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int read = stream.Read(bytes, offset, bytes.Length - offset);
                    if (read == 0) throw new InvalidOperationException("Truncated embedded atlas " + _resource);
                    offset += read;
                }
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                int total = _rows * _columns;
                var frames = new Sprite[total];
                try
                {
                    if (!ImageConversion.LoadImage(texture, bytes, true)
                        || texture.width != _columns * _cellWidth || texture.height != _rows * _cellHeight)
                        throw new InvalidOperationException("Invalid atlas dimensions " + _resource);

                    texture.filterMode = FilterMode.Point;
                    texture.wrapMode = TextureWrapMode.Clamp;
                    for (int row = 0; row < _rows; row++)
                    for (int col = 0; col < _columns; col++)
                    {
                        var rect = new Rect(col * _cellWidth, (_rows - 1 - row) * _cellHeight, _cellWidth, _cellHeight);
                        Sprite sprite = Sprite.Create(texture, rect, _pivot,
                            _pixelsPerUnit, 0u, SpriteMeshType.FullRect);
                        if (sprite == null) throw new InvalidOperationException("Could not slice " + _resource);
                        frames[row * _columns + col] = sprite;
                    }
                    _texture = texture;
                    _frames = frames;
                }
                catch
                {
                    for (int i = 0; i < frames.Length; i++)
                        if (frames[i] != null) Object.Destroy(frames[i]);
                    if (texture != null) Object.Destroy(texture);
                    throw;
                }
            }
            catch (Exception ex)
            {
                _loadFailed = true;
                WarnOnce("atlas-load-" + _resource, ZhugeDiagnostics.FormatException("atlas:" + _resource, ex));
            }
        }

        internal void Release()
        {
            if (_frames != null)
            {
                for (int i = 0; i < _frames.Length; i++)
                    if (_frames[i] != null) Object.Destroy(_frames[i]);
                _frames = null;
            }
            if (_texture != null)
            {
                Object.Destroy(_texture);
                _texture = null;
            }
        }
    }

    private static readonly Atlas CottageAtlas = new(
        ZhugeAtlasContract.CottageResource, ZhugeAtlasContract.CottageCols, ZhugeAtlasContract.CottageRows,
        ZhugeAtlasContract.CottageCellWidth, ZhugeAtlasContract.CottageCellHeight,
        ZhugeAtlasContract.CottagePivotX, ZhugeAtlasContract.CottagePivotY);

    private static readonly Atlas AltarAtlas = new(
        ZhugeAtlasContract.AltarResource, ZhugeAtlasContract.AltarCols, ZhugeAtlasContract.AltarRows,
        ZhugeAtlasContract.AltarCellWidth, ZhugeAtlasContract.AltarCellHeight,
        ZhugeAtlasContract.AltarPivotX, ZhugeAtlasContract.AltarPivotY);

    private static readonly Atlas PavilionAtlas = new(
        ZhugeAtlasContract.PavilionResource, ZhugeAtlasContract.PavilionCols, ZhugeAtlasContract.PavilionRows,
        ZhugeAtlasContract.PavilionCellWidth, ZhugeAtlasContract.PavilionCellHeight,
        ZhugeAtlasContract.PavilionPivotX, ZhugeAtlasContract.PavilionPivotY);

    private static readonly Atlas MuNiuToolAtlas = new(
        ZhugeAtlasContract.MuNiuToolResource, ZhugeAtlasContract.MuNiuToolCols, ZhugeAtlasContract.MuNiuToolRows,
        ZhugeAtlasContract.MuNiuToolCellWidth, ZhugeAtlasContract.MuNiuToolCellHeight,
        ZhugeAtlasContract.MuNiuToolPivotX, ZhugeAtlasContract.MuNiuToolPivotY);

    private static readonly Atlas KongmingAtlas = new(
        ZhugeAtlasContract.KongmingResource, ZhugeAtlasContract.KongmingCols, ZhugeAtlasContract.KongmingRows,
        ZhugeAtlasContract.KongmingCellWidth, ZhugeAtlasContract.KongmingCellHeight,
        ZhugeAtlasContract.KongmingPivotX, ZhugeAtlasContract.KongmingPivotY, ZhugeAtlasContract.KongmingPixelsPerUnit);

    private static readonly Atlas LiumaAtlas = new(
        ZhugeAtlasContract.LiumaResource, ZhugeAtlasContract.LiumaCols, ZhugeAtlasContract.LiumaRows,
        ZhugeAtlasContract.LiumaCellWidth, ZhugeAtlasContract.LiumaCellHeight,
        ZhugeAtlasContract.LiumaPivotX, ZhugeAtlasContract.LiumaPivotY, ZhugeAtlasContract.LiumaPixelsPerUnit);

    private static readonly Atlas MuNiuAtlas = new(
        ZhugeAtlasContract.MuNiuResource, ZhugeAtlasContract.MuNiuCols, ZhugeAtlasContract.MuNiuRows,
        ZhugeAtlasContract.MuNiuCellWidth, ZhugeAtlasContract.MuNiuCellHeight,
        ZhugeAtlasContract.MuNiuPivotX, ZhugeAtlasContract.MuNiuPivotY, ZhugeAtlasContract.MuNiuPixelsPerUnit);

    private static readonly Atlas BigDipperAtlas = new(
        ZhugeAtlasContract.BigDipperResource, ZhugeAtlasContract.BigDipperCols, ZhugeAtlasContract.BigDipperRows,
        ZhugeAtlasContract.BigDipperCellWidth, ZhugeAtlasContract.BigDipperCellHeight,
        ZhugeAtlasContract.BigDipperPivotX, ZhugeAtlasContract.BigDipperPivotY);

    private static readonly Atlas EastWindFxAtlas = new(
        ZhugeAtlasContract.EastWindFxResource, ZhugeAtlasContract.EastWindFxCols, ZhugeAtlasContract.EastWindFxRows,
        ZhugeAtlasContract.EastWindFxCellWidth, ZhugeAtlasContract.EastWindFxCellHeight,
        ZhugeAtlasContract.EastWindFxPivotX, ZhugeAtlasContract.EastWindFxPivotY);

    private static readonly System.Collections.Generic.HashSet<string> LoggedKeys = new(StringComparer.Ordinal);
    private static Texture2D _muNiuClodTexture;
    private static Sprite _muNiuClod;

    internal static Sprite Cottage(int frame) => CottageAtlas.Get(frame);
    internal static Sprite Pavilion(int frame) => PavilionAtlas.Get(frame);
    internal static Sprite MuNiuTool() => MuNiuToolAtlas.Get(0);
    internal static Sprite Altar(int frame) => AltarAtlas.Get(frame);
    internal static Sprite Kongming(int frame) => KongmingAtlas.Get(frame);
    internal static Sprite Liuma(int frame) => LiumaAtlas.Get(frame);
    internal static Sprite MuNiu(int frame) => MuNiuAtlas.Get(frame);
    internal static Sprite BigDipper(int frame) => BigDipperAtlas.Get(frame);
    internal static Sprite EastWindFx(int frame) => EastWindFxAtlas.Get(frame);

    internal static Sprite MuNiuClod()
    {
#if IL2CPP
        if (Il2CppFastRead.IsLive(_muNiuClodTexture) && Il2CppFastRead.IsLive(_muNiuClod)) return _muNiuClod;
#else
        if (_muNiuClodTexture != null && _muNiuClod != null) return _muNiuClod;
#endif
        ReleaseMuNiuClod();
        _muNiuClodTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        _muNiuClodTexture.filterMode = FilterMode.Point;
        _muNiuClodTexture.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 2; x++)
            _muNiuClodTexture.SetPixel(x, y, Color.white);
        _muNiuClodTexture.Apply(false, false);
        _muNiuClod = Sprite.Create(_muNiuClodTexture, new Rect(0f, 0f, 2f, 2f), new Vector2(0.5f, 0.5f),
            ZhugeAtlasContract.MuNiuPixelsPerUnit, 0u, SpriteMeshType.FullRect);
        if (_muNiuClod == null) ReleaseMuNiuClod();
        return _muNiuClod;
    }

    internal static void ReleaseMuNiuClod()
    {
        if (_muNiuClod != null) Object.Destroy(_muNiuClod);
        if (_muNiuClodTexture != null) Object.Destroy(_muNiuClodTexture);
        _muNiuClod = null;
        _muNiuClodTexture = null;
    }

    internal static void ReleaseAll()
    {
        CottageAtlas.Release();
        AltarAtlas.Release();
        PavilionAtlas.Release();
        MuNiuToolAtlas.Release();
        KongmingAtlas.Release();
        LiumaAtlas.Release();
        MuNiuAtlas.Release();
        ReleaseMuNiuClod();
        BigDipperAtlas.Release();
        EastWindFxAtlas.Release();
    }

    internal static SpriteRenderer FindShopReferenceRenderer(Transform layer)
    {
        var all = Managers.Inst?.payables?.AllPayables;
        if (layer == null || all == null) return null;

        SpriteRenderer powDiffuse = null, standardShopRoot = null, firstVisible = null;
        int limit = Math.Min(all.Length, 4096);
        for (int i = 0; i < limit; i++)
        {
            Payable p = all[i];
            if (p == null || !p.isActiveAndEnabled || !p.transform.IsChildOf(layer)) continue;
#if MONO
            if (!(p is PayableShop)) continue;
#else
            if (p.TryCast<PayableShop>() == null) continue;
#endif
            var root = p.GetComponent<SpriteRenderer>();
            bool rootVisible = IsVisible(root);
            bool rootHasPowDiffuse = rootVisible && HasPowDiffuse(root);
            var tag = p.GetComponent<ShopTag>();
            if (rootVisible && tag != null && tag.type is (PayableShop.ShopType.Bow
                or PayableShop.ShopType.Hammer or PayableShop.ShopType.Scythe))
            {
                if (rootHasPowDiffuse && root.sortingOrder == 0 && Math.Abs(root.sprite.pivot.y) <= 0.001f) return root;
                if (standardShopRoot == null) standardShopRoot = root;
            }

            if (powDiffuse == null)
                powDiffuse = rootHasPowDiffuse ? root : FirstVisibleRenderer(p, requirePowDiffuse: true);
            if (powDiffuse == null && standardShopRoot == null && firstVisible == null)
                firstVisible = rootVisible ? root : FirstVisibleRenderer(p);
        }

        if (powDiffuse != null) return powDiffuse;
        return standardShopRoot != null ? standardShopRoot : firstVisible;
    }

    internal static SpriteRenderer FindReferenceRenderer(Transform layer, Component preferred = null)
    {
        if (preferred != null)
        {
            var found = FirstVisibleRenderer(preferred);
            if (found != null) return found;
        }
        var shop = FindShopReferenceRenderer(layer);
        if (shop != null) return shop;

        var all = Managers.Inst?.payables?.AllPayables;
        if (all == null) return null;
        // Prefer the native building plane, even if vegetation has a Pow-Diffuse renderer.
        for (int pass = 0; pass < 2; pass++)
        {
            SpriteRenderer powDiffuse = null, firstVisible = null;
            for (int i = 0; i < all.Length; i++)
            {
                Payable p = all[i];
                if (p == null || !p.isActiveAndEnabled) continue;
                if (layer != null && !p.transform.IsChildOf(layer)) continue;
                if (IsVegetationOrMobilePayable(p) != (pass == 1)) continue;
                var renderers = p.GetComponentsInChildren<SpriteRenderer>(false);
                for (int j = 0; renderers != null && j < renderers.Length; j++)
                {
                    var r = renderers[j];
                    if (!IsVisible(r)) continue;
                    if (firstVisible == null) firstVisible = r;
                    if (!HasPowDiffuse(r)) continue;
                    if (r.sortingOrder == 0) return r;
                    if (powDiffuse == null) powDiffuse = r;
                }
            }
            if (powDiffuse != null) return powDiffuse;
            if (firstVisible != null) return firstVisible;
        }
        return null;
    }

    private static bool IsVegetationOrMobilePayable(Payable payable)
    {
#if MONO
        return payable is PayableTree or PayableBush or Steed or PayablePlayer or Merchant;
#else
        return payable.TryCast<PayableTree>() != null || payable.TryCast<PayableBush>() != null
            || payable.TryCast<Steed>() != null || payable.TryCast<PayablePlayer>() != null
            || payable.TryCast<Merchant>() != null;
#endif
    }

    private static SpriteRenderer FirstVisibleRenderer(Component root, bool requirePowDiffuse = false)
    {
        if (root == null) return null;
        var renderers = root.GetComponentsInChildren<SpriteRenderer>(false);
        for (int i = 0; renderers != null && i < renderers.Length; i++)
        {
            SpriteRenderer r = renderers[i];
            if (IsVisible(r) && (!requirePowDiffuse || HasPowDiffuse(r))) return r;
        }
        return null;
    }

    private static bool IsVisible(SpriteRenderer renderer)
        => renderer != null && renderer.enabled && renderer.sprite != null && renderer.color.a > 0f;

    private static bool HasPowDiffuse(SpriteRenderer renderer)
    {
        var material = renderer.sharedMaterial;
        string name = material != null ? material.name : null;
        return name != null && name.StartsWith("Pow-Diffuse", StringComparison.Ordinal);
    }

    internal static void ApplyAppearance(SpriteRenderer renderer, SpriteRenderer reference, int orderOffset)
    {
        if (renderer == null) return;
        if (reference != null)
        {
            renderer.sharedMaterial = reference.sharedMaterial;
            renderer.sortingLayerID = reference.sortingLayerID;
            renderer.sortingOrder = reference.sortingOrder + orderOffset;
        }
        else
        {
            renderer.sortingLayerID = 0;
            renderer.sortingOrder = orderOffset;
        }
    }

    internal static void SetPosition(Transform transform, Vector3 position)
    {
#if IL2CPP
        Il2CppFastRead.TransformSetPosition(transform, position);
#else
        transform.position = position;
#endif
    }

    internal static void SetLocalScale(Transform transform, Vector3 scale)
    {
#if IL2CPP
        Il2CppFastRead.TransformSetLocalScale(transform, scale);
#else
        transform.localScale = scale;
#endif
    }

    internal static void SetEnabled(SpriteRenderer renderer, bool enabled)
    {
#if IL2CPP
        if (Il2CppFastRead.RendererEnabled(renderer) != enabled)
            Il2CppFastRead.RendererSetEnabled(renderer, enabled);
#else
        if (renderer.enabled != enabled) renderer.enabled = enabled;
#endif
    }

    internal static void SetFlipX(SpriteRenderer renderer, bool flipX)
    {
#if IL2CPP
        Il2CppFastRead.SpriteSetFlipX(renderer, flipX);
#else
        renderer.flipX = flipX;
#endif
    }

    internal static void SetColor(SpriteRenderer renderer, Color color)
    {
#if IL2CPP
        Il2CppFastRead.SpriteSetColor(renderer, color);
#else
        renderer.color = color;
#endif
    }

    private static void WarnOnce(string key, string message)
    {
        if (LoggedKeys.Count >= 32 || !LoggedKeys.Add(key)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[ZhugeVisuals] " + message); }
        catch { }
    }
}
#endif
