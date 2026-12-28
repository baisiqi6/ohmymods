using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using MelonLoader;
using Config = KingdomEnhancedMod.ModConfig;

namespace OhMyMods.AndroidProbe.Tests
{
    // Executes the real preferences/menu sources. Only the panel and cached runtime
    // summary are host doubles; there is no game, native purchase, or saved-file claim.
    internal static class EconomyMenuChecks
    {
        private const string Category = "OhMyMods.Android";
        private const string SeedFlag = "--seed-economy-targets";
        private const int ExpectedRowCount = 37;
        private static bool seeded;
        internal static bool TargetsSeeded => seeded;
        internal static int ExpectedGemChestBonus => seeded ? 10 : 4;
        internal static bool ExpectedAutoTax => !seeded;
        private static readonly int[] Loaded = { 0, 201, 17, -8, 199, 200, 50, 50, -2, 201, 10, 10, 42, int.MaxValue };
        private static readonly (int Role, string Title, string Key,
            Func<MelonPreferences_Entry<bool>> Enabled, Func<MelonPreferences_Entry<int>> Target)[] Rows =
        {
            (0, "工匠", "Workers", () => Config.AutoRestockWorkersEnabled, () => Config.AutoRestockWorkersTarget),
            (1, "弓箭手", "Archers", () => Config.AutoRestockArchersEnabled, () => Config.AutoRestockArchersTarget),
            (8, "火枪手 · 火枪", "Musketeers", () => Config.AutoRestockMusketeersEnabled, () => Config.AutoRestockMusketeersTarget),
            (2, "忍者", "Ninjas", () => Config.AutoRestockNinjasEnabled, () => Config.AutoRestockNinjasTarget),
            (3, "狂战士", "Berserkers", () => Config.AutoRestockBerserkersEnabled, () => Config.AutoRestockBerserkersTarget),
            (4, "无业村民 · 面包", "Peasants", () => Config.AutoRestockPeasantsEnabled, () => Config.AutoRestockPeasantsTarget),
            (15, "国民厅", "CitizenHalls", () => Config.AutoRestockCitizenHallsEnabled, () => Config.AutoRestockCitizenHallsTarget),
            (5, "农民 · 镰刀", "Farmers", () => Config.AutoRestockFarmersEnabled, () => Config.AutoRestockFarmersTarget),
            (13, "长枪兵 · 长矛", "Pikemen", () => Config.AutoRestockPikemenEnabled, () => Config.AutoRestockPikemenLeftTarget),
            (14, "标枪兵 · 标枪", "JavelinThrowers", () => Config.AutoRestockJavelinThrowersEnabled, () => Config.AutoRestockJavelinThrowersTarget),
            (9, "埃及卷轴 · 书铺", "PapyrusScrolls", () => Config.AutoRestockPapyrusScrollsEnabled, () => Config.AutoRestockPapyrusScrollsTarget),
            (10, "铁匠铺 · 大铁剑", "ForgeSwords", () => Config.AutoRestockForgeSwordsEnabled, () => Config.AutoRestockForgeSwordsTarget),
            (6, "投石车 · 火药桶", "CatapultBarrels", () => Config.AutoRestockCatapultBarrelsEnabled, () => Config.AutoRestockCatapultBarrelsTarget),
            (7, "希腊火焰塔 · 弹药", "FireTowerAmmo", () => Config.AutoRestockFireTowerAmmoEnabled, () => Config.AutoRestockFireTowerAmmoTarget),
            (11, "狂战士隐士塔", "BerserkerTowers", () => Config.AutoRestockBerserkerTowersEnabled, null),
            (12, "骑士隐士塔", "KnightTowers", () => Config.AutoRestockKnightTowersEnabled, null)
        };

        internal static bool Seed(string argument)
        {
            if (argument != SeedFlag) return false;
            seeded = true;
            MelonPreferencesStub.Seed(Category, "NativeGemChestBonus", 15);
            MelonPreferencesStub.Seed(Category, "AutoTaxCollectionEnabled", false);
            for (int i = 0; i < Rows.Length; i++)
            {
                var row = Rows[i];
                MelonPreferencesStub.Seed(Category, row.Key + "Enabled", row.Target == null || i % 2 == 0);
                if (row.Role == 13)
                {
                    MelonPreferencesStub.Seed(Category, "PikemenLeftTarget", Loaded[i]);
                    MelonPreferencesStub.Seed(Category, "PikemenRightTarget", 201);
                }
                else if (row.Target != null)
                    MelonPreferencesStub.Seed(Category, row.Key + "Target", Loaded[i]);
            }
            return true;
        }

        internal static void AfterInitialize()
        {
            Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/NativeGemChestBonus default=4"),
                "native gem chest bonus uses the PC key and default");
            Checks.Check(Config.NativeGemChestBonus.Value == ExpectedGemChestBonus,
                "native gem chest bonus defaults to four or clamps the seeded value to ten");
            Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/AutoTaxCollectionEnabled default=True"),
                "automatic tax collection uses the PC key and defaults on");
            Checks.Check(Config.AutoTaxCollectionEnabled.Value == ExpectedAutoTax,
                "automatic tax collection defaults on and loads a saved off setting");
            for (int i = 0; i < Rows.Length; i++)
            {
                var row = Rows[i];
                bool enabledByDefault = row.Role == 10;
                Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/" + row.Key + "Enabled default=" + enabledByDefault),
                    "real economy boolean PC key/default: " + row.Key);
                bool expectedEnabled = seeded ? row.Target == null || i % 2 == 0 : enabledByDefault;
                Checks.Check(row.Enabled().Value == expectedEnabled, "economy loaded boolean: " + row.Key);
                if (row.Target == null) continue;

                if (row.Role == 13)
                {
                    Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/PikemenLeftTarget default=15")
                        && MelonPreferencesStub.CreatedEntries.Contains(Category + "/PikemenRightTarget default=15")
                        && Config.AutoRestockPikemenLeftTarget.Value == (seeded ? 0 : 15)
                        && Config.AutoRestockPikemenRightTarget.Value == (seeded ? 200 : 15), "pike wing preferences");
                    continue;
                }
                int defaultTarget = row.Role is 9 or 10 or 15 ? 4 : row.Role == 7 ? 12 : 15;
                int maxTarget = row.Role is 9 or 10 ? 4 : row.Role == 15 ? 6 : row.Role == 7 ? 12 : 200;
                Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/" + row.Key + "Target default=" + defaultTarget),
                    "real economy integer PC key/default: " + row.Key);
                bool sided = SidedTargets(row.Role).Length != 0;
                int expected = !seeded ? defaultTarget
                    : row.Role == 7 ? Math.Clamp(Loaded[i], 0, maxTarget)
                    : sided ? Loaded[i] : Math.Clamp(Loaded[i], 1, maxTarget);
                Checks.Check(row.Target().Value == expected, "economy default or loaded value: " + row.Key);
            }
            Checks.Check(!ReferenceEquals(Config.MusketeerEnabled, Config.AutoRestockMusketeersEnabled),
                "career switch and automatic musketeer restock are distinct entries");
        }

        internal static void RunColdStartSeedCase()
        {
            string executable = Environment.ProcessPath;
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true };
            if (Path.GetFileNameWithoutExtension(executable) == "dotnet")
                start.ArgumentList.Add(typeof(EconomyMenuChecks).Assembly.Location);
            start.ArgumentList.Add(SeedFlag);
            start.ArgumentList.Add("--config-only");
            using var process = Process.Start(start);
            var output = process.StandardOutput.ReadToEndAsync();
            bool exited = process.WaitForExit(10000);
            if (!exited) process.Kill(entireProcessTree: true);
            string report = output.GetAwaiter().GetResult();
            if (!exited || process.ExitCode != 0) Console.WriteLine(report);
            Checks.Check(exited && process.ExitCode == 0, "economy menu loads and toggles seeded preferences on cold start");
        }

        internal static void RunMenu()
        {
            var panel = new MobileModPanel();
            var before = Snapshot();
            int saves = MelonPreferencesStub.SaveCalls, messages = MelonLogger.MessageCalls;
            KingdomEnhancedMod.PatchEconomy_AutoRestock.Reads.Clear();
            MobileEconomyMenu.Draw(panel, 560f, 1f);
            Checks.Check(panel.Rows.Count == ExpectedRowCount, "gem chest bonus and auto tax precede sixteen restock toggles and nineteen targets");
            if (panel.Rows.Count != ExpectedRowCount) return;
            Checks.Check(before.SequenceEqual(Snapshot()) && MelonPreferencesStub.SaveCalls == saves
                && MelonLogger.MessageCalls == messages, "drawing the economy page neither normalizes nor saves/logs values");
            var expectedSummaryReads = Rows.SelectMany(row => SidedTargets(row.Role).Length == 0
                ? new[] { (row.Role, -1) } : new[] { (row.Role, -1), (row.Role, 0), (row.Role, 1) });
            Checks.Check(KingdomEnhancedMod.PatchEconomy_AutoRestock.Reads.SequenceEqual(expectedSummaryReads),
                "PC role order and left/right order feed the existing summary reader");
            CheckGemChestBonus(panel.Rows[0]);
            CheckAutoTax(panel.Rows[1]);
            int index = 2;
            foreach (var expected in Rows)
            {
                var toggle = panel.Rows[index++];
                string unit = expected.Role switch
                {
                    9 => "本",
                    10 => "把",
                    6 or 7 => "份",
                    _ => "人"
                };
                Checks.Check(toggle.Kind == "toggle" && toggle.Title == expected.Title + "自动补货"
                    && toggle.BoolValue == expected.Enabled().Value, "economy toggle title and order: " + expected.Key);
                string summary = "双倍金库付款 · summary:" + expected.Role;
                Checks.Check(toggle.Help == summary, "economy toggle uses the role summary: " + expected.Key);

                bool old = expected.Enabled().Value;
                before = Snapshot(); saves = MelonPreferencesStub.SaveCalls; messages = MelonLogger.MessageCalls;
                toggle.Action();
                Checks.Check(expected.Enabled().Value == !old && Changed(before, Snapshot()) == 1,
                    "toggle writes only its real entry: " + expected.Key);
                Checks.Check(MelonPreferencesStub.SaveCalls == saves + 1 && MelonLogger.MessageCalls == messages + 1
                    && MelonLogger.LastMessage == "ANDROID_ECONOMY_AUTORESTOCK role=" + expected.Role + " enabled=" + !old,
                    "toggle saves/logs once: " + expected.Key);

                if (expected.Target == null) continue;

                var sided = SidedTargets(expected.Role);
                if (sided.Length == 0)
                    CheckTarget(panel.Rows[index++], expected.Target, expected.Title, unit, summary, expected.Role, -1);
                else
                {
                    CheckTarget(panel.Rows[index++], sided[0], expected.Title + "左", unit, summary + ":0", expected.Role, 0);
                    CheckTarget(panel.Rows[index++], sided[1], expected.Title + "右", unit, summary + ":1", expected.Role, 1);
                }
            }
            // An action cached by a rendered row must follow the current field, not an old entry/value.
            var first = panel.Rows[3];
            var original = Config.AutoRestockWorkersTarget;
            Config.AutoRestockWorkersTarget = new MelonPreferences_Entry<int>(99);
            first.Increment();
            Checks.Check(Config.AutoRestockWorkersTarget.Value == 100 && original.Value == 200,
                "cached quantity action reads the current preference field");
            Config.AutoRestockWorkersTarget = original;
            CheckGreekFireTowerWorldLock();
            CheckEgyptPapyrusWorldLock();
        }

        private static void CheckGreekFireTowerWorldLock()
        {
            const string title = "希腊火焰塔 · 弹药";
            var restricted = new MobileModPanel();
            KingdomEnhancedMod.WorldConfigProfiles.IsGreeceOnlyBlocked = true;
            try { MobileEconomyMenu.Draw(restricted, 560f, 1f); }
            finally { KingdomEnhancedMod.WorldConfigProfiles.IsGreeceOnlyBlocked = false; }

            Checks.Check(restricted.Rows.Where(row => row.Title.StartsWith(title, StringComparison.Ordinal))
                .Select(row => (row.Title, row.Blocked, row.BlockedBadge)).SequenceEqual(new[]
                {
                    (title + "自动补货", true, "仅希腊可用"),
                    (title + "左目标（份）", true, "仅希腊可用"),
                    (title + "右目标（份）", true, "仅希腊可用")
                }), "outside Greece, the fire tower switch and both targets are blocked with the Greece badge");
            Checks.Check(restricted.Rows.Count == ExpectedRowCount && restricted.Rows
                .Where(row => !row.Title.StartsWith(title, StringComparison.Ordinal)).All(row => !row.Blocked),
                "the Greece lock leaves the other restock roles, including both hermit towers, available");

            var available = new MobileModPanel();
            MobileEconomyMenu.Draw(available, 560f, 1f);
            var fireTower = available.Rows.Where(row => row.Title.StartsWith(title, StringComparison.Ordinal)).ToArray();
            bool enabled = Config.AutoRestockFireTowerAmmoEnabled.Value;
            Checks.Check(fireTower.Length == 3 && fireTower.All(row => !row.Blocked)
                && fireTower[0].Action != null && fireTower.Skip(1).All(row => row.Decrement != null && row.Increment != null),
                "all three fire tower controls become adjustable again when the world lock clears");
            if (fireTower.Length != 3 || fireTower[0].Action == null) return;
            fireTower[0].Action();
            Checks.Check(Config.AutoRestockFireTowerAmmoEnabled.Value == !enabled,
                "the fire tower switch changes its preference again once available");
            fireTower[0].Action();
        }

        private static void CheckEgyptPapyrusWorldLock()
        {
            const string title = "埃及卷轴 · 书铺";
            var restricted = new MobileModPanel();
            KingdomEnhancedMod.WorldConfigProfiles.IsEgyptOnlyBlocked = true;
            try { MobileEconomyMenu.Draw(restricted, 560f, 1f); }
            finally { KingdomEnhancedMod.WorldConfigProfiles.IsEgyptOnlyBlocked = false; }

            Checks.Check(restricted.Rows.Where(row => row.Title.StartsWith(title, StringComparison.Ordinal))
                .Select(row => (row.Title, row.Blocked, row.BlockedBadge)).SequenceEqual(new[]
                {
                    (title + "自动补货", true, "仅埃及可用"),
                    (title + "目标（本）", true, "仅埃及可用")
                }), "outside Egypt, both scroll controls are blocked with the Egypt badge");
            const string javelin = "标枪兵 · 标枪";
            Checks.Check(restricted.Rows.Where(row => row.Title.StartsWith(javelin, StringComparison.Ordinal))
                .Select(row => (row.Title, row.Blocked, row.BlockedBadge)).SequenceEqual(new[]
                {
                    (javelin + "自动补货", true, "仅埃及可用"),
                    (javelin + "目标（人）", true, "仅埃及可用")
                }), "outside Egypt, both javelin controls are blocked");
            Checks.Check(restricted.Rows.Count == ExpectedRowCount && restricted.Rows
                .Where(row => !row.Title.StartsWith(title, StringComparison.Ordinal)
                    && !row.Title.StartsWith(javelin, StringComparison.Ordinal)).All(row => !row.Blocked),
                "the Egypt lock leaves the other restock roles, including both hermit towers, available");
        }

        private static Func<MelonPreferences_Entry<int>>[] SidedTargets(int role) => role switch
        {
            2 => new Func<MelonPreferences_Entry<int>>[] { () => Config.AutoRestockNinjasLeftTarget, () => Config.AutoRestockNinjasRightTarget },
            3 => new Func<MelonPreferences_Entry<int>>[] { () => Config.AutoRestockBerserkersLeftTarget, () => Config.AutoRestockBerserkersRightTarget },
            6 => new Func<MelonPreferences_Entry<int>>[] { () => Config.AutoRestockCatapultBarrelsLeftTarget, () => Config.AutoRestockCatapultBarrelsRightTarget },
            13 => new Func<MelonPreferences_Entry<int>>[] { () => Config.AutoRestockPikemenLeftTarget, () => Config.AutoRestockPikemenRightTarget },
            7 => new Func<MelonPreferences_Entry<int>>[] { () => Config.AutoRestockFireTowerAmmoLeftTarget, () => Config.AutoRestockFireTowerAmmoRightTarget },
            _ => Array.Empty<Func<MelonPreferences_Entry<int>>>()
        };

        private static void CheckTarget(MobileModPanel.RecordedRow row, Func<MelonPreferences_Entry<int>> entry,
            string title, string unit, string help, int role, int side)
        {
            Checks.Check(row.Kind == "quantity" && row.Title == title + "目标（" + unit + "）"
                && row.Value == entry().Value && row.Help == help, "economy quantity title, value and help: " + title);
            int min = side < 0 ? 1 : 0;
            string sideLabel = side < 0 ? "" : side == 0 ? " side=left" : " side=right";
            string receipt = "ANDROID_ECONOMY_AUTORESTOCK role=" + role + sideLabel + " target=";
            int initial = role is 9 or 10 or 15 ? 3 : role == 7 ? 11 : 37;
            int max = role is 9 or 10 ? 4 : role == 15 ? 6 : role == 7 ? 12 : 200;
            entry().Value = initial;
            CheckAction(row.Increment, entry, initial + 1, 1, title + " plus");
            Checks.Check(MelonLogger.LastMessage == receipt + (initial + 1), "quantity plus logs role and target: " + title);
            CheckAction(row.Decrement, entry, initial, 1, title + " minus");
            Checks.Check(MelonLogger.LastMessage == receipt + initial, "quantity minus logs role and target: " + title);
            entry().Value = min;
            CheckAction(row.Decrement, entry, min, 0, title + " minimum");
            entry().Value = max;
            CheckAction(row.Increment, entry, max, 0, title + " maximum");
        }

        private static void CheckGemChestBonus(MobileModPanel.RecordedRow row)
        {
            Checks.Check(row.Kind == "quantity" && row.Title == "原生宝石箱加成（颗）"
                && row.Value == Config.NativeGemChestBonus.Value
                && row.Help == "所有世界：开启未开原生宝石箱时额外掉落的钻石数（0关闭）；排除希腊坐骑岛自定义箱与金币箱。",
                "first economy row displays the current gem chest bonus and its scope");

            var original = Config.NativeGemChestBonus;
            int initialValue = original.Value;
            CheckAction(row.Decrement, () => Config.NativeGemChestBonus, initialValue - 1, 1, "gem chest bonus minus");
            Checks.Check(MelonLogger.LastMessage == "ANDROID_ECONOMY_GEM_CHEST_BONUS bonus=" + (initialValue - 1),
                "decrement logs the new gem chest bonus");
            CheckAction(row.Increment, () => Config.NativeGemChestBonus, initialValue, 1, "gem chest bonus plus");
            Checks.Check(MelonLogger.LastMessage == "ANDROID_ECONOMY_GEM_CHEST_BONUS bonus=" + initialValue,
                "increment logs the new gem chest bonus");

            Config.NativeGemChestBonus = new MelonPreferences_Entry<int>(0);
            CheckAction(row.Decrement, () => Config.NativeGemChestBonus, 0, 0, "gem chest bonus minimum");
            CheckAction(row.Increment, () => Config.NativeGemChestBonus, 1, 1, "cached gem chest bonus plus");
            CheckAction(row.Decrement, () => Config.NativeGemChestBonus, 0, 1, "cached gem chest bonus minus");
            Config.NativeGemChestBonus.Value = 10;
            CheckAction(row.Increment, () => Config.NativeGemChestBonus, 10, 0, "gem chest bonus maximum");
            var redraw = new MobileModPanel();
            MobileEconomyMenu.Draw(redraw, 560f, 1f);
            Checks.Check(redraw.Rows[0].Value == 10
                && ReferenceEquals(redraw.Rows[0].Decrement, row.Decrement)
                && ReferenceEquals(redraw.Rows[0].Increment, row.Increment)
                && original.Value == initialValue,
                "redraw and cached actions use the replacement gem chest entry");
            Config.NativeGemChestBonus = original;
        }

        private static void CheckAutoTax(MobileModPanel.RecordedRow row)
        {
            var original = Config.AutoTaxCollectionEnabled;
            bool initialValue = original.Value;
            Checks.Check(row.Kind == "toggle" && row.Title == "自动上门收税"
                && row.BoolValue == initialValue
                && row.Help == "所有世界·单机：猎人、农夫持币达到容量的75%（向上取整）时，金币变动会触发收税。最多3位税收官上门逐枚收取并顺路连收；白天可去墙外安全区，不收长矛兵/渔夫与骑士护盾币。",
                "second economy row displays the current auto tax setting and scope");
            CheckAutoTaxToggle(row.Action, !initialValue);

            Config.AutoTaxCollectionEnabled = new MelonPreferences_Entry<bool>(!initialValue);
            CheckAutoTaxToggle(row.Action, initialValue);
            var redraw = new MobileModPanel();
            MobileEconomyMenu.Draw(redraw, 560f, 1f);
            Checks.Check(original.Value == !initialValue && redraw.Rows[1].BoolValue == initialValue
                && ReferenceEquals(redraw.Rows[1].Action, row.Action),
                "redraw and cached toggle use the replacement auto tax entry");
            original.Value = initialValue;
            Config.AutoTaxCollectionEnabled = original;
        }

        private static void CheckAutoTaxToggle(Action action, bool expected)
        {
            var before = Snapshot();
            int saves = MelonPreferencesStub.SaveCalls, messages = MelonLogger.MessageCalls;
            action();
            Checks.Check(Config.AutoTaxCollectionEnabled.Value == expected && Changed(before, Snapshot()) == 1,
                "auto tax toggle changes only the current auto tax entry");
            Checks.Check(MelonPreferencesStub.SaveCalls == saves + 1 && MelonLogger.MessageCalls == messages + 1
                && MelonLogger.LastMessage == "ANDROID_ECONOMY_AUTO_TAX enabled=" + expected,
                "auto tax toggle saves once and logs the new value once");
        }

        private static void CheckAction(Action action, Func<MelonPreferences_Entry<int>> entry,
            int value, int expectedSaves, string label)
        {
            var before = Snapshot();
            int saves = MelonPreferencesStub.SaveCalls, messages = MelonLogger.MessageCalls;
            action();
            Checks.Check(entry().Value == value && Changed(before, Snapshot()) == expectedSaves,
                "quantity changes only the chosen entry or stays at bound: " + label);
            Checks.Check(MelonPreferencesStub.SaveCalls == saves + expectedSaves
                && MelonLogger.MessageCalls == messages + expectedSaves, "quantity save/log count: " + label);
        }

        private static object[] Snapshot()
            => typeof(Config).GetFields(BindingFlags.NonPublic | BindingFlags.Static)
                .Where(field => field.FieldType.IsGenericType
                    && field.FieldType.GetGenericTypeDefinition() == typeof(MelonPreferences_Entry<>))
                .OrderBy(field => field.Name, StringComparer.Ordinal)
                .Select(field => field.FieldType.GetField("Value", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(field.GetValue(null))).ToArray();

        private static int Changed(object[] before, object[] after)
            => before.Zip(after, (left, right) => Equals(left, right) ? 0 : 1).Sum();
    }
}

namespace OhMyMods.AndroidProbe
{
    internal sealed class MobileModPanel
    {
        internal const string GreeceOnlyBadge = "仅希腊可用";
        internal const string EgyptOnlyBadge = "仅埃及可用";

        internal sealed class RecordedRow
        {
            internal string Kind, Title, Help, BlockedBadge;
            internal int Value;
            internal bool BoolValue, Blocked;
            internal Action Action, Decrement, Increment;
        }
        internal readonly List<RecordedRow> Rows = new();
        internal void Toggle(string title, bool value, string help, Action action,
            bool blocked = false, string blockedBadge = GreeceOnlyBadge)
            => Rows.Add(new RecordedRow { Kind = "toggle", Title = title, Help = help, Action = action, BoolValue = value,
                Blocked = blocked, BlockedBadge = blockedBadge });
        internal void Quantity(string title, int value, string help, Action decrement, Action increment,
            bool blocked = false, string blockedBadge = GreeceOnlyBadge)
            => Rows.Add(new RecordedRow { Kind = "quantity", Title = title, Help = help, Value = value,
                Decrement = decrement, Increment = increment, Blocked = blocked, BlockedBadge = blockedBadge });
    }
}

namespace KingdomEnhancedMod
{
    internal static class WorldConfigProfiles
    {
        internal static bool IsGreeceOnlyBlocked { get; set; }
        internal static bool IsEgyptOnlyBlocked { get; set; }
    }

    internal static class PatchEconomy_AutoRestock
    {
        internal static readonly List<(int Role, int Side)> Reads = new();

        internal static string GetSummary(int role) => GetSummary(role, -1);

        internal static string GetSummary(int role, int side)
        {
            Reads.Add((role, side));
            return side < 0 ? "summary:" + role : "summary:" + role + ":" + side;
        }
    }
}
