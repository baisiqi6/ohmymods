using System;

namespace KingdomEnhancedMod;

internal static class RolePortraitLayout
{
    // Pixel rows use a bottom-left origin, as in Texture2D.GetPixels32.
    internal static (int X, int Y, int Width, int Height) FindAlphaBounds(
        ReadOnlySpan<byte> alphas, int width, int height, byte threshold = 10)
    {
        if (width <= 0 || height <= 0 || (long)width * height > alphas.Length) return default;

        int minX = width, minY = height, maxX = -1, maxY = -1;
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                if (alphas[row + x] <= threshold) continue;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }
        return maxX < 0 ? default : (minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    // IMGUI uses a top-left origin. Align the visible bottom to the slot's foot line.
    internal static (float X, float Y, float Width, float Height) FitUniformHeight(
        float texW, float texH, float slotX, float slotY, float slotW, float slotH, float targetHeight)
    {
        if (!(texW > 0 && texH > 0 && slotW > 0 && slotH > 0 && targetHeight > 0)) return default;

        float drawH = targetHeight;
        float drawW = texW * (targetHeight / texH);
        if (drawW > slotW)
        {
            drawH *= slotW / drawW;
            drawW = slotW;
        }
        return (slotX + (slotW - drawW) / 2f, slotY + slotH - drawH, drawW, drawH);
    }
}
