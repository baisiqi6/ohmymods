using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace KingdomEnhancedMod
{
    internal static class MapOverviewSeaDecorAssets
    {
        internal const string NodeName = "KEM_MapOverviewSeaDecor";
        internal const int SlotsPerLand = 2;

        internal readonly struct Spec
        {
            internal readonly string ResourceName;
            internal readonly int Width, Height;
            internal readonly float OffsetX, OffsetY, ScaleMult;

            internal Spec(string resourceName, int width, int height, float offsetX, float offsetY, float scaleMult)
            {
                ResourceName = resourceName;
                Width = width;
                Height = height;
                OffsetX = offsetX;
                OffsetY = offsetY;
                ScaleMult = scaleMult;
            }
        }

        private static readonly Spec[] Specs =
        {
            new Spec("KingdomEnhancedMod.KEM_MapSeaDecorWest.png", 60, 36, -134f, -4f, 1.15f),
            new Spec("KingdomEnhancedMod.KEM_MapSeaDecorStrait.png", 62, 32, 122f, -36f, 1.15f),
            new Spec("KingdomEnhancedMod.KEM_MapSeaDecorBay.png", 60, 28, 2f, -44f, 1.15f),
            new Spec("KingdomEnhancedMod.KEM_MapSeaDecorEast.png", 62, 34, 121f, -46f, 1.15f),
            new Spec("KingdomEnhancedMod.KEM_MapSeaDecorEgypt.png", 62, 34, 154f, 2f, 1.15f),
        };

        // An empty entry records a failed attempt until the overview is released.
        private static readonly Dictionary<int, (Sprite Sprite, Texture2D Texture)> Cache =
            new Dictionary<int, (Sprite, Texture2D)>(Specs.Length);

        private static int SpecIndex(int physicalLand, int slot)
        {
            if (slot < 0 || slot >= SlotsPerLand) return -1;
            switch (physicalLand)
            {
                case 11: return slot;
                case 13: return SlotsPerLand + slot;
                case 14 when slot == 0: return 2 * SlotsPerLand;
                default: return -1;
            }
        }

        internal static bool TryGetSpec(int physicalLand, int slot, out Spec spec)
        {
            int index = SpecIndex(physicalLand, slot);
            spec = index >= 0 ? Specs[index] : default;
            return index >= 0;
        }

        internal static bool TryEnsure(int physicalLand, int slot)
        {
            int key = SpecIndex(physicalLand, slot);
            if (key < 0) return false;
            if (Cache.TryGetValue(key, out var cached)) return cached.Sprite != null;
            Spec spec = Specs[key];

            Cache.Add(key, default);
            Texture2D texture = null;
            Sprite sprite = null;
            try
            {
                using Stream stream = typeof(MapOverviewSeaDecorAssets).Assembly.GetManifestResourceStream(spec.ResourceName);
                if (stream == null) return false;
                using var bytes = new MemoryStream();
                stream.CopyTo(bytes);
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(texture, bytes.ToArray(), false) ||
                    texture.width != spec.Width || texture.height != spec.Height)
                    return false;

                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.anisoLevel = 0;
                sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f), 32f, 0u, SpriteMeshType.FullRect);
                if (sprite == null) return false;

                Cache[key] = (sprite, texture);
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

        internal static Sprite SpriteFor(int physicalLand, int slot)
            => Cache.TryGetValue(SpecIndex(physicalLand, slot), out var cached) ? cached.Sprite : null;

        // Remove the Images before releasing their sprites.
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
