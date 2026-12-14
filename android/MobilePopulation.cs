using System;
using System.Text;
using MelonLoader;
using UnityEngine;
using KingdomEnhancedMod;

namespace OhMyMods.AndroidProbe;

internal static class MobilePopulation
{
    private static readonly string[] Names =
    {
        "Workers", "Archers", "Farmers", "Pikemen", "Ninjas", "Berserkers", "Villagers", "Beggars",
        "Musketeers", "Followers", "Squires", "Crossbowmen", "HeavyShields", "JavelinThrowers", "BerserkerLeaders"
    };
    private static readonly string[] RoleNames =
    {
        "工匠", "弓箭手", "农民", "长枪兵", "忍者", "狂战士", "无业村民", "乞丐",
        "火枪手", "骑士随从", "侍从", "弩手", "宝石盾卫", "标枪兵", "狂战士队长"
    };
    private static readonly string[] StyleNames = { "中世纪", "死地", "幕府", "希腊", "北境", "埃及", "待识别" };
    private const string BarrelsName = "火药桶", FireAmmoName = "希腊火弹药";
    internal const string HudHelp = "屏幕左上显示本岛职业、骑士风格与攻城弹药人数；展开面板时自动隐藏。";
    internal static readonly Action ToggleShowPopulationHud = () => ModConfig.ToggleShowPopulationHud();
    private static readonly Action ToggleNonNorseWorkerSpeed = ModConfig.ToggleNonNorseWorkerSpeed;
    private static readonly Action ToggleNorsePeasantSpeed = ModConfig.ToggleNorsePeasantSpeed;

    private static readonly string[] RoleValues = new string[PopulationCounts.RoleCount];
    private static readonly string[] RoleLines = new string[PopulationCounts.RoleCount];
    private static readonly string[] StyleValues = new string[PopulationCounts.StyleCount + 1];
    private static readonly string[] StyleLines = new string[PopulationCounts.StyleCount + 1];
    private static string knightsValue, knightsLine, barrelsValue, fireAmmoValue, barrelsLine, fireAmmoLine;
    private static int styleCount, cachedBarrels = int.MinValue, cachedFireAmmo = int.MinValue;
    private static long version = -1;
    private static CrossbowRecomputeState crossbowState;
    private static bool ready, clientUnavailable, hudRenderBlocked;
    private static string status = "", last = "";
    private static int snapshots, failures;

    public static void RosterChanged() => PopulationCounts.NotifyRosterChanged();

    private static void TogglePopulation()
    {
        if (ModConfig.TogglePopulation()) PopulationPerformanceCoordinator.EnableCurrentScene();
        else
        {
            PopulationPerformanceCoordinator.StopAndRelease();
            MelonLogger.Msg("ANDROID_POPULATION_HANDED_BACK_TO_NATIVE");
        }
    }

    internal static void Tick()
    {
        bool hudEnabled = ModConfig.ShowPopulationHud.Value;
        bool panelOpen = ProbeTicker.Layout.Expanded && ProbeTicker.Layout.PopulationPage && ProbeTicker.UiReady;
        bool needPop = hudEnabled || panelOpen;
        bool needAmmo = needPop || ModConfig.AutoRestockCatapultBarrelsEnabled.Value
            || ModConfig.AutoRestockFireTowerAmmoEnabled.Value;
        try
        {
            var managers = needAmmo ? Il2Cpp.Managers.Inst : null;
            float now = Time.unscaledTime;
            bool ammoReady = SiegeAmmoCounts.Refresh(needAmmo ? managers : null, needAmmo, now);
            int barrels = ammoReady ? SiegeAmmoCounts.Count(6) : -1;
            int fireAmmo = ammoReady ? SiegeAmmoCounts.Count(7) : -1;
            ready = PopulationCounts.Refresh(needPop ? managers : null, needPop, now);
            clientUnavailable = needPop && PopulationCounts.ClientUnavailable;
            status = clientUnavailable ? "主机名单不可用" : ready ? "当前岛屿" : "等待人口数据";
            if (cachedBarrels != barrels)
            {
                cachedBarrels = barrels;
                barrelsValue = barrels >= 0 ? barrels.ToString() : "—";
                barrelsLine = BarrelsName + "  " + barrelsValue;
            }
            if (cachedFireAmmo != fireAmmo)
            {
                cachedFireAmmo = fireAmmo;
                fireAmmoValue = fireAmmo >= 0 ? fireAmmo.ToString() : "—";
                fireAmmoLine = FireAmmoName + "  " + fireAmmoValue;
            }

            var nextCrossbowState = PatchRoles_Crossbowman.RecomputeState;
            if (!ready || (version == PopulationCounts.Version && crossbowState == nextCrossbowState)) return;
            CacheRoster(nextCrossbowState);
            version = PopulationCounts.Version;
            crossbowState = nextCrossbowState;
        }
        catch (Exception e)
        {
            ready = clientUnavailable = false;
            status = "人口不可用";
            if (failures++ < 3) MelonLogger.Warning("ANDROID_POPULATION_FAILED " + e.Message);
        }
    }

    private static void CacheRoster(CrossbowRecomputeState crossbow)
    {
        for (int i = 0; i < RoleValues.Length; i++)
        {
            string value = PopulationCounts.Role(i).ToString();
            if (i == PopulationCounts.CrossbowmanRole)
            {
                if (crossbow == CrossbowRecomputeState.Waiting) value = "等待重算";
                else if (crossbow == CrossbowRecomputeState.Failed) value += "（部分未完成）";
            }
            RoleValues[i] = value;
            RoleLines[i] = RoleNames[i] + "  " + value;
        }
        knightsValue = PopulationCounts.Knights.ToString();
        knightsLine = "骑士  " + knightsValue;
        int unknown = PopulationCounts.UnknownKnights;
        styleCount = PopulationCounts.StyleCount + (unknown > 0 ? 1 : 0);
        for (int i = 0; i < styleCount; i++)
        {
            StyleValues[i] = (i == PopulationCounts.StyleCount ? unknown : PopulationCounts.Style(i)).ToString();
            StyleLines[i] = StyleNames[i] + "  " + StyleValues[i];
        }

        if (snapshots >= 12) return;
        var snapshot = new StringBuilder();
        for (int i = 0; i < Names.Length; i++)
        {
            if (i > 0) snapshot.Append(';');
            snapshot.Append(Names[i]).Append(": ").Append(PopulationCounts.Role(i));
        }
        snapshot.Append(";Knights: ").Append(PopulationCounts.Knights);
        string text = snapshot.ToString();
        if (text == last) return;
        last = text;
        snapshots++;
        MelonLogger.Msg("ANDROID_POPULATION_READY " + text + " sharedRoster=true");
    }

    internal static void DrawHud(FloatLayout layout)
    {
        if (!ModConfig.ShowPopulationHud.Value || layout.Expanded || (!ready && !clientUnavailable)
            || hudRenderBlocked) return;
        try
        {
            if (Event.current?.type != EventType.Repaint) return;
            PatchUI_MobilePopulationHud.Draw(layout, clientUnavailable, RoleLines, knightsLine,
                StyleLines, styleCount, barrelsLine, fireAmmoLine);
        }
        catch (Exception e)
        {
            hudRenderBlocked = true;
            MelonLogger.Warning("ANDROID_POPULATION_HUD_DRAW_BLOCKED " + e.Message);
        }
    }

    internal static void Draw(MobileModPanel panel, float width, float scale)
    {
        panel.Info("人口", status, "");
        panel.Toggle("常驻职业与骑士人数", ModConfig.ShowPopulationHud.Value, HudHelp, ToggleShowPopulationHud);
        panel.Toggle("营地补员增强", ModConfig.PopulationEnabled.Value,
            "调整当前岛及之后岛屿的营地补员；关闭恢复原生规则。", TogglePopulation);
        panel.Step("每座乞丐帐篷上限", ModConfig.BeggarCampCapacity.Value + "人",
            "1-20 人循环档位；只影响后续补员，不删除已有乞丐。", ModConfig.CycleBeggarCampCapacity);
        panel.Step("乞丐刷新间隔", ModConfig.BeggarSpawnIntervalSeconds.Value + "秒",
            "点按切换120/60/30/10/5/1秒，每次补1人；暂停时不计时。", ModConfig.CycleBeggarSpawnInterval);
        panel.Toggle("非北欧工匠 1.5× 移速", ModConfig.NonNorseWorkerSpeedEnabled.Value,
            "所有世界 · 仅加速普通工匠与埃及莎草纸工匠（带盾带斧北欧工匠保持原速），关闭即时恢复原生移速。", ToggleNonNorseWorkerSpeed);
        panel.Toggle("北欧持矛平民 1.5× 移速", ModConfig.NorsePeasantSpeedEnabled.Value,
            "所有世界 · 仅加速北欧持矛平民（普通无矛平民保持原速），关闭即时恢复原生移速。", ToggleNorsePeasantSpeed);
        if (!ready) return;
        for (int i = 0; i < RoleNames.Length; i++) panel.Info(RoleNames[i], RoleValues[i], "");
        panel.Info("骑士", knightsValue, "");
        for (int i = 0; i < styleCount; i++) panel.Info(StyleNames[i], StyleValues[i], "");
        panel.Info(BarrelsName, barrelsValue, "");
        panel.Info(FireAmmoName, fireAmmoValue, "");
    }
}
