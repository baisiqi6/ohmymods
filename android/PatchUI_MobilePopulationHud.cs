using System;
using UnityEngine;

namespace OhMyMods.AndroidProbe;

internal static class PatchUI_MobilePopulationHud
{
    private static readonly Color Ivory = new Color(.95f, .92f, .84f, 1f);
    private static readonly Color Gold = new Color(.93f, .78f, .47f, 1f);
    private static readonly Color Shadow = new Color(0f, 0f, 0f, .55f);
    private static readonly Color White = new Color(1f, 1f, 1f, 1f);
    private static readonly CachedLabel TitleLabel = new();
    private static readonly CachedLabel ClientLabel = new();
    private static readonly CachedLabel KnightsLabel = new();
    private static readonly CachedLabel BarrelsLabel = new();
    private static readonly CachedLabel FireAmmoLabel = new();
    private static readonly CachedLabel[] RoleLabels = CreateSlots(KingdomEnhancedMod.PopulationCounts.RoleCount);
    private static readonly CachedLabel[] StyleLabels = CreateSlots(KingdomEnhancedMod.PopulationCounts.StyleCount + 1);
    private static GUIStyle style;

    internal static void Draw(FloatLayout layout, bool clientUnavailable, string[] roles, string knights,
        string[] styles, int styleCount, string barrels, string fireAmmo)
    {
        if (Event.current == null || Event.current.type != EventType.Repaint) return;
        float scale = layout.Scale;
        float x = layout.SafeLeft + 12f * scale;
        float y = layout.SafeTop + 56f * scale;
        float availableWidth = layout.SafeRight - x - 12f * scale;
        float width = Math.Min(330f * scale, availableWidth);
        if (width <= 120f * scale || y + 40f * scale > layout.SafeBottom) return;

        int rows = clientUnavailable ? 1 : 3 + (roles.Length + 1) / 2 + (styleCount + 1) / 2;
        float height = Math.Min(20f * scale, (layout.SafeBottom - y - 1f) / rows);
        float columnWidth = width / 2;
        var color = GUI.color;
        var contentColor = GUI.contentColor;
        try
        {
            if (style == null)
            {
                var created = new GUIStyle(GUI.skin.label);
                created.alignment = TextAnchor.MiddleLeft;
                created.wordWrap = false;
                style = created;
            }
            style.fontSize = Math.Max(1, (int)Math.Min(15f * scale, Math.Min(height - 1f, width / 22f)));
            GUI.color = White;

            if (clientUnavailable)
            {
                DrawLabel(x, y, width, height, ClientLabel, "联机客机人数暂不可用", Ivory);
                return;
            }

            DrawLabel(x, y, width, height, TitleLabel, "本岛人数", Gold);
            y += height;
            DrawColumns(roles, RoleLabels, roles.Length, x, ref y, columnWidth, height);
            DrawLabel(x, y, width, height, KnightsLabel, knights, Gold);
            y += height;
            DrawColumns(styles, StyleLabels, styleCount, x, ref y, columnWidth, height);
            DrawLabel(x, y, columnWidth, height, BarrelsLabel, barrels, Ivory);
            DrawLabel(x + columnWidth, y, columnWidth, height, FireAmmoLabel, fireAmmo, Ivory);
        }
        finally
        {
            GUI.color = color;
            GUI.contentColor = contentColor;
        }
    }

    private static CachedLabel[] CreateSlots(int count)
    {
        var slots = new CachedLabel[count];
        for (int i = 0; i < count; i++) slots[i] = new CachedLabel();
        return slots;
    }

    private static void DrawColumns(string[] lines, CachedLabel[] slots, int count, float x, ref float y, float width, float height)
    {
        int limit = Math.Min(count, slots.Length);
        for (int i = 0; i < limit; i += 2)
        {
            DrawLabel(x, y, width, height, slots[i], lines[i], Ivory);
            if (i + 1 < limit) DrawLabel(x + width, y, width, height, slots[i + 1], lines[i + 1], Ivory);
            y += height;
        }
    }

    private static void DrawLabel(float x, float y, float width, float height, CachedLabel slot, string line, Color color)
    {
        GUIContent content = slot.Resolve(line);
        GUI.contentColor = Shadow;
        GUI.Label(new Rect(x + 1f, y + 1f, width, height), content, style);
        GUI.contentColor = color;
        GUI.Label(new Rect(x, y, width, height), content, style);
    }

    private sealed class CachedLabel
    {
        private string text;
        private GUIContent content;

        internal GUIContent Resolve(string next)
        {
            next ??= "";
            if (content != null && ReferenceEquals(text, next)) return content;
            if (content == null) content = new GUIContent(next);
            else if (!string.Equals(text, next, StringComparison.Ordinal)) content.text = next;
            text = next;
            return content;
        }
    }
}
