using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

internal enum ModPanelThemeMode { Campfire, Moonlit }

internal enum ModPanelIcon
{
    Castle, Hat, Island, Swords, Gem, Sack, Hand, Bow, Helmet, Mask, Ruler, Crown, Horse, Hammer, Coin, Tree, Spark, Back, Lock, Sun, Moon
}

internal sealed class ModPanelPalette
{
    internal readonly Color Outline;
    internal readonly Color Panel;
    internal readonly Color PanelHi;
    internal readonly Color PanelSh;
    internal readonly Color Dash;
    internal readonly Color Orange;
    internal readonly Color OrangeHi;
    internal readonly Color OrangeSh;
    internal readonly Color Cream;
    internal readonly Color Section;
    internal readonly Color Muted;
    internal readonly Color Slot;
    internal readonly Color Plank;
    internal readonly Color PlankHi;
    internal readonly Color RowHover;
    internal readonly Color Disabled;
    internal readonly Color TileOn;
    internal readonly Color TileOff;
    internal readonly Color BackTile;
    internal readonly Color Parchment;
    internal readonly Color ParchmentHi;
    internal readonly Color ParchmentSh;
    internal readonly Color ParchmentInk;

    internal ModPanelPalette(ModPanelThemeMode mode)
    {
        bool moon = mode == ModPanelThemeMode.Moonlit;
        Outline = Hex(moon ? 0x130F18 : 0x1A0F0D);
        Panel = Hex(moon ? 0x2B2433 : 0x4A2B28);
        PanelHi = Hex(moon ? 0x3E344A : 0x5C3631);
        PanelSh = Hex(moon ? 0x1B1622 : 0x2E1A18);
        Dash = Hex(0xC8622A);
        Orange = Hex(0xE07A2E);
        OrangeHi = Hex(0xF5A050);
        OrangeSh = Hex(0x924214);
        Cream = Hex(0xF3E6D0);
        Section = Hex(0xD98A6A);
        Muted = Hex(moon ? 0xA89CB8 : 0x9A7A68);
        Slot = Hex(moon ? 0x1C1824 : 0x23202A);
        Plank = Hex(moon ? 0x221C2A : 0x3A2621);
        PlankHi = Hex(moon ? 0x352C40 : 0x4F342D);
        RowHover = Hex(moon ? 0x362D42 : 0x58342E);
        Disabled = Hex(moon ? 0x463C52 : 0x5A4636);
        TileOn = Hex(moon ? 0x342B40 : 0x3D221F);
        TileOff = Hex(moon ? 0x251F2E : 0x361F1D);
        BackTile = Hex(moon ? 0x592630 : 0x6B2922);
        Parchment = Hex(0xE6D5B4);
        ParchmentHi = Hex(0xF3E7CE);
        ParchmentSh = Hex(0xB99F74);
        ParchmentInk = Hex(0x2C1B14);
    }

    private static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f,
        ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
}

// Each theme owns its textures. Styles creates a theme only the first time it is selected.
internal sealed class ModPanelPixelAssets : IDisposable
{
    internal readonly ModPanelPalette Palette;
    internal readonly Texture2D Outline;
    internal readonly Texture2D Panel;
    internal readonly Texture2D PanelHi;
    internal readonly Texture2D PanelSh;
    internal readonly Texture2D Dash;
    internal readonly Texture2D Orange;
    internal readonly Texture2D OrangeHi;
    internal readonly Texture2D OrangeSh;
    internal readonly Texture2D Slot;
    internal readonly Texture2D Plank;
    internal readonly Texture2D PlankHi;
    internal readonly Texture2D RowHover;
    internal readonly Texture2D Disabled;
    internal readonly Texture2D TileOn;
    internal readonly Texture2D TileOff;
    internal readonly Texture2D BackTile;
    internal readonly Texture2D Parchment;
    internal readonly Texture2D ParchmentHi;
    internal readonly Texture2D ParchmentSh;
    internal readonly Texture2D CornerTL, CornerTR, CornerBL, CornerBR, DashHorizontal, DashVertical;
#if !ANDROID
    internal readonly Texture2D FlagThumb, Transparent;
#endif
    private readonly List<Texture2D> owned = new();
    private readonly Texture2D[,] icons = new Texture2D[IconRows.Length, 2];

    internal ModPanelPixelAssets(ModPanelThemeMode mode)
    {
        Palette = new ModPanelPalette(mode);
        try
        {
            Outline = Solid(Palette.Outline);
            Panel = Solid(Palette.Panel);
            PanelHi = Solid(Palette.PanelHi);
            PanelSh = Solid(Palette.PanelSh);
            Dash = Solid(Palette.Dash);
            Orange = Solid(Palette.Orange);
            OrangeHi = Solid(Palette.OrangeHi);
            OrangeSh = Solid(Palette.OrangeSh);
            Slot = Solid(Palette.Slot);
            Plank = Solid(Palette.Plank);
            PlankHi = Solid(Palette.PlankHi);
            RowHover = Solid(Palette.RowHover);
            Disabled = Solid(Palette.Disabled);
            TileOn = Solid(Palette.TileOn);
            TileOff = Solid(Palette.TileOff);
            BackTile = Solid(Palette.BackTile);
            Parchment = Solid(Palette.Parchment);
            ParchmentHi = Solid(Palette.ParchmentHi);
            ParchmentSh = Solid(Palette.ParchmentSh);
            CornerTL = Corner(false, false);
            CornerTR = Corner(true, false);
            CornerBL = Corner(false, true);
            CornerBR = Corner(true, true);
            DashHorizontal = Texture(64, 2, (x, y) => x % 4 < 2 ? Palette.Dash : Color.clear);
            DashVertical = Texture(2, 64, (x, y) => y % 4 < 2 ? Palette.Dash : Color.clear);
            for (int i = 0; i < IconRows.Length; i++)
            {
                string[] rows = IconRows[i];
                icons[i, 0] = Texture(12, 12, (x, y) => IconColor(rows[y][x], false));
                icons[i, 1] = Texture(12, 12, (x, y) => IconColor(rows[y][x], true));
            }
#if !ANDROID
            Transparent = Solid(Color.clear);
            FlagThumb = Texture(12, 18, (x, y) =>
            {
                int tail = Math.Min(x, 11 - x);
                if (y >= 18 - tail) return Color.clear;
                if (x == 0 || x == 11 || y == 0 || y == 17 - tail) return Palette.Outline;
                return y < 3 ? Palette.OrangeHi : y >= 15 - tail ? Palette.OrangeSh : Palette.Orange;
            });
#endif
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal Texture2D Icon(ModPanelIcon icon, bool active = false) => icons[(int)icon, active ? 1 : 0];

    private Color IconColor(char pixel, bool active) => pixel switch
    {
        'D' => Palette.Outline,
        'C' => active ? Palette.Outline : Palette.Cream,
        'O' or 'G' => active ? Palette.Cream : Palette.Orange,
        _ => Color.clear,
    };

    private Texture2D Corner(bool right, bool bottom) => Texture(8, 8, (x, y) =>
    {
        int u = right ? 7 - x : x, v = bottom ? 7 - y : y;
        if (u < 2 && v < 4 || u < 4 && v < 2) return Color.clear;
        if (u < 2 || v < 2 || u < 4 && v < 4) return Palette.Outline;
        if (v < 4) return bottom ? Palette.PanelSh : Palette.PanelHi;
        if (u < 4) return right ? Palette.PanelSh : Palette.PanelHi;
        return Palette.Panel;
    });

    private Texture2D Solid(Color color) => Texture(1, 1, (x, y) => color);

    private Texture2D Texture(int width, int height, Func<int, int, Color> pixel)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        owned.Add(texture);
        texture.hideFlags = HideFlags.HideAndDontSave;
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                texture.SetPixel(x, height - 1 - y, pixel(x, y));
        texture.Apply();
        return texture;
    }

    public void Dispose()
    {
        foreach (Texture2D texture in owned)
            if (texture != null) UnityEngine.Object.Destroy(texture);
        owned.Clear();
    }

    // Top-to-bottom matrices from the approved pixel icon sheet.
    private static readonly string[][] IconRows =
    {
        new[] // Castle
        {
            ".DD..DD..DD.", ".DO..DO..DO.", ".DDDDDDDDDD.",
            "..DCCCCCCCD.", "..DCOCCCOGD.", "..DCCCCCCCD.",
            "..DCCDDDCCD.", "..DCCDODCCD.", "..DCCDODCCD.",
            ".DDCCDODCCDD", ".DCCCCCCCCD.", ".DDDDDDDDDD.",
        },
        new[] // Hat
        {
            "....DDDD....", "...DCCCCD...", "..DCCOOCCD..",
            "..DCCCCCCCD.", ".DCCCCCCCCD.", "DDDOOOOOODDD",
            "DCCCCCCCCCCD", ".DDDDDDDDDD.", "...DCCCCD...",
            "..DCOCCOCD..", "...DCCCCD...", "....DDDD....",
        },
        new[] // Island
        {
            ".....DD.....", "....DOOD....", "...DOOOOD...",
            "....DGGD....", ".....DD.....", "...DDDDDD...",
            "..DCCCCCCD..", ".DCCCCCCCCD.", "DDDDDDDDDDDD",
            ".DCOCCOOCOD.", "..DCCCCCCCD.", "...DDDDDD...",
        },
        new[] // Swords
        {
            ".DD......DD.", "DCOD....DOCD", ".DCOD..DOCD.",
            "..DCODDOCD..", "...DCOOCD...", "....DOOD....",
            "...DOCCOD...", "..DCO..OCD..", ".DDO....ODD.",
            "DOOD....DOOD", ".DD......DD.", "............",
        },
        new[] // Gem
        {
            "....DDDD....", "...DOOOOD...", "..DOCCCOOD..",
            ".DOCOOOCOOD.", "DOCCOOOOOOCD", "DOOOOOOOOOOD",
            ".DOOOOOOOOD.", "..DOOOOOOD..", "...DOOOOD...",
            "....DOOD....", ".....DD.....", "............",
        },
        new[] // Sack
        {
            "....DDDD....", "...DCCCCD...", "....DOOD....",
            "...DDDDDD...", "..DCCCCCCCD.", ".DCCCOOOCCD.",
            ".DCCOCCCOCD.", ".DCCCOOOCCD.", ".DCCCCCCCCD.",
            "..DCCCCCCCD.", "...DDDDDD...", "............",
        },
        new[] // Hand
        {
            "....DD.DD...", "...DCCDCCD..", "..DDCCDCCD..",
            ".DCCDCCDCCD.", ".DCCCCCCCCD.", "DDCCCCCCCCD.",
            "DOCOCCCCCCCD", ".DOCCCCCCCD.", "..DCCCCCCCD.",
            "...DOOOOOD..", "...DDDDDDD..", "............",
        },
        new[] // Bow
        {
            "....DDDD....", "...DOOOOD...", "..DOD..DCD..",
            ".DOD...DCD..", ".DOD..DCD...", "DCCCCCCCCOOD",
            ".DOD..DCD...", ".DOD...DCD..", "..DOD..DCD..",
            "...DOOOOD...", "....DDDD....", "............",
        },
        new[] // Helmet
        {
            "....DDDD....", "...DOOOOD...", "..DCCCCCCCD.",
            ".DCCCCCCCCD.", ".DCCDDDDCCD.", ".DCCDOODCCD.",
            ".DCCCCCCCCD.", ".DCCD..DCCD.", ".DCCD..DCCD.",
            "..DD....DD..", "............", "............",
        },
        new[] // Mask
        {
            ".DD......DD.", "DOOD....DOOD", ".DDODDDDDODD",
            "..DCCCCCCCD.", ".DCCDDDDCCD.", ".DCODCCDOCD.",
            ".DCCCCCCCCD.", "..DCODDOCD..", "..DDCCCCDD..",
            "...DDCCDD...", "....DDDD....", "............",
        },
        new[] // Ruler
        {
            "........DDD.", ".......DCOD.", "......DCOCD.",
            ".....DCOCD..", "....DCOCD...", "...DCOCD....",
            "..DCOCD.....", ".DCOCD......", "DCOCD.......",
            "DOCD........", "DDD.........", "............",
        },
        new[] // Crown
        {
            "............", ".DD..DD..DD.", "DOODDOODDOOD",
            "DOOOOOOOOOOD", "DOCCOOOCCOOD", "DOOOOOOOOOOD",
            ".DOOOOOOOOD.", ".DCCCCCCCCD.", ".DDDDDDDDDD.",
            "............", "............", "............",
        },
        new[] // Horse
        {
            "......DDDD..", ".....DCCCCD.", "....DCOCCCD.",
            "...DCCCCCCCD", "..DCCCCCDDD.", "..DCCCCD....",
            ".DCCCCCCCD..", ".DCCCCCCCCD.", ".DCD....DCD.",
            ".DCD....DCD.", "..DD....DD..", "............",
        },
        new[] // Hammer
        {
            "..DDDDDDDD..", ".DCCCCCCCCD.", ".DOOOOOOOOD.",
            "..DDDDDDDD..", ".....DD.....", ".....DO.....",
            ".....DO.....", ".....DO.....", ".....DO.....",
            ".....DO.....", ".....DD.....", "............",
        },
        new[] // Coin
        {
            "...DDDDDD...", "..DOOOOOOD..", ".DOCCOOOCOD.",
            ".DOCO..OCOD.", ".DOCO..OCOD.", ".DOCO..OCOD.",
            ".DOCCOOOCOD.", "..DOOOOOOD..", "...DDDDDD...",
            "............", "............", "............",
        },
        new[] // Tree
        {
            "....DDDD....", "...DCCCCD...", "..DCCCCCCCD.",
            ".DCCCCCCCCD.", "..DCCCCCCCD.", ".DCCCCCCCCD.",
            "DCCCCCCCCCCD", ".DDDDDDDDDD.", "....DOOD....",
            "....DOOD....", "...DDDDDD...", "............",
        },
        new[] // Spark
        {
            ".....DD.....", "....DOOD....", "....DOOD....",
            ".DD.DCCD.DD.", "DOODCCCCDOOD", ".DDCCCCCCDD.",
            "DOODCCCCDOOD", ".DD.DCCD.DD.", "....DOOD....",
            "....DOOD....", ".....DD.....", "............",
        },
        new[] // Back
        {
            ".....DD.....", "....DCCD....", "...DCCD.....",
            "..DCCDDDDDD.", ".DCCCCCCCCD.", "DCCCCCCCCCCD",
            ".DCCCCCCCCD.", "..DCCDDDDDD.", "...DCCD.....",
            "....DCCD....", ".....DD.....", "............",
        },
        new[] // Lock
        {
            "...DDDDDD...", "..DCCCCCCCD.", "..DCD..DCD..",
            "..DCD..DCD..", ".DDDDDDDDDD.", ".DCCCCCCCCD.",
            ".DCCCDDCCCD.", ".DCCCDDCCCD.", ".DCCCCCCCCD.",
            ".DDDDDDDDDD.", "............", "............",
        },
        new[] // Sun
        {
            ".....OO.....", "..O..OO..O..", "...O....O...",
            "....DDDD....", "...DOOOOD...", "OODDOOOODDOO",
            "OODDOOOODDOO", "...DOOOOD...", "....DDDD....",
            "...O....O...", "..O..OO..O..", ".....OO.....",
        },
        new[] // Moon
        {
            "....DDDD....", "...DCCCD....", "..DCCCD.....",
            ".DCCCD......", ".DCCCD......", ".DCCCD....D.",
            ".DCCCCDDDDCD", ".DCCCCCCCCCD", "..DCCCCCCCD.",
            "...DCCCCCD..", "....DDDDD...", "............",
        },
    };
}

// Pixel art is drawn at its native size (or an integer multiple). Only solid bands stretch.
internal readonly struct ModPanelPixelDraw
{
    private readonly ModPanelStyles styles;
    private ModPanelPixelAssets A => styles.Assets;
#if ANDROID
    private readonly Vector2 origin;
    private readonly Rect clip;

    internal ModPanelPixelDraw(ModPanelStyles styles, Vector2 origin, Rect clip)
    {
        this.styles = styles;
        this.origin = origin;
        this.clip = clip;
    }
#else
    internal ModPanelPixelDraw(ModPanelStyles styles) => this.styles = styles;
#endif

    internal static void DrawSteppedPanel(Rect rect, ModPanelStyles styles,
#if ANDROID
        Vector2 origin, Rect clip,
#endif
        bool dashed = true)
#if ANDROID
        => new ModPanelPixelDraw(styles, origin, clip).DrawSteppedPanel(rect, dashed);
#else
        => new ModPanelPixelDraw(styles).DrawSteppedPanel(rect, dashed);
#endif

    internal static void DrawPlank(Rect rect, ModPanelStyles styles,
#if ANDROID
        Vector2 origin, Rect clip,
#endif
        bool active, float bridgeRight = 0)
#if ANDROID
        => new ModPanelPixelDraw(styles, origin, clip).DrawPlank(rect, active, bridgeRight);
#else
        => new ModPanelPixelDraw(styles).DrawPlank(rect, active, bridgeRight);
#endif

    internal static void DrawToggleSquare(Rect rect, ModPanelStyles styles,
#if ANDROID
        Vector2 origin, Rect clip,
#endif
        bool enabled, bool locked = false)
#if ANDROID
        => new ModPanelPixelDraw(styles, origin, clip).DrawToggleSquare(rect, enabled, locked);
#else
        => new ModPanelPixelDraw(styles).DrawToggleSquare(rect, enabled, locked);
#endif

    internal static void DrawParchmentStrip(Rect rect, ModPanelStyles styles,
#if ANDROID
        Vector2 origin, Rect clip,
#endif
        string text)
#if ANDROID
        => new ModPanelPixelDraw(styles, origin, clip).DrawParchmentStrip(rect, text);
#else
        => new ModPanelPixelDraw(styles).DrawParchmentStrip(rect, text);
#endif

    internal static void DrawSectionHeader(Rect rect, ModPanelStyles styles,
#if ANDROID
        Vector2 origin, Rect clip,
#endif
        string text)
#if ANDROID
        => new ModPanelPixelDraw(styles, origin, clip).DrawSectionHeader(rect, text);
#else
        => new ModPanelPixelDraw(styles).DrawSectionHeader(rect, text);
#endif

    internal static void DrawIcon(ModPanelIcon icon, float x, float y, ModPanelStyles styles,
#if ANDROID
        Vector2 origin, Rect clip,
#endif
        int scale = 1, bool active = false)
#if ANDROID
        => new ModPanelPixelDraw(styles, origin, clip).DrawIcon(icon, x, y, scale, active);
#else
        => new ModPanelPixelDraw(styles).DrawIcon(icon, x, y, scale, active);
#endif

#if ANDROID
    internal static void DrawTouchTile(Rect rect, ModPanelStyles styles, Vector2 origin, Rect clip,
        bool active, bool back = false)
        => new ModPanelPixelDraw(styles, origin, clip).DrawTouchTile(rect, active, back);

    internal static void DrawStepperFrame(Rect rect, ModPanelStyles styles, Vector2 origin, Rect clip,
        bool locked = false)
        => new ModPanelPixelDraw(styles, origin, clip).DrawStepperFrame(rect, locked);
#endif

    internal void Solid(Rect rect, Texture2D texture)
    {
        if (rect.width <= 0 || rect.height <= 0) return;
#if ANDROID
        ImGuiCompat.DrawSolidTexture(rect, texture, origin, clip);
#else
        ImGuiCompat.DrawTexture(rect, texture);
#endif
    }

    private void Image(Rect rect, Texture2D texture)
    {
#if ANDROID
        ImGuiCompat.DrawTexture(rect, texture, origin, clip);
#else
        ImGuiCompat.DrawTexture(rect, texture);
#endif
    }

    private void Band(float x, float y, float w, float h, Texture2D texture)
        => Solid(new Rect(x, y, w, h), texture);

    internal void DrawSteppedPanel(Rect r, bool dashed = true)
    {
        if (r.width < 16 || r.height < 16)
        {
            Solid(r, A.Panel);
            return;
        }
        Band(r.x + 8, r.y, r.width - 16, r.height, A.Panel);
        Band(r.x, r.y + 8, 8, r.height - 16, A.Panel);
        Band(r.xMax - 8, r.y + 8, 8, r.height - 16, A.Panel);
        Band(r.x + 8, r.y, r.width - 16, 2, A.Outline);
        Band(r.x + 8, r.yMax - 2, r.width - 16, 2, A.Outline);
        Band(r.x, r.y + 8, 2, r.height - 16, A.Outline);
        Band(r.xMax - 2, r.y + 8, 2, r.height - 16, A.Outline);
        Band(r.x + 8, r.y + 2, r.width - 16, 2, A.PanelHi);
        Band(r.x + 2, r.y + 8, 2, r.height - 16, A.PanelHi);
        Band(r.x + 8, r.yMax - 4, r.width - 16, 2, A.PanelSh);
        Band(r.xMax - 4, r.y + 8, 2, r.height - 16, A.PanelSh);
        Image(new Rect(r.x, r.y, 8, 8), A.CornerTL);
        Image(new Rect(r.xMax - 8, r.y, 8, 8), A.CornerTR);
        Image(new Rect(r.x, r.yMax - 8, 8, 8), A.CornerBL);
        Image(new Rect(r.xMax - 8, r.yMax - 8, 8, 8), A.CornerBR);
        if (!dashed) return;
        Dash(r.x + 6, r.y + 6, r.width - 12, false);
        Dash(r.x + 6, r.yMax - 8, r.width - 12, false);
        Dash(r.x + 6, r.y + 8, r.height - 16, true);
        Dash(r.xMax - 8, r.y + 8, r.height - 16, true);
    }

    private void Dash(float x, float y, float length, bool vertical)
    {
        float offset = 0;
        for (; offset + 64 <= length; offset += 64)
        {
            Rect tile = vertical ? new Rect(x, y + offset, 2, 64) : new Rect(x + offset, y, 64, 2);
            Image(tile, vertical ? A.DashVertical : A.DashHorizontal);
        }
        for (; offset < length; offset += 4)
        {
            float size = Math.Min(2, length - offset);
            if (vertical) Band(x, y + offset, 2, size, A.Dash);
            else Band(x + offset, y, size, 2, A.Dash);
        }
    }

    private void Bevel(Rect r, Texture2D fill, Texture2D hi, Texture2D shadow)
    {
        Solid(r, fill);
        Band(r.x, r.y, r.width, 2, hi);
        Band(r.x, r.yMax - 2, r.width, 2, shadow);
    }

    internal void DrawPlank(Rect r, bool active, float bridgeRight = 0)
    {
        r.width += active ? bridgeRight : 0;
        Solid(r, A.Outline);
        Bevel(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4),
            active ? A.Orange : A.Plank, active ? A.OrangeHi : A.PlankHi,
            active ? A.OrangeSh : A.PanelSh);
        if (active && bridgeRight > 0)
        {
            Band(r.xMax - bridgeRight, r.y + 2, bridgeRight, 2, A.OrangeHi);
            Band(r.xMax - bridgeRight, r.y + 4, bridgeRight, r.height - 8, A.Orange);
            Band(r.xMax - bridgeRight, r.yMax - 4, bridgeRight, 2, A.OrangeSh);
        }
    }

    internal void DrawToggleSquare(Rect r, bool enabled, bool locked = false)
    {
        Solid(r, A.Outline);
        Bevel(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4),
            locked ? A.Disabled : enabled ? A.Orange : A.Slot,
            enabled && !locked ? A.OrangeHi : A.PanelSh,
            enabled && !locked ? A.OrangeSh : A.PanelHi);
        if (locked)
        {
            int scale = r.width >= 26f && r.height >= 26f ? 2 : 1;
            float size = 12f * scale;
            DrawIcon(ModPanelIcon.Lock, r.center.x - size / 2f, r.center.y - size / 2f, scale);
        }
    }

    internal void DrawParchmentStrip(Rect r, string text)
    {
        Bevel(r, A.Parchment, A.ParchmentHi, A.ParchmentSh);
        GUI.Label(new Rect(r.x + 5, r.y, 34, r.height), "[i]", styles.ParchmentSeal);
        GUI.Label(new Rect(r.x + 39, r.y + 2, Math.Max(0, r.width - 45), Math.Max(0, r.height - 4)),
            text, styles.ParchmentLabel);
    }

    internal void DrawSectionHeader(Rect r, string text)
    {
        float width = Math.Min(r.width, ModPanelStyles.MeasureSize(styles.SectionTitle, new GUIContent(text)).x + 8);
        GUI.Label(new Rect(r.x, r.y, width, r.height), text, styles.SectionTitle);
        Band(r.x + width, r.center.y, r.width - width - 4, 2, A.Dash);
    }

    internal void DrawIcon(ModPanelIcon icon, float x, float y, int scale = 1, bool active = false)
        => Image(new Rect(MathF.Round(x), MathF.Round(y), 12 * scale, 12 * scale), A.Icon(icon, active));

#if ANDROID
    internal void DrawTouchTile(Rect r, bool active, bool back = false)
    {
        Solid(r, A.Outline);
        Bevel(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4),
            back ? A.BackTile : active ? A.TileOn : A.TileOff, A.PanelHi, A.PanelSh);
    }

    internal void DrawStepperFrame(Rect r, bool locked = false)
    {
        Solid(r, A.Outline);
        Bevel(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4),
            locked ? A.Disabled : A.Slot, A.PanelSh, A.PanelHi);
    }
#else
    internal float DrawFlagSlider(Rect r, float value, float min, float max)
    {
        float left = r.x + 6, length = Math.Max(0, r.width - 12);
        float t = max > min ? Math.Clamp((value - min) / (max - min), 0f, 1f) : 0f;
        float x = left + length * t;
        Band(left, r.center.y - 2, length, 4, A.Slot);
        // Keep the passive Box count stable when the slider crosses its minimum.
        Band(left, r.center.y - 2, Math.Max(1, length * t), 4, t > 0 ? A.Orange : A.Transparent);
        for (int i = 0; i < 5; i++)
            Band(left + length * i / 4f - 1, r.center.y + 4, 2, 4, A.Dash);
        Image(new Rect(x - 6, r.center.y - 9, 12, 18), A.FlagThumb);
        return GUI.HorizontalSlider(r, value, min, max, styles.TransparentSlider, styles.TransparentThumb);
    }
#endif
}
