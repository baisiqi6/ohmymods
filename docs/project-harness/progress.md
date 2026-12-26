# ohmymods 项目进展

Git 历史归档基线为 `2093acc4`。完整进展可用 `git show 2093acc4:docs/project-harness/progress.md` 查阅。本页汇总里程碑，任务范围、进度与验收以 GitHub Issues / PRs 为准。

## 里程碑

| 阶段 | 已落地的里程碑 |
|---|---|
| Mono 2.1.0 | 完成 GOG 2.1.0 / UMM、Harmony 1.2 迁移。根目录自用线冻结。 |
| IL2CPP 2.4.0 | 发布主线迁至 .NET 8 / BepInEx 6 / Il2CppInterop / HarmonyX。Mac ARM64 正式包里程碑为 `v11.0.0`。 |
| 跨世界坐骑与双岛 | 希腊双扩展坐骑岛 Land 11 / 13 承载跨世界坐骑，接入岛屿海图、原生宝石箱与隐士。#543 经 PR #546 合入，Android 对应增量见 PR #548。 |
| 盾卫、火枪、英雄 | 宝石盾卫接入耐久与格挡，盾模和额外席位按岛解锁。火枪手接入职业和枪架库存。英雄驿站购买身份与当局战斗资格分离，通过附加档精确恢复。 |
| 宫廷、银行助手 | Mac 400u 宫廷与分层布局经 #101 合入。银行以单一主账本入账，助手负责收币与自动补货表现。Android 共享银行、助手和补货代码见 #262 / PR #263。 |
| Windows 2.4.8 → 2.5.1 | #339 完成 Unity 6000.3.8f1 / Metadata v39 底座及埃及世界适配。Windows 2.5.1 沿用 `GameInteropVersion=2.5.0` 编译线，独立埃及/希腊双副本分别使用自己的存档与配置。 |
| Android 2.4.5 | #459 / PR #460 完成底座和启动 profile 适配。跨世界坐骑、扩展岛与海图随后经 PR #487 移植。具体功能的构建、装机和设备实测分别留证。 |
| Windows `v11.6.0` | `2e1dd709`，Windows 2.5.1 正式批次。Wave P1–P3 后期帧率优化与性能开关见 PR #497，平台版本与发布边界见 [版本账目](../../VERSIONING.md)。 |
| Wave C1–C3（#525） | C1 减少非宫廷时钟分配、空闲回调和网络锁（#527）。C2 削减逐帧互操作锁及反射分配（#526）。C3 优化骑士、弓手、武士、鹿和助手的热路径与协调器（#529 / #530）。 |
| `2093acc4` 前的近期修复 | #552 / #553 削减保存时 DOM/GZip 分配并限制英雄表现诊断。#554 / #562 修复狂战士隐士落地、坐骑岛小屋重叠及海图延迟图标。#555 / #559 修复希腊龙蛋池劫持沼泽蜥蜴蛋和 Land 13 恢复。 |
| Windows `v11.7.0` | `d04c1467`（PR #576 / Issue [#575](https://github.com/baisiqi6/ohmymods/issues/575)），Windows 2.5.1 x64 正式批次：合入埃及风第 3 坐骑岛 Land 14（#556）、7 条 32 PPU 像素特效（#558）、按条件森林宝石补给箱（#560）、自动补货支付槽填币动效（#561）、Wave D1 削峰（#564）、跨世界狂战士隐士/塔（#533）、盾卫商店 V2 5 隔间按岛解锁（#516/#520）、钱袋无底洞与像素计数（#534/#537）、工匠/持矛平民 1.5× 移速（#528）及黄昏存盘/墙内扫描修复（#547/#569）。 |
| Mac 2.4.7 Mono（#574 / `v11.8.0` → `v11.8.1`） | 经 PR #577–#581 落地薄 Mono 兼容层（`mono/`）+ `PublicizerPatcher`/`RefPublicizer` + C# 14 `.Pointer`/`.m_CachedPtr` 扩展属性 + `IslandSaveData` 延迟挂钩，随 PR #583（`29237d10`）发布 `v11.8.0` 独立纯 Mod 正式包；PR #585（`899b7be3` / Fixes #584）热修 Unity 6 Mono `Utf8JsonWriter` 5 个冲突 BCL shim 导致的存档崩溃与跨平台冷重载宝石箱存盘拦死，随 PR #587（`713b40e1` / Issue [#586](https://github.com/baisiqi6/ohmymods/issues/586)）发布 `v11.8.1`。 |
| 双端 `v11.9.0` → `v11.9.1`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono） | `v11.9.0` 已随 PR #633（`8357cdeb` / Issue [#632](https://github.com/baisiqi6/ohmymods/issues/632)）发布双端正式纯 Mod 包；PR #636（`6ad8f5fe` / Fixes #634）将 `Patch_HeavyShieldRebound` 协程状态机绑定改为运行时动态解析并缓存以兼容 Steam Windows 2.5.3（BuildID `27314101`），随 PR #638（`eeeb11d7` / Issue [#637](https://github.com/baisiqi6/ohmymods/issues/637)）发布 `v11.9.1` PATCH 兼容补丁（附 `v11.9.0` 玩法图鉴 HTML/PDF）。 |
| 三端 `v11.10.0`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono + Android 2.4.5 纯 Mod） | 已随 PR #663（`54f5ca17` / Issue [#662](https://github.com/baisiqi6/ohmymods/issues/662)）发布三端正式纯 Mod 包（并同步本机私测 `android-245-beta.11`）：整合埃及移植希腊小船与举旗 5 档扩编/3 组平衡坐骑光环（#642）、狂战士/骑士隐士塔自动补货（#650，按世界配置扩至 81 项 / 13 类 17 通道）、骑士面板全岛/左/右分翼作用域（#644）、4 金币外墙出征旗长按连买（#646）、40 PPU 木牛流马与方案 B 完整农业循环（#649）及 Android 流马裁剪 API 修复（#639）、大地图秒开与 4.64M-px 解码瘦身（#651）、埃及 3 坐骑岛暖沙全彩原画+凹弧布局（#652）、本岛舆图布局精修（#641）、桑基鱼塘 Style A 重绘+木牌 v2 去白边（#660）及冬天/未满田禁刷鱼塘木牌修复（#657）。 |
| 双端 `v11.11.0`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono） | 已随 PR #669（`032cf673` / Issue [#668](https://github.com/baisiqi6/ohmymods/issues/668)）发布双端正式纯 Mod 包：新档箭塔基底密度默认 `1×`（#664）、诸葛亮「七星石台·重檐观星阁」双槽商店与 `FarmSpecialistCitizen` 共用真市民底座（#658）、桑基鱼塘木牛前置与饲养员/马夫真市民化及 4 币复购（#659）。 |
| 全端 `v11.12.0`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono + Android 2.5.3 / 2.4.5 纯 Mod） | 已随 PR #718（`0cf5dba1`）发布全端正式纯 Mod 包（并同步本机私测 `android-253-beta.4` 与 `android-245-beta.14` 及《MOD V11.12.0 玩法图鉴》HTML/PDF）：整合跨世界神器神龛与 5 槽多神器悬浮队列轮盘（#691/#697/#700/#702）、双端特色怪物挑战「怪物血量两倍」与「普通贪婪狂化膨胀」（#707 PR #709/#711/#715）、同版 Mod 联机核心（#706 阶段一+二 PR #708/#710/#712/#713/#716：共享联机总线/主机配置纯内存同步/客机只读保护/跨世界神器与悬浮队列及已有坐骑联机）、Android 2.5.3 完整适配（#635 PR #699）与顶部双行日历 HUD（#703）及实验性局域网 IP 直连 UDP 37200（#714 PR #717）、观星台方案 C 与 32 PPU 木牛流马重绘（#704 PR #705）及赫尔墨斯灵魂补齐/渲染深度/自动补货等大批修复。 |
| 全端 `v11.13.0`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono + Android 2.5.3 / 2.4.5 纯 Mod） | 已随 PR #723（`17ea9481`）发布全端正式纯 Mod 包（并同步本机私测 `android-253-beta.5` 与 `android-245-beta.15` 及《MOD V11.13.0 玩法图鉴》HTML/PDF）：完成 `#706` 梯队 1+2 联机全员收官，合入英雄弓箭手联机与分屏镜像商店（`#706` S5 / PR #719，通道 4）、火枪手双端联机与分屏 4 槽隔离/纯视觉弹道/主机自动补货与举旗扩排（`#706` S6 / PR #720，通道 5）、宝石重盾卫双端联机与双币托管/视觉镜像/P2 战旗平权（`#706` S7 / PR #721，通道 6）。 |
| 全端 `v11.14.0`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono + Android 2.5.3 / 2.4.5 纯 Mod） | 已随 PR #730（`caab5260`）发布全端正式纯 Mod 包（并同步本机私测 `android-253-beta.6` 与 `android-245-beta.16` 及《MOD V11.14.0 玩法图鉴》HTML/PDF）：在单一共享总线 `CoopRpcTransport`（`Channel 1..13`、零新增 `[HarmonyPatch]`）上完成 `#722` 梯队 3 全部 6 片联机收官（城墙维修工 PR #724、金币邮差 PR #725、诸葛亮核心与借东风 PR #726、诸葛工坊/木牛流马与通用 `FarmSpecialistCitizen` PR #727、农牧渔饲养场与桑基鱼塘 PR #728、跨世界扩展岛与坐骑岛宝石箱奖励 PR #729）。 |
| 全端 `v11.15.0`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono + Android 2.5.3 / 2.4.5 纯 Mod） | 已随 PR #737（`bd6a5fdf`）发布全端正式纯 Mod 包（并同步本机私测 `android-253-beta.7` 与 `android-245-beta.17` 及《MOD V11.15.0 玩法图鉴》HTML/PDF）：修复埃及/希腊扩展坐骑岛详情分页器无 `Text` 失效导致左右未登岛空白（#731 PR #732）；新增埃及大骑士完整军团编队「一大二小六弓箭 + 两阿努比斯护卫」（#733 PR #735，`Channel 14`）；新增幕府武士骑士专属「鸟弹散弹火枪手」随从与现役火枪手 `Run 20..27` 优化（#734 PR #736，复用 `Channel 5`，内置资源扩至桌面 338 / 安卓 92）。 |
| 全端 `v11.15.1`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono + Android 2.5.3 / 2.4.5 纯 Mod · PATCH 热修） | 已随 PR #741（`fd0d273d`）发布全端 PATCH 正式纯 Mod 包（并同步本机私测 `android-253-beta.8` 与 `android-245-beta.18`，其中 Android 2.4.5 于本版正式封版停更）：修复埃及标枪兵裂变四联根因（#739 PR #740：`Arrow.HitObject` 同物理步多碰撞补置 `_hasHit` 防一枪复制、平民/武装平民拾枪隔离战斗落地标枪与空手标枪兵保护、`JavelinThrower.SetDroppableTarget`/`OnDisable` 修复 `null` 忽略与盲清他人 `friendlyClaimer`、`ZhugeLiumaRuntime.ToolAvailable` 禁搬前线标枪）。 |
| 三端 `v11.16.0`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono + Android 2.5.3 纯 Mod） | 已随 PR #749（`6a06d25e`）发布三端正式纯 Mod 包（并同步本机私测 `android-253-beta.9`、Windows 镜像与双副本热更）：执行新版三端最新发版矩阵（PR #742，Android 2.4.5 封版于 `v11.15.1 / beta.18`）；合入真·巨大化体系、巨化圣殿与首批 3 兵种精英增强（#743 PR #744，`Channel 15`）、桑基鱼塘双款农舍重制（#745 PR #747）、精英怪巨臂抛掷怪（#746 PR #748，`Channel 16`），内置资源扩至桌面 `346` / 安卓 `100`。 |
| 三端 `v11.17.0`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono + Android 2.5.3 纯 Mod） | 已随 PR #756（`7de97b23`）发布三端正式纯 Mod 包（并同步本机私测 `android-253-beta.10`、Windows 镜像与双副本热更）：合入「全生态统一怪物种类」与 8 类跨生态零预热原生对象池补全（#752 PR #755，埃及爬树虫保持专属）、巨臂抛掷怪 5 连实机修复与重击升至 `10–12` 伤（#751 PR #754，同步修复 `GreedGrowBoss` 叠加材质与层）、1×–5× 宽地图与超长外墙背景墙动态延伸（#750 PR #753）。 |
| 三端 `v11.18.0`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono + Android 2.5.3 纯 Mod） | 已随 PR #765（`1161f902`）发布三端正式纯 Mod 包（并同步本机私测 `android-253-beta.11`、Windows 镜像与双副本热更）：落地「传送门网络 · 三阶段聚落 · 商队商路与原址集市 · 五位外国雇佣兵」四阶段扩展（#757 PR #758、#759 PR #760 `Channel 17`、#762 PR #763 `Channel 19`、#761 PR #764 `Channel 18`），新增 10 张 32 PPU 图集（桌面 `356` / 安卓 `110`），桌面配置 `93+2`、Android `110` / `592` Hook owners，共享联机总线扩至 `Channel 1..19`。 |
| 三端 `v11.19.0`（Windows 2.5.1–2.5.3 + Mac 2.4.7 Mono + Android 2.5.3 纯 Mod） | 已随 PR #768（`95eef171`）发布三端正式纯 Mod 包（并同步《MOD V11.19.0 玩法图鉴》HTML / PDF、本机私有内测 `android-253-beta.12`、Windows 镜像与双副本热更）：合入 PR #767（#766）将三端设置面板全面重构为「营火账簿（Campfire Ledger）」，支持营火酒红 `#4A2B28` ↔ 月夜石青 `#2B2433` 双色一键切换与移动端防误触分区点击。 |
| 全端 `v11.19.1`（Windows 2.5.1–2.5.5 + Mac 2.5.3 Mono + Android 2.5.3 / 2.5.4 纯 Mod · PATCH） | 已随 PR #789（`1305cce7`）发布全端正式纯 Mod 包（并同步私有 `android-253-beta.13`、Windows 归档与 Mac/Windows 隔离副本热部署）：完成 6 项实机修复与美术精修（#769/#771/#773/#775/#777/#774/#786）及三端底座升级至 Win 2.5.5 / Mac 2.5.3 Mono / Android 2.5.4 纯 Mod 双向门控（内置资源 `358 / 112`，Android Hook owners `593`）。 |
| 全端 `v11.19.2`（Windows 2.5.1–2.5.5 + Mac 2.5.3 Mono + Android 2.5.3 / 2.5.4 纯 Mod · PATCH） | 已随 PR #794（`8e1f7d5d`）发布全端正式纯 Mod 包（并同步私有 `android-253-beta.14`、Windows 归档与 Mac/Windows 隔离副本热部署）：合入 PR #790（#788，桌面端「营火账簿」F5 面板 `DesktopViewport` HiDPI 等比缩放）与 PR #792（#791，`WorldBoundsCompat` 根治全仓 IL2CPP `Sided<float>` 封送失效、`AdapterTests` 静态门控至 `3817/0`、消除非希腊弩手伪漂移告警，PA2671 Android 17 真机埃及 Land 5 实测 0 Error）。 |
| 全端 `v11.20.0`（Windows 2.5.1–2.5.5 + Mac 2.5.3 Mono + Android 2.5.3 / 2.5.4 纯 Mod · MINOR） | 基线 `main @ b4479bdb`（默认集成主干由 `release/v9.5.13` 切换至 `main` 并补齐 MIT `LICENSE` / `THIRD_PARTY_NOTICES.md` / `README.md`）：合入三端「神器增强」（雷神之锤 `6..25` + 阿耳忒弥斯之弓 `6..36` 及池扩容）+ 长枪/标枪自动补货（`15 类 / 20 通道`，桌面分世界配置扩至 `101` 项，Channel 1 同步）+ 国民厅聚落接地修复（#800 PR #802）、Android 跨世界内存与贴图 GPU-only 瘦身（`-122~182 MB PSS` / 冷启提速 `21.3%` / HWM `-215 MB`）+ 可选 `60/90/120 FPS`（#793 PR #797，Android 配置扩至 `120` 项 / `595` Hook owners / `AdapterTests --strict 3946/0`）、巨臂抛掷怪 `96×72 @ 32 PPU` 12 帧熔塌死亡重绘（#799 PR #803）及受击/150 血/移速/盾墙 `5..12` 动态槽/2.5.3 夜间守墙射程 `5.5`/散射 `ParabolaCast` 越墙修复（#798 PR #801）、埃及标枪兵脱管协程幽灵分裂修复（#795 PR #796）；同步升级《MOD V11.20.0 玩法图鉴》HTML/PDF 与私有 `android-253-beta.15`。 |

## 近期滚动状态

截至 2026-12-26，仓库默认集成主干已切换为 `main`（`b4479bdb`）；`v11.19.2` 已随 PR #794（`8e1f7d5d`）发版，现按两段式发版纪律推进 `v11.20.0` MINOR 正式发版关口（Windows 2.5.1–2.5.5 x64 + Mac 2.5.3 Mono 兼 2.4.7 + Android 2.5.3 / 2.5.4 纯 Mod + 《MOD V11.20.0 玩法图鉴》+ 私有 `android-253-beta.15`）。

## 待验边界

- Windows 以独立埃及、希腊副本分别记录存档往返、长期实玩和性能采样。Wave D1 的设备端削峰结果由 #564 跟踪。
- 跨世界坐骑、职业和隐士的原生池重建、换岛读档及主客行为按各专项留证。Android 模拟器、手机/平板与多人结论分别记录。
- Mac 2.4.7 Mono 已完成 7 路构建、宿主测试、隔离冷启动、68/68 宫廷闭包、11 标签 `ModPanel` OnGUI 渲染及本地存档重定向验证；长局实玩、跨岛读写与联机体验按实机反馈另开 Issue 跟踪。
- 公开验证与回执挂对应 Issue / PR。涉及私密数据或大体积恢复材料时使用项目的私有恢复目录。
