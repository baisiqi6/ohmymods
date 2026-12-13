using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

#if MONO
using BankTransactions = KingdomEnhancedMod.MonoBankTransactions;
#else
using BankTransactions = KingdomEnhancedMod.PatchEconomy_Banker;
#endif

namespace KingdomEnhancedMod;

internal static class FarmMailboxRuntime
{
    private const float FarmScanInterval = 1f;
    internal static Func<int, float> ScaleMultiplierProvider;

    private sealed class MailboxSlot
    {
#if BIE && IL2CPP && !ANDROID
        internal Il2CppFastRead.SemiCrpcStamp Registration;
#endif
        internal Farmhouse Farm;
        internal Kingdom Kingdom;
        internal NetworkPostbox Postbox;
        internal GameObject Root;
        internal PayableComponent Payable;
        internal CRPCHeader Header;
        internal IntPtr Owner;
        internal Il2CppSystem.Action<Player> OnPay;
        internal Il2CppSystem.Action<Player> OnStarted;
        internal readonly FarmMailboxPaymentReceipt Receipt = new();
        internal Player Payer;
        internal Wallet PaymentWallet;
        internal FarmMailboxActorState Actor;
        internal SpriteRenderer BoxRenderer;
        internal SpriteRenderer PigeonRenderer;
        internal Transform PigeonTransform;
        internal Sprite BoxFrame;
        internal Sprite PigeonFrame;
        internal bool? LastFacingRight;
        internal float LastScaleY = float.NaN;
        internal float LastAlpha = float.NaN, LastPigeonX = float.NaN, LastPigeonY = float.NaN;
        internal Vector3 Anchor;
        internal int Style;
        internal bool Seen;
        internal bool Retiring;
        internal bool Cleaning;
        internal bool Retired;
        internal bool WalletFault;
    }

    private static readonly Dictionary<IntPtr, MailboxSlot> Farms = new();
    private static readonly Dictionary<IntPtr, MailboxSlot> Owners = new();
    private static readonly List<IntPtr> Removed = new();
    private static Il2CppReferenceArray<Farmhouse> _farmSnapshot;
    private static World _world;
    private static Kingdom _kingdom;
    private static Transform _layer;
    private static NetworkPostbox _postbox;
    private static float _nextScan;
    private static bool _bankerReady;
    private static bool _tickFaultLogged;
    private static bool _cleanupFaultLogged;
    private static int _saveDepth;

    // The synchronous native Save can begin and end between two driver ticks.
    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
    private static class SavePatch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static void Prefix(out bool __state)
        {
            __state = true;
            _saveDepth++;
            _bankerReady = false;
            foreach (MailboxSlot slot in Farms.Values)
            {
                if (slot.Retiring || slot.Payable == null) continue;
                try
                {
                    if (!slot.Payable.forceBlockPayment) slot.Payable.forceBlockPayment = true;
                    CancelPending(slot);
                }
                catch (Exception e) { Warn("cancel before save", e); }
            }
        }

        [HarmonyFinalizer]
        private static void Finalizer(bool __state)
        {
            if (__state) _saveDepth--;
        }
    }

    internal static void Tick()
    {
        try { TickCore(); }
        catch (Exception e)
        {
            if (!_tickFaultLogged)
            {
                _tickFaultLogged = true;
                Warn("update", e);
            }
            Clear("runtime-fault");
        }
    }

    internal static int CountLiveSpecies(bool albatross)
    {
        int count = 0;
        foreach (MailboxSlot slot in Farms.Values)
            if (!slot.Retiring && !slot.Retired && Live(slot.Root)
                && FarmMailboxPolicy.IsAlbatrossStyle(slot.Style) == albatross)
                count++;
        return count;
    }

    private static void TickCore()
    {
        if (!TryContext(out World world, out Kingdom kingdom, out Transform layer,
                out NetworkPostbox postbox, out Game.State state, observeFrame: true))
        {
            Clear("context-lost");
            return;
        }
        if (!Same(_world, world) || !Same(_kingdom, kingdom) || !Same(_layer, layer) || !Same(_postbox, postbox))
        {
            Clear("world-changed");
            if (Farms.Count != 0) return; // Old context retains teardown responsibility.
            _world = world;
            _kingdom = kingdom;
            _layer = layer;
            _postbox = postbox;
        }

#if BIE && IL2CPP && !ANDROID
        bool playing = state == Game.State.Playing && FrameWorldContext.TimeScale > 0f;
        bool saving = _saveDepth != 0 || FrameWorldContext.IsSavingGame;
        float dt = playing ? FrameWorldContext.DeltaTime : 0f;
#else
        bool playing = state == Game.State.Playing && Il2CppFastRead.TimeScale() > 0f;
#if IL2CPP
        bool saving = _saveDepth != 0 || Il2CppFastRead.IsSavingGame();
#else
        bool saving = _saveDepth != 0 || IslandSaveData.isSavingGame;
#endif
        float dt = playing ? Il2CppFastRead.DeltaTime() : 0f;
#endif
        PruneSlots(checkSnapshot: false);
        if (Farms.Count == 0) _bankerReady = false;

#if BIE && IL2CPP && !ANDROID
        float now = FrameWorldContext.UnscaledTime;
#else
        float now = Il2CppFastRead.UnscaledTimeNow();
#endif
        if (playing && !saving && now >= _nextScan)
        {
            _nextScan = now + FarmScanInterval;
            SyncFarmhouses();
            _bankerReady = Farms.Count != 0
                && CoinCourierBankScope.TryGetCurrentAuthorityBanker(kingdom, out _, out _);
        }

        foreach (MailboxSlot slot in Farms.Values)
        {
            if (slot.Retiring) continue;
            if (saving)
            {
                slot.Payable.forceBlockPayment = true;
                CancelPending(slot);
            }
            else
            {
                ReleaseFinishedReceipt(slot);
            }

            if (dt > 0f && float.IsFinite(dt))
            {
                slot.Actor.Tick(dt);
                Render(slot);
            }
            else SyncScale(slot);

            bool blocked = !playing || saving || !_bankerReady || !slot.Actor.IsAcceptingPayment || slot.WalletFault;
            if (slot.Payable.forceBlockPayment != blocked) slot.Payable.forceBlockPayment = blocked;
        }
        FarmMailboxVisuals.Tick(dt);
    }

    private static bool TryContext(out World world, out Kingdom kingdom, out Transform layer,
        out NetworkPostbox postbox, out Game.State state, bool observeFrame = false)
    {
        world = null;
        kingdom = null;
        layer = null;
        postbox = null;
        state = default;
#if BIE && IL2CPP && !ANDROID
        if (observeFrame && FrameWorldContext.Frame >= 0)
        {
            if (ModConfig.Enabled?.Value != true || FrameWorldContext.IsOnline || !FrameWorldContext.HasWorldAuth)
                return false;
            state = FrameWorldContext.State;
            if (state != Game.State.Playing && state != Game.State.Menu) return false;
            world = FrameWorldContext.World;
            kingdom = FrameWorldContext.Kingdom;
            layer = FrameWorldContext.Layer;
            postbox = Il2CppFastRead.NetworkPostboxInst();
            return Live(kingdom) && FrameWorldContext.LayerActive(layer) && postbox != null;
        }
#endif
        if (ModConfig.Enabled?.Value != true || Il2CppFastRead.IsOnline() || !Il2CppFastRead.HasWorldAuth())
            return false;
#if IL2CPP
        Managers managers = Il2CppFastRead.ManagersInst();
#else
        Managers managers = Managers.Inst;
#endif
        if (!Live(managers)) return false;
        Game game = managers.game;
        if (!Live(game)) return false;
        state = Il2CppFastRead.GameState(game);
        if (state != Game.State.Playing && state != Game.State.Menu) return false;
        world = managers.world;
        kingdom = managers.kingdom;
        layer = Live(world) ? world.gameLayer : null;
        postbox = Il2CppFastRead.NetworkPostboxInst();
#if BIE && IL2CPP && !ANDROID
        var root = FrameWorldContext.LiveLayerRoot(layer);
#else
        var root = Live(layer) ? layer.gameObject : null;
#endif
        return Live(kingdom) && Live(root) && Il2CppFastRead.ActiveInHierarchy(root) && postbox != null;
    }

    private static bool Live(UnityEngine.Object value)
#if IL2CPP
        => Il2CppFastRead.IsLive(value);
#else
        => value != null;
#endif

    private static bool Same(UnityEngine.Object left, UnityEngine.Object right)
        => Live(left) && Live(right) && Same((Il2CppObjectBase)left, right);

    private static bool Same(Il2CppObjectBase left, Il2CppObjectBase right)
        => left != null && right != null && left.Pointer != IntPtr.Zero && left.Pointer == right.Pointer;

    private static void SyncFarmhouses()
    {
        var farms = _kingdom._farmHouses;
        int count = farms?.Count ?? 0;
        if (count > 0)
        {
            if (_farmSnapshot == null || _farmSnapshot.Length < count)
                _farmSnapshot = new Il2CppReferenceArray<Farmhouse>((long)count);
            farms.CopyTo(_farmSnapshot);
        }
        foreach (MailboxSlot slot in Farms.Values) slot.Seen = false;
        for (int i = 0; i < count; i++)
        {
            Farmhouse farm = _farmSnapshot[i];
            if (Live(farm) && Farms.TryGetValue(farm.Pointer, out MailboxSlot slot))
                slot.Seen = Eligible(farm) && HeaderMatches(slot, observeFrame: true);
        }
        PruneSlots(checkSnapshot: true);
        try
        {
            for (int i = 0; i < count; i++)
            {
                Farmhouse farm = _farmSnapshot[i];
                if (Live(farm) && !Farms.ContainsKey(farm.Pointer) && Eligible(farm))
                    Create(farm);
            }
        }
        finally
        {
            for (int i = 0; i < count; i++) _farmSnapshot[i] = null;
        }
    }

    private static bool Eligible(Farmhouse farm)
#if IL2CPP
        => Il2CppFastRead.ComponentActiveInHierarchy(farm) && Il2CppFastRead.ComponentIsInLayer(farm, _layer)
#else
        => farm != null && farm.gameObject.activeInHierarchy && farm.transform.IsChildOf(_layer)
#endif
            && FarmMailboxPolicy.IsEligibleFarmhouse(farm.level, farm.isStable);

    private static void PruneSlots(bool checkSnapshot)
    {
        foreach (var pair in Farms)
        {
            MailboxSlot slot = pair.Value;
            if (slot.Retiring || !Live(slot.Farm) || !Live(slot.Root) || !Live(slot.Payable)
                || (checkSnapshot && !slot.Seen))
                Retire(slot, "farm-removed");
            if (slot.Retired) Removed.Add(pair.Key);
        }
        foreach (IntPtr key in Removed) Farms.Remove(key);
        Removed.Clear();
    }

    private static bool TryResolveGroundY(float x, out float groundY)
    {
        groundY = 0f;
        BoxCollider2D ground = World.GroundCollider;
        GameObject layerRoot = Live(_layer) ? _layer.gameObject : null;
        if (!Live(ground) || !Live(layerRoot) || !ground.enabled) return false;

        GameObject groundGo = ground.gameObject;
        if (!Live(groundGo) || !groundGo.activeInHierarchy
            || groundGo.scene.handle != layerRoot.scene.handle || ground.isTrigger) return false;

        Transform groundTransform = ground.transform;
        if (!Live(groundTransform)) return false;
        Quaternion rot = groundTransform.rotation;
        bool axisAligned = Math.Abs(rot.x) <= 1e-4f && Math.Abs(rot.y) <= 1e-4f
            && Math.Abs(rot.z) <= 1e-4f && Math.Abs(Math.Abs(rot.w) - 1f) <= 1e-4f;
        if (!axisAligned) return false;

        // The bounds top is the surface of this axis-aligned box, not a hit from a nearby trigger.
        Bounds bounds = ground.bounds;
        Vector3 min = bounds.min, max = bounds.max;
        return FarmMailboxGrounding.TryResolveGroundY(hasCollider: true, enabled: true, activeInHierarchy: true,
            sameScene: true, isTrigger: false, axisAligned: true, x, min.x, max.x, min.y, max.y, out groundY);
    }

    private static void Create(Farmhouse farm)
    {
        float campX = _kingdom.campfirePosition;
        Vector3 position = farm.transform.position;
        if (!float.IsFinite(position.x) || !float.IsFinite(campX)) return;
        float x = FarmMailboxPolicy.ComputeMailboxX(position.x, campX);
        if (!TryResolveGroundY(x, out float y)) return;
        float rawLayerZ = Live(_layer) ? _layer.position.z : position.z;
        if (!FarmMailboxGrounding.TryResolveLayerDepths(rawLayerZ, out float mailboxZ, out float pigeonZ)) return;
        SpriteRenderer reference = FindRenderer(farm);
        var anchor = new Vector3(x, y, mailboxZ);
        int style = FarmMailboxPolicy.SelectStyleIndex(position.x, campX);

        var slot = new MailboxSlot
        {
            Farm = farm,
            Kingdom = _kingdom,
            Postbox = _postbox,
            Anchor = anchor,
            Style = style,
            Actor = new FarmMailboxActorState(x, y, unchecked((uint)BitConverter.SingleToInt32Bits(x - campX)), style),
            BoxFrame = FarmMailboxVisuals.Mailbox(style, 0),
            PigeonFrame = FarmMailboxVisuals.Pigeon(style, 0),
        };

        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(FarmMailboxPayOwner)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(FarmMailboxPayOwner),
                new RegisterTypeOptions { Interfaces = new[] { typeof(IPayableComponentOwner) } });

        Farms.Add(farm.Pointer, slot);
        try
        {
            slot.Root = new GameObject("KEM_FarmMailbox");
            slot.Root.SetActive(false);
            slot.Root.transform.SetParent(_layer, false);
            slot.Root.transform.position = anchor;
            slot.Root.AddComponent<CRPCStamp>();

            slot.BoxRenderer = slot.Root.AddComponent<SpriteRenderer>();
            slot.BoxRenderer.sprite = slot.BoxFrame;
            SetAppearance(slot.BoxRenderer, reference, FarmMailboxGrounding.BoxSortingOrderOffset);

            var pigeon = new GameObject("KEM_FarmPigeon");
            slot.PigeonTransform = pigeon.transform;
            slot.PigeonTransform.SetParent(slot.Root.transform, false);
            slot.PigeonTransform.position = new Vector3(x, y, pigeonZ);
            slot.PigeonRenderer = pigeon.AddComponent<SpriteRenderer>();
            slot.PigeonRenderer.sprite = slot.PigeonFrame;
            SetAppearance(slot.PigeonRenderer, slot.BoxRenderer, FarmMailboxGrounding.PigeonSortingOrderOffset);
            Render(slot);

            var owner = slot.Root.AddComponent<FarmMailboxPayOwner>();
            slot.Owner = owner.Pointer;
            slot.OnPay = (Il2CppSystem.Action<Player>)((Player player) => OnPay(slot, player));
            slot.OnStarted = (Il2CppSystem.Action<Player>)((Player player) => OnStarted(slot, player));
            Owners.Add(slot.Owner, slot);

            slot.Payable = slot.Root.AddComponent<PayableComponent>();
            slot.Payable.forceBlockPayment = true;
            slot.Payable.Init(owner.Cast<IPayableComponentOwner>());
            slot.Payable.Price = FarmMailboxPolicy.PostageCoins;
            slot.Payable.Currency = CurrencyType.Coins;
            slot.Payable.priceIncrease = 0;
            slot.Payable.indicatorSpacing = 0.4f;
            slot.Payable.indicatorOffset = new Vector2(0f, 0.25f);
            slot.Payable.playerPayDistance = 0.85f;
            slot.Payable.playerPayPointOffset = Vector2.zero;
            slot.Payable.repositionInSplitScreen = false;
            slot.Payable.payablePlacementExclusionOffset = Vector2.zero;
            slot.Payable.payablePlacementExclusionDistance = 0f;
            slot.Payable.glowOnSelect = false;
            slot.Payable.needsNewNetId = false;
#if MONO
            slot.Payable.OnTransactionStartedCallback += slot.OnStarted;
#else
            slot.Payable.add_OnTransactionStartedCallback(slot.OnStarted);
#endif

            var ownerInterface = owner.Cast<IPayableComponentOwner>();
            if (ownerInterface.OnPay == null || ownerInterface.CanPay(null)
                || ownerInterface.IsLocked(null, out LockIndicator.LockReason reason)
                || reason != LockIndicator.LockReason.NotLocked)
                throw new InvalidOperationException("Mailbox payment owner interface mismatch");

            slot.Header = slot.Postbox.RegisterObject(slot.Root, CRPCType.SemiStatic);
            if (!HeaderMatches(slot)) throw new InvalidOperationException("Mailbox payment header mismatch");
            slot.Root.SetActive(true);
        }
        catch
        {
            Retire(slot, "create-failed");
            throw;
        }
    }

    private static SpriteRenderer FindRenderer(Farmhouse farm)
    {
        SpriteRenderer renderer = VisibleRenderer(farm);
        if (renderer != null) return renderer;

        var payables = Managers.Inst.payables;
        var all = payables == null ? null : payables.AllPayables;
        for (int i = 0; all != null && i < all.Length; i++)
        {
            Payable payable = all[i];
            if (payable == null || !payable.isActiveAndEnabled || !payable.transform.IsChildOf(_layer)) continue;
            PayableShop shop = payable.TryCast<PayableShop>();
            if (shop == null) continue;
            renderer = VisibleRenderer(shop);
            if (renderer != null) return renderer;
        }
        return null;
    }

    private static SpriteRenderer VisibleRenderer(Component root)
    {
        var renderers = root.GetComponentsInChildren<SpriteRenderer>(false);
        for (int i = 0; renderers != null && i < renderers.Length; i++)
        {
            SpriteRenderer renderer = renderers[i];
            if (renderer != null && renderer.enabled && renderer.sprite != null && renderer.color.a > 0f)
                return renderer;
        }
        return null;
    }

    private static void SetAppearance(SpriteRenderer renderer, SpriteRenderer reference, int orderOffset)
    {
        if (reference != null)
        {
            renderer.sharedMaterial = reference.sharedMaterial;
            renderer.sortingLayerID = reference.sortingLayerID;
        }
        renderer.sortingOrder = (reference != null ? reference.sortingOrder : 0) + orderOffset;
    }

    private static void SyncScale(MailboxSlot slot)
    {
        float scaleY = FarmMailboxPolicy.SanitizeScaleY(ScaleMultiplierProvider?.Invoke(slot.Style) ?? 1f);
        if (slot.LastScaleY == scaleY) return;
        // This child owns its unit X/Z scale. Render flips the sprite, not the transform.
        var scale = new Vector3(1f, scaleY, 1f);
#if IL2CPP
        Il2CppFastRead.TransformSetLocalScale(slot.PigeonTransform, scale);
#else
        slot.PigeonTransform.localScale = scale;
#endif
        slot.LastScaleY = scaleY;
    }

    private static void Render(MailboxSlot slot)
    {
        SyncScale(slot);
        var actor = slot.Actor;
        Sprite box = FarmMailboxVisuals.Mailbox(slot.Style, actor.MailboxVisualState);
        if (!ReferenceEquals(slot.BoxFrame, box))
        {
            slot.BoxRenderer.sprite = box;
            slot.BoxFrame = box;
        }
#if IL2CPP
        if (Il2CppFastRead.RendererEnabled(slot.PigeonRenderer) != actor.PigeonVisible)
            Il2CppFastRead.RendererSetEnabled(slot.PigeonRenderer, actor.PigeonVisible);
#else
        if (slot.PigeonRenderer.enabled != actor.PigeonVisible)
            slot.PigeonRenderer.enabled = actor.PigeonVisible;
#endif
        if (!actor.PigeonVisible) return;

        Sprite pigeon = FarmMailboxVisuals.Pigeon(slot.Style, actor.PigeonFrame);
        if (!ReferenceEquals(slot.PigeonFrame, pigeon))
        {
            slot.PigeonRenderer.sprite = pigeon;
            slot.PigeonFrame = pigeon;
        }
        bool facingRight = actor.FacingRight;
        if (slot.LastFacingRight != facingRight)
        {
#if IL2CPP
            Il2CppFastRead.SpriteSetFlipX(slot.PigeonRenderer, !facingRight);
#else
            slot.PigeonRenderer.flipX = !facingRight;
#endif
            slot.LastFacingRight = facingRight;
        }
        float alpha = actor.PigeonAlpha;
        if (slot.LastAlpha != alpha)
        {
#if IL2CPP
            Il2CppFastRead.SpriteSetColor(slot.PigeonRenderer, new Color(1f, 1f, 1f, alpha));
#else
            slot.PigeonRenderer.color = new Color(1f, 1f, 1f, alpha);
#endif
            slot.LastAlpha = alpha;
        }
        float x = actor.PigeonX, y = actor.PigeonY;
        if (slot.LastPigeonX != x || slot.LastPigeonY != y)
        {
            var position = new Vector3(x, y, slot.Anchor.z + FarmMailboxGrounding.PigeonDepthOffset);
#if IL2CPP
            Il2CppFastRead.TransformSetPosition(slot.PigeonTransform, position);
#else
            slot.PigeonTransform.position = position;
#endif
            slot.LastPigeonX = x;
            slot.LastPigeonY = y;
        }
    }

    private static bool HeaderMatches(MailboxSlot slot, bool observeFrame = false)
    {
#if BIE && IL2CPP && !ANDROID
        return Il2CppFastRead.SemiCrpcHeaderMatches(ref slot.Registration, slot.Postbox, slot.Header, slot.Root, slot.Payable, observeFrame, requireSemiStatic: true);
#else
        if (!Same(slot.Postbox, NetworkPostbox.Instance) || slot.Header == null
            || slot.Root == null || slot.Payable == null || !Same(slot.Payable.parentHeaderRef, slot.Header)
            || !Same(slot.Header.referencedGO, slot.Root) || slot.Header.NetID == 0
            || slot.Header.HeaderType != CRPCType.SemiStatic
            || slot.Header.RemoteMethodList == null || slot.Header.RemoteMethodList.Count < 3) return false;

        return slot.Postbox.MasterSemiCRPCHLookup.TryGetValue(slot.Root, out var found) && Same(found, slot.Header)
            && slot.Postbox.SemiStaticObjects.TryGetValue(slot.Header.NetID, out var indexed) && Same(indexed, slot.Header);
#endif
    }

    internal static Il2CppSystem.Action<Player> PayCallback(IntPtr owner)
        => Owners.TryGetValue(owner, out MailboxSlot slot) ? slot.OnPay : null;

    internal static bool CanPay(IntPtr owner, Player player)
    {
        try
        {
            if (!Owners.TryGetValue(owner, out MailboxSlot slot)
                || !PaymentContext(slot) || !IsLocalPlayer(slot.Kingdom, player)
#if MONO
                || !CoinCourierBankScope.TryGetCurrentAuthorityBanker(slot.Kingdom, out var banker, out _)
                || !BankTransactions.TryReadCourierStash(banker, out _))
#else
                || !CoinCourierBankScope.TryGetCurrentAuthorityBanker(slot.Kingdom, out _, out _))
#endif
                return false;

            Wallet wallet = player.wallet;
            if (wallet == null) return false;
            int coins = wallet.Coins;
            long payer = player.Pointer.ToInt64();
            if (player._payState == Player.PayState.Completed)
                return Same(player._completingPayable, slot.Payable) && slot.Receipt.IsArmedFor(payer)
                    && Same(wallet, slot.PaymentWallet) && FloatingCoins(player) == FarmMailboxPolicy.PostageCoins
                    && coins > 0;
            if (slot.Receipt.Payer != 0)
                return slot.Receipt.IsArmedFor(payer) && Same(wallet, slot.PaymentWallet) && coins > 0;

            return FarmMailboxPolicy.CanStartDeposit(true, true, true, false, true, slot.Actor.Phase, coins);
        }
        catch { return false; }
    }

#if MONO
    internal static bool IsLocked(IntPtr owner, Player player, out LockIndicator.LockReason reason)
    {
        bool locked = player != null && (!Owners.TryGetValue(owner, out MailboxSlot slot)
            || slot.Retiring || slot.WalletFault || !slot.Actor.IsAcceptingPayment);
        reason = locked ? LockIndicator.LockReason.Base : LockIndicator.LockReason.NotLocked;
        return locked;
    }
#else
    internal static bool IsLocked(IntPtr owner, Player player, IntPtr reason)
    {
        if (reason == IntPtr.Zero) return true;
        bool locked = player != null && (!Owners.TryGetValue(owner, out MailboxSlot slot)
            || slot.Retiring || slot.WalletFault || !slot.Actor.IsAcceptingPayment);
        Marshal.WriteInt32(reason, (int)(locked ? LockIndicator.LockReason.Base : LockIndicator.LockReason.NotLocked));
        return locked;
    }
#endif

    private static bool PaymentContext(MailboxSlot slot)
        => !slot.Retiring && !slot.WalletFault && slot.Actor.IsAcceptingPayment
            && _saveDepth == 0 && !IslandSaveData.isSavingGame && Il2CppFastRead.TimeScale() > 0f
            && TryContext(out World world, out Kingdom kingdom, out Transform layer,
                out NetworkPostbox postbox, out Game.State state)
            && state == Game.State.Playing && Same(world, _world) && Same(kingdom, slot.Kingdom)
            && Same(layer, _layer) && Same(postbox, slot.Postbox) && Eligible(slot.Farm)
            && slot.Root != null && slot.Root.activeInHierarchy && HeaderMatches(slot);

    private static bool IsLocalPlayer(Kingdom kingdom, Player player)
        => kingdom != null && player != null && player.hasLocalAuthority && player.gameObject.activeInHierarchy
            && (Same(kingdom.playerOne, player) || Same(kingdom.playerTwo, player));

    private static int FloatingCoins(Player player) => player._floatingCurrency?.Count ?? 0;

    private static void OnStarted(MailboxSlot slot, Player player)
    {
        if (!CanPay(slot.Owner, player) || !Same(player.selectedPayable, slot.Payable)) return;
        if (slot.Receipt.TryArm(player.Pointer.ToInt64()))
        {
            slot.Payer = player;
            slot.PaymentWallet = player.wallet;
        }
    }

    private static void OnPay(MailboxSlot slot, Player player)
    {
        try
        {
            if (player == null || !Same(player._completingPayable, slot.Payable)) return;
            long payer = player.Pointer.ToInt64();
            if (slot.Receipt.WasConsumedBy(payer)) return;
            bool completed = player._payState == Player.PayState.Completed;
            int floating = FloatingCoins(player);
            Wallet wallet = slot.PaymentWallet;
            if (!Same(wallet, player.wallet) || !slot.Receipt.Consume(payer, completed, floating))
            {
                if (completed && floating != 0) Cancel(slot, player);
                return;
            }

            Banker banker = null;
            int remaining = Math.Max(0, wallet.Coins);
            int deposited = 0;
            int updated = 0;
            bool indeterminate = false;
            if (remaining > 0 && IsLocalPlayer(slot.Kingdom, player) && PaymentContext(slot)
                && CoinCourierBankScope.TryGetCurrentAuthorityBanker(slot.Kingdom, out banker, out _))
                deposited = BankTransactions.DepositFromPlayerMailbox(banker, remaining, out updated, out indeterminate);

            if (indeterminate)
                throw new InvalidOperationException("Treasury write could not be verified");
            if (deposited <= 0)
            {
                RefundPostage(player, wallet);
                // Keep the consumed marker until native Completed has unwound, including refund callbacks.
                return;
            }

            try { wallet.RemoveCurrency(CurrencyType.Coins, deposited); }
            catch (Exception e) { Warn("wallet debit", e); }

            int afterDebit = wallet.Coins;
            if (afterDebit != remaining - deposited)
            {
                if (afterDebit != remaining || !BankTransactions.TryReversePlayerMailboxDeposit(banker, updated, deposited))
                    throw new InvalidOperationException("Wallet debit could not be reconciled");
                RefundPostage(player, wallet);
                return;
            }

            BankTransactions.ObservePlayerMailboxDeposit(banker, updated);
            slot.Payable.forceBlockPayment = true;
            slot.Actor.BeginDelivery(slot.Anchor.x, slot.Anchor.y, slot.Kingdom.campfirePosition);
            Log("deposited=" + deposited);
            ShowDeposit(slot, banker, player, deposited);
        }
        catch (Exception e)
        {
            // An exception can arrive after a native wallet write. Freeze this slot to avoid retrying it.
            slot.WalletFault = true;
            if (slot.Payable != null) slot.Payable.forceBlockPayment = true;
            Warn("payment", e);
        }
    }

    private static void RefundPostage(Player player, Wallet wallet)
    {
        if (Wallet.InfiniteMoney) return;
        if (FarmMailboxPolicy.CanRefundPostageToWallet(wallet.TotalCapacity, wallet.TotalCurrency, wallet.Coins))
            wallet.AddCurrency(CurrencyType.Coins, FarmMailboxPolicy.PostageCoins);
        else
            // Native AddCurrency clamps at capacity. Return the original floating coins if the purse refilled.
            player.DropFloatingCurrency();
    }

    private static void ShowDeposit(MailboxSlot slot, Banker banker, Player player, int deposited)
    {
        try { banker.dropoffSound?.Play(slot.Anchor, false, false, false); }
        catch (Exception e) { Warn("dropoff sound", e); }

        try
        {
            Render(slot);
            Vector3 origin = player.transform.position + new Vector3(0f, 0.9f, 0f);
            FarmMailboxVisuals.ShowDeposit(_layer, slot.BoxRenderer, origin, slot.Anchor, deposited);
        }
        catch (Exception e) { Warn("deposit effects", e); }
    }

    private static void ReleaseFinishedReceipt(MailboxSlot slot)
    {
        Player payer = slot.Payer;
        if (slot.Receipt.Payer == 0) return;
        if (Live(payer) && payer._payState != Player.PayState.None
            && (Same(payer._completingPayable, slot.Payable) || Same(payer.selectedPayable, slot.Payable)))
        {
            if (slot.Receipt.WasConsumedBy(payer.Pointer.ToInt64())) return;
            if (IsLocalPlayer(slot.Kingdom, payer) && Same(payer.wallet, slot.PaymentWallet)) return;
            Cancel(slot, payer);
        }
        slot.Receipt.Reset();
        slot.Payer = null;
        slot.PaymentWallet = null;
    }

    private static void CancelPending(MailboxSlot slot)
    {
        Player payer = slot.Payer;
        Cancel(slot, payer);
        if (slot.Kingdom == null) return;
        Player first = slot.Kingdom.playerOne;
        Player second = slot.Kingdom.playerTwo;
        if (!Same(payer, first)) Cancel(slot, first);
        if (!Same(payer, second)) Cancel(slot, second);
        ReleaseFinishedReceipt(slot);
    }

    private static void Cancel(MailboxSlot slot, Player player)
    {
        if (player == null || !player.hasLocalAuthority || slot.Payable == null
            || slot.Receipt.WasConsumedBy(player.Pointer.ToInt64())) return;
        Payable completing = player._completingPayable;
        bool selected = Same(player.selectedPayable, slot.Payable);
        bool isCompleting = Same(completing, slot.Payable);
        // Floating coins belong to the completing payable when it exists.
        if (!isCompleting && (!selected || completing != null)) return;
        player.CancelTransaction();
        player.DropFloatingCurrency();
        if (isCompleting && Same(player._completingPayable, slot.Payable)) player._completingPayable = null;
        if (selected && Same(player.selectedPayable, slot.Payable)) player.DeselectPayable();
    }

    internal static void OnOwnerDisabled(IntPtr owner)
    {
        if (Owners.TryGetValue(owner, out MailboxSlot slot)) Retire(slot, "owner-disabled");
    }

    private static void Retire(MailboxSlot slot, string reason)
    {
        if (slot.Cleaning || slot.Retired) return;
        slot.Retiring = slot.Cleaning = true;
        try
        {
            if (slot.Payable != null)
            {
                slot.Payable.forceBlockPayment = true;
                CancelPending(slot);
                if (slot.OnStarted != null)
                {
#if MONO
                    slot.Payable.OnTransactionStartedCallback -= slot.OnStarted;
#else
                    slot.Payable.remove_OnTransactionStartedCallback(slot.OnStarted);
#endif
                    slot.OnStarted = null;
                }
            }
            DeregisterHeader(slot);

            if (slot.Owner != IntPtr.Zero) Owners.Remove(slot.Owner);
            if (slot.Root != null)
            {
                slot.Root.SetActive(false);
                Object.Destroy(slot.Root);
            }
            slot.Receipt.Reset();
            slot.Payer = null;
            slot.PaymentWallet = null;
            slot.Retired = true;
        }
        catch (Exception e)
        {
            if (!_cleanupFaultLogged)
            {
                _cleanupFaultLogged = true;
                Warn("cleanup (" + reason + ")", e);
            }
        }
        finally { slot.Cleaning = false; }
    }

    private static void DeregisterHeader(MailboxSlot slot)
    {
        if (slot.Postbox == null || ReferenceEquals(slot.Root, null)) return;
        var lookup = slot.Postbox.MasterSemiCRPCHLookup;
        var byId = slot.Postbox.SemiStaticObjects;
        lookup.TryGetValue(slot.Root, out CRPCHeader registered);
        CRPCHeader header = slot.Header;
        if (header == null && registered != null && Same(registered.referencedGO, slot.Root))
            header = registered; // Native registration can throw after publishing its root entry.
        if (header == null || header.HeaderType != CRPCType.SemiStatic) return;
        bool ownsRoot = Same(registered, header);
        bool ownsId = byId.TryGetValue(header.NetID, out CRPCHeader indexed) && Same(indexed, header);
        if (ownsRoot && ownsId)
            slot.Postbox.DeregisterObject(slot.Root, header.NetID, CRPCType.SemiStatic);
        else
        {
            // A partial registration or reused ID must not remove another object's entry.
            if (ownsRoot) lookup.Remove(slot.Root);
            if (ownsId) byId.Remove(header.NetID);
        }
    }

    internal static void Clear(string reason)
    {
        if (ReferenceEquals(_world, null) && Farms.Count == 0) return;
        foreach (MailboxSlot slot in Farms.Values) Retire(slot, reason);
        PruneSlots(checkSnapshot: false);
        FarmMailboxVisuals.Clear();
        _world = null;
        _kingdom = null;
        _layer = null;
        _postbox = null;
        _farmSnapshot = null;
        _nextScan = 0f;
        _bankerReady = false;
    }

    internal static void DrawPopups() => FarmMailboxVisuals.DrawPopups();

    private static void Log(string message)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogInfo("[FarmMailbox] " + message); }
        catch (Exception) { }
    }

    private static void Warn(string stage, Exception error)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[FarmMailbox] " + stage + ": " + error); }
        catch (Exception) { }
    }
}

#if MONO
public sealed class FarmMailboxPayOwner : MonoBehaviour, IPayableComponentOwner
#else
public sealed class FarmMailboxPayOwner : MonoBehaviour
#endif
{
#if IL2CPP
    public FarmMailboxPayOwner(IntPtr pointer) : base(pointer) { }
#endif

#if MONO
    public Il2CppSystem.Action<Player> OnPay => FarmMailboxRuntime.PayCallback(this.Pointer);
#else
    public Il2CppSystem.Action<Player> OnPay => FarmMailboxRuntime.PayCallback(Pointer);
#endif
#if MONO
    public bool CanPay(Player player) => FarmMailboxRuntime.CanPay(this.Pointer, player);
#else
    public bool CanPay(Player player) => FarmMailboxRuntime.CanPay(Pointer, player);
#endif
#if MONO
    public bool IsLocked(Player player, out LockIndicator.LockReason reason)
#if MONO
        => FarmMailboxRuntime.IsLocked(this.Pointer, player, out reason);
#else
        => FarmMailboxRuntime.IsLocked(Pointer, player, out reason);
#endif
#else
#if MONO
    public bool IsLocked(Player player, IntPtr reason) => FarmMailboxRuntime.IsLocked(this.Pointer, player, reason);
#else
    public bool IsLocked(Player player, IntPtr reason) => FarmMailboxRuntime.IsLocked(Pointer, player, reason);
#endif
#endif
#if MONO
    public void OnDisable() => FarmMailboxRuntime.OnOwnerDisabled(this.Pointer);
#else
    public void OnDisable() => FarmMailboxRuntime.OnOwnerDisabled(Pointer);
#endif
}
