using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
#if !MUSKETEER_SHOP_CORE_ONLY
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal sealed class MusketeerShopPayment
{
    private readonly (long Payer, bool Settled)[] _tickets = new (long, bool)[4];

    internal void Arm(long payer)
    {
        if (payer == 0) return;
        int slot = Find(payer);
        if (slot < 0) slot = Find(0);
        // Reuse a settled ticket before touching any other player's active payment.
        for (int i = 0; slot < 0 && i < _tickets.Length; i++)
            if (_tickets[i].Settled) slot = i;
        if (slot >= 0) _tickets[slot] = (payer, false);
    }

    internal bool IsArmed(long payer)
    {
        int slot = payer == 0 ? -1 : Find(payer);
        return slot >= 0 && !_tickets[slot].Settled;
    }

    internal bool AlreadySettled(long payer)
    {
        int slot = payer == 0 ? -1 : Find(payer);
        return slot >= 0 && _tickets[slot].Settled;
    }

    internal bool Consume(long payer, bool completed, int coins)
    {
        if (payer == 0 || !completed || coins != 4) return false;
        int slot = Find(payer);
        if (slot < 0 || _tickets[slot].Settled) return false;
        _tickets[slot].Settled = true;
        return true;
    }

    internal void Clear(long payer)
    {
        int slot = Find(payer);
        if (slot >= 0) _tickets[slot] = default;
    }

    internal void Clear() => Array.Clear(_tickets, 0, _tickets.Length);

    private int Find(long payer)
    {
        for (int i = 0; i < _tickets.Length; i++)
            if (_tickets[i].Payer == payer) return i;
        return -1;
    }
}

#if !MUSKETEER_SHOP_CORE_ONLY
internal static partial class MusketeerShop
{
    internal const int Price = 4;
    private static GameObject _object;
    private static PayableComponent _payable;
    private static MusketeerShopOwner _owner;
    private static Kingdom _kingdom;
    private static Transform _layer;
    private static NetworkPostbox _postbox;
    private static CRPCHeader _header;
    private static Sprite _sprite;
    private static ShopV2Visuals _v2;
    private static CustomShopLighting _lighting;
    private static float _nextSiteCheck;
    private static SpriteRenderer _renderer;
    private static Il2CppSystem.Action<Player> _started;
    private static readonly MusketeerShopPayment Payment = new();
    private const float ShopRetrySeconds = 10f;
    private static float _retryAt;
    private static bool _menuSuspended;
    private static string _retryReason = "error";
    private static bool _clearing;
    private static bool _retiring;
    private static bool _registered;
    private static bool _clientShop;
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
    private sealed class ClientPurchase
    {
        internal Player Player;
        internal Wallet Wallet;
        internal DroppableCurrency[] Coins;
        internal uint RequestId;
    }

    private static ClientPurchase _pendingClientBuy;
    private static bool IsClient => MusketeerNetwork.IsOnlineClient;
#else
    private const bool IsClient = false;
#endif
    private static bool _loggedFailure;
    private static bool _cleanupFailureLogged;
    private static float _cleanupRetryAt;
    private static string _status = "等待领地就绪";
    private static string _createStage = "idle";
    private static int _visualSelection = -1, _visualSnapshots;
    private static bool _visualDiagnosticFailed;
    // Legacy selection-time hierarchy dumps (14 shop + 18 player renderer lines per selection
    // change) served their banner/material investigation; they are obsolete now. Default off:
    // the dumps never run (one cheap field read per frame), while the direct error logs
    // elsewhere stay. Flip only for a new, bounded investigation.
    private static readonly bool VisualSelectionDiagnostics = false;

    // --- cached native Bow tool prefab: discovered only in Tick, read-only in the payment path ---
    private static readonly MusketeerBowCachePolicy BowCache = new();
    private static readonly Func<string, long> BowPoolResolver = ResolveBowPoolPointer;
    private static DroppableTool _bowPrefab;
    private static float _bowLogAt;
    private static int _bowCaptures;
    private const float BowLogIntervalSeconds = 60f;
    private const int PayableScanLimit = 4096;
    // Verified native asset + native pool key: resources.assets holds exactly one Bow tool
    // (ToolBow, id 19747) and its native pool prefab ("ToolBow (Pool)", id 36589), so the
    // fallback below resolves the already-registered pool by its real name - never an asset
    // enumeration, never a Resources path, never a guessed or custom path.
    private const string NativeBowPrefabName = "ToolBow";
    private const int PurchaseTimingLogBudget = 12;
    private const double SlowPurchaseMs = 8.0;
    private static int _purchaseTimingLogs;
    // Bounded rack-gate evidence (see MusketeerRackDiagPolicy): assembled only from state this
    // frame already read, so the diagnostic never adds an Observe, a scene scan or a discovery.
    private static readonly MusketeerRackDiagPolicy RackDiag = new();
    internal static string StatusText => _status;

    internal static void Tick()
    {
        try
        {
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
            MusketeerNetwork.Tick();
#endif
            bool client = IsClient;
            if (!client && !CustomShopStocks.Musket.CheckContext(ModConfig.Enabled.Value && ModConfig.MusketeerEnabled.Value))
                throw new InvalidOperationException("stock cleanup pending: " + CustomShopStocks.Musket.Fault);
            if (_retiring)
            {
                float now = ShopUnscaledTime();
                if (now + 1f < _cleanupRetryAt) _cleanupRetryAt = now;
                if (now >= _cleanupRetryAt) Clear(_retryReason);
                return;
            }
            var probe = Observe(out var kingdom, out var layer, useSnapshot: true);
            switch (HeroShopRetention.Decide(in probe))
            {
                // Real losses still clean immediately: the feature flag, world
                // authority, the world or the native registration is genuinely gone.
                case HeroShopRetention.Outcome.ClearFeatureDisabled:
                    if (probe.HasShop) Clear("feature-disabled");
                    _status = "已关闭，已购职业与枪具记录保留";
                    return;
                case HeroShopRetention.Outcome.ClearNetworkLost:
                    if (probe.HasShop) Clear("network-lost");
                    _status = ClientStatusOrWaiting();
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
                // Playing: native maintenance only; payment stays governed by CanPurchase.
                case HeroShopRetention.Outcome.Active:
                {
                    if (!client && WithdrawOutsideTerritory()) return;
                    _lighting?.Tick(true);
                    if (VisualSelectionDiagnostics) ObserveVisualSelection();
                    if (!client)
                    {
                        MaintainBowCache();
                        MaintainRackLayout();
                    }
                    if (_menuSuspended) { _menuSuspended = false; Log("resume: retained same shop"); }
#if IL2CPP
                    _v2?.TickMerchant(ShopTime());
#else
                    _v2?.TickMerchant(Time.time);
#endif
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
                    if (client)
                    {
                        SetPaymentBlocked(!MusketeerNetwork.ClientShopCanPay || _pendingClientBuy != null);
                        _status = MusketeerNetwork.ClientStatusText;
                        return;
                    }
#endif
                    bool canPurchase = CanPurchase(observeFrame: true);
                    SetPaymentBlocked(!canPurchase);
                    if (!canPurchase) DumpRackGate(in probe);
                    _status = BowReady() ? MusketeerIdentity.GetStatusText(observeFrame: true) : "火铳铺：等待原生弓具（未收费）";
                    return;
                }
                // Native Menu pause: the same shop, body, banners and
                // header are preserved; new payment is blocked and an open one is cancelled once.
                case HeroShopRetention.Outcome.Keep:
                {
#if IL2CPP
                    if (Il2CppFastRead.IsLive(_payable)) SetPaymentBlocked(true);
#else
                    if (_payable != null) SetPaymentBlocked(true);
#endif
                    if (!_menuSuspended)
                    {
                        SuspendPendingTransaction();
                        _menuSuspended = true; // only after cancellation succeeded
                        Log("pause: retain shop, payment blocked");
                    }
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
                    if (!client && RemoteMenuOpen(Managers.Inst?.game))
                    {
                        MaintainBowCache();
                        MaintainRackLayout(remoteMenu: true);
                    }
#endif
                    _status = "已暂停，火铳铺保留";
                    return;
                }
                case HeroShopRetention.Outcome.Create:
                {
                    float now = ShopUnscaledTime();
                    if (now + ShopRetrySeconds < _retryAt) _retryAt = now;
                    if (now < _retryAt || ShopSaving()) return;
                    _retryAt = now + 5f;
                    Create(kingdom, layer);
                    return;
                }
                default:
                    _status = ClientStatusOrWaiting();
                    return;
            }
        }
        catch (Exception e)
        {
            if (!_loggedFailure) { Log("unavailable stage=" + _createStage + ": " + e); _loggedFailure = true; }
            Clear("error");
            _retryAt = ShopUnscaledTime() + ShopRetrySeconds;
        }
    }

    /// <summary>Reads what this frame observed. Also the single source of the payment gate:
    /// a MOD shop may serve a payment only in the Active outcome.</summary>
    private static HeroShopRetention.Probe Observe(out Kingdom kingdom, out Transform layer, bool useSnapshot = false)
    {
#if IL2CPP
        bool hasShop = Il2CppFastRead.IsLive(_object) || Il2CppFastRead.IsLive(_kingdom);
#else
        bool hasShop = _object != null || _kingdom != null;
#endif
        bool client = IsClient;
        bool contextRead = TryContext(out kingdom, out layer, useSnapshot);
#if IL2CPP
        bool sameWorld = contextRead && hasShop && Il2CppFastRead.IsLive(_object) && Il2CppFastRead.IsLive(_kingdom) && Il2CppFastRead.IsLive(_layer)
#else
        bool sameWorld = contextRead && hasShop && _object != null && _kingdom != null && _layer != null
#endif
            && client == _clientShop && kingdom.Pointer == _kingdom.Pointer && layer.Pointer == _layer.Pointer;
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (sameWorld && client)
        {
            var position = MusketeerNetwork.ClientShopPosition;
            if (!_object.transform.position.Equals(position)) _object.transform.position = position;
        }
#endif
#if IL2CPP
        Game.State gameState = contextRead ? ShopState(useSnapshot) : default;
        bool playing = contextRead && PlayingState(gameState);
        bool menu = contextRead && gameState == Game.State.Menu;
        bool sceneAlive = Il2CppFastRead.IsLive(_object) && Il2CppFastRead.ActiveInHierarchy(_object) && Il2CppFastRead.IsLive(_layer) && ShopLayerActive(_layer, useSnapshot);
#else
        bool playing = contextRead && PlayingState(Managers.Inst.game.state);
        bool menu = contextRead && Managers.Inst.game.state == Game.State.Menu;
        bool sceneAlive = _object != null && _object.activeInHierarchy && _layer != null && _layer.gameObject.activeInHierarchy;
#endif
        return new HeroShopRetention.Probe
        {
            FeatureEnabled = ModConfig.Enabled.Value && ModConfig.MusketeerEnabled.Value,
            Offline = ShopOffline(useSnapshot),
            HasShop = hasShop,
            SameScene = contextRead,
            Playing = playing,
            Menu = menu,
            SameWorld = sameWorld,
            HeaderOk = contextRead && sameWorld && (client || HeaderMatches(useSnapshot)),
            SceneAlive = sceneAlive,
        };
    }

    /// <summary>Same-scene world context: the current kingdom and its GameLayer.
    /// A native Menu pause keeps both readable, so retention must not depend on Game.State.</summary>
    private static bool TryContext(out Kingdom kingdom, out Transform layer, bool useSnapshot = false)
    {
        kingdom = null; layer = null;
        if (!ModConfig.Enabled.Value || !ModConfig.MusketeerEnabled.Value || !ShopOffline(useSnapshot)) return false;
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (IsClient && !MusketeerNetwork.ClientShopActive) return false;
#endif
#if BIE && IL2CPP && !ANDROID
        if (useSnapshot && FrameWorldContext.Frame >= 0)
            return FrameWorldContext.TryGetShopContext(out kingdom, out layer);
#endif
#if IL2CPP
        var managers = Il2CppFastRead.ManagersInst();
        if (!Il2CppFastRead.IsLive(managers) || !Il2CppFastRead.IsLive(managers.game) || !Il2CppFastRead.IsLive(managers.world) || !Il2CppFastRead.IsLive(managers.payables)
            || !Il2CppFastRead.IsLive(managers.kingdom) || !managers.kingdom.HasBorderLoaded || !Il2CppFastRead.IsLive(managers.world.gameLayer)) return false;
#else
        var managers = Managers.Inst;
        if (managers == null || managers.game == null || managers.world == null || managers.payables == null
            || managers.kingdom == null || !managers.kingdom.HasBorderLoaded || managers.world.gameLayer == null) return false;
#endif
        kingdom = managers.kingdom; layer = managers.world.gameLayer;
        return true;
    }

#if IL2CPP
    private static Game.State ShopState(bool useSnapshot)
    {
#if BIE && !ANDROID
        if (useSnapshot && FrameWorldContext.Frame >= 0) return FrameWorldContext.State;
        return Il2CppFastRead.ManagersInst().game.state;
#else
        return Il2CppFastRead.GameState(Il2CppFastRead.ManagersInst().game);
#endif
    }

    private static bool ShopLayerActive(Transform layer, bool useSnapshot)
    {
#if BIE && !ANDROID
        if (useSnapshot && FrameWorldContext.Frame >= 0) return FrameWorldContext.LayerActive(layer);
#endif
        return Il2CppFastRead.ComponentActiveInHierarchy(layer);
    }

    private static float ShopTime()
    {
#if BIE && !ANDROID
        return FrameWorldContext.TimeNow;
#else
        return Il2CppFastRead.TimeNow();
#endif
    }
#endif

    private static bool PlayingState(Game.State state) => state == Game.State.Playing
#if BIE || (ANDROID && IL2CPP)
        || state == Game.State.NetworkClientPlaying
#endif
        ;

    private static string ClientStatusOrWaiting()
    {
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (IsClient) return MusketeerNetwork.ClientStatusText;
#endif
        return "等待可用的领地";
    }

    private static bool ShopOffline(bool useSnapshot)
    {
        if (IsClient) return true;
#if BIE && IL2CPP && !ANDROID
        if (useSnapshot && FrameWorldContext.Frame >= 0) return FrameWorldContext.HasWorldAuth;
        return NetworkBigBoss.HasWorldAuth;
#elif IL2CPP
        return Il2CppFastRead.HasWorldAuth();
#else
        return NetworkBigBoss.HasWorldAuth;
#endif
    }

    private static float ShopUnscaledTime()
    {
#if BIE && IL2CPP && !ANDROID
        return FrameWorldContext.UnscaledTime;
#elif IL2CPP
        return Il2CppFastRead.UnscaledTimeNow();
#else
        return Time.unscaledTime;
#endif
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


    internal static bool CanPurchase() => CanPurchase(observeFrame: false);

    private static bool CanPurchase(bool observeFrame)
    {
        try
        {
            // Payment is served only in the policy's Active outcome: same world, playing, valid
            // header. A Menu pause retains the shop but never re-enables payment. The cached
            // native Bow prefab must still be exact before any coin may be accepted: an
            // unavailable asset blocks payment up front instead of taking and refunding 4 coins.
#if IL2CPP
            if (_clearing || _retiring || !Il2CppFastRead.IsLive(_object)
                || !Il2CppFastRead.IsLive(_payable) || !Il2CppFastRead.IsLive(_owner)
                || (observeFrame ? ShopSaving() : IslandSaveData.isSavingGame)
#else
            if (_clearing || _retiring || _object == null || _payable == null || _owner == null
                || (observeFrame ? ShopSaving() : IslandSaveData.isSavingGame)
#endif
                ) return false;
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
            if (IsClient)
                return MusketeerNetwork.ClientShopCanPay && _pendingClientBuy == null
                    && HeroShopRetention.CanServe(Observe(out _, out _, useSnapshot: observeFrame));
#endif
            if (!_rackLayoutReady || !MusketeerIdentity.CanPurchaseObserved(observeFrame) || RackCount(observeFrame) >= 3) return false;
            if (!HeroShopRetention.CanServe(Observe(out _, out _, useSnapshot: observeFrame))) return false;
            return BowReady();
        }
        catch { return false; }
    }

    internal static bool CanPlayerPurchase(Player player)
    {
        try
        {
            // PayableComponent first applies the native base CanPay restrictions (crown,
            // mount, transformed/petrified/gliding and global payment blockers).
            if (!CanPurchase() || player == null || !player.hasLocalAuthority || player.wallet == null
                || !player.gameObject.activeInHierarchy) return false;
            if (IsClient && player.playerId != 1) return false;
            if ((_kingdom.playerOne == null || _kingdom.playerOne.Pointer != player.Pointer)
                && (_kingdom.playerTwo == null || _kingdom.playerTwo.Pointer != player.Pointer)) return false;
            if (player._payState == Player.PayState.Completed)
                return player._completingPayable != null && player._completingPayable.Pointer == _payable.Pointer
                    && player._floatingCurrency != null && player._floatingCurrency.Count == Price
                    && Payment.IsArmed(player.Pointer.ToInt64());
            // Native UpdatePayState sets Transaction then calls Select before invoking
            // TransactionStarted. Do not require the receipt during that initial Select;
            // it is mandatory at Completed, before TransactionComplete can spend coins.
            return true;
        }
        catch { return false; }
    }

#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
    internal static bool IsShopPayable(Payable payable)
        => _payable != null && payable != null && _payable.Pointer == payable.Pointer;

    internal static bool CanServeRemotePurchase()
    {
        try
        {
            return NetworkBigBoss.IsOnline && MusketeerNetwork.AllowsHostAuthority
                && TryGetLiveHostShop(out var game) && HostPaymentOpen(game);
        }
        catch { return false; }
    }

    private static bool TryGetLiveHostShop(out Game game)
    {
        game = null;
        if (_clientShop || _clearing || _retiring || _object == null || !_object.activeInHierarchy
            || _owner == null || _payable == null) return false;
        var probe = Observe(out _, out _);
        if (!probe.SameWorld || !probe.HeaderOk || !probe.SceneAlive || !(probe.Playing || probe.Menu)) return false;
        game = Managers.Inst?.game;
        return game != null;
    }

    internal static void TryGetHostShopSnapshot(out bool active, out bool canPay, out float x, out float y, out float z)
    {
        active = canPay = false;
        x = y = z = 0f;
        if (!MusketeerNetwork.AllowsHostAuthority || !TryGetLiveHostShop(out var game)) return;
        var position = _object.transform.position;
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z)) return;
        (x, y, z) = (position.x, position.y, position.z);
        active = true;
        canPay = HostPaymentOpen(game);
    }

    private static bool HostPaymentOpen(Game game)
    {
        bool remoteMenu = RemoteMenuOpen(game);
        return !ShopSaving() && (game.state == Game.State.Playing || remoteMenu)
            && _rackLayoutReady && MusketeerIdentity.CanPurchaseObserved(false, remoteMenu)
            && RackCount(remoteMenu: remoteMenu) < MusketeerShopRules.RackCapacity && BowReady();
    }

    private static bool RemoteMenuOpen(Game game)
        => game != null && game.state == Game.State.Menu && NetworkBigBoss.IsOnline && game.playingOrInMenuWithClient;

    internal static bool TryServeRemotePurchase(byte expectedPrice)
    {
        try
        {
            return expectedPrice == Price && CanServeRemotePurchase()
                && TryCreateGun(out _, RemoteMenuOpen(Managers.Inst?.game));
        }
        catch (Exception e)
        {
            Log("remote purchase rejected: " + e.GetType().Name);
            return false;
        }
    }

    internal static void BeginClientPurchase(Payable payable)
    {
        Player player = null;
        try
        {
            if (!IsShopPayable(payable)) return;
            player = payable.interactingPlayer ?? _kingdom?.playerTwo;
            if (TryHoldClientCoins(player)) return;
        }
        catch (Exception e) { Log("client purchase could not start: " + e.GetType().Name); }

        try
        {
            if (player == null || !player.hasLocalAuthority || player._completingPayable == null
                || player._completingPayable.Pointer != payable.Pointer || !(player._floatingCurrency?.Count > 0)) return;
            Payment.Clear(player.Pointer.ToInt64());
            NotifyPaymentRejected(player);
            player.CancelTransaction();
            player.DropFloatingCurrency();
        }
        catch (Exception e) { Log("client floating refund failed: " + e.GetType().Name); }
    }

    private static bool TryHoldClientCoins(Player player)
    {
        if (!IsClient || !_clientShop || player == null || player.playerId != 1 || !player.hasLocalAuthority
            || player._payState != Player.PayState.Completed || !CanPlayerPurchase(player)) return false;

        var floating = player._floatingCurrency;
        var coins = new DroppableCurrency[Price];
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

        if (!MusketeerNetwork.TryBeginClientBuy(Price, out uint reqId)) return false;
        Payment.Clear(player.Pointer.ToInt64());
        _pendingClientBuy = new ClientPurchase
        {
            Player = player, Wallet = player.wallet, Coins = coins, RequestId = reqId
        };
        // The native completion path consumes and clears the floating list after this callback.
        floating.Clear();
        _payable.forceBlockPayment = true;
        return true;
    }

    internal static void ApplyClientBuyOutcome(MusketeerSync.BuyStatus status, uint reqId)
    {
        var pending = _pendingClientBuy;
        if (pending == null || pending.RequestId != reqId) return;
        SettleClientPurchase(status == MusketeerSync.BuyStatus.Approved);
    }

    internal static void CancelClientPurchase()
    {
        if (_pendingClientBuy == null) return;
        MusketeerNetwork.CancelClientBuy();
    }

    private static void SettleClientPurchase(bool consume)
    {
        var pending = _pendingClientBuy;
        _pendingClientBuy = null;
        try
        {
            if (consume)
            {
                foreach (var coin in pending.Coins)
                    if (coin != null) coin.PayableTransactionComplete();
                return;
            }

            bool sameLayer = _layer != null && Managers.Inst?.world?.gameLayer == _layer;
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
#endif

    private static void Create(Kingdom kingdom, Transform layer)
    {
        _createStage = "register-owner";
        bool client = IsClient;
        if (!client && NetworkPostbox.Instance == null) return;
        if (!_registered)
        {
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(MusketeerShopOwner)))
                ClassInjector.RegisterTypeInIl2Cpp(typeof(MusketeerShopOwner), new RegisterTypeOptions
                { Interfaces = new[] { typeof(IPayableComponentOwner) } });
            _registered = true;
        }
        _createStage = "load-art";
        if (!LoadArt()) { _status = "火铳铺素材尚未就绪"; return; }
        var payables = Managers.Inst.payables;
        float halfWidth = MusketeerShopRules.HalfWidth;
        Vector3 shopPosition = default;
        float rootY = 0f;
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (client) shopPosition = MusketeerNetwork.ClientShopPosition;
#endif
        if (!client)
        {
            _createStage = "find-position";
#if IL2CPP || MONO
            float left = HeroShopPlacementNative.PlacementBorderSide(kingdom, Side.Left);
            float right = HeroShopPlacementNative.PlacementBorderSide(kingdom, Side.Right);
#else
            float left = kingdom.GetBorderSideIntact(Side.Left), right = kingdom.GetBorderSideIntact(Side.Right);
#endif
            if (!HeroShopPlacementNative.Find(payables, left, right,
                halfWidth, out float layoutCenter))
            { _status = "完整城墙内暂时没有合适的商店空位"; return; }

            float position = layoutCenter - MusketeerShopRules.LayoutCenterX;
            _createStage = "ground-reference";
            if (!TryNativeGroundAnchor(layer, out rootY, out float groundY))
            {
                _status = "等待原生商店地面参照";
                return; // no same-world native shop yet: never fall back to a guessed height
            }
            shopPosition = new Vector3(position, groundY, layer.position.z);
        }
        _kingdom = kingdom; _layer = layer; _clientShop = client;
        _createStage = "create-renderer";
        _object = new GameObject("KEM_MusketeerShop");
        _object.SetActive(false);
        _object.transform.SetParent(layer, false);
        _object.transform.position = shopPosition;
        var renderer = _object.AddComponent<SpriteRenderer>();
        _renderer = renderer;
        renderer.sprite = _sprite;
        // Match a currently active native shop's render layer/material without modifying it.
        var all = payables.AllPayables;
        for (int i = 0; all != null && i < Math.Min(all.Length, 4096); i++)
        {
            var shop = all[i];
            if (shop == null || !shop.isActiveAndEnabled || shop.TryCast<PayableShop>() == null) continue;
            var native = shop.GetComponentInChildren<SpriteRenderer>();
            if (native == null) continue;
            renderer.sortingLayerID = native.sortingLayerID;
            renderer.sortingOrder = native.sortingOrder;
            if (native.sharedMaterial != null) renderer.sharedMaterial = native.sharedMaterial;
            if (!client) _object.transform.position = new Vector3(_object.transform.position.x,
                _object.transform.position.y, native.transform.position.z);
            break;
        }
        _v2 = ShopV2Visuals.Bind(_object, _renderer, ShopV2Kind.Musket);
        if (_v2 == null) throw new InvalidOperationException("V2 shop layers unavailable");
        _createStage = "create-owner";
        if (!client) _object.AddComponent<CRPCStamp>();
        _owner = _object.AddComponent<MusketeerShopOwner>();
        _owner.Initialize();
        _createStage = "create-payable";
        _payable = _object.AddComponent<PayableComponent>();
        _payable.forceBlockPayment = true;
        _payable.Init(_owner.Cast<IPayableComponentOwner>());
        _payable.Price = Price;
        _payable.Currency = CurrencyType.Coins;
        _payable.priceIncrease = 0;
        _payable.indicatorSpacing = 0.4f;
        _payable.indicatorOffset = Vector2.zero;
        _payable.repositionInSplitScreen = false;
        _payable.playerPayPointOffset = Vector2.zero;
        _payable.playerPayDistance = 1f;
        _payable.payablePlacementExclusionOffset = new Vector2(MusketeerShopRules.LayoutCenterX, 0f);
        _payable.payablePlacementExclusionDistance = halfWidth;
        _payable.glowOnSelect = false;
        _payable.needsNewNetId = false;
        _started = (Il2CppSystem.Action<Player>)OnTransactionStarted;
#if MONO
        _payable.OnTransactionStartedCallback += _started;
#else
        _payable.add_OnTransactionStartedCallback(_started);
#endif
        // The component's real interface dispatch is checked before making it selectable.
        var ownerInterface = _owner.Cast<IPayableComponentOwner>();
        _createStage = "owner-callback-preflight";
        if (ownerInterface.OnPay == null) throw new InvalidOperationException("owner interface callback missing");
        _createStage = "owner-canpay-preflight";
        if (ownerInterface.CanPay(null))
            throw new InvalidOperationException("owner interface eligibility preflight failed");
        _createStage = "owner-lock-preflight";
        LockIndicator.LockReason lockReason = LockIndicator.LockReason.Invalid;
        if (ownerInterface.IsLocked(null, out lockReason) || lockReason != LockIndicator.LockReason.NotLocked)
            throw new InvalidOperationException("owner interface lock-reason roundtrip failed");
        Log("owner preflight passed: callback=true canPay(null)=false locked=false reason=" + lockReason);
        _createStage = "register-header";
        if (!client)
        {
            _postbox = NetworkPostbox.Instance;
            _header = _postbox.RegisterObject(_object, CRPCType.SemiStatic);
            if (!HeaderMatches()) throw new InvalidOperationException("native payment header registration failed");
        }
        _createStage = "activate";
        _lighting = new CustomShopLighting("MusketeerShop");
        if (!_lighting.Attach(_object.transform, BiomeHolder.Inst?.BiomeIndex ?? -1)) Log("lighting: " + _lighting.Status);
        _object.SetActive(true); // native Awake/OnEnable initialize and register exactly once
        _payable.forceBlockPayment = !CanPurchase();
        _status = "火铳铺：4 金币";
        _createStage = "ready";
        if (!client)
        {
            Log("ground source=native-root rootY=" + rootY.ToString("F4")
                + " bodyOffset=" + HeroShopGrounding.BodyGroundOffset.ToString("F4")
                + " groundY=" + shopPosition.y.ToString("F4") + " finalY=" + shopPosition.y.ToString("F4"));
            Log("ready x=" + shopPosition.x.ToString("F2") + " native-payment=registered price=4");
        }
    }

    private static bool TryNativeGroundAnchor(Transform layer, out float rootY, out float groundY)
    {
        rootY = 0f; groundY = 0f;
        var all = Managers.Inst.payables.AllPayables;
        for (int i = 0; all != null && i < Math.Min(all.Length, 4096); i++)
        {
            var shop = all[i];
            if (shop == null || shop.TryCast<PayableShop>() == null) continue;
            var tag = shop.GetComponent<ShopTag>();
            // Use only verified standard equipment-shop roots. Change-ruler/item shops
            // also derive PayableShop but are not evidence for a ground-contact anchor.
            if (tag == null || (tag.type != PayableShop.ShopType.Bow
                && tag.type != PayableShop.ShopType.Hammer && tag.type != PayableShop.ShopType.Scythe)) continue;
            var body = shop.GetComponent<SpriteRenderer>();
            if (body == null || body.sprite == null || !body.enabled
                || Math.Abs(body.sprite.pivot.y) > 0.001f) continue;
            var t = shop.transform;
            if (t == null) continue;
            // Native ShopPlanner.CreateShop instantiates every ground shop inside the current
            // level's GameLayer at the prefab root y; only such an active root is a reference
            // (2.4: the body renderer is ON that root). Another world's layer, an inactive or
            // pooled stub, a banner/tool child is not a baseline. IsChildOf is the established
            // current-world test for native shops (AutoRestockCounts, SiegeAmmoCounts).
            float y = t.position.y;
            bool sameWorld = layer != null && t.IsChildOf(layer);
            if (!HeroShopGrounding.TryResolve(sameWorld, shop.isActiveAndEnabled, y, out groundY)) continue;
            rootY = y;
            return true;
        }
        return false;
    }

#if BIE && IL2CPP && !ANDROID
    private static Il2CppFastRead.SemiCrpcStamp _registration;
#endif

    private static bool HeaderMatches(bool observeFrame = false)
    {
#if BIE && IL2CPP && !ANDROID
        return Il2CppFastRead.SemiCrpcHeaderMatches(ref _registration, _postbox, _header, _object, _payable, observeFrame);
#else
        if (_postbox == null) return false;
        var postbox = NetworkPostbox.Instance;
        if (postbox == null || _postbox.Pointer != postbox.Pointer || _header == null) return false;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(_object) || !Il2CppFastRead.IsLive(_payable)) return false;
#else
        if (_object == null || _payable == null) return false;
#endif
        var parent = _payable.parentHeaderRef;
        if (parent == null || parent.Pointer != _header.Pointer) return false;
        var referenced = _header.referencedGO;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(referenced) || referenced.Pointer != _object.Pointer) return false;
#else
        if (referenced == null || referenced.Pointer != _object.Pointer) return false;
#endif
        var id = _header.NetID;
        if (id == 0 || _header.RemoteMethodList == null || _header.RemoteMethodList.Count < 3) return false;
        return _postbox.MasterSemiCRPCHLookup.TryGetValue(_object, out var found)
            && found != null && found.Pointer == _header.Pointer
            && _postbox.SemiStaticObjects.TryGetValue(id, out var indexed)
            && indexed != null && indexed.Pointer == _header.Pointer;
#endif
    }

    private static void OnTransactionStarted(Player player)
    {
        if (player == null || !CanPurchase() || _payable == null
            || player.selectedPayable == null || player.selectedPayable.Pointer != _payable.Pointer) return;
        Payment.Arm(player.Pointer.ToInt64());
    }

    internal static void OnPay(Player player)
    {
        if (_clientShop || !NetworkBigBoss.HasWorldAuth || player == null || _payable == null || player._completingPayable == null
            || player._completingPayable.Pointer != _payable.Pointer) return;
        long payer = player.Pointer.ToInt64();
        if (!Payment.Consume(payer, player._payState == Player.PayState.Completed,
            player._floatingCurrency == null ? 0 : player._floatingCurrency.Count))
        {
            if (Payment.AlreadySettled(payer)) return; // repeated callback for the same native payment
            // The native final CanPay gate above prevents incomplete/unrecorded payments.
            // If another caller bypasses it, return only the actual floating objects, never
            // mint an assumed four coins. DropFloatingCurrency clears the source list, so
            // the native caller's later consume loop has nothing to charge a second time.
            if (player.hasLocalAuthority && player._payState == Player.PayState.Completed)
            {
                // Rejected responsibility boundary: this order is void and the native cancel
                // below only returns the floating coins. End the exact hold session before the
                // refund so the PerformPay postfix / continuation cannot arm it again.
                NotifyPaymentRejected(player);
                player.CancelTransaction();
                player.DropFloatingCurrency();
                Payment.Clear(payer);
                Log("unrecorded/incomplete callback cancelled; native floating coins returned");
            }
            return;
        }
        bool success = false;
        string reason = "商店已不可用";
        try { if (CanPurchase()) success = TryCreateGun(out reason); }
        catch (Exception e) { reason = e.GetType().Name; }
        if (!success)
        {
            // Rejected responsibility boundary: the native call still returns normally while
            // the order is refunded. End the exact hold session before the refund so the
            // PerformPay postfix / host fallback cannot treat this as a fulfilled order.
            NotifyPaymentRejected(player);
            // Coins already left the wallet on entering the native floating slots. The caller
            // consumes those slots after this callback, so restore only the wallet balance once.
            player.wallet.AddCurrency(CurrencyType.Coins, Price);
            Log("purchase rejected; refunded 4 coins: " + reason);
        }
        else Log("purchase completed");
        _status = success ? "火枪已上架，等待居民领取" : "未出货，已退还 4 金币";
    }

    internal static void Clear(string reason)
    {
        if (_clearing) return;
        bool hadState = _object != null || _payable != null || _owner != null || _kingdom != null
            || _header != null || _layer != null;
        bool wasRetrying = _retiring;
        bool ownsStock = !_clientShop && !IsClient && NetworkBigBoss.HasWorldAuth;
        _clearing = true;
        _retiring = true;
        _retryReason = reason;
        bool cleaned = false;
        try
        {
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
            CancelClientPurchase();
#endif
            if (_payable != null)
            {
                _payable.forceBlockPayment = true;
                CancelPendingTransactions();
#if MONO
                if (_started != null) _payable.OnTransactionStartedCallback -= _started;
#else
                if (_started != null) _payable.remove_OnTransactionStartedCallback(_started);
#endif
            }
            Payment.Clear();
            if (ownsStock && reason == "territory-contracted")
            {
                var state = MusketeerIdentity.Current;
                if (state == null || _layer == null || _kingdom == null)
                    throw new InvalidOperationException("stock withdrawal world unavailable");
                foreach (var career in state.Careers)
                {
                    if (career.Kind != MusketeerCareer.KindGun || career.StockSlot < 0 || career.Tool == null) continue;
                    var gun = career.Tool;
                    if (gun.pickedUp || gun.friendlyClaimer != null || gun.enemyClaimer != null) continue;
                    if (!CustomShopStocks.Musket.Capture(career, _layer))
                        throw new InvalidOperationException("stock withdrawal failed: " + CustomShopStocks.Musket.Fault);
                }
#if IL2CPP || MONO
                float left = HeroShopPlacementNative.PlacementBorderSide(_kingdom, Side.Left);
                float right = HeroShopPlacementNative.PlacementBorderSide(_kingdom, Side.Right);
#else
                float left = _kingdom.GetBorderSideIntact(Side.Left), right = _kingdom.GetBorderSideIntact(Side.Right);
#endif
                if (!float.IsFinite(left) || !float.IsFinite(right) || left > right
                    || !CustomShopStocks.Musket.Park(new Vector3((left + right) * .5f, _object.transform.position.y, _object.transform.position.z)))
                    throw new InvalidOperationException("stock safe anchor unavailable");
            }
            else if (ownsStock && !CustomShopStocks.Musket.ReleaseAll())
                throw new InvalidOperationException("stock release failed: " + CustomShopStocks.Musket.Fault);
            // Match the original registry, never delete a reused NetID from a new island.
            if (!_clientShop && !IsClient && _postbox != null && _header != null && _object != null
                && _postbox.MasterSemiCRPCHLookup.TryGetValue(_object, out var found)
                && found != null && found.Pointer == _header.Pointer)
                _postbox.DeregisterObject(_object, _header.NetID, CRPCType.SemiStatic);
            _lighting?.Dispose(); _lighting = null;
            if (_object != null) { _object.SetActive(false); UnityEngine.Object.Destroy(_object); }
            cleaned = true;
        }
        catch (Exception e)
        {
            // A failed withdrawal is an aborted rebuild, not a pending hold. Return
            // temporary fields before retrying teardown under the terminal reason.
            _retryReason = "error";
            if (ownsStock && !CustomShopStocks.Musket.ReleaseAll()) _status = "库存临时状态恢复待重试：" + CustomShopStocks.Musket.Fault;
            _cleanupRetryAt = Time.unscaledTime + 1f;
            if (!_cleanupFailureLogged) { Log("cleanup deferred/failed reason=" + reason + ": " + e.GetType().Name); _cleanupFailureLogged = true; }
        }
        finally
        {
            _clearing = false;
            if (cleaned)
            {
                _object = null; _payable = null; _owner = null; _kingdom = null; _layer = null;
                _postbox = null; _header = null; _started = null;
                _v2?.Clear(); _v2 = null;
                _renderer = null; _retiring = false; _clientShop = false;
                RackLayout.Reset(); _rackLayoutReady = false; _nextRackLayoutAt = 0f; RackItems.Clear();
                Array.Clear(RackItemCache, 0, RackItemCache.Length); SlotNumbers.Clear();
                _cleanupRetryAt = 0f; _cleanupFailureLogged = false; _menuSuspended = false;
                // One bounded line per real cleanup, never per frame with nothing to clean.
                if (hadState && !wasRetrying) Log("clear reason=" + reason);
                _visualSelection = -1; _visualSnapshots = 0; _visualDiagnosticFailed = false;
            }
        }
    }

    /// <summary>Menu pause with an open native transaction: cancel it through the native path
    /// exactly once so the floating coins return, then keep the retained shop payment-blocked.</summary>
    private static void SuspendPendingTransaction()
    {
        if (_payable == null || _kingdom == null) return;
        if (!Pending(_kingdom.playerOne) && !Pending(_kingdom.playerTwo)) return;
        CancelPendingTransactions();
        Log("pause with a pending payment; native cancellation returned the coins");
    }

    private static bool Pending(Player player)
    {
        if (player == null || !player.hasLocalAuthority || _payable == null) return false;
        return (player.selectedPayable != null && player.selectedPayable.Pointer == _payable.Pointer)
            || (player._completingPayable != null && player._completingPayable.Pointer == _payable.Pointer);
    }

    // Event-only diagnostic: inspect our shop and the selecting player's own hierarchy.
    // No scene scan, no renderer/material mutation; bounded to four selection snapshots.
    private static void ObserveVisualSelection()
    {
        try
        {
#if IL2CPP
            if (_visualDiagnosticFailed || !Il2CppFastRead.IsLive(_kingdom) || !Il2CppFastRead.IsLive(_object) || !Il2CppFastRead.IsLive(_payable)) return;
#else
            if (_visualDiagnosticFailed || _kingdom == null || _object == null || _payable == null) return;
#endif
            int selection = (Pending(_kingdom.playerOne) ? 1 : 0) | (Pending(_kingdom.playerTwo) ? 2 : 0);
            if (selection == _visualSelection) return;
            _visualSelection = selection;
            if (selection == 0 || _visualSnapshots >= 4) return;
            _visualSnapshots++;
            Log("visual-selection=" + selection + " snapshot=" + _visualSnapshots);
            DescribeRenderers("shop", _object, 14);
            if ((selection & 1) != 0) DescribeRenderers("player1", _kingdom.playerOne.gameObject, 18);
            if ((selection & 2) != 0) DescribeRenderers("player2", _kingdom.playerTwo.gameObject, 18);
        }
        catch (Exception e)
        {
            _visualDiagnosticFailed = true;
            Log("visual diagnostic unavailable: " + e.GetType().Name);
        }
    }

    private static void DescribeRenderers(string source, GameObject root, int limit)
    {
        if (root == null) return;
        var renderers = root.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; renderers != null && i < Math.Min(renderers.Length, limit); i++)
        {
            var r = renderers[i];
            if (r == null) continue;
            var material = r.sharedMaterial;
            var bounds = r.bounds;
            Log("visual " + source + " name=" + r.gameObject.name + " active=" + r.gameObject.activeInHierarchy
                + " enabled=" + r.enabled + " alpha=" + r.color.a.ToString("F2")
                + " z=" + r.transform.position.z.ToString("F4") + " order=" + r.sortingOrder
                + " bounds=" + bounds.center + "/" + bounds.size
                + " shader=" + (material != null && material.shader != null ? material.shader.name : "none")
                + " flash=" + (material != null && material.IsKeywordEnabled("FLASH_ON"))
                + " stencil=" + DescribeMaterialFloat(material, "_CustomStencilComp") + "/"
                + DescribeMaterialFloat(material, "_CustomStencilOp") + "/" + DescribeMaterialFloat(material, "_CustomStencilRef"));
        }
    }

    private static string DescribeMaterialFloat(Material material, string property)
        => material != null && material.HasProperty(property) ? material.GetFloat(property).ToString("F0") : "none";

    /// <summary>Call from the existing native Save prefix before wallet serialization.</summary>
    internal static void CancelPendingTransactions()
    {
        if (_payable != null && _kingdom != null)
        {
            Cancel(_kingdom.playerOne);
            Cancel(_kingdom.playerTwo);
        }
        Payment.Clear();
    }

    private static void Cancel(Player player)
    {
        if (player == null || !player.hasLocalAuthority) return;
        bool selected = player.selectedPayable != null && player.selectedPayable.Pointer == _payable.Pointer;
        bool completing = player._completingPayable != null && player._completingPayable.Pointer == _payable.Pointer;
        if (!selected && !completing) return;
        player.CancelTransaction();
        player.DropFloatingCurrency(); // same native cancellation refund; clears the list itself
        if (completing) player._completingPayable = null;
        if (selected) player.DeselectPayable();
    }


    private static readonly System.Collections.Generic.List<int> SlotNumbers = new();
    private static readonly System.Collections.Generic.List<MusketeerRackLayout.Item> RackItems = new(3);
    private static readonly MusketeerRackLayout.Item[] RackItemCache = new MusketeerRackLayout.Item[3];
    private static readonly MusketeerRackLayout RackLayout = new();
    private static bool _rackLayoutReady;
    private static bool _rackAnchorRemoteMenu;
    private static float _nextRackLayoutAt;

    /// <summary>Tick-only maintenance of the native Bow prefab cache. Discovery runs here - never
    /// on the payment path - at most once per bounded retry window, and any capture that stopped
    /// matching its world/pool identities is dropped first so no stale prefab can be spawned.</summary>
    private static void MaintainBowCache()
    {
        try
        {
            if (ReadBowContext(out var context) && BowUsable(in context)) return;
            if (BowCache.HasBinding || _bowPrefab != null) InvalidateBowCache("stale");
            if (!BowCache.TryBeginAttempt(ShopUnscaledTime())) return;
            if (!TryDiscoverBow(out string reason))
            {
                float now = ShopUnscaledTime();
                if (now >= _bowLogAt)
                {
                    _bowLogAt = now + BowLogIntervalSeconds;
                    Log("native bow prefab unavailable (" + reason + "); payment stays blocked");
                }
                return;
            }
            float observedAt = ShopUnscaledTime();
            if (observedAt >= _bowLogAt)
            {
                _bowLogAt = observedAt + BowLogIntervalSeconds;
                Log("native bow prefab cached name=" + BowCache.PrefabName + " captures=" + _bowCaptures);
            }
        }
        catch (Exception e)
        {
            InvalidateBowCache("error");
            float now = ShopUnscaledTime();
            if (now >= _bowLogAt)
            {
                _bowLogAt = now + BowLogIntervalSeconds;
                Log("bow cache maintenance failed: " + e.GetType().Name);
            }
        }
    }

    /// <summary>Payment-side read: the cached prefab exists and its full world/pool binding is
    /// still exact. Cheap and side-effect free; never discovers or enumerates assets.</summary>
    private static bool BowReady()
    {
        try { return ReadBowContext(out var context) && BowUsable(in context); }
        catch { return false; }
    }

    private static bool BowUsable(in MusketeerBowCachePolicy.Context context)
    {
        if (!TryPrefabIdentity(_bowPrefab, out long prefabPointer, out int prefabGoId)) return false;
        if (!BowCache.MatchesPrefab(prefabPointer, prefabGoId)) return false;
        return BowCache.TryUse(in context, BowPoolResolver);
    }

    /// <summary>Single source of the cached prefab identity: always the prefab GameObject, never
    /// the component wrapper (DroppableTool.Pointer and gameObject.Pointer are different native
    /// pointers, so mixing the two kinds silently rejects every capture). Capture and validation
    /// both consume this helper.</summary>
    private static bool TryPrefabIdentity(DroppableTool prefab, out long pointer, out int goId)
    {
        pointer = 0;
        goId = 0;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(prefab)) return false;
        pointer = Il2CppFastRead.ComponentGameObjectObjectPtr(prefab).ToInt64();
        if (pointer == 0) return false;
        goId = Il2CppFastRead.ComponentGameObjectInstanceId(prefab);
#else
        if (prefab == null || prefab.gameObject == null) return false;
        pointer = prefab.gameObject.Pointer.ToInt64();
        goId = prefab.gameObject.GetInstanceID();
#endif
        return pointer != 0;
    }

    private static void InvalidateBowCache(string reason)
    {
        if (!BowCache.HasBinding && _bowPrefab == null) return;
        BowCache.Invalidate();
        _bowPrefab = null;
        float now = ShopUnscaledTime();
        if (now + BowLogIntervalSeconds < _bowLogAt) _bowLogAt = now;
        if (now >= _bowLogAt)
        {
            _bowLogAt = now + BowLogIntervalSeconds;
            Log("bow cache invalidated reason=" + reason);
        }
    }

    /// <summary>Current world identities the cache is bound to. An unreadable context is
    /// fail-closed: the capture is not usable and payment stays blocked.</summary>
    private static bool ReadBowContext(out MusketeerBowCachePolicy.Context context)
    {
        context = default;
        try
        {
#if IL2CPP
            var managers = Il2CppFastRead.ManagersInst();
            var pools = managers?.pools;
            var world = managers?.world;
            var layer = Il2CppFastRead.IsLive(world) ? world.gameLayer : null;
            var biome = Il2CppFastRead.BiomeHolderInst();
            if (!Il2CppFastRead.IsLive(pools) || !Il2CppFastRead.IsLive(layer) || !Il2CppFastRead.IsLive(biome)) return false;
            int biomeIndex = Il2CppFastRead.BiomeIndex();
            if (biomeIndex < 0) return false;
#else
            var managers = Managers.Inst;
            var pools = managers != null ? managers.pools : null;
            var world = managers != null ? managers.world : null;
            var biome = BiomeHolder.Inst;
            if (pools == null || world == null || world.gameLayer == null || biome == null || biome.BiomeIndex < 0) return false;
            var layer = world.gameLayer;
            int biomeIndex = biome.BiomeIndex;
#endif
            context = new MusketeerBowCachePolicy.Context
            {
                WorldReady = true,
                PoolManager = pools.Pointer.ToInt64(),
                World = layer.Pointer.ToInt64(),
                Biome = biome.Pointer.ToInt64(),
                BiomeIndex = biomeIndex,
            };
            return true;
        }
        catch { return false; }
    }

    /// <summary>Live resolver for the captured name: the pool must still be the exact captured
    /// instance AND still base on the exact captured prefab asset. Any mismatch - rebuilt pools,
    /// name reuse, missing pool - returns 0 and the payment gate treats the capture as stale.</summary>
    private static long ResolveBowPoolPointer(string name)
    {
        try
        {
            var prefab = _bowPrefab;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(prefab) || string.IsNullOrEmpty(name)) return 0;
            var prefabRoot = Il2CppFastRead.ComponentGameObjectObjectPtr(prefab);
            if (prefabRoot == IntPtr.Zero) return 0;
            var managers = Il2CppFastRead.ManagersInst();
            var pools = Il2CppFastRead.IsLive(managers) ? managers.pools : null;
            if (!Il2CppFastRead.IsLive(pools)) return 0;
            var pool = pools.GetPoolByPrefabName(name);
            if (!Il2CppFastRead.IsLive(pool)) return 0;
            var poolPrefab = pool.prefab;
            return Il2CppFastRead.IsLive(poolPrefab) && poolPrefab.Pointer == prefabRoot ? pool.Pointer.ToInt64() : 0;
#else
            if (prefab == null || prefab.gameObject == null || string.IsNullOrEmpty(name)) return 0;
            var pools = Managers.Inst != null ? Managers.Inst.pools : null;
            if (pools == null) return 0;
            var pool = pools.GetPoolByPrefabName(name);
            if (pool == null || pool.prefab == null) return 0;
            return pool.prefab.Pointer == prefab.gameObject.Pointer ? pool.Pointer.ToInt64() : 0;
#endif
        }
        catch { return 0; }
    }

    /// <summary>Bounded discovery of the already-loaded native Bow prefab. Preferred source: the
    /// exact DroppableTool a live native equipment shop holds as PayableShop.itemPrefab - the same
    /// reference native CreateItem() spawns. Fallback (no Bow shop placed yet): the already-
    /// registered native ToolBow pool's own prefab, resolved by its verified native pool key. No
    /// Resources enumeration, no guessed asset path, and a spawned live instance is rejected by
    /// ValidateBowCandidate. Runs only from MaintainBowCache.</summary>
    private static bool TryDiscoverBow(out string reason)
    {
        reason = "没有可用的原生弓商店";
        var managers = Managers.Inst;
        if (managers == null) { reason = "世界上下文尚未就绪"; return false; }
        var pools = managers.pools;
        if (pools == null) { reason = "对象池尚未就绪"; return false; }
        var layer = managers.world != null ? managers.world.gameLayer : null;
        var all = managers.payables != null ? managers.payables.AllPayables : null;
        for (int i = 0; layer != null && all != null && i < Math.Min(all.Length, PayableScanLimit); i++)
        {
            var shop = all[i];
            if (shop == null || !shop.isActiveAndEnabled || shop.transform == null || !shop.transform.IsChildOf(layer)) continue;
            var native = shop.TryCast<PayableShop>();
            if (native == null) continue;
            var droppable = native.itemPrefab;
            if (droppable == null || droppable.gameObject == null) continue;
            var tool = droppable.TryCast<DroppableTool>();
            if (tool == null) continue;
            if (!ValidateBowCandidate(tool, pools, out var pool, out reason)) continue;
            if (TryCaptureBow(tool, pool, out reason)) return true;
        }
        return TryDiscoverBowFallback(out reason);
    }

    /// <summary>Fallback when no native Bow shop is placed yet: the already-registered native
    /// ToolBow pool's own prefab. The name is the verified native pool key (resources.assets holds
    /// exactly one Bow tool "ToolBow", id 19747, and its native pool "ToolBow (Pool)", id 36589),
    /// the object is the pool's asset - never a spawned instance - and the same
    /// ValidateBowCandidate rules apply unchanged.</summary>
    private static bool TryDiscoverBowFallback(out string reason)
    {
        reason = "原生弓具池尚未注册";
        var managers = Managers.Inst;
        if (managers == null) { reason = "世界上下文尚未就绪"; return false; }
        var pools = managers.pools;
        if (pools == null) { reason = "对象池尚未就绪"; return false; }
        var pool = pools.GetPoolByPrefabName(NativeBowPrefabName);
        if (pool == null || pool.prefab == null) return false;
        var tool = pool.prefab.GetComponent<DroppableTool>();
        if (tool == null) { reason = "ToolBow 池 prefab 缺少 DroppableTool 组件"; return false; }
        if (!ValidateBowCandidate(tool, pools, out var resolved, out reason)) return false;
        return TryCaptureBow(tool, resolved, out reason);
    }

    /// <summary>Commits one validated candidate. The capture takes the identity from the shared
    /// TryPrefabIdentity (GameObject pointer + Unity instance id) and immediately runs the
    /// payment-path validator as a live self-check, so a component/GameObject pointer mix-up can
    /// never bind silently; a failed self-check drops the capture and keeps the bounded retry
    /// cadence instead of rescanning every frame.</summary>
    private static bool TryCaptureBow(DroppableTool tool, Pool pool, out string reason)
    {
        reason = "弓具身份尚未就绪";
        if (!TryPrefabIdentity(tool, out long prefabPointer, out int prefabGoId)) return false;
        if (!ReadBowContext(out var context)) { reason = "世界上下文尚未就绪"; return false; }
        BowCache.Capture(prefabPointer, prefabGoId, tool.gameObject.name, pool.Pointer.ToInt64(), in context);
        if (!BowCache.HasBinding) { reason = "弓具身份未通过捕获校验"; return false; }
        _bowPrefab = tool;
        if (!BowUsable(in context))
        {
            _bowPrefab = null;
            BowCache.Invalidate();
            BowCache.DeferRetry(Time.unscaledTime, MusketeerBowCachePolicy.RetrySeconds);
            reason = "弓具身份自检未通过";
            return false;
        }
        _bowCaptures++;
        reason = "";
        return true;
    }

    /// <summary>A candidate is only the real native asset when its Persistent contract is intact,
    /// it is not a live world instance, and the live PoolManager already bases a pool on that
    /// exact prefab. Everything else keeps the cache empty (payment blocked) instead of spawning
    /// through a wrong or stale pool.</summary>
    private static bool ValidateBowCandidate(DroppableTool tool, PoolManager pools, out Pool pool, out string reason)
    {
        pool = null;
        reason = "原生弓具尚未就绪";
        if (tool == null || tool.gameObject == null || tool.gameObject.tag != "Bow")
        { reason = "候选弓具标签不是 Bow"; return false; }
        var persistent = tool.GetComponent<Persistent>();
        if (persistent == null || !persistent.persistObject || string.IsNullOrEmpty(persistent.path))
        { reason = "原生弓具持久字段缺失"; return false; }
        // A spawned live instance is never a prefab: it lives under the current world GameLayer.
        if (MusketeerAccess.InWorld(tool.gameObject)) { reason = "候选弓具是场上实例"; return false; }
        pool = pools.GetPoolByPrefabName(tool.gameObject.name);
        if (pool == null || pool.prefab == null) { reason = "原生弓具尚无对象池"; return false; }
        if (pool.prefab.Pointer != tool.gameObject.Pointer) { reason = "同名弓具与对象池不匹配"; return false; }
        return true;
    }
    // A claimed gun is physically on the rack until pickup and occupies its slot; only an
    // unclaimed gun without a placed receipt is a real anomaly and keeps the shop locked.
    private static int RackCount(bool observeFrame = false, bool remoteMenu = false)
    {
        if (!ReadRackItems(observeFrame, remoteMenu)) return MusketeerShopRules.RackCapacity;
        foreach (var item in RackItems)
            if (item.Unclaimed && !RackLayout.IsPlaced(item)) return MusketeerShopRules.RackCapacity;
        return RackItems.Count;
    }

    private static bool RackContextReady(bool observeFrame = false, bool remoteMenu = false)
    {
#if IL2CPP
        if (_clearing || _retiring || !Il2CppFastRead.IsLive(_object) || !Il2CppFastRead.IsLive(_layer)
            || (observeFrame ? ShopSaving() : IslandSaveData.isSavingGame)
            || (!remoteMenu && Il2CppFastRead.TimeScale() <= 0f)) return false;
#else
        if (_clearing || _retiring || _object == null || _layer == null
            || (observeFrame ? ShopSaving() : IslandSaveData.isSavingGame)
            || (!remoteMenu && Time.timeScale <= 0f)) return false;
#endif
        var probe = Observe(out _, out _, useSnapshot: observeFrame);
        if (!HeroShopRetention.CanServe(in probe)
            && !(remoteMenu && HeroShopRetention.Decide(in probe) == HeroShopRetention.Outcome.Keep)) return false;
        var state = MusketeerIdentity.Current;
        if (state == null || !state.Ready || state.ReadOnly || state.Unresolved || !state.HasBaseline
            || state.Epoch == null || state.StockRestores.Count != 0) return false;
        // Match the manual shop's existing state gates, not automatic population coverage.
        // An unrelated unbound historical unit must neither trigger native roster reads here
        // nor newly lock manual purchases. TryContext uses Identity's existing per-frame cache.
        return MusketeerIdentity.TryContext(out string context, out long world, observeFrame: observeFrame)
            && context == state.ContextKey && world == state.World;
    }

    // Read only the already-bound identity registry; no scene/resource discovery and no writes
    // until every slot has been checked for duplicate/invalid metadata.
    private static bool ReadRackItems(bool observeFrame = false, bool remoteMenu = false)
    {
        RackItems.Clear(); SlotNumbers.Clear();
        if (!RackContextReady(observeFrame, remoteMenu)) return false;
        var state = MusketeerIdentity.Current;
        if (state == null) return false;
        int occupied = 0;
        foreach (var career in state.Careers)
        {
            if (career == null) return false;
            if (career.Kind != MusketeerCareer.KindGun || career.StockSlot == MusketeerCareer.NoStockSlot) continue;
            // Check managed slot metadata before native proof: even malformed duplicate
            // records can never expand this path beyond three native gun inspections.
            if (!MusketeerShopRules.ValidSlot(career.StockSlot)
                || (occupied & (1 << career.StockSlot)) != 0) return false;
            occupied |= 1 << career.StockSlot;
            if (!MusketeerIdentity.StockClaimProven(career)) return false;
            var gun = career.Tool;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(gun) || Il2CppFastRead.ComponentGameObjectPtr(gun) == IntPtr.Zero) return false;
            var stamp = new MusketeerRackLayout.Stamp(career, state, career.Life, gun.Pointer.ToInt64(),
                Il2CppFastRead.ComponentGameObjectInstanceId(gun), Il2CppFastRead.InstanceId(_object), _layer.Pointer.ToInt64());
#else
            if (gun == null || gun.gameObject == null) return false;
            var stamp = new MusketeerRackLayout.Stamp(career, state, career.Life, gun.Pointer.ToInt64(),
                gun.gameObject.GetInstanceID(), _object.GetInstanceID(), _layer.Pointer.ToInt64());
#endif
            int slot = career.StockSlot;
            var item = RackItemCache[slot];
            if (item == null)
            {
                item = new MusketeerRackLayout.Item { Slot = slot };
                var captured = item;
                item.MoveAndVerify = (x, y, z) => AnchorRackGun((MusketeerIdentity.Career)captured.Identity.Career,
                    captured.Identity, captured.Slot, x, y, z);
                RackItemCache[slot] = item;
            }
            item.Identity = stamp;
#if IL2CPP
            item.Unclaimed = !Il2CppFastRead.IsLive(gun.friendlyClaimer) && !Il2CppFastRead.IsLive(gun.enemyClaimer)
                && !Il2CppFastRead.DroppablePickedUp(gun);
#else
            item.Unclaimed = gun.friendlyClaimer == null && gun.enemyClaimer == null && !gun.pickedUp;
#endif
            RackItems.Add(item);
            SlotNumbers.Add(slot);
        }
        return MusketeerShopRules.TryMask(SlotNumbers, out _);
    }

    private static bool AnchorRackGun(MusketeerIdentity.Career career, MusketeerRackLayout.Stamp stamp,
        int slot, float x, float y, float z)
    {
        if (!RackContextReady(remoteMenu: _rackAnchorRemoteMenu) || !ReferenceEquals(MusketeerIdentity.Current, stamp.State)
            || career.Life != stamp.Life || career.StockSlot != slot
            || !MusketeerIdentity.StockClaimProven(career)) return false;
        var gun = career.Tool;
        if (gun == null || gun.Pointer.ToInt64() != stamp.Pointer || gun.gameObject == null
            || gun.gameObject.GetInstanceID() != stamp.Instance || _object.GetInstanceID() != stamp.Shop
            || _layer.Pointer.ToInt64() != stamp.Layer || gun.pickedUp
            || gun.friendlyClaimer != null || gun.enemyClaimer != null) return false;
        var body = gun.GetComponent<Rigidbody2D>();
        if (body == null || !body.isKinematic) return false; // native load must finish its own stock-physics restore
        Vector3 target = _object.transform.position + new Vector3(x, y, z);
        if (CustomShopStocks.Musket.Holds(gun))
        {
            if (!CustomShopStocks.Musket.Place(gun, target)) return false;
            // The controller may have ended a recycled/claimed lease without moving.
            // Never follow that result with an unguarded fallback transform write.
            return RackContextReady(remoteMenu: _rackAnchorRemoteMenu) && ReferenceEquals(MusketeerIdentity.Current, stamp.State)
                && career.Life == stamp.Life && career.StockSlot == slot && MusketeerIdentity.StockClaimProven(career)
                && career.Tool != null && career.Tool.Pointer.ToInt64() == stamp.Pointer
                && career.Tool.gameObject.GetInstanceID() == stamp.Instance && _object.GetInstanceID() == stamp.Shop
                && _layer.Pointer.ToInt64() == stamp.Layer && !gun.pickedUp
                && gun.friendlyClaimer == null && gun.enemyClaimer == null && SamePosition(gun.transform.position, target);
        }
        if (!SamePosition(gun.transform.position, target)) gun.transform.position = target;
        return SamePosition(gun.transform.position, target);
    }

    private static bool SamePosition(Vector3 actual, Vector3 target)
        => float.IsFinite(actual.x) && float.IsFinite(actual.y) && float.IsFinite(actual.z)
            && Mathf.Abs(actual.x - target.x) < 0.001f && Mathf.Abs(actual.y - target.y) < 0.001f
            && Mathf.Abs(actual.z - target.z) < 0.001f;
    private static bool WithdrawOutsideTerritory()
    {
#if IL2CPP
        float now = ShopUnscaledTime();
        if (now + .5f < _nextSiteCheck) _nextSiteCheck = now;
        if (now < _nextSiteCheck || IslandSaveData.isSavingGame || Il2CppFastRead.TimeScale() <= 0f) return false;
        _nextSiteCheck = now + .5f;
#else
        float now = Time.unscaledTime;
        if (now + .5f < _nextSiteCheck) _nextSiteCheck = now;
        if (now < _nextSiteCheck || IslandSaveData.isSavingGame || Time.timeScale <= 0f) return false;
        _nextSiteCheck = now + .5f;
#endif
#if IL2CPP || MONO
        float left = HeroShopPlacementNative.RetentionBorderSide(_kingdom, Side.Left);
        float right = HeroShopPlacementNative.RetentionBorderSide(_kingdom, Side.Right);
#else
        float left = _kingdom.GetBorderSideIntact(Side.Left), right = _kingdom.GetBorderSideIntact(Side.Right);
#endif
#if IL2CPP
        float shopX = Il2CppFastRead.GameObjectPosition(_object).x;
#else
        float shopX = _object.transform.position.x;
#endif
        if (!float.IsFinite(left) || !float.IsFinite(right) || left > right) return false;
        if (HeroShopPlacement.Inside(left, right, shopX + MusketeerShopRules.LayoutCenterX,
            MusketeerShopRules.HalfWidth)) return false;
        Clear("territory-contracted"); _retryAt = 0f; return true;
    }

    private static void MaintainRackLayout(bool remoteMenu = false)
    {
        float now = ShopUnscaledTime();
        if (now + 0.5f < _nextRackLayoutAt) _nextRackLayoutAt = now;
        if (now < _nextRackLayoutAt) return;
        _nextRackLayoutAt = now + 0.5f;
        _rackAnchorRemoteMenu = remoteMenu;
        try { _rackLayoutReady = ReadRackItems(observeFrame: !remoteMenu, remoteMenu: remoteMenu) && RackLayout.Reconcile(true, RackItems); }
        catch { _rackLayoutReady = false; } // do not destroy a paid gun or clear its identity on a layout read failure
        finally { _rackAnchorRemoteMenu = false; }
    }

    /// <summary>Bounded evidence for a blocked purchase gate (2026-09-27 "empty shelf, but no
    /// sale" report). It is assembled from state this frame already observed - the frame's
    /// retention probe and the maintenance snapshot - so it adds no Observe, no scene scan and no
    /// discovery. The explained healthy-full state (guns visibly waiting on the rack) never
    /// consumes the log budget; everything else emits at most one line per 60s, 12 per session.</summary>
    private static void DumpRackGate(in HeroShopRetention.Probe retention)
    {
        if (RackDiag.Lines >= MusketeerRackDiagPolicy.SessionBudget) return;
        try
        {
            var state = MusketeerIdentity.Current;
            var gate = new MusketeerShopRules.RackGateProbe
            {
                Clearing = _clearing,
                Retiring = _retiring,
#if IL2CPP
                Shop = Il2CppFastRead.IsLive(_object),
                Layer = Il2CppFastRead.IsLive(_layer),
                Saving = IslandSaveData.isSavingGame,
                TimescaleOk = Il2CppFastRead.TimeScale() > 0f,
#else
                Shop = _object != null,
                Layer = _layer != null,
                Saving = IslandSaveData.isSavingGame,
                TimescaleOk = Time.timeScale > 0f,
#endif
                Retention = HeroShopRetention.CanServe(in retention),
                State = state != null,
                Ready = state != null && state.Ready,
                ReadOnly = state != null && state.ReadOnly,
                Unresolved = state != null && state.Unresolved,
                Baseline = state != null && state.HasBaseline,
                Epoch = state != null && state.Epoch != null,
                Context = state != null && MusketeerIdentity.TryContext(out string key, out long world, observeFrame: true)
                    && key == state.ContextKey && world == state.World,
                LayoutReady = _rackLayoutReady,
                StockRestores = state != null ? state.StockRestores.Count : 0,
                Attempts = HighestRestoreAttempt(state),
                RackItems = RackItems.Count,
                Ghost = HasGhostItem(),
            };
            // Cheap decision first (registry-only flags): a healthy full rack is the one explained
            // block and must not burn the budget. The residual-claim probe needs a career pass, so
            // it is filled only for a line that is actually granted; a residual claim always makes
            // the rack read fail closed, which the rack-incomplete clause reports from the snapshot.
            if (!MusketeerShopRules.ShouldDumpRackGate(in gate)) return;
            if (!RackDiag.TryBegin(ShopUnscaledTime())) return;
            gate.ResidualSlots = MusketeerIdentity.ResidualStockClaims(state);
            Log(MusketeerShopRules.DescribeRackGate(in gate));
        }
        catch { }   // evidence must never disturb the shop path
    }

    private static int HighestRestoreAttempt(MusketeerIdentity.IslandState state)
    {
        int highest = 0;
        if (state == null) return 0;
        foreach (var restore in state.StockRestores)
            if (restore != null && restore.Attempts > highest) highest = restore.Attempts;
        return highest;
    }

    private static bool HasGhostItem()
    {
        foreach (var item in RackItems)
            if (item != null && item.Unclaimed && !RackLayout.IsPlaced(item)) return true;
        return false;
    }

    internal static bool TryGetRackSorting(DroppableTool gun, out int layer, out int order)
    {
        layer = order = 0;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(_renderer) || !IsRackGun(gun)) return false;
        layer = Il2CppFastRead.RendererSortingLayerID(_renderer);
        order = Il2CppFastRead.RendererSortingOrder(_renderer);
#else
        if (_renderer == null || !IsRackGun(gun)) return false;
        layer = _renderer.sortingLayerID; order = _renderer.sortingOrder;
#endif
        return true;
    }
    internal static bool IsRackGun(DroppableTool gun)
    {
#if !MUSKETEER_SHOP_CORE_ONLY && (BIE || (ANDROID && IL2CPP))
        if (IsClient) return MusketeerNetwork.IsClientRackGun(gun);
#endif
#if IL2CPP
        try { return Il2CppFastRead.IsLive(gun) && !Il2CppFastRead.DroppablePickedUp(gun) && MusketeerAccess.InWorld(gun)
                && MusketeerIdentity.StockSlot(gun) >= 0; }
#else
        try { return gun != null && !gun.pickedUp && MusketeerAccess.InWorld(gun)
                && MusketeerIdentity.StockSlot(gun) >= 0; }
#endif
        catch { return false; }
    }
    private static bool TryCreateGun(out string reason, bool remoteMenu = false)
    {
        reason = "枪具尚未就绪";
        var watch = Stopwatch.StartNew();
        double rackMs = 0, spawnMs = 0, identityMs = 0;
        bool created = false;
        try
        {
            if (!MusketeerIdentity.CanPurchaseObserved(false, remoteMenu) || _object == null || _layer == null) return false;
            // The native prefab must already be cached and still exact. This path never discovers
            // or loads assets, so a stale capture blocks here and the existing refund path returns
            // the coins; the next Tick revalidates or rediscovers outside the payment.
            if (!ReadBowContext(out var context) || !BowUsable(in context)) { reason = "原生弓具尚未就绪"; return false; }
            var prefab = _bowPrefab;
            if (RackCount(remoteMenu: remoteMenu) >= 3) { reason = "枪架已满"; return false; }
            // Spawn from the real native Bow pool, retaining origin and the valid persistent path.
            // The shop itself is transient; the paid gun is parented directly beneath GameLayer.
            if (!ReadRackItems(remoteMenu: remoteMenu)) { reason = "枪架身份尚未确认"; return false; }
            int slot = MusketeerShopRules.FirstFreeSlot(SlotNumbers);
            if (slot < 0) { reason = "枪架已满"; return false; }
            rackMs = watch.Elapsed.TotalMilliseconds;
            var position = _object.transform.position + new Vector3(MusketeerShopRules.SlotX(slot), MusketeerShopRules.SlotY(slot), MusketeerShopRules.SlotZ);
            DroppableTool gun = null;
            bool marked = false;
            try
            {
                gun = Pool.Spawn<DroppableTool>(prefab, position, Quaternion.identity, _layer, true);
                if (gun == null || gun.gameObject == null) return false;
                gun.transform.SetParent(_layer, true);
                gun.transform.position = position;
                gun.dropper = null; gun.parentShopRef = null;
                gun.selfDestruct = false;
                gun.pickUpPolicy = PickUpPolicy.Anybody;
                gun.pickedUp = false; gun.SetFake(false);
                var persistent = gun.GetComponent<Persistent>();
                if (persistent == null || !persistent.ShouldPersist() || string.IsNullOrEmpty(persistent.path))
                { reason = "原生枪具持久化尚未就绪"; return false; }
                if (gun._rigidbody != null) { gun._rigidbody.velocity = Vector2.zero; gun._rigidbody.angularVelocity = 0f; gun._rigidbody.isKinematic = true; }
                spawnMs = watch.Elapsed.TotalMilliseconds - rackMs;
                marked = MusketeerIdentity.TryRegisterPaidGun(gun, slot);
                identityMs = watch.Elapsed.TotalMilliseconds - rackMs - spawnMs;
                if (!marked) { reason = "职业记录暂不可写"; return false; }
                _nextRackLayoutAt = 0f; // anchor the paid gun on the next maintenance tick: no 0.5s transient full-rack lock
                reason = "";
                created = true;
                return true;
            }
            finally
            {
                if (!marked && gun != null && gun.gameObject != null)
                {
                    MusketeerIdentity.ForgetUnpaidGun(gun);
                    gun.SetFake(true); gun.pickedUp = true;
                    gun.gameObject.SetActive(false); // even a failed pool return cannot leave a refunded usable weapon
                    Pool.Despawn(gun.gameObject, true);
                }
            }
        }
        finally
        {
            watch.Stop();
            LogPurchaseTimings(watch, rackMs, spawnMs, identityMs, created, reason);
        }
    }

    /// <summary>Bounded purchase-stage samples (Stopwatch around the real stages only; never per
    /// frame). The first <see cref="PurchaseTimingLogBudget"/> purchases are always sampled, later
    /// ones only when slow, so a hitch report still has numbers without log chatter.</summary>
    private static void LogPurchaseTimings(Stopwatch watch, double rackMs, double spawnMs, double identityMs, bool created, string reason)
    {
        try
        {
            double totalMs = watch.Elapsed.TotalMilliseconds;
            if (totalMs < SlowPurchaseMs && _purchaseTimingLogs >= PurchaseTimingLogBudget) return;
            _purchaseTimingLogs++;
            Log("purchase stage-ms total=" + totalMs.ToString("F1")
                + " rack=" + rackMs.ToString("F1")
                + " spawn=" + spawnMs.ToString("F1")
                + " identity=" + identityMs.ToString("F1")
                + (created ? " result=created" : " result=fail:" + reason));
        }
        catch { }
    }

    private static bool LoadArt()
    {
        return ShopV2Art.TryGet(ShopV2Kind.Musket, 0, out _sprite);
    }

    private static void Log(string message)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogInfo("[MusketeerShop] " + message); } catch { }
    }
}

#if MONO
internal sealed class MusketeerShopOwner : MonoBehaviour, IPayableComponentOwner
#else
internal sealed class MusketeerShopOwner : MonoBehaviour
#endif
{
    private Il2CppSystem.Action<Player> _onPay;
#if IL2CPP
    public MusketeerShopOwner(IntPtr pointer) : base(pointer) { }
#endif
    [HideFromIl2Cpp] internal void Initialize() { _onPay = (Il2CppSystem.Action<Player>)MusketeerShop.OnPay; }
    public Il2CppSystem.Action<Player> OnPay => _onPay;
    public bool CanPay(Player player) => MusketeerShop.CanPlayerPurchase(player);
    // The installed ClassInjector matches interface methods by name/arity. Its ref-enum
    // invoker emits invalid `ldobj LockReason&`, although registration succeeds. Native
    // IsLocked has ABI (this, Player*, LockReason*): receive that output pointer directly,
    // so both the invoker and direct trampoline pass it unchanged. Do not read an out value
    // and never use a pointer-sized store for this 32-bit enum. The native interface wrapper
    // above remains unchanged and verifies the complete roundtrip before any payment.
#if MONO
    public bool IsLocked(Player player, out LockIndicator.LockReason reason)
    {
        reason = LockIndicator.LockReason.NotLocked;
        return false;
    }
#else
    public bool IsLocked(Player player, IntPtr reason)
    {
        return HeroShopOwnerInterop.WriteUnlocked(reason, (int)LockIndicator.LockReason.NotLocked);
    }
#endif
    public void OnDisable() { MusketeerShop.Clear("owner-disabled"); }
}
#endif
