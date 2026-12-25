# ohmymods — 操作手册（Runbook）

## 路径约定

| 项 | 路径 |
|---|---|
| 本仓库 | `C:/Users/ADMIN/Projects/ohmymods` |
| **IL2CPP 开发环境** | `E:/QQ/QQ下载文件/Kingdom Two Crowns (1)/Kingdom Two Crowns` |
| **IL2CPP 独立测试副本（唯一实测目标）** | `E:/Kingdom.Two.Crowns.Call.of.Olympus/Kingdom.Two.Crowns.Build.22992091` |
| **Steam 正式版（禁止写入）** | `D:/Steam/steamapps/common/Kingdom Two Crowns` |
| Mono 自用环境 | `E:/Kingdom Two Crowns/`（GOG 2.1.0 x86） |
| 旧目标游戏（2.0.1 x64，已弃用） | `E:/Kingdom.Two.Crowns.Call.of.Olympus/Kingdom.Two.Crowns.Call.of.Olympus-P2P` |
| 2.1.0 逻辑说明书（只读） | `game-source/Assembly-CSharp-2.1.0/` |
| Windows 2.1.0 反编译源（只读） | `E:/Kingdom Two Crowns/Assembly-CSharp/` |
| 共享存档（禁止自动修改） | `%USERPROFILE%/AppData/LocalLow/noio/KingdomTwoCrowns/Release/global-v35` |

> 版本差异记录：2.0.1→2.1.0 仅发现 `Pool.syncID` int→short（Patch_Castle 已加显式转换）。
> 切换目标游戏只需改 build.bat 的 `GAME_DIR`。
| UMM | `E:/.../KingdomTwoCrowns_Data/Managed/UnityModManager/` |

## 编译与验证

任务范围、验证与回执以对应 GitHub Issue / PR 为准。私密或大体积恢复材料放在 `$MYHARNESS_ROOT/projects/ohmymods/recovery/`。旧工作树的过程记录可在 Git 历史归档基线 `2093acc4` 查阅。

### IL2CPP 发布线

```powershell
cd C:/Users/ADMIN/Projects/ohmymods/il2cpp
C:/Users/ADMIN/dotnet8/dotnet.exe build -c Debug
```

产物为 `il2cpp/bin/Debug/KingdomEnhancedMod.dll`。Debug 配置默认可自动复制到开发环境；
只做编译验证时应覆盖/清空 `BepInExPluginsPath`，部署则只复制到独立测试副本。
日志在 `<测试副本>/BepInEx/LogOutput.log`。首次启动可能只生成 interop；退出后第二次启动再确认插件加载。

### Windows 2.5.5 双副本蓝绿滚动部署（A/B Rolling Deploy，2026-12-25 升级，原 2026-12-10 定案）

现役 Windows 2.5.5（`Build 26092`，Unity `6000.3.8f1` / `twocrowns/egypt/development`）实测使用两份**物理、进程、存档与配置完全隔离**的独立副本（绝不触碰 Steam 正式目录 `D:/Steam/steamapps/common/Kingdom Two Crowns`；旧 `E:\ohmymods-251-pharaoh` 与 `E:\ohmymods-251-greece` 暂保留待确认清理，变更前备份位于 `E:\ohmymods-backups\win-pre-255-20261225-233313`）：

| 槽位 | 路径 | 独立隔离边界 |
|---|---|---|
| **埃及槽（pharaoh）** | `E:\ohmymods-255-pharaoh` | 独立 `BepInEx\plugins\KingdomEnhancedMod.dll`、`ohmymods-local-saves.txt → UserSaves`、`BepInEx\config\`、`BepInEx\LogOutput.log` |
| **希腊槽（greece）** | `E:\ohmymods-255-greece` | 同上，与埃及槽完全隔离，互不共享锁、配置或存档 |

Mac 开发机同步的 Windows 2.5.5 Interop 与 BepInEx core 引用位于 `.local/refs/win-255/{interop,core}/`（142 个 Interop DLL、37 个 core DLL，`Assembly-CSharp.dll` SHA-256 `97f7e0738e67f148513f5a2c59911ce95ed1d244c01fb08c25beebaa50086032`）；编译时传 `-p:GameInteropVersion=2.5.0 -p:GameInteropDir=<repo>/.local/refs/win-255/interop -p:KTCModDevLibsDir=<repo>/.local/refs/win-255`。

**无感滚动部署规则（不打断玩家在玩局）**：
1. **按进程路径精确判活（严禁用全局 `tasklist` 一刀切拦双槽）**：
   ```powershell
   Get-CimInstance Win32_Process -Filter "Name='KingdomTwoCrowns.exe'" | ForEach-Object { "$($_.ProcessId)|$($_.ExecutablePath)" }
   ```
   仅把 `ExecutablePath` 落在某副本目录前缀下的那个槽视为运行中；另一空闲槽的 DLL 未被锁定，即使改动同时对双世界生效，也可安全热更且对在玩局 0 影响。
2. **先备份再原子替换 + SHA-256 校验**：
   - 运行中的槽：**跳过不打断**，保留其现有版本；
   - 空闲的槽：备份现网 DLL 至 `E:\ohmymods-backups\deploy-<sha>-<ts>\` → 写入 `.new` 并 `fsync` → `os.replace` 原子替换 → 读回核对 SHA-256。
3. **显式报账，切局补齐**：
   - 每次滚动部署必须明确汇报双槽状态（例：`greece = 已更至 SHA xxx`，`pharaoh = 运行中暂留 SHA yyy，待退出后补齐`），杜绝测试版本混淆；
   - 玩家退出在玩槽或切换到另一槽后，立刻 2 秒补齐滞后槽到同一 SHA。
4. **串行归口**：Windows 2.5.5 部署（含滚动单槽更新）仍由 `ohmymods-总控` 或经总控协调的单一部署入口串行执行，防止多个并行专项会话同时写同一空闲槽。
5. **远端通道**：优先直连 SSH `ssh -T -o ConnectTimeout=15 -o IPQoS=none personal-win-pc`；直连受阻时自动回退已授权跳板 `-J kook-hermes-admin`；Windows 远端 Python 路径 `C:\Users\ADMIN\scoop\apps\python\current\python.exe`（输出务必 `sys.stdout.reconfigure(encoding="utf-8", errors="replace")`）。

### Mac 2.4.7 Mono 零分叉适配线（Issue #574）

`mono/OhMyMods.MacMono.csproj` 通过通配符零分叉编译全部 `il2cpp/` 主线源码（`netstandard2.1` + C# 14 扩展属性，需 `.NET 10 SDK`），搭配运行期 Preloader `mono/PublicizerPatcher` 与构建期 `mono/tools/RefPublicizer`：

```bash
# 纯编译验证（输出到 /tmp/ohmymods-mac247-dist，不触碰任何游戏目录）
./mono/build-mac247.sh --game-root /Applications/ohmymods-247-mono

# 编译并部署到隔离 Mac 2.4.7 Mono 环境（拒绝写入 /Applications/ohmymods/ 与 Steam）
./mono/build-mac247.sh --game-root /Applications/ohmymods-247-mono --install /Applications/ohmymods-247-mono

# Mono 兼容层宿主单元测试
.local/toolchains/dotnet10/dotnet run --project mono/tests/MonoCompatTests/MonoCompatTests.csproj -c Release \
  -p:BepInExCoreDir=/Applications/ohmymods-247-mono/BepInEx/core
```

多端编译回归与发布矩阵现精简为 **3 端最新 Release（2026-12-23 定案，2026-12-25 扩展 Android 2.5.4 纯 Mod）**：Windows IL2CPP（`win255`，覆盖 2.5.5）、Mac Mono（`mac253-mono`）与 Android IL2CPP（`android-2.5.3` 与 `android-2.5.4` 纯 Mod；私有重签 APK 暂沿用 `android-253-beta.13` / `ca4d`）；已停发旧游戏版本（`mac240 / win243 / win248 / android-2.4.0 / android-2.4.5`）不再作为日常强制回归与发版目标（`android-2.4.5` 于 `v11.15.1 / beta.18` 封版归档）。隔离目录配置与 `ForceBepInExTTYDriver = true` 要求见 [mono/README.md](../../mono/README.md)。

### Android IL2CPP 纯 Mod 构建与门控（2.5.3 / 2.5.4，2026-12-25，Issue #781）

Android 线同时保留 `2.5.3` 与 `2.5.4`（`versionCode=26034`，Unity `6000.3.8f1` / IL2CPP `arm64-v8a` / Metadata v39）纯 Mod 编译与严苛闸门，均映射到 `KTC_GAME_250` 并通过 `[AssemblyMetadata("GameInteropVersion", ...)]` + IL 结构双检防止版本混装：

```bash
# 本机 Interop 引用（仅保留在 .local/，不入仓）：
#   2.5.3: .local/tasks/android-253-ca4d-candidate/patcher-interop
#   2.5.4: .local/tasks/android-254-port/patcher-interop（132 DLL）
# Loader / SupportModules:
#   .local/tasks/android-inprocess-probe-20261003/loader-payload/assets/LemonLoader/runtime/loader/net6
#   .local/tasks/android-inprocess-probe-20261003/loader-payload/assets/LemonLoader/runtime/loader/Dependencies/SupportModules

.local/toolchains/dotnet10/dotnet build -c Release -t:Rebuild \
  -p:GameInteropVersion=2.5.4 \
  -p:GameInteropDir=<ANDROID_254_INTEROP_DIR> \
  -p:LoaderRuntimeDir=<LOADER_NET6_DIR> \
  -p:SupportModuleDir=<SUPPORT_MODULES_DIR> \
  android/OhMyMods.AndroidProbe.csproj

.local/toolchains/dotnet10/dotnet run --project android/tests/AdapterTests.csproj -c Release -- \
  --strict --version 2.5.4 android/bin/Release/net6.0/OhMyMods.AndroidProbe.dll
```

- **2.5.4 私有重签边界**：已核验源包 `Kingdom-Two-Crowns-v2.5.4-unlocked-apkvision.apk`（SHA-256 `6f4e7769...`）保留原厂激活态 PairIP 签名校验（`com.pairip.SignatureCheck.verifyIntegrity`）与 `libAPKVISION.so`/`libstub.so`/`libpairipcore.so`，不可沿用长期私钥（`8d2067e5...`）重签启动；严禁绕过 PairIP、严禁向 `scripts/prepare_android_embedded_startup.py` 登记不可启动的 `2.5.4` profile、严禁使用 `latestmodapks.com` 恶意假包。私有重签 APK 明确继续停留在可稳定冷启的 `android-253-beta.13`（`ca4d`），详见 [android/README.md](../../android/README.md)。

### Mono 自用线

Mono 只在用户明确要求维护或任务直接修改 Mono 源码时构建。在仓库根使用 Framework 4.7.2
的 csc.exe，引用 `E:/Kingdom Two Crowns/KingdomTwoCrowns_Data/Managed/` 下 Assembly-CSharp、
UnityEngine*、netstandard，以及 `UnityModManager/` 下 UnityModManager 和 0Harmony-1.2。
源文件用 `for f in Main.cs Patch_*.cs` 通配收集；`build.bat` 是 cmd 通配版，有编码问题，
bash 中不要运行。产物为根目录 `MyMod.dll`，部署到 `E:/Kingdom Two Crowns/Mods/MyMod/`。

注意：**csc 是 C# 5 编译器**——不能用字符串插值、null 条件运算符等新语法；Harmony 为
v1.2，入口 `HarmonyInstance`。2.1.0 中 `Pool.syncID` 是 short；`Worker.OnTriggerEnter2D` 在
`npcShieldUser == null` 时早退，希腊工人要补组件才能捡 BerserkerTool；`NpcShieldUser.Awake`
可能提前 return，须补 `regenWait` 初始化。这些是 Mono 2.1.0 的版本差异，不作为当前 IL2CPP 证据。

## [Mono-only] 安装 / 更新

1. 编译 → 拷贝 `MyMod.dll` 到 `E:/Kingdom Two Crowns/Mods/MyMod/`。
2. 游戏必须通过 UMM 启动（doorstop 注入，见下方"注入方案"）。
3. 启动游戏，UMM 菜单（Ctrl+F10）确认 MyMod 启用（Main.Enabled）。

## [Mono-only] 注入方案（GOG 2.1.0 x86，2026-08-12 踩坑记录）

```
游戏根/
├── winhttp.dll            ← BepInEx 5.4.23.3 的 winhttp（x86，22016 字节），
│                             从 BepInEx_win_x86_5.4.23.3.zip 提取（E:/mod-dev/ 有备份）
└── doorstop_config.ini    ← 必须用 BepInEx [General] 格式（target_assembly=），
                             不是 UMM 旧 [UnityDoorstop] targetAssembly= 格式！
```

```ini
[General]
enabled = true
target_assembly = E:\Kingdom Two Crowns\KingdomTwoCrowns_Data\Managed\UnityModManager\UnityModManager.dll
```

**为什么不能用 UMM 21.0.32 自带的 winhttp**：它打包的 UnityDoorstop 版本不识别 Unity 2022.3.51f1
（静默放弃，UMM 不加载）。BepInEx 5.4.23.3 的 doorstop 兼容。BepInEx 完整包只需 winhttp.dll +
doorstop_config.ini 两个文件（不需要 BepInEx 目录）；BepInEx 目录仅用于验证 doorstop 是否工作
（LogOutput.log 生成即证明注入成功）。

BepInEx 5 的 x86 winhttp 备份为 `E:/mod-dev/winhttp_bepinex5_x86.dll`。

**验证注入是否成功**：Player.log 开头应有 `[Manager] Reading file ... Info.json` 与全部
`[MyMod] Patched XXX` 日志。

## 日志

- Unity Player.log：`%USERPROFILE%/AppData/LocalLow/noio/KingdomTwoCrowns/Player.log`
- mod 日志前缀 `[MyMod]`（Patch_Probe 探测日志已随 maint-002 删除）。
- IL2CPP 插件日志应出现 `KingdomEnhancedMod` 版本与 patch 激活信息，且无 Error/Exception。
- 检查 patch 是否挂上：搜 `[MyMod] Patched ...`（Worker.OnEnable / Mover.Update / Kingdom.OnLevelLoaded 等）。

## 常见调参入口

| 参数 | 位置 |
|---|---|
| 北境工匠缩放 1.175 | `Patch_Worker.cs` ApplyWorkerScale + OnEnable_Postfix 登记 |
| 希腊工匠缩放 1.075 | 同上（非北境分支） |
| 北境居民缩放 1.125 | `Patch_WorkerScale` Peasant_OnEnable_Postfix |
| 希腊北境外观居民缩放 1.125 | `Patch_WorkerScale` Peasant/WarriorPeasant OnEnable + `Patch_Character` Promote |
| 鹿 0.55 / 小动物 1.8 | `Patch_WorkerScale` Deer/Critter OnEnable |
| 猫生成 | `Patch_Kingdom.SpawnCatsInGreece` |
| 地图扩展倍率 | `Main.mapSizeMultiplier` |

## 规则（踩过的坑）

1. **本地池复用初始化用 OnEnable**——Worker/Peasant 没有 Start；但 RPC 必须等网络注册完成。
2. **缩放只动 y**——x 是朝向符号，动它会改变移动速度（Mover.cs:405）。
3. **Holder 替换必须配 sync 池**（EnsurePoolForCharacter），否则 Pool.Spawn 崩/联机 desync。
4. **Resources.Load 按名字找不到子目录资源**——必须 LoadAll 扫。
5. 反编译源码是参考，别往里写代码——它不可编译。
6. 实机只在独立测试副本进行；测试前备份共享存档，禁止把 Steam 目录当测试环境。

## 发布物命名规范（2026-08-22 定案）

- 文件名只承载 **Mod 自身版本**：`KingdomEnhancedMod_v{ModVersion}_IL2CPP.zip`（例：`_v2.0.0_`）。
  早期用游戏版本号命名（`_v2.4.0_`）是历史错误，禁止再犯。
- 架构后缀保留（`IL2CPP`/未来如需 Mono 线区分），防止用户下错包。
- 游戏兼容性（当前 2.4.0）只放三处：BUILD-MANIFEST 的 GameCompatibility、INSTALL.md/README、
  GitHub Release 标题；不进文件名。
- 版本号四处必须一致：csproj `<Version>`、git tag `v{版本}`、启动日志 `build=`、ZIP 文件名。
- 每次改版记得手改启动日志的 build 戳（`KingdomEnhancedPlugin.cs` 中 `build=` 字符串）。
- 社区分发：GitHub Release 为主渠道，QQ 群文件同步；旧版本包在群内删除或标注"旧版"。
