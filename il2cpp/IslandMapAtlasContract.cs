using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace KingdomEnhancedMod;

internal enum IslandMapIcon
{
    Campfire, Castle, WallWood, WallStone, WallIron, WallWreck, TowerNormal, TowerBallista,
    TowerBakery, TowerKnight, TowerBerserker, TowerFire, HornUpgrade, Quarry, IronMine, Construction,
    CrownP1, CrownP2, Farmhouse, ShopBow, ShopHammer, ShopScythe, ShopPike, ShopForge,
    ShopWorkshop, ShopNinja, ShopShield, ShopChange, ShopHero, ShopMusketeer, ShopHeavyShield, ShopCoinCourier,
    FarmMailbox, ZhugeCottage, ZhugeAltar, PalaceEntrance, PortalPurple, PortalRuins, PortalTeleporter, PortalCliff,
    PortalDock, PortalSealed, BoatWreck, BoatWharf, BoatReady, Lighthouse, Merchant, BeggarCamp,
    CitizenHouse, ChestCoin, ChestGem, SteedSpawn, HermitNative, HermitBerserker, HermitDemolisher, StatueArcher,
    StatueWorker, StatueFarmer, StatueKnight, StatueSpecial, UnlockRuler, DogCage, HephaestusForge, Reserve63,
    MiniPerson, MiniWheat, MiniCoin, MiniGem, MiniCrack, MiniHammer, MiniToolBox, MiniOx,
    MiniPasture, MiniEastWind, MiniCheck, MiniLock, MiniShield, MiniArrow, MiniTowerRoof, MiniPortalEye,
    ShopArtisan, ShopJavelin, OilFireTower, WallBronze, WallSilver, Farmland
}

internal static class IslandMapAtlasContract
{
    internal const float Ppu = 32f;
    internal const string ResourcePrefix = "KingdomEnhancedMod.";
    internal const string Digits = "0123456789/-+×";

    internal enum Atlas { Parchment, Icons, Tooltip }

    // Coordinates and insets are in PNG top-left order.
    internal readonly struct Cell
    {
        internal readonly int X, Y, Width, Height, Left, Top, Right, Bottom;

        internal Cell(int x, int y, int width, int height, int left = 0, int top = 0, int right = 0, int bottom = 0)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }
    }

    internal static string FileName(Atlas atlas) => "IslandMap" + atlas + "Atlas.png";

    internal static (int Width, int Height) Size(Atlas atlas) => atlas switch
    {
        Atlas.Parchment => (512, 352),
        Atlas.Icons => (512, 288),
        _ => (128, 64)
    };

    internal static readonly Cell Scroll = new(0, 0, 128, 96, 24, 20, 24, 20);
    internal static readonly Cell Road = new(256, 0, 64, 16);
    internal static readonly Cell Territory = new(320, 0, 64, 16);
    internal static readonly Cell Stem = new(384, 0, 8, 16, 0, 2, 0, 2);
    internal static readonly Cell Junction = new(392, 0, 8, 8);
    internal static readonly Cell White = new(400, 0, 8, 8);
    internal static readonly Cell ClearedGround = new(256, 24, 64, 16);
    internal static readonly Cell ScrollTrack = new(256, 48, 48, 10, 6, 3, 6, 3);
    internal static readonly Cell PlayerMarkerP1 = new(384, 24, 20, 28);
    internal static readonly Cell PlayerMarkerP2 = new(408, 24, 20, 28);
    internal static readonly Cell SparseTrees = new(256, 64, 96, 32);
    internal static readonly Cell SparseEdgeTree = new(280, 64, 12, 32);
    internal static readonly Cell HoverBracket = new(0, 0, 32, 32);
    internal static readonly Cell Plaque = new(0, 0, 48, 32, 8, 8, 8, 8);
    internal static readonly Cell ProgressTrack = new(48, 0, 16, 6);
    internal static readonly Cell ProgressFill = new(64, 0, 16, 6);
    internal static readonly Cell Divider = new(80, 0, 4, 16);

    internal static Cell MenuButton(bool hover) => new(hover ? 160 : 128, 0, 32, 32);
    internal static Cell CloseButton(bool hover) => new(hover ? 224 : 192, 0, 20, 20);
    internal static Cell ModeButtonOverview(bool hover) => new(hover ? 216 : 192, 24, 20, 20);
    internal static Cell ModeButtonDetail(bool hover) => new(hover ? 216 : 192, 48, 20, 20);
    internal static Cell ScrollThumb(bool hover) => new(hover ? 344 : 312, 48, 24, 10, 5, 3, 5, 3);
    internal static Cell Strip(int index) => new(0, 104 + index * 40, 480, 36);
    internal static Cell ForestCanopy(int index) => new(0, 104 + index * 40, 144, 36);
    internal static Cell Roman(int level) => new(32 + (level - 1) * 16, 0, 16, 12);
    internal static Cell Corner(int index) => new(32 + index * 8, 16, 8, 8);
    internal static Cell Icon(IslandMapIcon icon) => new((int)icon % 16 * 32, 32 + (int)icon / 16 * 32, 32, 32);
    internal static Cell Dot(int index) => new(48 + index * 8, 16, 8, 8);
    internal static Cell Digit(int index) => new(index * 8, 32, 8, 8);

    internal static int StripIndexForBiome(int biome) => biome switch
    {
        1 => 1, 2 => 2, 3 => 3, 5 => 4, 6 => 5, _ => 0
    };

    internal static IEnumerable<Cell> UsedCells(Atlas atlas)
    {
        switch (atlas)
        {
            case Atlas.Parchment:
                yield return Scroll;
                yield return MenuButton(false);
                yield return MenuButton(true);
                yield return CloseButton(false);
                yield return CloseButton(true);
                yield return ModeButtonOverview(false);
                yield return ModeButtonOverview(true);
                yield return ModeButtonDetail(false);
                yield return ModeButtonDetail(true);
                yield return ClearedGround;
                yield return ScrollTrack;
                yield return ScrollThumb(false);
                yield return ScrollThumb(true);
                yield return PlayerMarkerP1;
                yield return PlayerMarkerP2;
                yield return SparseTrees;
                yield return Road;
                yield return Territory;
                yield return Stem;
                yield return Junction;
                yield return White;
                for (int i = 0; i < 6; i++) yield return Strip(i);
                break;
            case Atlas.Icons:
                yield return HoverBracket;
                for (int i = 1; i <= 6; i++) yield return Roman(i);
                for (int i = 0; i <= (int)IslandMapIcon.Farmland; i++)
                    if (i != (int)IslandMapIcon.Reserve63) yield return Icon((IslandMapIcon)i);
                for (int i = 0; i < 18; i++) yield return Corner(i);
                break;
            case Atlas.Tooltip:
                yield return Plaque;
                yield return ProgressTrack;
                yield return ProgressFill;
                yield return Divider;
                for (int i = 0; i < 4; i++) yield return Dot(i);
                for (int i = 0; i < Digits.Length; i++) yield return Digit(i);
                break;
        }
    }

    internal static byte[] GeneratePlaceholder(Atlas atlas)
    {
        var (width, height) = Size(atlas);
        var pixels = new Pixels(width, height);
        switch (atlas)
        {
            case Atlas.Parchment: DrawParchment(pixels); break;
            case Atlas.Icons: DrawIcons(pixels); break;
            case Atlas.Tooltip: DrawTooltip(pixels); break;
        }
        return EncodePng(pixels.Scanlines, width, height);
    }

    private const uint Ink = 0x382821, Paper = 0xead09a, Gold = 0xe7b558, DarkWood = 0x543527;

    private static void DrawParchment(Pixels p)
    {
        p.SetCell(Scroll);
        p.Rect(9, 5, 110, 86, Ink);
        p.Rect(12, 8, 104, 80, 0xa36b43);
        p.Rect(17, 11, 94, 74, Paper);
        p.Rect(18, 13, 92, 70, 0xf3dfac);
        foreach (int x in new[] { 0, 110 })
        {
            p.Rect(x + 1, 1, 16, 94, Ink);
            p.Rect(x + 3, 4, 12, 88, 0x986041);
            p.Rect(x + 5, 5, 4, 86, 0xc08a55);
            p.Rect(x, 12, 18, 4, DarkWood);
            p.Rect(x, 80, 18, 4, DarkWood);
        }

        foreach (bool hover in new[] { false, true })
        {
            p.SetCell(MenuButton(hover));
            p.Rect(4, 6, 24, 22, Ink);
            p.Rect(7, 7, 18, 18, hover ? 0xffe4a5 : Paper);
            p.Rect(3, 5, 25, 4, hover ? Gold : 0xa36b43);
            p.Rect(5, 24, 24, 4, hover ? Gold : 0xa36b43);
            p.Rect(10, 11, 12, 2, 0xcca36a);
            p.Rect(11, 15, 10, 6, 0xd9b97d);

            p.SetCell(CloseButton(hover));
            p.Rect(1, 1, 18, 18, Ink);
            p.Rect(2, 2, 16, 16, hover ? 0xba6843u : 0x815036u);
            for (int i = 0; i < 8; i++)
            {
                p.Rect(6 + i, 6 + i, 2, 2, Paper);
                p.Rect(13 - i, 6 + i, 2, 2, Paper);
            }
        }

        foreach (bool hover in new[] { false, true })
        {
            p.SetCell(ModeButtonOverview(hover));
            p.Rect(1, 1, 18, 18, Ink);
            p.Rect(3, 6, 14, 8, hover ? Gold : Paper);
            p.SetCell(ModeButtonDetail(hover));
            p.Rect(1, 1, 18, 18, Ink);
            p.Rect(4, 4, 10, 10, hover ? Gold : Paper);
            p.Rect(12, 12, 4, 4, hover ? Gold : Paper);

            p.SetCell(ScrollThumb(hover));
            p.Rect(0, 0, 24, 10, Ink);
            p.Rect(2, 2, 20, 6, hover ? Gold : 0xb48656);
        }

        p.SetCell(ScrollTrack);
        p.Rect(0, 0, 48, 10, Ink);
        p.Rect(2, 2, 44, 6, DarkWood);
        p.SetCell(ClearedGround);
        p.Rect(0, 4, 64, 8, 0xb88d57);
        p.Rect(0, 6, 64, 4, 0x916743);

        foreach (var marker in new[] { PlayerMarkerP1, PlayerMarkerP2 })
        {
            p.SetCell(marker);
            uint color = marker.X == PlayerMarkerP1.X ? Gold : 0xcad3da;
            p.Rect(2, 2, 16, 17, Ink);
            DrawShape(p, 8, color, 2, 3);
            for (int row = 0; row < 9; row++)
                p.Rect(5 + row / 2, 19 + row, 10 - 2 * (row / 2), 1, color);
        }

        p.SetCell(SparseTrees);
        for (int x = 0; x < 96; x += 24)
        {
            p.Rect(x + 11, 13, 2, 19, 0xab9971);
            p.Rect(x + 6, 14, 12, 5, 0xab9971);
            p.Rect(x + 3, 19, 18, 7, 0xab9971);
        }

        p.SetCell(Road);
        p.Rect(0, 4, 64, 8, 0xb88d57);
        p.Rect(0, 6, 64, 4, 0x916743);
        p.SetCell(Territory);
        p.Rect(0, 0, 64, 16, 0xb5b07a);
        p.Rect(0, 4, 64, 8, 0x8f9360);
        p.SetCell(Stem);
        p.Rect(3, 0, 2, 16, 0x805937);
        p.SetCell(Junction);
        p.Rect(2, 2, 4, 4, DarkWood);
        p.SetCell(White);
        p.Rect(0, 0, 8, 8, 0xffffff);

        uint[] foliage = { 0xab9971, 0xada17a, 0x9e8990, 0x969e8c, 0xb3a076, 0xc29a65 };
        for (int i = 0; i < foliage.Length; i++)
        {
            p.SetCell(Strip(i));
            p.Rect(0, 33, 480, 3, foliage[i]);
            for (int x = 0; x < 480; x += 24)
            {
                int height = 9 + ((x / 24 * 7 + i * 3) % 13);
                int y = 32 - height;
                p.Rect(x + 10, y + 3, 3, height, foliage[i]);
                int branches = i == 5 ? 2 : 4;
                for (int row = 0; row < branches; row++)
                {
                    int half = i switch { 1 => 6 - row, 4 => 3, 5 => 8 - row * 2, _ => 2 + row * 2 };
                    p.Rect(x + 11 - half, y + row * 3, 2 * half + 1, 3, foliage[i]);
                }
            }
        }
    }

    // Seven-pixel silhouettes are scaled into the icon grid. The variants share
    // silhouettes where their underlying object is the same and differ in color.
    private static readonly string[] Shapes =
    {
        "0001000/0011000/0011100/0110110/0111110/1111111/0111110", // flame
        "1010101/1111111/1111111/0111110/0110110/0110110/1111111", // fort
        "0000000/1010101/1111111/1101011/1111111/1010111/1111111", // wall
        "0000000/0000000/1000101/1100111/1111110/1101011/1111111", // wreck
        "0011100/0111110/1111111/0011100/0010100/0011100/0011100", // tower
        "0001000/0011000/0110000/1111111/0110000/0011000/0001000", // horn
        "0000000/0011000/0111100/1111110/1111111/1111111/1111111", // rock
        "0011100/0011100/0001000/0001000/0001000/0001000/0000000", // hammer
        "1001001/1101011/1111111/1111111/0111110/0000000/0000000", // crown
        "0001000/0011100/0111110/1111111/0111110/0110110/0110110", // house
        "0011100/0100100/1001010/0010001/0100010/1000100/0011000", // bow
        "0011110/0100000/0100000/0010000/0001000/0000100/0000010", // scythe
        "0000011/0000110/0001100/0011000/0110000/1100000/1000000", // polearm
        "0000000/1111111/0111110/0011100/0011100/0111110/0000000", // anvil
        "0011100/0111110/0110110/0111110/0001000/0011100/0010100", // person
        "1111111/1111111/1111111/0111110/0111110/0011100/0001000", // shield
        "0011100/0111110/1101011/1101011/1100011/1100011/1100011", // gate
        "0000000/0010000/0000100/0100001/1100011/1111111/0111110", // rubble
        "0001000/0001100/0001110/0001000/1001001/1111111/0111110", // boat
        "0000000/0001100/0011110/1111111/1110111/1111111/0111110", // chest
        "0001000/0001100/0001110/1111100/1111100/0101000/0101000", // steed
        "0011100/0011100/0001000/0011100/0011100/0111110/0111110", // statue
        "0001000/0011100/0111110/1111111/0111110/0011100/0001000", // gem
        "0000000/0100010/0011100/0111110/0111110/0010100/0011100", // ox
        "0000000/0100010/0101010/1111111/0101010/0101010/0000000", // pasture
        "0011100/0000010/1111100/0000000/0111100/0000010/0011100", // wind
        "0000000/0000001/0000010/1000100/0101000/0010000/0000000", // check
        "0011100/0100010/0100010/1111111/1110111/1111111/0000000", // lock
        "0000000/0000000/0011100/0111110/1110111/0111110/0011100", // eye
        "0001000/0101010/0011100/1101011/0011100/0101010/0001000", // wheat
        "0000000/0011100/0111110/0110110/0111110/0011100/0000000", // coin
        "0011000/0001000/0010000/0110000/0001000/0000100/0000100", // crack
        "0000000/0000100/0000110/1111111/0000110/0000100/0000000", // arrow
    };

    private static readonly int[] IconShapes =
    {
        0,1,2,2,2,3,4,4,4,4,4,4,5,6,6,7,
        8,8,9,10,7,11,12,13,13,14,15,14,8,12,15,30,
        19,9,21,1,16,17,16,16,16,16,18,18,18,4,14,9,
        9,19,19,20,9,9,9,21,21,21,21,21,8,24,13,0,
        14,29,30,22,31,7,19,23,24,25,26,27,15,32,4,28,
        13,12,4,2,2,29
    };

    private static void DrawIcons(Pixels p)
    {
        p.SetCell(HoverBracket);
        foreach (int edge in new[] { 1, 29 })
        {
            p.Rect(1, edge, 7, 2, Gold);
            p.Rect(24, edge, 7, 2, Gold);
            p.Rect(edge, 1, 2, 7, Gold);
            p.Rect(edge, 24, 2, 7, Gold);
        }

        string[] numerals = { "I", "II", "III", "IV", "V", "VI" };
        for (int i = 0; i < numerals.Length; i++)
        {
            p.SetCell(Roman(i + 1));
            string numeral = numerals[i];
            int x = (16 - numeral.Length * 4) / 2;
            foreach (char glyph in numeral)
            {
                if (glyph == 'I')
                    p.Rect(x + 1, 2, 2, 8, Gold);
                else
                {
                    p.Rect(x, 2, 1, 6, Gold);
                    p.Rect(x + 3, 2, 1, 6, Gold);
                    p.Rect(x + 1, 8, 2, 2, Gold);
                }
                x += 4;
            }
        }

        uint[] colors = { Gold, 0xe8cca1, 0xa8acaf, 0xc38463, 0x83bcca, 0xa6ac73, 0xc496b3 };
        for (int i = 0; i < IconShapes.Length; i++)
        {
            if (i == (int)IslandMapIcon.Reserve63) continue;
            p.SetCell(Icon((IslandMapIcon)i));
            uint color = colors[i % colors.Length];
            if (i == (int)IslandMapIcon.CrownP1) color = Gold;
            if (i == (int)IslandMapIcon.CrownP2) color = 0xcad3da;
            if (i == (int)IslandMapIcon.PortalPurple) color = 0xbf85c7;
            if (i == (int)IslandMapIcon.PortalTeleporter) color = 0x7cbacc;
            color = (IslandMapIcon)i switch
            {
                IslandMapIcon.WallWood => 0xb4814d,
                IslandMapIcon.WallBronze => 0xc38463,
                IslandMapIcon.WallStone => 0x96938b,
                IslandMapIcon.WallSilver => 0xcad3da,
                IslandMapIcon.WallIron => 0x666971,
                _ => color
            };
            DrawShape(p, IconShapes[i], color, 4, 2);
            // Add a miniature secondary silhouette to named upgrade and shop variants.
            int detail = (IslandMapIcon)i switch
            {
                IslandMapIcon.TowerBallista or IslandMapIcon.ShopHero or IslandMapIcon.ShopJavelin => 32,
                IslandMapIcon.TowerBakery => 29,
                IslandMapIcon.TowerKnight or IslandMapIcon.ShopHeavyShield => 15,
                IslandMapIcon.TowerBerserker or IslandMapIcon.HermitBerserker => 12,
                IslandMapIcon.TowerFire or IslandMapIcon.OilFireTower => 0,
                IslandMapIcon.HermitDemolisher or IslandMapIcon.StatueWorker => 7,
                IslandMapIcon.StatueArcher => 10,
                IslandMapIcon.StatueFarmer => 11,
                IslandMapIcon.StatueKnight => 15,
                IslandMapIcon.ChestGem => 22,
                IslandMapIcon.ChestCoin => 30,
                _ => -1
            };
            if (detail >= 0) DrawShape(p, detail, Paper, 2, 16);
        }

        int[] corners = { 7, 31, 23, 24, 30, 30, 30 };
        uint[] cornerColors = { Gold, 0xf5815e, Paper, 0xacbb79, 0x8cc572, 0xf5815e, 0x7bc5cb };
        for (int i = 0; i < 18; i++)
        {
            p.SetCell(Corner(i));
            p.Rect(1, 1, 6, 6, Ink);
            if (i < corners.Length)
                DrawShape(p, corners[i], cornerColors[i], 1, 0);
            else if (i == 7)
            {
                for (int j = 2; j < 6; j++)
                {
                    p.Rect(j, j, 1, 1, 0xb5aba5);
                    p.Rect(j, 7 - j, 1, 1, 0xb5aba5);
                }
            }
            else DrawDigit(p, i - 8);
        }
    }

    private static void DrawShape(Pixels p, int shape, uint color, int scale, int origin)
    {
        string pattern = Shapes[shape];
        for (int y = 0; y < 7; y++)
            for (int x = 0; x < 7; x++)
                if (pattern[y * 8 + x] == '1')
                    p.Rect(origin + x * scale, origin + y * scale, scale, scale, color);
    }

    private static readonly int[] DigitRows =
    {
        0x75557, 0x26227, 0x71747, 0x71717, 0x55711, 0x74717, 0x74757,
        0x71111, 0x75757, 0x75717, 0x11244, 0x00700, 0x02720, 0x05250
    };

    private static void DrawDigit(Pixels p, int digit)
    {
        for (int y = 0; y < 5; y++)
            for (int x = 0; x < 3; x++)
                if ((DigitRows[digit] & (1 << ((4 - y) * 4 + 2 - x))) != 0)
                {
                    p.Rect(3 + x, 2 + y, 1, 1, Ink);
                    p.Rect(2 + x, 1 + y, 1, 1, Paper);
                }
    }

    private static void DrawTooltip(Pixels p)
    {
        p.SetCell(Plaque);
        p.Rect(1, 1, 46, 30, Ink);
        p.Rect(2, 2, 44, 28, 0xa16a3f);
        p.Rect(4, 4, 40, 24, DarkWood);
        p.Rect(6, 6, 36, 20, 0x6b4733);
        p.SetCell(ProgressTrack);
        p.Rect(0, 0, 16, 6, Ink);
        p.Rect(1, 1, 14, 4, DarkWood);
        p.SetCell(ProgressFill);
        p.Rect(0, 0, 16, 6, Gold);
        p.SetCell(Divider);
        p.Rect(1, 1, 2, 14, 0xa16a3f);
        for (int i = 0; i < 4; i++)
        {
            p.SetCell(Dot(i));
            p.Rect(2, 2, 4, 4, i switch { 0 => Gold, 1 => 0xa16a3f, 2 => 0xe46b50, _ => 0x7bc5cb });
            if (i == 1) p.Rect(3, 3, 2, 2, Ink);
            if (i == 3)
            {
                p.Rect(3, 1, 2, 6, 0x7bc5cb);
                p.Rect(1, 3, 6, 2, 0x7bc5cb);
            }
        }
        for (int i = 0; i < Digits.Length; i++)
        {
            p.SetCell(Digit(i));
            DrawDigit(p, i);
        }
    }

    private sealed class Pixels
    {
        private readonly int _stride;
        private Cell _cell;
        internal readonly byte[] Scanlines;

        internal Pixels(int width, int height)
        {
            _stride = width * 4 + 1; // Each row starts with PNG filter 0.
            Scanlines = new byte[_stride * height];
        }

        internal void SetCell(Cell cell) => _cell = cell;

        internal void Rect(int x, int y, int width, int height, uint color)
        {
            if (x < 0 || y < 0 || x + width > _cell.Width || y + height > _cell.Height)
                throw new ArgumentOutOfRangeException(nameof(width), "Pixel rectangle crosses an atlas cell.");
            for (int row = y; row < y + height; row++)
                for (int col = x; col < x + width; col++)
                {
                    int index = (_cell.Y + row) * _stride + 1 + (_cell.X + col) * 4;
                    Scanlines[index] = (byte)(color >> 16);
                    Scanlines[index + 1] = (byte)(color >> 8);
                    Scanlines[index + 2] = (byte)color;
                    Scanlines[index + 3] = 255;
                }
        }
    }

    private static byte[] EncodePng(byte[] scanlines, int width, int height)
    {
        using var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
        using var header = new MemoryStream();
        WriteUInt(header, (uint)width);
        WriteUInt(header, (uint)height);
        header.Write(new byte[] { 8, 6, 0, 0, 0 }, 0, 5);
        WriteChunk(png, "IHDR", header.ToArray());

        using var zlib = new MemoryStream();
        zlib.WriteByte(0x78);
        zlib.WriteByte(0x9c);
        using (var deflate = new DeflateStream(zlib, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(scanlines, 0, scanlines.Length);
        uint a = 1, b = 0;
        foreach (byte value in scanlines)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }
        WriteUInt(zlib, (b << 16) | a);
        WriteChunk(png, "IDAT", zlib.ToArray());
        WriteChunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    private static void WriteUInt(Stream stream, uint value)
    {
        for (int shift = 24; shift >= 0; shift -= 8)
            stream.WriteByte((byte)(value >> shift));
    }

    private static void WriteChunk(Stream stream, string name, byte[] bytes)
    {
        WriteUInt(stream, (uint)bytes.Length);
        uint crc = 0xffffffff;
        foreach (char ch in name)
        {
            stream.WriteByte((byte)ch);
            crc = CrcByte(crc, (byte)ch);
        }
        foreach (byte value in bytes)
        {
            stream.WriteByte(value);
            crc = CrcByte(crc, value);
        }
        WriteUInt(stream, ~crc);
    }

    private static uint CrcByte(uint crc, byte value)
    {
        crc ^= value;
        for (int i = 0; i < 8; i++)
            crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
        return crc;
    }
}
