# 版本号规则（VERSIONING）

2026-10-25 · 用户确认改为按正式发布批次递增；首个适用批次为 Mac ARM64 11.0.0。

## 现行规则

使用 `主版本.次版本.修订号`（`MAJOR.MINOR.PATCH`），参照 [SemVer](https://semver.org/lang/zh-CN/) 的兼容性与低位归零规则，结合本 Mod 的存档、配置及对外接口判断兼容性。

| 整批发布相对上一正式版的变化 | 版本递增 | 示例（均从 11.0.0 出发） |
|---|---|---|
| 只有兼容性修复、表现修正或不新增功能的优化 | PATCH +1 | 11.0.1 |
| 包含兼容的新功能，可同时包含修复与优化 | MINOR +1，PATCH 归零 | 11.1.0 |
| 包含不兼容改动，例如旧存档、配置或对外接口需要迁移或不能继续使用 | MAJOR +1，MINOR 与 PATCH 归零 | 12.0.0 |

- 一批发布只按最高变更类型递增一次，不按功能数、修复数、PR 数、提交数或工作量计分；取消每项 +1～5 / +1～3 的规则。
- MINOR 增加时 PATCH 必须归零；MAJOR 增加时 MINOR、PATCH 必须归零。三段都是独立整数，9 后可继续到 10，不按十进制进位。
- 大型兼容功能仍属于 MINOR；不能仅因改动多而增加 MAJOR。不兼容升级须明确说明影响、迁移或恢复办法，并由用户确认。
- 纯文档、格式和内部流程调整无需单独增加产品版本，可随下一次发布并入。

### 11.0.0 里程碑例外（用户指定，仅此一次）

- 用户于 2026-10-25 指定本批 Mac ARM64 正式版使用 **11.0.0**。这是用户一次性里程碑决定，不从上方递增表、旧累计计分或“大型兼容功能仍属 MINOR”推导，也不作为今后跳版本的先例。
- 本批范围仅为 Mac ARM64、Kingdom Two Crowns: Call of Olympus 2.4.0 r23485 的已安装内容；Windows 2.4.3、Android 与本批发布无关，不得借 11.0.0 宣称为已发布或已验收。
- 11.0.0 不重新编号、不改写任何已公开版本、标签、发布包或历史账目。自下一正式发布起恢复按整批最高变更类型递增一次；下一正式版必须高于 11.0.0，低位按规则归零。
- 本文件只记录版本决定，不预付发布状态。实际 tag、release、包名、manifest 与 SHA 回执由发布关口单列；在对应回执形成前，不得把本地构建或安装写成已发布。

## Windows 2.4.3 x64 11.1.0 批次（2026-10-30）

- 用户要求发布本会话已安装、实玩的 Windows 2.4.3 r23537 修复链。新增双岛宝石奖励与快速购买扩展等兼容功能，整批最高类型为 MINOR：11.0.0 → **11.1.0**，PATCH 归零。
- 本批只提供 Windows x64。Mac 的上一正式包仍为 11.0.0，Android 不随本批发布；Windows 2.4.0 保留历史 10.8.35。本 Windows 源闭包没有 Mac 400u 宫廷，不以版本号宣称平台功能完全一致。
- 发行源码 recipe、源包、DLL 元数据、日志 `build=11.1.0-win-x64`、包与 tag 使用同一版本。受管源码闭包锁定已实玩输入，公共主线另收敛必要兼容增量；不拿当前全树编译替代闭包证明。
- 临时角色计时、尚在对照中的英雄维护优化不入包。人口相关低帧率保持后续调查。此条登记版本决策；实际发布状态与哈希以 Issue #307 的发布回执为准。

## Windows 2.5.0 x64 11.2.0 批次（2026-12-07）

- 用户确认正式发布 Windows 2.5.0 x64（Unity `6000.3.8f1`）适配与自 `v11.1.0` 以来的全部已合入主线改动（`origin/release/v9.5.13`）。包含多项兼容新功能（2.5.0 与埃及法老 DLC 基础适配、按世界独立记忆配置与 F5 希腊专属项门控、全世界自动上门收税与 1 主 + 9 助手阵容、埃及 6 号骑士与标枪 HUD、全世界双倍鹿与原生宝石箱额外钻石加成等）及三轮 IL2CPP Boehm 零装箱与工具分配性能优化，整批最高类型为 MINOR：`11.1.0` → **`11.2.0`**，PATCH 归零。
- 本批只提供 **Windows 2.5.0 x64** 正式包（内置配套 Unity 6 的 BepInEx 6 底座、`unity-libs`、`dotnet` 与正式 `KingdomEnhancedMod.dll`，不含游戏本体、个人配置、存档或预打包 `interop`）。Mac ARM64 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 不随本批发布。
- `csproj` 版本号、DLL 元数据、日志 `build=11.2.0`、Git 标签 `v11.2.0`、发布包名 `KingdomEnhancedMod_v11.2.0_Windows250_x64.zip`、manifest 与 `release/MOD_V11.2.0版本更新说明.txt` 统一使用 `11.2.0`。
- 实机验证覆盖 Windows 2.5.0 独立副本的希腊/埃及单机加载与运行（0 Error）及埃及 2.4.8 后期 Boehm GC 对照；Steam 联机、其它世界长期实玩与 Steam 首启自动生成 `interop` 边界如实列明，不以发版代替未验边界。

## Windows 2.5.1 x64 11.3.0 批次（2026-12-09）

- 用户要求基于当前已合入 `origin/release/v9.5.13` 并经 Windows 2.5.1 实机验证的主线改动先行发版供玩家体验（信天翁素材升级与更深度 1% Low 性能优化留待后续批次）。本批相对 `v11.2.0` 新增农场一键存钱信箱与 44 帧大肥鸽、埃及三件套（忍者店/狂战士店/北境盾墙图腾）与原生埃及农舍猫、阿努比斯连枷 4 队跨 biome 亡灵增援及召唤数/冷却调节、F5「神器」独立分区与全神器冷却滑条、宽地图草地加速蔓延、猎手弓箭手黄昏早撤与敌情提前回撤、埃及卷轴铺长按连买，以及两轮 1% Low 托管 GC / 热路径止血与 `[FrameWatch]` 30 秒分位监控。整批包含多项兼容新功能且无存档/配置不兼容改动，按最高变更类型递增一次 MINOR：`11.2.0` → **`11.3.0`**，PATCH 归零。
- 本批只提供 **Windows 2.5.1 x64** 正式包（Unity `6000.3.8f1` / Metadata v39，沿用 `GameInteropVersion=2.5.0` 编译线，内置配套 BepInEx `6.0.0-be.793`、`unity-libs`、`dotnet` 与正式 `KingdomEnhancedMod.dll`，不含游戏本体、个人配置、存档或预打包 `interop`）。Mac ARM64 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 不随本批发布。
- `csproj` 版本号、DLL 元数据（`11.3.0.0`）、日志 `build=11.3.0`、Git 标签 `v11.3.0`、发布包名 `KingdomEnhancedMod_v11.3.0_Windows251_x64.zip`、manifest、`release/MOD_V11.3.0版本更新说明.txt` 与 `release/MOD_V11.3.0功能与玩法说明.md` 统一使用 `11.3.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、包体积与 SHA256 回执以 Issue #405 发布关口回执为准。实机验证覆盖 Windows 2.5.1 独立副本埃及后期存档与希腊存档单机加载与运行（`LogOutput.log` 0 Error）；Steam 联机双人模式、经典/幕府/死地/北欧长期实玩、Windows 2.5.0 复测与 Steam 首启自动生成 `interop` 边界如实列明，不以发版代替未验边界。

## Windows 2.5.1 x64 11.4.0 批次（2026-12-10）

- 用户要求基于当前已合入 `origin/release/v9.5.13` 主线（含 Wave A~B6 性能优化与各项新增玩法/修复）先发布正式版，再继续下一轮希腊高人口大岛黑箱性能优化（Wave B7）。本批相对 `v11.3.0` 新增 F5 自适应多行标签栏与独立「缩放」标签页（80 项按世界/外观变体细粒度 Y 轴实时滑块与等高站姿立绘，含农场信鸽/信天翁滑块及亡灵骑士/随从拆分）、农场邮递鸟 54 帧升级（皇家大肥鸽 + 两款信天翁滑翔与静谧休闲节奏）、希腊与埃及跨世界纯增量举旗后排（`原版 → 火枪手≤3 → 弩手≤3 → 英雄弓箭手 1`）、农舍猫卡跑/越界修复与希腊/埃及 `2+2` 双品种混养、主城银行家 200 金币高速吐币、重盾宝石格挡特效及埃及/存档/被抓修复、埃及阿努比斯连枷亡灵小队与潜伏者早撤修复、常驻 HUD 原生像素字号 uGUI 迁移，以及 Wave A~B6 六轮 IL2CPP 零装箱与 Boehm GC 优化。整批包含多项兼容新功能且无存档/配置不兼容改动，按最高变更类型递增一次 MINOR：`11.3.0` → **`11.4.0`**，PATCH 归零。
- 本批只提供 **Windows 2.5.1 x64** 正式包（Unity `6000.3.8f1` / Metadata v39，沿用 `GameInteropVersion=2.5.0` 编译线，内置配套 BepInEx `6.0.0-be.793`、`unity-libs`、`dotnet` 与正式 `KingdomEnhancedMod.dll`，不含游戏本体、个人配置、存档或预打包 `interop`）。Mac ARM64 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 不随本批发布。
- `csproj` 版本号、DLL 元数据（`11.4.0.0`）、日志 `build=11.4.0`、Git 标签 `v11.4.0`、发布包名 `KingdomEnhancedMod_v11.4.0_Windows251_x64.zip`、manifest、`release/MOD_V11.4.0版本更新说明.txt` 与 `release/MOD_V11.4.0功能与玩法说明.md` 统一使用 `11.4.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、包体积与 SHA256 回执以 Issue #453 发布关口回执为准。本批已完成 Windows 2.5.1 独立副本埃及后期存档与希腊扩展岛 11 号存档的单机实机加载与帧率采样，以及全 5 路编译与核心回归测试；农舍猫 #444 实机双混养验收、Steam 联机双人模式、经典/幕府/死地/北欧长期实玩、Windows 2.5.0 复测、Steam 首启现场生成 `interop` 及希腊极端高人口大岛夜晚黑箱优化（Wave B7）均如实列明，不以发版代替未验边界。

## Windows 2.5.1 x64 11.4.1 批次（2026-12-11）

- 基于 `v11.4.0`（`10183f2`）至 `origin/release/v9.5.13`（`bcd9d73`）全部已合入改动准备 Windows 2.5.1 x64 正式发布：核对中间 6 个 Android 专项提交（`#460` / `#462` / `#464` / `#466` / `#468` / `#473`）仅改动 `android/`、构建脚本/文档及 `il2cpp/` 中仅用于 Android 或受 `#if ANDROID` / `#if !ANDROID` / `#if BIE || ANDROID` 隔离的分支（含 `#473` 为 `PatchEconomy_TaxCollection` 新增 `Uninstall()` 与材质条件分支及解除 `FarmMailboxRuntime/Visuals` 的 `#if !ANDROID` 包装），PC 端运行行为零变更；PC 端对外变更为 **Wave B7（`#455`/`#456`）、Wave B8（`#457`/`#458`）、Wave B9（`#461`/`#463`）、Wave B10（`#465`/`#467`）** 四轮纯性能止血、零装箱优化与零稳态分配诊断（`ObjectLinks` Unity 6000 偶数 GCHandle 槽解锁、卸除全局 `StateMachine.StepCoroutine` 钩子、友好/反制巨魔、`ChaseGuard`、`SquadFollowGuard`、`GreekScaleScope`、`HeavyShield`、`HermesHeadwearVisuals`、`HeroArcherRuntime`、`GrassSpread` 与 `[FrameWatch]` 19 桶 / `updDiag` 分段监控）。整批无新增 PC 玩法功能且无存档/配置不兼容改动，按最高变更类型递增一次 PATCH：`11.4.0` → **`11.4.1`**。
- 本批只提供 **Windows 2.5.1 x64** 正式包（Unity `6000.3.8f1` / Metadata v39，沿用 `GameInteropVersion=2.5.0` 编译线，内置配套 BepInEx `6.0.0-be.793`、`unity-libs`、`dotnet` 与正式 `KingdomEnhancedMod.dll`，不含游戏本体、个人配置、存档或预打包 `interop`）。Mac ARM64 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 不随本批发布。
- `csproj` 版本号、DLL 元数据（`11.4.1.0`）、日志 `build=11.4.1`、Git 标签 `v11.4.1`、发布包名 `KingdomEnhancedMod_v11.4.1_Windows251_x64.zip`、manifest、`release/MOD_V11.4.1版本更新说明.txt` 与 `release/MOD_V11.4.1功能与玩法说明.md` 统一使用 `11.4.1`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、包体积与 SHA256 回执以 Issue #469 发布关口回执为准。本批已完成桌面 4 路 Release 构建（`mac240`/`win243`/`win248`/`win251` 均 `0W/0E`）、Android 2 路 Release 构建（`2.4.0`/`2.4.5` 均 `0E`）、39 套核心回归测试（30 套独立/xUnit 回归 + 9 套 `perf-hotpath-275` 活跃子套件）及独立 `gpt-6.2-astra` `high` 发版关口审查；实机已覆盖 Windows 2.5.1 希腊扩展岛 L11 Wave B7~B10 实测采样（Wave B10 14 窗 FrameWatch：白天 W2 峰值 47 fps / 1% Low 29 fps、`hermes` 30 秒窗 Boehm 正增量 `-98%`、`scaleLate` `embarkLookup/f` `-97%`、夜战峰值 1,629 calls/f 窗口 `troll` 耗时 `0.186 ms/f` / 30 秒窗累计 Boehm 正增量 `0.016 MiB`；注：该轮 B10 日志未命中活跃反制巨魔 `stage=counter-query`，活跃反制夜战查询由 B10 单元测试覆盖、实机活跃反制场景待复测）及 `v11.4.0` 埃及后期存档基线；正式合入 `release/v9.5.13` 后，封包校验须核验 ZIP 内 `KingdomEnhancedMod.dll` 的 `AssemblyInformationalVersionAttribute` 完整值精确等于 `11.4.1+<最终合入SHA>` 后再生成正式 `manifest` 与发布。农舍猫 `#444` 实机双混养验收、Steam 联机双人模式、经典/幕府/死地/北欧长期实玩、Windows 2.5.0 复测与 Steam 首启现场生成 `interop` 均如实列明，不以发版代替未验边界。

## Windows 2.5.1 x64 11.5.0 批次（2026-12-11）

- 基于 `v11.4.1`（`0205ac6`）至 `origin/release/v9.5.13`（`f78c6d5`）全部已合入改动正式发布 Windows 2.5.1 x64 新版本：核对期间 7 个 Android 专项提交（`#477` / `#478` / `#483` / `#486` / `#487` / `#489` / `#490`）与 `AGENTS.md` 文档更新（`#479`）均严格隔离于 `android/`、`#if ANDROID` 条件块或仅对 Android 解除保护包装，PC 端无计划外变动；PC 端对外包含 **3 项向后兼容新功能 + 3 项关键修复**：
  1. 自动补货 **5+4 左右翼独立配额（9 类拆分 5 项全岛 + 4 项左右翼 0–200 独立目标，按世界独立配置扩展为 70 项并自动迁移旧目标）与 3 档税收助手优先级调度**（`#475` / PR `#481`）；
  2. **埃及标枪兵与标枪商店跨世界移植**（`2.5.0+` 非埃及 5 个世界升至 3 级城堡自动入队标枪店、注册主客同步对象池 `127/128/129` 并扩充船只 3 名标枪手席位，`#482` / PR `#484`）及 F5「缩放」页全图可见与非埃及立绘兜底（PR `#492`）；
  3. **埃及风格骑士小队常驻 2 名阿努比斯连枷战士护卫**（独立护卫对象池、按日战损追踪与编队/退守牵引，`#472` / PR `#485`）及 F5「缩放」页全图可见（PR `#492`）；
  4. **大肥鸽/信天翁与农场信箱脚不沾地接地修复**（统一地面探测与草地深度基准，`#474` / PR `#480`）；
  5. **重盾兵抵御怪潮防越位打后排与强化击退修复**（碰撞帧级格挡实证 `HeavyShieldCollisionScope` 与强化反弹击退，`#471` / PR `#488`）；
  6. **希腊举旗英雄弓箭手稳定跟队与摇铃/读档防英雄上船隔离修复**（`HeroBoardingPolicy` 评分门/上船闸门与增量队尾保护，`#470` / PR `#491`）。
  整批包含多项向后兼容新功能且无存档/配置不兼容破坏，按最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.4.1` → **`11.5.0`**。
- 本批只提供 **Windows 2.5.1 x64** 正式包（Unity `6000.3.8f1` / Metadata v39，沿用 `GameInteropVersion=2.5.0` 编译线，内置配套 BepInEx `6.0.0-be.793`、`unity-libs`、`dotnet` 与正式 `KingdomEnhancedMod.dll`，不含游戏本体、个人配置、存档或预打包 `interop`）。Mac ARM64 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 不随本批公开。
- `csproj` 版本号、DLL 元数据（`11.5.0.0`）、日志 `build=11.5.0`、Git 标签 `v11.5.0`、发布包名 `KingdomEnhancedMod_v11.5.0_Windows251_x64.zip`、manifest、`release/MOD_V11.5.0版本更新说明.txt` 与 `release/MOD_V11.5.0功能与玩法说明.md` 统一使用 `11.5.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、包体积、SHA256 与 Windows 镜像回执以本批次发版关口实测回执为准。本批已完成桌面 4 路 Release 构建（`mac240`/`win243`/`win248`/`win251` 均 `0W/0E`）、Android 2 路 Release 构建（`2.4.0`/`2.4.5` 均 `0E`）、53 套 PC 核心回归测试（44 套独立/xUnit 回归 + 9 套 `perf-hotpath-275` 活跃子套件，全部通过）及独立 `gpt-6.2-astra` `high` 发版关口审查；正式合入 `release/v9.5.13` 后，封包校验须核验 ZIP 内 `KingdomEnhancedMod.dll` 的 `AssemblyInformationalVersionAttribute` 完整值精确等于 `11.5.0+<最终合入SHA>` 后再生成正式 `manifest`、打标并发布。Steam 联机双人模式、经典/幕府/死地/北欧长期实玩、Windows 2.5.0 复测、Steam 首启现场生成 `interop` 及新增功能在各世界长期实机观察均如实列明，不以发版代替未验边界。

## Windows 2.5.1 x64 11.6.0 批次（2026-12-11）

- 基于 `v11.5.0`（`241ff69`）至 `origin/release/v9.5.13`（`b8a9c6f`）全部已合入改动正式发布 Windows 2.5.1 x64 新版本：核对期间 3 个 Android 专项提交（`#494` M2-F4 / `#495` M2-H1 / `#496` M2-H2）均严格隔离于 `android/`、条件编译扩展或 Android 测试桩同步，PC 端无计划外行为变更；PC 端对外核心变更为 **Wave P1–P3 后期帧率突破与全局性能开关（PR `#497`）**：
  1. **新增 F5「王国」分区全局开关「物理多线程加速」（`[Performance] Physics2DMultithreading`，默认开启，跨重启持久化于 `KingdomEnhancedMod.cfg`，不改动 70 项按世界独立配置档）**：新增 `PatchPerf_Physics2DTuner.cs`，通过 Unity 原生 `UnityEngine.Physics2D::get_jobOptions_Injected` / `set_jobOptions_Injected` ICall 启用 Box2D 多线程物理作业池（`UseMultithreading=1`、`UseConsistencySorting=0`、`JobWorkerCount=min(5, max)`、`autoSyncTransforms=false`、`velocityIterations=4`、`positionIterations=2`），带 128B canary 防护、64B 结构体布局校验与回读核验，关闭总开关或本开关时即时对称恢复原版 `STOCK` 设置；
  2. **4 条高频热路径切换为原生 `INativeDetour`（新增 `NativeDetourHelper.cs`）**：覆盖 `Mover.Update`（按需安装）、`Archer.Update`、`Scanner.Refresh(bool)` 与 `Troll.FindPriorityChargeTarget`，削减 Il2CppInterop Harmony trampoline 开销与托管分配；
  3. **重盾卫与税收助手 `LateUpdate` 热路径分配瘦身**：优化 `HeavyShieldRuntime.cs`、`Patch_HeavyShieldRepair.cs` 与 `PatchEconomy_BankAssistants.cs`，希腊 11 岛实测 `lateScrCLR` 从 `3.2–3.5 KB/f` 降至 `0.46 KB/f`（`-86%`）；
  4. **新增默认关闭的诊断开关 `[Diagnostics] FrameWatchDetailedProbe`（默认 `false`）**：日常游玩关闭逐方法详细探针以节省约 `0.5–1.0 ms/帧`，保留每帧 1 次轻量级 Boehm 内存追踪与按需开启能力。
  整批包含向后兼容的新增 F5 功能开关与全局配置项，且无存档/配置不兼容破坏，按最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.5.0` → **`11.6.0`**。
- 本批只提供 **Windows 2.5.1 x64** 正式包（Unity `6000.3.8f1` / Metadata v39，沿用 `GameInteropVersion=2.5.0` 编译线，内置配套 BepInEx `6.0.0-be.793`、`unity-libs`、`dotnet` 与正式 `KingdomEnhancedMod.dll`，不含游戏本体、个人配置、存档或预打包 `interop`）。Mac ARM64 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 不随本批公开。
- `csproj` 版本号、DLL 元数据（`11.6.0.0`）、日志 `build=11.6.0`、Git 标签 `v11.6.0`、发布包名 `KingdomEnhancedMod_v11.6.0_Windows251_x64.zip`、manifest、`release/MOD_V11.6.0版本更新说明.txt` 与 `release/MOD_V11.6.0功能与玩法说明.md` 统一使用 `11.6.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、包体积、SHA256 与 Windows 镜像回执以本批次发版关口实测回执为准。本批已完成桌面 4 路 Release 构建（`mac240`/`win243`/`win248`/`win251` 均 `0W/0E`）、Android 2 路 Release 构建（`2.4.0`/`2.4.5` 均 `1W/0E`）、57 套串行自动化回归测试（48 套独立/xUnit 回归 + 9 套 `perf-hotpath-275` 活跃子套件，全部通过）及独立 `gpt-6.2-astra` `high` 发版关口审查；实机已覆盖 Windows 2.5.1 希腊扩展岛 11 号后期大岛实测（白天常态 ~530 Mover `41–44 fps → 50 fps`、常规夜战 90–128 贪婪怪 `23 fps (1% Low 13) → 38–39 fps (1% Low 19–22)`、`phys2D` `-69%`、116 天 169 贪婪怪 / 715 Mover 大怪潮稳在 `28–35 fps`）；正式合入 `release/v9.5.13` 后，封包校验须核验 ZIP 内 `KingdomEnhancedMod.dll` 的 `AssemblyInformationalVersionAttribute` 完整值精确等于 `11.6.0+<最终合入SHA>` 后再生成正式 `manifest`、打标并发布。Steam 联机双人模式、经典/幕府/死地/北欧/埃及全流程长期实玩、Windows 2.5.0 复测与 Steam 首启现场生成 `interop` 均如实列明，不以发版代替未验边界。

## Windows 2.5.1 x64 11.7.0 批次（2026-12-13）

- 基于 `v11.6.0`（`2e1dd709`）至 `origin/release/v9.5.13`（`c9de8573`）全部 45 个已合入提交正式发布 Windows 2.5.1 x64 新版本（过滤期间纯 Android 与内部文档治理提交，PC 端无计划外行为破坏）。本批包含多项向后兼容的新玩法、美术/像素特效升级、AI/体验修复与三轮深度性能优化：
  1. **希腊第 3 座埃及风坐骑探索岛（Land 14 / UI 12）与三岛隐士生态**：跨世界移植 7 只埃及坐骑、3 张定稿埃及海图、Land 14 每岛 4 个一次性宝石箱（每箱 7 钻，共 28 钻）与 `SkeletonHorse` 3 钻解锁（`#556` / PR `#572`）；希腊既有双岛精修海图地标与海面装饰、未解锁隐士剪影、Land 11 按原版 6 隐士配额缺口动态补缺（0–2 座隐士小屋，无缺口不生成）与 Land 13 北境狂战士隐士、沼泽蜥蜴蛋池防劫持与老档恢复、狂战士隐士接地及原版 6 隐士源头配额修复（`#505/#514/#543/#549/#554/#555`）；
  2. **跨世界北欧狂战士隐士/狂战士塔 & 希腊三头犬召唤埃及阿努比斯战士**：移植独立跨世界北欧狂战士隐士与狂战士塔（`#533` / PR `#538`）；希腊地狱三头犬同步召唤埃及阿努比斯战士并共用 F5「神器」页 3 项亡灵滑块（希腊世界动态前缀 `三头犬 · `，`#522` / PR `#523`）；
  3. **经济、商店 V2、钱袋与 32 PPU 像素特效**：森林宝石补给宝箱（单机非挑战可建城原版岛开启宝石盾卫时补 2 箱×4 钻 = `+8` 钻；欧洲/幕府/死地/埃及存在狂战士隐士小屋的岛补 1 箱×3 钻 = `+3` 钻，`#560` / PR `#570`）；宝石盾卫商店全世界统一升级 V2 5 隔间大武器库并改为按岛解锁（Schema v6，`#516/#520/#524`）；第一梯队 7 条 32 PPU 像素特效与统一池化 `PixelFxPlayer`（MIT 鸣谢 `patch-gg/pixelfx`，`#558` / PR `#566`）；原生世界金币飞行统一与自动补货向商店上方支付槽填币动效（`#510/#561`）；F5「王国」页新增全局开关「钱袋无底洞」（替代旧「无限金币」）+ 钱袋下方 5×7 点阵像素金币计数（`#534/#537`）；
  4. **AI、操控与体验修复**：F5「人口」页新增全局开关「非北欧工匠 1.5× 移速」与「北欧持矛平民 1.5× 移速」及北欧工匠持盾反击修复（`#528`）；君主移速 `0.5×` 细步进且速度上限提至 `25f`（`#504`）；投石车前移火焰弹搬运与退役火塔过滤（`#532`）；非冬季断根无草空地自动补草种（`#542`）；墙内工具敌人扫描截断在完整外墙内（`#569`）；黄昏安全存盘锁守与日间自动保存去重（`#547`）；希腊亡灵跟队与埃及举旗 `Buffable` 增益（`#498`）、切岛跨世界资产自愈与死地随从步行防抖（`#515`）、盾卫店/天朝入口/火枪架层序修复（`#513`）；
  5. **性能突破**：Wave C1–C3（`#525`：`Knight.Update` 原生 `INativeDetour`、9 助手合并单驱动 `BankAssistantVisualDriver`、空闲协调器休眠、物理银行缓存与每帧锁/分配削减）+ 存盘链路消除 DOM/GZip 多轮分配（`#552`）+ Wave D1 7 处热路径/周期尖峰优化与 FrameWatch Top-8 慢帧监控（`#564`）。
  整批包含多项向后兼容新功能且无破坏旧存档的升级门槛，按最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.6.0` → **`11.7.0`**。
- 本批只提供 **Windows 2.5.1 x64** 正式包（Unity `6000.3.8f1` / Metadata v39，沿用 `GameInteropVersion=2.5.0` 编译线，内置配套 BepInEx `6.0.0-be.793`、`unity-libs`、`dotnet` 与正式 `KingdomEnhancedMod.dll`，不含游戏本体、个人配置、存档或预打包 `interop`）。Mac ARM64 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 独立演进（私下内测已至 `android-245-beta.5`）不随本批公开捆绑。
- `csproj` 版本号、DLL 元数据（`11.7.0.0`）、日志 `build=11.7.0`、Git 标签 `v11.7.0`、发布包名 `KingdomEnhancedMod_v11.7.0_Windows251_x64.zip`、manifest、`release/MOD_V11.7.0版本更新说明.txt` 与 `release/MOD_V11.7.0功能与玩法说明.md` 统一使用 `11.7.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、包体积、SHA256 与 Windows 镜像回执以 Issue #575 发布关口实测回执为准。本批已完成 6 路 Release 构建（桌面 `mac240`/`win243`/`win248`/`win251` 与 Android `2.4.0`/`2.4.5` 均 `0W/0E`）、90 项串行自动化回归验证（85 套独立/xUnit/Python PC 回归 + 9 套 `perf-hotpath-275` 活跃子套件 + 4 套 Android `.NET 10` 回归，全部通过）及独立只读 `gpt-6.3-astra` `high` 发版关口审查；正式合入 `release/v9.5.13` 后，封包校验须核验 ZIP 内 `KingdomEnhancedMod.dll` 的 `AssemblyInformationalVersionAttribute` 完整值精确等于 `11.7.0+<最终合入SHA>` 后再生成正式 `manifest`、打标并发布。Steam 联机双人模式、经典/幕府/死地/北欧全流程长期实玩、Windows 2.5.0 复测、Steam 首启现场生成 `interop` 及新增玩法长期多岛跨季实玩观察均如实列明，不以发版代替未验边界。

## Mac 2.4.7 Mono Universal 2 11.8.0 批次（2026-12-14）

- 基于 `v11.7.0`（`d04c1467`）至 `origin/release/v9.5.13`（`51a80c3d`）已合入的全部 5 个提交（`#574` PR `#577–#581`），正式发布 **Mac 2.4.7 Mono Universal 2 / ARM64 独立纯 Mod 发行包**：
  1. **零分叉薄 Mono 兼容层（`mono/`）**：新增 `OhMyMods.MacMono.csproj`（C# 14 / `netstandard2.1`，通配编译全部 416 个共享 `il2cpp/` 玩法源文件与 295 项内嵌资源，不维护独立玩法分叉）、13 个 `mono/MonoCompat/` 兼容文件（含基于 `ConditionalWeakTable` 的 C# 14 `.Pointer` / `.m_CachedPtr` 扩展属性与 `Loader.Awake` 后延迟挂钩 `IslandSaveData` / `PalacePlayable` 的 `MonoHarmonyBootstrap`），使 Mac 2.4.7 Mono 一步对齐截至 `v11.7.0` 的主线完整玩法生态（希腊 3 座探索岛、跨世界狂战士隐士/塔、三头犬/连枷共用滑块、盾卫商店 V2 5 隔间按岛解锁与条件森林宝石补给、7 条 32 PPU 像素特效、钱袋无底洞与像素计数、工匠/持矛平民 1.5× 移速、10 金币天朝宫廷、11 标签 F5 面板 70 项按世界配置 + 80 项缩放滑块、农场信箱 54 帧邮递鸟、跨世界标枪店与埃及骑士双护卫等）；
  2. **运行时/构建期共享 Publicizer 与玩家启动器**：`OhMyMods.PublicizerPatcher`（BepInEx 6 Preloader 运行时公开化 `Assembly-CSharp.dll`，保留序列化契约并解除 `IslandSaveData.MAX_BIOME_ISLANDS` 只读限制）与 `RefPublicizer` 共用单一 `AssemblyVisibility.Apply`；新增玩家友好启动脚本 `mono/launcher.command`（自动发现同目录/父目录 `KingdomTwoCrowns.app`、核验 2.4.7 Mono 与 `libmonobdwgc-2.0.dylib` 并拒绝 IL2CPP、只读检测 Gatekeeper 隔离与 `ForceBepInExTTYDriver = true`、按需在 `.app` 旁建立相对符号链接 `KingdomTwoCrowns_Data`、支持 `--check-only` 且绝不修改 `.app`）；
  3. **平台差异如实边界**：Windows 2.5.x IL2CPP 专有的 Box2D「物理多线程加速」（`PatchPerf_Physics2DTuner`）与 5 条 IL2CPP `INativeDetour` 不编入 Mac 2.4.7 Mono（Mono 端直接运行原生 Mono JIT 与标准 HarmonyX MonoMod 补丁）。
  整批新增完整 Mac 2.4.7 Mono 平台适配能力且不改写历史 `v11.7.0`、无旧存档破坏，按最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.7.0` → **`11.8.0`**。
- 本批**仅提供 Mac 2.4.7 Mono（Unity `6000.3.8f1` / Mono `6.13.0` / Universal 2 ARM64+x86_64）独立纯 Mod 正式包**（`KingdomEnhancedMod_v11.8.0_Mac247_Mono.zip`，仅含开源 BepInEx `6.0.0-be.793` `Unity.Mono` macOS Universal + Doorstop `4.6.0` + 干净 `BepInEx.cfg` + `OhMyMods.PublicizerPatcher.dll` + `KingdomEnhancedMod.dll` 及其 MIT NuGet 运行库 + `launcher.command` 与中文文档；**严禁含任何游戏本体、`Assembly-CSharp.dll`、预生成程序集、个人配置或存档**）。Windows 2.5.1 仍以 `v11.7.0` 为最新正式版（不重复打包 Windows），Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 各自独立演进。
- `mono/OhMyMods.MacMono.csproj` 与 `mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj` 版本号、DLL 元数据（`11.8.0.0`）、日志 `build=11.8.0`、Git 标签 `v11.8.0`、发布包名 `KingdomEnhancedMod_v11.8.0_Mac247_Mono.zip`、manifest、`release/MOD_V11.8.0版本更新说明.txt` 与 `release/MOD_V11.8.0功能与玩法说明.md` 统一使用 `11.8.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、洁净解包实机冒烟日志、包体积、SHA256 与镜像回执以 Issue #582 发布关口实测回执为准。本批已完成 7 路 Release 构建（`mac247-mono`/`mac240`/`win243`/`win248`/`win251`/`android-2.4.0`/`android-2.4.5` 全部 `0W/0E`）、`MonoCompatTests`（9/9）、Android `AdapterTests`（2.4.5 `2863/0` 与 2.4.0 `2848/0`）、`StaffTests`（95/0）、`LocalSaveRedirectTests`（29/0）及独立只读 `gpt-6.3-astra` `high` 发版关口审查；正式合入 `release/v9.5.13` 后，封包校验须核验 ZIP 内 `KingdomEnhancedMod.dll` 与 `OhMyMods.PublicizerPatcher.dll` 的 `AssemblyInformationalVersionAttribute` 精确等于 `11.8.0+<最终合入SHA>`、程序化零游戏文件泄漏扫描 0 命中，并经独立临时目录洁净解包完成 `--check-only` 与 ARM64 实机冷启动/68 项宫廷/11 标签 OnGUI 冒烟验证后再打标发布。Intel x86_64 实体 Mac、多人联机模式及多岛跨季长局实玩均如实列为持续观察边界，不以发版代替未验边界。

## Mac 2.4.7 Mono Universal 2 11.8.1 批次（2026-12-14 · PATCH 热修）

- 基于 `v11.8.0`（`29237d10`）至 `origin/release/v9.5.13`（`899b7be3`）唯一已合入的纯修复提交（PR `#585` / Fixes `#584`），发布 **Mac 2.4.7 Mono Universal 2 / ARM64 `v11.8.1` PATCH 热修独立纯 Mod 正式包**：
  1. **修复 Mac 2.4.7 Mono 存档崩溃（`Utf8JsonWriter` VTable 失败）**：Unity `6000.3.8f1` Mono 内置 `netstandard 2.1`，`mono/OhMyMods.MacMono.csproj`（`ExcludeUnityBclShims`）剔除 NuGet `System.Text.Json 8.0.5` 带入的 5 个冲突 `netstandard2.0` shim DLL（`System.Buffers.dll` / `System.Memory.dll` / `System.Numerics.Vectors.dll` / `System.Runtime.CompilerServices.Unsafe.dll` / `System.Threading.Tasks.Extensions.dll`），由 `OhMyMods.PublicizerPatcher.Initialize()` 注册线程安全的 `AssemblyResolve` 重定向（`System.Buffers` / `System.Threading.Tasks.Extensions` / `System.Numerics.Vectors` → `netstandard`）；`mono/build-mac247.sh` 与 `mono/launcher.command` 增设冲突 DLL 阻断与覆盖升级残留清理提示；`MonoSmokeHarness` 新增 `Utf8JsonWriter` / `JsonSerializer` / `JsonDocument` 往返探针（`[Mono smoke JSON] ok=true`）；
  2. **修复跨平台冷重载宝石箱存档拦死**：原版 `IslandSaveData.TryPopObjectsToScene()` 在 `Level.OnLevelLoaded(true)` 前将 `island.objects` 置 `null`，导致冷重载岛屿上 `PerIslandGemSupply` 与 `MountIslandGemRewards` 读到空行误判阻断存盘；现已在两者补 `TryPopObjectsToScene` Prefix `PoppedRows` 缓存（优先于多人 `TrySaveToStream` `IRPCData`）、并补齐 `MountIslandGemRewards` `IslandSaveData.Delete` 重开岛清理。
  整批仅包含兼容性与崩溃修复，无新增玩法功能且无存档不兼容破坏，按最高变更类型递增一次 PATCH：`11.8.0` → **`11.8.1`**。
- 本批**仅提供 Mac 2.4.7 Mono（Universal 2 / ARM64）独立纯 Mod 正式包**（`KingdomEnhancedMod_v11.8.1_Mac247_Mono.zip`，`BepInEx/plugins/KingdomEnhancedMod/` 严格仅含 4 个 DLL：`KingdomEnhancedMod.dll`、`System.Text.Json.dll`、`System.Text.Encodings.Web.dll`、`Microsoft.Bcl.AsyncInterfaces.dll`，上述 5 个冲突 shim DLL 0 残留，且 0 游戏本体/受版权文件）。Windows 2.5.1 仍以 `v11.7.0` 为最新正式版（不重打 Windows），Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 各自独立演进；玩法无新增，沿用 `release/MOD_V11.8.0功能与玩法说明.md`。
- `mono/OhMyMods.MacMono.csproj` 与 `mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj` 版本号、DLL 元数据（`11.8.1.0`）、日志 `build=11.8.1`、Git 标签 `v11.8.1`、发布包名 `KingdomEnhancedMod_v11.8.1_Mac247_Mono.zip`、manifest 与 `release/MOD_V11.8.1版本更新说明.txt` 统一使用 `11.8.1`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、洁净解包实机冒烟（含 `[Mono smoke JSON] ok=true`）、包体积与 SHA256 回执以 Issue #586 发布关口实测回执为准。本批已完成 7 路 Release 构建（`mac247-mono`/`mac240`/`win243`/`win248`/`win251`/`android-2.4.0`/`android-2.4.5` 全部 `0W/0E`）、6 套核心回归（`MonoCompatTests` 10/10、`PerIslandGemSupplyTests` 33/0、`MountIslandGemTests` 85/0、`LocalSaveRedirectTests` 29/0、Android `AdapterTests` 2.4.5 `2863/0` 与 2.4.0 `2848/0`）及独立只读 `gpt-6.3-astra` `high` 发版关口审查；正式合入 `release/v9.5.13` 后，封包校验须核验 ZIP 内 `KingdomEnhancedMod.dll` 与 `OhMyMods.PublicizerPatcher.dll` 的 `AssemblyInformationalVersionAttribute` 精确等于 `11.8.1+<最终合入SHA>`、插件目录严格 4 DLL（5 个冲突 shim 0 残留）、零游戏文件泄漏扫描 0 命中，并经独立临时目录洁净解包完成 `--check-only` 与 ARM64 实机冷启动冒烟后再打标发布。Intel x86_64 实体 Mac、多人联机模式及多岛跨季长局实玩均如实列为持续观察边界。

## Windows 2.5.1 x64 + Mac 2.4.7 Mono 双端 11.9.0 批次（2026-12-15）

- 基于 `origin/release/v9.5.13 @ 3a507d68`（所有在途功能与高危修复均已合入清零），同步发布 **Windows 2.5.1 x64（IL2CPP）** 与 **Mac 2.4.7 Mono（Universal 2 / ARM64）** 双端独立纯 Mod 正式版，完整覆盖自 Windows 上一正式版 `v11.7.0` 与 Mac 上一正式版 `v11.8.1` 以来的全部主线增量（按世界独立配置档由 `70` 项扩至 `77` 项，自动补货扩至 `11` 类 / `15` 通道，80 项缩放滑块不变，完全兼容旧存档，无重开档或配置破坏）：
  1. **本岛像素横轴舆图 V2（`#625` / PR `#629`）**：局内按 `Tab` 暂停速览或点 `Esc` 暂停菜单右上角像素卷轴展开；默认居中君主的可拖动精细地形详图 + 全岛总览双视图（跨重启持久化 `IslandMapDetailedView` 偏好），复用原生 `UIMapIcon` 无圆圈裸标、罗马数字等级、实时森林带、古铜卷轴外框与严格零文字悬停纯图标木牌；F5「世界」页新增「本岛详情舆图」开关；
  2. **诸葛亮（卧龙草庐三顾）+ 流马辎重 + 木牛扩格犁地 + 借东风（`#603` / PR `#616` + `#630` / PR `#631`）**：单机非挑战所有原版世界非主岛生成卧龙草庐，3×1 宝石三顾请出 `40 PPU` 精修诸葛亮；流马以 `6.0` 格/秒自动拉运最多 6 桶油桶、回运边疆工具并为前线工地送建材推进建造；1/2 级农舍配木牛与御牛农夫扩格犁地；观星案 10 金币祈风与血月自动点亮北斗七星、地面火区青风外延 1 格；F5「世界」页新增「诸葛亮 · 木牛流马」开关；
  3. **农牧渔饲养场与水上围网鱼塘（`#618` / PR `#622` + `#630` / PR `#631`）**：2 级农舍墙内空地 12 金币木牌建造（与木牛防重叠共存），含 5 套跨世界小动物混养、原创奶油白/暖燕麦小绵羊、`40 PPU` 精修饲养员、原版 `Pow-Recolor` 染色补高 `1.18×` 外翼一人高草堆叉草北欧马夫双人协同，以及水上围网鱼塘与水下小鱼苗群，温和产金归属母农舍；F5「世界」页新增「农牧渔饲养场」开关；
  4. **埃及生态与经济/视觉全面增强（`#589/#591/#593/#602/#604/#606/#608/#611`）**：埃及单机开放「跨世界坐骑」并新增底部 3 座探索岛（Land 7/8/9：26 只非埃及坐骑、希腊神话坐骑统一 3 钻解锁、7 号岛狂战士隐士与剪影、每岛 4×7 钻一次性宝石箱）；跨世界移植埃及拆迁隐士（希腊 14 号岛 + 全非埃及世界非 1 岛森林附 1×3 钻补给箱）；自动补货新增「埃及卷轴 · 书铺」（`ShopArtisan`，仅埃及，1–10 本）与「铁匠铺 · 大铁剑」（`ShopForge`，全生态，1–10 把）；埃及半数平民升级为 1.5× 北欧持矛武装农夫；银行助手升级按农舍动态独占锁定、回城抛币交接动画与 10 套 Gate-2 身份像素传送门特效；
  5. **Mac 2.4.7 Mono 120 FPS 优化与跨端热路径加速（`#605` / PR `#615` + `#619` / PR `#627`）**：`launcher.command` 默认启用 `MONO_GC_PARAMS=incremental=1`，Mac 2.4.7 Mono 同步沿用 F5「物理多线程加速」开关执行 `MONO_ST42` 物理迭代调优（`velocityIterations=4 / positionIterations=2`）与高刷帧率解锁（`MonoFramePacing`），`OhMyMods.PublicizerPatcher` 内置 5 规则隔离 `MacMonoHotPath` Cecil 预加载重写（`ClearTextureConstName` / `RenderListOverride` / `RenderMainCamCleanup` / `WorldUpdateSeasonValues` / `ScannerAndParallaxEarlyOut`，可由 `OHMYMODS_DISABLE_MACMONO_HOTPATH=1` 一键回退），修复 4 处 `#if IL2CPP` 宏漂移并为全 7 端共享埃及 `Lurker` 空间索引优化；
  6. **高危稳定性、人口口径与存盘修复（`#585/#597/#599/#601/#610/#623/#626`）**：人口 HUD 与补货计数排除塔上弓/弩重复计入并独立拆分「狂战士队长」；修复死地随从 Mono JIT 移速暴走、对象池复用弓箭手 `Mover` 状态残留、`DefenseSpacing` `ref Wait __result` 传播、重盾 `FrontContact.Stop` float32 比较与缩放角色 `Mover` Y 轴恢复（解决狂战士卡家门口）；修复埃及骑士护卫 `FastSpawn` 漏登记 `Pool.origin` 与离岛卸载空引用；修复原版埃及 DLC `GhostHintTrigger.ApplyData` 子目录置空 NRE 导致重进 7 岛永久存盘失败、首次登非 0 号岛 `island.land == 0` 引起英雄/宝石箱拒存与冷重载指纹失配、密林/2× 塔位 7 岛宝箱 `no-walkable-placement` 及 `SharedBankNative.SyncGate` IL2CPP 读回误报。
  整批包含多项向后兼容新功能且无旧存档/配置不兼容破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.8.1` → **`11.9.0`**。
- 本批在单一 GitHub Release `v11.9.0` 同时提供两份**100% 独立纯 Mod 正式包**（均严禁含任何游戏本体、`Assembly-CSharp.dll`、预生成 `interop`、个人配置或存档）：
  1. **Windows 2.5.1 x64（IL2CPP）**：`KingdomEnhancedMod_v11.9.0_Windows251_x64.zip`（沿用 BepInEx `6.0.0-be.793`、CoreCLR `6.0.7`、Unity `6000.3.8f1` 运行库与正式 `KingdomEnhancedMod.dll`）；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.9.0_Mac247_Mono.zip`（开源 BepInEx `6.0.0-be.793` Unity.Mono + Doorstop `4.6.0` + 干净 `BepInEx.cfg` + 新版 5 规则 `OhMyMods.PublicizerPatcher.dll` + 插件目录严格 4 DLL / 5 个冲突 BCL shim 0 残留 + 含 `MONO_GC_PARAMS=incremental=1` 的 `launcher.command` + `THIRD_PARTY_LICENSES.txt`）。
  Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 2.4.5 私有内测独立演进（已至 `android-245-beta.9`），不随本批公开捆绑。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、双端 DLL 元数据（`11.9.0.0`）、日志 `build=11.9.0`、Git 标签 `v11.9.0`、两份发布包名、`RELEASE_MANIFEST_v11.9.0*.json`、`release/MOD_V11.9.0版本更新说明.txt` 与 `release/MOD_V11.9.0功能与玩法说明.md` 统一使用 `11.9.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、双包体积、SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟（核验 `MacMonoHotPath` 5/5、`[Mono smoke JSON] ok=true`、0 Error 与沙盒无损还原）及 Windows 镜像同步情况以 Issue #632 发布关口实测回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验两份 ZIP 内 `KingdomEnhancedMod.dll`（及 Mac `OhMyMods.PublicizerPatcher.dll`）的 `AssemblyInformationalVersionAttribute` 精确等于 `11.9.0+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中后再打标发布。Steam 联机双人模式、Intel x86_64 实体 Mac、Windows 2.5.1 现场首启生成 `interop` 及各项新玩法多岛跨季长局实玩均如实列为持续观察边界，不以发版代替未验边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono 双端 11.9.1 批次（2026-12-15 · PATCH 兼容修复）

- 基于 `v11.9.0`（`8357cdeb`）之后唯一已合入的纯兼容性修复提交 `6ad8f5fe`（PR `#636` / Issue `#634`），发布 **Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono 双端 `v11.9.1` PATCH 兼容补丁**：
  1. **适配 Steam Windows 官方 2.5.3（BuildID `27314101`）**：将 `il2cpp/Patch_HeavyShieldRebound.cs` 中 `Troll` 与 `Lurker` 的 `_PauseMotion_d__*` 协程状态机绑定由编译期硬编码（2.5.1 为 `Troll._PauseMotion_d__117` / `Lurker._PauseMotion_d__123`，2.5.3 后移为 `Troll._PauseMotion_d__119`）改为运行时经 `PauseMotionBinding.Resolve` 动态解析并缓存委托，彻底修复 `v11.9.0` 在 Windows 2.5.3 下宝石盾卫格挡贪婪怪击退反弹静默失效的问题；
  2. **双端基线对齐**：同一份 Windows x64 纯 Mod 包经运行时动态解析同时兼容 **Windows 2.5.1 – 2.5.3**（Unity `6000.3.8f1` / IL2CPP `metaVer=39` / BepInEx `6.0.0-be.793`）；Mac 2.4.7 Mono 侧同步从同一最终 `v11.9.1` 提交干净重编打包以保持双端版本与基线一致。
  整批仅包含兼容性修复，无新增玩法功能且无存档/配置不兼容破坏，按整批最高变更类型递增一次 PATCH：`11.9.0` → **`11.9.1`**。
- 本批在单一 GitHub Release `v11.9.1` 同时提供两份 **100% 独立纯 Mod 正式包**与全量适用的《MOD V11.9.0 玩法图鉴》（HTML / PDF 共 4 份附件，严禁含任何游戏本体、`Assembly-CSharp.dll`、预生成 `interop`、个人配置或存档）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.9.1_Windows251-253_x64.zip`（沿用 BepInEx `6.0.0-be.793`、CoreCLR `6.0.7`、Unity `6000.3.8f1` 运行库与正式 `KingdomEnhancedMod.dll`）；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.9.1_Mac247_Mono.zip`（开源 BepInEx `6.0.0-be.793` Unity.Mono + Doorstop `4.6.0` + 干净 `BepInEx.cfg` + 5 规则 `OhMyMods.PublicizerPatcher.dll` + 插件目录严格 4 DLL / 5 个冲突 BCL shim 0 残留 + `launcher.command` + `THIRD_PARTY_LICENSES.txt`）。
  Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`，Android 2.4.5 私有内测独立演进。本批无玩法改动，玩法文字说明沿用 `release/MOD_V11.9.0功能与玩法说明.md`，视觉图鉴沿用随 Release 附带的 `MOD_V11.9.0玩法图鉴.html/.pdf`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、双端 DLL 元数据（`11.9.1.0`）、日志 `build=11.9.1`、Git 标签 `v11.9.1`、双包文件名与 `release/MOD_V11.9.1版本更新说明.txt` 统一使用 `11.9.1`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、包体积、SHA256、Mac 洁净解包冒烟与 Windows 镜像回执以 Issue #637 发布关口实测回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验两份 ZIP 内 `KingdomEnhancedMod.dll`（及 Mac `OhMyMods.PublicizerPatcher.dll`）的 `AssemblyInformationalVersionAttribute` 精确等于 `11.9.1+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中并经 Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原后再打标发布。Windows 2.5.3 独立沙盒实跑复验（由总控在发版后统一执行）、Steam 联机双人模式、Intel x86_64 实体 Mac 及各世界长局实玩均如实列为持续观察边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono + Android 2.4.5 三端 11.10.0 批次（2026-12-16）

- 基于 `v11.9.1`（`eeeb11d7`）至 `origin/release/v9.5.13 @ 5046fea5` 已合入的全部 11 笔提交，同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）**、**Mac 2.4.7 Mono（Universal 2 / ARM64）** 与 **Android 2.4.5 纯 Mod（产物 A）** 三端正式版（本机私有内测同步基于同一最终合入 SHA 打包 `android-245-beta.11`，严格仅本机归档不公开上传）。本批包含多项向后兼容新功能、美术/地图重构与性能/体验修复（桌面按世界独立配置档由 `77` 项扩至 `81` 项，自动补货扩至 `13` 类 / `17` 通道，80 项缩放滑块不变，完全兼容旧存档，无重开档或配置破坏）：
  1. **埃及希腊战船移植 + 埃及举旗 5 档扩编与 3 组平衡坐骑光环（`#642` / PR `#647`）**：F5「世界」页（及 Android 2.4.5 面板）新增「埃及舰队小船」（石/铁城墙科技自动配给 2/4 艘希腊战船，单侧通关自动集结威胁侧，举旗随队推进）与「埃及举旗强化」（5 档神器编队基础人数 7–12 人、随坐骑流派额外 +0/+1/+2，3 组平衡坐骑流派覆盖全部 46 种坐骑并完整覆盖宝石盾卫/火枪/弩手/英雄射手），均为仅埃及可用且埃及默认开启；
  2. **自动补货新增「狂战士隐士塔」与「骑士隐士塔」（`#650` / PR `#654`）**：F5「自动补货」页扩至 `13` 类 / `17` 通道，新增全生态可用的「狂战士隐士塔自动补货」与「骑士隐士塔自动补货」（均默认关闭，归入 T3 优先级，走双倍金库付款；Android 同步配置持久化与运行时钩子）；
  3. **骑士风格分配面板分翼作用域（`#644` / PR `#645`）**：F5「骑士」页新增「全岛 / 左侧 / 右侧」作用域切换，支持按左右防线分别调整六国骑士风格配比；
  4. **长按连续购买纳入 4 金币外墙派骑士出征旗（`#646` / PR `#648`）**：开启「长按连续购买」后，外墙 `PayableBorder` 4 金币派骑士出征旗亦支持长按连续派兵；
  5. **诸葛木牛流马 40 PPU 升级与方案 B 农业循环（`#649` / PR `#653`）**：木牛与流马全面升级 `40 PPU` 精绘，落地木牛方案 B 多格顺畅耕作、停机摘帽歇息、丰收擦汗播种与回运粮袋完整农业循环；同步包含 Android 端 `ZhugeLiumaRuntime` 规避裁剪 `Rigidbody2D.get_simulated` 修复（`#639` / PR `#640`）；
  6. **埃及 3 座坐骑岛暖沙全彩原画 + 方案 B 凹弧群岛 + 大地图秒开瘦身（`#651` / PR `#655` + `#652` / PR `#656`）**：消除跨世界多岛打开大地图空白延迟与 `4.64M-px` 主线程解码卡顿；埃及 3 座坐骑探索岛升级暖沙全彩像素原画、埃及专属地标与方案 B 自然凹弧排布；
  7. **本岛像素横轴舆图精修 & 桑基鱼塘 Style A 重绘与防误刷修复（`#641` / PR `#643` + PR `#660` + `#657` / PR `#661`）**：精修本岛像素横轴舆图布局与视觉层级；农牧渔桑基鱼塘全套升级 Style A 原版无描边大色块提亮重绘与扩建木牌 v2 去白边悬吊木匾，并禁止冬天与未满田农场误刷扩建木牌（防止开春抢占原版农田位，已建鱼塘冬日正常运作）。
  整批包含多项向后兼容新功能且无旧存档/配置不兼容破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.9.1` → **`11.10.0`**（独立整数段，`9` 后递增至 `10`）。
- 本批在单一 GitHub Public Release `v11.10.0` 同时提供三份 **100% 独立纯 Mod 正式包**（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.10.0_Windows251-253_x64.zip`（BepInEx `6.0.0-be.793` + CoreCLR `6.0.7` + Unity `6000.3.8f1` 运行库 + `KingdomEnhancedMod.dll`）；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.10.0_Mac247_Mono.zip`（开源 BepInEx `6.0.0-be.793` Unity.Mono + Doorstop `4.6.0` + 干净 `BepInEx.cfg` + 5 规则 `OhMyMods.PublicizerPatcher.dll` + 插件目录严格 4 DLL / 5 个冲突 BCL shim 0 残留 + `launcher.command` + `THIRD_PARTY_LICENSES.txt`）；
  3. **Android 2.4.5 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.10.0_Android245_PureMod.zip`（仅含最终同源 SHA 编译的 `OhMyMods.AndroidProbe.dll` + SHA-256 校验 + 中文安装与版本说明；一体化私测 APK `android-245-beta.11` 严格仅保留本机 `.local/releases/android-245-beta.11/`，不入仓亦不公开上传）。
  Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识与既有测试兼容）、三端程序集 `AssemblyFileVersion`（`11.10.0.0`）与 `AssemblyInformationalVersion`（`11.10.0+<最终合入SHA>`）、Git 标签 `v11.10.0`、三份发布包名、`RELEASE_MANIFEST_v11.10.0*.json`、`release/MOD_V11.10.0版本更新说明.txt` 与 `release/MOD_V11.10.0功能与玩法说明.md` 统一使用 `11.10.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、三包体积与 SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原、本机 `android-245-beta.11` 封包回执及 Windows 镜像同步情况以 Issue #662 发布关口实测回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验全部三份公开 ZIP 内 DLL 元数据精确等于 `11.10.0+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中后再打标发布。Steam 联机双人模式、Intel x86_64 实体 Mac、Windows 2.5.3 现场首启生成 `interop`、Android 2.4.5 实机安装 `beta.11` 及各项新玩法多岛跨季长局实玩均如实列为持续观察边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono 双端 11.11.0 批次（2026-12-16）

- 基于 `v11.10.0`（`54f5ca17`）至 `origin/release/v9.5.13 @ 3e40cc74` 已合入的全部 3 笔提交，同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）** 与 **Mac 2.4.7 Mono（Universal 2 / ARM64）** 双端正式版（本批不额外打 Android 公开包或私有 APK，Android 2.4.5 纯 Mod 公开包保持 `v11.10.0`，但全 7 路构建与 Android `AdapterTests --strict` 仍须零回归通过）。本批包含大型向后兼容玩法重构与默认参数修正（桌面按世界独立配置档保持 `81` 项、自动补货保持 `13` 类 / `17` 通道、缩放滑块保持 `80` 项，完全兼容旧存档，无重开档或坏档风险）：
  1. **新档默认箭塔基底密度回调 `2× → 1×`（`#664` / PR `#665`）**：将 `TowerSpotMultiplier` 新档默认值从 `2f` 调回 `1f`，与墙基默认密度对齐，避免新档箭塔基座过度挤占城内商店与农田空位；旧档既有配置与 F5「世界」页 `1–4` 滑块范围保持不变；
  2. **诸葛亮「七星石台·重檐观星阁」双槽商店 + `FarmSpecialistCitizen` 共用真市民底座 + 平民拾取转职木牛（`#658` / PR `#666`）**：三顾茅庐解锁后在城内/空地建起原创 12 格分层动效观星阁——左槽 **10 金币**祈风借东风（血月仍自动点亮北斗七星），右槽每岛独立 **10 金币**首开流马与机关坊、解锁后 **8 金币/台**购入木牛（已接入长按连续购买并按本岛可用 1/2 级农舍数做满编保护）；无业村民 `Peasant` 拾取地面木牛工具经原生 `ToolScythe → Farmer` 通道转职为御牛农夫，按农舍精确 `+1` 扩格耕地，冬天、夜晚或遇威胁时退回庇护点休闲（墙内 2 级农舍回所属农舍中心停牛散步观望，1 级或墙外农舍回营火中心）；
  3. **桑基鱼塘强前置已有木牛的 2 级农场 + 饲养员/马夫真市民化与 4 金币复购（`#659` / PR `#667`）**：新建扩建木牌须同时满足非冬季、原版农田已铺满且该 2 级农舍已有木牛（左右空位自由择优不绑同侧，旧档已建鱼塘平滑保留）；饲养员与马夫升级为共用 `FarmSpecialistCitizen` 真市民，**12 金币**首建（及旧档首载）免费出 **1 桶 + 1 叉**供无业村民 `Peasant` 拾取转职，丢失后可于鱼塘木桩 **4 金币**复购缺失工具；具备原生 `Wallet` 吸币与受击掉币护盾，冬日白天照常运作，夜晚与怪潮步行撤回所属墙内 2 级农舍中心（墙外回营火）错开走廊散步观望休闲。
  整批包含大型向后兼容新玩法与机制升级且无旧存档/配置不兼容破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.10.0` → **`11.11.0`**。
- 本批在单一 GitHub Public Release `v11.11.0` 提供两份 **100% 独立纯 Mod 正式包**（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.11.0_Windows251-253_x64.zip`（BepInEx `6.0.0-be.793` + CoreCLR `6.0.7` + Unity `6000.3.8f1` 运行库 + `KingdomEnhancedMod.dll`）；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.11.0_Mac247_Mono.zip`（开源 BepInEx `6.0.0-be.793` Unity.Mono + Doorstop `4.6.0` + 干净 `BepInEx.cfg` + 5 规则 `OhMyMods.PublicizerPatcher.dll` + 插件目录严格 4 DLL / 5 个冲突 BCL shim 0 残留 + `launcher.command` + `THIRD_PARTY_LICENSES.txt`）。
  Android 2.4.5 纯 Mod 公开包保持 `v11.10.0`，Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、双端程序集 `AssemblyFileVersion`（`11.11.0.0`）与 `AssemblyInformationalVersion`（`11.11.0+<最终合入SHA>`）、日志 `build=11.11.0`、Git 标签 `v11.11.0`、双包文件名、`RELEASE_MANIFEST_v11.11.0*.json`、`release/MOD_V11.11.0版本更新说明.txt` 与 `release/MOD_V11.11.0功能与玩法说明.md` 统一使用 `11.11.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、双包体积与 SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原及 Windows 镜像同步情况以 Issue #668 发布关口实测回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验两份公开 ZIP 内 `KingdomEnhancedMod.dll`（及 Mac `OhMyMods.PublicizerPatcher.dll`）的 `AssemblyInformationalVersionAttribute` 精确等于 `11.11.0+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中后再打标发布。Steam 联机双人模式、Intel x86_64 实体 Mac、Windows 2.5.3 现场首启生成 `interop` 及观星阁/真市民转职/鱼塘木牛前置在全世界多岛跨季长局中的实玩表现均如实列为持续观察边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono + Android 2.5.3 / 2.4.5 全端 11.12.0 批次（2026-12-19）

- 基于 `v11.11.0`（`032cf673`）至 `origin/release/v9.5.13 @ 9ec78e5d` 已合入的全部 29 笔主线合并（含 41 笔提交），同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）**、**Mac 2.4.7 Mono（Universal 2 / ARM64）**、**Android 2.5.3 纯 Mod（产物 A）** 与 **Android 2.4.5 纯 Mod（产物 A）** 全端正式版（本机私有内测同步基于同一最终合入 SHA 打包 `android-253-beta.4` 与 `android-245-beta.14`，严格仅本机归档不公开上传），并随附《MOD V11.12.0 玩法图鉴》（HTML / PDF）。本批包含跨世界神器与 5 槽悬浮队列、特色怪物挑战、同版 Mod 联机核心能力、Android 2.5.3 完整适配与局域网直连实验开关以及大批美术/体验修复（桌面按世界独立配置档由 `81` 项扩至 `86` 项，Android 面板与本地总计 `101` 项设备配置，80 项缩放滑块不变，完全兼容旧存档，无重开档或坏档风险）：
  1. **跨世界神器神龛 & 5 槽多神器悬浮队列轮盘（`#691 / #697 / #700 / #702`）**：北欧/希腊/埃及神器互通（F5「神器」/ Android「玩家」新增「跨世界神器」开关，默认开启），三世界专属 5 槽扩展雕像按 `12/24/36/48/60` 金币阶梯解锁（侧台 `1` 金币循环切换激活槽数，注意从上限切回 `0` 会清空当前全部悬浮神器且不可自动恢复），最多支持 `1` 手持 + `5` 悬浮，原版 12 神器全彩奖赏图元、呼吸光晕、48 槽星尘拖尾、海拉 6 帧魂火与独立后台冷却，跨岛持久化保存，桌面 `Q`/`P` 与安卓 0 px 居中触控「轮换」切换；
  2. **特色怪物挑战玩法（`#707`，PR `#709 / #711 / #715`）**：桌面 F5「战斗」与 Android「世界」双端上线默认关闭的「怪物血量两倍」（伤害折半带奇偶余数累加，保普通小怪面具与巨人阶位，即时生效）与「普通贪婪狂化膨胀」（首次破面具或受到致命伤时有概率经 1.8 秒 18 帧实血变身为巨人，起始日 `1–50` 天默认 `10` 天并在后续 40 天线性增长，常规上限 `1–20%` 默认 `5%`，血月 ×1.5 封顶 `25%`，最多 3 只并发变身，支持联机同步）；
  3. **双端同版 Mod 联机与分屏核心（`#706` 阶段一+二，PR `#708 / #710 / #712 / #713 / #716`）**：建立共享 `CoopRpcTransport` 联机总线、主机配置纯内存自动同步 `CoopConfigSync`（不改写客机磁盘配置）、客机 F5 面板只读分层保护，并解禁跨世界神器神龛、多神器悬浮队列、跨世界已有坐骑及贪婪狂化变身的同版 Mod 双端联机同步（需主客均安装 `v11.12.0`；英雄弓/火枪/重盾与扩展坐骑岛联机留待后续版本）；
  4. **Android 2.5.3 正式适配 + 顶部双行日历 HUD + 局域网 IP 直连实验开关（`#635 / #699 / #703 / #714`，PR `#717`）**：完整支持 Android `2.5.3`（`versionCode=25978` / `KTC_GAME_250` / `android-253-ca4d`），同步升级顶部 PC 同款双行日历/金库/钻石/外墙 HUD、左侧贴边常驻人数表与左下金冠球停靠，并在 Android「主页」新增默认关闭的「局域网 IP 直连联机（实验性，UDP 37200，限同版本 Android 互连）」开关；
  5. **诸葛亮观星台方案 C + 32 PPU 木牛流马重绘 & 大批体验与渲染修复（`#658 / #670 / #672 / #673 / #676 / #679 / #681 / #683 / #687 / #688 / #692 / #693 / #704`）**：观星台升级方案 C 并严控城墙领地内放置、外墙脚手架不再触发商店闪拆、木牛与流马按原生 `32 PPU` 重绘并修复观星台/木牛/流马/桑基鱼塘 Z 与 `sortingOrder` 平面；补齐希腊赫尔墨斯灵魂防丢与一键「补齐赫尔墨斯灵魂」按钮；Android 经济页补齐狂战士/骑士隐士塔自动补货至 13 类 / 17 通道；修复 Android 2.4.5 希腊 4 神明大岛解锁死锁、埃及 3 坐骑岛放大收紧布局与未登岛剪影预览、移植盾墙门禁、自动补货商店过滤/新建刷新/安全侧暂停近战等。
  整批包含多项大型向后兼容新系统与跨端适配，且无旧存档或配置不兼容破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.11.0` → **`11.12.0`**。
- 本批在单一 GitHub Public Release `v11.12.0` 提供四份 **100% 独立纯 Mod 正式包**与《MOD V11.12.0 玩法图鉴》（HTML / PDF）（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.12.0_Windows251-253_x64.zip`；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.12.0_Mac247_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.12.0_Android253_PureMod.zip`（仅含最终同源 SHA 编译的 2.5.3 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）；
  4. **Android 2.4.5 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.12.0_Android245_PureMod.zip`（仅含最终同源 SHA 编译的 2.4.5 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）。
  一体化私测 APK `android-253-beta.4` 与 `android-245-beta.14` 严格仅保留本机 `.local/releases/`，不入仓亦不公开上传。Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、四端程序集 `AssemblyFileVersion`（`11.12.0.0`）与 `AssemblyInformationalVersion`（`11.12.0+<最终合入SHA>`）、Git 标签 `v11.12.0`、四份发布包名、`RELEASE_MANIFEST_v11.12.0*.json`、`release/MOD_V11.12.0版本更新说明.txt` 与 `release/MOD_V11.12.0功能与玩法说明.md` 统一使用 `11.12.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、四包体积与 SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原、本机 `android-253-beta.4` / `android-245-beta.14` 封包回执及 Windows 镜像同步情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验全部四份公开 ZIP 内 DLL 元数据精确等于 `11.12.0+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中后再打标发布。Steam 双人联机长局实玩、Android 双机局域网直连实测、Intel x86_64 实体 Mac、Windows 2.5.3 现场首启生成 `interop` 及后续待解禁的英雄弓/火枪/重盾/扩展岛联机均如实列为持续观察与既定边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono + Android 2.5.3 / 2.4.5 全端 11.13.0 批次（2026-12-20）

- 用户全权授权基于 `v11.12.0`（`0cf5dba1`）至 `origin/release/v9.5.13 @ ea5afc98` 已合入的精准 3 笔主线合并（PR `#719` / `#720` / `#721`，合计 3 笔提交），同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）**、**Mac 2.4.7 Mono（Universal 2 / ARM64）**、**Android 2.5.3 纯 Mod（产物 A）** 与 **Android 2.4.5 纯 Mod（产物 A）** 四端正式版，完成 `#706` 梯队 1 + 梯队 2 双端同版 Mod 联机与分屏双人收官（桌面按世界独立配置档保持 `86` 项，Android 设备配置保持 `101` 项，内置资源保持桌面 `336` 份 / Android `90` 份，零新增 `[HarmonyPatch]` 类，完全兼容旧存档）：
  1. **英雄弓箭手双端联机与分屏支持（`#706` S5 / PR `#719`）**：经 `CoopRpcTransport.ChannelHeroArcher = 4` 解禁在线主机权威招募/档案/战斗增强与客机只读镜像（动态 `NetID` 左右英雄身份、视觉与动画同步、无 `CRPCStamp` 镜像商店、8 金币远程托管购买仲裁与退款，客机零本地档案读写）；
  2. **火枪手双端联机与分屏支持（`#706` S6 / PR `#720`）**：经 `CoopRpcTransport.ChannelMusketeer = 5` 实现分页快照同步、客机 4 金币远程托管购买仲裁（含主机菜单保活 `playingOrInMenuWithClient` 与本地分屏 4 槽按 `payer` 隔离）、客机火枪手/枪架视觉与纯视觉开火弹道表现，并放开在线主机火枪手身份、存档、货架保护、自动补货与火枪手举旗后排扩编；
  3. **宝石重盾卫双端联机与分屏支持（`#706` S7 / PR `#721`）**：经 `CoopRpcTransport.ChannelHeavyShield = 6` 实现 44 字节快照与 12 字节动作/格挡/震波特效环形队列、5 付款点（4/2 宝石 + 6 金币）双币种客机托管购买仲裁与拒绝/超时退款、客机未领已购盾牌视觉镜像、主机菜单保活及外墙失守撤店保护，并实现远端客机 P2 与本地分屏 P1/P2 战旗重盾护卫平权。
  整批包含三项主要向后兼容联机新功能，且无旧存档、既有配置或既有存档 schema 破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.12.0` → **`11.13.0`**。
- 本批在单一 GitHub Public Release `v11.13.0` 提供四份 **100% 独立纯 Mod 正式包**并随附《MOD V11.13.0 玩法图鉴》（HTML / PDF）（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.13.0_Windows251-253_x64.zip`；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.13.0_Mac247_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.13.0_Android253_PureMod.zip`（仅含最终同源 SHA 编译的 2.5.3 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）；
  4. **Android 2.4.5 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.13.0_Android245_PureMod.zip`（仅含最终同源 SHA 编译的 2.4.5 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）。
  一体化私测 APK `android-253-beta.5` 与 `android-245-beta.15` 严格仅保留本机 `.local/releases/`，不入仓亦不公开上传。Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、四端程序集 `AssemblyFileVersion`（`11.13.0.0`）与 `AssemblyInformationalVersion`（`11.13.0+<最终合入SHA>`）、Git 标签 `v11.13.0`、四份发布包名、`RELEASE_MANIFEST_v11.13.0*.json`、`release/MOD_V11.13.0版本更新说明.txt` 与 `release/MOD_V11.13.0功能与玩法说明.md` 统一使用 `11.13.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、四包体积与 SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原、本机 `android-253-beta.5` / `android-245-beta.15` 封包回执及 Windows 镜像同步情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验全部四份公开 ZIP 内 DLL 元数据精确等于 `11.13.0+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中后再打标发布。Steam 双人联机跨岛长局实玩、Android 双机局域网直连实测、Intel x86_64 实体 Mac、Windows 2.5.3 现场首启生成 `interop`，以及留待 Issue `#722` 后续版本落地的梯队 3 重型原创玩法联机（扩展坐骑岛、农牧渔饲养场、诸葛木牛流马、埃及舰队/举旗强化、本岛舆图/天朝宫廷及普通弩手/英雄弓手举旗后排在线扩编）均如实列为持续观察与既定边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono + Android 2.5.3 / 2.4.5 全端 11.14.0 批次（2026-12-20）

- 用户全权授权基于 `v11.13.0`（`17ea9481`）至 `origin/release/v9.5.13 @ a136c669` 已合入的全部 6 笔主线合并（PR `#724`–`#729`，`#722` 梯队 3 全部 6 片收官），同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）**、**Mac 2.4.7 Mono（Universal 2 / ARM64）**、**Android 2.5.3 纯 Mod（产物 A）** 与 **Android 2.4.5 纯 Mod（产物 A）** 四端正式版，宣告 `#706`（梯队 1+2）+ `#722`（梯队 3）全部 14 个联机 PR 圆满收官（单一共享总线 `CoopRpcTransport` 覆盖 `Channel 1..13`，零新增 `CRPCHeader.RegisterComponents` 尾槽、零新增 `[HarmonyPatch]` 类，桌面按世界独立配置档保持 `86` 项，Android 设备配置保持 `101` 项，内置资源保持桌面 `336` 份 / Android `90` 份，完全兼容旧存档）：
  1. **城墙维修工联机与分屏支持（`#722` S1 / PR `#724`，`Channel 9`）**：28 字节快照同步状态与左右外墙 `initialHitPoints` 镜像（客机绝不改写 `hitPoints`，换墙/拆墙/切岛/断线安全还原，F5 与日历 HUD 同步投影主机状态）；
  2. **金币邮差联机与分屏支持（`#722` S2 / PR `#725`，`Channel 10`）**：42B 快照 + 23B 姿态 + 10–26B 飞币/传送 FX + 幂等购买仲裁、分屏按付款人隔离凭据、客机零 `PlayerPrefs` 写盘，并在在线全链路排除玩家受控骑士钱包防止投递丢币；
  3. **诸葛亮核心联机与分屏支持（`#722` S3 / PR `#726`，`Channel 11`）**：三顾茅庐（1 宝石）与观星台左槽祈福（10 金币）双币种仲裁、孔明人物姿态同步、借东风扫火特效与北斗七星天空演出及血月自动借东风同步，客机零 `PlayerPrefs` 写盘；
  4. **诸葛工坊、木牛流马与通用农田专员客机镜像（`#722` S4 / PR `#727`，复用 `Channel 11`）**：右槽 10 金币解锁 → 8 金币木牛工具双价仲裁与切价退票、木牛与流马小火车/在途货物客机镜像，以及通用 `FarmSpecialistCitizen` 客机镜像底座；
  5. **农牧渔饲养场 & 桑基鱼塘联机与分屏支持（`#722` S5 / PR `#728`，`Channel 12`）**：最多 8 座农舍快照 + 按 `FarmKey` 精确仲裁 12 金币首建 / 4 金币复购、复用 `FarmSpecialistCitizen` 按确定性 `PenSeed` 同步围栏/鱼塘投喂/鱼群跃起/干草与换色马夫动画，客机撤牌前 `DetachClientPayable` 防抢购吞币；
  6. **跨世界扩展岛与坐骑岛宝石箱奖励联机与分屏支持（`#722` S6 / PR `#729`，`Channel 13`）**：`<=72B` 快照同步扩展岛地图槽位与至多 4 个活跃宝石箱、客机在 `LoadWorldFromHostStream` 期间同步提供只读内存 `LevelConfig` 防止 `Land 11/13/14` 越界断线、客机只读世界地图禁切岛与 `MapTimelineMenuGreece` 实时刷新，同时保持 `ExtensionIslandRuntime.TryScope` 仅单机以零干扰全部 26 处 `Patch_Palace*` 宫廷调用点。
  整批包含六项大型向后兼容联机新功能，且无旧存档、既有配置或既有存档 schema 破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.13.0` → **`11.14.0`**。
- 本批在单一 GitHub Public Release `v11.14.0` 提供四份 **100% 独立纯 Mod 正式包**并随附《MOD V11.14.0 玩法图鉴》（HTML / PDF）（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.14.0_Windows251-253_x64.zip`；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.14.0_Mac247_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.14.0_Android253_PureMod.zip`（仅含最终同源 SHA 编译的 2.5.3 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）；
  4. **Android 2.4.5 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.14.0_Android245_PureMod.zip`（仅含最终同源 SHA 编译的 2.4.5 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）。
  一体化私测 APK `android-253-beta.6` 与 `android-245-beta.16` 严格仅保留本机 `.local/releases/`，不入仓亦不公开上传。Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、四端程序集 `AssemblyFileVersion`（`11.14.0.0`）与 `AssemblyInformationalVersion`（`11.14.0+<最终合入SHA>`）、Git 标签 `v11.14.0`、四份发布包名、`RELEASE_MANIFEST_v11.14.0*.json`、`release/MOD_V11.14.0版本更新说明.txt` 与 `release/MOD_V11.14.0功能与玩法说明.md` 统一使用 `11.14.0`。
- 此条仅登记版本决定，不预付发布状态；实际 tag、GitHub Release、四包体积与 SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原、本机 `android-253-beta.6` / `android-245-beta.16` 封包回执及 Windows 镜像同步情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验全部四份公开 ZIP 内 DLL 元数据精确等于 `11.14.0+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中后再打标发布。Steam 双人联机跨岛长局实玩、Android 双机局域网直连实测、Intel x86_64 实体 Mac、Windows 2.5.3 现场首启生成 `interop`，以及仍保持仅单机的功能边界（如 `Patch_Palace*` 十金币天朝宫廷、自动上门收税、以及举旗后排中普通弩手与英雄弓手在线扩编）均如实列为持续观察与既定边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono + Android 2.5.3 / 2.4.5 全端 11.15.0 批次（2026-12-22）

- 用户已授权基于 `v11.14.0`（`caab5260`）至 `origin/release/v9.5.13 @ 182f0b9e` 已合入的精准 3 笔主线合并（PR `#732` / `#735` / `#736`），同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）**、**Mac 2.4.7 Mono（Universal 2 / ARM64）**、**Android 2.5.3 纯 Mod（产物 A）** 与 **Android 2.4.5 纯 Mod（产物 A）** 四端正式版（桌面按世界独立配置档保持 `86` 项，Android 设备配置保持 `101` 项，内置资源由桌面 `336` / Android `90` 扩至桌面 **`338`** / Android **`92`**，Android Harmony Hook owners 更新为 `2.5.3=521` / `2.4.5=522` / `2.4.0=485`，共享联机总线 `CoopRpcTransport` 扩至 `Channel 1..14`，完全兼容旧存档）：
  1. **埃及/希腊扩展坐骑岛详情分页器修复（Issue `#731` / PR `#732`）**：`Map & Timeline` 无 `Text` 节点时沿菜单根回退查找动态字体 `Text`（避开 `LocalizedText`/`ContentSizeFitter`/`LayoutElement`），激活并居中/水平翻转纯图标箭头，排除 `KEM_MapResourceIcons_page` 与 `KEM_DetailPager` 防止翻回第 1 页假遮挡，补齐失败路径节点清理与 `view.PageIndex` 同步，解决埃及左右两座未登岛坐骑岛空白、仅中间岛有剪影问题；
  2. **埃及大骑士完整军团编队（Issue `#733` / PR `#735`，`Channel 14`）**：任意世界解析为埃及风格（`style == 5`）的已晋升大骑士（`Knight`，原版 `Squire` 不触发）弓手容量 `_maxArchers` 由 4 扩至 **6**（与既有 2 名阿努比斯战士正交共存），主机自动从安全领土空闲 `Peasant` 转化并补员最多 **2 名**埃及侍从护卫（`Squire_egypt` / `Squire_female_egypt`，初始 2 金币、原版 6 金币上限与普通市民体型，隔离原生骑士计数/占槽/晋升）；紧跟主骑士错开站位（`0.45 / 0.85`）三位一体协同进退、举盾防反与近战劈砍，并在主骑士未无敌且非 `IsInspired()` 时优先替伤；以 `IsStowaway` 随船带走不占船位、跨岛与同岛存读档持久化，阵亡或切风格优雅退回平民，并经 `CoopRpcTransport.ChannelEgyptKnightSquires = 14` 支持同版联机同步；
  3. **幕府武士骑士专属「鸟弹散弹火枪手」随从 + 现役火枪手 `Run v3` 腿部优化（Issue `#734` / PR `#736`，复用 `Channel 5`）**：开启火枪手时，每名幕府武士骑士（`style == 2`）可在原生 4 名普通弓手外额外免费收编最多 **2 名**空闲普通火枪手（`武士—火枪火枪—弓弓弓弓` 站位，含守墙/冲锋/举旗/登船与跨岛持久化）；实装 B1 真鸟弹 5 弹丸扇形散射（`0.75×` 射程、`2.80s` 节拍、单发最多伤 3 名不同地面敌人、近 `5` / 中 `3` / 远 `1` 三段距离伤害，复用 `Channel 5` 新增 `KindSamuraiSnapshot = 7` / `KindBirdshotEvent = 8` 联机同步）；接入 Gate-2 v3 无损 `SamuraiMusketeerAtlas.png`（44 逻辑帧含 28 帧 `combat_cycle` + 16 帧 `Idle/Walk/Run`，32 PPU）与 `SamuraiMusketeerBlastFx.png`（6 帧 `48×32` 鸟弹火焰与翻涌白烟），并覆盖更新 `MusketeerAtlas.png` 仅优化 `Run 20..27` 帧下半身屈膝与亮暗腿表现消除八字腿。
  整批包含两项大型向后兼容特色兵种新玩法与一项关键地图 UI 修复，且无旧存档或既有配置不兼容破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.14.0` → **`11.15.0`**。
- 本批在单一 GitHub Public Release `v11.15.0` 提供四份 **100% 独立纯 Mod 正式包**并随附《MOD V11.15.0 玩法图鉴》（HTML / PDF）（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.15.0_Windows251-253_x64.zip`；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.15.0_Mac247_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.15.0_Android253_PureMod.zip`（仅含最终同源 SHA 编译的 2.5.3 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）；
  4. **Android 2.4.5 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.15.0_Android245_PureMod.zip`（仅含最终同源 SHA 编译的 2.4.5 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）。
  一体化私测 APK `android-253-beta.7` 与 `android-245-beta.17` 严格仅保留本机 `.local/releases/`，不入仓亦不公开上传。Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、四端程序集 `AssemblyFileVersion`（`11.15.0.0`）与 `AssemblyInformationalVersion`（`11.15.0+<最终合入SHA>`）、Git 标签 `v11.15.0`、四份发布包名、`RELEASE_MANIFEST_v11.15.0*.json`、`release/MOD_V11.15.0版本更新说明.txt` 与 `release/MOD_V11.15.0功能与玩法说明.md` 统一使用 `11.15.0`。
- 此条仅登记版本决定，不预付发布状态；实际 PR 合入、tag、GitHub Release、四包体积与 SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原、本机 `android-253-beta.7` / `android-245-beta.17` 封包回执及 Windows 镜像同步情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验全部四份公开 ZIP 内 DLL 元数据精确等于 `11.15.0+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中后再打标发布。Steam 双人联机跨岛长局实玩、Android 双机局域网直连实测、埃及大骑士军团与幕府鸟弹火枪手多岛跨季长局实玩、Intel x86_64 实体 Mac、Windows 2.5.3 现场首启生成 `interop`，以及仍保持仅单机的既定边界（`Patch_Palace*` 十金币天朝宫廷、自动上门收税、举旗后排中普通弩手与英雄弓手在线扩编）均如实列为持续观察与既定边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono + Android 2.5.3 / 2.4.5 全端 11.15.1 批次（2026-12-23 · PATCH 热修）

- 用户已授权基于 `v11.15.0`（`bd6a5fdf`）至 `origin/release/v9.5.13 @ cc2ffb93` 唯一已合入的纯 Bug 修复提交（Issue `#739` / PR `#740`），同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）**、**Mac 2.4.7 Mono（Universal 2 / ARM64）**、**Android 2.5.3 纯 Mod（产物 A）** 与 **Android 2.4.5 纯 Mod（产物 A）** 全端 PATCH 热修正式版（桌面按世界独立配置档保持 `86` 项，Android 设备配置保持 `101` 项，内置资源保持桌面 `338` / Android `92`，Android Harmony Hook owners 更新为 `2.5.3=522` / `2.4.5=523` / `2.4.0=485`（新增 `PatchRoles_JavelinFissionFix+Hooks` 10 目标，仅 `KTC_GAME_248 || KTC_GAME_250`），共享联机总线保持 `Channel 1..14`，完全兼容旧存档）：
  1. **修复埃及标枪兵投掷/拾枪异常裂变与增生（Issue `#739` / PR `#740`，`KTC_GAME_248 || KTC_GAME_250`）**：
     - **堵死同物理步一枪多撞复制**：在 `Arrow.HitObject(GameObject, bool)` 前后补齐标枪 `_hasHit` 守卫与失活后补置 `_hasHit = true`，修复原版标枪落地分支漏置 `_hasHit = true` 导致同物理步多碰撞一枪复制出 2～N 把落地标枪的问题；
     - **隔离战斗落地标枪与商店招募标枪**：在 `Peasant.CanPickupDroppable`、`Peasant.HandleToolPickup` 与 `WarriorPeasant.HandleToolPickup` 区分来源，商店货架标枪（`parentShopRef != null`）照常放行，战斗投掷标枪（`dropper` 为 `Arrow`）严禁平民拾取，并在场上存在活跃空手标枪兵时阻止平民抢捡非角色掉落的无主标枪（覆盖读档/怪掉枪场景）；拦截时安全清理自身 `_target` 与归属自己的 `friendlyClaimer`；
     - **修复标枪兵换目标与禁用时的认领覆写**：追踪活跃空手标枪兵（含 `OnEnable`/`OnDisable`/`SetHasJavelin` 及 `PoolManager.InitPools`/`Managers.PrepareUnload` 清理），在 `JavelinThrower.SetDroppableTarget` 与 `OnDisable`（主机权威门控）中修复原版忽略 `null` 及换目标时盲清他人 `friendlyClaimer` 的缺陷；
     - **禁止木牛流马搬运前线标枪**：`ZhugeLiumaRuntime.ToolAvailable`（`KTC_GAME_248 || KTC_GAME_250`）排除 `Javelin` 标签，杜绝流马将无主战斗标枪运回主城后被平民拾取放大裂变。
  整批仅包含纯 Bug 修复，无新增玩法功能且无存档/配置不兼容破坏，按整批最高变更类型递增一次 PATCH：`11.15.0` → **`11.15.1`**。玩法机制与 `v11.15.0` 完全一致，玩法文字说明沿用 `release/MOD_V11.15.0功能与玩法说明.md`，图鉴沿用《MOD V11.15.0 玩法图鉴》（HTML / PDF）。
- 本批在单一 GitHub Public Release `v11.15.1` 提供四份 **100% 独立纯 Mod 正式包**并随附适用的《MOD V11.15.0 玩法图鉴》（HTML / PDF）（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.15.1_Windows251-253_x64.zip`；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.15.1_Mac247_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.15.1_Android253_PureMod.zip`（仅含最终同源 SHA 编译的 2.5.3 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）；
  4. **Android 2.4.5 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.15.1_Android245_PureMod.zip`（仅含最终同源 SHA 编译的 2.4.5 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）。
  一体化私测 APK `android-253-beta.8` 与 `android-245-beta.18` 严格仅保留本机 `.local/releases/`，不入仓亦不公开上传。Mac 2.4.0 IL2CPP 仍为 `v11.0.0`，Windows 2.4.3 仍为 `v11.1.0`，Windows 2.4.0 保留历史 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、四端程序集 `AssemblyFileVersion`（`11.15.1.0`）与 `AssemblyInformationalVersion`（`11.15.1+<最终合入SHA>`）、Git 标签 `v11.15.1`、四份发布包名、`RELEASE_MANIFEST_v11.15.1*.json` 与 `release/MOD_V11.15.1版本更新说明.txt` 统一使用 `11.15.1`。
- 此条仅登记版本决定，不预付发布状态；实际 PR 合入、tag、GitHub Release、四包体积与 SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原、本机 `android-253-beta.8` / `android-245-beta.18` 封包回执及 Windows 镜像同步情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验全部四份公开 ZIP 内 DLL 元数据精确等于 `11.15.1+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中后再打标发布。标枪裂变四联根因修复在埃及/跨世界高密度夜战与读档长局中的实机观察，连同 Steam 双人联机跨岛长局实玩、Android 双机局域网直连实测、Intel x86_64 实体 Mac、Windows 2.5.3 现场首启生成 `interop` 及既定仅单机边界，均如实列为持续观察与既定边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono + Android 2.5.3 三端 11.16.0 批次（2026-12-23）

- 用户已授权基于 `v11.15.1`（`fd0d273d`）至 `origin/release/v9.5.13 @ 56bb32e6` 已合入的全部 4 笔主线合并（PR `#742` / `#744` / `#747` / `#748`），按新版三端最新发版矩阵同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）**、**Mac 2.4.7 Mono（Universal 2 / ARM64）** 与 **Android 2.5.3 纯 Mod（产物 A）** 三端正式版（桌面按世界独立配置档由 `86` 项扩至 **`88`** 项，另在桌面全局 `KingdomEnhancedMod.cfg` `[Giantification]` 新增 2 项巨大化设置；Android 端设备配置由 `101` 项扩至 **`105`** 项；新增 8 张 PNG 图集并重绘 1 张牧场农舍图集，内置资源由桌面 `338` / Android `92` 扩至桌面 **`346`** / Android **`100`**；Android 2.5.3 Harmony Hook owners 扩至 **`536`** + 5 条 ARM64 NativeDetour；共享联机总线 `CoopRpcTransport` 扩至 **`Channel 1..16`**；完全兼容旧存档，无重开档要求）：
  1. **真·巨大化体系、巨化圣殿（Colossus Shrine）与首批 3 兵种精英增强（Issue `#743` / PR `#744`，`Channel 15`）**：
     - 独立视觉代理等比例 X+Y 缩放引擎（不污染原生 `Mover`/`Scanner`/`Formation`/`Embarkee`，兼容 Android 2.5.3 裁剪 ICall）；PC F5「缩放」页顶部与 Android「体型」页顶部新增「巨化圣殿 · 兵种巨大化」开关（默认开启）与 `1.25×–3.00×`（步进 `0.05×`，默认 `1.75×`）倍率滑条（联机客机只读显示主机设置）；
     - 新增三像合一建筑 **「巨化圣殿」**（石城 3 级主城 `Castle3` 及以上领地空地刷新，希腊 `Greece` / 欧洲经典与北欧 `Nordic` / 埃及、幕府、死地等 `Ancient` 3 套世界主题皮肤 + 双层神兵与精锐双目光晕；首次 `12` 金币战役跨岛永久解锁对应槽位，后续狂战士 `6` / 骑士 `8` / 标枪兵 `6` 金币原地巨化）；
     - 首批 3 兵种专属机制增强：**狂战士**（`hitBox ×1.55`、`leapHitBox ×1.65`、单次最多命中 `>=8`、震退范围 `×1.65` / 力度 `×1.7`、质量 `×3.5` + `bumpForce ×0.3` + 受击水平冲量保留 `32%` 防击飞且保留自身跳跃、生命上限 `×2` 与受击伤害减半向上取整）、**骑士**（至少 `9` 币重甲护盾上限、普攻/传送门伤害 `×2`、挥砍与前向判定 `×1.5`、冲锋沿途击退与受击减伤）、**标枪兵**（射程 `×1.5`、标枪初速 `×1.25` 与伤害 `×2`、额外贯通 `3` 只普通地面敌人即单枪至多命中 `4` 只且严守 `#739` 防裂变不变量、近战距离/判定 `×1.5`、近战伤害 `×2` 与上限 `>=6` 目标）；支持 `KEM_Giantification_v1` 存档与出海跨岛持久化及 `CoopRpcTransport.ChannelGiantification = 15` 房主权威联机同步；
  2. **桑基鱼塘双款农舍重制（Issue `#745` / PR `#747`）**：
     - `FarmPasturePenAtlas.png` 升级为 `672×352` 四行三列（单格 `224×88`），左侧旧版窄木棚重做为 **Astra-A2 经典草顶农舍** 与 **Astra-C2 木石牧场谷仓** 双款，按确定性种子 `FarmPasturePolicy.PenVariant(seed)` 交替呈现（含白天空槽 / 满草 / 夜间亮灯暖窗 3 态），联机主客外观完全一致，右侧围栏/前篱/水网零偏移；
  3. **新增精英怪「巨臂抛掷怪（Greed Hurler）」（Issue `#746` / PR `#748`，`Channel 16`）**：
     - 采用方案 B：血量 `30 HP`（自动联动怪物双倍血量）、低破墙拍击（`3–4` 伤）、冷却 `10–12s`、每只每晚最多抛掷 `2` 次；墙外抓取身边 `2.5` 格内小贪婪（优先无面具），经 `0.45s` 蓄力举顶（出手前可硬控/击杀打断并安全落回墙外）跨墙抛至墙后 `3.5–6.0` 格（硬保绝不直抛主城且避开君主 2 格），死亡掉 `2` 金币；
     - 48 帧 5 套独立动作主图集 `GreedHurlerAtlas.png` + 6 帧被抓小贪婪过渡态图集 `GreedHurlerVictimAtlas.png`；桌面 F5「战斗」与 Android「世界」新增「巨臂抛掷怪」开关（默认开启，纳入按世界配置档）与「抛掷怪起始日」（`1–50` 天默认 `15` 天，血月提前 `5` 天）；支持 PC/Mac/Android 与 `CoopRpcTransport.ChannelGreedHurler = 16` 房主权威联机与重入同步；
  4. **三端最新发版矩阵瘦身（PR `#742`）**：
     - 经用户拍板，三端统一仅维护并发布各自最新游戏版本（Windows 2.5.1–2.5.3 x64 / Mac 2.4.7 Mono / Android 2.5.3），日常构建门禁同步收敛为 3 端最新 Release；**`Android 2.4.5`（`Android245_PureMod.zip` / `android-245-beta.*`）已于 `v11.15.1 / android-245-beta.18` 正式封版停更**（同私钥更高 `versionCode`，老玩家直接覆盖安装 `android-253-beta.9` 即可保留存档无缝升级）。
  整批包含三项大型向后兼容新玩法与视觉升级且无旧存档或既有配置不兼容破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.15.1` → **`11.16.0`**。
- 本批在单一 GitHub Public Release `v11.16.0` 提供三份 **100% 独立纯 Mod 正式包**与全量中文更新/玩法说明（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.16.0_Windows251-253_x64.zip`；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.16.0_Mac247_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.16.0_Android253_PureMod.zip`（仅含最终同源 SHA 编译的 2.5.3 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）。
  一体化私测 APK `android-253-beta.9` 严格仅保留本机 `.local/releases/android-253-beta.9/`，不入仓亦不公开上传。已停更历史基线保留归档：`Android 2.4.5` 封版于 `v11.15.1 / android-245-beta.18`，Mac 2.4.0 IL2CPP 为 `v11.0.0`，Windows 2.4.3 为 `v11.1.0`，Windows 2.4.0 为 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、三端程序集 `AssemblyFileVersion`（`11.16.0.0`）与 `AssemblyInformationalVersion`（`11.16.0+<最终合入SHA>`）、Git 标签 `v11.16.0`、三份发布包名、`RELEASE_MANIFEST_v11.16.0*.json`、`release/MOD_V11.16.0版本更新说明.txt` 与 `release/MOD_V11.16.0功能与玩法说明.md` 统一使用 `11.16.0`。
- 此条仅登记版本决定，不预付发布状态；实际 PR 合入、tag、GitHub Release、三包体积与 SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原、本机 `android-253-beta.9` 封包回执、Windows 镜像同步及 Windows 2.5.1 双副本空闲槽热更情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验全部三份公开 ZIP 内 DLL 元数据精确等于 `11.16.0+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中后再打标发布。真·巨大化圣殿与首批 3 兵种跨岛长局、巨臂抛掷怪高密度夜战与双人联机、桑基鱼塘双款农舍各世界观感，连同 Steam 双人联机、Android 局域网直连、Intel x86_64 实体 Mac、Windows 2.5.3 现场首启生成 `interop` 及既定仅单机边界，均如实列为持续观察与既定边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono + Android 2.5.3 三端 11.17.0 批次（2026-12-25）

- 用户已授权基于 `v11.16.0`（`6a06d25e`）至 `origin/release/v9.5.13 @ aac1bdd2` 已合入的全部 3 笔主线合并（PR `#753` / `#754` / `#755`），按三端最新发版矩阵同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）**、**Mac 2.4.7 Mono（Universal 2 / ARM64）** 与 **Android 2.5.3 纯 Mod（产物 A）** 三端正式版（桌面按世界独立配置档由 `88` 项扩至 **`89`** 项，另保持桌面全局 `KingdomEnhancedMod.cfg` 含 2 项 `[Giantification]` 设置；Android 端设备配置由 `105` 项扩至 **`106`** 项，含 104 项跨平台配置 + 2 项 `#if ANDROID` 专属配置；内置资源保持桌面 **`346`** / Android **`100`**，原地替换重绘 1 张 `GreedHurlerAtlas.png`；Android 2.5.3 Harmony Hook owners 由 `536` 扩至 **`539`** + 5 条 ARM64 NativeDetour；共享联机总线 `CoopRpcTransport` 保持 **`Channel 1..16`**；完全兼容旧存档，无重开档要求）：
  1. **全生态统一怪物种类 & 跨生态原生对象池补全（Issue `#752` / PR `#755`）**：
     - 桌面 F5「战斗」页与 Android「世界」页新增「全生态统一怪物种类（`UnifiedBiomeEnemiesEnabled`）」开关（默认开启，纳入按世界独立配置档并经 `CoopConfigSync` 通道 1 同步至联机客机），所有 6 大生态按有效天数（联动怪物时间线推进倍率）与每波怪物数量倍率补充缺失怪种：常规夜袭（`Regular`）与血月（`BloodMoon`）按曲线补齐螃蟹（`Crusher`）、贪婪骑士 + 5× 贪婪弓手（`GreedKnight` + `GreedArcher`）、背偷冠大胖子（`BossWithStealer`）与铁拳大胖子（`GauntletBoss`），复仇波次（`Retaliation`）按曲线补齐螃蟹与贪婪骑士 + 5× 贪婪弓手编队（不补两类大胖子）；原生已有对应怪种时绝不重复叠加；
     - 埃及爬树虫（`Lurker`）经 `IsExcludedEnemyName` 显式保持埃及专属，不跨生态投放；
     - 在 `PoolManager.{InitPools,Init,ResetPools,OnLevelLoaded}` 统一按 `syncID` 零预热（`preload=0`）补齐缺失的 8 类原生池（`GreedProjectile` / `CrownStealer` / `DroppableBossGauntlet` / `DroppableBossMask` / `Crusher` / `GreedKnight` / `GreedArcher` / `BossWithCrownstealer` 及 `GreedArcher` 箭矢依赖池），即便开关关闭也保留池注册以保障旧档重入与联机追帧安全；
  2. **巨臂抛掷怪 5 项实机体验修复与重击强化（Issue `#751` / PR `#754`）**：
     - 渲染层与材质对齐：动态继承原生 `SpriteRenderer` 所在 `layer`、`sortingLayerID`、`sortingOrder` 与洁净原生 `sharedMaterial`（清除 `_Overlay`/`_Flash` 的共享克隆），根治雪地与夜晚光照发黑及前景遮挡异常，并同步修复 `PatchWorld_GreedGrowBoss` 叠加层与材质；
     - 体型与图集校准：主图集缩放至 `MainPixelsPerUnit = 21f`（对标原版大胖子/螃蟹高大体型），被抓小贪婪维持 `VictimPixelsPerUnit = 32f` 并改用双 PPU 精确手部抓握偏移；重制 `GreedHurlerAtlas.png` 实现 48 帧水平居中且死亡黑紫烟雾紧贴地面；
     - 近战交互与伤害升级：遭遇士兵或君主时主动停步挥拳而非穿身而过（`IsMeleeAhead` / `IsMeleeUnitInRange`），出生时强制启用碰撞体与 `CollideWithObstacles` 物理层，死亡瞬间冻结刚体并禁用全部碰撞体消除尸体挡路与惊马；近战拆墙伤害强化至 **`10–12`** 伤（原 `3–4` 伤，含 `MeleeCameraShake = 0.25f` 镜头震动），士兵与君主近战伤害 `4` 伤附击退；
  3. **宽地图与超长外墙领地背景墙动态延伸修复（Issue `#750` / PR `#753`）**：
     - 突破原版背景墙 `±350.7`（421 段）硬上限，按当前岛屿真实边界（`DefaultSegmentSpace = 1.67f`、`DefaultSafetyMargin = 10f`、`DefaultMaxSegmentsPerSide = 2000`，覆盖 `1×–5×` 宽地图）动态克隆并延伸左右 `bgWallSegments`，老档重进自动补齐且与天朝宫廷原生背景零冲突；
     - 修复 `AddWall` 新增最外层城墙后漏刷背景墙及 `SetBGBorderPoint` 跨原点延伸边界误判（`IsSegmentInsideExtent` / `IsEdgeSegment`），消除外扩墙后背景墙断裂。
  整批包含向后兼容的新增核心玩法开关与跨生态波次/对象池能力，且无旧存档或既有配置不兼容破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.16.0` → **`11.17.0`**。
- 本批在单一 GitHub Public Release `v11.17.0` 提供三份 **100% 独立纯 Mod 正式包**与全量中文更新/玩法说明（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.17.0_Windows251-253_x64.zip`；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.17.0_Mac247_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.17.0_Android253_PureMod.zip`（仅含最终同源 SHA 编译的 2.5.3 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）。
  一体化私测 APK `android-253-beta.10`（沿用原版 `versionCode=25978` 与同私钥签名支持覆盖升级）严格仅保留本机 `.local/releases/android-253-beta.10/`，不入仓亦不公开上传。已停更历史基线保留归档：`Android 2.4.5` 封版于 `v11.15.1 / android-245-beta.18`，Mac 2.4.0 IL2CPP 为 `v11.0.0`，Windows 2.4.3 为 `v11.1.0`，Windows 2.4.0 为 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、三端程序集 `AssemblyFileVersion`（`11.17.0.0`）与 `AssemblyInformationalVersion`（`11.17.0+<最终合入SHA>`）、Git 标签 `v11.17.0`、三份发布包名、`RELEASE_MANIFEST_v11.17.0*.json`、`release/MOD_V11.17.0版本更新说明.txt` 与 `release/MOD_V11.17.0功能与玩法说明.md` 统一使用 `11.17.0`。
- 此条仅登记版本决定，不预付发布状态；实际 PR 合入、tag、GitHub Release、三包体积与 SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原、本机 `android-253-beta.10` 封包回执、Windows 镜像同步及 Windows 2.5.1 双副本空闲槽热更情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验全部三份公开 ZIP 内 DLL 元数据精确等于 `11.17.0+<最终合入SHA>`、零游戏文件泄漏扫描 0 命中后再打标发布。全生态统一怪物种类跨世界血月/复仇长局、巨臂抛掷怪重击与碰撞修复在高密度夜战及联机下的表现、5× 宽地图超长外墙延伸与老档补齐，连同 Steam 双人联机、Android 局域网直连、Intel x86_64 实体 Mac、Windows 2.5.3 现场首启生成 `interop` 及既定仅单机边界，均如实列为持续观察与既定边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono + Android 2.5.3 三端 11.18.0 批次（2026-12-25）

- 用户已授权基于 `v11.17.0`（`7de97b23`）至 `origin/release/v9.5.13 @ c24824bc` 已合入的全部 4 笔主线合并（PR `#758` / `#760` / `#763` / `#764`），按三端最新发版矩阵同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）**、**Mac 2.4.7 Mono（Universal 2 / ARM64）** 与 **Android 2.5.3 纯 Mod（产物 A）** 三端正式版，落地「传送门网络 · 三阶段聚落 · 商队商路与原址集市 · 五位外国雇佣兵」四阶段大型向后兼容玩法扩展（桌面按世界独立配置档由 `89` 项扩至 **`93`** 项，另保持桌面全局 `KingdomEnhancedMod.cfg` 含 2 项 `[Giantification]` 设置；Android 端设备配置由 `106` 项扩至 **`110`** 项，含 108 项跨平台配置 + 2 项 `#if ANDROID` 专属配置；新增 10 张 32 PPU PNG 图集，内置资源由桌面 `346` / Android `100` 扩至桌面 **`356`** / Android **`110`**；Android 2.5.3 Harmony Hook owners 由 `539` 扩至 **`592`** + 5 条常规 ARM64 NativeDetour 与 1 条按需 `Mover.Update`；共享联机总线 `CoopRpcTransport` 由 `Channel 1..16` 扩至 **`Channel 1..19`**；完全兼容旧存档，无重开档要求）：
  1. **Phase 1 — 全岛传送门网络与像素灯标（Issue `#757` / PR `#758`）**：
     - 桌面 F5「世界」页与 Android「世界」页新增「传送门网络与灯标（`TeleporterNetworkEnabled`）」开关（默认开启，经 `CoopConfigSync` 通道 1 同步）；未配对门保留原版定向建门；已配对门接入全岛活跃传送门网络，按 X 坐标排序，进入原生传送视角后支持左右循环切站选落点（默认定位原配对站，切换自动续期至少 `5s`，跨 `18` 格自动吸附镜头，兼容 PC / 手柄 / 分屏 / Android 短按与 `0.32s / 0.22s` 长按连发）；
     - 新增 32 PPU 像素灯标（距码头 `<=28` 格最近活跃门显示天蓝码头锚标，其余按 6 色调色板分配彩色灯笼）并暴露 `TeleporterNetworkApi.SetMarketBadge` 集市徽章联动接口；
  2. **Phase 2 — 国民厅三阶段聚落进化（Issue `#759` / PR `#760`，`Channel 17`）**：
     - 桌面 F5「世界」页与 Android「世界」页新增「国民厅三阶段聚落进化（`CitizenSettlementEnabled`）」开关（默认开启，经通道 1 同步）；
     - 国民厅支持三级演进：Lv1 定居点（1 人）→ Lv2 **村庄**（石科技后 **`12` 金币**：容量 `4` 人、刷新冷却加速至 `min(原生, 0.5*(原生+120s))`、中央水井 `2.2` 格半径为坐骑回耐 `0.40/s` 并于 `>=0.40` 解除力竭、危急时避难不丢进度）→ Lv3 **城镇**（铁科技后 **`16` 金币**：容量 `6` 人、刷新冷却提速至与难民营同速 `min(原生, 120s)`、保留水井回耐并开放 `±1.55` 双货摊白昼休闲）；
     - 接入 `CitizenSettlementAtlas.png`（`576×384`，2×4 共 8 帧，32 PPU 欧陆石砖暖瓦外观）、`KEM_CitizenSettlement_v1` 存档持久化与 `CoopRpcTransport.ChannelCitizenSettlement = 17` 房主权威双人联机（含客机付费仲裁）；
  3. **Phase 3B — 五位外国雇佣兵 48 帧实体、专属机制与独立随船带队（Issue `#762` / PR `#763`，`Channel 19`）**：
     - 桌面 F5「MOD角色」页与 Android「世界」页新增「外国雇佣兵（`ForeignMercenariesEnabled`）」开关（默认开启，经通道 1 同步）；
     - 实装 5 位外国雇佣兵及其 `5×48` 帧 8 态专属 32 PPU 图集（`512×216`，单帧 `64×36`）：**M1 苏丹炮兵**（6 币 / 上限 4 / 5 HP / `8.5` 射程重炮 `5` 伤 + `2.6` 半径 `3` 伤溅射强击退）、**M3 重装弩手**（5 币 / 上限 6 / 4 HP + `2` 层脱战 `8s` 后每 `4s` 自回重甲 / `11.5` 射程 `3` 伤破甲贯通 `3` 目标）、**M4 东方将军**（8 币 / 上限 2 / 10 HP + 1 护盾 / `2.6` 近战 `3.0` 半径横扫 `5` 伤 + `12s` 冷却 `6s` 持续 `6.0` 半径战吼光环：攻速 `×1.35` / 受伤与击退 `×0.65`）、**M5 欧陆火枪兵**（5 币 / 上限 6 / 4 HP / `11.0` 射程精准 `4` 伤强击退）、**M10 战国武士**（7 币 / 上限 4 / 7 HP / `2.4` 近战 `6` 伤 / 日常露面与临战切玄铁面甲 + `3.5s` 冷却近战看破弹反金白火花击退 `6.0` 并接 `6` 伤破甲 `Bolt` 居合反斩）；
     - 左右外墙自动均衡站位，支持独立 Mod 随船带队（不占原版船位、每兵种最多带 `2` 位、起航即从原岛扣除不翻倍、登新岛自动落位）、`KEM_ForeignMercenaries_v1` 存档持久化与 `CoopRpcTransport.ChannelForeignMercenaries = 19` 联机同步；
  4. **Phase 3A — 林间商站、陆运+传送门商队与原址传送门集市（Issue `#761` / PR `#764`，`Channel 18`）**：
     - 桌面 F5「世界」页与 Android「世界」页新增「商站与商队（`TradingPostCaravanEnabled`）」开关（默认开启，经通道 1 同步）；
     - 砍林自动保留原生商人营地废墟，无原生 `MerchantSpawner` 岛屿（如 3–5 岛）按净空规则自动生成保底废墟；投入 **`10` 金币**重建固定商站与三态金币宝箱（上限 `500` 币，靠近平滑取币，兼容钱袋无底洞）；
     - 投入 **`5` 金币**发车 5 单位商队（3 商人 + 2 驮驴），陆路依次巡游主城营火、国民厅聚落与安全码头，全岛活跃门 `>=2` 且存在原址门时自动经最近传送门跃迁原址门站并跃迁返航；沿途在聚落/码头/原址门停驻 `2.6s` 与平民互动摆摊掉币（每站 `2–3` 币），返站按 **`14 + 5 × 有效节点数 + 4 × 已建集市站数`** 将利润存入宝箱（遇险中途撤回获半数利润，0 站撤回无利润）；
     - 仅原址传送门（`!createdByTeleportation`）可投入 **`12` 金币**建异域商棚与五兵种主题旗帜、点亮传送门网络集市徽章并经 `ForeignMercenaryBridge` 接通 Phase 3B 对应雇佣兵招募，玩家新建定点门保持纯交通灯标；新增 4 张 32 PPU 图集（`TradingPostAtlas` / `TradingChestAtlas` / `PortalMarketStallAtlas` / `PortalMarketBannersAtlas`）、`KEM_TradingPostCaravan_v1` 持久化与 `CoopRpcTransport.ChannelTradingPostCaravan = 18` 房主权威联机同步。
  整批包含四项大型向后兼容新功能且无旧存档或既有配置不兼容破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.17.0` → **`11.18.0`**。
- 本批在单一 GitHub Public Release `v11.18.0` 提供三份 **100% 独立纯 Mod 正式包**与全量中文更新/玩法说明（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.18.0_Windows251-253_x64.zip`；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.18.0_Mac247_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.18.0_Android253_PureMod.zip`（仅含最终同源 SHA 编译的 2.5.3 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）。
  一体化私测 APK `android-253-beta.11`（沿用原版 `versionCode=25978` 与同私钥签名支持直接原地覆盖升级）严格仅保留本机 `.local/releases/android-253-beta.11/`，不入仓亦不公开上传。已停更历史基线保留归档：`Android 2.4.5` 封版于 `v11.15.1 / android-245-beta.18`，Mac 2.4.0 IL2CPP 为 `v11.0.0`，Windows 2.4.3 为 `v11.1.0`，Windows 2.4.0 为 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、三端程序集 `AssemblyFileVersion`（`11.18.0.0`）与 `AssemblyInformationalVersion`（`11.18.0+<最终合入SHA>`）、Git 标签 `v11.18.0`、三份发布包名、`RELEASE_MANIFEST_v11.18.0*.json`、`release/MOD_V11.18.0版本更新说明.txt` 与 `release/MOD_V11.18.0功能与玩法说明.md` 统一使用 `11.18.0`。
- 此条仅登记版本决定，不预付发布状态；实际 PR 合入、tag、GitHub Release、三包体积与 SHA256、Mac 洁净解包 `--check-only` 与沙盒实机冒烟无损还原、本机 `android-253-beta.11` 封包回执、Windows 镜像同步及 Windows 2.5.1 双副本空闲槽热更情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验全部三份公开 ZIP 内 DLL 元数据精确等于 `11.18.0+<最终合入SHA>`、新增 10 张 PNG 图集打入三端 DLL（桌面 `356` / Android `110`）、零游戏文件泄漏扫描 0 命中后再打标发布。传送门网络多站切换、国民厅村庄/城镇水井与双人联机、商队陆运/传送门跃迁与宝箱取币、五位外国雇佣兵 48 帧战斗演出与独立随船跨岛实玩，连同 Windows 2.5.1 / 2.5.3 现场长局、Steam 双人联机、Android 真机实玩、Intel x86_64 实体 Mac 及既定仅单机边界，均如实列为持续观察与既定边界。

## Windows 2.5.1–2.5.3 x64 + Mac 2.4.7 Mono + Android 2.5.3 三端 11.19.0 批次（2026-12-25）

- 用户已授权基于 `v11.18.0`（`1161f902`）至 `origin/release/v9.5.13 @ c8660742` 合入的 PR `#767`（关闭 Issue `#766`），按三端最新发版矩阵同步发布 **Windows 2.5.1–2.5.3 x64（IL2CPP）**、**Mac 2.4.7 Mono（Universal 2 / ARM64）** 与 **Android 2.5.3 纯 Mod（产物 A）** 三端正式版，并同步交付升级版《MOD V11.19.0 玩法图鉴》（HTML / PDF）。本批全面将三端设置面板重构为 **「营火账簿（Campfire Ledger）」** 并新增 **营火酒红 / 月夜石青** 双色主题一键切换与移动端防误触交互升级（桌面按世界独立配置档保持 **`93`** 项，另在桌面本地全局 `KingdomEnhancedMod.cfg` `[Display]` 新增本地不联机同步的 `PanelMoonlitTheme` 配置项，不改变 2 项 `[Giantification]` 全局配置；Android 端设备配置由 `110` 项扩至 **`111`** 项，含 109 项跨平台配置 + 2 项 `#if ANDROID` 专属配置；全部 21 枚 12×12 像素图标与双主题台阶框/虚线框/小旗滑块均由 `ModPanelTheme.cs` 程序化生成，内置 PNG 资源保持桌面 **`356`** / Android **`110`**；Android 2.5.3 Harmony Hook owners 保持 **`592`** + 5 条常规 ARM64 NativeDetour 与 1 条按需 `Mover.Update`；共享联机总线 `CoopRpcTransport` 保持 **`Channel 1..19`**；完全兼容旧存档，无重开档要求）：
  1. **三端设置面板「营火账簿（Campfire Ledger）」视觉与架构重构（Issue `#766` / PR `#767`）**：
     - 新增共享像素主题与资产引擎 `il2cpp/ModPanelTheme.cs`（程序化生成 8×8 台阶像素角块、64×2 橙色虚线框 `#C8622A`、21 枚 12×12 像素分类/功能图标、12×18 小旗滑块游标与羊皮纸底部说明带 `#E6D5B4` / `#2C1B14`）；
     - **桌面端（PC / Mac F5 面板，`ModPanelLayout.CampfireFrame`）**：重构为左栏 `204px` 木牌导航（顶部王冠与「营火账簿」版本标识、11 大分类木牌带图标与选中连接桥、底部「世界档案」主城金库/世界档位显示及一键主题切换按钮）+ 右侧无套娃扁平条目区（悬停高亮与小旗滑块、顶栏分区标题/联机只读提示/返回键）+ 底部固定 `44px` 羊皮纸说明栏（悬停或点击任意条目实时更新说明）；
     - **移动端（Android 9 页悬浮面板，`FloatLayout` + `MobileModPanel`）**：宽屏（`PanelWidth >= 460 * Scale`）启用左侧 `2×5` 拇指区图标导航格（9 个分类页 + `返回` 格）与底部一键主题切换按钮 + 右侧内容区与底部羊皮纸说明栏，窄屏自动回退顶部双行导航网格；
  2. **营火酒红 ↔ 月夜石青双色主题一键切换与本地持久化**：
     - 桌面左下与 Android 导栏底部提供一键切换按钮，在 **营火酒红（Campfire，`#4A2B28` 主底色）** 与 **月夜石青（Moonlit，`#2B2433` 主底色）** 间即时热切换（按需懒加载主题纹理）；通过本地配置项 `PanelMoonlitTheme`（默认 `false` 即营火酒红）持久化于桌面 `KingdomEnhancedMod.cfg`（`[Display]`，列入 `IsLocalGlobalSetting` 不随联机覆写客机偏好）与 Android `MelonPreferences.cfg`；
  3. **移动端防误触交互升级**：
     - 开关行（双列/单列瓦片）将点按热区清晰拆分：点按左侧标题区仅在底部羊皮纸栏显示完整说明而不误触开关，**仅点按右侧勾选方块区**才触发切换；步进/数量/缩放行点按标题区仅看说明，仅点按 `◀` / `▶`（或双箭头数值槽重置）触发调整；继续保留 `PanelGesture` 14px 滚动/点按分离阈值与缩放页按放一致性校验。
  整批包含三端重要向后兼容交互与双色主题新功能且无旧存档或既有配置不兼容破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.18.0` → **`11.19.0`**。
- 本批在单一 GitHub Public Release `v11.19.0` 提供三份 **100% 独立纯 Mod 正式包**、全量中文更新/玩法说明及同步升级的《MOD V11.19.0 玩法图鉴》（HTML / PDF）（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.3 x64（IL2CPP）**：`KingdomEnhancedMod_v11.19.0_Windows251-253_x64.zip`；
  2. **Mac 2.4.7 Mono（Universal 2 / ARM64）**：`KingdomEnhancedMod_v11.19.0_Mac247_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.19.0_Android253_PureMod.zip`（仅含最终同源 SHA 编译的 2.5.3 `OhMyMods.AndroidProbe.dll` + SHA-256 + 中文说明）；
  4. **视觉玩法图鉴**：`MOD_V11.19.0玩法图鉴.html` 与 `MOD_V11.19.0玩法图鉴.pdf`。
  一体化私测 APK `android-253-beta.12`（沿用原版 `versionCode=25978` 与同私钥签名支持直接原地覆盖升级）严格仅保留本机 `.local/releases/android-253-beta.12/`，不入仓亦不公开上传。已停更历史基线保留归档：`Android 2.4.5` 封版于 `v11.15.1 / android-245-beta.18`，Mac 2.4.0 IL2CPP 为 `v11.0.0`，Windows 2.4.3 为 `v11.1.0`，Windows 2.4.0 为 `v10.8.35`。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、三端程序集 `AssemblyFileVersion`（`11.19.0.0`）与 `AssemblyInformationalVersion`（`11.19.0+<最终合入SHA>`）、Git 标签 `v11.19.0`、三份发布包名、`RELEASE_MANIFEST_v11.19.0*.json`、`release/MOD_V11.19.0版本更新说明.txt`、`release/MOD_V11.19.0功能与玩法说明.md` 与《MOD V11.19.0 玩法图鉴》统一使用 `11.19.0`。
- 此条仅登记版本决定，不预付发布状态；实际 PR 合入、tag、GitHub Release、三包及图鉴体积与 SHA256、Mac 冒烟（如本机无运行中实例则执行洁净解包冒烟，否则沿用 `c8660742` `[Mono smoke UI] rendered=11/11` 基线并注明）、本机 `android-253-beta.12` 封包回执、Windows 镜像同步及 Windows 2.5.1 空闲槽热更情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建并核验全部三份公开 ZIP 内 DLL 元数据精确等于 `11.19.0+<最终合入SHA>`、内置资源保持桌面 `356` / Android `110`、零游戏文件泄漏扫描 0 命中后再打标发布。Windows 2.5.1 / 2.5.3 与 Android 真机现场体验营火账簿 UI 排版、双色主题切换与防误触手感，连同 Steam 双人联机、Android 局域网直连、Intel x86_64 实体 Mac 及既定仅单机边界，均如实列为持续观察与既定边界。

## Windows 2.5.1–2.5.5 x64 + Mac 2.5.3 Mono + Android 2.5.3 / 2.5.4 全端 11.19.1 批次（2026-12-25）

- 用户已授权基于 `v11.19.0`（`95eef171`）至 `origin/release/v9.5.13 @ 030b8b96` 合入的 10 个已审合提交，发布全端 PATCH 修订版 **`v11.19.1`**（含 Windows `2.5.1–2.5.5` x64 IL2CPP、Mac `2.5.3` Mono 兼 `2.4.7`、Android `2.5.3` 与 `2.5.4` 纯 Mod 产物 A，以及本机/镜像私有内测 `android-253-beta.13`；Issue `#788` Retina 高分屏面板缩放已排入下一批，不纳入本次 `v11.19.1`）。本批全部为 Bug 修复、美术/界面体验精修与三端游戏底座升级，无新增玩法开关、无旧存档或配置破坏（桌面按世界独立配置档保持 **`93`** 项，本地全局配置不变；Android 设备配置保持 **`111`** 项；新增 2 张像素木牌图集使内置资源扩至桌面 **`358`** / Android **`112`**；PR `#776` 新增 `PatchRide_SteedSpawnTrigger_Guard` 使 Android 2.5.3/2.5.4 Harmony Hook owners 由 `592` 扩至 **`593`** + 5 条常规 ARM64 NativeDetour 与 1 条按需 `Mover.Update`；共享联机总线保持 **`Channel 1..19`**；玩法说明与离线图鉴沿用 `v11.19.0`）：
  1. **诸葛孔明林间草庐二阶段选址兜底与可观测日志（Issue `#769` / PR `#770`，`59d0b15a`）**：`ZhugeCottagePlacementPlanner.TryPlaceCottage` 在严格模式 `Strict` 无位时自动退回 `ForestFallback`（自 `14f` 起按 `0.5f` 步长扫描避开障碍并优先保持 `1.25f` 树距），同步补充清晰选址诊断日志；
  2. **Android 巨化狂战士 `Rigidbody2D.set_mass` 裁切保护与空档启动 `NetworkBigBoss.Instance` 判空修复（Issue `#771` / PR `#772` `9c25f2ac` + PR `#786` `f1e44b01`）**：Android 端经 `#if !ANDROID` 隔离被 Unity 裁切的 `Rigidbody2D.set_mass` 调用并在 `AdapterTests` 增设嵌套类型 ICall 严苛门控；`GiantificationRuntime` / `GiantificationPersistence` 访问 `IsOnline` / `HasWorldAuth` 前先判空 `NetworkBigBoss.Instance`，消除空档启动异常；
  3. **埃及 6 岛原版 `SteedSpawnTrigger` 重载防重生成与老档重复 `SkeletonHorse` 清理（Issue `#773` / PR `#776`，`b708232f`）**：新增 `PatchRide_SteedSpawnTrigger_Guard`（`ShouldSuppressSteedSpawnTrigger` + 按「在骑 > 入厩 > 野生」优先级去重 `SelectSteedToKeep`），根治埃及读档重复刷坐骑并清理历史重复骨架马；
  4. **新踏上坐骑岛首存失败弹窗修复（Issue `#775` / PR `#778`，`9be2c93e`）**：`MountIslandGemRewards.BeginIslandSave` 延迟绑定尚未分配的原生岛槽（`allowMissing: !staged`），于 `CaptureIslandSave` 补齐捕获并在 `EndIslandSave` 执行 fail-closed 护栏，同步补齐 `HeroNativeRights` / `SharedBankNative` / `Patch_MusketeerNativeSave`；
  5. **商站/传送门集市与国民厅聚落 6 帧像素木牌美术替换（Issue `#777` / PR `#779`，`4e9c044e`）**：新增 32 PPU `TradingPostSignAtlas.png`（`192×48` 4 帧）与 `CitizenSettlementSignAtlas.png`（`96×48` 2 帧）替换原简易占位牌，内置资源扩至桌面 `358` / Android `112`；
  6. **坐骑岛详情地图去翻页单页全显与脚底接地优化（Issue `#774` / PR `#780`，`6e2d3e8d`）**：取消坐骑岛详情分页器改为单页全显，`MapIconSizePolicy.Normalize` 统一坐骑/隐士/雕像剪影尺度并以脚底接地自然探出岸线；
  7. **全端游戏底座升级与 Android 2.5.4 纯 Mod 双向门控（`#783` PR `#784` `eb69485c` + `#782` PR `#785` `71526406` + `#781` PR `#787` `030b8b96`）**：
     - Windows 底座升级至 **`2.5.5` IL2CPP**（Build `26092`，Unity `6000.3.8f1`，`.local/refs/win-255/`，仍兼容 `2.5.1–2.5.5`）；
     - Mac 底座升级至 **`2.5.3` Mono**（Universal 2，兼容 `2.4.7` Mono，`mono/build-mac253.sh` + 新版 `mono/launcher.command`）；
     - Android 新增 **`2.5.4` 纯 Mod 编译与 `AdapterTests --strict --version 2.5.4` 双向严苛门控**（`versionCode=26034`，通过 `[AssemblyMetadata("GameInteropVersion", ...)]` + IL 结构防与 `2.5.3` 混装）；私有重签 APK 继续锚定可稳定冷启的 `android-253-beta.13`（`ca4d`），严禁绕过 `2.5.4` 原厂 PairIP。
  整批无新增玩法功能且无旧存档/配置不兼容破坏，按整批最高变更类型递增一次 PATCH：`11.19.0` → **`11.19.1`**。
- 本批在单一 GitHub Public Release `v11.19.1` 仅提供 **4 份 100% 独立纯 Mod 正式包**、manifest 与中文更新说明（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥；玩法图鉴沿用 `v11.19.0` HTML / PDF）：
  1. **Windows 2.5.1–2.5.5 x64（IL2CPP）**：`KingdomEnhancedMod_v11.19.1_Windows251-255_x64.zip`；
  2. **Mac 2.5.3 Mono（Universal 2，兼容 2.4.7）**：`KingdomEnhancedMod_v11.19.1_Mac253_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.19.1_Android253_PureMod.zip`；
  4. **Android 2.5.4 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.19.1_Android254_PureMod.zip`（与 `2.5.3` 严格分包防混装）。
  一体化私测 APK `android-253-beta.13`（基于 `ca4d` `2.5.3` 底座、`versionCode=25978` 与长期私钥 `8d2067e5...`）仅归档于本机 `.local/releases/android-253-beta.13/` 与 Windows `E:\ohmymods-releases\v11.19.1\`，绝不入仓亦绝不上传 GitHub Release。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、四路程序集 `AssemblyFileVersion`（`11.19.1.0`）与 `AssemblyInformationalVersion`（`11.19.1+<最终合入SHA>`）、Git 标签 `v11.19.1`、四份公开包名、`RELEASE_MANIFEST_v11.19.1_*.json` 与 `release/MOD_V11.19.1版本更新说明.txt` 统一使用 `11.19.1`。
- 此条仅登记版本决定，不预付发布状态；实际 PR 合入、tag、GitHub Release、五份产物（4 份公开纯 Mod ZIP + 私有 `android-253-beta.13` APK）体积与 SHA-256、Mac `2.5.3` Mono 洁净解包 `--check-only` 与 ARM64 实机冷启冒烟、Windows `E:\ohmymods-releases\v11.19.1\` 归档及 Mac/Windows 隔离副本安全热部署情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建全部产物并核验 DLL 元数据精确等于 `11.19.1+<最终合入SHA>`、内置资源桌面 `358` / Android `112`、Android `2.5.3` & `2.5.4` `AdapterTests --strict` 双向零失配、零游戏文件泄漏扫描 0 命中后再打标发布。Windows `2.5.5` 与 Mac `2.5.3` 实机长局、Android `2.5.4` 纯 Mod 在已有 LemonLoader 真机上的实测、Issue `#788` Retina 高分屏缩放（排入下一批）及既有仅单机边界均如实列明。

## Windows 2.5.1–2.5.5 x64 + Mac 2.5.3 Mono + Android 2.5.3 / 2.5.4 全端 11.19.2 批次（2026-12-26）

- 用户已授权基于 `v11.19.1`（`1305cce7`）至 `origin/release/v9.5.13 @ 71d85583` 合入的 2 个已审合纯修复提交，发布全端 PATCH 修订版 **`v11.19.2`**（Windows `2.5.1–2.5.5` x64 IL2CPP、Mac `2.5.3` Mono 兼 `2.4.7`、Android `2.5.3` 与 `2.5.4` 纯 Mod 产物 A，以及本机/Windows 归档私有内测 `android-253-beta.14`）。本批全部为高分屏 UI 缩放修复、全仓 IL2CPP 泛型结构体封送修复与伪漂移告警清理，无新增玩法开关、无旧存档或配置破坏（桌面按世界独立配置档保持 **`93`** 项，Android 设备配置保持 **`111`** 项，内置资源保持桌面 **`358`** / Android **`112`**，Android 2.5.3/2.5.4 Harmony Hook owners 保持 **`593`** + 5 条常规 ARM64 NativeDetour 与 1 条按需 `Mover.Update`，共享联机总线保持 **`Channel 1..19`**；玩法图鉴沿用 `V11.19.0`）：
  1. **桌面端「营火账簿」F5 设置面板高分屏等比缩放修复（Issue `#788` / PR `#790`，`bc951560`）**：
     - 在 `il2cpp/ModPanelLayout.cs` 新增纯几何结构 `ModPanelLayout.DesktopViewport` 并由 Windows IL2CPP 与 Mac Mono 双路径在 `il2cpp/ModPanel.cs` 共用：低分屏维持 `1120×720` 下限（最低 `0.25×`），`1080p` 及以下 `Scale = 1.0` 零回归，高于 `1080p` 按 `min(W/1600, H/1080)` 等比放大至最高 `3.0×`（Mac Retina `3024×1654` 约 `1.53×`、2K `1.33×`、4K 精确整数 `2.00×`），并扩充 `tests/mod-panel-layout` 覆盖 `52` 项布局与退化用例；
  2. **根治全仓库 IL2CPP `Sided<float>` 泛型结构体封送失效与非希腊弩手伪漂移告警（Issue `#791` / PR `#792`，`71d85583`）**：
     - 新增共享 `il2cpp/WorldBoundsCompat.cs`（严格复刻原版 `World.OnLevelLoaded` 的 `World.GroundCollider` 地面边界与 `PlayableInset = 8f` 公式），一并修复 Android IL2CPP 端 **诸葛孔明草庐无法刷出与流马存盘卸货边界**（`ZhugeRuntime.cs`）、**商站/商队与传送门集市选址及朝向**（`PatchWorld_TradingPostCaravan.cs`）、**桑基鱼塘/牧场 `borderIntact`**（`FarmPastureRuntime.cs` 改走原生 `_kingdom.GetBorderSideIntact`），并同步统一桌面端 **岛屿小地图边界**（`IslandMapSnapshot.cs`，仅 `#if BIE && !ANDROID`）及共享 `PatchRoles_World.cs`、收窄 `PatchEconomy_MerchantSpeed.cs` 旧兜底；
     - `android/tests/Program.cs` 落地全程序集静态门控 `CheckNoBrokenSidedFloatAccessors`（永久禁止 `Il2Cpp.World::get_worldBounds` / `get_worldBoundsStrict` 及任意闭合 `Sided<Single>` 访问器，`AdapterTests --strict` 2.5.3 / 2.5.4 双版扩展至 `3817` 项）；
     - `CrossbowmanLifecycle.TrackScaleDrift` 补齐 `GreekScaleScope.IsActive` 判断，消除非希腊世界 `14` 条伪 `[Crossbowman] scale drift` 警告；
     - 已获 Android 真机平板实测验证（`PA2671` / Android 17 / 游戏 `2.5.3` `versionCode=25978`，埃及 Land 5 后期存档冷启实测：`[Zhuge] cottage placed land=5 mode=strict x=30.50 campfire=0.00 nearestTree=57.50 trees=177`、`0 ERROR / 0 Exception`、`0` 弩手伪漂移告警）。
  整批无新增玩法功能且无旧存档或配置不兼容破坏，按整批最高变更类型递增一次 PATCH：`11.19.1` → **`11.19.2`**。
- 本批在单一 GitHub Public Release `v11.19.2` 仅提供 **4 份 100% 独立纯 Mod 正式包**、manifest 与中文更新说明（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥；玩法图鉴沿用 `V11.19.0`）：
  1. **Windows 2.5.1–2.5.5 x64（IL2CPP）**：`KingdomEnhancedMod_v11.19.2_Windows251-255_x64.zip`；
  2. **Mac 2.5.3 Mono（Universal 2，兼容 2.4.7）**：`KingdomEnhancedMod_v11.19.2_Mac253_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.19.2_Android253_PureMod.zip`；
  4. **Android 2.5.4 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.19.2_Android254_PureMod.zip`（与 `2.5.3` 严格分包防混装）。
  一体化私测 APK `android-253-beta.14`（基于 `ca4d` `2.5.3` 底座、`versionCode=25978` 与长期私钥 `8d2067e5...`）仅归档于本机 `.local/releases/android-253-beta.14/` 与 Windows `E:\ohmymods-releases\v11.19.2\android-253-beta.14\`，绝不入仓亦绝不上传 GitHub Release。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（保持 `android/Probe.cs` `0.0.30` 探针标识）、四路程序集 `AssemblyFileVersion`（`11.19.2.0`）与 `AssemblyInformationalVersion`（`11.19.2+<最终合入SHA>`）、Git 标签 `v11.19.2`、四份公开包名、`RELEASE_MANIFEST_v11.19.2_*.json` 与 `release/MOD_V11.19.2版本更新说明.txt` 统一使用 `11.19.2`。
- 此条仅登记版本决定，不预付发布状态；实际 PR 合入、tag、GitHub Release、五份产物（4 份公开纯 Mod ZIP + 私有 `android-253-beta.14` APK）体积与 SHA-256、Mac `2.5.3` Mono 洁净解包 `--check-only` 与 ARM64 实机冷启冒烟、Windows 归档与双端隔离副本热部署情况以最终发布回执为准。正式合入 `release/v9.5.13` 后，须基于最终合入 SHA 干净重建全部产物并核验 DLL 元数据精确等于 `11.19.2+<最终合入SHA>`、内置资源桌面 `358` / Android `112`、Android `2.5.3` & `2.5.4` `AdapterTests --strict`（`3817/0`）双向零失配、零游戏文件泄漏扫描 0 命中后再打标发布。Windows `2.5.5` 2K/4K 与 Mac Retina 现场观感复核、Android `2.5.4` 纯 Mod 真机实测及既有仅单机边界均如实列明。

## Windows 2.5.1–2.5.5 x64 + Mac 2.5.3 Mono + Android 2.5.3 / 2.5.4 全端 11.20.0 批次（2026-12-26）

- 用户已预授权基于 `v11.19.2`（`8e1f7d5d`）至最新默认主干 `origin/main @ b4479bdb` 精确纳入的 7 笔已审合提交，按两段式发版纪律（先发准备 PR 至 `main` 审合，再基于最终合入 SHA 干净重建全部产物并打标发布）推出全端 MINOR 正式版 **`v11.20.0`**（含 Windows `2.5.1–2.5.5` x64 IL2CPP、Mac `2.5.3` Mono 兼 `2.4.7`、Android `2.5.3` 与 `2.5.4` 纯 Mod 产物 A、同步升级《MOD V11.20.0 玩法图鉴》HTML / PDF，以及仅本地与 Windows 私有归档的 `android-253-beta.15` APK）。本批包含多项向后兼容新功能、32 PPU 高清像素重绘、Android 内存与贴图深度瘦身及战斗/接地修复，无旧存档或既有配置破坏（桌面按世界独立配置档由 `93` 扩至 **`101`** 项，`ModConfig.cs` 共 **`113`** 项 `Bind`，自动补货由 `13` 类 `17` 通道扩至 **`15` 类 `20` 通道**；Android 设备配置由 `111` 扩至 **`120`** 项，Harmony Hook owners 由 `593` 扩至 **`595`** + 5 条常规 ARM64 NativeDetour 与 1 条按需 `Mover.Update`；内置像素资源保持桌面 **`358`** / Android **`112`**，且三端 DLL 体积因大图下采样瘦身约 `850 KB`；共享联机总线保持 **`Channel 1..19`** 且 Channel 1 `CoopConfigSync` 同步全部 8 项新增分世界配置）：
  1. **三端新增「神器增强」、长枪/标枪自动补货与国民厅聚落接地修复（Issue `#800` / PR `#802`，`9bd7bf7b`）**：
     - 三端 F5「神器」页与 Android 玩家页新增「神器增强」（总开关 `ArtefactBoostEnabled` 默认关）：雷神之锤落雷数支持 `6(原版)/10/15/20/25` 档位并压缩落雷间隔、动态扩容 `LightningStrike` 对象池至 `count + 4`；阿耳忒弥斯之弓箭数支持 `6(原版)/12/18/24/30/36` 档位并动态扩容 `ArtemisArrow` 对象池至 `count + 4`（`PatchDivine_ArtefactBoost` 在 `ItemOfPower.OnEnable` 与 `TriggerItemAbility` 生效，新增 1 个 Hook owner / 2 个目标；连同 `#798` 盾墙动态槽 `Formation_StartRecruiting_ShieldWallTotem_Patch` 新增 1 个 Hook owner，Android 2.5.3/2.5.4 Hook owners 共由 `593` 扩至 `595`）；
     - 三端「自动补货」扩充至 **`15` 类 / `20` 通道**：新增「长枪兵 · 长矛（左右翼独立目标 `0–200`，默认 `15`）」与「标枪兵 · 标枪（全岛单目标 `1–200`，仅埃及可用，默认 `15`）」，以上 8 项均纳入 `world-profiles.v1.json` 分世界持久化与 `CoopConfigSync` Channel 1 同步；
     - 修复国民厅村庄/城镇建筑贴图接地高度下沉问题：`CitizenSettlementPolicy.ResolveGroundY` 改用 `World.GroundCollider.bounds.max.y`（缺失回退 `0.875f`）对齐地表；
  2. **Android 跨世界内存/贴图 GPU-only 瘦身、稳态日志止噪与可选 60 / 90 / 120 FPS 帧率上限（Issue `#793` / PR `#797`，`64f79f6b`）**：
     - 跨世界坐骑、神器与埃及舰队小船按需懒加载并在切世卸载时释放缓存；3 张 `1774×887` 地图坐骑大图下采样至 `444×222`；21 条路径启用 `markNonReadable=true` 及 14 张图集读后 `Apply(false, true)` 释放 CPU 贴图镜像（实测 `-122~182 MB PSS`、冷启提速 `21.3%`、HWM 降 `215 MB`）；
     - 抑制 `[CrossWorldMount]/[GuardRank]/[KnightStyle]` 高频重复日志，Android HUD `OnGUI` 限流至 `Repaint`，`android/Probe.cs` 改为编译期生成的 `ProbeBuildInfo.Version` 自动同步 `.csproj` 版本；
     - Android 悬浮面板首页新增设备本地「帧率上限」步进项（`60(默认) / 90 / 120 FPS`，持久化于 `MelonPreferences.cfg` 的 `TargetFrameRate`，通过 Android API 30+/31+ `Surface.setFrameRate` JNI 投票并支持切后台刷新）；
  3. **巨臂抛掷怪 32 PPU 高清重绘与战斗/编队/射程/越墙综合修复（Issue `#799` / PR `#803` `ed585072` + Issue `#798` / PR `#801` `537de844`）**：
     - 巨臂抛掷怪原造型 1:1 忠实升格为 **`96×72 @ 32 PPU`** 高清像素图集（`il2cpp/Assets/GreedHurlerAtlas.png`，`768×504`、`8×7` 格 `55` 有效帧、`48,093 B`，凶悍锯齿尖牙 + 肌肉纹理 + 对标原版 Boss 的 `12` 帧 `1.65s` 丝滑熔塌死亡动画，SHA-256 `344fc1992118f2b3f6aa526409891896ad9a0160ba1ef5126aec88fe8411f225`）；
     - 巨臂抛掷怪受击改为原版同款 `0.2s` 暗红淡出、血量继承原生 `Boss` `150` 血、移速采用方案 A（`1.0×` 原生速度，接战前封顶 `1.60`）；
     - 盾墙编队动态扩容 `5..12` 槽（覆盖原生北境与移植世界）；自由弓手与骑士随从夜间守墙站位按 2.5.3 实测射程 `5.5` 前移；中世纪散射额外箭新增 `ParabolaCast` 越墙校验；
  4. **埃及标枪兵脱管射击/攻击协程幽灵分裂修复（Issue `#795` / PR `#796`，`c71b0b3b`）**：
     - 修复埃及标枪兵脱管射击/攻击协程导致的幽灵抛掷分裂并清理失效商店引用；
  5. **开源许可证补齐与仓库默认集成主干切换（`#297` `59467935` + `b4479bdb`）**：
     - 补齐原创 Mod 代码 MIT `LICENSE`、`THIRD_PARTY_NOTICES.md` 与 `README.md`；仓库默认集成主干由 `release/v9.5.13` 正式切换为 **`main`**。
  整批包含多项向后兼容玩家可见新功能且无旧存档或配置不兼容破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.19.2` → **`11.20.0`**。
- 本批在单一 GitHub Public Release `v11.20.0` 提供 **4 份 100% 独立纯 Mod 正式包**、构建清单、中文更新/玩法说明及同步升级的《MOD V11.20.0 玩法图鉴》（HTML / PDF）（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.5 x64（IL2CPP）**：`KingdomEnhancedMod_v11.20.0_Windows251-255_x64.zip`；
  2. **Mac 2.5.3 Mono（Universal 2，兼容 2.4.7）**：`KingdomEnhancedMod_v11.20.0_Mac253_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.20.0_Android253_PureMod.zip`；
  4. **Android 2.5.4 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.20.0_Android254_PureMod.zip`（与 `2.5.3` 通过编译元数据与发版前 `AdapterTests --strict` 双向门控严格分包；运行时无自动拒装拦截，请玩家按设备游戏版本手动选用）；
  5. **视觉玩法图鉴**：`MOD_V11.20.0玩法图鉴.html` 与 `MOD_V11.20.0玩法图鉴.pdf`。
  一体化私测 APK `android-253-beta.15`（基于 `ca4d` `2.5.3` 底座、`versionCode=25978` 与长期私钥 `8d2067e5...`）仅归档于本机 `.local/releases/android-253-beta.15/` 与 Windows `E:\ohmymods-releases\v11.20.0\android-253-beta.15\`，绝不入仓亦绝不上传 GitHub Release；严禁绕过 `2.5.4` 原厂 PairIP。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（`android/Probe.cs` 经 `ProbeBuildInfo.Version` 自动继承 `11.20.0`）、四路程序集 `AssemblyFileVersion`（`11.20.0.0`）与 `AssemblyInformationalVersion`（`11.20.0+<最终合入SHA>`）、Git 标签 `v11.20.0`、四份公开包名、`RELEASE_MANIFEST_v11.20.0_*.json`、`release/MOD_V11.20.0版本更新说明.txt`、`release/MOD_V11.20.0功能与玩法说明.md` 与《MOD V11.20.0 玩法图鉴》统一使用 `11.20.0`。
- 此条仅登记版本决定，不预付发布状态；实际 `main` PR 审合、tag、GitHub Release、五份产物（4 份公开纯 Mod ZIP + 私有 `android-253-beta.15` APK）与图鉴体积/SHA-256、Mac `2.5.3` Mono 洁净解包 `--check-only` 与 ARM64 实机冷启冒烟、Windows 归档与空闲副本热更情况以第二阶段终版发布回执为准。正式合入 `main` 后，须基于最终合入 SHA 干净重建全部产物并核验 DLL 元数据精确等于 `11.20.0+<最终合入SHA>`、内置资源桌面 `358` / Android `112`、Android `2.5.3` & `2.5.4` `AdapterTests --strict`（`3946/0`）双向零失配、零游戏文件泄漏扫描 0 命中后再打标发布。Android `90/120 FPS` 不同厂商高刷屏实机表现、Android `2.5.4` 纯 Mod 真机实测、Steam 双人联机长局、Intel x86_64 实体 Mac 及既有仅单机边界均如实列明。

## Windows 2.5.1–2.5.5 x64 + Mac 2.5.3 Mono + Android 2.5.3 / 2.5.4 全端 11.20.1 批次（2026-12-26）

- 用户已授权基于 `v11.20.0`（`8c802e54`）至 `origin/main @ 77e9bbc3` 精确纳入的 2 笔已审合提交，按两段式发版纪律（先开准备 PR `--base main` 审合，再基于最终合入 SHA 干净重建全部产物并打标发布）推出全端 PATCH 修订版 **`v11.20.1`**（含 Windows `2.5.1–2.5.5` x64 IL2CPP、Mac `2.5.3` Mono 兼 `2.4.7`、Android `2.5.3` 与 `2.5.4` 纯 Mod 产物 A，以及仅本地与 Windows 私有归档的 `android-253-beta.16` APK）。本批全部为体验优化与实机 Bug 修复，无新增玩法开关、无旧存档或配置破坏（桌面按世界独立配置档保持 **`101`** 项、`ModConfig.cs` 保持 **`113`** 项 `Bind`、自动补货保持 **`15` 类 / `20` 通道**，Android 配置保持 **`120`** 项、`595` Harmony Hook owners + 5 条常规 ARM64 NativeDetour，内置资源保持桌面 **`358`** / Android **`112`**，共享联机总线保持 **`Channel 1..19`**；完整玩法与离线视觉图鉴沿用 `V11.20.0`）：
  1. **桌面端「营火账簿」F5 面板右侧开关统一对齐 + 三端自动补货原生上限收紧（Issue `#805` / PR `#807`，`a7c023ae`）**：
     - `il2cpp/ModPanelLayout.cs`（`ToggleSquareX` / `CompositeSliderRects` / `CompositeBadgeRect` / `CompositeRightToggleHit`）与 `il2cpp/ModPanel.cs` 将桌面端 F5 面板所有带开关的复合行（单目标自动补货行与弓箭页 2 项复合行）橙色开关方块统一对齐至最右侧同一纵列（`标题 | [− === +] | 数值 | [■]`），点击左侧标题或右侧方块均可切换；`tests/mod-panel-layout` 扩充至 `10` 组右对齐与热区不相交用例；
     - 三端（Windows / Mac / Android）收紧存在明确原生货架或弹药上限的自动补货目标范围：埃及卷轴书铺 `PapyrusScrollsTarget` `1–4`（原 `1–10`）、铁匠铺大铁剑 `ForgeSwordsTarget` `1–4`（原 `1–10`）、希腊火焰塔弹药 `FireTowerAmmoTarget` / 左右翼 `0–12`（默认 **`12`**，原默认 `15` / 上限 `200`）；旧配置与分世界档案超限值自动平滑夹回；火药桶与各职业人数上限保持不变；
  2. **商站与传送门集市图层/木牌位置/墙外招募与满编体验修复 + 无害日志降噪（Issue `#806` / PR `#808`，`77e9bbc3`）**：
     - `PatchWorld_TradingPostCaravan.cs`（`FindBuildingReferenceRenderer`）与 `TradingPostCaravanVisuals.cs` 将商站及传送门集市帐篷绑定至原生背景建筑层，修复帐篷遮挡君主与飞马的图层错位；
     - `TradingPostCaravanPolicy.cs` 将集市建造/招募木牌水平外移至帐篷外侧清晰空位（`MarketSignOffsetX = 7.45f`）并按可玩边界调整侧向判定（`MarketSideSign`）；
     - `ForeignMercenaryPolicy.cs`（`ClampSpawnX` / `ClampShoveX`）与 `PatchRoles_ForeignMercenaries.cs` 取消墙外集市招募与受击击退时的城墙瞬移夹回，改在集市现场出生并同步金白现身粒子/提示音（`MercFx.Recruit`）后自行跑回防线；
     - `TradingPostCaravanPolicy.ShouldShowRecruitSign` 在对应外国雇佣兵达到上限后自动隐藏招募木牌，减员后自动恢复；
     - `Patch_MountIslandFreshObserver.cs` 将 Mac 冷启无出发前像 `[MountIslandFresh]` 降为单次 Info，`PatchPerformance_NightVolley.cs` 在暂停菜单（`Game.State.Menu` 且 `timeScale <= 0`）静音 `[ClockDiag]`。
  整批无新增玩法功能且无旧存档或配置不兼容破坏，按整批最高变更类型递增一次 PATCH：`11.20.0` → **`11.20.1`**。
- 本批在单一 GitHub Public Release `v11.20.1` 仅提供 **4 份 100% 独立纯 Mod 正式包**、构建清单与中文更新说明（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥；玩法图鉴沿用 `V11.20.0` HTML / PDF）：
  1. **Windows 2.5.1–2.5.5 x64（IL2CPP）**：`KingdomEnhancedMod_v11.20.1_Windows251-255_x64.zip`；
  2. **Mac 2.5.3 Mono（Universal 2，兼容 2.4.7）**：`KingdomEnhancedMod_v11.20.1_Mac253_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.20.1_Android253_PureMod.zip`；
  4. **Android 2.5.4 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.20.1_Android254_PureMod.zip`（与 `2.5.3` 通过编译期元数据与发版前 `AdapterTests --strict` 双向门控严格分包；运行时无自动拒装拦截，请玩家按设备游戏版本手动选用）。
  一体化私测 APK `android-253-beta.16`（基于 `ca4d` `2.5.3` 底座、`versionCode=25978` 与长期私钥 `8d2067e5...`）仅归档于本机 `.local/releases/android-253-beta.16/` 与 Windows `E:\ohmymods-releases\v11.20.1\android-253-beta.16\`，绝不入仓亦绝不上传 GitHub Release；严禁绕过 `2.5.4` 原厂 PairIP。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（`android/Probe.cs` 经 `ProbeBuildInfo.Version` 自动继承 `11.20.1`）、四路程序集 `AssemblyFileVersion`（`11.20.1.0`）与 `AssemblyInformationalVersion`（`11.20.1+<最终合入SHA>`）、Git 标签 `v11.20.1`、四份公开包名、`RELEASE_MANIFEST_v11.20.1_*.json` 与 `release/MOD_V11.20.1版本更新说明.txt` 统一使用 `11.20.1`。
- 此条仅登记版本决定，不预付发布状态；实际 `main` PR 审合、tag、GitHub Release、五份产物（4 份公开纯 Mod ZIP + 私有 `android-253-beta.16` APK）体积与 SHA-256、Mac `2.5.3` Mono 洁净解包 `--check-only` 与 ARM64 实机冷启冒烟、Windows 归档与空闲副本热更情况以第二阶段终版发布回执为准。正式合入 `main` 后，须基于最终合入 SHA 干净重建全部产物并核验 DLL 元数据精确等于 `11.20.1+<最终合入SHA>`、内置资源桌面 `358` / Android `112`、Android `2.5.3` & `2.5.4` `AdapterTests --strict`（`3947/0`）双向零失配、零游戏文件泄漏扫描 0 命中后再打标发布。Android `90/120 FPS` 不同厂商高刷屏表现、Android `2.5.4` 纯 Mod 真机实测、Steam 双人联机长局、Intel x86_64 实体 Mac 及既有仅单机边界均如实列明。

## Windows 2.5.1–2.5.5 x64 + Mac 2.5.3 Mono + Android 2.5.3 / 2.5.4 全端 11.21.0 批次（2026-12-27）

- 用户已一次性授权基于 `v11.20.1`（`27e5b0fb`）至最新 `origin/main @ acbc1df6` 精确纳入的 2 笔已审合提交，按两段式发版纪律（先开准备 PR `--base main` 审合，再基于最终合入 SHA 干净重建全部产物并打标发布）推出全端 MINOR 正式版 **`v11.21.0`**（含 Windows `2.5.1–2.5.5` x64 IL2CPP、Mac `2.5.3` Mono 兼 `2.4.7`、Android `2.5.3` 与 `2.5.4` 纯 Mod 产物 A、同步升级《MOD V11.21.0 玩法图鉴》HTML / PDF，以及仅本地与 Windows 私有归档的 `android-253-beta.17` APK）。本批新增向后兼容的大型联动玩法，无旧存档或既有配置破坏（桌面按世界独立配置档由 `101` 扩至 **`102`** 项，`ModConfig.cs` 由 `113` 扩至 **`114`** 项 `Bind`，角色缩放由 `80` 扩至 **`82`** 项，自动补货保持 **`15` 类 / `20` 通道**；Android 配置由 `120` 扩至 **`121`** 项（`119` 跨平台 + `2` `#if ANDROID`），Harmony Hook owners 由 `595` 扩至 **`610`** + 5 条常规 ARM64 NativeDetour；内置资源因接入 9 张 32 PPU 定稿图集由桌面 `358` / Android `112` 扩至桌面 **`367`** / Android **`121`**；共享联机总线由 `Channel 1..19` 扩至 **`Channel 1..20`**，新增 `ChannelMetroOutpost = 20` 且 Channel 1 `CoopConfigSync` 同步 `MetroOutpostEnabled`）：
  1. **《誓死坚守》联动——地铁前哨 + 现代突击步兵 + 专属战地工程兵 + 燃烧瓶借东风联动（Issue `#810` / PR `#812`，`acbc1df6`）**：
     - 三端新增开关 **`MetroOutpostEnabled`**（默认 **关闭**，桌面 F5「世界」页标签 `地铁前哨（誓死坚守）` 扩至 `14` 项 / Android「世界」页同标签，接入分世界持久化与 Channel 1 联机同步）；
     - **地铁前哨与破土彩蛋**：主城升至石城（`Castle5`）后每岛解锁 1 座随机三款外观（Dir A / B / C）地铁前哨，君主佩戴皇冠首次靠近 `7u` 内触发一次性 `3.1s` 破土而出彩蛋（开场 `0.08/0.65s` 与 `2.3s` 落位 `0.055/0.28s` 二段相机微震、裂地土堆扬尘、熄灯体两段机械顿挫顶出、应急黄灯点亮后土堆自动下沉露完整沙袋地基与两侧招募木牌）；前哨及兵种、铁丝网、跨岛随船编组均写入独立持久文档并接入 `ChannelMetroOutpost = 20` 主客仲裁与状态同步；
     - **现代突击步兵（`mod.metro_trooper`，上限 `4`/岛、随船 `2`、9 币、`4 HP`）**：`1` 伤 × `5` 连发 × `10` 发弹匣（`2.2s` 换弹，补给下 `1.76s`），遇 `4+` 墙外怪或近墙重型怪（`2u` 内）投掷燃烧瓶（冷却 `20s`，补给下 `16s`），落地复用原版 `OilBarrel.damagingAreaPrefab` 地面火带并通过 `ZhugeEastWindRuntime.BeginExternalFire / EndExternalFire` 无缝联动孔明「借东风」；
     - **专属战地工程兵（`mod.metro_engineer`，上限 `2`/岛、随船 `2`、8 币、`4 HP`）**：不占原版工匠槽位，电焊（拉下护目镜 + 蓝白弧光）与镐击交替每 `0.8s` 抢修受损外墙（`+1 HP`）；白昼无威胁时以工兵铲在墙外 `1.6u` 架设铁丝网（`100 HP`，`0` 伤害但接触期间持续施加 `0.625×` 减速、单次持续 `0.35s`，每名敌人每 `1s` 结算磨损轻怪 `5`/重怪 `25`，当日被拆后次日可重拉）；定期为 `4u` 内同侧突击步兵提供 `12s` 弹药补给（换弹与燃烧瓶冷却 `-20%`）；跨岛随船带往未建石城新岛的突击步兵与工程兵在落地后立即可用；
     - **白昼休闲与体型缩放**：双兵种均带白昼无威胁 `LeisureA/B` 休闲动作，并纳入 F5「缩放」与 Android「体型」页 **`82`** 项目录（`mod.metro_trooper`「现代突击步兵」/ `mod.metro_engineer`「战地工程兵」）；
     - **9 张 32 PPU 定稿图集与 Android 门控**：接入 `MetroOutpostBuildingsAtlas`、`MetroOutpostBreachFg`、`MetroOutpostBreachDustAtlas`、`MetroBarbedWireAtlas`、`MetroMolotovProjAtlas`、`MetroWeldingArcAtlas`、`MetroResupplyIconAtlas`、`MetroAssaultTrooperAtlas`、`MetroFieldEngineerAtlas`（无自绘火带），Android `Patch_ProfessionCombatHooks` 新增 15 个 Hook owners（共 **`610`**），双版 `AdapterTests --strict` 扩至 **`3985 passed / 0 failed`**；
  2. **三界三线并发与地下地铁世界初步设计草案（Issue `#810` / PR `#811`，`5709efa3`）**：
     - 新增 `docs/development/three-realms-metro-design.md`，沉淀地下地铁世界后续设计规划（纯设计文档，不改变现有玩法）。
  本批包含向后兼容的新增联动玩法且无旧存档或既有配置破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.20.1` → **`11.21.0`**。
- 本批在单一 GitHub Public Release `v11.21.0` 仅提供 **4 份 100% 独立纯 Mod 正式包**、构建清单、中文更新/完整玩法说明与升级版《MOD V11.21.0 玩法图鉴》（HTML / PDF）（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.5 x64（IL2CPP）**：`KingdomEnhancedMod_v11.21.0_Windows251-255_x64.zip`；
  2. **Mac 2.5.3 Mono（Universal 2，兼容 2.4.7）**：`KingdomEnhancedMod_v11.21.0_Mac253_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.21.0_Android253_PureMod.zip`；
  4. **Android 2.5.4 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.21.0_Android254_PureMod.zip`（与 `2.5.3` 通过编译期 `[AssemblyMetadata("GameInteropVersion")]` 与发版前 `AdapterTests --strict --version <目标版本>` 双向交叉版本校验严格分包；运行时无自动拒装拦截，请玩家按设备游戏版本手动选用）。
  一体化私测 APK `android-253-beta.17`（基于 `ca4d` `2.5.3` 底座、`versionCode=25978` 与长期私钥 `8d2067e5...`）仅归档于本机 `.local/releases/android-253-beta.17/` 与 Windows `E:\ohmymods-releases\v11.21.0\android-253-beta.17\`，绝不入仓亦绝不上传 GitHub Release；严禁绕过 `2.5.4` 原厂 PairIP。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（`android/Probe.cs` 经 `ProbeBuildInfo.Version` 自动继承 `11.21.0`）、四路程序集 `AssemblyFileVersion`（`11.21.0.0`）与 `AssemblyInformationalVersion`（`11.21.0+<最终合入SHA>`）、Git 标签 `v11.21.0`、四份公开包名、`RELEASE_MANIFEST_v11.21.0_*.json`、`release/MOD_V11.21.0版本更新说明.txt`、`release/MOD_V11.21.0功能与玩法说明.md` 与离线《MOD_V11.21.0玩法图鉴》HTML / PDF 统一使用 `11.21.0`。
- 此条仅登记版本决定，不预付发布状态；实际 `main` PR 审合、tag、GitHub Release、五份产物（4 份公开纯 Mod ZIP + 私有 `android-253-beta.17` APK）体积与 SHA-256、离线图鉴终版重印、Mac `2.5.3` Mono 洁净解包 `--check-only` 与 ARM64 实机冷启冒烟、Windows 归档与空闲副本热更情况以第二阶段终版发布回执为准。正式合入 `main` 后，须基于最终合入 SHA 干净重建全部产物并核验 DLL 元数据精确等于 `11.21.0+<最终合入SHA>`、内置资源桌面 `367` / Android `121`、Android `2.5.3` & `2.5.4` `AdapterTests --strict --version <目标版本>` 正向匹配（`3985/0`）与双向交叉版本校验拦截（`3984/1`）、零游戏文件泄漏扫描 0 命中后再打标发布。地铁前哨跨端联机长局实玩、Android `90/120 FPS` 不同厂商高刷屏表现、Android `2.5.4` 纯 Mod 真机实测、Intel x86_64 实体 Mac 及既有仅单机边界均如实列明。

## Windows 2.5.1–2.5.5 x64 + Mac 2.5.3 Mono + Android 2.5.3 / 2.5.4 全端 11.21.1 批次（2026-12-27）

- 用户已一次性完整授权基于 `v11.21.0`（`8c902261`）至最新 `origin/main @ 20e9585d` 精确纳入的 2 笔已审合提交，按两段式发版纪律（独立 worktree 准备 PR 并经只读 `Codex gpt-6.3-astra (high)` 审查后 squash-merge 入 `main`，再基于最终合入 SHA 干净重建全部产物并打标发布）推出全端 PATCH 修订版 **`v11.21.1`**（含 Windows `2.5.1–2.5.5` x64 IL2CPP、Mac `2.5.3` Mono 兼 `2.4.7`、Android `2.5.3` 与 `2.5.4` 纯 Mod 产物 A、同步更新离线《MOD V11.21.1 玩法图鉴》HTML / PDF，以及仅本地与 Windows 私有归档的 `android-253-beta.18` APK）。本批全部为战斗平衡修复与像素美术重修，无新增玩法开关、无旧存档或配置破坏（桌面按世界独立配置保持 **`102`** 项、`ModConfig.cs` 保持 **`114`** 项 `Bind`、角色缩放保持 **`82`** 项、自动补货保持 **`15` 类 / `20` 通道**；Android 配置保持 **`121`** 项、`610` Harmony Hook owners + 5 条常规 ARM64 NativeDetour；内置资源保持桌面 **`367`** / Android **`121`**；共享联机总线保持 **`Channel 1..20`**，Channel 1 同步 `99` 项分世界玩法配置 + 同步全局项并保留 3 项客机本地 HUD）：
  1. **外域雇佣兵击退平衡修复（Issue `#814` / PR `#816`，`ae7f180e`）**：
     - `ForeignMercenaryPolicy.IsKnockbackImmune`（`hasBossComponent || hasCrusherComponent || IsHeavyEnemyType(enemyType)`，`enemyType is 5 or 6 or 8 or 9 or 10`）与 `PatchRoles_ForeignMercenaries.Push` 让巨型贪婪（`Boss` / `Crusher` 及重型敌方类型）完全免疫外域雇佣兵击退，并禁止回退到 `Rigidbody2D.AddForce`；
     - 新增按敌方目标 `IntPtr` 独立计时的 **`2.5s`** 击退冷却（`MercKnockbackTracker`，按 `0.12s` 扫描周期惰性清理过期条目，无过期条目时不分配、仅发现过期时按需分配临时列表，重置时清空）；
     - 精准下调击退力度：`M3` 重装弩手、`M5` 欧陆火枪兵与 `M10` 战国武士普攻/反斩击退均归 **`0f`**，`M1` 苏丹炮兵由 `5f / 4f` 降至 **`1.8f / 1.0f`**，`M4` 东方将军由 `5f` 降至 **`1.5f`**，`M10` 战国武士看破弹反由 `6f` 调整为保留 **`3.5f`**（`ParryKnockback`）；`tests/foreign-mercenaries` 扩充至 `25/0`；
  2. **巨臂抛掷怪纯原稿 32 PPU 重修与独立水平握拳砸墙动作（Issue `#815` / PR `#817`，`20e9585d`）**：
     - 彻底回归玩家原始无损底图（`scale3x_base`），完整恢复敦实猩猩厚拳、原版竖齿大口、干净 2–3 级大色块平涂与 16 帧全身联动行走（清除旧版钉耙手与杂乱树皮纹路），替换 `il2cpp/Assets/GreedHurlerAtlas.png`（`768×504`、`96×72 @ 32 PPU`、`37,281 B`，SHA-256 `7d0477b5cdb8bcc6f9c5f59bb00ee377a587e873620af70920970ee8a5bcc094`）；
     - 重做 `Melee #16..#25` 10 帧近战为**低位后拉蓄力 → 水平握拳重击砸墙**（`#21` 命中震屏），与高举过顶的 `Grab #27..#34` 抛投（6 帧 `0.00px` 掌心贴合）100% 区分，完整保留 12 帧 Boss 融化死亡动画；`tests/greed-hurler`（`16/16`）同步锁定新图集 SHA-256。
  整批无新增玩法功能且无旧存档或配置破坏，按整批最高变更类型递增一次 PATCH：`11.21.0` → **`11.21.1`**。
- 本批在单一 GitHub Public Release `v11.21.1` 仅提供 **4 份 100% 独立纯 Mod 正式包**、构建清单、中文更新/完整玩法说明与同步刷新新版巨臂抛掷怪动图及雇佣兵击退表的离线《MOD V11.21.1 玩法图鉴》（HTML / PDF）（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.5 x64（IL2CPP）**：`KingdomEnhancedMod_v11.21.1_Windows251-255_x64.zip`；
  2. **Mac 2.5.3 Mono（Universal 2，兼容 2.4.7）**：`KingdomEnhancedMod_v11.21.1_Mac253_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.21.1_Android253_PureMod.zip`；
  4. **Android 2.5.4 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.21.1_Android254_PureMod.zip`（与 `2.5.3` 通过编译期 `[AssemblyMetadata("GameInteropVersion")]` 与发版前 `AdapterTests --strict --version <目标版本>` 双向交叉版本校验严格分包；运行时无自动拒装拦截，请玩家按设备游戏版本手动选用）。
  一体化私测 APK `android-253-beta.18`（基于 `ca4d` `2.5.3` 底座、`versionCode=25978` 与长期私钥 `8d2067e5...`）仅归档于本机 `.local/releases/android-253-beta.18/` 与 Windows `E:\ohmymods-releases\v11.21.1\android-253-beta.18\`，绝不入仓亦绝不上传 GitHub Release；严禁绕过 `2.5.4` 原厂 PairIP。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（`android/Probe.cs` 经 `ProbeBuildInfo.Version` 自动继承 `11.21.1`）、四路程序集 `AssemblyFileVersion`（`11.21.1.0`）与 `AssemblyInformationalVersion`（`11.21.1+<最终合入SHA>`）、Git 标签 `v11.21.1`、四份公开包名、`RELEASE_MANIFEST_v11.21.1_*.json`、`release/MOD_V11.21.1版本更新说明.txt`、`release/MOD_V11.21.1功能与玩法说明.md` 与离线《MOD_V11.21.1玩法图鉴》HTML / PDF 统一使用 `11.21.1`。
- 此条仅登记版本决定，不预付发布状态；实际 `main` PR 审合、tag、GitHub Release、五份产物（4 份公开纯 Mod ZIP + 私有 `android-253-beta.18` APK）体积与 SHA-256、离线图鉴终版重印、Mac `2.5.3` Mono 洁净解包 `--check-only` 与 ARM64 实机冷启冒烟、Windows 归档与空闲副本热更情况以终版发布回执为准。正式合入 `main` 后，须基于最终合入 SHA 干净重建全部产物并核验 DLL 元数据精确等于 `11.21.1+<最终合入SHA>`、内置资源桌面 `367` / Android `121`、Android `2.5.3` & `2.5.4` `AdapterTests --strict --version <目标版本>` 正向匹配（`3985/0`）与双向交叉版本校验拦截（`3984/1`）、零游戏文件泄漏扫描 0 命中后再打标发布。外域雇佣兵新击退手感与巨臂怪水平砸墙实机长局、地铁前哨跨端联机长局、Android `90/120 FPS` 不同厂商高刷屏表现、Android `2.5.4` 纯 Mod 真机实测、Intel x86_64 实体 Mac 及既有仅单机边界均如实列明。

## Windows 2.5.1–2.5.5 x64 + Mac 2.5.3 Mono + Android 2.5.3 / 2.5.4 全端 11.22.0 批次（2026-12-31）

- 用户已明确批准按【方案 A】基于 `v11.21.1`（`a2dc0bea`）至最新 `origin/main @ f3183ee1` 精确纳入的 10 笔功能/修复/美术提交（过滤 2 笔纯设计/路由文档提交 `c076d521`、`146641be`），按两段式发版纪律（Phase 1 独立 worktree 准备 Release PR 并经独立只读 `Codex gpt-6.3-astra (high)` 发版关口审查，总控审合入 `main` 后由 Phase 2 基于最终合入 SHA 干净重建全部产物、刷新离线图鉴并打标发布）推出全端 MINOR 正式版 **`v11.22.0`**（含 Windows `2.5.1–2.5.5` x64 IL2CPP、Mac `2.5.3` Mono 兼 `2.4.7`、Android `2.5.3` 与 `2.5.4` 纯 Mod 产物 A、同步更新离线《MOD V11.22.0 玩法图鉴》HTML / PDF，以及严格仅本机与 Windows 私有归档的 `android-253-beta.19` APK）。本批包含多项向后兼容的新玩法、自动补货扩展、缩放与立绘完善及关键 P0/战斗/布局修复，无旧存档或既有配置不兼容破坏（桌面按世界独立配置档由 `102` 扩至 **`104`** 项，`ModConfig.cs` 由 `114` 扩至 **`117`** 项 `Bind`，F5「世界」页由 `14` 扩至 **`15`** 项，角色缩放目录由 `82` 扩至 **`87`** 项，自动补货由 `15` 类 `20` 通道扩至 **`16` 类 / `21` 通道**；Android 配置由 `121` 扩至 **`123`** 项（`121` 项无条件注册 + `2` 项 `#if ANDROID`），Harmony Hook owners 由 `610` 扩至 **`612`** + `5` 条常规 ARM64 NativeDetour；内置资源因接入地下世界 `37` 张 32 PPU 图集由桌面 `367` 扩至 **`404`**，Android 保持 **`121`**（`CitizenSettlementAtlas.png` 原位替换）；共享联机总线保持 **`Channel 1..20`**，Channel 1 `CoopConfigSync` 同步分世界玩法配置由 `99` 扩至 **`101`** 项 + 同步全局项并保留 3 项客机本地 HUD）：
  - **【三端全同步生效（Win + Mac + Android 2.5.3 / 2.5.4）】**：
    1. **桌面 F5 缩放立绘修复 + 三端五位雇佣兵体型滑块、3 级国民厅提速与自动补货新增国民厅（Issue `#820` / PR `#821`，`ddd5f374`）**：桌面端（Windows + Mac，`RolePortraitCache.cs` 受 `#if !ANDROID` 门控）补齐现代突击步兵、战地工程兵与 5 位外域雇佣兵内嵌立绘，并为临时采样根 `KEM_PortraitSample` 补挂 `Animator` 修复预制体立绘缺失；三端同步将 `RoleScaleCatalog` 新增 5 位外域雇佣兵（`mod.merc_sultan` / `mod.merc_crossbow` / `mod.merc_general` / `mod.merc_musketeer` / `mod.merc_samurai`，目录扩至 **`87`** 项）；3 级国民厅产人间隔由 `120s` 提速至 **`90s`**（2 级 `150s`、原生默认 `240s`）；新增 **`CitizenHallRestock`** 与自动补货第 16 类 **`国民厅`** 通道（`RoleCitizenHall = 15`，**`1..6` 人起买**、默认 `4`，仅购买城墙内安全国民厅可用人口并受无业村民上限约束，同步接入桌面 `WorldConfigSnapshot` / `CoopConfigSync` Channel 1 与 Android `MobilePlayerConfig` / `Patch_EconomyAutoRestockMenu`，三端自动补货扩至 **`16` 类 / `21` 通道**）；
    2. **原版大肚子怪穿墙防误伤完整外墙内守军 + 巨臂抛掷怪砸墙/抛投反馈（Issue `#822` / PR `#823`，`b8e3674d`）**：新增 `BossWallOcclusionPolicy` 与 `PatchWorld_BossWallOcclusion`（`Boss.OnAnimBashImpact` 作用域 + `Damageable.ReceiveDamage` 拦截，仅在 Boss 位于完整外墙外且非建筑目标位于完整外墙内时阻断穿墙误伤），同步保护埃及骑士随从、外域雇佣兵与幕府武士等守军（已入桌面与 Android，Android Hook owners 由 `610` 扩至 **`612`**）；巨臂抛掷怪近战砸墙震屏由 `0.25f` 提至 **`0.5f`** 并在第 5 帧命中时刻触发，抛投脱手前段补齐音效反馈；
    3. **诸葛亮观星台防与长枪/标枪店重叠与 Z 序修复 + 国民厅邻避与占位（Issue `#834` / PR `#836`，`7c418c71`）**：`ZhugeCottagePlacementPlanner` 移除过窄紧凑档并将商店净距扩展为 `halfWidth + NativeShopMinHalfWidth`，同步修正观星台 Z 序防与长枪/标枪店重叠；国民厅新增邻近农舍/商店/地标水平避让（`VisualOffsetX`）与原生 `PayableBlocker` 占位保护；
    4. **国民厅瘦身 Dir B v2 新图集与紧凑偏移（Issue `#835` / PR `#837`，`5760fc5c`）**：替换为原版石铁城堡对称石厅 + 中井设计的 **`CitizenSettlementAtlas.png`**（`320×416` / `2×4` 共 8 帧，单帧 `160×104 @ 32 PPU = 5.0u × 3.25u`，`19,457 B`，SHA-256 `12c9fdcdcc97f356c393bc31824bba5bf0b8eca372fc341f2c70c35944b12a0f`，桌面与 Android 同步原位替换），收紧木牌偏移至 `SignOffsetX = 2.25f`、左右摊位至 `±1.40625f`；
    5. **诸葛亮流马 6 格同步数组越界 P0 修复与阶段化诊断（Issue `#838` / PR `#839`，`5f6dbdb2`）**：将 `ZhugeSync.MaxLiumaBarrels` 与 `ZhugeLiumaPolicy.MaxBarrels = 6` 对齐、同步载荷由 `32` 字节扩至 **`LiumaBytes = 41`**，根治全平台解锁诸葛工坊后每帧 `IndexOutOfRangeException` 导致观星台无法刷出的严重故障；新增零稳态开销的 `ZhugeDiagnostics`（最多 4 行堆栈）与 `ZhugeFaultGate`（上限 16 种去重异常）；
  - **【仅 PC 端先行生效（Windows 2.5.1–2.5.5 + Mac 2.5.3 Mono 兼 2.4.7；Android 未接入）】**：
    6. **天朝 400u 工程清缝、岸阶层序修正、33 盏夜间宫灯与 Phase 2 云雾付费拓疆玩法（Issue `#824` / PR `#826` `39ba6fa2` + Issue `#828` / PR `#829` `1fa8d50e`）**：清理天朝 400u 全境街缝（最终布局含 `25` 段院后墙 `wall-bridge` 并接地悬空游廊）、分区过渡宫墙与坊市/码头树林、修正岸阶层序；新增 **`33` 盏**地标夜间宫灯（`PalaceNightLanterns`，17:30–19:30 渐亮、19:30–04:30 满亮微摇曳、04:30–06:30 渐熄）；桌面 F5「世界」页新增全局开关 **「天朝云雾付费拓疆」**（`PalaceCloudExpansionEnabled`，**默认开启**，持久化键 `KEM.Palace.CloudExpansion.v1`）：默认开放中轴城区（`-20u..+17.44u`），东西两侧各 **`5` 级**（`15 / 25 / 40 / 60 / 80` 金币）向东西界碑投币逐区触发 `1.8s` 拨云消散动画外扩至东西全境（天朝延续既定 PC 单机独享边界 `#if !ANDROID`）；
    7. **地下世界 V1：Land 15 跨生态地铁隧道战役（Issue `#825` / PR `#830` `cf10ba3c` + PR `#832` `15fc2e88` + PR `#833` `aa62fbb3`）**：采用 `#if BIE6 && !ANDROID` 与单机/本地主机门控（`!NetworkBigBoss.IsOnline`），**本版仅 PC 单机先行，安卓触屏适配与联机拓展留待后续版本**：
       - **M3a 场景与安全往返**：开启「地铁前哨（誓死坚守）」并在地表岛建出地铁前哨后，于地铁深井入口（`±0.9u`，不可携隐士乘骑）按 **`↓`** 下潜至独立地下世界 **Land 15**（`±80u` 隧道，步行边界 `±77.5u`，**首次下潜 `12` 金币，解锁后免费往返**），于中央供电站升井电梯（`±2.4u`）按 **`↓`** 免费返回原地表岛；原生保存链隔离船只/猎犬状态并由 `KEM.Underground.Trip.v1` 持久化往返记录；
       - **M3b 防线、暴动波次、菌巢清剿与据点存档**：中央供电站 Lv1–Lv3（HP `120/200/320`，升级 `14/24` 币）、两侧 6 道防爆墙 Lv1–Lv3（HP `80/160/280`，造价 `4/8/14` 币，Lv3 电弧反伤 `8` 伤）、4 座机枪哨塔 T1/T2（造价 `10/16` 币，12 发过热冷却 `3s`）、4 处车厢路障（切割 `6/10` 币解锁中/深区）、4 类友军（现代突击步兵 `4` 币 / 战地工程兵 `5` 币 / Lv3 地下喷火兵 `12` 币 / 终极母巢解锁装甲轨道车 `20` 币 `160 HP`）、3 类地下敌军（爬行者 `12 HP` / 自爆囊怪 `18 HP` `28` 伤自爆 / 重装甲壳巨兽 v2 `46 HP` 免疫击退 `13` 伤重砸）、常规与每 3 波一次的高密度暴动波次、两侧共 6 座菌巢（前哨 `180/260 HP` 奖 `10` 币 + 终端母巢 `500 HP` 奖 `20` 币，双端母巢全灭即战役胜利）与 `KEM.Underground.State.v1` 战略检查点持久化；
       - **37 张地下世界 32 PPU 像素资产（`il2cpp/Assets/Underground/*.png`）**：含 3 套背景区段、4 块站牌、3 级发电站、3 级防爆墙、T1/T2 机枪哨塔、喷火兵/装甲轨道车/爬行者/自爆怪/重装甲壳巨兽 v2 动画帧、前哨/母巢、车厢路障、补给箱与碎石堆，桌面端内嵌资源总数扩至 **`404`**。
  本批包含多项向后兼容的新玩法且无旧存档或既有配置破坏，按整批最高变更类型递增一次 MINOR 并使 PATCH 归零：`11.21.1` → **`11.22.0`**。
- 本批在单一 GitHub Public Release `v11.22.0` 仅提供 **4 份 100% 独立纯 Mod 正式包**、构建清单、中文更新/完整玩法说明与升级版《MOD V11.22.0 玩法图鉴》（HTML / PDF）（严格 0 游戏本体 / 0 APK / 0 `Assembly-CSharp.dll` / 0 预生成 `interop` / 0 个人配置、存档与密钥）：
  1. **Windows 2.5.1–2.5.5 x64（IL2CPP）**：`KingdomEnhancedMod_v11.22.0_Windows251-255_x64.zip`；
  2. **Mac 2.5.3 Mono（Universal 2，兼容 2.4.7）**：`KingdomEnhancedMod_v11.22.0_Mac253_Mono.zip`（严格 4 插件 DLL / 0 冲突 BCL shim）；
  3. **Android 2.5.3 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.22.0_Android253_PureMod.zip`；
  4. **Android 2.5.4 纯 Mod 包（产物 A）**：`KingdomEnhancedMod_v11.22.0_Android254_PureMod.zip`（与 `2.5.3` 通过编译期 `[AssemblyMetadata("GameInteropVersion")]` 与发版前 `AdapterTests --strict --version <目标版本>` 双向交叉版本校验严格分包；运行时无自动拒装拦截，请玩家按设备游戏版本手动选用）。
  一体化私测 APK `android-253-beta.19`（基于 `ca4d` `2.5.3` 底座、`versionCode=25978` 与既有长期签名私钥）严格仅归档于维护者本机与 Windows 私有归档目录，绝不入仓亦绝不上传 GitHub Release；严禁绕过 `2.5.4` 原厂 PairIP。
- `il2cpp/KingdomEnhancedMod.csproj`、`mono/OhMyMods.MacMono.csproj`、`mono/PublicizerPatcher/OhMyMods.PublicizerPatcher.csproj`、`mono/PublicizerPatcher/PublicizerPatcher.cs`、`android/OhMyMods.AndroidProbe.csproj`（`android/Probe.cs` 经 `ProbeBuildInfo.Version` 自动继承 `11.22.0`）、四路程序集 `AssemblyFileVersion`（`11.22.0.0`）与 `AssemblyInformationalVersion`（`11.22.0+<最终合入SHA>`）、Git 标签 `v11.22.0`、四份公开包名、`RELEASE_MANIFEST_v11.22.0_*.json`、`release/MOD_V11.22.0版本更新说明.txt`、`release/MOD_V11.22.0功能与玩法说明.md` 与离线《MOD_V11.22.0玩法图鉴》HTML / PDF 统一使用 `11.22.0`。
- 此条仅登记版本决定，不预付发布状态；实际 `main` PR 审合、tag、GitHub Release、五份产物（4 份公开纯 Mod ZIP + 私有 `android-253-beta.19` APK）体积与 SHA-256、离线图鉴终版重印、Mac `2.5.3` Mono 洁净解包 `--check-only` 与 ARM64 实机冷启冒烟、Windows 归档与空闲副本热更情况以第二阶段终版发布回执为准。正式合入 `main` 后，须基于最终合入 SHA 干净重建全部产物并核验 DLL 元数据精确等于 `11.22.0+<最终合入SHA>`、内置资源桌面 `404` / Android `121`、Android `2.5.3` & `2.5.4` `AdapterTests --strict --version <目标版本>` 正向匹配（`4017/0`）与双向交叉版本校验拦截（`4016/1`）、零游戏文件泄漏扫描 0 命中后再打标发布。**实机长局观察与既定平台边界**：地下世界 V1（Land 15 地铁隧道战役）与天朝云雾付费拓疆均为本版 PC 单机先行（Android 未接入，地下世界暂不开放网络联机），其在各生态长局多往返/存读档/高压暴动波次下的实战体验、国民厅新图集与自动补货长局经济表现、诸葛亮流马 6 格联机长局、大肚子怪穿墙防护全生态实机、Android `90/120 FPS` 不同厂商高刷屏表现、Android `2.5.4` 纯 Mod 真机实测、Intel x86_64 实体 Mac 及既有仅单机边界均如实列为持续观察边界。

## 发布与候选

- 每次正式发布先核对最新已公开正式版及其后的全部待发布差异；变更日志按玩家可理解的完整条目去重，同一问题的内部返修归入原条目。
- 合并 PR、本地安装或内部构建不等于正式发布，不因此逐次增加正式版本号。
- 测试候选可使用 `X.Y.Z-rc.1`、`X.Y.Z-rc.2`；另外记录 commit 与 DLL SHA256，候选轮次不累计到正式版本三段中。
- 正式版的 csproj / 插件版本、日志 build、Git 标签、包名、manifest 与更新说明使用同一版本号；同步相关玩家文档，历史发布内容不改写成最新行为。
- 发布说明记录本批内容、版本类型与兼容性影响，不再列体量分值或累计加法。
- 构建、自动测试、审查、安装和实机验收分别留证。发布不代表所有平台或实机边界均已通过；仍待验证及已知问题继续明确列出，维护者个人实测进度不作为发布前置。

## 切换边界

- 已公开版本、标签、发布包及历史账目保留原编号，不重新计分或重命名。
- 现行规则自 2026-10-25 确认后已进入实际适用：首个适用批次为本批 Mac ARM64 **11.0.0**；11.0.0 按上方里程碑例外确定，之后的正式版恢复按整批最高变更类型递增一次，并须高于此前已公开正式版本。
- 本批 csproj 版本、插件版本、日志 build、包名、manifest 与更新说明统一使用 11.0.0 / `11.0.0-mac-arm64`；实际 tag、release 与产物回执由发布关口另行记录，未形成回执前不得称为已发布。
- 下方旧规则及其章节引用仅用于解释历史记录，不再约束新发布；如有冲突，以本文件上方现行规则为准。

<details>
<summary>历史规则与发布记录（2026-10-25 前的累计计分制，仅供追溯）</summary>

2026-09-17 · 用户指定的累计修订制；不宣称严格 SemVer

本文件沉淀本项目的版本判定与发布记录标准。它只是版本治理约定，不是游戏功能，也不对应任何玩家操作流程。

## 一、增量标准

修复 / 优化：每个独立完整项 +0.0.1 ~ +0.0.5
- +0.0.1：单点小修正（表现、误导玩家操作的说明纠错或单一条件/边界的修正）。
- +0.0.2 ~ +0.0.3：单模块内部多项协同修正（同类判定、状态机边界、还原与清理路径成套修订）。
- +0.0.4 ~ +0.0.5：跨模块的可靠性/结构修订，或玩家可明显感知的成套交互修正。

新功能：每个独立完整功能 +0.1.0 ~ +0.3.0
- +0.1.0（小）：单一行为扩展或单条件新增；沿用既有开关与流程，不新增独立界面或存档结构。
- +0.2.0（中）：引入新的规则分支，或与既有系统多点多向协作、需要额外边界处理（编队、对象池、主客确认等）；复用现有持久化与界面。
- +0.3.0（大）：独立子系统或跨系统成套功能（新设施/界面/保存结构，影响范围明显扩大），通常伴随新配置项与多条失败路径。

## 二、计分单位与去重

- 计分单位是“对外完整条目”：玩家可理解的完整改动。不按代码行数、提交次数或同一问题的多轮内部返工计数。
- 每次先与最近一次正式 release 核对差异：只计公开包中相对上一版新增、且玩家可获得的条目；已发布内容不重复计分。
- 内部返修、候选构建、未公开的中间轮次不单独计分，归入其所属条目一次性计分。
- 一个条目含多个子项时（如“某功能整组修订”），按该对外条目一次性计分。
- 文档/格式变动若没有玩家行为变化，不单独计分，可随下一次发布并入。

## 三、累计方式

- 累计制：合并新功能与修复/优化时，功能增量累计到 minor 位、修复/优化增量累计到 patch 位，两位分别累加。
- 不自动清 patch：minor 递增不会把 patch 归零。
- 三段均为整数位，不是十进制小数：minor 与 patch 是独立计数位，比较版本时按段比较；patch 计满 9 后继续按 10、11… 累计，不向 minor 进位（例如补丁位到 10 时记 9.4.10 形式，不记 9.5.0）。
- major 位（2026-09-30 起为 10，此前为 9）：重大版本跃迁或不兼容升级须先明确说明，并由用户决定；不能每次发布自行加 major。本次 10.0.0 基座为用户明确指定（金币哥布林重大版本）。

## 四、每次 release 的记录与一致性

- 每次 release 记录：对外条目、类型（新功能 / 修复 / 优化）、体量、增量、合计。
- 版本号相关命名保持完全一致：csproj 版本号、插件版本、日志 build、Git 标签、完整包名、manifest 与更新说明文件名，全部使用同一版本号。
- 玩家文档（用户指南、更新与修复记录、能力与路线图、功能总览 功能总览.txt（自足的群发完整说明；数值须与三份权威文档逐版核对）、版本更新说明）同步更新为当前版本行为；历史版本段落保留，不整体重写成最新版本。

## 五、本次计算（自最近公开 9.0.0 起）

| # | 对外条目 | 类型 | 体量 | 增量 |
|---|----------|------|------|------|
| 1 | 长按连续购买扩展到弹药（投石车火药桶、希腊火塔弹药） | 新功能 | 小 | +0.1.0 |
| 2 | 举旗额外火枪后排（最多 4 名已有合格火枪手） | 新功能 | 中 | +0.2.0 |
| 3 | 白天猎普通鹿 | 新功能 | 小 | +0.1.0 |
| 4 | 伤害可靠性与计算复用 | 修复/优化 | 中 | +0.0.3 |
| 5 | 自动补货改为只白天（边界修订） | 修复/优化 | 小 | +0.0.1 |
| 6 | 火枪表现与商店交互整组修订（独立侧枪架、外观 0.9、五帧红色枪口焰 3 个子项，按整组一次性计分） | 修复/优化 | 小 | +0.0.1 |
| 合计 | | | | 9.0.0 + 0.4.0 + 0.0.5 = 9.4.5 |

发布物命名（本次）：版本号 9.4.5、日志 build 9.4.5、Git 标签 v9.4.5、完整包 KingdomEnhancedMod_v9.4.5_IL2CPP.zip、版本说明 MOD_V9.4.5版本更新说明.txt。

## 六、发布完成与实机验收分开记录

- 版本号递增只表示该批对外条目完成发布（内容、包与命名一致），不代表已实机验收。
- 每个版本在版本说明/用户指南中列明仍待实机验证项与已知未解决项；禁止用版本号掩盖待验内容。
- 代码回归、接口构建、资源与审查结论，与游戏内实测分别记录，不能互相替代。

## 七、已发布：v9.5.12（2026-09-20，原"下次发布累计"账目随发布定稿转正）

| # | 对外条目 | 类型 | 体量 | 增量 |
|---|----------|------|------|------|
| 1 | 英雄弓箭手箭矢无视城墙碰撞（穿墙攻击墙外目标） | 新功能 | 小 | +0.1.0 |
| 2 | 英雄金箭显示缩小至 65% | 修复/优化 | 小 | +0.0.1 |
| 3 | 火铳铺认领窗口购买锁修复（平民拾取前可继续买枪） | 修复/优化 | 小 | +0.0.1 |
| 4 | 举旗编队火枪手行紧接弓箭手（消除超宽间隙） | 修复/优化 | 小 | +0.0.1 |
| 5 | 骑士/火枪手身份恢复可靠性修复（一次写失败不再永久失效） | 修复/优化 | 跨模块 | +0.0.4 |
| 累计 | | | | 9.4.5 + 0.1.0 + 0.0.7 = 9.5.12（下次发布时按届时全部条目复核） |

注：本账在本地候选 build=9.4.5-hero-arrow-pierce-20260918 阶段登记；发布前须重核差异、去重并按完整条目定稿。实机验收未完成不因发布置done。

## 八、已发布：v9.5.13（2026-09-21，双维护者协作修复批次）

| # | 对外条目 | 类型 | 体量 | 增量 |
|---|----------|------|------|------|
| 1 | Mac correctness 修复组（旧骑士身份恢复后再保存丢失重绑、存储 IO 重试与主/备保护、英雄箭矢碰撞归还补全、商店计时恢复——4 个子项按整组一次性计分） | 修复 | 跨模块 | 整组 +0.0.1 |
| 2 | 钱袋按相机视口校正越界（Mac） | 修复 | 小 | 随批不另计 |
| 3 | 弩手守家高抛修复（弩矢穿墙+强制低弹道+出膛点回调，Windows） | 修复 | 中 | 随批不另计 |
| 合计 | | | | 9.5.12 + 0.0.1 = 9.5.13 |

注：本批无新功能，均为修复/优化。账目说明：按第一节逐条规则值，条目 1（跨模块修复组）应计 +0.0.4~0.0.5、条目 2 计 +0.0.1、条目 3（体量"中"）计 +0.0.2~0.0.3，逐条合计约 +0.0.7~0.0.9；因版本号 9.5.13 已随发布定稿不可变更，本账按整批最小档 +0.0.1 计并特此留痕（"一条目含多个子项按整组一次性计分"先例见第五节 9.4.5 批次第 6 条；"以批为最小计分单位"无既有条款支撑，属本批例外，不得作为后续批次的默认惯例，是否补立"修复批次打包计分"条款待用户裁定）。条目来源：Mac 侧 PR #7（correctness）与 PR #8（钱袋），2026-09-21 经 Windows 独立复审（APPROVE WITH NOTES，7 条建议留档）后合并；弩手修复为 Windows 侧实现。实机验收未完成不因发布置done。

## 九、发布节奏与个人实测

- 发布不因维护者个人实测阻塞：批次满足发布条件（构建通过、回归与命名/文档一致）即按计划发布，维护者本人的实机游玩进度不作为发布前置条件。
- 每版的“待实机”项按第六节记录，并在后续版本、玩家反馈或补测中更新；补测完成前禁止把待验项写成已验证。

## 十、已发布：v9.14.23（2026-09-23 上午，自公开 9.5.13 起的功能批次）

版本链：tag 于 release/v9.5.13 线性推进；v9.5.13 → v9.14.23 为 minor 位 +9、patch 位 +10（即 9.5.13 + 0.9.10 = 9.14.23，两位按第三节独立累加、不自动清 patch）。

账目说明：本批逐条账目原件已丢失；下表按对外条目清单重建，只登记条目与类型，不逐条拆算增量（不逐条凑数）。

| # | 对外条目 | 类型 |
|---|----------|------|
| 1 | 骑士风格分配面板（F5 新增“骑士”分区；引入新界面与身份附加档 schema v4） | 新功能 |
| 2 | 宠物与隐士防抓（便捷页子开关，默认关；含 Stolen 状态找回） | 新功能 |
| 3 | 狗跨岛召回（不依赖防抓开关） | 新功能 |
| 4 | 火枪手出征编队攻击怪物传送门（目标过滤四处判定与运行时重选器修正，fail-closed 回落） | 修复 |
| 5 | 弩手举旗误转化修复 | 修复 |
| 6 | 武士返队永不站桩（删硬锁，阶梯降级步行回防） | 修复 |
| 7 | 税收官瞬移悬空修复（接近瞬移 Y 取助手自身高度） | 修复 |

注：本批另有 Mac 侧 ARM64 预览包随 v9.14.24 对齐（PR #30，Mac 侧维护者发布），不改变上表条目。实机验收未完成不因发布置 done；发布不因维护者个人实测阻塞（见第九节）。

## 十一、已发布：v9.14.24（2026-09-23 中午，发布账目更正版）

| # | 对外条目 | 类型 |
|---|----------|------|
| 1 | 火枪手新长火铳外观正式入包（67 帧动作表、7×3 短尾焰弹丸、五帧枪口焰，商店/侧枪架/掉落道具贴图同步；纯外观） | 新功能（外观） |

账目说明：版本号仅推进 patch 位 +1（9.14.23 → 9.14.24）；本版为账目更正版，只补齐 9.14.23 发布说明列出、但未随 PR 合并入包的美术，玩法代码与 v9.14.23 相同；因逐条账目原件已丢失，本条增量档位不逐条拆算（按条目清单重建）。实机验收未完成不因发布置 done；发布不因维护者个人实测阻塞（见第九节）。

## 十二、本次计算：v9.23.39（2026-09-26，自公开 9.14.24 起、对应 PR #32–#69 批次）

账目说明：按第二节以对外条目去重——同功能多轮内部返修（如燕返原子化→编舞式→实机修复共 11 个 PR）归入所属条目一次性计分；诊断器、文档、补审闭环等无玩家行为变化的轮次不计分。

| # | 对外条目 | 类型 | 体量 | 增量 |
|---|----------|------|------|------|
| 1 | F5 面板自动暂停+点击穿透（#31/#32/#33） | 新功能 | 中 | +0.2.0 |
| 2 | 长按连买扩展（铁剑锻造+面包店整架，#34/#39） | 新功能 | 小 | +0.1.0 |
| 3 | HUD 兵种拆行与计数对账（弩手/随从/侍从行+名称，#35/#44/#52/#53） | 新功能 | 小 | +0.1.0 |
| 4 | 骑士小队全岛招募自由弓手（10→120，#45） | 新功能 | 小 | +0.1.0 |
| 5 | 武士夜间贴墙列队（#47/#48） | 新功能 | 中 | +0.2.0 |
| 6 | 武士燕返冲刺+白色八姿态残影（#38–#42/#46/#57–#63/#65/#66/#68/#69 归一） | 新功能 | 中 | +0.2.0 |
| 7 | 商店扣款不出货/漏币修复（#49/#50） | 修复 | 跨模块 | +0.0.4 |
| 8 | 夜间射手站位治理（射击带+安全走廊+弩手弹道退役，#54/#55/#64/#65） | 修复 | 跨模块 | +0.0.4 |
| 9 | 弩手/死地随从走路抽搐根治（#58/#60） | 修复 | 中 | +0.0.3 |
| 10 | 火铳铺/英雄驿站全领地选址（#69） | 修复 | 中 | +0.0.3 |
| 11 | 自动补货恢复全天运行（#43，用户裁定） | 优化 | 小 | +0.0.1 |
| 合计 | | | | 9.14.24 + 0.9.0 + 0.0.15 = **9.23.39** |

发布物命名：版本号 9.23.39、日志 build=9.23.39、Git 标签 v9.23.39、完整包 KingdomEnhancedMod_v9.23.39_IL2CPP.zip、版本说明 MOD_V9.23.39版本更新说明.txt。实机状态：燕返/商店选址/夜间站位/扣款出货等核心项已经维护者单机实机验证基本正常（2026-09-26）；联机、池化复生、高密度压力未专项验收（第六节纪律）。

## 十三、已发布：v10.7.34（2026-09-30，用户指定 10.0.0 重大基座 + 累计条目）

版本链：用户明确以“金币哥布林”作为重大版本并重设 **10.0.0 基座**——不保留旧 9.x 的 minor/patch 位，哥布林不再另计 +0.3.0（基座已含其全部实现与返修：内部崩溃、招募门、造型/缩放、固定出生点等归入本条一次性计分）。其余独立对外条目按第一、二节累计制计分：功能 +0.7.0、修复/优化 +0.0.34，故 **10.0.0 + 0.7.0 + 0.0.34 = 10.7.34**。

功能账（+0.7.0）：

| # | 对外条目 | 类型 | 体量 | 增量 |
|---|----------|------|------|------|
| 0 | 金币哥布林：招募、真实钱袋、取币、骑士补给、敌情撤回、持久化与闲暇 | 新功能 | 重大基座 | 10.0.0（用户指定） |
| 1 | 工匠外墙加固与双人战时维修，F5/日历显示实际倍率 | 新功能 | 大 | +0.3.0 |
| 2 | 八名税收助手与同君主单轮收币，四套新形象及步态 | 新功能 | 中 | +0.2.0 |
| 3 | 普通弩手比例四档 | 新功能 | 小 | +0.1.0 |
| 4 | 英雄与火枪手白天闲暇动作 | 新功能 | 小 | +0.1.0 |
| 合计 | | | | 10.0.0 + 0.7.0 |

修复/优化账（+0.0.34）：

| # | 对外条目 | 类型 | 体量 | 增量 |
|---|----------|------|------|------|
| 1 | 夜间守家阵位修订：负深度钳制与普通弓手队列分配恢复 | 修复 | 跨模块 | +0.0.4 |
| 2 | 火铳铺空架无声锁店恢复 | 修复 | 中 | +0.0.3 |
| 3 | 武士燕返往返运动、命中与收尾修订，并调整冷却/每腿伤害 | 修复 | 跨模块 | +0.0.4 |
| 4 | 英雄驿站历史付款/原生加载清理后的恢复 | 修复 | 中 | +0.0.3 |
| 5 | 税收助手目标失效导致增生的修复 | 修复 | 中 | +0.0.3 |
| 6 | 主银行家收满原生钱包后再回库 | 优化 | 小 | +0.0.1 |
| 7 | 骑士身份正常保存重载、成员校验及失配历史配额恢复 | 修复 | 跨模块 | +0.0.4 |
| 8 | 地图大小改按原生实际布局总长乘倍率 | 修复 | 中 | +0.0.3 |
| 9 | 六类角色站高校准 | 优化 | 小 | +0.0.2 |
| 10 | 英雄双围巾像素栅格显示 | 修复 | 小 | +0.0.2 |
| 11 | 税收助手/哥布林两式传送短线表现 | 优化 | 小 | +0.0.1 |
| 12 | 皇冠掠夺者水平速度降低 25% | 优化 | 小 | +0.0.1 |
| 13 | F5 MOD角色分区与面板扩容 | 优化 | 小 | +0.0.1 |
| 14 | 友好巨魔免受己方投石友伤 | 修复 | 小 | +0.0.2 |
| 合计 | | | | +0.0.34 |

账目说明：按第二节去重——同一子系统多轮内部返修（税收助手新四形象的高度/步态、骑士身份多轮闭环、英雄店多轮恢复等）归入所属对外条目一次性计分；诊断器（死地随从记录器、血月只读日志）、文档与审查闭环等无玩家行为变化的轮次不计分。未验收项（死地随从跳帧、火焰友伤、新岛长度倍率实机、失配历史配额现场验证等）不因发布置 done，按第六节在各版本说明与用户指南中列明。

发布物命名：版本号 10.7.34、日志 build=10.7.34、Git 标签 v10.7.34、完整包 KingdomEnhancedMod_v10.7.34_IL2CPP.zip、版本说明 MOD_V10.7.34版本更新说明.txt。实机状态：英雄驿站购买已由用户确认正常；22 骑士“精确加载→自动保存→正常退出保存→第二次精确加载”链路已在实机日志核对；本版新增与修复的其余现场边界（见 MOD_V10.7.34版本更新说明.txt 与用户指南）仍待实机验收。

## 十四、本次计算：v10.7.35（2026-09-30，身高微调）

版本链：相对公开 v10.7.34 只有一个完整微调项（中世纪风格骑士随从与英雄弓箭手身高再降低 5%，英雄身体与双围巾同步；身高微调，不调整伤害、攻速、移速及战斗行为逻辑，素材与存档结构不变），按第一节修复/优化最小档计 +0.0.1：**10.7.34 + 0.0.1 = 10.7.35**。本版无新功能，10.7.34 的 5 项新功能与 14 项修复/优化不重复计分；此前已修复的外观加载故障不在本版重复计分。

| # | 对外条目 | 类型 | 体量 | 增量 |
|---|----------|------|------|------|
| 1 | 中世纪风格骑士随从与英雄弓箭手身高在 10.7.34 站高校准基础上再降低 5%（英雄身体与双围巾同步；身高微调，不调整伤害、攻速、移速及战斗行为逻辑；素材与存档结构不变） | 优化 | 小 | +0.0.1 |
| 合计 | | | | 10.7.34 + 0.0.1 = 10.7.35 |

账目说明：按第二节去重，本版只登记这一个完整对外条目；守家骑士/弩手缩放跳变已发现战斗转向重置缩放的相关代码缺口，实机因果仍待确认，本版尚未修复，不计入；指定天数跳转仅讨论、未实现，不计入。未验收项（10.7.34 各边界与本次身高观感）不因发布置 done，按第六节在版本说明与用户指南中列明。

发布物命名：版本号 10.7.35、日志 build=10.7.35、Git 标签 v10.7.35、完整包 KingdomEnhancedMod_v10.7.35_IL2CPP.zip、版本说明 MOD_V10.7.35版本更新说明.txt。实机状态：本版为身高微调，实机观感待游戏内确认；10.7.34 的已确认项与全部待验边界保持，不因本版发布改变（第六、九节纪律）。

## 十五、本次计算：v10.8.35（2026-09-30，普通远距夜袭排期补偿）

相对最新公开 v10.7.35，仅新增一项独立行为：普通远距夜袭按原生预计行程增加有界出发余量。沿用 MOD 总开关与原生排期流程，不新增界面、配置项或存档结构，按第一节“小型新功能”计 +0.1.0；patch 位保留 35，故 **10.7.35 + 0.1.0 = 10.8.35**。v10.7.35 的身高微调已经公开，不重复计分。

| # | 对外条目 | 类型 | 体量 | 增量 |
|---|----------|------|------|------|
| 1 | 普通远距夜袭有界提前：原生行程 T≤1 游戏小时不变，T>1 渐增，最多额外提前 2 游戏小时；不早于当日黄昏/当前时刻，原生早出、过期和次日白天计划保持 | 新功能 | 小 | +0.1.0 |
| 合计 | | | | 10.7.35 + 0.1.0 = **10.8.35** |

仅调整后续新排定的 Regular 波次的预计出发时刻，原生仍建立同一波与同一门；已排旧事件不重写。它是平衡补偿，不代表全部“出怪晚”成因已解决。无存档结构变更；单机/主机行为已通过模拟回归、实际 2.4 编译和独立审查，真实首次出生/到墙、联机边界待实机观察，不因发布置 done。发布物：`v10.8.35`、`KingdomEnhancedMod_v10.8.35_IL2CPP.zip`、`MOD_V10.8.35版本更新说明.txt`，日志 `build=10.8.35`，仅 Windows IL2CPP。


</details>

## 本批正式版：11.0.0（Mac ARM64，用户指定里程碑）

“十币进入天朝宫廷、400u场景、原生保存重进与免费回程”已作为 11.0.0 的内容条目纳入本批 Mac ARM64 范围；FileProps 原生 ABI、收费准入跨日证据、冷读几何时序及两端素材位置等内部返修归入这一条，不再单独计分。原先 **+0.3.0** 的待发布计分已取消。

11.0.0 按上方里程碑例外确定，不再由“兼容功能 MINOR +1”推定，也不把其他未安装候选叠加进来。实机范围以 #101 与 11.0.0 发布回执为准；不据此宣称 Windows 2.4.3、Android 或联机已验，不把本地构建或安装写成已发布。
