#if !ZHUGE_CORE_ONLY
using System;
using System.Collections.Generic;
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
    private sealed class Site
    {
        internal bool IsAltar;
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
    private static ZhugeCampaignRecord _record;
    internal static int MapVisitCount => _record?.Visits ?? 0;
    private static ZhugeKongmingActorState _actor;
    private static Site _cottage, _altar;
    private static int _land = -1, _reign = -1, _actorFrame = -1;
    private static float? _altarX;
    private static float _visualClock, _doorElapsed = -1f;
    private static long _prayerPayer;
    private static bool _prayerSettled, _inMenu, _clearing, _warned;

    internal static bool FeatureEnabled => ModConfig.Enabled != null && ModConfig.Enabled.Value
        && ModConfig.ZhugeKongmingEnabled != null && ModConfig.ZhugeKongmingEnabled.Value;

    internal static bool IsMuNiuActive
    {
        get
        {
            try
            {
                return FeatureEnabled && !NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth
                    && !(GlobalSaveData.loaded?.InChallenge ?? true)
                    && ZhugePersistence.TryGetCurrentLiveRecord(out var record, out _, out _, out _)
                    && record.Unlocked;
            }
            catch { return false; }
        }
    }

    internal static void Install()
    {
        ZhugePersistence.OnBeforeIslandSave = PrepareBeforeIslandSave;
        RegisterOwner();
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

            EnsureAltar(in snap, managers.payables);
            ZhugeEastWindRuntime.Tick(in snap);
            ZhugeLiumaRuntime.Tick(in snap, layer, kingdom, true);
            ZhugeMuNiuRuntime.Tick(in snap, layer, kingdom, true);
            UpdateKongming(in snap);
            if (_altar?.Payable != null)
            {
                _altar.Payable.forceBlockPayment = !ZhugeEastWindRuntime.CanPray(in snap) || snap.IsSaving;
                SetFrame(_altar, ZhugeEastWindRuntime.AltarFrame(in snap, _visualClock));
            }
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
            _cottage = CreateSite(in snap, x, frame, isAltar: false, withPayment: !unlocked);
            _record.CottageLand = _land;
            _record.CottageX = x;
        }
        SetFrame(_cottage, frame);
        if (_cottage.Payable != null) _cottage.Payable.forceBlockPayment = unlocked;

        // Allocate the placement predicate only when the cottage needs a new location.
        static bool TryPlaceCottage(in ZhugeWorldTimeSnapshot time, PayableManager manager, bool isUnlocked, out float x)
            => ZhugeCottagePlacementPlanner.TryPlaceCottage(_land, isUnlocked, time.CampfireX,
                time.GroundMinX, time.GroundMaxX, CollectPlacementRanges(manager),
                (center, width) => ZhugeCottagePlacementPlanner.OverlapsPayables(manager, center, width), out x);
    }

    private static void EnsureAltar(in ZhugeWorldTimeSnapshot snap, PayableManager payables)
    {
        if (_altar != null)
        {
            if (_altar.Root != null) return;
            Retire(_altar);
            _altar = null;
        }
        if (payables == null || NetworkPostbox.Instance == null) return;
        if (!_altarX.HasValue)
        {
            var ranges = CollectPlacementRanges(payables);
            if (_cottage?.Root != null && _cottage.Payable == null)
            {
                float cottageX = _cottage.Root.transform.position.x;
                ranges.Add(new ZhugePlacementRange(cottageX - 1.625f, cottageX + 1.625f));
            }
            if (!ZhugeCottagePlacementPlanner.TryPlaceAltar(_land, true, snap.CampfireX, snap.GroundMinX,
                snap.GroundMaxX, FindShopX(payables, "KEM_HeroShop"), FindShopX(payables, "KEM_MusketeerShop"),
                FindShopX(payables, "KEM_HeavyShieldShop"), ranges,
                (center, width) => ZhugeCottagePlacementPlanner.OverlapsPayables(payables, center, width), out float x))
                return;
            _altarX = x;
        }
        _altar = CreateSite(in snap, _altarX.Value, 0, isAltar: true, withPayment: true);
    }

    private static List<ZhugePlacementRange> CollectPlacementRanges(PayableManager payables)
    {
        var ranges = new List<ZhugePlacementRange>();
        var all = payables.AllPayables;
        for (int i = 0; all != null && i < all.Length; i++)
        {
            var payable = all[i];
            if (payable == null || !payable.isActiveAndEnabled || !payable.transform.IsChildOf(_layer)) continue;
            float distance = payable.payablePlacementExclusionDistance;
            if (distance <= 0f) continue;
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

    private static float? FindShopX(PayableManager manager, string name)
    {
        var shop = _layer.Find(name);
        if (shop != null && shop.gameObject.activeInHierarchy) return shop.position.x;
        var all = manager.AllPayables;
        for (int i = 0; all != null && i < all.Length; i++)
        {
            var payable = all[i];
            if (payable != null && payable.isActiveAndEnabled && payable.gameObject.name == name
                && payable.transform.IsChildOf(_layer)) return payable.transform.position.x;
        }
        return null;
    }

    private static Site CreateSite(in ZhugeWorldTimeSnapshot snap, float x, int frame, bool isAltar, bool withPayment)
    {
        if (withPayment) RegisterOwner();
        var site = new Site { IsAltar = isAltar, Root = new GameObject(isAltar ? "KEM_ZhugeAltar" : "KEM_ZhugeCottage") };
        // Publish before Init so native interface access resolves the cached owner delegates.
        if (isAltar) _altar = site;
        else _cottage = site;
        try
        {
            site.Root.SetActive(false);
            site.Root.transform.SetParent(_layer, false);
            ZhugeVisuals.SetPosition(site.Root.transform, new Vector3(x, snap.GroundTopY, snap.LayerZ));
            site.Renderer = site.Root.AddComponent<SpriteRenderer>();
            ZhugeVisuals.ApplyAppearance(site.Renderer, _reference, 0);
            SetFrame(site, frame);
            if (withPayment)
            {
                site.Root.AddComponent<CRPCStamp>();
                site.Owner = site.Root.AddComponent<ZhugePayableOwner>();
                site.OnPay = (PayAction)((Player player) => OnPay(site, player));
                site.OnStarted = (PayAction)((Player player) => OnStarted(site, player));
                site.Payable = site.Root.AddComponent<PayableComponent>();
                var payable = site.Payable;
                payable.forceBlockPayment = true;
#if MONO
                IPayableComponentOwner owner = site.Owner;
#else
                var owner = site.Owner.Cast<IPayableComponentOwner>();
#endif
                payable.Init(owner);
                payable.Price = isAltar ? ZhugeStargazeAltar.Price : ZhugeThreeVisitsReceipt.Price;
                payable.Currency = isAltar ? ZhugeStargazeAltar.Currency : ZhugeThreeVisitsReceipt.Currency;
                payable.priceIncrease = 0;
                payable.indicatorSpacing = 0.4f;
                payable.indicatorOffset = Vector2.zero;
                payable.playerPayPointOffset = Vector2.zero;
                payable.playerPayDistance = 1f;
                payable.repositionInSplitScreen = false;
                payable.glowOnSelect = false;
                payable.needsNewNetId = false;
                payable.payablePlacementExclusionOffset = Vector2.zero;
                payable.payablePlacementExclusionDistance = isAltar ? 0.5f : 1.625f;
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
                if (site.Header == null || site.Header.NetID == 0 || site.Payable.parentHeaderRef == null
                    || site.Payable.parentHeaderRef.Pointer != site.Header.Pointer)
                    throw new InvalidOperationException("Zhuge payment header mismatch");
            }
            site.Root.SetActive(true);
            return site;
        }
        catch
        {
            Retire(site);
            if (isAltar) _altar = null;
            else _cottage = null;
            throw;
        }
    }

    private static void SetFrame(Site site, int frame)
    {
        if (site.Frame == frame) return;
        site.Renderer.sprite = site.IsAltar ? ZhugeVisuals.Altar(frame) : ZhugeVisuals.Cottage(frame);
        site.Frame = frame;
    }

    private static void UpdateKongming(in ZhugeWorldTimeSnapshot snap)
    {
        int frame = _record.CottageLand == _land && _record.CottageX.HasValue
            ? ZhugeCottageAnimation.ExitDoorFrame(_doorElapsed) : -1;
        float x;
        bool facingRight;
        if (frame >= 0)
        {
            x = _record.CottageX.Value + ZhugeAtlasContract.CottageDoorOffsetX;
            facingRight = true;
        }
        else
        {
            _actor ??= new ZhugeKongmingActorState(_altarX ?? snap.CampfireX, unchecked((uint)(_land + 31 * _reign)));
            bool hasLiuma = ZhugeLiumaRuntime.TryGetTrainPose(out float liumaX, out _);
            _actor.Tick(snap.DeltaTime, ZhugeEastWindRuntime.EastWindActive, hasLiuma ? liumaX : null, -1f);
            (x, frame, facingRight) = (_actor.X, _actor.Frame, _actor.FacingRight);
        }
        if (_kongming == null)
        {
            var root = new GameObject("KEM_ZhugeKongming");
            root.transform.SetParent(_layer, false);
            _kongming = root.AddComponent<SpriteRenderer>();
            ZhugeVisuals.ApplyAppearance(_kongming, _reference, 1);
            _actorFrame = -1;
        }
        ZhugeVisuals.SetPosition(_kongming.transform, new Vector3(x, snap.GroundTopY, snap.LayerZ));
        if (_actorFrame != frame)
        {
            _kongming.sprite = ZhugeVisuals.Kongming(frame);
            _actorFrame = frame;
        }
        ZhugeVisuals.SetFlipX(_kongming, !facingRight);
    }

    private static Site FindOwner(IntPtr owner)
    {
        if (owner == IntPtr.Zero) return null;
        if (_cottage?.Owner != null && _cottage.Owner.Pointer == owner) return _cottage;
        return _altar?.Owner != null && _altar.Owner.Pointer == owner ? _altar : null;
    }

    internal static PayAction PayCallback(IntPtr owner) => FindOwner(owner)?.OnPay;

    internal static bool CanPay(IntPtr owner, Player player)
    {
        try
        {
            Site site = FindOwner(owner);
            if (!CanParticipate(site, player) || site.Payable.forceBlockPayment) return false;
            long payer = player.Pointer.ToInt64();
            long armed = site.IsAltar ? _prayerPayer : VisitReceipt.Payer;
            if (player._payState == Player.PayState.Completed)
                return payer == armed && player._completingPayable == site.Payable
                    && player._floatingCurrency?.Count == NativePrice(site.Payable, player);
            return armed == 0 || armed == payer;
        }
        catch (Exception error) { Warn(error); return false; }
    }

    private static int NativePrice(Payable payable, Player player)
    {
#if KTC_GAME_248 || KTC_GAME_250 || MONO
        return payable.GetPlayerPrice(player);
#else
        return payable.Price;
#endif
    }

    private static bool CanParticipate(Site site, Player player)
        => !_clearing && site?.Payable != null && site == (site.IsAltar ? _altar : _cottage)
            && IsLocalPlayer(player) && FeatureEnabled && _record != null && _record.Unlocked == site.IsAltar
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
        if (site.IsAltar)
        {
            _prayerPayer = payer;
            _prayerSettled = false;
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
            bool canPay = CanParticipate(site, player) && !site.Payable.forceBlockPayment;
            if (site.IsAltar)
            {
                if (_prayerPayer == payer)
                {
                    if (_prayerSettled) return;
                    _prayerSettled = true;
                    if (canPay)
                    {
                        var managers = Managers.Inst;
                        var snap = Snapshot(managers, managers.world, _record.BiomeIndex);
                        accepted = ZhugeEastWindRuntime.TryPray(in snap, paid);
                        if (accepted) site.Payable.forceBlockPayment = true;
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
        if (!accepted && player._floatingCurrency?.Count > 0) Refund(player);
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
        if (_prayerPayer != 0 && !HasPendingPayment(_altar)) ResetPrayer();
    }

    private static void Refund(Player player)
    {
        player.CancelTransaction();
        player.DropFloatingCurrency();
    }

    private static void BlockPayments()
    {
        if (_cottage?.Payable != null) _cottage.Payable.forceBlockPayment = true;
        if (_altar?.Payable != null) _altar.Payable.forceBlockPayment = true;
    }

    private static void ResetPrayer()
    {
        _prayerPayer = 0;
        _prayerSettled = false;
    }

    private static void CancelPendingTransactions()
    {
        if (IsCurrentWorld())
        {
            CancelPending(_kingdom.playerOne);
            CancelPending(_kingdom.playerTwo);
        }
        VisitReceipt.Reset();
        ResetPrayer();
    }

    private static void CancelPending(Player player)
    {
        if (HasPendingPayment(player, _cottage?.Payable, includeCancellation: true)
            || HasPendingPayment(player, _altar?.Payable, includeCancellation: true))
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
            Retire(_altar);
            Cleanup(() => { if (_kongming != null) Object.Destroy(_kongming.gameObject); });
            Cleanup(ZhugeEastWindRuntime.Reset);
            bool flushLiuma = releaseOnDisable || reason == "context-inactive" || reason == "world-changed";
            Cleanup(() => ZhugeLiumaRuntime.Clear(reason, flushOnDisable: flushLiuma));
            Cleanup(() => ZhugeMuNiuRuntime.Clear(reason, unlinkOnDisable: releaseOnDisable));
        }
        finally
        {
            _cottage = _altar = null;
            _kongming = _reference = null;
            _game = null;
            _kingdom = null;
            _layer = null;
            _record = null;
            _actor = null;
            _altarX = null;
            _land = _reign = _actorFrame = -1;
            _visualClock = 0f;
            _doorElapsed = -1f;
            VisitReceipt.Reset();
            ResetPrayer();
            _inMenu = _clearing = false;
        }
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
