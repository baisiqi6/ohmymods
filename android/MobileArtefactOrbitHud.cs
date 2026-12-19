using System.Collections.Generic;
using KingdomEnhancedMod;
using UnityEngine;
using TouchList = Il2CppSystem.Collections.Generic.List<UnityEngine.Touch>;

namespace OhMyMods.AndroidProbe;

internal static class MobileArtefactOrbitHud
{
    private static readonly TouchClaims Claims = new();
    private static readonly HashSet<int> BeganThisFrame = new();
    private static int _frame = -1;
    private static GUIStyle _label;
    private static Texture2D _background;
    private static GUIContent _backgroundContent;
    private static GUIStyle _backgroundStyle;

    private static bool Visible(FloatLayout layout, int playerIndex)
        => ProbeTicker.UiReady && !layout.Expanded && ArtefactOrbitRuntime.HasOrbitItemsForTouchButton(playerIndex);

    private static Rect Bounds(FloatLayout layout, int playerIndex)
    {
        float scale = layout.Scale;
        bool swap = Managers.IsP2Active && Menu.InstExists && Menu.Inst.coopSwapPlayers;
        bool top = Managers.IsP2Active && playerIndex == (swap ? 1 : 0);
        float y = top ? layout.SafeTop + 48f * scale : layout.SafeBottom - 108f * scale;
        return new Rect(layout.SafeRight - 112f * scale, y, 96f * scale, 48f * scale);
    }

    internal static void FilterTouches(ref TouchList touches)
    {
        if (touches == null) return;
        int frame = Time.frameCount;
        if (_frame != frame)
        {
            _frame = frame;
            BeganThisFrame.Clear();
        }
        var layout = ProbeTicker.Layout;
        bool show0 = Visible(layout, 0), show1 = Visible(layout, 1);
        var bounds0 = Bounds(layout, 0);
        var bounds1 = Bounds(layout, 1);
        TouchList filtered = null;
        for (int i = 0; i < touches.Count; i++)
        {
            Touch touch = touches[i];
            bool begins = touch.phase == TouchPhase.Began;
            bool ends = touch.phase is TouchPhase.Ended or TouchPhase.Canceled;
            var point = new Vector2(touch.position.x, Screen.height - touch.position.y);
            int target = !layout.HitBall(point.x, point.y)
                ? show0 && bounds0.Contains(point) ? 0 : show1 && bounds1.Contains(point) ? 1 : -1
                : -1;
            bool hit = BeganThisFrame.Contains(touch.fingerId) || target >= 0;
            if (Claims.Claim(frame, touch.fingerId, begins, ends, hit))
            {
                if (filtered == null)
                {
                    filtered = new TouchList();
                    for (int previous = 0; previous < i; previous++) filtered.Add(touches[previous]);
                }
                if (begins && target >= 0 && BeganThisFrame.Add(touch.fingerId))
                    ArtefactOrbitRuntime.TryTriggerTouchRotate(target);
            }
            else filtered?.Add(touch);
        }
        if (filtered != null) touches = filtered;
    }

    internal static void Draw(FloatLayout layout)
    {
        if (Event.current.type != EventType.Repaint) return;
        bool show0 = Visible(layout, 0), show1 = Visible(layout, 1);
        if (!show0 && !show1) return;
        if (_background == null) CreateBackground();
        _label ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        _label.normal.textColor = new Color(0.91f, 0.97f, 1f);
        _label.fontSize = Mathf.RoundToInt(18f * layout.Scale);
        Color old = GUI.color;
        GUI.color = Color.white;
        bool coop = Managers.IsP2Active;
        if (show0)
        {
            Rect rect = Bounds(layout, 0);
            GUI.Label(rect, _backgroundContent, _backgroundStyle);
            GUI.Label(rect, coop ? "1P 轮换" : "轮换", _label);
        }
        if (show1)
        {
            Rect rect = Bounds(layout, 1);
            GUI.Label(rect, _backgroundContent, _backgroundStyle);
            GUI.Label(rect, "2P 轮换", _label);
        }
        GUI.color = old;
    }

    private static void CreateBackground()
    {
        const int width = 96, height = 48;
        _background = new Texture2D(width, height, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        var rim = new Color(0.55f, 0.76f, 0.78f, 0.95f);
        var fill = new Color(0.08f, 0.15f, 0.22f, 0.94f);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float dx = x - Mathf.Clamp(x, 8f, width - 9f);
                float dy = y - Mathf.Clamp(y, 8f, height - 9f);
                float distance = dx * dx + dy * dy;
                if (distance <= 64f) _background.SetPixel(x, y, distance > 36f ? rim : fill);
                else _background.SetPixel(x, y, Color.clear);
            }
        _background.Apply(false, false);
        _backgroundContent = new GUIContent("") { image = _background };
        _backgroundStyle = new GUIStyle();
    }

    internal static void Reset()
    {
        Claims.Reset();
        BeganThisFrame.Clear();
        _frame = -1;
        _label = _backgroundStyle = null;
        _backgroundContent = null;
        if (_background != null) Object.Destroy(_background);
        _background = null;
    }
}
