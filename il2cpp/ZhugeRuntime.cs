#if !ZHUGE_CORE_ONLY
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Object = UnityEngine.Object;

#if ANDROID
using Il2Cpp;
#endif
#if IL2CPP && ANDROID
using PayAction = Il2CppSystem.Action<Il2Cpp.Player>;
#elif IL2CPP
using PayAction = Il2CppSystem.Action<Player>;
#else
using PayAction = System.Action<Player>;
#endif
#if IL2CPP
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.Injection;
#endif

namespace KingdomEnhancedMod;

internal static class ZhugeRuntime
{
    private enum SiteKind { Cottage, Prayer, Workshop }
    private const int WorkshopUnlockPrice = 10;
    private const int MuNiuPrice = 8;

    private sealed class Site
    {
        internal SiteKind Kind;
        internal long Payer;
        internal int ArmedPrice;
        internal bool Settled;
        internal GameObject Root;
        internal SpriteRenderer Renderer;
        internal ZhugePayableOwner Owner;
        internal PayableComponent Payable;
        internal NetworkPostbox Postbox;
        internal CRPCHeader Header;
        internal PayAction OnPay, OnStarted;
        internal int Frame = -1;
    }

    private static readonly ZhugeThreeVisitsReceipt VisitReceipt = new();
    private static Game _game;
    private static Kingdom _kingdom;
    private static Transform _layer;
    private static SpriteRenderer _reference, _kongming;
    private static SpriteRenderer _pavilionReference, _kongmingReference;
    private static ZhugeCampaignRecord _record;
    internal static int MapVisitCount =>
#if BIE || (ANDROID && IL2CPP)
        ZhugeNetwork.IsOnlineClient ? ZhugeNetwork.ClientVisits :
#endif
        _record?.Visits ?? 0;
    private static ZhugeKongmingActorState _actor;
    private static Site _cottage, _left, _right;
    private static GameObject _pavilion;
    private static SpriteRenderer _decor, _leftVisual, _rightVisual;
    private static CustomShopLighting _lighting;
    private static int _land = -1, _reign = -1, _actorFrame = -1;
    private static float? _pavilionX;
    private static string _lastPavilionLogKey, _lastCottageLogKey;
    private static float _visualClock, _doorElapsed = -1f, _nextPavilionSiteCheck, _nextCottageSiteCheck;
    private static bool _inMenu, _clearing;
    private static readonly ZhugeFaultGate Faults = new();

#if BIE || (ANDROID && IL2CPP)
    private sealed class ClientPurchase
    {
        internal ZhugeSync.BuyKind Kind;
        internal CurrencyType Currency;
        internal Player Player;
        internal Wallet Wallet;
        internal Transform Layer;
        internal DroppableCurrency[] Items;
        internal uint RequestId;
    }

    private static ClientPurchase _pendingClientBuy;
    private static bool _clientMode;
    private static Transform _clientLayer;
    private static Site _clientCottage, _clientLeft, _clientRight;
    private static GameObject _clientPavilion;
    private static SpriteRenderer _clientReference, _clientKongming, _clientDecor, _clientLeftVisual, _clientRightVisual;
    private static CustomShopLighting _clientLighting;
    private static uint _clientRevision;
    private static float _clientVisualClock, _clientWindElapsed, _nextClientShopSearch;
    private static int _clientActorFrame = -1;

    internal static bool ClientEastWindActive => ZhugeNetwork.ClientActive
        && ZhugeNetwork.ClientSnapshot is { } snapshot && snapshot.Has(ZhugeSync.Flags.PrayerEngaged)
        && _clientWindElapsed >= ZhugeEastWindPolicy.InvocationSeconds
        && _clientWindElapsed < ZhugeEastWindPolicy.InvocationSeconds + ZhugeEastWindPolicy.ActiveSeconds;
#endif

    internal static bool FeatureEnabled => ModConfig.Enabled != null && ModConfig.Enabled.Value
        && ModConfig.ZhugeKongmingEnabled != null && ModConfig.ZhugeKongmingEnabled.Value;

    internal static bool IsMuNiuActive
    {
        get
        {
            try
            {
                if (!FeatureEnabled || !NetworkBigBoss.HasWorldAuth
                    || (GlobalSaveData.loaded?.InChallenge ?? true)) return false;
                var managers = Managers.Inst;
                if (IsSettlingOutgoingWorld(managers?.game, managers?.world?.gameLayer, managers?.kingdom))
                    return _record.IsWorkshopUnlocked(_land);
                return ZhugePersistence.TryGetCurrentLiveRecord(out var record, out int land, out _, out _)
                    && record.IsWorkshopUnlocked(land);
            }
            catch { return false; }
        }
    }

    private static bool IsSettlingOutgoingWorld(Game game, Transform layer, Kingdom kingdom)
        => game != null && _record != null && _land >= 0 && game == _game && kingdom == _kingdom
            && layer == _layer && layer != null && layer.gameObject.activeInHierarchy
            && game.currentLand == _land
            && (game.state == Game.State.SailingAway || game.state == Game.State.Loss
                || game.state == Game.State.GreedDefeat);

    internal static void Install()
    {
        ZhugePersistence.OnBeforeIslandSave = PrepareBeforeIslandSave;
        RegisterOwner();
        ZhugeMuNiuRuntime.Install();
    }

    private static void RegisterOwner()
    {
#if IL2CPP
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(ZhugePayableOwner)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(ZhugePayableOwner),
                new RegisterTypeOptions { Interfaces = new[] { typeof(IPayableComponentOwner) } });
#endif
    }

    internal static void Tick()
    {
        if (_clearing) return;
        string stage = "Tick.Context";
        try
        {
#if BIE || (ANDROID && IL2CPP)
            if (ZhugeNetwork.IsOnlineClient)
            {
                stage = "TickClient.Context";
                if (!_clientMode)
                {
                    if (_record != null || _cottage != null || _pavilion != null || _kongming != null)
                        Clear("client");
                    _clientMode = true;
                }
                stage = "TickClient.Network";
                ZhugeNetwork.Tick();
                stage = "TickClient";
                TickClient();
                return;
            }
            if (_clientMode) ClearClient("left-client");
#endif
            TickHost(ref stage);
#if BIE || (ANDROID && IL2CPP)
            stage = "ZhugeNetwork.Tick";
            ZhugeNetwork.Tick();
#endif
        }
        catch (Exception error) { Warn(stage, error); }
    }

    private static bool IsSuspendedState(Game game)
        => game.state is Game.State.Menu or Game.State.WaitingForP2 or Game.State.SelectingP2Appearance;

    private static bool IsPlayingWorld(Game game)
        => game != null && (game.state == Game.State.Playing
#if BIE || (ANDROID && IL2CPP)
            || ZhugeNetwork.RemoteMenuOpen(game)
#endif
            ) && Time.timeScale > 0f;

    private static void TickHost(ref string stage)
    {
        stage = "TickHost.Context";
        var managers = Managers.Inst;
        var game = managers?.game;
        var world = managers?.world;
        var layer = world?.gameLayer;
        var kingdom = managers?.kingdom;
        var global = GlobalSaveData.loaded;
        var campaign = CampaignSaveData.current;
        bool enabled = FeatureEnabled;
        if (enabled && IsSettlingOutgoingWorld(game, layer, kingdom)
            && global != null && !global.InChallenge && campaign != null)
        {
            BlockPayments();
            if (!_inMenu)
            {
                _inMenu = true;
                CancelPendingTransactions();
            }
            return;
        }
        bool playable = game != null && (game.state == Game.State.Playing || IsSuspendedState(game))
            && world != null && layer != null && layer.gameObject.activeInHierarchy
            && kingdom != null && managers.director != null && managers.enemies != null
            && NetworkBigBoss.HasWorldAuth
            && global != null && !global.InChallenge && campaign != null;

        if (!enabled || !playable
            || !ZhugePersistence.TryGetCurrentLiveRecord(out var record, out int land, out int biome, out int reign)
            || game.currentLand != land)
        {
            bool disabledMidGame = !enabled && playable && game == _game && kingdom == _kingdom
                && layer == _layer && game.currentLand == _land;
            if (_record != null) Clear(disabledMidGame ? "feature-disabled" : "context-inactive", disabledMidGame);
            return;
        }

        if (_kingdom != kingdom || _layer != layer || _land != land || _game != game
            || _reign != reign || !ReferenceEquals(_record, record))
        {
            Clear("world-changed", releaseOnDisable: false);
            (_game, _kingdom, _layer, _land, _reign, _record) = (game, kingdom, layer, land, reign, record);
            _reference = ZhugeVisuals.FindReferenceRenderer(layer);
        }


        if (IsSuspendedState(game))
        {
            if (!_inMenu)
            {
                _inMenu = true;
                BlockPayments();
                CancelPendingTransactions();
            }
#if BIE || (ANDROID && IL2CPP)
            if (!ZhugeNetwork.RemoteMenuOpen(game))
#endif
            {
                BlockPayments();
                return;
            }
        }
        else _inMenu = false;

        if (!TrySnapshot(managers, world, biome, out var snap) || !snap.IsPlaying || snap.IsSaving)
        {
            BlockPayments();
            return;
        }

        stage = "ReleaseFinishedPayments";
        ReleaseFinishedPayments();
        stage = "UpdateCottage";
        UpdateCottage(in snap, managers.payables);
        if (!record.Unlocked) return;

        bool workshopUnlocked = record.IsWorkshopUnlocked(_land);
        stage = "EastWind.Tick";
        ZhugeEastWindRuntime.Tick(in snap);
        stage = "MuNiu.Tick";
        ZhugeMuNiuRuntime.Tick(in snap, layer, kingdom, record);
        stage = "Liuma.Tick";
        ZhugeLiumaRuntime.Tick(in snap, layer, kingdom, workshopUnlocked);
        stage = "WithdrawPavilion";
        if (!WithdrawPavilionIfOutsideTown(managers.payables))
        {
            stage = "EnsurePavilion";
            EnsurePavilion(in snap, managers.payables);
        }
        stage = "UpdatePavilion";
        UpdatePavilion(in snap);
        stage = "UpdateKongming";
        UpdateKongming(in snap);
        stage = "TickHost.VisualClock";
        _visualClock += snap.DeltaTime;
        if (_doorElapsed >= 0f && _doorElapsed < ZhugeCottageAnimation.ExitEndSeconds)
            _doorElapsed = Math.Min(_doorElapsed + snap.DeltaTime, ZhugeCottageAnimation.ExitEndSeconds);
    }

    private static bool TrySnapshot(Managers managers, World world, int biome, out ZhugeWorldTimeSnapshot snapshot)
    {
        snapshot = default;
        if (!WorldBoundsCompat.TryGetStrictBounds(out float groundMinX, out float groundMaxX)) return false;
        var director = managers.director;
#if KTC_GAME_248 || KTC_GAME_250 || MONO
        float dayStart = director.DayStart, dayEnd = director.DayEnd;
#else
        float dayStart = director.dayStart, dayEnd = director.dayEnd;
#endif
        snapshot = new ZhugeWorldTimeSnapshot(true, IsPlayingWorld(_game),
            IslandSaveData.isSavingGame, NetworkBigBoss.IsOnline, NetworkBigBoss.HasWorldAuth, false, _land, biome, director.IsDaytime, director.IsNight,
            managers.enemies.isRedMoon, world.IsWinter, director.currentTime, dayStart, dayEnd, director.TotalDaysInReign,
            _kingdom.campfirePosition, groundMinX, groundMaxX, World.GroundLevelHeight,
            _reference != null ? _reference.transform.position.z : _layer.position.z, Time.deltaTime);
        return true;
    }

    private static void UpdateCottage(in ZhugeWorldTimeSnapshot snap, PayableManager payables)
    {
        bool unlocked = _record.Unlocked;
        if (_land <= 0 || (unlocked && (_record.CottageLand != _land || !_record.CottageX.HasValue))) return;
        int frame = ZhugeCottageAnimation.CottageFrame(_record.Visits, _doorElapsed);
        if (_cottage != null && _cottage.Root == null)
        {
            Retire(_cottage);
            _cottage = null;
        }
        if (_cottage == null)
        {
            if (!unlocked && NetworkPostbox.Instance == null) return;
            float x;
            var mode = ZhugeCottagePlacementMode.None;
            float nearestTree = float.PositiveInfinity;
            int treeCount = 0;
            if (_record.CottageLand == _land && _record.CottageX is float savedX
                && (unlocked || (savedX >= snap.GroundMinX && savedX <= snap.GroundMaxX)))
                x = savedX;
            else
            {
                if (payables == null || Time.unscaledTime < _nextCottageSiteCheck) return;
                var forestRanges = new List<ZhugePlacementRange>();
                var treeXs = new List<float>();
                var strictRanges = CollectPlacementRanges(payables, ignoreNonBlockingPayables: false,
                    forestRanges: forestRanges, treeXs: treeXs);
                AddPortalPlacementRanges(strictRanges, forestRanges);
                treeCount = treeXs.Count;
                if (!ZhugeCottagePlacementPlanner.TryPlaceCottage(_land, unlocked, snap.CampfireX,
                    snap.GroundMinX, snap.GroundMaxX, strictRanges,
                    (center, width) => ZhugeCottagePlacementPlanner.OverlapsPayables(payables, center, width),
                    forestRanges, (center, width) => ZhugeCottagePlacementPlanner.OverlapsPayables(payables, center, width, ignoreTrees: true),
                    treeXs, out x, out mode, out nearestTree))
                {
                    _nextCottageSiteCheck = Time.unscaledTime + 0.5f;
                    if (CottageLogChanged($"failed:{_land}"))
                        LogCottage($"cottage placement failed land={_land} bounds=[{snap.GroundMinX:F2},{snap.GroundMaxX:F2}] campfire={snap.CampfireX:F2} strictRanges={strictRanges.Count} forestRanges={forestRanges.Count} trees={treeCount}");
                    return;
                }
            }

            if (_reference == null) _reference = ZhugeVisuals.FindReferenceRenderer(_layer);
            float cottageZ = _reference != null ? _reference.transform.position.z : snap.LayerZ;
            _cottage = new Site { Kind = SiteKind.Cottage };
            try
            {
                CreateSite(_cottage, "KEM_ZhugeCottage", _layer, new Vector3(x, snap.GroundTopY, cottageZ),
                    worldPosition: true, withPayment: !unlocked);
                _cottage.Renderer = _cottage.Root.AddComponent<SpriteRenderer>();
                ZhugeVisuals.ApplyAppearance(_cottage.Renderer, _reference, 0);
                SetFrame(_cottage, frame);
                _cottage.Root.SetActive(true);
            }
            catch
            {
                Retire(_cottage);
                _cottage = null;
                throw;
            }
            _record.CottageLand = _land;
            _record.CottageX = x;
            if (mode == ZhugeCottagePlacementMode.None)
            {
                if (CottageLogChanged($"restored:{_land}"))
                    LogCottage($"cottage restored land={_land} x={x:F2} unlocked={unlocked}");
            }
            else if (CottageLogChanged($"placed:{_land}"))
                LogCottage($"cottage placed land={_land} mode={(mode == ZhugeCottagePlacementMode.ForestFallback ? "forest-fallback" : "strict")} x={x:F2} campfire={snap.CampfireX:F2} nearestTree={FormatDistance(nearestTree)} trees={treeCount}");
#if BIE || (ANDROID && IL2CPP)
            ZhugeNetwork.NotifyHostDirty();
#endif
        }
        SetFrame(_cottage, frame);
        if (_cottage.Payable != null) _cottage.Payable.forceBlockPayment = unlocked;
    }

    private static bool CottageLogChanged(string key)
    {
        if (_lastCottageLogKey == key) return false;
        _lastCottageLogKey = key;
        return true;
    }

    private static void LogCottage(FormattableString message)
        => KingdomEnhancedPlugin.Instance?.LogSource?.LogInfo("[Zhuge] " + FormattableString.Invariant(message));

    private static string FormatDistance(float distance)
        => float.IsFinite(distance) ? distance.ToString("F2", CultureInfo.InvariantCulture) : "none";

    private static void EnsurePavilion(in ZhugeWorldTimeSnapshot snap, PayableManager payables)
    {
        if (_pavilion != null && _left?.Root != null && _right?.Root != null) return;
        RetirePavilion();
        if (payables == null || NetworkPostbox.Instance == null) return;
        float? townLeft = FindTownWallX(_kingdom, _layer, Side.Left);
        float? townRight = FindTownWallX(_kingdom, _layer, Side.Right);
        if (!townLeft.HasValue || !townRight.HasValue)
        {
            if (PavilionLogChanged("no-intact-walls"))
                LogPavilion($"skipped reason=no-intact-walls left={FormatPavilionWall(townLeft)} right={FormatPavilionWall(townRight)}");
            return;
        }
        if (_pavilionX.HasValue && !ZhugeCottagePlacementPlanner.PavilionInsideTown(townLeft, townRight, _pavilionX.Value))
        {
            _pavilionX = null;
        }
        if (Time.unscaledTime < _nextPavilionSiteCheck) return;
        var shopRef = ZhugeVisuals.FindShopReferenceRenderer(_layer);
        if (shopRef == null)
        {
            _nextPavilionSiteCheck = Time.unscaledTime + 0.5f;
            if (PavilionLogChanged("no-shop-ref"))
                LogPavilion($"skipped reason=no-shop-ref town=[{townLeft:F2},{townRight:F2}]");
            return;
        }
        if (!_pavilionX.HasValue)
        {
            var ranges = CollectPlacementRanges(payables);
            var shops = new List<float>();
            foreach (var node in _layer.GetComponentsInChildren<Transform>(false))
                if (node.name is "KEM_HeroShop" or "KEM_MusketeerShop" or "KEM_HeavyShieldShop"
                    or "KEM_CoinCourierShop" or "KEM_FarmMailbox" or "KEM_ZhugeCottage")
                    shops.Add(node.position.x);
            if (_cottage?.Root != null && _cottage.Payable == null)
            {
                float x = _cottage.Root.transform.position.x;
                ranges.Add(new ZhugePlacementRange(x - 1.625f, x + 1.625f));
            }
            AddPortalPlacementRanges(ranges);
            if (!ZhugeCottagePlacementPlanner.TryPlacePavilion(_land, true, snap.CampfireX, snap.GroundMinX,
                snap.GroundMaxX, townLeft, townRight, shops, ranges,
                (center, width) => ZhugeCottagePlacementPlanner.OverlapsPayables(payables, center, width),
                out float xPlaced, out _))
            {
                _nextPavilionSiteCheck = Time.unscaledTime + 0.5f;
                if (PavilionLogChanged("no-town-space"))
                    LogPavilion($"skipped reason=no-town-space town=[{townLeft:F2},{townRight:F2}] span={townRight.Value - townLeft.Value:F2}");
                return;
            }
            _pavilionX = xPlaced;
        }

        try
        {
            _pavilionReference = shopRef;
            if (_reference == null) _reference = shopRef;
            _pavilion = CreatePavilionRoot(_layer, shopRef,
                new Vector3(_pavilionX.Value, snap.GroundTopY, ZhugeDepthContract.ResolvePavilionRootZ(shopRef.transform.position.z)),
                out _decor, out _leftVisual, out _rightVisual);
            var blocker = _pavilion.AddComponent<PayableBlocker>();
            blocker.exclusionOffset = Vector2.zero;
            blocker.exclusionDistance = ZhugeAtlasContract.PavilionExclusionHalfWidth;
            var root = _pavilion.transform;

            _left = new Site { Kind = SiteKind.Prayer };
            _right = new Site { Kind = SiteKind.Workshop };
            CreateSite(_left, "KEM_ZhugePavilion_Left", root,
                new Vector3(ZhugeAtlasContract.PavilionLeftSlotOffsetX, 0f, 0f), worldPosition: false, withPayment: true);
            CreateSite(_right, "KEM_ZhugePavilion_Right", root,
                new Vector3(ZhugeAtlasContract.PavilionRightSlotOffsetX, 0f, 0f), worldPosition: false, withPayment: true);
            _left.Root.SetActive(true);
            _right.Root.SetActive(true);
            _lighting = new CustomShopLighting("ZhugePavilion");
            _lighting.Attach(root, snap.BiomeIndex);
            _pavilion.SetActive(true);
            _actor = null;
#if BIE || (ANDROID && IL2CPP)
            ZhugeNetwork.NotifyHostDirty();
#endif
        }
        catch
        {
            RetirePavilion();
            throw;
        }
        if (PavilionLogChanged("ready"))
            LogPavilion($"ready x={_pavilionX:F2} town=[{townLeft:F2},{townRight:F2}] halfWidth={ZhugeAtlasContract.PavilionExclusionHalfWidth:0.0####}");
    }

    private static bool PavilionLogChanged(string key)
    {
        if (_lastPavilionLogKey == key) return false;
        _lastPavilionLogKey = key;
        return true;
    }

    private static void LogPavilion(FormattableString message)
        => KingdomEnhancedPlugin.Instance?.LogSource?.LogInfo("[ZhugePavilion] " + FormattableString.Invariant(message));

    private static string FormatPavilionWall(float? x) => x?.ToString("F2", CultureInfo.InvariantCulture) ?? "none";

    private static bool IsNativeShop(Payable payable)
    {
#if MONO
        return payable is PayableShop;
#else
        return payable.TryCast<PayableShop>() != null;
#endif
    }

    internal static float? FindTownWallX(Kingdom kingdom, Transform layer, Side side, bool includeScaffolding = false)
    {
        for (int order = -1; ; order--)
        {
            var wall = kingdom.GetWall(side, order);
            if (wall == null) return null;
            if (!wall.transform.IsChildOf(layer)) continue;
            bool active = wall.gameObject.activeInHierarchy;
            bool underConstruction = false;
            if (includeScaffolding && !(active && wall.isIntact))
            {
                var building = wall.GetComponent<WorkableBuilding>();
                underConstruction = building != null && building.UnderConstruction;
            }
            if (ZhugeCottagePlacementPlanner.PavilionWallEligible(
                true, active, wall.isIntact, includeScaffolding, underConstruction))
                return wall.transform.position.x;
        }
    }

    private static float? FindPavilionRetentionWallX(Side side)
    {
        float? found = FindTownWallX(_kingdom, _layer, side, includeScaffolding: true);
        if (_kingdom.outerWall[side] != null) return found;
        // ReplaceWall leaves the old border in place until the replacement registers.
        float unwalledBorder = _kingdom.campfirePosition + (float)side * _kingdom.minKingdomExtents;
        return ZhugeCottagePlacementPlanner.PavilionRetentionWallX((int)side, found,
            _kingdom.GetBorderSide(side), unwalledBorder, hasOuterWall: false);
    }

    private static bool WithdrawPavilionIfOutsideTown(PayableManager payables)
    {
        if (_pavilion == null || !_pavilionX.HasValue) return false;
        float now = Time.unscaledTime;
        if (now < _nextPavilionSiteCheck) return false;
        _nextPavilionSiteCheck = now + 0.5f;

        float? left = FindPavilionRetentionWallX(Side.Left), right = FindPavilionRetentionWallX(Side.Right);
        bool outsideTown = !ZhugeCottagePlacementPlanner.PavilionInsideTown(left, right, _pavilionX.Value);
        if (!outsideTown)
        {
            var shopRanges = new List<ZhugePlacementRange>();
            CollectActiveAndRaisingNativeShopRanges(payables, shopRanges, ZhugeAtlasContract.NativeShopOverlapMinHalfWidth);
            bool shopOverlap = ZhugeCottagePlacementPlanner.PavilionOverlapsAnyRange(_pavilionX.Value,
                ZhugeAtlasContract.PavilionBuildingHalfWidth, shopRanges);
            if (!shopOverlap || HasPendingPayment(_left) || HasPendingPayment(_right)) return false;
        }

        var prayer = _left?.Payable;
        var workshop = _right?.Payable;
        if (prayer != null) prayer.forceBlockPayment = true;
        if (workshop != null) workshop.forceBlockPayment = true;
        CancelPavilionPayment(_kingdom.playerOne);
        CancelPavilionPayment(_kingdom.playerTwo);
        RetirePavilion();
        float withdrawnX = _pavilionX.Value;
        _pavilionX = null;
        _actor = null;
        if (PavilionLogChanged("withdrawn"))
            LogPavilion($"withdrawn reason={(outsideTown ? "outside-town" : "shop-overlap")} x={withdrawnX:F2} town=[{FormatPavilionWall(left)},{FormatPavilionWall(right)}]");
        _lastPavilionLogKey = null;
        return true;

        void CancelPavilionPayment(Player player)
        {
            if (HasPendingPayment(player, prayer, includeCancellation: true)
                || HasPendingPayment(player, workshop, includeCancellation: true))
                Refund(player);
            PatchPlayer_HoldPurchase.OnZhugePaymentRejected(player, prayer);
            PatchPlayer_HoldPurchase.OnZhugePaymentRejected(player, workshop);
        }
    }

    private static GameObject CreatePavilionRoot(Transform layer, SpriteRenderer reference, Vector3 position,
        out SpriteRenderer decor, out SpriteRenderer left, out SpriteRenderer right)
    {
        var pavilion = new GameObject("KEM_ZhugePavilion");
        pavilion.SetActive(false);
        try
        {
            var root = pavilion.transform;
            root.SetParent(layer, false);
            ZhugeVisuals.SetPosition(root, position);
            CreatePavilionLayer(root, "Rear", reference, ZhugeAtlasContract.PavilionRearLocalZ, ZhugePavilionFrames.RearCell);
            decor = CreatePavilionLayer(root, "Decor", reference, ZhugeAtlasContract.PavilionDecorLocalZ, 2);
            left = CreatePavilionLayer(root, "LeftVisual", reference, ZhugeAtlasContract.PavilionLeftLocalZ, 4);
            right = CreatePavilionLayer(root, "RightVisual", reference, ZhugeAtlasContract.PavilionRightLocalZ, 8);
            CreatePavilionLayer(root, "Front", reference, ZhugeAtlasContract.PavilionFrontLocalZ, ZhugePavilionFrames.FrontCell);
            return pavilion;
        }
        catch
        {
            Object.Destroy(pavilion);
            throw;
        }
    }

    private static SpriteRenderer CreatePavilionLayer(Transform parent, string name, SpriteRenderer reference, float localZ, int frame)
    {
        var node = new GameObject(name);
        node.transform.SetParent(parent, false);
        node.transform.localPosition = new Vector3(0f, 0f, localZ);
        var renderer = node.AddComponent<SpriteRenderer>();
        ZhugeVisuals.ApplyAppearance(renderer, reference, 0);
        renderer.sortingOrder = 0;
        renderer.sprite = ZhugeVisuals.Pavilion(frame);
        return renderer;
    }

    private static void UpdatePavilion(in ZhugeWorldTimeSnapshot snap)
    {
        if (_pavilion == null) return;
        bool ready = ZhugeEastWindRuntime.CanPray(in snap);
        _left.Payable.forceBlockPayment = !ready;
        bool full = UpdateWorkshopPayment();
        bool cooling = ZhugeEastWindPolicy.PrayerCoolingDown(_record, _reign, snap.AbsGameHours);
        bool engaged = ZhugeEastWindRuntime.AltarFrame(in snap, _visualClock) == 4;
        SetPavilionFrame(_decor, ZhugePavilionFrames.DecorCell(_visualClock));
        SetPavilionFrame(_leftVisual, ZhugePavilionFrames.LeftAltarCell(ready, engaged, cooling, _visualClock));
        SetPavilionFrame(_rightVisual, ZhugePavilionFrames.RightWorkshopCell(_record.IsWorkshopUnlocked(_land),
            full, !snap.IsNight && ZhugePavilionFrames.DecorCell(_visualClock) == 3));
        _lighting.Tick(true);
    }

    private static void SetPavilionFrame(SpriteRenderer renderer, int frame)
    {
        var sprite = ZhugeVisuals.Pavilion(frame);
        if (renderer.sprite != sprite) renderer.sprite = sprite;
    }

    private static bool UpdateWorkshopPayment()
    {
        bool unlocked = _record.IsWorkshopUnlocked(_land);
        bool full = unlocked && !ZhugeMuNiuRuntime.CanPurchaseMuNiu(_kingdom, _layer, true);
        int price = unlocked ? MuNiuPrice : WorkshopUnlockPrice;
        if (_right.Payable.Price != price || _right.Payable.forceBlockPayment != full)
        {
            if (_right.Payable.Price != price)
            {
                CancelWorkshopHold(_kingdom?.playerOne, _right.Payable);
                CancelWorkshopHold(_kingdom?.playerTwo, _right.Payable);
                _right.Payable.Price = price;
                DeselectIfIdle(_kingdom?.playerOne, _right.Payable);
                DeselectIfIdle(_kingdom?.playerTwo, _right.Payable);
            }
            _right.Payable.forceBlockPayment = full;
#if BIE || (ANDROID && IL2CPP)
            ZhugeNetwork.NotifyHostDirty();
#endif
        }
        if (full)
        {
            PatchPlayer_HoldPurchase.OnZhugePaymentRejected(_kingdom.playerOne, _right.Payable);
            PatchPlayer_HoldPurchase.OnZhugePaymentRejected(_kingdom.playerTwo, _right.Payable);
        }
        return full;
    }

    private static void CancelWorkshopHold(Player player, Payable payable)
    {
        if (player == null || !player.hasLocalAuthority || player.selectedPayable != payable
            || player._payState != Player.PayState.Holding) return;
        player.CancelTransaction();
        PatchPlayer_HoldPurchase.OnZhugePaymentRejected(player, payable);
    }

    private static void DeselectIfIdle(Player player, Payable payable)
    {
        if (player != null && player.hasLocalAuthority && player.selectedPayable == payable
            && player._payState == Player.PayState.None)
            player.DeselectPayable();
    }

    internal static bool IsCurrentPavilionMuNiuShop(Payable payable)
        => payable != null && _right?.Payable != null && _right.Payable == payable && _right.Payable.isActiveAndEnabled
            && !ZhugePersistence.IsOnlineClient() && _record?.IsWorkshopUnlocked(_land) == true && FeatureEnabled;

    private static bool IsIgnoredPlacementPayable(Payable payable)
    {
#if MONO
        return payable is Steed or PayablePlayer or Merchant or PayableBush;
#else
        return payable.TryCast<Steed>() != null || payable.TryCast<PayablePlayer>() != null
            || payable.TryCast<Merchant>() != null || payable.TryCast<PayableBush>() != null;
#endif
    }

    private static bool IsTreePayable(Payable payable)
    {
#if MONO
        return payable is PayableTree;
#else
        return payable.TryCast<PayableTree>() != null;
#endif
    }

    private static void CollectActiveAndRaisingNativeShopRanges(PayableManager payables,
        List<ZhugePlacementRange> dest, float minHalfWidth)
    {
        var all = payables?.AllPayables;
        for (int i = 0; all != null && i < all.Length; i++)
        {
            var payable = all[i];
            if (payable == null || !payable.isActiveAndEnabled || !payable.transform.IsChildOf(_layer)
                || !IsNativeShop(payable)) continue;
            Add(payable.PayableExclusionPoint(), payable.payablePlacementExclusionDistance);
        }
        var raising = Managers.Inst?.shopPlanner?.raisingShops;
        for (int i = 0; raising != null && i < raising.Length; i++)
        {
            var shop = raising[i];
            if (shop == null || shop.gameObject == null || !shop.gameObject.activeInHierarchy
                || !shop.transform.IsChildOf(_layer)) continue;
            Add(shop.transform.position.x + shop.payablePlacementExclusionOffset.x, shop.payablePlacementExclusionDistance);
        }

        void Add(float x, float distance)
        {
            float halfWidth = Math.Max(distance, minHalfWidth);
            if (float.IsFinite(x) && float.IsFinite(halfWidth))
                dest.Add(new ZhugePlacementRange(x - halfWidth, x + halfWidth));
        }
    }

    private static List<ZhugePlacementRange> CollectPlacementRanges(PayableManager payables,
        bool ignoreNonBlockingPayables = true, List<ZhugePlacementRange> forestRanges = null, List<float> treeXs = null)
    {
        var ranges = new List<ZhugePlacementRange>();
        CollectActiveAndRaisingNativeShopRanges(payables, ranges, ZhugeAtlasContract.NativeShopMinHalfWidth);
        forestRanges?.AddRange(ranges);
        var all = payables?.AllPayables;
        for (int i = 0; all != null && i < all.Length; i++)
        {
            var payable = all[i];
            if (payable == null || !payable.isActiveAndEnabled || !payable.transform.IsChildOf(_layer)) continue;
            if (IsNativeShop(payable)) continue;
            bool tree = (treeXs != null || forestRanges != null) && IsTreePayable(payable);
            if (tree && treeXs != null)
            {
                float treeX = payable.PlayerPayPoint();
                if (float.IsFinite(treeX)) treeXs.Add(treeX);
            }
            float distance = payable.payablePlacementExclusionDistance;
            if (!(distance > 0f) || (ignoreNonBlockingPayables && IsIgnoredPlacementPayable(payable))) continue;
            float x = payable.PayableExclusionPoint();
            var range = new ZhugePlacementRange(x - distance, x + distance);
            ranges.Add(range);
            if (forestRanges != null && !tree && !IsIgnoredPlacementPayable(payable)) forestRanges.Add(range);
        }
        var blockers = payables?._allBlockers;
        for (int i = 0; blockers != null && i < blockers.Count; i++)
        {
            var blocker = blockers[i];
            if (blocker == null || !blocker.isActiveAndEnabled || !blocker.transform.IsChildOf(_layer)) continue;
            float x = blocker.GetExclusionPoint(), distance = blocker.exclusionDistance;
            var range = new ZhugePlacementRange(x - distance, x + distance);
            ranges.Add(range);
            forestRanges?.Add(range);
        }
        return ranges;
    }

    private static void AddPortalPlacementRanges(List<ZhugePlacementRange> ranges, List<ZhugePlacementRange> forestRanges = null)
    {
        var portals = _kingdom?.AllPortals;
        if (portals == null) return;
        foreach (var portal in portals)
        {
            if (portal == null || !portal.gameObject.activeInHierarchy || !portal.transform.IsChildOf(_layer)) continue;
            float x = portal.transform.position.x;
            var range = new ZhugePlacementRange(x - 2f, x + 2f);
            ranges.Add(range);
            forestRanges?.Add(range);
        }
    }

    private static void CreateSite(Site site, string name, Transform parent, Vector3 position,
        bool worldPosition, bool withPayment, bool mirror = false)
    {
        site.Root = new GameObject(name);
        site.Root.SetActive(false);
        site.Root.transform.SetParent(parent, false);
        if (worldPosition) ZhugeVisuals.SetPosition(site.Root.transform, position);
        else site.Root.transform.localPosition = position;
        if (!withPayment) return;

        RegisterOwner();
        if (!mirror) site.Root.AddComponent<CRPCStamp>();
        site.Owner = site.Root.AddComponent<ZhugePayableOwner>();
        site.OnPay = (PayAction)((Player player) => OnPay(site, player));
        if (!mirror) site.OnStarted = (PayAction)((Player player) => OnStarted(site, player));
        var payable = site.Payable = site.Root.AddComponent<PayableComponent>();
        payable.forceBlockPayment = true;
#if MONO
        IPayableComponentOwner owner = site.Owner;
#else
        var owner = site.Owner.Cast<IPayableComponentOwner>();
#endif
        payable.Init(owner);
        payable.Price = site.Kind switch
        {
            SiteKind.Cottage => ZhugeThreeVisitsReceipt.Price,
            SiteKind.Prayer => ZhugeStargazeAltar.Price,
#if BIE || (ANDROID && IL2CPP)
            SiteKind.Workshop when mirror => ZhugeNetwork.ClientSnapshot?.Has(ZhugeSync.Flags.WorkshopUnlocked) == true
                ? MuNiuPrice : WorkshopUnlockPrice,
#endif
            _ => _record.IsWorkshopUnlocked(_land) ? MuNiuPrice : WorkshopUnlockPrice,
        };
        payable.Currency = site.Kind == SiteKind.Cottage ? ZhugeThreeVisitsReceipt.Currency : CurrencyType.Coins;
        payable.priceIncrease = 0;
        payable.indicatorSpacing = 0.4f;
        payable.indicatorOffset = Vector2.zero;
        payable.playerPayPointOffset = Vector2.zero;
        payable.playerPayDistance = 1f;
        payable.repositionInSplitScreen = false;
        payable.glowOnSelect = false;
        payable.needsNewNetId = false;
        payable.payablePlacementExclusionOffset = site.Kind == SiteKind.Prayer
            ? new Vector2(-ZhugeAtlasContract.PavilionLeftSlotOffsetX, 0f) : Vector2.zero;
        payable.payablePlacementExclusionDistance = site.Kind switch
        {
            SiteKind.Cottage => 1.625f,
            SiteKind.Prayer => ZhugeAtlasContract.PavilionExclusionHalfWidth,
            _ => 0f,
        };
        if (!mirror)
        {
#if MONO
            payable.OnTransactionStartedCallback += site.OnStarted;
#else
            payable.add_OnTransactionStartedCallback(site.OnStarted);
#endif
        }
        if (owner.OnPay == null || owner.CanPay(null) || owner.IsLocked(null, out LockIndicator.LockReason reason)
            || reason != LockIndicator.LockReason.NotLocked)
            throw new InvalidOperationException("Zhuge payment owner interface mismatch");

        if (mirror) return;
        site.Postbox = NetworkPostbox.Instance;
        site.Header = site.Postbox.RegisterObject(site.Root, CRPCType.SemiStatic);
        if (site.Header == null || site.Header.NetID == 0 || payable.parentHeaderRef == null
            || payable.parentHeaderRef.Pointer != site.Header.Pointer)
            throw new InvalidOperationException("Zhuge payment header mismatch");
    }

    private static void SetFrame(Site site, int frame)
    {
        if (site.Frame == frame) return;
        site.Renderer.sprite = ZhugeVisuals.Cottage(frame);
        site.Frame = frame;
#if BIE || (ANDROID && IL2CPP)
        if (site == _cottage) ZhugeNetwork.NotifyHostDirty();
#endif
    }

    private static void UpdateKongming(in ZhugeWorldTimeSnapshot snap)
    {
        int frame = _record.CottageLand == _land && _record.CottageX.HasValue
            ? ZhugeCottageAnimation.ExitDoorFrame(_doorElapsed) : -1;
        bool atPavilion = frame < 0;
        float x;
        bool facingRight;
        if (!atPavilion)
        {
            x = _record.CottageX.Value + ZhugeAtlasContract.CottageDoorOffsetX;
            facingRight = true;
        }
        else
        {
            if (_pavilion == null)
            {
                if (_kongming != null) ZhugeVisuals.SetEnabled(_kongming, false);
                return;
            }
            _actor ??= new ZhugeKongmingActorState(_pavilionX.Value + ZhugeAtlasContract.PavilionKongmingHomeOffsetX,
                unchecked((uint)(_land + 31 * _reign)));
            bool hasLiuma = ZhugeLiumaRuntime.TryGetTrainPose(out float liumaX, out _);
            _actor.Tick(snap.DeltaTime, ZhugeEastWindRuntime.EastWindActive, hasLiuma ? liumaX : null, -1f);
            (x, frame, facingRight) = (_actor.X, _actor.Frame, _actor.FacingRight);
        }
        var reference = atPavilion && _pavilionReference != null ? _pavilionReference : _reference;
        if (_kongming == null)
        {
            var root = new GameObject("KEM_ZhugeKongming");
            root.transform.SetParent(_layer, false);
            _kongming = root.AddComponent<SpriteRenderer>();
            ZhugeVisuals.ApplyAppearance(_kongming, reference, 0);
            _kongming.sortingOrder = 0;
            _kongmingReference = reference;
            _actorFrame = -1;
        }
        else if (!ReferenceEquals(_kongmingReference, reference))
        {
            ZhugeVisuals.ApplyAppearance(_kongming, reference, 0);
            _kongming.sortingOrder = 0;
            _kongmingReference = reference;
        }
        float baseZ = atPavilion ? _pavilion.transform.position.z
            : _cottage?.Root != null ? _cottage.Root.transform.position.z : snap.LayerZ;
        float z = baseZ + ZhugeAtlasContract.PavilionKongmingLocalZ;
        ZhugeVisuals.SetPosition(_kongming.transform, new Vector3(x, snap.GroundTopY, z));
        if (_actorFrame != frame)
        {
            _kongming.sprite = ZhugeVisuals.Kongming(frame);
            _actorFrame = frame;
        }
        ZhugeVisuals.SetEnabled(_kongming, true);
        ZhugeVisuals.SetFlipX(_kongming, !facingRight);
    }

    private static Site FindOwner(IntPtr owner)
    {
        if (owner == IntPtr.Zero) return null;
#if BIE || (ANDROID && IL2CPP)
        if (_clientCottage?.Owner != null && _clientCottage.Owner.Pointer == owner) return _clientCottage;
        if (_clientLeft?.Owner != null && _clientLeft.Owner.Pointer == owner) return _clientLeft;
        if (_clientRight?.Owner != null && _clientRight.Owner.Pointer == owner) return _clientRight;
#endif
        if (_cottage?.Owner != null && _cottage.Owner.Pointer == owner) return _cottage;
        if (_left?.Owner != null && _left.Owner.Pointer == owner) return _left;
        return _right?.Owner != null && _right.Owner.Pointer == owner ? _right : null;
    }

    internal static PayAction PayCallback(IntPtr owner) => FindOwner(owner)?.OnPay;

    internal static bool CanPay(IntPtr owner, Player player)
    {
        try
        {
            Site site = FindOwner(owner);
#if BIE || (ANDROID && IL2CPP)
            if (_clientMode || ZhugeNetwork.IsOnlineClient) return CanClientPay(site, player);
#endif
            if (!CanParticipate(site, player) || !PaymentAvailable(site, player)) return false;
            long payer = player.Pointer.ToInt64();
            long armed = site.Kind == SiteKind.Cottage ? VisitReceipt.Payer : site.Payer;
            int price = ExpectedPrice(site, player);
            int armedPrice = site.Kind == SiteKind.Cottage ? price : site.ArmedPrice;
            if (player._payState == Player.PayState.Completed)
                return payer == armed && armedPrice == price && player._completingPayable == site.Payable
                    && player._floatingCurrency?.Count == armedPrice;
            return armed == 0 || (armed == payer && armedPrice == price);
        }
        catch (Exception error) { Warn("CanPay", error); return false; }
    }

    private static bool PaymentAvailable(Site site, Player player)
    {
        if (site.Kind == SiteKind.Workshop && _record.IsWorkshopUnlocked(_land)
            && !ZhugeMuNiuRuntime.CanPurchaseMuNiu(_kingdom, _layer, true))
        {
            site.Payable.forceBlockPayment = true;
            PatchPlayer_HoldPurchase.OnZhugePaymentRejected(player, site.Payable);
            return false;
        }
        return !site.Payable.forceBlockPayment;
    }

    private static int ExpectedPrice(Site site, Player player)
        => site.Kind != SiteKind.Workshop ? NativePrice(site.Payable, player)
            : _record.IsWorkshopUnlocked(_land) ? MuNiuPrice : WorkshopUnlockPrice;

    private static int NativePrice(Payable payable, Player player)
    {
#if KTC_GAME_248 || KTC_GAME_250 || MONO
        return payable.GetPlayerPrice(player);
#else
        return payable.Price;
#endif
    }

    private static bool CanParticipate(Site site, Player player)
        => !_clearing && site?.Payable != null && (site == _cottage || site == _left || site == _right)
            && IsLocalPlayer(player) && FeatureEnabled && _record != null && _record.Unlocked == (site.Kind != SiteKind.Cottage)
            && _game != null && _game.state == Game.State.Playing && Time.timeScale > 0f
            && !IslandSaveData.isSavingGame && NetworkBigBoss.HasWorldAuth
            && !(GlobalSaveData.loaded?.InChallenge ?? true) && _game.currentLand == _land && IsCurrentWorld();

    private static bool IsLocalPlayer(Player player)
        => player != null && player.hasLocalAuthority && _kingdom != null
            && (NetworkBigBoss.IsOnline ? player.playerId == 0 : player == _kingdom.playerOne || player == _kingdom.playerTwo);

    private static void OnStarted(Site site, Player player)
    {
        if (site.Owner == null || !CanPay(site.Owner.Pointer, player)
            || player._payState != Player.PayState.Transaction || player.selectedPayable != site.Payable) return;
        long payer = player.Pointer.ToInt64();
        if (site.Kind != SiteKind.Cottage)
        {
            site.Payer = payer;
            site.ArmedPrice = ExpectedPrice(site, player);
            site.Settled = false;
        }
        else
        {
            VisitReceipt.Reset();
            VisitReceipt.TryArm(_record, payer, canPay: true);
        }
    }

    private static void OnPay(Site site, Player player)
    {
        if (player == null || !player.hasLocalAuthority || site.Payable == null
            || player._completingPayable != site.Payable || player._payState != Player.PayState.Completed) return;
        int paid = player._floatingCurrency?.Count ?? 0;
        if (paid <= 0) return;
        bool accepted = false;
        try
        {
            long payer = player.Pointer.ToInt64();
            bool canPay = CanParticipate(site, player) && PaymentAvailable(site, player);
            if (site.Kind != SiteKind.Cottage)
            {
                if (site.Payer == payer && site.Settled) return;
                if (site.Payer == payer) site.Settled = true;
                var managers = Managers.Inst;
                if (site.Payer == payer && canPay && paid == site.ArmedPrice && paid == ExpectedPrice(site, player)
                    && TrySnapshot(managers, managers.world, _record.BiomeIndex, out var snap))
                {
                    if (site.Kind == SiteKind.Prayer)
                    {
                        accepted = ZhugeEastWindRuntime.TryPray(in snap, paid);
                        if (accepted) site.Payable.forceBlockPayment = true;
                    }
                    else if (site.ArmedPrice == WorkshopUnlockPrice)
                    {
                        accepted = _record.UnlockWorkshop(_land);
                        if (accepted)
                        {
                            PatchPlayer_HoldPurchase.OnZhugePaymentRejected(player, site.Payable);
                            UpdateWorkshopPayment();
                            ZhugeLiumaRuntime.Tick(in snap, _layer, _kingdom, true);
                        }
                    }
                    else
                    {
                        accepted = ZhugeMuNiuRuntime.TrySpawnToolAtPavilion(_layer, site.Root, _pavilionX.Value,
                            snap.GroundTopY, _layer.position.z);
                        if (accepted) UpdateWorkshopPayment();
                    }
                }
            }
            else
            {
                var result = VisitReceipt.Consume(_record, payer, completed: true, paid, canPay);
                if (result == ZhugeVisitPayment.Ignored) return;
                accepted = result == ZhugeVisitPayment.VisitAccepted || result == ZhugeVisitPayment.Unlocked;
                if (result == ZhugeVisitPayment.Unlocked)
                {
                    _doorElapsed = 0f;
                    site.Payable.forceBlockPayment = true;
                }
            }
        }
        catch (Exception error) { Warn("OnPay", error); }
#if BIE || (ANDROID && IL2CPP)
        if (accepted) ZhugeNetwork.NotifyHostDirty();
#endif
        if (!accepted)
        {
            if (player._floatingCurrency?.Count > 0) Refund(player);
            if (site.Kind == SiteKind.Workshop)
                PatchPlayer_HoldPurchase.OnZhugePaymentRejected(player, site.Payable);
        }
    }

    private static bool HasPendingPayment(Player player, PayableComponent payable, bool includeCancellation = false)
    {
        if (!IsLocalPlayer(player) || payable == null) return false;
        if (player._payState == Player.PayState.Completed) return player._completingPayable == payable;
        if (player.selectedPayable != payable) return false;
        return player._payState == Player.PayState.Transaction || (includeCancellation
            && (player._payState == Player.PayState.Holding
                || (player._payState == Player.PayState.Cancelling && player._floatingCurrency?.Count > 0)));
    }

    private static bool HasPendingPayment(Site site)
        => site?.Payable != null && (HasPendingPayment(_kingdom.playerOne, site.Payable)
            || HasPendingPayment(_kingdom.playerTwo, site.Payable));

    private static void ReleaseFinishedPayments()
    {
        if (VisitReceipt.Payer != 0 && !HasPendingPayment(_cottage)) VisitReceipt.Reset();
        if (_left != null && _left.Payer != 0 && !HasPendingPayment(_left)) ResetReceipt(_left);
        if (_right != null && _right.Payer != 0 && !HasPendingPayment(_right)) ResetReceipt(_right);
    }

    private static void Refund(Player player)
    {
        player.CancelTransaction();
        player.DropFloatingCurrency();
    }

    private static void BlockPayments()
    {
        if (_cottage?.Payable != null) _cottage.Payable.forceBlockPayment = true;
        if (_left?.Payable != null) _left.Payable.forceBlockPayment = true;
        if (_right?.Payable != null) _right.Payable.forceBlockPayment = true;
    }

    private static void ResetReceipt(Site site)
    {
        if (site == null) return;
        site.Payer = 0;
        site.ArmedPrice = 0;
        site.Settled = false;
    }

    private static void CancelPendingTransactions()
    {
        if (IsCurrentWorld())
        {
            CancelPending(_kingdom.playerOne);
            CancelPending(_kingdom.playerTwo);
        }
        VisitReceipt.Reset();
        ResetReceipt(_left);
        ResetReceipt(_right);
    }

    private static void CancelPending(Player player)
    {
        if (HasPendingPayment(player, _cottage?.Payable, includeCancellation: true)
            || HasPendingPayment(player, _left?.Payable, includeCancellation: true)
            || HasPendingPayment(player, _right?.Payable, includeCancellation: true))
            Refund(player);
    }

#if BIE || (ANDROID && IL2CPP)
    private static bool MatchesPayable(Site site, Payable payable)
        => site?.Payable != null && site.Payable == payable && site.Payable.isActiveAndEnabled;

    internal static bool IsZhugePayable(Payable payable)
        => payable != null && (MatchesPayable(_cottage, payable) || MatchesPayable(_left, payable)
            || MatchesPayable(_right, payable) || MatchesPayable(_clientCottage, payable) || MatchesPayable(_clientLeft, payable)
            || MatchesPayable(_clientRight, payable));

    internal static bool HostPaymentsPaused => !IsPlayingWorld(_game) || IslandSaveData.isSavingGame;

    internal static ZhugeSync.Snapshot CaptureHostStatus()
    {
        var flags = (ZhugeSync.Flags)0;
        if (!FeatureEnabled || _record == null || !IsCurrentWorld() || _game.currentLand != _land
            || _land is < 0 or > 64 || (_game.state != Game.State.Playing && !IsSuspendedState(_game)))
            return new(flags, 0, 0, 0, 8, 0, 0, 0, 0, 0, 0, ZhugeEastWindPolicy.TotalDuration, default);

        flags |= ZhugeSync.Flags.Active;
        if (_record.Unlocked) flags |= ZhugeSync.Flags.Unlocked;
        bool workshopUnlocked = _record.IsWorkshopUnlocked(_land);
        if (workshopUnlocked) flags |= ZhugeSync.Flags.WorkshopUnlocked;

        bool cottage = _cottage?.Root != null && _cottage.Root.activeInHierarchy;
        bool pavilion = _pavilion != null && _pavilion.activeInHierarchy;
        if (cottage) flags |= ZhugeSync.Flags.CottageActive;
        if (cottage && !_record.Unlocked && _cottage.Payable != null && !_cottage.Payable.forceBlockPayment)
            flags |= ZhugeSync.Flags.CottageCanPay;
        byte workshopCell = 8;
        if (pavilion)
        {
            flags |= ZhugeSync.Flags.PavilionActive;
            if (_right?.Payable != null && !_right.Payable.forceBlockPayment) flags |= ZhugeSync.Flags.WorkshopCanPay;
            var managers = Managers.Inst;
            if (managers?.director != null && managers.enemies != null && managers.world != null
                && TrySnapshot(managers, managers.world, _record.BiomeIndex, out var snap))
            {
                if (ZhugeEastWindRuntime.CanPray(in snap)) flags |= ZhugeSync.Flags.PrayerCanPay;
                if (ZhugeEastWindPolicy.PrayerCoolingDown(_record, _reign, snap.AbsGameHours))
                    flags |= ZhugeSync.Flags.PrayerCoolingDown;
                bool capacityFull = workshopUnlocked && !ZhugeMuNiuRuntime.CanPurchaseMuNiu(_kingdom, _layer, true);
                workshopCell = (byte)ZhugePavilionFrames.RightWorkshopCell(workshopUnlocked, capacityFull,
                    !snap.IsNight && ZhugePavilionFrames.DecorCell(_visualClock) == 3);
            }
        }

        var cottagePosition = cottage ? _cottage.Root.transform.position : Vector3.zero;
        var pavilionPosition = pavilion ? _pavilion.transform.position : Vector3.zero;
        byte cottageFrame = (byte)ZhugeCottageAnimation.CottageFrame(_record.Visits, _doorElapsed);
        return new(flags, (byte)_land, (byte)_record.Visits, cottageFrame, workshopCell,
            cottagePosition.x, cottagePosition.y, cottagePosition.z, pavilionPosition.x, pavilionPosition.y, pavilionPosition.z,
            ZhugeEastWindRuntime.Elapsed, default);
    }

    internal static ZhugeSync.KongmingPose CaptureHostPose()
    {
        if (_kongming == null || !_kongming.enabled || !_kongming.gameObject.activeInHierarchy
            || _actorFrame < 0 || !IsCurrentWorld())
            return default;
        var flags = ZhugeSync.PoseFlags.Present;
        if (!_kongming.flipX) flags |= ZhugeSync.PoseFlags.FacingRight;
        if (HostPaymentsPaused) flags |= ZhugeSync.PoseFlags.Paused;
        var position = _kongming.transform.position;
        return new(flags, (byte)Math.Clamp(_actorFrame, 0, 31), position.x, position.y, position.z);
    }

    internal static bool TryServeRemotePurchase(ZhugeSync.BuyKind kind, byte expectedPrice)
    {
        if (!NetworkBigBoss.IsOnline || !NetworkBigBoss.HasWorldAuth || !NetworkBigBoss.IsClientPresent
            || !NetworkBigBoss.HasClientCaughtUp || !FeatureEnabled || _record == null || !IsCurrentWorld()
            || _game.currentLand != _land || HostPaymentsPaused || (GlobalSaveData.loaded?.InChallenge ?? true))
            return false;

        if (kind is ZhugeSync.BuyKind.WorkshopUnlock or ZhugeSync.BuyKind.MuNiu)
            return TryServeWorkshopPurchase(kind, expectedPrice);

        Site site;
        switch (kind)
        {
            case ZhugeSync.BuyKind.CottageVisit when expectedPrice == ZhugeThreeVisitsReceipt.Price
                && !_record.Unlocked && _cottage?.Payable != null && _cottage.Payable.isActiveAndEnabled:
                site = _cottage;
                _record.Visits++;
                if (_record.Unlocked) _doorElapsed = 0f;
                break;
            case ZhugeSync.BuyKind.Prayer when expectedPrice == ZhugeStargazeAltar.Price
                && _record.Unlocked && _pavilion != null && _left?.Payable != null && _left.Payable.isActiveAndEnabled:
                site = _left;
                var managers = Managers.Inst;
                if (managers?.director == null || managers.enemies == null || managers.world == null) return false;
                if (!TrySnapshot(managers, managers.world, _record.BiomeIndex, out var snap)) return false;
                if (!ZhugeEastWindRuntime.TryPray(in snap, expectedPrice)) return false;
                break;
            default:
                return false;
        }

        ZhugeNetwork.NotifyHostDirty();
        // The committed visit or prayer owns the result, even if the indicator has retired.
        if (site.Kind == SiteKind.Prayer || _record.Unlocked)
            Cleanup(() => site.Payable.forceBlockPayment = true);
        return true;
    }

    private static bool TryServeWorkshopPurchase(ZhugeSync.BuyKind kind, byte expectedPrice)
    {
        if (!_record.Unlocked || _pavilion == null || !_pavilion.activeInHierarchy || !_pavilionX.HasValue
            || _right?.Payable == null || !_right.Payable.isActiveAndEnabled || _right.Payable.forceBlockPayment) return false;

        var managers = Managers.Inst;
        if (managers?.director == null || managers.enemies == null || managers.world == null) return false;
        if (!TrySnapshot(managers, managers.world, _record.BiomeIndex, out var snap)) return false;
        if (kind == ZhugeSync.BuyKind.WorkshopUnlock)
        {
            if (expectedPrice != WorkshopUnlockPrice || _record.IsWorkshopUnlocked(_land)
                || !_record.UnlockWorkshop(_land)) return false;
            var player = _kingdom?.playerOne;
            if (HasPendingPayment(player, _right.Payable, includeCancellation: true))
                Cleanup(() => Refund(player));
            ResetReceipt(_right);
            Cleanup(() => PatchPlayer_HoldPurchase.OnZhugePaymentRejected(player, _right.Payable));
            Cleanup(() => UpdateWorkshopPayment());
            Cleanup(() => ZhugeLiumaRuntime.Tick(in snap, _layer, _kingdom, true));
        }
        else
        {
            if (expectedPrice != MuNiuPrice || !_record.IsWorkshopUnlocked(_land)
                || !ZhugeMuNiuRuntime.CanPurchaseMuNiu(_kingdom, _layer, true)
                || !ZhugeMuNiuRuntime.TrySpawnToolAtPavilion(_layer, _right.Root, _pavilionX.Value,
                    snap.GroundTopY, _layer.position.z)) return false;
            Cleanup(() => UpdateWorkshopPayment());
        }
        ZhugeNetwork.NotifyHostDirty();
        return true;
    }

    private static void TickClient()
    {
        var managers = Managers.Inst;
        var game = managers?.game;
        var layer = managers?.world?.gameLayer;
        if (!ZhugeNetwork.ClientActive || ZhugeNetwork.ClientSnapshot is not { } snapshot || layer == null
            || !layer.gameObject.activeInHierarchy || game == null
            || (game.state != Game.State.Playing && game.state != Game.State.NetworkClientPlaying && !IsSuspendedState(game)))
        {
            if (_clientLayer != null || _pendingClientBuy != null) ClearClient("client-inactive");
            return;
        }

        _clientMode = true;
        if (_clientLayer != layer)
        {
            _clientLayer = layer;
            _clientReference = ZhugeVisuals.FindReferenceRenderer(layer);
        }
        bool playing = ZhugeNetwork.ClientPlaying && !snapshot.Has(ZhugeSync.Flags.Paused);
        float dt = playing ? Math.Min(Time.deltaTime, 0.25f) : 0f;
        _clientVisualClock += dt;
        if (_clientRevision != ZhugeNetwork.Sync.ClientRevision)
        {
            _clientRevision = ZhugeNetwork.Sync.ClientRevision;
            _clientWindElapsed = snapshot.EastWindElapsed;
        }
        else _clientWindElapsed = Math.Min(_clientWindElapsed + dt, ZhugeEastWindPolicy.TotalDuration);

        UpdateClientCottage(in snapshot);
        UpdateClientPavilion(in snapshot);
        UpdateClientPaymentGates();
        if (!playing) CancelClientFloatingPayment();
        UpdateClientKongming(ZhugeNetwork.Sync.ClientPose, dt);
        ZhugeMuNiuRuntime.TickClient(layer, _clientReference, ZhugeNetwork.Sync.ClientMuNiu, dt, playing);
        ZhugeLiumaRuntime.TickClient(layer, _clientReference, ZhugeNetwork.Sync.ClientLiuma, dt, playing);
        ZhugeEastWindRuntime.TickClient(layer, _clientReference, playing,
            snapshot.Has(ZhugeSync.Flags.DipperVisible) && ZhugeEastWindPolicy.ShowDipperFor(_clientWindElapsed),
            _clientWindElapsed, dt, ZhugeNetwork.Sync);
    }

    private static void UpdateClientCottage(in ZhugeSync.Snapshot snapshot)
    {
        bool pending = _pendingClientBuy?.Kind == ZhugeSync.BuyKind.CottageVisit;
        if (!snapshot.Has(ZhugeSync.Flags.CottageActive))
        {
            if (!pending) RetireClientSite(ref _clientCottage);
            return;
        }

        var position = new Vector3(snapshot.CottageX, snapshot.CottageY, snapshot.CottageZ);
        bool payment = pending || !snapshot.Has(ZhugeSync.Flags.Unlocked);
        if (_clientCottage?.Root == null || payment != (_clientCottage.Payable != null))
        {
            RetireClientSite(ref _clientCottage);
            var cottage = new Site { Kind = SiteKind.Cottage };
            try
            {
                CreateSite(cottage, "KEM_ZhugeCottage", _clientLayer, position, worldPosition: true,
                    withPayment: payment, mirror: true);
                cottage.Renderer = cottage.Root.AddComponent<SpriteRenderer>();
                ZhugeVisuals.ApplyAppearance(cottage.Renderer, _clientReference, 0);
                SetFrame(cottage, snapshot.CottageFrame);
                _clientCottage = cottage;
                cottage.Root.SetActive(true);
            }
            catch
            {
                _clientCottage = null;
                Retire(cottage);
                throw;
            }
        }
        ZhugeVisuals.SetPosition(_clientCottage.Root.transform, position);
        SetFrame(_clientCottage, snapshot.CottageFrame);
    }

    private static void UpdateClientPavilion(in ZhugeSync.Snapshot snapshot)
    {
        if (!snapshot.Has(ZhugeSync.Flags.PavilionActive))
        {
            if (_pendingClientBuy?.Kind is not (ZhugeSync.BuyKind.Prayer or ZhugeSync.BuyKind.WorkshopUnlock or ZhugeSync.BuyKind.MuNiu))
                RetireClientPavilion();
            return;
        }

        var position = new Vector3(snapshot.PavilionX, snapshot.PavilionY, snapshot.PavilionZ);
        if (_clientPavilion == null || _clientLeft?.Root == null || _clientRight?.Root == null)
        {
            RetireClientPavilion();
            if (Time.unscaledTime < _nextClientShopSearch) return;
            var reference = ZhugeVisuals.FindShopReferenceRenderer(_clientLayer);
            if (reference == null)
            {
                _nextClientShopSearch = Time.unscaledTime + 0.5f;
                return;
            }

            try
            {
                if (_clientReference == null) _clientReference = reference;
                _clientPavilion = CreatePavilionRoot(_clientLayer, reference, position,
                    out _clientDecor, out _clientLeftVisual, out _clientRightVisual);
                var blocker = _clientPavilion.AddComponent<PayableBlocker>();
                blocker.exclusionOffset = Vector2.zero;
                blocker.exclusionDistance = ZhugeAtlasContract.PavilionExclusionHalfWidth;
                var root = _clientPavilion.transform;
                _clientLeft = new Site { Kind = SiteKind.Prayer };
                CreateSite(_clientLeft, "KEM_ZhugePavilion_Left", root,
                    new Vector3(ZhugeAtlasContract.PavilionLeftSlotOffsetX, 0f, 0f), worldPosition: false,
                    withPayment: true, mirror: true);
                _clientRight = new Site { Kind = SiteKind.Workshop };
                CreateSite(_clientRight, "KEM_ZhugePavilion_Right", root,
                    new Vector3(ZhugeAtlasContract.PavilionRightSlotOffsetX, 0f, 0f), worldPosition: false,
                    withPayment: true, mirror: true);
                _clientLeft.Root.SetActive(true);
                _clientRight.Root.SetActive(true);
                _clientLighting = new CustomShopLighting("ZhugePavilion");
                _clientLighting.Attach(root, BiomeHolder.Inst?.BiomeIndex ?? -1);
                _clientPavilion.SetActive(true);
            }
            catch
            {
                RetireClientPavilion();
                throw;
            }
        }

        ZhugeVisuals.SetPosition(_clientPavilion.transform, position);
        SetPavilionFrame(_clientDecor, ZhugePavilionFrames.DecorCell(_clientVisualClock));
        SetPavilionFrame(_clientLeftVisual, ZhugePavilionFrames.LeftAltarCell(snapshot.Has(ZhugeSync.Flags.PrayerCanPay),
            snapshot.Has(ZhugeSync.Flags.PrayerEngaged), snapshot.Has(ZhugeSync.Flags.PrayerCoolingDown), _clientVisualClock));
        SetPavilionFrame(_clientRightVisual, snapshot.RightWorkshopCell);
        RefreshClientWorkshopPrice(in snapshot);
        _clientLighting.Tick(true);
    }

    private static void RefreshClientWorkshopPrice(in ZhugeSync.Snapshot snapshot)
    {
        var payable = _clientRight?.Payable;
        if (payable == null || _pendingClientBuy?.Kind is ZhugeSync.BuyKind.WorkshopUnlock or ZhugeSync.BuyKind.MuNiu) return;
        var player = Managers.Inst?.kingdom?.playerTwo;
        if (IsClientPlayer(player) && (player._payState == Player.PayState.Completed
            ? player._completingPayable == payable
            : player._payState == Player.PayState.Transaction && player.selectedPayable == payable)) return;

        int price = snapshot.Has(ZhugeSync.Flags.WorkshopUnlocked) ? MuNiuPrice : WorkshopUnlockPrice;
        if (payable.Price != price)
        {
            if (IsClientPlayer(player)) CancelWorkshopHold(player, payable);
            payable.Price = price;
            DeselectIfIdle(player, payable);
        }
    }

    private static void UpdateClientKongming(ZhugeSync.KongmingPose pose, float dt)
    {
        if (!pose.Has(ZhugeSync.PoseFlags.Present))
        {
            if (_clientKongming != null) ZhugeVisuals.SetEnabled(_clientKongming, false);
            return;
        }
        if (_clientKongming == null)
        {
            var root = new GameObject("KEM_ZhugeKongming");
            root.transform.SetParent(_clientLayer, false);
            _clientKongming = root.AddComponent<SpriteRenderer>();
            ZhugeVisuals.ApplyAppearance(_clientKongming, _clientReference, 0);
            _clientKongming.sortingOrder = 0;
            ZhugeVisuals.SetEnabled(_clientKongming, false);
            _clientActorFrame = -1;
        }

        var transform = _clientKongming.transform;
        var target = new Vector3(pose.X, pose.Y, pose.Z);
        var current = transform.position;
        if (!_clientKongming.enabled || (current - target).sqrMagnitude > 2.25f * 2.25f)
            ZhugeVisuals.SetPosition(transform, target);
        else if (dt > 0f && !pose.Has(ZhugeSync.PoseFlags.Paused))
            ZhugeVisuals.SetPosition(transform, Vector3.Lerp(current, target, Mathf.Min(1f, 12f * dt)));
        if (_clientActorFrame != pose.Frame)
        {
            _clientKongming.sprite = ZhugeVisuals.Kongming(pose.Frame);
            _clientActorFrame = pose.Frame;
        }
        ZhugeVisuals.SetFlipX(_clientKongming, !pose.Has(ZhugeSync.PoseFlags.FacingRight));
        ZhugeVisuals.SetEnabled(_clientKongming, true);
    }

    private static bool IsClientPlayer(Player player)
        => player != null && player.hasLocalAuthority && player.playerId == ZhugeSync.PlayerOne;

    private static bool CanClientBuy(ZhugeSync.BuyKind kind)
        => !_clearing && _pendingClientBuy == null && ZhugeNetwork.ClientActive && ZhugeNetwork.ClientPlaying
            && _clientLayer != null && Managers.Inst?.world?.gameLayer == _clientLayer
            && ZhugeNetwork.ClientSnapshot?.CanPay(kind) == true;

    private static ZhugeSync.BuyKind ClientBuyKind(Site site) => site.Kind switch
    {
        SiteKind.Cottage => ZhugeSync.BuyKind.CottageVisit,
        SiteKind.Prayer => ZhugeSync.BuyKind.Prayer,
        _ => ZhugeNetwork.ClientSnapshot?.Has(ZhugeSync.Flags.WorkshopUnlocked) == true
            ? ZhugeSync.BuyKind.MuNiu : ZhugeSync.BuyKind.WorkshopUnlock,
    };

    private static int ClientBuyPrice(ZhugeSync.BuyKind kind) => kind switch
    {
        ZhugeSync.BuyKind.CottageVisit => ZhugeThreeVisitsReceipt.Price,
        ZhugeSync.BuyKind.Prayer => ZhugeStargazeAltar.Price,
        ZhugeSync.BuyKind.WorkshopUnlock => WorkshopUnlockPrice,
        ZhugeSync.BuyKind.MuNiu => MuNiuPrice,
        _ => 0,
    };

    private static bool CanClientPay(Site site, Player player)
    {
        if (site?.Payable == null || (site != _clientCottage && site != _clientLeft && site != _clientRight)
            || !IsClientPlayer(player)) return false;
        var kind = ClientBuyKind(site);
        return CanClientBuy(kind) && site.Payable.Price == ClientBuyPrice(kind)
            && (player._payState != Player.PayState.Completed || (player._completingPayable == site.Payable
                && player._floatingCurrency?.Count == site.Payable.Price));
    }

    private static void UpdateClientPaymentGates()
    {
        if (_clientCottage?.Payable != null)
            _clientCottage.Payable.forceBlockPayment = !CanClientBuy(ZhugeSync.BuyKind.CottageVisit);
        if (_clientLeft?.Payable != null)
            _clientLeft.Payable.forceBlockPayment = !CanClientBuy(ZhugeSync.BuyKind.Prayer);
        if (_clientRight?.Payable != null)
        {
            var kind = ClientBuyKind(_clientRight);
            _clientRight.Payable.forceBlockPayment = !CanClientBuy(kind) || _clientRight.Payable.Price != ClientBuyPrice(kind);
        }
    }

    internal static void BeginClientPurchase(Payable payable)
    {
        if (!ZhugeNetwork.IsOnlineClient || payable == null) return;
        var site = MatchesPayable(_clientCottage, payable) ? _clientCottage
            : MatchesPayable(_clientLeft, payable) ? _clientLeft
            : MatchesPayable(_clientRight, payable) ? _clientRight : null;
        if (site == null) return;
        Player player = null;
        try
        {
            player = payable.interactingPlayer;
            if (!IsClientPlayer(player)) player = Managers.Inst?.kingdom?.playerTwo;
            if (!IsClientPlayer(player) || player._completingPayable != payable
                || player._payState != Player.PayState.Completed || TryHoldClientCurrency(site, player)) return;
        }
        catch (Exception error) { Warn("ClientPay", error); }

        if (IsClientPlayer(player) && player._completingPayable == payable && player._floatingCurrency?.Count > 0)
            Cleanup(() => Refund(player));
    }

    private static bool TryHoldClientCurrency(Site site, Player player)
    {
        if (!CanClientPay(site, player)) return false;
        var kind = ClientBuyKind(site);
        int price = ClientBuyPrice(kind);
        var currency = kind == ZhugeSync.BuyKind.CottageVisit ? CurrencyType.Gems : CurrencyType.Coins;
        var floating = player._floatingCurrency;
        if (site.Payable.Price != price || site.Payable.Currency != currency || floating == null || floating.Count != price) return false;

        var items = new DroppableCurrency[price];
        for (int i = 0; i < price; i++)
        {
#if MONO
            var item = floating[i] as DroppableCurrency;
#else
            var item = floating[i]?.TryCast<DroppableCurrency>();
#endif
            if (item == null || item.CurrencyType != currency) return false;
            items[i] = item;
        }

        var pending = new ClientPurchase
        {
            Kind = kind, Currency = currency, Player = player, Wallet = player.wallet, Layer = _clientLayer, Items = items,
        };
        if (!ZhugeNetwork.TryBeginClientBuy(kind, (byte)price, out pending.RequestId)) return false;
        try { floating.Clear(); }
        catch
        {
            ZhugeNetwork.CancelClientBuy();
            throw;
        }
        _pendingClientBuy = pending;
        UpdateClientPaymentGates();
        return true;
    }

    internal static void ApplyClientBuyOutcome(ZhugeSync.BuyStatus status, uint reqId)
    {
        var pending = _pendingClientBuy;
        if (pending == null || pending.RequestId != reqId) return;
        _pendingClientBuy = null;
        if (status == ZhugeSync.BuyStatus.Approved)
        {
            foreach (var item in pending.Items)
                if (item != null) Cleanup(() => item.PayableTransactionComplete());
            return;
        }

        bool sameLayer = pending.Layer != null && pending.Layer.gameObject.activeInHierarchy
            && Managers.Inst?.world?.gameLayer == pending.Layer;
        int missing = 0;
        foreach (var item in pending.Items)
        {
            if (item != null && sameLayer) Cleanup(() => item.DropFromIndicator());
            else missing++;
        }
        if (missing > 0)
        {
            var wallet = pending.Wallet != null ? pending.Wallet : pending.Player?.wallet;
            if (wallet != null) wallet.AddCurrency(pending.Currency, missing);
        }
    }

    private static void CancelClientFloatingPayment(Payable only = null)
    {
        var player = Managers.Inst?.kingdom?.playerTwo;
        if (!IsClientPlayer(player) || !(player._floatingCurrency?.Count > 0)) return;
        var target = player._payState == Player.PayState.Completed ? player._completingPayable : player.selectedPayable;
        if (target != null && (only != null ? target == only
                : MatchesPayable(_clientCottage, target) || MatchesPayable(_clientLeft, target)
                    || MatchesPayable(_clientRight, target))) Refund(player);
    }

    private static void RetireClientSite(ref Site site)
    {
        if (site?.Payable != null)
        {
            var payable = site.Payable;
            Cleanup(() => CancelClientFloatingPayment(payable));
        }
        Retire(site);
        site = null;
    }

    private static void RetireClientPavilion()
    {
        Cleanup(() => _clientLighting?.Dispose());
        _clientLighting = null;
        RetireClientSite(ref _clientLeft);
        RetireClientSite(ref _clientRight);
        var pavilion = _clientPavilion;
        _clientPavilion = null;
        _clientDecor = _clientLeftVisual = _clientRightVisual = null;
        Cleanup(() => DestroyClientVisual(pavilion));
    }

    private static void DestroyClientVisual(GameObject root)
    {
        if (root == null) return;
        root.SetActive(false);
        Object.Destroy(root);
    }

    internal static void ClearClient(string reason)
    {
        if (!_clientMode && _clientLayer == null && _pendingClientBuy == null) return;
        Cleanup(ZhugeNetwork.CancelClientBuy);
        RetireClientSite(ref _clientCottage);
        RetireClientPavilion();
        Cleanup(() => { if (_clientKongming != null) DestroyClientVisual(_clientKongming.gameObject); });
        Cleanup(ZhugeEastWindRuntime.ClearClientVisuals);
        Cleanup(ZhugeMuNiuRuntime.ClearClient);
        Cleanup(ZhugeLiumaRuntime.ClearClient);
        _clientMode = false;
        _clientLayer = null;
        _clientKongming = _clientReference = null;
        _clientActorFrame = -1;
        _clientRevision = 0;
        _clientVisualClock = _clientWindElapsed = _nextClientShopSearch = 0f;
    }
#endif

    private static bool IsCurrentWorld()
    {
        var managers = Managers.Inst;
        return _layer != null && _layer.gameObject.activeInHierarchy && _kingdom != null
            && managers?.kingdom == _kingdom && managers.game == _game && managers.world?.gameLayer == _layer;
    }

    internal static void PrepareBeforeIslandSave()
    {
        if (!NetworkBigBoss.HasWorldAuth || !IsCurrentWorld()) return;
        ZhugeMuNiuRuntime.SaveIslandSnapshot(_record, _land);
        BlockPayments();
        CancelPendingTransactions();
        if (!WorldBoundsCompat.TryGetStrictBounds(out float minX, out float maxX)) minX = maxX = 0f;
        ZhugeLiumaRuntime.FlushAllCargoToGroundForSave(_layer, _kingdom, minX, maxX);
    }

    internal static void Clear(string reason, bool releaseOnDisable = false)
    {
        if (_clearing) return;
        _clearing = true;
        try
        {
            Cleanup(BlockPayments);
            Cleanup(CancelPendingTransactions);
#if BIE || (ANDROID && IL2CPP)
            Cleanup(() => ClearClient(reason));
            ZhugeNetwork.NotifyHostDirty();
#endif
            Retire(_cottage);
            RetirePavilion();
            Cleanup(() => { if (_kongming != null) Object.Destroy(_kongming.gameObject); });
            Cleanup(ZhugeEastWindRuntime.Reset);
            bool flushLiuma = releaseOnDisable || reason == "context-inactive" || reason == "world-changed";
            Cleanup(() => ZhugeLiumaRuntime.Clear(reason, flushOnDisable: flushLiuma));
            Cleanup(() => ZhugeMuNiuRuntime.Clear(reason, unlinkOnDisable: releaseOnDisable));
        }
        finally
        {
            _cottage = null;
            _kongming = _reference = _pavilionReference = _kongmingReference = null;
            _game = null;
            _kingdom = null;
            _layer = null;
            _record = null;
            _actor = null;
            _pavilionX = null;
            _lastPavilionLogKey = null;
            _lastCottageLogKey = null;
            _nextCottageSiteCheck = 0f;
            _land = _reign = _actorFrame = -1;
            _visualClock = _nextPavilionSiteCheck = 0f;
            _doorElapsed = -1f;
            VisitReceipt.Reset();
            _inMenu = _clearing = false;
        }
    }

    private static void RetirePavilion()
    {
        Cleanup(() => _lighting?.Dispose());
        _lighting = null;
        Retire(_left);
        Retire(_right);
        _left = _right = null;
        Cleanup(() =>
        {
            if (_pavilion == null) return;
            _pavilion.SetActive(false);
            Object.Destroy(_pavilion);
        });
        _pavilion = null;
        _pavilionReference = null;
        _decor = _leftVisual = _rightVisual = null;
#if BIE || (ANDROID && IL2CPP)
        ZhugeNetwork.NotifyHostDirty();
#endif
    }

    private static void Retire(Site site)
    {
        if (site == null) return;
        Cleanup(() =>
        {
            if (site.Payable == null || site.OnStarted == null) return;
#if MONO
            site.Payable.OnTransactionStartedCallback -= site.OnStarted;
#else
            site.Payable.remove_OnTransactionStartedCallback(site.OnStarted);
#endif
        });
        Cleanup(() =>
        {
            if (site.Postbox == null || ReferenceEquals(site.Root, null)
                || !site.Postbox.MasterSemiCRPCHLookup.TryGetValue(site.Root, out var header) || header == null
                || (site.Header != null && header.Pointer != site.Header.Pointer)) return;
            if (site.Postbox.SemiStaticObjects.TryGetValue(header.NetID, out var indexed)
                && indexed != null && indexed.Pointer == header.Pointer)
                site.Postbox.DeregisterObject(site.Root, header.NetID, CRPCType.SemiStatic);
            else
                site.Postbox.MasterSemiCRPCHLookup.Remove(site.Root);
        });
        Cleanup(() =>
        {
            if (site.Root == null) return;
            site.Root.SetActive(false);
            Object.Destroy(site.Root);
        });
    }

    private static void Cleanup(Action action)
    {
        try { action(); }
        catch (Exception error) { Warn("Cleanup", error); }
    }

    private static void Warn(string stage, Exception error)
    {
        if (!Faults.TryBeginLog(stage, error)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[Zhuge] " + ZhugeDiagnostics.FormatException(stage, error)); }
        catch (Exception) { }
    }
}

#if MONO
public sealed class ZhugePayableOwner : MonoBehaviour, IPayableComponentOwner
#else
public sealed class ZhugePayableOwner : MonoBehaviour
#endif
{
#if IL2CPP
    public ZhugePayableOwner(IntPtr pointer) : base(pointer) { }
#endif

    public PayAction OnPay => ZhugeRuntime.PayCallback(this.Pointer);
    public bool CanPay(Player player) => ZhugeRuntime.CanPay(this.Pointer, player);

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
#endif
