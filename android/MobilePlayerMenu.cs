using System;
using System.Globalization;
using KingdomEnhancedMod;

namespace OhMyMods.AndroidProbe;

/// <summary>
/// 玩家页（presentation only，Issue #144）：设置各一行，全部经 MobileModPanel.Step/Toggle/Quantity
/// 这一条公共路径登记 tap rect 并绘制；不使用 GUI.Button、不自持固定坐标与样式。
/// 内容高度由面板 cursor 单点累计，本方法不返回高度。
/// 中文名与 PC 面板同源。
/// </summary>
internal static class MobilePlayerMenu
{
    private static readonly Action CycleSpeed = ModConfig.CycleSpeed;
    private static readonly Action ToggleStamina = ModConfig.ToggleStamina;
    private static readonly Action ToggleHold = ModConfig.ToggleHold;
    private static readonly Action TogglePetGuard = ModConfig.TogglePetGuard;
    private static readonly Action CycleSteedCooldown = ModConfig.CycleSteedCooldown;
    private static readonly Action CycleStaffCooldown = ModConfig.CycleStaffCooldown;
    private static readonly Action ToggleDivineParameters = ModConfig.ToggleDivineParameters;
    private static readonly Action CycleFlailOfAnubisCooldown = ModConfig.CycleFlailOfAnubisCooldown;
    private static readonly Action CycleOtherArtefactCooldown = ModConfig.CycleOtherArtefactCooldown;
    private static readonly Action ToggleArtefactBoost = ModConfig.ToggleArtefactBoost;
    private static readonly Action CycleThorLightningStrikes = ModConfig.CycleThorLightningStrikes;
    private static readonly Action CycleArtemisBowArrows = ModConfig.CycleArtemisBowArrows;
    private static readonly Action DecrementFlailWarriorCount = ModConfig.DecrementFlailWarriorCount;
    private static readonly Action IncrementFlailWarriorCount = ModConfig.IncrementFlailWarriorCount;
    private static readonly Action DecrementFlailGreeceSquadCount = ModConfig.DecrementFlailGreeceSquadCount;
    private static readonly Action IncrementFlailGreeceSquadCount = ModConfig.IncrementFlailGreeceSquadCount;
    private static readonly Action DecrementFlailNorseSquadCount = ModConfig.DecrementFlailNorseSquadCount;
    private static readonly Action IncrementFlailNorseSquadCount = ModConfig.IncrementFlailNorseSquadCount;
    private static readonly Action ToggleCrossWorldArtefacts = ModConfig.ToggleCrossWorldArtefacts;
    private static readonly Action ToggleHermesHeadwear = ModConfig.ToggleHermesHeadwear;
    private static readonly Action DecrementHermesHeadwearChance = ModConfig.DecrementHermesHeadwearChance;
    private static readonly Action IncrementHermesHeadwearChance = ModConfig.IncrementHermesHeadwearChance;
    private static readonly Action RefillHermesShades = PatchWorld_HermesShadeFallback.RefillPurseShades;

    internal static void Draw(MobileModPanel panel, float width, float scale)
    {
        panel.Step("君主移动速度", PlayerSpeedPolicy.Sanitize(ModConfig.SpeedMultiplier.Value, PlayerSpeedPolicy.MinMultiplier)
            .ToString("0.0", CultureInfo.InvariantCulture) + "x", "移动时生效（0.5 倍步进）。", CycleSpeed);
        panel.Toggle("坐骑无限体力", ModConfig.InfiniteSteedStamina.Value,
            "本机坐骑奔跑与滑翔不耗体力；关闭恢复自然消耗，技能冷却不变。", ToggleStamina);
        panel.Toggle("长按连续购买", ModConfig.HoldPurchaseEnabled.Value,
            "长按后加速续买；支持火药桶与火塔弹药，松开即停。", ToggleHold);
        panel.Toggle("宠物与隐士防抓", ModConfig.PetGuardEnabled.Value,
            "单机/主机保护狗与隐士，开启或换岛自动找回被抓狗与隐士；关闭恢复原生拾取。", TogglePetGuard);
        panel.Step("坐骑技能冷却", ModConfig.SteedCooldownMultiplier.Value + "x",
            "下次技能调用生效；原生冷却因坐骑而异。", CycleSteedCooldown);
        panel.Step("法杖神器冷却", ModConfig.StaffCooldownMultiplier.Value + "x",
            "只缩放基础冷却，下次使用生效；原生目标追加时间不缩放。", CycleStaffCooldown,
            blocked: WorldConfigProfiles.IsGreeceOnlyBlocked, blockedBadge: MobileModPanel.GreeceOnlyBadge);
        panel.Step("神器参数增强", ModConfig.DivineParametersEnabled.Value ? "开启后重启" : "已关闭",
            "开启后重启，关闭从下次判定生效。法杖每次最多转化32，启用时不自动恢复敌对；神弓范围候选最多20，其它原生命中不变。目标追加冷却仍按原生计算。", ToggleDivineParameters);
        panel.Step("阿努比斯连枷冷却", ModConfig.FlailOfAnubisCooldownMultiplier.Value + "x",
            "仅含埃及 DLC 版本生效，下次使用时应用。", CycleFlailOfAnubisCooldown,
            blocked: WorldConfigProfiles.IsEgyptOnlyBlocked, blockedBadge: MobileModPanel.EgyptOnlyBadge);
        panel.Toggle("跨世界神器", ModConfig.CrossWorldArtefactsEnabled.Value,
            "石堡或解锁本世界任一神器后，在双侧完好城墙之间交换神器。", ToggleCrossWorldArtefacts);
        panel.Step("其他神器冷却", ModConfig.OtherArtefactCooldownMultiplier.Value + "x",
            "下次使用时应用；不影响坐骑、法杖或连枷。", CycleOtherArtefactCooldown);
        panel.Toggle("启用神器增强", ModConfig.ArtefactBoostEnabled.Value,
            "提升雷神之锤落雷数量和阿耳忒弥斯之弓箭数。", ToggleArtefactBoost);
        string boostHelp = ModConfig.ArtefactBoostEnabled.Value ? "下次使用时生效。" : "开启神器增强后生效。";
        panel.Step("雷神之锤落雷数", ArtefactBoostPolicy.FormatCount(ArtefactBoostPolicy.SanitizeThorStrikes(ModConfig.ThorLightningStrikeCount.Value)),
            boostHelp, CycleThorLightningStrikes);
        panel.Step("阿耳忒弥斯之弓箭数", ArtefactBoostPolicy.FormatCount(ArtefactBoostPolicy.SanitizeArtemisArrows(ModConfig.ArtemisBowArrowCount.Value)),
            boostHelp, CycleArtemisBowArrows);
        string summonPrefix = WorldConfigProfiles.IsGreeceActive ? "三头犬 · " : "连枷 · ";
        panel.Quantity(summonPrefix + "阿努比斯战士", ModConfig.FlailOfAnubisWarriorCount.Value,
            "埃及连枷与希腊三头犬共用，需含埃及 DLC 的版本。下次召唤时生成 0–16 名战士，持续 25 秒。", DecrementFlailWarriorCount, IncrementFlailWarriorCount,
            blocked: WorldConfigProfiles.IsEgyptOrGreeceOnlyBlocked, blockedBadge: MobileModPanel.EgyptOrGreeceOnlyBadge);
        panel.Quantity(summonPrefix + "希腊亡灵小队", ModConfig.FlailOfAnubisGreeceSquadCount.Value,
            "埃及连枷与希腊三头犬共用。下次召唤时生成 0–4 支小队，含三头犬原生首队。", DecrementFlailGreeceSquadCount, IncrementFlailGreeceSquadCount,
            blocked: WorldConfigProfiles.IsEgyptOrGreeceOnlyBlocked, blockedBadge: MobileModPanel.EgyptOrGreeceOnlyBadge);
        panel.Quantity(summonPrefix + "北欧亡灵小队", ModConfig.FlailOfAnubisNorseSquadCount.Value,
            "埃及连枷与希腊三头犬共用。下次召唤时生成 0–4 支小队，跟随君主 30 秒。", DecrementFlailNorseSquadCount, IncrementFlailNorseSquadCount,
            blocked: WorldConfigProfiles.IsEgyptOrGreeceOnlyBlocked, blockedBadge: MobileModPanel.EgyptOrGreeceOnlyBadge);
        panel.Toggle("法杖轮换头饰", ModConfig.HermesHeadwearEnabled.Value,
            "新转化按累计 " + ModConfig.HermesHeadwearChancePercent.Value + "% 配额轮流戴44款头饰（30%即每10只3只）；戴头饰免主动选敌，仍可受范围伤害；已有外观保持。", ToggleHermesHeadwear,
            blocked: WorldConfigProfiles.IsGreeceOnlyBlocked, blockedBadge: MobileModPanel.GreeceOnlyBadge);
        panel.Quantity("头饰发放配额（%）", ModConfig.HermesHeadwearChancePercent.Value,
            "累计配额百分比（0-100%，每步 5%）；跨技能与重启接续，已有小怪和读档不重新分配。", DecrementHermesHeadwearChance, IncrementHermesHeadwearChance);
        panel.Step("补齐赫尔墨斯灵魂", PatchWorld_HermesShadeFallback.GetPurseRefillLabel(),
            "仅希腊单机/主机 · 交付前一键将钱袋内灵魂补齐至所需数量（最多7颗），防丢失卡关。",
            RefillHermesShades,
            blocked: WorldConfigProfiles.IsGreeceOnlyBlocked, blockedBadge: MobileModPanel.GreeceOnlyBadge);
    }
}
