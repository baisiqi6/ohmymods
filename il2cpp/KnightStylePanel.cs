// 骑士风格分配面板（knight-style-panel-20260922）：ModPanel 新分区「骑士」。
//
// 与身份系统的分工（硬边界，勿越权）：
//  * 功能 A（首见自动均匀分配）在 KnightIdentityRuntime.AssignFirstSeenUniform，由既有 5s IntegrityPass
//    在 PrimeExisting 之前调用；本文件只负责面板展示与重派（用户动作），绝不参与自动分配判定。
//  * 功能 B（本文件）：六行 = 风格名 + 预览小图（SetPreview 可替换；缺资产=纯色占位）+ [−]/[+] 步进器；
//    剩余池 = 当前范围可分配骑士数 − 六行之和（只读）。+ 仅池>0 且该风格可用时可点、− 仅该行>0 可点。
//    「均分剩余」把池逐枚摊到当前最少的可用行；「全部重洗」开关默认关。
//    应用：剩余池先归入当前世界的原生风格（不可用时回退）→ 按六行目标对当前范围骑士一次性重派（保留式=已确认
//    且配额容得下的随机保留、超出配额与零记录者随机填剩余配额；重洗开=全部参与随机）→ 复用既有表现
//    路径 → unresolved 上下文挂设计 C pending、已解析上下文挂用户修订 pending → 一次性日志。
//    应用按钮在门不满足时禁用并提示原因。
//  * 设计 C（用户锚定再基线化）与用户修订（已解析岛同 epoch 修订链）的写入都在运行时的 SaveBridge 内
//    （save 形态 JSON、旧记录全保留、证据缺口/失败 pending 保持不写）；本文件只在应用成功后按 binding
//    状态挂对应 pending 并如实提示玩家。修订号由写入路径从重读的盘上取「该 context 最大修订号 + 1」
//    （两次 apply 未保存只 bump 一次）。
//
// 权限与口径：
//  * 仅单机/主机 authority 可用；NetworkBigBoss.IsOnline 时整分区禁用（灰显 + 提示），不做 nonce 确认链。
//  * 本面板的骑士集合 = 当前 world 内实测归属的 tagKnight（可读写身份的对象）；「待识别」= 其中尚无
//    身份记录者。HUD「待识别」统计「无已解析风格」的骑士，常见状态下两者一致；本岛存在侍从等非 tagKnight
//    的 Knight 组件对象时，面板在剩余池行脚注 HUD 骑士计数供对照（侍从不可分配，绝不进入重派）。
//  * 持久化语义与现行一切身份写入一致：运行时收据+表现即时生效；持久化走既有 Save 桥/LoadSeed flush
//    ——应用后到下次原生保存前退出=丢弃；不存在也不要求 per-knight 即时写档 API。GUID 策略：已有收据
//    保留 GUID 只改 style（档案历史留同 GUID 异 style 记录）；零记录才铸新 GUID。
//  * 名单在面板打开期间变化：不做实时跟随，下次打开或切换范围时刷新；应用时按现场复核，成员不符
//    一律拒绝并提示。

using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace KingdomEnhancedMod;

internal enum KnightStyleScope { All = 0, Left = 1, Right = 2 }

/// <summary>
/// 面板会话状态与纯算式（无 Unity 依赖，测试可直接驱动）：
/// 六行目标/剩余池守恒、步进器使能、均分剩余、应用前剩余归入指定风格、保留式/全重洗重派。
/// </summary>
internal sealed class KnightStylePanelCore
{
    internal const int StyleCount = 6;
    internal const int MedievalStyle = 0, DeadlandsStyle = 1, ShogunStyle = 2;
    internal const int GreeceStyle = 3, NorseStyle = 4, EgyptStyle = 5;
    internal const int EgyptBiomeIndex = 6;

    internal static int ResolveDefaultStyleForBiome(int biomeIndex) => biomeIndex switch
    {
        0 => MedievalStyle,
        1 => ShogunStyle,
        2 => DeadlandsStyle,
        3 => NorseStyle,
        5 => GreeceStyle,
        EgyptBiomeIndex => EgyptStyle,
        _ => GreeceStyle,
    };

    private readonly int[] _targets = new int[StyleCount];
    private readonly int[] _confirmed = new int[StyleCount];
    private int _knights;

    internal int Knights { get { return _knights; } }

    internal int Target(int style) { return (uint)style < StyleCount ? _targets[style] : 0; }

    internal int Confirmed(int style) { return (uint)style < StyleCount ? _confirmed[style] : 0; }

    internal int Pool
    {
        get
        {
            int pool = _knights - Sum(_targets);
            return pool > 0 ? pool : 0;
        }
    }

    /// <summary>重置为一次刷新结果：knights = 本岛可分配骑士数；confirmed = 各风格已确认数（和应 ≤ knights）。</summary>
    internal void Reset(int knights, int[] confirmedByStyle)
    {
        _knights = knights < 0 ? 0 : knights;
        for (int i = 0; i < StyleCount; i++)
        {
            int value = confirmedByStyle != null && (uint)i < confirmedByStyle.Length && confirmedByStyle[i] > 0
                ? confirmedByStyle[i] : 0;
            _confirmed[i] = value;
            _targets[i] = value;
        }
        int confirmedTotal = Sum(_targets);
        if (confirmedTotal > _knights)
        {
            // 数据自相矛盾（已确认 > 总数）：只修正总数用于守恒显示；应用会因目标和不等于现场人数被门拒绝。
            _knights = confirmedTotal;
        }
    }

    internal bool CanAdd(int style) { return (uint)style < StyleCount && Pool > 0; }

    internal bool CanRemove(int style) { return (uint)style < StyleCount && _targets[style] > 0; }

    /// <summary>从池里取一枚到该行（+ 按钮；使能由 CanAdd 物理保证守恒）。</summary>
    internal bool Add(int style)
    {
        if (!CanAdd(style)) return false;
        _targets[style]++;
        return true;
    }

    /// <summary>把该行一枚退回池（− 按钮；使能由 CanRemove 保证）。</summary>
    internal bool Remove(int style)
    {
        if (!CanRemove(style)) return false;
        _targets[style]--;
        return true;
    }

    /// <summary>把剩余池逐枚摊到当前最少的可用行（同数取下标小者）。</summary>
    internal void SpreadEvenly(Func<int, bool> isAvailable = null)
    {
        int guard = _knights; // 有界：每次循环池必然 -1
        while (Pool > 0 && guard-- > 0)
        {
            int best = -1;
            for (int i = 0; i < StyleCount; i++)
                if ((isAvailable == null || isAvailable(i)) && (best < 0 || _targets[i] < _targets[best])) best = i;
            if (best < 0) return;
            _targets[best]++;
        }
    }

    internal int[] ApplyTargets(out int folded) => ApplyTargets(GreeceStyle, out folded);

    /// <summary>应用目标：剩余池全部归入指定风格（越界回退希腊）；folded = 本次归入数。</summary>
    internal int[] ApplyTargets(int defaultStyle, out int folded)
    {
        int[] final = new int[StyleCount];
        Array.Copy(_targets, final, StyleCount);
        folded = Pool;
        final[(uint)defaultStyle < StyleCount ? defaultStyle : GreeceStyle] += folded;
        return final;
    }

    /// <summary>应用成功后把面板状态收敛为已应用目标（池=0；下次打开面板由刷新覆盖为实时值）。</summary>
    internal void SetTargets(int[] targets)
    {
        for (int i = 0; i < StyleCount; i++)
        {
            _targets[i] = targets != null && (uint)i < targets.Length && targets[i] > 0 ? targets[i] : 0;
        }
    }

    internal int[] CopyTargets()
    {
        int[] copy = new int[StyleCount];
        Array.Copy(_targets, copy, StyleCount);
        return copy;
    }

    /// <summary>
    /// 重派算式：currentStyles[i] = 第 i 名骑士当前风格（-1 = 零记录）；targets = 六风格目标（和必须等于人数）。
    /// 保留式：每个风格先按 min(现有, 配额) 随机保留，其余（超额者与零记录者）随机填剩余配额；
    /// allReroll = 全部参与随机（忽略现有）。返回每名骑士的目标风格（绝不 -1）。非法输入抛 ArgumentException。
    /// 熵源由调用方提供（私有 Guid 熵；绝不用 Unity random）：同熵源下结果确定，便于测试。
    /// </summary>
    internal static int[] Reassign(int[] currentStyles, int[] targets, bool allReroll, Func<uint> entropy)
    {
        if (currentStyles == null) throw new ArgumentNullException(nameof(currentStyles));
        if (targets == null || targets.Length != StyleCount)
            throw new ArgumentException("targets must have " + StyleCount + " entries", nameof(targets));
        if (entropy == null) throw new ArgumentNullException(nameof(entropy));

        int count = currentStyles.Length;
        int sum = 0;
        for (int i = 0; i < StyleCount; i++)
        {
            if (targets[i] < 0) throw new ArgumentException("targets must be non-negative", nameof(targets));
            sum += targets[i];
        }
        if (sum != count) throw new ArgumentException("targets must sum to the knight count", nameof(targets));

        int[] result = new int[count];
        for (int i = 0; i < count; i++) result[i] = -1;
        int[] left = new int[StyleCount];
        Array.Copy(targets, left, StyleCount);

        if (!allReroll)
        {
            List<int> holders = new List<int>();
            for (int style = 0; style < StyleCount; style++)
            {
                holders.Clear();
                for (int i = 0; i < count; i++)
                {
                    if (currentStyles[i] == style) holders.Add(i);
                }
                if (holders.Count == 0 || left[style] == 0) continue;
                int keep = holders.Count < left[style] ? holders.Count : left[style];
                Shuffle(holders, entropy);
                for (int h = 0; h < keep; h++)
                {
                    result[holders[h]] = style;
                    left[style]--;
                }
            }
        }

        List<int> free = new List<int>();
        for (int i = 0; i < count; i++) if (result[i] < 0) free.Add(i);
        List<int> slots = new List<int>(free.Count);
        for (int style = 0; style < StyleCount; style++)
        {
            for (int n = 0; n < left[style]; n++) slots.Add(style);
        }
        if (slots.Count != free.Count) throw new InvalidOperationException("panel reassignment lost slots");
        Shuffle(slots, entropy);
        for (int i = 0; i < free.Count; i++) result[free[i]] = slots[i];
        return result;
    }

    private static void Shuffle<T>(List<T> list, Func<uint> entropy)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = (int)(entropy() % (uint)(i + 1));
            T swap = list[i];
            list[i] = list[j];
            list[j] = swap;
        }
    }

    private static int Sum(int[] values)
    {
        int total = 0;
        for (int i = 0; i < values.Length; i++) total += values[i];
        return total;
    }
}

/// <summary>ModPanel「骑士」分区：六风格步进器 + 剩余池 + 重派应用（单机/主机；联机灰显）。</summary>
internal static class KnightStylePanel
{
    private const int StyleCount = KnightStylePanelCore.StyleCount;
#if !ANDROID
    private const float RowHeight = 36f;
    private const float RowControlHeight = 30f;
    private const float PreviewWidth = 44f, PreviewHeight = 30f;
#endif

    private static readonly string[] StyleNames = { "中世纪", "死地", "幕府", "希腊", "北境", "埃及" };
    private static readonly string[] StyleKeys = { "medieval", "deadlands", "shogun", "greece", "norse", "egypt" };

#if !ANDROID
    // 缺预览资产时的纯色占位（SetPreview 可随时替换为真实风格帧）
    private static readonly Color[] PlaceholderColors =
    {
        new Color(0.85f, 0.72f, 0.42f), new Color(0.55f, 0.35f, 0.72f), new Color(0.80f, 0.28f, 0.28f),
        new Color(0.36f, 0.63f, 0.85f), new Color(0.62f, 0.85f, 0.92f), new Color(0.90f, 0.74f, 0.30f),
    };
#endif

    private static readonly KnightStylePanelCore Core = new KnightStylePanelCore();
    private static readonly List<ScanMember> _scanMembers = new List<ScanMember>();
    private static readonly Texture2D[] Previews = new Texture2D[StyleCount];
#if !ANDROID
    private static GUIContent _measureContent;
    private static Texture2D[] _placeholders;
#endif
    private static bool _sectionVisible, _needsRefresh = true, _refreshed, _allReroll;
    private static bool _hasBinding, _contextUnresolved = true;
    private static string _blocked, _status, _contextKey;
    private static int _scanKnights, _unverified, _hudKnights = -1;
    private static KnightStyleScope _scope = KnightStyleScope.All;
    private static int _allCount, _leftCount, _rightCount;

    private readonly struct ScanMember
    {
        internal readonly Knight Knight;
        internal readonly long Lifetime;

        internal ScanMember(Knight knight, long lifetime)
        {
            Knight = knight;
            Lifetime = lifetime;
        }
    }

    // ---- 测试/诊断只读面（会话状态由本类拥有；写操作一律走 Refresh/Apply/SetSectionVisible）----

    internal static KnightStylePanelCore Session { get { return Core; } }
    internal static string Blocked { get { return _blocked; } }
    internal static string Status { get { return _status; } }
    internal static bool AllReroll { get { return _allReroll; } }
    internal static bool Refreshed { get { return _refreshed; } }
    internal static int ScanKnights { get { return _scanKnights; } }
    internal static int Unverified { get { return _unverified; } }
    internal static int HudKnights { get { return _hudKnights; } }
    internal static bool HasContextBinding { get { return _hasBinding; } }
    internal static bool ContextUnresolved { get { return _contextUnresolved; } }
    internal static string ContextKey { get { return _contextKey; } }
    internal static KnightStyleScope Scope => _scope;
    internal static int AllCount => _allCount;
    internal static int LeftCount => _leftCount;
    internal static int RightCount => _rightCount;

    internal static void SetScope(KnightStyleScope scope)
    {
        if (_scope == scope) return;
        _scope = scope;
        _status = null;
        _allReroll = false;
        Core.Reset(0, null);
        Refresh();
    }

    /// <summary>
    /// 面板预览图接口（可替换）：外部（资产提取流程/测试）可为某风格挂一张约 24×24 的帧。
    /// 未挂时使用纯色占位 + 风格名——面板不依赖任何新增资产即可工作。
    /// </summary>
    internal static void SetPreview(int style, Texture2D texture)
    {
        if ((uint)style >= StyleCount) return;
        Previews[style] = texture;
    }

    /// <summary>ModPanel 分区可见性通知：打开（false→true）时安排一次刷新（会话内不做实时跟随）。</summary>
    internal static void SetSectionVisible(bool visible)
    {
        if (visible && !_sectionVisible) _needsRefresh = true;
        if (!visible) _scanMembers.Clear();
        _sectionVisible = visible;
    }

    /// <summary>仅测试：清空会话状态（不写任何文件、不碰 Unity 对象；预览与占位纹理保持）。</summary>
    internal static void ResetForTests()
    {
        Core.Reset(0, null);
        _sectionVisible = false;
        _needsRefresh = true;
        _refreshed = false;
        _allReroll = false;
        _hasBinding = false;
        _contextUnresolved = true;
        _blocked = null;
        _status = null;
        _contextKey = null;
        _scope = KnightStyleScope.All;
        _allCount = _leftCount = _rightCount = 0;
        _scanMembers.Clear();
        _scanKnights = 0;
        _unverified = 0;
        _hudKnights = -1;
        for (int i = 0; i < StyleCount; i++) Previews[i] = null;
    }

#if ANDROID
    internal readonly struct MobileState
    {
        internal readonly bool SectionDisabled, Ready, AllReroll;
        internal readonly int PoolCount;
        internal readonly string Badge, Subtitle, Pool, Footer;

        internal MobileState(bool sectionDisabled, bool ready, bool allReroll, int poolCount,
            string badge, string subtitle, string pool, string footer)
        {
            SectionDisabled = sectionDisabled;
            Ready = ready;
            AllReroll = allReroll;
            PoolCount = poolCount;
            Badge = badge;
            Subtitle = subtitle;
            Pool = pool;
            Footer = footer;
        }
    }

    internal static MobileState PrepareMobileState()
    {
        bool online = Online();
        bool host = HostAuthority();
        if (!online && host && _needsRefresh) Refresh();
        bool sectionDisabled = !host || online;
        bool ready = !sectionDisabled && _refreshed && _blocked == null;

        string badge = _refreshed ? "已确认 " + ConfirmedTotal() + " / 骑士 " + _scanKnights : "未就绪";
        int defaultStyle = ResolveCurrentDefaultStyle();
        string subtitle = "六行 + 剩余池 = 本岛可分配骑士（tag=Knight）；+ 仅池内可取、− 仅本行有数可退。点「应用」时剩余全部归入"
            + StyleNames[defaultStyle] + "。";

        int poolCount = Core.Pool;
        string pool = poolCount.ToString(CultureInfo.InvariantCulture);
        if (_hudKnights >= 0 && _hudKnights != _scanKnights)
            pool += "（HUD 骑士 " + _hudKnights.ToString(CultureInfo.InvariantCulture) + "，刷新时差）";

        string footer;
        if (!host) footer = "客机不可用：身份与表现由主机同步。";
        else if (online) footer = "联机模式暂不开放（单机/本地主机专用）。";
        else if (_blocked != null) footer = _blocked;
        else if (_status != null) footer = _status;
        else footer = "应用后立即生效并复用既有风格表现；写入发生在下一次原生保存（保存前退出=本会话内有效）。";

        return new MobileState(sectionDisabled, ready, _allReroll, poolCount, badge, subtitle, pool, footer);
    }

    internal static int MobileStyleCount => StyleCount;
    internal static string MobileStyleName(int style) => StyleNames[style];
    internal static int MobileStyleTarget(int style) => Core.Target(style);
    internal static bool MobileIsStyleAvailable(int style) => PatchRoles_KnightStyle.IsStyleAvailable(style);

    internal static void MobileDecrementStyle(int style)
    {
        if (!Online() && HostAuthority()) Core.Remove(style);
    }

    internal static void MobileIncrementStyle(int style)
    {
        if (!Online() && HostAuthority() && PatchRoles_KnightStyle.IsStyleAvailable(style)) Core.Add(style);
    }

    internal static void MobileSpreadEvenly()
    {
        if (!Online() && HostAuthority() && _refreshed && _blocked == null && Core.Pool > 0)
            Core.SpreadEvenly(PatchRoles_KnightStyle.IsStyleAvailable);
    }

    internal static void MobileToggleAllReroll()
    {
        if (!Online() && HostAuthority() && _refreshed && _blocked == null) _allReroll = !_allReroll;
    }

    internal static void MobileApply()
    {
        if (Online() || !HostAuthority() || !_refreshed || _blocked != null) return;
        ReadContext(out string currentContext, out bool currentBinding, out _);
        if (!currentBinding || !string.Equals(currentContext, _contextKey, StringComparison.Ordinal))
        {
            _status = "当前存档或岛屿已切换，请重新扫描后再应用。";
            _needsRefresh = true;
            return;
        }
        Apply();
    }

    internal static void MobileRefresh()
    {
        if (!Online() && HostAuthority()) Refresh();
    }

#endif
#if !ANDROID
    // ------------------------------------------------------------------ 绘制

    internal static void DrawSection(ref float y, float width, GUIStyle card, GUIStyle label, GUIStyle muted,
        GUIStyle valueBox, GUIStyle button, GUIStyle activeButton)
    {
        bool online = Online();
        bool host = HostAuthority();
        if (!online && host && _needsRefresh) Refresh();
        // 联机/客机禁用分配控件；范围切换保持可用。
        bool sectionDisabled = !host || online;
        bool ready = !sectionDisabled && _refreshed && _blocked == null;

        string scopeLabel = _scope == KnightStyleScope.All ? "" : ScopeLabel(_scope);
        string badge = _refreshed ? "已确认 " + ConfirmedTotal() + " / " + scopeLabel + "骑士 " + _scanKnights : "未就绪";
        var badgeSize = valueBox.CalcSize(MeasureContent(badge));
        float maxBadgeWidth = Math.Max(140f, width * 0.48f);
        float badgeWidth = Math.Min(maxBadgeWidth, Math.Max(210f, MathF.Ceiling(badgeSize.x + 24f)));
        float badgeHeight = Math.Max(32f, MathF.Ceiling(badgeSize.y + 4f));
        float textWidth = width - 32f;
        int defaultStyle = ResolveCurrentDefaultStyle();
        string subtitle = "六行 + 剩余池 = " + (scopeLabel.Length == 0 ? "本岛" : scopeLabel)
            + "可分配骑士（tag=Knight）；+ 仅池内可取、− 仅本行有数可退。点「应用」时剩余全部归入"
            + StyleNames[defaultStyle] + "。";
        if (scopeLabel.Length > 0) subtitle += "另一侧不受影响。";
        float subtitleHeight = MeasureHeight(muted, subtitle, textWidth, 28f);

        string pool = scopeLabel + "剩余名额  " + Core.Pool.ToString(CultureInfo.InvariantCulture);
        // HUD 骑士计数节奏与面板会话刷新不同，短暂不一致时提示计数时差。
        if (_hudKnights >= 0 && _hudKnights != _allCount)
            pool += "     HUD 骑士计数 " + _hudKnights.ToString(CultureInfo.InvariantCulture) + "（刷新时差）";
        float poolWidth = width - 36f;
        float poolHeight = MeasureHeight(muted, pool, poolWidth, 28f);

        string footer;
        if (!host) footer = "客机不可用：身份与表现由主机同步。";
        else if (online) footer = "联机模式暂不开放（单机/本地主机专用）。";
        else if (_blocked != null) footer = _blocked;
        else if (_status != null) footer = _status;
        else footer = (_scope == KnightStyleScope.All ? "" : ScopeLabel(_scope) + "独立分配（另一侧不受影响）：")
            + "应用后立即生效并复用既有风格表现；写入发生在下一次原生保存（保存前退出=本会话内有效）。";
        float footerHeight = MeasureHeight(muted, footer, textWidth, 44f);

        float scopeTop = 10f + badgeHeight + 8f;
        float subtitleTop = scopeTop + RowControlHeight + 8f;
        float rowsTop = subtitleTop + subtitleHeight + 6f;
        float poolTop = rowsTop + StyleCount * RowHeight + 2f;
        float actionsTop = poolTop + poolHeight + 4f;
        float footerTop = actionsTop + RowControlHeight + 8f;
        float sectionHeight = footerTop + footerHeight + 8f;

        bool savedEnabled = GUI.enabled;
        Color savedColor = GUI.color;
        KnightStyleScope selectedScope = _scope;
        try
        {
            if (sectionDisabled) GUI.color = new Color(0.62f, 0.62f, 0.62f, 1f);
            GUI.Box(new Rect(0f, y, width, sectionHeight), GUIContent.none, card);

            GUI.Label(new Rect(14f, y + 8f, width - badgeWidth - 40f, 34f), "骑士风格分配", label);
            GUI.Box(new Rect(width - 14f - badgeWidth, y + 10f, badgeWidth, badgeHeight), badge, valueBox);

            GUI.color = savedColor;
            GUI.enabled = true;
            const float scopeGap = 8f;
            float scopeWidth = (textWidth - 2f * scopeGap) / 3f;
            float scopeY = y + scopeTop;
            if (DrawScopeButton(new Rect(16f, scopeY, scopeWidth, RowControlHeight), KnightStyleScope.All, _allCount, button, activeButton))
                selectedScope = KnightStyleScope.All;
            if (DrawScopeButton(new Rect(16f + scopeWidth + scopeGap, scopeY, scopeWidth, RowControlHeight), KnightStyleScope.Left, _leftCount, button, activeButton))
                selectedScope = KnightStyleScope.Left;
            if (DrawScopeButton(new Rect(16f + 2f * (scopeWidth + scopeGap), scopeY, scopeWidth, RowControlHeight), KnightStyleScope.Right, _rightCount, button, activeButton))
                selectedScope = KnightStyleScope.Right;

            GUI.enabled = savedEnabled && !sectionDisabled && selectedScope == _scope;
            if (sectionDisabled) GUI.color = new Color(0.62f, 0.62f, 0.62f, 1f);
            GUI.Label(new Rect(16f, y + subtitleTop, textWidth, subtitleHeight), subtitle, muted);

            float xMinus = width - 188f, xCount = width - 152f, xPlus = width - 82f;
            for (int style = 0; style < StyleCount; style++)
            {
                float rowY = y + rowsTop + style * RowHeight;
                float controlY = rowY + (RowHeight - RowControlHeight) / 2f;
                DrawPreview(style, new Rect(18f, rowY + (RowHeight - PreviewHeight) / 2f, PreviewWidth, PreviewHeight));
                GUI.Label(new Rect(70f, controlY, 150f, RowControlHeight), StyleNames[style], label);

                bool previous = GUI.enabled;
                GUI.enabled = previous && !sectionDisabled && Core.CanRemove(style);
                if (GUI.Button(new Rect(xMinus, controlY, 30f, RowControlHeight), "−", button)) Core.Remove(style);
                GUI.enabled = previous;
                GUI.Box(new Rect(xCount, controlY, 64f, RowControlHeight), Core.Target(style).ToString(CultureInfo.InvariantCulture), valueBox);
                GUI.enabled = previous && !sectionDisabled && Core.CanAdd(style) && PatchRoles_KnightStyle.IsStyleAvailable(style);
                if (GUI.Button(new Rect(xPlus, controlY, 30f, RowControlHeight), "+", button)) Core.Add(style);
                GUI.enabled = previous;
            }

            GUI.Label(new Rect(18f, y + poolTop, poolWidth, poolHeight), pool, muted);

            float actionsY = y + actionsTop;
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && ready && Core.Pool > 0;
            if (GUI.Button(new Rect(18f, actionsY, 130f, RowControlHeight), "均分剩余", button))
                Core.SpreadEvenly(PatchRoles_KnightStyle.IsStyleAvailable);
            GUI.enabled = previousEnabled && ready;
            if (GUI.Button(new Rect(156f, actionsY, 170f, RowControlHeight), _allReroll ? "全部重洗：开" : "全部重洗：关",
                    _allReroll ? activeButton : button)) _allReroll = !_allReroll;
            if (GUI.Button(new Rect(width - 132f, actionsY, 114f, RowControlHeight), "应用", activeButton)) Apply();
            GUI.enabled = previousEnabled;

            GUI.Label(new Rect(16f, y + footerTop, textWidth, footerHeight), footer, muted);
            y += sectionHeight + 12f;
        }
        finally
        {
            GUI.enabled = savedEnabled;
            GUI.color = savedColor;
        }
        // 本次绘制沿用已测量的内容，新范围从下一次绘制开始显示。
        SetScope(selectedScope);
    }

    private static bool DrawScopeButton(Rect rect, KnightStyleScope scope, int count, GUIStyle button, GUIStyle activeButton)
        => GUI.Button(rect, ScopeLabel(scope) + " (" + count.ToString(CultureInfo.InvariantCulture) + ")",
            _scope == scope ? activeButton : button);

    private static GUIContent MeasureContent(string text)
    {
        if (_measureContent == null) _measureContent = new GUIContent(text);
        else _measureContent.text = text;
        return _measureContent;
    }

    private static float MeasureHeight(GUIStyle style, string text, float width, float minHeight)
        => Math.Max(minHeight, MathF.Ceiling(style.CalcHeight(MeasureContent(text), width) + 4f));

    private static void DrawPreview(int style, Rect rect)
    {
        Texture2D texture = Previews[style] ?? RolePortraitCache.GetKnightPreview(style) ?? Placeholder(style);
        if (texture == null) return;
        var draw = RolePortraitLayout.FitUniformHeight(texture.width, texture.height,
            rect.x, rect.y, rect.width, rect.height, 28f);
        ImGuiCompat.DrawTexture(new Rect(draw.X, draw.Y, draw.Width, draw.Height), texture);
    }

    private static Texture2D Placeholder(int style)
    {
        if (_placeholders == null) _placeholders = new Texture2D[StyleCount];
        Texture2D texture = _placeholders[style];
        if (texture != null) return texture;
        try
        {
            texture = new Texture2D(1, 1);
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.SetPixel(0, 0, PlaceholderColors[style]);
            texture.Apply();
            _placeholders[style] = texture;
            return texture;
        }
        catch (Exception e)
        {
            KnightPanelLog.WarnOnce("placeholder-" + e.GetType().Name, "placeholder preview unavailable: " + e.GetType().Name);
            return null;
        }
    }

#endif
    // ------------------------------------------------------------------ 刷新与门槛

    /// <summary>
    /// 面板打开/切到本分区时刷新一次（会话内不做实时跟随）：扫描当前 world 的 tagKnight，逐名验证
    /// 可读写身份后统计「已确认各风格数」，剩余池 = 总数 − 已确认。无骑士/有未就绪骑士/读失败时
    /// 禁用应用并给出原因（绝不半改）。
    /// </summary>
    internal static void Refresh()
    {
        _needsRefresh = false;
        _refreshed = false;
        _blocked = null;
        _status = null;
        _allCount = _leftCount = _rightCount = 0;
        _scanMembers.Clear();
        _scanKnights = 0;
        _unverified = 0;
        _hudKnights = -1;
        _contextKey = null;
        _hasBinding = false;
        _contextUnresolved = true;
        try
        {
            if (!HostAuthority()) { _blocked = "客机不可用：等待主机同步的身份与表现。"; return; }
            if (Online()) { _blocked = "联机模式暂不开放（单机/本地主机专用）。"; return; }
            if (!PatchRoles_KnightStyle.HasStylePool()) { _blocked = "风格资源未就绪，稍后重开面板。"; return; }

            Knight[] knights = UnitScanCache.GetKnights(0f);
            if (knights == null) { _blocked = "骑士名单未就绪，稍后重开面板。"; return; }

            int[] confirmed = new int[StyleCount];
            for (int i = 0; i < knights.Length; i++)
            {
                Knight knight = knights[i];
                if (!IsPanelKnight(knight)) continue;
                Side side = knight.side;
                _allCount++;
                if (side == Side.Left) _leftCount++;
                else if (side == Side.Right) _rightCount++;

                bool verified = KnightIdentityRuntime.TryVerifyPanelKnight(knight);
                if (!verified) _unverified++;
                if (!InScope(side)) continue;
                _scanMembers.Add(new ScanMember(knight, verified ? KnightIdentityRuntime.GetLifetime(knight) : 0L));
                if (!verified) continue;
                if (KnightIdentityRuntime.TryGetReceipt(knight, out KnightIdentityReceipt receipt)
                    && receipt.IsValid && (uint)receipt.Style < StyleCount) confirmed[receipt.Style]++;
            }

            _scanKnights = _scanMembers.Count;
            _hudKnights = SafeHudKnights();
            Core.Reset(_scanKnights, confirmed);
            ReadContext(out _contextKey, out _hasBinding, out _contextUnresolved);

            if (_allCount == 0) _blocked = "当前岛没有可分配的骑士。";
            else if (_scanKnights == 0) _blocked = "当前" + ScopeLabel(_scope) + "没有可分配的骑士。";
            else if (_unverified > 0) _blocked = "有 " + _unverified.ToString(CultureInfo.InvariantCulture) + " 名骑士尚未就绪，稍后重开面板。";
            // Mac 静态复核收口（PR #28）：无身份绑定上下文时 apply 后无法挂 pending（rebaseline/revision
            // 都要求 applyContextKey != null && applyHasBinding），UI 却暗示可持久——明确禁用+原因提示。
            else if (!_hasBinding) _blocked = "身份上下文未就绪（无绑定），稍后重开面板。";
            else _refreshed = true;
        }
        catch (Exception e)
        {
            _blocked = "读取失败：" + e.GetType().Name;
            KnightPanelLog.WarnOnce("refresh-" + e.GetType().Name, "panel refresh failed: " + e.GetType().Name);
        }
    }

    /// <summary>
    /// 应用：剩余池先归入当前世界风格（不可用时回退）→ 按六行目标重派当前范围骑士（保留式/全重洗）
    /// → 复用既有表现路径 → unresolved 上下文挂设计 C pending → 一次性日志。
    /// 门不满足（名单变化/未就绪/人数不符/容量已满）一律不应用并提示，绝不半改。
    /// </summary>
    internal static void Apply()
    {
        try
        {
            _status = null;
            if (!HostAuthority() || Online()) { _status = "当前模式无法应用骑士风格。"; return; }
            if (!_refreshed || _blocked != null)
            {
                _status = _blocked ?? "骑士名单未就绪，请关闭重开面板刷新后再应用。";
                return;
            }
            ReadContext(out string applyContextKey, out bool applyHasBinding, out bool applyUnresolved);
            if (!applyHasBinding || !string.Equals(applyContextKey, _contextKey, StringComparison.Ordinal))
            {
                _status = "当前存档或岛屿已切换，请重新扫描后再应用。";
                return;
            }
            if (!PatchRoles_KnightStyle.HasStylePool()) { _status = "风格资源未就绪，稍后重开面板。"; return; }

            Knight[] knights = UnitScanCache.GetKnights(0f);
            List<Knight> scopedLive = new List<Knight>();
            int unverified = 0, otherUnconfirmed = 0;
            if (knights != null)
            {
                for (int i = 0; i < knights.Length; i++)
                {
                    Knight knight = knights[i];
                    if (!IsPanelKnight(knight)) continue;
                    if (!KnightIdentityRuntime.TryVerifyPanelKnight(knight)) unverified++;
                    if (_scope == KnightStyleScope.All || InScope(knight.side)) scopedLive.Add(knight);
                    else if (!KnightIdentityRuntime.TryGetReceipt(knight, out _)) otherUnconfirmed++;
                }
            }
            if (unverified > 0 || !MatchesScanMembers(scopedLive))
            {
                _status = "名单已变化（" + scopedLive.Count.ToString(CultureInfo.InvariantCulture) + "/"
                    + _scanKnights.ToString(CultureInfo.InvariantCulture) + "），请关闭重开面板刷新后再应用。";
                return;
            }
            if (otherUnconfirmed > 0)
            {
                _status = "另一侧仍有未确认身份的骑士，请先切到「全岛」应用一次以建立基线。";
                return;
            }

            Knight[] scopedArray = scopedLive.ToArray();
            int[] current = new int[scopedArray.Length];
            for (int i = 0; i < scopedArray.Length; i++)
            {
                current[i] = KnightIdentityRuntime.TryGetReceipt(scopedArray[i], out KnightIdentityReceipt receipt)
                    && receipt.IsValid && (uint)receipt.Style < StyleCount ? receipt.Style : -1;
            }

            int defaultStyle = ResolveCurrentDefaultStyle();
            int[] targets = Core.ApplyTargets(defaultStyle, out int folded);
            for (int s = 0; s < StyleCount; s++)
            {
                if (targets[s] <= 0 || PatchRoles_KnightStyle.IsStyleAvailable(s)) continue;
                _status = "未应用：" + StyleNames[s] + "风格资源不可用，请将该行名额退回剩余池或重开面板。";
                return;
            }
            int[] styles;
            try
            {
                styles = KnightStylePanelCore.Reassign(current, targets, _allReroll, KnightIdentityRuntime.NextPanelEntropy);
            }
            catch (Exception e)
            {
                _status = "分配计算失败，未应用。";
                KnightPanelLog.WarnOnce("assign-" + e.GetType().Name, "panel reassignment rejected: " + e.GetType().Name);
                return;
            }

            int[] before = new int[StyleCount];
            for (int i = 0; i < StyleCount; i++) before[i] = Core.Confirmed(i);

            if (!KnightIdentityRuntime.TryPanelAssignAll(scopedArray, styles, out int assigned) || assigned != scopedArray.Length)
            {
                _status = "分配未应用（骑士状态已变化或容量已满），请稍后重试。";
                return;
            }
            for (int i = 0; i < scopedArray.Length; i++) PatchRoles_KnightStyle.ApplyPanelRestyle(scopedArray[i]);

            bool armed = false;
            bool armedRevision = false;
            // SaveBridge 仍取原生保存的整岛名单。单侧应用前已确认范围外骑士都有收据。
            if (applyUnresolved)
            {
                KnightIdentityRuntime.ArmPanelRebaseline(applyContextKey);
                armed = KnightIdentityRuntime.PanelRebaselineArmed;
            }
            else
            {
                KnightIdentityRuntime.ArmPanelRevision(applyContextKey);
                armedRevision = KnightIdentityRuntime.PanelRevisionArmed;
            }

            KnightPanelLog.Info("apply: knights=" + assigned.ToString(CultureInfo.InvariantCulture)
                + " reroll=" + (_allReroll ? "on" : "off")
                + " before=" + Counts(before)
                + " after=" + Counts(targets)
                + " pool->" + StyleKeys[defaultStyle] + "=" + folded.ToString(CultureInfo.InvariantCulture)
                + " rebaseline=" + (armed ? "armed" : "none")
                + " revision=" + (armedRevision ? "armed" : "none")
                + " scope=" + (_scope == KnightStyleScope.All ? "all" : _scope == KnightStyleScope.Left ? "left" : "right"));

            Core.SetTargets(targets);
            string appliedText = _scope == KnightStyleScope.All
                ? "已应用 " + assigned.ToString(CultureInfo.InvariantCulture) + " 名骑士"
                : "已应用" + ScopeLabel(_scope) + " " + assigned.ToString(CultureInfo.InvariantCulture) + " 名骑士（另一侧不受影响）";
            _status = armed || armedRevision
                ? appliedText + "：将在下一次原生保存写入档案；保存前退出则重载回原状。"
                : appliedText + "：运行时立即生效，保存后持久。";
            _needsRefresh = false; // 保持已应用状态可见，直到重开面板再刷新为实时值
        }
        catch (Exception e)
        {
            _status = "应用失败：" + e.GetType().Name;
            KnightPanelLog.WarnOnce("apply-" + e.GetType().Name, "panel apply failed: " + e.GetType().Name);
        }
    }

    // ------------------------------------------------------------------ 内部

    private static string ScopeLabel(KnightStyleScope scope) => scope switch
    {
        KnightStyleScope.Left => "左侧",
        KnightStyleScope.Right => "右侧",
        _ => "全岛",
    };

    private static bool InScope(Side side) => _scope == KnightStyleScope.All
        || (_scope == KnightStyleScope.Left && side == Side.Left)
        || (_scope == KnightStyleScope.Right && side == Side.Right);

    private static bool MatchesScanMembers(List<Knight> live)
    {
        if (live.Count == 0 || live.Count != _scanMembers.Count) return false;
        var used = new bool[_scanMembers.Count];
        for (int i = 0; i < live.Count; i++)
        {
            long lifetime = KnightIdentityRuntime.GetLifetime(live[i]);
            int j = 0;
            for (; j < _scanMembers.Count; j++)
            {
                ScanMember member = _scanMembers[j];
                if (!used[j] && live[i] == member.Knight && member.Lifetime > 0 && lifetime == member.Lifetime) break;
            }
            if (j == _scanMembers.Count) return false;
            used[j] = true;
        }
        return true;
    }

    private static int ResolveCurrentDefaultStyle()
    {
        int biomeIndex = -1;
        try
        {
            BiomeHolder holder = BiomeHolder.Inst;
            if (holder != null) biomeIndex = holder.BiomeIndex;
        }
        catch { biomeIndex = -1; }
        int style = KnightStylePanelCore.ResolveDefaultStyleForBiome(biomeIndex);
        if (PatchRoles_KnightStyle.IsStyleAvailable(style)) return style;
        if (PatchRoles_KnightStyle.IsStyleAvailable(KnightStylePanelCore.GreeceStyle)) return KnightStylePanelCore.GreeceStyle;
        for (int s = 0; s < StyleCount; s++)
            if (PatchRoles_KnightStyle.IsStyleAvailable(s)) return s;
        return KnightStylePanelCore.GreeceStyle;
    }

    private static bool IsPanelKnight(Knight knight)
    {
        try
        {
            if (knight == null) return false;
            GameObject go = knight.gameObject;
            if (go == null || !go.activeInHierarchy) return false;
            return go.CompareTag("Knight");
        }
        catch
        {
            return false;
        }
    }

    /// <summary>当前岛稳定上下文与（若本会话已装载过）binding 状态；读不到上下文时 contextKey=null。</summary>
    private static void ReadContext(out string contextKey, out bool hasBinding, out bool unresolved)
    {
        contextKey = null;
        hasBinding = false;
        unresolved = true;
        try
        {
            GlobalSaveData global = GlobalSaveData.loaded;
            CampaignSaveData campaign = CampaignSaveData.current;
            IslandSaveData island = campaign != null ? campaign.CurrentIsland : null;
            if (global == null || island == null) return;
            if (!KnightIdentitySidecar.TryBuildContextKey(global.currentCampaign, global.currentChallenge, island.land, out contextKey))
            {
                contextKey = null;
                return;
            }
            if (KnightIdentityContexts.TryGetBinding(contextKey, out _, out bool boundUnresolved, out _))
            {
                hasBinding = true;
                unresolved = boundUnresolved;
            }
        }
        catch (Exception e)
        {
            contextKey = null;
            hasBinding = false;
            unresolved = true;
            KnightPanelLog.WarnOnce("context-" + e.GetType().Name, "panel context read failed: " + e.GetType().Name);
        }
    }

    private static int ConfirmedTotal()
    {
        int total = 0;
        for (int i = 0; i < StyleCount; i++) total += Core.Confirmed(i);
        return total;
    }

    private static string Counts(int[] values)
    {
        if (values == null) return "-";
        System.Text.StringBuilder builder = new System.Text.StringBuilder(16);
        for (int i = 0; i < values.Length; i++)
        {
            if (i > 0) builder.Append('/');
            builder.Append(values[i].ToString(CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }

    private static int SafeHudKnights()
    {
        try { return PopulationCounts.Knights; }
        catch { return -1; }
    }

    private static bool Online()
    {
        try { return NetworkBigBoss.IsOnline; }
        catch { return true; } // 读不到联机状态：按联机处理（fail-closed，不开放面板）
    }

    private static bool HostAuthority()
    {
        try { return NetworkBigBoss.HasWorldAuth; }
        catch { return false; }
    }
}
