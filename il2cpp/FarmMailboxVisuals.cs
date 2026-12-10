#if !ANDROID
using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class FarmMailboxVisuals
{
    private const float PixelsPerUnit = 32f;
    private const float CoinInterval = 0.04f;
    private const float CoinFlightSeconds = 0.30f;
    private const float PopupSeconds = 1.35f;

    private sealed class Atlas
    {
        private readonly string _name;
        private readonly int _columns;
        private readonly int _cellWidth;
        private readonly int _cellHeight;
        private Texture2D _texture;
        private Sprite[] _frames;

        internal Atlas(string name, int columns, int cellWidth, int cellHeight)
        {
            _name = name;
            _columns = columns;
            _cellWidth = cellWidth;
            _cellHeight = cellHeight;
        }

        internal Sprite Get(int style, int frame)
        {
            int index = style * _columns + frame;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(_texture) || _frames == null || !Il2CppFastRead.IsLive(_frames[index])) Load();
#else
            if (_texture == null || _frames == null || _frames[index] == null) Load();
#endif
            return _frames[index];
        }

        private void Load()
        {
            const int rows = FarmMailboxPolicy.StyleCount;
            if (_frames != null)
            {
                foreach (Sprite sprite in _frames)
                    if (sprite != null) Object.Destroy(sprite);
            }
            if (_texture != null) Object.Destroy(_texture);
            _frames = null;
            _texture = null;

            using var stream = typeof(FarmMailboxVisuals).Assembly.GetManifestResourceStream(_name)
                ?? throw new InvalidOperationException("Missing embedded atlas " + _name);
            byte[] bytes = new byte[checked((int)stream.Length)];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = stream.Read(bytes, offset, bytes.Length - offset);
                if (read == 0) throw new InvalidOperationException("Truncated embedded atlas " + _name);
                offset += read;
            }
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var frames = new Sprite[rows * _columns];
            try
            {
                if (!ImageConversion.LoadImage(texture, bytes, false)
                    || texture.width != _columns * _cellWidth || texture.height != rows * _cellHeight)
                    throw new InvalidOperationException("Invalid embedded atlas " + _name);

                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;
                for (int row = 0; row < rows; row++)
                for (int column = 0; column < _columns; column++)
                {
                    var rect = new Rect(column * _cellWidth, (rows - 1 - row) * _cellHeight, _cellWidth, _cellHeight);
                    Sprite sprite = Sprite.Create(texture, rect, new Vector2(0.5f, 0f),
                        PixelsPerUnit, 0u, SpriteMeshType.FullRect);
                    if (sprite == null) throw new InvalidOperationException("Could not slice " + _name);
                    frames[row * _columns + column] = sprite;
                }
                _texture = texture;
                _frames = frames;
            }
            catch
            {
                foreach (Sprite sprite in frames)
                    if (sprite != null) Object.Destroy(sprite);
                if (texture != null) Object.Destroy(texture);
                throw;
            }
        }
    }

    private struct CoinFlight
    {
        internal SpriteRenderer Renderer;
        internal Transform Transform;
        internal Vector3 Start;
        internal Vector3 End;
        internal float Arc;
        internal float Age;
        internal bool Active;
    }

    private struct Popup
    {
        internal string Label;
        internal Vector3 Origin;
        internal float Age;
    }

    private static readonly Atlas Mailboxes = new("KingdomEnhancedMod.FarmMailboxAtlas.png", 3, 44, 44);
    private static readonly Atlas Pigeons = new("KingdomEnhancedMod.FarmPigeonAtlas.png",
        FarmMailboxPolicy.PigeonFramesPerStyle, FarmMailboxPolicy.PigeonCellWidth, FarmMailboxPolicy.PigeonCellHeight);
    private static readonly CoinFlight[] Coins = new CoinFlight[16];
    private static readonly Popup[] Popups = new Popup[4];
    private static Texture2D _coinTexture;
    private static Sprite _coinSprite;
    private static int _activeCoinCount;
    private static int _activePopupCount;
    private static GUIStyle _popupStyle;

    internal static Sprite Mailbox(int style, int state) => Mailboxes.Get(style, state);
    internal static Sprite Pigeon(int style, int frame) => Pigeons.Get(style, frame);

    internal static void ShowDeposit(Transform parent, SpriteRenderer mailbox, Vector3 origin,
        Vector3 anchor, int deposited)
    {
        QueuePopup(anchor, deposited);
        int count = FarmMailboxPolicy.VisualCoinCount(deposited);
        Sprite sprite = CoinSprite();
        var end = anchor + new Vector3(0f, 0.72f, 0f);
        origin.z = anchor.z;
        for (int index = 0, launched = 0; index < Coins.Length && launched < count; index++)
        {
            ref CoinFlight coin = ref Coins[index];
            if (coin.Active) continue;
            if (coin.Renderer == null)
            {
                if (coin.Transform != null) Object.Destroy(coin.Transform.gameObject);
                var go = new GameObject("KEM_FarmMailboxCoin");
                coin.Transform = go.transform;
                coin.Transform.SetParent(parent, false);
                coin.Renderer = go.AddComponent<SpriteRenderer>();
            }

            coin.Renderer.enabled = false;
            coin.Renderer.sprite = sprite;
            coin.Renderer.sharedMaterial = mailbox.sharedMaterial;
            coin.Renderer.sortingLayerID = mailbox.sortingLayerID;
            coin.Renderer.sortingOrder = mailbox.sortingOrder + 2;
            coin.Start = origin + new Vector3((launched % 5 - 2) * 0.065f, (launched % 3) * 0.08f, 0f);
            coin.End = end;
            coin.Arc = 0.34f + (launched % 4) * 0.08f;
            coin.Age = -FarmMailboxPolicy.RecallDurationSeconds - launched * CoinInterval;
            coin.Active = true;
            _activeCoinCount++;
            launched++;
        }
    }

    private static Sprite CoinSprite()
    {
        if (_coinTexture != null && _coinSprite != null) return _coinSprite;
        if (_coinSprite != null) Object.Destroy(_coinSprite);
        if (_coinTexture != null) Object.Destroy(_coinTexture);

        const int size = 10;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x - 4.5f;
            float dy = y - 4.5f;
            float radiusSquared = dx * dx + dy * dy;
            if (radiusSquared > 23f) continue;
            pixels[y * size + x] = radiusSquared > 14f ? new Color32(163, 98, 25, 255)
                : dx < -0.5f && dy > 0.5f ? new Color32(255, 240, 161, 255)
                : new Color32(244, 182, 58, 255);
        }
        texture.SetPixels32(pixels);
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.Apply(false, true);
        _coinTexture = texture;
        _coinSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f), PixelsPerUnit, 0u, SpriteMeshType.FullRect);
        return _coinSprite;
    }

    private static void QueuePopup(Vector3 anchor, int deposited)
    {
        int slot = 0;
        for (int i = 0; i < Popups.Length; i++)
        {
            if (Popups[i].Label == null)
            {
                slot = i;
                _activePopupCount++;
                break;
            }
            if (Popups[i].Age > Popups[slot].Age) slot = i;
        }
        Popups[slot] = new Popup
        {
            Origin = anchor + new Vector3(0f, 1.48f, 0f),
            Label = "+" + deposited.ToString("N0"),
            Age = -FarmMailboxPolicy.RecallDurationSeconds,
        };
    }

    internal static void Tick(float dt)
    {
        if (!(dt > 0f) || !float.IsFinite(dt)) return;
        if (_activeCoinCount != 0)
        {
            for (int i = 0; i < Coins.Length; i++)
            {
                ref CoinFlight coin = ref Coins[i];
                if (!coin.Active) continue;
                coin.Age += dt;
                if (coin.Age < 0f) continue;
#if IL2CPP
                if (coin.Age >= CoinFlightSeconds || !Il2CppFastRead.IsLive(coin.Renderer)
                    || !Il2CppFastRead.IsLive(coin.Transform))
                {
                    if (Il2CppFastRead.IsLive(coin.Renderer)) Il2CppFastRead.RendererSetEnabled(coin.Renderer, false);
#else
                if (coin.Age >= CoinFlightSeconds || coin.Renderer == null || coin.Transform == null)
                {
                    if (coin.Renderer != null) coin.Renderer.enabled = false;
#endif
                    coin.Active = false;
                    _activeCoinCount--;
                    continue;
                }
                float t = coin.Age / CoinFlightSeconds;
#if IL2CPP
                Vector3 from = coin.Start, end = coin.End;
                Vector3 position = new(from.x + (end.x - from.x) * t,
                    from.y + (end.y - from.y) * t, from.z + (end.z - from.z) * t);
                position.y += 4f * coin.Arc * t * (1f - t);
                Il2CppFastRead.TransformSetPosition(coin.Transform, position);
                if (!Il2CppFastRead.RendererEnabled(coin.Renderer)) Il2CppFastRead.RendererSetEnabled(coin.Renderer, true);
#else
                Vector3 position = Vector3.LerpUnclamped(coin.Start, coin.End, t);
                position.y += 4f * coin.Arc * t * (1f - t);
                coin.Transform.position = position;
                if (!coin.Renderer.enabled) coin.Renderer.enabled = true;
#endif
            }
        }
        if (_activePopupCount == 0) return;
        for (int i = 0; i < Popups.Length; i++)
        {
            ref Popup popup = ref Popups[i];
            if (popup.Label == null) continue;
            popup.Age += dt;
            if (popup.Age < PopupSeconds) continue;
            popup = default;
            _activePopupCount--;
        }
    }

    internal static void DrawPopups()
    {
        if (_activePopupCount == 0) return;
        Event ev = Event.current;
#if IL2CPP
        if (ReferenceEquals(ev, null) || Il2CppFastRead.EventTypeOf(ev) != EventType.Repaint) return;
#else
        if (ev == null || ev.type != EventType.Repaint) return;
#endif
        Camera camera = Camera.main;
        if (camera == null) return;
        if (_popupStyle == null)
        {
            _popupStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
                fontSize = 15,
            };
            _popupStyle.normal.textColor = Color.white;
        }

#if IL2CPP
        Color previous = Il2CppFastRead.GuiColor;
        int screenHeight = Il2CppFastRead.ScreenHeight();
#else
        Color previous = GUI.color;
        int screenHeight = Screen.height;
#endif
        try
        {
            for (int i = 0; i < Popups.Length; i++)
            {
                ref Popup popup = ref Popups[i];
                if (popup.Label == null || popup.Age < 0f) continue;
                float t = popup.Age / PopupSeconds;
                var position = popup.Origin + new Vector3(0f, 0.75f * t, 0f);
                Vector3 screen = camera.WorldToScreenPoint(position);
                if (screen.z <= 0f || !camera.pixelRect.Contains(new Vector2(screen.x, screen.y))) continue;
#if IL2CPP
                float alpha = Il2CppFastRead.Clamp01F(2f - 2f * t);
#else
                float alpha = Mathf.Clamp01(2f - 2f * t);
#endif
                var rect = new Rect(screen.x - 80f, screenHeight - screen.y - 11f, 160f, 22f);
#if IL2CPP
                Il2CppFastRead.GuiColor = new Color(0.25f, 0.15f, 0.07f, alpha);
#else
                GUI.color = new Color(0.25f, 0.15f, 0.07f, alpha);
#endif
                Shadow(rect, -1f, 0f, popup.Label);
                Shadow(rect, 1f, 0f, popup.Label);
                Shadow(rect, 0f, -1f, popup.Label);
                Shadow(rect, 0f, 1f, popup.Label);
#if IL2CPP
                Il2CppFastRead.GuiColor = new Color(1f, 0.84f, 0.48f, alpha);
#else
                GUI.color = new Color(1f, 0.84f, 0.48f, alpha);
#endif
                GUI.Label(rect, popup.Label, _popupStyle);
            }
        }
        finally
        {
#if IL2CPP
            Il2CppFastRead.GuiColor = previous;
#else
            GUI.color = previous;
#endif
        }
    }

    private static void Shadow(Rect rect, float x, float y, string label)
    {
        rect.x += x;
        rect.y += y;
        GUI.Label(rect, label, _popupStyle);
    }

    internal static void Clear()
    {
        for (int i = 0; i < Coins.Length; i++)
        {
            Transform transform = Coins[i].Transform;
            if (transform != null)
            {
                transform.gameObject.SetActive(false);
                Object.Destroy(transform.gameObject);
            }
            Coins[i] = default;
        }
        Array.Clear(Popups, 0, Popups.Length);
        _activeCoinCount = 0;
        _activePopupCount = 0;
    }
}
#endif
