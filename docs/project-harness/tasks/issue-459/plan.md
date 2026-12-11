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
