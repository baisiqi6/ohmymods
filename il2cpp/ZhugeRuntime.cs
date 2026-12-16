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
    internal static int MapVisitCount => _record?.Visits ?? 0;
    private static ZhugeKongmingActorState _actor;
    private static Site _cottage, _left, _right;
    private static GameObject _pavilion;
    private static SpriteRenderer _decor, _leftVisual, _rightVisual;
    private static CustomShopLighting _lighting;
    private static int _land = -1, _reign = -1, _actorFrame = -1;
    private static float? _pavilionX;
    private static float _pavilionExclusionHalfWidth = ZhugeAtlasContract.PavilionExclusionHalfWidth;
    private static string _lastPavilionLogKey;
    private static float _visualClock, _doorElapsed = -1f, _nextPavilionSiteCheck;
    private static bool _inMenu, _clearing, _warned;

    internal static bool FeatureEnabled => ModConfig.Enabled != null && ModConfig.Enabled.Value
        && ModConfig.ZhugeKongmingEnabled != null && ModConfig.ZhugeKongmingEnabled.Value;

    internal static bool IsMuNiuActive
    {
        get
        {
            try
            {
                if (!FeatureEnabled || NetworkBigBoss.IsOnline || !NetworkBigBoss.HasWorldAuth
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
        try
        {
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
            bool playable = game != null && (game.state == Game.State.Playing || game.state == Game.State.Menu)
                && world != null && layer != null && layer.gameObject.activeInHierarchy
                && kingdom != null && managers.director != null && managers.enemies != null
                && !NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth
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

            if (game.state == Game.State.Menu)
            {
                BlockPayments();
                if (!_inMenu)
                {
                    _inMenu = true;
                    CancelPendingTransactions();
                }
                return;
            }

            _inMenu = false;
            var snap = Snapshot(managers, world, biome);
            if (!snap.IsPlaying || snap.IsSaving)
            {
                BlockPayments();
                return;
            }

            ReleaseFinishedPayments();
            UpdateCottage(in snap, managers.payables);
            if (!record.Unlocked) return;

            bool workshopUnlocked = record.IsWorkshopUnlocked(_land);
            ZhugeEastWindRuntime.Tick(in snap);
            ZhugeMuNiuRuntime.Tick(in snap, layer, kingdom, record);
            ZhugeLiumaRuntime.Tick(in snap, layer, kingdom, record.Unlocked && workshopUnlocked);
            if (!WithdrawPavilionIfOutsideTown())
                EnsurePavilion(in snap, managers.payables);
            UpdatePavilion(in snap);
            UpdateKongming(in snap);
            _visualClock += snap.DeltaTime;
            if (_doorElapsed >= 0f && _doorElapsed < ZhugeCottageAnimation.ExitEndSeconds)
                _doorElapsed = Math.Min(_doorElapsed + snap.DeltaTime, ZhugeCottageAnimation.ExitEndSeconds);
        }
        catch (Exception error) { Warn(error); }
    }

    private static ZhugeWorldTimeSnapshot Snapshot(Managers managers, World world, int biome)
    {
        var director = managers.director;
        var bounds = world.worldBoundsStrict;
#if KTC_GAME_248 || KTC_GAME_250 || MONO
        float dayStart = director.DayStart, dayEnd = director.DayEnd;
#else
        float dayStart = director.dayStart, dayEnd = director.dayEnd;
#endif
        return new ZhugeWorldTimeSnapshot(true, _game.state == Game.State.Playing && Time.timeScale > 0f,
            IslandSaveData.isSavingGame, false, true, false, _land, biome, director.IsDaytime, director.IsNight,
            managers.enemies.isRedMoon, world.IsWinter, director.currentTime, dayStart, dayEnd, director.TotalDaysInReign,
            _kingdom.campfirePosition, bounds.left, bounds.right, World.GroundLevelHeight,
            _reference != null ? _reference.transform.position.z : _layer.position.z, Time.deltaTime);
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
            float x;
            if (_record.CottageLand == _land && _record.CottageX is float savedX
                && (unlocked || (savedX >= snap.GroundMinX && savedX <= snap.GroundMaxX)))
                x = savedX;
            else if (payables == null || !TryPlaceCottage(in snap, payables, unlocked, out x))
                return;

            if (!unlocked && NetworkPostbox.Instance == null) return;
            _cottage = new Site { Kind = SiteKind.Cottage };
            try
            {
                CreateSite(_cottage, "KEM_ZhugeCottage", _layer, new Vector3(x, snap.GroundTopY, snap.LayerZ),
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
        }
        SetFrame(_cottage, frame);
        if (_cottage.Payable != null) _cottage.Payable.forceBlockPayment = unlocked;

        // Allocate the placement predicate only when the cottage needs a new location.
        static bool TryPlaceCottage(in ZhugeWorldTimeSnapshot time, PayableManager manager, bool isUnlocked, out float x)
            => ZhugeCottagePlacementPlanner.TryPlaceCottage(_land, isUnlocked, time.CampfireX,
                time.GroundMinX, time.GroundMaxX, CollectPlacementRanges(manager, ignoreNonBlockingPayables: false),
                (center, width) => ZhugeCottagePlacementPlanner.OverlapsPayables(manager, center, width), out x);
    }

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
            _pavilionExclusionHalfWidth = ZhugeAtlasContract.PavilionExclusionHalfWidth;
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
            var all = payables.AllPayables;
            for (int i = 0; all != null && i < all.Length; i++)
            {
                var payable = all[i];
                if (payable != null && payable.isActiveAndEnabled && payable.transform.IsChildOf(_layer)
                    && IsNativeShop(payable)) shops.Add(payable.transform.position.x);
            }
            if (_cottage?.Root != null && _cottage.Payable == null)
            {
                float x = _cottage.Root.transform.position.x;
                ranges.Add(new ZhugePlacementRange(x - 1.625f, x + 1.625f));
            }
            var portals = _kingdom.AllPortals;
            if (portals != null)
                foreach (var portal in portals)
                    if (portal != null && portal.gameObject.activeInHierarchy && portal.transform.IsChildOf(_layer))
                    {
                        float x = portal.transform.position.x;
                        ranges.Add(new ZhugePlacementRange(x - 2f, x + 2f));
                    }
            if (!ZhugeCottagePlacementPlanner.TryPlacePavilion(_land, true, snap.CampfireX, snap.GroundMinX,
                snap.GroundMaxX, townLeft, townRight, shops, ranges,
                (center, width) => ZhugeCottagePlacementPlanner.OverlapsPayables(payables, center, width),
                out float xPlaced, out float placedHalfWidth))
            {
                _nextPavilionSiteCheck = Time.unscaledTime + 0.5f;
                if (PavilionLogChanged("no-town-space"))
                    LogPavilion($"skipped reason=no-town-space town=[{townLeft:F2},{townRight:F2}] span={townRight.Value - townLeft.Value:F2}");
                return;
            }
            _pavilionX = xPlaced;
            _pavilionExclusionHalfWidth = placedHalfWidth;
        }

        try
        {
            _pavilionReference = shopRef;
            if (_reference == null) _reference = shopRef;
            _pavilion = new GameObject("KEM_ZhugePavilion");
            _pavilion.SetActive(false);
            var root = _pavilion.transform;
            root.SetParent(_layer, false);
            ZhugeVisuals.SetPosition(root, new Vector3(_pavilionX.Value, snap.GroundTopY, shopRef.transform.position.z));
            CreatePavilionLayer(root, "Rear", shopRef, ZhugeAtlasContract.PavilionRearLocalZ, ZhugePavilionFrames.RearCell);
            _decor = CreatePavilionLayer(root, "Decor", shopRef, ZhugeAtlasContract.PavilionDecorLocalZ, 2);
            _leftVisual = CreatePavilionLayer(root, "LeftVisual", shopRef, ZhugeAtlasContract.PavilionLeftLocalZ, 4);
            _rightVisual = CreatePavilionLayer(root, "RightVisual", shopRef, ZhugeAtlasContract.PavilionRightLocalZ, 8);
            CreatePavilionLayer(root, "Front", shopRef, ZhugeAtlasContract.PavilionFrontLocalZ, ZhugePavilionFrames.FrontCell);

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
        }
        catch
        {
            RetirePavilion();
            throw;
        }
        if (PavilionLogChanged("ready"))
            LogPavilion($"ready x={_pavilionX:F2} town=[{townLeft:F2},{townRight:F2}] halfWidth={_pavilionExclusionHalfWidth:0.0####}");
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

    private static bool WithdrawPavilionIfOutsideTown()
    {
        if (_pavilion == null || !_pavilionX.HasValue) return false;
        float now = Time.unscaledTime;
        if (now < _nextPavilionSiteCheck) return false;
        _nextPavilionSiteCheck = now + 0.5f;

        float? left = FindPavilionRetentionWallX(Side.Left), right = FindPavilionRetentionWallX(Side.Right);
        if (ZhugeCottagePlacementPlanner.PavilionInsideTown(left, right, _pavilionX.Value)) return false;

        var prayer = _left?.Payable;
        var workshop = _right?.Payable;
        if (prayer != null) prayer.forceBlockPayment = true;
        if (workshop != null) workshop.forceBlockPayment = true;
        CancelPavilionPayment(_kingdom.playerOne);
        CancelPavilionPayment(_kingdom.playerTwo);
        RetirePavilion();
        float withdrawnX = _pavilionX.Value;
        _pavilionX = null;
        _pavilionExclusionHalfWidth = ZhugeAtlasContract.PavilionExclusionHalfWidth;
        _actor = null;
        if (PavilionLogChanged("withdrawn"))
            LogPavilion($"withdrawn reason=outside-town x={withdrawnX:F2} town=[{FormatPavilionWall(left)},{FormatPavilionWall(right)}]");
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
        if (_right.Payable.Price != price) _right.Payable.Price = price;
        _right.Payable.forceBlockPayment = full;
        if (full)
        {
            PatchPlayer_HoldPurchase.OnZhugePaymentRejected(_kingdom.playerOne, _right.Payable);
            PatchPlayer_HoldPurchase.OnZhugePaymentRejected(_kingdom.playerTwo, _right.Payable);
        }
        return full;
    }

    internal static bool IsCurrentPavilionMuNiuShop(Payable payable)
        => payable != null && _right?.Payable != null && _right.Payable == payable && _right.Payable.isActiveAndEnabled
            && _record?.IsWorkshopUnlocked(_land) == true && FeatureEnabled;

    private static bool IsIgnoredPlacementPayable(Payable payable)
    {
#if MONO
        return payable is Steed or PayablePlayer or Merchant or PayableBush;
#else
        return payable.TryCast<Steed>() != null || payable.TryCast<PayablePlayer>() != null
            || payable.TryCast<Merchant>() != null || payable.TryCast<PayableBush>() != null;
#endif
    }

    private static List<ZhugePlacementRange> CollectPlacementRanges(PayableManager payables, bool ignoreNonBlockingPayables = true)
    {
        var ranges = new List<ZhugePlacementRange>();
        var all = payables.AllPayables;
        for (int i = 0; all != null && i < all.Length; i++)
        {
            var payable = all[i];
            if (payable == null || !payable.isActiveAndEnabled || !payable.transform.IsChildOf(_layer)) continue;
            float distance = payable.payablePlacementExclusionDistance;
            if (distance <= 0f || (ignoreNonBlockingPayables && IsIgnoredPlacementPayable(payable))) continue;
            float x = payable.PayableExclusionPoint();
            ranges.Add(new ZhugePlacementRange(x - distance, x + distance));
        }
        var blockers = payables._allBlockers;
        for (int i = 0; blockers != null && i < blockers.Count; i++)
        {
            var blocker = blockers[i];
            if (blocker == null || !blocker.isActiveAndEnabled || !blocker.transform.IsChildOf(_layer)) continue;
            float x = blocker.GetExclusionPoint(), distance = blocker.exclusionDistance;
            ranges.Add(new ZhugePlacementRange(x - distance, x + distance));
        }
        return ranges;
    }

    private static void CreateSite(Site site, string name, Transform parent, Vector3 position,
        bool worldPosition, bool withPayment)
    {
        site.Root = new GameObject(name);
        site.Root.SetActive(false);
        site.Root.transform.SetParent(parent, false);
        if (worldPosition) ZhugeVisuals.SetPosition(site.Root.transform, position);
        else site.Root.transform.localPosition = position;
        if (!withPayment) return;

        RegisterOwner();
        site.Root.AddComponent<CRPCStamp>();
        site.Owner = site.Root.AddComponent<ZhugePayableOwner>();
        site.OnPay = (PayAction)((Player player) => OnPay(site, player));
        site.OnStarted = (PayAction)((Player player) => OnStarted(site, player));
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
            SiteKind.Prayer => _pavilionExclusionHalfWidth,
            _ => 0f,
        };
#if MONO
        payable.OnTransactionStartedCallback += site.OnStarted;
#else
        payable.add_OnTransactionStartedCallback(site.OnStarted);
#endif
        if (owner.OnPay == null || owner.CanPay(null) || owner.IsLocked(null, out LockIndicator.LockReason reason)
            || reason != LockIndicator.LockReason.NotLocked)
            throw new InvalidOperationException("Zhuge payment owner interface mismatch");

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
        catch (Exception error) { Warn(error); return false; }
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
            && !IslandSaveData.isSavingGame && !NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth
            && !(GlobalSaveData.loaded?.InChallenge ?? true) && _game.currentLand == _land && IsCurrentWorld();

    private static bool IsLocalPlayer(Player player)
        => player != null && player.hasLocalAuthority && _kingdom != null
            && (player == _kingdom.playerOne || player == _kingdom.playerTwo);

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
                if (site.Payer == payer && canPay && paid == site.ArmedPrice && paid == ExpectedPrice(site, player))
                {
                    var managers = Managers.Inst;
                    var snap = Snapshot(managers, managers.world, _record.BiomeIndex);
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
                            snap.GroundTopY, _pavilion != null ? _pavilion.transform.position.z : snap.LayerZ);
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
        catch (Exception error) { Warn(error); }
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

    private static bool IsCurrentWorld()
    {
        var managers = Managers.Inst;
        return _layer != null && _layer.gameObject.activeInHierarchy && _kingdom != null
            && managers?.kingdom == _kingdom && managers.game == _game && managers.world?.gameLayer == _layer;
    }

    internal static void PrepareBeforeIslandSave()
    {
        if (IsCurrentWorld()) ZhugeMuNiuRuntime.SaveIslandSnapshot(_record, _land);
        BlockPayments();
        CancelPendingTransactions();
        if (!IsCurrentWorld()) return;
        var bounds = Managers.Inst.world.worldBoundsStrict;
        ZhugeLiumaRuntime.FlushAllCargoToGroundForSave(_layer, _kingdom, bounds.left, bounds.right);
    }

    internal static void Clear(string reason, bool releaseOnDisable = false)
    {
        if (_clearing) return;
        _clearing = true;
        try
        {
            Cleanup(BlockPayments);
            Cleanup(CancelPendingTransactions);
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
            _pavilionExclusionHalfWidth = ZhugeAtlasContract.PavilionExclusionHalfWidth;
            _lastPavilionLogKey = null;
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
        catch (Exception error) { Warn(error); }
    }

    private static void Warn(Exception error)
    {
        if (_warned) return;
        _warned = true;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[Zhuge] " + error.Message); }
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
