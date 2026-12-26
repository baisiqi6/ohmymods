using System;
using KingdomEnhancedMod;
using UnityEngine;
using Season = Il2Cpp.Season;

namespace OhMyMods.AndroidProbe;

internal static class PatchUI_MobileCalendarHud
{
    private const float Height = 54f;
    private const int IconSize = 16;
    private static readonly Color Gold = new(.93f, .78f, .47f);
    private static readonly Color Ivory = new(.95f, .92f, .84f);
    private static readonly Color GemTint = new(.55f, .80f, .87f);
    private static readonly Color Muted = new(.68f, .62f, .52f);
    private static readonly Color Shadow = new(0f, 0f, 0f, .55f);
    private static readonly Color Track = new(1f, 1f, 1f, .12f);
    private static readonly Color[] SeasonColors =
    {
        new(.55f, .75f, .58f), new(.85f, .70f, .42f),
        new(.82f, .56f, .38f), new(.58f, .72f, .85f)
    };
    private static readonly CachedLabel DayLabel = new(), HourLabel = new(), SeasonLabel = new(),
        BankLabel = new(), NextLabel = new(), BankCaptionLabel = new(), GemValueLabel = new(),
        GemCaptionLabel = new(), WallValueLabel = new(), WallCaptionLabel = new();
    private static readonly Texture2D[] Icons = new Texture2D[8];
    private static Texture2D white;
    private static GUIStyle style;

    internal static void Draw(FloatLayout layout, in MobileCalendar.Display display)
    {
        if (Event.current == null || Event.current.type != EventType.Repaint) return;
        float baseWidth = display.ShowBank ? 816f : 650f;
        float safeWidth = layout.SafeRight - layout.SafeLeft;
        float scale = Math.Min(layout.Scale, Math.Max(0f, safeWidth - 24f) / baseWidth);
        float y = layout.SafeTop + 8f * scale;
        if (scale <= .1f || y + Height * scale > layout.SafeBottom) return;
        float x = layout.SafeLeft + (safeWidth - baseWidth * scale) * .5f;

        EnsureTextures();
        style ??= CreateStyle();
        Color color = GUI.color, contentColor = GUI.contentColor;
        try
        {
            GUI.color = Color.white;
            Text(14, 6, 96, 22, DayLabel, display.Day, 18, Gold);
            Picture(4, 112, 7, Muted);
            Text(134, 6, 50, 22, HourLabel, display.Hour, 17, Ivory);

            int season = SeasonIndex(display.CurrentSeason);
            Color currentColor = season >= 0 ? SeasonColors[season] : Muted;
            if (season >= 0) Picture(season, 196, 8, currentColor);
            Text(218, 6, 158, 22, SeasonLabel, display.Season, 17, currentColor);
            if (display.ShowBank)
            {
                Picture(6, 400, 8, Gold);
                Text(424, 6, 114, 22, BankLabel, display.Bank, 17, Gold);
                Text(400, 31, 132, 20, BankCaptionLabel, "主城金库", 12, Muted);
            }

            Text(14, 31, 205, 20, NextLabel, display.Next, 12, Ivory);
            DrawImage(236, 39, 136, 3, white, Track);
            if (display.HasNextSeason)
                DrawImage(236, 39, 136 * Math.Clamp(display.Progress, 0f, 1f), 3, white, currentColor);

            float gemX = baseWidth - 264f;
            Picture(7, gemX, 8, GemTint);
            Text(gemX + 24, 6, 108, 22, GemValueLabel, display.Gems, 17, GemTint);
            Text(gemX, 31, 132, 20, GemCaptionLabel, PatchUI_CalendarGems.CaptionText, 12, Ivory);

            float wallX = baseWidth - 132f;
            Text(wallX + 14, 6, 104, 22, WallValueLabel, display.Wall, 17, Gold);
            Text(wallX + 14, 31, 104, 20, WallCaptionLabel, "外墙耐久上限", 12, Muted);
        }
        finally
        {
            GUI.color = color;
            GUI.contentColor = contentColor;
        }

        void Text(float left, float top, float width, float height, CachedLabel label, string value, int size, Color tint)
            => DrawLabel(x + left * scale, y + top * scale, width * scale, height * scale, label, value, size * scale, scale, tint);

        void Picture(int index, float left, float top, Color tint)
            => DrawImage(left, top, IconSize, IconSize, Icons[index], tint);

        void DrawImage(float left, float top, float width, float height, Texture2D texture, Color tint)
        {
            GUI.contentColor = Color.white;
            GUI.color = tint;
            ImGuiCompat.DrawTexture(new Rect(x + left * scale, y + top * scale, width * scale, height * scale), texture);
            GUI.color = Color.white;
        }
    }

    private static GUIStyle CreateStyle()
    {
        var label = new GUIStyle(GUI.skin.label);
        label.alignment = TextAnchor.MiddleLeft;
        label.fontStyle = FontStyle.Normal;
        label.normal.textColor = Color.white;
        label.wordWrap = false;
        ModPanelStyles.WriteOffset(label.padding, 0, 0, 0, 0);
        ModPanelStyles.WriteOffset(label.margin, 0, 0, 0, 0);
        return label;
    }

    private static void DrawLabel(float x, float y, float width, float height, CachedLabel label,
        string value, float size, float scale, Color tint)
    {
        GUIContent content = label.Resolve(value);
        style.fontSize = FitSize(size, width - 4f * scale, label.Units);
        GUI.contentColor = Shadow;
        GUI.Label(new Rect(x + 1f, y + 1f, width, height), content, style);
        GUI.contentColor = tint;
        GUI.Label(new Rect(x, y, width, height), content, style);
    }

    private static int FitSize(float size, float width, float units)
        => Math.Max(1, (int)Math.Min(size, width / Math.Max(1f, units)));

    private sealed class CachedLabel
    {
        private string text;
        private GUIContent content;
        internal float Units { get; private set; }

        internal GUIContent Resolve(string value)
        {
            if (content != null && ReferenceEquals(text, value)) return content;
            if (content == null || !string.Equals(text, value, StringComparison.Ordinal))
            {
                if (content == null) content = new GUIContent(value);
                else content.text = value;
                float units = 0f;
                foreach (char c in value) units += c > 127 ? 1f : c == ' ' ? .3f : .65f;
                Units = units;
            }
            text = value;
            return content;
        }
    }

    private static int SeasonIndex(Season season) => season switch
    {
        Season.Spring => 0, Season.Summer => 1, Season.Autumn => 2, Season.Winter => 3, _ => -1
    };

    private static void EnsureTextures()
    {
        if (white == null) white = MakeTexture(1, new[] { new Color32(255, 255, 255, 255) });
        for (int index = 0; index < Icons.Length; index++)
        {
            if (Icons[index] != null) continue;
            var pixels = new Color32[IconSize * IconSize];
            for (int y = 0; y < IconSize; y++)
                for (int x = 0; x < IconSize; x++)
                    if (IconShape(index, (x + .5f) / IconSize, (y + .5f) / IconSize))
                        pixels[y * IconSize + x] = new Color32(255, 255, 255, 255);
            Icons[index] = MakeTexture(IconSize, pixels);
        }
    }

    private static Texture2D MakeTexture(int size, Color32[] pixels)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        try
        {
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Point;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }
        catch
        {
            UnityEngine.Object.Destroy(texture);
            throw;
        }
    }

    internal static void Release()
    {
        Destroy(ref white);
        for (int i = 0; i < Icons.Length; i++) Destroy(ref Icons[i]);
    }

    private static void Destroy(ref Texture2D texture)
    {
        if (texture != null) UnityEngine.Object.Destroy(texture);
        texture = null;
    }

    // 复用 PC CalendarHud 的二值像素轮廓。
    private static bool IconShape(int index, float x, float y)
    {
        float dx = x - 0.5f, dy = y - 0.5f;
        float radius = Mathf.Sqrt(dx * dx + dy * dy);
        if (index == 0) // Spring: two leaves opening above a stem.
            return Segment(x, y, 0.50f, 0.16f, 0.50f, 0.63f, 0.034f)
                || Leaf(x, y, 0.33f, 0.58f, -0.65f, 0.24f, 0.115f)
                || Leaf(x, y, 0.65f, 0.71f, 0.65f, 0.25f, 0.115f);
        if (index == 1) // Summer: filled sun with eight separated rays.
        {
            if (radius < 0.205f) return true;
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4;
                if (Segment(x, y, 0.5f + Mathf.Cos(a) * 0.29f, 0.5f + Mathf.Sin(a) * 0.29f,
                    0.5f + Mathf.Cos(a) * 0.40f, 0.5f + Mathf.Sin(a) * 0.40f, 0.027f)) return true;
            }
            return false;
        }
        if (index == 2) // Autumn: pointed leaf with a cut-out central vein.
        {
            bool leaf = Leaf(x, y, 0.55f, 0.56f, 0.78f, 0.38f, 0.20f);
            bool vein = Segment(x, y, 0.36f, 0.37f, 0.74f, 0.74f, 0.021f);
            return (leaf && !vein) || Segment(x, y, 0.20f, 0.19f, 0.37f, 0.36f, 0.027f);
        }
        if (index == 3) // Winter: six-armed branched snow crystal.
        {
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.PI / 3, c = Mathf.Cos(a), s = Mathf.Sin(a);
                if (Segment(x, y, 0.5f, 0.5f, 0.5f + c * 0.4f, 0.5f + s * 0.4f, 0.023f)) return true;
                for (int side = -1; side <= 1; side += 2)
                    if (Segment(x, y, 0.5f + c * 0.24f, 0.5f + s * 0.24f,
                        0.5f + c * 0.32f - s * 0.10f * side, 0.5f + s * 0.32f + c * 0.10f * side, 0.020f)) return true;
            }
            return false;
        }
        if (index == 4) // Clock, intentionally no minute readout.
            return Mathf.Abs(radius - 0.37f) < 0.029f
                || Segment(x, y, 0.5f, 0.5f, 0.5f, 0.75f, 0.031f)
                || Segment(x, y, 0.5f, 0.5f, 0.69f, 0.42f, 0.031f);
        if (index == 5) // Arrow pointing at the upcoming season.
            return Segment(x, y, 0.18f, 0.5f, 0.80f, 0.5f, 0.04f)
                || Segment(x, y, 0.56f, 0.73f, 0.80f, 0.5f, 0.04f)
                || Segment(x, y, 0.56f, 0.27f, 0.80f, 0.5f, 0.04f);
        if (index == 7) // Diamond silhouette with a small facet gap, aligned to the existing binary icon set.
        {
            float diamond = Mathf.Abs(dx) / 0.32f + Mathf.Abs(dy) / 0.42f;
            return diamond <= 1f && !(Mathf.Abs(dy - 0.08f) < 0.035f && Mathf.Abs(dx) < 0.20f);
        }
        // index 6: coin — thick ring with a solid core, stays legible at HUD icon size.
        return Mathf.Abs(radius - 0.34f) < 0.085f || radius < 0.12f;
    }

    private static bool Leaf(float x, float y, float cx, float cy, float angle, float length, float width)
    {
        float dx = x - cx, dy = y - cy;
        float u = dx * Mathf.Cos(angle) + dy * Mathf.Sin(angle);
        float v = -dx * Mathf.Sin(angle) + dy * Mathf.Cos(angle);
        float t = Mathf.Abs(u) / length;
        return t < 1f && Mathf.Abs(v) < width * (1f - t * t);
    }

    private static bool Segment(float x, float y, float ax, float ay, float bx, float by, float width)
    {
        float dx = bx - ax, dy = by - ay;
        float t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy));
        float px = x - ax - t * dx, py = y - ay - t * dy;
        return px * px + py * py <= width * width;
    }
}
