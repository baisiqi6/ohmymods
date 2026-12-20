using System;
using System.Collections.Generic;
#if !COURIER_RUNTIME_CORE_ONLY
using System.Globalization;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

/// <summary>
/// 单次招募付款的收据（纯逻辑）：付款开始（Arm）时冻结当次价格；只有"完成态 +
/// 实际浮币数 == 冻结价 + 同一 payer"才允许消费一次。价格配置在交易开始后再改
/// 不影响本次交易；同一 payer 的重复 Completed 回调只会被 AlreadySettled 忽略。
/// </summary>
internal sealed class CoinCourierShopPayment
{
    private readonly Dictionary<long, (int Price, bool Settled)> _tickets = new(2);
    private long _lastPayer;

    internal int Price => PriceFor(_lastPayer);
    internal int PriceFor(long payer) => _tickets.TryGetValue(payer, out var ticket) ? ticket.Price : 0;
    internal bool IsArmed(long payer) => _tickets.TryGetValue(payer, out var ticket) && !ticket.Settled;
    internal bool AlreadySettled(long payer) => _tickets.TryGetValue(payer, out var ticket) && ticket.Settled;

    internal void Arm(long payer, int price)
    {
        if (payer == 0 || price <= 0) return;
        _lastPayer = payer;
        _tickets[payer] = (price, false);
    }

    internal bool Consume(long payer, bool completed, int coins)
    {
        if (!completed || !_tickets.TryGetValue(payer, out var ticket) || ticket.Settled || coins != ticket.Price)
            return false;
        _tickets[payer] = (ticket.Price, true);
        return true;
    }

    internal void Clear() { _tickets.Clear(); _lastPayer = 0; }

    internal void Clear(long payer)
    {
        _tickets.Remove(payer);
        if (_lastPayer == payer) _lastPayer = 0;
    }
}

/// <summary>一次 Completed 回调的裁决结果。</summary>
internal enum CoinCourierSettleResult
{
    /// <summary>不是本次交易的完成态（重复回调/未武装/金额不符）：什么都不做。</summary>
    Ignored = 0,
    /// <summary>记录明确报告"未写入"：按原生路径退款一次，角色不生成。</summary>
    Refunded = 1,
    /// <summary>记录成功：已拥有；视觉失败也绝不重复收费或退款。</summary>
    Owned = 2,
    /// <summary>记录抛异常/结果不可判定：锁住本付款上下文，有界诊断，不退款不重购。</summary>
    LatchedUnknown = 3,
}

/// <summary>
/// 招募结算流（纯逻辑，供测试直接驱动）：消费一次原生 Completed 付款凭据，然后
/// 至多调用一次 campaign 记录。true → Owned；false → Refunded；抛异常 → LatchedUnknown。
/// </summary>
internal static class CoinCourierRecruitmentFlow
{
    internal const string UnknownLockReason = "recruit-record-unknown";

    internal static CoinCourierSettleResult Settle(CoinCourierShopPayment payment, long payer,
        bool completed, int coins, Func<bool> tryRecord, Action<string> log)
    {
        if (payment == null) return CoinCourierSettleResult.Ignored;
        if (payment.AlreadySettled(payer)) return CoinCourierSettleResult.Ignored;
        if (!payment.Consume(payer, completed, coins)) return CoinCourierSettleResult.Ignored;
        bool recorded;
        try
        {
            recorded = tryRecord != null && tryRecord();
        }
        catch (Exception e)
        {
            log?.Invoke("record threw: " + e.GetType().Name);
            return CoinCourierSettleResult.LatchedUnknown;
        }
        if (recorded) return CoinCourierSettleResult.Owned;
        log?.Invoke("record reported no change");
        return CoinCourierSettleResult.Refunded;
    }
}

#if !COURIER_RUNTIME_CORE_ONLY
/// <summary>
/// 金币哥布林的招募点：城堡/营火左侧、真实 <see cref="PayableComponent"/> +
/// 独立注入的 <see cref="IPayableComponentOwner"/>，原生持有选择、投币动画、
/// 取消与扣款；本类只提供资格判定与唯一的购买回调。它不是 F5 免费按钮，
/// 也不占银行助手/火铳铺的池 ID 或净标识；存档 owner 未绑定/未就绪时不开放。
/// </summary>
internal static class CoinCourierShop
{
    private const float RetireDelaySeconds = 0.75f;

    private static GameObject _object;
    private static PayableComponent _payable;
    private static CoinCourierShopOwner _owner;
    private static Kingdom _kingdom;
    private static Transform _layer;
    private static NetworkPostbox _postbox;
    private static CRPCHeader _header;
    private static CoinCourierView _marker;
    private static CustomShopLighting _lighting;
    private static Il2CppSystem.Action<Player> _started;
    private static readonly CoinCourierShopPayment Payment = new();
    private static readonly CoinCourierCleanupGuard Cleanup = new();
    private static float _retryAt;
    private static float _retireAt;
    private static bool _clearing;
    private static bool _retiring;
    private static bool _registered;
    private static bool _loggedFailure;
    private static string _createStage = "idle";
    private static float _anchorX;
    private static float _anchorY;
    private static string _status = "尚未创建";   // 唯一创建历史：只由真实 Create 结果更新
    private static IntPtr _attemptKingdom;   // 创建历史的来源：最近一次尝试的 kingdom.Pointer
    private static IntPtr _attemptLayer;     // 与 _attemptKingdom 成对的 world GameLayer.Pointer
    private static ICoinCourierCampaignState _attemptState;   // 来源身份：CampaignState 引用，不缓存 Ready

    private static bool IsClient
    {
        get
        {
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
            return CoinCourierNetwork.IsOnlineClient;
#else
            return false;
#endif
        }
    }

    private static bool _clientShop;

#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
    private sealed record ClientPurchase(Player Player, Wallet Wallet, Transform Layer, DroppableCurrency[] Coins, uint RequestId);
    private static ClientPurchase _pendingClientBuy;
#endif

    /// <summary>
    /// 面板投影（只读、不回写）：正文直接用 Runtime 的唯一详细投影（暂停/保存/联机/身份/unknown
    /// 即时呈现，不在此重算第二套门）；没有店时再附创建历史——只有三个来源（CampaignState 引用 +
    /// kingdom + layer）全部非空且精确匹配、且当前身份已确认时才给出真实结果；任何来源缺失
    /// （从未尝试、已清理、来源读取失败）只给中性"尚未创建"，绝不把无来源的旧失败 raw 外溢到
    /// 其它 campaign/world。异常时只回答"当前不可读"，绝不回退旧历史。
    /// </summary>
    internal static string StatusText
    {
        get
        {
            try
            {
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
                if (IsClient) return CoinCourierNetwork.ClientShopStatusText;
#endif
                string current = CoinCourierRuntime.StatusText;
                if (_object != null) return current;
                return CanShowCreationHistory()
                    ? current + " · 上次创建：" + _status
                    : current + " · 上次创建：尚未创建";
            }
            catch (Exception)
            {
                return "状态不可用";
            }
        }
    }

    /// <summary>
    /// 创建历史必须来源完整且精确匹配：相同 CampaignState 引用（不缓存 Ready）、kingdom 与 layer
    /// 两个 pointer 都非零且与当前世界一致、当前身份已确认（复用 Runtime 唯一 Availability 投影）。
    /// 任一来源缺失即不展示真实结果，由调用方回落中性态。
    /// </summary>
    private static bool CanShowCreationHistory()
    {
        ICoinCourierCampaignState state = CoinCourierRuntime.State;
        if (state == null || _attemptState == null || !ReferenceEquals(_attemptState, state)) return false;
        if (_attemptKingdom == IntPtr.Zero || _attemptLayer == IntPtr.Zero) return false;
        Managers managers = Managers.Inst;
        Kingdom kingdom = managers != null ? managers.kingdom : null;
        Transform layer = managers != null && managers.world != null ? managers.world.gameLayer : null;
        if (kingdom == null || layer == null) return false;
        if (kingdom.Pointer != _attemptKingdom || layer.Pointer != _attemptLayer) return false;
        return CoinCourierRuntime.IdentityConfirmed;
    }

    internal static void Tick()
    {
        try
        {
            // 清理未完成：保持责任、挡住新建第二家/新付款，按既有维护节奏重试；成功才释放。
            if (Cleanup.Pending)
            {
                HideMarker();
#if IL2CPP
                if (!Cleanup.Due(ShopUnscaledTime())) return;
#else
                if (!Cleanup.Due(Time.unscaledTime)) return;
#endif
                Clear(Cleanup.Reason);
                return;
            }
            if (_retiring)
            {
                HideMarker();
#if IL2CPP
                if (ShopUnscaledTime() >= _retireAt)
#else
                if (Time.unscaledTime >= _retireAt)
#endif
                {
#if IL2CPP
                    if (!_clientShop && (Pending(Il2CppFastRead.IsLive(_kingdom) ? _kingdom.playerOne : null)
                        || Pending(Il2CppFastRead.IsLive(_kingdom) ? _kingdom.playerTwo : null)))
                        _retireAt = ShopUnscaledTime() + 0.5f;   // 等原生收尾，绝不在事务中途销毁
#else
                    if (!_clientShop && (Pending(_kingdom != null ? _kingdom.playerOne : null)
                        || Pending(_kingdom != null ? _kingdom.playerTwo : null)))
                        _retireAt = Time.unscaledTime + 0.5f;   // 等原生收尾，绝不在事务中途销毁
#endif
                    else
                        Clear("recruited");
                }
                return;
            }
            var probe = Observe(out var kingdom, out var layer, useSnapshot: true);
            switch (HeroShopRetention.Decide(in probe))
            {
                case HeroShopRetention.Outcome.ClearFeatureDisabled:
                    if (probe.HasShop) Clear("feature-disabled");
                    return;
                case HeroShopRetention.Outcome.ClearNetworkLost:
                    if (probe.HasShop) Clear("network-lost");
                    return;
                case HeroShopRetention.Outcome.ClearWorldChanged:
                    Clear("world-change");
                    return;
                case HeroShopRetention.Outcome.ClearHeaderMismatch:
                    Clear("header-mismatch");
                    return;
                case HeroShopRetention.Outcome.ClearContextLost:
                    Clear("context-lost");
                    return;
                case HeroShopRetention.Outcome.ClearNonPlayable:
                    Clear("left-playing-or-menu");
                    return;
                case HeroShopRetention.Outcome.Active:
                    _lighting?.Tick(true);
                    TickActive();
                    return;
                case HeroShopRetention.Outcome.Keep:
                    // 普通 Menu 暂停：商店上下文保留、新付款禁止；不主动取消进行中的原生事务。
                    // 文案由 StatusText 的 Runtime 投影即时回答，不写创建历史。
                    if (_payable != null) SetPaymentBlocked(true);
                    return;
                case HeroShopRetention.Outcome.Create:
                    // 时标 0（原生菜单/面板兜底暂停）、保存中或重试未到时只等：不创建，也不覆盖
                    // 上次实际结果（投影按读取时的上下文呈现）。
#if IL2CPP
                    if (ShopTimeScale() <= 0f || ShopSaving()
                        || ShopUnscaledTime() < _retryAt) return;
                    _retryAt = ShopUnscaledTime() + 5f;
#else
                    if (Time.timeScale <= 0f || ShopSaving()
                        || Time.unscaledTime < _retryAt) return;
                    _retryAt = Time.unscaledTime + 5f;
#endif
                    Create(kingdom, layer);
                    return;
                default:
                    // Wait（无店且当前不可创建）：不写创建历史、不创建；当前状态由投影即时回答。
                    return;
            }
        }
        catch (Exception e)
        {
            if (!_loggedFailure)
            {
                Log("unavailable stage=" + _createStage + ": " + e);
                _loggedFailure = true;
            }
            Clear("error");
            // 这次失败属于当前上下文：清场后记录并重新附上来源，面板不得隐藏已观察失败。
            _status = "招募点创建失败（" + _createStage + "）";
#if IL2CPP
            _retryAt = ShopUnscaledTime() + 10f;
#else
            _retryAt = Time.unscaledTime + 10f;
#endif
            try { if (TryContext(out Kingdom kingdom, out Transform layer, useSnapshot: true)) MarkAttempt(kingdom, layer); }
            catch (Exception) { }
        }
    }

    private static void TickActive()
    {
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (_clientShop)
        {
            if (_pendingClientBuy == null && !ClientPaymentInProgress(_kingdom.playerOne)
                && !ClientPaymentInProgress(_kingdom.playerTwo))
            {
                int price = CoinCourierNetwork.ClientRecruitPrice;
                if (_payable.Price != price) _payable.Price = price;
            }
            SetPaymentBlocked(!CanPurchase());
            RenderMarker();
            return;
        }
#endif
        if (CoinCourierRuntime.State == null)
        {
            // 绑定被解除（owner 释放/新战役未接）：立即清场景，绝不动 campaign 的 Owned/钱袋。
            Clear("unbound");
            return;
        }
        bool saving = ShopSaving();
#if IL2CPP
        if (saving && (Pending(Il2CppFastRead.IsLive(_kingdom) ? _kingdom.playerOne : null)
            || Pending(Il2CppFastRead.IsLive(_kingdom) ? _kingdom.playerTwo : null)))
#else
        if (saving && (Pending(_kingdom != null ? _kingdom.playerOne : null)
            || Pending(_kingdom != null ? _kingdom.playerTwo : null)))
#endif
        {
            // 保存前取消未完成投币，走原生退款路径（浮币原样返还）。
            CancelPendingTransactions();
            Log("save with a pending payment; native cancellation returned the coins");
        }
        // 价格只在没有进行中的原生事务时刷新：交易开始即冻结，改动不影响已开始的交易。
#if IL2CPP
        if (!Pending(Il2CppFastRead.IsLive(_kingdom) ? _kingdom.playerOne : null)
            && !Pending(Il2CppFastRead.IsLive(_kingdom) ? _kingdom.playerTwo : null))
#else
        if (!Pending(_kingdom != null ? _kingdom.playerOne : null)
            && !Pending(_kingdom != null ? _kingdom.playerTwo : null))
#endif
        {
            int price = CoinCourierRuntime.RecruitPrice;
            if (_payable.Price != price) _payable.Price = price;
        }
        SetPaymentBlocked(!CanPurchase(observeFrame: true));
        if (!saving && CoinCourierRuntime.RecruitmentOwned)
        {
            // 招募完成：先禁付，等原生事务收尾后再延迟销毁招募点（角色由运行时接管）。
            SetPaymentBlocked(true);
            BeginRetire();
        }
        RenderMarker();
    }

    private static void HideMarker()
    {
        if (_marker == null) return;
        CoinCourierRuntime.RenderView(_marker, new Vector3(_anchorX, _anchorY, 0f), true,
            CoinCourierPose.Idle, 0f, false);
    }

    private static void RenderMarker()
    {
#if BIE && IL2CPP && !ANDROID
        if (_marker == null || !Il2CppFastRead.IsLive(_object)
            || !Il2CppFastRead.ActiveInHierarchy(_object)) return;
        float phase = FrameWorldContext.TimeNow;
#else
        if (_marker == null || _object == null || !_object.activeInHierarchy) return;
        float phase = Time.time;
#endif
        CoinCourierPose pose = phase % 4f < 2f ? CoinCourierPose.Idle : CoinCourierPose.Leisure;
        bool facingRight = _kingdom == null || _anchorX <= _kingdom.campfirePosition;
        float z = _layer != null ? _layer.position.z : 0f;
        CoinCourierRuntime.RenderView(_marker, new Vector3(_anchorX, _anchorY, z), facingRight, pose, phase, true);
    }

    internal static bool CanPurchase() => CanPurchase(observeFrame: false);

    private static bool CanPurchase(bool observeFrame)
    {
        try
        {
            if (_clearing || _retiring || _object == null || _payable == null || _owner == null) return false;
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
            if (IsClient)
                return _clientShop && CoinCourierNetwork.ClientPlaying && CoinCourierNetwork.ClientShopCanPay
                    && _pendingClientBuy == null && HeroShopRetention.CanServe(Observe(out _, out _, useSnapshot: observeFrame));
#endif
            if ((observeFrame ? ShopSaving() : IslandSaveData.isSavingGame)) return false;
            if (!CoinCourierRuntime.CanOpenRecruitment()) return false;
            return HeroShopRetention.CanServe(Observe(out _, out _, useSnapshot: observeFrame));
        }
        catch
        {
            return false;
        }
    }

    internal static bool CanPlayerPurchase(Player player)
    {
        try
        {
            // PayableComponent 先施加原生基础 CanPay 限制（王冠/坐骑/石化/滑翔与全局付款拦截）。
            if (!CanPurchase() || player == null || !player.hasLocalAuthority || player.wallet == null
                || player.gameObject == null || !player.gameObject.activeInHierarchy) return false;
            if (_kingdom == null) return false;
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
            if (IsClient && player.playerId != 1) return false;
#endif
            if ((_kingdom.playerOne == null || _kingdom.playerOne.Pointer != player.Pointer)
                && (_kingdom.playerTwo == null || _kingdom.playerTwo.Pointer != player.Pointer)) return false;
            if (player._payState == Player.PayState.Completed)
                return player._completingPayable != null && player._completingPayable.Pointer == _payable.Pointer
                    && player._floatingCurrency != null && player._floatingCurrency.Count == Payment.PriceFor(player.Pointer.ToInt64())
                    && Payment.IsArmed(player.Pointer.ToInt64());
            return true;
        }
        catch
        {
            return false;
        }
    }

#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
    internal static bool IsShopPayable(Payable payable)
        => _payable != null && payable != null && _payable.Pointer == payable.Pointer;

    private static bool ClientPaymentInProgress(Player player)
        => Pending(player) && player._payState != Player.PayState.None;

    internal static bool TryGetHostShopSnapshot(out bool canPay, out Vector3 position)
    {
        canPay = false;
        position = default;
        if (_clientShop || _clearing || _retiring || !CoinCourierNetwork.AllowsHostAuthority) return false;
        var probe = Observe(out _, out _);
        if (!probe.SameWorld || !probe.SceneAlive || !probe.HeaderOk || !(probe.Playing || probe.Menu)) return false;
        position = _object.transform.position;
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z)) return false;
        var game = Managers.Inst.game;
        canPay = (probe.Playing || CoinCourierNetwork.RemoteMenuOpen(game)) && !IslandSaveData.isSavingGame
            && CoinCourierRuntime.CanOpenRecruitment();
        return true;
    }

    internal static bool TryServeRemotePurchase(byte expectedPrice)
    {
        if (!NetworkBigBoss.IsOnline || !NetworkBigBoss.IsClientPresent || !NetworkBigBoss.HasClientCaughtUp
            || expectedPrice != CoinCourierRuntime.RecruitPrice || !TryGetHostShopSnapshot(out bool canPay, out _) || !canPay)
            return false;
        try
        {
            if (!TryRecordRecruitment()) return false;
        }
        catch (Exception e)
        {
            CoinCourierRuntime.LatchRecruitment(CoinCourierRecruitmentFlow.UnknownLockReason);
            Log("remote record outcome unknown: " + e.GetType().Name);
            if (!CoinCourierRuntime.RecruitmentOwned) return false;
        }
        try
        {
            BeginRetire();
            SetPaymentBlocked(true);
        }
        catch (Exception e) { Log("remote recruitment presentation deferred: " + e.GetType().Name); }
        return true;
    }

    internal static void BeginClientPurchase(Payable payable)
    {
        Player player = null;
        try
        {
            if (!IsShopPayable(payable)) return;
            player = payable.interactingPlayer;
            if (TryHoldClientCoins(player)) return;
        }
        catch (Exception e) { Log("client purchase could not start: " + e.GetType().Name); }

        if (player == null || !player.hasLocalAuthority || !(player._floatingCurrency?.Count > 0)) return;
        try
        {
            player.CancelTransaction();
            player.DropFloatingCurrency();
            Payment.Clear(player.Pointer.ToInt64());
        }
        catch (Exception e) { Log("client floating refund failed: " + e.GetType().Name); }
    }

    private static bool TryHoldClientCoins(Player player)
    {
        if (!IsClient || !_clientShop || !CanPlayerPurchase(player) || player._payState != Player.PayState.Completed)
            return false;
        long payer = player.Pointer.ToInt64();
        int price = Payment.PriceFor(payer);
        var floating = player._floatingCurrency;
        if (!Payment.IsArmed(payer) || price != CoinCourierNetwork.ClientRecruitPrice || floating?.Count != price)
            return false;

        var coins = new DroppableCurrency[price];
        for (int i = 0; i < coins.Length; i++)
        {
#if MONO
            var coin = floating[i] as DroppableCurrency;
#else
            var coin = floating[i]?.TryCast<DroppableCurrency>();
#endif
            if (coin == null || coin.CurrencyType != CurrencyType.Coins) return false;
            coins[i] = coin;
        }
        if (!CoinCourierNetwork.TryBeginClientBuy(price, out uint reqId)) return false;
        Payment.Consume(payer, true, price);
        _pendingClientBuy = new ClientPurchase(player, player.wallet, _layer, coins, reqId);
        floating.Clear();
        SetPaymentBlocked(true);
        return true;
    }

    internal static void ApplyClientBuyOutcome(CoinCourierSync.BuyStatus status, uint reqId)
    {
        var pending = _pendingClientBuy;
        if (pending == null || pending.RequestId != reqId) return;
        _pendingClientBuy = null;
        try
        {
            if (status == CoinCourierSync.BuyStatus.Approved)
            {
                foreach (var coin in pending.Coins)
                    if (coin != null) coin.PayableTransactionComplete();
                return;
            }

            bool sameLayer = pending.Layer != null && Managers.Inst?.world?.gameLayer == pending.Layer;
            int missing = 0;
            foreach (var coin in pending.Coins)
            {
                if (coin != null && sameLayer) coin.DropFromIndicator();
                else missing++;
            }
            if (missing > 0)
            {
                var wallet = pending.Wallet != null ? pending.Wallet : pending.Player?.wallet;
                if (wallet != null) wallet.AddCurrency(CurrencyType.Coins, missing);
            }
        }
        finally
        {
            if (_payable != null) SetPaymentBlocked(!CanPurchase());
        }
    }

    internal static void CancelClientPurchase()
    {
        if (_pendingClientBuy != null) CoinCourierNetwork.CancelClientBuy();
    }
#endif

    private static void Create(Kingdom kingdom, Transform layer)
    {
        bool client = IsClient;
        Vector3 position;
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (client) position = CoinCourierNetwork.ClientShopPosition;
        else
#endif
        {
            if (!CoinCourierRuntime.CanOpenRecruitment()) return;
            _createStage = "home";
            if (!CoinCourierGround.TryResolveHome(kingdom, out float x, out float y))
            {
                Wait("home-ground", "等待营火左侧地面", kingdom, layer);
                return;
            }
            position = new Vector3(x, y, layer.position.z);
            _createStage = "register-owner";
            if (NetworkPostbox.Instance == null)
            {
                Wait("postbox-missing", "等待网络注册就绪", kingdom, layer);
                return;
            }
        }
        _clientShop = client;
        if (!_registered)
        {
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(CoinCourierShopOwner)))
                ClassInjector.RegisterTypeInIl2Cpp(typeof(CoinCourierShopOwner),
                    new RegisterTypeOptions { Interfaces = new[] { typeof(IPayableComponentOwner) } });
            _registered = true;
        }
        _createStage = "create-object";
        _object = new GameObject("KEM_CoinCourierShop");
        _object.SetActive(false);
        _object.transform.SetParent(layer, false);
        _object.transform.position = position;
        if (!client) _object.AddComponent<CRPCStamp>();
        _owner = _object.AddComponent<CoinCourierShopOwner>();
        _owner.Initialize();
        _createStage = "create-payable";
        _payable = _object.AddComponent<PayableComponent>();
        _payable.forceBlockPayment = true;
        _payable.Init(_owner.Cast<IPayableComponentOwner>());
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        _payable.Price = client ? CoinCourierNetwork.ClientRecruitPrice : CoinCourierRuntime.RecruitPrice;
#else
        _payable.Price = CoinCourierRuntime.RecruitPrice;
#endif
        _payable.Currency = CurrencyType.Coins;
        _payable.priceIncrease = 0;
        _payable.indicatorSpacing = 0.4f;
        _payable.indicatorOffset = Vector2.zero;
        _payable.repositionInSplitScreen = false;
        _payable.playerPayPointOffset = Vector2.zero;
        _payable.playerPayDistance = 1f;
        _payable.payablePlacementExclusionOffset = Vector2.zero;
        _payable.payablePlacementExclusionDistance = 0f;   // NPC 不为其它建筑/生成布局提供预留距离
        _payable.glowOnSelect = false;
        _payable.needsNewNetId = false;
        _started = (Il2CppSystem.Action<Player>)OnTransactionStarted;
#if MONO
        _payable.OnTransactionStartedCallback += _started;
#else
        _payable.add_OnTransactionStartedCallback(_started);
#endif
        _createStage = "owner-callback-preflight";
        var ownerInterface = _owner.Cast<IPayableComponentOwner>();
        if (ownerInterface.OnPay == null) throw new InvalidOperationException("owner callback missing");
        _createStage = "owner-canpay-preflight";
        if (ownerInterface.CanPay(null)) throw new InvalidOperationException("owner eligibility preflight failed");
        _createStage = "owner-lock-preflight";
        LockIndicator.LockReason lockReason = LockIndicator.LockReason.Invalid;
        if (ownerInterface.IsLocked(null, out lockReason) || lockReason != LockIndicator.LockReason.NotLocked)
            throw new InvalidOperationException("owner lock-reason roundtrip failed");
        _createStage = "register-header";
        if (!client)
        {
            _postbox = NetworkPostbox.Instance;
            _header = _postbox.RegisterObject(_object, CRPCType.SemiStatic);
            if (!HeaderMatches()) throw new InvalidOperationException("native payment header registration failed");
        }
        _createStage = "activate";
        _lighting = new CustomShopLighting("CoinCourierShop");
        if (!_lighting.Attach(_object.transform, BiomeHolder.Inst?.BiomeIndex ?? -1)) Log("lighting: " + _lighting.Status);
        _object.SetActive(true);
        _kingdom = kingdom;
        _layer = layer;
        _anchorX = position.x;
        _anchorY = position.y;
        _marker = CoinCourierVisuals.Create(_object.transform, CoinCourierRuntime.ResolveVisualReference());
        _createStage = "ready";
        MarkAttempt(kingdom, layer);
        _status = "已创建";
        Log("ready x=" + position.x.ToString("F2") + " y=" + position.y.ToString("F2")
            + " price=" + _payable.Price);
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (!client) CoinCourierNetwork.NotifyHostDirty();
#endif
    }

    /// <summary>创建历史的唯一来源标记：CampaignState 引用（身份，不缓存 Ready）+ kingdom/layer。</summary>
    private static void MarkAttempt(Kingdom kingdom, Transform layer)
    {
        _attemptKingdom = kingdom != null ? kingdom.Pointer : IntPtr.Zero;
        _attemptLayer = layer != null ? layer.Pointer : IntPtr.Zero;
        _attemptState = CoinCourierRuntime.State;
    }

    /// <summary>
    /// 记录一次真实创建结果（历史的唯一写入点）：同来源 + 同结果时不重复日志；结果或来源变化时
    /// 落一条 stage/reason + 固定锚现场值的有界日志（无独立日志状态字段）。
    /// </summary>
    private static void Wait(string code, string text, Kingdom kingdom, Transform layer)
    {
        bool repeat = _status == text
            && _attemptKingdom == (kingdom != null ? kingdom.Pointer : IntPtr.Zero)
            && _attemptLayer == (layer != null ? layer.Pointer : IntPtr.Zero)
            && ReferenceEquals(_attemptState, CoinCourierRuntime.State);
        MarkAttempt(kingdom, layer);
        _status = text;
        if (repeat) return;
        Log("create wait stage=" + _createStage + " reason=" + code + " home=" + HomeText(kingdom));
    }

    /// <summary>固定锚现场值（只读，日志用）：营火 x 与 campfire+HomeOffsetX。</summary>
    private static string HomeText(Kingdom kingdom)
    {
        if (kingdom == null || !float.IsFinite(kingdom.campfirePosition)) return "?";
        float campfire = kingdom.campfirePosition;
        float home = campfire + CoinCourierTiming.HomeOffsetX;
        return "campfire=" + campfire.ToString("F2", CultureInfo.InvariantCulture)
            + " home=" + home.ToString("F2", CultureInfo.InvariantCulture);
    }

#if BIE && IL2CPP && !ANDROID
    private static Il2CppFastRead.SemiCrpcStamp _registration;
#endif

    private static bool HeaderMatches(bool observeFrame = false)
    {
#if BIE && IL2CPP && !ANDROID
        return Il2CppFastRead.SemiCrpcHeaderMatches(ref _registration, _postbox, _header, _object, _payable, observeFrame);
#else
        if (_postbox == null || NetworkPostbox.Instance == null || _postbox.Pointer != NetworkPostbox.Instance.Pointer
            || _header == null || _object == null || _payable == null
            || _payable.parentHeaderRef == null || _payable.parentHeaderRef.Pointer != _header.Pointer
            || _header.referencedGO == null || _header.referencedGO.Pointer != _object.Pointer
            || _header.NetID == 0 || _header.RemoteMethodList == null || _header.RemoteMethodList.Count < 3) return false;
        return _postbox.MasterSemiCRPCHLookup.TryGetValue(_object, out var found)
            && found != null && found.Pointer == _header.Pointer
            && _postbox.SemiStaticObjects.TryGetValue(_header.NetID, out var indexed)
            && indexed != null && indexed.Pointer == _header.Pointer;
#endif
    }

    private static void OnTransactionStarted(Player player)
    {
        if (_payable == null || !CanPlayerPurchase(player)) return;
        if (player.selectedPayable == null || player.selectedPayable.Pointer != _payable.Pointer) return;
        Payment.Arm(player.Pointer.ToInt64(), _payable.Price);
    }

    internal static void OnPay(Player player)
    {
        if (_clientShop || IsClient || player == null || !player.hasLocalAuthority || _payable == null || player._completingPayable == null
            || player._completingPayable.Pointer != _payable.Pointer) return;
        long payer = player.Pointer.ToInt64();
        int coins = player._floatingCurrency == null ? 0 : player._floatingCurrency.Count;
        int price = Payment.PriceFor(payer);
        CoinCourierSettleResult result = CoinCourierRecruitmentFlow.Settle(Payment, payer,
            player._payState == Player.PayState.Completed, coins, TryRecordRecruitment, Log);
        switch (result)
        {
            case CoinCourierSettleResult.Ignored:
                return;   // 重复 Completed/未武装/金额不符：什么都不做，不重复记录
            case CoinCourierSettleResult.Owned:
                _payable.forceBlockPayment = true;
                BeginRetire();
                Log("recruitment completed price=" + price);
                return;
            case CoinCourierSettleResult.Refunded:
                // 记录明确未写入：只按原生路径退一次钱（调用方随后消费浮币，净额归零），不生成角色。
                if (player.wallet != null) player.wallet.AddCurrency(CurrencyType.Coins, price);
                Log("recruitment record refused; refunded " + price);
                return;
            case CoinCourierSettleResult.LatchedUnknown:
                CoinCourierRuntime.LatchRecruitment(CoinCourierRecruitmentFlow.UnknownLockReason);
                _payable.forceBlockPayment = true;
                Log("record outcome unknown; payment context locked");
                return;
        }
    }

    private static bool TryRecordRecruitment()
    {
        if (CoinCourierRuntime.RecruitmentOwned || CoinCourierRuntime.RecruitmentLocked) return false;
        ICoinCourierCampaignState state = CoinCourierRuntime.State;
        if (!CoinCourierCampaignAccess.TryRecordRecruitment(state, out bool recorded))
            throw new InvalidOperationException("campaign record unavailable");
        return recorded;
    }

    private static void BeginRetire()
    {
        _retiring = true;
        _retireAt = Time.unscaledTime + RetireDelaySeconds;
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (!_clientShop) CoinCourierNetwork.NotifyHostDirty();
#endif
    }

    internal static void Clear(string reason)
    {
        if (_clearing) return;
        if (!Cleanup.Pending) Cleanup.Begin(reason, Time.unscaledTime);
        _clearing = true;
        bool hadState = _object != null || _payable != null || _owner != null || _kingdom != null;
        try
        {
            bool client = _clientShop || IsClient;
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
            if (client) CancelClientPurchase();
#endif
            if (_payable != null)
            {
                _payable.forceBlockPayment = true;
                // 只取消"进行中且未结算"的交易；已付/未知/已完成的绝不在清理里再次退款。
                CancelPendingTransactions();
#if MONO
                if (_started != null) _payable.OnTransactionStartedCallback -= _started;
#else
                if (_started != null) _payable.remove_OnTransactionStartedCallback(_started);
#endif
            }
            if (!client && _postbox != null && _header != null && _object != null
                && _postbox.MasterSemiCRPCHLookup.TryGetValue(_object, out var found)
                && found != null && found.Pointer == _header.Pointer)
                _postbox.DeregisterObject(_object, _header.NetID, CRPCType.SemiStatic);
            if (_marker != null) CoinCourierVisuals.Destroy(_marker);
            _lighting?.Dispose(); _lighting = null;
            if (_object != null)
            {
                _object.SetActive(false);
                UnityEngine.Object.Destroy(_object);
            }
            // 全部步骤成功：释放清理责任与全部引用（此后才允许新建第二家）。
            Cleanup.Complete();
            Payment.Clear();
            _marker = null;
            _object = null;
            _payable = null;
            _owner = null;
            _kingdom = null;
            _layer = null;
            _postbox = null;
            _header = null;
            _started = null;
            _retiring = false;
            _retireAt = 0f;
            _clientShop = false;
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
            if (hadState && !client) CoinCourierNetwork.NotifyHostDirty();
#endif
            // 清理完成即清空创建历史来源与结果：新上下文不展示旧原因，零来源时历史为"尚未创建"。
            _attemptKingdom = IntPtr.Zero;
            _attemptLayer = IntPtr.Zero;
            _attemptState = null;
            _status = "尚未创建";
            if (hadState) Log("clear reason=" + reason);
        }
        catch (Exception e)
        {
            // 保留未完成的清理步骤引用与退役状态：不新建、不重复收费；按维护节奏稍后重试。
            Cleanup.Defer(Time.unscaledTime, 1f);
            _status = "清理未完成，稍后重试";
            Log("cleanup deferred reason=" + reason + ": " + e.GetType().Name);
        }
        finally
        {
            _clearing = false;
        }
    }

    /// <summary>owner 的 OnDisable：只允许当前同一实例清理，旧 owner 绝不碰后来新建的店。</summary>
    internal static void OnOwnerDisabled(CoinCourierShopOwner owner)
    {
        if (!CoinCourierOwnerPolicy.MayClearCurrent(_owner, owner)) return;
        Clear("owner-disabled");
    }

    /// <summary>保存/世界替换前取消未完成投币：只走原生取消路径（浮币原样返还）。</summary>
    internal static void CancelPendingTransactions()
    {
        if (_payable != null && _kingdom != null)
        {
            Cancel(_kingdom.playerOne);
            Cancel(_kingdom.playerTwo);
        }
    }

    private static void Cancel(Player player)
    {
        if (player == null || !player.hasLocalAuthority || _payable == null) return;
        bool selected = player.selectedPayable != null && player.selectedPayable.Pointer == _payable.Pointer;
        bool completing = player._completingPayable != null && player._completingPayable.Pointer == _payable.Pointer;
        bool pending = selected || completing;
        bool settled;
        bool completedState;
        try
        {
            settled = Payment.AlreadySettled(player.Pointer.ToInt64());
            completedState = player._payState == Player.PayState.Completed;
        }
        catch (Exception)
        {
            return;   // 读不到交易状态：绝不在清理路径猜测退款
        }
        // An unknown result belongs to its settled payer. Another payer's unfinished coins can still be returned.
        if (!CoinCourierCancelPolicy.MayCancel(pending, settled, completedState, recruitmentLocked: false)) return;
        player.CancelTransaction();
        player.DropFloatingCurrency();   // 原生取消退款；列表由它自己清空
        if (completing) player._completingPayable = null;
        if (selected) player.DeselectPayable();
        Payment.Clear(player.Pointer.ToInt64());
    }

    private static bool Pending(Player player)
    {
#if IL2CPP
        if (!Il2CppFastRead.IsLive(player) || !player.hasLocalAuthority || !Il2CppFastRead.IsLive(_payable)) return false;
        var selected = player.selectedPayable;
        if (Il2CppFastRead.IsLive(selected) && selected.Pointer == _payable.Pointer) return true;
        var completing = player._completingPayable;
        return Il2CppFastRead.IsLive(completing) && completing.Pointer == _payable.Pointer;
#else
        if (player == null || !player.hasLocalAuthority || _payable == null) return false;
        return (player.selectedPayable != null && player.selectedPayable.Pointer == _payable.Pointer)
            || (player._completingPayable != null && player._completingPayable.Pointer == _payable.Pointer);
#endif
    }

    private static HeroShopRetention.Probe Observe(out Kingdom kingdom, out Transform layer, bool useSnapshot = false)
    {
        bool client = IsClient;
#if IL2CPP
        bool hasShop = Il2CppFastRead.IsLive(_object) || Il2CppFastRead.IsLive(_kingdom);
        bool contextRead = TryContext(out kingdom, out layer, useSnapshot);
        bool sameWorld = contextRead && hasShop && Il2CppFastRead.IsLive(_object) && Il2CppFastRead.IsLive(_kingdom) && Il2CppFastRead.IsLive(_layer)
            && kingdom.Pointer == _kingdom.Pointer && layer.Pointer == _layer.Pointer;
        Game.State gameState = contextRead ? ShopState(useSnapshot) : default;
        bool sceneAlive = Il2CppFastRead.IsLive(_object) && Il2CppFastRead.ActiveInHierarchy(_object)
            && Il2CppFastRead.IsLive(_layer) && ShopLayerActive(_layer, useSnapshot);
#else
        bool hasShop = _object != null || _kingdom != null;
        bool contextRead = TryContext(out kingdom, out layer, useSnapshot);
        bool sameWorld = contextRead && hasShop && _object != null && _kingdom != null && _layer != null
            && kingdom.Pointer == _kingdom.Pointer && layer.Pointer == _layer.Pointer;
        Game.State gameState = contextRead ? Managers.Inst.game.state : default;
        bool sceneAlive = _object != null && _object.activeInHierarchy
            && _layer != null && _layer.gameObject.activeInHierarchy;
#endif
        bool playing = contextRead && (gameState == Game.State.Playing
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
            || (client && gameState == Game.State.NetworkClientPlaying)
#endif
            );
        bool menu = contextRead && gameState == Game.State.Menu;
        sameWorld = sameWorld && client == _clientShop;
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (sameWorld && client)
        {
            var position = CoinCourierNetwork.ClientShopPosition;
            if (!_object.transform.position.Equals(position)) _object.transform.position = position;
            (_anchorX, _anchorY) = (position.x, position.y);
        }
#endif
        return new HeroShopRetention.Probe
        {
            FeatureEnabled = ShopEnabled(),
            Offline = client || ShopAuthority(useSnapshot),
            HasShop = hasShop,
            SameScene = contextRead,
            Playing = playing,
            Menu = menu,
            SameWorld = sameWorld,
            HeaderOk = contextRead && sameWorld && (client || HeaderMatches(useSnapshot)),
            SceneAlive = sceneAlive,
        };
    }

    private static bool TryContext(out Kingdom kingdom, out Transform layer, bool useSnapshot = false)
    {
        kingdom = null;
        layer = null;
        if (!ShopEnabled() || (!IsClient && !ShopAuthority(useSnapshot))) return false;
#if BIE && IL2CPP && !ANDROID
        if (useSnapshot && FrameWorldContext.Frame >= 0)
            return FrameWorldContext.TryGetShopContext(out kingdom, out layer);
#endif
        Managers managers = Managers.Inst;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(managers) || !Il2CppFastRead.IsLive(managers.game) || !Il2CppFastRead.IsLive(managers.world) || managers.payables == null
            || !Il2CppFastRead.IsLive(managers.kingdom) || !managers.kingdom.HasBorderLoaded || !Il2CppFastRead.IsLive(managers.world.gameLayer)) return false;
#else
        if (managers == null || managers.game == null || managers.world == null || managers.payables == null
            || managers.kingdom == null || !managers.kingdom.HasBorderLoaded || managers.world.gameLayer == null) return false;
#endif
        kingdom = managers.kingdom;
        layer = managers.world.gameLayer;
        return true;
    }

#if IL2CPP
    private static Game.State ShopState(bool useSnapshot)
    {
#if BIE && !ANDROID
        if (useSnapshot && FrameWorldContext.Frame >= 0) return FrameWorldContext.State;
        return Managers.Inst.game.state;
#else
        return Il2CppFastRead.GameState(Managers.Inst.game);
#endif
    }

    private static bool ShopLayerActive(Transform layer, bool useSnapshot)
    {
#if BIE && !ANDROID
        if (useSnapshot && FrameWorldContext.Frame >= 0) return FrameWorldContext.LayerActive(layer);
#endif
        return Il2CppFastRead.ActiveInHierarchy(layer.gameObject);
    }

    private static float ShopUnscaledTime()
    {
#if BIE && !ANDROID
        return FrameWorldContext.UnscaledTime;
#else
        return Il2CppFastRead.UnscaledTimeNow();
#endif
    }

    private static float ShopTimeScale()
    {
#if BIE && !ANDROID
        return FrameWorldContext.TimeScale;
#else
        return Il2CppFastRead.TimeScale();
#endif
    }

#endif

    private static bool ShopAuthority(bool useSnapshot)
    {
#if BIE && IL2CPP && !ANDROID
        if (useSnapshot && FrameWorldContext.Frame >= 0) return FrameWorldContext.HasWorldAuth;
#endif
        return NetworkBigBoss.HasWorldAuth;
    }

    private static bool ShopEnabled()
    {
#if !COURIER_RUNTIME_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (IsClient) return CoinCourierNetwork.ClientShopActive || (_pendingClientBuy != null && CoinCourierNetwork.ClientActive);
#endif
        return CoinCourierRuntime.FeatureEnabled;
    }

    private static bool ShopSaving()
    {
#if BIE && IL2CPP && !ANDROID
        return FrameWorldContext.IsSavingGame;
#else
        return IslandSaveData.isSavingGame;
#endif
    }

    private static void SetPaymentBlocked(bool blocked)
    {
        if (_payable.forceBlockPayment != blocked) _payable.forceBlockPayment = blocked;
    }


    private static void Log(string message)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogInfo("[CoinCourierShop] " + message); } catch { }
    }
}

/// <summary>
/// 独立注入的付款 owner（与英雄驿站/火铳铺同款但独立命名与实例）：
/// 不占助手池 ID、不复用硬编码价格凭据；锁定原因输出走 IntPtr 桥，
/// 规避本机 ClassInjector 对 out enum 的非法 Invoker。
/// </summary>
#if MONO
internal sealed class CoinCourierShopOwner : MonoBehaviour, IPayableComponentOwner
#else
internal sealed class CoinCourierShopOwner : MonoBehaviour
#endif
{
    private Il2CppSystem.Action<Player> _onPay;

#if IL2CPP
    public CoinCourierShopOwner(IntPtr pointer) : base(pointer) { }
#endif

    [HideFromIl2Cpp]
    internal void Initialize() { _onPay = (Il2CppSystem.Action<Player>)CoinCourierShop.OnPay; }

    public Il2CppSystem.Action<Player> OnPay => _onPay;

    public bool CanPay(Player player) => CoinCourierShop.CanPlayerPurchase(player);

#if MONO
    public bool IsLocked(Player player, out LockIndicator.LockReason reason)
    {
        reason = LockIndicator.LockReason.NotLocked;
        return false;
    }
#else
    public bool IsLocked(Player player, IntPtr reason)
        => HeroShopOwnerInterop.WriteUnlocked(reason, (int)LockIndicator.LockReason.NotLocked);
#endif

    public void OnDisable() { CoinCourierShop.OnOwnerDisabled(this); }
}
#endif
