# 协作模式规范（Collaboration Protocol）

## 2026-10-18：独立专项与实际资源边界

主会话与专项会话各自拥有独立工作树、构建输出、测试环境和任务证据，自主管理实现、审查与验证。主会话负责跨任务集成和真实冲突处理，不充当每一步操作的中转审批者；各会话仍完成自己的代码审查、备份和结果留证。

跨会话只在以下情况发消息：即将修改对方依赖的共享源码、接口、Android pin 或构建入口；确需占用同一存档、AVD、输入焦点等排他资源；合并、部署或故障影响对方当前基线；存在必须由对方处理的阻断，或完成了此前约定的关键交接。无冲突的源码进展、测试通过、普通构建和租约维护写入本任务记录，不逐项广播，不通过主会话重复转发双方已知的信息。

资源确认一次有效，只有条件变化时重新协调。共享登记只保护实际写入时段；输入焦点与性能采样只保护相应操作段，不扩成整轮开发或实测互斥。核验隔离后的普通功能验证可并行，细则见 [Mac 工作区规范](../development/macos-workspace.md)。保留正在运行的案例和现有数据保护；新脚本使用新的审查与运行凭据，不热改正在运行的案例或沿用不匹配的旧批准。无需新增调度框架或全局锁体系。

关键交接后，主会话向用户用一两句话说明结果与待办；减少会话间消息不意味着省略面向用户的有效汇报。

> **2026-10-08 用户授权（正常 Git 交付）**：Agent 完成必要审查与验证后，可自行 commit、push 并创建或更新 PR，无需逐次请求用户授权；只提交本任务拥有的改动，使用独立任务分支。此条替代原先“未获用户明确授权不要 commit”的限制。`merge`、正式发版、写入 Steam 正式目录与修改 `AGENTS.md` 仍须用户明确授权；申请合并 PR 时默认一并确认清理本次任务临时 worktree 与已合入本地分支。

**现行 Operator 与模型路由（2026-12-01，对齐全局 Operator 规则；2026-12-12 升级审查默认模型为 `gpt-6.3-astra`）**：
- **唯一顶层 Operator**：**Antigravity（Gemini）桌面端**（4 个常驻领域会话 + `ohmymods-总控` 按需通过 `ConversationService/CreateConversation` 开辟的**独立专项功能/修 Bug 会话**），由用户直接交互或 Antigravity 一方原生能力（原生定时/内置工作流）驱动；严禁将 Antigravity 注册到 Coordinate / MultiNexus / Discord Bot，也不配置外部程序反向调用或反代 Antigravity。按需专项会话的完整工具链、并发防踩踏红线、5 路构建与结项回执标准见 [专项 AGY Operator 执行手册](specialist-operator-guide.md)（合并与 Windows 部署统一由 `ohmymods-总控` 串行收口，会话保留与归档由用户自行决定）。
- **默认实现 Worker**：**Codex（GPT）**（默认 `gpt-6.2-sol` `high`，独立 worktree，`--sandbox workspace-write`）。满足任一触发线即默认派单，不由 Operator 硬包代码：① 改动 ≥ 3 个代码/测试文件或单次核心逻辑 > 50 行；② 涉及并发/锁/对象池/存档恢复/状态机/跨模块接口；③ 需要系统性回归或反例测试矩阵。查状态、读日志、纯文档/配置与 ≤ 2 文件 / ≤ 50 行的清晰小修可由 Operator 直接完成。
- **默认独立只读 Reviewer**：重大关口/高风险对抗审查默认使用 **Codex `gpt-6.3-astra` `high`**（独立新会话，`--sandbox read-only --model gpt-6.3-astra -c model_reasoning_effort="high"`，严禁复用 Worker 会话）；高风险改动或需要异构双审时补充 **OMP `zhipu-coding-plan/glm-5.4` `--thinking=max`**（严格只读 `--no-tools --tools=read,grep,glob --approval-mode=always-ask --no-context-files --no-skills --no-rules`）；常规业务、架构瘦身、UI 与文档审查可选用 **Gemini 4 Carbon (High)**（`/Users/Admin/.local/bin/agy --model gemini-4-carbon-high --mode plan --sandbox --output-format json -p "..."`）。
- **取消旧分时路由与小步盖章仪式**：不再按北京时间分时段切换 Kimi / DeepSeek / 内置 subagent，不再要求对每个小决策事前外派 Kimi 盖章；独立对抗审查聚焦于**重大方案/架构选择、行为契约/存档/跨平台/性能高风险改动、以及发版/安装/回滚关口**。调用外部 CLI 前仍按 `invoke-coding-agents` 现场核验版本与实际模型事件，不静默换模型。

<details>
<summary>历史模型路由与用户说明（2026-09 ~ 2026-11，已由 2026-12-01 全局路由取代）</summary>

> **2026-11-22 历史路由（已取代）**：项目中原指定 GLM 的任务（包括上午 Worker 和独立决策对抗审查）曾统一通过本机 OMP 派发，使用 `--model=kimi-code/k3.1-pro --thinking=max`；2026-12-01 迁入 Antigravity 顶层 Operator 后统一并入全局 Codex Worker + `gpt-6.2-astra` `high` Reviewer 路由。

> **2026-09-18 用户新增 operator 对抗审查规则（逐字引用）**："然后对于我们的zcode作为operator的协作规范，再加一条，就是你的每一步的决策都要有一个subagent作为对抗性审查者审查你的决策是否正确，是否最优，是否引入新的bug并如何解决，这个subagent也是GLM 5.3 max的强度，然后对于素材的制作，你可以像我们之前的协作规范一样使用deep seek flash max，因为它有多模态，可能比你直接设计要好，或者你们也对抗性交互，双审等等。"
> 执行解释见历史规则 9/10；2026-12-01 经用户确认收口为重大方案/发版/安装关口强制独立对抗审查，取消每步小决策外派盖章仪式。

> **2026-09-18 用户澄清（时段路由的适用边界）**："而且你是zcode你为什么要用OMP去使用glm-5.3，这么死板吗？你不应该用你的subagent吗？"——operator 本身是 ZCode 时，"本地 ZCode"第一顺位**由其内置 subagent 直接满足**（GLM 5.3、thinking=max，继承主配置，同 Reviewer 待遇）；无需外派 zcode CLI 或 OMP 去跑 GLM。外派 CLI 仅在需要隔离进程、可恢复外部会话等内置 subagent 覆盖不了的形态时使用。时段规则是**调用偏好，不是硬性仪式**；同日另一条澄清：DeepSeek Flash（现役 deepseek-flash，多模态）仍是夜间/非上午的默认 worker，但用户不要求为模型名而牺牲合理性。
> **2026-09-18 用户澄清（休息日判定）**："今天不是休息吗，我记得协作规范里面不是说的工作日吗"——分时表的"工作日"槽位只在**实际工作日**生效；用户指明当日为休息日（法定节假日/调休，本例 2026-09-18）时，当日按"其余时间"路由（本机 OMP DeepSeek Flash、thinking=max）。协议不自动内置节假日表，以用户指明为准；拿不准时先问用户当日是否工作日，不要默认周一至周五全是工作日。

> **2026-09-15 用户最新 worker 规则（覆盖此前固定 OMP / 禁用内置 worker 的约定）**：按北京时间 Asia/Shanghai（UTC+8）派发时刻选择。工作日暂按周一至周五，不自动引入节假日调休表；09:00≤时间<12:00 使用本地 ZCode 第一顺位、OMP 第二顺位，均请求 GLM 5.3、thinking=max；14:00≤时间<18:00 使用当前主 agent 的内置 subagent（未指定模型，继承主 agent 配置）；其余时间（含12–14点、夜间和周末）使用本机 OMP DeepSeek Flash、thinking=max。Reviewer 仍可用独立内置 subagent，不受这份 worker 时段限制。

</details>

> **2026-08-13 约定——IL2CPP 单主线**：IL2CPP 2.4.0 是唯一发布与端到端验收目标；
> Mono 2.1.0 降级为冻结的历史/自用线。默认只要求 IL2CPP `dotnet8 build` 与独立副本实测。
> 只有用户明确要求维护 Mono，或任务直接修改 Mono 源码时，才追加 Mono 编译/行为验证。

## 角色与模型顺位

| 角色 | 职责 | 默认选择 | 备选/限制 |
|------|------|----------|----------|
| **Operator** | 主控：侦查、定契约、分解派单、审查产出、裁决采纳、对用户汇报 | Antigravity（Gemini）桌面端 4 常驻会话 | 单向顶层边界；查状态/纯文档/≤2 文件 ≤50 行小修可直接做 |
| **Worker** | 实现：按白名单与契约在独立 worktree 编码、自测 | **Codex（GPT）** CLI（默认 `gpt-6.2-sol` `high`，`--sandbox workspace-write`） | 必附 5 项防绕圈契约；严禁 `commit`/`push`/`merge`/`deploy`；极少数高密疑难根因/并发原语可按需改用 `gpt-6.3-astra` |
| **Reviewer（默认）** | 独立只读对抗审查：先审修复点与设计，再查缺陷/越界/测试缺口 | **Codex `gpt-6.3-astra` `high`**（`--sandbox read-only`） | 独立新会话，严禁复用 Worker 会话；核验实际模型事件；常规/瘦身/UI/文档审查可选 `Gemini 4 Carbon (High)` |
| **异构 Reviewer（高风险/双审）** | 高风险改动、跨平台大改或存在分歧时的异构交叉审查 | **OMP `zhipu-coding-plan/glm-5.4` `--thinking=max`** | 严格只读（`--no-tools --tools=read,grep,glob --approval-mode=always-ask`） |

> 外部 CLI 通道优先使用本机已验证入口（Codex CLI 优先 ChatGPT App 内置版 `/Applications/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex`，附代理并关闭无关 MCP；OMP 使用 `/Users/Admin/.bun/bin/omp` 并以 `omp models` 实时核验模型 ID）。不硬编码过时路由，不可用时先诊断并说明，不静默换模型。

## 流程

### 常规任务（ordinary）

```
Operator 侦查并定清晰范围
    → ≤2 文件且 ≤50 行简单修改：Operator 直接完成并验证
    → 达到 Worker 触发线：在独立 worktree 派 Codex（GPT）Worker（附 5 项契约）
    → Operator 回盘一手代码与测试结果（必做，不跳过）
    → 命中「重大关口对抗审查」强制条件（高风险行为契约/存档/身份/对象池/跨平台/性能改动，或安装/发版/计划回滚关口）：启用 Codex gpt-6.3-astra high 独立只读审查
        → 发现真问题则修补并复审；误判或过度设计则带证据反驳续跑，直至基于事实达成共识
    → 验证通过 → 独立分支 commit / push / PR（merge/发版待用户授权）
```

### 重大任务（重大功能、架构升级、跨平台大改、发版/安装关口）

```
Operator 侦查并切分 2-3 个独立 slice（定死跨 slice 契约）
    → 重大方案关口：先由 Codex gpt-6.3-astra high 独立对抗审查（三问）
    → 并行启用 Codex（GPT）Worker 在各自 worktree 实现（每 slice 一个）
    → Operator 逐个审查产出并集成
    → Codex gpt-6.3-astra high +（必要时）OMP glm-5.4 max 独立只读交叉审查
    → 双向独立对抗复核至事实共识（仍分歧时按规则 6 裁决并记录理由）
```

## 重大关口对抗审查（精简执行口径）

- **强制触发关口**：① 重大架构/方案选型（实施前）；② 涉及行为契约、存档、身份、对象池、跨平台兼容或性能的**高风险**改动；③ 一般**安装、正式发版、tag 与计划回滚关口**（常规不可逆关口绝不豁免）。
- **紧急止损窄豁免**：仅限停止失控进程、撤销危险写盘或恢复备份以阻断持续破坏类动作，可先止损执行、同会话内补审并记录；恢复备份仍须遵守存档保护约束（不以旧备份覆盖玩家后续进度）。
- **免仪式范围**：查状态、读日志、纯机械验证与低风险常规小修无需事前外派审查；不为凑流程制造长篇预案或无要求的哈希/演练仪式。
- **双向独立原则**：
  - **保证 Reviewer 独立性**：不用 Operator 既定辩护叙事锚定 Reviewer；直接提供原始目标、约束与一手 diff/文件让其独立核验（三问：是否正确、是否最优、是否引入新 bug 及如何解决）。
  - **保持 Operator 独立性**：不对 Reviewer 结论无条件照单全收；每条发现必须回盘一手代码、文件或运行事实核验——真漏项立即修补，误判或过度设计（如把简单方案重做成重型架构）则带证据反驳并续跑同一 Reviewer 会话复核，僵持最多 2 轮后按规则 6 裁决并留证。
- **记录**：重大关口审查落一条精简记录（审查对象、实际模型事件、verdict、修正或反驳理由）到对应任务 plan/progress 或 review 记录。

## 规则

1. **Worker 先审后收**：任何 worker 产出必须先经 Operator 核验一手代码与测试证据，不得直接合入。
2. **审查聚焦真实风险**：常规文档与低风险小修不强制外部 Reviewer；命中上文「重大关口对抗审查」强制条件（重大方案、高风险行为契约/存档/身份/对象池/跨平台/性能改动，或安装/发版/计划回滚关口）必须启用独立只读 Reviewer（默认 `gpt-6.3-astra` `high`，高风险补 OMP `glm-5.4` `max`，常规/瘦身/UI/文档可选 `Gemini 4 Carbon (High)`）。
3. **并行度**：重大任务可并行 2-3 个 worktree worker；每个 worker 只碰自己白名单内的 slice，跨 slice 契约由 Operator 在委派前定死。
4. **源码参考**：游戏逻辑优先核验当前版本证据，旧版逻辑线索可查 `game-source/Assembly-CSharp-2.1.0/`（只读，不可代替当前版本实证）。
5. **验收证据**：worker/reviewer 结论必须带可验证证据（编译输出、日志、测试命令输出或游戏内现象），不接受口头自述。
6. **冲突裁决**：Operator 与 reviewer 结论在核对一手事实后仍冲突时，Operator 裁决，但必须记录依据（写入对应任务 plan 或 progress）。
7. **验证分流**：IL2CPP 是默认且唯一必测端；Mono 只在用户明确要求或直接触及 Mono 源码时验证。
8. **交付与状态同步**：本轮代码交付范围完成必要审查、验证且对应 PR 已合并后，关闭 Issue，通过既有受管入口同步代码任务完成状态，进展写 `progress.md`。安装与玩家实机结果单独记录，不作为关单前置；多 PR 范围未交齐、尚未合并或审核未通过时保持进行中。
9. **防过度工程与防绕圈**：派单严禁 Worker 自创未要求的 SHA256 哈希校验、离线重打包、无关代码重构或本地仪式演练；Reviewer 仅列 P0/P1 真实风险，不采纳把简单方案重做成重型架构的建议。
10. **素材/美术制作路由（2026-12-13 用户确认更新）**：由 `ohmymods-游戏素材制作` 统筹三关拍板与原生多模态逐图/逐帧核验，严格遵守 [美术指导](../development/art-direction.md)、[商店素材准则](../development/shop-material-standard.md) 与 [角色动画规范](game-logic-map/character-animation-production.md)。执行层采用三段式分工：建筑大构图/造型草图与原版参考扩建底稿优先用内置 `image-generator`；精细像素人物/动物精灵、多帧像素动画、建筑逐像素精修与美术指导默认优先委派 Codex `gpt-6.3-astra`（`high`，独立暂存目录并 `-i` 附原版参考图，核验实际 rollout 模型事件）；素材拍板后的常规 C# 接线与测试适配按 Worker 触发线委派 `gpt-6.2-sol`（`high`），高风险代码关口仍由全新只读会话的 `gpt-6.3-astra`（`high`）独立盲审。

## 代码交付、Issue 与实机记录（2026-10-03 用户规则）

- Issue 跟踪本轮明确的修复或功能交付。所需范围完成代码审查、必要验证且对应 PR 已合并后关闭；多 PR 未交齐或未合并时保持开放，不因其中一个 PR 合并就提前关闭。
- 玩家暂无时间、问题难复现或尚未完成全平台实机测试，不阻止本轮代码 Issue 收尾。构建、自动测试、独立审查、安装和实机结果分别如实记录；PR 合并与 Issue 关闭不表示已安装或玩法已验。
- 后续实机发现问题，带新现象和证据另建 Issue，再走实现、PR、合并和实测流程，不把旧 Issue 无限期留作潜在故障占位。
- 自动关单未发生时，由负责 Operator 手动关闭并读回 GitHub 状态；Coordinate/harnessctl 受管代码任务同步同一完成定义，安装与实机状态另记。存量条目仍以“实机未验不得 done”阻挡代码交付的，按既有受管入口修正该完成条件或记录不处理理由，不裸改 canonical checklist/DB，也不伪造实测结果。

## 委派模板（Codex Worker，5 项防绕圈契约）

```
1. 目标：<一句话明确 slice 目标与边界>
2. 允许修改文件白名单：<精确文件路径列表；仅限独立 worktree，不改 Main.cs/build.bat 等共享入口>
3. 契约与参考：<输入/输出/接口签名；il2cpp/ 为 .NET 8 / BepInEx 6 / HarmonyX 主线；如触及 Mono 再附加 C# 5 约束>
4. 唯一验收命令：<精确编译或测试命令 + 预期结果>
5. 明确禁止：不得自创未要求的哈希校验、离线演练、重构无关代码，不得执行 commit / push / merge / deploy
6. 输出要求：仅返回「改了什么 + 验收输出 + 最多 3 条真实风险」
通道：Codex CLI（--cd <worktree> --sandbox workspace-write --json）
```

## 委派模板（独立只读 Reviewer）

```
审查对象：<PR / diff / 任务目录 / 方案文件；只提供原始目标与一手文件，不注入 Operator 辩护叙事>
允许修改文件白名单：无（严格只读）
审查重点：先审修复点与设计是否对位，再查 P0/P1 缺陷、越界、契约回归与测试缺口
重大关口三问：这个方案/改动是否正确？是否最优？是否引入新的 bug 及如何解决？
输出要求：verdict（APPROVE / CHANGES_REQUESTED / BLOCKED）+ 仅列 P0/P1 真实风险（带文件/行号/复现证据），不提把简单方案重做成重型架构的建议
通道：重大关口默认 Codex CLI（--sandbox read-only --model gpt-6.3-astra -c model_reasoning_effort="high" --json）；高风险双审补 OMP（--model=zhipu-coding-plan/glm-5.4 --thinking=max --no-tools --tools=read,grep,glob --approval-mode=always-ask）；常规/瘦身/UI/文档可选 agy（--model gemini-4-carbon-high --mode plan --sandbox --output-format json -p "..."）
```
