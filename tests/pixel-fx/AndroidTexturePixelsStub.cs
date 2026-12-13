#if ANDROID
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class AndroidTexturePixels
{
    internal static int ReadCalls;

    internal static Color32[] ReadOwnedPng(Texture2D texture, int width, int height)
    {
        ReadCalls++;
        if (texture.width != width || texture.height != height)
            throw new InvalidOperationException("unexpected owned PNG dimensions");
        return (Color32[])texture.Pixels.Clone();
    }
}
#endif
