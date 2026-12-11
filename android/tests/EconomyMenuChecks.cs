using System;
using System.Collections.Generic;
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
        private static bool seeded;
        internal static int ExpectedGemChestBonus => seeded ? 10 : 4;
        internal static bool ExpectedAutoTax => !seeded;
        private static readonly int[] Loaded = { 0, 201, 17, -8, 199, 200, 1, 42, int.MaxValue };
        private static readonly (int Role, string Title, string Key,
            Func<MelonPreferences_Entry<bool>> Enabled, Func<MelonPreferences_Entry<int>> Target)[] Rows =
        {
            (0, "工匠", "Workers", () => Config.AutoRestockWorkersEnabled, () => Config.AutoRestockWorkersTarget),
            (1, "弓箭手", "Archers", () => Config.AutoRestockArchersEnabled, () => Config.AutoRestockArchersTarget),
            (8, "火枪手 · 火枪", "Musketeers", () => Config.AutoRestockMusketeersEnabled, () => Config.AutoRestockMusketeersTarget),
            (2, "忍者", "Ninjas", () => Config.AutoRestockNinjasEnabled, () => Config.AutoRestockNinjasTarget),
            (3, "狂战士", "Berserkers", () => Config.AutoRestockBerserkersEnabled, () => Config.AutoRestockBerserkersTarget),
            (4, "无业村民 · 面包", "Peasants", () => Config.AutoRestockPeasantsEnabled, () => Config.AutoRestockPeasantsTarget),
            (5, "农民 · 镰刀", "Farmers", () => Config.AutoRestockFarmersEnabled, () => Config.AutoRestockFarmersTarget),
            (6, "投石车 · 火药桶", "CatapultBarrels", () => Config.AutoRestockCatapultBarrelsEnabled, () => Config.AutoRestockCatapultBarrelsTarget),
            (7, "希腊火焰塔 · 弹药", "FireTowerAmmo", () => Config.AutoRestockFireTowerAmmoEnabled, () => Config.AutoRestockFireTowerAmmoTarget)
        };

        internal static bool Seed(string argument)
        {
            if (argument != "--seed-economy-targets") return false;
            seeded = true;
            MelonPreferencesStub.Seed(Category, "NativeGemChestBonus", 15);
            MelonPreferencesStub.Seed(Category, "AutoTaxCollectionEnabled", false);
            for (int i = 0; i < Rows.Length; i++)
            {
                MelonPreferencesStub.Seed(Category, Rows[i].Key + "Enabled", i % 2 == 0);
                MelonPreferencesStub.Seed(Category, Rows[i].Key + "Target", Loaded[i]);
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
                Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/" + row.Key + "Enabled default=False"),
                    "real economy boolean PC key/default: " + row.Key);
                Checks.Check(MelonPreferencesStub.CreatedEntries.Contains(Category + "/" + row.Key + "Target default=15"),
                    "real economy integer PC key/default: " + row.Key);
                Checks.Check(row.Enabled().Value == (seeded && i % 2 == 0), "economy loaded boolean: " + row.Key);
                Checks.Check(row.Target().Value == (seeded ? Math.Clamp(Loaded[i], 1, 200) : 15),
                    "economy default or bounded real loaded value: " + row.Key);
            }
            Checks.Check(!ReferenceEquals(Config.MusketeerEnabled, Config.AutoRestockMusketeersEnabled),
                "career switch and automatic musketeer restock are distinct entries");
        }

        internal static void RunMenu()
        {
            var panel = new MobileModPanel();
            var before = Snapshot();
            int saves = MelonPreferencesStub.SaveCalls, messages = MelonLogger.MessageCalls;
            KingdomEnhancedMod.PatchEconomy_AutoRestock.Reads.Clear();
            MobileEconomyMenu.Draw(panel, 560f, 1f);
            Checks.Check(panel.Rows.Count == 20, "gem chest bonus and auto tax precede the nine economy restock pairs");
            if (panel.Rows.Count != 20) return;
            Checks.Check(before.SequenceEqual(Snapshot()) && MelonPreferencesStub.SaveCalls == saves
                && MelonLogger.MessageCalls == messages, "drawing the economy page neither normalizes nor saves/logs values");
            Checks.Check(KingdomEnhancedMod.PatchEconomy_AutoRestock.Reads.SequenceEqual(Rows.Select(row => row.Role)),
                "PC role order feeds the existing summary reader");
            CheckGemChestBonus(panel.Rows[0]);
            CheckAutoTax(panel.Rows[1]);
            for (int i = 0; i < Rows.Length; i++)
            {
                var expected = Rows[i];
                var toggle = panel.Rows[2 + i * 2];
                var quantity = panel.Rows[3 + i * 2];
                string unit = expected.Role == 6 || expected.Role == 7 ? "份" : "人";
                Checks.Check(toggle.Kind == "toggle" && toggle.Title == expected.Title + "自动补货"
                    && toggle.BoolValue == expected.Enabled().Value,
                    "economy toggle title and order: " + expected.Key);
                Checks.Check(quantity.Kind == "quantity" && quantity.Title == expected.Title + "目标（" + unit + "）"
                    && quantity.Value == expected.Target().Value, "economy quantity unit/value: " + expected.Key);
                Checks.Check(toggle.Help == "双倍金库付款 · summary:" + expected.Role && quantity.Help == toggle.Help,
                    "economy PC help passes through its cached summary: " + expected.Key);

                bool old = expected.Enabled().Value;
                before = Snapshot(); saves = MelonPreferencesStub.SaveCalls; messages = MelonLogger.MessageCalls;
                toggle.Action();
                var changed = Snapshot();
                Checks.Check(expected.Enabled().Value == !old && Changed(before, changed) == 1,
                    "toggle writes only its real entry: " + expected.Key);
                Checks.Check(MelonPreferencesStub.SaveCalls == saves + 1 && MelonLogger.MessageCalls == messages + 1,
                    "toggle saves/logs once: " + expected.Key);

                expected.Target().Value = 37;
                CheckAction(quantity.Increment, expected.Target, 38, 1, expected.Key + " plus");
                CheckAction(quantity.Decrement, expected.Target, 37, 1, expected.Key + " minus");
                expected.Target().Value = 1;
                CheckAction(quantity.Decrement, expected.Target, 1, 0, expected.Key + " minimum");
                expected.Target().Value = 200;
                CheckAction(quantity.Increment, expected.Target, 200, 0, expected.Key + " maximum");
            }
            // An action cached by a rendered row must follow the current field, not an old entry/value.
            var first = panel.Rows[3];
            var original = Config.AutoRestockWorkersTarget;
            Config.AutoRestockWorkersTarget = new MelonPreferences_Entry<int>(99);
            first.Increment();
            Checks.Check(Config.AutoRestockWorkersTarget.Value == 100 && original.Value == 200,
                "cached quantity action reads the current preference field");
            Config.AutoRestockWorkersTarget = original;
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
        internal sealed class RecordedRow
        {
            internal string Kind, Title, Help;
            internal int Value;
            internal bool BoolValue;
            internal Action Action, Decrement, Increment;
        }
        internal readonly List<RecordedRow> Rows = new();
        internal void Toggle(string title, bool value, string help, Action action)
            => Rows.Add(new RecordedRow { Kind = "toggle", Title = title, Help = help, Action = action, BoolValue = value });
        internal void Quantity(string title, int value, string help, Action decrement, Action increment)
            => Rows.Add(new RecordedRow { Kind = "quantity", Title = title, Help = help, Value = value,
                Decrement = decrement, Increment = increment });
    }
}

namespace KingdomEnhancedMod
{
    internal static class PatchEconomy_AutoRestock
    {
        internal static readonly List<int> Reads = new();
        internal static string GetSummary(int role) { Reads.Add(role); return "summary:" + role; }
    }
}
