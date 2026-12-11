# Issue #459: Android 2.4.5（Pharaoh Lands / Unity 6000.3.8f1）移植与适配计划

- **GitHub Issue**：[#459](https://github.com/baisiqi6/ohmymods/issues/459)
- **源码基线**：`origin/release/v9.5.13` @ `24b119b8fbc43394b6ff363e0757f2919122f026`（`v11.4.0` + Wave B7/B8）
- **独立 Worktree**：`/Users/Admin/projects/WorkTrees/ohmymods-android-245`（分支 `feat/android-245-port`，PR `--base release/v9.5.13`）
- **本地私有工件目录（gitignored）**：`/Users/Admin/projects/ohmymods/.local/tasks/android-245-port/`、`/Users/Admin/projects/ohmymods/.local/decompiled/android-245/Assembly-CSharp/`

## 1. 一手只读核验事实

### 1.1 目标 APK 与二进制指纹
- 来源 APK：`Kingdom_Two_Crowns_2.4.5.apk`（`2,342,322,220` B，SHA-256 `d6bb84dc77efda84889fca5bec46ee525a4319f4fdc60fd57a6a8986be269f73`）
- 包与 SDK：`com.rawfury.kingdom2crowns`，`versionName=2.4.5`，`versionCode=25903`，`minSdkVersion=25`，`targetSdkVersion=36`
- 引擎与元数据：Unity `6000.3.8f1`，IL2CPP Metadata `v39`（完全内嵌 `assets/bin/Data` = `26,333` 项，`assets/aa` = `0`）
- 关键原生/元数据包：`libil2cpp.so`（`102,983,744` B，SHA-256 `d9f52b08483604a1b56bd0cfc144ad8c5b67fa6af67eaf9d26e1f6c230c2afae`）、`global-metadata.dat`（`16,807,228` B，SHA-256 `e83de51f33ce69c40433c02100e30ca815be748aafade368341c5e94941a9f95`）
- 签名与加壳特征：`APKVISION.ORG` 签名；含 `libstub.so`（`Lnp/dcc/protect/EntryPoint;.stub`）+ `libpairipcore.so`（`SignatureCheck.verifyIntegrity` / `LicenseClient.initializeLicenseCheck` 为 `return-void`，`VMRunner.<clinit>` 已剥离 `loadLibrary("pairipcore")`）+ `libAPKVISION.so`。实机运行兼容性待授权后测试。

### 1.2 Interop、LemonLoader 与原生二进制核验
- `Cpp2IL` `558ddd9`（Metadata v39 + PR #548 null-safe）+ `MelonLoader.UnityDependencies` `6000.3.8/Managed.zip`（`77` 文件，SHA-256 `7b0a2a9826154054270e1e63ace4626aa302b041afa2a5359fe742fee6d027bd`）生成 `99` 个 DummyDLL（`154,091` 映射方法）与 `132` 个 `Il2CppInterop 1.5.1` 互操作集（恢复字段 `694`、方法 `24,988`、IL unstrip `15,070`），反编译 `Assembly-CSharp.dll` 得 `Il2Cpp/` 下 `1,246` 个类。
- **游戏逻辑与宏版本**：与 `win-251` 仅差平台类（`NetworkSelfRegistration` / `SteamNetworkConnection` vs `AndroidCloudSavePlatform`）；目标 `_d__` 状态机与 `Scene.m_Handle` 对齐 `KTC_GAME_248`（包括 `GlobalSaveData` 92/94/97、`Troll._PauseMotion_d__117`、`Lurker._PauseMotion_d__123`、`Knight._Slash_d__169`、`Archer._Shoot_d__225`、`MapTimelineMenu._BaseShowRoutine_d__76`、`IslandSaveData.__TryLoad_d__54`、`Filer.DotNetAgent._SaveFileToDisk_d__10`、`HermesStaff._StartAbilityRoutine_d__17`）。
- **ARM64 原生地址折叠**：`rva_inspect` 遍历全量 `typeDefs` 共 `148,753` 个非零唯一 VA，`foldedVaCount=0`。
- **LemonLoader 兼容性**：
  - `loader/net6/Il2CppInterop.Runtime.dll` 的 `UnityVersionHandler` 与 `win-251` 一致。
  - `arm64_il2cpp_resolver.cpp` 全 6 个解析目标已在 2.4.5 `libil2cpp.so` 命中：`il2cpp_class_from_il2cpp_type` (`0x28aa628`)、`il2cpp_class_from_name` (`0x28acff0`)、三参 `GenericMethod::GetMethod` (`0x28675bc`)、`GetTypeInfoFromTypeDefinitionIndex` (`0x28977dc`)、`Class::GetDefaultFieldValue` (`0x28ad764`)、`Class::Init` (`0x28aab00`)。
  - `LemonLoader.Patcher.CLI` 干跑输出 `test-patched-245.apk`（`4d6acf6a…`，`6000.3.8f1`，含 `classes3.dex` 与 `assets/LemonLoader/`），`apksigner verify -v`（v2+v3，1 signer）与 `zipalign -c -P 16 -v 4` 均通过，`AndroidManifest.xml` 无额外改动。
- **#323 启动等待分支**：`ProgramDirector.<_Run>d__29::MoveNext` 在 `VA=0x2cdfc24` 调用 `AndroidAabUtils.get_AssetPacksPresent`（`0x2df06c0`），于 `VA=0x2cdfc28`（`fileOffset=0x2cdbc28`，PT_LOAD `idx=2 flags=5`）执行 `tbz w0, #0, 0x2ce45d4`（机器码小端 `604d0236`），替换为 `01000014`（`b 0x2cdfc2c`）即可跳过 `TryFetchAab` 与等待循环。
- **`libunity.so` ICall 核验**：全部 `Transform`（含 `get_localPosition_Injected` / `get_lossyScale_Injected` / `set_localPosition_Injected` / `GetParent_Injected` / `IsChildOf_Injected`）、`Scene`（`IsValidInternal_Injected` / `GetIsLoadedInternal_Injected` / `get_scene_Injected`）、`Renderer::Internal_Get/SetPropertyBlock_Injected` 与 `Bounds::Internal_ClosestPoint_Injected` 均存在；`forceRenderingOff`、`HasPropertyBlock`、`unscaledTimeAsDouble`、`useWorldSpace`、`Physics2D.GetIgnoreCollision`、`Animator.GetFloatString` 仍缺失（沿用 `AndroidUnityCompat`）。

### 1.3 编译与测试现状（`24b119b`）
- `OhMyMods.AndroidProbe.csproj` + 2.4.5 `interop-151`：
  - 默认 2.4.0 宏失败（8 个 `_d__` 状态机 CS0426）；
  - 附加 `KTC_GAME_248`：**0 Errors，1 既有 CS0169 警告**（`HeavyShieldBanner._nextActivation`）。
- 宿主回归基线：
  - 通过：`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PopulationTests` (`106/0`)；
  - 既有漂移：`PetProtectionTests`（缺 `Il2CppFastRead` stub）、`StaffTests`（缺 `MobileModPanel` 引用/stub）、`AdapterTests`（`1492 passed / 16 failed`：`SpawnOrInstantiate` 已在 PR #452 改为 `FastSpawn`，另有 15 个 `il2cpp/` / `tests/greek-scale-scope/` 冻结 SHA-256 滞后于近期 PC PR）。

## 2. 三阶段里程碑规划

### Milestone 1：2.4.5 底座、打包与存量埃及激活（并恢复测试全绿）
1. **构建配置**：在 `android/OhMyMods.AndroidProbe.csproj` 显式引入 `GameInteropVersion`（支持 `2.4.0` 默认 与 `2.4.5` -> `KTC_GAME_248`），不改变桌面 `il2cpp/ProjectSettings.shared.props`（已与 `ohmymods-总控` 对齐）。
2. **#323 打包器升级**：在 `scripts/prepare_android_embedded_startup.py` 中新增 2.4.5 profile（`VA=0x2cdfc28` / `off=0x2cdbc28` / `604d0236 -> 01000014`），完整保留 2.4.0 profile。
3. **存量埃及屏蔽解锁**（已获 `ohmymods-总控` 边界放行，严守以下护栏）：
   - `il2cpp/PatchWorld_FarmCats.cs`：放开 `#if ANDROID` 下 `EgyptBiomeIndex = 6` 与 `_egyptCatPrefab` 混养；
   - `il2cpp/HeavyShieldCombat.cs` / `HeavyShieldNativeHooks.cs` / `Patch_HeavyShieldRebound.cs`：对 `(KTC_GAME_248 || KTC_GAME_250)` 解锁 Android 2.4.5 的 `Lurker`（`Lurker._PauseMotion_d__123`）；
   - `il2cpp/GreekScaleScope.cs`：解除 `#if ANDROID` 对 `RequestScope.EgyptOnly` 的强制 `Inactive`；**禁止改动** `Il2CppFastRead.ObjectLinks` / `ComponentLookup<T>` 的 `#if ANDROID` 返回 `false` 以及 `#if !ANDROID && BIE` 的 `ScaleLateInterval` / `FrameWatch` 计数器。
4. **宿主回归与桌面不退化验证**：
   - 补齐 `PetProtectionTests`（`Il2CppFastRead` stub）、`StaffTests`（`MobileModPanel` stub）与 `AdapterTests`（`PatchWorld_FarmCats` `FastSpawn` 检查），并将 `VerifyFrozenSources` 收敛至 `android/` 自有文件（移除对共享 `il2cpp/` 与 `tests/greek-scale-scope/` 的跨端 SHA-256 锁定，避免桌面 Wave PR 制造假红，已与总控对齐）；
   - 因触及共享 `il2cpp/` 文件，提交 PR 前追加桌面 `2.4.0` + `2.5.1` 编译（0W/0E）与 `tests/greek-scale-scope`、`tests/farm-cat-movement` 回归。

### Milestone 2：Pharaoh Lands (`v11.4.0`) 新特性、UI 与 Wave Perf 对齐
按优先级拆分小 PR 评估接入 `il2cpp/` 未链接的 `201` 个文件中的核心用户特性与性能优化：
- **埃及神力 / 经济 / 通用机制**：`PatchDivine_AnubisFlail`、`PatchDivine_FriendlyTroll`、`PatchDivine_HermesHeadwear`、`PatchDivine_OtherArtefactCooldown`、`PatchDivine_GhostLeashHold`、`PatchEconomy_TaxCollection` + `CoinCourier*` 完整链、`PatchEconomy_CurrencyBag` / `MerchantSpeed` / `Shops` / `GemChestBonus`、`PatchWorld_SerpentLeash`、`PatchRoles_EgyptSummonScale`、`PatchRoles_ArcherEarlyRetreat`。
- **邮递鸟 / 举旗后排 / 跨世界角色**：`FarmMailbox*`、`Patch_HeroBannerFormation` / `Patch_MusketeerFormation` / `Patch_CrossbowFormation` / `PatchWorld_FleetBoat*`，以及按需评估 `RoleScaleRuntime` / 6 骑士风格 / `MountIsland*` / `ExtensionIsland*` / `Palace*` 的触屏适配与 UI 承载（`MobileModPanel` / `MobilePlayerConfig`）。
- **Wave A~B8 性能与修复**：`FrameWorldContext`、`EntityUpdateDispatch`、`PatchCombatChaseGuard`、`PatchPerformance_ToolAssignment` / `NightVolley` / `SpatialTargeting`、`PatchPoolFix`、`PatchLifecycle_UnloadShieldAudio`、`PatchShared_ScanCache`（2.4.5 `Dictionary<,>.get_Item` token `100675994`）。

### Milestone 3：真机验证与 #325 收口（待用户授权）
- 用户授权后先备份平板，并用定向 `adb -s <serial>` 实测：
  1. `test-patched-245.apk`（含 #323 `0x2cdbc28` + LemonLoader）在 `targetSdkVersion=36` + DCC/PairIP 壳下的实机冷启动与 `OhMyMods.AndroidProbe.dll` 加载；
  2. 埃及主/分岛、重盾防潜伏者、农场双猫等玩法回归；
  3. 同步核查 Issue #325（`Kingdom.GetGhost → GhostHintTrigger.Behaviour` pre-`InitPools` NRE）在 2.4.5 的复现情况与根因。

---

## 3. Milestone 1 执行与验收回执（2026-12-10）

- **Worker**：Codex `gpt-6.2-sol` (`high`，会话 `01a26284-fce5-7030-9f95-22f744ca15a4`)，13 个白名单文件内完成实现，无越界改动。
- **独立只读对抗审查**：Codex `gpt-6.2-astra` (`high`，`sandbox=read-only`，会话 `01a26290-bc41-7782-913b-459d088916f1`)，Verdict **`PASS`**，无 P0/P1 findings；额外采纳非阻断建议 1（在 `android/OhMyMods.AndroidProbe.csproj` 补充拒绝 2.4.5 同时传入冲突宏 `KTC_GAME_243`/`KTC_GAME_250` 的校验，已实测反例生效）。
- **独立验证结果**：
  - Python 打包测试（`tests/android-embedded-startup`）：**30 passed / 0 failed**；真实 2.4.5 APK（`d6bb84dc…`）验证命中 `android-245-d6bb`，输出去签名 APK（`output_sha256=86d718d9…`，`0x2cdbc28: 604d0236 -> 01000014`）。
  - Android Release 构建：`2.4.5`（`b137e4ef…`）与 `2.4.0`（`474ec7d7…`）均 **0 Error、1 既有 CS0169 警告**；冲突宏反例编译按预期报错拦截。
  - Android 全部 8 组宿主测试：`AdapterTests` 对 2.4.5 与 2.4.0 产物各 **1469 passed / 0 failed**、`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`Assertions=57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（`NoDeploy=true`）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 桌面共享逻辑测试：`GreekScaleScopeRegression` (`100/0`)、`farm-cat-movement` (`35/0`)、`farm-cats` (`49/0`)、`heavy-shield-runtime` (`82 + 1753 assertions / 0 failures`)、`heavy-shield-integration` (`51 assertions PASS`)。
- **验证边界声明**：本批完成编译、离线测试与独立源码审查；`PatchRoles_EgyptSummonScale` 属于 Milestone 2，真机 `targetSdkVersion=36` / DCC / PairIP 冷启动、运行时 `HeavyShieldNativeHooks.Installed` 与埃及实机行为待 Milestone 3 授权后实测。

---

## 4. Milestone 1 真机冷启动烟测回执（2026-12-10）

- **基线与构建**：PR [#460](https://github.com/baisiqi6/ohmymods/pull/460) 合入 `origin/release/v9.5.13` @ `6bfb853`，基于该提交构建 Android 2.4.5 Release Mod DLL（`6768ba54…`），叠加 #323 `0x2cdbc28` 补丁、LemonLoader、16KiB zipalign 与本地测试签名生成 `OhMyMods-Android-2.4.5-m1-smoke.apk`（SHA-256 `0d8e1335…`）。
- **真机环境与备份**：`vivo PA2671`（`400G3EF45T00000`，Android 16 / API 36 / `arm64-v8a` / Vulkan Adreno 840），联网（WiFi + Tailscale VPN）冷启动；安装前已将 `/sdcard/Android/data/com.rawfury.kingdom2crowns/files/` 全部 9 个可读文件备份至 `.local/tasks/android-245-port/device-backup-20261210/files/`（9/9 远端与本地 SHA-256 一致，机内无既有战役存档）。
- **实测结果**：冷启动（`PID=12772`）跳过联网等待直达 `BIOME SELECT` 并进入 Pharaoh Lands（`blocks_egyptian`，Biome 6）；CoreCLR + `132` 个 interop + `Il2Cpp.dll` SupportModule 加载成功，注册 `owners=134`、`InitPools count=115`、`BankAssistants biome 6`、`KnightStyle`（含 `knight_egypt` 与 `archer_soldier_male_egypt`）、`OHMYMODS_FLOAT_GUI`，可正常打开 `王国 · 增强设置` 浮窗面板（`OHMYMODS_FLOAT_TOGGLE open=True`）；零 NRE、零 `MissingIl2CppInternalCallException`、零 tombstone、未复现 #325 `GetGhost` 异常（保留既有 MelonLoader `Il2Cpp v0.7.3.0` 与 `Scene build indices -1` 非阻断警告）。详见 Issue #459 评论 `7606841867`。

---

## 5. Milestone 2 Batch A（埃及神力、亡灵小队、神器冷却与弓手撤退）执行与验收回执（2026-12-10）

- **范围与独立 Worktree**：`/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2a`（分支 `feat/android-245-m2a-egypt-core`，自 `origin/release/v9.5.13` @ `6bfb853` 切出；与总控 Wave B9 `#461` 涉及的 7 个文件零重叠）。
- **核心改动（16 个代码/测试文件）**：
  - 链接并接入 6 个共享 `il2cpp/` 源码：`PatchDivine_AnubisFlail.cs`、`PatchDivine_GhostLeashHold.cs`、`PatchRoles_EgyptSummonScale.cs`、`PatchDivine_OtherArtefactCooldown.cs`、`PatchRoles_ArcherEarlyRetreat.cs`、`ArcherEarlyRetreatPolicy.cs`。
  - 解锁 Android 2.4.5（`KTC_GAME_248 || KTC_GAME_250`）埃及同步亡灵对象池 `30130..30137`（`PatchDivine_GhostSquads.cs` + `PatchRoles_Castle.cs` + `PatchAndroid_ProfessionPoolLifecycle.cs`），Android 写入路径受 `AndroidProfessionPoolLifecycle.CanRegisterCustomPools` 约束，保留 Android 商店仅限希腊且未注册 Cerberus 4 个 patch（留待后续结合 `PatchRide_SteedCooldown` 专项评估）。
  - 在 `Patch_ProfessionCombatHooks.cs` 显式注册 6 个全版本 owner（含 `PatchDivine_OtherArtefactCooldown` `expectedTargets: 2`）与 5 个 Android 2.4.5 专属 owner（4 个 `AnubisFlail` + `PatchRoles_EgyptSummonScale`）。
  - 在 `MobilePlayerConfig.cs`、`Probe.cs`、`MobilePlayerMenu.cs` 新增 5 项神器配置（总计 `58 -> 63`：阿努比斯连枷冷却、其他神器冷却、连枷阿努比斯战士、连枷希腊亡灵小队、连枷北欧亡灵小队），含加载边界裁剪、非有限值回退与异常隔离的解耦刷新回调；同步更新 `android/tests/` 与 37 项冻结源文件 SHA-256。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a262cd-4389-71d0-8d9d-e702606d802d`，经 `turn_context` 核验）。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a262d9-9261-7be3-81a9-7ffed4166d4d`，经 `turn_context` 核验），零文件修改，Verdict **`PASS`**，无 P0/P1 findings（1 条非阻断观察：`tests/android-pool-lifecycle/Program.cs:43` 默认编译仍按 3 个登记器计数，未覆盖 2.4.5 新增第 4 个亡灵登记器）。
- **独立验证结果**：
  - Android Release 构建：`2.4.5` 与 `2.4.0` 均 **0 Error、1 既有 CS0169 警告**（`HeavyShieldBanner._nextActivation`）。
  - Android 全部 8 组宿主测试：`AdapterTests` 2.4.5 **1569/0**、2.4.0 **1564/0**、`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（`NoDeploy=true`）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享与对象池生命周期测试：`AnubisFlailTests` (`8/8`)、`ArcherRetreatTests` (`56/0`)、`GhostSquadsPoolTests` (`6/0`)、`GreekScaleScopeRegression` (`100/0`)、`AndroidPoolLifecycleTests` (`19/0`)。
- **验证边界声明**：本批完成双端编译、离线宿主与共享逻辑回归及独立只读对抗审查；埃及真机实际使用阿努比斯连枷召唤、重进/换岛池重建、其他神器冷却与弓手提前撤退行为待授权推送新 DLL 或 Milestone 3 真机实测。
- **合并与热替换真机烟测回执**：PR [#462](https://github.com/baisiqi6/ohmymods/pull/462) 已 squash 合入 `release/v9.5.13` @ `1e03547`；基于 `1e03547` 构建的 M2-A 2.4.5 Release DLL（`2d7c08d2…`）在平板 `vivo PA2671`（`400G3EF45T00000`）热替换冷启动（`PID=18291`）通过：确认未被 LemonLoader `refresh` 覆写、`owners=145`（`+11`）、法老之地（`blocks_egyptian`）下 `[GhostSquads] Egypt supplemental ghost and projectile pools ready (syncIDs=30130..30137)` 正常注册、`MelonPreferences.cfg` 63 项全部落盘、零异常（详见 Issue #459 评论 `7607595079`）。

---

## 6. Milestone 2 Batch C（Wave A~B9 性能优化、追击守卫与卸载防崩）执行与验收回执（2026-12-10）

- **前置策略与独立 Worktree**：因总控 Wave B9（PR [#463](https://github.com/baisiqi6/ohmymods/pull/463) @ `fc9dcb3`）已合入且即将开始的 Wave B10 拟调整 `ModPanel.Update` 经济/信箱/商店热点，经与用户及总控对齐前置 M2-C；独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2c`（分支 `feat/android-245-m2c-perf`，自 `origin/release/v9.5.13` @ `fc9dcb3` 切出），与 Wave B10 零文件重叠。
- **核心改动（7 个代码/测试文件，未触碰任何冻结源码）**：
  - 链接 6 个共享源码（`android/OhMyMods.AndroidProbe.csproj`）：`WorldEntityRegistry.cs`、`PatchPerformance_SpatialTargeting.cs`、`ToolAssignmentPolicy.cs`、`PatchPerformance_ToolAssignment.cs`、`PatchCombatChaseGuard.cs`、`PatchLifecycle_UnloadShieldAudio.cs`（不链接 `EntityUpdateDispatch`、`FrameWorldContext`、`PatchDiag_FrameWatch`、`PatchPerformance_NightVolley`、`PatchPoolFix`）。
  - 在 `android/Patch_ProfessionCombatHooks.cs` 显式注册 20 个全版本 owner（9 个 `SpatialTargeting` + 1 个 `ToolAssignment` + 7 个 `CombatChaseGuard` + 3 个 `UnloadShieldAudio`，均 `expectedTargets: 1`；2.4.5 总 owner 数 `145 -> 165`，2.4.0 `138 -> 158`）。
  - 在 `il2cpp/WorldEntityRegistry.cs` 为未链接的 4 个桌面专用引用补齐 `#if !ANDROID` 守卫（桌面预处理零变化），并在 `android/Probe.cs` `OnInitializeMelon` / `OnDeinitializeMelon` 接入 `Install()` / `ResetForWorldChange()`；在 `il2cpp/PatchShared_ScanCache.cs` 对 Android 2.4.5 解锁 `FindObjectsByType` 弓手扫描回退。
  - 在 `il2cpp/GreekScaleScope.cs` 仅改 3 处条件编译：对 Android 2.4.5（`KTC_GAME_248`）放开 `ObjectLinks.Ready` 与 `ComponentLookupReady<T>` 的 Unity 6000 自校验零装箱快路径（保持 Android 2.4.0 返回 `false` 与桌面零变化），并在 `android/Probe.cs` `OnUpdate` 仅当状态变化时打印有界诊断行 `ANDROID_FASTREAD_STATE`（全会话最多 3 行）。
  - 在 `android/tests/Program.cs` 补充全部 20 个新 owner、嵌套类、目标数、`WorldEntityRegistry::Install` 接线、排除模块与 2.4.5 vs 2.4.0 探针分支 IL 断言。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a262f2-2692-7f63-bac0-f9c7ac5c1c6a`，经 `turn_context` 核验）。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a262fc-3004-7f00-aec0-8a802767a91c`，经 `turn_context` 核验），零文件修改，Verdict **`PASS`**，无 P0/P1 findings（已通过 Android 2.4.5 ARM64 `libil2cpp.so` 原生反汇编核实 `ReadTarget` 奇数/偶数句柄解码语义与全部 20 个新增 owner）。
- **独立验证结果**：
  - Android Release 构建：`2.4.5`（`5cbbbc6b…`）与 `2.4.0`（`b053048d…`）均 **0 Error、1 既有 CS0169 警告**（`HeavyShieldBanner._nextActivation`）。
  - Android 全部 8 组宿主测试：`AdapterTests` 2.4.5 **`1615/0`**、2.4.0 **`1610/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（`NoDeploy=true`）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享性能回归：`ChaseCases`（PASS，10/10 预算）、`SpatialCases`（PASS，800 目标 + 550 战利品场景）、`ScaleCases`（PASS，6/6 预算）、`ToolAssignmentPerfTests`（`24 passed / 0 failed`）、`GreekScaleScopeRegression`（`100/0`）；注：`tests/perf-hotpath-275/Batch1CD` 与 `Batch1EF` 存在基线既有桩缺失（`WorldConfigProfiles` / `RoleScaleRuntime` / `Fixture.Coin`），非本批改动引入。
- **验证边界声明**：本批完成双端编译、离线宿主与性能回归及含 ARM64 反汇编在内的独立只读对抗审查；真机热替换冷启动、`owners=165` 运行时挂载、`ANDROID_FASTREAD_STATE` 实机回执及高波次帧耗表现待授权合并并推包真机实测。
- **合并与热替换真机烟测回执**：PR [#464](https://github.com/baisiqi6/ohmymods/pull/464) 已 squash 合入 `release/v9.5.13` @ `d61bf78`；基于 `d61bf78` 构建的 M2-C 2.4.5 Release DLL（`9097da02…`）在平板 `vivo PA2671`（`400G3EF45T00000`）热替换冷启动（`PID=16107`）通过：`owners=165`（`+20`）、`ANDROID_FASTREAD_STATE instanceId=0 objectLinks=2 componentLookup=0`（首帧通过 Unity 6000.3.8f1 偶数槽位 3 链路实测身份校验）、二次冷启直进第 1 天埃及存档并正常就绪 `[GhostSquads]` 与 `[ScanCache]`、零异常（详见 Issue #459 评论 `7608159015`）。

---

## 7. Milestone 2 UI 专项（悬浮窗扩容与 8 个一级标签页扁平化）执行与验收回执（2026-12-10）

- **背景与独立 Worktree**：响应用户真机手感反馈（原 `320×480 * Scale` 过窄且「植被 / 职业 / 经济」藏于「世界」二级跳转中），独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-ui`（分支 `feat/android-mobile-panel-layout`，自 `origin/release/v9.5.13` @ `d61bf78` 切出；纯 `android/` 改动，与总控 Wave B10 零重叠）。
- **核心改动（8 个文件，净减 64 行，零 `il2cpp/` 改动）**：
  - `android/FloatLayout.cs`：弹窗外框上限由 `320×480 * Scale` 放大至 **`560×620 * Scale`**（字体大小与 `ModPanelStyles` 完全不变）；新增 `NavRows`（`PanelWidth < 460 * Scale ? 2 : 1`）与自适应 `NavHeight`（`48*Scale` / `96*Scale`）；`MobileUiInputSurface` 自动跟随新几何。
  - `android/MobileModPanel.cs`：将全部二级子页提升为顶部 **8 个互斥一级标签页**：`主页 | 玩家 | 世界 | 职业 | 经济 | 植被 | 生成 | 人口`（宽屏单行 8 格、窄屏自动 2 行 × 4 格，标签行高 `42*Scale`）；删除全部旧 `Open*`/`Close*` 跳转动作；点击防误判拖拽阈值由 `10*Scale` 调至 `14*Scale`。
  - `android/MobileWorldMenu.cs`、`MobileVegetationMenu.cs`、`PatchUI_MobileProfessionMenu.cs`、`Patch_EconomyAutoRestockMenu.cs`：移除 3 处「进入」跳转行与 3 处「返回世界」行，全部设置项与配置键零变化。
  - `android/tests/EconomyMenuChecks.cs`、`android/tests/Program.cs`：同步更新几何、自适应单/双行导航、8 标签契约、字号未变断言及受改动的 7 项冻结源码 SHA-256。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a2630c-ddcd-7162-bdaf-63b09476938d`，经 `turn_context` 核验）。
- **独立只读审查**：`Gemini 4 Carbon (High)`（`--mode plan --sandbox`，会话 `75b19a77-72fc-4eb7-96dc-42000842fdb0`），零文件修改，Verdict **`PASS`**，无 P0/P1 findings。
- **独立验证结果**：
  - Android Release 构建：`2.4.5`（`0f5b2e54…`）与 `2.4.0`（`ba33c7a1…`）均 **0 Error、1 既有 CS0169 警告**（`HeavyShieldBanner._nextActivation`）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`1630/0`**、2.4.0 **`1625/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
- **验证边界声明**：本批完成双版本编译、全部 8 组离线宿主回归与独立只读审查；平板大屏 8 标签单行观感、手指轻点容错与宽屏留白比例待授权合并并热替换真机截图验证。
- **合并与热替换真机烟测回执**：PR [#466](https://github.com/baisiqi6/ohmymods/pull/466) 已 squash 合入 `release/v9.5.13` @ `8628ade`；基于 `8628ade` 构建的 M2-UI 2.4.5 Release DLL（`6ca7f9d5…`）在平板 `vivo PA2671`（`400G3EF45T00000`）热替换冷启动（`PID=26498`）通过：`owners=165`、`ANDROID_FASTREAD_STATE instanceId=0 objectLinks=2 componentLookup=0`、实机截图（`screen-8tab-{home,profession,economy,vegetation,player}.png`）验证顶部 8 个一级标签单行清晰显示、字体未变、无拥挤折行且右侧游戏视野留白充足、零异常（详见 Issue #459 评论 `7608705244`）。

---

## 8. Milestone 2 Batch B1（跨世界旗帜后排/希腊船队 + 核心日常经济 QoL）执行与验收回执（2026-12-10）

- **范围与独立 Worktree**：`/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2b`（分支 `feat/android-245-m2b-econ-formation`，fast-forward 至合入 Wave B10 PR [#467](https://github.com/baisiqi6/ohmymods/pull/467) 后的 `origin/release/v9.5.13` @ `4449e47`）。
- **核心改动（11 个代码/测试文件 + 本计划文档）**：
  - `android/OhMyMods.AndroidProbe.csproj`：链接 10 份共享 `il2cpp/` 源码（`Patch_HeroBannerFormation.cs`、`Patch_MusketeerFormation.cs`、`Patch_CrossbowFormation.cs`、`PatchWorld_FleetBoatFormation.cs`、`PatchWorld_FleetBoatRecovery.cs`、`CurrencyBagViewport.cs`、`PatchEconomy_CurrencyBag.cs`、`MerchantSpeedPolicy.cs`、`PatchEconomy_MerchantSpeed.cs`、`PatchEconomy_GemChestBonus.cs`）；`PatchEconomy_Banker` 200 金币付款已在既有链接中生效，`PatchEconomy_Shops` 与 `Patch_HeavyShieldBanner` 保持原边界不越界解锁。
  - `android/Patch_ProfessionCombatHooks.cs`：显式追加 18 个 Harmony owner（2.4.5：`165 -> 183`；2.4.0：`158 -> 174`）：补齐原已链接但漏注册的 3 个 `FleetGreekSquads+*` owner，加上 `PatchMusketeerFormation+ArcherTryRecruitGuard`、`PatchWorld_FleetBoatFormation` 的 5 个嵌套 owner（其中 `FormationReloadFormationPatch` 与 `FormationStartRecruitingPatch` 仅在 `KTC_GAME_248 || KTC_GAME_250` 下注册，兼容 2.4.0 无 `Formation.ReloadFormation`）、`PatchWorld_FleetBoatRecovery`、`PatchEconomy_CurrencyBag`（`expectedTargets: 7`）、`PatchEconomy_MerchantSpeed` 的 6 个嵌套 owner 以及 `PatchEconomy_GemChestBonus`。
  - `android/Probe.cs`：在 `FarmCatsWorldLoaded` 与 `OnDeinitializeMelon` 中调用 `FleetGreekSquads.Clear()` 对齐 PC 世界边界重置，并在启动特性日志追加 5 个标签。
  - `android/MobilePlayerConfig.cs` & `android/Patch_EconomyAutoRestockMenu.cs`：新增第 64 项真实配置 `NativeGemChestBonus`（默认 `4`、加载裁剪 `[0, 10]`），置于「经济」标签页首行（`原生宝石箱加成（颗）`，动态读取字段、达 `0`/`10` 边界无写入/无日志/无 `Save`）。
  - `il2cpp/CurrencyBagViewport.cs`（回应 Astra 独立审查 P1）：经一手核查 Android 2.4.5 与 2.4.0 `libunity.so` 确认 `UnityEngine.Camera::WorldToViewportPoint_Injected` 与 `ViewportToWorldPoint_Injected` 均被裁剪，而 `get_pixelRect_Injected`、`WorldToScreenPoint_Injected` 与 `ScreenToWorldPoint_Injected` 在两版均存在；仅在 `#if ANDROID` 分支改为经 `pixelRect` + ScreenPoint ICall 精确换算视口与世界坐标，PC `#else` 分支逐字不变。
  - `android/tests/`：更新配置总数（`63 -> 64`）、`EconomyMenuChecks`（19 行布局、边界与动态字段测试）、`Program.cs`（全部 18 个新 owner / `expectedTargets: 7` / `FleetGreekSquads::Clear` / `CurrencyBagViewport` 禁用被裁剪 Camera ICall 的 IL 断言，及合法修改的两个冻结源码哈希）。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a26329-a591-7f81-8582-135fcbd0a20c`，经 `turn_context` 核验）。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a26333-45d8-7312-9b2c-400fada8beb8`，经 `turn_context` 核验），零文件修改；发现 1 项真实 P1（Android 双版 `libunity.so` 缺失 `WorldToViewportPoint_Injected` / `ViewportToWorldPoint_Injected` 导致钱袋视口边界校正静默失效）。Operator 一手验证双版 `libunity.so` 后在 `il2cpp/CurrencyBagViewport.cs` `#if ANDROID` 与 `android/tests/Program.cs` IL 断言中完成精准修补并全量重验。
- **独立验证结果（修补后基于 `4449e47`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `fad69caa…`）与 `2.4.0`（SHA-256 `df9849fd…`）均 **0 Error、1 既有 CS0169 警告**（`HeavyShieldBanner._nextActivation`）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`1696/0`**、2.4.0 **`1689/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（`NoDeploy=true`）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享模块测试全绿：`currency-bag-viewport/Regression` (`20/0`)、`currency-bag-viewport/adapter/AdapterRegression` (`49/0`)、`merchant-speed` (`12/12`)、`gem-chest-bonus` (`22/0`)、`musketeer-formation` (`54/0`)、`crossbow-banner-formation` (`12/0`)、`fleet-greek-squads` (`91/0`)、`heavy-shield-banner-platform` (`49/0`)。
- **验证边界声明**：本批完成双端编译、全部离线宿主与共享逻辑回归及独立只读对抗审查与 P1 修复；真机 `owners=183` 挂载、赫尔墨斯钱袋 2× 缩放与视口校正（窄屏/宽屏）、希腊多船/举旗后排、商人提速及宝石箱 0/4/10 实际掉落待授权合并并热替换真机实测。
- **合并与热替换真机烟测回执**：PR [#468](https://github.com/baisiqi6/ohmymods/pull/468) 已 squash 合入 `release/v9.5.13` @ `2c2295d`，临时 worktree 与已合入本地分支已清理；基于 `2c2295d` 构建的 M2-B1 2.4.5 Release DLL（`4adb2795…`）在平板 `vivo PA2671`（`400G3EF45T00000`）热替换冷启动（`PID=15885`）通过：`owners=183`、`ANDROID_FASTREAD_STATE instanceId=8 objectLinks=2 componentLookup=0`、2× 赫尔墨斯钱袋解锁（P1/P2 容量 `2000`）并目视确认袋体完整留在右上安全视口内、「经济」页首行「原生宝石箱加成（颗）」实测 `+`/`-` 记录 `bonus=5 -> 4` 且 `MelonPreferences.cfg` 落盘 64 项、零异常（详见 Issue #459 评论 `7609303397`）。

---

## 9. Milestone 2 Batch B2（农场信箱邮递鸟 + 自动上门收税）执行与验收回执（2026-12-10）

- **范围与独立 Worktree**：`/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2b2`（分支 `feat/android-245-m2b2-mailbox-courier`，基于 `origin/release/v9.5.13` @ `2c2295d`，与并行 Issue #469/#470/#471/#472 零文件重叠；合并后即可放行总控侧 `FarmMailbox*` 邮递鸟接地修复）。
- **核心改动（13 个代码/测试文件 + 本计划文档）**：
  - `il2cpp/FarmMailboxRuntime.cs`、`il2cpp/FarmMailboxVisuals.cs`：仅移除最外层 `#if !ANDROID` 包装，保留全部内部分支（桌面 PC 预处理零变化）。
  - `il2cpp/PatchEconomy_TaxCollection.cs`：规避 Android 双版 `libunity.so` 裁剪的 `UnityEngine.Shader::Find` ICall（`#if ANDROID` 下 `TaxCoinFlight.ResolveMaterial()` 直接返回 `null` 沿用 `SpriteRenderer` 默认 `Sprites-Default` 材质，桌面 `#else` 逐字不变）；并回应 Astra 独立审查 P1，新增与 `Install()` 对称的 `Uninstall()`（先置空 `BankAssistantCoordinator.TaxCollectionTickHook / TaxCollectionResetHook`，再调用 `Reset(false)` 释放已派出会话、助手租约与特效）。
  - `android/OhMyMods.AndroidProbe.csproj`：链接 5 份共享源码（`FarmMailboxPolicy.cs`、`FarmMailboxRuntime.cs`、`FarmMailboxVisuals.cs`、`TaxCollectionRules.cs`、`PatchEconomy_TaxCollection.cs`），嵌入 2 张图集（`FarmMailboxAtlas.png` `132×132`、`FarmPigeonAtlas.png` `3024×120`）。
  - `android/Patch_ProfessionCombatHooks.cs`：显式追加 2 个全版本 Harmony owner（`FarmMailboxRuntime+SavePatch`、`WalletSetCurrencyTaxHook`，各 `expectedTargets: 1`；2.4.5 总计 `183 -> 185`，2.4.0 `174 -> 176`）。
  - `android/Probe.cs`：接线 `PatchEconomy_TaxCollection.Install()` / `Uninstall()`、`FarmMailboxRuntime.Tick()` / `Clear(...)` 与独立 `try/catch` 隔离的 `ProbeTicker.OnGUI` `FarmMailboxRuntime.DrawPopups()`。
  - `android/MobilePlayerConfig.cs` & `android/Patch_EconomyAutoRestockMenu.cs`：新增第 65 项真实配置 `AutoTaxCollectionEnabled`（对齐 PC 默认 `true`），置于「经济」页第 1 行（宝石箱加成紧后；共 20 行）。
  - `android/tests/`：更新配置计数（`64 -> 65`）、`EconomyMenuChecks`（20 行布局、默认值与预置关闭加载、点击落盘/日志及动态字段读取）、`Program.cs`（2 个新 owner、2 张内嵌图集 ManifestResource、`Install`/`Uninstall`/`Tick`/`Clear`/`DrawPopups` 接线、`TaxCoinFlight` 不引用 `Shader::Find` 的 IL 断言，及 2 项合法更新的冻结哈希）。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a26343-d9dd-7723-948d-c6018611ac33`，经 `turn_context` 核验）。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a2634a-3286-7f82-9595-dcc7ec2bc623`，经 `turn_context` 核验），零文件修改；发现 1 项真实 P1（`OnDeinitializeMelon` 未解除协调器收税静态委托及重置进行中的收税会话，导致游戏内注销 Mod 后已派出税收官仍可能继续扣币入库）。Operator 立即补充对称 `PatchEconomy_TaxCollection.Uninstall()`、接线 `Probe.OnDeinitializeMelon` 并新增 IL 断言锁定，随后全量重验。
- **独立验证结果（修补后基于 `2c2295d`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `357bad33…`）与 `2.4.0`（SHA-256 `06f0991c…`）均 **0 Error、2 警告**（既有 `HeavyShieldBanner._nextActivation` CS0169 + 未链接 `RoleScaleRuntime` 时的 `FarmMailboxRuntime.ScaleMultiplierProvider` CS0649，运行时安全回退 `1f`）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`1724/0`**、2.4.0 **`1717/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（`NoDeploy=true`）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享模块测试全绿：`FarmMailboxTests`（5/5 PASS）、`TaxCollectionTests`（`24 passed, 0 failed`）。
- **验证边界声明**：本批完成双端编译、全部离线宿主与共享逻辑回归及独立只读对抗审查与 P1 修补；邮递鸟脚不沾地表现由总控在 M2-B2 合入后另开 Issue #474 专项修复。
- **合并与平板 2.4.5 实机热替换烟测回执（2026-12-11）**：
  - PR [#473](https://github.com/baisiqi6/ohmymods/pull/473) 合入 `release/v9.5.13`（merge commit `bcd9d73`），随后清理 M2-B2 worktree 与本地分支，并同步通知 `ohmymods-总控` 放行 Issue #474。
  - 在 `vivo PA2671`（`400G3EF45T00000`，Android 16 / API 36，`Vulkan / Adreno (TM) 840`）热替换 `bcd9d73` Android 2.4.5 Release DLL（远端 SHA-256 校验一致：`16b58e5fb2de859252431b13ddb24ee91bfcdd9863c83c38c18f3f8fe793417f`），唤醒屏幕冷启动通过：进程存活 `PID=22134`，零 `Exception`/`Error`/`Fail`；`ANDROID_PROFESSION_COMBAT_REGISTERED owners=185`、`ANDROID_SETTINGS_READY ... gemChestBonus=4 autoTax=True`、`ANDROID_FASTREAD_STATE instanceId=8 objectLinks=2 componentLookup=0`；Pharaoh Lands 存档正常加载（`InitPools count=115`、biome 6 banker 与 Egypt ghost pools `30130..30137` 就绪）；悬浮窗「经济」页第 1 行「自动上门收税」排版清晰，实机切换 `已开启 -> 已关闭 -> 已开启` 精确落盘至 65 项配置（`AutoTaxCollectionEnabled = true`）；Issue #459 留证 `#issuecomment-7609780572`。

### M2-B3（金币哥布林完整链 `CoinCourier*`）进展（2026-12-11，基于 `bcd9d73`）
- **实现分支与 PR**：`feat/android-245-m2b3-coin-courier`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2b3`，`--base release/v9.5.13`）。
- **核心改动**：
  - `il2cpp/CoinCourierCoinFlight.cs`、`il2cpp/CoinCourierVisuals.cs`：新增窄 `#if ANDROID` 护栏规避 Android 双版 `libunity.so` 裁剪 ICall——`CoinCourierVisuals.DecodeAtlas` 改用 `AndroidTexturePixels.ReadOwnedPng(texture, AtlasWidth, AtlasHeight)` 替代 `Texture2D.GetPixels32()`，`CoinCourierVisuals.FallbackMaterial` 与 `CoinCourierCoinFlight.ResolveMaterial` 直接返回 `null` 保留 `SpriteRenderer` 默认材质、不调用裁剪的 `Shader.Find("Sprites/Default")`；相关私有缓存字段收到 `#if !ANDROID` 避免无用字段告警；桌面 PC (`#else`) 逐字不变。
  - `il2cpp/CoinCourierPersistence.Hooks.cs`、`il2cpp/MusketeerPersistence.cs`：解禁 Android 上 CoinCourier 自身存档接线（`IslandSaveScopePatch` 的 `Capture.Coin` / `CancelPendingShopTransactions` / `BeginIslandSave` / `EndIslandSave`、`IslandCaptureMarkerPatch.ObserveMarker`、`PrefsPreparePatch.ObservePrepare`、`CampaignCreatePatch` / `CampaignDeleteAsyncPatch` / `CampaignDeleteRoutinePatch` 观察入口，以及 `MusketeerPersistence.VirginPatch.After` 的 `EnsureBoundFromApplyToScene`）；严格保留 `PalacePaidResponsibility` 及 PC 专用 `__runOriginal` 在 `#if !ANDROID` 内。
  - `android/OhMyMods.AndroidProbe.csproj`：链接尚未链接的 12 份 `CoinCourier*.cs` 共享源码并嵌入图集 `KingdomEnhancedMod.CoinCourierBAtlas.png`（`448×224`，82KB）；8 个 `CoinCourierPersistence+*` Harmony owner 已在 `Patch_ProfessionCombatHooks.cs` 全量注册，总 owner 数维持 `2.4.5=185` / `2.4.0=176` 不变。
  - `android/Probe.cs`：`gameplay_features` 追加 `,coin_courier`；`OnUpdate()` 在 `CoinCourierTeleportFx.Tick` 前驱动 `CoinCourierPersistence.Tick()` + `CoinCourierRuntime.Tick()`（商店由运行时统一驱动，不重复 Tick）；`OnDeinitializeMelon()` 与 `ProbeTicker.OnDestroy()` 对称调用 `CoinCourierShop.Clear(...)`。
  - `android/MobilePlayerConfig.cs` & `android/PatchUI_MobileProfessionMenu.cs`：新增 5 项对齐 PC 默认值的真实 `MelonPreferences` 配置（`65 -> 70`：`CoinCourierEnabled=true`、`CoinCourierRecruitPrice=8 [1..20]`、`CoinCourierPurseCapacity=12 [1..40]`、`CoinCourierMaxCoinsPerVisit=4 [1..12]`、`CoinCourierKnightCooldown=15f [0..120f]` 含非有限值回退 `15f` 与 `ANDROID_SETTINGS_WARNING`），并在「职业」页紧接「宝石盾卫状态」后呈现 6 行纯 presentation 控件（开关、状态信息、3 个数量调节、1 个同骑士间隔档位步进）。
  - `android/tests/`：更新配置总数断言（`65 -> 70`，含 `ProfessionPreferenceChecks`、`WorldLayoutPreferenceChecks`、`DivinePreferenceChecks`、`Program.cs`）、补齐 5 项配置种子/越界 clamp/非有限回退/边界不落盘/单次 `Save` 单测、菜单 6 行顺序与 `PatchUI_MobileProfessionMenu.cs` 冻结哈希校验，以及 M2-B3 IL/内嵌资源/生命周期/裁剪 ICall/持久化钩子护栏。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a2635c-3c45-71b2-8872-4e954fa08625`，经 `turn_context` 核验）；Operator 逐行复核 diff 并补齐 2 处白名单外测试总数断言（`WorldLayoutPreferenceChecks` `60 -> 65`、`DivinePreferenceChecks` `64 -> 69`）。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a26366-3c51-7932-9684-93bbbb8b98bb`，经 `turn_context` 核验），**`APPROVE` — 无 P0/P1**；确认两版 Android `Assembly-CSharp` 的 `IslandSaveData.Save` 均直调 `UpdateSavedWithRevisions`、两版 `libunity.so` 均保留全部在用 ICall、两版候选 DLL 均未引入 `PalacePaidResponsibility`。
- **独立验证结果（基于 `bcd9d73`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `34054054671907859279b485c5c0531dfef8834b4093ae59d11ee9a2e64f59d4`）与 `2.4.0`（SHA-256 `2d92ceb75146be771e8373350f71e08443a9a64c28c3fd47bfb3e34bb8cab93a`）均 **0 Error、仅基线既有 2 警告**（`HeavyShieldBanner._nextActivation` CS0169、`FarmMailboxRuntime.ScaleMultiplierProvider` CS0649；零新增告警）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`1843/0`**、2.4.0 **`1836/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（`NoDeploy=true`）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享 `tests/coin-courier-*`：5 套可运行套件全绿（`economy` `55/0`、`rules` `42/0`、`runtime` `124/0`、`shop` `73/0`、`visuals` `33/0`）；其余 3 套（`persistence`、`runtime-bridge`、`visual-lifecycle`）为基线 `bcd9d73` 上已存在的 `PalacePaid*` / `GlobalSaveData` 桌面测试 stub 缺失（CS0246），本次未引入新退化。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、5 套可运行共享逻辑测试及 `gpt-6.2-astra` 独立只读对抗审查（`APPROVE`）。
- **合并与平板 2.4.5 实机热替换烟测回执（2026-12-11）**：
  - PR [#477](https://github.com/baisiqi6/ohmymods/pull/477) 合入 `release/v9.5.13`（merge commit `f96d7d8`），清理 M2-B3 worktree 与本地分支并 FYI 同步 `ohmymods-总控`。
  - 在 `vivo PA2671`（`400G3EF45T00000`，Android 16 / API 36，`Vulkan / Adreno (TM) 840`）热替换 `f96d7d8` Android 2.4.5 Release DLL（远端 SHA-256 校验一致：`e3c17790c4e481fc04e1076b193517e1264c30c1b77e91f67771af5b25a85bdd`），冷启动通过：`PID=29809` 存活、零 `Exception`/`Error`/`Fail`；`ANDROID_PROFESSION_COMBAT_REGISTERED owners=185`、`ANDROID_SETTINGS_READY ... coinCourier=True`、`OHMYMODS_ANDROID_PROBE_LOADED ... coin_courier`；埃及存档内 `[CoinCourierPersist] bound global campaigns=0 key=missing`、`[Il2CppInterop] Registered mono type KingdomEnhancedMod.CoinCourierShopOwner`、`[CoinCourierShop] ready x=-15.00 y=0.88 price=8`（招募商店实机就绪，图集解码零告警）；悬浮窗「职业」页 6 行控件与「国库：国库已连接」状态清晰，点击招募价 `+`/`−` 精确记录 `price=9 -> price=8` 并落盘 **70** 项配置；Issue #459 留证 `#issuecomment-7610272130`。

### M2-D（友好巨魔平衡/伪装 + 赫尔墨斯 44 款轮换头饰 + 大蛇缰绳 + 草皮加速）进展（2026-12-11，基于 `f96d7d8`）
- **实现分支与 PR**：`feat/android-245-m2d-world-divine-parity`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2d`，`--base release/v9.5.13`）。
- **核心改动**：
  - `il2cpp/HermesHeadwearVisuals.cs`：一手核验 Android 2.4.0 与 2.4.5 双版 `libunity.so` 均裁剪了 `UnityEngine.SpriteRenderer::get_flipY_Injected` / `set_flipY_Injected`，将第 746-752 行改为 `#if !ANDROID` 跳过 `flipY`（保留新建渲染器默认 `false`），避免真机运行期抛异常导致头饰永久 fail-closed；PC (`#if !ANDROID`) 逐字不变。
  - `il2cpp/WorldEntityRegistry.cs`：解禁 Android 上的 `Serpents` 登记、快照与重置路径（接通 `UnitScanCache.SerpentsProvider` 与 `PatchWorld_SerpentLeash.OnSerpentEnabled`），保持 `PatchPerformance_NightVolley`、`PatchRoles_SamuraiPowerDash`、`Arrows`、`OptionalQoLScope.InvalidateFrameCache` 严格留在 `#if !ANDROID`。
  - `android/OhMyMods.AndroidProbe.csproj`：链接 10 份共享源码（`FriendlyTrollDisguise.cs`、`PatchDivine_FriendlyTroll.cs`、`HermesHeadwearCodec.cs`、`HermesHeadwearCycle.cs`、`HermesHeadwearDiagnostics.cs`、`HermesHeadwearVisuals.cs`、`PatchDivine_HermesHeadwear.cs`、`PatchWorld_SerpentLeash.cs`、`GrassSpreadPolicy.cs`、`PatchWorld_GrassSpread.cs`）。
  - `android/Patch_ProfessionCombatHooks.cs`：显式追加 **33** 个全版本 Harmony owner（对应 28 个不同原生目标，每项 `expectedTargets: 1`；Android 2.4.5 总计 `185 -> 218`，2.4.0 `176 -> 209`）。
  - `android/Probe.cs`：`gameplay_features` 追加 `friendly_troll,hermes_headwear,serpent_leash,grass_spread`；`OnInitializeMelon` 接线 `ModConfig.SetHermesHeadwearCallback(PatchDivine_HermesHeadwear.OnSettingsChanged)`；`OnUpdate` 驱动 `PatchDivine_HermesHeadwear.Tick()`；`OnDeinitializeMelon` 对称解绑回调并调用 `HermesHeadwearVisuals.ClearAll()`。
  - `android/MobilePlayerConfig.cs` & `android/MobilePlayerMenu.cs`：新增 2 项对齐 PC 默认值的真实配置（`70 -> 72`：`HermesHeadwearEnabled=true`、`HermesHeadwearChancePercent=30 [0..100]`），支持 5% 步进与单次 `Save()` + 回调通知，并在悬浮窗「玩家」页紧接「连枷北欧亡灵小队」后展示 2 行纯 presentation 控件。
  - `android/tests/`：更新 72 项配置计数、`HermesHeadwear*` 种子/夹取/步进/边界不落盘/回调异常隔离/幂等单测、玩家页 2 行顺序与冻结哈希、全部 33 个新 owner / 10 个类型 / `flipY` IL 护栏 / 生命周期与蛇表接线断言。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a26375-820b-7891-9f5d-0dc4829c2250`，经 `turn_context` 核验）。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a2637e-e075-75a0-8bb6-958e37e00079`，经 `turn_context` 核验），**`APPROVE` — 无 P0/P1**；在双版 `libil2cpp.so` 反汇编验证全部 33 个 owner 对应 28 个非零唯一入口及 `HermesStaff -> FriendlyTroll.Init` / `IslandSaveData.Save -> ObjectData._ctor -> GetID` / `TryPopObjectsToScene -> TryCreateOrFind` 调用链，并确认双版 `libunity.so` 缺失 `flipY` 已避开、无同目标补丁冲突。
- **独立验证结果（基于 `f96d7d8`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `aeeba8203590829115d2e0552626fc0167afe6673779d016a0695edf409ab6e1`）与 `2.4.0`（SHA-256 `2e8530e0bf5da1c6f2c1b6899a833dddc85c96cf0546060bcfa7457c14046ce6`）均 **0 Error、仅基线既有 2 警告**（`HeavyShieldBanner._nextActivation` CS0169、`FarmMailboxRuntime.ScaleMultiplierProvider` CS0649；零新增告警）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`1971/0`**、2.4.0 **`1964/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（`NoDeploy=true`）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享 M2-D 逻辑测试：7/8 全绿（`friendly-troll-disguise` `49/0`、`friendly-troll-friendlyfire` `28/0`、`grass-spread` `14/0`、`hermes-headwear` `62/0`、`hermes-headwear-diagnostics` `16/0`、`hermes-headwear-visuals` `27/0`、`hermes-quota-integration` `36/0`）；`hermes-headwear-cycle` 为 `25/1`（唯一失败用例在 macOS POSIX 下 `File.Replace` 允许覆盖已打开文件句柄，与 Windows 共享拒绝语义不同，涉及文件未修改）。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、共享逻辑测试及 `gpt-6.2-astra` 独立红队审查（`APPROVE`）。
- **合并与平板 2.4.5 实机热替换烟测回执（2026-12-11）**：
  - PR [#478](https://github.com/baisiqi6/ohmymods/pull/478) 合入 `release/v9.5.13`（merge commit `e8ad365`），清理 M2-D worktree 与本地分支并 FYI 同步 `ohmymods-总控`。
  - 在 `vivo PA2671`（`400G3EF45T00000`，Android 16 / API 36，`Vulkan / Adreno (TM) 840`）热替换 `e8ad365` Android 2.4.5 Release DLL（本机与远端 SHA-256 校验一致：`4a4989d9e449a8692f797c47b402a51aa16f70f0fa324a123ec990cabe38c8c7`），冷启动通过：`PID=12433` 存活、零 `Exception`/`Error`/`Fail`；`ANDROID_PROFESSION_COMBAT_REGISTERED owners=218`、`ANDROID_SETTINGS_READY ... hermesHeadwear=True hermesHeadwearChance=30`、`FriendlyTroll.ShouldRevertToTroll prefixes=1`、`World.OnLevelLoaded postfixes=7`；埃及存档内实时触发 `[Il2CppInterop] Registered mono type KingdomEnhancedMod.FriendlyTrollPursuitCoordinator` 与 `[FriendlyTrollBalance] designated TrollWeak counter (net=1663, hash=0x5BCAAB10)`，同时 `[TaxCollection] trip complete slot=0 coins=8 targets=1` 与 `[CoinCourierTeleportFx] android mesh dashes ready count=16` 正常运行；悬浮窗「玩家」页滚至底部实触 `头饰发放配额（%）` `+`/`−`（`30 -> 35 -> 30`，同步刷新上方配额说明并记录 `ANDROID_PLAYER_HERMES_HEADWEAR_CHANCE`），回读 `MelonPreferences.cfg` 共 **72** 项完整落盘；Issue #459 留证 `#issuecomment-7610915035`。

### M2-E1（世界防线/盾墙图腾/弩箭塔/特殊塔拆建/火枪手登船/跨世界角色与商店）进展（2026-12-11，基于 `e8ad365`）
- **实现分支与 worktree**：`feat/android-245-m2e-combat-defense-parity`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2e`，`--base release/v9.5.13`，零触碰并行 PC PR #470/#471/#472/#474/#475 拥有文件）。
- **核心改动（14 个代码/测试文件 + 本计划文档）**：
  - `il2cpp/WorldShopPlan.cs` & `il2cpp/ShieldWallTotemPolicy.cs`：解禁 Android 跨世界商店计划（Europe/Shogun/DeadLands/Norse/Greece 全版本开启，Egypt 仅在 `KTC_GAME_248 || KTC_GAME_250` 开启）与盾墙图腾埃及支持（2.4.5 希腊+埃及，2.4.0 仅希腊）；桌面 PC 行为逐字不变。同步更新 `tests/world-shop-plan/Program.cs` 与 `tests/shieldwall-totem/Program.cs` 覆盖 PC / Android 2.4.0 / Android 2.4.5 三路。
  - `il2cpp/PatchWorld_DefenseSpacing.cs`：预检确认双版 Android `libunity.so` 均裁剪 `UnityEngine.Physics2D::IgnoreLayerCollision_Internal`，在 `#if ANDROID` 下跳过该裁剪 ICall 并仅记一次说明日志，同时保留白天人群散开、夜间弓手纵深镜像、城墙后散开与骑士/随从锚点等全部核心逻辑；武士撤退/夜间列队调用暂留 `#if !ANDROID` 待 M2-E2 接线。
  - `il2cpp/Patch_MusketeerBoardingPolicy.cs`：移除外层 `#if !ANDROID`，在 Android 激活已付费火枪手禁登船门控（`CanEmbark`/`SetEmbarkableTarget`/`Embark`）；已登船单位的桌面严格拆装退级暂以 `#if ANDROID return false;` fail-closed 保留身份与存档保护。
  - `il2cpp/PatchEconomy_Shops.cs`：一手反汇编双版 ARM64 `libil2cpp.so` 确认 `ShopPlanner.Start` 为 4 字节尾调用（`b ShopPlanner.InitializeShopTypePrefabPairs`），直接 detour 会覆写后继函数序言；改为在 `#if ANDROID` 下由 `InitializeShopTypePrefabPairs` Postfix 幂等触发 `PatchRoles_Castle.RetryWorldShopsAfterPlannerStart(__instance)`，绝不注册 `ShopPlanner_Start_WorldShopRetry_Patch`（且零修改 #472 拥有的 `PatchRoles_Castle.cs`）。
  - `il2cpp/PatchRoles_World.cs`：`#if ANDROID` 改用 `World.GroundCollider` 计算左右界（规避 IL2CPP `Sided<float>` `worldBounds` 封送垃圾值）并调用原生 3 参 `Physics2D.OverlapArea(checkMin, checkMax, notGrassableMask)`；PC (`#else`) 不变。
  - `il2cpp/PatchRoles_Ninja.cs`（回应 Astra 独立审查 P1）：在 `EnsureRuntimePools` 与 `EnsurePool` 两处写入入口补充 `#if ANDROID if (!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(poolManager)) return; #endif`，防止 `Holder.InitializeTagCharacterPairs` 早于 `PoolManager.InitPools` 向 `cachedPools` 写池导致原生 `PoolManager.OnLevelLoaded` 跳过全部原生池初始化（双版 RVA `0x24DBD58` / `0x2B787D8` 已核验）。
  - `android/OhMyMods.AndroidProbe.csproj` & `android/Patch_ProfessionCombatHooks.cs` & `android/PatchAndroid_ProfessionPoolLifecycle.cs` & `android/Probe.cs`：链接 13 份共享源码；显式注册 **30** 个全版本 Harmony owner（34 项 owner-target、31 个不同原生方法；Android 2.4.5 总计 `218 -> 248`，2.4.0 `209 -> 239`；明确不注册 `ShopPlanner_Start_WorldShopRetry_Patch` 与依赖裁剪 `excludeLayers` 的桌面版 `ArrowAttack_BestShotInternal_CrossbowmanLowTrajectory_Patch`）；`RegisterPreparedPools` 补充幂等调用 `PatchRoles_Castle.ReRegisterModPools()` 与希腊 `Peasant` 池保障；`gameplay_features` 追加 7 项 M2-E1 标签。
  - `android/tests/Program.cs`：更新 248/239 计数、`expectedTargets: 3` 支持、全部 30 个新 owner 核验、细化 `PatchWorld_OptionalVegetation` 禁用 `TryStartFxFade` 断言，并新增 ARM64 `ShopPlanner.Start` 禁挂、`IgnoreLayerCollision` / `get_worldBounds` 禁引用、`RegisterPreparedPools -> ReRegisterModPools` 以及 `PatchRoles_Ninja -> CanRegisterCustomPools` 全部 IL 护栏。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a26396-8498-7f22-a7f7-85db416966af`，经 `turn_context` 核验）；Operator 逐行复核 diff 并回退 `csproj` 中非必要的 `2.4.8` 别名。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a263a2-6093-7c22-90ba-228e285bb4a4`，经 `turn_context` 核验），命中 1 项真实 P1（`PatchRoles_Ninja` 缺少 `CanRegisterCustomPools` 门控可致 `PoolManager.OnLevelLoaded` 跳过原生 `InitPools`），同时独立反汇编核验 30 个 owner / 31 个方法全部单槽且最短函数体 24 字节、双版 `ShopPlanner.Start` 均为 4 字节跳转、3 参 `OverlapArea` 命中保留 `OverlapBox_Internal`、其余防线/图腾/拆建/登船/商店逻辑无额外 P0/P1。Operator 立即在 `PatchRoles_Ninja.cs` 与 `AdapterTests` 完成精准修补并全量重验。
- **独立验证结果（修补后基于 `e8ad365`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `08381da5696fe674df8f6baa640069ab6f707155645d11a326f991a153a6cdee`）与 `2.4.0`（SHA-256 `c2b3c9238b8ab7a70acdee6a09f1d475f1b92a7a581d8672367defe67d94f5fe`）均 **0 Error、仅基线既有 2 警告**（`HeavyShieldBanner._nextActivation` CS0169、`FarmMailboxRuntime.ScaleMultiplierProvider` CS0649；零新增告警）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`2039/0`**、2.4.0 **`2032/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（`NoDeploy=true`）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享策略与回归测试全绿：`world-shop-plan` PC / Android 2.4.0 / Android 2.4.5 各 `16/0`、`shieldwall-totem` 三路各 `24/0`、`wall-scatter-resume` `45/0`、`musketeer-identity` `728/0`、`musketeer-native-save-pipeline` `258/0`、`anubis-flail` `8/0`、`archer-night-band` `47/0`、`samurai-night-formation` `24/0`、`samurai-retreat` `43/0`、`expedition-follow` `201/0`（注：`tests/shop-cleanup` 在基线未改动 Castle fixture 接口上存在既有 7 项编译错，本次未改动相关接口）。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、共享策略与回归测试及 `gpt-6.2-astra` 独立红队审查与 P1 修补；PR [#483](https://github.com/baisiqi6/ohmymods/pull/483) 已 squash 合入 `release/v9.5.13` @ `3aa509e`（worktree 与分支已清理，并已 FYI 同步总控与 `#482`），平板因 Type-C 暂拔待插回后与 M2-E2 合并热替换连测。

### M2-E2（死地/中世纪/北欧能力 + 武士 6 文件 + 赛伯拉斯亡灵小队 4 钩子）进展（2026-12-11，基于 `3aa509e`）
- **实现分支与 worktree**：`feat/android-245-m2e2-hero-powers-samurai`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2e2`，`--base release/v9.5.13`，零触碰并行 PC PR #470/#471/#472/#474/#482 拥有文件）。
- **核心改动（10 个代码/测试文件 + 本计划文档）**：
  - `il2cpp/PatchRoles_DeadlandsPowers.cs`：`#if ANDROID` 规避双版 `libunity.so` 裁剪的 `UnityEngine.Animator::get_speed_Injected`（保留原生 `set_speed_Injected` 与 `GetAnimatorStateInfo_Injected`），以观察者 `Boosting` / `OriginalSpeed` / `BoostedSpeed` 及 `Time.timeScale <= 0f` 驱动 2× 攻速加速与安全恢复；PC (`#else`) 逐字不变。
  - `il2cpp/PatchRoles_MedievalNorsePowers.cs`：`#if ANDROID` 在 `EnsureArcBuilt` 跳过双版裁剪的 `LineRenderer` 6 项配置 ICall 与 `Shader.Find("Sprites/Default")` 并记一次说明日志，同步将仅桌面使用的 `KnightWindArcBehaviour` / `_arcFallbackMaterial` 收到 `#if !ANDROID` 实现零告警；中世纪 1.5× 斩距与命中盒、北欧护盾与增益全部生效。
  - `il2cpp/SamuraiChoreoMotion.cs`：`#if ANDROID` 将裁剪的 `Physics2D.OverlapCapsuleNonAlloc` 改为原生编译 `Physics2D.OverlapBox(center, size, angle, filter, buffer)`（`OverlapBoxArray_Internal_Injected`），移除裁剪的 `Rigidbody2D.simulated`、`Animator.HasState`、`TrailRenderer.{emitting,positionCount,widthMultiplier}`；`LandSlashPose` 经 Operator 自动剥离 ICall 扫描排雷，改用原生编译 `animator.GetAnimatorStateInfo(0, StateInfoIndex.NextState, out ...)` 替代裁剪的 `GetNextAnimatorStateInfo`。
  - `il2cpp/SamuraiDashVisuals.cs`：`#if ANDROID` 跳过裁剪的 `GetPixels32` / `Graphics.Blit` / `RenderTexture` / `ReadPixels` / `Shader.Find` / `SpriteRenderer.flipY` / `TrailRenderer.{emitting,positionCount}`，改为基于原生编译 `Material(source.sharedMaterial)` + `_Overlay` + `_Flash` + `EnableKeyword("FLASH_ON")` 的闪白残影方案；并回应 Astra 独立审查 P1，改为每名武士 `OwnerState` 仅创建 1 份共享 `FlashMaterial` 供 9 个渲染器复用，并在 `Build` 失败、`Remove`、`ClearAll` 中以 `try/finally` 对称销毁，彻底杜绝原生材质泄漏。
  - `il2cpp/PatchWorld_DefenseSpacing.cs` & `il2cpp/WorldEntityRegistry.cs`：恢复 Android 上的 `SamuraiRetreatSpeed.Adjust`、`PatchRoles_SamuraiNightFormation.TryTakeRedirect` 与 `PatchRoles_SamuraiPowerDash.OnKnightObserved = ObserveKnight`。
  - `android/OhMyMods.AndroidProbe.csproj`、`android/Patch_ProfessionCombatHooks.cs`、`android/Probe.cs`：链接 7 份共享源码（`PatchRoles_DeadlandsPowers.cs` 与 `PatchDivine_GhostSquads.cs` 已在先前链接）；显式注册 **31** 个全版本 Harmony owner（12 死地 + 10 中世纪/北欧 + 5 武士 + 4 赛伯拉斯亡灵小队，对应 25 个不同双版原生目标，每项 `expectedTargets: 1`；Android 2.4.5 总计 `248 -> 279`，2.4.0 `239 -> 270`）；`Probe.OnInitializeMelon` 预热 `SamuraiChoreoMotion` / `SamuraiDashVisuals` 驱动注册，`OnDeinitializeMelon` 对称调用 `SamuraiDashVisuals.ClearAll()`，`gameplay_features` 追加 4 项标签。
  - `android/tests/Program.cs`：更新 279/270 计数、验证全部 31 个新 owner / `WorldEntityRegistry` 武士观察接线 / `Probe` 预热与清理接线，并在 `CheckHeroicBiomeICalls` 锁定全部剥离 ICall（含 `Animator.get_speed`、`GetNextAnimatorStateInfo`、`HasState`、`LineRenderer.*`、`Shader.Find`、`OverlapCapsuleNonAlloc`、`GetPixels32`/`Blit`/`RenderTexture`/`ReadPixels`/`flipY`、`Rigidbody2D.simulated`、`TrailRenderer.*`）及 Android `FlashMaterial` 共享+销毁生命周期 IL 断言。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a263b6-c9d0-7750-8555-707d95bc1e75`，经 `turn_context` 核验）；Operator 逐行复核 diff 并以自动 UnityEngine ICall 扫描器排掉 1 处剥离 `GetNextAnimatorStateInfo`。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a263c4-b870-7b11-bd99-7bad3e6be154`，经 `turn_context` 核验），独立反汇编核验全部 31 个 owner / 25 个双版原生目标唯一且最短函数体 48 字节、全部 69 项 traced Unity ICall 在双版 `libunity.so` 均存在且代码引用、全部 6 份共享源码在桌面 2.4.0/2.5.1 预处理逐字等价于 `3aa509e`；命中 1 项真实 P1（Android 端 `SamuraiDashVisuals` 每武士克隆 9 份独立材质且清理未销毁），Operator 立即改为单共享 `FlashMaterial` + 全路径对称销毁并补 IL 断言重验。
- **独立验证结果（修补后基于 `3aa509e`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `f867a0ff9dd5e3681ae831fede995cb5204915cb42422447cd361aa1a9c7a4e0`）与 `2.4.0`（SHA-256 `68187f629d7ec0b2ed0795fe7ef840312b52c07be7690dfb5038386f13a1ec72`）均 **0 Error、仅基线既有 2 警告**（`HeavyShieldBanner._nextActivation` CS0169、`FarmMailboxRuntime.ScaleMultiplierProvider` CS0649；零新增告警）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`2134/0`**、2.4.0 **`2127/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（`NoDeploy=true`）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享 M2-E2 回归测试全绿：`knight-powers` `32/0`、`samurai-visuals` `36/0`、`samurai-night-formation` `24/0`、`samurai-motion` `116/0`、`samurai-diagnostics` `9/0`、`samurai-retreat` `43/0`、`ghost-squads-pool` `6/0`、`archer-night-band` `47/0`、`expedition-follow` `201/0`。
  - 自动剥离 ICall 扫描：2.4.5 106/106 全部原生（0 非原生）；2.4.0 103/104 原生 + 纯值类型字段 `AnimatorStateInfo.get_fullPathHash`（0 缺失 DelegateField）。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、9 套共享回归、全量 Unity ICall 扫描及 `gpt-6.2-astra` 独立红队审查与 P1 修补；PR [#486](https://github.com/baisiqi6/ohmymods/pull/486) 已 squash 合入 `release/v9.5.13` @ `78dbb85`（worktree 与分支已清理），真机热替换与连测待平板 Type-C 插回后一并实机验证。

### M2-F1（跨世界坐骑 + 扩展岛 + 坐骑岛宝石箱 + 地图自定义图标）进展（2026-12-11，基于 `78dbb85`）
- **实现分支与 worktree**：`feat/android-245-m2f1-world-features`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2f1`，`--base release/v9.5.13`，零触碰并行 PC PR #484/#485 拥有文件）。
- **核心改动（21 个代码/测试文件 + 本计划文档）**：
  - `android/OhMyMods.AndroidProbe.csproj`：链接全部 **35** 份耦合共享源码（`CrossWorldMount*` 4 + `ExtensionIsland*` 9 + `MountIsland*` 16 + `Map*` 6）；内嵌全部 **5** 张地图 PNG（`KingdomEnhancedMod.KEM_Map{ExtensionIsland,ExtensionIslandCrescent,RainbowPony,SantaReindeer,Spookyhorse}.png`）；新增必需外部引用 `Il2CppInterop.Common.dll` 与 `UnityEngine.AudioModule.dll`。
  - `il2cpp/PatchExtensionIsland_Progression.cs`：`#if ANDROID` 改用 `MelonLoader.NativeUtils.NativeHook<UnlockNextLandNative>` 替换桌面 `BepInEx.Unity.IL2CPP.Hook.INativeDetour` 挂载 `CampaignSaveData.UnlockNextLand()`（ARM64 8B `Nullable<int>` 单寄存器返回与 `ulong` 逐位一致；RVA `0x2BDC210` 独槽 `464B`）；以静态 `_callback` 强根防 GC 回收反向 P/Invoke 委托，校验 `detour.IsHooked && detour.Trampoline != null` 失败回退 `Detach()` 并 fail-closed，`InvokeOriginal` 兼读 `_original ?? _detour?.Trampoline`；PC (`#else`) 逐字不变。
  - `il2cpp/PatchExtensionIsland_Runtime.cs` & `il2cpp/PatchExtensionIsland_MapResult.cs`：`#if !ANDROID` 隔离 2 处尚未移植的 `PalaceLand12Runtime` 检查（`ConfigGet`/`DefeatGreed`）；`MapResult` 在 `#if ANDROID` 引入 `Il2CppCoatsink.Common`（与 `Patch_MountIslandNativeResult.cs` 一致）。
  - `il2cpp/CrossWorldMountDependencies.cs` & `android/PatchAndroid_ProfessionPoolLifecycle.cs`：`EnsureRegisteredPool` 入口在 `#if ANDROID` 加 `AndroidProfessionPoolLifecycle.CanRegisterCustomPools(poolManager)` 写入门，防止原生 `PoolManager.InitPools` 前写入 `cachedPools`；`RegisterPreparedPools` 幂等调用 `CrossWorldMountDependencies.OnPoolsRebuilt()`，保证不论 Harmony Postfix 顺序都能在 `InitPools` 后补齐跨世界坐骑技能同步池。
  - `il2cpp/MapCustomIconAssets.cs`、`il2cpp/MapExtensionIslandArt.cs`、`il2cpp/MapMountIcons.cs`：将双版 `libunity.so` 裁剪的 `Texture2D.GetPixels32`（2 处）替换为已验证的 `AndroidTexturePixels.ReadOwnedPng`；经 Operator 全量传递式精确重载 ICall 扫描抓出并修复 `MapMountIcons.cs` 中双版裁剪的 `Transform.InverseTransformVector`（4 处，改为数学等价的原生 `parent.InverseTransformPoint(parent.position + worldVector)`）与 `Canvas.pixelRect`（4 处，改为原生 `worldCamera.pixelRect` / `renderingDisplaySize` / `Screen` 组合），零功能失真、PC (`#else`) 逐字不变。
  - `il2cpp/MountIslandGemRewardState.cs`、`il2cpp/MountIslandGemRewards.cs`、`il2cpp/MountIslandGemRewards.Hooks.cs`、`il2cpp/Patch_MusketeerNativeSave.cs`、`android/Probe.cs`：解禁 Android 坐骑岛一次性宝石箱与 `MusketeerNativeSave.GatePayload -> CanWriteNativePayload` 写盘校验门；`Probe.OnUpdate` 驱动 `MountIslandGemRewards.Tick()`，`Probe.OnDeinitializeMelon` 与 `ProbeTicker.OnDestroy` 对称调用 `MountIslandGemRewards.Clear()`，`gameplay_features` 追加 `cross_world_mounts,extension_island,mount_island,map_custom_icons`。
  - `android/Patch_ProfessionCombatHooks.cs`：显式追加 **38** 个全版本 Harmony owner（对应 36 个双版唯一非零方法，每项 `expectedTargets: 1`；Android 2.4.5 总计 `279 -> 317`，2.4.0 `270 -> 308`）。
  - `android/MobilePlayerConfig.cs` & `android/MobileWorldMenu.cs`：新增第 **73** 项真实配置 `CrossWorldMountsEnabled`（默认 `false`，与桌面 `ModConfig.cs:201` 一致）、`ToggleCrossWorldMounts()` 与 `ANDROID_SETTINGS_READY` `crossWorldMounts=` 字段，并在悬浮窗「世界」页新增「跨世界坐骑」开关行。
  - `android/tests/`：更新 73 项配置计数、世界页冻结哈希、`317/308` owner 计数与全部 38 个新 owner 核验，并新增 `CheckM2F1Artifact` 锁定 5 张 PNG 资源、`CanRegisterCustomPools`/`OnPoolsRebuilt` 池护栏、`ReadOwnedPng` 及禁引用 `GetPixels32`/`InverseTransformVector`/`Canvas.get_pixelRect`、`NativeHook<UnlockNextLandNative>` 与零 `BepInEx` 引用、`MountIslandGemRewards` Tick/Clear/CanWriteNativePayload 全链路。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a263e0-9757-7cf1-bb75-b70c1328a852`，经 `turn_context` 核验）；Operator 逐行复核 diff 并经传递式 ICall 扫描器额外排掉 `MapMountIcons.cs` 的 `Transform.InverseTransformVector` 与 `Canvas.pixelRect` 两项裁剪 ICall 并加锁测试。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a263ef-9191-7911-abe0-45815b0cf54a`，经 `turn_context` 核验），**`APPROVE` — 无 P0/P1**；独立核验双版 interop 目标与 `bool __runOriginal` 兼容、`UnlockNextLand` ARM64 8 字节返回约定、池写入门与双 Postfix 顺序收口、35 源码/38 owner/5 PNG/73 配置与默认 `false` 一致性。
- **独立验证结果（基于 `78dbb85`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `325da1c11b90c14ae1b6713bb0e385918c9961cc1d567c36210ef4481cc10210`）与 `2.4.0`（SHA-256 `8317fc767af17e119e694f5cf4f13be91fd5ef88b75e82e6147946971eda9c4e`）均 **0 Error、仅基线既有 2 警告**（`HeavyShieldBanner._nextActivation` CS0169、`FarmMailboxRuntime.ScaleMultiplierProvider` CS0649；零新增告警）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`2236/0`**、2.4.0 **`2229/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`27 passed / 0 failed / 222 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（`NoDeploy=true`）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 全量传递式精确重载 UnityEngine ICall 扫描：Android 2.4.5 `149` 引用（`135` Native + `14` PureManaged，**`0` 裁剪**）、Android 2.4.0 `148` 引用（`134` Native + `14` PureManaged，**`0` 裁剪**）。
  - 共享 M2-F1 回归测试：7 套可运行套件全部 0 失败（`map-island-art-variants` `96/0`、`mount-island-gems` `78/0`、`mount-island-map-result` `22/0`、`mount-island-transition` `17/0`、`mount-map-compact` `127/0`、`native-map-icons` `546/0`、`native-map-shore-art` `101/0`）；`native-map-runtime`（`1040` 检查 `39` 失败）与 `cross-world-mounts*` 等 7 套 CS0246 经对照干净主仓库证实为既有基线问题，无回归。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、共享回归、全量传递式 ICall 扫描及 `gpt-6.2-astra` 独立红队审查（`APPROVE`）；PR [#487](https://github.com/baisiqi6/ohmymods/pull/487) 已 squash 合入 `release/v9.5.13` @ `8428d6b`（worktree 与分支已清理），真机热替换与连测待平板 Type-C 插回后一并实机验证。

### M2-F2（宠物/狗/隐士自动找回 + 静态字体 BestFit + 2.4.5 跨世界标枪手 & 埃及骑士阿努比斯护卫）进展（2026-12-11，基于 `8428d6b`）
- **实现分支与 worktree**：`feat/android-245-m2f2-recall-egypt-roles`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2f2`，`--base release/v9.5.13`，零触碰并行 PC PR #470/#471 拥有文件）。
- **核心改动（15 个代码/测试文件 + 本计划文档）**：
  - **宠物/狗/隐士自动找回（双版本 2.4.5 & 2.4.0）**：`android/OhMyMods.AndroidProbe.csproj` 链接 `PatchRoles_DogRecall.cs`；`il2cpp/PatchRoles_PetGuard.cs` 解禁 Android 召回全链路（保留 pool-before-parenting 场景守卫与 `Il2CppFastRead` 路径），并在 `KTC_GAME_248 || KTC_GAME_250` 纳入埃及爆破隐士 `HermitType.Demolisher` 及数组越界保护；`android/MobilePlayerMenu.cs` 去掉「自动找回尚待接入」并同步 `android/MobilePlayerConfig.cs` / `android/Probe.cs` `recovery=true` 日志；更新 `android/tests/pet-protection/` 补齐真实被抓狗/隐士召回与延后重试单测。
  - **静态字体 BestFit 根因修复（双版本 2.4.5 & 2.4.0）**：链接 `StaticBestFitPolicy.cs` 与 `PatchFont_StaticBestFit.cs`，注册 `Text.set_font` / `Text.set_resizeTextForBestFit` / `Text.OnEnable` 3 个全版本 Harmony owner（`Font.get_dynamic` 双版原生存在）。
  - **跨世界埃及标枪手与商店（Android 2.4.5 `KTC_GAME_248` + PC `KTC_GAME_250`）**：链接 `PatchRoles_Javelin.cs`；将 `PatchRoles_Javelin.cs`、`WorldShopPlan.cs`、`PatchRoles_Castle.cs` 条件由 `KTC_GAME_250 && !ANDROID` 扩为 `KTC_GAME_250 || (ANDROID && KTC_GAME_248)`；在 `PatchRoles_Javelin.EnsureSyncedPool` 加 `AndroidProfessionPoolLifecycle.CanRegisterCustomPools` 护栏；在 `Patch_ProfessionCombatHooks.cs` 注册 `Boat_JavelinCapacity_Patch`（`expectedTargets: 1`，与 `PatchWorld_BoatCapacity` 写不同容量字段零冲突）；同步扩展 `tests/world-shop-plan/Program.cs`。
  - **埃及骑士常驻阿努比斯连枷护卫（Android 2.4.5 `KTC_GAME_248` + PC）**：链接 `PatchRoles_EgyptKnightSquad.cs`；在 `PatchRoles_EgyptKnightSquad.cs`、`PatchRoles_Castle.cs`、`PatchRoles_KnightStyle.cs` 放开 `ANDROID && (KTC_GAME_248 || KTC_GAME_250)`，`RoleScaleRuntime.Track(ghost)` 保持 `#if !ANDROID`，`EnsureEgyptKnightSquadPool` 加 `CanRegisterCustomPools` 护栏，在 `Patch_ProfessionCombatHooks.cs` 注册 `PatchRoles_EgyptKnightSquad+Hooks`（`expectedTargets: 18` 独立原生方法，经 `0Harmony.dll` `PatchWithAttributes` 核实）。
  - **Owner 计数与测试锁定**：Android 2.4.5 总计 `317 -> 323` owner、Android 2.4.0 `308 -> 312` owner；`android/tests/Program.cs` 更新上述 3 项冻结哈希、PetGuard 召回断言，并新增 `CheckM2F2Artifact` 锁定版本门控、`CanRegisterCustomPools` 池护栏、Castle/KnightStyle 接线及零 `RoleScaleRuntime` 引用。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a26403-5699-7fe1-aba7-02baf48307ab`，经 `turn_context` 核验）；Operator 逐行复核 diff 并补齐 `MobilePlayerConfig.TogglePetGuard` 日志 `recovery=true` 一致性。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a2640c-542f-7ec2-8ca8-ec81b6fde897`，经 `turn_context` 核验），**`APPROVE` — 无 P0/P1**；独立核验 323/312 owner、18 个埃及护卫方法、双池写入口 `CanRegisterCustomPools` 与双 Postfix 序、两处船钩字段隔离、`IGhostHolder` 3 方法与 LemonLoader 接口注入 API、字体 ICall 与 2.4.5/2.4.0 `Demolisher` 条件编译。
- **独立验证结果（基于 `8428d6b`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `ab3d06efaa32f1650245547d4d788804eb5b439854610eeeffde391e7e5ebb80`）与 `2.4.0`（SHA-256 `ee1469592a6b28acc2309c362c8eadba25faa752406c74928c75e2da4cb49530`）均 **0 Error、仅基线既有 2 警告**（`CS0169`/`CS0649`）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`2260/0`**、2.4.0 **`2245/0`**，`PetProtectionTests` (**`31 passed / 0 failed / 281 checks`**)，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（隔离插件目录）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享 M2-F2 回归全绿：`pet-guard` `32/0`（154 checks）、`HermitPickupPolicyRegression` `24/0`、`cross-world-javelin` `50/0`、`egypt-knight-squad` 默认与 `KTC_GAME_248` 双模式均 `10/0`、`world-shop-plan` 四路（PC / PC 2.5.0 / Android 2.4.0 / Android 2.4.5）均 `28/0`。
  - 全量传递式精确重载 UnityEngine ICall 扫描：Android 2.4.5 `35` 引用（`32` Native + `3` PureManaged，**`0` 裁剪**）、Android 2.4.0 `14` 引用（`14` Native，**`0` 裁剪**）。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、共享回归、全量传递式 ICall 扫描及 `gpt-6.2-astra` 独立红队审查（`APPROVE`）；PR [#489](https://github.com/baisiqi6/ohmymods/pull/489) 已 squash 合入 `release/v9.5.13` @ `5d312ac`（worktree 与分支已清理），真机热替换与连测待平板 Type-C 插回后一并实机验证。

### M2-F3（接回上游 PR #488 重盾 Stealer 双钩子）进展（2026-12-11，基于 `5d312ac`）
- **实现分支与 worktree**：`feat/android-245-heavyshield-stealer-hooks`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-shield-stealer`，`--base release/v9.5.13`，零触碰并行 PC PR #470 拥有文件）。
- **核心改动（3 个代码/测试文件 + 本计划文档）**：
  - `il2cpp/HeavyShieldNativeHooks.cs`：移除 `HeavyShieldStealerIntent`（`CrownStealer.TryDamage(Damageable)`）与 `HeavyShieldStealerTrigger`（`CrownStealer.OnTriggerEnter2D(Collider2D)`）外层 `#if !ANDROID` 守卫；双版 Android interop 均存在唯一且独槽的原生目标（2.4.5 `TryDamage` RVA `0x2E65908` `0x90B` `sharers=1`、`OnTriggerEnter2D` RVA `0x2E65998` `0x2EC` `sharers=1`），桌面 2.4.0/2.5.1 预处理结果零变化。
  - `android/Patch_ProfessionCombatHooks.cs`：将 `HeavyShieldStealerIntent` 与 `HeavyShieldStealerTrigger` 加入全版本显式 Harmony 注册列表（各 `expectedTargets: 1`；Android 2.4.5 总计 `323 -> 325` owner、Android 2.4.0 `312 -> 314` owner；与 `HeavyShieldNativeHooks.Installed` 8/6 项精准对齐）。
  - `android/tests/Program.cs`：更新 `325/314` owner 计数与两项新 owner 注册断言。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a26419-0ba1-73f2-abd7-17fac9474905`，经 `turn_context` 核验）；Operator 逐行复核 diff。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a2641d-29f6-7a50-b862-a4d0aba2a8d5`，经 `turn_context` 核验），**`APPROVE` — 无 P0/P1**；独立核验双版 `CrownStealer` 目标唯一且无原生地址折叠、`Installed` 与 `325/314` 注册精准对齐、零新增裁剪 ICall、桌面零退化。
- **独立验证结果（基于 `5d312ac`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `0bde2dad4a7d8d29d5b8e3b9d86fa0b48a1b75b8e2bfbc44ebad988227f4c64f`）与 `2.4.0`（SHA-256 `321aaca1f4aaebdb18364aa804af48db470ccb6de74ea9c048734d2f965640b0`）均 **0 Error、仅基线既有 2 警告**（`CS0169`/`CS0649`）。
  - Android `AdapterTests`：2.4.5 **`2264/0`**、2.4.0 **`2249/0`**。
  - 桌面不退化纯编译（隔离插件目录）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享重盾运行时回归：`tests/heavy-shield-runtime/RuntimeTests.csproj` **2040 断言、82 反例断言、0 失败**。
  - 精确重载传递式 ICall 扫描（`HeavyShield*`）：Android 2.4.5 `41/41`（0 裁剪）、Android 2.4.0 `40/40`（0 裁剪）。
- **验证边界声明**：本批完成双端编译、`AdapterTests`、重盾运行时回归、传递式 ICall 扫描与 Astra 独立审查（`APPROVE`）；PR [#490](https://github.com/baisiqi6/ohmymods/pull/490) 已 squash 合入 `release/v9.5.13` @ `b08cd20`（worktree 与分支已清理）；M2-G 宫廷都城按用户要求暂缓。

### M2-F4（核心战斗与世界钩子收口：重盾跟旗 + 友好巨魔 B3 快路径 + 工匠交替举锤/带盾/拾取）进展（2026-12-11，基于 `f78c6d5`）
- **实现分支与 worktree**：`feat/android-245-m2f4-core-hooks`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2f4`，`--base release/v9.5.13`）。
- **预审确认无需触碰（已妥善处理）**：
  - `CrossbowmanBoltWallPierce`：Android 2.4.5 与 2.4.0 `libunity.so` 均无 `Collider2D.excludeLayers` ICall，现行 `#if ANDROID` `MonoBehaviour`（`HeroArcherWallPierce.Apply/Restore`）即正确实现。
  - `ShopPlanner_Start_WorldShopRetry_Patch`：ARM64 `ShopPlanner.Start` 为 4 字节 tail call，已由 `PatchEconomy_Shops.ShopPlanner_Initialize_AndroidRetry_Postfix` 接管（`AdapterTests` 锁定）。
  - `PatchPoolFix`：旧版桌面兜底，Android 已由 `AndroidProfessionPoolLifecycle` 从根因解决。
- **核心改动（11 个代码/测试/说明文件 + 本计划文档）**：
  - `il2cpp/Patch_HeavyShieldBanner.cs`：移除旧 `#if ANDROID`/`#if !ANDROID` 能力拒绝桩，在 Android 完整启用重盾卫跟旗阵型（`Tick`/`IsAssigned`/`TryGetOrder`/`Activated` + `ActivateObserver`/`DisableObserver`），同步消除既有 `CS0169 HeavyShieldBanner._nextActivation` 警告；桌面 2.4.0/2.5.1 预处理逐字不变。
  - `il2cpp/FriendlyTrollDisguise.cs`：将 `FriendlyTrollDisguisePresence` 及 `CanRuleOutFriendlies` 条件扩为 `#if BIE || ANDROID`（`FrameWatch` 仍仅 `#if !ANDROID && BIE`），在 `Prepare()` 补充 `IsTypeRegisteredInIl2Cpp` 去重与 `FindObjectsByType` 空安全检查。
  - `il2cpp/PatchRoles_Worker.cs` & `android/PatchAndroid_ProfessionPoolLifecycle.cs`：抽取 `WorkerPrefabPoolWarmup_Patch.EnsureAlternateWorkerPools(Holder)`，并在 `AndroidProfessionPoolLifecycle.RegisterPreparedPools` 于原生 `InitPools` 后补齐 `Worker`/`Worker_norselands` 双池；在 `Worker_OnEnable_Patch.OnEnable_Postfix` 将工匠体型缩放与 `ScaleRegistryHolder.Register` 守在 `#if ANDROID if (ModConfig.RoleScaleEnabled.Value)` 下，保持默认 `RoleScaleEnabled=false` 不改工匠体型，同时保证北境带盾、希腊工匠狂战工具拾取与交替举锤生效。
  - `android/Patch_ProfessionCombatHooks.cs` & `android/Probe.cs`：追加 **9** 个全版本单目标 Harmony owner（`HeavyShieldBanner+{ActivateObserver,DisableObserver}`、`FriendlyTrollDisguisePresence+AwakePatch`、`NpcShieldUser_Awake_Patch`、`NpcShieldUser_SetShieldEnabled_Patch`、`Worker_HammerPromotion_Toggle_Patch`、`WorkerPrefabPoolWarmup_Patch`、`Worker_OnEnable_Patch`、`NpcShieldUser_RPCRegistration_Patch`；Android 2.4.5 `325 -> 334`、2.4.0 `314 -> 323`；9 个目标在 2.4.5 `cpp2il-out` 均 `sharers=1` 且体长 `>=0xFC`）；`Probe.cs` `gameplay_features` 追加 `heavy_shield_banner,worker_shield_pickup`。
  - `android/tests/Program.cs` & `tests/heavy-shield-banner-platform/*`：更新 `334/323` 计数、9 项单目标与 IL 接线锁定（含 `RegisterPreparedPools -> EnsureAlternateWorkerPools`、`Worker_OnEnable_Patch -> RoleScaleEnabled`、`FriendlyTrollDisguisePresence` 存在）；将 `tests/heavy-shield-banner-platform` 更新为验证 Android 真实跟旗阵型、脏阵型 `Hold`、关闭清理与缺上下文 fail-closed（`22/0`）。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a2642f-924b-7380-b185-fbbec025a18f`，经 rollout `turn_context` 核验）；Operator 逐行复核 diff。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a2643a-5d81-7fc1-8944-5c163ae87860`，经 rollout `turn_context` 核验），**`APPROVE` — 无 P0/P1**；独立核验全部 9 个单目标（含 `Character.Promote(DroppableTool, IUnitController)` 精确重载）、334/323 注册表、双版 ICall 与 `RoleScaleEnabled=false` 保护。
- **独立验证结果（基于 `f78c6d5`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `41aef9dd5c7c3e5fa20e392c344613461f68eb838a94f2b7332cfe5580038d7d`）与 `2.4.0`（SHA-256 `0ab50460a07d67162c0d21a72130bdd81397179565383ad59bc2d4943a12d861`）均 **0 Error、仅剩 1 条基线既有警告**（`CS0649 FarmMailboxRuntime.ScaleMultiplierProvider`；原有 `CS0169` 已彻底消除）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`2293/0`**、2.4.0 **`2278/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`31 passed / 0 failed / 281 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（隔离插件目录）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享测试 8 套全绿：`heavy-shield-banner-platform` `22/0`、`heavy-shield-runtime` `2040/0`、`heavy-shield-banner-policy` `20/20 (279/0)`、`heavy-shield-block-fx` `83+158/0`、`friendly-troll-disguise` `49/0`、`greek-civilian-height` `23/0`、`native-scale-ownership` 0 失败、`native-scale-timing` `39/0`。
  - 实编译产物精确重载传递式 ICall 扫描：Android 2.4.5 `39` 引用（`35` Native + `4` PureManaged，**`0` 裁剪**）、Android 2.4.0 `38` 引用（`34` Native + `4` PureManaged，**`0` 裁剪**）。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、8 套共享回归、实产物传递式 ICall 扫描与 Astra 独立审查（`APPROVE`）；PR [#494](https://github.com/baisiqi6/ohmymods/pull/494) 已 squash 合入 `release/v9.5.13` @ `1c3ec0c`（worktree 与分支已清理），并已在平板 `vivo PA2671`（Android 2.4.5 `code 25903`）热替换实机验证通过（M2-E1 + M2-E2 + M2-F1 + M2-F2 + M2-F3 + M2-F4 + `#470` 全量 334 钩子一次挂齐，埃及第 6 天昼夜循环/商店/图腾/防挤/穿墙/工匠拾取/自动存档/8 标签悬浮窗全程 `0 Error / 0 Exception`）。

### M2-H1（常驻人口 HUD 浮条 + 自动补给左右分侧目标 + 修复 `tests/android-pool-lifecycle` 测试桩）进展（2026-12-11，基于 `1c3ec0c`）
- **实现分支与 worktree**：`feat/android-245-m2h1-population-hud-sided-restock`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2h1`，`--base release/v9.5.13`）。
- **核心改动（16 个代码/测试文件 + 本计划文档）**：
  - **常驻人口 HUD 浮条**：新增 `android/PatchUI_MobilePopulationHud.cs`（双列被动 HUD：本岛 14 职业含标枪兵 + 骑士与 6 种风格/待识别 + 火药桶/希腊火弹药；按 `FloatLayout` 避让顶部日历与左上暂停/浮球，展开悬浮窗时自动隐藏；仅用双版原生编译 `GUIStyle`/`GUI.Label`，零 `GUI.depth`/`RectOffset`/`padding`/`margin`/`clipping`/`richText` 裁剪 ICall）；回应 Astra P1，按槽缓存 `GUIContent`（`CachedLabel`）消除稳态重绘期每帧 48～50 次 `ManagedStringToIl2Cpp` 字符串分配；`android/MobilePopulation.cs` 统一驱动 `PopulationCounts` + `SiegeAmmoCounts` 刷新并缓存展示文案，`android/MobileModPanel.cs` 主页与人口页均提供「常驻职业与骑士人数」开关（`ShowPopulationHud` 默认开启），`android/Probe.cs` `ProbeTicker.OnGUI` 接入 `MobilePopulation.DrawHud(Layout)`。
  - **自动补给左右分侧目标**：`il2cpp/PatchEconomy_AutoRestock.cs` 移除 6 处 `#if ANDROID` 分支，让 Android 与桌面共用同一 13 车道引擎（桌面预处理逐字不变）；`android/MobilePlayerConfig.cs` 新增 8 项左右目标（默认 15，`0..200`）+ `SidedTargetsMigrated` 一次性旧档迁移（总真实配置 `73 -> 83`）；`android/Patch_EconomyAutoRestockMenu.cs` 为忍者、狂战士、投石车火药桶、希腊火焰塔弹药 4 类显示「左目标」「右目标」（`0..200`，复用 `GetSummary(role, 0/1)`）。
  - **修复测试桩与全量测试锁定**：修复 `tests/android-pool-lifecycle/`（`Stubs.cs`/`Program.cs`）缺失的 `CrossWorldMountDependencies`/`PatchRoles_Castle`/`WorkerPrefabPoolWarmup_Patch` 等桩并逐一校验 `CanRegisterCustomPools` 写门（默认 `113/0`、`KTC_GAME_248` `126/0`）；在 `android/tests/` 原地更新 `AdapterTests.csproj`、`Program.cs`、`ProfessionPreferenceChecks.cs`、`EconomyMenuChecks.cs`、`WorldLayoutPreferenceChecks.cs`、`DivinePreferenceChecks.cs`（83 配置、迁移矩阵、`CachedLabel` 防分配锁、零裁剪 ICall 锁、13 车道 IL 锁）。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a26456-263e-7c92-ad05-806c687e4177`，经 rollout `turn_context` 核验）；Operator 逐行复核 diff、将 3 个测试夹具还原回原文件消除重复，并落地 Astra P1 `CachedLabel` 修复与 IL 断言。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a26467-41f4-7ff3-9907-1c437a61c7c8`，经 rollout `turn_context` 核验），命中 1 项真实 P1（`PatchUI_MobilePopulationHud.DrawLabel` 传 `string` 导致稳态每重绘帧 48～50 次 IL2CPP UTF16 字符串分配）；Operator 已在 `PatchUI_MobilePopulationHud.cs` 补齐 `CachedLabel` 复用单份 `GUIContent` 并在 `AdapterTests` 加锁重验。
- **独立验证结果（修补后基于 `1c3ec0c`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `a1abce220dcc667998b48f539777294879ef5ee8267cc08b711d555811aa59ef`）与 `2.4.0`（SHA-256 `9c5b91880257f1c50925f95bce3589d10a6f64bf58a2390160d5100ddfba6012`）均 **0 Error、仅剩 1 条基线既有警告**（`CS0649 FarmMailboxRuntime.ScaleMultiplierProvider`）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`2444/0`**、2.4.0 **`2429/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`31 passed / 0 failed / 281 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（隔离插件目录）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - `tests/android-pool-lifecycle` 修复并全绿（默认 `113/0`、`KTC_GAME_248` `126/0`）；共享套件全绿（`AutoRestockTests` `168/0`、`CountTests` `88/0`、`population-hud/Regression` `47/0`、`SiegeAmmoTests` `37/0`、`CalendarTests` `95702/0`、`CalendarGemsHudTests` `66/0`）。
  - 实编译产物精确重载传递式 ICall 扫描：Android 2.4.5 `83/83`（`79` Native + `4` PureManaged，**`0` 裁剪**）、Android 2.4.0 `83/83`（`79` Native + `4` PureManaged，**`0` 裁剪**）。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、`android-pool-lifecycle` 双模式与 6 套共享回归、实产物传递式 ICall 扫描及 Astra 独立审查 + P1 修补；PR [#495](https://github.com/baisiqi6/ohmymods/pull/495) 已 squash 合入 `release/v9.5.13` @ `f0e5b08`（worktree 与分支已清理），并已在平板 `vivo PA2671`（Android 2.4.5 `code 25903`）热替换实机视觉验收通过（常驻双列人口 HUD 14 职业+骑士风格+弹药与实机弩手重算清晰不遮挡、主页开关与自动补给左右分侧目标控件完整可用、全程 `0 Error / 0 Exception`）。

### M2-H2（高频实体 Update 合并调度 `EntityUpdateDispatch` + 重盾原生零分配键读取 `HeavyShieldNativeKeyReader`）进展（2026-12-11，基于 `f0e5b08`）
- **实现分支与 worktree**：`feat/android-245-m2h2-entity-dispatch-native-key`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2h2`，`--base release/v9.5.13`）。
- **核心改动（14 个代码/测试文件 + 本计划文档）**：
  - **`EntityUpdateDispatch` 合并高频 Update + 按需 `Mover.Update`**：`android/OhMyMods.AndroidProbe.csproj` 接入 `il2cpp/EntityUpdateDispatch.cs`；在 `il2cpp/EntityUpdateDispatch.cs` 开启 `#if BIE || ANDROID`（含 `using Harmony = HarmonyLib.Harmony;`，`FrameWatch` 仍仅 `#if !ANDROID && BIE`）；同步在 7 个消费文件（`PatchRoles_DeadlandsPowers.cs`、`PatchRoles_GreekFire.cs`、`PatchRoles_MedievalNorsePowers.cs`、`PatchRoles_SamuraiPowerDash.cs`、`SamuraiChoreoMotion.cs`、`SquadFollowGuard.cs`、`PatchArcher_Options.cs`）退役 8 个独立 Android `Knight.Update`/`Archer.Update`/`Mover.Update` 补丁，启用 `ActiveDeadlandsKnights`、`PatchArcher_Options.UpdateCache`、`Il2CppFastRead.BehaviourEnabled`/`HagletStarted` 与 `EntityUpdateDispatch.NotifyMoverDemand()`；`android/Patch_ProfessionCombatHooks.cs` 将 8 个独立 Update owner 替换为 3 个统一 owner（`EntityUpdateDispatch+{MoverWorldBoundary,KnightUpdate,ArcherUpdate}`，各 `expectedTargets=1`；总计 Android 2.4.5 `334 -> 329`、Android 2.4.0 `323 -> 318`），启动期 `Mover.Update` 零 trampoline。
  - **回应 Astra 2 项 P1 修复 LemonLoader `Mover.Update` 生命周期**：经反编译 LemonLoader `Il2CppInterop.HarmonySupport.dll` 核实，其 `Il2CppDetourMethodPatcher.DetourTo` 每次 `Patch`/`Unpatch` 均向静态 `DelegateCache` 与 `DetourCache` 追加未释放项（含 `new MonoMod.RuntimeDetour.Detour`），且 `MelonBase.UnregisterInstance` 在 `OnDeinitializeMelon` 后调用 `HarmonyInstance.UnpatchSelf()` 但保留静态字段。Android 侧改为在 `MoverWorldBoundary.Postfix` 仅清理 `PatchArcher_Options.ClearUpdateCaches()`、不反复 `Unpatch`/`ReleaseEmptyIl2CppDetour`（每轮活跃生命周期至多按需挂一次 `Mover.Update`，消除跨岛/读档缓存累积）；同时新增 `#if ANDROID EntityUpdateDispatch.ResetForDeinitialize()`，由 `Probe.OnDeinitializeMelon()` 调用，并在 `EntityUpdateDispatch.Initialize` 末尾调用 `NotifyMoverDemand()` 保证同进程重注册时无缝恢复；桌面预处理语义与 `f0e5b08` 完全一致。
  - **`HeavyShieldNativeKeyReader` 原生零分配键读取**：`android/OhMyMods.AndroidProbe.csproj` 接入 `il2cpp/HeavyShieldNativeKeyReader.cs`；`il2cpp/HeavyShieldNativeKeyReader.cs` 补齐经四套实际 `Il2Cppmscorlib.dll` ``Dictionary`2..cctor`` `GetIl2CppMethodByToken` 字面量逐一核验的 exact token 分支（Android 2.4.5 **`100675994`** `0x0600319A`、Android 2.4.0 **`100675946`** `0x0600316A`；Desktop 2.5.1 `100676116`、Desktop 2.4.0 `100676033` 保持不变）；`il2cpp/HeavyShieldPersistence.cs` 移除 Android 禁用分支；`android/Probe.cs` 在 `OnInitializeMelon()` 绑定主线程并初始化 `EntityUpdateDispatch`，在 `OnDeinitializeMelon()` 与 `ProbeTicker.OnDestroy()` 对称释放原生句柄，`gameplay_features` 追加 `entity_update_dispatch,heavy_shield_native_key`。
  - **测试锁定**：`android/tests/Program.cs` 更新 `329/318` 计数并新增 `CheckM2H2Artifact`，锁定精确 token（`100675994`/`100675946`）、8 个退役 owner 排除、3 个统一 owner 精确目标、启动期 `Mover.Update` 未急切挂钩、`OnDeinitializeMelon -> ResetForDeinitialize/ReleaseNativeResources`、`Initialize -> NotifyMoverDemand`，以及 Android `MoverWorldBoundary.Postfix` 仅清缓存不调 `Harmony.Unpatch` 且省略 `ReleaseEmptyIl2CppDetour`。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a26474-032d-7bf0-a273-7a0a376b1409`，经 rollout `turn_context` 核验）；Operator 逐行复核 diff、将 token 修正为四套 `Il2Cppmscorlib.dll` 实际运行时字面量，并落地 Astra 2 项 P1 修复与 IL 测试锁。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a26480-04a1-7c81-8e80-640e49e171ad`，经 rollout `turn_context` 核验），独立确认 3 统一 owner / 8 退役 patch 对称、四套 interop token（`100675994`/`100675946`/`100676116`/`100676033`）与 `HeavyShieldNativeKeyReader` 无 P0/P1、桌面有效代码与 `HEAD` 一致；命中 2 项 Android `Mover.Update` 生命周期真实 P1（LemonLoader `DetourTo` 反复 `Patch`/`Unpatch` 累积 `DelegateCache`/`DetourCache`；同进程注销重注册后 `_harmony`/`_moverInstalled` 静态残留），均已按上述最小改动彻底修复并复验全绿。
- **独立验证结果（修补后基于 `f0e5b08`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `7679f6c6610e3982beeb4cf2cb925f0725a2de65d827c80670b668c3ee6e86d6`）与 `2.4.0`（SHA-256 `9765c4be0be971a2675da7f7ce23251e06076a6668a4ce5b63afa0e5186a3a34`）均 **0 Error、仅剩 1 条基线既有警告**（`CS0649 FarmMailboxRuntime.ScaleMultiplierProvider`）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`2463/0`**、2.4.0 **`2448/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`31 passed / 0 failed / 281 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（隔离插件目录）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享回归 5 套全绿：`tests/font-performance/native-key` **`ALL PASS`（1000 次迭代 `delta=0` 零托管分配）**、`tests/heavy-shield-runtime` **`2040` 生产断言 + `82` 反例断言 / 0 失败**、`tests/knight-powers` **`32/0`**、`tests/samurai-motion` **`116/0`**、`tests/android-pool-lifecycle` **`113/0`**。
  - 实编译产物精确重载传递式 ICall 扫描：Android 2.4.5 **`77/77`**（`68` Native + `9` PureManaged，**`0` 裁剪**）、Android 2.4.0 **`74/74`**（`64` Native + `10` PureManaged，**`0` 裁剪**）。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、5 套共享回归、实产物传递式 ICall 扫描与 Astra 独立审查 + 2 项 P1 修补复验；PR [#496](https://github.com/baisiqi6/ohmymods/pull/496) 已 squash 合入 `release/v9.5.13` @ `0d6e9e5`（worktree 与分支已清理），并已在平板 `vivo PA2671`（Android 2.4.5 `code 25903`）完成热替换真机烟测通过（329 个 owner 一次挂齐、埃及第 8 天春季档位载入、启动期 `Mover.Update` 零急切挂钩、全程 `0 Mod Error / 0 Exception`）。

### M2-P（同步 PC Wave P1–P3 `b8a9c6f` 性能突破至 Android：4 路原始原生 ARM64 detour + Wave P3 共享精简）进展（2026-12-11，基于 `2e1dd70`）
- **实现分支与 worktree**：`feat/android-245-m2p-native-detours`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2p`，`--base release/v9.5.13`）。
- **PC Wave P1–P3 面向 Android 2.4.5/2.4.0 的二进制预审结论**：
  - **Wave P1（`PatchPerf_Physics2DTuner.cs` / Box2D 多线程调优）**：Android 2.4.5 与 2.4.0 的 `libunity.so` 均裁剪了全部 11 个依赖 ICall（`UnityEngine.Physics2D::{get,set}_jobOptions_Injected`/`autoSyncTransforms`/`velocityIterations`/`positionIterations` 与 `Unity.Jobs.LowLevel.Unsafe.JobsUtility::{get,set}_JobWorkerCount`/`get_JobWorkerMaximumCount`），且 Android `UnityEngine.Physics2DModule.dll` 无 `PhysicsJobOptions2D` 结构，原生不可用，保持 Windows 专用。
  - **Wave P3（`HeavyShieldRuntime` / `Patch_HeavyShieldRepair` / `PatchEconomy_BankAssistants` 热路径精简）**：已在 `b8a9c6f` 共享源码中直接对 Android 生效，本次经双版实产物精确重载传递式 ICall 扫描一并确认 `0` 裁剪。
  - **Wave P2（`NativeDetourHelper` + 4 路原始原生 detour + `Archer.OnDisable` 缓存边界）**：全部 5 个目标在 Android 2.4.5 `cpp2il-out` 均验证为 `sharers=1` 且体长 `>= 0x100`（`Mover.Update` `0x5A4`、`Archer.Update` `0x1C4`、`Archer.OnDisable` `0x464`、`Scanner.Refresh(bool)` `0x344`、`Troll.FindPriorityChargeTarget(ref GameObject)` `0x100`），两版 interop 签名与 LemonLoader `IL2CPP.il2cpp_*`/`Il2CppInteropUtils`/`UnityVersionHandler.Wrap` 完全一致。
- **核心改动（11 个代码/测试文件 + 本计划文档）**：
  - `android/OhMyMods.AndroidProbe.csproj` & `il2cpp/NativeDetourHelper.cs`：将 `NativeDetourHelper` 接入 Android 构建，在 `#if ANDROID` 下使用 LemonLoader `MelonLoader.NativeUtils.NativeHook<T>`（`Marshal.GetFunctionPointerForDelegate` + `Roots` 置前 + `Attach()`）；新增 `AndroidCallbacksEnabled` 回调闸门控制同进程注销透传；回应 Astra P1 #2，在 `#if ANDROID` 校验 `callbackPtr != IntPtr.Zero`，并在 `Attach()` 已改写入口且写入 `TrampolineHandle` 后抛错时回取 trampoline 或在 `IsHooked` 无 trampoline 时 `Detach()`，防止原函数被静默跳过。
  - `il2cpp/EntityUpdateDispatch.cs`、`il2cpp/PatchCombatChaseGuard.cs`、`il2cpp/PatchDivine_FriendlyTroll.cs`、`il2cpp/PatchRoles_DeadlandsPowers.cs`、`il2cpp/SamuraiChoreoMotion.cs`、`il2cpp/SquadFollowGuard.cs`：开启 Android 4 路原始原生 detour（`Mover.Update` 按需、`Archer.Update`、`Scanner.Refresh(bool)`、`Troll.FindPriorityChargeTarget(ref GameObject)`）与 `TryGetTrackedMover` / `ArcherCacheBoundary` / `ScannerCache` / `ActiveCounterTrollsByPtr`，所有 `PatchDiag_FrameWatch` 仍严格 `#if !ANDROID && BIE`；回应 Astra P1 #1，为 Android `ScannerRefreshCallback` 与 `FindPriorityCallback` 补齐最外层 `try/catch` 防止托管异常越过 ARM64 原生回调边界，并在 `FindPriorityCallback` 失败/异常出口经 `Marshal.WriteIntPtr(targetPtrRef, IntPtr.Zero)` 清零 `out target`。
  - `android/Patch_ProfessionCombatHooks.cs` & `android/Probe.cs`：退役 3 个已改用原生 detour 的 Harmony owner（`EntityUpdateDispatch+ArcherUpdate`、`PatchCombatChaseGuard+ScannerRefreshPatch`、`PatchDivine_FriendlyTroll+ChargeCallerPatch`），新增 `EntityUpdateDispatch+ArcherCacheBoundary`（`Archer.OnDisable`，`expectedTargets=1`；总计 2.4.5 `329 -> 327`、2.4.0 `318 -> 316`）；`Probe.OnInitializeMelon()` 在 Harmony 注册后以一次性守卫执行 `NativeDetourHelper.ResolveTargets` + 3 个 `InstallNativeDetours()` 并在末尾置 `AndroidCallbacksEnabled = true`，`OnDeinitializeMelon()` 置 `AndroidCallbacksEnabled = false`；`gameplay_features` 追加 `raw_native_detours`。
  - `android/tests/Program.cs`：更新 `327/316` 计数与 owner 表，新增 `CheckM2PArtifact` 锁定 `NativeHook<T>`（无 BepInEx `INativeDetour`）、`ResolveTargets`/`InstallNativeDetours`、`AndroidCallbacksEnabled` 门控、4 路回调最外层 `Catch` 区域、`FindPriorityCallback -> Marshal.WriteIntPtr`、3 个退役 owner 排除与 `ArcherCacheBoundary -> Archer.OnDisable`。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a265b3-f614-7d00-866c-6e67bc3dcb1f`，经 rollout `turn_context` 核验）；Operator 逐行核对 diff 并落地 Astra 2 项 P1 修复与 IL 断言。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a265c2-fe5e-71d1-9a76-713dc284ad30`，经 rollout `turn_context` 核验），独立确认双版 ARM64 AAPCS64 4 路签名、`MethodInfo` 偏移、`327/316` owner 表与桌面预处理逐字一致；命中 2 项真实 P1（Android `ScannerRefreshCallback`/`FindPriorityCallback` 缺外层异常边界且 Troll 异常出口需清零 `out target`；`NativeHook<T>.Attach()` 部分挂载失败时未尝试恢复 trampoline 或撤销），均已最小修补并由 `AdapterTests` 锁定复验。
- **独立验证结果（修补后基于 `2e1dd70`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `c0c95151a11114434aa515c9d4e2b64218f166d64b1b847c50fa3157a7b8d3fa`）与 `2.4.0`（SHA-256 `f742497617dad423f1faa5c98a21854e33f60c28533b21a720bb2ad5c6cb802e`）均 **0 Error、仅剩 1 条基线既有警告**（`CS0649 FarmMailboxRuntime.ScaleMultiplierProvider`）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`2483/0`**、2.4.0 **`2468/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`31 passed / 0 failed / 281 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（隔离插件目录）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**。
  - 共享回归 7 套全绿：`heavy-shield-runtime`（`2040` 生产 + `82` 反例 / 0 失败）、`knight-powers`（`32/0`）、`samurai-motion`（`116/0`）、`friendly-troll-disguise`（`49/0`）、`friendly-troll-friendlyfire`（`28/0`）、`bank-assistant-atlas`（`37/0`）、`android-pool-lifecycle`（`113/0`）。
  - 实编译产物精确重载传递式 ICall 扫描（覆盖 Wave P2 + Wave P3）：Android 2.4.5 **`136/136`**（`115` Native + `21` PureManaged，**`0` 裁剪**）、Android 2.4.0 **`132/132`**（`111` Native + `21` PureManaged，**`0` 裁剪**）。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、7 套共享回归、Wave P2+P3 传递式 ICall 扫描及 Astra 独立审查 + 2 项 P1 修补复验；PR [#501](https://github.com/baisiqi6/ohmymods/pull/501) 已 squash 合入 `release/v9.5.13` @ `761fcc6`（worktree 与分支已清理），并已在平板 `vivo PA2671`（Android 2.4.5 `code 25903`）完成 ARM64 真机烟测通过（327 个 owner 一次挂齐、3 路常驻 ARM64 原始原生 detour `Archer.Update`/`Scanner.Refresh`/`Troll.FindPriorityChargeTarget` 全部挂载且页内偏移与 `cpp2il-out` 一致、埃及第 8～9 天实机全程 `0 Mod Error / 0 Exception`）。

### M2-U1（路线 2 切片 1：骑士风格分配面板 `KnightStylePanel` 接入 Android 悬浮窗「职业」页）进展（2026-12-11，基于 `761fcc6`）
- **实现分支与 worktree**：`feat/android-245-m2u1-knight-style-panel`（独立 worktree `/Users/Admin/projects/WorkTrees/ohmymods-android-245-m2u1`，`--base release/v9.5.13`）。
- **核心改动（7 个代码/测试文件 + 本计划文档，零新增 Harmony owner）**：
  - `il2cpp/KnightStylePanel.cs` & `android/OhMyMods.AndroidProbe.csproj`：将共享 `KnightStylePanel` 接入 Android 构建，桌面专用 `DrawSection`/`DrawPreview`/`Placeholder` 成员归入 `#if !ANDROID`（桌面 2.4.0/2.5.1 预处理逐字节一致）；新增 `#if ANDROID` 外观（`PrepareMobileState`、`MobileDecrementStyle`/`MobileIncrementStyle`/`MobileSpreadEvenly`/`MobileToggleAllReroll`/`MobileApply`/`MobileRefresh`），完整复用 `Online`/`HostAuthority`/`Refresh`/`Apply`/`IsStyleAvailable` 与设计 C rebaseline/revision 持久化语义。
  - `android/PatchUI_MobileKnightStyleSection.cs`（新建）& `android/PatchUI_MobileProfessionMenu.cs`：在「职业」页末尾以纯 `MobileModPanel.{Info, Quantity, Step, Toggle}` 触控控件渲染六风格步进器、剩余名额、均分剩余、全部重洗、应用与重新扫描按钮；全部动作委托静态预分配，零 `GUI.Button`/`GUI.Box`/`GUI.enabled`/`GUI.color`。
  - `android/MobileModPanel.cs` & `android/Probe.cs`：同步 `KnightStylePanel.SetSectionVisible` 生命周期（展开/折叠/切页/销毁/卸载）；`gameplay_features` 追加 `knight_style_panel`。
  - **回应 Astra 2 项真实 P1**：
    1. 换档同人数防误重派：在 `Probe.FarmCatsWorldLoaded`（`World.OnLevelLoaded`）与 `ProbeTicker.OnGUI` 非 `RunningGame` 出口均调用 `KnightStylePanel.SetSectionVisible(false)`，并在 `KnightStylePanel.MobileApply()` 再次调用 `ReadContext` 核对当前 `contextKey == _contextKey`，不匹配直接拒写并提示重新扫描；
    2. 同进程卸载停绘门控：在 `Probe` 新增 `internal static volatile bool MelonActive`（`OnInitializeMelon` 置 `true`、`OnDeinitializeMelon` 置 `false`），`ProbeTicker.OnGUI` 检查 `!Probe.MelonActive` 时清可见性、取消手势、隐藏 `inputSurface` 并直接返回。
  - `android/tests/Program.cs`：更新 `MobileModPanel.cs`/`PatchUI_MobileProfessionMenu.cs` 冻结哈希与 `gameplay_features` 断言，新增 `CheckM2U1Artifact` 锁定 `KnightStylePanelCore`/`KnightStylePanel`/`MobileKnightStyleSection`、省略 `DrawSection`、`SetSectionVisible` 全生命周期接线、`MobileApply -> ReadContext`、零直接 `GUI.*` 控件调用与 `327/316` owner 计数不变。
- **Worker**：Codex `gpt-6.2-sol`（`high`，会话 `01a265d2-728d-7a92-968b-1d34dd90da7e`，经 rollout `turn_context` 核验）；Operator 精简「剩余名额」文案并落地 Astra 2 项 P1 修复与 IL 锁。
- **独立只读对抗审查**：Codex `gpt-6.2-astra`（`high`，`sandbox=read-only`，会话 `01a265d9-8caa-7060-9cc7-f6f3545f1d83`，经 rollout `turn_context` 核验），独立确认桌面有效代码逐字节一致、37 项冻结哈希与 `327/316` owner 无变化；命中 2 项真实 P1（换档同人数滞留快照、同进程卸载后 `ProbeTicker.OnGUI` 仍可重新激活），均已最小修补并复验全绿。
- **独立验证结果（修补后基于 `761fcc6`）**：
  - Android Release 构建：`2.4.5`（SHA-256 `31930b82ee6a3b20ba1c1d1b29b824cd250c4d2bf75a991ebc6b20824c97ec36`）与 `2.4.0`（SHA-256 `2449b096b19be1c0a7d0bc96f59a0c3052bbfc6da83856ad803f73b59f4a213b`）均 **0 Error、仅 1 条基线既有警告**（`CS0649 FarmMailboxRuntime.ScaleMultiplierProvider`）。
  - Android 全部 8 组宿主测试全绿：`AdapterTests` 2.4.5 **`2498/0`**、2.4.0 **`2483/0`**，`BoatTests` (`55/0`)、`CombatParameterTests` (`27/0`)、`CooldownTests` (`100/0`)、`DivineParameterTests` (`57/0`)、`PetProtectionTests` (`31 passed / 0 failed / 281 checks`)、`PopulationTests` (`106/0`)、`StaffTests` (`63/0`)。
  - 桌面不退化纯编译（隔离插件目录）：`2.4.0` 与 `2.5.1`（`2.5.0` lane）均 **0 Warning、0 Error**；`tests/knight-style-panel` **`44/0`**。
  - 实编译产物精确重载传递式 ICall 扫描：Android 2.4.5 **`33/33`**（`0` 裁剪）、Android 2.4.0 **`33/33`**（`0` 裁剪）。
- **验证边界声明**：本批完成双端编译、全部 Android 8 组宿主测试、`knight-style-panel` 回归、传递式 ICall 扫描及 Astra 独立审查 + 2 项 P1 修补复验；平板实机界面与触控实测可随路线 2 后续切片或单独热替换验收。
