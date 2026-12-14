using System;
using System.Collections.Generic;
using KingdomEnhancedMod;

// 纯策略测试：由 Tests.csproj 直接编译链接生产文件 il2cpp/Patch_MountIslandSplitPolicy.cs（不镜像实现）。
// 分组契约：原双岛 8+8 表与 Issue #556 的 7 条埃及坐骑。
internal static class Program
{
    private static int _checks;
    private static readonly List<string> Failures = new List<string>();

    private static void Check(bool condition, string label)
    {
        _checks++;
        if (!condition) Failures.Add(label);
    }

    private static void CheckEq(int expected, int actual, string label) =>
        Check(expected == actual, label + $" (expected={expected} actual={actual})");

    private static int Main()
    {
        // A 组北境与樱林、B 组幽林与奇境、C 组埃及。
        string[] aIds =
        {
            "norselands.gullinbursti", "norselands.sleipnir", "norselands.reindeer", "norselands.catcart",
            "norselands.kelpie", "norselands.hrimfaxe", "norselands.wolf", "bamboo.kirin",
        };
        string[] bIds =
        {
            "woodlands.beetle", "woodlands.golem", "woodlands.gamigin", "woodlands.mansion",
            "swamp.eggsteed", "deadlands.grave", "santahouse.reindeer", "anniversary.rainbowpony",
        };
        string[] cIds =
        {
            "egypt.camel", "egypt.crocodile", "egypt.largeblackcat", "egypt.scarab",
            "egypt.scorpion", "egypt.chariot", "egypt.skeletonhorse",
        };

        // 1) 契约表 8+8+7、23 条互不重复。
        CheckEq(8, aIds.Length, "A 组条目数");
        CheckEq(8, bIds.Length, "B 组条目数");
        CheckEq(7, cIds.Length, "C 组条目数");
        var union = new HashSet<string>();
        foreach (string id in aIds) Check(union.Add(id), "A 组重复 Id: " + id);
        foreach (string id in bIds) Check(union.Add(id), "B 组重复 Id: " + id);
        foreach (string id in cIds) Check(union.Add(id), "C 组重复 Id: " + id);
        CheckEq(23, union.Count, "23 条并集唯一");

        // 2) 逐条核对每个 Id 的 new-grant 目标岛。
        foreach (string id in aIds)
            CheckEq(MountIslandSplitPolicy.PrimaryLand, MountIslandSplitPolicy.GetTargetLand(id), "A→Primary: " + id);
        foreach (string id in bIds)
            CheckEq(MountIslandSplitPolicy.SecondaryLand, MountIslandSplitPolicy.GetTargetLand(id), "B→Secondary: " + id);
        foreach (string id in cIds)
            CheckEq(MountIslandSplitPolicy.TertiaryLand, MountIslandSplitPolicy.GetTargetLand(id), "C→Tertiary: " + id);

        foreach (string id in aIds)
            CheckEq(7, MountIslandSplitPolicy.GetTargetLand(6, id), "Egypt A: " + id);
        foreach (string id in bIds)
            CheckEq(id == "deadlands.grave" ? -1 : 8, MountIslandSplitPolicy.GetTargetLand(6, id), "Egypt B: " + id);
        foreach (string id in cIds)
            CheckEq(-1, MountIslandSplitPolicy.GetTargetLand(6, id), "Egypt native: " + id);
        CheckEq(10, MountIslandSplitPolicy.GetRequiredFileCapacity(6), "Egypt file capacity");
        CheckEq(15, MountIslandSplitPolicy.GetRequiredFileCapacity(5), "Greece file capacity");
        for (int land = 7; land <= 9; land++)
        {
            Check(MountIslandSplitPolicy.TryGetMapIndex(6, land, out int egyptUi) && egyptUi == land
                && MountIslandSplitPolicy.TryGetPhysicalIndex(6, egyptUi, out int back) && back == land, "Egypt tuple " + land);
            Check(!MountIslandSplitPolicy.IsExtensionLand(5, land), "Greek native " + land);
        }
#if KTC_GAME_248 || KTC_GAME_250
        Check(MountIslandSplitPolicy.IsSupportedExtensionBiome(6), "Egypt desktop build");
#else
        Check(!MountIslandSplitPolicy.IsSupportedExtensionBiome(6), "Egypt excluded on this build");
#endif

        // 3) norselands.wolf：其 SteedType=13（catalog CrossWorldMountData.cs 字面量）与 SecondaryLand 同值，
        //    必须按 Id 归 Primary，不得按 int/SteedType 猜岛。
        CheckEq(MountIslandSplitPolicy.PrimaryLand, MountIslandSplitPolicy.GetTargetLand("norselands.wolf"), "wolf→Primary");
        Check(MountIslandSplitPolicy.GetTargetLand("norselands.wolf") != MountIslandSplitPolicy.SecondaryLand,
            "wolf 不因 SteedType 13 归 Secondary");

        // 4) 未知 / null / 大小写差异 / 空白 / 近似串 → -1（不得有默认岛）。
        string[] rejected =
        {
            null, "", " ", "Norselands.Wolf", "NORSELANDS.WOLF", "norselands.wolf ",
            " norselands.wolf", "norselands.wolfs", "bamboo.Kirin", "woodlands.Mansion",
            "norselands.", "greek.pegasus",
        };
        foreach (string probe in rejected)
            CheckEq(-1, MountIslandSplitPolicy.GetTargetLand(probe), "拒绝未知: '" + (probe ?? "<null>") + "'");

        // 5) IsExtensionLand：仅 11/13/14；原生 0..10、宫廷 12、负数与界外均 false。
        Check(MountIslandSplitPolicy.IsExtensionLand(11), "11 是扩展岛");
        Check(MountIslandSplitPolicy.IsExtensionLand(13), "13 是扩展岛");
        Check(MountIslandSplitPolicy.IsExtensionLand(14), "14 是扩展岛");
        int[] nonExtension = { -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 15, 99 };
        foreach (int land in nonExtension)
            Check(!MountIslandSplitPolicy.IsExtensionLand(land), "非扩展岛: " + land);

        // 6) 物理→UI：仅 11→10、13→11、14→12；其余 false 且 ui=-1。
        Check(MountIslandSplitPolicy.TryGetMapIndex(11, out int ui11) && ui11 == 10, "物理 11 → UI 10");
        Check(MountIslandSplitPolicy.TryGetMapIndex(13, out int ui13) && ui13 == 11, "物理 13 → UI 11");
        Check(MountIslandSplitPolicy.TryGetMapIndex(14, out int ui14) && ui14 == 12, "物理 14 → UI 12");
        int[] noMapIndex = { -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 15, 99 };
        foreach (int land in noMapIndex)
        {
            bool ok = MountIslandSplitPolicy.TryGetMapIndex(land, out int ui);
            Check(!ok && ui == -1, $"无 UI 映射: {land} (ok={ok} ui={ui})");
        }

        // 7) UI→物理：仅 10→11、11→13、12→14；其余 false 且 physical=-1。
        Check(MountIslandSplitPolicy.TryGetPhysicalIndex(10, out int p10) && p10 == 11, "UI 10 → 物理 11");
        Check(MountIslandSplitPolicy.TryGetPhysicalIndex(11, out int p11) && p11 == 13, "UI 11 → 物理 13");
        Check(MountIslandSplitPolicy.TryGetPhysicalIndex(12, out int p12) && p12 == 14, "UI 12 → 物理 14");
        int[] noPhysicalIndex = { -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 13, 14, 99 };
        foreach (int ui in noPhysicalIndex)
        {
            bool ok = MountIslandSplitPolicy.TryGetPhysicalIndex(ui, out int physical);
            Check(!ok && physical == -1, $"无物理映射: {ui} (ok={ok} physical={physical})");
        }

        // 8) 双向互逆：physical→ui→physical 与 ui→physical→ui 均回到原值。
        foreach (int land in new[] { 11, 13, 14 })
            Check(MountIslandSplitPolicy.TryGetMapIndex(land, out int ui)
                  && MountIslandSplitPolicy.TryGetPhysicalIndex(ui, out int back)
                  && back == land, "互逆 physical→ui→physical: " + land);
        foreach (int ui in new[] { 10, 11, 12 })
            Check(MountIslandSplitPolicy.TryGetPhysicalIndex(ui, out int physical)
                  && MountIslandSplitPolicy.TryGetMapIndex(physical, out int backUi)
                  && backUi == ui, "互逆 ui→physical→ui: " + ui);

        // 9) 常量契约（用字面量独立核对，不依赖生产常量自证）。
        CheckEq(11, MountIslandSplitPolicy.PrimaryLand, "PrimaryLand");
        CheckEq(13, MountIslandSplitPolicy.SecondaryLand, "SecondaryLand");
        CheckEq(14, MountIslandSplitPolicy.TertiaryLand, "TertiaryLand");
        CheckEq(15, MountIslandSplitPolicy.RequiredFileCapacity, "RequiredFileCapacity");
        CheckEq(10, MountIslandSplitPolicy.PrimaryUi, "PrimaryUi");
        CheckEq(11, MountIslandSplitPolicy.SecondaryUi, "SecondaryUi");
        CheckEq(12, MountIslandSplitPolicy.TertiaryUi, "TertiaryUi");
        Check(MountIslandSplitPolicy.RequiredFileCapacity >= MountIslandSplitPolicy.TertiaryLand + 1,
            "文件容量覆盖 0..14");

        // 同时编译实际 catalog，防止策略遗漏新增目录项或与目录 Id 拼写漂移。
        var catalogIds = new HashSet<string>();
        var egyptCounts = new int[3];
        foreach (var definition in CrossWorldMountCatalog.Definitions)
        {
            int egyptLand = MountIslandSplitPolicy.GetTargetLand(6, definition.Id);
            if (egyptLand >= 7) egyptCounts[egyptLand - 7]++;
            if (!CrossWorldMountPolicy.IsDefinitionAvailableInBiome(5, definition))
            {
                Check(egyptLand is 8 or 9, "Egypt-only definition has a target: " + definition.Id);
                CheckEq(-1, MountIslandSplitPolicy.GetTargetLand(definition.Id), "no Greek target: " + definition.Id);
                continue;
            }
            Check(catalogIds.Add(definition.Id), "生产目录 Id 唯一: " + definition.Id);
            Check(union.Contains(definition.Id), "分组覆盖实际目录: " + definition.Id);
            Check(MountIslandSplitPolicy.IsExtensionLand(MountIslandSplitPolicy.GetTargetLand(definition.Id)),
                "实际目录有扩展目标: " + definition.Id);
        }
        Check(catalogIds.SetEquals(union), "分组并集精确等于生产目录");
        CheckEq(8, egyptCounts[0], "Egypt land 7");
        CheckEq(10, egyptCounts[1], "Egypt land 8");
        CheckEq(8, egyptCounts[2], "Egypt land 9");

        Console.WriteLine($"MountIslandSplitPolicy pure tests: checks={_checks} passed={_checks - Failures.Count} failed={Failures.Count}");
        foreach (string failure in Failures) Console.WriteLine("FAIL: " + failure);
        Console.WriteLine(Failures.Count == 0 ? "RESULT: PASS" : "RESULT: FAIL");
        return Failures.Count == 0 ? 0 : 1;
    }
}
