#if !GIANTIFICATION_CORE_ONLY
using System;
using System.Collections.Generic;
using System.IO;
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
using Art = KingdomEnhancedMod.ColossusShrineArtContract;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class GiantificationShrine
{
    private sealed class Point
    {
        internal GiantKind Kind;
        internal ColossusShrinePayableOwner Owner;
        internal PayableComponent Payable;
        internal PayAction Pay, Started;
        internal Player Payer;
        internal int PaidPrice;
        internal uint ArmId;
        internal bool Authorized;
        internal float ArmDeadline;
        internal SpriteRenderer Glow;
        internal float FlashUntil;
    }

    private sealed class Purchase
    {
        internal uint Id;
        internal int Land, Price;
        internal Point Point;
        internal Player Player;
        internal DroppableCurrency[] Coins;
        internal float RetryAt;
        internal bool WasUnlock;
        internal byte ExpectedBit;
    }

    private sealed record Skin(Sprite Base, Sprite[] Glows);
    private sealed record RemoteArm(uint Id, int Land, GiantKind Slot, int Price, int InitialCoins, float Deadline);
    private static readonly Dictionary<string, Skin> Skins = new();
    private static readonly Point[] Points = new Point[Art.SlotCount];
    private static GameObject _root;
    private static Transform _layer;
    private static CustomShopLighting _lighting;
    private static Purchase _pending;
    private static RemoteArm _remoteArm;
    private static int _land = -1, _biome = -1, _hostGeneration;
    private static float _nextPlacement, _nextAvailability;
    private static readonly GiantificationPaymentReceipts Settled = new();
    private static uint _requestId, _approvedUnlockRequest, _pulse, _seenPulse;
    private static bool _client;
    private static byte _available;

    internal static string Status
    {
        get
        {
            if (!GiantificationRuntime.ActiveEnabled) return "巨化已关闭";
            byte mask = GiantificationRuntime.IsClient
                ? GiantificationRuntime.RemoteState?.Unlocked ?? 0 : GiantificationPersistence.UnlockedMask;
            string Slot(GiantKind kind, string label)
                => label + ((mask & GiantificationPolicy.SlotBit(kind)) == 0 ? "未解锁" : "已解锁");
            return (_root == null ? "圣殿未建成" : "圣殿已建成") + " · "
                + Slot(GiantKind.Berserker, "狂战士") + " · " + Slot(GiantKind.Knight, "骑士") + " · "
                + Slot(GiantKind.Javelin, "标枪兵");
        }
    }

    internal static GiantificationSnapshot.State HostState(int land, bool enabled, float scale)
    {
        bool present = enabled && _root != null && !_client && _land == land;
        var pos = present ? _root.transform.position : Vector3.zero;
        return new GiantificationSnapshot.State(land, enabled, scale, GiantificationPersistence.UnlockedMask,
            present ? _available : (byte)0, present, (byte)(CampaignSaveData.current?.BiomeIndex ?? 0),
            pos.x, pos.y, pos.z, _pulse, _approvedUnlockRequest);
    }

    internal static void Tick()
    {
        var managers = Managers.Inst;
        var game = managers?.game;
        var layer = managers?.world?.gameLayer;
        bool client = GiantificationRuntime.IsClient;
        if (layer == null || game == null || !GiantificationRuntime.ActiveEnabled
            || !(ArtefactOrbitRuntime.IsPlaying(game.state) || game.state == Game.State.Menu))
        {
            if (_root != null) Clear();
            return;
        }
        int land = game.currentLand, biome = CampaignSaveData.current?.BiomeIndex ?? -1;
        if (_layer != layer || _land != land || _biome != biome || _client != client)
        {
            Clear();
            _layer = layer;
            _land = land;
            _biome = biome;
            _client = client;
        }

        if (client)
        {
            var state = GiantificationRuntime.RemoteState;
            if (state is not { Shrine: true } || state.Value.Land != land || state.Value.Biome != biome)
            {
                if (_root != null) Clear();
                return;
            }
            var position = new Vector3(state.Value.X, state.Value.Y, state.Value.Z);
            if (_root != null && _root.transform.position != position) DestroyRoot();
            if (_root == null) TryCreateAt(position);
            if (_root == null) return;
            _available = state.Value.Available;
            if (_seenPulse != state.Value.Pulse)
            {
                _seenPulse = state.Value.Pulse;
                int slot = (int)(_seenPulse & 3);
                if (_seenPulse != 0 && slot < Points.Length) PulseLocal(Points[slot]);
            }
            UpdatePoints(state.Value.Unlocked);
            return;
        }

        if (Time.time >= _nextPlacement)
        {
            _nextPlacement = Time.time + 0.5f;
            ReconcilePlacement(managers);
        }
        if (_root == null) return;
        if (Time.time >= _nextAvailability)
        {
            _nextAvailability = Time.time + 0.25f;
            RefreshAvailability();
        }
        UpdatePoints(GiantificationPersistence.UnlockedMask);
    }

    private static void ReconcilePlacement(Managers managers)
    {
        var kingdom = managers.kingdom;
        var castle = kingdom?.castle;
        if (castle == null || (int)castle.level < (int)Castle.Level.Castle3 || !GiantificationPersistence.Ready)
        {
            if (_root != null) DestroyRoot();
            return;
        }
        var left = ZhugeRuntime.FindTownWallX(kingdom, _layer, Side.Left);
        var right = ZhugeRuntime.FindTownWallX(kingdom, _layer, Side.Right);
        if (!left.HasValue || !right.HasValue)
        {
            if (_root != null) DestroyRoot();
            return;
        }
        if (_root != null && CrossWorldArtefactsPolicy.InsideTown(_root.transform.position.x, Art.HalfWidth, left.Value, right.Value))
            return;
        if (_root != null) DestroyRoot();
        var payables = managers.payables;
        if (payables?.AllPayables == null || payables._allBlockers == null || !TryGround(payables, out float ground, out float z)) return;
        var exclusions = CrossWorldArtefactsRuntime.MonumentExclusions(payables, castle.transform.position.x);
        bool Fits(float x)
        {
            foreach (var interval in exclusions)
                if (CrossWorldArtefactsPolicy.Overlaps(x, Art.HalfWidth, interval.Low, interval.High)) return false;
            return true;
        }
        if ((!HeroShopPlacementNative.Find(payables, left.Value, right.Value, Art.HalfWidth, out float position) || !Fits(position))
            && !HeroShopPlacement.Find(left.Value, right.Value, Art.HalfWidth, x => Fits(x)
                && !payables.OverlapsAnyExclusions(x, Art.HalfWidth, false), () => exclusions, out position)) return;
        TryCreateAt(new Vector3(position, ground, z));
    }

    private static bool TryGround(PayableManager manager, out float ground, out float z)
    {
        ground = z = 0f;
        var all = manager.AllPayables;
        for (int i = 0; i < all.Length; i++)
        {
            var payable = all[i];
            if (payable == null || !payable.isActiveAndEnabled || !payable.transform.IsChildOf(_layer)) continue;
            var tag = payable.GetComponent<ShopTag>();
            if (tag == null || tag.type is not (PayableShop.ShopType.Bow or PayableShop.ShopType.Hammer or PayableShop.ShopType.Scythe))
                continue;
            var reference = payable.GetComponent<SpriteRenderer>();
            if (reference == null || !reference.enabled || reference.sprite == null || Math.Abs(reference.sprite.pivot.y) > 0.001f
                || !HeroShopGrounding.TryResolve(true, true, payable.transform.position.y, out ground)) continue;
            z = reference.transform.position.z;
            return true;
        }
        return false;
    }

    private static void TryCreateAt(Vector3 position)
    {
        var reference = ZhugeVisuals.FindShopReferenceRenderer(_layer);
        if (reference == null) return;
        try
        {
#if IL2CPP
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(ColossusShrinePayableOwner)))
                ClassInjector.RegisterTypeInIl2Cpp(typeof(ColossusShrinePayableOwner),
                    new RegisterTypeOptions { Interfaces = new[] { typeof(IPayableComponentOwner) } });
#endif
            var skin = LoadSkin(Art.ForBiome(_biome));
            _root = new GameObject("KEM_ColossusShrine");
            _root.SetActive(false);
            _root.transform.SetParent(_layer, false);
            _root.transform.position = position;
            ArtefactOrbitVisuals.AddRenderer(_root, skin.Base, reference, 0);
            for (int i = 0; i < Points.Length; i++)
            {
                var glow = new GameObject("ColossusGlow" + i);
                glow.transform.SetParent(_root.transform, false);
                glow.transform.localPosition = new Vector3(0f, 0f, -0.01f);
                var point = new Point { Kind = (GiantKind)i, Glow = ArtefactOrbitVisuals.AddRenderer(glow, skin.Glows[i], reference, 1) };
                point.Glow.enabled = false;
                Points[i] = point;
                CreatePayable(point, i);
            }
            _lighting = new CustomShopLighting("ColossusShrine");
            _lighting.Attach(_root.transform, _biome);
            _root.SetActive(true);
            GiantificationRuntime.NotifyHostDirty();
        }
        catch (Exception error)
        {
            DestroyRoot();
            GiantificationPersistence.Warn(error);
        }
    }

    private static Skin LoadSkin(string route)
    {
        if (Skins.TryGetValue(route, out var skin)) return skin;
        Texture2D body = null, glow = null;
        Sprite baseSprite = null;
        var frames = new Sprite[Art.SlotCount];
        try
        {
            body = LoadTexture("ColossusShrineBase" + route, Art.Width);
            glow = LoadTexture("ColossusShrineGlows" + route, Art.Width * Art.SlotCount);
            baseSprite = CreateSprite(body, 0);
            for (int i = 0; i < frames.Length; i++) frames[i] = CreateSprite(glow, i);
            skin = new Skin(baseSprite, frames);
            Skins.Add(route, skin);
            return skin;
        }
        catch
        {
            if (baseSprite != null) Object.Destroy(baseSprite);
            foreach (var frame in frames) if (frame != null) Object.Destroy(frame);
            if (body != null) Object.Destroy(body);
            if (glow != null) Object.Destroy(glow);
            throw;
        }

        static Sprite CreateSprite(Texture2D atlas, int i) => Sprite.Create(atlas,
            new Rect(i * Art.Width, 0, Art.Width, Art.Height), new Vector2(0.5f, 0f), Art.PixelsPerUnit, 0, SpriteMeshType.FullRect);
    }

    private static Texture2D LoadTexture(string name, int width)
    {
        using var resource = typeof(GiantificationShrine).Assembly.GetManifestResourceStream("KingdomEnhancedMod." + name + ".png");
        if (resource == null) throw new InvalidDataException(name);
        using var bytes = new MemoryStream();
        resource.CopyTo(bytes);
        var texture = new Texture2D(width, Art.Height, TextureFormat.RGBA32, false)
            { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        if (ImageConversion.LoadImage(texture, bytes.ToArray(), false) && texture.width == width && texture.height == Art.Height)
            return texture;
        Object.Destroy(texture);
        throw new InvalidDataException(name + " dimensions");
    }

    private static void CreatePayable(Point point, int slot)
    {
        var root = new GameObject("ColossusPayPoint" + slot);
        root.transform.SetParent(_root.transform, false);
        float x = Art.SlotX(slot);
        root.transform.localPosition = new Vector3(x, 0f, 0f);
        point.Owner = root.AddComponent<ColossusShrinePayableOwner>();
        point.Pay = (PayAction)((Player player) => Complete(point, player));
        point.Started = (PayAction)((Player player) => Arm(point, player));
        var payable = point.Payable = root.AddComponent<PayableComponent>();
#if MONO
        IPayableComponentOwner owner = point.Owner;
#else
        var owner = point.Owner.Cast<IPayableComponentOwner>();
#endif
        payable.Init(owner);
        payable.forceBlockPayment = true;
        payable.Price = GiantificationPolicy.UnlockPrice;
        payable.Currency = CurrencyType.Coins;
        payable.priceIncrease = 0;
        payable.indicatorSpacing = 0.4f;
        payable.indicatorOffset = Vector2.zero;
        payable.playerPayPointOffset = Vector2.zero;
        payable.playerPayDistance = 0.65f;
        payable.repositionInSplitScreen = false;
        payable.glowOnSelect = false;
        payable.needsNewNetId = false;
        payable.payablePlacementExclusionDistance = slot == 1 ? Art.HalfWidth : 0f;
#if MONO
        payable.OnTransactionStartedCallback += point.Started;
#else
        payable.add_OnTransactionStartedCallback(point.Started);
#endif
    }

    private static Point ByOwner(IntPtr pointer)
    {
        foreach (var point in Points)
            if (point?.Owner != null && point.Owner.Pointer == pointer) return point;
        return null;
    }

    private static Point ByPayable(Payable payable)
    {
        if (payable == null) return null;
        foreach (var point in Points)
            if (point?.Payable != null && point.Payable.Pointer == payable.Pointer) return point;
        return null;
    }

    internal static bool Owns(Payable payable) => ByPayable(payable) != null;
    internal static PayAction PayCallback(IntPtr pointer) => ByOwner(pointer)?.Pay;
    internal static bool CanPay(IntPtr pointer, Player player) => CanPay(ByOwner(pointer), player);

    private static bool CanPay(Point point, Player player)
    {
        if (point == null || player == null || !player.hasLocalAuthority || !Playable() || _pending != null
            || _client && player.playerId != 1) return false;
        int price = CurrentPrice(point, fresh: false);
        return price > 0 && point.Payable.Price == price
            && (point.Payer == null || point.Payer == player && point.PaidPrice == price);
    }

    private static bool Playable()
        => _root != null && GiantificationRuntime.ActiveEnabled && ArtefactOrbitRuntime.IsPlayable(Managers.Inst?.game)
            && !IslandSaveData.isSavingGame && Managers.Inst?.game?.currentLand == _land;

    private static int CurrentPrice(Point point, bool fresh)
    {
        byte unlocked = _client ? GiantificationRuntime.RemoteState?.Unlocked ?? 0 : GiantificationPersistence.UnlockedMask;
        byte bit = GiantificationPolicy.SlotBit(point.Kind);
        if ((unlocked & bit) == 0) return GiantificationPolicy.Price(point.Kind, unlocked, 0);
        byte available = fresh && !_client ? (FindNearest(point) != null ? bit : (byte)0) : _available;
        return GiantificationPolicy.Price(point.Kind, unlocked, available);
    }

    private static void Arm(Point point, Player player)
    {
        if (!CanPay(point, player)) return;
        point.Payer = player;
        point.PaidPrice = point.Payable.Price;
        if (!_client) return;

        if (++_requestId == 0) ++_requestId;
        point.ArmId = _requestId;
        point.Authorized = false;
        point.ArmDeadline = Time.unscaledTime + 4f;
        if (!GiantificationRuntime.TrySendPurchase(point.ArmId, _land, point.Kind, point.PaidPrice, arm: true))
            player.CancelTransaction();
    }

    internal static bool BeforeInsertCoin(Player player)
    {
        if (!_client || !GiantificationRuntime.IsClient) return true;
        var point = ByPayable(player.selectedPayable);
        if (point == null) return true;
        if (point.Payer == player && point.Authorized) return true;
        if (point.Payer != player || Time.unscaledTime >= point.ArmDeadline) player.CancelTransaction();
        return false;
    }

    internal static void AuthorizeClient(uint request, int land, bool approved)
    {
        if (land != _land || request == 0) return;
        foreach (var point in Points)
        {
            if (point == null || point.ArmId != request || point.Payer == null || !Held(point, point.Payer)) continue;
            point.Authorized = approved;
            if (!approved) point.Payer.CancelTransaction();
            return;
        }
    }

    internal static bool InterceptComplete(Payable payable)
    {
        var point = ByPayable(payable);
        if (point == null) return false;
        Complete(point, payable.interactingPlayer ?? point.Payer);
        return true;
    }

    private static void Complete(Point point, Player player)
    {
        if (player == null) return;
        int price = point.PaidPrice;
        bool valid = CanPay(point, player) && point.Payer == player && player._completingPayable == point.Payable
            && (!_client || point.Authorized) && player._floatingCurrency?.Count == price
            && CurrentPrice(point, fresh: true) == price;
        bool accepted = valid && (_client ? BeginRemote(point, player, price) : Execute(point, price));
        if (!accepted) RefundFloating(player);
        else if (point.Payable != null && point.Payable.interactingPlayer == player) point.Payable.interactingPlayer = null;
        point.Payer = null;
        point.PaidPrice = 0;
        point.ArmId = 0;
        point.Authorized = false;
    }

    private static bool Execute(Point point, int price)
    {
        if (price <= 0 || !Playable() || _client || CurrentPrice(point, fresh: true) != price) return false;
        byte bit = GiantificationPolicy.SlotBit(point.Kind);
        if ((GiantificationPersistence.UnlockedMask & bit) == 0)
        {
            if (!GiantificationPersistence.Unlock(point.Kind)) return false;
        }
        else
        {
            var target = FindNearest(point);
            if (target == null || !GiantificationRuntime.Enroll(target, point.Kind, promote: true)) return false;
            try { target.GetComponent<Character>()?.UpgradeTransitionFX(); }
            catch (Exception error) { GiantificationPersistence.Warn(error); }
        }
        _pulse = unchecked(((_pulse & ~3u) + 4u) | (uint)point.Kind);
        PulseLocal(point);
        try
        {
            Managers.Inst?.stats?.Increment(Stat.CoinsSpent, price);
            RefreshAvailability();
        }
        catch (Exception error) { GiantificationPersistence.Warn(error); }
        GiantificationRuntime.NotifyHostDirty();
        return true;
    }

    private static void PulseLocal(Point point)
    {
        point.FlashUntil = Time.unscaledTime + Art.PulseDuration;
        try
        {
            var pos = point.Payable.transform.position;
            ArtefactOrbitVisuals.PlayChime(_layer, pos);
            PixelFxPlayer.Play(PixelFxKind.ShieldBashWave, PixelFxChannel.Teleport, pos, false,
                point.Glow.sortingLayerID, point.Glow.sortingOrder + 1, point.Glow.gameObject.layer, point.Glow, scale: 1.4f);
        }
        catch (Exception error) { GiantificationPersistence.Warn(error); }
    }

    private static void RefreshAvailability()
    {
        byte previous = _available;
        _available = 0;
        foreach (var point in Points)
            if (point != null && FindNearest(point) != null) _available |= GiantificationPolicy.SlotBit(point.Kind);
        if (_available != previous) GiantificationRuntime.NotifyHostDirty();
    }

    private static GameObject FindNearest(Point point)
    {
        var kingdom = Managers.Inst?.kingdom;
        if (kingdom == null || point.Payable == null) return null;
        float x = point.Payable.transform.position.x;
        float best = float.PositiveInfinity;
        GameObject nearest = null;
        switch (point.Kind)
        {
            case GiantKind.Berserker:
                foreach (var unit in kingdom.Berserkers) Consider(unit);
                break;
            case GiantKind.Knight:
                foreach (var unit in kingdom._knights) Consider(unit);
                break;
#if KTC_GAME_248 || KTC_GAME_250
            case GiantKind.Javelin:
                foreach (var unit in kingdom._javelinThrowers)
                    if (unit != null && (unit._embarkee == null || !unit._embarkee.IsEmbarked)) Consider(unit);
                break;
#endif
        }
        return nearest;

        void Consider(Component unit)
        {
            if (unit == null || !unit.transform.IsChildOf(_layer)) return;
            var root = unit.gameObject;
            float distance = Math.Abs(root.transform.position.x - x);
            if (distance >= best || GiantificationRuntime.HasIdentity(root, out _)
                || !GiantificationRuntime.IsUnitKind(root, point.Kind, true) || !GiantificationRuntime.Alive(root)) return;
            if (point.Kind == GiantKind.Knight && root.GetComponent<Knight>()._embarkee?.IsEmbarked == true) return;
            best = distance;
            nearest = root;
        }
    }

    private static bool Held(Point point, Player player)
        => player != null && (player._completingPayable == point.Payable && player._payState == Player.PayState.Completed
            || player.selectedPayable == point.Payable
                && player._payState is Player.PayState.Holding or Player.PayState.Transaction or Player.PayState.Cancelling);

    private static void UpdatePoints(byte unlocked)
    {
        var kingdom = Managers.Inst?.kingdom;
        foreach (var point in Points)
        {
            int price = GiantificationPolicy.Price(point.Kind, unlocked, _available);
            if (point.Payer != null && !Held(point, point.Payer))
            {
                point.Payer = null;
                point.PaidPrice = 0;
            }
            point.Payable.forceBlockPayment = price == 0 || _pending != null || point.Payer != null && point.PaidPrice != price;
            if (price > 0 && price != point.Payable.Price && !Held(point, kingdom?.playerOne) && !Held(point, kingdom?.playerTwo))
                point.Payable.UpdateCurrency(CurrencyType.Coins, price);
            point.Glow.enabled = (unlocked & GiantificationPolicy.SlotBit(point.Kind)) != 0;
            float alpha = 0.89f + 0.11f * Mathf.Sin(Time.unscaledTime * 2f + (int)point.Kind);
            float flash = Mathf.Clamp01((point.FlashUntil - Time.unscaledTime) / Art.PulseDuration);
            point.Glow.color = new Color(1f + 0.8f * flash, 1f + 0.8f * flash, 1f + 0.8f * flash, Mathf.Lerp(alpha, 1f, flash));
        }
    }

    private static void RefundFloating(Player player)
    {
        if (player._floatingCurrency?.Count > 0)
        {
            player.CancelTransaction();
            player.DropFloatingCurrency();
        }
    }

    private static bool BeginRemote(Point point, Player player, int price)
    {
        var floating = player._floatingCurrency;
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
        if (!GiantificationRuntime.TrySendPurchase(point.ArmId, _land, point.Kind, price)) return false;
        _pending = new Purchase { Id = point.ArmId, Land = _land, Price = price, Point = point, Player = player,
            Coins = coins, RetryAt = Time.unscaledTime + 0.5f, WasUnlock = price == GiantificationPolicy.UnlockPrice,
            ExpectedBit = GiantificationPolicy.SlotBit(point.Kind) };
        floating.Clear(); // Native TransactionComplete returns to Player, which consumes the list.
        point.Payable.forceBlockPayment = true;
        return true;
    }

    internal static void TickClientPurchase(float now)
    {
        var pending = _pending;
        if (pending == null) return;
        if (NetworkBigBoss.IsOnline && NetworkBigBoss.HasClientCaughtUp && now >= pending.RetryAt)
        {
            pending.RetryAt = now + 0.5f;
            GiantificationRuntime.TrySendPurchase(pending.Id, pending.Land, pending.Point.Kind, pending.Price);
        }
    }

    internal static void ObservePurchase(GiantificationSnapshot.State state)
    {
        var pending = _pending;
        if (pending != null && pending.Land == state.Land
            && GiantificationPaymentReceipts.ConfirmsUnlock(pending.Id, pending.WasUnlock, pending.ExpectedBit,
                state.UnlockRequest, state.Unlocked))
            SettleClient(pending.Id, pending.Land, true);
    }

    private static void BindHostGeneration(int generation)
    {
        if (generation == _hostGeneration) return;
        _hostGeneration = generation;
        Settled.Clear();
        _approvedUnlockRequest = 0;
        _remoteArm = null;
    }

    private static Player ValidateRemote(Point point, int land, int price)
    {
        var player = Managers.Inst?.kingdom?.playerTwo;
        if (!Playable() || land != _land || price <= 0 || point?.Payable == null || !Managers.IsP2Active
            || player == null || player.hasLocalAuthority || !player.hasCrown || player.IsPetrified || player.isGliding
            || player.actionState == Player.ActionState.Transformed || player.steed?.ShouldBlockPlayerPayment() == true
            || Math.Abs(player.transform.position.x - point.Payable.transform.position.x) > point.Payable.playerPayDistance + 0.45f
            || CurrentPrice(point, fresh: true) != price) return null;
        return player;
    }

    internal static bool HostArm(int generation, uint request, int land, GiantKind slot, int price)
    {
        BindHostGeneration(generation);
        if (!Settled.IsNew(request)) return false;
        var player = ValidateRemote(Points[(int)slot], land, price);
        int coins = player?.wallet?.Coins ?? 0;
        if (coins < price) return false;
        _remoteArm = new RemoteArm(request, land, slot, price, coins, Time.unscaledTime + 30f);
        return true;
    }

    internal static bool HostPurchase(int generation, uint request, int land, GiantKind slot, int price)
    {
        BindHostGeneration(generation);
        if (Settled.TryGet(request, out bool approved)) return approved;
        if (!Settled.IsNew(request)) return false;
        var arm = _remoteArm;
        if (arm != null && arm.Id == request)
        {
            _remoteArm = null;
            if (arm.Land == land && arm.Slot == slot && arm.Price == price && Time.unscaledTime <= arm.Deadline)
            {
                var point = Points[(int)slot];
                var player = ValidateRemote(point, land, price);
                // P2's native wallet sync supplies the balance used to prove the debit.
                if (player?.wallet != null && GiantificationPolicy.CoinsPaid(arm.InitialCoins, player.wallet.Coins, price))
                    approved = Execute(point, price);
            }
        }
        Settled.Record(request, approved);
        if (approved && price == GiantificationPolicy.UnlockPrice)
        {
            _approvedUnlockRequest = request;
            GiantificationRuntime.NotifyHostDirty();
        }
        return approved;
    }

    internal static void SettleClient(uint request, int land, bool approved)
    {
        var pending = _pending;
        if (pending == null || pending.Id != request || pending.Land != land) return;
        _pending = null;
        int missing = 0;
        foreach (var coin in pending.Coins)
        {
            if (approved)
            {
                if (coin != null) coin.PayableTransactionComplete();
            }
            else if (coin != null && Managers.Inst?.world?.gameLayer == _layer) coin.DropFromIndicator();
            else missing++;
        }
        if (missing > 0 && pending.Player != null) pending.Player.wallet?.AddCurrency(CurrencyType.Coins, missing);
    }

    internal static void ResetNetwork()
    {
        if (_pending != null) SettleClient(_pending.Id, _pending.Land, false);
        Settled.Clear();
        _approvedUnlockRequest = 0;
        _hostGeneration = 0;
        _remoteArm = null;
        _seenPulse = 0;
    }

    private static void DestroyRoot()
    {
        if (_pending != null) SettleClient(_pending.Id, _pending.Land, false);
        var kingdom = Managers.Inst?.kingdom;
        foreach (var point in Points)
        {
            if (point?.Payable == null) continue;
            if (Held(point, kingdom?.playerOne)) RefundFloating(kingdom.playerOne);
            if (Held(point, kingdom?.playerTwo)) RefundFloating(kingdom.playerTwo);
#if MONO
            point.Payable.OnTransactionStartedCallback -= point.Started;
#else
            point.Payable.remove_OnTransactionStartedCallback(point.Started);
#endif
        }
        _lighting?.Dispose();
        _lighting = null;
        if (_root != null)
        {
            _root.SetActive(false);
            Object.Destroy(_root);
            GiantificationRuntime.NotifyHostDirty();
        }
        _root = null;
        Array.Clear(Points, 0, Points.Length);
        _available = 0;
    }

    internal static void Clear()
    {
        DestroyRoot();
        _layer = null;
        _land = _biome = -1;
        _nextPlacement = _nextAvailability = 0f;
    }
}

#if MONO
public sealed class ColossusShrinePayableOwner : MonoBehaviour, IPayableComponentOwner
#else
public sealed class ColossusShrinePayableOwner : MonoBehaviour
#endif
{
#if IL2CPP
    public ColossusShrinePayableOwner(IntPtr pointer) : base(pointer) { }
#endif
    public PayAction OnPay => GiantificationShrine.PayCallback(this.Pointer);
    public bool CanPay(Player player) => GiantificationShrine.CanPay(this.Pointer, player);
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
