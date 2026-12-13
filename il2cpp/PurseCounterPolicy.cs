using System;
using System.Globalization;

namespace KingdomEnhancedMod;

internal readonly record struct PurseCounterLayout(float TopLeftX, float TopLeftY, float Width,
    float Height, int FontSize, float OutlinePx, bool AlignRight);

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
        float bagHeight = bagMaxY - bagMinY;
        if (!float.IsFinite(bagMinX) || !float.IsFinite(bagMaxX) || !float.IsFinite(bagMinY)
            || !float.IsFinite(bagHeight) || bagMaxX <= bagMinX || bagHeight <= 0f
            || !float.IsFinite(camX) || !float.IsFinite(camY) || !float.IsFinite(camRight)
            || !float.IsFinite(camTop) || camWidth <= 0f || camHeight <= 0f
            || screenWidth <= 0 || screenHeight <= 0) return false;

        float scale = Math.Clamp(MathF.Min(camWidth / 1280f, camHeight / 720f), 0.70f, 2.25f);
        int fontSize = Math.Clamp((int)MathF.Round(26f * scale), 18, 58);
        float outlinePx = MathF.Max(1f, MathF.Round(1.5f * scale));
        float gap = MathF.Round(10f * scale);
        float margin = MathF.Round(8f * scale);
        float wantedWidth = MathF.Ceiling(fontSize * (0.72f * DigitBucket(coinCount) + 0.6f));
        float wantedHeight = MathF.Ceiling(fontSize * 1.45f);
        if (!TryFitAxis(camX, camRight, screenWidth, margin, wantedWidth, out float left, out float right, out float width)
            || !TryFitAxis(camY, camTop, screenHeight, margin, wantedHeight, out float bottom, out float top, out float height))
            return false;

        bool placeLeft = bagMinX - camX >= camRight - bagMaxX;
        float x = placeLeft ? bagMinX - gap - width : bagMaxX + gap;
        float centerY = bagMinY + bagHeight * 0.36f;
        float y = Math.Clamp(centerY - height * 0.5f, bottom, top);
        layout = new(Math.Clamp(x, left, right), screenHeight - (y + height), width,
            height, fontSize, outlinePx, placeLeft);
        return true;
    }

    private static bool TryFitAxis(float cameraMin, float cameraMax, int screenSize, float margin,
        float wantedSize, out float min, out float max, out float size)
    {
        min = MathF.Max(cameraMin, 0f);
        max = MathF.Min(cameraMax, screenSize);
        float available = max - min;
        size = 0f;
        if (available < 1f) return false;

        // Keep at least one pixel of usable space even in a viewport narrower than both margins.
        float inset = MathF.Min(margin, (available - 1f) * 0.5f);
        min += inset;
        size = MathF.Min(wantedSize, MathF.Max(1f, available - 2f * inset));
        max = MathF.Max(min, max - inset - size);
        return true;
    }

    internal static int DigitBucket(int coins)
    {
        int digits = 1;
        for (; coins >= 10; coins /= 10) digits++;
        return Math.Max(3, digits);
    }

    internal static string FormatCoins(int coins) => coins <= 2048
        ? CachedCoins.Strings[Math.Max(0, coins)] : coins.ToString(CultureInfo.InvariantCulture);

    private static class CachedCoins
    {
        internal static readonly string[] Strings = Create();

        private static string[] Create()
        {
            var strings = new string[2049];
            for (int i = 0; i < strings.Length; i++) strings[i] = i.ToString(CultureInfo.InvariantCulture);
            return strings;
        }
    }

    internal static int QuantizeAlpha(float alpha) => (int)MathF.Round(Math.Clamp(alpha, 0f, 1f) * 100f);
}
