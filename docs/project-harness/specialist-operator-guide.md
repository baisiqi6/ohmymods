# 专项 AGY Operator 执行手册（Specialist Operator Guide）

> 本文档是 `ohmymods-总控` 通过 Antigravity `ConversationService/CreateConversation` 派发**独立专项桌面端会话**时的单一真相源（Pointer-Not-Copy）。每次新开专项会话只需读本手册 + 动态任务卡，即可立即具备与总控同等的环境、红线与交付标准。

## 1. 定位与权限边界

- **你拥有什么**：本任务对应的 GitHub Issue、独立 worktree（`/Users/Admin/projects/ohmymods-wt/<slug>`）、独立任务分支（从 `origin/release/v9.5.13` 切出）、以及从侦查 → 实现 → 自测/全量构建 → 独立红队审查 → `commit / push / 开 PR` 的完整端到端所有权。
- **严禁事项（防止并发会话互相踩踏）**：
  1. **只读主目录**：绝不修改 `/Users/Admin/projects/ohmymods`（只作 `git fetch` / `git worktree add` 与只读参考）。
  2. **绝不私自 merge 或部署 Windows**：合并 PR、关闭 Issue、部署到 Windows 2.5.1 双副本（`E:\ohmymods-251-pharaoh` / `E:\ohmymods-251-greece`，遵循 [runbook.md](runbook.md#windows-251-双副本蓝绿滚动部署ab-rolling-deploy2026-12-10-定案) 的「按进程路径精确判活、只更空闲槽不打断在玩局」蓝绿滚动部署规范）与清理共享测试环境一律由 `ohmymods-总控` 串行执行，避免并行会话互相覆盖 DLL 或污染存档。
  3. **绝不触碰 Steam 正式目录**（`D:\Steam\steamapps\common\Kingdom Two Crowns`）、绝不修改 `AGENTS.md`、绝不推送发版 tag。
  4. **共享热点文件修改前先报备**：凡计划修改 `il2cpp/ModPanel.cs`、`il2cpp/ModPanelControls.cs`、`il2cpp/ModPanelStyles.cs`、`il2cpp/ModConfig.cs`、`il2cpp/GreekScaleScope.cs`、`il2cpp/FrameWorldContext.cs`、`il2cpp/Main.cs` 或 `il2cpp/PatchDiag_FrameWatch.cs`（统计口径默认禁动），须先用原生 `send_message` 通知 `ohmymods-总控` 核对有无并行冲突。
  5. **硬技术红线**：严禁对本插件自有托管 C# 方法新增 `[HarmonyPatch]`（#425 Mac ARM64 NRE）；禁止改写 `PatchDiag_FrameWatch.cs` 统计口径；池复用本地初始化优先 `OnEnable` 且禁止在 `OnEnable` 直接发 RPC；单位缩放只动 `y` 轴；跨 biome 角色/工具/特效必须审计完整对象池依赖链（见 `patch-patterns.md` 坑 18）。
  6. **会话生命周期**：任务交接完毕后保持会话保留，**无需自动归档或删除**，由用户自行决定后续复用或手动归档。

## 2. 必读上下文（按需精读）

1. [全仓模块索引](module-index.md)：一页纸鸟瞰 `il2cpp/` 383 个源码文件的子系统入口、共享枢纽与对应 `tests/` 套件，先看此表再定位目标代码。
2. [根因修复与审查准则](../development/root-cause-repair-and-review.md)：先找状态写入责任与原生根因，禁止只靠下游补偿兜底。
3. [协作协议](collaboration-protocol.md)：Worker 触发线、5 项防绕圈契约、重大关口独立审查与裁决权原则。
4. [业务逻辑地图](game-logic-map/)（尤其是 `patch-patterns.md`）与 [runbook](runbook.md)。
5. `game-source/Assembly-CSharp-2.1.0/` 只读参考，不可代替当前版本（2.4.0 / 2.5.1）实证。

## 3. 本机工具链与 3 端最新 Release 构建速查（2026-12-23 定案）

- **.NET 8 SDK**：`/Users/Admin/projects/ohmymods/.local/toolchains/dotnet/dotnet`
- **离线 NuGet 环境变量**（避免构建时外网超时）：
  `RestoreSources=/Users/Admin/.nuget/packages RestoreIgnoreFailedSources=true NuGetAudit=false`
- **游戏原生 interop 纯文本镜像（强烈优先使用，毫秒级 `rg` / `read_file` / `diff`，免反复启动 `ilspycmd`）**：
  - Windows 2.5.1 `Assembly-CSharp`（1,569 类）：`/Users/Admin/projects/ohmymods/.local/decompiled/win-251/Assembly-CSharp/<TypeName>.cs`
  - Mac ARM64 2.4.0 `Assembly-CSharp`（1,476 类）：`/Users/Admin/projects/ohmymods/.local/decompiled/mac-240/Assembly-CSharp/<TypeName>.cs`
- **按需单类反编译（`ilspycmd`，仅在需查 `win-243` / `win-248` / `Android` 或其他 Unity DLL 时使用）**：
  ```bash
  DOTNET_ROOT=/Users/Admin/projects/ohmymods/.local/toolchains/dotnet DOTNET_ROLL_FORWARD=Major \
    /Users/Admin/.dotnet/tools/ilspycmd <interop-dll> -t <TypeName>
  ```
  - 2.5.1 Windows interop：`/Users/Admin/projects/ohmymods/.local/refs/win-251/interop/Assembly-CSharp.dll`
  - 2.4.8 Windows interop：`/Users/Admin/projects/ohmymods/.local/refs/win-248/interop/Assembly-CSharp.dll`
  - 2.4.3 Windows interop：`/Users/Admin/projects/ohmymods/.local/refs/win-243/interop/Assembly-CSharp.dll`
  - 2.4.0 Mac ARM64 interop：`/Applications/ohmymods/arm64/BepInEx/interop/Assembly-CSharp.dll`
- **Codex CLI（默认实现 Worker 与独立只读 Reviewer）**：
  - 二进制：`/Applications/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex`
  - 代理：`HTTP_PROXY=http://127.0.0.1:7890 HTTPS_PROXY=http://127.0.0.1:7890 ALL_PROXY=http://127.0.0.1:7890`
  - 实现 Worker：`codex exec --ignore-user-config --cd <worktree> --sandbox workspace-write --model gpt-6.2-sol -c model_reasoning_effort="high" --json - < prompt.txt`
  - 独立红队盲审：`codex exec --ignore-user-config --cd <worktree> --sandbox read-only --model gpt-6.3-astra -c model_reasoning_effort="high" --json - < review_prompt.txt`（独立新会话，严禁复用 Worker 会话，须核验 `~/.codex/sessions/` 中实际 `model` 与 `effort` 事件；常规架构瘦身/UI/文档审查亦可选 `/Users/Admin/.local/bin/agy --model gemini-4-carbon-high --mode plan --sandbox --output-format json -p "..."`）。
- **3 端最新 Release 构建验收（必须覆盖；已停发的旧游戏版本 `mac240 / win243 / win248 / android-240 / android-245` 不再强制回归，桌面 IL2CPP 输出至独立临时目录并禁部署 `-p:BepInExPluginsPath="" -p:NoDeploy=true`）**：
  - **`win251`（Windows 2.5.1–2.5.3 x64 IL2CPP，必须 0 CS 警告 / 0 错误）**：
    - `il2cpp/KingdomEnhancedMod.csproj`：`-p:GameInteropVersion=2.5.0 -p:GameInteropDir=/Users/Admin/projects/ohmymods/.local/refs/win-251/interop -p:KTCModDevLibsDir=/Users/Admin/projects/ohmymods/.local/refs/win-251`
  - **`mac247-mono`（macOS 2.4.7 Mono，必须 0 CS 警告 / 0 错误）**：
    - `./mono/build-mac247.sh --game-root /Applications/ohmymods-247-mono`
  - **`android253`（Android 2.5.3 IL2CPP，必须 0 CS 错误；`Patch_HeavyShieldBanner._nextActivation` 的 `CS0169` 为既有警告）**：
    - `android/OhMyMods.AndroidProbe.csproj`：`-p:GameInteropVersion=2.5.3 -p:GameInteropDir=/Users/Admin/projects/ohmymods/.local/tasks/android-253-ca4d-candidate/patcher-interop -p:LoaderRuntimeDir=/Users/Admin/projects/ohmymods/.local/tasks/android-inprocess-probe-20261003/loader-payload/assets/LemonLoader/runtime/loader/net6 -p:SupportModuleDir=/Users/Admin/projects/ohmymods/.local/tasks/android-inprocess-probe-20261003/loader-payload/assets/LemonLoader/runtime/loader/Dependencies/SupportModules`

## 4. 标准端到端执行流

从对应 GitHub Issue 认领与恢复。公开方案、验证和回执挂对应 Issue / PR。私密或大体积恢复材料放在 `$MYHARNESS_ROOT/projects/ohmymods/recovery/`。

1. **一手侦查（彻底且聚焦）**：先读 [module-index.md](module-index.md) 锁定目标文件，并优先直接检索本地 `.local/decompiled/{win-251,mac-240}/Assembly-CSharp/` 纯文本镜像做完整依赖链与跨版本 ABI 核验（保持彻底严谨、绝不偷工减料；避免逐类反复启动 `ilspycmd` 或在无关职业/旧历史回执上发散）。若遇到用户未拍板的重大产品/契约分歧，直接在当前会话向用户提问或发 `send_message` 给总控对齐，绝不瞎猜。
2. **隔离工作树**：`git -C /Users/Admin/projects/ohmymods fetch origin release/v9.5.13`，从最新 `origin/release/v9.5.13` 建独立 worktree 与分支。
3. **实现与自测**：满足触发线（≥3 文件、>50 行、涉及状态机/对象池/存档/跨模块接口、或需补回归测试）即委派 Codex `gpt-6.2-sol high` 实现（附 5 项防绕圈契约）；**绝不轻信 Worker 摘要**，Operator 必须逐行核对 `git diff` 并亲跑回归测试 + 3 端最新 Release 构建（`win251 / mac247-mono / android253`）。
4. **独立对抗审查**：涉及行为契约、编队/对象池、存档、身份、跨平台或性能改动时，强制启动独立新会话 `gpt-6.3-astra high`（`--sandbox read-only`）盲审（不注入 Operator 辩护叙事），回盘一手事实裁决每一条发现；常规/瘦身/UI/文档类改动可选 `Gemini 4 Carbon (High)`。
5. **交付建 PR**：确认无未追踪垃圾文件与红线违规后，独立分支 `commit`、`push`，用 `gh pr create --base release/v9.5.13` 开 PR（正文写明 `Closes #<Issue>`、改动摘要、测试/3 端最新构建/Astra 模型事件证据与实机验证点）。
6. **回执总控**：调用原生 `send_message` 向 `ohmymods-总控`（附带己方 `$ANTIGRAVITY_CONVERSATION_ID`）发送标准结项回执：
   - PR 链接、分支名、worktree 路径、commit SHA；
   - 触及文件清单（特别标出是否动到共享文件）；
   - 回归测试通过数 + 3 端最新 Release 构建结果；
   - 独立 Astra 审查会话 ID、实核模型事件与 verdict；
   - 建议的 Windows 2.5.1 实机验收步骤（供总控合入部署后提示用户测试）。

## 5. 总控派单启动卡模板（动态层）

总控通过 `ConversationService/CreateConversation`（传入 `projectId`、清晰 `title`、`tags` 与 `model: "pro"`）拉起专项会话时，仅需填写以下动态信息：

```text
你是本项目本次专项的独立 Operator（任务：<标题>）。
1. 先必读 docs/project-harness/specialist-operator-guide.md 并严格遵守其中全部流程、工具链与防踩踏红线。
2. 总控回执坐标：ANTIGRAVITY_CONVERSATION_ID=<总控ID>（遇共享文件冲突、未决重大分歧，或完成 PR 准备合并部署时，用原生 send_message 回执并附带己方 $ANTIGRAVITY_CONVERSATION_ID）。
3. 任务与基线：Issue #<N>，从 origin/release/v9.5.13 @ <SHA> 创建独立 worktree /Users/Admin/projects/ohmymods-wt/<slug> 与分支 <branch>。
4. 用户已拍板需求与约束：<精确规格、边界、非目标>。
5. 侦查起点与并行避让：<核心代码/2.5.1 interop 线索>；<当前其他活跃会话占用的文件清单>。
6. 交付定义：完成实现 + Operator 逐行 diff 审计 + 回归与 3 端最新 Release 构建（win251 / mac247-mono / android253）全绿 + 独立 gpt-6.3-astra high 盲审过关 + 推送建 PR（--base release/v9.5.13）+ 向总控发送标准结项回执（严禁自行 merge、关单或部署 Windows）。
```

## 6. 专项会话复用与发布/内测约定（2026-12-11）

- **优先复用空闲未归档专项会话**：总控在派发新专项前，先调用 `ConversationService/ListConversations` 检索同领域且 `runState == "RUN_STATE_IDLE"`、未归档的专项会话，优先直接复用（按需经 `UpdateConversation` 调整标题并用原生 `send_message` 投递新任务卡），借既有上下文提速；仅当同类会话正在忙碌或任务领域完全无关时，才调用 `CreateConversation` 新建会话。会话完成交接后仍由用户决定后续复用或手动归档。
- **三端统一仅维护各自最新游戏版本（2026-12-23 定案）**：
  - 以后每次全端发版仅产出 3 端最新版：**Windows**（`Windows251-253_x64.zip`）、**macOS**（`Mac247_Mono.zip`，随官方升版切换）、**Android**（`Android253_PureMod.zip` + 私有内测 `android-253-beta.*`）；
  - `Android 2.4.5`（`Android245_PureMod.zip` / `android-245-beta.*`）已于 **`v11.15.1 / android-245-beta.18` 正式封版停更**。因 `android-253-beta.*` 沿用同一私钥且 `versionCode` 更高（`25978 > 25903`），2.4.5 老玩家直接覆盖安装 2.5.3 即可保留存档无缝升级（下次发版说明须加一句升级提示）。
- **PC 正式发版同步 Windows 发布目录**：PC Windows 2.5.1 正式发版合入并发布 GitHub Release 后，同步把同版完整发布件套（ZIP、`.sha256`、更新说明、玩法说明、`RELEASE_MANIFEST`、`SHA256SUMS`）校验镜像一份到 Windows 的 `E:\ohmymods-releases\`。
- **Android 发布与私下内测合规边界**：
  - 公开 GitHub Release 与仓库内永远只分发**纯 Mod 产物**（`OhMyMods.AndroidProbe.dll` + SHA-256 + 安装指引），严禁上传、提交或外传游戏本体 APK、游戏资产、去壳包、一体化内测 APK 或签名密钥；
  - 面向小范围玩家的一体化测试 APK 与长期复用内测签名 keystore 严格输出在本机 gitignored `.local/` 下，打包必带 `--profile development --policy Mods/OhMyMods.AndroidProbe.dll=refresh` + 16KiB `zipalign`，确保玩家后续版本覆盖安装不卸载、不掉档。
