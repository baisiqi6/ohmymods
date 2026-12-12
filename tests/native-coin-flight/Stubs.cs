// The shared tax fixture models GameObject, currency, biome swaps and Animator.
// These extra Unity surface types allow the real mailbox visual to link.
namespace UnityEngine
{
    public static class ImageConversion
    {
        public static bool LoadImage(Texture2D texture, byte[] bytes, bool markNonReadable)
            => throw new System.NotSupportedException("Coin tests do not load the mailbox or bird atlases");
    }

    public enum EventType { Repaint }
    public enum TextAnchor { MiddleCenter }
    public enum FontStyle { Bold }

    public class Event
    {
        public static Event current => null;
        public EventType type => EventType.Repaint;
    }

    public class Camera
    {
        public static Camera main => null;
        public Rect pixelRect => default;
        public Vector3 WorldToScreenPoint(Vector3 position) => position;
    }

    public static class Screen
    {
        public static int height => 0;
    }

    public class GUIStyle(GUIStyle source)
    {
        public GUIStyle sourceStyle = source;
        public TextAnchor alignment;
        public FontStyle fontStyle;
        public int fontSize;
        public GUIStyleState normal = new();
    }

    public class GUIStyleState
    {
        public Color textColor;
    }

    public static class GUI
    {
        public sealed class Skin { public GUIStyle label = new(null); }
        public static Skin skin = new();
        public static Color color;
        public static void Label(Rect rect, string label, GUIStyle style) { }
    }

    public static class Mathf
    {
        public static float Clamp01(float value) => System.Math.Clamp(value, 0f, 1f);
    }
}
