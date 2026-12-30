using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;
#if ANDROID
using Il2CppCoatsink.Common;
using PayAction = Il2CppSystem.Action<Il2Cpp.Player>;
#elif IL2CPP
using Coatsink.Common;
using PayAction = Il2CppSystem.Action<Player>;
#else
using Coatsink.Common;
using PayAction = System.Action<Player>;
#endif
#if IL2CPP
using Il2CppInterop.Runtime.Injection;
#endif
using Policy = KingdomEnhancedMod.TradingPostCaravanPolicy;
using Codec = KingdomEnhancedMod.TradingPostCaravanSyncCodec;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class PatchWorld_TradingPostCaravan
{
    private sealed class Sign
    {
        internal Codec.PurchaseKind Kind;
        internal int Key;
        internal ForeignMercenaryKind Mercenary;
        internal float X;
        internal GameObject Root;
        internal TradingPostPurchaseOwner Owner;
        internal PayableComponent Payable;
        internal PayAction Started, Callback;
        internal int Price => Codec.Price(Kind, Mercenary);
        internal Codec.Purchase Purchase(uint id) => new(_land, id, Kind, Key, Mercenary, Price);
    }
    private sealed class Market
    {
        internal PayableTeleporter Portal;
        internal SpriteRenderer Stall, Banner;
        internal Sign Sign;
        internal bool Badge;
    }
    private static readonly List<PayableTeleporter> Portals = new();
    private static readonly List<CitizenSettlementApi.SettlementSnapshot> Settlements = new();
    private static readonly Dictionary<int, Market> Markets = new();
    private static readonly Dictionary<IntPtr, Sign> Owners = new(), Payables = new();
    private static readonly Dictionary<uint, Codec.Result> Receipts = new();
    private static readonly Queue<(byte Kind, Codec.Purchase Purchase)> Requests = new();
    private static readonly Queue<Codec.PayoutGrant> Payouts = new();
    private static readonly Queue<Codec.PayoutReceipt> PayoutAcks = new();
    private static readonly TradingPostCaravanHostPayout HostPayout = new();
    private static readonly TradingPostCaravanClientPayout ClientPayout = new();
    private static readonly List<CaravanPortal> OriginalPortals = new();
    private static readonly List<MerchantSpawner> Spawners = new();
    private static readonly HashSet<IntPtr> ForestRemovals = new();
    private static TradingPostCaravanSaveDocument.Island _island;
    private static TradingPostCaravanVisuals _visuals;
    private static Transform _layer, _unloadingLayer;
    private static SpriteRenderer _post, _chest;
    private static Sign _postSign, _armSign;
    private static Player _armPlayer, _pendingPlayer;
    private static Wallet _pendingWallet;
    private static Codec.Purchase? _arm, _pending, _remoteArm;
    private static Codec.Result? _receivedArm, _receivedReceipt;
    private static Codec.Position? _receivedPose;
    private static Codec.Teleport? _receivedWarp;
    private static (uint Revision, TradingPostCaravanSaveDocument.Island Island)? _receivedSnapshot;
    private static int _initialCoins, _generation, _land = -1, _routeIndex, _validStops, _marketStops,
        _direction = 1, _joinedCivilians, _lastCoinStopIndex = -1, _p2ExpectedCoins;
    private static uint _id, _revision, _remoteRevision, _poseRevision, _warpRevision, _payoutId;
    private static bool _armApproved, _registered, _seeded, _dirty, _warned, _allowFallback, _warpedIntoStop;
    private static float _armDeadline, _remoteDeadline, _retry, _nextSurvey, _nextSnapshot, _nextPose, _nextChest,
        _x, _remoteX, _stopRemaining, _nextDanger, _pendingSaveAt, _p2ExpectedCoinsUntil;
    private static float? _preferredPost;
    private static List<CaravanStop> _route;
    private static CaravanState _state, _lastSentState;
    private static int _enemyMask;

    private static bool Enabled => ModConfig.Enabled?.Value == true && ModConfig.TradingPostCaravanEnabled?.Value == true;
    private static bool Host => TradingPostCaravanPersistence.Host;
#if IL2CPP
    private static bool Online => Il2CppFastRead.IsOnline();
    private static Managers ManagersNow => Il2CppFastRead.ManagersInst();
    private static float Now => Il2CppFastRead.UnscaledTimeNow();
    private static float GameTime => Il2CppFastRead.TimeNow();
    private static float Delta => Il2CppFastRead.DeltaTime();
    private static float Scale => Il2CppFastRead.TimeScale();
    private static bool Saving => Il2CppFastRead.IsSavingGame();
    private static Game.State GameState(Game game) => Il2CppFastRead.GameState(game);
    private static int Land(Game game) => Il2CppFastRead.CurrentLand(game);
    private static bool ClientCaughtUp => Il2CppFastRead.HasClientCaughtUp();
    private static bool ClientPresent => Il2CppFastRead.IsClientPresent();
    private static float X(Component c) => Il2CppFastRead.ComponentPosition(c).x;
#else
    private static bool Online => NetworkBigBoss.IsOnline;
    private static Managers ManagersNow => Managers.Inst;
    private static float Now => Time.unscaledTime;
    private static float GameTime => Time.time;
    private static float Delta => Time.deltaTime;
    private static float Scale => Time.timeScale;
    private static bool Saving => IslandSaveData.isSavingGame;
    private static Game.State GameState(Game game) => game.state;
    private static int Land(Game game) => game.currentLand;
    private static bool ClientCaughtUp => NetworkBigBoss.HasClientCaughtUp;
    private static bool ClientPresent => NetworkBigBoss.IsClientPresent;
    private static float X(Component c) => c.transform.position.x;
#endif
    private static Kingdom KingdomNow => ManagersNow?.kingdom;
    private static bool Active
    {
        get
        {
            var game = ManagersNow?.game;
            if (!Enabled || game == null || Saving) return false;
            var state = GameState(game);
            return state is Game.State.Playing or Game.State.NetworkClientPlaying ? Scale > 0f
                : state == Game.State.Menu && Online && (Host ? ClientPresent : ClientCaughtUp);
        }
    }
    private static bool Daytime(Kingdom kingdom) => kingdom != null &&
#if IL2CPP
        Il2CppFastRead.KingdomIsDaytime(kingdom);
#else
        kingdom.isDaytime;
#endif
    private static bool Safe => KingdomNow is { } kingdom && Daytime(kingdom) && kingdom.isSafe;
    private static float PostX => (_island?.Post.PostKey ?? 0) / 100f;

    internal static void Tick()
    {
        try { TickCore(); }
        catch (Exception error) { Warn(error); }
    }

    private static void TickCore()
    {
#if BIE6 && !ANDROID
        if (UndergroundLandRuntime.IsCurrentLandUnderground()) return;
#endif
        if (!Enabled)
        {
            ApplyRemoteMessages();
            if (_island != null || _visuals != null) ClearContent();
            if (_registered && _land >= 0) TickNetwork(Now, Host);
            return;
        }
        var managers = ManagersNow;
        var layer = managers?.world?.gameLayer;
        if (layer == null || layer == _unloadingLayer || !Active) return;
        _unloadingLayer = null;
        int land = Land(managers.game);
        if (_layer != layer || _land != land)
        {
            ClearAll();
            _layer = layer; _land = land;
        }
        if (!_registered)
        {
            CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelTradingPostCaravan, Receive,
                (player, generation) => { if (player == 1 && generation == _generation) OnBindingLost(); }, ResetNetwork);
            _registered = true;
        }
        if (!_seeded)
        {
            _seeded = true;
            foreach (var spawner in layer.GetComponentsInChildren<MerchantSpawner>(true))
                if (spawner != null && !Spawners.Contains(spawner)) Spawners.Add(spawner);
            _allowFallback = Spawners.Count == 0;
            _enemyMask = 1 << LayerMask.NameToLayer("Enemies");
        }
        bool host = Host;
        if (!host) ApplyRemoteMessages();
        if (host && _island == null) _island = TradingPostCaravanPersistence.Load(land);
        float now = Now;
        if (_island != null && now >= _nextSurvey)
        {
            _nextSurvey = now + 0.5f;
            Survey(managers, host);
        }
        TickNetwork(now, host);
        if (_island == null || _visuals == null) return;
        if (host)
        {
            Advance(Delta, now);
            Withdraw(now);
            if (_pendingSaveAt > 0f && now >= _pendingSaveAt)
            {
                _pendingSaveAt = 0f;
                TradingPostCaravanPersistence.FlushSave();
            }
        }
        else if (_state != CaravanState.Idle) _x = Mathf.MoveTowards(_x, _remoteX, 6f * Delta);
        _visuals.AnimatePost(_post, _chest, _island.Post, GameTime);
        foreach (var market in Markets.Values)
            if (market.Stall != null) _visuals.AnimateStall(market.Stall, GameTime);
        _visuals.DrawCaravan(_state, _x, _direction);
        _visuals.Tick(Delta);
    }

    private static void Survey(Managers managers, bool host)
    {
        var kingdom = managers.kingdom;
        TeleporterNetworkApi.GetSortedActiveTeleporters(Portals);
        CitizenSettlementApi.TryGetSettlements(Settlements);
        Spawners.RemoveAll(s => s == null);
        bool nativeMerchant = Spawners.Any(s => s != null);
        if (host)
        {
            var next = _island.Copy();
            OriginalPortals.Clear();
            foreach (var p in Portals)
                if (p != null && !p.createdByTeleportation) OriginalPortals.Add(new(X(p), true));
            var rifts = managers.world.teleporterRifts;
            if (rifts != null)
                for (int i = 0; i < rifts.Count; i++)
                {
                    var rift = rifts[i];
                    if (rift != null && rift.isActiveAndEnabled && !rift.createdByTeleportation)
                        OriginalPortals.Add(new(X(rift), true));
                }
            if (kingdom.AllPortals != null)
                foreach (var portal in kingdom.AllPortals)
                    if (portal != null && portal.teleporterRiftPrefab != null
                        && (portal.type == Portal.Type.Regular || portal.type == Portal.Type.Dock))
                        OriginalPortals.Add(new(X(portal) + portal._teleporterRiftOffset.x, true));
            Policy.AssignMarkets(next.Markets, OriginalPortals);
            if (!nativeMerchant && _allowFallback && !next.Post.PostKey.HasValue)
            {
                var exclusions = new List<Policy.Exclusion>();
                var fallbackOnly = new List<Policy.Exclusion>();
                foreach (var portal in kingdom.AllPortals) if (portal != null) exclusions.Add(new(X(portal), portal.type == Portal.Type.Cliff || portal.type == Portal.Type.Dock ? 7 : 6.5f));
                foreach (var portal in Portals) exclusions.Add(new(X(portal), 6.5f));
                foreach (var settlement in Settlements) exclusions.Add(new(settlement.WorldX, 5f));
                foreach (var forest in managers.world.forests)
                    if (forest != null)
                    {
                        var region = forest.GetRegion();
                        fallbackOnly.Add(new((region.xMin + region.xMax) * 0.5f, region.width * 0.5f + 3.5f));
                    }
                foreach (var payable in managers.payables.AllPayables)
                    if (payable != null && payable.isActiveAndEnabled && !Payables.ContainsKey(payable.Pointer))
                        fallbackOnly.Add(new(X(payable) + payable.payablePlacementExclusionOffset.x, Math.Max(4.5f, payable.payablePlacementExclusionDistance + 3.5f)));
                if (kingdom.boatSailPosition != null) exclusions.Add(new(X(kingdom.boatSailPosition), 7f));
                if (kingdom.wreckPlaceholder != null) exclusions.Add(new(X(kingdom.wreckPlaceholder), 7f));
                if (kingdom.wharf != null) exclusions.Add(new(X(kingdom.wharf), 7f));
                if (WorldBoundsCompat.TryGetStrictBounds(out float strictLeft, out float strictRight))
                {
                    float? selected = Policy.SelectFallbackPostX(kingdom.campfirePosition, strictLeft, strictRight, exclusions, _preferredPost, fallbackOnly);
                    if (selected is float x) next.Post = new(Policy.Key(x), false, 0);
                }
            }
            if (next.Post != _island.Post || next.Markets.Count != _island.Markets.Count) Store(next);
            if (_island.Post.Built && _state == CaravanState.Idle && _route == null
                && _island.Caravan is { State: not CaravanState.Idle } saved)
                RestoreCaravan(saved, kingdom);
        }
        if (_visuals == null)
        {
            var reference = FindBuildingReferenceRenderer(_layer, kingdom);
            if (reference == null) return;
            _visuals = new(_layer, reference, _island.Post.PostKey.HasValue ? PostX : kingdom.campfirePosition);
        }
        if (_island.Post.PostKey.HasValue && !nativeMerchant)
        {
            _post ??= _visuals.CreatePost(PostX);
            if (_chest == null) _chest = _visuals.CreateChest(_post.transform.position, _island.Post.Built);
            var kind = _island.Post.Built ? Codec.PurchaseKind.Dispatch : Codec.PurchaseKind.Rebuild;
            EnsureSign(ref _postSign, kind, _island.Post.PostKey.Value, default, PostX + Policy.DispatchOffsetX);
        }
        else
        {
            if (nativeMerchant && host) { _state = CaravanState.Idle; _route = null; }
            RemoveSign(ref _postSign);
            if (_post != null) { _visuals.Remove(_post); _post = null; }
            if (_chest != null) { _visuals.Remove(_chest); _chest = null; }
        }
        var activeKeys = new HashSet<int>();
        foreach (var portal in Portals)
        {
            if (portal.createdByTeleportation) continue;
            float x = X(portal);
            int key = Policy.Key(x);
            int index = _island.Markets.FindIndex(m => Math.Abs((long)m.Key - key) <= 25);
            if (index < 0) continue;
            var record = _island.Markets[index];
            activeKeys.Add(record.Key);
            if (!Markets.TryGetValue(record.Key, out var market))
                Markets.Add(record.Key, market = new Market { Portal = portal });
            else if (market.Portal != portal)
            {
                RemoveMarket(market);
                market.Portal = portal;
            }
            float worldRight = WorldBoundsCompat.TryGetPlayableBounds(out _, out float playableRight) ? playableRight : (x + 100f);
            int side = Policy.MarketSideSign(x, worldRight);
            float stallX = x + side * Policy.StallOffsetX;
            float marketSignX = Policy.MarketSignX(x, side);
            if (record.Built)
            {
                market.Stall ??= _visuals.CreateStall(stallX);
                market.Banner ??= _visuals.CreateBanner(x + side * Policy.BannerOffsetX, record.Kind);
                var spec = ForeignMercenaryCatalog.Get(record.Kind);
                TeleporterNetworkApi.SetMarketBadge(portal, true, new Color32(spec.AccentR, spec.AccentG, spec.AccentB, 255));
                market.Badge = true;
                if (Policy.ShouldShowRecruitSign(record.Built, ForeignMercenaryBridge.IsAvailable,
                    ForeignMercenaryBridge.GetActiveCount(record.Kind), spec.MaxCap))
                    EnsureSign(ref market.Sign, Codec.PurchaseKind.Recruit, record.Key, record.Kind, marketSignX);
                else RemoveSign(ref market.Sign);
            }
            else EnsureSign(ref market.Sign, Codec.PurchaseKind.Market, record.Key, record.Kind, marketSignX);
        }
        foreach (int key in Markets.Keys.ToArray())
            if (!activeKeys.Contains(key)) { RemoveMarket(Markets[key]); Markets.Remove(key); }
    }

    private static SpriteRenderer FindBuildingReferenceRenderer(Transform layer, Kingdom kingdom)
    {
        bool Valid(SpriteRenderer r)
        {
            if (r == null || !r.enabled || r.sprite == null || !(r.color.a > 0f)
                || r.sharedMaterial == null || !r.sharedMaterial.name.StartsWith("Pow-Diffuse", StringComparison.Ordinal)
                || r.sortingLayerID != 0 || r.sortingOrder != 0 || !float.IsFinite(r.transform.position.z)
                || r.GetComponentInParent<CurrencyIndicator>() != null || r.GetComponentInParent<LockIndicator>() != null)
                return false;
            for (var parent = r.transform; parent != null; parent = parent.parent)
                if (parent.name.StartsWith("KEM_", StringComparison.Ordinal)) return false;
            return true;
        }

        var shop = ZhugeVisuals.FindShopReferenceRenderer(layer);
        if (Valid(shop)) return shop;

        SpriteRenderer best = null;
        float bestZ = float.NegativeInfinity, bestArea = 0f;
        void Consider(Component building)
        {
            if (building == null) return;
            foreach (var r in building.GetComponentsInChildren<SpriteRenderer>(false))
            {
                if (!Valid(r)) continue;
                float z = r.transform.position.z;
                var size = r.bounds.size;
                float area = size.x * size.y;
                if (best == null || z > bestZ || (z == bestZ && area > bestArea))
                {
                    best = r;
                    bestZ = z;
                    bestArea = area;
                }
            }
        }

        Consider(kingdom.castle);
        if (best != null) return best;
        foreach (var portal in Portals) Consider(portal);
        if (best != null) return best;

        var fallback = ZhugeVisuals.FindReferenceRenderer(layer);
        return Valid(fallback) ? fallback : null;
    }

    private static bool Store(TradingPostCaravanSaveDocument.Island next, bool triggerSave = true)
    {
        if (!TradingPostCaravanPersistence.Store(_land, next, triggerSave)) return false;
        _island = next;
        _dirty = true;
        return true;
    }

    private static void EnsureSign(ref Sign sign, Codec.PurchaseKind kind, int key, ForeignMercenaryKind mercenary, float x)
    {
        if (sign != null && sign.Kind == kind && sign.Key == key && Math.Abs(sign.X - x) <= 0.05f) return;
        RemoveSign(ref sign);
#if IL2CPP
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(TradingPostPurchaseOwner)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(TradingPostPurchaseOwner), new RegisterTypeOptions { Interfaces = new[] { typeof(IPayableComponentOwner) } });
#endif
        var created = new Sign { Kind = kind, Key = key, Mercenary = mercenary, X = x, Root = _visuals.CreateSign(kind, x) };
        created.Root.SetActive(false);
        created.Owner = created.Root.AddComponent<TradingPostPurchaseOwner>();
        created.Callback = (PayAction)((Player player) => Complete(created, player));
        created.Started = (PayAction)((Player player) => Arm(created, player));
        Owners.Add(created.Owner.Pointer, created);
        var payable = created.Payable = created.Root.AddComponent<PayableComponent>();
#if MONO
        payable.OnTransactionStartedCallback += created.Started;
        payable.Init(created.Owner);
#else
        payable.add_OnTransactionStartedCallback(created.Started);
        payable.Init(created.Owner.Cast<IPayableComponentOwner>());
#endif
        payable.Price = created.Price; payable.Currency = CurrencyType.Coins; payable.priceIncrease = 0;
        payable.indicatorSpacing = 0.4f; payable.indicatorOffset = Vector2.zero;
        payable.playerPayPointOffset = Vector2.zero; payable.playerPayDistance = 0.85f;
        payable.payablePlacementExclusionDistance = 0; payable.needsNewNetId = false;
        payable.repositionInSplitScreen = false; payable.glowOnSelect = false;
        Payables.Add(payable.Pointer, created);
        sign = created;
        created.Root.SetActive(true);
    }

    internal static PayAction Callback(IntPtr pointer) => Owners.TryGetValue(pointer, out var sign) ? sign.Callback : null;
    internal static bool CanPay(IntPtr pointer, Player player) => Owners.TryGetValue(pointer, out var sign)
        && player != null && player.hasLocalAuthority && (Host || player.playerId == 1 && _pending == null && _remoteRevision != 0)
        && Eligible(sign, player);

    private static bool Eligible(Sign sign, Player player, float rangeMargin = 0f)
    {
        if (!Active || _island == null || sign == null || player == null || !player.hasCrown
            || player.IsPetrified || player.isGliding || player.actionState == Player.ActionState.Transformed
            || player.steed?.ShouldBlockPlayerPayment() == true || Math.Abs(X(player) - sign.X) > 1.15f + rangeMargin) return false;
        if (sign.Kind == Codec.PurchaseKind.Rebuild) return _island.Post.PostKey == sign.Key && !_island.Post.Built;
        if (sign.Kind == Codec.PurchaseKind.Dispatch) return _island.Post.PostKey == sign.Key && _island.Post.Built && _state == CaravanState.Idle && Safe;
        if (!Markets.TryGetValue(sign.Key, out var market) || market.Portal == null || market.Portal.createdByTeleportation) return false;
        int index = _island.Markets.FindIndex(m => m.Key == sign.Key && m.Kind == sign.Mercenary);
        if (index < 0) return false;
        return sign.Kind == Codec.PurchaseKind.Market ? !_island.Markets[index].Built
            : _island.Markets[index].Built && ForeignMercenaryBridge.CanRecruit(sign.Mercenary, player);
    }

    private static bool Commit(Sign sign, Player payer)
    {
        bool accepted;
        try { accepted = ApplyPurchase(sign, payer); }
        catch (Exception error) { Warn(error); return false; }
        if (accepted)
        {
            try { ManagersNow?.stats?.Increment(Stat.CoinsSpent, sign.Price); }
            catch (Exception error) { Warn(error); }
        }
        return accepted;
    }

    private static bool ApplyPurchase(Sign sign, Player payer)
    {
        if (!Host || !Eligible(sign, payer)) return false;
        var next = _island.Copy();
        switch (sign.Kind)
        {
            case Codec.PurchaseKind.Rebuild:
                next.Post = next.Post with { Built = true };
                return Store(next);
            case Codec.PurchaseKind.Dispatch:
                Dispatch();
                return true;
            case Codec.PurchaseKind.Market:
                int index = next.Markets.FindIndex(m => m.Key == sign.Key);
                next.Markets[index] = next.Markets[index] with { Built = true };
                return Store(next);
            case Codec.PurchaseKind.Recruit:
                if (!ForeignMercenaryBridge.TryRecruit(sign.Mercenary, sign.X, sign.Root.transform.position.y, payer)) return false;
                _nextSurvey = 0f;
                return true;
            default: return false;
        }
    }

    private static void Arm(Sign sign, Player player)
    {
        if (Host || !CanPay(sign.Owner.Pointer, player)) return;
        if (++_id == 0) ++_id;
        _arm = sign.Purchase(_id); _armSign = sign; _armPlayer = player;
        _armApproved = false; _armDeadline = Now + 4f;
        if (!Send(Codec.Arm, Codec.EncodePurchase(_arm.Value))) CancelArm();
    }
    private static void CancelArm()
    {
        var payer = _armPlayer;
        _arm = null; _armPlayer = null; _armSign = null; _armApproved = false;
        payer?.CancelTransaction();
    }

    private static void Complete(Sign sign, Player player)
    {
        if (player == null) return;
        bool accepted = false;
        try
        {
            if (player.hasLocalAuthority && player._completingPayable == sign.Payable
                && player._floatingCurrency?.Count == sign.Price && Eligible(sign, player))
            {
                if (Host) accepted = Commit(sign, player);
                else if (_armApproved && _armSign == sign && _armPlayer == player && _arm is { } arm
                    && Now < _armDeadline && _pending == null && Send(Codec.Request, Codec.EncodePurchase(arm)))
                {
                    _pending = arm; _pendingPlayer = player; _pendingWallet = player.wallet;
                    _retry = Now + 0.5f; accepted = true;
                }
            }
        }
        catch (Exception error) { Warn(error); }
        if (!accepted) Refund(player);
        else if (sign.Payable != null && sign.Payable.interactingPlayer == player) sign.Payable.interactingPlayer = null;
        _arm = null; _armSign = null; _armPlayer = null; _armApproved = false;
    }

    private static void Refund(Player player)
    {
        if (player?._floatingCurrency?.Count > 0) { player.CancelTransaction(); player.DropFloatingCurrency(); }
    }

    private static void RemoveSign(ref Sign sign)
    {
        if (sign == null) return;
        if (_armSign == sign) CancelArm();
        if (sign.Payable != null)
        {
            sign.Payable.forceBlockPayment = true;
            var kingdom = KingdomNow;
            foreach (var player in new[] { kingdom?.playerOne, kingdom?.playerTwo })
            {
                if (player == null || !player.hasLocalAuthority) continue;
                if (player._completingPayable == sign.Payable || player.selectedPayable == sign.Payable)
                {
                    Refund(player);
                    if (player._completingPayable == sign.Payable) player._completingPayable = null;
                    if (player.selectedPayable == sign.Payable) player.DeselectPayable();
                }
            }
#if MONO
            sign.Payable.OnTransactionStartedCallback -= sign.Started;
#else
            sign.Payable.remove_OnTransactionStartedCallback(sign.Started);
#endif
            Payables.Remove(sign.Payable.Pointer);
        }
        if (sign.Owner != null) Owners.Remove(sign.Owner.Pointer);
        if (sign.Root != null) { sign.Root.SetActive(false); Object.Destroy(sign.Root); }
        sign = null;
    }

    private static void RemoveMarket(Market market)
    {
        if (market.Badge && market.Portal != null) TeleporterNetworkApi.SetMarketBadge(market.Portal, false, Color.clear);
        RemoveSign(ref market.Sign);
        if (market.Stall != null) { _visuals?.Remove(market.Stall); market.Stall = null; }
        if (market.Banner != null) { _visuals?.Remove(market.Banner); market.Banner = null; }
        market.Badge = false;
    }

    private static List<CaravanStop> BuildCurrentRoute(Kingdom k)
    {
        var enemies = new List<float>();
        if (k.AllPortals != null)
            foreach (var portal in k.AllPortals)
                if (portal != null && portal.state is Portal.State.Open or Portal.State.Closed) enemies.Add(X(portal));
        float? dock = k.wharf != null ? X(k.wharf)
            : k.boatSailPosition != null ? X(k.boatSailPosition)
            : k.wreckPlaceholder != null ? X(k.wreckPlaceholder) : null;
        return Policy.BuildRoute(PostX, k.campfirePosition, Settlements.Select(s => s.WorldX),
            dock, enemies, Portals.Select(p => new CaravanPortal(X(p), !p.createdByTeleportation)));
    }

    private static void Dispatch()
    {
        var k = KingdomNow;
        CitizenSettlementApi.TryGetSettlements(Settlements);
        TeleporterNetworkApi.GetSortedActiveTeleporters(Portals);
        _route = BuildCurrentRoute(k);
        _routeIndex = _validStops = _marketStops = _joinedCivilians = 0;
        _lastCoinStopIndex = -1;
        _warpedIntoStop = false;
        _nextDanger = 0;
        _x = PostX; _direction = 1; _state = CaravanState.Walking;
        var next = _island.Copy();
        next.Caravan = CurrentCaravanRecord();
        Store(next);
    }

    private static void RestoreCaravan(CaravanRecord saved, Kingdom k)
    {
        var savedRoute = new List<CaravanStop>();
        _route = Policy.TryDecodeRoute(saved.RouteSpec, savedRoute) ? savedRoute : BuildCurrentRoute(k);
        _x = saved.XKey / 100f;
        _direction = saved.Direction;
        _validStops = saved.ValidStops;
        _marketStops = Math.Min(saved.MarketStops, ForeignMercenaryCatalog.Count);
        _routeIndex = saved.RouteIndex;
        _lastCoinStopIndex = -1;
        _nextDanger = 0;
        _stopRemaining = saved.State == CaravanState.Trading ? Policy.StopSeconds : 0f;
        if (_routeIndex >= _route.Count)
        {
            Finish(saved.State == CaravanState.Retreating);
            return;
        }
        var current = _route[_routeIndex];
        _warpedIntoStop = current.Warp && Math.Abs(_x - current.X) < 0.25f;
        _state = saved.State;
        _dirty = true;
    }

    private static CaravanRecord CurrentCaravanRecord()
        => new(_state, Policy.Key(_x), _direction is -1 or 1 ? _direction : 1,
            Math.Clamp(_routeIndex, 0, 128), Math.Clamp(_validStops, 0, 128),
            Math.Clamp(_marketStops, 0, ForeignMercenaryCatalog.Count), Policy.EncodeRoute(_route));

    private static void SyncCaravanProgress()
    {
        if (!Host || _island == null || !_island.Post.Built || _state == CaravanState.Idle) return;
        var caravan = CurrentCaravanRecord();
        if (_island.Caravan == caravan) return;
        var next = _island.Copy();
        next.Caravan = caravan;
        Store(next, triggerSave: false);
    }

    internal static void FlushCaravanBeforeSave()
    {
        if (!Enabled || !Host || _island == null || _land < 0 || !_island.Post.Built) return;
        var caravan = _state == CaravanState.Idle ? (CaravanRecord?)null : CurrentCaravanRecord();
        if (_island.Caravan == caravan) return;
        var next = _island.Copy();
        next.Caravan = caravan;
        Store(next, triggerSave: false);
    }

    private static float TradeX(CaravanStop stop)
    {
        if (stop.Kind != CaravanStopKind.PortalMarket) return stop.X;
        float right = WorldBoundsCompat.TryGetPlayableBounds(out _, out float playableRight) ? playableRight : (stop.X + 100f);
        return stop.X + Policy.MarketSideSign(stop.X, right) * 2.4f;
    }

    private static void Advance(float delta, float now)
    {
        if (_state == CaravanState.Idle) return;
        if (!Daytime(KingdomNow) && _state != CaravanState.Retreating)
        {
            _state = CaravanState.Retreating;
            SyncCaravanProgress();
        }
        if (_state != CaravanState.Retreating && now >= _nextDanger)
        {
            _nextDanger = now + 0.2f;
            if (!Safe || Scanner.ScanAny(new Vector3(_direction, 1, 1), new Vector3(_x, _visuals.Ground, 0),
                5f, _enemyMask, 5f, 4f) != null)
            {
                _state = CaravanState.Retreating;
                SyncCaravanProgress();
            }
        }
        if (_state == CaravanState.Retreating)
        {
            if (Move(PostX, 5f, delta)) Finish(true);
            return;
        }
        if (_route == null || _routeIndex >= _route.Count) { _state = CaravanState.Retreating; SyncCaravanProgress(); return; }
        var stop = _route[_routeIndex];
        float targetX = TradeX(stop);
        if (_state == CaravanState.Trading)
        {
            _stopRemaining -= delta;
            if (_stopRemaining > 0) return;
            if (StopAvailable(stop))
            {
                _validStops++;
                bool builtMarket = stop.Kind == CaravanStopKind.PortalMarket && _island.Markets.Any(m => m.Built && Math.Abs(m.Key / 100f - stop.X) <= 0.25f);
                if (builtMarket) _marketStops++;
                if (_lastCoinStopIndex != _routeIndex)
                {
                    _lastCoinStopIndex = _routeIndex;
                    int coins = Policy.ComputeStallStopCoins(stop.Kind, _joinedCivilians, builtMarket);
                    if (coins > 0) _visuals.DropStallCoins(_x, coins);
                }
            }
            _joinedCivilians = 0;
            _warpedIntoStop = false;
            _routeIndex++; _state = CaravanState.Walking;
            SyncCaravanProgress();
            return;
        }
        if ((stop.Warp || stop.Kind == CaravanStopKind.PortalMarket) && !Portals.Any(p => p != null
            && p.isActiveAndEnabled && Math.Abs(X(p) - stop.X) < 0.25f && (stop.Kind != CaravanStopKind.PortalMarket || !p.createdByTeleportation)))
        {
            _state = CaravanState.Retreating;
            SyncCaravanProgress();
            return;
        }
        if (stop.Warp && !_warpedIntoStop)
        {
            _visuals.Teleport(_x, stop.X);
            Send(Codec.Warp, Codec.EncodeWarp(new(_land, NextRevision(), _x, stop.X)));
            _x = stop.X;
            _warpedIntoStop = true;
            if (Math.Abs(targetX - _x) > 0.05f) return;
        }
        else if (!Move(targetX, 2.8f, delta)) return;
        _warpedIntoStop = false;
        if (stop.Kind == CaravanStopKind.Home) Finish(false);
        else if (stop.Kind == CaravanStopKind.Transit || !StopAvailable(stop))
        {
            _routeIndex++;
            SyncCaravanProgress();
        }
        else
        {
            _state = CaravanState.Trading; _stopRemaining = Policy.StopSeconds;
            _joinedCivilians = stop.Kind != CaravanStopKind.Campfire ? GuideIdle(_x) : 0;
            SyncCaravanProgress();
        }
    }

    private static bool StopAvailable(CaravanStop stop)
    {
        if (stop.Kind == CaravanStopKind.Settlement)
            return Settlements.Any(s => Math.Abs(s.WorldX - stop.X) < 0.25f);
        if (stop.Kind == CaravanStopKind.PortalMarket)
            return Portals.Any(p => p != null && p.isActiveAndEnabled && !p.createdByTeleportation && Math.Abs(X(p) - stop.X) < 0.25f);
        return true;
    }

    private static bool Move(float target, float speed, float delta)
    {
        if (Math.Abs(target - _x) > 0.001f) _direction = target > _x ? 1 : -1;
        _x = Mathf.MoveTowards(_x, target, speed * delta);
        return Math.Abs(_x - target) < 0.001f;
    }

    private static bool Idle(IHaglet behaviour)
    {
#if MONO
        var haglet = behaviour as Haglet;
        return haglet != null && haglet.started && Il2CppFastRead.HagletLatestGoto(haglet) == 1;
#else
        var haglet = behaviour?.TryCast<Haglet>();
        return haglet != null && Il2CppFastRead.HagletStarted(haglet) && Il2CppFastRead.HagletLatestGoto(haglet) == 1;
#endif
    }

    private static int GuideIdle(float x)
    {
        if (!Safe) return 0;
        int count = 0;
        bool Guide(Mover mover)
        {
            if (mover == null || mover.movingToGoal || Math.Abs(X(mover) - x) > 5f) return false;
            mover.SetGoal(x + (count == 0 ? -1.5f : 1.5f), 0.5f);
            return ++count >= 2;
        }
        var k = KingdomNow;
        foreach (var worker in k._workers)
            if (worker != null && worker.isActiveAndEnabled && worker._currentWork == null && worker._queuedWork == null
                && worker._targetTool == null && Idle(worker.behaviour) && Guide(worker._mover)) return count;
        foreach (var farmer in k._farmers)
            if (farmer != null && farmer.isActiveAndEnabled && farmer._farmland == null && farmer._currentJob == null
                && farmer._targetTool == null && Idle(farmer.behaviour) && Guide(farmer._mover)) return count;
        foreach (var peasant in _layer.GetComponentsInChildren<Peasant>(false))
            if (peasant != null && peasant.isActiveAndEnabled && peasant._target == null && Idle(peasant.behaviour) && Guide(peasant._mover)) return count;
        return count;
    }

    private static void Finish(bool retreat)
    {
        int profit = retreat ? Policy.RetreatProfit(_validStops, _marketStops) : Policy.Profit(_validStops, _marketStops);
        var next = _island.Copy();
        next.Post = next.Post with { ChestCoins = Policy.Deposit(next.Post.ChestCoins, profit) };
        next.Caravan = null;
        if (Store(next)) { _pendingSaveAt = 0f; _state = CaravanState.Idle; _route = null; _dirty = true; }
    }

    private static void Withdraw(float now)
    {
        if (!_island.Post.Built || _chest == null || now < _nextChest || _island.Post.ChestCoins <= 0) return;
        _nextChest = now + 0.14f;
        if (!Safe) return;
        var k = KingdomNow;
        bool online = Online, clientPresent = ClientPresent;
#if ANDROID
        bool bottomless = false;
#else
        bool bottomless = ModConfig.BottomlessPurseEnabled?.Value == true;
#endif
        foreach (var player in new[] { k?.playerOne, k?.playerTwo })
        {
            if (player == null || !player.hasCrown || player.actionState != Player.ActionState.Stand
                || player.IsPetrified || player.isGliding || Math.Abs(X(player) - PostX - Policy.ChestOffsetX) > 1.6f
                || player.wallet == null) continue;
            bool local = player.hasLocalAuthority;
            if (!local && (!online || !clientPresent || player != k?.playerTwo || HostPayout.Pending.HasValue)) continue;
            var wallet = player.wallet;
            int currentCoins = local ? wallet.Coins : (now < _p2ExpectedCoinsUntil ? Math.Max(wallet.Coins, _p2ExpectedCoins) : wallet.Coins);
            if (Policy.ComputeMaxPayableToPlayer(_island.Post.ChestCoins, currentCoins, wallet.TotalCapacity, bottomless) <= 0) continue;
            var next = _island.Copy();
            next.Post = next.Post with { ChestCoins = next.Post.ChestCoins - 1 };
            if (Store(next, triggerSave: false))
            {
                if (local)
                {
                    int before = wallet.Coins;
                    wallet.AddCurrency(CurrencyType.Coins, 1);
                    if (wallet.Coins == before)
                    {
                        next.Post = next.Post with { ChestCoins = next.Post.ChestCoins + 1 };
                        Store(next, triggerSave: false);
                        continue;
                    }
                    _pendingSaveAt = now + 0.8f;
                }
                else
                {
                    if (++_payoutId == 0) ++_payoutId;
                    var grant = new Codec.PayoutGrant(_land, _payoutId, 1);
                    if (!Send(Codec.Payout, Codec.EncodePayout(grant)))
                    {
                        next.Post = next.Post with { ChestCoins = next.Post.ChestCoins + 1 };
                        Store(next, triggerSave: false);
                        continue;
                    }
                    HostPayout.Start(_land, _payoutId, 1, now, out _);
                    _p2ExpectedCoins = currentCoins + 1;
                    _p2ExpectedCoinsUntil = now + 0.25f;
                    _pendingSaveAt = now + 0.8f;
                }
                _visuals.Coin(_chest.transform.position + new Vector3(0f, 0.45f, 0f),
                    player.transform.position + new Vector3(0f, 0.8f, 0f));
            }
            return;
        }
    }

    private static void RefundChest(int land, int coins, bool flushIfOffIsland = false)
    {
        if (coins <= 0 || land < 0) return;
        if (_island != null && land == _land)
        {
            if (!_island.Post.Built) return;
            var next = _island.Copy();
            next.Post = next.Post with { ChestCoins = Math.Clamp(next.Post.ChestCoins + coins, 0, Policy.ChestMaxCoins) };
            Store(next, triggerSave: false);
            return;
        }
        var saved = TradingPostCaravanPersistence.Load(land);
        if (saved == null || !saved.Post.Built) return;
        saved.Post = saved.Post with { ChestCoins = Math.Clamp(saved.Post.ChestCoins + coins, 0, Policy.ChestMaxCoins) };
        bool triggerSave = flushIfOffIsland && _unloadingLayer == null && ManagersNow?.game is { } game
            && GameState(game) == Game.State.Playing && !Saving;
        TradingPostCaravanPersistence.Store(land, saved, triggerSave: triggerSave);
    }

    private static uint NextRevision() { if (++_revision == 0) ++_revision; return _revision; }
    private static bool Send(byte kind, byte[] payload) => Online && ClientCaughtUp
        && CoopRpcTransport.TryGetBindingGeneration(1, out _generation)
        && CoopRpcTransport.Enqueue(1, CoopRpcTransport.ChannelTradingPostCaravan, kind, payload);

    private static void TickNetwork(float now, bool host)
    {
        if (!Online) return;
        if (!host)
        {
            if (_arm != null && now >= _armDeadline) CancelArm();
            if (_pending is { } pending && now >= _retry) { _retry = now + 0.5f; Send(Codec.Request, Codec.EncodePurchase(pending)); }
            return;
        }
        while (PayoutAcks.Count > 0)
        {
            var ack = PayoutAcks.Dequeue();
            if (!HostPayout.TryAcknowledge(ack, out int land, out int credited, out int refund)) continue;
            if (refund > 0) RefundChest(land, refund, flushIfOffIsland: true);
            if (credited > 0)
            {
                if (_remoteArm != null) _initialCoins += credited;
                _pendingSaveAt = now + 0.8f;
            }
        }
        if (HostPayout.TryAbandon(Online, ClientPresent, _land, sessionEnded: false, out int abandonLand, out int abandonRefund))
            RefundChest(abandonLand, abandonRefund, flushIfOffIsland: true);
        else if (HostPayout.TryGetRetry(now, Online, ClientPresent, _land, out var retryGrant)
            && Send(Codec.Payout, Codec.EncodePayout(retryGrant)))
            HostPayout.MarkRetrySent(now);
        var payer = KingdomNow?.playerTwo;
        if (_remoteArm != null && !ClientPresent) _remoteArm = null;
        while (Requests.Count != 0)
        {
            var (kind, request) = Requests.Dequeue();
            var sign = Payables.Values.FirstOrDefault(s => s.Purchase(request.Id) == request);
            bool eligible = request.Land == _land && ClientPresent && payer != null && !payer.hasLocalAuthority
                && Eligible(sign, payer, kind == Codec.Request ? 0.45f : 0f);
            if (kind == Codec.Arm)
            {
                bool approved = eligible && payer.wallet != null && payer.wallet.Coins >= request.Price && !Receipts.ContainsKey(request.Id);
                if (approved && _remoteArm != request)
                {
                    _remoteArm = request; _initialCoins = payer.wallet.Coins; _remoteDeadline = now + 30f;
                }
                Send(Codec.ArmResult, Codec.EncodeResult(new(request, approved)));
            }
            else
            {
                if (!Receipts.TryGetValue(request.Id, out var receipt))
                {
                    bool armed = eligible && _remoteArm == request && now <= _remoteDeadline && payer.wallet != null;
                    // A request may beat the native wallet count update. The client retries the same ID.
                    if (armed && !Policy.CoinsPaid(_initialCoins, payer.wallet.Coins, request.Price)) continue;
                    bool approved = armed && Commit(sign, payer);
                    if (_remoteArm == request) _remoteArm = null;
                    Receipts.Add(request.Id, receipt = new(request, approved));
                }
                if (receipt.Purchase == request) Send(Codec.Receipt, Codec.EncodeResult(receipt));
            }
        }
        if (_island != null && (_dirty || now >= _nextSnapshot))
        {
            Send(Codec.Snapshot, Codec.EncodeSnapshot(_land, NextRevision(), _island));
            _nextSnapshot = now + 2f; _dirty = false;
        }
        if (_state != _lastSentState || now >= _nextPose)
        {
            _lastSentState = _state;
            _nextPose = now + (_state == CaravanState.Idle ? 2f : 0.15f);
            Send(Codec.Pose, Codec.EncodePose(new(_land, NextRevision(), _state, _x, _direction, _validStops)));
        }
    }

    private static bool Newer(uint value, uint previous) => previous == 0 || unchecked((int)(value - previous)) > 0;

    private static void Receive(int player, int generation, byte kind, ReadOnlySpan<byte> payload)
    {
        if (player != 1 || generation == 0 || !CoopRpcTransport.TryGetBindingGeneration(1, out int active) || active != generation) return;
        _generation = generation;
        if (Host)
        {
            if ((kind == Codec.Arm || kind == Codec.Request) && Codec.TryPurchase(payload, out var purchase))
                Requests.Enqueue((kind, purchase));
            else if (kind == Codec.PayoutAck && Codec.TryPayoutAck(payload, out var ack))
                PayoutAcks.Enqueue(ack);
            return;
        }
        if (Enabled && kind == Codec.Snapshot && Codec.TrySnapshot(payload, out int land, out uint rev, out var island)
            && land == _land && Newer(rev, _receivedSnapshot?.Revision ?? _remoteRevision))
            _receivedSnapshot = (rev, island);
        else if (Enabled && kind == Codec.Pose && Codec.TryPose(payload, out var pose)
            && pose.Land == _land && Newer(pose.Revision, _receivedPose?.Revision ?? _poseRevision))
            _receivedPose = pose;
        else if (Enabled && kind == Codec.Warp && Codec.TryWarp(payload, out var warp)
            && warp.Land == _land && Newer(warp.Revision, _receivedWarp?.Revision ?? _warpRevision))
            _receivedWarp = warp;
        else if (kind == Codec.ArmResult && Codec.TryResult(payload, out var arm) && _arm == arm.Purchase)
            _receivedArm = arm;
        else if (kind == Codec.Receipt && Codec.TryResult(payload, out var receipt) && _pending == receipt.Purchase)
            _receivedReceipt = receipt;
        else if (kind == Codec.Payout && Codec.TryPayout(payload, out var payout) && payout.Land == _land)
            Payouts.Enqueue(payout);
    }

    // Transport callbacks only decode and enqueue. Wallet mutations and visual work run on the world tick.
    private static void ApplyRemoteMessages()
    {
        if (_receivedSnapshot is { } snapshot)
        {
            _receivedSnapshot = null;
            if (Enabled) { _island = snapshot.Island; _remoteRevision = snapshot.Revision; _nextSurvey = 0; }
        }
        while (Payouts.Count > 0)
        {
            var payout = Payouts.Dequeue();
            if (!ClientPayout.TryBeginApply(payout, _land, Enabled, out int maxCoins, out var cachedAck)) continue;
            if (maxCoins <= 0)
            {
                Send(Codec.PayoutAck, Codec.EncodePayoutAck(cachedAck));
                continue;
            }
            int credited = 0;
            var p2 = KingdomNow?.playerTwo;
            if (p2 != null && p2.hasLocalAuthority && p2.wallet != null)
            {
#if ANDROID
                bool bottomless = false;
#else
                bool bottomless = ModConfig.BottomlessPurseEnabled?.Value == true;
#endif
                int room = Policy.ComputeMaxPayableToPlayer(maxCoins, p2.wallet.Coins, p2.wallet.TotalCapacity, bottomless);
                if (room > 0)
                {
                    int before = p2.wallet.Coins;
                    p2.wallet.AddCurrency(CurrencyType.Coins, room);
                    credited = Math.Max(0, p2.wallet.Coins - before);
                }
                if (credited > 0 && _visuals != null && _chest != null)
                    _visuals.Coin(_chest.transform.position + new Vector3(0f, 0.45f, 0f),
                        p2.transform.position + new Vector3(0f, 0.8f, 0f));
            }
            Send(Codec.PayoutAck, Codec.EncodePayoutAck(ClientPayout.CompleteApply(_land, payout.Id, credited)));
        }
        if (_receivedWarp is { } warp)
        {
            _receivedWarp = null;
            if (Enabled)
            {
                _warpRevision = warp.Revision;
                _visuals?.Teleport(warp.From, warp.To);
                _x = _remoteX = warp.To;
            }
        }
        if (_receivedPose is { } pose)
        {
            _receivedPose = null;
            if (Enabled)
            {
                if (pose.CompletedStops > _validStops && _state != CaravanState.Idle)
                    _visuals?.TradingCoins(_x, 2 + pose.CompletedStops % 2);
                if (_state == CaravanState.Idle || pose.State == CaravanState.Idle) _x = pose.X;
                _poseRevision = pose.Revision; _state = pose.State; _direction = pose.Direction;
                _validStops = pose.CompletedStops;
                if (_warpRevision == 0 || Newer(pose.Revision, _warpRevision)) _remoteX = pose.X;
            }
        }
        if (_receivedArm is { } arm)
        {
            _receivedArm = null;
            if (_arm == arm.Purchase)
            {
                if (arm.Approved && Now < _armDeadline) _armApproved = true;
                else CancelArm();
            }
        }
        if (_receivedReceipt is { } receipt)
        {
            _receivedReceipt = null;
            if (_pending == receipt.Purchase)
            {
                _pending = null;
                if (!receipt.Approved) (_pendingWallet ?? _pendingPlayer?.wallet)?.AddCurrency(CurrencyType.Coins, receipt.Purchase.Price);
                _pendingWallet = null; _pendingPlayer = null;
            }
        }
    }

    private static void OnBindingLost()
    {
        _generation = 0;
        if (!Online) { ResetNetwork(); return; }
        CancelArm(); _remoteArm = null;
        _dirty = true;
    }

    private static void ResetNetwork()
    {
        CancelArm(); _remoteArm = null;
        if (Host && HostPayout.TryAbandon(online: false, clientPresent: false, _land, sessionEnded: true, out int abandonLand, out int abandonRefund))
            RefundChest(abandonLand, abandonRefund);
        HostPayout.Clear();
        ClientPayout.Reset();
        _receivedArm = _receivedReceipt = null; _receivedSnapshot = null; _receivedPose = null; _receivedWarp = null;
        _pending = null; _pendingPlayer = null; _pendingWallet = null;
        Requests.Clear(); Receipts.Clear(); Payouts.Clear(); PayoutAcks.Clear();
        _generation = _p2ExpectedCoins = 0; _remoteRevision = _poseRevision = _warpRevision = _payoutId = 0;
        _p2ExpectedCoinsUntil = 0f;
        _dirty = true;
        if (!Host) { _island = null; _state = CaravanState.Idle; }
    }

    internal static void CancelPendingTransactions()
    {
        CancelArm();
        _remoteArm = null;
        foreach (var sign in Payables.Values)
        {
            var k = KingdomNow;
            foreach (var payer in new[] { k?.playerOne, k?.playerTwo })
                if (payer != null && payer.hasLocalAuthority && payer.selectedPayable == sign.Payable) Refund(payer);
        }
    }

    private static void ClearContent()
    {
        FlushCaravanBeforeSave();
        CancelPendingTransactions();
        RemoveSign(ref _postSign);
        foreach (var market in Markets.Values) RemoveMarket(market);
        Markets.Clear(); Owners.Clear(); Payables.Clear();
        _visuals?.Clear(); _visuals = null; _post = _chest = null;
        Spawners.Clear(); ForestRemovals.Clear(); Portals.Clear(); Settlements.Clear();
        _seeded = false; _preferredPost = null;
        _state = CaravanState.Idle; _route = null; _island = null;
        _validStops = _marketStops = _joinedCivilians = 0;
        _lastCoinStopIndex = -1;
        _warpedIntoStop = false;
        _nextSurvey = _nextSnapshot = _nextPose = _nextChest = _nextDanger = _pendingSaveAt = 0;
        _remoteRevision = _poseRevision = _warpRevision = 0;
    }

    internal static void OnWorldUnload()
    {
        _unloadingLayer = _layer != null ? _layer : ManagersNow?.world?.gameLayer;
        ClearAll();
    }

    internal static void ClearAll()
    {
        ClearContent();
        _land = -1; _layer = null;
        ResetNetwork();
    }

    internal static void Warn(Exception error)
    {
        if (_warned) return;
        _warned = true;
        Debug.LogWarning("[TradingPostCaravan] " + error);
    }

    [HarmonyPatch(typeof(MerchantSpawner), "Start")]
    internal static class SpawnerStartPatch
    {
        [HarmonyPostfix] private static void Postfix(MerchantSpawner __instance)
        { if (_layer != null && __instance.transform.IsChildOf(_layer) && !Spawners.Contains(__instance)) Spawners.Add(__instance); }
    }

    [HarmonyPatch(typeof(ForestItem), nameof(ForestItem.DestroySelf))]
    internal static class ForestRemovePatch
    {
        [HarmonyPrefix] private static void Prefix(ForestItem __instance)
        {
            if (!Active || !Host || !__instance.removedByForest) return;
            foreach (var spawner in __instance.GetComponentsInChildren<MerchantSpawner>(true))
                if (spawner != null) ForestRemovals.Add(spawner.Pointer);
        }
    }

    [HarmonyPatch(typeof(MerchantSpawner), "OnDestroy")]
    internal static class SpawnerDestroyPatch
    {
        [HarmonyPrefix] private static void Prefix(MerchantSpawner __instance)
        {
            if (Active && Host && ForestRemovals.Remove(__instance.Pointer)) { _preferredPost = X(__instance); _allowFallback = true; }
            Spawners.Remove(__instance);
            _nextSurvey = 0;
        }
    }

    [HarmonyPatch(typeof(Wallet), "SendSuckCurrency")]
    internal static class WalletSendSuckPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Wallet __instance, DroppableCurrency __0)
        {
            if (Host && _remoteArm != null && __instance?._playerRef != null
                && !__instance._playerRef.hasLocalAuthority && __0?.CurrencyType == CurrencyType.Coins)
                _initialCoins++;
        }
    }

    [HarmonyPatch]
    internal static class PaymentHooks
    {
        [HarmonyPatch(typeof(Payable), nameof(Payable.TransactionComplete))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool CompletePayment(Payable __instance)
        {
            if (!Payables.TryGetValue(__instance.Pointer, out var sign)) return true;
            var k = KingdomNow;
            var payer = __instance.interactingPlayer;
            if (payer == null && k?.playerOne?._completingPayable == __instance) payer = k.playerOne;
            if (payer == null && k?.playerTwo?._completingPayable == __instance) payer = k.playerTwo;
            Complete(sign, payer);
            return false;
        }

        [HarmonyPatch(typeof(Player), nameof(Player.AddCurrencyToSelectedPayable))]
        [HarmonyPrefix]
        private static bool InsertCoin(Player __instance)
        {
            if (Host || __instance?.selectedPayable == null || !Payables.TryGetValue(__instance.selectedPayable.Pointer, out var sign)) return true;
            if (_armSign == sign && _armPlayer == __instance && _armApproved && Now < _armDeadline) return true;
            if (_armSign != sign || _armPlayer != __instance || Now >= _armDeadline) { CancelArm(); __instance.CancelTransaction(); }
            return false;
        }

        [HarmonyPatch(typeof(Payable), "SendInteractingPlayer", new[] { typeof(int) })]
        [HarmonyPrefix] private static bool SendPlayer(Payable __instance) => !Payables.ContainsKey(__instance.Pointer);

        [HarmonyPatch(typeof(Payable), "SendTransactionStarted", new[] { typeof(Player) })]
        [HarmonyPrefix] private static bool SendStarted(Payable __instance) => !Payables.ContainsKey(__instance.Pointer);
    }
}

#if MONO
public sealed class TradingPostPurchaseOwner : MonoBehaviour, IPayableComponentOwner
#else
public sealed class TradingPostPurchaseOwner : MonoBehaviour
#endif
{
#if IL2CPP
    public TradingPostPurchaseOwner(IntPtr pointer) : base(pointer) { }
#endif
    public PayAction OnPay => PatchWorld_TradingPostCaravan.Callback(this.Pointer);
    public bool CanPay(Player player) => PatchWorld_TradingPostCaravan.CanPay(this.Pointer, player);
#if MONO
    public bool IsLocked(Player player, out LockIndicator.LockReason reason)
    {
        reason = LockIndicator.LockReason.NotLocked;
        return false;
    }
#else
    public bool IsLocked(Player player, IntPtr reason)
    {
        if (reason == IntPtr.Zero) return true;
        Marshal.WriteInt32(reason, (int)LockIndicator.LockReason.NotLocked);
        return false;
    }
#endif
}
