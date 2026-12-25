using System;
using UnityEngine;

namespace KingdomEnhancedMod
{
    /// <summary>
    /// 设置面板共享样式（PC ModPanel 与 Android 公共面板单一来源，Issue #144）。
    ///
    /// 只创建自有资源：原生皮肤副本（字体链来自调用方传入的 GUI.skin）、1x1 纹理与派生
    /// GUIStyle。不读写 GUI.skin / GUI.matrix / GUI.enabled / GUI.depth 等全局状态——持有者
    /// （PC ModPanel / Android MobileModPanel）负责设置与恢复。SetScale 只改本对象持有的字号
    /// 与内边距：PC 传 1（其 GUI.matrix 已按屏缩放），Android 传 Layout.Scale（identity matrix）。
    ///
    /// Create 为事务式：全部构建成功才提交；失败时销毁已建对象后重抛，缓存不会被半成品污染。
    /// Dispose 只销毁本对象创建的资源，不触碰任何全局对象。
    /// </summary>
    internal sealed class ModPanelStyles : IDisposable
    {
        private static readonly ModPanelPalette DefaultPalette = new ModPanelPalette(ModPanelThemeMode.Campfire);
        internal static readonly Color Gold = DefaultPalette.Orange;
        internal static readonly Color Text = DefaultPalette.Cream;
        internal static readonly Color Muted = DefaultPalette.Muted;
        internal static readonly Color PanelBack = DefaultPalette.Panel;
        internal static readonly Color CardBack = DefaultPalette.Plank;
        internal static readonly Color TrackColor = DefaultPalette.Slot;
        internal static readonly Color ThumbColor = DefaultPalette.Orange;
        internal static readonly Color ValueDark = DefaultPalette.Outline;

        // 基准字号与内边距；SetScale(1) 复现 PC 原字号（22/30/17/21/22/19）。
        private const int LabelSize = 22, TitleSize = 30, MutedSize = 17, ValueSize = 21, TabSize = 22, ButtonSize = 19, NavSize = 18, CompactTitleSize = 22;
        private const int LabelPadX = 8, LabelPadY = 2, NavPadX = 4, NavPadY = 2;

        internal GUISkin Skin;
        internal GUIStyle Label;
        internal GUIStyle Title;
        // 窄端派生：换行标题（CalcHeight 真实折行）与 22 号紧凑面板标题；PC 不使用这两个。
        internal GUIStyle NarrowLabel;
        internal GUIStyle CompactTitle;
        internal GUIStyle MutedLabel;
        internal GUIStyle Value;
        internal GUIStyle ValueOn;
        internal GUIStyle Tab;
        internal GUIStyle ActiveTab;
        internal GUIStyle Button;
        internal GUIStyle Card;
        // 窄端导航 chip 变体：同调色板，居中、更小字号（Android 固定外框的分类短行）。
        internal GUIStyle NavTab;
        internal GUIStyle NavActiveTab;
        internal Texture2D BackTexture;
        internal Texture2D CardTexture;
        internal Texture2D GoldTexture;
        internal Texture2D TrackTexture;
        internal Texture2D ThumbTexture;

        internal ModPanelThemeMode ThemeMode { get; private set; }
        internal ModPanelPalette Palette => Assets.Palette;
        internal ModPanelPixelAssets Assets { get; private set; }
        internal GUIStyle SectionTitle, ParchmentLabel, ParchmentSeal, LockedBadge, PlankLabel, ActivePlankLabel, SmallMuted;
#if !ANDROID
        internal GUIStyle TransparentSlider, TransparentThumb, HitButton;
#endif
        private ModPanelPixelAssets campfire, moonlit;
        private bool disposed;

        private ModPanelStyles() { }

        internal static ModPanelStyles Create(GUISkin source) => Create(source, ModPanelThemeMode.Campfire);

        internal static ModPanelStyles Create(GUISkin source, ModPanelThemeMode mode)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var styles = new ModPanelStyles();
            try
            {
                styles.Skin = UnityEngine.Object.Instantiate(source);
                styles.Skin.hideFlags = HideFlags.HideAndDontSave;
                GUISkin skin = styles.Skin;
                styles.Label = Style(skin.label, LabelSize, Text);
                styles.NarrowLabel = new GUIStyle(styles.Label) { wordWrap = true };
                styles.Title = Style(skin.label, TitleSize, Text);
                styles.Title.fontStyle = FontStyle.Bold;
                styles.CompactTitle = new GUIStyle(styles.Title) { fontSize = CompactTitleSize };
                styles.MutedLabel = Style(skin.label, MutedSize, Muted);
                styles.MutedLabel.wordWrap = true;
#if ANDROID
                styles.Value = Style(skin.label, ValueSize, Text);
                styles.Value.wordWrap = true;
                styles.Tab = Style(skin.label, TabSize, Text);
#else
                styles.Value = Style(skin.box, ValueSize, Text);
                styles.Tab = Style(skin.button, TabSize, Text);
#endif
                styles.Value.alignment = TextAnchor.MiddleCenter;
                styles.ValueOn = new GUIStyle(styles.Value) { fontStyle = FontStyle.Bold };
                styles.ActiveTab = new GUIStyle(styles.Tab) { fontStyle = FontStyle.Bold };
                styles.Button = new GUIStyle(styles.Tab) { fontSize = ButtonSize, alignment = TextAnchor.MiddleCenter };
                styles.Card = new GUIStyle(skin.box);
                styles.NavTab = new GUIStyle(styles.Tab) { fontSize = NavSize, alignment = TextAnchor.MiddleCenter };
                styles.NavActiveTab = new GUIStyle(styles.ActiveTab) { fontSize = NavSize, alignment = TextAnchor.MiddleCenter };
                styles.SectionTitle = Style(skin.label, NavSize, DefaultPalette.Section);
                styles.SectionTitle.fontStyle = FontStyle.Bold;
                styles.ParchmentLabel = Style(skin.label, MutedSize, DefaultPalette.ParchmentInk);
                styles.ParchmentLabel.wordWrap = true;
                styles.ParchmentSeal = Style(skin.label, ButtonSize, DefaultPalette.ParchmentInk);
                styles.ParchmentSeal.fontStyle = FontStyle.Bold;
                styles.LockedBadge = Style(skin.label, MutedSize, Muted);
                styles.LockedBadge.alignment = TextAnchor.MiddleCenter;
                styles.LockedBadge.wordWrap = true;
                styles.PlankLabel = Style(skin.label, TabSize, Text);
                styles.ActivePlankLabel = new GUIStyle(styles.PlankLabel) { fontStyle = FontStyle.Bold };
                styles.SmallMuted = Style(skin.label, MutedSize, Muted);
                styles.SmallMuted.wordWrap = true;
#if !ANDROID
                styles.TransparentSlider = new GUIStyle { fixedHeight = 4f };
                styles.TransparentThumb = new GUIStyle { fixedWidth = 12f, fixedHeight = 18f, stretchWidth = false };
                styles.HitButton = new GUIStyle();
                skin.horizontalSlider.fixedHeight = 4f;
                WriteOffset(skin.horizontalSlider.margin, 0, 0, 0, 0);
                skin.horizontalSliderThumb.fixedWidth = 12f;
                skin.horizontalSliderThumb.fixedHeight = 18f;
                WriteOffset(skin.horizontalSlider.padding, 0, 0, 0, 0);
                WriteOffset(skin.horizontalSliderThumb.padding, 0, 0, 0, 0);
                WriteOffset(skin.horizontalSliderThumb.overflow, 0, 0, 0, 0);
                skin.verticalScrollbar.fixedWidth = 16f;
                skin.verticalScrollbarThumb.fixedWidth = 16f;
                skin.verticalScrollbarThumb.fixedHeight = 0f;
                skin.verticalScrollbarThumb.stretchHeight = true;
                WriteOffset(skin.verticalScrollbarThumb.overflow, 0, 0, 0, 0);
#endif
                styles.SetTheme(mode);
                styles.SetScale(1f);
                return styles;
            }
            catch
            {
                styles.Dispose();
                throw;
            }
        }

        internal void SetTheme(ModPanelThemeMode mode)
        {
            if (Assets != null && ThemeMode == mode) return;
            Assets = mode == ModPanelThemeMode.Moonlit
                ? (moonlit ??= new ModPanelPixelAssets(mode))
                : (campfire ??= new ModPanelPixelAssets(mode));
            ThemeMode = mode;
            var p = Palette;
            BackTexture = Assets.Panel;
            CardTexture = Assets.Plank;
            GoldTexture = Assets.Orange;
            TrackTexture = Assets.Slot;
            ThumbTexture = Assets.Orange;
            foreach (GUIStyle style in new[] { Label, NarrowLabel, Title, CompactTitle, Value, Tab, Button, NavTab, PlankLabel })
                TextColor(style, p.Cream);
            foreach (GUIStyle style in new[] { MutedLabel, SmallMuted, LockedBadge })
                TextColor(style, p.Muted);
            foreach (GUIStyle style in new[] { ValueOn, ActiveTab, NavActiveTab, ActivePlankLabel })
                TextColor(style, p.Outline);
            TextColor(SectionTitle, p.Section);
            TextColor(ParchmentLabel, p.ParchmentInk);
            TextColor(ParchmentSeal, p.ParchmentInk);
#if !ANDROID
            Background(Value, Assets.Slot, Assets.Slot, Assets.Slot);
            Background(ValueOn, Assets.Orange, Assets.Orange, Assets.Orange);
            Background(Card, Assets.Plank, Assets.Plank, Assets.Plank);
            foreach (GUIStyle style in new[] { Tab, Button, NavTab })
                Background(style, Assets.Plank, Assets.PlankHi, Assets.RowHover);
            foreach (GUIStyle style in new[] { ActiveTab, NavActiveTab })
                Background(style, Assets.Orange, Assets.OrangeHi, Assets.OrangeSh);
            Background(Skin.horizontalSlider, Assets.Slot, Assets.Slot, Assets.Slot);
            Background(Skin.horizontalSliderThumb, Assets.FlagThumb, Assets.FlagThumb, Assets.FlagThumb);
            Background(Skin.verticalScrollbar, Assets.Slot, Assets.Slot, Assets.Slot);
            Background(Skin.verticalScrollbarThumb, Assets.PlankHi, Assets.Orange, Assets.OrangeSh);
            Background(Skin.verticalScrollbarUpButton, Assets.Plank, Assets.PlankHi, Assets.RowHover);
            Background(Skin.verticalScrollbarDownButton, Assets.Plank, Assets.PlankHi, Assets.RowHover);
            foreach (GUIStyle style in new[] { TransparentSlider, TransparentThumb, HitButton })
                Background(style, Assets.Transparent, Assets.Transparent, Assets.Transparent);
#endif
        }

        private static void TextColor(GUIStyle style, Color color)
        {
            style.normal.textColor = color;
            style.hover.textColor = color;
            style.active.textColor = color;
#if !ANDROID
            style.focused.textColor = color;
            style.onNormal.textColor = color;
            style.onHover.textColor = color;
            style.onActive.textColor = color;
            style.onFocused.textColor = color;
#endif
        }

#if !ANDROID
        private static void Background(GUIStyle style, Texture2D normal, Texture2D hover, Texture2D active)
        {
            style.normal.background = style.focused.background = style.onNormal.background = style.onFocused.background = normal;
            style.hover.background = style.onHover.background = hover;
            style.active.background = style.onActive.background = active;
            WriteOffset(style.border, 0, 0, 0, 0);
        }
#endif

        /// <summary>只改本对象持有的字号与内边距；不动任何全局状态。PC 传 1，Android 传 Layout.Scale。</summary>
        internal void SetScale(float scale)
        {
            int F(int baseSize) => Mathf.Max(8, (int)(baseSize * scale));
            int P(int basePad) => Mathf.Max(1, (int)(basePad * scale));
            Label.fontSize = F(LabelSize);
            NarrowLabel.fontSize = F(LabelSize);
            Title.fontSize = F(TitleSize);
            CompactTitle.fontSize = F(CompactTitleSize);
            MutedLabel.fontSize = F(MutedSize);
            Value.fontSize = F(ValueSize);
            ValueOn.fontSize = F(ValueSize);
            Tab.fontSize = F(TabSize);
            ActiveTab.fontSize = F(TabSize);
            Button.fontSize = F(ButtonSize);
            NavTab.fontSize = F(NavSize);
            NavActiveTab.fontSize = F(NavSize);
            SectionTitle.fontSize = F(NavSize);
            ParchmentLabel.fontSize = F(16);
            ParchmentSeal.fontSize = F(ButtonSize);
            LockedBadge.fontSize = F(15);
            PlankLabel.fontSize = F(ButtonSize);
            ActivePlankLabel.fontSize = F(ButtonSize);
            SmallMuted.fontSize = F(15);
            int labelPadX = P(LabelPadX), labelPadY = P(LabelPadY);
            WriteOffset(Label.padding, labelPadX, labelPadX, labelPadY, labelPadY);
            WriteOffset(NarrowLabel.padding, labelPadX, labelPadX, labelPadY, labelPadY);
            WriteOffset(Title.padding, labelPadX, labelPadX, labelPadY, labelPadY);
            WriteOffset(CompactTitle.padding, labelPadX, labelPadX, labelPadY, labelPadY);
            WriteOffset(MutedLabel.padding, labelPadX, labelPadX, labelPadY, labelPadY);
            WriteOffset(Value.padding, labelPadX, labelPadX, labelPadY, labelPadY);
            WriteOffset(ValueOn.padding, labelPadX, labelPadX, labelPadY, labelPadY);
            WriteOffset(Tab.padding, labelPadX, labelPadX, labelPadY, labelPadY);
            WriteOffset(ActiveTab.padding, labelPadX, labelPadX, labelPadY, labelPadY);
            WriteOffset(Button.padding, labelPadX, labelPadX, labelPadY, labelPadY);
            int navPadX = P(NavPadX), navPadY = P(NavPadY);
            WriteOffset(NavTab.padding, navPadX, navPadX, navPadY, navPadY);
            WriteOffset(NavActiveTab.padding, navPadX, navPadX, navPadY, navPadY);
            foreach (GUIStyle style in new[] { SectionTitle, ParchmentLabel, ParchmentSeal, LockedBadge, PlankLabel, ActivePlankLabel, SmallMuted })
                WriteOffset(style.padding, navPadX, navPadX, navPadY, navPadY);
        }

        /// <summary>
        /// 共享文本测量：Android 端旧 GUIStyle.CalcSize 的 icall 已被 strip，改用真 native 的
        /// CalcSizeWithConstraints(content, zero)（inf 约束在该实现下结果不一致，不可用）；
        /// PC 端保持原 CalcSize。全部 consumer 只经此一处，无各自绕开。
        /// </summary>
        internal static Vector2 MeasureSize(GUIStyle style, GUIContent content)
        {
#if ANDROID
            return style.CalcSizeWithConstraints(content, Vector2.zero);
#else
            return style.CalcSize(content);
#endif
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            DestroyOwned(Skin);
            campfire?.Dispose();
            moonlit?.Dispose();
            campfire = moonlit = Assets = null;
            Skin = null;
            BackTexture = CardTexture = GoldTexture = TrackTexture = ThumbTexture = null;
        }

        private static GUIStyle Style(GUIStyle source, int size, Color color)
        {
            var style = new GUIStyle(source);
            style.fontSize = size;
            style.normal.textColor = color;
            style.alignment = TextAnchor.MiddleLeft;
            WriteOffset(style.padding, LabelPadX, LabelPadX, LabelPadY, LabelPadY);
            return style;
        }

        // GUIStyle 的 padding/margin/overflow 整体赋值在 interop 下经 GUIStyle::AssignRectOffset_Injected
        // 桥，该 icall 在当前 loader 构建未注册（设备首启开面板即崩，Issue #144）。改为经 getter 取回
        // 该 style 自有的 RectOffset 后逐字段写同值：字段 setter 不经过缺失桥，写值语义与整体赋值等价。
        // 每个 style 必须各自调 getter 取自己的 RectOffset，不得复用共享实例。
        internal static void WriteOffset(RectOffset offset, int left, int right, int top, int bottom)
        {
            offset.left = left;
            offset.right = right;
            offset.top = top;
            offset.bottom = bottom;
        }

        private static void DestroyOwned(UnityEngine.Object value)
        {
            if (value != null) UnityEngine.Object.Destroy(value);
        }
    }
}
