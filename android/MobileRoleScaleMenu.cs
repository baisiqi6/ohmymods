using System;
using System.Collections.Generic;
using System.Globalization;
using KingdomEnhancedMod;

namespace OhMyMods.AndroidProbe;

internal static class MobileRoleScaleMenu
{
    private static readonly string[] Groups = { "全部", "基础", "弓防", "特兵", "骑士", "召唤与NPC", "MOD自绘" };
    private static readonly Action ToggleWorld = static () => currentWorldOnly = !currentWorldOnly;
    private static readonly Action NextGroup = static () => group = (group + 1) % Groups.Length;
    private static readonly Action LowerGiantScale = static () => ModConfig.StepGiantificationScale(-GiantificationPolicy.ScaleStep);
    private static readonly Action RaiseGiantScale = static () => ModConfig.StepGiantificationScale(GiantificationPolicy.ScaleStep);
    private static readonly Action ResetAll = RoleScaleRuntime.ResetAll;
    private static readonly Dictionary<string, (Action Decrement, Action Increment, Action Reset)> Actions = BuildActions();
    private static bool currentWorldOnly = true;
    private static int group;

    internal static void Draw(MobileModPanel panel)
    {
        bool client = GiantificationRuntime.IsClient;
        bool enabled = client ? GiantificationRuntime.ActiveEnabled : ModConfig.GiantificationEnabled.Value;
        float scale = GiantificationRuntime.ActiveScale;
        panel.Toggle("巨化圣殿 · 兵种巨大化", enabled, GiantificationShrine.Status,
            client ? null : ModConfig.ToggleGiantification);
        panel.ScaleRow("巨大化倍率", scale.ToString("0.00", CultureInfo.InvariantCulture) + "x",
            client ? "主机设置" : "1.25x–3.00x · 步进 0.05x", scale != GiantificationPolicy.DefaultScale,
            client || scale <= GiantificationPolicy.MinScale ? null : LowerGiantScale,
            client || scale >= GiantificationPolicy.MaxScale ? null : RaiseGiantScale,
            client ? null : ModConfig.ResetGiantificationScale);

        RoleScaleRuntime.RefreshCounts();
        int biome = RoleScaleRuntime.CurrentBiome();
        int overrides = 0;
        foreach (var entry in RoleScaleCatalog.Entries)
            if (RoleScaleRuntime.TryGet(entry.Key, out _)) overrides++;

        panel.Toggle("仅显示当前世界", currentWorldOnly, "", ToggleWorld);
        panel.Step("角色分组", Groups[group], "", NextGroup);
        string resetStatus = overrides > 0 ? "已改 " + overrides + " 项" : "均为默认";
        if (RoleScaleRuntime.SavePending) resetStatus += "（待保存）";
        panel.Step("重置全部体型", resetStatus, "", overrides > 0 ? ResetAll : null);

        foreach (var entry in RoleScaleCatalog.Entries)
        {
            if (group != 0 && (int)entry.Group != group - 1) continue;
            int count = RoleScaleRuntime.Count(entry.Key);
            if (currentWorldOnly && !entry.IsVisible(biome) && count == 0) continue;

            bool custom = RoleScaleRuntime.TryGet(entry.Key, out float value);
            float defaultY = RoleScaleRuntime.DefaultY(entry, biome);
            if (!custom) value = defaultY;
            string help = "在场 " + count + " 名 · 默认 " + FormatScale(defaultY)
                + (custom ? " · 点中间重置" : "");
            var actions = Actions[entry.Key];
            panel.ScaleRow(entry.Name, FormatScale(value), help, custom,
                actions.Decrement, actions.Increment, custom ? actions.Reset : null);
        }
    }

    private static string FormatScale(float value) => value.ToString("0.000", CultureInfo.InvariantCulture) + "x";

    private static Dictionary<string, (Action, Action, Action)> BuildActions()
    {
        var actions = new Dictionary<string, (Action, Action, Action)>(StringComparer.Ordinal);
        foreach (var entry in RoleScaleCatalog.Entries)
        {
            string key = entry.Key;
            actions.Add(key, (() => Adjust(entry, -RoleScaleCatalog.Step),
                () => Adjust(entry, RoleScaleCatalog.Step), () => RoleScaleRuntime.Reset(key)));
        }
        return actions;
    }

    private static void Adjust(RoleScaleEntry entry, float delta)
    {
        if (!RoleScaleRuntime.TryGet(entry.Key, out float current))
            current = RoleScaleRuntime.DefaultY(entry, RoleScaleRuntime.CurrentBiome());
        if (delta < 0f ? current <= RoleScaleCatalog.Min : current >= RoleScaleCatalog.Max) return;
        RoleScaleRuntime.Set(entry.Key, current + delta);
    }
}
