using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using KingdomEnhancedMod;
using Sync = KingdomEnhancedMod.CrossWorldMountSync;

namespace CrossWorldMountTests
{
    internal static class Check
    {
        internal static int Count;

        internal static void True(bool condition, string message)
        {
            Count++;
            if (!condition) throw new Exception(message);
        }

        internal static void False(bool condition, string message) => True(!condition, message);

        internal static void Equal<T>(T expected, T actual, string message)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(message + " [expected=" + expected + " actual=" + actual + "]");
        }
    }

    internal static class Program
    {
        private static readonly CrossWorldMountDefinition Pig = CrossWorldMountCatalog.Definitions[0];
        private static readonly CrossWorldMountDefinition Bear =
            new CrossWorldMountDefinition("royalwoodlands.bear", 0, "prefabs/blockprefabs/steed cave_blocks",
                "Steed Cave_Blocks", 23, 35, "Bearcave", "Bearcave", "Prefabs/Steeds/Bear", 9);

        private static CrossWorldMountIslandState State(
            bool landValid = true, bool markerOnIsland = false, bool markerInCampaign = false,
            bool visited = false, bool receipt = false, double playedDays = 0d, int granted = 0, bool readable = true)
            => new CrossWorldMountIslandState(landValid, markerOnIsland, markerInCampaign, visited, receipt, playedDays, granted, receiptInCampaign: false, campaignEvidenceReadable: readable);

        private static void GrantState()
        {
            var idle = new CrossWorldMountGrantState();
            Check.False(idle.Pending, "fresh state must not be pending");
            Check.Equal(CrossWorldMountGrantOutcome.None, idle.Complete(1234UL, out int noneLand), "idle complete");
            Check.Equal(-1, noneLand, "idle complete land");

            // 生成异常：只终止自己，绝不提交。
            var aborted = new CrossWorldMountGrantState();
            aborted.Begin(3);
            aborted.NotePlaced(5555UL);
            aborted.Abort();
            Check.False(aborted.Pending, "abort must clear pending");
            Check.Equal(CrossWorldMountGrantOutcome.None, aborted.Complete(5555UL, out _), "aborted grant must not commit");

            // 已登记但没观察到放置：不提交（不再用同名前缀扫描兜底）。
            var unproven = new CrossWorldMountGrantState();
            unproven.Begin(5);
            Check.Equal(CrossWorldMountGrantOutcome.AbortNoMarker, unproven.Complete(7777UL, out int unprovenLand),
                "unproven placement must not write marker");
            Check.Equal(5, unprovenLand, "unproven land returned");

            // 观察到的放置必须落在本次目标 Level：别的 Level 放了同实例不算证据。
            var otherLevel = new CrossWorldMountGrantState();
            otherLevel.Begin(7);
            otherLevel.NotePlaced(1111UL);
            Check.Equal(CrossWorldMountGrantOutcome.AbortNoMarker, otherLevel.Complete(2222UL, out _),
                "placement observed in another level must not commit");

            var sameLevel = new CrossWorldMountGrantState();
            sameLevel.Begin(7);
            sameLevel.NotePlaced(2222UL);
            Check.Equal(CrossWorldMountGrantOutcome.CommitMarker, sameLevel.Complete(2222UL, out int sameLand),
                "placement in target level must commit");
            Check.Equal(7, sameLand, "target land returned");

            var once = new CrossWorldMountGrantState();
            once.Begin(11);
            once.NotePlaced(9UL);
            once.Complete(9UL, out _);
            Check.Equal(CrossWorldMountGrantOutcome.None, once.Complete(9UL, out _), "grant is single-shot");

            var stray = new CrossWorldMountGrantState();
            stray.NotePlaced(1UL);
            Check.Equal(CrossWorldMountGrantOutcome.None, stray.Complete(1UL, out _), "note before begin ignored");

            var reused = new CrossWorldMountGrantState();
            reused.Begin(1);
            reused.NotePlaced(42UL);
            reused.Begin(2);
            Check.Equal(CrossWorldMountGrantOutcome.AbortNoMarker, reused.Complete(42UL, out int reusedLand),
                "begin resets placement observation");
            Check.Equal(2, reusedLand, "reset land");
        }

        private static void PolicyAndDefinitions()
        {
            // 两种定义走同一条判定/标记管线，没有任何类型专用分支。
            Check.True(CountDefinitionsWithSharedPipeline() >= 2, "catalog must expose at least two usable definitions");
            var types = new HashSet<int>();
            for (int i = 0; i < CrossWorldMountCatalog.Definitions.Length; i++)
                Check.True(types.Add(CrossWorldMountCatalog.Definitions[i].SteedTypeId),
                    "each SteedType registered once: " + CrossWorldMountCatalog.Definitions[i].SteedTypeId);
            Check.Equal(CrossWorldMountDecision.Skip, CrossWorldMountPolicy.Decide(State(landValid: false)),
                "invalid land must skip");
            Check.Equal(CrossWorldMountDecision.GrantAndInject, CrossWorldMountPolicy.Decide(State()),
                "clean untouched island must grant");
            Check.Equal(CrossWorldMountDecision.InjectOnly, CrossWorldMountPolicy.Decide(State(markerOnIsland: true)),
                "island marker must rebuild only");
            Check.Equal(CrossWorldMountDecision.InjectOnly, CrossWorldMountPolicy.Decide(State(receipt: true)),
                "native receipt must rebuild only");
            Check.Equal(CrossWorldMountDecision.Skip, CrossWorldMountPolicy.Decide(State(markerInCampaign: true)),
                "campaign gate");
            Check.Equal(CrossWorldMountDecision.Skip, CrossWorldMountPolicy.Decide(State(visited: true)), "visited gate");
            Check.Equal(CrossWorldMountDecision.Skip, CrossWorldMountPolicy.Decide(State(playedDays: 0.5d)), "played gate");
            Check.Equal(CrossWorldMountDecision.InjectOnly,
                CrossWorldMountPolicy.Decide(State(markerOnIsland: true, markerInCampaign: true, visited: true)),
                "marker outranks other gates");

            // 新授予由扩展岛分组决定，IslandSlot 是保留的历史元数据。
            Check.Equal(CrossWorldMountDecision.Skip, CrossWorldMountPolicy.Decide(State(readable: false)), "unknown evidence must not grant");
            Check.True(CrossWorldMountPolicy.ShouldGrantDefinition(Pig, MountIslandSplitPolicy.PrimaryLand), "definition grants on its slot");
            Check.False(CrossWorldMountPolicy.ShouldGrantDefinition(Pig, MountIslandSplitPolicy.SecondaryLand), "definition must not grant elsewhere");
            Check.False(CrossWorldMountPolicy.ShouldGrantDefinition(Bear, Pig.IslandSlot), "other definition must not leak to that slot");
            Check.False(CrossWorldMountPolicy.ShouldGrantDefinition(Bear, -1), "unknown definition and sentinel land must not grant");
            Check.False(CrossWorldMountPolicy.ShouldGrantDefinition(Pig, 12), "Palace land must not grant mount definitions");
            // 固定分布表：允许多条定义同岛，但槽位必须落在希腊岛索引范围内（2..6，见 REPORT 分布表）。
            var greekDefinitions = Array.FindAll(CrossWorldMountCatalog.Definitions,
                d => CrossWorldMountPolicy.IsDefinitionAvailableInBiome(MountIslandSplitPolicy.GreeceBiomeIndex, d));
            var slots = new HashSet<int>();
            for (int i = 0; i < greekDefinitions.Length; i++)
            {
                int slot = greekDefinitions[i].IslandSlot;
                Check.True(slot >= 2 && slot <= 6, "island slot within Greek range: " + slot);
                slots.Add(slot);
            }
            Check.True(slots.Count >= 3, "definitions spread over several islands");
            for (int order = 0; order < 3; order++)
            {
                // 访问顺序不同（这里只改变遍历顺序）不影响任何一座岛的判定结果。
                for (int i = 0; i < greekDefinitions.Length; i++)
                {
                    CrossWorldMountDefinition d = greekDefinitions[(i + order) % greekDefinitions.Length];
                    Check.True(CrossWorldMountPolicy.ShouldGrantDefinition(d, MountIslandSplitPolicy.GetTargetLand(d.Id)), "slot grant is order independent");
                }
            }
            // 每个已登记定义都必须带完整原生证据字段（地块/设施/prefab/槽位）。
            for (int i = 0; i < CrossWorldMountCatalog.Definitions.Length; i++)
            {
                CrossWorldMountDefinition d = CrossWorldMountCatalog.Definitions[i];
                Check.True(!string.IsNullOrEmpty(d.FacilityName) && !string.IsNullOrEmpty(d.SteedPrefabPath)
                    && d.BlockResourcePath.Length > 0, "definition must carry native evidence: " + d.Id);
            }
            Check.True(CrossWorldMountCatalog.Definitions.Length >= 12, "Norse + other-world batch registered");
            Check.Equal(23, greekDefinitions.Length, "Greek definition count");
            Check.Equal(34, CrossWorldMountCatalog.Definitions.Length, "registered definition count across both profiles");

            // Wolf(13/17)：普通北欧第六岛获取块（group81 min1/max1 → WolfRock_norselands → 112476）；
            // 希腊原生表已有 type13/17 别的变体 → 变体覆盖（不写共享表，已授予 scope 内适配）。
            CrossWorldMountDefinition wolf = FindDefinition(13);
            Check.Equal("prefabs/blockprefabs/norselands/steed wolf_norselands_blocks", wolf.BlockResourcePath, "Wolf block path");
            Check.Equal("Steed Wolf_Norselands_Blocks", wolf.BlockObjectName, "Wolf block object");
            Check.Equal(81, wolf.GroupOne, "Wolf block group one");
            Check.Equal(35, wolf.GroupTwo, "Wolf block group two");
            Check.Equal("WolfRock_norselands", wolf.FacilityName, "Wolf facility");
            Check.Equal("Prefabs/Steeds/Wolf_norselands", wolf.SteedPrefabPath, "Wolf prefab path");
            Check.Equal(6, wolf.IslandSlot, "Wolf island slot");
            Check.True(wolf.VariantOverride, "Wolf uses the variant query override (Greek table holds its type13/17)");
            CheckAlias(wolf, 17, "Prefabs/Steeds/Wolf Norselands P2");

            // Kirin(6)：普通非季节 Sakura 块（BlossomTree 子设施 SteedSpawn95695，4宝石）；
            // 与 Unicorn 同一 type6 物种，希腊表已有 Unicorn 精确键 → 变体覆盖，单一份 type6 状态。
            CrossWorldMountDefinition kirin = FindDefinition(6);
            Check.Equal("prefabs/blockprefabs/steed sakura_blocks", kirin.BlockResourcePath, "Kirin block path");
            Check.Equal("Steed Sakura_Blocks", kirin.BlockObjectName, "Kirin block object");
            Check.Equal(24, kirin.GroupOne, "Kirin block group one");
            Check.Equal(35, kirin.GroupTwo, "Kirin block group two");
            Check.Equal("BlossomTree", kirin.FacilityName, "Kirin facility/receipt name");
            Check.Equal("Prefabs/Steeds/Kirin", kirin.SteedPrefabPath, "Kirin prefab path");
            Check.Equal(4, kirin.IslandSlot, "Kirin island slot");
            Check.True(kirin.VariantOverride, "Kirin uses the variant query override (shares type6 with Unicorn)");
            Check.Equal(0, kirin.Aliases.Length, "Kirin keeps the single native type6, no duplicate variant injected");

            // 变体覆盖只限这两条明确冲突的定义；其余登记继续走原有精确键路径。
            Check.False(FindDefinition(21).VariantOverride, "Gullinbursti stays a normal exact-key registration");
            Check.False(FindDefinition(3).VariantOverride, "Santa reindeer stays a normal exact-key registration");
            Check.False(FindDefinition(7).VariantOverride, "Grave warhorse stays a normal exact-key registration");

            // 契约 2：三条被审查指出不存在的路径必须改成原生 GetPrefabPath 字面量。
            Check.Equal("Prefabs/Steeds/Lizard", FindDefinition(2).SteedPrefabPath, "type2 uses native lizard path");
            Check.Equal("Prefabs/Steeds/Spookyhorse", FindDefinition(4).SteedPrefabPath, "type4 uses native spookyhorse path");
            Check.Equal("Prefabs/Steeds/Warhorse P1", FindDefinition(7).SteedPrefabPath, "type7 uses native warhorse p1 path");
            Check.Equal("Prefabs/Steeds/Reindeer", FindDefinition(3).SteedPrefabPath, "Santa uses native reindeer path");
            Check.Equal("Prefabs/Steeds/Rainbow Pony", FindDefinition(38).SteedPrefabPath, "Birthday uses native rainbow pony path");

            // 契约 4：Santa(3) 是用户 2026-10-02 授权的 Mod 新增 Greek 普通获取点（非“已证原生
            // 无条件活动入口”），整块登记、普通新授予（不猜 12 月/日期）；Birthday(38) 新授予复用
            // 原生 Anniversary id10 活动资格。两者原生谜题/价格链都留在块内。
            Check.Equal("prefabs/blockprefabs/santahouse_blocks", FindDefinition(3).BlockResourcePath, "Santa block path");
            Check.Equal("SantaHouse_Blocks", FindDefinition(3).BlockObjectName, "Santa block object");
            Check.Equal("Santa House", FindDefinition(3).ReceiptObjectName, "Santa receipt object");
            Check.Equal(0, FindDefinition(3).SeasonalChallengeId, "Santa stays a plain new grant (no invented date rule)");
            Check.Equal("prefabs/blockprefabs/seasonal/anniversary/steed birthday_blocks",
                FindDefinition(38).BlockResourcePath, "Birthday block path");
            Check.Equal("Steed Birthday_Blocks", FindDefinition(38).BlockObjectName, "Birthday block object");
            Check.Equal("Steed_BirthdayParty_Abandoned", FindDefinition(38).ReceiptObjectName, "Birthday receipt object");
            Check.Equal(10, FindDefinition(38).SeasonalChallengeId, "Birthday new grants use the Anniversary id10 gate");

            // 活动门 = 单个数据字段 + 共用 predicate：只有 Anniversary 一条非零。
            int seasonalGates = 0;
            for (int i = 0; i < CrossWorldMountCatalog.Definitions.Length; i++)
            {
                CrossWorldMountDefinition gate = CrossWorldMountCatalog.Definitions[i];
                if (gate.SeasonalChallengeId == 0) continue;
                seasonalGates++;
                Check.Equal(38, gate.SteedTypeId, "only the Anniversary definition carries a seasonal gate");
                Check.Equal(10, gate.SeasonalChallengeId, "Anniversary gate uses native challenge id 10");
            }
            Check.Equal(1, seasonalGates, "exactly one seasonal grant gate in the catalog");

            // 契约 3：只给证据支持的定义挂原生池集合；Lizard/Gullinbursti 不需要（希腊/particlePools 已含）。
            Check.Equal("norselands", FindDefinition(22).PoolCollection, "Sleipnir pools live in norselands");
            Check.Equal("norselands", FindDefinition(25).PoolCollection, "Kelpie pools live in norselands");
            Check.Equal("deadlands", FindDefinition(14).PoolCollection, "Beetle pools live in deadlands");
            Check.Equal("deadlands", FindDefinition(15).PoolCollection, "Golem pools live in deadlands");
            Check.Equal(null, FindDefinition(2).PoolCollection, "Lizard pool already exists in greece");
            Check.Equal(null, FindDefinition(21).PoolCollection, "Gullinbursti pool already exists in particlePools");

            // 契约 3：P2/进阶别名（原生保存可记录这些类型，读档查询必须解析）。
            CheckAlias(FindDefinition(7), 19, "Prefabs/Steeds/Warhorse P2");
            CheckAlias(FindDefinition(25), 27, "Prefabs/Steeds/Kelpie P2");
            CheckAlias(FindDefinition(23), 28, "Prefabs/Steeds/Reindeer_norselands P2");
            Check.Equal(0, FindDefinition(21).Aliases.Length, "no alias invented for Gullinbursti");

            // 定义 + 别名的 SteedType 全局唯一（否则查询注册会互相覆盖）。
            var allTypes = new HashSet<int>();
            for (int i = 0; i < CrossWorldMountCatalog.Definitions.Length; i++)
            {
                CrossWorldMountDefinition d = CrossWorldMountCatalog.Definitions[i];
                Check.True(allTypes.Add(d.SteedTypeId), "definition type unique: " + d.SteedTypeId);
                for (int a = 0; a < d.Aliases.Length; a++)
                    Check.True(allTypes.Add(d.Aliases[a].SteedTypeId),
                        "alias type unique: " + d.Aliases[a].SteedTypeId + " (" + d.Id + ")");
                Check.True(d.SteedPrefabPath.StartsWith("Prefabs/Steeds/", StringComparison.Ordinal),
                    "prefab path uses the native literal form: " + d.Id);
            }

            // 去重/幂等（原生数组里已有该值时不重复追加）。
            int[] both = CrossWorldMountPolicy.AppendMarker(
                CrossWorldMountPolicy.AppendMarker(new[] { 1 }, Pig.SteedTypeId), Bear.SteedTypeId);
            Check.Equal(3, both.Length, "two definitions append once each");
            Check.Equal(3, CrossWorldMountPolicy.AppendMarker(both, Pig.SteedTypeId).Length,
                "appending an existing definition is a no-op");
            Check.True(CrossWorldMountCatalog.ArrayContainsAny(new[] { Pig.SteedTypeId }), "catalog detects its own steed");
            Check.False(CrossWorldMountCatalog.ArrayContainsAny(new[] { 9 }), "catalog ignores arrays without registered types");
            Check.True(Pig.ReceiptMatches("Prefabs/Environment/MountAreas/BoarAltar_norselands"),
                "pig receipt matches native persistent path");
            Check.False(Pig.ReceiptMatches("Prefabs/Environment/MountAreas/OtherAltar"), "receipt must not match others");
            Check.True(Bear.ReceiptMatches("Island/Objects/BearCave"), "second definition receipt matches");
        }

        private static void EgyptDefinitions()
        {
            const string scorpion = "Steed_Scorpion_BlockedCaveEntranceComplete_Egypt";
            const string scorpionCompleted = scorpion + "_Completed";
            var rows = new (string Id, int Type, string ObjectStem, int Group, string Facility, string Prefab, int Slot,
                string AltReceipt)[]
            {
                ("camel", 39, "Camel", 163, "Steed_Camel_Egypt", "camel egypt", 2, null),
                ("crocodile", 40, "Crocodile", 164, "Steed_Crocodile_Egypt", "crocodile", 3, null),
                ("largeblackcat", 41, "LargeBlackCat", 165, "Steed_LargeBlackCat_Tree2_Egypt", "largeblackcat egypt", 4, null),
                ("scarab", 42, "Scarab", 166, "Steed_Scarab_Egypt", "scarab_egypt", 5, null),
                ("scorpion", 43, "Scorpion", 167, scorpion, "scorpion_egypt", 6, scorpionCompleted),
                ("chariot", 44, "Chariot", 168, "Steed_Chariot_Egypt", "chariot egypt", 2, null),
                ("skeletonhorse", 45, "SkeletonHorse", 169, "Steed_SkeletonHorse_Egypt", "skeleton horse stamina egypt", 3, null),
            };
            int firstEgyptIndex = Array.FindIndex(CrossWorldMountCatalog.Definitions, d => d.Id == "egypt.camel");
            for (int i = 0; i < firstEgyptIndex; i++)
            {
                CrossWorldMountDefinition legacy = CrossWorldMountCatalog.Definitions[i];
                Check.False(legacy.OptionalAssets, legacy.Id + " retains required assets");
                Check.Equal<string>(null, legacy.AltReceiptObjectName, legacy.Id + " retains its original receipt");
            }

            const string blockPrefix = "prefabs/blockprefabs/egypt/steeds/";
            const string prefabPrefix = "Prefabs/Steeds/Egypt/";
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                CrossWorldMountDefinition definition = CrossWorldMountCatalog.Definitions[firstEgyptIndex + i];
                string id = "egypt." + row.Id;
                Check.Equal(id, definition.Id, "Egypt definition Id");
                Check.Equal(row.Type, definition.SteedTypeId, id + " steed type");
                Check.Equal(blockPrefix + "steed_" + row.Id + "_egypt_blocks", definition.BlockResourcePath, id + " block path");
                Check.Equal("Steed_" + row.ObjectStem + "_Egypt_Blocks", definition.BlockObjectName, id + " block object");
                Check.Equal(row.Group, definition.GroupOne, id + " group one");
                Check.Equal(0, definition.GroupTwo, id + " group two");
                Check.Equal(row.Facility, definition.FacilityName, id + " facility");
                Check.Equal(row.Facility, definition.ReceiptObjectName, id + " receipt");
                Check.Equal<string>(null, definition.ReceiptPrefabPath, id + " receipt uses leaf matching");
                Check.Equal(row.AltReceipt, definition.AltReceiptObjectName, id + " alternative receipt");
                Check.True(definition.SteedPrefabPath.StartsWith(prefabPrefix, StringComparison.Ordinal), id + " Egypt prefab prefix");
                Check.Equal(prefabPrefix + row.Prefab, definition.SteedPrefabPath, id + " prefab");
                Check.Equal(row.Slot, definition.IslandSlot, id + " legacy slot");
                Check.True(definition.OptionalAssets, id + " resources are version-dependent");
                Check.Equal(0, definition.Aliases.Length, id + " has no aliases");
                Check.Equal<string>(null, definition.PoolCollection, id + " has no foreign pool collection");
                Check.False(definition.VariantOverride, id + " uses normal registration");
                Check.Equal(0, definition.SeasonalChallengeId, id + " has no seasonal gate");
            }

            CrossWorldMountDefinition scorpionDefinition = FindDefinition(43);
            foreach (string name in new[] { scorpion, scorpionCompleted })
            {
                string path = " Island/Altars/" + name.ToLowerInvariant() + " (Clone) ";
                Check.True(scorpionDefinition.ReceiptMatches(name), "Scorpion matches receipt " + name);
                Check.True(scorpionDefinition.ReceiptMatches(path), "Scorpion normalizes receipt " + name);
                Check.True(scorpionDefinition.ReceiptRecordMatches(path, null, null), "Scorpion matches prefab path " + name);
                Check.True(scorpionDefinition.ReceiptRecordMatches(null, name, null), "Scorpion matches record name " + name);
                Check.True(scorpionDefinition.ReceiptRecordMatches(null, null, path), "Scorpion matches hierarchy path " + name);
            }
            Check.False(scorpionDefinition.ReceiptMatches(scorpionCompleted + "_Other"), "Scorpion rejects lookalike receipts");
            Check.False(scorpionDefinition.ReceiptRecordMatches("Other", null, scorpion + "_Pending"),
                "Scorpion rejects unrelated record fields");
        }

        private static void EgyptWave2Definitions()
        {
            foreach (var (type, group, land) in new[]
            {
                (0, 23, 8), (1, 52, 8), (5, 26, 8), (29, 94, 9), (30, 93, 9), (31, 97, 9),
                (32, 96, 9), (34, 98, 9), (35, 85, 9), (36, 92, 9), (37, 95, 9)
            })
            {
                var definition = FindDefinition(type);
                Check.Equal(group, definition.GroupOne, definition.Id + " native group one");
                Check.Equal(35, definition.GroupTwo, definition.Id + " native group two");
                Check.Equal(land == 9, definition.OptionalAssets, definition.Id + " asset gate");
                Check.Equal(land == 8, definition.KeepClassicPrefab, definition.Id + " classic prefab routing");
                Check.Equal(land, MountIslandSplitPolicy.GetTargetLand(6, definition.Id), definition.Id + " Egypt land");
                Check.Equal(-1, MountIslandSplitPolicy.GetTargetLand(definition.Id), definition.Id + " no Greek injection");
                Check.Equal(-1, MountIslandSplitPolicy.GetTargetLand(5, definition.Id), definition.Id + " no Greek target");
            }
            CheckAlias(FindDefinition(1), 18, "Prefabs/Steeds/Griffin P2");
            CheckAlias(FindDefinition(5), 20, "Prefabs/Steeds/Stag P2");
            CheckAlias(FindDefinition(32), 33, "Prefabs/Steeds/Greece/Chariot Night Greece");
            foreach (int type in new[] { 30, 31, 35 })
                Check.Equal("greece", FindDefinition(type).PoolCollection, "Greek ability pool source for type " + type);
            Check.True(FindDefinition(35).BlockResourcePath.EndsWith(" trade routes", StringComparison.Ordinal),
                "Donkey block excludes the Greed marketplace");
            var chimera = FindDefinition(37);
            Check.True(chimera.VariantOverride && chimera.ReceiptRecordMatches(
                "Prefabs/Environment/MountAreas/Greece/Steed_Chimera_BlockedCaveEntranceComplete_Greece", null, null),
                "Chimera preserves the Egyptian native lookup and recognizes the upgraded facility receipt");
            Check.True(CrossWorldMountSavePersistencePolicy.IsEgyptGreekMountIsland(6, 9), "Egypt physical land 9 direct price");
            Check.False(CrossWorldMountSavePersistencePolicy.IsEgyptGreekMountIsland(5, 9), "Greek land 9 has native pricing");
            Check.False(CrossWorldMountSavePersistencePolicy.IsEgyptGreekMountIsland(6, 8), "Egypt land 8 has native pricing");
            Check.True(CrossWorldMountSavePersistencePolicy.ShouldSetEgyptGreekMountGemPrice(0), "direct first payment");
            Check.False(CrossWorldMountSavePersistencePolicy.ShouldSetEgyptGreekMountGemPrice(1), "post-loss coins");
            Check.False(CrossWorldMountSavePersistencePolicy.ShouldSetEgyptGreekMountGemPrice(2), "owned mount");
            Check.False(CrossWorldMountSavePersistencePolicy.UseNightChariot(0, 0), "single day purchase before unlock");
            Check.True(CrossWorldMountSavePersistencePolicy.UseNightChariot(0, 1), "restore night rehire");
            Check.True(CrossWorldMountSavePersistencePolicy.UseNightChariot(0, 2), "restore owned night form");
        }

        private static CrossWorldMountDefinition FindDefinition(int steedTypeId)
        {
            for (int i = 0; i < CrossWorldMountCatalog.Definitions.Length; i++)
            {
                if (CrossWorldMountCatalog.Definitions[i].SteedTypeId == steedTypeId)
                    return CrossWorldMountCatalog.Definitions[i];
            }
            throw new Exception("definition not found for type " + steedTypeId);
        }

        private static void CheckAlias(CrossWorldMountDefinition definition, int steedTypeId, string prefabPath)
        {
            for (int i = 0; i < definition.Aliases.Length; i++)
            {
                if (definition.Aliases[i].SteedTypeId != steedTypeId) continue;
                Check.Equal(prefabPath, definition.Aliases[i].PrefabPath, "alias path for " + definition.Id);
                return;
            }
            throw new Exception("alias " + steedTypeId + " missing on " + definition.Id);
        }

        private static int CountDefinitionsWithSharedPipeline()
        {
            // 两个定义都必须能被同一条管线消费（字段齐全、类型可解析），不依赖任何类型专用判断。
            var list = new List<CrossWorldMountDefinition>(CrossWorldMountCatalog.Definitions) { Bear };
            int usable = 0;
            for (int i = 0; i < list.Count; i++)
            {
                CrossWorldMountDefinition d = list[i];
                if (!string.IsNullOrEmpty(d.Id) && d.SteedTypeId >= 0
                    && !string.IsNullOrEmpty(d.BlockResourcePath)
                    && !string.IsNullOrEmpty(d.BlockObjectName)
                    && !string.IsNullOrEmpty(d.ReceiptObjectName)) usable++;
            }
            return usable;
        }

        private static void MapPlanAndLayout()
        {
            var entries = new List<MountMapEntry>();
            Check.True(MountMapPlan.TryBuild(new[] { 21, 0 }, new[] { 3 }, entries, out int extra),
                "two steeds + one hermit build");
            Check.Equal(0, extra, "native slot counts");
            Check.Equal(MountMapEntryKind.Steed, entries[0].Kind, "steeds first");
            Check.Equal(MountMapEntryKind.Hermit, entries[2].Kind, "hermits after steeds");
            Check.False(MountMapPlan.TryBuild(null, null, entries, out _), "null data must not build");

            var two = new List<MountMapEntry>();
            MountMapPlan.TryBuild(new[] { 21, 0 }, Array.Empty<int>(), two, out _);
            Check.False(MountMapPlan.NeedsExtendedList(two, (k, t) => true),
                "icon-complete native-sized list must not duplicate");
            Check.True(MountMapPlan.NeedsExtendedList(two, (k, t) => t != 21), "missing icon must show list");

            // 真实几何（map-layout.json 原值，面板 180×150、列表可用高 146）：
            // Quest Hephaestus 岛图 [0,0]..[196,110] + 原生动态 Steed1 [57,24]..[95,50]
            // → 只有岛图上方 2 行(32px)可用；其余行被岛图挡住。
            var hephaestus = new List<MountMapRect>
            {
                new MountMapRect(0f, 0f, 196f, 110f),
                new MountMapRect(57f, 24f, 95f, 50f),
            };
            Check.Equal(2, MountMapLayoutPlan.PickFreeRows(146f, 0f, 0f, 172f, hephaestus, 4),
                "real Hephaestus geometry leaves exactly two free rows above the art");
            Check.Equal(0, MountMapLayoutPlan.PickFreeRows(146f, 0f, 0f, 172f, hephaestus, 0),
                "maxRows=0 yields no rows");

            // God Athena 岛图较矮 -> 3 行可用；任一被占行不得返回。
            var athena = new List<MountMapRect> { new MountMapRect(14f, 29f, 98f, 91f) };
            Check.Equal(3, MountMapLayoutPlan.PickFreeRows(146f, 0f, 0f, 172f, athena, 4),
                "shorter art leaves three free rows");
            var blockedTop = new List<MountMapRect> { new MountMapRect(0f, 130f, 172f, 146f) };
            Check.Equal(0, MountMapLayoutPlan.PickFreeRows(146f, 0f, 0f, 172f, blockedTop, 4),
                "occupied top row blocks the band");

            // 全部条目可达：任意条目都落在某一页的某一行列内（无截断行、无硬上限）。
            for (int count = 1; count <= 40; count++)
            {
                int rows = count >= 8 ? 4 : 2;          // 与真实可用行带无关的容量遍历
                int columns = MountMapLayoutPlan.ColumnsFor(172f, 80f);
                Check.Equal(2, columns, "wide page uses two columns");
                int pages = MountMapLayoutPlan.PageCount(count, rows, columns);
                Check.True(pages * rows * columns >= count, "all entries reachable for " + count);
                var seen = new HashSet<int>();
                for (int page = 0; page < pages; page++)
                {
                    for (int slot = 0; slot < rows * columns; slot++)
                    {
                        int index = page * rows * columns + slot;
                        if (index < count) seen.Add(index);
                    }
                }
                Check.Equal(count, seen.Count, "every entry appears exactly once for " + count);
            }
            Check.Equal(0, MountMapLayoutPlan.PageCount(0, 4, 2), "empty list has no pages");
            Check.Equal(1, MountMapLayoutPlan.ColumnsFor(79f, 80f), "narrow page uses one column");
            Check.Equal(0, MountMapLayoutPlan.ColumnOf(5, 0), "zero columns is safe");
            Check.Equal(1, MountMapLayoutPlan.RowOf(3, 2), "row-major index");
        }

        private static void UnvisitedPreview()
        {
            bool ShouldPreview(bool overview = false, bool current = true, bool enabled = true,
                bool extension = true, bool visited = false, bool currentLand = false, double played = 0d,
                int spawns = 0, bool read = true, bool missingSlot = false)
                => MountIslandUnvisitedPreviewPolicy.ShouldPreviewUnvisitedDetail(overview, current, enabled,
                    extension, visited, currentLand, played, spawns, read, missingSlot);

            Check.True(ShouldPreview(), "empty unvisited detail is eligible");
            foreach (string status in new[] { "LandOutOfRange", "NullEntry" })
                Check.True(ShouldPreview(read: false, missingSlot: true), status + " can preview");
            foreach (string status in new[] { "NullReign", "NullLandData", "ReadFault" })
                Check.False(ShouldPreview(read: false), status + " fails closed");
            Check.False(ShouldPreview(overview: true), "overview stays clear of previews");
            Check.False(ShouldPreview(current: false), "previous reign cannot preview");
            Check.False(ShouldPreview(enabled: false), "disabled feature cannot preview");
            Check.False(ShouldPreview(extension: false), "native land cannot preview");
            Check.False(ShouldPreview(visited: true, read: false, missingSlot: true), "visited missing slot cannot preview");
            Check.False(ShouldPreview(currentLand: true), "current land cannot preview");
            Check.False(ShouldPreview(spawns: 1), "saved steeds take priority");
            foreach (double days in new[] { 1d, -1d, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
                Check.False(ShouldPreview(played: days), "played or Invalid days: " + days);

            MountIslandPreviewCandidate Candidate(CrossWorldMountDefinition def, bool marker = false,
                bool receipt = false, bool seasonal = true, bool assets = true) => new(def, marker, receipt, seasonal, assets);

            var candidates = Array.ConvertAll(CrossWorldMountCatalog.Definitions, def => Candidate(def));
            var output = new int[candidates.Length];
            void Expect(int biome, int land, IReadOnlyList<MountIslandPreviewCandidate> input, params int[] expected)
            {
                int count = MountIslandUnvisitedPreviewPolicy.CollectPreviewSteedTypes(biome, land, input, output);
                Check.Equal(string.Join(",", expected), string.Join(",", output.AsSpan(0, count).ToArray()),
                    $"preview order and membership biome={biome} land={land}");
            }

            Expect(6, 7, candidates, 21, 22, 23, 24, 25, 26, 13, 6);
            Expect(6, 8, candidates, 14, 15, 16, 2, 4, 3, 38, 0, 1, 5);
            Expect(6, 9, candidates, 29, 30, 31, 32, 34, 35, 36, 37);
            Expect(5, 11, candidates, 21, 22, 23, 24, 25, 26, 13, 6);
            Expect(5, 13, candidates, 14, 15, 16, 2, 4, 7, 3, 38);
            Expect(5, 14, candidates, 39, 40, 41, 42, 43, 44, 45);

            var filtered = Array.ConvertAll(CrossWorldMountCatalog.Definitions, def => Candidate(def,
                marker: def.Id == "woodlands.beetle", receipt: def.Id == "woodlands.golem",
                seasonal: def.Id != "anniversary.rainbowpony", assets: def.Id != "greece.chimera"));
            Expect(6, 8, filtered, 16, 2, 4, 3, 0, 1, 5);
            Expect(5, 13, filtered, 16, 2, 4, 7, 3);
            Expect(6, 9, filtered, 29, 30, 31, 32, 34, 35, 36);

            var duplicates = new[] { Candidate(FindDefinition(32)), Candidate(FindDefinition(32)), Candidate(FindDefinition(34)) };
            Expect(6, 9, duplicates, 32, 34);
            var bounded = new[] { -1, -1 };
            Check.Equal(1, MountIslandUnvisitedPreviewPolicy.CollectPreviewSteedTypes(6, 9, duplicates, bounded.AsSpan(0, 1)),
                "preview stops at buffer capacity");
            Check.Equal(32, bounded[0], "bounded preview retains the first canonical ID");
            Check.Equal(-1, bounded[1], "preview respects the output span");
        }

        private static void CrossWorldMountSyncTests()
        {
            const int player = Sync.PlayerOne;
            const int hostGeneration = 2, clientGeneration = 3;
            const int greece = MountIslandSplitPolicy.GreeceBiomeIndex, egypt = MountIslandSplitPolicy.EgyptBiomeIndex;
            const string kirin = "bamboo.kirin", wolf = "norselands.wolf", chimera = "greece.chimera";

            string[] expectedVariants = { wolf, kirin, "classic.bear", "classic.griffin", "classic.stag", chimera };
            int bit = 0;
            uint allGranted = 0;
            foreach (CrossWorldMountDefinition definition in CrossWorldMountCatalog.Definitions)
            {
                if (!definition.VariantOverride)
                {
                    Check.Equal(-1, Sync.GetVariantBitIndex(definition.Id), "non-variant has no bit");
                    Check.False(Sync.IsVariantGranted(uint.MaxValue, definition.Id), "non-variant cannot be granted");
                    continue;
                }
                Check.True(bit < expectedVariants.Length && bit < 32, "variant count fits the mask");
                Check.Equal(expectedVariants[bit], definition.Id, "variant order follows the catalog");
                Check.Equal(bit, Sync.GetVariantBitIndex(definition.Id), "unique sequential variant bit");
                Sync.SetVariantGranted(ref allGranted, definition.Id);
                Check.True(Sync.IsVariantGranted(allGranted, definition.Id), "variant bit round trip");
                bit++;
            }
            Check.Equal(expectedVariants.Length, bit, "six variants");
            Check.Equal(63u, allGranted, "six bits set");
            uint mask = 0;
            Sync.SetVariantGranted(ref mask, "unknown");
            Sync.SetVariantGranted(ref mask, "norselands.kelpie");
            Check.Equal(0u, mask, "invalid IDs cannot change the mask");
            foreach (string id in new[] { "unknown", null })
            {
                Check.Equal(-1, Sync.GetVariantBitIndex(id), "unknown ID has no bit");
                Check.False(Sync.IsVariantGranted(uint.MaxValue, id), "unknown ID cannot be granted");
            }
            Check.True(Sync.ShouldReconcileClientVariant(true, true, false), "active grant corrects a mismatched variant");
            Check.False(Sync.ShouldReconcileClientVariant(true, true, true), "matching variant is kept");
            Check.False(Sync.ShouldReconcileClientVariant(true, false, false), "ungranted variant is kept");
            Check.False(Sync.ShouldReconcileClientVariant(false, true, false), "inactive scope keeps the current steed");

            static short TypeToCode(int typeId) => typeId switch
            {
                6 => 914,
                8 => 923,
                13 => 940,
                17 => 961,
                _ => -1,
            };
            foreach (var (typeId, definitionId) in new[] { (6, kirin), (13, wolf), (17, wolf) })
            {
                uint grant = 0;
                Sync.SetVariantGranted(ref grant, definitionId);
                Check.True(Sync.TryResolveReconcileTypeId(8, TypeToCode(typeId), egypt, true, grant,
                    TypeToCode, out int egyptTarget), "Egypt recovers fallback type " + typeId);
                Check.Equal(typeId, egyptTarget, "Egypt recovers the exact type or alias");
                Check.True(Sync.TryResolveReconcileTypeId(typeId, -1, greece, true, grant,
                    null, out int greeceTarget), "Greece matches current type " + typeId);
                Check.Equal(typeId, greeceTarget, "Greece keeps the exact type or alias");
            }
            Check.False(Sync.TryResolveReconcileTypeId(8, TypeToCode(8), egypt, true, allGranted,
                TypeToCode, out int defaultTarget), "Egypt keeps the genuine default horse");
            Check.Equal(-1, defaultTarget, "no target for the genuine default horse");
            Check.False(Sync.TryResolveReconcileTypeId(8, 914, egypt, true, 0u, TypeToCode, out _),
                "Egypt cannot recover an ungranted variant");
            Check.False(Sync.TryResolveReconcileTypeId(8, 914, egypt, false, allGranted, TypeToCode, out _),
                "Egypt cannot recover a variant outside the active scope");
            Check.False(Sync.TryResolveReconcileTypeId(8, -1, egypt, true, allGranted, TypeToCode, out _),
                "Egypt cannot recover a fallback without a header ID");

            var packets = new Queue<(byte Kind, byte[] Payload)>();
            bool acceptSend = true;
            bool Record(byte kind, ReadOnlySpan<byte> payload)
            {
                packets.Enqueue((kind, payload.ToArray()));
                return acceptSend;
            }
            byte[] Take(byte kind, int length)
            {
                Check.Equal(1, packets.Count, "exactly one packet emitted");
                var packet = packets.Dequeue();
                Check.Equal(kind, packet.Kind, "packet kind");
                Check.Equal(length, packet.Payload.Length, "wire length");
                Check.Equal(Sync.ProtocolVersion, packet.Payload[0], "wire version");
                return packet.Payload;
            }
            void Quiet(string context) => Check.Equal(0, packets.Count, context);
            static uint Nonce(byte[] packet) => BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(1));
            static uint Revision(byte[] packet) => BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(5));
            static byte[] Changed(byte[] packet, int offset, byte value)
            {
                byte[] copy = (byte[])packet.Clone();
                copy[offset] = value;
                return copy;
            }

            foreach (int biome in new[] { greece, egypt })
            {
                string granted = biome == greece ? kirin : chimera;
                int otherBiome = biome == greece ? egypt : greece;
                uint grantedMask = 0;
                Sync.SetVariantGranted(ref grantedMask, granted);
                var host = new Sync.Engine();
                var client = new Sync.Engine();

                host.HostTick(0f, true, hostGeneration, true, biome, grantedMask, Record);
                Quiet("host waits for a request on its new binding");
                client.ClientTick(0f, true, clientGeneration, Record);
                byte[] request = Take(Sync.KindRequest, 5);
                Check.False(client.ClientIsActiveForBiome(biome), "client starts without a snapshot");
                Check.Equal(0u, client.ClientGrantedMask, "client exposes no grants before the snapshot");
                Check.False(client.ClientHasGrantedVariant(biome, granted), "early lookup falls back to the native prefab");
                Check.False(client.ClientNeedsReconcile, "fallback does not schedule reconciliation before authorization");

                host.Receive(0, hostGeneration, Sync.KindRequest, request);
                host.Receive(player, hostGeneration + 1, Sync.KindRequest, request);
                host.Receive(player, hostGeneration, Sync.KindRequest, Changed(request, 0, 2));
                host.Receive(player, hostGeneration, Sync.KindRequest, Changed(request, 1, 0));
                host.Receive(player, hostGeneration, Sync.KindRequest, request.AsSpan(0, 4));
                host.Receive(player, hostGeneration, Sync.KindRequest, new byte[] { 1, 1, 0, 0, 0, 0 });
                host.HostTick(0.1f, true, hostGeneration, true, biome, grantedMask, Record);
                Quiet("host rejects invalid requests");

                client.Receive(player, clientGeneration, Sync.KindRequest, Changed(request, 1, 9));
                host.Receive(player, hostGeneration, Sync.KindRequest, request);
                Quiet("Receive does not answer a request");
                host.HostTick(0.25f, true, hostGeneration, true, biome, grantedMask, Record);
                byte[] snapshot = Take(Sync.KindSnapshot, 15);
                Check.Equal(Nonce(request), Nonce(snapshot), "snapshot echoes the request nonce");
                Check.Equal(1u, Revision(snapshot), "initial host revision");
                Check.Equal((byte)biome, snapshot[9], "snapshot biome");
                Check.Equal(Sync.FlagActive, snapshot[10], "snapshot active flag");
                Check.Equal(grantedMask, BinaryPrimitives.ReadUInt32LittleEndian(snapshot.AsSpan(11)), "snapshot grant mask");

                client.Receive(0, clientGeneration, Sync.KindSnapshot, snapshot);
                client.Receive(player, hostGeneration, Sync.KindSnapshot, snapshot);
                client.Receive(player, clientGeneration, 255, snapshot);
                client.Receive(player, clientGeneration, Sync.KindSnapshot, snapshot.AsSpan(0, 14));
                foreach (var bad in new (int Offset, byte Value)[] { (0, 2), (1, 0), (1, 9), (5, 0), (9, 255), (10, 3) })
                    client.Receive(player, clientGeneration, Sync.KindSnapshot, Changed(snapshot, bad.Offset, bad.Value));
                client.ClientTick(0.25f, true, clientGeneration, Record);
                Quiet("invalid snapshots produce no ACK");
                Check.False(client.ClientIsActiveForBiome(biome), "invalid snapshots do not authorize a biome");
                Check.False(client.ClientNeedsReconcile, "invalid snapshots do not schedule reconciliation");

                // Drop the first snapshot. The host retransmits at 2s even while unchanged.
                client.ClientTick(2f, true, clientGeneration, Record);
                Check.Equal(Nonce(request), Nonce(Take(Sync.KindRequest, 5)), "unanswered request retries with the same nonce");
                host.HostTick(2.24f, true, hostGeneration, true, biome, grantedMask, Record);
                Quiet("snapshot retry waits two seconds");
                host.HostTick(2.25f, true, hostGeneration, true, biome, grantedMask, Record);
                byte[] retry = Take(Sync.KindSnapshot, 15);
                Check.True(snapshot.AsSpan().SequenceEqual(retry), "lost snapshot is retransmitted unchanged");
                client.Receive(player, clientGeneration, Sync.KindSnapshot, retry);
                Quiet("Receive does not send an ACK");
                Check.True(client.ClientHasGrantedVariant(biome, granted), "valid snapshot grants current biome variant");
                Check.Equal(grantedMask, client.ClientGrantedMask, "client exposes the active snapshot grants");
                Check.True(client.ClientNeedsReconcile, "first active snapshot schedules correction after native fallback");
                client.ClearClientReconcile();
                Check.False(client.ClientNeedsReconcile, "completed correction clears the pending flag");
                Check.False(client.ClientIsActiveForBiome(otherBiome), "biome mismatch fails closed");
                Check.False(client.ClientHasGrantedVariant(otherBiome, granted), "grant is scoped to the snapshot biome");
                Check.False(client.ClientHasGrantedVariant(biome, wolf), "missing bit remains denied");

                client.ClientTick(2.25f, true, clientGeneration, Record);
                byte[] ack = Take(Sync.KindAck, 9);
                Check.Equal(Nonce(request), Nonce(ack), "ACK echoes nonce");
                Check.Equal(Revision(retry), Revision(ack), "ACK echoes revision");

                // The true ACK is lost. Ineligible ACKs must not suppress the next retry.
                host.Receive(player, hostGeneration, Sync.KindSnapshot, Changed(snapshot, 5, 9));
                host.Receive(player, hostGeneration, Sync.KindAck, Changed(ack, 1, 9));
                host.Receive(player, hostGeneration, Sync.KindAck, Changed(ack, 5, 2));
                host.Receive(player, hostGeneration, Sync.KindAck, ack.AsSpan(0, 8));
                client.Receive(player, clientGeneration, Sync.KindAck, ack);
                client.ClientTick(2.5f, true, clientGeneration, Record);
                Quiet("wrong-role ACK leaves the client idle");
                Check.False(client.ClientNeedsReconcile, "ACK does not schedule another correction");
                client.ClientTick(4f, true, clientGeneration, Record);
                Check.Equal(Nonce(request), Nonce(Take(Sync.KindRequest, 5)), "keepalive reuses the binding nonce");
                host.HostTick(4.24f, true, hostGeneration, true, biome, grantedMask, Record);
                Quiet("lost ACK does not bypass the retry interval");
                host.HostTick(4.25f, true, hostGeneration, true, biome, grantedMask, Record);
                retry = Take(Sync.KindSnapshot, 15);
                Check.True(snapshot.AsSpan().SequenceEqual(retry), "lost ACK triggers the same snapshot");
                client.Receive(player, clientGeneration, Sync.KindSnapshot, retry);
                Check.False(client.ClientNeedsReconcile, "retransmitted snapshot does not schedule another correction");
                client.Receive(player, clientGeneration, Sync.KindSnapshot, Changed(retry, 10, 0));
                Check.True(client.ClientHasGrantedVariant(biome, granted), "duplicate revision does not replace contents");
                Check.False(client.ClientNeedsReconcile, "duplicate revision does not schedule another correction");
                client.ClientTick(4.25f, true, clientGeneration, Record);
                ack = Take(Sync.KindAck, 9);
                host.Receive(player, hostGeneration, Sync.KindAck, ack);
                Quiet("Receive does not send after ACK");
                host.HostTick(6.25f, true, hostGeneration, true, biome, grantedMask, Record);
                Quiet("ACK stops retransmission");

                uint updatedMask = 0;
                Sync.SetVariantGranted(ref updatedMask, wolf);
                host.HostTick(6.5f, true, hostGeneration, true, biome, updatedMask, Record);
                byte[] update = Take(Sync.KindSnapshot, 15);
                Check.Equal(2u, Revision(update), "grant mask change advances revision and pushes immediately");
                client.Receive(player, clientGeneration, Sync.KindSnapshot, update);
                Check.False(client.ClientHasGrantedVariant(biome, granted), "new snapshot replaces earlier mask");
                Check.True(client.ClientHasGrantedVariant(biome, wolf), "newly granted bit is visible");
                Check.True(client.ClientNeedsReconcile, "changed grant mask schedules another correction");
                client.ClearClientReconcile();
                client.ClientTick(6.5f, true, clientGeneration, Record);
                host.Receive(player, hostGeneration, Sync.KindAck, Take(Sync.KindAck, 9));
                client.Receive(player, clientGeneration, Sync.KindSnapshot, snapshot);
                client.ClientTick(6.75f, true, clientGeneration, Record);
                Quiet("older revision leaves no ACK pending");
                Check.True(client.ClientHasGrantedVariant(biome, wolf), "older revision cannot roll back state");

                host.HostTick(7f, true, hostGeneration, false, biome, allGranted, Record);
                byte[] inactive = Take(Sync.KindSnapshot, 15);
                Check.Equal(byte.MaxValue, inactive[9], "inactive snapshot uses the biome sentinel");
                Check.Equal((byte)0, inactive[10], "inactive clears flags");
                Check.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(inactive.AsSpan(11)), "inactive clears wire mask");
                client.Receive(player, clientGeneration, Sync.KindSnapshot, inactive);
                Check.False(client.ClientIsActiveForBiome(biome), "inactive snapshot clears authorization");
                Check.Equal(0u, client.ClientGrantedMask, "inactive snapshot exposes no grants");
                Check.False(client.ClientHasGrantedVariant(biome, wolf), "inactive snapshot clears grant");
                Check.False(client.ClientNeedsReconcile, "inactive snapshot does not schedule correction");
                client.ClientTick(7f, true, clientGeneration, Record);
                host.Receive(player, hostGeneration, Sync.KindAck, Take(Sync.KindAck, 9));
                host.HostTick(7.25f, true, hostGeneration, true, 255, allGranted, Record);
                Quiet("invalid host biome stays inactive");
            }

            var reconnectingHost = new Sync.Engine();
            var reconnectingClient = new Sync.Engine(uint.MaxValue);
            acceptSend = false;
            reconnectingClient.ClientTick(10f, true, clientGeneration, Record);
            byte[] originalRequest = Take(Sync.KindRequest, 5);
            Check.Equal(uint.MaxValue, Nonce(originalRequest), "nonce starts at the supplied seed");
            reconnectingClient.ClientTick(10.49f, true, clientGeneration, Record);
            Quiet("failed request waits half a second");
            acceptSend = true;
            reconnectingClient.ClientTick(10.5f, true, clientGeneration, Record);
            Check.True(originalRequest.AsSpan().SequenceEqual(Take(Sync.KindRequest, 5)), "failed request retries after backoff");
            reconnectingClient.ClientTick(12.49f, true, clientGeneration, Record);
            Quiet("lost request waits two seconds");
            reconnectingClient.ClientTick(12.5f, true, clientGeneration, Record);
            byte[] recoveredRequest = Take(Sync.KindRequest, 5);
            reconnectingHost.HostTick(12.5f, true, hostGeneration, true, egypt, allGranted, Record);
            reconnectingHost.Receive(player, hostGeneration, Sync.KindRequest, recoveredRequest);

            acceptSend = false;
            reconnectingHost.HostTick(12.5f, true, hostGeneration, true, egypt, allGranted, Record);
            byte[] originalSnapshot = Take(Sync.KindSnapshot, 15);
            reconnectingHost.HostTick(12.99f, true, hostGeneration, true, egypt, allGranted, Record);
            Quiet("failed snapshot waits half a second");
            acceptSend = true;
            reconnectingHost.HostTick(13f, true, hostGeneration, true, egypt, allGranted, Record);
            Check.True(originalSnapshot.AsSpan().SequenceEqual(Take(Sync.KindSnapshot, 15)), "failed snapshot retries after backoff");
            reconnectingHost.HostTick(0f, true, hostGeneration, true, egypt, allGranted, Record);
            reconnectingClient.Receive(player, clientGeneration, Sync.KindSnapshot, Take(Sync.KindSnapshot, 15));
            Check.True(reconnectingClient.ClientIsActiveForBiome(egypt), "host retries after clock rewind");

            acceptSend = false;
            reconnectingClient.ClientTick(13f, true, clientGeneration, Record);
            byte[] failedAck = Take(Sync.KindAck, 9);
            acceptSend = true;
            reconnectingClient.ClientTick(13.1f, true, clientGeneration, Record);
            Check.True(failedAck.AsSpan().SequenceEqual(Take(Sync.KindAck, 9)), "failed ACK remains pending until sent");
            reconnectingClient.OnBindingInvalidated(0, clientGeneration);
            reconnectingClient.OnBindingInvalidated(player, hostGeneration);
            Check.True(reconnectingClient.ClientIsActiveForBiome(egypt), "unrelated invalidation keeps snapshot");
            reconnectingClient.OnBindingInvalidated(player, clientGeneration);
            Check.False(reconnectingClient.ClientIsActiveForBiome(egypt), "binding invalidation clears snapshot");
            Check.False(reconnectingClient.ClientNeedsReconcile, "binding invalidation clears pending correction");
            reconnectingHost.Reset();
            reconnectingHost.HostTick(0f, true, hostGeneration, true, egypt, allGranted, Record);
            Quiet("reset host waits for the new request");
            reconnectingClient.ClientTick(5f, true, clientGeneration, Record);
            byte[] newRequest = Take(Sync.KindRequest, 5);
            Check.Equal(1u, Nonce(newRequest), "nonce wrap skips zero");
            reconnectingClient.Receive(player, clientGeneration, Sync.KindSnapshot, originalSnapshot);
            Check.False(reconnectingClient.ClientIsActiveForBiome(egypt), "stale snapshot with the old nonce is rejected");
            reconnectingClient.ClientTick(0f, true, clientGeneration, Record);
            Check.True(newRequest.AsSpan().SequenceEqual(Take(Sync.KindRequest, 5)), "client retries after clock rewind");
            reconnectingHost.Receive(player, hostGeneration, Sync.KindRequest, newRequest);
            reconnectingHost.HostTick(0f, true, hostGeneration, true, egypt, allGranted, Record);
            byte[] newSnapshot = Take(Sync.KindSnapshot, 15);
            Check.True(Revision(newSnapshot) > Revision(originalSnapshot), "new host binding advances revision");
            reconnectingClient.Receive(player, clientGeneration, Sync.KindSnapshot, newSnapshot);
            Check.True(reconnectingClient.ClientIsActiveForBiome(egypt), "reconnect restores current snapshot");
            reconnectingClient.ClearClientReconcile();
            reconnectingClient.ClientTick(0f, true, clientGeneration, Record);
            reconnectingHost.Receive(player, hostGeneration, Sync.KindAck, Take(Sync.KindAck, 9));

            // Rebuild only the host binding after the client has established its keepalive cadence.
            reconnectingClient.ClientTick(2f, true, clientGeneration, Record);
            Check.Equal(Nonce(newRequest), Nonce(Take(Sync.KindRequest, 5)), "first keepalive uses the current nonce");
            uint rebuiltMask = 0;
            Sync.SetVariantGranted(ref rebuiltMask, chimera);
            reconnectingHost.HostTick(3f, true, hostGeneration + 1, true, egypt, rebuiltMask, Record);
            Quiet("rebuilt host waits for a request while the client keeps its snapshot");
            reconnectingClient.ClientTick(6.99f, true, clientGeneration, Record);
            Quiet("another keepalive waits five seconds");
            Check.True(reconnectingClient.ClientHasGrantedVariant(egypt, wolf), "client retains its old grant during host rebuild");
            reconnectingClient.ClientTick(7f, true, clientGeneration, Record);
            byte[] keepalive = Take(Sync.KindRequest, 5);
            Check.Equal(Nonce(newRequest), Nonce(keepalive), "host-only rebuild does not rotate the client nonce");
            reconnectingHost.Receive(player, hostGeneration + 1, Sync.KindRequest, keepalive);
            reconnectingHost.HostTick(7f, true, hostGeneration + 1, true, egypt, rebuiltMask, Record);
            byte[] rebuiltSnapshot = Take(Sync.KindSnapshot, 15);
            Check.True(Revision(rebuiltSnapshot) > Revision(newSnapshot), "rebuilt host sends a higher revision");
            reconnectingClient.Receive(player, clientGeneration, Sync.KindSnapshot, rebuiltSnapshot);
            Check.True(reconnectingClient.ClientHasGrantedVariant(egypt, chimera), "keepalive restores host authorization");
            Check.False(reconnectingClient.ClientHasGrantedVariant(egypt, wolf), "rebuilt host snapshot replaces the stale mask");
            Check.True(reconnectingClient.ClientNeedsReconcile, "new mask from the rebuilt host schedules correction");

            reconnectingClient.HostTick(8f, true, clientGeneration, true, greece, allGranted, Record);
            reconnectingClient.Receive(player, clientGeneration, Sync.KindSnapshot, rebuiltSnapshot);
            Check.False(reconnectingClient.ClientIsActiveForBiome(egypt), "role switch clears prior client state");
            Quiet("former client does not reuse its nonce as host");
            reconnectingClient.ClientTick(8f, true, clientGeneration + 1, Record);
            Check.Equal(2u, Nonce(Take(Sync.KindRequest, 5)), "role switch allocates a fresh client nonce");
            reconnectingClient.ClientTick(8f, false, clientGeneration + 1, Record);
            reconnectingClient.ClientTick(8f, true, clientGeneration + 1, Record);
            Check.Equal(3u, Nonce(Take(Sync.KindRequest, 5)), "offline transition clears binding and preserves nonce progression");
        }

        private static int Main()
        {
            try
            {
                GrantState();
                PolicyAndDefinitions();
                EgyptDefinitions();
                EgyptWave2Definitions();
                CrossWorldMountSyncTests();
                UnvisitedPreview();
                MapPlanAndLayout();
                Console.WriteLine("PASS cross-world-mounts checks=" + Check.Count);
                return 0;
            }
            catch (Exception e)
            {
                Console.WriteLine("FAIL " + e.Message);
                return 1;
            }
        }
    }
}
