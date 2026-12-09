# Issue #275 — Windows 高人口帧率：整帧总账与两阶段架构优化计划

> 基线分支：`release/v9.5.13`（`81670f4` / 现行游玩基线 `#324`）
> 隔离工作树：`/Users/Admin/projects/WorkTrees/ohmymods-perf-275-arch`（分支 `codex/perf-275-batch1ab`）
> 目标：以高人口真实帧率与消除长帧卡顿为唯一准星，先系统消除 Mod 侧架构级 IL2CPP 跨界/轮询/GC 税（第一阶段），再在干净基线上针对原版物理与索敌大头评估多核并行/异步重叠/原生下沉（第二阶段）。

---

## 1. 基线实测事实（`#324`，第 101 天希腊夜战）

来源：本机留存完整带栈 + CLR 方法表追踪 `current-find-callers/u3`（265 帧 / 11,671 合格主线程样本 / 零歧义 CLR 映射，均值 `45.21 ms` / 中位 `42.44 ms`），与旧 U（223 帧 / 9,969 样本）交叉一致。

| 互斥归属大类 | 全场均值 | 占比 | `≤50 ms` | `>50 ms` | 慢帧增量 |
|---|---:|---:|---:|---:|---:|
| Mod 代码 + Mod 发起的 IL2CPP / Unity / GC / `FindObjectsOfType` | 19.14 ms | 43.5% | 15.83 ms | 31.23 ms | +15.40 ms |
| ↳ 其中纯 C# 业务逻辑 | 1.77 ms | 4.0% | 1.74 ms | 1.89 ms | +0.15 ms |
| ↳ 其中 Boehm/IL2CPP 原生 GC 标记（338/338 = 100%） | 1.28 ms | 2.9% | 0.00 ms | 5.93 ms | +5.93 ms |
| ↳ 其中 `FindObjectsOfType` 全场扫描（209/209 = 100%） | 0.79 ms | 1.8% | 0.00 ms | 3.67 ms | +3.67 ms |
| Harmony / Il2CppInterop 纯跨界胶水（无 Mod 在栈上） | 1.11 ms | 2.5% | 1.08 ms | 1.23 ms | +0.15 ms |
| **合计：Mod + IL2CPP 跨界税** | **20.25 ms** | **46.0%** | **16.91 ms** | **32.46 ms** | **+15.55 ms（占慢帧增量 70.6%）** |
| **合计：原版游戏 + Unity 引擎全部（含物理 10.03 / AI 10.13 / 动画 2.02 / 渲染 1.26）** | **23.79 ms** | **54.0%** | **22.39 ms** | **28.88 ms** | **+6.48 ms（占慢帧增量 29.4%）** |

放大器效应：Mod 硬叠 `20.25 ms` 将原本 `~24 ms` 的帧推入 `45–80 ms` 区间，迫使 Unity 固定物理步长从每帧 1–2 步升至 3–4 步。

---

## 2. 两阶段架构路线图（含“统一变更推送池”设计）

- **第一阶段（Mod 架构大瘦身，目标 `20.25 ms → ~3–4 ms`）**：
  - **批次 1A + 1B（本 PR 交付）**：消除 7 个最大高频跨界与 GC 热点（合计覆盖当前 `~12.1 ms/f` 直接 CPU 与 >45% 全游戏 Boehm GC 标记），各模块保持自包含且零新增跨文件强耦合，兼容既有离线单测与 Android 构建。
  - **批次 1C（后续 PR）**：`ModPanel.Update` 30 路维护 Tick（`HeavyShieldIntegration.Tick` 1.39 ms、`Visuals.Sync` 0.54 ms、HUD 等）事件化与错峰分频。
  - **批次 1D（后续 PR）**：建立统一 `WorldEntityRegistry`（绑定 `OnEnable` / `OnDisable` / 换岛 `Clear` + 低频轻校验），彻底清零剩余 5 处热态 `FindObjectsOfType`（19 ms / 次，70–115 ms 冰冻尖峰根源）。
- **第二阶段（在干净 `~40 FPS` 基线上冲刺 `60 FPS`）**：
  - 重测 `Physics2D.useMultithreading = true`（此时物理占比从 20% 升至 ~40%）；
  - 基于 `WorldEntityRegistry` 双缓冲纯数值数组，评估后台多核 / 原生 C++ 或 Rust DLL 接管原版 1D 空间索敌（`TargetCacher` / `Scanner`），以及 Box2D 广相位 `UpdatePairs` 减负。

---

## 3. 本 PR（批次 1A + 1B）精确改造契约与防线

全部改造必须**严格保持玩法语义、身份所有权、对象池复用安全、异常 fail-closed 与离线回归 100% 等价**：

1. **`il2cpp/PatchDivine_FriendlyTroll.cs`**（`1.70 ms/f`）
   - 在 `PriorityTargetPatch.Prefix` 入口首位追加 `ActiveFriendlies.Count == 0` 早退（位于 `FindCallingCounterTroll` 之前），无友军巨魔在场时跳过全部 `ActiveCounterTrolls` 遍历与跨界读取。
   - 保持有友军巨魔在场时的全部注入、诊断与 `Postfix` 清理语义不变。

2. **`il2cpp/PatchRoles_DeadlandsPowers.cs`**（`~0.75 ms/f`）
   - 保留对所有已观察骑士/弓手的轻量 `ByUnit` / `ByMover` / `ByAnimatorGo` 绑定（避免普通弓手在 `Archer.Update` 之后、下次 `Update` 之前刚编入死地队伍时漏掉首次移动/攻击加速），但在 `UnitRef` 上缓存 `MoverKey` 与 `AnimPtr`：仅当首次登记或 `_mover`/`_animator` 指针实际变化时才更新索引，消除稳态下每帧 160 次 `archer.gameObject` 与 `animator.gameObject.GetInstanceID()` 跨界调用。
   - 消费点 `Mover_Update_DeadlandsSpeed_Patch.Prefix`（在 `SquadFollowGuard.BeforeMoverUpdate` 之后）增加 `ByMover.Count == 0` 首位早退，且命中 `unit.Archer` 时先判 `unit.Archer._knight == null` 再调用 `IsDeadlandsFollower`。
   - `AnimationSync_Trigger_DeadlandsAnim_Patch.Prefix` 仅在 `ByAnimatorGo.Count > 0` 时才查 `animator.gameObject.GetInstanceID()`；非攻击触发无论 `ByAnimatorGo` 是否为空仍进入 `HandleAnimTrigger`（确保 `SetAnimation` 独立建账的加速能立即按 CAS 恢复）。

3. **`il2cpp/HeroRecruitment.cs` + `il2cpp/HeroArcherTowerPolicy.cs` + `il2cpp/HeroArcherRuntime.cs`**（`3.01 ms/f` + 35.5% Boehm GC）
   - `HeroRecruitment`：
     - `Candidate` 增加 `internal IntPtr ActorPtr;` 字段，并维护二级索引 `CandidatesByArcher`（键为 `Archer.Pointer`，与 `Candidates` 同步增删，并在 `OnEnable` / `OnPoolDespawn` / `RetireCandidate` / `ResetForTests` / `Clear` 同步清理）。
     - `IsPurchased(Archer archer)` 先检查 `_current == null || !_current.Ready || _current.Seats.Count == 0 || archer == null` 立即返回 `false`；遍历 `_current.Seats`（最多 2 席）时，**必须先取 `var owner = seat.Owner; if (owner == null) continue;`**（防止第一席待恢复时 NRE 导致第二席丢失受保护身份！），再按 `owner.ActorPtr != IntPtr.Zero && owner.ActorPtr != archer.Pointer` 快速跳过；仅当 `Matches(owner, archer)` 命中后，才回填 `owner.ActorPtr = archer.Pointer` 并核验 `OptionalQoLScope.IsCurrent(archer) && !IsDead(seat)`。
     - `Observe(Archer archer)` 命中 `CandidatesByArcher` 且 `existing.World == _current.World`、`Time.time >= existing.Seen`、`Time.time - existing.Seen < 0.5f` 时，直接早退（跳过每帧 160 次 `OptionalQoLScope.IsCurrent` + `GetComponent<Character>()` + `ValidOwner`）；超过 0.5s 或未命中或世界变更仍走原完整核验路径（远小于 `FindPurchase` 3.0s 窗口和 `Tick` 10s 清理窗口）。
     - **保持 `tests/hero-recruitment/Stubs.cs` 兼容**：不假设 `Archer._character` 字段存在（继续仅在首次登记/刷新时用 `GetComponent<Character>()`）。
   - `HeroArcherTowerPolicy.Observe(Archer archer)`：先执行 `if (!IsProtected(archer))`（现为 O(1) 早退），仅在 `Releases.Count > 0` 时才取 `GetInstanceID()` 清理旧条目，普通弓手零 `gameObject`/`GetInstanceID()` 调用。
   - `HeroArcherRuntime`：
     - 维护 `_actorsByPtr`（`Dictionary<IntPtr, ActorState>`，与 `_actors` 同步增删和清空）；`Observe(Archer archer)` 在完成 `HeroRecruitment.Observe`、`HeroArcherTowerPolicy.Observe` 与 `!Enabled` 检查后，若 `!_actorsByPtr.ContainsKey(pointer) && !HeroRecruitment.IsPurchased(archer)` 直接返回，避免 158 名普通弓手进入 `_actors` 并在 `Tick()` 中每帧重复扫描。
     - **`OnEnable(Archer archer)` 同步收口（防 512 `_lives` 名额耗尽）**：无条件保留 `HeroRecruitment.OnEnable(archer)`；对未在 `_actors` 与 `_lives` 中的普通弓手（`!known && !tracked`）不再在 `OnEnable` 提前建账写入 `_lives`，只更新/撤销已有账目与旧回执；首次需要追踪的已购英雄在通过购买门控后的 `Observe`（或 `TryActivatePurchased`）由 `EnsureLife` 建账。

4. **`il2cpp/PatchArcher_Options.cs`**（`0.82 ms/f` + 10.7% Boehm GC）
   - `OnArcherUpdateEnter` 在重型 `TimerTarget(archer)` 之前，先执行轻量早退：`MultiplierFor(archer) <= RateMin` 或 `archer._cooldown <= 0f` 直接返回。
   - `OnArcherUpdateExit` 与 `OnArcherUpdateFailed` 首行增加 `if (TimerProbes.Count == 0) return;` 早退。

5. **`il2cpp/GreekScaleScope.cs`**（`2.36 ms/f`，同步更新 `android/tests/Program.cs` 冻结哈希）
   - 维护二级索引 `Dictionary<IntPtr, Request> ByMoverPointer`（在 `Register`、`Unregister`、`Restore`、`RemoveIfFinished`、`Tick` prune 与所有 `Requests.Remove` 路径保持严格同步，仅指向有效绑定到该 `MoverPointer` 的 `Request`）。
   - `Find(Mover mover, out Request request)` 先以 `ByMoverPointer.TryGetValue(mover.Pointer, out request)` 挡掉全部未登记 mover（零 `transform`/`gameObject`/`scene.IsValid`/`GetInstanceID` 调用）；命中后继续完整核验 `MoverId`、`Identify(mover.transform)` 与 `key == request.Key`（保持全部指针复用/ID 复用/异常 defer 契约）。
   - `Maintain(Mover mover)` 复用已验身份进入 `ReconcileCoreVerified`，避免刚 `Identify` 完立刻在 `ReconcileCore` 再 `Inspect` 一遍。
   - `MaintainRegisteredY()`：
     - 仅当 `mover.transform.Pointer != request.Target.Pointer` 时才执行第二次 `Inspect(mover.transform)`；
     - 在身份、活跃与 `mover.enabled` 验证通过后，若 `(request.Owned & 2) != 0 && request.Pending == null`，先读一次 `Vector3 current = request.Target.localScale`：当 `current.y == request.Desired.y`（约 99.9% 稳态帧无需写入）时直接 `continue`，彻底省去每帧 200 次 `GetComponent<Embarkee>()` 与后续复核；
     - 仅在确实需要写入或存在 `Pending` / 未拥有 Y 轴时才检查 `Embarkee`：**绝不缓存 `null` 结果**，仅缓存仍存活且归属当前 `request.Key.ObjectPointer` 的非空 `Embarkee` 引用，若为空或失效必重新调用 `mover.GetComponent<Embarkee>()`（100% 兼容 `tests/native-scale-ownership` 动态后挂 `Embarkee` 零写入测试）；随后复核 `CurrentScope` 并调用 `ReconcileCoreVerified`，消除第三次 `Inspect`。
   - 保持零新增跨文件依赖，兼容 Android `OhMyMods.AndroidProbe.csproj` 与 `tests/greek-scale-scope/`。

6. **`il2cpp/SquadFollowGuard.cs`**（`~1.80 ms/f`）
   - `Lease` 缓存 `Coatsink.Common.Haglet CachedBehaviour` 与 `IntPtr CachedBehaviourPtr`（仅当 `a.behaviour.Pointer != lease.CachedBehaviourPtr` 时重做 `Cast<Haglet>()`）。
   - 合并 `TryDefenseOffset` 内的重复判定：每次 `UpdateLease` 仅评估一次 `ModConfig.Enabled.Value`、`NetworkBigBoss.HasWorldAuth`、`Follows(l.Archer)` 与 `AvailableKnight(l.Knight)`，不再先在 `TryStationOffset -> ChargeTask` 跑一遍、又在 `WallFollower -> WallTask` 重跑一遍。
   - 不做基于 `Time.frameCount` 的 `World`/`Border` 跨调用缓存，确保单帧内切换世界/边界的 200 项 `expedition-follow` 测试与游戏边界 100% 等价。

7. **`il2cpp/PatchCombatChaseGuard.cs`**（`1.65 ms/f`）
   - `Filter(Scanner scanner)` 首行先判 `if (Scanners.Count == 0 || scanner == null || !Scanners.TryGetValue(scanner.Pointer, out var state) || state.Filtering) return;`；**紧接着在调用 `Context()` 之前必须保留 `if (Time.timeScale <= 0f) return;`**（严禁暂停态进入 `Context()` 误触发 `Forget(state)` 丢失追击状态！）。
   - `Filter` 在读完 `scanner._filtered` / `_numFiltered` 并发现 `count == 0` 且 `original == 0` 时直接返回；若本轮**全部保留且 `original == count`**（零移除、零截断修正、零写回），跳过写前第二遍 `Context()/Live()/Autonomous()/Owns()` 复核；若 `original != count`（如越界截断）或有目标被过滤，继续走完整写前复核与写回。
   - `ActorState` 缓存 `Transform ActorTransform` 与已绑定扫描器指针，减少 `Ensure` 每次 Prefix/Postfix 重复遍历与重新绑定。

---

## 4. 验证与关口计划

1. **实施前独立架构审查（已完成）**：
   - 审查通道：`Codex gpt-6.2-astra high`（严格只读新会话，thread `01a235b2-d3dd-71b0-9164-be824d2c63c3`，已核验 provider-native `turn_context` 事件 `model=gpt-6.2-astra`, `effort=high`）。
   - 结论：`CHANGES_REQUESTED`（共 7 条真实 P1 边界风险：空席 `seat.Owner==null` 保护、`_lives` 512 容量防普通弓手耗尽、`Embarkee` 不可缓存空值、`Filter` 暂停态早退位置、`_numFiltered > Length` 截断写回、死地绑定防首帧漏加速、`AnimationSync` 非攻击触发恢复路径）。
   - 裁决：7 条均为真实一手边界缺陷，已全部纳入上方第 3 节契约并纳入新增回归测试覆盖。
2. **代码实现（已完成）**：
   - Worker 通道：`Codex gpt-6.2-sol high`（`--sandbox workspace-write`，thread `01a235bb-3dab-7980-9777-a5229de144b4`，已核验 provider-native `turn_context` 事件 `model=gpt-6.2-sol`, `effort=high`），按白名单完成 7 组生产源码优化、`android/tests/Program.cs` 中 `il2cpp/GreekScaleScope.cs` 冻结 SHA-256 同步（`02b0f02623997217d969b9a6524615de3ca69b633c2eb6b6e6ce28e54ea11953`）与生产源码链接的 `tests/perf-hotpath-275/` 8 组专项回归。
3. **编译与全量关联回归（已完成）**：
   - Mac IL2CPP Release 无部署构建（`-p:TreatWarningsAsErrors=true -p:BepInExPluginsPath=""`）：**0 Warning, 0 Error**。
   - **19 组关联回归套件全绿**：`tests/perf-hotpath-275/PerfHotpath275.csproj`（8 组全部 PASS）、`friendly-troll-friendlyfire`（26/26）、`greek-scale-scope`（88/88）、`greek-scale-adapters`（24/24）、`native-scale-ownership`（全绿）、`native-scale-ownership/crossbow-ownership`（全绿）、`native-scale-timing`（19/19）、`farm-cats`（22/22）、`greek-civilian-height`（23/23）、`currency-bag-viewport/adapter`（49/49）、`expedition-follow`（200/200）、`knight-powers`（31/31）、`hero-recruitment`（667 断言）、`hero-tower-policy`（35 断言）、`archer-scope`（27 项）、`deadlands-follower-capture`（22/22）、`hero-archer/combat`（146/146）、`hero-archer/greek`（85/85）、`archer-options/combat`（89/89）。
   - 存量边界单列：`tests/hero-purchase-consistency/Proof.csproj` 因未触碰文件 `il2cpp/HeroShop.cs` 缺少 `ShopV2Visuals`/`CustomShopLighting` 替身未能编译；本轮未安装、未改动正常游玩包或存档，Windows 2.4.3 实机帧率与 Boehm GC A/B 实测及 Android 真机测试尚未执行。
4. **实施后独立只读对抗审查（已完成）**：
   - 审查通道：全新独立会话 `Codex gpt-6.2-astra high`（thread `01a235d6-c2c0-7550-aa53-661c67726648`，已核验 provider-native `turn_context` 事件 `model=gpt-6.2-astra`, `effort=high`）。
   - 首轮结论：`CHANGES_REQUESTED`（2 条 P1：① `HeroRecruitment` 普通弓手经生产 `DespawnPatch.Before` 回收后未退休导致复用沿用旧 `Life`；② `tests/farm-cats/Stubs.cs` 的 `Embarkee` 未继承 `UnityEngine.Component` 导致 `farm-cats` 编译失败）。
   - 修正与复核：在 `HeroRecruitment.cs` 增补 `CandidatesByRoot` 二级索引并接入 `DespawnPatch.Before`，将 `tests/perf-hotpath-275/Recruitment/Cases.cs` 改为走实际 `DespawnPatch.Before → 失活 → After → OnEnable → Observe` 断言新 `Life`，并修正 `tests/farm-cats/Stubs.cs:55`；全量复跑 19 组回归通过后，续接同一 Reviewer 会话复核获 **`VERDICT: APPROVE`（无 P0/P1 阻断项）**。
5. **收尾与 Windows 2.4.3 实机 ABBA 验证（已完成）**：
   - PR #330（merge commit `03e5ec1`）合并至 `release/v9.5.13` 并完成临时 worktree 与分支清理。
   - **Windows 2.4.3 同快照 4 臂串行 ABBA 实测**（第 101 天希腊夜战、35.0s DXGI、0 丢事件 / 0 丢缓冲、`u1 → v → v2 → u2`）：
     - `#324` 基线（`u1` 22.84 / `u2` 22.61）：均帧率 **22.73 FPS**、平均帧时 **44.00 ms**、P50 **39.68 ms**、P90 **61.53 ms**、P95 **68.53 ms**、`>50 ms` **170.5 帧（21.5%）**、`>70 ms` **35.5 帧（4.5%）**。
     - `#330` 候选（`v` 28.30 / `v2` 25.09）：均帧率 **26.70 FPS（+3.97 / +17.5%）**、平均帧时 **37.60 ms（-6.41 ms / -14.6%）**、P50 **34.32 ms（-13.5%）**、P90 **51.00 ms（-17.1%）**、P95 **60.50 ms（-11.7%）**、`>50 ms` **102.5 帧（-39.9%）**、`>70 ms` **18.5 帧（-47.9%）**；前 5s 最高压撞墙波次由 `58.9 ms` 降至 `44.7 ms`（`-14.2 ms / +31.8% FPS`），0 新增 Error。
     - 经用户授权已将验证后的 `#330` Win243 构建（DLL `ac0e3619…`、清单 `dd306c19…`）部署至独立测试副本 `E:\Kingdom.Two.Crowns.Call.of.Olympus\Kingdom.Two.Crowns.v2.4.3-P2P`（备份 `#324` 至 `E:\ohmymods-backups\perf275-batch1ab-20261202-b9a2d168bf`，`-CheckOnly` 通过，未动 Steam 正式目录）。

---

## 5. 批次 1C + 1D + 武士首冲冰冻根治（分支 `codex/perf-275-batch1cd`）

1. **切片 1 — 逐帧作用域缓存（`OptionalQoLScope` / `ArcherOptionsScope` / `MainBankerFixedDomain` / `KingdomEnhancedPlugin`）**：
   - `OptionalQoLScope` 引入正缓存 `FrameTokenProvider`（启动期接入 `Time.frameCount`，单测默认 `null` 保持活读）与按 `(frame, layer.Pointer)` 键控的层场景缓存、`IsCurrent` 仅读一次 `component.gameObject`、主开关始终活读；`ArcherOptionsScope` 在 `#if !ANDROID` 下复用同帧正缓存并在 `TryGetContext` 检查世界指针变化；`Managers.OnLevelLoaded` 与 `Kingdom.OnDisable` 同步失效缓存。`android/OptionalQoLScope.cs` 保持未改。
2. **切片 2 — 重盾商店与运行时 Tick 瘦身（`HeavyShieldShopShell` / `HeavyShieldRuntime`）**：
   - `HeavyShieldShopShell` 在 `MaintainBowPrefab`（0.5s）缓存 `_bowUsableCached`，在 `!AnyBusy()` 空转期按 0.5s 缓存 `HeaderMatches`，并在 5 付款点循环外提升共享禁用门；保留入场（`CanStart`）、在途付款（`AnyBusy()` 时活查 header）与结算（`CanPay`/`Commit`/`ReconcilePaidBow`）的全部原生强校验。
   - `HeavyShieldRuntime` 在 `Entry.TargetMarker` 缓存 `CombatTargetLifeMarker` 引用（保持 `SameRoot`/`InWorld` 活读 `gameLayer`）。
3. **切片 3 — 统一事件驱动实体推送池（`WorldEntityRegistry` + 7 处热态 `FindObjectsOfType` 替换）**：
   - 复用既有稳定 Hook + 原生 `Kingdom.{Knights,Archers,Walls,Serpent}` 与 `CrossbowmanLifecycle._owned`，零新增原生方法 Harmony detour（规避 IL2CPP ICF 地址折叠风险）；全部共享文件以可选静态委托边界解耦，由 `WorldEntityRegistry.Install()` 统一接线，`Kingdom.OnDisable` 统一 `ResetForWorldChange()` 释放强引用并保留新世界加载期预观测的休眠联机骑士。覆盖全部 7 处热态全场扫描（骑士、弓手、银行家 `Update_Postfix`、弩手标记、城墙、巨蛇、箭矢计数）。
4. **切片 4 — 根治 `samuraiCut=1` 300–325 ms + 123 ms 首冲冰冻（`SamuraiChoreoMotion` / `SamuraiDashVisuals` / `KingdomEnhancedPlugin`）**：
   - 启动期各自独立 `try/catch` 预热 `SamuraiChoreoDriver` 与 `SamuraiDashVisualsDriver` 注册（任一失败绝不阻断插件加载并保留懒加载兜底）。
   - 对大尺寸不可读 GPU 图集（`>65536 px`）改用精灵紧凑 UV 包围盒（±1 px 边距）子区域 `Graphics.Blit(source, rt, scale, offset)` + `ReadPixels`（~6 KB 替代 16–64 MB 整图集回读），小图集与可读贴图保留既有 `WhiteAtlases` 路径。
5. **审查与裁决留证**：
   - 方案预审：`Codex gpt-6.2-astra high`（thread `01a23637-47e1-73a2-bcba-17cb47fd87a5`），7 条 P1 全量采纳。
   - 实现 Worker：`Codex gpt-6.2-sol high`（thread `01a23678-68ae-7802-b4f5-c9a8bc5bb280`）。
   - 实施后独立复审：`Codex gpt-6.2-astra high`（独立新会话 `01a23691-8657-73a2-a503-802fd297a0da`，R1 检出 5 条 P1 → R2 确认 #1/#2/#3/#5 全数清零；对 R2 仅余的 #4 合成同帧无 `OnDisable` 换世界调 `IsActive` 边缘反例，已将 `OptionalQoLScope.InvalidateFrameCache()` 接入 `Kingdom.OnDisable` 覆盖真实换岛卸载路径，同时 Operator 裁决拒绝往 `IsActive` 热路径重新加回每调必跨界的 `Managers.Inst.world` 读取，避免抵消本切片核心优化收益）。
   - 验证：Mac IL2CPP Release NoDeploy（`TreatWarningsAsErrors=true`）**0 Warning / 0 Error**；AndroidProbe Release 编译 **0 Error**（1 既有无关 warning，`android/OptionalQoLScope.cs` 未改）；9 套关联 C# 回归全绿（`perf-hotpath-275` 13 组、`samurai-visuals` 36/36、`samurai-motion` 116/116、`hero-arrow-pierce` 177/177、`heavy-shield-runtime` 1663 断言、`heavy-shield-shop-runtime` 372 断言、`archer-scope` 27、`scatter-arrow-tint` 44、`farm-cats` 22）。
6. **PR #331 合并、Windows 2.4.3 实机 ABBA、安装与全栈剖面（已完成）**：
   - PR #331（merge commit `3acf465`）合并至 `release/v9.5.13` 并完成临时 worktree 与分支清理。
   - **Windows 2.4.3 4 臂串行 ABBA（`#330` 已装基线 vs `#331` 候选，Day-101 希腊夜战 35.0s DXGI、0 丢事件 / 0 丢缓冲、36/36 全程前台、0 新增 Error）**：
     - `#330`（`u1` 23.59 / `u2` 25.23）：均帧率 **24.41 FPS**、均帧时 **41.02 ms**、P50 **37.20 ms**、P90 **57.86 ms**、P95 **66.80 ms**、P99 **84.47 ms**、Max **124.56 ms**、`>50 ms` **145.0 帧（17.1%）**、`>70 ms` **32.0 帧（3.8%）**、`>100 ms` **4.0 帧**；且两臂仍各触发 1 次 `samuraiCut=1` 战斗冻帧（281 ms / 300 ms）。
     - `#331`（`v` 29.34 / `v2` 25.85）：均帧率 **27.60 FPS（+3.19 / +13.1%）**、均帧时 **36.38 ms（-4.63 ms / -11.3%）**、P50 **33.80 ms（-9.1%）**、P90 **49.83 ms（-13.9%）**、P95 **57.53 ms（-13.9%）**、P99 **71.18 ms（-15.7%）**、Max **89.00 ms（-28.5%）**、`>50 ms` **94.0 帧（9.9%，占比 -42.2%）**、`>70 ms` **10.5 帧（1.1%，占比 -70.8%）**、**`>100 ms` 0 帧（-100%）**；两臂各 7 次武士冲锋全程 **0 次 `samuraiCut=1` 慢帧**。
   - 经安装关口独立复审（`gpt-6.2-astra high`，thread `01a236c1-ec63-7c63-b143-d68f6a36f29b`）及用户授权，已备份 `#330` 至 `E:\ohmymods-backups\perf275-batch1cd-20261202-ac0e36190f` 并部署 `#331`（DLL `e4b54e7b…` / catalog `10cbd159…`）至独立测试副本（`-CheckOnly` 通过，未触碰 Steam）。
   - **已装 `#331` 12s 夜战峰值（0–12s）WholeFrame CPU+CLR 剖面**（271 帧 / 11,475 样本 / 17,794 零歧义 CLR 区间）：`FindObjectsOfType` 彻底清零（`0`），残余 Mod+IL2CPP 仍占 **14.76 ms/f（34.9%）** 且触发全游戏 **262/262（100%）Boehm GC 标记**；原版占 **27.58 ms/f（65.1%）**（`Physics2D` 13.11 ms、`Behaviour/AI` 9.54 ms、动画 2.62 ms、渲染 1.69 ms）。

---

## 6. 批次 1E + 1F — 纯 Mod 侧剩余热路径与 GC 收尾（分支 `codex/perf-275-batch1ef`）

1. **改造内容（零原版引擎逻辑变更，覆盖 `#331` 全栈剖面前 9 组残余 Mod 热点）**：
   - `il2cpp/PatchDivine_FriendlyTroll.cs`：新增 `Troll.FindPriorityChargeTarget` 线程局部深度栈（Prefix/Finalizer 异常安全出栈），`PriorityTargetPatch.Prefix` 优先 O(1) 定位反制巨魔（栈空回退 `FindCallingCounterTroll`），延迟分配 `TargetInjectionState`、复用带重入保护的 `StaleFriendlyIds`、距离门控前置到 `FriendlyTrollDisguise.IsProtected` 前，保持空表 160 次查询零读取契约。
   - `il2cpp/HeavyShieldRuntime.cs` + `il2cpp/HeavyShieldCombat.cs`：PC/Android 统一使用 `SpeedHash`（保留刚体回退）；`InWorld` 在 `#if !ANDROID && IL2CPP` 复用 `OptionalQoLScope.TryGetLayerSceneInfo` 并增加直接父节点快路径；`Tick` 预读本帧左右护卫锚点（保留 `seat` 原集合与谓词）；新增 `TrackedDamageablePtrs` 使 `ObserveTrollIntent` 在无活跃重盾或无旧意图且目标未追踪时跳过 `troll.gameObject.GetInstanceID()` / `ResetIntentContext`，保留改瞄撤销与 generation 清表契约。
   - `il2cpp/SquadFollowGuard.cs`：`UpdateLease` 复用单次 `TryCurrentWorld` 结果至 `Owns`；`InLayer` 加直接父节点快路径并在 `Mover` 与 `Archer` 同根时省去第三次层级检查；`Active` 去重 `gameObject` 读取；`FreeArcher` 便宜字段前置（不缓存权限/暂停/墙界）。
   - `il2cpp/PatchCombatChaseGuard.cs`：`Live` 加直接父节点快路径；`Ensure` 输出 `(root, kingdom)` 供 `TickBerserker`/`TickNinja` 复用；`Filter` 夜间且无需剔除时直接跳过目标循环与 `DawnRetreat`（`original != count` 越界计数仍完整复核压实）。
   - `il2cpp/GreekScaleScope.cs`：`Inspect` 去重 3 次 `target.gameObject`；`Maintain` 先查 `ByMoverPointer` 挡掉未登记 mover 再读 `CurrentScope`，稳态 Y 未偏离直接早退；`MaintainRegisteredY` 稳态 Y 未偏离直接跳过 `Inspect`/`GetInstanceID`（偏离、待定或作用域切换仍走完整核验与动态 `Embarkee` 检查）。
   - `il2cpp/PatchRoles_DeadlandsPowers.cs`：`u.Shoot` 移至 `IsShooting` 按需懒缓存；原生 `SetAnimation` 钩子消除临时 `UnitRef` 分配；新增 `BoostedObserverGoPtrs` 仅对活跃加速对象查 `DeadlandsAnimObserver` 并补 `OnDestroy` 清理，保留首帧跟随与非攻击/禁用恢复。
   - `il2cpp/PatchArcher_Options.cs` + `il2cpp/PatchRoles_SamuraiPowerDash.cs`：`OnArcherUpdateEnter` 移除 968 行前置冗余 `archer.gameObject`；`ValidFollower` 先比对 `_knight` 再读 `gameObject.activeInHierarchy`。
   - `il2cpp/FarmCatMovement.cs`：`Read` 提前本地状态早退（保留 `requireMovement == false` Pending 消费及提交边界实时 `Environment` 核验）；`InWorld` 加直接父节点快路径。
   - `il2cpp/HeroArcherCloth.cs`：`#if IL2CPP` 下改用 `vertices.AsSpan().Clear()` + `GC.KeepAlive(vertices)` 整段清零，保留失效网格清零与提交语义。
2. **审查与验证留证**：
   - 方案预审：`Codex gpt-6.2-astra high`（thread `01a236d8-014d-76a0-9c2c-c88e7ba97872`），9 条 P1 跨平台与行为契约边界全部吸收。
   - 实现 Worker：`Codex gpt-6.2-sol high`（thread `01a236e2-9378-7410-a20f-42666f416b75`）+ Operator 两处微收口（`GreekScaleScope.Maintain` 先查表再读 biome、`HeavyShieldRuntime.RemoveEntry` 指针复用守卫）。
   - 事后独立只读复审：全新会话 `Codex gpt-6.2-astra high`（thread `01a236f7-6d69-70e1-b7a9-f45107fefb2d`），首轮即 **`APPROVE`（无 P0/P1）**。
   - 构建与回归：Mac IL2CPP Release NoDeploy（`TreatWarningsAsErrors=true`）**0 Warning / 0 Error**；AndroidProbe Release **0 Error**（1 既有无关 warning）；9 套关联 C# 回归全绿（`PerfHotpath275` 16 组、`HeavyShieldRuntime` 1,663 断言、`FarmCatMovement` 104、`GreekScaleScope` 88、`ExpeditionFollow` 200、`FriendlyTrollDisguise` 48、`HeroArcherClothView` 38、`ArcherScope` 27、`SamuraiMotion` 116）。本批次尚未执行 Windows 2.4.3 实机 ABBA 与安装，待 PR 合并或用户授权实测后推进第二阶段原版 `Physics2D.useMultithreading` 与 1D 空间索敌。
