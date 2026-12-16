using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class FarmPastureRuntime
{
    private sealed class Slot
    {
        internal Farmhouse Farm;
        internal int FarmKey;
        internal FarmPastureSite Site;
        internal bool Seen;
        internal GameObject SignRoot, PenRoot;
        internal NetworkPostbox Postbox;
        internal CRPCHeader Header;
        internal PayableComponent Payable;
        internal SpriteRenderer Sign;
        internal bool SignSelected, SignInWind;
        internal CustomShopLighting SignLight, PenLight;
        internal FarmPastureCycle Cycle;
        internal FarmPastureVisuals.View View;
        internal IntPtr Owner, PayablePointer;
        internal Il2CppSystem.Action<Player> PayCallback, StartCallback;
        internal Player Payer;
        internal readonly FarmPasturePayment Payment = new FarmPasturePayment();
    }

    private static readonly Dictionary<int, Slot> Slots = new Dictionary<int, Slot>();
    private static readonly Dictionary<IntPtr, Slot> Owners = new Dictionary<IntPtr, Slot>();
    private static readonly Dictionary<IntPtr, Slot> Payables = new Dictionary<IntPtr, Slot>();
    private static readonly List<Slot> PenSlots = new List<Slot>();
    private static readonly List<Slot> SignSlots = new List<Slot>();
    private static readonly List<Slot> PendingSlots = new List<Slot>();
    private static readonly List<Slot> SettledSigns = new List<Slot>();
    private static readonly List<int> Removed = new List<int>();
#if MONO
    private static readonly RaycastHit2D[] GroundHits = new RaycastHit2D[4];
#else
    private static Il2CppStructArray<RaycastHit2D> _groundHits;
#endif
    private static Il2CppReferenceArray<Farmhouse> _farms;
    private static int _farmCount;
    private static World _world;
    private static Kingdom _kingdom;
    private static Game _game;
    private static GlobalSaveData _global;
    private static CampaignSaveData _campaign;
    private static Transform _layer;
    private static int _land, _campaignSlot, _challenge, _notFarmable, _siteMask;
    private static string _campaignKey;
    private static double _nextScan;
    private static bool _hasPendingPayment;
    private static Slot _selectedOne, _selectedTwo;
    private static bool _signsBlocked;
    private static double _nextSignTick;
    private static bool _warned;

    internal static void Tick()
    {
        try { TickWorld(); }
        catch (Exception e) { Warn("tick", e); }
    }

    private static bool Enabled => ModConfig.Enabled?.Value == true && ModConfig.FarmPastureEnabled?.Value == true
        && !NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth;

    internal static bool ShouldBlockNewFarmland(float centerX)
    {
        try
        {
            if (!Enabled) return false;
            var managers = Managers.Inst;
            var game = managers?.game;
            // The native seed and extension paths can run before the first Playing scan.
            if (game == null || game.state is not (Game.State.Loading or Game.State.Intro or Game.State.Playing or Game.State.Menu)
                || managers.world?.gameLayer == null) return false;

            var global = GlobalSaveData._loaded;
            int land = game.currentLand;
            if (global == null || land < 0) return false;
            string key = FarmPasturePersistence.CurrentCampaignKey(global, CampaignSaveData.current);
            if (key == null) return false;

            var farms = FarmPasturePersistence.Enumerate(key, land);
            for (int i = 0; i < farms.Count; i++)
                if (FarmPasturePolicy.OverlapsPlot(farms[i].Site, centerX, FarmPasturePolicy.PlotWidth)) return true;
        }
        catch (Exception e) { Warn("block farmland creation", e); }
        return false;
    }

    private static void TickWorld()
    {
        if (!Enabled)
        {
            if (!ReferenceEquals(_world, null) || Slots.Count != 0) Clear("disabled");
            return;
        }

        var managers = Managers.Inst;
        var game = managers?.game;
        var world = managers?.world;
        var kingdom = managers?.kingdom;
        var layer = world != null ? world.gameLayer : null;
        var global = GlobalSaveData._loaded;
        Game.State state = game != null ? game.state : default;
        if (game == null || world == null || kingdom == null || layer == null || global == null
            || (state != Game.State.Playing && state != Game.State.Menu)
            || !kingdom.HasBorderLoaded || managers.pools == null || managers.payables == null
            || !layer.gameObject.activeInHierarchy)
        {
            if (!ReferenceEquals(_world, null) || Slots.Count != 0) Clear("context-lost");
            return;
        }

        int land = game.currentLand;
        int campaignSlot = global.currentCampaign;
        int challenge = global.currentChallenge;
        if (world != _world || kingdom != _kingdom || layer != _layer || game != _game
            || _global?.Pointer != global.Pointer || _land != land || _campaignSlot != campaignSlot || _challenge != challenge)
        {
            Clear("world-changed");
            _world = world;
            _kingdom = kingdom;
            _layer = layer;
            _game = game;
            _global = global;
            _land = land;
            _campaignSlot = campaignSlot;
            _challenge = challenge;
            _notFarmable = LayerMask.NameToLayer("NotFarmable");
            _siteMask = LayerMask.GetMask("NotFarmable", "NotBuildable", "Forest", "Obstacles");
        }

        double now = AndroidUnityCompat.UnscaledSeconds();
        bool playing = state == Game.State.Playing && Time.timeScale > 0f;
        bool saving = IslandSaveData.isSavingGame;
        bool signsWereBlocked = _signsBlocked;
        if (playing && !saving && now >= _nextScan)
        {
            _nextScan = now + 1d;
            Scan();
        }
        if (Slots.Count == 0) return;

        if (SettledSigns.Count > 0)
        {
            for (int i = SettledSigns.Count - 1; i >= 0; i--)
            {
                Slot slot = SettledSigns[i];
                SettledSigns.RemoveAt(i);
                if (slot.SignRoot != null) RemoveSign(slot);
            }
        }
        if (saving) CancelPendingTransactions();
        if (PendingSlots.Count > 0)
        {
            for (int i = PendingSlots.Count - 1; i >= 0; i--)
                ReleaseFinishedPayment(PendingSlots[i]);
        }

        float dt = playing && !saving ? Time.deltaTime : 0f;
        if (dt > 0f && PenSlots.Count > 0)
        {
            Director director = managers.director;
            bool day = false;
            if (director != null && !director.IsNight)
            {
                var tod = director.CurrentTimesOfDay;
                day = tod == null ? director.IsDaytime : tod.GetDayPhase(director.currentTime) != DayPhase.Night;
            }
            foreach (Slot slot in PenSlots)
            {
                if (slot.PenRoot == null || slot.View == null || !Eligible(slot.Farm)) continue;
                int coins = slot.Cycle.Tick(dt, day);
                if (coins > 0) DropCoins(slot, coins);
                slot.View.Draw(slot.Cycle, dt);
                slot.PenLight?.Tick(true);
            }
        }

        if (SignSlots.Count == 0) return;

        bool blocked = !playing || saving;
        // Scan may initialize a new sign after a blocked period. Existing signs still need the transition.
        if (blocked != _signsBlocked || blocked != signsWereBlocked)
        {
            _signsBlocked = blocked;
            _nextSignTick = 0d;
            foreach (Slot slot in SignSlots)
                if (slot.Payable != null) slot.Payable.forceBlockPayment = blocked;
        }

        Slot sel1 = SelectedSlot(_kingdom.playerOne);
        Slot sel2 = SelectedSlot(_kingdom.playerTwo);
        bool selectionChanged = sel1 != _selectedOne || sel2 != _selectedTwo;
        if (!selectionChanged && now < _nextSignTick) return;

        float signTime = (float)now;
        bool windy = signTime % 5f < 0.6f;
        if (selectionChanged)
        {
            Slot old1 = _selectedOne;
            Slot old2 = _selectedTwo;
            _selectedOne = sel1;
            _selectedTwo = sel2;
            if (old1 != null) RefreshSignVisual(old1, signTime, windy);
            if (old2 != null && old2 != old1) RefreshSignVisual(old2, signTime, windy);
            if (sel1 != null && sel1 != old1 && sel1 != old2) RefreshSignVisual(sel1, signTime, windy);
            if (sel2 != null && sel2 != old1 && sel2 != old2 && sel2 != sel1) RefreshSignVisual(sel2, signTime, windy);
        }

        if (now >= _nextSignTick)
        {
            _nextSignTick = now + 0.20d;
            foreach (Slot slot in SignSlots)
            {
                RefreshSignVisual(slot, signTime, windy);
                slot.SignLight?.Tick(playing);
            }
        }
    }

    private static Slot SelectedSlot(Player player)
    {
        var payable = player?.selectedPayable;
        return payable != null && Payables.TryGetValue(payable.Pointer, out Slot slot) ? slot : null;
    }

    private static void RefreshSignVisual(Slot slot, float signTime, bool windy)
    {
        bool selected = slot == _selectedOne || slot == _selectedTwo;
        bool signInWind = !selected && windy;
        if (slot.SignSelected == selected && slot.SignInWind == signInWind) return;
        FarmPastureVisuals.AnimateSign(slot.Sign, signTime, selected);
        slot.SignSelected = selected;
        slot.SignInWind = signInWind;
    }

    private static bool Eligible(Farmhouse farm)
        => farm != null && farm.level >= 2 && farm.gameObject.activeInHierarchy;

    private static bool CanOfferSign(Farmhouse farm)
        => farm != null && _world != null && FarmPasturePolicy.CanOfferSign(_world.IsWinter, farm.CanSpawnNewFarmland());

    private static void Scan()
    {
        CampaignSaveData campaign = CampaignSaveData.current;
        if (_campaign?.Pointer != campaign?.Pointer && _campaign != null)
        {
            ClearSlots();
            FarmPastureVisuals.Clear();
        }
        _campaign = campaign;
        _campaignKey = FarmPasturePersistence.CurrentCampaignKey(_global, _campaign);
        if (_campaignKey == null || _land < 0 || _notFarmable < 0) return;

        SnapshotFarms();
        foreach (Slot existing in Slots.Values) existing.Seen = false;
        for (int i = 0; i < _farmCount; i++)
        {
            Farmhouse farm = _farms[i];
            if (!Eligible(farm)) continue;
            float x = farm.transform.position.x;
            if (!float.IsFinite(x)) continue;
            int key = FarmPasturePolicy.FarmKeyMilli(x);
            if (Slots.TryGetValue(key, out Slot existing) && existing.Farm == farm)
                existing.Seen = true;
        }

        foreach (Slot slot in Slots.Values)
            if (!slot.Seen) Removed.Add(slot.FarmKey);
        foreach (int key in Removed)
        {
            Retire(Slots[key]);
            Slots.Remove(key);
        }
        Removed.Clear();

        // Install saved exclusion volumes before offering vacant sites to other farms.
        for (int i = 0; i < _farmCount; i++)
        {
            Farmhouse farm = _farms[i];
            if (!Eligible(farm)) continue;
            float x = farm.transform.position.x;
            if (!float.IsFinite(x)) continue;
            int key = FarmPasturePolicy.FarmKeyMilli(x);
            var record = FarmPasturePersistence.Find(_campaignKey, _land, key);
            if (record == null) continue;
            if (Slots.TryGetValue(key, out Slot existing) && existing.PenRoot != null) continue;
            if (existing != null) RemoveSign(existing);
            if (OverlapsExistingFarmland(record.Site)) continue;
            var slot = existing ?? new Slot { Farm = farm, FarmKey = key };
            slot.Seen = true;
            slot.Site = record.Site;
            if (PreparePen(slot))
            {
                Slots[key] = slot;
                ActivatePen(slot);
            }
        }

        if (NetworkPostbox.Instance == null) return;
        for (int i = 0; i < _farmCount; i++)
        {
            Farmhouse farm = _farms[i];
            if (!Eligible(farm)) continue;
            Vector3 position = farm.transform.position;
            if (!float.IsFinite(position.x)) continue;
            int key = FarmPasturePolicy.FarmKeyMilli(position.x);
            if (FarmPasturePersistence.Find(_campaignKey, _land, key) != null) continue;
            Slots.TryGetValue(key, out Slot existing);
            if (existing != null)
            {
                if (HeaderMatches(existing)
                    && TrySite(farm, position, existing.Site.Side, out FarmPastureSite current, out _)
                    && current.SamePlacement(existing.Site)) continue;
                Retire(existing);
                Slots.Remove(key);
            }
            if (ChooseSite(farm, position, out FarmPastureSite site))
            {
                var slot = new Slot { Farm = farm, FarmKey = key, Site = site };
                slot.Seen = true;
                if (CreateSign(slot)) Slots.Add(key, slot);
            }
        }
    }

    private static bool OverlapsExistingFarmland(FarmPastureSite site)
    {
        var fields = _kingdom.Farmlands;
        if (fields == null) return false;
        // Pastures have only a NotFarmable collider. Every Farmland here is native, including Mu Niu plots.
        foreach (Farmland field in fields)
            if (field != null && field.gameObject.activeInHierarchy
                && FarmPasturePolicy.OverlapsPlot(site, field.transform.position.x, FarmPasturePolicy.PlotWidth)) return true;
        return false;
    }

    private static void SnapshotFarms()
    {
        var farms = _kingdom._farmHouses;
        int count = farms?.Count ?? 0;
        if (count > 0 && (_farms == null || _farms.Length < count))
            _farms = new Il2CppReferenceArray<Farmhouse>((long)count);
        if (count > 0) farms.CopyTo(_farms);
        for (int i = count; i < _farmCount; i++) _farms[i] = null;
        _farmCount = count;
    }

    private static bool ChooseSite(Farmhouse farm, Vector3 position, out FarmPastureSite site)
    {
        bool left = TrySite(farm, position, -1, out FarmPastureSite a, out float leftRoom);
        bool right = TrySite(farm, position, 1, out FarmPastureSite b, out float rightRoom);
        site = left && (!right || FarmPasturePolicy.Prefer(a, leftRoom, b, rightRoom)) ? a : b;
        return left || right;
    }

    private static bool TrySite(Farmhouse farm, Vector3 position, int side, out FarmPastureSite site, out float room)
    {
        site = default;
        room = 0f;
        if (!CanOfferSign(farm)) return false;
        Side direction = side < 0 ? Side.Left : Side.Right;
        GameObject wallObject = _kingdom.intactWall[direction];
        var wall = wallObject != null ? wallObject.GetComponent<Wall>() : null;
        if (wall == null || !wall.isIntact) return false;
        float borderX = _kingdom.borderIntact[direction];

        float outer = FarmPasturePolicy.FarmRadius;
        var own = farm.farmlands;
        for (int i = 0, count = own?.Count ?? 0; i < count; i++)
        {
            Farmland field = own[i];
            if (field == null || !field.gameObject.activeInHierarchy) continue;
            float distance = side * (field.transform.position.x - position.x);
            if (distance > 0f) outer = Mathf.Max(outer, distance + FarmPasturePolicy.PlotWidth * 0.5f);
        }

        site = FarmPasturePolicy.Outside(position.x, side, side < 0 ? farm.leftSeedOffset : farm.rightSeedOffset, outer);
        float wallX = wall.transform.position.x;
        if (!FarmPasturePolicy.FitsWall(site, true, wallX) || !FarmPasturePolicy.FitsWall(site, true, borderX))
            return false;

        Side opposite = direction == Side.Left ? Side.Right : Side.Left;
        var oppositeWall = _kingdom.intactWall[opposite]?.GetComponent<Wall>();
        float oppositeLimit = oppositeWall != null && oppositeWall.isIntact
            ? oppositeWall.transform.position.x + side * FarmPasturePolicy.WallClearance
            : _kingdom.campfirePosition;
        if (!(side * (site.NearEdge - oppositeLimit) > 0f)) return false;

        for (int i = 0; i < _farmCount; i++)
        {
            Farmhouse other = _farms[i];
            if (other == null || other == farm || !other.gameObject.activeInHierarchy) continue;
            float x = other.transform.position.x;
            if (FarmPasturePolicy.Overlaps(site, x - FarmPasturePolicy.FarmRadius, x + FarmPasturePolicy.FarmRadius))
                return false;
            var fields = other.farmlands;
            for (int j = 0, fieldCount = fields?.Count ?? 0; j < fieldCount; j++)
            {
                Farmland field = fields[j];
                if (field == null || !field.gameObject.activeInHierarchy) continue;
                if (FarmPasturePolicy.OverlapsPlot(site, field.transform.position.x, FarmPasturePolicy.PlotWidth)) return false;
            }
        }

        foreach (Slot slot in Slots.Values)
            if (slot.Farm != farm && FarmPasturePolicy.Overlaps(site, slot.Site.Min, slot.Site.Max)) return false;

        float groundY = ResolveGroundY(site.Center, position.y);
        if (Physics2D.OverlapArea(new Vector2(site.Min + 0.1f, Mathf.Min(position.y, groundY) + 0.1f),
            new Vector2(site.Max - 0.1f, Mathf.Max(position.y, groundY) + 2.5f), _siteMask) != null) return false;
        room = FarmPasturePolicy.WallRoom(site, wallX);
        return true;
    }

    private static float ResolveGroundY(float x, float farmY)
    {
        var ground = World.GroundCollider;
        if (ground == null) return farmY + 0.875f;
        float top = ground.bounds.max.y;
        if (!float.IsFinite(top)) return farmY + 0.875f;

        try
        {
#if MONO
            var buffer = GroundHits;
#else
            var buffer = _groundHits ??= new Il2CppStructArray<RaycastHit2D>(4);
#endif
            float startY = top + 2f;
            int hits = Physics2D.LinecastNonAlloc(new Vector2(x, startY),
                new Vector2(x, top - 6f), buffer, 1 << ground.gameObject.layer);
            float best = float.NegativeInfinity;
            for (int i = 0; i < hits; i++)
            {
                RaycastHit2D hit = buffer[i];
                if (hit.collider == null) continue;
                float y = startY - hit.distance;
                if (float.IsFinite(y) && y > best) best = y;
            }
            if (float.IsFinite(best)) return best;
        }
        catch (Exception)
        {
            // The collider bounds still provide the ground height if the probe is unavailable.
        }
        return top;
    }

    private static GameObject NewRoot(string name, float x, float y)
    {
        var root = new GameObject(name);
        root.SetActive(false);
        root.transform.SetParent(_layer, false);
        root.transform.position = new Vector3(x, y, _layer.position.z);
        return root;
    }

    private static bool CreateSign(Slot slot)
    {
        try
        {
            FarmPastureVisuals.Prepare(slot.Farm);
#if IL2CPP
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(FarmPasturePayOwner)))
                ClassInjector.RegisterTypeInIl2Cpp(typeof(FarmPasturePayOwner),
                    new RegisterTypeOptions { Interfaces = new[] { typeof(IPayableComponentOwner) } });
#endif
            float groundY = ResolveGroundY(slot.Site.SignX, slot.Farm.transform.position.y);
            slot.SignRoot = NewRoot("KEM_FarmPastureSign", slot.Site.SignX, groundY);
            slot.Sign = FarmPastureVisuals.CreateSign(slot.SignRoot.transform, slot.Site.SignX, groundY, _layer.position.z, false);
            slot.SignRoot.AddComponent<CRPCStamp>();
            var payOwner = slot.SignRoot.AddComponent<FarmPasturePayOwner>();
            slot.Owner = payOwner.Pointer;
            slot.PayCallback = (Il2CppSystem.Action<Player>)((Player player) => Complete(slot, player));
            slot.StartCallback = (Il2CppSystem.Action<Player>)((Player player) => Start(slot, player));
            Owners.Add(slot.Owner, slot);

            slot.Payable = slot.SignRoot.AddComponent<PayableComponent>();
            slot.Payable.forceBlockPayment = true;
            var owner = payOwner.Cast<IPayableComponentOwner>();
            slot.Payable.Init(owner);
            slot.Payable.Price = FarmPasturePolicy.Price;
            slot.Payable.Currency = CurrencyType.Coins;
            slot.Payable.priceIncrease = 0;
            slot.Payable.indicatorSpacing = 0.4f;
            slot.Payable.indicatorOffset = Vector2.zero;
            slot.Payable.playerPayPointOffset = Vector2.zero;
            slot.Payable.playerPayDistance = 1.15f;
            slot.Payable.payablePlacementExclusionDistance = 0f;
            slot.Payable.payablePlacementExclusionOffset = Vector2.zero;
            slot.Payable.repositionInSplitScreen = false;
            slot.Payable.glowOnSelect = false;
            slot.Payable.needsNewNetId = false;
#if MONO
            slot.Payable.OnTransactionStartedCallback += slot.StartCallback;
#else
            slot.Payable.add_OnTransactionStartedCallback(slot.StartCallback);
#endif
            if (owner.OnPay == null || owner.CanPay(null) || owner.IsLocked(null, out var reason)
                || reason != LockIndicator.LockReason.NotLocked)
                throw new InvalidOperationException("Pasture payment owner interface mismatch");

            slot.Postbox = NetworkPostbox.Instance;
            slot.Header = slot.Postbox.RegisterObject(slot.SignRoot, CRPCType.SemiStatic);
            if (!HeaderMatches(slot)) throw new InvalidOperationException("Pasture payment header mismatch");
            slot.SignLight = new CustomShopLighting("FarmPastureSign");
            slot.SignLight.Attach(slot.SignRoot.transform, BiomeHolder.Inst?.BiomeIndex ?? -1);
            slot.SignRoot.SetActive(true);
            slot.PayablePointer = slot.Payable.Pointer;
            Payables[slot.PayablePointer] = slot;
            SignSlots.Add(slot);
            bool blocked = _game.state != Game.State.Playing || Time.timeScale <= 0f || IslandSaveData.isSavingGame;
            slot.Payable.forceBlockPayment = blocked;
            _signsBlocked = blocked;
            _nextSignTick = 0d;
            return true;
        }
        catch (Exception e)
        {
            RemoveSign(slot);
            Warn("create sign", e);
            return false;
        }
    }

    private static bool PreparePen(Slot slot)
    {
        try
        {
            FarmPastureVisuals.Prepare(slot.Farm);
            float groundY = ResolveGroundY(slot.Site.Center, slot.Farm.transform.position.y);
            slot.PenRoot = NewRoot("KEM_FarmPasture", slot.Site.Center, groundY);
            slot.PenRoot.layer = _notFarmable;
            var protection = slot.PenRoot.AddComponent<BoxCollider2D>();
            protection.isTrigger = true;
            protection.size = new Vector2(FarmPasturePolicy.Width, 3f);
            protection.offset = new Vector2(0f, 0.5f);
            uint seed = unchecked((uint)slot.FarmKey * 2654435761u + (uint)_land * 16777619u);
            slot.Cycle = new FarmPastureCycle(seed);
            slot.View = new FarmPastureVisuals.View(slot.PenRoot.transform, slot.Site, groundY, _layer.position.z, seed);
            slot.PenLight = new CustomShopLighting("FarmPasture");
            slot.PenLight.Attach(slot.PenRoot.transform, BiomeHolder.Inst?.BiomeIndex ?? -1);
            return true;
        }
        catch (Exception e)
        {
            RemovePen(slot);
            Warn("prepare pasture", e);
            return false;
        }
    }

    private static bool HeaderMatches(Slot slot)
    {
        if (slot.Header == null || slot.Postbox == null || slot.SignRoot == null || slot.Payable == null
            || slot.Postbox.Pointer != NetworkPostbox.Instance?.Pointer
            || slot.Header.HeaderType != CRPCType.SemiStatic || slot.Header.NetID == 0
            || slot.Header.referencedGO != slot.SignRoot || slot.Payable.parentHeaderRef?.Pointer != slot.Header.Pointer
            || slot.Header.RemoteMethodList == null || slot.Header.RemoteMethodList.Count < 3) return false;
        return slot.Postbox.MasterSemiCRPCHLookup.TryGetValue(slot.SignRoot, out var rootHeader)
            && rootHeader?.Pointer == slot.Header.Pointer
            && slot.Postbox.SemiStaticObjects.TryGetValue(slot.Header.NetID, out var idHeader)
            && idHeader?.Pointer == slot.Header.Pointer;
    }

    private static bool IsLocal(Player player)
        => player != null && player.hasLocalAuthority && _kingdom != null
            && (player == _kingdom.playerOne || player == _kingdom.playerTwo);

    internal static Il2CppSystem.Action<Player> PayCallback(IntPtr owner)
        => Owners.TryGetValue(owner, out Slot slot) ? slot.PayCallback : null;

    internal static bool CanPay(IntPtr owner, Player player)
    {
        try
        {
            if (player == null || !Owners.TryGetValue(owner, out Slot slot) || !IsLocal(player)
                || slot.Payment.Settled || _campaignKey == null || !Enabled || _game == null || _game.state != Game.State.Playing
                || IslandSaveData.isSavingGame || !_game.CanSave || slot.SignRoot == null || !slot.SignRoot.activeInHierarchy
                || !Eligible(slot.Farm) || !CanOfferSign(slot.Farm)) return false;
            long payer = player.Pointer.ToInt64();
            if (player._payState == Player.PayState.Completed)
                return player._completingPayable == slot.Payable && slot.Payment.CanSettle(payer, true, Floating(player));
            return slot.Payment.Payer == 0 || slot.Payment.Payer == payer;
        }
        catch (Exception e)
        {
            Warn("can pay", e);
            return false;
        }
    }

    private static int Floating(Player player) => player._floatingCurrency?.Count ?? 0;
    private static bool Selected(Player player, Slot slot) => player != null && player.selectedPayable == slot.Payable;

    private static void Start(Slot slot, Player player)
    {
        if (!CanPay(slot.Owner, player) || !Selected(player, slot) || !slot.Payment.TryArm(player.Pointer.ToInt64())) return;
        slot.Payer = player;
        if (!PendingSlots.Contains(slot)) PendingSlots.Add(slot);
        _hasPendingPayment = PendingSlots.Count > 0;
    }

    private static void Complete(Slot slot, Player player)
    {
        if (slot.Payment.Settled || player == null || player._completingPayable != slot.Payable) return;
        try
        {
            if (!CanPay(slot.Owner, player) || !HeaderMatches(slot)
                || Managers.Inst.world != _world || _game.currentLand != _land
                || GlobalSaveData._loaded?.Pointer != _global?.Pointer
                || CampaignSaveData.current?.Pointer != _campaign?.Pointer
                || !SiteStillAvailable(slot) || !PreparePen(slot)
                || !FarmPasturePersistence.TryBuild(_global, _campaign, _campaignKey, _land, slot.FarmKey, slot.Site))
            {
                RemovePen(slot);
                Cancel(slot, player);
                return;
            }
            slot.Payment.Settle();
            SettledSigns.Add(slot);
            ReleasePayment(slot);
            // Signal the native island/global save sequence. Native Player consumes the
            // floating coins when this callback returns, before the queued save runs.
            _game.TriggerSave();
            slot.Payable.forceBlockPayment = true;
            slot.Sign.enabled = false;
            ActivatePen(slot);
        }
        catch (Exception e)
        {
            RemovePen(slot);
            if (!slot.Payment.Settled) Cancel(slot, player);
            Warn("complete payment", e);
        }
    }

    private static void ActivatePen(Slot slot)
    {
        slot.PenRoot.SetActive(true);
#if !ANDROID
        Physics2D.SyncTransforms();
#endif
        if (!PenSlots.Contains(slot)) PenSlots.Add(slot);
    }

    private static bool SiteStillAvailable(Slot slot)
    {
        SnapshotFarms();
        return TrySite(slot.Farm, slot.Farm.transform.position, slot.Site.Side, out FarmPastureSite site, out _)
            && site.SamePlacement(slot.Site);
    }

    private static void DropCoins(Slot slot, int count)
    {
        GameObject source = slot.Farm.gameObject;
        Transform farmTransform = slot.Farm.transform;
        Vector3 origin = farmTransform.position;
        float sourceScaleX = farmTransform.localScale.x;
        if (!(Mathf.Abs(sourceScaleX) > 0.01f)) return;
        float groundY = slot.PenRoot.transform.position.y;
        float rise = (groundY - origin.y) + 0.40f;
        for (int i = 0; i < count; i++)
        {
            float spread = (i - (count - 1) * 0.5f) * 0.22f;
            var position = new Vector3(slot.Site.Center + spread, origin.y + rise, _layer.position.z);
            var coin = CurrencyType.Coins.SpawnCurrency(position, Quaternion.identity);
            if (coin == null) continue;
            // Drop recomputes its position from the source's facing and local offset.
            // Keep the source as the farmhouse without moving the coin back to its door.
            var offset = new Vector2((position.x - origin.x) / sourceScaleX, rise);
            coin.Drop(source, new Vector2(spread, 1f + i * 0.12f), offset, PickUpPolicy.Nobody);
            BankAssistantCoinOrigin.MarkDropFarm(coin, source);
        }
    }

    internal static void CancelPendingTransactions()
    {
        if (!_hasPendingPayment) return;
        for (int i = PendingSlots.Count - 1; i >= 0; i--)
            CancelPending(PendingSlots[i]);
    }

    private static void CancelPending(Slot slot)
    {
        if (slot.Payable == null || slot.Payment.Settled) return;
        try
        {
            Player payer = slot.Payer;
            Cancel(slot, payer);
            if (_kingdom != null)
            {
                if (_kingdom.playerOne != payer) Cancel(slot, _kingdom.playerOne);
                if (_kingdom.playerTwo != payer) Cancel(slot, _kingdom.playerTwo);
            }
        }
        catch (Exception e) { Warn("cancel payment", e); }
    }

    private static void ReleaseFinishedPayment(Slot slot)
    {
        if (slot.Payment.Payer == 0) return;
        Player payer = slot.Payer;
        if (payer == null || (payer._payState == Player.PayState.None && Floating(payer) == 0))
        {
            if (payer != null && payer._completingPayable == slot.Payable) payer._completingPayable = null;
            ReleasePayment(slot);
        }
    }

    private static void Cancel(Slot slot, Player player)
    {
        if (player == null || !player.hasLocalAuthority) return;
        bool selected = Selected(player, slot);
        Payable completing = player._completingPayable;
        if (!FarmPasturePolicy.OwnsUnsettledPayment(slot.Payment.Settled, selected, completing == slot.Payable, completing != null))
            return;
        player.CancelTransaction();
        player.DropFloatingCurrency();
        if (player._completingPayable == slot.Payable) player._completingPayable = null;
        if (Selected(player, slot)) player.DeselectPayable();
        if (slot.Payer == player) ReleasePayment(slot);
    }

    private static void ReleasePayment(Slot slot)
    {
        slot.Payer = null;
        slot.Payment.Release();
        PendingSlots.Remove(slot);
        _hasPendingPayment = PendingSlots.Count > 0;
    }

    internal static void OnOwnerDisabled(IntPtr owner)
    {
        if (Owners.TryGetValue(owner, out Slot slot)) RemoveSign(slot);
    }

    private static void RemoveSign(Slot slot)
    {
        if (slot.Owner != IntPtr.Zero) Owners.Remove(slot.Owner);
        if (slot.PayablePointer != IntPtr.Zero) Payables.Remove(slot.PayablePointer);
        slot.PayablePointer = IntPtr.Zero;
        SignSlots.Remove(slot);
        SettledSigns.Remove(slot);
        if (_selectedOne == slot) _selectedOne = null;
        if (_selectedTwo == slot) _selectedTwo = null;
        try
        {
            if (slot.Payable != null)
            {
                slot.Payable.forceBlockPayment = true;
                CancelPending(slot);
                if (slot.StartCallback != null)
                {
#if MONO
                    slot.Payable.OnTransactionStartedCallback -= slot.StartCallback;
#else
                    slot.Payable.remove_OnTransactionStartedCallback(slot.StartCallback);
#endif
                }
            }
        }
        catch (Exception e) { Warn("detach payable", e); }
        try { Deregister(slot); }
        catch (Exception e) { Warn("deregister sign", e); }
        DestroyRoot(slot.SignRoot, slot.SignLight);
        slot.SignLight = null;
        slot.SignRoot = null;
        slot.Sign = null;
        slot.Header = null;
        slot.Postbox = null;
        slot.Payable = null;
        slot.Owner = IntPtr.Zero;
        slot.PayCallback = null;
        slot.StartCallback = null;
        ReleasePayment(slot);
    }

    private static void Deregister(Slot slot)
    {
        if (slot.Postbox == null || slot.SignRoot == null) return;
        var byRoot = slot.Postbox.MasterSemiCRPCHLookup;
        var byId = slot.Postbox.SemiStaticObjects;
        if (byRoot == null || byId == null) return;
        byRoot.TryGetValue(slot.SignRoot, out var registered);
        CRPCHeader header = slot.Header;
        if (header == null && registered?.referencedGO == slot.SignRoot) header = registered;
        if (header == null || header.HeaderType != CRPCType.SemiStatic) return;
        bool ownsRoot = registered?.Pointer == header.Pointer;
        bool ownsId = byId.TryGetValue(header.NetID, out var indexed) && indexed?.Pointer == header.Pointer;
        if (ownsRoot && ownsId) slot.Postbox.DeregisterObject(slot.SignRoot, header.NetID, CRPCType.SemiStatic);
        else
        {
            if (ownsRoot) byRoot.Remove(slot.SignRoot);
            if (ownsId) byId.Remove(header.NetID);
        }
    }

    private static void RemovePen(Slot slot)
    {
        PenSlots.Remove(slot);
        DestroyRoot(slot.PenRoot, slot.PenLight);
        slot.PenRoot = null;
        slot.PenLight = null;
        slot.Cycle = null;
        slot.View = null;
    }

    private static void DestroyRoot(GameObject root, CustomShopLighting light)
    {
        try { light?.Dispose(); }
        catch (Exception e) { Warn("remove lighting", e); }
        if (root == null) return;
        try { if (root.activeSelf) root.SetActive(false); }
        catch (Exception e) { Warn("deactivate root", e); }
        Object.Destroy(root);
    }

    private static void Retire(Slot slot)
    {
        RemoveSign(slot);
        RemovePen(slot);
    }

    private static void ClearSlots()
    {
        foreach (Slot slot in Slots.Values) Retire(slot);
        Slots.Clear();
        Owners.Clear();
        Payables.Clear();
        PenSlots.Clear();
        SignSlots.Clear();
        PendingSlots.Clear();
        SettledSigns.Clear();
        Removed.Clear();
        _hasPendingPayment = false;
        _selectedOne = _selectedTwo = null;
        _signsBlocked = false;
        _nextSignTick = 0d;
    }

    internal static void Clear(string reason)
    {
        ClearSlots();
        FarmPastureVisuals.Clear();
        if (reason == "driver-destroyed" || reason == "deinitialize" || reason == "destroy")
            FarmPasturePersistence.Clear();
        _farms = null;
        _farmCount = 0;
        _world = null;
        _kingdom = null;
        _layer = null;
        _game = null;
        _global = null;
        _campaign = null;
        _campaignKey = null;
        _land = _campaignSlot = _challenge = _siteMask = _notFarmable = 0;
        _nextScan = 0d;
    }

    internal static void Warn(string stage, Exception error)
    {
        if (_warned) return;
        _warned = true;
        Debug.LogWarning("[FarmPasture] " + stage + ": " + error);
    }
}

#if MONO
public sealed class FarmPasturePayOwner : MonoBehaviour, IPayableComponentOwner
#else
public sealed class FarmPasturePayOwner : MonoBehaviour
#endif
{
#if IL2CPP
    public FarmPasturePayOwner(IntPtr pointer) : base(pointer) { }
#endif
    public Il2CppSystem.Action<Player> OnPay => FarmPastureRuntime.PayCallback(this.Pointer);
    public bool CanPay(Player player) => FarmPastureRuntime.CanPay(this.Pointer, player);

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

    public void OnDisable() => FarmPastureRuntime.OnOwnerDisabled(this.Pointer);
}
