using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
#if ANDROID
using PayAction = Il2CppSystem.Action<Il2Cpp.Player>;
#elif IL2CPP
using PayAction = Il2CppSystem.Action<Player>;
#else
using PayAction = System.Action<Player>;
#endif
#if IL2CPP
using Il2CppInterop.Runtime.Injection;
#endif
using UnityEngine;
using Art = KingdomEnhancedMod.ArtefactOrbitArtContract;
using Policy = KingdomEnhancedMod.ArtefactOrbitPolicy;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class ArtefactOrbitMonument
{
    private sealed class Point
    {
        internal GameObject Root;
        internal ArtefactOrbitPayableOwner Owner;
        internal PayableComponent Payable;
        internal NetworkPostbox Postbox;
        internal CRPCHeader Header;
        internal PayAction Pay, Started;
        internal bool Unlock;
        internal Player Payer;
        internal int PaidPrice;
    }

    private static GameObject _root;
    private static Transform _layer;
    private static Point _unlock, _toggle;
    private static readonly SpriteRenderer[] Orbs = new SpriteRenderer[Policy.MaxExtensionSlots];
    private static SpriteRenderer _marker;
    private static CustomShopLighting _lighting;
    private static int _land = -1;
    private static float _nextCheck, _pulse;
    private static Player _pulsePlayer;
    private static bool _eligible, _creationFailed;

    internal static void Tick()
    {
        var managers = Managers.Inst;
        var game = managers?.game;
        var layer = managers?.world?.gameLayer;
        if (layer == null || game == null || game.state is not (Game.State.Playing or Game.State.Menu))
        {
            if (_root != null) Clear();
            return;
        }
        if (_layer != layer || _land != game.currentLand)
        {
            Clear();
            _layer = layer;
            _land = game.currentLand;
        }
        if (game.state == Game.State.Menu || !game.InPlayableState || Time.timeScale <= 0f) return;

        var kingdom = managers.kingdom;
        if (Time.time >= _nextCheck)
        {
            _nextCheck = Time.time + 0.5f;
            Reconcile(managers, kingdom, layer);
        }
        if (_root == null) return;
        Player near = Nearest(kingdom, _unlock.Root.transform.position.x);
        UpdatePrice(_unlock, near, kingdom);
        UpdatePrice(_toggle, Nearest(kingdom, _toggle.Root.transform.position.x), kingdom);
        _marker.enabled = !_toggle.Payable.forceBlockPayment;
        UpdateOrbs(ArtefactOrbitRuntime.GetState(_pulse > 0f && _pulsePlayer != null ? _pulsePlayer : near));
    }

    private static void Reconcile(Managers managers, Kingdom kingdom, Transform layer)
    {
        _eligible = false;
        var global = GlobalSaveData.loaded;
        bool local = ArtefactOrbitPersistence.IsLocalCampaign(global);
        int biome = local ? CampaignSaveData.current?.BiomeIndex ?? -1 : -1;
        if (CrossWorldArtefactsRuntime.Enabled && local && kingdom != null && managers.payables != null
            && kingdom.castle != null && ArtefactOrbitRuntime.GetState(kingdom.playerOne) != null)
        {
            float? left = ZhugeRuntime.FindTownWallX(kingdom, layer, Side.Left);
            float? right = ZhugeRuntime.FindTownWallX(kingdom, layer, Side.Right);
            if (left.HasValue && right.HasValue)
            {
                var payables = managers.payables;
                bool egypt = CrossWorldArtefactsRuntime.EgyptAvailable;
                var shrine = FindNativeShrine(payables, layer, biome, egypt, left.Value, right.Value);
                _eligible = Policy.CanShowMonument(true, true, false, biome, egypt, shrine != null,
                    CrossWorldArtefactsRuntime.ForeignShrinesInTown(layer, biome, egypt, left.Value, right.Value))
                    && (_root == null || CrossWorldArtefactsPolicy.InsideTown(_root.transform.position.x,
                        Policy.OrbitShrineHalfWidth, left.Value, right.Value));
                if (_eligible && _root == null && !_creationFailed)
                {
                    try { TryCreate(payables, kingdom, layer, left.Value, right.Value, biome); }
                    catch (Exception error)
                    {
                        DestroyMonument();
                        _creationFailed = true;
                        ArtefactOrbitPersistence.Warn(error);
                    }
                }
            }
        }

        if (!_eligible && _root != null && !Held(_unlock, kingdom) && !Held(_toggle, kingdom))
            DestroyMonument();
    }

    private static ChangeItemOfPowerShop FindNativeShrine(PayableManager payables, Transform layer, int biome,
        bool egypt, float left, float right)
    {
        int first = CrossWorldArtefactsPolicy.FirstItem(biome, egypt);
        if (first == 0) return null;
        var all = payables.AllPayables;
        for (int i = 0; all != null && i < all.Length; i++)
        {
            var payable = all[i];
            if (payable == null || !payable.isActiveAndEnabled) continue;
#if MONO
            var shop = payable as ChangeItemOfPowerShop;
#else
            var shop = payable.TryCast<ChangeItemOfPowerShop>();
#endif
            if (shop == null || !shop.transform.IsChildOf(layer)) continue;
            var entries = shop.ItemsToShow;
            if (entries != null && entries.Length > 0 && entries[0] != null
                && CrossWorldArtefactsPolicy.IsNativeItem((int)entries[0].ItemType, biome, egypt)
                && CrossWorldArtefactsPolicy.InsideTown(shop.PayableExclusionPoint(),
                    Math.Max(CrossWorldArtefactsPolicy.ShrineClearance, shop.payablePlacementExclusionDistance), left, right))
                return shop;
        }
        return null;
    }

    private static bool TryNativeGroundAnchor(PayableManager payables, Transform layer, out float ground)
    {
        ground = 0f;
        var all = payables.AllPayables;
        for (int i = 0; all != null && i < all.Length; i++)
        {
            var p = all[i];
            if (p == null || !p.isActiveAndEnabled || !p.transform.IsChildOf(layer)) continue;
            var tag = p.GetComponent<ShopTag>();
            if (tag == null || tag.type is not (PayableShop.ShopType.Bow or PayableShop.ShopType.Hammer
                    or PayableShop.ShopType.Scythe)) continue;
            var body = p.GetComponent<SpriteRenderer>();
            if (body != null && body.enabled && body.sprite != null && Math.Abs(body.sprite.pivot.y) <= 0.001f
                && HeroShopGrounding.TryResolve(true, true, p.transform.position.y, out ground)) return true;
        }
        return false;
    }

    private static void TryCreate(PayableManager payables, Kingdom kingdom, Transform layer, float left, float right, int biome)
    {
        if (NetworkPostbox.Instance == null || payables.AllPayables == null || payables._allBlockers == null
            || !TryNativeGroundAnchor(payables, layer, out float ground)) return;
        var reference = ZhugeVisuals.FindShopReferenceRenderer(layer);
        if (reference == null) return;
        const float width = Policy.OrbitShrineHalfWidth;
        var exclusions = CrossWorldArtefactsRuntime.MonumentExclusions(payables, kingdom.castle.transform.position.x);
        bool Fits(float x)
        {
            foreach (var exclusion in exclusions)
                if (CrossWorldArtefactsPolicy.Overlaps(x, width, exclusion.Low, exclusion.High)) return false;
            return true;
        }
        if ((!HeroShopPlacementNative.Find(payables, left, right, width, out float position) || !Fits(position))
            && !HeroShopPlacement.Find(left, right, width, x => Fits(x)
                && !payables.OverlapsAnyExclusions(x, width, false), () => exclusions, out position)) return;

#if IL2CPP
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(ArtefactOrbitPayableOwner)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(ArtefactOrbitPayableOwner),
                new RegisterTypeOptions { Interfaces = new[] { typeof(IPayableComponentOwner) } });
#endif
        var skin = Art.ForBiome(biome);
        _root = new GameObject("KEM_ArtefactOrbitMonument");
        _root.SetActive(false);
        _root.transform.SetParent(layer, false);
        _root.transform.position = new Vector3(position, ground, reference.transform.position.z);
        ArtefactOrbitVisuals.AddRenderer(_root, ArtefactOrbitVisuals.Monument(biome), reference, 0);
        for (int i = 0; i < Orbs.Length; i++)
        {
            var gem = new GameObject("Orb " + (i + 1));
            gem.transform.SetParent(_root.transform, false);
            var (x, y) = skin.OrbAnchors[i];
            gem.transform.localPosition = new Vector3(x, y, -0.01f);
            Orbs[i] = ArtefactOrbitVisuals.AddRenderer(gem, ArtefactOrbitVisuals.Orb(0), reference, 1);
        }

        _unlock = new Point { Unlock = true };
        _toggle = new Point();
        CreatePoint(_unlock, skin.UnlockLocalX, width);
        CreatePoint(_toggle, skin.SwitchLocalX, 0f);
        var marker = new GameObject("Toggle rune");
        marker.transform.SetParent(_toggle.Root.transform, false);
        marker.transform.localPosition = new Vector3(0f, 1.25f, -0.02f);
        _marker = ArtefactOrbitVisuals.AddRenderer(marker, ArtefactOrbitVisuals.SidePedestal(), reference, 2);
        _marker.enabled = false;
        _lighting = new CustomShopLighting("ArtefactOrbit");
        _lighting.Attach(_root.transform, biome);
        _root.SetActive(true);
    }

    private static void CreatePoint(Point point, float x, float width)
    {
        point.Root = new GameObject(point.Unlock ? "Unlock artefact slots" : "Cycle artefact slots");
        point.Root.transform.SetParent(_root.transform, false);
        point.Root.transform.localPosition = new Vector3(x, 0f, 0f);
        point.Root.AddComponent<CRPCStamp>();
        point.Owner = point.Root.AddComponent<ArtefactOrbitPayableOwner>();
        point.Pay = (PayAction)((Player player) => Complete(point, player));
        point.Started = (PayAction)((Player player) => Arm(point, player));
        var payable = point.Payable = point.Root.AddComponent<PayableComponent>();
        payable.forceBlockPayment = true;
#if MONO
        IPayableComponentOwner owner = point.Owner;
#else
        var owner = point.Owner.Cast<IPayableComponentOwner>();
#endif
        payable.Init(owner);
        payable.Price = point.Unlock ? Policy.UnlockPrice(0) : Policy.SwitchSlotPrice;
        payable.Currency = CurrencyType.Coins;
        payable.priceIncrease = 0;
        payable.indicatorSpacing = 0.4f;
        payable.indicatorOffset = Vector2.zero;
        payable.playerPayPointOffset = Vector2.zero;
        payable.playerPayDistance = 0.65f;
        payable.repositionInSplitScreen = false;
        payable.glowOnSelect = false;
        payable.needsNewNetId = false;
        payable.payablePlacementExclusionDistance = width;
        payable.payablePlacementExclusionOffset = point.Unlock ? new Vector2(-x, 0f) : Vector2.zero;
#if MONO
        payable.OnTransactionStartedCallback += point.Started;
#else
        payable.add_OnTransactionStartedCallback(point.Started);
#endif
        if (owner.OnPay == null || owner.CanPay(null) || owner.IsLocked(null, out LockIndicator.LockReason reason)
            || reason != LockIndicator.LockReason.NotLocked)
            throw new InvalidOperationException("Artefact orbit payment owner interface mismatch.");
        point.Postbox = NetworkPostbox.Instance;
        point.Header = point.Postbox.RegisterObject(point.Root, CRPCType.SemiStatic);
        if (point.Header == null || point.Header.NetID == 0 || payable.parentHeaderRef == null
            || payable.parentHeaderRef.Pointer != point.Header.Pointer)
            throw new InvalidOperationException("Artefact orbit payment header mismatch.");
    }

    private static Point FindOwner(IntPtr owner)
        => _unlock?.Owner != null && _unlock.Owner.Pointer == owner ? _unlock
            : _toggle?.Owner != null && _toggle.Owner.Pointer == owner ? _toggle : null;

    internal static PayAction PayCallback(IntPtr owner) => FindOwner(owner)?.Pay;

    internal static bool CanPay(IntPtr owner, Player player)
    {
        var point = FindOwner(owner);
        if (point?.Payable == null || player == null || !ArtefactOrbitRuntime.IsPlayable(Managers.Inst?.game)
            || IslandSaveData.isSavingGame || !_eligible && !HeldBy(point, player)) return false;
        var state = ArtefactOrbitRuntime.GetState(player);
        int price = Price(point, state);
        return price > 0 && NativePrice(point.Payable, player) == price
            && (point.Payer == null || point.Payer == player && point.PaidPrice == price);
    }

    private static int Price(Point point, ArtefactOrbitPlayerState state)
        => state == null ? 0 : point.Unlock ? Policy.UnlockPrice(state.UnlockedSlots)
            : state.UnlockedSlots > 0 ? Policy.SwitchSlotPrice : 0;

    private static int NativePrice(Payable payable, Player player)
    {
#if KTC_GAME_248 || KTC_GAME_250 || MONO
        return payable.GetPlayerPrice(player);
#else
        return payable.Price;
#endif
    }

    private static void Arm(Point point, Player player)
    {
        if (!CanPay(point.Owner.Pointer, player)) return;
        point.Payer = player;
        point.PaidPrice = NativePrice(point.Payable, player);
    }

    private static void Complete(Point point, Player player)
    {
        if (player == null) return;
        if (CanPay(point.Owner.Pointer, player) && point.Payer == player
            && player._floatingCurrency?.Count == point.PaidPrice)
        {
            ArtefactOrbitRuntime.SetSlotCount(player, point.Unlock);
            _pulse = Policy.ReadyFlashDuration;
            _pulsePlayer = player;
            ArtefactOrbitVisuals.PlayChime(_layer, point.Root.transform.position);
        }
        else if (player._floatingCurrency?.Count > 0)
        {
            player.CancelTransaction();
            player.DropFloatingCurrency();
        }
        point.Payer = null;
        point.PaidPrice = 0;
    }

    private static bool HeldBy(Point point, Player player)
    {
        if (point?.Payable == null || player == null) return false;
        if (player._payState == Player.PayState.Completed) return player._completingPayable == point.Payable;
        return player.selectedPayable == point.Payable && (player._payState is Player.PayState.Holding
            or Player.PayState.Transaction || player._payState == Player.PayState.Cancelling && player._floatingCurrency?.Count > 0);
    }

    private static bool Held(Point point, Kingdom kingdom)
        => HeldBy(point, ArtefactOrbitRuntime.LocalPlayer(kingdom, 0))
            || HeldBy(point, ArtefactOrbitRuntime.LocalPlayer(kingdom, 1));

    private static Player Nearest(Kingdom kingdom, float x)
    {
        var one = ArtefactOrbitRuntime.LocalPlayer(kingdom, 0);
        var two = ArtefactOrbitRuntime.LocalPlayer(kingdom, 1);
        if (one == null) return two;
        if (two == null) return one;
        return Math.Abs(one.transform.position.x - x) <= Math.Abs(two.transform.position.x - x) ? one : two;
    }

    private static void UpdatePrice(Point point, Player nearest, Kingdom kingdom)
    {
        if (Held(point, kingdom)) return;
        point.Payer = null;
        point.PaidPrice = 0;
        int price = Price(point, ArtefactOrbitRuntime.GetState(nearest));
        point.Payable.forceBlockPayment = !_eligible || price == 0;
        if (price > 0 && point.Payable.Price != price) point.Payable.UpdateCurrency(CurrencyType.Coins, price);
    }

    private static void UpdateOrbs(ArtefactOrbitPlayerState state)
    {
        _pulse = Mathf.Max(0f, _pulse - Time.deltaTime);
        int frame = ((int)(Time.time * 4f) & 1) == 0 ? 2 : 3;
        for (int i = 0; i < Orbs.Length; i++)
        {
            var orb = Orbs[i];
            bool active = i < (state?.EnabledSlots ?? 0);
            var sprite = ArtefactOrbitVisuals.Orb(active ? frame : i < (state?.UnlockedSlots ?? 0) ? 1 : 0);
            if (orb.sprite != sprite) orb.sprite = sprite;
            float flash = active ? _pulse / Policy.ReadyFlashDuration : 0f;
            orb.color = Color.white * (1f + flash * 0.65f);
            orb.transform.localScale = Vector3.one * (1f + flash * 0.16f);
        }
    }

    private static void Retire(Point point)
    {
        if (point == null) return;
        try
        {
            if (point.Payable != null && point.Started != null)
            {
#if MONO
                point.Payable.OnTransactionStartedCallback -= point.Started;
#else
                point.Payable.remove_OnTransactionStartedCallback(point.Started);
#endif
            }
            if (point.Postbox != null && !ReferenceEquals(point.Root, null)
                && point.Postbox.MasterSemiCRPCHLookup.TryGetValue(point.Root, out var header) && header != null
                && (point.Header == null || point.Header.Pointer == header.Pointer))
            {
                if (point.Postbox.SemiStaticObjects.TryGetValue(header.NetID, out var indexed)
                    && indexed != null && indexed.Pointer == header.Pointer)
                    point.Postbox.DeregisterObject(point.Root, header.NetID, CRPCType.SemiStatic);
                else point.Postbox.MasterSemiCRPCHLookup.Remove(point.Root);
            }
        }
        catch (Exception error) { ArtefactOrbitPersistence.Warn(error); }
    }

    private static void DestroyMonument()
    {
        Retire(_toggle);
        Retire(_unlock);
        _lighting?.Dispose();
        _lighting = null;
        if (_root != null)
        {
            _root.SetActive(false);
            Object.Destroy(_root);
        }
        _root = null;
        _eligible = false;
        _pulsePlayer = null;
        _unlock = _toggle = null;
        _marker = null;
        Array.Clear(Orbs, 0, Orbs.Length);
    }

    internal static void Clear()
    {
        DestroyMonument();
        _layer = null;
        _land = -1;
        _nextCheck = _pulse = 0f;
        _creationFailed = false;
    }
}

#if MONO
public sealed class ArtefactOrbitPayableOwner : MonoBehaviour, IPayableComponentOwner
#else
public sealed class ArtefactOrbitPayableOwner : MonoBehaviour
#endif
{
#if IL2CPP
    public ArtefactOrbitPayableOwner(IntPtr pointer) : base(pointer) { }
#endif
    public PayAction OnPay => ArtefactOrbitMonument.PayCallback(this.Pointer);
    public bool CanPay(Player player) => ArtefactOrbitMonument.CanPay(this.Pointer, player);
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
