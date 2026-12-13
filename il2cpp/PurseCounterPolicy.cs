using System;

namespace KingdomEnhancedMod;

internal readonly record struct PurseCounterLayout(float TopLeftX, float TopLeftY, float Width,
    float Height, int PixelScale, int DigitCount, bool PlacedAbove);

internal enum PixelKind : byte { Transparent = 0, Shadow = 1, Foreground = 2 }
internal enum PurseCounterSplit { None, TopBottom, LeftRight }

internal readonly record struct PurseCounterViewport(float X, float Y, float Width, float Height)
{
    internal (float X, float Y) MapPoint(float x, float y, in PurseCounterViewport destination) =>
        (destination.X + (x - X) / Width * destination.Width,
            destination.Y + (y - Y) / Height * destination.Height);

    internal bool TryClipForBag(PurseCounterSplit split, float bagCenterX, float bagCenterY,
        int screenWidth, int screenHeight, out PurseCounterViewport viewport)
    {
        viewport = this;
        switch (split)
        {
            case PurseCounterSplit.TopBottom:
                float midY = MathF.Floor(screenHeight * 0.5f);
                bool above = Y >= midY || (Y + Height > midY && bagCenterY >= midY);
                return TryIntersect(above ? new(0f, midY, screenWidth, screenHeight - midY)
                    : new(0f, 0f, screenWidth, midY), out viewport);
            case PurseCounterSplit.LeftRight:
                float midX = MathF.Floor(screenWidth * 0.5f);
                bool right = X >= midX || (X + Width > midX && bagCenterX >= midX);
                return TryIntersect(right ? new(midX, 0f, screenWidth - midX, screenHeight)
                    : new(0f, 0f, midX, screenHeight), out viewport);
            default:
                return true;
        }
    }

    internal bool TryIntersect(in PurseCounterViewport other, out PurseCounterViewport intersection)
    {
        float x = MathF.Max(X, other.X), y = MathF.Max(Y, other.Y);
        float right = MathF.Min(X + Width, other.X + other.Width);
        float top = MathF.Min(Y + Height, other.Y + other.Height);
        intersection = new(x, y, right - x, top - y);
        return float.IsFinite(intersection.Width) && intersection.Width > 0f
            && float.IsFinite(intersection.Height) && intersection.Height > 0f;
    }
}

internal static class PurseCounterPolicy
{
    internal const int GlyphWidth = 5, GlyphHeight = 7, TextureWidth = 6, TextureHeight = 8, DigitStride = 6;

    // One row per byte, top to bottom, with the leftmost pixel in bit 4.
    private static readonly byte[] GlyphRows =
    [
        0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E,
        0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E,
        0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F,
        0x0E, 0x11, 0x01, 0x06, 0x01, 0x11, 0x0E,
        0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02,
        0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E,
        0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E,
        0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08,
        0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E,
        0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C
    ];

    internal static bool IsGlyphPixel(int digit, int col, int row) =>
        (uint)digit < 10 && (uint)col < GlyphWidth && (uint)row < GlyphHeight
        && (GlyphRows[digit * GlyphHeight + row] & (1 << (GlyphWidth - 1 - col))) != 0;

    internal static PixelKind SampleDigitTexture(int digit, int col, int row)
    {
        if (IsGlyphPixel(digit, col, row)) return PixelKind.Foreground;
        return col > 0 && row > 0 && IsGlyphPixel(digit, col - 1, row - 1)
            ? PixelKind.Shadow : PixelKind.Transparent;
    }

    internal static bool ShouldShowBag(bool modEnabled, bool modPanelShown, bool worldPlaying,
        bool debugHideBags, bool bagActiveAndEnabled, bool playerActive, bool hasWallet,
        int fadeState, int hiddenFadeState, float maxSpriteAlpha, out float effectiveAlpha)
    {
        effectiveAlpha = 0f;
        if (!modEnabled || modPanelShown || !worldPlaying || debugHideBags || !bagActiveAndEnabled
            || !playerActive || !hasWallet || fadeState == hiddenFadeState
            || !float.IsFinite(maxSpriteAlpha) || maxSpriteAlpha <= 0.02f) return false;

        effectiveAlpha = Math.Clamp(maxSpriteAlpha, 0f, 1f);
        return true;
    }

    internal static bool TryComputeLayout(float bagMinX, float bagMaxX, float bagMinY, float bagMaxY,
        float camX, float camY, float camWidth, float camHeight, int screenWidth, int screenHeight,
        int coinCount, out PurseCounterLayout layout)
    {
        layout = default;
        float camRight = camX + camWidth, camTop = camY + camHeight;
        if (!float.IsFinite(bagMaxX - bagMinX) || !float.IsFinite(bagMaxY - bagMinY)
            || bagMaxX <= bagMinX || bagMaxY <= bagMinY
            || !float.IsFinite(camX) || !float.IsFinite(camY) || !float.IsFinite(camRight)
            || !float.IsFinite(camTop) || camWidth <= 0f || camHeight <= 0f
            || screenWidth <= 0 || screenHeight <= 0) return false;

        int scale = ComputePixelScale(camWidth, camHeight), digits = DigitCount(coinCount);
        int width = digits * DigitStride * scale, height = TextureHeight * scale;
        int gap = scale * 2, margin = scale * 2;
        float left = MathF.Ceiling(MathF.Max(camX, 0f)), right = MathF.Floor(MathF.Min(camRight, screenWidth));
        float bottom = MathF.Ceiling(MathF.Max(camY, 0f)), top = MathF.Floor(MathF.Min(camTop, screenHeight));
        float availW = right - left, availH = top - bottom;
        if (availW < width || availH < height) return false;

        float insetX = MathF.Min(margin, MathF.Floor((availW - width) * 0.5f));
        float insetY = MathF.Min(margin, MathF.Floor((availH - height) * 0.5f));
        float minX = left + insetX, maxX = right - insetX - width;
        float minY = bottom + insetY, maxY = top - insetY - height;
        float x = Math.Clamp(MathF.Round(bagMinX + (bagMaxX - bagMinX) * 0.5f - width * 0.5f), minX, maxX);
        float belowY = MathF.Round(bagMinY) - gap - height, aboveY = MathF.Round(bagMaxY) + gap;
        float y;
        bool placedAbove;
        if (belowY >= minY)
        {
            placedAbove = false;
            y = Math.Clamp(belowY, minY, maxY);
        }
        else if (aboveY <= maxY)
        {
            placedAbove = true;
            y = Math.Clamp(aboveY, minY, maxY);
        }
        else
        {
            placedAbove = top - bagMaxY >= bagMinY - bottom;
            y = placedAbove ? maxY : minY;
        }
        layout = new(x, screenHeight - (y + height), width, height, scale, digits, placedAbove);
        return true;
    }

    internal static int ComputePixelScale(float camWidth, float camHeight)
    {
        float norm = MathF.Min(camWidth / 1280f, camHeight / 720f);
        return Math.Clamp((int)MathF.Round(norm * 1.7f), 2, 5);
    }

    internal static int DigitCount(int coins)
    {
        int digits = 1;
        for (; coins >= 10; coins /= 10) digits++;
        return digits;
    }

    internal static int ExtractDigits(int coins, Span<byte> destination)
    {
        int count = DigitCount(coins);
        if (destination.Length < count)
            throw new ArgumentException("Destination is too short for the coin count.", nameof(destination));
        coins = Math.Max(0, coins);
        for (int i = count - 1; i >= 0; i--)
        {
            destination[i] = (byte)(coins % 10);
            coins /= 10;
        }
        return count;
    }

    internal static int QuantizeAlpha(float alpha) => (int)MathF.Round(Math.Clamp(alpha, 0f, 1f) * 100f);
}
