# `il2cpp/` 全仓模块索引（Module Index）

> 本文档面向所有新启动的专项 AGY Operator，用一页纸鸟瞰 `il2cpp/`（383 个 `.cs`）的子系统入口、对应测试与共享枢纽文件。游戏原生机制见 [game-logic-map/](game-logic-map/README.md)，本地 2.5.1 / 2.4.0 游戏原生类纯文本镜像路径见 [specialist-operator-guide.md](specialist-operator-guide.md#3-本机工具链与-5-路-release-构建速查)。

## 共享枢纽文件（并行修改前必须向总控报备）

| 文件 | 职责 | 注意事项 |
|---|---|---|
| `KingdomEnhancedPlugin.cs` / `ModConfig.cs` / `WorldConfigProfiles.cs` | BepInEx 入口、配置项与按世界分档 | 新增配置须同步考虑世界档隔离与 Android 兼容 |
| `ModPanel.cs` / `ModPanelControls.cs` / `ModPanelStyles.cs` / `ModPanelLayout.cs` / `PatchUI_PanelFocus.cs` | F5/Ctrl+F10 面板驱动、每帧 `Update` 调度中心与暂停焦点 | `ModPanel.Update` 处于热路径；无需求禁动 UI 样式与面板控件 |
| `GreekScaleScope.cs` / `FrameWorldContext.cs` / `EntityUpdateDispatch.cs` / `WorldEntityRegistry.cs` | 零装箱 `Il2CppFastRead` 原语、单帧世界快照与热更新合并分发 | Wave B2–B5 性能基线核心；修改须保持零 Boehm 装箱回归 |
| `PatchDiag_FrameWatch.cs` | 帧耗与 Boehm/CLR GC 统计探针 | **红线：禁止修改统计口径** |
| `PatchRoles_Holder.cs` / `PatchRoles_Castle.cs` / `PatchPoolFix.cs` / `ShopCleanupQueue.cs` | 跨 biome 角色/商店注册、`PoolManager.InitPools` 重注册与商店异步销毁 | 跨 biome 对象必审计完整对象池依赖链（`patch-patterns.md` 坑 18） |

## 子系统地图

| 子系统 | 核心源码（`il2cpp/`） | 主要回归测试（`tests/`） |
|---|---|---|
| **经济、银行家与共享金库** | `PatchEconomy_Banker.cs`、`SharedBankState.cs`、`SharedBankNative.cs`、`MainBankerFixedDomain.cs`、`GreekBankScope.cs`、`PatchEconomy_CurrencyBag.cs`、`CurrencyBagViewport.cs`、`PatchEconomy_Shops.cs`、`PatchEconomy_GemChestBonus.cs`、`PatchEconomy_MerchantSpeed.cs` | `tests/banker-fixed-foundations/`、`tests/greek-bank-scope/`、`tests/shared-bank-*`、`tests/currency-bag-viewport/`、`tests/gem-chest-bonus/`、`tests/merchant-speed/` |
| **银行助手、收税与自动补货** | `PatchEconomy_BankAssistants.cs`、`BankAssistant*`、`PatchEconomy_TaxCollection.cs`、`TaxCollectionRules.cs`、`PatchEconomy_AutoRestock.cs`、`AutoRestockCounts.cs`、`FireTowerRestockCapacity.cs`、`SiegeAmmoCounts.cs` | `tests/bank-assistant-atlas/`、`tests/bank-assistant-teleport-visuals/`、`tests/tax-collection/`、`tests/auto-restock/`、`tests/auto-restock-counts/`、`tests/siege-ammo/`、`tests/fire-tower-restock-capacity/` |
| **金币哥布林（CoinCourier）** | `CoinCourier*.cs`（Runtime / Shop / Visuals / Persistence / BankScope / Purse / CoinFlight / TeleportFx / Targeting） | `tests/coin-courier-runtime/`、`tests/coin-courier-shop/`、`tests/coin-courier-economy/`、`tests/coin-courier-persistence/`、`tests/coin-courier-visuals/` |
| **农场邮箱与邮递鸟（鸽子/信天翁）** | `FarmMailboxRuntime.cs`、`FarmMailboxPolicy.cs`、`FarmMailboxVisuals.cs`（`#if !ANDROID`） | `tests/farm-mailbox/` |
| **农舍猫与宠物防抓** | `PatchWorld_FarmCats.cs`、`FarmCatMovement.cs`、`PatchRoles_PetGuard.cs`、`PatchRoles_DogRecall.cs`、`PatchRoles_Hermit.cs`、`PatchRoles_AndroidPetProtection.cs` | `tests/farm-cats/`、`tests/farm-cat-movement/`、`tests/pet-guard/`、`tests/HermitPickupPolicyRegression/` |
| **举旗与编队系统** | `PatchWorld_FleetBoatFormation.cs`、`FleetGreekSquads.cs`、`Patch_MusketeerFormation.cs`、`Patch_CrossbowFormation.cs`、`Patch_HeavyShieldBanner.cs`、`Patch_HeavyShieldBannerPolicy.cs`、`PatchRoles_SamuraiNightFormation.cs`、`SquadFollowGuard.cs`、`SquadRosterSnapshot.cs` | `tests/musketeer-formation/`、`tests/crossbow-banner-formation/`、`tests/fleet-greek-squads/`、`tests/heavy-shield-banner-*`、`tests/samurai-night-formation/`、`tests/expedition-follow/` |
| **骑士身份、风格与技能** | `PatchRoles_Knight.cs`、`PatchRoles_KnightStyle.cs`、`KnightIdentity*.cs`、`KnightStylePanel.cs`、`PatchRoles_NorseSquad.cs`、`PatchRoles_DeadlandsPowers.cs`、`PatchRoles_MedievalNorsePowers.cs`、`PatchRoles_KnightRecruitRange.cs` | `tests/knight-identity-*`、`tests/knight-load-seed/`、`tests/knight-powers/`、`tests/knight-style-panel/`、`tests/deadlands-follower-capture/` |
| **英雄弓箭手（HeroArcher）** | `HeroArcher*.cs`、`HeroRecruitment*.cs`、`HeroShop.cs`、`HeroShopBannerVisuals.cs`、`HeroBoardingPolicy.cs`、`HeroNativeRights.cs`、`HeroVisualPriority.cs` | `tests/hero-archer/`、`tests/hero-shop/`、`tests/hero-recruitment/`、`tests/hero-guard-facing/`、`tests/hero-movement/`、`tests/hero-arrow-pierce/` |
| **火枪手（Musketeer）** | `Musketeer*.cs`、`Patch_Musketeer*.cs`、`CustomShopStocks.cs`、`Patch_CustomShopStockTransit.cs` | `tests/musketeer-shop/`、`tests/musketeer-shop-perf/`、`tests/musketeer-runtime/`、`tests/musketeer-identity/`、`tests/musketeer-defense/`、`tests/musketeer-native-save-*` |
| **重盾兵（HeavyShield）** | `HeavyShield*.cs`、`Patch_HeavyShield*.cs`、`PatchRoles_HeavyShieldArt.cs`、`PatchPerf_HeavyShieldHookQuery.cs`、`PatchLifecycle_UnloadShieldAudio.cs` | `tests/heavy-shield-integration/`、`tests/heavy-shield-runtime/`、`tests/heavy-shield-identity/`、`tests/heavy-shield-save/`、`tests/heavy-shield-shop-runtime/`、`tests/heavy-shield-quota/` |
| **弩手、弓手选项、忍者、狂战士与武士** | `PatchRoles_Crossbowman.cs`、`CrossbowmanLifecycle.cs`、`PatchRoles_CrossbowDefense.cs`、`PatchArcher_*.cs`、`PatchRoles_ArcherEarlyRetreat.cs`、`PatchRoles_ArcherNightBand.cs`、`PatchRoles_Ninja.cs`、`PatchRoles_Berserker.cs`、`PatchRoles_SamuraiPowerDash.cs`、`Samurai*.cs`、`PatchWorld_ShieldWallTotem.cs`、`PatchRoles_GreekFire*.cs` | `tests/crossbow-*`、`tests/archer-retreat/`、`tests/archer-impact/`、`tests/archer-options/`、`tests/archer-night-band/`、`tests/samurai-*`、`tests/shieldwall-totem/` |
| **神器与召唤（赫尔墨斯/阿努比斯/亡灵/巨魔）** | `PatchDivine_*.cs`、`HermesHeadwear*.cs`、`FriendlyTrollDisguise.cs`、`PatchRoles_EgyptSummonScale.cs` | `tests/anubis-flail/`、`tests/ghost-squads-pool/`、`tests/hermes-headwear*`、`tests/friendly-troll-*` |
| **自定义商店视觉与光照** | `Patch_ShopV2Art.cs`、`Patch_CustomShopLighting.cs`、`WorldShopPlan.cs` | `tests/shop-v2-art/`、`tests/custom-shop-lighting/`、`tests/shop-cleanup/`、`tests/world-shop-plan/` |
| **角色缩放与立绘面板** | `RoleScaleCatalog.cs`、`RoleScaleRuntime.cs`、`RoleScalePanel.cs`、`RolePortraitCache.cs`、`RolePortraitLayout.cs`、`PatchRoles_ScaleAdjustments.cs`、`PatchRoles_Worker.cs` | `tests/role-scale-tab/`、`tests/greek-scale-scope/`、`tests/native-scale-*`、`tests/greek-civilian-height/` |
| **HUD、日期与人口统计** | `HudUguiOverlay.cs`、`CalendarHud.cs`、`CalendarSnapshot.cs`、`PatchUI_CalendarGems.cs`、`PopulationHud.cs`、`PopulationCounts.cs`、`PopulationGrounding.cs`、`PatchFont_StaticBestFit.cs` | `tests/calendar-gems/`、`tests/calendar/`、`tests/population-hud/`、`tests/population-grounding/`、`tests/font-performance/` |
| **城墙工匠、防线间距与世界环境** | `WallEngineerRuntime.cs`、`WallEngineerRules.cs`、`PatchWorld_WallEngineers.cs`、`PatchWorld_DefenseSpacing.cs`、`PatchWorld_WallSpots.cs`、`PatchWorld_TowerSpots.cs`、`PatchWorld_SpecialTowerRebuild.cs`、`PatchWorld_OptionalVegetation.cs`、`PatchWorld_DeerPopulation.cs`、`PatchWorld_NightDeparture.cs`、`PatchWorld_BoatCapacity.cs`、`PatchWorld_Construction.cs` | `tests/wall-engineers/`、`tests/optional-vegetation/`、`tests/deer-population/`、`tests/night-departure/`、`tests/grass-spread/`、`tests/optional-scope/` |
| **跨世界坐骑、坐骑岛、扩展岛与宫廷** | `CrossWorldMount*.cs`、`PatchRide_*.cs`、`MountIsland*.cs`、`Patch_MountIsland*.cs`、`ExtensionIsland*.cs`、`PatchExtensionIsland_*.cs`、`Map*.cs`、`Palace*.cs`、`Patch_Palace*.cs` | `tests/cross-world-mounts*`、`tests/mount-island-*`、`tests/native-map-*`、`tests/palace-*`、`tests/infinite-stamina/` |
| **性能优化（空间检索/合批/诊断）** | `PatchPerformance_SpatialTargeting.cs`、`PatchPerformance_NightVolley.cs`、`PatchPerformance_ToolAssignment.cs`、`PatchPerformance_Population.cs`、`PatchShared_ScanCache.cs`、`PatchPerf_CanonicalHashBuffer.cs` | `tests/frame-watch/`、`tests/perf-hotpath-275/`、`tests/tool-assignment-perf/`、`tests/impact-performance/` |

## 快速定位法则

1. **找 Mod 代码**：先看上表锁定 2–5 个核心 `.cs` 与对应 `tests/`，不要全仓盲扫。
2. **找游戏原生类**：直接读本机纯文本反编译镜像（`.local/decompiled/win-251/Assembly-CSharp/<Type>.cs` 与 `.local/decompiled/mac-240/Assembly-CSharp/<Type>.cs`），用 `grep/read_file` 毫秒级核查字段与跨版本差异，不必反复单类调用 `ilspycmd`。
