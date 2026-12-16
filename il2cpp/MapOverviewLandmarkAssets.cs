using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace KingdomEnhancedMod
{
    internal static class MapOverviewLandmarkAssets
    {
        internal const string NodeName = "KEM_MapOverviewLandmark";

        // An empty entry records a failed attempt until the overview is released.
        private static readonly Dictionary<int, (Sprite Sprite, Texture2D Texture)> Cache =
            new Dictionary<int, (Sprite, Texture2D)>(3);

        internal static bool TryGetSpec(int physicalLand, out string resourceName, out int width,
            out int height, out float offsetX, out float offsetY)
        {
            switch (physicalLand)
            {
                case 7:
                    resourceName = "KingdomEnhancedMod.KEM_MapEgyptLandmark7.png";
                    width = 88;
                    height = 56;
                    offsetX = 0f;
                    offsetY = 29f;
                    return true;
                case 8:
                    resourceName = "KingdomEnhancedMod.KEM_MapEgyptLandmark8.png";
                    width = 88;
                    height = 56;
                    offsetX = 0f;
                    offsetY = 31f;
                    return true;
                case 9:
                    resourceName = "KingdomEnhancedMod.KEM_MapEgyptLandmark9.png";
                    width = 88;
                    height = 56;
                    offsetX = -2f;
                    offsetY = 30f;
                    return true;
                case 11:
                    resourceName = "KingdomEnhancedMod.KEM_MapLandmarkSteedMonument.png";
                    width = 32;
                    height = 32;
                    offsetX = 2f;
                    offsetY = 14f;
                    return true;
                case 13:
                    resourceName = "KingdomEnhancedMod.KEM_MapLandmarkCrescentShrine.png";
                    width = 32;
                    height = 30;
                    offsetX = 2f;
                    offsetY = 17f;
                    return true;
                case 14:
                    resourceName = "KingdomEnhancedMod.KEM_MapLandmarkEgyptShrine.png";
                    width = 32;
                    height = 32;
                    offsetX = 2f;
                    offsetY = 13f;
                    return true;
                default:
                    resourceName = null;
                    width = height = 0;
                    offsetX = offsetY = 0f;
                    return false;
            }
        }

        internal static bool TryEnsure(int physicalLand)
        {
            if (Cache.TryGetValue(physicalLand, out var cached)) return cached.Sprite != null;
            if (!TryGetSpec(physicalLand, out string name, out int width, out int height, out _, out _))
                return false;

            Cache.Add(physicalLand, default);
            Texture2D texture = null;
            Sprite sprite = null;
            try
            {
                using Stream stream = typeof(MapOverviewLandmarkAssets).Assembly.GetManifestResourceStream(name);
                if (stream == null) return false;
                using var bytes = new MemoryStream();
                stream.CopyTo(bytes);
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(texture, bytes.ToArray(), false) ||
                    texture.width != width || texture.height != height)
                    return false;

                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.anisoLevel = 0;
                sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f), 32f, 0u, SpriteMeshType.FullRect);
                if (sprite == null) return false;

                Cache[physicalLand] = (sprite, texture);
                sprite = null;
                texture = null;
                return true;
            }
            catch (Exception) { return false; }
            finally
            {
                DestroyQuietly(sprite);
                DestroyQuietly(texture);
            }
        }

        internal static Sprite SpriteFor(int physicalLand)
            => Cache.TryGetValue(physicalLand, out var cached) ? cached.Sprite : null;

        // The caller removes all landmark Images before releasing their sprites.
        internal static void Reset()
        {
            foreach (var cached in Cache.Values)
            {
                DestroyQuietly(cached.Sprite);
                DestroyQuietly(cached.Texture);
            }
            Cache.Clear();
        }

        private static void DestroyQuietly(UnityEngine.Object asset)
        {
            if (asset == null) return;
            try { UnityEngine.Object.Destroy(asset); }
            catch (Exception) { }
        }
    }
}
