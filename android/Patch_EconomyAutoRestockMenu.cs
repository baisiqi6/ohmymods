using System;
using MelonLoader;
using KingdomEnhancedMod;

namespace OhMyMods.AndroidProbe;

// The economy page uses the panel's common controls and the shared cached restock summary.
internal static class MobileEconomyMenu
{
    private const int MinTarget = 1;
    private const int MaxTarget = 200;
    private const int RolePapyrusScroll = 9;
    private const int RoleForgeSword = 10;
    private const int RoleBerserkerTower = 11;
    private const int RoleKnightTower = 12;
    private const int RolePikeman = 13;
    private const int RoleJavelinThrower = 14;
    private const int RoleCitizenHall = 15;
    private const int MaxPapyrusScrollTarget = 4;
    private const int MaxForgeSwordTarget = 4;
    private const int MaxFireTowerAmmoTarget = 12;
    private const string HelpPrefix = "双倍金库付款 · ";
    private static readonly Action GemChestBonusDecrement = static () => ChangeGemChestBonus(-1);
    private static readonly Action GemChestBonusIncrement = static () => ChangeGemChestBonus(1);
    private static readonly Action AutoTaxToggle = ToggleAutoTax;

    private const int Island = -1, Left = 0, Right = 1;

    private readonly struct TargetControl
    {
        internal readonly int Side;
        internal readonly string Title;
        internal readonly Action Decrement, Increment;

        internal TargetControl(int role, int side, string title)
        {
            Side = side;
            Title = title;
            Decrement = () => ChangeTarget(role, side, -1);
            Increment = () => ChangeTarget(role, side, 1);
        }
    }

    private readonly struct Row
    {
        internal readonly int Role;
        internal readonly string Title;
        internal readonly Action Toggle;
        internal readonly TargetControl[] Targets;

        internal Row(int role, string title)
        {
            Role = role;
            Title = title + "自动补货";
            Toggle = () => ToggleRole(role);
            Targets = Array.Empty<TargetControl>();
        }

        internal Row(int role, string title, string unit, bool sided = false) : this(role, title)
        {
            string suffix = "目标（" + unit + "）";
            Targets = sided
                ? new[] { new TargetControl(role, Left, title + "左" + suffix),
                          new TargetControl(role, Right, title + "右" + suffix) }
                : new[] { new TargetControl(role, Island, title + suffix) };
        }
    }

    private static readonly Row[] Rows =
    {
        new Row(0, "工匠", "人"),
        new Row(1, "弓箭手", "人"),
        new Row(8, "火枪手 · 火枪", "人"),
        new Row(2, "忍者", "人", sided: true),
        new Row(3, "狂战士", "人", sided: true),
        new Row(4, "无业村民 · 面包", "人"),
        new Row(RoleCitizenHall, "国民厅", "人"),
        new Row(5, "农民 · 镰刀", "人"),
        new Row(RolePikeman, "长枪兵 · 长矛", "人", sided: true),
        new Row(RoleJavelinThrower, "标枪兵 · 标枪", "人"),
        new Row(RolePapyrusScroll, "埃及卷轴 · 书铺", "本"),
        new Row(RoleForgeSword, "铁匠铺 · 大铁剑", "把"),
        new Row(6, "投石车 · 火药桶", "份", sided: true),
        new Row(7, "希腊火焰塔 · 弹药", "份", sided: true),
        new Row(RoleBerserkerTower, "狂战士隐士塔"),
        new Row(RoleKnightTower, "骑士隐士塔"),
    };

    internal static void Draw(MobileModPanel panel, float width, float scale)
    {
        panel.Quantity("原生宝石箱加成（颗）", ModConfig.NativeGemChestBonus.Value,
            "所有世界：开启未开原生宝石箱时额外掉落的钻石数（0关闭）；排除希腊坐骑岛自定义箱与金币箱。",
            GemChestBonusDecrement, GemChestBonusIncrement);
        panel.Toggle("自动上门收税", ModConfig.AutoTaxCollectionEnabled.Value,
            "所有世界·单机：猎人、农夫持币达到容量的75%（向上取整）时，金币变动会触发收税。最多3位税收官上门逐枚收取并顺路连收；白天可去墙外安全区，不收长矛兵/渔夫与骑士护盾币。",
            AutoTaxToggle);

        foreach (Row row in Rows)
        {
            bool egyptOnly = row.Role == RolePapyrusScroll || row.Role == RoleJavelinThrower;
            bool blocked = egyptOnly ? WorldConfigProfiles.IsEgyptOnlyBlocked
                : row.Role == 7 && WorldConfigProfiles.IsGreeceOnlyBlocked;
            string blockedBadge = egyptOnly ? MobileModPanel.EgyptOnlyBadge : MobileModPanel.GreeceOnlyBadge;
            string help = HelpPrefix + PatchEconomy_AutoRestock.GetSummary(row.Role);
            panel.Toggle(row.Title, EnabledEntry(row.Role).Value, help, row.Toggle,
                blocked: blocked, blockedBadge: blockedBadge);
            foreach (TargetControl target in row.Targets)
            {
                string targetHelp = target.Side == Island
                    ? help : HelpPrefix + PatchEconomy_AutoRestock.GetSummary(row.Role, target.Side);
                panel.Quantity(target.Title, TargetEntry(row.Role, target.Side).Value, targetHelp,
                    target.Decrement, target.Increment, blocked: blocked, blockedBadge: blockedBadge);
            }
        }
    }

    // ---- 真实配置入口：每次调用按 role 取当前字段；静态初始化只建行与缓存委托，
    //      不读取 entry，避免早于 MobilePlayerConfig.Initialize 捕获 null/旧值。 ----

    private static MelonPreferences_Entry<bool> EnabledEntry(int role)
    {
        switch (role)
        {
            case 0: return ModConfig.AutoRestockWorkersEnabled;
            case 1: return ModConfig.AutoRestockArchersEnabled;
            case 8: return ModConfig.AutoRestockMusketeersEnabled;
            case 2: return ModConfig.AutoRestockNinjasEnabled;
            case 3: return ModConfig.AutoRestockBerserkersEnabled;
            case 4: return ModConfig.AutoRestockPeasantsEnabled;
            case RoleCitizenHall: return ModConfig.AutoRestockCitizenHallsEnabled;
            case 5: return ModConfig.AutoRestockFarmersEnabled;
            case RolePapyrusScroll: return ModConfig.AutoRestockPapyrusScrollsEnabled;
            case RolePikeman: return ModConfig.AutoRestockPikemenEnabled;
            case RoleJavelinThrower: return ModConfig.AutoRestockJavelinThrowersEnabled;
            case RoleForgeSword: return ModConfig.AutoRestockForgeSwordsEnabled;
            case 6: return ModConfig.AutoRestockCatapultBarrelsEnabled;
            case 7: return ModConfig.AutoRestockFireTowerAmmoEnabled;
            case RoleBerserkerTower: return ModConfig.AutoRestockBerserkerTowersEnabled;
            case RoleKnightTower: return ModConfig.AutoRestockKnightTowersEnabled;
            default: throw new ArgumentOutOfRangeException(nameof(role), role, "unknown auto-restock role");
        }
    }

    private static MelonPreferences_Entry<int> TargetEntry(int role, int side)
    {
        switch (role)
        {
            case 0: return ModConfig.AutoRestockWorkersTarget;
            case 1: return ModConfig.AutoRestockArchersTarget;
            case 8: return ModConfig.AutoRestockMusketeersTarget;
            case 2: return side == Left ? ModConfig.AutoRestockNinjasLeftTarget : ModConfig.AutoRestockNinjasRightTarget;
            case 3: return side == Left ? ModConfig.AutoRestockBerserkersLeftTarget : ModConfig.AutoRestockBerserkersRightTarget;
            case 4: return ModConfig.AutoRestockPeasantsTarget;
            case RoleCitizenHall: return ModConfig.AutoRestockCitizenHallsTarget;
            case 5: return ModConfig.AutoRestockFarmersTarget;
            case RolePapyrusScroll: return ModConfig.AutoRestockPapyrusScrollsTarget;
            case RolePikeman: return side == Left ? ModConfig.AutoRestockPikemenLeftTarget : ModConfig.AutoRestockPikemenRightTarget;
            case RoleJavelinThrower: return ModConfig.AutoRestockJavelinThrowersTarget;
            case RoleForgeSword: return ModConfig.AutoRestockForgeSwordsTarget;
            case 6: return side == Left ? ModConfig.AutoRestockCatapultBarrelsLeftTarget : ModConfig.AutoRestockCatapultBarrelsRightTarget;
            case 7: return side == Left ? ModConfig.AutoRestockFireTowerAmmoLeftTarget : ModConfig.AutoRestockFireTowerAmmoRightTarget;
            default: throw new ArgumentOutOfRangeException(nameof(role), role, "unknown auto-restock role");
        }
    }

    // ---- 点按动作：唯一写入点。每个动作一次真实 entry 写 + 一条日志 + 一次 Save；
    //      目标到边界时值不变，直接返回；不触发 Tick/扫描/池/ensure。 ----

    private static void ChangeGemChestBonus(int step)
    {
        var entry = ModConfig.NativeGemChestBonus;
        int current = entry.Value;
        int value = Math.Clamp(current + step, 0, ModConfig.MaxNativeGemChestBonus);
        if (value == current) return;
        entry.Value = value;
        MelonLogger.Msg("ANDROID_ECONOMY_GEM_CHEST_BONUS bonus=" + value);
        ModConfig.Save();
    }

    private static void ToggleAutoTax()
    {
        var entry = ModConfig.AutoTaxCollectionEnabled;
        bool value = !entry.Value;
        entry.Value = value;
        MelonLogger.Msg("ANDROID_ECONOMY_AUTO_TAX enabled=" + value);
        ModConfig.Save();
    }

    private static void ToggleRole(int role)
    {
        MelonPreferences_Entry<bool> entry = EnabledEntry(role);
        bool value = !entry.Value;
        entry.Value = value;
        MelonLogger.Msg("ANDROID_ECONOMY_AUTORESTOCK role=" + role + " enabled=" + value);
        ModConfig.Save();
    }

    private static void ChangeTarget(int role, int side, int step)
    {
        MelonPreferences_Entry<int> entry = TargetEntry(role, side);
        int current = entry.Value;
        int max = role switch
        {
            RolePapyrusScroll => MaxPapyrusScrollTarget,
            RoleForgeSword => MaxForgeSwordTarget,
            RoleCitizenHall => 6,
            7 => MaxFireTowerAmmoTarget,
            _ => MaxTarget
        };
        int value = Math.Clamp(current + step, side == Island ? MinTarget : 0, max);
        if (value == current) return;
        entry.Value = value;
        string sideLabel = side == Island ? "" : side == Left ? " side=left" : " side=right";
        MelonLogger.Msg("ANDROID_ECONOMY_AUTORESTOCK role=" + role + sideLabel + " target=" + value);
        ModConfig.Save();
    }
}
