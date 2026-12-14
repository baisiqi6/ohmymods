using System;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Passive population overlay; Draw consumes cached text only.</summary>
internal static class PopulationHud
{
    private const float Width = 330f, Row = 20f;
    private static readonly Color Ivory = new(0.95f, 0.92f, 0.84f);
    private static readonly Color Gold = new(0.93f, 0.78f, 0.47f);
    private static readonly string[] RoleNames = { "工匠", "弓箭手", "农民", "长枪兵", "忍者", "狂战士", "无业村民", "乞丐", "火枪手", "骑士随从", "侍从", "弩手", "宝石盾卫", "标枪兵", "狂战士队长" };
    private static readonly string[] StyleNames = { "中世纪", "死地", "幕府", "希腊", "北境", "埃及" };
    private static readonly string[] RoleText = new string[PopulationCounts.RoleCount], StyleText = new string[PopulationCounts.StyleCount + 1];
    private static readonly CachedLabel[] RoleLabels = CreateSlots(RoleText.Length), StyleLabels = CreateSlots(StyleText.Length);
    private static readonly CachedLabel TitleLabel = new(), ClientLabel = new(), KnightsLabel = new(),
        BarrelsLabel = new(), FireAmmoLabel = new();
    private static string _knightsText = "";
    private static string _barrelsText = "火药桶  —", _fireAmmoText = "希腊火弹药  —";
    private static int _barrels = -1, _fireAmmo = -1;
    private static GUIStyle _style;
    private static long _version = -1;
    private static CrossbowRecomputeState _crossbowState = CrossbowRecomputeState.Disabled;
    private static bool _valid, _clientUnavailable, _snapshotLogged, _faultLogged;
    private static float _retryAfter, _tickRetryAfter;

    internal static bool Visible => Enabled && _valid;
    internal static long Version { get; private set; }

    private static bool Enabled => ModConfig.Enabled != null && ModConfig.Enabled.Value
        && ModConfig.ShowPopulationHud != null && ModConfig.ShowPopulationHud.Value;

    internal static void Tick()
    {
        try
        {
            bool enabled = Enabled;
            if (enabled && UnscaledTimeNow() < _tickRetryAfter) { _valid = false; return; }
            bool ammoDemand = enabled || (ModConfig.Enabled != null && ModConfig.Enabled.Value
                && ((ModConfig.AutoRestockCatapultBarrelsEnabled != null && ModConfig.AutoRestockCatapultBarrelsEnabled.Value)
                    || (ModConfig.AutoRestockFireTowerAmmoEnabled != null && ModConfig.AutoRestockFireTowerAmmoEnabled.Value)));
#if BIE && IL2CPP && !ANDROID
            var managers = enabled || ammoDemand ? FrameWorldContext.Managers : null;
#elif IL2CPP
            var managers = enabled || ammoDemand ? Il2CppFastRead.ManagersInst() : null;
#else
            var managers = enabled || ammoDemand ? Managers.Inst : null;
#endif
            float now = UnscaledTimeNow();
            bool ammoReady = SiegeAmmoCounts.Refresh(managers, ammoDemand, now);
            int barrels = ammoReady ? SiegeAmmoCounts.Count(6) : -1;
            int fireAmmo = ammoReady ? SiegeAmmoCounts.Count(7) : -1;
            if (_barrels != barrels) { Version++; _barrels = barrels; _barrelsText = barrels >= 0 ? "火药桶  " + barrels : "火药桶  —"; }
            if (_fireAmmo != fireAmmo) { Version++; _fireAmmo = fireAmmo; _fireAmmoText = fireAmmo >= 0 ? "希腊火弹药  " + fireAmmo : "希腊火弹药  —"; }
            bool ready = PopulationCounts.Refresh(enabled ? managers : null, enabled, now);
            bool clientUnavailable = enabled && PopulationCounts.ClientUnavailable;
            if (clientUnavailable != _clientUnavailable) Version++;
            _clientUnavailable = clientUnavailable;
            _valid = enabled && (ready || _clientUnavailable);
            if (_clientUnavailable) return;
            // 弩手初始化状态（2026-09-29）：等待重算窗口显示状态文本（真实计数还没意义），
            // 其余状态一律显示 PopulationCounts 的真实计数。状态变化必须触发重绘——
            // 人口 Version 只跟踪已发布的人数快照，弩手状态单独参与缓存判定。
            CrossbowRecomputeState crossbowState = PatchRoles_Crossbowman.RecomputeState;
            if (!_valid || (_version == PopulationCounts.Version && _crossbowState == crossbowState)) return;
            Version++;
            _version = PopulationCounts.Version;
            _crossbowState = crossbowState;
            for (int i = 0; i < RoleText.Length; i++) RoleText[i] = RoleLine(i, crossbowState);
            for (int i = 0; i < StyleNames.Length; i++) StyleText[i] = StyleNames[i] + "  " + PopulationCounts.Style(i);
            StyleText[PopulationCounts.StyleCount] = PopulationCounts.UnknownKnights > 0 ? "待识别  " + PopulationCounts.UnknownKnights : "";
            _knightsText = "骑士  " + PopulationCounts.Knights;
            if (!_snapshotLogged)
            {
                _snapshotLogged = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[PopulationHUD] ready=true "
                    + string.Join("; ", RoleText) + "; " + _knightsText + "; " + string.Join("; ", StyleText));
            }
        }
        catch (Exception ex) { _valid = false; _tickRetryAfter = UnscaledTimeNow() + 1f; LogOnce(ex); }
    }

    private static float UnscaledTimeNow()
    {
#if BIE && IL2CPP && !ANDROID
        return FrameWorldContext.UnscaledTime;
#elif IL2CPP
        return Il2CppFastRead.UnscaledTimeNow();
#else
        return Time.unscaledTime;
#endif
    }

    internal static void Draw()
    {
        if (!_valid) return;
        Event ev = Event.current;
#if IL2CPP
        if (ReferenceEquals(ev, null) || Il2CppFastRead.EventTypeOf(ev) != EventType.Repaint || UnscaledTimeNow() < _retryAfter) return;
#else
        if (ReferenceEquals(ev, null) || ev.type != EventType.Repaint || UnscaledTimeNow() < _retryAfter) return;
#endif
        GUISkin savedSkin = GUI.skin;
#if IL2CPP
        Color savedColor = Il2CppFastRead.GuiColor, savedContent = Il2CppFastRead.GuiContentColor, savedBackground = Il2CppFastRead.GuiBackgroundColor;
        Matrix4x4 savedMatrix = Il2CppFastRead.GuiMatrix;
        bool savedEnabled = Il2CppFastRead.GuiEnabled, savedChanged = Il2CppFastRead.GuiChanged;
#else
        Color savedColor = GUI.color, savedContent = GUI.contentColor, savedBackground = GUI.backgroundColor;
        Matrix4x4 savedMatrix = GUI.matrix;
        bool savedEnabled = GUI.enabled, savedChanged = GUI.changed;
#endif
        int savedDepth = GUI.depth;
        try
        {
            EnsureStyle();
#if IL2CPP
            Il2CppFastRead.GuiColor = Il2CppFastRead.GuiContentColor = Il2CppFastRead.GuiBackgroundColor = Il2CppFastRead.ColorWhite;
            Il2CppFastRead.GuiEnabled = true;
#else
            GUI.color = GUI.contentColor = GUI.backgroundColor = Color.white;
            GUI.enabled = true;
#endif
            GUI.depth = -20;
#if IL2CPP
            int screenWidth = Il2CppFastRead.ScreenWidth(), screenHeight = Il2CppFastRead.ScreenHeight();
#else
            int screenWidth = Screen.width, screenHeight = Screen.height;
#endif
            Paint(screenWidth, screenHeight);
        }
        catch (Exception ex) { _style = null; _retryAfter = UnscaledTimeNow() + 1f; LogOnce(ex); }
        finally
        {
#if IL2CPP
            GUI.skin = savedSkin; Il2CppFastRead.GuiColor = savedColor; Il2CppFastRead.GuiContentColor = savedContent;
            Il2CppFastRead.GuiBackgroundColor = savedBackground; Il2CppFastRead.GuiMatrix = savedMatrix;
            Il2CppFastRead.GuiEnabled = savedEnabled; Il2CppFastRead.GuiChanged = savedChanged; GUI.depth = savedDepth;
#else
            GUI.skin = savedSkin; GUI.color = savedColor; GUI.contentColor = savedContent;
            GUI.backgroundColor = savedBackground; GUI.matrix = savedMatrix;
            GUI.enabled = savedEnabled; GUI.changed = savedChanged; GUI.depth = savedDepth;
#endif
        }
    }

#if BIE && !ANDROID
    internal static void PaintOverlay(HudUguiOverlay.View view, int screenWidth, int screenHeight)
        => Paint(screenWidth, screenHeight, view);
#endif

    private static void Paint(int screenWidth, int screenHeight
#if BIE && !ANDROID
        , HudUguiOverlay.View view = null
#endif
        )
    {
        float scale = Math.Min(Math.Clamp(Math.Min(screenWidth / 1280f, screenHeight / 720f), 0.45f, 2f),
            Math.Max(1f, screenWidth - 24f) / (Width + 16f));
#if BIE && !ANDROID
        if (view != null) view.Begin(scale);
        else
#endif
#if IL2CPP
            Il2CppFastRead.GuiMatrix = Il2CppFastRead.ScaleMatrix(scale);
#else
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
#endif
        const float x = 16f, y = 76f;
        Text(x, 54f, TitleLabel, "本岛人数", Gold);
        if (_clientUnavailable)
        {
            Text(x, y, ClientLabel, "联机客机人数暂不可用", Ivory, Width);
#if BIE && !ANDROID
            view?.End();
#endif
            return;
        }
        for (int i = 0; i < RoleText.Length; i++)
            Text(x + (i % 2) * 165f, y + (i / 2) * Row, RoleLabels[i], RoleText[i], Ivory);
        int roleRows = (RoleText.Length + 1) / 2;
        Text(x, y + roleRows * Row + 6f, KnightsLabel, _knightsText, Gold);
        for (int i = 0; i < StyleText.Length; i++)
            if (!string.IsNullOrEmpty(StyleText[i]))
                Text(x + (i % 2) * 165f, y + (roleRows + 1) * Row + 6f + (i / 2) * Row, StyleLabels[i], StyleText[i], Ivory);
        int styleEntries = string.IsNullOrEmpty(StyleText[PopulationCounts.StyleCount])
            ? PopulationCounts.StyleCount : StyleText.Length;
        float ammoY = y + (roleRows + 1 + (styleEntries + 1) / 2) * Row + 12f;
        Text(x, ammoY, BarrelsLabel, _barrelsText, Ivory);
        Text(x + 165f, ammoY, FireAmmoLabel, _fireAmmoText, Ivory);
#if BIE && !ANDROID
        view?.End();
#endif

        void Text(float x, float y, CachedLabel slot, string text, Color color, float width = 161f)
        {
#if BIE && !ANDROID
            if (view != null) { view.Label(x, y, width, Row, text, 15, color); return; }
#endif
            Label(x, y, slot, text, color, width);
        }
    }

    /// <summary>
    /// 弩手行显示语义（2026-09-29）：等待重算期间显示状态文本；Completed/Disabled 显示真实计数；
    /// Failed 显示真实计数 + "（部分未完成）"。计数一律来自 PopulationCounts（全岛真实数，显示层
    /// 绝不伪造非零）；"（部分未完成）"指本次读档重算的选中批次未全部提交/生效（selected vs
    /// applied/active 口径），不是全岛弩手统计缺口。
    /// </summary>
    private static string RoleLine(int index, CrossbowRecomputeState crossbowState)
    {
        if (index != PopulationCounts.CrossbowmanRole) return RoleNames[index] + "  " + PopulationCounts.Role(index);
        if (crossbowState == CrossbowRecomputeState.Waiting) return RoleNames[index] + "  等待重算";
        string suffix = crossbowState == CrossbowRecomputeState.Failed ? "（部分未完成）" : "";
        return RoleNames[index] + "  " + PopulationCounts.Role(index) + suffix;
    }

    private static void EnsureStyle()
    {
        if (_style != null) return;
        // Inherit the game's native fallback font chain, including CJK, without external font discovery.
        _style = new GUIStyle(GUI.skin.label)
        {
            fontSize = 15, fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleLeft,
            padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0),
            wordWrap = false, richText = false, clipping = TextClipping.Clip
        };
#if IL2CPP
        _style.normal.textColor = Il2CppFastRead.ColorWhite;
#else
        _style.normal.textColor = Color.white;
#endif
    }

    private static CachedLabel[] CreateSlots(int count)
    {
        var slots = new CachedLabel[count];
        for (int i = 0; i < slots.Length; i++) slots[i] = new CachedLabel();
        return slots;
    }

    private sealed class CachedLabel
    {
        private string _text;
        private GUIContent _content;

        internal GUIContent Resolve(string text)
        {
            text ??= "";
            if (_content != null && ReferenceEquals(_text, text)) return _content;
            if (_content == null) _content = new GUIContent(text);
            else if (!string.Equals(_text, text, StringComparison.Ordinal)) _content.text = text;
            _text = text;
            return _content;
        }
    }

    private static void Label(float x, float y, CachedLabel slot, string text, Color color, float width = 161f)
    {
        GUIContent content = slot.Resolve(text);
#if IL2CPP
        Il2CppFastRead.GuiContentColor = new Color(0f, 0f, 0f, 0.55f);
#else
        GUI.contentColor = new Color(0f, 0f, 0f, 0.55f);
#endif
        GUI.Label(new Rect(x + 1, y + 1, width, Row), content, _style);
#if IL2CPP
        Il2CppFastRead.GuiContentColor = color;
#else
        GUI.contentColor = color;
#endif
        GUI.Label(new Rect(x, y, width, Row), content, _style);
    }

    private static void LogOnce(Exception ex)
    {
        if (_faultLogged) return;
        _faultLogged = true;
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[PopulationHUD] unavailable: " + ex.GetType().Name); }
        catch { }
    }
}
