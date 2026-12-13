#if BIE && !ANDROID
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class HudUguiOverlay
{
    private static readonly Vector2 TopLeft = new(0f, 1f);
    private static GameObject _root;
    private static Canvas _canvas;
    private static Font _font;
    internal static Font SharedFont => _font;
    private static View _calendar, _population;
    private static bool _attemptedFont, _failed, _canvasShown;
    private static int _width, _height;
    private static readonly HashSet<long> VerifiedGlyphs = new();
    internal static bool IsActive => !ReferenceEquals(_canvas, null) && !_failed;

    // GUI.skin can only be queried during OnGUI. The first successful Sync takes ownership
    // of both HUDs together so that first-frame font discovery cannot cause a double draw.
    internal static void TryCaptureSkinFont()
    {
        if (_attemptedFont || _failed || (!CalendarHud.Visible && !PopulationHud.Visible)) return;
        _attemptedFont = true;
        try
        {
            Font font = GUI.skin?.font;
            if (!Il2CppFastRead.IsLive(font) || !font.dynamic)
                throw new InvalidOperationException("IMGUI skin has no dynamic font.");
            const string probe = "第天点春夏秋冬主城金库外墙人数骑士";
            EnsureFontBindings();
            RequestSkinCharacters(font, probe, 18);
            if (!VerifyGlyph(font, '天', 18) || !VerifyGlyph(font, '骑', 18))
                throw new InvalidOperationException("IMGUI skin font is missing Chinese glyphs.");
            _font = font;
        }
        catch (Exception error) { Fail(error); }
    }

#if MONO
    private static void EnsureFontBindings() { }

    private static void RequestSkinCharacters(Font font, string characters, int size)
        => font.RequestCharactersInTexture(characters, size, FontStyle.Normal);

    private static bool VerifyGlyph(Font font, char c, int size)
    {
        long key = ((long)size << 16) | c;
        if (VerifiedGlyphs.Contains(key)) return true;
        if (!font.GetCharacterInfo(c, out var info, size, FontStyle.Normal)) return false;
        if (info.advance <= 0 && info.glyphWidth == 0 && info.glyphHeight == 0) return false;
        VerifiedGlyphs.Add(key);
        return true;
    }
#else
    private static unsafe delegate* unmanaged[Cdecl]<IntPtr, FontCharacters*, int, FontStyle, void> _requestCharacters;
    private static unsafe delegate* unmanaged[Cdecl]<IntPtr, ushort, NativeCharacterInfo*, int, FontStyle, byte> _getCharacterInfo;
    private static bool _fontBindingsResolved;

    // All four desktop interops pass this pointer/length pair by address in
    // Font.RequestCharactersInTexture_Injected. Two assemblies expose the managed
    // wrapper type on 2.4.0, so describe the native argument here.
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct FontCharacters(IntPtr begin, int length)
    {
        internal readonly IntPtr Begin = begin;
        internal readonly int Length = length;
    }

    // Exact native UnityEngine.CharacterInfo layout (0x34 bytes; verified on UnityPlayer).
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCharacterInfo
    {
        internal int Index;
        internal Rect Uv;
        internal Rect Vert;
        internal float Width;
        internal int Size;
        internal FontStyle Style;
        internal byte Flipped;
    }

    private static unsafe void EnsureFontBindings()
    {
        if (_fontBindingsResolved) return;
        _requestCharacters = (delegate* unmanaged[Cdecl]<IntPtr, FontCharacters*, int, FontStyle, void>)
            UnityTimeRead.Resolve("UnityEngine.Font::RequestCharactersInTexture_Injected");
        _getCharacterInfo = (delegate* unmanaged[Cdecl]<IntPtr, ushort, NativeCharacterInfo*, int, FontStyle, byte>)
            UnityTimeRead.Resolve("UnityEngine.Font::GetCharacterInfo_Injected");
        _fontBindingsResolved = true;
    }

    private static unsafe void RequestSkinCharacters(Font font, string characters, int size)
    {
        // The unstripped public wrapper depends on Unity's span marshaller. Pin
        // the same UTF-16 input on the CLR side and use its exact Unity binding.
        IntPtr nativeFont = font.m_CachedPtr;
        if (nativeFont == IntPtr.Zero || _requestCharacters == null || _getCharacterInfo == null)
            throw new InvalidOperationException("HUD font prewarm binding unavailable.");
        fixed (char* pinned = characters)
        {
            var span = new FontCharacters((IntPtr)pinned, characters.Length);
            _requestCharacters(nativeFont, &span, size, FontStyle.Normal);
        }
    }

    private static unsafe bool VerifyGlyph(Font font, char c, int size)
    {
        long key = ((long)size << 16) | c;
        if (VerifiedGlyphs.Contains(key)) return true;
        IntPtr nativeFont = font.m_CachedPtr;
        if (nativeFont == IntPtr.Zero || _getCharacterInfo == null) return false;
        NativeCharacterInfo info = default;
        if (_getCharacterInfo(nativeFont, c, &info, size, FontStyle.Normal) == 0) return false;
        if (info.Width <= 0f && info.Uv.width == 0f && info.Uv.height == 0f) return false;
        VerifiedGlyphs.Add(key);
        return true;
    }

#endif

    internal static void Sync()
    {
        if (_failed || ReferenceEquals(_font, null)) return;
        try
        {
            if (!Il2CppFastRead.IsLive(_font))
                throw new InvalidOperationException("HUD font was destroyed.");
            if (ReferenceEquals(_canvas, null)) Create();
            if (!Il2CppFastRead.IsLive(_canvas) || !Il2CppFastRead.IsLive(_root)
                || !Il2CppFastRead.BehaviourEnabled(_canvas)
                || Il2CppFastRead.ActiveInHierarchy(_root) != _canvasShown
                || !_calendar.IsIntact(_canvasShown) || !_population.IsIntact(_canvasShown))
                throw new InvalidOperationException("HUD canvas or a child root was lost.");

            bool showCanvas = !ModPanel.IsShown;
            int width = showCanvas ? Il2CppFastRead.ScreenWidth() : _width;
            int height = showCanvas ? Il2CppFastRead.ScreenHeight() : _height;
            bool resized = width != _width || height != _height;
            _width = width;
            _height = height;
            bool calendarVisible = CalendarHud.Visible;
            bool populationVisible = PopulationHud.Visible;

            if (showCanvas && _calendar.NeedsPaint(calendarVisible, CalendarHud.Version, resized))
                CalendarHud.PaintOverlay(_calendar, width, height);
            if (showCanvas && _population.NeedsPaint(populationVisible, PopulationHud.Version, resized))
                PopulationHud.PaintOverlay(_population, width, height);
            _calendar.SetShown(calendarVisible);
            _population.SetShown(populationVisible);
            if (showCanvas != _canvasShown)
            {
                _root.SetActive(showCanvas);
                _canvasShown = showCanvas;
            }
        }
        catch (Exception error) { Fail(error); }
    }

    private static void Create()
    {
        _root = new GameObject("OhMyMods.Hud");
        _root.SetActive(false);
        _root.hideFlags = HideFlags.HideAndDontSave;
        Object.DontDestroyOnLoad(_root);
        _canvas = _root.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 100;
        _canvas.pixelPerfect = true;
        _calendar = new View(_root.transform, "CalendarRoot");
        _population = new View(_root.transform, "PopulationRoot");
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[HUD] uGUI overlay active; font=" + (_font != null ? _font.name : "null")); }
        catch { }
    }

    private static void Fail(Exception error)
    {
        _failed = true;
        Destroy();
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[HUD] IMGUI fallback: " + error.Message); }
        catch { }
    }

    internal static void Destroy()
    {
        // Hide synchronously. Object.Destroy alone would leave it visible until the end of frame.
        try { if (Il2CppFastRead.IsLive(_root)) _root.SetActive(false); }
        catch
        {
            try { if (Il2CppFastRead.IsLive(_canvas)) _canvas.enabled = false; } catch { }
        }
        try { if (Il2CppFastRead.IsLive(_root)) Object.Destroy(_root); } catch { }
        _canvas = null;
        _root = null;
        _calendar = _population = null;
        _font = null;
        _canvasShown = false;
        _attemptedFont = _failed;
        VerifiedGlyphs.Clear();
    }

    private static RectTransform AddRect(Transform parent, string name)
    {
        var types = new Il2CppReferenceArray<Il2CppSystem.Type>(1);
        types[0] = Il2CppType.Of<RectTransform>();
        var child = new GameObject(name, types);
        try
        {
            child.transform.SetParent(parent, false);
            child.hideFlags = HideFlags.HideAndDontSave;
            var rect = child.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = TopLeft;
            rect.anchoredPosition = Vector2.zero;
            return rect;
        }
        catch
        {
            try { Object.Destroy(child); } catch { }
            throw;
        }
    }

    internal sealed class View
    {
        private sealed class LabelElements
        {
            internal RectTransform Bounds;
            internal Text Text;
            internal Shadow Shadow;
            internal RectMask2D Clip;
            internal float ShadowPx;
        }
        private readonly RectTransform _rect;
        private readonly GameObject _object;
        private readonly List<LabelElements> _labels = new();
        private readonly List<RawImage> _images = new();
        private int _textCount, _imageCount;
        private long _version = -1;
        private bool _shown;
        private float _scale = 1f;

        internal View(Transform parent, string name)
        {
            _rect = AddRect(parent, name);
            _object = _rect.gameObject;
            _object.SetActive(false);
        }

        internal bool IsIntact(bool canvasShown)
            => Il2CppFastRead.IsLive(_rect) && Il2CppFastRead.IsLive(_object)
                && Il2CppFastRead.ActiveInHierarchy(_object) == (canvasShown && _shown)
                && (_textCount == 0 || Il2CppFastRead.IsLive(_labels[0].Text))
                && (_imageCount == 0 || Il2CppFastRead.IsLive(_images[0]));

        internal void SetShown(bool shown)
        {
            if (_shown == shown) return;
            _object.SetActive(shown);
            _shown = shown;
        }

        internal bool NeedsPaint(bool visible, long version, bool resized)
        {
            if (!visible)
            {
                _version = -1;
                return false;
            }
            if (_version == version && !resized) return false;
            _version = version;
            return true;
        }

        internal void Begin(float scale)
        {
            _textCount = _imageCount = 0;
            // Keep localScale at 1 so uGUI Text rasterizes glyphs at native screen pixel size
            // instead of bilinearly upscaling small bitmap glyphs on high-DPI displays.
            _scale = scale > 0f && float.IsFinite(scale) ? scale : 1f;
        }

        internal void Label(float x, float y, float width, float height, string value, int size, Color tint)
        {
            if (width <= 0f || height <= 0f) return;
            value ??= "";
            int pixelSize = Math.Max(1, (int)MathF.Round(size * _scale));
            bool needRequest = false;
            foreach (char c in value)
            {
                if (char.IsWhiteSpace(c)) continue;
                if (!VerifiedGlyphs.Contains(((long)pixelSize << 16) | c)) { needRequest = true; break; }
            }
            if (needRequest)
            {
                if (VerifiedGlyphs.Count > 2048) VerifiedGlyphs.Clear();
                RequestSkinCharacters(_font, value, pixelSize);
                foreach (char c in value)
                {
                    if (char.IsWhiteSpace(c)) continue;
                    if (!VerifyGlyph(_font, c, pixelSize))
                        throw new InvalidOperationException("HUD skin font cannot render a label.");
                }
            }
            if (_textCount == _labels.Count)
            {
                var bounds = AddRect(_rect, "LabelBounds");
                var rect = AddRect(bounds, "Label");
                var text = rect.gameObject.AddComponent<Text>();
                text.font = _font;
                text.alignment = TextAnchor.MiddleLeft;
                text.alignByGeometry = false;
                text.horizontalOverflow = HorizontalWrapMode.Overflow;
                text.verticalOverflow = VerticalWrapMode.Overflow;
                text.supportRichText = false;
                text.raycastTarget = false;
                var shadow = rect.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.55f);
                shadow.useGraphicAlpha = false;
                _labels.Add(new LabelElements { Bounds = bounds, Text = text, Shadow = shadow });
            }
            var label = _labels[_textCount++];
            float px = MathF.Round(x * _scale);
            float py = MathF.Round(y * _scale);
            float pw = MathF.Max(1f, MathF.Round(width * _scale));
            float ph = MathF.Max(1f, MathF.Round(height * _scale));
            float shadowPx = MathF.Max(1f, MathF.Round(_scale));
            Place(label.Bounds, px, py, pw + shadowPx, ph + shadowPx);
            label.Text.rectTransform.sizeDelta = new Vector2(pw, ph);
            label.Text.fontSize = pixelSize;
            label.Text.color = tint;
            label.Text.text = value;
            if (label.ShadowPx != shadowPx)
            {
                label.Shadow.effectDistance = new Vector2(shadowPx, -shadowPx);
                label.ShadowPx = shadowPx;
            }
            // The ordinary single-line labels need no mask. An overflowing value (for
            // example, an unusually long population count) keeps the IMGUI column clip.
            bool overflow = label.Text.preferredWidth > pw;
            if (overflow && ReferenceEquals(label.Clip, null))
                label.Clip = label.Bounds.gameObject.AddComponent<RectMask2D>();
            if (!ReferenceEquals(label.Clip, null) && Il2CppFastRead.BehaviourEnabled(label.Clip) != overflow)
                label.Clip.enabled = overflow;
            label.Bounds.gameObject.SetActive(true);
        }

        internal void Image(float x, float y, float width, float height, Texture texture, Color tint)
        {
            if (width <= 0f || height <= 0f) return;
            if (!Il2CppFastRead.IsLive(texture)) throw new InvalidOperationException("HUD texture was destroyed.");
            if (_imageCount == _images.Count)
            {
                var rect = AddRect(_rect, "Image");
                var image = rect.gameObject.AddComponent<RawImage>();
                image.raycastTarget = false;
                _images.Add(image);
            }
            var graphic = _images[_imageCount++];
            float px = MathF.Round(x * _scale);
            float py = MathF.Round(y * _scale);
            float pw = MathF.Max(1f, MathF.Round(width * _scale));
            float ph = MathF.Max(1f, MathF.Round(height * _scale));
            Place(graphic.rectTransform, px, py, pw, ph);
            graphic.texture = texture;
            graphic.color = tint;
            graphic.gameObject.SetActive(true);
        }

        internal void End()
        {
            for (int i = _textCount; i < _labels.Count; i++) _labels[i].Bounds.gameObject.SetActive(false);
            for (int i = _imageCount; i < _images.Count; i++) _images[i].gameObject.SetActive(false);
        }

        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }
    }
}
#endif
