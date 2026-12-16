using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
#if ANDROID
using PayableBorder = Il2Cpp.PayableBorder;
#endif

namespace KingdomEnhancedMod;

/// <summary>
/// 长按续买（默认关闭的独立开关）。
///
/// Root 契约（由 operator 接线，本文件只引用不定义）：
///   ModConfig.HoldPurchaseEnabled 为 ConfigEntry&lt;bool&gt;；
///   OptionalQoLScope.IsActive 为当前世界闸门（ModEnabled 加所有明确 world，不硬编码任何世界）；
///   OptionalQoLScope.IsCurrent(Component) 判定对象仍在当前 world 层与 scene；
///   ModPanel.IsShown 为面板可见标记（打开时立即取消本次 hold）；
///   ModPanel.Update 里调用 PatchPlayer_HoldPurchase.Tick()（剪枝与关闭清理，非必需路径）。
///
/// 行为：
/// 1. 开关关闭、scope 非 Active、面板打开时完整原版：不写任何字段、不合成输入、不留状态；
/// 2. 开启时，同一名本地玩家对同一家白名单商店连续按住购买键满 0.6 秒后，
///    Holding 阈值与第一枚金币仍按原版；同一次按住内的后续金币改用缩短后的
///    timeBetweenCoins（原值 1/4，不低于 0.03 秒，且绝不放慢）。未白名单对象只在
///    当前整价 Price ≥ 7 且 Currency 为 Coins 时复用同一节奏加速当前这一笔：
///    不续买、不合成按键、不 arm、不等待补货；每帧重验对象/实例/层/Price/Currency，
///    读异常不加速，交易结束或取消后本次 hold 立即结束。加速本身不检查钱包能否
///    付清整价，部分金币已投入时余额不足仍是合法的当笔；
/// 3. 一次原生交易完整结束且确认为成功后，只要按键仍未松开、仍是同一家店、店仍可付款且
///    付得起，就在随后的 None 阶段把本次 UpdatePayState 的 payKeyDown 合成为 true，
///    让原生 None 分支自己再次进入 Holding；金币与扣款全部走原生路径；
/// 4. 成功证明分两条路（2.4 反汇编核对 native-disassembly.txt）：
///    主机/离线由 TransactionComplete 直接调用 PerformPay；
///    客机由 TransactionComplete 写 forceBlockPayment 后等 RPC，回包时 RecvPay 才调用
///    PerformPay（拒绝只清 forceBlockPayment 并退款，绝不 PerformPay）。
///    两者都用 Payable.PerformPay 的 Postfix 记成功回执；客机 Completed 转 None 只是本地
///    投币完成，此时进入等待态，不合成、不加速，直到回执或拒绝；
/// 5. 松开、面板打开、暂停或菜单停帧、换店、选到别店（等待期选中变 null 属正常，保留
///    sameShop 身份）、走出 Mod 连续 hold 的保守有限空间（issue #173：邻扫描条件
///    abs(payPoint−playerX)−playerPayDistance ≥ 0.5 即结束，见 ShopReachVerdict；这不是
///    原生完整 center/entry 选择范围，是 Mod 侧对连续 hold 的空间上限）、等待超时、钱不足、
///    货架满（非 Baker 识别类）、关闭开关、换 world/layer/scene 都会结束这次 hold，
///    必须重新按下才会对新店续买。
///    issue #158：单帧长卡顿（自动存档/GC，本帧 unscaled 时长覆盖间隔大半且未超
///    StallAbsoluteMaxSeconds）不算停帧，按住中的会话继续接续下一轮。
/// 6. 蜜酒塔/面包店（Baker 与 PayableShop 同 GO，货架制）例外：交易成功后若仅因货架满
///    （CanPay/CanSelect 假）或原生尚未重新选中而无法续买，会话保留在等待态
///    （WaitingForStock），等乞丐吃掉架上酒腾格；等待期每帧只用"容忍丢选"的变体做
///    继续等待/立即结束分类（selected 为 null 属正常），补货后由原生重选、下一帧未修改的
///    CanEnterHolding 全谓词成立才合成按键。等待上限 StockWaitCapSeconds（常量，不开配置项）；
///    换店/走远/被占/动作态变/店失效/钱不足/超时都会立即结束。等待期间绝不合成：
///    原生 None+payKeyDown 在 CanPay 假时会走掉地币分支。
///    issue #158：非 Baker 识别类在 armed 续买窗口获得 ReentryGraceSeconds 重入宽限，
///    仅覆盖"未售罄（CanPay 真）且仅差选中闪断/CanSelect 瞬态"的形态；售罄仍立即结束；
///    宽限期限对"继续等待"与"恢复注入"两条路统一生效（issue #168：恢复不得绕过上限）。
///    issue #168：续买注入帧的合法终态是 Holding/Transaction/Completed（长帧下原生一次
///    调用可走完多态，1 金币店直达 Completed）；注入帧的 Completed 不是 PerformPay 收据，
///    不 arm、不重发付款，履约仍由后续原生调用链负责。
/// 7. 诊断（默认输出，无新配置项）：每次白名单命中记一行 bind（分支/价格/priceIncrease/
///    类型短码），等待与恢复各记一行实测时长，drop 记一行聚合（原因/笔数/等待时长）；
///    每个会话最多 6 行，超出的过渡行被丢弃，drop 行始终保留一个名额。
///
/// 明确不做：不直接调用 TransactionComplete 或 PerformPay、不改钱包余额、不自己生成金币、
/// 不改价格、不改 keyDownThreshold、不改 timeBeforeTransaction 与 timeToReachIndicator
/// （金币必须真实飞到槽位，落槽等待由 DroppableCurrency.MoveTimeUntilNearTarget 决定）、
/// 不碰 ByteBuffer 与 forceBlockPayment（只读它判断客机是否仍在等待回包）。
/// 只处理本地输入：hasLocalAuthority 为 true 且 TunnelInput 为 false 的 player，
/// 远端玩家（客机托管输入）一概不接管。
///
/// 白名单按 PayableShop 的 GameObject tag 判定（tag 名与 PayableShop.GetShopTag 一致，
/// PayableShop.Pay 也按这些 tag 记统计）：ShopBow、ShopHammer、ShopScythe、ShopForge
/// （铁剑铺=Castle7 解锁的库存制 PayableShop，CanPay 满架即停与弓铺同构；2026-09-23
/// 用户要求纳入快速购买）、ShopNinjaLeft、ShopNinjaRight、ShopPikeLeft、ShopPikeRight、
/// LeftShieldShop、RightShieldShop，以及各自已定义 tag 的版本中的 ShopJavelin、ShopArtisan
/// （埃及 6 金币卷轴铺）；面包店按同一 GameObject 上的 Baker 组件识别
/// （沿用 AutoRestockCounts.ClassifyShop 的既有识别法）。额外开放 PayableWorkshopBarrel，
/// 同 GO FireTower 精确拥有的 PayableComponent，以及 MusketeerShop 当前静态
/// _payable/_owner/同 GO/当前层精确匹配的 4 金币火枪店，以及仍有待购零件的 Wharf；这些分支每次加速/续买/回执均
/// 重验，禁止资格缓存串用。外墙骑士出征旗按 PayableBorder 类型识别，续买由原生 CanPay 控制。
/// ChangeRuler、ChangeItem、Workshop、祭坛、换坐骑、洞穴熔炉
/// PayableForge（炸弹/护甲，非 PayableShop）等不续买；其中当前 Price ≥ 7 Coins 的只按
/// 上述单次规则加速当前一笔。
///
/// 2.1.0 源与 interop API 核对（actual-api.json / Player.cs / Payable.cs / PayableShop.cs）：
///   Player.UpdatePayState(bool,bool,bool)：存在（token 100675566）。
///   Payable.PerformPay()：存在（token 100674502，反汇编 0x667d30，448 字节）。
///   Player._payState / _payTimer / timeBetweenCoins / selectedPayable / coins /
///   hasLocalAuthority / TunnelInput / actionState：全部存在，interop 可读写。
///   PayState 取值：None=0, Holding=1, Transaction=2, Completed=3, Cancelling=7（私有枚举，按数值比较）。
///   Payable.CanPay(Player) / CanSelect(Player) / PlayerPayPoint() / Price / Currency /
///   interactingPlayer / playerPayDistance / forceBlockPayment(+0x100)：公开成员，直接访问。
///   issue #173：PayableManager.GetClosestPayable(float,float,Player)→Payable 公开可调
///   （2.4 interop 实测反射核验；原生 0x7b5788）。查询只读选择：不 Select、不写
///   selectedPayable、无付款副作用；仅 fast retention 不成立时的 entry 资格对照使用。
///   本文件不改 Player.AddCurrencyToSelectedPayable，也不碰 DroppableCurrency 字段。
/// </summary>
[HarmonyPatch(typeof(Player))]
public static class PatchPlayer_HoldPurchase
{
    /// <summary>连续按住多久之后才允许加速与续买合成。</summary>
    internal const float HoldSeconds = 0.6f;
    /// <summary>加速后的金币间隔相对原值的比例。</summary>
    internal const float CoinIntervalFraction = 0.25f;
    /// <summary>加速下限，同时保证绝不把原值改慢（原值更小则原样保留）。</summary>
    internal const float MinCoinInterval = 0.03f;
    /// <summary>
    /// 未白名单对象只做当笔加速的最低整价（金币）。低于它保持原版节奏；
    /// 白名单仍然走原有续买语义，不受该阈值影响。
    /// </summary>
    internal const int SingleAccelerationMinPrice = 7;
    /// <summary>本地帧间隔超过该秒数视为暂停/菜单/读档停帧，结束本次 hold。</summary>
    internal const float StallSeconds = 0.5f;
    /// <summary>
    /// 0.5 格，三个原生同值角色共用（issue #173）：retention fast-path 的 d≤0.5、
    /// fallback 查询 range=0.5、以及 Mod 连续 hold 有限空间的减法上限
    /// d−playerPayDistance&lt;0.5（借自原生邻扫描候选关系，非完整 center/entry 范围）。
    /// </summary>
    internal const float PayRangeLimit = 0.5f;
    /// <summary>客机等待 RPC 回包的上限，超时结束本次 hold（不无限等待）。</summary>
    internal const float AwaitReceiptSeconds = 5f;
    /// <summary>
    /// Baker 识别类（货架制）等待补货的上限：覆盖 25-60 秒一格的现实节奏加余量；
    /// 实机 wait→resume 实测间隔回标前保持常量，不开用户配置项。
    /// </summary>
    internal const float StockWaitCapSeconds = 90f;
    /// <summary>
    /// issue #158：非 Baker 分支 armed 会话的重入宽限上限。真实的重选瞬态是一帧（原生
    /// None 态每帧刷新选中），上限只覆盖多帧抖动；售罄（CanPay 假）不属宽限，立即停。
    /// </summary>
    internal const float ReentryGraceSeconds = 1.5f;
    /// <summary>
    /// issue #158：停帧间隔的绝对上限。超过它的间隔即使帧证据成立也按停帧结束——
    /// 失焦/读档级停顿不区分于长卡顿，作为有界故障保护接受。
    /// </summary>
    internal const float StallAbsoluteMaxSeconds = 5f;
    /// <summary>每个会话的诊断行上限（bind/等待/drop 共享；drop 行保留最后一个名额）。</summary>
    private const int SessionNoteBudget = 6;
    /// <summary>字段归还退避：基数与上限，无限重试但不打爆帧。</summary>
    internal const float RestoreBackoffBase = 0.25f;
    internal const float RestoreBackoffMax = 5f;
    private const int NoteBudget = 8;

    private const int StateNone = 0;
    private const int StateHolding = 1;
    private const int StateTransaction = 2;
    private const int StateCompleted = 3;
    private const int StateCancelling = 7;

    /// <summary>Player.ActionState 数值（Walk=0, Run=1, Stand=2, Eat=3, Spit=4, Rear=5, ManualAttack=6, Transformed=7, Immobile=8, Glide=9）。</summary>
    private const int ActionStateRun = 1;
    private const int ActionStateTransformed = 7;

    /// <summary>白名单商店的 GameObject tag，名字取自 PayableShop.GetShopTag。</summary>
    private static readonly string[] GoodsShopTags =
    {
        "ShopBow", "ShopHammer", "ShopScythe", "ShopForge",
        "ShopNinjaLeft", "ShopNinjaRight",
        "ShopPikeLeft", "ShopPikeRight",
        "LeftShieldShop", "RightShieldShop"
    };
    private static readonly string[] OptionalGoodsShopTags = { "ShopJavelin", "ShopArtisan" };
    private static readonly bool[] OptionalGoodsShopTagUnsupported = new bool[OptionalGoodsShopTags.Length];

    internal static void ResetOptionalTagSupportForTest()
        => Array.Clear(OptionalGoodsShopTagUnsupported, 0, OptionalGoodsShopTagUnsupported.Length);

    /// <summary>
    /// 一次连续按住的状态。键为 player.Pointer，身份同时记录 player/world/layer/scene/商店，
    /// 不共享计时器、不跨世界复用。
    /// </summary>
    internal sealed class Session
    {
        internal Player Player;
        internal IntPtr PlayerPtr;
        /// <summary>player GameObject 实例身份（0 表示读取失败，此时只按 Pointer 判）。</summary>
        internal int PlayerInstanceId;
        internal Context Scope;
        internal Payable Shop;
        internal IntPtr ShopPtr;
        internal int ShopInstanceId;
        internal bool ShopIsGoods;
        /// <summary>白名单命中分支是 Baker（蜜酒塔/面包店货架制）：唯一享受等待补货的识别类。</summary>
        internal bool GoodsViaBaker;
        /// <summary>会话正在等待补货（Baker 类）：不合成、不加速，等原生重选后次帧续买。</summary>
        internal bool WaitingForStock;
        /// <summary>issue #158：本会话已记过一次 hitch-continue 诊断（每会话只记首例）。</summary>
        internal bool HitchNoted;
        /// <summary>本次等待的起点（unscaledTime）。</summary>
        internal float WaitSince;
        /// <summary>已结束的等待累计时长（秒），供 drop 行聚合。</summary>
        internal float WaitedTotal;
        /// <summary>等待轮数。</summary>
        internal int WaitEpisodes;
        /// <summary>本会话已确认的成功购买笔数（主机同步路径与客机回包各计一次）。</summary>
        internal int Receipts;
        /// <summary>本会话已输出的诊断行数（≤SessionNoteBudget）。</summary>
        internal int Notes;
        internal bool RecheckAmmoGoods;
        internal IntPtr AmmoOwnerPtr;
        /// <summary>
        /// 非白名单对象：只允许当前这笔原生交易使用加速节奏；不续买、不合成、不等待。
        /// 身份仍是 Bind 捕获的同一 Payable，资格每帧按当前 Price/Currency 重验。
        /// </summary>
        internal bool SingleAcceleration;
        /// <summary>本会话已经写入过加速节奏。资格一旦失效立即结束本次 hold，绝不回退后重开。</summary>
        internal bool SingleAccelerated;
        internal float HeldElapsed;
        internal float LastUnscaledTime;
        internal bool ContinuationArmed;
        /// <summary>本帧正处于原生 Completed 分支（主机 PerformPay 只可能在这一窗口内命中）。</summary>
        internal bool Submitting;
        /// <summary>客机已提交、等待 RPC 回包：保留 sameShop 身份，不合成、不加速。</summary>
        internal bool AwaitingReceipt;
        internal float AwaitDeadline;
        /// <summary>PerformPay 成功回执（主机同步、客机回包）。</summary>
        internal bool SuccessReceipt;
        internal bool HasPendingRestore;
        internal bool IsQueued;
        internal float PendingOriginal;
        internal float PendingApplied;
        internal int RestoreAttempts;
        internal float NextRestoreAttempt;
        /// <summary>issue #173：首次 reach/entry 拒绝的同帧几何快照（只捕获一次，drop 行复用；
        /// 绝不在 drop 时重读冒充当时值，后续拒绝不覆盖首例）。</summary>
        internal bool HasReachSnap;
        internal float SnapUnscaledTime;
        internal bool SnapAtEntry;
        internal float SnapPlayerX;
        internal float SnapPayPoint;
        internal float SnapDistance;
        internal float SnapPayDistance;
        internal float SnapMargin;
        internal int SnapPayState;
        internal bool SnapSelectedSame;
        internal bool SnapSelectedNull;
        internal bool SnapFastRetention;
        /// <summary>entry fallback 查询结果：0=未查询 1=同店 2=别店 3=null 4=读取异常。</summary>
        internal byte SnapFallback;
        /// <summary>读取异常类型或非法数值描述（与真实空间越界可区分）。</summary>
        internal string SnapFault;
        /// <summary>issue #173：bind/首笔回执几何行各只记一次。</summary>
        internal bool GeoBindNoted;
        internal bool GeoReceiptNoted;
    }

    /// <summary>world 指针加 gameLayer 指针加 scene handle 的联合身份。</summary>
    internal readonly struct Context : IEquatable<Context>
    {
        private readonly IntPtr _worldPtr;
        private readonly IntPtr _layerPtr;
        private readonly int _sceneHandle;

        private Context(IntPtr worldPtr, IntPtr layerPtr, int sceneHandle)
        {
            _worldPtr = worldPtr;
            _layerPtr = layerPtr;
            _sceneHandle = sceneHandle;
        }

        internal static bool TryCapture(Component component, out Context context)
        {
            context = default;
            try
            {
#if IL2CPP
                if (!Il2CppFastRead.IsLive(component)) return false;
                if (Il2CppFastRead.ComponentGameObjectObjectPtr(component) == IntPtr.Zero) return false;
                Managers managers = Il2CppFastRead.ManagersInst();
                World world = Il2CppFastRead.IsLive(managers) ? managers.world : null;
                Transform layer = Il2CppFastRead.IsLive(world) ? world.gameLayer : null;
                if (!Il2CppFastRead.ComponentIsInLayer(component, layer)) return false;
                context = new Context(world.Pointer, layer.Pointer, Il2CppFastRead.ComponentSceneHandle(component));
#else
                if (component == null) return false;
                GameObject go = component.gameObject;
                if (go == null) return false;
                Managers managers = Managers.Inst;
                World world = managers != null ? managers.world : null;
                Transform layer = world != null ? world.gameLayer : null;
                if (layer == null) return false;
                Transform self = component.transform;
                if (self == null || !self.IsChildOf(layer)) return false;
                context = new Context(world.Pointer, layer.Pointer, go.scene.handle);
#endif
                return true;
            }
            catch
            {
                context = default;
                return false;
            }
        }

        public bool Equals(Context other)
            => _worldPtr == other._worldPtr && _layerPtr == other._layerPtr
                && _sceneHandle == other._sceneHandle;

        public override bool Equals(object obj) => obj is Context other && Equals(other);

        public override int GetHashCode()
            => _sceneHandle * 397 ^ _worldPtr.GetHashCode() ^ _layerPtr.GetHashCode();
    }

    /// <summary>单次原生调用内的局部凭据，按值传给 Postfix/Finalizer，不产生堆分配。</summary>
    internal struct FrameReceipt
    {
        internal Session Session;
        internal int StateBefore;
        internal bool Injected;
        internal bool Overrode;
        internal float OriginalInterval;
        internal float AppliedInterval;
    }

    private static readonly Dictionary<IntPtr, Session> _sessions = new Dictionary<IntPtr, Session>(4);
    private static readonly List<IntPtr> _scratchKeys = new List<IntPtr>(4);
    private static readonly List<Session> _scratchSessions = new List<Session>(4);
    private static readonly List<Session> _restoreQueue = new List<Session>(4);
    private static int _notes;
    private static bool _injectionFaultLogged;
    private static bool _hostReceiptMissLogged;
    private static bool _denialLogged;
    private static bool _restoreRetryLogged;

    /// <summary>当前挂着的 hold 会话数（测试与诊断用）。</summary>
    internal static int ActiveSessionCount => _sessions.Count;

    /// <summary>待归还的字段 receipt 数（测试与诊断用）。</summary>
    internal static int PendingRestoreCount => _restoreQueue.Count;

    // ------------------------------------------------------------------ hooks

    [HarmonyPatch(typeof(Player), "UpdatePayState")]
    [HarmonyPrefix]
    private static void UpdatePayState_Prefix(Player __instance, bool __0, ref bool __1,
        out FrameReceipt __state)
        => BeforePayUpdate(__instance, __0, ref __1, out __state);

    [HarmonyPatch(typeof(Player), "UpdatePayState")]
    [HarmonyPostfix]
    private static void UpdatePayState_Postfix(Player __instance, bool __0, FrameReceipt __state)
        => AfterPayUpdate(__instance, __0, __state);

    [HarmonyPatch(typeof(Player), "UpdatePayState")]
    [HarmonyFinalizer]
    private static void UpdatePayState_Finalizer(Exception __exception, Player __instance,
        FrameReceipt __state)
        => FinishPayUpdate(__instance, __exception, __state);

    [HarmonyPatch(typeof(Payable), "PerformPay")]
    [HarmonyPostfix]
    private static void PerformPay_Postfix(Payable __instance)
        => OnPerformPay(__instance);

    // ------------------------------------------------------------- heartbeat

    /// <summary>
    /// 由 root 在 ModPanel.Update 调用：面板打开、开关关闭、离开世界、停帧时丢弃全部会话并
    /// 归还字段，重试失败的字段归还 receipt，剪掉已销毁、已不在当前层或等待超时的 player。
    /// 核心行为不依赖 Tick：钩子自身每帧也做同样的判定。
    /// </summary>
    internal static void Tick()
    {
        try
        {
            // receipt 重试与开关/世界状态无关：只要写过字段就必须能归还，直到写回成功、
            // 原值已恢复或对象确已销毁。
            for (int i = _restoreQueue.Count - 1; i >= 0; i--)
            {
                Session queued = _restoreQueue[i];
                if (!RetryPendingRestore(queued)) continue;
                queued.IsQueued = false;
                _restoreQueue.RemoveAt(i);
            }

            if (ModPanel.IsShown || !FeatureOn() || !OptionalQoLScope.IsActive
#if BIE && IL2CPP && !ANDROID
                || FrameWorldContext.TimeScale <= 0f)
#elif IL2CPP
                || Il2CppFastRead.TimeScale() <= 0f)
#else
                || Time.timeScale <= 0f)
#endif
            {
                ResetAll(GateReason());
                return;
            }

            _scratchKeys.Clear();
            foreach (KeyValuePair<IntPtr, Session> pair in _sessions)
            {
                Session session = pair.Value;
                if (!SessionUsable(pair.Key, session)
                    || !AmmoGoodsStillValid(session)
                    // A bound single-acceleration session is pruned by the same live
                    // object/instance/scope/Price/Currency identity the frame hook uses.
                    // Before Bind (Shop still null) the session is left alone.
#if IL2CPP
                    || (session.SingleAcceleration && Il2CppFastRead.IsLive(session.Shop)
                        && !SingleAccelerationEligible(session))
#else
                    || (session.SingleAcceleration && session.Shop != null
                        && !SingleAccelerationEligible(session))
#endif
#if BIE && IL2CPP && !ANDROID
                    || (session.AwaitingReceipt && FrameWorldContext.UnscaledTime > session.AwaitDeadline))
#elif IL2CPP
                    || (session.AwaitingReceipt && Il2CppFastRead.UnscaledTimeNow() > session.AwaitDeadline))
#else
                    || (session.AwaitingReceipt && Time.unscaledTime > session.AwaitDeadline))
#endif
                    _scratchKeys.Add(pair.Key);
            }
            for (int i = 0; i < _scratchKeys.Count; i++)
            {
                if (_sessions.TryGetValue(_scratchKeys[i], out Session stale)) Drop(stale, "tick");
            }
        }
        catch (Exception e)
        {
            Note("tick", e);
        }
    }

    /// <summary>丢弃全部本地会话（面板打开、开关关闭、离开世界、停帧、退出清理）。</summary>
    internal static void ResetAll(string reason = "reset")
    {
        if (_sessions.Count == 0) return;
        _scratchKeys.Clear();
        foreach (KeyValuePair<IntPtr, Session> pair in _sessions) _scratchKeys.Add(pair.Key);
        for (int i = 0; i < _scratchKeys.Count; i++)
        {
            if (_sessions.TryGetValue(_scratchKeys[i], out Session session)) Drop(session, reason);
        }
    }

    /// <summary>闸门（面板/开关/世界/停帧）挡下会话时的结束原因，与 UpdatePayState 门判定一致。</summary>
    private static string GateReason()
        => ModPanel.IsShown ? "panel"
            : (!FeatureOn() ? "disabled"
                : (OptionalQoLScope.IsActive ? "pause" : "scope"));

    // ------------------------------------------------------------------ logic

    internal static void BeforePayUpdate(Player player, bool payKey, ref bool payKeyDown,
        out FrameReceipt receipt)
    {
        receipt = default;
        try
        {
            if (player == null) return;

            if (ModPanel.IsShown || !FeatureOn() || !OptionalQoLScope.IsActive)
            {
                DropFor(player, GateReason());
                return;
            }
            if (!player.hasLocalAuthority || player.TunnelInput)
            {
                DropFor(player, "remote");
                return;
            }
#if IL2CPP
            if (Il2CppFastRead.TimeScale() <= 0f)
#else
            if (Time.timeScale <= 0f)
#endif
            {
                DropFor(player, "pause");
                return;
            }

            if (!payKey && _sessions.Count == 0) return;

            Context context;
            if (!Context.TryCapture(player, out context) || !OptionalQoLScope.IsCurrent(player))
            {
                DropFor(player, "context");
                return;
            }

            int state = ReadState(player);
            receipt.StateBefore = state;

            Session session = Find(player);
            if (session != null && !session.Scope.Equals(context))
            {
                Drop(session, "context");
                session = null;
            }

#if IL2CPP
            float now = Il2CppFastRead.UnscaledTimeNow();
#else
            float now = Time.unscaledTime;
#endif
            if (session != null && session.LastUnscaledTime > 0f
                && now - session.LastUnscaledTime > StallSeconds)
            {
                // 暂停、菜单、读档等停帧期间钩子不再被调用：恢复调用即结束本次 hold。
                // issue #158：单帧长卡顿（自动存档/GC）期间钩子每帧连续，本帧自身的
                // unscaled 时长覆盖整个间隔——这是卡顿与停帧的唯一帧级判别证据
                // （Time.deltaTime 被 maximumDeltaTime 截断，不能用作判据）。只有该形态
                // 保持本次 hold；间隔超过绝对上限时无条件结束。
                float gap = now - session.LastUnscaledTime;
                if (gap > StallAbsoluteMaxSeconds || !HitchEvidence(gap, session))
                {
                    Drop(session, "stall");
                    session = null;
                }
            }

            if (!payKey)
            {
                if (session != null) Drop(session, "release");
                return;
            }

            if (session == null)
            {
                if (!payKeyDown) return; // 只有真实按下才开始一次 hold，合成按下不会自我续期
                session = Create(player, context, now);
            }

#if IL2CPP
            float delta = Il2CppFastRead.DeltaTime();
#else
            float delta = Time.deltaTime;
#endif
            if (delta > 0f && float.IsFinite(delta)) session.HeldElapsed += delta;
            session.LastUnscaledTime = now;
            receipt.Session = session;

            if (!AmmoGoodsStillValid(session))
            {
                Drop(session, "goods-invalid"); receipt.Session = null; return;
            }

            // 客机等待回包：保留 sameShop 身份，不合成、不加速；成功、拒绝与超时在这里定论。
            if (session.AwaitingReceipt)
            {
                if (session.SuccessReceipt)
                {
                    session.SuccessReceipt = false;
                    session.AwaitingReceipt = false;
                    session.ContinuationArmed = true;
                    session.Receipts++;
                    NoteFirstReceiptGeo(session);
                }
                else if (!ShopAlive(session) || now > session.AwaitDeadline)
                {
                    Drop(session, "receipt-lost");
                    receipt.Session = null;
                    return;
                }
                else
                {
                    // issue #173：等待回包只用有限空间门。不用普通 closest 查询否决等待：
                    // forceBlock 期间 CanSelect=false，原生查询天然排除本店，null/别店不是
                    // 离开或拒绝的证据；超时仍由 AwaitDeadline 负责。
                    ReachVerdict reach = ShopReachVerdict(session, player, out float payPoint,
                        out float playerX, out float distance, out float payDistance,
                        out string reachFault);
                    if (reach != ReachVerdict.InReach)
                    {
                        CaptureReachSnap(session, player, payPoint, playerX, distance, payDistance,
                            false, FallbackNotQueried, reachFault);
                        Drop(session, reach == ReachVerdict.OutOfReach ? "receipt-lost"
                            : reach == ReachVerdict.ReadFault ? "reach-fault" : "reach-invalid");
                        receipt.Session = null;
                        return;
                    }
                    if (TryReadForceBlock(session.Shop, out bool blocked) && !blocked)
                    {
                        // 回包已解除 forceBlockPayment 却没有成功回执：原生走的是拒绝加退款分支，
                        // 不重试、不续买，结束本次 hold 要求重新按下。
                        if (!_denialLogged)
                        {
                            _denialLogged = true;
                            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                                "[HoldPurchase] client payment was denied (forceBlockPayment cleared without PerformPay), hold dropped");
                        }
                        Drop(session, "client-denied");
                        receipt.Session = null;
                        return;
                    }
                }
                return;
            }

            string keepReason = KeepBoundShopReason(session, player);
            if (keepReason != null)
            {
                Drop(session, keepReason);
                receipt.Session = null;
                return;
            }
            if (!AmmoGoodsStillValid(session))
            {
                Drop(session, "goods-invalid"); receipt.Session = null; return;
            }

            if (state == StateCompleted && session.Shop != null
                && SameShop(session, player.selectedPayable))
            {
                // 主机 PerformPay 只会在本帧的原生 Completed 分支内同步发生，
                // 该窗口之外到达的 PerformPay 属于银行补货或别的交易。
                session.Submitting = true;
            }

            if (state == StateNone && !payKeyDown && session.ContinuationArmed
                && session.HeldElapsed >= HoldSeconds)
            {
                // issue #168：宽限期限约束"继续等待"与"恢复注入"两条路（原先只在等待分支
                // 检查，恢复的快分支可绕过上限）。等待中的会话超期一律按超时结束；
                // Baker 维持独立的 90 秒货架上限，售罄/缺钱/走远/切店等硬门不变。
                if (session.WaitingForStock)
                {
                    float activeCap = session.GoodsViaBaker
                        ? StockWaitCapSeconds : ReentryGraceSeconds;
                    if (now - session.WaitSince > activeCap)
                    {
                        float waited = now - session.WaitSince;
                        session.WaitedTotal += waited;
                        session.WaitingForStock = false;
                        TransitionNote(session, "wait-timeout: waited=" + waited.ToString("0.00")
                            + "s cap=" + activeCap.ToString("0.0") + "s");
                        Drop(session, session.GoodsViaBaker ? "no-stock-timeout" : "reentry-timeout");
                        receipt.Session = null;
                        return;
                    }
                }
                // 合成前置 = 未修改的 CanEnterHolding 全谓词（selected==shop 必须成立）：
                // 等待补货恢复后由原生重选选中本店，次帧才在这里合成。
                if (session.Shop != null && session.ShopIsGoods
                    && CanEnterHolding(player, session))
                {
                    ResumeFromStockWait(session, now);
                    payKeyDown = true;
                    session.ContinuationArmed = false;
                    receipt.Injected = true;
                }
                else
                {
                    WaitOutcome wait = MaintainStockWait(session, player, now);
                    if (wait == WaitOutcome.Dropped)
                    {
                        receipt.Session = null;
                        return;
                    }
                    if (wait == WaitOutcome.NotEligible)
                    {
                        // 钱不足、占用、店失效、走远、动作态或非 Baker 店：结束本次 hold，
                        // 要求重新按下（原因按 CanEnterHolding 的谓词逐条归类）。
                        Drop(session, ClassifyImmediateDrop(session, player, out _, out _) ?? "stock-no-wait");
                        receipt.Session = null;
                        return;
                    }
                    // 等待补货中：本帧不合成、不 Drop，保持 ContinuationArmed。
                }
            }

            bool inCoinFlow = state == StateHolding || state == StateTransaction;

            if (session.SingleAcceleration && inCoinFlow
                && session.HeldElapsed >= HoldSeconds)
            {
                // 非白名单对象只加速当前这笔原生交易。资格按当前对象/实例/层/Price/Currency
                // 每帧重验，绝不调用 CanEnterHolding 的钱包整价门：部分金币已投入后钱包
                // 不足整价仍是合法的当笔付款。读异常一律不加速。
                if (!SingleAccelerationEligible(session))
                {
                    if (session.SingleAccelerated)
                    {
                        Drop(session, "single-invalid");
                        receipt.Session = null;
                        return;
                    }
                }
                else if (HasPendingRestoreFor(player))
                {
                    // 与白名单分支同一条所有权规则：先归还旧 receipt，绝不叠加缩短。
                    RetryPendingFor(player);
                }
                else
                {
                    OverrideCoinInterval(session, player, ref receipt);
                    if (receipt.Overrode) session.SingleAccelerated = true;
                }
            }

            if (session.ShopIsGoods && inCoinFlow && session.HeldElapsed >= HoldSeconds)
            {
                if (HasPendingRestoreFor(player))
                {
                    // 同一 player 还有未归还的 owned 字段凭据（本会话的，或松手丢弃后进入重试
                    // 队列的旧会话的）：先尝试归还，失败则旧 receipt 原样保留；本轮绝不写入——
                    // 绝不把残留的临时值重新当基线再缩一次（0.1 不能变成 0.03 叠加）。
                    RetryPendingFor(player);
                }
                else
                {
                    OverrideCoinInterval(session, player, ref receipt);
                }
            }
        }
        catch (Exception e)
        {
            if (!receipt.Overrode) receipt.Session = null;
            DropFor(player, "fault");
            Note("prefix", e);
        }
    }

    internal static void AfterPayUpdate(Player player, bool payKey, FrameReceipt receipt)
    {
        try
        {
            Session session = receipt.Session;
            if (session != null) session.Submitting = false;
            if (receipt.Overrode) ReturnInterval(player, receipt);

            if (session == null || player == null || !TryGetActive(session, player)) return;

            int after = ReadState(player);

            if (session.SingleAcceleration
                && (after == StateCompleted || after == StateCancelling
                    || receipt.StateBefore == StateCompleted || receipt.StateBefore == StateCancelling
                    || (after == StateNone && receipt.StateBefore != StateNone)))
            {
                // 单笔加速绑定当前这笔交易：付款完成或取消后立刻结束本次 hold，
                // 即使同一对象随后升级/改价，也必须重新按下才有新阶段。
                Drop(session, "single-complete");
                return;
            }

            if (receipt.Injected)
            {
                // issue #168：一次原生调用可在长帧里合法走完 None→Holding→Transaction
                // （2.4 ARM 0x7da27c–0x7da390 之间无返回）；便宜 1 金币店在注入帧即可
                // 凑满浮动金币直达 Completed（AddCurrencyToSelectedPayable @0x7dbff4 在
                // 数量达标时置 3）。终态属于"成功进入原生付款流程"的合法状态集即通过；
                // 只有 None（掉了地币）与 Cancelling（注入即取消）才是注入失败。
                // 注入帧的 Completed 不是 PerformPay 收据：不 arm、不造 SuccessReceipt、
                // 不重发付款——履约仍由后续原生 Completed→TransactionComplete→PerformPay→
                // None 链负责（装填门要求 StateBefore==Completed，天然不在此帧触发）。
                if (after != StateHolding && after != StateTransaction && after != StateCompleted)
                {
                    // 合成的按下没能进入原生付款流程：原生可能落到了掉地币分支，立即结束
                    // 本次 hold 并留一次告警；绝不在同一 hold 里重试。
                    if (!_injectionFaultLogged)
                    {
                        _injectionFaultLogged = true;
                        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                            "[HoldPurchase] synthetic payKeyDown did not enter the pay flow (state="
                            + after + "), hold session dropped");
                    }
                    Drop(session, "injection-fault");
                    return;
                }
            }

            if (session.Shop == null && after != StateNone)
                Bind(session, player.selectedPayable);

            if (!AmmoGoodsStillValid(session)) { Drop(session, "goods-invalid"); return; }

            if (!ShopSelectionAcceptable(session, player))
            {
                Drop(session, "switched-shop");
                return;
            }

            if (after == StateCancelling || receipt.StateBefore == StateCancelling)
                session.ContinuationArmed = false;

            if (receipt.StateBefore == StateCompleted && after == StateNone && payKey
                && session.Shop != null && session.ShopIsGoods)
            {
                // 原生成功交易完整结束（Completed 转 None 即 TransactionComplete 已执行）。
                if (session.SuccessReceipt)
                {
                    session.SuccessReceipt = false;
                    session.AwaitingReceipt = false;
                    session.ContinuationArmed = true;
                    session.Receipts++;
                    NoteFirstReceiptGeo(session);
                }
                else if (NetworkBigBoss.HasWorldAuth)
                {
                    // 主机/离线：Completed 转 None 只可能来自 TransactionComplete，其内部直接
                    // 调用 PerformPay，必然成功；回执缺失只说明副本没命中，记一次并继续。
                    if (!_hostReceiptMissLogged)
                    {
                        _hostReceiptMissLogged = true;
                        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                            "[HoldPurchase] host PerformPay receipt missing, continuing on the native success path");
                    }
                    session.ContinuationArmed = true;
                    session.Receipts++;
                    NoteFirstReceiptGeo(session);
                }
                else if (TryReadForceBlock(session.Shop, out bool blocked) && blocked)
                {
                    // 客机：本地投币完成，但购买成功与否要等 RPC 回包。
                    session.AwaitingReceipt = true;
                    session.AwaitDeadline = Time.unscaledTime + AwaitReceiptSeconds;
                    session.ContinuationArmed = false;
                }
                else
                {
                    session.AwaitingReceipt = false;
                    session.ContinuationArmed = false;
                }
            }
        }
        catch (Exception e)
        {
            if (receipt.Overrode) ReturnInterval(player, receipt);
            DropFor(player, "fault");
            Note("postfix", e);
        }
    }

    /// <summary>
    /// Finalizer 会被 driver 每帧调用（正常成功也调用，exception 为 null）：
    /// 无条件归还本帧 owned 字段并关闭 Submitting 窗口；只有原生真的抛异常时才丢弃会话，
    /// 正常成功路径不得清掉 Postfix 刚建立的状态（续买窗口、等待标志、已 arm 的会话）。
    /// </summary>
    internal static void FinishPayUpdate(Player player, Exception exception, FrameReceipt receipt)
    {
        try
        {
            Session session = receipt.Session;
            if (session != null) session.Submitting = false;
            if (receipt.Overrode) ReturnInterval(player, receipt);
            if (exception == null) return;
            if (session != null && player != null && TryGetActive(session, player))
                Drop(session, "native-throw");
        }
        catch (Exception e)
        {
            Note("finalizer", e);
        }
    }

    /// <summary>
    /// Payable.PerformPay Postfix：唯一的成功回执来源（反汇编 0x667d30）。
    /// 主机与离线由 TransactionComplete 内同步调用；客机由 RecvPay 在正常回包时调用，
    /// 拒绝分支只清 forceBlockPayment 加退款，绝不进入这里。
    /// 只认当前跟踪的同一家店、且付款人就是本会话 player 的交易；银行补货与别的玩家的
    /// 同店交易（interactingPlayer 不是本会话 player，或不在本会话的 Completed 窗口内）不算。
    /// </summary>
    internal static void OnPerformPay(Payable payable)
    {
        try
        {
            if (payable == null) return;
            IntPtr shopPointer = payable.Pointer;
            if (shopPointer == IntPtr.Zero) return;

            _scratchSessions.Clear();
            foreach (KeyValuePair<IntPtr, Session> pair in _sessions) _scratchSessions.Add(pair.Value);
            for (int i = 0; i < _scratchSessions.Count; i++)
            {
                Session session = _scratchSessions[i];
                if (session.Shop == null || session.ShopPtr != shopPointer) continue;
                if (!AmmoGoodsStillValid(session)) { Drop(session, "goods-invalid"); continue; }

                Player payer = payable.interactingPlayer;
                if (payer == null || payer.Pointer != session.PlayerPtr) continue;

                if (session.AwaitingReceipt)
                {
                    // 客机回包路径：只记回执，等待标志保留给下一帧 Prefix 消费（消费时才 arm）。
                    // 等待期原生会把 selectedPayable 清成 null，过早清标志会让同一帧之后的
                    // KeepBoundShop 判定成「丢店」而直接丢会话。
                    session.SuccessReceipt = true;
                    continue;
                }
                if (!session.Submitting) continue;
                // 主机/离线路径：只在原生 Completed 分支内、且本 player 正选着这家店时认账。
                if (ReadState(session.Player) != StateCompleted) continue;
                if (!SameShop(session, session.Player.selectedPayable)) continue;
                session.SuccessReceipt = true;
            }
            _scratchSessions.Clear();
        }
        catch (Exception e)
        {
            Note("performPay", e);
        }
    }

    // ------------------------------------------------------------- primitives

    private static bool FeatureOn()
    {
        if (ModConfig.HoldPurchaseEnabled == null) return false;
        return ModConfig.HoldPurchaseEnabled.Value;
    }

    /// <summary>
    /// issue #158：停帧间隔的游戏内卡顿证据——本帧 unscaled 时长覆盖间隔的大半（钩子每帧
    /// 连续，只有真实长帧会这样；暂停/菜单恢复首帧的 unscaled 时长是普通帧长，远小于间隔）。
    /// 命中时每会话只记首例诊断行。阈值取 0.5 倍：中间形态按停帧处理，方向保守。
    /// </summary>
    private static bool HitchEvidence(float gap, Session session)
    {
        float unscaled;
        try
        {
#if IL2CPP
            unscaled = Il2CppFastRead.UnscaledDeltaTimeNow();
#else
            unscaled = Time.unscaledDeltaTime;
#endif
        }
        catch
        {
            return false;
        }
        if (!(unscaled > 0f) || !float.IsFinite(unscaled) || unscaled < gap * 0.5f) return false;
        if (session != null && !session.HitchNoted)
        {
            session.HitchNoted = true;
            TransitionNote(session, "hitch-continue: gap=" + gap.ToString("0.00") + "s");
        }
        return true;
    }

    private static int ReadState(Player player)
    {
        try
        {
            return (int)player._payState;
        }
        catch
        {
            return -1;
        }
    }

    private static Session Find(Player player)
    {
        try
        {
            if (_sessions.TryGetValue(player.Pointer, out Session session)
                && session.Player != null && session.Player.Pointer == player.Pointer)
                return session;
        }
        catch
        {
        }
        return null;
    }

    private static bool TryGetActive(Session session, Player player)
    {
        try
        {
            return _sessions.TryGetValue(session.PlayerPtr, out Session current)
                && ReferenceEquals(current, session)
                && session.Player != null && session.Player.Pointer == player.Pointer;
        }
        catch
        {
            return false;
        }
    }

    private static Session Create(Player player, Context context, float now)
    {
        var session = new Session
        {
            Player = player,
            PlayerPtr = player.Pointer,
            PlayerInstanceId = PlayerInstanceIdOf(player),
            Scope = context,
            LastUnscaledTime = now
        };
        _sessions[session.PlayerPtr] = session;
        return session;
    }

    /// <summary>player 是否还活着、还是本地输入、还在同一 world 层与 scene。</summary>
    private static bool SessionUsable(IntPtr key, Session session)
    {
        try
        {
            Player player = session.Player;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(player) || Il2CppFastRead.ComponentGameObjectObjectPtr(player) == IntPtr.Zero) return false;
#else
            if (player == null || player.gameObject == null) return false;
#endif
            if (player.Pointer != key) return false;
            if (!player.hasLocalAuthority || player.TunnelInput) return false;
            if (!OptionalQoLScope.IsCurrent(player)) return false;
            Context context;
            return Context.TryCapture(player, out context) && context.Equals(session.Scope);
        }
        catch
        {
            return false;
        }
    }

    internal static void OnZhugePaymentRejected(Player player, Payable payable)
    {
        if (player == null || payable == null) return;
        var session = Find(player);
        if (session != null && SameShop(session, payable))
            Drop(session, "zhuge-payment-ended");
    }

    private static void DropFor(Player player, string reason)
    {
        if (player == null) return;
        try
        {
            if (_sessions.TryGetValue(player.Pointer, out Session session)) Drop(session, reason);
        }
        catch
        {
        }
    }

    /// <summary>
    /// 结束会话并归还字段凭据。reason 用于诊断聚合行；等待中的会话先结算本轮等待时长。
    /// 只有仍挂在活动表上的会话才结算与落诊断行，重复调用是安全的空操作。
    /// </summary>
    private static void Drop(Session session, string reason)
    {
        if (session == null) return;
        bool active = _sessions.TryGetValue(session.PlayerPtr, out Session current)
            && ReferenceEquals(current, session);
        if (active)
        {
            _sessions.Remove(session.PlayerPtr);
            if (session.WaitingForStock)
            {
                session.WaitedTotal += Time.unscaledTime - session.WaitSince;
                session.WaitingForStock = false;
            }
            if (session.ShopIsGoods) DropNote(session, reason);
        }
        if (session.HasPendingRestore)
        {
            session.NextRestoreAttempt = 0f;
            if (!RetryPendingRestore(session)) EnsureQueued(session);
        }
    }

    /// <summary>
    /// 真实 MusketeerShop.OnPay 的两处拒绝责任边界（未记录/未完成回调在原生取消前、
    /// TryCreateGun 失败在原生退款 AddCurrency 前）通知：只结束这一笔已被拒绝的 hold，
    /// 让同一帧的 PerformPay Postfix、AfterPayUpdate 和续买窗口都不能把已退款订单重新
    /// arm 成下一次购买。绝不改金额/库存/退款/CanPay，不记结果，也不阻止玩家松开后的
    /// 真实重按。无会话、开关关闭或身份不精确时不做任何事；调用方正处于原生退款流程，
    /// 因此吞掉全部异常，绝不让 hold 侧读取打断退款。
    ///
    /// 已绑定会话只认 Bind 捕获的同一家店（Pointer + GameObject instance）。只有从未
    /// 绑定过（ShopPtr == 0，极早长帧在 Bind 之前完成支付）才允许保守兜底：当前 player
    /// 的 _completingPayable 必须就是被拒目标，且该目标仍是 MusketeerShop 的精确当前
    /// payable。已经绑定到别的（或已销毁的旧）目标时不兜底、不重建资格。
    /// </summary>
    internal static void OnMusketeerPaymentRejected(Player player, Payable payable)
    {
        try
        {
            if (!FeatureOn() || player == null || payable == null) return;
            if (payable.Pointer == IntPtr.Zero) return;
            if (!player.hasLocalAuthority || player.TunnelInput) return;

            Session session = Find(player);
            if (session == null || !PendingOwnerMatches(session, player)) return;

            if (session.ShopPtr != IntPtr.Zero)
            {
                if (!SameShop(session, payable)) return;
            }
            else
            {
                Payable completing = player._completingPayable;
                if (completing == null || completing.Pointer != payable.Pointer) return;
                if (!MusketeerShop.IsCurrentManualPayable(payable)) return;
            }

            Drop(session, "musketeer-rejected");
        }
        catch
        {
            // Native refund must not be interrupted by a hold-side read failure.
        }
    }

    /// <summary>把待归还的 receipt 排进重试队列（按会话去重）。</summary>
    private static void EnsureQueued(Session session)
    {
        if (session == null || session.IsQueued) return;
        session.IsQueued = true;
        _restoreQueue.Add(session);
    }

    private static int PlayerInstanceIdOf(Player player)
    {
        try
        {
            GameObject go = player != null ? player.gameObject : null;
            return go != null ? go.GetInstanceID() : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// 凭据是否属于这个 player：player Pointer 加 GameObject 实例身份（读过实例号才比实例号，
    /// 避免 Pointer 复用后把别人的残留凭据算到新对象头上）。
    /// </summary>
    private static bool PendingOwnerMatches(Session session, Player player)
    {
        if (session == null || player == null) return false;
        try
        {
            if (session.PlayerPtr != player.Pointer) return false;
            GameObject go = player.gameObject;
            if (go == null) return false;
            if (session.PlayerInstanceId != 0 && go.GetInstanceID() != session.PlayerInstanceId)
                return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 该 player 是否还有未归还的 owned 字段凭据：可能是活跃会话上的，也可能是松手丢弃后
    /// 进入重试队列的旧会话上的。命中时调用方只允许「尝试归还」，绝不允许用残留值重新构造
    /// 基线写入（否则会把 0.1 当原值再缩到 0.03 叠加），也绝不丢旧 receipt。
    /// </summary>
    private static bool HasPendingRestoreFor(Player player)
    {
        if (player == null) return false;
        for (int i = 0; i < _restoreQueue.Count; i++)
        {
            if (_restoreQueue[i].HasPendingRestore && PendingOwnerMatches(_restoreQueue[i], player))
                return true;
        }
        foreach (KeyValuePair<IntPtr, Session> pair in _sessions)
        {
            if (pair.Value.HasPendingRestore && PendingOwnerMatches(pair.Value, player)) return true;
        }
        return false;
    }

    /// <summary>
    /// 尝试归还该 player 挂在别处的凭据。归还失败（含退避中）时凭据原样留在队列，
    /// 由后续帧或 Tick 继续重试；只有真正归还掉/外部已改写/对象已销毁才会清掉。
    /// </summary>
    private static void RetryPendingFor(Player player)
    {
        if (player == null) return;
        for (int i = _restoreQueue.Count - 1; i >= 0; i--)
        {
            Session queued = _restoreQueue[i];
            if (!PendingOwnerMatches(queued, player)) continue;
            if (!RetryPendingRestore(queued)) continue; // 失败或退避中：保留
            queued.IsQueued = false;
            _restoreQueue.RemoveAt(i);
        }
    }

    // ------------------------------------------------------------- shop scope

    /// <summary>
    /// 绑定当前选中的店；返回 null 表示继续本次 hold，否则返回结束原因。
    /// 客机等待回包、等待补货或成功回执已到但原生还没选回同店时，selectedPayable 会短暂
    /// 为 null，这时保留捕获的 sameShop 身份；一旦选中了另一家店，或者已经走出可支付距离、
    /// 目标店消失，就结束本次 hold。
    /// </summary>
    private static string KeepBoundShopReason(Session session, Player player)
    {
        Payable selected = player.selectedPayable;
        if (session.Shop == null)
        {
            if (selected == null) return null; // 真实按下当帧原生还没选出店，下一帧再绑
            Bind(session, selected);
            return null;
        }
        if (SameShop(session, selected)) return null;
        if (selected == null)
        {
            if (!session.AwaitingReceipt && !session.ContinuationArmed) return "lost-selection";
            if (!ShopAlive(session)) return "shop-gone";
            ReachVerdict reach = ShopReachVerdict(session, player, out float payPoint,
                out float playerX, out float distance, out float payDistance, out string reachFault);
            if (reach != ReachVerdict.InReach)
            {
                CaptureReachSnap(session, player, payPoint, playerX, distance, payDistance,
                    false, FallbackNotQueried, reachFault);
                return ReachDropReason(reach);
            }
            return null;
        }
        return "switched-shop"; // 选到别家店
    }

    /// <summary>选中店：等待期允许为 null，一旦选中就必须是本会话同一家店。</summary>
    private static bool ShopSelectionAcceptable(Session session, Player player)
    {
        Payable selected = player.selectedPayable;
        if (selected == null) return true;
        return SameShop(session, selected);
    }

    private static bool ShopAlive(Session session)
    {
        try
        {
            Payable shop = session.Shop;
#if IL2CPP
            return Il2CppFastRead.IsLive(shop) && Il2CppFastRead.ComponentActiveInHierarchy(shop)
                && shop.Pointer == session.ShopPtr
                && Il2CppFastRead.ComponentGameObjectInstanceId(shop) == session.ShopInstanceId;
#else
            if (shop == null) return false;
            GameObject go = shop.gameObject;
            return go != null && go.activeInHierarchy
                && shop.Pointer == session.ShopPtr
                && go.GetInstanceID() == session.ShopInstanceId;
#endif
        }
        catch
        {
            return false;
        }
    }

    /// <summary>reach 裁决：真空间越界 / 读取故障 / 非法数值，三类绝不互相伪装（issue #173）。</summary>
    private enum ReachVerdict : byte
    {
        InReach = 0,
        /// <summary>有限空间上限不满足：数值全部有效且读取成功，是真实几何判定。</summary>
        OutOfReach = 1,
        /// <summary>interop 读取抛异常：保守拒绝，但不是距离证据。</summary>
        ReadFault = 2,
        /// <summary>playerX/payPoint/距离非有限或 r 为负：保守拒绝，不是距离证据。</summary>
        InvalidNumber = 3
    }

    /// <summary>
    /// Mod 连续 hold 的会话有限空间门（issue #173 两责任修复之一）。条件
    /// abs(payPoint−playerX) − playerPayDistance &lt; PayRangeLimit 借自当前 2.4 原生邻扫描
    /// 的候选关系（RetrievePayableIndices 0x7b4528–4538 / 0x7b4790–47a0 的邻候选
    /// abs(point−x)−playerPayDistance&lt;range），保持减法与严格小于的原生浮点语义，
    /// 不改写成 d&lt;r+.5。这是 Mod 侧连续 hold 的保守上限，不伪称原生完整 center/entry
    /// 选择范围（Recurse 0x7b49e0 的最近 center 不受 range 拒绝，走远后 nearest 仍可能
    /// 是本店——那时由本上限负责结束 hold）。r&lt;0、playerX/payPoint/距离非有限、
    /// wrapper 读取异常都保守拒绝并按 ReadFault/InvalidNumber 归类，不返回猜测默认值。
    /// </summary>
    private static ReachVerdict ShopReachVerdict(Session session, Player player,
        out float payPoint, out float playerX, out float distance, out float payDistance,
        out string fault)
    {
        // 未知坐标一律 NaN（绝不把 0 当"读过 0"）：读取成功才覆盖；读故障/非法数值
        // 单独归类，快照里 FloatText 会显式打印 NaN/+Inf/-Inf。
        payPoint = float.NaN;
        playerX = float.NaN;
        distance = float.NaN;
        payDistance = float.NaN;
        fault = null;
        try
        {
            Payable shop = session.Shop;
            if (shop == null)
            {
                fault = "shop-null";
                return ReachVerdict.ReadFault;
            }
            payPoint = shop.PlayerPayPoint();
            playerX = player.transform.position.x;
            payDistance = shop.playerPayDistance;
            if (!float.IsFinite(payPoint))
            {
                fault = "point=" + FloatText(payPoint);
                return ReachVerdict.InvalidNumber;
            }
            if (!float.IsFinite(playerX))
            {
                fault = "x=" + FloatText(playerX);
                return ReachVerdict.InvalidNumber;
            }
            if (!float.IsFinite(payDistance) || payDistance < 0f)
            {
                fault = "r=" + FloatText(payDistance);
                return ReachVerdict.InvalidNumber;
            }
            distance = Mathf.Abs(payPoint - playerX);
            if (!float.IsFinite(distance))
            {
                fault = "d=" + FloatText(distance);
                return ReachVerdict.InvalidNumber;
            }
            return distance - payDistance < PayRangeLimit ? ReachVerdict.InReach : ReachVerdict.OutOfReach;
        }
        catch (Exception e)
        {
            fault = e.GetType().Name;
            return ReachVerdict.ReadFault;
        }
    }

    /// <summary>裁决到结束原因的映射：读故障与非法数值不伪装成"玩家走远"。</summary>
    private static string ReachDropReason(ReachVerdict verdict)
        => verdict == ReachVerdict.OutOfReach ? "out-of-reach"
            : verdict == ReachVerdict.ReadFault ? "reach-fault" : "reach-invalid";

    /// <summary>只读 forceBlockPayment：客机在等待回包期间为 true，回包（成功或拒绝）后变 false。</summary>
    private static bool TryReadForceBlock(Payable shop, out bool blocked)
    {
        blocked = true;
        try
        {
            if (shop == null) return false;
            blocked = shop.forceBlockPayment;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void Bind(Session session, Payable payable)
    {
        GoodsBranch branch = GoodsBranch.None;
        try
        {
            if (payable == null) return;
            GameObject go = payable.gameObject;
            if (go == null) return;
            IntPtr pointer = payable.Pointer;
            if (pointer == IntPtr.Zero) return;
            session.Shop = payable;
            session.ShopPtr = pointer;
            session.ShopInstanceId = go.GetInstanceID();
            branch = ClassifyGoods(payable);
            session.ShopIsGoods = branch != GoodsBranch.None;
            session.GoodsViaBaker = branch == GoodsBranch.Baker;
            var component = payable.TryCast<PayableComponent>();
            // The goods-only recheck is valid only for the real goods branches. A generic
            // PayableComponent (for example a high-price single-purchase object) must not be
            // dropped by AmmoGoodsStillValid merely because it has a component.
            bool barrel = component == null && payable.TryCast<PayableWorkshopBarrel>() != null;
            // PayableBorder keeps the same purchase action; native CanPay stops continuation.
            session.RecheckAmmoGoods = session.ShopIsGoods && (component != null || barrel || branch == GoodsBranch.Wharf);
            // Owner capture is goods-only: generic single acceleration is identity-checked
            // through the live Payable/GameObject/scope instead of a cached owner.
            session.AmmoOwnerPtr = session.ShopIsGoods && component?._owner != null
                ? component._owner.Pointer : IntPtr.Zero;
            session.SingleAcceleration = !session.ShopIsGoods;
            session.SingleAccelerated = false;
        }
        catch (Exception e)
        {
            // Classification may have succeeded before a later native owner/type read failed.
            // Never leave cached goods=true without the corresponding live-owner proof.
            session.ShopIsGoods = false;
            session.GoodsViaBaker = false;
            session.RecheckAmmoGoods = false;
            session.AmmoOwnerPtr = IntPtr.Zero;
            session.SingleAcceleration = false;
            session.SingleAccelerated = false;
            Note("bind", e);
            return;
        }
        if (session.ShopIsGoods)
        {
            BindNote(session, branch, payable);
            if (!session.GeoBindNoted)
            {
                session.GeoBindNoted = true;
                NoteGeo(session, "geo-bind");
            }
        }
    }

    private static bool SameShop(Session session, Payable selected)
    {
        try
        {
            if (selected == null || session.Shop == null) return false;
            if (selected.Pointer != session.ShopPtr) return false;
            GameObject go = selected.gameObject;
            if (go == null) return false;
            return go.GetInstanceID() == session.ShopInstanceId;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>白名单命中分支：只有 Baker（蜜酒塔/面包店货架制）享受等待补货。</summary>
    private enum GoodsBranch : byte
    {
        None = 0,
        Tag = 1,
        Baker = 2,
        Barrel = 3,
        FireTower = 4,
        Musketeer = 5,
        Wharf = 6,
        BorderCharge = 7,
        ZhugeMuNiu = 8
    }

    /// <summary>
    /// 白名单：工具店（含标枪店）、面包店、火药桶、精确 owner 的火塔弹药、当前精确身份的火枪店、造船零件、骑士出征旗。
    /// 其余对象不属于 goods/续买分支；其中当前 Price ≥ 7 Coins 的只走单笔加速。
    /// </summary>
    private static bool IsSafeGoods(Payable payable) => ClassifyGoods(payable) != GoodsBranch.None;

    /// <summary>
    /// Tag 命中优先于同 GO 的 Baker，因此双命中时不会享受等待补货。
    /// 先 cast 桶，再 cast 组件；组件分支直接返回。Bind 的组件捕获仍是该路径第 3 次 cast，
    /// 异常测试要求该次 cast 失败后清除 goods 缓存。
    /// </summary>
    private static GoodsBranch ClassifyGoods(Payable payable)
    {
        try
        {
            if (payable == null || !payable.enabled) return GoodsBranch.None;
            GameObject go = payable.gameObject;
            if (go == null || !go.activeInHierarchy) return GoodsBranch.None;
            if (payable.TryCast<PayableWorkshopBarrel>() != null) return GoodsBranch.Barrel;
            var component = payable.TryCast<PayableComponent>();
            if (component != null)
            {
                // The mod's own 4-coin Musketeer shop is a real goods store: it keeps the
                // non-Baker acceleration plus native re-buy. Identity is the exact current
                // static payable/owner/root; CanPurchase is deliberately not part of it.
                if (MusketeerShop.IsCurrentManualPayable(payable)) return GoodsBranch.Musketeer;
#if IL2CPP || MONO
                if (ZhugeRuntime.IsCurrentPavilionMuNiuShop(payable)) return GoodsBranch.ZhugeMuNiu;
#endif
                var tower = go.GetComponent<FireTower>();
                // FireTower AI may be disabled on a client while its payment owner remains
                // valid. Native CanPay/CanSelect retain capacity/readiness/RPC decisions.
                return tower != null && tower.gameObject != null && tower.gameObject.activeInHierarchy
                    && component._owner != null && component._owner.Pointer == tower.Pointer
                    ? GoodsBranch.FireTower : GoodsBranch.None;
            }
            var wharf = payable.TryCast<Wharf>();
            if (wharf != null) return IsWharfPiecePurchase(wharf) ? GoodsBranch.Wharf : GoodsBranch.None;
            if (payable.TryCast<PayableBorder>() != null) return GoodsBranch.BorderCharge;
            if (TryMatchGoodsTag(go, out _)) return GoodsBranch.Tag;
            // 面包店：与原作一样，PayableShop 与 Baker 挂在同一个 GameObject 上。
            return go.GetComponent<Baker>() != null ? GoodsBranch.Baker : GoodsBranch.None;
        }
        catch
        {
            return GoodsBranch.None;
        }
    }

    // With no parts left, the same native payable can transition to launching the boat.
    private static bool IsWharfPiecePurchase(Wharf wharf)
        => wharf != null && !wharf._boatLaunched
            && wharf._availableParts != null && wharf._availableParts.Count > 0;

    private static bool TryMatchGoodsTag(GameObject go, out string matched)
    {
        for (int i = 0; i < GoodsShopTags.Length; i++)
        {
            string tag = GoodsShopTags[i];
            if (!go.CompareTag(tag)) continue;
            matched = tag;
            return true;
        }

        for (int i = 0; i < OptionalGoodsShopTags.Length; i++)
        {
            if (OptionalGoodsShopTagUnsupported[i]) continue;
            string tag = OptionalGoodsShopTags[i];
            try
            {
                if (!go.CompareTag(tag)) continue;
                matched = tag;
                return true;
            }
            catch (Exception e)
            {
                // Older tag tables throw here. Keep the Baker fallback and cache only a missing tag.
                if (e.Message != null && e.Message.IndexOf("not defined", StringComparison.OrdinalIgnoreCase) >= 0)
                    OptionalGoodsShopTagUnsupported[i] = true;
            }
        }

        matched = null;
        return false;
    }

    private static bool AmmoGoodsStillValid(Session session)
    {
        if (session == null || !session.RecheckAmmoGoods) return true;
        try
        {
            if (!session.ShopIsGoods || !ShopAlive(session) || !OptionalQoLScope.IsCurrent(session.Shop)
                || !Context.TryCapture(session.Shop, out var context) || !context.Equals(session.Scope)
                || !IsSafeGoods(session.Shop)) return false;
            var component = session.Shop.TryCast<PayableComponent>();
            // Even a replacement owner that is another valid FireTower cannot inherit this
            // hold or an in-flight receipt from the previous native payment owner.
            return component == null ? session.AmmoOwnerPtr == IntPtr.Zero
                : component._owner != null && component._owner.Pointer == session.AmmoOwnerPtr;
        }
        catch { return false; }
    }

    /// <summary>
    /// 非白名单对象的当笔加速资格：每次都用当前会话捕获的同一 Payable/实例重验活动对象、
    /// 当前 world/layer/scene，再读当前整价与币种。任何读取异常都不加速（保守 false）。
    /// 不调用 CanEnterHolding，尤其不检查钱包是否能付清整价：部分金币已投入后钱包不足
    /// 整价仍是合法的当笔付款。
    /// </summary>
    private static bool SingleAccelerationEligible(Session session)
    {
        if (session == null || session.Shop == null || session.ShopIsGoods) return false;
        try
        {
            Payable shop = session.Shop;
            if (!shop.enabled || !ShopAlive(session)) return false;
            if (!OptionalQoLScope.IsCurrent(shop)) return false;
            if (!Context.TryCapture(shop, out Context context) || !context.Equals(session.Scope))
                return false;
            if (shop.Price < SingleAccelerationMinPrice) return false;
            if (shop.Currency != CurrencyType.Coins) return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 复刻原生 None 加 payKeyDown 分支进入 Holding 的全部前置条件，逐条一致：
    /// ActionState 不是 Run 也不是 Transformed（原生选中块与 CanPay 都会拒绝这两态，
    /// 否则原生会先取消选中再走 else 掉地币分支）、同一家被选中的店、CanSelect、CanPay、
    /// 占用者可抢占、金币价且付得起一个整价（比原生的 HasCurrency 更严，绝不写钱包）。
    /// 任一条不成立就不合成。
    /// issue #173 几何责任改为两段：先满足与 ShopReachVerdict 相同的 Mod 有限 hold 空间
    /// （abs(point−x)−r&lt;0.5，修正旧窄门在原生邻候选距离 d−r&lt;0.5 上误拒续买），
    /// 再证明原生下一刻仍保留同一选择——retention fast-path（UpdatePayState
    /// 0x7d9fbc–0x7da054：CanSelect 且 d≤0.5 且 d≤playerPayDistance）成立时原生不换店，
    /// 此时绝不查询 closest（普通查询可能返回另一家更近的可选店，但那不是原生换店证据）；
    /// fast 不成立时用原生 fallback 查询 GetClosestPayable(playerX, 0.5, 本玩家)
    /// （0x7da058–0x7da09c → 0x7b5788），仅当它精确返回捕获的同一家店（pointer+实例身份）
    /// 才允许合成。查询只读选择：不 Select、不 SetSelected、不写 selectedPayable、
    /// 不额外调用 UpdatePayState、无付款副作用。别店/null/读取异常一律不合成、不重发。
    /// </summary>
    private static bool CanEnterHolding(Player player, Session session)
    {
        try
        {
            Payable shop = session != null ? session.Shop : null;
            if (shop == null) return false;
            int actionState = (int)player.actionState;
            if (actionState == ActionStateRun || actionState == ActionStateTransformed) return false;
            Payable selected = player.selectedPayable;
            if (!SameShop(session, selected)) return false;
            if (!shop.CanSelect(player)) return false;
            ReachVerdict reach = ShopReachVerdict(session, player, out float payPoint,
                out float playerX, out float distance, out float payDistance, out string reachFault);
            if (reach != ReachVerdict.InReach)
            {
                CaptureReachSnap(session, player, payPoint, playerX, distance, payDistance,
                    true, FallbackNotQueried, reachFault);
                return false;
            }
            if (!(distance <= PayRangeLimit && distance <= payDistance))
            {
                byte fallback = NativeFallbackMatches(player, session, playerX);
                if (fallback != FallbackSame)
                {
                    CaptureReachSnap(session, player, payPoint, playerX, distance, payDistance,
                        true, fallback, reachFault);
                    return false;
                }
            }
            if (!shop.CanPay(player)) return false;
            Player other = shop.interactingPlayer;
            if (other != null && other.Pointer != player.Pointer && other.gameObject != null
                && other.gameObject.activeInHierarchy) return false;
            if (shop.Currency != CurrencyType.Coins) return false;
            if (shop.Price < 1) return false;
            if (player.coins < shop.Price) return false;
            return true;
        }
        catch (Exception e)
        {
            Note("canEnter", e);
            return false;
        }
    }

    /// <summary>entry fallback 查询结果码（诊断与裁决共用）。</summary>
    private const byte FallbackNotQueried = 0;
    private const byte FallbackSame = 1;
    private const byte FallbackOther = 2;
    private const byte FallbackNull = 3;
    private const byte FallbackFault = 4;

    /// <summary>
    /// 原生 fallback 选择对照：GetClosestPayable(playerX, PayRangeLimit, 本玩家) 是否精确
    /// 返回捕获的同一家店（pointer + GameObject 实例身份；context/scope 责任仍在会话与
    /// AmmoGoodsStillValid，不并入这里）。manager 缺失按 null 归类；查询异常按 fault 归类，
    /// 都不合成、不猜默认。异常细节不在此重复捕获——CaptureReachSnap 由调用方记录。
    /// </summary>
    private static byte NativeFallbackMatches(Player player, Session session, float playerX)
    {
        try
        {
            Managers managers = Managers.Inst;
            var payables = managers != null ? managers.payables : null;
            Payable closest = payables != null
                ? payables.GetClosestPayable(playerX, PayRangeLimit, player)
                : null;
            if (closest == null) return FallbackNull;
            return SameShop(session, closest) ? FallbackSame : FallbackOther;
        }
        catch (Exception e)
        {
            Note("closestPayable", e);
            return FallbackFault;
        }
    }

    // ---------------------------------------------------- stock wait (baker)

    /// <summary>等待补货的裁决结果。</summary>
    private enum WaitOutcome : byte
    {
        /// <summary>不属于 Baker 等待类：调用方照旧立即 Drop。</summary>
        NotEligible = 0,
        /// <summary>会话已转为/保持等待补货：本帧不合成也不 Drop。</summary>
        Waiting = 1,
        /// <summary>等待超过上限，会话已按 no-stock-timeout 丢弃。</summary>
        Dropped = 2
    }

    /// <summary>
    /// 等待裁决（issue #158 扩展）：Baker 识别类维持货架等待全语义（CanSelect/CanPay 假或
    /// 仅差原生重选都可等，上限 StockWaitCapSeconds）。非 Baker 识别类获得有界重入宽限：
    /// 只有“未售罄（CanPay 真）且失败仅来自选中闪断/CanSelect 瞬态”才可等（上限
    /// ReentryGraceSeconds）；CanPay 假=售罄立即停（原 stock-no-wait 语义不变）。等待帧
    /// 绝不合成：原生 None+payKeyDown 在 CanPay 假时会走掉地币分支。
    /// </summary>
    private static WaitOutcome MaintainStockWait(Session session, Player player, float now)
    {
        try
        {
            if (session.Shop == null || !session.ShopIsGoods) return WaitOutcome.NotEligible;
            bool baker = session.GoodsViaBaker;
            string dropReason = ClassifyImmediateDrop(session, player, out bool stockBlocked,
                out bool payBlocked);
            if (!baker && (dropReason != null || payBlocked))
            {
                Drop(session, dropReason ?? "stock-no-wait");
                return WaitOutcome.Dropped;
            }
            if (dropReason != null)
            {
                Drop(session, dropReason);
                return WaitOutcome.Dropped;
            }
            // 超时判定已上提到注入门（issue #168：快分支与等待分支共用同一处期限检查，
            // 同帧同 cap，此处不再重复判超时）。
            if (!session.WaitingForStock)
            {
                session.WaitingForStock = true;
                session.WaitSince = now;
                session.WaitEpisodes++;
                TransitionNote(session, (baker ? "wait-stock" : "wait-grace")
                    + ": cause=" + (stockBlocked ? "stock" : "reselect")
                    + " held=" + session.HeldElapsed.ToString("0.00") + "s receipts=" + session.Receipts);
            }
            return WaitOutcome.Waiting;
        }
        catch (Exception e)
        {
            Note("wait", e);
            Drop(session, "fault");
            return WaitOutcome.Dropped;
        }
    }

    /// <summary>等待期结束（全谓词恢复）时结算本轮等待时长，供实测回标。</summary>
    private static void ResumeFromStockWait(Session session, float now)
    {
        if (session == null || !session.WaitingForStock) return;
        float waited = now - session.WaitSince;
        session.WaitingForStock = false;
        session.WaitedTotal += waited;
        TransitionNote(session, "wait-resume: waited=" + waited.ToString("0.00")
            + "s receipts=" + session.Receipts);
    }

    /// <summary>
    /// 逐条镜像 CanEnterHolding 的失败点给出立即结束原因；返回 null 表示可以继续等待
    /// （货架满/未就绪，或仅差原生重选）。stockBlocked 标记 CanSelect/CanPay 假这类
    /// 可能靠补货恢复的失败，用于等待诊断行；payBlocked 单独标记 CanPay 假（issue #158：
    /// 非 Baker 分支的售罄立即停依据）。钱包检查显式归类为立即 Drop（P1-4）。
    /// </summary>
    private static string ClassifyImmediateDrop(Session session, Player player, out bool stockBlocked,
        out bool payBlocked)
    {
        stockBlocked = false;
        payBlocked = false;
        try
        {
            Payable shop = session.Shop;
            if (shop == null || !ShopAlive(session)) return "shop-gone";
            if (!shop.enabled) return "shop-disabled";
            bool canSelect;
            bool canPay;
            try
            {
                canSelect = shop.CanSelect(player);
                canPay = shop.CanPay(player);
            }
            catch
            {
                return "fault";
            }
            stockBlocked = !canSelect || !canPay;
            payBlocked = !canPay;
            int actionState = (int)player.actionState;
            if (actionState == ActionStateRun || actionState == ActionStateTransformed)
                return "action-state";
            Payable selected = player.selectedPayable;
            if (selected != null && !SameShop(session, selected)) return "switched-shop";
            ReachVerdict reach = ShopReachVerdict(session, player, out float payPoint,
                out float playerX, out float distance, out float payDistance, out string reachFault);
            if (reach != ReachVerdict.InReach)
            {
                CaptureReachSnap(session, player, payPoint, playerX, distance, payDistance,
                    false, FallbackNotQueried, reachFault);
                return ReachDropReason(reach);
            }
            Player other = shop.interactingPlayer;
            if (other != null && other.Pointer != player.Pointer && other.gameObject != null
                && other.gameObject.activeInHierarchy) return "occupied";
            if (shop.Currency != CurrencyType.Coins || shop.Price < 1) return "unsupported";
            if (player.coins < shop.Price) return "wallet";
            return null;
        }
        catch
        {
            return "fault";
        }
    }

    // ----------------------------------------------------------- coin cadence

    private static void OverrideCoinInterval(Session session, Player player, ref FrameReceipt receipt)
    {
        float original;
        try
        {
            original = player.timeBetweenCoins;
        }
        catch (Exception e)
        {
            Note("interval read", e);
            return;
        }
        if (!float.IsFinite(original) || original <= MinCoinInterval) return;
        float target = original * CoinIntervalFraction;
        if (target < MinCoinInterval) target = MinCoinInterval;
        if (target >= original) return; // 原值已更快：绝不放慢
        try
        {
            player.timeBetweenCoins = target;
        }
        catch (Exception e)
        {
            Note("interval write", e);
            return;
        }
        receipt.Overrode = true;
        receipt.OriginalInterval = original;
        receipt.AppliedInterval = target;
    }

    /// <summary>
    /// 归还字段。返回 true 表示这次 receipt 可以清掉：写回成功、字段已经等于原值，
    /// 或者字段被外部改写成既非原值也非本补丁写入值的第三值（外部更新优先，不覆盖）。
    /// 返回 false 表示写入或读取失败，必须保留 receipt 继续重试。
    /// </summary>
    private static bool TryReturnInterval(Player player, float original, float applied)
    {
        if (player == null || player.gameObject == null) return true; // 对象已销毁：字段随之消失
        float current;
        try
        {
            current = player.timeBetweenCoins;
        }
        catch (Exception e)
        {
            Note("interval read", e);
            return false;
        }
        if (current == original) return true;   // 已是原值
        if (current != applied) return true;    // 外部改写过：交还所有权，不覆盖
        try
        {
            player.timeBetweenCoins = original;
        }
        catch (Exception e)
        {
            Note("interval restore", e);
            return false;
        }
        try
        {
            return player.timeBetweenCoins == original;
        }
        catch
        {
            return false;
        }
    }

    private static void ReturnInterval(Player player, FrameReceipt receipt)
    {
        if (TryReturnInterval(player, receipt.OriginalInterval, receipt.AppliedInterval)) return;
        Session session = receipt.Session;
        if (session == null) return;
        if (session.Player == null) session.Player = player;
        if (!session.HasPendingRestore)
        {
            // 第一张凭据记录真正的原值；后续失败只更新 applied，绝不把临时值当成新原值。
            session.PendingOriginal = receipt.OriginalInterval;
            session.HasPendingRestore = true;
        }
        session.PendingApplied = receipt.AppliedInterval;
        EnsureQueued(session);
        if (!_restoreRetryLogged)
        {
            _restoreRetryLogged = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                "[HoldPurchase] timeBetweenCoins restore failed, receipt kept and retried with backoff");
        }
    }

    private static bool RetryPendingRestore(Session session)
    {
        if (session == null || !session.HasPendingRestore) return true;
        Player player = session.Player;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(player) || player.gameObject == null)
#else
        if (player == null || player.gameObject == null)
#endif
        {
            ClearPending(session); // 对象确已销毁：字段随之消失，receipt 无处归还
            return true;
        }
#if IL2CPP
        if (Il2CppFastRead.UnscaledTimeNow() < session.NextRestoreAttempt) return false; // 退避中
#else
        if (Time.unscaledTime < session.NextRestoreAttempt) return false; // 退避中
#endif
        if (TryReturnInterval(player, session.PendingOriginal, session.PendingApplied))
        {
            ClearPending(session);
            return true;
        }
        session.RestoreAttempts++;
        int shift = session.RestoreAttempts > 6 ? 6 : session.RestoreAttempts;
        float delay = RestoreBackoffBase * (1 << shift);
        if (delay > RestoreBackoffMax) delay = RestoreBackoffMax;
#if IL2CPP
        session.NextRestoreAttempt = Il2CppFastRead.UnscaledTimeNow() + delay;
#else
        session.NextRestoreAttempt = Time.unscaledTime + delay;
#endif
        return false;
    }

    private static void ClearPending(Session session)
    {
        session.HasPendingRestore = false;
        session.IsQueued = false;
    }

    // ------------------------------------------------------------------ notes

    /// <summary>
    /// 会话诊断行（bind/等待/恢复）：最多 SessionNoteBudget-1 行，给 drop 行留最后一个
    /// 名额，保证每个会话 ≤6 行（会话多轮等待时先丢过渡行）。
    /// </summary>
    private static void TransitionNote(Session session, string message)
    {
        if (session == null || session.Notes >= SessionNoteBudget - 1) return;
        EmitNote(session, message);
    }

    /// <summary>白名单命中时的绑定行：分支/价格/priceIncrease/类型短码/tag/根 scale。</summary>
    private static void BindNote(Session session, GoodsBranch branch, Payable payable)
    {
        if (session == null || session.Notes >= SessionNoteBudget - 1) return;
        string type;
        int price;
        int increase;
        string tag;
        string scale;
        try
        {
            type = payable.GetType().Name;
            price = payable.Price;
            increase = payable.priceIncrease;
            tag = MatchedShopTag(payable, branch);
            scale = RootScaleText(payable);
        }
        catch
        {
            return;
        }
        EmitNote(session, "bind: branch=" + BranchName(branch) + " price=" + price
            + " priceIncrease=" + increase + " type=" + type
            + " instance=" + session.ShopInstanceId
            + " tag=" + tag + " scale=" + scale);
    }

    /// <summary>bind 行的 tag 优先使用白名单命中的 tag，其余使用分支名。</summary>
    private static string MatchedShopTag(Payable payable, GoodsBranch branch)
    {
        GameObject go = payable.gameObject;
        if (go != null && TryMatchGoodsTag(go, out string matched)) return matched;
        return BranchName(branch);
    }

    /// <summary>根 localScale.x（支付点 offset 按其符号翻转，现场区分用）；读取失败记 fault。</summary>
    private static string RootScaleText(Payable payable)
    {
        try
        {
            Transform root = payable.transform; // 支付点读取自身 cachedTransform，非最高祖先
            return root != null ? FloatText(root.localScale.x) : "n/a";
        }
        catch (Exception e)
        {
            return "fault:" + e.GetType().Name;
        }
    }

    /// <summary>会话结束的聚合行：原因、确认笔数、等待轮数与累计等待时长；有历史首次拒绝快照则附捕获时刻及实测值（不表示最终退出原因）。</summary>
    private static void DropNote(Session session, string reason)
    {
        if (session == null || session.Notes >= SessionNoteBudget) return;
        EmitNote(session, "drop: reason=" + (reason ?? "cleanup")
            + " receipts=" + session.Receipts
            + " waits=" + session.WaitEpisodes
            + " waited=" + session.WaitedTotal.ToString("0.00") + "s"
            + " held=" + session.HeldElapsed.ToString("0.00") + "s"
            + (session.HasReachSnap ? ReachSnapText(session) : ""));
    }

    /// <summary>
    /// 首次 reach/entry 拒绝时捕获同帧实测快照（每会话一次，历史标签带捕获时刻）：数值、margin、payState、
    /// selected 身份、fast retention 与 fallback 查询结果。drop 行只复用这份捕获值，
    /// 绝不在 drop 时重读冒充当时值；后续拒绝不覆盖首例。读 fault/非法数值与真实
    /// out-of-reach 在快照里可区分（fault 字段）。除一次性字符串外无每帧分配。
    /// </summary>
    private static void CaptureReachSnap(Session session, Player player, float payPoint,
        float playerX, float distance, float payDistance, bool atEntry, byte fallback, string fault)
    {
        if (session == null || session.HasReachSnap) return;
        session.HasReachSnap = true;
        session.SnapUnscaledTime = Time.unscaledTime;
        session.SnapAtEntry = atEntry;
        session.SnapPlayerX = playerX;
        session.SnapPayPoint = payPoint;
        session.SnapDistance = distance;
        session.SnapPayDistance = payDistance;
        session.SnapMargin = distance - payDistance;
        session.SnapFastRetention = float.IsFinite(distance) && float.IsFinite(payDistance)
            && distance <= PayRangeLimit && distance <= payDistance;
        session.SnapFallback = fallback;
        session.SnapFault = fault;
        session.SnapPayState = ReadState(player);
        Payable selected = null;
        try
        {
            selected = player != null ? player.selectedPayable : null;
        }
        catch
        {
        }
        session.SnapSelectedNull = selected == null;
        session.SnapSelectedSame = selected != null && SameShop(session, selected);
    }

    /// <summary>drop 行尾部的拒绝快照文本（roundtrip 浮点；fb=nq 表示未查询，不为日志重复查询）。</summary>
    private static string ReachSnapText(Session session)
    {
        string fb = session.SnapFallback == FallbackSame ? "same"
            : session.SnapFallback == FallbackOther ? "other"
            : session.SnapFallback == FallbackNull ? "null"
            : session.SnapFallback == FallbackFault ? "fault" : "nq";
        string sel = session.SnapSelectedNull ? "null"
            : session.SnapSelectedSame ? "same" : "other";
        return " first-rejection[t=" + FloatText(session.SnapUnscaledTime)
            + " " + (session.SnapAtEntry ? "entry" : "keep")
            + " x=" + FloatText(session.SnapPlayerX)
            + " point=" + FloatText(session.SnapPayPoint)
            + " d=" + FloatText(session.SnapDistance)
            + " r=" + FloatText(session.SnapPayDistance)
            + " margin=" + FloatText(session.SnapMargin)
            + " fast=" + (session.SnapFastRetention ? "True" : "False")
            + " fb=" + fb
            + " sel=" + sel
            + " state=" + session.SnapPayState
            + (session.SnapFault == null ? "" : " fault=" + session.SnapFault)
            + "]";
    }

    /// <summary>bind/首笔回执边界的一次性几何行（roundtrip 浮点）；读取失败记异常类型。</summary>
    private static void NoteGeo(Session session, string label)
    {
        try
        {
            Payable shop = session.Shop;
            Player player = session.Player;
            if (shop == null || player == null) return;
            float payPoint = shop.PlayerPayPoint();
            float playerX = player.transform.position.x;
            float payDistance = shop.playerPayDistance;
            float distance = Mathf.Abs(payPoint - playerX);
            TransitionNote(session, label + ": x=" + FloatText(playerX)
                + " point=" + FloatText(payPoint)
                + " d=" + FloatText(distance)
                + " r=" + FloatText(payDistance)
                + " margin=" + FloatText(distance - payDistance)
                + " state=" + ReadState(player));
        }
        catch (Exception e)
        {
            TransitionNote(session, label + ": fault=" + e.GetType().Name);
        }
    }

    /// <summary>首笔成功回执边界的一次性几何行（issue #173：现场区分度量的关键读数）。</summary>
    private static void NoteFirstReceiptGeo(Session session)
    {
        if (session == null || session.GeoReceiptNoted) return;
        session.GeoReceiptNoted = true;
        NoteGeo(session, "geo-first-receipt");
    }

    /// <summary>诊断浮点文本：roundtrip 格式，非有限值显式命名。</summary>
    private static string FloatText(float value)
        => float.IsNaN(value) ? "NaN"
            : value == float.PositiveInfinity ? "+Inf"
            : value == float.NegativeInfinity ? "-Inf"
            : value.ToString("R");

    private static void EmitNote(Session session, string message)
    {
        session.Notes++;
        try
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[HoldPurchase] " + message);
        }
        catch
        {
        }
    }

    private static string BranchName(GoodsBranch branch)
    {
        switch (branch)
        {
            case GoodsBranch.Tag: return "tag";
            case GoodsBranch.Baker: return "Baker";
            case GoodsBranch.Barrel: return "barrel";
            case GoodsBranch.FireTower: return "fire-tower";
            case GoodsBranch.Musketeer: return "musketeer";
            case GoodsBranch.Wharf: return "wharf";
            case GoodsBranch.BorderCharge: return "border";
            case GoodsBranch.ZhugeMuNiu: return "zhuge-muniu";
            default: return "none";
        }
    }

    private static void Note(string what, Exception e)
    {
        if (_notes >= NoteBudget) return;
        _notes++;
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
            "[HoldPurchase] " + what + " fault: " + e.GetType().Name + " " + e.Message);
    }
}
