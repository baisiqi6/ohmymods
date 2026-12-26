using System.Buffers.Binary;
using System.IO.Compression;
using PixelFxTests;

namespace UnityEngine
{
    public class Object
    {
        internal static readonly List<Object> Created = new();
        internal static int LiveChecks;
        public bool Destroyed;

        protected Object() => Created.Add(this);

        public static bool operator ==(Object left, Object right)
        {
            LiveChecks++;
            return ReferenceEquals(left, right)
                || ((left is null || left.Destroyed) && (right is null || right.Destroyed));
        }

        public static bool operator !=(Object left, Object right) => !(left == right);
        public override bool Equals(object obj) => ReferenceEquals(this, obj);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

        public static void Destroy(Object obj)
        {
            if (obj is null || obj.Destroyed) throw new InvalidOperationException("unexpected repeated Destroy");
            obj.Destroyed = true;
            if (obj is GameObject root)
                foreach (Component component in root.Components) component.Destroyed = true;
        }
    }

    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform => gameObject.transform;
    }
    public class MonoBehaviour : Component { }
    public class ParticleSystem : Component { }
    public class Transform : Component { public Vector3 position, localScale; }
    public class GameObject : Object
    {
        public readonly List<Component> Components = new();
        public readonly Transform transform;
        public readonly string name;
        public int layer;

        public GameObject(string name)
        {
            this.name = name;
            transform = AddComponent<Transform>();
        }

        public T AddComponent<T>() where T : Component, new()
        {
            var component = new T { gameObject = this };
            Components.Add(component);
            return component;
        }
    }

    public class Material : Object { }

    public class SpriteRenderer : Component
    {
        private Material material = new();
        public Material sharedMaterial
        {
            get => material;
            set
            {
                if (value is { Destroyed: true }) throw new InvalidOperationException("assigned a dead material");
                material = value;
            }
        }
        public Sprite sprite;
        public bool enabled, flipX;
        public int sortingLayerID, sortingOrder;
        public Color color;
    }

    public readonly record struct Vector2(float x, float y);
    public readonly record struct Vector3(float x, float y, float z);
    public readonly record struct Rect(float x, float y, float width, float height);
    public record struct Color(float r, float g, float b, float a)
    {
        public static Color white => new(1f, 1f, 1f, 1f);
    }

    public readonly record struct Color32(byte r, byte g, byte b, byte a);
    public enum TextureFormat { RGBA32 }
    public enum FilterMode { Bilinear, Point }
    public enum TextureWrapMode { Repeat, Clamp }
    public enum SpriteMeshType { Tight, FullRect }

    public class Texture2D : Object
    {
        public void Apply(bool updateMipmaps, bool makeNoLongerReadable) { }
        public int width, height, anisoLevel;
        public FilterMode filterMode;
        public TextureWrapMode wrapMode;
        internal Color32[] Pixels;
        internal static int GetPixels32Calls;

        public Texture2D(int width, int height, TextureFormat format, bool mipChain)
        {
            this.width = width;
            this.height = height;
        }

        public Color32[] GetPixels32()
        {
            GetPixels32Calls++;
#if ANDROID
            throw new MissingMethodException("Android GetPixels32 must not be called");
#else
            return (Color32[])Pixels.Clone();
#endif
        }
    }

    public class Sprite : Object
    {
        internal static int CreateCalls, FailAtCreate;
        public Texture2D texture;
        public Rect rect;
        public Vector2 pivot;
        public float pixelsPerUnit;

        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float ppu, uint extrude, SpriteMeshType meshType)
        {
            if (++CreateCalls == FailAtCreate) throw new InvalidOperationException("injected Sprite.Create fault");
            if (extrude != 0 || meshType != SpriteMeshType.FullRect) throw new InvalidOperationException("unapproved sprite mesh");
            return new Sprite { texture = texture, rect = rect,
                pivot = new Vector2(rect.width * pivot.x, rect.height * pivot.y), pixelsPerUnit = ppu };
        }
    }

    // Host-only decoder for the authored PNG profile (8-bit RGBA, non-interlaced).
    // Unlike the integration doubles, it reads actual IDAT pixels for palette assertions.
    public static class ImageConversion
    {
        internal static int Loads;
        internal static Func<byte[], byte[]> MutateInput;

        public static bool LoadImage(Texture2D texture, byte[] bytes, bool markNonReadable)
        {
            Loads++;
            if (MutateInput != null) bytes = MutateInput(bytes);
            if (markNonReadable || !PngHeader.TryReadDimensions(bytes, out int width, out int height)
                || bytes[24] != 8 || bytes[25] != 6 || bytes[26] != 0 || bytes[27] != 0 || bytes[28] != 0) return false;

            using var compressed = new MemoryStream();
            bool ended = false;
            for (int offset = 8; offset <= bytes.Length - 12;)
            {
                int length = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset));
                if (length < 0 || length > bytes.Length - offset - 12) return false;
                var type = bytes.AsSpan(offset + 4, 4);
                if (type.SequenceEqual("IDAT"u8)) compressed.Write(bytes, offset + 8, length);
                if (type.SequenceEqual("IEND"u8))
                {
                    ended = true;
                    break;
                }
                offset += length + 12;
            }
            if (!ended || compressed.Length == 0) return false;
            compressed.Position = 0;

            var pixels = new Color32[width * height];
            var previous = new byte[width * 4];
            var row = new byte[width * 4];
            using var image = new ZLibStream(compressed, CompressionMode.Decompress);
            for (int y = 0; y < height; y++)
            {
                int filter = image.ReadByte();
                if (filter is < 0 or > 4) return false;
                image.ReadExactly(row);
                for (int i = 0; i < row.Length; i++)
                {
                    int left = i >= 4 ? row[i - 4] : 0;
                    int up = previous[i];
                    int corner = i >= 4 ? previous[i - 4] : 0;
                    row[i] = unchecked((byte)(row[i] + (filter switch
                    {
                        0 => 0,
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        _ => Paeth(left, up, corner)
                    })));
                }
                for (int x = 0; x < width; x++)
                {
                    int i = x * 4;
                    pixels[(height - 1 - y) * width + x] = new Color32(row[i], row[i + 1], row[i + 2], row[i + 3]);
                }
                (previous, row) = (row, previous);
            }
            if (image.ReadByte() != -1) return false;
            texture.width = width;
            texture.height = height;
            texture.Pixels = pixels;
            return true;
        }

        private static int Paeth(int left, int up, int corner)
        {
            int estimate = left + up - corner;
            int a = Math.Abs(estimate - left);
            int b = Math.Abs(estimate - up);
            int c = Math.Abs(estimate - corner);
            return a <= b && a <= c ? left : b <= c ? up : corner;
        }
    }
}

namespace KingdomEnhancedMod
{
    internal sealed class KingdomEnhancedPlugin
    {
        internal static readonly KingdomEnhancedPlugin Instance = new();
        internal readonly Log LogSource = new();
    }

    internal sealed class Log
    {
        internal List<string> Warnings { get; } = new();
        internal void LogWarning(string message) => Warnings.Add(message);
    }
}
