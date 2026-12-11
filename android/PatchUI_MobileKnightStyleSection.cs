using System;
using System.Globalization;
using KingdomEnhancedMod;

namespace OhMyMods.AndroidProbe;

internal static class MobileKnightStyleSection
{
    private static readonly Action[] DecrementActions;
    private static readonly Action[] IncrementActions;
    private static readonly Action SpreadAction = KnightStylePanel.MobileSpreadEvenly;
    private static readonly Action ToggleRerollAction = KnightStylePanel.MobileToggleAllReroll;
    private static readonly Action ApplyAction = KnightStylePanel.MobileApply;
    private static readonly Action RefreshAction = KnightStylePanel.MobileRefresh;

    static MobileKnightStyleSection()
    {
        int count = KnightStylePanel.MobileStyleCount;
        DecrementActions = new Action[count];
        IncrementActions = new Action[count];
        for (int i = 0; i < count; i++)
        {
            int style = i;
            DecrementActions[i] = () => KnightStylePanel.MobileDecrementStyle(style);
            IncrementActions[i] = () => KnightStylePanel.MobileIncrementStyle(style);
        }
    }

    internal static void Draw(MobileModPanel panel)
    {
        var state = KnightStylePanel.PrepareMobileState();
        panel.Info("骑士风格分配", state.Badge, state.Subtitle);

        for (int i = 0; i < KnightStylePanel.MobileStyleCount; i++)
        {
            string name = KnightStylePanel.MobileStyleName(i);
            int target = KnightStylePanel.MobileStyleTarget(i);
            if (state.SectionDisabled)
                panel.Info(name, target.ToString(CultureInfo.InvariantCulture), "联机/客机暂不可调整");
            else
                panel.Quantity(name, target,
                    KnightStylePanel.MobileIsStyleAvailable(i) ? "" : "当前存档/风格资源不可用",
                    DecrementActions[i], IncrementActions[i]);
        }

        panel.Info("剩余名额", state.Pool, "");
        if (state.Ready)
        {
            panel.Step("均分剩余", state.PoolCount > 0 ? "点击均分" : "已分完",
                "把剩余名额均匀摊到当前最少的可用风格。", SpreadAction);
            panel.Toggle("全部重洗", state.AllReroll,
                "开启后点「应用」对所有骑士重新随机；关闭则尽量保留已有风格。", ToggleRerollAction);
            panel.Step("应用骑士风格", "立即应用", state.Footer, ApplyAction);
        }
        else
            panel.Info("应用骑士风格", "暂不可用", state.Footer);

        if (!state.SectionDisabled)
            panel.Step("重新扫描骑士", "刷新列表", "招募新骑士或岛上名单变化后点此重新扫描。", RefreshAction);
    }
}
