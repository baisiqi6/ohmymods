# CompileInventory（B0 诊断工程）

对 Android 线全量共享源码做“API 面”静态编译盘点：用真实 Android interop + loader 引用，把
**尚存的桌面/BepInEx 平台边界引用**与**尚未移植的 ModConfig 成员**逐条列出来。诊断专用：
不被 `android/OhMyMods.AndroidProbe.csproj` 引用、不打包、不加载、不运行。

## 构建

```sh
dotnet build android/compat/CompileInventory.csproj -c Debug \
  -p:GameInteropDir=<interop 目录> \
  -p:LoaderRuntimeDir=<loader net6 目录> \
  -p:SupportModuleDir=<SupportModules 目录>
```

重新盘点时把 `-p:BaseIntermediateOutputPath` / `-p:MSBuildProjectExtensionsPath` / `-p:OutputPath`
指向私有目录，避免写产品树下的 obj/bin。

- 源：`../../il2cpp/**/*.cs`（显式排除 9 个平台替代原件；Android 由 `android/` 对应文件顶替，
  映射权威：`D/full-android-compat-inventory/feature-groups.json` `replacedOriginals`）
  + `../*.cs`（Android 顶层适配文件；`tests/`、`compat/`、`obj/`、`bin/` 等子目录不匹配）
  + `DiagnosticGlobalAliases.cs`（诊断专用 Rewired alias，不进 main）+ 构建时生成的
  `MyPluginInfo.g.cs`（`GenerateMyPluginInfo` 用 XmlPeek 读真实工程属性 AssemblyName/Version →
  WriteLinesToFile 到本项目独立 obj（`$(IntermediateOutputPath)`）；单一来源、随真实属性变化，
  不在仓库里手抄常量）。
- 引用：GameInteropDir 全部真实 Android interop + loader 6 个 + support 1 个；三参数必填、
  无默认路径。可选 `-p:DesktopMetadataDir=<BepInEx/core>` 仅诊断对照（编译期引入
  BepInEx.Core + BepInEx.Unity.IL2CPP 两个 DLL 解析平台边界名；非 Android 运行时组件）。
- 资源：直接 `<Import Project="$(Il2CppRoot)/EmbeddedAssets.props" />`，与真实工程、Mac wrapper
  同用 `il2cpp/EmbeddedAssets.props`；Include 与 LogicalName 以该 props 为唯一权威（路径按 props
  自身 `MSBuildThisFileDirectory` 解析），不再 XmlPeek 原 csproj 直接声明、不再派生命名、不维护
  第二份资源清单。资源只嵌入本诊断程序集，**不进 Android runtime**：不打包、不加载、不参与产品
  构建（compilation-only）。

## 当前实测结果（Issue #192，2026-10-08）

- 全量260CompileItems：231共享源、27Android顶层、1诊断alias、1生成槽；37公共资源保持。数量随本次实际评估而来，非runtime完成率。
- default 2E0W：仅扩展岛 Hook / INativeDetour声明缺口；3处Configuration / ConfigEntry声明错误已由真实平台类型别名消除。仍停在声明阶段，后续方法体/原生ABI未由此证明。
- optin 115E1W：95个ModConfig引用（42成员）＋1个PopulationCounts.CrossbowmanRole＋19个仅诊断PC集合扩展与现有AndroidCoroutine混合歧义。与#188之前相比3个完整图片接口缺口已经实现；本批未伪造其余配置/角色常量或删除失败源码。
- 当前Android产品51输入、20真实entry、35hook；公共数据根直接转发loader UserData，PC类型与getter目标保持。实际Android/PC编译0W0E，PC全语义/资源MATCH。尚未启用相关持久化feature，无设备安装/玩法验收。
- 既有Hermes host 25/1与同base原版相同；共享读句柄fixture未产生预期拒写，原版/候选host全语义MATCH。不跳过测试或宣称权限验证通过。
- raw及完整边界见 Git 历史归档基线 `2093acc4` 的 `docs/project-harness/tasks/issue-192/implementation.md` 与本机 `.local/tasks/android-port-resume-20261008/common-seams/`。剩余8–10组/80–210工程小时仍为条件估算，主要功能配置与高风险依赖尚未减少。

## 历史实测结果（Issue #186，2026-10-08，当时口径）

- **default（无 DesktopMetadataDir）**：5 个唯一错误、0 warning：CS0234×3、CS0246×2。
  `CoinCourierRuntime.cs` 与 `AutoRestockCounts.cs` 的 Configuration / ConfigEntry，及
  `PatchExtensionIsland_Progression.cs` 的 Hook / INativeDetour；停在声明阶段，不能据此认为
  后续方法体或原生接口全部兼容。
- **optin（DesktopMetadataDir，仅编译对照）**：118 个唯一错误、1 warning。
  CS0117×99 = 95 个 ModConfig 引用（42 个成员）＋3 个 `ImGuiCompat.DrawTexture` 引用＋
  1 个 `PopulationCounts.CrossbowmanRole`；CS0121×19 是两个元数据引用集的
  `WrapToIl2Cpp` 混合扩展歧义。唯一 warning 为 CS0649 `PrepareWindowObserver` 未赋值。
  该模式额外引入两个 BepInEx DLL，严格不进 Android 产品；118 不是118个原生API缺口。
- 三个图片引用位于 `CalendarHud`（2）和 `KnightStylePanel`（1），因 Android 条件分支未提供
  该接口；现有 Android 纯色 native 绘制已提供，完整图片/裁剪须在公共 UI 兼容批单独适配验证。
  弩手分类缺口属于 PopulationCounts 平台替代与后续弩手批的依赖，不补空常量凑绿。
- 原 B0 的 Logger.LogDebug 与 Coatsink/Harmony 名称适配保留。本批不顺手修新的平台或配置缺口。
- 修复前（Issue #162 资源迁移后）本工程在 PrepareForBuild 中止：
  `CompileInventory: no EmbeddedResource items found ...`（0 warning / 1 error）。
  改为公共 Import 后该错误不再产生；上述两模式实际进入源码编译阶段。
- 完整 raw 日志、输入/引用 pins、错误去重分类、MSBuild 求值与37项资源证明见本机私有任务
  `.local/tasks/android-port-resume-20261008/compat-refresh/`；公共记录见
  Git 历史归档基线 `2093acc4` 的 `docs/project-harness/tasks/issue-186/implementation.md`。
- ModConfig 成员缺口按后续 feature 批接入，不为凑绿 stub/删文件；本工程只证明静态 API 面，
  不证明运行时行为，也不代表可玩包。

## 历史批次数字（Issue #186 实际评估 pin）

- 资源：37 项 `EmbeddedResource`，逐项 path / LogicalName / SHA256 与真实 PC 工程实际评估集相同
  （本批 `validation-summary.json` 和 `canonical-resource-proof.json`；原 PC 工程 direct EmbeddedResource=0，资源全部来自
  Import 的 `EmbeddedAssets.props`）。
- 源集：PC 237 源 − 9 具名平台替代 = 共享 228；Android 顶层 26；诊断 alias 1；生成 1；
  合计 256 个项目源码项（不含 SDK 自动 AssemblyInfo；预求值255个现有文件＋1个待生成）。
  XML `Compile Include/Exclude` 不变，255个非生成项实际路径相同；MyPluginInfo生成槽位保持，
  其绝对路径随私有obj目录变化。两模式都实际生成该文件，三常量与原属性一致。
- PC 配置57 Bind；当前 Android Main47源码=26平台＋21共享源、20真实entry、35注册目标均未改。
  完整盘点扣除9具名平台原件，其余228共享源全部保留，不以stub或删失败源码造绿。
- 数字是编译表面，不是完整 runtime 依赖或完成率；phone / MP / 长期运行验收单列（未验证）。

## 上一轮剩余规划（Issue #186，当时口径）

按已完成的人口批与当前237源全范围，规划剩余8–10组、约80–210工程小时，含实现、兼容、
必要审查和模拟器验证；范围假设与各组账目见本任务implementation。公共图片/HUD→角色与宠物→
弓弩墙塔→跨世界单位/神器→坐骑身份→英雄/盾卫/火枪资产→银行送币与补货→联调整理。
这是宽区间规划；当前42配置成员、7份新PC源码与图片接口缺口用于分组，不直接换算完成率。
未经验证的池/身份/存档责任与原生API可改变估算；手机/联机/长期验收日历另列。

## 历史测量（当时口径，均非当前值）

- B0 / Issue #142：冻结 230 源 / 54 Bind / 33 声明资源；default 声明层 6 错；optin 107 =
  CS0117×92（91 调用点 / 44 名字 + 1 个 CrossbowmanRole）+ CS0121×15。
- Issue #144：合并后曾记录 232/234 源 / 57 Bind / 34 声明资源（来源
  `D/common-ui-inventory-delta-summary.md`）、Android 顶层 24→26（新增 `MobileModPanel.cs` /
  `PanelGesture.cs`）；optin 曾记录 124 = CS0117×105（104 调用点 / 47 名字 + 1）+ CS0121×19
  （新增 13 个 setting 调用点与 4 个 mixed 调用，均为既有 root cluster，不构成 native API 新结论）。
  该批与 #146 均未重跑本 diagnostic（Main 真编译 0W0E 另由 android 测试矩阵覆盖）。
- Issue #146：`PatchWorld_OptionalVegetation.cs` 移除 `BepInEx.Configuration`（三处
  `ConfigEntry<bool>` 改 `var`）并已由 Android Main 链接编译。
- Issue #162：资源清单迁入共享 `EmbeddedAssets.props`（官方与 Mac wrapper 同 Import）；ShopV2
  批新增 3 项后资源为 37；此后本工程 XmlPeek 直读原 csproj 声明的方式失效。
- 余量估算 8–12 批 / 80–200 工程小时（含配置接线 24–60h）与 65–180h / 6–10 组均为旧宽口径规划，
  仅作历史参考；本批新估算由 Root 实测后更新，不以编译错误数代替百分比或 runtime 完成度。

## Issue #194 后续角色组快照

在192公共差异保持的基础上，产品直接复用PetGuard/Hermit保护源，ANDROID隔离未完成的召回路径；增加真实PetGuardEnabled而不造其余missing配置。当前全量default仍2E0W（Hook/INativeDetour），optin111E1W=91个ModConfig使用点/41成员+19混合extension+1CrossbowmanRole。旧192的115E/95点/42成员为历史快照，不代表当前数目；全量仍不编译成功，optin额外Bep引用仅诊断。产品54源码/21真实设置/37显式目标已实际编译0W0E；手机、联机与后续召回事务不由编译结果代验。工作量维持8–10风险组、80–210工程小时条件区间。

## Issue #196 — 两项战斗参数兼容（0.0.26，代码交付与玩法验收待续）

皇冠窃贼降速与骑士小队补员距离直接复用两PC源，各仅ANDROID真实默认OFF门，公共世界页PC金色中文控件/小浮球接入。Crown只Awake×0.75、Y冲量保持，不OnEnable累乘/补旧对象；Knight原>=120谓词保留（NaN/-Infinity→120，+Infinity保持），仍原生筛选/招募。56产品源+1SDKgenerated单列、23设置39显式目标；SDK10 Mainced6e2fd/231424B0W0E，PC1311types/6906methods/37resourcesMATCH未部署，生产源host27/0，adapters842/0与--oldcfg682/0、67强pins。私有包已安装至emulator-5582，实际39唯一目标注册、小浮球与世界页两中文行及滚动已观察，Main精确ced6e2fd。3个有界观察共210.515秒、5次输入，无产品ERROR，原20键配置和所选native保存文件逐字保持；开关ON/OFF未完成，原生数值/后写者/对象池/实际远距效果、phoneMP仍待验。玩家请求暂停时进程已停止；本批尚无commit/PR/合并，Issue196保留OPEN，不宣称代码交付完成。后续召回保存责任未启用。详情见 Git 历史归档基线 `2093acc4` 的 `docs/project-harness/tasks/issue-196`。

2026-10-11恢复记录：用户已恢复原LemonLoader/MelonLoader架构移植。Issue196成果已提交并建立Draft PR #209，合入当前release基线后PC两侧0W0E、1319类型/6936方法/37资源严格零语义差异；此前“暂停/未提交”仅为当日历史状态。新菜单ON/OFF观察与代码交付尚在进行，天然参数效果、池/远距招募、手机/联机仍待验，详见Issue196实现与验证记录。

当前菜单证据：皇冠ON/OFF即时真实CFG读回已取得，但所在窗口随后混入人类手动滑动，整窗不判通过；独立Knight-only 6输入93.057秒、ON/OFF与PNG/CFG读回通过，零PID停止。最终原20配置值保持，23存储键中PetGuard/Crown/Knight均false，Main与所选native保存hash保持。没有据跨页现象改产品、没有部署临时诊断或添加补偿；天然参数/招募/池/phoneMP待验。PR209代码合并仍待最终审查，暂不宣称交付完成。
