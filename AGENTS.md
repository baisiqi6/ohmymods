# ohmymods — Agent 入口

`il2cpp/` 是唯一发布与端到端验收主线：IL2CPP 2.4.0、.NET 8、BepInEx 6、Il2CppInterop、HarmonyX。
Mac 开发入口 `~/projects/ohmymods`；Windows `C:/Users/ADMIN/Projects/ohmymods`。

## 工作边界

- 根目录 `Main.cs + Patch_*.cs` 是冻结的 Mono 2.1.0 / UMM 历史自用线；除非用户明确要求，不修改、不构建、不部署。直接触及 Mono 源码的任务须追加 Mono 验证。
- IL2CPP 测试和部署只写独立测试副本；禁止测试或写入 Steam 正式目录 `D:/Steam/steamapps/common/Kingdom Two Crowns`。Mac 测试先备份；默认共享存档的实例不得并行，已核验数据与运行资源隔离后可并行，只串行真实冲突，见 Mac 工作区规范。
- 正常开发完成必要审查与验证后，自行 commit、push、创建或更新 PR，无需逐次请求用户授权；只提交本任务拥有的改动，默认从 `origin/main` 建独立任务分支并向 `main` 提交 PR。`merge`、正式发版、写 Steam 正式目录与修改 `AGENTS.md` 仍须用户明确授权；申请合并 PR 时默认一并确认清理本次任务临时 worktree 与已合入本地分支。
- 恢复任务先核验当前源码、游戏版本、运行环境和证据。历史“已修复/已验收”只代表当时结果；已推翻的结论注明原因，不无痕改写或继续当作现行依据。

## 修复与实现

- 修复、诊断定案和代码审查前必读 [根因修复与审查准则](docs/development/root-cause-repair-and-review.md)：先查错误产生处和状态写入责任；根因未明先做区分假设的最小诊断。验证错误在下游补偿介入前已不再产生，审查并清理旧补偿。
- 写 patch 前查 [业务逻辑地图](docs/project-harness/game-logic-map/)。`game-source/Assembly-CSharp-2.1.0/` 只读，旧版源码只能提供线索，不能代替当前版本证据。
- 池复用的本地初始化优先 `OnEnable`；网络 RPC 必须等 sync 注册完成，禁止在 `OnEnable` 直接发送。
- 单位缩放只动 y；x 是朝向符号，`Mover` 用 `localScale.x` 参与速度计算。反射前确认方法存在，Worker/Peasant 没有 `Start`。
- 跨 biome 角色/工具必须注册 Holder 和 sync 池（`EnsurePoolForCharacter`）。完整审计角色、工具、投射物、技能/死亡/撤退特效、召唤物及主客同步池；每次 `PoolManager.InitPools` 后重注册，实测攻击、技能、死亡/撤退、换岛、读档和池重建，见 [patch-patterns 坑 18](docs/project-harness/game-logic-map/patch-patterns.md#18-跨-biome-功能必须审计完整对象池依赖链)。
- `Resources.Load` 按名找不到子目录资源时，用 `LoadAll` 加名字匹配。IL2CPP 的 `Dispose` 等短方法可能共用原生地址；managed 名字唯一不能证明 detour 安全，须核实原生地址折叠。
- Windows PowerShell 5.1 禁止把 `Get-Content -Raw` 或原始 Provider 对象直接送入高 Depth `ConvertTo-Json`；使用 `[IO.File]::ReadAllText` 与显式纯值投影、有界输出，不重跑曾造成 8.28GB 提交量的事故脚本压测。

## 按任务必读

| 任务 | 文档与要求 |
|---|---|
| 长期任务、跨会话恢复 | EXharness [long-running-project-harness](https://github.com/baisiqi6/EXharness/blob/main/skills/long-running-project-harness/SKILL.md)；按需加载，沿用项目已有计划与状态入口。 |
| Git 工作区核验、备份清理、发布 SHA | EXharness [git-workspace-governance](https://github.com/baisiqi6/EXharness/blob/main/skills/git-workspace-governance/SKILL.md)；先做只读体检，再核对归属、消费者和具体清理范围。 |
| 构建、部署、日志或 Windows 路径 | [runbook](docs/project-harness/runbook.md)；Debug 构建默认复制到开发环境，纯编译验证必须禁用/覆盖 `BepInExPluginsPath`。 |
| Mac 构建、启动、安装或清理 | [Mac 工作区规范](docs/development/macos-workspace.md)；运行根目录 `/Applications/ohmymods/`，`.local/`、`game-source/` 仅保留本机，旧 `work` 链接只供历史记录解析。 |
| Mono 维护 | [runbook 的 Mono 章节](docs/project-harness/runbook.md#mono-自用线)，含 C# 5、Harmony 1.2、bash 编译与 doorstop 注入限制。 |
| 委派、模型选择或审查关口 | [协作协议](docs/project-harness/collaboration-protocol.md)；外部 agent 调用另读 EXharness [invoke-coding-agents](https://github.com/baisiqi6/EXharness/blob/main/skills/invoke-coding-agents/SKILL.md)。按协议触发线派单并核验实际模型事件，不静默换模型。 |
| 美术与素材制作、接入 | 先读 [美术指导](docs/development/art-direction.md)（画风、尺度、AI 分工与拍板关口）；商店另读 [商店素材准则](docs/development/shop-material-standard.md)。人物独立动画层，按同世界成年居民比例接地，逐帧核验层序、脚线、footprint 和付款点。 |
| 发版与版本账目 | 根目录 [VERSIONING.md](VERSIONING.md)；按整批发布的最高变更类型递增一次（修复 PATCH、兼容新功能 MINOR、不兼容改动 MAJOR），递增高位时低位归零；不按条目计分，历史版本不重编号。 |

EXharness 链接是可选 skill 入口，优先读取已安装的同名 skill；项目规范与用户授权优先，未安装时沿用现有流程，不额外安装依赖。

## 协作与交付

- **顶层 Operator 与单向边界（2026-12-01）**：**Antigravity（Gemini）为本项目唯一顶层 Operator**，由用户直接交互或 Antigravity 一方原生能力（如原生定时/内置工作流）驱动；严禁将 Antigravity 注册到 Coordinate / MultiNexus / Discord Bot，也不配置外部程序反向调用或反代 Antigravity。项目根目录 `~/projects/ohmymods` 仅作只读入口，任何代码/文档修改与外部 Worker `--cd` 一律在独立 worktree 中执行。
  | Desktop 常驻/可复用会话 | 职责范围 | 历史归档会话（只读参考） |
  |---|---|---|
  | `ohmymods-总控` | 跨专项集成、真实冲突处理、发布协调、Windows 性能主线 | `codex://threads/01a11c5e-77ca-7c93-a4c5-102ff7b0c36b` |
  | `ohmymods-移动端适配` | Android 移植、平板与真机联调 | `codex://threads/01a0fd6b-1268-76e3-8dbe-3a629687badb` |
  | `[Release] ohmymods 发布与内测 (PC & Android)` | PC 正式发版打包与 Windows 发布镜像、Android 私有内测包与公开纯 Mod 发布 | — |
  | `ohmymods-功能开发` | 新玩法/新系统独立开发、单测回归、四端编译与自审建 PR | — |
  | `ohmymods-游戏Bug修复` | Windows/Mac 玩法 Bug 根因诊断与修复 | `codex://threads/01a100f5-3b29-7b92-9fdc-4095b6330f29` |
  | `ohmymods-游戏素材制作` | 商店/角色/场景像素素材、动画帧制作、返修与核心区重绘 | `codex://threads/01a0fe54-f871-7c52-be0c-a578d8f1fcbf` |
- **总控退回本职、按域派单（2026-12-30）**：凡独立玩法/功能大块开发（≥1 个独立切片或跨会话周期）默认由总控打包任务卡、Design Gate 结论与过审素材路径，经 `send_message` 派给空闲的 `ohmymods-功能开发`；凡像素素材制作、返修或核心区重绘派给空闲的 `ohmymods-游戏素材制作`；玩法 Bug 派给 `ohmymods-游戏Bug修复`；移动端适配派给 `ohmymods-移动端适配`。`ohmymods-总控` 专注用户拍板、共享文件防冲突、独立审合 PR、worktree 清理以及串行热部署与正式发版，不在总控会话内长期硬包大块编码或美术生产。
- **专项会话优先复用（2026-12-11）**：总控派发专项任务前，先经 `ConversationService/ListConversations` 核对同领域、已空闲（`RUN_STATE_IDLE`）且未归档的专项会话，优先直接复用（按需经 `UpdateConversation` 更名并以 `send_message` 派发新任务卡，复用其领域上下文与排错记忆）；仅当相近会话正忙或领域无关时新开会话，细则见 [专项 Operator 执行手册](docs/project-harness/specialist-operator-guide.md)。
- Mac 与 Windows 是平级维护者；任务先在 GitHub Issue 对齐目标、基线和范围，平台验收分别记录。一端通过不能代替另一端通过。
- Operator 先侦查与分解，符合协作协议触发线的实现默认在独立 worktree 委派 **Codex（GPT）Worker** 并附 5 项防绕圈契约。跨 slice 契约由 Operator 先定；worker 只建自己的 `Patch_XXX.cs`，不改 `Main.cs/build.bat`，Operator 统一注册。任务书注明源码、契约、白名单、验收、语法约束与禁止项。
- 独立只读对抗审查（重大方案、涉及行为契约/存档/身份/对象池/跨平台/性能的高风险改动，以及安装/正式发版/tag/计划回滚关口）默认使用 **Codex `gpt-6.3-astra` `high`**（高风险或需异构双审时补充 **OMP `zhipu-coding-plan/glm-5.4` `max`**；常规业务、架构瘦身、UI 与文档审查可选用 **Gemini 4 Carbon (High)**）；强制关口须核验实际模型事件（仅紧急止损适用窄豁免），不锚定审查者也不盲从结论，详情见协作协议。
- 构建、自动测试、代码审查、安装和游戏实测分别留证。代码范围完成必要审查与验证、对应 PR 全部合并后关闭 Issue；玩家实机不作为关单前置，后续实机新问题另开 Issue/PR。未交齐或未合并时保持开放。
- 本项目采用 **EXharness v0.6.1 `github-first`**，以 **GitHub Issues / PRs** 为唯一任务权威。新会话从对应 Issue / PR 开工与恢复，停用 `harness-checklist.json`、`events.jsonl`、`current/`、`docs/project-harness/tasks/`、`harnessctl` 和 Coordinate 任务账本。
- 公开过程、验证与回执直接挂对应 Issue / PR。私密或大体积恢复材料放在 `$MYHARNESS_ROOT/projects/ohmymods/recovery/`。历史文档与记录由 Git 历史承载，归档基线为 `2093acc4`。只同步受本次改动影响的文档：近期里程碑与验证边界写 `progress.md`，发布说明进 `release/`，可复用机制与坑点写 `game-logic-map/` 并注明适用版本与证据，领域决策写 `domain-model.md`。不为凑流程新增材料，特定任务决定不泛化成全局禁令。

入口保留跨任务有效的约束；专项文档承载完整细则。简化时迁移并保留有效要求，不因归档取消用户约定。历史原文保存在 Git 归档基线 `2093acc4`，可用 `git show 2093acc4:docs/project-harness/archive/agents-history-20260927.md` 查阅。
