# ohmymods — 领域决策记录

Git 历史归档基线为 `2093acc4`。9 月候选构建、安装和单次验收记录可用 `git show 2093acc4:docs/project-harness/domain-model.md` 查阅。带日期的 ADR 记录当时的版本与取舍，当前行为以对应平台的源码和原生验证为准。

### D22. 希腊幽灵 leash 处决改为边界驻守 + 定时消亡（2026-08-16）
- 原生希腊幽灵（`WarriorGhostLeaderGreece`/`WarriorGhostGreece`）的 `StartDeathCountdown` 是
  "离召唤者 x 距离超 `_maxPlayerDistance` 即 KillUnit 处决"，而其冲锋 AI 无敌人时每秒向营火反方向
  推进——站桩玩家会看到小队冲出边界集体自杀（D19 扩成四队后更明显）。这是原生设计，非 mod 引入。
- 修复保留冲锋身份：Prefix 拦截两个 Greece 类的 `StartDeathCountdown`（mod 关闭/无世界权威走原版），
  监督协程每 0.5s 检查，`|dx| >= _maxPlayerDistance − 1` 时 `ForceStop()+Pause(0.75)` 钉住驻守
  （`Mover.Pause` 是 Max 语义且暂停期 SetGoal 不施加速度，0.5s+0.75s 节奏数学上无间隙；砍击/射箭
  照常），玩家回接近后自动恢复原生冲锋。
- 必须补定时消亡：希腊幽灵原生唯一死期就是 leash 处决，去掉后 `HasGhosts` 门会永久锁技能。
  监督协程 60s 到期 `KillUnit()`（与原生处决同路径 `ReceiveDamage(999,...)`）。Summoner 丢失、
  tick 异常、监督启动失败均兜底 KillUnit 或回落原生处决，不留永生幽灵。
- 北境幽灵（基类行为）、`PatchDivine_GhostSquads.cs` 既有逻辑、原生召唤协程/冷却零改动；
  类级补丁使原生第一队希腊小队同样驻守（设计意图）。观察项：弓箭手 `Shoot()` 收尾 `UnPause()`
  造成的有界外溢抖动；`HelsHead` 神器若接希腊 prefab 也会变为驻守（预期良性，实机确认）。

### D18. FleetBoat 所有权只认一种生命周期表示（2026-08-15）
- 奥林匹斯四艘小船的永久所有权下限来自四个实际发船的交付任务：`GodIslandAthena`、
  `GodIslandArtemis`、`GodIslandHephaestus`、`GodIslandHermes`；不重置任务，也不重放 IdolCollector 奖励。
- 原生 `PopulateCarryForward` 明确使用 `active.Count > 0 ? active.Count : standby`，所以 active、standby、
  carryForward 是同一所有权在不同场景阶段的替代表示，禁止求和。`ApplyToScene` Prefix 捕获 present carry
  只用于计算 desired，Postfix 在原生完成并清 carry 后只认 active 或 standby 其中一个 materialized 来源。
- 恢复严格为 `desired=max(completedQuests,capturedCarry)`（上限 4）与 materialized 的缺口；不删除多余船。
  standby 非零时只提升 standby；active 非零时只补 active，部分生成失败后留到下次 Apply 重试；两者均零且
  riverless/生成前置不完整时才写 standby。首个生成失败、最终 active 仍为零时整批回退 standby。
- 只在非 challenge 的 Greece campaign/scene 且 world-authority 执行；生成必须复用当前 biome
  `fleetBoatPrefab` 已存在的原生同步池。不新增 RPC、syncID、sidecar，不直接改写压缩存档。

### D19. Cerberus 四队保留希腊/北境各自行为（2026-08-16）
- Cerberus 原生资源为1名 `WarriorGhostLeaderGreece` +4名 `WarriorGhostGreece`，且两个生成协程共享
  单一队长引用。直接把数量改为4/16会破坏四支小队的归属关系，因此保留原生首队，补三支各自持有局部
  leader引用的完整1+4编队。
- 北境神器亡灵并非希腊亡灵的纯换皮：北境基类跟随玩家并按固定时长消失，希腊子类主动向外作战并按
  离玩家距离回收。用户明确选择保留差异；两支北境队完整克隆唯一精确北境行为prefab，并由坐骑写入
  2.4 HelsHead资源的原生30秒Duration；另外两支继续使用希腊具体行为组件。
- 北境行为克隆使用固定同步池30130/30131，主客双方在池初始化阶段同构注册；通用动态池分配器显式跳过
  此区间。原生北境弓箭手资源的syncID与2.4 FleetBoat资源存在冲突，因此禁止直接跨世界注册该原生池。
- 补充单位仍登记到原 `SummonGhostSteedAbility` 的active列表并调用各自原生编队、Summoner和死亡倒计时；
  不扩展能力RPC/序列化，也不接管原生首队、冷却、雾效或回收入口。

### D20. 专精塔重建先回六级普通塔，再走原版隐士专精（2026-08-16）

- 完成态Ballista、Fire、OilFire、Knight/Berserker等没有原生下一阶`PayableUpgrade`，不能只扩展
  `nextPrefab`图；直接special→special还会绕过next NetID、乘客、Persistent、驻员与库存清理。
- 决策采用两步事务：安全空闲的专精源先按运行时原生六级塔profile付费恢复为当前biome六级普通塔；
  之后玩家携目标隐士完成第二次原生专精。重建不退款、不消耗隐士、不重复记专精统计。
- 首版只开放Ballista，因为其唯一额外库存是可验证回收的池化bolt。Fire/OilFire/TowerKnight及商店塔
  均等待各自teardown证据，不以“看起来没人”代替库存、隐藏GuardSlot或同级PayableShield审计。
- 注入的原生PayableUpgrade必须在主客pool/CRPC注册前确定性加入；总开关关闭仍保留布局、只禁交互。
  这是网络确定性优先于“Disabled时物理移除组件”的例外，兼容代价是增强存档可能多一份原生
  PayableUpgradeData。
- Ballista当前与排队工匠不作为付款阻断；旧塔由原生Pay销毁后，Worker在下一次工作循环通过Unity-null
  工作对象走原生Reset/LostWork。不得直接清`_currentActors`或调用native-private Worker重置入口。
- bolt准备必须发生在离线最终`CanPay=true`之后、`TransactionComplete`之前；失败令CanPay为false并由原生
  取消/退币，成功token只允许同玩家、同对象、同world/scene、同帧Pay消费。在线在没有批准前对称事务前
  整体fail closed，禁止在已发送Pay RPC后做单端可失败清理。

### D21. 城墙旗帜按原生 Side 动态展开 FleetBoat 编队（2026-08-16）

- 小船的所有权、数量、迁侧、战斗与返航继续完全由原生 `FleetBoat` 管理；举旗补丁只读取当时的
  `FleetBoat.Side`，把该侧0～4艘当前可加入的小船登记进玩家原生 `Formation`，不写Side、FSM或存档。
- 原PlayerFormation只有一个FleetBoat槽且该类型间距为0。动态编队必须成对重建等长
  `unitTypes/units`；两艘以上只在克隆的`UnitSpacing`中把FleetBoat绝对设为1，避免船体叠放。
- 原生FleetBoat后续招募不可靠地按旗帜侧过滤，因此本轮未占用或中途释放的预留船槽必须立即改为
  Gap；`UnregisterUnit`是即时主路径，0.5秒协调器仅作小范围兜底，不能替代native Hook实机证明。
- 阵列profile按Player Formation实例隔离；活动期间不热缩，原生OnDisable完成逐船离队且units全空后
  才恢复原始一船槽。只有world-authority扩展和招募，客户端继续依赖原生状态与PositionSync。

### D9. 钱袋扩容 = 数字容量 + 视觉上限，无物理容器（2026-08-12）
- 用户初始设想"钱袋有长宽明确的容器碰撞空间，调大空间+放大 UI = 扩容"——源码核实不成立：
  容量是 `Wallet.TotalCapacity` 数字（全库零写入），拾取靠金币×玩家物理碰撞重叠 + 点击
  OverlapCircle，钱袋（CurrencyBag）是 HUD 视觉对象（挂 InterfaceCamera），无 Collider。
- 实现映射：容量 1000→2000（ChangeCurrencyBag postfix）、视觉堆叠上限 300→600
  （BagCurrency.Reset prefix）、UI 放大 1.3x（CurrencyBag.Awake postfix）。
- 遗留：拾取范围（吸金半径）未动——若要"吸金更猛"再改金币 collider/maxCoinPickupDistance。

### D10. 商店左右方向使用显式值，并规范化旧队列（2026-08-13）
- IL2CPP 的 `QueueNewShopForPlacement` 可选 `Nullable<Side>` 包装不能省略，也不依赖 helper 往返；
  Ninja/ShieldShop 左右四类均显式构造 Left/Right。
- 旧存档可能保留空值或错误方向；按 `shopType` 直接覆盖 `shopSide`，禁止先读空 nullable getter。
- 只修改尚在队列中的条目，不移动已放置商店，不绕过 `CanShopFit`、科技年龄、地形或排斥区。
- 不在 `ShopPlanner.Start` postfix 强制触发规划；原生 `OnLevelLoaded`/core routine 负责消费旧队列。

### D11. IL2CPP 设置面板优先使用默认 IMGUI skin（2026-08-15）
- 游戏静态 `Zpix` 不满足新版 IMGUI/TextCore 动态字体转换契约；直接注入会在每次 Repaint
  产生两类字体错误和完整堆栈，旧日志中各出现 17,482 次。
- 决策：不再 `Resources.LoadAll<Font>("")`，不注入 `Zpix`，固定复用 Unity 默认 `GUI.skin`。
- 权衡：中文 glyph 覆盖由游戏默认 IMGUI 字体决定，可能显示方框；英文配置名、数值、控件和
  F5/Ctrl+F10 保持可操作。完整中文字体作为未来独立资源任务，不以持续报错为代价。
- 日志等级只表达诊断重要性：钱包容量保障与旧商店 side 幂等覆写继续每次执行，但重复成功信息
  降为 Debug；不得通过跳过业务写入来“消除日志”。

### D12. 宽灌木使用三个独立忍者伏击锚点（2026-08-15）
- 一个原生 `HidingSpot` 只有一个 `_hider`；直接允许多人共享会让多个 Ninja 重叠、占用和禁用通知
  失去一一对应关系，因此不改写 `IsOccupied/SetHider` 契约。
- 每个 Greece 实际 thicket 创建 Left/Center/Right 三个命名子对象，local x 为
  `-0.55/0/+0.55`，各挂一个原生 `HidingSpot`。最初候选的 `±1.1` 经用户实测视觉过宽，左右忍者
  接近灌木边缘，因此间距减半。Kingdom 仍按各自 world x 排序，Ninja 仍逐槽执行
  未占用与城墙外过滤。
- 父 thicket 禁用时三个组件各自 `OnDisable` 注销并通知占用者；池复用时只对不在 sided list 的
  锚点清旧 hider 并重新登记，已登记的当前 occupant 不得被误清。
- 兼容前一候选在 thicket 根添加的单槽：根槽可作为中心只补左右；若三命名槽已存在，则只禁用并
  注销旧根槽，严格保持总数为 3。

### D13. 狂战士六次序列以公开 Promote 结果为提交点（2026-08-15）
- 私有 `Worker.TryPickupBerserkerTool` 的 Harmony hook 实机未命中：用户招募大量狂战士，普通与
  Leader pool 均注册成功，但 `slot 1..6` 日志为 0。该 hook 从序列设计中移除。
- 稳定入口改为已由 Hammer 交替实机证明命中的
  `Character.Promote(DroppableTool,IUnitController)`；只接受 world-authority、active Worker、active
  且尚未 pickedUp 的普通 BerserkerTool。
- Worker 原生路径在 Promote 正常返回后没有其他失败分支，因此 Postfix 的角色 tag + effective
  prefab identity 匹配就是成功提交点。异常、不匹配或 Leader pool 缺失均恢复 Holder 映射且不推进。
- 与锤子交替的门禁和映射键互斥：Hammer 为 Peasant + pickedUp + `Hammer` 并改 `Worker`；本序列为
  Worker + !pickedUp + `BerserkerTool` 并仅第六次临时改 `Berserker`。

### D14. GitHub 只保存可发布工程，不保存反编译参考源码（2026-08-15）
- 私有远端为 `https://github.com/baisiqi6/ohmymods`；用户授权每次项目改动完成并验证后执行
  commit + push。未完成或仍在游戏运行中的中间状态不冒充已验收发布版。
- `game-source/`、根 `Assembly-CSharp/` 与 `ktc-il.txt` 属于本机逻辑参考资料，只在开发机保留，
  加入 `.gitignore`，且不得出现在 GitHub 可达历史中。
- 发布 ZIP 可以保留为版本产物；若后续持续更新导致 Git 历史膨胀，优先迁移到 GitHub Releases，
  不重新把反编译资料或运行日志塞进仓库。

### D15. 忍者伏击点统一登记，不按载体写优先级（2026-08-15）
- Greece 的伏击容量为：每个成熟宽灌木 3 槽、每棵 `PayableTree` 1 槽、每个 `BeggarCamp` 5 槽；
  每个槽仍是一个原生单占用 `HidingSpot`，不允许多人共享同一组件。
- 三类槽全部登记到 `Kingdom` 同一侧列表。原生注册会按 world x 朝城墙方向排序，`Ninja.GetHidingSpot`
  再选择第一个墙外且未占用的槽，因此自然实现“离墙最近优先”，不添加灌木/树/帐篷类型权重。
- 树用 `PayableTree.OnEnable` 精确补点；帐篷复用已实机命中的 `BeggarCamp.Awake`；灌木继续使用
  `World.AddThicket`。父物体禁用、砍伐或摧毁时，子槽通过原生 `OnDisable` 注销并通知占用者。
- 只在 Greece world-authority 创建这些本地 AI 锚点。客户端不运行忍者选点，不需要同步空锚点对象。

### D16. 一个主银行家 + 四名轻量银行助手（2026-08-15）
- 2.4.0 只有一个完整 `Banker` prefab，并通过欧洲、幕府、Dead Lands、北境、希腊五套动画控制器
  形成世界外观。希腊外观保留给唯一主银行家；另外四套只用于空对象构建的轻量助手，禁止携带
  `Banker`、`Wallet`、`Persistent` 或固定 NetID 903。
- 主银行家保留原生状态机，使用增强移动速度、安全期全天工作与 1 秒扫描；管辖区固定为左右从城堡向外数
  第二道墙之间。两侧第二墙未同时就绪时对称回退第一墙，再回退有效外墙，任何阶段都不混用左右不同墙层。
  认领入口拒绝管辖区外玩家金币；助手中央调度器处理该区外落地满 3 秒的玩家普通金币，因此外层领地内
  的金币也归助手。四名助手共享一次 2 Hz 预分配扫描，不各自全场搜索。
- 每枚币只允许一个助手认领，同一批次只由一名助手连续收取。首枚或距离超过 6 单位的目标会近距传送；
  6 单位内的后续金币直接跑去，不重复全位置传送。物理币完成权威拾取标记后立即记入唯一主账本，回城
  只表示容量/交付节奏，不再次入账。空闲助手在墙内短程巡逻并停顿；Dead Lands 与北境助手均只把
  视觉 y 绝对设为 1.2。
- 四个助手池使用固定且预留的同步 ID，主客双方在运行时生成前确定性注册；通用跨世界池分配器显式
  跳过该区间。客户端只接收生成、位置和动画，不分配目标、不认领金币、不修改国库。
- 旧共享存款继续保留，但不再用协程返回时的伪完成时点同步。日息前先载入主余额、原生计息一次后
  保存；真实存入和提款由主银行家余额变化写回，并以节流方式落盘。

### D17. 友好巨魔只排除 Squid，反制身份绑定稳定同步槽（2026-08-15）
- `Squid` 是长期悬空且地面冲撞不可达的敌人；`CrownStealer` 会俯冲和接地，仍是合法目标。禁止用
  当前 y 或统一“飞行怪”标签过滤，以免误伤跳跃、扑击中的地面敌人。
- 候选过滤挂公开 `StateMachine.StepCoroutine`，先用 FSM 指针 O(1) 判断是否属于 FriendlyTroll；
  只有命中后才临时从敌人集合移除 active Squid，并在 Postfix/Finalizer 逐项恢复。旧的私有
  `IsTargetValid` 补丁不再作为正确性依赖。
- 约 10% 的 `TrollWeak` 由存档槽、挑战、岛屿、统治期、岛屿创建时间与动态 NetID 的显式稳定哈希
  指定。NetID 代表同步池槽，同一统治期内复用该槽保持相同结果；这是无自定义 RPC/协议扩展下的
  安全边界，概率是大量槽位的长期平均，而非每次对象池复用独立抽样。
- 只有世界权威端、只有被标记的活动弱巨魔，在原生优先目标查询作用域内临时登记 active FriendlyTroll；
  查询后逐项恢复。普通巨魔、伤害掩码、冲撞物理、对象池和客户端 AI 均不修改。


## 关键决策（ADR 精简版）

### D1. 架构边界：IL2CPP 单主线，Mono 冻结
- **IL2CPP 2.4.0 发布线**：BepInEx 6 + Il2CppInterop + HarmonyX，工程位于 `il2cpp/`。
- **Mono 2.1.0 历史/自用线**：UMM + Harmony v1.2，根目录 `Main.cs + Patch_*.cs`；默认不维护、不作为发布门禁。
- 两端共享业务意图但不共享二进制/API 假设；2.1.0 反编译仅作逻辑说明书，2.4.0 签名以 interop 壳为准。

### D2. 商店系统接管狂战士/忍者生成，退役 hack
- 决策：`SpawnBerserkersInGreece`/`ReplaceWithBerserker`/忍者 hack 注释保留备查，
  `DelayedBerserkerSpawn` 只留猫生成。
- 理由：商店原生生成（购买→拾取→转化）是游戏自洽路径，hack 每局刷是临时的。
- 结果：无每局重复生成，存档/读档/联机行为更一致。

### D3. 单位缩放只做 y 轴
- 约束：`localScale.x` 是朝向符号（±1），且 `Mover.cs:405 velocity.x *= localScale.x`——
  动 x 会改变移动速度。
- 决策：缩放只体现在 y（视觉高度）。等比放大（宽高都变）需要父物体包装，会改变碰撞体
  world size 和渲染层级，风险高，暂不做。
- 效果：北境工匠 1.175 与希腊工匠 1.075 视觉齐平；北境居民、希腊世界的普通 Peasant 与
  WarriorPeasant 统一为 1.125
  （模型原始高度不同，系数为对齐补偿，实测调参得出）。酿酒师隐士按 `HermitType.Baker`
  判别并绝对设为 y=1.15；号角隐士按`HermitType.Horn`独立判别并同样绝对设为y=1.15；
  马厩隐士`HermitType.Horse`保持y=1.10。三者均保留x朝向和z，不影响其他隐士。

### D4. 缩放守护用 ConditionalWeakTable
- 决策：`UnitScaleRegistry` 用弱引用 key，单位销毁自动清理；池复用 OnEnable 覆盖登记；
  转化（ReplaceBy 创建新对象）不影响旧登记。零泄漏、零手动清理。
- IL2CPP 发布线的现有 `ScaleRegistryHolder` 以 instanceID 登记，因此酿酒师在真正 OnDestroy 时
  精确注销；OnDisable 不注销，保证对象池复用期间仍由 OnEnable 重写并维持目标值。
- 替代方案（字典+OnDisable 清理）被否：Worker 类没有 OnDisable，手动清理易漏。

### D5. 北境工匠出生带盾（SetShieldEnabled）
- 根因：希腊 12/13 槽位被狂战士商店占用，盾牌商店不存在。
- 决策：`NpcShieldUser.SetShieldEnabled(true)` 直接装备，绕过购买流程。
- 依据：TryPickUpShield 内部就是调 SetShieldEnabled；shield 是 prefab 序列化引用，实例化即用。
- 时机：对象池实例完成网络注册后，由 world authority 幂等装备。禁止在 OnEnable 直接发送 RPC；
  该时点 `parentHeaderRef` 尚未建立，会造成 NRE 与半提交状态。

### D6. 本地生命周期用 OnEnable，网络动作等待注册完成
- 对象池游戏：Pool.Spawn 复用对象走 SetActive(true)，只有 OnEnable 每次出生都触发，
  Awake/Start 只在首次创建跑一次。
- OnEnable 适用于缩放登记等纯本地初始化；涉及 CRPC 的动作必须延迟到 NetworkPostbox 注册完成后。
- 教训：v1 挂 Start 完全没触发（Worker/Peasant 类根本没有 Start 方法！），
  v2 挂 OnEnable 一次性设置被 Mover 覆盖，v3（当前）OnEnable 登记 + Mover postfix 每帧守护。

### D7. Holder 替换 vs Promote_Prefix 的分工
- `Patch_Holder`：覆盖所有 GetCharacterByTag 路径（初始/读档/招募/降级）。
- `Patch_Character.Promote_Prefix`：只处理"乞丐→Peasant"转化瞬间（希腊），替换为北境 WarriorPeasant。
- 两者互补不冲突，都是 biome=5 才生效。

### D8. 架构审查决策（2026-08-12，ArchReviewer P0/P1 修复）
- **速度倍率走 SetGoal 入口**：`Mover.Update` 每帧用 `_goalSpeed` Lerp 重算 `_moveSpeed`
  （Mover.cs:190），在 Update postfix 写 `_moveSpeed` 会被下一帧 Lerp 覆盖——速度倍率从不生效
  （P0）。改为 patch 所有设置 `_goalSpeed` 的方法（`SetGoal` x2 / `SetGoalNoHaglet` / `SetGoalSpeed`），
  prefix 里把 `speed` 参数乘倍率；只对 Player 生效（ConditionalWeakTable 缓存 Mover→Player 身份），
  幂等（每次设置目标只乘一次，无累积放大）。上限 15f 封顶。
- **地图倍率幂等**：原实现每次乘倍率——`Kingdom.Init` + 每次岛屿 `OnLevelLoaded` 都触发，
  `minKingdomExtents` 从不重置（源码仅字段初始化 =4f）→ 逐岛指数放大（4→8→16→32）（P0）。
  改为首次调用记录原生基准值 `_vanillaMinExtents`，之后恒为 `base * multiplier`；当前值
  ≤ 基准 + 0.01 时重新记录（防重置后基准错位）。
- **银行家补员删除**："补员到 5 个"不可实现——`Banker.Awake` 硬编码
  `NetworkPostbox.RegisterObject(903, Dynamic)`（Banker.cs:54），NetID 903 网络层唯一，
  克隆走 Awake 必 duplicate key 崩溃；不走 Awake 则无 FSM 无法工作。且原实现与
  `Awake_Prefix` 去重自相矛盾（每 120 帧 Instantiate/Destroy 循环 + 日志刷屏）。
  该段属于 2026-08-12 的历史决策；其“单银行家跨图扫描/夜间不休息”部分已由 D16 取代。
  当前保留唯一真实 Banker，跨图收币由四名无 Banker 行为的轻量助手承担。
- **Enabled 契约统一（P1）**：所有 patch 入口统一检查 `Main.Enabled` 再执行
  （Patch_PoolManager / Patch_SidedShop / Patch_WorkerScale 补齐缺失检查），关闭 mod 后零副作用。

## 已知风险/开放问题

- R1：存档会序列化 localScale.y（Serializer.cs:1935 写完整 localScale），y=1.175 会入档。
  读档恢复自洽（还是 1.175），但存档文件携带 mod 缩放值；卸载 mod 后旧档单位尺寸可能不符预期。
- R2：WarriorPeasant→Berserker 转化瞬间继承居民 y=1.125，Berserker 无登记，Mover 会覆盖回 1.0——
  狂战士最终是标准大小（1.0），这是当前意图，若要改需给 Berserker 加登记。
- R3（已关闭 2026-08-12）：`Patch_Mover.cs` 已核实为玩家移动速度倍率（Main.speedMultiplier），

### 人口设置决策（2026-09-05）
人口容量是未来补员限制，不是存量删除目标；滑块下降与读档均保留已有乞丐。参数变更由统一协调器主线程处理，无配置回调内Unity API。

### 常驻日历显示（2026-09-05）
HUD独立于设置面板显示，默认关闭。时间仅显示游戏整小时；季节日历读取运行时周期表，下一季标总天数，零长度/永久季节不得无界搜索。不改时钟、季节、存档或网络状态。

### IMGUI绘制兼容（2026-09-06）
面板/HUD装饰纹理走缓存GUIStyle背景与原生GUI.Box。不能仅凭编译通过认定IL2CPP API可用，必须检查实际部署interop的传递调用是否到unstripping失败桩；面板失败关闭且只记录一次，保留快捷键重试及GUI状态恢复。

### 三风格骑士强化（2026-09-06）
中世纪前向射程与命中盒1.5倍，保留原生伤害链并用缓存短弧线提示。北境只强化骑士自身钱包容量/留币阈值2倍（含神像），不得改玩家附身钱包或币数；活单位降级保留溢出币，离场恢复序列化容量避免池复用残留。死地骑士及当前随从攻击节奏2倍、移速1.5倍，叠加当前弩手/原生buff；临时字段用逐调用作用域还原，Slash共享命中状态禁止重入，动画组件复用且闲置禁用。

### 弩手守墙与塔位射程（2026-09-06）
独立弩手夜间原生守墙目标统一稳定分散到墙内4..7，窄领地收缩到营火/墙中点以内；原生目标和两套巡检使用同一规则，防4..7与8..18拉扯。只处理守墙态，不劫持逃跑/登船/编队/玩家控制/塔位。塔弩手按自身原生塔射程1.5倍（通常12→18），地面12不变；保留现有伤害/冷却/弹道。进出塔和池禁用回收自有范围，不修改其他来源数值。

### Slash取消与启动修复（2026-09-06）
禁止钩IL2CPP共享空Dispose入口。每骑士仅保留一个强root的实际iterator wrapper；scaled心跳2秒允许新轮接管，接管/正常完成/异常/禁用必须先把旧iterator置为终止再撤记录，逐调用lease.Retired处理原生尾部覆写。没有新轮时原owner可续租，保留至多一条直到后续调用或OnDisable，不增加全局扫描。

### 银行HUD与人口新默认（2026-09-06）
银行HUD与主面板共享主银行家_stashedCoins口径，不把助手或玩家携币加总，未就绪不显示伪0；沿用0.5秒缓存与切世界清理。人口默认由ModConfig常量120秒/4人统一Bind及协调器初始化/空配置回退；默认变更不迁移既有玩家值，本机设置仅按明确授权更新。


### 幕府主动返队（2026-09-07）
攻击与返队共享一个活动motion lease，按native身份和自有目标元组管理，废弃lease永远不能清理新动作。返队优先于攻击CD/敌人扫描，>10/<=4滞回；短冲刺段与前冲共用正常伤害，有限无敌burst与无伤害普通跑步阶段分离。任务接管、配置/风格/权威丢失、禁用均释放自有状态；不会UnPause或恢复陈旧目标。有限失败额度在归队/随从改变/生命周期重置时恢复。烟雾与希腊技能均不属于本次实现。


回冲伤害追加（2026-09-07）：共享命中helper与每lease去重簿记，伤害前后均验归属/资格/时间/行程。目标回调若导致任务/lease接管立即停止旧扫描与旧导航；不同敌人仍可同帧命中。此修改不自动启用FireAttacks的延迟火伤。

### 2026-09-07 希腊骑士能力决策
Greek resolved style=3，实际交战触发FireAttacks8s，15s冷却从施放起算；不因攻防状态切换重置。受益为触发时当前活着的所属Archer随从与本人；加入者等待下一次，离队者已获原版限时buff自然到期。合法原版BuffData克隆只改EffectDuration，保留ID和视觉，不写Storage原资产。原版Buffable拥有到期与网络同步，已有更长期优先。每目标确认世界权限、生命/归属、Buffable初始化和RPC就绪。

### 2026-09-11 补员故障边界
名册人数不等于当前存活且可见跟随人数；在没有现场证据前，不清空骑士名册、不绕过弩手/盾牌/任务过滤、不强制生成或从其它小队夺兵。诊断只复用原生候选循环及既有缓存，并以进程固定预算封顶。

### 2026-09-11 武士视觉所有权
白色本体叠影与3残影均为自有Renderer，禁止修改原角色材质/MPB或停止其原生buff协程。残影寿命与实际无敌独立，白色本体随motionburst结束立即消失；旧token不能关闭新dash。Greek随从为空fireSO只补实例当前世界映射且保留池验证，不写共享prefab资源。

### 2026-09-11 随从移动所有权
守墙修正不应改变原生目标类型Object为Position。只借用Formation offset并记录归还凭据；退出守墙恢复必须证明目标/offset/速度/双方身份仍属本补丁。Archer已有高任务或外部目标优先，不强行跟队。皮肤风格不替代队籍/原生跟随语义。

### 出征跟随的原生状态归还
Formation offset凭据用managed stored key退役已销毁Mover，清理先于原生回调且终于finally；精确reassert不可丢原始baseline，若离墙后重申则当次归还，暂停则保留至恢复。

### 2026-09-11 舰队预留与局部速度

小船召集配对现有可用队和船。双向预留防止抢队，主 Boat 或外部任务接管优先，原生评分须保留同船旧航程，避免 ApplyAssignments 因拒绝评分而卸下现有乘员。武士防守 GoToWall 的速度倍率只作用于当次调用。

### 2026-09-12 塔位不等于Tower标签
特殊升级塔可为Untagged且没有Tower组件；当前希腊Knight/Ballista/Fire/Bread资源共同有WorkableBuilding。生成/清旧占用应按真实建筑集合，临时施工需activeScaffolding对inactiveBuilding关联证明，不能仅中心距离或Tower标签。

### 2026-09-12 塔基占用结果三态
Clear可考虑新建，Overlap是清旧正证据，Unknown只能阻止新建而不能授权删除。付款/层级/脚手架关联异常必须保守保护。snapshot只借用当前场景对象身份，inactive建筑须每次验证活动脚手架来源。

### 2026-09-12 同址升级重复塔与原生追击边界
用户授权已升级普通塔的同址删除，但必须有独立completed typed特殊塔见证，不能把视觉footprint碰撞作为删已建塔权限。拆前native下塔并验证slot与层级脱离。追击请求不能在Berserker Attack协程持有drag/bump状态时强切；通过自身scanner自然退出，native合法返回goal到达释放。Ninja只加黎明撤退目标过滤，不隐含新增距离限制。

### 2026-09-12 自动采购的资金与人口口径
主城共享金库是唯一资金源，助手CarriedCoins已入账只表现，采购不可二次扣携币或借玩家钱包。目标=存活职业+该职业所有商店待领工具+本mod在途订单。原生Promote是同步替换，新职业在FX前已注册，无额外虚构转职信用。库存满槽优先等待，不突破工具容量。

### 2026-09-12 拆除中的岗位再分配与HUD资产所有权
原生撤员会同步重新注册并立即分配空岗位，撤完再验证不足以防止自身重入；精确Kingdom同步scope暂缓分配，finally清理，停用确认后立即移除空岗位才能封住deferred Destroy窗口。常驻HUD只改自有纹理/GUIStyle，复用字体只读，游戏数据读取与半秒缓存不改。

### 2026-09-12 面包在途与采购表现所有权
无业Peasant与其他职业区分，面包库存和已吃下但native晋升中的角色不冒充活体数；采购总覆盖三者及未付款订单。已付款离店仅保留演员/店铺占用，不保留预算或再次扣款权。GUI资源字体同名不证明可用于IMGUI，改用已验证GUI.skin字体链并由实际用户画面验收。

## 2026-09-12 自动补货平衡费用
自动采购总费用=2×下单时原生价，原生价独立用于途中变价取消。五职业同一策略；预算/动画/最终扣款用总费，一次原生出货。原生价不写入，手动交易不变。店价上限100对应自动支出上限200。

## 2026-09-12 猫缩放参数
希腊农舍猫CatScaleY由1.2调整为1.25，继续仅改y轴；现有猫读档和新猫同一入口。每农舍4只及作用范围不变。

## 2026-09-13 跟随与交战阵位
整队行军保持native Object跟随，夜守家锚点为墙内，原生Charge到站后锚点为现场station。武士个人位移不拖动静止阵位；原10距离/3秒CD保持，夜超距交nativeGoToWall而非返队攻击。World/layer切换只退休旧登记，当前加载期已写offset的Original不可丢。

## 2026-09-13 剑风顶点的互操作边界
固定13点剑风使用LineRenderer.SetPosition逐点传值；实际2.4 API直接native invoke，避开SetPositions临时Il2CppStructArray→Span路径。玩家ObjectCollectedException证明旧路径发生过包装器失效，不能据此推断所有Unity对象的GC或Griffin网络登记根因。几何只在首次构建时写入，后续攻击继续复用。

## 2026-09-13 显示统计与采购容量分离
人数HUD用独立只读当前岛名册，按真实组件而非池对象名分类；骑士未解析风格不默认中世纪。装备/订单不作为人数，显示不依赖采购配置。实际2.4 Character只在HasWorldAuth注册kingdom名册，客机空表不可解释为零；无权威清旧数并提示不可用，恢复主机重建。

## 2026-09-13 短函数detour崩溃证据的边界

崩溃地址在return之后的填充区不等于已确认根因。必须结合实际进程patch字节、指令边界、寄存器和可取得的trampoline；本次+14误入口执行签名与现场高度一致，但来源仍需单变量证明。普通NRE与致命native异常分开记录。

## 2026-09-13 隐士保护不依赖短getter

敌方独立CurrentEnemyPolicy只对当前隐士本代0/6写4，记录原值并尊重外部接管。失权或上下文暂缺只休眠，不写也不丢Original；可信世界恢复后按开关继续或归还。真实disable/换代由原生恢复默认。短函数钩子从发现层完全撤去。

## 2026-09-13 Critter缩放交还游戏

用户取消草丛兔子等小动物缩放，范围是Critter的1.8登记。删除来源补丁而非持续强写scale=1；新进程缩放注册表从空开始，原生Mover/Prefab重新拥有大小。鹿/猫与人物缩放不属于本项。

## 2026-09-14 鹿的生成密度与补充速率

数量需求分成承载密度和补充间隔，三类季节density×3与实际interval/3临时作用于长Update原调用，不改_targetDensity/_elapsedTime或直接Spawn。原生Ceil和森林宽度使可见鹿不一定精确三倍。失败恢复必须跨到下一调用继续保存原值，调用栈Active与待恢复Pending分离；Mode/authority改变不阻止原调用归还自己输入。

## 2026-09-14 当前世界决定自定义缩放

人物原产风格不决定是否缩放，当前Biome=Greece才应用；客户端亦为视觉使用，不加世界权威门。共享策略保留desired与按轴actual original/written，显式Strip取消请求，世界未知只延后，confirmedforeign/off只归还仍owned值。Movernative并非每帧必归一，暂停也需恢复。缓存模板中性，钱袋基准每实例；币的原生local为swappedprefab/nativecontainer，不能记录已被我们的容器影响的incoming2当native。间接ownership须有父缩放+预期incoming两重证明。

## 2026-09-14 可选便利与世界隔离

三个新开关在所有世界默认off；已有银行和缩放仍只Greek。购买只改善本机受控输入，同店成功回执才续买，不直接扣币或发RPC。植物走世界权威原生生成/移除，不新建存档实体；额外灌木由原生Add事件重新分类，关闭后真实移除且自有恢复责任完成才允许重开。森林只调整后续FadeAndRemove等待参数。


## 2026-09-14 补货按可用实物与银行作用域

库存按当前可用实物，不按付款次数：transport（含 delivered 等待交接）+按Catapult身份去重的queued/实际spoon OilBarrel；buff提供的当前loaded一发也计入，不推算未来弹药。FireTower字段已含loaded，只读_fireJarsActiveNum。旧 owner 引用不抢去重键，交接待定时不把未知库存当作低数。最终扣款前读取真实库存，检查精确 owner、Payable.enabled、原生 CanPay、当前 biome 的油桶池与火塔自身的 jar RPC。

## 2026-09-14 可选弓箭与原生权威

三个archer开关全world默认off，战斗主机原生池/RPC权威，FX纯本地host接受命中事件；输入slider上限并非保证高负载固定箭数。临时MoveNext cadence不污染弩手包baseline；原伤害/火buff保持。关闭仅停止新增，live箭与失败归还责任不会因开关消失。


## 2026-09-14 法杖外观身份与原生语义分离

Cosmetic GUID/choice持久化在FriendlyTrollData JSON扩展，native MaskIndex及战斗字段保持；明确miss与未知legacy禁止读档重抽。Save/GetID只在本次快照内关联owner，绝不将临时ID作为永久身份。关闭不删除选择，只撤自有renderer；客机不能抽奖，注册后的末槽RPC与caught-up门保证消息归当前生命周期。外观资源失败或清理异常保留责任，不重新抽取或误毁native mask。实际保存读档与两机仍需独立实测。


## 2026-09-14 生命周期身份与资源接管

marker组件存在不等于当前职业。选择、有效身份、未完成恢复与操作代次分离，普通隐藏和真实池激活分开；原生启用中的招募是新owner，旧恢复不得迟到覆盖其包。共用SO/数值不能独立证明旧写权，明确Knight接管时退休旧receipt。商店清理按实际对象/世界/槽位阶段确认，尝试动作不代表完成；观察未知必须保留，原生回调前后都复核。风险代码整改和真实玩家闪退归因分别验收。

### 2026-09-15 英雄神器金箭

英雄神器箭为实例外观覆写：复用原生 artemis_bow_arrow 图像，PPU32/pivot(.5,.5)，以原材质 Highlight 金色作 renderer RGB；保留原箭材质，不声称复现原生发光shader。绝不生成 ArtemisArrow 行为组件，不增加追踪/范围伤害。英雄开关及离线门与主功能一致。

### 2026-09-15 英雄显示优先级

英雄显示优先级作为跨职业公共能力。HeroVisualPriority只写MOD自有body/cloth表现的世界z，保留xy、原生actor位置、物理与AI。当前英雄优先候选采用GameLayer参考-.05；不新增全局排序层/材质。未来英雄复用工具，无布料可传null。用户已明确选择英雄优先，允许盖住重叠场景贴图，界面不变。

### 2026-09-15 原创角色动画制作经验

原创英雄动画以原生controller/真实clip时间轴和完整职业生命周期为规格；当前自写6态16帧仅草稿，不作为所有英雄模板。Sprite关键值数、distinct图数、采样率、渲染FPS须区分。当前Unity6000.0.61f1，优先原生状态/当前Sprite映射或离线制作匹配版本Override资源原型，不能假定Editor AnimationUtility可直接用于IL2CPP游戏运行时。


### 2026-09-15 原生动作修订候选（替代此前Speed分类和16帧自主时钟）

当前HeroArcherNativePose仅采样Animator current shortNameHash/normalizedTime，转场也不预取next；Stand/Walk/Run循环、Prepare/Shoot单次clamp。31槽为10/6/6/4/5，其中18张不同图，保持帧有意复用。统一头身像素与固定pivot，不能把每帧bbox贴底抹去腾空。已绘动作按native状态相位均匀采样，不声称精确覆盖所有世界稀疏Sprite关键值时间轴。

未知/Animator停用/非法相位时隐藏自有body/cloth并归还原生，保留对象避免重建；回到支持动作再接管。原生隐藏所有权必须在setter之前登记，以应对写入后抛异常。NotifyRelease不重置姿势时钟。ModPanel和自有驱动只在LateUpdate采样，共用frameCount去重。

长红双飘带为独立动态网格，body atlas没有烘焙整条尾巴；肩锚随对应躯干提升0/1/2像素，并保持整体0.9和英雄显示优先级。离线组合预览只用真实布料核心+合成输入，不是实机证据。

速度包络应有起跑和停步响应，不能仅用瞬时速度驱动而在停下时骤然清空展开力；转向需要同步变换保留的有符号气流。增加拖曳/抬升时还需检查起跑过冲、地面折叠和空气阻尼，不能只看稳定跑步一帧。用同一输入对照节点坐标与组合预览，并分别记录模拟和实机证据。维持有限节点、固定步、有界力和无逐帧分配，避免引入额外全场扫描。

加宽布面会改变地面包络和节点接触分类，即使Chain源码未改，也不能宣称所有动态必然不变。整数像素地面G、中心y≥G+H且半宽≤H时，Round(y−width/2)≥G；额外半像素余量在此场景不必要，可能带来抖动和贴地退步。若改成非整数地面，重新证明。

预览应导出实际Cloth.Create/Tick生成的vertices/colors/triangles，按像素中心栅格化；绘制近似线条或Pillow包含边界的宽线会夸大/误报布面。每quad同色且顶点独立可避免跨面渐变；检查相邻段连通、覆盖和半透明叠色，不只测单个三角形面积。cardinal截面宽不等于屏幕法向宽。

双尾辨识需要检查真实组合图，不能仅由两个Renderer数量推断。此次最终用上方副物理锚保浮起、纯呈现短根桥回接颈环、静态明暗配色区分；不写回模拟点。根桥与颈肩像素共同随原生姿势躯干提升，31槽/脚锚保持。

## 火铳手身份与货架

火铳手为普通可招募职业，独立于英雄左右两席。原生对象仍使用 Archer / ToolBow 与真实 prefabPath；MOD Career GUID 只绑定同一生命周期中的一把枪或一个角色，拾取与掉落在原生长方法边界移交。货架 StockSlot 为0..2，居民持枪和落地枪为-1；被收取、敌人认领或真实掉落撤销货架声明，不通过位置猜测恢复库存。

身份附加档使用稳定存档/战役/挑战/岛上下文、opaque epoch、同次原生保存见证的ID与精确快照。未决历史保留并禁购；原生压缩存档不增加MOD组件。当前岛、跨岛运输和主客同步分别验证。配置关闭只停止表现与能力，不抹掉职业记录。

## 保存身份与所有权

- 英雄付费席位独立于动画、岗位与临时战斗资格。保存上下文使用文件、战役、挑战与原生岛槽位，epoch 保持不透明。原生重建的创建时间不作稳定身份。精确指纹只排除三个顶层游玩计时字段，各生命周期内的实际原生角色记录仍参与匹配。冲突或身份不明时保留席位与历史，暂停重新收费。
- 原生商店 owner 的接口桥须同时验证 ABI、首次 JIT 和原生实际调用。商店对 Menu / Playing 的过渡保留合法当前世界对象，付款与原生退币仍受各自的状态门约束。
- 主银行家是资金权威。助手携币表示收取或交付进度，权威拾取入账一次，回城不重复入账。自动补货在花费前核对实际库存、世界权威与目标 owner，完成后区分已付款履约与尚可撤销的计划。

## 燕返与局部恢复

- 燕返完整资格约束启动。行程存续由身份、配置、世界权威、移动器与死亡等硬失效决定，原生撤退、充能、编队等短暂标志不切断已启动的两段行程。每腿有时限，动画写入只针对本轮原 Animator 与 controller。
- 固定白色残影使用源 Sprite 的实际顶点、UV、三角形和图集 alpha 烘焙，保留 pivot 与 PPU。原生动作的收势走已核实的状态出口。
- 存档恢复分别核对地理位置、战斗阶段、威胁和已出发单位的状态。优先复用原生持久化与运输记录，避免人为构造对象或 NetID。新产生的原生进度需要单独保护。
