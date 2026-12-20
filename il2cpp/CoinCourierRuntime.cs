using System;
using System.Collections.Generic;
#if ANDROID
using ConfigIntEntry = MelonLoader.MelonPreferences_Entry<int>;
using ConfigFloatEntry = MelonLoader.MelonPreferences_Entry<float>;
#else
using ConfigIntEntry = BepInEx.Configuration.ConfigEntry<int>;
using ConfigFloatEntry = BepInEx.Configuration.ConfigEntry<float>;
#endif
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;


namespace KingdomEnhancedMod;

/// <summary>
/// 金币哥布林运行时（唯一行为所有者）：银行等待 → 左侧逐枚取币 → 起跳离场 →
/// 目标外侧两人高显形 → 下落/落地缓冲 → 短跑近身 → 逐枚配送 → 起跳下一处/回银行。
///
/// 单状态机持有自己的仅视觉 root 运动（无 Character/Damageable/Wallet/GreedAI/Mover，
/// 不改根缩放做动画）；所有经济只经 <see cref="CoinCourierEconomy"/> 两个窄入口，
/// 所有资格先过权威+当前可玩世界+存档 owner Ready/Owned 闸门。未绑定真实
/// 存档 owner 时默认不生成角色、不收费、不取币、不配送。
///
/// <see cref="Bind"/> 是本模块与存档 owner 之间唯一的接线口（默认 null）；
/// 场景卸载/功能关闭/回池只清场景 GO，绝不改动 campaign 的 Owned/钱袋。
/// </summary>
internal static class CoinCourierRuntime
{
    private enum LeisureMotion { Pause, Outbound, Returning }

    private sealed class Scene
    {
        internal CoinCourierView View;
        internal Transform Probe;
        internal Transform Layer;
        internal CoinCourierPhase Phase = CoinCourierPhase.Wait;
        internal float Elapsed;
        internal bool ActionConsumed;
        internal Vector3 Position;
        internal float HomeX;
        internal float HomeY;
        internal float CampfireX;
        internal float GroundY;
        internal float SpawnY;
        internal int Facing = 1;
        internal bool Visible = true;
        internal CoinCourierTravel Travel = CoinCourierTravel.Bank;
        internal Knight Target;
        internal long TargetLife;
        internal int TargetSide;
        internal CoinCourierRules.VisitPlan Plan;
        internal int Sent;
        internal float TargetX;
        internal float LandingX;
        internal float VisitDeadlineAt;
        internal float VisitMoved;
        internal float CheckAt;
        internal LeisureMotion LeisureMotion;
        internal float LeisureTargetX;
        internal float LeisurePauseRemaining;
        internal float LeisurePoseSeconds;
        internal float LeisureWalkSeconds;
        internal float LeisureBlockedRemaining;
        internal int LeisureSide = 1;
        internal bool LeisureDaytime;
        internal bool StopDeliver;
        internal bool AbortVisit;
    }

    private static readonly Scene S = new();
    private static readonly Dictionary<long, float> NextEligibleAt = new(16);
    private static readonly List<long> PruneBuffer = new(16);
    private static readonly HashSet<string> LoggedOnce = new();
    private static ICoinCourierCampaignState _state;
    private static IntPtr _worldPtr;
    private static IntPtr _layerPtr;
    private static int _lastServedSide;
    private static int _enemyMask;
    private static float _collectBlockedUntil;

    /// <summary>
    /// 原地休闲动作时钟（2026-10-03 用户要求空闲活泼）：Idle 段 2s + Leisure 段
    /// （4 帧 × 0.6s = 2.4s）合计一个 4.4s 循环，回绕长度沿用既有的同值节奏常量
    /// <see cref="CoinCourierTiming.LeisurePauseSeconds"/>。驻留与受阻时只由该时钟决定帧；
    /// 绝不每帧归零、绝不 NaN、暂停（delta=0）不推进，也不依赖外部重置。
    /// </summary>
    private const float LeisureIdlePoseSeconds = 2f;
    private const float LeisurePoseLoopSeconds = CoinCourierTiming.LeisurePauseSeconds;

    /// <summary>同 world 纯视觉重建的下一次尝试时刻（有界重试：失败绝不每帧重建 GO）。</summary>
    private static float _viewRetryAt;
    private static bool _recruitmentLocked;
    private static bool _recruitmentLockLogged;
    private static bool _frozenLogged;
    // 一轮跳转的两个自有句柄：出发地 Departure + 目的地 Arrival。各自独立成代，
    // Begin 其中一端绝不取消另一端；Cancel/Clear/失效只按句柄取消自己这一对。
    private static CoinCourierFxHandle _fxDepartHandle;
    private static CoinCourierFxHandle _fxArriveHandle;

    /// <summary>唯一存档接线口（由 campaign 保存 owner 显式绑定；默认 null = 未接线）。</summary>
    internal static ICoinCourierCampaignState State => _state;

    /// <summary>
    /// 当前身份是否已确认（窄只读接口，复用唯一详细 Availability 投影，不新增判定/缓存）：
    /// NotBound/Unsupported/Closed/ReadFault 为否，其余（含 PersistenceFault/暂停/保存等交易门）为是。
    /// </summary>
    internal static bool IdentityConfirmed
    {
        get
        {
            try
            {
                if (!TryReadStatusAvailability(_state, out CoinCourierAvailabilityInfo availability)) return false;
                switch (availability.Kind)
                {
                    case CoinCourierAvailability.NotBound:
                    case CoinCourierAvailability.Unsupported:
                    case CoinCourierAvailability.Closed:
                    case CoinCourierAvailability.ReadFault:
                        return false;
                    default:
                        return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    internal static void Bind(ICoinCourierCampaignState state)
    {
        if (!ReferenceEquals(_state, state))
        {
            // 新 owner/新世代：上一世代的"记录结果未知"不再约束本次绑定。
            _recruitmentLocked = false;
            _recruitmentLockLogged = false;
        }
        _state = state;
    }

    internal static void Unbind(ICoinCourierCampaignState state)
    {
        if (ReferenceEquals(_state, state)) _state = null;
    }

    /// <summary>招募记录结果不可判定后锁定本付款上下文（不退款、不重购）。</summary>
    internal static bool RecruitmentLocked => _recruitmentLocked;

    internal static void LatchRecruitment(string reason)
    {
        _recruitmentLocked = true;
        if (_recruitmentLockLogged) return;
        _recruitmentLockLogged = true;
        try
        {
            KingdomEnhancedPlugin.Instance?.LogSource?.LogError("[CoinCourier] recruitment context locked: " + reason);
        }
        catch (Exception)
        {
        }
    }

    internal static bool RecruitmentOwned
        => CoinCourierCampaignAccess.TryReadOwned(_state, out bool owned) && owned;

    /// <summary>招募点是否可以开放：owner 已绑定、明确 Ready、尚未拥有、上下文未锁定。</summary>
    internal static bool CanOpenRecruitment()
    {
        if (_recruitmentLocked) return false;
        ICoinCourierCampaignState state = _state;
        if (state == null) return false;
        if (!CoinCourierCampaignAccess.TryReadReady(state, out bool ready) || !ready) return false;
        if (!CoinCourierCampaignAccess.TryReadOwned(state, out bool owned)) return false;
        return !owned;
    }

    internal static bool FeatureEnabled
    {
        get
        {
            try
            {
                return ModConfig.Enabled != null && ModConfig.Enabled.Value
                    && ModConfig.CoinCourierEnabled != null && ModConfig.CoinCourierEnabled.Value;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    internal static int RecruitPrice => ReadInt(ModConfig.CoinCourierRecruitPrice, 1, 20, 8);

    internal static int PurseCapacity => ReadInt(ModConfig.CoinCourierPurseCapacity, 1, 40, 12);

    private static int MaxCoinsPerVisit => ReadInt(ModConfig.CoinCourierMaxCoinsPerVisit, 1, 12, 4);

    private static float KnightCooldown
    {
        get
        {
            try
            {
                ConfigFloatEntry entry = ModConfig.CoinCourierKnightCooldown;
                if (entry == null) return 15f;
                float value = entry.Value;
                if (!float.IsFinite(value)) return 15f;
                return value < 0f ? 0f : value > 120f ? 120f : value;
            }
            catch (Exception)
            {
                return 15f;
            }
        }
    }

    private static int ReadInt(ConfigIntEntry entry, int min, int max, int fallback)
    {
        try
        {
            if (entry == null) return fallback;
            int value = entry.Value;
            return value < min ? min : value > max ? max : value;
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    /// <summary>
    /// 面板状态文本（唯一只读投影）：身份与存档故障优先于暂停/保存等交易门；暂停只说
    /// "暂不可交易"，绝不当成存档损坏。<see cref="RecruitmentStatusText"/> 与它共用同一
    /// 详细评估（owner 的唯一 Availability），不新增第二套游戏条件、不缓存 Ready。
    /// </summary>
    internal static string StatusText
    {
        get
        {
#if BIE || (ANDROID && IL2CPP)
            if (CoinCourierNetwork.IsOnlineClient) return CoinCourierNetwork.ClientStatusText;
#endif
            return DescribeStatus(false);
        }
    }

    /// <summary>招募点/商店行的同一投影（招募语义：只回答能否付款/是否已拥有）。</summary>
    internal static string RecruitmentStatusText() => DescribeStatus(true);

    private static string DescribeStatus(bool recruitment)
    {
        try
        {
            if (!FeatureEnabled) return "已关闭";
            ICoinCourierCampaignState state = _state;
            if (!TryReadStatusAvailability(state, out CoinCourierAvailabilityInfo availability))
                return recruitment ? "存档状态不可读 · 暂不可招募" : "存档状态不可读 · 交易已冻结";
            // 身份/模式/读取故障先行：NotBound/Unsupported/Closed/readfault 绝不读取旧 Owned/Purse/锁定。
            switch (availability.Kind)
            {
                case CoinCourierAvailability.Closed:
                case CoinCourierAvailability.ReadFault:
                    return FaultText(availability, recruitment);
                case CoinCourierAvailability.NotBound:
                    return recruitment ? "未接线或身份待确认 · 暂不可招募" : "未接线或身份待确认 · 交易已冻结";
                case CoinCourierAvailability.Unsupported:
                    return recruitment ? "当前存档模式不可用 · 暂不可招募" : "当前存档模式不可用 · 交易已冻结";
            }
            // 身份已确认（PersistenceFault 也算）：未知投影优先于暂停/保存等交易门，两者可同时出现。
            UnknownProjection unknown = UnknownProjection.Read(state, _recruitmentLocked);
            bool ownedReadable = CoinCourierCampaignAccess.TryReadOwned(state, out bool owned);
            string lockText = unknown.RecruitmentLocked
                ? (recruitment ? "招募结果待确认 · 已锁定（不退款不重试）" : "招募记录结果未知 · 已锁定（不退款不重试）")
                : null;
            string fundsText = unknown.PurseUnknown
                ? FaultKindText(unknown.PurseFaultKind) + " · 已冻结（余额保留 " + unknown.PurseCoins + "）"
                : null;
            string persistenceText = availability.Kind == CoinCourierAvailability.PersistenceFault
                ? "存档捕获故障" + DetailSuffix(availability.Detail)
                : null;
            string blocker = BlockerText(availability.Kind);
            if (recruitment)
            {
                if (lockText != null)
                    return JoinFault(lockText, persistenceText, blocker == null ? null : blocker + " · 暂不可招募", null);
            }
            else if (unknown.RecruitmentLocked || unknown.PurseUnknown)
            {
                string lead = unknown.RecruitmentLocked ? lockText
                    : ownedReadable && owned ? "已招募"
                    : null;
                return JoinFault(lead, fundsText, persistenceText, blocker);
            }
            if (persistenceText != null)
                return recruitment ? persistenceText + " · 暂不可招募" : persistenceText + " · 交易已冻结";
            if (!ownedReadable)
                return recruitment ? "招募状态不可读 · 暂不可招募" : "存档状态不可读 · 交易已冻结";
            CoinCourierPurse purse = null;
            if (owned && !CoinCourierCampaignAccess.TryReadPurse(state, out purse))
                return "已招募 · 钱袋不可读";
            string baseText;
            if (owned)
                baseText = recruitment ? "已招募" : "已招募 · 钱袋 " + purse.Coins + "/" + PurseCapacity;
            else
                baseText = recruitment ? "招募点：" + RecruitPrice + " 金币" : "未招募 · 招募价 " + RecruitPrice + " 币";
            if (blocker == null) return baseText;
            if (owned) return baseText + " · " + blocker + (recruitment ? " · 暂不可招募" : "");
            return recruitment ? blocker + " · 暂不可招募" : baseText + " · " + blocker;
        }
        catch (Exception)
        {
            return "状态不可用";
        }
    }

    /// <summary>
    /// 当前已确认身份的只读未知投影（唯一实现，状态/国库两行共用的读取；行内呈现各自取舍）：
    /// 招募锁 + 钱袋未决故障。只读、不缓存、不新增游戏条件；正常在途 pending 不算 unknown。
    /// 读取失败按"无未知"处理，绝不据此改变交易规则。
    /// </summary>
    private readonly struct UnknownProjection
    {
        internal readonly bool RecruitmentLocked;
        internal readonly bool PurseUnknown;
        internal readonly int PurseCoins;
        internal readonly CoinCourierFaultKind PurseFaultKind;

        private UnknownProjection(bool recruitmentLocked, bool purseUnknown, int purseCoins,
            CoinCourierFaultKind purseFaultKind)
        {
            RecruitmentLocked = recruitmentLocked;
            PurseUnknown = purseUnknown;
            PurseCoins = purseCoins;
            PurseFaultKind = purseFaultKind;
        }

        internal static UnknownProjection Read(ICoinCourierCampaignState state, bool recruitmentLocked)
        {
            if (CoinCourierCampaignAccess.TryReadPurse(state, out CoinCourierPurse purse) && purse.IsFaulted)
                return new UnknownProjection(recruitmentLocked, true, purse.Coins, purse.Fault.Kind);
            return new UnknownProjection(recruitmentLocked, false, 0, CoinCourierFaultKind.None);
        }
    }

    /// <summary>钱袋未决故障的如实命名（取币/配送两种未知），绝不猜结果。</summary>
    private static string FaultKindText(CoinCourierFaultKind kind)
        => kind == CoinCourierFaultKind.BagUnknown ? "取币结果未知" : "配送结果未知";

    /// <summary>把非空片段按固定顺序拼成一行（避免数组/params 分配；UI 专用）。</summary>
    private static string JoinFault(string first, string second, string third, string fourth)
    {
        string result = null;
        if (first != null) result = first;
        if (second != null) result = result == null ? second : result + " · " + second;
        if (third != null) result = result == null ? third : result + " · " + third;
        if (fourth != null) result = result == null ? fourth : result + " · " + fourth;
        return result;
    }

    /// <summary>
    /// 状态文案的唯一评估读取：state 存在时读它；state==null 时即时向唯一 owner
    /// （Persistence）核对"当前 global 是否已关闭"，否则 NotBound。不缓存、不发布。
    /// </summary>
    private static bool TryReadStatusAvailability(ICoinCourierCampaignState state, out CoinCourierAvailabilityInfo info)
    {
        if (state == null)
        {
            if (CoinCourierPersistence.TryGetCurrentClosedDiagnostic(out info)) return true;
            info = CoinCourierAvailabilityInfo.Of(CoinCourierAvailability.NotBound);
            return true;
        }
        return CoinCourierCampaignAccess.TryReadAvailability(state, out info);
    }

    /// <summary>交易门的中性说明：只有精确 Menu 或 Playing 且时标暂停才叫"暂停"。</summary>
    private static string BlockerText(CoinCourierAvailability kind)
    {
        switch (kind)
        {
            case CoinCourierAvailability.Ready:
            case CoinCourierAvailability.PersistenceFault:
            case CoinCourierAvailability.Closed:
            case CoinCourierAvailability.ReadFault:
                return null;
            case CoinCourierAvailability.Online: return "当前联机状态不可用";
            case CoinCourierAvailability.NoAuthority: return "当前无主机权限";
            case CoinCourierAvailability.WorldUnavailable: return "世界未就绪";
            case CoinCourierAvailability.Loading: return "游戏加载中";
            case CoinCourierAvailability.Menu:
            case CoinCourierAvailability.Paused: return "游戏已暂停";
            case CoinCourierAvailability.Saving: return "保存中";
            case CoinCourierAvailability.NotBound: return "存档身份待确认";
            case CoinCourierAvailability.Unsupported: return "当前存档模式不可用";
            default: return "暂不可交易";
        }
    }

    /// <summary>身份/存档故障文本：真实故障绝不降级成"暂停后可恢复"。</summary>
    private static string FaultText(CoinCourierAvailabilityInfo info, bool recruitment)
    {
        string tail = recruitment ? "暂不可招募" : "交易已冻结";
        switch (info.Kind)
        {
            case CoinCourierAvailability.Closed:
                return "存档记录损坏" + DetailSuffix(info.Detail) + " · " + tail;
            case CoinCourierAvailability.PersistenceFault:
                return "存档捕获故障" + DetailSuffix(info.Detail) + " · " + tail;
            default:
                return "存档状态不可读 · " + tail;
        }
    }

    private static string DetailSuffix(string detail)
    {
        if (string.IsNullOrEmpty(detail)) return "";
        return "（" + (detail.Length > 48 ? detail.Substring(0, 48) : detail) + "）";
    }

    /// <summary>
    /// 国库装币状态的独立解释：先复用同一详细评估的阻断投影与同一未知投影（资金未决优先），
    /// 全部通过后才报告国库登记是否已连接——"已连接"不承诺可取或余额充足，也不参与任何
    /// 交易门；读取异常只影响本行文本。产品文案不暴露内部实现 ID。
    /// </summary>
    internal static string TreasuryStatusText
    {
        get
        {
            try
            {
#if BIE || (ANDROID && IL2CPP)
                if (CoinCourierNetwork.IsOnlineClient) return CoinCourierNetwork.ClientTreasuryStatusText;
#endif
                if (!FeatureEnabled) return "已关闭";
                ICoinCourierCampaignState state = _state;
                if (!TryReadStatusAvailability(state, out CoinCourierAvailabilityInfo availability))
                    return "存档状态不可读 · 装袋已冻结";
                switch (availability.Kind)
                {
                    case CoinCourierAvailability.Closed:
                        return "存档记录损坏" + DetailSuffix(availability.Detail) + " · 装袋已冻结";
                    case CoinCourierAvailability.ReadFault:
                        return "存档状态不可读 · 装袋已冻结";
                    case CoinCourierAvailability.NotBound:
                        return "存档身份待确认 · 装袋已冻结";
                    case CoinCourierAvailability.Unsupported:
                        return "当前存档模式不可用 · 装袋已冻结";
                }
                // 身份已确认：资金未决（unknown）优先于暂停/保存/连接状态。
                UnknownProjection unknown = UnknownProjection.Read(state, false);
                string fundsText = unknown.PurseUnknown
                    ? FaultKindText(unknown.PurseFaultKind) + " · 已冻结（余额保留 " + unknown.PurseCoins + "）"
                    : null;
                string persistenceText = availability.Kind == CoinCourierAvailability.PersistenceFault
                    ? "存档捕获故障" + DetailSuffix(availability.Detail)
                    : null;
                string blocker = BlockerText(availability.Kind);
                if (fundsText != null)
                    return JoinFault(fundsText, persistenceText, blocker, null);
                if (persistenceText != null)
                    return JoinFault(persistenceText, "装袋已冻结", blocker, null);
                if (blocker != null) return blocker + " · 暂不能装袋";
                Managers managers = Managers.Inst;
                Kingdom kingdom = managers != null ? managers.kingdom : null;
                if (CoinCourierBankScope.TryGetCurrentAuthorityBanker(kingdom, out Banker banker,
                        out CoinCourierBankReason reason) && banker != null)
                    return "国库已连接";
                return BankReasonText(reason) + " · 暂不能装袋";
            }
            catch (Exception)
            {
                return "国库状态不可读";
            }
        }
    }

    private static string BankReasonText(CoinCourierBankReason reason)
    {
        switch (reason)
        {
            case CoinCourierBankReason.ModDisabled: return "已关闭";
            case CoinCourierBankReason.NoWorldAuthority: return "无主机权限";
            case CoinCourierBankReason.NotPlaying:
            case CoinCourierBankReason.UnknownBiome: return "世界未就绪";
            case CoinCourierBankReason.PostboxMissing:
            case CoinCourierBankReason.EntryMissing: return "银行登记未就绪";
            case CoinCourierBankReason.EntryMismatch:
            case CoinCourierBankReason.NativeConflict: return "银行身份不一致";
            case CoinCourierBankReason.BankerUnavailable: return "银行当前不可用";
            case CoinCourierBankReason.ReadFault: return "银行状态不可读";
            default: return "银行不可用";
        }
    }

    /// <summary>仅视觉角色的材质参照（只读；优先当前权威银行家，其次任一本岛骑士）。排序不再
    /// 取自参考：自有角色固定 numeric layer0/order1，material/参考缺失时走既有 fallback。</summary>
    internal static SpriteRenderer ResolveVisualReference()
    {
        try
        {
            Managers managers = Managers.Inst;
            Kingdom kingdom = managers != null ? managers.kingdom : null;
#if BIE || (ANDROID && IL2CPP)
            if (CoinCourierNetwork.IsOnlineClient)
            {
                var reference = kingdom?.banker?.GetComponentInChildren<SpriteRenderer>(true);
                if (reference != null) return reference;
            }
            else
#endif
            if (CoinCourierBankScope.TryGetCurrentAuthorityBanker(kingdom, out Banker banker,
                    out CoinCourierBankReason _) && banker != null && banker.gameObject != null)
            {
                SpriteRenderer renderer = banker.GetComponentInChildren<SpriteRenderer>();
                if (renderer != null) return renderer;
            }
            Knight[] knights = UnitScanCache.GetKnights();
            if (knights != null)
            {
                for (int i = 0; i < knights.Length; i++)
                {
                    Knight knight = knights[i];
                    if (knight == null || knight.gameObject == null) continue;
#if BIE || (ANDROID && IL2CPP)
                    SpriteRenderer renderer = knight.GetComponentInChildren<SpriteRenderer>(true);
#else
                    SpriteRenderer renderer = knight.GetComponentInChildren<SpriteRenderer>();
#endif
                    if (renderer != null) return renderer;
                }
            }
        }
        catch (Exception)
        {
        }
        return null;
    }

    internal static void Tick()
    {
        try
        {
#if BIE || (ANDROID && IL2CPP)
            if (CoinCourierNetwork.IsOnlineClient)
            {
                if (S.View != null || S.Layer != null || S.Probe != null) ClearScene("client");
                CoinCourierNetwork.Tick();
                CoinCourierShop.Tick();
                return;
            }
            ClearClientPresentation();
#endif
            float delta = GameDelta();
            // ModPanel / Android drive the shared teleport FX. The courier owns coin-flight ticks.
            CoinCourierCoinFlight.Tick(delta);
            TickCore(delta);
#if BIE || (ANDROID && IL2CPP)
            CoinCourierNetwork.Tick();
#endif
        }
        catch (Exception e)
        {
            LogOnce("tick-" + e.GetType().Name, "tick failed: " + e.GetType().Name);
        }
    }

    private static float GameTimeNow()
#if IL2CPP
        => Il2CppFastRead.TimeNow();
#else
        => Time.time;
#endif

    private static float GameDelta()
    {
        try
        {
#if BIE && IL2CPP && !ANDROID
            if (FrameWorldContext.TimeScale <= 0f) return 0f;
            float delta = FrameWorldContext.DeltaTime;
#elif IL2CPP
            if (Il2CppFastRead.TimeScale() <= 0f) return 0f;
            float delta = Il2CppFastRead.DeltaTime();
#else
            if (Time.timeScale <= 0f) return 0f;
            float delta = Time.deltaTime;
#endif
            if (!float.IsFinite(delta) || delta < 0f) return 0f;
            // 卡帧上限：阶段/表现绝不在一帧内跳过多段；进入动作仍由状态机保证一次。
            return delta > 0.25f ? 0.25f : delta;
        }
        catch (Exception)
        {
            return 0f;
        }
    }

    private static void TickCore(float delta)
    {
        CoinCourierShop.Tick();
#if BIE && IL2CPP && !ANDROID
        World world = FrameWorldContext.World;
        Kingdom kingdom = FrameWorldContext.Kingdom;
        Transform layer = FrameWorldContext.Layer;
        bool context = Il2CppFastRead.IsLive(FrameWorldContext.Game) && Il2CppFastRead.IsLive(world)
            && Il2CppFastRead.IsLive(kingdom) && Il2CppFastRead.IsLive(layer);
#else
#if IL2CPP
        Managers managers = Il2CppFastRead.ManagersInst();
#else
        Managers managers = Managers.Inst;
#endif
        bool context = TryContext(managers, out Kingdom kingdom, out Transform layer);
        World world = context ? managers.world : null;
#endif
        bool playing = false;
        bool menu = false;
        if (context)
        {
            try
            {
#if BIE && IL2CPP && !ANDROID
                Game.State state = FrameWorldContext.State;
#elif IL2CPP
                Game.State state = Il2CppFastRead.GameState(managers.game);
#else
                Game.State state = managers.game.state;
#endif
                playing = state == Game.State.Playing;
                menu = state == Game.State.Menu;
            }
            catch (Exception)
            {
            }
        }
        // 场景身份：驻留场景必须仍属同一 world/layer——暂停中的世界替换也是硬失效，立即清场。
        bool sceneIdentity = S.View == null
            || (context && _worldPtr == world.Pointer && _layerPtr == layer.Pointer);
        bool worldValid = context && (playing || menu) && sceneIdentity;
        bool timeScaleOk;
        bool hasAuth;
        bool online;
        bool saving;
#if BIE && IL2CPP && !ANDROID
        try { timeScaleOk = FrameWorldContext.TimeScale > 0f; } catch { timeScaleOk = false; }
        try { hasAuth = FrameWorldContext.HasWorldAuth; } catch { hasAuth = false; }
        try { online = FrameWorldContext.IsOnline; } catch { online = true; }
#elif IL2CPP
        try { timeScaleOk = Il2CppFastRead.TimeScale() > 0f; } catch (Exception) { timeScaleOk = false; }
        try { hasAuth = Il2CppFastRead.HasWorldAuth(); } catch (Exception) { hasAuth = false; }
        try { online = Il2CppFastRead.IsOnline(); } catch (Exception) { online = true; }
#else
        try { timeScaleOk = Time.timeScale > 0f; } catch (Exception) { timeScaleOk = false; }
        try { hasAuth = NetworkBigBoss.HasWorldAuth; } catch (Exception) { hasAuth = false; }
        try { online = NetworkBigBoss.IsOnline; } catch (Exception) { online = true; }
#endif
#if BIE && IL2CPP && !ANDROID
        try { saving = FrameWorldContext.IsSavingGame; } catch { saving = true; }
#elif IL2CPP
        try { saving = Il2CppFastRead.IsSavingGame(); } catch (Exception) { saving = true; }
#else
        try { saving = IslandSaveData.isSavingGame; } catch (Exception) { saving = true; }
#endif
        bool remoteMenu = false;
#if BIE || (ANDROID && IL2CPP)
        if (menu && hasAuth) remoteMenu = CoinCourierNetwork.RemoteMenuOpen(Managers.Inst?.game);
#endif
        bool paused = !timeScaleOk || (menu && !remoteMenu);
        bool bound = _state != null;
        bool ready = false;
        bool owned = false;
        bool faulted = false;
        CoinCourierPurse purse = null;
        if (bound) CoinCourierCampaignAccess.TryReadEconomy(_state, out ready, out owned, out purse, out faulted);
        // 先硬身份/权限/世界失效（清场），再暂停/保存/未就绪/故障（原地冻结）；Ready=false 不清 state、不动余额。
        CoinCourierBehaviorGate gate = CoinCourierGates.EvaluateBehavior(FeatureEnabled, hasAuth, online,
            worldValid, bound, owned, paused, saving, ready, faulted);
        if (gate != CoinCourierBehaviorGate.Open)
        {
#if BIE || (ANDROID && IL2CPP)
            _hostActorPaused = true;
#endif
            HandleGate(gate);
            return;
        }
        if (purse == null)
        {
            ClearScene("purse-missing");
            return;
        }
        if (!EnsureScene(world.Pointer, kingdom, layer)) return;
#if BIE || (ANDROID && IL2CPP)
        _hostActorPaused = false;
#endif
        TickBehavior(purse, kingdom, delta);
        RenderCurrent();
    }

    private static void HandleGate(CoinCourierBehaviorGate gate)
    {
        if (CoinCourierSceneLifecycle.ShouldClearScene(gate))
        {
            ClearScene(gate.ToString());
            return;
        }
        if (CoinCourierSceneLifecycle.ShouldFreezeInPlace(gate))
        {
            if (gate == CoinCourierBehaviorGate.Faulted) LogFrozenOnce("purse-faulted");
            RenderCurrent();
            return;
        }
        RenderCurrent();
    }

    private static bool TryContext(Managers managers, out Kingdom kingdom, out Transform layer)
    {
        kingdom = null;
        layer = null;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(managers) || !Il2CppFastRead.IsLive(managers.game)) return false;
        World world = managers.world;
        Kingdom currentKingdom = managers.kingdom;
        Transform currentLayer = Il2CppFastRead.IsLive(world) ? world.gameLayer : null;
        if (!Il2CppFastRead.IsLive(currentKingdom) || !Il2CppFastRead.IsLive(currentLayer)) return false;
        kingdom = currentKingdom;
        layer = currentLayer;
#else
        if (managers == null || managers.game == null || managers.world == null
            || managers.kingdom == null || managers.world.gameLayer == null) return false;
        kingdom = managers.kingdom;
        layer = managers.world.gameLayer;
#endif
        return true;
    }

    private static bool EnsureScene(IntPtr world, Kingdom kingdom, Transform layer)
    {
        IntPtr layerPtr = layer.Pointer;

        // 世界/层换代才是硬失效：沿用原有的整场清理，随后走下面的完整初始化。
        if (S.View != null && (_worldPtr != world || _layerPtr != layerPtr))
            ClearScene("world-change");

        // 同 world 纯视觉失效（root/transform/renderer 任一原生对象被回收，fake-null）：
        // 只替换自有显示对象——行为相位/ActionConsumed/Plan/Sent/VisitDeadline/目标/冷却/purse
        // 全部原样保留，绝不走 ClearScene。创建失败时保留旧句柄作"本世界已初始化"的标记，
        // 按 ViewRetrySeconds 节奏有界重试，绝不做每帧的创建尝试。
        if (S.View != null && !IsViewLive(S.View))
        {
            if (GameTimeNow() < _viewRetryAt) return false;
            if (TryReplaceView(layer)) return true;
            _viewRetryAt = GameTimeNow() + ViewRetrySeconds;
            return false;
        }
        if (S.View != null) return true;

        if (!CoinCourierGround.TryResolveHome(kingdom, out float homeX, out float homeY))
        {
            LogOnce("home", "courier home unavailable; waiting for ground at the campfire");
            return false;
        }
        CoinCourierView view = CoinCourierVisuals.Create(layer, ResolveVisualReference());
        if (view == null) return false;   // 表现层已一次性告警，fail-closed
        S.View = view;
        S.Layer = layer;
        S.HomeX = homeX;
        S.HomeY = homeY;
        S.CampfireX = kingdom.campfirePosition;
        S.GroundY = homeY;
        S.Position = new Vector3(homeX, homeY, layer.position.z);
        S.Facing = 1;
        S.Visible = true;
        S.Phase = CoinCourierPhase.Wait;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
        S.Target = null;
        S.TargetLife = 0;
        S.Sent = 0;
        S.StopDeliver = false;
        S.Travel = CoinCourierTravel.Bank;
        S.CheckAt = 0f;
        S.LeisureMotion = LeisureMotion.Pause;
        S.LeisureTargetX = homeX;
        S.LeisurePauseRemaining = CoinCourierTiming.LeisurePauseSeconds;
        S.LeisurePoseSeconds = 0f;
        S.LeisureWalkSeconds = 0f;
        S.LeisureBlockedRemaining = 0f;
        S.LeisureSide = 1;
        S.LeisureDaytime = false;
        _worldPtr = world;
        _layerPtr = layerPtr;
        return true;
    }

    /// <summary>自有 view 的原生后台是否全部存活：root/transform/renderer 任一 fake-null 即失效。</summary>
    private static bool ViewAlive()
    {
#if BIE || (ANDROID && IL2CPP)
        if (IsViewLive(_clientView)) return true;
#endif
        return IsViewLive(S.View);
    }

    private static bool IsViewLive(CoinCourierView view)
    {
        if (view == null || view.Destroyed) return false;
#if IL2CPP
        try { return Il2CppFastRead.IsLive(view.Root) && Il2CppFastRead.IsLive(view.Transform) && Il2CppFastRead.IsLive(view.Renderer); }
#else
        try { return view.Root != null && view.Transform != null && view.Renderer != null; }
#endif
        catch (Exception) { return false; }
    }

    /// <summary>
    /// 同 world 纯视觉替换：只重建显示句柄，行为相位/计划/冷却/钱包一律不动。
    /// 失败返回 false——旧句柄保留作"本世界已初始化"的标记，避免回落到初次初始化归零。
    /// </summary>
    private static bool TryReplaceView(Transform layer)
    {
        CoinCourierView replacement = CoinCourierVisuals.Create(layer, ResolveVisualReference());
        if (replacement == null) return false;
        CoinCourierView stale = S.View;
        S.View = replacement;
        S.Layer = layer;
        CoinCourierVisuals.Destroy(stale);   // 旧原生已回收时只清登记；根仍存活则真正销毁，避免残留
        _viewRetryAt = 0f;
        LogOnce("view-replaced", "display view rebuilt in place; behaviour state kept");
        return true;
    }

    /// <summary>同 world 纯视觉重建的有界重试节奏（秒）：失败后至少间隔这么久才再建 GO。</summary>
    private const float ViewRetrySeconds = 0.5f;

    // ---- 银行等待 / 取币 ----

    private static void TickBehavior(CoinCourierPurse purse, Kingdom kingdom, float delta)
    {
        switch (S.Phase)
        {
            case CoinCourierPhase.Wait:
                TickWait(purse, kingdom, delta);
                break;
            case CoinCourierPhase.Collect:
                TickCollect(purse, kingdom, delta);
                break;
            case CoinCourierPhase.JumpOut:
                TickFixed(delta, OnJumpComplete);
                break;
            case CoinCourierPhase.TeleportIn:
                TickTeleport(delta);
                break;
            case CoinCourierPhase.Fall:
                TickFall(delta);
                break;
            case CoinCourierPhase.Land:
                TickFixed(delta, EnterApproach);
                break;
            case CoinCourierPhase.Approach:
                TickApproach(delta);
                break;
            case CoinCourierPhase.Deliver:
                TickDeliver(purse, delta);
                break;
            case CoinCourierPhase.Frozen:
                if (!purse.IsFaulted) EnterWait();   // owner 解决未知结果后自然恢复
                break;
        }
    }

    private static void TickFixed(float delta, Action onComplete)
    {
        CoinCourierPhaseStep step = CoinCourierPhaseMachine.Step(S.Phase, S.Elapsed, delta, S.ActionConsumed);
        S.Elapsed += delta;
        if (step.Completed) onComplete();
    }

    private static void TickWait(CoinCourierPurse purse, Kingdom kingdom, float delta)
    {
        if (purse.IsFaulted)
        {
            EnterFrozen("purse-fault");
            return;
        }
#if IL2CPP
        float now = Il2CppFastRead.TimeNow();
#else
        float now = GameTimeNow();
#endif
        if (now >= S.CheckAt)
        {
            S.CheckAt = now + CoinCourierTiming.WaitCheckSeconds;
            if (TryStartVisit(purse)) return;
            if (purse.Coins < PurseCapacity && now >= _collectBlockedUntil)
            {
                Banker banker = CurrentBanker(kingdom);
                if (banker != null
                    && (!PatchEconomy_Banker.TryReadCourierStash(banker, out int coins) || coins > 0))
                {
                    if (AtHome()) EnterCollect();
                    else BeginLeisureReturn();
                    if (S.Phase == CoinCourierPhase.Collect) return;
                }
            }
        }
        TickLeisure(kingdom, delta, now);
    }

    private static Banker CurrentBanker(Kingdom kingdom)
    {
        try
        {
            if (kingdom == null) return null;
            return CoinCourierBankScope.TryGetCurrentAuthorityBanker(kingdom, out Banker banker,
                out CoinCourierBankReason _) ? banker : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool AtHome()
        => Math.Abs(S.Position.x - S.HomeX) <= 0.01f
            && Math.Abs(S.Position.y - S.HomeY) <= 0.05f;

    private static void BeginLeisureReturn()
    {
        if (S.LeisureMotion == LeisureMotion.Returning) return;
        S.LeisureMotion = LeisureMotion.Returning;
        S.LeisureTargetX = S.HomeX;
        S.LeisureBlockedRemaining = 0f;
        S.LeisureWalkSeconds = 0f;
    }

    /// <summary>
    /// 原地休闲时钟：只被有效 delta 推进，一个完整循环后回绕。夜间与走位探测失败
    /// 都只暂停/保持移动门，绝不清零该相位，因此原地 Idle→Leisure 连续播放。
    /// </summary>
    private static void AdvanceLeisurePose(float delta)
    {
        if (!(delta > 0f)) return;   // 暂停/非法 delta 不推进
        float next = S.LeisurePoseSeconds + delta;
        S.LeisurePoseSeconds = next >= LeisurePoseLoopSeconds ? next % LeisurePoseLoopSeconds : next;
    }

    /// <summary>Only this runtime moves the display root. Service checks stay in TickWait.</summary>
    private static void TickLeisure(Kingdom kingdom, float delta, float now)
    {
#if IL2CPP
        try { S.LeisureDaytime = Il2CppFastRead.IsLive(kingdom) && kingdom.isDaytime; }
#else
        try { S.LeisureDaytime = kingdom != null && kingdom.isDaytime; }
#endif
        catch (Exception) { S.LeisureDaytime = false; }
        if (!S.LeisureDaytime && !AtHome()) BeginLeisureReturn();

        if (S.LeisureMotion == LeisureMotion.Pause)
        {
            AdvanceLeisurePose(delta);
            if (!S.LeisureDaytime)
            {
                // 夜间不发起闲走（安全站位与偶遇门不变），原地循环照常播放。
                S.LeisurePauseRemaining = CoinCourierTiming.LeisurePauseSeconds;
                return;
            }
            S.LeisurePauseRemaining -= delta;
            if (S.LeisurePauseRemaining > 0f) return;
            float targetX = AtHome()
                ? S.HomeX + S.LeisureSide * CoinCourierTiming.LeisureRadius : S.HomeX;
            // A failed local probe leaves the courier standing. No search for a new site.
            if (!CoinCourierGround.TryStandable(S.Position.x, out float hereY)
                || Math.Abs(hereY - S.Position.y) > CoinCourierTiming.LeisureMaxGroundStep
                || !CoinCourierGround.TryStandable(targetX, out float targetY)
                || Math.Abs(targetY - S.Position.y) > CoinCourierTiming.LeisureMaxGroundStep
                || !TryReadEnemyNear(new Vector3(targetX, targetY, LayerZ()), out bool targetThreat)
                || targetThreat)
            {
                // 探测失败只重置走位节奏；原地循环相位保持连续（不再清零）。
                S.LeisurePauseRemaining = CoinCourierTiming.LeisurePauseSeconds;
                return;
            }
            S.LeisureTargetX = targetX;
            S.LeisureMotion = AtHome() ? LeisureMotion.Outbound : LeisureMotion.Returning;
            if (S.LeisureMotion == LeisureMotion.Outbound) S.LeisureSide = -S.LeisureSide;
            S.LeisureBlockedRemaining = 0f;
            S.LeisureWalkSeconds = 0f;
        }

        if (S.LeisureBlockedRemaining > 0f)
        {
            // 受阻驻留同样连续播 Idle→Leisure（不再冻结在 Idle 首帧）；移动门保持原样，
            // 到点后仍按原有节奏重试下一步。
            AdvanceLeisurePose(delta);
            S.LeisureBlockedRemaining -= delta;
            if (S.LeisureBlockedRemaining > 0f) return;
            S.LeisureBlockedRemaining = 0f;
        }
        if (!(delta > 0f)) return;
        if (!TryReadEnemyNear(S.Position, out bool currentThreat))
        {
            S.LeisureBlockedRemaining = CoinCourierTiming.WaitCheckSeconds;
            return;
        }
        if (currentThreat)
        {
            // The existing visible jump + hidden transfer is reserved for an actual threat.
            DepartHome("leisure-enemy");
            return;
        }
        float remaining = S.LeisureTargetX - S.Position.x;
        float maxStep = CoinCourierTiming.LeisureWalkSpeed * delta;
        float nextX = Math.Abs(remaining) <= maxStep
            ? S.LeisureTargetX : S.Position.x + (remaining > 0f ? maxStep : -maxStep);
        if (!CoinCourierGround.TryStandable(nextX, out float nextY)
            || Math.Abs(nextY - S.Position.y) > CoinCourierTiming.LeisureMaxGroundStep)
        {
            S.LeisureBlockedRemaining = CoinCourierTiming.WaitCheckSeconds;
            return;
        }
        Vector3 next = new Vector3(nextX, nextY, LayerZ());
        if (!TryReadEnemyNear(next, out bool nextThreat))
        {
            S.LeisureBlockedRemaining = CoinCourierTiming.WaitCheckSeconds;
            return;
        }
        if (nextThreat)
        {
            DepartHome("leisure-enemy");
            return;
        }
        S.Facing = remaining >= 0f ? 1 : -1;
        S.Position = next;
        S.LeisureWalkSeconds += delta * 0.35f; // short steps, slower than the delivery run
        if (nextX != S.LeisureTargetX) return;
        if (S.LeisureMotion == LeisureMotion.Returning && AtHome())
        {
            // Recheck a new Knight and current bank identity/funds on the next frame.
            S.CheckAt = now;
        }
        S.LeisureMotion = LeisureMotion.Pause;
        S.LeisurePauseRemaining = CoinCourierTiming.LeisurePauseSeconds;
        S.LeisurePoseSeconds = 0f;
        S.LeisureWalkSeconds = 0f;
    }

    private static void EnterWait()
    {
        S.Phase = CoinCourierPhase.Wait;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
        S.LeisureMotion = AtHome() ? LeisureMotion.Pause : LeisureMotion.Returning;
        S.LeisureTargetX = S.HomeX;
        S.LeisurePauseRemaining = CoinCourierTiming.LeisurePauseSeconds;
        S.LeisurePoseSeconds = 0f;
        S.LeisureWalkSeconds = 0f;
        S.LeisureBlockedRemaining = 0f;
    }

    private static void EnterCollect()
    {
        S.Phase = CoinCourierPhase.Collect;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
    }

    private static void EndCollect()
    {
        EnterWait();
        S.CheckAt = GameTimeNow();   // 立刻尝试起跳离场
    }

    private static void TickCollect(CoinCourierPurse purse, Kingdom kingdom, float delta)
    {
        CoinCourierPhaseStep step = CoinCourierPhaseMachine.Step(S.Phase, S.Elapsed, delta, S.ActionConsumed);
        if (step.Action == CoinCourierAction.BagOne)
        {
            S.ActionConsumed = true;
            CoinCourierResult result = CoinCourierEconomy.TryBagOneCoin(purse, CurrentBanker(kingdom), PurseCapacity);
            if (result.Applied)
            {
                BeginCoinFlight(BankCoinOrigin(), CoinBagPoint());
                if (purse.Coins >= PurseCapacity) EndCollect();
                return;
            }
            if (result.Status == CoinCourierStatus.Indeterminate || result.Reason == CoinCourierReason.Frozen)
            {
                EnterFrozen("bag-" + result.Reason);
                return;
            }
            if (result.Reason == CoinCourierReason.BankEmpty)
#if IL2CPP
                _collectBlockedUntil = Il2CppFastRead.TimeNow() + CoinCourierTiming.BankRetrySeconds;
#else
                _collectBlockedUntil = GameTimeNow() + CoinCourierTiming.BankRetrySeconds;
#endif
            else
#if IL2CPP
                _collectBlockedUntil = Il2CppFastRead.TimeNow() + CoinCourierTiming.WaitCheckSeconds;
#else
                _collectBlockedUntil = GameTimeNow() + CoinCourierTiming.WaitCheckSeconds;
#endif
            EndCollect();
            return;
        }
        S.Elapsed += delta;
        if (!step.Completed) return;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
        if (purse.Coins >= PurseCapacity) EndCollect();
    }

    // ---- 目标访问：离场/显形/落地/接近/配送 ----

    private static bool TryStartVisit(CoinCourierPurse purse)
    {
        int coins = purse.AvailableCoins;
        if (coins <= 0) return false;
        if (!CoinCourierTargeting.TrySelect(coins, GameTimeNow(), _lastServedSide, MaxCoinsPerVisit,
                NextEligibleAt, out Knight target, out CoinCourierRules.VisitPlan plan)) return false;
        if (target == null || plan.LifeId == 0 || plan.CoinsToSend <= 0) return false;
        if (plan.Side != -1 && plan.Side != 1) return false;   // 无有效朝向：不猜落点
        float targetX;
        try { targetX = target.transform.position.x; } catch (Exception) { return false; }
        // 骑士"后方"= 背离其 Side 朝向；side 无效/无法解出时拒绝，绝不退化成"营火右侧"。
        if (!CoinCourierPlacementRules.TryLandingX(targetX, plan.Side, out float landingX)) return false;
        if (!CoinCourierGround.TryStandable(landingX, out float groundY))
        {
            CooldownTarget(plan.LifeId, CoinCourierTiming.ThreatRetrySeconds);
            return false;
        }
        Vector3 spawn = new Vector3(landingX, groundY + CoinCourierTiming.LandingHeight, LayerZ());
        if (!CoinCourierGround.ObstacleFree(landingX, groundY + CoinCourierTiming.LandingHeight) || EnemyNear(spawn))
        {
            CooldownTarget(plan.LifeId, CoinCourierTiming.ThreatRetrySeconds);
            return false;
        }
        S.Target = target;
        S.TargetLife = plan.LifeId;
        S.TargetSide = plan.Side;
        S.Plan = plan;
        S.Sent = 0;
        S.StopDeliver = false;
        S.AbortVisit = false;
        S.TargetX = targetX;
        S.LandingX = landingX;
        S.VisitDeadlineAt = GameTimeNow() + CoinCourierTiming.VisitDeadlineSeconds;
        S.VisitMoved = 0f;
        S.GroundY = groundY;
        S.Facing = targetX >= S.Position.x ? 1 : -1;
        S.Travel = CoinCourierTravel.Target;
        _lastServedSide = plan.Side;
        EnterJump();
        return true;
    }

    private static void EnterJump()
    {
        S.Phase = CoinCourierPhase.JumpOut;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
        S.Visible = true;
    }

    private static void OnJumpComplete()
    {
        // 新一轮起跳：先清掉自己上一轮的两个句柄（绝不动共享池里别人的 effect）。
        CancelTeleportFx();
        // "原地收束"：Departure 在出发位置起播（必须在 S.Position 移到落点之前取样）。
        BeginTeleportFx(S.Position, CoinCourierTeleportDirection.Departure);
        if (S.Travel == CoinCourierTravel.Target)
        {
            S.Position = new Vector3(S.LandingX, S.GroundY + CoinCourierTiming.LandingHeight, LayerZ());
            S.Facing = S.TargetX >= S.Position.x ? 1 : -1;
        }
        else
        {
            S.Position = new Vector3(S.HomeX, S.HomeY, LayerZ());
            S.Facing = 1;
        }
        // "落点先线后人"：业务先落入隐藏传送相（位置/phase/可见性照旧），Arrival 再从该相起点开始
        // 增长，长度峰值对齐既有 TeleportSeconds 显形时刻；绝不新增业务等待。
        S.Phase = CoinCourierPhase.TeleportIn;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
        S.Visible = false;
        BeginTeleportFx(S.Position, CoinCourierTeleportDirection.Arrival);
    }

    private static void TickTeleport(float delta)
    {
        CoinCourierPhaseStep step = CoinCourierPhaseMachine.Step(S.Phase, S.Elapsed, delta, S.ActionConsumed);
        S.Elapsed += delta;
        if (!step.Completed) return;
        if (S.Travel == CoinCourierTravel.Target)
        {
            float targetX = TargetXNow();
            // 飞行前后 side 变化 → 原"后方"点已失效：带回银行，绝不按错误落点显形。
            if (CurrentSide(S.Target) != S.TargetSide)
            {
                SnapHome("side-changed");
                return;
            }
            if (!StillValidTarget()
                || !CoinCourierPlacementRules.WithinBudgetReach(targetX - S.Position.x)
                || EnemyNear(S.Position))
            {
                SnapHome("air-cancel");
                return;
            }
            // 空中再验一次落点：地面存在且高度未变（世界变化/新建筑一律放弃）。
            if (!CoinCourierGround.TryStandable(S.LandingX, out float groundNow)
                || Math.Abs(groundNow - S.GroundY) > 0.5f)
            {
                SnapHome("ground-changed");
                return;
            }
            // "目标上方显形"：Arrival 早已在 OnJumpComplete 起播，此刻正是它的长度峰值——
            // 不在这里重播/重启，也不取消出发端的 Departure（业务 phase/位置照旧）。
            S.SpawnY = S.Position.y;
            S.Phase = CoinCourierPhase.Fall;
            S.Elapsed = 0f;
            S.ActionConsumed = false;
            S.Visible = true;
            return;
        }
        // 回家显形同样不重播 Arrival（它已在 OnJumpComplete 于 home 位置起播并在此刻达峰）。
        S.Position = new Vector3(S.HomeX, S.HomeY, LayerZ());
        S.GroundY = S.HomeY;
        S.Facing = 1;
        S.Visible = true;
        EnterWait();
        S.CheckAt = GameTimeNow() + CoinCourierTiming.ArrivalPauseSeconds;
    }

    private static void TickFall(float delta)
    {
        S.Elapsed += delta;
        float height = CoinCourierPlacementRules.FallHeight(S.Elapsed, CoinCourierTiming.FallSeconds,
            S.SpawnY - S.GroundY);
        S.Position = new Vector3(S.Position.x, S.GroundY + height, S.Position.z);
        if (S.Elapsed < CoinCourierTiming.FallSeconds) return;
        S.Position = new Vector3(S.Position.x, S.GroundY, S.Position.z);
        S.Phase = CoinCourierPhase.Land;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
    }

    private static void EnterApproach()
    {
        // 预算/期限只在 visit 开始时冻结：阶段切换绝不重置。
        S.Phase = CoinCourierPhase.Approach;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
    }

    private static void TickApproach(float delta)
    {
        if (!StillValidTarget())
        {
            DepartHome("target-invalid");
            return;
        }
#if IL2CPP
        if (Il2CppFastRead.TimeNow() >= S.VisitDeadlineAt)
#else
        if (GameTimeNow() >= S.VisitDeadlineAt)
#endif
        {
            DepartHome("deadline");
            return;
        }
        if (EnemyNear(S.Position))
        {
            DepartHome("enemy");
            return;
        }
        float targetX = TargetXNow();
        float dx = targetX - S.Position.x;
        S.Facing = dx >= 0f ? 1 : -1;
        S.Elapsed += delta;   // 仅作 Run 动画时钟；期限用 VisitDeadlineAt，不用它计时
        if (CoinCourierPlacementRules.ApproachReached(dx))
        {
            EnterDeliver();
            return;
        }
        // 从冻结的 landingX 起最多 VisitMoveBudget：单步夹住剩余预算，绝不越界。
        float budgetLeft = CoinCourierPlacementRules.RemainingMoveBudget(S.VisitMoved);
        if (!(budgetLeft > 0f))
        {
            // 预算耗尽：仍在交接距离内就进入交接（首币可达），否则按原 Aborted 路径回银行。
            if (CoinCourierPlacementRules.WithinHandoffRange(dx))
            {
                EnterDeliver();
                return;
            }
            DepartHome("budget");
            return;
        }
        float step = CoinCourierTiming.RunSpeed * delta;
        if (step > budgetLeft) step = budgetLeft;
        float nextX = Math.Abs(dx) <= step ? targetX : S.Position.x + (dx >= 0f ? step : -step);
        S.VisitMoved += Math.Abs(nextX - S.Position.x);
        S.Position = new Vector3(nextX, S.GroundY, S.Position.z);
    }

    private static void EnterDeliver()
    {
        S.Phase = CoinCourierPhase.Deliver;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
        S.StopDeliver = false;
    }

    private static void TickDeliver(CoinCourierPurse purse, float delta)
    {
        CoinCourierPhaseStep step = CoinCourierPhaseMachine.Step(S.Phase, S.Elapsed, delta, S.ActionConsumed);
        if (step.Action == CoinCourierAction.DeliverOne)
        {
            S.ActionConsumed = true;
            // 每枚交接前复验：身份/朝向/配额/敌情/期限，任何一项不成立都不交接。
            if (!StillValidTarget() || CurrentSide(S.Target) != S.TargetSide || !PlanAllowsNext(purse)
#if IL2CPP
                || EnemyNear(S.Position) || Il2CppFastRead.TimeNow() >= S.VisitDeadlineAt)
#else
                || EnemyNear(S.Position) || GameTimeNow() >= S.VisitDeadlineAt)
#endif
            {
                S.StopDeliver = true;   // 目标失效/朝向改变/配额或钱包不允/敌近/超时：携余币回银行
                S.AbortVisit = true;
            }
            else
            {
                float dx = TargetXNow() - S.Position.x;
                // 一次 Approach→Deliver 之后不再追随：目标离开交接距离就结束本访问回银行（可完成部分补给）。
                if (!CoinCourierPlacementRules.WithinHandoffRange(dx))
                {
                    S.StopDeliver = true;
                    S.AbortVisit = true;   // 超距=确定未尝试：不 reserve、不打 Indeterminate、不退已送币
                }
                else
                {
                    CoinCourierResult result = CoinCourierEconomy.TryDeliverOne(purse, S.Target, S.TargetLife);
                    if (result.Applied)
                    {
                        S.Sent++;
                        BeginCoinFlight(CoinBagPoint(), TargetBagPoint());
                    }
                    else if (result.Status == CoinCourierStatus.Indeterminate || result.Reason == CoinCourierReason.Frozen)
                    {
                        EnterFrozen("deliver-" + result.Reason);
                        return;
                    }
                    else
                    {
                        S.StopDeliver = true;   // 明确拒绝（满钱包/目标失效）：余币带回银行
                        S.AbortVisit = true;
                    }
                }
            }
        }
        S.Elapsed += delta;
        if (!step.Completed) return;
        if (S.StopDeliver || S.Sent >= S.Plan.CoinsToSend || purse.AvailableCoins <= 0)
        {
            EndVisit(purse, S.AbortVisit
                ? CoinCourierVisitOutcome.Aborted
                : CoinCourierVisitOutcome.Completed);
            return;
        }
        S.Elapsed = 0f;
        S.ActionConsumed = false;
    }

    private static bool PlanAllowsNext(CoinCourierPurse purse)
    {
        try
        {
            Wallet wallet = S.Target.Wallet;
            if (wallet == null) return false;
            return CoinCourierRules.CanSendNextCoin(S.Plan, S.TargetLife, wallet.Coins, wallet.TotalCapacity,
                purse.AvailableCoins, S.Sent);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void EndVisit(CoinCourierPurse purse, CoinCourierVisitOutcome outcome)
    {
        bool aborted = outcome == CoinCourierVisitOutcome.Aborted;
        // 中止的骑士也进冷却：回银行后不会立刻再飞同一个（避免出-回-出的抖动）。
        if (S.TargetLife != 0)
            CooldownTarget(S.TargetLife, aborted ? CoinCourierTiming.ThreatRetrySeconds : KnightCooldown);
        S.Target = null;
        S.TargetLife = 0;
        S.Sent = 0;
        S.Plan = default;
        S.TargetSide = 0;
        S.VisitDeadlineAt = 0f;
        S.VisitMoved = 0f;
        // 只有正常完成且仍有可支配币才允许直接飞下一处；中止（敌情/失效/超距/拒绝）一律携币回银行。
        if (CoinCourierVisitPolicy.MayChainNextVisit(outcome, purse.AvailableCoins) && TryStartVisit(purse)) return;
        DepartHome(aborted ? "aborted" : "visit-done");
        S.AbortVisit = false;
    }

    private static void DepartHome(string reason)
    {
        if (S.TargetLife != 0) CooldownTarget(S.TargetLife, CoinCourierTiming.ThreatRetrySeconds);
        S.Target = null;
        S.TargetLife = 0;
        S.Sent = 0;
        S.Plan = default;
        S.TargetSide = 0;
        S.VisitMoved = 0f;
        S.StopDeliver = false;
        S.Travel = CoinCourierTravel.Bank;
        S.Facing = 1;
        EnterJump();
        if (!string.IsNullOrEmpty(reason) && reason != "visit-done")
            LogOnce("depart-" + reason, "visit returning to bank: " + reason);
    }

    /// <summary>空中/隐藏阶段取消：直接回银行显形（不做地面跳跃，避免在空中演跑步）。</summary>
    private static void SnapHome(string reason)
    {
        if (S.TargetLife != 0) CooldownTarget(S.TargetLife, CoinCourierTiming.ThreatRetrySeconds);
        S.Target = null;
        S.TargetLife = 0;
        S.Sent = 0;
        S.Plan = default;
        S.TargetSide = 0;
        S.VisitMoved = 0f;
        S.StopDeliver = false;
        S.Travel = CoinCourierTravel.Bank;
        S.Facing = 1;
        // 失效落点的旧表现先整体撤销（自己这一对句柄）；随后照旧即时回家/显形，绝不为视觉加等待。
        CancelTeleportFx();
        S.Position = new Vector3(S.HomeX, S.HomeY, LayerZ());
        S.GroundY = S.HomeY;
        S.Visible = true;
        // 兜底表现例外：先撤销失效落点的一对句柄，再按原路径即时回家显形（S.Visible 即刻为真），
        // 绝不为视觉新增业务等待。随后起的 Arrival 是常规入场动画：age 0 透明、按 .18 增长，
        // 与已经完成的即时显形并不对齐（人先出现、线随后淡入），不是"即时峰值 burst"。
        BeginTeleportFx(S.Position, CoinCourierTeleportDirection.Arrival);
        EnterWait();
        S.CheckAt = GameTimeNow() + CoinCourierTiming.ArrivalPauseSeconds;
        LogOnce("cancelled-" + reason, "visit cancelled: " + reason);
    }

    private static void EnterFrozen(string reason)
    {
        S.Phase = CoinCourierPhase.Frozen;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
        S.Visible = true;
        S.Target = null;
        S.TargetLife = 0;
        S.Sent = 0;
        S.Plan = default;
        S.TargetSide = 0;
        S.VisitMoved = 0f;
        S.StopDeliver = false;
        LogFrozenOnce(reason);
    }

    private static void LogFrozenOnce(string reason)
    {
        if (_frozenLogged) return;
        _frozenLogged = true;
        try
        {
            KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning(
                "[CoinCourier] economy frozen; balance retained: " + reason);
        }
        catch (Exception)
        {
        }
    }

    // ---- 目标有效性 / 敌情 / 冷却 ----

    private static bool StillValidTarget()
    {
        if (S.Target == null || S.TargetLife == 0) return false;
        try
        {
            return CoinCourierTargeting.IsCurrentDeliveryCandidate(S.Target, S.TargetLife, out Wallet wallet)
                && wallet != null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>骑士当前朝向侧（±1，与 plan.Side 同语义）；读不到/无效返回 0（调用方据此拒绝/取消）。</summary>
    private static int CurrentSide(Knight knight)
    {
        try
        {
            if (knight == null) return 0;
            Side side = knight.side;
            if (side == Side.Left) return -1;
            if (side == Side.Right) return 1;
            return 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static float TargetXNow()
    {
        try { return S.Target != null ? S.Target.transform.position.x : S.TargetX; }
        catch (Exception) { return float.NaN; }
    }

    private static bool EnemyNear(Vector3 point)
        => !TryReadEnemyNear(point, out bool near) || near;

    /// <summary>Keep unknown distinct for leisure; delivery retains its fail-closed wrapper.</summary>
    private static bool TryReadEnemyNear(Vector3 point, out bool near)
    {
        near = false;
        try
        {
            EnsureProbe();
#if IL2CPP
            if (!Il2CppFastRead.IsLive(S.Probe)) return false;
            Il2CppFastRead.TransformSetPosition(S.Probe, point);
            Vector3 scale = Il2CppFastRead.LocalScale(S.Probe);
            if (scale.x != 1f || scale.y != 1f || scale.z != 1f)
                Il2CppFastRead.TransformSetLocalScale(S.Probe, new Vector3(1f, 1f, 1f));
#else
            if (S.Probe == null) return false;
            S.Probe.position = point;
            S.Probe.localScale = Vector3.one;
#endif
            if (_enemyMask == 0) _enemyMask = LayerMask.GetMask("Enemies");
            if (_enemyMask == 0) return false;
            // 与武士冲刺同一已验证 API：局部矩形扫描，绝不全场遍历。
            GameObject closest = Scanner.ScanClosest(S.Probe, CoinCourierTiming.ThreatRadius, _enemyMask,
                null, CoinCourierTiming.ThreatRadius, 1f, true);
#if IL2CPP
            near = Il2CppFastRead.IsLive(closest);
#else
            near = closest != null;
#endif
            return true;
        }
        catch (Exception e)
        {
            LogOnce("enemy-scan-" + e.GetType().Name, "enemy scan unavailable: " + e.GetType().Name);
            return false;
        }
    }

    private static void EnsureProbe()
    {
#if IL2CPP
        if (Il2CppFastRead.IsLive(S.Probe)) return;
#else
        if (S.Probe != null) return;
#endif
        try
        {
            Transform parent = S.Layer;
            GameObject probe = new GameObject("KEM_CoinCourierProbe");
            if (parent != null) probe.transform.SetParent(parent, false);
            probe.transform.position = S.Position;
            S.Probe = probe.transform;
        }
        catch (Exception e)
        {
            S.Probe = null;
            LogOnce("probe-" + e.GetType().Name, "probe create failed: " + e.GetType().Name);
        }
    }

    private static void CooldownTarget(long life, float seconds)
    {
        if (life == 0) return;
        if (!CoinCourierRules.TryNextEligibleAt(GameTimeNow(), seconds, out float readyAt)) return;
        // 只延后不提前：已有的更长冷却（访问完成）绝不被取消路径缩短。
        if (NextEligibleAt.TryGetValue(life, out float current) && current >= readyAt) return;
        NextEligibleAt[life] = readyAt;
        if (NextEligibleAt.Count > CoinCourierTiming.NextEligibleCapacity) PruneEligible(GameTimeNow());
    }

    private static void PruneEligible(float now)
    {
        PruneBuffer.Clear();
        foreach (KeyValuePair<long, float> pair in NextEligibleAt)
        {
            if (pair.Value <= now) PruneBuffer.Add(pair.Key);
        }
        for (int i = 0; i < PruneBuffer.Count; i++) NextEligibleAt.Remove(PruneBuffer[i]);
        if (NextEligibleAt.Count > CoinCourierTiming.NextEligibleCapacity) NextEligibleAt.Clear();
    }

#if BIE || (ANDROID && IL2CPP)
    private static bool _hostActorPaused;
    private static CoinCourierView _clientView;
    private static CoinCourierFxHandle _clientFxDepartHandle, _clientFxArriveHandle;
    private static uint _clientMotionVersion;
    private static float _clientPosePhase, _clientViewRetryAt;
    private static bool _clientVisible;

    internal static bool TryCaptureHostMotion(out CoinCourierSync.Motion motion)
    {
        motion = default;
        if (!IsViewLive(S.View)) return false;
        float phase = S.Elapsed;
        var pose = PoseFor(S.Phase, ref phase);
        CoinCourierSync.MotionFlags flags = 0;
        if (S.Visible) flags |= CoinCourierSync.MotionFlags.Visible;
        if (S.Facing >= 0) flags |= CoinCourierSync.MotionFlags.FacingRight;
        if (_hostActorPaused || S.Phase == CoinCourierPhase.Frozen) flags |= CoinCourierSync.MotionFlags.Paused;
        motion = new CoinCourierSync.Motion(flags, (byte)pose, S.Position.x, S.Position.y, phase);
        return motion.Valid;
    }

    internal static CoinCourierSync.Snapshot CaptureHostStatus()
    {
        CoinCourierSync.Flags flags = 0;
        var availability = CoinCourierAvailability.NotBound;
        var bankReason = CoinCourierReason.None;
        int coins = 0;
        Vector3 shop = default;
        if (FeatureEnabled)
        {
            flags |= CoinCourierSync.Flags.Active;
            availability = TryReadStatusAvailability(_state, out var info) ? info.Kind : CoinCourierAvailability.ReadFault;
            if (IdentityConfirmed)
            {
                if (RecruitmentOwned) flags |= CoinCourierSync.Flags.Owned;
                if (RecruitmentLocked) flags |= CoinCourierSync.Flags.RecruitmentLocked;
                if (CoinCourierCampaignAccess.TryReadPurse(_state, out var purse))
                {
                    coins = purse.Coins;
                    if (purse.IsFaulted) flags |= CoinCourierSync.Flags.PurseFaulted;
                }
            }
            if (CoinCourierShop.TryGetHostShopSnapshot(out bool canPay, out shop))
            {
                flags |= CoinCourierSync.Flags.ShopActive;
                if (canPay) flags |= CoinCourierSync.Flags.ShopCanPay;
            }
            else shop = default;

            if (CoinCourierBankScope.TryGetCurrentAuthorityBanker(Managers.Inst?.kingdom, out _, out var reason))
                flags |= CoinCourierSync.Flags.BankConnected;
            else bankReason = reason switch
            {
                CoinCourierBankReason.ReadFault => CoinCourierReason.BankUnreadable,
                CoinCourierBankReason.NoWorldAuthority => CoinCourierReason.NoAuthority,
                CoinCourierBankReason.NotPlaying => CoinCourierReason.WorldNotReady,
                _ => CoinCourierReason.BankGateClosed,
            };
        }
        return new CoinCourierSync.Snapshot(flags, availability, bankReason, (byte)RecruitPrice,
            (byte)Math.Clamp(coins, 0, 255), (byte)PurseCapacity, shop.x, shop.y, shop.z, default);
    }

    internal static string AvailabilityText(CoinCourierAvailability availability) => availability switch
    {
        CoinCourierAvailability.Closed => "主机存档记录损坏",
        CoinCourierAvailability.PersistenceFault => "主机存档捕获故障",
        CoinCourierAvailability.ReadFault => "主机状态不可读",
        _ => BlockerText(availability) ?? "已就绪",
    };

    internal static void SyncClientPresentation(Transform layer, CoinCourierSync.Engine sync)
    {
        if (layer == null || !CoinCourierNetwork.ClientActive
            || sync.ClientSnapshot?.Has(CoinCourierSync.Flags.ActorPresent) != true)
        {
            ClearClientPresentation();
            while (sync.TryDequeueFx(out _)) { }
            return;
        }

        bool newView = !IsViewLive(_clientView);
        if (newView)
        {
            if (Time.unscaledTime < _clientViewRetryAt) return;
            CoinCourierVisuals.Destroy(_clientView);
            _clientView = CoinCourierVisuals.Create(layer, ResolveVisualReference());
            if (_clientView == null)
            {
                _clientViewRetryAt = Time.unscaledTime + ViewRetrySeconds;
                return;
            }
        }

        var motion = sync.ClientMotion;
        bool visible = motion.Has(CoinCourierSync.MotionFlags.Visible);
        bool playing = CoinCourierNetwork.ClientPlaying;
        float delta = playing ? GameDelta() : 0f;
        if (newView || _clientMotionVersion != sync.ClientMotionVersion)
        {
            _clientMotionVersion = sync.ClientMotionVersion;
            _clientPosePhase = motion.Phase;
        }
        else if (!motion.Has(CoinCourierSync.MotionFlags.Paused)) _clientPosePhase += delta;

        float z = layer.position.z;
        var target = new Vector3(motion.X, motion.Y, z);
        var current = _clientView.Transform.position;
        bool snap = newView || (visible && !_clientVisible) || (target - current).sqrMagnitude > 2.25f;
        Vector3 position = snap ? target : Vector3.Lerp(current, target, 1f - Mathf.Exp(-16f * delta));
        RenderView(_clientView, position, motion.Has(CoinCourierSync.MotionFlags.FacingRight),
            (CoinCourierPose)motion.Pose, _clientPosePhase, visible);
        _clientVisible = visible;

        var renderer = _clientView.Renderer;
        while (sync.TryDequeueFx(out var fx))
        {
            if (fx.Kind == CoinCourierSync.FxKind.CancelTeleportFx)
            {
                CancelOwnedFx(ref _clientFxDepartHandle);
                CancelOwnedFx(ref _clientFxArriveHandle);
            }
            else if (playing) PlayClientFx(fx, z, renderer);
        }
        CoinCourierCoinFlight.Tick(delta);
    }

    private static void PlayClientFx(CoinCourierSync.FxEvent fx, float z, SpriteRenderer renderer)
    {
        var position = new Vector3(fx.X, fx.Y, z);
        int layer = renderer.sortingLayerID, order = renderer.sortingOrder;
        if (fx.Kind == CoinCourierSync.FxKind.CoinFlight)
        {
            CoinCourierCoinFlight.Begin(position, new Vector3(fx.ToX, fx.ToY, z), layer, order + 1, renderer.sharedMaterial);
            return;
        }
        var direction = fx.IsArrival ? CoinCourierTeleportDirection.Arrival : CoinCourierTeleportDirection.Departure;
        var handle = CoinCourierTeleportFx.Begin(position, TeleportColor(), 1f, layer, order, CoinCourierTeleportStyle.Vertical,
            direction, CoinCourierTiming.TeleportSeconds, renderer);
        if (fx.IsArrival) _clientFxArriveHandle = handle;
        else _clientFxDepartHandle = handle;
    }

    internal static void ClearClientPresentation()
    {
        if (_clientView != null)
        {
            CoinCourierVisuals.Destroy(_clientView);
            _clientView = null;
            CoinCourierCoinFlight.Clear();
        }
        CancelOwnedFx(ref _clientFxDepartHandle);
        CancelOwnedFx(ref _clientFxArriveHandle);
        _clientMotionVersion = 0;
        _clientVisible = false;
        _clientViewRetryAt = 0f;
    }
#endif

    // ---- 表现 ----

    private static float LayerZ()
    {
#if IL2CPP
        try { return Il2CppFastRead.IsLive(S.Layer) ? Il2CppFastRead.Position(S.Layer).z : 0f; }
#else
        try { return S.Layer != null ? S.Layer.position.z : 0f; }
#endif
        catch (Exception) { return 0f; }
    }

    private static int SortingLayer()
    {
        try { return S.View != null && S.View.Renderer != null ? S.View.Renderer.sortingLayerID : 0; }
        catch (Exception) { return 0; }
    }

    private static int SortingOrder()
    {
        try { return S.View != null && S.View.Renderer != null ? S.View.Renderer.sortingOrder : 0; }
        catch (Exception) { return 0; }
    }

    private static void BeginCoinFlight(Vector3 from, Vector3 to)
    {
        CoinCourierCoinFlight.Begin(from, to, SortingLayer(), SortingOrder() + 1, CurrentViewMaterial());
#if BIE || (ANDROID && IL2CPP)
        CoinCourierNetwork.BroadcastCoinFlight(from.x, from.y, to.x, to.y);
        CoinCourierNetwork.NotifyHostDirty();
#endif
    }

    private static Color TeleportColor()
        => new Color(0.95f, 0.82f, 0.42f, 0.85f);

    /// <summary>只持有/取消自己的句柄：共享 FX 池中的其他业务 effect 绝不受影响。
    /// 哥布林传送显式用竖纹（Vertical）；出发/到达是各自独立的一代，Begin 到达绝不取消出发。
    /// 身体来源取当前 View 的 renderer（fit 只用其 sprite/pivot/PPU/scale，不读世界 bounds/中心，
    /// 因此 OnJumpComplete 时 transform 尚在旧位置也不影响）；取不到/解析失败返回无效 FX，业务照旧。</summary>
    private static void BeginTeleportFx(Vector3 position, CoinCourierTeleportDirection direction)
    {
        try
        {
            SpriteRenderer body = null;
            try { body = S.View != null ? S.View.Renderer : null; } catch (Exception) { body = null; }
            CoinCourierFxHandle handle = CoinCourierTeleportFx.Begin(position, TeleportColor(), 1f,
                SortingLayer(), SortingOrder(), CoinCourierTeleportStyle.Vertical,
                direction, CoinCourierTiming.TeleportSeconds, body);
            if (direction == CoinCourierTeleportDirection.Arrival) _fxArriveHandle = handle;
            else _fxDepartHandle = handle;
#if BIE || (ANDROID && IL2CPP)
            CoinCourierNetwork.BroadcastTeleportFx(direction == CoinCourierTeleportDirection.Arrival, position.x, position.y);
#endif
        }
        catch (Exception e)
        {
            if (direction == CoinCourierTeleportDirection.Arrival) _fxArriveHandle = default;
            else _fxDepartHandle = default;
            LogOnce("fx-" + e.GetType().Name, "teleport fx unavailable: " + e.GetType().Name);
        }
    }

    /// <summary>取消本业务当前持有的两个句柄（出发 + 到达）；过期句柄天然 no-op，不影响别人。</summary>
    private static void CancelTeleportFx()
    {
#if BIE || (ANDROID && IL2CPP)
        if (S.View != null || S.Layer != null) CoinCourierNetwork.BroadcastCancelTeleportFx();
#endif
        CancelOwnedFx(ref _fxDepartHandle);
        CancelOwnedFx(ref _fxArriveHandle);
    }

    private static void CancelOwnedFx(ref CoinCourierFxHandle handle)
    {
        if (!handle.IsValid) return;
        try { CoinCourierTeleportFx.Cancel(handle); } catch (Exception) { }
        handle = default;
    }

    private static Material CurrentViewMaterial()
    {
        try
        {
            SpriteRenderer renderer = S.View?.Renderer;
            return renderer != null ? renderer.sharedMaterial : null;
        }
        catch (Exception) { return null; }
    }

    private static Vector3 CoinBagPoint()
        => S.Position + new Vector3(0f, 0.28f, 0f);

    private static Vector3 BankCoinOrigin()
    {
        // 国库一侧的手部位置：主城锚（取币站位）朝营火（城堡）方向偏移。
        float toward = S.CampfireX - S.HomeX;
        float direction = toward > 0f ? 1f : toward < 0f ? -1f : 1f;
        return new Vector3(S.HomeX + 0.7f * direction, S.HomeY + 0.48f, LayerZ());
    }

    private static Vector3 TargetBagPoint()
    {
        Vector3 point = S.Position + new Vector3(0f, 0.36f, 0f);
        try
        {
            if (S.Target != null)
            {
                Vector3 target = S.Target.transform.position;
                point = new Vector3(target.x, target.y + 0.36f, point.z);
            }
        }
        catch (Exception)
        {
        }
        return point;
    }

    private static void RenderCurrent()
    {
        if (S.View == null || !IsViewLive(S.View)) return;   // 原生后台已回收：不动死对象，等 EnsureScene 的正常替换
        float phase = S.Elapsed;
        CoinCourierPose pose = PoseFor(S.Phase, ref phase);
        RenderView(S.View, S.Position, S.Facing >= 0, pose, phase, S.Visible);
    }

    internal static void RenderView(CoinCourierView view, Vector3 position, bool facingRight,
        CoinCourierPose pose, float phase, bool visible)
    {
        CoinCourierVisuals.Render(view, position, facingRight, pose, phase, visible);
    }

    private static CoinCourierPose PoseFor(CoinCourierPhase phase, ref float phaseSeconds)
    {
        switch (phase)
        {
            case CoinCourierPhase.Collect:
                return CoinCourierPose.Collect;
            case CoinCourierPhase.JumpOut:
                return CoinCourierPose.Jump;
            case CoinCourierPhase.Fall:
                return CoinCourierPose.Fall;
            case CoinCourierPhase.Land:
                return CoinCourierPose.Land;
            case CoinCourierPhase.Approach:
                return CoinCourierPose.Run;
            case CoinCourierPhase.Deliver:
                return CoinCourierPose.Deliver;
            case CoinCourierPhase.TeleportIn:
                return CoinCourierPose.Fall;   // 隐藏中，仅维持有效帧
            case CoinCourierPhase.Wait:
            {
                // 走位中播 Run；驻留与受阻（含夜间）一律播原地休闲循环，相位由
                // AdvanceLeisurePose 单一时钟推进（绝不再冻结在 Idle 首帧）。
                if (S.LeisureMotion != LeisureMotion.Pause && S.LeisureBlockedRemaining <= 0f)
                {
                    phaseSeconds = S.LeisureWalkSeconds;
                    return CoinCourierPose.Run;
                }
                phaseSeconds = S.LeisurePoseSeconds;
                if (phaseSeconds < LeisureIdlePoseSeconds)
                {
                    return CoinCourierPose.Idle;
                }
                phaseSeconds -= LeisureIdlePoseSeconds;
                return CoinCourierPose.Leisure;
            }
            default:
                phaseSeconds = 0f;   // Frozen：原地待机，不再有经济动作
                return CoinCourierPose.Idle;
        }
    }

    /// <summary>场景清场（世界卸载/功能关闭/失权/未绑定）：只销毁自有 GO 与相位，
    /// 绝不改动 campaign 的 Owned/钱袋/记录。</summary>
    private static void ClearScene(string reason)
    {
        try
        {
            if (S.View != null)
            {
                CoinCourierVisuals.Destroy(S.View);
                S.View = null;
            }
            if (S.Probe != null)
            {
                UnityEngine.Object.Destroy(S.Probe.gameObject);
                S.Probe = null;
            }
        }
        catch (Exception e)
        {
            LogOnce("clear-" + e.GetType().Name, "scene clear failed: " + e.GetType().Name);
        }
        // 硬生命周期清理：飞行金币绝不跨 world 存活；共享传送 FX 只取消自己的句柄，
        // 绝不在业务关闭时清共享池（税收助手等其他调用方不受影响）。
        CoinCourierCoinFlight.Clear();
        CancelTeleportFx();
        S.Layer = null;
        S.Phase = CoinCourierPhase.Wait;
        S.Elapsed = 0f;
        S.ActionConsumed = false;
        S.Target = null;
        S.TargetLife = 0;
        S.TargetSide = 0;
        S.Sent = 0;
        S.Plan = default;
        S.VisitDeadlineAt = 0f;
        S.VisitMoved = 0f;
        S.StopDeliver = false;
        S.AbortVisit = false;
        S.Visible = true;
        S.Facing = 1;
        S.Travel = CoinCourierTravel.Bank;
        S.CheckAt = 0f;
        S.LeisureMotion = LeisureMotion.Pause;
        S.LeisureTargetX = 0f;
        S.LeisurePauseRemaining = 0f;
        S.LeisurePoseSeconds = 0f;
        S.LeisureWalkSeconds = 0f;
        S.LeisureBlockedRemaining = 0f;
        S.LeisureSide = 1;
        S.LeisureDaytime = false;
        _worldPtr = IntPtr.Zero;
        _layerPtr = IntPtr.Zero;
        _lastServedSide = 0;
        _collectBlockedUntil = 0f;
        _viewRetryAt = 0f;
        _enemyMask = 0;
        NextEligibleAt.Clear();
        CoinCourierGround.Invalidate();
        if (!string.IsNullOrEmpty(reason)) LogOnce("clear-" + reason, "scene cleared: " + reason);
    }

    private static void LogOnce(string key, string message)
    {
        if (!LoggedOnce.Add(key)) return;
        try
        {
            KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[CoinCourier] " + message);
        }
        catch (Exception)
        {
        }
    }
}
